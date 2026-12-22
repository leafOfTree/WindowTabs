namespace Bemo

open System
open System.Drawing

/// Indices count visible blocks or members after taking out the dragged windows.
type EditorStackSlot =
    | BetweenBlocks of int
    | AmongMembers of anchor:IntPtr * index:int

/// Each window is painted at most once. The first visible tab carries the stack
/// button and an expanded stack can continue on the following line.
type GroupEditorBlock = {
    members:IntPtr list
    items:(IntPtr * Rectangle) list
    capsule:Rectangle
    opened:bool
    dropdown:bool
} with
    member this.isStack = not this.capsule.IsEmpty
    member this.bounds = snd this.items.Head
    member this.handle = if this.opened then this.capsule else this.bounds
    member this.angle =
        if this.dropdown then (if this.opened then 180 else 0)
        else (if this.opened then 90 else -90)
    member this.segments =
        this.items |> List.groupBy(fun (_,r) -> r.Top)
        |> List.map(fun (_,line) -> Rectangle.Union(snd line.Head,snd (List.last line)))

/// Use the strip's actual grouping, including parked panes and per-window exceptions.
/// Expanding a header here is independent of the strip's own expansion state.
type internal EditorStacks(row:GroupDraft, mode:string, appKey:IntPtr -> string, rank:IntPtr -> int) =
    let order = List2(row.tabs |> List.map Tab)
    let panes = GroupDraft.paneWindows row @ (row.others |> List.collect(fun s -> SplitView.paneOrder(Parked s))) |> set
    let eligible (Tab h) = not(panes.Contains h)
    let app (Tab h) = if row.pinned.Contains h then "" else appKey h
    let state = row.stackState
    let front = List2(order.list |> List.sortBy (fun (Tab h) -> rank h))
    let view = TabStacks.layout mode state eligible app order front
    let plan = TabStacks.plan state view mode order.list eligible app
    let windows = List.map(fun (Tab h) -> h)
    let orderedBlocks = view.blocks |> List.map windows
    member _.byApp = state.byAppChecked mode
    member _.toggleByApp() = {row with stackState=state.toggleByApp mode}
    member _.blocks = orderedBlocks
    member _.representative members = List.minBy rank members
    member _.dropdown h = view.group (Tab h) |> Option.exists(fun (key,_) -> state.dropdown mode key)
    member _.group h = view.group (Tab h) |> Option.map(snd >> windows)
    member _.groups = view.groups |> List.map snd
    member _.canEdit op = (plan op).IsSome
    member _.edit op =
        match plan op with
        | None -> row
        | Some change ->
            {row with stackState=TabStacks.withChoices mode state eligible app order (change()) (TabStacks.carryFrom view op)}
    member _.style tab = view.group tab |> Option.map(fun (key,_) -> state.style key)
    member _.setStyle tab style =
        match view.group tab with
        | None -> row
        | Some(key,_) -> {row with stackState=TabStacks.withStyle mode state key style}

    member _.automaticStacks (moving:Set<IntPtr>) =
        view.draggedStacks state (fun key tabs ->
            match key with
            | AppStack _ -> tabs |> List.forall(fun (Tab h) -> moving.Contains h)
            | ManualStack _ -> false)
    member _.automaticKey tabs = view.automaticKey tabs

