namespace Bemo
open System
open System.Collections
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Reflection
open System.IO
open System.Windows.Forms
open Bemo.Win32.Forms

type ITabStripMonitor =
    abstract member tabClick : (MouseButton * Tab * TabPart * MouseAction * Pt * Keys) -> unit
    abstract member tabActivate : (Tab) -> unit
    abstract member tabClose : Tab -> unit
    abstract member tabMoved : Tab * int -> unit
    abstract member windowMsg : Win32Message -> unit

type private CaptionDrag = {
    pressedTab: Tab
    start: Pt
    origin: Pt
    stripOrigin: Pt
    frame: Rect
    mutable last: Pt option }

type private StripTipTarget = TabTitle of Tab | AddTabHint

/// Keep only the surviving slots. The closed window and its icon may already be gone.
type private CloseMotion = {
    order: Tab list
    dock: TabDock
    width: int
    spans: (int * int) array
    removed: int
    scroll: int
} with
    member this.frame progress (strip:TabStripSprite<Tab>) (column:StackColumn option) =
        let between a b = a + int(Math.Round(progress * float(b-a)))
        if strip.isVertical then
            // A zero-row reveal holds just the shrinking gap, with no hit target.
            let gap = RevealRows(this.removed,0,between strip.rowStep 0)
            let frame = {strip with columnReveal=Some gap}
            let height = frame.columnContentHeight + (if frame.reserveAddButton then frame.rowStep else 0)
            let size = column |> Option.map(fun room -> (room.bounds height).size) |> Option.defaultValue strip.size
            let frame = {frame with size=size}
            {frame with scrollOffset=min frame.scrollMaximum (between this.scroll strip.scrollOffset)}
        else
            let spans =
                this.order |> List.mapi(fun i tab ->
                    let left,right = this.spans.[i]
                    let target = strip.tabBounds tab
                    between left target.Left,between right target.Right) |> List.toArray
            let row = {spans=spans; foldedLayout=strip.layout; foldedSpan=strip.rowSpan; dragSlot=None}
            {strip with expandedRow=Some row}

