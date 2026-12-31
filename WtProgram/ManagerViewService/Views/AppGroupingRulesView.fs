namespace Bemo
open System
open Bemo.Json
open System.Drawing
open System.IO
open System.Windows.Forms
open Bemo.Win32.Forms

module ImgHelper =
    /// Keeps the icon's native size; the list scales it to the row, so 32px sources stay sharp at high DPI.
    let imgFromIcon (icon:Icon) =
        (try icon.ToBitmap() with _ -> SystemIcons.Application.ToBitmap()) :> Image
    /// A window's own icon, or None when it only has the generic application icon. UWP apps
    /// behind ApplicationFrameHost publish no window icon; their package icon is used instead.
    let windowIcon (window:Window) : Image option =
        if window.className="ApplicationFrameWindow" then
            AppIcons.GetAppIcon(AppIcons.GetHostedIconAppId(window.hwnd),32) |> Option.ofObj |> Option.map(fun icon -> icon :> Image)
        else
            let big,small = window.iconBig,window.iconSmall
            let source,other = if big.Width >= small.Width then big,small else small,big
            if not (obj.ReferenceEquals(other,SystemIcons.Application)) then other.Dispose()
            if obj.ReferenceEquals(source,SystemIcons.Application) then None
            elif AppIcons.IsGenericIcon(source.Handle) then source.Dispose(); None
            else try Some(imgFromIcon source) finally source.Dispose()
    /// A window's icon as the icon of its app: none for File Explorer's folder windows, whose icon
    /// is the folder open in them, so Explorer stood in lists as Downloads or Documents.
    let appWindowIcon (window:Window) : Image option =
        if window.className="CabinetWClass" then None else windowIcon window
    /// Windows' icons as last read, each with its window's process, so a handle used again by
    /// another window is not taken for it. Asking every window for its icon held the window
    /// search up as it opened.
    let private known = Collections.Generic.Dictionary<IntPtr,int * Image option>()
    let private copy (image:Image option) = image |> Option.map(fun image -> new Bitmap(image) :> Image)
    let private removeIcon hwnd =
        match known.TryGetValue hwnd with
        | true,(_,image) ->
            known.Remove hwnd |> ignore
            image |> Option.iter(fun icon -> icon.Dispose())
        | _ -> ()
    let forgetWindowIcon hwnd = lock known (fun () -> removeIcon hwnd)
    /// The icon read can finish after the window closed or its handle changed owners.
    let private storeIcon hwnd pid (image:Image option) =
        if pid<>0 && Win32Helper.GetWindowProcessId(hwnd)=pid then
            removeIcon hwnd
            known.[hwnd] <- pid,image
            image
        else
            image |> Option.iter(fun icon -> icon.Dispose())
            None
    /// A copy of the window's icon, the list owning it: as last read, else read now.
    let knownWindowIcon (window:Window) : Image option =
        let pid = Win32Helper.GetWindowProcessId(window.hwnd)
        let cached = lock known (fun () -> match known.TryGetValue window.hwnd with
                                           | true,(owner,image) when owner=pid -> Some(copy image)
                                           | _ -> None)
        match cached with
        | Some image -> image
        | None ->
            let image = try windowIcon window with _ -> None
            lock known (fun () -> storeIcon window.hwnd pid image |> copy)
    /// Reads the windows' icons again off this thread, for the next time they are shown, and
    /// lets go of those of windows gone. Store apps' icons come from the shell, read where shown.
    let refreshWindowIcons (hwnds:IntPtr list) =
        Threading.ThreadPool.QueueUserWorkItem(fun _ ->
            for hwnd in hwnds do
                try
                    let window = OS().windowFromHwnd hwnd
                    if window.className<>"ApplicationFrameWindow" then
                        let pid = Win32Helper.GetWindowProcessId(hwnd)
                        let image = windowIcon window
                        lock known (fun () -> storeIcon hwnd pid image |> ignore)
                with _ -> ()
            lock known (fun () ->
                for hwnd in List.ofSeq known.Keys do
                    if not (WinUserApi.IsWindow hwnd) then removeIcon hwnd)) |> ignore
    /// List items own their icons; release them when a list is replaced or discarded.
    let rec disposeItems (items:seq<TreeListItem>) =
        for item in items do
            disposeItems item.Children
            if not (isNull item.Icon) then item.Icon.Dispose()
            for icon in item.MoreIcons do icon.Dispose()

module ApplicationNames =
    let differentPermissions (window:Window) =
        WindowInputOwnership.HasDifferentIntegrity(window.pid.pid)
    /// ApplicationFrameHost.exe hosts every Store (UWP) app, so it stands for them all, under a
    /// name and icon that say so rather than the host's file name and blank icon.
    let isWindowsApps path = WindowsAppsIcon.matches path
    let label (path:string) = if isWindowsApps path then tr Strings.AppRules.windowsApps else Path.GetFileName path
    /// Four squares in the Windows blue, which reads on light and dark alike.
    let windowsAppsIcon() : Image = WindowsAppsIcon.image (Dpi.scale 16) :> Image
    /// The icon the app shows on the taskbar (one of its windows), else the executable's own:
    /// packaged apps such as Electron ones carry a different icon in the exe than on their
    /// windows. A host without icons of its own (ApplicationFrameHost.exe) gets None rather
    /// than borrowing one hosted app's logo.
    let appIcon (path:string) (window:Window option) : Image option =
        if isWindowsApps path then Some(windowsAppsIcon())
        elif not (AppIcons.HasOwnIcon path) then None
        else
            match window |> Option.bind ImgHelper.appWindowIcon with
            | Some icon -> Some icon
            | None -> try Some(use icon = Icon.ExtractAssociatedIcon(path) in ImgHelper.imgFromIcon icon) with _ -> None
    /// A line glyph in the theme's muted colour, where an app has no icon of its own.
    let glyphIcon glyph : Image =
        let image = new Bitmap(Dpi.scale 16,Dpi.scale 16)
        use g = Graphics.FromImage(image)
        SettingsTreeList.drawGlyph(g,glyph,Rectangle(0,0,image.Width,image.Height),(SettingsColors.current()).muted)
        image :> Image
    /// A grey, lighter copy, for an app whose window is not open; the image given is released.
    let grey (image:Image) : Image =
        use source = image
        let result = new Bitmap(source.Width,source.Height,Imaging.PixelFormat.Format32bppArgb)
        use g = Graphics.FromImage(result)
        let l r g b = [|r;g;b;0.0f;0.0f|]
        let matrix = Imaging.ColorMatrix([| l 0.3f 0.3f 0.3f; l 0.59f 0.59f 0.59f; l 0.11f 0.11f 0.11f
                                            [|0.0f;0.0f;0.0f;0.6f;0.0f|]; [|0.0f;0.0f;0.0f;0.0f;1.0f|] |])
        use attributes = new Imaging.ImageAttributes()
        attributes.SetColorMatrix(matrix)
        g.DrawImage(source,Rectangle(0,0,source.Width,source.Height),0,0,source.Width,source.Height,GraphicsUnit.Pixel,attributes)
        result :> Image
    let targetIcon path size : Image option =
        if isWindowsApps path then Some(WindowsAppsIcon.image size :> Image)
        else SettingsUi.programIcon path size |> Option.ofObj |> Option.map(fun image -> image :> Image)

    let templateIcon (item:GroupTemplateItem) size =
        LaunchIcons.load item.target item.appId size |> Option.map(fun image -> image :> Image)
        |> Option.orElseWith(fun () -> if isWindowsApps item.target then targetIcon item.target size else None)

    let setTemplateIcons (row:TreeListItem) size targets =
        row.Glyph <- GroupGlyph
        match targets |> List.truncate 6 |> List.choose(fun item -> templateIcon item size) with
        | first::rest -> row.Icon <- first; row.MoreIcons <- rest
        | [] -> ()

    /// Always an image, so lists of apps line up.
    let icon path (window:Window option) : Image =
        appIcon path window |> Option.defaultWith(fun () -> glyphIcon WindowGlyph)

