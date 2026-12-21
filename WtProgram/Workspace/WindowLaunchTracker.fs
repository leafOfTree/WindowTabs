namespace Bemo
open System
open System.IO
open System.Windows.Forms
open System.Diagnostics
open System.Collections.Generic

/// A workspace can restore multiple windows from one process. Keep collecting
/// until every requested app has responded and the set has settled.
type private WorkspaceBatch =
    { session:bool
      failures:ResizeArray<string * string>
      mutable changed:TimeSpan
      onePerItem:bool
      complete:(int * IntPtr) list -> (string * string) list -> unit }

type private LaunchKind =
    | Template of GroupTemplate
    | NewTab of IntPtr
    | CommandLineGroup
    | WorkspaceBatch of WorkspaceBatch

type private PendingLaunch =
    { index:int
      item:GroupTemplateItem
      child:Process option
      before:Set<IntPtr>
      preloadedFolders:Map<IntPtr,int>
      emptyFrames:Set<IntPtr>
      freshProcess:bool
      folder:string option
      handoff:(string * string option) option
      mutable checkedHandoff:bool
      mutable matchedAt:TimeSpan
      mutable attaching:IntPtr option
      mutable checking:bool
      mutable attached:bool }

type private LaunchStatus =
    | Waiting
    | Joined of IntPtr
    | Failed

[<ReferenceEquality>]
type private LaunchRun =
    { kind:LaunchKind
      templateScreen:string option
      items:GroupTemplateItem list
      timeout:TimeSpan
      total:int
      elapsed:Stopwatch
      mutable group:GroupInfo option
      mutable placed:(int * IntPtr) list
      mutable confirmed:(PendingLaunch * IntPtr) list
      residents:WindowLaunch.Residents
      mutable waiting:PendingLaunch list
      failures:ResizeArray<int * NoticeDetail>
      mutable finalRead:TimeSpan option
      mutable members:Set<IntPtr> option
      mutable progress:string }