type TabStrip(monitor:ITabStripMonitor, ?appKey:Tab -> string) as this =
    let Cell = CellScope(false, true)
    let _os = OS()
    let outlineChangedEvent = Event<unit>()
    let mutable outline = Rectangle.Empty
    let mutable localOutline = Rectangle.Empty
    let mutable trackingOutline = false
    let tabMovedEvent = Event<_>()
    let contentBoundsCell = Cell.create(Rect())
    let appearanceCell = Cell.create(None)
    let foregroundCell = Cell.create(None:Tab option)
    let sizeCell = Bemo.Cell<Sz>(Cell, Sz.empty, (=))
    let dimmedCell = Bemo.Cell<bool>(Cell, false, (=))
    let pointerRevealCell = Bemo.Cell<bool>(Cell, false, (=))
    let mutable location = Pt.empty
    let mutable destination = Pt.empty
    let mutable shortcutTarget : (Tab * Pt) option = None
    let mutable entryOffset = Pt.empty
    let entryClock = Diagnostics.Stopwatch()
    let entryTimer = new Timer(Interval=15)
    let mutable renderedFrames = 0L
    let mutable renderedShift = Pt.empty
    let mutable buttonArea = Rectangle.Empty
    let mutable visibleSpan : (int * int) option = None
    let mutable spanFrozen = false
    let mutable spanTarget : (int * int) option = None
    let mutable spanStart = 0,0
    let centreTimer = new Timer(Interval=15)
    let centreClock = Diagnostics.Stopwatch()
    let mutable mergePreview = false
    let mutable previewDirty = false
    // Re-enter the render listener after a deferred paint so it tracks the new tab data.
    let previewRefresh = Cell.create(false)
    let mutable windowRight : int option = None
    let mutable relocating = false
    let moveFlags = SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER |||
                    SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOOWNERZORDER
    /// Set from a dock change until the strip is placed at its new edge, so no frame is drawn in
    /// the new direction at the old place and size. A cell, not a flag: the painting listens
    /// to the cells it reads, and skipping those reads while held back would leave it deaf to them.
    let dockPendingCell = Bemo.Cell<bool>(Cell, false, (=))
    /// Held while the right button moves the tabs to another edge, which places them twice: first
    /// where the edge puts them, then under the pointer. Drawn between, they showed at the first.
    let dockHoldCell = Bemo.Cell<bool>(Cell, false, (=))
    let lorderCell = Cell.create(List2())
    let zorderCell = Cell.create(List2())
    let visibleCell = Bemo.Cell<bool>(Cell, false, (=))
    let transparentCell = Cell.create(true)
    let matchCaptionCell = Bemo.Cell<bool>(Cell,true,(=))
    let mutable captionPress : CaptionDrag option = None
    let mutable readCaptionLayers : unit -> bool * IntPtr option = fun () -> true,None
    let stackMenuEvent = Event<Tab * Pt>()
    let openStackMenuCell = Bemo.Cell<Tab option>(Cell, None, (=))
    let stackPressEvent = Event<Tab * Pt * (unit -> unit)>()
    // A tight row may shrink the capsule during expansion. Keep a stationary click on it.
    let mutable stackHotSpot : (Pt * Tab) option = None
    let captionMenuEvent = Event<Tab * Pt>()
    let mutable captionRightDown = false
    let captionMoveEvent = Event<(Tab * Rect) option>()
    let captionDragTimer = new Timer(Interval=15)
    let captionTimer = new Timer()
    let captionColors = Bemo.Cell<Map<Tab,Color>>(Cell,Map.empty,(=))
    let scheduleCaption delay =
        captionTimer.Stop()
        captionTimer.Interval <- delay
        captionTimer.Start()
    let joinRadius = Bemo.Cell<int option>(Cell, None, (=))
    let showInsideCell = Bemo.Cell<bool>(Cell, false, (=))
    /// On screen, the bars the app keeps over its window that the tabs inside it make way for.
    let appBarsCell = Bemo.Cell<Rect list>(Cell, [], (=))
    let numberBadgeKeysCell = Bemo.Cell<string * string>(Cell, (SettingsCatalog.textDefault "numberLeaderKeys",""), (=))
    let numberBadgesCell = Bemo.Cell<bool>(Cell, false, (=))
    /// Seeded by the setting; the group's own choice then goes with its tab layout.
    let mutable defaultIcons = Services.settings.getValue("showIconsOnly").cast<bool>()
    let mutable iconsChosen = false
    let iconOnlyCell = Cell.create(defaultIcons)
    let parseDock = function
        | "Left" -> TabDockLeft
        | "Right" -> TabDockRight
        | "Bottom" -> TabDockBottom
        | _ -> TabDockTop
    let mutable defaultDock = parseDock (Services.settings.getValue("tabPosition") :?> string)
    let dockCell = Cell.create(defaultDock)
    let mutable dockChosen = false
    let scrollOffsetCell = Cell.create(0)
    let scrollExpansionCell = Cell.create(0.0f)
    let mutable scrollHover = false
    let mutable scrollCollapseAt = DateTime.MinValue
    let scrollAnimation = new Timer(Interval=15)
    let resetScrollAnimation() =
        scrollAnimation.Stop()
        scrollHover <- false
        scrollCollapseAt <- DateTime.MinValue
        if scrollExpansionCell.value<>0.0f then scrollExpansionCell.set(0.0f)
    let dockChangedEvent = Event<unit>()
    let layoutChangedEvent = Event<bool>()
    let mutable defaultWidth = Services.settings.getValue("tabColumnWidth") :?> int
    let mutable widthChosen = false
    let mutable columnWidthValue = defaultWidth
    let mutable columnResize : (int*int*bool) option = None
    /// A press on the column edge changes nothing until the edge first moves.
    let mutable columnResized = false
    let mutable columnScroll : (int*int) option = None
    let mutable dragScrollLocation : Pt option = None
    let dragScrollTimer = new Timer(Interval=80)
    let alignmentMap = 
        Map.ofList [
            "Left", TabLeft
            "Center", TabCenter
            "Right", TabRight
        ]
    let mutable defaultAlignment = Services.settings.getValue("alignment").cast<string>()
    let alignmentDefault = alignmentMap.TryFind defaultAlignment |> Option.defaultValue TabCenter
    let alignment = Cell.create(Map2(List2([(TabUp,alignmentDefault);(TabDown,alignmentDefault)])))
    let mutable alignmentOverrides = Set.empty
    let capturedCell = Bemo.Cell<Option<Tab*TabPart>>(Cell, None, (=))
    let hoverCell = Bemo.Cell<Option<Tab*TabPart>>(Cell, None, (=))
    // The icon and title share a highlight. Keep the exact hit for clicks and drags.
    let setHover = function
        | Some(tab,TabIcon) -> hoverCell.set(Some(tab,TabBackground))
        | hit -> hoverCell.set(hit)
    let mutable locatingSlide : Tab option = None
    let slideCell = Cell.create(None:(Tab * int) option)
    let reorderTimer = new Timer(Interval=15)
    let reorderClock = Diagnostics.Stopwatch()
    let mutable reorderOffsets : Map<Tab,Pt> = Map.empty
    let mutable stackMotion : StackMotion option = None
    let mutable closing : CloseMotion option = None
    let mutable motionProgress = 0.0
    // The outline follows the same frame as the tab bitmap, even if rendering takes a while.
    let mutable paintedReorder = 0.0
    let reorderPosition remaining tab (point:Pt) =
        match Map.tryFind tab reorderOffsets with
        | Some offset -> point.add(offset.mulf(remaining,remaining))
        | None -> point
    /// Long enough to be perceived while crossing a dense row of tabs.
    let reorderRemaining() = 1.0 - TabReveal.ease (min 1.0 (reorderClock.Elapsed.TotalMilliseconds / 180.0))
    let heldLayoutCell = Bemo.Cell<(float * float) option>(Cell, None, (=))
    /// Where the row was dragged to, over its alignment; none until it is dragged.
    let positionCell = Bemo.Cell<float option>(Cell, None, (=))
    /// The row's left edge while the right button drags it along the strip.
    let rowSlideCell = Bemo.Cell<float option>(Cell, None, (=))
    let mutable ownerFrame : Rect option = None
    let mutable dropFrame : Rect option = None
    let mutable rowPress : (Pt * float * Tab) option = None
    let mutable rowDragging = false
    /// How far the pointer was from the edge, into the window, when the tabs reached the end of
    /// their edge they are at; none while they are not at an end.
    let mutable endInward : float option = None
    /// The tabs just turned at an end of their edge. The pointer is then in the window, not at
    /// any edge, so it may go on to an edge without first moving across.
    let mutable turnedAtEnd = false
    let rowDraggedEvent = Event<Tab * float>()
    /// A column's room along the side, from its owner: the top and how far it can move down.
    let mutable columnRoom = 0,0
    let mutable columnAnchor : StackColumn option = None
    let mutable keepColumnScroll = false
    /// Where the column is held while dragged, as a share of its room; its owner places it there.
    let mutable columnHeld : float option = None
    /// Follows the pointer while the right button holds the row. A strip behind the foreground
    /// window gets mouse messages only while the pointer is over its painted pixels, whatever
    /// the capture, so a quick drag off the tabs would stop short and miss the release.
    let rowDragTimer = new Timer(Interval=15)
    let pointerOverCell = Bemo.Cell<bool>(Cell, false, (=))
    // A group command can change the visible members without opening the tab menu.
    let selection = TabSelection(explicitMarks=true)
    let marked = Cell.create(Set.empty<Tab>)
    let batchMask = Bemo.Cell<Set<Tab>*bool>(Cell,(Set.empty,false),(=))
    let rowCovered = Bemo.Cell<bool>(Cell,false,(=))
    let tabInfoCell = Cell.create(Map2():Map2<Tab,TabInfo>)
    let layeredWindowCell = Cell.create(None)
    let tabTint = Cell.create(Map2())
    let colorStyleCell = Cell.create(Services.settings.getValue("tabColorStyle") :?> string)
    let textWeightCell = Cell.create(Services.settings.getValue("tabTextWeight") :?> string)
    let addButtonModeCell = Bemo.Cell<string>(Cell, Services.settings.getValue("tabAddButton") :?> string, (=))
    let activeIndicatorCell = Cell.create(Services.settings.getValue("activeTabIndicator") :?> string)
    let stackModeCell = Cell.create(Services.settings.getValue("tabStacking") :?> string)
    let stackState = Cell.create(StackState.empty)
    let stackChoiceChangedEvent = Event<Tab * StackChoice option * StackStyle>()
    let showingDropSlots = Cell.create(false)
    let appKeys = System.Collections.Generic.Dictionary<Tab,string>()
    let mutable stackCache = None
    let mutable hiddenCount = 0
    let keyOf = defaultArg appKey (fun (Tab hwnd) ->
        try AppIdentity.key (_os.windowFromHwnd(hwnd).pid.processPath) with _ -> "")
    let closeButtonCell = Cell.create(Services.settings.getValue("tabCloseButton") :?> string)
    let mutable lastAlpha = 255uy
    let opacityCell = Cell.create(Services.settings.getValue("tabOpacity") :?> int)
    let tabBgColor = Cell.create(Map2())
    let mutable shadowWindow : TabShadowWindow option = None
    let mutable shadowRefreshPending = false
    let mutable hiddenOwner = IntPtr.Zero
    let shadowRefreshMessage = 0x8000 + 67
    let hwndRef = ref IntPtr.Zero
    let backdrop = lazy (new GlassBackdrop(hwndRef.Value))
    let isShrunkCell = Bemo.Cell<bool>(Cell, false, (=))
    let hideCollapsedBarCell = Bemo.Cell<bool>(Cell, false, (=))
    // How much of the strip shows, from the collapsed bar (0) to all of it (1), and where an
    // expand or collapse in progress is heading. Presentation state, like the location.
    let mutable reveal = 1.0
    let mutable revealFrom = 1.0
    let mutable revealTarget = 1.0
    let revealClock = Diagnostics.Stopwatch()
    let revealTimer = new Timer(Interval=15)
    /// Waits out a press that handed the capture to the drag check, see WM_MOUSELEAVE.
    let captureWatch = new Timer(Interval=30)
    let addClick = Diagnostics.Stopwatch()
    let mutable pointerSource : unit -> Point = fun () -> Cursor.Position
    /// A cut-short title shows in full once the pointer rests on its tab, see pointTitle.
    let titleTimer = new Timer(Interval=500)
    let mutable tipTarget : StripTipTarget option = None
    let mutable titleTip : TabTitleTip option = None
    /// Counts the tips asked for, so a window's picture printed for one already put away is dropped.
    let mutable tipRequest = 0
    /// When the pointer last left a tab with its tip up, on `tipClock`: on the next tab soon after,
    /// the tip follows at once. Between the tabs of a column lies a gap over no tab, and each tab
    /// waited for the pointer to rest again.
    let tipClock = Diagnostics.Stopwatch.StartNew()
    let mutable tipLeftAt = Int64.MinValue / 2L
    /// The full strip and the collapsed bar while an expand or collapse runs, so a frame only
    /// blends them; dropped whenever what they show changes.
    let mutable revealImages : (Img*Img) option = None
    let dropRevealImages() =
        revealImages |> Option.iter(fun (full,collapsed) -> full.bitmap.Dispose(); collapsed.bitmap.Dispose())
        revealImages <- None
    let destroyingEvent = Event<unit>()
    let makeFont = TabMetrics.font
    let mutable fontKey = Dpi.value(),0,SystemFont
    let mutable normalFont = makeFont 0 FontStyle.Regular
    let mutable renamedFont = makeFont 0 FontStyle.Regular
    let mutable boldFont = makeFont 0 FontStyle.Bold
    let mutable renamedBoldFont = makeFont 0 FontStyle.Bold

    let isMouseOverExport = Cell.export <| fun() ->
        if this.isVertical || (joinRadius.value.IsSome && showInsideCell.value) then pointerOverCell.value else hoverCell.value.IsSome

    let showInsideExport = Cell.export <| fun() -> showInsideCell.value

    do
        layeredWindowCell.value <-
            let style = WindowsStyles.WS_POPUP
            let styleExe =
                WindowsExtendedStyles.WS_EX_LAYERED ||| 
                WindowsExtendedStyles.WS_EX_TOOLWINDOW
            Some(_os.createWindow this.wndProc style styleExe)
        hwndRef := layeredWindowCell.value.Value.hwnd
        shadowWindow <- Some(new TabShadowWindow(_os, hwndRef.Value))
        
        isMouseOverExport.init()
        showInsideExport.init()

        captionTimer.Tick.Add(fun _ ->
            captionTimer.Stop()
            match zorderCell.value.tryHead with
            | Some(Tab hwnd as tab) when joinRadius.value.IsSome && matchCaptionCell.value && visibleCell.value && not SystemInformation.HighContrast ->
                let frame = _os.windowFromHwnd(hwnd).visibleBounds
                match UnifiedBar.sample hwnd frame with
                | Some color -> captionColors.map(Map.add tab color)
                | None when captionTimer.Interval=50 -> scheduleCaption 220
                | None -> ()
            | _ -> ())
        Cell.listen <| fun () ->
            captionTimer.Stop()
            if joinRadius.value.IsSome && matchCaptionCell.value && visibleCell.value then
                zorderCell.value |> ignore
                foregroundCell.value |> ignore
                appearanceCell.value |> ignore
                scheduleCaption 50
        revealTimer.Tick.Add(fun _ -> this.stepReveal(revealClock.Elapsed.TotalMilliseconds))
        centreTimer.Tick.Add(fun _ -> this.stepCentre(centreClock.Elapsed.TotalMilliseconds))
        reorderTimer.Tick.Add(fun _ -> this.stepReorder(reorderClock.Elapsed.TotalMilliseconds))
        entryTimer.Tick.Add(fun _ ->
            let t = min 1.0 (entryClock.Elapsed.TotalMilliseconds / 100.0)
            let remaining = 1.0 - TabReveal.ease t
            let point = destination.add(entryOffset.mulf(remaining,remaining))
            if t>=1.0 then entryTimer.Stop()
            if location<>point then
                location <- point
                if this.visible then this.move())
        // A non-activating strip can miss moves once the pointer leaves its pixels.
        captionDragTimer.Tick.Add(fun _ ->
            if Control.MouseButtons &&& MouseButtons.Left = MouseButtons.Left then
                let cursor = pointerSource()
                this.moveCaption(Pt(cursor.X,cursor.Y))
            else this.finishCaption())
        rowDragTimer.Tick.Add(fun _ ->
            match rowPress with
            | None -> rowDragTimer.Stop()
            | Some _ when Control.MouseButtons &&& MouseButtons.Right <> MouseButtons.Right ->
                // Let go off the strip: the row stays where it got to, and no menu opens.
                rowDragTimer.Stop()
                let cursor = pointerSource()
                this.moveRowDrag(Pt(cursor.X-location.x,cursor.Y-location.y)) |> ignore
                this.endRowDrag() |> ignore
                this.refreshHover()
            | Some _ ->
                let cursor = pointerSource()
                this.moveRowDrag(Pt(cursor.X-location.x,cursor.Y-location.y)) |> ignore)
        dragScrollTimer.Tick.Add(fun _ ->
            match dragScrollLocation with
            | Some pt when this.isVertical && slideCell.value.IsSome ->
                this.scrollColumnTo(scrollOffsetCell.value+this.dragScrollDirection(pt)*this.ts.rowStep)
                this.updateDragScroll()
            | _ -> dragScrollTimer.Stop())
        titleTimer.Tick.Add(fun _ -> titleTimer.Stop(); this.showTitle())
        scrollAnimation.Tick.Add(fun _ ->
            let active = scrollHover || columnScroll.IsSome || DateTime.UtcNow<scrollCollapseAt
            let value = scrollExpansionCell.value
            let next = if active then min 1.0f (value+0.2f) else max 0.0f (value-0.12f)
            if next<>value then scrollExpansionCell.set(next)
            elif DateTime.UtcNow>=scrollCollapseAt then scrollAnimation.Stop())
        captureWatch.Tick.Add(fun _ ->
            if this.isVertical && WinUserApi.GetCapture()=IntPtr.Zero then
                this.refreshHover(trackLeave=false)
                if not this.pointerInside then captureWatch.Stop()
            elif WinUserApi.GetCapture()=IntPtr.Zero && not (this.waitForAddButton(true)) then
                captureWatch.Stop()
                this.refreshHover())

        // A column is sized to its visible rows. Folding can change this without adding a window.
        Cell.listen <| fun() ->
            if stackState.value.automatic stackModeCell.value || not stackState.value.choices.IsEmpty || hiddenCount<>0 then
                let count = this.stackLayout.hidden.Count
                if count<>hiddenCount then
                    hiddenCount <- count
                    this.hideTitle()
                    heldLayoutCell.set(None)
                    try
                        dockChangedEvent.Trigger()
                        this.ensureSelectedVisible()
                    finally keepColumnScroll <- false

        Cell.listen <| fun() ->
            previewRefresh.value |> ignore
            this.update()

    member _.setTabTint(tab,color) =
        if tabTint.value.tryFind(tab) <> color then tabTint.value <- match color with Some c -> tabTint.value.add tab c | None -> tabTint.value.remove tab
    member _.colorStyle with get() = colorStyleCell.value and set value = colorStyleCell.value <- value
    member _.textWeight with get() = textWeightCell.value and set value = textWeightCell.value <- value
    member private _.showsAddButton = reveal>=1.0 && TabAddButton.visible addButtonModeCell.value pointerOverCell.value
    member this.addButtonMode
        with get() = addButtonModeCell.value
        and set value = this.withUpdate(fun () ->
            let resize = (value="Always") <> (addButtonModeCell.value="Always")
            addButtonModeCell.set(value)
            if resize then
                heldLayoutCell.set(None)
                dockChangedEvent.Trigger()
                this.ensureSelectedVisible()
            if not this.showsAddButton then
                if tipTarget=Some AddTabHint then
                    tipTarget <- None
                    this.hideTitle()
                hoverCell.set(hoverCell.value |> Option.filter(fun (_,part) -> not part.isAddButton))
                capturedCell.set(capturedCell.value |> Option.filter(fun (_,part) -> not part.isAddButton)))
    member _.activeIndicator with get() = activeIndicatorCell.value and set value = activeIndicatorCell.value <- value
    member _.closeButton with get() = closeButtonCell.value and set value = closeButtonCell.value <- value
    member _.opacity with get() = opacityCell.value and set value = opacityCell.value <- value
    member _.numberBadgeKeys with get() = numberBadgeKeysCell.value and set value = numberBadgeKeysCell.value <- value
    member _.numberBadges with get() = numberBadgesCell.value and set value = numberBadgesCell.value <- value

    member private this.os = _os
    member private this.window : Window = this.os.windowFromHwnd(this.hwnd)


    member private this.size = sizeCell.value

    member private this.showInside = showInsideCell.value

    member private _.badges (order:Tab list) =
        if not numberBadgesCell.value then Map.empty
        else
            let keys,prefix = numberBadgeKeysCell.value
            let _,labels = NumberLeaderKeys.hints keys order.Length
            List.zip order (Array.toList labels)
            |> List.choose(fun (tab,label) ->
                if label.StartsWith(prefix,StringComparison.Ordinal) then Some(tab,label.Substring(prefix.Length)) else None)
            |> Map.ofList

    /// How a tab is drawn, for its place in `lorder` with `front` the tab shown.
    member private this.displayInfo badges (front:Tab option) (tab:Tab) (ti:TabInfo) =
        let tint = tabTint.value.tryFind tab
        let selected = marked.value.Contains tab
        let attention = tabBgColor.value.tryFind tab
        {
            tint = tint
            selected = selected
            colorStyle = colorStyleCell.value
            stack = None
            pinnedStack = false
            numberBadge = Map.tryFind tab badges
            bgColor = if selected then Some (SettingsColors.current().accent) else attention
            TabDisplayInfo.text = ti.text
            tagDots = ti.tagDots
            splitOwner = ti.splitOwner
            splitTrail = ti.splitTrail
            isPinned = ti.isPinned
            activeIndicator = activeIndicatorCell.value
            closeButton = closeButtonCell.value
            icon = ti.iconSmall
            textFont =
                let bold = textWeightCell.value="All" || (textWeightCell.value="Active" && front=Some tab)
                match ti.isRenamed,bold with
                | true,true -> renamedBoldFont
                | true,false -> renamedFont
                | false,true -> boldFont
                | false,false -> normalFont
            textBrush = SystemBrushes.MenuText
        }

    member private _.workAreaAt(bounds:Rect) =
        let area = Screen.FromRectangle(bounds.Rectangle).WorkingArea
        if area.IntersectsWith(bounds.Rectangle) then
            Rectangle(area.Left-bounds.x,area.Top-bounds.y,area.Width,area.Height)
        else Rectangle.Empty

    member private this.buttonScreenAt(area:Rectangle,size:Sz,inside) =
        if area.IsEmpty || addButtonModeCell.value="Never" then None
        // Only a row inside the top of the window has caption buttons beside it.
        elif inside && this.dock=TabDockTop then
            Some(Rectangle.FromLTRB(area.Left,area.Top,min area.Right size.width,area.Bottom))
        else Some area

    member private this.buttonScreen =
        if dropFrame.IsSome && buttonArea.Right<this.size.width then None
        else this.buttonScreenAt(buttonArea,this.size,this.showInside)

    member private this.hoverButtonReserve =
        if not this.isVertical && addButtonModeCell.value="Hover" then TabAddButton.hoverReserve this.size this.buttonScreen else 0

    /// Pinned tabs stay outside automatic stacks. An explicit selection can still include one.
    member private _.appOf tab =
        if tabInfoCell.value.tryFind tab |> Option.exists(fun info -> info.isPinned) then "" else
        match appKeys.TryGetValue tab with
        | true,key -> key
        | _ ->
            let key = keyOf tab
            appKeys.[tab] <- key
            key

    member private _.canStackTab tab =
        match tabInfoCell.value.tryFind tab with
        | Some ti -> ti.splitTrail.IsNone
        | None -> true

    member private this.stackLayoutFor (front:List2<Tab>) : StackLayout =
        let order = lorderCell.value
        let mode,state = stackModeCell.value,stackState.value
        // Number hints and title-bar drops address individual windows. Tab drags keep the row.
        if (not (state.automatic mode) && state.choices.IsEmpty) || order.count<2 || showingDropSlots.value || numberBadgesCell.value then
            stackCache <- None
            TabStacks.plain order front
        else
            // Read every input on cache hits too, to keep the render listener subscribed.
            // A single incoming window needs its own slot until it is let go.
            let sliding = locatingSlide |> Option.orElse (slideCell.value |> Option.map fst)
            let key = order,front,tabInfoCell.value,mode,state,sliding
            match stackCache with
            | Some(previous,layout) when previous=key -> layout
            | _ ->
                let eligible tab = Some tab<>sliding && this.canStackTab tab
                let layout = TabStacks.layout mode state eligible this.appOf order front
                stackCache <- Some(key,layout)
                layout

    member private this.stackLayout = this.stackLayoutFor zorderCell.value
    member this.hasStacks = not this.stackLayout.marks.IsEmpty
    member this.visibleTabs = this.stackLayout.order.list
    member this.stackGroups = this.stackLayout.groups |> List.map snd

    /// Drag routing reports one rectangle per window, in the underlying tab order.
    member _.showDropSlots value = showingDropSlots.set(value)

    member this.stackMode
        with get() = stackModeCell.value
        and set value =
            if value<>stackModeCell.value then
                this.withUpdate(fun () ->
                    stackModeCell.set(value)
                    stackState.map(fun state ->
                        let keep key =
                            state.style key=StackAccordion &&
                            match key with ManualStack _ -> true | AppStack _ -> state.automatic value
                        {state with expanded=state.expanded |> Set.filter keep})
                    heldLayoutCell.set(None)
                    this.ensureSelectedVisible())

    member this.stackMembers tab =
        this.stackLayout.group tab |> Option.map snd |> Option.defaultValue [tab]

    /// A folded tab, an open stack's handle or a selection carries each stack once.
    member this.dragMembers (tabs:Tab list) =
        let view = this.stackLayout
        if view.groups.IsEmpty then tabs,[] else
        let selected = Set.ofList tabs
        let included = List.exists selected.Contains
        let carried = view.blocks |> List.filter included |> List.concat
        carried,view.draggedStacks stackState.value (fun _ members -> included members)

    /// Title-bar drops temporarily show every window. Capture the underlying
    /// stacks even while the strip is showing those drop slots or number hints.
    member private this.transferLayout =
        TabStacks.layout stackModeCell.value stackState.value this.canStackTab this.appOf lorderCell.value zorderCell.value

    member internal this.automaticStacks =
        this.transferLayout.draggedStacks stackState.value (fun key _ ->
            match key with AppStack _ -> true | ManualStack _ -> false)

    member this.stackMoveOrder(tab,places) =
        TabStacks.moveOrder this.stackLayout this.tabInfo this.lorder.list tab places

    /// Use the original slots, not the animated neighbours, to decide when to swap.
    /// Members can be interleaved with unrelated windows in the underlying order.
    member this.stackReorder(tab,start:Pt) =
        let view = this.stackLayout
        match view.marks.TryFind tab,view.group tab with
        | Some mark,Some(_,members) when mark.inAccordion ->
            let bounds = (this.rowTab members.Head).union(this.rowTab (List.last members))
            let pinned = (this.tabInfo tab).isPinned
            let members = members |> List.filter(fun t -> (this.tabInfo t).isPinned=pinned)
            let slots = Set.ofList members
            let row = this.ts
            let vertical = row.isVertical
            let axis (p:Pt) = if vertical then p.y else p.x
            let span t =
                let r = row.tabBounds t
                if vertical then r.Top,r.Bottom else r.Left,r.Right
            let left,right = span tab
            let others = members |> List.filter ((<>) tab)
            let thresholds = others |> List.map(fun t ->
                let a,b = span t
                let middle = (a+b)/2
                if a<left then middle-left+1 else middle-right)
            let order = this.lorder.list
            let orderAt pt =
                let delta = axis pt - axis start
                let index = thresholds |> List.takeWhile(fun edge -> delta>=edge) |> List.length
                let moved = List.insertAt index tab others
                TabStacks.reorderMembers members moved order
            let along,across = Dpi.scale 8,Dpi.scale 24
            let area = if vertical then bounds.inflate(across,along) else bounds.inflate(along,across)
            Some {stackBounds=area;slots=slots;orderAt=orderAt}
        | _ -> None

    /// Freeze the other open stacks' screen slots on the group thread. A growing
    /// destination must not change the insertion point under a stationary cursor.
    member this.stackJoinAt tab =
        let view = this.stackLayout
        let targets = view.groups |> List.choose(fun (_,members) ->
            if not (List.contains tab members) &&
               (view.marks.TryFind members.Head |> Option.exists(fun mark -> mark.isExpandedHead))
            then Some members else None)
        match targets,view.group tab with
        | [],_ | _,None -> fun _ -> None
        | _,Some(_,source) ->
            let (Tab moving) = tab
            let row = this.ts
            let vertical = row.isVertical
            let axis (pt:Pt) = if vertical then pt.y else pt.x
            let size (r:Rect) = if vertical then r.height else r.width
            let origin = this.location
            let viewport = Rect(origin,Sz(row.tabAreaWidth,row.tabAreaHeight))
            let slot t =
                let r = row.tabBounds t
                Rect(origin.add r.Location.Pt,r.Size.Sz)
            let pin h = (this.tabInfo (Tab h)).isPinned
            let order = this.lorder.list |> List.map(fun (Tab h) -> h)
            let pinned,others = TabStacks.withoutMember tab source order |> List.partition pin
            let rest = pinned @ others
            let movingPinned = pin moving
            let indices = rest |> List.mapi(fun i h -> h,i) |> Map.ofList
            let runs = targets |> List.map(fun members ->
                let slots = members |> List.map(fun (Tab h as t) ->
                    let r = slot t
                    r,axis r.location+size r/2,indices.[h])
                let first,_,_ = slots.Head
                let last,_,lastIndex = List.last slots
                // Keep the outer ends available for extracting beside the stack.
                let gap = min (Dpi.scale 10) (min (size first) (size last)/6)
                let dx,dy = if vertical then 0,gap else gap,0
                let area = (first.union last).inflate(-dx,-dy).intersection viewport
                members.Head,area,slots,lastIndex)
            fun pt ->
                runs |> List.tryPick(fun (anchor,area,slots,lastIndex) ->
                    if not (area.containsPoint pt) then None else
                    let index = slots |> List.tryPick(fun (_,middle,i) -> if axis pt<middle then Some i else None)
                                      |> Option.defaultValue (lastIndex+1)
                    if (movingPinned && index>pinned.Length) || (not movingPinned && index<pinned.Length) then None
                    else Some(anchor,List.insertAt index moving rest))

    member this.toggleStack tab =
        let view = this.stackLayout
        match view.group tab with
        | Some(key,first::_) when not (stackState.value.dropdown stackModeCell.value key) ->
            this.withUpdate(fun () ->
                let opening = not (stackState.value.expanded.Contains key)
                let start =
                    match stackMotion with
                    | Some current when current.key=Some key && current.dock=this.dock ->
                        // Folding can already have clamped the destination's scroll range to zero.
                        match current.transition with
                        | ColumnTransition(_,_,scroll) -> scrollOffsetCell.set(scroll)
                        | _ -> ()
                        motionProgress
                    | _ -> if opening then 0.0 else 1.0
                let before =
                    if this.visible && reveal>=1.0 && TabReveal.enabled() then Some this.ts else None
                // Activation may scroll to a window. Opening a stack must keep the clicked head in place.
                keepColumnScroll <- this.isVertical
                stackState.map(fun state ->
                    let opened = state.expanded
                    {state with expanded=if opening then opened.Add key else opened.Remove key})
                stackMotion <- before |> Option.bind(fun oldRow ->
                    TabStacks.motion key first start opening (view,oldRow) (this.stackLayout,this.ts))
                motionProgress <- start
                closing <- None
                reorderOffsets <- Map.empty
                reorderClock.Restart()
                reorderTimer.Enabled <- stackMotion.IsSome)
        | _ -> ()

    member internal _.stackChoiceChanged = stackChoiceChangedEvent.Publish

    member private this.savedStack (state:StackState) tab =
        let style =
            if state.styles.IsEmpty then FollowStackSetting else
            TabStacks.keyOf state true this.appOf tab |> Option.map state.style |> Option.defaultValue FollowStackSetting
        state.choices.TryFind tab,style

    member internal this.restoreStack(tab,choice,style) =
        stackState.map(fun state ->
            let state = {state with choices=Map.change tab (fun _ -> choice) state.choices}
            if style=FollowStackSetting then state else
            match TabStacks.keyOf state true this.appOf tab with
            | Some key -> {state with styles=state.styles.Add(key,style)}
            | None -> state)

    member private this.applyStackState state =
        let old = stackState.value
        stackState.set state
        for tab in lorderCell.value.list do
            let choice,style = this.savedStack state tab
            if this.savedStack old tab<>(choice,style) then stackChoiceChangedEvent.Trigger(tab,choice,style)

    /// Rebuild carried stacks only after the destination has accepted their live windows.
    member this.acceptStacks (stacks:DraggedStack list) =
        let present = this.tabs
        let live = stacks |> List.choose(fun stack ->
            let tabs = stack.tabs |> List.filter(fun tab -> present.contains tab && this.canStackTab tab)
            if tabs.Length<2 then None else Some {stack with tabs=tabs})
        if not live.IsEmpty then
            this.withUpdate(fun () ->
                this.applyStackState (TabStacks.carry stackState.value live this.transferLayout.automaticKey)
                heldLayoutCell.set(None)
                this.ensureSelectedVisible())

    member this.stackStyle tab =
        this.stackLayout.group tab |> Option.map(fun (key,_) -> stackState.value.style key)

    member this.stackStyles =
        this.stackLayout.groups |> List.collect(fun (key,members) ->
            let style = stackState.value.style key
            members |> List.map(fun (Tab hwnd) -> hwnd,style)) |> Map.ofList

    /// Hotkeys and the command line need the current stack even if the palette
    /// has never opened. Number hints and drag slots are temporary views.
    member internal this.watchStackCommands publish =
        let mutable previous = Map.empty,false
        Cell.listen(fun () ->
            let state = stackState.value
            if not numberBadgesCell.value && not showingDropSlots.value && slideCell.value.IsNone then
                let next =
                    if not (state.automatic stackModeCell.value) && state.choices.IsEmpty then Map.empty,false
                    else
                        let styles = this.stackStyles
                        styles,not styles.IsEmpty && this.stackLayout.order.count=1
                if next<>previous then
                    previous <- next
                    publish next)

    member _.stackByApp = stackState.value.byAppChecked stackModeCell.value
    member _.stackByAppChoice = stackState.value.byApp

    member private this.changeStacking state animate =
        if state<>stackState.value then
            this.withUpdate(fun () ->
                let before =
                    if animate && this.visible && reveal>=1.0 && this.slide.IsNone && not this.batchCovered &&
                       not showingDropSlots.value && not numberBadgesCell.value && TabReveal.enabled() then
                        Some this.paintedStrip
                    else None
                this.applyStackState state
                selection.clear()
                marked.set Set.empty
                heldLayoutCell.set None
                this.ensureSelectedVisible()
                before |> Option.iter(fun previous ->
                    stackMotion <- TabStacks.restack previous (this.stackLayout,this.ts)
                    motionProgress <- 0.0
                    closing <- None
                    reorderOffsets <- Map.empty
                    reorderClock.Restart()
                    reorderTimer.Enabled <- stackMotion.IsSome))

    member this.toggleStackByApp() = this.changeStacking (stackState.value.toggleByApp stackModeCell.value) true
    member this.restoreStackByApp choice = this.changeStacking (stackState.value.withByApp stackModeCell.value choice) false

    member internal _.stackSnapshot = stackState.value
    member internal this.applyStackEdits(before,after) =
        let live = lorderCell.value.list |> List.map(fun (Tab h) -> h)
        let next = (TabStacks.patch before after stackState.value).restrict live
        this.changeStacking next false

    member this.setStackStyle(tab,style) =
        match this.stackLayout.group tab with
        | Some(key,_) when stackState.value.style key<>style ->
            this.withUpdate(fun () ->
                this.applyStackState (TabStacks.withStyle stackModeCell.value stackState.value key style)
                heldLayoutCell.set(None)
                this.ensureSelectedVisible())
        | _ -> ()

    member private this.withStackChoices(choices,carry) =
        TabStacks.withChoices stackModeCell.value stackState.value this.canStackTab this.appOf lorderCell.value choices carry

    member private this.stackPlan operation =
        TabStacks.plan stackState.value this.stackLayout stackModeCell.value lorderCell.value.list this.canStackTab this.appOf operation

    member this.canEditStack operation = (this.stackPlan operation).IsSome

    member private this.changedStack operation =
        this.stackPlan operation |> Option.map(fun change ->
            this.withStackChoices(change(),TabStacks.carryFrom this.stackLayout operation))

    /// A manual stack's last member may rejoin an automatic stack. Use the
    /// same membership for hit testing and the uncovered source as for release.
    member internal this.remainingStackLayout(tab,order) =
        let state = this.changedStack (RemoveFromStack [tab]) |> Option.defaultValue stackState.value
        TabStacks.layout stackModeCell.value state this.canStackTab this.appOf order (zorderCell.value.where ((<>) tab))

    member this.editStack operation =
        match this.changedStack operation with
        | None -> false
        | Some state ->
            let animate = match operation with StackApp _ | UnstackApp _ | Unstack _ -> true | _ -> false
            this.changeStacking state animate
            true

    member private this.stripFor direction (view:StackLayout) =
        let zorder = view.front
        let badges = this.badges lorderCell.value.list
        // The dropdown is transient. Only its owner turns the arrow, without changing layout.
        let mark tab =
            match view.marks.TryFind tab with
            | Some(DropdownHead(n,_)) when openStackMenuCell.value=Some tab -> Some(DropdownHead(n,true))
            | other -> other
        let pinned =
            view.groups |> List.collect(fun (_,members) ->
                if (this.tabInfo members.Head).isPinned then members else []) |> Set.ofList
        {
            tabs = Map2(view.order.map(fun tab ->
                let info = this.displayInfo badges zorder.tryHead tab (this.tabInfo tab)
                tab,(if view.marks.IsEmpty then info else {info with stack=mark tab;pinnedStack=pinned.Contains tab})))
            hover = hoverCell.value
            captured = capturedCell.value
            lorder = view.order
            zorder = zorder
            size = this.size
            slide = this.slide
            direction = direction
            alignment = alignment.value.find direction
            onlyIcons = this.isIconOnly
            transparent = this.transparent
            dock = dockCell.value
            reserveAddButton = addButtonModeCell.value="Always"
            showAddButton = this.showsAddButton
            windowRight = windowRight
            buttonScreen = this.buttonScreen
            visibleSpan = visibleSpan
            scrollOffset = scrollOffsetCell.value
            scrollExpansion = scrollExpansionCell.value
            held = heldLayoutCell.value
            expandedRow = None
            columnReveal = None
            position = positionCell.value
            rowSlide = rowSlideCell.value
            centerShift =
                if this.showInside && this.dock=TabDockTop then float(this.appearance.tabIndentFlipped - this.appearance.tabIndentNormal) / 2.0
                else 0.0
            blocked =
                if not this.showInside then []
                else
                    let top,bottom = location.y,location.y+this.size.height
                    appBarsCell.value |> List.choose(fun bar ->
                        if bar.y<bottom && bar.y+bar.height>top then Some(float(bar.x-location.x),float(bar.x+bar.width-location.x))
                        else None)
            appearance =
                if this.isIconOnly then { this.appearance with tabMaxWidth = this.iconTabWidth }
                else this.appearance
        } |> fun row ->
            if view.marks.IsEmpty || stackState.value.expanded.IsEmpty then row else row.anchorStacks()
    member private this.tsBase direction = this.stripFor direction this.stackLayout
    member private this.ts : TabStripSprite<Tab> = this.tsBase this.direction

    /// Mouse input follows the last painted frame. Commands and taskbar previews see the final layout.
    member private this.paintedStrip =
        let alignButton (frame:TabStripSprite<Tab>) =
            let shift = this.columnShift frame
            if shift=0 then frame else
            {frame with buttonScreen=frame.buttonScreen |> Option.map(fun r -> Rectangle(r.X,r.Y-shift,r.Width,r.Height))}
        match stackMotion with
        | Some motion when reveal>=1.0 && motion.dock=this.dock &&
                           (if this.isVertical then this.size.width=motion.size.width else this.size=motion.size) &&
                           this.direction=motion.direction && motion.target.sameRow this.stackLayout ->
            let strip = this.stripFor this.direction motion.opened
            motion.frame motionProgress strip columnAnchor |> alignButton
        | Some _ ->
            stackMotion <- None
            reorderTimer.Stop()
            this.ts
        | None ->
            let strip = this.ts
            match closing with
            | Some motion when reveal>=1.0 && strip.dock=motion.dock && strip.size.width=motion.width &&
                               strip.lorder.list=motion.order && strip.slide.IsNone ->
                motion.frame motionProgress strip columnAnchor |> alignButton
            | Some _ ->
                closing <- None
                reorderTimer.Stop()
                strip
            | None -> strip
        
    /// The layered window follows the revealed height, while the owner keeps its final layout.
    member private this.columnShift (frame:TabStripSprite<Tab>) =
        match columnAnchor,frame.columnReveal with
        | Some room,Some _ -> (room.bounds frame.size.height).y-(room.bounds this.size.height).y
        | _ -> 0

    member private this.frameOffset (frame:TabStripSprite<Tab>) =
        frame.renderBounds.Location.Pt.add(Pt(0,this.columnShift frame))

    member private _.overStackButton =
        hoverCell.value |> Option.exists(fun (_,part) -> part=TabStack)

    /// Check the final column height. A closing row can still show a temporary scrollbar.
    member private this.delayScrollCollapse() =
        if this.isVertical && not this.isEmpty && this.columnContentHeight>this.size.height then
            scrollCollapseAt <- DateTime.UtcNow.AddMilliseconds(600.0)
            scrollAnimation.Start()

    member private this.processMouse(mouse,?trackLeave:bool) =
        // Hover/capture changes share one render. Equal hover values leave the
        // render listener untouched, while pointer/click callbacks still run.
        this.withUpdate(fun () ->
            match mouse with
            | MouseMove(pt) ->
                if stackHotSpot |> Option.exists(fun (at,_) -> pt<>at) then stackHotSpot <- None
                let over =
                    if not this.isVertical then false else
                    let strip = this.paintedStrip
                    strip.scrollTrack.containsPoint(Pt(pt.x,pt.y-this.columnShift strip)) && strip.scrollThumb.IsSome
                if over<>scrollHover then
                    scrollHover <- over
                    if over then scrollAnimation.Start()
                    else this.delayScrollCollapse()
                pointerOverCell.set(true)
                if this.window.hasCapture.not && defaultArg trackLeave true then
                    this.window.trackMouseLeave()
                let hit = if over then None else this.hitAt pt
                match hit with Some(_,TabNew) -> () | _ -> addClick.Reset()
                setHover hit
                Cursor.Current <-
                    if this.isColumnResizeEdge(pt) then Cursors.SizeWE
                    elif this.overStackButton then Cursors.Hand
                    else Cursors.Default
                let tabHit = hit |> Option.filter(fun (_,part) -> not part.isAddButton)
                this.pointTitle(hit |> Option.bind(fun (tab,part) ->
                    if part=TabStack then None
                    elif part.isAddButton then Some AddTabHint
                    else Some(TabTitle tab)))
                let enableHoverActivate = Services.settings.getValue("enableHoverActivate").cast<bool>()
                if enableHoverActivate && stackMotion.IsNone && closing.IsNone then
                    tabHit.iter <| fun(hitTab, hitPart) ->
                        if hitPart<>TabStack && not (hitPart=TabClose && this.hasStacks) then
                            monitor.tabActivate(hitTab)
            | MouseClick(pt, btn, action, keys) ->
                pointerOverCell.set(true)
                this.hideTitle()
                let captured = capturedCell.value
                (this.hitAt pt).iter <| fun(hitTab, hitPart) ->
                    // Windows sends DBLCLK in place of the second down, even if Ctrl was
                    // first held after the plain click that activated the tab.
                    let action =
                        if action=MouseDblClick && btn=MouseLeft && (hitPart=TabStack || hitPart.isAddButton ||
                           (keys<>Keys.None && hitPart<>TabClose && hitPart<>TabSplit)) then MouseDown
                        else action
                    match action with
                    | MouseDown ->
                        capturedCell.set(Some(hitTab, hitPart))
                    | MouseUp ->
                        capturedCell.value.iter <| fun(capturedTab, capturedPart) ->
                        let closeClick = btn = MouseLeft && hitPart = capturedPart && hitPart = TabClose
                        // Middle-click closes too (TabStripDecorator); both keep the layout.
                        let middleCloses = btn = MouseMiddle && (Services.settings.getValue("enableMiddleClickClose") :?> bool)
                        if hitTab = capturedTab && not hitPart.isAddButton && (closeClick || middleCloses) then
                            heldLayoutCell.set(Some(this.ts.layout))
                        if hitTab = capturedTab && closeClick then
                            monitor.tabClose(hitTab)
                    | MouseDblClick -> ()
                    let addPress = captured |> Option.exists(fun (_,part) -> part.isAddButton)
                    let stackRelease = action=MouseUp && (captured |> Option.exists(fun (_,part) -> part=TabStack))
                    if btn=MouseLeft && (hitPart=TabStack || stackRelease) then
                        if action=MouseDown && hitPart=TabStack then
                            // Drag capture takes button-up. Return it to the button only for a click.
                            stackPressEvent.Trigger(hitTab,pt,fun () ->
                                if capturedCell.value=Some(hitTab,TabStack) then
                                    this.processMouse(MouseClick(pt,MouseLeft,MouseUp,keys)))
                        elif action=MouseUp && hitPart=TabStack && captured=Some(hitTab,TabStack) then
                            match this.stackLayout.marks.TryFind hitTab with
                            | Some(DropdownHead _) -> stackMenuEvent.Trigger(hitTab,pt)
                            | _ ->
                                this.toggleStack hitTab
                                stackHotSpot <-
                                    match this.stackLayout.group hitTab with
                                    | Some(_,first::_) -> Some(pt,first)
                                    | _ -> None
                    elif action<>MouseUp || captured=Some(hitTab,hitPart) || (not addPress && not hitPart.isAddButton) then
                        if action=MouseUp && btn=MouseLeft && hitPart.isAddButton then addClick.Restart()
                        monitor.tabClick(btn,hitTab,hitPart,action,pt,keys)
                if action=MouseUp then capturedCell.set(None)
                if pointerOverCell.value then
                    setHover (this.hitAt pt)
                    if this.overStackButton then Cursor.Current <- Cursors.Hand
            | MouseLeave ->
                addClick.Reset()
                stackHotSpot <- None
                scrollHover <- false
                this.delayScrollCollapse()
                tipTarget <- None
                this.hideTitle()
                pointerOverCell.set(false)
                capturedCell.set(None)
                hoverCell.set(None)
                heldLayoutCell.set(None))

    member private this.hideTitle() =
        titleTimer.Stop()
        tipRequest <- tipRequest+1
        titleTip |> Option.iter(fun tip -> tip.hide())

    /// From tab to tab, a tip already showing, or put away a moment ago, moves straight to the
    /// next tab, and stays up until that one's is ready: put away first, it blinked out while the
    /// next window's picture was printed. Otherwise it waits for the pointer to rest. A click
    /// puts it away until the pointer moves on.
    member private this.pointTitle(target:StripTipTarget option) =
        if target<>tipTarget then
            tipTarget <- target
            let visible = titleTip |> Option.exists(fun tip -> tip.Visible)
            let following = visible || tipClock.ElapsedMilliseconds-tipLeftAt < 400L
            match target with
            | Some _ when following ->
                titleTimer.Stop()
                this.showTitle()
            | Some _ ->
                this.hideTitle()
                titleTimer.Start()
            | None ->
                if visible then tipLeftAt <- tipClock.ElapsedMilliseconds
                this.hideTitle()

    /// The tab's sprite while a tip may show for it.
    member private this.tipSprite(tab:Tab) =
        let sprites : List2<Pt*TabSprite<Tab>> = this.tabSprites
        sprites.list |> List.tryFind(fun (_,sprite) -> sprite.id=tab)
        |> Option.filter(fun _ -> this.visible && not this.isShrunk && not (OpenMenus.any()))

    /// A tab behind, with the preview setting on, shows its window under its title once that is
    /// printed, off this thread; any other tab shows its title alone, when it is cut short.
    member private this.showTitle() =
        match tipTarget with
        | Some AddTabHint when this.visible && not this.isShrunk && not (OpenMenus.any()) && this.slide.IsNone ->
            this.ts.buttonPlacement |> Option.iter(fun (_,button) ->
                let anchor = Rect(location.add(button.Location.Pt),button.Size.Sz)
                this.showTipText(tr (Strings.TabMenu.addTabHint true),normalFont,anchor,None,
                                 aim=Point(anchor.x+anchor.width/2,anchor.y+anchor.height/2)))
        | Some(TabTitle tab) ->
            match this.tipSprite tab with
            | Some(_,sprite) when not sprite.isTop && (Services.settings.getValue("tabHoverPreview") :?> bool) ->
                tipRequest <- tipRequest+1
                let request = tipRequest
                let invoker = InvokerService.invoker
                let preview = this.tabInfo(tab).preview
                let width,height = Dpi.scale TabPreviewPicture.width,Dpi.scale TabPreviewPicture.height
                let picture () = try TabPreviewPicture.fit width height (preview()) with _ -> None
                let (Tab hwnd) = tab
                // A minimized window's picture is its icon, drawn from the group's own state: here.
                if _os.windowFromHwnd(hwnd).isMinimized then this.showTip(tab,picture())
                else
                    Threading.ThreadPool.QueueUserWorkItem(fun _ ->
                        let picture = picture()
                        invoker.asyncInvoke(fun () ->
                            match picture with
                            | Some image when request=tipRequest && tipTarget=Some(TabTitle tab) -> this.showTip(tab,Some image)
                            | Some image -> image.Dispose()
                            | None -> if request=tipRequest && tipTarget=Some(TabTitle tab) then this.showTip(tab,None))) |> ignore
            | Some(offset,sprite) -> this.showSpriteTip(offset,sprite,None)
            | None -> this.hideTitle()
        | _ -> this.hideTitle()

    /// A preview can arrive after the strip has changed. Text-only tips already have the current sprite.
    member private this.showTip(tab:Tab,picture:Bitmap option) =
        match this.tipSprite tab with
        | Some(offset,sprite) -> this.showSpriteTip(offset,sprite,picture)
        | None ->
            picture |> Option.iter(fun image -> image.Dispose())
            titleTip |> Option.iter(fun tip -> tip.hide())

    member private this.showSpriteTip(offset:Pt,sprite:TabSprite<Tab>,picture:Bitmap option) =
        let renamed = (this.tabInfo sprite.id).isRenamed
        if picture.IsSome || renamed || sprite.titleCut then
            let anchor = Rect(location.add(offset),sprite.size)
            let text =
                if renamed then
                    let (Tab hwnd) = sprite.id
                    let original = _os.windowFromHwnd(hwnd).text
                    if String.IsNullOrEmpty original then sprite.displayInfo.text else original
                else sprite.displayInfo.text
            this.showTipText(text,sprite.displayInfo.textFont,anchor,picture)
        else this.hideTitle()

    member private this.showTipText(text,font,anchor:Rect,picture:Bitmap option,?aim:Point) =
        let tip =
            match titleTip with
            | Some tip -> tip
            | None ->
                let tip = new TabTitleTip(this.hwnd)
                titleTip <- Some tip
                tip
        tip.show(text,font,anchor.Rectangle,?pointerX=(aim |> Option.map(fun pt -> pt.X)),
                 // Beside a column, toward the window: below a tab it covered the next one.
                 ?side=(if this.isVertical then Some this.dock else None),
                 ?pointerY=(aim |> Option.map(fun pt -> pt.Y)),?image=picture)

    member internal _.titleTipShown = titleTip |> Option.exists(fun tip -> tip.Visible)

    member _.stackMenu = stackMenuEvent.Publish
    member internal _.openStackMenu
        with get() = openStackMenuCell.value
        and set value = openStackMenuCell.set(value)
    member internal _.stackPress = stackPressEvent.Publish
    member _.captionMenu = captionMenuEvent.Publish
    member _.captionMove = captionMoveEvent.Publish

    member private _.endCaption() =
        let moved = captionPress |> Option.exists(fun drag -> drag.last.IsSome)
        captionPress <- None
        captionDragTimer.Stop()
        if moved then
            captionMoveEvent.Trigger(None)

    member private this.finishCaption() =
        if captionPress.IsSome then
            this.endCaption()
            this.window.releaseCapture()
            this.refreshHover()

    member _.captionLayers with set value = readCaptionLayers <- value

    /// DeferWindowPos rejects SWP_ASYNCWINDOWPOS. Keep hung apps on the async fallback.
    member private this.batchCaption(app:(IntPtr * Pt) option, strip:Pt) =
        let single,border = readCaptionLayers()
        if not single || relocating || (app |> Option.exists(fun (hwnd,_) -> WinUserApi.IsHungAppWindow(hwnd))) then false else
        let point = strip.add(this.renderedShift)
        let shadow = shadowWindow |> Option.bind(fun window -> window.moveTarget(point))
        let mutable batch = WinUserApi.BeginDeferWindowPos(4)
        let add handle (at:Pt) =
            if batch<>IntPtr.Zero then
                batch <- WinUserApi.DeferWindowPos(batch,handle,IntPtr.Zero,at.x,at.y,0,0,moveFlags)
        app |> Option.iter(fun (hwnd,next) -> add hwnd next)
        add this.hwnd point
        shadow |> Option.iter(fun (handle,at) -> add handle at)
        border |> Option.iter(fun handle ->
            let origin = (_os.windowFromHwnd handle).bounds.location
            add handle (origin.add(strip.sub location)))
        relocating <- true
        try
            if batch=IntPtr.Zero || not (WinUserApi.EndDeferWindowPos(batch)) then false
            else
                entryTimer.Stop()
                destination <- strip
                location <- strip
                true
        finally relocating <- false

    /// Windows already moved the app. Reposition only our layers, once per new frame.
    member internal this.followNativeCaption(frame:Rect) =
        match ownerFrame with
        | Some previous when previous.size=frame.size && previous.location<>frame.location &&
                             this.isUnified && this.visible && not mergePreview && captionPress.IsNone ->
            let strip = location.add(frame.location.sub previous.location)
            if this.batchCaption(None,strip) then ownerFrame <- Some frame
        | _ -> ()

    member private this.moveCaption(at:Pt, ?released:bool) =
        match captionPress with
        | None -> ()
        | Some drag when zorderCell.value.tryHead<>Some drag.pressedTab || not this.visible -> this.finishCaption()
        | Some drag ->
            let delta = at.sub drag.start
            let threshold = SystemInformation.DragSize
            let next = drag.origin.add delta
            if drag.last<>Some next &&
               (drag.last.IsSome || abs delta.x*2>=threshold.Width || abs delta.y*2>=threshold.Height) then
                let (Tab hwnd) = drag.pressedTab
                let target = _os.windowFromHwnd(hwnd)
                if target.isMinimized then this.finishCaption()
                elif target.isMaximized then
                    // Inside a maximized window the press is on its caption. Let Windows
                    // restore under the pointer and own the rest of the move, including Snap.
                    this.finishCaption()
                    if drag.last.IsNone && not (defaultArg released false) then
                        target.setForeground(false)
                        let point = (drag.start.y <<< 16) ||| (drag.start.x &&& 0xffff)
                        WinUserApi.PostMessage(hwnd,WindowMessages.WM_NCLBUTTONDOWN,
                                               IntPtr(HitTestMousePositionCodes.HTCAPTION),IntPtr(point)) |> ignore
                else
                    // The pointer starts outside the app, where a posted caption press
                    // may be ignored. Move its window and let the group follow as usual.
                    if drag.last.IsNone then target.setForeground(false)
                    drag.last <- Some next
                    if this.batchCaption(Some(hwnd,next),drag.stripOrigin.add(delta)) ||
                       WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,next.x,next.y,0,0,moveFlags ||| SetWindowPosFlags.SWP_ASYNCWINDOWPOS) then
                        let frame = Rect(drag.frame.location.add(delta),drag.frame.size)
                        captionMoveEvent.Trigger(Some(drag.pressedTab,frame))
                    else this.finishCaption()

    member private this.wndProc(msg:Win32Message) =
        // Where the frame on screen sits in the full strip: collapsed, expanded or part way.
        let mousePt() = msg.lParam.location.add(this.renderedShift)
        let clickKeys() =
            let flags = int msg.wParam
            (if flags &&& MouseMessageKeyStateMask.MK_CONTROL<>0 then Keys.Control else Keys.None) |||
            (if flags &&& MouseMessageKeyStateMask.MK_SHIFT<>0 then Keys.Shift else Keys.None)
        let blankCaption pt =
            this.isUnified && reveal>=1.0 && not mergePreview && not this.batchCovered &&
            Rect(Pt(),this.size).containsPoint(pt) && (this.hitAt pt).IsNone && zorderCell.value.tryHead.IsSome
        let mouseDown btn =
            let pt = mousePt()
            if btn=MouseRight then this.beginRowDrag(pt)
            if btn<>MouseLeft || not (this.beginColumnInteraction(pt)) then
                this.processMouse(MouseClick(pt, btn, MouseDown, clickKeys()))
            msg.def()
        let mouseUp btn =
            if btn=MouseLeft && (columnResize.IsSome || columnScroll.IsSome) then
                columnResize <- None
                columnScroll <- None
                this.delayScrollCollapse()
                this.window.releaseCapture()
                this.refreshHover()
            elif btn=MouseRight && (this.moveRowDrag(mousePt()) |> ignore; this.endRowDrag()) then this.refreshHover()
            else this.processMouse(MouseClick(mousePt(), btn, MouseUp, clickKeys()))
            msg.def()
        let mouseDblClick btn =
            let keys = clickKeys()
            // Windows sends a double-click in place of the second button-down.
            let action = if btn=MouseLeft && keys<>Keys.None then MouseDown else MouseDblClick
            this.processMouse(MouseClick(mousePt(), btn, action, keys))
            msg.def()

        //don't callback until the window has been created
        if layeredWindowCell.value.IsSome then
            monitor.windowMsg(msg)

        match msg.msg with
        | message when message = shadowRefreshMessage ->
            // Windows can hide the strip with its previous owner during a switch.
            // Once ownership settles, show the retained pixels without raising the group.
            if hiddenOwner<>IntPtr.Zero && this.visible && not mergePreview && not (WinUserApi.IsWindowVisible this.hwnd) then
                let owner = this.window.parent
                if owner.hwnd<>hiddenOwner && owner.isVisible && not owner.isMinimized && not (WindowCloaking.IsCloaked owner.hwnd) then
                    WinUserApi.SetWindowPos(this.hwnd,IntPtr.Zero,0,0,0,0,
                        moveFlags ||| SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_SHOWWINDOW) |> ignore
            shadowRefreshPending <- false
            shadowWindow |> Option.iter (fun shadow -> shadow.sync())
            0
        | WindowMessages.WM_WINDOWPOSCHANGED
        | WindowMessages.WM_SHOWWINDOW ->
            let result = msg.def()
            if not relocating then
                if not this.visible || mergePreview || WinUserApi.IsWindowVisible msg.hwnd then
                    hiddenOwner <- IntPtr.Zero
                elif hiddenOwner=IntPtr.Zero then
                    hiddenOwner <- this.window.parent.hwnd
                shadowWindow |> Option.iter (fun shadow -> shadow.sync())
                this.refreshShadow()
            result
        | WindowMessages.WM_MOUSEACTIVATE ->
            MouseActivateReturnCodes.MA_NOACTIVATE
        | WindowMessages.WM_MOUSEMOVE ->
            let pt = mousePt()
            match columnResize,columnScroll with
            | _ when captionPress.IsSome ->
                if (int msg.wParam &&& 1)=0 then this.finishCaption()
                else this.moveCaption(this.toScreen pt)
            | _ when this.moveRowDrag(pt) -> ()
            | Some(start,width,growsRight),_ ->
                let delta = this.toScreen(pt).x-start
                let logical = int(Math.Round(float delta*96.0/float(Dpi.value())))
                let next = between SettingsCatalog.columnWidthRange (width+(if growsRight then logical else -logical))
                if next<>width then columnResized <- true
                // Pulling the edge out of an icons-only column shows the titles.
                if columnResized then this.setColumnWidth(next,next<>width,true)
            | _,Some(start,offset) ->
                let travel = this.ts.scrollTrack.height-(this.ts.scrollThumb |> Option.map(fun thumb -> thumb.height) |> Option.defaultValue 0)
                if travel>0 then this.scrollColumnTo(offset+(pt.y-start)*this.ts.scrollMaximum/travel)
            | _ -> this.processMouse(MouseMove(pt))
            msg.def()
        | 0x0215 -> // Another window took the capture; stop before the next movement.
            captionRightDown <- false
            this.endCaption()
            columnResize <- None
            columnScroll <- None
            // A row still held is let go where it is; one just let go has been placed already.
            if rowPress.IsSome then
                rowPress <- None
                rowDragging <- false
                rowDragTimer.Stop()
                rowSlideCell.set(None)
                if columnHeld.IsSome then
                    columnHeld <- None
                    dockChangedEvent.Trigger()
            msg.def()
        | WindowMessages.WM_SETCURSOR when rowDragging ->
            Cursor.Current <- this.dragCursor
            1
        // Windows asks again on button-down, even if there was no mouse move.
        | WindowMessages.WM_SETCURSOR when this.overStackButton ->
            Cursor.Current <- Cursors.Hand
            1
        | WindowMessages.WM_LBUTTONDOWN when blankCaption (mousePt()) ->
            let (Tab hwnd as tab) = this.top
            let target = _os.windowFromHwnd(hwnd)
            captionPress <- Some {pressedTab=tab;start=this.toScreen(mousePt());origin=target.bounds.location;stripOrigin=location;frame=target.visibleBounds;last=None}
            this.window.setCapture()
            captionDragTimer.Start()
            0
        | WindowMessages.WM_LBUTTONUP when captionPress.IsSome ->
            this.moveCaption(this.toScreen(mousePt()),released=true)
            this.finishCaption()
            0
        | WindowMessages.WM_LBUTTONDBLCLK when blankCaption (mousePt()) ->
            let (Tab hwnd) = this.top
            let maximized = WinUserApi.IsZoomed(hwnd)
            if maximized || (WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_STYLE).ToInt64() &&& int64 WindowsStyles.WS_MAXIMIZEBOX)<>0L then
                let command = if maximized then SystemMenuCommandValues.SC_RESTORE else SystemMenuCommandValues.SC_MAXIMIZE
                WinUserApi.PostMessage(hwnd,WindowMessages.WM_SYSCOMMAND,IntPtr(command),IntPtr.Zero) |> ignore
            0
        | WindowMessages.WM_LBUTTONDOWN -> mouseDown MouseLeft
        | WindowMessages.WM_LBUTTONUP -> mouseUp MouseLeft
        | WindowMessages.WM_LBUTTONDBLCLK -> mouseDblClick(MouseLeft)
        | WindowMessages.WM_RBUTTONDOWN when blankCaption (mousePt()) ->
            captionRightDown <- true
            this.window.setCapture()
            0
        | WindowMessages.WM_RBUTTONUP when captionRightDown ->
            let pt = mousePt()
            captionRightDown <- false
            this.window.releaseCapture()
            if blankCaption pt then captionMenuEvent.Trigger(this.top,pt)
            0
        | WindowMessages.WM_RBUTTONDOWN -> mouseDown MouseRight
        | WindowMessages.WM_RBUTTONUP -> mouseUp MouseRight
        | WindowMessages.WM_MBUTTONDOWN -> mouseDown MouseMiddle
        | WindowMessages.WM_MBUTTONUP -> mouseUp MouseMiddle
        | WindowMessages.WM_MOUSELEAVE when rowPress.IsSome || captionPress.IsSome ->
            // The pointer off the strip while the right button holds the row: the timer keeps
            // the row with the pointer, and ends the press when the button is let go.
            msg.def()
        | WindowMessages.WM_MOUSELEAVE ->
            // Pressing a tab hands the capture to the drag check, and Windows reports that as the
            // pointer leaving while it is still on the tab: auto-hide then began to collapse the
            // strip under the held button. Hover holds until the button is let go, then follows
            // where the pointer really is.
            if this.isVertical && WinUserApi.GetCapture()=IntPtr.Zero && this.pointerInside then
                // Expanding a layered column can deliver a stale leave at its attached edge.
                this.refreshHover(trackLeave=false)
                captureWatch.Start()
            elif this.waitForAddButton(false) || (WinUserApi.GetCapture()<>IntPtr.Zero && this.pointerInside) then captureWatch.Start()
            else this.processMouse(MouseLeave)
            msg.def()
        | _ ->
            msg.def()

    member private _.matchedCaption =
        if joinRadius.value.IsNone || not matchCaptionCell.value || SystemInformation.HighContrast then None else
        UnifiedBar.colorFor zorderCell.value captionColors.value

    member private this.appearance =
        let baseAppearance = appearanceCell.value.Value
        match this.matchedCaption with
        | Some color -> UnifiedBar.matchCaption color baseAppearance
        | None when baseAppearance.tabEffects.glassLayer.IsSome -> TabGlass.centered this.size.Size baseAppearance
        | None -> baseAppearance
    member private this.top = zorderCell.value.head
    member private this.isEmpty = this.lorder.isEmpty
    member private this.location = location
    // Used by native performance/regression hosts to verify that unchanged
    // hover and movement do not regenerate pixels; not a user-facing setting.
    member internal _.renderCount = renderedFrames
    /// The window's opacity as last shown, 255 solid, for the same hosts.
    member internal _.shownAlpha = lastAlpha

    /// Keep the outline relative to its owner. During a drag the frame and strip
    /// receive their new screen positions in separate callbacks.
    member private this.refreshOutline(repaint:bool) =
        if trackingOutline then
            if repaint then
                localOutline <-
                    if mergePreview || not this.visible || this.isEmpty || this.batchCovered then Rectangle.Empty
                    elif not this.showInside && reveal<1.0 then Rectangle.Empty
                    elif joinRadius.value.IsSome && reveal>=1.0 then Rectangle(Point.Empty,this.size.Size)
                    elif joinRadius.value.IsSome && reveal<=0.0 && not hideCollapsedBarCell.value then
                        Rectangle(0,0,max 1 (this.size.width-Dpi.scale TabGeometry.captionButtonsReserve),this.ts.collapsedHeight)
                    elif reveal>0.0 then
                        let position = if reorderOffsets.IsEmpty then None else Some(reorderPosition paintedReorder)
                        let frame = this.paintedStrip
                        let outline = frame.outlineBoundsAt position
                        Rectangle(outline.X,outline.Y+this.columnShift frame,outline.Width,outline.Height)
                    elif hideCollapsedBarCell.value then Rectangle.Empty
                    else
                        // The collapsed edge is still visible inside the window. Protect just
                        // those pixels, leaving the rest of a thick border in place.
                        let row = this.ts.outlineBounds
                        if this.isVertical then Rectangle(renderedShift.x,row.Y,Dpi.scale 4,row.Height)
                        else Rectangle(row.X,renderedShift.y,row.Width,this.ts.collapsedHeight)
            let next =
                match ownerFrame with
                | Some frame when not localOutline.IsEmpty ->
                    Rectangle(location.x-frame.x+localOutline.X,location.y-frame.y+localOutline.Y,localOutline.Width,localOutline.Height)
                | _ -> Rectangle.Empty
            if next<>outline then
                outline <- next
                outlineChangedEvent.Trigger()

    member _.outlineChanged = outlineChangedEvent.Publish
    member _.outlineAt(frame:Rectangle) =
        if outline.IsEmpty then Rectangle.Empty
        else Rectangle(frame.X+outline.X,frame.Y+outline.Y,outline.Width,outline.Height)
    member this.trackOutline enabled =
        if enabled<>trackingOutline then
            trackingOutline <- enabled
            if enabled then this.refreshOutline(true) else outline <- Rectangle.Empty

    member private this.update() =
        if not this.visible then this.hideTitle()
        let target = if this.isShrunk then 0.0 else 1.0
        dropRevealImages()
        if this.visible then
            if target<>revealTarget then
                revealTarget <- target
                // The first frame and an empty strip have nothing to move from.
                if renderedFrames>0L && not this.isEmpty && TabReveal.enabled() then
                    revealFrom <- reveal
                    revealClock.Restart()
                    revealTimer.Start()
                else
                    reveal <- target
                    revealTimer.Stop()
            this.paint()
        else
            revealTimer.Stop()
            revealTarget <- target
            reveal <- target
            shadowWindow |> Option.iter (fun shadow -> shadow.hide())
            if backdrop.IsValueCreated then backdrop.Value.Suspend()
            this.window.hide()
            this.refreshOutline(true)

    member private this.stepReorder(elapsed:float) =
        match stackMotion with
        | Some motion ->
            motionProgress <- motion.progress elapsed
            if motionProgress=motion.finish || not this.visible then stackMotion <- None
        | None when closing.IsSome ->
            motionProgress <- TabReveal.ease (min 1.0 (elapsed/TabReveal.duration))
            if elapsed>=TabReveal.duration || not this.visible then closing <- None
        | None ->
            if reorderRemaining()<=0.0 || not this.visible then reorderOffsets <- Map.empty
        if stackMotion.IsNone && closing.IsNone && reorderOffsets.IsEmpty then reorderTimer.Stop()
        if this.visible then this.paint()

    member private this.stepReveal(elapsed:float) =
        let span = TabReveal.duration*abs(revealTarget-revealFrom)
        let t = if span<=0.0 then 1.0 else min 1.0 (elapsed/span)
        reveal <- revealFrom+(revealTarget-revealFrom)*TabReveal.ease t
        if t>=1.0 then
            reveal <- revealTarget
            revealTimer.Stop()
            dropRevealImages()
        if this.visible then this.paint()

    member private this.paint() =
        // Both are always read: the painting listens to the cells it read last.
        let pending,held = dockPendingCell.value,dockHoldCell.value
        if not pending && not held then
            if mergePreview then previewDirty <- true
            else this.paintNow()

    member private this.paintNow() =
        if not reorderOffsets.IsEmpty then paintedReorder <- reorderRemaining()
        let image,offset =
            if reveal>=1.0 then this.renderAt false,0
            elif reveal<=0.0 then
                let offset =
                    if this.isVertical then
                        let anchoredRight = (this.dock=TabDockLeft) <> this.showInside
                        if anchoredRight then max 0 (this.size.width-Dpi.scale 4) else 0
                    else this.ts.collapsedOffset
                this.renderAt true,offset
            else
                let full,collapsed =
                    match revealImages with
                    | Some images -> images
                    | None ->
                        // The fully hidden target only exists for hit testing. Never
                        // cross-fade its opaque colours into the last visible frames.
                        let images = this.renderAt false,this.renderAt true
                        if hideCollapsedBarCell.value then
                            use g = (snd images).graphics
                            g.Clear(Color.Transparent)
                        revealImages <- Some images
                        images
                if this.isVertical then
                    TabReveal.sideFrame full.bitmap collapsed.bitmap reveal ((this.dock=TabDockLeft) <> this.showInside)
                else TabReveal.frame full.bitmap collapsed.bitmap reveal this.direction
        try
            renderedShift <-
                if this.isVertical && (stackMotion.IsSome || closing.IsSome) then this.frameOffset this.paintedStrip
                elif this.showsAddButton then this.paintedStrip.renderBounds.Location.Pt
                elif this.isVertical then Pt(offset,0) else Pt(0,offset)
            renderedFrames <- renderedFrames+1L
            // Zero makes a layered window pass the pointer through. Keep the edge hittable.
            lastAlpha <- if hideCollapsedBarCell.value && reveal<=0.0 then 1uy else this.alpha
            let origin = this.location.add(this.renderedShift)
            // Sprite rendering already produced a full ARGB frame. Avoid another
            // bitmap, scaling pass and show notification on every slide.
            let glass =
                match this.appearance.tabEffects with
                | {fill=GlassFill options; glassLayer=Some _} ->
                    options.tintOpacity<100 && not SystemInformation.HighContrast && not this.batchCovered && not this.isEmpty
                | _ -> false
            let mutable silhouette = None
            let upload (frame:Img) =
                let live = glass && reveal>=1.0 && backdrop.Value.TryPresent(origin.Point,frame.bitmap,lastAlpha,byte TabGlass.minAlpha)
                if live then
                    // Reuse the foreground scan unless the uploaded frame includes the window corners.
                    if obj.ReferenceEquals(image.bitmap,frame.bitmap) then silhouette <- Some backdrop.Value.ShadowMask
                else
                    if backdrop.IsValueCreated then backdrop.Value.Suspend()
                    if glass && reveal>0.0 then TabGlass.protect frame.bitmap
                    Win32Helper.UpdateLayeredWindow(this.hwnd,origin.Point,frame.bitmap,lastAlpha)
                if not this.window.isVisible then this.window.showNoActivate()
            // Only extend the final upload. The shadow, drag image and reveal animation
            // must still end at the original bottom of the strip.
            match joinRadius.value with
            | Some radius when radius>0 && reveal>=1.0 && not this.batchCovered && image.height>=this.size.height ->
                let row = Rectangle(-renderedShift.x,-renderedShift.y,this.size.width,this.size.height)
                let style = this.appearance
                let corners = defaultArg this.matchedCaption style.tabNormalBgColor
                let joined = UnifiedBar.join corners row radius image.bitmap
                try upload joined
                finally joined.bitmap.Dispose()
            | _ -> upload image
            this.refreshOutline(true)
            shadowWindow |> Option.iter (fun shadow ->
                if reveal<1.0 || this.isEmpty || this.batchCovered || (this.isVertical && SystemInformation.HighContrast) then shadow.hide()
                else shadow.update(image, lastAlpha, this.direction, flush=(TabShadow.flushOn this.dock this.direction),
                                   glass=this.appearance.tabEffects.glassLayer.IsSome,?silhouette=silhouette))
        finally
            image.bitmap.Dispose()

    /// The opacity setting while the pointer is elsewhere; solid while it is over a tab, while a
    /// tab is held or dragged, and in high contrast. The tab under the pointer already repaints
    /// the strip as it changes, so this adds no painting as the pointer moves.
    member private this.alpha =
        let solid = hoverCell.value.IsSome || capturedCell.value.IsSome || slideCell.value.IsSome || SystemInformation.HighContrast
        if solid || opacityCell.value>=100 then 255uy else byte (opacityCell.value*255/100)

    member private this.render : Img = this.renderAt this.isShrunk

    member private this.batchCovered =
        let hidden,covered = batchMask.value
        rowCovered.value || covered || (not hidden.IsEmpty && this.lorder.list |> List.forall hidden.Contains)

    member _.coverRow covered = rowCovered.set covered

    member this.maskBatch(hidden,covered) =
        this.withUpdate(fun () ->
            if not (List.isEmpty hidden) then
                // Once a drag starts the capture window takes the release, even on cancellation.
                capturedCell.set(None)
                stackHotSpot <- None
            batchMask.set(Set.ofList hidden,covered))

    member private this.renderAt collapsed : Img =
        if this.batchCovered then
            // Keep the native strip hittable for routing back into the row.
            let image = Img(this.ts.renderBounds.Size.Sz)
            use g = image.graphics
            g.Clear(Color.FromArgb(1,0,0,0))
            image
        else
            try
                let hidden,_ = batchMask.value
                let ts = this.paintedStrip
                let ts =
                    if hidden.IsEmpty then ts else
                    let keep tab = not(hidden.Contains tab)
                    if hidden.Count=1 && this.hasStacks then
                        let view = this.remainingStackLayout(Set.minElement hidden,this.lorder.where keep)
                        this.stripFor this.direction view
                    else
                        {ts with lorder=ts.lorder.where keep; zorder=ts.zorder.where keep; slide=None; held=None; expandedRow=None; columnReveal=None}.anchorStacks()
                let image =
                    if collapsed then ts.renderCollapsed
                    elif Map.isEmpty reorderOffsets then ts.render
                    else ts.renderAt(reorderPosition paintedReorder)
                let image =
                    if joinRadius.value.IsSome && this.showInside then UnifiedBar.maximizedWith ts.barAppearance collapsed image
                    elif joinRadius.value.IsSome && not collapsed then UnifiedBar.compose ts.barAppearance ts.renderBounds ts.size.Size image
                    else image
                // Keep the expanded frame at its hover colours through the leave
                // delay and slide. Only the resting edge should dim under it.
                if (collapsed || not pointerRevealCell.value) && dimmedCell.value && not SystemInformation.HighContrast then
                    let keep =
                        if collapsed then None else
                        let origin = ts.renderBounds.Location
                        ts.zorder.tryHead |> Option.map(fun tab ->
                            let rect = ts.tabBounds tab
                            Rectangle(rect.X-origin.X,rect.Y-origin.Y,rect.Width,rect.Height))
                    let bar =
                        match this.appearance.tabEffects.fill with
                        | MaterialFill(Decorative TabMotif.Cassette,_) -> this.appearance.tabBorderColor
                        | _ -> this.appearance.tabNormalBgColor
                    let dim =
                        match this.matchedCaption with
                        | Some _ -> TabDimming.renderWithOffset (Theme.blend Theme.dimAmount Color.Black bar)
                        | None -> TabDimming.render bar
                    try Img(dim keep image.bitmap)
                    finally image.bitmap.Dispose()
                else image
            with ex ->
                Img(Sz(1,1))


    member internal this.withUpdate f =
        Cell.beginUpdate()
        try f()
        finally Cell.endUpdate()

    member private this.move() =
        // Layered HWNDs retain their pixels. Moving them needs neither a new
        // strip bitmap nor extraction/comparison of the shadow silhouette.
        relocating <- true
        try
            this.window.updateLocation(this.location.add(this.renderedShift))
            this.refreshOutline(false)
            shadowWindow |> Option.iter(fun shadow -> shadow.move())
        finally relocating <- false

    // Run after Windows finishes activation/owner popup bookkeeping. Coalescing
    // prevents resize/move message bursts from producing redundant refreshes.
    member this.refreshShadow() =
        if this.hwnd <> IntPtr.Zero && shadowWindow.IsSome && not shadowRefreshPending then
            shadowRefreshPending <- true
            if not (WinUserApi.PostMessage(this.hwnd, shadowRefreshMessage, IntPtr.Zero, IntPtr.Zero)) then
                shadowRefreshPending <- false

    member this.hwnd = hwndRef.Value
    
    member this.addTabSlide tab (slide:Option<_>) =
        let previousCount = this.tabs.count
        Cell.beginUpdate()
        let addToEnd(l:Cell<List2<_>>)=
            if l.value.any((=) tab).not then
                l.map(fun l -> l.append(tab))
        addToEnd(lorderCell)
        addToEnd(zorderCell)
        slide.iter <| fun slide ->
            this.slide <- Some(slide)
        Cell.endUpdate()
        if this.tabs.count<>previousCount then
            // A new automatic member also carries its stack's override through a restart.
            let choice,style = this.savedStack stackState.value tab
            if style<>FollowStackSetting then stackChoiceChangedEvent.Trigger(tab,choice,style)
            dockChangedEvent.Trigger()
    
    member this.addTab tab = this.addTabSlide tab None

    member this.removeTab tab = this.removeTabCore(tab,true)
    member internal this.removeDraggedTab tab = this.removeTabCore(tab,false)

    member private this.removeTabCore(tab,animate) =
        let before =
            if animate && this.visible && reveal>=1.0 && this.slide.IsNone && stackMotion.IsNone &&
               not this.batchCovered && this.tabs.count>1 && TabReveal.enabled() then Some this.paintedStrip
            else None
        Cell.beginUpdate()
        lorderCell.map(fun l -> l.where((<>) tab))
        zorderCell.map(fun z -> z.where((<>) tab))
        appKeys.Remove tab |> ignore
        if stackState.value.choices.ContainsKey tab || not stackState.value.expanded.IsEmpty || not stackState.value.styles.IsEmpty then
            this.applyStackState (this.withStackChoices(stackState.value.choices.Remove tab |> StackState.trim,None))
        marked.map(Set.remove tab)
        tabInfoCell.map(fun m -> m.remove tab)
        tabTint.map(fun m -> m.remove tab)
        captionColors.map(Map.remove tab)
        tabBgColor.map(fun m -> m.remove tab)
        this.ensureSelectedVisible()
        before |> Option.iter(fun row ->
            let order = this.visibleTabs
            match List.tryFindIndex ((=) tab) row.lorder.list with
            | Some index when not order.IsEmpty && List.removeAt index row.lorder.list=order ->
                let spans =
                    if row.isVertical then [||] else
                    order |> List.map(fun id -> let box = row.tabBounds id in box.Left,box.Right) |> List.toArray
                closing <- Some { order=order; dock=row.dock; width=row.size.width; spans=spans
                                  removed=index; scroll=row.scrollOffset }
                reorderOffsets <- Map.empty
                motionProgress <- 0.0
                reorderClock.Restart()
                reorderTimer.Start()
            | _ -> ())
        Cell.endUpdate()
        dockChangedEvent.Trigger()

    member this.tabs : Set2<Tab> = Set2(lorderCell.value)

    member this.lorder 
        with get() : List2<_> = lorderCell.value


    member this.movedTab =
        this.ts.movedTab |> Option.map(fun (tab,index) ->
            let view = this.stackLayout
            if view.groups.IsEmpty then tab,index else
            let at = view.dropIndex this.lorder tab index
            // A mixed stack's unpinned windows still follow all pinned ones in the full order.
            let pinned = this.lorder.list |> List.takeWhile(fun t -> (this.tabInfo t).isPinned) |> List.length
            tab,if (this.tabInfo tab).isPinned then min (max 0 (pinned-1)) at else max pinned at)

    member this.moveTab(tab, index) =
        this.withUpdate(fun () ->
            lorderCell.set(lorderCell.value.move((=) tab, index))
            this.ensureSelectedVisible())
        monitor.tabMoved(tab, index)
        tabMovedEvent.Trigger(tab, index)

    member this.tabMoved = tabMovedEvent.Publish

    member this.zorder
        with get() = zorderCell.value
        and set(zorder:List2<Tab>) =
            let next = zorder.where(this.tabs.contains)
            if next.list <> zorderCell.value.list then
                this.withUpdate(fun () ->
                    zorderCell.set(next)
                    this.ensureSelectedVisible())

    member this.sprite = this.ts.sprite

    member this.tabSprites = this.ts.tabSprites
            
    member this.iconChoice = if iconsChosen then Some iconOnlyCell.value else None
    member this.iconSetting = iconOnlyCell.value
    member this.restoreIcons choice =
        let value = defaultArg choice defaultIcons
        if iconsChosen<>choice.IsSome || iconOnlyCell.value<>value then
            iconsChosen <- choice.IsSome
            iconOnlyCell.set(value)
            dockChangedEvent.Trigger()
            layoutChangedEvent.Trigger(iconsChosen)

    member this.setDefaultIcons value =
        defaultIcons <- value
        if not iconsChosen then this.restoreIcons None

    member this.isIconOnly
        with get() = iconOnlyCell.value || (this.isVertical && columnWidthValue=fst SettingsCatalog.columnWidthRange)
        and set(value) =
            this.restoreIcons(Some value)
            if this.isVertical && not value && columnWidthValue=fst SettingsCatalog.columnWidthRange then
                this.columnWidth <- SettingsCatalog.columnWidthDefault

    member this.dock
        with get() = dockCell.value
        and set(value) = this.applyDock(value,true)

    member internal this.globalDock = defaultDock
    member internal this.globalAlignment = alignmentMap.TryFind defaultAlignment |> Option.defaultValue TabCenter
    member this.dockChoice = if dockChosen then Some dockCell.value else None
    member this.restoreDock choice = this.applyDock(defaultArg choice defaultDock,choice.IsSome)
    member this.setDefaultDock value =
        defaultDock <- parseDock value
        if not dockChosen then this.restoreDock None

    member private this.applyDock(value,chosen) =
        dockChosen <- chosen
        // A new edge can be off screen. Keep the anchor only while restoring the initial dock.
        if value<>dockCell.value && ownerFrame.IsSome then dropFrame <- None
        this.hideTitle()
        endInward <- None
        try
            this.withUpdate(fun () ->
                slideCell.set(None)
                heldLayoutCell.set(None)
                scrollOffsetCell.set(0)
                if value<>dockCell.value then resetScrollAnimation()
                dockPendingCell.set(value<>dockCell.value)
                dockCell.set(value)
                this.ensureSelectedVisible())
            dockChangedEvent.Trigger()
            layoutChangedEvent.Trigger(chosen)
        finally
            // Placed by now; if nothing placed it, draw as it stands.
            this.withUpdate(fun () -> dockPendingCell.set(false))

    member this.layoutChanged = layoutChangedEvent.Publish
    member this.dockChanged = dockChangedEvent.Publish
    member this.columnWidth
        with get() = columnWidthValue
        and set(value) = this.setColumnWidth(value,false,true)

    member this.widthChoice = if widthChosen then Some columnWidthValue else None
    member this.restoreWidth choice = this.setColumnWidth(defaultArg choice defaultWidth,false,choice.IsSome)
    member this.setDefaultWidth value =
        defaultWidth <- value
        if not widthChosen then this.restoreWidth None

    /// Only the column edge reveals titles: a width from a layout or the settings keeps icons only.
    member private this.setColumnWidth(value,revealTitles,chosen) =
        let next = between SettingsCatalog.columnWidthRange value
        let reveal = revealTitles && iconOnlyCell.value
        if reveal then
            iconsChosen <- true
            iconOnlyCell.set(false)
        if next<>columnWidthValue || reveal || widthChosen<>chosen then
            widthChosen <- chosen
            columnWidthValue <- next
            dockChangedEvent.Trigger()
            layoutChangedEvent.Trigger(chosen)

    member private this.isColumnResizeEdge(pt:Pt) =
        if not this.isVertical || this.isShrunk || not (Rect(Pt(),this.size).containsPoint pt) then false
        else
            let growsRight = (this.dock=TabDockRight) <> this.showInside
            if growsRight then pt.x>=this.size.width-Dpi.scale 4 else pt.x<Dpi.scale 4

    member private this.beginColumnInteraction(pt:Pt) =
        if not this.isVertical || this.isShrunk then false
        elif this.isColumnResizeEdge(pt) then
            this.hideTitle()
            let width = if this.isIconOnly then fst SettingsCatalog.columnWidthRange else columnWidthValue
            columnResized <- false
            columnResize <- Some(this.toScreen(pt).x,width,(this.dock=TabDockRight) <> this.showInside)
            this.window.setCapture()
            true
        else
            let frame = this.paintedStrip
            let point = Pt(pt.x,pt.y-this.columnShift frame)
            match frame.scrollThumb with
            | Some thumb when frame.scrollTrack.containsPoint(point) ->
                this.hideTitle()
                scrollHover <- true
                scrollAnimation.Start()
                if thumb.containsPoint(point) then
                    columnScroll <- Some(pt.y,frame.scrollOffset)
                    this.window.setCapture()
                else this.scrollColumnTo(frame.scrollOffset+(if point.y<thumb.y then -frame.size.height else frame.size.height))
                true
            | _ -> false

    member this.scrollColumnTo(value) =
        if this.isVertical then
            this.hideTitle()
            this.withUpdate(fun () ->
                let offset = between (0,this.ts.scrollMaximum) value
                match stackMotion with
                | Some ({transition=ColumnTransition(first,count,_)} as motion) ->
                    stackMotion <- Some {motion with transition=ColumnTransition(first,count,offset)}
                | _ -> ()
                scrollOffsetCell.set(offset)
                hoverCell.set(None))

    member private this.dragScrollDirection(pt:Pt) =
        let margin = Dpi.scale 20
        let edge = min (Dpi.scale 24) (this.size.height/3)
        if pt.x < -margin || pt.x > this.size.width+margin || pt.y < -margin || pt.y > this.size.height+margin then 0
        elif pt.y<edge && scrollOffsetCell.value>0 then -1
        elif pt.y>=this.size.height-edge && scrollOffsetCell.value<this.ts.scrollMaximum then 1
        else 0

    member private this.updateDragScroll() =
        let active = this.isVertical && slideCell.value.IsSome &&
                     (dragScrollLocation |> Option.exists(fun pt -> this.dragScrollDirection(pt)<>0))
        if active then dragScrollTimer.Start() else dragScrollTimer.Stop()

    member this.dragScrollPoint
        with set(value) =
            dragScrollLocation <- value
            this.updateDragScroll()

    member this.isVertical = this.dock=TabDockLeft || this.dock=TabDockRight
    member private this.iconTabWidth = Dpi.scale 50
    /// Reserve the same window-corner inset before and after an accordion opens.
    member this.rowContentWidth =
        let dropdowns =
            this.stackLayout.marks |> Map.fold(fun hidden _ mark ->
                match mark with DropdownHead(count,_) -> hidden+count-1 | _ -> hidden) 0
        let count = lorderCell.value.count - dropdowns
        let width = if this.isIconOnly then this.iconTabWidth else this.appearance.tabMaxWidth
        count*width - max 0 (count-1)*this.appearance.tabOverlap +
            (if this.addButtonMode="Always" then TabAddButton.width this.appearance.tabHeight else 0)
    member this.columnContentHeight =
        let rows = this.stackLayout.order.count + (if this.addButtonMode="Always" then 1 else 0)
        TabMetrics.columnHeight rows this.appearance.tabHeight
    member internal this.foldedColumnHeight =
        let extra = this.stackLayout.marks |> Map.fold(fun n _ mark -> if mark=ExpandedMember then n+1 else n) 0
        this.columnContentHeight - extra*TabMetrics.rowStep this.appearance.tabHeight
    member private _.renderedShift = renderedShift
    member _.toScreen(pt:Pt) : Pt = location.add pt

    /// Each tab's place on screen, in the strip's order, as the row stands when out in full: for a
    /// window carried over the row by its own title bar, which the row may still be coming out for.
    member this.rowTabs =
        let row = this.ts
        let view = this.stackLayout
        this.lorder.list |> List.map(fun tab ->
            let r = row.tabBounds (view.slot tab)
            Rect(this.location.add(Pt(r.X,r.Y)),Sz(r.Width,r.Height)))
    member this.rowTab (tab:Tab) : Rect =
        let view = this.stackLayout
        let r = this.ts.tabBounds (view.slot tab)
        Rect(this.location.add(Pt(r.X,r.Y)),Sz(r.Width,r.Height))

    /// Scrolled-out tabs must not extend a title bar drag beyond the visible column.
    member this.visibleTabBounds : Rect =
        let row = this.ts
        let viewport = Rect(location,Sz(row.tabAreaWidth,row.tabAreaHeight))
        this.rowTabs |> List.reduce(fun a b -> a.union b) |> fun r -> r.intersection viewport

    /// The row drawn out in full, and where its top left is on screen; the caller disposes it.
    member this.rowImage() = this.renderAt false,this.location.add(this.frameOffset this.paintedStrip)
    /// The row drawn out in full as it would stand with `extra` (tabs of other groups, with their
    /// info) put in at `index`, and where its top left is on screen: each tab takes its shape
    /// from its place in that row, and `carried` is in front, as letting it go puts it, held up
    /// as a tab dragged in is. Changes nothing; the caller disposes the image.
    member this.rowImageWith(extra:(Tab * TabInfo) list, index:int, carried:Tab) =
        let added = extra |> List.map fst
        let own = this.lorder.list |> List.filter(fun tab -> not(List.contains tab added))
        let at = max 0 (min index own.Length)
        let order = List.take at own @ added @ List.skip at own
        let sprite = this.carriedRowSprite(extra,order,carried,false)
        let slots = order |> List.map(fun tab ->
            let r = sprite.tabBounds tab
            tab,Rect(this.location.add(r.Location.Pt),r.Size.Sz))
        let original = List.zip this.lorder.list this.rowTabs |> Map.ofList
        { image=(try sprite.render with _ -> Img(Sz(1,1)))
          origin=this.location.add(sprite.renderBounds.Location.Pt)
          slots=slots; original=original; vertical=sprite.isVertical }

    member this.carriedRowSprite(extra:(Tab * TabInfo) list,order:Tab list,carried,highlight,?stacks:DraggedStack list,?change:StackOperation) : TabStripSprite<Tab> =
        let badges = this.badges order
        let incoming = Map.ofList extra
        let stacks = defaultArg stacks []
        let added = extra |> List.map fst
        let front =
            if highlight then
                carried :: (stacks |> List.map(fun stack -> stack.representative)) @ added @ zorderCell.value.list
            else carried :: zorderCell.value.list @ added
        let order,front = List2(order),List2(List.distinct front)
        let view =
            if not highlight || (stacks.IsEmpty && not this.hasStacks) then TabStacks.plain order front
            else
                // Carried stacks keep their own shape even beside another stack of the same app.
                let state =
                    change |> Option.bind this.changedStack
                    |> Option.defaultWith(fun () -> TabStacks.carry stackState.value stacks (fun _ -> None))
                let app tab = if incoming.ContainsKey tab && not (tabInfoCell.value.contains tab) then "" else this.appOf tab
                TabStacks.layout stackModeCell.value state this.canStackTab app order front
        let info tab =
            let ti = match incoming.TryFind tab with Some value -> value | None -> this.tabInfo tab
            let display = this.displayInfo badges (Some carried) tab ti
            let display = {display with stack=view.marks.TryFind tab}
            if highlight && incoming.ContainsKey tab && display.bgColor.IsNone &&
               (Theme.tabTint SystemInformation.HighContrast display.tint).IsNone then
                {display with bgColor=Some(SettingsColors.current().accent)}
            else display
        { this.tsBase this.direction with
            tabs = Map2(view.order.map(fun tab -> tab,info tab))
            lorder = view.order
            zorder = view.front
            hover = None; captured = Some(carried,TabBackground); slide = None; held = None; expandedRow = None; showAddButton=false }.anchorStacks()

    /// Switching into an overflowing column keeps the selected window's row reachable.
    member private this.ensureSelectedVisible() =
        if this.isVertical && zorderCell.value.tryHead.IsSome then
            let index = this.stackLayout.order.findIndex((=)zorderCell.value.head)
            let top = index*this.ts.rowStep+Dpi.scale 4
            let bottom = top+this.ts.rowHeight
            let maximum = this.ts.scrollMaximum
            if maximum=0 then resetScrollAnimation()
            let desired =
                if keepColumnScroll then scrollOffsetCell.value
                elif top<scrollOffsetCell.value then top
                elif bottom>scrollOffsetCell.value+this.ts.tabAreaHeight then bottom-this.ts.tabAreaHeight
                else scrollOffsetCell.value
            let next = between (0,maximum) desired
            if next<>scrollOffsetCell.value then this.hideTitle()
            scrollOffsetCell.set(next)

    member this.isShrunk    
        with get() = isShrunkCell.value
        and set(newValue) =
            if not newValue || (columnResize.IsNone && columnScroll.IsNone) then isShrunkCell.set(newValue)

    member _.hideCollapsedBar
        with get() = hideCollapsedBarCell.value
        and set value = hideCollapsedBarCell.set(value)

    member this.isMouseOver = isMouseOverExport :> ICellOutput<_>

    /// A popup over the strip, such as its menu, takes the pointer without a move, so hover
    /// ends. When it goes, the pointer may still be over a tab: hover there again and track
    /// its leaving, as a move would.
    member this.refreshHover(?trackLeave:bool) =
        if this.visible && this.window.isVisible then
            let cursor = pointerSource()
            let point = Pt(cursor.X,cursor.Y)
            if this.pointerBounds.containsPoint(point) && this.pointerUncovered(point) then
                this.processMouse(MouseMove(Pt(cursor.X-location.x,cursor.Y-location.y)),?trackLeave=trackLeave)
            else this.processMouse(MouseLeave)

    /// Where the pointer is on screen; native hosts supply one instead of moving the real cursor.
    member internal _.pointer with get() = pointerSource and set(value) = pointerSource <- value

    member private this.pointerBounds : Rect =
        if this.isVertical && revealTarget>0.0 then
            let tolerance = Dpi.scale TabMetrics.sideHoverTolerance
            let tolerated =
                if this.dock=TabDockLeft then Rect(location.sub(Pt(tolerance,0)),Sz(this.size.width+tolerance,this.size.height))
                else Rect(location,Sz(this.size.width+tolerance,this.size.height))
            tolerated.union this.window.bounds
        else this.window.bounds

    /// Coordinate polling must respect popups covering the strip, while retaining the
    /// tolerance beyond its edge and the full target bounds during expansion.
    member private this.pointerUncovered(point:Pt,?allowGaps:bool) =
        let hit = WinUserApi.WindowFromPoint(point.POINT)
        if hit=IntPtr.Zero || hit=this.hwnd then true
        elif not (defaultArg allowGaps false) && this.window.bounds.containsPoint(point) then false
        else
            let root = WinUserApi.GetAncestor(hit,GetAncestorConstants.GA_ROOT)
            let rec above hwnd =
                hwnd<>IntPtr.Zero && (hwnd=root || above (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)))
            not (above (WinUserApi.GetWindow(this.hwnd,GetWindowConstants.GW_HWNDPREV)))

    member private this.pointerInside =
        let cursor = pointerSource()
        let point = Pt(cursor.X,cursor.Y)
        this.pointerBounds.containsPoint(point) && this.pointerUncovered(point)

    /// A new window can briefly cover the plus and send a leave without a move.
    /// Test the painted slot, including the part beyond a full row's viewport.
    member private this.waitForAddButton(recheck:bool) =
        if this.isVertical || not this.visible || not this.showsAddButton || addButtonModeCell.value<>"Hover" ||
           not (hoverCell.value |> Option.exists(fun (_,part) -> part.isAddButton)) then false
        else
            let cursor = pointerSource()
            let point = Pt(cursor.X,cursor.Y)
            let over = this.paintedStrip.buttonPlacement |> Option.exists(fun (_,slot) ->
                slot.Contains(cursor.X-location.x,cursor.Y-location.y))
            // As soon as the native button is back, resume normal leave tracking.
            over && not (recheck && WinUserApi.WindowFromPoint(point.POINT)=this.hwnd) &&
                    ((addClick.IsRunning && addClick.ElapsedMilliseconds<1000L) ||
                     this.pointerUncovered(point,allowGaps=true))

    /// A leave may already have removed the hover-only plus. Include its former
    /// slot, but keep the extra space out of hit testing and initial reveal.
    member internal this.pointerNearTabs =
        if not this.visible || not this.window.isVisible || this.isShrunk then false else
        let strip = { this.ts with showAddButton=TabAddButton.visible addButtonModeCell.value true }
        let bounds = strip.outlineBounds
        let cursor = pointerSource()
        let margin = Dpi.scale 16
        not bounds.IsEmpty &&
        Rectangle.Inflate(bounds,margin,margin).Contains(cursor.X-location.x,cursor.Y-location.y) &&
        this.pointerUncovered(Pt(cursor.X,cursor.Y),allowGaps=true)

    /// No room outside the window on its monitor, so the tabs sit inside its edge:
    /// true when the window is maximized, snapped to that edge, or moved against it.
    member this.isShownInside = showInsideExport :> ICellOutput<bool>

    member this.getAlignment direction = alignment.value.find(direction)

    /// The alignments chosen for this strip alone, which the default no longer changes.
    member this.inheritsAlignment = alignmentOverrides.IsEmpty
    member this.alignmentChoices = alignmentOverrides |> Set.toList |> List.map(fun direction -> direction, alignment.value.find direction)

    /// An alignment chosen puts a dragged row back on it.
    member this.setAlignment((direction, newAlignment)) =
        alignmentOverrides <- alignmentOverrides.Add(direction)
        alignment.map(fun m -> m.add direction newAlignment)
        positionCell.set(None)
        if this.isVertical then dockChangedEvent.Trigger()
        layoutChangedEvent.Trigger(true)

    /// Where the tabs were dragged to, as a share of the room left beside them along their
    /// edge, in place of their alignment: a row's offset in the strip, a column's place down
    /// the side of the window.
    member this.position
        with get() = positionCell.value
        and set(value:float option) =
            let value = value |> Option.map(fun fraction -> max 0.0 (min 1.0 fraction))
            if value<>positionCell.value then
                positionCell.set(value)
                if this.isVertical then dockChangedEvent.Trigger()
                layoutChangedEvent.Trigger(true)

    /// The tabs let go after a drag, with the tab they were dragged by and where they are now.
    member this.rowDragged = rowDraggedEvent.Publish

    /// A column's room along the side, set by its owner with each placement.
    member this.columnSpan with get() = columnRoom and set(value:int*int) = columnRoom <- value

    /// Where a column is held while dragged, as a share of its room; none otherwise.
    member this.columnSlide = columnHeld

    member private this.dragCursor = if this.isVertical then Cursors.SizeNS else Cursors.SizeWE

    /// The edge of the owner a point is at: within a band of it, between the corners. A corner is
    /// no edge's, so tabs slid all the way to the end of theirs do not turn into a column by that.
    member private this.edgeAt(frame:Rect, point:Pt) =
        let band = Dpi.scale 30
        let alongRow = point.x>frame.left+band && point.x<frame.right-band
        let alongColumn = point.y>frame.top+band && point.y<frame.bottom-band
        if alongRow && abs(point.y-frame.top)<=band then Some TabDockTop
        elif alongRow && abs(point.y-frame.bottom)<=band then Some TabDockBottom
        elif alongColumn && abs(point.x-frame.left)<=band then Some TabDockLeft
        elif alongColumn && abs(point.x-frame.right)<=band then Some TabDockRight
        else None

    /// Leave the current edge deliberately: the pointer at another edge, or the tabs at an end of
    /// this one drawn away from it. Held by a tab far along them, the tabs reach the end long
    /// before the pointer is anywhere near the next edge; drawn away from the edge then, they turn
    /// onto the edge at that end. Sliding them into the end turns nothing by itself: how far the
    /// pointer is drawn counts from their arriving there.
    /// `offset` is where the tabs were along their edge when pressed, `start` where the pointer was.
    member private this.dragDock(start:Pt, offset:float, point:Pt) =
        let dock = this.dock
        match ownerFrame with
        | None -> dock
        | Some frame ->
            let across = if this.isVertical then abs(point.x-start.x) else abs(point.y-start.y)
            match this.edgeAt(frame,point) with
            | Some edge when edge<>dock && (turnedAtEnd || across>=Dpi.scale 12) ->
                turnedAtEnd <- false
                endInward <- None
                edge
            | _ ->
                let slack = float(Dpi.scale 12)
                let room = if this.isVertical then float(snd columnRoom) else this.ts.rowSpan
                let reached = offset+float(if this.isVertical then point.y-start.y else point.x-start.x)
                let atFirst = reached<=slack
                let atLast = reached>=room-slack
                if not atFirst && not atLast then
                    endInward <- None
                    dock
                else
                    // How far the pointer is from the edge, into the window.
                    let inward =
                        max 0.0 (float(match dock with
                                       | TabDockTop -> point.y-start.y
                                       | TabDockBottom -> start.y-point.y
                                       | TabDockLeft -> point.x-start.x
                                       | TabDockRight -> start.x-point.x))
                    let anchor =
                        match endInward with
                        | Some value ->
                            let updated = min value inward
                            endInward <- Some updated
                            updated
                        | None ->
                            endInward <- Some inward
                            inward
                    if inward-anchor<float(Dpi.scale 60) then dock
                    else
                        // Tabs filling their edge are at both ends: the pointer's half of it decides.
                        let first =
                            if atFirst && atLast then
                                if this.isVertical then point.y<frame.top+frame.height/2 else point.x<frame.left+frame.width/2
                            else atFirst
                        turnedAtEnd <- true
                        endInward <- None
                        match this.isVertical,first with
                        | false,true -> TabDockLeft
                        | false,false -> TabDockRight
                        | true,true -> TabDockTop
                        | true,false -> TabDockBottom

    /// Where a column sits in its room now, in pixels: as dragged to, else as aligned.
    member private this.columnOffset =
        let _,spare = columnRoom
        match positionCell.value with
        | Some fraction -> fraction*float spare
        | None -> match alignment.value.find TabUp with TabLeft -> 0.0 | TabCenter -> float spare/2.0 | TabRight -> float spare

    /// The right button down on a tab: the tabs follow the pointer along their edge once it
    /// moves, so they can be put anywhere beside the window. A tab's close button, and a
    /// column collapsed by auto-hide, keep the press for the menu alone.
    member private this.beginRowDrag(pt:Pt) =
        if not (this.isVertical && this.isShrunk) then
            match this.hitAt(pt) with
            | Some(tab,(TabBackground | TabIcon)) ->
                // A layout held from a close is let go: the row is being laid out anew.
                heldLayoutCell.set(None)
                let offset = if this.isVertical then this.columnOffset else snd this.ts.layout
                rowPress <- Some(this.toScreen pt,offset,tab)
                rowDragging <- false
                endInward <- None
                turnedAtEnd <- false
                this.window.setCapture()
                rowDragTimer.Start()
            | _ -> ()

    /// True while the right button holds the tabs: the move is theirs, not a hover.
    member private this.moveRowDrag(pt:Pt) =
        match rowPress with
        | Some(start,initialOffset,tab) ->
            let point = this.toScreen pt
            let next = this.dragDock(start,initialOffset,point)
            let changingEdge = next<>this.dock
            if changingEdge then dockHoldCell.set(true)
            try
                let moved,startOffset =
                    if not changingEdge then
                        (if this.isVertical then point.y-start.y else point.x-start.x),initialOffset
                    else
                        rowSlideCell.set(None)
                        columnHeld <- None
                        this.dock <- next
                        let origin = this.toScreen(this.tabLocation tab)
                        let offset =
                            if this.isVertical then this.columnOffset+float(point.y-origin.y-Dpi.scale 12)
                            else snd this.ts.layout+float(point.x-origin.x-Dpi.scale 12)
                        rowPress <- Some(point,offset,tab)
                        0,offset
                if not rowDragging && (changingEdge || abs moved>=Dpi.scale 4) then
                    rowDragging <- true
                    this.hideTitle()
                if rowDragging then
                    Cursor.Current <- this.dragCursor
                    if this.isVertical then
                        let _,spare = columnRoom
                        let offset = max 0.0 (min (float spare) (startOffset+float moved))
                        let held = Some(if spare<=0 then 0.0 else offset/float spare)
                        if held<>columnHeld then
                            columnHeld <- held
                            dockChangedEvent.Trigger()
                    else this.withUpdate(fun () -> rowSlideCell.set(Some(max 0.0 (min this.ts.rowSpan (startOffset+float moved)))))
                true
            finally
                if changingEdge then dockHoldCell.set(false)
        | None -> false

    /// The right button let go. Dragged tabs stay where they are, as a share of the room
    /// beside them. True when they were dragged, so the release opens no menu.
    member private this.endRowDrag() =
        match rowPress with
        | None -> false
        | Some(_,_,tab) ->
            rowPress <- None
            endInward <- None
            turnedAtEnd <- false
            rowDragTimer.Stop()
            let dragged = rowDragging
            rowDragging <- false
            // The tabs are put in their place in the same frame the drag ends, before the capture
            // goes: let go first, they were drawn back where they started for a frame.
            let placed =
                match rowSlideCell.value, columnHeld with
                | Some offset, _ when dragged && not this.isVertical ->
                    let ts = this.ts
                    let fraction = if ts.rowSpan<=0.0 then 0.0 else max 0.0 (min 1.0 (offset/ts.rowSpan))
                    this.withUpdate(fun () ->
                        rowSlideCell.set(None)
                        capturedCell.set(None)
                        positionCell.set(Some fraction))
                    Some fraction
                | _, Some held when dragged && this.isVertical ->
                    columnHeld <- None
                    this.withUpdate(fun () ->
                        capturedCell.set(None)
                        positionCell.set(Some held))
                    dockChangedEvent.Trigger()
                    Some held
                | _ ->
                    rowSlideCell.set(None)
                    columnHeld <- None
                    None
            this.window.releaseCapture()
            match placed with
            | Some fraction ->
                layoutChangedEvent.Trigger(true)
                rowDraggedEvent.Trigger(tab,fraction)
                true
            | None -> dragged

    /// A shortcut can temporarily replace both a dragged position and inherited alignments.
    member this.restoreAlignment(choices,position) =
        alignmentOverrides <- Set.empty
        this.setDefaultAlignment defaultAlignment
        List.iter this.setAlignment choices
        this.position <- position

    member this.setDefaultAlignment(value:string) =
        defaultAlignment <- value
        let next = alignmentMap.TryFind(value) |> Option.defaultValue TabCenter
        alignment.map(fun current ->
            [TabUp;TabDown] |> List.fold (fun result direction ->
                if alignmentOverrides.Contains(direction) then result else result.add direction next) current)
        if this.isVertical then dockChangedEvent.Trigger()
        layoutChangedEvent.Trigger(false)
            
    /// How a row is drawn, inside the window's edge or outside it; the bottom row mirrors the top.
    member internal this.directionFor(inside:bool) =
        match dockCell.value with
        | TabDockBottom -> if inside then TabUp else TabDown
        | _ -> if inside then TabDown else TabUp

    member this.direction = this.directionFor showInsideCell.value
    
    member this.tabInfo tab : TabInfo = 
        tabInfoCell.value.tryFind(tab).def({
            text = ""
            isRenamed = false
            tagDots = []
            splitOwner = System.IntPtr.Zero
            splitTrail = None
            isPinned = false
            iconSmall = System.Drawing.SystemIcons.Application
            iconBig = System.Drawing.SystemIcons.Application
            cachedPreview = fun _ -> Img(Sz(1,1))
            preview = fun() -> Img(Sz(1,1))
        })

    member this.setTabInfo((tab, tabInfo)) = 
        tabInfoCell.map(fun m -> m.add tab tabInfo)

    member internal this.hasTabInfo(tab) = tabInfoCell.value.contains(tab)
            
    member this.tabLocation tab = this.ts.tabLocation (this.stackLayout.slot tab)

    /// The grabbed tab after the row fits the incoming window and the drag slide ends.
    member this.dropTabBounds(drag:TabDragInfo, placement:TabStripPlacment) =
        let direction = this.directionFor placement.showInside
        let bounds = placement.bounds
        let area = this.workAreaAt bounds
        let row =
            { this.tsBase direction with
                size=bounds.size; slide=None; visibleSpan=None; expandedRow=None
                buttonScreen=if area.Right<bounds.width then None else this.buttonScreenAt(area,bounds.size,placement.showInside)
                centerShift=if placement.showInside && this.dock=TabDockTop then float(this.appearance.tabIndentFlipped-this.appearance.tabIndentNormal)/2.0 else 0.0 }
        let view = this.stackLayout
        ((row.anchorStacks()).tabBounds (view.slot drag.tab)).Rect

    member this.dropOffset(drag:TabDragInfo, placement:TabStripPlacment) =
        let tab = this.dropTabBounds(drag,placement)
        tab.location.add(drag.offsetIn tab.size)
    
    member internal _.tabSelection = selection
    member _.markTabs tabs = marked.set(Set.ofList tabs)

    member this.dragTabs(tabs,grabbed,?separate:bool) =
        let strip = this.ts
        let view = this.stackLayout
        // A folded slot supplies the size, but the image must belong to the row being dragged.
        let memberInfo =
            if defaultArg separate false then Some(this.displayInfo Map.empty (Some grabbed) grabbed (this.tabInfo grabbed))
            else None
        let tabs = tabs |> List.map view.slot |> List.distinct
        let grabbed = view.slot grabbed
        let area = Screen.FromPoint(this.location.Point).WorkingArea
        let layout = tabs |> List.map(fun tab -> tab,(strip.tabBounds tab).Size.Sz)
                          |> DragTabs.layout this.isVertical (if this.isVertical then area.Height else area.Width)
        let offset = fst layout |> List.find(fun (tab,_) -> tab=grabbed) |> snd
        let ends =
            fst layout |> List.groupBy(fun (_,rect) -> rect.y)
            |> List.collect(fun (_,row) -> row |> List.mapi(fun index (tab,_) ->
                tab,(strip.isVertical || index=0,strip.isVertical || index=row.Length-1)))
            |> Map.ofList
        offset.location,(fun () -> DragTabs.render (fun tab ->
            let first,last = ends.[tab]
            (strip.renderCarriedTab(tab,first,last,?memberInfo=memberInfo)).bitmap) layout)

    /// The colour set over a tab's own, while it asks for attention.
    member this.attentionColor tab = tabBgColor.value.tryFind(tab)
    member this.setTabBgColor((tab, color)) =
        if tabBgColor.value.tryFind(tab) <> color then
            match color with
            | Some(color) -> 
                tabBgColor.map(fun m -> m.add tab color)
            | None -> 
                tabBgColor.map(fun m -> m.remove tab)
        
    member this.setTabAppearance(appearance:TabAppearanceInfo) =
        let key = Dpi.value(),appearance.tabHeight,appearance.tabEffects.font
        if fontKey <> key then
            let makeFont = TabMetrics.fontWith appearance.tabEffects.font
            for font in [normalFont;renamedFont;boldFont;renamedBoldFont] do font.Dispose()
            normalFont <- makeFont appearance.tabHeight FontStyle.Regular
            renamedFont <- makeFont appearance.tabHeight FontStyle.Regular
            boldFont <- makeFont appearance.tabHeight FontStyle.Bold
            renamedBoldFont <- makeFont appearance.tabHeight FontStyle.Bold
            fontKey <- key
        appearanceCell.set(Some(appearance))
            
    member this.contentBounds 
        with get() = contentBoundsCell.value
        and set(value) = contentBoundsCell.set(value)
            
    member this.foreground 
        with get() = foregroundCell.value
        and set(value) = foregroundCell.set(value)
            
    member this.bounds = this.window.bounds

    member this.appBars
        with get() = appBarsCell.value
        and set(value) = appBarsCell.set(value)

    member this.cancelShortcutMove() =
        shortcutTarget <- None
        entryTimer.Stop()
        if location<>destination then
            location <- destination
            if this.visible then this.move()

    member this.prepareShortcutMove(tab) =
        let origin = location
        this.cancelShortcutMove()
        if this.visible && TabReveal.enabled() then
            shortcutTarget <- Some(tab,origin)
            entryClock.Restart()

    /// Interpolate the available space so tab widths, hit tests and the outline follow the row.
    member private this.fullSpan =
        let inset =
            if this.showInside && this.dock=TabDockTop then this.appearance.tabIndentFlipped-this.appearance.tabIndentNormal
            else 0
        inset,this.size.width

    member private this.stepCentre(elapsed:float) =
        let t = min 1.0 (elapsed / 180.0)
        let next =
            if t>=1.0 || not this.visible then
                centreTimer.Stop()
                spanTarget
            else
                let left,right = spanStart
                let l,r = defaultArg spanTarget this.fullSpan
                let at a b = a + int(Math.Round(float(b-a)*TabReveal.ease t))
                Some(at left l,at right r)
        if visibleSpan<>next then
            visibleSpan <- next
            this.update()

    /// Keep the drop relative to the full frame until a subsequent move or resize.
    member _.anchorDrop(frame:Rect) = dropFrame <- Some frame
    member _.isDropFrame(frame:Rect) = dropFrame=Some frame

    member _.matchCaption
        with get() = matchCaptionCell.value
        and set value = matchCaptionCell.set(value)

    member _.isUnified = joinRadius.value.IsSome

    member this.setPlacement(placement, ?owner:Tab, ?frame:Rect, ?moving:bool, ?unifiedRadius:int, ?column:StackColumn) =
        columnAnchor <- column
        column |> Option.iter(fun room -> columnRoom <- room.top,room.spare)
        let frameChanged = ownerFrame<>frame
        ownerFrame <- frame
        let previous = location
        let previousSpan = visibleSpan
        let previousReserve = this.hoverButtonReserve
        if frame<>dropFrame || defaultArg moving false then dropFrame <- None
        let previousRight = windowRight
        // A pixel of lost room on the right must not lay out the entire row again.
        let sameRow = not this.isVertical && placement.bounds.size=this.size && placement.showInside=this.showInside
        let freeze = defaultArg moving false && sameRow
        windowRight <- frame |> Option.map(fun bounds -> bounds.right-placement.bounds.x)
        let oldButton = if this.showsAddButton && not this.isEmpty then this.ts.buttonPlacement else None
        // Work in strip coordinates. An unchanged row needs no monitor lookup while
        // moving. On release, centre on the exposed part of the frame.
        if freeze then centreTimer.Stop()
        else
            buttonArea <- this.workAreaAt placement.bounds
            let bounds = defaultArg frame placement.bounds
            let x = placement.bounds.x
            let left,right = max buttonArea.Left (bounds.left-x),min buttonArea.Right (bounds.right-x)
            let span =
                if dropFrame.IsSome || this.isVertical || buttonArea.IsEmpty || right<=left || (left=bounds.left-x && right=bounds.right-x) then None
                else Some(left,right)
            if not centreTimer.Enabled || span<>spanTarget || not sameRow then
                spanTarget <- span
                if (spanFrozen || centreTimer.Enabled) && sameRow && span<>visibleSpan &&
                   this.visible && not mergePreview && not this.isEmpty && positionCell.value.IsNone &&
                   alignment.value.find this.direction=TabCenter && TabReveal.enabled() then
                    spanStart <- defaultArg visibleSpan this.fullSpan
                    centreClock.Restart()
                    centreTimer.Start()
                else
                    centreTimer.Stop()
                    visibleSpan <- span
        spanFrozen <- freeze
        let target = placement.bounds.location
        if destination<>target then
            entryTimer.Stop()
            destination <- target
            location <- target
            match shortcutTarget with
            | Some(tab,origin) when Some tab=owner && entryClock.ElapsedMilliseconds<400L ->
                shortcutTarget <- None
                let delta = origin.sub target
                let distance = delta.distance Pt.empty
                if distance>=float (Dpi.scale 24) then
                    let scale = float (Dpi.scale 8)/distance
                    entryOffset <- delta.mulf(scale,scale)
                    location <- target.add entryOffset
                    entryClock.Restart()
                    entryTimer.Start()
            | _ -> ()
        let moved = location<>previous
        let heightChanged = this.size.height<>placement.bounds.height
        let previousRender = renderedFrames
        this.withUpdate(fun () ->
            dockPendingCell.set(false)
            joinRadius.set(unifiedRadius)
            showInsideCell.set(placement.showInside)
            sizeCell.set(placement.bounds.size)
            if heightChanged then this.ensureSelectedVisible())
        if unifiedRadius.IsSome && matchCaptionCell.value && frameChanged && not (defaultArg moving false) then
            scheduleCaption 50
        // A size/direction change already uploaded fresh pixels at the new
        // position. Otherwise keep the existing strip/shadow surfaces; held back, they are old.
        if this.visible && renderedFrames>0L && renderedFrames=previousRender && not dockHoldCell.value then
            let recenter = previousSpan<>visibleSpan && positionCell.value.IsNone && alignment.value.find this.direction=TabCenter
            if recenter || previousReserve<>this.hoverButtonReserve || (this.showsAddButton && not this.isEmpty && (oldButton<>this.ts.buttonPlacement || previousRight<>windowRight)) then this.update()
            elif moved && not mergePreview then this.move()
            elif frameChanged then this.refreshOutline(false)
     
    member _.inMergePreview = mergePreview

    /// The target row represents these tabs until the pointer leaves it. Keep the
    /// layered pixels and restore at the latest location unless the contents changed.
    member this.setMergePreview shown =
        if shown<>mergePreview then
            mergePreview <- shown
            if shown then
                this.hideTitle()
                this.window.hide()
                this.refreshOutline(true)
            elif previewDirty then
                previewDirty <- false
                previewRefresh.set(not previewRefresh.value)
            elif this.visible && renderedFrames>0L then
                relocating <- true
                try
                    this.window.updateLocation(this.location.add(this.renderedShift))
                    this.window.showNoActivate()
                    shadowWindow |> Option.iter(fun shadow -> shadow.move())
                finally relocating <- false
                this.refreshOutline(true)

    member internal _.pointerRevealed
        with get() = pointerRevealCell.value
        and set value = pointerRevealCell.set(value)

    member this.dimmed
        with get() = dimmedCell.value
        and set(value) = dimmedCell.set(value)

    member this.visible 
        with get() = visibleCell.value
        and set(value) =
            // Windows may hide an owned popup independently of our desired state.
            // Keep the equal-value fast path, but restore externally hidden strips.
            if not value then this.cancelShortcutMove()
            if value && visibleCell.value && not mergePreview && not this.window.isVisible then this.update()
            else visibleCell.set(value)
            
    member this.transparent 
        with get() = transparentCell.value
        and set(value) = transparentCell.set(value)

    /// Continue from the painted positions, including a partly opened gap on a quick release.
    /// The grabbed tab follows the pointer until release, then slides into its final slot.
    member private this.animateReorder(before:TabStripSprite<Tab>,after:TabStripSprite<Tab>) =
        stackMotion <- None
        closing <- None
        let remaining = reorderRemaining()
        reorderOffsets <-
            if not (TabReveal.enabled()) then Map.empty else
            before.lorder.list |> List.choose(fun tab ->
                if Some tab=Option.map fst after.slide || not(after.tabs.contains tab) then None
                else
                    let from = reorderPosition remaining tab (before.tabLocation tab)
                    let delta = from.sub(after.tabLocation tab)
                    if delta=Pt.empty then None else Some(tab,delta))
            |> Map.ofList
        reorderClock.Restart()
        reorderTimer.Enabled <- not reorderOffsets.IsEmpty

    /// Adding the tab can recenter or compress the entire row before the first pointer move.
    member this.beginSlide(tab,addAndLocate:unit -> (Tab * int) option) =
        this.withUpdate(fun () ->
            let before = this.ts
            // The incoming tab needs a slot even before its first slide coordinate is known.
            locatingSlide <- Some tab
            let slide = try addAndLocate() finally locatingSlide <- None
            slideCell.set slide
            if this.visible && this.tabs.contains tab then this.animateReorder(before,this.ts)
            this.updateDragScroll())

    member this.slide
        with get() : (Tab * int) option = slideCell.value
        and set(value) =
            match value with
            | Some(held,_) when this.visible && this.tabs.contains held ->
                let before = this.ts
                let after = {before with slide=value;expandedRow=None}.anchorStacks()
                if before.tabs.contains held && before.movedTab<>after.movedTab then this.animateReorder(before,after)
            | None when this.visible && (slideCell.value |> Option.exists(fun (tab,_) -> this.tabs.contains tab)) ->
                let before = this.ts
                this.animateReorder(before,{before with slide=None;expandedRow=None}.anchorStacks())
            | _ ->
                stackMotion <- None
                closing <- None
                reorderTimer.Stop()
                reorderOffsets <- Map.empty
            slideCell.set(value)
            this.updateDragScroll()

    member this.renderTs(top) =
        // A taskbar preview can ask for a window currently hidden behind another stack member.
        let view =
            match top with
            | Some tab -> this.stackLayoutFor (zorderCell.value.moveToEnd((=)tab))
            | None -> this.stackLayout
        let strip = this.stripFor this.direction view
        {strip with showAddButton=false}.render

    member _.destroying = destroyingEvent.Publish
    member this.destroy() = 
        captionDragTimer.Dispose()
        captionTimer.Dispose()
        centreTimer.Dispose()
        reorderTimer.Dispose()
        dragScrollTimer.Dispose()
        entryTimer.Dispose()
        destroyingEvent.Trigger()
        revealTimer.Dispose()
        rowDragTimer.Dispose()
        captureWatch.Dispose()
        titleTimer.Dispose()
        scrollAnimation.Dispose()
        tipRequest <- tipRequest+1
        tipTarget <- None
        titleTip |> Option.iter(fun tip -> tip.Dispose())
        titleTip <- None
        dropRevealImages()
        for font in [normalFont;renamedFont;boldFont;renamedBoldFont] do font.Dispose()
        shadowWindow |> Option.iter (fun shadow -> (shadow :> IDisposable).Dispose())
        shadowWindow <- None
        if backdrop.IsValueCreated then backdrop.Value.Dispose()
        layeredWindowCell.value.iter <| fun w -> (w :?> IDisposable).Dispose()
        this.window.destroy()
            
    member private this.hitAt(pt:Pt) =
        if this.isVertical && this.isShrunk && Rect(Pt(),this.size).containsPoint(pt) then
            zorderCell.value.tryHead.map(fun tab -> tab,TabBackground)
        else
            let frame = this.paintedStrip
            let point = Pt(pt.x,pt.y-this.columnShift frame)
            match frame.tryHit(point) with
            // Ignore a moving close button even if it happens to cross the pointer.
            | Some(_,TabClose) when stackMotion.IsSome -> None
            | Some(tab,TabStack) when stackMotion.IsSome -> Some(this.stackLayout.slot tab,TabStack)
            | Some(tab,(TabIcon | TabBackground)) when stackHotSpot=Some(pt,tab) &&
                                                        (this.stackLayout.marks.TryFind tab |> Option.exists(fun mark -> mark.isExpandedHead)) ->
                Some(tab,TabStack)
            | Some(tab,_) when stackMotion.IsSome && this.stackLayout.hidden.ContainsKey tab -> None
            | None when this.isVertical ->
                frame.rowAt(point)
                |> Option.filter(fun tab -> not (this.stackLayout.hidden.ContainsKey tab))
                |> Option.map(fun tab -> tab,TabBackground)
            | hit -> hit

    member this.tryHit(pt:Pt) : Option<_> =
        this.hitAt(pt.add(this.renderedShift))
