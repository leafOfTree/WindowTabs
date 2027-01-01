namespace Bemo
open System
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms
open Bemo.Win32
open Bemo.Win32.Forms

/// CPU-generated alpha pixels are independent of owner handles and theme.
/// Keep at most four layouts / 8 MiB; each helper owns its native bitmap.
module TaskSwitchShadowCache =
    let private gate = obj()
    let mutable private cached : ((int*int*int)*byte[]) list = []
    let private create dpi width height =
        let padding = Dpi.scaleAt dpi 28
        let radius = float (Dpi.scaleAt dpi 12)
        let offset = float (Dpi.scaleAt dpi 6)
        let sigma = float (Dpi.scaleAt dpi 10)
        let w,h = width+padding*2,height+padding*2
        let halfW,halfH = float width/2.0,float height/2.0
        let distance x y =
            let dx,dy = abs(x-halfW)-(halfW-radius),abs(y-halfH)-(halfH-radius)
            sqrt(max dx 0.0 ** 2.0 + max dy 0.0 ** 2.0) + min (max dx dy) 0.0 - radius
        let pixels = Array.zeroCreate<byte> (w*h*4)
        let draw y x py =
            let px = float(x-padding)+0.5
            // The owned window sits above its owner, so leave the body transparent.
            if distance px py >= 0.0 then
                let d = max 0.0 (distance px (py-offset))
                let fade = min 1.0 (float (min (min x (w-1-x)) (min y (h-1-y))) / float (max 1 (Dpi.scaleAt dpi 4)))
                pixels.[(y*w+x)*4+3] <- byte (Math.Round(48.0 * exp(-d*d/(2.0*sigma*sigma)) * fade))
        for y in 0..h-1 do
            let py = float(y-padding)+0.5
            // The rounded rectangle's interior is transparent in the shadow.
            // Only its exterior and corner bands need distance calculations.
            let left,right =
                if float width>=radius*2.0 && float height>=radius*2.0 && py>=0.0 && py<float height then
                    if py>=radius && py<float height-radius then padding,padding+width
                    else padding+int radius,padding+width-int radius
                else 0,0
            for x in 0..left-1 do draw y x py
            for x in right..w-1 do draw y x py
        pixels
    let get dpi width height =
        lock gate (fun () ->
            let key = dpi,width,height
            match cached |> List.tryFind(fun (existing,_) -> existing=key) with
            | Some(_,pixels) ->
                cached <- (key,pixels)::(cached |> List.filter(fun (existing,_) -> existing<>key))
                pixels
            | None ->
                let pixels = create dpi width height
                if pixels.Length <= 4*1024*1024 then
                    let rec fit bytes count (entries:((int*int*int)*byte[]) list) =
                        match entries with
                        | (entryKey,image)::tail when count<4 && bytes+image.Length<=8*1024*1024 ->
                            (entryKey,image)::fit (bytes+image.Length) (count+1) tail
                        | _ -> []
                    cached <- fit 0 0 ((key,pixels)::cached)
                pixels)

/// A transparent, nonactivating shadow around the rounded switcher.
type internal TaskSwitchShadow(owner:Form) =
    let os = OS()
    let padding = Dpi.scale 28
    let helper =
        os.createWindow (fun msg -> msg.def()) WindowsStyles.WS_POPUP
            (WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
             WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TRANSPARENT)
    let window = os.windowFromHwnd(helper.hwnd)
    let bitmap =
        let w,h = owner.Width+padding*2,owner.Height+padding*2
        let pixels = TaskSwitchShadowCache.get (Dpi.value()) owner.Width owner.Height
        let image = new Bitmap(w,h,Imaging.PixelFormat.Format32bppArgb)
        let data = image.LockBits(Rectangle(0,0,w,h),Imaging.ImageLockMode.WriteOnly,Imaging.PixelFormat.Format32bppArgb)
        try
            for y in 0..h-1 do
                Marshal.Copy(pixels,y*w*4,IntPtr.Add(data.Scan0,y*data.Stride),w*4)
        finally image.UnlockBits(data)
        image
    do window.setParent(os.windowFromHwnd(owner.Handle))
    member _.Show() =
        Win32Helper.UpdateLayeredWindow(helper.hwnd,Point(owner.Left-padding,owner.Top-padding),bitmap,255uy)
        window.showNoActivate()
    interface IDisposable with
        member _.Dispose() =
            (helper :?> IDisposable).Dispose()
            bitmap.Dispose()

type ITaskSwitchGroup =
    abstract member hwnd : IntPtr
    abstract member windows : Set2<IntPtr>
    abstract member orderedWindows : List2<IntPtr>
    
type ITaskSwitchDesktop =
    abstract member groups : List2<ITaskSwitchGroup>
    /// The window chosen comes to the front, a tab as its click brings it.
    abstract member activate : IntPtr -> unit

/// How a group listed as one item draws its icon: as its taskbar button does.
type TaskWindowGroup =
    /// The front app's icon with a window of each other app's lined up after it, or the
    /// WindowTabs badge when every tab is of one app.
    | GroupOfApps of others:IntPtr list
    /// The picture the user chose for the group's taskbar button.
    | GroupPicture of path:string

type TaskWindowItem = TaskWindowItem of IntPtr * TaskWindowGroup option

type SwitchSearchResult = { window:TaskWindowItem; title:string; highlights:(int * int) list }


    
/// What the Alt+Tab logic needs from each switcher style.
type ITaskSwitchView =
    abstract member showGroupScope : bool -> unit
    abstract member show : unit -> unit
    abstract member hide : unit -> unit
    abstract member select : int -> unit
    abstract member endSearch : unit -> unit
    abstract member beginSearch : (string -> unit) * (KeyEventArgs -> unit) -> unit
    abstract member showHints : string array -> unit
    abstract member navigationSteps : int * int
    abstract member replaceRows : SwitchSearchResult list -> unit
    /// Takes the keyboard while the switcher is open.
    abstract member inputControl : Control
    /// Another window became active: the switch is cancelled.
    abstract member deactivated : IEvent<unit>
    /// The pointer moved onto a window: it becomes the chosen one.
    abstract member hovered : IEvent<int>
    /// A window was clicked: switch to it now.
    abstract member clicked : IEvent<int>

type ITaskSwitchListControl =
    abstract member showHints : string array -> unit
    abstract member navigationSteps : int * int
    abstract member replaceRows : SwitchSearchResult list -> unit
    abstract member select : int -> unit
    abstract member control : Control
    abstract member onShow : Form -> unit
    /// The height that shows every window without scrolling.
    abstract member contentHeight : int
    /// The width of all columns together.
    abstract member contentWidth : int
    /// The pointer moved onto a window: it becomes the chosen one.
    abstract member hovered : IEvent<int>
    /// A window was clicked: switch to it now.
    abstract member clicked : IEvent<int>

module TaskWindowDisplay =
    let name hwnd =
        try
            let window = OS().windowFromHwnd(hwnd)
            let path = window.pid.processPath
            let executable = IO.Path.GetFileNameWithoutExtension(path)
            if executable.Equals("explorer",StringComparison.OrdinalIgnoreCase) then tr Strings.MagicCards.fileExplorer
            elif executable.Equals("ApplicationFrameHost",StringComparison.OrdinalIgnoreCase) then window.text
            else
                let info = Diagnostics.FileVersionInfo.GetVersionInfo(path)
                [info.ProductName;info.FileDescription;executable] |> List.tryFind(fun value -> not(String.IsNullOrWhiteSpace value)) |> Option.defaultValue window.text
        with _ -> OS().windowFromHwnd(hwnd).text

module TaskWindowIcons =
    /// Prefer the window's icon so folder windows match their tabs, then fall back to the app.
    let private large (window:Window) (size:int) : Bitmap option =
        let fromShell() =
            try
                if window.className="ApplicationFrameWindow" then AppIcons.GetAppIcon(AppIcons.GetHostedIconAppId(window.hwnd),size)
                else
                    let path = window.pid.processPath
                    if AppIcons.HasOwnIcon(path) then AppIcons.GetFileIcon(path,size) else null
            with _ -> null
        let fromWindow() =
            try
                use icon = window.copyIcon IconTypeCodes.ICON_BIG
                Some(icon.ToBitmap())
            with _ -> None
        match fromWindow() with
        | Some icon when icon.Width<size ->
            match fromShell() |> Option.ofObj with
            | Some large when large.Width>icon.Width ->
                // Only substitute the same artwork: folder and document windows may have their own icons.
                use smallA = new Bitmap(icon,Size(16,16))
                use smallB = new Bitmap(large,Size(16,16))
                let mutable difference = 0
                for y in 0..15 do
                    for x in 0..15 do
                        let a,b = smallA.GetPixel(x,y),smallB.GetPixel(x,y)
                        let channel value alpha = int value*int alpha/255
                        difference <- difference+abs(channel a.R a.A-channel b.R b.A)+abs(channel a.G a.A-channel b.G b.A)+abs(channel a.B a.A-channel b.B b.A)+abs(int a.A-int b.A)
                if difference/(16*16*4)<32 then icon.Dispose(); Some large
                else large.Dispose(); Some icon
            | Some large -> large.Dispose(); Some icon
            | None -> Some icon
        | Some icon -> Some icon
        | None -> fromShell() |> Option.ofObj

    /// An item's icon at the given size; a group's is drawn as its taskbar button's.
    let item (TaskWindowItem(hwnd,group)) (size:int) : Bitmap option =
        let window = OS().windowFromHwnd(hwnd)
        let apps others =
            large window size |> Option.map(fun front ->
                use front = front
                let images = others |> List.truncate(GroupIconImage.maxApps-1) |> List.choose(fun hwnd -> large (OS().windowFromHwnd(hwnd)) size)
                try GroupIconImage.compose size front images
                finally images |> List.iter(fun image -> image.Dispose()))
        match group with
        | None -> large window size
        | Some(GroupOfApps others) -> apps others
        | Some(GroupPicture path) ->
            match GroupIconFile.loadPicture (fun () -> (SettingsColors.current()).surface) path with
            | Some icon ->
                use icon = icon
                use picture = icon.ToBitmap()
                Some(GroupIconImage.compose size picture [])
            | None -> apps []

module private TaskWindowItems =
    let create (TaskWindowItem(hwnd,group) as item) =
        let window = OS().windowFromHwnd(hwnd)
        // Fetched at the size the list draws it in screen pixels; scaled up from 32 it blurs.
        let size = Dpi.scale 32
        match TaskWindowIcons.item item size with
        | Some icon ->
            let image =
                if icon.Width = size && icon.Height = size then Img(icon)
                else
                    let resized = Img(icon).resize(Sz(size,size))
                    icon.Dispose()
                    resized
            TreeListItem(window.text,Icon=image.bitmap)
        | None -> TreeListItem(window.text,Glyph=(if group.IsSome then GroupGlyph else WindowGlyph))

/// Fade the last visible rows over the new ones. Input always belongs to the new rows.
type private SwitchGroupTransition() =
    let clock = Diagnostics.Stopwatch()
    let mutable direction = 1
    let mutable previous : Bitmap = null
    let mutable timer : Timer = null
    let mutable onFrame : float32 -> unit = ignore
    let mutable reveal = 1.f
    let duration = 165L
    member _.Stop(?finish:bool) =
        if not(isNull timer) then
            timer.Dispose()
            timer <- null
            previous.Dispose()
            previous <- null
            reveal <- 1.f
            let complete = onFrame
            onFrame <- ignore
            if defaultArg finish true then complete 1.f
    member _.OnFrame apply =
        if isNull timer then apply 1.f
        else onFrame <- apply
    member this.Start(control:Control,entering) =
        if control.Visible && control.Width>0 && control.Height>0 &&
           SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
            // Include any in-flight fade so reversing with A starts on the painted frame.
            let snapshot = new Bitmap(control.Width,control.Height,Imaging.PixelFormat.Format24bppRgb)
            try control.DrawToBitmap(snapshot,control.ClientRectangle)
            with _ -> snapshot.Dispose(); reraise()
            this.Stop(false)
            previous <- snapshot
            reveal <- 0.f
            direction <- if entering then -1 else 1
            timer <- new Timer(Interval=15)
            timer.Tick.Add(fun _ ->
                let t = float32 clock.Elapsed.TotalMilliseconds/float32 duration
                if t>=1.f || not control.Visible then this.Stop()
                else
                    reveal <- t*t*(3.f-2.f*t)
                    onFrame reveal
                control.Invalidate(true))
            clock.Restart()
            timer.Start()
    member _.PreviousSize = if isNull previous then Size.Empty else previous.Size
    member _.EntryOffset = -direction*int(float32(Dpi.scale 16)*(1.f-reveal))
    member _.Draw(g:Graphics,origin:Point,inset:int) =
        if not(isNull previous) then
            let dx = direction*int(float32(Dpi.scale 16)*reveal)
            let src = Rectangle.Inflate(Rectangle(Point.Empty,previous.Size),-inset,-inset)
            let dest = Rectangle(src.X+dx+origin.X,src.Y+origin.Y,src.Width,src.Height)
            use fade = new Imaging.ImageAttributes()
            let matrix = Imaging.ColorMatrix()
            matrix.Matrix33 <- 1.f-reveal
            fade.SetColorMatrix(matrix)
            g.DrawImage(previous,dest,src.X,src.Y,src.Width,src.Height,GraphicsUnit.Pixel,fade)

/// Share one desktop snapshot across the popup and all its child columns.
type private SwitchPanelBackground(enabled:bool) =
    let mutable glass : TextureBrush option = None
    let mutable size = Size.Empty
    member _.Clear() =
        glass |> Option.iter(fun brush -> brush.Dispose())
        glass <- None
    member this.Capture(form:Form) =
        this.Clear()
        if enabled && not SystemInformation.HighContrast then
            size <- form.ClientSize
            glass <- SwitchGlass.capture form.Bounds SwitchGlass.panel
    member _.Draw(g:Graphics, current:Size, offset:Point, fallback:Color) =
        match glass with
        | None -> g.Clear(fallback)
        | Some brush ->
            brush.ResetTransform()
            brush.TranslateTransform(float32 ((current.Width-size.Width)/2-offset.X),
                                     float32 ((current.Height-size.Height)/2-offset.Y))
            g.FillRectangle(brush,-offset.X,-offset.Y,current.Width,current.Height)

type private SwitchListColumn(transition:SwitchGroupTransition, multi:bool) =
    inherit SettingsTreeList([TreeListColumn("",0,TextColumn)])
    member val Background : SwitchPanelBackground option = None with get,set
    override this.PaintSurface(g) =
        match this.Background with
        | None -> base.PaintSurface(g)
        | Some bg ->
            let form = this.FindForm()
            let offset = form.PointToClient(this.PointToScreen(Point.Empty))
            bg.Draw(g,form.ClientSize,offset,this.BackColor)
    override this.OnPaint(e) =
        base.OnPaint(e)
        transition.Draw(e.Graphics,(if multi then Point(-this.Left,0) else Point.Empty),0)

/// Closing a popup can leave Windows without a foreground window until the next activation.
type PopupOrigin() =
    let mutable previous = IntPtr.Zero
    let mutable bounds : Rectangle option = None
    member _.Resolve(hwnd:IntPtr, tryBounds:IntPtr -> Rectangle option, ?cloaked:IntPtr -> bool) =
        let hidden = defaultArg cloaked (fun _ -> false)
        let locate window = if window=IntPtr.Zero || hidden window then None else tryBounds window
        match locate hwnd with
        | Some area ->
            previous <- hwnd
            bounds <- Some area
            hwnd,bounds
        | None ->
            match locate previous with
            | Some area ->
                bounds <- Some area
                previous,bounds
            | None ->
                previous <- IntPtr.Zero
                IntPtr.Zero,bounds

    member this.Current() =
        let locate hwnd =
            if WinUserApi.IsWindowVisible hwnd && WinUserApi.MonitorFromWindow(hwnd,MonitorFlags.MONITOR_DEFAULTTONULL)<>IntPtr.Zero then
                Some (Screen.FromHandle(hwnd).Bounds)
            else None
        let hwnd,bounds = this.Resolve(WinUserApi.GetForegroundWindow(),locate,cloaked=WindowCloaking.IsCloaked)
        hwnd,(bounds |> Option.map Screen.FromRectangle |> Option.defaultWith(fun () -> Screen.PrimaryScreen))


module SwitcherArea =
    let ownsWindow host hit = hit<>IntPtr.Zero && WinUserApi.GetAncestor(hit,GetAncestorConstants.GA_ROOT)=host
    // Windows can briefly report an empty work area during display changes.
    let choose (bounds:Rectangle) (work:Rectangle) =
        if work.Width>0 && work.Height>0 then work else bounds
    let forWindow hwnd =
        let screen = Screen.FromHandle hwnd
        choose screen.Bounds screen.WorkingArea
    let resolve area =
        area |> Option.defaultWith(fun () -> forWindow (WinUserApi.GetForegroundWindow()))

/// The vertical switcher: windows listed by title. When more than fit in most of the screen's
/// height, they fill further columns side by side (column by column), so all stay in view.
type TaskSwitchListControl(windows:List2<TaskWindowItem>, ?workArea:Rectangle, ?tagBar:SwitchTagBar) =
    let rowHeight = 52
    let area = SwitcherArea.resolve workArea
    // The form's padding on each side.
    let inset = Dpi.scale 24
    let cache = Collections.Generic.Dictionary<TaskWindowItem,TreeListItem>()
    let itemFor window =
        match cache.TryGetValue window with
        | true,item -> item
        | _ ->
            let item = TaskWindowItems.create window
            let (TaskWindowItem(hwnd,_)) = window
            item.Tag <- hwnd
            cache.Add(window,item)
            item
    let mutable items = windows.list |> List.map itemFor |> Array.ofList
    let fit = max 1 ((area.Height*85/100-inset)/Dpi.scale rowHeight)
    // Columns no narrower than this, so titles stay readable.
    let maxColumns = max 1 ((area.Width*9/10-inset)/Dpi.scale 280)
    let columns = max 1 (min maxColumns ((items.Length+fit-1)/fit))
    // Balanced columns: the last is at most one row shorter.
    let mutable perColumn = max 1 ((items.Length+columns-1)/columns)
    let columnWidth =
        if columns=1 then Dpi.scale 600-inset
        else min (Dpi.scale 600-inset) ((area.Width*9/10-inset)/columns)
    let transition = SwitchGroupTransition()
    let newList() =
        new SwitchListColumn(transition,columns>1,
                             ShowHeader=false,ShowExpanders=false,RowHeight=rowHeight,IconSize=32,IconOffsetY=1,
                             BackColor=(SettingsColors.current()).surface,ForeColor=(SettingsColors.current()).text,
                             ScrollBarWidth=Dpi.scale 12-1,Margin=Padding.Empty)
    let lists = Array.init columns (fun _ -> newList())
    /// Where a window sits: its column and its row in that column.
    let place index = if columns=1 then 0,index else index/perColumn,index%perColumn
    let control : Control =
        if columns=1 then lists.[0] :> Control
        else
            let table = new TableLayoutPanel(ColumnCount=columns,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty,
                                             BackColor=(SettingsColors.current()).surface)
            table.RowStyles.Add(RowStyle(SizeType.Percent,100.0f)) |> ignore
            for column,list in Array.indexed lists do
                table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f/float32 columns)) |> ignore
                list.Dock <- DockStyle.Fill
                table.Controls.Add(list,column,0)
            table :> Control
    let hovered = Event<int>()
    let clicked = Event<int>()
    // The pointer may already rest over a row when Alt+Tab opens; only moving it chooses.
    let mutable start = Point.Empty
    let indexIn column (point:Point) =
        let list = lists.[column]
        list.ItemAt(point) |> Option.map(fun item -> list.Roots.IndexOf(item)) |> Option.filter(fun row -> row>=0)
        |> Option.map(fun row -> if columns=1 then row else column*perColumn+row)
    do
        for column,list in Array.indexed lists do
            let rows = if columns=1 then items else items.[column*perColumn..min (items.Length-1) ((column+1)*perColumn-1)]
            list.Roots.AddRange(rows)
            list.Rebuild()

            list.MouseMove.Add(fun e ->
                if Cursor.Position<>start then
                    indexIn column e.Location |> Option.iter(fun index ->
                        let _,row = place index
                        if not (obj.ReferenceEquals(list.SelectedItem,list.Roots.[row])) then hovered.Trigger(index)))
            tagBar |> Option.iter(fun bar ->
                list.PaintIconMargin <- Some(fun g box item active ->
                    TagDot.besideIcon g box (Dpi.scale 5) active (bar.Dots(unbox<IntPtr> item.Tag)))
                bar.DotsChanged.Add(fun () -> list.Invalidate())
                list.MouseDown.Add(fun e -> if e.Button=MouseButtons.Right then bar.Hold())
                list.MouseClick.Add(fun e ->
                    if e.Button=MouseButtons.Right then
                        list.ItemAt e.Location |> Option.iter(fun item ->
                            bar.Context(list.FindForm(),list.PointToScreen e.Location,unbox<IntPtr> item.Tag,None))))
            list.MouseClick.Add(fun e -> if e.Button=MouseButtons.Left then indexIn column e.Location |> Option.iter clicked.Trigger)
    do control.Disposed.Add(fun _ -> transition.Stop(); ImgHelper.disposeItems cache.Values)
    member internal _.ChangeScope entering = transition.Start(control,entering)
    member internal _.StopTransition() = transition.Stop()
    /// The window on the row at a point in the first column, if any.
    member _.IndexAt(point:Point) = indexIn 0 point
    /// How many columns the windows fill.
    member _.Columns = columns

    interface ITaskSwitchListControl with
        member _.showHints labels =
            transition.Stop()
            for i,item in Array.indexed items do
                item.HintKey <- if i<labels.Length then labels.[i] else ""
            for list in lists do list.Invalidate()
        member _.navigationSteps = (if lists.Length>1 && lists.[1].Roots.Count>0 then perColumn else 1),1
        member _.replaceRows rows =
            let page =
                rows |> List.map(fun result ->
                    let item = itemFor result.window
                    item.Text <- result.title
                    item.Highlights <- [|result.highlights|]
                    item.HintKey <- ""
                    item) |> Array.ofList
            items <- page
            perColumn <- max 1 ((items.Length+columns-1)/columns)
            for i,list in Array.indexed lists do
                list.Roots.Clear()
                list.Roots.AddRange(page.[i*perColumn..min (page.Length-1) ((i+1)*perColumn-1)])
                list.EmptyText <- if page.Length=0 && i=0 then tr Strings.TabSearch.noMatches else ""
                list.Rebuild()
        member this.hovered = hovered.Publish
        member this.clicked = clicked.Publish
        member this.select index =
            let column,row = place index
            for other,list in Array.indexed lists do
                list.SelectedItem <- if other=column then list.Roots.[row] else null
            // Move existing list focus between columns without taking it from the original app or search.
            if columns>1 && control.ContainsFocus && not lists.[column].Focused then lists.[column].Focus() |> ignore
        member this.control = control
        member this.contentHeight = (lists |> Array.map(fun list -> list.Roots.Count) |> Array.max)*Dpi.scale rowHeight
        member this.contentWidth = columns*columnWidth
        member this.onShow form =
            start <- Cursor.Position
            let p = SettingsColors.current()
            form.BackColor <- p.surface
            control.BackColor <- p.surface
            form.ForeColor <- p.text
            for list in lists do
                list.BackColor <- p.surface
                list.ForeColor <- p.text
                // Search matches normally use the accent, which is now the row background.
                list.SelectedColors <-
                    if list.Background.IsSome && not SystemInformation.HighContrast then
                        Some { p with selection=p.accent; text=p.onAccent; accent=p.onAccent }
                    else None

/// Activating a popup during an Alt chord can send the next Tab to Windows.
/// Form.TopMost can do this as early as CreateHandle, before Show.
type private TaskSwitchPopup(extraStyles:int) =
    inherit Form()
    let mutable pendingFocus : Control option = None
    let mutable navigate : Keys -> bool = fun _ -> false
    let mutable returning = false
    let mutable searchHost : TaskSwitchPopup option = None
    let deactivatedEvent = Event<unit>()
    override this.OnDeactivate(e) =
        base.OnDeactivate(e)
        deactivatedEvent.Trigger()
    member _.PopupDeactivated = deactivatedEvent.Publish
    member _.SearchHost = searchHost
    member _.Returning = returning || (searchHost |> Option.exists(fun s -> s.Returning))
    member _.FocusPending = pendingFocus.IsSome || (searchHost |> Option.exists(fun s -> s.FocusPending))
    member this.HasFocus = this.ContainsFocus || (searchHost |> Option.exists(fun s -> s.ContainsFocus))
    member this.OwnsHandle(hwnd:IntPtr) =
        hwnd=this.Handle || (searchHost |> Option.exists(fun s -> s.IsHandleCreated && s.Handle=hwnd))
    member this.OwnsPoint(pt:Point) =
        this.Bounds.Contains pt || (searchHost |> Option.exists(fun s -> s.Visible && s.Bounds.Contains pt))
    member _.Navigation
        with get() = navigate
        and set value =
            navigate <- value
            searchHost |> Option.iter(fun child -> child.Navigation <- value)
    member _.AttachSearch(child:TaskSwitchPopup) =
        searchHost <- Some child
        child.Navigation <- navigate
        let subscription = child.Deactivate.Subscribe(fun _ -> deactivatedEvent.Trigger())
        fun () ->
            subscription.Dispose()
            if searchHost |> Option.exists(fun current -> obj.ReferenceEquals(current,child)) then
                searchHost <- None
    override this.ProcessCmdKey(msg:byref<Message>,key) =
        if DebugLog.enabled && (key &&& Keys.KeyCode=Keys.Menu || key &&& Keys.KeyCode=Keys.Tab) then
            DebugLog.writef "Popup key %A %d foreground %A" key (int key) (WinUserApi.GetForegroundWindow())
        navigate key || base.ProcessCmdKey(&msg,key)
    member this.ReturnFocus origin =
        match searchHost with
        | Some child when child.ContainsFocus -> child.ReturnFocus origin
        | _ ->
            // The native editor owns Alt. Restore the non-activating switcher before
            // Windows handles Tab, and retain the editor for an unaccompanied Alt.
            if DebugLog.enabled then DebugLog.writef "Editor handoff origin=%A focus=%b" origin this.ContainsFocus
            if origin<>IntPtr.Zero && origin<>this.Handle && WinUserApi.IsWindow origin && this.ContainsFocus then
                returning <- true
                pendingFocus <- Option.ofObj this.ActiveControl
                this.AllowActivation false
                if not (WinUserApi.SetForegroundWindow origin) then
                    returning <- false
                    this.AllowActivation true
            if DebugLog.enabled then DebugLog.writef "Handoff accepted=%b foreground=%A" returning (WinUserApi.GetForegroundWindow())
            returning
    member private this.AllowActivation enabled =
        let field = WindowLongFieldOffset.GWL_EXSTYLE
        let styles = WinUserApi.GetWindowLong(this.Handle,field).ToInt32()
        let flag = WindowsExtendedStyles.WS_EX_NOACTIVATE
        let next = if enabled then styles &&& (~~~flag) else styles ||| flag
        if next<>styles then WinUserApi.SetWindowLong(this.Handle,field,IntPtr next) |> ignore
    member this.FocusEditor() =
        match searchHost with
        | Some child -> child.FocusEditor()
        | None ->
            let editor = pendingFocus
            pendingFocus <- None
            match editor with
            | Some input when this.Visible && not input.IsDisposed ->
                this.AllowActivation true
                returning <- false
                OS().windowFromHwnd(this.Handle).setForegroundOrRestore(true)
                input.Focus() |> ignore
            | _ -> ()
    member this.PrepareEditor input =
        pendingFocus <- Some input
        // Let the original window finish its Alt chord before moving focus.
        if not (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_MENU) then this.FocusEditor()
    member this.EndEditor() =
        pendingFocus <- None
        this.AllowActivation false
    member this.BufferPaint() = this.DoubleBuffered <- true
    override _.ShowWithoutActivation = true
    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW ||| WindowsExtendedStyles.WS_EX_TOPMOST
                      ||| WindowsExtendedStyles.WS_EX_NOACTIVATE ||| extraStyles
        cp
    override this.WndProc(message:byref<Message>) =
        if (message.Msg=WindowMessages.WM_SYSKEYUP || message.Msg=WindowMessages.WM_KEYUP) && int message.WParam=int Keys.Menu && navigate Keys.Menu then ()
        elif message.Msg=WindowMessages.WM_MOUSEACTIVATE && not this.ContainsFocus then
            message.Result <- nativeint MouseActivateReturnCodes.MA_NOACTIVATE
        else base.WndProc(&message)
    member this.ShowPopup() =
        // The switcher paints its own transitions. Avoid a second DWM entrance animation.
        let window = OS().windowFromHwnd(this.Handle)
        window.dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED 1
        this.Show()
        // Stay above other topmost windows without activating the popup.
        window.makeTopMost()