/// The apps that can join a group, in a drop-down that opens from the "+" after a group's apps:
/// the running ones, then Browse… for one that is not running.
type GroupingApplicationMenu(?allowFilesAndFolders:bool, ?pickMany:string list -> unit) as this =
    let allowFilesAndFolders = defaultArg allowFilesAndFolders false
    /// Holds the hidden drop-down control; set once the page is built.
    let mutable owner : Control = null
    let mutable applications : (GroupTemplateItem * string)[] = [||]
    /// One window of each running app, by app, for its icon.
    let mutable windows : Map<string,IntPtr> = Map.empty
    let scanned = Event<EventArgs>()
    let mutable shown : string[] = [||]
    let mutable icons : Image[] = [||]
    let mutable choice : SettingsCombo option = None
    let mutable dropDown : ToolStripDropDown option = None
    let picked = Event<string>()
    let templatePicked = Event<GroupTemplateItem>()
    let pick item =
        if allowFilesAndFolders then templatePicked.Trigger item
        else picked.Trigger item.target
    let scanner = new LatestWork<(GroupTemplateItem * IntPtr) list>(InvokerService.invoker :> IDispatcher,
        (fun found ->
            windows <- found |> List.rev |> List.map(fun (item,hwnd) -> AppIdentity.key item.target,hwnd) |> Map.ofList
            this.UpdateItems(List.map fst found)
            scanned.Trigger(EventArgs.Empty)),ignore,ignore)
    let retire() =
        choice |> Option.iter(fun previous -> owner.Controls.Remove(previous); previous.Dispose())
        choice <- None
        dropDown <- None
        for icon in icons do icon.Dispose()
        icons <- [||]
    /// Where to open once the apps running now are known, and how long to wait for them at most.
    let mutable pending : (Rectangle * string list) option = None
    let pendingTimer = new Timer(Interval=300)
    let openPending() =
        pendingTimer.Stop()
        match pending with
        | Some(anchor,excluded) -> pending <- None; this.Open(anchor,excluded)
        | None -> ()
    do
        scanned.Publish.Add(fun _ -> openPending())
        pendingTimer.Tick.Add(fun _ -> openPending())

    member _.Owner with set(control:Control) = owner <- control
    member _.UpdateApplications(paths:string list) =
        this.UpdateItems(List.map WindowLaunch.item paths)
    member _.UpdateItems(items:GroupTemplateItem list) =
        let unique = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        applications <-
            items |> List.choose(fun item ->
                // Rules apply to the host process. A template launches the particular app inside it.
                let key = if allowFilesAndFolders && item.appId<>"" then item.appId else AppIdentity.key item.target
                if String.IsNullOrWhiteSpace item.target ||
                   (allowFilesAndFolders && WindowsAppsIcon.matches item.target && item.appId="") ||
                   not (unique.Add key) then None
                else Some(item,if allowFilesAndFolders then GroupTemplates.displayName item else ApplicationNames.label item.target))
            |> List.sortBy(fun (item,label) -> label.ToUpperInvariant(),item.target.ToUpperInvariant())
            |> List.toArray
    /// Looks for running apps again, off the UI thread.
    member _.Scan() =
        let filter = Services.filter
        scanner.Request(fun cancellation ->
            let os = OS()
            os.windowsInZorder.toArray |> Array.choose(fun window ->
                cancellation.ThrowIfCancellationRequested()
                try
                    if window.isWindow && filter.isAppWindow(window.hwnd) then
                        let path = window.pid.processPath
                        if String.IsNullOrWhiteSpace path then None else
                        let item = if allowFilesAndFolders then GroupTemplates.capture path window.hwnd else WindowLaunch.item path
                        Some(item,window.hwnd)
                    else None
                with
                | :? OperationCanceledException -> reraise()
                | _ -> None) |> Array.toList)
    member _.Applications = applications |> Array.map(fun (item,_) -> item.target)
    /// Raised when a scan for running apps comes in.
    member _.Scanned = scanned.Publish
    /// A running app's path and topmost window, from the last scan.
    member _.Running(app:string) =
        let key = AppIdentity.key app
        let path = applications |> Array.tryPick(fun (item,_) -> if AppIdentity.key item.target=key then Some item.target else None)
        let window = windows.TryFind key |> Option.bind(fun hwnd -> try Some(OS().windowFromHwnd hwnd) with _ -> None)
                     |> Option.filter(fun window -> window.isWindow)
        path,window
    /// The app's icon as its running windows show it.
    member this.Icon(path:string) = ApplicationNames.icon path (snd (this.Running path))
    /// The apps in the drop-down last opened, in order; Browse… follows them.
    member _.Shown = Array.copy shown
    member _.Choice = choice
    /// The list of the drop-down last opened.
    member _.DropDown = dropDown
    member _.Picked = picked.Publish
    member _.TemplatePicked = templatePicked.Publish
    /// Opens as `Open` does, once the running apps are looked for again: one started after the
    /// page opened was missing. A slow look opens with what is known.
    member this.OpenFresh(anchor:Rectangle, excluded:string list) =
        pendingTimer.Stop()
        // A second press can arrive before the scan has opened the list.
        match pending with
        | Some(box,_) when box=anchor -> pending <- None
        | _ ->
            pending <- Some(anchor,excluded)
            pendingTimer.Start()
            this.Scan()
    /// Opens below a box on screen, leaving out the apps the group has already.
    member this.Open(anchor:Rectangle, excluded:string list) =
        retire()
        // A late scan must not change the app associated with a visible row.
        let rows = applications |> Array.filter(fun (item,_) -> not (excluded |> List.exists(AppIdentity.same item.target)))
        shown <- rows |> Array.map(fun (item,_) -> item.target)
        let stock id fallback =
            use icon = AppIcons.GetStockIcon(uint32 id)
            if isNull icon then ApplicationNames.glyphIcon fallback else ImgHelper.imgFromIcon icon
        let browse,browseIcons =
            if allowFilesAndFolders then
                [|tr Strings.AppRules.browseApplication;tr Strings.GroupTemplates.addFolder|],
                [|stock SHSTOCKICONID.SIID_DOCNOASSOC WindowGlyph;stock SHSTOCKICONID.SIID_FOLDER FolderGlyph|]
            else [|tr Strings.AppRules.browseApplication|],[|ApplicationNames.glyphIcon FolderGlyph|]
        let rowIcon (item:GroupTemplateItem,_) =
            if allowFilesAndFolders && item.appId<>"" then
                ApplicationNames.templateIcon item (Dpi.scale 16)
                |> Option.defaultWith(fun () -> ApplicationNames.glyphIcon WindowGlyph)
            else this.Icon item.target
        icons <- Array.append (rows |> Array.map rowIcon) browseIcons
        let next = SettingsUi.choice (Array.append (rows |> Array.map snd) browse)
        if allowFilesAndFolders then next.SeparatorsBefore <- [shown.Length+1]
        next.ItemImages <- icons
        next.MultiPick <- pickMany |> Option.map(fun pick ->
            { count=rows.Length
              hint=tr Strings.AppRules.multiPickHint
              confirm=fun () ->
                  let button = SettingsUi.button (tr Strings.TabMenu.confirmSelection)
                  button.Kind <- SettingsButtonKind.Primary
                  button :> Button
              pick=fun indices -> indices |> List.map(fun i -> (fst rows.[i]).target) |> pick })
        next.AccessibleName <- tr Strings.AppRules.chooseApplication
        // Many apps running: a box over them narrows the list as one types, and tighter rows keep
        // the whole list in sight; only a screen too short for it scrolls.
        if shown.Length>8 then
            next.SearchCue <- Some(tr Strings.AppRules.findApplication)
            next.RowHeight <- Some 28
        next.DropDownAnchor <- Some anchor
        next.Visible <- false
        owner.Controls.Add(next)
        next.SelectedIndexChanged.Add(fun _ ->
            let index = next.SelectedIndex
            if index>=0 && index<rows.Length then pick (fst rows.[index])
            elif allowFilesAndFolders && index=rows.Length+1 then
                SettingsUi.chooseFolder (owner.FindForm()) (tr Strings.GroupTemplates.chooseDirectory) ""
                |> Option.iter (WindowLaunch.item >> pick)
            elif allowFilesAndFolders && index=rows.Length then
                use dialog = SettingsUi.programFileDialog None
                if dialog.ShowDialog(owner.FindForm())=DialogResult.OK then pick (GroupTemplates.capture dialog.FileName IntPtr.Zero)
            elif index=rows.Length then
                use dialog = new OpenFileDialog(Title=tr Strings.AppRules.application,
                                               Filter=Localization.plain Strings.AppRules.applicationFiles,CheckFileExists=true)
                if dialog.ShowDialog(owner)=DialogResult.OK then picked.Trigger(dialog.FileName))
        choice <- Some next
        dropDown <- next.CreateDropDown() |> Option.map(fun window ->
            window.Show(window.Location)
            // The search box has the keys where there is one, else the list.
            let hosted = window.Items |> Seq.cast<ToolStripItem> |> Seq.choose(function :? ToolStripControlHost as host -> Some host.Control | _ -> None) |> List.ofSeq
            match hosted |> List.tryPick(function :? SettingsSearchBox as field -> Some(field.Controls.[0]) | _ -> None) with
            | Some input -> input.Focus() |> ignore
            | None -> hosted |> List.tryPick(function :? SettingsListFrame as frame -> Some frame.List | _ -> None) |> Option.iter(fun list -> list.Focus() |> ignore)
            window :> ToolStripDropDown)
    interface IDisposable with
        member _.Dispose() =
            (scanner :> IDisposable).Dispose()
            pendingTimer.Dispose()
            retire()

