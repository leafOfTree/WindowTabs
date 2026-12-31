namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// The cache and the active slide each hold a reference on the renderer STA.
/// Replacing the wallpaper mid-slide leaves that slide's pixels intact.
type EditorSlideWallpaper(image:Bitmap) =
    let surface = new LayeredSurface()
    let mutable users = 1
    let mutable disposed = false
    do
        try surface.Render image
        with _ ->
            surface.Dispose()
            reraise()
    member _.Surface = surface
    member internal _.Retain() =
        if disposed then raise (ObjectDisposedException(nameof EditorSlideWallpaper))
        users <- users+1
    member internal _.Release() =
        users <- users-1
        if users=0 then surface.Dispose()
    interface IDisposable with
        member this.Dispose() =
            if not disposed then
                disposed <- true
                this.Release()

/// Only supplemental wallpapers are decoded. Avoid shell and file I/O on the
/// click path and discard a late reply if the desktop changes again.
type EditorDesktopWallpapers(dispatcher:IDispatcher) =
    let mutable images : (Rectangle * EditorSlideWallpaper) list = []
    let mutable key = None
    let discard entries = for _,(image:Bitmap) in entries do image.Dispose()
    let clear() =
        for _,image in images do (image :> IDisposable).Dispose()
        images <- []
        key <- None
    let replace (next,loaded) =
        clear()
        try
            try
                for bounds,image in loaded do
                    images <- (bounds,new EditorSlideWallpaper(image))::images
                key <- next
            with _ -> clear()
        finally discard loaded
    let worker = new LatestWork<_>(dispatcher,Option.iter replace,Option.iter(snd >> discard),fun _ -> clear())

    member _.Find bounds =
        images |> List.tryPick(fun (area,image) -> if bounds=area then Some image else None)

    member _.Refresh() =
        let extra = Screen.AllScreens |> Array.filter(fun s -> not s.Primary) |> Array.map(fun s -> s.Bounds)
        let previous = key
        if extra.Length>0 || not images.IsEmpty then
            worker.Request(fun token ->
                if extra.Length=0 || (extra |> Array.sumBy(fun r -> int64 r.Width * int64 r.Height))>24000000L then Some(None,[]) else
                let displays = DesktopWallpaper.Read()
                let desktop = displays |> Array.map(fun d -> d.Bounds) |> Array.reduce(fun a b -> Rectangle.Union(a,b))
                let wanted = displays |> Array.filter(fun d -> Array.contains d.Bounds extra)
                let next = Some(desktop,wanted |> Array.map(fun d -> d.Bounds,d.Path,d.Position,d.Background))
                if next=previous then None else
                let mutable loaded = []
                try
                    for display in wanted do
                        token.ThrowIfCancellationRequested()
                        loaded <- (display.Bounds,MonitorWallpaper.render display desktop)::loaded
                    Some(next,loaded)
                with _ ->
                    discard loaded
                    reraise())

    interface IDisposable with
        member _.Dispose() =
            (worker :> IDisposable).Dispose()
            clear()

