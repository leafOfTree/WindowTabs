namespace Bemo

open System
open System.Diagnostics.Eventing.Reader
open System.Windows.Automation
open System.Threading.Tasks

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

    /// Limit simultaneous scans across groups without queuing work for closed windows.
    let private slots = new Threading.SemaphoreSlim(2)

    /// UI Automation can block. Consume results only on the group's timer, one query at a time.
    let poll hwnd pid =
        let mutable pending : Task<bool option> option = None
        let mutable last = false
        let clock = Diagnostics.Stopwatch.StartNew()
        let mutable started = -12000L
        let mutable seen = 0L
        fun active ->
            let now = clock.ElapsedMilliseconds
            match pending with
            | Some request when request.IsCompleted ->
                match request.Result with
                | Some value when now-started<5000L ->
                    last <- value
                    seen <- now
                | _ -> ()
                pending <- None
            | _ -> ()
            if now-seen>=5000L then last <- false
            let interval = if active || last then 1200L else 12000L
            if pending.IsNone && now-started>=interval && slots.Wait(0) then
                started <- now
                pending <- Some(Task.Run<bool option>(fun () ->
                    try
                        try if Win32Helper.GetWindowProcessId(hwnd)=pid then scan hwnd else None
                        with _ -> None
                    finally slots.Release() |> ignore))
            last

/// Inference is local to the lifetime of one native taskbar button.
module BadgeGuess =
    type State = {
        count: int
        source: Tab option
        known: Tab option
        counts: Map<Tab,int>
        direct: Set<Tab>
        missed: int
    }

    let initial = {count=0;source=None;known=None;counts=Map.empty;direct=Set.empty;missed=0}

    let private unreadCount =
        Text.RegularExpressions.Regex(
            @"\A([0-9]{1,9})\+?(?: unread (?:notification|message)s?| unread| *条未读(?:消息|通知))\z",
            Text.RegularExpressions.RegexOptions.IgnoreCase ||| Text.RegularExpressions.RegexOptions.CultureInvariant)

    let parse (text:string) =
        if String.IsNullOrWhiteSpace text then None
        else
            let m = unreadCount.Match(text.Trim())
            if m.Success then Some(Int32.Parse m.Groups.[1].Value) else None

    let unique (tabs:Set<Tab>) =
        if tabs.Count=1 then Some(Set.minElement tabs) else None

    /// Explorer shows one overlay at a time. A smaller count can be a new sender
    /// or an older overlay resurfacing after the most recent sender cleared it.
    let update (previous:State) (order:Tab list) (explicit:Set<Tab>) (reading:int option) (hint:Tab option) =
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
        let old = Option.filter valid previous.source
        let clue = if changed then Option.filter valid hint else None
        let confirmed = unique direct
        let separate =
            old |> Option.filter(fun tab ->
                not (direct.Contains tab) && history.ContainsKey tab &&
                not (previous.direct.Contains tab) && not previous.direct.IsEmpty)
        let source =
            if count<=0 || order.Length<2 then None
            elif clue.IsSome then clue
            elif changed && returning.IsSome then returning
            elif not changed && separate.IsSome then separate
            elif not direct.IsEmpty then confirmed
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
            | Some tab when clue.IsSome || confirmed=Some tab -> history.Add(tab,count)
            | _ -> history
        {count=count;source=source;known=known;counts=counts;direct=direct;missed=missed}

    let private readButton id =
        let shell = WinUserApi.FindWindow("Shell_TrayWnd",IntPtr.Zero)
        if shell=IntPtr.Zero then None
        else
            let root = AutomationElement.FromHandle shell
            let button = root.FindFirst(TreeScope.Descendants,PropertyCondition(AutomationElement.AutomationIdProperty,"Appid: "+id))
            if isNull button then None else parse button.Current.HelpText

    /// Match only registered IDs of group members, and only on a changed positive count.
    let private recentToast (windows:(IntPtr*int) list) =
        try
            let ids =
                windows |> List.choose(fun (hwnd,pid) ->
                    if Win32Helper.GetWindowProcessId(hwnd)<>pid then None
                    else
                        let id = AppIcons.AppIdOfWindowProcess hwnd
                        if String.IsNullOrWhiteSpace id || id.IndexOfAny([|'\'';'<';'>'; '[';']'|])>=0 then None
                        else Some(id,Tab hwnd))
            if ids.IsEmpty then None
            else
                let terms = ids |> List.map(fun (id,_) -> "Data[@Name='AppUserModelId']='"+id+"'") |> String.concat " or "
                let filter = "*[System[Provider[@Name='Microsoft-Windows-PushNotifications-Platform'] and EventID=2418 and TimeCreated[timediff(@SystemTime)<=3000]] and EventData[("+terms+")]]"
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
                            let matching = ids |> List.choose(fun (key,tab) -> if key=id then Some tab else None)
                            read (remaining-1) (Set.union found (Set.ofList matching))
                        else read (remaining-1) found
                read 8 Set.empty
        with _ -> None

    /// Keep UI Automation and the optional metadata query off the group STA.
    let create id windows =
        let mutable state = initial
        let mutable flashing = Set.empty
        let mutable recent = None
        let mutable pending : Task<int option * Tab option> option = None
        let clock = Diagnostics.Stopwatch.StartNew()
        let start previous =
            pending <- Some(Task.Run<int option * Tab option>(fun () ->
                try
                    let number = readButton id
                    let hint =
                        match number with
                        | Some value when value>0 && value<>previous -> recentToast windows
                        | _ -> None
                    number,hint
                with _ -> None,None))
        start 0
        fun order explicit attention ->
            let now = clock.ElapsedMilliseconds
            let fresh = Set.difference attention flashing
            if not fresh.IsEmpty then recent <- unique fresh |> Option.map(fun tab -> now,tab)
            flashing <- attention
            let reading,toast =
                match pending with
                | Some t when t.IsCompleted -> pending <- None; t.Result
                | _ -> None,None
            let hint =
                match toast,recent with
                | Some tab,_ -> Some tab
                | _,Some(at,tab) when now-at<3000L -> Some tab
                | _ -> None
            let previous = state
            state <- update state order explicit reading hint
            if state.count<>previous.count then recent <- None
            if pending.IsNone then start state.count
            state.source,state.count>0