module private SwitchSearchField =
    let height() = Dpi.scale 28
    let add (form:TaskSwitchPopup) inset maxWidth changed keyDown =
        let input = new TextBox(Font=SettingsUi.defaultBodyFont(),BorderStyle=BorderStyle.None,BackColor=form.BackColor,
                                ForeColor=(SettingsColors.current()).text,AccessibleName=tr Strings.TabSearch.prompt)
        let field = new SettingsSearchBox(input,Dock=DockStyle.Fill,Underlined=true)
        let inset =
            match maxWidth with
            | Some width -> max inset ((form.ClientSize.Width-width+1)/2)
            | None -> inset
        let header = new Panel(Dock=DockStyle.Top,Height=height(),BackColor=Color.Transparent,
                               Padding=Padding(inset-form.Padding.Left,0,inset-form.Padding.Right,0))
        header.Controls.Add field
        form.Controls.Add header
        input.TextChanged.Add(fun _ -> changed input.Text)
        input.KeyDown.Add keyDown
        let prepare() = form.PrepareEditor input
        let stop() = form.EndEditor(); header.Dispose()
        prepare,stop
    /// Open a companion rounded search popup above the switcher so the main window never resizes or jitters.
    let openFloating (owner:TaskSwitchPopup) (area:Rectangle) maxWidth changed keyDown =
        let palette = SettingsColors.current()
        let searchWidth = min maxWidth owner.Width
        let searchHeight = Dpi.scale 40
        let gap = Dpi.scale 8
        let left = owner.Left+(owner.Width-searchWidth)/2
        let top = max area.Top (owner.Top-searchHeight-gap)
        let radius = Dpi.scale 12
        let popup =
            { new TaskSwitchPopup(WindowsExtendedStyles.WS_EX_COMPOSITED) with
                override this.OnPaint(e) =
                    base.OnPaint(e)
                    if not SystemCorners.supported.Value then
                        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                        use outline = SettingsShapes.rounded (SettingsShapes.outlineRect this.ClientSize.Width this.ClientSize.Height) (float32 radius)
                        use border = new Pen((SettingsColors.current()).border)
                        e.Graphics.DrawPath(border,outline) }
        popup.FormBorderStyle <- FormBorderStyle.None
        popup.ShowInTaskbar <- false
        popup.StartPosition <- FormStartPosition.Manual
        popup.AutoScaleMode <- AutoScaleMode.None
        popup.BackColor <- palette.surface
        popup.ForeColor <- palette.text
        popup.Padding <- Padding(Dpi.scale 8,Dpi.scale 6,Dpi.scale 8,Dpi.scale 6)
        popup.Bounds <- Rectangle(left,top,searchWidth,searchHeight)
        let input = new TextBox(Font=SettingsUi.defaultBodyFont(),BorderStyle=BorderStyle.None,BackColor=palette.surface,
                                ForeColor=palette.text,AccessibleName=tr Strings.TabSearch.prompt)
        let field = new SettingsSearchBox(input,Dock=DockStyle.Fill,Borderless=true)
        popup.Controls.Add field
        if not (SystemCorners.keep popup (fun () -> (SettingsColors.current()).border)) then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 searchWidth,float32 searchHeight)) (float32 radius)
            popup.Region <- new Region(shape)
        input.TextChanged.Add(fun _ -> changed input.Text)
        input.KeyDown.Add keyDown
        let detach = owner.AttachSearch popup
        let shadow = if not SystemInformation.HighContrast then Some(new TaskSwitchShadow(popup)) else None
        popup.ShowPopup()
        popup.Refresh()
        shadow |> Option.iter(fun item -> item.Show())
        popup.PrepareEditor input
        fun () ->
            detach()
            popup.EndEditor()
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            if not popup.IsDisposed then
                popup.Hide()
                popup.Dispose()

/// The list owns its rows and the containing form owns the scope controls.

type TaskSwitchForm(control:ITaskSwitchListControl, ?search:unit -> unit, ?workArea:Rectangle, ?frosted:bool, ?tagBar:SwitchTagBar) =
    let background = SwitchPanelBackground(defaultArg frosted false)
    let hasScope() = tagBar |> Option.exists(fun bar -> bar.HasScope)
    let area = SwitcherArea.resolve workArea
    let mutable shadow : TaskSwitchShadow option = None
    let mutable startInput : (string -> unit) -> (KeyEventArgs -> unit) -> (unit -> unit) = fun _ _ -> ignore
    let mutable stopInput : unit -> unit = ignore
    let form = 
        // Buffer the list's child HWNDs together with the popup on first show.
        let f = {
            new TaskSwitchPopup(WindowsExtendedStyles.WS_EX_COMPOSITED) with
                override this.OnPaintBackground(e) =
                    background.Draw(e.Graphics,this.ClientSize,Point.Empty,this.BackColor)
                override this.OnPaint(e) =
                    base.OnPaint(e)
                    // Windows 11 outlines it with its own rounded corners.
                    if not SystemCorners.supported.Value then
                        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                        use outline = SettingsShapes.rounded
                                          (SettingsShapes.outlineRect this.ClientSize.Width this.ClientSize.Height)
                                          (float32(Dpi.scale 12))
                        use border = new Pen((SettingsColors.current()).border)
                        e.Graphics.DrawPath(border,outline)
        }
        let palette = SettingsColors.current()
        f.BackColor <- palette.surface
        f.ForeColor <- palette.text
        let padding = Dpi.scale 12
        // Tall enough for every window, so each is one glance away; only more windows than
        // most of the screen can hold scroll.
        let height = max (Dpi.scale 120) (control.contentHeight+padding*2+(if hasScope() then Dpi.scale 24 else 0))
        let formSize = Size(min (control.contentWidth+padding*2) (area.Width-Dpi.scale 32),min height (area.Height*85/100))
        f.AutoScaleMode <- AutoScaleMode.None
        // The list reserves a scroll bar column. Let it occupy the right padding.
        f.Padding <- Padding(padding,padding,1,padding)
        f.Font <- SettingsUi.defaultBodyFont()
        f.ShowInTaskbar <- false
        f.StartPosition <- FormStartPosition.Manual
        f.FormBorderStyle <- FormBorderStyle.None
        f.ClientSize <- formSize
        f.Location <- Point(area.Left+(area.Width-formSize.Width)/2,area.Top+(area.Height-formSize.Height)/2)
        f.ControlBox <- false
        control.control.Dock <- DockStyle.Fill
        f.Controls.Add(control.control)
        if defaultArg frosted false then
            let attach (c:Control) =
                match c with
                | :? SwitchListColumn as list -> list.Background <- Some background
                | _ -> ()
            attach control.control
            for child in control.control.Controls do attach child
        search |> Option.iter(fun _ -> startInput <- SwitchSearchField.openFloating f area (Dpi.scale 360))
        if not (SystemCorners.keep f (fun () -> palette.border)) then
            use shape = SettingsShapes.rounded
                            (RectangleF(0.0f,0.0f,float32 formSize.Width,float32 formSize.Height))
                            (float32(Dpi.scale 12))
            f.Region <- new Region(shape)
        f

    let mutable searching = false
    let mutable groupScope = false
    let scopeIndicator =
        let indicator =
            { new Label() with
                override this.OnPaint(e) =
                    base.OnPaint(e)
                    if groupScope then SwitchGroupIndicator.draw e.Graphics (this.ClientSize.Width-Dpi.scale 12) 0 this.ClientSize.Height
                    tagBar |> Option.iter(fun bar ->
                        if bar.HasScope then bar.Draw(e.Graphics,Rectangle(0,0,this.Width-Dpi.scale 12,this.Height))) }
        indicator.BackColor <- Color.Transparent
        tagBar |> Option.iter(fun bar ->
            indicator.MouseMove.Add(fun e -> indicator.Cursor <- if bar.Hit e.Location then Cursors.Hand else Cursors.Default)
            indicator.MouseDown.Add(fun e -> if bar.Hit e.Location then bar.Hold())
            indicator.MouseClick.Add(fun e -> if e.Button=MouseButtons.Left && bar.Hit e.Location then bar.Open indicator))
        indicator.Height <- Dpi.scale 24
        indicator.Visible <- false
        form.Controls.Add indicator
        indicator

    let resizeTimer = new Timer(Interval=15)
    let stopTransition() =
        match control with
        | :? TaskSwitchListControl as list -> list.StopTransition()
        | _ -> ()
    let resizeClock = Diagnostics.Stopwatch()
    let mutable resizeFrom = form.Bounds
    let mutable resizeTo = form.Bounds
    let updateRegion (bounds:Rectangle) =
        if not SystemCorners.supported.Value then
            let previous = form.Region
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 bounds.Width,float32 bounds.Height)) (float32(Dpi.scale 12))
            form.Region <- new Region(shape)
            if not (isNull previous) then previous.Dispose()
    let applyBounds (bounds:Rectangle) =
        form.Bounds <- bounds
        updateRegion bounds
    let swapShadow() =
        if form.Visible && not SystemInformation.HighContrast then
            let next = new TaskSwitchShadow(form)
            next.Show()
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            shadow <- Some next
        else
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            shadow <- None
    let finishResize() =
        resizeTimer.Stop()
        swapShadow()
    do
        resizeTimer.Tick.Add(fun _ ->
            let progress = min 1.0 (resizeClock.Elapsed.TotalMilliseconds/140.0)
            let eased = 1.0 - Math.Pow(1.0-progress,3.0)
            let blend start finish = start + int(Math.Round(float(finish-start)*eased))
            applyBounds (Rectangle(resizeTo.Left,blend resizeFrom.Top resizeTo.Top,resizeTo.Width,blend resizeFrom.Height resizeTo.Height))
            if progress>=1.0 then finishResize())
        form.Disposed.Add(fun _ -> background.Clear(); resizeTimer.Dispose())
    let resize() =
        if not searching then
            let limit = area.Height*85/100
            let height = min limit (max (Dpi.scale 120) (control.contentHeight+Dpi.scale 24+(if groupScope || hasScope() then Dpi.scale 24 else 0)))
            let target = Rectangle(form.Left,area.Top+(area.Height-height)/2,form.Width,height)
            if target<>resizeTo || (not resizeTimer.Enabled && form.Bounds<>target) then
                resizeTimer.Stop()
                shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
                shadow <- None
                resizeFrom <- form.Bounds
                resizeTo <- target
                if form.Visible && SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
                    resizeClock.Restart()
                    resizeTimer.Start()
                else
                    applyBounds target
                    finishResize()

    member this.hwnd = form.Handle

    member this.show() = 
        control.onShow(form)
        background.Capture(form)
        // Shadow generation walks every pixel. Do it while the owner is hidden,
        // so it cannot delay the first themed paint of an already-visible form.
        if not SystemInformation.HighContrast then
            if shadow.IsNone then shadow <- Some(new TaskSwitchShadow(form))
        form.ShowPopup()
        form.Refresh()
        shadow |> Option.iter(fun item -> item.Show())
                
    member this.hide() =
        stopTransition()
        resizeTimer.Stop()
        stopInput()
        stopInput <- ignore
        shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
        shadow <- None
        form.Hide()
        background.Clear()

    member this.close() =
        this.hide()
        form.Dispose()

    member this.select(index) =
        control.select(index)

    member this.inputControl = control.control

    interface ITaskSwitchView with
        member _.showGroupScope enabled =
            match control with
            | :? TaskSwitchListControl as list when groupScope<>enabled -> list.ChangeScope enabled
            | _ -> ()
            groupScope <- enabled
            let header = tagBar |> Option.filter(fun bar -> bar.HasScope)
            scopeIndicator.AccessibleName <- header |> Option.map(fun bar -> bar.Caption) |> Option.defaultValue (tr Strings.SwitchScope.group)
            scopeIndicator.AccessibleRole <- if header.IsSome then AccessibleRole.PushButton else AccessibleRole.Graphic
            scopeIndicator.Dock <- if header.IsSome then DockStyle.Top else DockStyle.Bottom
            scopeIndicator.Visible <- enabled || header.IsSome
            scopeIndicator.Invalidate()
            resize()
        member _.beginSearch(changed,keys) =
            stopTransition()
            searching <- true
            resizeTimer.Stop()
            stopInput <- startInput changed keys
        member _.endSearch() =
            searching <- false
            stopInput()
            stopInput <- ignore
            control.control.Focus() |> ignore
        member _.showHints labels = control.showHints labels
        member _.navigationSteps = control.navigationSteps
        member _.replaceRows rows = control.replaceRows rows; resize()
        member this.show() = this.show()
        member this.hide() = this.hide()
        member this.select index = this.select index
        member this.inputControl = this.inputControl
        member this.deactivated = form.PopupDeactivated
        member this.hovered = control.hovered
        member this.clicked = control.clicked

/// The horizontal switcher: large app icons in a row, wrapping onto more rows when there are
/// many, with the chosen window's title beneath them. The panel matches the vertical list:
/// the same surface, border, rounded corners and shadow.
/// Bound foreign-window captures: an unresponsive application must never stall Alt+Tab.
module MagicSearchCaret =
    [<DllImport("user32.dll")>]
    extern bool GetCaretPos(POINT& point)
    [<DllImport("user32.dll")>]
    extern uint32 GetCaretBlinkTime()

/// Layered switchers paint the native editor and caret into their alpha bitmap.
module private LayeredSwitchSearch =
    let prepare (form:Form) width padding refresh =
        for header in form.Controls do
            header.Dock <- DockStyle.None
            header.Padding <- Padding(Dpi.scale 10,0,Dpi.scale 10,0)
            header.Height <- Dpi.scale 36
            for field in header.Controls do
                match field with :? SettingsSearchBox as box -> box.Underlined <- false | _ -> ()
            header.Width <- min (Dpi.scale 360) (width-padding*2)
            header.Location <- Point((width-header.Width)/2,0)
        let rec wireCaret (control:Control) =
            match control with
            | :? TextBox as input ->
                input.KeyUp.Add(fun _ -> refresh())
                input.MouseUp.Add(fun _ -> refresh())
                input.GotFocus.Add(fun _ -> refresh())
                input.TextChanged.Add(fun _ -> refresh())
            | _ -> for child in control.Controls do wireCaret child
        wireCaret form

    let draw (form:Form) (g:Graphics) caretVisible =
        let highContrast = SystemInformation.HighContrast
        let p = SettingsColors.current()
        for child in form.Controls do
            if child.Width>0 && child.Height>0 then
                let bounds = RectangleF(float32 child.Left,float32 child.Top,float32 child.Width,float32 child.Height)
                if not highContrast then
                    for spread in 5 .. -1 .. 1 do
                        let amount = float32(Dpi.scale spread)
                        use shadow = SettingsShapes.rounded (RectangleF(bounds.X-amount,bounds.Y+float32(Dpi.scale 1)-amount,bounds.Width+amount*2.0f,bounds.Height+amount*2.0f)) (float32(Dpi.scale 12)+amount)
                        use shade = new SolidBrush(Color.FromArgb(7,0,0,0))
                        g.FillPath(shade,shadow)
                use shape = SettingsShapes.rounded bounds (float32(Dpi.scale 12))
                use fill = new SolidBrush((SettingsColors.current()).surface)
                g.FillPath(fill,shape)
                let state = g.Save()
                g.SetClip(shape,Drawing2D.CombineMode.Intersect)
                let rec paintInputs (control:Control) x y =
                    match control with
                    | :? TextBox as input ->
                        use image = new Bitmap(input.Width,input.Height)
                        input.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                        g.DrawImageUnscaled(image,x,y)
                        if input.Focused && input.SelectionLength=0 && caretVisible then
                            let mutable point = POINT()
                            if MagicSearchCaret.GetCaretPos(&point) then
                                let caretState = g.Save()
                                g.SmoothingMode <- Drawing2D.SmoothingMode.None
                                g.SetClip(Rectangle(x,y,input.Width,input.Height),Drawing2D.CombineMode.Intersect)
                                use ink = new SolidBrush((SettingsColors.current()).text)
                                g.FillRectangle(ink,x+point.X,y+point.Y,max 1 (Dpi.scale 1),input.Font.Height)
                                g.Restore(caretState)
                    | _ -> for item in control.Controls do paintInputs item (x+item.Left) (y+item.Top)
                paintInputs child child.Left child.Top
                use pen = new Pen((SettingsColors.current()).muted,float32(Dpi.scaleF 1.3))
                let x,y = child.Left+Dpi.scale 21,child.Top+child.Height/2-Dpi.scale 6
                g.DrawEllipse(pen,x,y,Dpi.scale 11,Dpi.scale 11)
                g.DrawLine(pen,x+Dpi.scale 9,y+Dpi.scale 9,x+Dpi.scale 15,y+Dpi.scale 15)
                let x,y = child.Right-Dpi.scale 34,child.Top+child.Height/2
                g.DrawLine(pen,x-Dpi.scale 4,y-Dpi.scale 4,x+Dpi.scale 4,y+Dpi.scale 4)
                g.DrawLine(pen,x+Dpi.scale 4,y-Dpi.scale 4,x-Dpi.scale 4,y+Dpi.scale 4)
                g.Restore(state)
                use boundary = SettingsShapes.rounded (RectangleF(bounds.X+0.5f,bounds.Y+0.5f,bounds.Width-1.0f,bounds.Height-1.0f)) (float32(Dpi.scale 12))
                use border = new Pen((if highContrast then SystemColors.WindowText else p.border),float32(Dpi.scale 1))
                g.DrawPath(border,boundary)

module MagicCardLayout =
    let focusScale = 1.24f
    let tierAngle = 3.5f
    /// Only the work area sets the face size. Additional windows use overlap and rows.
    let cardSize (area:Size) =
        let compact = area.Height<Dpi.scale 640 || area.Width<Dpi.scale 960
        let width = min (Dpi.scale (if compact then 176 else 240)) (area.Width/3)
        let height = min (Dpi.scale (if compact then 248 else 370)) (area.Height*2/3)
        Size(width,min height (width*5/3))
    let raisedHeight height = int(ceil(float32 height*focusScale))
    let tierBaseHeight height = raisedHeight height+Dpi.scale 100
    /// Reserve one enlarged face and the last card. Every other slot only
    /// needs the exposed strip containing its left-aligned icon.
    let tiers count availableWidth availableHeight cardWidth cardHeight =
        let reserved = int(ceil (float32 cardWidth*(1.0f+focusScale)))+Dpi.scale 4
        let fit = max 2 (2+(availableWidth-reserved)/Dpi.scale 60)
        let room = max 0 (availableHeight-tierBaseHeight cardHeight)
        let limit = 1+room / Dpi.scale 68
        let rows = max 1 (min limit ((count+fit-1)/fit))
        let columns = max 1 ((count+rows-1)/rows)
        let pitch = if rows=1 then 0 else min (Dpi.scale 88) (room/(rows-1))
        columns,rows,pitch
    /// Keep the headings near the ends of a wide hand easy to read.
    let fanAngle count =
        if count<=1 then 0.0f else min 6.0f (2.0f+float32(count-2)*0.5f)

    type Fan = { step: float32; room: float32; leading: float32 }
    /// Stack left to right. Open one gap after the chosen card, leaving the
    /// next icon clear of its rim even when the hand is densely packed.
    let fan count span width =
        if count<=1 then { step=width; room=0.0f; leading=0.0f }
        elif count=2 then { step=min span (width*focusScale); room=0.0f; leading=0.0f }
        else
            let leading = width*(focusScale-1.0f)/2.0f+float32(Dpi.scale 2)
            let gaps = float32(count-2)
            let overlap = if span-width-2.0f*leading>=gaps*float32(Dpi.scale 60) then float32(Dpi.scale 16) else 0.0f
            let extra = min (span*0.60f) (width+2.0f*leading-overlap)
            let step = max 1.0f (min (width*0.73f) ((span-extra)/gaps))
            let room = max 0.0f (extra-step)
            { step=step; room=room; leading=min leading room }
    let fanPosition count fan selected index =
        let offset = (float32 index-float32(count-1)/2.0f)*fan.step
        if selected<0 then offset
        else offset-fan.room/2.0f+(if index>selected then fan.room elif index=selected then fan.leading else 0.0f)

    let elevation (progress:float32) = max 0.0f (min 1.0f progress)
    /// The new rim appears on the exposed strip first. Bring the card to the
    /// front of its own row once it has slipped out from under its neighbour.
    let handoffOrder count columns selected lift =
        if lift<0.18f || selected<0 || selected>=count then [0..count-1] else
        let last = min count ((selected/columns+1)*columns)-1
        [0..selected-1] @ [selected+1..last] @ [selected] @ [last+1..count-1]

    let openingMs = 220.0
    let riseMs = 200.0
    let fallMs = 180.0
    let riseDuration interval =
        let pace = max 0.0 (min 1.0 ((interval-100.0)/80.0))
        140.0+(riseMs-140.0)*pace
    /// Predict only part of the last paint so the first few poses stay visible.
    let presentationLead paintMs = min 12.0 (paintMs*0.5)
    let extraction progress =
        let remaining = 1.0f-elevation progress
        1.0f-remaining*remaining
    let glowAmount lift =
        let progress = elevation lift
        progress*progress*(3.0f-2.0f*progress)
    /// Open the gap before the lift. A reversal should pick up the returning
    /// card where it is instead of putting it back under the stack first.
    let transitionValue incoming start progress =
        let p = elevation progress
        if incoming then
            let delay = 0.07f*(1.0f-start)
            let t = elevation ((p-delay)/(1.0f-delay))
            let ease = t*(1.0f-t)
            elevation (start+(1.0f-start)*(glowAmount t+ease*ease))
        else start*(1.0f-p)*(1.0f-p)*(1.0f+p)

    /// Reverse from the last visible height. Let two cards settle behind the
    /// focus, without extending the older card's deadline on every keystroke.
    let retarget (values:float32 array) (ends:float array) earlier previous selected now liftMs =
        for i in 0..values.Length-1 do
            ends.[i] <-
                if i=selected then now+liftMs*sqrt(1.0-float values.[i])
                elif i=previous then now+fallMs*sqrt(float values.[i])
                elif previous<0 then now+90.0
                elif i=earlier then min ends.[i] (now+90.0)
                else now
    /// Move along the card's local vertical axis, including when it leaves the hand.
    let drawOffset (angle:float32) rise = rise*float32(tan(float angle*Math.PI/180.0))
    /// Keep the incoming rim legible from the first frame. The previous
    /// card can retain a softer halo until it settles behind its neighbour.
    let selectionGlow selected lift =
        if selected then 0.76f+0.24f*glowAmount(lift/0.65f)
        else 0.20f*glowAmount(lift*lift)
    /// A small dead zone keeps clicks reliable. Once gold, allow a little
    /// movement back towards the hand without flickering across the boundary.
    let isDrag (offset:Point) = max (abs offset.X) (abs offset.Y)>=Dpi.scale 6
    let playReady armed (offset:Point) = -offset.Y>=Dpi.scale (if armed then 48 else 64)
    let frameColors image = MagicCardStyle.frameColors image
    let cycleOffset offset progress = offset*(1.0f-glowAmount progress)
    /// Custom frames can report a standard caption even when their tabs occupy it.
    /// Only use the client area if it starts exactly below a separate system caption.
    let previewContent (visible:Rectangle) (target:Size) (info:WINDOWINFO) (caption:Rectangle) captionHeight =
        let client = info.rcClient.ToRectangle()
        let style = uint32 WindowsStyles.WS_CAPTION
        if info.dwStyle &&& style=style && info.dwStyle &&& uint32 WindowsStyles.WS_CHILD=0u &&
           captionHeight>0 && caption.Width>0 && caption.Height=captionHeight &&
           caption.Top=info.rcWindow.Top+int info.cyWindowBorders && caption.Bottom=client.Top &&
           visible.Contains(caption) && visible.Contains(client) &&
           client.Width>=target.Width && client.Height>=target.Height then client
        else visible

    /// PrintWindow includes invisible resize borders. Fall back to the bitmap
    /// if the window changed size during capture.
    let captureBounds (image:Size) (window:Rectangle) (visible:Rectangle) (target:Size) =
        let frame =
            if window.Size=image && visible.Width>0 && visible.Height>0 && window.Contains(visible) then
                Rectangle(visible.Left-window.Left,visible.Top-window.Top,visible.Width,visible.Height)
            else Rectangle(Point.Empty,image)
        Rectangle(frame.X,frame.Y,min frame.Width target.Width,min frame.Height target.Height)

    /// The destination is in raised-face pixels. Only a smaller window needs scaling.
    let previewSource (source:Size) (target:Size) =
        let scale = max 1.0 (max (float target.Width/float(max 1 source.Width)) (float target.Height/float(max 1 source.Height)))
        RectangleF(0.0f,0.0f,float32(float target.Width/scale),float32(float target.Height/scale))

    /// Round both edges against the raster, including when DPI rounding made it odd-sized.
    let previewPixels (card:Size) (raster:Size) (box:Rectangle) =
        let x n = int(round(float n*float raster.Width/float card.Width))
        let y n = int(round(float n*float raster.Height/float card.Height))
        Rectangle.FromLTRB(x box.Left,y box.Top,x box.Right,y box.Bottom)

/// Cached previews own their pixels; each popup receives an independent copy.
module MagicPreviewCache =
    let private gate = obj()
    let mutable private entries : (IntPtr * (int*int) * DateTime * Bitmap) list = []
    let identity hwnd =
        let mutable pid = 0
        let thread = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,thread
    let private remove hwnd =
        entries <- entries |> List.filter(fun (window,_,_,image) ->
            if window=hwnd then image.Dispose(); false else true)
    let forget hwnd = lock gate (fun () -> remove hwnd)
    let private trim() =
        let mutable bytes = 0L
        entries <- entries |> List.filter(fun (hwnd,key,time,image) ->
            let size = int64 image.Width*int64 image.Height*4L
            let keep = WinUserApi.IsWindow hwnd && identity hwnd=key && bytes+size<=32L*1024L*1024L
            if keep then bytes <- bytes+size else image.Dispose()
            keep)
    let load hwnd =
        lock gate (fun () ->
            trim()
            match entries |> List.tryFind(fun (window,_,_,_) -> window=hwnd) with
            | None -> None
            | Some entry ->
                entries <- entry::(entries |> List.filter(fun (window,_,_,_) -> window<>hwnd))
                let _,_,_,image = entry
                Some(image.Clone(Rectangle(Point.Empty,image.Size),Imaging.PixelFormat.Format32bppPArgb)))
    let save hwnd key (image:Bitmap) =
        lock gate (fun () ->
            if WinUserApi.IsWindow hwnd && identity hwnd=key then
                remove hwnd
                let copy = image.Clone(Rectangle(Point.Empty,image.Size),Imaging.PixelFormat.Format32bppPArgb)
                entries <- (hwnd,key,DateTime.UtcNow,copy)::entries
            trim())

module private MagicCapture =
    let slots = new Threading.SemaphoreSlim(2,2)

    let contentBounds hwnd (window:Rectangle) (visible:Rectangle) target =
        try
            let mutable info = WINDOWINFO(cbSize=uint32(Marshal.SizeOf<WINDOWINFO>()))
            if not(WinUserApi.GetWindowInfo(hwnd,&info)) || info.rcWindow.ToRectangle()<>window ||
               not(window.Contains visible) || info.rcClient.Top<=visible.Top || WinUserApi.GetMenu(hwnd)<>IntPtr.Zero then visible
            else
                let mutable bar = TITLEBARINFO(cbSize=uint32(Marshal.SizeOf<TITLEBARINFO>()),rgstate=Array.zeroCreate 6)
                let hidden = uint32 (AccessibleStates.Invisible ||| AccessibleStates.Offscreen)
                if not(WinUserApi.GetTitleBarInfo(hwnd,&bar)) || bar.rgstate.[0] &&& hidden<>0u then visible
                else
                    let metric =
                        if info.dwExStyle &&& uint32 WindowsExtendedStyles.WS_EX_TOOLWINDOW<>0u then SystemMetrics.SM_CYSMCAPTION
                        else SystemMetrics.SM_CYCAPTION
                    let height = WinUserApi.GetSystemMetricsForDpi(metric,uint32(Dpi.forMonitor hwnd))
                    MagicCardLayout.previewContent visible target info (bar.rcTitleBar.ToRectangle()) height
        with :? EntryPointNotFoundException -> visible

/// The play overlay picks up the same outline as the selected card.
module private MagicRim =
    let depth (g:Graphics) (path:Drawing2D.GraphicsPath) raised =
        let saved = g.Save()
        g.TranslateTransform(0.0f,float32(Dpi.scale 4)+raised*float32(Dpi.scale 9))
        for band in 10 .. -1 .. 1 do
            let thickness = float32(Dpi.scale (2*band))*(1.0f+min 1.5f raised*0.8f)
            use shade = new Pen(Color.FromArgb(2+(11-band)*2,5,8,14),thickness)
            g.DrawPath(shade,path)
        use underside = new SolidBrush(Color.FromArgb(40,4,6,11))
        g.FillPath(underside,path)
        g.Restore(saved)
        let edge = g.Save()
        g.TranslateTransform(0.0f,float32(Dpi.scale 3))
        use layer = new SolidBrush(Color.FromArgb(255,29,27,28))
        g.FillPath(layer,path)
        g.Restore(edge)
    let halo (g:Graphics) path (color:Color) amount =
        if amount>0.001f then
            for band in 16 .. -1 .. 1 do
                let alpha = amount*(2.0f+62.0f*float32(exp(-0.26*float band)))
                if alpha>=1.0f then
                    use haze = new Pen(Color.FromArgb(int alpha,color),float32(Dpi.scale (band*2)))
                    g.DrawPath(haze,path)
    let edge (g:Graphics) width height (color:Color) amount =
        if amount>0.001f then
            use path = SettingsShapes.rounded (RectangleF(-1.0f,-1.0f,width+2.0f,height+2.0f)) (float32(Dpi.scale 11))
            use edge = new Pen(Color.FromArgb(int(255.0f*amount),color),float32(Dpi.scale 3))
            g.DrawPath(edge,path)
            use core = new Pen(Color.FromArgb(int(225.0f*amount),Theme.blend 0.88 Color.White color),float32(Dpi.scale 1))
            g.DrawPath(core,path)
    let cyan = MagicCardStyle.cyan