module EditorDesktopMotion =
    let duration = 210.0
    let waitLimit = 250L

    let enabled() =
        try not SystemInformation.TerminalServerSession && not SystemInformation.HighContrast && TabReveal.enabled()
        with _ -> false

    module private Native =
        [<Runtime.InteropServices.DllImport("dcomp.dll", ExactSpelling=true)>]
        extern uint32 DCompositionWaitForCompositorClock(uint32 count, IntPtr handles, uint32 timeout)

    let compositor =
        if Environment.OSVersion.Version.Build<22000 then None
        else Some(fun () -> Native.DCompositionWaitForCompositorClock(0u,IntPtr.Zero,50u)=0u)

    let direction source target tabs =
        let index id = tabs |> List.tryFindIndex (fst >> (=) id)
        match index source,index target with
        | Some a,Some b when a<>b -> Some(compare b a)
        | _ -> None

    /// Keep the first frame responsive, but expose less than 1% of the
    /// screen before Explorer confirms which windows may enter.
    let progress elapsed confirmed =
        let start = elapsed+3.0
        let lead = 0.01*start/(start+18.0)
        let arrival =
            match confirmed with
            | None -> 0.0
            | Some at ->
                let t = min 1.0 (max 0.0 ((elapsed-at)/duration))
                t*t*(3.0-2.0*t)
        lead+(1.0-lead)*arrival

    /// One rounded boundary for both pages, including their windows. Even
    /// a one-pixel gap between two maximized windows would reveal wallpaper.
    let offsets width step progress =
        let travel = int (Math.Round(float width*progress))
        -step*travel,step*(width-travel)

    /// Clip to the original monitor before translating. A window spanning
    /// two displays must never pull pixels across the edge of this desktop.
    let project (area:Rectangle) (source:Rectangle) delta =
        let local = Rectangle.Intersect(area,source)
        let dest = Rectangle.Intersect(area,Rectangle(local.X+delta,local.Y,local.Width,local.Height))
        if dest.Width<=0 || dest.Height<=0 then None else
        Some(Rectangle(dest.X-area.X,dest.Y-area.Y,dest.Width,dest.Height),
             Rectangle(dest.X-source.X-delta,dest.Y-source.Y,dest.Width,dest.Height))

    /// One native surface and clock, with independent page edges per monitor.
    let frame (canvas:Rectangle) (area:Rectangle) source offset =
        project area source offset |> Option.map(fun (dest,crop) ->
            Rectangle(dest.X+area.X-canvas.X,dest.Y+area.Y-canvas.Y,dest.Width,dest.Height),crop)

    /// An explicit DWM source rectangle starts at the outer HWND origin,
    /// even when DwmQueryThumbnailSourceSize reports only the visible frame.
    let windowSource (visible:Rectangle) (outer:Rectangle) size =
        if (size=visible.Size || size=outer.Size) && outer.Contains visible then
            Some(visible,Point(visible.Left-outer.Left,visible.Top-outer.Top))
        else None

    let thumbnailFrame canvas area bounds (inset:Point) offset =
        frame canvas area bounds offset |> Option.map(fun (dest,crop) ->
            dest,Rectangle(crop.X+inset.X,crop.Y+inset.Y,crop.Width,crop.Height))

    /// While waiting for the next desktop, extend just the last visible
    /// column of a window touching the edge. Never sample another monitor.
    let touchesEdge (area:Rectangle) (bounds:Rectangle) step =
        if step>0 then bounds.Right>=area.Right else bounds.Left<=area.Left

    let edgeFrame (canvas:Rectangle) (area:Rectangle) (bounds:Rectangle) (inset:Point) offset =
        let part = Rectangle.Intersect(area,bounds)
        if offset=0 || part.Width<=0 || part.Height<=0 || not (touchesEdge area part (-offset)) then None else
        let x,source = if offset>0 then area.Left,area.Left else area.Right+offset,area.Right-1
        Some(Rectangle(x-canvas.Left,part.Top-canvas.Top,abs offset,part.Height),
             Rectangle(source-bounds.Left+inset.X,part.Top-bounds.Top+inset.Y,1,part.Height))

    /// Some multi-monitor shells expose only the primary display as a live image.
    let wallpaper (screen:Screen) (bounds:Rectangle) (size:Size) =
        if bounds.Size=size && bounds.Contains screen.WorkingArea then Some bounds
        elif screen.Primary && screen.Bounds.Size=size then Some screen.Bounds
        else None

    /// Read each HWND only once, even if a window spans several monitors.
    /// Stop querying windows behind an opaque maximized application.
    let private candidates editor layer shell = seq {
        for hwnd in Win32Helper.GetWindowsInZOrder() do
            if hwnd<>editor && hwnd<>layer && hwnd<>shell && not (TaskbarProxies.contains hwnd) &&
               WinUserApi.IsWindowVisible hwnd && not (WinUserApi.IsIconic hwnd) &&
               WinUserApi.GetAncestor(hwnd,GetAncestorConstants.GA_ROOTOWNER)<>editor &&
               not (WindowCloaking.IsCloaked hwnd) then
                let style = int (WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64())
                let skip = WindowsExtendedStyles.WS_EX_TOPMOST ||| WindowsExtendedStyles.WS_EX_TRANSPARENT
                if style &&& skip=0 then
                    match Win32Helper.GetClassName hwnd with
                    | "Progman" | "WorkerW" | "Shell_TrayWnd" | "Shell_SecondaryTrayWnd" | "#32768" -> ()
                    | _ -> yield hwnd,Win32Helper.GetVisibleWindowRectangle hwnd,style &&& WindowsExtendedStyles.WS_EX_LAYERED=0 }

    let private onMonitor (ordered:seq<IntPtr * Rectangle * bool>) (area:Rectangle) =
        let visible = ResizeArray<IntPtr * Rectangle * bool>()
        let covered = ResizeArray<Rectangle>()
        use source = ordered.GetEnumerator()
        let mutable full = false
        while not full && source.MoveNext() do
            let hwnd,rect,opaque = source.Current
            let part = Rectangle.Intersect(rect,area)
            if part.Width>0 && part.Height>0 && not (covered |> Seq.exists(fun r -> r.Contains part)) then
                visible.Add(hwnd,rect,opaque)
                if opaque then
                    covered.Add part
                    full <- part=area
        visible.ToArray() |> Array.rev

    let snapshot editor layer shell areas =
        let ordered = candidates editor layer shell |> Seq.cache
        areas |> Array.map (onMonitor ordered)

    let windows editor layer shell area =
        onMonitor (candidates editor layer shell) area
        |> Array.map(fun (hwnd,bounds,_) -> hwnd,bounds)

