namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms

/// A window as the group editor shows it: its tab's name, its icon, and whether it has a
/// picture to show (a minimized window has none).
type GroupEditorWindow = { hwnd:IntPtr; name:string; icon:Image option; minimized:bool }

/// A group's row as it stands: the frame its picture keeps the proportions of and fits its
/// panes to, and its active tab.
type GroupEditorRow = { group:IntPtr option; frame:Rect; active:IntPtr }

/// The popup's sizes, in logical pixels.
module GroupEditorMetrics =
    let width = 1000
    let padding = 24
    /// The scroll thumb over the right margin, and the fade of a row cut at the rows' edge.
    let scrollbar = 4
    let fade = 24
    let rowPadding = 10
    let rowGap = 6
    /// The expanded row's strip is as tall as a tab, so its tabs stay where the folded row had
    /// them and only the content opens under them.
    let stripHeight = 30
    let tabHeight = 30
    let tabMaxWidth = 190
    let tabMinWidth = 44
    let renameMinWidth = 140
    let tabGap = 8
    let wrapGap = 8
    /// Between the tabs of the panes of one split, which stand together.
    let paneGap = 2
    let iconSize = 18
    let cellGap = 4
    let contentMin = 220
    let contentMax = 420
    /// The "Loose windows" label at that row's right end.
    let labelWidth = 128
    /// The longest a row's name is in a menu, so one long window title does not set its width.
    let menuNameLength = 40
    let footerHeight = 44
    let buttonWidth = 84
    let buttonHeight = 30
    let radius = 12
    /// The close cross at an empty cell's corner.
    let cross = 16
    /// How long a tab takes to slide into its new place.
    let slideMs = 150.0
    let closeSlideMs = 320.0
    /// How long a row takes to grow into the expanded view, or to fold back.
    let morphMs = 180.0
    /// The split button at the focused cell's bottom right, and its flyout of shapes.
    let splitButton = 26
    let shapeWidth = 40
    let shapeHeight = 30
    let flyoutGap = 6
    let flyoutPadding = 8

/// A window's picture in its cell: whole, at the window's proportions, as large as the cell
/// allows and centred in it, so the window is seen as it is rather than cut to the cell's shape
/// (filling the cell was tried: a window not of the cell's shape lost its edges).
module GroupEditorPicture =
    /// The carried title can be much narrower than its preview card. Keep the grab point
    /// inside that title at the same relative position, including a bottom-corner press.
    let dragOffset (source:Size) (carried:Size) (point:Point) =
        let along value extent target =
            if extent<=0 || target<=0 then 0
            else min (target-1) (max 0 (int(int64 value*int64 target/int64 extent)))
        Point(along point.X source.Width carried.Width,along point.Y source.Height carried.Height)
    let fit (picture:Rectangle) (source:Sz) =
        if source.width<=0 || source.height<=0 || picture.Width<=0 || picture.Height<=0 then picture
        else
            let byWidth = picture.Width,int(int64 picture.Width*int64 source.height/int64 source.width)
            let w,h = if snd byWidth<=picture.Height then byWidth else int(int64 picture.Height*int64 source.width/int64 source.height),picture.Height
            Rectangle(picture.X+(picture.Width-w)/2,picture.Y+(picture.Height-h)/2,w,h)
    /// The picture shown in two pieces around a corner cut out of it, where the split button
    /// stands: the part above the corner, the whole width, and the part beside it, under that.
    /// DWM draws a thumbnail over whatever the window paints, so the button shows only through
    /// a hole in the picture.
    let aroundCorner (shown:Rectangle) (corner:Rectangle) =
        let above = Rectangle.Intersect(shown,Rectangle(shown.X,shown.Y,shown.Width,max 0 (corner.Y-shown.Y)))
        let beside = Rectangle.Intersect(shown,Rectangle(shown.X,corner.Y,max 0 (corner.X-shown.X),max 0 (shown.Bottom-corner.Y)))
        above,beside

/// What a drag is aimed at: a place among a row's tabs, a cell's middle or edge in a row's
/// picture (the whole at []), the loose row, or a new group.
type DragAim =
    | StripSlot of row:int * slot:int
    | StackSlot of row:int * slot:EditorStackSlot * indicator:Rectangle
    | CellMiddle of row:int * PanePath
    | CellEdge of row:int * PanePath * SplitAxis * Side
    /// The bin, whose windows close on Save.
    | CloseRow
    | LooseRow
    /// The band under the New group row: a row of the one window, a group of its own.
    | NewGroupRow
    /// The band a row left empty while the drag lasts: the tab carried back onto it puts the group back.
    | VacatedRow of int

/// Where the pointer would drop the whole group.
type RowAim =
    | IntoRow of int
    | IntoDesktop of EditorDesktopTarget
    /// The bin: every window of the row closes on Save.
    | CloseAll
    | UngroupAll

/// A press on the blank part of a row picks up the entire group.
type GroupEditorRowDrag = { index:int; start:Point; at:Point; offset:Point; aim:RowAim option; begun:bool }

type GroupEditorDrag = { hwnd:IntPtr; start:Point; at:Point; aim:DragAim option; fits:bool; begun:bool
                         /// Where in the tab the press was, so the tab in hand stays under the pointer as it was.
                         offset:Point
                         /// The draft and the selection as the tab was taken: back to them when it is carried
                         /// off the rows, as if it had not moved.
                         origin:DesktopDraft; originSelected:IntPtr
                         stack:GroupEditorBlock option }

/// One row as drawn: its band, its tabs, and, expanded, its content with the cells in it.
type GroupEditorRowLayout = {
    index:int
    band:Rectangle
    toggle:Rectangle
    expanded:bool
    tabs:(IntPtr * Rectangle) list
    blocks:GroupEditorBlock list
    picture:Rectangle
    cells:(PanePath * Pane * Rectangle) list
    /// The cell in focus, in the expanded row: the selected tab's, or the one the keys moved to.
    focused:PanePath option
    splitButton:Rectangle option
    shapes:(PaneShape * Rectangle) list }

/// How a tab block is drawn: where, in the accent when selected, with the pane mark, standing
/// on the content in the expanded row; blank where the tab in hand stands now, an open slot;
/// and a ghost where it came from, a faded copy veiled in its band's colour.
type GroupEditorTabLook = { rect:Rectangle; selected:bool; seamAfter:bool; onContent:bool; blank:bool; ghost:bool; band:Color
                            head:GroupEditorBlock option
                            /// Under the pointer: a shade lighter, so the tab answers the hover.
                            hot:bool }

/// Where the tab in hand came from, while it stands elsewhere: a row and its place among the
/// tabs there, the loose row and its place there, or the band its row left empty.
type GhostPlace =
    | GhostInRow of int * int
    | GhostInLoose of int
    | GhostInVacated

/// A row growing or folding: the picture as it was, with where its rows, loose row and bottom
/// stood, blended towards the picture as it is over a few frames.
type GroupEditorMorph = { from:Bitmap; fromRows:Rectangle list; fromPanels:Rectangle list; fromTabs:Map<IntPtr,Rectangle>; fromLoose:int; fromHeight:int; start:DateTime }

/// Where the picture's parts are, in the popup's own coordinates before scrolling.
type GroupEditorLayout = {
    rows:GroupEditorRowLayout list
    loose:Rectangle
    looseTabs:(IntPtr * Rectangle) list
    /// The band under the New group row that starts a group of one.
    newGroup:Rectangle
    /// The bin under the band, and the tabs in it.
    closing:Rectangle
    closingTabs:(IntPtr * Rectangle) list
    /// Bands kept where rows emptied by the drag in hand were, so nothing shifts under the pointer.
    vacated:Rectangle list
    /// Where the tab in hand came from, kept by a faded copy of it, while it stands elsewhere.
    ghost:GhostPlace option
    save:Rectangle
    cancel:Rectangle
    /// The rows' height, which the popup scrolls when it is taller than the screen allows; the
    /// footer with the buttons stays in sight under them.
    body:int
    /// The whole picture's height, the footer included.
    height:int }

/// Interpolate the editor's presentation without changing the draft or its hit targets.
/// Reversing a toggle starts from the last frame, including any partially revealed tabs.
type GroupEditorStackMotion(before:GroupEditorLayout, after:GroupEditorLayout, oldScroll:int, newScroll:int) =
    let mutable frame = before
    let mutable position = oldScroll
    let step t a b = a+int(Math.Round(float (b-a)*t))
    let rect x y (a:Rectangle) (b:Rectangle) =
        Rectangle.FromLTRB(step x a.Left b.Left,step y a.Top b.Top,step x a.Right b.Right,step y a.Bottom b.Bottom)

    // A stack crossing a line break first moves down to make room. On the way
    // back the tabs shrink horizontally before the next line moves up.
    let wrap =
        List.zip before.rows after.rows |> List.tryPick(fun (a,b) ->
            List.zip a.blocks b.blocks |> List.tryPick(fun (x,y) ->
                let dy = (y.bounds.Top-b.band.Top)-(x.bounds.Top-a.band.Top)
                if x.bounds.Left=y.bounds.Left || dy=0 then None else Some(dy>0)))
    let progress elapsed =
        let ease value = TabReveal.ease (max 0.0 (min 1.0 value))
        match wrap with
        | Some true -> ease ((elapsed-0.33)/0.67), ease (elapsed/0.33)
        | Some false -> ease (elapsed/0.67), ease ((elapsed-0.67)/0.33)
        | None -> ease elapsed, ease elapsed

    // The first member uses the folded slot, even if the representative is
    // another window. Its neighbours grow from the right edge of that slot.
    let block x y (a:GroupEditorBlock) (b:GroupEditorBlock) =
        let full = if a.items.Length>b.items.Length then a else b
        let slots (side:GroupEditorBlock) =
            if side.items.Length=full.items.Length then List.map snd side.items else
            let left = full.items |> List.map(fun (_,r) -> r.Left) |> List.min
            full.items |> List.mapi(fun i (_,r) ->
                if i=0 then side.bounds
                elif r.Top=full.bounds.Top then Rectangle(side.bounds.Right,side.bounds.Y,0,side.bounds.Height)
                else Rectangle(left,side.bounds.Bottom,0,0))
        let items = List.map3 (fun (h,_) p q -> h,rect x y p q) full.items (slots a) (slots b)
        // Keep the chevron on the desktop style's axis throughout the transition.
        {b with items=items;capsule=rect x y a.capsule b.capsule}

    let row x y (a:GroupEditorRowLayout) (b:GroupEditorRowLayout) =
        if a=b then b else
        let move = rect x y
        let blocks = List.map2 (block x y) a.blocks b.blocks
        let tabs =
            if blocks.IsEmpty then List.map2 (fun (_,p) (h,q) -> h,move p q) a.tabs b.tabs
            else blocks |> List.collect(fun each -> each.items)
        {b with band=move a.band b.band; toggle=move a.toggle b.toggle; blocks=blocks; tabs=tabs
                picture=move a.picture b.picture
                cells=List.map2 (fun (_,_,p) (path,pane,q) -> path,pane,move p q) a.cells b.cells
                splitButton=Option.map2 move a.splitButton b.splitButton}

    member _.Frame = frame
    member _.Scroll = position
    member _.Advance(milliseconds:float) =
        let elapsed = milliseconds/TabReveal.duration
        if elapsed>=1.0 then
            frame <- after
            position <- newScroll
            false
        else
            let x,y = progress elapsed
            let move = rect x y
            let tabs = List.map2 (fun (_,p) (h,q) -> h,move p q)
            position <- step y oldScroll newScroll
            frame <- {after with rows=List.map2 (row x y) before.rows after.rows
                                 loose=move before.loose after.loose
                                 looseTabs=tabs before.looseTabs after.looseTabs
                                 closingTabs=tabs before.closingTabs after.closingTabs
                                 body=step y before.body after.body
                                 height=step y before.height after.height}
            true

/// The group editor: every group of the desktop as a row of its tabs, the loose windows as a
/// row of their own, and a band to drop a window on for a new group. A row expanded shows the
/// group large: its tabs along the top as the strip draws
/// them, and under them what the group shows with the selected tab active, each pane with its
/// window's live picture. Tabs drag within a row and between rows; the split
/// button cuts the focused cell into a shape with empty slots to fill. Edits change a draft;
/// Save turns the draft into a plan for `GroupEditorApply`, Esc or clicking elsewhere leaves
/// everything as it was. Used once.
/// The tab in hand, shown in a see-through window of its own over the popup: drawn in the
/// popup itself it went under the pictures DWM draws over the cells.
type GroupEditorDragImage(owner:Form) =
    let os = OS()
    let helper =
        os.createWindow (fun message -> message.def()) WindowsStyles.WS_POPUP
            (WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
             WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TRANSPARENT)
    let window = os.windowFromHwnd(helper.hwnd)
    let mutable shown : Bitmap option = None
    do window.setParent(os.windowFromHwnd(owner.Handle))
    member _.Show(image:Bitmap,at:Point) =
        match shown with
        | Some previous when obj.ReferenceEquals(previous,image) -> window.updateLocation(at.Pt)
        | _ ->
            Win32Helper.UpdateLayeredWindow(helper.hwnd,at,image,255uy)
            window.showNoActivate()
            shown <- Some image
    member _.Hide() =
        window.hide()
        shown <- None
    interface IDisposable with
        member _.Dispose() = (helper :?> IDisposable).Dispose()

/// Synthetic tab IDs only live inside the editor. Resolve them before planning any native work.
type GroupEditorSave = {
    original:DesktopDraft
    draft:DesktopDraft
    pending:Map<IntPtr,IntPtr>
    names:Map<IntPtr,string option> }
with
    member this.Launches =
        this.pending |> Map.toList |> List.filter(fun (id,_) ->
            match DesktopDraft.find id this.draft with InGroup _ | Loose -> true | _ -> false)
    member private this.Materialize(opened:Map<IntPtr,IntPtr>) =
        let actual h = opened.TryFind h |> Option.defaultValue h
        let keep h = not(this.pending.ContainsKey h) || opened.ContainsKey h
        let rec node = function
            | Leaf(Occupied h) -> Leaf(Occupied(actual h))
            | Leaf Empty -> Leaf Empty
            | Branch t -> Branch(tree t)
        and tree t = {t with first=node t.first; second=node t.second}
        let rows = this.draft.groups |> List.choose(fun row ->
            let row = row.tabs |> List.filter(keep >> not) |> List.fold(fun g h -> GroupDraft.removeWindow h g) row
            if row.tabs.IsEmpty then None else
            let choices = row.stackState.choices |> Map.toList |> List.map(fun (Tab id,choice) -> Tab(actual id),choice) |> Map.ofList
            Some {row with tabs=List.map actual row.tabs; pinned=Set.map actual row.pinned
                           stackState={row.stackState with choices=choices}
                           appArrivals=Set.map actual row.appArrivals; panes=Option.map node row.panes
                           others=row.others |> List.map(fun s -> {s with tree=tree s.tree})})
        let after = {this.draft with groups=rows; loose=this.draft.loose |> List.filter keep |> List.map actual
                                     closing=this.draft.closing |> List.filter keep}
        let changes = this.names |> Map.toList |> List.choose(fun (id,name) ->
            match DesktopDraft.find (actual id) after with
            | InGroup _ | Loose -> Some(actual id,name)
            | _ -> None)
        after,changes

    member this.Resolve opened =
        let after,changes = this.Materialize opened
        DesktopPlan.make this.original after,changes

    /// Only the arriving tab can join. Earlier edits, including closes, have already run.
    member this.Arrival(opened:Map<IntPtr,IntPtr>,hwnd) =
        let after,_ = this.Materialize opened
        after.groups |> List.tryFind(fun row -> List.contains hwnd row.tabs)
        |> Option.map(fun row ->
            let prior = GroupDraft.removeWindow hwnd row
            let layout = GroupDraft.toLayout row
            let others = GroupDraft.savedOthers row
            let changed = layout<>GroupDraft.toLayout prior || others<>GroupDraft.savedOthers prior
            prior,{group=row.group; tabs=row.tabs; joining=[hwnd]; appArrivals=Set.intersect row.appArrivals (Set.singleton hwnd)
                   stackChange=(if prior.stackState=row.stackState then None else Some(prior.stackState,row.stackState))
                   reorder=true; layout=(if changed then Some layout else None)
                   parkedLayouts=(if changed then Some others else None)})