/// A detached, click-through confirmation effect never delays window activation.
module MagicCardPlay =
    let durationMs = 260.0
    let private zoom = 1.16f
    let private gold = MagicCardStyle.gold
    let rimColor progress =
        let ms = progress*float32 durationMs
        Theme.blend (float (MagicCardLayout.glowAmount (ms/60.0f))) gold MagicRim.cyan
    let progressValues progress =
        // Reach the crest at full opacity, then ease back into the target.
        let ms = progress*float32 durationMs
        let travel = MagicCardLayout.glowAmount (ms/160.0f)
        let settle = MagicCardLayout.glowAmount ((ms-160.0f)/100.0f)
        let scale = 1.0f+(zoom-1.0f)*travel-0.12f*settle
        scale,112.0f*travel-16.0f*settle,byte(int(255.0f*(1.0f-settle)))
    let foldValues progress =
        let eased = MagicCardLayout.glowAmount progress
        1.0f-0.26f*eased,-56.0f*eased,byte(int(255.0f*(1.0f-eased)))
    let private overlayWindow (bounds:Rectangle) =
        let overlay =
            { new Form() with
                override _.ShowWithoutActivation = true
                override this.CreateParams =
                    let cp = base.CreateParams
                    // Form.TopMost activates the new handle during creation, dismissing
                    // the focused search popup as soon as a card starts to move.
                    cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TOPMOST ||| WindowsExtendedStyles.WS_EX_LAYERED
                                  ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW ||| WindowsExtendedStyles.WS_EX_NOACTIVATE
                                  ||| WindowsExtendedStyles.WS_EX_TRANSPARENT
                    cp
                override _.OnPaintBackground _ = () }
        overlay.FormBorderStyle <- FormBorderStyle.None
        overlay.ShowInTaskbar <- false
        overlay.StartPosition <- FormStartPosition.Manual
        overlay.Bounds <- bounds
        overlay
    let private overlayAt (bounds:Rectangle) duration paint release =
        let overlay = overlayWindow bounds
        let timer = new Timer(Interval=8)
        let clock = Diagnostics.Stopwatch()
        overlay.Disposed.Add(fun _ -> timer.Stop(); timer.Dispose(); release())
        timer.Tick.Add(fun _ ->
            let progress = float32(clock.Elapsed.TotalMilliseconds/duration)
            if progress>=1.0f then overlay.Close() else paint overlay.Handle progress)
        try
            OS().windowFromHwnd(overlay.Handle).dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED 1
            paint overlay.Handle 0.0f
            overlay.Show()
            clock.Start()
            timer.Start()
        with _ -> overlay.Dispose()
    /// Start with the precise popup pixels. The next frames always contain
    /// both layers, so a neighbour can never flash over the played card.
    let drawHand (g:Graphics) (first:Bitmap) (rest:Bitmap) (at:Point) progress =
        if progress<=0.0f then g.DrawImageUnscaled(first,at)
        else
            let opacity = 1.0f-MagicCardLayout.glowAmount (progress*float32 durationMs/140.0f)
            if opacity>0.0f then
                use fade = new Imaging.ImageAttributes()
                let matrix = Imaging.ColorMatrix()
                matrix.Matrix33 <- opacity
                fade.SetColorMatrix(matrix)
                g.DrawImage(rest,Rectangle(at,rest.Size),0,0,rest.Width,rest.Height,GraphicsUnit.Pixel,fade)

    let private paintCard (g:Graphics) (picture:Bitmap) (center:PointF) angle initialScale scale color glow =
        let width,height = float32 picture.Width*initialScale*scale,float32 picture.Height*initialScale*scale
        g.InterpolationMode <- Drawing2D.InterpolationMode.Bilinear
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.TranslateTransform(center.X,center.Y)
        g.RotateTransform(angle)
        g.TranslateTransform(-width/2.0f,-height/2.0f)
        use path = SettingsShapes.rounded (RectangleF(0.0f,0.0f,width,height)) (float32(Dpi.scale 11))
        MagicRim.depth g path (1.0f+(scale-1.0f)*10.0f)
        MagicRim.halo g path color glow
        g.DrawImage(picture,RectangleF(0.0f,0.0f,width,height))
        MagicRim.edge g width height color glow

    /// A captured card can leave the popup. Move its existing layered surface
    /// with the pointer; only a rim colour change needs a new bitmap.
    type internal Drag(picture:Bitmap, origin:Point, angle:float32) =
        let sine = abs(float32(sin(float angle*Math.PI/180.0)))
        let extent a b = int(ceil ((float32 a+float32 b*sine)/2.0f))+Dpi.scale 36
        let halfW,halfH = extent picture.Width picture.Height,extent picture.Height picture.Width
        let size = Size(2*halfW,2*halfH)
        let location (point:Point) = Point(point.X-halfW,point.Y-halfH)
        let overlay = overlayWindow (Rectangle(location origin,size))
        let mutable armed = false
        let mutable offset = Point.Empty
        member _.Armed = armed
        member _.Origin = origin
        member _.Offset = offset
        member _.Angle = angle
        member _.Center = Point(origin.X+offset.X,origin.Y+offset.Y)
        member this.Move(delta:Point,?returning:bool) =
            let ready = not (defaultArg returning false) && MagicCardLayout.playReady armed delta
            let changed = not overlay.Visible || ready<>armed
            let moved = delta<>offset
            armed <- ready
            offset <- delta
            let at = location this.Center
            if changed then
                use image = new Bitmap(size.Width,size.Height,Imaging.PixelFormat.Format32bppPArgb)
                use g = Graphics.FromImage(image)
                paintCard g picture (PointF(float32 halfW,float32 halfH)) angle 1.0f 1.0f (if ready then gold else MagicRim.cyan) 1.0f
                if not overlay.Visible then
                    OS().windowFromHwnd(overlay.Handle).dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED 1
                Win32Helper.UpdateLayeredWindow(overlay.Handle,at,image,255uy)
                if not overlay.Visible then overlay.Show()
            elif moved then Win32Helper.UpdateLayeredWindow(overlay.Handle,at)
        interface IDisposable with
            member _.Dispose() = overlay.Dispose()

    let private fly (picture:Bitmap) (center:PointF) initialScale angle (origin:Point) (first:Bitmap option) (rest:Bitmap) =
        let travel = Dpi.scale 112
        let dx = MagicCardLayout.drawOffset angle (float32 travel)
        let sine = abs(float32(sin(float angle*Math.PI/180.0)))
        let extent a b = int(ceil ((float32 a+float32 b*sine)*initialScale*zoom/2.0f))+Dpi.scale 36
        let halfWidth = extent picture.Width picture.Height+int(ceil(abs dx))
        let halfHeight = extent picture.Height picture.Width
        let flight = Rectangle(int center.X-halfWidth,int center.Y-halfHeight-travel,2*halfWidth,2*halfHeight+travel)
        let bounds = Rectangle.Union(Rectangle(origin,rest.Size),flight)
        let handAt = Point(origin.X-bounds.X,origin.Y-bounds.Y)
        let frame = new Bitmap(bounds.Width,bounds.Height,Imaging.PixelFormat.Format32bppPArgb)
        let paint hwnd progress =
            let scale,rise,alpha = progressValues progress
            use g = Graphics.FromImage(frame)
            g.Clear(Color.Transparent)
            drawHand g (defaultArg first rest) rest handAt progress
            if progress>0.0f || first.IsNone then
                let at = PointF(center.X-float32 bounds.X+rise*dx/112.0f,center.Y-float32 bounds.Y-rise*float32 travel/112.0f)
                paintCard g picture at angle initialScale scale (if first.IsNone then gold else rimColor progress) (float32 alpha/255.0f)
            Win32Helper.UpdateLayeredWindow(hwnd,bounds.Location,frame,alpha)
        overlayAt bounds durationMs paint (fun () ->
            frame.Dispose()
            picture.Dispose()
            first |> Option.iter(fun image -> image.Dispose())
            rest.Dispose())

    let show picture center initialScale angle origin first rest =
        fly picture center initialScale angle origin (Some first) rest
    let internal release (card:Drag) picture origin rest =
        let center = card.Center
        fly picture (PointF(float32 center.X,float32 center.Y)) 1.0f card.Angle origin None rest

    let fold (picture:Bitmap) (origin:Point) =
        let size = picture.Size
        let frame = new Bitmap(size.Width,size.Height,Imaging.PixelFormat.Format32bppPArgb)
        let paint hwnd progress =
            let scale,rise,alpha = foldValues progress
            let width,height = float32 size.Width*scale,float32 size.Height*scale
            use g = Graphics.FromImage(frame)
            g.Clear(Color.Transparent)
            g.CompositingMode <- Drawing2D.CompositingMode.SourceCopy
            g.InterpolationMode <- Drawing2D.InterpolationMode.NearestNeighbor
            g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
            if progress=0.0f then g.DrawImageUnscaled(picture,0,0)
            else g.DrawImage(picture,RectangleF((float32 size.Width-width)/2.0f,(float32 size.Height-height)/2.0f,width,height))
            let location = Point(origin.X,origin.Y-int(round(rise*float32(Dpi.scale 100)/100.0f)))
            Win32Helper.UpdateLayeredWindow(hwnd,location,frame,alpha)
        overlayAt (Rectangle(origin,size)) 140.0 paint (fun () -> frame.Dispose(); picture.Dispose())

type private CardPress = { index:int; start:Point; physical:bool }
type private CardPointer =
    | Idle
    | Pressed of CardPress
    | Dragging of CardPress * MagicCardPlay.Drag
    | Returning of MagicCardPlay.Drag * Point * float