/// Coalesce refreshes so the renderer never has a backlog of old frames.
type EditorSlideClock(ui:IDispatcher,waitForFrame:(unit -> bool) option,tick:unit -> unit) =
    let timer = new Timer(Interval=15)
    let elapsed = Diagnostics.Stopwatch()
    let mutable lastFrame = 0L
    let mutable listening = 0
    let mutable queued = 0
    let active() = Threading.Volatile.Read(&listening)=1
    let fallback() =
        if Threading.Interlocked.Exchange(&listening,0)=1 then
            timer.Interval <- 15
            tick()
    let deliver() =
        if active() then
            lastFrame <- elapsed.ElapsedMilliseconds
            tick()
        Threading.Interlocked.Exchange(&queued,0) |> ignore
    let listen wait =
        try
            let mutable fast = 0
            let mutable lastSignal = elapsed.ElapsedMilliseconds
            while active() && fast<2 && wait() && active() do
                let now = elapsed.ElapsedMilliseconds
                if Threading.Interlocked.Exchange(&queued,1)=0 then ui.Post deliver
                // A driver returning immediately must not spin a worker.
                fast <- if now-lastSignal<1L then fast+1 else 0
                lastSignal <- now
        with _ -> ()
        if active() then
            try ui.Post fallback with _ -> ()

    do timer.Tick.Add(fun _ ->
        if not (active()) then tick()
        elif elapsed.ElapsedMilliseconds-lastFrame>=60L then fallback())

    member _.Start() =
        match waitForFrame with
        | None -> timer.Start()
        | Some wait ->
            // The same timer covers a late worker or missing compositor signal.
            timer.Interval <- 60
            timer.Start()
            elapsed.Start()
            Threading.Volatile.Write(&listening,1)
            ThreadHelper.queueBackground(fun () -> listen wait)

    interface IDisposable with
        member _.Dispose() =
            Threading.Interlocked.Exchange(&listening,0) |> ignore
            timer.Dispose()

type private SlidePart = Leaving | PendingEdge | Arriving

type private SlideThumbnail = {
    handle: IntPtr
    overlay: IntPtr option
    area: Rectangle
    bounds: Rectangle
    inset: Point
    part: SlidePart
    mutable last: (Rectangle * Rectangle) option }