/// Which of an app's windows its chip takes, in a drop-down that opens from the arrow on the
/// chip: all of them, or those whose title, window class or command line matches.
type ChipConditionMenu() =
    /// Holds the hidden drop-down control; set once the page is built.
    let mutable owner : Control = null
    let mutable choice : SettingsCombo option = None
    let mutable dropDown : ToolStripDropDown option = None
    let picked = Event<int>()
    let retire() =
        choice |> Option.iter(fun previous -> owner.Controls.Remove(previous); previous.Dispose())
        choice <- None
        dropDown <- None
    member _.Owner with set(control:Control) = owner <- control
    member _.Choice = choice
    /// The list last opened.
    member _.DropDown = dropDown
    /// The index of the choice taken.
    member _.Picked = picked.Publish
    /// Opens below the app with the current
    /// one marked; chosen again, it still acts, as a condition's dialog opens to change the pattern.
    member _.Open(anchor:Rectangle, labels:string[], heading:string, separatorsBefore:int list, current:int) =
        retire()
        let next = SettingsUi.choice labels
        next.AccessibleName <- heading
        next.SeparatorsBefore <- separatorsBefore
        next.DropDownAnchor <- Some anchor
        next.Visible <- false
        next.SelectedIndex <- current
        owner.Controls.Add(next)
        next.Chosen.Add(fun index -> if index>=0 then picked.Trigger index)
        choice <- Some next
        dropDown <- next.CreateDropDown() |> Option.map(fun window ->
            window.AccessibleName <- heading
            window.Show(window.Location)
            window.Items |> Seq.cast<ToolStripItem> |> Seq.iter(function
                | :? ToolStripControlHost as host -> (match host.Control with :? SettingsListFrame as frame -> frame.List.Focus() |> ignore | _ -> ())
                | _ -> ())
            window :> ToolStripDropDown)
    interface IDisposable with
        member _.Dispose() = retire()

