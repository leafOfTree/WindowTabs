namespace Bemo

open System
open System.Drawing
open System.IO
open System.Windows.Forms

/// Both tab icons and backgrounds keep the selection in original source pixels.
type ImageCropControl(showIcon:bool) as this =
    inherit Control()
    let px = Dpi.scale
    let mutable source:(MemoryStream*Bitmap) option = None
    let mutable preview:Bitmap option = None
    let mutable selection = Rectangle.Empty
    let mutable aspect = 1.0
    let changed = Event<unit>()
    let mutable drag:(Point*Rectangle*int*int) option = None
    let mutable pan:(Point*Point) option = None
    let mutable magnification = 1.0
    let mutable focusX,focusY = 0.5,0.5
    let zoomChanged = Event<unit>()
    let maxZoom = 64.0
    let caption = tr Strings.TabMenu.cropImage
    let toggle = new SettingsToggle(Name="website-crop-toggle",AccessibleName=caption,Checked=true)
    let title = new Label(Text=caption,AutoSize=true,UseMnemonic=false,Cursor=Cursors.Hand)
    let columnLeft() = this.Width-px 136
    let clamp high n = max 0 (min high n)
    let fit (image:Bitmap) (area:Rectangle) =
        let scale = min (float area.Width/float image.Width) (float area.Height/float image.Height)
        let w,h = max 1 (int(float image.Width*scale)),max 1 (int(float image.Height*scale))
        Rectangle(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h)
    let sidebar() = if showIcon then px 152 else 0
    let canvas() = Rectangle(px 8,px 8,max 1 (this.Width-sidebar()-px 16),max 1 (this.Height-px 16))
    // Keep the viewport independent of the source-pixel crop, including on resize.
    let viewSize (image:Bitmap) =
        let area = canvas()
        let scale = magnification * min (float area.Width/float image.Width) (float area.Height/float image.Height)
        let project n = max 1 (int (round (float n*scale)))
        Size(project image.Width,project image.Height)
    let position (size:Size) x y =
        let area = canvas()
        let centre start span length origin =
            if length<=span then 0.5 else
            (float (clamp (length-span) (start-origin))+float span/2.)/float length
        focusX <- centre area.Left area.Width size.Width x
        focusY <- centre area.Top area.Height size.Height y
        this.Invalidate()
    let bounds (image:Bitmap) =
        let area = canvas()
        let view =
            if showIcon then fit image area else
            let size = viewSize image
            let start origin span length centre =
                if length<=span then origin+(span-length)/2
                else origin-clamp (length-span) (int (round (float length*centre-float span/2.)))
            Rectangle(start area.Left area.Width size.Width focusX,start area.Top area.Height size.Height focusY,
                      size.Width,size.Height)
        let scale = float (max view.Width view.Height)/float (max image.Width image.Height)
        let project v = int(Math.Round(float v * scale))
        view,Rectangle(view.X+project selection.X,view.Y+project selection.Y,
                       max 1 (project selection.Width),max 1 (project selection.Height)),scale
    let magnify (image:Bitmap) value anchor =
        let next = max 1.0 (min maxZoom value)
        if not showIcon && magnification<>next && drag.IsNone && pan.IsNone then
            let view,_,_ = bounds image
            magnification <- next
            match anchor with
            | Some (point:Point) ->
                let size = viewSize image
                let start at origin oldLength length =
                    at-int (round (float (at-origin)*float length/float oldLength))
                position size (start point.X view.Left view.Width size.Width)
                              (start point.Y view.Top view.Height size.Height)
            | None ->
                // Toolbar and keyboard zoom target the selection, even near an edge.
                focusX <- (float selection.X+float selection.Width/2.)/float image.Width
                focusY <- (float selection.Y+float selection.Height/2.)/float image.Height
                this.Invalidate()
            zoomChanged.Trigger()
    let corners (box:Rectangle) =
        [for x in [-1;1] do
            for y in [-1;1] do
                yield x,y,Point((if x<0 then box.Left else box.Right),(if y<0 then box.Top else box.Bottom))]
    let hit (point:Point) (box:Rectangle) =
        let radius = min (px 10) (max 2 (min box.Width box.Height/3))
        corners box |> List.tryPick(fun (x,y,p) ->
            if abs(p.X-point.X)<=radius && abs(p.Y-point.Y)<=radius then Some(x,y) else None)
        |> Option.defaultWith(fun () ->
            if showIcon then 0,0 else
            // The corners of a wide selection can be off screen when zoomed in.
            let edge start length at =
                let margin = min (px 5) (max 1 (length/4))
                if abs (at-start)<=margin then -1
                elif abs (at-start-length)<=margin then 1 else 0
            let x = if point.Y>=box.Top && point.Y<=box.Bottom then edge box.Left box.Width point.X else 0
            let y = if point.X>=box.Left && point.X<=box.Right then edge box.Top box.Height point.Y else 0
            x,y)
    let cropHeight width = max 1 (int (round (float width/aspect)))
    let limit width height = max 1 (min width (int (round (float height*aspect))))
    let update (image:Bitmap) x y size =
        let w = max 1 (min (limit image.Width image.Height) size)
        let h = min image.Height (cropHeight w)
        let box = Rectangle(clamp (image.Width-w) x,clamp (image.Height-h) y,w,h)
        if selection<>box then
            selection <- box
            this.Invalidate()
            changed.Trigger()
    let resizeCrop (image:Bitmap) delta =
        let width = max 1 (min (limit image.Width image.Height) (selection.Width+delta))
        update image (selection.X+(selection.Width-width)/2) (selection.Y+(selection.Height-cropHeight width)/2) width
    let clear() =
        drag <- None
        pan <- None
        magnification <- 1.0
        focusX <- 0.5
        focusY <- 0.5
        if this.IsHandleCreated then this.Capture <- false
        preview |> Option.iter(fun bitmap -> bitmap.Dispose())
        preview <- None
        source |> Option.iter(fun (stream,image) -> image.Dispose(); stream.Dispose())
        source <- None
    do
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
        this.AccessibleName <- tr Strings.TabMenu.cropHint
        title.Visible <- showIcon
        toggle.Visible <- showIcon
        this.Controls.AddRange [|title;toggle|]
        title.Click.Add(fun _ -> toggle.Checked <- not toggle.Checked)
        // Keep the focus ring for keyboard navigation only.
        toggle.MouseClick.Add(fun _ -> this.Focus() |> ignore)
        toggle.CheckedChanged.Add(fun _ ->
            drag <- None
            this.Capture <- false
            this.Cursor <- Cursors.Default
            this.Invalidate())
    override this.OnLayout(e) =
        base.OnLayout(e)
        if showIcon && not(obj.ReferenceEquals(toggle,null)) && not(obj.ReferenceEquals(title,null)) then
            toggle.Location <- Point(this.Width-toggle.Width,this.Height-toggle.Height)
            title.Location <- Point(toggle.Left-px 8-title.Width,toggle.Top+(toggle.Height-title.Height)/2)
    member _.Selection = selection
    member _.SelectionChanged = changed.Publish
    member _.Zoom = magnification
    member _.ZoomChanged = zoomChanged.Publish
    member _.CanZoomIn = magnification<maxZoom
    member _.ZoomBy factor =
        source |> Option.iter(fun (_,image) -> magnify image (magnification*factor) None)
    member _.FitImage() =
        source |> Option.iter(fun (_,image) -> magnify image 1.0 None)
    member internal _.Source = source |> Option.map snd
    member internal _.Cropping = toggle.Checked
    member internal _.RestoreSelection(ratio,box:Rectangle) =
        aspect <- ratio
        source |> Option.iter(fun (_,image) -> update image box.X box.Y box.Width)
    member internal _.Aspect
        with get() = aspect
        and set value =
            if aspect<>value && value>0.0 then
                aspect <- value
                source |> Option.iter(fun (_,image) -> resizeCrop image 0)
    member internal _.LoadSource(bytes:byte[] option,ratio:float option) =
        match bytes with
        | None -> clear()
        | Some data ->
            let stream = new MemoryStream(data,false)
            try
                let image = new Bitmap(stream)
                try
                    if image.Width>16384 || image.Height>16384 || int64 image.Width*int64 image.Height>48000000L then
                        invalidArg "bytes" "Image is too large."
                    if not showIcon then
                        let formats = [Imaging.ImageFormat.Png;Imaging.ImageFormat.Jpeg;Imaging.ImageFormat.Bmp;Imaging.ImageFormat.Gif]
                        if not (formats |> List.exists(fun f -> f.Guid=image.RawFormat.Guid)) then
                            invalidArg "bytes" "Unsupported image format."
                    // Scale large images once. Replace the current source only after a successful decode.
                    let bound = if showIcon then 512 else 1280
                    let reduced =
                        if max image.Width image.Height<=bound then None else
                        let size = (fit image (Rectangle(0,0,bound,bound))).Size
                        let small = new Bitmap(size.Width,size.Height,Imaging.PixelFormat.Format32bppPArgb)
                        try
                            use g = Graphics.FromImage small
                            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                            g.DrawImage(image,Rectangle(Point.Empty,size))
                            Some small
                        with _ -> small.Dispose(); reraise()
                    clear()
                    source <- Some(stream,image)
                    preview <- reduced
                with _ -> image.Dispose(); reraise()
            with _ -> stream.Dispose(); reraise()
            let image = snd source.Value
            aspect <- defaultArg ratio (float image.Width/float image.Height)
            toggle.Checked <- true
            selection <- Rectangle.Empty
            let width = limit image.Width image.Height
            update image ((image.Width-width)/2) ((image.Height-cropHeight width)/2) width
            zoomChanged.Trigger()
        this.Visible <- source.IsSome
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        match source with
        | Some(_,image) when toggle.Checked && (e.Button=MouseButtons.Left || e.Button=MouseButtons.Middle) ->
            let view,box,scale = bounds image
            let x,y = hit e.Location box
            if magnification>1.0 && (e.Button=MouseButtons.Middle || Control.ModifierKeys.HasFlag Keys.Control ||
                                    (x=0 && y=0 && (selection.Size=image.Size || not (box.Contains e.Location)))) then
                this.Focus() |> ignore
                pan <- Some(e.Location,view.Location)
                this.Cursor <- Cursors.Hand
                this.Capture <- true
            elif e.Button=MouseButtons.Left && (view.Contains(e.Location) || x<>0 || y<>0) then
                this.Focus() |> ignore
                if x=0 && y=0 && not(box.Contains(e.Location)) then
                    update image (int(float(e.X-view.X)/scale)-selection.Width/2) (int(float(e.Y-view.Y)/scale)-selection.Height/2) selection.Width
                drag <- Some(e.Location,selection,x,y)
                this.Capture <- true
        | _ -> ()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        match source with
        | Some(_,image) when toggle.Checked ->
            let view,box,scale = bounds image
            match pan,drag with
            | Some(start,origin),_ ->
                position view.Size (origin.X+e.X-start.X) (origin.Y+e.Y-start.Y)
            | None,None ->
                let x,y = hit e.Location box
                this.Cursor <-
                    if x<>0 && y<>0 then (if x=y then Cursors.SizeNWSE else Cursors.SizeNESW)
                    elif x<>0 then Cursors.SizeWE
                    elif y<>0 then Cursors.SizeNS
                    elif box.Contains(e.Location) then Cursors.SizeAll
                    elif magnification>1. then Cursors.Hand
                    elif view.Contains(e.Location) then Cursors.Cross else Cursors.Default
            | None,Some(start,initial,x,y) ->
                let dx,dy = int(Math.Round(float(e.X-start.X)/scale)),int(Math.Round(float(e.Y-start.Y)/scale))
                if x=0 && y=0 then update image (initial.X+dx) (initial.Y+dy) initial.Width
                elif x=0 || y=0 then
                    let resize start length total side delta =
                        let last = start+length
                        if side<0 then
                            let first = clamp (last-1) (start+delta)
                            first,last-first
                        elif side>0 then start,max 1 (min (total-start) (length+delta))
                        else start,length
                    let left,width = resize initial.X initial.Width image.Width x dx
                    let top,height = resize initial.Y initial.Height image.Height y dy
                    aspect <- float width/float height
                    update image left top width
                else
                    let ax = if x<0 then initial.Right else initial.Left
                    let ay = if y<0 then initial.Bottom else initial.Top
                    let maximum = limit (if x<0 then ax else image.Width-ax) (if y<0 then ay else image.Height-ay)
                    let minimum = min maximum (max 1 (int(float(px 22)/scale)))
                    let change = if abs dx>abs dy then x*dx else int (round (float (y*dy)*aspect))
                    let width = min maximum (max minimum (initial.Width+change))
                    update image (min ax (ax+x*width)) (min ay (ay+y*cropHeight width)) width
        | _ -> this.Cursor <- Cursors.Default
    override this.OnMouseCaptureChanged(e) =
        base.OnMouseCaptureChanged(e)
        if not this.Capture then
            drag <- None
            pan <- None
    override this.OnMouseUp(e) =
        drag <- None
        pan <- None
        this.Capture <- false
        base.OnMouseUp(e)
    override this.OnMouseWheel(e) =
        base.OnMouseWheel(e)
        match source with
        | Some(_,image) when toggle.Checked ->
            if showIcon || Control.ModifierKeys.HasFlag Keys.Shift then
                resizeCrop image (-sign e.Delta * max 1 (selection.Width/10))
            else magnify image (magnification*1.25**(float e.Delta/120.)) (Some e.Location)
        | _ -> ()
    override _.IsInputKey(key) =
        match key with
        | Keys.Left | Keys.Right | Keys.Up | Keys.Down -> true
        | _ -> base.IsInputKey(key)
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        match source with
        | Some(_,image) when toggle.Checked ->
            let move dx dy = update image (selection.X+dx) (selection.Y+dy) selection.Width
            match e.KeyCode with
            | Keys.Left -> move -1 0
            | Keys.Right -> move 1 0
            | Keys.Up -> move 0 -1
            | Keys.Down -> move 0 1
            | Keys.Add | Keys.Oemplus when not showIcon && not e.Shift -> this.ZoomBy 1.25
            | Keys.Subtract | Keys.OemMinus when not showIcon && not e.Shift -> this.ZoomBy 0.8
            | Keys.D0 | Keys.NumPad0 when not showIcon -> this.FitImage()
            | Keys.Add | Keys.Oemplus -> resizeCrop image -1
            | Keys.Subtract | Keys.OemMinus -> resizeCrop image 1
            | _ -> ()
        | _ -> ()
    override this.OnPaint(e) =
        base.OnPaint(e)
        match source with
        | Some(_,image) when this.Width>sidebar()+px 16 && this.Height>px 16 ->
            let g = e.Graphics
            let p = SettingsColors.current()
            let view,box,_ = bounds image
            use surface = new SolidBrush(p.surface)
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let frame (rect:Rectangle) =
                let bounds = RectangleF(float32 rect.X,float32 rect.Y,float32(rect.Width-1),float32(rect.Height-1))
                use shape = SettingsShapes.rounded bounds (SettingsShapes.overlayRadius())
                g.FillPath(surface,shape)
                SettingsShapes.drawControlEdge g shape bounds false false p.border p
            let panel = Rectangle(0,0,this.Width-sidebar(),this.Height)
            frame panel
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            use edges = new Imaging.ImageAttributes()
            edges.SetWrapMode(Drawing2D.WrapMode.TileFlipXY)
            let small = defaultArg preview image
            let original = g.Save()
            if magnification=1.0 then
                g.DrawImage(small,view,0,0,small.Width,small.Height,GraphicsUnit.Pixel,edges)
            else
                // Only draw the visible source pixels. Do not allocate a zoom-sized bitmap.
                let area = canvas()
                g.SetClip(Rectangle.Inflate(area,px 6,px 6),Drawing2D.CombineMode.Intersect)
                let visible = Rectangle.Intersect(area,view)
                let pixels = if view.Width>small.Width || view.Height>small.Height then image else small
                let dx = float32 pixels.Width/float32 view.Width
                let dy = float32 pixels.Height/float32 view.Height
                g.DrawImage(pixels,visible,float32 (visible.X-view.X)*dx,float32 (visible.Y-view.Y)*dy,
                            float32 visible.Width*dx,float32 visible.Height*dy,GraphicsUnit.Pixel,edges)
            if toggle.Checked then
                use shade = new SolidBrush(Color.FromArgb(138,Color.Black))
                let state = g.Save()
                g.ExcludeClip(box)
                g.FillRectangle(shade,Rectangle.Intersect(view,canvas()))
                g.Restore(state)
                // Keep the handles legible on any image.
                use outline = new Pen(Color.FromArgb(170,p.onAccent),float32(Dpi.scaleF 3.5))
                use line = new Pen(p.accent,float32(Dpi.scaleF 1.75))
                g.DrawRectangle(outline,box)
                g.DrawRectangle(line,box)
                use fill = new SolidBrush(p.accent)
                use rim = new Pen(p.onAccent,float32(Dpi.scaleF 1.25))
                let r = min (px 5) (max (px 2) (min box.Width box.Height/4))
                for _,_,pt in corners box do
                    let handle = Rectangle(pt.X-r,pt.Y-r,2*r,2*r)
                    g.FillEllipse(fill,handle)
                    g.DrawEllipse(rim,handle)
                if not showIcon then
                    let visible = Rectangle.Intersect(box,canvas())
                    let grip x y dx dy =
                        let rect = Rectangle(x-dx,y-dy,2*dx,2*dy)
                        g.FillRectangle(fill,rect)
                        g.DrawRectangle(rim,rect)
                    let centreX,centreY = visible.Left+visible.Width/2,visible.Top+visible.Height/2
                    if visible.Width>px 44 && box.Height>px 8 then
                        for y in [box.Top;box.Bottom] do grip centreX y (px 10) (px 2)
                    if visible.Height>px 44 && box.Width>px 8 then
                        for x in [box.Left;box.Right] do grip x centreY (px 2) (px 10)
            g.Restore(original)
            if showIcon then
                let tile = Rectangle(this.Width-px 80,0,px 80,px 80)
                frame tile
                let icon = Rectangle.Inflate(tile,-px 12,-px 12)
                if not toggle.Checked then
                    g.DrawImage(small,fit image icon,0,0,small.Width,small.Height,GraphicsUnit.Pixel,edges)
                else
                    let scale = float32 (max small.Width small.Height) / float32 (max image.Width image.Height)
                    let side = float32 selection.Width * scale
                    if side < float32 icon.Width then
                        g.DrawImage(image,icon,selection.X,selection.Y,selection.Width,selection.Height,GraphicsUnit.Pixel,edges)
                    else
                        g.DrawImage(small,icon,float32 selection.X*scale,float32 selection.Y*scale,side,side,GraphicsUnit.Pixel,edges)
                let label = Rectangle(columnLeft(),tile.Bottom+px 4,px 136,toggle.Top-tile.Bottom-px 8)
                let caption = if not toggle.Checked then tr Strings.TabMenu.wholeImage else tr Strings.TabMenu.cropHint
                TextRenderer.DrawText(g,caption,SettingsUi.descriptionFont(),label,p.muted,TextFormatFlags.Right ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.WordBreak ||| TextFormatFlags.NoPrefix)
        | _ -> ()
    override this.Dispose(disposing) =
        if disposing then clear()
        base.Dispose(disposing)

type WebsiteCrop() =
    inherit ImageCropControl(true)
    member this.SetImage(art:WebsiteIcons.Artwork option) =
        let bytes = art |> Option.filter(fun data -> data.direct) |> Option.map(fun data -> defaultArg data.original data.light)
        this.LoadSource(bytes,Some 1.0)
    member this.Selected(art:WebsiteIcons.Artwork) =
        match this.Source with
        | Some image when this.Cropping && this.Selection.Size<>image.Size -> WebsiteIcons.crop image this.Selection
        | _ -> Some art
