namespace Bemo
open System
open System.Drawing

type WindowDecorator = {
    windowBounds: Rect
    monitorBounds: List2<Rect>
    decoratorHeight : int
    decoratorHeightOffset : int
    decoratorIndentFlipped : int
    decoratorIndentNormal : int
    } with


    member private this.outsideBounds =
        let rect = this.windowBounds
        let indent = this.decoratorIndentNormal
        Rect(
            Pt(rect.x + indent, rect.y - this.decoratorHeight + this.decoratorHeightOffset),
            Sz(rect.width - 2 * indent, this.decoratorHeight)
        )

    /// Over the title bar only the right side, where the caption buttons are, needs the wide indent;
    /// left-aligned tabs then start at the same margin as above the window.
    member this.insideBounds =
        let rect = this.windowBounds
        let left,right = this.decoratorIndentNormal,this.decoratorIndentFlipped
        Rect(
            Pt(rect.x + left, rect.y - 1), // offset by one so it covers edge case #741
            Sz(rect.width - left - right, this.decoratorHeight)
        )

    member this.shouldShowInside = 
        let inside,outside = this.insideBounds,this.outsideBounds
        let heightOn (area:Rect) (row:Rect) =
            // CreateRectRgn also normalizes reversed edges on very narrow windows.
            if max area.left (min row.left row.right) >= min area.right (max row.left row.right) then 0
            else max 0 (min area.bottom row.bottom - max area.top row.top)
        this.monitorBounds.any(fun area -> heightOn area inside > heightOn area outside)

    /// A row wide enough to reach both upper corners sits on the straight part of the frame.
    member this.topPlacement(contentWidth:int, ?keepInside:bool) : TabStripPlacment =
        // Move inside immediately, but wait for spare room before moving back out.
        let hold = defaultArg keepInside false &&
                   { this with windowBounds=this.windowBounds.move(0,-Dpi.scale 8) }.shouldShowInside
        if this.shouldShowInside || hold then { showInside=true; bounds=this.insideBounds }
        else
            let width = this.windowBounds.width
            let corner = min (Dpi.scale 8) (max 0 ((width-1)/2))
            let bounds =
                if this.decoratorIndentNormal < corner && contentWidth > width-2*corner then
                    { this with decoratorIndentNormal=corner }.outsideBounds
                else this.outsideBounds
            { showInside=false; bounds=bounds }

    member private this.outsideBoundsBottom =
        let rect = this.windowBounds
        let indent = this.decoratorIndentNormal
        Rect(
            Pt(rect.x + indent, rect.y + rect.height - this.decoratorHeightOffset),
            Sz(rect.width - 2 * indent, this.decoratorHeight)
        )

    /// Over the window's lower edge. Its tabs reach the row's last row, which therefore lies on the
    /// window's last row: the title-bar row above can hang a blank row over the edge, this one cannot.
    member private this.insideBoundsBottomOn(limitBottom:int option) =
        let rect = this.windowBounds
        let indent = this.decoratorIndentNormal
        let bottom = match limitBottom with Some edge -> min rect.bottom edge | None -> rect.bottom
        let y = max rect.top (bottom - this.decoratorHeight)
        Rect(
            Pt(rect.x + indent, y),
            Sz(rect.width - 2 * indent, this.decoratorHeight)
        )

    member private this.insideBoundsBottom = this.insideBoundsBottomOn None

    member private this.ownerArea =
        let source = this.windowBounds
        let overlap (area:Rect) =
            let shared = source.intersection area
            int64 shared.width * int64 shared.height
        let touching = this.monitorBounds.list |> List.filter(fun area -> overlap area > 0L)
        match touching with
        | [] -> None
        | _ -> Some(List.maxBy overlap touching)

    member private this.shouldShowInsideBottom =
        let inside,outside = this.insideBoundsBottom,this.outsideBoundsBottom
        let heightOn (area:Rect) (row:Rect) =
            if max area.left (min row.left row.right) >= min area.right (max row.left row.right) then 0
            else max 0 (min area.bottom row.bottom - max area.top row.top)
        match this.ownerArea with
        | Some area -> outside.bottom > area.bottom || heightOn area inside > heightOn area outside
        | None -> this.monitorBounds.any(fun area -> heightOn area inside > heightOn area outside)

    /// A row at the bottom of the window, mirroring topPlacement logic.
    member this.bottomPlacement(contentWidth:int, ?keepInside:bool) : TabStripPlacment =
        let hold = defaultArg keepInside false &&
                   { this with windowBounds=this.windowBounds.move(0,Dpi.scale 8) }.shouldShowInsideBottom
        if this.shouldShowInsideBottom || hold then
            let limit = this.ownerArea |> Option.map(fun area -> area.bottom)
            { showInside=true; bounds=this.insideBoundsBottomOn limit }
        else
            let width = this.windowBounds.width
            let corner = min (Dpi.scale 8) (max 0 ((width-1)/2))
            let bounds =
                if this.decoratorIndentNormal < corner && contentWidth > width-2*corner then
                    { this with decoratorIndentNormal=corner }.outsideBoundsBottom
                else this.outsideBoundsBottom
            { showInside=false; bounds=bounds }

    /// Prefer the chosen outside edge; an inset overlay keeps snapped windows reachable.
    /// `position`: where the column was dragged to, as a share of the height left beside it,
    /// in place of the alignment.
    member this.sidePlacement(dock:TabDock,width:int,?contentHeight:int,?alignment:TabAlignment,?maximized:bool,?position:float) : TabStripPlacment =
        fst (this.sideFit(dock,width,contentHeight,alignment,maximized,position))

    /// A column opened to `width`, the way its edge resizes it: over the window for a column
    /// inside it, outward for one beside it. It stays on the monitor it is on, so the pointer that
    /// opened it stays over it; a column on no monitor is not moved onto one.
    member this.widenSide(dock:TabDock,placed:TabStripPlacment,width:int) : TabStripPlacment =
        let bounds = placed.bounds
        let overlap (area:Rect) =
            let shared = bounds.intersection area
            int64 shared.width*int64 shared.height
        let area =
            match this.monitorBounds.list |> List.filter(fun area -> overlap area>0L) with
            | [] -> None
            | areas -> Some(areas |> List.maxBy overlap)
        let width = max bounds.width (match area with Some area -> min width area.width | None -> width)
        let growsRight = (dock=TabDockRight) <> placed.showInside
        let x = if growsRight then bounds.x else bounds.right-width
        let x = match area with Some area -> max area.left (min x (area.right-width)) | None -> x
        { placed with bounds=Rect(Pt(x,bounds.y),Sz(width,bounds.height)) }

    /// The top of the room the column has along the side, and how far it can move down it.
    member this.sideSpan(dock:TabDock,width:int,?contentHeight:int,?alignment:TabAlignment,?maximized:bool,?position:float) : int*int =
        snd (this.sideFit(dock,width,contentHeight,alignment,maximized,position))

    member private this.sideFit(dock:TabDock,width:int,contentHeight:int option,alignment:TabAlignment option,maximized:bool option,position:float option) =
        let source = this.windowBounds
        let left = dock=TabDockLeft
        let heightIn (area:Rect) = min area.height (max 1 (defaultArg contentHeight area.height))
        let fit (area:Rect) =
            let height = heightIn area
            let spare = area.height-height
            let offset =
                match position with
                | Some fraction -> int(Math.Round(float spare*max 0.0 (min 1.0 fraction)))
                | None -> match defaultArg alignment TabCenter with TabLeft -> 0 | TabRight -> spare | TabCenter -> spare/2
            Rect(Pt(area.x,area.y+offset),Sz(area.width,height))
        // Stay on the owner's monitor even when a neighboring screen has outside space.
        let ownerArea =
            match this.monitorBounds.list with
            | [] -> source
            | areas -> areas |> List.maxBy(fun area ->
                let overlap = source.intersection area
                int64 overlap.width*int64 overlap.height)
        // The top strip's one-pixel offset must not leave a gap at a maximized side edge.
        let rect = if defaultArg maximized false then ownerArea else source
        let width = min width (max 1 rect.width)
        // Cover the visible frame's antialiased border instead of stopping just before it.
        let seam = min width (Dpi.scale 1)
        let outsideArea = Rect(Pt((if left then rect.left-width+seam else rect.right-seam),rect.top),Sz(width,rect.height))
        let outside = fit outsideArea
        let fits = ownerArea.completlyContains outside
        // Maximized HWND bounds include an invisible frame beyond the screen edge.
        let overlap = rect.intersection ownerArea
        let visible = if overlap.size.isEmptyArea then rect else overlap
        let inset = min visible.height (Dpi.scale 32)
        let insideWidth = min width (max 1 visible.width)
        let insideArea = Rect(Pt((if left then visible.left else visible.right-insideWidth),visible.top+inset),
                              Sz(insideWidth,max 1 (visible.height-inset)))
        let inside = fit insideArea
        let area = if fits then outsideArea else insideArea
        { showInside=not fits; bounds=if fits then outside else inside }, (area.y, area.height-heightIn area)

    member this.bounds : Rect =
        if this.shouldShowInside then this.insideBounds else this.outsideBounds
    

