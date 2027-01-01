namespace Bemo
open System
open System.Drawing
open System.Threading
open System.Windows.Forms

module AutoGroup =
    type Kind = Automatic | Detached | Manual

    /// Detached tabs arrive in most recently used order. Only a new window can join one.
    let pick allowManual (windowsOf:'g -> List2<IntPtr>) kindOf (processPath:IntPtr -> string) (desktopOf:IntPtr -> Guid option) (groups:List2<'g>) (hwnd:IntPtr) =
        let path = processPath hwnd
        let desktop = desktopOf hwnd
        let sameDesktop other =
            match desktop, desktopOf other with
            | Some a, Some b -> a = b
            | _ -> false
        let matching kind =
            groups.list |> Seq.filter(fun g ->
                kindOf g=kind && (windowsOf g).any(fun w -> AppIdentity.same (processPath w) path && sameDesktop w))
        match matching Automatic |> Seq.tryHead with
        | None when allowManual ->
            matching Detached |> Seq.tryHead
            |> Option.orElseWith(fun () -> matching Manual |> Seq.tryExactlyOne)
        | target -> target

    /// Two automatic groups of one program that have come to share a virtual desktop, as (the one
    /// kept, the one that joins it): the smaller joins the larger. A group whose program or desktop
    /// is unknown is left alone.
    let mergePair (size:'g -> int) (appOf:'g -> string option) (desktopOf:'g -> Guid option) (group:'g) (others:'g list) =
        match appOf group, desktopOf group with
        | Some app, Some desktop ->
            others |> List.tryFind(fun other -> appOf other=Some app && desktopOf other=Some desktop)
            |> Option.map(fun other -> if size other>=size group then other,group else group,other)
        | _ -> None

/// What the group's tab menu shows ticked, read on the group's thread for the palette: its tabs'
/// side and alignment, and its own auto-hide mode, None while it follows the setting.
/// `placed`: the tabs were dragged to a place of their own, so no alignment is theirs.
type GroupChoicesShown = {
    inheritDock:bool; inheritAlignment:bool
    inheritWidth:bool; inheritIcons:bool; inheritTaskbar:bool; columnWidth:int
    dock:TabDock; alignment:Bemo.TabAlignment; placed:bool; autoHide:string option; iconOnly:bool
    alwaysOnTop:bool; keepWindowSizes:bool; transparentMode:bool
    border:GroupBorderStyle; followsGlobalBorder:bool
    stackByApp:bool option
    hasDissolvedTabs:bool }

module SwitchActivation =
    let shouldRetry previous target current = current=previous && current<>target

module GroupSnapshot =
    /// Keep optimistically added HWNDs until the group STA finishes their queued add,
    /// so an earlier tab's order update cannot hide a later tab from discovery scans.
    let mergeOrder (current:List2<IntPtr>) (order:List2<IntPtr>) (isPending:IntPtr -> bool) =
        let extras =
            current.list
            |> List.filter(fun hwnd -> isPending hwnd && not (order.contains((=) hwnd)))
        if extras.IsEmpty then order else List2(order.list @ extras)

type GroupInfo(enableSuperBar, settings:ISettings, desktopDispatcher:IDispatcher, ?taskbarPlugin:unit -> IPlugin, ?foregroundEvents:IEvent<IntPtr>, ?threadEvents:ThreadWindowEvents) as this =
    let Cell = CellScope(true, true)
    let windowsCell = Cell.create(List2())
    // The keyboard thread needs tab order even while the main STA cannot serve a request.
    let mutable publishedWindows : IntPtr list = []
    do (windowsCell :> ICellOutput<_>).changed.Add(fun () ->
        Threading.Volatile.Write(&publishedWindows,windowsCell.value.list))
    // Main STA only. An editor exception belongs to this membership, never to the app.
    let temporaryTabs = Collections.Generic.HashSet<IntPtr>()
    let forgetMember hwnd =
        temporaryTabs.Remove hwnd |> ignore
        windowsCell.map(fun windows -> windows.where((<>) hwnd))
    let stagedAdds = Collections.Generic.Dictionary<IntPtr,obj>()
    let pendingAdds = Collections.Generic.Dictionary<IntPtr,obj>()
    let isPendingAdd hwnd = pendingAdds.ContainsKey hwnd || stagedAdds.ContainsKey hwnd
    // A retry may extend the same snapshot while an earlier transfer is still in flight.
    let mutable pendingLayout : (unit -> unit) option = None
    let flushLayout() =
        if pendingLayout.IsSome && pendingAdds.Count=0 && stagedAdds.Count=0 then
            let apply = pendingLayout.Value
            pendingLayout <- None
            apply()
    let finishPendingAdd hwnd (token:obj) (dropOnMiss:bool) =
        match pendingAdds.TryGetValue hwnd with
        | true, current when obj.ReferenceEquals(current, token) ->
            pendingAdds.Remove hwnd |> ignore
            if dropOnMiss then forgetMember hwnd
            flushLayout()
        | _ -> ()
    let mutable _isExited = 0
    let shownChoicesChangedEvent = Event<unit>()
    let mutable stackStyles = Map.empty<IntPtr,StackStyle>
    let mutable onlyFoldedStack = false
    let initialAppearance = ThemeService.currentAppearance()
    let (_group, invoker, taskbar) = ThreadHelper.startOnThreadAndWait <| fun() ->
        let bar =
            if enableSuperBar then (defaultArg taskbarPlugin (fun () -> SuperBarPlugin().cast<IPlugin>()))()
            else TaskbarRestorePlugin().cast<IPlugin>()
        let plugins = List2<_>([
            Some(MouseScrollPlugin().cast<IPlugin>())
            Some(NumericTabHotKeyPlugin().cast<IPlugin>())
            Some(HideTabsOnInactiveGroupPlugin().cast<IPlugin>())
            Some bar
            ])
        let plugins = plugins.choose(id)

        let _group = WindowGroup(enableSuperBar, plugins, initialAppearance, ?foregroundEvents=foregroundEvents, ?threadEvents=threadEvents)
        _group.exited.Add <| fun _ ->
            System.Threading.Volatile.Write(&_isExited,1)
            Application.ExitThread()
        (_group, InvokerService.invoker, bar)

    do
        // Insertion and restart restoration can reorder tabs before the added notification.
        let publishOrder() =
            let order = _group.lorder
            desktopDispatcher.Post(fun () ->
                windowsCell.set (GroupSnapshot.mergeOrder windowsCell.value order isPendingAdd))
        _group.added.Add(fun _ -> publishOrder())
        _group.moved.Add(fun _ -> publishOrder())

        _group.removed.Add <| fun hwnd ->
            desktopDispatcher.Post <| fun() ->
                if not (isPendingAdd hwnd) then forgetMember hwnd

    // Foreground events can outlive the last tab during a workspace transfer.
    let traceTop() = (_group.zorder.value.tryHead |> Option.defaultValue IntPtr.Zero).ToInt64()
    do _group.foregroundChanged.Add(fun () ->
        TaskbarPreviewTrace.write "group-foreground" (WinUserApi.GetForegroundWindow()) "" (sprintf "top=%d" (traceTop())))

    let mutable switchActivation = 0

    /// A newer focus selection or bulk minimize supersedes a switcher's delayed activation.
    /// Called on the group STA, alongside the activation it cancels.
    member internal _.cancelSwitchRetry() = switchActivation <- switchActivation+1
    member this.invokeGroup = invoker.asyncInvoke
    member _.hasPendingAdds = pendingAdds.Count<>0 || stagedAdds.Count<>0
    /// Apply the latest saved order and split only after native membership catches up.
    member this.afterPendingAdds(action:unit -> unit) =
        pendingLayout <- Some(fun () -> if not this.isExited then this.invokeGroup action)
        flushLayout()
    /// The switcher's input belongs to the main STA; its queued tab activation needs foreground permission.
    member this.activateFromSwitcher hwnd =
        this.invokeGroup(fun () ->
            switchActivation <- switchActivation+1
            let request = switchActivation
            let previous = WinUserApi.GetForegroundWindow()
            TaskbarPreviewTrace.write "switcher-group-before" hwnd "" (sprintf "foreground=%d member=%b" (previous.ToInt64()) (_group.windows.contains hwnd))
            if _group.windows.contains hwnd then
                _group.tabActivate(Tab hwnd,true)
                let timer = new System.Windows.Forms.Timer(Interval=80)
                let mutable subscription : IDisposable option = None
                let stop() =
                    timer.Stop()
                    timer.Dispose()
                    subscription |> Option.iter(fun item -> item.Dispose())
                    subscription <- None
                subscription <- Some(_group.exited.Subscribe(fun _ -> stop()))
                timer.Tick.Add(fun _ ->
                    stop()
                    let current = WinUserApi.GetForegroundWindow()
                    TaskbarPreviewTrace.write "switcher-settled" hwnd "" (sprintf "foreground=%d" (current.ToInt64()))
                    if request=switchActivation && WinUserApi.IsWindow hwnd && _group.windows.contains hwnd && SwitchActivation.shouldRetry previous hwnd current then
                        TaskbarPreviewTrace.write "switcher-retry" hwnd "" ""
                        _group.tabActivate(Tab hwnd,true))
                timer.Start()
            TaskbarPreviewTrace.write "switcher-group-after" hwnd "" (sprintf "foreground=%d top=%d" (WinUserApi.GetForegroundWindow().ToInt64()) (traceTop())))

    /// The group's choices as last read, for the palette to show beside its commands. Main thread only.
    member val shownChoices : GroupChoicesShown option = None with get,set
    member _.shownChoicesChanged = shownChoicesChangedEvent.Publish
    member internal _.stackStyle hwnd = stackStyles.TryFind hwnd
    member internal _.hasOnlyFoldedStack = onlyFoldedStack
    member internal _.setStackCommands(styles,folded) =
        stackStyles <- styles
        onlyFoldedStack <- folded
        shownChoicesChangedEvent.Trigger()
    /// Reads them on the group's thread, after anything queued there, then calls `read` back on
    /// the main thread. Never waited for: a group's thread may be waiting on the main one.
    member this.readShownChoices(read:unit -> unit) =
        this.invokeGroup(fun () ->
            let shown =
                try
                    let ts : TabStrip = _group.ts
                    Some { dock=ts.dock
                           inheritTaskbar=false
                           inheritWidth=ts.widthChoice.IsNone; inheritIcons=ts.iconChoice.IsNone; columnWidth=ts.columnWidth
                           inheritDock=ts.dockChoice.IsNone
                           inheritAlignment=ts.inheritsAlignment && ts.position.IsNone
                           alignment=ts.getAlignment(if ts.isVertical then TabUp else ts.direction)
                           placed=ts.position.IsSome
                           autoHide=Option.ofObj(_group.bb.read<string>("autoHideMode",null))
                           iconOnly=ts.isIconOnly
                           stackByApp=ts.stackByAppChoice
                           hasDissolvedTabs=ts.stackSnapshot.hasDissolvedTabs
                           alwaysOnTop=_group.alwaysOnTop
                           border=_group.borderStyle
                           followsGlobalBorder=_group.borderOverrideStyle.IsNone
                           keepWindowSizes=_group.keepWindowSizes
                           transparentMode=_group.transparentMode }
                with _ -> None
            desktopDispatcher.Post(fun () ->
                let shown = shown |> Option.map(fun s -> { s with inheritTaskbar=not this.isTaskbarChosen })
                if shown.IsSome && this.shownChoices<>shown then
                    this.shownChoices <- shown
                    shownChoicesChangedEvent.Trigger()
                read()))
    /// Read a consistent snapshot on the group's thread. Complete on the main STA even if
    /// the group exits before the queued read.
    member private this.onGroup(start:('T -> unit) -> unit,callback:'T option -> unit,?timeout:int) =
        let mutable completed = false
        let mutable subscription : IDisposable option = None
        let mutable deadline : IDisposable option = None
        let complete result =
            if not completed then
                completed <- true
                subscription |> Option.iter(fun value -> value.Dispose())
                deadline |> Option.iter(fun value -> value.Dispose())
                callback result
        subscription <- Some(_group.exited.Subscribe(fun () -> desktopDispatcher.Post(fun () -> complete None)))
        deadline <- timeout |> Option.map(fun ms -> ThreadHelper.cancelablePostBack ms (fun () -> complete None))
        if this.isExited then complete None
        else this.invokeGroup(fun () ->
            try start (fun result -> desktopDispatcher.Post(fun () -> complete (Some result)))
            with ex ->
                DebugLog.writef "Group operation failed: %s" ex.Message
                desktopDispatcher.Post(fun () -> complete None))

    member private this.captureSnapshot(read:unit -> 'T,callback:'T option -> unit) =
        this.onGroup((fun finish -> finish (read())),callback)

    member internal this.prepareDesktopMove(members:Set<IntPtr>,callback) =
        let watch = Diagnostics.Stopwatch.StartNew()
        let prepare ready =
            if watch.ElapsedMilliseconds>=1200L || Set.ofList _group.lorder.list<>members ||
               members |> Set.exists(fun h -> not (_group.ownsWindow h) || _group.isHeldByDrag h) then
                ready (Some false)
            elif _group.isChangingMinimizeState || not _group.isPlacementIdle then ready None
            else
                match taskbar with
                | :? SuperBarPlugin as bar -> bar.beginDesktopMove (Some >> ready)
                | _ -> ready (Some true)
        // A follower can still be settling when Save is pressed. Wait on the main
        // message loop so an exiting group never retains an outstanding timer.
        let rec attempt() =
            let finished = function
                | Some None when watch.ElapsedMilliseconds<1200L ->
                    ThreadHelper.cancelablePostBack 50 attempt |> ignore
                | result -> callback (result=Some(Some true))
            this.onGroup(prepare,finished,timeout=max 1 (4500-int watch.ElapsedMilliseconds))
        attempt()

    member internal this.finishDesktopMove(confirmed,leaving,callback) =
        // Always leave the cleanup queued, even if a slow group misses the deadline.
        this.onGroup((fun finish ->
            match taskbar with
            | :? SuperBarPlugin as bar -> bar.endDesktopMove(confirmed,leaving)
            | _ -> ()
            finish()),(fun result -> callback result.IsSome),timeout=1500)

    /// Queue the revised handoff before any member is detached on the group STA.
    member internal this.recoverDesktopMove(expected,leaving) =
        match taskbar with
        | :? SuperBarPlugin as bar -> this.invokeGroup(fun () -> bar.recoverDesktopMove(expected,leaving))
        | _ -> ()

    member this.captureLayout(callback) =
        this.captureSnapshot((fun () -> _group.tabLayout,_group.behavior,_group.lorder.list,_group.savedSplit),callback)

    member internal this.captureEditorLayout(callback) =
        this.onGroup((fun finish -> finish (_group.lorder.list,_group.savedSplit,_group.ts.stackSnapshot,_group.zorder.value.list)),
                     callback,timeout=2000)

    member this.captureTabLayout(callback:GroupTabLayout option -> unit) =
        this.captureLayout(fun captured -> callback (captured |> Option.map(fun (layout,_,_,_) -> layout)))

    member this.isSuperBarEnabled = enableSuperBar
    /// What the palette turned combining to, while the group is rebuilt that way on its own
    /// thread: the group it replaces still says otherwise until then. Main thread only.
    member val combiningTurnedTo : bool option = None with get,set
    /// The group's tab menu chose whether to combine its taskbar icons, so the setting leaves it alone. Main thread only.
    member val isTaskbarChosen = false with get, set
    member this.taskbarChoice = if this.isTaskbarChosen then Some enableSuperBar else None
    /// Its windows are moving to a group that replaces it. Main thread only.
    member val isRetiring = false with get, set
    /// The shell can briefly cloak clients while taskbar ownership changes. Main STA only.
    member val isMovingDesktop = false with get,set
    /// Explicit rules claim only groups they created; manual groups remain untouched.
    member val ruleGroupId : string option = None with get,set
    /// The colour chosen this run for a group made by hand, as `Theme.formatTabColor` writes it
    /// or empty for none; None until one is chosen, when its record's colour holds. Main thread only.
    member val groupColor : string option = None with get,set
    /// A temporary singleton can join its automatic target once its desktop is known.
    member val awaitsGroupingDesktop = false with get,set
    member this.isExited = System.Threading.Volatile.Read(&_isExited)=1
    member internal this.recheckTaskbarDesktop() =
        match taskbar with
        | :? SuperBarPlugin as bar when not this.isExited && not this.isRetiring && not this.isMovingDesktop ->
            this.invokeGroup bar.recheckDesktop
        | _ -> ()
    member this.exited = _group.exited
    member this.removed = _group.removed
    member this.group = _group
    member this.hwnd = this.group.hwnd
    member private this.windows = windowsCell.value
    member internal _.keyboardWindows = Threading.Volatile.Read(&publishedWindows)
    member _.isTemporaryTab hwnd = temporaryTabs.Contains hwnd
    member _.allowTemporaryTab hwnd = temporaryTabs.Add hwnd |> ignore
    member _.clearTemporaryTab hwnd = temporaryTabs.Remove hwnd |> ignore
    member this.addWindow(hwnd, withDelay, ?afterApp:string) =
        WorkspaceUngrouped.clear hwnd
        //add it to collection up front, can't wait for async notification of add through added event
        // A duplicate request produces no added event on the group thread, so it
        // must not introduce a duplicate in the optimistic desktop snapshot either.
        if not (windowsCell.value.contains((=) hwnd)) then
            windowsCell.map <| fun l -> l.append hwnd
        let token = obj()
        pendingAdds.[hwnd] <- token
        // Still queue the operation: a preceding asynchronous remove may not
        // have updated this snapshot yet, and remove-then-add must reattach it.
        VirtualDesktop.groupingDesktopId hwnd |> ignore
        this.invokeGroup <| fun() ->
            try StartupTrace.measure "group.add" (fun () -> this.group.addWindow(hwnd, withDelay, ?afterApp=afterApp))
            finally desktopDispatcher.Post(fun () -> finishPendingAdd hwnd token false)
    member private this.removeWindow hwnd =
        pendingAdds.Remove hwnd |> ignore
        if stagedAdds.Remove hwnd then
            forgetMember hwnd
        this.invokeGroup <| fun() -> this.group.removeWindow(hwnd)
        flushLayout()
    /// Stage main-thread membership, then attach only after the source STA has finished cleanup.
    /// `afterAdd` runs on the group's thread once the window is a member, or with false once
    /// it is known it will not be: gone meanwhile, or taken back.
    member this.addAfterDetaching(source:GroupInfo, hwnd:IntPtr, ?afterAdd:bool -> unit, ?draggedOut:bool, ?afterApp:string) =
        if source.isTemporaryTab hwnd && not (defaultArg draggedOut false) then this.allowTemporaryTab hwnd
        WorkspaceUngrouped.clear hwnd
        if not(windowsCell.value.contains((=)hwnd)) then windowsCell.map(fun windows -> windows.append hwnd)
        let token = obj()
        stagedAdds.[hwnd] <- token
        let mutable queued = false
        let mutable subscription : IDisposable option = None
        let attach() =
            if not queued then
                queued <- true
                subscription |> Option.iter(fun value -> value.Dispose())
                match stagedAdds.TryGetValue hwnd with
                | true,current when obj.ReferenceEquals(current,token) ->
                    stagedAdds.Remove hwnd |> ignore
                    let addToken = obj()
                    pendingAdds.[hwnd] <- addToken
                    this.invokeGroup(fun () ->
                        let added = not this.isExited && WinUserApi.IsWindow hwnd
                        try
                            if added then this.group.addWindow(hwnd,false,?afterApp=afterApp)
                        finally
                            desktopDispatcher.Post(fun () -> finishPendingAdd hwnd addToken (not added))
                        afterAdd |> Option.iter(fun action -> action added))
                | _ -> afterAdd |> Option.iter(fun action -> this.invokeGroup(fun () -> action false))
        subscription <- Some(source.exited.Subscribe(fun () -> desktopDispatcher.Post attach))
        if source.isExited then attach()
        else source.invokeGroup(fun () ->
            if not source.isExited then
                if defaultArg draggedOut false then source.group.removeDraggedWindow hwnd
                else source.group.removeWindow hwnd
            desktopDispatcher.Post attach)
    member private this.destroy() =
        let taskbarChoice = this.taskbarChoice
        this.invokeGroup <| fun() ->
            for hwnd in this.group.windows.items.list do
                GroupRestartState.saveTaskbar hwnd taskbarChoice
            this.group.destroy()
    member private x.switchWindow(next, force) = this.invokeGroup <| fun() -> this.group.switchWindow(next, force)

    interface IGroup with
        member x.hwnd = this.hwnd
        member x.windows 
            with get() = this.windows
        member x.destroy() = this.destroy()
        member x.addWindow(hwnd, delay) = this.addWindow(hwnd, delay)
        member x.removeWindow hwnd = this.removeWindow hwnd
        member x.switchWindow(next,force) = this.switchWindow(next, force)
        member x.switchToLastActive force = this.invokeGroup <| fun() -> this.group.switchToLastActive force
        member x.activate hwnd = this.invokeGroup <| fun() -> if this.group.windows.contains hwnd then this.group.tabActivate(Tab hwnd, false)
        member x.executeSplit command = this.invokeGroup <| fun() -> this.group.execute command
        member x.pickPane(axis,side) = this.invokeGroup <| fun() -> this.group.requestPick(axis,side)
        member x.splitWithNext() = this.invokeGroup <| fun() -> this.group.splitWithNext()
        member x.run command = this.invokeGroup <| fun() -> this.group.run command
        
type IDesktopNotification =
    abstract member dragDrop : IntPtr -> unit
    abstract member dragEnd : stayedInStrip:bool -> unit

/// The end of a title bar drop, on the group's thread once the window is a member.
module TitleBarJoin =
    /// The windows `moved` (the one carried, or its whole group in tab order) take gap `index`,
    /// in that order, never ahead of the pinned tabs, and `hwnd`, the one carried, is shown.
    let settle (group:WindowGroup) (moved:IntPtr list) (hwnd:IntPtr) (index:int) =
        let moved = moved |> List.filter group.windows.contains
        moved |> List.iteri(fun k window ->
            let order = group.lorder.list
            let pinned = order |> List.filter PinnedTabs.contains |> List.length
            let at = max pinned (min (index+k) (order.Length-1))
            if List.tryFindIndex ((=) window) order<>Some at then group.ts.moveTab(Tab window,at))
        if group.windows.contains hwnd then group.tabActivate(Tab hwnd,false)

type Desktop(notify:IDesktopNotification, settings:ISettings, dispatcher:IDispatcher, ?taskbarPlugin:unit -> IPlugin) as this =
    let os = OS()
    let Cell = CellScope()
    let groupCell = Cell.create(Set2<GroupInfo>())
    let mutable keyboardGroups : GroupInfo list = []
    do (groupCell :> ICellOutput<_>).changed.Add(fun () ->
        Threading.Volatile.Write(&keyboardGroups,groupCell.value.items.list))
    let threadEvents = ThreadWindowEvents(dispatcher)
    let foregroundEvents = Event<IntPtr>()
    let mutable foregroundHook : IDisposable option = None
    let mutable bulkRestoreSubscription : IDisposable option = None
    let mutable bulkRestoreGeneration = 0
    let isDraggingCell = Cell.create(false)
    let invoker = InvokerService.invoker
    let exitedEvent = Event<_>()
    let removedEvent = Event<_>()
    let changedEvent = Event<_>()
    let dragDrop = DragDropController(this :> IDragDropParent)
    let _dd = dragDrop :> IDragDrop
    /// A window being moved by its own title bar: the window, its frame and whether it was maximized.
    let mutable nativeMove : (IntPtr * Rect * bool) option = None
    /// The same move, aimed at a group's tabs.
    let mutable titleBarDrag : TitleBarDrag option = None

    do
        Services.register(_dd)
        Services.register(DispatchedDesktop(this :> IDesktop, dispatcher) :> IDesktop)
        settings.notifyValue "combineIconsInTaskbar" (fun value -> this.combineTaskbarIcons(unbox value)) |> ignore
        // Windows dragged by their title bar can be let go over a group's empty pane.
        os.setSingleWinEvent WinEvent.EVENT_SYSTEM_MOVESIZESTART (fun hwnd ->
            nativeMove <-
                if WinUserApi.IsWindow hwnd && WinUserApi.GetAsyncKeyState(VirtualKeyCodes.VK_LBUTTON)<0s then
                    let window = os.windowFromHwnd(hwnd)
                    Some(hwnd,window.visibleBounds,window.isMaximized)
                else None
            titleBarDrag |> Option.iter(fun drag -> drag.cancel())
            titleBarDrag <- nativeMove |> Option.bind(fun (_,bounds,maximized) -> this.beginTitleBarDrag(hwnd,bounds,maximized))) |> ignore
        os.setSingleWinEvent WinEvent.EVENT_SYSTEM_MOVESIZEEND (fun hwnd ->
            let drag = titleBarDrag |> Option.filter(fun drag -> drag.hwnd=hwnd)
            try
                match nativeMove with
                | Some(source,initial,maximized) when source=hwnd ->
                    nativeMove <- None
                    let aimed = drag |> Option.bind(fun drag -> drag.finish(System.Windows.Forms.Cursor.Position.Pt))
                    this.dropNativeWindow(hwnd,initial,maximized,aimed)
                | _ -> nativeMove <- None
            finally drag |> Option.iter(fun drag -> drag.release())) |> ignore

    member private this.groups : List2<GroupInfo> = groupCell.value.items
    member _.keyboardGroup hwnd =
        Threading.Volatile.Read(&keyboardGroups)
        |> List.tryPick(fun info ->
            let tabs = info.keyboardWindows
            if not info.isExited && List.contains hwnd tabs then Some(info,tabs) else None)
    member _.retainedGroupCount = groupCell.value.count
    member private this.isEmpty = this.groups.all(fun g -> g.isExited)
    member private this.isDragging = isDraggingCell.value
    member private this.createGroupInfo(enableSuperBar) =
        let group = StartupTrace.measure "group.create" (fun () ->
            GroupInfo(enableSuperBar, settings, dispatcher,?taskbarPlugin=taskbarPlugin,foregroundEvents=foregroundEvents.Publish,threadEvents=threadEvents))
        groupCell.map(fun g -> g.add(group))
        // The desktop owns the hook. Subscribers only post to their group STA.
        if foregroundHook.IsNone then
            foregroundHook <- Some(os.setSingleWinEvent WinEvent.EVENT_SYSTEM_FOREGROUND (fun hwnd ->
                if hwnd <> IntPtr.Zero && not (ForegroundOverlays.contains hwnd) &&
                   not (TaskbarProxies.contains hwnd) && not (WindowCloaking.IsCloaked hwnd) then
                    let window = os.windowFromHwnd hwnd
                    if not window.isTopMost && (int window.styleEx &&& WindowsExtendedStyles.WS_EX_TOOLWINDOW = 0) then
                        ShowDesktopCoordinator.observeForeground hwnd
                if not (ForegroundOverlays.contains hwnd) then foregroundEvents.Trigger hwnd))
        if bulkRestoreSubscription.IsNone then
            bulkRestoreSubscription <- Some(ShowDesktopCoordinator.bulkRestoreStarted.Subscribe(fun () ->
                let gen = Threading.Interlocked.Increment(&bulkRestoreGeneration)
                let rec attempt remaining =
                    if gen = Threading.Volatile.Read(&bulkRestoreGeneration) && ShowDesktopCoordinator.isBulkRestoring() then
                        let savedFg, savedOrder = ShowDesktopCoordinator.savedRestoreSnapshot()
                        let waitingForFg =
                            savedFg <> IntPtr.Zero &&
                            WinUserApi.IsWindow savedFg &&
                            WinUserApi.IsIconic savedFg
                        let waitingForSaved =
                            savedOrder |> List.exists(fun h -> h <> IntPtr.Zero && WinUserApi.IsWindow h && WinUserApi.IsIconic h && not (WindowCloaking.IsCloaked h))
                        if (waitingForFg || waitingForSaved) && remaining > 0 then
                            Threading.Tasks.Task.Delay(80).ContinueWith((fun (_:Threading.Tasks.Task) ->
                                dispatcher.Post(fun () -> attempt (remaining - 1))),
                                Threading.Tasks.TaskScheduler.Default) |> ignore
                        elif ShowDesktopCoordinator.isBulkRestoring() then
                            let isRestorable h =
                                h <> IntPtr.Zero &&
                                WinUserApi.IsWindow h &&
                                WinUserApi.IsWindowVisible h &&
                                not (WinUserApi.IsIconic h) &&
                                not (WindowCloaking.IsCloaked h) &&
                                not (TaskbarProxies.contains h) &&
                                not (os.windowFromHwnd(h).isTopMost)
                            let seenGroups = Collections.Generic.HashSet<IntPtr>()
                            let restoredOrder =
                                savedOrder
                                |> List.choose(fun h ->
                                    if not (isRestorable h) then None
                                    else
                                        match this.findGroupContainingHwnd h with
                                        | Some g ->
                                            let info = g :?> GroupInfo
                                            if seenGroups.Add info.hwnd then
                                                let front = info.group.frontHwnd
                                                Some(if isRestorable front then front else h)
                                            else None
                                        | None -> Some h)
                            let current() =
                                gen = Threading.Volatile.Read(&bulkRestoreGeneration) &&
                                ShowDesktopCoordinator.restoringForeground savedFg
                            let finish() =
                                if current() then
                                    for info in this.groups.list do
                                        if not info.isExited then
                                            info.invokeGroup(fun () -> info.group.reconcileAfterBulkRestore())
                                    if current() &&
                                       savedFg <> IntPtr.Zero && WinUserApi.IsWindow savedFg && WinUserApi.IsWindowVisible savedFg &&
                                       not (WinUserApi.IsIconic savedFg) && not (WindowCloaking.IsCloaked savedFg) &&
                                       not (TaskbarProxies.contains savedFg) && WinUserApi.GetForegroundWindow() <> savedFg then
                                        match this.findGroupContainingHwnd savedFg with
                                        | Some g ->
                                            let info = g :?> GroupInfo
                                            info.invokeGroup(fun () ->
                                                if current() && info.group.windows.contains savedFg then
                                                    info.group.tabActivate(Tab savedFg, true)
                                                    if WinUserApi.GetForegroundWindow() <> savedFg then
                                                        Win32Helper.FlashWindow(savedFg, FlashWindowExFlags.FLASHW_STOP, 0) |> ignore)
                                        | None ->
                                            if current() then
                                                os.windowFromHwnd(savedFg).setForeground(true)
                                                if WinUserApi.GetForegroundWindow() <> savedFg then
                                                    Win32Helper.FlashWindow(savedFg, FlashWindowExFlags.FLASHW_STOP, 0) |> ignore
                            ShowDesktopCoordinator.restoreOrder current restoredOrder (fun () -> dispatcher.Post finish)
                Threading.Tasks.Task.Delay(80).ContinueWith((fun (_:Threading.Tasks.Task) ->
                    dispatcher.Post(fun () -> attempt 4)),
                    Threading.Tasks.TaskScheduler.Default) |> ignore))
        group.invokeGroup <| fun() -> 
            let ig = group.cast<IGroup>()
            group.exited.Add <| fun _ -> dispatcher.Post(fun () ->
                groupCell.map(fun groups -> groups.remove group)
                if groupCell.value.count=0 then
                    foregroundHook |> Option.iter(fun hook -> hook.Dispose())
                    foregroundHook <- None
                    bulkRestoreSubscription |> Option.iter(fun sub -> sub.Dispose())
                    bulkRestoreSubscription <- None
                exitedEvent.Trigger ig)
            group.removed.Add <| fun _ -> dispatcher.Post(fun () -> removedEvent.Trigger ig)
            let changed() = dispatcher.Post(fun () -> changedEvent.Trigger ig)
            group.group.added.Add(fun _ -> changed())
            group.group.removed.Add(fun _ -> changed())
            group.group.tabInfoChanged.Add(fun _ -> changed())
            // A tab closing changes what the keys can do before discovery takes it out of the group.
            group.group.closing.Add(fun _ -> changed())
            group.group.madeByHand.Add changed
            TabStripDecorator(group.group).ignore
            group.group.ts.watchStackCommands(fun snapshot ->
                dispatcher.Post(fun () ->
                    if not group.isExited then
                        group.setStackCommands snapshot
                        changedEvent.Trigger ig))
        group

    member private this.createGroup(enableSuperBar) = this.createGroupInfo(enableSuperBar).cast<IGroup>()

    member this.findGroupContainingHwnd hwnd : IGroup option =  
        this.cast<IDesktop>().groups.tryFind(fun g -> g.windows.contains((=)hwnd))

    /// The taskbar button is fixed when a group starts, so a new group takes over its windows
    /// and the choices its tab menu made. The wanted state is read when the rebuild runs, as the
    /// setting may have been turned back meanwhile.
    member private this.rebuildGroup(old:GroupInfo, wanted:unit -> bool, isTaskbarChosen) =
        old.isRetiring <- true
        old.invokeGroup <| fun() ->
            let choices = old.group.menuChoices
            let stacks = old.group.ts.stackSnapshot
            let layouts = old.group.layouts
            let frame = old.group.layoutFrame
            dispatcher.Post <| fun() ->
                let group = old.cast<IGroup>()
                let enableSuperBar = wanted()
                if old.isExited || group.windows.isEmpty then old.isRetiring <- false
                elif enableSuperBar = old.isSuperBarEnabled then
                    old.isTaskbarChosen <- isTaskbarChosen
                    old.isRetiring <- false
                else
                    TemporaryState.run Services.program.suspendTabMonitoring Services.program.resumeTabMonitoring (fun () ->
                        let newGroup = this.createGroupInfo(enableSuperBar)
                        newGroup.isTaskbarChosen <- isTaskbarChosen
                        newGroup.ruleGroupId <- old.ruleGroupId
                        newGroup.groupColor <- old.groupColor
                        newGroup.awaitsGroupingDesktop <- old.awaitsGroupingDesktop
                        newGroup.group.groupToken <- old.group.groupToken
                        newGroup.group.isManual <- old.group.isManual
                        newGroup.invokeGroup(fun() -> newGroup.group.applyMenuChoices choices)
                        // The split comes back once every window has arrived or is known not to:
                        // waiting for the old count, a window gone meanwhile kept it from ever coming.
                        let remaining = ref group.windows.count
                        let attached _ =
                            remaining.Value <- remaining.Value-1
                            if remaining.Value=0 then
                                // Removing the penultimate member clears the last one's window property.
                                // Recover the original choices once all surviving windows are attached.
                                newGroup.group.ts.withUpdate(fun () ->
                                    newGroup.group.restoreLayouts(layouts,frame)
                                    newGroup.group.ts.applyStackEdits(StackState.empty,stacks))
                        group.windows.iter <| fun hwnd ->
                            newGroup.addAfterDetaching(old,hwnd,afterAdd=attached))

    member this.restartGroup(groupHwnd, choice:bool option) =
        let wanted() = choice |> Option.defaultWith(fun () -> settings.getValue("combineIconsInTaskbar").cast<bool>())
        this.groups.tryFind(fun g -> g.hwnd = groupHwnd && not g.isRetiring)
        |> Option.iter(fun g ->
            if g.isSuperBarEnabled = wanted() then g.isTaskbarChosen <- choice.IsSome
            else this.rebuildGroup(g,wanted,choice.IsSome))

    /// Groups follow the setting unless their tab menu chose for them.
    member private this.combineTaskbarIcons(enabled) =
        let wanted() = settings.getValue("combineIconsInTaskbar").cast<bool>()
        let groups = this.groups.where(fun g -> not g.isExited && not g.isRetiring && not g.isTaskbarChosen && g.isSuperBarEnabled <> enabled)
        groups.iter(fun g -> this.rebuildGroup(g, wanted, false))



    interface IDesktop with
        member x.isDragging = this.isDragging
        member x.isEmpty = this.isEmpty
        member x.createGroup(enableSuperBar) = this.createGroup(enableSuperBar)
        member x.restartGroup(hwnd, enableSuperBar) = this.restartGroup(hwnd, enableSuperBar)
        member x.groups = this.groups.where(fun(g) -> g.isExited.not).map(fun(g) -> g.cast<IGroup>())
        member x.groupExited = exitedEvent.Publish
        member x.groupRemoved = removedEvent.Publish
        member x.groupChanged = changedEvent.Publish
        member x.foregroundGroup
            with get() =
                let foregroundWindow = os.foreground
                this.findGroupContainingHwnd(foregroundWindow.hwnd)
        member x.adoptIntoPane(groupHwnd,hwnd,path) = this.adoptIntoPane(groupHwnd,hwnd,path)
        member x.addExistingWindow(groupHwnd,hwnd) =
            this.groups.tryFind(fun g -> g.hwnd=groupHwnd && not ((g :> IGroup).windows.contains((=) hwnd)))
            |> Option.iter(fun group -> this.handToPane(group,hwnd,fun () ->
                if group.group.windows.contains hwnd then group.group.tabActivate(Tab hwnd,false)))
        member x.adoptBeside(groupHwnd,hwnd,drop,partner) =
            this.groups.tryFind(fun g -> g.hwnd=groupHwnd) |> Option.iter(fun group ->
                this.handToPane(group,hwnd,fun () -> group.group.dropTab(hwnd,drop,partner)))

    /// A move by the title bar may be aimed at other groups' tabs: not for a window that takes no
    /// tabs. A group of several moves whole, so it joins whole.
    member private this.beginTitleBarDrag(hwnd,bounds:Rect,maximized) =
        let mode = settings.getValue("titleBarDrop") :?> string
        let source = this.groups.tryFind(fun g -> not g.isExited && (g :> IGroup).windows.contains((=) hwnd))
        let whole = source |> Option.exists(fun g -> (g :> IGroup).windows.count>1)
        // Grabbed inside its frame, not on an edge, where the same event starts a resize.
        let pt = System.Windows.Forms.Cursor.Position.Pt
        let inset = Dpi.scaleAt (Dpi.forPoint pt.x pt.y) 6
        let grabbedInside = maximized || bounds.inflate(-inset,-inset).containsPoint pt
        if mode<>"Off" && grabbedInside && Services.filter.isTabbableWindow hwnd then
            let ownStrip = source |> Option.map(fun g -> g.hwnd) |> Option.defaultValue IntPtr.Zero
            let all =
                dragDrop.strips.items.list |> List.choose(fun (strip,target) ->
                    match box target with
                    | :? ITitleBarDropTarget as target -> Some(strip,target)
                    | _ -> None)
            let strips = all |> List.filter(fun (strip,_) -> strip<>ownStrip) |> List.map snd
            let own = all |> List.tryFind(fun (strip,_) -> strip=ownStrip) |> Option.map snd
            let drag = TitleBarDrag(hwnd,strips,ownStrip,own,whole,mode,(if maximized then None else Some bounds.size),fun f -> dispatcher.Post f)
            drag.closed.Add(fun () -> titleBarDrag <- None)
            drag.start()
            Some drag
        else None

    /// Whether a window may join the group: both on the same virtual desktop, both known.
    member private this.onSameDesktop(group:GroupInfo,hwnd) =
        match (group :> IGroup).windows.tryHead |> Option.bind VirtualDesktop.groupingDesktopId,VirtualDesktop.groupingDesktopId hwnd with
        | Some a,Some b -> a=b
        | _ -> false

    /// A window moved and let go over a group's empty pane joins that pane, as a dropped tab would;
    /// over a group's tabs, it joins them in the gap aimed at.
    member private this.dropNativeWindow(hwnd,initial:Rect,maximized,aimed:(int * TitleBarTarget) option) =
        if WinUserApi.IsWindow hwnd then
            let actual = os.windowFromHwnd(hwnd).visibleBounds
            let pt = System.Windows.Forms.Cursor.Position.Pt
            // A resize or a cancelled move must not become a pane drop.
            if (maximized || actual.size=initial.size) && actual.location<>initial.location && WinUserApi.GetAsyncKeyState(VirtualKeyCodes.VK_ESCAPE)>=0s then
                let exposed = os.windowsInZorder.tryFind(fun w ->
                    w.hwnd<>hwnd && w.isVisible && not w.isMinimized && not(WindowCloaking.IsCloaked w.hwnd) && w.visibleBounds.containsPoint(pt))
                let paneGroup =
                    exposed |> Option.bind(fun pane ->
                        this.groups.tryFind(fun g -> not g.isExited && not g.isRetiring && g.group.isEmptyPane pane.hwnd))
                match paneGroup,aimed with
                | Some group,_ ->
                    if this.onSameDesktop(group,hwnd) then
                        this.handToPane(group,hwnd,fun () ->
                            match group.group.emptyPaneAt pt with
                            | Some(path,_) -> group.group.execute(FillPane(hwnd,path))
                            | None -> ())
                | None,Some(index,target) -> this.dropOnGroup(hwnd,index,target)
                | None,None -> ()

    /// A window let go on a group's tabs takes gap `index` and is shown. A window shown in a group
    /// of several brings the whole group, which moved with it.
    member private this.dropOnGroup(hwnd,index:int,target:TitleBarTarget) =
        this.groups.tryFind(fun g -> g.hwnd=target.strip && not g.isExited && not g.isRetiring) |> Option.iter(fun group ->
            // Refused only when both desktops are known and differ, as for a dropped tab: a window
            // opened a moment ago has none known yet, and was let go with nothing done. A group on
            // another desktop is out of sight and was never a target.
            let sameDesktop =
                match (group :> IGroup).windows.tryHead |> Option.bind VirtualDesktop.groupingDesktopId,VirtualDesktop.groupingDesktopId hwnd with
                | Some a,Some b -> a=b
                | _ -> true
            if sameDesktop then
                let source = this.groups.tryFind(fun s -> s.hwnd<>group.hwnd && not s.isExited && not s.isRetiring && (s :> IGroup).windows.contains((=) hwnd))
                let landed =
                    match titleBarDrag with
                    | Some drag -> drag.holdForJoin(group.hwnd,index)
                    | None -> ignore
                match source with
                | Some source when (source :> IGroup).windows.count>1 -> this.joinWhole(source,group,hwnd,index,landed)
                | _ -> this.handToPane(group,hwnd,fun () ->
                    TitleBarJoin.settle group.group [hwnd] hwnd index
                    landed()))

    /// Every window of `source`, read in its tab order on its own thread, joins `group`; once the
    /// last is in, they take gap `index` together, and `hwnd`, the one carried, is shown.
    member private this.joinWhole(source:GroupInfo,group:GroupInfo,hwnd,index,landed) =
        source.invokeGroup(fun () ->
            let order = source.group.lorder.list
            let stacks = source.group.ts.stackSnapshot
            let automatic = source.group.ts.automaticStacks
            dispatcher.Post(fun () ->
                if not group.isExited && not group.isRetiring && not source.isRetiring then
                    // Counted on the group's thread, where each `afterAdd` runs.
                    let left = ref order.Length
                    let joined = Collections.Generic.HashSet<IntPtr>()
                    for window in order do
                        group.addAfterDetaching(source,window,afterAdd=(fun added ->
                            if added then joined.Add window |> ignore
                            left.Value <- left.Value-1
                            if left.Value=0 then
                                if joined.Count>0 then
                                    group.group.joinedByHand()
                                    let moved = order |> List.filter joined.Contains
                                    let strip = group.group.ts
                                    strip.withUpdate(fun () ->
                                        TitleBarJoin.settle group.group moved hwnd index
                                        let before = strip.stackSnapshot
                                        strip.applyStackEdits(before,before.import moved stacks)
                                        strip.acceptStacks automatic)
                                landed()))))

    /// A window joins the group, leaving the group it was in, and `fill` runs on the group's
    /// thread once it is a member. A window of the group itself only needs the fill.
    member private this.handToPane(group:GroupInfo,hwnd,fill:unit -> unit) =
        if WinUserApi.IsWindow hwnd && not group.isExited && not group.isRetiring then
            let finish() =
                group.group.joinedByHand()
                fill()
            match this.groups.tryFind(fun source -> (source :> IGroup).windows.contains((=) hwnd)) with
            | Some source when source.hwnd=group.hwnd -> group.invokeGroup finish
            | Some source when not source.isRetiring -> group.addAfterDetaching(source,hwnd,afterAdd=(fun added -> if added then finish()))
            | None when Services.filter.isTabbableWindow hwnd ->
                (group :> IGroup).addWindow(hwnd,false)
                group.invokeGroup finish
            | _ -> ()

    member private this.adoptIntoPane(groupHwnd,hwnd,path) =
        this.groups.tryFind(fun g -> g.hwnd=groupHwnd) |> Option.iter(fun group ->
            this.handToPane(group,hwnd,fun () -> group.group.execute(FillPane(hwnd,path))))

    interface IDragDropParent with
        member x.dragBegin() = invoker.asyncInvoke <| fun() ->
            isDraggingCell.set(true)

        member x.dragDrop((pt, data)) = invoker.asyncInvoke <| fun() ->
            let dragInfo = unbox<TabDragInfo>(data)
            let (Tab(hwnd)) = dragInfo.tab
            let window = os.windowFromHwnd(hwnd)
            // Tabs sit on the visible frame; the invisible resize borders go around it. A maximized
            // or minimized window's frame says nothing about its restored one.
            let borderLeftTop,borderSize =
                if window.isMaximized || window.isMinimized then Pt(),Sz()
                else
                    let bounds,visible = window.bounds,window.visibleBounds
                    visible.location.sub(bounds.location),Sz(bounds.width-visible.width,bounds.height-visible.height)
            // The monitor under the pointer decides: the size the group had, scaled down as a whole
            // where it spans most of the screen. A maximized window fills it.
            let monitor = DragOutPlacement.monitorAt pt
            let size =
                let current =
                    if window.isMaximized then monitor |> Option.map(fun mon -> mon.workRect.size) |> Option.defaultValue window.visibleBounds.size
                    else window.visibleBounds.size
                monitor |> Option.map(fun mon -> DragOutPlacement.size current mon.workRect) |> Option.defaultValue current
            let visible =
                match monitor with
                | None -> Rect(pt.sub dragInfo.tabOffset,size)
                | Some mon ->
                    let previous = Dpi.value()
                    let appearance = Services.program.tabAppearanceInfo
                    let buttonMode = settings.getValue("tabAddButton") :?> string
                    let unified = settings.getValue("tabBarMode")=box "Unified"
                    try
                        let areas = Mon.all.list |> List.map(fun m -> m.workRect)
                        let place dpi =
                            Dpi.set dpi
                            DragOutPlacement.landing unified pt dragInfo size appearance.scaled buttonMode mon.workRect areas
                        let first = place (Dpi.forPoint pt.x pt.y)
                        match DragOutPlacement.monitorFor first with
                        | Some owner when owner<>mon ->
                            let centre = owner.displayRect
                            let dpi = Dpi.forPoint (centre.left+centre.width/2) (centre.top+centre.height/2)
                            if dpi=Dpi.value() then first else place dpi
                        | _ -> first
                    finally Dpi.set previous
            let windowPt = visible.location.sub(borderLeftTop).sub(DragOutPlacement.workspaceOffset visible)
            window.setPlacement({
                window.placement with
                    showCmd = ShowWindowCommands.SW_SHOWNOACTIVATE
                    rcNormalPosition = Rect(windowPt,Sz(visible.width+borderSize.width,visible.height+borderSize.height))
            })
            // Releasing the pointer completes the move, including a tab taken from behind.
            window.setForeground(true)
            window.raise()
            notify.dragDrop(hwnd)
            
        member x.dragEnd(stayedInStrip) = invoker.asyncInvoke <| fun() ->
            isDraggingCell.set(false)
            notify.dragEnd(stayedInStrip)
