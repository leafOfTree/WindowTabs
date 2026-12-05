namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Windows.Forms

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
    let release() =
        surface |> Option.iter(fun (bitmap,_) -> bitmap.Dispose())
        surface <- None
        drawn <- 0
    /// A surface holding `needed`, with room to spare so the next ticks fit: the old one's
    /// drawing is carried over.
    let fit (needed:Rectangle) (scale:float32) =
        match surface with
        | Some(_,area) when area.Contains needed -> ()
        | current ->
            let screen = SystemInformation.VirtualScreen
            let spare = max 256 (int(Math.Ceiling(float(160.0f*scale))))
            let wanted =
                match current with
                | Some(_,area) -> Rectangle.Union(area,needed)
                | None -> needed
            let area = Rectangle.Intersect(Rectangle.Inflate(wanted,spare,spare),screen)
            let area = if area.Width>0 && area.Height>0 then area else needed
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
                let at (x,y) = PointF(float32(x-area.X),float32(y-area.Y))
                let p = SettingsColors.current()
                let accent = if SystemInformation.HighContrast then SystemColors.Highlight else p.accent
                let lineWidth = max 2.0f (3.5f*scale)
                let fresh = [| for i in first..points.Count-1 -> at points.[i] |]
                // Soft dark backing keeps the stroke legible over light and dark windows alike.
                if not SystemInformation.HighContrast then
                    use backing = new Pen(Color.FromArgb(95,0,0,0),lineWidth+2.0f*scale,StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
                    g.DrawLines(backing,fresh)
                // The line from one point back as well, so the new backing does not cover its end.
                let joined = if first>0 then Array.append [| at points.[first-1] |] fresh else fresh
                use pen = new Pen(Color.FromArgb(225,accent),lineWidth,StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
                g.DrawLines(pen,joined)
                // Small anchor ring at the starting point, drawn once.
                if drawn=0 then
                    let r = max 3.0f (4.5f*scale)
                    let start = at points.[0]
                    use fill = new SolidBrush(Color.FromArgb(230,p.surface))
                    g.FillEllipse(fill,start.X-r,start.Y-r,2.0f*r,2.0f*r)
                    use ring = new Pen(accent,max 1.5f (1.8f*scale))
                    g.DrawEllipse(ring,start.X-r,start.Y-r,2.0f*r,2.0f*r)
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