type TaskSwitchIconView(windows:List2<TaskWindowItem>, ?workArea:Rectangle, ?search:unit -> unit, ?magic:bool, ?highlight:(string -> string -> (int*int) list), ?frosted:bool, ?tagBar:SwitchTagBar) =
    let background = SwitchPanelBackground(defaultArg frosted false && not (defaultArg magic false))
    let highlight = defaultArg highlight (fun _ _ -> [])
    let mutable query = ""
    let magic = defaultArg magic false && not SystemInformation.HighContrast
    let captures = Collections.Generic.Dictionary<IntPtr,Bitmap>()
    let pending = Collections.Generic.HashSet<IntPtr>()
    let completed = new Collections.Concurrent.ConcurrentQueue<IntPtr * Bitmap>()
    let captureGate = obj()
    let mutable captureClosed = false
    let sprites = Collections.Generic.Dictionary<int,struct(Bitmap * Bitmap)>()
    let paired = Collections.Generic.LinkedList<int>()
    let disposeSprite (struct(face:Bitmap,rest:Bitmap)) =
        if not (isNull face) then face.Dispose()
        if not (isNull rest) then rest.Dispose()
    let mutable deferred = false
    let mutable lastCanvas : Bitmap = null
    let mutable lastCards : struct(float32 * float32 * float32 * bool * Bitmap) array = [||]
    let mutable lastActiveTier = -1
    let mutable lastExpanding = false
    let discardSprite index =
        match sprites.TryGetValue index with
        | true,sprite ->
            paired.Remove(index:int) |> ignore
            disposeSprite sprite
            sprites.Remove index |> ignore
            lastCanvas <- null
        | _ -> ()
    let clearSprites() =
        deferred <- false
        lastCanvas <- null
        lastCards <- [||]
        lastActiveTier <- -1
        lastExpanding <- false
        for sprite in sprites.Values do disposeSprite sprite
        sprites.Clear()
        paired.Clear()
    let animation = new Timer(Interval=8)
    let mutable lifts : float32 array = [||]
    let mutable opening = 0.0f
    let mutable tilt = PointF.Empty
    let mutable targetTilt = PointF.Empty
    let motionClock = Diagnostics.Stopwatch.StartNew()
    let mutable motionStart = Double.NegativeInfinity
    let mutable returning = -1
    let mutable liftMs = MagicCardLayout.riseMs
    let mutable paintLead = 0.0
    let mutable transitionStart : float32 array = [||]
    let mutable transitionEnds : float array = [||]
    let mutable tierAnimating = false
    let mutable tierStartX : float32 array = [||]
    let mutable tierTargetX : float32 array = [||]
    let mutable tierTravelMs : float array = [||]
    let mutable tierCurrentX : float32 array = [||]
    let mutable tierStartExpand : float32 array = [||]
    let mutable tierTargetExpand : float32 array = [||]
    let mutable tierCurrentExpand : float32 array = [||]
    let mutable repaint = fun () -> ()
    let mutable exitTimer : Timer option = None
    let shownClock = Diagnostics.Stopwatch()
    let mutable sourceWindows = windows.list |> List.toArray
    let appNames = Collections.Generic.Dictionary<IntPtr,string>()
    let appName index =
        let (TaskWindowItem(hwnd,_)) = sourceWindows.[index]
        match appNames.TryGetValue hwnd with
        | true,name -> name
        | _ ->
            let name = TaskWindowDisplay.name hwnd
            appNames.[hwnd] <- name
            name
    let palette = Collections.Generic.Dictionary<Bitmap,Color * Color>()
    let colors (icon:Bitmap option) =
        match icon with
        | None -> Color.SlateGray,Color.SlateGray
        | Some image ->
            match palette.TryGetValue image with
            | true,value -> value
            | _ ->
                let value = MagicCardLayout.frameColors image
                palette.[image] <- value
                value
    let mutable groupScope = false
    let mutable hints : string array = [||]
    let iconSize = Dpi.scale 64
    let area = SwitcherArea.resolve workArea
    let gap = Dpi.scale 8
    let padding = Dpi.scale (if magic then 50 else 20)
    let cell,cardHeight =
        if magic then
            let size = MagicCardLayout.cardSize area.Size
            size.Width,size.Height
        else Dpi.scale 96,Dpi.scale 96
    let titleHeight = Dpi.scale 36
    let radius = Dpi.scale 12
    let mutable startLayeredInput : (string -> unit) -> (KeyEventArgs -> unit) -> (unit -> unit) * (unit -> unit) = fun _ _ -> ignore,ignore
    let mutable startFloatingInput : (string -> unit) -> (KeyEventArgs -> unit) -> (unit -> unit) = fun _ _ -> ignore
    let mutable stopInput : unit -> unit = ignore
    let cache = Collections.Generic.Dictionary<TaskWindowItem,Bitmap option>()
    let iconFor window =
        match cache.TryGetValue window with
        | true,icon -> icon
        | _ ->
            let icon = TaskWindowIcons.item window iconSize
            cache.Add(window,icon)
            icon
    let mutable items =
        windows.list |> List.map(fun (TaskWindowItem(hwnd,_) as item) ->
            OS().windowFromHwnd(hwnd).text,[],(if magic then None else iconFor item)) |> Array.ofList
    let mutable columns = max 1 (min items.Length ((area.Width*9/10-padding*2+gap)/(cell+gap)))
    // Wide enough for a readable title even with one or two windows.
    let magicWidth count = min (area.Width*9/10) (max (Dpi.scale 360) (count*cell+max 0 (count-1)*gap+padding*2))
    let mutable width = if magic then magicWidth items.Length else max (Dpi.scale 360) (columns*cell+(columns-1)*gap+padding*2)
    let mutable searchFieldHeight = 0
    let topInset() = padding+(if (tagBar |> Option.exists(fun bar -> bar.HasScope)) && not magic then Dpi.scale 22 else 0)
    let mutable gridTop = topInset()
    let mutable rows = if magic then 1 else max 1 ((items.Length+columns-1)/columns)
    let mutable height = gridTop+rows*cardHeight+(rows-1)*gap+titleHeight+padding/2+(if magic then Dpi.scale 100 else 0)
    let singleHeight = height
    let tierLayout count = MagicCardLayout.tiers count (width-padding*2) area.Height cell cardHeight
    let mutable tierColumns,tierRows,tierPitch = tierLayout items.Length
    let tierHeight() =
        if tierRows=1 then singleHeight else MagicCardLayout.tierBaseHeight cardHeight+(tierRows-1)*tierPitch
    do if magic then height <- tierHeight()
    let shadowPadding() = Dpi.scale (if tierRows=1 then 46 else 20)
    let mutable lastSearchPaint = Environment.TickCount
    let caretClock = Diagnostics.Stopwatch.StartNew()
    let mutable caretVisible = true
    let caretInterval = MagicSearchCaret.GetCaretBlinkTime()
    let titleFont = SettingsUi.font (SettingsUi.defaultFamily()) 11.0f FontStyle.Regular
    let mutable selected = 0
    let drawDots g bounds index =
        tagBar |> Option.iter(fun bar ->
            let (TaskWindowItem(hwnd,_)) = sourceWindows.[index]
            TagDot.besideIcon g bounds (Dpi.scale (if magic then 4 else 5)) (index=selected) (bar.Dots hwnd))
    let mutable closed = false
    let mutable shadow : TaskSwitchShadow option = None
    let mutable pointer = Idle
    let cardDetached() = match pointer with Dragging _ | Returning _ -> true | _ -> false
    let mutable pointerTick = fun () -> false
    let dragCancelled = Event<unit>()
    let hovered = Event<int>()
    let clicked = Event<int>()
    /// The panel as last rendered, which the window paints.
    let mutable frame : Bitmap = null
    let mutable searchPrevious : Bitmap = null
    let searchMotion = Diagnostics.Stopwatch()
    let mutable searchReveal = 1.0f
    let mutable groupSlide = false
    let transition = SwitchGroupTransition()
    let groupOffset() = if groupScope then Dpi.scale 24 else -Dpi.scale 24
    let centered (host:Size) (content:Size) dx =
        Point((host.Width-content.Width)/2+dx,(host.Height-content.Height)/2)
    let mutable replacementSelection : int option = None
    let searchDelay = new Timer(Interval=65)
    let mutable applySearch = fun () -> ()
    do searchDelay.Tick.Add(fun _ -> searchDelay.Stop(); applySearch())
    let form =
        let f =
            { new TaskSwitchPopup(if magic then WindowsExtendedStyles.WS_EX_LAYERED else 0) with
                // The rendered panel covers the whole window.
                override this.OnPaintBackground(e) = ()
                override this.OnPaint(e) =
                    if not magic && not (isNull frame) then
                        let size = this.ClientSize
                        if transition.PreviousSize.IsEmpty then e.Graphics.DrawImageUnscaled(frame,0,0)
                        else
                            background.Draw(e.Graphics,size,Point.Empty,this.BackColor)
                            let inset = Dpi.scale 4
                            let origin = centered size frame.Size transition.EntryOffset
                            let src = Rectangle.Inflate(Rectangle(Point.Empty,frame.Size),-inset,-inset)
                            e.Graphics.DrawImage(frame,origin.X+inset,origin.Y+inset,src,GraphicsUnit.Pixel)
                            transition.Draw(e.Graphics,centered size transition.PreviousSize 0,inset) }
        if not magic then f.BufferPaint()
        f.FormBorderStyle <- FormBorderStyle.None
        f.ShowInTaskbar <- false
        f.StartPosition <- FormStartPosition.Manual
        f.BackColor <- (SettingsColors.current()).surface
        search |> Option.iter(fun _ ->
            if magic then startLayeredInput <- SwitchSearchField.add f padding (Some(Dpi.scale 360))
            else startFloatingInput <- SwitchSearchField.openFloating f area (Dpi.scale 360))
        f.Bounds <- Rectangle(area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2,width,height)
        if not magic && not (SystemCorners.keep f (fun () -> (SettingsColors.current()).border)) then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 width,float32 height)) (float32 radius)
            f.Region <- new Region(shape)
        f
    let resetPointer() =
        let previous = pointer
        pointer <- Idle
        match previous with
        | Dragging(_,card) | Returning(card,_,_) -> (card :> IDisposable).Dispose()
        | _ -> ()
        if previous<>Idle && form.Capture then form.Capture <- false
    let updateRegion (bounds:Rectangle) =
        if not SystemCorners.supported.Value then
            let previous = form.Region
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 bounds.Width,float32 bounds.Height)) (float32 radius)
            form.Region <- new Region(shape)
            if not (isNull previous) then previous.Dispose()
    let swapShadow() =
        if form.Visible && not SystemInformation.HighContrast then
            let next = new TaskSwitchShadow(form)
            next.Show()
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            shadow <- Some next
        else
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            shadow <- None
    let setPanelBounds (bounds:Rectangle) complete =
        form.Bounds <- bounds
        updateRegion bounds
        if complete then swapShadow()
    /// Each row is centred, so a short last row sits in the middle.
    let cellBounds index =
        let row,column = index/columns,index%columns
        let inRow = min columns (items.Length-row*columns)
        let left = (width-(inRow*cell+(inRow-1)*gap))/2
        if magic then
            let step = if items.Length<2 then 0.0 else min (float(cell+gap)) (float(width-padding*2-cell)/float(items.Length-1))
            let left = (width-cell-int(step*float(max 0 (items.Length-1))))/2
            let inset = if searchFieldHeight>0 then max 0 (searchFieldHeight+gap-gridTop) else 0
            Rectangle(left+int(float index*step),gridTop+inset+(if index=selected then 0 else Dpi.scale 12),cell,cardHeight-inset-Dpi.scale 16)
        else Rectangle(left+column*(cell+gap),gridTop+row*(cell+gap),cell,cell)
    let fanSpan() = float32(max 0 (width-2*padding-cell))
    let rowCount row = min tierColumns (items.Length-row*tierColumns)
    let rowFan row = MagicCardLayout.fan (rowCount row) (fanSpan()) (float32 cell)
    let drawOrder() =
        if not magic then [0..items.Length-1]
        else
            let lift = if selected>=0 && selected<lifts.Length then lifts.[selected] else 1.0f
            MagicCardLayout.handoffOrder items.Length tierColumns selected lift
    let targetTierX targetSelected index =
        let row,column = index/tierColumns,index%tierColumns
        let focus = if row=targetSelected/tierColumns then targetSelected%tierColumns else -1
        float32 width/2.0f+MagicCardLayout.fanPosition (rowCount row) (rowFan row) focus column
    let targetPositions focus = Array.init items.Length (targetTierX focus)
    let snapTierLayout() =
        tierStartX <- targetPositions selected
        tierTargetX <- Array.copy tierStartX
        tierTravelMs <- Array.zeroCreate items.Length
        tierCurrentX <- Array.copy tierStartX
        tierStartExpand <- Array.init tierRows (fun r -> if r=selected/tierColumns then 1.0f else 0.0f)
        tierTargetExpand <- Array.copy tierStartExpand
        tierCurrentExpand <- Array.copy tierStartExpand
        tierAnimating <- false
        lastExpanding <- false
    do if magic then snapTierLayout()
    let beginMotion previous focus =
        let now = motionClock.Elapsed.TotalMilliseconds
        liftMs <- if previous<0 then MagicCardLayout.riseMs else MagicCardLayout.riseDuration (now-motionStart)
        motionStart <- now
        transitionStart <- Array.copy lifts
        if transitionEnds.Length<>lifts.Length then transitionEnds <- Array.zeroCreate lifts.Length
        MagicCardLayout.retarget lifts transitionEnds returning previous focus now liftMs
        returning <- previous
    let advanceTierMotion elapsed =
        if tierAnimating && tierCurrentX.Length=items.Length && tierCurrentExpand.Length=tierRows then
            let p = MagicCardLayout.elevation (float32(elapsed/MagicCardLayout.riseMs))
            let eased = MagicCardLayout.extraction p
            for i in 0..tierCurrentX.Length-1 do
                if tierCurrentX.[i]<>tierTargetX.[i] then
                    let duration = tierTravelMs.[i]
                    if elapsed>=duration then tierCurrentX.[i] <- tierTargetX.[i]
                    else
                        let moved = MagicCardLayout.extraction (float32(elapsed/duration))
                        tierCurrentX.[i] <- tierStartX.[i]+(tierTargetX.[i]-tierStartX.[i])*moved
            for r in 0..tierCurrentExpand.Length-1 do
                tierCurrentExpand.[r] <- tierStartExpand.[r]+(tierTargetExpand.[r]-tierStartExpand.[r])*eased
            if p>=1.0f then
                tierAnimating <- false
            true
        else false
    // Keep the heading in its lane as the card moves along the fan.
    // Painting and hit testing use this same pose.
    let fanPose x restY y rotation scale =
        let pivot = (float32 cardHeight/2.0f-float32(Dpi.scale 24))*float32(sin(float rotation*Math.PI/180.0))
        x-pivot+MagicCardLayout.drawOffset rotation (restY-y),y,rotation,scale
    let singlePose index =
        let n = items.Length
        let t = if n<2 then 0.0f else float32 index/float32(n-1)*2.0f-1.0f
        let raised = if index<lifts.Length then lifts.[index] else (if index=selected then 1.0f else 0.0f)
        let angle = MagicCardLayout.fanAngle n
        // Rotation already drops the left-aligned heading near the edge of the fan.
        let arch = t*t*angle*float32(Dpi.scaleF 2.5)
        let rotation = t*angle
        let slide = if groupSlide && searchMotion.IsRunning then MagicCardLayout.cycleOffset (float32(groupOffset())) (float32 searchMotion.Elapsed.TotalMilliseconds/180.0f) else 0.0f
        let offset = float32(Dpi.scale 8)*opening
        let half = float32 cardHeight/2.0f
        let rest = float32(Dpi.scale 118)+arch+half+offset
        // Growing the face already raises its heading. Lift from its own slot
        // so the outer cards never have to climb to the centre of the fan.
        let lift = min (float32(Dpi.scale 22)) (float32(Dpi.scale 58)-half*(MagicCardLayout.focusScale-1.0f))
        let travel =
            if searchFieldHeight=0 then lift else
            let corner = float32 cell/2.0f*abs(float32(sin(float rotation*Math.PI/180.0)))
            let limit = float32(Dpi.scale 64)+(half+corner)*MagicCardLayout.focusScale+offset
            min lift (max 0.0f (rest-limit))
        let y = rest-travel*raised
        fanPose (tierCurrentX.[index]+slide) rest y rotation (1.0f+(MagicCardLayout.focusScale-1.0f)*raised)
    let tierExpand r =
        if r<tierCurrentExpand.Length then tierCurrentExpand.[r]
        elif r=selected/tierColumns then 1.0f
        else 0.0f
    // Reserve the full raised face once, sharing the space between rows during a handoff.
    let tierGrowth = float32 cardHeight*(MagicCardLayout.focusScale-1.0f)/2.0f
    let tierLift = max 0.0f (float32(Dpi.scale 44)-tierGrowth)
    let tierHeadroom = tierGrowth+tierLift+float32(Dpi.scale 8)
    let tierTopF row =
        let extra = float32(MagicCardLayout.raisedHeight cardHeight+Dpi.scale 28-tierPitch)
        let mutable y = float32(Dpi.scale 56)+tierHeadroom*tierExpand row
        for r in 0..row-1 do y <- y+float32 tierPitch+extra*tierExpand r
        y
    let tierBounds row =
        let top = int(round(tierTopF row))
        let weight = tierExpand row
        // Preserve the lower corners of the tilted icons even at the minimum row pitch.
        let gap = min (Dpi.scale 9) (tierPitch-Dpi.scale 66)
        let collapsedSpan = float32(tierPitch-gap)
        let expandedSpan = float32(cardHeight+Dpi.scale 20)+tierGrowth
        let bottom =
            if row<tierRows-1 then int(round(tierTopF(row+1)))-int(round(float32 gap+float32(Dpi.scale 2-gap)*weight))
            else top+int(round(collapsedSpan+(expandedSpan-collapsedSpan)*weight))
        let clipTop = top-int(ceil tierHeadroom)-Dpi.scale 18
        Rectangle(0,clipTop,width,max 1 (bottom-clipTop))
    let pose index =
        if tierRows=1 then singlePose index
        else
            let row,column = index/tierColumns,index%tierColumns
            let count = min tierColumns (items.Length-row*tierColumns)
            let t = if count<2 then 0.0f else float32 column/float32(count-1)*2.0f-1.0f
            let raised = if index<lifts.Length then lifts.[index] else (if index=selected then 1.0f else 0.0f)
            let x = if index<tierCurrentX.Length then tierCurrentX.[index] else targetTierX selected index
            // A fast lift can outpace the space opening above a new row.
            let rise = min raised (tierExpand row)
            let arch = t*t*float32(Dpi.scale 5)
            let rest = tierTopF row+float32 cardHeight/2.0f+arch
            let y = rest+(tierGrowth-arch)*raised-(tierGrowth+tierLift)*rise
            fanPose x rest y (t*MagicCardLayout.tierAngle) (1.0f+raised*(MagicCardLayout.focusScale-1.0f))
    let transform index =
        let x,y,angle,scale = pose index
        let matrix = new Drawing2D.Matrix()
        matrix.Translate(x,y)
        matrix.Rotate(angle)
        if tierRows=1 && index=selected && not tilt.IsEmpty then
            matrix.Shear(tilt.Y*0.018f,tilt.X*0.032f)
        matrix.Scale(scale,scale)
        matrix.Translate(-float32 cell/2.0f,-float32 cardHeight/2.0f)
        matrix
    // The deterministic paper grain is the same on every card, including preview refreshes.
    let makeGrain() =
        let image = new Bitmap(cell,cardHeight,Imaging.PixelFormat.Format32bppPArgb)
        use cg = Graphics.FromImage(image)
        let inner = Rectangle(Dpi.scale 9,Dpi.scale 9,cell-Dpi.scale 18,cardHeight-Dpi.scale 18)
        use inset = SettingsShapes.rounded (RectangleF(float32 inner.X,float32 inner.Y,float32 inner.Width,float32 inner.Height)) (float32(Dpi.scale 6))
        let grain = Random(73)
        let texture (bounds:Rectangle) count =
            use light = new SolidBrush(Color.FromArgb(15,255,249,225))
            use dark = new SolidBrush(Color.FromArgb(10,60,39,18))
            for i in 0..count do
                let x,y = bounds.Left+grain.Next(max 1 bounds.Width),bounds.Top+grain.Next(max 1 bounds.Height)
                cg.FillRectangle((if i%2=0 then light else dark),x,y,max 1 (Dpi.scale 1),max 1 (Dpi.scale 1))
        let frameState = cg.Save()
        cg.SetClip(inset)
        texture inner (cell*cardHeight/16)
        use fiber = new Pen(Color.FromArgb(10,244,232,206),float32(Dpi.scale 1))
        for _ in 0..cell*cardHeight/280 do
            let x,y = inner.Left+grain.Next(inner.Width),inner.Top+grain.Next(inner.Height)
            cg.DrawLine(fiber,x,y,x+Dpi.scale(grain.Next(2,5)),y)
        cg.Restore(frameState)
        image
    let header = Rectangle(Dpi.scale 18,Dpi.scale 18,cell-Dpi.scale 36,Dpi.scale 44)
    let footer = Rectangle(header.X,cardHeight-Dpi.scale 72,header.Width,Dpi.scale 53)
    let preview = Rectangle(header.X,header.Bottom,header.Width,footer.Top-header.Bottom)
    // The same native crop covers the raised card in every row.
    let captureSize =
        let pixels n = int(ceil(float32 n*MagicCardLayout.focusScale))+1
        Size(pixels preview.Width,pixels preview.Height)
    let cardIconBounds index =
        let fan = rowFan (index/tierColumns)
        let size = max 1 (min (Dpi.scale 25) (int fan.step-Dpi.scale 4))
        let left = min (Dpi.scale 23) (max 0 (int fan.step-size-Dpi.scale 2))
        Rectangle(left,header.Y+(header.Height-size)/2,size,size)
    /// Text, icon and hints belong to the face. Their anchors and wrapping
    /// are independent of the selection, including on a wrap or reversal.
    let drawLabels (cg:Graphics) index =
        let title,titleRuns,_ = items.[index]
        let icon = cardIconBounds index
        drawDots cg icon index
        iconFor sourceWindows.[index] |> Option.iter(fun picture ->
            cg.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            cg.DrawImage(picture,icon))
        let face = SettingsUi.font (UiFace.semibold()) 11.0f FontStyle.Regular
        use format = new StringFormat(Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap,LineAlignment=StringAlignment.Center)
        let marked (value:string) runs font (box:RectangleF) (layout:StringFormat) =
            let state = cg.Save()
            cg.SetClip(box,Drawing2D.CombineMode.Intersect)
            for chunk in runs |> List.filter(fun (start,length) -> start>=0 && length>0 && start+length<=value.Length) |> List.chunkBySize 32 do
                use measuring = layout.Clone() :?> StringFormat
                measuring.SetMeasurableCharacterRanges(chunk |> List.map(fun (start,length) -> CharacterRange(start,length)) |> List.toArray)
                let regions = cg.MeasureCharacterRanges(value,font,box,measuring)
                use fill = new SolidBrush(Color.FromArgb(145,245,191,65))
                for region in regions do
                    use region = region
                    let bounds = region.GetBounds(cg)
                    if bounds.Width>0.0f && bounds.Height>0.0f then
                        use mark = SettingsShapes.rounded bounds (float32(Dpi.scale 3))
                        cg.FillPath(fill,mark)
            cg.DrawString(value,font,Brushes.Black,box,layout)
            cg.Restore(state)
        let nameBox = RectangleF(float32(header.X+Dpi.scale 35),float32 header.Y,float32(header.Width-Dpi.scale 40),float32 header.Height)
        if nameBox.Width>=float32(Dpi.scale 22) then
            marked (appName index) (highlight query (appName index)) face nameBox format
        let titleBox = RectangleF(float32(footer.X+Dpi.scale 7),float32(footer.Y+Dpi.scale 3),float32(footer.Width-Dpi.scale 14),float32(footer.Height-Dpi.scale 6))
        if titleBox.Width>=float32(Dpi.scale 22) then
            use titleFormat = new StringFormat(Trimming=StringTrimming.EllipsisWord,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.LineLimit)
            marked title titleRuns (SettingsUi.font (SettingsUi.defaultFamily()) 10.5f FontStyle.Regular) titleBox titleFormat
    let drawHint (cg:Graphics) index =
        if index<hints.Length && hints.[index]<>"" then
            let fan = rowFan (index/tierColumns)
            let face = SettingsUi.font (UiFace.semibold()) 11.0f FontStyle.Regular
            let label = hints.[index]
            let badgeWidth = max (Dpi.scale 28) (int(Math.Ceiling(float(cg.MeasureString(label,face).Width)))+Dpi.scale 12)
            let badgeX = max 0 (min (preview.Left+Dpi.scale 4) (int fan.step-badgeWidth-Dpi.scale 2))
            let badge = RectangleF(float32 badgeX,float32(preview.Top+Dpi.scale 4),float32 badgeWidth,float32(Dpi.scale 26))
            for spread in 4 .. -1 .. 1 do
                let radius = float32(Dpi.scale spread)
                let shadowBox = RectangleF(badge.X-radius,badge.Y+float32(Dpi.scale 2)-radius,badge.Width+radius*2.0f,badge.Height+radius*2.0f)
                use shadow = SettingsShapes.rounded shadowBox (float32(Dpi.scale 5)+radius)
                use shade = new SolidBrush(Color.FromArgb(28,0,0,0))
                cg.FillPath(shade,shadow)
            use outline = SettingsShapes.rounded badge (float32(Dpi.scale 5))
            use fill = new SolidBrush(Color.FromArgb(245,27,30,35))
            use edge = new Pen(Color.FromArgb(190,230,225,205),float32(Dpi.scale 1))
            cg.FillPath(fill,outline)
            cg.DrawPath(edge,outline)
            use centered = new StringFormat(Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center)
            cg.DrawString(label,face,Brushes.White,badge,centered)

    let cardColor index =
        let icon = iconFor sourceWindows.[index]
        let c1,c2 = colors icon
        c1,MagicCardStyle.mute c1,MagicCardStyle.mute c2
    let panelOutline() =
        let box = RectangleF(float32 header.X,float32 header.Y,float32 header.Width,float32(footer.Bottom-header.Top))
        SettingsShapes.rounded box (float32(Dpi.scale 5))
    let faceGraphics (image:Bitmap) =
        let cg = Graphics.FromImage(image)
        cg.ScaleTransform(float32 image.Width/float32 cell,float32 image.Height/float32 cardHeight)
        cg.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        cg.TextRenderingHint <- Drawing.Text.TextRenderingHint.AntiAliasGridFit
        cg
    let blankFace() =
        let pixels size = int(round(float32 size*MagicCardLayout.focusScale))
        new Bitmap(pixels cell,pixels cardHeight,Imaging.PixelFormat.Format32bppPArgb)
    // Scale the grain and panels to raised pixels just once. Only the
    // coloured frame underneath and the window details differ per card.
    let cardPaper =
        lazy (
            use grain = makeGrain()
            let image = blankFace()
            use cg = faceGraphics image
            cg.DrawImage(grain,Rectangle(0,0,cell,cardHeight))
            // All three panels share one contour; only the outside corners are rounded.
            use faceOutline = panelOutline()
            cg.SetClip(faceOutline,Drawing2D.CombineMode.Intersect)
            for box in [header;footer] do
                use paper = new Drawing2D.LinearGradientBrush(box,Color.FromArgb(240,230,207),Color.FromArgb(219,204,175),90.0f)
                cg.FillRectangle(paper,box)
                cg.DrawImage(grain,box,box,GraphicsUnit.Pixel)
            use bg = new SolidBrush(Color.FromArgb(26,29,34))
            cg.FillRectangle(bg,preview)
            image)
    let drawStock (baseColor:Color) (accent:Color) =
        let image = blankFace()
        use cg = faceGraphics image
        let rect = RectangleF(0.5f,0.5f,float32 cell-1.0f,float32 cardHeight-1.0f)
        use shell = SettingsShapes.rounded rect (float32(Dpi.scale 10))
        cg.FillPath(Brushes.Black,shell)
        use rimBrush = new Drawing2D.LinearGradientBrush(rect,Color.FromArgb(125,170,180,190),Color.FromArgb(115,170,180,190),90.0f)
        use rim = new Pen(rimBrush,float32(Dpi.scale 1))
        cg.DrawPath(rim,shell)
        let inner = Rectangle(Dpi.scale 9,Dpi.scale 9,cell-Dpi.scale 18,cardHeight-Dpi.scale 18)
        let innerBox = RectangleF.op_Implicit inner
        use tint = MagicCardStyle.tint innerBox baseColor accent
        use inset = SettingsShapes.rounded (RectangleF(float32 inner.X,float32 inner.Y,float32 inner.Width,float32 inner.Height)) (float32(Dpi.scale 6))
        cg.FillPath(tint,inset)
        use bevel = MagicCardStyle.bevel innerBox
        use lip = new Pen(bevel,float32(Dpi.scaleF 1.5))
        cg.DrawPath(lip,inset)
        cg.ResetTransform()
        cg.DrawImageUnscaled(cardPaper.Value,0,0)
        image
    let printFace index (c1:Color) (baseColor:Color) (image:Bitmap) =
        let title,_,_ = items.[index]
        let (TaskWindowItem(hwnd,_)) = sourceWindows.[index]
        if not(captures.ContainsKey hwnd) then
            MagicPreviewCache.load hwnd |> Option.iter(fun image -> captures.[hwnd] <- image)
        let icon = iconFor sourceWindows.[index]
        use cg = faceGraphics image
        use faceOutline = panelOutline()
        let faceState = cg.Save()
        cg.SetClip(faceOutline,Drawing2D.CombineMode.Intersect)
        match captures.TryGetValue hwnd with
        | true,picture ->
            // Copy native text directly. The final card transform handles movement and tilt.
            let target = MagicCardLayout.previewPixels (Size(cell,cardHeight)) image.Size preview
            let state = cg.Save()
            cg.ResetTransform()
            if picture.Width>=target.Width && picture.Height>=target.Height then
                cg.DrawImageUnscaledAndClipped(picture,target)
            else
                let source = MagicCardLayout.previewSource picture.Size target.Size
                cg.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                cg.DrawImage(picture,target,source.X,source.Y,source.Width,source.Height,GraphicsUnit.Pixel)
            cg.Restore(state)
        | _ ->
            let toned = Color.FromArgb(30+int c1.R/6,30+int c1.G/6,30+int c1.B/6)
            use backdrop = new Drawing2D.LinearGradientBrush(preview,toned,Color.FromArgb(22,24,29),90.0f)
            cg.FillRectangle(backdrop,preview)
            icon |> Option.iter(fun picture -> cg.DrawImage(picture,Rectangle(preview.X+(preview.Width-iconSize)/2,preview.Y+(preview.Height-iconSize)/2-Dpi.scale 18,iconSize,iconSize)))
            use fallbackFormat = new StringFormat(Alignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisWord)
            cg.DrawString(title,SettingsUi.defaultBodyFont(),Brushes.White,RectangleF(float32(preview.X+Dpi.scale 10),float32(preview.Y+preview.Height/2+Dpi.scale 28),float32(preview.Width-Dpi.scale 20),float32(Dpi.scale 50)),fallbackFormat)
        cg.Restore(faceState)
        use glint = new Pen(Color.FromArgb(140,255,246,224),float32(Dpi.scale 2))
        cg.DrawPath(glint,faceOutline)
        use joiningEdge = new Pen(Color.FromArgb(max 18 (int baseColor.R*2/5),max 16 (int baseColor.G*2/5),max 14 (int baseColor.B*2/5)),float32(Dpi.scaleF 1.1))
        cg.DrawPath(joiningEdge,faceOutline)
        // Keep the preview flush with the paper, separated only by a fine rule.
        for y in [header.Bottom;footer.Top] do
            cg.DrawLine(joiningEdge,header.Left,y,header.Right,y)
        drawLabels cg index
    let restingCard pad angle (source:Bitmap) =
        let image = new Bitmap(cell+pad*2,cardHeight+pad*2,Imaging.PixelFormat.Format32bppPArgb)
        use g = Graphics.FromImage(image)
        g.InterpolationMode <- Drawing2D.InterpolationMode.Bilinear
        g.TranslateTransform(float32 image.Width/2.0f,float32 image.Height/2.0f)
        g.RotateTransform(angle)
        g.TranslateTransform(-float32 cell/2.0f,-float32 cardHeight/2.0f)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use path = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 cell,float32 cardHeight)) (float32(Dpi.scale 10))
        MagicRim.depth g path 0.0f
        CardRaster.Draw(image,g,source,Size(cell,cardHeight),Rectangle(Point.Empty,image.Size))
        use dim = new SolidBrush(Color.FromArgb(32,6,11,21))
        g.FillPath(dim,path)
        image

    // Keep both poses for recently used cards, even when the whole hand
    // would exceed the 16 MiB allowance for the second raster.
    let remember index upright (face:Bitmap) (rest:Bitmap) =
        sprites.[index] <- struct(face,rest)
        if not(isNull face || isNull rest) then
            if upright || index=returning then paired.AddFirst(index) |> ignore
            else paired.AddLast(index) |> ignore
            let bytes = 4L*int64(max (face.Width*face.Height) (rest.Width*rest.Height))
            if bytes*int64 paired.Count>16L*1024L*1024L then
                let old = paired.Last.Value
                paired.RemoveLast()
                let struct(front,back) = sprites.[old]
                if old=selected || (old<lifts.Length && lifts.[old]>0.0f) then
                    back.Dispose()
                    sprites.[old] <- struct(front,null)
                else
                    front.Dispose()
                    sprites.[old] <- struct(null,back)
    let cardSprite index upright =
        let _,struct(face,rest) = sprites.TryGetValue index
        let cached = if upright then face else rest
        if not (isNull cached) then
            if upright && not(isNull rest) && paired.First.Value<>index then
                paired.Remove(index) |> ignore
                paired.AddFirst(index) |> ignore
            cached
        else
            let source =
                if not(isNull face) then face else
                let c1,baseColor,accent = cardColor index
                let image = drawStock baseColor accent
                printFace index c1 baseColor image
                image
            if upright then
                remember index true source rest
                source
            else
                let _,_,angle,_ = pose index
                let image = restingCard (shadowPadding()) angle source
                remember index false source image
                image

    // Prioritize the selected window and stop polling once the capture workers are busy.
    let requestCaptures() =
        let mutable offset = 0
        while offset<sourceWindows.Length && MagicCapture.slots.CurrentCount>0 do
            let index = (max 0 selected+offset)%sourceWindows.Length
            offset <- offset+1
            let (TaskWindowItem(hwnd,_)) = sourceWindows.[index]
            if sprites.ContainsKey index && not(pending.Contains hwnd) && not(WinUserApi.IsIconic hwnd) && MagicCapture.slots.Wait(0) then
                pending.Add hwnd |> ignore
                let identity = MagicPreviewCache.identity hwnd
                let target = captureSize
                Threading.ThreadPool.QueueUserWorkItem(fun _ ->
                    try
                        try
                            let mutable ok = false
                            use original = Win32Helper.PrintWindow(hwnd,&ok)
                            let mutable nonBlack = false
                            if ok then
                                for y in 0..max 1 (original.Height/12)..original.Height-1 do
                                    for x in 0..max 1 (original.Width/12)..original.Width-1 do
                                        let pixel = original.GetPixel(x,y)
                                        if int pixel.R+int pixel.G+int pixel.B>35 then nonBlack <- true
                            if ok && nonBlack then
                                let window = Win32Helper.GetWindowRectangle(hwnd)
                                let visible = Win32Helper.GetVisibleWindowRectangle(hwnd)
                                let content = MagicCapture.contentBounds hwnd window visible target
                                let bounds = MagicCardLayout.captureBounds original.Size window content target
                                let picture = original.Clone(bounds,Imaging.PixelFormat.Format32bppPArgb)
                                MagicPreviewCache.save hwnd identity picture
                                lock captureGate (fun () -> if captureClosed || MagicPreviewCache.identity hwnd<>identity then picture.Dispose() else completed.Enqueue(hwnd,picture))
                        with _ -> ()
                    finally MagicCapture.slots.Release() |> ignore) |> ignore
    let mutable queuedSelection = false
    let advanceFrame() =
        queuedSelection <- false
        if not closed && not(pointerTick()) then
            let now = Environment.TickCount
            // Sample the pose for presentation. A queued timer can fire
            // immediately after Tab, before a single pixel has moved.
            let elapsed = motionClock.Elapsed.TotalMilliseconds-motionStart+paintLead
            let mutable changed = searchMotion.IsRunning
            if advanceTierMotion elapsed then changed <- true
            if opening>0.0f then
                opening <- 1.0f-MagicCardLayout.extraction (float32(shownClock.Elapsed.TotalMilliseconds/MagicCardLayout.openingMs))
                changed <- true
            if tilt<>targetTilt then
                let approach a b = if abs(b-a)<0.01f then b else a+(b-a)*0.35f
                tilt <- PointF(approach tilt.X targetTilt.X,approach tilt.Y targetTilt.Y)
                lastCanvas <- null
                changed <- true
            if searchMotion.IsRunning && searchMotion.ElapsedMilliseconds>=180L then
                searchMotion.Stop()
                if not(isNull searchPrevious) then searchPrevious.Dispose(); searchPrevious <- null
            for i in 0..lifts.Length-1 do
                let target = if i=selected then 1.0f else 0.0f
                if lifts.[i]<>target then
                    let duration = transitionEnds.[i]-motionStart
                    let progress = if duration<=elapsed then 1.0f else float32(elapsed/duration)
                    let next = MagicCardLayout.transitionValue (i=selected) transitionStart.[i] progress
                    if next<>lifts.[i] then
                        lifts.[i] <- next
                        changed <- true
            let mutable result = Unchecked.defaultof<IntPtr * Bitmap>
            // A detached card borrows its current face. Let the rest of the
            // hand settle, but defer replacing previews until the drop.
            if not(cardDetached()) && elapsed>=MagicCardLayout.riseMs && completed.TryDequeue(&result) then
                let hwnd,image = result
                match captures.TryGetValue hwnd with true,old -> old.Dispose() | _ -> ()
                captures.[hwnd] <- image
                for i in 0..sourceWindows.Length-1 do
                    let (TaskWindowItem(window,_)) = sourceWindows.[i]
                    if window=hwnd then
                        discardSprite i
                        changed <- true
            requestCaptures()
            let nextCaret = caretInterval=0u || caretInterval=UInt32.MaxValue || (caretClock.ElapsedMilliseconds/int64 caretInterval)%2L=0L
            let caretDue = searchFieldHeight>0 && (nextCaret<>caretVisible || now-lastSearchPaint>=500)
            caretVisible <- nextCaret
            if changed || caretDue || deferred then
                lastSearchPaint <- now
                repaint()
    do animation.Tick.Add(fun _ -> advanceFrame())
    // Don't wait for a low-priority WM_TIMER after an idle hand. Coalesce
    // queued navigation and let a normal motion tick satisfy the request.
    let requestSelectionFrame() =
        if not queuedSelection then
            queuedSelection <- true
            form.BeginInvoke(Action(fun () ->
                if queuedSelection && not closed && animation.Enabled then advanceFrame())) |> ignore
    member internal _.PointerHeld = match pointer with Pressed _ | Dragging _ -> true | _ -> false
    member internal _.DragCancelled = dragCancelled.Publish
    member _.HasDeferredCards = deferred
    member _.FlushSearch() =
        if searchDelay.Enabled then
            searchDelay.Stop()
            applySearch()
    member _.CardIconCenter index =
        use matrix = transform index
        let icon = cardIconBounds index
        let points = [|PointF(float32(icon.X+icon.Width/2),float32(icon.Y+icon.Height/2))|]
        matrix.TransformPoints points
        Point.Round points.[0]
    member _.Size = Size(width,height)
    /// The window whose icon is at a point in the panel, if any.
    member _.IndexAt(point:Point) =
        let point =
            if magic || transition.PreviousSize.IsEmpty then point
            else
                let origin = centered form.ClientSize (Size(width,height)) transition.EntryOffset
                Point(point.X-origin.X,point.Y-origin.Y)
        drawOrder() |> List.rev |> List.tryFind(fun index ->
            if magic && tierRows>1 && not((tierBounds (index/tierColumns)).Contains point) then false
            elif magic then
                use matrix = transform index
                matrix.Invert()
                let points = [|PointF(float32 point.X,float32 point.Y)|]
                matrix.TransformPoints(points)
                RectangleF(0.0f,0.0f,float32 cell,float32 cardHeight).Contains(points.[0])
            else (cellBounds index).Contains(point))
    /// The panel as drawn, transparent outside its rounded shape.
    member _.Render(?target:Bitmap,?omitSelection:bool) =
        // Opaque, like the list: the window's rounded region trims the corners. With no alpha
        // channel the title can be drawn with ClearType as everywhere else in the settings UI;
        // text drawn over transparency only gets greyscale smoothing, and looks washed out.
        let bitmap =
            match target with
            | Some bitmap when bitmap.Width=width && bitmap.Height=height -> bitmap
            | _ -> new Bitmap(width,height,if magic then Imaging.PixelFormat.Format32bppPArgb else Imaging.PixelFormat.Format24bppRgb)
        use g = Graphics.FromImage(bitmap)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.InterpolationMode <- if magic then Drawing2D.InterpolationMode.Bilinear else Drawing2D.InterpolationMode.HighQualityBicubic
        let p = SettingsColors.current()
        let highContrast = SystemInformation.HighContrast
        if not magic then background.Draw(g,Size(width,height),Point.Empty,p.surface)
        // Windows 11 outlines it with its own rounded corners.
        if not magic && not SystemCorners.supported.Value then
            use outline = SettingsShapes.rounded (SettingsShapes.outlineRect width height) (float32 radius)
            use border = new Pen(p.border)
            g.DrawPath(border,outline)
        if magic then
            g.TextRenderingHint <- Drawing.Text.TextRenderingHint.AntiAliasGridFit
            let folding = defaultArg omitSelection false
            if not folding then
                let progress = if searchMotion.IsRunning then min 1.0f (float32 searchMotion.Elapsed.TotalMilliseconds/180.0f) else 1.0f
                searchReveal <- progress*progress*(3.0f-2.0f*progress)
            // In a crowded fan only a narrow edge shows. Paint those backs immediately,
            // then fill the faces between input events, starting with the exposed cards.
            deferred <- false
            let crowded = items.Length>16 && width-2*padding-cell < (items.Length-1)*cell/2 && hints.Length=0
            let moving = form.Visible && (tierAnimating || (lifts |> Array.exists(fun lift -> lift>0.0f && lift<1.0f)))
            let first = sprites.Count=0 && not folding
            let exposed i = i=items.Length-1 || abs(i-selected)<=1
            let previouslyDrawn i =
                if i>=lastCards.Length then false else
                let struct(_,_,_,_,image) = lastCards.[i]
                not(isNull image)
            let order = if folding then drawOrder() |> List.filter ((<>) selected) else drawOrder()
            let states = Array.init items.Length (fun index ->
                let lift = if index<lifts.Length then lifts.[index] else 0.0f
                let x,y,_,_ = pose index
                let raster =
                    match sprites.TryGetValue index with
                    | true,_ -> cardSprite index (index=selected || lift>0.0f)
                    | _ when crowded && index<>selected && lift=0.0f && not(previouslyDrawn index) &&
                             (folding || moving || not(exposed index)) -> null
                    | _ -> cardSprite index (index=selected || lift>0.0f)
                struct(x,y,lift,(index=selected),raster))
            // Filling a placeholder on release makes it flash before the hand fades.
            if crowded && not folding then
                let budget = Diagnostics.Stopwatch.StartNew()
                let mutable offset = 0
                while offset<items.Length do
                    let index = (max 0 selected+offset)%items.Length
                    let struct(x,y,lift,active,raster) = states.[index]
                    if isNull raster then
                        let nearby = index/tierColumns=selected/tierColumns && (returning<0 || exposed index)
                        let ready = motionClock.Elapsed.TotalMilliseconds-motionStart>=50.0
                        if budget.ElapsedMilliseconds<3L && (not moving || (not first && nearby && ready)) then
                            states.[index] <- struct(x,y,lift,active,cardSprite index false)
                        else deferred <- true
                    offset <- offset+1
            // Recompose only the strip covered by a changed card, in the original stack order.
            // A group snapshot or a fresh target still needs a complete frame.
            let activeTier = if tierRows>1 then selected/tierColumns else -1
            let sameFrame = isNull searchPrevious && items.Length>0
            // Only a vertical expansion moves the clipping boundary between rows.
            let expanding = tierRows>1 && tierAnimating && tierStartExpand<>tierTargetExpand
            let reuse = sameFrame && lastActiveTier=activeTier && not expanding && not lastExpanding
            // Include the far corner of a tilted, enlarged card on narrow repaints.
            let maxAngle = if tierRows=1 then MagicCardLayout.fanAngle items.Length else MagicCardLayout.tierAngle
            let radiusX = int(ceil ((float32 cell+float32 cardHeight*float32(sin(float maxAngle*Math.PI/180.0)))*MagicCardLayout.focusScale/2.0f))+Dpi.scale 30
            let mutable left,right = 0,width
            if reuse && Object.ReferenceEquals(lastCanvas,bitmap) && lastCards.Length=states.Length then
                left <- width
                right <- 0
                for i in 0..states.Length-1 do
                    let struct(x,y,lift,active,raster) = states.[i]
                    let struct(px,py,oldLift,wasActive,oldRaster) = lastCards.[i]
                    if (folding && i=selected) || x<>px || y<>py || lift<>oldLift || active<>wasActive || not(Object.ReferenceEquals(raster,oldRaster)) then
                        left <- min left (int(min x px)-radiusX)
                        right <- max right (int(max x px)+radiusX)
                if searchFieldHeight>0 then
                    for input in form.Controls do
                        left <- min left (input.Left-Dpi.scale 6)
                        right <- max right (input.Right+Dpi.scale 6)
                let strip = Rectangle(left,0,max 0 (right-left),height)
                g.SetClip strip
                g.CompositingMode <- Drawing2D.CompositingMode.SourceCopy
                g.FillRectangle(Brushes.Transparent,strip)
                g.CompositingMode <- Drawing2D.CompositingMode.SourceOver
            else g.Clear(Color.Transparent)
            lastCanvas <- if sameFrame && not folding then bitmap else null
            lastCards <- states
            lastActiveTier <- if sameFrame then activeTier else -1
            lastExpanding <- sameFrame && expanding
            use back = SettingsShapes.rounded (RectangleF(0.5f,0.5f,float32 cell-1.0f,float32 cardHeight-1.0f)) (float32(Dpi.scale 10))
            use rim = new Pen(Color.FromArgb(115,125,140),float32(Dpi.scale 1))
            use paper = new SolidBrush(Color.FromArgb(37,42,50))
            let stripClip = g.ClipBounds
            for index in order do
                let struct(x,y,lift,_,raster) = states.[index]
                let clip =
                    if tierRows=1 then stripClip
                    else RectangleF.Intersect(stripClip,RectangleF.op_Implicit(tierBounds (index/tierColumns)))
                if tierRows>1 then g.SetClip(clip)
                if int x+radiusX<=left || int x-radiusX>=right then ()
                elif isNull raster then
                    let saved = g.Save()
                    use matrix = transform index
                    g.Transform <- matrix
                    g.FillPath(paper,back)
                    g.DrawPath(rim,back)
                    g.Restore(saved)
                else
                    if index<>selected && lift=0.0f then
                        g.DrawImageUnscaled(raster,int(round x)-raster.Width/2,int(round y)-raster.Height/2)
                        if hints.Length>0 then
                            let saved = g.Save()
                            use matrix = transform index
                            g.Transform <- matrix
                            drawHint g index
                            g.Restore(saved)
                    else
                        let saved = g.Save()
                        use matrix = transform index
                        g.Transform <- matrix
                        let raised = lift
                        let glow = MagicCardLayout.selectionGlow (index=selected) raised
                        MagicRim.depth g back raised
                        MagicRim.halo g back MagicRim.cyan glow
                        // Focus can change before the next motion tick. Keep the same sampling
                        // until the previous face actually starts to descend.
                        if raised=1.0f then
                            let _,_,angle,_ = pose index
                            if angle=0.0f && tilt.IsEmpty then
                                // Even a fractional translation softens one-pixel strokes.
                                g.ResetTransform()
                                g.DrawImageUnscaled(raster,int(round(x-float32 raster.Width/2.0f)),int(round(y-float32 raster.Height/2.0f)))
                                g.Transform <- matrix
                            else
                                g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                                g.DrawImage(raster,Rectangle(0,0,cell,cardHeight))
                        else CardRaster.Draw(bitmap,g,raster,Size(cell,cardHeight),Rectangle.Round clip)
                        drawHint g index
                        if index<>selected then
                            use dim = new SolidBrush(Color.FromArgb(int(32.0f*(1.0f-raised)),6,11,21))
                            g.FillPath(dim,back)
                        g.Restore(saved)
                        if glow>0.001f then
                            let state = g.Save()
                            g.Transform <- matrix
                            MagicRim.edge g (float32 cell) (float32 cardHeight) MagicRim.cyan glow
                            g.Restore(state)
            g.ResetClip()
            if not(isNull searchPrevious) then
                use outgoing = new Imaging.ImageAttributes()
                let matrix = new Imaging.ColorMatrix()
                matrix.Matrix33 <- 1.0f-searchReveal
                outgoing.SetColorMatrix(matrix)
                g.DrawImage(searchPrevious,Rectangle((width-searchPrevious.Width)/2+(if groupSlide then -int(float32(groupOffset())*searchReveal) else 0),(height-searchPrevious.Height)/2,searchPrevious.Width,searchPrevious.Height),0,0,searchPrevious.Width,searchPrevious.Height,GraphicsUnit.Pixel,outgoing)
            if searchFieldHeight>0 then LayeredSwitchSearch.draw form g caretVisible
        else
            let glass = defaultArg frosted false && not highContrast
            for index in 0..items.Length-1 do
                let _,_,icon = items.[index]
                let bounds = cellBounds index
                if index=selected then
                    use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (float32(Dpi.scale 10))
                    let fill = if highContrast then SystemColors.Highlight elif glass then p.accent else p.selection
                    use highlight = new SolidBrush(fill)
                    g.FillPath(highlight,shape)
                let iconBounds = Rectangle(bounds.X+(cell-iconSize)/2,bounds.Y+(bounds.Height-iconSize)/2,iconSize,iconSize)
                drawDots g iconBounds index
                match icon with
                | Some image -> g.DrawImage(image,iconBounds)
                | None ->
                    use pen = new Pen((if glass && index=selected then p.onAccent else p.text),float32(Dpi.scale 2))
                    g.DrawRectangle(pen,Rectangle.Inflate(iconBounds,-Dpi.scale 8,-Dpi.scale 12))
                if index<hints.Length && hints.[index]<>"" then
                    NumberBadgeSprite.drawHint g iconBounds hints.[index] p.surface
        if not magic && (items.Length>0 || search.IsSome) then
            let title,highlights =
                if items.Length=0 then tr Strings.TabSearch.noMatches,[]
                else
                    let text,runs,_ = items.[max 0 (min (items.Length-1) selected)]
                    text,runs
            let bottom = gridTop+rows*cardHeight+(rows-1)*gap
            let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.HorizontalCenter
                        ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.PreserveGraphicsClipping
            SettingsTreeList.drawMarked(g,title,highlights,Rectangle(padding,bottom,width-padding*2-(if groupScope then SwitchGroupIndicator.size()+gap else 0),titleHeight),flags,titleFont,
                                        (if highContrast then SystemColors.WindowText else p.text),p)
        if groupScope && not magic then
            SwitchGroupIndicator.draw g (width-padding) (height-padding/2-titleHeight) titleHeight
        // Leave the raised card's glow clear when the opening animation finishes.
        tagBar |> Option.iter(fun bar ->
            if not bar.HasScope || (magic && searchFieldHeight>0) then bar.ClearBounds()
            else bar.Draw(g,Rectangle(padding,Dpi.scale 10,width-2*padding,Dpi.scale 22)))
        bitmap
    member private this.wirePointer() =
        tagBar |> Option.iter(fun bar ->
            bar.DotsChanged.Add(fun () ->
                clearSprites()
                if not closed then this.present())
            form.MouseMove.Add(fun e -> form.Cursor <- if bar.Hit e.Location then Cursors.Hand else Cursors.Default)
            form.MouseDown.Add(fun e ->
                if bar.Hit e.Location || (e.Button=MouseButtons.Right && this.IndexAt(e.Location).IsSome) then bar.Hold())
            form.MouseClick.Add(fun e ->
                if e.Button=MouseButtons.Left && bar.Hit e.Location then bar.Open form
                elif e.Button=MouseButtons.Right && not this.PointerHeld then
                    this.FlushSearch()
                    this.IndexAt(e.Location) |> Option.iter(fun index ->
                        let (TaskWindowItem(hwnd,_)) = sourceWindows.[index]
                        bar.Context(form,form.PointToScreen e.Location,hwnd,None))))
        // The pointer may already rest over an icon when Alt+Tab opens; only moving it chooses.
        let mutable start = Cursor.Position
        form.Shown.Add(fun _ -> start <- Cursor.Position)
        let offset press (point:Point) = Point(point.X-press.start.X,point.Y-press.start.Y)
        let restore() =
            resetPointer()
            this.present()
        let cancel() =
            match pointer with
            | Dragging(_,card) when SystemInformation.IsMenuAnimationEnabled && not card.Offset.IsEmpty ->
                pointer <- Returning(card,card.Offset,motionClock.Elapsed.TotalMilliseconds)
                form.Capture <- false
            | _ -> restore()
            dragCancelled.Trigger()
        let move point =
            start <- Cursor.Position
            match pointer with
            | Pressed press when MagicCardLayout.isDrag (offset press point) ->
                // Keep the point grabbed on the card under the cursor, even
                // if the press caught the card part way through a lift.
                let x,y,angle,scale = pose press.index
                let anchor p center = p+int(round((center-float32 p)*MagicCardLayout.focusScale/scale))
                let origin = form.PointToScreen(Point(anchor press.start.X x,anchor press.start.Y y))
                let card = new MagicCardPlay.Drag(cardSprite press.index true,origin,angle)
                pointer <- Dragging(press,card)
                tilt <- PointF.Empty
                targetTilt <- PointF.Empty
                card.Move(offset press point)
                this.present()
            | Dragging(press,card) -> card.Move(offset press point)
            | _ -> ()
        let release point =
            move point
            match pointer with
            | Pressed press when this.IndexAt(point)=Some press.index ->
                resetPointer()
                clicked.Trigger press.index
            | Dragging(press,card) when card.Armed ->
                // PlayCard takes the same gold card from its last screen position.
                clicked.Trigger press.index
                if not closed then restore()
            | Pressed _ | Dragging _ -> cancel()
            | _ -> ()
        if magic then
            form.MouseDown.Add(fun e ->
                if e.Button=MouseButtons.Left && not closed && not (tagBar |> Option.exists(fun bar -> bar.Hit e.Location)) then
                    if pointer<>Idle then restore()
                    this.FlushSearch()
                    this.IndexAt(e.Location) |> Option.iter(fun index ->
                        if index<>selected then hovered.Trigger index
                        pointer <- Pressed { index=index; start=e.Location; physical=Win32Helper.IsKeyPressed VirtualKeyCodes.VK_LBUTTON }
                        form.Capture <- true))
            form.MouseUp.Add(fun e -> if not closed && e.Button=MouseButtons.Left && this.PointerHeld then release e.Location)
            form.MouseCaptureChanged.Add(fun _ ->
                if not closed && not form.Capture && this.PointerHeld then cancel())
            pointerTick <- fun () ->
                match pointer with
                | Idle -> false
                | Returning(card,delta,started) ->
                    let t = float32((motionClock.Elapsed.TotalMilliseconds-started)/140.0)
                    if t>=1.0f then restore()
                    else
                        let x,y,_,_ = pose selected
                        let target = form.PointToScreen(Point.Round(PointF(x,y)))
                        let ease a b = a+int(round(float32(b-a)*MagicCardLayout.extraction t))
                        card.Move(Point(ease delta.X (target.X-card.Origin.X),ease delta.Y (target.Y-card.Origin.Y)),returning=true)
                    false
                | Pressed press | Dragging(press,_) ->
                    // A non-activating popup can miss moves and button-up
                    // outside its bounds. Poll only during a physical press.
                    if press.physical then
                        let point = form.PointToClient(Cursor.Position)
                        if Win32Helper.IsKeyPressed VirtualKeyCodes.VK_LBUTTON then move point
                        else release point
                    closed
        else
            form.MouseClick.Add(fun e ->
                if e.Button=MouseButtons.Left && not closed && not (tagBar |> Option.exists(fun bar -> bar.Hit e.Location)) then
                    this.IndexAt(e.Location) |> Option.iter clicked.Trigger)
        form.MouseMove.Add(fun e ->
            if this.PointerHeld then move e.Location
            elif pointer=Idle && Cursor.Position<>start && not (tagBar |> Option.exists(fun bar -> bar.Busy)) then
                if magic then start <- Cursor.Position
                let hit = this.IndexAt(e.Location)
                hit |> Option.iter(fun index -> if index<>selected then hovered.Trigger(index))
                if magic && tierRows=1 && SystemInformation.IsMenuAnimationEnabled then
                    targetTilt <-
                        if hit<>Some selected then PointF.Empty else
                        let x,y,_,scale = pose selected
                        let relative v center extent = max -1.0f (min 1.0f ((float32 v-center)*2.0f/(float32 extent*scale)))
                        PointF(relative e.X x cell,relative e.Y y cardHeight))
        form.MouseLeave.Add(fun _ -> targetTilt <- PointF.Empty)
    member private this.renderFrame() =
        let previous = frame
        frame <- this.Render(?target=(if isNull previous then None else Some previous),omitSelection=cardDetached())
        if not (isNull previous) && not(Object.ReferenceEquals(previous,frame)) then previous.Dispose()
    member private this.present() =
        let start = motionClock.Elapsed.TotalMilliseconds
        this.renderFrame()
        if magic && form.IsHandleCreated then
            Win32Helper.UpdateLayeredWindow(form.Handle,form.Location,frame,255uy)
            paintLead <- MagicCardLayout.presentationLead (motionClock.Elapsed.TotalMilliseconds-start)
        else form.Invalidate()
    member _.FoldHand() =
        if magic && form.Visible && not(isNull frame) && shownClock.ElapsedMilliseconds>=250L &&
           SystemInformation.IsMenuAnimationEnabled && items.Length>0 then
            animation.Stop()
            MagicCardPlay.fold frame form.Location
            frame <- null
    member this.PlayCard() =
        if magic && form.Visible && not(isNull frame) && selected>=0 && selected<items.Length && SystemInformation.IsMenuAnimationEnabled then
            animation.Stop()
            let picture = (cardSprite selected true).Clone() :?> Bitmap
            match pointer with
            | Dragging(_,card) when card.Armed ->
                MagicCardPlay.release card picture form.Location frame
            | _ ->
                let x,y,angle,scale = pose selected
                let first = frame.Clone() :?> Bitmap
                let rest = this.Render(target=frame,omitSelection=true)
                let center = PointF(float32 form.Left+x,float32 form.Top+y)
                MagicCardPlay.show picture center (scale*float32 cell/float32 picture.Width) angle form.Location first rest
            frame <- null
    member this.FadeOut(completed:unit -> unit) =
        if magic && form.Visible && shownClock.ElapsedMilliseconds>=250L && SystemInformation.IsMenuAnimationEnabled then
            animation.Stop()
            let timer = new Timer(Interval=16)
            let clock = Diagnostics.Stopwatch.StartNew()
            exitTimer <- Some timer
            timer.Tick.Add(fun _ ->
                let progress = min 1.0 (clock.Elapsed.TotalMilliseconds/140.0)
                let alpha = byte(int(255.0*(1.0-progress*progress*(3.0-2.0*progress))))
                if not closed && not(isNull frame) then Win32Helper.UpdateLayeredWindow(form.Handle,form.Location,frame,alpha)
                if progress>=1.0 || closed then
                    timer.Stop()
                    timer.Dispose()
                    exitTimer <- None
                    if not closed then completed())
            timer.Start()
        else completed()
    member this.ReplaceSelected(results,index) =
        replacementSelection <- Some index
        try (this :> ITaskSwitchView).replaceRows results
        finally replacementSelection <- None
    interface ITaskSwitchView with
        member this.showGroupScope enabled =
            if groupScope<>enabled then
                if not magic then transition.Start(form,enabled)
                groupScope <- enabled
                form.AccessibleDescription <- if enabled then tr Strings.SwitchScope.group else null
                if form.Visible then this.present()
        member this.beginSearch(changed,keys) =
            resetPointer()
            transition.Stop()
            let onChanged value =
                if magic then
                    searchDelay.Stop()
                    applySearch <- fun () -> query <- value; changed value
                    searchDelay.Start()
                else query <- value; clearSprites(); changed value; this.present()
            let onKeyDown (e:KeyEventArgs) =
                if magic && searchDelay.Enabled && (e.KeyCode=Keys.Enter || e.KeyCode=Keys.Up || e.KeyCode=Keys.Down || e.KeyCode=Keys.Left || e.KeyCode=Keys.Right) then
                    searchDelay.Stop()
                    applySearch()
                keys e
            if magic then
                searchFieldHeight <- SwitchSearchField.height()
                let prepare,stop = startLayeredInput onChanged onKeyDown
                stopInput <- stop
                LayeredSwitchSearch.prepare form width padding (fun () -> caretClock.Restart(); caretVisible <- true; this.present())
                prepare()
                caretClock.Restart()
                caretVisible <- true
                this.present()
            else
                searchFieldHeight <- SwitchSearchField.height()
                stopInput <- startFloatingInput onChanged onKeyDown
        member this.endSearch() =
            resetPointer()
            searchDelay.Stop()
            applySearch <- ignore
            query <- ""
            lastCanvas <- null
            searchFieldHeight <- 0
            stopInput()
            stopInput <- ignore
            form.Focus() |> ignore
        member this.showHints labels = resetPointer(); transition.Stop(); hints <- labels; lastCanvas <- null; this.present()
        member _.navigationSteps =
            if magic then 1,(if tierRows>1 then tierColumns else 1)
            else 1,(if items.Length>columns then columns else 1)
        member this.replaceRows results =
            resetPointer()
            let nextWindows = results |> List.map(fun result -> result.window) |> Array.ofList
            let layoutChanged = nextWindows<>sourceWindows
            if layoutChanged && magic && form.Visible && not(isNull frame) && SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
                if not(isNull searchPrevious) then searchPrevious.Dispose()
                searchPrevious <- frame.Clone() :?> Bitmap
                use snapshot = Graphics.FromImage(searchPrevious)
                snapshot.CompositingMode <- Drawing2D.CompositingMode.SourceCopy
                use clear = new SolidBrush(Color.Transparent)
                snapshot.FillRectangle(clear,0,0,width,gridTop)
                groupSlide <- searchFieldHeight=0
                searchMotion.Restart()
            clearSprites()
            hints <- [||]
            let previous = if selected>=0 && selected<sourceWindows.Length then Some sourceWindows.[selected] else None
            let oldLifts = Array.zip sourceWindows (Array.init sourceWindows.Length (fun i -> if i<lifts.Length then lifts.[i] else 0.0f))
            opening <- 0.0f
            tilt <- PointF.Empty
            targetTilt <- PointF.Empty
            sourceWindows <- nextWindows
            selected <- replacementSelection |> Option.defaultWith(fun () -> sourceWindows |> Array.tryFindIndex(fun item -> Some item=previous) |> Option.defaultValue 0)
            lifts <- sourceWindows |> Array.mapi(fun index item ->
                if replacementSelection.IsSome then (if index=selected then 1.0f else 0.0f)
                else oldLifts |> Array.tryFind(fun (old,_) -> old=item) |> Option.map snd |> Option.defaultValue (if index=selected then 1.0f else 0.0f))
            items <- results |> List.map(fun result -> result.title,result.highlights,(if magic then None else iconFor result.window)) |> Array.ofList
            if magic then
                beginMotion -1 selected
                width <- max width (magicWidth items.Length)
                let cols,rows,pitch = tierLayout items.Length
                tierColumns <- cols
                tierRows <- rows
                tierPitch <- pitch
                snapTierLayout()
                let nextHeight = tierHeight()
                if height<>nextHeight || form.Width<>width then
                    height <- nextHeight
                    form.Bounds <- Rectangle(area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2,width,height)
                    if searchFieldHeight>0 then
                        for header in form.Controls do header.Left <- (width-header.Width)/2
            if searchFieldHeight=0 && not magic then
                gridTop <- topInset()
                let maxColumns = max 1 ((area.Width*9/10-padding*2+gap)/(cell+gap))
                columns <- max 1 (min items.Length maxColumns)
                width <- max (Dpi.scale 360) (columns*cell+(columns-1)*gap+padding*2)
                rows <- max 1 ((items.Length+columns-1)/columns)
                let nextHeight = min (area.Height*85/100) (gridTop+rows*cardHeight+(rows-1)*gap+titleHeight+padding/2)
                if height<>nextHeight || form.Width<>width || form.Height<>nextHeight then
                    shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
                    shadow <- None
                    height <- nextHeight
                    let start = form.Size
                    transition.OnFrame(fun progress ->
                        let blend a b = a+int(round(float32(b-a)*progress))
                        let w,h = blend start.Width width,blend start.Height height
                        setPanelBounds (Rectangle(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h)) (progress=1.f))
            this.present()
        member this.show() =
            this.wirePointer()
            // Upload the first layered frame before Show, even on a cold start.
            if magic then form.Handle |> ignore
            background.Capture(form)
            let drawFirst = magic && SystemInformation.IsMenuAnimationEnabled && selected>=0 && selected<items.Length
            if magic then
                lifts <- Array.init items.Length (fun i -> if i=selected && not drawFirst then 1.0f else 0.0f)
                snapTierLayout()
                if tierRows=1 && drawFirst then opening <- 1.0f
                repaint <- this.present
            this.present()
            // Built while hidden, like the list's, so it cannot delay the first paint.
            if not magic && not SystemInformation.HighContrast then shadow <- Some(new TaskSwitchShadow(form))
            form.ShowPopup()
            shownClock.Restart()
            if magic && not closed then
                // The cold paint can take most of the lift. Start from the first visible frame.
                if drawFirst then
                    beginMotion -1 selected
                    transitionEnds.[selected] <- motionStart+MagicCardLayout.openingMs
                    paintLead <- 0.0
                animation.Start()

            form.Update()
            shadow |> Option.iter(fun item -> item.Show())
        member this.hide() =
          // Ending a switch can hide twice: once for the choice, again as the panel loses focus.
          if not closed then
            closed <- true
            resetPointer()
            stopInput()
            stopInput <- ignore
            background.Clear()
            transition.Stop(false)
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            exitTimer |> Option.iter(fun timer -> timer.Stop(); timer.Dispose())
            exitTimer <- None
            animation.Stop()
            animation.Dispose()
            searchDelay.Stop()
            searchDelay.Dispose()
            if not(isNull searchPrevious) then searchPrevious.Dispose(); searchPrevious <- null
            lock captureGate (fun () ->
                captureClosed <- true
                let mutable result = Unchecked.defaultof<IntPtr * Bitmap>
                while completed.TryDequeue(&result) do (snd result).Dispose())
            clearSprites()
            if cardPaper.IsValueCreated then cardPaper.Value.Dispose()
            for image in captures.Values do image.Dispose()
            form.Hide()
            form.Dispose()
            if not (isNull frame) then frame.Dispose()
            for icon in cache.Values do icon |> Option.iter(fun image -> image.Dispose())
        member this.select index =
            if magic && index<>selected then
                tagBar |> Option.iter(fun bar ->
                    for i in [selected;index] do
                        if i>=0 && i<sourceWindows.Length then
                            let (TaskWindowItem(hwnd,_)) = sourceWindows.[i]
                            if not (bar.Dots hwnd).IsEmpty then discardSprite i)
                resetPointer()
                targetTilt <- PointF.Empty
                tilt <- PointF.Empty
                if form.Visible && SystemInformation.IsMenuAnimationEnabled then
                    if tierCurrentX.Length<>items.Length || tierCurrentExpand.Length<>tierRows then
                        snapTierLayout()
                    beginMotion selected index
                    tierStartX <- Array.copy tierCurrentX
                    tierTargetX <- targetPositions index
                    for i in 0..tierStartX.Length-1 do
                        let delta = abs(tierTargetX.[i]-tierStartX.[i])
                        if delta>0.0f then
                            let distance = max 1.0f (rowFan (i/tierColumns)).room
                            tierTravelMs.[i] <- liftMs*0.80*max 0.6 (min 1.0 (float(delta/distance)))
                    tierStartExpand <- Array.copy tierCurrentExpand
                    tierTargetExpand <- Array.init tierRows (fun r -> if r=index/tierColumns then 1.0f else 0.0f)
                    tierAnimating <- true
                    requestSelectionFrame()
            selected <- index
            if magic && (not form.Visible || not SystemInformation.IsMenuAnimationEnabled) then
                lifts <- Array.init items.Length (fun i -> if i=selected then 1.0f else 0.0f)
                snapTierLayout()
            if form.Visible && (not magic || not SystemInformation.IsMenuAnimationEnabled) then this.present()
        member this.inputControl = form :> Control
        member this.deactivated = form.PopupDeactivated
        member this.hovered = hovered.Publish
        member this.clicked = clicked.Publish

