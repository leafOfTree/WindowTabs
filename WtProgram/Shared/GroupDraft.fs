namespace Bemo
open System

type TabSelection(?explicitMarks:bool) =
    let explicitMarks = defaultArg explicitMarks false
    let mutable anchor = None
    let mutable anchorBlock = Set.empty<IntPtr>
    let mutable marked = Set.empty<IntPtr>
    let mutable selectionPress = false
    member _.clear() = marked <- Set.empty; anchor <- None; anchorBlock <- Set.empty
    member _.canDoubleClickRename(shift,ctrl) = not(selectionPress || shift || ctrl)
    member _.contains hwnd = marked.Contains hwnd
    member _.items order = List.filter marked.Contains order
    member this.contextTargets(order,hwnd) =
        if marked.Contains hwnd then this.items order else [hwnd]
    member _.press(order, hwnd, shift, ctrl, fallback) =
        marked <- Set.intersect marked (set order)
        // The first release can collapse the selection before Windows reports the double-click.
        selectionPress <- shift || ctrl || marked.Count>1
        if not explicitMarks && anchor.IsNone && ctrl && List.contains fallback order then marked <- Set.singleton fallback
        if shift && anchor.IsNone then anchor <- Some fallback
        let range =
            let start = anchor |> Option.filter(fun h -> List.contains h order) |> Option.defaultValue fallback
            match List.tryFindIndex ((=) start) order,List.tryFindIndex ((=) hwnd) order with
            | Some a,Some b -> order |> List.skip(min a b) |> List.take(abs(a-b)+1) |> set
            | _ -> Set.singleton hwnd
        if shift then
            let range = Set.union range (Set.intersect anchorBlock (set order))
            marked <- if ctrl then Set.union marked range else range
        elif ctrl then marked <- if marked.Contains hwnd then marked.Remove hwnd else marked.Add hwnd
        elif not(marked.Contains hwnd) then marked <- if explicitMarks then Set.empty else Set.singleton hwnd
        if not shift then anchor <- Some hwnd; anchorBlock <- Set.empty
    /// Keep the whole selection in hand until release distinguishes a click from a drag.
    member this.beginPress(order,hwnd,shift,ctrl,fallback) =
        let apply() = this.press(order,hwnd,shift,ctrl,fallback)
        if (shift || ctrl) && this.contains hwnd then
            selectionPress <- true
            apply
        else
            apply()
            ignore
    /// A group click extends to the far edge of the group in either direction.
    member this.selectBlock(order, tabs, shift, ctrl) =
        let first = List.head tabs
        let block = set tabs
        if shift then
            this.press(order, first, true, ctrl, first)
            marked <- Set.union marked block
        else
            anchor <- Some first
            anchorBlock <- block
            marked <-
                if not ctrl then block
                elif Set.isSubset block marked then Set.difference marked block
                else Set.union marked block
    member _.single hwnd = anchor <- Some hwnd; anchorBlock <- Set.empty; marked <- if explicitMarks then Set.empty else Set.singleton hwnd

/// Menus and drag previews refer to stack members by window, independent of their positions.
type StackOperation =
    | StackSelected of Tab list
    | AddToStack of tabs:Tab list * target:Tab
    | RemoveFromStack of Tab list
    | StackApp of Tab
    | UnstackApp of Tab
    | Unstack of Tab

type StackKey = AppStack of string | ManualStack of int
type StackChoice = AppTab | SeparateTab | DissolvedTab | InStack of int

