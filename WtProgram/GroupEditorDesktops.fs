namespace Bemo
open System

/// IDs survive renaming and reordering. Only windows with a confirmed shell record
/// can travel, though an ordinary local row may still have no desktop ID.
type EditorDesktops = {
    visible: Guid
    /// Raw Windows names. An empty name uses the localized desktop number.
    tabs: (Guid * string) list
    locations: Map<IntPtr,Guid>
    movable: Set<IntPtr> }

type EditorDesktopMove = {
    /// The original strip, or None for an ungrouped window.
    strip: IntPtr option
    members: IntPtr list
    origin: Guid
    destination: Guid }

/// These two actions change Windows immediately and never enter the draft's undo history.
type EditorDesktopChange =
    | AddDesktop
    | RemoveDesktop of desktop:Guid * fallback:Guid

type EditorDesktopResult =
    | DesktopUpdated of EditorDesktops
    | DesktopChangeFailed

type EditorDesktopManagement =
    (Guid * string) list -> EditorDesktopChange -> Threading.CancellationToken -> (EditorDesktopResult -> unit) -> unit

module EditorDesktopChange =
    /// Windows sends the first desktop's windows right, and the others left.
    let neighbor id tabs =
        match tabs |> List.tryFindIndex(fst >> (=) id) with
        | Some i when tabs.Length>1 -> Some(fst tabs.[if i=0 then 1 else i-1])
        | _ -> None

    let valid action tabs =
        match action with
        | AddDesktop -> not (List.isEmpty tabs) && tabs.Length<256
        | RemoveDesktop(id,next) -> id<>next && neighbor id tabs=Some next

    /// Accept only the requested change. Never substitute a new desktop at the
    /// same index or repeat a write whose result was lost.
    let verify (prior:EditorDesktops) action changed visible tabs =
        let order = List.map fst tabs
        let before = List.map fst prior.tabs
        if not (valid action prior.tabs) || not (List.contains visible order) then None else
        match action with
        | AddDesktop when WindowCloaking.IsConcreteDesktopId changed && not (List.contains changed before) &&
                          order.Length=before.Length+1 && List.filter ((<>) changed) order=before ->
            Some {prior with tabs=tabs;visible=visible}
        | RemoveDesktop(id,next) when changed=id && order=List.filter ((<>) id) before ->
            let locations = prior.locations |> Map.map(fun _ origin -> if origin=id then next else origin)
            Some {prior with tabs=tabs;visible=visible;locations=locations}
        | _ -> None

/// The active page is the editor's usual DesktopDraft. Retain the other pages and
/// the group moves alongside it in every undo snapshot.
type EditorPages = {
    active: Guid
    others: Map<Guid,DesktopDraft>
    /// Original live ownership stays fixed while draft rows change.
    sources: Map<IntPtr,IntPtr option * Guid>
    moves: EditorDesktopMove list }

