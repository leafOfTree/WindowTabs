namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Windows.Forms

/// The displayed stroke follows the pointer once it moves outside a small radius.
/// Join points at regular distances so slow mouse movement stays smooth across paint ticks.
type GestureStroke(start:PointF, scale:float32) =
    let radius = 7.0f*scale
    let spacing = 6.0f*scale
    let mutable filtered = start
    let mutable lastVertex = start
    let mutable tip = start
    let mutable approach = PointF.Empty
    let length dx dy = float32(sqrt(float(dx*dx+dy*dy)))
    let advance (target:PointF) (draw:PointF -> PointF -> unit) =
        let dx,dy = target.X-lastVertex.X,target.Y-lastVertex.Y
        let distance = length dx dy
        if distance>0.0f then
            let at offset = PointF(lastVertex.X+dx*(offset/distance),lastVertex.Y+dy*(offset/distance))
            let count = int(distance/spacing)
            let mutable previous = lastVertex
            for i in 1..count do
                let next = at (float32 i*spacing)
                draw previous next
                previous <- next
            lastVertex <- previous
    member _.add(point:PointF,draw) =
        let dx,dy = point.X-tip.X,point.Y-tip.Y
        let outgoing = length dx dy
        let turning = filtered<>start && approach.X*dx+approach.Y*dy < 0.5f * length approach.X approach.Y * outgoing
        let confirmed = turning && outgoing>radius
        if confirmed then
            if lastVertex<>tip then draw lastVertex tip
            lastVertex <- tip
            filtered <- tip
        // Filter every input, even while a possible corner waits for enough movement.
        let fx,fy = point.X-filtered.X,point.Y-filtered.Y
        let distance = length fx fy
        if distance>radius then
            filtered <- PointF(point.X-radius*(fx/distance),point.Y-radius*(fy/distance))
        if not turning || confirmed then
            advance filtered draw
            tip <- point
            approach <- PointF(tip.X-filtered.X,tip.Y-filtered.Y)
    /// Join the smoothed path to this frame's pointer without committing its jitter to the path.
    member _.drawTip(point,draw) =
        if filtered<>start || lastVertex<>start then
            if lastVertex<>tip then draw lastVertex tip
            if tip<>point then draw tip point

