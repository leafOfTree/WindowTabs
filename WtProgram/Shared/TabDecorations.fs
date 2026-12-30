namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D

/// Motifs use the same paths for painting, previews and hit testing. Only the
/// decoration follows the attached edge. Titles and application icons stay upright.
module internal TabDecorations =
    let private unitSize() = float32 (Dpi.scaleF 1.0)

    /// Anchor alternating sheets and leather panels to slots, not screen pixels.
    let forSlot index (a:TabAppearanceInfo) =
        match a.tabEffects.fill with
        | MaterialFill(Decorative (TabMotif.Sticky | TabMotif.Comic),_) when index%3=2 ->
            {a with tabNormalBgColor=a.tabBorderColor}
        | MaterialFill(Decorative TabMotif.Stitch,_) when index%3=2 && Theme.darkBar a.tabNormalBgColor ->
            {a with tabNormalBgColor=Theme.blend 0.48 a.tabActiveBgColor a.tabBorderColor}
        | _ -> a

    let private corner motif =
        match motif with
        | TabMotif.Neon | TabMotif.Stitch | TabMotif.MagicCards -> 6.f
        | TabMotif.Cassette | TabMotif.Ink | TabMotif.LCD -> 4.f
        | _ -> 0.f

    let private polygon (points:PointF[]) =
        let path = new GraphicsPath()
        path.AddPolygon(points)
        path

    let shape motif (box:RectangleF) column atStart style =
        let u = unitSize()
        let w,h = box.Width,box.Height
        let d = min (min (w/4.f) (h/3.f)) (7.f*u)
        let floating = style=FloatingTabs
        let point x y =
            let x = if column && not atStart then w-x else x
            let y = if not column && atStart then h-y else y
            PointF(box.X+x,box.Y+y)
        match motif with
        | TabMotif.Pixel ->
            let s = min (2.f*u) (d/3.f)
            let steps p =
                [|p 0.f (3.f*s); p s (3.f*s); p s s; p (3.f*s) s; p (3.f*s) 0.f
                  p (w-3.f*s) 0.f; p (w-3.f*s) s; p (w-s) s; p (w-s) (3.f*s); p w (3.f*s)|]
            let foot = if floating then steps (fun x y -> point (w-x) (h-y)) else [|point w h;point 0.f h|]
            polygon (Array.append (steps point) foot)
        | TabMotif.Sticky ->
            polygon [|point 0.f d; point (d*0.55f) 0.f; point (w-d) 0.f; point w d; point w h; point 0.f h|]
        | TabMotif.Crystal ->
            let cut = if floating then d*0.65f else 0.f
            polygon [|point 0.f (h-cut); point 0.f d; point d 0.f; point (w-d) 0.f
                      point w d; point w (h-cut); point (w-cut) h; point cut h|]
        | TabMotif.Comic ->
            let d = if column then d*0.55f else d
            polygon [|point 0.f h; point (d*0.65f) (d*0.7f); point (1.4f*d) 0.f
                      point w 0.f; point (w-0.65f*d) (h-0.7f*d); point (w-1.4f*d) h|]
        | TabMotif.Stitch | TabMotif.Ink | TabMotif.MagicCards when style=FolderTabs ->
            let path = new GraphicsPath()
            let r = min (u*corner motif) (min w h*0.45f)
            path.AddLine(point 0.f h,point 0.f r)
            path.AddBezier(point 0.f r,point 0.f (0.45f*r),point (0.45f*r) 0.f,point r 0.f)
            path.AddLine(point r 0.f,point (w-r) 0.f)
            path.AddBezier(point (w-r) 0.f,point (w-0.45f*r) 0.f,point w (0.45f*r),point w r)
            path.AddLine(point w r,point w h)
            path.CloseFigure()
            path
        | _ -> DrawingPaths.rounded box (u*corner motif)

    let private stroke (g:Graphics) path (color:Color) width =
        use pen = new Pen(color,width,LineJoin=LineJoin.Round)
        g.DrawPath(pen,path)

    let private line (g:Graphics) (color:Color) width (x:float32) (y:float32) (r:float32) (b:float32) =
        use pen = new Pen(color,width)
        g.DrawLine(pen,x,y,r,b)

    let private wash (g:Graphics) (path:GraphicsPath) (box:RectangleF) (start:Color) (finish:Color) angle =
        use brush = new LinearGradientBrush(box,start,finish,(angle:float32))
        g.FillPath(brush,path)

    let private alpha (a:int) (c:Color) = Color.FromArgb(a,c)
    let private white n = alpha n Color.White
    let private black n = alpha n Color.Black

    /// x runs along the edge, y measures inwards. A column only has one row's
    /// height for a mark even when the title has plenty of space.
    let private edgePoint column atStart w h x y =
        if column then PointF((if atStart then y else w-y),x)
        else PointF(x,(if atStart then y else h-y))

    let private paperFold (g:Graphics) (box:RectangleF) column atStart fill =
        let w,h = box.Width,box.Height
        let d = min 7.f (min (w/4.f) (h/3.f))
        let p x y =
            PointF((if column && not atStart then x else w-x),
                   (if not column && atStart then h-y else y))
        for i in 1..3 do
            let offset = float32 i*0.8f
            use shade = new SolidBrush(black 54)
            g.FillPolygon(shade,[|p (d+offset) 0.f;p (d-1.f+offset) (d+offset);p 0.f d|])
        use light = new LinearGradientBrush(p d 0.f,p 0.f d,Theme.blend 0.25 Color.White fill,Theme.blend 0.83 Color.White fill)
        g.FillPolygon(light,[|p d 0.f;p (d-1.4f) (d+0.3f);p 0.f d|])
        use crease = new Pen(white 185,0.7f)
        g.DrawLine(crease,p d 0.f,p 0.f d)

    let private facets (g:Graphics) (path:GraphicsPath) (box:RectangleF) (accent:Color) active =
        let w,h = box.Width,box.Height
        let depth = min 3.6f (min w h*0.14f)
        use prism = new LinearGradientBrush(box,Color.White,Color.White,15.f)
        prism.InterpolationColors <-
            ColorBlend(Positions=[|0.f;0.15f;0.24f;0.52f;0.66f;0.71f;0.87f;1.f|],
                       Colors=[|accent;white 235;alpha 162 accent;alpha 220 accent
                                Color.FromRGB 0xE790FF;white 255;Color.Cyan;accent|])
        stroke g path (white 80) (depth*3.f)
        stroke g path (white 239) (depth*2.f)
        use bevel = new Pen(prism,depth*1.65f)
        g.DrawPath(bevel,path)
        // Connect the vertices of each cut to the inset glass face.
        use edge = new Pen(white (if active then 248 else 180),0.8f)
        for p in path.PathPoints do
            let dx = if p.X<w/2.f then depth else -depth
            let dy = if p.Y<h/2.f then depth else -depth
            g.DrawLine(edge,p,PointF(p.X+dx,p.Y+dy))

    let private inkWash (g:Graphics) (point:float32 -> float32 -> PointF) length depth active (ink:Color) (accent:Color) =
        if active then
            let p x y = point (length*x) (depth*y)
            use brush = new SolidBrush(accent)
            use swipe = new GraphicsPath()
            swipe.AddBezier(p 0.09f 0.28f,p 0.26f 1.12f,p 0.62f 1.24f,p 0.91f 0.76f)
            swipe.AddBezier(p 0.91f 0.76f,p 0.63f 0.95f,p 0.34f 0.49f,p 0.09f 0.28f)
            g.FillPath(brush,swipe)
            use hair = new Pen(alpha 196 accent,0.55f)
            g.DrawBezier(hair,p 0.15f 0.22f,p 0.32f 0.45f,p 0.44f 0.55f,p 0.76f 0.61f)
            g.DrawLine(hair,p 0.19f 0.63f,p 0.36f 1.02f)
        else
            // Staggered ink densities give two ridges without painting under the title.
            for layer in 0..1 do
                let steps = max 8 (int(length/1.4f))
                let ridge =
                    [| yield point 0.f 0.f
                       for i in 0..steps do
                           let x = length*float32 i/float32 steps
                           let peak = abs (sin (x/length*6.28f+float32 layer*0.9f))
                           let y = sin (x*0.73f)*0.10f + sin (x*2.1f)*0.09f
                           yield point x (depth*(0.38f+peak*0.95f-0.28f*float32 layer+y))
                       yield point length 0.f |]
                use brush = new LinearGradientBrush(point 0.f 0.f,point 0.f (depth*1.6f),alpha 19 ink,alpha 120 ink)
                g.FillPolygon(brush,ridge)

    /// Let the casing show through so paired corners stay quiet between adjacent tabs.
    let private screws (g:Graphics) (box:RectangleF) column shell =
        let r = min (if column then 1.1f else 1.35f) (box.Height*0.06f)
        let inset = if column then 2.6f else 3.3f
        use face = new SolidBrush(if Theme.darkBar shell then white 51 else black 54)
        use slot = new Pen(black 112,0.55f)
        let d = r*0.48f
        for x in [inset;box.Width-inset] do
            for y in [3.5f;box.Height-3.5f] do
                g.FillEllipse(face,x-r,y-r,2.f*r,2.f*r)
                g.DrawLine(slot,x-d,y+d,x+d,y-d)

    /// The label stays upright when a maximized window reverses the tab's attached edge.
    let private cassette (g:Graphics) (path:GraphicsPath) (box:RectangleF) paper shell accent active =
        let u = unitSize()
        let w,h = box.Width,box.Height
        let dark = Theme.darkBar shell
        let highlight = if dark then 0.16 else 0.55
        let top = Theme.blend highlight Color.White shell
        let bottom = Theme.blend 0.32 Color.Black shell
        wash g path box top bottom 90.f
        stroke g path (black 178) 1.45f
        use lip = DrawingPaths.rounded (RectangleF.Inflate(box,-1.1f,-1.1f)) 3.f
        stroke g lip (white (if active then 145 else 82)) 0.65f

        let side = min 6.3f (w*0.15f)
        let head = min 3.8f (h*0.12f)
        let foot = min 2.4f (h*0.085f)
        let label = RectangleF(side,head,w-2.f*side,h-head-foot)
        use cutout = DrawingPaths.rounded label 1.65f
        stroke g cutout (black 160) 1.7f
        wash g cutout label (Theme.blend 0.22 Color.White paper) (Theme.blend 0.035 Color.Black paper) 90.f
        // Snap the three bands to device rows so short tabs retain distinct colours.
        let state = g.Save()
        g.SetClip(cutout,CombineMode.Intersect)
        g.SmoothingMode <- SmoothingMode.None
        let rows = max 3 (int (round (min 6.f (h*0.19f)*u)))
        let edge = round (label.Bottom*u)
        let band first last (color:Color) =
            use brush = new SolidBrush(color)
            g.FillRectangle(brush,label.X,(edge-float32 last)/u,label.Width,float32 (last-first)/u)
        let red = (rows+2)/3
        let orange = (rows*2+1)/3
        band 0 red accent
        band red orange (Color.FromRGB 0xFF7900)
        band orange rows (Color.FromRGB 0xFFCE24)
        g.Restore(state)
        if w>16.f then screws g box false shell

    // Cache only colours, so repaints do not re-read the icon or keep it alive.
    let private cardColors = Runtime.CompilerServices.ConditionalWeakTable<Icon,Color * Color>()
    let private cardFrame (icon:Icon) =
        if isNull icon then Color.SlateGray,Color.SlateGray else
        cardColors.GetValue(icon,fun source ->
            use image = new Bitmap(32,32)
            do
                use g = Graphics.FromImage(image)
                g.DrawIcon(source,Rectangle(Point.Empty,image.Size))
            let first,second = MagicCardStyle.frameColors image
            MagicCardStyle.mute first,MagicCardStyle.mute second)

    /// Keep the stamp between the caption and the close target. Icon-only
    /// slots and long titles retain the weave without the ornament.
    let private cardBack (g:Graphics) (panel:RectangleF) fill ink dark titleRight closeLeft =
        let foil = Color.FromRGB (if dark then 0xF0D8A3 else 0x865121)
        let tint = TextContrast.readableBackground ink (Theme.blend 0.5 foil fill)
        use weave = new HatchBrush(HatchStyle.DiagonalCross,alpha 43 tint,Color.Transparent)
        use grain = new HatchBrush(HatchStyle.Percent20,white 13,black 5)
        g.FillRectangle(weave,panel)
        g.FillRectangle(grain,panel)
        let right = closeLeft-1.f
        let room = right-titleRight-1.f
        let r = min (min 12.f (panel.Height*0.39f)) (room/5.4f)
        if titleRight>panel.Left && r>=4.f then
            let cx = right-2.7f*r
            let cy = panel.Top+panel.Height/2.f
            let opacity = min 170 (int (room*5.f))
            use stamp = new GraphicsPath()
            let circle size =
                let d = r*size
                stamp.AddEllipse(cx-d,cy-d,d*2.f,d*2.f)
            circle 0.81f
            circle 1.f
            for sx in [-1.f;1.f] do
                for sy in [-1.f;1.f] do
                    let p u v = PointF(cx+sx*r*u,cy+sy*r*v)
                    stamp.StartFigure()
                    stamp.AddBezier(p 0.f 1.f,p 1.f 1.f,p 0.98f 0.f,p 2.25f 0.f)
                    stamp.AddBezier(p 2.25f 0.f,p 1.65f 0.f,p 1.52f 0.95f,p 1.04f 0.95f)
                    stamp.AddBezier(p 1.04f 0.95f,p 1.93f 0.95f,p 2.09f 0.28f,p 2.7f 0.f)
                    stamp.StartFigure()
                    stamp.AddLine(p 0.f 0.73f,p 0.19f 0.19f)
                    stamp.AddLine(p 0.19f 0.19f,p 0.73f 0.f)
            let state = g.Save()
            g.TranslateTransform(0.f,0.65f)
            stroke g stamp (if dark then black (opacity/2) else white (opacity*3/4)) 0.9f
            g.Restore state
            stroke g stamp (alpha opacity tint) 0.8f
            use jewel = new SolidBrush(alpha opacity tint)
            g.FillEllipse(jewel,cx-r*0.13f,cy-r*0.13f,r*0.26f,r*0.26f)

    let private draw (g:Graphics) motif (path:GraphicsPath) (box:RectangleF) fill ink border accent active column atStart icon (iconRight,titleRight,closeLeft) =
        let w,h = box.Width,box.Height
        let shade amount color = Theme.blend amount color fill |> TextContrast.readableBackground ink
        let tone a b = wash g path box (shade a Color.White) (shade b Color.Black) 90.f
        let outline = stroke g path
        let inset n = RectangleF.Inflate(box,-n,-n)
        let length = if column then h else w
        let point = edgePoint column atStart w h
        let depth = min 5.f (min (w/5.f) (h*0.16f))
        let band color width y margin =
            use pen = new Pen((color:Color),width)
            g.DrawLine(pen,point margin y,point (length-margin) y)
        match motif with
        | TabMotif.Pixel ->
            use frame = new Pen((if active && not (Theme.darkBar border) then accent else border),3.4f)
            g.DrawPath(frame,path)
            g.SmoothingMode <- SmoothingMode.None
            band (if active then accent else white 165) 1.2f ((if column then w else h)-2.3f) 6.f
            if active then
                // Fit whole squares between the stepped corners, even at fractional DPI.
                let side =
                    if column then float32 (Dpi.scale 2) / unitSize()
                    else max 1.f (depth/2.f)
                let count = if column then max 0 (int ((length-12.f)/side)) else int (length/side)-4
                let start = if column then (length-float32 count*side)/2.f else 2.f*side
                let check = if Theme.darkBar border then accent else Color.FromRGB 0xEA77FF
                use brush = new SolidBrush(check)
                for i in 0..count-1 do
                    let offset = start+float32 i*side
                    let a = point offset (float32 (i%2)*side+1.f)
                    let b = point (offset+side) (float32 (1+i%2)*side+1.f)
                    g.FillRectangle(brush,min a.X b.X,min a.Y b.Y,side,side)
        | TabMotif.Sticky ->
            tone 0.13 0.07
            use paper = new HatchBrush(HatchStyle.Percent20,black 11,Color.Transparent)
            g.FillPath(paper,path)
            outline (alpha 125 accent) 1.3f
            band (white 155) 0.8f ((if column then w else h)-1.f) 1.f
            band (black 45) 2.2f 1.1f 0.f
            band (black 89) 0.8f 0.5f 0.f
            paperFold g box column atStart fill
        | TabMotif.Crystal ->
            tone 0.21 0.06
            let edge = if active then accent else border
            facets g path box edge active
            outline edge 1.3f
        | TabMotif.LCD ->
            use grid = new HatchBrush(HatchStyle.SmallGrid,alpha 28 ink,Color.Transparent)
            g.FillPath(grid,path)
            outline (black 142) 7.f
            outline border 5.f
            outline (black 125) 1.3f
            use inner = DrawingPaths.rounded (inset 2.f) 2.3f
            stroke g inner (if active then accent else white 125) 1.1f
        | TabMotif.Stitch ->
            tone 0.09 0.10
            use leather = new HatchBrush(HatchStyle.Percent20,black 27,Color.Transparent)
            g.FillPath(leather,path)
            outline (white 70) 4.f
            outline border 1.8f
            use seam = DrawingPaths.rounded (inset 3.2f) 3.5f
            use thread = new Pen(accent,1.f,DashPattern=[|3.3f;2.2f|],DashCap=DashCap.Round)
            stroke g seam (black 135) 1.95f
            g.DrawPath(thread,seam)
        | TabMotif.Ink ->
            inkWash g point length (if column then min 3.6f depth else depth) active ink accent
            if active && w>=44.f && h>=18.f then
                let side = min (if column then 5.f else 7.f) (h*0.22f)
                // Leave a sliver of paper between the seal and the irregular corner.
                let x = if column && not atStart then 2.4f else w-side-2.4f
                let y = if column then 3.5f elif atStart then h-side-2.4f else 2.4f
                let p a b = PointF(x+side*a,y+side*b)
                use stamp = new Pen(accent,0.95f)
                g.DrawRectangle(stamp,x,y,side,side)
                g.DrawLines(stamp,[|p 0.44f 0.2f;p 0.24f 0.3f;p 0.24f 0.76f;p 0.43f 0.64f|])
                g.DrawLines(stamp,[|p 0.55f 0.8f;p 0.55f 0.25f;p 0.8f 0.25f;p 0.8f 0.64f|])
        | TabMotif.Win95 ->
            g.SmoothingMode <- SmoothingMode.None
            let lit = Theme.blend 0.85 Color.White fill
            let bevel n a b =
                line g a 1.f n (h-n) n n
                line g a 1.f n n (w-n) n
                line g b 1.f (w-n) n (w-n) (h-n)
                line g b 1.f (w-n) (h-n) n (h-n)
            if active then
                use dots = new HatchBrush(HatchStyle.Percent50,shade 0.14 Color.White,Color.Transparent)
                g.FillPath(dots,path)
                bevel 0.5f border lit
                bevel 1.5f (black 120) (white 93)
                use focus = new Pen(ink,1.f,DashStyle=DashStyle.Dot)
                g.DrawRectangle(focus,3.5f,3.5f,w-7.f,h-7.f)
            else
                bevel 0.5f lit border
                bevel 1.5f (white 138) (black 110)
        | TabMotif.Comic ->
            use dots = new Pen(alpha 134 accent,1.3f,DashPattern=[|0.1f;2.6f|],DashCap=DashCap.Round)
            for i in 0..int (h/2.f) do
                let y = float32 i*2.f
                dots.Color <- alpha (if min y (h-y)<=depth*1.25f then 120 else 14) accent
                g.DrawLine(dots,float32 (i%2)*1.75f,y,w,y)
            band accent 2.9f 1.4f 0.f
            outline accent (if active then 4.6f else 3.7f)
        | TabMotif.Cassette when not column ->
            cassette g path box fill border accent active
        | TabMotif.Cassette ->
            let shell = if active then Theme.blend 0.13 Color.White border else border
            tone 0.085 0.025
            outline shell 8.f
            outline (black 135) 1.5f
            use label = DrawingPaths.rounded (inset 3.5f) 1.8f
            stroke g label (white 167) 0.9f
            let pitch = min 1.1f (depth/3.f)
            let margin = min 6.5f (length/4.f)
            for i,color in List.indexed [accent;Color.FromRGB 0xFF8617;Color.FromRGB 0xFFCF33] do
                band color (pitch+0.15f) (1.15f+pitch*(float32 i+0.5f)) margin
            if w>16.f then screws g box true shell
        | TabMotif.MagicCards ->
            let first,second = cardFrame icon
            let rim = min 4.4f (min w h*0.145f)
            // The maximized row still needs the full icon height. Keep the
            // coloured shoulders and narrow just the top and bottom rails.
            let rail = min rim (max 1.5f ((h-14.f)*0.34f))
            let dark = Theme.darkBar fill
            let light = if dark then accent else MagicCardStyle.cyan
            use frame = MagicCardStyle.tint box first second
            g.FillPath(frame,path)
            outline border (if active then 4.f else 2.6f)
            use bevel = MagicCardStyle.bevel box
            use lip = new Pen(bevel,0.9f)
            use cut = DrawingPaths.rounded (inset 1.4f) 4.6f
            g.DrawPath(lip,cut)
            let panel = RectangleF.Inflate(box,-rim,-rail)
            use paper = DrawingPaths.rounded panel (max 1.5f (6.f-rim))
            wash g paper panel (shade (if dark then 0.065 else 0.16) Color.White) (shade 0.09 Color.Black) 90.f
            let state = g.Save()
            g.SetClip(paper,CombineMode.Intersect)
            cardBack g panel fill ink dark titleRight closeLeft
            // The icon sits on its own shield. Follow the actual icon edge so
            // the point stops in the gap before the title at any tab height.
            if iconRight>panel.Left && iconRight+6.f<panel.Right then
                let tip = iconRight+3.2f
                let shoulder = tip-min 3.2f (panel.Height*0.18f)
                let top,bottom = panel.Top,panel.Bottom
                use shield = polygon [|PointF(0.f,top);PointF(shoulder,top);PointF(tip,h/2.f)
                                       PointF(shoulder,bottom);PointF(0.f,bottom)|]
                if dark then
                    wash g shield panel (Theme.blend 0.48 first (Color.FromRGB 0x364059))
                         (Theme.blend 0.24 second (Color.FromRGB 0x0C0D1C)) 90.f
                else
                    wash g shield panel (Theme.blend 0.22 first Color.White) (Theme.blend 0.48 second fill) 90.f
                stroke g shield (black 195) 2.6f
                stroke g shield (if active then light else Color.FromRGB 0xE5CD99) 1.f
            g.Restore state
            stroke g paper (black 200) 0.95f
            if rail>2.6f then
                use inside = DrawingPaths.rounded (RectangleF.Inflate(panel,-0.7f,-0.7f)) (max 1.f (5.3f-rim))
                stroke g inside (alpha (if dark then 72 else 130) (Color.FromRGB 0xFFF0C8)) 0.75f
            if active then
                outline (alpha 95 (if dark then light else accent)) (min 5.f (rail*2.f))
                outline light (min 2.9f (rail*1.55f))
                outline (Theme.blend 0.65 Color.White light) 0.95f
        | TabMotif.Neon ->
            let light = if active then accent else border
            for width,opacity in [16.f,18;12.f,32;9.f,49;7.f,78;5.f,125] do
                outline (alpha opacity light) (min (min w h*0.78f) width)
            outline light 4.1f
            use tube = DrawingPaths.rounded (inset 1.6f) 4.4f
            stroke g tube (if active then Color.White else white 229) 0.9f

    /// Confine the glow and the paper shadow to the visible strip behind a raised tab.
    let underlay (g:Graphics) bar (path:GraphicsPath) motif border accent active =
        let u = unitSize()
        let state = g.Save()
        try
            g.SetClip((bar:GraphicsPath),CombineMode.Intersect)
            match motif with
            | TabMotif.MagicCards when active ->
                for width,opacity in [9.f,30;5.f,70;2.f,120] do
                    stroke g path (alpha opacity MagicCardStyle.cyan) (width*u)
            | TabMotif.Neon ->
                let light = if active then accent else border
                for width,opacity in [10.f,37;6.f,59;3.f,100] do
                    stroke g path (alpha opacity light) (width*u)
            | TabMotif.Sticky | TabMotif.Comic ->
                g.TranslateTransform(0.8f*u,1.3f*u)
                use shadow = new SolidBrush(black (if motif=TabMotif.Comic then 160 else 55))
                g.FillPath(shadow,path)
            | _ -> ()
        finally g.Restore state

    /// Work in logical pixels even for a swatch. Tiny animated slots keep the
    /// base fill until there is enough room for a frame.
    let paint (g:Graphics) (path:GraphicsPath) motif fill ink border accent active column atStart icon (iconRight,titleRight,closeLeft) =
        let bounds = path.GetBounds()
        let u = unitSize()
        if bounds.Width>=10.f*u && bounds.Height>=10.f*u then
            if motif=TabMotif.Ink then TabSketch.frame g path border true true false false
            let state = g.Save()
            try
                g.SmoothingMode <- SmoothingMode.AntiAlias
                g.SetClip(path,CombineMode.Intersect)
                g.TranslateTransform(bounds.Left,bounds.Top)
                g.ScaleTransform(u,u)
                use local = path.Clone() :?> GraphicsPath
                use transform = new Matrix(1.f/u,0.f,0.f,1.f/u,-bounds.Left/u,-bounds.Top/u)
                local.Transform(transform)
                let box = RectangleF(0.f,0.f,bounds.Width/u,bounds.Height/u)
                let localX x = (x-bounds.Left)/u
                draw g motif local box fill ink border accent active column atStart icon (localX (float32 iconRight),localX titleRight,localX (float32 closeLeft))
            finally g.Restore state