/// A temporary, unowned tool window behind the pinned editor. It has neither a
/// taskbar view nor an input surface. The editor is also cut out of its region.
type EditorDesktopSlide(owner:IntPtr,origin:Rectangle,screens:Screen[],shell:IntPtr,step:int,active:unit -> bool,
                        wallpaper:Rectangle -> EditorSlideWallpaper option) as this =
    inherit NativeWindow()
    let areas = screens |> Array.map(fun screen -> screen.WorkingArea)
    let canvas = areas |> Array.reduce(fun a b -> Rectangle.Union(a,b))
    let frames = ResizeArray<SlideThumbnail>()
    let backdrops = ResizeArray<Rectangle * Rectangle * EditorSlideWallpaper>()
    let watch = Diagnostics.Stopwatch.StartNew()
    let mutable stopped = false
    let mutable confirmed = None
    let mutable realigned = false
    let mutable displayChanged = false
    let mutable prepared = None
    let first = EditorDesktopMotion.progress 0.0 None

    let stationary() =
        not displayChanged && active() && WinUserApi.IsWindowVisible owner && WinUserApi.IsWindowEnabled owner &&
        not (WinUserApi.IsIconic owner || WinUserApi.IsZoomed owner || WindowCloaking.IsCloaked owner) &&
        Win32Helper.GetWindowRectangle owner=origin

    let cutout hwnd =
        use region = new Region(Rectangle.Empty)
        for area in areas do region.Union area
        region.Exclude origin
        region.Translate(-canvas.X,-canvas.Y)
        use g = Graphics.FromHwnd hwnd
        let handle = region.GetHrgn g
        if WinUserApi.SetWindowRgn(hwnd,handle,false)<>0 then true
        else
            region.ReleaseHrgn handle
            false

    let behind() =
        let flags = SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOOWNERZORDER ||| SetWindowPosFlags.SWP_SHOWWINDOW
        WinUserApi.SetWindowPos(this.Handle,owner,canvas.X,canvas.Y,canvas.Width,canvas.Height,flags) &&
        WinUserApi.GetWindow(this.Handle,GetWindowConstants.GW_HWNDPREV)=owner &&
        Win32Helper.GetWindowRectangle(this.Handle)=canvas && not (WindowCloaking.IsCloaked this.Handle)

    /// Explorer can insert a window between the editor and the layer before
    /// replying. Restore only the layer, once, while the editor still has focus.
    let aligned() =
        if WinUserApi.GetWindow(this.Handle,GetWindowConstants.GW_HWNDPREV)=owner then true
        elif realigned || confirmed.IsSome then false
        else
            realigned <- true
            behind()

    let registerMonitor incoming (screen:Screen) (sources:(IntPtr * Rectangle * bool)[]) =
        let area = screen.WorkingArea
        let add part (hwnd,rect:Rectangle,opaque) =
            let mutable thumb = IntPtr.Zero
            if DwmApi.DwmRegisterThumbnail(this.Handle,hwnd,&thumb)<>0 then false else
            let mutable kept = false
            try
                let mutable source = SIZE()
                if DwmApi.DwmQueryThumbnailSourceSize(thumb,&source)<>0 then false else
                let size = Size(source.cx,source.cy)
                let bounds =
                    if hwnd=shell then EditorDesktopMotion.wallpaper screen rect size |> Option.map(fun r -> r,Point.Empty)
                    else EditorDesktopMotion.windowSource rect (Win32Helper.GetWindowRectangle hwnd) size
                match bounds with
                | None -> false
                | Some(r,inset) ->
                    let overlay = if opaque then None else Some hwnd
                    frames.Add {handle=thumb;overlay=overlay;area=area;bounds=r;inset=inset;part=part;last=None}
                    kept <- true
                    true
            finally
                if not kept then DwmApi.DwmUnregisterThumbnail thumb |> ignore
        let background() =
            // Register both wallpaper edges before any applications. Only the
            // destination windows depend on the shell's reply.
            let source = shell,Win32Helper.GetWindowRectangle shell,true
            if add Leaving source then add Arriving source
            else
                match wallpaper screen.Bounds with
                | Some image when image.Surface.Size=screen.Bounds.Size ->
                    image.Retain()
                    backdrops.Add(area,screen.Bounds,image)
                    true
                | _ -> false
        let application ((_,bounds,_) as source) =
            if incoming then add Arriving source else
            add Leaving source &&
            (not (EditorDesktopMotion.touchesEdge area bounds step) || add PendingEdge source)
        sources.Length<=48 && (incoming || background()) && Array.forall application sources

    let snapshot() = EditorDesktopMotion.snapshot owner this.Handle shell areas
    let register incoming sources = Array.forall2 (registerMonitor incoming) screens sources

    let paintWallpapers progress =
        if backdrops.Count=0 then true else
        let dc = WinUserApi.GetDC this.Handle
        if dc=IntPtr.Zero then false else
        try
            backdrops |> Seq.forall(fun (area,bounds,image) ->
                let paint offset =
                    match EditorDesktopMotion.frame canvas area bounds offset with
                    | None -> true
                    | Some(dest,crop) -> image.Surface.PaintSection(dc,dest.Location,crop)
                let first,second = EditorDesktopMotion.offsets area.Width step progress
                paint first && paint second)
        finally WinUserApi.ReleaseDC(this.Handle,dc) |> ignore

    let draw progress =
        let update (thumb:SlideThumbnail) =
            let area,bounds,inset = thumb.area,thumb.bounds,thumb.inset
            let leaving,arriving = EditorDesktopMotion.offsets area.Width step progress
            let frame =
                match thumb.part with
                | PendingEdge when confirmed.IsSome -> None
                | PendingEdge -> EditorDesktopMotion.edgeFrame canvas area bounds inset leaving
                | Leaving -> EditorDesktopMotion.thumbnailFrame canvas area bounds inset leaving
                | Arriving -> EditorDesktopMotion.thumbnailFrame canvas area bounds inset arriving
            // An invisible thumbnail needs only one hide. A window that has
            // left the screen stays out of the remaining frame submissions.
            if frame=thumb.last then true else
            let mutable props = DWM_THUMBNAIL_PROPERTIES()
            props.dwFlags <- DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_VISIBLE
            match frame with
            | None -> ()
            | Some(dest,source) ->
                props.dwFlags <- props.dwFlags ||| DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_RECTDESTINATION ||| DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_RECTSOURCE
                props.rcDestination <- RECT.FromRectangle dest
                props.rcSource <- RECT.FromRectangle source
                props.fVisible <- 1
            if DwmApi.DwmUpdateThumbnailProperties(thumb.handle,&props)<>0 then false else
            thumb.last <- frame
            true
        let rec submit i =
            if i=frames.Count then true else
            let thumb = frames.[i]
            if update thumb then submit (i+1)
            // A destroyed layered window hid no other sources in the snapshot.
            // A failed live source or a missing opaque window still ends the slide.
            elif thumb.overlay |> Option.exists (WinUserApi.IsWindow >> not) then
                DwmApi.DwmUnregisterThumbnail thumb.handle |> ignore
                frames.RemoveAt i
                submit i
            else false
        paintWallpapers progress && submit 0

    let tick() =
        try
            let ms = watch.Elapsed.TotalMilliseconds
            let finished =
                match confirmed with
                | None -> watch.ElapsedMilliseconds>=EditorDesktopMotion.waitLimit
                | Some at -> ms-at>=EditorDesktopMotion.duration
            if finished || not (stationary()) || WindowCloaking.IsCloaked this.Handle || not (aligned()) ||
               not (draw (EditorDesktopMotion.progress ms confirmed)) then this.Stop()
        with _ -> this.Stop()
    let clock = new EditorSlideClock(InvokerService.invoker,EditorDesktopMotion.compositor,fun () -> if not stopped then tick())

    override this.WndProc(message:Message byref) =
        if message.Msg=WindowMessages.WM_ERASEBKGND then message.Result <- IntPtr 1
        else
            if message.Msg=WindowMessages.WM_DISPLAYCHANGE then displayChanged <- true
            base.WndProc(&message)

    member _.Stopped = Threading.Volatile.Read(&stopped)
    member _.Stop() =
        if not stopped then
            Threading.Volatile.Write(&stopped,true)
            prepared <- None
            (clock :> IDisposable).Dispose()
            if this.Handle<>IntPtr.Zero then WinUserApi.ShowWindow(this.Handle,ShowWindowCommands.SW_HIDE) |> ignore
            for thumb in frames do DwmApi.DwmUnregisterThumbnail thumb.handle |> ignore
            frames.Clear()
            for _,_,image in backdrops do image.Release()
            backdrops.Clear()
            if this.Handle<>IntPtr.Zero then this.DestroyHandle()

    /// A press can stage the old desktop without displaying it, running a
    /// timer or asking Explorer to switch. Only the click may reveal it.
    member _.Prepare() =
        let prepare() =
            if stopped || this.Handle<>IntPtr.Zero || not (stationary()) || shell=IntPtr.Zero || shell=owner ||
               not (screens |> Array.exists(fun screen -> screen.Bounds.Contains origin)) then false else
            let styles = WindowsExtendedStyles.WS_EX_TOOLWINDOW ||| WindowsExtendedStyles.WS_EX_NOACTIVATE |||
                         WindowsExtendedStyles.WS_EX_TRANSPARENT ||| WindowsExtendedStyles.WS_EX_LAYERED
            this.CreateHandle(CreateParams(Style=WindowsStyles.WS_POPUP,ExStyle=styles,
                                           X=canvas.X,Y=canvas.Y,Width=canvas.Width,Height=canvas.Height))
            let mutable disable = 1
            let hwnd = this.Handle
            if DwmApi.DwmSetWindowAttribute(hwnd,DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED,&disable,sizeof<int>)<>0 ||
               not (WinUserApi.SetLayeredWindowAttributes(hwnd,0,255uy,LayeredWindowAttributes.LWA_ALPHA) && cutout hwnd) then false else
            let sources = snapshot()
            if not (register false sources && draw first && stationary()) then false else
            prepared <- Some sources
            true
        try
            if not (prepare()) then this.Stop()
        with _ -> this.Stop()
        not stopped

    member _.Start() =
        try
            watch.Restart()
            let ready =
                match prepared with
                | Some sources -> stationary() && sources=snapshot()
                | None -> this.Prepare()
            prepared <- None
            if ready && watch.ElapsedMilliseconds<EditorDesktopMotion.waitLimit && active() && behind() && paintWallpapers first && active()
            then clock.Start() else this.Stop()
        with _ -> this.Stop()
        not stopped

    /// The shell switch has already happened. No animation outcome can retry it.
    member _.Complete(success) =
        if not stopped && confirmed.IsNone then
            try
                let at = watch.Elapsed.TotalMilliseconds
                if success && stationary() && at<float EditorDesktopMotion.waitLimit &&
                   register true (snapshot()) && watch.ElapsedMilliseconds<EditorDesktopMotion.waitLimit && behind() then
                    confirmed <- Some at
                    tick()
                else this.Stop()
            with _ -> this.Stop()

    interface IDisposable with member _.Dispose() = this.Stop()

    static member TryCreate(owner,origin,step,live,wallpaper) =
        try
            let mutable composed = false
            if not (EditorDesktopMotion.enabled()) ||
               DwmApi.DwmIsCompositionEnabled(&composed)<>0 || not composed then None else
            let active() = live() && WinUserApi.GetForegroundWindow()=owner
            Some(new EditorDesktopSlide(owner,origin,Screen.AllScreens,WinUserApi.GetShellWindow(),step,active,wallpaper))
        with _ -> None

