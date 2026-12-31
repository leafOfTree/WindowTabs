namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open Bemo.Win32.Forms

/// Slide cached tab pixels, keeping the incoming tabs together even when the
/// window in front is in the middle of its group.
module TitleBarMotion =
    let centre (r:Rect) = Pt(r.x+r.width/2,r.y+r.height/2)

    let positions (row:TitleBarRow) front (grip:Pt) (previous:Map<Tab,Pt>) progress =
        let slots = Map.ofList row.slots
        let start tab fallback = Map.tryFind tab previous |> Option.defaultValue fallback
        let delta = (start front grip).sub(centre slots.[front])
        let remaining = 1.0 - TabReveal.ease progress
        slots |> Map.map(fun tab bounds ->
            let target = centre bounds
            let offset =
                match row.original.TryFind tab with
                | Some original -> (start tab (centre original)).sub target
                | None -> delta
            target.add(offset.mulf(remaining,remaining)))

    /// Cut at the seams so adjacent pixels move together without scaling text.
    let frame (row:TitleBarRow) (points:Map<Tab,Pt>) =
        let image = row.image
        let vertical = row.vertical
        let length = if vertical then image.height else image.width
        let last = row.slots.Length-1
        let mutable edge = 0
        let pieces =
            row.slots |> List.mapi(fun i (tab,r) ->
                let first = edge
                edge <- if i=last then length
                        elif vertical then between (first,length) (r.bottom-row.origin.y)
                        else between (first,length) (r.right-row.origin.x)
                let shift = points.[tab].sub(centre r)
                let rect =
                    if vertical then Rectangle(shift.x,first+shift.y,image.width,edge-first)
                    else Rectangle(first+shift.x,shift.y,edge-first,image.height)
                tab,rect,shift)
            |> List.filter(fun (_,rect,_) -> rect.Width>0 && rect.Height>0)
        let area = pieces |> List.fold(fun area (_,rect,_) -> Rectangle.Union(area,rect)) (Rectangle(Point.Empty,image.size.Size))
        let result = Img(area.Size.Sz)
        try
            use g = result.graphics
            let behind,carried = pieces |> List.partition(fun (tab,_,_) -> row.original.ContainsKey tab)
            // Consecutive tabs often travel together. Draw their shared pixels once.
            let draw pieces =
                let rec run (rect:Rectangle) (shift:Pt) rest =
                    match rest with
                    | (_,(next:Rectangle),offset)::tail when shift=offset &&
                          (if vertical then rect.Bottom=next.Top else rect.Right=next.Left) ->
                        run (Rectangle.Union(rect,next)) shift tail
                    | _ ->
                        g.SetClip(Rectangle(rect.X-area.X,rect.Y-area.Y,rect.Width,rect.Height))
                        g.DrawImageUnscaled(image.bitmap,shift.x-area.X,shift.y-area.Y)
                        match rest with
                        | (_,next,offset)::tail -> run next offset tail
                        | [] -> ()
                match pieces with
                | (_,rect,shift)::rest -> run rect shift rest
                | [] -> ()
            draw behind
            draw carried
            result,row.origin.add(area.Location.Pt)
        with _ ->
            result.bitmap.Dispose()
            reraise()

/// The cues of a title bar drag, drawn over everything, the window carried included: per-pixel
/// layered, so what is not drawn is see-through, and the pointer passes through it.
type TitleBarDropOverlay() =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual)
    let surface = new LayeredSurface()
    override _.ShowWithoutActivation = true
    override _.CreateParams =
        let cp = base.CreateParams
        // No activation, no taskbar button, above everything, clicks through.
        cp.ExStyle <- cp.ExStyle ||| 0x08000000 ||| 0x80 ||| 0x08 ||| 0x20 ||| WindowsExtendedStyles.WS_EX_LAYERED
        cp

    member this.show(img:Img,at:Pt) =
        surface.Render img.bitmap
        if not this.Visible then
            this.Bounds <- Rect(at,img.size).Rectangle
            this.Show()
        surface.Update(this.Handle,at.Point,255uy)

    member this.clear() = if this.Visible then this.Hide()

    override this.Dispose(disposing) =
        if disposing then surface.Dispose()
        base.Dispose(disposing)

