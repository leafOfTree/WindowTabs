namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Windows.Forms

/// Windows composites the translucent surface over the live desktop. A softer
/// wallpaper tint stays attached to the strip so a move can reuse its pixels.
module TabGlass =
    let at (origin:Point) (a:TabAppearanceInfo) =
        match a.tabEffects.glassLayer with
        | None -> a
        | Some layer ->
            {a with tabEffects={a.tabEffects with glassLayer=Some {layer with origin=origin}}}

    let offset x y (a:TabAppearanceInfo) =
        match a.tabEffects.glassLayer with
        | None -> a
        | Some layer -> at (Point(layer.origin.X+x,layer.origin.Y+y)) a

    let centered (size:Size) a = offset (-size.Width/2) (-size.Height/2) a

    let active = 0.90
    let hovered = 0.96
    let resting = 1.0
    /// Limit fine detail from the backdrop even with the tint slider at zero.
    let minAlpha = 128

    /// Bound both extremes in sRGB before interpolating. Each channel and
    /// therefore luminance stays in the readable interval for any wallpaper.
    let internal tintRange (ink:Color) (tint:Color) amount =
        let low,high = Theme.blend amount Color.Black tint,Theme.blend amount Color.White tint
        let text = TextContrast.luminance ink + 0.05
        let light = TextContrast.luminance tint + 0.05 > text
        let safe color =
            let background = TextContrast.luminance color + 0.05
            if light then background >= text * TextContrast.minimum
            else text >= background * TextContrast.minimum
        let bound limit at =
            if safe (at limit) then at limit
            else
                let mutable left,right = 0,limit
                while right-left>1 do
                    let mid = (left+right)/2
                    if safe (at mid) then left <- mid else right <- mid
                at left
        if light then
            bound 256 (fun step -> Theme.blend (float step/256.) low tint),high,true
        else
            // Keep the tint's channel differences, but let the real window
            // supply more of its grey. A white backdrop adds the same value
            // to every channel, so bound exactly that contribution.
            let neutral = int (Math.Round(amount*float (min low.R (min low.G low.B))))
            let add value =
                let shift (c:byte) = int c-neutral+value
                Color.FromArgb(shift low.R,shift low.G,shift low.B)
            let limit = min (int (Math.Round(255.0*amount))) (255+neutral-int (max low.R (max low.G low.B)))
            add 0,bound limit add,false

    /// Blend red and blue together in disjoint 16-bit lanes. Fixed-point
    /// weights make the result independent of the bounds of a particular tab.
    let inline private blendPixel (a:int) (b:int) weight =
        let remaining = 256-weight
        let rb = ((a &&& 0x00FF00FF)*remaining + (b &&& 0x00FF00FF)*weight + 0x00800080) >>> 8
        let green = ((a &&& 0x0000FF00)*remaining + (b &&& 0x0000FF00)*weight + 0x00008000) >>> 8
        (a &&& 0xFF000000) ||| (rb &&& 0x00FF00FF) ||| (green &&& 0x0000FF00)

    /// Only keep two interpolated grid rows and a scanline. Scaling a texture
    /// through GDI+ costs more at high DPI and can round differently at seams.
    let private raster (surface:Bitmap) x y step sample =
        let width,height = surface.Width,surface.Height
        let weights = Array.init step (fun i -> (i*256+step/2)/step)
        let align value = -((value%step+step)%step)
        let firstX,firstY = align x,align y
        let row screenY (output:int[]) =
            let mutable previous = sample (x+firstX) screenY
            for start in firstX..step..width-1 do
                let next = sample (x+start+step) screenY
                for i in max 0 start..min (width-1) (start+step-1) do
                    output.[i] <- blendPixel previous next weights.[i-start]
                previous <- next
        let mutable above = Array.zeroCreate<int> width
        let mutable below = Array.zeroCreate<int> width
        let line = Array.zeroCreate<int> width
        let data = surface.LockBits(Rectangle(Point.Empty,surface.Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb)
        try
            row (y+firstY) above
            for start in firstY..step..height-1 do
                row (y+start+step) below
                for j in max 0 start..min (height-1) (start+step-1) do
                    let weight = weights.[j-start]
                    for i in 0..width-1 do
                        line.[i] <- blendPixel above.[i] below.[i] weight
                    Runtime.InteropServices.Marshal.Copy(line,0,IntPtr.Add(data.Scan0,data.Stride*j),width)
                let swap = above
                above <- below
                below <- swap
        finally surface.UnlockBits(data)

    let private texture (layer:GlassLayer) (options:GlassOptions) weight height (bounds:RectangleF) (tint:Color) ink =
        let radius = Dpi.scale options.blurRadius
        let amount = (1.0-float options.tintOpacity/100.0)*weight
        // The live window gets most of the available contrast range. In
        // premultiplied pixels Windows adds 0..through to every channel.
        // The remaining interval carries the low-frequency wallpaper tint.
        let low,high,light = tintRange ink tint amount
        let room = min (int high.R-int low.R) (min (int high.G-int low.G) (int high.B-int low.B))
        let through = min (255-minAlpha) (if light then room*15/16 else room*31/32)
        let alpha = (255-through) <<< 24
        // A diffuse reflection across the strip replaces a hard rim. Shade
        // only away from the ink, keeping both contrast and alpha intact.
        let span = max 1 height
        let top = layer.wallpaper.PreviewCenter.Y-span/2
        // Dark tints may have a channel near zero. Scale the reflection by
        // channel so that one dark component cannot flatten the whole surface.
        let peak = max 1 (int (max low.R (max low.G low.B)))
        let depth (c:byte) =
            if light then min (255-int (max high.R (max high.G high.B))) (room/7)
            else -(int c * min (room/7) peak + peak/2)/peak
        let dr,dg,db = depth low.R,depth low.G,depth low.B
        let channel (a:byte) (b:byte) value shade = int a+((int b-int a-through)*value+127)/255+shade
        let sample x y =
            let c = layer.wallpaper.Sample(x,y,radius)
            let c = if c.IsEmpty then tint else c
            let r,g,b = int c.R,int c.G,int c.B
            let luma = (54*r+183*g+19*b)/256
            let vivid value = min 255 (max 0 (value+(value-luma)/4))
            let row = min span (max 0 (y-top))
            let shade depth = depth*(if light then span-row else row)/span
            alpha ||| (channel low.R high.R (vivid r) (shade dr) <<< 16)
                  ||| (channel low.G high.G (vivid g) (shade dg) <<< 8)
                  ||| channel low.B high.B (vivid b) (shade db)
        let left,top = int (floor bounds.Left),int (floor bounds.Top)
        let w,h = max 1 (int (ceil bounds.Right)-left),max 1 (int (ceil bounds.Bottom)-top)
        use surface = new Bitmap(w,h,PixelFormat.Format32bppPArgb)
        raster surface (layer.origin.X+left) (layer.origin.Y+top) (max 4 (radius/2)) sample
        let brush = new TextureBrush(surface,WrapMode.Tile)
        if left<>0 || top<>0 then brush.TranslateTransform(float32 left,float32 top)
        brush :> Brush

    let brush (a:TabAppearanceInfo) color ink weight (path:GraphicsPath) =
        match a.tabEffects.fill,a.tabEffects.glassLayer with
        | GlassFill options,Some layer when options.tintOpacity<100 && not SystemInformation.HighContrast ->
            texture layer options weight a.tabHeight (path.GetBounds()) color ink
        | _ -> new SolidBrush(color) :> Brush

    /// Unraised slots, gaps and the rest of the bar share one tint.
    let barBrush (a:TabAppearanceInfo) color path =
        match a.tabEffects.glassLayer with
        | Some _ when color=a.tabNormalBgColor ->
            let ink = a.tabEffects.inactiveTextColor |> Option.defaultWith(fun () -> Theme.blend 0.3 color a.tabTextColor)
            brush a color (TextContrast.readable ink color) resting path
        | _ -> new SolidBrush(color) :> Brush

    /// A unified bar fills the gaps around an already rendered strip. Two
    /// layers of glass would make the covered part of the strip nearly opaque.
    let fillBehind (g:Graphics) (a:TabAppearanceInfo) (source:Bitmap) paint =
        if a.tabEffects.glassLayer.IsNone then paint() else
        let width,height = source.Width,source.Height
        use slots = new GraphicsPath()
        let line = Array.zeroCreate<byte> (width*4)
        let data = source.LockBits(Rectangle(Point.Empty,source.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb)
        try
            for y in 0..height-1 do
                Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0,data.Stride*y),line,0,line.Length)
                let mutable x = 0
                while x<width do
                    while x<width && int line.[x*4+3]<minAlpha do x <- x+1
                    let first = x
                    while x<width && int line.[x*4+3]>=minAlpha do x <- x+1
                    if first<x then slots.AddRectangle(Rectangle(first,y,x-first,1))
        finally source.UnlockBits(data)
        let state = g.Save()
        if slots.PointCount>0 then g.SetClip(slots,CombineMode.Exclude)
        paint()
        g.Restore(state)

    /// Preserve the tint and the outside hit mask if Windows cannot blur.
    /// Never show unfiltered background lettering through the title.
    let protect (surface:Bitmap) =
        let width,height = surface.Width,surface.Height
        let line = Array.zeroCreate<int> width
        let data = surface.LockBits(Rectangle(Point.Empty,surface.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb)
        try
            for y in 0..height-1 do
                let row = IntPtr.Add(data.Scan0,y*data.Stride)
                Runtime.InteropServices.Marshal.Copy(row,line,0,width)
                for x in 0..width-1 do
                    if (line.[x] >>> 24 &&& 255)>=minAlpha then line.[x] <- line.[x] ||| 0xFF000000
                Runtime.InteropServices.Marshal.Copy(line,0,row,width)
        finally surface.UnlockBits(data)