/// The strip and the editor share the same immutable choices. A folded stack's
/// representative depends on activation and is never part of a draft.
type StackState = {
    byApp: bool option
    choices: Map<Tab,StackChoice>
    expanded: Set<StackKey>
    styles: Map<StackKey,StackStyle>
} with
    static member empty = { byApp=None; choices=Map.empty; expanded=Set.empty; styles=Map.empty }
    member this.automatic mode = defaultArg this.byApp (mode<>"Off")
    member this.withByApp mode choice =
        let next = {this with byApp=choice}
        if next.automatic mode then next
        else {next with expanded=next.expanded |> Set.filter(function ManualStack _ -> true | AppStack _ -> false)}
    /// Switching back to the global value restores inheritance.
    static member toggledByApp mode choice =
        let inherited = mode<>"Off"
        if defaultArg choice inherited=inherited then Some(not inherited) else None
    /// Dissolving one stack leaves automatic grouping active for its neighbours.
    member this.hasDissolvedTabs = this.choices |> Map.exists(fun _ choice -> choice=DissolvedTab)
    member this.byAppChecked mode = this.automatic mode && not this.hasDissolvedTabs
    static member nextByApp mode choice dissolved =
        if defaultArg choice (mode<>"Off") && dissolved then choice
        else StackState.toggledByApp mode choice
    member this.toggleByApp mode =
        let next = this.withByApp mode (StackState.nextByApp mode this.byApp this.hasDissolvedTabs)
        // A group toggle takes over local app choices while keeping hand-picked stacks.
        let automatic = next.automatic mode
        let keep _ choice = choice<>AppTab && not (automatic && choice=DissolvedTab)
        {next with choices=next.choices |> Map.filter keep}
    member this.style key = this.styles.TryFind key |> Option.defaultValue FollowStackSetting
    member this.dropdown mode key =
        match this.style key with
        | StackDropdown -> true
        | StackAccordion -> false
        | FollowStackSetting -> mode="Dropdown"

    static member trim (choices:Map<Tab,StackChoice>) =
        let sizes = choices |> Map.toList |> List.countBy snd |> Map.ofList
        choices |> Map.filter(fun _ choice -> choice=AppTab || choice=SeparateTab || choice=DissolvedTab || sizes.[choice]>1)

    member this.freshId() =
        let rec choose() =
            let id = Guid.NewGuid().GetHashCode() &&& 0x3FFFFFFF
            if id=0 || this.choices |> Map.exists(fun _ value -> value=InStack id) then choose() else id
        choose()

    member this.restrict (tabs:IntPtr list) =
        if this.choices.IsEmpty then this else
        let present = set tabs
        let choices = this.choices |> Map.filter(fun (Tab h) _ -> present.Contains h) |> StackState.trim
        let keep = function
            | AppStack _ -> true
            | ManualStack id -> choices |> Map.exists(fun _ choice -> choice=InStack id)
        {this with choices=choices; expanded=Set.filter keep this.expanded; styles=Map.filter(fun key _ -> keep key) this.styles}

    /// Manual ids are local to a group. Two halves of a split stack may have the same
    /// id when the user later moves both groups into one row.
    member this.import (members:IntPtr list) (source:StackState) =
        let part = source.restrict members
        let blocks = part.choices |> Map.toList |> List.groupBy snd
        (this,blocks) ||> List.fold(fun state (choice,entries) ->
            let add value = (state.choices,entries) ||> List.fold(fun map (tab,_) -> map.Add(tab,value))
            match choice with
            | AppTab | SeparateTab | DissolvedTab -> {state with choices=add choice}
            | InStack id ->
                let next = if state.choices |> Map.exists(fun _ value -> value=choice) then state.freshId() else id
                let before,after = ManualStack id,ManualStack next
                {state with
                    choices=add (InStack next)
                    expanded=if part.expanded.Contains before then state.expanded.Add after else state.expanded
                    styles=Map.change after (fun _ -> part.styles.TryFind before) state.styles})

/// A stack travels without its group-local id. Its visible member need not be its first.
type DraggedStack = {
    tabs:Tab list
    representative:Tab
    automatic:bool
    stackStyle:StackStyle
    isExpanded:bool }

/// The stack's original bounds stay put when a member leaves or returns during a drag.
type StackReorder = {
    stackBounds:Rect
    slots:Set<Tab>
    orderAt:Pt -> IntPtr list }

/// A dropdown hands over an already moving tab. Only an expanded stack has sorting slots.
type StackMemberDrag = {
    sourceBounds:Rect
    reorder:StackReorder option
    joinAt:Pt -> (Tab * IntPtr list) option }

type BatchDrag = {
    split:SplitLayout option
    frame:Rect option
    source:IntPtr
    members:IntPtr list
    grabbed:TabDragInfo
    infos:(Tab * TabInfo) list
    stacks:DraggedStack list
    memberDrag:StackMemberDrag option }
    with member this.reorder = this.memberDrag |> Option.bind(fun memberDrag -> memberDrag.reorder)
type BatchHitFrame = {
    order:IntPtr list
    motion:Pt
    painted:Map<Tab,Rect>
    next:Map<Tab,Rect> }
type BatchRowPreview = {
    location:Pt
    positions:Pt -> Map<Tab,Pt>
    screenBounds:Map<Tab,Pt> -> Map<Tab,Rect>
    draw:Map<Tab,Pt> -> Img }
type IBatchSlot =
    abstract endBatch : localOrder:IntPtr list option * change:StackOperation option -> unit
    abstract mask : hidden:Tab list * covered:bool -> unit
    abstract slot : Pt * IntPtr list * BatchHitFrame option -> (IntPtr * IntPtr list) option
    abstract picture : BatchDrag * IntPtr list * change:StackOperation option -> BatchRowPreview
type IBatchMove =
    abstract drop : BatchDrag * (IntPtr * IntPtr list) option * Pt -> unit