/// The input thread only posts commands. Even a cancelled press may still be
/// inside a DWM call, so the renderer owns the layer through its final release.
type EditorSlideRequest(renderer:IDispatcher,create:(unit -> bool) -> EditorDesktopSlide option) =
    let mutable cancelled = 0
    let mutable layer : EditorDesktopSlide option = None
    let presented = Threading.Tasks.TaskCompletionSource<unit>()
    let clicked = Diagnostics.Stopwatch()
    let live() = Threading.Volatile.Read(&cancelled)=0
    let release() = layer |> Option.iter(fun slide -> slide.Stop())
    let cancel() =
        if Threading.Interlocked.Exchange(&cancelled,1)=0 then
            presented.TrySetResult(()) |> ignore
            try renderer.Post release with _ -> ()
    let submit action =
        try
            renderer.Post(fun () ->
                if live() then
                    try action()
                    with _ -> cancel())
        with _ -> cancel()

    do submit(fun () ->
        match create live with
        | None -> cancel()
        | Some slide ->
            if live() && slide.Prepare() then Threading.Volatile.Write(&layer,Some slide)
            else
                slide.Stop()
                cancel())

    member _.Stopped = not (live()) || (Threading.Volatile.Read(&layer) |> Option.exists(fun slide -> slide.Stopped))
    member _.Stop() = cancel()
    member _.Start() =
        clicked.Restart()
        submit(fun () ->
            match layer with
            | Some slide when slide.Start() -> presented.TrySetResult(()) |> ignore
            | _ -> cancel())

    /// Only Explorer's background worker may wait, and only for what's left
    /// of one frame since the click. A late layer must never cover a new page.
    member _.BeforeSwitch() =
        let remaining = max 0L (16L-clicked.ElapsedMilliseconds)
        if not (presented.Task.Wait(int remaining)) then cancel()

    member _.Complete(success) =
        if not success then cancel()
        else submit(fun () -> layer |> Option.iter(fun slide -> slide.Complete true))

