namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

type TreeListColumnKind =
    | TextColumn
    | CheckColumn
    | SelectionMarkColumn
    /// Holds the RowActions buttons of the row under the pointer.
    | ActionColumn

/// Line icons drawn in the theme's muted colour, in the style of the settings sidebar icons.
/// Used for the app's own objects and wherever no real icon is available.
type TreeListGlyph =
    | NoGlyph
    | WindowGlyph
    | GroupGlyph
    | WorkspaceGlyph
    | FolderGlyph
    | AddGlyph
    | SaveTemplateGlyph
    | LaunchGroupGlyph
    | EditGlyph
    | DeleteGlyph
    | RemoveGlyph
    /// Two halves pulled apart: take a group's windows apart.
    | UngroupGlyph

/// A column of SettingsTreeList. Width is in logical pixels; 0 fills the remaining width.
/// Column 0 is the tree column: expand chevron, icon and the item's Text.
type TreeListColumn(header:string, width:int, kind:TreeListColumnKind) =
    member _.Header = header
    member val Width = width with get,set
    member _.Kind = kind
    member val RightAligned = false with get,set
    member val RightPadding = 8 with get,set
    /// Shown on hover over the column's boxes, for a column without a heading.
    member val Tip = "" with get,set
    /// An action column that takes no room of its own: its buttons, shown only on the row under
    /// the pointer, stand over the row's right end, over what the columns show there.
    member val Overlay = false with get,set

/// A small labelled box after a row's name, such as an app in a group; a removable one has an x.
/// Faded: drawn greyed, as a window closed for now. Note: said on hover, after the text.
type TreeListChip = { Text: string; Icon: Image; Removable: bool; Faded: bool; Note: string }

/// One row. Values.[i] is the text of text column i (i >= 1); Checks.[i] is the state of
/// check column i, or None for no box on this row.
[<AllowNullLiteral>]
type TreeListItem(text:string) =
    let children = ResizeArray<TreeListItem>()
    member val Text = text with get,set
    member val HintKey = "" with get,set
    /// Drawn but not owned by the list.
    member val Icon : Image = null with get,set
    /// A wide sample in the icon slot, painted only when the row is visible.
    member val Sample : (Size * (Graphics -> Rectangle -> unit)) option = None with get,set
    /// Further icons after Icon, side by side, such as the other apps of a group. Not owned either.
    member val MoreIcons : Image list = [] with get,set
    /// Drawn when Icon is null.
    member val Glyph = NoGlyph with get,set
    /// Draws a divider above the row, to set it apart from the rows before.
    member val SeparatorAbove = false with get,set
    /// Shown in the muted colour, for a row that is listed but cannot be taken now.
    member val Dimmed = false with get,set
    /// A switch at the row's right end, on or off, for a setting the row stands for.
    member val Switch : bool option = None with get,set
    /// A note just after the name, in the muted colour, such as the row's shortcut.
    member val Suffix = "" with get,set
    /// A colour dot just after the name, for a row whose icon is its own: the colour an app's
    /// tabs take. A row with no icon shows its colour in the icon's place (`Swatch`) instead.
    member val NameSwatch : Color option = None with get,set
    /// Runs of the suffix to light up as the name's are, (start,length).
    member val SuffixHighlights : (int * int) list = [] with get,set
    /// A down arrow after the last column's text, for a value picked from a list, as drop-downs show.
    member val Dropdown = false with get,set
    /// The last column's text in a smaller type, as the suffix is: a note, not a value.
    member val SmallValue = false with get,set
    /// A colour dot just before the last column's text, for a value that is a colour.
    member val ValueSwatch : Color option = None with get,set
    /// A colour shown as a dot where the icon goes, for a row that stands for one.
    member val Swatch : Color option = None with get,set
    /// Said on hover over the row's icon or glyph, for a row whose icon stands in for a name. The
    /// icon only explains; it does not light up as a button would.
    member val IconTip = "" with get,set
    /// A warning suffix explained over the icon, name and suffix together.
    member val WarningTip = "" with get,set
    /// Per text column, (start,length) runs of its text to mark, such as search matches.
    member val Highlights : (int * int) list[] = [||] with get,set
    member this.highlights index = if index<this.Highlights.Length then this.Highlights.[index] else []
    member val Values : string[] = [||] with get,set
    member val Checks : bool option[] = [||] with get,set
    /// Per check column; a box listed as false is drawn dimmed and cannot be toggled.
    member val CheckEnabled : bool[] = [||] with get,set
    /// A box that stands for other rows, some on and some off: drawn with a dash, and checked by a press.
    member val Mixed : bool[] = [||] with get,set
    member val Expanded = false with get,set
    member val Tag : obj = null with get,set
    member val Parent : TreeListItem = null with get,set
    member val Actions : TreeListGlyph list option = None with get,set
    /// Shown after the name; their icons are drawn but not owned by the list.
    member val Chips : TreeListChip list = [] with get,set
    /// A "+" button after the last chip, raising ChipAddInvoked.
    member val ChipAdd = false with get,set
    /// Chips drawn muted, with grey icons, for a row whose items are turned off.
    member val ChipsDimmed = false with get,set
    /// Chips laid out this many to a line, all one width, filling it; 0 sizes each to its text.
    member val ChipColumns = 0 with get,set
    /// Each chip is a menu: it carries an arrow after its text, and a press anywhere on it
    /// raises ChipInvoked.
    member val ChipMenu = false with get,set
    member val ActivateChips = false with get,set
    /// Said on hover over a chip that is a menu.
    member val ChipTip = "" with get,set
    /// Chips two lines tall, each chip's note under its text in small type rather than on hover.
    member val ChipDetails = false with get,set
    member val AlwaysShowActions = false with get,set
    member _.Children = children :> IReadOnlyList<TreeListItem>
    member this.Add(child:TreeListItem) = child.Parent <- this; children.Add(child); child
    member this.value index = if index<this.Values.Length && not (isNull this.Values.[index]) then this.Values.[index] else ""
    member this.check index = if index<this.Checks.Length then this.Checks.[index] else None
    member this.checkEnabled index = index>=this.CheckEnabled.Length || this.CheckEnabled.[index]
    member this.mixed index = index<this.Mixed.Length && this.Mixed.[index]