module EditorPages =
    let single = {visible=Guid.Empty;tabs=[];locations=Map.empty;movable=Set.empty}

    /// Check each live strip once. A mixed or unknown origin disqualifies the
    /// strip. An ineligible sibling on the same desktop can still stay behind.
    let private sources (desktops:EditorDesktops) (draft:DesktopDraft) =
        seq {
            for row in draft.groups do
                match row.group,row.tabs |> List.tryHead |> Option.bind desktops.locations.TryFind with
                | Some strip,Some id when row.tabs |> List.forall(fun h -> desktops.locations.TryFind h=Some id) ->
                    for h in row.tabs do
                        if desktops.movable.Contains h then yield h,(Some strip,id)
                | _ -> ()
            for h in draft.loose do
                match desktops.locations.TryFind h with
                | Some id when desktops.movable.Contains h -> yield h,(None,id)
                | _ -> ()
        } |> Map.ofSeq

    let split (desktops:EditorDesktops) (draft:DesktopDraft) =
        let pageOf h = desktops.locations.TryFind h |> Option.defaultValue desktops.visible
        let onPage id =
            let groups = draft.groups |> List.filter(fun g -> pageOf g.tabs.Head=id)
            let strips = groups |> List.choose(fun g -> g.group) |> Set.ofList
            { groups=groups; loose=draft.loose |> List.filter(fun h -> pageOf h=id)
              closing=draft.closing |> List.filter(fun h -> pageOf h=id)
              manual=draft.manual |> Map.filter(fun strip _ -> strips.Contains strip) }
        if desktops.tabs.IsEmpty then
            draft,{active=desktops.visible;others=Map.empty;sources=Map.empty;moves=[]}
        else
            let pages = desktops.tabs |> List.map(fun (id,_) -> id,onPage id) |> Map.ofList
            pages.[desktops.visible],
            {active=desktops.visible;others=pages.Remove desktops.visible;sources=sources desktops draft;moves=[]}

    let addEmpty id draft (pages:EditorPages) =
        draft,{pages with others=pages.others.Add(id,DesktopDraft.ofDesktop [] [])}

    let select id current pages =
        match pages.others.TryFind id with
        | Some next ->
            next,{pages with active=id;others=(pages.others.Remove id).Add(pages.active,current)}
        | None -> current,pages

    let private merge (drafts:DesktopDraft list) =
        { groups=drafts |> List.collect(fun d -> d.groups)
          loose=drafts |> List.collect(fun d -> d.loose)
          closing=drafts |> List.collect(fun d -> d.closing)
          manual=drafts |> List.collect(fun d -> Map.toList d.manual) |> Map.ofList }

    let combine current pages =
        if pages.others.IsEmpty then current
        else pages.others.Add(pages.active,current) |> Map.toList |> List.map snd |> merge

    /// Windows already moved the live windows. Keep the user's drafts, including
    /// each undo and redo state, and redirect only the moves that are still needed.
    let remove id fallback (original:EditorPages) =
        let route desktop = if desktop=id then fallback else desktop
        let sources = original.sources |> Map.map(fun _ (strip,origin) -> strip,route origin)
        let redirect (move:EditorDesktopMove) =
            let from,target = route move.origin,route move.destination
            if from=target then None else Some {move with origin=from;destination=target}
        fun current (pages:EditorPages) ->
            let drafts = pages.others.Add(pages.active,current)
            let joined = merge [drafts.[fallback];drafts.[id]]
            let remaining = (drafts.Remove id).Add(fallback,joined)
            let active = route pages.active
            remaining.[active],
            {active=active;others=remaining.Remove active;sources=sources;moves=List.choose redirect pages.moves}

    let tabSource pages hwnd current =
        match DesktopDraft.find hwnd current with
        | InGroup _ | Loose -> pages.sources.TryFind hwnd
        | _ -> None

    let movable pages (row:GroupDraft) =
        not row.tabs.IsEmpty && row.tabs |> List.forall pages.sources.ContainsKey

    /// A window may be redirected more than once. Queue only its final destination.
    let private stage members id target pages =
        let chosen = set members
        let rest = pages.moves |> List.choose(fun move ->
            let keep = move.members |> List.filter(chosen.Contains >> not)
            if keep.IsEmpty then None else Some {move with members=keep})
        let moves =
            members |> List.groupBy(fun h -> pages.sources.[h])
            |> List.choose(fun ((strip,origin),windows) ->
                if id=origin then None
                else Some {strip=strip;origin=origin;destination=id;members=windows})
        {pages with others=pages.others.Add(id,target);moves=moves@rest}

    let transfer index id (current:DesktopDraft) pages =
        match current.groups |> List.tryItem index,pages.others.TryFind id with
        | Some row,Some target when movable pages row ->
            let remaining,manual =
                match row.group with
                | Some strip when current.manual.ContainsKey strip ->
                    current.manual.Remove strip,target.manual.Add(strip,current.manual.[strip])
                | _ -> current.manual,target.manual
            let next = {target with groups=target.groups @ [row];manual=manual}
            {current with groups=List.removeAt index current.groups;manual=remaining},
            stage row.tabs id next pages
        | _ -> current,pages

    let transferTab (original:DesktopDraft) hwnd id current pages =
        match tabSource pages hwnd current,pages.others.TryFind id,DesktopDraft.find hwnd current with
        | Some _,Some target,Loose ->
            {current with loose=List.except [hwnd] current.loose},
            stage [hwnd] id {target with loose=target.loose@[hwnd]} pages
        | Some(strip,origin),Some target,InGroup i ->
            let row = current.groups.[i]
            if row.tabs=[hwnd] && strip.IsSome && row.group=strip &&
               original.groups |> List.exists(fun g -> g.group=strip && g.tabs=[hwnd]) then
                transfer i id current pages
            else
                let lifted = DesktopDraft.newGroup hwnd current
                let single = List.last lifted.groups
                // Dragging straight back restores the old pin, stack and split only if
                // the rest of the source still matches. Never overwrite another edit.
                let restore =
                    if origin<>id || strip.IsNone then None else
                    original.groups |> List.tryFind(fun g -> g.group=strip) |> Option.bind(fun old ->
                        let rest = GroupDraft.removeWindow hwnd old
                        target.groups |> List.tryFindIndex((=) rest) |> Option.map(fun index -> index,old))
                let next =
                    match restore with
                    | Some(index,old) -> DesktopDraft.edit index (fun _ -> old) target
                    | None -> {target with groups=target.groups@[single]}
                {lifted with groups=List.take (lifted.groups.Length-1) lifted.groups},
                stage [hwnd] id next pages
        | _ -> current,pages

