namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// How long a notice stays. Work in progress stays until what follows replaces it; an error stays
/// for a minute unless closed sooner, as it may need doing something about.
type NoticeKind =
    | Progress
    | Info
    /// Done, but not all of it: some windows were not found.
    | Reminder
    /// Done, but with what was left out listed to be read: a restore that missed windows.
    | Warning
    | Error

/// What a notice lists under its message. An entry is one thing left out, as a window a restore
/// did not find: its title in the text colour, and under it, muted, its app and why. A note is
/// a paragraph of its own in the text colour, as the apps a restore brought back, said before
/// what it left out as the message says them.
type NoticeDetail =
    | Entry of title:string * detail:string
    | AppEntry of title:string * detail:string * target:string * appId:string
    | Note of string
    /// As one line of text, for the log and a host checking the notices.
    member this.text =
        match this with
        | Entry(title,"") | AppEntry(title,"",_,_) -> title
        | Entry(title,detail) | AppEntry(title,detail,_,_) -> title+" — "+detail
        | Note text -> text

/// A listed line as it is laid out: muted or in the text colour, with a bullet before an entry's
/// title, at its place in the notice.
type NoticeRow = { text:string; muted:bool; bullet:bool; image:Bitmap option; bounds:Rectangle }

/// Space reserved by floating controls on the main UI thread.
type internal INoticeObstacle =
    abstract NoticeBounds:Rectangle

