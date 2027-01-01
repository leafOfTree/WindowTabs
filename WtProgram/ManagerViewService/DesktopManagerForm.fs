namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

module SettingsWindowNative =
    [<System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode, EntryPoint="SendMessageW")>]
    extern IntPtr SetCue(IntPtr hwnd, int message, IntPtr wParam, string text)
    [<Literal>]
    let WM_DPICHANGED = 0x02E0
    [<Literal>]
    let WM_GETDPISCALEDSIZE = 0x02E4

/// Keep the settings HWNDs on the original monitor during the move. Even when their
/// layout is suspended, PerMonitorV2 visits every child twice on each crossing.
type private SettingsDpiMove(form:Form) =
    inherit NativeWindow()
    let original = form.DeviceDpi
    let size = form.ClientSize
    let minimum = form.MinimumSize
    let children = [ for child in form.Controls do if child.IsHandleCreated then yield child ]
    let mutable target = original
    let preview = new LayeredSurface()
    member _.Defer(dpi) = target <- dpi
    member this.Park(page:Control) =
        page.IsHandleCreated && WinUserApi.SetParent(page.Handle,this.Handle)<>IntPtr.Zero
    member private this.ReleaseIfEmpty() =
        if this.Handle<>IntPtr.Zero && WinUserApi.GetWindow(this.Handle,GetWindowConstants.GW_CHILD)=IntPtr.Zero then
            this.DestroyHandle()
    member this.RestorePage(page:Control) =
        if page.IsHandleCreated && not (isNull page.Parent) && page.Parent.IsHandleCreated &&
           WinUserApi.GetParent(page.Handle)=this.Handle then
            WinUserApi.SetParent(page.Handle,page.Parent.Handle) |> ignore
        this.ReleaseIfEmpty()
    member this.Restore() =
        try
            if this.Handle<>IntPtr.Zero then
                for child in List.rev children do
                    if child.IsHandleCreated && WinUserApi.GetParent(child.Handle)=this.Handle then
                        WinUserApi.SetParent(child.Handle,form.Handle) |> ignore
                this.ReleaseIfEmpty()
                form.ResumeLayout(false)
        finally preview.Dispose()
    member this.Start() =
        let mutable ok = false
        try
            if size.Width>0 && size.Height>0 && preview.CaptureClient(form.Handle,size) then
                let screen = Screen.FromHandle(form.Handle).Bounds
                let options = CreateParams(Style=WindowsStyles.WS_POPUP,
                                            ExStyle=(WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW),
                                            X=screen.Left+1,Y=screen.Top+1,Width=1,Height=1)
                try this.CreateHandle(options)
                with :? ComponentModel.Win32Exception -> ()
                if this.Handle<>IntPtr.Zero then
                    form.SuspendLayout()
                    ok <- children |> List.forall(fun child -> WinUserApi.SetParent(child.Handle,this.Handle)=form.Handle)
                    // The old monitor's minimum would clamp the preview on a smaller scale.
                    if ok then form.MinimumSize <- Size.Empty
            ok
        finally
            if not ok then this.Restore()
    member _.Paint(e:PaintEventArgs) =
        let dc = e.Graphics.GetHdc()
        let painted =
            try preview.PaintOpaque(dc,form.ClientSize)
            finally e.Graphics.ReleaseHdc(dc)
        if not painted then e.Graphics.Clear(form.BackColor)
    member this.Finish(prepare) =
        if target=original then
            this.Restore()
            form.MinimumSize <- minimum
            if form.ClientSize<>size then form.PerformLayout()
            form.Invalidate(true)
        else
            // Keep the preview on screen until every control has its final size.
            let hwnd = form.Handle
            let redraw on = WinUserApi.SendMessage(hwnd,WindowMessages.WM_SETREDRAW,IntPtr(if on then 1 else 0),IntPtr.Zero) |> ignore
            let visible = WinUserApi.IsWindowVisible(hwnd)
            if visible then redraw false
            try
                try prepare this
                finally this.Restore()
                // The final bounds include snapping and any movement beyond the seam.
                let mutable rect = RECT.FromRectangle(form.Bounds)
                WinUserApi.SendMessage(hwnd,SettingsWindowNative.WM_DPICHANGED,target ||| (target <<< 16),&rect) |> ignore
            finally
                if visible && form.IsHandleCreated && form.Handle=hwnd then
                    redraw true
                    // Include the frame and the child windows in the repaint.
                    WinUserApi.RedrawWindow(hwnd,IntPtr.Zero,IntPtr.Zero,0x0400 ||| 0x0080 ||| 0x0004 ||| 0x0001) |> ignore