/// The strip's order the group editor asks for: the windows named, in that order, then the rest
/// as they were; the pinned ones first either way.
module StripOrder =
    /// A relative move stops at the ends of the pinned or unpinned section.
    let moveIndex isPinned order item places =
        order |> List.tryFindIndex ((=) item) |> Option.bind(fun index ->
            let pinned = order |> List.filter isPinned |> List.length
            let low,high = if isPinned item then 0,pinned-1 else pinned,order.Length-1
            let target = max low (min high (index+places))
            if target=index then None else Some target)

    let arrange (isPinned:IntPtr -> bool) (current:IntPtr list) (wanted:IntPtr list) =
        let named = wanted |> List.distinct |> List.filter(fun hwnd -> List.contains hwnd current)
        let rest = current |> List.filter(fun hwnd -> not(List.contains hwnd named))
        let order = named@rest
        List.filter isPinned order @ List.filter (isPinned >> not) order

/// A shape the split button cuts a pane into.
type PaneShape = SideBySidePair | StackedPair | ThreeColumns | OneBesideTwo | TwoByTwo

/// One group as the group editor shows it: every window in strip order, and the pane tree over
/// some of them. Empty leaves are the split button's slots, closed at Save; a tree of one leaf
/// is no split.
type GroupDraft = {
    /// The strip's handle of the group it stands for; None for a group made in the editor.
    group: IntPtr option
    tabs: IntPtr list
    pinned: Set<IntPtr>
    stackState: StackState
    /// Tabs placed by the last Group by app, including ones moved here earlier in the edit.
    appArrivals: Set<IntPtr>
    others: SplitLayout list
    panes: SplitNode option
    focused: PanePath }

/// The desktop as the editor shows it: the rows in order, and the windows in none.
/// The rows, the windows in no group, and the windows put in the bin, which close on Save.
type DesktopDraft = {
    groups: GroupDraft list
    loose: IntPtr list
    closing: IntPtr list
    /// Manual strips and their original tokens. Group by app can change just this metadata.
    manual: Map<IntPtr,int> }