/// Keep the application ring in place when the keyboard starts cycling its tabs.
type TaskSwitchWheelView(windows:List2<TaskWindowItem>, ?workArea:Rectangle, ?groupWindows:IntPtr -> TaskWindowItem list,
                         ?translucent:bool, ?cards:bool, ?mouseAnchor:Point, ?pointerPosition:unit -> Point, ?highlight:string -> string -> (int*int) list, ?tagBar:SwitchTagBar) as this =
    let highlightName = defaultArg highlight (fun _ _ -> [])
    let mutable queryText = ""
    let pointerPosition = defaultArg pointerPosition (fun () -> Cursor.Position)
    let mutable lastPointer = pointerPosition()
    let translucent = defaultArg translucent (SettingsCatalog.toggleDefault "translucentWheel" false)
    let area = SwitcherArea.resolve workArea
    let dpi = Dpi.forPoint (area.Left+area.Width/2) (area.Top+area.Height/2)
    let mutable searching = false
    let form =
        let f =
            { new TaskSwitchPopup(WindowsExtendedStyles.WS_EX_LAYERED) with
                override _.OnPaintBackground _ = ()
                override _.OnPaint _ = () }
        f.AutoScaleMode <- AutoScaleMode.None
        f.FormBorderStyle <- FormBorderStyle.None
        f.StartPosition <- FormStartPosition.Manual
        f.ShowInTaskbar <- false
        f.BackColor <- (SettingsColors.current()).surface
        f.AccessibleName <- tr Strings.Appearance.switcherWheel
        f
    let hovered,clicked = Event<int>(),Event<int>()
    let memberClicked = Event<unit>()
    let menuOpening = Event<unit>()
    let mutable closeMenu : ThemedContextMenu option = None
    // ThemedContextMenu closes before its timer runs the selected command.
    let mutable closeQueued = false
    let menuBusy() = closeMenu.IsSome || closeQueued || (tagBar |> Option.exists(fun bar -> bar.Busy))
    let appHovered = Event<int>()
    let holdRequested = Event<unit>()
    let mutable observePointer = ignore<Point>
    let outsidePressed = Event<unit>()
    let mutable shortcutsEnabled = true
    let mutable pointerSelection = false
    let selectFromPointer (notify:int -> unit) index =
        pointerSelection <- true
        try notify index
        finally pointerSelection <- false
    let icons = Collections.Generic.Dictionary<TaskWindowItem,Bitmap option>()
    let names = Collections.Generic.Dictionary<IntPtr,string>()
    let titles = Collections.Generic.Dictionary<IntPtr,string>()
    let groups = Collections.Generic.Dictionary<IntPtr,(IntPtr*(int*int))[]>()
    let title hwnd =
        match titles.TryGetValue hwnd with
        | true,value -> value
        | _ ->
            let renamed = try Services.program.getWindowNameOverride hwnd with _ -> None
            let value = renamed |> Option.defaultWith(fun () -> WindowTitle.tabName (OS().windowFromHwnd(hwnd).text))
            titles.[hwnd] <- value
            value
    let icon item =
        match icons.TryGetValue item with
        | true,image -> image
        | _ ->
            let image = TaskWindowIcons.item item (Dpi.scaleAt dpi 64)
            icons.[item] <- image
            image
    let name hwnd =
        match names.TryGetValue hwnd with
        | true,value -> value
        | _ ->
            let value = TaskWindowDisplay.name hwnd
            names.[hwnd] <- value
            value
    let group = function
        | TaskWindowItem(hwnd,Some _) when groupWindows.IsSome ->
            match groups.TryGetValue hwnd with
            | true,items -> items
            | _ ->
                let items =
                    groupWindows.Value hwnd
                    |> List.choose(fun (TaskWindowItem(tab,_)) ->
                        if WindowCloaking.IsCloaked tab || WindowCloaking.IsEmptyAppFrame tab then None
                        else Some(tab,MagicPreviewCache.identity tab))
                    |> Array.ofList
                groups.[hwnd] <- items
                items
        | _ -> [||]
    let rowsOf (items:List2<TaskWindowItem>) =
        items.list |> List.map(fun (TaskWindowItem(hwnd,_) as item) ->
            { window=item; title=title hwnd; highlights=[] }) |> Array.ofList
    let mutable apps = rowsOf windows
    let retired = Collections.Generic.HashSet<IntPtr>()
    let mutable closing = Map.empty<IntPtr,(int*int)*bool*int>
    let tabsClosed = Event<Set<IntPtr>>()
    let mutable closingForeground = None
    let mutable rows = apps
    let mutable selected = 0
    let mutable anchor : int option = None
    let mutable filtering = false
    let matchingTabs = Collections.Generic.Dictionary<IntPtr,SwitchSearchResult>()
    let indexGroups() = lazy (
        let lookup = Collections.Generic.Dictionary<_,_>()
        for index,app in Array.indexed apps do
            let (TaskWindowItem(hwnd,_)) = app.window
            let tabs = group app.window
            lookup.[hwnd] <- index,tabs
            for tab,_ in tabs do lookup.[tab] <- index,tabs
        lookup)
    let mutable searchGroups = indexGroups()
    let mutable searchAnchor = None
    let mutable searchParent : (SwitchSearchResult[] * int) option = None
    let inFan() = searchParent.IsSome || (anchor.IsSome && not filtering)
    let circle() =
        match searchParent,anchor with
        | Some selection,_ -> selection
        | None,Some index when not filtering -> apps,index
        | _ -> rows,selected
    let mutable hints:string[] = [||]
    let mutable inGroup = false
    let mutable stopInput = ignore
    let mutable hot = None
    let mutable front = -1
    let mutable fanPage = -1
    let mutable fanPages = 1
    let mutable fan = [||]
    let mutable members = [||]
    let mutable layout = SwitchWheel.layout dpi area.Size 0 0 0
    let mutable searchLayout = layout
    let mutable frame:Bitmap = null
    let background = new SwitchWheel.GlassCache()
    let mutable glass : TextureBrush option = None
    let mutable closed = false
    let motion = Diagnostics.Stopwatch()
    let layerMotion = Diagnostics.Stopwatch()
    let fanMotion = Diagnostics.Stopwatch()
    // Pointer lift is independent of keyboard layer focus. Retarget each
    // moving card from its last painted position on a fast sweep.
    let cardMotion = Diagnostics.Stopwatch()
    let mutable cardFrom : Map<int,float32> = Map.empty
    let mutable cardLifts : Map<int,float32> = Map.empty
    let mutable cardTarget = -1
    let moveCards settled (tiles:SwitchWheel.Sector[]) =
        if cardLifts.IsEmpty && cardTarget<0 then tiles else
        tiles |> Array.map(fun tile ->
            let amount =
                if settled then (if tile.memberIndex=cardTarget then 1.f else 0.f)
                else Map.tryFind tile.memberIndex cardLifts |> Option.defaultValue 0.f
            match tile.card with
            | Some box when amount>0.f ->
                let dx = (if box.X<0.f then -1.f else 1.f)*5.4f*amount
                { tile with card=Some(RectangleF(box.X+dx,box.Y,box.Width,box.Height)) }
            | _ -> tile)
    let mutable outgoing : (SwitchWheel.Sector[] * (IntPtr*(int*int))[] * int) option = None
    let mutable fanAmount = 1.0
    let mutable closingFrom = 1.0
    let finishFan() =
        fanMotion.Reset()
        outgoing <- None
        fanAmount <- 1.0
    let mutable layerFrom = 0.f
    let mutable tabFocus = 0.f
    let mutable memberProgress = 1.f
    let mutable previousMember = -1
    let animate = new Timer(Interval=15)
    let caret = new Timer()
    let mutable caretVisible = true
    let crossing = new Timer(Interval=60)
    let pointer = new Timer(Interval=32)
    let mutable pointerMoved = false
    let slop = Dpi.scaleAt dpi 5
    let mutable scrollTarget : SwitchWheel.Hit option = None
    let mutable pending = None
    let showingFan() = not (inGroup || hints |> Array.exists ((<>) ""))
    let current() = if selected<rows.Length then Some rows.[selected] else None
    let tabsFor (TaskWindowItem(hwnd,_) as item) =
        let tabs =
            if not filtering then group item else
            match searchGroups.Value.TryGetValue hwnd with
            | true,(_,tabs) -> tabs |> Array.filter(fun (tab,_) -> matchingTabs.ContainsKey tab)
            | _ -> [||]
        // Anchor the current tab at the app without changing the group's stored order.
        if not (defaultArg cards false) then tabs else
        match Array.tryFindIndex (fst >> (=) hwnd) tabs with
        | Some i when i>0 -> Array.init tabs.Length (fun j -> tabs.[(i+j)%tabs.Length])
        | _ -> tabs
    let updateFan() =
        let _,icon = circle()
        if not (inFan()) then
            members <-
                if showingFan() then current() |> Option.map(fun row -> tabsFor row.window) |> Option.defaultValue [||]
                else [||]
            front <-
                match current() with
                | Some { window=TaskWindowItem(hwnd,_) } ->
                    members |> Array.tryFindIndex(fun (tab,_) -> tab=hwnd) |> Option.defaultValue -1
                | _ -> -1
        let index = if inFan() then selected else front
        if fanPage<0 then fanPage <- SwitchWheel.memberPage layout members.Length index
        let tiles,pages =
            if filtering then SwitchWheel.filteredFan layout icon members.Length fanPage
            else SwitchWheel.fan layout icon members.Length fanPage
        fan <- tiles
        fanPages <- pages
    let resize() =
        let icons,icon = circle()
        if searching then
            layout <- SwitchWheel.filtered searchLayout icons.Length icon
        elif retired.Count>0 then
            // Preserve the original backdrop and pointer alignment as tabs disappear.
            layout <- SwitchWheel.filtered layout icons.Length icon
        else
            let largest =
                icons |> Array.fold(fun count row -> max count (group row.window).Length) (if inFan() then members.Length else 0)
            layout <- SwitchWheel.layout dpi area.Size icons.Length icon largest
            if defaultArg cards false then layout <- SwitchWheel.withCards area.Size largest layout
            let side = layout.size
            // Reserve the entire fan on both sides, even while it is collapsed.
            let origin start span extent coordinate =
                max start (min (start+span-extent) (coordinate-extent/2))
            form.Bounds <-
                match mouseAnchor with
                | Some point ->
                    Rectangle(origin area.Left area.Width layout.width point.X,
                              origin area.Top area.Height side point.Y,layout.width,side)
                | None -> Rectangle(area.Left+(area.Width-layout.width)/2,area.Top+(area.Height-side)/2,layout.width,side)
        updateFan()
    let memberIndex() =
        match hot with
        | _ when inFan() -> Some selected
        | Some(SwitchWheel.Member i) when i<members.Length -> Some i
        | _ -> None
    let validMember i =
        let hwnd,identity = members.[i]
        WinUserApi.IsWindow hwnd && identity=MagicPreviewCache.identity hwnd
    let hit point =
        let active = defaultArg (memberIndex()) front
        let visible =
            if outgoing.IsSome then [||]
            else SwitchWheel.revealTabs layout.rim fanAmount fan
                 |> moveCards false
                 |> fun tiles -> SwitchWheel.liftTabs tiles active previousMember memberProgress tabFocus
        match SwitchWheel.hit layout visible point with
        | Some(SwitchWheel.Icon i) ->
            let _,index = circle()
            let progress = if previousMember>=0 then 1.f else memberProgress
            if not (SystemInformation.HighContrast && inFan()) && SwitchWheel.overSelection layout index progress tabFocus point then
                Some(SwitchWheel.Icon index)
            // Use the fully expanded highlight even before the hover animation starts.
            elif SwitchWheel.overSelection layout i 1.f 0.f point then Some(SwitchWheel.Icon i)
            else None
        | Some(SwitchWheel.Page _) when inFan() -> None
        | picked -> picked
    let paint (bitmap:Bitmap) progress focus settled =
        use g = Graphics.FromImage(bitmap)
        g.Clear(Color.Transparent)
        let active = memberIndex()
        let icons,iconIndex = circle()
        let app,caption,marks =
            match current() with
            | None -> tr Strings.TabSearch.noMatches,"",[]
            | Some row ->
                match active with
                | Some i ->
                    let tab = fst members.[i]
                    match matchingTabs.TryGetValue tab with
                    | true,hit when filtering -> name tab,hit.title,hit.highlights
                    | _ -> name tab,title tab,[]
                | None ->
                    let (TaskWindowItem(hwnd,_)) = row.window
                    name hwnd,row.title,row.highlights
        let state = g.Save()
        let tiles,tabs,highlight =
            match outgoing with
            | Some previous when not settled -> previous
            | _ -> fan,members,defaultArg active front
        let shown = if settled then tiles else SwitchWheel.revealTabs layout.rim fanAmount tiles
        SwitchWheel.drawCached (Some background) g layout (moveCards settled shown)
            { selected=iconIndex; hovered=hot; activeMember=highlight; progress=progress; glass=glass
              inFan=inFan(); tabFocus=focus; previousMember=previousMember
              icon=(fun i -> icon icons.[i].window); hints=hints; memberTitle=(fun i -> title (fst tabs.[i]))
              memberIcon=(fun i -> icon (TaskWindowItem(fst tabs.[i],None)))
              dots=(fun memberRow i ->
                  match tagBar with
                  | None -> []
                  | Some bar ->
                      if memberRow then bar.Dots(fst tabs.[i])
                      else
                          let (TaskWindowItem(app,_)) = icons.[i].window
                          bar.Dots app)
              layerShortcut=shortcutsEnabled && (inGroup || fan.Length>0) && not (Array.exists ((<>) "") hints)
              name=app; title=caption; highlights=marks
              nameHighlights=(if filtering then highlightName queryText app else []) }
        if inGroup && not searching && not (inFan()) then
            let side = SwitchGroupIndicator.size()
            SwitchGroupIndicator.draw g ((layout.width+side)/2) (layout.size/2-int(layout.hub*layout.scale*0.9)) side
        tagBar |> Option.iter(fun bar ->
            if not bar.HasScope || searching || inGroup then bar.ClearBounds()
            else
                let radius = int(layout.hub*layout.scale)
                let width = radius*3/2
                let bounds = Rectangle((layout.width-width)/2,layout.size/2-radius*3/4,width,min (Dpi.scale 22) (radius/3))
                bar.Draw(g,bounds))
        g.Restore(state)
        if searching then
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            LayeredSwitchSearch.draw form g caretVisible
    let newFrame() = new Bitmap(form.Width,form.Height,Imaging.PixelFormat.Format32bppPArgb)
    let focusTarget() = if inFan() then 1.f else 0.f
    // Typing replaces rows immediately. A pointer selection still unfolds the
    // fan while the editor keeps the popup open.
    let canAnimate() = form.Visible && (not searching || pointerSelection) && not SystemInformation.HighContrast && SystemInformation.IsMenuAnimationEnabled
    let progress (clock:Diagnostics.Stopwatch) duration =
        if not clock.IsRunning then 1.f else
        let t = min 1.f (float32 clock.Elapsed.TotalMilliseconds/duration)
        if t>=1.f then clock.Stop()
        1.f-(1.f-t)**3.f
    let present() =
        if not closed && form.IsHandleCreated then
            if isNull frame || frame.Size<>form.Size then
                if not(isNull frame) then frame.Dispose()
                frame <- newFrame()
            if cardMotion.IsRunning then
                let amount = progress cardMotion 135.f
                cardLifts <- cardFrom |> Map.map(fun index start ->
                    let target = if index=cardTarget then 1.f else 0.f
                    start+(target-start)*amount)
                if not cardMotion.IsRunning then cardLifts <- cardLifts |> Map.filter(fun _ lift -> lift>0.f)
            let t = progress motion 135.f
            memberProgress <- t
            let layer = progress layerMotion 165.f
            tabFocus <- layerFrom+(focusTarget()-layerFrom)*layer
            if fanMotion.IsRunning then
                let elapsed = fanMotion.Elapsed.TotalMilliseconds
                if outgoing.IsSome then
                    let t = min 1.0 (elapsed/90.0)
                    fanAmount <- closingFrom*(1.0-t*t*(3.0-2.0*t))
                    if t>=1.0 then
                        outgoing <- None
                        if fan.Length=0 then finishFan() else fanMotion.Restart()
                else
                    let t = min 1.0 (elapsed/150.0)
                    fanAmount <- 1.0-(1.0-t)**3.0
                    if t>=1.0 then finishFan()
            if not motion.IsRunning && not layerMotion.IsRunning && not fanMotion.IsRunning && not cardMotion.IsRunning then animate.Stop()
            paint frame t tabFocus false
            Win32Helper.UpdateLayeredWindow(form.Handle,form.Location,frame,255uy)
    let transition() =
        if canAnimate() then
            motion.Restart()
            animate.Start()
        else motion.Reset()
        present()
    let resetCards() =
        cardMotion.Reset()
        cardTarget <- -1
        cardLifts <- Map.empty
        cardFrom <- Map.empty
    let hoverCard next =
        let target = match next with Some(SwitchWheel.Member i) -> i | _ -> -1
        if layout.cardWidth>0.0 && target<>cardTarget then
            cardTarget <- target
            if form.Visible && SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
                cardFrom <- cardLifts
                if target>=0 && not (cardFrom.ContainsKey target) then cardFrom <- cardFrom.Add(target,0.f)
                cardMotion.Restart()
                animate.Start()
            else
                cardMotion.Reset()
                cardLifts <- if target<0 then Map.empty else Map.ofList [target,1.f]
    let clearPointer() =
        resetCards()
        hot <- None
        scrollTarget <- None
        pending <- None
        crossing.Stop()
        fanPage <- -1
    let select index =
        let changed = selected<>index
        let unfold = changed && showingFan() && canAnimate()
        let beginMotion = unfold && outgoing.IsNone
        if unfold && outgoing.IsNone && fan.Length>0 && fanAmount>0.0 then
            outgoing <- Some(fan,members,defaultArg (memberIndex()) front)
            closingFrom <- fanAmount
        previousMember <- if changed && inFan() then selected else -1
        clearPointer()
        selected <- index
        if inFan() || layout.slots |> Array.exists(fun item -> item.index=index) then updateFan() else resize()
        // Resolving a newly hovered group can take time. Start at the first frame.
        if beginMotion && (outgoing.IsSome || fan.Length>0) then
            if outgoing.IsNone then fanAmount <- 0.0
            fanMotion.Restart()
        if changed then transition() else present()
    let restore (items:List2<TaskWindowItem>) index (parentIndex:int option) =
        finishFan()
        let leaving = if parentIndex.IsNone && anchor=Some index then current() else None
        clearPointer()
        previousMember <- -1
        motion.Reset()
        rows <- if parentIndex.IsSome then rowsOf items else apps
        selected <- index
        anchor <-
            parentIndex |> Option.bind(fun preferred ->
                let tabs = items.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd) |> Set.ofList
                let belongs row = let (TaskWindowItem(hwnd,_)) = row.window in tabs.Contains hwnd
                if preferred<apps.Length && belongs apps.[preferred] then Some preferred
                else Array.tryFindIndex belongs apps)
        if inFan() then
            members <- rows |> Array.map(fun row ->
                let (TaskWindowItem(hwnd,_)) = row.window
                hwnd,MagicPreviewCache.identity hwnd)
        resize()
        match leaving with
        | Some {window=TaskWindowItem(tab,_)} when canAnimate() ->
            match members |> Array.tryFindIndex(fun (hwnd,_) -> tab=hwnd) with
            | Some i when i<>front ->
                previousMember <- i
                motion.Restart()
                animate.Start()
            | _ -> ()
        | _ -> ()
        // Retarget from the last painted frame, even when A is pressed twice quickly.
        layerFrom <- tabFocus
        if layerFrom<>focusTarget() && canAnimate() then
            layerMotion.Restart()
            animate.Start()
        else layerMotion.Reset()
        present()
    let stepPage delta =
        if fanPages>1 then
            hot <- None
            resetCards()
            fanPage <- (fanPage+delta+fanPages)%fanPages
            updateFan()
            if inFan() then hovered.Trigger fan.[0].memberIndex else transition()
    let moveMember step =
        if fan.Length=0 then false
        else
            let current = defaultArg (memberIndex()) (max 0 front)
            let count = members.Length
            let next =
                seq { 1..count }
                |> Seq.map(fun n -> (current+n*step+count)%count)
                |> Seq.tryFind validMember
            next |> Option.iter(fun i ->
                if inFan() then hovered.Trigger i else
                previousMember <- current
                clearPointer()
                fanPage <- SwitchWheel.memberPage layout count i
                updateFan()
                hot <- Some(SwitchWheel.Member i)
                hoverCard hot
                transition())
            true
    let insideHub (point:Point) =
        let x,y = float (point.X-layout.width/2),float (point.Y-layout.size/2)
        let radius = layout.hub*layout.scale
        x*x+y*y<radius*radius
    let over point =
        let next = hit point
        if not searching && (next.IsSome || insideHub point) then holdRequested.Trigger()
        let waitFor index =
            if pending<>Some index then
                crossing.Stop()
                pending <- Some index
                crossing.Start()
        if next<>Option.map SwitchWheel.Icon pending then
            crossing.Stop()
            pending <- None
        let inGap = next.IsNone && outgoing.IsNone && SwitchWheel.betweenTabs layout fan point
        let stillScrolling = scrollTarget.IsSome && next=scrollTarget
        if not (inGap || stillScrolling) then scrollTarget <- None
        match next with
        | _ when inGap || stillScrolling -> ()
        | Some(SwitchWheel.Icon i) when inFan() ->
            if snd(circle())<>i && not (hints |> Array.exists ((<>) "")) then waitFor i
        | Some(SwitchWheel.Member i) when inFan() ->
            if i<>selected && validMember i then hovered.Trigger i
        | Some(SwitchWheel.Icon index) when index<>selected ->
            if fan.Length>0 && SwitchWheel.towardFan layout selected fan point then
                waitFor index
            else selectFromPointer hovered.Trigger index
        | _ when next<>hot ->
            if not (inFan()) then hoverCard next
            hot <- next
            present()
        | _ -> ()
    // Search rows may represent a matching tab rather than the group's front window.
    let closeTarget point =
        match hit point with
        | Some(SwitchWheel.Member i) when validMember i ->
            Some(fst members.[i],tr Strings.Settings.closeTab.caption,[])
        | Some(SwitchWheel.Icon i) ->
            let item = (fst (circle())).[i].window
            let (TaskWindowItem(hwnd,_)) = item
            let original =
                if filtering then
                    match searchGroups.Value.TryGetValue hwnd with
                    | true,(index,_) -> apps.[index].window
                    | _ -> item
                else item
            match original with
            | TaskWindowItem(front,Some _) ->
                let tabs = group original |> Array.toList
                if tabs.Length<2 then None else
                let text = sprintf "%s · %s (%d)" (tr Strings.Workspaces.group) (tr Strings.TabMenu.closeAll) tabs.Length
                Some(front,text,tabs)
            | _ -> Some(hwnd,tr Strings.Commands.closeWindow.caption,[])
        | _ -> None
    let showCloseMenu point =
        match closeTarget point with
        | Some(hwnd,label,tabs) when WinUserApi.IsWindow hwnd && not (menuBusy()) ->
            let identity = MagicPreviewCache.identity hwnd
            let unchanged() =
                if tabs.IsEmpty then true else
                let live = groupWindows.Value hwnd |> List.map(fun (TaskWindowItem(h,_)) -> h,MagicPreviewCache.identity h)
                Set.ofList live = Set.ofList tabs
            let close() =
                if not closed && WinUserApi.IsWindow hwnd && MagicPreviewCache.identity hwnd=identity && unchanged() then
                    // Only target the verified snapshot. Each window can veto its own close.
                    let targets =
                        if tabs.IsEmpty then [hwnd,identity]
                        else tabs |> List.filter(fun (h,_) -> not (PinnedTabs.contains h))
                    Commands.find "close-window" |> Option.iter(fun cmd ->
                        let now = Environment.TickCount
                        let foreground = WinUserApi.GetForegroundWindow()
                        for target,key in targets do
                            if cmd.enabled target && MagicPreviewCache.identity target=key then
                                if target=foreground then closingForeground <- Some now
                                closing <- closing.Add(target,(key,WinUserApi.IsWindowVisible target,now))
                                cmd.run target |> ignore)
            crossing.Stop()
            pending <- None
            menuOpening.Trigger()
            let execute() =
                try close()
                finally closeQueued <- false
            let at = form.PointToScreen point
            match tagBar with
            | Some bar -> bar.Context(form,at,hwnd,Some(label,close))
            | None ->
                let item = CmiRegular({text=label; image=None; flags=List2(); click=execute})
                let menu = new ThemedContextMenu(List2([item]),fun () -> closeMenu <- None)
                menu.ItemClicked.Add(fun _ -> closeQueued <- true)
                closeMenu <- Some menu
                menu.Show(form.Handle,at.X,at.Y)
        | _ -> ()
    // SC_CLOSE is asynchronous and the application can refuse it.
    let checkClosed() =
        if not closing.IsEmpty then
            let mutable gone = Set.empty
            closing <- closing |> Map.filter(fun hwnd (identity,visible,start) ->
                if not (WinUserApi.IsWindow hwnd) || MagicPreviewCache.identity hwnd<>identity ||
                   (visible && not (WinUserApi.IsWindowVisible hwnd)) then
                    gone <- Set.add hwnd gone
                    false
                else Environment.TickCount-start<5000)
            if not gone.IsEmpty then tabsClosed.Trigger gone
    let trackPointer point =
        if not (menuBusy()) && point<>lastPointer &&
           (pointerMoved || abs(point.X-lastPointer.X)>=slop || abs(point.Y-lastPointer.Y)>=slop) then
            pointerMoved <- true
            lastPointer <- point
            over (form.PointToClient point)
    let checkPointer() =
        let point = pointerPosition()
        if point<>lastPointer && form.Bounds.Contains point then trackPointer point
    // A click in the original foreground window never deactivates this popup.
    // Pass the press through and leave hit testing and dismissal to the UI queue.
    let mutable mouseHook = IntPtr.Zero
    let mouseProc = HOOKPROC(fun code message data ->
        let handled =
            if code<0 || closed || menuBusy() then false else
            match int message with
            | WindowMessages.WM_MOUSEMOVE ->
                let pt = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data).pt
                observePointer (Point(pt.X,pt.Y))
                false
            | WindowMessages.WM_MOUSEWHEEL when rows.Length>0 ->
                // A non-activating wheel may never receive WM_MOUSEWHEEL from Windows.
                // Queue it exactly once, leaving transparent gaps and the editor alone.
                let info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data)
                let pt = info.pt
                form.Bounds.Contains(pt.X,pt.Y) && WinUserApi.WindowFromPoint(pt)=form.Handle &&
                    WinUserApi.PostMessage(form.Handle,WindowMessages.WM_MOUSEWHEEL,nativeint info.mouseData,
                                           nativeint ((pt.X &&& 0xffff) ||| (pt.Y <<< 16)))
            | WindowMessages.WM_LBUTTONDOWN | WindowMessages.WM_RBUTTONDOWN
            | WindowMessages.WM_MBUTTONDOWN | WindowMessages.WM_XBUTTONDOWN ->
                let pt = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data).pt
                this.PostPress(Point(pt.X,pt.Y))
                false
            | _ -> false
        if handled then 1 else WinUserApi.CallNextHookEx(IntPtr.Zero,code,message,data))
    do
        resize()
        tagBar |> Option.iter(fun bar ->
            bar.DotsChanged.Add present
            form.MouseMove.Add(fun e -> form.Cursor <- if bar.Hit e.Location then Cursors.Hand else Cursors.Default))
        animate.Tick.Add(fun _ -> present())
        caret.Tick.Add(fun _ -> caretVisible <- not caretVisible; present())
        crossing.Tick.Add(fun _ ->
            crossing.Stop()
            let choice = pending
            pending <- None
            choice |> Option.iter (selectFromPointer (if inFan() then appHovered.Trigger else hovered.Trigger)))
        form.MouseMove.Add(fun e -> trackPointer (form.PointToScreen e.Location))
        pointer.Tick.Add(fun _ ->
            checkClosed()
            if not closed then checkPointer())
        form.MouseLeave.Add(fun _ -> crossing.Stop(); pending <- None)
        form.MouseDown.Add(fun e ->
            if (e.Button=MouseButtons.Right && (hit e.Location).IsSome) ||
               (tagBar |> Option.exists(fun bar -> bar.Hit e.Location)) then menuOpening.Trigger())
        form.MouseClick.Add(fun e ->
            if e.Button=MouseButtons.Left && (tagBar |> Option.exists(fun bar -> bar.Hit e.Location)) then tagBar.Value.Open form
            elif e.Button=MouseButtons.Right then showCloseMenu e.Location
            elif e.Button=MouseButtons.Left && not (menuBusy()) then
                match hit e.Location with
                | Some(SwitchWheel.Icon index) when inFan() ->
                    crossing.Stop()
                    pending <- Some index
                    memberClicked.Trigger()
                | Some(SwitchWheel.Icon index) -> clicked.Trigger index
                | Some(SwitchWheel.Page step) -> selectFromPointer hovered.Trigger (SwitchWheel.pageTarget layout selected step)
                | Some(SwitchWheel.Member i) when inFan() && validMember i -> clicked.Trigger i
                | Some(SwitchWheel.Member i as choice) when validMember i ->
                    hot <- Some choice
                    memberClicked.Trigger()
                | Some SwitchWheel.More -> stepPage 1
                | None when not searching && insideHub e.Location -> holdRequested.Trigger()
                | _ -> ())
        form.MouseWheel.Add(fun e ->
            if not (menuBusy()) && rows.Length>0 && e.Delta<>0 then
                if not searching then holdRequested.Trigger()
                let step = if e.Delta>0 then -1 else 1
                match hit e.Location with
                | Some SwitchWheel.More -> stepPage step
                | Some(SwitchWheel.Member _ as target) ->
                    moveMember step |> ignore
                    // The pointer remains over the old tab after scrolling.
                    lastPointer <- form.PointToScreen e.Location
                    pointerMoved <- false
                    scrollTarget <- Some target
                | _ -> selectFromPointer hovered.Trigger ((selected+step+rows.Length)%rows.Length))

    member _.Layout = layout
    member _.Fan = fan
    member _.InFan = inFan()
    member _.HitAt point = hit point
    member _.Render() =
        let bitmap = newFrame()
        paint bitmap 1.f (focusTarget()) true
        bitmap
    member internal _.ReplaceApps items =
        groups.Clear()
        matchingTabs.Clear()
        anchor <- None
        searchAnchor <- None
        searchParent <- None
        filtering <- false
        hints <- [||]
        apps <- rowsOf items
        searchGroups <- indexGroups()
    member internal _.Restore(items,index,parentIndex) = restore items index parentIndex
    member internal _.TabsClosed = tabsClosed.Publish
    /// Closing the foreground app transfers focus even if the pointer never left the wheel.
    member internal _.TakeCloseTransfer(hwnd) =
        let expected = closingForeground
        // Windows can briefly activate another member that is itself closing.
        if not (closing.ContainsKey hwnd) then closingForeground <- None
        expected |> Option.exists(fun time -> Environment.TickCount-time<1000)
    member internal _.RefreshApps(gone:Set<IntPtr>) =
        finishFan()
        clearPointer()
        previousMember <- -1
        lastPointer <- pointerPosition()
        for hwnd in gone do retired.Add hwnd |> ignore
        let refresh row =
            let (TaskWindowItem(hwnd,badge)) = row.window
            let before = group row.window
            let remaining = before |> Array.filter(fun (h,_) -> not (gone.Contains h))
            if remaining.Length=before.Length then
                if gone.Contains hwnd then None else Some row.window
            elif remaining.Length=0 then None
            else
                let next = if gone.Contains hwnd then fst remaining.[0] else hwnd
                let badge =
                    if remaining.Length=1 then None else
                    match badge with
                    | Some(GroupOfApps others) -> Some(GroupOfApps(others |> List.filter(fun h -> h<>next && not (gone.Contains h))))
                    | _ -> badge
                groups.[next] <- remaining
                Some(TaskWindowItem(next,badge))
        let updated = apps |> Array.map refresh
        let items = List2(updated |> Array.choose id |> List.ofArray)
        // A new representative in the same slot is not a removed group.
        let appPosition index =
            let shift = updated |> Array.truncate index |> Array.sumBy(fun item -> if item.IsNone then 1 else 0)
            max 0 (min (items.length-1) (index-shift))
        apps <- rowsOf items
        searchGroups <- indexGroups()
        items,appPosition
    member internal _.RefreshSearch(parentIndex) =
        searchAnchor <- parentIndex
        anchor <- parentIndex
        searchParent <- None
        queryText
    /// Use the order and visibility of the tabs already drawn around the selected app.
    member internal _.FanWindows =
        if fan.Length=0 || inFan() || pending.IsSome then None
        else Some [for i in 0..members.Length-1 do if validMember i then yield TaskWindowItem(fst members.[i],None)]
    /// Keep the first hit per group in relevance order, but retain every hit for the outer ring.
    member internal _.SearchRows(results:SwitchSearchResult list) =
        let results = results |> List.filter(fun row -> let (TaskWindowItem(h,_)) = row.window in not (retired.Contains h))
        matchingTabs.Clear()
        let order row =
            let (TaskWindowItem(hwnd,_)) = row.window
            match searchGroups.Value.TryGetValue hwnd with
            | true,(index,_) -> index,IntPtr.Zero
            | _ -> apps.Length,hwnd
        for row in results do
            let (TaskWindowItem(hwnd,_)) = row.window
            matchingTabs.[hwnd] <- row
        results |> List.distinctBy order
    member internal this.ToggleSearchLayer() =
        if not searching then None else
        match searchParent,anchor with
        | Some selection,_ ->
            searchParent <- None
            Some selection
        | None,Some index when not filtering ->
            anchor <- None
            Some(apps,index)
        | _ ->
            this.FanWindows |> Option.bind(fun items ->
                if items.IsEmpty then None else
                let target = this.MemberTarget |> Option.orElseWith(fun () ->
                    current() |> Option.map(fun row -> let (TaskWindowItem(hwnd,_)) = row.window in hwnd))
                let index = items |> List.tryFindIndex(fun (TaskWindowItem(hwnd,_)) -> Some hwnd=target)
                searchParent <- Some(rows,selected)
                Some(rowsOf (List2 items),defaultArg index 0))
    member internal _.CloseMenu = closeMenu
    member internal _.MenuBusy = menuBusy()
    member internal _.MenuOpening = menuOpening.Publish
    member internal _.MemberClicked = memberClicked.Publish
    member internal _.AppHovered = appHovered.Publish
    member internal _.ObservePointer with set value = observePointer <- value
    member internal _.HoldRequested = holdRequested.Publish
    member internal _.ShortcutsEnabled with set value = shortcutsEnabled <- value
    member internal _.OutsidePressed = outsidePressed.Publish
    member internal _.PostPress(screen:Point) =
        if not closed && form.IsHandleCreated then
            form.BeginInvoke(Action(fun () ->
                if not closed && form.Visible && not (menuBusy()) then
                    let point = form.PointToClient screen
                    let dx,dy = float (point.X-layout.width/2),float (point.Y-layout.size/2)
                    let radius = layout.rim*layout.scale
                    if dx*dx+dy*dy>radius*radius && (hit point).IsNone then
                        outsidePressed.Trigger())) |> ignore
    member internal _.CheckPointer() = checkPointer()
    member internal _.MemberTarget =
        // Releasing Alt before the crossing delay expires still picks the icon under the pointer.
        match pending with
        | Some i when not(inFan()) || not crossing.Enabled ->
            let (TaskWindowItem(hwnd,_)) = (fst(circle())).[i].window in Some hwnd
        | _ -> memberIndex() |> Option.filter validMember |> Option.map(fun i -> fst members.[i])
    interface ITaskSwitchView with
        member _.showGroupScope enabled =
            inGroup <- enabled
            if tagBar.IsNone then form.AccessibleDescription <- if enabled then tr Strings.SwitchScope.group else null
        member _.show() =
            form.Handle |> ignore
            if translucent && not SystemInformation.HighContrast then
                glass <- SwitchGlass.capture form.Bounds (fun dark -> SwitchWheel.frost dark layout)
            present()
            form.ShowPopup()
            mouseHook <- WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_MOUSE_LL,mouseProc,IntPtr.Zero,0)
            pointer.Start()
        member _.hide() =
            if not closed then
                closed <- true
                closeMenu |> Option.iter(fun menu -> menu.Close())
                if mouseHook<>IntPtr.Zero then
                    WinUserApi.UnhookWindowsHookEx(mouseHook) |> ignore
                    mouseHook <- IntPtr.Zero
                    GC.KeepAlive(mouseProc)
                pointer.Dispose()
                crossing.Dispose()
                animate.Dispose()
                caret.Dispose()
                form.Hide()
                form.Dispose()
                if not(isNull frame) then frame.Dispose()
                (background :> IDisposable).Dispose()
                glass |> Option.iter(fun brush -> brush.Dispose())
                glass <- None
                for item in icons.Values do item |> Option.iter(fun image -> image.Dispose())
        member _.select index = select index
        member _.navigationSteps = 1,1
        member _.replaceRows results =
            // Retired tiles refer to the previous result set.
            finishFan()
            clearPointer()
            rows <- Array.ofList results
            if inFan() then
                members <- rows |> Array.map(fun row ->
                    let (TaskWindowItem(hwnd,_)) = row.window
                    hwnd,MagicPreviewCache.identity hwnd)
            selected <- min selected (max 0 (rows.Length-1))
            resize()
            // The controller selects the matching row next. Avoid flashing the previous index.
            if rows.Length=0 || not searching then present()
        member _.showHints labels =
            finishFan()
            clearPointer()
            hints <- labels
            updateFan()
            present()
        member _.beginSearch(changed,keys) =
            finishFan()
            clearPointer()
            searching <- true
            layerMotion.Reset()
            motion.Reset()
            previousMember <- -1
            searchLayout <- layout
            searchAnchor <- anchor
            let filter query =
                searchParent <- None
                anchor <- searchAnchor
                queryText <- query
                filtering <- not (String.IsNullOrWhiteSpace query)
                changed query
            let prepare,stop = SwitchSearchField.add form (Dpi.scale 12) (Some(Dpi.scale 360)) filter keys
            stopInput <- stop
            let interval = MagicSearchCaret.GetCaretBlinkTime()
            let refresh() =
                caretVisible <- true
                if interval>0u && interval<=uint32 Int32.MaxValue then
                    caret.Stop()
                    caret.Interval <- int interval
                    caret.Start()
                present()
            let fieldWidth = max (Dpi.scale 136) (int (1.35*layout.hub*layout.scale))
            let inset = max (Dpi.scale 12) ((form.Width-fieldWidth)/2)
            LayeredSwitchSearch.prepare form form.Width inset refresh
            for header in form.Controls do
                header.Top <- form.Height/2-header.Height-SwitchWheel.searchInset layout header.Height
            prepare()
            refresh()
        member _.endSearch() =
            searching <- false
            filtering <- false
            searchParent <- None
            caret.Stop()
            stopInput()
            stopInput <- ignore
            form.Focus() |> ignore
        member _.inputControl = form :> Control
        member _.deactivated = form.Deactivate |> Event.map ignore
        member _.hovered = hovered.Publish
        member _.clicked = clicked.Publish