/// Asks for a chip's condition on a field: how it is matched and against what, checked before
/// it is kept. A line says what the field is, and the field's values in the app's windows open
/// now are listed, a click putting one in the pattern, so the choice is made on what is there
/// rather than on the field's name. Cancel, or Escape, leaves the rule as it was.
type RuleConditionDialog(title:string, field:string, hint:string, examplesNote:string, examples:string list, matchType:int, pattern:string, problem:int -> string -> string option) as this =
    inherit Form()
    /// The ways to match in the order offered, Contains first as the usual one; a rule keeps
    /// the way's own number.
    let ways = [|3;0;1;2;4|]
    let methodChoice = SettingsUi.choice (ways |> Array.map(fun way -> tr WindowTitleMatcher.labels.[way]))
    let scroll = new SettingsScrollBar(Name="rule-pattern-scroll",TabStop=false,Visible=false,LineStep=1)
    let mutable syncScroll = ignore
    let patternBox =
        { new TextBox(Name="rule-pattern",Multiline=true,AcceptsReturn=true,WordWrap=true,AutoSize=false,Font=SettingsUi.bodyFont()) with
            override editor.WndProc(message) =
                if message.Msg=0x020A then
                    let delta = int(int16((message.WParam.ToInt64() >>> 16) &&& 0xFFFFL))
                    if delta<>0 then
                        let lines = max 1 SystemInformation.MouseWheelScrollLines
                        let step = if delta>0 then -lines else lines
                        WinUserApi.SendMessage(editor.Handle,EditControlMessages.EM_LINESCROLL,IntPtr.Zero,IntPtr(step)) |> ignore
                        syncScroll()
                    message.Result <- IntPtr.Zero
                else
                    base.WndProc(&message)
                    // The native editor also scrolls the caret after typing, selection or a drag.
                    if message.Msg=WindowMessages.WM_PAINT then syncScroll() }
    let patternInput = new SettingsTextInput(patternBox)
    let width = Dpi.scale 440
    let hintLabel = new Label(Text=hint,AutoSize=true,UseMnemonic=false,Tag="muted",Name="rule-hint",MaximumSize=Size(width,0),Margin=Padding(0,0,0,Dpi.scale 12))
    let status = new Label(AutoSize=true,UseMnemonic=false,Tag="muted",Name="rule-status",MaximumSize=Size(width,0),Margin=Padding(0,Dpi.scale 8,0,0))
    let choices =
        examples |> List.map(fun value ->
            new LinkLabel(Text=value,AutoEllipsis=true,UseMnemonic=false,LinkBehavior=LinkBehavior.HoverUnderline,
                          Size=Size(width,SettingsUi.bodyFont().Height+Dpi.scale 8),Margin=Padding.Empty))
    let examplePattern methodId value =
        if methodId=4 then System.Text.RegularExpressions.Regex.Escape(value) else value
    do
        this.Text <- title
        this.Font <- SettingsUi.bodyFont()
        this.FormBorderStyle <- FormBorderStyle.FixedDialog
        this.MaximizeBox <- false
        this.MinimizeBox <- false
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        this.StartPosition <- FormStartPosition.CenterParent
        this.AutoSize <- true
        this.AutoSizeMode <- AutoSizeMode.GrowAndShrink
        let layout = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=8,
                                          Padding=Padding(Dpi.scale 24,Dpi.scale 20,Dpi.scale 24,Dpi.scale 20))
        layout.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        let row (control:Control) index = layout.Controls.Add(control,0,index)
        // The field and what it is, above its method and, on a line of its own so a long one
        // fits, the pattern: "Window title" / contains / Anki.
        let caption = new Label(Text=field,AutoSize=true,UseMnemonic=false,Font=SettingsUi.subsectionFont(),Margin=Padding(0,0,0,Dpi.scale 4))
        row caption 0
        row hintLabel 1
        methodChoice.Name <- "rule-method"
        methodChoice.AccessibleName <- tr Strings.Workspaces.matchMethod
        methodChoice.SelectedIndex <- ways |> Array.tryFindIndex ((=) matchType) |> Option.defaultValue 0
        methodChoice.FitToItems()
        methodChoice.Margin <- Padding(0,0,0,Dpi.scale 8)
        patternInput.Size <- Size(width,methodChoice.Height)
        patternInput.Margin <- Padding.Empty
        row methodChoice 2
        row patternInput 3
        // The field's values in the app's windows open now, each put in the pattern by a click.
        row (new Label(Text=examplesNote,AutoSize=true,UseMnemonic=false,Tag="muted",Name="rule-examples-heading",MaximumSize=Size(width,0),Margin=Padding(0,Dpi.scale 14,0,Dpi.scale 4))) 4
        let exampleList = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,
                                              WrapContents=false,Margin=Padding.Empty,Name="rule-examples")
        let sizeInput() =
            patternBox.Height <- 3 * patternBox.Font.Height + Dpi.scale 6
            patternInput.Height <- patternBox.Height + Dpi.scale 12
        let firstLine() =
            WinUserApi.SendMessage(patternBox.Handle,EditControlMessages.EM_GETFIRSTVISIBLELINE,IntPtr.Zero,IntPtr.Zero).ToInt32()
        syncScroll <- fun () ->
            if patternBox.IsHandleCreated then
                let lines = 1 + patternBox.GetLineFromCharIndex(patternBox.TextLength)
                let visible = max 1 (patternBox.ClientSize.Height / patternBox.Font.Height)
                scroll.configure(lines-visible,visible,firstLine())
        patternInput.Controls.Add(scroll)
        patternInput.Layout.Add(fun _ ->
            let inset = Dpi.scale 2
            scroll.SetBounds(patternBox.Right,patternBox.Top, max 1 (patternInput.Width-patternBox.Right-inset),patternBox.Height))
        scroll.changed.Add(fun line ->
            WinUserApi.SendMessage(patternBox.Handle,EditControlMessages.EM_LINESCROLL,IntPtr.Zero,IntPtr(line-firstLine())) |> ignore
            syncScroll())
        patternBox.FontChanged.Add(fun _ -> sizeInput(); syncScroll())
        this.Shown.Add(fun _ -> sizeInput(); syncScroll())
        patternBox.AccessibleName <- field
        patternBox.AccessibleDescription <- hint
        patternBox.TextChanged.Add(fun _ ->
            status.Text <- ""
            patternBox.AccessibleDescription <- hint
            syncScroll())
        for choice in choices do
            choice.LinkClicked.Add(fun _ ->
                let value = examplePattern this.MatchType choice.Text
                if not (this.Patterns |> List.contains value) then
                    let current = patternBox.Text.TrimEnd([|'\r';'\n'|])
                    patternBox.Text <- if current="" then value else current+Environment.NewLine+value
                patternBox.Focus() |> ignore
                patternBox.SelectionStart <- patternBox.TextLength
                patternBox.ScrollToCaret())
            exampleList.Controls.Add(choice)
        let mutable previousMethod = ways.[methodChoice.SelectedIndex]
        methodChoice.Chosen.Add(fun _ ->
            if previousMethod=4 || this.MatchType=4 then
                patternBox.Lines <- patternBox.Lines |> Array.map(fun line ->
                    examples |> List.tryFind(fun value -> examplePattern previousMethod value=line)
                    |> Option.map (examplePattern this.MatchType) |> Option.defaultValue line)
            previousMethod <- this.MatchType)
        patternBox.Text <- pattern
        sizeInput()
        row exampleList 5
        row status 6
        let buttons = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                          FlowDirection=FlowDirection.RightToLeft,Anchor=AnchorStyles.Right,Margin=Padding(0,Dpi.scale 20,0,0))
        let ok = SettingsUi.button (tr Strings.Common.ok)
        ok.Kind <- SettingsButtonKind.Primary
        ok.Margin <- Padding.Empty
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        cancel.DialogResult <- DialogResult.Cancel
        cancel.Margin <- Padding(0,0,Dpi.scale 8,0)
        buttons.Controls.Add(ok)
        buttons.Controls.Add(cancel)
        row buttons 7
        this.Controls.Add(layout)
        // A pattern that cannot be used is said under it and the dialog stays.
        ok.Click.Add(fun _ ->
            let patterns = this.Patterns
            match (if patterns.IsEmpty then [""] else patterns) |> List.tryPick (problem this.MatchType) with
            | Some text ->
                status.Text <- text
                patternBox.AccessibleDescription <- text
                patternBox.Focus() |> ignore
            | None -> this.DialogResult <- DialogResult.OK)
        this.AcceptButton <- ok
        this.CancelButton <- cancel
        this.Shown.Add(fun _ -> patternBox.Focus() |> ignore; patternBox.SelectAll())
        ThemeBinding.watch this (fun () ->
            SettingsUi.apply this
            let color = if SystemInformation.HighContrast then SystemColors.HotTrack else (SettingsColors.current()).accentText
            for choice in choices do
                choice.LinkColor <- color
                choice.ActiveLinkColor <- color)
    member _.Method = methodChoice
    member _.Pattern = patternBox
    member _.Status = status
    member _.Hint = hintLabel
    /// Open-window values selected as alternatives to the typed pattern.
    member _.Examples = choices
    /// The way to match chosen, by its own number, once OK is pressed.
    member _.MatchType = ways.[max 0 methodChoice.SelectedIndex]
    member _.Patterns : string list =
        patternBox.Lines |> Array.toList |> List.map(fun line -> line.Trim()) |> List.filter ((<>) "") |> List.distinct

/// A named group, or a group made by dragging tabs.
type private GroupApplicationNode =
    | GroupNode of string
    | HandMadeNode of id:int * color:string * paths:string list * windows:IntPtr list

