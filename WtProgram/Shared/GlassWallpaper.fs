namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.IO
open System.Runtime.InteropServices
open System.Threading
open Microsoft.Win32

/// A summed-area table gives a constant-cost blur sample at any radius. Keep
/// only these immutable, reduced RGB sums, never a bitmap shared across STAs.
type private WallpaperPlane(bounds:Rectangle, image:Bitmap) =
    let w,h = image.Width,image.Height
    let pitch = w+1
    let table() = Array.zeroCreate<int> (pitch*(h+1))
    let red,green,blue = table(),table(),table()
    do
        let data = image.LockBits(Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb)
        try
            let row = Array.zeroCreate<int> w
            for y in 0..h-1 do
                Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,w)
                let mutable r,g,b = 0,0,0
                for x in 0..w-1 do
                    let rgb = row.[x]
                    r <- r+((rgb >>> 16) &&& 255)
                    g <- g+((rgb >>> 8) &&& 255)
                    b <- b+(rgb &&& 255)
                    let i = y*pitch+x+1
                    red.[i+pitch] <- red.[i]+r
                    green.[i+pitch] <- green.[i]+g
                    blue.[i+pitch] <- blue.[i]+b
        finally image.UnlockBits(data)

    member _.Bounds = bounds
    member _.Sample(x,y,radius) =
        let px = (x-bounds.Left)*w/bounds.Width
        let py = (y-bounds.Top)*h/bounds.Height
        let rx,ry = max 1 ((radius*w+bounds.Width/2)/bounds.Width),max 1 ((radius*h+bounds.Height/2)/bounds.Height)
        let l,t,r,b = max 0 (px-rx),max 0 (py-ry),min w (px+rx+1),min h (py+ry+1)
        let area = (r-l)*(b-t)
        let average (sums:int[]) =
            (sums.[b*pitch+r]+sums.[t*pitch+l]-sums.[t*pitch+r]-sums.[b*pitch+l]+area/2)/area
        Color.FromArgb(average red,average green,average blue)

    static member Create(bounds:Rectangle,desktop:Rectangle,position,background:Color,source:Image) =
        // At most 768 x 768 cells per display. The blur never needs full resolution.
        let step = max 4 ((max bounds.Width bounds.Height+767)/768)
        let width,height = max 1 ((bounds.Width+step-1)/step),max 1 ((bounds.Height+step-1)/step)
        use reduced = new Bitmap(width,height,PixelFormat.Format32bppRgb)
        WallpaperPlane.Draw(reduced,bounds,desktop,position,background,source)
        WallpaperPlane(bounds,reduced)

    static member Draw(target:Bitmap,bounds:Rectangle,desktop:Rectangle,position,background:Color,source:Image) =
        let width,height = target.Width,target.Height
        use g = Graphics.FromImage(target)
        g.Clear(background)
        g.InterpolationMode <- InterpolationMode.HighQualityBilinear
        g.PixelOffsetMode <- PixelOffsetMode.Half
        let sx,sy = float32 width/float32 bounds.Width,float32 height/float32 bounds.Height
        if position=WallpaperPosition.Tile then
            use brush = new TextureBrush(source,WrapMode.Tile)
            use transform = new Matrix(sx,0.f,0.f,sy,-float32 (bounds.X%source.Width)*sx,-float32 (bounds.Y%source.Height)*sy)
            brush.Transform <- transform
            g.FillRectangle(brush,0,0,width,height)
        else
            let area = if position=WallpaperPosition.Span then desktop else bounds
            let fitX,fitY = float32 area.Width/float32 source.Width,float32 area.Height/float32 source.Height
            let scale = match position with
                        | WallpaperPosition.Center -> 1.f
                        | WallpaperPosition.Fit -> min fitX fitY
                        | _ -> max fitX fitY
            let dw,dh =
                if position=WallpaperPosition.Stretch then float32 area.Width,float32 area.Height
                else float32 source.Width*scale,float32 source.Height*scale
            let x = float32 (area.Left-bounds.Left)+(float32 area.Width-dw)/2.f
            let y = float32 (area.Top-bounds.Top)+(float32 area.Height-dh)/2.f
            use edges = new ImageAttributes()
            edges.SetWrapMode(WrapMode.TileFlipXY)
            let points = [|PointF(x*sx,y*sy); PointF((x+dw)*sx,y*sy); PointF(x*sx,(y+dh)*sy)|]
            g.DrawImage(source,points,RectangleF(0.f,0.f,float32 source.Width,float32 source.Height),GraphicsUnit.Pixel,edges)

