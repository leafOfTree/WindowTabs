namespace Bemo
open System
open Bemo.Win32

/// One ordinary window or one strip. A split and its parked panes share a minimize state.
type FocusFrame = {
    handles:IntPtr list
    minimized:bool
    mayHide:bool
    change:bool -> unit
    restoreOnExit:bool -> unit
    present:bool -> IntPtr -> unit }

module FocusDesktop =

    // Discovery can report destruction before the strip publishes its shorter member list.
    let private liveMembers handles = List.filter WinUserApi.IsWindow handles

    let private raiseWithoutActivation hwnd =
        WinUserApi.SetWindowPos(hwnd,WindowHandleTypes.HWND_TOP,0,0,0,0,
            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_ASYNCWINDOWPOS) |> ignore

    let private showWindow hwnd minimized =
        let cmd = if minimized then ShowWindowCommands.SW_SHOWMINNOACTIVE else ShowWindowCommands.SW_SHOWNOACTIVATE
        WinUserApi.ShowWindowAsync(hwnd,cmd) |> ignore

    let private loose hwnd =
        let window = OS().windowFromHwnd hwnd
        { handles=[hwnd]; minimized=window.isMinimized; mayHide=not window.isTopMost
          change=showWindow hwnd
          restoreOnExit=showWindow hwnd
          present=fun active hwnd ->
              raiseWithoutActivation hwnd
              if active then window.setForegroundOrRestore(true) }

    let private grouped (info:GroupInfo) handles =
        let members = Set.ofList handles
        let post run =
            info.invokeGroup(fun () ->
                // Never minimize a newly joined window on a stale request.
                if not info.isExited && not info.isRetiring && set (liveMembers info.group.windows.items.list)=members then
                    info.cancelSwitchRetry()
                    run info.group)
        let minimized = handles |> List.forall WinUserApi.IsIconic
        { handles=handles; minimized=minimized
          mayHide=handles |> List.forall(fun hwnd -> not(WinUserApi.IsIconic hwnd || OS().windowFromHwnd(hwnd).isTopMost))
          change=fun minimize -> post(fun group -> if minimize then group.minimizeAll() else group.restoreAll())
          restoreOnExit=fun minimized ->
              // Destruction cancels the placement queue. Restore after native owners are
              // detached, while the group STA is still alive and can verify each window.
              let expected = handles |> List.map(fun hwnd -> hwnd,WindowIdentity.stamp hwnd)
              post(fun group ->
                  group.addExitPreparation(fun finish ->
                      try
                          for hwnd,stamp in expected do
                              if stamp<>0L && WindowIdentity.stamp hwnd=stamp && WinUserApi.IsWindowVisible hwnd then
                                  showWindow hwnd minimized
                      finally finish()))
          present=fun active hwnd -> post(fun group -> group.presentTab(hwnd,active)) }

    let eligible hwnd =
        WinUserApi.IsWindowVisible hwnd && WinUserApi.IsWindowEnabled hwnd &&
        not (OS().windowFromHwnd(hwnd).pid.isCurrentProcess) && not (WindowCloaking.IsCloakedByShell hwnd)

    /// Read native order once, without building the switcher's search index. On exit, only
    /// revisit windows we changed. Their titles, enabled state or virtual desktop may have changed.
    let frames (restoring:Set<IntPtr> option) =
        let os = OS()
        let ordered = Win32Helper.GetWindowsInZOrder()
        let depths = WindowOrder.ranks ordered
        let depth hwnd = depths.tryFind(hwnd).def(Int32.MaxValue)
        let groups =
            Services.desktop.groups.list |> List.map(fun group -> group,liveMembers group.windows.list)
        let owners = groups |> List.collect snd |> List.countBy id |> Map.ofList
        let eligible hwnd =
            match restoring with
            | Some owned -> owned.Contains hwnd && WinUserApi.IsWindowVisible hwnd
            | None -> eligible hwnd
        let strips =
            groups |> List.choose(function
                | (:? GroupInfo as info),handles when not handles.IsEmpty && not info.isExited && not info.isRetiring &&
                                                       handles |> List.forall(fun h -> owners.[h]=1 && eligible h) ->
                    Some(grouped info (List.sortBy depth handles))
                | _ -> None)
        let independent hwnd =
            if owners.ContainsKey hwnd || TaskbarProxies.contains hwnd || not(eligible hwnd) then false
            elif restoring.IsSome then true
            else
                let window = os.windowFromHwnd hwnd
                window.isAltTabWindow && window.className<>"Windows.UI.Core.CoreWindow" &&
                (match window.text with "" | "Microsoft Text Input Application" -> false | _ -> true) &&
                WindowTags.selectable Services.filter hwnd
        let windows = ordered |> Array.filter independent |> Array.map loose |> Array.toList
        (strips @ windows) |> List.sortBy(fun frame -> depth frame.handles.Head)

    let tagWindows() = frames None |> List.collect(fun frame -> frame.handles)

    let stamp hwnd =
        WindowCustomizations.identity hwnd |> Option.map(fun (_,_,stamp) -> stamp)

    /// A tab identifies the whole frame. Keep the clicked tab in front.
    let group hwnd (frames:FocusFrame list) =
        frames |> List.tryFind(fun frame -> List.contains hwnd frame.handles)
        |> Option.map(fun frame -> hwnd :: List.filter ((<>) hwnd) frame.handles)
        |> Option.defaultValue []

    let matching (wanted:Set<IntPtr>) frames =
        frames |> List.choose(fun frame ->
            frame.handles |> List.tryFind wanted.Contains |> Option.map(fun hwnd -> frame,hwnd))

    let show afterFocus matches =
        let primary = matches |> List.tryHead |> Option.map snd
        for frame,hwnd in List.rev matches do
            if frame.minimized || afterFocus then frame.change false
            frame.present (Some hwnd=primary) hwnd