[<RequireQualifiedAccess>]
type internal SwitchKeyMode = Switching | Hints | Search | Browse

/// The hook sees a complete selection and mode, never a partially updated view.
type internal SwitchKeyState = {
    mode: SwitchKeyMode
    canHint: bool
    canHoldWheel: bool
    canSearch: bool
    inGroup: bool
    originGrouped: bool
    targetGrouped: bool }

type TaskSwitchAction(windows:List2<TaskWindowItem>, style:string, ?backward:bool, ?view:ITaskSwitchView,
                      ?activate:IntPtr -> unit, ?search:unit -> (string -> SwitchSearchResult list),
                      ?groupWindows:IntPtr -> TaskWindowItem list, ?origin:IntPtr, ?workArea:Rectangle, ?startInGroup:bool,
                      ?scopeChanged:bool -> unit, ?highlight:(string -> string -> (int*int) list),
                      ?shortcutsEnabled:bool, ?groupMembers:Set<IntPtr>, ?translucentWheel:bool, ?wheelCards:bool, ?mouseAnchor:Point,
                      ?tag:WindowTag, ?tagBar:SwitchTagBar, ?pointerPosition:unit -> Point, ?browse:bool) as this =
    let origin = origin |> Option.defaultWith WinUserApi.GetForegroundWindow
    let area = workArea |> Option.defaultWith(fun () -> SwitcherArea.forWindow origin)
    let tagBar =
        match tagBar with
        | Some _ -> tagBar
        | None -> tag |> Option.map(fun t -> SwitchTagBar(None,Some t))
    let shortcutsEnabled = defaultArg shortcutsEnabled true
    // Ring focus belongs to this popup. Leave the other styles' remembered scope untouched.
    let restricted() = tagBar |> Option.exists(fun bar -> bar.HasScope)
    let rememberScope = style<>"Wheel"
    let startInGroup = rememberScope && not (restricted()) && defaultArg startInGroup false
    // Restricted rows are flat. Neither A/G nor a search for a sibling
    // should reintroduce the rest of a physical group.
    let wheelGroups = groupWindows
    let allowedGroups() = if shortcutsEnabled && not (restricted()) then wheelGroups else None
    let mutable groupWindows = allowedGroups()
    let mutable groupMembers = groupMembers
    let searchFor (items:List2<TaskWindowItem>) =
        match shortcutsEnabled,search,restricted() with
        | false,_,_ -> None
        | true,Some load,true ->
            Some(fun () ->
                let allowed = items.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd) |> Set.ofList
                let find = load()
                fun query -> find query |> List.filter(fun {window=TaskWindowItem(hwnd,_)} -> allowed.Contains hwnd))
        | _ -> search
    let mutable search = searchFor windows
    let allWindows = windows
    let initialGroup =
        if startInGroup then
            groupWindows |> Option.map(fun load -> load origin) |> Option.filter(fun items -> items.Length>1)
        else None
    let mutable parent = initialGroup |> Option.map(fun _ -> windows,0)
    let mutable windows = initialGroup |> Option.map(fun items -> List2(items)) |> Option.defaultValue windows
    let scopeChanged = if rememberScope then defaultArg scopeChanged ignore else ignore
    let os = OS()
    let activate = defaultArg activate (fun hwnd -> os.windowFromHwnd(hwnd).setForegroundOrRestore(false))
    let Cell = CellScope()
    let switchIndex = Cell.create(0)
    let requestSearch = search |> Option.map(fun _ -> fun () -> this.enterSearch())
    let form : ITaskSwitchView =
        match view with
        | Some view -> view
        | None when style="List" -> TaskSwitchForm(TaskSwitchListControl(windows,workArea=area,?tagBar=tagBar),workArea=area,?search=requestSearch,?frosted=translucentWheel,?tagBar=tagBar) :> ITaskSwitchView
        | None when style="Wheel" ->
            TaskSwitchWheelView(allWindows,workArea=area,?mouseAnchor=mouseAnchor,?groupWindows=wheelGroups,?translucent=translucentWheel,?cards=wheelCards,?highlight=highlight,?tagBar=tagBar) :> ITaskSwitchView
        | None -> TaskSwitchIconView(windows,workArea=area,?search=requestSearch,magic=(style="Magic"),?highlight=highlight,?frosted=translucentWheel,?tagBar=tagBar) :> ITaskSwitchView
    let endedEvent = Event<_>()
    let mutable finished = false

    let mutable searching = false
    let mutable labels : string array = [||]
    let mutable alphabet = ""
    let mutable prefix = ""
    let mutable stayOpen = mouseAnchor.IsSome || defaultArg browse false
    let pointer = defaultArg pointerPosition (fun () -> Cursor.Position)
    let startPoint = pointer()
    let threshold = Dpi.scaleAt (Dpi.forPoint (area.Left+area.Width/2) (area.Top+area.Height/2)) 5
    let mutable mouseMoved = false
    let mouseBrowse = Event<unit>()
    let observePointer (point:Point) =
        if not mouseMoved && not searching && labels.Length=0 &&
           (abs(point.X-startPoint.X)>=threshold || abs(point.Y-startPoint.Y)>=threshold) then
            mouseMoved <- true
    let mutable popupChord = false
    let mutable altReleasedDuringDrag = false
    let mutable cancelledDrag = false
    let mutable browseIndex = 0
    let mutable refreshSearch = ignore<string>
    let mutable searchGeneration = 0
    let readKeyState() =
        let mode =
            if labels.Length>0 then SwitchKeyMode.Hints
            elif searching then SwitchKeyMode.Search
            elif stayOpen || altReleasedDuringDrag then SwitchKeyMode.Browse
            else SwitchKeyMode.Switching
        // The previous shortcut may already have queued a return to the outer list.
        let items,index =
            match parent with
            | Some selection -> selection
            | None -> windows,(if searching then browseIndex else switchIndex.value)
        let canEnter = groupWindows.IsSome && not items.isEmpty
        { mode=mode
          canHint=shortcutsEnabled && not windows.isEmpty
          canHoldWheel=shortcutsEnabled && form :? TaskSwitchWheelView
          canSearch=search.IsSome
          inGroup=parent.IsSome
          originGrouped=canEnter && (groupMembers |> Option.forall(fun members -> members.Contains origin))
          targetGrouped=canEnter && (groupMembers |> Option.forall(fun members ->
              items.list |> List.tryItem index |> Option.exists(fun (TaskWindowItem(hwnd,_)) -> members.Contains hwnd))) }
    let mutable published = readKeyState()
    let publishKeys() = Threading.Volatile.Write(&published,readKeyState())
    let cardHeld() =
        match form with
        | :? TaskSwitchIconView as cards -> cards.PointerHeld
        | _ -> false
    let flushSearch() =
        match form with
        | :? TaskSwitchIconView as icons when searching && not finished -> icons.FlushSearch()
        | _ -> ()
    let wheelMenuBusy() =
        match form with
        | :? TaskSwitchWheelView as wheel -> wheel.MenuBusy
        | _ -> tagBar |> Option.exists(fun bar -> bar.Busy)
    let rowsOf (items:List2<TaskWindowItem>) =
        items.list |> List.map(fun (TaskWindowItem(hwnd,_) as item) ->
            {window=item; title=os.windowFromHwnd(hwnd).text; highlights=[]})
    let restoreRows items index =
        switchIndex.set index
        publishKeys()
        match form with
        | :? TaskSwitchIconView as cards -> cards.ReplaceSelected(rowsOf items,index)
        | :? TaskSwitchWheelView as wheel -> wheel.Restore(items,index,parent |> Option.map snd)
        | _ ->
            form.replaceRows (rowsOf items)
            if not items.isEmpty then form.select index
    let mutable matches : SwitchSearchResult[] = [||]
    // The wheel pages its own icons and needs all matches to filter the outer tabs.
    let pageCapacity() = if form :? TaskSwitchWheelView then Int32.MaxValue else max 1 windows.length
    let mutable pageSize = pageCapacity()
    let mutable pageStart = 0
    let count() = if searching then matches.Length else windows.length
    // Changing rows or selection releases mouse capture. Keep the grabbed
    // card until the button is released, including across an Alt-up.
    let navigationCount() =
        if cardHeld() then 0
        else
            flushSearch()
            count()
    let selectedWindow() = if searching then matches.[switchIndex.value].window else windows.at switchIndex.value
    let targetHwnd() =
        let (TaskWindowItem(hwnd,_)) = selectedWindow()
        match form with
        | :? TaskSwitchWheelView as wheel -> defaultArg wheel.MemberTarget hwnd
        | _ -> hwnd
    let showPage start =
        pageStart <- start
        form.replaceRows (matches.[start..min (matches.Length-1) (start+pageSize-1)] |> List.ofArray)
    let setIndex index =
        cancelledDrag <- false
        altReleasedDuringDrag <- false
        switchIndex.set(index)
        publishKeys()
        if searching && index/pageSize<>pageStart/pageSize then showPage (index/pageSize*pageSize)
        form.select(index-pageStart)
    let toggleSearchLayer() =
        match form with
        | :? TaskSwitchWheelView as wheel when searching && not finished && shortcutsEnabled ->
            match wheel.ToggleSearchLayer() with
            | Some(results,index) ->
                matches <- results
                showPage 0
                setIndex index
                true
            | None -> false
        | _ -> false
    let doSwitch next =
        let len = navigationCount()
        if len > 0 then
            let index = 
                let index = switchIndex.value + (if next then -1 else 1)
                if index < 0 then len - 1
                elif index > len - 1 then 0
                else index
            setIndex index

    do
        // Without switcher shortcuts there is no way back from a remembered group.
        if startInGroup && not shortcutsEnabled then scopeChanged false
        match form with
        | :? TaskSwitchWheelView as wheel -> wheel.ShortcutsEnabled <- shortcutsEnabled
        | _ -> ()
        form.showGroupScope initialGroup.IsSome
        tagBar |> Option.iter(fun bar -> form.inputControl.AccessibleDescription <- bar.Caption)
        if windows.length > 0 then
            // From outside a tag the first window is already the most recent target.
            let reverse = defaultArg backward false
            if initialGroup.IsSome || restricted() then
                match windows.list |> List.tryFindIndex(fun (TaskWindowItem(hwnd,_)) -> hwnd=origin) with
                | Some index -> switchIndex.set index; doSwitch reverse
                | None when restricted() -> setIndex (if reverse then windows.length-1 else 0)
                | None -> doSwitch reverse
            else doSwitch reverse
        form.show()
        
        // Clicking another column moves focus inside the switcher; only another window taking
        // over cancels it.
        form.deactivated.Add <| fun () ->
            if DebugLog.enabled && not finished then DebugLog.write "Switcher deactivated"
            match form.inputControl.FindForm() with
            | _ when wheelMenuBusy() -> ()
            | :? TaskSwitchPopup as host when host.Returning -> ()
            | :? TaskSwitchPopup as host when searching && not finished && form.inputControl.IsHandleCreated ->
                // A native editor can transiently lose activation during text input.
                host.BeginInvoke(Action(fun () ->
                    if not finished && not (wheelMenuBusy()) && not host.HasFocus && not (host.OwnsHandle (WinUserApi.GetForegroundWindow())) then
                        if DebugLog.enabled then DebugLog.write "Switcher search lost activation"
                        this.switchEnd(true))) |> ignore
            | _ when searching && not finished && form.inputControl.IsHandleCreated ->
                // A native editor can transiently lose activation during text input.
                let host = form.inputControl.FindForm()
                host.BeginInvoke(Action(fun () ->
                    if not finished && not (wheelMenuBusy()) && not host.ContainsFocus && WinUserApi.GetForegroundWindow()<>host.Handle then
                        if DebugLog.enabled then DebugLog.write "Switcher search lost activation"
                        this.switchEnd(true))) |> ignore
            | _ -> this.switchEnd(true)

        // Non-activating popups receive no Deactivate when the user clicks
        // their original window. The wheel already checks its transparent gaps.
        let mutable installed = false
        let watchOutside() =
            if not installed && not (form :? TaskSwitchWheelView) then
                installed <- true
                let host = form.inputControl.FindForm()
                let proc = HOOKPROC(fun code message data ->
                    if code>=0 && not finished && not (wheelMenuBusy()) then
                        match int message with
                        | WindowMessages.WM_MOUSEMOVE when not mouseMoved ->
                            let pt = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data).pt
                            observePointer (Point(pt.X,pt.Y))
                        | WindowMessages.WM_LBUTTONDOWN | WindowMessages.WM_RBUTTONDOWN
                        | WindowMessages.WM_MBUTTONDOWN | WindowMessages.WM_XBUTTONDOWN ->
                            let pt = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data).pt
                            let point = Point(pt.X,pt.Y)
                            let outside =
                                if style="Magic" then
                                    not (SwitcherArea.ownsWindow host.Handle (WinUserApi.WindowFromPoint pt))
                                else
                                    match host with
                                    | :? TaskSwitchPopup as popup -> not (popup.OwnsPoint point)
                                    | _ -> not (host.Bounds.Contains point)
                            if outside then host.BeginInvoke(Action(fun () -> this.switchEnd(true))) |> ignore
                        | _ -> ()
                    WinUserApi.CallNextHookEx(IntPtr.Zero,code,message,data))
                let handle = WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_MOUSE_LL,proc,IntPtr.Zero,0)
                endedEvent.Publish.Add(fun () ->
                    if handle<>IntPtr.Zero then WinUserApi.UnhookWindowsHookEx(handle) |> ignore
                    GC.KeepAlive(proc))
        if view.IsNone || stayOpen then watchOutside()
        tagBar |> Option.iter(fun bar ->
            bar.Opening.Add(fun () ->
                if not finished then
                    stayOpen <- true
                    popupChord <- false
                    watchOutside()
                    publishKeys()))

        form.hovered.Add(fun index -> if not finished then setIndex (pageStart+index))
        form.clicked.Add <| fun index ->
            if not finished then
                setIndex (pageStart+index)
                this.switchEnd(false)

        match form with
        | :? TaskSwitchIconView as cards when style="Magic" ->
            cards.DragCancelled.Add(fun () ->
                // A search chord may already be waiting for Alt-up when the
                // mouse takes over. Returning the card cancels that choice too.
                popupChord <- false
                if not finished && not stayOpen && not searching && labels.Length=0 then
                    if altReleasedDuringDrag then this.switchEnd(true)
                    else cancelledDrag <- true
                altReleasedDuringDrag <- false
                if not finished then publishKeys())
        | _ -> ()

        match form with
        | :? TaskSwitchWheelView as wheel ->
            wheel.MenuOpening.Add(fun () -> stayOpen <- true; popupChord <- false; publishKeys())
            wheel.TabsClosed.Add(fun gone ->
                if not finished then
                    let apps,appPosition = wheel.RefreshApps gone
                    let keep (TaskWindowItem(h,_)) = not (gone.Contains h)
                    let position (before:List2<TaskWindowItem>) index size =
                        let shift = before.list |> List.truncate index |> List.filter (keep >> not) |> List.length
                        max 0 (min (size-1) (index-shift))
                    let index = if searching then browseIndex else switchIndex.value
                    let next =
                        match parent with
                        | Some(_,i) ->
                            let outer = List2(windows.list |> List.filter keep)
                            let app = appPosition i
                            if outer.length>1 then
                                let tab = position windows index outer.length
                                windows <- outer
                                parent <- Some(apps,app)
                                tab
                            else
                                parent <- None
                                form.showGroupScope false
                                windows <- apps
                                app
                        | None ->
                            let at = appPosition index
                            windows <- apps
                            at
                    if apps.isEmpty then this.switchEnd(true)
                    elif searching then
                        browseIndex <- next
                        publishKeys()
                        refreshSearch (wheel.RefreshSearch(parent |> Option.map snd))
                    else restoreRows windows next)
            wheel.MemberClicked.Add(fun () -> this.switchEnd(false))
            wheel.ObservePointer <- observePointer
            wheel.HoldRequested.Add(fun () -> this.holdOpen())
            wheel.OutsidePressed.Add(fun () -> this.switchEnd(true))
            wheel.AppHovered.Add(fun index ->
                if searching then
                    if toggleSearchLayer() then setIndex index
                elif parent.IsSome && this.toggleGroup() then setIndex index)
        | _ -> ()

        match form.inputControl.FindForm() with
        | :? TaskSwitchPopup as host ->
            host.Navigation <- fun key ->
                if finished || labels.Length>0 then false
                elif key=Keys.Menu && popupChord then
                    this.releaseAlt()
                    true
                elif this.HandleCardKey key then true
                elif key=(Keys.Alt ||| Keys.Menu) && (searching || stayOpen) then
                    // If foreground transfer fails, the editor still handles the chord locally.
                    host.ReturnFocus origin |> ignore
                    true
                elif key=(Keys.Alt ||| Keys.A) && searching then toggleSearchLayer()
                elif key=(Keys.Alt ||| Keys.Q) && search.IsSome then
                    popupChord <- false
                    this.toggleSearch()
                    true
                elif (key &&& Keys.KeyCode)=Keys.Tab && (key &&& Keys.Control)=Keys.None then
                    let forward = key &&& Keys.Shift=Keys.None
                    if key &&& Keys.Alt<>Keys.None then
                        popupChord <- true
                        if not searching then stayOpen <- false; publishKeys()
                    doSwitch (not forward)
                    true
                elif (key &&& Keys.KeyCode)=Keys.Escape then this.escape(); true
                elif not searching then this.moveArrow (key &&& Keys.KeyCode)
                else false
        | _ -> ()
        form.inputControl.KeyDown.Add <| fun e ->
            this.processKeys(e)
            
        form.inputControl.KeyUp.Add <| fun e ->
            this.processKeys(e)


    member internal _.keyState = Threading.Volatile.Read(&published)
    member internal _.keyMode = published.mode
    member internal _.hasPopupChord = popupChord
    member internal _.waitingForEditorAlt =
        searching && (popupChord || (match form.inputControl.FindForm() with :? TaskSwitchPopup as host -> host.FocusPending | _ -> false))
    member internal _.ToggleSearchLayer() = toggleSearchLayer() |> ignore
    // A popup shown without activation cannot receive Deactivate on an outside click.
    member internal _.foregroundChanged hwnd =
        if not finished && hwnd<>IntPtr.Zero && hwnd<>origin && hwnd=WinUserApi.GetForegroundWindow() && not (wheelMenuBusy()) then
            // The list's input control is a child of the popup that owns inline search.
            let host = form.inputControl.FindForm()
            let owns =
                match host with
                | :? TaskSwitchPopup as popup -> popup.OwnsHandle hwnd
                | null -> false
                | _ -> hwnd=host.Handle
            if not owns then
                match form with
                | :? TaskSwitchWheelView as wheel when wheel.TakeCloseTransfer(hwnd) -> ()
                | _ ->
                    if DebugLog.enabled then DebugLog.write "Switcher foreground changed"
                    this.switchEnd(true)
    member private _.changeGroup(target,loadGroup) =
        if finished || searching || labels.Length>0 then false
        else
            let replace items index =
                windows <- items
                pageStart <- 0
                restoreRows items index
            match parent with
            | Some(items,index) ->
                parent <- None
                form.showGroupScope false
                scopeChanged false
                replace items index
                true
            | None when count()>0 ->
                let anchor = if target then targetHwnd() else origin
                let tabs load =
                    match form with
                    | :? TaskSwitchWheelView as wheel when target -> wheel.FanWindows |> Option.defaultWith(fun () -> load anchor)
                    | _ -> load anchor
                match loadGroup |> Option.map tabs with
                | Some items when items.Length>1 ->
                    parent <- Some(windows,switchIndex.value)
                    form.showGroupScope true
                    if shortcutsEnabled then scopeChanged true
                    let index = items |> List.tryFindIndex(fun (TaskWindowItem(other,_)) -> other=anchor) |> Option.defaultValue 0
                    replace (List2 items) index
                    true
                | _ -> false
            | _ -> false

    member _.toggleGroup(?target:bool) =
        this.changeGroup(defaultArg target false,groupWindows)

    member _.moveArrow(key:Keys) =
        let len = navigationCount()
        let horizontal,vertical = form.navigationSteps
        let step =
            match key with
            | Keys.Left -> -horizontal
            | Keys.Right -> horizontal
            | Keys.Up -> -vertical
            | Keys.Down -> vertical
            | _ -> 0
        if step<>0 && len>0 then
            match form with
            | :? TaskSwitchWheelView as wheel when key=Keys.Up || key=Keys.Down ->
                // Direction is absolute so a held arrow cannot bounce between layers.
                if searching then
                    if (key=Keys.Up) <> wheel.InFan then toggleSearchLayer() |> ignore
                elif (key=Keys.Up && parent.IsNone && wheel.FanWindows.IsSome) ||
                     (key=Keys.Down && parent.IsSome) then
                    this.changeGroup(true,wheelGroups) |> ignore
            | _ ->
                let index = switchIndex.value+step
                if index<0 then setIndex (switchIndex.value+(len-1-switchIndex.value)/abs(step)*abs(step))
                elif index>=len then setIndex (switchIndex.value%step)
                else setIndex index
        step<>0

    member this.processKeys(e:KeyEventArgs) =
        e.Handled <- true

    member this.switchNext() = if not finished then doSwitch true
    member this.switchPrev() = if not finished then doSwitch false
    /// The menu, window, keyboard hook and held keys survive a scope change.
    member internal _.RefreshScope(items:List2<TaskWindowItem>,members:Set<IntPtr>) =
        if not finished then
            let previous = if count()>0 && switchIndex.value<count() then Some(targetHwnd()) else None
            let index = items.list |> List.tryFindIndex(fun (TaskWindowItem(hwnd,_)) -> Some hwnd=previous) |> Option.defaultValue 0
            if searching then
                searching <- false
                refreshSearch <- ignore
                matches <- [||]
                form.endSearch()
            labels <- [||]
            prefix <- ""
            stayOpen <- true
            popupChord <- false
            parent <- None
            groupMembers <- Some members
            groupWindows <- allowedGroups()
            windows <- items
            search <- searchFor items
            pageStart <- 0
            pageSize <- pageCapacity()
            form.showGroupScope false
            tagBar |> Option.iter(fun bar -> form.inputControl.AccessibleDescription <- bar.Caption)
            match form with
            | :? TaskSwitchWheelView as wheel -> wheel.ReplaceApps items
            | _ -> ()
            restoreRows items index

    member internal _.TagBar = tagBar
    member internal _.TagMenuOpen = tagBar |> Option.exists(fun bar -> bar.MenuOpen)
    member internal _.EditingTag = tagBar |> Option.exists(fun bar -> bar.Editing)
    member internal _.TagMenuKey key = tagBar |> Option.iter(fun bar -> bar.MenuKey key)
    member this.switchEnd(cancel:bool) =
        // Switching away makes the panel lose focus, which asks to end again: once is enough.
        if not finished then
            if DebugLog.enabled then
                DebugLog.writef "Switcher end style=%s cancel=%b searching=%b altHeld=%b" style cancel searching (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_MENU)
            finished <- true
            tagBar |> Option.iter(fun bar -> bar.Close())
            let target =
                if cancel.not && count()>0 then Some(targetHwnd())
                else None
            let finish requireFocus =
                let activateTarget = not requireFocus || WinUserApi.GetForegroundWindow()=form.inputControl.Handle
                match view,form with
                | None,(:? TaskSwitchForm as owned) -> owned.close()
                | _ -> form.hide()
                // Close the foreground popup before another STA activates its tab.
                if activateTarget then
                    target |> Option.iter(fun hwnd ->
                        TaskbarPreviewTrace.write "switcher-target" hwnd "" (sprintf "foreground=%d" (WinUserApi.GetForegroundWindow().ToInt64()))
                        activate hwnd)
                endedEvent.Trigger()
            match view,form,target with
            | None,(:? TaskSwitchIconView as owned),Some _ when style="Magic" ->
                owned.PlayCard()
                finish false
            | _ -> finish false

    member _.enterHints(keys:string) =
        if shortcutsEnabled && not finished && not searching && labels.Length=0 && windows.length>0 then
            let keys, codes = NumberLeaderKeys.hints keys windows.length
            alphabet <- keys
            labels <- codes
            publishKeys()
            form.showHints labels
            true
        else false

    member _.hintKey(key:int) =
        if finished || labels.Length=0 then false
        // A repeated modifier may already be down in Windows. Never claim its release.
        // A tap-to-Escape remapper also needs both edges of CapsLock.
        elif SettingsShortcut.isModifier (enum<Keys> key) || key=int Keys.CapsLock then false
        elif key=int Keys.Escape then
            labels <- [||]
            publishKeys()
            prefix <- ""
            form.showHints (Array.create windows.length "")
            true
        else
            NumberLeaderKeys.index alphabet key |> Option.iter(fun index ->
                let next = prefix + string alphabet.[index]
                match labels |> Array.tryFindIndex ((=) next) with
                | Some target -> setIndex target; this.switchEnd(false)
                | None when labels |> Array.exists(fun label -> label.StartsWith(next,StringComparison.Ordinal)) ->
                    prefix <- next
                    form.showHints (labels |> Array.map(fun label -> if label.StartsWith(next,StringComparison.Ordinal) then label.Substring(next.Length) else ""))
                | _ -> ())
            true

    member _.browsingWithoutAlt = stayOpen && labels.Length=0 && not searching
    member internal _.holdOpen() =
        if shortcutsEnabled && not finished && not searching && labels.Length=0 then
            stayOpen <- true
            publishKeys()
    member internal _.MouseBrowse = mouseBrowse.Publish
    member _.releaseAlt() =
        let held = cardHeld()
        let commitSearch = searching && popupChord && navigationCount()>0
        popupChord <- false
        // A held card defers activation, but search still needs its pending
        // editor focus so a cancelled drop leaves the user able to type.
        if held && not searching then
            altReleasedDuringDrag <- true
            publishKeys()
        elif cancelledDrag && not searching && not stayOpen && labels.Length=0 then this.switchEnd(true)
        elif commitSearch then this.switchEnd(false)
        elif labels.Length>0 then stayOpen <- true; publishKeys()
        elif searching && not finished then
            match form.inputControl.FindForm() with
            | :? TaskSwitchPopup as host ->
                host.BeginInvoke(Action(fun () -> if searching && not finished then host.FocusEditor())) |> ignore
            | _ -> ()
        elif not finished && not stayOpen then
            // Alt-up may be queued ahead of both MouseMove and the next pointer tick.
            match form with
            | :? TaskSwitchWheelView as wheel when shortcutsEnabled -> wheel.CheckPointer()
            | _ -> ()
            observePointer (pointer())
            if mouseMoved then
                stayOpen <- true
                publishKeys()
                mouseBrowse.Trigger()
            elif not stayOpen then this.switchEnd(false)
    member this.RecoverSearch() =
        popupChord <- false
        if searching && not (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_MENU) then this.releaseAlt()
    member _.enterSearch() =
        if not finished && not searching && labels.Length=0 then
            search |> Option.iter(fun load ->
                popupChord <- false
                browseIndex <- switchIndex.value
                searchGeneration <- searchGeneration+1
                let generation = searchGeneration
                let mutable originalRows = lazy (rowsOf windows)
                searching <- true
                publishKeys()
                form.showGroupScope false
                let filter = lazy (load())
                let update query =
                    if searching && not finished then
                        let previous = if count()>0 then Some(selectedWindow()) else None
                        let results,fallback =
                            match form with
                            | :? TaskSwitchWheelView when String.IsNullOrWhiteSpace query -> originalRows.Value,browseIndex
                            | :? TaskSwitchWheelView as wheel -> wheel.SearchRows(filter.Value query),0
                            | _ when String.IsNullOrWhiteSpace query -> originalRows.Value,0
                            | _ -> filter.Value query,0
                        matches <- Array.ofList results
                        let next = matches |> Array.tryFindIndex(fun row -> Some row.window=previous) |> Option.defaultValue fallback
                        showPage (next/pageSize*pageSize)
                        if matches.Length>0 then setIndex next
                refreshSearch <- fun query ->
                    originalRows <- lazy (rowsOf windows)
                    update query
                let keys (e:KeyEventArgs) =
                    match e.KeyCode with
                    | key when this.HandleCardKey key -> e.SuppressKeyPress <- true
                    | key when e.Modifiers=Keys.None && this.moveArrow key -> e.SuppressKeyPress <- true
                    | Keys.Enter | Keys.Escape ->
                        e.SuppressKeyPress <- true
                        if e.KeyCode=Keys.Escape then this.escape()
                        elif matches.Length>0 then this.switchEnd(false)
                    | _ -> ()
                let beginInput() =
                    if searching && not finished && generation=searchGeneration then
                        matches <- originalRows.Value |> Array.ofList
                        // The original rows are already visible; rebuilding them flashes row zero.
                        form.beginSearch(update,keys)
                if form.inputControl.IsHandleCreated then form.inputControl.BeginInvoke(Action beginInput) |> ignore else beginInput())

    member private _.leaveSearch() =
        if searching && not finished then
            let index = browseIndex
            popupChord <- false
            stayOpen <- true
            searching <- false
            refreshSearch <- ignore
            matches <- [||]
            pageStart <- 0
            switchIndex.set index
            publishKeys()
            // Queued navigation must see browse rows as soon as it sees the browse index.
            form.endSearch()
            form.showGroupScope parent.IsSome
            restoreRows windows index

    member _.toggleSearch() =
        if searching then this.leaveSearch() else this.enterSearch()

    member internal _.escape() =
        match form with
        | _ when this.TagMenuOpen -> this.TagMenuKey Keys.Escape
        | :? TaskSwitchWheelView as wheel when wheel.CloseMenu.IsSome -> wheel.CloseMenu.Value.Close()
        | :? TaskSwitchIconView as cards when cards.PointerHeld -> this.switchEnd(true)
        | _ when searching -> this.leaveSearch()
        | :? TaskSwitchIconView as cards when style="Magic" && not finished ->
            cards.FoldHand()
            this.switchEnd(true)
        | _ -> this.switchEnd(true)

    member internal _.resumeBrowse forward =
        if not (cardHeld()) then
            if searching then popupChord <- true else stayOpen <- false
            publishKeys()
            doSwitch (not forward)

    /// Both the native editor and queued switcher shortcuts run this on the UI thread.
    member internal _.HandleCardKey(key:Keys) =
        if not (cardHeld()) then false
        else
            if key &&& Keys.KeyCode=Keys.Escape then this.escape()
            true

    member this.selectedHwnd = targetHwnd()

    member this.ended = endedEvent.Publish

