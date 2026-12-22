namespace Bemo

open System
open System.Drawing
open System.IO
open System.Windows.Forms

/// Keep the square in source pixels so DPI changes never alter the saved region.
type WebsiteCrop() as this =
    inherit Control()
    let px = Dpi.scale
    let mutable source:(MemoryStream*Bitmap) option = None
    let mutable preview:Bitmap option = None
    let mutable square = Rectangle.Empty
    let mutable drag:(Point*Rectangle*int*int) option = None
    let caption = tr Strings.TabMenu.cropImage
    let toggle = new SettingsToggle(Name="website-crop-toggle",AccessibleName=caption,Checked=true)
    let title = new Label(Text=caption,AutoSize=true,UseMnemonic=false,Cursor=Cursors.Hand)
    let columnLeft() = this.Width-px 136
    let clamp high n = max 0 (min high n)
    let fit (image:Bitmap) (area:Rectangle) =
        let scale = min (float area.Width/float image.Width) (float area.Height/float image.Height)
        let w,h = max 1 (int(float image.Width*scale)),max 1 (int(float image.Height*scale))
        Rectangle(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h)
    let canvas() = Rectangle(px 8,px 8,this.Width-px 168,this.Height-px 16)
    let bounds (image:Bitmap) =
        let view = fit image (canvas())
        let scale = float (max view.Width view.Height)/float (max image.Width image.Height)
        let project v = int(Math.Round(float v * scale))
        let side = max 1 (project square.Width)
        view,Rectangle(view.X+project square.X,view.Y+project square.Y,side,side),scale
    let corners (box:Rectangle) =
        [for x in [-1;1] do
            for y in [-1;1] do
                yield x,y,Point((if x<0 then box.Left else box.Right),(if y<0 then box.Top else box.Bottom))]
    let hit (point:Point) (box:Rectangle) =
        let radius = min (px 10) (max 1 (box.Width/3))
        corners box |> List.tryPick(fun (x,y,p) ->
            if abs(p.X-point.X)<=radius && abs(p.Y-point.Y)<=radius then Some(x,y) else None)
        |> Option.defaultValue (0,0)
    let update (image:Bitmap) x y size =
        let side = max 1 (min (min image.Width image.Height) size)
        square <- Rectangle(clamp (image.Width-side) x,clamp (image.Height-side) y,side,side)
        this.Invalidate()
    let zoom (image:Bitmap) delta =
        let size = max 1 (min (min image.Width image.Height) (square.Width+delta))
        let inset = (square.Width-size)/2
        update image (square.X-inset) (square.Y-inset) size
    let clear() =
        drag <- None
        if this.IsHandleCreated then this.Capture <- false
        preview |> Option.iter(fun bitmap -> bitmap.Dispose())
        preview <- None
        source |> Option.iter(fun (stream,image) -> image.Dispose(); stream.Dispose())
        source <- None
    do
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
        this.AccessibleName <- tr Strings.TabMenu.cropHint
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
        if not(obj.ReferenceEquals(toggle,null)) && not(obj.ReferenceEquals(title,null)) then
            toggle.Location <- Point(this.Width-toggle.Width,this.Height-toggle.Height)
            title.Location <- Point(toggle.Left-px 8-title.Width,toggle.Top+(toggle.Height-title.Height)/2)
    member _.Selection = square
    member _.SetImage(art:WebsiteIcons.Artwork option) =
        clear()
        toggle.Checked <- true
        match art with
        | Some data when data.direct ->
            let stream = new MemoryStream(defaultArg data.original data.light)
            try
                let image = new Bitmap(stream)
                source <- Some(stream,image)
                // Scale large images once. Selection coordinates and export always use the original.
                if max image.Width image.Height>512 then
                    let size = (fit image (Rectangle(0,0,512,512))).Size
                    let small = new Bitmap(size.Width,size.Height,Imaging.PixelFormat.Format32bppPArgb)
                    preview <- Some small
                    use g = Graphics.FromImage small
                    g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                    g.DrawImage(image,Rectangle(Point.Empty,size))
                let side = min image.Width image.Height
                update image ((image.Width-side)/2) ((image.Height-side)/2) side
            with _ -> clear(); stream.Dispose(); reraise()
        | _ -> ()
        this.Visible <- source.IsSome
    member _.Selected(art:WebsiteIcons.Artwork) =
        match source with
        | Some(_,image) when toggle.Checked && square.Size<>image.Size -> WebsiteIcons.crop image square
        | _ -> Some art
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        match source with
        | Some(_,image) when toggle.Checked && e.Button=MouseButtons.Left ->
            let view,box,scale = bounds image
            let x,y = hit e.Location box
            if view.Contains(e.Location) || x<>0 then
                this.Focus() |> ignore
                if x=0 && not(box.Contains(e.Location)) then
                    update image (int(float(e.X-view.X)/scale)-square.Width/2) (int(float(e.Y-view.Y)/scale)-square.Height/2) square.Width
                drag <- Some(e.Location,square,x,y)
                this.Capture <- true
        | _ -> ()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        match source with
        | Some(_,image) when toggle.Checked ->
            let view,box,scale = bounds image
            match drag with
            | None ->
                let x,y = hit e.Location box
                this.Cursor <-
                    if x<>0 then (if x=y then Cursors.SizeNWSE else Cursors.SizeNESW)
                    elif box.Contains(e.Location) then Cursors.SizeAll
                    elif view.Contains(e.Location) then Cursors.Cross else Cursors.Default
            | Some(start,initial,x,y) ->
                let dx,dy = int(Math.Round(float(e.X-start.X)/scale)),int(Math.Round(float(e.Y-start.Y)/scale))
                if x=0 then update image (initial.X+dx) (initial.Y+dy) initial.Width
                else
                    let ax = if x<0 then initial.Right else initial.Left
                    let ay = if y<0 then initial.Bottom else initial.Top
                    let limit = min (if x<0 then ax else image.Width-ax) (if y<0 then ay else image.Height-ay)
                    let minimum = min limit (max 1 (int(float(px 22)/scale)))
                    let change = if abs dx>abs dy then x*dx else y*dy
                    let side = min limit (max minimum (initial.Width+change))
                    update image (min ax (ax+x*side)) (min ay (ay+y*side)) side
        | _ -> this.Cursor <- Cursors.Default
    override this.OnMouseCaptureChanged(e) =
        base.OnMouseCaptureChanged(e)
        if not this.Capture then drag <- None
    override this.OnMouseUp(e) =
        drag <- None
        this.Capture <- false
        base.OnMouseUp(e)
    override this.OnMouseWheel(e) =
        base.OnMouseWheel(e)
        match source with
        | Some(_,image) when toggle.Checked -> zoom image (-sign e.Delta * max 1 (square.Width/10))
        | _ -> ()
    override _.IsInputKey(key) =
        match key with
        | Keys.Left | Keys.Right | Keys.Up | Keys.Down -> true
        | _ -> base.IsInputKey(key)
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        match source with
        | Some(_,image) when toggle.Checked ->
            let move dx dy = update image (square.X+dx) (square.Y+dy) square.Width
            match e.KeyCode with
            | Keys.Left -> move -1 0
            | Keys.Right -> move 1 0
            | Keys.Up -> move 0 -1
            | Keys.Down -> move 0 1
            | Keys.Add | Keys.Oemplus -> zoom image -1
            | Keys.Subtract | Keys.OemMinus -> zoom image 1
            | _ -> ()
        | _ -> ()
    override this.OnPaint(e) =
        base.OnPaint(e)
        match source with
        | Some(_,image) when this.Width>px 168 && this.Height>px 16 ->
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
            let panel = Rectangle(0,0,this.Width-px 152,this.Height)
            frame panel
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            use edges = new Imaging.ImageAttributes()
            edges.SetWrapMode(Drawing2D.WrapMode.TileFlipXY)
            let small = defaultArg preview image
            g.DrawImage(small,view,0,0,small.Width,small.Height,GraphicsUnit.Pixel,edges)
            if toggle.Checked then
                use shade = new SolidBrush(Color.FromArgb(138,Color.Black))
                let state = g.Save()
                g.ExcludeClip(box)
                g.FillRectangle(shade,view)
                g.Restore(state)
                // Keep the selected pixels square and the handles legible on any image.
                use outline = new Pen(Color.FromArgb(170,p.onAccent),float32(Dpi.scaleF 3.5))
                use line = new Pen(p.accent,float32(Dpi.scaleF 1.75))
                g.DrawRectangle(outline,box)
                g.DrawRectangle(line,box)
                use fill = new SolidBrush(p.accent)
                use rim = new Pen(p.onAccent,float32(Dpi.scaleF 1.25))
                let r = min (px 5) (max (px 2) (box.Width/4))
                for _,_,pt in corners box do
                    let handle = Rectangle(pt.X-r,pt.Y-r,2*r,2*r)
                    g.FillEllipse(fill,handle)
                    g.DrawEllipse(rim,handle)
            let tile = Rectangle(this.Width-px 80,0,px 80,px 80)
            frame tile
            let icon = Rectangle.Inflate(tile,-px 12,-px 12)
            if not toggle.Checked then
                g.DrawImage(small,fit image icon,0,0,small.Width,small.Height,GraphicsUnit.Pixel,edges)
            else
                let scale = float32 (max small.Width small.Height) / float32 (max image.Width image.Height)
                let side = float32 square.Width * scale
                if side < float32 icon.Width then
                    g.DrawImage(image,icon,square.X,square.Y,square.Width,square.Height,GraphicsUnit.Pixel,edges)
                else
                    g.DrawImage(small,icon,float32 square.X*scale,float32 square.Y*scale,side,side,GraphicsUnit.Pixel,edges)
            let label = Rectangle(columnLeft(),tile.Bottom+px 4,px 136,toggle.Top-tile.Bottom-px 8)
            let caption = if not toggle.Checked then tr Strings.TabMenu.wholeImage else tr Strings.TabMenu.cropHint
            TextRenderer.DrawText(g,caption,SettingsUi.descriptionFont(),label,p.muted,TextFormatFlags.Right ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.WordBreak ||| TextFormatFlags.NoPrefix)
        | _ -> ()
    override this.Dispose(disposing) =
        if disposing then clear()
        base.Dispose(disposing)
