namespace Bemo

open System
open System.Diagnostics.Eventing.Reader
open System.Windows.Automation

/// The taskbar overlay belongs to the group. Only trust a window's own explicit unread count.
module TabUnread =
    let private prefix =
        Text.RegularExpressions.Regex(
            @"^(?:\[[1-9][0-9]{0,8}\+?(?: unread(?: (?:messages?|notifications?))?| 条未读消息)\]|\([1-9][0-9]{0,8}\+?(?: unread(?: (?:messages?|notifications?))?| 条未读消息)\)) +",
            Text.RegularExpressions.RegexOptions.IgnoreCase ||| Text.RegularExpressions.RegexOptions.CultureInvariant)
    let prefixLength (text:string) =
        if String.IsNullOrEmpty text || (text.[0]<>'[' && text.[0]<>'(') then 0
        else prefix.Match(text).Length

/// Only use status exposed by this window. The group overlay cannot identify a sender.
module WindowUnread =
    open System.Windows.Automation

    let private status =
        Text.RegularExpressions.Regex(
            @"\A(?:[1-9][0-9]{0,8}\+? unread(?: messages?| notifications?)?|[1-9][0-9]{0,8}\+? *条未读(?:消息|通知))\z",
            Text.RegularExpressions.RegexOptions.IgnoreCase ||| Text.RegularExpressions.RegexOptions.CultureInvariant)
    let hasCount text = not(String.IsNullOrEmpty text) && status.IsMatch(text)

    /// A navigation list item must start with a status followed by an actionable control.
    let private isRowMarker (marker:AutomationElement) =
        let walker = TreeWalker.ControlViewWalker
        let rec inItem (node:AutomationElement) depth =
            if isNull node || depth=0 then false
            elif node.Current.ControlType=ControlType.ListItem then true
            elif node.Current.ControlType=ControlType.Group then inItem (walker.GetParent node) (depth-1)
            else false
        let action = walker.GetNextSibling marker
        isNull (walker.GetPreviousSibling marker) && not(isNull action) &&
        (action.Current.ControlType=ControlType.Button || action.Current.ControlType=ControlType.Hyperlink) &&
        inItem (walker.GetParent marker) 5

    let private scan hwnd =
        let window = AutomationElement.FromHandle(hwnd)
        if hasCount window.Current.ItemStatus || hasCount window.Current.HelpText then Some true
        else
            let oneOf prop (names:string[]) =
                OrCondition(names |> Array.map(fun name -> PropertyCondition(prop,name) :> Condition))
            let navigation = oneOf AutomationElement.LocalizedControlTypeProperty [|"navigation";"导航";"导航栏";"導覽"|]
            let marker =
                AndCondition(PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                             oneOf AutomationElement.NameProperty [|"Unread";"未读";"未讀"|])
            window.FindAll(TreeScope.Descendants,navigation)
            |> Seq.cast<AutomationElement>
            |> Seq.exists(fun nav ->
                nav.FindAll(TreeScope.Descendants,marker)
                |> Seq.cast<AutomationElement>
                |> Seq.exists isRowMarker)
            |> Some

    let private slots = new Threading.SemaphoreSlim(2)

    /// Cancellation can remove a waiter but cannot interrupt a native provider.
    /// Keep its slot until it returns and discard answers past the deadline.
    let tryScan (gate:Threading.SemaphoreSlim) (cancel:Threading.CancellationToken) (timeoutMs:int) probe = async {
        let elapsed = Diagnostics.Stopwatch.StartNew()
        if cancel.IsCancellationRequested then return None
        else
            try
                let! acquired = gate.WaitAsync(timeoutMs,cancel) |> Async.AwaitTask
                if not acquired then return None
                else
                    try
                        if cancel.IsCancellationRequested || elapsed.ElapsedMilliseconds>=int64 timeoutMs then return None
                        else
                            let result = probe()
                            return if cancel.IsCancellationRequested || elapsed.ElapsedMilliseconds>=int64 timeoutMs then None else result
                    finally
                        try gate.Release() |> ignore with :? ObjectDisposedException -> ()
            with
            | :? OperationCanceledException -> return None
            | :? ObjectDisposedException -> return None
    }

    let internal read hwnd pid cancel =
        tryScan slots cancel 5000 (fun () ->
            try
                if Win32Helper.GetWindowProcessId(hwnd)=pid then scan hwnd else None
            with _ -> None)

