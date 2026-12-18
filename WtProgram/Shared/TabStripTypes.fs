namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging

type Tab = Tab of IntPtr

and TabInfo = {
    text: string
    iconSmall: Icon
    iconBig: Icon
    preview: unit -> Img
    cachedPreview: float * (unit -> unit) -> Img
    isRenamed: bool
    /// The splits above this tab's pane, root first, with the side taken at each: the button on
    /// the seam between two pane tabs shows the split that parts them; the text itself stays clean.
    splitOwner: System.IntPtr
    splitTrail: (SplitAxis * Side) list option
    /// Kept at the front of the strip, with a pin where its close button would be.
    isPinned: bool
}

and TabDragInfo = {
    sourceInFront: bool
    tab: Tab
    tabOffset: Pt
    tabSize: Sz
    tabInfo: TabInfo
    /// Where the tab sits over the window in the drag image, as the strip's alignment would
    /// put a lone tab; the dropped window lands so that the tab stays under the pointer.
    tabShift: int
    /// The strip's alignment, which places a lone tab again over whatever width the window lands at.
    tabAlignment: TabAlignment
    /// From a column at the side: the column the dropped window has its tab in, beside it.
    column: DragColumn option
    /// From a row under the window: the dropped window lands above its tab, as its row lies under it.
    below: bool
    } with
    /// Where a lone tab sits over a window of this width.
    member this.shiftFor(windowWidth:int) =
        match this.tabAlignment with
        | TabCenter -> max 0 ((windowWidth-this.tabSize.width)/2)
        | TabRight -> max 0 (windowWidth-this.tabSize.width-60)
        | TabLeft -> 0
    /// Keep the grabbed point proportional when entering a differently sized tab or DPI.
    member this.offsetIn(size:Sz) =
        let fit offset source target =
            int(Math.Round(float(between (0,max 1 source) offset)*float target/float(max 1 source)))
        Pt(fit this.tabOffset.x this.tabSize.width size.width,fit this.tabOffset.y this.tabSize.height size.height)

/// A column of tabs holding one tab, beside the window it lands with, as a group with its tabs
/// at the side puts it outside the window's edge.
and DragColumn = {
    dock: TabDock
    width: int
    height: int
    /// Top, centre or bottom of the window's side.
    alignment: TabAlignment
    /// How far the column runs over the window's frame, so that no seam shows.
    seam: int
    /// Where the tab sits in the column.
    tabInColumn: Pt
    } with
    /// The column's top-left from the window's, for a window of this size.
    member this.columnAt(window:Sz) =
        let spare = max 0 (window.height-this.height)
        let y = match this.alignment with TabLeft -> 0 | TabRight -> spare | TabCenter -> spare/2
        Pt((if this.dock=TabDockLeft then this.seam-this.width else window.width-this.seam),y)
    /// The tab's top-left from the window's.
    member this.tabAt(window:Sz) = this.columnAt(window).add(this.tabInColumn)

and TabStripPlacment = {
    showInside: bool
    bounds: Rect
    }

and TabPart =
    | TabBackground
    | TabIcon
    | TabClose
    /// The button where the two tabs of a split view meet.
    | TabSplit
    | TabNew
    member this.isAddButton = this=TabNew

and TabDirection =
    | TabUp
    | TabDown

and TabAlignment =
    | TabLeft
    | TabCenter
    | TabRight

and TabDock =
    | TabDockTop
    | TabDockBottom
    | TabDockLeft
    | TabDockRight

/// A yes or no kept on a window itself, under a name: it goes with the window, and outlasts
/// WindowTabs starting again.
module WindowFlag =
    let get (key:string) hwnd = WinUserApi.GetProp(hwnd,key)<>IntPtr.Zero
    let set (key:string) hwnd value =
        if value then WinUserApi.SetProp(hwnd,key,IntPtr(1)) |> ignore
        else WinUserApi.RemoveProp(hwnd,key) |> ignore

/// A restored ungrouped window stays out of discovery until explicitly added to a group.
module WorkspaceUngrouped =
    let private key = "WindowTabs.WorkspaceUngrouped"
    let contains hwnd = WindowFlag.get key hwnd
    let mark hwnd =
        if not (WinUserApi.SetProp(hwnd,key,IntPtr(1))) then raise (System.ComponentModel.Win32Exception())
    let clear hwnd = WindowFlag.set key hwnd false

/// Pinned tabs, kept on the window itself as its tab layout is: one stays pinned in whatever
/// group its window moves to, and once WindowTabs starts again; it goes with the window.
module PinnedTabs =
    let private key = "WindowTabs.Pinned.v1"
    let contains hwnd = WindowFlag.get key hwnd
    let set hwnd value = WindowFlag.set key hwnd value
    /// The pinned ones first, each part in the order it had.
    let ordered (isPinned:'a -> bool) (items:'a list) = List.filter isPinned items @ List.filter (isPinned >> not) items

/// Palette choices follow the theme. Custom colours keep their RGB value.
type TabColorChoice =
    | PaletteColor of int
    | CustomColor of Color

