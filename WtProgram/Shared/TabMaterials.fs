namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Windows.Forms

/// Follow the actual tab curves so the ink also fits floating tabs and narrow stacks.
module internal TabSketch =
    let private unitSize() = float32 (Dpi.scaleF 1.0)

    /// Fixed samples keep the strokes still across repaints, hover and drag.
    let private wobble i =
        let n = (i*7919+137) % 997
        float32 ((n*n)%101-50) / 50.f

    /// Side marks share the same span and stay clear of the rounded corners.
    let columnSpan (box:RectangleF) =
        let height = min (16.f*unitSize()) (box.Height*0.6f)
        box.Top+(box.Height-height)/2.f,height

    let frame (g:Graphics) (path:GraphicsPath) (ink:Color) active floating inColumn atStart =
        let box = path.GetBounds()
        let u = unitSize()
        if box.Width>4.f*u && box.Height>4.f*u then
            let state = g.Save()
            try
                g.SmoothingMode <- SmoothingMode.AntiAlias
                use flat = path.Clone() :?> GraphicsPath
                flat.Flatten(null,0.32f*u)
                let points = flat.PathPoints
                // The two sides of a joined or folder tab end at the window.
                // Leave that edge open, but close a floating pill all the way round.
                let line = ResizeArray<PointF>()
                for i in 1..(if floating then points.Length else points.Length-1) do
                    let a,b = points.[i-1],points.[i%points.Length]
                    let dx,dy = b.X-a.X,b.Y-a.Y
                    let steps = max 1 (int (ceil (max (abs dx) (abs dy)/(6.f*u))))
                    for j in 0..steps-1 do
                        let t = float32 j / float32 steps
                        line.Add(PointF(a.X+dx*t,a.Y+dy*t))
                line.Add(if floating then points.[0] else Array.last points)
                let trace seed inset drift width (color:Color) =
                    let sx,sy = 1.f-2.f*inset/box.Width,1.f-2.f*inset/box.Height
                    let stroke = Array.init line.Count (fun i ->
                        let p = line.[i]
                        PointF(box.Left+inset+(p.X-box.Left)*sx+drift*wobble (seed+i),
                               box.Top+inset+(p.Y-box.Top)*sy+drift*wobble (seed+i+51)))
                    use pen = new Pen(color,width,LineJoin=LineJoin.Round)
                    g.DrawLines(pen,stroke)
                trace 1 (0.65f*u) (0.38f*u) (1.15f*u) ink
                trace 38 (1.25f*u) (0.75f*u) (0.72f*u) (Color.FromArgb(172,ink))
                if not active then
                    g.SetClip(path,CombineMode.Intersect)
                    let sign = if atStart then 1.f else -1.f
                    use pen = new Pen(Color.FromArgb(185,ink),0.85f*u)
                    if inColumn then
                        let top,height = columnSpan box
                        let edge = if atStart then box.Left else box.Right
                        let x = edge+sign*1.5f*u
                        for i in 0..3 do
                            let y = top+height*0.27f*float32 i
                            g.DrawLine(pen,x,y,x+sign*(3.2f+0.2f*wobble i)*u,y+height*0.19f)
                    else
                        let edge = if atStart then box.Top else box.Bottom
                        let y = edge + sign*(if floating then 1.7f*u else 0.4f*u)
                        let depth = min (3.6f*u) (box.Height*0.12f)
                        for i in 0..int (box.Width/(6.f*u))-1 do
                            let x = box.Left+(1.5f+6.f*float32 i+0.5f*wobble i)*u
                            g.DrawLine(pen,x,y,x+depth*(1.2f+0.2f*wobble (i+7)),y+sign*depth*(1.f+0.15f*wobble i))
            finally g.Restore state

    let underline (g:Graphics) (color:Color) (left:float32) (right:float32) (y:float32) =
        let u = unitSize()
        if right>left then
            let span = right-left
            use pen = new Pen(color,1.65f*u,StartCap=LineCap.Round,EndCap=LineCap.Round)
            g.DrawBezier(pen,left,y,left+span*0.3f,y-u,left+span*0.7f,y-0.6f*u,right,y+0.4f*u)
            pen.Width <- 0.85f*u
            let steps = max 2 (int (span/(2.f*u)))
            g.DrawLines(pen,Array.init (steps+1) (fun i ->
                PointF(left+span*float32 i/float32 steps,y+(0.45f+0.55f*wobble i)*u)))

