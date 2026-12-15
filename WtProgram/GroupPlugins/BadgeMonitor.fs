namespace Bemo

open System
open System.Threading
open System.Windows.Automation

/// UIA requires adding and removing handlers on the same non-UI MTA thread.
/// No group waits for this thread, including during Explorer restarts and teardown.
module private BadgeEvents =
    let private queue = lazy (
        let jobs = new Collections.Concurrent.BlockingCollection<unit -> unit>()
        let thread = Thread(ThreadStart(fun () ->
            for job in jobs.GetConsumingEnumerable() do
                try job() with _ -> ()))
        thread.IsBackground <- true
        thread.Name <- "Taskbar badge events"
        thread.SetApartmentState(ApartmentState.MTA)
        thread.Start()
        jobs)

    type Watch(id, windows:(IntPtr*int) list, notify:IntPtr option -> unit) =
        let mutable closed = 0
        let mutable queued = 0
        let mutable deliver = notify
        let mutable allowed = windows |> List.map fst |> Set.ofList
        let mutable button : AutomationElement = null
        let roots = Collections.Generic.Dictionary<IntPtr,AutomationElement * AutomationPropertyChangedEventHandler>()
        let counts = Collections.Generic.Dictionary<IntPtr option * int,int option>()
        let sync = obj()
        let alive() = Volatile.Read(&closed)=0
        let parsed (value:obj) = match value with :? string as text -> BadgeGuess.parse text | _ -> None
        let propertyChanged target (args:AutomationPropertyChangedEventArgs) =
            let after = parsed args.NewValue
            let deliverChange =
                lock sync (fun () ->
                    let key = target,args.Property.Id
                    match counts.TryGetValue key with
                    | true,previous ->
                        if previous=after then false
                        else counts.[key] <- after; true
                    | _ ->
                        counts.[key] <- after
                        if isNull args.OldValue then true
                        else BadgeGuess.countChanged args.OldValue args.NewValue)
            if deliverChange then Volatile.Read(&deliver) target
        let handler target =
            AutomationPropertyChangedEventHandler(fun _ args ->
                if alive() then propertyChanged target args)
        let overlay = handler None
        let remove element callback =
            if not (isNull element) then
                try Automation.RemoveAutomationPropertyChangedEventHandler(element,callback)
                with _ -> ()
        let bind() =
            let live = Volatile.Read(&allowed)
            // The button can be recreated independently of the group.
            let next = try BadgeGuess.findButton id with _ -> null
            let same =
                try not(isNull button || isNull next) && Automation.Compare(button,next)
                with _ -> false
            if not same then
                remove button overlay
                button <- null
                if alive() && not(isNull next) then
                    try
                        Automation.AddAutomationPropertyChangedEventHandler(next,TreeScope.Element,overlay,AutomationElement.HelpTextProperty)
                        button <- next
                    with _ -> ()
            for KeyValue(hwnd,(root,callback)) in List.ofSeq roots do
                if not(alive()) || not(live.Contains hwnd) || not(WinUserApi.IsWindow hwnd) then
                    remove root callback
                    roots.Remove hwnd |> ignore
            for hwnd,pid in windows do
                if alive() && live.Contains hwnd && not(roots.ContainsKey hwnd) && Win32Helper.GetWindowProcessId(hwnd)=pid then
                    try
                        let root = AutomationElement.FromHandle hwnd
                        let changed = handler (Some hwnd)
                        // Only subscribe to the window's own status, never its entire document.
                        Automation.AddAutomationPropertyChangedEventHandler(root,TreeScope.Element,changed,
                            AutomationElement.ItemStatusProperty,AutomationElement.HelpTextProperty)
                        roots.Add(hwnd,(root,changed))
                    with _ -> ()

        member _.Reconcile(live:Set<IntPtr>) =
            Volatile.Write(&allowed,live)
            if alive() && Interlocked.Exchange(&queued,1)=0 then
                queue.Value.Add(fun () ->
                    try if alive() then bind()
                    finally Volatile.Write(&queued,0))

        interface IDisposable with
            member _.Dispose() =
                if Interlocked.Exchange(&closed,1)=0 then
                    // Release the group even if a provider delays unsubscription.
                    Volatile.Write(&deliver,ignore)
                    if queue.IsValueCreated then
                        queue.Value.Add(fun () ->
                            remove button overlay
                            button <- null
                            for root,callback in roots.Values do remove root callback
                            roots.Clear())