module GroupDraft =
    let private isPinned draft hwnd = draft.pinned.Contains hwnd
    let private pinnedFirst draft tabs = List.filter (isPinned draft) tabs @ List.filter (isPinned draft >> not) tabs
    let private leaves draft = draft.panes |> Option.map(SplitTree.leaves []) |> Option.defaultValue []
    /// The pane windows, first to last.
    let paneWindows draft = leaves draft |> List.choose(fun (_,pane) -> match pane with Occupied hwnd -> Some hwnd | Empty -> None)
    /// The split button's slots still empty, first to last.
    let emptyCells draft = leaves draft |> List.choose(fun (path,pane) -> if pane=Empty then Some path else None)
    let emptyCellCount draft =
        (emptyCells draft).Length + (draft.others |> List.sumBy(fun s -> (SplitView.emptyPanes s).Length))
    let inPane hwnd draft = List.contains hwnd (paneWindows draft)
    let pathOf hwnd draft = draft.panes |> Option.bind(SplitTree.pathOf hwnd)
    /// Project the row onto the tab being edited without changing the saved selection.
    let forWindow hwnd draft =
        if inPane hwnd draft then draft
        else
            let others =
                match draft.panes with
                | Some(Branch tree) -> {tree=tree;focused=draft.focused}::draft.others
                | _ -> draft.others
            match draft.others |> List.tryFind(SplitView.contains hwnd) with
            | Some s -> {draft with panes=Some(Branch s.tree);focused=s.focused;others=List.filter ((<>) s) others}
            | None -> {draft with panes=None;focused=[];others=others}

    /// The split parting two pane windows, by its axis: the deepest one both are in, where
    /// their paths first take different sides.
    let partingAxis a b draft =
        let draft = forWindow a draft
        match draft.panes,pathOf a draft,pathOf b draft with
        | Some node,Some pa,Some pb ->
            let shared = Seq.zip pa pb |> Seq.takeWhile(fun (x,y) -> x=y) |> Seq.length
            match SplitTree.node (List.take shared pa) node with
            | Some(Branch branch) -> Some branch.axis
            | _ -> None
        | _ -> None
    /// Whether the next tab along the strip is a pane of the same split as this one: the seam
    /// button stands between the two.
    let seamAfter hwnd draft =
        draft.tabs |> List.pairwise |> List.exists(fun (a,b) -> a=hwnd && (partingAxis a b draft).IsSome)

    /// The invariants put back after an edit: pinned tabs first, panes only of tabs, a tree
    /// down to one leaf no split, the focus on a pane with a window where there is one.
    let normalize draft =
        let tabs = pinnedFirst draft (List.distinct draft.tabs)
        let panes =
            draft.panes |> Option.bind(fun node ->
                let gone = SplitTree.leaves [] node |> List.choose(fun (_,pane) -> match pane with Occupied hwnd when not(List.contains hwnd tabs) -> Some hwnd | _ -> None)
                match gone |> List.fold(fun node hwnd -> SplitTree.removeWindow hwnd node) node with
                | Branch _ as pruned -> Some pruned
                | Leaf _ -> None)
        let focused =
            match panes with
            | Some(Branch tree) -> (SplitView.refocus tree draft.focused).focused
            | _ -> []
        let available hwnd = List.contains hwnd tabs && not (panes |> Option.exists(fun node -> (SplitTree.pathOf hwnd node).IsSome))
        let others = draft.others |> List.choose(fun s -> SplitView.prune available (Parked s) |> SplitView.layoutOf)
        {draft with tabs=tabs; panes=panes; focused=focused; others=others; stackState=draft.stackState.restrict tabs}

    /// A group as it stands: its strip's handle, its windows in strip order, the pinned ones
    /// and its layout, parked or not.
    let ofGroup (group:IntPtr) (tabs:IntPtr list) (pinned:Set<IntPtr>) (layout:GroupLayout) =
        let panes,focused =
            match layout with
            | Single -> None,[]
            | Split s | Parked s -> Some(Branch s.tree),s.focused
        normalize {group=Some group; tabs=tabs; pinned=pinned; appArrivals=Set.empty; panes=panes; focused=focused; others=[]; stackState=StackState.empty}

    /// A group of one window, made in the editor.
    let fresh hwnd = {group=None; tabs=[hwnd]; pinned=Set.empty; appArrivals=Set.empty; panes=None; focused=[]; others=[]; stackState=StackState.empty}

    /// The panes stand in the order of their tabs: the cells, first to last, take the pane
    /// windows as the strip lists them; the focus stays with its window.
    let private panesInTabOrder draft =
        match draft.panes with
        | Some node ->
            let panes = paneWindows draft
            let wanted = draft.tabs |> List.filter(fun hwnd -> List.contains hwnd panes)
            if wanted=panes then draft
            else
                let focusedWindow = SplitTree.node draft.focused node |> Option.bind(fun each -> match each with Leaf(Occupied hwnd) -> Some hwnd | _ -> None)
                let places = leaves draft |> List.choose(fun (path,pane) -> match pane with Occupied _ -> Some path | Empty -> None)
                let node = List.zip places wanted |> List.fold (fun node (path,hwnd) -> SplitTree.update path (fun _ -> Leaf(Occupied hwnd)) node) node
                let focused = focusedWindow |> Option.bind(fun hwnd -> SplitTree.pathOf hwnd node) |> Option.defaultValue draft.focused
                normalize {draft with panes=Some node; focused=focused}
        | None -> draft

    /// The pane tabs stand together in the order of their cells, from the first of them along
    /// the strip, as the strip itself keeps them: once a pane is placed, the tab of a window
    /// split in from far along the strip joins the others' tabs, and a tab in no pane moved
    /// among them lands after them.
    let private keepSplitTogether (tabs:IntPtr list) (panes:IntPtr list) =
        let panes = panes |> List.filter(fun hwnd -> List.contains hwnd tabs)
        if panes.Length<=1 then tabs
        else
            match tabs |> List.tryFindIndex(fun hwnd -> List.contains hwnd panes) with
            | Some first ->
                let others = tabs |> List.filter(fun hwnd -> not(List.contains hwnd panes))
                let at = min others.Length (tabs |> List.take first |> List.filter(fun hwnd -> not(List.contains hwnd panes)) |> List.length)
                List.take at others @ panes @ List.skip at others
            | None -> tabs

    let tabsInPaneOrder draft =
        let splits =
            (draft.panes |> Option.map(fun node -> SplitTree.leaves [] node |> List.choose(fun (_,pane) -> match pane with Occupied hwnd -> Some hwnd | Empty -> None)) |> Option.toList) @
            (draft.others |> List.map SplitView.windows)
        let tabs = splits |> List.fold keepSplitTogether draft.tabs
        if tabs=draft.tabs then draft else normalize {draft with tabs=tabs}

    /// The pane goes and its neighbour takes the room; the window stays a tab.
    let removeFromPane hwnd draft =
        let draft = forWindow hwnd draft
        match draft.panes with
        | Some node -> tabsInPaneOrder (normalize {draft with panes=Some(SplitTree.removeWindow hwnd node)})
        | None -> draft

    /// The tab moved to the index along the strip; a pinned tab stays among the pinned ones. A
    /// pane's tab moved past another pane's carries its pane along: the panes stand in the
    /// order of their tabs, so the strip and the content read the same way. Moved away from the
    /// other panes' tabs, it leaves its pane instead: the window stays a tab, out of the split.
    let moveTab hwnd index draft =
        let draft = if draft.others |> List.exists(SplitView.contains hwnd) then forWindow hwnd draft else draft
        if not(List.contains hwnd draft.tabs) then draft
        else
            let others = draft.tabs |> List.filter((<>) hwnd)
            let at = max 0 (min others.Length index)
            let moved = normalize {draft with tabs=List.take at others @ [hwnd] @ List.skip at others}
            if inPane hwnd draft then
                let panes = paneWindows moved
                let places = moved.tabs |> List.indexed |> List.filter(fun (_,each) -> List.contains each panes) |> List.map fst
                if places.Length>1 && List.last places-List.head places+1>places.Length then removeFromPane hwnd moved
                else panesInTabOrder moved
            else tabsInPaneOrder moved

    /// A window joining as a tab, at the index or at the end; not between the panes' tabs.
    let addTab hwnd (index:int option) draft =
        if List.contains hwnd draft.tabs then draft
        else
            let at = max 0 (min draft.tabs.Length (defaultArg index draft.tabs.Length))
            tabsInPaneOrder (normalize {draft with tabs=List.take at draft.tabs @ [hwnd] @ List.skip at draft.tabs})

    /// The window leaves the group; its pane, if any, closes.
    let removeWindow hwnd draft =
        normalize {draft with tabs=draft.tabs |> List.filter((<>) hwnd); pinned=draft.pinned.Remove hwnd; appArrivals=draft.appArrivals.Remove hwnd}

    /// The empty cell at the path goes, its neighbour taking the room.
    let removeCell path draft =
        match draft.panes with
        | Some node when SplitTree.node path node=Some(Leaf Empty) -> normalize {draft with panes=Some(SplitTree.remove path node)}
        | _ -> draft

    /// The window takes the cell at the path: an empty one is filled, an occupant goes back to
    /// being a tab. The window's old pane, if any, closes; a window not a tab yet joins.
    let putInPane hwnd path draft =
        match draft.panes with
        | Some node ->
            match SplitTree.node path node with
            | Some(Leaf pane) when pane<>Occupied hwnd ->
                let draft = addTab hwnd None draft
                // The target is a leaf replaced in place, so the old pane's path still holds.
                let placed = SplitTree.update path (fun _ -> Leaf(Occupied hwnd)) node
                let node = match SplitTree.pathOf hwnd node with Some old -> SplitTree.remove old placed | None -> placed
                tabsInPaneOrder (normalize {draft with panes=Some node; focused=defaultArg (SplitTree.pathOf hwnd node) draft.focused})
            | _ -> draft
        | None -> draft

    /// The two cells change what they hold; their tabs change places along the strip with them.
    let swapPanes a b draft =
        match draft.panes with
        | Some node when a<>b ->
            match SplitTree.node a node,SplitTree.node b node with
            | Some(Leaf x),Some(Leaf y) ->
                let node = node |> SplitTree.update a (fun _ -> Leaf y) |> SplitTree.update b (fun _ -> Leaf x)
                let focused = if draft.focused=a then b elif draft.focused=b then a else draft.focused
                tabsInPaneOrder (normalize {draft with panes=Some node; focused=focused})
            | _ -> draft
        | _ -> draft

    /// The node at the path, a pane or a whole split (the root is []), makes room on the side
    /// for the window, as a tab dropped on a pane's edge does. The window's old pane closes; a
    /// window not a tab yet joins.
    let splitAt hwnd path axis side draft =
        match draft.panes with
        | Some node when (SplitTree.node path node).IsSome ->
            let draft = addTab hwnd None draft
            let inserted = SplitTree.insert path axis side (Occupied hwnd) node
            // The old pane, moved down a level if it lay under the target, goes.
            let old =
                SplitTree.pathOf hwnd node |> Option.map(fun old ->
                    if List.length old>=List.length path && List.truncate (List.length path) old=path then
                        path@[Side.other side]@List.skip (List.length path) old
                    else old)
            let node = match old with Some old -> SplitTree.remove old inserted | None -> inserted
            tabsInPaneOrder (normalize {draft with panes=Some node; focused=defaultArg (SplitTree.pathOf hwnd node) draft.focused})
        | _ -> draft

    /// The window goes beside the anchor, the window shown: with no split yet the two make the
    /// first pair; with one, the anchor's pane (or the whole group, for an anchor in no pane) splits.
    let beside anchor hwnd axis side draft =
        if anchor=hwnd || not(List.contains anchor draft.tabs) then draft
        else
            match draft.panes with
            | Some _ -> splitAt hwnd (defaultArg (pathOf anchor draft) []) axis side draft
            | None ->
                let draft = addTab hwnd None draft
                let tree =
                    {axis=axis;ratio=0.5;first=Leaf Empty;second=Leaf Empty}
                    |> SplitTree.withChild side (Leaf(Occupied hwnd))
                    |> SplitTree.withChild (Side.other side) (Leaf(Occupied anchor))
                tabsInPaneOrder (normalize {draft with panes=Some(Branch tree); focused=[side]})

    let shapes = [SideBySidePair;StackedPair;ThreeColumns;OneBesideTwo;TwoByTwo]
    /// The shape's tree with the pane in its first slot and the other slots empty.
    let shapeTree (first:Pane) shape =
        let empty = Leaf Empty
        let pair axis a b = Branch {axis=axis;ratio=0.5;first=a;second=b}
        match shape with
        | SideBySidePair -> pair SideBySide (Leaf first) empty
        | StackedPair -> pair Stacked (Leaf first) empty
        | ThreeColumns -> Branch {axis=SideBySide;ratio=1.0/3.0;first=Leaf first;second=pair SideBySide empty empty}
        | OneBesideTwo -> pair SideBySide (Leaf first) (pair Stacked empty empty)
        | TwoByTwo -> pair Stacked (pair SideBySide (Leaf first) empty) (pair SideBySide empty empty)
    let rec private sameSkeleton a b =
        match a,b with
        | Leaf _,Leaf _ -> true
        | Branch x,Branch y -> x.axis=y.axis && sameSkeleton x.first y.first && sameSkeleton x.second y.second
        | _ -> false
    /// The shape the node at the path has, whatever its cells hold, if it is one of the shapes.
    let shapeOf path draft =
        draft.panes |> Option.bind(SplitTree.node path)
        |> Option.bind(fun node -> shapes |> List.tryFind(fun shape -> sameSkeleton node (shapeTree Empty shape)))

    /// The split button: the cell at the path cut into the shape, what it held in the first
    /// slot and the other slots empty. With no split yet the whole content is the one cell,
    /// the anchor's, and cutting it starts the split.
    let cut anchor path shape draft =
        match draft.panes with
        | None when List.contains anchor draft.tabs ->
            let node = shapeTree (Occupied anchor) shape
            normalize {draft with panes=Some node; focused=defaultArg (SplitTree.pathOf anchor node) []}
        | Some node ->
            match SplitTree.node path node with
            | Some(Leaf pane) ->
                let node = SplitTree.update path (fun _ -> shapeTree pane shape) node
                let focused = match pane with Occupied hwnd -> defaultArg (SplitTree.pathOf hwnd node) path | Empty -> path@[First]
                normalize {draft with panes=Some node; focused=focused}
            | _ -> draft
        | None -> draft

    /// What Save applies: the empty cells closed, their neighbours taking the room.
    let rec closeEmpty draft =
        match emptyCells draft with
        | [] -> draft
        | path::_ ->
            // The focus stays with its window, whose path the closing may move.
            let focusedWindow = draft.panes |> Option.bind(SplitTree.node draft.focused) |> Option.bind(fun node -> match node with Leaf(Occupied hwnd) -> Some hwnd | _ -> None)
            let closed = normalize {draft with panes=draft.panes |> Option.map(SplitTree.remove path)}
            closeEmpty {closed with focused=defaultArg (focusedWindow |> Option.bind(fun hwnd -> pathOf hwnd closed)) closed.focused}

    /// The group's layout as Save puts it in place.
    let toLayout draft =
        let closed = closeEmpty (normalize draft)
        match closed.panes with
        | Some(Branch tree) -> Split(SplitView.refocus tree closed.focused)
        | _ -> GroupLayout.Single

    let savedOthers draft =
        draft.others |> List.choose(fun s ->
            toLayout {draft with panes=Some(Branch s.tree); focused=s.focused; others=[]} |> SplitView.layoutOf)

    /// Whether every pane keeps the minimum in the frame.
    let fits gap minimum (frame:Rect) draft =
        match draft.panes with
        | Some(Branch tree) -> SplitGeometry.fits gap minimum frame tree
        | _ -> true

