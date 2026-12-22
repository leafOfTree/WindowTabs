namespace Bemo

open System
open System.Drawing
open Bemo.Win32.Forms

/// Folding changes the visible order while the group retains every window for persistence.
type internal StackLayout = {
    order: List2<Tab>
    front: List2<Tab>
    marks: Map<Tab,StackMark>
    hidden: Map<Tab,Tab>
    groups: (StackKey * Tab list) list
} with
    member this.slot tab = this.hidden.TryFind tab |> Option.defaultValue tab
    member this.group tab = this.groups |> List.tryFind(fun (_,members) -> List.contains tab members)

    member this.draggedStacks (state:StackState) includeGroup =
        this.groups |> List.choose(fun (key,members) ->
            if not (includeGroup key members) then None else
            Some {tabs=members; representative=this.slot members.Head; stackStyle=state.style key
                  automatic=(match key with AppStack _ -> true | _ -> false)
                  isExpanded=state.expanded.Contains key})

    member this.automaticKey tabs =
        match tabs with
        | [] -> None
        | first::_ ->
            match this.group first with
            | Some((AppStack _ as key),members) when set members=set tabs -> Some key
            | _ -> None

    /// One stop per stack, including the windows hidden behind its visible member.
    member this.blocks =
        let bySlot = this.groups |> List.map(fun (_,members) -> this.slot members.Head,members) |> Map.ofList
        this.order.list |> List.choose(fun tab ->
            match this.marks.TryFind tab with
            | Some ExpandedMember -> None
            | _ -> Some(bySlot.TryFind tab |> Option.defaultValue [tab]))

    /// A single tab lands before the next visible block's first window in the full order.
    /// In particular, dragging without crossing a neighbour must not shuffle hidden tabs.
    member this.dropIndex (full:List2<Tab>) tab index =
        if this.groups.IsEmpty then index
        elif this.order.tryAt index=Some tab then full.findIndex ((=) tab)
        else
            let rest = full.where ((<>) tab)
            match (this.order.where ((<>) tab)).tryAt index with
            | None -> rest.count
            | Some next ->
                let first = this.group next |> Option.map(snd >> List.head) |> Option.defaultValue next
                rest.findIndex ((=) first)

    /// A taskbar preview can replace the cached layout without moving a single tab.
    member this.sameRow (other:StackLayout) =
        obj.ReferenceEquals(this,other) ||
        (this.order.list=other.order.list && this.front.list=other.front.list &&
         this.groups=other.groups && this.marks=other.marks)

/// Align a column once at its folded height. Lift it only by the space missing below it.
type StackColumn = {
    folded: Rect
    top: int
    spare: int
} with
    member this.bounds contentHeight =
        let bottom = this.top+this.spare+this.folded.height
        let height = min contentHeight (bottom-this.top)
        Rect(Pt(this.folded.x,min this.folded.y (bottom-height)),Sz(this.folded.width,height))

type internal StackTransition =
    | RowTransition of folded:(int * int) array * expanded:ExpandedRow
    | ColumnTransition of first:int * count:int * scroll:int

/// Keep only geometry and window ids between frames. A window's icon can change at any time.
type internal StackMotion = {
    key: StackKey
    opened: StackLayout
    target: StackLayout
    size: Sz
    direction: TabDirection
    dock: TabDock
    transition: StackTransition
    start: float
    finish: float
} with
    member this.progress elapsed =
        let duration = TabReveal.duration * abs(this.finish-this.start)
        let fraction = if duration=0.0 then 1.0 else min 1.0 (elapsed/duration)
        if fraction>=1.0 then this.finish else this.start + (this.finish-this.start)*TabReveal.ease fraction
    member this.frame progress (strip:TabStripSprite<Tab>) (column:StackColumn option) =
        let between a b = a + int(Math.Round(progress * float(b-a)))
        match this.transition with
        | RowTransition(folded,expanded) ->
            let spans = Array.map2 (fun (a,b) (c,d) ->
                let left = between a c
                left,max (left+1) (between b d)) folded expanded.spans
            {strip with expandedRow=Some {expanded with spans=spans}}
        | ColumnTransition(first,count,scroll) ->
            let reveal = {first=first;count=count;pixels=between 0 (count*strip.rowStep)}
            let frame = {strip with columnReveal=Some reveal}
            let frame =
                match column with
                | None -> frame
                | Some room ->
                    let height = frame.columnContentHeight + (if frame.reserveAddButton then frame.rowStep else 0)
                    {frame with size=(room.bounds height).size}
            {frame with scrollOffset=min scroll frame.scrollMaximum}