/// One monitor per native button. Only the group STA reads the strip and updates the dots.
type internal BadgeMonitor(id, windows:(IntPtr*int) list, strip:TabStrip, owns:IntPtr -> bool,
                           settle:unit -> unit, releaseOverlay:unit -> unit) =
    let dispatcher = InvokerService.invoker :> IDispatcher
    let clock = Diagnostics.Stopwatch.StartNew()
    let fallback = new System.Windows.Forms.Timer(Interval=520)
    let burst = new System.Windows.Forms.Timer()
    let scans = new CancellationTokenSource()
    let cancel = scans.Token
    let mutable disposed = 0
    let alive() = Volatile.Read(&disposed)=0
    let mutable state = BadgeGuess.initial
    let mutable detected = Set.empty<Tab>
    let mutable prefixes = Map.empty<Tab,string>
    let mutable flash : (int64 * Tab) option = None
    let mutable requested = Set.empty<IntPtr>
    let mutable probing = Set.empty<IntPtr>
    let mutable again = Set.empty<IntPtr>
    let mutable pulsePending = false
    let mutable fallbackPending = false
    let mutable fallbackTick = 0
    let mutable lastObservation = 0L
    let all = windows |> List.map fst |> Set.ofList
    let prefix tab =
        let info = strip.tabInfo tab
        let length = if info.isRenamed then 0 else TabUnread.prefixLength info.text
        if length>0 then Some(info.text.Substring(0,length)) else None
    let snapshot() =
        let order = strip.zorder.list |> List.filter(fun (Tab hwnd as tab) ->
            all.Contains hwnd && owns hwnd && strip.hasTabInfo tab)
        prefixes <- order |> List.choose(fun tab -> prefix tab |> Option.map(fun value -> tab,value)) |> Map.ofList
        let direct = Set.union detected (Set.ofSeq prefixes.Keys) |> Set.filter(fun tab -> List.contains tab order)
        order,direct

    let visibleDots count state (order:Tab list) direct =
        if count>0 && order.Length=1 then Set.ofList order
        else BadgeGuess.visible state order direct

    let render (order,direct) =
        strip.setWindowUnread (visibleDots state.count state order direct)

    let schedule delay =
        if not burst.Enabled || burst.Interval>delay then
            burst.Interval <- delay
            burst.Start()

    let mutable retrying = Set.empty<IntPtr>
    let rec scan (hwnd,pid) =
        if probing.Contains hwnd then again <- again.Add hwnd
        elif owns hwnd then
            probing <- probing.Add hwnd
            Async.Start(async {
                try
                    let! result = WindowUnread.read hwnd pid cancel
                    if alive() then
                        dispatcher.Post(fun () ->
                            if alive() then
                                probing <- probing.Remove hwnd
                                let tab = Tab hwnd
                                if again.Contains hwnd then
                                    // A newer event superseded this scan while the provider was busy.
                                    again <- again.Remove hwnd
                                    scan (hwnd,pid)
                                elif result.IsNone && detected.Contains tab && not(retrying.Contains hwnd) then
                                    retrying <- retrying.Add hwnd
                                    requested <- requested.Add hwnd
                                    schedule 500
                                else
                                    retrying <- retrying.Remove hwnd
                                    let marked = result=Some true && owns hwnd
                                    if marked<>detected.Contains tab then
                                        detected <- if marked then detected.Add tab else detected.Remove tab
                                        render (snapshot()))
                with _ ->
                    if alive() then
                        dispatcher.Post(fun () ->
                            if alive() then probing <- probing.Remove hwnd)
            })

    let apply (reading,toast,observed,batch:Set<IntPtr>) =
        observed |> Option.iter(fun (at,followUp) ->
            lastObservation <- at
            // An older event read can finish during the fallback's batching delay.
            if followUp then fallbackPending <- false)
        let attention =
            match flash with
            | Some(at,tab) when clock.ElapsedMilliseconds-at<3000L -> Some tab
            | _ -> None
        let previous = state.count
        let order,direct = snapshot()
        state <- BadgeGuess.updateWithFlash state order direct reading toast attention
        render (order,direct)
        if previous<>state.count then
            flash <- None
            // A button-only check can reveal a silent update. Check its source now.
            for (hwnd,_) as window in windows do
                if not(batch.Contains hwnd) then scan window
        // Empty HelpText can be a clear or a transient gap. Confirm it promptly
        // without waiting for four full fallback periods.
        if reading.IsNone && state.count>0 then schedule 500

    let reader = new LatestWork<_>(dispatcher,apply,ignore,fun _ -> apply (None,None,None,Set.empty))
    let read batch =
        let previous = state.count
        let since = lastObservation
        let followUp = fallbackPending
        reader.Request(fun token ->
            let button = BadgeGuess.findButton id
            let reading = if isNull button then None else BadgeGuess.parse button.Current.HelpText
            let at = clock.ElapsedMilliseconds
            token.ThrowIfCancellationRequested()
            let toast =
                match reading with
                | Some n when n>0 && n<>previous ->
                    BadgeGuess.recentToast windows (BadgeGuess.toastWindowMs followUp (at-since))
                | _ -> None
            reading,toast,(if isNull button then None else Some(at,followUp)),batch)

    let wake pulse targets =
        if alive() then
            requested <- Set.union requested targets
            // A change reported by Explorer must never cause another overlay write.
            pulsePending <- pulsePending || pulse
            schedule 160

    let watch = new BadgeEvents.Watch(id,windows,fun target ->
        dispatcher.Post(fun () ->
            match target with
            | Some hwnd -> wake true (Set.singleton hwnd)
            | None -> wake false all))

    do
        burst.Tick.Add(fun _ ->
            burst.Stop()
            if alive() then
                let batch = requested
                requested <- Set.empty
                // A flash can arrive just before the app publishes its new overlay.
                if pulsePending then
                    pulsePending <- false
                    try releaseOverlay() with _ -> ()
                read batch
                for (hwnd,_) as window in windows do
                    if batch.Contains hwnd then scan window)
        fallback.Tick.Add(fun _ ->
            if fallback.Interval=520 then
                fallback.Interval <- BadgeGuess.fallbackMs
                settle()
            if alive() then
                fallbackPending <- true
                let full = BadgeGuess.refreshMembers fallbackTick
                fallbackTick <- fallbackTick + 1
                if full then
                    let live = windows |> List.choose(fun (hwnd,_) -> if owns hwnd then Some hwnd else None) |> Set.ofList
                    watch.Reconcile live
                wake true (if full then all else Set.empty))
        fallback.Start()

    static member internal VisibleDots(count, state, order:Tab list, direct) =
        if count>0 && order.Length=1 then Set.ofList order
        else BadgeGuess.visible state order direct

    member _.Activated(tab) =
        if state.source=Some tab && not state.dismissed then
            state <- BadgeGuess.activate state tab
            if state.dismissed then render (snapshot())

    member _.TitleChanged(hwnd) =
        let tab = Tab hwnd
        if all.Contains hwnd && strip.hasTabInfo tab && prefix tab<>prefixes.TryFind tab then
            render (snapshot())
            wake true (Set.singleton hwnd)

    member _.Flash(hwnd) =
        if all.Contains hwnd then
            flash <- Some(clock.ElapsedMilliseconds,Tab hwnd)
            wake true (Set.singleton hwnd)

    interface IDisposable with
        member _.Dispose() =
            if Interlocked.Exchange(&disposed,1)=0 then
                fallback.Dispose()
                burst.Dispose()
                scans.Cancel()
                scans.Dispose()
                (watch :> IDisposable).Dispose()
                (reader :> IDisposable).Dispose()
                strip.setWindowUnread Set.empty