/// Where a window is in the picture.
type DraftPlace = InGroup of int | Loose | Closing | Nowhere

module DesktopDraft =
    /// The rows, and the loose windows that are in none of them.
    let ofDesktop (groups:GroupDraft list) (loose:IntPtr list) =
        {groups=groups; manual=Map.empty; loose=loose |> List.distinct |> List.filter(fun hwnd -> not(groups |> List.exists(fun g -> List.contains hwnd g.tabs))); closing=[]}
    let find hwnd draft =
        match draft.groups |> List.tryFindIndex(fun g -> List.contains hwnd g.tabs) with
        | Some index -> InGroup index
        | None -> if List.contains hwnd draft.loose then Loose elif List.contains hwnd draft.closing then Closing else Nowhere
    let private prune draft = {draft with groups=draft.groups |> List.filter(fun g -> not g.tabs.IsEmpty)}
    /// The window out of wherever it is; rows left empty stay until the move is done, so the
    /// target's index holds.
    let private lift hwnd draft =
        {draft with groups=draft.groups |> List.map(GroupDraft.removeWindow hwnd); loose=draft.loose |> List.filter((<>) hwnd); closing=draft.closing |> List.filter((<>) hwnd)}
    let private updateGroup index f draft = {draft with groups=draft.groups |> List.mapi(fun i g -> if i=index then f g else g)}
    /// An edit within one row.
    let edit index (f:GroupDraft -> GroupDraft) draft =
        if index<0 || index>=draft.groups.Length then draft else prune (updateGroup index f draft)
    /// Pins follow their windows across strips. Read them before lifting from the source.
    let private pinsOf members draft =
        let chosen = set members
        draft.groups |> List.map(fun row -> row.pinned) |> Set.unionMany |> Set.intersect chosen
    let private carryStacks members draft (target:StackState) =
        (target,draft.groups) ||> List.fold(fun state row -> state.import members row.stackState)
    /// The window joins the row as a tab at the index, or at the end; within its own row it moves.
    let moveToGroup hwnd target (index:int option) draft =
        if target<0 || target>=draft.groups.Length then draft
        else
            match find hwnd draft with
            | InGroup at when at=target -> updateGroup target (GroupDraft.moveTab hwnd (defaultArg index Int32.MaxValue)) draft
            | _ ->
                let pins = pinsOf [hwnd] draft
                lift hwnd draft
                |> updateGroup target (fun row -> GroupDraft.addTab hwnd index {row with pinned=Set.union row.pinned pins})
                |> prune
    /// Keep the destination row stable until every arrival has left its source.
    let moveBlock members target slot draft =
        let g = draft.groups.[target]
        let rest = g.tabs |> List.filter(fun h -> not(List.contains h members))
        let at = min rest.Length (max 0 slot)
        let order = List.take at rest @ members @ List.skip at rest
        let arrivals = members |> List.filter(fun h -> not(List.contains h g.tabs))
        let lifted = List.fold(fun d h -> lift h d) draft arrivals
        let pinned = Set.union g.pinned (pinsOf arrivals draft)
        let stacks = carryStacks arrivals draft g.stackState
        lifted |> updateGroup target (fun row -> GroupDraft.tabsInPaneOrder (GroupDraft.normalize {row with tabs=order; pinned=pinned; stackState=stacks})) |> prune

    /// The window leaves its group and stands on its own.
    let moveToLoose hwnd draft =
        match find hwnd draft with
        | Loose -> draft
        | _ -> let lifted = lift hwnd draft in prune {lifted with loose=lifted.loose@[hwnd]}
    /// The window into the bin, out of its group and its pane: it closes on Save.
    let moveToClosing hwnd draft =
        match find hwnd draft with
        | Closing | Nowhere -> draft
        | _ -> let lifted = lift hwnd draft in prune {lifted with closing=lifted.closing@[hwnd]}
    /// A new row of the one window, above the loose row.
    let newGroup hwnd draft =
        match find hwnd draft with
        | Nowhere -> draft
        | _ ->
            let row = {GroupDraft.fresh hwnd with pinned=pinsOf [hwnd] draft}
            let lifted = lift hwnd draft
            prune {lifted with groups=lifted.groups@[row]}
    /// Insert before pruning so even a source emptied by the move anchors the new row.
    let newGroupAfterSelection (members:IntPtr list) draft =
        match members with
        | [] -> draft
        | first::_ ->
            let chosen = set members
            let after =
                draft.groups |> List.tryFindIndexBack(fun row -> List.exists chosen.Contains row.tabs)
                |> Option.map ((+) 1) |> Option.defaultValue draft.groups.Length
            let row = GroupDraft.normalize {GroupDraft.fresh first with tabs=members; pinned=pinsOf members draft
                                                                        stackState=carryStacks members draft StackState.empty}
            let rest = List.fold (fun state hwnd -> lift hwnd state) draft members
            prune {rest with groups=List.insertAt after row rest.groups}

    /// Keep one strip per app and retain splits whose windows still belong together.
    let groupByApp (appOf:IntPtr -> string) (draft:DesktopDraft) =
        let mutable manual = draft.manual
        let parts =
            draft.groups |> List.mapi(fun index row ->
                let apps = row.tabs |> List.groupBy appOf
                match row.group with
                | Some strip when apps |> List.forall(fun (key,_) -> key<>"") -> manual <- manual.Remove strip
                | _ -> ()
                // Unidentified windows keep their own strip, never a shared "unknown" app.
                let owner = apps |> List.maxBy(fun (key,tabs) -> key="",tabs.Length) |> fst
                apps |> List.map(fun (key,tabs) ->
                    let part = GroupDraft.normalize {row with tabs=tabs; pinned=Set.intersect row.pinned (set tabs)
                                                              group=if key=owner then row.group else None
                                                              appArrivals=if key="" then Set.empty else set tabs}
                    (key,if key="" then index else -1),part))
            |> List.concat
        let loose = draft.loose |> List.groupBy appOf
        let grouped = parts |> List.map (fst >> fst) |> set
        let additions =
            loose |> List.choose(fun (key,tabs) ->
                if key="" || (tabs.Length=1 && not(grouped.Contains key)) then None
                else Some((key,-1),{GroupDraft.fresh tabs.Head with tabs=tabs; appArrivals=set tabs}))
        let joined = additions |> List.collect(fun (_,row) -> row.tabs) |> set
        let groups =
            parts@additions |> List.groupBy fst |> List.map(fun (_,entries) ->
                let rows = List.map snd entries
                let target = rows |> List.maxBy(fun row -> row.group.IsSome,row.tabs.Length)
                let incoming = rows |> List.filter(fun row -> row.tabs.Head<>target.tabs.Head)
                let arrivals = incoming |> List.collect(fun row -> row.tabs) |> set
                let extra =
                    incoming |> List.collect(fun row ->
                        (GroupDraft.toLayout row |> SplitView.layoutOf |> Option.toList) @ GroupDraft.savedOthers row)
                GroupDraft.normalize
                    {target with tabs=rows |> List.collect(fun row -> row.tabs)
                                 pinned=rows |> List.map(fun row -> row.pinned) |> Set.unionMany
                                 stackState=(target.stackState,incoming) ||> List.fold(fun state row -> state.import row.tabs row.stackState)
                                 appArrivals=Set.union target.appArrivals arrivals
                                 others=target.others@extra})
        {draft with groups=groups; manual=manual; loose=draft.loose |> List.filter(fun h -> not(joined.Contains h))}

    /// How many of the split button's slots are still empty, over every row.
    let emptyCells draft = draft.groups |> List.sumBy GroupDraft.emptyCellCount