module internal EditorStackOrder =
    /// A single step stays within the current level. Never pull a member out
    /// of a stack merely because the user reached its left or right edge.
    let step (row:GroupDraft) (blocks:IntPtr list list) (items:IntPtr list) direction =
        let chosen = set items
        let where (line:IntPtr list list) =
            let positions = line |> List.indexed |> List.choose(fun (i,block) ->
                if List.exists chosen.Contains block then Some i else None)
            match positions with
            | first::_ when List.last positions=first+positions.Length-1 &&
                            first+direction>=0 && first+direction+positions.Length<=line.Length ->
                Some(first+direction)
            | _ -> None
        match blocks |> List.tryFind(fun block -> block.Length>items.Length && List.forall (fun h -> List.contains h block) items) with
        | Some block -> where (List.map List.singleton block) |> Option.map(fun index -> AmongMembers(block.Head,index))
        | None when blocks |> List.forall(fun b -> not (List.exists chosen.Contains b) || List.forall chosen.Contains b) ->
            where blocks |> Option.map(fun index ->
                // The insertion index counts blocks left after lifting the selection.
                // Move past a neighbouring split, but allow panes within it to swap.
                if row.panes.IsNone && row.others.IsEmpty then BetweenBlocks index else
                let rest = blocks |> List.choose(fun block -> if chosen.Contains block.Head then None else Some block.Head) |> List.toArray
                let neighbour = rest.[if direction<0 then index else index-1]
                let panes = GroupDraft.forWindow neighbour row |> GroupDraft.paneWindows
                if panes.Length<2 || List.exists chosen.Contains panes then BetweenBlocks index else
                let rec edge i =
                    if i>0 && i<rest.Length && List.contains rest.[i-1] panes && List.contains rest.[i] panes then edge (i+direction)
                    else BetweenBlocks i
                edge index)
        | _ -> None

    let private insert (items:'a list) i (rest:'a list) =
        let left,right = List.splitAt (max 0 (min rest.Length i)) rest
        left @ items @ right

    /// Member sorting changes just the stack's own places in the full window order.
    let private reorder (row:GroupDraft) members order =
        let replacement = List.zip members order |> Map.ofList
        let tabs = row.tabs |> List.map(fun h -> replacement.TryFind h |> Option.defaultValue h)
        GroupDraft.normalize {row with tabs=tabs}

    /// Moving a whole automatic stack to another row must not swallow an existing
    /// stack of the same app. Manual ids are already carried by DesktopDraft.
    let private carry (stacksOf:GroupDraft -> EditorStacks) target (moving:Set<IntPtr>) (draft:DesktopDraft) (row:GroupDraft) =
        let incoming =
            draft.groups |> List.indexed |> List.collect(fun (i,g) ->
                if i=target || not (List.exists moving.Contains g.tabs) then []
                else (stacksOf g).automaticStacks moving)
        if incoming.IsEmpty then row
        else {row with stackState=TabStacks.carry row.stackState incoming (stacksOf row).automaticKey}

    let move (stacksOf:GroupDraft -> EditorStacks) (items:IntPtr list) target slot (draft:DesktopDraft) =
        let row = draft.groups.[target]
        let stacks = stacksOf row
        let moving = set items
        let without = List.filter (moving.Contains >> not)
        let blocks = stacks.blocks |> List.map without |> List.filter (List.isEmpty >> not)
        let update moved change =
            match DesktopDraft.find items.Head moved with
            | InGroup i -> DesktopDraft.edit i change moved
            | _ -> draft
        let relocate (order:IntPtr list) =
            let index = List.findIndex ((=) items.Head) order
            let moved =
                match items with
                | [h] -> DesktopDraft.moveToGroup h target (Some index) draft
                | _ -> DesktopDraft.moveBlock items target index draft
            // Keep pane and pin rules in charge of the final physical order.
            update moved (fun g -> GroupDraft.tabsInPaneOrder (GroupDraft.normalize {g with tabs=order}))
        match slot with
        | AmongMembers(anchor,index) ->
            match stacks.group anchor with
            | None -> draft
            | Some members when items |> List.forall(fun h -> List.contains h members) ->
                let ordered = insert items index (without members)
                if ordered=members then draft else DesktopDraft.edit target (fun g -> reorder g members ordered) draft
            | Some members ->
                let remaining = without members
                let order =
                    blocks |> List.collect(fun block ->
                        if block=remaining then insert items index block else block)
                if remaining.IsEmpty then draft else
                let moved = relocate order
                let change = AddToStack(List.map Tab items,Tab remaining.Head)
                let joined = update moved (fun g -> (stacksOf g).edit change)
                // Refuse a drop on an ineligible pane instead of silently moving it next to the stack.
                match DesktopDraft.find anchor joined with
                | InGroup i when (stacksOf joined.groups.[i]).group anchor |> Option.exists(fun group -> List.forall (fun h -> List.contains h group) items) -> joined
                | _ -> draft
        | BetweenBlocks index ->
            // A drop beside a stack extracts the member even when the other row
            // already contains windows of its app. Only a drop inside joins it.
            let partial =
                draft.groups |> List.collect(fun source ->
                    if not (List.exists moving.Contains source.tabs) then [] else
                    (stacksOf source).blocks |> List.collect(fun block ->
                        if block.Length>1 && List.exists (moving.Contains >> not) block then List.filter moving.Contains block else []))
            let order = insert [items] index blocks |> List.concat
            if partial.IsEmpty && order=List.concat stacks.blocks then draft else
            let moved = relocate order
            update moved (fun g ->
                let g =
                    if partial.IsEmpty then g
                    else (stacksOf g).edit (RemoveFromStack(List.map Tab partial))
                carry stacksOf target moving draft g)

    let newGroup stacksOf items (draft:DesktopDraft) =
        let next = DesktopDraft.newGroupAfterSelection items draft
        match DesktopDraft.find (List.head items) next with
        | InGroup i -> DesktopDraft.edit i (carry stacksOf -1 (set items) draft) next
        | _ -> draft