/// The editor opens on the screen of the foreground window.
type GroupEditorForm(draft:DesktopDraft, rows:GroupEditorRow list, windows:GroupEditorWindow list, expanded:int option, ?front:Rect, ?previews:bool, ?appKey:(IntPtr -> string), ?temporary:Set<IntPtr>, ?originalTitle:(IntPtr -> string), ?stackMode:string, ?stackFront:IntPtr list, ?desktops:EditorDesktops,
                     ?manageDesktops:EditorDesktopManagement,
                     ?switchDesktop:IntPtr -> Guid -> Threading.CancellationToken -> (unit -> unit) -> (Guid option -> unit) -> unit,
                     ?createDesktopSlide:Form * int -> EditorSlideRequest option,
                     ?renameDesktop:Guid -> string -> string -> Threading.CancellationToken -> (string option -> unit) -> unit,
                     ?commitDesktops:GroupEditorSave -> EditorDesktopMove list -> (DesktopMoveResult -> unit) -> unit) =
    let temporary = defaultArg temporary Set.empty
    let palette = SettingsColors.current()
    let highContrast = SystemInformation.HighContrast
    let scale = Dpi.scale
    let bodyFont = SettingsUi.defaultBodyFont()
    let hintFont = SettingsUi.font (UiFace.small (SettingsUi.defaultFamily())) 9.0f FontStyle.Regular
    let before = draft
    let mutable desktops = defaultArg desktops EditorPages.single
    let initial,initialPages = EditorPages.split desktops before
    let mutable pages = initialPages
    let mutable systemDesktop = desktops.visible
    let systemDesktopChanged = Event<unit>()
    let recheckDesktop = Event<unit>()
    let mutable observedDesktop = None
    let confirmDesktop id =
        if id<>Guid.Empty && id<>systemDesktop then
            systemDesktop <- id
            systemDesktopChanged.Trigger()
    let switchLifetime = new Threading.CancellationTokenSource()
    let mutable switching = false
    let mutable switchFailed = false
    let mutable renamingDesktop = false
    let mutable renameFailed = false
    let mutable queuedRename : (unit -> unit) option = None
    let mutable nextDesktop = None
    let mutable saveAfterDesktop = false
    let mutable desktopChangeFailed = false
    let hasDesktopBar = not initialPages.others.IsEmpty || (manageDesktops.IsSome && not desktops.tabs.IsEmpty)
    let desktopBar =
        if hasDesktopBar then Some(new EditorDesktopBar(desktops,bodyFont,hintFont,renameDesktop.IsSome,manageDesktops.IsSome))
        else None
    let editingDesktop() = desktopBar |> Option.exists(fun bar -> bar.Editing)
    let mutable previews = defaultArg previews (SettingsCatalog.toggleDefault "groupEditorPreviews" false)
    let mutable pendingPreviews : bool option = None
    let previewChanged = Event<bool>()
    let previewThumbs = new GroupEditorPreviews()
    let dragScrollTimer = new Timer(Interval=30)
    let mutable pointer = Point.Empty
    let mutable current = initial
    /// The group of the row expanded, by its strip, or by its first tab for a group made here.
    let mutable expandedKey : (IntPtr option * IntPtr) option =
        expanded |> Option.bind(fun index -> initial.groups |> List.tryItem index) |> Option.map(fun g -> g.group,List.head g.tabs)
    let selection = TabSelection(explicitMarks=true)
    let mutable openedStacks : IntPtr list = []
    let mutable stackFocus : IntPtr option = None
    let mutable hoveredStack : IntPtr option = None
    let mutable batchSlot : (int * int) option = None
    let mutable batch = []
    let mutable completeClick : unit -> unit = ignore
    let mutable modifiedPress = false
    let mutable selected = IntPtr.Zero
    /// The cell the keys moved the focus to, in place of the selected tab's.
    let mutable cellFocus : PanePath option = None
    let mutable hovered : IntPtr option = None
    let mutable hotButtonBounds : Rectangle option = None
    let mutable hoveredRow : int option = None
    let mutable pendingButton : (Rectangle * (unit -> unit)) option = None
    let mutable hoveredCell : PanePath option = None
    /// The row whose split button is under the pointer.
    let mutable hoveredButton : int option = None
    /// Save (true) or Cancel (false) under the pointer.
    let mutable hoveredAction : bool option = None
    let mutable drag : GroupEditorDrag option = None
    /// The tab in hand is out of its strip while it is over the expanded row's content: the drop
    /// lands in a cell, so the strip closes up, as the real strip does when a tab is dragged off.
    let mutable lifted = false
    let mutable rowDrag : GroupEditorRowDrag option = None
    let mutable compactDrag = false
    let mutable flyout = false
    let mutable scroll = 0
    let mutable closed = false
    let mutable saving = false
    /// What the frame adds around the client area, known once the window exists.
    let mutable frameHeight = 0
    /// The scroll thumb in hand: where the pointer took it and the scroll then.
    let mutable scrollDrag : (int * int) option = None
    /// Where the wheel is taking the rows: the scroll eases there over a few frames.
    let mutable scrollTarget : int option = None
    let scrollTimer = new Timer(Interval=15)
    let thumbs = Dictionary<IntPtr,IntPtr>()
    /// The second piece of the picture of the window in the focused cell, beside the split button.
    let corners = Dictionary<IntPtr,IntPtr>()
    let mutable bitmap : Bitmap = null
    /// Tabs on their way to where the last change put them, by where each was: slid into place
    /// over a few frames rather than jumping there, drawn over the picture, which leaves them out.
    let mutable sliding : Map<IntPtr,Rectangle> = Map.empty
    let mutable slideStart = DateTime.MinValue
    let slideTimer = new Timer(Interval=15)
    let mutable stackMotion : GroupEditorStackMotion option = None
    let stopStackMotion() =
        stackMotion <- None
        if sliding.IsEmpty then slideTimer.Stop()
    let mutable closingSlide = false
    let slideDuration() = if closingSlide then GroupEditorMetrics.closeSlideMs else GroupEditorMetrics.slideMs
    let slideDone() = (DateTime.UtcNow-slideStart).TotalMilliseconds>=slideDuration()
    let menuImages = ResizeArray<Img>()
    let clearMenuImages() =
        for image in menuImages do image.bitmap.Dispose()
        menuImages.Clear()
    let mutable menu : ThemedContextMenu option = None
    /// The full name of the tab under the pointer, where the tab cuts it short: shown once the
    /// pointer has rested on it, as on the strip, and moved straight to the next cut tab while
    /// one shows.
    let titleTimer = new Timer(Interval=500)
    let mutable titleTip : TabTitleTip option = None
    let mutable titleTab : IntPtr option = None
    let hideTitle() =
        titleTimer.Stop()
        titleTip |> Option.iter(fun tip -> tip.hide())
    /// When a click outside the menu last closed it: that click reaches the popup after the menu
    /// has gone, and closing it is all it does.
    let mutable menuClosedAt = DateTime.MinValue
    let mutable closingClick = false
    /// Rows the drag in hand emptied, each as where its band stays (before which group, by index),
    /// how tall, and the group it was: the rows below would otherwise move up under the pointer,
    /// and the next move or the drop would land the tab where it was not aimed; carried back onto
    /// the band, the tab puts its group back as it was, which undoes the drag. Gone with the drag.
    let mutable vacated : (int * int * GroupDraft) list = []
    let mutable morph : GroupEditorMorph option = None
    let morphTimer = new Timer(Interval=15)
    /// How far the rows have come from where they were, eased out.
    let morphT() =
        morph |> Option.map(fun m ->
            let t = min 1.0 ((DateTime.UtcNow-m.start).TotalMilliseconds/GroupEditorMetrics.morphMs)
            1.0-(1.0-t)*(1.0-t)*(1.0-t)) |> Option.defaultValue 1.0
    let morphLerp (t:float) (a:int) (b:int) = a+int(Math.Round(float(b-a)*t))
    let morphRect t (a:Rectangle) (b:Rectangle) =
        Rectangle(morphLerp t a.X b.X,morphLerp t a.Y b.Y,morphLerp t a.Width b.Width,morphLerp t a.Height b.Height)
    let animatedTab hwnd rect =
        morph |> Option.bind(fun m -> m.fromTabs.TryFind hwnd) |> Option.map(fun before -> morphRect (morphT()) before rect) |> Option.defaultValue rect
    let endMorph() =
        morphTimer.Stop()
        morph |> Option.iter(fun m -> m.from.Dispose())
        morph <- None
    let ended = Event<unit>()
    let saved = Event<GroupEditorSave>()
    let template = Event<(IntPtr * bool) list>()
    let mutable names : Map<IntPtr,string option> = Map.empty
    let mutable pending : Map<IntPtr,IntPtr> = Map.empty
    // Windows launches new apps on the desktop in view when the draft saves.
    let launchesElsewhere() =
        not pending.IsEmpty && pages.others.Add(pages.active,current) |> Map.exists(fun id page ->
            id<>systemDesktop && pending |> Map.exists(fun h _ ->
                match DesktopDraft.find h page with InGroup _ | Loose -> true | _ -> false))
    let source h = pending.TryFind h |> Option.defaultValue h
    let mutable loadedIcons : Map<IntPtr,Image> = Map.empty
    let byHwnd = windows |> List.map(fun window -> window.hwnd,window) |> Map.ofList
    let nameOf hwnd =
        match names.TryFind hwnd with
        | Some(Some value) -> value
        | _ when pending.ContainsKey hwnd -> tr Strings.TabMenu.newTab
        | Some None when originalTitle.IsSome -> originalTitle.Value hwnd
        | _ -> byHwnd.TryFind hwnd |> Option.map(fun window -> window.name) |> Option.defaultValue ""
    let iconOf id = let hwnd = source id in loadedIcons.TryFind hwnd |> Option.orElseWith(fun () -> byHwnd.TryFind hwnd |> Option.bind(fun window -> window.icon))
    let hasPicture hwnd = byHwnd.TryFind hwnd |> Option.exists(fun window -> not window.minimized)
    let fallbackFrame = rows |> List.tryHead |> Option.map(fun row -> row.frame) |> Option.defaultValue (Rect(Pt(),Sz(1600,900)))
    /// The screen the popup opens on: the one with the window in front, or the first row's.
    let area = Screen.FromRectangle((defaultArg front fallbackFrame).Rectangle).WorkingArea
    let pad = scale GroupEditorMetrics.padding
    let toolbarHeight = scale 44
    let headerHeight = toolbarHeight + (desktopBar |> Option.map(fun bar -> bar.Height) |> Option.defaultValue 0)
    // Keep both kinds of drag image below the fixed desktop bar. Hit testing
    // still follows the pointer, even when the list is scrolled.
    let dragTop y = if hasDesktopBar then max headerHeight y else y
    /// The popup's width and height follow its window: as it opens, what the rows need within
    /// the screen; sized by the user, maximized or not, whatever they made it.
    let mutable width = min (scale GroupEditorMetrics.width) (area.Width-scale 32)
    let mutable inner = width-2*pad
    let maxHeight = area.Height*3/4
    /// What the popup may be tall, in client pixels: three quarters of the work area, and, once
    /// placed, what is left under its top, since growing never moves it up.
    let mutable heightLimit = maxHeight
    /// Rows scroll inside the opening size or the size the user chose.
    let mutable fixedHeight : int option = None
    let viewHeight (l:GroupEditorLayout) = match fixedHeight with Some h -> h | None -> min l.height heightLimit
    let rowPad = scale GroupEditorMetrics.rowPadding
    let actionSize = scale 24
    let actionWidth = 2*actionSize+scale 6
    let rowClose (row:GroupEditorRowLayout) = Rectangle(row.toggle.X-actionSize,row.toggle.Y,actionSize,actionSize)
    let tabClose (r:Rectangle) =
        let side = scale 18
        Rectangle(r.Right-scale 2-side,r.Y+((if previews then scale GroupEditorMetrics.tabHeight else r.Height)-side)/2,side,side)
    let groups() = current.groups
    let appOf = source >> defaultArg appKey (fun _ -> "") >> AppIdentity.key
    let stackMode = defaultArg stackMode "Off"
    let frontRank = defaultArg stackFront (rows |> List.map(fun row -> row.active)) |> List.mapi(fun i hwnd -> hwnd,i) |> Map.ofList
    let rank h = frontRank.TryFind h |> Option.defaultValue Int32.MaxValue
    // Layout, toolbar availability and hit testing all consult the same immutable
    // row. Reuse its projection without retaining drafts discarded during a drag.
    let projections = Runtime.CompilerServices.ConditionalWeakTable<GroupDraft,EditorStacks>()
    let stacksOf row = projections.GetValue(row,fun g -> EditorStacks(g,stackMode,appOf,rank))
    let mutable orderedDraft = None
    let ordered() =
        match orderedDraft with
        | Some(draft,tabs) when obj.ReferenceEquals(current,draft) -> tabs
        | _ ->
            let order = groups() |> List.collect(fun row -> (stacksOf row).blocks |> List.concat)
            let tabs = order @ current.loose @ current.closing
            orderedDraft <- Some(current,tabs)
            tabs
    /// Track all members so moving the leading window cannot collapse the rest.
    let isOpen members = members |> List.exists(fun h -> List.contains h openedStacks)
    let setOpen members opened =
        let others = openedStacks |> List.filter(fun h -> not(List.contains h members))
        openedStacks <- if opened then members @ others else others
    let stackOf hwnd =
        match DesktopDraft.find hwnd current with
        | InGroup i -> (stacksOf current.groups.[i]).group hwnd
        | _ -> None
    let reveal hwnd = stackOf hwnd |> Option.iter(fun members -> setOpen members true)
    /// Keep group clicks distinct from individually selecting every tab, even in a one-tab group.
    let mutable groupMarks = Set.empty<IntPtr>
    let updateGroupMarks() =
        groupMarks <-
            groups()
            |> List.filter(fun g -> g.tabs |> List.forall(fun h -> groupMarks.Contains h && selection.contains h))
            |> List.collect(fun g -> g.tabs)
            |> Set.ofList
    let groupAt index = current.groups |> List.tryItem index
    let wholeRow (draft:DesktopDraft) (tabs:IntPtr list) =
        let wanted = set tabs
        draft.groups |> List.tryFindIndex(fun row -> row.tabs.Length=tabs.Length && set row.tabs=wanted)
    /// The row's frame and active tab as it stands; a group made here takes the first row's frame.
    let infoOf index =
        match groupAt index with
        | Some g ->
            let known = g.group |> Option.bind(fun strip -> rows |> List.tryFind(fun row -> row.group=Some strip))
            let active = known |> Option.map(fun row -> row.active) |> Option.filter(fun hwnd -> List.contains hwnd g.tabs) |> Option.defaultValue (List.head g.tabs)
            {group=g.group; frame=(known |> Option.map(fun row -> row.frame) |> Option.defaultValue fallbackFrame); active=active}
        | None -> {group=None; frame=fallbackFrame; active=IntPtr.Zero}
    let expandedRow() =
        expandedKey |> Option.bind(fun (strip,firstTab) ->
            groups() |> List.tryFindIndex(fun g -> (strip.IsSome && g.group=strip) || (strip.IsNone && List.contains firstTab g.tabs)))
    /// The selected tab, or the first when it is gone.
    let reselect() =
        match expandedRow() with
        | Some index ->
            let g = (groupAt index).Value
            if not(List.contains selected g.tabs) then selected <- (infoOf index).active
        | None -> selected <- IntPtr.Zero
    do
        selected <- expanded |> Option.map(fun index -> (infoOf index).active) |> Option.defaultValue IntPtr.Zero
        reselect()
    /// The selected colour: the accent over the surface.
    let tint (color:Color) (over:Color) (amount:float) =
        let mix (a:byte) (b:byte) = int(float b+(float a-float b)*amount)
        Color.FromArgb(mix color.R over.R,mix color.G over.G,mix color.B over.B)
    /// The popup's own colour, the Settings window's: the rows' bands stand on it a step
    /// lighter, and the tabs on them another step, as the Settings controls do.
    let surface = if highContrast then SystemColors.Window else palette.background
    let selectedFill = if highContrast then SystemColors.Highlight else tint palette.accent surface 0.28
    let accent = if highContrast then SystemColors.Highlight else palette.accent
    let textOn = if highContrast then SystemColors.WindowText else palette.text
    let rowFill =
        if highContrast then SystemColors.Control
        elif ThemeService.currentIsDark() then palette.surface
        else tint palette.text palette.background 0.035
    let looseFill = if highContrast then SystemColors.Control else tint palette.surface palette.background 0.5
    /// The bin's edge, and what lights it under a drag: the red Windows warns in, as a refusal is
    /// said in the palette, since what goes in it closes.
    let warning = palette.error
    let tabFill = if highContrast then SystemColors.Window else palette.selection
    /// The content's colour, which the selected tab takes to join it: a tab is lit no other way.
    let contentFill = if highContrast then SystemColors.Control else palette.background
    /// A tab under the pointer, a step lighter than the others.
    let hotFill = if highContrast then SystemColors.Highlight else tint palette.text palette.selection 0.1
    /// A selected tab under the pointer: the content's colour with a wash of the accent over it,
    /// so it stays near the content it is joined to and apart from the other tabs' hover.
    let selectedHotFill = if highContrast then SystemColors.Highlight else tint palette.accent contentFill 0.18
    let textFlags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.NoPadding
    let measure (font:Font) (text:string) = TextRenderer.MeasureText(text,font,Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine).Width
    let rounded (r:Rectangle) radius = SettingsShapes.rounded (RectangleF(float32 r.X,float32 r.Y,float32 r.Width,float32 r.Height)) (float32 radius)
    /// Rounded at the top only: a tab standing on the content, as the strip's tabs do.
    let roundedTop (r:Rectangle) (radius:int) closeBottom =
        let path = new Drawing2D.GraphicsPath()
        let d = float32(min (2*radius) (min r.Width r.Height))
        let x,y,w,h = float32 r.X,float32 r.Y,float32 r.Width,float32 r.Height
        if d>0.0f then
            path.AddLine(x,y+h,x,y+d/2.0f)
            path.AddArc(x,y,d,d,180.0f,90.0f)
            path.AddArc(x+w-d,y,d,d,270.0f,90.0f)
            path.AddLine(x+w,y+d/2.0f,x+w,y+h)
        else path.AddRectangle(r)
        if closeBottom then path.CloseFigure()
        path
    let toRect (r:Rectangle) = Rect(Pt(r.X,r.Y),Sz(r.Width,r.Height))
    let gap = scale SplitMetrics.gap
    let minPane = scale SplitMetrics.minPane
    let fitsIn index (candidate:GroupDraft) = GroupDraft.fits gap minPane (infoOf index).frame candidate
    /// Cache title measurements until a rename or history change.
    let widths = Dictionary<IntPtr,int>()
    let closeRoom = scale 12
    let titleWidth hwnd =
        let name =
            match widths.TryGetValue hwnd with
            | true,w -> w
            | _ ->
                let w = measure bodyFont (nameOf hwnd)
                widths.[hwnd] <- w
                w
        name+scale GroupEditorMetrics.iconSize+scale 8+scale 6+scale 5
    let naturalWidth hwnd =
        // Room after the name for the seam button, which stands half over the tab's end.
        let seamAfter = current.groups |> List.exists(GroupDraft.seamAfter hwnd)
        titleWidth hwnd+(if seamAfter then scale 8 else 0)
    let mutable editing : IntPtr option = None
    let fitEditor hwnd width =
        if editing=Some hwnd then max (scale GroupEditorMetrics.renameMinWidth) width else width
    let tabWidth hwnd = min (scale GroupEditorMetrics.tabMaxWidth) (naturalWidth hwnd) |> fitEditor hwnd
    /// Whether the tab, at the width it got, cuts its name short.
    let nameCut hwnd (r:Rectangle) =
        r.Width < (if List.contains hwnd current.closing then naturalWidth hwnd else titleWidth hwnd+closeRoom)

    /// Share only the space left after wrapping, so the close button never costs a line.
    let reserveCloseRoom right (tabs:(IntPtr * Rectangle) list) =
        if previews then tabs else
        tabs |> List.groupBy(fun (_,r) -> r.Y) |> List.collect(fun (_,line) ->
            let spare = right-(snd (List.last line)).Right
            if spare<=0 then line else
            let requests = line |> List.map(fun (hwnd,r) ->
                if List.contains hwnd current.closing then 0
                else max 0 (min (scale GroupEditorMetrics.tabMaxWidth) (titleWidth hwnd+closeRoom)-r.Width))
            let total = List.sum requests
            if total=0 then line else
            let room = min total spare
            let offset requested = room*requested/total
            List.zip line requests |> List.mapFold(fun used ((hwnd,r),extra) ->
                let shift = offset used
                let added = offset (used+extra)-shift
                (hwnd,Rectangle(r.X+shift,r.Y,r.Width+added,r.Height)),used+extra) 0 |> fst)

    /// The caption after the title: the rows and the windows in all.
    let summary() = tr (Strings.GroupEditor.summary (groups()).Length ((groups() |> List.sumBy(fun g -> g.tabs.Length))+current.loose.Length))

    /// The gap after a tab: closed to a sliver between the tabs of the panes of one split, which
    /// stand together, so the strip says which windows share the content.
    let gapBetween (inPane:IntPtr -> IntPtr -> bool) a b = if inPane a b then scale GroupEditorMetrics.paneGap else scale GroupEditorMetrics.tabGap
    /// Tabs wrapped into lines within the width, from the top left.
    let wrapTabs (inPane:IntPtr -> IntPtr -> bool) (order:IntPtr list) (left:int) (top:int) (width:int) =
        let lineGap = scale GroupEditorMetrics.wrapGap
        let tabHeight = scale (GroupEditorMetrics.tabHeight + if previews then GroupEditorPreview.height else 0)
        // Let preview cards give up a little width before losing a column to the row buttons.
        let gap = scale GroupEditorMetrics.tabGap
        let columns = max 1 ((width+gap)/(scale 164+gap))
        let cardWidth = min (scale GroupEditorPreview.width) ((width+gap)/columns-gap)
        let placed,(_,y,_) =
            order |> List.mapFold(fun (x,y,prev) hwnd ->
                let w = min width (if previews then fitEditor hwnd cardWidth else tabWidth hwnd)
                let x = match prev with Some p -> x+gapBetween inPane p hwnd | None -> x
                let x,y = if x>left && x+w>left+width then left,y+tabHeight+lineGap else x,y
                (hwnd,Rectangle(x,y,w,tabHeight)),(x+w,y,Some hwnd)) (left,top,None)
        reserveCloseRoom (left+width) placed,(if order.IsEmpty then top else y+tabHeight)
    /// Tabs in one line, all shrunk alike when they overflow.
    let stripTabs (inPane:IntPtr -> IntPtr -> bool) (order:IntPtr list) (left:int) (top:int) (width:int) =
        if order.IsEmpty then []
        else
            let natural = order |> List.map tabWidth
            let gaps = order |> List.pairwise |> List.map(fun (a,b) -> gapBetween inPane a b)
            // Only the other tabs shrink while the title field has focus.
            let reserved = editing |> Option.filter(fun h -> List.contains h order) |> Option.map tabWidth |> Option.defaultValue 0
            let available = width-List.sum gaps-reserved
            let flexible = List.sum natural-reserved
            let factor = if flexible>0 && flexible>available then float available/float flexible else 1.0
            List.zip3 order natural (gaps@[0]) |> List.mapFold(fun x (hwnd,wanted,gap) ->
                let w = if editing=Some hwnd then wanted else max (scale GroupEditorMetrics.tabMinWidth) (int(float wanted*factor))
                (hwnd,Rectangle(x,top,w,scale GroupEditorMetrics.tabHeight)),x+w+gap) left |> fst
            |> reserveCloseRoom (left+width)
    /// The cells of a group's picture with the window shown: its split's leaves, or the one cell.
    let cellsOf (g:GroupDraft) (shown:IntPtr) (picture:Rectangle) (cellGap:int) =
        let g = GroupDraft.forWindow shown g
        match g.panes,GroupDraft.pathOf shown g with
        | Some(Branch tree),Some path ->
            SplitGeometry.leafRects cellGap (toRect picture) (Branch tree) [] |> List.map(fun (path,pane,rect) -> path,pane,rect.Rectangle),Some path
        | _ -> [[],Occupied shown,picture],Some []

    /// Where the tab in hand came from, while it stands elsewhere: a faded copy of it keeps that
    /// place, as the row in hand's old place is kept, so the row it left does not close up under
    /// the pointer and where it was stays in view. None while it stands where it came from.
    let ghostPlace() =
        match drag with
        | Some d when d.begun ->
            let same (g:GroupDraft) (h:GroupDraft) =
                if g.group.IsSome then g.group=h.group
                else h.group.IsNone && g.tabs |> List.exists(fun t -> t<>d.hwnd && List.contains t h.tabs)
            match DesktopDraft.find d.hwnd d.origin,DesktopDraft.find d.hwnd current with
            | InGroup at,now ->
                let g = d.origin.groups.[at]
                let slot = g.tabs |> List.findIndex((=) d.hwnd)
                match now,current.groups |> List.tryFindIndex(same g) with
                | InGroup i,Some row when i=row -> None
                | _,Some row -> Some(GhostInRow(row,slot))
                | _,None -> if vacated.IsEmpty then None else Some GhostInVacated
            | Loose,Loose -> None
            | Loose,_ -> Some(GhostInLoose(d.origin.loose |> List.findIndex((=) d.hwnd)))
            | _ -> None
        | _ -> None

    let noteFlags = TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.NoPadding
    let noteWidth() = max 0 (width-2*pad-2*scale GroupEditorMetrics.buttonWidth-scale 8-scale 12)
    let measureNote text = TextRenderer.MeasureText(text,hintFont,Size(noteWidth(),Int32.MaxValue),noteFlags).Height
    let maxNoteHeight = (if hasDesktopBar then 3 else 2)*hintFont.Height
    /// Keep group instructions first, falling back to a combined short hint on narrow pages.
    let overviewHint() =
        let groups = tr Strings.GroupEditor.overviewHint
        if pages.others.IsEmpty then groups else
        let both = groups+"\n"+tr Strings.GroupEditor.desktopHint
        if measureNote both<=maxNoteHeight then both else tr Strings.GroupEditor.compactDesktopHint
    let noteText() =
        match DesktopDraft.emptyCells current with
        | _ when desktopChangeFailed -> tr Strings.GroupEditor.desktopChangeFailed
        | _ when renameFailed -> tr Strings.GroupEditor.renameDesktopFailed
        | _ when switchFailed -> tr Strings.GroupEditor.switchFailed
        | _ when launchesElsewhere() -> tr Strings.GroupEditor.saveOnDesktop
        | 0 when not pages.moves.IsEmpty && (expandedRow()).IsNone ->
            let moves = pages.moves
            let windows = moves |> List.sumBy(fun row -> row.members.Length)
            let label = tr (Strings.GroupEditor.windows windows)
            let target =
                match moves |> List.map(fun row -> row.destination) |> List.distinct with
                | [id] ->
                    let name = desktopBar.Value.Titles |> List.find(fst >> (=) id) |> snd
                    if name.Length<=GroupEditorMetrics.menuNameLength then " → "+name else ""
                | _ -> ""
            label+target+" · "+tr Strings.GroupEditor.desktopPending
        | 0 -> if expandedRow().IsSome then tr Strings.GroupEditor.hint else overviewHint()
        | empty -> tr (Strings.GroupEditor.emptyCellsClose empty)
    let noteHeight text = min maxNoteHeight (measureNote text)
    let drawNote (g:Graphics) top height text =
        let h = min height (noteHeight text)
        TextRenderer.DrawText(g,text,hintFont,Rectangle(pad,top+(height-h)/2,noteWidth(),h),palette.muted,surface,noteFlags)

    let panelBand (row:GroupEditorRowLayout) =
        if previews && row.expanded then Rectangle.Inflate(row.picture,rowPad,rowPad) else Rectangle.Empty

    let rowBounds (row:GroupEditorRowLayout) =
        if previews && row.expanded then Rectangle.Union(row.band,panelBand row) else row.band

    /// Use the same chip height, title widths and thumbnails as ordinary tabs.
    /// Keep a stack together when it fits a line, shortening long titles first.
    let stackTabs (stacks:EditorStacks) inPane (left:int) (top:int) (room:int) =
        let h = scale GroupEditorMetrics.tabHeight
        let height = h+(if previews then scale GroupEditorPreview.height else 0)
        let gap = scale GroupEditorMetrics.tabGap
        let seam = scale 2
        let right = left+room
        let mutable x,y = left,top
        let mutable last = None
        let nextLine() =
            x <- left
            y <- y+height+scale GroupEditorMetrics.wrapGap
        let minimumWidth line = (line |> List.sumBy(fun (_,w,_) -> w))+seam*(List.length line-1)
        let flexibility line = line |> List.sumBy(fun (_,minimum,wanted) -> wanted-minimum)
        let measure (members:IntPtr list) =
            let stack = members.Length>1
            let opened = stack && isOpen members
            let shown = if opened then members else [stacks.representative members]
            let capsuleWidth = if stack then TabMetrics.stackArrowWidth h+TabMetrics.stackCountWidth h (string members.Length).Length else 0
            let widths = shown |> List.mapi(fun i hwnd ->
                let prefix = if i=0 then capsuleWidth else 0
                let limit = if stack then scale 240 else scale GroupEditorMetrics.tabMaxWidth
                let desired = fitEditor hwnd (min limit (naturalWidth hwnd+closeRoom))
                let wanted = if previews then scale GroupEditorPreview.width else desired+prefix
                let minimum = if previews then scale 158 elif editing=Some hwnd then wanted else min wanted (scale 108+prefix)
                hwnd,min room minimum,min room wanted)
            let before =
                match last with
                | Some(_,wasStack) when stack || wasStack -> gap+scale 4
                | Some(prev,_) -> gapBetween inPane prev members.Head
                | None -> 0
            last <- Some(List.last members,stack)
            members,opened,capsuleWidth,before,widths
        // Share a line before stretching the first stack to its preferred title widths.
        let runs = List.map measure stacks.blocks
        let available = room-(runs |> List.sumBy(fun (_,_,_,before,widths) -> before+minimumWidth widths))
        let total = runs |> List.sumBy(fun (_,_,_,_,widths) -> flexibility widths)
        let place (members,opened,capsuleWidth,before,widths) =
            let minimum = minimumWidth widths
            if x>left && x+before+minimum>right then nextLine()
            else x <- x+before
            let lines =
                if minimum<=room then [widths] else
                // Prefer two readable lines of three to five clipped titles and an orphan.
                let rec pack available line rest =
                    match rest with
                    | ((_,w,_) as item)::tail when w<=available ->
                        pack (available-w-seam) (item::line) tail
                    | [] -> [List.rev line]
                    | _ -> List.rev line :: pack room [] rest
                let packed = pack room [] widths
                let even = widths |> List.chunkBySize ((widths.Length+packed.Length-1)/packed.Length)
                if even |> List.forall(fun line -> minimumWidth line<=room) then even else packed
            let placeLine index line =
                if index>0 then nextLine()
                let stretch = flexibility line
                let spare =
                    if available>=0 && total>available then available*stretch/total
                    else min stretch (right-x-minimumWidth line)
                let share n = if stretch=0 then 0 else spare*n/stretch
                let mutable assigned = 0
                line |> List.mapi(fun i (hwnd,minimum,wanted) ->
                    if i>0 then x <- x+seam
                    let extra = assigned+wanted-minimum
                    let w = minimum+share extra-share assigned
                    assigned <- extra
                    let bounds = Rectangle(x,y,w,height)
                    x <- x+w
                    hwnd,bounds)
            let items = lines |> List.mapi placeLine |> List.concat
            let first = snd items.Head
            let capsule = if capsuleWidth>0 then Rectangle(first.X+scale 4,first.Y,capsuleWidth,h) else Rectangle.Empty
            {members=members;items=items;capsule=capsule;opened=opened;dropdown=capsuleWidth>0 && stacks.dropdown members.Head}
        let blocks = runs |> List.map place
        blocks |> List.collect(fun b -> b.items),y+height,blocks

    /// The layout for the width, the expanded row's content as tall as its frame's shape asks
    /// within its bounds, the upper one raised by the room the window leaves under the rows.
    let computeLayout (room:int) : GroupEditorLayout =
        let expandedIndex = expandedRow()
        let mutable y = headerHeight+pad/2
        // The ghost holds the place the tab in hand came from among the tabs there.
        let ghost = ghostPlace()
        let ghostHwnd = drag |> Option.map(fun d -> d.hwnd) |> Option.defaultValue IntPtr.Zero
        let insertAt slot (tabs:IntPtr list) = let n = min slot tabs.Length in (List.take n tabs)@[ghostHwnd]@(List.skip n tabs)
        let inHand = if lifted then drag |> Option.map(fun d -> d.hwnd) else None
        let standing (tabs:IntPtr list) = match inHand with Some hwnd -> tabs |> List.filter((<>) hwnd) | None -> tabs
        let rowTabs index (g:GroupDraft) =
            match batchSlot with
            | Some(row,slot) when row=index ->
                let rest = g.tabs |> List.filter(fun hwnd -> not(List.contains hwnd batch))
                let at = min slot rest.Length
                List.take at rest @ batch @ List.skip at rest
            | _ -> match ghost with Some(GhostInRow(row,slot)) when row=index -> insertAt slot (standing g.tabs) | _ -> standing g.tabs
        let paneOf (g:GroupDraft) a b = (GroupDraft.partingAxis a b g).IsSome
        let looseNow = match ghost with Some(GhostInLoose slot) -> insertAt slot (standing current.loose) | _ -> standing current.loose
        let vacatedRects = ResizeArray<Rectangle>()
        let placeholders index =
            for _,h,_ in vacated |> List.filter(fun (p,_,_) -> p=index) do
                vacatedRects.Add(Rectangle(pad,y,inner,h))
                y <- y+h+scale GroupEditorMetrics.rowGap
        let gap = scale GroupEditorMetrics.rowGap
        let halfWidth = (inner-gap)/2
        let measured =
            groups() |> List.mapi(fun index g ->
                let order = rowTabs index g
                let naturalWidth =
                    order.Length*scale GroupEditorPreview.width+2*rowPad+actionWidth+
                    (order |> List.pairwise |> List.sumBy(fun (a,b) -> gapBetween (paneOf g) a b))
                let stacks = stacksOf g
                let grouped = if stacks.groups.IsEmpty then None else Some stacks
                index,g,grouped,grouped.IsNone && previews && naturalWidth<=halfWidth)
        let mutable halfPending = false
        let mutable lineBottom = y
        let finishLine() =
            if halfPending then
                y <- lineBottom+gap
                halfPending <- false
        let rowLayouts =
            measured |> List.map(fun (index,g,grouped,fitsHalf) ->
                if vacated |> List.exists(fun (p,_,_) -> p=index) then finishLine()
                placeholders index
                let order = rowTabs index g
                let small = fitsHalf
                if not small then finishLine()
                let top = y
                let left = if small && halfPending then pad+halfWidth+gap else pad
                let bandWidth = if small then halfWidth else inner
                let tabRoom = bandWidth-2*rowPad-actionWidth
                let toggle = Rectangle(left+bandWidth-rowPad-actionSize,top+rowPad+(scale GroupEditorMetrics.tabHeight-actionSize)/2,actionSize,actionSize)
                let advance bottom =
                    if small && not halfPending then
                        halfPending <- true
                        lineBottom <- bottom
                    elif small then
                        lineBottom <- max lineBottom bottom
                        finishLine()
                    else y <- bottom+gap
                let info = infoOf index
                let stripTop = top+rowPad
                let tabs,stripBottom,blocks =
                    match grouped with
                    | Some stacks -> stackTabs stacks (paneOf g) (left+rowPad) stripTop tabRoom
                    | None ->
                        let wrap() = wrapTabs (paneOf g) order (left+rowPad) stripTop tabRoom
                        let tabs,bottom =
                            if previews || expandedIndex<>Some index then wrap()
                            else
                                let strip = stripTabs (paneOf g) order (left+rowPad) stripTop tabRoom
                                if strip |> List.exists(fun (_,r) -> r.Right>left+rowPad+tabRoom) then wrap()
                                else strip,stripTop+scale GroupEditorMetrics.stripHeight
                        tabs,bottom,[]
                if expandedIndex=Some index then
                    let contentWidth = (if previews then inner else bandWidth)-2*rowPad
                    let contentHeight =
                        let byFrame = if info.frame.width>0 then int(int64 contentWidth*int64 info.frame.height/int64 info.frame.width) else contentWidth*9/16
                        max (scale GroupEditorMetrics.contentMin) (min (scale GroupEditorMetrics.contentMax+room) byFrame)
                    let contentTop = if previews then stripBottom+2*rowPad+gap elif grouped.IsSome then stripBottom+gap else stripBottom
                    let content = Rectangle((if previews then pad else left)+rowPad,contentTop,contentWidth,contentHeight)
                    let cells,ownCell = cellsOf g selected content (scale GroupEditorMetrics.cellGap)
                    let focused =
                        match cellFocus with
                        | Some path when cells |> List.exists(fun (each,_,_) -> each=path) -> Some path
                        | _ -> ownCell
                    let focusedRect = focused |> Option.bind(fun path -> cells |> List.tryFind(fun (each,_,_) -> each=path)) |> Option.map(fun (_,_,r) -> r)
                    let side = scale GroupEditorMetrics.splitButton
                    let splitButton = focusedRect |> Option.map(fun r -> Rectangle(r.Right-scale 6-side,r.Bottom-scale 6-side,side,side))
                    let shapes =
                        match splitButton with
                        | Some button when flyout ->
                            let w,h,fgap,fpad = scale GroupEditorMetrics.shapeWidth,scale GroupEditorMetrics.shapeHeight,scale GroupEditorMetrics.flyoutGap,scale GroupEditorMetrics.flyoutPadding
                            let count = GroupDraft.shapes.Length
                            let panelWidth = fpad*2+count*w+(count-1)*fgap
                            let left = max pad (min (width-pad-panelWidth) (button.Right-panelWidth))
                            let panelTop = button.Y-scale 8-fpad*2-h
                            GroupDraft.shapes |> List.mapi(fun i shape -> shape,Rectangle(left+fpad+i*(w+fgap),panelTop+fpad,w,h))
                        | _ -> []
                    advance (content.Bottom+rowPad)
                    {index=index; toggle=toggle; band=Rectangle(left,top,bandWidth,(if previews then stripBottom+rowPad else content.Bottom+rowPad)-top); expanded=true; tabs=tabs; blocks=blocks; picture=content; cells=cells
                     focused=focused; splitButton=splitButton; shapes=shapes}
                else
                    // Adjacent small groups share a line without changing their order.
                    let bottom = max stripBottom (top+rowPad+scale GroupEditorMetrics.tabHeight)+rowPad
                    advance bottom
                    {index=index; toggle=toggle; band=Rectangle(left,top,bandWidth,bottom-top); expanded=false; tabs=tabs; blocks=blocks; picture=Rectangle.Empty; cells=[]
                     focused=None; splitButton=None; shapes=[]})
            |> List.sortBy(fun row -> row.index)
        finishLine()
        placeholders (groups()).Length
        let looseTop = y
        let looseTabs,looseBottom = wrapTabs (fun _ _ -> false) looseNow (pad+rowPad) (looseTop+rowPad) (inner-3*rowPad-scale GroupEditorMetrics.labelWidth)
        let looseBottom = max looseBottom (looseTop+rowPad+scale GroupEditorMetrics.tabHeight)+rowPad
        // Keep the return target after the last temporary window joins a group.
        let loose = Rectangle(pad,looseTop,inner,if looseNow.IsEmpty && temporary.IsEmpty then 0 else looseBottom-looseTop)
        // The band for a group of one, always there, as tall as an empty row, so the bands under
        // the rows line up.
        let newGroup = Rectangle(pad,(if loose.Height>0 then loose.Bottom+scale GroupEditorMetrics.rowGap else looseTop),inner,2*rowPad+scale GroupEditorMetrics.tabHeight)
        // The bin last, under everything that keeps a window: a tab reaches it only on purpose.
        let closingTop = newGroup.Bottom+scale GroupEditorMetrics.rowGap
        let closingTabs,closingBottom = wrapTabs (fun _ _ -> false) (standing current.closing) (pad+rowPad) (closingTop+rowPad) (inner-3*rowPad-scale GroupEditorMetrics.labelWidth)
        let closingBottom = max closingBottom (closingTop+rowPad+scale GroupEditorMetrics.tabHeight)+rowPad
        let closing = Rectangle(pad,closingTop,inner,closingBottom-closingTop)
        let buttonSize = Size(scale GroupEditorMetrics.buttonWidth,scale GroupEditorMetrics.buttonHeight)
        let footerTop = closing.Bottom+scale GroupEditorMetrics.rowGap
        // Keep the buttons centred as the note wraps.
        let footerHeight = max (scale GroupEditorMetrics.footerHeight) (noteHeight (noteText())+scale 12)
        let buttonTop = footerTop+(footerHeight-buttonSize.Height)/2
        let save = Rectangle(width-pad-buttonSize.Width,buttonTop,buttonSize.Width,buttonSize.Height)
        let cancel = Rectangle(save.X-scale 8-buttonSize.Width,buttonTop,buttonSize.Width,buttonSize.Height)
        {rows=rowLayouts; loose=loose; looseTabs=looseTabs; newGroup=newGroup; closing=closing; closingTabs=closingTabs; vacated=List.ofSeq vacatedRects; ghost=ghost; save=save; cancel=cancel; body=footerTop; height=footerTop+footerHeight+pad/2}

    /// The layout as last computed for the same state: asked for at every event and paint, it
    /// is measured again only once something it depends on has changed.
    let mutable layoutKey : (DesktopDraft * IntPtr * (IntPtr option * IntPtr) option * PanePath option * bool * (int * int * GroupDraft) list * GhostPlace option * bool * int * int option) option = None
    let mutable layoutCached : GroupEditorLayout option = None
    let layout() =
        match layoutKey,layoutCached with
        | Some(draft,sel,key,focus,fly,gone,ghost,up,w,h),Some cached when obj.ReferenceEquals(draft,current) && sel=selected && key=expandedKey && focus=cellFocus && fly=flyout && gone=vacated && ghost=ghostPlace() && up=lifted && w=width && h=fixedHeight -> cached
        | _ ->
            // A window taller than the rows need gives the room to the expanded row's content.
            let computed =
                let natural = computeLayout 0
                match fixedHeight with
                | Some h when h>natural.height && expandedRow().IsSome -> computeLayout (h-natural.height)
                | _ -> natural
            layoutKey <- Some(current,selected,expandedKey,cellFocus,flyout,vacated,computed.ghost,lifted,width,fixedHeight)
            layoutCached <- Some computed
            computed

    /// How much of the rows is in sight above the footer.
    let viewBody (l:GroupEditorLayout) = viewHeight l-(l.height-l.body)
    let clampScroll (l:GroupEditorLayout) = scroll <- max 0 (min scroll (l.body-viewBody l))

    /// The cross at an empty cell's top right.
    let cellCrossRect (r:Rectangle) =
        let side = scale GroupEditorMetrics.cross
        Rectangle(r.Right-scale 6-side,r.Y+scale 6,side,side)
    /// The rectangle a half of the cell would take, to show where an edge drop goes.
    let half (r:Rectangle) axis side =
        let a,_,b = SplitGeometry.rectangles (scale GroupEditorMetrics.cellGap) (toRect r) {axis=axis;ratio=0.5;first=Leaf Empty;second=Leaf Empty}
        (if side=First then a else b).Rectangle
    /// The slot among wrapped tabs a point is at: after the tabs on the lines above and, on its
    /// line, those whose middle is left of it.
    /// The slot among the tabs the point is at: on the line of tabs it is on, the tabs whose
    /// middle it has passed, and every tab of the lines above. Between two lines, the tab in hand
    /// keeps the line it is on: the gap is no place to aim at, and going by the nearer line there
    /// would flip the tab between two layouts as the lines wrap. Off every line otherwise (the
    /// row's band is taller than its tabs), the nearest line.
    let slotAt (tabs:(IntPtr * Rectangle) list) (pt:Point) (dragged:IntPtr) =
        let others = tabs |> List.filter(fun (hwnd,_) -> hwnd<>dragged)
        if others.IsEmpty then 0
        else
            // The lines are every tab's, the one in hand included: alone on the last line, its
            // open slot is a line of its own, and the pointer on it stays there.
            let lines = tabs |> List.map(fun (_,r) -> r.Y,r.Bottom) |> List.distinct
            let own = tabs |> List.tryFind(fun (hwnd,_) -> hwnd=dragged) |> Option.map(fun (_,r) -> r.Y)
            let lineY =
                match lines |> List.tryFind(fun (y,bottom) -> pt.Y>=y && pt.Y<bottom),own with
                | Some(y,_),_ -> y
                | None,Some y when lines |> List.exists(fun (line,_) -> line=y) -> y
                | None,_ -> lines |> List.minBy(fun (y,bottom) -> if pt.Y<y then y-pt.Y else pt.Y-bottom+1) |> fst
            others |> List.filter(fun (_,r) -> r.Y<lineY || (r.Y=lineY && r.X+r.Width/2<pt.X)) |> List.length

    /// Inside an open run every half-tab is an insertion target. The gaps outside
    /// the underline move a window out of the stack, keeping it in the same row.
    let stackAim (row:GroupEditorRowLayout) (pt:Point) =
        let moving = set batch
        let whole = drag |> Option.exists(fun d -> d.stack.IsSome)
        let carried (b:GroupEditorBlock) = List.forall moving.Contains b.members
        let gap = scale GroupEditorMetrics.wrapGap/2
        let after (own:Rectangle option) (r:Rectangle) =
            let middle = r.Left+r.Width/2
            if pt.Y<r.Top-gap then false
            elif pt.Y>=r.Bottom+gap then true
            elif pt.X=middle then own |> Option.exists(fun a -> a.Top<r.Top || (a.Top=r.Top && a.Left<r.Left))
            else pt.X>middle
        let line slot inset (left:Rectangle option) (right:Rectangle option) =
            let edge =
                match left,right with
                | Some a,Some b when a.Y=b.Y && b.X-a.Right<=2*inset+scale 2 -> Rectangle((a.Right+b.X)/2,a.Y,0,a.Height)
                | Some a,Some b when pt.Y>=b.Top-gap -> Rectangle(b.Left-inset,b.Y,0,b.Height)
                | Some a,_ -> Rectangle(a.Right+inset,a.Y,0,a.Height)
                | _,Some b -> Rectangle(b.Left-inset,b.Y,0,b.Height)
                | _ -> Rectangle.Empty
            if edge.IsEmpty then None else Some(StackSlot(row.index,slot,edge))
        let inside = row.blocks |> List.tryFind(fun b ->
            if whole || not b.isStack || carried b then false
            elif b.opened then
                // The space between two lines of the same run belongs to the nearer
                // line. Only the space between different stacks can detach a member.
                let runs = b.segments
                runs |> List.exists(fun r -> r.Contains pt) ||
                    (runs |> List.pairwise |> List.exists(fun (a,b) ->
                        pt.Y>=a.Bottom && pt.Y<b.Top && pt.X>=a.Left && pt.X<max a.Right b.Right))
            else
                let edge = min (b.bounds.Width/4) (scale 22)
                (Rectangle.Inflate(b.bounds,-edge,0)).Contains pt)
        match inside with
        | Some b when b.opened ->
            let rest,own = b.items |> List.partition(fun (h,_) -> not(moving.Contains h))
            let origin = List.tryHead own |> Option.map snd
            let index = rest |> List.takeWhile(snd >> after origin) |> List.length
            let at i = rest |> List.tryItem i |> Option.map snd
            line (AmongMembers(b.members.Head,index)) (scale 1) (at (index-1)) (at index)
        | Some b ->
            let other = b.members |> List.filter (moving.Contains >> not)
            Some(StackSlot(row.index,AmongMembers(other.Head,other.Length),b.bounds))
        | None ->
            let rest,own = row.blocks |> List.partition (carried >> not)
            let origin = List.tryHead own |> Option.map(fun b -> b.bounds)
            let passed (b:GroupEditorBlock) =
                let middle = b.items.Length/2
                if b.items.Length%2=1 then after origin (snd b.items.[middle])
                else
                    let a,b = snd b.items.[middle-1],snd b.items.[middle]
                    if a.Y=b.Y then after origin (Rectangle.Union(a,b)) else pt.Y>=b.Top-gap
            let index = rest |> List.takeWhile passed |> List.length
            let left = rest |> List.tryItem (index-1) |> Option.map(fun b -> snd (List.last b.items))
            let right = rest |> List.tryItem index |> Option.map(fun b -> b.bounds)
            line (BetweenBlocks index) (scale 5) left right

    /// What a drag is aimed at from the point: a slot among a row's tabs; in an expanded row's
    /// content, a cell's edge, the whole content's edge or a cell's middle; the loose row; the
    /// new group's band.
    let aimAt (l:GroupEditorLayout) (pt:Point) (dragged:IntPtr) =
        let inRow = l.rows |> List.tryFind(fun row -> (row.band.Contains pt || row.picture.Contains pt))
        match inRow with
        | Some row when not row.blocks.IsEmpty && (not row.expanded || pt.Y<row.picture.Y) -> stackAim row pt
        | Some row when row.expanded ->
            if pt.Y<row.picture.Y then Some(StripSlot(row.index,slotAt row.tabs pt dragged))
            elif row.picture.Contains pt then
                // An empty cell is there to be filled: anywhere on it takes the window, and none
                // of its edges splits it further.
                match row.cells |> List.tryFind(fun (_,pane,r) -> pane=Empty && r.Contains pt) with
                | Some(path,_,_) -> Some(CellMiddle(row.index,path))
                | None ->
                    let split = groupAt row.index |> Option.map (GroupDraft.forWindow selected) |> Option.bind(fun g -> match g.panes with Some(Branch tree) -> Some {tree=tree;focused=[]} | _ -> None)
                    match SplitGeometry.dropAt (Pt(pt.X,pt.Y)) (scale SplitMetrics.edgeZone) (scale SplitMetrics.outerZone) (scale GroupEditorMetrics.cellGap) (toRect row.picture) split with
                    | Some((path,axis,side),_) -> Some(CellEdge(row.index,path,axis,side))
                    // The middle of a cell of a split takes the window for that pane; the whole content,
                    // unsplit, takes nothing at its middle: the strip is the way into the group.
                    | None ->
                        match row.cells |> List.tryFind(fun (path,_,r) -> not path.IsEmpty && r.Contains pt) with
                        | Some(path,_,_) -> Some(CellMiddle(row.index,path))
                        | None -> None
            else None
        | Some row -> Some(StripSlot(row.index,slotAt row.tabs pt dragged))
        | None ->
            if l.closing.Contains pt then Some CloseRow
            elif l.loose.Contains pt && temporary.Contains dragged then Some LooseRow
            elif l.newGroup.Contains pt then Some NewGroupRow
            else
                match l.vacated |> List.tryFindIndex(fun r -> r.Contains pt) with
                | Some i -> Some(VacatedRow i)
                | None -> None

    /// The draft after a drop, with the row the window landed in: None where it does nothing.
    let dropped (hwnd:IntPtr) (aim:DragAim) (draft:DesktopDraft) : (DesktopDraft * int option) option =
        let source = DesktopDraft.find hwnd draft
        let alone = match source with InGroup i -> draft.groups.[i].tabs=[hwnd] | _ -> false
        /// The window in the row first, from wherever it was, then the row's own edit.
        let into row (change:IntPtr -> GroupDraft -> GroupDraft) =
            let moved,at =
                match source with
                | InGroup i when i=row -> draft,row
                | _ ->
                    let moved = DesktopDraft.moveToGroup hwnd row None draft
                    moved,(match DesktopDraft.find hwnd moved with InGroup at -> at | _ -> row)
            let g = moved.groups.[at]
            let anchor = if expandedRow()=Some at then selected else (infoOf at).active
            let next = change anchor (GroupDraft.forWindow anchor g)
            if next=g && moved=draft then None else Some(DesktopDraft.edit at (fun _ -> next) moved,Some at)
        match aim with
        | StackSlot(row,position,_) ->
            let next = EditorStackOrder.move stacksOf batch row position draft
            if next=draft then None
            else Some(next,(match DesktopDraft.find hwnd next with InGroup at -> Some at | _ -> None))
        | StripSlot(row,slot) ->
            match source with
            | InGroup i when i=row ->
                let g = draft.groups.[row]
                // The slot counts the other tabs before the point, which is where moveTab puts it.
                let moved = GroupDraft.moveTab hwnd slot g
                if moved=g then None else Some(DesktopDraft.edit row (fun _ -> moved) draft,Some row)
            | _ ->
                if row>=draft.groups.Length then None
                else
                    // The row's index once the window has moved: a row it emptied is gone.
                    let next =
                        match source with
                        | InGroup i when ((stacksOf draft.groups.[i]).group hwnd).IsSome ->
                            EditorStackOrder.move stacksOf [hwnd] row (BetweenBlocks slot) draft
                        | _ -> DesktopDraft.moveToGroup hwnd row (Some slot) draft
                    Some(next,(match DesktopDraft.find hwnd next with InGroup at -> Some at | _ -> None))
        | CellMiddle(row,path) ->
            into row (fun _ g ->
                match g.panes |> Option.bind(SplitTree.node path),GroupDraft.pathOf hwnd g with
                | Some(Leaf(Occupied other)),_ when other=hwnd -> g
                // A window in a pane already takes no second place: the two panes change places.
                | Some(Leaf(Occupied _)),Some own -> GroupDraft.swapPanes own path g
                | Some(Leaf _),_ -> GroupDraft.putInPane hwnd path g
                | _ -> g)
        | CellEdge(row,path,axis,side) ->
            into row (fun anchor g ->
                match g.panes with
                | Some _ -> GroupDraft.splitAt hwnd path axis side g
                | None -> GroupDraft.beside anchor hwnd axis side g)
        | LooseRow -> if source=Loose || source=Nowhere then None else Some(DesktopDraft.moveToLoose hwnd draft,None)
        | CloseRow -> if source=Closing || source=Nowhere then None else Some(DesktopDraft.moveToClosing hwnd draft,None)
        | NewGroupRow | VacatedRow _ ->
            if alone || source=Nowhere then None
            else
                let next = DesktopDraft.newGroup hwnd draft
                Some(next,(match DesktopDraft.find hwnd next with InGroup at -> Some at | _ -> None))

    let drawIconOr glyph color (g:Graphics) (icon:Image option) (bounds:Rectangle) =
        match icon with
        | Some image -> g.DrawImage(image,bounds)
        | None ->
            let inset = min (scale 2) (bounds.Width/8)
            SettingsTreeList.drawGlyph(g,glyph,Rectangle.Inflate(bounds,-inset,-inset),color)
    let drawIconOn g = drawIconOr WindowGlyph palette.muted g
    /// Drawing GDI text directly into a tall GDI+ bitmap copies the backing surface per title.
    /// Keep one opaque title per window and reuse it as tabs slide between rows.
    let titles = Dictionary<IntPtr,Bitmap>()
    let drawTitle (g:Graphics) hwnd (bounds:Rectangle) (fill:Color) =
        let textOn = if temporary.Contains hwnd && not highContrast then palette.muted else textOn
        if bounds.Width>0 && bounds.Height>0 then
            if fill=tabFill then
                let image =
                    match titles.TryGetValue hwnd with
                    | true,image when image.Size=bounds.Size -> image
                    | found,old ->
                        if found then old.Dispose()
                        let image = new Bitmap(bounds.Width,bounds.Height,Imaging.PixelFormat.Format32bppRgb)
                        titles.[hwnd] <- image
                        use ink = Graphics.FromImage(image)
                        ink.Clear(fill)
                        TextRenderer.DrawText(ink,nameOf hwnd,bodyFont,Rectangle(Point.Empty,bounds.Size),textOn,fill,textFlags)
                        image
                g.DrawImageUnscaled(image,bounds.Location)
            else
                TextRenderer.DrawText(g,nameOf hwnd,bodyFont,bounds,textOn,fill,textFlags ||| TextFormatFlags.PreserveGraphicsTranslateTransform ||| TextFormatFlags.PreserveGraphicsClipping)

    let drawCapsule (g:Graphics) (r:Rectangle) (block:GroupEditorBlock) fill hot =
        let x = r.X+scale 4
        let h = scale GroupEditorMetrics.tabHeight
        let label = string block.members.Length
        let badge = Sz(TabMetrics.stackCountWidth h label.Length,scale 16)
        let size = Sz(TabMetrics.stackArrowWidth h+badge.width,h)
        let state = g.Save()
        g.TranslateTransform(float32 x,float32 r.Y)
        StackCapsule.draw g size badge label block.angle block.opened fill hot
        g.Restore state
        x+size.width+scale 3

    let previewBounds (r:Rectangle) =
        let h = scale GroupEditorMetrics.tabHeight
        Rectangle(r.X+scale 2,r.Y+h,r.Width-scale 4,r.Height-h-scale 2)
    let drawCard (g:Graphics) hwnd (r:Rectangle) =
        let titleHeight = if previews then min r.Height (scale GroupEditorMetrics.tabHeight) else r.Height
        if r.Height>titleHeight+scale 2 && r.Width>scale 4 then
            let picture = previewBounds r
            use back = new SolidBrush(contentFill)
            g.FillRectangle(back,picture)
            let side = min (scale 32) (min picture.Width picture.Height)
            if side>=scale 8 then drawIconOn g (iconOf hwnd) (Rectangle(picture.X+(picture.Width-side)/2,picture.Y+(picture.Height-side)/2,side,side))
        titleHeight

    let drawStacks (g:Graphics) (row:GroupEditorRowLayout) =
        for block in row.blocks do
            // The underline follows the last disappearing member during collapse.
            if block.items.Length>1 then
                use line = new SolidBrush(if highContrast then textOn else Theme.stackAccent rowFill)
                for r in block.segments do
                    let inset = scale 3
                    if r.Width>2*inset && r.Height>0 then
                        g.FillRectangle(line,r.Left+inset,r.Bottom-scale 1,r.Width-2*inset,scale 2)

    /// A tab block: the icon and name, the selected one in the content's colour.
    /// While in hand, the tab itself being under the pointer, the place it stands in is an open
    /// slot, a dashed outline in the accent, so where it will land stands out from the tabs
    /// around it; the place it came from keeps a faded copy of it, veiled in its band's colour
    /// as the row in hand leaves one.
    let drawTabOn (g:Graphics) (hwnd:IntPtr) (look:GroupEditorTabLook) =
        let r = look.rect
        // In the expanded row the tabs stand on the content, the selected one joined to it.
        // Lit under the pointer, the selected tab is drawn within its own height, so the join
        // below it keeps the content's colour.
        use shape = if look.onContent then roundedTop (if look.selected && not look.hot then Rectangle(r.X,r.Y,r.Width,r.Height+scale 2) else r) (scale 6) true else rounded r (scale 6)
        // A selected tab under the pointer keeps near the content it is joined to, which keeps
        // its colour below it.
        let fill = if look.selected then (if look.hot then selectedHotFill else contentFill) elif look.hot then hotFill else tabFill
        if look.blank then
            use tintBrush = new SolidBrush(Color.FromArgb(40,accent))
            g.FillPath(tintBrush,shape)
            use pen = new Pen(accent,float32(scale 1),DashStyle=Drawing2D.DashStyle.Dash)
            use inset = if look.onContent then roundedTop (Rectangle.Inflate(r,-scale 1,-scale 1)) (scale 5) true else rounded (Rectangle.Inflate(r,-scale 1,-scale 1)) (scale 5)
            g.DrawPath(pen,inset)
            look.head |> Option.iter(fun b -> drawCapsule g r b look.band false |> ignore)
        else
            use brush = new SolidBrush(fill)
            g.FillPath(brush,shape)
            let titleHeight = drawCard g hwnd r
            // Centre a shrinking member's whole icon while the title slides out of view.
            let iconSize = min (scale GroupEditorMetrics.iconSize) (max 0 (min r.Width titleHeight-scale 6))
            let x =
                match look.head with
                | Some b -> drawCapsule g r b fill look.hot
                | None -> r.X+min (scale 8) ((r.Width-iconSize)/2)
            let iconBounds = Rectangle(x,r.Y+(titleHeight-iconSize)/2,iconSize,iconSize)
            if iconSize>=scale 8 then drawIconOn g (iconOf hwnd) iconBounds
            let trailing = if look.hot && not(List.contains hwnd current.closing) then closeRoom elif look.seamAfter then scale 8 else 0
            // The measured name runs a little past its glyphs, so the room kept after it is less
            // than the room before the icon, and the two look alike.
            let textBounds = Rectangle(iconBounds.Right+scale 6,r.Y,max 0 (r.Right-scale 5-trailing-iconBounds.Right-scale 6),titleHeight)
            if stackMotion.IsNone || (textBounds.Width>=scale 18 && titleHeight>=scale 18) then
                drawTitle g hwnd textBounds fill
            if look.ghost then
                use veil = new SolidBrush(Color.FromArgb(170,look.band))
                g.FillPath(veil,shape)
    /// Every tab of the layout with how it is drawn now.
    let ghostLook (rect:Rectangle) (band:Color) = {rect=rect; selected=false; seamAfter=false; onContent=false; blank=false; ghost=true; band=band; head=None; hot=false}
    let tabLooks (l:GroupEditorLayout) =
        let inHand hwnd = drag |> Option.exists(fun d -> d.begun && (d.hwnd=hwnd || List.contains hwnd batch))
        (l.rows |> List.collect(fun row ->
            let g = (groupAt row.index).Value
            let shown = if row.expanded then selected else (infoOf row.index).active
            let inPane = GroupDraft.paneWindows (GroupDraft.forWindow shown g)
            let ghostHere = match l.ghost with Some(GhostInRow(at,_)) -> at=row.index | _ -> false
            // Only the expanded row has a selected tab: in a folded row the active one means nothing
            // here. With the shown tab in a split, every tab of its panes is selected along with it:
            // the split is one piece, the content being all of theirs.
            let split = List.contains shown inPane
            row.tabs |> List.map(fun (hwnd,r) ->
                let ghost = inHand hwnd && (ghostHere || (batchSlot |> Option.exists(fun (target,_) -> target<>row.index)))
                let selected = row.expanded && (hwnd=shown || (split && List.contains hwnd inPane))
                let head = row.blocks |> List.tryFind(fun b -> b.isStack && fst b.items.Head=hwnd)
                hwnd,{rect=r; head=head; selected=selected; seamAfter=GroupDraft.seamAfter hwnd g; onContent=row.expanded && row.blocks.IsEmpty && not previews; blank=inHand hwnd && not ghost; ghost=ghost; band=rowFill; hot=false})))
        @(l.looseTabs |> List.map(fun (hwnd,r) ->
            let ghost = (match l.ghost with Some(GhostInLoose _) -> true | _ -> false) && inHand hwnd
            hwnd,{rect=r; selected=false; seamAfter=false; onContent=false; blank=inHand hwnd && not ghost; ghost=ghost; band=looseFill; head=None; hot=false}))
        @(l.closingTabs |> List.map(fun (hwnd,r) ->
            hwnd,{rect=r; selected=false; seamAfter=false; onContent=false; blank=inHand hwnd; ghost=false; band=looseFill; head=None; hot=false}))
    /// Ease into the longer trip to the bin so the tab stays easy to follow.
    let slideRect (from:Rectangle) (toward:Rectangle) =
        let t = min 1.0 ((DateTime.UtcNow-slideStart).TotalMilliseconds/slideDuration())
        let eased = if closingSlide then t*t*(3.0-2.0*t) else 1.0-(1.0-t)*(1.0-t)*(1.0-t)
        let along (a:int) (b:int) = a+int(Math.Round(float(b-a)*eased))
        Rectangle(along from.X toward.X,along from.Y toward.Y,along from.Width toward.Width,along from.Height toward.Height)

    /// The split button: a block of its own on the cell, as a tab is on the band, lit a step
    /// while the pointer is on it and in the selected colour while its flyout is up.
    let drawSplitButton (g:Graphics) (r:Rectangle) (hot:bool) =
        use shape = rounded r (scale 5)
        use fill = new SolidBrush(if flyout then selectedFill elif hot then hotFill else tabFill)
        g.FillPath(fill,shape)
        let ink = if flyout then accent elif hot then (if highContrast then SystemColors.HighlightText else textOn) else palette.muted
        use pen = new Pen(ink,float32(scale 1))
        let glyph = Rectangle.Inflate(r,-scale 7,-scale 7)
        g.DrawRectangle(pen,glyph)
        g.DrawLine(pen,glyph.X+glyph.Width/2,glyph.Y,glyph.X+glyph.Width/2,glyph.Bottom)
        g.DrawLine(pen,glyph.X+glyph.Width/2,glyph.Y+glyph.Height/2,glyph.Right,glyph.Y+glyph.Height/2)

    /// What the tabs of a split bear, over them: the strip's own seam button between two tabs of
    /// the panes of one split standing next to each other, over the seam at the tabs' bottom
    /// edge, as the real strip marks the pair, in a folded row as in the expanded one; and, in
    /// the expanded row, the accent along the foot of the active pane's tab, the one the split
    /// button and the keys act on, as its cell is outlined in it. Not on a tab on its way or in
    /// hand, as on the real strip. Always over the tabs: drawn after them, and again over a tab
    /// drawn again on its own, so no tab ever covers them.
    let drawMarksOn (g:Graphics) (looks:(IntPtr * GroupEditorTabLook) list) (row:GroupEditorRowLayout) =
        let still (hwnd,r) = not(sliding.ContainsKey hwnd) && looks |> List.exists(fun (each,look) -> each=hwnd && look.rect=r && not look.blank && not look.ghost)
        if row.cells.Length>1 then
            match row.focused |> Option.bind(fun path -> row.cells |> List.tryFind(fun (each,_,_) -> each=path)) with
            | Some(_,Occupied hwnd,_) ->
                for _,r in row.tabs |> List.filter(fun (each,r) -> each=hwnd && still (each,r)) do
                    // Short and thick, centred: a mark, not an edge, so it reads at a glance.
                    let w = min (max 0 (r.Width-scale 24)) (max (scale 20) (min (scale 44) (r.Width*2/5)))
                    use brush = new SolidBrush(accent)
                    use bar = rounded (Rectangle(r.X+(r.Width-w)/2,r.Bottom-scale 3,w,scale 3)) (scale 2)
                    g.FillPath(brush,bar)
            | _ -> ()
        groupAt row.index |> Option.iter(fun group ->
            for (a,ra),(b,rb) in List.pairwise row.tabs do
                match GroupDraft.partingAxis a b group with
                | Some axis when ra.Y=rb.Y && rb.X>=ra.Right && still (a,ra) && still (b,rb) ->
                    let h = max (scale 11) (min ra.Height (scale GroupEditorMetrics.tabHeight)*38/100)
                    let size = Sz(h*3/2,h)
                    let fill = looks |> List.tryFind(fun (each,look) -> each=a && look.rect=ra) |> Option.map(fun (_,look) -> if look.selected then contentFill else tabFill) |> Option.defaultValue tabFill
                    let sprite = {owner=box b; axis=axis; size=size; fill=fill; ink=textOn; hover=false} : SplitJunctionSprite
                    use bitmap = (sprite :> ISprite).image.bitmap
                    g.DrawImage(bitmap,Rectangle((ra.Right+rb.X)/2-size.width/2,ra.Bottom-h,size.width,h))
                | _ -> ())

    /// Save or Cancel as the settings' buttons draw theirs, the Workspaces page's beside it: their
    /// corners, fill and edge, a shade off under the pointer, and on the accent the colour that
    /// reads on it, where white sat on a light accent.
    let drawActionFace (g:Graphics) (r:Rectangle) primary hot =
        let bounds = RectangleF(float32 r.X,float32 r.Y,float32(r.Width-1),float32(r.Height-1))
        use shape = SettingsShapes.rounded bounds (SettingsShapes.controlRadius())
        let plain,_ = SettingsShapes.neutralColors palette hot false
        // Under the pointer the accent moves a little towards the page, as an accent button's does.
        let toward (a:Color) (b:Color) (t:float32) =
            Color.FromArgb(int(float32 a.R+(float32 b.R-float32 a.R)*t),int(float32 a.G+(float32 b.G-float32 a.G)*t),int(float32 a.B+(float32 b.B-float32 a.B)*t))
        let back =
            if primary then (if hot && not highContrast then toward accent palette.background 0.1f else accent)
            elif highContrast then palette.hover else plain
        use fill = new SolidBrush(back)
        g.FillPath(fill,shape)
        if highContrast then
            use pen = new Pen(if primary then accent else palette.border)
            g.DrawPath(pen,shape)
        else SettingsShapes.drawControlEdge g shape bounds false false (if primary then back else Color.Empty) palette
        back

    let centered = TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
    let drawActionLabel (g:Graphics) (r:Rectangle) primary (back:Color) =
        let text = if primary then tr Strings.GroupEditor.save else tr Strings.Common.cancel
        let color = if primary then palette.onAccent else textOn
        TextRenderer.DrawText(g,text,bodyFont,r,color,back,centered)

    /// The picture, opaque: the window's rounded region trims the corners, and opaque text gets
    /// ClearType as everywhere else.
    let drawPictureOn (g:Graphics) (l:GroupEditorLayout) (changedRows:GroupEditorRowLayout list option) =
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
        if changedRows.IsNone then g.Clear(surface)
        let drawIcon = drawIconOn g
        // Each tab by its place, not its window alone: the tab in hand is in two places, where it
        // stands and, as a ghost, where it came from. A tab on its way is drawn over the picture,
        // where it is at the moment, not in it.
        let looks = tabLooks l
        let drawTab (hwnd:IntPtr,r:Rectangle) =
            if r.Width>1 && r.Height>1 && not(sliding.ContainsKey hwnd) then
                looks |> List.tryFind(fun (each,look) -> each=hwnd && look.rect=r) |> Option.iter(fun (_,look) -> drawTabOn g hwnd look)
        /// The expanded row's cells: each window's picture, or the icon alone where there is no
        /// picture to show, with nothing over it, since the tabs above name the windows; an empty
        /// cell dashed.
        let drawCells (row:GroupEditorRowLayout) =
            for path,pane,r in row.cells do
                use shape = rounded r (scale 4)
                match pane with
                | Occupied hwnd ->
                    // The content is in its colour, which the tabs over it share; the cells of a
                    // split are told apart by a thin line each, and the selected pane's, the one
                    // the split button and the keys act on, is outlined in the accent.
                    let back = contentFill
                    use fill = new SolidBrush(back)
                    g.FillPath(fill,shape)
                    if row.cells.Length>1 then
                        use pen = new Pen((if row.focused=Some path then accent else palette.border),float32(scale 1))
                        g.DrawPath(pen,shape)
                    if not(thumbs.ContainsKey hwnd) then
                        let picture = r
                        let side = min (scale 48) (min picture.Width picture.Height*2/3)
                        if side>0 then drawIcon (iconOf hwnd) (Rectangle(picture.X+(picture.Width-side)/2,picture.Y+(picture.Height-side)/2,side,side))
                | Empty ->
                    use pen = new Pen(palette.muted,float32(scale 1),DashStyle=Drawing2D.DashStyle.Dash)
                    g.DrawPath(pen,shape)
                    TextRenderer.DrawText(g,tr Strings.GroupEditor.dropHere,bodyFont,r,palette.muted,Color.Transparent,
                                          TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis |||
                                          TextFormatFlags.PreserveGraphicsClipping ||| TextFormatFlags.PreserveGraphicsTranslateTransform)
        for row in defaultArg changedRows l.rows do
            if changedRows.IsSome then
                use back = new SolidBrush(surface)
                g.FillRectangle(back,row.band)
                if previews then g.FillRectangle(back,panelBand row)
            let g' = (groupAt row.index).Value
            use band = rounded row.band (scale 8)
            use fill = new SolidBrush(rowFill)
            g.FillPath(fill,band)
            if previews && row.expanded then
                use panel = rounded (panelBand row) (scale 8)
                g.FillPath(fill,panel)
            if row.expanded then
                use shape = rounded row.picture (scale 6)
                use fill = new SolidBrush(if highContrast then SystemColors.Control else palette.background)
                g.FillPath(fill,shape)
            let button = row.toggle
            let x,y = button.X+button.Width/2,button.Y+button.Height/2
            let dy = if row.expanded then -scale 2 else scale 2
            use arrow = new Pen(palette.text,float32(scale 2),LineJoin=Drawing2D.LineJoin.Round)
            g.DrawLines(arrow,[|Point(x-scale 5,y-dy);Point(x,y+dy);Point(x+scale 5,y-dy)|])
            for tab in row.tabs do drawTab tab
            drawStacks g row
            drawMarksOn g looks row
            drawCells row
            // The split button on the focused cell, and its flyout of shapes while open.
            row.splitButton |> Option.iter(fun r -> drawSplitButton g r false)
            if not row.shapes.IsEmpty then
                let fpad = scale GroupEditorMetrics.flyoutPadding
                let first,last = snd row.shapes.Head,snd (List.last row.shapes)
                let panel = Rectangle(first.X-fpad,first.Y-fpad,last.Right-first.X+fpad*2,first.Height+fpad*2)
                use shape = rounded panel (scale 8)
                use fill = new SolidBrush(palette.hover)
                g.FillPath(fill,shape)
                let now = row.focused |> Option.bind(fun path -> GroupDraft.shapeOf path (GroupDraft.forWindow selected g'))
                for shape,r in row.shapes do
                    let pressed = now=Some shape
                    use box = rounded r (scale 4)
                    use fill = new SolidBrush(if pressed then selectedFill else surface)
                    g.FillPath(fill,box)
                    use pen = new Pen((if pressed then accent else palette.muted),float32(scale 1))
                    g.DrawPath(pen,box)
                    use cellBrush = new SolidBrush(if pressed then accent else palette.muted)
                    for _,_,cell in SplitGeometry.leafRects (scale 2) (toRect (Rectangle.Inflate(r,-scale 4,-scale 4))) (GroupDraft.shapeTree Empty shape) [] do
                        g.FillRectangle(cellBrush,cell.Rectangle)
        // The windows in no group, darker, only while there are any: a list to drag from, not a
        // place to drop; then the new group's band, dashed.
        if changedRows.IsNone then
            if l.loose.Height>0 then
                use band = rounded l.loose (scale 8)
                use fill = new SolidBrush(looseFill)
                g.FillPath(fill,band)
                for tab in l.looseTabs do drawTab tab
            // The band for a group of one, dashed and named; the band of a row the drag emptied
            // keeps the row's look with the faded copy of the tab that left it, so the row reads
            // as away rather than gone, or a dashed edge where no tab stands for it.
            do
                use dashed = rounded l.newGroup (scale 8)
                use pen = new Pen(palette.muted,float32(scale 1),DashPattern=[|4.0f;3.0f|])
                g.DrawPath(pen,dashed)
            // The bin, as the loose row is drawn, named at its right end: what is in it closes on Save.
            do
                use band = rounded l.closing (scale 8)
                use fill = new SolidBrush(looseFill)
                g.FillPath(fill,band)
                // Dashed, a place to drop into rather than a row that holds, and light: it says
                // where windows close without shouting it.
                use edge = new Pen(Color.FromArgb(120,warning),float32(scale 1),DashPattern=[|4.0f;3.0f|])
                g.DrawPath(edge,band)
                for tab in l.closingTabs do drawTab tab
            for i,r in List.indexed l.vacated do
                use band = rounded r (scale 8)
                use fill = new SolidBrush(rowFill)
                g.FillPath(fill,band)
                match l.ghost,drag with
                | Some GhostInVacated,Some d when i=0 ->
                    drawTabOn g d.hwnd (ghostLook (Rectangle(r.X+rowPad,r.Y+rowPad,min (inner-2*rowPad) (tabWidth d.hwnd),scale GroupEditorMetrics.tabHeight)) rowFill)
                | _ ->
                    use pen = new Pen(palette.muted,float32(scale 1),DashStyle=Drawing2D.DashStyle.Dash)
                    g.DrawPath(pen,band)
            let cancel = drawActionFace g l.cancel false false
            let save = drawActionFace g l.save true false
            // Each GDI handoff copies the entire page bitmap. Draw all the
            // drop targets and footer labels in one pass, even on tall pages.
            let dc = g.GetHdc()
            try
                use ink = Graphics.FromHdc dc
                let label (r:Rectangle) =
                    let w = scale GroupEditorMetrics.labelWidth
                    Rectangle(r.Right-rowPad-w,r.Y,w,r.Height)
                if l.loose.Height>0 then
                    TextRenderer.DrawText(ink,tr Strings.GroupEditor.notGrouped,hintFont,label l.loose,palette.muted,looseFill,centered)
                TextRenderer.DrawText(ink,"+ "+tr Strings.GroupEditor.newGroup,bodyFont,l.newGroup,palette.muted,Color.Transparent,centered)
                TextRenderer.DrawText(ink,tr Strings.GroupEditor.closeBin,hintFont,label l.closing,palette.muted,looseFill,centered)
                if l.closingTabs.IsEmpty then
                    TextRenderer.DrawText(ink,tr Strings.GroupEditor.closeBinEmpty,bodyFont,l.closing,palette.muted,looseFill,centered ||| TextFormatFlags.EndEllipsis)
                drawNote ink l.body (l.height-pad/2-l.body) (noteText())
                drawActionLabel ink l.cancel false cancel
                drawActionLabel ink l.save true save
            finally g.ReleaseHdc dc

    let drawPicture (image:Bitmap) changedRows =
        use g = Graphics.FromImage(image)
        drawPictureOn g (layout()) changedRows

    let render() =
        let image = new Bitmap(width,max 1 (layout()).height,Imaging.PixelFormat.Format24bppRgb)
        drawPicture image None
        image

    /// Selection changes leave the cached rows and live thumbnails intact.
    let editFill = if highContrast then SystemColors.Window else tint accent surface 0.09
    let editHeader (look:GroupEditorTabLook) =
        let r = look.rect
        let prefix = look.head |> Option.map(fun b -> b.capsule.Width) |> Option.defaultValue 0
        Rectangle(r.X+prefix,r.Y,r.Width-prefix,scale GroupEditorMetrics.tabHeight)
    let editIcon (r:Rectangle) =
        let size = scale GroupEditorMetrics.iconSize
        // Very narrow tabs need the icon's space for the caret and scrolling text.
        if r.Width<size+scale 42 then None
        else Some(Rectangle(r.X+scale 8,r.Y+(r.Height-size)/2,size,size))

    let drawSelection (g:Graphics) (l:GroupEditorLayout) =
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use edge = new Pen(accent,float32(scale 2))
        let outline onContent (hwnd,r) =
            if editing<>Some hwnd && selection.contains hwnd && not(sliding.ContainsKey hwnd) then
                // A tab joined to its content has no bottom edge, even while hovered.
                use shape = if onContent then roundedTop r (scale 6) false else rounded r (scale 6)
                g.DrawPath(edge,shape)
        for row in l.rows do
            let stacked = row.blocks |> List.filter(fun b -> b.isStack)
            if current.groups.[row.index].tabs |> List.exists groupMarks.Contains then
                use band = rounded row.band (scale 8)
                if not highContrast then
                    use area = new Drawing2D.GraphicsPath(Drawing2D.FillMode.Alternate)
                    area.AddPath(band,false)
                    for _,r in row.tabs do
                        use tab = if row.expanded && row.blocks.IsEmpty && not previews then roundedTop r (scale 6) true else rounded r (scale 6)
                        area.AddPath(tab,false)
                    if row.expanded && not previews then
                        use picture = rounded row.picture (scale 6)
                        area.AddPath(picture,false)
                    use fill = new SolidBrush(Color.FromArgb(65,accent))
                    g.FillPath(fill,area)
                g.DrawPath(edge,band)
            else
                for b in stacked do
                    if b.items.Length=1 && List.exists selection.contains b.members && not (List.forall selection.contains b.members) then
                        use dot = new SolidBrush(accent)
                        g.FillEllipse(dot,b.bounds.Right-scale 12,b.bounds.Y+scale 6,scale 6,scale 6)
                    elif stackFocus=Some b.members.Head && b.items.Length=1 then
                        use line = new SolidBrush(accent)
                        g.FillRectangle(line,b.bounds.X+scale 5,b.bounds.Bottom-scale 2,b.bounds.Width-scale 10,scale 2)
                row.tabs |> List.iter (outline (row.expanded && row.blocks.IsEmpty && not previews))
        List.iter (outline false) l.looseTabs
        List.iter (outline false) l.closingTabs
        editing |> Option.iter(fun hwnd ->
            tabLooks l |> List.tryFind(fun (h,_) -> h=hwnd) |> Option.iter(fun (_,look) ->
                let header = editHeader look
                use shape = rounded (Rectangle.Inflate(header,-scale 1,-scale 1)) (scale 5)
                use fill = new SolidBrush(editFill)
                g.FillPath(fill,shape)
                g.DrawPath(edge,shape)
                editIcon header |> Option.iter(drawIconOn g (iconOf hwnd))))

    /// The cross on the empty cell under the pointer, the tab or the split button lit under it,
    /// drawn in place over the picture so that moving across the cells draws nothing else again.
    let hoverOverlay (g:Graphics) (l:GroupEditorLayout) =
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        hoveredStack |> Option.iter(fun h ->
            for row in l.rows do
                match row.blocks |> List.tryFind(fun b -> b.isStack && b.members.Head=h) with
                | Some block when not (sliding.ContainsKey(fst block.items.Head)) ->
                    drawCapsule g block.bounds block tabFill true |> ignore
                | _ -> ())
        hoveredButton |> Option.iter(fun index ->
            l.rows |> List.tryFind(fun row -> row.index=index) |> Option.bind(fun row -> row.splitButton) |> Option.iter(fun r -> drawSplitButton g r true))
        let cross (r:Rectangle) (back:Color) =
            use fill = new SolidBrush(back)
            g.FillRectangle(fill,Rectangle.Inflate(r,scale 2,-scale 1))
            use pen = new Pen(palette.muted,float32(scale 1))
            let inset = Rectangle.Inflate(r,-scale 4,-scale 4)
            g.DrawLine(pen,inset.Left,inset.Top,inset.Right,inset.Bottom)
            g.DrawLine(pen,inset.Left,inset.Bottom,inset.Right,inset.Top)
        let drawClose (r:Rectangle) =
            let side = TabMetrics.iconSide (scale GroupEditorMetrics.tabHeight)
            let ink =
                if not highContrast then palette.text
                elif hovered.IsSome then SystemColors.HighlightText else SystemColors.ControlText
            let close : CloseButtonSprite =
                { size=Sz(side,side); foreColor=ink; rim=None; material=None; hover=hotButtonBounds=Some r
                  captured=pendingButton |> Option.exists(fun (bounds,_) -> bounds=r) }
            use bitmap = (close :> ISprite).image.bitmap
            g.DrawImageUnscaled(bitmap,r.X+(r.Width-side)/2,r.Y+(r.Height-side)/2)
        hoveredRow |> Option.bind(fun i -> List.tryItem i l.rows) |> Option.iter(fun row ->
            drawClose (rowClose row)
            if hotButtonBounds=Some row.toggle then
                let side = TabMetrics.iconSide (scale GroupEditorMetrics.tabHeight)
                let inset = (row.toggle.Width-side)/2
                let bounds = Rectangle(row.toggle.X+inset,row.toggle.Y+inset,side,side)
                use shape = rounded bounds (scale 4)
                if highContrast then
                    use edge = new Pen(SystemColors.ControlText,float32(scale 1))
                    g.DrawPath(edge,shape)
                else
                    let pressed = pendingButton |> Option.exists(fun (r,_) -> r=row.toggle)
                    use fill = new SolidBrush(Color.FromArgb((if pressed then 60 else 34),palette.text))
                    g.FillPath(fill,shape))
        hoveredCell |> Option.iter(fun path ->
            l.rows |> List.filter(fun row -> row.expanded) |> List.collect(fun row -> row.cells)
            |> List.tryFind(fun (each,pane,_) -> each=path && pane=Empty) |> Option.iter(fun (_,_,r) -> cross (cellCrossRect r) (if highContrast then SystemColors.Control else palette.background)))
        hovered |> Option.filter(fun h -> editing<>Some h) |> Option.iter(fun hwnd ->
            let looks = tabLooks l
            looks |> List.tryFind(fun (each,_) -> each=hwnd) |> Option.iter(fun (_,look) ->
                if not(sliding.ContainsKey hwnd) then
                    drawTabOn g hwnd {look with hot=true}
                    if not(List.contains hwnd current.closing) then drawClose (tabClose look.rect)
                    l.rows |> List.filter(fun row -> row.tabs |> List.exists(fun (each,_) -> each=hwnd)) |> List.iter(fun row ->
                        drawStacks g row
                        drawMarksOn g looks row)))

    let highlightDrop (g:Graphics) (bounds:Rectangle) tint =
        use band = rounded bounds (scale 8)
        let color = if highContrast then SystemColors.Highlight else tint
        use fill = new SolidBrush(Color.FromArgb(30,color))
        g.FillPath(fill,band)
        use pen = new Pen(color,float32(scale 2))
        g.DrawPath(pen,band)

    let overlay (g:Graphics) (l:GroupEditorLayout) (d:GroupEditorDrag) =
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        // The drop lands elsewhere than the slot the tab stands in now: the slot is covered in its
        // band's colour, so one place alone says where.
        let coverSlot() =
            tabLooks l |> List.tryFind(fun (hwnd,look) -> hwnd=d.hwnd && look.blank) |> Option.iter(fun (_,look) ->
                use cover = new SolidBrush(look.band)
                g.FillRectangle(cover,Rectangle.Inflate(look.rect,scale 1,scale 1)))
        match d.aim with
        | Some(StackSlot(index,slot,r)) ->
            if r.Width=0 then
                use pen = new Pen(accent,float32(scale 3),StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round)
                g.DrawLine(pen,r.X,r.Y-scale 2,r.X,r.Bottom+scale 2)
                match slot with
                | AmongMembers(anchor,_) ->
                    l.rows.[index].blocks |> List.tryFind(fun b -> b.members.Head=anchor)
                    |> Option.iter(fun b ->
                        for run in b.segments do
                            g.DrawLine(pen,run.Left+scale 2,run.Bottom,run.Right-scale 2,run.Bottom))
                | _ -> ()
            else highlightDrop g r accent
        | Some(StripSlot(index,slot)) ->
            l.rows |> List.tryItem index |> Option.iter(fun row ->
                let others = row.tabs |> List.filter(fun (hwnd,_) -> hwnd<>d.hwnd && not(List.contains hwnd batch))
                let x,y,h =
                    match List.tryItem slot others,List.tryItem (slot-1) others with
                    | Some(_,r),_ -> r.X-scale GroupEditorMetrics.tabGap/2,r.Y,r.Height
                    | None,Some(_,r) -> r.Right+scale GroupEditorMetrics.tabGap/2,r.Y,r.Height
                    | None,None -> row.band.X+rowPad,row.band.Y+rowPad,scale GroupEditorMetrics.tabHeight
                use pen = new Pen(accent,float32(scale 3))
                g.DrawLine(pen,x,y,x,y+h))
        | Some(CellMiddle _ | CellEdge _ as aim) ->
            coverSlot()
            let zone =
                match aim with
                | CellMiddle(index,path) -> l.rows |> List.tryItem index |> Option.bind(fun row -> row.cells |> List.tryFind(fun (each,_,_) -> each=path)) |> Option.map(fun (_,_,r) -> r)
                | CellEdge(index,[],axis,side) -> l.rows |> List.tryItem index |> Option.map(fun row -> half row.picture axis side)
                | CellEdge(index,path,axis,side) -> l.rows |> List.tryItem index |> Option.bind(fun row -> row.cells |> List.tryFind(fun (each,_,_) -> each=path)) |> Option.map(fun (_,_,r) -> half r axis side)
                | _ -> None
            zone |> Option.iter(fun r ->
                use shape = rounded r (scale 4)
                use fill = new SolidBrush(Color.FromArgb(70,(if d.fits then accent else palette.muted)))
                g.FillPath(fill,shape)
                use pen = new Pen((if d.fits then accent else palette.muted),float32(scale 2))
                g.DrawPath(pen,shape))
        | Some CloseRow -> highlightDrop g l.closing warning
        | Some LooseRow -> highlightDrop g l.loose accent
        // The band for a group of one, lit and named; the band of the row the tab left, lit as
        // the group it puts back.
        | Some(NewGroupRow | VacatedRow _ as aim) ->
            coverSlot()
            let r = match aim with VacatedRow i -> l.vacated.[i] | _ -> l.newGroup
            use band = rounded r (scale 8)
            use fill = new SolidBrush(selectedFill)
            g.FillPath(fill,band)
            use pen = new Pen(accent,float32(scale 1))
            g.DrawPath(pen,band)
            if aim=NewGroupRow then
                TextRenderer.DrawText(g,"+ "+tr Strings.GroupEditor.newGroup,bodyFont,r,textOn,selectedFill,
                                      TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.PreserveGraphicsTranslateTransform ||| TextFormatFlags.PreserveGraphicsClipping)
        | None -> ()
        // The tab itself, under the pointer, is a window of its own (the drag image), not drawn here.

    /// Keep the image small enough to see the destination even for a full row.
    let dragBitmap w draw =
        let h = scale GroupEditorMetrics.tabHeight
        let image = new Bitmap(w,h,Imaging.PixelFormat.Format32bppArgb)
        use g = Graphics.FromImage(image)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.Clear(Color.Transparent)
        use shape = rounded (Rectangle(0,0,w-1,h-1)) (scale 6)
        draw g shape h
        // GDI text leaves no alpha behind it: every pixel of the block it blanked is made opaque again.
        use region = new Region(shape)
        let data = image.LockBits(Rectangle(0,0,w,h),Imaging.ImageLockMode.ReadWrite,Imaging.PixelFormat.Format32bppArgb)
        try
            for y in 0..h-1 do
                for x in 0..w-1 do
                    let alpha = IntPtr.Add(data.Scan0,y*data.Stride+x*4+3)
                    if Marshal.ReadByte(alpha)=0uy && region.IsVisible(Point(x,y)) then Marshal.WriteByte(alpha,255uy)
        finally image.UnlockBits(data)
        image

    let dragLabel glyph width icons title =
        dragBitmap width (fun g shape h ->
            use fill = new SolidBrush(selectedFill)
            g.FillPath(fill,shape)
            use pen = new Pen(accent,float32(scale 1))
            g.DrawPath(pen,shape)
            let side = scale GroupEditorMetrics.iconSize
            let ink = if highContrast then palette.onAccent else textOn
            let mutable left = scale 8
            for icon in icons do
                drawIconOr glyph ink g icon (Rectangle(left,(h-side)/2,side,side))
                left <- left+side+scale 4
            if left>scale 8 then left <- left+scale 2
            let bounds = Rectangle(left,0,max 0 (width-left-scale 5),h)
            TextRenderer.DrawText(g,title,bodyFont,bounds,ink,selectedFill,textFlags))

    let dragTab hwnd = dragLabel WindowGlyph (tabWidth hwnd) [iconOf hwnd] (nameOf hwnd)

    let dragGroup (tabs:IntPtr list) =
        let icons = EditorDesktopIcons.forDrag appOf iconOf tabs
        let title = tr (Strings.GroupEditor.windows tabs.Length)
        let w = scale 20 + icons.Length*(scale GroupEditorMetrics.iconSize+scale 4) + measure bodyFont title
        dragLabel GroupGlyph w icons title

    /// The thumb at the right edge, over the margin, where the rows scroll: how far down they
    /// are. It takes no room from the rows, so nothing moves when they come to need scrolling.
    let scrollThumb (l:GroupEditorLayout) (track:int) =
        if l.body<=track || track<=0 then None
        else
            let bar = scale GroupEditorMetrics.scrollbar
            let available = max 1 (track-headerHeight)
            let h = min available (max (scale 24) (int(int64 available*int64 available/int64 (max 1 (l.body-headerHeight)))))
            let y = headerHeight+int(int64 (available-h)*int64 scroll/int64 (l.body-track))
            Some(Rectangle(width-bar-scale 2,y,bar,h))
    /// Where the rows scroll: a row cut at the top or the bottom fades into the surface rather
    /// than ending at a hard edge, and the thumb shows how far down the rows are.
    let scrollDecor (g:Graphics) (l:GroupEditorLayout) (track:int) =
        scrollThumb l track |> Option.iter(fun thumb ->
            let fade = scale GroupEditorMetrics.fade
            let clear = Color.FromArgb(0,surface)
            if scroll>0 then
                let r = Rectangle(0,headerHeight,width,fade)
                use brush = new Drawing2D.LinearGradientBrush(r,surface,clear,Drawing2D.LinearGradientMode.Vertical)
                g.FillRectangle(brush,r)
            if scroll<l.body-track then
                let r = Rectangle(0,track-fade,width,fade)
                use brush = new Drawing2D.LinearGradientBrush(r,clear,surface,Drawing2D.LinearGradientMode.Vertical)
                g.FillRectangle(brush,r)
            ignore thumb)

    /// Carry the full band until the pointer approaches the desktop bar.
    /// Paint the destination last so its border stays visible beneath the pointer.
    let rowOverlay (g:Graphics) (l:GroupEditorLayout) (d:GroupEditorRowDrag) =
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        l.rows |> List.tryItem d.index |> Option.iter(fun row ->
            let r = row.band
            use veil = new SolidBrush(Color.FromArgb(170,surface))
            g.FillRectangle(veil,r)
            if not compactDrag && not (isNull bitmap) then
                let bounds = Rectangle(d.at.X-d.offset.X,d.at.Y-d.offset.Y,r.Width,r.Height)
                g.DrawImage(bitmap,bounds,r,GraphicsUnit.Pixel))
        match d.aim with
        | Some(IntoDesktop _) -> ()
        | Some CloseAll -> highlightDrop g l.closing warning
        | Some UngroupAll -> highlightDrop g l.loose accent
        | Some(IntoRow i) ->
            l.rows |> List.tryItem i |> Option.iter(fun row ->
                use band = rounded row.band (scale 8)
                use fill = new SolidBrush(Color.FromArgb(50,accent))
                g.FillPath(fill,band)
                use pen = new Pen(accent,float32(scale 2))
                g.DrawPath(pen,band))
        | None -> ()

    /// The rows scrolled, the footer in place under them at the window's foot, and the drag over
    /// it all.
    let paint (g:Graphics) (clientHeight:int) =
        if not (isNull bitmap) then
            let l = layout()
            match morph with
            | _ when stackMotion.IsSome ->
                let motion = stackMotion.Value
                let frame = motion.Frame
                let body = clientHeight-(l.height-l.body)
                let state = g.Save()
                use back = new SolidBrush(surface)
                g.FillRectangle(back,Rectangle(0,0,width,body))
                g.SetClip(Rectangle(0,headerHeight,width,max 0 (body-headerHeight)))
                g.TranslateTransform(0.f,float32 -motion.Scroll)
                let rows = frame.rows |> List.filter(fun row ->
                    let r = rowBounds row
                    r.Bottom>headerHeight+motion.Scroll && r.Top<body+motion.Scroll)
                drawPictureOn g {frame with rows=rows} (Some rows)
                // The loose windows, drop targets and footer keep their cached pixels.
                g.DrawImage(bitmap,Rectangle(0,frame.loose.Y,width,l.body-l.loose.Y),Rectangle(0,l.loose.Y,width,l.body-l.loose.Y),GraphicsUnit.Pixel)
                drawSelection g frame
                g.Restore(state)
                g.DrawImage(bitmap,Rectangle(0,body,width,l.height-l.body),Rectangle(0,l.body,width,l.height-l.body),GraphicsUnit.Pixel)
                scrollDecor g frame body
            | Some m when previews && m.fromRows.Length=l.rows.Length ->
                let t = morphT()
                let body = clientHeight-(l.height-l.body)
                use back = new SolidBrush(surface)
                g.FillRectangle(back,Rectangle(0,0,width,body))
                g.SetClip(Rectangle(0,headerHeight,width,max 0 (body-headerHeight)))
                g.TranslateTransform(0.0f,float32 -scroll)
                List.iter2 (fun before (row:GroupEditorRowLayout) ->
                    use shape = rounded (morphRect t before row.band) (scale 8)
                    use fill = new SolidBrush(rowFill)
                    g.FillPath(fill,shape)) m.fromRows l.rows
                List.iter2 (fun (before:Rectangle) row ->
                    let after = panelBand row
                    if not before.IsEmpty || not after.IsEmpty then
                        let source,rect = if after.IsEmpty then m.from,before else bitmap,after
                        let h = morphLerp t before.Height after.Height
                        if h>0 then
                            let area = Rectangle(rect.X,rect.Y,rect.Width,min h rect.Height)
                            g.DrawImage(source,area,area,GraphicsUnit.Pixel)) m.fromPanels l.rows
                List.iter2 (fun (before:Rectangle) row ->
                    if not row.blocks.IsEmpty then
                        let state = g.Save()
                        g.TranslateTransform(0.f,float32 (morphLerp t before.Y row.band.Y-row.band.Y))
                        drawStacks g row
                        g.Restore(state)) m.fromRows l.rows
                for hwnd,look in tabLooks l |> List.filter(fun (_,look) -> look.rect.Y<l.loose.Y) do
                    drawTabOn g hwnd {look with rect=animatedTab hwnd look.rect}
                let bottomY = morphLerp t m.fromLoose l.loose.Y
                g.DrawImage(bitmap,Rectangle(0,bottomY,width,l.body-l.loose.Y),Rectangle(0,l.loose.Y,width,l.body-l.loose.Y),GraphicsUnit.Pixel)
                g.ResetTransform()
                g.ResetClip()
                g.DrawImage(bitmap,Rectangle(0,body,width,bitmap.Height-l.body),Rectangle(0,l.body,width,bitmap.Height-l.body),GraphicsUnit.Pixel)
            | Some m when m.fromRows.Length=l.rows.Length ->
                // Each row at its height on the way, cut from whichever picture has
                // it at the larger, the loose row and the bottom along with them.
                let t = morphT()
                let lerp = morphLerp t
                let body = clientHeight-(l.height-l.body)
                use back = new SolidBrush(surface)
                g.FillRectangle(back,Rectangle(0,0,width,body))
                g.SetClip(Rectangle(0,0,width,body))
                let blit (src:Bitmap) (srcY:int) (h:int) (y:int) =
                    if h>0 then g.DrawImage(src,Rectangle(0,y-scroll,width,h),Rectangle(0,srcY,width,h),GraphicsUnit.Pixel)
                blit bitmap 0 pad 0
                List.iter2 (fun (a:Rectangle) (row:GroupEditorRowLayout) ->
                    let b = row.band
                    let y,h = lerp a.Y b.Y,lerp a.Height b.Height
                    if b.Height>=a.Height then blit bitmap b.Y h y else blit m.from a.Y h y) m.fromRows l.rows
                blit bitmap l.loose.Y (l.body-l.loose.Y) (lerp m.fromLoose l.loose.Y)
                g.ResetClip()
                g.DrawImage(bitmap,Rectangle(0,body,width,bitmap.Height-l.body),Rectangle(0,l.body,width,bitmap.Height-l.body),GraphicsUnit.Pixel)
            | _ ->
                let footer = l.height-l.body
                let body = clientHeight-footer
                // Rows shorter than the popup, whose height holds, leave the surface under them.
                let shown = max 0 (min body (l.body-scroll))
                if shown<body then
                    use back = new SolidBrush(surface)
                    g.FillRectangle(back,Rectangle(0,shown,width,body-shown))
                if shown>0 then g.DrawImage(bitmap,Rectangle(0,0,width,shown),Rectangle(0,scroll,width,shown),GraphicsUnit.Pixel)
                g.DrawImage(bitmap,Rectangle(0,body,width,footer),Rectangle(0,bitmap.Height-footer,width,footer),GraphicsUnit.Pixel)
                scrollDecor g l body
                // What moves over the rows stays within them: a tab sliding or in hand
                // past the bottom would otherwise show over the footer.
                g.SetClip(Rectangle(0,0,width,body))
                g.TranslateTransform(0.0f,float32 -scroll)
                if not sliding.IsEmpty then
                    g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    let now = tabLooks l |> Map.ofList
                    for KeyValue(hwnd,from) in sliding do
                        now.TryFind hwnd |> Option.iter(fun look -> drawTabOn g hwnd {look with rect=slideRect from look.rect})
                (match drag,rowDrag with
                 | Some d,_ when d.begun -> overlay g l d
                 | _,Some d when d.begun -> rowOverlay g l d
                 | _ -> hoverOverlay g l; drawSelection g l)
                g.ResetTransform()
                g.ResetClip()
                // The footer stays at the foot of the view: the button under the pointer is drawn
                // lit there, where the picture's footer was copied.
                hoveredAction |> Option.iter(fun primary ->
                    let r = if primary then l.save else l.cancel
                    g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    let at = Rectangle(r.X,r.Y-l.body+body,r.Width,r.Height)
                    drawActionFace g at primary true |> drawActionLabel g at primary)
            // Reuse the footer without moving the rows or resizing the window.
            let hint =
                if editingDesktop() then Some(tr Strings.GroupEditor.renameDesktopHint)
                else desktopBar |> Option.bind(fun bar -> bar.Target) |> Option.bind(fun t -> t.refusal)
            hint |> Option.iter(fun message ->
                let top = clientHeight-(l.height-l.body)
                let height = clientHeight-pad/2-top
                use back = new SolidBrush(surface)
                g.FillRectangle(back,Rectangle(pad,top,noteWidth(),height))
                drawNote g top height message)

    /// Whether the popup has been placed on its screen; whether its window is being sized here
    /// rather than by the user; and whether the user has sized it, after which it keeps the size
    /// they gave it.
    let mutable placed = false
    let mutable sizing = false
    let mutable userSized = false
    let mutable onResized : Size -> unit = ignore
    let mutable onKey : Keys -> unit = ignore
    let undoKey = Keys.Control ||| Keys.Z
    let saveKey = Keys.Control ||| Keys.S
    let redoKey = Keys.Control ||| Keys.Y
    let isRedo keys = keys=redoKey || keys=(Keys.Control ||| Keys.Shift ||| Keys.Z)
    let desktopKey keys =
        if pages.others.IsEmpty then None
        elif keys=(Keys.Control ||| Keys.PageUp) || keys=(Keys.Control ||| Keys.Shift ||| Keys.Tab) then Some -1
        elif keys=(Keys.Control ||| Keys.PageDown) || keys=(Keys.Control ||| Keys.Tab) then Some 1
        elif desktopBar.Value.ContainsFocus && keys=Keys.Left then Some -1
        elif desktopBar.Value.ContainsFocus && keys=Keys.Right then Some 1
        else None
    let mutable finishName : bool -> unit = ignore
    let form =
        let f =
            // An ordinary window with the system's title bar, not on top of everything: a tool to
            // come back to, in the taskbar and Alt+Tab, that other windows may cover; sized by
            // dragging its edges or maximizing it, the rows taking the width and the expanded row's
            // content the height.
            { new Form() with
                override this.ProcessCmdKey(msg,keys) =
                    if editingDesktop() then
                        if desktopBar.Value.EditKey keys then true else base.ProcessCmdKey(&msg,keys)
                    elif keys=saveKey then
                        onKey keys
                        true
                    elif this.ActiveControl :? TextBox && this.ActiveControl.Visible then
                        if keys=Keys.Escape || keys=Keys.Enter then
                            finishName (keys=Keys.Enter)
                            true
                        else base.ProcessCmdKey(&msg,keys)
                    elif (desktopKey keys).IsSome || keys=Keys.F2 || (keys &&& Keys.KeyCode)=Keys.Escape || keys=undoKey || isRedo keys ||
                         keys=(Keys.Alt ||| Keys.Left) || keys=(Keys.Alt ||| Keys.Right) then
                        onKey keys
                        true
                    else base.ProcessCmdKey(&msg,keys)
                override this.OnResize(e) =
                    base.OnResize(e)
                    if placed && not sizing && this.WindowState<>FormWindowState.Minimized then onResized this.ClientSize
                override this.OnHandleCreated(e) =
                    base.OnHandleCreated(e)
                    this.SetStyle(ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.UserPaint,true)
                    frameHeight <- this.Height-this.ClientSize.Height
                    // The title bar in the settings palette's colours, as the Settings window has it.
                    SettingsUi.apply this
                    this.BackColor <- surface
                override this.OnPaintBackground(e) = ()
                override this.OnPaint(e) = paint e.Graphics this.ClientSize.Height }
        f.FormBorderStyle <- FormBorderStyle.Sizable
        f.MaximizeBox <- true
        let minimumHeight = if hasDesktopBar then min maxHeight (scale 480) else scale 320
        f.MinimumSize <- Size(scale 480,minimumHeight)
        f.ShowInTaskbar <- true
        f.StartPosition <- FormStartPosition.Manual
        f.KeyPreview <- true
        f.Text <- tr Strings.GroupEditor.title
        (try f.Icon <- Icon.ExtractAssociatedIcon(Application.ExecutablePath) with _ -> ())
        f.AccessibleName <- tr Strings.GroupEditor.title
        f.BackColor <- surface
        f

    let mutable pinnedEditor = false
    let slideRefreshRequested = Event<unit>()
    // A single desktop has no slide destination. Adding a second one need
    // not change the current desktop, so the pin may send no notification.
    let refreshBackground() =
        if pinnedEditor && createDesktopSlide.IsSome && not pages.others.IsEmpty && EditorDesktopMotion.enabled() then
            slideRefreshRequested.Trigger()
    let mutable backgroundSlide : EditorSlideRequest option = None
    let mutable preparedDesktop = None
    let stopBackground() =
        let previous = backgroundSlide
        backgroundSlide <- None
        preparedDesktop <- None
        previous |> Option.iter(fun slide -> slide.Stop())
    do
        form.LocationChanged.Add(fun _ -> stopBackground())
        form.SizeChanged.Add(fun _ -> stopBackground())
        form.Deactivate.Add(fun _ -> stopBackground())

    let previewSwitch = new SettingsToggle(Checked=previews,
                                     BackColor=surface,ForeColor=textOn,Font=bodyFont,
                                     AccessibleName=tr Strings.GroupEditor.previews,
                                     AccessibleDescription=tr Strings.GroupEditor.previewSetting.description)
    let undoButton = new SettingsIconButton(UndoIcon,tr Strings.GroupEditor.undo,Enabled=false)
    let redoButton = new SettingsIconButton(RedoIcon,tr Strings.GroupEditor.redo,Enabled=false)
    let toolTargets() =
        let selected = selection.items (ordered())
        let targets =
            match selected,stackFocus with
            | [],Some h -> stackOf h |> Option.defaultValue []
            | _ -> selected
        match targets with
        | [] -> None
        | h::_ ->
            match DesktopDraft.find h current with
            | InGroup i when targets |> List.forall(fun each -> List.contains each current.groups.[i].tabs) ->
                Some(i,targets)
            | _ -> None
    let moveTarget direction =
        toolTargets() |> Option.bind(fun (i,targets) ->
            let row = current.groups.[i]
            let blocks = (stacksOf row).blocks
            EditorStackOrder.step row blocks targets direction |> Option.bind(fun slot ->
                let next = EditorStackOrder.move stacksOf targets i slot current
                if next=current then None else Some next))
    let groupByAppButton = SettingsUi.button (tr Strings.GroupEditor.groupByApp)
    let previewHeader = new Panel(Dock=DockStyle.Top,Height=headerHeight,BackColor=surface)
    let previewLabel = new Label(Text=tr Strings.GroupEditor.previews,AutoSize=true,Font=bodyFont,ForeColor=textOn,BackColor=surface)
    // Share the settings scrollbar's hover animation, hit area and keyboard navigation.
    let scrollBar = new SettingsScrollBar(BackColor=surface,Visible=false)
    let positionPreviewSwitch() =
        previewSwitch.Location <- Point(width-pad-previewSwitch.Width,(toolbarHeight-previewSwitch.Height)/2)
        previewLabel.Location <- Point(previewSwitch.Left-scale 10-previewLabel.PreferredWidth,(toolbarHeight-previewLabel.PreferredHeight)/2)
        groupByAppButton.Location <- Point(max pad (previewLabel.Left-scale 18-groupByAppButton.Width),(toolbarHeight-groupByAppButton.Height)/2)
        desktopBar |> Option.iter(fun bar ->
            let drafts = pages.others.Add(pages.active,current)
            bar.Display(Rectangle(pad,toolbarHeight,inner,bar.Height),pages.active,systemDesktop,drafts,EditorDesktopIcons.collect appOf iconOf))
    do
        undoButton.Location <- Point(pad,(toolbarHeight-undoButton.Height)/2)
        redoButton.Location <- Point(undoButton.Right+scale 4,undoButton.Top)
        previewHeader.Controls.Add undoButton
        previewHeader.Controls.Add redoButton
        groupByAppButton.AccessibleName <- tr Strings.GroupEditor.groupByApp
        previewHeader.Controls.Add groupByAppButton
        previewHeader.Controls.Add previewLabel
        previewHeader.Controls.Add previewSwitch
        desktopBar |> Option.iter(fun bar ->
            bar.EditVisibilityChanged.Add(fun _ -> if not closed then form.Invalidate())
            previewHeader.Controls.Add bar)
        form.Controls.Add previewHeader
        form.Controls.Add scrollBar
        previewLabel.Click.Add(fun _ -> previewSwitch.Checked <- not previewSwitch.Checked)
        positionPreviewSwitch()
        let minWidth = redoButton.Right+scale 12+width-groupByAppButton.Left+SystemInformation.FrameBorderSize.Width*2
        form.MinimumSize <- Size(max minWidth form.MinimumSize.Width,form.MinimumSize.Height)

    /// The opening desktop can be empty. Give every page the same 4:3 viewport
    /// within the work area, then respect any manual resize.
    let place (l:GroupEditorLayout) =
      if not userSized then
        // Placed, the popup grows downward only, as far as its screen allows, and never moves up.
        let area = if placed && form.IsHandleCreated then Screen.FromControl(form).WorkingArea else area
        heightLimit <- maxHeight-(if form.IsHandleCreated then frameHeight else form.Height-form.ClientSize.Height)
        if placed && not hasDesktopBar then heightLimit <- max (scale 240) (min heightLimit (area.Bottom-form.Top-frameHeight))
        if hasDesktopBar then fixedHeight <- Some(width*3/4)
        elif not placed then
            // The height holds while the popup is up, so a row expanding or folding resizes
            // nothing: what the overview needs and, where that keeps the popup within half the
            // work area, what the tallest row expanded needs, so on a desktop of a few groups a
            // row opens without scrolling; with many, the rows take the room and the expanded
            // row scrolls into view rather than the popup covering the screen for it.
            let withKey key =
                let was = expandedKey
                expandedKey <- key
                let laid = layout()
                expandedKey <- was
                laid.height
            let wanted = max l.height (withKey None)
            let tallest = groups() |> List.map(fun g -> withKey (Some(g.group,List.head g.tabs))) |> List.fold max 0
            fixedHeight <- Some(if tallest<=area.Height/2 then max wanted tallest else wanted)
        fixedHeight <- fixedHeight |> Option.map(fun h -> min h heightLimit)
        let height = viewHeight l
        if form.ClientSize<>Size(width,height) then
            sizing <- true
            form.ClientSize <- Size(width,height)
            sizing <- false
        let size = form.Size
        if not placed then
            placed <- true
            form.Location <- Point(area.Left+max 0 ((area.Width-size.Width)/2),area.Top+max 0 ((area.Height-size.Height)/2))

    /// One click-through window for the popup's life, one picture per drag.
    let mutable dragImage : GroupEditorDragImage option = None
    let mutable dragPicture : (Bitmap * Pt) option = None
    let hideDragImage() =
        compactDrag <- false
        dragImage |> Option.iter(fun window -> window.Hide())
        dragPicture |> Option.iter(fun (image,_) -> image.Dispose())
        dragPicture <- None
    let closeDragImage() =
        hideDragImage()
        dragImage |> Option.iter(fun window -> (window :> IDisposable).Dispose())
        dragImage <- None
    /// Two thresholds prevent a shaky hand at the edge from toggling the preview.
    let nearDesktopBar (view:Point) =
        let near = not pages.others.IsEmpty && view.Y<headerHeight+scale (if compactDrag then 36 else 18)
        if near<>compactDrag then
            hideDragImage()
            compactDrag <- near
        near
    let showPicture make position =
        if form.IsHandleCreated && form.Visible then
            let window =
                match dragImage with
                | Some window -> window
                | None ->
                    let window = new GroupEditorDragImage(form)
                    dragImage <- Some window
                    window
            let image,offset =
                match dragPicture with
                | Some picture -> picture
                | None ->
                    let picture = make()
                    dragPicture <- Some picture
                    picture
            let x,y = position image.Size offset
            window.Show(image,form.PointToScreen(Point(x,dragTop y)))

    let showGroupImage (view:Point) tabs =
        showPicture (fun () -> dragGroup tabs,Pt.empty) (fun size _ ->
            let x = min (width-size.Width-scale 4) (view.X+scale 10)
            let y = view.Y+scale 16
            let bottom = viewBody (layout())
            max (scale 4) x,if y+size.Height<=bottom then y else view.Y-size.Height-scale 8)

    let showDragImage (view:Point) (d:GroupEditorDrag) =
        if batch.Length>1 && d.stack.IsNone && nearDesktopBar view && (wholeRow d.origin batch).IsSome then
            showGroupImage view batch
        else
            let make() =
                match d.stack with
                | Some b ->
                    let w = min (scale 240) b.bounds.Width
                    let image = dragBitmap w (fun g _ h ->
                        let look = ghostLook (Rectangle(0,0,w-1,h-1)) rowFill
                        drawTabOn g (fst b.items.Head) {look with head=Some b;ghost=false;hot=true})
                    image,Pt.empty
                | None when batch.Length<2 -> dragTab d.hwnd,Pt.empty
                | None ->
                    let layout = batch |> List.map(fun h -> h,Sz(tabWidth h,scale GroupEditorMetrics.tabHeight))
                                       |> DragTabs.layout false (Screen.FromControl(form).WorkingArea.Width)
                    let offset = fst layout |> List.find(fun (h,_) -> h=d.hwnd) |> snd
                    (DragTabs.render dragTab layout).bitmap,offset.location
            showPicture make (fun _ offset ->
                let y =
                    match d.aim with
                    | Some(StackSlot _) -> view.Y+scale 18
                    | _ -> view.Y-d.offset.Y-offset.y
                view.X-d.offset.X-offset.x,y)

    let releaseThumbnails() =
        previewThumbs.Clear()
        for KeyValue(_,thumb) in thumbs do DwmApi.DwmUnregisterThumbnail(thumb) |> ignore
        for KeyValue(_,thumb) in corners do DwmApi.DwmUnregisterThumbnail(thumb) |> ignore
        thumbs.Clear()
        corners.Clear()

    /// Each cell's window drawn live by DWM under the cell's band in the expanded row, at its
    /// own proportions; a window with no picture keeps its icon. While a drop is aimed at the
    /// cell's edge, the picture keeps to the half the cell would keep, so the zone shows beside
    /// it; aimed at its middle, which takes the pane, it is hidden, as it is while the flyout is up.
    let updateThumbnails (l:GroupEditorLayout) =
        // Live cards and the tabs painted behind them share one frame and scroll offset.
        let l,scroll = match stackMotion with Some motion -> motion.Frame,motion.Scroll | None -> l,scroll
        let viewport = max 1 (viewBody l-headerHeight)
        scrollBar.Bounds <- Rectangle(width-scale 14,headerHeight,scale 14,viewport)
        scrollBar.configure(max 0 (l.body-viewBody l),viewport,scroll)
        if form.IsHandleCreated && form.Visible then
            let viewBottom = if morph.IsSome then form.ClientSize.Height-(l.height-l.body) else viewBody l
            let view = Rectangle(0,headerHeight,width,max 0 (viewBottom-headerHeight))
            let showingCards = previews && not flyout && not (rowDrag |> Option.exists(fun d -> d.begun))
            let at y (r:Rectangle) =
                let bounds = previewBounds r
                Rectangle(bounds.X,bounds.Y+y-scroll,bounds.Width,bounds.Height)
            let cards =
                if not showingCards then [] else
                tabLooks l |> List.choose(fun (hwnd,look) ->
                    if pending.ContainsKey hwnd || look.blank || look.ghost || sliding.ContainsKey hwnd ||
                       look.rect.Width<=scale 4 || look.rect.Height<=scale (GroupEditorMetrics.tabHeight+2) then None
                    else Some(hwnd,at 0 (animatedTab hwnd look.rect)))
            previewThumbs.Update(form.Handle,true,view,cards)
            let other side = if side=First then Second else First
            /// None: the whole picture; Some None: hidden; Some(Some r): the part of the cell kept.
            let kept index path (r:Rectangle) =
                match drag with
                | Some {begun=true; aim=Some(CellMiddle(row,each))} when row=index && each=path -> Some None
                | Some {begun=true; aim=Some(CellEdge(row,each,axis,side))} when row=index && each=path -> Some(Some(half r axis (other side)))
                | Some {begun=true; aim=Some(CellEdge(row,[],axis,side))} when row=index -> Some(Some(Rectangle.Intersect(r,half l.rows.[row].picture axis (other side))))
                | _ -> None
            let wanted =
                l.rows |> List.collect(fun row ->
                    row.cells |> List.choose(fun (path,pane,r) ->
                        match pane with
                        | Occupied hwnd when hasPicture hwnd ->
                            // The split button's corner of the focused cell, cut out of its picture.
                            let corner =
                                if row.focused=Some path then row.splitButton |> Option.map(fun b -> Rectangle(b.X-scale 4,b.Y-scale 4,r.Right-b.X+scale 4,r.Bottom-b.Y+scale 4))
                                else None
                            Some(hwnd,r,row.index,kept row.index path r,corner)
                        | _ -> None))
            let drop (table:Dictionary<IntPtr,IntPtr>) hwnd =
                DwmApi.DwmUnregisterThumbnail(table.[hwnd]) |> ignore
                table.Remove hwnd |> ignore
            for hwnd in List.ofSeq thumbs.Keys do
                if not(wanted |> List.exists(fun (each,_,_,_,_) -> each=hwnd)) then drop thumbs hwnd
            for hwnd in List.ofSeq corners.Keys do
                if not(wanted |> List.exists(fun (each,_,_,_,corner) -> each=hwnd && corner.IsSome)) then drop corners hwnd
            // While its row grows or folds, the picture follows the row and is cut at its edge.
            let t = morphT()
            let placed index =
                morph |> Option.bind(fun m ->
                    List.tryItem index m.fromRows |> Option.map(fun band ->
                        let panel = m.fromPanels.[index]
                        if panel.IsEmpty then band else Rectangle.Union(band,panel))) |> Option.map(fun a ->
                    let b = rowBounds l.rows.[index]
                    let rect = morphRect t a b
                    rect.Y-b.Y,Rectangle(rect.X,rect.Y-scroll,rect.Width,rect.Height))
            for hwnd,r,index,kept,corner in wanted do
                let hidden = kept=Some None
                let thumbIn (table:Dictionary<IntPtr,IntPtr>) =
                    match table.TryGetValue hwnd with
                    | true,thumb -> Some thumb
                    | _ ->
                        let mutable thumb = IntPtr.Zero
                        if WinUserApi.IsWindow hwnd && DwmApi.DwmRegisterThumbnail(form.Handle,hwnd,&thumb)=0 then
                            table.[hwnd] <- thumb
                            Some thumb
                        else None
                thumbIn thumbs |> Option.iter(fun thumb ->
                    let picture = Rectangle(r.X+scale 2,r.Y+scale 2,r.Width-scale 4,r.Height-scale 4)
                    // Fitted inside, at the window's proportions: DWM stretches to the rectangle given,
                    // so the part shown is picked from the source to match.
                    let source = OS().windowFromHwnd(hwnd).bounds
                    let dest = GroupEditorPicture.fit picture source.size
                    let shift,within = match placed index with Some(dy,band) -> dy,band | None -> 0,view
                    let dest = Rectangle(dest.X,dest.Y+shift-scroll,dest.Width,dest.Height)
                    let cell = Rectangle(picture.X,picture.Y+shift-scroll,picture.Width,picture.Height)
                    let shown = Rectangle.Intersect(Rectangle.Intersect(Rectangle.Intersect(dest,cell),view),within)
                    let shown =
                        match kept with
                        | Some(Some k) -> Rectangle.Intersect(shown,Rectangle(k.X,k.Y+shift-scroll,k.Width,k.Height))
                        | _ -> shown
                    // Cut at the rows' edge while scrolled half out of sight, or to the half the cell
                    // keeps: the part of the window shown is the part of its picture in sight.
                    let along (shownEdge:int) (destEdge:int) (destSize:int) (sourceSize:int) =
                        if destSize<=0 then 0 else int(int64 (shownEdge-destEdge)*int64 sourceSize/int64 destSize)
                    let part (shownSize:int) (destSize:int) (sourceSize:int) = if destSize<=0 then 0 else int(int64 shownSize*int64 sourceSize/int64 destSize)
                    let show (thumb:IntPtr) (shown:Rectangle) =
                        let mutable props = DWM_THUMBNAIL_PROPERTIES()
                        props.dwFlags <- DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_RECTDESTINATION ||| DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_RECTSOURCE |||
                                         DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_OPACITY ||| DWM_THUMBNAIL_PROPERTY_FLAGS.DWM_TNP_VISIBLE
                        props.rcDestination <- RECT.FromRectangle(shown)
                        props.rcSource <- RECT.FromRectangle(Rectangle(along shown.X dest.X dest.Width source.width,along shown.Y dest.Y dest.Height source.height,
                                                                       part shown.Width dest.Width source.width,part shown.Height dest.Height source.height))
                        props.opacity <- 255uy
                        props.fVisible <- if hidden || flyout || shown.Width<=0 || shown.Height<=0 then 0 else 1
                        DwmApi.DwmUpdateThumbnailProperties(thumb,&props) |> ignore
                    match corner with
                    | Some corner ->
                        let above,beside = GroupEditorPicture.aroundCorner shown (Rectangle(corner.X,corner.Y+shift-scroll,corner.Width,corner.Height))
                        show thumb above
                        thumbIn corners |> Option.iter(fun piece -> show piece beside)
                    | None -> show thumb shown)

    let settleStack() =
        if stackMotion.IsSome then
            stopStackMotion()
            updateThumbnails (layout())
            if form.IsHandleCreated then form.Invalidate()
    do scrollBar.changed.Add(fun value ->
        if not closed then
            hideTitle()
            scrollTimer.Stop()
            scrollTarget <- None
            scroll <- value
            stopStackMotion()
            updateThumbnails (layout())
            form.Invalidate())

    let nameBox = new TextBox(Visible=false,BorderStyle=BorderStyle.None,Font=bodyFont,BackColor=editFill,ForeColor=textOn,AccessibleName=tr Strings.TabMenu.renameTab)
    let positionNameBox (l:GroupEditorLayout) =
        editing |> Option.iter(fun hwnd ->
            tabLooks l |> List.tryFind(fun (h,_) -> h=hwnd) |> Option.iter(fun (_,look) ->
                let r = editHeader look
                let x = editIcon r |> Option.map(fun icon -> icon.Right+scale 6) |> Option.defaultValue (r.X+scale 6)
                let h = nameBox.PreferredHeight
                scroll <- max (r.Bottom-viewBody l) (min scroll (r.Top-headerHeight))
                clampScroll l
                nameBox.Bounds <- Rectangle(x,r.Y-scroll+(r.Height-h)/2,max 1 (r.Right-x-scale 4),h)))

    let refreshFromStack (prior:(GroupEditorLayout * int) option) =
        if not closed then
            if stackMotion.IsSome then stopStackMotion()
            if not groupMarks.IsEmpty then updateGroupMarks()
            // The tabs may move under a resting pointer: the title shown is put away.
            hideTitle()
            // Once in place, the tabs are drawn in the picture again.
            if not sliding.IsEmpty && slideDone() then sliding <- Map.empty
            // A change while a row still grows ends that at once: the picture it blends from is stale.
            if morph.IsSome then endMorph()
            let title = tr Strings.GroupEditor.title+" · "+summary()
            if form.Text<>title then form.Text <- title
            if form.IsHandleCreated then place (layout())
            let l = layout()
            positionPreviewSwitch()
            positionNameBox l
            clampScroll l
            let previous = bitmap
            bitmap <- render()
            if not (isNull previous) then previous.Dispose()
            prior |> Option.iter(fun (from,offset) ->
                if from.rows<>l.rows then
                    stackMotion <- Some(GroupEditorStackMotion(from,l,offset,scroll))
                    slideStart <- DateTime.UtcNow
                    slideTimer.Start())
            updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()

    let refresh() = refreshFromStack None
    let stackStart() =
        sliding <- Map.empty
        slideTimer.Stop()
        if not form.Visible || not (TabReveal.enabled()) then None else
        match stackMotion with
        | Some motion -> Some(motion.Frame,motion.Scroll)
        | None -> Some(layout(),scroll)

    let refreshSelection() =
        if morph.IsSome then refresh()
        else
            if not groupMarks.IsEmpty then updateGroupMarks()
            if form.IsHandleCreated then form.Invalidate()

    let setPreviews value =
        if not closed && (drag.IsSome || rowDrag.IsSome) then
            if previewSwitch.Checked<>previews then previewSwitch.Checked <- previews
            pendingPreviews <- Some value
        elif not closed && previews<>value then
            pendingPreviews <- None
            let old = layout()
            let header =
                old.rows |> List.tryFind(fun row -> row.band.Bottom>scroll+headerHeight)
                |> Option.filter(fun row -> row.blocks |> List.exists(fun b -> b.bounds.Bottom>scroll+headerHeight))
            let anchor = tabLooks old |> List.tryFind(fun (_,look) -> look.rect.Bottom>scroll)
            endMorph()
            sliding <- Map.empty
            slideTimer.Stop()
            previews <- value
            layoutKey <- None
            previewSwitch.Checked <- value
            match header with
            | Some row -> scroll <- max 0 (scroll+(layout()).rows.[row.index].band.Top-row.band.Top)
            | None ->
                anchor |> Option.iter(fun (hwnd,look) ->
                    tabLooks (layout()) |> List.tryFind(fun (h,_) -> h=hwnd) |> Option.iter(fun (_,next) ->
                        scroll <- max 0 (next.rect.Y-(look.rect.Y-scroll))))
            refresh()
            previewChanged.Trigger value
    do previewSwitch.CheckedChanged.Add(fun _ -> setPreviews previewSwitch.Checked)

    /// A point of the popup as the picture has it: the rows scrolled, the footer in place.
    let unscroll (pt:Point) =
        let l = layout()
        let body = viewBody l
        if pt.Y>=body then Point(pt.X,pt.Y-body+l.body) else Point(pt.X,pt.Y+scroll)

    let edit index (change:GroupDraft -> GroupDraft) =
        current <- DesktopDraft.edit index change current
        reselect()

    /// The window sized by the user: the popup takes its client size, the rows laid out again
    /// to the width and the expanded row's content to the height.
    let resized (size:Size) =
        if size.Width>0 && size.Height>0 && (size.Width<>width || fixedHeight<>Some size.Height) then
            userSized <- true
            width <- size.Width
            inner <- width-2*pad
            fixedHeight <- Some size.Height
            refresh()
    do onResized <- resized

    let finish (plan:GroupEditorSave option) =
        if not closed then
            closed <- true
            stopBackground()
            switchLifetime.Cancel()
            switchLifetime.Dispose()
            stopStackMotion()
            slideTimer.Stop()
            scrollTimer.Stop()
            endMorph()
            closeDragImage()
            lifted <- false
            menu |> Option.iter(fun each -> each.Dispose())
            menu <- None
            clearMenuImages()
            releaseThumbnails()
            for image in titles.Values do image.Dispose()
            titles.Clear()
            for KeyValue(_,image) in loadedIcons do image.Dispose()
            loadedIcons <- Map.empty
            form.Hide()
            ended.Trigger()
            plan |> Option.iter saved.Trigger
            // Not inside its own event: on the next turn of the loop.
            let dispose() =
                form.Dispose()
                dragScrollTimer.Dispose()
                (previewThumbs :> IDisposable).Dispose()
                titleTimer.Dispose()
                titleTip |> Option.iter(fun tip -> tip.Dispose())
                titleTip <- None
                slideTimer.Dispose()
                scrollTimer.Dispose()
                morphTimer.Dispose()
                if not (isNull bitmap) then bitmap.Dispose()
            if form.IsHandleCreated then form.BeginInvoke(Action dispose) |> ignore else dispose()

    /// The row the window is in, with the tab to select instead once it has left.
    let nextAfter hwnd =
        match DesktopDraft.find hwnd current with
        | InGroup index ->
            let g = (groupAt index).Value
            let i = List.findIndex ((=) hwnd) g.tabs
            let rest = g.tabs |> List.filter((<>) hwnd)
            List.tryItem (min i (rest.Length-1)) rest
        | _ -> None

    /// The draft changed by a move: the selection follows the expanded row rather than the window.
    let moved (next:DesktopDraft) (hwnd:IntPtr) =
        let follow = selected=hwnd
        let after = nextAfter hwnd
        current <- next
        if follow then
            match expandedRow() with
            | Some index when not(List.contains hwnd (groupAt index).Value.tabs) -> selected <- defaultArg after (infoOf index).active
            | _ -> ()
        reselect()

    /// The tabs as they stand, to slide them from once a change moves them.
    let tabsNow() = tabLooks (layout())
    /// The tabs a change moved, started on their way from where they were (or where they were
    /// on their way to) to where they are now; the one in hand is under the pointer already.
    let slide toBin (before:(IntPtr * GroupEditorTabLook) list) =
        let before = Map.ofList before
        let moved =
            tabsNow() |> List.choose(fun (hwnd,look) ->
                let from =
                    match sliding.TryFind hwnd,before.TryFind hwnd with
                    | Some was,Some previous -> Some(slideRect was previous.rect)
                    | None,Some previous -> Some previous.rect
                    | _ -> None
                match from with
                | Some from when from<>look.rect && not look.blank && not look.ghost -> Some(hwnd,from)
                | _ -> None)
        sliding <- Map.ofList moved
        if not moved.IsEmpty then
            closingSlide <- toBin
            slideStart <- DateTime.UtcNow
            slideTimer.Start()
    // Immutable drafts share unchanged rows. Only completed edits enter the history.
    let setNames next =
        names <- next
        widths.Clear()
        for image in titles.Values do image.Dispose()
        titles.Clear()
        layoutKey <- None
    let snapshot() = current,expandedKey,selected,cellFocus,names,openedStacks,pages
    let mutable past = []
    let mutable future = []
    let updateHistoryButtons() =
        undoButton.Enabled <- not (List.isEmpty past)
        redoButton.Enabled <- not (List.isEmpty future)
    let remember ((draft,_,_,_,oldNames,_,oldPages) as prior) =
        if current<>draft || names<>oldNames || pages<>oldPages then
            openedStacks <- openedStacks |> List.filter(fun h -> (stackOf h).IsSome)
            past <- prior::past
            future <- []
            updateHistoryButtons()
    let history redo =
        if not closed && drag.IsNone && rowDrag.IsNone && pendingButton.IsNone && scrollDrag.IsNone then
            match (if redo then future else past) with
            | [] -> ()
            | (draft,key,active,focus,oldNames,opened,oldPages)::rest ->
                let before = tabsNow()
                let switched = pages.active<>oldPages.active
                let toBin = draft.closing.Length>current.closing.Length
                if redo then
                    past <- snapshot()::past
                    future <- rest
                else
                    future <- snapshot()::future
                    past <- rest
                if names<>oldNames then setNames oldNames
                pages <- oldPages
                current <- draft
                expandedKey <- key
                openedStacks <- opened
                stackFocus <- None
                hoveredStack <- None
                selected <- active
                cellFocus <- focus
                flyout <- false
                selection.clear()
                scrollTarget <- None
                hovered <- None
                hoveredRow <- None
                hoveredCell <- None
                hoveredButton <- None
                hotButtonBounds <- None
                updateHistoryButtons()
                if switched then
                    scroll <- 0
                    sliding <- Map.empty
                else slide toBin before
                refresh()
    do
        undoButton.Click.Add(fun _ -> history false)
        redoButton.Click.Add(fun _ -> history true)

    /// A change made with the tabs sliding to where it puts them.
    let slid (change:unit -> unit) =
        let before = tabsNow()
        let closing = current.closing
        let prior = snapshot()
        change()
        remember prior
        slide (current.closing.Length>closing.Length) before
        refresh()

    let canBrowse() =
        not closed && not saving && drag.IsNone && rowDrag.IsNone && pendingButton.IsNone && scrollDrag.IsNone
    let setPage (next,book) =
        switchFailed <- false
        renameFailed <- false
        desktopChangeFailed <- false
        // A pending drag, stack or scroll frame belongs to the old page.
        endMorph()
        stopStackMotion()
        slideTimer.Stop()
        scrollTimer.Stop()
        current <- next
        pages <- book
        expandedKey <- None
        stackFocus <- None
        openedStacks <- []
        selected <- IntPtr.Zero
        cellFocus <- None
        flyout <- false
        selection.clear()
        scroll <- 0
        scrollTarget <- None
        sliding <- Map.empty
        hovered <- None
        hoveredStack <- None
        hoveredRow <- None
        hoveredCell <- None
        hoveredButton <- None
        hotButtonBounds <- None
        layoutKey <- None

    let prepareDesktop id =
        if canBrowse() && pages.others.ContainsKey id then
            finishName true
            setPage (EditorPages.select id current pages)
            true
        else false

    let selectDesktop id =
        if prepareDesktop id then refresh()

    let followDesktop id =
        if id<>systemDesktop then
            stopBackground()
            confirmDesktop id
            switchFailed <- false
            if canBrowse() && pages.others.ContainsKey id then selectDesktop id
            else
                layoutKey <- None
                refresh()

    // Shell replies and pin notifications arrive on different threads. Keep the
    // latest observation for a failed operation. Resolve conflicts on the pin thread.
    let takeObservation (answer:Guid option) =
        let seen = observedDesktop
        observedDesktop <- None
        if pinnedEditor && (nextDesktop.IsNone || nextDesktop=answer) &&
           (answer.IsNone || (seen.IsSome && seen<>answer)) then
            recheckDesktop.Trigger()
        seen

    let save() =
        stopBackground()
        if (switching || renamingDesktop) && not closed then saveAfterDesktop <- true
        elif not closed && not saving && drag.IsNone && rowDrag.IsNone && pendingButton.IsNone && scrollDrag.IsNone then
            finishName true
            let edits = {original=before;draft=EditorPages.combine current pages;pending=pending;names=names}
            match commitDesktops with
            | _ when launchesElsewhere() ->
                switchFailed <- false
                layoutKey <- None
                refresh()
            | Some commit when not desktops.tabs.IsEmpty ->
                saving <- true
                form.Enabled <- false
                form.UseWaitCursor <- true
                commit edits pages.moves (fun result ->
                    saving <- false
                    form.Enabled <- true
                    form.UseWaitCursor <- false
                    match result with
                    | MovedToDesktop -> finish (Some edits)
                    | DesktopMoveFailed ->
                        takeObservation None |> Option.iter followDesktop
                        refresh()
                    | DesktopMoveIncomplete _ -> finish None)
            | _ -> finish (Some edits)
    let cancel() = if not saving then finish None

    // Only an explicit click follows the page into Windows. Browsing, undo and
    // dragging stay local. Keep only the latest click while Explorer is busy.
    let rec visit id =
        match switchDesktop with
        | Some _ when switching || renamingDesktop -> nextDesktop <- Some id
        | Some request when id<>systemDesktop ->
            switching <- true
            let beforeSwitch = backgroundSlide |> Option.map(fun slide -> slide.BeforeSwitch) |> Option.defaultValue ignore
            request form.Handle id switchLifetime.Token beforeSwitch (fun actual ->
                switching <- false
                if not closed then
                    let wasFailed = switchFailed
                    let seen = takeObservation actual
                    let confirmed = actual |> Option.orElse seen
                    match actual,seen with
                    | None,Some observed when nextDesktop.IsNone -> followDesktop observed
                    | _ -> confirmed |> Option.iter confirmDesktop
                    switchFailed <- confirmed<>Some id && pages.active=id
                    // The click has already drawn the target page. Usually only
                    // the current-desktop underline changes on confirmation.
                    if wasFailed<>switchFailed || not pending.IsEmpty then
                        layoutKey <- None
                        refresh()
                    else positionPreviewSwitch()
                    if actual=Some id && form.Visible && form.WindowState<>FormWindowState.Minimized then
                        form.BringToFront()
                        form.Activate()
                    backgroundSlide |> Option.iter(fun slide -> slide.Complete(actual=Some id && nextDesktop.IsNone))
                    afterDesktop())
        | _ -> ()
    // A double-click can finish editing before the first click's switch has returned.
    // Serialize its write and any later click with the same worker used by Save.
    and afterDesktop() =
        match queuedRename with
        | Some start ->
            queuedRename <- None
            start()
        | None ->
            let next = nextDesktop
            nextDesktop <- None
            next |> Option.iter visit
            if saveAfterDesktop && not switching && not renamingDesktop then
                saveAfterDesktop <- false
                save()
    let newSlide id =
        match createDesktopSlide,desktopBar with
        | Some create,Some bar when pinnedEditor && switchDesktop.IsSome && not (switching || renamingDesktop) ->
            EditorDesktopMotion.direction systemDesktop id bar.RawTitles
            |> Option.bind(fun step -> try create(form,step) with _ -> None)
        | _ -> None

    let slideActive() = backgroundSlide |> Option.exists(fun slide -> not slide.Stopped)
    let pressDesktop id =
        if canBrowse() && not (slideActive()) then
            match newSlide id with
            | Some slide ->
                backgroundSlide <- Some slide
                preparedDesktop <- Some id
            | _ -> ()

    let releaseDesktop id =
        // Capture can end inside the same mouse-up that generates Click.
        // Dispose a cancelled press after the button has finished handling it.
        match preparedDesktop,backgroundSlide with
        | Some target,Some pending when target=id && form.IsHandleCreated ->
            form.BeginInvoke(Action(fun () ->
                if preparedDesktop=Some id && backgroundSlide=Some pending then stopBackground())) |> ignore
        | _ -> ()

    let openDesktop id =
        if canBrowse() && (pages.active=id || pages.others.ContainsKey id) then
            let interrupted = preparedDesktop.IsNone && slideActive()
            if preparedDesktop<>Some id then stopBackground()
            preparedDesktop <- None
            let changed = prepareDesktop id
            if not interrupted && backgroundSlide.IsNone then backgroundSlide <- newSlide id
            backgroundSlide |> Option.iter(fun slide -> slide.Start())
            // Submit the first frame and Explorer's request before rendering
            // the new rows. A synchronous reply sees the new draft.
            visit id
            if changed then refresh()

    do desktopBar |> Option.iter(fun bar ->
        if createDesktopSlide.IsSome then
            bar.Pressed.Add pressDesktop
            bar.Released.Add releaseDesktop
        bar.Choose.Add openDesktop
        renameDesktop |> Option.iter(fun request ->
            bar.Rename.Add(fun (id,original,name) ->
                let start() =
                    renamingDesktop <- true
                    request id original name switchLifetime.Token (fun actual ->
                        renamingDesktop <- false
                        if not closed then
                            bar.Renamed(id,actual)
                            renameFailed <- actual<>Some name
                            layoutKey <- None
                            refresh()
                            afterDesktop())
                if switching then queuedRename <- Some start else start())))

    let unavailable tabs =
        if tabs |> List.exists pending.ContainsKey then tr Strings.GroupEditor.saveGroupFirst
        else tr Strings.GroupEditor.desktopUnavailable

    let rowRefusal row =
        if EditorPages.movable pages row then None else Some(unavailable row.tabs)

    let acceptTransfer (next,book) =
        current <- next
        pages <- book
        if (expandedRow()).IsNone then expandedKey <- None
        selection.clear()
        groupMarks <- Set.empty
        stackFocus <- None
        cellFocus <- None
        hoveredRow <- None
        reselect()

    let transfer index id =
        if pages.others.ContainsKey id then
            slid (fun () -> EditorPages.transfer index id current pages |> acceptTransfer)

    let desktopMenu index =
        if pages.others.IsEmpty then [] else
        let text = tr Strings.GroupEditor.moveToDesktop
        match rowRefusal current.groups.[index] with
        | None ->
            let items = desktopBar.Value.Titles |> List.choose(fun (id,title) ->
                if id=pages.active then None
                else Some(CmiRegular {text=title;image=None;flags=List2();click=(fun () -> transfer index id)}))
            [CmiPopUp {text=text;image=None;items=List2(items)}]
        | Some reason ->
            [CmiRegular {text=text;image=None;flags=List2([MenuFlags.MF_GRAYED]);click=ignore}
             CmiNote reason]

    let moveSelection direction =
        if not closed && drag.IsNone && rowDrag.IsNone then
            moveTarget direction |> Option.iter(fun next ->
                slid (fun () -> current <- next; reselect()))

    do groupByAppButton.Click.Add(fun _ ->
        if not closed && drag.IsNone && rowDrag.IsNone then
            let next = DesktopDraft.groupByApp appOf current
            if next<>current && DesktopPlan.make before (EditorPages.combine next pages)<>DesktopPlan.make before (EditorPages.combine current pages) then
                slid (fun () ->
                    current <- next
                    selection.clear()
                    flyout <- false
                    cellFocus <- None
                    expandedKey <-
                        next.groups |> List.tryFind(fun g -> List.contains selected g.tabs)
                        |> Option.map(fun g -> g.group,g.tabs.Head)
                    reselect()))

    let isWholeExistingRow targets = (wholeRow current targets).IsSome

    /// Keep the source in view when there is room for both it and the new row.
    let newGroupNear (targets:IntPtr list) =
        if not targets.IsEmpty && not(isWholeExistingRow targets) then
            slid (fun () ->
                let next = EditorStackOrder.newGroup stacksOf targets current
                selection.clear()
                moved next targets.Head)
            let l = layout()
            let row = l.rows |> List.find(fun r -> List.contains targets.Head current.groups.[r.index].tabs)
            let top = row.band.Top-headerHeight-pad/2
            let bottom = row.band.Bottom+pad/2-viewBody l
            scrollTarget <- None
            scroll <- min top (max scroll bottom)
            clampScroll l
            updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()

    /// A window kept open after all: back among those in no group if that is where it was, else
    /// in a row of its own.
    let keepOpen hwnd =
        let back = if temporary.Contains hwnd || List.contains hwnd draft.loose then DesktopDraft.moveToLoose else DesktopDraft.newGroup
        slid (fun () -> moved (back hwnd current) hwnd)
    /// The window taken out of its pane, staying a tab of its group.
    let leavePane hwnd =
        match DesktopDraft.find hwnd current with
        | InGroup i -> slid (fun () -> edit i (GroupDraft.removeFromPane hwnd))
        | _ -> ()
    /// A row named by its first tab, with how many windows it holds.
    let rowName (g:GroupDraft) =
        let first =
            let name = nameOf (List.head g.tabs)
            if name.Length>GroupEditorMetrics.menuNameLength then name.Substring(0,GroupEditorMetrics.menuNameLength-1).TrimEnd()+"…" else name
        if g.tabs.Length=1 then first else sprintf "%s (%s)" first (tr (Strings.GroupEditor.windows g.tabs.Length))
    let destinationIcon h =
        ThemedContextMenu.destinationIcon (source h) (fun () -> iconOf h |> Option.map(fun image -> new Bitmap(image) :> Image))
    let destinationItem (g:GroupDraft) click =
        let image = g.tabs |> Seq.choose destinationIcon |> MenuImages.groupStrip menuImages
        CmiRegular { text=rowName g; image=image; flags=List2(); click=click }
    do
        form.Controls.Add nameBox
        finishName <- fun commit ->
            match editing with
            | None -> ()
            | Some hwnd ->
                editing <- None
                layoutKey <- None
                nameBox.Hide()
                let value = nameBox.Text.Trim()
                if commit && not closed && value<>nameOf hwnd then
                    let prior = snapshot()
                    let reset = value="" || (not(pending.ContainsKey hwnd) && originalTitle |> Option.exists(fun title -> title hwnd=value))
                    let initial = byHwnd.TryFind hwnd |> Option.map(fun w -> w.name) |> Option.defaultValue (tr Strings.TabMenu.newTab)
                    if value=initial || (reset && pending.ContainsKey hwnd) then setNames (names.Remove hwnd)
                    else setNames (names.Add(hwnd,if reset then None else Some value))
                    remember prior
                refresh()
        nameBox.LostFocus.Add(fun _ -> finishName true)

    let tabRects() =
        let l = layout()
        (l.rows |> List.collect(fun row -> row.tabs))@l.looseTabs
    let rename hwnd =
        tabRects() |> List.tryFind(fun (h,_) -> h=hwnd) |> Option.iter(fun _ ->
            hideTitle()
            scrollTarget <- None
            hovered <- None
            editing <- Some hwnd
            layoutKey <- None
            sliding <- Map.empty
            slideTimer.Stop()
            refresh()
            // SettingsUi applies the default field colour when the form handle is created.
            nameBox.BackColor <- editFill
            nameBox.ForeColor <- textOn
            nameBox.Text <- nameOf hwnd
            nameBox.Show()
            nameBox.BringToFront()
            nameBox.Focus() |> ignore
            nameBox.SelectAll())
    let newTab hwnd =
        let id = IntPtr(-10000-pending.Count)
        pending <- pending.Add(id,source hwnd)
        slid (fun () ->
            match DesktopDraft.find hwnd current with
            | InGroup i ->
                let slot = List.findIndex ((=) hwnd) current.groups.[i].tabs + 1
                current <- DesktopDraft.moveToGroup id i (Some slot) current
                edit i (fun row -> (stacksOf row).edit (AddToStack([Tab id],Tab hwnd)))
                reveal id
            | Loose ->
                let slot = List.findIndex ((=) hwnd) current.loose + 1
                current <- {current with loose=List.insertAt slot id current.loose}
            | _ -> ())

    let newTabItems hwnd =
        if switching || pages.active<>systemDesktop || launchesElsewhere() then []
        else [CmiRegular {text=tr Strings.TabMenu.newTab;image=None;flags=List2();click=(fun () -> newTab hwnd)}]

    let stackActions i hwnd targets whole =
        let stacks = stacksOf current.groups.[i]
        let apply change =
            slid (fun () ->
                edit i change
                selection.clear()
                reveal hwnd
                stackFocus <- (stacksOf current.groups.[i]).group hwnd |> Option.map List.head)
        let source:StackMenu.Source = {
            mode=stackMode
            byApp=stacks.byApp
            toggleByApp=(fun () ->
                slid (fun () ->
                    edit i (fun row -> (stacksOf row).toggleByApp())
                    selection.clear()
                    stackFocus <- None))
            groups=(fun () -> stacks.groups)
            canEdit=stacks.canEdit
            edit=(fun op -> apply (fun g -> (stacksOf g).edit op))
            name=(fun (Tab h) -> nameOf h)
            icon=(fun (Tab h) -> destinationIcon h)
            style=stacks.style (Tab hwnd)
            setStyle=(fun style -> apply (fun g -> (stacksOf g).setStyle (Tab hwnd) style)) }
        StackMenu.itemsFor whole source (Tab hwnd) (List.map Tab targets)

    let tabMenuItems hwnd =
        clearMenuImages()
        let regular text click = CmiRegular({ text=text; image=None; flags=List2(); click=click })
        let place = DesktopDraft.find hwnd current
        let inPane = match place with InGroup i -> GroupDraft.inPane hwnd (GroupDraft.forWindow hwnd current.groups.[i]) | _ -> false
        let targets = selection.contextTargets(ordered(),hwnd)
        let alone = match place with InGroup i -> current.groups.[i].tabs=[hwnd] | _ -> false
        let rows =
            groups() |> List.indexed |> List.choose(fun (i,g) ->
                // A selected destination keeps its own tabs in place and takes the rest in display order.
                let arrivals = targets |> List.filter(fun h -> not(List.contains h g.tabs))
                if arrivals.IsEmpty then None
                else
                    let move() =
                        slid (fun () ->
                            let next = EditorStackOrder.move stacksOf arrivals i (BetweenBlocks ((stacksOf g).blocks.Length)) current
                            if selection.contains hwnd then selection.clear()
                            moved next arrivals.Head)
                    Some(destinationItem g move))
        // New group an item of its own under Move to: one action, with no list to open.
        let newGroup =
            if (alone && not(selection.contains hwnd)) || isWholeExistingRow targets then []
            else [ regular (tr Strings.GroupEditor.newGroup) (fun () -> newGroupNear targets) ]
        let moveTo = if rows.IsEmpty then [] else [ CmiPopUp({ text=tr Strings.GroupEditor.moveTo; image=None; items=List2(rows) }) ]
        let detach =
            if targets |> List.forall temporary.Contains then
                [ regular (tr Strings.GroupEditor.ungroup) (fun () -> slid (fun () ->
                    current <- targets |> List.fold(fun state h -> DesktopDraft.moveToLoose h state) current
                    selection.clear()
                    reselect())) ]
            else []
        let closeText = if targets.Length>1 then Strings.GroupEditor.closeSelectedOnSave else Strings.GroupEditor.closeOnSave
        let close = [ CmiSeparator; regular (tr closeText) (fun () -> slid (fun () ->
                        let next = targets |> List.fold (fun state h -> DesktopDraft.moveToClosing h state) current
                        if targets.Length>1 then selection.clear()
                        moved next hwnd)) ]
        // The window itself first: to see which one the tab is, the editor staying up behind it.
        let goTo =
            let location = desktops.locations.TryFind hwnd |> Option.defaultValue desktops.visible
            if switching || pending.ContainsKey hwnd || location<>systemDesktop then []
            else [ regular (tr Strings.GroupEditor.goToWindow) (fun () -> Services.program.activateWindow hwnd); CmiSeparator ]
        let actions = goTo @ newTabItems hwnd @ [regular (tr Strings.TabMenu.renameTab) (fun () -> rename hwnd); CmiSeparator]
        let stackItems i =
            let row = current.groups.[i]
            if targets |> List.exists(fun h -> not(List.contains h row.tabs)) then [] else
            [ CmiDeferred(tr Strings.TabMenu.stack,fun _ -> stackActions i hwnd targets false) ]
        List2(
            match place with
            | InGroup i ->
                actions @ stackItems i @ moveTo @ desktopMenu i @ newGroup @ detach @ (if inPane then [ regular (tr Strings.GroupEditor.leavePane) (fun () -> leavePane hwnd) ] else []) @ close
            | Loose -> actions @ moveTo @ newGroup @ close
            | Closing -> goTo @ [ regular (tr Strings.GroupEditor.keepOpen) (fun () -> keepOpen hwnd) ] @ moveTo
                         @ (if targets |> List.exists(fun h -> DesktopDraft.find h current<>Closing) then close else [])
            | Nowhere -> [])

    /// The row scrolled into sight, when the rows are taller than the popup shows.
    let showRow (i:int) =
        let l = layout()
        l.rows |> List.tryItem i |> Option.iter(fun row ->
            let top = headerHeight+pad/2
            if row.band.Y-scroll<top || (rowBounds row).Bottom-scroll>viewBody l then
                scrollTarget <- None
                scroll <- row.band.Y-top
                clampScroll l
                updateThumbnails l
                if form.IsHandleCreated then form.Invalidate())

    /// The popup at the height the morph has reached: its bottom follows the rows.
    let resizeTo (height:int) =
        if form.IsHandleCreated && form.ClientSize.Height<>height then
            sizing <- true
            form.ClientSize <- Size(width,height)
            sizing <- false
    /// A frame of the morph: the popup's height on the way, the pictures along with the rows.
    let morphFrame() =
        match morph with
        | Some m ->
            let l = layout()
            let t = morphT()
            if t>=1.0 then
                endMorph()
                place l
            else resizeTo (match fixedHeight with Some h -> h | None -> min heightLimit (morphLerp t m.fromHeight l.height))
            updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()
        | None -> morphTimer.Stop()
    /// The rows slid from where the picture had them to where it has them now, over a few frames.
    let startMorph (fromL:GroupEditorLayout) (from:Bitmap) =
        let l = layout()
        if not SystemInformation.UIEffectsEnabled || isNull from || fromL.rows.Length<>l.rows.Length || not form.Visible then (if not (isNull from) then from.Dispose())
        else
            morph <- Some {from=from; fromRows=fromL.rows |> List.map(fun row -> row.band);
                           fromPanels=fromL.rows |> List.map panelBand;
                           fromTabs=Map.ofList ((fromL.rows |> List.collect(fun row -> row.tabs))@fromL.looseTabs@fromL.closingTabs);
                           fromLoose=fromL.loose.Y; fromHeight=fromL.height; start=DateTime.UtcNow}
            morphTimer.Start()
            morphFrame()

    let expand (index:int option) =
        // The picture as it stands is kept for the morph rather than let go by the refresh.
        let fromL = layout()
        let from = bitmap
        bitmap <- null
        match index with
        | Some i when i<(groups()).Length ->
            let g = (groupAt i).Value
            expandedKey <- Some(g.group,List.head g.tabs)
            selected <- match selection.items g.tabs with [h] -> h | _ -> (infoOf i).active
        | _ ->
            expandedKey <- None
            selected <- IntPtr.Zero
        cellFocus <- None
        flyout <- false
        refresh()
        startMorph fromL from

    /// Keep the destination stable even when the source row disappears.
    let mergeRow (index:int) (into:RowAim) =
        let tabs = (groups()).[index].tabs
        let change next = slid (fun () -> current <- next; reselect())
        match into with
        | IntoDesktop target ->
            if target.refusal.IsNone then transfer index target.desktopId else refresh()
        | IntoRow target -> change (DesktopDraft.moveBlock tabs target current.groups.[target].tabs.Length current)
        | UngroupAll -> change (List.fold (fun draft hwnd -> DesktopDraft.moveToLoose hwnd draft) current tabs)
        | CloseAll -> change (List.fold (fun draft hwnd -> DesktopDraft.moveToClosing hwnd draft) current tabs)
    /// Ungroup returns excluded windows to the loose row.
    let splitRow (index:int) =
        let tabs = (groups()).[index].tabs
        slid (fun () ->
            current <- tabs |> List.fold (fun draft hwnd ->
                if temporary.Contains hwnd then DesktopDraft.moveToLoose hwnd draft else DesktopDraft.newGroup hwnd draft) current
            reselect())

    /// A menu at the point of the popup, in place of the one before it.
    let showMenu (items:List2<ContextMenuItem>) (view:Point) =
        menu |> Option.iter(fun each -> each.Dispose())
        let next = new ThemedContextMenu(items,ignore)
        next.Closed.Add(fun e -> if e.CloseReason=ToolStripDropDownCloseReason.AppClicked then menuClosedAt <- DateTime.UtcNow)
        menu <- Some next
        let at = form.PointToScreen view
        next.Show(form.Handle,at.X,at.Y)

    let showStackMenu index (targets:IntPtr list) view =
        clearMenuImages()
        let row = current.groups.[index]
        let whole = (stacksOf row).group targets.Head=Some targets
        let anchor = List.minBy rank targets
        let items = stackActions index anchor targets whole
        let items =
            if not whole || switching || pages.active<>systemDesktop || launchesElsewhere() then items else
            newTabItems anchor @ (CmiSeparator::items)
        showMenu (List2(items)) view
    /// A row's menu, from a right click on its band's empty room: what a drag does less handily
    /// with many rows, and nothing a click does. Merge the row into another, named by its first
    /// tab, as dropping the row there does, or ungroup it, as dropping it on the loose row does.
    let rowMenuItems (index:int) =
        clearMenuImages()
        let regular text click = CmiRegular({ text=text; image=None; flags=List2(); click=click })
        let others =
            groups() |> List.indexed |> List.filter(fun (i,_) -> i<>index)
            |> List.map(fun (i,g) -> destinationItem g (fun () -> mergeRow index (IntoRow i)))
        let open' = expandedRow()=Some index
        List2(
            [ regular (tr (if open' then Strings.GroupEditor.collapseRow else Strings.GroupEditor.expandRow)) (fun () -> expand (if open' then None else Some index)) ]
            @ (if groupMarks.Contains (groups()).[index].tabs.Head then
                   let targets = selection.items (ordered())
                   if not(isWholeExistingRow targets) then [ regular (tr Strings.GroupEditor.newGroup) (fun () -> newGroupNear targets) ] else []
               else [])
            @ (if others.IsEmpty then [] else [ CmiPopUp({ text=tr Strings.GroupEditor.mergeInto; image=None; items=List2(others) }) ])
            @ desktopMenu index
            @ [ regular (tr Strings.GroupTemplates.saveAsTemplate) (fun () ->
                    (groups()).[index].tabs |> List.map(fun h -> source h,pending.ContainsKey h) |> template.Trigger)
                regular (tr Strings.GroupEditor.ungroup) (fun () -> splitRow index)
                regular (tr Strings.GroupEditor.closeRow) (fun () -> mergeRow index CloseAll) ])
    let rowMenu (index:int) (view:Point) = showMenu (rowMenuItems index) view

    /// A desktop change belongs to Windows. Undo can only change the edits on
    /// the remaining desktops, never bring back a removed desktop.
    let changePages transform =
        let adjust (draft,key,sel,focus,labels,opened,book) =
            let changed,book = transform draft book
            changed,key,sel,focus,labels,opened,book
        past <- List.map adjust past
        future <- List.map adjust future
        let draft,book = transform current pages
        if book.active<>pages.active then setPage (draft,book)
        else
            current <- draft
            pages <- book
        refresh()

    let changeDesktops action =
        match manageDesktops,desktopBar with
        | Some change,Some bar when canBrowse() && not switching && not renamingDesktop ->
            stopBackground()
            finishName true
            bar.CancelEdit()
            let prior = bar.RawTitles
            if EditorDesktopChange.valid action prior then
                saving <- true
                form.Enabled <- false
                form.UseWaitCursor <- true
                change prior action switchLifetime.Token (fun actual ->
                    saving <- false
                    form.Enabled <- true
                    form.UseWaitCursor <- false
                    desktopChangeFailed <- false
                    switchFailed <- false
                    renameFailed <- false
                    layoutKey <- None
                    match actual with
                    | DesktopUpdated updated ->
                        let seen = takeObservation (Some updated.visible)
                        let follow = seen=Some updated.visible && systemDesktop<>updated.visible
                        desktops <- updated
                        confirmDesktop updated.visible
                        bar.SetTabs updated.tabs
                        match action with
                        | AddDesktop ->
                            let known = prior |> Map.ofList
                            let id = updated.tabs |> List.map fst |> List.find(known.ContainsKey >> not)
                            changePages (EditorPages.addEmpty id)
                            if prior.Length=1 then refreshBackground()
                            bar.Reveal id
                        | RemoveDesktop(id,next) ->
                            changePages (EditorPages.remove id next pages)
                        if follow then selectDesktop updated.visible
                    | DesktopChangeFailed ->
                        takeObservation None |> Option.iter followDesktop
                        desktopChangeFailed <- true
                        refresh())
        | _ -> ()

    let desktopActions id =
        clearMenuImages()
        match desktopBar with
        | Some bar when canBrowse() && not switching && not renamingDesktop ->
            let icon glyph color =
                let side = scale 16
                let image = Img(new Bitmap(side,side))
                menuImages.Add image
                use g = Graphics.FromImage image.bitmap
                SettingsTreeList.drawGlyph(g,glyph,Rectangle(0,0,side,side),color)
                Some image
            [ if renameDesktop.IsSome then
                  let rename() =
                      if canBrowse() then
                          finishName true
                          bar.Edit id
                  CmiRegular {text=tr Strings.GroupEditor.renameDesktopAction;image=icon EditGlyph palette.text;flags=List2();click=rename}
              if manageDesktops.IsSome then
                  let next = EditorDesktopChange.neighbor id bar.RawTitles
                  let flags = if next.IsNone then List2([MenuFlags.MF_GRAYED]) else List2()
                  let ink = if next.IsNone then palette.disabledText elif highContrast then palette.text else palette.error
                  let remove() =
                      next |> Option.iter(fun fallback -> changeDesktops (RemoveDesktop(id,fallback)))
                  CmiRegular {text=tr Strings.GroupEditor.removeDesktop;image=icon DeleteGlyph ink;flags=flags;click=remove}
                  if next.IsNone then CmiNote(tr Strings.GroupEditor.lastDesktop) ]
        | _ -> []

    do desktopBar |> Option.iter(fun bar ->
        bar.AddRequested.Add(fun _ -> changeDesktops AddDesktop)
        bar.ContextRequested.Add(fun (id,point) ->
            let items = desktopActions id
            if not items.IsEmpty then showMenu (List2 items) (form.PointToClient point)))

    /// The focused cell cut into the shape; its window, or the selected tab for the whole content.
    let cut (shape:PaneShape) =
        let l = layout()
        match expandedRow() |> Option.bind(fun i -> l.rows |> List.tryItem i) |> Option.bind(fun row -> row.focused |> Option.map(fun path -> row.index,path)) with
        | Some(index,path) ->
            slid (fun () ->
                edit index (GroupDraft.forWindow selected >> GroupDraft.cut selected path shape)
                flyout <- false)
        | None -> ()

    let highlightDesktop aim =
        desktopBar |> Option.iter(fun bar ->
            if bar.Target<>aim then
                bar.Highlight aim
                let blocked = aim |> Option.exists(fun t -> t.refusal.IsSome)
                form.Cursor <- if blocked then Cursors.No else Cursors.Default
                if form.IsHandleCreated then form.Invalidate())

    let clearCaptureState() =
        dragScrollTimer.Stop()
        highlightDesktop None
        scrollDrag <- None
        pendingButton <- None
        batch <- []
        modifiedPress <- false
        completeClick <- ignore

    let cancelPointerState() =
        let cancelled =
            if drag.IsSome then
                let d = drag.Value
                current <- d.origin
                selected <- d.originSelected
                drag <- None
                hideDragImage()
                lifted <- false
                vacated <- []
                batchSlot <- None
                layoutKey <- None
                selection.clear()
                clearCaptureState()
                refresh()
                true
            elif rowDrag.IsSome then
                rowDrag <- None
                hideDragImage()
                clearCaptureState()
                refresh()
                true
            elif pendingButton.IsSome || scrollDrag.IsSome then
                clearCaptureState()
                if form.IsHandleCreated then form.Invalidate()
                true
            else false
        if drag.IsNone && rowDrag.IsNone then
            match pendingPreviews with
            | Some value -> pendingPreviews <- None; setPreviews value
            | None -> ()
        cancelled

    let press (keys:Keys) =
      if saving || closed then ()
      elif editingDesktop() then desktopBar.Value.EditKey keys |> ignore
      elif keys=saveKey then save()
      elif (desktopKey keys).IsSome then desktopBar.Value.Step((desktopKey keys).Value,selectDesktop)
      elif keys=Keys.F2 && hasDesktopBar && desktopBar.Value.ContainsFocus then desktopBar.Value.EditFocused()
      elif keys=Keys.F2 && drag.IsNone && rowDrag.IsNone then
        match selection.items (ordered()) with
        | [h] -> rename h
        | [] -> rename selected
        | _ -> ()
      elif keys=undoKey || isRedo keys then history (isRedo keys)
      elif keys=(Keys.Alt ||| Keys.Left) then moveSelection -1
      elif keys=(Keys.Alt ||| Keys.Right) then moveSelection 1
      elif not closed && (keys &&& Keys.KeyCode)=Keys.Escape then
        if not(cancelPointerState()) then
            if flyout then (flyout <- false; refresh())
            elif not((selection.items (ordered())).IsEmpty) then
                selection.clear()
                refreshSelection()
            elif stackFocus.IsSome || not openedStacks.IsEmpty then
                let start = if openedStacks.IsEmpty then None else stackStart()
                match openedStacks |> List.tryPick stackOf with
                | Some members -> setOpen members false
                | None -> openedStacks <- []
                stackFocus <- None
                layoutKey <- None
                refreshFromStack start
            elif (expandedRow()).IsSome then expand None
            else cancel()

    let showTitle() =
        titleTimer.Stop()
        match titleTab with
        | Some hwnd when not closed && form.IsHandleCreated && form.Visible ->
            let l = layout()
            (l.rows |> List.collect(fun row -> row.tabs))@l.looseTabs@l.closingTabs |> List.tryFind(fun (each,_) -> each=hwnd) |> Option.iter(fun (_,r) ->
                let tip =
                    match titleTip with
                    | Some tip -> tip
                    | None ->
                        let tip = new TabTitleTip(form.Handle)
                        titleTip <- Some tip
                        tip
                let title = if temporary.Contains hwnd then nameOf hwnd+" — "+tr Strings.GroupEditor.temporaryTab else nameOf hwnd
                tip.show(title,bodyFont,form.RectangleToScreen(Rectangle(r.X,r.Y-scroll,r.Width,r.Height)),Control.MousePosition.X))
        | _ -> ()
    /// The tab the pointer is on, if its name is cut: from tab to tab, a tip already showing
    /// moves straight to the next; otherwise it waits for the pointer to rest. None puts it away.
    let pointTitle (tab:IntPtr option) =
        if tab<>titleTab then
            let showing = titleTip |> Option.exists(fun tip -> tip.Visible)
            titleTab <- tab
            hideTitle()
            if tab.IsSome then (if showing then showTitle() else titleTimer.Start())

    /// A press at the point: the empty cell's cross, the split button and its shapes, the buttons,
    /// the row's menu button; else a tab taken in hand.
    let headerAt (row:GroupEditorRowLayout) (pt:Point) =
        row.blocks |> List.tryFind(fun block -> block.isStack && block.handle.Contains pt)

    let toggleStack (row:GroupEditorRowLayout) (block:GroupEditorBlock) keepMarks =
        let start = stackStart()
        let opening = not(isOpen block.members)
        setOpen block.members opening
        stackFocus <- if keepMarks then None else Some block.members.Head
        if not keepMarks then
            selection.clear()
            groupMarks <- Set.empty
        hovered <- None
        hoveredRow <- None
        hotButtonBounds <- None
        scrollTarget <- None
        layoutKey <- None
        if opening then
            let l = layout()
            let opened = l.rows.[row.index].blocks |> List.find(fun b -> b.members=block.members)
            let bottom = (snd (List.last opened.items)).Bottom+rowPad
            scroll <- max 0 (min (opened.bounds.Top-headerHeight-rowPad) (max scroll (bottom+pad/2-viewBody l)))
        refreshFromStack start

    let mouseDown (keys:Keys) (pt:Point) =
      if hasDesktopBar && pt.Y<headerHeight then
        desktopBar.Value.Hit pt |> Option.iter openDesktop
      elif not closed then
        let l = layout()
        let view = pt
        let pt = unscroll pt
        let take hwnd (r:Rectangle) =
            stackFocus <- None
            let ctrl = keys.HasFlag Keys.Control
            modifiedPress <- keys.HasFlag Keys.Shift || ctrl
            completeClick <- selection.beginPress(ordered(),hwnd,keys.HasFlag Keys.Shift,ctrl,hwnd)
            let marked = selection.items (ordered())
            batch <- if marked.IsEmpty && not modifiedPress then [hwnd] else marked
            refreshSelection()
            if not modifiedPress || selection.contains hwnd then
                let offset = GroupEditorPicture.dragOffset r.Size (Size(tabWidth hwnd,scale GroupEditorMetrics.tabHeight)) (Point(pt.X-r.X,pt.Y-r.Y))
                drag <- Some {hwnd=hwnd; start=pt; at=pt; aim=None; fits=true; begun=false; offset=offset
                              origin=current; originSelected=selected; stack=None}
        let takeHeader (row:GroupEditorRowLayout) (block:GroupEditorBlock) =
            let main = block.members.Head
            let r = block.bounds
            let shift,ctrl = keys.HasFlag Keys.Shift,keys.HasFlag Keys.Control
            modifiedPress <- shift || ctrl
            let capsule = block.capsule.Contains pt
            completeClick <- fun () ->
                if modifiedPress && not capsule then
                    stackFocus <- None
                    groupMarks <- Set.empty
                    selection.selectBlock(ordered(),block.members,shift,ctrl)
                else toggleStack row block modifiedPress
            batch <- block.members
            let offset = GroupEditorPicture.dragOffset r.Size (Size(min (scale 240) r.Width,scale GroupEditorMetrics.tabHeight)) (Point(pt.X-r.X,pt.Y-r.Y))
            drag <- Some {hwnd=main;start=pt;at=pt;aim=None;fits=true;begun=false;offset=offset
                          origin=current;originSelected=selected;stack=Some block}
        pendingButton <- None
        let pick hwnd r =
            let close = tabClose r
            if hovered=Some hwnd && close.Contains pt && not(List.contains hwnd current.closing) && not(sliding.ContainsKey hwnd) then
                form.Invalidate()
                pendingButton <- Some(close,fun () ->
                    hovered <- None
                    selection.clear()
                    slid (fun () -> moved (DesktopDraft.moveToClosing hwnd current) hwnd))
            else take hwnd r
        let expandedIndex = expandedRow()
        let shapes = expandedIndex |> Option.bind(fun i -> l.rows |> List.tryItem i) |> Option.map(fun row -> row.shapes) |> Option.defaultValue []
        let track = viewBody l
        // Hit the item in the displayed frame. Carry it in the final scroll coordinates
        // so a drag can finish the animation without switching to a different window.
        let movingPress =
            stackMotion |> Option.bind(fun motion ->
                if view.Y<headerHeight || view.Y>=track then None else
                let at = Point(view.X,view.Y+motion.Scroll)
                let shift (r:Rectangle) = Rectangle(r.X,r.Y+scroll-motion.Scroll,r.Width,r.Height)
                motion.Frame.rows |> List.tryPick(fun row ->
                    row.blocks |> List.tryPick(fun b ->
                        if b.isStack && (b.capsule.Contains at || (not(isOpen b.members) && b.bounds.Contains at)) then
                            let shifted = {b with capsule=shift b.capsule;items=b.items |> List.map(fun (h,r) -> h,shift r)}
                            Some(fun () -> takeHeader row shifted)
                        elif b.opened && isOpen b.members then
                            b.items |> List.tryFind(fun (_,r) -> r.Contains at)
                            |> Option.map(fun (h,r) -> fun () -> settleStack(); take h (shift r))
                        else None)))
        if movingPress.IsNone then settleStack()
        let thumb = match scrollThumb l track with Some thumb when view.Y<track && view.X>=width-pad -> Some thumb | _ -> None
        if thumb.IsSome then
            // On the thumb, the rows follow the pointer; on the track beside it, a page up or down.
            scrollTarget <- None
            if thumb.Value.Contains view then scrollDrag <- Some(view.Y,scroll)
            else
                scroll <- scroll+(if view.Y<thumb.Value.Y then -track else track)
                clampScroll l
                updateThumbnails l
                if form.IsHandleCreated then form.Invalidate()
        elif not shapes.IsEmpty then
            match shapes |> List.tryFind(fun (_,r) -> r.Contains pt) with
            | Some(shape,_) -> cut shape
            | None -> flyout <- false; refresh()
        // Below short lists the picture's original footer lies in the blank
        // area. Only the footer drawn at the bottom of the viewport is live.
        elif view.Y>=track then
            if l.save.Contains pt then save()
            elif l.cancel.Contains pt then cancel()
        elif movingPress.IsSome then movingPress.Value()
        elif l.newGroup.Contains pt then
            let targets = selection.items (ordered())
            if not targets.IsEmpty && not(isWholeExistingRow targets) then pendingButton <- Some(l.newGroup,fun () -> newGroupNear targets)
        else
            match l.rows |> List.tryFind(fun row -> (row.band.Contains pt || row.picture.Contains pt)) with
            | Some row ->
                if row.toggle.Contains pt then
                    form.Invalidate()
                    pendingButton <- Some(row.toggle,fun () -> expand (if row.expanded then None else Some row.index))
                elif hoveredRow=Some row.index && (rowClose row).Contains pt then
                    form.Invalidate()
                    pendingButton <- Some(rowClose row,fun () ->
                        hoveredRow <- None
                        selection.clear()
                        mergeRow row.index CloseAll)
                elif (headerAt row pt).IsSome then takeHeader row (headerAt row pt).Value
                elif row.splitButton |> Option.exists(fun r -> r.Contains pt) then
                    flyout <- true
                    refresh()
                else
                    match row.tabs |> List.tryFind(fun (_,r) -> r.Contains pt) with
                    | Some(hwnd,r) ->
                        // Selected on release, not here: pressed to drag, the tab would show in
                        // place of the panes it is about to be dropped on.
                        pick hwnd r
                    | None ->
                        // The band's empty room takes the whole row in hand. Tabs still on their way
                        // are out of the picture the band is cut from, so they are put back first.
                        if not(row.expanded && row.picture.Contains pt) then
                            if not sliding.IsEmpty then
                                sliding <- Map.empty
                                refresh()
                            completeClick <- fun () ->
                                stackFocus <- None
                                let tabs = (groups()).[row.index].tabs
                                let shift,ctrl = keys.HasFlag Keys.Shift,keys.HasFlag Keys.Control
                                let toggle = not shift && groupMarks.Contains (List.head tabs)
                                selection.selectBlock(ordered(),tabs,shift,ctrl || toggle)
                                groupMarks <- if shift then set (selection.items (ordered())) else Set.union groupMarks (set tabs)
                                refreshSelection()
                            rowDrag <- Some {index=row.index; start=pt; at=pt; offset=Point(pt.X-row.band.X,pt.Y-row.band.Y); aim=None; begun=false}
                        else
                            row.cells |> List.tryFind(fun (_,_,r) -> r.Contains pt) |> Option.iter(fun (path,pane,r) ->
                                match pane with
                                | Empty when (cellCrossRect r).Contains pt ->
                                    slid (fun () -> edit row.index (GroupDraft.forWindow selected >> GroupDraft.removeCell path))
                                | _ ->
                                    cellFocus <- Some path
                                    refresh())
            | None ->
                match l.looseTabs@l.closingTabs |> List.tryFind(fun (_,r) -> r.Contains pt) with
                | Some(hwnd,r) -> pick hwnd r
                | None -> stackFocus <- None; selection.clear(); refreshSelection()

    /// Whether the point (as seen, and as the picture has it) is off the rows: on the title, the
    /// footer or out of the popup, where a tab in hand is aimed at nothing.
    let offRows (l:GroupEditorLayout) (view:Point) (pt:Point) =
        ignore pt
        view.X<0 || view.X>=width || view.Y<headerHeight || view.Y>=viewBody l

    /// The thumb in hand: the rows follow the pointer along the track.
    let thumbMove (view:Point) (fromY:int) (fromScroll:int) =
        let l = layout()
        let track = viewBody l
        let thumbHeight = scrollThumb l track |> Option.map(fun r -> r.Height) |> Option.defaultValue track
        if track>thumbHeight then
            scrollTarget <- None
            scroll <- fromScroll+int(int64 (view.Y-fromY)*int64 (l.body-track)/int64 (max 1 (track-headerHeight-thumbHeight)))
            clampScroll l
            updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()

    let desktopAt view =
        desktopBar |> Option.bind(fun bar -> bar.Hit view) |> Option.filter pages.others.ContainsKey

    let rowAim (l:GroupEditorLayout) (view:Point) (pt:Point) index =
        if view.Y<headerHeight then
            desktopAt view |> Option.map(fun id ->
                IntoDesktop {desktopId=id;refusal=rowRefusal current.groups.[index]})
        elif offRows l view pt then None
        else
            match l.rows |> List.tryFind(fun row -> (row.band.Contains pt || row.picture.Contains pt)) with
            | Some row when row.index<>index -> Some(IntoRow row.index)
            | Some _ -> None
            | None when l.loose.Contains pt && ((groups()).[index].tabs |> List.forall temporary.Contains) -> Some UngroupAll
            | None -> if l.closing.Contains pt then Some CloseAll else None
    let rowMove (view:Point) (pt:Point) (d:GroupEditorRowDrag) =
        let threshold = SystemInformation.DragSize
        let begun = d.begun || abs(pt.X-d.start.X)>threshold.Width/2 || abs(pt.Y-d.start.Y)>threshold.Height/2
        if begun then
            let l = layout()
            let aim = rowAim l view pt d.index
            highlightDesktop (match aim with Some(IntoDesktop target) -> Some target | _ -> None)
            rowDrag <- Some {d with at=pt; aim=aim; begun=true}
            if nearDesktopBar view then showGroupImage view current.groups.[d.index].tabs
            if not d.begun then updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()

    let batchAim l view pt hwnd =
        if offRows l view pt then None else
        match aimAt l pt hwnd with
        | Some(StackSlot _ as aim) -> Some aim
        | Some(StripSlot(row,_)) ->
            let rest = l.rows.[row].tabs |> List.filter(fun (h,_) -> not(List.contains h batch))
            Some(StripSlot(row,slotAt rest pt hwnd))
        | Some NewGroupRow -> Some NewGroupRow
        | Some LooseRow when batch |> List.forall temporary.Contains -> Some LooseRow
        | Some CloseRow -> Some CloseRow
        | _ -> None

    /// Reuse untouched bands while the slot moves. A wrap, disappearing row or changed footer
    /// needs a fresh picture because the rows below it may now be at different heights.
    let refreshDrag (old:GroupEditorLayout) (moving:Map<IntPtr,Rectangle>) (d:GroupEditorDrag) =
        let l = layout()
        let carried h = h=d.hwnd || List.contains h batch
        let outside (layout:GroupEditorLayout) =
            layout.looseTabs @ layout.closingTabs |> List.exists(fun (h,_) -> carried h || moving.ContainsKey h)
        if isNull bitmap || morph.IsSome || l.height<>old.height || l.body<>old.body ||
           l.vacated<>old.vacated || l.looseTabs<>old.looseTabs || l.closingTabs<>old.closingTabs ||
           outside l || l.rows.Length<>old.rows.Length ||
           not (List.forall2 (fun (a:GroupEditorRowLayout) (b:GroupEditorRowLayout) -> a.band=b.band && a.picture=b.picture) l.rows old.rows) then
            refresh()
        else
            let changed =
                List.zip old.rows l.rows |> List.choose(fun (prior,row) ->
                    if row<>prior || row.blocks |> List.exists(fun b -> b.members |> List.exists carried) ||
                       row.tabs |> List.exists(fun (h,_) -> carried h || moving.ContainsKey h || sliding.ContainsKey h)
                    then Some row else None)
            if previews || expandedKey.IsSome then updateThumbnails l
            drawPicture bitmap (Some changed)
            if form.IsHandleCreated then form.Invalidate()

    /// Only a pane target changes the crop of a live thumbnail. Other targets draw over the rows.
    let refreshAim previous next =
        let pane = function Some(CellMiddle _ | CellEdge _) -> true | _ -> false
        if pane previous || pane next then updateThumbnails (layout())
        if form.IsHandleCreated then form.Invalidate()

    let tabMove (view:Point) (pt:Point) =
        match drag with
        | Some d ->
            let threshold = SystemInformation.DragSize
            let begun = d.begun || abs(pt.X-d.start.X)>threshold.Width/2 || abs(pt.Y-d.start.Y)>threshold.Height/2
            if begun then settleStack()
            let moving = sliding
            if begun && (previews || (groups() |> List.exists(fun row -> row.stackState.automatic stackMode)) ||
                         (layout()).rows |> List.exists(fun r -> not r.blocks.IsEmpty)) then
                // Keep every target in place until release, including a group about to grow
                // from half a line to a full line or form its first automatic stack.
                let l = layout()
                let aim,fits =
                    if batch.Length>1 then batchAim l view pt d.hwnd,true
                    elif offRows l view pt then None,true
                    else
                        match aimAt l pt d.hwnd with
                        | Some(StackSlot _ as aim) -> Some aim,true
                        | Some aim ->
                            match dropped d.hwnd aim current with
                            | Some(next,Some at) -> Some aim,fitsIn at next.groups.[at]
                            | Some(_,None) -> Some aim,true
                            | None -> None,true
                        | None -> None,true
                drag <- Some {d with at=pt; aim=aim; fits=fits; begun=true}
                if not d.begun then refreshDrag l moving d
                elif aim<>d.aim || fits<>d.fits then refreshAim d.aim aim
            elif begun && batch.Length>1 then
                let l = layout()
                let aim = batchAim l view pt d.hwnd
                drag <- Some {d with at=pt; begun=true; aim=aim}
                if not d.begun || aim<>d.aim then
                    let before = tabLooks l
                    batchSlot <- match aim with Some(StripSlot(row,slot)) -> Some(row,slot) | _ -> None
                    layoutKey <- None
                    slide false before
                    refreshDrag l moving d
            elif begun then
                let l = layout()
                let before = tabLooks l
                // Carried off the rows, the tab goes back to where it was taken from, as if it had
                // not moved.
                let off = offRows l view pt
                let restored = off && (current<>d.origin || selected<>d.originSelected)
                if restored then
                    vacated <- []
                    current <- d.origin
                    selected <- d.originSelected
                    reselect()
                // A row the move empties keeps its band, and what group it was, while the drag lasts.
                let leaving (source:DraftPlace) (move:unit -> unit) =
                    let rows = (groups()).Length
                    let was = match source with InGroup at -> Some (groups()).[at] | _ -> None
                    move()
                    match source,was with
                    | InGroup at,Some g when (groups()).Length<rows ->
                        vacated <- (vacated |> List.map(fun (p,h,g) -> (if p>at then p-1 else p),h,g))@[at,l.rows.[at].band.Height,g] |> List.sortBy(fun (p,_,_) -> p)
                    | _ -> ()
                // The tab carried back onto the band its row left: the group is back as it was, with
                // it, where it was, which undoes the drag.
                let putBack (slot:int) =
                    vacated |> List.tryItem slot |> Option.iter(fun (_,_,g) ->
                        leaving (DesktopDraft.find d.hwnd current) (fun () -> moved (DesktopDraft.moveToLoose d.hwnd current) d.hwnd)
                        vacated |> List.tryFindIndex(fun (_,_,each) -> each=g) |> Option.iter(fun i ->
                            let p,_,_ = vacated.[i]
                            vacated <- vacated |> List.indexed |> List.filter(fun (j,_) -> j<>i) |> List.map snd
                            let back = {g with tabs=[d.hwnd]; panes=None; focused=[]}
                            current <- {current with groups=(List.take p current.groups)@[back]@(List.skip p current.groups)
                                                     loose=current.loose |> List.filter((<>) d.hwnd); closing=current.closing |> List.filter((<>) d.hwnd)}
                            reselect()))
                // Aimed only where the drop would change something: a tab over its own cell is not.
                let aim,fits =
                    match (if off then None else aimAt l pt d.hwnd) with
                    // Keep the bin lit after the live move has already put the tab in it.
                    | Some CloseRow when DesktopDraft.find d.hwnd d.origin<>Closing -> Some CloseRow,true
                    | Some aim ->
                        match dropped d.hwnd aim current with
                        | Some(next,Some at) -> Some aim,fitsIn at next.groups.[at]
                        | Some(_,None) -> Some aim,true
                        | None -> None,true
                    | None -> None,true
                // Among tabs the tab moves as the pointer does, the others making room, as a tab
                // dragged along the strip does: within its own row, into another row's tabs, or
                // among the loose windows; nothing is left to drop then. A new group waits for
                // the drop, as the band would move under the pointer.
                let aim,reordered =
                    match aim,DesktopDraft.find d.hwnd current with
                    | Some(StripSlot(row,slot)),InGroup at when at=row ->
                        let g = current.groups.[row]
                        // From the row as it was when the tab was taken, while only this tab has
                        // moved in it: a pane's tab carried away from the other panes' leaves its
                        // pane, and carried back among them, is in it again.
                        let basis =
                            d.origin.groups |> List.tryFind(fun og -> og.group.IsSome && og.group=g.group && List.sort og.tabs=List.sort g.tabs)
                            |> Option.defaultValue g
                        let next = GroupDraft.moveTab d.hwnd slot basis
                        if next<>g then edit row (fun _ -> next)
                        None,next<>g
                    | Some(StripSlot(row,slot)),source when row<(groups()).Length && source<>InGroup row ->
                        leaving source (fun () -> moved (DesktopDraft.moveToGroup d.hwnd row (Some slot) current) d.hwnd)
                        None,true
                    | Some CloseRow,source when source<>Closing ->
                        leaving source (fun () -> moved (DesktopDraft.moveToClosing d.hwnd current) d.hwnd)
                        Some CloseRow,true
                    | Some(VacatedRow slot),_ ->
                        putBack slot
                        None,true
                    | _ -> aim,false
                // Over the expanded row's content the tab is out of its strip, which closes up;
                // back over the strip it stands in its place again.
                let over = not off && l.rows |> List.exists(fun row -> row.expanded && row.picture.Contains pt)
                let moved = over<>lifted
                lifted <- over
                drag <- Some {d with at=pt; aim=aim; fits=fits; begun=true}
                if reordered || restored || moved then slide false before
                if not d.begun || reordered || restored || moved then refreshDrag l moving d
                elif aim<>d.aim || fits<>d.fits then refreshAim d.aim aim
        | None ->
            let l = layout()
            let overTabRect = (l.rows |> List.collect(fun row -> row.tabs))@l.looseTabs@l.closingTabs |> List.tryFind(fun (h,r) -> editing<>Some h && r.Contains pt)
            let overStack = l.rows |> List.tryPick(fun row -> headerAt row pt |> Option.map(fun b -> b.members.Head))
            let overTab = if overStack.IsSome then None else overTabRect |> Option.map fst
            pointTitle (overTabRect |> Option.filter(fun (hwnd,r) ->
                let prefix = l.rows |> List.tryPick(fun row -> row.blocks |> List.tryFind(fun b -> b.bounds=r))
                let width = prefix |> Option.map(fun b -> b.capsule.Width) |> Option.defaultValue 0
                temporary.Contains hwnd || nameCut hwnd (Rectangle(r.X+width,r.Y,r.Width-width,r.Height))) |> Option.map fst)
            let overRow =
                if overTab.IsSome || overStack.IsSome then None
                else l.rows |> List.tryFind(fun row -> row.band.Contains pt && not(row.picture.Contains pt)) |> Option.map(fun row -> row.index)
            let overButtonBounds =
                match overTabRect,overRow with
                | Some(h,r),_ when overStack.IsNone && not(List.contains h current.closing) -> Some(tabClose r)
                | _,Some i ->
                    let row = l.rows.[i]
                    Some(if row.toggle.Contains pt then row.toggle else rowClose row)
                | _ -> None
                |> Option.filter(fun r -> r.Contains pt)
            let overEmpty =
                l.rows |> List.filter(fun row -> row.expanded) |> List.collect(fun row -> row.cells)
                |> List.tryFind(fun (_,pane,r) -> pane=Empty && r.Contains pt) |> Option.map(fun (path,_,_) -> path)
            let overButton = l.rows |> List.tryPick(fun row -> row.splitButton |> Option.filter(fun r -> r.Contains pt) |> Option.map(fun _ -> row.index))
            let overAction =
                if view.Y<viewBody l then None
                elif l.save.Contains pt then Some true
                elif l.cancel.Contains pt then Some false
                else None
            if overStack<>hoveredStack || overButtonBounds<>hotButtonBounds || overRow<>hoveredRow || overTab<>hovered || overEmpty<>hoveredCell || overButton<>hoveredButton || overAction<>hoveredAction then
                hoveredStack <- overStack
                hotButtonBounds <- overButtonBounds
                hoveredRow <- overRow
                hovered <- overTab
                hoveredCell <- overEmpty
                hoveredButton <- overButton
                hoveredAction <- overAction
                if form.IsHandleCreated then form.Invalidate()

    let tabDesktop (view:Point) (d:GroupEditorDrag) =
        if not d.begun || view.Y>=headerHeight then None else
        desktopAt view |> Option.map(fun id ->
            let target reason = {desktopId=id;refusal=reason}
            if batch=[d.hwnd] && d.stack.IsNone then
                let allowed = (EditorPages.tabSource pages d.hwnd d.origin).IsSome
                target (if allowed then None else Some(unavailable batch)),None
            else
                // A selected group can also be picked up by one of its tabs.
                match wholeRow d.origin batch with
                | Some i -> target (rowRefusal d.origin.groups.[i]),Some i
                | None -> target (Some(tr Strings.GroupEditor.desktopHint)),None)

    let dragMove (view:Point) (pt:Point) =
        match rowDrag with
        | Some d -> rowMove view pt d
        | None ->
            // Move the floating title before doing layout for the next slot.
            let carrying = drag |> Option.exists(fun d -> d.begun)
            if carrying then showDragImage view drag.Value
            tabMove view pt
            match drag with
            | Some d when d.begun -> highlightDesktop (tabDesktop view d |> Option.map fst)
            | _ -> ()
            if not carrying then
                match drag with
                | Some d when d.begun -> showDragImage view d
                | _ -> ()

    let mouseMove (pt:Point) =
      if not closed then
        pointer <- pt
        match scrollDrag with
        | Some(fromY,fromScroll) -> thumbMove pt fromY fromScroll
        | None ->
            dragMove pt (unscroll pt)
            if drag.IsSome || rowDrag.IsSome then dragScrollTimer.Start()

    let tabUp (view:Point) (pt:Point) =
        match drag with
        | Some d ->
            let prior = d.origin,expandedKey,d.originSelected,cellFocus,names,openedStacks,pages
            let previousFocus = cellFocus
            let looks = if d.begun then tabsNow() else []
            let batchDrop =
                if not d.begun || batch.Length<2 then None
                elif pt=d.at then d.aim
                else batchAim (layout()) view pt d.hwnd
            drag <- None
            batchSlot <- None
            if d.begun then layoutKey <- None
            lifted <- false
            if d.begun && hasDesktopBar && view.Y<headerHeight then
                // A final mouse-up can skip the last move event. Discard any live
                // rearrangement in the rows before deciding which tab to transfer.
                current <- d.origin
                selected <- d.originSelected
                match tabDesktop view d with
                | Some(target,Some i) when target.refusal.IsNone ->
                    EditorPages.transfer i target.desktopId d.origin pages |> acceptTransfer
                | Some(target,None) when target.refusal.IsNone ->
                    EditorPages.transferTab before d.hwnd target.desktopId d.origin pages |> acceptTransfer
                | _ -> ()
            elif d.begun && batch.Length>1 then
                match batchDrop with
                | Some(StackSlot(row,slot,_)) ->
                    let next = EditorStackOrder.move stacksOf batch row slot current
                    if next<>current then
                        moved next d.hwnd
                        match slot with AmongMembers _ -> reveal d.hwnd | _ -> ()
                | Some(StripSlot(row,slot)) ->
                    moved (EditorStackOrder.move stacksOf batch row (BetweenBlocks slot) current) d.hwnd
                | Some NewGroupRow ->
                    let next = EditorStackOrder.newGroup stacksOf batch current
                    match DesktopDraft.find d.hwnd next with
                    | InGroup at -> moved {next with groups=List.removeAt at next.groups @ [next.groups.[at]]} d.hwnd
                    | _ -> ()
                | Some LooseRow -> moved (List.fold(fun d h -> DesktopDraft.moveToLoose h d) current batch) d.hwnd
                | Some CloseRow -> moved (List.fold(fun d h -> DesktopDraft.moveToClosing h d) current batch) d.hwnd
                | _ -> ()
            elif d.begun then
                let l = layout()
                match (if offRows l view pt then None else aimAt l pt d.hwnd) with
                | Some aim ->
                    match dropped d.hwnd aim current with
                    | Some(next,at) when (match at with Some at -> fitsIn at next.groups.[at] | None -> true) ->
                        moved next d.hwnd
                        match aim with StackSlot(_,AmongMembers _,_) -> reveal d.hwnd | _ -> ()
                        // A window put in a pane of the expanded row shows its split.
                        (match at,expandedRow() with
                         | Some at,Some index when at=index && GroupDraft.inPane d.hwnd next.groups.[at] -> selected <- d.hwnd
                         | _ -> ())
                        cellFocus <- None
                    | _ -> ()
                | None -> ()
            elif d.stack.IsSome then
                if d.stack.Value.handle.Contains pt then completeClick()
            elif modifiedPress then completeClick()
            // Wait for release so a drag can still carry the whole selection.
            elif selection.contains d.hwnd && not(groupMarks.Contains d.hwnd) then
                selection.selectBlock(ordered(),[d.hwnd],false,true)
            else
                groupMarks <- Set.empty
                selection.selectBlock(ordered(),[d.hwnd],false,false)
                match DesktopDraft.find d.hwnd current,expandedRow() with
                | InGroup index,Some row when index=row ->
                    selected <- d.hwnd
                    cellFocus <- None
                | _ -> ()
            if d.begun then
                remember prior
                stackFocus <- d.stack |> Option.bind(fun b -> stackOf b.members.Head) |> Option.map List.head
                selection.clear()
            vacated <- []
            let toBin = d.begun && current.closing.Length>d.origin.closing.Length
            // A live drop already has a slot in the bin. Start at the carried title on release.
            let start =
                if toBin then
                    let carried = Rectangle(pt.X-d.offset.X,pt.Y-d.offset.Y,tabWidth d.hwnd,scale GroupEditorMetrics.tabHeight)
                    looks |> List.map(fun (h,look) -> h,if h=d.hwnd then {look with rect=carried} else look)
                else looks
            if d.begun then
                slide toBin start
                refresh()
            elif selected<>d.originSelected || cellFocus<>previousFocus then
                // Switching the active tab changes the pane contents but leaves row bounds fixed.
                if isNull bitmap || morph.IsSome || not sliding.IsEmpty then refresh()
                else
                    drawPicture bitmap (Some((layout()).rows |> List.filter(fun row -> row.expanded)))
                    updateThumbnails (layout())
                    refreshSelection()
            else refreshSelection()
        | None -> ()

    let mouseUp (pt:Point) =
      if not closed then
        dragScrollTimer.Stop()
        scrollDrag <- None
        hideDragImage()
        let view = pt
        let pt = unscroll pt
        highlightDesktop None
        match rowDrag with
        | Some d ->
            rowDrag <- None
            (match rowAim (layout()) view pt d.index with
             | Some aim when d.begun -> mergeRow d.index aim
             | _ when not d.begun -> completeClick()
             | _ ->
                 updateThumbnails (layout())
                 if form.IsHandleCreated then form.Invalidate())
        | None ->
            match pendingButton with
            | Some(bounds,action) ->
                pendingButton <- None
                if bounds.Contains pt then action() else form.Invalidate()
            | None -> tabUp view pt
        batch <- []
        modifiedPress <- false
        completeClick <- ignore
        match pendingPreviews with
        | Some value -> pendingPreviews <- None; setPreviews value
        | None -> ()

    /// Tabs have their own menu. The empty space in a row opens the group menu.
    let menuAt (view:Point) =
      if not closed then
        settleStack()
        let l = layout()
        let pt = unscroll view
        let header = l.rows |> List.tryPick(fun row -> headerAt row pt |> Option.map(fun b -> row.index,b))
        let onTab = (l.rows |> List.collect(fun row -> row.tabs))@l.looseTabs@l.closingTabs |> List.tryFind(fun (_,r) -> r.Contains pt) |> Option.map fst
        match header,onTab with
        | Some(i,b),_ -> showStackMenu i b.members view
        | _,Some hwnd when DesktopDraft.find hwnd current<>Nowhere -> showMenu (tabMenuItems hwnd) view
        | _,Some _ -> ()
        | None,None ->
            l.rows |> List.tryFind(fun row -> row.band.Contains pt && not(row.picture.Contains pt))
            |> Option.iter(fun row -> rowMenu row.index view)

    /// A button pressed, then released, at a point of the popup. The left click that closed a
    /// menu from outside closes it and nothing more: the rows fill the popup, so it lands on
    /// them, and would otherwise take a tab in hand. A right click goes on to open the menu of
    /// what it is on, so one menu follows another without a click in between.
    let doubleClick pt =
        let pt = unscroll pt
        if (layout()).rows |> List.exists(fun row -> (headerAt row pt).IsSome) then false
        else
            match tabRects() |> List.tryFind(fun (_,r) -> r.Contains pt) with
            | Some(h,_) -> rename h; true
            | None -> false
    let buttonDown (button:MouseButtons) (pt:Point) =
        // A click puts the title away until the pointer moves on.
        pointTitle None
        if (DateTime.UtcNow-menuClosedAt).TotalMilliseconds<500.0 then
            menuClosedAt <- DateTime.MinValue
            if button=MouseButtons.Right then menuAt pt else closingClick <- true
        elif button=MouseButtons.Left then mouseDown Control.ModifierKeys pt
        elif button=MouseButtons.Right then menuAt pt
    let buttonUp (button:MouseButtons) (pt:Point) =
        if closingClick then closingClick <- false
        elif button=MouseButtons.Left then mouseUp pt

    /// Scrolling moves the picture and the thumbnails together, without drawing the picture again;
    /// the wheel eases the rows to where it sends them rather than jumping them there.
    let scrollFrame() =
        match scrollTarget with
        | Some target ->
            let l = layout()
            let step = target-scroll
            scroll <- if abs step<=1 then target else scroll+(if step>0 then (step*2+5)/6 else -((-step)*2+5)/6)
            if scroll=target then
                scrollTarget <- None
                scrollTimer.Stop()
            updateThumbnails l
            if form.IsHandleCreated then form.Invalidate()
        | None -> scrollTimer.Stop()
    let wheel (delta:int) =
        settleStack()
        let l = layout()
        if l.body>viewBody l then
            // The tabs scroll away under the pointer: the title shown is put away.
            hideTitle()
            let from = defaultArg scrollTarget scroll
            scrollTarget <- Some(max 0 (min (l.body-viewBody l) (from-int(float delta/120.0*float(scale 48)))))
            scrollTimer.Start()
            scrollFrame()

    do
        onKey <- press
        form.MouseDown.Add(fun e ->
            desktopBar |> Option.iter(fun bar -> bar.CancelEdit())
            finishName true
            if not(e.Button=MouseButtons.Left && e.Clicks=2 && doubleClick e.Location) then
                buttonDown e.Button e.Location)
        form.MouseMove.Add(fun e -> mouseMove e.Location)
        form.MouseUp.Add(fun e -> buttonUp e.Button e.Location)
        let hasCaptureState() = drag.IsSome || rowDrag.IsSome || pendingButton.IsSome || scrollDrag.IsSome
        form.MouseCaptureChanged.Add(fun _ ->
            if hasCaptureState() && not form.Capture then
                form.BeginInvoke(Action(fun () ->
                    if not closed && hasCaptureState() && not form.Capture then cancelPointerState() |> ignore)) |> ignore)
        form.MouseWheel.Add(fun e ->
            match desktopBar with
            | Some bar when bar.Bounds.Contains e.Location ->
                match e with :? HandledMouseEventArgs as handled -> handled.Handled <- true | _ -> ()
                // The pointer may not move again before release. Retarget the drag now.
                if not closed && not saving && bar.ScrollWheel e.Delta && (drag.IsSome || rowDrag.IsSome) then
                    mouseMove e.Location
            | _ ->
                finishName true
                wheel e.Delta)
        form.MouseLeave.Add(fun _ ->
            pointTitle None
            if hoveredStack.IsSome || hoveredRow.IsSome || hovered.IsSome || hoveredCell.IsSome || hoveredButton.IsSome || hoveredAction.IsSome then
                hoveredStack <- None
                hotButtonBounds <- None; hoveredRow <- None; hovered <- None; hoveredCell <- None; hoveredButton <- None; hoveredAction <- None; form.Invalidate())
        titleTimer.Tick.Add(fun _ -> showTitle())
        dragScrollTimer.Tick.Add(fun _ ->
            if closed || not ((drag |> Option.exists(fun d -> d.begun)) || (rowDrag |> Option.exists(fun d -> d.begun))) then
                dragScrollTimer.Stop()
                if drag.IsNone && rowDrag.IsNone then
                    match pendingPreviews with
                    | Some value -> pendingPreviews <- None; setPreviews value
                    | None -> ()
            else
                let l = layout()
                let body = viewBody l
                let step =
                    if pointer.X<0 || pointer.X>=width || pointer.Y<headerHeight || pointer.Y>=body then 0
                    elif pointer.Y<headerHeight+scale 24 then -scale 12
                    elif pointer.Y>body-scale 24 then scale 12
                    else 0
                if step<>0 then
                    let was = scroll
                    scroll <- scroll+step
                    clampScroll l
                    if scroll<>was then
                        dragMove pointer (unscroll pointer)
                        updateThumbnails (layout())
                        form.Invalidate())
        // The frames of a slide; the last one leaves the tabs in place until the next picture.
        scrollTimer.Tick.Add(fun _ -> if closed then scrollTimer.Stop() else scrollFrame())
        slideTimer.Tick.Add(fun _ ->
            if closed then slideTimer.Stop()
            elif stackMotion.IsSome then
                let elapsed = (DateTime.UtcNow-slideStart).TotalMilliseconds
                if not form.Visible || not (stackMotion.Value.Advance elapsed) then stopStackMotion()
                updateThumbnails (layout())
                form.Invalidate()
            elif slideDone() then
                // The picture leaves the tabs on their way, and their marks, out: drawn again
                // once they are in place, so the marks show without waiting for the next change.
                slideTimer.Stop()
                refresh()
            elif form.IsHandleCreated then form.Invalidate())
        morphTimer.Tick.Add(fun _ -> if closed then morphTimer.Stop() else morphFrame())
        // The title bar's close button leaves everything as it was, as Esc does.
        form.FormClosing.Add(fun e -> if not closed then (e.Cancel <- true; cancel()))

    member _.Size = let l = layout() in Size(width,viewHeight l)
    /// Where the popup stands on the screen, once shown.
    member _.Bounds = form.Bounds
    member _.Handle = form.Handle
    /// The draft as edited so far.
    member _.Draft = current
    member _.DesktopTabs = desktopBar |> Option.map(fun bar -> bar.Tabs) |> Option.defaultValue []
    member _.DesktopMenu id = desktopActions id
    member _.DesktopMoves = pages.moves
    member _.ActiveDesktop = pages.active
    member _.SystemDesktop = systemDesktop
    member _.SystemDesktopChanged = systemDesktopChanged.Publish
    member _.RecheckDesktop = recheckDesktop.Publish
    member _.SlideRefreshRequested = slideRefreshRequested.Publish
    /// Follow an external desktop change without sending another switch request.
    member _.ObserveDesktop(id:Guid) =
        // EditorPin sends its first observation only after confirming the view pin.
        if id<>Guid.Empty then pinnedEditor <- true
        if hasDesktopBar && not closed && id<>Guid.Empty then
            if saving || switching then observedDesktop <- Some id
            else followDesktop id
            refreshBackground()
    member _.SwitchingDesktop = switching || saving
    member _.Previews = previews
    member _.SetPreviews(value) = setPreviews value
    member _.PreviewChanged = previewChanged.Publish
    member _.PreviewCount = previewThumbs.Count
    member _.Selected = selected
    member _.MarkedTabs = selection.items (ordered())
    /// The row expanded, if one is.
    member _.Expanded = expandedRow()
    member _.Layout = layout()
    /// The picture as it would be drawn now, at its whole height; the caller disposes it.
    member _.Render() =
        let image = render()
        use g = Graphics.FromImage(image)
        drawSelection g (layout())
        image
    /// The picture with what the pointer adds over it: the tab or the button under it lit.
    member _.RenderHovered() =
        let image = render()
        use g = Graphics.FromImage(image)
        hoverOverlay g (layout())
        drawSelection g (layout())
        image
    /// The popup as its window shows it, scrolled, with the footer at the foot of the image and
    /// what the pointer or a drag adds, painted into the image.
    member _.Paint(image:Bitmap) =
        if isNull bitmap then bitmap <- render()
        use g = Graphics.FromImage(image)
        paint g image.Height
    /// The rows scrolled down by so much, within what they can.
    member _.ScrollTo(y:int) =
        scrollTarget <- None
        scroll <- y
        clampScroll (layout())
        updateThumbnails (layout())
        if form.IsHandleCreated then form.Invalidate()
    /// The window sized, as by the user.
    member _.Resize(size:Size) = resized size
    /// A key pressed in the popup, as pressing it would.
    member _.Press(keys:Keys) = press keys
    /// The pointer, as the mouse would: pressed, moved and released at points of the popup.
    /// The window taken out of its group, as the tab's menu does.
    member _.TakeOut(hwnd:IntPtr) = newGroupNear [hwnd]
    /// The items of a row's menu, as its button opens it.
    member _.RowMenu(index:int) = (rowMenuItems index).list
    /// The items of a tab's menu, as a right click opens it.
    member _.TabMenu(hwnd:IntPtr) = (tabMenuItems hwnd).list
    /// The tabs on their way to their places after the last change, by where each was.
    member _.Sliding = sliding
    member _.SlideDuration = slideDuration()
    /// Whether a row or stack is still growing or folding.
    member _.Morphing = morph.IsSome || stackMotion.IsSome
    member _.MouseDown(pt:Point,?keys:Keys) = mouseDown (defaultArg keys Keys.None) pt
    member _.MouseMove(pt:Point) = mouseMove pt
    /// The caption after the title.
    member _.Summary = summary()
    /// The tab whose full name a tip shows or waits to show, as the pointer rests on it.
    member _.TitleTipFor = titleTab
    member _.TitleTipShown = titleTip |> Option.exists(fun tip -> tip.Visible)
    /// The tip shown now, as it would be once the pointer has rested.
    member _.ShowTitleTip() = showTitle()
    member _.MouseUp(pt:Point) = mouseUp pt
    /// A button pressed or released at a point of the popup, as the form sees it: a right press
    /// opens the menu there, and the click that closed a menu does nothing more.
    member _.ButtonDown(button:MouseButtons,pt:Point) = buttonDown button pt
    member _.ButtonUp(button:MouseButtons,pt:Point) = buttonUp button pt
    member _.MenuOpen = menu |> Option.exists(fun each -> not each.IsDisposed && each.Visible)
    /// The menu closed as a click outside it closes it, before that click reaches the popup.
    member _.DismissMenu() = menu |> Option.iter(fun each -> each.Close(ToolStripDropDownCloseReason.AppClicked))
    /// What is in hand, while something is.
    member _.Drag = drag
    member _.FlyoutOpen = flyout
    /// The plan Save would apply now.
    member _.Plan = DesktopPlan.make before (EditorPages.combine current pages)
    member _.Save() = save()
    member _.Close() = cancel()
    member _.IsClosed = closed
    /// Closed, by Save or not.
    member _.Ended = ended.Publish
    /// Resolve pending launches before applying the saved draft.
    member _.Saved = saved.Publish
    member _.SaveTemplate = template.Publish
    member _.DoubleClick pt = doubleClick pt |> ignore
    member _.NameBox = nameBox
    member _.FinishName commit = finishName commit
    /// Icons arrive after the first paint. The popup may already have been dismissed.
    member _.SetLoadedIcons(icons:(IntPtr * Image) list) =
        for hwnd,image in icons do
            if closed then image.Dispose()
            else
                loadedIcons.TryFind hwnd |> Option.iter(fun previous -> previous.Dispose())
                loadedIcons <- loadedIcons.Add(hwnd,image)
        if not closed && not icons.IsEmpty then
            desktopBar |> Option.iter(fun bar ->
                bar.InvalidateIcons()
                positionPreviewSwitch())
            let old = bitmap
            bitmap <- render()
            if not(isNull old) then old.Dispose()
            form.Invalidate()

    member _.ActivateEditor() =
        if not closed then
            // Native hiding can leave WinForms' Visible property out of sync.
            form.Show()
            let window = OS().windowFromHwnd(form.Handle)
            if not window.isVisible then window.showNoActivate()
            window.setForegroundOrRestore(true)
            form.Activate()

    member this.Show() =
        let l = layout()
        place l
        bitmap <- render()
        form.Show()
        form.Update()
        this.ActivateEditor()
        refresh()
        expandedRow() |> Option.iter showRow