/// Translucent click-through overlay that renders the mouse stroke trail on screen while drawing a
/// gesture. Drawn on the main STA on the gesture timer, never inside the low-level mouse hook.
/// Each tick adds only the new part of the stroke to a surface kept for the whole stroke, which
/// grows in steps as the stroke leaves it, rather than a new one painted whole every 16 ms.
type GestureTrail() =
    let os = OS()
    let helper =
        let styles = WindowsStyles.WS_POPUP
        let exStyles =
            WindowsExtendedStyles.WS_EX_LAYERED |||
            WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
            WindowsExtendedStyles.WS_EX_TOPMOST |||
            WindowsExtendedStyles.WS_EX_TRANSPARENT |||
            WindowsExtendedStyles.WS_EX_NOACTIVATE
        os.createWindow (fun message -> message.def()) styles exStyles
    let mutable visible = false
    let mutable disposed = false
    /// The stroke's surface and where it sits on screen; none between strokes.
    let mutable surface : (Bitmap * Rectangle) option = None
    /// How many of the stroke's points are on the surface.
    let mutable drawn = 0
    let mutable stroke : GestureStroke option = None
    // Pixels underneath the temporary tip, relative to the current surface.
    let mutable underTip : (Bitmap * Point) option = None
    let clearTip() =
        underTip |> Option.iter(fun (patch,_) -> patch.Dispose())
        underTip <- None
    let release() =
        clearTip()
        surface |> Option.iter(fun (bitmap,_) -> bitmap.Dispose())
        surface <- None
        drawn <- 0
        stroke <- None
    /// A surface holding `needed`, with room to spare so the next ticks fit: the old one's
    /// drawing is carried over.
    let fit (needed:Rectangle) (scale:float32) =
        let screen = SystemInformation.VirtualScreen
        let needed = Rectangle.Intersect(needed,screen)
        match surface with
        | _ when needed.IsEmpty -> ()
        | Some(_,area) when area.Contains needed -> ()
        | current ->
            let spare = max 256 (int(Math.Ceiling(float(160.0f*scale))))
            let padded = Rectangle.Intersect(Rectangle.Inflate(needed,spare,spare),screen)
            let area = match current with Some(_,old) -> Rectangle.Union(old,padded) | None -> padded
            let bitmap = new Bitmap(max 1 area.Width,max 1 area.Height,PixelFormat.Format32bppPArgb)
            use g = Graphics.FromImage(bitmap)
            g.Clear(Color.Transparent)
            current |> Option.iter(fun (old,oldArea) ->
                g.CompositingMode <- CompositingMode.SourceCopy
                g.DrawImageUnscaled(old,oldArea.X-area.X,oldArea.Y-area.Y)
                old.Dispose())
            surface <- Some(bitmap,area)

    /// Renders `points` (physical screen coordinates), adding those not drawn yet.
    member _.show(points:IReadOnlyList<int * int>) =
        if not disposed && points.Count>=2 then
            // Fewer points than drawn: a new stroke.
            if points.Count<drawn then release()
            // Restore first so growing the surface cannot carry an old tip into the permanent stroke.
            match underTip,surface with
            | Some(patch,location),Some(bitmap,_) ->
                use g = Graphics.FromImage(bitmap)
                g.CompositingMode <- CompositingMode.SourceCopy
                g.DrawImageUnscaled(patch,location)
                clearTip()
            | _ -> ()
            let x0,y0 = points.[0]
            let scale = float32(Dpi.forPoint x0 y0)/96.0f
            let pad = max 16 (int(Math.Ceiling(float(14.0f*scale))))
            // The points not drawn yet, with the last one drawn so the line joins on.
            let first = max 0 (drawn-1)
            let sx,sy = points.[first]
            let mutable minX,minY,maxX,maxY = sx,sy,sx,sy
            for i in first..points.Count-1 do
                let x,y = points.[i]
                if x<minX then minX <- x
                if y<minY then minY <- y
                if x>maxX then maxX <- x
                if y>maxY then maxY <- y
            fit (Rectangle.FromLTRB(minX-pad,minY-pad,maxX+pad+1,maxY+pad+1)) scale
            match surface with
            | None -> ()
            | Some(bitmap,area) ->
                use g = Graphics.FromImage(bitmap)
                g.SmoothingMode <- SmoothingMode.AntiAlias
                g.PixelOffsetMode <- PixelOffsetMode.HighQuality
                g.TranslateTransform(float32 -area.X,float32 -area.Y)
                let at (x:int,y:int) = PointF(float32 x,float32 y)
                let p = SettingsColors.current()
                let accent = if SystemInformation.HighContrast then SystemColors.Highlight else p.accent
                let lineWidth = 2.0f*scale
                use pen = new Pen(Color.FromArgb(225,accent),lineWidth,StartCap=LineCap.Round,EndCap=LineCap.Round)
                use backing = new Pen(Color.FromArgb(100,0,0,0),lineWidth+1.5f*scale,StartCap=LineCap.Flat,EndCap=LineCap.Round)
                let draw (a:PointF) (b:PointF) =
                    if not SystemInformation.HighContrast then g.DrawLine(backing,a,b)
                    g.DrawLine(pen,a,b)
                let path =
                    match stroke with
                    | Some path -> path
                    | None ->
                        let path = GestureStroke(at points.[0],scale)
                        stroke <- Some path
                        path
                // Small anchor ring at the starting point, drawn once.
                let r = max 3.0f (4.5f*scale)
                let start = at points.[0]
                if drawn=0 then
                    use fill = new SolidBrush(Color.FromArgb(230,p.surface))
                    g.FillEllipse(fill,start.X-r,start.Y-r,2.0f*r,2.0f*r)
                    use ring = new Pen(accent,max 1.5f (1.8f*scale))
                    g.DrawEllipse(ring,start.X-r,start.Y-r,2.0f*r,2.0f*r)
                // Keep the centre hollow even when a later segment crosses the anchor.
                use anchor = new GraphicsPath()
                anchor.AddEllipse(start.X-r,start.Y-r,2.0f*r,2.0f*r)
                g.SetClip(anchor,CombineMode.Exclude)
                for i in max 1 drawn..points.Count-1 do path.add(at points.[i],draw)
                let tipLines = ResizeArray<PointF * PointF>(2)
                let mutable patch = Rectangle.Empty
                path.drawTip(at points.[points.Count-1],fun a b ->
                    let left,top = int (floor (min a.X b.X))-area.X-pad,int (floor (min a.Y b.Y))-area.Y-pad
                    let right,bottom = int (ceil (max a.X b.X))-area.X+pad+1,int (ceil (max a.Y b.Y))-area.Y+pad+1
                    let bounds = Rectangle.FromLTRB(left,top,right,bottom)
                    patch <- if patch.IsEmpty then bounds else Rectangle.Union(patch,bounds)
                    tipLines.Add(a,b))
                patch <- Rectangle.Intersect(patch,Rectangle(Point.Empty,bitmap.Size))
                if patch.Width>0 && patch.Height>0 then
                    underTip <- Some(bitmap.Clone(patch,bitmap.PixelFormat),patch.Location)
                    for a,b in tipLines do draw a b
                drawn <- points.Count
                Win32Helper.UpdateLayeredWindow(helper.hwnd,Point(area.X,area.Y),bitmap,255uy)
                if not visible then
                    WinUserApi.ShowWindow(helper.hwnd,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                    visible <- true

    member _.hide() =
        if not disposed then
            if visible then
                WinUserApi.ShowWindow(helper.hwnd,ShowWindowCommands.SW_HIDE) |> ignore
                visible <- false
            release()

    member _.isVisible = visible

    interface IDisposable with
        member this.Dispose() =
            if not disposed then
                this.hide()
                disposed <- true
                (helper :?> IDisposable).Dispose()