/// Panels and labels do not normally take focus when clicked, so clear search
/// focus before dispatching a click elsewhere inside the settings window.
type SettingsSearchFocusFilter(form:Form, search:TextBox, results:Control) =
    interface IMessageFilter with
        member _.PreFilterMessage(message:byref<Message>) =
            if message.Msg=0x201 || message.Msg=0x204 || message.Msg=0x207 || message.Msg=0xA1 then
                let target = Control.FromHandle(message.HWnd)
                if not (obj.ReferenceEquals(target,search)) && not (obj.ReferenceEquals(target,results)) && not (results.Contains(target)) then
                    results.Hide()
                    if search.Focused then form.ActiveControl <- null
            false
/// Raises Rescaled once WinForms has rescaled the window for a monitor with another scale;
/// DpiChanged comes before.
type SettingsWindow() =
    inherit Form()
    let rescaled = Event<EventArgs>()
    let dropping = Event<Control -> unit>()
    let parked = Collections.Generic.Dictionary<Control,SettingsDpiMove>()
    let prepare (move:SettingsDpiMove) =
        dropping.Trigger(fun page ->
            if not (parked.ContainsKey(page)) && move.Park(page) then parked.Add(page,move))
    let mutable moving = false
    let mutable crossing : SettingsDpiMove option = None
    member internal _.Dropping = dropping.Publish
    member internal _.RestorePage(page:Control) =
        match parked.TryGetValue(page) with
        | true,move ->
            parked.Remove(page) |> ignore
            move.RestorePage(page)
        | _ -> ()
    member _.Rescaled = rescaled.Publish
    override this.WndProc(message:Message byref) =
        match message.Msg,crossing with
        // Border resizing enters the same modal loop but needs live layout.
        | WindowMessages.WM_MOVING,_ ->
            moving <- true
            base.WndProc(&message)
        | SettingsWindowNative.WM_GETDPISCALEDSIZE,None when moving ->
            let move = SettingsDpiMove(this)
            if move.Start() then crossing <- Some move
            base.WndProc(&message)
        | SettingsWindowNative.WM_DPICHANGED,Some move ->
            move.Defer(int message.WParam &&& 0xffff)
            message.Result <- IntPtr.Zero
        | WindowMessages.WM_DESTROY,pending ->
            moving <- false
            crossing <- None
            for page in List.ofSeq parked.Keys do this.RestorePage(page)
            pending |> Option.iter(fun move -> move.Restore())
            base.WndProc(&message)
        | _ -> base.WndProc(&message)
    override this.OnPaintBackground(e) =
        match crossing with
        | Some move -> move.Paint(e)
        | None -> base.OnPaintBackground(e)
    override this.OnResize(e) =
        base.OnResize(e)
        if crossing.IsSome then this.Invalidate()
    override this.OnResizeEnd(e) =
        let change = crossing
        crossing <- None
        moving <- false
        try change |> Option.iter(fun pending -> pending.Finish(prepare))
        finally base.OnResizeEnd(e)
    override this.OnDpiChanged(e) =
        base.OnDpiChanged(e)
        rescaled.Trigger(EventArgs.Empty)
/// Page metadata is available without constructing native controls or loading application data.
type SettingsPageRegistration(key:SettingsViewType, title:string, create:unit -> ISettingsView) =
    let view = lazy(create())
    member _.key = key
    member _.title = title
    member _.isCreated = view.IsValueCreated
    member _.control = view.Value.control