/// The requested tab and all sibling panes take part in the same native frame.
type FocusMaskOrder = {
    requested:Set<IntPtr>
    selected:Set<IntPtr>
    others:Set<IntPtr> }

type private FocusChange = {
    stamp:int64
    original:bool
    requested:bool
    sawMinimize:bool }

/// Retain the source of each selection so overlapping windows can belong to
/// several removable chips. Membership is a snapshot of live windows at selection.
type FocusPart = {
    source:FocusTarget
    stamped:(IntPtr * int64) list }

/// Main STA only. Reconcile whole frames and remember just our own reversible changes.
type FocusMode(readFrames:Set<IntPtr> option -> FocusFrame list, identify:IntPtr -> int64 option,
               currentStamp:IntPtr -> int64, setMask:FocusMaskOrder option -> unit) =
    let changed = Event<unit>()
    let mutable parts : FocusPart list = []
    let mutable altered : Map<IntPtr,FocusChange> = Map.empty
    let mutable masked = false
    let mutable active = false
    let mutable primaryTarget = IntPtr.Zero
    let mutable selectedHandles = Set.empty
    let same hwnd stamp = currentStamp hwnd=stamp
    let members() = parts |> List.collect(fun part -> part.stamped |> List.map fst) |> List.distinct
    let prune keep selections =
        selections |> List.choose(fun part ->
            let live = part.stamped |> List.filter(fun (hwnd,stamp) -> keep hwnd && same hwnd stamp)
            if live.IsEmpty then None else Some {part with stamped=live})
    let clearShade() =
        if masked then
            masked <- false
            setMask None
    let owned frame =
        let values = frame.handles |> List.choose(fun hwnd ->
            altered.TryFind hwnd |> Option.bind(fun change ->
                if same hwnd change.stamp then Some(change.original,change.requested) else None))
        if values.Length=frame.handles.Length then
            match List.distinct values with [value] -> Some value | _ -> None
        else None
    let forget frame =
        for hwnd in frame.handles do altered <- altered.Remove hwnd
    let set frame minimized =
        match owned frame with
        | Some(original,requested) ->
            // Commands can outrun the native window. Retain the last request even on undo
            // until it has taken effect, so three quick switches cannot lose the last one.
            if requested<>minimized then
                for hwnd in frame.handles do
                    altered <- altered.Add(hwnd,{altered.[hwnd] with requested=minimized; sawMinimize=false})
                frame.change minimized
            elif original=requested && frame.minimized=original then forget frame
        | None when frame.minimized<>minimized && (not minimized || frame.mayHide) ->
            let ids = frame.handles |> List.choose(fun hwnd -> identify hwnd |> Option.map(fun stamp -> hwnd,stamp))
            if ids.Length=frame.handles.Length then
                for hwnd,stamp in ids do
                    altered <- altered.Add(hwnd,{stamp=stamp; original=frame.minimized; requested=minimized; sawMinimize=false})
                frame.change minimized
        | _ -> ()

    // Tab menus read this flag from their own STA. All session data stays on the main STA.
    member _.Active = Threading.Volatile.Read(&active)
    member _.Changed = changed.Publish
    member _.Parts = parts
    /// Match a checked group by its live members, regardless of which tab started focus.
    member _.GroupSources =
        parts |> List.choose(fun part ->
            match part.source with
            | FocusGroup _ when part.stamped |> List.forall(fun (hwnd,stamp) -> same hwnd stamp) ->
                Some(part.stamped |> List.map fst |> Set.ofList,part.source)
            | _ -> None) |> Map.ofList
    member _.Targets = members() |> List.sortBy((<>) primaryTarget)
    member _.Masked = masked

    member _.Stop(?shutdown:bool) =
        if active then
            Threading.Volatile.Write(&active,false)
            parts <- []
            selectedHandles <- Set.empty
            try
                clearShade()
                if not altered.IsEmpty then
                    let ownedHandles = altered |> Map.toSeq |> Seq.map fst |> Set.ofSeq
                    for frame in readFrames (Some ownedHandles) |> List.rev do
                        match owned frame with
                        | Some(original,requested) when original<>requested ->
                            if defaultArg shutdown false then frame.restoreOnExit original
                            else frame.change original
                        | _ -> ()
            finally
                altered <- Map.empty
                changed.Trigger()

    member private this.Apply(selections,primary,minimize,frames,?activate:bool,?afterClose:bool) =
        let closing = defaultArg afterClose false
        let previous = selectedHandles
        parts <- selections
        primaryTarget <- primary
        let targets = members() |> Set.ofList
        let selected = frames |> List.choose(fun frame ->
            if List.contains primary frame.handles then Some(frame,primary)
            else frame.handles |> List.tryFind targets.Contains |> Option.map(fun hwnd -> frame,hwnd))
        selectedHandles <- selected |> List.collect(fun (frame,_) -> frame.handles) |> Set.ofList
        Threading.Volatile.Write(&active,true)
        try
            if minimize then clearShade()
            else
                masked <- true
                // Raise the existing layers over any deselected windows, then present only
                // the new union. The mask never submits a change for a background window.
                let visible = selectedHandles
                let all = frames |> List.collect(fun frame -> frame.handles) |> Set.ofList
                setMask (Some {requested=selected |> List.map snd |> Set.ofList
                               selected=visible; others=Set.difference all visible})
            for frame in List.rev frames do
                if closing then
                    // Leave manual restores and newly opened windows alone.
                    if minimize && List.forall previous.Contains frame.handles &&
                       not (List.exists targets.Contains frame.handles) then set frame true
                elif List.exists targets.Contains frame.handles then set frame false
                elif minimize then set frame true
                else owned frame |> Option.iter(fst >> set frame)
            if not closing || not minimize then
                for frame,hwnd in List.rev selected do
                    if hwnd<>primary then frame.present false hwnd
                selected |> List.tryFind(fun (_,hwnd) -> hwnd=primary)
                |> Option.iter(fun (frame,hwnd) -> frame.present (defaultArg activate true) hwnd)
            changed.Trigger()
        with _ ->
            this.Stop()
            reraise()

    member this.Start(windows:IntPtr list, extend:bool, minimize:bool, ?snapshot:FocusFrame list, ?source:FocusTarget, ?activate:bool) =
        let frames = match snapshot with Some frames -> frames | None -> readFrames None
        let available = frames |> List.collect(fun frame -> frame.handles) |> Set.ofList
        let requested =
            windows |> List.distinct |> List.filter available.Contains
            |> List.choose(fun hwnd -> identify hwnd |> Option.map(fun stamp -> hwnd,stamp))
        if requested.IsEmpty then false else
        let part = {source=defaultArg source (FocusGroup(fst requested.Head));stamped=requested}
        let current = if extend then prune available.Contains parts else []
        // Regrouping can merge several old selections or split off just their
        // original tab. Keep the detached members independently removable.
        let incoming = Set.ofList requested
        let update old =
            match old.source,part.source with
            | FocusGroup _,FocusGroup _ ->
                match old.stamped |> List.filter (incoming.Contains >> not) with
                | [] -> part
                | (first,_)::_ as rest -> {source=FocusGroup first;stamped=rest}
            | _ when old.source=part.source -> part
            | _ -> old
        let next = (List.map update current @ [part]) |> List.distinctBy(fun item -> item.source)
        this.Apply(next,fst requested.Head,minimize,frames,?activate=activate)
        true

    /// Publish a complete union in one pass. Repeated notifications and native
    /// Z-order changes must not bring a window over the open switcher or restart a timer.
    member this.Follow(sources:(FocusTarget * IntPtr list) list,frames:FocusFrame list,minimize:bool) =
        let next =
            sources |> List.choose(fun (source,windows) ->
                let stamped = windows |> List.distinct |> List.choose(fun hwnd -> identify hwnd |> Option.map(fun stamp -> hwnd,stamp))
                if stamped.IsEmpty then None else Some {source=source;stamped=stamped})
        let signature = List.map(fun part -> part.source,Set.ofList part.stamped)
        match next with
        | [] -> false
        | _ ->
            let targets = next |> List.collect(fun part -> List.map fst part.stamped) |> Set.ofList
            let visible = frames |> List.filter(fun frame -> List.exists targets.Contains frame.handles)
                                 |> List.collect(fun frame -> frame.handles) |> Set.ofList
            if signature next<>signature parts || visible<>selectedHandles then
                let primary = if targets.Contains primaryTarget && active then primaryTarget else fst next.Head.stamped.Head
                this.Apply(next,primary,minimize,frames,activate=false)
            true

    member private this.Reconcile(selections,minimize,?activate:bool) =
        let frames = readFrames None
        let available = frames |> List.collect(fun frame -> frame.handles) |> Set.ofList
        match prune available.Contains selections with
        | [] -> this.Stop()
        | live ->
            let targets = live |> List.collect(fun part -> List.map fst part.stamped)
            let primary = if List.contains primaryTarget targets then primaryTarget else targets.Head
            this.Apply(live,primary,minimize,frames,?activate=activate)

    member this.Remove(source,?activate:bool) =
        if active && parts |> List.exists(fun part -> part.source=source) then
            this.Reconcile(parts |> List.filter(fun part -> part.source<>source),not masked,?activate=activate)

    member this.SetMinimize(minimize) =
        if active && masked=minimize then this.Reconcile(parts,minimize)

    member this.RefreshMask() =
        if active && masked then this.Reconcile(parts,false)

    /// An activation queued before a group actually minimized is not a manual restore.
    member _.Minimized hwnd =
        match altered.TryFind hwnd with
        | Some change when change.requested && same hwnd change.stamp ->
            altered <- altered.Add(hwnd,{change with sawMinimize=true})
        | _ -> ()

    /// A window the user has brought back is theirs to minimize again.
    member _.Foreground hwnd =
        if active then
            match altered.TryFind hwnd with
            | Some change when change.sawMinimize && not change.original && same hwnd change.stamp && not(WinUserApi.IsIconic hwnd) ->
                let ownedHandles = altered |> Map.toSeq |> Seq.map fst |> Set.ofSeq
                readFrames (Some ownedHandles)
                |> List.tryFind(fun f -> List.contains hwnd f.handles)
                |> Option.iter forget
            | _ -> ()

    member this.Closed hwnd =
        if active then
            altered <- altered.Remove hwnd
            if parts |> List.exists(fun part -> part.stamped |> List.exists(fun (handle,_) -> handle=hwnd)) then
                parts <- prune ((<>) hwnd) parts
                if parts.IsEmpty then this.Stop()
                else
                    if primaryTarget=hwnd then primaryTarget <- fst parts.Head.stamped.Head
                    this.Apply(parts,primaryTarget,not masked,readFrames None,activate=false,afterClose=true)

    interface IDisposable with member this.Dispose() = this.Stop()