type EditorDesktopInventory = {
    desktops: EditorDesktops
    identities: Map<IntPtr,int * int> }

/// A stalled Explorer must not hold the editor open, suspend discovery forever or
/// consume another pool thread every time someone tries again.
module EditorDesktopWorker =
    let mutable private busy = 0

    let run milliseconds failure action complete =
        if Threading.Interlocked.CompareExchange(&busy,1,0)<>0 then complete failure
        else
            let ui = InvokerService.invoker
            let source = new Threading.CancellationTokenSource()
            let token = source.Token
            let timeout = ThreadHelper.cancelablePostBack milliseconds (fun () ->
                if not token.IsCancellationRequested then
                    source.Cancel()
                    source.Dispose()
                    complete failure)
            ThreadHelper.queueBackground(fun () ->
                let result =
                    try
                        try if token.IsCancellationRequested then failure else action token
                        with ex ->
                            DebugLog.writef "Desktop operation failed: %s" ex.Message
                            failure
                    finally Threading.Volatile.Write(&busy,0)
                ui.asyncInvoke(fun () ->
                    if not token.IsCancellationRequested then
                        timeout.Dispose()
                        source.Dispose()
                        complete result))

module EditorDesktopInventory =
    let identity hwnd =
        let mutable pid = 0
        let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,tid

    let direct hwnd =
        match WindowCloaking.TryGetDesktopId hwnd with
        | true,id -> Some id
        | _ -> None

    /// Accept only our own proxy chain. Never substitute a remembered desktop or
    /// the one in view for a missing, pinned or ambiguous application record.
    let reported hwnd =
        let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
        if not (TaskbarProxies.contains owner) then direct hwnd else
        let root = WinUserApi.GetWindow(owner,GetWindowConstants.GW_OWNER)
        let proxy = if TaskbarProxies.contains root then root else owner
        match WindowCloaking.TryGetDesktopId hwnd,direct proxy with
        | (true,id),Some target when id=target -> Some target
        | (false,id),Some target when id=Guid.Empty -> Some target
        | _ -> None

    let private readTabs (service:VirtualDesktopSession) (token:Threading.CancellationToken) =
        service.Desktops |> Array.toList |> List.map(fun id ->
            token.ThrowIfCancellationRequested()
            match service.ReadName id with
            | null -> id,defaultArg (VirtualDesktop.describe id |> snd) ""
            | name -> id,name)

    /// Runs off the UI thread. The inventory never retains shell objects.
    let private read (grouped:Set<IntPtr>) handles (token:Threading.CancellationToken) =
        match VirtualDesktopSession.TryOpen() with
        | null -> None
        | service ->
            let tabs = readTabs service token
            let ids = List.map fst tabs
            let identities = handles |> List.distinct |> List.map(fun h -> h,identity h) |> Map.ofList
            let records = identities |> Map.toList |> List.choose(fun (h,(pid,tid)) ->
                token.ThrowIfCancellationRequested()
                match reported h with
                | Some id when pid<>0 && tid<>0 && List.contains id ids && identity h=(pid,tid) ->
                    let proxy = TaskbarProxies.ownsWindow h
                    let ok = WindowInputOwnership.CanShareWithCurrentProcess h &&
                             (if proxy then grouped.Contains h
                              else (grouped.Contains h || (WindowGroupToken.read h).IsNone) && service.CanMoveFrom(h,id,pid,tid))
                    Some(h,id,ok)
                | _ -> None)
            let locations = records |> List.map(fun (h,id,_) -> h,id) |> Map.ofList
            let movable = records |> List.choose(fun (h,_,ok) -> if ok then Some h else None) |> Set.ofList
            Some {desktops={visible=service.Current;tabs=tabs;locations=locations;movable=movable}
                  identities=identities}

    /// An unavailable shell must not prevent someone from opening the local editor.
    let load grouped loose complete =
        EditorDesktopWorker.run 1500 None (read (set grouped) (grouped@loose)) complete

    /// Check the live order and names before writing once, then verify in a fresh session.
    let change (prior:EditorDesktops) action (lifetime:Threading.CancellationToken) complete =
        let write (timeout:Threading.CancellationToken) =
            use linked = Threading.CancellationTokenSource.CreateLinkedTokenSource(lifetime,timeout)
            let token = linked.Token
            let verify changed =
                if changed=Guid.Empty || token.IsCancellationRequested then DesktopChangeFailed else
                match VirtualDesktopSession.TryOpen() with
                | null -> DesktopChangeFailed
                | actual ->
                    match EditorDesktopChange.verify prior action changed actual.Current (readTabs actual token) with
                    | Some updated -> DesktopUpdated updated
                    | None -> DesktopChangeFailed
            match VirtualDesktopSession.TryOpen() with
            | null -> DesktopChangeFailed
            | session when readTabs session token<>prior.tabs || not (EditorDesktopChange.valid action prior.tabs) -> DesktopChangeFailed
            | session ->
                match action with
                | AddDesktop -> verify (session.TryCreate token)
                | RemoveDesktop(id,next) ->
                    if session.TryRemove(id,next,token) then verify id else DesktopChangeFailed
        EditorDesktopWorker.run 3500 DesktopChangeFailed write complete

    /// Reopen on the worker and compare by ID and raw name, never by position or display label.
    let rename id original name (lifetime:Threading.CancellationToken) complete =
        let write (timeout:Threading.CancellationToken) =
            use linked = Threading.CancellationTokenSource.CreateLinkedTokenSource(lifetime,timeout)
            match VirtualDesktopSession.TryOpen() with
            | null -> None
            | session -> session.TryRename(id,original,name,linked.Token) |> Option.ofObj
        EditorDesktopWorker.run 2000 None write complete