type WindowLaunchTracker(?start:GroupTemplateItem -> Process, ?timeout:TimeSpan, ?associated:string -> string,
                           ?isManual:GroupInfo -> bool, ?rediscover:IntPtr -> unit,
                           ?handoffPeriod:TimeSpan, ?settlePeriod:TimeSpan) =
    let handoffPeriod = defaultArg handoffPeriod WindowLaunch.handoffPeriod
    let settlePeriod = defaultArg settlePeriod (TimeSpan.FromMilliseconds 1500.)
    let os = OS()
    let startItem kind package item =
        match start with
        | Some launch -> launch item
        | None when not (isNull package) -> WindowLaunch.startPackage package item
        | None ->
            let info =
                match kind with
                | WorkspaceBatch batch when not batch.session -> WindowLaunch.startInfo item
                | NewTab _ when AppIdentity.same item.target "explorer.exe" -> WindowLaunch.startInfo item
                | Template _ -> WindowLaunch.startInfo item
                | _ -> WindowLaunch.shellInfo item.target
            Process.Start info
    let replacementTimeout = defaultArg timeout (TimeSpan.FromSeconds 60.0)
    let timeout = defaultArg timeout (TimeSpan.FromSeconds 20.0)
    let associated = defaultArg associated ShellApi.AssociatedExecutable
    let isManual = defaultArg isManual (fun group -> group.group.isManual)
    let active = ResizeArray<LaunchRun>()
    let timer = new Timer(Interval=200)
    let claimed = Dictionary<IntPtr,int * LaunchRun>()
    let folders = Dictionary<IntPtr,Threading.Tasks.Task<string option>>()
    let deferred = HashSet<IntPtr>()
    let identified = HashSet<IntPtr>()
    let closed run = run.group |> Option.exists(GroupPlacement.live >> not)
    let isExplorer (window:Window) =
        let name = window.className
        name="CabinetWClass" || name="ExploreWClass"
    /// Explorer can prepare its next folder window before New tab is pressed.
    /// Keep visible, minimized and already grouped windows out of the candidate set.
    let preloadedFolders kind target (windows:Window list) =
        let newFolder =
            match kind with
            | NewTab anchor -> isExplorer (os.windowFromHwnd anchor)
            | WorkspaceBatch batch -> batch.onePerItem && AppIdentity.same target "explorer.exe"
            | _ -> false
        if not newFolder then Map.empty else
        windows |> List.choose(fun w ->
            if w.isVisible || not (isExplorer w) || w.isMinimized || WindowCloaking.IsCloaked w.hwnd ||
               (WindowGroupToken.read w.hwnd).IsSome ||
               Services.desktop.groups.list |> List.exists(fun group -> group.windows.contains((=) w.hwnd)) then None
            else Some(w.hwnd,w.pid.pid)) |> Map.ofList
    let pendingFolder hwnd =
        active |> Seq.exists(fun run ->
            not (closed run) &&
            (run.waiting |> List.exists(fun launch ->
                launch.folder.IsSome && launch.attaching.IsNone && not (launch.before.Contains hwnd))))
    let waitForFolder hwnd =
        match claimed.TryGetValue hwnd with
        | true,(_,run) -> active.Contains run && run.group.IsNone
        | _ -> not (identified.Contains hwnd) && pendingFolder hwnd
    let hasExited (child:Process) = try child.HasExited with _ -> false
    let release launch = launch.child |> Option.iter(fun child -> child.Dispose())
    let restoreAttention run =
        match run.kind,run.group with
        | Template _,Some destination when run.total>1 && GroupPlacement.live destination ->
            destination.invokeGroup(fun () -> destination.group.finishTemplateLaunch())
        | _ -> ()
    let releaseRun run =
        restoreAttention run
        run.waiting |> List.iter release
        run.confirmed |> List.iter(fst >> release)
    let failed run index item reason =
        match run.kind with
        | Template template ->
            // The resolved process path can be an internal executable such as WinStore.App.exe.
            let source = template.items.[index]
            let name =
                if WindowsAppsIcon.matches source.target && source.appId="" then tr Strings.GroupTemplates.unknownApp
                else GroupTemplates.displayName source
            run.failures.Add(index,AppEntry(name,reason,source.target,source.appId))
        | WorkspaceBatch batch ->
            let source = run.items.[index]
            let key = if source.appId="" then Path.GetFileName source.target else source.appId
            batch.failures.Add(key,reason)
        | NewTab _ ->
            let app =
                if AppIdentity.same item.target "explorer.exe" then tr Strings.MagicCards.fileExplorer
                else GroupTemplates.displayName item
            Notice.error (tr (Strings.GroupTemplates.newTabFailed app)) reason
        | CommandLineGroup -> Notice.error (GroupTemplates.displayName item) reason

    let launchAll run =
        let packages = Dictionary<string * string,PackagedApp>()
        for index,item in List.indexed run.items do
            try
                let key = item.target,item.appId
                if not (packages.ContainsKey key) then packages.[key] <- PackagedApp.Resolve key
                let package = packages.[key]
                let item =
                    if isNull package then item
                    else
                        let target = if String.IsNullOrEmpty package.Executable then item.target else package.Executable
                        {item with target=target;appId=package.Id}
                if isNull package && (String.IsNullOrWhiteSpace item.target || WindowsAppsIcon.matches item.target) then
                    invalidOp (tr Strings.GroupTemplates.hostOnly)
                let folder = if isNull package && WindowLaunch.isFolder item.target then Some item.target else None
                let handoff = if folder.IsSome || WindowsAppsIcon.matches item.target then None else WindowLaunch.handoffTarget associated item.target
                let windows = os.windowsInZorder.list
                let before = windows |> List.map(fun window -> window.hwnd) |> Set.ofList
                let preloaded = preloadedFolders run.kind item.target windows
                let emptyFrames = if item.appId="" then Set.empty else WindowLaunch.emptyFrames()
                let started = DateTime.UtcNow
                let child = startItem run.kind package item |> Option.ofObj
                let freshProcess =
                    not emptyFrames.IsEmpty && child |> Option.exists(fun proc ->
                        let pid = try Some proc.Id with _ -> None
                        match pid with
                        | None -> false
                        | Some id ->
                            let startedFresh = try proc.StartTime.ToUniversalTime()>=started.AddSeconds(-1.0) with _ -> false
                            startedFresh ||
                            not (before |> Seq.exists(fun hwnd ->
                                not (emptyFrames.Contains hwnd) &&
                                try
                                    let w = os.windowFromHwnd hwnd
                                    w.pid.pid=id || (w.className="ApplicationFrameWindow" && AppIcons.GetHostedProcessId hwnd=id)
                                with _ -> false)))
                if DebugLog.enabled && not emptyFrames.IsEmpty then
                    DebugLog.writef "Packaged activation: index=%d fresh=%b emptyFrames=%A" index freshProcess emptyFrames
                if DebugLog.enabled then DebugLog.writef "Window launch started: index=%d process=%b folder=%b packaged=%b" index child.IsSome folder.IsSome (not (isNull package))
                // The latest launch has the most restrictive snapshot. Match it first
                // so a shared process's newer window cannot consume the older slot.
                run.waiting <-
                    { index=index; item=item; child=child; before=before; preloadedFolders=preloaded; emptyFrames=emptyFrames; freshProcess=freshProcess
                      folder=folder; handoff=handoff
                      checkedHandoff=false; matchedAt=TimeSpan.Zero
                      attaching=None; checking=false; attached=false } :: run.waiting
            with ex -> failed run index item ex.Message

    let folderFor (window:Window) =
        if not (isExplorer window) then None else
        let hwnd = window.hwnd
        match folders.TryGetValue hwnd with
        | true,task when task.Status=Threading.Tasks.TaskStatus.RanToCompletion ->
            folders.Remove hwnd |> ignore
            if task.Result.IsSome then identified.Add hwnd |> ignore
            task.Result
        | true,_ -> None
        | _ ->
            folders.[hwnd] <- Threading.Tasks.Task.Run(fun () -> Shell.templateFolder hwnd)
            None

    let protectedWindow hwnd =
        Services.desktop.isDragging || WorkspaceUngrouped.contains hwnd ||
        Services.desktop.groups.list |> List.exists(fun group ->
            group.windows.contains((=) hwnd) && isManual (group :?> GroupInfo))

    let matchesHandoff run launch childAlive pid (path:Lazy<string>) (title:Lazy<string>) =
        let elapsed = run.elapsed.Elapsed
        if elapsed > handoffPeriod then
            run.residents.Matches(launch.handoff,pid,path)
        else
            // Only --group accepts bare executable names.
            let actual =
                match run.kind,launch.handoff with
                | CommandLineGroup,Some(app,None) when Path.GetFileName(app)=app -> Path.GetFileName path.Value
                | _ -> path.Value
            WindowLaunch.matchesHandoff handoffPeriod false childAlive elapsed launch.handoff actual title.Value

    // Prefer a direct child over a handoff from another outstanding launch.
    let claim consoles tabbable (window:Window) =
        if active.Count=0 || claimed.ContainsKey window.hwnd then None else
        let actualFolder = lazy (folderFor window)
        let path = lazy window.pid.processPath
        let title = lazy window.text
        let hostedPid = lazy (if window.className="ApplicationFrameWindow" then AppIcons.GetHostedProcessId window.hwnd else 0)
        let appId = lazy (
            if window.className="ApplicationFrameWindow" then AppIcons.GetHostedAppId window.hwnd
            else AppIcons.AppIdOfWindowProcess window.hwnd)
        let mutable fallback = None
        let mutable extra = None
        let direct =
            active |> Seq.tryPick(fun run ->
                let collecting = match run.kind with WorkspaceBatch batch -> not batch.onePerItem | _ -> false
                let batchRun = match run.kind with WorkspaceBatch _ -> true | _ -> false
                if closed run || (not batchRun && not tabbable) then None else
                run.waiting |> List.tryPick(fun launch ->
                    // Only the same hidden Explorer frame becoming visible may pass the
                    // snapshot check. The process and handoff checks still apply below.
                    let activated =
                        match launch.preloadedFolders.TryFind window.hwnd with
                        | Some pid -> window.isVisible && window.pid.pid=pid && isExplorer window && not (WindowCloaking.IsCloaked window.hwnd)
                        | None -> false
                    let wasOpen = launch.before.Contains window.hwnd && not activated
                    let wasEmpty = wasOpen && launch.emptyFrames.Contains window.hwnd
                    if (launch.attaching.IsSome && not collecting) || (wasOpen && not (wasEmpty && launch.freshProcess)) then None else
                    let pid = launch.child |> Option.bind(fun child -> try if child.HasExited then None else Some child.Id with _ -> None)
                    let folder = if launch.folder.IsSome then actualFolder.Value else None
                    let packaged = launch.item.appId<>""
                    let samePackage() = String.Equals(launch.item.appId,appId.Value,StringComparison.OrdinalIgnoreCase)
                    let direct =
                        (packaged && WindowLaunch.matchesHosted wasOpen wasEmpty launch.freshProcess pid hostedPid.Value && samePackage()) ||
                        (WindowLaunch.matches wasOpen pid window.pid.pid launch.folder folder &&
                         (not packaged || samePackage() || String.Equals(launch.item.target,path.Value,StringComparison.OrdinalIgnoreCase))) ||
                        (launch.folder.IsNone && WindowLaunch.matchesConsole consoles launch.before pid window.hwnd)
                    let handoff = not wasOpen && not direct &&
                                  ((launch.handoff.IsSome && matchesHandoff run launch pid.IsSome window.pid.pid path title) ||
                                   (packaged && samePackage()))
                    if launch.attaching.IsSome then
                        if (direct || handoff) && extra.IsNone then extra <- Some(run,launch)
                        None
                    elif direct then Some(run,launch)
                    else
                        if handoff && fallback.IsNone then fallback <- Some(run,launch)
                        None))
        match direct |> Option.orElse fallback |> Option.orElse extra with
        | None -> None
        | Some _ when protectedWindow window.hwnd -> None
        | Some({kind=WorkspaceBatch batch} as run,launch) ->
            claimed.[window.hwnd] <- window.pid.pid,run
            launch.attaching <- Some window.hwnd
            run.placed <- (launch.index,window.hwnd)::run.placed
            batch.changed <- run.elapsed.Elapsed
            None
        | Some(run,launch) ->
            let destination =
                match run.group with
                | Some value -> value
                | None ->
                    let value = Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar") :?> bool) :?> GroupInfo
                    value.group.isManual <- true
                    run.templateScreen |> Option.iter(fun device ->
                        value.invokeGroup(fun () -> value.group.startOnScreen device))
                    run.group <- Some value
                    value
            claimed.[window.hwnd] <- window.pid.pid,run
            launch.attaching <- Some window.hwnd
            launch.matchedAt <- run.elapsed.Elapsed
            match run.kind with
            | Template _ when run.total>1 ->
                let hwnd = window.hwnd
                destination.invokeGroup(fun () -> destination.group.quietTemplateStart hwnd)
            | _ -> ()
            match run.kind,launch.handoff with
            | Template _,Some(_,None) -> run.residents.Remember(launch.handoff,window.pid.pid,path.Value)
            | _ -> ()
            if DebugLog.enabled then
                DebugLog.writef "Window launch matched: index=%d hwnd=%A handoff=%b reusedEmptyFrame=%b preloadedFolder=%b"
                    launch.index window.hwnd direct.IsNone (launch.emptyFrames.Contains window.hwnd) (launch.preloadedFolders.ContainsKey window.hwnd)
            Some(destination :> IGroup)

    // Discovery can see the same HWND again after a startup style/visibility change.
    let destinationFor (window:Window) =
        match claimed.TryGetValue window.hwnd with
        | true,(pid,run) when active.Contains run && not (closed run) && window.pid.pid=pid ->
            run.group |> Option.map(fun group -> group :> IGroup)
        | _ -> None

    let showProgress run =
        match run.kind with
        | Template template ->
            let message =
                tr (Strings.GroupTemplates.grouped run.confirmed.Length run.total) + Environment.NewLine +
                tr (Strings.GroupTemplates.waitingForWindows run.waiting.Length)
            if message<>run.progress then
                run.progress <- message
                Notice.hold template.name message
        | _ -> ()

    // A chooser can be a confirmed tab for several seconds before it closes.
    // Only reopen its slot on destruction, never on a drag or a manual move.
    let reconcileTemplate run =
        let vanished launch =
            match launch.attaching,launch.handoff with
            | Some hwnd,Some(_,None) when not (os.windowFromHwnd hwnd).isWindow ->
                claimed.Remove hwnd |> ignore
                launch.attaching <- None
                launch.attached <- false
                launch.checking <- false
                true
            | _ -> false
        let retry,live = List.partition (fst >> vanished) run.confirmed
        run.confirmed <- live
        let lostPending = run.waiting |> List.filter vanished
        run.waiting <- (List.map fst retry) @ run.waiting
        if (not retry.IsEmpty || not lostPending.IsEmpty) && live.IsEmpty &&
           run.waiting |> List.forall(fun launch -> launch.attaching.IsNone) then
            restoreAttention run
            run.group <- None

    // A short-lived launcher may have activated an existing window. Check once,
    // after the last path-only handoff probe, without claiming the old window.
    let reusedWindow run launch =
        match run.kind,launch.handoff,launch.item.appId with
        | Template _,Some(app,doc),"" when not launch.checkedHandoff &&
                                          run.elapsed.Elapsed>=handoffPeriod ->
            let ready =
                match doc,launch.child with
                | None,Some child -> hasExited child
                | Some _,_ -> launch.child |> Option.forall hasExited
                | None,None -> false
            if not ready then false else
            launch.checkedHandoff <- true
            launch.matchedAt=TimeSpan.Zero && not (run.residents.HasApp launch.handoff) &&
            Services.program.appWindows.list |> List.exists(fun hwnd ->
                launch.before.Contains hwnd && not (claimed.ContainsKey hwnd) &&
                try String.Equals(app,(os.windowFromHwnd hwnd).pid.processPath,StringComparison.OrdinalIgnoreCase)
                with _ -> false)
        | _ -> false

    let expiredDocumentHandoff run launch =
        match run.kind,launch.handoff with
        | Template _,Some(_,Some _) ->
            run.elapsed.Elapsed>handoffPeriod && launch.matchedAt=TimeSpan.Zero &&
            (launch.child |> Option.forall hasExited)
        | _ -> false

    let poll run launch =
        let timeout =
            if launch.matchedAt>TimeSpan.Zero && run.residents.HasApp launch.handoff then replacementTimeout
            else run.timeout
        let attachingFor = run.elapsed.Elapsed-launch.matchedAt
        let fail reason = failed run launch.index launch.item (tr reason); Failed
        match launch.attaching with
        // Startup can briefly remove a window from discovery. Only accept a replacement
        // group for the exact same live child and a single-window recipe.
        | Some hwnd when closed run && (match run.kind with Template _ -> true | _ -> false) && run.total=1 && attachingFor<run.timeout &&
                         launch.child |> Option.exists(fun child ->
                             try
                                 not child.HasExited && (os.windowFromHwnd hwnd).isWindow &&
                                 ((os.windowFromHwnd hwnd).pid.pid=child.Id ||
                                  WindowLaunch.matchesConsole (lazy (WindowLaunch.consoleOwners())) launch.before (Some child.Id) hwnd)
                             with _ -> false) ->
            Services.desktop.groups.list |> List.tryPick(function
                | :? GroupInfo as group when not group.isExited && not group.isRetiring &&
                                            (group :> IGroup).windows.list=[hwnd] -> Some group
                | _ -> None)
            |> Option.iter(fun group ->
                group.group.isManual <- true
                run.group <- Some group
                launch.checking <- false
                launch.attached <- false)
            Waiting
        | _ when closed run -> fail Strings.GroupTemplates.groupClosed
        | None when run.elapsed.Elapsed>timeout ->
            let seconds = int (Math.Ceiling timeout.TotalSeconds)
            match run.kind with
            | NewTab _ -> fail (Strings.GroupTemplates.newTabTimeout seconds)
            | _ -> fail (Strings.GroupTemplates.noWindow seconds)
        | None when reusedWindow run launch ->
            if DebugLog.enabled then DebugLog.writef "Launch ended without a new window: index=%d existing=true elapsed=%dms" launch.index run.elapsed.ElapsedMilliseconds
            fail Strings.GroupTemplates.alreadyOpen
        | None when expiredDocumentHandoff run launch ->
            if DebugLog.enabled then DebugLog.writef "Document launch ended without a new window: index=%d elapsed=%dms" launch.index run.elapsed.ElapsedMilliseconds
            fail (Strings.GroupTemplates.noWindow (int (Math.Ceiling handoffPeriod.TotalSeconds)))
        | None -> Waiting
        | Some hwnd when launch.attached && (run.group.Value :> IGroup).windows.contains((=) hwnd) -> Joined hwnd
        | Some _ when attachingFor>run.timeout -> fail Strings.GroupTemplates.attachFailed
        | Some hwnd ->
            let target = run.group.Value :> IGroup
            if not (target.windows.contains((=) hwnd)) then
                launch.attached <- false
                if not (protectedWindow hwnd) &&
                   Services.filter.isTabbableWindow hwnd && (destinationFor (os.windowFromHwnd hwnd)).IsSome then
                    if DebugLog.enabled then DebugLog.writef "Retrying displaced window: index=%d hwnd=%A" launch.index hwnd
                    GroupPlacement.attach target hwnd
            elif not launch.checking then
                let destination = run.group.Value
                launch.checking <- GroupPlacement.requestMembers destination (fun members ->
                    if launch.attaching=Some hwnd && run.group |> Option.exists(fun current -> obj.ReferenceEquals(current,destination)) then
                        launch.checking <- false
                        launch.attached <- members.Contains hwnd)
            Waiting

    let advance run launch =
        let status =
            try poll run launch
            with ex -> failed run launch.index launch.item ex.Message; Failed
        match status,run.kind with
        | Waiting,_ -> true
        | Joined hwnd,Template _ ->
            run.confirmed <- (launch,hwnd)::run.confirmed
            false
        | Joined hwnd,_ ->
            run.placed <- (launch.index,hwnd)::run.placed
            release launch
            false
        | Failed,_ -> release launch; false

    let finish run =
        active.Remove run |> ignore
        for launch,hwnd in run.confirmed do
            run.placed <- (launch.index,hwnd)::run.placed
        if active.Count=0 then timer.Stop()
        if not (closed run) && not run.placed.IsEmpty then
            run.group |> Option.iter(fun destination ->
                let command =
                    match run.kind with
                    | NewTab anchor -> PlaceNewTabAfter(snd run.placed.Head,anchor)
                    | _ -> SetTabOrder(run.placed |> List.sortBy fst |> List.map snd)
                try (destination :> IGroup).run command
                with ex ->
                    match run.kind with
                    | Template template -> run.failures.Add(run.total,Entry(template.name,ex.Message))
                    | _ -> Notice.error (GroupTemplates.displayName run.items.Head) ex.Message)
        // Queue the release behind the final tab order on the group's dispatcher.
        releaseRun run
        match run.kind with
        | WorkspaceBatch batch ->
            let candidates =
                run.placed |> List.choose(fun (index,hwnd) ->
                    let window = os.windowFromHwnd hwnd
                    match claimed.TryGetValue hwnd with
                    | true,(pid,owner) when obj.ReferenceEquals(owner,run) && window.isWindow &&
                                             window.pid.pid=pid && not (protectedWindow hwnd) -> Some(index,hwnd)
                    | _ -> None)
            batch.complete candidates (List.ofSeq batch.failures)
        | Template template ->
            if run.failures.Count=0 then
                if run.progress<>"" then Notice.dismissProgress run.progress
            else
                let details =
                    run.failures |> Seq.sortBy fst |> Seq.countBy snd
                    |> Seq.map(function
                        | AppEntry(name,reason,path,id),count when count>1 -> AppEntry(sprintf "%s ×%d" name count,reason,path,id)
                        | detail,_ -> detail)
                    |> List.ofSeq
                Notice.warn template.name (tr (Strings.GroupTemplates.grouped run.confirmed.Length run.total)) details
        | _ -> ()

    // A confirmed tab can leave while slower launches are still pending. Read the
    // strip again without reclaiming moved tabs or blocking the main dispatcher.
    let finishTemplate run =
        let complete (members:Set<IntPtr> option) =
            run.confirmed <- run.confirmed |> List.filter(fun (launch,hwnd) ->
                let present =
                    (members |> Option.exists (Set.contains hwnd)) &&
                    (try
                        let window = os.windowFromHwnd hwnd
                        window.isWindow && (destinationFor window |> Option.exists(fun target ->
                            target.windows.contains((=) hwnd) &&
                            not (Services.desktop.groups.list |> List.exists(fun group ->
                                not (obj.ReferenceEquals(group,target)) && group.windows.contains((=) hwnd)))))
                     with _ -> false)
                if not present then
                    let reason = if members.IsNone then Strings.GroupTemplates.groupUnconfirmed else Strings.GroupTemplates.leftGroup
                    failed run launch.index launch.item (tr reason)
                    release launch
                present)
            finish run
        match run.group,run.finalRead,run.members with
        | _ when run.confirmed.IsEmpty -> finish run
        | None,_,_ -> complete (Some Set.empty)
        | Some group,_,_ when not (GroupPlacement.live group) -> complete (Some Set.empty)
        | _,_,Some members -> complete (Some members)
        | _,Some started,None ->
            if run.elapsed.Elapsed-started>=TimeSpan.FromSeconds 2.0 then complete None
        | Some group,None,None ->
            run.finalRead <- Some run.elapsed.Elapsed
            if not (GroupPlacement.readMembers group (fun members -> run.members <- Some members)) then complete None

    let beginRun kind group (items:GroupTemplateItem list) limit =
        if not items.IsEmpty then
            // Capture before starting any app. Discovery can arrive much later.
            let screen =
                match kind with
                | Template _ -> Some(Screen.FromPoint(Cursor.Position).DeviceName)
                | _ -> None
            let run =
                { kind=kind; templateScreen=screen; items=items; timeout=limit; total=items.Length; elapsed=Stopwatch(); group=group; placed=[]
                  confirmed=[]; residents=WindowLaunch.Residents(WindowLaunch.processStart)
                  waiting=[]; failures=ResizeArray(); finalRead=None; members=None; progress="" }
            active.Insert(0,run)
            launchAll run
            // Synchronous shell activations block discovery. Give the whole batch
            // its matching period once the main STA can process window events again.
            run.elapsed.Start()
            timer.Start()

    do timer.Tick.Add(fun _ ->
        timer.Stop()
        let runs = active |> Seq.toList
        for run in runs do
            match run.kind with
            | Template _ when run.finalRead.IsNone -> reconcileTemplate run
            | _ -> ()
        let collect run =
            match run.kind with
            | WorkspaceBatch _ -> true
            | _ -> run.waiting |> List.exists(fun launch -> launch.attaching.IsNone)
        if runs |> List.exists collect then
            let consoles = lazy (WindowLaunch.consoleOwners())
            for hwnd in Services.program.appWindows.list do
                try
                    match claim consoles (Services.filter.isTabbableWindow hwnd) (os.windowFromHwnd hwnd) with
                    | Some destination -> GroupPlacement.attach destination hwnd
                    | None -> ()
                with ex -> if DebugLog.enabled then DebugLog.writef "Launch window probe failed: hwnd=%A error=%s" hwnd ex.Message
        for run in runs do
            match run.kind with
            | WorkspaceBatch batch ->
                let settled = run.waiting |> List.forall(fun launch -> launch.attaching.IsSome)
                if run.waiting.IsEmpty || run.elapsed.Elapsed>=run.timeout ||
                   (settled && run.elapsed.Elapsed-batch.changed>=settlePeriod) then finish run
            | _ ->
                run.waiting <- run.waiting |> List.filter (advance run)
                if run.waiting.IsEmpty then
                    match run.kind with
                    | Template _ -> finishTemplate run
                    | _ -> finish run
                elif run.elapsed.ElapsedMilliseconds>=1000L then showProgress run
        // Release unrelated windows after the first known path, or when the launch expires.
        for hwnd in deferred |> Seq.toArray do
            if not (waitForFolder hwnd) then
                deferred.Remove hwnd |> ignore
                if not (claimed.ContainsKey hwnd) then rediscover |> Option.iter(fun retry -> retry hwnd)
        if active.Count=0 then
            claimed.Clear()
            folders.Clear()
            identified.Clear()
        if active.Count>0 then timer.Start())

    member _.IsBusy = active.Count>0
    member _.TryGroup(window) =
        destinationFor window |> Option.orElseWith(fun () -> claim (lazy (WindowLaunch.consoleOwners())) true window)
    member _.Owns(window,group:IGroup) =
        destinationFor window |> Option.exists(fun target -> obj.ReferenceEquals(target,group))
    member _.HasPendingFolderFor(window:Window) =
        active.Count>0 && isExplorer window && waitForFolder window.hwnd
    member this.DeferFolder(window:Window) =
        if not (this.HasPendingFolderFor window) then false else
        deferred.Add window.hwnd |> ignore
        true
    member _.Open(template:GroupTemplate) = beginRun (Template template) None template.items timeout
    member _.NewTab(group:GroupInfo,anchor,path) =
        beginRun (NewTab anchor) (Some group) [WindowLaunch.item path] timeout
    member _.LaunchGroup(paths) =
        beginRun CommandLineGroup None (List.map WindowLaunch.item paths) (TimeSpan.FromSeconds 60.0)

    member this.LaunchMissing(paths,session,complete) =
        this.LaunchMissingItems(List.map WindowLaunch.item paths,session,complete)

    member _.LaunchMissingItems(items,session,complete) =
        let batch = { session=session; failures=ResizeArray(); changed=TimeSpan.Zero; onePerItem=false
                      complete=fun matches errors -> complete (matches |> List.map snd |> Set.ofList) errors }
        match items with
        | [] -> complete Set.empty []
        | _ -> beginRun (WorkspaceBatch batch) None items timeout

    /// Wait for the requested windows before applying the editor's final order and splits.
    member _.LaunchEditorTabs(items,complete) =
        let batch = { session=false; failures=ResizeArray(); changed=TimeSpan.Zero; onePerItem=true; complete=complete }
        if List.isEmpty items then complete [] []
        else beginRun (WorkspaceBatch batch) None items timeout

    member _.ShowProgress id =
        match active |> Seq.tryFind(fun run -> match run.kind with Template t -> t.id=id | _ -> false) with
        | Some run when not run.waiting.IsEmpty -> showProgress run; true
        | _ -> false

    interface IDisposable with
        member _.Dispose() =
            timer.Dispose()
            active |> Seq.iter releaseRun
            active.Clear()
            claimed.Clear()
            folders.Clear()
            deferred.Clear()
            identified.Clear()