type DesktopManagerForm(?views:ISettingsView list, ?viewFactories:(SettingsViewType * string * (unit -> ISettingsView)) list) =
    let pages =
        match views,viewFactories with
        | Some pages,_ -> pages |> List.map(fun page -> SettingsPageRegistration(page.key,page.title,fun () -> page))
        | _,Some factories -> factories |> List.map(fun (key,title,create) -> SettingsPageRegistration(key,title,create))
        | _ -> [
            SettingsPageRegistration(GeneralSettings,tr Strings.Pages.general,fun () -> GeneralView() :> ISettingsView)
            SettingsPageRegistration(AppearanceSettings,tr Strings.Pages.appearance,fun () -> AppearanceView() :> ISettingsView)
            SettingsPageRegistration(HotKeySettings,tr Strings.Pages.shortcuts,fun () -> HotKeyView() :> ISettingsView)
            SettingsPageRegistration(MouseGestureSettings,tr Strings.Pages.mouseGestures,fun () -> MouseGestureView() :> ISettingsView)
            SettingsPageRegistration(ProgramSettings,tr Strings.Pages.appRules,fun () -> ProgramView() :> ISettingsView)
            SettingsPageRegistration(SettingsViewType.LayoutSettings,tr Strings.Pages.workspaces,fun () -> WorkspaceView() :> ISettingsView)
            SettingsPageRegistration(DiagnosticsSettings,tr Strings.Pages.diagnostics,fun () -> DiagnosticsView() :> ISettingsView) ]
    let mutable activePage = pages.Head.key
    let mutable suppressSearch = false
    /// Goes to a setting as a search result does; set once the search is built.
    let mutable navigate : SettingDefinition -> unit = ignore
    let themedPages = Collections.Generic.HashSet<SettingsViewType>()
    let form = new SettingsWindow(Text=tr Strings.SettingsWindow.title,AccessibleName=tr Strings.SettingsWindow.title,Font=SettingsUi.bodyFont())
    do SettingsUi.hideCaptionText form
    let navigation = new Panel(Dock=DockStyle.Left,Width=Dpi.scale 208,Padding=Padding(Dpi.scale 12),Tag="sidebar")
    let links = new TableLayoutPanel(Dock=DockStyle.Top,AutoSize=true,ColumnCount=1)
    let body = new Panel(Dock=DockStyle.Fill)
    let host = new Panel(Dock=DockStyle.Fill)
    let search = new TextBox(Font=SettingsUi.bodyFont(),BorderStyle=BorderStyle.None,
                             AccessibleName=tr Strings.SettingsWindow.searchSettings,Tag="search-input")
    let searchResults = new SettingsSearchResults(Visible=false,AccessibleName=tr Strings.SettingsWindow.searchSuggestions)
    // Each language names itself, so the list stays readable whatever is selected.
    let languageChoice =
        let languages = Array.ofList Localization.preferences
        let choice = SettingsUi.choice (SettingsBindings.labels "language")
        choice.Name <- "language"
        choice.AccessibleName <- tr Strings.Settings.language.caption
        let compactLabel() =
            let current = Localization.current()
            Localization.languages |> Array.pick (fun (code,_,label) -> if code=current then Some label else None)
        choice.CompactLabel <- compactLabel
        let textWidth = TextRenderer.MeasureText(compactLabel(),choice.Font,Size.Empty,TextFormatFlags.NoPrefix).Width
        let textLeft = Dpi.scale 8 + Dpi.scale 14 + Dpi.scale 5
        choice.Size <- Size(max (Dpi.scale 56) (textLeft + textWidth),Dpi.scale 28)
        choice.SelectedIndex <- languages |> Array.tryFindIndex ((=) (Services.settings.getValue("language") :?> string)) |> Option.defaultValue 0
        choice.SelectedIndexChanged.Add(fun _ ->
            if choice.SelectedIndex >= 0 then Services.settings.setValue("language",box languages.[choice.SelectedIndex]))
        choice
    let searchFocusFilter = new SettingsSearchFocusFilter(form,search,searchResults) :> IMessageFilter
    let results = new SettingsChoiceList(BorderStyle=BorderStyle.None,
                             Font=SettingsUi.bodyFont(),IntegralHeight=false,
                             DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Dpi.scale 48,Cursor=Cursors.Hand,
                             AccessibleName=tr Strings.SettingsWindow.searchResults)
    // More results than fit scroll with the settings scrollbar, not the system one.
    let resultsFrame = new SettingsListFrame(results,Dock=DockStyle.Fill)
    let emptyResults = new Label(Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Tag="muted",
                                 Text=tr Strings.SettingsWindow.noMatches)
    let captions key fallback = tr (Strings.Pages.title key)
    let buttons = pages |> List.map (fun page ->
        let button = new SettingsNavigationButton(page.key,Text=captions page.key page.title,Font=SettingsUi.bodyFont())
        button.TextAlign <- ContentAlignment.MiddleLeft
        button.AutoSize <- false
        button.Height <- Dpi.scale 38
        button.Dock <- DockStyle.Top
        button.Margin <- Padding(0,Dpi.scale 1,0,Dpi.scale 1)
        button.Tag <- "nav"
        page,button)
    let select key =
        searchResults.Hide()
        match pages |> List.tryFind (fun page -> page.key=key) with
        | None -> ()
        | Some page ->
            if activePage=key && page.isCreated && page.control.Parent=host && page.control.Visible then () else
                // Construct before suspending layout: a failed page must not freeze navigation.
                let nextControl = page.control
                // A new page is themed and laid out before it has windows, which then open in place.
                if nextControl.Parent<>host && not (themedPages.Contains(key)) then
                    SettingsUi.apply nextControl
                    themedPages.Add(key) |> ignore
                form.RestorePage(nextControl)
                match nextControl with
                | :? SettingsPage as settingsPage -> settingsPage.Prepare(host.DisplayRectangle.Size)
                | _ -> ()
                host.SuspendLayout()
                try
                    nextControl.Dock <- DockStyle.Fill
                    if nextControl.Parent<>host then host.Controls.Add(nextControl)
                    // A hidden page keeps its old size; given the new one first, it lays out once.
                    elif not nextControl.Visible then nextControl.Bounds <- host.DisplayRectangle
                    for control in host.Controls do control.Visible <- (control=nextControl)
                    nextControl.BringToFront()
                    activePage <- key
                    for other,button in buttons do
                        let tag = if other.key=key then "nav-active" else "nav"
                        if string button.Tag<>tag then
                            button.Tag <- tag
                            button.Invalidate()
                    if not (themedPages.Contains(key)) then
                        SettingsUi.apply nextControl
                        themedPages.Add(key) |> ignore
                finally host.ResumeLayout(true)
                match nextControl with
                | :? SettingsPage as settingsPage -> settingsPage.ReleaseLayout()
                | _ -> ()
    do
        form.AutoScaleDimensions <- SizeF(float32(Dpi.value()),float32(Dpi.value()))
        form.AutoScaleMode <- AutoScaleMode.Dpi
        let minimum() = Size(Dpi.scale 840,Dpi.scale 580)
        let settingsPages() = pages |> List.choose(fun page ->
            if page.isCreated then (match page.control with :? SettingsPage as p -> Some p | _ -> None) else None)
        form.Dropping.Add(fun park ->
            // Keep inactive HWNDs at their original DPI until the page is selected.
            for page in settingsPages() do
                page.HoldForDpi(form.DeviceDpi)
                if page.Parent=host && not page.Visible then park page)
        form.Rescaled.Add(fun _ ->
            form.MinimumSize <- minimum()
            for page in settingsPages() do page.ReleaseLayout())
        if DebugLog.enabled then
            // Distinguish a slow rescale from delayed mouse input during a same-scale move.
            let delayed() = int64 (RuntimeMetrics.mouseDelay.summary().["over100ms"])
            let scaling = Diagnostics.Stopwatch()
            let mutable initial,late,changes,sizes = 0,0L,0,0
            form.ResizeBegin.Add(fun _ ->
                initial <- Dpi.value()
                late <- delayed()
                changes <- 0
                sizes <- 0
                scaling.Reset())
            form.DpiChanged.Add(fun _ -> changes <- changes+1; scaling.Start())
            form.Rescaled.Add(fun _ -> scaling.Stop())
            form.SizeChanged.Add(fun _ -> sizes <- sizes+1)
            form.ResizeEnd.Add(fun _ ->
                let line = sprintf "Settings move/resize: DPI %d to %d, %d changes, %d ms scaling, %d sizes, %d mouse events over 100 ms"
                                initial (Dpi.value()) changes scaling.ElapsedMilliseconds sizes (delayed()-late)
                ThreadHelper.queueBackground(fun () -> DebugLog.write line))
        form.DpiChanged.Add(fun e ->
            Dpi.set e.DeviceDpiNew
            for page in settingsPages() do page.HoldForDpi(e.DeviceDpiOld)
            searchResults.Hide()
            results.ItemHeight <- Dpi.scale 48
            form.Invalidate(true))
        form.StartPosition <- FormStartPosition.CenterScreen
        form.FormBorderStyle <- FormBorderStyle.Sizable
        form.Padding <- Padding.Empty
        form.MinimumSize <- minimum()
        form.Size <- SettingsUi.defaultWindowSize()
        form.Icon <- Services.openIcon(ThemeService.appIconName)
        let searchBox = new SettingsSearchBox(search,Width=Dpi.scale 164,Height=Dpi.scale 36,
                                  Margin=Padding(0,Dpi.scale 4,0,Dpi.scale 16))
        search.HandleCreated.Add(fun _ ->
            SettingsWindowNative.SetCue(search.Handle,0x1501,IntPtr.Zero,tr Strings.SettingsWindow.search) |> ignore)
        SettingsUi.add links searchBox
        for page,button in buttons do
            SettingsUi.add links button
            button.Click.Add(fun _ ->
                suppressSearch <- true
                search.Clear()
                suppressSearch <- false
                select page.key)
        let footer = new Panel(Dock=DockStyle.Bottom,Height=Dpi.scale 72,
                               Padding=Padding(Dpi.scale 4,Dpi.scale 12,0,Dpi.scale 8))
        let brand = new Label(Text="WindowTabs",Font=SettingsUi.sectionFont(),AutoSize=false,
                              Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false)
        // WinForms leaves a font set on the label at the old scale; it takes the new one's.
        form.Rescaled.Add(fun _ -> brand.Font <- SettingsUi.sectionFont())

        let mutable versionHovered = false
        let version =
            { new Button(Text=sprintf "v%s" AssemblyInfo.informationalVersion,AutoSize=false,
                         Dock=DockStyle.Left,Tag="muted",UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                         Name="version-link",Cursor=languageChoice.Cursor,AccessibleRole=AccessibleRole.PushButton,
                         FlatStyle=FlatStyle.Flat,AccessibleDescription=tr Strings.Diagnostics.releases) with
                override this.OnMouseEnter(e) = base.OnMouseEnter(e); versionHovered <- true; this.Invalidate()
                override this.OnMouseLeave(e) = base.OnMouseLeave(e); versionHovered <- false; this.Invalidate()
                override this.OnGotFocus(e) = base.OnGotFocus(e); this.Invalidate()
                override this.OnLostFocus(e) = base.OnLostFocus(e); this.Invalidate()
                override this.OnPaintBackground(e) = ()
                override this.OnPaint(e) =
                    let palette = SettingsColors.current()
                    let graphics = e.Graphics
                    graphics.Clear(if isNull this.Parent then palette.background else this.Parent.BackColor)
                    graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    if (versionHovered || this.Focused) && this.Enabled then
                        use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
                        use fill = new SolidBrush(palette.selection)
                        graphics.FillPath(fill,shape)
                    let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis
                    let size = min (Dpi.scale 16) this.Height
                    let room = if UpdateDialog.available() then size + Dpi.scale 4 else 0
                    let bounds = Rectangle(0,0,max 0 (this.Width-room),this.Height)
                    TextRenderer.DrawText(graphics,this.Text,this.Font,bounds,
                        (if versionHovered && this.Enabled then palette.text else palette.muted),flags)
                    if UpdateDialog.available() then
                        let x = min bounds.Width (TextRenderer.MeasureText(graphics,this.Text,this.Font).Width) + Dpi.scale 2
                        let badge = Rectangle(x,(this.Height-size)/2,size,size)
                        use fill = new SolidBrush(palette.accent)
                        graphics.FillEllipse(fill,badge)
                        let unit = float32 size / 20.f
                        let point x y = PointF(float32 badge.X + x*unit,float32 badge.Y + y*unit)
                        use stroke = new Pen(palette.onAccent,1.6f*unit,
                                             StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round,
                                             LineJoin=Drawing2D.LineJoin.Round)
                        graphics.DrawLine(stroke,point 10.f 4.5f,point 10.f 11.f)
                        graphics.DrawLines(stroke,[|point 7.5f 8.5f;point 10.f 11.f;point 12.5f 8.5f|])
                        graphics.DrawLines(stroke,[|point 5.f 11.f;point 5.f 13.5f;point 6.f 14.5f
                                                    point 14.f 14.5f;point 15.f 13.5f;point 15.f 11.f|]) }
        version.FlatAppearance.BorderSize <- 0
        let updateHint = SettingsHover(version,tr Strings.Updates.available,enabled=false)
        let updateTitle = if SettingsCatalog.packaged then Strings.Updates.store else Strings.Updates.title
        let normalHint = SettingsHover(version,tr updateTitle)
        let versionRow = new Panel(Dock=DockStyle.Fill)
        let sizeVersion() =
            let badge = if UpdateDialog.available() then Dpi.scale 20 else 0
            let text = TextRenderer.MeasureText(version.Text,version.Font).Width
            version.Width <- min versionRow.ClientSize.Width (text+badge+Dpi.scale 5)
        versionRow.SizeChanged.Add(fun _ -> sizeVersion())
        version.TextChanged.Add(fun _ -> sizeVersion())
        version.FontChanged.Add(fun _ -> sizeVersion())
        form.Rescaled.Add(fun _ -> sizeVersion())
        let updateVersion() =
            sizeVersion()
            updateHint.Enabled <- UpdateDialog.available()
            normalHint.Enabled <- not (UpdateDialog.available())
            version.Invalidate()
            version.AccessibleDescription <- tr (if UpdateDialog.available() then Strings.Updates.available else updateTitle)
        updateVersion()
        let updateSubscription = UpdateDialog.changed.Publish.Subscribe(fun () -> updateVersion())
        version.Disposed.Add(fun _ -> updateSubscription.Dispose())
        version.Click.Add(fun _ -> UpdateDialog.show form)

        // Leave the full sidebar width for versions with a preview suffix.
        languageChoice.Dock <- DockStyle.Right
        let brandRow = new Panel(Dock=DockStyle.Top,Height=Dpi.scale 28)
        brandRow.Controls.Add(brand)
        brandRow.Controls.Add(languageChoice)
        versionRow.Controls.Add(version)
        footer.Controls.Add(versionRow)
        footer.Controls.Add(brandRow)
        navigation.Controls.Add(links)
        navigation.Controls.Add(footer)
        // A rule between the sidebar and the page: both in the page's colour, it keeps them apart.
        navigation.Paint.Add(fun e ->
            use border = new Pen((SettingsColors.current()).border)
            e.Graphics.DrawLine(border,navigation.ClientSize.Width-1,0,
                                navigation.ClientSize.Width-1,navigation.ClientSize.Height))
        body.Controls.Add(host)
        form.Controls.Add(body)
        form.Controls.Add(navigation)
        form.Controls.Add(searchResults)

        // What has a row here: a setting the palette alone offers is not listed.
        let findSettings =
            SettingsCatalog.all
            |> List.filter(fun item -> SettingsCatalog.inSettingsWindow item && pages |> List.exists(fun page -> page.key=item.page))
            |> SettingsCatalog.createSearch
        let mutable matches : SettingDefinition array = [||]
        searchResults.Controls.Add(resultsFrame)
        searchResults.Controls.Add(emptyResults)
        let drawMatch (graphics:Graphics) (text:string) font (bounds:Rectangle) color =
            let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine
            let width (part:string) = TextRenderer.MeasureText(graphics,part,font,Size(Int32.MaxValue,bounds.Height),flags).Width
            // Drawn in pieces, so EndEllipsis cannot shorten it: cut where an ellipsis still fits.
            let text =
                if width text<=bounds.Width then text
                else
                    let rec fit fits tooLong =
                        if tooLong-fits<=1 then fits
                        else
                            let middle = (fits+tooLong)/2
                            if width (text.Substring(0,middle)+"…")<=bounds.Width then fit middle tooLong else fit fits middle
                    text.Substring(0,fit 0 text.Length).TrimEnd()+"…"
            let ranges = SettingsCatalog.matchRanges (search.Text.Trim()) text
            let state = graphics.Save()
            graphics.SetClip(bounds)
            try
                let mutable x = bounds.Left
                let mutable start = 0
                while start<text.Length do
                    let highlighted i = ranges |> Array.exists(fun (offset,length) -> i>=offset && i<offset+length)
                    let active = highlighted start
                    let mutable finish = start+1
                    while finish<text.Length && highlighted finish=active do finish <- finish+1
                    let part = text.Substring(start,finish-start)
                    let size = TextRenderer.MeasureText(graphics,part,font,Size(Int32.MaxValue,bounds.Height),flags)
                    TextRenderer.DrawText(graphics,part,font,Point(x,bounds.Top),
                        (if active then (SettingsColors.current()).accentText else color),flags)
                    x <- x+size.Width
                    start <- finish
            finally graphics.Restore(state)
        results.DrawItem.Add(fun e ->
            if e.Index>=0 && e.Index<matches.Length then
                let item = matches.[e.Index]
                let p = SettingsColors.current()
                let selected = (e.State &&& DrawItemState.Selected) <> enum 0
                use background = new SolidBrush(if selected then p.selection else p.surface)
                e.Graphics.FillRectangle(background,e.Bounds)
                let left = e.Bounds.Left+Dpi.scale 14
                let right = e.Bounds.Width-Dpi.scale 28
                drawMatch e.Graphics (tr item.text.caption) (SettingsUi.rowFont())
                    (Rectangle(left,e.Bounds.Top+Dpi.scale 7,right,Dpi.scale 23)) p.text
                // The language picker is in the sidebar, on every page, not on General.
                let context = tr (SettingsCatalog.searchContext item)
                let evidence = SettingsCatalog.searchEvidence (search.Text.Trim()) item
                drawMatch e.Graphics (String.concat " · " (context::evidence))
                    (SettingsUi.bodyFont()) (Rectangle(left,e.Bounds.Top+Dpi.scale 27,right,Dpi.scale 19)) p.muted
                ())
        let styleSearch() =
            let p = SettingsColors.current()
            results.BackColor <- p.surface
            emptyResults.BackColor <- p.surface
            emptyResults.ForeColor <- p.muted
            searchResults.Invalidate(true)
        let showSearch() =
            let anchor = form.PointToClient(searchBox.PointToScreen(Point(0,searchBox.Height+Dpi.scale 4)))
            let width = min (Dpi.scale 360) (form.ClientSize.Width-anchor.X-Dpi.scale 12)
            let available = max 0 (form.ClientSize.Height-anchor.Y-Dpi.scale 12)
            let count = max 1 (min 6 matches.Length)
            let height = min available (count*results.ItemHeight+searchResults.Padding.Vertical)
            searchResults.Bounds <- Rectangle(anchor.X,anchor.Y,width,height)
            styleSearch()
            searchResults.Visible <- height>results.ItemHeight
            searchResults.BringToFront()
        let updateSearch() =
            let query = search.Text.Trim()
            if query = "" then
                searchResults.Hide()
            else
                matches <- findSettings query
                results.BeginUpdate()
                try
                    results.Items.Clear()
                    results.Items.AddRange(matches |> Array.map(fun item -> box(tr item.text.caption)))
                finally results.EndUpdate()
                emptyResults.Visible <- matches.Length=0
                resultsFrame.Visible <- matches.Length>0
                if matches.Length>0 then results.SelectedIndex <- 0
                showSearch()
        let navigateTo (item:SettingDefinition) =
                // The language picker lives in the sidebar footer, not on a page.
                if item.id="language" then
                    languageChoice.Select()
                    SettingsUi.flash languageChoice
                else
                    select item.page
                    let page = pages |> List.find(fun page -> page.key=item.page)
                    // A collapsed setting is reached through the one that would show it.
                    let rec find id =
                        match page.control.Controls.Find(id,true) |> Array.tryHead with
                        | Some control when (match control.Parent with :? SettingsRow as row -> row.Collapsed | _ -> false) ->
                            SettingsCatalog.parent id |> Option.bind find |> Option.orElse (Some control)
                        | found -> found
                    let target = find item.id
                    match target with
                    | Some control ->
                        match page.control with
                        | :? SettingsPage as settingsPage ->
                            // The whole row goes to the middle of the page, where its highlight shows.
                            let rec rowOf (item:Control) =
                                if isNull item then control elif item :? SettingsRow then item else rowOf item.Parent
                            settingsPage.center(rowOf control)
                        | _ -> ()
                        control.Select()
                        SettingsUi.flash control
                    | None -> page.control.SelectNextControl(null,true,true,true,false) |> ignore
        navigate <- navigateTo
        let navigateResult() =
            searchResults.Hide()
            let selected = results.SelectedIndex
            if selected>=0 && selected<matches.Length then
                let item = matches.[selected]
                suppressSearch <- true
                search.Clear()
                suppressSearch <- false
                navigateTo item
        results.MouseClick.Add(fun e ->
            if e.Button=MouseButtons.Left && results.IndexFromPoint(e.Location)>=0 then navigateResult())
        results.MouseMove.Add(fun e ->
            let index = results.IndexFromPoint(e.Location)
            if index>=0 && index<>results.SelectedIndex then results.SelectedIndex <- index)
        results.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Enter then navigateResult(); e.SuppressKeyPress <- true)
        search.KeyDown.Add(fun e ->
            if (e.KeyCode=Keys.Down || e.KeyCode=Keys.Up) && search.Text.Trim()<>"" then
                if not searchResults.Visible then updateSearch()
                elif results.Items.Count>0 then
                    let step = if e.KeyCode=Keys.Down then 1 else -1
                    results.SelectedIndex <- max 0 (min (results.Items.Count-1) (results.SelectedIndex+step))
                e.SuppressKeyPress <- true
            elif e.KeyCode=Keys.Enter && searchResults.Visible then
                navigateResult()
                e.SuppressKeyPress <- true)
        search.TextChanged.Add(fun _ -> if not suppressSearch then updateSearch())
        search.Enter.Add(fun _ -> if search.Text.Trim()<>"" then updateSearch())
        search.MouseClick.Add(fun _ -> if search.Text.Trim()<>"" && not searchResults.Visible then updateSearch())
        form.Deactivate.Add(fun _ -> searchResults.Hide())
        form.Resize.Add(fun _ -> if searchResults.Visible then showSearch())
        search.LostFocus.Add(fun _ ->
            if form.IsHandleCreated && not form.IsDisposed then
                form.BeginInvoke(Action(fun () ->
                    if not form.IsDisposed && not search.Focused && not searchResults.ContainsFocus then
                        searchResults.Hide())) |> ignore)
        form.KeyPreview <- true
        Application.AddMessageFilter(searchFocusFilter)
        form.KeyDown.Add(fun e ->
            if e.Control && e.KeyCode=Keys.F then
                search.Focus() |> ignore
                search.SelectAll()
                e.SuppressKeyPress <- true
            elif e.KeyCode=Keys.Escape && (search.Focused || searchResults.ContainsFocus) then
                if searchResults.Visible then searchResults.Hide()
                else search.Clear()
                e.SuppressKeyPress <- true)
        select (if pages |> List.exists (fun page -> page.key=GeneralSettings) then GeneralSettings else pages.Head.key)
        SettingsUi.apply form
        form.HandleCreated.Add(fun _ -> SettingsUi.apply form)
        let mutable lastPalette = SettingsUi.palette()
        ThemeBinding.watch form (fun () ->
            let palette = SettingsUi.palette()
            if palette <> lastPalette then
                lastPalette <- palette
                themedPages.Clear()
                SettingsUi.apply form
                styleSearch()
                themedPages.Add(activePage) |> ignore)
        form.Disposed.Add(fun _ ->
            form.Icon.Dispose()
            Application.RemoveMessageFilter(searchFocusFilter)
            searchResults.Dispose()
            match views with
            | Some supplied -> for page in supplied do page.control.Dispose()
            | None ->
                for page in pages do
                    if page.isCreated then page.control.Dispose())
    /// Restored and in front. Asked for from the palette, a key or the command line, another
    /// app is in front by then, and Windows ignores a plain Activate from behind it.
    member private _.bringToFront() =
        if form.WindowState=FormWindowState.Minimized then form.WindowState <- FormWindowState.Normal
        form.Show()
        OS().windowFromHwnd(form.Handle).setForeground(true)
        form.Activate()
    member this.show() = this.bringToFront()
    member this.showView(view) =
        select view
        this.bringToFront()
    /// The window on a setting's page, scrolled to the setting and lit, as from the search.
    member this.showSetting(id) =
        this.bringToFront()
        SettingsCatalog.all |> List.tryFind(fun item -> item.id=id) |> Option.iter navigate
    member _.window = form :> Form
    member _.activeView = activePage