/// A strip shares one grain pattern. Only immutable light levels cross group
/// threads, never GDI objects, user colours or screen coordinates.
module TabMaterials =
    let private width,height = 512,64
    let private tau = 2.0*Math.PI

    let private tile seed shade =
        let random = Random(seed)
        let noise() = random.NextDouble()*2.0-1.0
        let grain = Array.init (width*height) (fun _ -> noise())
        Array.init grain.Length (fun i ->
            let x,y = i%width,i/width
            // Long fibres and finer scratches share the direction of the grain.
            let streak step =
                let a = x/step
                let b = (a+1)%(width/step)
                let t = float (x%step)/float step
                grain.[y*width+a*step]*(1.0-t)+grain.[y*width+b*step]*t
            let value = shade (tau*float x/float width) (float y) streak (noise())
            byte (max 0 (min 128 (64+int (round value)))))

    let private steel = lazy (
        tile 219 (fun x y streak noise ->
            let angle = x*3.0 + 0.032*y
            let glint = max 0.0 (cos (angle-1.22))
            19.0*cos angle + 31.0*glint**12.0 + 8.0*sin (5.0*x-0.055*y) +
            10.0*streak 32 + 6.0*streak 8 + 4.0*noise))

    let private timber = lazy (
        tile 567 (fun x y streak noise ->
            // Bend the growth rings around two small elliptical knots.
            let knot centre level =
                let dx = 4.5*sin ((x-centre)*0.5)
                let dy = (y-level)/8.0
                let d = dx*dx+dy*dy
                5.5*dy*exp (-d),exp (-5.5*d)
            let a,k1 = knot 1.54 12.0
            let b,k2 = knot 4.59 22.0
            let wave = 1.65*sin (x*2.0+y*0.085)+0.75*sin (x*5.0-y*0.16)+0.28*sin (x*11.0+y*0.28)
            let ring = (y+wave+a+b)*tau/7.1
            let ridge = max 0.0 (cos (ring+0.65*sin (ring*0.47)))
            9.0*sin (ring*0.44)+5.5*sin (ring+1.8)-22.0*ridge**5.0-
            30.0*(k1+k2)+7.0*streak 16+4.0*streak 4+4.0*noise))

    // Two strands over, two under. The next row advances by one strand.
    let private carbon = lazy (
        let warp,weft = [|-10; 9; 19; 0|],[|-18; -5; 2; -8|]
        Array.init (width*height) (fun i ->
            let x,y = i%width,i/width
            let value = if (x/4+y/4)%4<2 then warp.[x%4] else weft.[y%4]
            byte (64+value)))

    /// Prepare the immutable grain while Appearance opens. The UI thread
    /// still owns every brush and bitmap, including the picker previews.
    let preparePreviews() =
        if not (timber.IsValueCreated && steel.IsValueCreated && carbon.IsValueCreated) then
            Threading.ThreadPool.QueueUserWorkItem(fun _ ->
                timber.Force() |> ignore
                steel.Force() |> ignore
                carbon.Force() |> ignore) |> ignore

    /// The ramp is monotone in every channel. Bound its two ends once,
    /// including for custom colours close to the minimum text contrast.
    let private ramp kind ink (basis:Color) =
        let shade value =
            let channel c delta = max 0 (min 255 (int c+delta))
            let r,g,b =
                match kind with
                | WoodGrain -> value,value*9/10,value*2/3
                | Filmstrip -> value/6,value,value
                | _ -> value,value,value
            Color.FromArgb(channel basis.R r,channel basis.G g,channel basis.B b)
        let light = TextContrast.luminance basis > TextContrast.luminance ink
        let limit sign =
            if (sign>0)=light then 64 else
            let mutable lo,hi = 0,65
            while hi-lo>1 do
                let mid = (lo+hi)/2
                if TextContrast.ratio ink (shade (sign*mid))>=TextContrast.minimum then lo <- mid
                else hi <- mid
            // GDI+ can round a channel one step past the endpoint when an
            // antialiased blueprint arc crosses a grid line of the same shade.
            if kind=Blueprint then max 0 (lo-1) else lo
        let low,high = -(limit -1),limit 1
        fun delta -> shade (min high (max low delta))

    let private grain (source:byte[]) (origin:Point) (shade:int -> Color) (bounds:RectangleF) =
        let colors = Array.init 129 (fun i -> (shade (i-64)).ToArgb())
        let left,top = int (floor bounds.Left),int (floor bounds.Top)
        let tw,th = Dpi.scale width,Dpi.scale height
        let w = max 1 (min tw (int (ceil bounds.Right)-left))
        let h = max 1 (min th (int (ceil bounds.Bottom)-top))
        let position start span count index =
            let p = ((start+index)%span+span)%span*count
            struct (p/span,(p/span+1)%count,p%span*256/span)
        let columns = Array.init w (position (origin.X+left) tw width)
        let line = Array.zeroCreate<int> w
        use surface = new Bitmap(w,h,PixelFormat.Format32bppPArgb)
        let data = surface.LockBits(Rectangle(0,0,w,h),ImageLockMode.WriteOnly,surface.PixelFormat)
        try
            for y in 0..h-1 do
                let struct (row,next,dy) = position (origin.Y+top) th height y
                for x in 0..w-1 do
                    let struct (first,last,dx) = columns.[x]
                    let a = int source.[row*width+first]*(256-dx)+int source.[row*width+last]*dx
                    let b = int source.[next*width+first]*(256-dx)+int source.[next*width+last]*dx
                    line.[x] <- colors.[(a*(256-dy)+b*dy+32768) >>> 16]
                Runtime.InteropServices.Marshal.Copy(line,0,IntPtr.Add(data.Scan0,y*data.Stride),w)
        finally surface.UnlockBits(data)
        let brush = new TextureBrush(surface,WrapMode.Tile)
        brush.TranslateTransform(float32 left,float32 top)
        brush :> Brush

    /// Anchor the crop to the occupied row, independent of the window's alignment.
    let frame (bounds:Rectangle) (a:TabAppearanceInfo) =
        match a.tabEffects.fill with
        | ImageFill(image,((AcrossStrip | RepeatImage) as layout),_) ->
            {a with tabEffects={a.tabEffects with fill=ImageFill(image,layout,bounds)}}
        | _ -> a

    let offset x y (a:TabAppearanceInfo) =
        match a.tabEffects.fill with
        | MaterialFill((Sketch | Decorative _),_) -> a
        | MaterialFill(kind,p) ->
            {a with tabEffects={a.tabEffects with fill=MaterialFill(kind,Point(p.X+x,p.Y+y))}}
        | ImageFill(_,(AcrossStrip | RepeatImage),box) when not box.IsEmpty ->
            frame (Rectangle(box.X-x,box.Y-y,box.Width,box.Height)) a
        | _ -> TabGlass.offset x y a

    /// Linear interpolation in two independent byte lanes, including alpha.
    let inline private mixPixel (a:int) (b:int) t =
        let inline lanes x y =
            (((x &&& 0x00ff00ff)*(256-t)+(y &&& 0x00ff00ff)*t+0x00800080) >>> 8) &&& 0x00ff00ff
        lanes a b ||| (lanes (a >>> 8) (b >>> 8) <<< 8)

    /// Sampling the title and painting the surface must agree on the precise
    /// crop, even where a repeat crosses a tab boundary.
    let private coordinates (image:TabImage) layout (frame:Rectangle) (extent:RectangleF) =
        let box =
            if frame.IsEmpty then extent
            else RectangleF(float32 frame.Left-0.5f,float32 frame.Top-0.5f,float32 frame.Width,float32 frame.Height)
        let sw,sh = image.Size.Width,image.Size.Height
        let repeat = layout=RepeatImage
        let scaleX = float sw/max 1.0 (float box.Width)
        let scaleY = float sh/max 1.0 (float box.Height)
        // Fit paired panoramas to the row height. On very wide rows keep the
        // central subject round and extend only the landscape on either side.
        let panorama = layout=AcrossStrip && image.Side.IsSome
        let scale = if panorama then scaleY elif repeat then max scaleX scaleY else min scaleX scaleY
        let coordinate origin span count extend =
            let offset = if repeat then -0.5 else (float (count-1)-span*scale)*0.5
            let centre = float (count-1)*0.5
            let inner = float count*0.1
            let wing = if extend then (float count*0.5-inner)/(span*scale*0.5-inner) else 1.0
            fun i ->
                let value = (float i-origin)*scale+offset
                let value =
                    if not extend then value
                    elif value<centre-inner then centre-inner+(value-centre+inner)*wing
                    elif value>centre+inner then centre+inner+(value-centre-inner)*wing
                    else value
                let value =
                    if repeat then
                        let period = count*256
                        let p = int (round ((value % float count)*256.0))
                        (p+period)%period
                    else max 0 (min ((count-1)*256) (int (round (value*256.0))))
                let lo = value >>> 8
                let hi = if lo+1<count then lo+1 elif repeat then 0 else lo
                struct (lo,hi,value &&& 255)
        coordinate (float box.Left) (float box.Width) sw (panorama && scaleX<scaleY),
        coordinate (float box.Top) (float box.Height) sh false

    /// An icon has no bold title to help it stand out. Leave more light on its
    /// selected slot. Neutral grey keeps hover between rest and selection on
    /// both white and black photos. Use the same levels for ink and painting.
    let private photoTone active raised onlyIcon =
        if active then struct (0xffffffff,if onlyIcon then 88 else 36)
        elif raised then struct (0xff808080,36)
        else struct (0xff000000,40)

    let inline private photoPixel (pixels:int[]) sw (baseColor:Color) (struct (light,strength))
                                  (struct (l,r,dx)) (struct (a,b,dy)) =
        let first = mixPixel pixels.[a*sw+l] pixels.[a*sw+r] dx
        let last = mixPixel pixels.[b*sw+l] pixels.[b*sw+r] dx
        let pixel = mixPixel first last dy
        let alpha = (pixel >>> 24) &&& 255
        let opaque =
            if alpha=255 then pixel
            else
                // Source channels are already premultiplied.
                let inline channel (bg:byte) shift =
                    min 255 (((pixel >>> shift) &&& 255) + (int bg*(255-alpha)+127)/255)
                0xff000000 ||| (channel baseColor.R 16 <<< 16) ||| (channel baseColor.G 8 <<< 8) ||| channel baseColor.B 0
        // Transparent areas retain the theme's own state colour.
        if alpha=0 then opaque
        else mixPixel opaque light (if alpha=255 then strength else alpha*strength/255)

    type internal PhotoPart = Title | Glyph

    /// A dark backing gives neighbouring titles a consistent light ink even
    /// when the picture alternates between bright highlights and deep shadows.
    /// Check the chosen ink against the brightest possible composite.
    let internal titleBackground = Color.FromArgb(176,Color.Black)
    let private brightestTitle =
        let level = 255-int titleBackground.A
        TextContrast.luminance (Color.FromArgb(level,level,level))

    let internal photoInk (image:TabImage) layout frame extent color active raised onlyIcon (region:Rectangle) ink part =
        let column,row = coordinates image layout frame extent
        let tone = photoTone active raised onlyIcon
        let nx,ny = min 31 (max 1 (region.Width/3)),min 7 (max 1 (region.Height/2))
        let pixels,sw = image.Pixels,image.Size.Width
        let rows = Array.init ny (fun i -> row (region.Y+(2*i+1)*region.Height/(ny*2)))
        let mutable low,high,balance = 1.0,0.0,0.0
        // Once a title needs a backing, the rest of the picture cannot change its ink.
        let mutable x = 0
        while x<nx && (part=Glyph || high<=low) do
            let u = column (region.X+(2*x+1)*region.Width/(nx*2))
            for v in rows do
                let pixel = photoPixel pixels sw color tone u v
                let level = TextContrast.luminance (Color.FromArgb pixel)
                low <- min low level
                high <- max high level
                // Bound very bright highlights so one glint cannot flip a dark title area.
                balance <- balance + min 1.0 (max -1.0 ((level-0.179)*6.0))
            x <- x+1
        let lightness = TextContrast.luminance ink
        let target = TextContrast.minimum
        // Flat and fully transparent areas already have a predictable background.
        // Only small glyphs such as Close still need an edge on a busy picture.
        if part=Title && high>low then
            let readable = (lightness+0.05)/(brightestTitle+0.05)>=target
            (if readable then ink else Color.White),Some titleBackground
        elif (lightness+0.05)/(high+0.05)>=target || (low+0.05)/(lightness+0.05)>=target then ink,None
        elif (low+0.05)/0.05>=target then Color.Black,None
        elif 1.05/(high+0.05)>=target then Color.White,None
        elif balance>=0.0 then Color.Black,Some(Color.FromArgb(156,Color.White))
        else Color.White,Some(Color.FromArgb(168,Color.Black))

    let private photo (image:TabImage) layout frame extent (path:GraphicsPath) color tone =
        let bounds = path.GetBounds()
        let left,top = int (floor bounds.Left),int (floor bounds.Top)
        let w,h = max 1 (int (ceil bounds.Right)-left),max 1 (int (ceil bounds.Bottom)-top)
        let column,row = coordinates image layout frame extent
        let columns = Array.init w (fun x -> column (left+x))
        let pixels,sw = image.Pixels,image.Size.Width
        let line = Array.zeroCreate<int> w
        use surface = new Bitmap(w,h,PixelFormat.Format32bppPArgb)
        let data = surface.LockBits(Rectangle(0,0,w,h),ImageLockMode.WriteOnly,surface.PixelFormat)
        try
            for y in 0..h-1 do
                let v = row (top+y)
                for x in 0..w-1 do
                    line.[x] <- photoPixel pixels sw color tone columns.[x] v
                Runtime.InteropServices.Marshal.Copy(line,0,IntPtr.Add(data.Scan0,y*data.Stride),w)
        finally surface.UnlockBits(data)
        let brush = new TextureBrush(surface,WrapMode.Tile)
        brush.TranslateTransform(float32 left,float32 top)
        brush :> Brush

    let private grid (origin:Point) (shade:int -> Color) =
        let side = Dpi.scale 35
        use tile = new Bitmap(side,side,PixelFormat.Format32bppPArgb)
        use g = Graphics.FromImage(tile)
        g.Clear(shade 0)
        let direction = if Theme.darkBar (shade 0) then 1 else -1
        use minor = new SolidBrush(shade (direction*12))
        use major = new SolidBrush(shade (direction*26))
        for i in 4 .. -1 .. 0 do
            let x = Dpi.scale (7*i)
            let line = if i=0 then major else minor
            let thickness = Dpi.scale 1
            g.FillRectangle(line,x,0,thickness,side)
            g.FillRectangle(line,0,x,side,thickness)
        let brush = new TextureBrush(tile,WrapMode.Tile)
        brush.TranslateTransform(float32 (-origin.X),float32 (-origin.Y))
        brush :> Brush

    /// Offsets from the selected colour, including two narrow reflections.
    /// Each channel stays inside the same contrast limits as the grain.
    let private foil =
        [| 0.f,-25,-7,-5; 0.14f,5,-27,0; 0.19f,39,7,0; 0.24f,26,-31,-5
           0.33f,63,-40,-30; 0.46f,64,15,-64; 0.51f,58,31,-24
           0.62f,3,29,-31; 0.78f,-46,-1,-11; 1.f,11,-39,0 |]
    let private foilStops = foil |> Array.map(fun (t,_,_,_) -> t)

    let private gradient (bounds:RectangleF) (angle:float32) positions (colours:Color[]) =
        let brush = new LinearGradientBrush(bounds,colours.[0],Array.last colours,angle)
        brush.WrapMode <- WrapMode.TileFlipXY
        brush.InterpolationColors <- ColorBlend(Positions=positions,Colors=colours)
        brush :> Brush

    let private surface kind origin active (shade:int -> Color) (bounds:RectangleF) =
        match kind with
        | BrushedMetal -> grain steel.Value origin shade bounds
        | WoodGrain -> grain timber.Value origin shade bounds
        | CarbonFiber ->
            let subtle = active || not (Theme.darkBar (shade 0))
            grain carbon.Value origin (fun i -> shade (if subtle then i/2 else i)) bounds
        | Blueprint -> grid origin shade
        | Sketch | Decorative _ -> new SolidBrush(shade 0) :> Brush
        | _ when bounds.Width<1.f || bounds.Height<1.f -> new SolidBrush(shade 0) :> Brush
        | HolographicFoil ->
            let tint v = shade (if active then v else v/6)
            let colors = foil |> Array.map(fun (_,r,g,b) ->
                Color.FromArgb(int (tint r).R,int (tint g).G,int (tint b).B))
            gradient bounds 23.f foilStops colors
        | Filmstrip ->
            let strength = if active then 33 else 7
            gradient bounds 8.f [|0.f;0.39f;0.78f;1.f|]
                [|shade -strength;shade strength;shade 0;shade -strength|]

    /// These details belong to a single tab. A shared bar only needs the base fill.
    let private details (g:Graphics) (path:GraphicsPath) (bounds:RectangleF) kind text (shade:int -> Color) =
        let direction = if Theme.darkBar (shade 0) then 1 else -1
        let state = g.Save()
        try
            g.SetClip(path,CombineMode.Intersect)
            match kind with
            | Blueprint ->
                use pen = new Pen(shade (direction*38),float32 (Dpi.scale 1))
                g.SmoothingMode <- SmoothingMode.AntiAlias
                for size in [14;24;45] do
                    let r = float32 (Dpi.scale size)
                    if r<bounds.Width then
                        g.DrawArc(pen,bounds.Right-r,bounds.Bottom-r,2.f*r,2.f*r,180.f,90.f)
            | Filmstrip ->
                // Keep the sprocket holes clear of titles on short rows.
                let h = int bounds.Height
                let hole = min (Dpi.scale 3) (h/11)
                if hole>0 then
                    let inset = min (Dpi.scale 2) (h/16)
                    let top = int (ceil bounds.Top)+inset
                    let bottom = int (ceil bounds.Bottom)-inset-hole
                    let pitch,w = Dpi.scale 11,Dpi.scale 6
                    let count = int bounds.Width/pitch
                    let start = int (ceil bounds.Left)+(int bounds.Width-count*pitch+pitch-w)/2
                    // Match the stock's hue. If the title has just enough
                    // contrast already, take the holes away from the ink.
                    let stock = shade 0
                    let tint = Theme.blend 0.38 text stock |> TextContrast.readableBackground text
                    let perforation =
                        if TextContrast.ratio tint stock>=1.35 then tint
                        else Theme.blend 0.6 (if Theme.darkBar stock then Color.Black else Color.White) stock
                             |> TextContrast.readableBackground text
                    use ink = new SolidBrush(perforation)
                    g.SmoothingMode <- SmoothingMode.None
                    g.PixelOffsetMode <- PixelOffsetMode.Half
                    for i in 0..count-1 do
                        let x = start+i*pitch
                        g.FillRectangle(ink,x,top,w,hole)
                        g.FillRectangle(ink,x,bottom,w,hole)
            | _ -> ()
        finally g.Restore(state)

    let paint (g:Graphics) (path:GraphicsPath) (a:TabAppearanceInfo) color ink active raised onlyIcon extent =
        match a.tabEffects.fill with
        | ImageFill(image,layout,frame) ->
            use brush = photo image layout frame (Option.defaultWith path.GetBounds extent) path color (photoTone active raised onlyIcon)
            g.FillPath(brush,path)
        | MaterialFill(kind,origin) ->
            let shade = ramp kind ink color
            let bounds =
                match kind,extent with
                | (HolographicFoil | Blueprint | Filmstrip),Some frame -> frame
                | _ -> path.GetBounds()
            use brush = surface kind origin active shade bounds
            g.FillPath(brush,path)
            if kind=Blueprint || kind=Filmstrip then details g path bounds kind ink shade
        | _ -> ()

    /// The strip and its end cap share a backing even when the sheets alternate.
    let motifBar motif (a:TabAppearanceInfo) =
        match motif with
        | TabMotif.Cassette | TabMotif.MagicCards -> a.tabBorderColor
        | TabMotif.Stitch when Theme.darkBar a.tabNormalBgColor -> a.tabBorderColor
        | TabMotif.Sticky | TabMotif.Comic ->
            let active = a.tabActiveBgColor
            if TextContrast.luminance active<0.5 then Theme.blend 0.90 (Color.FromRGB 0x191A1E) active
            else Theme.blend 0.92 (Color.FromRGB 0xEEECE9) active
        | _ -> a.tabNormalBgColor

    let barBrush (a:TabAppearanceInfo) color (path:GraphicsPath) =
        match a.tabEffects.fill with
        | ImageFill(image,((AcrossStrip | RepeatImage) as layout),frame)
            when not frame.IsEmpty && color=a.tabNormalBgColor && not SystemInformation.HighContrast ->
            photo image layout frame (path.GetBounds()) path color (photoTone false false false)
        | MaterialFill(Decorative motif,_) when color=a.tabNormalBgColor && not SystemInformation.HighContrast ->
            new SolidBrush(motifBar motif a) :> Brush
        | MaterialFill(kind,p) when color=a.tabNormalBgColor && not SystemInformation.HighContrast ->
            let ink = defaultArg a.tabEffects.inactiveTextColor (Theme.blend 0.3 color a.tabTextColor)
            surface kind p false (ramp kind (TextContrast.readable ink color) color) (path.GetBounds())
        | _ -> TabGlass.barBrush a color path
