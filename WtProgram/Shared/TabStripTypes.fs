namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging

type StackStyle = FollowStackSetting | StackDropdown | StackAccordion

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

type TabStripPlacment = {
    showInside: bool
    bounds: Rect
    }

and TabPart =
    | TabBackground
    | TabIcon
    | TabStack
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
    inheritWidth: bool
    inheritIcons: bool
    inheritDock: bool
    inheritAlignment: bool
    columnWidth: int
    normalAlignment: TabAlignment
    insideAlignment: TabAlignment
    iconOnly: bool
    transparentMode: bool
    keepWindowSizes: bool
    /// Where a row of tabs was dragged to, as a share of the width left beside it, in place of
    /// its alignment. For a column it measures the room down the side.
    position: float option }

type TabDragInfo = {
    sourceInFront: bool
    tab: Tab
    tabOffset: Pt
    tabSize: Sz
    /// Logical geometry survives a move to a monitor with another scale.
    layout: GroupTabLayout
    } with
    /// Keep the grabbed point proportional when entering a differently sized tab or DPI.
    member this.offsetIn(size:Sz) =
        let fit offset source target =
            int(Math.Round(float(between (0,max 1 source) offset)*float target/float(max 1 source)))
        Pt(fit this.tabOffset.x this.tabSize.width size.width,fit this.tabOffset.y this.tabSize.height size.height)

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
    /// Return the tab origin with the image so adding the thumbnail never moves the grip.
    let withPreview dock cornerRadius (limit:Sz) (tab:Img) (preview:Img) =
        let vertical = dock=TabDockLeft || dock=TabDockRight
        let width = if vertical then limit.width else max tab.width limit.width
        let ratio = min (float width / float preview.width) (float limit.height / float preview.height)
        let w,h = max 1 (int(float preview.width*ratio)),max 1 (int(float preview.height*ratio))
        let size = if vertical then Sz(tab.width+w,max tab.height h) else Sz(width,tab.height+h)
        let tabX,tabY = (size.width-tab.width)/2,(size.height-tab.height)/2
        let x,y = (size.width-w)/2,(size.height-h)/2
        let at,bounds =
            match dock with
            | TabDockLeft -> Pt(0,tabY),Rectangle(tab.width,y,w,h)
            | TabDockRight -> Pt(w,tabY),Rectangle(0,y,w,h)
            | TabDockTop -> Pt(tabX,0),Rectangle(x,tab.height,w,h)
            | TabDockBottom -> Pt(tabX,h),Rectangle(x,0,w,h)
        let image = Img(size)
        try
            use g = image.graphics
            g.DrawImageUnscaled(tab.bitmap,at.x,at.y)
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
            image,at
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