type AppGroupingRulesView() as this =
    inherit Panel()
    let mutable groups = Services.settings.getValue("appGroupingTargets") :?> AppGroupingTarget list
    let mutable rules = Services.settings.getValue("appGroupingRules") :?> AppGroupingRule list
    let mutable rebuilding = false
    let changed = Event<EventArgs>()
    let header = new Panel(Height=Dpi.scale 36)
    // Part of App rules rather than a section of its own, so a step below the page heading.
    let caption = new Label(Text=tr Strings.AppRules.groupingRules,AutoSize=true,Location=Point(0,Dpi.scale 8),Font=SettingsUi.subsectionFont(),UseMnemonic=false,Name="grouping-caption")
    /// What these groups are for, on hover beside the heading, as the page title explains the list above.
    let help = new SettingsHelpButton(tr Strings.AppRules.groupRulesHelp,AccessibleName=tr Strings.SettingsWindow.howToUse,
                                      Font=SettingsUi.bodyFont(),Name="grouping-help")
    let addGroup = SettingsUi.button (tr Strings.AppRules.addGroup)
    // One button a row, where the dragged groups' list keeps its Ungroup.
    let tree = new SettingsTreeList([TreeListColumn(tr Strings.Common.name,0,TextColumn);TreeListColumn("",28,CheckColumn,Tip=tr Strings.AppRules.enabled);TreeListColumn("",32,ActionColumn)],RowHeight=36)
    let card = new Panel(Tag="surface",Padding=Padding(Dpi.scale 6))
    /// Groups made by dragging tabs together, in a panel of their own under the named groups,
    /// folded to its heading until opened; shown only while there are any.
    let draggedHeader = new Panel(Height=Dpi.scale 36,Visible=false,Name="dragged-header",Cursor=Cursors.Hand)
    let draggedCaption = new Label(AutoSize=true,Location=Point(0,Dpi.scale 8),Font=SettingsUi.subsectionFont(),UseMnemonic=false,Name="dragged-caption",Cursor=Cursors.Hand)
    let draggedChevron = new SettingsExpanderButton(Name="dragged-toggle")
    let draggedHelp = new SettingsHelpButton(tr Strings.AppRules.handMadeHelp,AccessibleName=tr Strings.SettingsWindow.howToUse,
                                             Font=SettingsUi.bodyFont(),Name="dragged-help")
    let dragged = new SettingsTreeList([TreeListColumn(tr Strings.Common.name,0,TextColumn);TreeListColumn("",28,CheckColumn);TreeListColumn("",58,ActionColumn)],RowHeight=36,Name="dragged-groups")
    let draggedCard = new Panel(Tag="surface",Padding=Padding(Dpi.scale 6),Visible=false,Name="dragged-card")
    let mutable draggedOpen =
        match Services.settings.root.["handMadeGroupsOpen"] with
        | value when not (isNull value) && value.Type=JTokenType.Boolean -> value.Value<bool>()
        | _ -> false
    let mutable addToGroup : (string * string list -> unit) = ignore
    let conditionMenu = new ChipConditionMenu()
    /// The rule whose chip's arrow opened the condition menu.
    let mutable menuRule : AppGroupingRule option = None
    /// The group whose "+" opened the app list.
    let mutable pickingFor : string option = None
    let addPaths paths = pickingFor |> Option.iter(fun id -> addToGroup(id,paths))
    let addMenu = new GroupingApplicationMenu(pickMany=addPaths)
    /// The fields in the order offered: by how often each is the one wanted.
    let fields = [|AppOnly;WindowTitle;CommandLine;WindowClass;RuleField.TabTitle|]
    /// A chip's note: the condition it takes its windows by, or nothing for the app's every window.
    let describe (rule:AppGroupingRule) =
        if not (AppGroupingRules.isConditioned rule) then ""
        else tr (Strings.AppRules.conditionNote (tr (RuleField.label rule.field)) (tr WindowTitleMatcher.labels.[max 0 (min 4 rule.matchType)]) (String.concat " / " (AppGroupingRules.patterns rule)))
    let selected() = if isNull tree.SelectedItem then None else Some(tree.SelectedItem.Tag :?> GroupApplicationNode)
    /// Groups show in order with no name; the settings file numbers them by their place, Group 1,
    /// Group 2…, which a deletion closes up.
    let renumber() =
        groups <- groups |> List.mapi(fun index group -> {group with name=Localization.plain (Strings.AppRules.newGroup (index+1))})
        rules <- rules |> List.map(fun rule ->
            match groups |> List.tryFind(fun group -> group.id=rule.groupId) with
            | Some group -> {rule with groupName=group.name}
            | None -> rule)
    /// Each named group's rules in the order of its chips, to act on the one whose menu is used.
    let chipRules = Collections.Generic.Dictionary<string,AppGroupingRule list>()
    /// The dragged groups' panel as folded or open: the heading says which, and the list shows only open.
    let showDragged () =
        draggedChevron.Open <- draggedOpen
        draggedCard.Visible <- draggedHeader.Visible && draggedOpen
    let reload selection =
        rebuilding <- true
        try
            for list in [tree;dragged] do
                for row in list.Roots do
                    for chip in row.Chips do
                        if not(isNull chip.Icon) then chip.Icon.Dispose()
                list.Roots.Clear()
            chipRules.Clear()
            let handMade = Services.program.handMadeGroups()
            // Older rules may contain only the upper-case matching key. Recover the file name
            // and icon without changing any settings just by opening this page.
            let knownPaths = lazy (
                let paths key =
                    match Services.settings.getValue key with
                    | :? Set2<string> as paths -> paths.items.list
                    | _ -> []
                (handMade |> List.collect(fun (_,_,members) -> members |> List.map(fun (app,_,_,_) -> app)))
                @ (rules |> List.map(fun rule -> rule.processPath)) @ paths "autoGroupingPaths" @ paths "includedPaths"
                |> List.filter Path.IsPathRooted)
            let resolvePath (app:string) =
                if Path.IsPathRooted app then app else
                fst (addMenu.Running app)
                |> Option.orElseWith(fun () -> knownPaths.Value |> List.tryFind(AppIdentity.same app))
                |> Option.defaultValue app
            rules <- rules |> List.map(fun rule -> {rule with processPath=resolvePath rule.processPath})
            // One row a group, in order and with no name, its apps in chips that are menus; the
            // Enabled box covers them all. A chip for some of an app's windows says which under
            // the app's name; hovering reveals the complete condition.
            for group in groups do
                let members = rules |> List.filter(fun rule -> rule.groupId=group.id)
                let enabled = members |> List.filter(fun rule -> rule.enabled) |> List.length
                // A group given a colour from a tab menu shows it as a dot where the group mark would be.
                let swatch = Theme.parseTabColor group.color |> Option.map(Theme.tabColor false)
                let row = TreeListItem("",Tag=GroupNode group.id,Glyph=(if swatch.IsSome then NoGlyph else GroupGlyph),Swatch=swatch,
                                       Checks=[|None;if members.IsEmpty then None else Some(enabled=members.Length)|],
                                       Mixed=[|false;enabled>0 && enabled<members.Length|],
                                       ChipAdd=true,Actions=Some [DeleteGlyph],AlwaysShowActions=true,
                                       ChipsDimmed=(not members.IsEmpty && enabled=0),ChipMenu=true,
                                       ChipDetails=(members |> List.exists AppGroupingRules.isConditioned))
                row.Chips <- members |> List.map(fun rule ->
                    let _,window = addMenu.Running rule.processPath
                    let note = describe rule
                    let detail =
                        if window |> Option.exists ApplicationNames.differentPermissions then
                            row.ChipDetails <- true
                            [tr Strings.AppRules.permissionHint;note] |> List.filter ((<>) "") |> String.concat " "
                        else note
                    { Faded=false; Note=detail; Text=ApplicationNames.label rule.processPath; Icon=ApplicationNames.icon rule.processPath window; Removable=false })
                chipRules.[group.id] <- members
                tree.Roots.Add(row)
            // Groups made by dragging tabs, kept after a restart closes their windows: shown in their
            // own panel, not edited here, and taken apart in one go. A row is only its apps, which a
            // name of its own (they cannot be renamed) would leave less room for.
            draggedCaption.Text <- tr (Strings.AppRules.handMadeHeading handMade.Length)
            draggedChevron.AccessibleName <- draggedCaption.Text
            draggedHeader.Visible <- not handMade.IsEmpty
            showDragged()
            handMade |> List.iter(fun (id,color,members) ->
                // A group given a colour shows it as a dot in place of its mark, as a group across apps does.
                let swatch = Theme.parseTabColor color |> Option.map(Theme.tabColor false)
                let paths = members |> List.map(fun (app,_,_,_) -> resolvePath app) |> List.filter(fun app -> AppIdentity.key app<>"") |> List.distinctBy AppIdentity.key
                let windows = members |> List.map(fun (_,_,hwnd,_) -> hwnd)
                let node = HandMadeNode(id,color,paths,windows)
                let row = TreeListItem("",Tag=node,Glyph=(if swatch.IsSome then NoGlyph else GroupGlyph),Swatch=swatch,IconTip=tr Strings.AppRules.handMadeGroups,
                                       Checks=[|None;None|],Actions=Some [(if paths.IsEmpty then NoGlyph else SaveTemplateGlyph);UngroupGlyph],AlwaysShowActions=true,ChipColumns=3,ActivateChips=true)
                row.Chips <- members |> List.map(fun (app,title,hwnd,status) ->
                    // An open window's own icon; a closed one's app icon in grey, as another of its
                    // windows shows it, else from where the app last ran or the settings know it to
                    // be, else a grey window.
                    let key = AppIdentity.key app
                    let icon =
                        if hwnd<>IntPtr.Zero then try ImgHelper.windowIcon (OS().windowFromHwnd hwnd) with _ -> None
                        else
                            let known() =
                                (if Path.IsPathRooted app then app::knownPaths.Value else knownPaths.Value)
                                |> List.filter(fun path -> AppIdentity.key path=key)
                                |> List.distinct
                                |> List.tryPick(fun path -> ApplicationNames.appIcon path None)
                            let found =
                                try
                                    match addMenu.Running app with
                                    | Some path,Some window -> ApplicationNames.appIcon path (Some window) |> Option.orElseWith known
                                    | None,Some window -> ImgHelper.appWindowIcon window |> Option.orElseWith known
                                    | Some path,None -> ApplicationNames.appIcon path None |> Option.orElseWith known
                                    | None,None -> known()
                                with _ -> None
                            Some(found |> Option.defaultWith(fun () -> ApplicationNames.glyphIcon WindowGlyph) |> ApplicationNames.grey)
                    // A closed window greyed; an open one it cannot take back after a restart says so.
                    let note =
                        match status with
                        | GroupRestoreStatus.Temporary -> tr Strings.AppRules.temporaryGroup
                        | GroupRestoreStatus.SharedTitle -> tr Strings.AppRules.notKept
                        | GroupRestoreStatus.PreviouslyShared -> tr Strings.AppRules.previousTitle
                        | GroupRestoreStatus.Unidentified -> tr Strings.AppRules.unidentifiedWindow
                        | GroupRestoreStatus.Remembered -> ""
                    { Faded=(hwnd=IntPtr.Zero); Note=note
                      Text=(if String.IsNullOrWhiteSpace title then key else title); Icon=Option.toObj icon; Removable=false })
                dragged.Roots.Add(row))
            tree.Rebuild()
            dragged.Rebuild()
            tree.SelectedItem <- tree.Roots
                                 |> Seq.tryFind(fun row -> selection=Some(row.Tag :?> GroupApplicationNode)) |> Option.toObj
        finally rebuilding <- false
        this.PerformLayout()
    let save (previous:AppGroupingRule list option) =
        renumber()
        let root = Services.settings.root
        root.["appGroupingRules"] <- AppGroupingRules.write rules
        root.["appGroupingTargets"] <- AppGroupingRules.writeTargets groups
        Services.settings.root <- root
        previous |> Option.iter(fun before ->
            // An app whose rule changed, in what it takes or where to, has its windows grouped
            // again; so has one whose rule was removed or turned off, so its windows leave the
            // group at once rather than at the next restart.
            let same (old:AppGroupingRule) (rule:AppGroupingRule) =
                old.id=rule.id && old.enabled && rule.enabled && old.processPath=rule.processPath && old.groupId=rule.groupId
                && old.field=rule.field && old.title=rule.title && old.alternatives=rule.alternatives && old.matchType=rule.matchType
            let changed = rules |> List.filter(fun rule -> rule.enabled && not(before |> List.exists(fun old -> same old rule)))
            let gone = before |> List.filter(fun old -> old.enabled && not(rules |> List.exists(fun rule -> same old rule)))
            changed@gone |> List.map(fun rule -> rule.processPath) |> Services.program.regroupApplications)
        Services.program.refresh()
        changed.Trigger(EventArgs.Empty)
    /// Keeps a rule as changed, its windows grouped again.
    let replaceRule (rule:AppGroupingRule) (changed:AppGroupingRule) =
        if changed<>rule then
            let previous = rules
            rules <- rules |> List.map(fun other -> if other.id=rule.id then changed else other)
            save (Some previous)
            reload (Some(GroupNode rule.groupId))
    /// Asks for a chip's condition on a field in a dialog: with the rule's own method and pattern
    /// when that is the field it has, else ready for a pattern. Cancelled, the rule stays.
    /// The field's value in each of the app's windows open now, the topmost first; the command
    /// line, read only when asked for, as its arguments, which is what the rule sees.
    let valuesOf (rule:AppGroupingRule) (field:RuleField) =
        try
            OS().windowsInZorder.toArray |> Array.choose(fun window ->
                try
                    if window.isWindow && Services.filter.isAppWindow(window.hwnd) && AppIdentity.same window.pid.processPath rule.processPath then
                        match field with
                        | WindowTitle -> Some window.text
                        | RuleField.TabTitle -> Some(Services.program.getWindowNameOverride window.hwnd |> Option.defaultValue (WindowTitle.tabName window.text))
                        | WindowClass -> Some window.className
                        | CommandLine -> Some(CommandLineText.arguments window.pid.commandLine)
                        | AppOnly -> None
                    else None
                with _ -> None)
            |> Array.map(fun value -> if isNull value then "" else value.Trim())
            |> List.ofArray
        with _ -> []
    let askCondition (rule:AppGroupingRule) (field:RuleField) =
        let kept = AppGroupingRules.isConditioned rule && rule.field=field
        let withCondition matchType pattern = {rule with field=field;title=pattern;alternatives=[];matchType=matchType}
        let values = valuesOf rule field
        let examples = values |> List.filter((<>) "") |> List.distinct |> List.truncate 8
        let examplesNote =
            if not examples.IsEmpty then Strings.AppRules.openWindowsNow
            elif values.IsEmpty then Strings.AppRules.noOpenWindows
            elif field=CommandLine then Strings.AppRules.noArguments
            else Strings.AppRules.noOpenWindows
        use dialog = new RuleConditionDialog(tr (Strings.AppRules.conditionFor (ApplicationNames.label rule.processPath) (tr (RuleField.label field))),
                                             tr (RuleField.label field),tr (RuleField.hint field),tr examplesNote,examples,
                                             (if kept then rule.matchType else 3),(if kept then String.concat Environment.NewLine (AppGroupingRules.patterns rule) else ""),
                                             (fun matchType pattern -> AppGroupingRules.problem (withCondition matchType pattern)))
        let result = match this.FindForm() with null -> dialog.ShowDialog() | owner -> dialog.ShowDialog(owner)
        if result=DialogResult.OK then
            match dialog.Patterns with
            | first::rest -> replaceRule rule {(withCondition dialog.MatchType first) with alternatives=rest}
            | [] -> ()
    /// What the chip's menu chose: the app's every window, kept at once, or a field to match on,
    /// asked for in a dialog.
    let pickCondition (rule:AppGroupingRule) index =
        let field = fields.[max 0 (min (fields.Length-1) index)]
        if field<>AppOnly then askCondition rule field
        else replaceRule rule {rule with field=AppOnly;title="";alternatives=[];matchType= -1}
    let delete() =
        match selected() with
        | Some(GroupNode id) ->
            let previous = rules
            groups <- groups |> List.filter(fun group -> group.id<>id)
            rules <- rules |> List.filter(fun rule -> rule.groupId<>id)
            save (Some previous)
            reload None
        | Some(HandMadeNode _) | None -> ()
    do
        addMenu.Owner <- this
        conditionMenu.Owner <- this
        addToGroup <- fun (groupId,paths) ->
            groups |> List.tryFind(fun group -> group.id=groupId) |> Option.iter(fun group ->
                let previous = rules
                for path in paths do
                    // The app's rule for its every window moves here; rules for some of its windows stay.
                    let forApp (rule:AppGroupingRule) = not (AppGroupingRules.isConditioned rule) && AppIdentity.same rule.processPath path
                    let existing = rules |> List.tryFind forApp
                    let rule = {id=existing |> Option.map(fun rule -> rule.id) |> Option.defaultWith(fun () -> Guid.NewGuid().ToString("N"));enabled=true;processPath=path;title="";alternatives=[];matchType= -1;field=AppOnly;groupId=group.id;groupName=group.name}
                    rules <- (rules |> List.filter(forApp >> not)) @ [rule]
                    // A group needs tabs, and the all-windows rule locks the app's row.
                    if not (Services.filter.getIsTabbingEnabledForProcess path) then Services.filter.setIsTabbingEnabledForProcess path true
                save (Some previous)
                reload (Some(GroupNode group.id)))
        this.fitToRows()
        tree.RowsChanged.Add(fun _ -> this.fitToRows())
        dragged.RowsChanged.Add(fun _ -> this.fitToRows())
        addGroup.Anchor <- AnchorStyles.Top ||| AnchorStyles.Right
        header.Controls.AddRange([|caption :> Control;help;addGroup|])
        caption.SizeChanged.Add(fun _ -> help.Location <- Point(caption.Right+Dpi.scale 10,caption.Top-Dpi.scale 2))
        help.Location <- Point(caption.Right+Dpi.scale 10,caption.Top-Dpi.scale 2)
        header.Resize.Add(fun _ -> addGroup.Location<-Point(max 0 (header.Width-addGroup.Width),0))
        // The dragged groups' heading: the name with its count, the chevron that folds the panel,
        // and what the panel is for on hover. A press anywhere on the heading folds or opens it.
        draggedHeader.Controls.AddRange([|draggedCaption :> Control;draggedChevron;draggedHelp|])
        let placeDraggedHeading () =
            draggedChevron.Location <- Point(draggedCaption.Right+Dpi.scale 4,draggedCaption.Top+(draggedCaption.Height-draggedChevron.Height)/2)
            draggedHelp.Location <- Point(draggedChevron.Right+Dpi.scale 4,draggedCaption.Top-Dpi.scale 2)
        draggedCaption.SizeChanged.Add(fun _ -> placeDraggedHeading())
        draggedCaption.MouseEnter.Add(fun _ ->
            draggedCaption.ForeColor <- if SystemInformation.HighContrast then SystemColors.HotTrack else (SettingsColors.current()).accentText)
        draggedCaption.MouseLeave.Add(fun _ -> draggedCaption.ForeColor <- (SettingsColors.current()).text)
        let toggleDragged () = this.DraggedOpen <- not draggedOpen
        for control in [draggedHeader :> Control;draggedCaption;draggedChevron] do control.Click.Add(fun _ -> toggleDragged())
        dragged.RowActions <- [SaveTemplateGlyph;UngroupGlyph]
        dragged.ExpandOnDoubleClick <- false
        dragged.SoftHighlight <- true
        dragged.ShowHeader <- false
        // Its rows never open: no room kept for a chevron, so the marks line up with App rules' chevrons.
        dragged.ShowExpanders <- false
        dragged.GlyphTips <- Map.ofList [UngroupGlyph,tr Strings.AppRules.ungroup; SaveTemplateGlyph,tr Strings.AppRules.saveRule]
        dragged.ChipInvoked.Add(fun (item,index) ->
            match item.Tag :?> GroupApplicationNode with
            | HandMadeNode(id,_,_,windows) ->
                let hwnd = windows.[index]
                if WinUserApi.IsWindow hwnd &&
                   (Services.program.handMadeGroups() |> List.exists(fun (token,_,members) ->
                       token=id && members |> List.exists(fun (_,_,current,_) -> current=hwnd))) then
                    Services.program.activateWindow hwnd
            | _ -> ())
        dragged.ActionInvoked.Add(fun (item,action) ->
            match item.Tag :?> GroupApplicationNode,action with
            | HandMadeNode(_,color,paths,_),0 when not paths.IsEmpty ->
                let existing = rules |> List.filter(fun rule ->
                    not (AppGroupingRules.isConditioned rule) && paths |> List.exists(AppIdentity.same rule.processPath))
                match existing |> List.map(fun rule -> rule.groupId) |> List.distinct with
                | [id] when existing.Length=paths.Length && existing |> List.forall(fun rule -> rule.enabled) ->
                    reload (Some(GroupNode id))
                    tree.EnsureVisible(tree.SelectedItem)
                | _ ->
                    let proceed = existing.IsEmpty ||
                                  (SettingsAlert.confirm AlertKind.Warning (tr Strings.AppRules.saveRule)
                                      (tr Strings.AppRules.moveRules) (tr Strings.Common.save) "" []).IsSome
                    if proceed then
                        let group : AppGroupingTarget = {id=Guid.NewGuid().ToString("N");name="";color=color}
                        groups <- groups @ [group]
                        addToGroup(group.id,paths)
                        tree.EnsureVisible(tree.SelectedItem)
            | HandMadeNode(id,_,_,_),1 ->
                Services.program.ungroupHandMade id
                reload None
            | _ -> ())
        tree.RowActions <- [DeleteGlyph]
        tree.ExpandOnDoubleClick <- false
        tree.SoftHighlight <- true
        tree.EmptyText <- tr Strings.AppRules.noGroups
        // Only names and buttons: a heading row would just say "Name".
        tree.ShowHeader <- false
        tree.ShowExpanders <- false
        tree.AllowChipMove <- true
        tree.ChipMoved.Add(fun (source,index,target) ->
            match source.Tag :?> GroupApplicationNode,target.Tag :?> GroupApplicationNode with
            | GroupNode fromId,GroupNode toId when fromId<>toId ->
                match chipRules.TryGetValue fromId with
                | true,members when index>=0 && index<members.Length ->
                    let previous = rules
                    let moved = members.[index]
                    rules <- (rules |> List.filter(fun rule -> rule.id<>moved.id)) @ [{moved with groupId=toId}]
                    save (Some previous)
                    reload (Some(GroupNode toId))
                | _ -> ()
            | _ -> ())
        tree.ChipAddTip <- tr Strings.AppRules.chooseApplication
        tree.ActionInvoked.Add(fun (item,action) ->
            match item.Tag :?> GroupApplicationNode,action with
            | GroupNode _,0 -> delete()
            | _ -> ())
        // The "+" after a group's apps lists the apps that can join it.
        tree.ChipAddInvoked.Add(fun item ->
            match item.Tag :?> GroupApplicationNode,tree.ChipAddBounds item with
            | GroupNode id,Some box ->
                // An app with a rule here for some of its windows can be added for all of them too.
                let members = rules |> List.filter(fun rule -> rule.groupId=id && not (AppGroupingRules.isConditioned rule)) |> List.map(fun rule -> rule.processPath)
                pickingFor <- Some id
                addMenu.OpenFresh(tree.RectangleToScreen(box),members)
            | _ -> ())
        addMenu.Picked.Add(fun path -> addPaths [path])
        // A chip is a menu of which of its app's windows the group takes: all, or those a field
        // matches, asked for in a dialog; and, set apart last, leaving the group.
        tree.ChipInvoked.Add(fun (item,index) ->
            match item.Tag :?> GroupApplicationNode,tree.ChipMenuBounds(item,index) with
            | GroupNode id,Some box ->
                match chipRules.TryGetValue id with
                | true,members when index<members.Length ->
                    let rule = members.[index]
                    menuRule <- Some rule
                    let labels = fields |> Array.map(fun field ->
                        if field=AppOnly then tr (RuleField.label field) else tr (Strings.AppRules.conditionChoice (tr (RuleField.label field))))
                    conditionMenu.Open(tree.RectangleToScreen(box),Array.append labels [|tr Strings.AppRules.removeFromGroup|],
                                       tr Strings.AppRules.menuHeading,[labels.Length],fields |> Array.findIndex ((=) rule.field))
                | _ -> ()
            | _ -> ())
        conditionMenu.Picked.Add(fun index ->
            menuRule |> Option.iter(fun rule ->
                if index<fields.Length then pickCondition rule index
                else
                    let previous = rules
                    rules <- rules |> List.filter(fun other -> other.id<>rule.id)
                    save (Some previous)
                    reload (Some(GroupNode rule.groupId))))
        // Groups made by hand change as tabs are dragged: shown again, the list catches up.
        this.VisibleChanged.Add(fun _ ->
            if this.Visible then
                addMenu.Scan()
                reload (selected()))
        this.HandleCreated.Add(fun _ -> addMenu.Scan())
        // Chips take their apps' icons from running windows once the scan finds them.
        addMenu.Scanned.Add(fun _ -> if not this.IsDisposed then reload (selected()))
        // A group dragged together while the page is open shows at once.
        let invoker = InvokerService.invoker
        let handMadeSubscription = Services.settings.notifyValue "rememberedGroups" (fun _ ->
            if not this.IsDisposed then
                invoker.asyncInvoke(fun () ->
                    if not this.IsDisposed then reload (selected())))
        this.Disposed.Add(fun _ -> handMadeSubscription.Dispose())
        // A group given a colour from a tab menu shows it here at once.
        let groupColorSubscription = Services.settings.notifyValue "appGroupingTargets" (fun _ ->
            if not this.IsDisposed then
                invoker.asyncInvoke(fun () ->
                    if not this.IsDisposed then this.Reload()))
        this.Disposed.Add(fun _ -> groupColorSubscription.Dispose())
        tree.KeyDown.Add(fun e -> if e.KeyCode=Keys.Delete then e.Handled<-true; delete())
        tree.CheckChanged.Add(fun (item,_,enabled) ->
            let previous = rules
            let matches rule = match item.Tag :?> GroupApplicationNode with GroupNode id -> rule.groupId=id | HandMadeNode _ -> false
            rules <- rules |> List.map(fun rule -> if matches rule then {rule with enabled=enabled} else rule)
            save (Some previous)
            reload (selected()))
        addGroup.Click.Add(fun _ ->
            // Numbered after the last: saving names it.
            let group : AppGroupingTarget = {id=Guid.NewGuid().ToString("N");name="";color=""}
            groups<-groups @ [group]
            save None
            reload (Some(GroupNode group.id)))
        for list,panel in [tree,card;dragged,draggedCard] do
            list.Tag <- "surface"
            list.Dock <- DockStyle.Fill
            panel.Controls.Add(list)
            panel.Paint.Add(fun e ->
                let palette = SettingsColors.current()
                e.Graphics.Clear(this.BackColor)
                e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                use shape = SettingsShapes.rounded (SettingsShapes.outlineRect panel.Width panel.Height) (SettingsShapes.overlayRadius())
                use fill = new SolidBrush(palette.surface)
                use border = new Pen(palette.border)
                e.Graphics.FillPath(fill,shape)
                e.Graphics.DrawPath(border,shape))
            panel.Resize.Add(fun _ -> panel.Invalidate())
        this.Controls.AddRange([|header :> Control;card;draggedHeader;draggedCard|])
        for control in [draggedHeader;draggedCard] do control.VisibleChanged.Add(fun _ -> this.fitToRows(); this.PerformLayout())
        this.Disposed.Add(fun _ ->
            (addMenu :> IDisposable).Dispose()
            (conditionMenu :> IDisposable).Dispose()
            for list in [tree;dragged] do
                for row in list.Roots do
                    for chip in row.Chips do
                        if not(isNull chip.Icon) then chip.Icon.Dispose())
        this.Resize.Add(fun _ -> this.PerformLayout())
        // Apps grouped before a group turned their tabs on, whose tabs were turned off since.
        for rule in rules do
            if rule.enabled && not (Services.filter.getIsTabbingEnabledForProcess rule.processPath) then
                Services.filter.setIsTabbingEnabledForProcess rule.processPath true
        reload None
    /// The dragged groups' panel's room: its heading, and its list up to six rows, while shown.
    member private this.draggedHeights =
        let gap = Dpi.scale 8
        (if draggedHeader.Visible then gap+Dpi.scale 36 else 0),
        (if draggedCard.Visible then gap+min (Dpi.scale 244) (2*Dpi.scale 6+dragged.ContentHeight) else 0)
    /// Only as tall as its rows need, from one row up to six; more rows scroll. The dragged
    /// groups' panel adds its own room under that.
    member private this.fitToRows() =
        if not(isNull header) then
            let rows = Dpi.scale tree.RowHeight
            let around = Dpi.scale 36+Dpi.scale 8+2*Dpi.scale 6
            let wanted = around+tree.ContentHeight
            let heading,list = this.draggedHeights
            let height = max (around+rows) (min (Dpi.scale 244) wanted)+heading+list
            if this.Height<>height then this.Height <- height
    member _.Changed = changed.Publish
    member _.AddMenu = addMenu
    member _.ConditionMenu = conditionMenu
    /// Whether the dragged groups' panel shows its list; kept in the settings file.
    member this.DraggedOpen
        with get() = draggedOpen
        and set(value) =
            if draggedOpen<>value then
                draggedOpen <- value
                let root = Services.settings.root
                root.["handMadeGroupsOpen"] <- JValue(value)
                Services.settings.root <- root
            showDragged()
            this.fitToRows()
            this.PerformLayout()
    member _.Reload() =
        groups <- Services.settings.getValue("appGroupingTargets") :?> AppGroupingTarget list
        rules <- Services.settings.getValue("appGroupingRules") :?> AppGroupingRule list
        reload (selected())
    override this.OnLayout(e) =
        base.OnLayout(e)
        if not(isNull header) then
            let width = max (Dpi.scale 120) this.ClientSize.Width
            header.Bounds<-Rectangle(0,0,width,Dpi.scale 36)
            let gap = Dpi.scale 8
            let top = header.Bottom+gap
            let heading,list = this.draggedHeights
            // As tall as the section leaves it: a fixed minimum ran past a one-row section's bottom
            // and cut off its rounded corners there.
            card.Bounds<-Rectangle(0,top,width,max 1 (this.Height-top-heading-list))
            if draggedHeader.Visible then
                draggedHeader.Bounds<-Rectangle(0,card.Bottom+gap,width,Dpi.scale 36)
                if draggedCard.Visible then draggedCard.Bounds<-Rectangle(0,draggedHeader.Bottom+gap,width,max 1 (list-gap))