module internal TabStacks =
    let motion key first start opening (before:StackLayout,oldRow:TabStripSprite<Tab>) (after:StackLayout,newRow:TabStripSprite<Tab>) =
        let (folded,small),(opened,large) =
            if opening then (before,oldRow),(after,newRow) else (after,newRow),(before,oldRow)
        let create transition =
            { key=key; opened=opened; target=after; size=large.size; direction=large.direction; dock=large.dock
              transition=transition; start=start; finish=if opening then 1.0 else 0.0 }
        if large.isVertical then
            let index = opened.order.findIndex ((=) first)
            let count = opened.order.count-folded.order.count
            Some(create (ColumnTransition(index+1,count,oldRow.scrollOffset)))
        else
            large.expandedRow |> Option.map(fun expanded ->
                let slot = folded.slot first
                let spans =
                    opened.order.list |> List.map(fun tab ->
                        let id = folded.slot tab
                        let box = small.tabBounds id
                        // Reveal the extra members from the folded slot's trailing edge.
                        if id=slot && tab<>first then box.Right,box.Right else box.Left,box.Right) |> List.toArray
                create (RowTransition(spans,expanded)))

    let plain order front = { order=order; front=front; marks=Map.empty; hidden=Map.empty; groups=[] }

    let keyOf (state:StackState) automatic app tab =
        match state.choices.TryFind tab with
        | Some(InStack id) -> Some(ManualStack id)
        | Some SeparateTab | Some DissolvedTab -> None
        | None when not automatic -> None
        | Some AppTab | None -> match app tab with "" -> None | path -> Some(AppStack path)

    let layout mode (state:StackState) eligible app (order:List2<Tab>) (front:List2<Tab>) =
        let automatic = state.automatic mode
        // A newly opened window follows an existing local app stack.
        let localApps =
            if automatic || state.choices.IsEmpty then Set.empty else
            order.list |> List.choose(fun tab ->
                if state.choices.TryFind tab=Some AppTab && eligible tab then
                    match app tab with "" -> None | path -> Some path
                else None) |> Set.ofList
        let key tab =
            if not (eligible tab) then None else
            keyOf state (automatic || (not localApps.IsEmpty && localApps.Contains(app tab))) app tab
        let groups = order.list |> List.groupBy(fun tab ->
            match key tab with Some id -> Choice1Of2 id | None -> Choice2Of2 tab)
        if groups.Length=order.count then plain order front else
        let rank = front.list |> List.mapi(fun i tab -> tab,i) |> Map.ofList
        let mutable marks = Map.empty
        let mutable hidden = Map.empty
        let mutable stacks = []
        let visible =
            groups |> List.collect(fun (key,members) ->
                match key,members with
                | Choice1Of2 id,first::_::_ ->
                    stacks <- (id,members)::stacks
                    let dropdown = state.dropdown mode id
                    if not dropdown && state.expanded.Contains id then
                        let head = AccordionHead(members.Length,true)
                        for tab in members do marks <- marks.Add(tab,if tab=first then head else ExpandedMember)
                        members
                    else
                        let selected = members |> List.minBy(fun tab -> Map.tryFind tab rank |> Option.defaultValue Int32.MaxValue)
                        let head = if dropdown then DropdownHead(members.Length,false) else AccordionHead(members.Length,false)
                        marks <- marks.Add(selected,head)
                        for tab in members do
                            if tab<>selected then hidden <- hidden.Add(tab,selected)
                        [selected]
                | _ -> members)
        { order=List2(visible); front=front.where(fun t -> not(hidden.ContainsKey t))
          marks=marks; hidden=hidden; groups=List.rev stacks }

    /// A stack's members can alternate with other windows in the saved order.
    let reorderMembers members moved order =
        let changes = List.zip members moved |> Map.ofList
        order |> List.map(fun tab ->
            let (Tab hwnd) = changes.TryFind tab |> Option.defaultValue tab
            hwnd)

    /// Inside an open stack only its own slots change. Otherwise step over whole
    /// neighbours, using their first window even when a different member is shown.
    let moveOrder (view:StackLayout) (info:Tab -> TabInfo) order tab places =
        let isPinned t = (info t).isPinned
        match view.marks.TryFind tab,view.group tab with
        | Some mark,Some(_,members) when mark.inAccordion ->
            StripOrder.moveIndex isPinned members tab places
            |> Option.map(fun index ->
                let moved = members |> List.filter ((<>) tab) |> List.insertAt index tab
                reorderMembers members moved order)
        | _,group ->
            let moving = group |> Option.map snd |> Option.defaultValue [tab]
            // A move into the middle of a neighbouring split would snap back
            // when the group puts its panes together again.
            let ownSplit = (info tab).splitOwner
            let stop (Tab hwnd as t) =
                let split = (info t).splitOwner
                split=IntPtr.Zero || split=hwnd || split=ownSplit
            let heads = view.blocks |> List.map List.head |> List.filter stop
            StripOrder.moveIndex isPinned heads moving.Head places
            |> Option.map(fun index ->
                let next = heads |> List.filter ((<>) moving.Head) |> List.tryItem index
                let carried = Set.ofList moving
                let rest = order |> List.filter (carried.Contains >> not)
                let at = next |> Option.map(fun t -> List.findIndex ((=) t) rest) |> Option.defaultValue rest.Length
                let left,right = List.splitAt at rest
                left @ moving @ right |> List.map(fun (Tab hwnd) -> hwnd))

    /// Leaving the first position gives it to the next member, even where the
    /// full order alternates between two stacks.
    let withoutMember (Tab leaving) (members:Tab list) order =
        let slots = members |> List.map(fun (Tab h) -> h)
        let remaining = List.filter ((<>) leaving) slots
        let shifts = List.zip slots (remaining @ [leaving]) |> Map.ofList
        order |> List.map(fun h -> shifts.TryFind h |> Option.defaultValue h) |> List.filter ((<>) leaving)

    /// Use a private stack when the destination already has windows of the same app.
    /// The preview also uses this path, without changing any live window's membership.
    let carry (state:StackState) (stacks:DraggedStack list) automaticKey =
        (state,stacks) ||> List.fold(fun state stack ->
            let key,choices =
                match if stack.automatic then automaticKey stack.tabs else None with
                | Some key -> key,state.choices
                | None ->
                    let id = state.freshId()
                    let choices = (state.choices,stack.tabs) ||> List.fold(fun choices tab -> choices.Add(tab,InStack id))
                    ManualStack id,choices
            let styles =
                if stack.stackStyle=FollowStackSetting then state.styles.Remove key
                else state.styles.Add(key,stack.stackStyle)
            let expanded = if stack.isExpanded then state.expanded.Add key else state.expanded.Remove key
            {state with choices=choices;styles=styles;expanded=expanded})

    /// Both menu availability and the deferred click use the current membership and eligibility.
    let plan (state:StackState) (layout:StackLayout) mode (order:Tab list) eligible app operation =
        let valid tab = List.contains tab order && eligible tab
        let change tabs choice =
            Some(fun () ->
                let value = choice()
                let choices = (state.choices,tabs) ||> List.fold(fun map tab -> Map.change tab (fun _ -> value) map)
                StackState.trim choices)
        let create tabs = change tabs (fun () -> Some(InStack(state.freshId())))
        let separate tabs =
            let fromApp = tabs |> List.exists(fun t ->
                match layout.group t with Some(AppStack _,_) -> true | _ -> false)
            change tabs (fun () -> if state.automatic mode || fromApp then Some SeparateTab else None)
        match operation with
        | StackSelected tabs ->
            let tabs = List.distinct tabs
            if tabs.Length>=2 && List.forall valid tabs then create tabs else None
        | AddToStack(tabs,target) when not tabs.IsEmpty && List.forall valid tabs ->
            match layout.group target with
            | Some(key,members) when tabs |> List.exists(fun tab -> not (List.contains tab members)) ->
                match key with
                | ManualStack id -> change tabs (fun () -> Some(InStack id))
                | AppStack _ -> create (members @ tabs)
            | _ -> None
        | RemoveFromStack tabs when not tabs.IsEmpty && List.forall valid tabs ->
            let members = tabs |> List.filter(fun tab -> (layout.group tab).IsSome)
            if members.IsEmpty then None else separate members
        | StackApp tab when valid tab && (layout.group tab).IsNone && app tab<>"" ->
            let key = app tab
            let members =
                order |> List.filter(fun t ->
                    eligible t && app t=key &&
                    match state.choices.TryFind t with
                    | Some(InStack _) -> false
                    | Some SeparateTab -> t=tab
                    | _ -> true)
            if members.Length<2 || not (List.contains tab members) then None
            elif state.automatic mode then change members (fun () -> None)
            else change members (fun () -> Some AppTab)
        | UnstackApp tab | Unstack tab ->
            layout.group tab |> Option.bind(fun (_,members) ->
                let key = app tab
                if operation=UnstackApp tab && (key="" || List.exists(fun t -> app t<>key) members) then None else
                change members (fun () -> if state.automatic mode then Some DissolvedTab else None))
        | _ -> None

    let withStyle mode (state:StackState) key style =
        let styles = if style=FollowStackSetting then state.styles.Remove key else state.styles.Add(key,style)
        let next = {state with styles=styles}
        if next.dropdown mode key then {next with expanded=next.expanded.Remove key} else next

    /// Adding to an automatic stack gives it a manual id. Carry its style and expansion over.
    let withChoices mode (old:StackState) eligible app order choices carry =
        let state = {old with choices=choices}
        if old.expanded.IsEmpty && old.styles.IsEmpty then state else
        let next = layout mode state eligible app order order
        let mutable opened = Set.empty
        let mutable styles = old.styles |> Map.filter(fun key _ -> not (state.automatic mode) && match key with AppStack _ -> true | _ -> false)
        for key,members in next.groups do
            let previous =
                match carry with
                | Some(target,source) when List.contains target members -> source
                | _ -> key
            if old.expanded.Contains previous then opened <- Set.add key opened
            old.styles.TryFind previous |> Option.iter(fun style -> styles <- Map.add key style styles)
        {state with expanded=opened;styles=styles}

    let carryFrom (view:StackLayout) = function
        | AddToStack(_,target) -> view.group target |> Option.map(fun (key,_) -> target,key)
        | _ -> None

    /// Apply only the edits made in the draft. Other stacks may have changed while it was open.
    let patch (before:StackState) (after:StackState) (live:StackState) =
        let update (old:Map<_,_>) (wanted:Map<_,_>) current =
            let keys = Seq.append old.Keys wanted.Keys |> Set.ofSeq
            (current,keys) ||> Set.fold(fun values key ->
                if old.TryFind key=wanted.TryFind key then values else Map.change key (fun _ -> wanted.TryFind key) values)
        let closed = Set.difference before.expanded after.expanded
        let opened = Set.difference after.expanded before.expanded
        { byApp=(if before.byApp=after.byApp then live.byApp else after.byApp)
          choices=update before.choices after.choices live.choices
          styles=update before.styles after.styles live.styles
          expanded=Set.union opened (Set.difference live.expanded closed) }