/// A click can place the editor on the destination. Moving application windows belongs to Save.
type EditorSwitchShell = {
    current: unit -> Guid option
    editor: unit -> Guid option
    moveEditor: Guid -> bool
    switch: Guid -> Guid -> bool }

module EditorDesktopSwitch =
    /// A pinned editor already belongs to both desktops. Otherwise move only
    /// our own window and recover it if the shell refuses the switch.
    let run (shell:EditorSwitchShell) target (token:Threading.CancellationToken) =
        let read get = try get() with _ -> None
        let place id = try shell.moveEditor id with _ -> false
        match read shell.current with
        | Some source when source<>target && not token.IsCancellationRequested ->
            let location = read shell.editor
            let pinned = Option.exists WindowCloaking.IsPinnedDesktopId
            let attempt = location=Some source && not token.IsCancellationRequested
            let moved = attempt && place target
            // An immediate click can overlap the initial pin.
            let placed = if attempt then read shell.editor else location
            let ready = pinned placed || (moved && placed=Some target)
            let requested =
                if not ready || token.IsCancellationRequested then false
                else
                    try shell.switch source target with _ -> false
            let mutable actual = read shell.current
            // Some shell versions acknowledge the request before publishing the new ID.
            let wait = Diagnostics.Stopwatch.StartNew()
            while requested && actual=Some source && not token.IsCancellationRequested && wait.ElapsedMilliseconds<400L do
                Threading.Thread.Sleep 20
                actual <- read shell.current
            if attempt && not(pinned placed) && actual<>Some target then
                // A timeout can arrive during the public move. Recover this window
                // without issuing a late desktop switch or changing the user's apps.
                match read shell.editor with
                | Some id when id=target -> place source |> ignore
                | None when moved -> place source |> ignore
                | _ -> ()
            actual
        | current -> current

    let request hwnd target (lifetime:Threading.CancellationToken) beforeSwitch complete =
        let identity = EditorDesktopInventory.identity hwnd
        let live() =
            fst identity=WinBaseApi.GetCurrentProcessId() && WinUserApi.IsWindow hwnd &&
            EditorDesktopInventory.identity hwnd=identity && WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=IntPtr.Zero
        let visit (timeout:Threading.CancellationToken) =
            use linked = Threading.CancellationTokenSource.CreateLinkedTokenSource(lifetime,timeout)
            let token = linked.Token
            match VirtualDesktopSession.TryOpen() with
            | null -> None
            | session when not (Array.contains target session.Desktops) -> Some session.Current
            | session ->
                let current() =
                    match session.ReadCurrent() with
                    | id when id<>Guid.Empty -> Some id
                    | _ -> None
                let editor() =
                    if not(live()) then None else
                    match WindowCloaking.TryGetDesktopId hwnd with
                    | true,id -> Some id
                    | false,id when WindowCloaking.IsPinnedDesktopId id -> Some id
                    | _ -> None
                let place id =
                    live() && (id<>target || (not token.IsCancellationRequested && WinUserApi.GetForegroundWindow()=hwnd)) &&
                    WindowCloaking.MoveToDesktop(hwnd,id)
                let show source id =
                    beforeSwitch()
                    not token.IsCancellationRequested && live() && session.TrySwitch(source,id,token)
                if WinUserApi.GetForegroundWindow()<>hwnd then current()
                else run {current=current;editor=editor;moveEditor=place;switch=show} target token
        EditorDesktopWorker.run 2000 None visit complete

