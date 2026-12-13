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
        let mutable button : AutomationElement = null
        let roots = Collections.Generic.Dictionary<IntPtr,AutomationElement * AutomationPropertyChangedEventHandler>()
        let alive() = Volatile.Read(&closed)=0
        let handler target =
            AutomationPropertyChangedEventHandler(fun _ args ->
                if alive() && BadgeGuess.countChanged args.OldValue args.NewValue then
                    Volatile.Read(&deliver) target)
        let overlay = handler None
        let remove element callback =
            if not (isNull element) then
                try Automation.RemoveAutomationPropertyChangedEventHandler(element,callback)
                with _ -> ()
        let bind() =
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
            for hwnd,pid in windows do
                if alive() && not(roots.ContainsKey hwnd) && Win32Helper.GetWindowProcessId(hwnd)=pid then
                    try
                        let root = AutomationElement.FromHandle hwnd
                        let changed = handler (Some hwnd)
                        // Only subscribe to the window's own status, never its entire document.
                        Automation.AddAutomationPropertyChangedEventHandler(root,TreeScope.Element,changed,
                            AutomationElement.ItemStatusProperty,AutomationElement.HelpTextProperty)
                        roots.Add(hwnd,(root,changed))
                    with _ -> ()

        member _.Reconcile() =
            if alive() && Interlocked.Exchange(&queued,1)=0 then
                queue.Value.Add(fun () ->
                    try if alive() then bind()
                    finally Volatile.Write(&queued,0))

        interface IDisposable with
            member _.Dispose() =
                if Interlocked.Exchange(&closed,1)=0 then
                    // Release the group even if a provider delays unsubscription.
                    Volatile.Write(&deliver,ignore)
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
    let all = windows |> List.map fst |> Set.ofList
    let prefix tab =
        let info = strip.tabInfo tab
        let length = if info.isRenamed then 0 else TabUnread.prefixLength info.text
        if length>0 then Some(info.text.Substring(0,length)) else None
    let snapshot() =
        let order = strip.zorder.list |> List.filter(fun (Tab hwnd as tab) ->
            all.Contains hwnd && owns hwnd && strip.hasTabInfo tab)
        prefixes <- order |> List.choose(fun tab -> prefix tab |> Option.map(fun value -> tab,value)) |> Map.ofList
        order,Set.ofSeq prefixes.Keys

    let render (order,marked) reading hint =
        let direct = Set.union detected marked |> Set.filter(fun tab -> List.contains tab order)
        state <- BadgeGuess.update state order direct reading hint
        let source =
            if state.count>0 && all.Count=1 then List.tryHead order
            else state.source
        strip.setWindowUnread (match source with Some tab -> direct.Add tab | None -> direct)

    // Direct evidence can update immediately, without treating an unrelated event
    // as a successful taskbar read or advancing the missed-reading counter.
    let renderDirect current =
        let missed = state.missed
        render current (Some state.count) None
        state <- { state with missed=missed }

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
                let! result = WindowUnread.read hwnd pid alive
                if alive() then
                    dispatcher.Post(fun () ->
                        if alive() then
                            probing <- probing.Remove hwnd
                            let tab = Tab hwnd
                            if result.IsNone && detected.Contains tab && not(retrying.Contains hwnd) then
                                retrying <- retrying.Add hwnd
                                requested <- requested.Add hwnd
                                schedule 500
                            else
                                retrying <- retrying.Remove hwnd
                                let marked = result=Some true && owns hwnd
                                if marked<>detected.Contains tab then
                                    detected <- if marked then detected.Add tab else detected.Remove tab
                                    renderDirect (snapshot())
                            if again.Contains hwnd then
                                again <- again.Remove hwnd
                                scan (hwnd,pid))
            })

    let apply (reading,toast) =
        let hint =
            match toast,flash with
            | Some tab,_ -> Some tab
            | _,Some(at,tab) when clock.ElapsedMilliseconds-at<3000L -> Some tab
            | _ -> None
        let previous = state.count
        render (snapshot()) reading hint
        if previous<>state.count then flash <- None
        // Empty HelpText can be a clear or a transient gap. Confirm it promptly
        // without waiting for four full fallback periods.
        if reading.IsNone && state.count>0 then schedule 500

    let reader = new LatestWork<int option * Tab option>(dispatcher,apply,ignore,fun _ -> apply (None,None))
    let read() =
        let previous = state.count
        reader.Request(fun _ ->
            let button = BadgeGuess.findButton id
            let reading = if isNull button then None else BadgeGuess.parse button.Current.HelpText
            let toast =
                match reading with
                | Some n when n>0 && n<>previous -> BadgeGuess.recentToast windows
                | _ -> None
            reading,toast)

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
                read()
                for (hwnd,_) as window in windows do
                    if batch.Contains hwnd then scan window)
        fallback.Tick.Add(fun _ ->
            if fallback.Interval=520 then
                fallback.Interval <- 15000
                settle()
            if alive() then
                watch.Reconcile()
                wake true all)
        fallback.Start()

    member _.TitleChanged(hwnd) =
        let tab = Tab hwnd
        if all.Contains hwnd && strip.hasTabInfo tab && prefix tab<>prefixes.TryFind tab then
            renderDirect (snapshot())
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
                (watch :> IDisposable).Dispose()
                (reader :> IDisposable).Dispose()
                strip.setWindowUnread Set.empty
