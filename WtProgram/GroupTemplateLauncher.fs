namespace Bemo
open System
open System.IO
open System.Windows.Forms
open System.Diagnostics
open System.Collections.Generic

/// One launch at a time makes each missing item retryable without duplicating successful ones.
type GroupTemplateLauncher(?start:GroupTemplateItem -> Process, ?timeout:TimeSpan, ?associated:string -> string) =
    let os = OS()
    let start = defaultArg start (fun item -> Process.Start(GroupTemplates.startInfo item))
    let timeout = defaultArg timeout (TimeSpan.FromSeconds 20.0)
    let associated = defaultArg associated ShellApi.AssociatedExecutable
    let mutable cancel = ignore
    let captureTimers = HashSet<Timer>()
    let sessions = Dictionary<string,GroupTemplateItem list * GroupInfo * (int * IntPtr) list>()
    let mutable busy = false
    let mutable activeName = ""
    let mutable claim : (Window -> IGroup option) = fun _ -> None
    member _.IsBusy = busy
    member _.TryGroup(window) = claim window
    member this.Open(template:GroupTemplate) =
        DebugLog.writef "Group template open: items=%d busy=%b" template.items.Length busy
        if busy then Notice.show activeName (tr Strings.GroupTemplates.waiting)
        else
            sessions.Keys |> Seq.toList |> List.iter(fun id ->
                let _,existing,_ = sessions.[id]
                if existing.isExited || existing.isRetiring then sessions.Remove id |> ignore)
            let previous =
                match sessions.TryGetValue template.id with
                | true,(items,group,windows) when items=template.items && not group.isExited && not group.isRetiring ->
                    Some(group,windows |> List.filter(fun (_,hwnd) -> (group :> IGroup).windows.contains((=) hwnd)))
                | _ -> None
            let mutable group = previous |> Option.map fst
            let mutable placed = previous |> Option.map snd |> Option.defaultValue []
            let mutable pending = template.items |> List.indexed |> List.filter(fun (index,_) -> not(placed |> List.exists(fun (i,_) -> i=index)))
            if pending.IsEmpty then
                placed |> List.tryHead |> Option.iter(fun (_,hwnd) -> Services.program.activateWindow hwnd)
            else
                busy <- true
                activeName <- template.name
                let failures = ResizeArray<NoticeDetail>()
                let timer = new Timer(Interval=200)
                let mutable started : Process option = None
                let mutable since = DateTime.UtcNow
                let mutable current : (int * GroupTemplateItem) option = None
                let mutable before = Set.empty
                let mutable attachment : (int * GroupTemplateItem * IntPtr * DateTime) option = None
                let mutable attached : bool option = None
                let mutable checkingAttachment = false
                let dispatcher = InvokerService.invoker :> IDispatcher
                let folders = Dictionary<IntPtr,Threading.Tasks.Task<Shell.ShellFolder option>>()
                let release() = started |> Option.iter(fun child -> child.Dispose()); started <- None
                cancel <- fun () ->
                    claim <- fun _ -> None
                    timer.Stop()
                    timer.Dispose()
                    release()
                    busy <- false
                let finish() =
                    cancel()
                    cancel <- ignore
                    group |> Option.iter(fun destination ->
                        if not destination.isExited && not destination.isRetiring then
                            (destination :> IGroup).run(SetTabOrder(placed |> List.sortBy fst |> List.map snd))
                            sessions.[template.id] <- template.items,destination,placed)
                    if failures.Count=0 then Notice.show template.name (tr Strings.GroupTemplates.complete)
                    else Notice.warn template.name (tr Strings.GroupTemplates.incomplete) (List.ofSeq failures)
                let next() =
                    timer.Stop()
                    claim <- fun _ -> None
                    release()
                    folders.Clear()
                    current <- None
                    if group |> Option.exists(fun value -> value.isExited || value.isRetiring) then
                        for _,item in pending do failures.Add(Entry(item.target,tr Strings.GroupTemplates.unmatched))
                        pending <- []
                    match pending with
                    | [] -> finish()
                    | (index,item)::rest ->
                        pending <- rest
                        before <- os.windowsInZorder.list |> List.map(fun window -> window.hwnd) |> Set.ofList
                        current <- Some(index,item)
                        since <- DateTime.UtcNow
                        try
                            let folder = if Directory.Exists item.target then Some item.target else None
                            let handoff = if folder.IsSome then None else GroupTemplates.handoffTarget associated item.target
                            let clock = Stopwatch.StartNew()
                            let child = start item
                            started <- if isNull child then None else Some child
                            DebugLog.writef "Group template item started: index=%d process=%b folder=%b" index started.IsSome folder.IsSome
                            claim <- fun window ->
                                let expectedPid = started |> Option.bind(fun child -> try if child.HasExited then None else Some child.Id with _ -> None)
                                let actualFolder =
                                    if folder.IsNone || before.Contains window.hwnd then None
                                    else
                                        match folders.TryGetValue window.hwnd with
                                        | true,task when task.Status=Threading.Tasks.TaskStatus.RanToCompletion ->
                                            let result = task.Result |> Option.map(fun value -> value.path)
                                            if not(GroupTemplates.matches false None 0 folder result) then folders.Remove window.hwnd |> ignore
                                            result
                                        | true,_ -> None
                                        | _ ->
                                            let hwnd = window.hwnd
                                            folders.[hwnd] <- Threading.Tasks.Task.Run(fun () -> Shell.getShellFolder hwnd)
                                            None
                                let matches = GroupTemplates.matches (before.Contains window.hwnd) expectedPid window.pid.pid folder actualFolder
                                let handedOff = handoff.IsSome && expectedPid.IsNone && not(before.Contains window.hwnd) &&
                                                GroupTemplates.matchesHandoff false clock.Elapsed handoff window.pid.processPath window.text
                                if matches || handedOff then
                                    DebugLog.writef "Group template item matched: index=%d hwnd=%A handoff=%b" index window.hwnd handedOff
                                    let destination =
                                        match group with
                                        | Some value when not value.isExited && not value.isRetiring -> value
                                        | Some _ -> invalidOp (tr Strings.GroupTemplates.unmatched)
                                        | None ->
                                            let value = Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar") :?> bool) :?> GroupInfo
                                            value.group.isManual <- true
                                            group <- Some value
                                            value
                                    attachment <- Some(index,item,window.hwnd,DateTime.UtcNow)
                                    attached <- None
                                    checkingAttachment <- false
                                    current <- None
                                    claim <- fun _ -> None
                                    Some(destination :> IGroup)
                                else None
                        with ex ->
                            failures.Add(Entry(item.target,ex.Message))
                            current <- None
                        timer.Start()
                timer.Tick.Add(fun _ ->
                    try
                        match current with
                        | None ->
                            match attachment with
                            | None -> next()
                            | Some(index,item,hwnd,since) ->
                                if attached=Some true then
                                    DebugLog.writef "Group template item attached: index=%d hwnd=%A" index hwnd
                                    placed <- placed@[index,hwnd]
                                    attachment <- None
                                    next()
                                elif DateTime.UtcNow-since>timeout || group |> Option.exists(fun value -> value.isExited || value.isRetiring) then
                                    failures.Add(Entry(item.target,tr Strings.GroupTemplates.unmatched))
                                    attachment <- None
                                    next()
                                elif not checkingAttachment then
                                    checkingAttachment <- true
                                    group |> Option.iter(fun destination ->
                                        destination.invokeGroup(fun () ->
                                            let present = destination.group.windows.contains hwnd
                                            dispatcher.Post(fun () ->
                                                match attachment with
                                                | Some(i,_,window,_) when i=index && window=hwnd ->
                                                    checkingAttachment <- false
                                                    attached <- Some present
                                                | _ -> ())))
                        | Some(_,item) ->
                            for hwnd in Services.program.appWindows.list do
                                if current.IsSome && Services.filter.isTabbableWindow hwnd then
                                    match claim (os.windowFromHwnd hwnd) with
                                    | Some destination ->
                                        match Services.desktop.groups.list |> List.tryFind(fun owner -> owner.windows.contains((=) hwnd) && owner.hwnd<>destination.hwnd) with
                                        | Some (:? GroupInfo as source) -> (destination :?> GroupInfo).addAfterDetaching(source,hwnd)
                                        | _ -> destination.addWindow(hwnd,false)
                                    | None -> ()
                            if current.IsSome && DateTime.UtcNow-since>timeout then
                                DebugLog.writef "Group template item timed out: folder=%b" (Directory.Exists item.target)
                                failures.Add(Entry(item.target,tr Strings.GroupTemplates.unmatched))
                                claim <- fun _ -> None
                                current <- None
                    with ex ->
                        failures.Add(Entry(template.name,ex.Message))
                        finish())
                Notice.hold template.name (tr Strings.GroupTemplates.waiting)
                next()

    member _.Edit(template) =
        DebugLog.writef "Group template editor requested: busy=%b items=%d" busy template.items.Length
        if busy then Notice.show activeName (tr Strings.GroupTemplates.waiting) else
        // A posted palette command can run before its transient foreground owner is disposed.
        use owner = new Form(ShowInTaskbar=false)
        use editor = new GroupTemplateEditor(template)
        editor.Shown.Add(fun _ -> DebugLog.writef "Group template editor shown: hwnd=%A bounds=%A" editor.Handle editor.Bounds)
        editor.ShowDialog(owner) |> ignore
        DebugLog.writef "Group template editor closed: saved=%b" editor.Saved.IsSome

    member _.Save(hwnd:IntPtr) =
        DebugLog.writef "Group template capture requested: hwnd=%A waiting=%d" hwnd captureTimers.Count
        let failed() = Notice.error (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.captureFailed)
        if captureTimers.Count>0 then Notice.show (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.saving) else
        match Services.desktop.groups.list |> List.tryFind(fun group -> group.windows.contains((=) hwnd)) with
        | None -> failed()
        | Some group ->
            let windows = group.windows.list
            let items = windows |> List.map(fun window ->
                let app = try os.windowFromHwnd(window).pid.processPath with _ -> ""
                { target=app;arguments="";directory="" })
            // Shell automation runs off the owner STA; the captured tab order remains stable.
            let task = Threading.Tasks.Task.Run(fun () ->
                List.map2(fun hwnd (item:GroupTemplateItem) ->
                    try
                        match Shell.getShellFolder hwnd with
                        | Some folder -> {item with target=folder.path}
                        | None -> item
                    with _ -> item) windows items)
            let timer = new Timer(Interval=100)
            captureTimers.Add timer |> ignore
            let since = DateTime.UtcNow
            timer.Tick.Add(fun _ ->
                if task.IsCompleted || DateTime.UtcNow-since>TimeSpan.FromSeconds 3.0 then
                    timer.Stop()
                    timer.Dispose()
                    captureTimers.Remove timer |> ignore
                    let captured = if task.Status=Threading.Tasks.TaskStatus.RanToCompletion then task.Result else items
                    DebugLog.writef "Group template capture completed: task=%A items=%d" task.Status captured.Length
                    try
                        let existing = GroupTemplates.read Services.settings.root
                        let rec unique number =
                            let name = tr (Strings.GroupTemplates.defaultName number)
                            if existing |> List.exists(fun entry -> String.Equals(entry.name,name,StringComparison.CurrentCultureIgnoreCase)) then unique (number+1)
                            else name
                        let name = unique (existing.Length+1)
                        let template = {id=Guid.NewGuid().ToString("N");name=name;items=captured}
                        if GroupTemplates.valid existing template then
                            GroupTemplates.update template
                            Notice.show name (tr (Strings.Notices.saved captured.Length))
                        else failed()
                    with ex -> Notice.error (tr Strings.GroupTemplates.title) (tr (Strings.Notices.saveFailed ex.Message)))
            timer.Start()

    interface IDisposable with
        member _.Dispose() =
            cancel()
            for timer in captureTimers do timer.Stop(); timer.Dispose()
            captureTimers.Clear()
            sessions.Clear()