/// Full-size wallpaper for a monitor that the shell's live thumbnail omits.
module internal MonitorWallpaper =
    let render (display:DesktopWallpaper) desktop =
        let bounds = display.Bounds
        let target = new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb)
        try
            let path = display.Path
            if String.IsNullOrWhiteSpace path then
                use g = Graphics.FromImage target
                g.Clear display.Background
            else
                if not (Path.IsPathRooted path) || path.StartsWith(@"\\",StringComparison.Ordinal) then
                    raise (IOException("No local wallpaper"))
                use file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite ||| FileShare.Delete)
                use source = Image.FromStream(file,false,false)
                if int64 source.Width * int64 source.Height > 100000000L then raise (IOException("Wallpaper too large"))
                WallpaperPlane.Draw(target,bounds,desktop,display.Position,display.Background,source)
            target
        with _ ->
            target.Dispose()
            reraise()

/// Monitor coordinates may be negative. Samples outside the available wallpaper
/// use the theme colour, including when only one monitor has a picture.
type GlassWallpaper private (planes:WallpaperPlane[]) =
    let center =
        if planes.Length=0 then Point.Empty else
        let p = planes |> Array.tryFind(fun p -> p.Bounds.Contains(Point.Empty)) |> Option.defaultValue planes.[0]
        Point(p.Bounds.Left+p.Bounds.Width/2,p.Bounds.Top+p.Bounds.Height/2)
    member _.PreviewCenter = center
    member _.Sample(x:int,y:int,radius:int) =
        let mutable result = Color.Empty
        let mutable i = 0
        while i<planes.Length && result.IsEmpty do
            let plane = planes.[i]
            if plane.Bounds.Contains(x,y) then result <- plane.Sample(x,y,radius)
            i <- i+1
        result

    /// Used by the renderer tests with synthetic wallpaper, independent of the Windows profile.
    static member FromImage(bounds,desktop,position,background,source) =
        GlassWallpaper([|WallpaperPlane.Create(bounds,desktop,position,background,source)|])

    static member Read(token:CancellationToken) =
        use personal = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
        if not (isNull personal) && personal.GetValue("EnableTransparency")=box 0 then None else
        let monitors = DesktopWallpaper.Read()
        let desktop = monitors |> Array.map(fun m -> m.Bounds) |> Array.fold (fun (a:Rectangle) b -> if a.IsEmpty then b else Rectangle.Union(a,b)) Rectangle.Empty
        let planes = ResizeArray<WallpaperPlane>()
        for path,displays in monitors |> Array.groupBy(fun m -> m.Path) do
            token.ThrowIfCancellationRequested()
            // Only the shell supplies paths. Do not fetch remote images or keep files open.
            if not (String.IsNullOrWhiteSpace path) && Path.IsPathRooted path && not (path.StartsWith(@"\\",StringComparison.Ordinal)) then
                try
                    use file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite ||| FileShare.Delete)
                    use source = Image.FromStream(file,false,false)
                    if int64 source.Width * int64 source.Height <= 100000000L then
                        for display in displays do
                            token.ThrowIfCancellationRequested()
                            planes.Add(WallpaperPlane.Create(display.Bounds,desktop,display.Position,display.Background,source))
                with
                | :? IOException | :? UnauthorizedAccessException | :? ArgumentException
                | :? ExternalException | :? OutOfMemoryException -> ()
        // A solid desktop still has windows behind the strip.
        Some(GlassWallpaper(planes.ToArray()))

/// A failed read also stays cached. Notifications invalidate it, never a paint or a timer.
type GlassWallpaperCache(dispatcher:IDispatcher,read:CancellationToken -> GlassWallpaper option,changed:unit -> unit) =
    let gate = obj()
    let mutable generation = 0
    let mutable requested = false
    let mutable unavailable = false
    let mutable current : GlassWallpaper option = None
    let publish (version,value) =
        let accepted = lock gate (fun () ->
            if version<>generation then false
            else
                current <- value
                unavailable <- value.IsNone
                true)
        if accepted then changed()
    let worker = new LatestWork<int*GlassWallpaper option>(dispatcher,publish,ignore,ignore)
    member _.Get() =
        lock gate (fun () ->
            if not requested then
                requested <- true
                let version = generation
                worker.Request(fun token ->
                    try version,read token
                    with
                    | :? OperationCanceledException -> reraise()
                    | ex ->
                        if DebugLog.enabled then DebugLog.writef "Wallpaper unavailable (%s)" (ex.GetType().Name)
                        version,None)
            current)
    member _.Unavailable = lock gate (fun () -> unavailable)
    member _.Invalidate() =
        lock gate (fun () ->
            generation <- generation+1
            requested <- false
            unavailable <- false
            current <- None)
    interface IDisposable with
        member _.Dispose() = (worker :> IDisposable).Dispose()