/// A card at the bottom right of the main monitor, where Windows shows its own notifications, in
/// the theme's colours, over everything and taking no focus: what WindowTabs is doing to the
/// windows just now, so a user does not pull at them meanwhile. One at a time; it slides in, and
/// out again on its own after a while. A later notice takes its place, except over a warning or an
/// error, which it waits behind. Its size is fixed, as an IDE's notifications are, so one
/// replacing another does not jump: the app's icon, a bold title, and the message below it in up
/// to two lines. What is listed under them makes it taller, up to a limit, past which the rest
/// is counted. Under the pointer it shows a close button and does not go.
type NoticeWindow() =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual)
    let mutable title = ""
    let mutable text = ""
    let mutable kind = Info
    /// What is listed under the message, as the windows a restore left out.
    let mutable details : NoticeDetail list = []
    /// The listed lines as laid out for the notice's height: those that fit, then a count of the rest.
    let mutable rows : NoticeRow list = []
    let clearRows() =
        for row in rows do row.image |> Option.iter(fun image -> image.Dispose())
        rows <- []
    let mutable listHeight = 0
    let mutable font : Font option = None
    let mutable titleFont : Font option = None
    let mutable icon : Icon option = None
    let hide = new Timer(Interval=3000)
    let animation = new Timer(Interval=15)
    /// Runs only while notices wait for a full-screen window on the main monitor, which no event
    /// of its own tells the end of when it is not in front.
    let uncovered = new Timer(Interval=2000)
    let clock = Diagnostics.Stopwatch()
    let mutable leaving = false
    /// Windows 10's stand-in for the shadow Windows 11 gives it, following its slide and fade.
    let mutable halo : SettingsPopupShadow option = None
    /// The notice to come in once the one on screen has slid out for it.
    let mutable replacement : (string * string * NoticeKind * NoticeDetail list) option = None
    let mutable hovered = false
    let mutable closeHot = false
    /// Where the notice rests once in.
    let mutable target = Rectangle.Empty
    let mutable wired = false
    /// Notices waiting their turn: those asked for while the session is locked, a full-screen app
    /// is in front or on the main monitor, or a warning or error is on screen. Warnings and errors wait in order; of the others only the
    /// latest waits, after them, as anything newer makes it out of date.
    let mutable waiting : (string * string * NoticeKind * NoticeDetail list) list = []
    let mutable switches : Microsoft.Win32.SessionSwitchEventHandler = null
    let mutable pauses : IDisposable option = None
    /// Whether the session is locked; a host checking the notices puts its own.
    static member val isLocked : unit -> bool = SessionLock.IsLocked with get,set
    /// Whether a full-screen window covers the main monitor; a host checking the notices puts its own.
    static member val monitorCovered : unit -> bool = FullScreenPause.coversNotices with get,set
    override _.ShowWithoutActivation = true
    /// Over everything by its style rather than TopMost, which WinForms applies by bringing the
    /// window forward and so takes the foreground, closing a palette the notice is about.
    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW ||| WindowsExtendedStyles.WS_EX_TOPMOST
        cp.ClassStyle <- cp.ClassStyle ||| SystemCorners.shadowClassStyle()
        cp
    override this.OnHandleCreated(e) =
        this.SetStyle(ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.UserPaint,true)
        // Wired here rather than in the constructor: a self reference there put an initialization
        // check on every member, which the finalizer's Dispose failed and took the process with it.
        if not wired then
            wired <- true
            hide.Tick.Add(fun _ ->
                if DebugLog.enabled then DebugLog.writef "Notice time up: %s" title
                hide.Stop()
                this.leave())
            animation.Tick.Add(fun _ -> this.step())
            uncovered.Tick.Add(fun _ ->
                if not (NoticeWindow.monitorCovered()) then
                    uncovered.Stop()
                    if DebugLog.enabled then DebugLog.writef "Main monitor clear of full screen; waiting %A" this.waitingTitles
                    if not (FullScreenPause.isPaused()) && not (NoticeWindow.isLocked()) then this.quietEnded())
        base.OnHandleCreated(e)
    /// How long a kind of notice stays on its own, in milliseconds; None until replaced or closed.
    static member duration = function
        | Info -> Some 3000
        | Reminder -> Some 8000
        | Warning -> Some 30000
        | Error -> Some 60000
        | Progress -> None
    /// How long this notice stays on its own.
    member _.staysFor = NoticeWindow.duration kind
    /// A warning or an error is not put away by a later notice, which waits for it instead.
    static member important = function
        | Warning | Error -> true
        | Progress | Info | Reminder -> false
    /// What is waiting to be shown, by title, oldest first.
    member _.waitingTitles = waiting |> List.map(fun (heading,_,_,_) -> heading)
    /// Whether a warning or an error is on screen or about to come in.
    member private this.importantShown =
        (this.Visible && not leaving && NoticeWindow.important kind) ||
        (replacement |> Option.exists(fun (_,_,noticeKind,_) -> NoticeWindow.important noticeKind))
    member private this.enqueue((_,_,noticeKind,_) as notice) =
        waiting <- (waiting |> List.filter(fun (_,_,each,_) -> NoticeWindow.important each)) @ [notice]
        if DebugLog.enabled then DebugLog.writef "Notice waits: %A" this.waitingTitles
    /// The next waiting notice, once the one on screen has gone.
    member private this.next() =
        match waiting with
        | _ :: _ when this.waitsForMonitor() -> ()
        | (heading,message,noticeKind,lines) :: rest ->
            waiting <- rest
            this.display(heading,message,noticeKind,lines)
        | [] -> ()
    /// A full-screen window on the main monitor, as a video left there while another monitor is
    /// used, is not covered either: looked at again until it is gone.
    member private this.waitsForMonitor() =
        let covered = NoticeWindow.monitorCovered()
        if covered && not uncovered.Enabled then
            if DebugLog.enabled then DebugLog.writef "Notices wait for a full-screen window on the main monitor"
            uncovered.Start()
        covered
    /// Whether it is counting down to going; not while under the pointer.
    member _.isCountingDown = hide.Enabled
    /// Without the system's animations it comes and goes at once.
    member private _.animates = SystemInformation.UIEffectsEnabled
    /// How far it slides, from the right.
    member private _.slide = Dpi.scale 24
    member private this.step() =
        let duration = if leaving then 150.0 else 200.0
        let t = min 1.0 (float clock.ElapsedMilliseconds/duration)
        let eased = 1.0-(1.0-t)**3.0
        let shown = if leaving then 1.0-eased else eased
        this.Opacity <- shown
        this.Location <- Point(target.Left+int(float this.slide*(1.0-shown)),target.Top)
        if t>=1.0 then
            animation.Stop()
            if DebugLog.enabled then DebugLog.writef "Notice %s: %s, at %A, visible %b, opacity %.2f, covered by %A" (if leaving then "slid out" else "slid in") title this.Bounds this.Visible this.Opacity (this.coveredBy())
            if leaving then
                leaving <- false
                this.Hide()
                match replacement with
                | Some(heading,message,noticeKind,lines) ->
                    replacement <- None
                    this.present(heading,message,noticeKind,lines)
                | None -> this.next()
    member private this.leave() =
        if DebugLog.enabled then DebugLog.writef "Notice leaves: %s, visible %b" title this.Visible
        replacement <- None
        hide.Stop()
        if not this.Visible then ()
        elif this.animates then
            leaving <- true
            clock.Restart()
            animation.Start()
        else
            this.Hide()
            this.next()
    /// Starts the count to going again, from the whole time, for a notice that goes on its own.
    member private this.countDown() =
        hide.Stop()
        match this.staysFor with
        | Some milliseconds when not hovered ->
            hide.Interval <- milliseconds
            hide.Start()
        | stays -> if DebugLog.enabled then DebugLog.writef "Notice not counting down: %s, stays %A, under the pointer %b" title stays hovered
    /// Concurrent launches can have identical captions. Retire only this progress instance.
    member this.dismissProgress(message:string) =
        let matches value noticeKind = noticeKind=Progress && obj.ReferenceEquals(value,message)
        let keep (_,value,noticeKind,_) = not (matches value noticeKind)
        waiting <- List.filter keep waiting
        replacement <- Option.filter keep replacement
        if this.Visible && not leaving && matches text kind then this.leave()
    /// Gone at once.
    member this.hideNow() =
        waiting <- []
        replacement <- None
        hide.Stop()
        animation.Stop()
        leaving <- false
        this.Hide()
    member private this.textFont =
        match font with
        | Some value -> value
        | None ->
            let scale = float32(Dpi.value())/float32(Dpi.system())
            let value = new Font("Segoe UI",10.5f*scale)
            font <- Some value
            value
    member private this.boldFont =
        match titleFont with
        | Some value -> value
        | None ->
            let value = new Font(this.textFont,FontStyle.Bold)
            titleFont <- Some value
            value
    /// Logical pixels: a title and two lines of message; listed lines add to its height.
    static member size = Size(360,80)
    /// Logical pixels: as tall as a notice gets however much is listed; the rest is counted.
    static member maxHeight = 440
    member private this.lineHeight = TextRenderer.MeasureText("Xg",this.textFont,Size.Empty,TextFormatFlags.NoPrefix).Height
    /// Listed lines wrap, a path with no spaces too, from the left edge under the icon.
    static member detailFlags = TextFormatFlags.Left ||| TextFormatFlags.WordBreak ||| TextFormatFlags.TextBoxControl ||| TextFormatFlags.NoPrefix
    member private this.detailsWidth = Dpi.scale NoticeWindow.size.Width-2*this.padding
    /// The column an entry's bullet takes, its title and detail starting after it.
    member private this.appSide = Dpi.scale 16
    /// The listed lines as laid out: `rows` and their height.
    member this.listed = rows
    /// Lays out what is listed, from the top of the list, within `available` pixels: an entry
    /// is its title over its detail after a bullet, a note one paragraph, a gap between entries
    /// and a wider one between a note and the entries. Entries that do not fit are cut from
    /// the end and counted in a muted line where the first cut one was; the notes stay.
    member private this.layout(available:int) =
        clearRows()
        let width = this.detailsWidth
        let font = this.textFont
        let indent = Dpi.scale (if details |> List.exists(function AppEntry _ -> true | _ -> false) then 24 else 14)
        let sources = Collections.Generic.Queue<(string * string) option>()
        let measure (text:string) width = TextRenderer.MeasureText(text,font,Size(width,Int32.MaxValue),NoticeWindow.detailFlags).Height
        let indented (text:string) muted bullet y =
            { text=text; muted=muted; bullet=bullet; image=None; bounds=Rectangle(indent,y,width-indent,measure text (width-indent)) }
        let block item =
            match item with
            | AppEntry(title,detail,_,_)
            | Entry(title,detail) ->
                sources.Enqueue(match item with AppEntry(_,_,path,id) -> Some(path,id) | _ -> None)
                let heading = indented title false true 0
                if detail="" then item,[heading] else item,[heading;indented detail true false heading.bounds.Bottom]
            | Note text -> item,[{ text=text; muted=false; bullet=false; image=None; bounds=Rectangle(0,0,width,measure text width) }]
        // The count of entries cut follows the entries, in their column.
        let more count =
            let text = tr (Strings.Notices.more count)
            Note text,[indented text true false 0]
        // Stacked with their gaps, each row placed under the last.
        let stack (blocks:(NoticeDetail*NoticeRow list) list) =
            ((0,None,[]),blocks) ||> List.fold(fun (y,previous,placed) (item,lines) ->
                let gap =
                    match previous,item with
                    | None,_ -> 0
                    | Some(Entry _ | AppEntry _),(Entry _ | AppEntry _) -> Dpi.scale 6
                    | _ -> Dpi.scale 10
                let top = y+gap
                let lines = lines |> List.map(fun row -> { row with bounds=Rectangle(row.bounds.X,top+row.bounds.Y,row.bounds.Width,row.bounds.Height) })
                let bottom = lines |> List.fold(fun most row -> max most row.bounds.Bottom) top
                bottom,Some item,placed@lines)
            |> fun (height,_,placed) -> height,placed
        let blocks = details |> List.map block
        let entries = sources.Count
        // The first `kept` entries, the count of the rest where the next would have been, and every note.
        let rec fit kept =
            let cut = entries-kept
            let shown =
                ((0,[]),blocks) ||> List.fold(fun (seen,kept') (item,lines) ->
                    match item with
                    | Note _ -> seen,kept'@[item,lines]
                    | _ when seen<kept -> seen+1,kept'@[item,lines]
                    | _ when seen=kept && cut>0 -> seen+1,kept'@[more cut]
                    | _ -> seen+1,kept')
                |> snd
            let height,placed = stack shown
            if height<=available || kept=0 then height,placed else fit (kept-1)
        let height,placed = fit entries
        listHeight <- if placed.IsEmpty then 0 else height+Dpi.scale 8
        // Placed under the title and message, which keep to the notice's usual size.
        let top = Dpi.scale NoticeWindow.size.Height-Dpi.scale 4
        // Only the visible prefix of the entries needs Shell bitmaps.
        rows <- placed |> List.map(fun row ->
            let image =
                if not row.bullet then None else
                sources.Dequeue() |> Option.bind(fun (path,id) ->
                    try LaunchIcons.load path id this.appSide with _ -> None)
            { row with image=image;bullet=row.bullet && image.IsNone
                       bounds=Rectangle(this.padding+row.bounds.X,top+row.bounds.Y,row.bounds.Width,row.bounds.Height) })
    member private this.padding = Dpi.scale 16
    member private this.iconSide = Dpi.scale 24
    /// The close button, at the top right; shown under the pointer only.
    member this.closeBounds =
        let side = Dpi.scale 20
        Rectangle(this.Width-Dpi.scale 8-side,Dpi.scale 8,side,side)
    /// The app's icon at the size it is drawn.
    member private this.appIcon =
        if icon.IsNone then
            icon <-
                try
                    use source = Services.openIcon(ThemeService.appIconName)
                    Some(new Icon(source,Size(this.iconSide,this.iconSide)))
                with _ -> None
        icon
    /// A warning or an error's sign: a rounded amber triangle with an exclamation mark, drawn as
    /// shapes so it is sharp at any scale; the system's icon, a bitmap, frayed at its edges.
    static member drawWarning (g:Graphics) (bounds:Rectangle) =
        let s = float32 bounds.Width
        let x,y = float32 bounds.X,float32 bounds.Y
        let at (px:float32) (py:float32) = PointF(x+px*s,y+py*s)
        let state = g.Save()
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
        use triangle = new Drawing2D.GraphicsPath()
        triangle.AddPolygon([|at 0.5f 0.12f; at 0.08f 0.86f; at 0.92f 0.86f|])
        use amber = new SolidBrush(Color.FromArgb(0xFF,0xC8,0x3D))
        // The outline in the fill's colour, round-joined, rounds the corners.
        use rounding = new Pen(amber,s*0.14f,LineJoin=Drawing2D.LineJoin.Round)
        g.FillPath(amber,triangle)
        g.DrawPath(rounding,triangle)
        use mark = new SolidBrush(Color.FromArgb(0x1B,0x1B,0x1B))
        use stroke = new Pen(mark,s*0.1f,StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round)
        g.DrawLine(stroke,at 0.5f 0.38f,at 0.5f 0.6f)
        let dot = s*0.11f
        g.FillEllipse(mark,x+s*0.5f-dot/2.0f,y+s*0.74f-dot/2.0f,dot,dot)
        g.Restore(state)
    /// To the top of the always-on-top windows, without taking the foreground. Its style only puts
    /// it there when it is made: an always-on-top window brought forward since, or one of another
    /// app shown later, stays over it otherwise.
    member private this.raise() =
        WinUserApi.SetWindowPos(this.Handle,WindowHandleTypes.HWND_TOPMOST,0,0,0,0,
            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOOWNERZORDER) |> ignore
    /// The visible windows above the notice that overlap it, for the debug log.
    member private this.coveredBy() =
        let rec walk (hwnd:IntPtr) found steps =
            if hwnd=IntPtr.Zero || steps=0 then found
            else
                let mutable rect = RECT()
                let found =
                    if WinUserApi.IsWindowVisible(hwnd) && WinUserApi.GetWindowRect(hwnd,&rect) &&
                       Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom).IntersectsWith(this.Bounds) then
                        let name = Text.StringBuilder(128)
                        WinUserApi.GetClassName(hwnd,name,128) |> ignore
                        let mutable pid = 0
                        WinUserApi.GetWindowThreadProcessId(hwnd,&pid) |> ignore
                        let topmost = (WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x8L)<>0L
                        sprintf "%s pid %d%s" (string name) pid (if topmost then " topmost" else "") :: found
                    else found
                walk (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)) found (steps-1)
        walk (WinUserApi.GetWindow(this.Handle,GetWindowConstants.GW_HWNDPREV)) [] 256
    member private this.reshape() =
        if this.Width>0 && this.Height>0 && not (SystemCorners.round this.Handle (SettingsColors.current()).border) then
            use outline = MenuShape.outline this.Width this.Height
            let previous = this.Region
            this.Region <- new Region(outline)
            if not(isNull previous) then previous.Dispose()
    /// Shows the title and message at the bottom right of the main monitor's work area; a later
    /// call replaces them, the notice on screen sliding out for the new one to slide in. The kind
    /// says how long it stays.
    member this.show(heading:string, message:string, noticeKind:NoticeKind) = this.show(heading,message,noticeKind,[])
    /// With lines listed under the message, which make it as tall as they need, up to a limit.
    member this.show(heading:string, message:string, noticeKind:NoticeKind, lines:NoticeDetail list) =
        this.listen()
        let locked = NoticeWindow.isLocked()
        let paused = FullScreenPause.isPaused()
        if DebugLog.enabled then
            DebugLog.writef "Notice asked: %A %s: %s%s; showing %s, visible %b, leaving %b, animating %b, waiting %b, locked %b, full screen %b"
                noticeKind heading message (String.concat "" (lines |> List.map(fun line -> " | "+line.text))) title this.Visible leaving animation.Enabled replacement.IsSome locked paused
        // Nobody sees the screen while it is locked, a full-screen app is not covered, and a
        // warning or an error is not put away unread: the notice waits its turn.
        if locked || paused || this.importantShown || this.waitsForMonitor() then this.enqueue(heading,message,noticeKind,lines)
        else this.display(heading,message,noticeKind,lines)
    /// Shows it now: in place of the notice on screen, which slides out for it first.
    member private this.display(heading:string, message:string, noticeKind:NoticeKind, lines:NoticeDetail list) =
        if replacement.IsSome then replacement <- Some(heading,message,noticeKind,lines)
        elif this.Visible && not leaving && kind=Progress && heading=title then
            // Update progress and its final result in the same visible notice.
            this.present(heading,message,noticeKind,lines)
        elif this.Visible && not leaving && not animation.Enabled && this.animates then
            replacement <- Some(heading,message,noticeKind,lines)
            hide.Stop()
            // Gone from under the pointer, which then sends no leave for the new one to count from.
            hovered <- false
            closeHot <- false
            leaving <- true
            clock.Restart()
            animation.Start()
        else this.present(heading,message,noticeKind,lines)
    /// Learns of the session locking and unlocking, and of full-screen pauses, from the first
    /// notice on.
    member private this.listen() =
        if isNull switches then
            this.Handle |> ignore
            let later action = if this.IsHandleCreated && not this.IsDisposed then this.BeginInvoke(Action(action)) |> ignore
            switches <- Microsoft.Win32.SessionSwitchEventHandler(fun _ e ->
                let reason = e.Reason
                let locked = reason=Microsoft.Win32.SessionSwitchReason.SessionLock
                if locked || reason=Microsoft.Win32.SessionSwitchReason.SessionUnlock then later(fun () -> this.sessionSwitched locked))
            Microsoft.Win32.SystemEvents.add_SessionSwitch switches
            pauses <- Some(FullScreenPause.changes.Subscribe(fun paused -> later(fun () -> this.fullScreenPaused paused)))
    /// A lock stops the count, so a notice shown just before it is not gone unseen; the unlock
    /// shows what was asked for meanwhile, or counts the notice on screen from the start again.
    member this.sessionSwitched(locked:bool) =
        if DebugLog.enabled then DebugLog.writef "Session %s; notice %s, visible %b, waiting %A" (if locked then "locked" else "unlocked") title this.Visible this.waitingTitles
        if locked then hide.Stop()
        elif not (FullScreenPause.isPaused()) then this.quietEnded()
    /// The end of a full-screen pause shows what was asked for meanwhile, unless locked.
    member this.fullScreenPaused(paused:bool) =
        if DebugLog.enabled then DebugLog.writef "Full screen %s; notice %s, visible %b, waiting %A" (if paused then "began" else "ended") title this.Visible this.waitingTitles
        if not paused && not (NoticeWindow.isLocked()) then this.quietEnded()
    /// Once nothing keeps notices back: the next waiting one, or the one on screen counted again.
    member private this.quietEnded() =
        if this.importantShown || waiting.IsEmpty then
            if this.Visible && not leaving then
                this.raise()
                this.countDown()
        else this.next()
    member private this.present(heading:string, message:string, noticeKind:NoticeKind, lines:NoticeDetail list) =
        title <- heading
        text <- message
        kind <- noticeKind
        details <- lines
        let palette = SettingsColors.current()
        this.BackColor <- palette.surface
        let area = Screen.PrimaryScreen.WorkingArea
        let margin = Dpi.scale 12
        // However much is listed, it stays within its limit and the work area; the rest is counted.
        let header = Dpi.scale NoticeWindow.size.Height
        this.layout(min (Dpi.scale NoticeWindow.maxHeight) (area.Height-2*margin)-header-Dpi.scale 8)
        let bounds = Size(Dpi.scale NoticeWindow.size.Width,min (area.Height-2*margin) (header+listHeight))
        let corner = Rectangle(area.Right-margin-bounds.Width,area.Bottom-margin-bounds.Height,bounds.Width,bounds.Height)
        target <-
            Application.OpenForms |> Seq.cast<obj> |> Seq.tryPick(function
                | :? INoticeObstacle as tool ->
                    let reserved = tool.NoticeBounds
                    let top = reserved.Top-margin-bounds.Height
                    if corner.IntersectsWith reserved && top>=area.Top+margin then
                        Some(Rectangle(corner.Left,top,bounds.Width,bounds.Height))
                    else None
                | _ -> None)
            |> Option.defaultValue corner
        // A notice on its way out comes back in rather than going with the new text.
        let entering = not this.Visible || leaving
        leaving <- false
        if entering && this.animates then
            this.Opacity <- 0.0
            this.Bounds <- Rectangle(target.Left+this.slide,target.Top,target.Width,target.Height)
            this.reshape()
            if not this.Visible then this.Show()
            clock.Restart()
            animation.Start()
        else
            // Still sliding in, it keeps on towards the new place.
            if not animation.Enabled then
                this.Opacity <- 1.0
                this.Bounds <- target
            else this.Size <- target.Size
            this.reshape()
            if not this.Visible then this.Show()
        let before = if DebugLog.enabled then this.coveredBy() else []
        this.raise()
        this.Invalidate()
        this.Update()
        this.countDown()
        if DebugLog.enabled then
            DebugLog.writef "Notice presented: %s, entering %b, animates %b, target %A in %A, visible %b, covered by %A before raising, %A after"
                heading entering this.animates target area this.Visible before (this.coveredBy())
    override this.OnMouseEnter(e) =
        base.OnMouseEnter(e)
        if not leaving then
            hovered <- true
            hide.Stop()
            this.Invalidate()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let hot = this.closeBounds.Contains(e.Location)
        if hot<>closeHot then
            closeHot <- hot
            this.Invalidate()
    /// The count starts over once the pointer leaves, so what was being read is not cut short.
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        hovered <- false
        closeHot <- false
        this.Invalidate()
        if this.Visible && not leaving then this.countDown()
    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        if e.Button=MouseButtons.Left && this.closeBounds.Contains(e.Location) then
            hovered <- false
            this.leave()
    override this.OnPaint(e) =
        base.OnPaint(e)
        let palette = SettingsColors.current()
        let g = e.Graphics
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        // Windows 11 outlines it with its own rounded corners.
        if not SystemCorners.supported.Value then
            use outline = MenuShape.outline (this.Width-1) (this.Height-1)
            let state = g.Save()
            g.TranslateTransform(0.5f,0.5f)
            use pen = new Pen(palette.border)
            g.DrawPath(pen,outline)
            g.Restore(state)
        let padding = this.padding
        let iconSide = this.iconSide
        // The title and message keep to the notice's usual size; listed lines go below them.
        let header = Dpi.scale NoticeWindow.size.Height
        let iconBounds = Rectangle(padding,(header-iconSide)/2,iconSide,iconSide)
        if NoticeWindow.important kind then NoticeWindow.drawWarning g iconBounds
        else this.appIcon |> Option.iter(fun icon -> g.DrawIcon(icon,iconBounds))
        // Under the pointer, a close button: a cross on a lit square while the pointer is on it.
        let close = this.closeBounds
        if hovered then
            if closeHot then
                use lit = new SolidBrush(palette.hover)
                g.FillRectangle(lit,close)
            let arm = float32(Dpi.scale 4)
            let cx,cy = float32 close.X+float32 close.Width/2.0f,float32 close.Y+float32 close.Height/2.0f
            use cross = new Pen((if closeHot then palette.text else palette.muted),float32(max 1 (Dpi.scale 1)))
            g.DrawLine(cross,cx-arm,cy-arm,cx+arm,cy+arm)
            g.DrawLine(cross,cx-arm,cy+arm,cx+arm,cy-arm)
        // Wrapped text cannot be centred by its flags, so the title and message are measured and
        // centred together; the title keeps to one line and the message to two, then an ellipsis.
        // The close button keeps its column free whether it shows or not, so the text never moves.
        let left = padding+iconSide+Dpi.scale 12
        let width = close.Left-Dpi.scale 4-left
        let flags = TextFormatFlags.Left ||| TextFormatFlags.WordBreak ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.NoPrefix
        let lineHeight = this.lineHeight
        let titleHeight = TextRenderer.MeasureText("Xg",this.boldFont,Size.Empty,TextFormatFlags.NoPrefix).Height
        let gap = Dpi.scale 2
        let measured = TextRenderer.MeasureText(text,this.textFont,Size(width,Int32.MaxValue),flags).Height
        let bodyHeight = min measured (2*lineHeight)
        let top = (header-(titleHeight+gap+bodyHeight))/2
        let oneLine = TextFormatFlags.Left ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.NoPrefix
        TextRenderer.DrawText(g,title,this.boldFont,Rectangle(left,top,width,titleHeight),palette.text,oneLine)
        TextRenderer.DrawText(g,text,this.textFont,Rectangle(left,top+titleHeight+gap,width,bodyHeight),palette.text,flags)
        // Listed lines take the whole width, under the icon and the close button's column too:
        // an entry's title in the text colour after a bullet, what explains it muted below.
        use dot = new SolidBrush(palette.muted)
        for row in rows do
            match row.image with
            | Some image ->
                let side = this.appSide
                g.DrawImage(image,Rectangle(padding,row.bounds.Y+(lineHeight-side)/2,side,side))
            | None when row.bullet ->
                let side = float32(Dpi.scale 4)
                g.FillEllipse(dot,float32 padding+float32(Dpi.scale 3),float32 row.bounds.Y+float32 lineHeight/2.0f-side/2.0f,side,side)
            | None -> ()
            TextRenderer.DrawText(g,row.text,this.textFont,row.bounds,(if row.muted then palette.muted else palette.text),NoticeWindow.detailFlags)
    member private this.syncHalo() =
        if not SystemCorners.supported.Value && not SystemInformation.HighContrast && this.IsHandleCreated then
            if this.Visible && this.Width>0 then
                if halo.IsNone then halo <- Some(new SettingsPopupShadow(this,corner=6))
                halo |> Option.iter(fun shadow -> shadow.Show(this.Opacity))
            else halo |> Option.iter(fun shadow -> shadow.Hide())
    override this.OnMove(e) = base.OnMove(e); this.syncHalo()
    override this.OnSizeChanged(e) = base.OnSizeChanged(e); this.syncHalo()
    override this.OnVisibleChanged(e) =
        if not this.Visible then clearRows()
        base.OnVisibleChanged(e)
        this.syncHalo()
    override this.Dispose(disposing) =
        if disposing then
            clearRows()
            halo |> Option.iter(fun shadow -> (shadow :> IDisposable).Dispose())
            halo <- None
            if not (isNull switches) then Microsoft.Win32.SystemEvents.remove_SessionSwitch switches
            pauses |> Option.iter(fun subscription -> subscription.Dispose())
            hide.Dispose()
            animation.Dispose()
            uncovered.Dispose()
            icon |> Option.iter(fun value -> value.Dispose())
            icon <- None
            font |> Option.iter(fun value -> value.Dispose())
            font <- None
            titleFont |> Option.iter(fun value -> value.Dispose())
            titleFont <- None
            this.Region |> Option.ofObj |> Option.iter(fun region -> region.Dispose())
        base.Dispose(disposing)