/// Inference is local to the lifetime of one native taskbar button.
module BadgeGuess =
    type State = {
        count: int
        source: Tab option
        known: Tab option
        counts: Map<Tab,int>
        missed: int
        confirmed: Tab option
        dismissed: bool
    }

    let initial = {count=0;source=None;known=None;counts=Map.empty;missed=0;confirmed=None;dismissed=false}

    let private unreadCount =
        Text.RegularExpressions.Regex(
            @"\A([0-9]{1,9})\+?(?: unread (?:notification|message)s?| unread| *条未读(?:消息|通知))\z",
            Text.RegularExpressions.RegexOptions.IgnoreCase ||| Text.RegularExpressions.RegexOptions.CultureInvariant)

    let parse (text:string) =
        if String.IsNullOrWhiteSpace text then None
        else
            let m = unreadCount.Match(text.Trim())
            if m.Success then Some(Int32.Parse m.Groups.[1].Value) else None

    /// Explorer also reports writes of the same value when releasing a proxy overlay.
    let countChanged (before:obj) (after:obj) =
        let number (value:obj) = match value with :? string as text -> parse text | _ -> None
        not (Object.Equals(before,after)) && number before<>number after

    let unique (tabs:Set<Tab>) =
        if tabs.Count=1 then Some(Set.minElement tabs) else None

    let private backed state tab = state.counts.TryFind tab=Some state.count

    /// A visit acknowledges only the estimate for this count. Keep the shell's
    /// count and sender history so the next read cannot recreate the same guess.
    let activate state tab =
        if state.source=Some tab && state.confirmed<>Some tab then {state with dismissed=true}
        else state

    /// A window marker can hide a positional guess, but cannot transfer another
    /// window's confirmed count. Only taskbar reads change the attribution history.
    let visible state order (direct:Set<Tab>) =
        match state.source with
        | Some tab when List.contains tab order && (direct.IsEmpty || backed state tab) &&
                        (not state.dismissed || state.confirmed=Some tab) -> direct.Add tab
        | _ -> direct

    /// Explorer shows one overlay at a time. A smaller count can be a new sender
    /// or an older overlay resurfacing after the most recent sender cleared it.
    let updateWithFlash (previous:State) (order:Tab list) (explicit:Set<Tab>) (reading:int option) (hint:Tab option) flash =
        let valid tab = List.contains tab order
        let direct = Set.filter valid explicit
        let known =
            if direct.IsEmpty then Option.filter valid previous.known
            else unique direct
        let missed = if reading.IsSome then 0 else min 4 (previous.missed+1)
        let count = if missed>=4 then 0 else defaultArg reading previous.count
        let changed = count<>previous.count
        let history = previous.counts |> Map.filter(fun tab _ -> valid tab)
        let returning =
            history |> Map.toSeq |> Seq.choose(fun (tab,n) -> if n=count then Some tab else None)
            |> Set.ofSeq |> unique
        // Several direct markers temporarily suppress the estimate. When one
        // clears, keep the unique owner of an unchanged count if we knew it.
        let old =
            match Option.filter valid previous.source with
            | None when not changed -> returning
            | source -> source
        let toast = if changed then Option.filter valid hint else None
        let clue = if changed && toast.IsNone then Option.filter valid flash else toast
        let marker = unique direct
        let separate = old |> Option.filter(fun tab -> not (direct.Contains tab) && backed previous tab)
        let source =
            if count<=0 || order.Length<2 then None
            elif clue.IsSome then clue
            elif changed && returning.IsSome then returning
            elif not changed && separate.IsSome then separate
            elif not direct.IsEmpty then marker
            elif old.IsSome then old
            elif known.IsSome then known
            else
                match order with
                | [_;behind] when previous.count=0 -> Some behind
                | _ -> None
        // Only learn counts backed by evidence. Positional guesses must not train later guesses.
        let counts =
            match source with
            | None when count=0 || order.Length<2 -> Map.empty
            | Some tab when reading.IsSome && (clue.IsSome || marker=Some tab) -> history.Add(tab,count)
            | _ -> history
        // Flash and past counts help rank senders. Only a matching notification
        // or this window's unread marker confirms the current count.
        let confirmed =
            match source with
            | Some tab when reading.IsSome && (toast=Some tab || marker=Some tab) -> Some tab
            | _ when changed -> None
            | _ -> Option.filter valid previous.confirmed
        {count=count;source=source;known=known;counts=counts;missed=missed
         confirmed=confirmed;dismissed=previous.dismissed && not changed}

    let update previous order explicit reading hint =
        updateWithFlash previous order explicit reading hint None

    let fallbackMs = 5000

    /// Check the button more often than the accessibility trees of all members.
    let refreshMembers tick = tick % 3 = 0

    /// A silent overlay can date back to the last successful button check.
    /// Allow for timer drift, but never search an entire sleep or Explorer outage.
    let toastWindowMs fallback elapsedMs =
        if fallback then int (max 3000L (min (int64 fallbackMs+2000L) elapsedMs))
        else 3000

    let internal safeToastId (id:string) =
        not(String.IsNullOrWhiteSpace id) && id.IndexOfAny([|'\'';'"';'&';'<';'>';'[';']'|])<0

    let internal findButton id =
        let condition = PropertyCondition(AutomationElement.AutomationIdProperty,"Appid: "+id)
        let findIn hwnd =
            if hwnd=IntPtr.Zero then null
            else
                try
                    let root = AutomationElement.FromHandle hwnd
                    if isNull root then null else root.FindFirst(TreeScope.Descendants,condition)
                with _ -> null
        match findIn (WinUserApi.FindWindow("Shell_TrayWnd",IntPtr.Zero)) with
        | null ->
            let rec searchSecondary prev =
                let tray = WinUserApi.FindWindowEx(IntPtr.Zero,prev,"Shell_SecondaryTrayWnd",null)
                if tray=IntPtr.Zero then null
                else
                    match findIn tray with
                    | null -> searchSecondary tray
                    | hit -> hit
            searchSecondary IntPtr.Zero
        | hit -> hit

    /// Match only registered IDs of group members, and only on a changed positive count.
    let internal recentToast (windows:(IntPtr*int) list) (windowMs:int) =
        try
            let ids =
                windows |> List.choose(fun (hwnd,pid) ->
                    if Win32Helper.GetWindowProcessId(hwnd)<>pid then None
                    else
                        let id = AppIcons.AppIdOfWindowProcess hwnd
                        if safeToastId id then Some(id,Tab hwnd) else None)
            if ids.IsEmpty then None
            else
                let terms = ids |> List.map(fun (id,_) -> "Data[@Name='AppUserModelId']='"+id+"'") |> String.concat " or "
                let filter = "*[System[Provider[@Name='Microsoft-Windows-PushNotifications-Platform'] and EventID=2418 and TimeCreated[timediff(@SystemTime)<="+string windowMs+"]] and EventData[("+terms+")]]"
                let query = EventLogQuery("Microsoft-Windows-PushNotification-Platform/Operational",PathType.LogName,filter)
                query.ReverseDirection <- true
                use reader = new EventLogReader(query)
                let rec read remaining found =
                    if remaining=0 then None
                    else
                        use record = reader.ReadEvent(TimeSpan.FromMilliseconds(100.))
                        if isNull record then unique found
                        elif record.Version.GetValueOrDefault()=0uy && record.Properties.Count>=2 &&
                             String.Equals(record.Properties.[1].Value :?> string,"toast",StringComparison.OrdinalIgnoreCase) then
                            let id = record.Properties.[0].Value :?> string
                            let matching = ids |> List.choose(fun (key,tab) -> if String.Equals(key,id,StringComparison.OrdinalIgnoreCase) then Some tab else None)
                            read (remaining-1) (Set.union found (Set.ofList matching))
                        else read (remaining-1) found
                read 8 Set.empty
        with _ -> None