/// One message loop for the pinned editor. Its HWND, thumbnails, clock and
/// wallpaper surfaces never cross threads. No work is scheduled while idle.
type EditorSlideRenderer() =
    let gate = obj()
    let mutable started = false
    let mutable closed = false
    let mutable worker : (IDispatcher * EditorDesktopWallpapers) option = None
    let mutable current : EditorSlideRequest option = None
    let run() =
        try
            use dispatcher = InvokerService.invoker
            use papers = new EditorDesktopWallpapers(dispatcher)
            let ready = lock gate (fun () ->
                if closed then false else
                worker <- Some(dispatcher,papers)
                true)
            if ready then
                try
                    papers.Refresh()
                    Application.Run()
                finally lock gate (fun () -> worker <- None)
        with _ -> ()

    member _.Refresh() =
        try
            if not started && not closed then
                started <- true
                let thread = Threading.Thread(Threading.ThreadStart run,IsBackground=true,Name="WindowTabs desktop slide")
                thread.SetApartmentState(Threading.ApartmentState.STA)
                thread.Start()
            else
                lock gate (fun () -> worker) |> Option.iter(fun (dispatcher,papers) -> dispatcher.Post papers.Refresh)
        with _ -> ()

    member _.Ready = lock gate (fun () -> worker.IsSome)

    member _.TryPrepare(create) =
        lock gate (fun () -> worker) |> Option.map(fun (dispatcher,papers) ->
            current |> Option.iter(fun slide -> slide.Stop())
            let slide = EditorSlideRequest(dispatcher,fun live -> create live papers.Find)
            current <- Some slide
            slide)

    interface IDisposable with
        member _.Dispose() =
            current |> Option.iter(fun slide -> slide.Stop())
            current <- None
            let last = lock gate (fun () ->
                closed <- true
                let previous = worker
                worker <- None
                previous)
            last |> Option.iter(fun (dispatcher,_) -> dispatcher.Post Application.ExitThread)