module SwitchAlt =
    /// Isolation releases and the intervening chord may all arrive without LLKHF_ALTDOWN.
    let released message (data:KBDLLHOOKSTRUCT) =
        let altUp =
            (message=WindowMessages.WM_KEYUP || message=WindowMessages.WM_SYSKEYUP) &&
            (data.vkCode=VirtualKeyCodes.VK_MENU || data.vkCode=VirtualKeyCodes.VK_LMENU || data.vkCode=VirtualKeyCodes.VK_RMENU)
        if data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0 && KeyGestureRouting.isShortcutInput data then
            altUp && (data.dwExtraInfo=unativeint KeyGestureRouting.switchAltMarker || KeyGestureRouting.isRemappedKey data)
        // An unrelated event can lack LLKHF_ALTDOWN while the user still holds Alt.
        else altUp

/// Keep rendering outside the low-level hook while preserving rapid press/release order.
type SwitchInputQueue() =
    let control = new Control()
    let navigation = KeyGestureSources()
    let mutable disposed = false
    let mutable awaitingRelease = false
    let mutable generation = 0
    do control.CreateControl()
    member _.Reset() =
        Threading.Interlocked.Increment(&generation) |> ignore
        awaitingRelease <- false
        navigation.reset()
    member _.AwaitingRelease = awaitingRelease
    member _.HasTaken = navigation.hasTaken
    // This hook can be installed before or after the input manager. Its own
    // history distinguishes an initial pass from a repeat in either order.
    member _.TakeNavigation(message,data:KBDLLHOOKSTRUCT,eligible,?editorTab) =
        let down = message=WindowMessages.WM_KEYDOWN || message=WindowMessages.WM_SYSKEYDOWN
        let up = message=WindowMessages.WM_KEYUP || message=WindowMessages.WM_SYSKEYUP
        (navigation.capture data.flags).take(data.vkCode,down,up,fun () -> eligible && (defaultArg editorTab false || not (KeyGestureRouting.claims data)))
    member internal _.navigationHeld vk flags = ((navigation.capture flags).previous vk).IsSome
    member _.Post(action:unit -> unit) =
        if not (Threading.Volatile.Read(&disposed)) then
            let version = Threading.Volatile.Read(&generation)
            control.BeginInvoke(Action(fun () ->
                if not disposed && version=Threading.Volatile.Read(&generation) then action())) |> ignore
    // Alt can already be up before the first queued Tab has created the switcher.
    member this.PostSwitch action =
        awaitingRelease <- true
        this.Post action
    member this.ReleaseAlt action =
        if awaitingRelease then
            awaitingRelease <- false
            this.Post action
    interface IDisposable with
        member _.Dispose() =
            Threading.Volatile.Write(&disposed,true)
            control.Dispose()