/// Owner-drawn tree with columns for the settings window and the task switcher: themed
/// with SettingsColors, DPI-aware, keyboard and mouse navigation, check boxes.
type SettingsTreeList(columns:TreeListColumn list) as this =
    inherit Control()
    let roots = ResizeArray<TreeListItem>()
    let scroll = new SettingsScrollBar(TabStop=false)
    /// Built once the list exists, as it listens to the list.
    let mutable tooltip = Unchecked.defaultof<SettingsPartHover>
    let selectionChanged = Event<EventArgs>()
    let itemActivated = Event<TreeListItem>()
    let checkChanged = Event<TreeListItem * int * bool>()
    let expandedChanged = Event<TreeListItem>()
    let chipRemoved = Event<TreeListItem * int>()
    let chipAddInvoked = Event<TreeListItem>()
    let rowsChanged = Event<EventArgs>()
    let actionInvoked = Event<TreeListItem * int>()
    let chipInvoked = Event<TreeListItem * int>()
    let chipMoved = Event<TreeListItem * int * TreeListItem>()
    let mutable chipPress : (TreeListItem * int * Point) option = None
    let mutable chipDragging = false
    let mutable chipPointer = Point.Empty
    let mutable chipOrigin = Rectangle.Empty
    let mutable chipTarget : TreeListItem = null
    let mutable chipSlot = Rectangle.Empty
    let mutable rows : (TreeListItem * int)[] = [||]
    /// The most icons a row shown has, which the names of all rows start after.
    let mutable iconSlots = 1
    let mutable offset = 0
    let mutable selected : TreeListItem = null
    let mutable hovered : TreeListItem = null
    /// The row action under the pointer, or -1.
    let mutable hoveredAction = -1
    let mutable hoveredChip : (TreeListItem * int) option = None
    let mutable hoveredChipMenu : (TreeListItem * int) option = None
    let mutable hoveredChipAdd : TreeListItem = null
    /// The row whose icon, which says something on hover, is under the pointer.
    /// Where each shown row starts, below the header and before scrolling, and where the last
    /// ends; rows with chips grow a line for each line of chips. Kept for one set of rows at
    /// one width.
    let mutable rowTops : int[] = [|0|]
    let mutable rowTopsKey : obj * int * int = (null,0,0)
    let mutable tooltipText = ""
    let mutable rowEditor : (TreeListItem * Control * bool) option = None
    let columns = List.toArray columns
    let lastTextColumn = columns |> Array.tryFindIndexBack(fun column -> column.Kind=TextColumn) |> Option.defaultValue -1
    let smooth = new SmoothScroller((fun () -> offset),
                                    (fun value -> max 0 (min (max 0 (this.rowsHeight-this.viewport)) value)),
                                    (fun value -> offset <- value; this.updateScroll(); this.Invalidate()))
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint |||
                      ControlStyles.Selectable ||| ControlStyles.ResizeRedraw,true)
        this.TabStop <- true
        this.AccessibleRole <- AccessibleRole.Outline
        this.Font <- SettingsUi.bodyFont()
        // The bar's own room: as wide as it grows under the pointer, and no wider, since it is
        // kept whether there is anything to scroll or not.
        scroll.Width <- Dpi.scale 10
        this.Controls.Add(scroll)
        scroll.changed.Add(fun value -> smooth.stop(); offset <- value; this.updateEditorBounds(); this.Invalidate())
        tooltip <- SettingsPartHover(this)
        this.Disposed.Add(fun _ -> (smooth :> IDisposable).Dispose())

    /// Logical pixels.
    member val RowHeight = 30 with get,set
    /// Hover tips for row buttons, by glyph, and for the x and "+" of chips.
    member val GlyphTips : Map<TreeListGlyph,string> = Map.empty with get,set
    member val ChipRemoveTip = "" with get,set
    member val ChipAddTip = "" with get,set
    /// Hover and selection at half strength, so chips stay apart from a highlighted row.
    member val SoftHighlight = false with get,set
    /// Colours kept whatever the theme becomes, for a box that keeps the look it opened with, as
    /// the palette does while a theme is tried on the rest; None follows the theme.
    member val FixedColors : SettingsPalette option = None with get,set
    member val SelectedColors : SettingsPalette option = None with get,set
    member private this.colors() = match this.FixedColors with Some p -> p | None -> SettingsColors.current()
    /// Said in the muted colour while the list has no rows: what would be listed, and how.
    member val EmptyText = "" with get,set
    member val PaintIconMargin : (Graphics -> Rectangle -> TreeListItem -> bool -> unit) option = None with get,set
    member val IconSize = 16 with get,set
    member val ActionIconSize : int option = None with get,set
    /// Align plain choices with a heading that has a leading button.
    member val ReserveIconSpace = false with get,set
    /// Reserve space after the first column's text for the row's icons.
    member val IconsAfterName = false with get,set
    member private this.iconGap = Dpi.scale 4
    member private this.iconStripWidth = iconSlots * Dpi.scale this.IconSize + (iconSlots-1)*this.iconGap
    /// Optical adjustment for large icons without moving the text baseline.
    member val IconOffsetY = 0 with get,set
    /// Leaves the scroll bar's room empty when there is nothing to scroll, so the columns stay
    /// where they are as the bar comes and goes: a thin strip, the bar standing in it like the
    /// system's overlay bars rather than pushing the rows aside.
    member val KeepScrollRoom = true with get,set
    /// The scroll bar's column: narrower where the list runs into its parent's padding.
    member this.ScrollBarWidth
        with get() = scroll.Width
        and set value = scroll.Width <- value; this.PerformLayout(); this.Invalidate()
    member val ShowHeader = true with get,set
    member val ShowTruncatedNameTip = true with get,set
    member val ShowExpanders = true with get,set
    /// A single click runs a command in a palette, but usually just selects a settings row.
    member val ClickableRows = false with get,set
    /// When false, double-clicking a row raises ItemActivated instead of expanding it; the
    /// arrow and the Left/Right keys still expand.
    member val RowSelection : (TreeListItem -> bool) option = None with get,set
    member val ExpandOnDoubleClick = true with get,set
    /// Raised on Enter, and on double-click when ExpandOnDoubleClick is false.
    member _.ItemActivated = itemActivated.Publish
    member _.Roots = roots
    member internal _.VisibleItems = rows |> Seq.map fst
    member _.SelectionChanged = selectionChanged.Publish
    /// Raised after a check box is toggled by the user: item, column, new value.
    member _.CheckChanged = checkChanged.Publish
    /// Raised when a row is expanded or collapsed, before the rows are laid out again, so a
    /// handler can expand or collapse the rows under it too.
    member _.ExpandedChanged = expandedChanged.Publish
    /// The x of a removable chip was pressed: the row and the chip's index.
    member _.ChipRemoved = chipRemoved.Publish
    /// The "+" after a row's chips was pressed.
    member _.ChipAddInvoked = chipAddInvoked.Publish
    /// A chip's menu arrow was pressed: the row and the chip's index.
    member _.ChipInvoked = chipInvoked.Publish
    member _.ChipMoved = chipMoved.Publish
    member val AllowChipMove = false with get,set
    /// Rows were added, removed, expanded or collapsed: a list sized to its rows grows or shrinks.
    member _.RowsChanged = rowsChanged.Publish
    /// Buttons drawn in the action column on the row under the pointer, as their glyphs.
    member val RowActions : TreeListGlyph list = [] with get,set
    /// The room between one column's text and the next one's, in logical pixels, half on each side.
    member val CellGap = 16 with get,set
    /// How far from the row's right end overlaid row actions reach, in logical pixels, with the
    /// fade before them: text that ends before this stays in full view under them.
    static member OverlayReach(count:int) = 8+count*24+(max 0 (count-1))*2+2+12
    /// Raised when a row action is clicked, after its row is selected: item, index in RowActions.
    member _.ActionInvoked = actionInvoked.Publish

    member private this.rowHeight = Dpi.scale this.RowHeight
    member private this.headerHeight = if this.ShowHeader then Dpi.scale 30 else 0
    member private this.viewport = max 1 (this.ClientSize.Height-this.headerHeight)
    /// The height that shows the header and every visible row without scrolling.
    member this.ContentHeight = this.headerHeight+this.rowsHeight
    member private this.contentWidth = this.ClientSize.Width-(if scroll.Visible || this.KeepScrollRoom then scroll.Width else 0)

    member private this.tops =
        let key = (box rows,this.contentWidth,this.rowHeight)
        let (keyRows,keyWidth,keyHeight) = rowTopsKey
        let (_,width,height) = key
        if not (Object.ReferenceEquals(keyRows,rows)) || keyWidth<>width || keyHeight<>height then
            let tops = Array.zeroCreate (rows.Length+1)
            rows |> Array.iteri(fun index (item,level) -> tops.[index+1] <- tops.[index]+this.itemHeight(item,level))
            rowTops <- tops
            rowTopsKey <- key
        rowTops
    member private this.rowsHeight = this.tops.[rows.Length]
    /// The top of a shown row in client coordinates.
    member private this.rowTop(index:int) = this.headerHeight+this.tops.[index]-offset
    member private this.rowSpan(index:int) = this.tops.[index+1]-this.tops.[index]
    /// One line, or as many as its chips need; taller by a line of small type for chips with
    /// their notes under their text.
    member private this.itemHeight(item:TreeListItem, level:int) =
        if item.Chips.IsEmpty && not item.ChipAdd then this.rowHeight
        else
            let _,_,_,lines = this.chipLayout(item,level,0)
            this.rowHeight+(this.chipHeightOf item-this.chipHeight)+(lines-1)*this.chipPitchOf item
    member private this.chipHeight = this.rowHeight-Dpi.scale 12
    member private this.detailFont = SettingsUi.font (SettingsUi.smallFamily()) 8.5f FontStyle.Regular
    member private this.chipHeightOf(item:TreeListItem) =
        let height = this.chipHeight+(if item.ChipDetails then this.detailFont.Height else 0)
        if chipDragging && obj.ReferenceEquals(item,chipTarget) then max height chipOrigin.Height else height
    member private this.chipPitchOf(item:TreeListItem) = this.chipHeightOf item+Dpi.scale 6

    /// Recomputes the visible rows after items, expansion or roots change.
    member this.Rebuild() =
        let visible = ResizeArray<TreeListItem * int>()
        let rec add level (item:TreeListItem) =
            visible.Add((item,level))
            if item.Expanded then for child in item.Children do add (level+1) child
        for root in roots do add 0 root
        rows <- visible.ToArray()
        iconSlots <- rows |> Array.fold(fun most (item,_) -> if isNull item.Icon then most else max most (1+item.MoreIcons.Length)) 1
        if not (isNull selected) && not (rows |> Array.exists(fun (item,_) -> Object.ReferenceEquals(item,selected))) then
            selected <- null
            selectionChanged.Trigger(EventArgs.Empty)
        this.updateScroll()
        this.Invalidate()
        rowsChanged.Trigger(EventArgs.Empty)

    member private this.updateScroll() =
        let maximum = max 0 (this.rowsHeight-this.viewport)
        offset <- max 0 (min maximum offset)
        scroll.Bounds <- Rectangle(this.ClientSize.Width-scroll.Width,this.headerHeight,scroll.Width,this.viewport)
        scroll.configure(maximum,this.viewport,offset)
        this.updateEditorBounds()

    /// The caller owns the editor; keep it attached to its name cell while scrolling.
    member this.SetRowEditor(item:TreeListItem, editor:Control, ?includeIcon:bool) =
        this.ClearRowEditor()
        rowEditor <- Some(item,editor,defaultArg includeIcon false)
        this.Controls.Add(editor)
        this.EnsureVisible(item)
        this.updateEditorBounds()
        editor.BringToFront()

    /// Where a shown row is in the client area, for a control put over part of it; None for a
    /// row not shown.
    member this.RowBounds(item:TreeListItem) =
        this.indexOf item |> Option.map(fun index -> Rectangle(0,this.rowTop index,this.contentWidth,this.rowHeight))

    member this.ClearRowEditor() =
        let previous = rowEditor
        rowEditor <- None
        previous |> Option.iter(fun (_,editor,_) -> editor.Visible <- false; this.Controls.Remove(editor))

    member private this.highlight(isSelected:bool, p:SettingsPalette) =
        let color = if isSelected then p.selection else p.hover
        if not this.SoftHighlight || SystemInformation.HighContrast then color
        else
            let half (a:byte) (b:byte) = (int a+int b)/2
            Color.FromArgb(half p.surface.R color.R,half p.surface.G color.G,half p.surface.B color.B)

    /// A text field keeps its field colour so it stands out from a selected row, as buttons do;
    /// other editors take the row's colour behind their own controls.
    member private this.colorEditor(item:TreeListItem,editor:Control) =
        let p = this.colors()
        let row = if Object.ReferenceEquals(item,selected) then this.highlight(true,p) else p.surface
        match editor with
        | :? SettingsInputFrame as field -> field.PlaceOn row
        | _ -> editor.BackColor <- row

    member private this.updateEditorBounds() =
        rowEditor |> Option.iter(fun (item,editor,includeIcon) ->
            this.colorEditor(item,editor)
            match rows |> Array.tryFindIndex(fun (row,_) -> Object.ReferenceEquals(row,item)) with
            | Some index ->
                let top = this.rowTop index
                let (icon:Rectangle),(bounds:Rectangle) = this.nameLayout(item,snd rows.[index],top)
                let left = if includeIcon then icon.Left else bounds.Left
                // A row with chips names something short: half the cell is room enough to rename it.
                let right = if item.Chips.IsEmpty && not item.ChipAdd then bounds.Right else bounds.Left+bounds.Width/2
                editor.Bounds <- Rectangle(left,top+Dpi.scale 3,right-left,max 1 (this.rowHeight-Dpi.scale 6))
                editor.Visible <- top>=this.headerHeight && top+this.rowHeight<=this.ClientSize.Height
            | None -> editor.Visible <- false)

    member private this.columnBounds : Rectangle[] =
        let overlay (column:TreeListColumn) = column.Kind=ActionColumn && column.Overlay
        let widths = columns |> Array.map(fun column -> if overlay column then 0 else Dpi.scale column.Width)
        if this.IconsAfterName then widths.[0] <- widths.[0] + this.iconStripWidth + Dpi.scale 8
        let fixedWidth = widths |> Array.sum
        let fill = max (Dpi.scale 80) (this.contentWidth-fixedWidth)
        let widths = Array.map2 (fun (column:TreeListColumn) width -> if width=0 && not(overlay column) then fill else width) columns widths
        let lefts = Array.scan (+) 0 widths
        Array.init columns.Length (fun i -> Rectangle(lefts.[i],0,widths.[i],0))

    /// Each column's left edge and width, as laid out now.
    member this.ColumnSpans = this.columnBounds |> Array.map(fun cell -> cell.X,cell.Width)

    member private this.indexOf(item:TreeListItem) = rows |> Array.tryFindIndex(fun (row,_) -> Object.ReferenceEquals(row,item))

    member this.SelectedItem
        with get() = selected
        and set(item:TreeListItem) =
            if not (Object.ReferenceEquals(item,selected)) then
                selected <- item
                this.EnsureVisible(item)
                this.Invalidate()
                selectionChanged.Trigger(EventArgs.Empty)

    member this.EnsureVisible(item:TreeListItem) =
        match this.indexOf item with
        | Some index ->
            let top,bottom = this.tops.[index],this.tops.[index+1]
            smooth.stop()
            if top < offset then offset <- top
            elif bottom > offset+this.viewport then offset <- max 0 (min top (bottom-this.viewport))
            this.updateScroll()
            this.Invalidate()
        | None -> ()

    member this.SetExpanded(item:TreeListItem, expanded:bool) =
        if item.Children.Count>0 && item.Expanded<>expanded then
            item.Expanded <- expanded
            expandedChanged.Trigger(item)
            this.Rebuild()

    /// Keep movement from a search field in sync with the list's expanded rows.
    member internal this.MoveSelection(delta:int) =
        if rows.Length>0 then
            let current = this.indexOf selected |> Option.defaultValue -1
            this.SelectedItem <- fst rows.[max 0 (min (rows.Length-1) (current+delta))]

    member private this.rowAt(y:int) =
        if y < this.headerHeight then None
        else
            let y = y-this.headerHeight+offset
            let tops = this.tops
            if y<0 then None
            else
                [0..rows.Length-1] |> List.tryFind(fun index -> y<tops.[index+1])
                |> Option.map(fun index -> index,rows.[index])

    /// The item on the shown row at a point, if any.
    member this.ItemAt(point:Point) = this.rowAt point.Y |> Option.map(fun (_,(item,_)) -> item)

    member private this.expanderBounds(level:int, rowTop:int) =
        let size = Dpi.scale 16
        Rectangle(Dpi.scale 8+level*Dpi.scale 20,rowTop+(this.rowHeight-size)/2,size,size)

    member private this.checkBounds(column:Rectangle, rowTop:int) =
        let size = Dpi.scale 16
        Rectangle(column.X+(column.Width-size)/2,rowTop+(this.rowHeight-size)/2,size,size)

    member private this.textLeft(level:int) =
        let expander = if this.ShowExpanders then Dpi.scale 8+level*Dpi.scale 20+Dpi.scale 20 else Dpi.scale 10
        expander

    /// The name cell of a row: its icon box and its text bounds.
    /// Where a top-level row's name starts, for text over the list to line up with it.
    member this.NameLeft(item:TreeListItem) = let _,bounds = this.nameLayout(item,0,0) in bounds.X

    member private this.nameLayout(item:TreeListItem, level:int, top:int) =
        let cell = this.columnBounds.[0]
        let size = Dpi.scale this.IconSize
        let left = cell.X+this.textLeft level
        let right = cell.Right-Dpi.scale (this.CellGap/2)
        let iconLeft = if this.IconsAfterName then right-this.iconStripWidth else left
        let width,height =
            match item.Sample with
            | Some(dimensions,_) -> Dpi.scale dimensions.Width,Dpi.scale dimensions.Height
            | None -> size,size
        let iconBox = Rectangle(iconLeft,top+(this.rowHeight-height)/2+Dpi.scale this.IconOffsetY,width,height)
        // Names line up with the widest strip of icons in the visible rows.
        let hasIcon = this.ReserveIconSpace || item.Sample.IsSome || not (isNull item.Icon) || item.Glyph<>NoGlyph || item.Swatch.IsSome
        let x = if hasIcon && not this.IconsAfterName then left+max width this.iconStripWidth+Dpi.scale 8 else left
        let edge = if this.IconsAfterName then iconLeft-Dpi.scale 8 else right
        iconBox,Rectangle(x,top,max 1 (edge-x),this.rowHeight)

    member private this.suffixLayout(item:TreeListItem, bounds:Rectangle) =
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
        let measure (font:Font) (value:string) = TextRenderer.MeasureText(value,font,Size(Int32.MaxValue,this.rowHeight),flags).Width
        let font = SettingsUi.font (SettingsUi.smallTextFamily this.Font.FontFamily.Name) (this.Font.SizeInPoints*0.86f) FontStyle.Regular
        let gap = Dpi.scale 6
        let width = measure font item.Suffix
        let nameWidth = min (measure this.Font item.Text+Dpi.scale 2) (max 0 (bounds.Width-width-gap))
        let left = bounds.X+nameWidth+gap
        let name = Rectangle(bounds.X,bounds.Y,max 1 nameWidth,bounds.Height)
        let suffix = Rectangle(left,bounds.Y,max 1 (min width (bounds.Right-left)),bounds.Height)
        name,suffix,font

    /// Where a row's name ends and its chips go: the name keeps at most a quarter of the cell, and
    /// no more than a short name needs, when the row has chips. The chips, each with its x box when removable, then the "+" box; they
    /// wrap onto more lines, lined up under the first chip, and the last value is how many lines.
    member private this.chipLayout(item:TreeListItem, level:int, top:int) =
        let _,bounds = this.nameLayout(item,level,top)
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
        let measure (text:string) = TextRenderer.MeasureText(text,this.Font,Size(Int32.MaxValue,this.rowHeight),flags).Width
        let nameWidth = min (measure item.Text) (min (bounds.Width/4) (Dpi.scale 130))
        let height = this.chipHeightOf item
        let firstY = top+(this.rowHeight-this.chipHeight)/2
        let pad,gap,icon,close = Dpi.scale 8,Dpi.scale 6,Dpi.scale 16,Dpi.scale 14
        // A row without a name starts its chips where the names of the rows around it start.
        let left = if item.Text="" then bounds.X else bounds.X+nameWidth+Dpi.scale 12
        let right = max (left+height) bounds.Right
        let widthOf (chip:TreeListChip) =
            if item.ChipColumns>0 then max height ((right-left-(item.ChipColumns-1)*gap)/item.ChipColumns) else
            let iconWidth = if isNull chip.Icon then 0 else icon+Dpi.scale 5
            let closeWidth = if chip.Removable then Dpi.scale 4+close+Dpi.scale 2 else pad
            let menuWidth = if item.ChipMenu then close+Dpi.scale 2 else 0
            min (right-left) (pad+iconWidth+min (Dpi.scale 160) (measure chip.Text+Dpi.scale 4)+menuWidth+closeWidth)
        let mutable x,line = left,0
        let place width =
            if x>left && x+width>right then
                x <- left
                line <- line+1
            let box = Rectangle(x,firstY+line*this.chipPitchOf item,width,height)
            x <- x+width+gap
            box
        let laid =
            item.Chips |> List.mapi(fun index chip ->
                let box = place (widthOf chip)
                let closeBox = if chip.Removable then Some(Rectangle(box.Right-Dpi.scale 2-close-Dpi.scale 2,box.Y+(height-close)/2,close,close)) else None
                index,box,closeBox)
        if chipDragging && obj.ReferenceEquals(item,chipTarget) then
            chipSlot <- place (min (right-left) chipOrigin.Width)
        let add = if item.ChipAdd then Some(place height) else None
        Rectangle(bounds.X,bounds.Y,nameWidth,bounds.Height),laid,add,line+1

    /// The row under a point whose chips are drawn, with their layout.
    member private this.chipsAt(point:Point) =
        match this.rowAt point.Y with
        | Some(index,(item,level)) when not item.Chips.IsEmpty || item.ChipAdd ->
            let _,laid,add,_ = this.chipLayout(item,level,this.rowTop index)
            Some(item,laid,add)
        | _ -> None

    /// The removable chip whose x is under a point, with its row.
    member private this.chipCloseAt(point:Point) =
        this.chipsAt point |> Option.bind(fun (item,laid,_) ->
            laid |> List.tryPick(fun (chip,_,closeBox) ->
                closeBox |> Option.filter(fun (box:Rectangle) -> Rectangle.Inflate(box,Dpi.scale 2,Dpi.scale 2).Contains(point))
                         |> Option.map(fun _ -> item,chip)))

    /// The chip under a point, with its row.
    member private this.chipAt(point:Point) =
        this.chipsAt point |> Option.bind(fun (item,laid,_) ->
            laid |> List.tryPick(fun (chip,box:Rectangle,_) -> if box.Contains point then Some(item,chip) else None))

    /// The arrow after a chip's text that says the chip is a menu, on rows whose chips are.
    member private this.chipMenuBox(item:TreeListItem, box:Rectangle, closeBox:Rectangle option) =
        if not item.ChipMenu then None else
        let arrow = Dpi.scale 14
        let right = match closeBox with Some(close:Rectangle) -> close.X-Dpi.scale 2 | None -> box.Right-Dpi.scale 6
        Some(Rectangle(right-arrow,box.Y+(box.Height-arrow)/2,arrow,arrow))

    /// The chip under a point that is a menu, with its row.
    member private this.chipMenuAt(point:Point) =
        this.chipAt point |> Option.filter(fun (item,_) -> item.ChipMenu)

    /// Where a shown chip that is a menu is, in client coordinates: what its menu opens under.
    member this.ChipMenuBounds(item:TreeListItem, chip:int) =
        this.indexOf item |> Option.bind(fun index ->
            let _,laid,_,_ = this.chipLayout(item,snd rows.[index],this.rowTop index)
            laid |> List.tryPick(fun (i,box,_) -> if i=chip && item.ChipMenu then Some box else None))

    /// Where a shown row's "+" is, in client coordinates.
    member this.ChipAddBounds(item:TreeListItem) =
        this.indexOf item |> Option.bind(fun index ->
            let _,_,add,_ = this.chipLayout(item,snd rows.[index],this.rowTop index)
            add)

    /// The row whose "+" after its chips is under a point.
    member private this.chipAddAt(point:Point) =
        this.chipsAt point |> Option.bind(fun (item,_,add) ->
            add |> Option.filter(fun (box:Rectangle) -> box.Contains(point)) |> Option.map(fun _ -> item))

    /// The action buttons of the row under the pointer, at the start of the action column, so
    /// they stay in one place from row to row.
    member private this.actionButtons(item:TreeListItem, top:int) =
        match columns |> Array.tryFindIndex(fun column -> column.Kind=ActionColumn) with
        | Some column when Object.ReferenceEquals(item,hovered) || item.AlwaysShowActions ->
            let cell = this.columnBounds.[column]
            let button,gap = Dpi.scale 24,Dpi.scale 2
            let count = List.length (this.actions item : TreeListGlyph list)
            // Over the row's right end, or at the start of a column of their own.
            let left = if columns.[column].Overlay then this.contentWidth-Dpi.scale 8-(count*button+(count-1)*gap) else cell.X
            (this.actions item) |> List.mapi(fun i _ -> Rectangle(left+i*(button+gap),top+(this.rowHeight-button)/2,button,button))
        | _ -> []

    member private this.actions(item:TreeListItem) = item.Actions |> Option.defaultValue this.RowActions

    /// The row action under a point, with its row.
    member internal this.ActionAt(point:Point) =
        match this.rowAt point.Y with
        | Some(index,(item,_)) ->
            this.actionButtons(item,this.rowTop index)
            |> List.tryFindIndex(fun (button:Rectangle) -> button.Contains(point))
            |> Option.filter(fun action -> (this.actions item).[action]<>NoGlyph)
            |> Option.map(fun action -> item,action)
        | None -> None

    member private this.toggleCheck(item:TreeListItem, column:int) =
        match item.check column with
        | Some value when item.checkEnabled column ->
            let value = value && not (item.mixed column)
            item.Checks.[column] <- Some(not value)
            if item.mixed column then item.Mixed.[column] <- false
            this.Invalidate()
            checkChanged.Trigger((item,column,not value))
        | _ -> ()

    /// A switch as the settings pages' toggles look, at rest.
    static member drawSwitch(g:Graphics, box:Rectangle, isOn:bool, p:SettingsPalette) =
        SettingsShapes.drawSwitch g (RectangleF.op_Implicit box) (if isOn then 1.0f else 0.0f) false true p

    /// Draws a glyph on a 16-unit grid scaled to the box.
    static member drawGlyph(g:Graphics, glyph:TreeListGlyph, box:Rectangle, color:Color) =
        let code =
            match glyph with
            | AddGlyph -> Some 0xE710 | EditGlyph -> Some 0xE70F | DeleteGlyph -> Some 0xE74D | WindowGlyph -> Some 0xE737
            | RemoveGlyph -> Some 0xE711
            | SaveTemplateGlyph -> Some 0xE74E | LaunchGroupGlyph -> Some 0xE768
            | GroupGlyph | FolderGlyph -> Some 0xE8B7
            | WorkspaceGlyph -> SettingsPageIcons.glyph SettingsViewType.LayoutSettings
            | UngroupGlyph | NoGlyph -> None
        if not (code |> Option.exists(fun code -> UiFace.glyph g code (RectangleF.op_Implicit box) color)) then
            let state = g.Save()
            g.SmoothingMode <- SmoothingMode.AntiAlias
            g.TranslateTransform(float32 box.X,float32 box.Y)
            g.ScaleTransform(float32 box.Width/16.0f,float32 box.Height/16.0f)
            use pen = new Pen(color,(if UiFace.icons.Force().IsSome then 1.0f else 1.2f))
            match glyph with
            | SaveTemplateGlyph ->
                g.DrawPolygon(pen,[|PointF(2.f,2.f);PointF(11.f,2.f);PointF(14.f,5.f);PointF(14.f,14.f);PointF(2.f,14.f)|])
                g.DrawRectangle(pen,5.f,2.f,5.f,4.f)
                g.DrawRectangle(pen,5.f,9.f,6.f,5.f)
            | LaunchGroupGlyph ->
                g.DrawPolygon(pen,[|PointF(4.f,2.f);PointF(14.f,8.f);PointF(4.f,14.f)|])
            | AddGlyph ->
                g.DrawLine(pen,3.0f,8.0f,13.0f,8.0f)
                g.DrawLine(pen,8.0f,3.0f,8.0f,13.0f)
            | RemoveGlyph ->
                g.DrawLine(pen,3.f,3.f,13.f,13.f)
                g.DrawLine(pen,3.f,13.f,13.f,3.f)
            | WindowGlyph ->
                use frame = SettingsShapes.rounded (RectangleF(1.5f,2.5f,13.0f,11.0f)) 2.0f
                g.DrawPath(pen,frame)
                g.DrawLine(pen,1.5f,5.5f,14.5f,5.5f)
            | GroupGlyph | FolderGlyph ->
                use frame = SettingsShapes.rounded (RectangleF(1.5f,5.0f,13.0f,9.0f)) 2.0f
                g.DrawPath(pen,frame)
                g.DrawLines(pen,[|PointF(2.5f,5.0f);PointF(2.5f,2.5f);PointF(7.0f,2.5f);PointF(8.5f,5.0f)|])
            | WorkspaceGlyph ->
                use back = SettingsShapes.rounded (RectangleF(1.5f,1.5f,9.5f,8.5f)) 1.5f
                use front = SettingsShapes.rounded (RectangleF(5.0f,6.0f,9.5f,8.5f)) 1.5f
                g.DrawPath(pen,back)
                g.DrawPath(pen,front)
            | EditGlyph ->
                use pencil = new GraphicsPath()
                pencil.AddLines([|PointF(2.5f,13.5f);PointF(3.2f,10.6f);PointF(10.8f,3.0f);PointF(13.0f,5.2f);PointF(5.4f,12.8f)|])
                pencil.CloseFigure()
                g.DrawPath(pen,pencil)
                g.DrawLine(pen,9.2f,4.6f,11.4f,6.8f)
            | UngroupGlyph ->
                use left = SettingsShapes.rounded (RectangleF(1.5f,4.0f,5.0f,8.0f)) 1.5f
                use right = SettingsShapes.rounded (RectangleF(9.5f,4.0f,5.0f,8.0f)) 1.5f
                g.DrawPath(pen,left)
                g.DrawPath(pen,right)
                g.DrawLines(pen,[|PointF(7.0f,2.0f);PointF(8.0f,4.5f);PointF(9.0f,2.0f)|])
                g.DrawLines(pen,[|PointF(7.0f,14.0f);PointF(8.0f,11.5f);PointF(9.0f,14.0f)|])
            | DeleteGlyph ->
                g.DrawLine(pen,2.5f,4.5f,13.5f,4.5f)
                g.DrawLines(pen,[|PointF(6.0f,4.5f);PointF(6.0f,2.5f);PointF(10.0f,2.5f);PointF(10.0f,4.5f)|])
                g.DrawLines(pen,[|PointF(3.8f,4.5f);PointF(4.6f,13.5f);PointF(11.4f,13.5f);PointF(12.2f,4.5f)|])
                g.DrawLine(pen,6.8f,7.0f,6.8f,11.0f)
                g.DrawLine(pen,9.2f,7.0f,9.2f,11.0f)
            | NoGlyph -> ()
            g.Restore(state)

    /// A text with its matching runs in the accent colour, as the settings search shows them,
    /// the colour changing mid-word; cut with an ellipsis where it does not fit.
    static member drawMarked(g:Graphics, text:string, runs:(int * int) list, bounds:Rectangle, flags:TextFormatFlags, font:Font, color:Color, p:SettingsPalette, ?dimmed:bool) =
        if runs.IsEmpty || text="" then TextRenderer.DrawText(g,text,font,bounds,color,flags)
        else
            let pieces = flags &&& ~~~(TextFormatFlags.EndEllipsis ||| TextFormatFlags.HorizontalCenter) ||| TextFormatFlags.NoPadding
            let width (part:string) = TextRenderer.MeasureText(g,part,font,Size(Int32.MaxValue,bounds.Height),pieces).Width
            // The padding DrawText puts each side of a whole text: the pieces start after it, where
            // the text stood before anything matched, so typing does not move it.
            let pad =
                let padded = TextRenderer.MeasureText(g,text,font,Size(Int32.MaxValue,bounds.Height),flags &&& ~~~TextFormatFlags.EndEllipsis).Width
                max 0 ((padded-width text)/2)
            let room = max 1 (bounds.Width-pad*2)
            // Cut where an ellipsis still fits, since the pieces cannot be shortened as a whole.
            let text =
                if width text<=room then text
                else
                    let rec fit fits tooLong =
                        if tooLong-fits<=1 then fits
                        else
                            let middle = (fits+tooLong)/2
                            if width (text.Substring(0,middle)+"…")<=room then fit middle tooLong else fit fits middle
                    text.Substring(0,fit 0 text.Length).TrimEnd()+"…"
            // On a row that does nothing now, the match in the row's own grey, as a menu's disabled
            // item is all one grey: lit, it drew the eye to a row that cannot be taken.
            let marked =
                if defaultArg dimmed false then color
                elif SystemInformation.HighContrast then SystemColors.Highlight
                else p.accent
            let inRun i = runs |> List.exists(fun (start,length) -> i>=start && i<start+length)
            let state = g.Save()
            g.SetClip(bounds,CombineMode.Intersect)
            try
                // The whole text in one go, as it stands with nothing matched, once in each colour
                // through its own part of the row: drawn in pieces, the letters either side of a
                // cut lost their kerning and moved as a match came and went.
                let left = if flags.HasFlag TextFormatFlags.HorizontalCenter then bounds.Left+(bounds.Width-width text)/2 else bounds.Left+pad
                use lit = new Region(Rectangle.Empty)
                let mutable start = 0
                while start<text.Length do
                    let active = inRun start
                    let mutable finish = start+1
                    while finish<text.Length && inRun finish=active do finish <- finish+1
                    if active then
                        let x0 = left+(if start=0 then 0 else width (text.Substring(0,start)))
                        lit.Union(Rectangle(x0,bounds.Y,max 1 (left+width (text.Substring(0,finish))-x0),bounds.Height))
                    start <- finish
                use around = g.Clip
                g.SetClip(lit,CombineMode.Intersect)
                TextRenderer.DrawText(g,text,font,bounds,marked,flags)
                g.Clip <- around
                g.SetClip(lit,CombineMode.Exclude)
                TextRenderer.DrawText(g,text,font,bounds,color,flags)
            finally g.Restore(state)

    override this.OnResize(e) = base.OnResize(e); this.updateScroll()
    override this.OnGotFocus(e) = base.OnGotFocus(e); this.Invalidate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); this.Invalidate()
    override this.OnMouseWheel(e) =
        base.OnMouseWheel(e)
        smooth.by(-e.Delta*this.rowHeight*3/120)

    member private this.onExpander(index,item:TreeListItem,level,point:Point) =
        this.ShowExpanders && item.Children.Count>0 &&
        (this.expanderBounds(level,this.rowTop index)).Contains(point)

    /// An expander already acted on mouse down. A row click must not undo it.
    member internal this.ExpanderAt(point:Point) =
        this.ShowExpanders && (this.rowAt point.Y |> Option.exists(fun (index,(item,level)) ->
            this.onExpander(index,item,level,point)))

    /// The check column whose box is under the point, if any.
    member private this.checkAt(index,item:TreeListItem,point:Point) =
        let rowTop = this.rowTop index
        let bounds = this.columnBounds
        [0..columns.Length-1] |> List.tryFind(fun i ->
            columns.[i].Kind=CheckColumn && (item.check i).IsSome &&
            (this.checkBounds(bounds.[i],rowTop)).Contains(point))

    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        // A press acts: the tip has done its job, and must not cover what the press opens.
        tooltipText <- ""
        tooltip.Hide()
        this.Focus() |> ignore
        match this.rowAt e.Y, this.ActionAt e.Location with
        | _,_ when e.Button=MouseButtons.Left && (this.chipCloseAt e.Location).IsSome ->
            let item,chip = (this.chipCloseAt e.Location).Value
            this.SelectedItem <- item
            chipRemoved.Trigger((item,chip))
        | _,_ when e.Button=MouseButtons.Left && (this.chipAddAt e.Location).IsSome ->
            let item = (this.chipAddAt e.Location).Value
            this.SelectedItem <- item
            chipAddInvoked.Trigger(item)
        | _,_ when (e.Button=MouseButtons.Left || e.Button=MouseButtons.Right) && (this.chipMenuAt e.Location).IsSome ->
            let item,chip = (this.chipMenuAt e.Location).Value
            this.SelectedItem <- item
            if this.AllowChipMove && e.Button=MouseButtons.Left then
                chipOrigin <- this.ChipMenuBounds(item,chip) |> Option.defaultValue Rectangle.Empty
                chipPress <- Some(item,chip,e.Location)
                chipDragging <- false
                this.Capture <- true
            else chipInvoked.Trigger((item,chip))
        | _,_ when e.Button=MouseButtons.Left && (this.chipAt e.Location).IsSome ->
            let item,index = (this.chipAt e.Location).Value
            this.SelectedItem <- item
            if item.ActivateChips && not item.Chips.[index].Faded then chipInvoked.Trigger(item,index)
        | _,Some(item,action) when e.Button=MouseButtons.Left ->
            this.SelectedItem <- item
            actionInvoked.Trigger((item,action))
        | Some(index,(item,level)),_ when e.Button=MouseButtons.Left ->
            let checkColumn = this.checkAt(index,item,e.Location)
            if this.onExpander(index,item,level,e.Location) then
                this.SetExpanded(item,not item.Expanded)
            else
                this.SelectedItem <- item
                checkColumn |> Option.iter(fun column -> this.toggleCheck(item,column))
        | Some(_,(item,_)),_ -> this.SelectedItem <- item
        | None,_ -> ()

    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        let destination = chipTarget
        let pressed = chipPress
        chipPress <- None
        this.Capture <- false
        match pressed with
        | Some(source,index,_) when e.Button=MouseButtons.Left ->
            if chipDragging then
                match Option.ofObj destination with
                | Some target when this.ClientRectangle.Contains e.Location && not(obj.ReferenceEquals(source,target)) ->
                    chipMoved.Trigger(source,index,target)
                | _ -> ()
            elif this.chipMenuAt e.Location = Some(source,index) then chipInvoked.Trigger(source,index)
        | _ -> ()
        chipDragging <- false
        this.Invalidate()

    override this.OnMouseCaptureChanged(e) =
        base.OnMouseCaptureChanged(e)
        if not this.Capture then
            chipPress <- None
            chipTarget <- null
            this.updateScroll()
            this.Invalidate()

    override this.OnMouseDoubleClick(e) =
        base.OnMouseDoubleClick(e)
        match this.rowAt e.Y with
        // Each press on the arrow, a check box or a row action already acted; a quick second press
        // there must not also expand, collapse or open the row.
        | Some(index,(item,level)) when not (this.onExpander(index,item,level,e.Location))
                                        && (this.checkAt(index,item,e.Location)).IsNone
                                        && (this.chipCloseAt e.Location).IsNone && (this.chipMenuAt e.Location).IsNone
                                        && (this.chipAddAt e.Location).IsNone && (this.ActionAt e.Location).IsNone ->
            if not this.ExpandOnDoubleClick then itemActivated.Trigger(item)
            elif item.Children.Count>0 then this.SetExpanded(item,not item.Expanded)
        | _ -> ()

    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        chipPointer <- e.Location
        match chipPress with
        | Some(_,_,start) when e.Button=MouseButtons.Left ->
            let size = SystemInformation.DragSize
            if abs(e.X-start.X)>size.Width/2 || abs(e.Y-start.Y)>size.Height/2 then
                let target =
                    match this.rowAt e.Y,chipPress with
                    | Some(_,(row,_)),Some(source,_,_) when not(obj.ReferenceEquals(row,source)) && this.ClientRectangle.Contains e.Location -> row
                    | _ -> null
                chipDragging <- true
                chipTarget <- target
                this.updateScroll()
                tooltip.Hide()
                this.Invalidate()
        | _ -> ()
        let item = match this.rowAt e.Y with Some(_,(item,_)) -> item | None -> null
        let rowChanged = not (Object.ReferenceEquals(item,hovered))
        if rowChanged then
            hovered <- item
            this.Invalidate()
        let action = this.ActionAt e.Location |> Option.map snd |> Option.defaultValue -1
        if action<>hoveredAction then
            hoveredAction <- action
            this.Invalidate()
        let chip = this.chipCloseAt e.Location
        let same = match chip,hoveredChip with
                   | Some(a,i),Some(b,j) -> Object.ReferenceEquals(a,b) && i=j
                   | None,None -> true
                   | _ -> false
        if not same then
            hoveredChip <- chip
            this.Invalidate()
        let hit = this.chipAt e.Location
        let menu = hit |> Option.filter(fun (item,_) -> item.ChipMenu)
        let clickable = hit |> Option.filter(fun (item,i) -> item.ActivateChips && not item.Chips.[i].Faded)
        let clickableRow = this.ClickableRows && not (isNull item) && not item.Dimmed
        this.Cursor <- if clickableRow || action>=0 || clickable.IsSome then Cursors.Hand else Cursors.Default
        let pointed = menu |> Option.orElse clickable
        let sameMenu = match pointed,hoveredChipMenu with
                       | Some(a,i),Some(b,j) -> Object.ReferenceEquals(a,b) && i=j
                       | None,None -> true
                       | _ -> false
        if not sameMenu then
            hoveredChipMenu <- pointed
            this.Invalidate()
        let add = this.chipAddAt e.Location |> Option.toObj
        if not (Object.ReferenceEquals(add,hoveredChipAdd)) then
            hoveredChipAdd <- add
            this.Invalidate()
        // Say what a button does, in the settings' own popup pointing at it; show the full text
        // when the tree column truncates it.
        let around = Rectangle(e.X-Dpi.scale 8,e.Y-Dpi.scale 8,Dpi.scale 16,Dpi.scale 16)
        let text,part =
            match this.ActionAt e.Location,this.rowAt e.Y with
            | Some(item,action),Some(index,_) ->
                this.GlyphTips.TryFind((this.actions item).[action]) |> Option.defaultValue "",
                (this.actionButtons(item,this.rowTop index)).[action]
            | None,_ when chip.IsSome ->
                let box = this.chipsAt e.Location |> Option.bind(fun (_,laid,_) ->
                              laid |> List.tryPick(fun (index,_,close) -> if index=snd chip.Value then close else None))
                this.ChipRemoveTip,Option.defaultValue around box
            | None,_ when menu.IsSome ->
                // What the menu is for; a chip cut short says its whole text instead.
                let item,index = menu.Value
                let box = this.ChipMenuBounds(item,index)
                let chip = item.Chips.[index]
                let cut =
                    box |> Option.exists(fun box ->
                        let left = box.X+Dpi.scale 8+(if isNull chip.Icon then 0 else Dpi.scale 16+Dpi.scale 5)
                        let right = box.Right-Dpi.scale 8-Dpi.scale 14
                        TextRenderer.MeasureText(chip.Text,this.Font,Size(Int32.MaxValue,box.Height),TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width > right-left)
                (if chip.Note<>"" then chip.Text+Environment.NewLine+chip.Note elif cut then chip.Text else item.ChipTip),Option.defaultValue around box
            | None,_ when not(isNull add) -> this.ChipAddTip,Option.defaultValue around (this.ChipAddBounds add)
            | None,Some(index,(item,_)) when (this.checkAt(index,item,e.Location)).IsSome ->
                let column = (this.checkAt(index,item,e.Location)).Value
                columns.[column].Tip,this.checkBounds(this.columnBounds.[column],this.rowTop index)
            | None,Some(index,(item,level)) when item.WarningTip<>"" ->
                let icon,bounds = this.nameLayout(item,level,this.rowTop index)
                let _,suffix,_ = this.suffixLayout(item,bounds)
                let area = Rectangle.FromLTRB(icon.Left,bounds.Top,min bounds.Right suffix.Right,bounds.Bottom)
                (if area.Contains(e.Location) then item.WarningTip else ""),area
            | None,Some(index,(item,level)) when item.IconTip<>"" && (let icon,_ = this.nameLayout(item,level,this.rowTop index) in Rectangle.Inflate(icon,Dpi.scale 4,Dpi.scale 4).Contains(e.Location)) ->
                let icon,_ = this.nameLayout(item,level,this.rowTop index)
                item.IconTip,icon
            | None,Some(_,(item,_)) when not item.Chips.IsEmpty ->
                // A chip cut short says its whole text.
                this.chipsAt e.Location
                |> Option.bind(fun (_,laid,_) -> laid |> List.tryFind(fun (_,box:Rectangle,_) -> box.Contains(e.Location)))
                |> Option.bind(fun (index,box,close) ->
                    let chip = item.Chips.[index]
                    let left = box.X+Dpi.scale 8+(if isNull chip.Icon then 0 else Dpi.scale 16+Dpi.scale 5)
                    let right =
                        match this.chipMenuBox(item,box,close),close with
                        | Some(arrow:Rectangle),_ -> arrow.X-Dpi.scale 2
                        | None,Some(close:Rectangle) -> close.X-Dpi.scale 4
                        | None,None -> box.Right-Dpi.scale 8
                    let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
                    let cut = TextRenderer.MeasureText(chip.Text,this.Font,Size(Int32.MaxValue,box.Height),flags).Width > right-left
                    match cut,chip.Note with
                    | true,"" -> Some(chip.Text,box)
                    | true,note -> Some(chip.Text+Environment.NewLine+note,box)
                    | false,"" -> None
                    // A long condition or permission warning may only fit in the tooltip.
                    | false,note when item.ChipDetails && TextRenderer.MeasureText(note,this.detailFont,Size(Int32.MaxValue,box.Height),flags).Width <= right-left -> None
                    | false,note -> Some(note,box))
                |> Option.defaultValue ("",around)
            | None,Some(index,(item,level)) when this.ShowTruncatedNameTip && e.X < (this.columnBounds).[0].Right ->
                let _,bounds = this.nameLayout(item,level,this.rowTop index)
                (if TextRenderer.MeasureText(item.Text,this.Font).Width > bounds.Width then item.Text else ""),bounds
            | _ -> "",around
        let text = if chipDragging && chipPress.IsSome then "" else text
        if text<>tooltipText || (rowChanged && text<>"") then
            tooltipText <- text
            tooltip.Show(text,part)

    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        this.Cursor <- Cursors.Default
        hovered <- null
        hoveredAction <- -1
        hoveredChip <- None
        hoveredChipMenu <- None
        hoveredChipAdd <- null
        tooltipText <- ""
        tooltip.Hide()
        this.Invalidate()

    override this.IsInputKey(key) =
        match key &&& Keys.KeyCode with
        | Keys.Up | Keys.Down | Keys.Left | Keys.Right | Keys.Home | Keys.End | Keys.PageUp | Keys.PageDown | Keys.Enter -> true
        | _ -> base.IsInputKey(key)

    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        if not e.Handled && rows.Length>0 then
            let current = match this.indexOf selected with Some index -> index | None -> -1
            let page = max 1 (this.viewport/this.rowHeight)
            let go index = this.SelectedItem <- fst rows.[max 0 (min (rows.Length-1) index)]
            let handled =
                match e.KeyCode with
                | Keys.Down -> go (current+1); true
                | Keys.Up -> go (if current<0 then 0 else current-1); true
                | Keys.Home -> go 0; true
                | Keys.End -> go (rows.Length-1); true
                | Keys.PageDown -> go (current+page); true
                | Keys.PageUp -> go (current-page); true
                | Keys.Right when not (isNull selected) ->
                    if selected.Children.Count>0 && not selected.Expanded then this.SetExpanded(selected,true)
                    elif selected.Children.Count>0 then this.SelectedItem <- selected.Children.[0]
                    true
                | Keys.Left when not (isNull selected) ->
                    if selected.Expanded then this.SetExpanded(selected,false)
                    elif not (isNull selected.Parent) then this.SelectedItem <- selected.Parent
                    true
                | Keys.Enter when not (isNull selected) -> itemActivated.Trigger(selected); true
                | Keys.Space when not (isNull selected) ->
                    [0..columns.Length-1] |> List.tryFind(fun i -> columns.[i].Kind=CheckColumn && (selected.check i).IsSome && selected.checkEnabled i)
                    |> Option.iter(fun column -> this.toggleCheck(selected,column))
                    true
                | _ -> false
            if handled then e.Handled <- true

    abstract member PaintSurface : Graphics -> unit
    default this.PaintSurface(g) = g.Clear(this.BackColor)

    override this.OnPaint(e) =
        let p = this.colors()
        rowEditor |> Option.iter(fun (item,editor,_) -> this.colorEditor(item,editor))
        let g = e.Graphics
        this.PaintSurface(g)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let bounds = this.columnBounds
        // GDI text must honour the GDI+ viewport when a row scrolls partly under the header.
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis ||| TextFormatFlags.SingleLine ||| TextFormatFlags.PreserveGraphicsClipping
        let rowHeight = this.rowHeight
        let tops = this.tops
        g.SetClip(Rectangle(0,this.headerHeight,this.contentWidth,this.viewport))
        for index in 0..rows.Length-1 do
          if tops.[index+1]>offset && tops.[index]<offset+this.viewport then
            let item,level = rows.[index]
            let top = this.rowTop index
            let row = Rectangle(Dpi.scale 2,top+1,this.contentWidth-Dpi.scale 4,this.rowSpan index-2)
            let current = Object.ReferenceEquals(item,selected)
            let marked = this.RowSelection |> Option.exists(fun marked -> marked item)
            let isSelected = current || marked
            let p = if isSelected then defaultArg this.SelectedColors p else p
            if isSelected || Object.ReferenceEquals(item,hovered) then
                use shape = SettingsShapes.rounded (RectangleF(float32 row.X,float32 row.Y,float32 row.Width,float32 row.Height)) (SettingsShapes.controlRadius())
                use fill = new SolidBrush(this.highlight(isSelected,p))
                g.FillPath(fill,shape)
                if current && this.RowSelection.IsSome then
                    use outline = new Pen((if SystemInformation.HighContrast then SystemColors.HighlightText else p.accent),float32 (Dpi.scale 1))
                    g.DrawPath(outline,shape)
            // After the highlight, and one crisp pixel: smoothed, it would blur into the rows around it.
            if item.SeparatorAbove && index>0 then
                use divider = new Pen(if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(110,p.muted))
                g.SmoothingMode <- SmoothingMode.None
                g.DrawLine(divider,Dpi.scale 10,top,this.contentWidth-Dpi.scale 10,top)
                g.SmoothingMode <- SmoothingMode.AntiAlias
            let text =
                // In the disabled grey, as a disabled button's text: the secondary grey stood nearly
                // as bright as the text on dark pages, and the row looked as if it could be taken.
                if item.Dimmed then (if SystemInformation.HighContrast then SystemColors.GrayText else p.disabledText)
                elif isSelected && SystemInformation.HighContrast then SystemColors.HighlightText
                else p.text
            for column in 0..columns.Length-1 do
                let cell = bounds.[column]
                let kind = columns.[column].Kind
                let drawnKind = if kind=SelectionMarkColumn && not marked then TextColumn else kind
                match drawnKind with
                | TextColumn when column=0 ->
                    if this.ShowExpanders && item.Children.Count>0 then
                        let box = this.expanderBounds(level,top)
                        let cx,cy,s = float32 box.X+float32 box.Width/2.0f,float32 box.Y+float32 box.Height/2.0f,float32(Dpi.scale 3)
                        let em = float32(Dpi.scale 12)
                        if not (UiFace.glyph g (if item.Expanded then 0xE70D else 0xE76C) (RectangleF(cx-em/2.0f,cy-em/2.0f,em,em)) p.muted) then
                            let points =
                                if item.Expanded then [|PointF(cx-s,cy-s/2.0f);PointF(cx,cy+s/2.0f);PointF(cx+s,cy-s/2.0f)|]
                                else [|PointF(cx-s/2.0f,cy-s);PointF(cx+s/2.0f,cy);PointF(cx-s/2.0f,cy+s)|]
                            use pen = new Pen(p.muted,1.5f)
                            g.DrawLines(pen,points)
                    let iconBox,bounds = this.nameLayout(item,level,top)
                    let editing = rowEditor |> Option.exists(fun (row,_,_) -> Object.ReferenceEquals(row,item))
                    let hidesIcon = rowEditor |> Option.exists(fun (row,_,includeIcon) -> includeIcon && Object.ReferenceEquals(row,item))
                    if not hidesIcon then
                        this.PaintIconMargin |> Option.iter(fun paint -> paint g iconBox item isSelected)
                    if not hidesIcon && item.Sample.IsSome then
                        let _,paint = item.Sample.Value
                        paint g iconBox
                    elif not hidesIcon && not (isNull item.Icon) then
                        g.InterpolationMode <- InterpolationMode.HighQualityBicubic
                        g.DrawImage(item.Icon,iconBox)
                        item.MoreIcons |> List.iteri(fun index icon ->
                            g.DrawImage(icon,Rectangle(iconBox.X+(index+1)*(iconBox.Width+this.iconGap),iconBox.Y,iconBox.Width,iconBox.Height)))
                    elif not hidesIcon && item.Glyph<>NoGlyph then
                        SettingsTreeList.drawGlyph(g,item.Glyph,iconBox,p.muted)
                    elif not hidesIcon && item.Swatch.IsSome then
                        // A dot as the tab menu shows its colours, with a hairline so a pale one shows on a pale surface.
                        let side = max 4 (iconBox.Width*2/3)
                        let dot = Rectangle(iconBox.X+(iconBox.Width-side)/2,iconBox.Y+(iconBox.Height-side)/2,side,side)
                        use fill = new SolidBrush(item.Swatch.Value)
                        g.FillEllipse(fill,dot)
                        use edge = new Pen(Color.FromArgb(60,p.text))
                        g.DrawEllipse(edge,dot)
                    if not hidesIcon && item.HintKey<>"" then
                        NumberBadgeSprite.drawHint g iconBox item.HintKey this.BackColor
                    if not editing then
                        let nameBounds,laid,add,_ = if item.Chips.IsEmpty && not item.ChipAdd then bounds,[],None,1 else this.chipLayout(item,level,top)
                        if item.Suffix="" && item.NameSwatch.IsNone then SettingsTreeList.drawMarked(g,item.Text,item.highlights 0,nameBounds,flags,this.Font,text,p,item.Dimmed)
                        elif item.Suffix="" then
                            // The dot right after the name, which gives way to it when room is short.
                            let side,gap = Dpi.scale 8,Dpi.scale 6
                            let measured = TextRenderer.MeasureText(g,item.Text,this.Font,Size(Int32.MaxValue,rowHeight),flags).Width
                            let nameWidth = min (measured+Dpi.scale 2) (max 0 (nameBounds.Width-side-gap))
                            SettingsTreeList.drawMarked(g,item.Text,item.highlights 0,Rectangle(nameBounds.X,nameBounds.Y,max 1 nameWidth,nameBounds.Height),flags,this.Font,text,p,item.Dimmed)
                            let dot = Rectangle(nameBounds.X+nameWidth+gap,nameBounds.Y+(nameBounds.Height-side)/2,side,side)
                            let state = g.Save()
                            g.SmoothingMode <- SmoothingMode.AntiAlias
                            use fill = new SolidBrush(item.NameSwatch.Value)
                            g.FillEllipse(fill,dot)
                            use edge = new Pen(Color.FromArgb(60,p.text))
                            g.DrawEllipse(edge,dot)
                            g.Restore(state)
                        else
                            let name,suffix,suffixFont = this.suffixLayout(item,nameBounds)
                            SettingsTreeList.drawMarked(g,item.Text,item.highlights 0,name,flags,this.Font,text,p,item.Dimmed)
                            let color =
                                if item.WarningTip<>"" then
                                    if not SystemInformation.HighContrast then p.usedGesture
                                    elif isSelected then SystemColors.HighlightText
                                    else SystemColors.WindowText
                                elif isSelected || item.Dimmed then text
                                else p.muted
                            SettingsTreeList.drawMarked(g,item.Suffix,item.SuffixHighlights,suffix,flags,suffixFont,color,p,item.Dimmed)
                        // Chips: a shade of the text over the row, so they show on any highlight.
                        let chipFill = if SystemInformation.HighContrast then SystemColors.Window else Color.FromArgb(26,p.text)
                        for chipIndex,box,closeBox in laid do
                            let chip = item.Chips.[chipIndex]
                            use shape = SettingsShapes.rounded (RectangleF(float32 box.X,float32 box.Y,float32 box.Width,float32 box.Height)) (SettingsShapes.controlRadius())
                            // Faded, only a trace of the fill; with a note, a dashed edge to say there
                            // is more to it, told on hover.
                            // A chip that is a menu lights up under the pointer, as a button does.
                            let pointedMenu = hoveredChipMenu |> Option.exists(fun (row,i) -> Object.ReferenceEquals(row,item) && i=chipIndex)
                            use fill = new SolidBrush(if chip.Faded && not SystemInformation.HighContrast then Color.FromArgb(10,p.text)
                                                      elif pointedMenu && not SystemInformation.HighContrast then Color.FromArgb(46,p.text)
                                                      else chipFill)
                            g.FillPath(fill,shape)
                            if SystemInformation.HighContrast then
                                use edge = new Pen(SystemColors.WindowText)
                                g.DrawPath(edge,shape)
                            elif chip.Note<>"" then
                                // As light as before, with gaps as long as the dashes, so the dashes
                                // read as such at a glance rather than as a faint solid line.
                                use edge = new Pen(Color.FromArgb(110,p.text),DashPattern=[|4.0f;3.0f|])
                                g.DrawPath(edge,shape)
                            let mutable x = box.X+Dpi.scale 8
                            if not (isNull chip.Icon) then
                                let side = Dpi.scale 16
                                g.InterpolationMode <- InterpolationMode.HighQualityBicubic
                                let target = Rectangle(x,box.Y+(box.Height-side)/2,side,side)
                                if item.ChipsDimmed then
                                    // Grey and faded, as the rest of a turned-off row.
                                    let l r gr b = [|r;gr;b;0.0f;0.0f|]
                                    let matrix = Imaging.ColorMatrix([| l 0.3f 0.3f 0.3f; l 0.59f 0.59f 0.59f; l 0.11f 0.11f 0.11f
                                                                        [|0.0f;0.0f;0.0f;0.45f;0.0f|]; [|0.0f;0.0f;0.0f;0.0f;1.0f|] |])
                                    use attributes = new Imaging.ImageAttributes()
                                    attributes.SetColorMatrix(matrix)
                                    g.DrawImage(chip.Icon,target,0,0,chip.Icon.Width,chip.Icon.Height,GraphicsUnit.Pixel,attributes)
                                else g.DrawImage(chip.Icon,target)
                                x <- x+side+Dpi.scale 5
                            let menuBox = this.chipMenuBox(item,box,closeBox)
                            let textRight =
                                match menuBox,closeBox with
                                | Some(arrow:Rectangle),_ -> arrow.X-Dpi.scale 2
                                | None,Some(close:Rectangle) -> close.X-Dpi.scale 4
                                | None,None -> box.Right-Dpi.scale 8
                            let chipText =
                                if SystemInformation.HighContrast then (if item.ChipsDimmed || chip.Faded then SystemColors.GrayText else SystemColors.WindowText)
                                elif item.ChipsDimmed || chip.Faded then p.muted else p.text
                            if item.ChipDetails && chip.Note<>"" then
                                // The note under the text, in small muted type.
                                let line,small = this.Font.Height,this.detailFont.Height
                                let top = box.Y+(box.Height-line-small)/2
                                TextRenderer.DrawText(g,chip.Text,this.Font,Rectangle(x,top,max 1 (textRight-x),line),chipText,flags)
                                let noteColor = if SystemInformation.HighContrast then chipText elif item.ChipsDimmed || chip.Faded then p.muted else p.muted
                                TextRenderer.DrawText(g,chip.Note,this.detailFont,Rectangle(x,top+line,max 1 (textRight-x),small),noteColor,flags)
                            else
                                TextRenderer.DrawText(g,chip.Text,this.Font,Rectangle(x,box.Y,max 1 (textRight-x),box.Height),chipText,flags)
                            // The arrow that says the chip is a menu, a chevron as the drop-downs
                            // draw theirs.
                            menuBox |> Option.iter(fun arrow ->
                                let color = if pointedMenu then chipText else p.muted
                                let cx,cy = float32 arrow.X+float32 arrow.Width/2.0f,float32 arrow.Y+float32 arrow.Height/2.0f
                                let em = float32(Dpi.scale 10)
                                if not (UiFace.glyph g 0xE70D (RectangleF(cx-em/2.0f,cy-em/2.0f,em,em)) color) then
                                    let s = float32(Dpi.scale 3)
                                    use pen = new Pen(color,1.3f)
                                    g.DrawLines(pen,[|PointF(cx-s,cy-s/2.0f);PointF(cx,cy+s/2.0f);PointF(cx+s,cy-s/2.0f)|]))
                            closeBox |> Option.iter(fun close ->
                                let pointed = hoveredChip |> Option.exists(fun (row,i) -> Object.ReferenceEquals(row,item) && i=chipIndex)
                                if pointed then
                                    use dot = new SolidBrush(if SystemInformation.HighContrast then SystemColors.Highlight else Color.FromArgb(46,p.text))
                                    g.FillEllipse(dot,Rectangle.Inflate(close,Dpi.scale 2,Dpi.scale 2))
                                use pen = new Pen((if pointed then chipText else p.muted),1.3f)
                                let inset = float32(Dpi.scale 4)
                                g.DrawLine(pen,float32 close.X+inset,float32 close.Y+inset,float32 close.Right-inset,float32 close.Bottom-inset)
                                g.DrawLine(pen,float32 close.Right-inset,float32 close.Y+inset,float32 close.X+inset,float32 close.Bottom-inset))
                        add |> Option.iter(fun box ->
                            let pointed = Object.ReferenceEquals(item,hoveredChipAdd)
                            use shape = SettingsShapes.rounded (RectangleF(float32 box.X,float32 box.Y,float32 box.Width,float32 box.Height)) (SettingsShapes.controlRadius())
                            if pointed then
                                use fill = new SolidBrush(if SystemInformation.HighContrast then SystemColors.Highlight else Color.FromArgb(46,p.text))
                                g.FillPath(fill,shape)
                            else
                                SettingsShapes.drawAddOutline g shape p
                            let side = Dpi.scale 14
                            let color = if pointed && SystemInformation.HighContrast then SystemColors.HighlightText elif pointed then text else p.muted
                            SettingsTreeList.drawGlyph(g,AddGlyph,Rectangle(box.X+(box.Width-side)/2,box.Y+(box.Height-side)/2,side,side),color))
                | ActionColumn ->
                    let buttons = this.actionButtons(item,top)
                    // Over the row's own text, the buttons stand on the row's colour, the text fading
                    // out into it before them rather than cut off under them.
                    if columns.[column].Overlay && not buttons.IsEmpty then
                        let first,last = List.head buttons,List.last buttons
                        let back = if isSelected || Object.ReferenceEquals(item,hovered) then this.highlight(isSelected,p) else this.BackColor
                        let fade = Dpi.scale 12
                        let solid = Rectangle(first.X-Dpi.scale 2,row.Y,last.Right-first.X+Dpi.scale 2,row.Height)
                        let ramp = Rectangle(solid.X-fade,row.Y,fade+1,row.Height)
                        use cover = new SolidBrush(back)
                        use blend = new LinearGradientBrush(ramp,Color.FromArgb(0,back),back,LinearGradientMode.Horizontal)
                        g.FillRectangle(blend,Rectangle(ramp.X,ramp.Y,fade,ramp.Height))
                        g.FillRectangle(cover,solid)
                    buttons |> List.iteri(fun index (button:Rectangle) ->
                        let pointed = Object.ReferenceEquals(item,hovered) && index=hoveredAction
                        let highContrast = SystemInformation.HighContrast
                        // A shade of the text over the row's own highlight, so it shows on either.
                        if pointed then
                            use shape = SettingsShapes.rounded (RectangleF(float32 button.X,float32 button.Y,float32 button.Width,float32 button.Height)) (float32(Dpi.scale 4))
                            use fill = new SolidBrush(if highContrast then SystemColors.Highlight else Color.FromArgb(36,p.text))
                            g.FillPath(fill,shape)
                        let glyph = (this.actions item).[index]
                        let color = if pointed && highContrast then SystemColors.HighlightText elif pointed || highContrast then text else p.muted
                        let side = Dpi.scale (defaultArg this.ActionIconSize this.IconSize)
                        SettingsTreeList.drawGlyph(g,glyph,Rectangle(button.X+(button.Width-side)/2,button.Y+(button.Height-side)/2,side,side),color))
                | TextColumn ->
                    // The row's switch, if any, takes the right end of the last column; the text
                    // sits before it.
                    let switchWidth,switchHeight = Dpi.scale 40,Dpi.scale 20
                    let arrowWidth = Dpi.scale 10
                    let reserve =
                        if column<>columns.Length-1 then 0
                        elif item.Switch.IsSome then switchWidth+Dpi.scale 8
                        // The value close to its arrow, as a drop-down's text sits by its own.
                        elif item.Dropdown then arrowWidth+Dpi.scale 4
                        else 0
                    let half = Dpi.scale (this.CellGap/2)
                    let right = cell.Right - (if columns.[column].RightAligned then Dpi.scale columns.[column].RightPadding else half)
                    let swatch = column=lastTextColumn && item.ValueSwatch.IsSome
                    let left = cell.X+half+(if swatch && not columns.[column].RightAligned then Dpi.scale 20 else 0)
                    let bounds = Rectangle(left,top,max 1 (right-left-reserve),rowHeight)
                    let font =
                        if column=columns.Length-1 && item.SmallValue then SettingsUi.font (SettingsUi.smallTextFamily this.Font.FontFamily.Name) (this.Font.SizeInPoints*0.86f) FontStyle.Regular
                        else this.Font
                    // Move text and its match highlights together, preserving ellipsis clipping. Text
                    // at the right ends where a switch does: the padding DrawText leaves after the
                    // last letter goes past the edge rather than before it.
                    let bounds =
                        if columns.[column].RightAligned then
                            let measure extra = TextRenderer.MeasureText(g,item.value column,font,Size(Int32.MaxValue,rowHeight),flags ||| extra).Width
                            let padded = measure TextFormatFlags.Default
                            let trailing = max 0 ((padded-measure TextFormatFlags.NoPadding)/2)
                            let width = min (bounds.Width+trailing) padded
                            Rectangle(bounds.Right+trailing-width,bounds.Y,width,bounds.Height)
                        else bounds
                    let color = if isSelected then text else p.muted
                    if columns.[column].RightAligned && item.value column="✓" then
                        // Keep the palette tick legible even with a thin fallback font.
                        let scale = float32 (Dpi.currentFactor())
                        let x,y = float32 right - 5.5f*scale, float32 top + float32 rowHeight / 2.0f
                        let ink = if SystemInformation.HighContrast || item.Dimmed then text else p.accentText
                        use pen = new Pen(ink,1.8f*scale,StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
                        g.DrawLines(pen,[|PointF(x-4.0f*scale,y); PointF(x-1.0f*scale,y+3.5f*scale); PointF(x+4.5f*scale,y-4.0f*scale)|])
                    else
                        SettingsTreeList.drawMarked(g,item.value column,item.highlights column,bounds,flags,font,color,p)
                    // The colour's dot before its code, with a faint rim, as the settings pages' colour box draws it.
                    if swatch then
                        let side = Dpi.scale 16
                        let dot = Rectangle(bounds.Left-side-Dpi.scale 4,top+(rowHeight-side)/2,side,side)
                        use fill = new SolidBrush(item.ValueSwatch.Value)
                        g.FillEllipse(fill,dot)
                        use rim = new Pen(Color.FromArgb(65,p.text))
                        g.DrawEllipse(rim,dot)
                    if reserve>0 && item.Switch.IsSome then
                        SettingsTreeList.drawSwitch(g,Rectangle(right-switchWidth,top+(rowHeight-switchHeight)/2,switchWidth,switchHeight),item.Switch.Value,p)
                    elif reserve>0 then
                        // A chevron as the settings pages' drop-downs draw theirs.
                        let cx,cy = float32(right-arrowWidth/2),float32(top+rowHeight/2)
                        let s = float32(Dpi.scale 4)
                        let color = if isSelected && SystemInformation.HighContrast then SystemColors.HighlightText else p.muted
                        let em = float32(Dpi.scale 12)
                        if not (UiFace.glyph g 0xE70D (RectangleF(cx-em/2.0f,cy-em/2.0f,em,em)) color) then
                            use pen = new Pen(color,1.5f)
                            g.DrawLines(pen,[|PointF(cx-s,cy-s/2.0f);PointF(cx,cy+s/2.0f);PointF(cx+s,cy-s/2.0f)|])
                | CheckColumn | SelectionMarkColumn ->
                    let indicator = kind=SelectionMarkColumn
                    match (if indicator then Some true else item.check column) with
                    | Some isChecked ->
                        let box = this.checkBounds(cell,top)
                        let box = if indicator then Rectangle(cell.Right-Dpi.scale 10-box.Width,box.Y,box.Width,box.Height) else box
                        let r = RectangleF(float32 box.X+0.5f,float32 box.Y+0.5f,float32 box.Width-1.0f,float32 box.Height-1.0f)
                        use shape = SettingsShapes.rounded r (float32(Dpi.scale 4))
                        let enabled = item.checkEnabled column
                        if item.mixed column then
                            use fill = new SolidBrush(if enabled then p.accent else Color.FromArgb(90,p.muted))
                            g.FillPath(fill,shape)
                            let ink = if enabled then p.onAccent else Color.White
                            if not (UiFace.glyph g 0xE738 (RectangleF.Inflate(r,-r.Width*0.15f,-r.Height*0.15f)) ink) then
                                use mark = new Pen(ink,1.8f)
                                g.DrawLine(mark,r.X+r.Width*0.28f,r.Y+r.Height*0.5f,r.X+r.Width*0.72f,r.Y+r.Height*0.5f)
                        elif isChecked then
                            use fill = new SolidBrush(if enabled then p.accent else Color.FromArgb(90,p.muted))
                            g.FillPath(fill,shape)
                            let ink = if enabled then p.onAccent else Color.White
                            // WinUI's tick, a little inside the box as a CheckBox has it.
                            if not (UiFace.glyph g 0xE73E (RectangleF.Inflate(r,-r.Width*0.15f,-r.Height*0.15f)) ink) then
                                use mark = new Pen(ink,1.8f)
                                g.DrawLines(mark,[|PointF(r.X+r.Width*0.25f,r.Y+r.Height*0.52f);PointF(r.X+r.Width*0.43f,r.Y+r.Height*0.70f)
                                                   PointF(r.X+r.Width*0.76f,r.Y+r.Height*0.32f)|])
                        else
                            use border = new Pen((if enabled then p.muted else Color.FromArgb(90,p.muted)),1.3f)
                            g.DrawPath(border,shape)
                    | _ -> ()
        if rows.Length=0 && this.EmptyText<>"" then
            TextRenderer.DrawText(g,this.EmptyText,this.Font,
                                  Rectangle(Dpi.scale 14,this.headerHeight,max 1 (this.contentWidth-Dpi.scale 28),this.viewport),
                                  p.muted,flags ||| TextFormatFlags.HorizontalCenter)
        g.ResetClip()
        if this.ShowHeader then
            use line = new Pen(p.border)
            g.DrawLine(line,0,this.headerHeight-1,this.contentWidth,this.headerHeight-1)
            for column in 0..columns.Length-1 do
                let cell = bounds.[column]
                let align = if columns.[column].Kind=CheckColumn then TextFormatFlags.HorizontalCenter else TextFormatFlags.Left
                let left = if column=0 then Dpi.scale 10 else 0
                TextRenderer.DrawText(g,columns.[column].Header,this.Font,
                                      Rectangle(cell.X+left+(if columns.[column].Kind=CheckColumn then 0 else Dpi.scale 8),0,
                                                max 1 (cell.Width-left-Dpi.scale 8),this.headerHeight),p.muted,flags ||| align)
        // Only for the keyboard: after a row under the pointer is deleted the list keeps the focus,
        // and a box round the first row would look like something left behind.
        if this.Focused && this.ShowFocusCues && isNull selected && rows.Length>0 then
            SettingsShapes.drawFocusRing g (RectangleF(0.0f,float32 this.headerHeight,float32 this.contentWidth,float32 rowHeight)) (SettingsShapes.controlRadius()) p

        // Draw the moving card last, above the rows, with its destination beside the group's cards.
        match chipPress with
        | Some(source,index,start) when chipDragging && index<source.Chips.Length ->
            let chip = source.Chips.[index]
            let cardWidth = chipOrigin.Width
            let cardHeight = chipOrigin.Height
            let rounded (box:Rectangle) =
                SettingsShapes.rounded (RectangleF(float32 box.X,float32 box.Y,float32 box.Width,float32 box.Height)) (SettingsShapes.controlRadius())
            this.ChipMenuBounds(source,index) |> Option.iter(fun box ->
                use shape = rounded box
                use veil = new SolidBrush(Color.FromArgb(170,this.BackColor))
                g.FillPath(veil,shape))
            if not(isNull chipTarget) then
                this.indexOf chipTarget |> Option.iter(fun row ->
                    this.chipLayout(chipTarget,snd rows.[row],this.rowTop row) |> ignore
                    use shape = rounded chipSlot
                    use fill = new SolidBrush(Color.FromArgb(35,p.accent))
                    use edge = new Pen(p.accent,DashStyle=DashStyle.Dash)
                    g.FillPath(fill,shape)
                    g.DrawPath(edge,shape))
            let box = Rectangle(chipPointer.X-(start.X-chipOrigin.X),
                                chipPointer.Y-(start.Y-chipOrigin.Y),cardWidth,cardHeight)
            use shape = rounded box
            use fill = new SolidBrush(this.BackColor)
            use tint = new SolidBrush(Color.FromArgb(45,p.accent))
            use edge = new Pen(p.accent)
            g.FillPath(fill,shape)
            g.FillPath(tint,shape)
            g.DrawPath(edge,shape)
            let iconSize = Dpi.scale 16
            let left = box.X+Dpi.scale 8
            if not(isNull chip.Icon) then g.DrawImage(chip.Icon,Rectangle(left,box.Y+(box.Height-iconSize)/2,iconSize,iconSize))
            let textLeft = left+iconSize+Dpi.scale 5
            let title = Rectangle(textLeft,box.Y,box.Right-textLeft-Dpi.scale 6,(if chip.Note="" then box.Height else box.Height/2))
            TextRenderer.DrawText(g,chip.Text,this.Font,title,p.text,flags)
            if chip.Note<>"" then
                TextRenderer.DrawText(g,chip.Note,this.Font,Rectangle(title.X,title.Bottom,title.Width,box.Height-title.Height),p.muted,flags)
        | _ -> ()