/// A window carried by its own title bar, from the system's move start to its end, on the main
/// thread: every group's tabs come out for it, each group hands over how it stands, and from
/// then on the aim is worked out here from that, the pointer and the windows under it, with no
/// call into a group while the window moves. The cues follow the aim; `finish` says what the
/// release does. `own`: the window's own group, which says what its tabs show. `whole`: the
/// window is the shown one of a group of several, which moves with it and joins whole. `mode`:
/// the setting's value, "Always", "Shift" or "Ctrl". `size`: the frame's size as the move began,
/// for a window that was not maximized: a size that changes makes it a resize, which drops
/// nothing. `post` runs on the main thread's next turn.
type TitleBarDrag(hwnd:IntPtr, strips:ITitleBarDropTarget list, ownStrip:IntPtr, own:ITitleBarDropTarget option, whole:bool, mode:string, size:Sz option, post:(unit -> unit) -> unit) =
    let clock = Diagnostics.Stopwatch.StartNew()
    let targets = Collections.Generic.Dictionary<IntPtr,TitleBarTarget * Rect option * ITitleBarDropTarget>()
    let remember (t:TitleBarTarget) source = targets.[t.strip] <- (t,TitleBarDrop.tabBounds t,source)
    /// Each target's row drawn with the tabs brought in a gap, by group and gap.
    let pictures = Collections.Generic.Dictionary<IntPtr * int,TitleBarRow>()
    let recent = ResizeArray<IntPtr * int>()
    let asked = Collections.Generic.HashSet<IntPtr * int>()
    let failed = Collections.Generic.HashSet<IntPtr * int>()
    let ownProcess = Diagnostics.Process.GetCurrentProcess().Id
    let mutable revealed = false
    let mutable finished = false
    let mutable aim = OffTarget
    let mutable shown : (IntPtr * int) option = None
    let mutable painted = Map.empty<Tab,Pt>
    let mutable drawFrame = ignore<float>
    let animation = new Timer(Interval=15)
    let motion = Diagnostics.Stopwatch()
    let mutable landing : int64 option = None
    let mutable covered : IntPtr option = None
    let mutable releasePoint : Pt option = None
    let mutable joined = false
    let closedEvent = Event<unit>()
    /// The window's own row is hidden while its tabs show in the row aimed at.
    let mutable ownHidden = false
    /// The middle of the window's own tab from its frame's top left, as its group reports it.
    let mutable tabMiddle : TitleBarGrip option = None
    let mutable buttonUpSince : int64 option = None
    /// The tabs the window brings, with what they show: its own, or its whole group's.
    let mutable brought : (Tab * TabInfo) list = []
    /// Icons read here for a window in no group, given back as the drag ends.
    let mutable ownedIcons : Icon list = []
    let timer = new Timer(Interval=30)
    let overlay = lazy(new TitleBarDropOverlay())

    let held() =
        match mode with
        | "Shift" -> WinUserApi.GetAsyncKeyState(VirtualKeyCodes.VK_SHIFT)<0s
        | "Ctrl" -> WinUserApi.GetAsyncKeyState(VirtualKeyCodes.VK_CONTROL)<0s
        | _ -> true

    /// A group out of sight, on another desktop or minimized, is no target.
    let inSight (t:TitleBarTarget) =
        WinUserApi.IsWindow t.shown && WinUserApi.IsWindowVisible t.shown && not(WinUserApi.IsIconic t.shown) && not(WindowCloaking.IsCloaked t.shown)

    let reveal show =
        if show<>revealed then
            revealed <- show
            for strip in strips do
                let report (t:TitleBarTarget) =
                    post(fun () ->
                        if not finished && t.strip<>ownStrip && inSight t then
                            remember t strip)
                try strip.titleBarDrag(show,report) with _ -> ()

    /// The group whose tabs or window are first under the point, past the window carried and
    /// WindowTabs' own helper windows; None where another window covers the point.
    let hitAt (windows:IntPtr[]) (pt:Pt) =
        let skip = [hwnd;ownStrip] @ (if overlay.IsValueCreated then [overlay.Value.Handle] else [])
        let byMember h = targets.Values |> Seq.tryPick(fun (t,_,_) -> if List.contains h t.windows then Some t else None)
        let rec walk i =
            if i>=windows.Length then None
            else
                let h = windows.[i]
                if List.contains h skip || (whole && List.exists (fun (tab,_) -> tab=Tab h) brought) ||
                   not(WinUserApi.IsWindowVisible h) || WinUserApi.IsIconic h || WindowCloaking.IsCloaked h then walk (i+1)
                elif not((Win32Helper.GetVisibleWindowRectangle h).Rect.containsPoint pt) then walk (i+1)
                else
                    match targets.TryGetValue h with
                    | true,(t,_,_) -> Some t
                    | _ when Win32Helper.GetWindowProcessId(h)=ownProcess || TitleBarDrag.clickThrough h -> walk (i+1)
                    | _ -> byMember h
        walk 0

    let metricsAt (pt:Pt) =
        let dpi = Dpi.forPoint pt.x pt.y
        TitleBarDrop.metrics (Dpi.scaleAt dpi) DragRouting.stripMargin

    let monitorAt (pt:Pt) =
        match Mon.fromPoint pt with
        | Some monitor -> monitor.displayRect
        | None -> Rect(Pt(Int32.MinValue/2,Int32.MinValue/2),Sz(Int32.MaxValue,Int32.MaxValue))

    /// Where the window's own tab is now, carried along on its frame; the pointer for a window
    /// whose tab's place is not known.
    let tabAt (pt:Pt) =
        match tabMiddle with
        | Some grip ->
            let rect = (Win32Helper.GetVisibleWindowRectangle hwnd).Rect
            grip.middle.add(if grip.fromBottom then rect.BL else rect.TL)
        | None -> pt

    let aimAt (pt:Pt) =
        let tab = tabAt pt
        let metrics = metricsAt tab
        let span =
            match tabMiddle with
            | Some grip -> grip.span.move(tab.x,tab.y)
            | None -> Rect(tab,Sz(1,1))
        let rows = targets.Values |> Seq.map(fun (t,bounds,_) -> t,bounds)
        let windows = lazy(Win32Helper.GetWindowsInZOrder())
        TitleBarDrop.aim metrics (monitorAt pt) pt tab span rows (fun p -> hitAt windows.Value p)

    let mutable self : TitleBarDrag option = None

    /// Keep four full-size rows across all targets. A late reply must never
    /// evict the frame still being animated while the next gap is drawn.
    let cachePicture key picture =
        if recent.Count=4 then
            let oldest = if Some recent.[0]=shown then 1 else 0
            let expired = recent.[oldest]
            recent.RemoveAt oldest
            pictures.[expired].image.bitmap.Dispose()
            pictures.Remove expired |> ignore
            asked.Remove expired |> ignore
        pictures.Add(key,picture)
        recent.Add key

    /// The target draws each gap on demand, including gaps evicted since the last visit.
    let askPicture strip index =
        match targets.TryGetValue strip with
        | true,(_,_,source) when not brought.IsEmpty && asked.Add((strip,index)) ->
            source.rowImage(brought,index,hwnd,fun row ->
                post(fun () ->
                    match self with
                    | Some drag -> drag.picture(strip,index,row)
                    | None -> row.image.bitmap.Dispose()))
        | _ -> ()

    let uncover ready =
        covered |> Option.iter(fun strip ->
            covered <- None
            let _,_,target = targets.[strip]
            try target.coverRow(false,ready) with _ -> ready())

    let showCue() =
        let next =
            match aim with
            | OffTarget -> None
            | OnBar(strip,index) when failed.Contains((strip,index)) -> None
            | OnBar(strip,index) when pictures.ContainsKey((strip,index)) -> Some(strip,index)
            | OnBar(strip,_) -> shown |> Option.filter(fun (current,_) -> current=strip)
        if next<>shown then
            animation.Stop()
            drawFrame <- ignore
            if Option.map fst next<>Option.map fst shown then
                uncover ignore
                painted <- Map.empty
            shown <- next
            match next with
            | None -> if overlay.IsValueCreated then overlay.Value.clear()
            | Some((strip,_) as key) ->
                let row = pictures.[key]
                recent.Remove key |> ignore
                recent.Add key
                if TabReveal.enabled() then
                    let grip = releasePoint |> Option.defaultWith(fun () -> tabAt Cursor.Position.Pt)
                    let positions = TitleBarMotion.positions row (Tab hwnd) grip painted
                    drawFrame <- fun progress ->
                        painted <- positions progress
                        if progress>=1.0 then
                            animation.Stop()
                            overlay.Value.show(row.image,row.origin)
                        else
                            let image,at = TitleBarMotion.frame row painted
                            try overlay.Value.show(image,at)
                            finally image.bitmap.Dispose()
                    motion.Restart()
                    drawFrame 0.0
                    animation.Start()
                else overlay.Value.show(row.image,row.origin)
                if covered.IsNone then
                    let _,_,target = targets.[strip]
                    covered <- Some strip
                    try target.coverRow(true,ignore) with _ -> ()
            if next.IsSome<>ownHidden then
                ownHidden <- next.IsSome
                own |> Option.iter(fun group -> try group.shownElsewhere ownHidden with _ -> ())

    /// Click-through windows cover nothing: while a window moves, Windows 11 lays its snap bar's
    /// host, invisible, over the top of the screen.
    static member clickThrough(h:IntPtr) =
        (WinUserApi.GetWindowLong(h,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x20L)<>0L

    member this.hwnd = hwnd

    member private this.tick() =
        if landing.IsSome then
            if clock.ElapsedMilliseconds-landing.Value>=500L then this.cancel()
            elif joined && not animation.Enabled && shown |> Option.exists(fun (strip,index) -> aim=OnBar(strip,index)) then
                // Keep the final frame above the target until its own row is painted.
                uncover (fun () -> post this.cancel)
        elif not finished then
            let pt = Cursor.Position.Pt
            let show = held()
            reveal show
            // A move whose end never came: the button has been up a while.
            if WinUserApi.GetAsyncKeyState(VirtualKeyCodes.VK_LBUTTON)<0s then buttonUpSince <- None
            elif buttonUpSince.IsNone then buttonUpSince <- Some clock.ElapsedMilliseconds
            let resized = size |> Option.exists(fun size -> (Win32Helper.GetVisibleWindowRectangle hwnd).Size.Sz<>size)
            match buttonUpSince with
            | Some since when clock.ElapsedMilliseconds-since>500L -> this.cancel()
            | _ when resized -> this.cancel()
            | _ ->
                aim <- if show then aimAt pt else OffTarget
                match aim with
                | OnBar(strip,index) -> askPicture strip index
                | _ -> ()
                showCue()

    member this.start() =
        self <- Some this
        timer.Tick.Add(fun _ -> this.tick())
        animation.Tick.Add(fun _ -> drawFrame (min 1.0 (motion.Elapsed.TotalMilliseconds / 180.0)))
        reveal (held())
        match own with
        | Some group ->
            try
                group.tabInfos(whole,hwnd,fun (infos,middle) ->
                    post(fun () ->
                        match self with
                        | Some drag -> drag.tabs(infos,middle)
                        | None -> ()))
            with _ -> ()
        | None ->
            // A window in no group shows its title and icon as a tab of its own would.
            let window = OS().windowFromHwnd(hwnd)
            let copy kind = try Some(window.copyIcon kind) with _ -> None
            let small,big = copy IconTypeCodes.ICON_SMALL,copy IconTypeCodes.ICON_BIG
            ownedIcons <- List.choose id [small;big]
            let orDefault = Option.defaultValue SystemIcons.Application
            brought <- [Tab hwnd,{ text=window.text; iconSmall=orDefault small; iconBig=orDefault big
                                   cachedPreview=(fun _ -> Img(Sz(1,1)))
                                   preview=(fun () -> Img(Sz(1,1))); isRenamed=false; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail = None; isPinned=false }]
        timer.Start()

    /// The tabs the window brings arrived from its group.
    member this.tabs(infos:(Tab * TabInfo) list, middle:TitleBarGrip option) =
        if not finished then
            brought <- infos
            tabMiddle <- middle

    /// A row arrived from its group, drawn with the tabs brought in gap `index`, with the group's
    /// own tabs' places as it stands: the aim follows those from now on.
    member this.picture(strip:IntPtr, index:int, picture:TitleBarRow) =
        if finished || pictures.ContainsKey((strip,index)) then picture.image.bitmap.Dispose()
        elif picture.image.width<=1 || picture.image.height<=1 ||
             not (List.exists (fun (tab,_) -> tab=Tab hwnd) picture.slots) then
            // A failed render returns a single transparent pixel. Keep both real rows visible.
            picture.image.bitmap.Dispose()
            failed.Add((strip,index)) |> ignore
            if aim=OnBar(strip,index) then
                if landing.IsSome then this.cancel() else showCue()
        else
            cachePicture (strip,index) picture
            match targets.TryGetValue strip with
            | true,(t,_,source) ->
                let tabs = picture.slots |> List.choose(fun (tab,_) -> picture.original.TryFind tab)
                remember { t with tabs=tabs } source
            | _ -> ()
            if aim=OnBar(strip,index) then showCue()

    member private this.close() =
        finished <- true
        self <- None
        timer.Stop()
        timer.Dispose()
        aim <- OffTarget
        showCue()
        animation.Dispose()
        reveal false
        closedEvent.Trigger()
        // Disposed on the next turn, not inside the move's own end.
        post(fun () ->
            if overlay.IsValueCreated then overlay.Value.Dispose()
            for row in pictures.Values do row.image.bitmap.Dispose()
            pictures.Clear()
            recent.Clear()
            brought <- []
            for icon in ownedIcons do icon.Dispose()
            ownedIcons <- [])

    member this.cancel() = if not finished then this.close()
    member _.closed = closedEvent.Publish

    /// Let the cached row cover the individual arrivals until the destination
    /// has its final order. A vanished group cannot keep the preview alive.
    member _.holdForJoin(strip,index) =
        if not finished && asked.Contains((strip,index)) && not (failed.Contains((strip,index))) then
            landing <- Some clock.ElapsedMilliseconds
            fun () -> post(fun () -> joined <- true)
        else ignore

    member this.release() = if landing.IsNone then this.cancel()

    /// The group whose tabs letting go at `pt` joins, with the gap; None when it joins nothing.
    member this.finish(pt:Pt) =
        if finished then None
        else
            aim <- if held() then aimAt pt else OffTarget
            releasePoint <- Some(tabAt pt)
            showCue()
            match aim with
            | OnBar(strip,index) ->
                askPicture strip index
                match targets.TryGetValue strip with
                | true,(t,_,_) -> Some(index,t)
                | _ -> None
            | OffTarget -> None