module SwitchModifiers =
    // Windows reports AltGr as Ctrl+Right Alt. Leave text and system chords alone.
    let reserved ctrl win = ctrl || win
    let active() =
        reserved (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_CONTROL)
                 (Win32Helper.IsKeyPressed (int Keys.LWin) || Win32Helper.IsKeyPressed (int Keys.RWin))

/// Decide ownership immediately but draw, query groups and activate on the UI queue.
/// A fast hint can arrive before the queued F has drawn the labels.
type SwitchShortcutKeys(switcher:TaskSwitchAction, hintKeys:unit -> string, queue:SwitchInputQueue, ?heldKeys:KeyGestureSources) =
    let held = heldKeys |> Option.defaultWith KeyGestureSources
    let mutable ended = false
    // Only the most recent prediction can be retired by its UI completion.
    let mutable pending : (SwitchKeyMode * bool option) option = None
    do switcher.ended.Add(fun () -> Threading.Volatile.Write(&ended,true))
    let enqueue next work =
        let predicted = Some next
        Threading.Volatile.Write(&pending,predicted)
        queue.Post(fun () ->
            try if not ended then work()
            finally Threading.Interlocked.CompareExchange(&pending,None,predicted) |> ignore)
        true
    let claim prediction schedule vk alt =
        let state = switcher.keyState
        let mode,group = defaultArg prediction (state.mode,None)
        let key = enum<Keys> vk
        let schedule next work =
            schedule next (fun () -> if not (switcher.HandleCardKey key) then work())
        let enqueue mode work = schedule (mode,group) work
        let browse = mode=SwitchKeyMode.Browse
        if switcher.TagMenuOpen then
            match key with
            | _ when switcher.EditingTag && key<>Keys.Escape -> false
            | Keys.Up | Keys.Down | Keys.Left | Keys.Right | Keys.Space | Keys.Escape | Keys.Enter | Keys.Tab ->
                let menuKey = if key=Keys.Tab && Win32Helper.IsKeyPressed VirtualKeyCodes.VK_SHIFT then Keys.Up else key
                enqueue mode (fun () -> switcher.TagMenuKey menuKey)
            | _ -> false
        elif mode=SwitchKeyMode.Hints then
            let next = if key<>Keys.Escape then mode elif alt then SwitchKeyMode.Switching else SwitchKeyMode.Browse
            key<>Keys.CapsLock && enqueue next (fun () -> switcher.hintKey vk |> ignore)
        elif not (alt || browse) then false
        else
            match key with
            | Keys.Space when mode<>SwitchKeyMode.Search && state.canHoldWheel ->
                enqueue SwitchKeyMode.Browse switcher.holdOpen
            | Keys.F when mode<>SwitchKeyMode.Search && state.canHint ->
                enqueue SwitchKeyMode.Hints (fun () -> switcher.enterHints(hintKeys()) |> ignore)
            | Keys.A when mode=SwitchKeyMode.Search && alt && state.canHoldWheel ->
                enqueue mode switcher.ToggleSearchLayer
            | Keys.G | Keys.A when mode<>SwitchKeyMode.Search ->
                let target = key=Keys.A
                let inGroup = defaultArg group state.inGroup
                if inGroup || (if target then state.targetGrouped else state.originGrouped) then
                    schedule (mode,Some(not inGroup)) (fun () -> switcher.toggleGroup(target=target) |> ignore)
                else false
            | Keys.Q when state.canSearch ->
                let next = if mode=SwitchKeyMode.Search then SwitchKeyMode.Browse else SwitchKeyMode.Search
                enqueue next switcher.toggleSearch
            | Keys.Escape | Keys.Enter when browse -> enqueue mode (fun () -> switcher.switchEnd((key=Keys.Escape)))
            | Keys.Tab when browse && not alt ->
                let reverse = Win32Helper.IsKeyPressed VirtualKeyCodes.VK_SHIFT
                enqueue mode (fun () -> if reverse then switcher.switchNext() else switcher.switchPrev())
            | Keys.Left | Keys.Right | Keys.Up | Keys.Down when browse ->
                enqueue mode (fun () -> switcher.moveArrow key |> ignore)
            | _ -> false
    // A key captured during construction is already on the UI queue. Do not
    // enqueue it a second time behind Alt-up.
    member _.Replay vk =
        if not ended then
            claim None (fun _ work -> work(); true) vk true |> ignore
    member _.ResetPending() =
        Threading.Volatile.Write(&pending,None)
        held.reset()
    member internal _.HeldKeys = held
    member _.Finished = Threading.Volatile.Read(&ended) && not held.hasTaken
    member _.Handle(message,vk,flags) =
        if SettingsShortcut.isModifier (enum<Keys> vk) then None
        else
            let down = message=WindowMessages.WM_KEYDOWN || message=WindowMessages.WM_SYSKEYDOWN
            let up = message=WindowMessages.WM_KEYUP || message=WindowMessages.WM_SYSKEYUP
            let firstPress() =
                not (Threading.Volatile.Read(&ended)) && not (SwitchModifiers.active()) && not (queue.navigationHeld vk flags || KeyGestureRouting.wasDown vk flags ||
                                  ShortcutRecording.routesToRecorder vk flags) &&
                claim (Threading.Volatile.Read(&pending)) enqueue vk (flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN<>0)
            if (held.capture flags).take(vk,down,up,firstPress) then Some 1 else None

module SwitchCandidates =
    let windows() =
        OS().windowsInZorder.where(fun w ->
            // WindowTabs' own windows, such as Settings, are listed like any other, but not the
            // hidden ones that stand in for groups on the taskbar.
            // Discovery retains other desktops' windows; Alt+Tab only lists windows
            // DWM shows here. Check before the ownership bypass and without COM in the hook.
            not(WindowCloaking.IsCloaked w.hwnd)
            && not(WindowCloaking.IsEmptyAppFrame w.hwnd)
            && (w.isAltTabWindow || (TaskbarProxies.ownsWindow w.hwnd && w.isVisible))
            && not(TaskbarProxies.contains w.hwnd)
            && not(String.IsNullOrEmpty w.text)
            && w.text <> "Microsoft Text Input Application"
            && w.className <> "Windows.UI.Core.CoreWindow"
        )
    /// Automatic rules use the same eligible windows as Manage tags. A manual
    /// tag or a selected group can still admit a window on its own.
    let private matching load (state:WindowTagState) =
        let eligible = lazy (load |> Option.map(fun (read:unit -> Set<IntPtr>) -> read()))
        fun hwnd ->
            WindowTags.onWindow state hwnd
            |> List.filter(fun tag -> tag.rules.IsEmpty || (eligible.Value |> Option.forall(Set.contains hwnd)))

    let includes load (scope:SwitchSelection) =
        let matches = matching load scope.tagged
        fun hwnd ->
            WinUserApi.IsWindowEnabled hwnd &&
            (scope.grouped.Contains hwnd || not (matches hwnd).IsEmpty)

    /// Count switchable members before collapsing physical groups.
    let counts load state groups =
        let windows = windows()
        let matches = matching (Some load) state
        let enabled = windows.list |> List.choose(fun w -> if WinUserApi.IsWindowEnabled w.hwnd then Some w.hwnd else None) |> Set.ofList
        let counts =
            enabled |> Set.toList |> List.collect matches |> List.countBy(fun tag -> tag.tagId) |> Map.ofList
        let groups = groups |> List.map(fun group -> group,group.groupWindows |> List.filter enabled.Contains |> List.length)
        state,windows.length,counts,groups

type TaskSwitcher(settings:Settings, desktop:ITaskSwitchDesktop, ?popupOrigin:PopupOrigin, ?search:IntPtr * List2<TaskWindowItem> -> (string -> SwitchSearchResult list), ?highlight:(string -> string -> (int*int) list),
                  ?tags:IWindowTags, ?tagCandidates:unit -> Set<IntPtr>) as this=
    let popupOrigin = popupOrigin |> Option.defaultWith PopupOrigin
    let os = OS()
    let Cell = CellScope()
    let inputQueue = new SwitchInputQueue()
    let mutable retiring = false
    let mutable disposed = false
    let switcherCell = Cell.create(None:TaskSwitchAction option)
    let mutable active : TaskSwitchAction option = None
    let dismissed = Event<unit>()
    let mutable replaceAltTab = settings.settings.replaceAltTab
    let replacement = (settings :> ISettings).notifyValue "replaceAltTab" (fun value ->
        Threading.Volatile.Write(&replaceAltTab,unbox value))
    // The hook reads only the published selection. Resolve membership on the UI queue.
    let mutable refreshing = false
    let tagScope() = tags |> Option.bind WindowTags.resolveScope
    let activateInScope scope hwnd =
        match scope with
        | None -> desktop.activate hwnd
        | Some selected ->
            // Rules, group membership and even window identities may have changed since drawing.
            match tagScope() with
            | Some current when current.sources=selected.sources && not (WindowCloaking.IsCloaked hwnd) &&
                                SwitchCandidates.includes tagCandidates current hwnd -> desktop.activate hwnd
            | _ -> ()
    let mutable groupScope = false
    let mutable popupKeys : SwitchShortcutKeys option = None
    let mutable searchHook : IDisposable option = None
    let removeSearchHook() =
        searchHook |> Option.iter(fun hook -> hook.Dispose())
        searchHook <- None
        Threading.Volatile.Write(&popupKeys,None)

    let finishRetirement() =
        if retiring && not disposed && popupKeys.IsNone then
            if not (KeyboardHooks.synchronize(fun () -> inputQueue.HasTaken)) then inputQueue.Post(fun () -> (this :> IDisposable).Dispose())

    let reset altHeld =
        // Keep the queued first Tab, held keys and any in-flight popup commands together.
        if not altHeld && inputQueue.AwaitingRelease then
            inputQueue.Reset()
            Threading.Volatile.Read(&popupKeys) |> Option.iter(fun keys -> keys.ResetPending())
            // Clear a stale search chord before the next queued Alt-up can commit it.
            inputQueue.Post(fun () ->
                match switcherCell.value with
                | Some switcher when switcher.hasPopupChord || switcher.keyMode=SwitchKeyMode.Search || switcher.browsingWithoutAlt ->
                    switcher.RecoverSearch()
                | current ->
                    removeSearchHook()
                    current.iter(fun switcher -> switcher.switchEnd(true))
                    finishRetirement())

    let releaseHook() =
        let finished() = Threading.Volatile.Read(&popupKeys) |> Option.exists(fun keys -> keys.Finished)
        if KeyboardHooks.synchronize finished then
            removeSearchHook()
            finishRetirement()
    // Install when the switcher opens, ahead of shortcut hooks already running.
    let watchSearchChord (switcher:TaskSwitchAction) =
        // A held Enter that chose a menu item belongs to that press until key-up.
        let held = popupKeys |> Option.map(fun keys -> keys.HeldKeys)
        let keys = SwitchShortcutKeys(switcher,(fun () -> settings.settings.numberLeaderKeys),inputQueue,?heldKeys=held)
        Threading.Volatile.Write(&popupKeys,Some keys)
        if searchHook.IsNone then
            searchHook <- Some(os.registerKeyboardLLHook(fun (message,key) -> this.HandlePopup(int message,key)))
        switcher.ended.Add releaseHook

    let showPopup (switcher:TaskSwitchAction) watch =
        switcher.ended.Add(fun () ->
            if switcherCell.value=Some switcher then
                Threading.Volatile.Write(&active,None)
                switcherCell.set None
                dismissed.Trigger())
        switcherCell.set(Some switcher)
        if watch then watchSearchChord switcher
        else
            let mutable watching = false
            let watchOnce() =
                if not watching && switcherCell.value=Some switcher then
                    watching <- true
                    watchSearchChord switcher
            switcher.MouseBrowse.Add watchOnce
            switcher.TagBar |> Option.iter(fun bar -> bar.Opening.Add watchOnce)
        // Until the popup hook is installed, the first hook must keep replaying fast chords.
        Threading.Volatile.Write(&active,Some switcher)

    let doTaskSwitch forward mouseMode =
        match switcherCell.value with
        | None when retiring -> ()
        | None ->
            let original,screen = popupOrigin.Current()
            let mouseAnchor = if mouseMode then Some Cursor.Position else None
            let screen = mouseAnchor |> Option.map Screen.FromPoint |> Option.defaultValue screen
            let area = SwitcherArea.choose screen.Bounds screen.WorkingArea
            let mutable scope = if mouseMode then None else tagScope()
            let mutable windows = this.windowsFor scope
            if windows.isEmpty && scope.IsSome then
                let reset = tr Strings.Tags.altTab.caption+" → "+tr Strings.AppRules.allWindows
                Notice.remind scope.Value.title (tr Strings.Tags.noWindows+Environment.NewLine+reset)
            else
                let shortcuts = settings.settings.switcherShortcuts
                let groupMembers() =
                    if not shortcuts || scope.IsSome then Set.empty
                    else
                        desktop.groups.list
                        |> List.collect(fun group ->
                            match group.orderedWindows.list with
                            | _::_::_ as members -> members
                            | _ -> [])
                        |> Set.ofList
                let openSearch = search |> Option.map(fun load -> fun () -> load(original,windows))
                let bar = tags |> Option.map(fun _ -> SwitchTagBar(tags,None))
                bar |> Option.iter(fun control -> control.SetScope scope)
                let switcher = TaskSwitchAction(windows,settings.settings.switcherStyle,backward=not forward,?mouseAnchor=mouseAnchor,
                    activate=(fun hwnd -> activateInScope scope hwnd),?tagBar=bar,
                    ?search=openSearch,?highlight=highlight,origin=original,workArea=area,shortcutsEnabled=shortcuts,translucentWheel=settings.settings.translucentWheel,wheelCards=(settings.settings.wheelTabLayout="Cards"),
                    startInGroup=groupScope,scopeChanged=(fun value -> groupScope <- value),groupMembers=groupMembers(),
                    groupWindows=(fun hwnd ->
                        desktop.groups.tryFind(fun group -> group.windows.contains hwnd)
                        |> Option.map(fun group -> group.orderedWindows.list |> List.filter WinUserApi.IsWindow |> List.map(fun memberHwnd -> TaskWindowItem(memberHwnd,None)))
                        |> Option.defaultValue []))
                bar |> Option.iter(fun control ->
                    let refresh() =
                        let next = tagScope()
                        let items = this.windowsFor next
                        if next<>scope || windows.list<>items.list then
                            scope <- next
                            windows <- items
                            control.SetScope scope
                            switcher.RefreshScope(items,groupMembers())
                    control.ScopeRequested.Add(fun source ->
                        if not disposed && switcherCell.value=Some switcher then
                            refreshing <- true
                            try
                                tags.Value.Run(ToggleAltTabSource source)
                                refresh()
                            finally refreshing <- false)
                    control.DotsChanged.Add(fun () ->
                        if not disposed && switcherCell.value=Some switcher && scope.IsSome then refresh())
                    control.Requested.Add(fun run ->
                        if not disposed && switcherCell.value=Some switcher then
                            switcher.switchEnd(true)
                            run()))
                showPopup switcher (shortcuts || mouseMode)
        | Some switcher when switcher.browsingWithoutAlt || switcher.keyMode=SwitchKeyMode.Search -> switcher.resumeBrowse forward
        | Some switcher ->
            if forward then switcher.switchPrev() else switcher.switchNext()

    let releaseAlt() =
        if DebugLog.enabled then DebugLog.write "Switcher received Alt release"
        switcherCell.value.iter(fun switcher -> switcher.releaseAlt())

    let handle (message:int, data:KBDLLHOOKSTRUCT) =
        let recording = ShortcutRecording.routesToRecorder data.vkCode data.flags
        let current = Threading.Volatile.Read(&active)
        let retiring = Threading.Volatile.Read(&retiring)
        let searching = current |> Option.exists(fun s -> s.keyState.mode=SwitchKeyMode.Search)
        let editorTab = data.vkCode=VirtualKeyCodes.VK_TAB && searching
        let altDown = not recording && not retiring &&
                      (message=WindowMessages.WM_SYSKEYDOWN || message=WindowMessages.WM_KEYDOWN) &&
                      (data.flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN<>0 || (editorTab && Win32Helper.IsKeyPressed VirtualKeyCodes.VK_MENU)) &&
                      data.flags &&& LlKeyboardHookFlags.LLKHF_UP=0 && not (SwitchModifiers.active())
        if not recording && inputQueue.AwaitingRelease && SwitchAlt.released message data then
            if KeyboardTiming.delayed Environment.TickCount data then
                inputQueue.Reset()
                inputQueue.Post(fun () -> switcherCell.value.iter(fun switcher -> switcher.switchEnd(true)))
            else inputQueue.ReleaseAlt releaseAlt
        elif not recording && (message=WindowMessages.WM_SYSKEYUP || message=WindowMessages.WM_KEYUP) &&
             (data.vkCode=VirtualKeyCodes.VK_MENU || data.vkCode=VirtualKeyCodes.VK_LMENU || data.vkCode=VirtualKeyCodes.VK_RMENU) &&
             SwitchAlt.released message data && searching then
            inputQueue.Post(fun () ->
                if switcherCell.value=current && current.Value.waitingForEditorAlt then releaseAlt())
        let key = enum<Keys> data.vkCode
        match key with
        | Keys.Tab | Keys.Left | Keys.Right | Keys.Up | Keys.Down | Keys.Escape ->
            let eligible =
                altDown && (if key=Keys.Tab then Threading.Volatile.Read(&replaceAltTab) || (tags |> Option.exists(fun service -> not service.AltTabScope.IsEmpty))
                            else current.IsSome || inputQueue.AwaitingRelease)
            let taken = inputQueue.TakeNavigation(message,data,eligible,editorTab)
            if editorTab && DebugLog.enabled then
                inputQueue.Post(fun () -> DebugLog.write (sprintf "Switcher editor Tab msg=%d flags=%d eligible=%b taken=%b" message data.flags eligible taken))
            if taken && eligible then
                if key=Keys.Tab then
                    if data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED=0 then ShowDesktopCoordinator.interruptRestore()
                    let forward = not (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_SHIFT)
                    inputQueue.PostSwitch(fun () -> doTaskSwitch forward false)
                elif key=Keys.Escape then
                    // Passing Alt+Esc to Windows would change the foreground window on cancel.
                    inputQueue.Post(fun () -> switcherCell.value.iter(fun switcher -> switcher.escape()))
                else inputQueue.Post(fun () -> switcherCell.value.iter(fun switcher -> switcher.moveArrow key |> ignore))
            if retiring && not inputQueue.HasTaken then inputQueue.Post finishRetirement
            if taken then Some 1 else None
        | Keys.CapsLock -> None
        | _ when SettingsShortcut.isModifier key -> None
        | _ ->
            // The foreground app retains focus during Alt+Tab. Protect it from
            // unbound Alt chords, including the interval before the popup hook exists.
            let opening = inputQueue.AwaitingRelease && current.IsNone
            let eligible = altDown && (opening || current.IsSome)
            let first = not (inputQueue.navigationHeld data.vkCode data.flags)
            let taken = inputQueue.TakeNavigation(message,data,eligible)
            if first && taken && opening then
                inputQueue.Post(fun () -> popupKeys |> Option.iter(fun keys -> keys.Replay data.vkCode))
            if retiring && not inputQueue.HasTaken then inputQueue.Post finishRetirement
            if taken then Some 1 else None

    let hook = os.registerKeyboardLLHook((fun (message,data) -> handle(int message,data)),
                                         onReset=(fun () -> reset (Win32Helper.IsKeyPressed VirtualKeyCodes.VK_MENU)))

    /// A wheel notch may post several commands before the popup has painted.
    member _.OpenForMouse() =
        if switcherCell.value.IsNone then doTaskSwitch true true
        switcherCell.value

    member _.foregroundChanged hwnd =
        switcherCell.value.iter(fun switcher -> switcher.foregroundChanged hwnd)

    member _.Cancel() = switcherCell.value.iter(fun switcher -> switcher.switchEnd(true))
    member _.RefreshingScope = refreshing
    member _.Dismissed = dismissed.Publish

    /// Leaving a tag or a mouse-only popup must still capture repeats and key-up.
    member _.Retire() =
        Threading.Volatile.Write(&retiring,true)
        this.Cancel()
        finishRetirement()

    member internal _.HandlePopup(message:int, data:KBDLLHOOKSTRUCT) =
        match Threading.Volatile.Read(&popupKeys) with
        | None -> None
        | Some keys ->
            let result = keys.Handle(message,data.vkCode,data.flags)
            if keys.Finished then inputQueue.Post releaseHook
            result

    member _.Handle(message,data) = handle(message,data)

    member this.windows = this.windowsFor(tagScope())

    member private _.windowsFor (scope:SwitchSelection option) : List2<TaskWindowItem> =
        let windowsInZorder = SwitchCandidates.windows()
        match scope with
        | Some selected ->
            let matches = SwitchCandidates.includes tagCandidates selected
            windowsInZorder.where(fun w -> matches w.hwnd).map(fun w -> TaskWindowItem(w.hwnd,None))
        | None when settings.settings.groupWindowsInSwitcher ->
            let zorder =
                let zorders = Map2(windowsInZorder.enumerate.map(fun(i,w) -> w.hwnd,i))
                fun hwnd -> zorders.tryFind(hwnd).def(Int32.MaxValue)
            /// As the group's taskbar button shows it: the picture chosen for it, else the front
            /// app's icon with the other apps' lined up after it.
            let icon (windows:IntPtr list) =
                let front = List.head windows
                // Only a group with a button of its own has a picture; its windows belong to its previews.
                let picture = if TaskbarProxies.ownsWindow front then (try Services.program.groupIcon front with _ -> None) else None
                match picture with
                | Some path -> GroupPicture path
                | None ->
                    let app hwnd = try AppIdentity.key(os.windowFromHwnd(hwnd).pid.processPath) with _ -> ""
                    let frontApp = app front
                    GroupOfApps(List.tail windows |> List.filter(fun hwnd -> app hwnd<>frontApp) |> List.distinctBy app)
            let fronts,behind =
                let groups = desktop.groups.where(fun g -> g.windows.count > 1).map(fun g -> g.windows.items.sortBy(zorder).list).list
                Map.ofList(groups |> List.map(fun windows -> List.head windows,windows)),
                Set.ofList(groups |> List.collect List.tail)
            windowsInZorder.map(fun w ->
                match Map.tryFind w.hwnd fronts with
                | Some windows -> Some(TaskWindowItem(w.hwnd,Some(icon windows)))
                | None when behind.Contains w.hwnd -> None
                | None -> Some(TaskWindowItem(w.hwnd,None))
            ).choose(id)
        | None ->
            windowsInZorder.map(fun w -> TaskWindowItem(w.hwnd,None))

    interface IDisposable with
        member this.Dispose() =
            if not disposed then
                disposed <- true
                replacement.Dispose()
                removeSearchHook()
                hook.Dispose()
                (inputQueue :> IDisposable).Dispose()
                switcherCell.value.iter(fun switcher -> switcher.switchEnd(true))