type GroupBorderStyle = {
    /// None follows the global switch even when the group has custom colors or dimensions.
    visibility:bool option
    width:int
    /// -1 follows the window, zero forces square corners.
    radius:int
    color:TabColorChoice option
    activeOnly:bool
    includeTabs:bool
    opacity:int } with
    static member Default = {visibility=None;width=2;radius= -1;color=None;includeTabs=false;activeOnly=false;opacity=100}
    member this.enabledFor globalSwitch = defaultArg this.visibility globalSwitch && this.width>0
    member this.withVisibility enabled =
        {this with visibility=Some enabled
                   width=if enabled && this.width=0 then GroupBorderStyle.Default.width else this.width}
    member this.valid =
        this.width>=0 && this.width<=24 && this.radius>= -1 && this.radius<=64 &&
        this.opacity>=1 && this.opacity<=100

/// Workspace widths stay in logical pixels across monitor DPI changes.
type GroupTabLayout = {
    border: GroupBorderStyle option
    dock: TabDock
    columnWidth: int
    normalAlignment: TabAlignment
    insideAlignment: TabAlignment
    iconOnly: bool
    transparentMode: bool
    keepWindowSizes: bool
    /// Where a row of tabs was dragged to, as a share of the width left beside it, in place of
    /// its alignment; none for a column.
    position: float option }

/// How the tabs are drawn. Joined: one bar, the active tab told apart by its fill. Folder: the
/// active tab rises out of the bar like the tab of a paper folder, with curved feet into its
/// neighbours. Floating: the active and hovered tabs are rounded shapes set into the bar.
and TabStyle =
    | JoinedTabs
    | FolderTabs
    | FloatingTabs

and TabAppearanceInfo = {
    tabStyle: TabStyle
    tabHeight: int
    tabMaxWidth: int
    tabOverlap: int
    tabTextColor : Color
    tabNormalBgColor: Color
    tabHighlightBgColor: Color
    tabActiveBgColor: Color
    tabFlashBgColor: Color
    tabBorderColor: Color
    tabHeightOffset : int
    tabIndentFlipped : int
    tabIndentNormal : int
    }

/// Pack only the carried tabs, wrapping at the screen edge. The pointer keeps its
/// place within the grabbed tab even when earlier tabs join it in the picture.
module DragTabs =
    /// Where the grabbed tab lies in its picture: over the window preview, or under it for a row
    /// that is under its window, so the window is drawn on the side it will land.
    let tabAt below (tab:Img) (picture:Img) =
        Pt((picture.width-tab.width)/2,if below then picture.height-tab.height else 0)

    /// Centre the grabbed tab over its window preview, or under it for a row under its window.
    let withPreview below cornerRadius (limit:Sz) (tab:Img) (preview:Img) =
        let width = max tab.width limit.width
        let ratio = min (float width / float preview.width) (float limit.height / float preview.height)
        let w,h = max 1 (int(float preview.width*ratio)),max 1 (int(float preview.height*ratio))
        let image = Img(Sz(width,tab.height+h))
        try
            use g = image.graphics
            let at = tabAt below tab image
            g.DrawImageUnscaled(tab.bitmap,at.x,at.y)
            let bounds = Rectangle((width-w)/2,(if below then 0 else tab.height),w,h)
            use scaled = new Bitmap(w,h)
            do
                use previewGraphics = Graphics.FromImage(scaled)
                // Keep the resampler from mixing transparent pixels into the thumbnail's edges.
                use edges = new ImageAttributes()
                edges.SetWrapMode(WrapMode.TileFlipXY)
                previewGraphics.DrawImage(preview.bitmap,Rectangle(0,0,w,h),0,0,preview.width,preview.height,GraphicsUnit.Pixel,edges)
            use brush = new TextureBrush(scaled,WrapMode.TileFlipXY)
            brush.TranslateTransform(float32 bounds.X,float32 bounds.Y)
            use outline = DrawingPaths.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 w,float32 h)) cornerRadius
            g.SmoothingMode <- SmoothingMode.AntiAlias
            g.PixelOffsetMode <- PixelOffsetMode.Half
            g.FillPath(brush,outline)
            image
        with _ ->
            image.bitmap.Dispose()
            reraise()

    let layout vertical limit tabs =
        let mutable along,cross,depth = 0,0,0
        let placed = tabs |> List.map(fun (tab,size:Sz) ->
            let step,extent = if vertical then size.height,size.width else size.width,size.height
            if along>0 && along+step>limit then
                cross <- cross+depth
                along <- 0
                depth <- 0
            let pt = if vertical then Pt(cross,along) else Pt(along,cross)
            along <- along+step
            depth <- max depth extent
            tab,Rect(pt,size))
        let size = Sz(placed |> List.map(fun (_,r) -> r.right) |> List.max,placed |> List.map(fun (_,r) -> r.bottom) |> List.max)
        placed,size

    let render (draw:'a -> Bitmap) (placed:('a * Rect) list,size:Sz) =
        let image = Img(size)
        try
            use g = image.graphics
            for tab,r in placed do
                use bitmap = draw tab
                g.DrawImageUnscaled(bitmap,r.location.Point)
            image
        with _ ->
            image.bitmap.Dispose()
            reraise()