type DesktopMoveResult =
    | MovedToDesktop
    | DesktopMoveFailed
    | DesktopMoveIncomplete of Set<IntPtr>

/// All calls run on the same worker. Shell writes have no atomic batch operation.
type DesktopMoveShell = {
    available: Set<Guid>
    location: IntPtr -> Guid option
    eligible: IntPtr -> Guid -> Guid -> bool
    move: IntPtr -> Guid -> Guid -> bool }

/// During normal operation a combined group reports through its taskbar owner.
/// During the actual move each application must have a direct desktop record.
type DesktopMoveProvider = {
    reported: IntPtr -> Guid option
    connect: Threading.CancellationToken -> DesktopMoveShell option }

module EditorDesktopTransfer =
    let private members moves =
        moves |> List.collect(fun row -> row.members |> List.map(fun h -> h,row.origin,row.destination))

    /// Recover only the old strip's membership. A rejected draft may also contain
    /// closes, launches and unrelated edits which must never reach the live groups.
    let private separatedRows (row:GroupDraft) origin location =
        let parts = row.tabs |> List.groupBy(fun h ->
            match location h with
            | Some id -> Choice1Of2 id
            | None -> Choice2Of2 h)
        // Leave the original strip with its home windows, or the largest remaining part.
        let keep,_ = parts |> List.maxBy(fun (key,tabs) -> key=Choice1Of2 origin,tabs.Length)
        parts |> List.choose(fun (key,tabs) ->
            if key=keep then None else
            Some (GroupDraft.normalize {row with group=None;tabs=tabs;pinned=Set.intersect row.pinned (set tabs)}))

    /// Check the entire batch before moving anything. A failed COM call can still
    /// have taken effect, so include the last attempted window in the rollback.
    let run (shell:DesktopMoveShell) (moves:EditorDesktopMove list) =
        let batch = members moves
        let visited = ResizeArray<IntPtr * Guid * Guid>()
        let located hwnd id = try shell.location hwnd=Some id with _ -> false
        let valid (h,src,dst) =
            src<>dst && shell.available.Contains src && shell.available.Contains dst &&
            located h src && shell.eligible h src dst
        let move (h,src,dst) =
            if not(located h src) then false else
            visited.Add(h,src,dst)
            shell.move h src dst
        let success =
            try
                not batch.IsEmpty && (batch |> List.distinctBy(fun (h,_,_) -> h)).Length=batch.Length &&
                List.forall valid batch && List.forall move batch &&
                batch |> List.forall(fun (h,_,dst) -> located h dst)
            with _ -> false
        if success then MovedToDesktop
        else
            for h,src,dst in Seq.rev visited do
                if located h dst then
                    try shell.move h dst src |> ignore with _ -> ()
            let missing = batch |> List.choose(fun (h,src,_) -> if located h src then None else Some h) |> set
            if missing.IsEmpty then DesktopMoveFailed else DesktopMoveIncomplete missing

    /// Release taskbar ownership on each group STA. Never block the main thread on
    /// a group or pass a shell interface between apartments.
    let applyWith provider (inventory:EditorDesktopInventory) (groups:Map<IntPtr,GroupInfo>)
                  (original:DesktopDraft,edited:DesktopDraft) (moves:EditorDesktopMove list)
                  (touched:IntPtr list) (invalidate:IntPtr -> unit) (finished:DesktopMoveResult -> unit) =
        let program = Services.program
        let desktop = Services.desktop
        let batch = members moves
        let all = batch |> List.map(fun (h,_,_) -> h) |> set
        let uncertain = DesktopMoveIncomplete all
        let membersOf (draft:DesktopDraft) strip =
            draft.groups |> List.tryFind(fun row -> row.group=Some strip)
            |> Option.map(fun row -> set row.tabs) |> Option.defaultValue Set.empty
        // A group may send several tabs to different desktops. Release and restore
        // its taskbar owner just once, checking the entire original membership.
        let strips = moves |> List.choose(fun row -> row.strip) |> List.distinct
        let expected = strips |> List.map(fun strip -> strip,membersOf original strip) |> Map.ofList
        let moving = strips |> List.choose groups.TryFind
        let currentStrip strip =
            match groups.TryFind strip with
            | Some group ->
                strip<>IntPtr.Zero && group.hwnd=strip && not group.hasPendingAdds &&
                not group.isExited && not group.isRetiring && group.combiningTurnedTo.IsNone &&
                desktop.groups.any(fun other -> obj.ReferenceEquals(other,group))
            | _ -> false
        let stillLive strip =
            currentStrip strip && set (groups.[strip] :> IGroup).windows.list=expected.[strip]
        let loose = moves |> List.filter(fun row -> row.strip.IsNone) |> List.collect(fun row -> row.members)
        let stable() =
            not desktop.isDragging && List.forall stillLive strips &&
            loose |> List.forall(fun h -> not (desktop.groups.any(fun group -> group.windows.contains((=) h))))
        let matchesSource (row:EditorDesktopMove) =
            let atOrigin h = inventory.desktops.locations.TryFind h=Some row.origin
            not row.members.IsEmpty &&
            match row.strip with
            | None -> row.members |> List.forall(fun h -> List.contains h original.loose && atOrigin h)
            | Some strip -> Set.isSubset (set row.members) expected.[strip] && Set.forall atOrigin expected.[strip]
        let tokenByWindow =
            moving |> List.collect(fun group ->
                (group :> IGroup).windows.list |> List.map(fun h -> h,group.group.groupToken)) |> Map.ofList
        let sameMember h =
            match inventory.identities.TryFind h with
            | Some (pid,tid) -> pid<>0 && tid<>0 && EditorDesktopInventory.identity h=(pid,tid) &&
                                WindowGroupToken.read h=tokenByWindow.TryFind h
            | None -> false
        let valid h = inventory.desktops.movable.Contains h && sameMember h
        let location getId h = if valid h then getId h else None
        let siblings = expected |> Map.values |> Seq.collect id |> Seq.toList
        let otherEdits = siblings@touched |> List.distinct |> List.filter(fun h -> not (all.Contains h))
        let unchanged h =
            match inventory.desktops.locations.TryFind h,inventory.identities.TryFind h with
            | Some original,Some pair ->
                EditorDesktopInventory.identity h=pair && provider.reported h=Some original
            | None,Some (pid,tid) ->
                pid<>0 && tid<>0 && EditorDesktopInventory.identity h=(pid,tid) && not (WindowCloaking.IsCloakedByShell h)
            | _ -> false
        let unchangedEdits (token:Threading.CancellationToken) =
            otherEdits |> List.forall(fun h -> not token.IsCancellationRequested && unchanged h)
        let preflight token =
            if not (unchangedEdits token) then false
            elif moves.IsEmpty then true
            else
                match provider.connect token with
                | None -> false
                | Some shell ->
                    batch |> List.forall(fun (h,src,dst) ->
                        not token.IsCancellationRequested && shell.available.Contains src && shell.available.Contains dst &&
                        location provider.reported h=Some src)
        // The timeout callback can run while Explorer still owns the last write.
        let attempted = Collections.Concurrent.ConcurrentDictionary<IntPtr,unit>()
        let execute (token:Threading.CancellationToken) =
            match provider.connect token with
            | None -> uncertain
            | Some shell ->
                let live h = not token.IsCancellationRequested && valid h
                let direct h = if live h then shell.location h else None
                let move h src dst =
                    if not (live h) then false else
                    attempted.TryAdd(h,()) |> ignore
                    live h && shell.move h src dst
                run {shell with location=direct;move=move} moves
        // The shell may have re-registered a restored button on the wrong desktop.
        // Also recheck the windows that will be closed or edited by the rest of Save.
        let verify result (token:Threading.CancellationToken) =
            let missing =
                batch |> List.choose(fun (h,src,dst) ->
                    let expected = if result=MovedToDesktop then dst else src
                    if not token.IsCancellationRequested && location provider.reported h=Some expected then None else Some h)
            let changed =
                if result=DesktopMoveFailed then [] else
                otherEdits |> List.filter(fun h -> token.IsCancellationRequested || not (unchanged h))
            if missing.IsEmpty && changed.IsEmpty then result
            else DesktopMoveIncomplete (set (missing@changed))

        // Read actual positions independently of the failed validation. Do not issue
        // another shell move after an uncertain write or a partial rollback.
        let recover result missing (responsive:Set<IntPtr>) complete =
            let affected = original.groups |> List.choose(fun row ->
                match row.group with
                | Some strip when responsive.Contains strip && List.exists attempted.ContainsKey row.tabs ->
                    Some(strip,row)
                | _ -> None)
            let read (token:Threading.CancellationToken) =
                let shell = provider.connect token
                affected |> List.collect(fun (_,row) -> row.tabs) |> List.choose(fun h ->
                    if token.IsCancellationRequested || not (sameMember h) then None else
                    try
                        shell |> Option.bind(fun service -> service.location h)
                        |> Option.orElseWith(fun () -> if token.IsCancellationRequested then None else provider.reported h)
                        |> Option.map(fun id -> h,id)
                    with _ -> None) |> Map.ofList
            let reconcile (positions:Map<IntPtr,Guid>) =
                let confirmed = batch |> List.choose(fun (h,src,dst) ->
                    // A timeout after direct verification must not break up a whole group.
                    if result=MovedToDesktop then Some(h,dst)
                    elif Set.contains h missing then None
                    else Some(h,src)) |> Map.ofList
                let separate (strip,row:GroupDraft) =
                    if desktop.isDragging || not (currentStrip strip) then [] else
                    // A sibling may have closed during the write. Never take back a
                    // transferred window or include a new member in this recovery.
                    let survivors = (groups.[strip] :> IGroup).windows.list |> List.filter WinUserApi.IsWindow |> set
                    if survivors.IsEmpty || not (Set.isSubset survivors expected.[strip] && Set.forall sameMember survivors) then [] else
                    let row = {row with tabs=List.filter survivors.Contains row.tabs}
                    let origin = inventory.desktops.locations.[row.tabs.Head]
                    let location h =
                        positions.TryFind h |> Option.orElseWith(fun () ->
                            if attempted.ContainsKey h then confirmed.TryFind h else Some origin)
                    let rows = separatedRows row origin location
                    let leaving = rows |> List.collect(fun g -> g.tabs) |> set
                    for h in leaving do
                        invalidate h
                        positions.TryFind h |> Option.iter (VirtualDesktop.movedTo h)
                    groups.[strip].recoverDesktopMove(survivors,leaving)
                    rows
                let additions = affected |> List.collect separate
                if additions.IsEmpty then complete() else
                let plan = DesktopPlan.make (DesktopDraft.ofDesktop [] []) (DesktopDraft.ofDesktop additions [])
                GroupEditorApply.run plan (fun _ -> complete())
            if affected.IsEmpty then complete()
            else EditorDesktopWorker.run 3000 Map.empty read reconcile
        let together action complete =
            let mutable left = strips.Length
            let mutable ok = true
            let report success =
                ok <- ok && success
                left <- left-1
                if left=0 then complete ok
            if left=0 then complete true
            else for strip in strips do action groups.[strip] strip report
        let restore checkedPositions result =
            let failed = match result with DesktopMoveIncomplete missing -> missing | _ -> Set.empty
            for h,src,dst in batch do
                invalidate h
                // A verified rollback also needs its source ID before a new proxy adopts it.
                if checkedPositions && not (failed.Contains h) && valid h then
                    VirtualDesktop.movedTo h (if result=MovedToDesktop then dst else src)
            let mutable responsive = Set.empty
            let resume (group:GroupInfo) strip next =
                let originalMembers = expected.[strip]
                let confirmed = Set.isEmpty (Set.intersect originalMembers failed)
                let leaving =
                    if result=MovedToDesktop then Set.difference originalMembers (membersOf edited strip)
                    else Set.empty
                group.finishDesktopMove(confirmed,leaving,fun ok ->
                    if ok then responsive <- responsive.Add strip
                    next ok)
            together resume (fun restored ->
                let finish outcome =
                    for group in moving do group.isMovingDesktop <- false
                    // Stage the saved membership before discovery can regroup a tab.
                    try finished outcome
                    finally program.resumeTabMonitoring()
                let complete outcome =
                    let outcome = if outcome=MovedToDesktop && not (stable()) then uncertain else outcome
                    match outcome with
                    | DesktopMoveIncomplete missing ->
                        Set.iter invalidate missing
                        recover result missing responsive (fun () -> finish outcome)
                    | MovedToDesktop ->
                        for strip in strips do
                            if Set.isSubset expected.[strip] (membersOf edited strip) then
                                // A verified whole-group move survives automatic merging.
                                groups.[strip].group.isManual <- true
                                groups.[strip].awaitsGroupingDesktop <- false
                        finish outcome
                    | DesktopMoveFailed -> finish outcome
                if not restored || not (stable()) then complete uncertain
                elif not failed.IsEmpty then complete result
                else EditorDesktopWorker.run 3000 uncertain (verify result) complete)
        let prepare (group:GroupInfo) strip next = group.prepareDesktopMove(expected.[strip],next)
        if moves.IsEmpty && otherEdits.IsEmpty then finished MovedToDesktop
        elif not (List.forall matchesSource moves) || all.Count<>batch.Length || not (stable()) then finished DesktopMoveFailed
        else
            EditorDesktopWorker.run 3000 false preflight (fun ready ->
                if not ready || not (stable()) || moving |> List.exists(fun group -> group.isMovingDesktop) then finished DesktopMoveFailed
                elif moves.IsEmpty then finished MovedToDesktop
                else
                    program.suspendTabMonitoring()
                    for group in moving do group.isMovingDesktop <- true
                    together prepare (fun prepared ->
                        if not prepared || not (stable()) then restore false DesktopMoveFailed
                        else EditorDesktopWorker.run 10000 uncertain execute (restore true)))

    let apply (inventory:EditorDesktopInventory) groups drafts moves touched invalidate finished =
        let connect token =
            match VirtualDesktopSession.TryOpen() with
            | null -> None
            | service ->
                let eligible h src dst =
                    let pid,tid = inventory.identities.[h]
                    service.CanMove(h,src,dst,pid,tid)
                let move h src dst =
                    let pid,tid = inventory.identities.[h]
                    service.TryMove(h,src,dst,pid,tid,token)
                Some {available=set service.Desktops;location=EditorDesktopInventory.direct;eligible=eligible;move=move}
        let provider = {connect=connect;reported=EditorDesktopInventory.reported}
        applyWith provider inventory groups drafts moves touched invalidate finished