/// What Save does to one group.
type GroupPlan = {
    /// The group's strip, or None for one to make.
    group: IntPtr option
    /// Every window the group is to hold, in strip order.
    tabs: IntPtr list
    /// Of them, the ones not in the group now.
    joining: IntPtr list
    appArrivals: Set<IntPtr>
    stackChange: (StackState * StackState) option
    /// Whether the order needs setting once they are all in.
    reorder: bool
    /// The layout to put in place, None when it is as it was.
    layout: GroupLayout option
    parkedLayouts: SplitLayout list option }

/// What Save does: windows taken out to stand on their own, then each group's windows, order
/// and layout; and the windows put in the bin, closed.
type DesktopPlan = {
    detached: IntPtr list
    groups: GroupPlan list
    closing: IntPtr list
    releaseManual: Map<IntPtr,int> }

module DesktopPlan =
    let make (before:DesktopDraft) (after:DesktopDraft) =
        let was hwnd = before.groups |> List.tryFind(fun g -> List.contains hwnd g.tabs)
        let detached = after.loose |> List.filter(fun hwnd -> (was hwnd).IsSome)
        let groups =
            after.groups |> List.choose(fun g ->
                let earlier = g.group |> Option.bind(fun strip -> before.groups |> List.tryFind(fun b -> b.group=Some strip))
                let staying = match earlier with Some b -> b.tabs |> List.filter(fun hwnd -> List.contains hwnd g.tabs) | None -> []
                let joining = g.tabs |> List.filter(fun hwnd -> not(List.contains hwnd staying))
                // Several arrivals may land in any order, so more than one joining always sets the order.
                let reorder = joining.Length>1 || g.tabs<>staying@joining
                // The layout the group would have with just the windows that stay: a pane that
                // left closed on its own, which is no change to put in place.
                let previous = earlier |> Option.map(fun b -> GroupDraft.normalize {b with tabs=staying})
                let old = previous |> Option.map GroupDraft.toLayout |> Option.defaultValue GroupLayout.Single
                let oldOthers = previous |> Option.map GroupDraft.savedOthers |> Option.defaultValue []
                let others = GroupDraft.savedOthers g
                let layout = GroupDraft.toLayout g
                let changed = layout<>old || others<>oldOthers
                let oldStacks = previous |> Option.map(fun row -> row.stackState) |> Option.defaultValue StackState.empty
                let stackChange = if oldStacks=g.stackState then None else Some(oldStacks,g.stackState)
                if joining.IsEmpty && not reorder && not changed && stackChange.IsNone then None
                else Some {group=g.group; tabs=g.tabs; joining=joining; appArrivals=Set.intersect g.appArrivals (set joining); reorder=reorder
                           stackChange=stackChange
                           layout=(if changed then Some layout else None)
                           parkedLayouts=(if changed then Some others else None)})
        // A deliberate addition after organizing makes its destination manual again.
        let release =
            before.manual |> Map.filter(fun strip _ ->
                not (after.manual.ContainsKey strip) &&
                not (groups |> List.exists(fun step ->
                    step.group=Some strip && step.joining |> List.exists(step.appArrivals.Contains >> not))))
        {detached=detached; groups=groups; closing=after.closing; releaseManual=release}
    let isEmpty plan = plan.detached.IsEmpty && plan.groups.IsEmpty && plan.closing.IsEmpty && plan.releaseManual.IsEmpty