/// The one notice of the program, made on first use on the thread that uses it.
module Notice =
    let mutable private window : NoticeWindow option = None
    let private current() =
        match window with
        | Some value when not value.IsDisposed -> value
        | _ ->
            let value = new NoticeWindow()
            window <- Some value
            value
    /// A notice that cannot be shown is no reason to stop what it was about.
    let private attempt action = try action() with error -> Diagnostics.Trace.TraceWarning("Notice failed: {0}",error.Message)
    let mutable private home : IDispatcher option = None
    let mutable private presenter : (NoticeKind -> string -> string -> unit) option = None
    /// The main thread, set at startup: a notice from a group's own thread is shown from there,
    /// where its one window lives.
    let useThread (dispatcher:IDispatcher) = home <- Some dispatcher
    /// Takes the notices in place of the window, as a host checking them does.
    let install present = presenter <- Some present
    /// A host checking the notices is given the listed lines under the message.
    let private postWith kind (title:string) (message:string) (lines:NoticeDetail list) =
        let show() =
            match presenter with
            | Some present -> present kind title (String.concat "\n" (message::(lines |> List.map(fun line -> line.text))))
            | None -> attempt (fun () -> (current()).show(title,message,kind,lines))
        match home with
        | Some dispatcher when not dispatcher.CheckAccess -> dispatcher.Post show
        | _ -> show()
    let private post kind title message = postWith kind title message []
    /// Goes after a few seconds.
    let show title message = post Info title message
    /// Done, but not all of it, with what was left out listed; stays long enough to read.
    let warn title message (lines:NoticeDetail list) = postWith Warning title message lines
    /// Done, but not all of it; stays a little longer.
    let remind title message = post Reminder title message
    /// Stays for a minute unless closed sooner.
    let error title message = post Error title message
    /// Work in progress; stays until the next notice.
    let hold title message = post Progress title message
    let dismissProgress message =
        let dismiss() = attempt (fun () -> window |> Option.iter(fun value -> if not value.IsDisposed then value.dismissProgress message))
        match home with
        | Some dispatcher when not dispatcher.CheckAccess -> dispatcher.Post dismiss
        | _ -> dismiss()
    let hideNow() = attempt (fun () -> window |> Option.iter(fun value -> if not value.IsDisposed then value.hideNow()))
