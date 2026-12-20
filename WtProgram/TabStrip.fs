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

type TabStrip(monitor:ITabStripMonitor) as this =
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
    // Position is presentation state, not an input to pixel rendering.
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
    let slideCell = Cell.create(None)
    let reorderTimer = new Timer(Interval=15)
    let reorderClock = Diagnostics.Stopwatch()
    let mutable reorderOffsets : Map<Tab,Pt> = Map.empty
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
    /// Where the column is held while dragged, as a share of its room; its owner places it there.
    let mutable columnHeld : float option = None
    /// Follows the pointer while the right button holds the row. A strip behind the foreground
    /// window gets mouse messages only while the pointer is over its painted pixels, whatever
    /// the capture, so a quick drag off the tabs would stop short and miss the release.
    let rowDragTimer = new Timer(Interval=15)
    let pointerOverCell = Bemo.Cell<bool>(Cell, false, (=))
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
    let closeButtonCell = Cell.create(Services.settings.getValue("tabCloseButton") :?> string)
    let mutable lastAlpha = 255uy
    let opacityCell = Cell.create(Services.settings.getValue("tabOpacity") :?> int)
    let tabBgColor = Cell.create(Map2())
    let mutable shadowWindow : TabShadowWindow option = None
    let mutable shadowRefreshPending = false
    let shadowRefreshMessage = 0x8000 + 67
    let hwndRef = ref IntPtr.Zero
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
    let mutable fontKey = Dpi.value(),0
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
        revealTimer.Tick.Add(fun _ -> this.stepReveal())
        centreTimer.Tick.Add(fun _ -> this.stepCentre(centreClock.Elapsed.TotalMilliseconds))
        reorderTimer.Tick.Add(fun _ ->
            if reorderRemaining()<=0.0 || not this.visible then
                reorderTimer.Stop()
                reorderOffsets <- Map.empty
            if this.visible then this.paint())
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
            elif WinUserApi.GetCapture()=IntPtr.Zero then
                captureWatch.Stop()
                this.refreshHover())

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
        {
            tint = tabTint.value.tryFind(tab)
            colorStyle = colorStyleCell.value
            numberBadge = Map.tryFind tab badges
            bgColor = if marked.value.Contains tab then Some (SettingsColors.current().accent) else tabBgColor.value.tryFind(tab)
            TabDisplayInfo.text = ti.text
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

    member private this.tsBase direction =
        let zorder = zorderCell.value
        let badges = this.badges lorderCell.value.list
        {
            tabs = Map2(this.tabs.items.map <| fun tab ->
                tab,this.displayInfo badges zorder.tryHead tab (this.tabInfo tab))
            hover = hoverCell.value
            captured = capturedCell.value
            lorder = lorderCell.value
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
        }
    member private this.ts : TabStripSprite<Tab> = this.tsBase this.direction
        
    member private this.processMouse(mouse,?trackLeave:bool) =
        // Hover/capture changes share one render. Equal hover values leave the
        // render listener untouched, while pointer/click callbacks still run.
        this.withUpdate(fun () ->
            match mouse with
            | MouseMove(pt) ->
                let over =
                    if not this.isVertical then false else
                    let strip = this.ts
                    strip.scrollTrack.containsPoint(pt) && strip.scrollThumb.IsSome
                if over<>scrollHover then
                    scrollHover <- over
                    if not over then scrollCollapseAt <- DateTime.UtcNow.AddMilliseconds(600.0)
                    scrollAnimation.Start()
                pointerOverCell.set(true)
                if this.window.hasCapture.not && defaultArg trackLeave true then
                    this.window.trackMouseLeave()
                let hit = if over then None else this.hitAt pt
                hoverCell.set(hit)
                let tabHit = hit |> Option.filter(fun (_,part) -> not part.isAddButton)
                this.pointTitle(hit |> Option.map(fun (tab,part) -> if part.isAddButton then AddTabHint else TabTitle tab))
                let enableHoverActivate = Services.settings.getValue("enableHoverActivate").cast<bool>()
                if enableHoverActivate then
                    tabHit.iter <| fun(hitTab, hitPart) -> monitor.tabActivate(hitTab)
            | MouseClick(pt, btn, action, keys) ->
                pointerOverCell.set(true)
                this.hideTitle()
                let captured = capturedCell.value
                (this.hitAt pt).iter <| fun(hitTab, hitPart) ->
                    // Windows sends DBLCLK in place of the second down, even if Ctrl was
                    // first held after the plain click that activated the tab.
                    let action =
                        if action=MouseDblClick && btn=MouseLeft && keys<>Keys.None &&
                           not hitPart.isAddButton && hitPart<>TabClose && hitPart<>TabSplit then MouseDown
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
                    if action<>MouseUp || captured=Some(hitTab,hitPart) || (not addPress && not hitPart.isAddButton) then
                        monitor.tabClick(btn,hitTab,hitPart,action,pt,keys)
                if action=MouseUp then capturedCell.set(None)
                if pointerOverCell.value then hoverCell.set(this.hitAt pt)
            | MouseLeave ->
                scrollHover <- false
                scrollCollapseAt <- DateTime.UtcNow.AddMilliseconds(600.0)
                scrollAnimation.Start()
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
            | Some(_,sprite) when sprite.titleCut || (this.tabInfo tab).isRenamed -> this.showTip(tab,None)
            // Nothing to show for this tab: the last tab's tip, left up to follow, goes.
            | _ -> this.hideTitle()
        | _ -> this.hideTitle()

    member private this.showTip(tab:Tab,picture:Bitmap option) =
        match this.tipSprite tab with
        | Some(offset,sprite) when picture.IsSome || sprite.titleCut || (this.tabInfo tab).isRenamed ->
            let anchor = Rect(location.add(offset),sprite.size)
            let text =
                if (this.tabInfo tab).isRenamed then
                    let (Tab hwnd) = tab
                    let original = _os.windowFromHwnd(hwnd).text
                    if String.IsNullOrEmpty original then sprite.displayInfo.text else original
                else sprite.displayInfo.text
            this.showTipText(text,sprite.displayInfo.textFont,anchor,picture)
        | _ ->
            picture |> Option.iter(fun image -> image.Dispose())
            titleTip |> Option.iter(fun tip -> tip.hide())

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

    member _.captionMenu = captionMenuEvent.Publish
    member _.captionMove = captionMoveEvent.Publish

    member private _.endCaption() =
        let moved = captionPress |> Option.exists(fun drag -> drag.last.IsSome)
        captionPress <- None
        captionDragTimer.Stop()
        if moved then captionMoveEvent.Trigger(None)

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
                scrollCollapseAt <- DateTime.UtcNow.AddMilliseconds(600.0)
                scrollAnimation.Start()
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
            shadowRefreshPending <- false
            shadowWindow |> Option.iter (fun shadow -> shadow.sync())
            0
        | WindowMessages.WM_WINDOWPOSCHANGED
        | WindowMessages.WM_SHOWWINDOW ->
            let result = msg.def()
            if not relocating then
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
            | _ ->
                Cursor.Current <- if this.isColumnResizeEdge(pt) then Cursors.SizeWE else Cursors.Default
                this.processMouse(MouseMove(pt))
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
        | 0x0020 when rowDragging -> // WM_SETCURSOR: the tabs move along their edge under the pointer.
            Cursor.Current <- this.dragCursor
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
            elif WinUserApi.GetCapture()<>IntPtr.Zero && this.pointerInside then captureWatch.Start()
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
                        this.ts.outlineBoundsAt position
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
            this.window.hide()
            this.refreshOutline(true)

    member private this.stepReveal() =
        let span = TabReveal.duration*abs(revealTarget-revealFrom)
        let t = if span<=0.0 then 1.0 else min 1.0 (revealClock.Elapsed.TotalMilliseconds/span)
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
                        let images = this.renderAt false,this.renderAt true
                        revealImages <- Some images
                        images
                if this.isVertical then
                    TabReveal.sideFrame full.bitmap collapsed.bitmap reveal ((this.dock=TabDockLeft) <> this.showInside)
                else TabReveal.frame full.bitmap collapsed.bitmap reveal this.direction
        try
            renderedShift <-
                if this.showsAddButton then this.ts.renderBounds.Location.Pt
                elif this.isVertical then Pt(offset,0) else Pt(0,offset)
            renderedFrames <- renderedFrames+1L
            // Zero makes a layered window pass the pointer through. Keep the edge hittable.
            lastAlpha <- if hideCollapsedBarCell.value && reveal<=0.0 then 1uy else this.alpha
            let origin = this.location.add(this.renderedShift)
            // Only extend the final upload. The shadow, drag image and reveal animation
            // must still end at the original bottom of the strip.
            match joinRadius.value with
            | Some radius when radius>0 && reveal>=1.0 && not this.batchCovered && image.height>=this.size.height ->
                let row = Rectangle(-renderedShift.x,-renderedShift.y,this.size.width,this.size.height)
                let style = this.appearance
                let corners = defaultArg this.matchedCaption style.tabNormalBgColor
                let joined = UnifiedBar.join corners row radius image.bitmap
                try this.window.update(joined,origin,lastAlpha)
                finally joined.bitmap.Dispose()
            | _ -> this.window.update(image,origin,lastAlpha)
            this.refreshOutline(true)
            shadowWindow |> Option.iter (fun shadow ->
                if reveal<1.0 || this.isEmpty || this.batchCovered || (this.isVertical && SystemInformation.HighContrast) then shadow.hide()
                else shadow.update(image, lastAlpha, this.direction, flush=(TabShadow.flushOn this.dock this.direction)))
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

    member _.maskBatch(hidden,covered) = batchMask.set(Set.ofList hidden,covered)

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
                let ts = this.ts
                let ts =
                    if hidden.IsEmpty then ts else
                    let keep tab = not(hidden.Contains tab)
                    {ts with lorder=ts.lorder.where keep; zorder=ts.zorder.where keep; slide=None; held=None}
                let image =
                    if collapsed then ts.renderCollapsed
                    elif Map.isEmpty reorderOffsets then ts.render
                    else ts.renderAt(reorderPosition paintedReorder)
                let image =
                    if joinRadius.value.IsSome && this.showInside then UnifiedBar.maximized this.appearance.tabNormalBgColor collapsed image
                    elif joinRadius.value.IsSome && not collapsed then UnifiedBar.compose this.appearance ts.renderBounds ts.size.Size image
                    else image
                if dimmedCell.value && not SystemInformation.HighContrast then
                    let keep =
                        if collapsed then None else
                        let origin = ts.renderBounds.Location
                        ts.zorder.tryHead |> Option.map(fun tab ->
                            let rect = ts.tabBounds tab
                            Rectangle(rect.X-origin.X,rect.Y-origin.Y,rect.Width,rect.Height))
                    let dim =
                        match this.matchedCaption with
                        | Some _ -> TabDimming.renderWithOffset (Theme.blend Theme.dimAmount Color.Black this.appearance.tabNormalBgColor)
                        | None -> TabDimming.render this.appearance.tabNormalBgColor
                    try Img(dim keep image.bitmap)
                    finally image.bitmap.Dispose()
                else image
            with ex ->
                Img(Sz(1,1))


    member private this.withUpdate f =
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
        if this.tabs.count<>previousCount then dockChangedEvent.Trigger()
    
    member this.addTab tab = this.addTabSlide tab None

    member this.removeTab tab =
        Cell.beginUpdate()
        lorderCell.map(fun l -> l.where((<>) tab))
        zorderCell.map(fun z -> z.where((<>) tab))
        marked.map(Set.remove tab)
        tabInfoCell.map(fun m -> m.remove tab)
        tabTint.map(fun m -> m.remove tab)
        captionColors.map(Map.remove tab)
        tabBgColor.map(fun m -> m.remove tab)
        this.ensureSelectedVisible()
        Cell.endUpdate()
        dockChangedEvent.Trigger()

    member this.tabs : Set2<Tab> = Set2(lorderCell.value)

    member this.lorder 
        with get() : List2<_> = lorderCell.value


    member this.movedTab = this.ts.movedTab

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
        elif this.ts.scrollThumb.IsSome && this.ts.scrollTrack.containsPoint(pt) then
            this.hideTitle()
            scrollHover <- true
            scrollAnimation.Start()
            let thumb = this.ts.scrollThumb.Value
            if thumb.containsPoint(pt) then
                columnScroll <- Some(pt.y,scrollOffsetCell.value)
                this.window.setCapture()
            else this.scrollColumnTo(scrollOffsetCell.value+(if pt.y<thumb.y then -this.size.height else this.size.height))
            true
        else false

    member this.scrollColumnTo(value) =
        if this.isVertical then
            this.hideTitle()
            this.withUpdate(fun () ->
                scrollOffsetCell.set(between (0,this.ts.scrollMaximum) value)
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
    member this.rowContentWidth =
        let count = this.lorder.count
        let width = if this.isIconOnly then this.iconTabWidth else this.appearance.tabMaxWidth
        count*width - max 0 (count-1)*this.appearance.tabOverlap +
            (if this.addButtonMode="Always" then TabAddButton.width this.appearance.tabHeight else 0)
    member this.columnContentHeight =
        let rows = this.lorder.count + (if this.addButtonMode="Always" then 1 else 0)
        TabMetrics.columnHeight rows this.appearance.tabHeight
    member private _.renderedShift = renderedShift
    member _.toScreen(pt:Pt) : Pt = location.add pt

    /// Each tab's place on screen, in the strip's order, as the row stands when out in full: for a
    /// window carried over the row by its own title bar, which the row may still be coming out for.
    member this.rowTabs =
        let row = this.ts
        this.lorder.list |> List.map(fun tab ->
            let r = row.tabBounds tab
            Rect(this.location.add(Pt(r.X,r.Y)),Sz(r.Width,r.Height)))
    member this.rowTab (tab:Tab) =
        let r = this.ts.tabBounds tab
        Rect(this.location.add(Pt(r.X,r.Y)),Sz(r.Width,r.Height))

    /// Scrolled-out tabs must not extend a title bar drag beyond the visible column.
    member this.visibleTabBounds =
        let row = this.ts
        let viewport = Rect(location,Sz(row.tabAreaWidth,row.tabAreaHeight))
        this.rowTabs |> List.reduce(fun a b -> a.union b) |> fun r -> r.intersection viewport

    /// The row drawn out in full, and where its top left is on screen; the caller disposes it.
    member this.rowImage() = this.renderAt false,this.location.add(this.ts.renderBounds.Location.Pt)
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

    member this.carriedRowSprite(extra:(Tab * TabInfo) list,order:Tab list,carried,highlight) : TabStripSprite<Tab> =
        let badges = this.badges order
        let incoming = Map.ofList extra
        let info tab =
            let ti = match incoming.TryFind tab with Some value -> value | None -> this.tabInfo tab
            let display = this.displayInfo badges (Some carried) tab ti
            if highlight && incoming.ContainsKey tab then {display with bgColor=Some(SettingsColors.current().accent)}
            else display
        let added = extra |> List.map fst
        let sprite =
            { this.tsBase this.direction with
                tabs = Map2(List2(order |> List.map(fun tab -> tab,info tab)))
                lorder = List2(order)
                zorder = List2(carried :: (zorderCell.value.list @ added |> List.distinct |> List.filter((<>) carried)))
                hover = None; captured = Some(carried,TabBackground); slide = None; held = None; showAddButton=false }
        if highlight then
            {sprite with zorder=List2(carried :: (added |> List.filter ((<>) carried)) @ (sprite.zorder.list |> List.filter(fun tab -> not(incoming.ContainsKey tab))))}
        else sprite

    /// Switching into an overflowing column keeps the selected window's row reachable.
    member private this.ensureSelectedVisible() =
        if this.isVertical && not this.isEmpty then
            let index = lorderCell.value.findIndex((=)zorderCell.value.head)
            let top = index*this.ts.rowStep+Dpi.scale 4
            let bottom = top+this.ts.rowHeight
            let maximum = this.ts.scrollMaximum
            let desired = if top<scrollOffsetCell.value then top elif bottom>scrollOffsetCell.value+this.ts.tabAreaHeight then bottom-this.ts.tabAreaHeight else scrollOffsetCell.value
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
    member private this.pointerUncovered(point:Pt) =
        let hit = WinUserApi.WindowFromPoint(point.POINT)
        if hit=IntPtr.Zero || hit=this.hwnd then true
        elif this.window.bounds.containsPoint(point) then false
        else
            let root = WinUserApi.GetAncestor(hit,GetAncestorConstants.GA_ROOT)
            let rec above hwnd =
                hwnd<>IntPtr.Zero && (hwnd=root || above (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)))
            not (above (WinUserApi.GetWindow(this.hwnd,GetWindowConstants.GW_HWNDPREV)))

    member private this.pointerInside =
        let cursor = pointerSource()
        let point = Pt(cursor.X,cursor.Y)
        this.pointerBounds.containsPoint(point) && this.pointerUncovered(point)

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
            
    member this.tabLocation = this.ts.tabLocation

    /// The grabbed tab after the row fits the incoming window and the drag slide ends.
    member this.dropTabBounds(drag:TabDragInfo, placement:TabStripPlacment) =
        let direction = this.directionFor placement.showInside
        let bounds = placement.bounds
        let area = this.workAreaAt bounds
        let row =
            { this.tsBase direction with
                size=bounds.size; slide=None; visibleSpan=None
                buttonScreen=if area.Right<bounds.width then None else this.buttonScreenAt(area,bounds.size,placement.showInside)
                centerShift=if placement.showInside && this.dock=TabDockTop then float(this.appearance.tabIndentFlipped-this.appearance.tabIndentNormal)/2.0 else 0.0 }
        (row.tabBounds drag.tab).Rect

    member this.dropOffset(drag:TabDragInfo, placement:TabStripPlacment) =
        let tab = this.dropTabBounds(drag,placement)
        tab.location.add(drag.offsetIn tab.size)
    
    member _.markTabs tabs = marked.set(Set.ofList tabs)

    member this.dragTabs(tabs,grabbed) =
        let strip = this.ts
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
            (strip.renderCarriedTab(tab,first,last)).bitmap) layout)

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
        let key = Dpi.value(),appearance.tabHeight
        if fontKey <> key then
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

    member this.setPlacement(placement, ?owner:Tab, ?frame:Rect, ?moving:bool, ?unifiedRadius:int) =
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
        let remaining = reorderRemaining()
        reorderOffsets <-
            if not (TabReveal.enabled()) then Map.empty else
            before.lorder.list |> List.choose(fun tab ->
                if Some tab=Option.map fst after.slide then None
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
            let slide = addAndLocate()
            slideCell.set slide
            if this.visible && this.tabs.contains tab then this.animateReorder(before,this.ts)
            this.updateDragScroll())

    member this.slide
        with get() : (Tab * int) option = slideCell.value
        and set(value) =
            match value with
            | Some(held,_) when this.visible && this.tabs.contains held ->
                let before = this.ts
                let after = {before with slide=value}
                if before.movedTab<>after.movedTab then this.animateReorder(before,after)
            | None when this.visible && (slideCell.value |> Option.exists(fun (tab,_) -> this.tabs.contains tab)) ->
                let before = this.ts
                this.animateReorder(before,{before with slide=None})
            | _ ->
                reorderTimer.Stop()
                reorderOffsets <- Map.empty
            slideCell.set(value)
            this.updateDragScroll()

    member this.renderTs(top) =
        let ts = this.ts
        let ts = 
            { ts with
                showAddButton = false
                zorder =    
                    match top with
                    | Some(top) -> ts.zorder.moveToEnd((=)top)
                    | None -> ts.zorder
            }
        ts.render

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
        layeredWindowCell.value.iter <| fun w -> (w :?> IDisposable).Dispose()
        this.window.destroy()
            
    member private this.hitAt(pt:Pt) =
        if this.isVertical && this.isShrunk && Rect(Pt(),this.size).containsPoint(pt) then
            zorderCell.value.tryHead.map(fun tab -> tab,TabBackground)
        else
            match this.ts.tryHit(pt) with
            | None when this.isVertical -> this.ts.rowAt(pt) |> Option.map(fun tab -> tab,TabBackground)
            | hit -> hit

    member this.tryHit(pt:Pt) : Option<_> =
        this.hitAt(pt.add(this.renderedShift))
