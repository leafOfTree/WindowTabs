namespace Bemo
open System
open System.Collections.Generic
open System.Diagnostics
open System.Threading
open System.Windows.Forms

type private PlacementEntry<'a>(hwnd:IntPtr) =
    member _.hwnd = hwnd
    member val owner : obj option = None with get,set
    member val version = 0L with get,set
    member val pending : 'a option = None with get,set
    member val current : 'a option = None with get,set
    member val currentVersion = 0L with get,set
    member val running = false with get,set
    member val node : LinkedListNode<PlacementEntry<'a>> option = None with get,set
    member this.queued = this.node.IsSome

/// Shared across groups so a transferred HWND cannot receive concurrent placements.
/// Native calls in progress cannot be cancelled; queued work and subsequent calls can.
type WindowPlacementQueue<'a>(apply:IntPtr -> 'a -> (unit -> bool) -> unit, ?workerLimit:int, ?threadOf:'a -> int) =
    let gate = obj()
    let entries = Dictionary<IntPtr,PlacementEntry<'a>>()
    let ready = LinkedList<PlacementEntry<'a>>()
    let limit = max 1 (defaultArg workerLimit 4)
    let threadOf = defaultArg threadOf (fun _ -> 0)
    let busyThreads = HashSet<int>()
    let batchTicks = Stopwatch.Frequency * 20L / 1000L
    let mutable workers = 0
    let idle = Event<obj>()
    let owns owner (entry:PlacementEntry<'a>) = entry.owner |> Option.exists(fun value -> obj.ReferenceEquals(value,owner))
    let ownerIsIdle owner = entries.Values |> Seq.forall(fun entry -> not(owns owner entry) || (not entry.running && entry.pending.IsNone))
    let notifyIdle owner =
        owner |> Option.iter(fun value ->
            try idle.Trigger value with error -> Trace.TraceWarning("Placement completion notification failed: {0}",error.Message))
    let dequeue (entry:PlacementEntry<'a>) =
        entry.node |> Option.iter(fun node -> ready.Remove(node))
        entry.node <- None
    let enqueue (entry:PlacementEntry<'a>) =
        if not entry.running && not entry.queued && entry.pending.IsSome then
            entry.node <- Some(ready.AddLast(entry))
    // Word can own a whole group on one UI thread. Leave its waiting windows
    // queued and replaceable while other applications continue in parallel.
    let takeNext() =
        let mutable job = None
        let mutable node = ready.First
        while job.IsNone && not(isNull node) do
            let entry = node.Value
            node <- node.Next
            let value = entry.pending.Value
            let tid = threadOf value
            if tid=0 || busyThreads.Add(tid) then
                dequeue entry
                entry.pending <- None
                entry.running <- true
                entry.current <- Some value
                entry.currentVersion <- entry.version
                job <- Some(entry,value,entry.version,tid)
        if job.IsNone then workers <- workers-1
        job
    let rec run previous deadline =
        match lock gate takeNext with
        | None -> ()
        | Some(entry,value,version,tid) ->
            let deadline = if previous=tid then deadline else Stopwatch.GetTimestamp()+batchTicks
            let valid() = lock gate (fun () -> entry.owner.IsSome && entry.version=version)
            try
                if valid() then apply entry.hwnd value valid
            with error -> Trace.TraceWarning("Follower placement failed: {0}",error.Message)
            let completed,pause = lock gate (fun () ->
                entry.running <- false
                entry.current <- None
                enqueue entry
                if entry.owner.IsNone then entries.Remove(entry.hwnd) |> ignore
                // A continuous stream of synchronous calls can starve input.
                // Yield between documents, never for a lone window being dragged.
                let pause =
                    tid<>0 && Stopwatch.GetTimestamp()>=deadline &&
                    ready |> Seq.exists(fun next -> next.hwnd<>entry.hwnd && threadOf next.pending.Value=tid)
                if tid<>0 && not pause then busyThreads.Remove(tid) |> ignore
                entry.owner |> Option.filter ownerIsIdle,pause)
            if pause then
                PlacementDelay.Schedule(3,fun () -> lock gate (fun () ->
                    busyThreads.Remove(tid) |> ignore
                    start()))
            notifyIdle completed
            run (if pause then 0 else tid) deadline
    and start() =
        if workers<limit && ready.Count>0 then
            workers <- workers+1
            ThreadPool.QueueUserWorkItem(WaitCallback(fun _ -> run 0 0L)) |> ignore
    let replacePending (entry:PlacementEntry<'a>) value =
        entry.version <- entry.version+1L
        entry.pending <- Some value
        enqueue entry
        if entry.queued && not(busyThreads.Contains(threadOf value)) then start()
    member _.Idle = idle.Publish
    member _.claim(owner,hwnd) =
      let completed = lock gate (fun () ->
        let entry =
            match entries.TryGetValue(hwnd) with
            | true,entry -> entry
            | _ -> let entry = PlacementEntry<'a>(hwnd) in entries.Add(hwnd,entry); entry
        let previous = entry.owner |> Option.filter(fun value -> not(ownerIsIdle value))
        entry.version <- entry.version+1L
        dequeue entry
        entry.owner <- Some owner
        entry.pending <- None
        previous |> Option.filter(fun value -> not(obj.ReferenceEquals(value,owner)) && ownerIsIdle value))
      notifyIdle completed
    member _.submit(owner,hwnd,value) = lock gate (fun () ->
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry -> replacePending entry value
        | _ -> ())
    /// Retarget queued or running work without dropping its requested geometry.
    member _.mapPending(owner,hwnd,change:'a -> 'a option) = lock gate (fun () ->
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry ->
            let latest =
                if entry.pending.IsSome then entry.pending
                elif entry.currentVersion=entry.version then entry.current
                else None
            match latest |> Option.bind change with
            | Some value -> replacePending entry value
            | None -> ()
        | _ -> ())
    member _.cancel(owner,hwnd,?whenValue:'a -> bool) =
      let completed = lock gate (fun () ->
        let wasIdle = ownerIsIdle owner
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry ->
            let latest = if entry.pending.IsSome then entry.pending else entry.current
            if latest |> Option.exists(defaultArg whenValue (fun _ -> true)) then
                entry.version <- entry.version+1L
                entry.pending <- None
                dequeue entry
        | _ -> ()
        if not wasIdle && ownerIsIdle owner then Some owner else None)
      notifyIdle completed
    member _.release(owner,hwnd) =
      let completed = lock gate (fun () ->
        let wasIdle = ownerIsIdle owner
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry ->
            entry.version <- entry.version+1L
            entry.owner <- None
            entry.pending <- None
            dequeue entry
            if not entry.running then entries.Remove(hwnd) |> ignore
        | _ -> ()
        if not wasIdle && ownerIsIdle owner then Some owner else None)
      notifyIdle completed
    member _.isIdle(owner) = lock gate (fun () -> ownerIsIdle owner)
    member _.ownsWindow(owner,hwnd) = lock gate (fun () ->
        match entries.TryGetValue(hwnd) with
        | true,entry -> owns owner entry
        | _ -> false)
    member _.isWindowIdle(owner,hwnd) = lock gate (fun () ->
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry -> not entry.running && entry.pending.IsNone
        | _ -> true)
    member _.isWindowBusyWith(owner,hwnd,predicate) = lock gate (fun () ->
        match entries.TryGetValue(hwnd) with
        | true,entry when owns owner entry -> [entry.pending;entry.current] |> List.exists(Option.exists predicate)
        | _ -> false)
    member _.retainedCount = lock gate (fun () -> entries.Count)

type FollowerPlacementRequest =
    /// The source's window bounds and placement, the window to stay below, and the source's
    /// visible frame when the follower should match that rather than the window bounds.
    | AlignWindow of Rect * OSWindowPlacement * IntPtr option * Rect option
    /// A window restored without activation can still rise above the tab that asked for it;
    /// the handle it should stay below goes with the request.
    | SetMinimized of bool * IntPtr option
    | HideForMove
    | PrepareMinimizeAnchor
    /// Only the stacking: directly below the given window, as a split's other pane goes below the tabs.
    | StackBelow of IntPtr

type ProxyRestoreMode =
    | SingleClick
    | MaybeBulkRestore
    | BulkRestore

type ShowDesktopMode =
    | Idle
    | BulkMinimizing of until:int64
    | ShowingDesktop
    | BulkRestoring of until:int64

/// Coordinates Win+D / Win+M / Win+Shift+M and multi-proxy taskbar bursts across all group STAs
/// so bulk minimize/restore runs asynchronously without competing focus grabs, flashes or lost order.
type ShowDesktopState(?now:unit -> int64, ?isShellDesktop:IntPtr -> bool, ?isIconic:IntPtr -> bool, ?isWindow:IntPtr -> bool, ?isDesktopSurface:IntPtr -> bool) =
    let watch = Stopwatch.StartNew()
    let clock = defaultArg now (fun () -> watch.ElapsedMilliseconds)
    let isShellDesktop = defaultArg isShellDesktop (fun hwnd ->
        if hwnd = IntPtr.Zero then true
        else
            let cls = try Win32Helper.GetClassName(hwnd) with _ -> ""
            cls = "Progman" || cls = "WorkerW" || cls = "Shell_TrayWnd" || cls = "Shell_SecondaryTrayWnd")
    let isDesktopSurface = defaultArg isDesktopSurface (fun hwnd ->
        if hwnd = IntPtr.Zero then false
        else
            let cls = try Win32Helper.GetClassName(hwnd) with _ -> ""
            cls = "Progman" || cls = "WorkerW")
    let isIconic = defaultArg isIconic WinUserApi.IsIconic
    let isWindow = defaultArg isWindow WinUserApi.IsWindow
    let gate = obj()
    let mutable mode = Idle
    let mutable mru : IntPtr list = []
    let mutable savedForeground = IntPtr.Zero
    let mutable savedOrder : IntPtr list = []
    let mutable recentProxyMinimizes : (IntPtr * int64) list = []
    let mutable recentProxyRestores : (IntPtr * int64) list = []
    let mutable suppressFlashUntil = 0L
    let mutable restoreNotified = false
    let bulkRestoreStartedEvent = Event<unit>()

    let clearSaved() =
        savedForeground <- IntPtr.Zero
        savedOrder <- []

    let advance t =
        match mode with
        | BulkMinimizing until when t >= until -> mode <- ShowingDesktop
        | BulkRestoring until when t >= until ->
            mode <- Idle
            restoreNotified <- false
            clearSaved()
        | _ -> ()

    let trimBurst t entries =
        entries |> List.filter(fun (_, at) -> t - at < 200L)

    let addProxy t proxyHwnd entries =
        let active = trimBurst t entries
        if proxyHwnd = IntPtr.Zero then active
        else (proxyHwnd, t) :: (active |> List.filter(fun (h, _) -> h <> proxyHwnd))

    let snapshotLocked foreground =
        let validCandidate h = h <> IntPtr.Zero && isWindow h && not (isShellDesktop h) && not (isIconic h)
        let alive = mru |> List.filter validCandidate
        let fg =
            if validCandidate foreground then foreground
            else alive |> List.tryHead |> Option.defaultValue IntPtr.Zero
        savedForeground <- fg
        savedOrder <-
            if fg = IntPtr.Zero then alive
            else fg :: (alive |> List.filter((<>) fg))

    let beginBulkMinimize t foreground =
        if savedForeground = IntPtr.Zero then snapshotLocked foreground
        recentProxyRestores <- []
        mode <- BulkMinimizing (t + 600L)
        suppressFlashUntil <- max suppressFlashUntil (t + 1200L)
        restoreNotified <- false

    let beginBulkRestore t durationMs =
        recentProxyMinimizes <- []
        mode <- BulkRestoring (t + durationMs)
        suppressFlashUntil <- max suppressFlashUntil (t + 1500L)
        if not restoreNotified then
            restoreNotified <- true
            true
        else false

    member _.bulkRestoreStarted = bulkRestoreStartedEvent.Publish

    member _.observeForeground(hwnd:IntPtr) =
        lock gate (fun () ->
            let t = clock()
            advance t
            if hwnd <> IntPtr.Zero && isWindow hwnd && not (isShellDesktop hwnd) && not (isIconic hwnd) then
                match mode with
                | Idle ->
                    mru <- (hwnd :: (mru |> List.filter((<>) hwnd))) |> List.truncate 64
                | ShowingDesktop ->
                    mode <- Idle
                    restoreNotified <- false
                    clearSaved()
                    mru <- (hwnd :: (mru |> List.filter((<>) hwnd))) |> List.truncate 64
                | _ -> ())

    member _.notifyWinD(foreground:IntPtr) =
        let fire = lock gate (fun () ->
            let t = clock()
            advance t
            recentProxyMinimizes <- []
            recentProxyRestores <- []
            match mode with
            | ShowingDesktop
            | BulkMinimizing _ ->
                beginBulkRestore t 600L
            | BulkRestoring _ ->
                beginBulkMinimize t foreground
                false
            | _ when isShellDesktop foreground && savedForeground <> IntPtr.Zero ->
                beginBulkRestore t 600L
            | _ ->
                snapshotLocked foreground
                beginBulkMinimize t foreground
                false)
        if fire then bulkRestoreStartedEvent.Trigger()

    member _.notifyWinM(foreground:IntPtr) =
        lock gate (fun () ->
            let t = clock()
            advance t
            recentProxyMinimizes <- []
            recentProxyRestores <- []
            snapshotLocked foreground
            beginBulkMinimize t foreground)

    member _.notifyWinShiftM() =
        let fire = lock gate (fun () ->
            let t = clock()
            advance t
            recentProxyMinimizes <- []
            recentProxyRestores <- []
            beginBulkRestore t 600L)
        if fire then bulkRestoreStartedEvent.Trigger()

    member _.observeProxyCommand(proxyHwnd:IntPtr, minimized:bool, foreground:IntPtr) =
        let result, fire = lock gate (fun () ->
            let t = clock()
            advance t
            if minimized then
                recentProxyMinimizes <- addProxy t proxyHwnd recentProxyMinimizes
                let wasRestoring = match mode with BulkRestoring _ -> true | _ -> false
                if recentProxyMinimizes.Length >= 2 || (foreground <> IntPtr.Zero && isShellDesktop foreground) || wasRestoring then
                    beginBulkMinimize t foreground
                SingleClick, false
            else
                recentProxyRestores <- addProxy t proxyHwnd recentProxyRestores
                match mode with
                | BulkRestoring _ ->
                    let notify = beginBulkRestore t 600L
                    BulkRestore, notify
                | _ when recentProxyRestores.Length >= 2 ->
                    let notify = beginBulkRestore t 600L
                    BulkRestore, notify
                | ShowingDesktop
                | BulkMinimizing _ -> MaybeBulkRestore, false
                | _ when isDesktopSurface foreground -> MaybeBulkRestore, false
                | _ -> SingleClick, false)
        if fire then bulkRestoreStartedEvent.Trigger()
        result

    member _.notifyUserActivated(?restoreOnly:bool) =
        lock gate (fun () ->
            let t = clock()
            advance t
            match mode with
            // Keep treating Explorer retries as restores, but relinquish order and focus.
            | BulkRestoring _ -> clearSaved()
            | ShowingDesktop when not (defaultArg restoreOnly false) ->
                mode <- Idle
                restoreNotified <- false
                clearSaved()
            | _ -> ())

    member _.isBulkMinimizing() =
        lock gate (fun () ->
            advance (clock())
            match mode with BulkMinimizing _ -> true | _ -> false)

    member _.isBulkRestoring(?foreground:IntPtr) =
        lock gate (fun () ->
            advance (clock())
            match mode with
            | BulkRestoring _ -> foreground |> Option.forall ((=) savedForeground)
            | _ -> false)

    member _.isBulkTransition() =
        lock gate (fun () ->
            advance (clock())
            match mode with BulkMinimizing _ | BulkRestoring _ -> true | _ -> false)

    member _.shouldSuppressFlash() =
        lock gate (fun () ->
            let t = clock()
            advance t
            t < suppressFlashUntil)

    member _.savedRestoreSnapshot() =
        lock gate (fun () ->
            advance (clock())
            savedForeground, savedOrder)

    member _.reset() =
        lock gate (fun () ->
            mode <- Idle
            mru <- []
            clearSaved()
            recentProxyMinimizes <- []
            recentProxyRestores <- []
            suppressFlashUntil <- 0L
            restoreNotified <- false)

module ShowDesktopCoordinator =
    let private state = ShowDesktopState()
    let bulkRestoreStarted = state.bulkRestoreStarted
    let observeForeground hwnd = state.observeForeground hwnd
    let notifyWinD foreground = state.notifyWinD foreground
    let notifyWinM foreground = state.notifyWinM foreground
    let notifyWinShiftM() = state.notifyWinShiftM()
    let observeProxyCommand(proxyHwnd, minimized, foreground) = state.observeProxyCommand(proxyHwnd, minimized, foreground)
    let notifyUserActivated() = state.notifyUserActivated()
    let interruptRestore() = state.notifyUserActivated(restoreOnly=true)
    let isBulkMinimizing() = state.isBulkMinimizing()
    let isBulkRestoring() = state.isBulkRestoring()
    let restoringForeground hwnd = state.isBulkRestoring(foreground=hwnd)
    let isBulkTransition() = state.isBulkTransition()
    let shouldSuppressFlash() = state.shouldSuppressFlash()
    let savedRestoreSnapshot() = state.savedRestoreSnapshot()
    let reset() = state.reset()

    /// Keep HWND_TOP operations serial across input queues. A slow owner must
    /// not hold up the desktop STA or finish an obsolete restore.
    let restoreOrder current windows complete =
        let identity hwnd =
            let mutable pid = 0
            let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
            pid,tid
        let targets = List.rev windows |> List.map(fun h -> h,identity h)
        ThreadHelper.queueBackground(fun () ->
            for h,((pid,tid) as expected) in targets do
                if pid<>0 && tid<>0 && current() && identity h=expected &&
                   WinUserApi.IsWindowVisible h && not (WinUserApi.IsIconic h || WindowCloaking.IsCloaked h) then
                    WinUserApi.SetWindowPos(h,WindowHandleTypes.HWND_TOP,0,0,0,0,
                        SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            complete())

module FollowerPlacement =
    let private identity hwnd =
        let mutable pid = 0
        let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,tid

    /// A superseded placement can leave a follower at the correct size but above its source.
    let private isAbove hwnd source =
        let mutable above = false
        WinUserApi.EnumWindows(WNDENUMPROC(fun window _ ->
            above <- window=hwnd
            not above && window<>source),IntPtr.Zero) |> ignore
        above

    /// A follower can briefly rise over the source during a native maximize or restore.
    /// Keep it out of the source's occlusion calculation until its stacking is restored.
    let private excludeFromOcclusion (window:Window) expected =
        let index = WindowLongFieldOffset.GWL_EXSTYLE
        let flag = int64 WindowsExtendedStyles.WS_EX_TRANSPARENT
        let style = window.styleEx.ToInt64()
        if style &&& flag<>0L then null else
        WinUserApi.SetWindowLong(window.hwnd,index,IntPtr(style ||| flag)) |> ignore
        { new IDisposable with
            member _.Dispose() =
                if identity window.hwnd=expected then
                    let current = window.styleEx.ToInt64()
                    if current &&& flag<>0L then
                        WinUserApi.SetWindowLong(window.hwnd,index,IntPtr(current &&& ~~~flag)) |> ignore }

    /// DWM can still report a pre-restore frame outside either window.
    let frameTarget (bounds:Rect) (frame:Rect) (own:Rect) (seen:Rect) =
        if frame.isEmpty || not (bounds.Rectangle.Contains frame.Rectangle) ||
           seen.isEmpty || not (own.Rectangle.Contains seen.Rectangle) then bounds
        elif seen=frame then own
        else
            let left,top = seen.x-own.x,seen.y-own.y
            Rect(Pt(frame.x-left,frame.y-top),Sz(frame.width+own.width-seen.width,frame.height+own.height-seen.height))

    let private apply hwnd (expected,request) current =
        let valid() = current() && identity hwnd=expected && WinUserApi.IsWindow(hwnd)
        if valid() then
            let window = OS().windowFromHwnd(hwnd)
            match request with
            | PrepareMinimizeAnchor -> window.prepareMinimizeAnchor(valid)
            | HideForMove -> if valid() && not window.isMinimized then window.hideOffScreen(None)
            | StackBelow top ->
                if valid() && not window.isMinimized && WinUserApi.IsWindow(top) && window.prevZorder.hwnd<>top then
                    window.insertAfter(top)
            | SetMinimized(minimized,below) ->
                if window.isMinimized<>minimized && valid() then
                    let bulkMin = minimized && ShowDesktopCoordinator.isBulkMinimizing()
                    let bulkRestore = not minimized && ShowDesktopCoordinator.isBulkRestoring()
                    if minimized && not bulkMin then window.prepareMinimizeAnchor(valid)
                    if valid() then window.showWindow(if minimized then ShowWindowCommands.SW_SHOWMINNOACTIVE else ShowWindowCommands.SW_SHOWNOACTIVATE)
                    if not bulkRestore then
                        below |> Option.iter(fun top -> if valid() && WinUserApi.IsWindow(top) then window.insertAfter(top))
                    if not minimized && valid() && not window.isMinimized then
                        window.realignCompositionChild() |> ignore
            | AlignWindow(bounds,wp,below,visible) ->
                let actual = window.placement
                let fixedSize = IndependentWindowParking.fixedSize window
                let wp =
                    if not fixedSize then wp else
                    { wp with showCmd=ShowWindowCommands.SW_SHOWNORMAL
                              rcNormalPosition=Rect(wp.rcNormalPosition.location,actual.rcNormalPosition.size) }
                let previous = below |> Option.defaultWith(fun () -> window.prevZorder.hwnd)
                use occlusion =
                    match actual.showCmd,wp.showCmd with
                    | ShowWindowCommands.SW_SHOWNORMAL,ShowWindowCommands.SW_SHOWMAXIMIZED
                    | ShowWindowCommands.SW_SHOWMAXIMIZED,ShowWindowCommands.SW_SHOWNORMAL
                        when below.IsSome && window.parent.pid.isCurrentProcess && valid() -> excludeFromOcclusion window expected
                    | _ -> null
                let mutable positioned = false
                // Apps draw invisible resize borders of different widths (new Outlook 10px, most
                // 7px at 125%). Matching window bounds left the visible frames a few pixels apart,
                // so the tabs, which sit on the visible frame, shifted as the tabs were switched.
                // A restored follower takes the source's visible frame plus its own borders.
                let targetBounds own =
                    let rect =
                        match visible with
                        | Some frame when wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL ->
                            frameTarget bounds frame own window.visibleBounds
                        | _ -> bounds
                    if fixedSize then Rect(rect.location,actual.rcNormalPosition.size) else rect
                let move rect = if valid() then positioned <- true;window.move(rect)
                let withAnchor value = window.withMinimizeAnchor value
                let place value =
                    if valid() then
                        positioned <- true
                        window.setPlacement(value)
                // MoveWindow preserves the visible bounds of an Aero snapped window.
                if wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL && actual.showCmd=ShowWindowCommands.SW_SHOWNORMAL then
                    let own = window.bounds
                    let next = targetBounds own
                    if next<>own then
                        // Recheck a border-only correction after restore. Never send a
                        // MoveWindow for a rectangle the app has already reached.
                        if own=bounds then
                            let currentBounds = window.bounds
                            let confirmed = targetBounds currentBounds
                            if confirmed<>currentBounds && confirmed=next then move confirmed
                        else move next
                elif actual.showCmd=ShowWindowCommands.SW_SHOWMINIMIZED then
                    let minimized = {wp with showCmd=ShowWindowCommands.SW_SHOWMINIMIZED}
                    if actual<>minimized then place minimized
                elif wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL then
                    // Snapping keeps the old restore rectangle in WINDOWPLACEMENT.
                    // Restore without activation, then use the source's actual frame if it differs.
                    place (withAnchor {wp with showCmd=ShowWindowCommands.SW_SHOWNOACTIVATE})
                    let own = window.bounds
                    let next = targetBounds own
                    if next<>own then move next
                elif actual.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED && wp.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED then
                    // Maximized on the monitor its tab is on, a follower is in place; only its restore
                    // frame follows. Its rect, past the screen by its invisible frame, never matched the
                    // work area it was given, so every placement asked the app twice, to move and to
                    // maximize, for a window that stays where Windows keeps it.
                    if window.mon.IsSome && Screen.FromHandle(hwnd).DeviceName=Screen.FromRectangle(bounds.Rectangle).DeviceName then
                        if actual.rcNormalPosition<>wp.rcNormalPosition then place (withAnchor wp)
                    // Cross-monitor maximization requires moving before restoring placement.
                    else
                        let own = window.bounds
                        let next = targetBounds own
                        if actual<>wp || own<>next then
                            move next
                            place (withAnchor wp)
                elif wp.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED && actual.showCmd=ShowWindowCommands.SW_SHOWNORMAL &&
                     Screen.FromHandle(hwnd).DeviceName=Screen.FromRectangle(bounds.Rectangle).DeviceName then
                    // A window joining a maximized group: given the group's restore frame with the
                    // maximize, it was first shown that large, then maximized. Maximized where it is,
                    // it changes once; the restore frame then follows without moving it.
                    place (withAnchor {wp with rcNormalPosition=actual.rcNormalPosition})
                    if actual.rcNormalPosition<>wp.rcNormalPosition then place (withAnchor wp)
                elif actual<>wp then place (withAnchor wp)
                if valid() && window.needsMinimizeAnchor then positioned <- true
                window.prepareMinimizeAnchor(valid)
                // Restoring can move again after SetWindowPlacement. Correct stacking
                // after every native phase, using the source captured by the request. A window
                // already there is left alone: during a split's divider drag every step would
                // otherwise wait on the app twice, once for the size and once for the stacking.
                if valid() && not window.isMinimized && previous<>IntPtr.Zero && WinUserApi.IsWindow(previous) &&
                   window.prevZorder.hwnd<>previous && (positioned || (below.IsSome && isAbove hwnd previous)) && valid() then
                    window.insertAfter(previous)
                if valid() && not window.isMinimized then
                    window.realignCompositionChild() |> ignore

    /// Independent UI threads can change state together. Use the identity already
    /// captured in the request so scheduling never queries a window under the lock.
    let queue = WindowPlacementQueue(apply, workerLimit=(Environment.ProcessorCount |> min 16 |> max 4),
                                     threadOf=(fun ((_,tid),_) -> tid))
    let request hwnd bounds placement = identity hwnd,AlignWindow(bounds,placement,None,None)
    let alignBelowRequest hwnd bounds placement top = identity hwnd,AlignWindow(bounds,placement,Some top,None)
    /// As request and alignBelowRequest, matching the source's visible frame when restored.
    let alignFrameRequest hwnd bounds visible placement below = identity hwnd,AlignWindow(bounds,placement,below,Some visible)
    let minimizeRequest hwnd minimized = identity hwnd,SetMinimized(minimized,None)
    let restoreBelowRequest hwnd top = identity hwnd,SetMinimized(false,Some top)
    let hideRequest hwnd = identity hwnd,HideForMove
    let stackBelowRequest hwnd top = identity hwnd,StackBelow top
    let prepareMinimizeRequest hwnd = identity hwnd,PrepareMinimizeAnchor
    let isChangingMinimizeState owner hwnd =
        queue.isWindowBusyWith(owner,hwnd,fun (_,request) -> match request with SetMinimized _ -> true | _ -> false)