/// The strip and the editor offer the same operations against live or staged tab state.
module internal StackMenu =
    type Source = {
        mode: string
        byApp: bool
        toggleByApp: unit -> unit
        groups: unit -> Tab list list
        canEdit: StackOperation -> bool
        edit: StackOperation -> unit
        name: Tab -> string
        /// A private copy, disposed as soon as the destination's menu image is built.
        icon: Tab -> Image option
        style: StackStyle option
        setStyle: StackStyle -> unit
    }

    let itemsFor whole (source:Source) tab (targets:Tab list) =
        let disabled text = CmiRegular {text=text;image=None;flags=List2([MenuFlags.MF_GRAYED]);click=ignore}
        let item text image operation =
            if not (source.canEdit operation) then disabled text else
            CmiRegular {
                text=text; image=image; flags=List2()
                click=fun () -> source.edit operation
            }
        let destinations() =
            source.groups() |> List.indexed |> List.choose(fun (index,members) ->
                let operation = AddToStack(targets,members.Head)
                if source.canEdit operation then Some(index,members,operation) else None)
        let multiple = targets.Length>1
        let addLabel =
            if whole then tr Strings.TabMenu.mergeStacks
            elif multiple then tr Strings.TabMenu.addSelectedToStack
            else tr Strings.TabMenu.addToStack
        let add =
            if (destinations()).IsEmpty then disabled addLabel else
            CmiDeferred(addLabel,fun images ->
                let title tab =
                    let name = (source.name tab).Replace("\t"," ").Replace("\r"," ").Replace("\n"," ").Trim()
                    let elements = Globalization.StringInfo(name)
                    let short = if elements.LengthInTextElements>28 then elements.SubstringByTextElements(0,27)+"…" else name
                    short.Replace("&","&&")
                match destinations() with
                | [] -> [disabled addLabel]
                | stacks ->
                    stacks |> List.map(fun (index,members,operation) ->
                        let entries = members |> List.truncate 2
                        let names = entries |> List.map title |> List.filter (String.IsNullOrEmpty >> not) |> String.concat " · "
                        let label = sprintf "%d · %s (%d)" (index+1) names members.Length
                        let icons = ResizeArray<Image>()
                        try
                            for entry in entries do source.icon entry |> Option.iter icons.Add
                            item label (MenuImages.groupStrip images (List.ofSeq icons)) operation
                        finally
                            for icon in icons do icon.Dispose()))
        let members = source.groups() |> List.tryFind(List.contains tab) |> Option.defaultValue [tab]
        let sameStack = targets |> List.forall(fun t -> List.contains t members)
        [ yield CmiRegular {
              text=tr Strings.TabMenu.stackByApp; image=None
              flags=if source.byApp then List2([MenuFlags.MF_CHECKED]) else List2()
              click=source.toggleByApp }
          let checkedApp = source.canEdit (UnstackApp tab)
          let label = tr Strings.TabMenu.stackThisApp
          if checkedApp then
              yield CmiRegular {
                  text=label; image=None; flags=List2([MenuFlags.MF_CHECKED])
                  click=fun () -> source.edit (UnstackApp tab) }
          else yield item label None (StackApp tab)
          if not whole then yield item (tr Strings.TabMenu.stackSelected) None (StackSelected targets)
          yield CmiSeparator
          yield add
          if not whole then
              let remove = if multiple then Strings.TabMenu.removeSelectedFromStack else Strings.TabMenu.removeFromStack
              yield item (tr remove) None (RemoveFromStack targets)
              if sameStack then yield CmiSeparator
          if sameStack then yield item (tr Strings.TabMenu.unstack) None (Unstack tab)
          match source.style with
          | Some selected when sameStack ->
              yield CmiSection(tr Strings.TabMenu.stackDisplay)
              for label,style in SettingsCatalog.stackStyles do
                  let label =
                      if style<>FollowStackSetting then label else
                      Strings.TabMenu.useGlobalValue (if source.mode="Dropdown" then Strings.Settings.stackDropdown else Strings.Settings.stackAccordion)
                  if style=FollowStackSetting then yield CmiSeparator
                  yield CmiRegular {
                      text=tr label; image=None
                      flags=if style=selected then List2([MenuFlags.MF_CHECKED]) else List2()
                      click=fun () -> source.setStyle style }
          | _ -> () ]

    /// Only the live strip rebuilds its submenu after each choice.
    let items source tab targets =
        itemsFor false source tab targets |> List.map(function
            | CmiRegular entry -> CmiRegular {entry with flags=entry.flags.append(MenuItemFlags.staysOpen)}
            | item -> item)
