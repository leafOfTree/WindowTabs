namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.Windows.Forms

module UnifiedBar =
    /// A few text or icon pixels should not tint the strip. Allow small differences
    /// across translucent captions, but reject a noisy or mostly obscured row.
    let dominant (samples:Color list) =
        let median channel =
            let values = samples |> List.map channel |> List.sort
            int values.[values.Length/2]
        if samples.Length<5 then None else
        let color = Color.FromArgb(median (fun c -> c.R),median (fun c -> c.G),median (fun c -> c.B))
        let close (a:byte) (b:byte) = abs(int a-int b)<=12
        let matches = samples |> List.filter(fun c -> close c.R color.R && close c.G color.G && close c.B color.B)
        if matches.Length*5>=samples.Length*3 then Some color else None

    /// Explorer and other custom captions can be child HWNDs. Owned popups
    /// and the strip itself have their own root and must not tint the row.
    let belongsTo hwnd hit =
        hit<>IntPtr.Zero && (hit=hwnd || WinUserApi.GetAncestor(hit,GetAncestorConstants.GA_ROOT)=hwnd)

    /// Keep a known group color until the new front window has painted.
    let colorFor (order:List2<Tab>) (colors:Map<Tab,Color>) =
        order.tryPick(fun tab -> Map.tryFind tab colors)

    let sample hwnd (frame:Rect) =
        let margin = min (frame.width/4) (Dpi.scale 155)
        let width = frame.width-2*margin
        if width<Dpi.scale 64 || frame.height<Dpi.scale 32 then None else
        let read x y span =
            let points =
                [for i in 1..15 do
                    let dx = span*i/16
                    if belongsTo hwnd (WinUserApi.WindowFromPoint(Pt(x+dx,y).POINT)) then yield dx]
            if points.Length<5 then None else
            use line = new Bitmap(span,1)
            use g = Graphics.FromImage(line)
            g.CopyFromScreen(x,y,0,0,line.Size,CopyPixelOperation.SourceCopy)
            points |> List.map(fun dx -> line.GetPixel(dx,0)) |> dominant
        try
            let row dy = read (frame.left+margin) (frame.top+Dpi.scale dy) width
            // Above the title text, then over the exposed caption buttons when
            // a maximized strip is covering the middle of the caption.
            row 15 |> Option.orElseWith(fun () -> row 7)
                   |> Option.orElseWith(fun () ->
                       let span = min margin (Dpi.scale 132)
                       read (frame.right-span) (frame.top+Dpi.scale 9) span)
        with :? System.ComponentModel.Win32Exception -> None

    let matchCaption (bar:Color) (appearance:TabAppearanceInfo) =
        let dark = Theme.darkBar bar
        let ink = if dark then Color.White else Color.Black
        let shade amount = Theme.blend amount ink bar
        // Separate the tab row from the caption even when both show the same icon.
        let row = shade (if dark then 0.06 else 0.045)
        { appearance with
            tabEffects={appearance.tabEffects with fill=SolidFill; glassLayer=None; gradientTextColor=None; activeTextColor=None; inactiveTextColor=None}
            tabNormalBgColor=row
            tabActiveBgColor=shade (if dark then 0.23 else 0.17)
            tabHighlightBgColor=shade (if dark then 0.13 else 0.10)
            tabBorderColor=shade (if dark then 0.16 else 0.15)
            tabTextColor=TextContrast.readable (if dark then Theme.dark.tabTextColor else Theme.light.tabTextColor) row }

    /// Below the overlap, fill just the missing corners and leave the caption clear.
    let join (color:Color) (row:Rectangle) radius (source:Bitmap) =
        let r = min (row.Width/2) (max 0 radius)
        let result = Img(Sz(source.Width,max source.Height (row.Bottom+r)))
        try
            use g = result.graphics
            g.DrawImageUnscaled(source,0,0)
            use fill = new SolidBrush(color)
            g.PixelOffsetMode <- PixelOffsetMode.Half
            if r>0 then
                for side in [0;1] do
                    let state = g.Save()
                    g.TranslateTransform(float32 (if side=0 then row.Left else row.Right),float32 row.Bottom)
                    if side=1 then g.ScaleTransform(-1.f,1.f)
                    use corner = new GraphicsPath()
                    corner.AddLine(0,0,r,0)
                    corner.AddArc(0,0,2*r,2*r,270.f,-90.f)
                    corner.CloseFigure()
                    g.FillPath(fill,corner)
                    g.Restore(state)
            result
        with _ ->
            result.bitmap.Dispose()
            reraise()

    /// Keep the collapsed hover target clear of the native caption buttons.
    let maximizedWith (appearance:TabAppearanceInfo) collapsed (image:Img) =
        use source = image.bitmap
        let result = Img(image.size)
        // The default antialiased fill leaves the first pixel partially transparent.
        use g = Graphics.FromImage(result.bitmap)
        let reserve = if collapsed then Dpi.scale TabGeometry.captionButtonsReserve else 0
        let width = max 1 (source.Width-reserve)
        g.SetClip(Rectangle(0,0,width,source.Height))
        use path = new GraphicsPath()
        path.AddRectangle(Rectangle(0,0,width,source.Height))
        use fill = TabMaterials.barBrush appearance appearance.tabNormalBgColor path
        TabGlass.fillBehind g appearance source (fun () -> g.FillRectangle(fill,0,0,width,source.Height))
        g.DrawImageUnscaled(source,0,0)
        result

    let maximized color collapsed image =
        maximizedWith {Theme.light with tabNormalBgColor=color} collapsed image

    /// Keep the tabs and the add button at their existing hit-test coordinates.
    let compose (appearance:TabAppearanceInfo) (bounds:Rectangle) (size:Size) (image:Img) =
        use source = image.bitmap
        let result = Img(image.size)
        use g = result.graphics
        let x,y = -bounds.X,-bounds.Y
        let w,h = size.Width,size.Height
        let d = max 1 (min (Dpi.scale 16) (min w h))
        use shape = new GraphicsPath()
        shape.AddArc(x,y,d,d,180.f,90.f)
        shape.AddArc(x+w-d,y,d,d,270.f,90.f)
        shape.AddLine(x+w,y+h,x,y+h)
        shape.CloseFigure()
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.PixelOffsetMode <- PixelOffsetMode.Half
        let material = TabMaterials.offset bounds.X bounds.Y appearance
        use fill = TabMaterials.barBrush material appearance.tabNormalBgColor shape
        TabGlass.fillBehind g appearance source (fun () -> g.FillPath(fill,shape))
        use corners = new Region(Rectangle(x,y,w,h))
        corners.Exclude(shape)
        g.SetClip(corners,CombineMode.Exclude)
        g.PixelOffsetMode <- PixelOffsetMode.Default
        g.DrawImageUnscaled(source,0,0)
        result

module private TabTitle =
    open System.Runtime.CompilerServices

    // Cache pixels only. A redraw must not create a DirectWrite target for each
    // symbol, and group threads must never share a live bitmap.
    let private pixels = Collections.Generic.Dictionary<string * int * int,byte[]>()
    let private drawEmoji (g:Graphics) (ink:Color) (value:string) (bounds:Rectangle) =
        let side = bounds.Width
        let key = value,side,ink.ToArgb()
        let cached = lock pixels (fun () -> pixels.TryGetValue key)
        use image = new Bitmap(side,side,PixelFormat.Format32bppPArgb)
        let transfer mode (bytes:byte[]) =
            let data = image.LockBits(Rectangle(0,0,side,side),mode,image.PixelFormat)
            try
                if mode=ImageLockMode.ReadOnly then Runtime.InteropServices.Marshal.Copy(data.Scan0,bytes,0,bytes.Length)
                else Runtime.InteropServices.Marshal.Copy(bytes,0,data.Scan0,bytes.Length)
            finally image.UnlockBits(data)
        match cached with
        | true,bytes -> transfer ImageLockMode.WriteOnly bytes
        | _ ->
            match GroupIconFile.load (EmojiChoice.prefix+value) with
            | Some icon ->
                use icon = icon
                use target = Graphics.FromImage(image)
                let color = if GroupIconFile.isGlyph icon then ink else Color.Empty
                TabIconImage.drawWithColor target icon (Rectangle(0,0,side,side)) color
            | None ->
                use target = Graphics.FromImage(image)
                use font = new Font("Segoe UI Emoji",float32 side*0.7f,GraphicsUnit.Pixel)
                use brush = new SolidBrush(ink)
                target.DrawString(value,font,brush,PointF.Empty)
            let bytes = Array.zeroCreate (side*side*4)
            transfer ImageLockMode.ReadOnly bytes
            lock pixels (fun () ->
                if pixels.Count>=128 then pixels.Clear()
                pixels.[key] <- bytes)
        g.DrawImageUnscaled(image,bounds.Location)

    /// Match the visible text, including its ellipsis, without changing the
    /// space available to the title, icon, close button or indicator.
    let private backing (g:Graphics) (font:Font) (bounds:Rectangle) (width:float32) (color:Color) =
        let gap = min (Dpi.scale 3) (bounds.Height/8)
        let height = min (bounds.Height-2*gap) (int (ceil (font.GetHeight(g)))+Dpi.scale 2)
        let right = min bounds.Right (bounds.X+int (ceil width)+gap)
        let left = bounds.X-gap
        let top = bounds.Y+(bounds.Height-height)/2
        if height>0 && width>0.f && bounds.Width>gap then
            let rect = RectangleF(float32 left-0.5f,float32 top-0.5f,float32 (right-left),float32 height)
            use shape = DrawingPaths.rounded rect (float32 (Dpi.scale 4))
            use fill = new SolidBrush(color)
            let mode = g.SmoothingMode
            g.SmoothingMode <- SmoothingMode.AntiAlias
            g.FillPath(fill,shape)
            g.SmoothingMode <- mode

    let private lineFormat() =
        new StringFormat(LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,
                         FormatFlags=StringFormatFlags.NoWrap)

    /// GDI TextRenderer can extend several pixels past the GDI+ title, picking
    /// up brightness changes that lie entirely outside a short caption.
    let visibleSize (g:Graphics) (text:string) (font:Font) (bounds:Rectangle) =
        use format = lineFormat()
        g.MeasureString(text,font,(RectangleF.op_Implicit bounds).Size,format)

    /// Without a brush, measure the full line with the same emoji advances used for drawing.
    let layout (g:Graphics) (text:string) (font:Font) (bounds:Rectangle) (brush:SolidBrush option) (background:(Color * float32) option) =
        let emoji =
            EmojiChoice.matches text
            |> Seq.toList
        use format = lineFormat()
        let rect = RectangleF.op_Implicit bounds
        if emoji.IsEmpty then
            match brush with
            | Some ink ->
                match background with
                | Some(color,width) -> backing g font bounds width color
                | _ -> ()
                g.DrawString(text,font,ink,rect,format)
                0.f
            | None -> g.MeasureString(text,font,PointF.Empty,format).Width
        else
            use runFormat = StringFormat.GenericTypographic
            runFormat.FormatFlags <- StringFormatFlags.NoWrap ||| StringFormatFlags.MeasureTrailingSpaces
            runFormat.LineAlignment <- StringAlignment.Center
            let measure (part:string) = g.MeasureString(part,font,PointF.Empty,runFormat).Width
            let side = max 1 (min bounds.Height (int (ceil (font.GetHeight(g)))))
            let runs = ResizeArray<string * bool * float32>()
            let mutable offset = 0
            let addText finish =
                if finish>offset then
                    let part = text.Substring(offset,finish-offset)
                    runs.Add(part,false,measure part)
            for m in emoji do
                addText m.Index
                runs.Add(m.Value,true,float32 side)
                offset <- m.Index+m.Length
            addText text.Length
            let width = runs |> Seq.sumBy(fun (_,_,width) -> width)
            let clipped = width>rect.Width
            brush |> Option.iter(fun ink ->
                background |> Option.iter (fst >> backing g font bounds width)
                let state = g.Save()
                g.SetClip(bounds,CombineMode.Intersect)
                let limit = if clipped then rect.Right-measure "…" else rect.Right
                let mutable left = rect.Left
                let mutable doneDrawing = false
                for part,isEmoji,width in runs do
                    if not doneDrawing then
                        if left+width>limit then
                            let remaining = RectangleF(left,rect.Top,rect.Right-left,rect.Height)
                            if isEmoji then g.DrawString("…",font,ink,remaining,runFormat)
                            else
                                runFormat.Trimming <- StringTrimming.EllipsisCharacter
                                g.DrawString(part+"…",font,ink,remaining,runFormat)
                            doneDrawing <- true
                        else
                            if isEmoji then
                                drawEmoji g ink.Color part (Rectangle(int (round left),bounds.Top+(bounds.Height-side)/2,side,side))
                            else g.DrawString(part,font,ink,RectangleF(left,rect.Top,rect.Right-left,rect.Height),runFormat)
                            left <- left+width
                g.Restore(state))
            width

    // Mouse moves rebuild the sprites but keep the same text and font. Weak
    // keys let both go on rename or a DPI change. Height sets the emoji size.
    let private widths = ConditionalWeakTable<Font,ConditionalWeakTable<string,(int * int) ref>>()
    let measure text font height =
        if String.IsNullOrEmpty text then 0 else
        let cached = widths.GetOrCreateValue(font).GetValue(text,fun _ -> ref (-1,0))
        let previous,width = cached.Value
        if previous=height then width else
        use image = new Bitmap(1,1)
        use g = Graphics.FromImage(image)
        let width = layout g text font (Rectangle(0,0,0,height)) None None |> ceil |> int
        cached.Value <- height,width
        width

module TabDimming =
    /// Blend the finished surface so icons and glyphs soften equally; preserve edge alpha. The
    /// kept area, the group's front tab, is softened half as much: it still stands out from the
    /// rest without looking like the front tab of the active group.
    let renderWithOffset (offset:Color) (keep:Rectangle option) (source:Bitmap) =
        let output = new Bitmap(source.Width,source.Height,PixelFormat.Format32bppArgb)
        try
            use graphics = Graphics.FromImage(output)
            let draw (area:Rectangle) strength =
                use attributes = new ImageAttributes()
                let amount = 1.0-(1.0-Theme.dimAmount)*strength
                let matrix = new ColorMatrix()
                matrix.Matrix00 <- float32 amount
                matrix.Matrix11 <- float32 amount
                matrix.Matrix22 <- float32 amount
                matrix.Matrix40 <- float32 (float offset.R/255.0*strength)
                matrix.Matrix41 <- float32 (float offset.G/255.0*strength)
                matrix.Matrix42 <- float32 (float offset.B/255.0*strength)
                attributes.SetColorMatrix(matrix)
                graphics.DrawImage(source,area,area.X,area.Y,area.Width,area.Height,GraphicsUnit.Pixel,attributes)
            graphics.CompositingMode <- CompositingMode.SourceCopy
            draw (Rectangle(0,0,source.Width,source.Height)) 1.0
            keep |> Option.iter(fun area -> draw area 0.5)
            output
        with _ -> output.Dispose(); reraise()

    let render bar = renderWithOffset (Theme.dimColor bar Color.Black)

/// Auto-hidden tabs expand from their collapsed bar and collapse back to it over a few frames.
module TabReveal =
    /// A whole expand or collapse; one reversed part way takes its share of this.
    let duration = 150.0
    /// Native hosts that count frames turn it off; None follows Windows' animation effects.
    let mutable forced : bool option = None
    let enabled() =
        match forced with
        | Some value -> value
        | None ->
            let mutable animate = true
            WinUserApi.SystemParametersInfo(SystemParametersInfoParameters.SPI_GETCLIENTAREAANIMATION,0,&animate,0) |> ignore
            animate
    /// Fast at first, settling at the end, the way Windows moves its own panes.
    let ease (t:float) = 1.0-(1.0-t)*(1.0-t)*(1.0-t)
    /// A frame part way from the collapsed bar (0) to the full strip (1): the strip uncovered from
    /// the window edge outwards, fading in over the bar, solid by half way. Rows keep their place
    /// in the full strip, so the offset maps the pointer as it does for the collapsed bar.
    let frame (full:Bitmap) (collapsed:Bitmap) (reveal:float) (direction:TabDirection) =
        let fullHeight,barHeight = full.Height,collapsed.Height
        let height = barHeight+int(Math.Round(float(fullHeight-barHeight)*reveal)) |> max barHeight |> min fullHeight
        let offset = if direction=TabUp then fullHeight-height else 0
        let image = Img(Sz(full.Width,height))
        try
            use g = Graphics.FromImage(image.bitmap)
            let appear = min 1.0 (reveal*2.0)
            let draw (source:Bitmap) (target:Rectangle) sourceY (opacity:float) =
                if opacity>0.0 then
                    use attributes = new ImageAttributes()
                    attributes.SetColorMatrix(ColorMatrix(Matrix33=float32 opacity))
                    g.DrawImage(source,target,0,sourceY,target.Width,target.Height,GraphicsUnit.Pixel,attributes)
            draw collapsed (Rectangle(0,(if direction=TabUp then height-barHeight else 0),collapsed.Width,barHeight)) 0 (1.0-appear)
            draw full (Rectangle(0,0,full.Width,height)) offset appear
            image,offset
        with _ -> image.bitmap.Dispose(); reraise()

    /// Reveal a side column from its attached edge, leaving each row's contents in place.
    let sideFrame (full:Bitmap) (collapsed:Bitmap) (reveal:float) anchoredRight =
        let barWidth = min full.Width collapsed.Width
        let width = barWidth+int(Math.Round(float(full.Width-barWidth)*reveal)) |> max barWidth |> min full.Width
        let offset = if anchoredRight then full.Width-width else 0
        let image = Img(Sz(width,full.Height))
        try
            use g = Graphics.FromImage(image.bitmap)
            let appear = min 1.0 (max 0.0 (reveal*2.0))
            let draw (source:Bitmap) (target:Rectangle) sourceX opacity =
                if opacity>0.0 then
                    use attributes = new ImageAttributes()
                    attributes.SetColorMatrix(ColorMatrix(Matrix33=float32 opacity))
                    g.DrawImage(source,target,sourceX,0,target.Width,target.Height,GraphicsUnit.Pixel,attributes)
            draw collapsed (Rectangle((if anchoredRight then width-barWidth else 0),0,barWidth,full.Height)) 0 (1.0-appear)
            draw full (Rectangle(0,0,width,full.Height)) offset appear
            image,offset
        with _ -> image.bitmap.Dispose(); reraise()

/// Tab contents keep their full size until the tab is too short for them, then shrink together,
/// so a low tab still shows its icon, close button and text whole.
module TabMetrics =
    let rowStep height = max (Dpi.scale 32) height + Dpi.scale 4
    let columnHeight count height = count * rowStep height + Dpi.scale 4

    /// Inside the title bar the attached edge flips with the rest of the strip.
    let straightEdgeAtStart dock direction =
        match dock with
        | TabDockLeft | TabDockRight -> (dock=TabDockLeft) <> (direction=TabUp)
        | TabDockTop | TabDockBottom -> direction=TabDown

    let stripeThickness depth = min depth (Dpi.scale 2)
    let indicatorInset frame = max (Dpi.scale 2) (frame+Dpi.scale 1)
    let sideIndicatorWidth() = Dpi.scale 3

    let sideHoverTolerance = 16
    let logicalIconSide = 16
    /// Icon side for a tab this many pixels high: 16 logical px, or less to keep a tenth of the
    /// height clear above and below it.
    let iconSide (height:int) = max 1 (min (Dpi.scale logicalIconSide) (height - 2*(max 1 (height/10))))
    /// How much the contents have shrunk: 1 on a tab tall enough for them.
    let scale (height:int) = float (iconSide height) / float (Dpi.scale logicalIconSide)
    /// A logical length (padding, gap, button) shrunk with the icon.
    let scaled (height:int) (logical:int) = max 1 (int(Math.Round(float(Dpi.scale logical) * scale height)))
    let stackArrowWidth height = scaled height 19
    let stackCountWidth height digits = scaled height 16 + (digits-1)*scaled height 7
    let stackIconGap height = scaled height 2
    let private terminalFace = lazy (
        let installed (name:string) =
            try
                use family = new FontFamily(name)
                if family.IsStyleAvailable(FontStyle.Regular) && family.IsStyleAvailable(FontStyle.Bold) then Some family.Name
                else None
            with :? ArgumentException | :? Runtime.InteropServices.ExternalException -> None
        ["Cascadia Mono";"Consolas"] |> List.tryPick installed
        |> Option.defaultWith(fun () ->
            use family = FontFamily.GenericMonospace
            family.Name))

    /// Keep the system text size, fitting a taller family to the available row.
    /// GDI already sizes points at system DPI, so only apply the monitor ratio.
    let fontWith fontStyle (height:int) (style:FontStyle) =
        use menu = SystemFonts.MenuFont
        let points = menu.SizeInPoints*float32(Dpi.value())/float32(Dpi.system())
        let fallback = UiFace.text menu.Name
        let make (family:string) =
            use full = new Font(family,points,style)
            let fit = if height>0 && full.Height>height then float32 height/float32 full.Height else 1.0f
            new Font(family,max 1.0f (points*fit),style)
        match fontStyle with
        | SystemFont -> make fallback
        | MonospaceFont ->
            try make terminalFace.Value
            with :? ArgumentException | :? Runtime.InteropServices.ExternalException -> make fallback
    let font = fontWith SystemFont

/// A soft dark edge round an icon, so a logo stays clear on a tab of its own colour without the
/// colours being chosen around icons. Every icon on a filled tab has it, so they all look alike.
module IconRim =
    /// How far the edge reaches past the icon: a pixel on a 16px icon, more on larger ones.
    let reach (side:int) = max 1 (side/16)
    /// Room left round the icon for its edge, so the edge shows on every side, not only where
    /// the icon happens to leave transparent pixels.
    let padding (side:int) = reach side + 1
    let private alpha (pixel:int) = (pixel >>> 24) &&& 0xFF

    /// Lays the edge under an icon drawn `padding` in from the bitmap's sides: round, fading out
    /// over its last pixel, and a little over half opaque, so it reads as a soft shadow round the
    /// shape rather than a drawn line.
    let add (bitmap:Bitmap) (iconSide:int) =
        let w,h = bitmap.Width,bitmap.Height
        let reach = float(reach iconSide)
        let span = int(ceil reach)+1
        let peak = 145.0
        let pixels : int[] = Array.zeroCreate (w*h)
        do
            let data = bitmap.LockBits(Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb)
            try Runtime.InteropServices.Marshal.Copy(data.Scan0,pixels,0,pixels.Length)
            finally bitmap.UnlockBits(data)
        let result = Array.copy pixels
        for y in 0..h-1 do
            for x in 0..w-1 do
                let mutable near = 0.0
                for ny in max 0 (y-span)..min (h-1) (y+span) do
                    for nx in max 0 (x-span)..min (w-1) (x+span) do
                        let a = alpha pixels.[ny*w+nx]
                        if a>0 then
                            let distance = sqrt(float((nx-x)*(nx-x)+(ny-y)*(ny-y)))
                            near <- max near (float a*max 0.0 (min 1.0 (reach+1.0-distance)))
                let pixel = pixels.[y*w+x]
                let a = alpha pixel
                let rimA = int(near*peak/255.0)
                if rimA>a then
                    // The icon over the rim.
                    let under = rimA*(255-a)/255
                    let out = a+under
                    let channel shift = (((pixel >>> shift) &&& 0xFF)*a+10*under)/out
                    result.[y*w+x] <- (out <<< 24) ||| (channel 16 <<< 16) ||| (channel 8 <<< 8) ||| channel 0
        let data = bitmap.LockBits(Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb)
        try Runtime.InteropServices.Marshal.Copy(result,0,data.Scan0,result.Length)
        finally bitmap.UnlockBits(data)

/// Painted into the tab so the whole marker behaves like the surrounding tab.
module TagDot =
    /// Follow the tab's loss of perceived lightness without picking up its hue.
    let dimming active inactive =
        let top,_,_ = Theme.OkLab.ofColor active
        let idle,_,_ = Theme.OkLab.ofColor inactive
        max 0.0 (top-idle)

    let private shade drop color =
        let light,a,b = Theme.OkLab.ofColor color
        if light<=0.0 then color else
        // Keep at least two thirds of a small dot's lightness on very dark themes.
        let keep = max (2.0/3.0) (1.0-drop/light)
        Theme.OkLab.ofLch (light*keep) (sqrt(a*a+b*b)*keep) (atan2 b a)

    let draw (g:Graphics) surface drop (bounds:Rectangle) (color:Color) =
        let tint =
            if SystemInformation.HighContrast then SystemColors.WindowText
            elif drop>0.0 then shade drop color
            else color
        let paint inset (ink:Color) =
            use fill = new SolidBrush(ink)
            // Center on GDI+'s 8 by 4 antialiasing samples. A half pixel alone
            // leaves the top edge visibly fainter than the bottom at small sizes.
            let x = float32 bounds.X-0.5f-0.5f/8.f+inset
            let y = float32 bounds.Y-0.5f-0.5f/4.f+inset
            g.FillEllipse(fill,x,y,float32 bounds.Width-2.f*inset,float32 bounds.Height-2.f*inset)
        let smoothing = g.SmoothingMode
        g.SmoothingMode <- SmoothingMode.AntiAlias
        try
            // Equal luminance alone doesn't make two different colours hard to tell
            // apart. Only separate the inside edge on a near match, leaving the core intact.
            if not SystemInformation.HighContrast && bounds.Width>=5 &&
               TextContrast.ratio tint surface<1.6 && Theme.OkLab.distance tint surface<0.10 then
                paint 0.f (TextContrast.readable tint surface)
                paint (min (float32 (Dpi.scale 1)) (float32 bounds.Width/6.f)) tint
            else paint 0.f tint
        finally g.SmoothingMode <- smoothing

    /// Use the existing icon gutter. Wheel coordinates are already scaled by its transform.
    let besideIcon (g:Graphics) (icon:Rectangle) side active (colors:Color list) =
        if not colors.IsEmpty then
            let gap = max 1 (side/3)
            let top = icon.Top+(icon.Height-(side+gap)*colors.Length+gap)/2
            let surface = (SettingsColors.current()).surface
            colors |> List.iteri(fun i color ->
                let box = Rectangle(icon.Left-side-gap,top+i*(side+gap),side,side)
                draw g surface (if active then 0.0 else 0.08) box color)

    /// The menu renderer adds the tick to square images.
    let menuIcon (images:ResizeArray<Img>) (tag:WindowTag) =
        let side = Dpi.scale 16
        let image = Img(Sz(side,side))
        images.Add image
        use g = image.graphics
        let d = Dpi.scale 12
        let start = (side-d)/2
        draw g (SettingsColors.current()).surface 0.0 (Rectangle(start,start,d,d)) tag.tintColor
        Some image

type IconSprite = {
    glyphColor: Color
    icon: Icon
    size: Sz
    opacity: float32
    rim: bool
    } with
    /// Room round the icon for its edge; the tab places the image that much further out.
    member this.padding = if this.rim then IconRim.padding (min this.size.width this.size.height) else 0
    interface ISpriteHitTest with
        member this.containsPoint pt =
            let margin = 2*this.padding + TabIconImage.overhang this.icon (min this.size.width this.size.height)
            if pt.x<0 || pt.y<0 || pt.x>=this.size.width+margin || pt.y>=this.size.height+margin then false
            else
                let image = (this :> ISprite).image
                try image.containsPoint pt
                finally image.bitmap.Dispose()
    interface ISprite with
        member this.image =
            let pad = this.padding
            let extra = TabIconImage.overhang this.icon (min this.size.width this.size.height)
            let bitmap = Img(Sz(this.size.width+2*pad+extra,this.size.height+2*pad+extra))
            use g = bitmap.graphics
            try
                // WM_GETICON can return a 32/40px icon even for ICON_SMALL.
                // Scale the whole icon; drawing at its native size clips it.
                let bounds = Rectangle(pad,pad,this.size.width,this.size.height)
                if this.opacity>=1.0f && not this.rim then TabIconImage.drawWithColor g this.icon bounds this.glyphColor
                else
                    use source = new Bitmap(this.size.width+2*pad+extra,this.size.height+2*pad+extra,PixelFormat.Format32bppArgb)
                    using (Graphics.FromImage(source)) (fun ink -> TabIconImage.drawWithColor ink this.icon bounds this.glyphColor)
                    if this.rim then IconRim.add source (min this.size.width this.size.height)
                    let bounds = Rectangle(0,0,source.Width,source.Height)
                    use attributes = new System.Drawing.Imaging.ImageAttributes()
                    let matrix = new System.Drawing.Imaging.ColorMatrix()
                    matrix.Matrix33 <- this.opacity
                    attributes.SetColorMatrix(matrix)
                    g.DrawImage(source,bounds,0,0,source.Width,source.Height,System.Drawing.GraphicsUnit.Pixel,attributes)
            with | e -> ()
            bitmap
        member this.children = List2()

type NumberBadgeSprite = { label:string; size:Sz; background:Color; foreground:Color } with
    static member create label size surface =
        let dark = Theme.darkBar surface
        { label=label; size=size; background=(if dark then Color.White else Color.Black)
          foreground=(if dark then Color.Black else Color.White) }
    static member drawHint (g:Graphics) (slot:Rectangle) (label:string) surface =
        let side = min slot.Height (Dpi.scale 16)
        use font = TabMetrics.font (side-2) FontStyle.Bold
        let width = max side (int (ceil (g.MeasureString(label,font).Width)))
        let badge = NumberBadgeSprite.create label (Sz(width,side)) surface
        use bitmap = ((badge :> ISprite).image).bitmap
        let overlap = side/3
        g.DrawImageUnscaled(bitmap,max 0 (slot.Left-overlap),max 0 (slot.Top-overlap))
    /// Centre the ink itself, including when the count shares a capsule with a chevron.
    static member drawLabel (g:Graphics) (slot:Rectangle) (label:string) color =
        use font = TabMetrics.font (slot.Height-1) FontStyle.Bold
        use brush = new SolidBrush(color)
        use format = StringFormat.GenericTypographic
        use glyphs = new GraphicsPath()
        glyphs.AddString(label,font.FontFamily,int font.Style,font.SizeInPoints*g.DpiY/72.0f,PointF.Empty,format)
        let ink = glyphs.GetBounds()
        // A two-digit count can share an icon-only tab just 28 logical pixels wide.
        let fit = min 1.f (max 1.f (float32 slot.Width-2.f) / max 1.f ink.Width)
        let saved = g.Save()
        g.TranslateTransform(float32 slot.X+(float32 slot.Width-1.f)/2.f,float32 slot.Y+(float32 slot.Height-1.f)/2.f)
        g.ScaleTransform(fit,fit)
        g.TranslateTransform(-ink.X-ink.Width/2.f,-ink.Y-ink.Height/2.f)
        g.FillPath(brush,glyphs)
        g.Restore(saved)
    interface ISpriteHitTest with member _.containsPoint _ = false
    interface ISprite with
        member this.image =
            let img = Img(this.size)
            use g = img.graphics
            use bg = new SolidBrush(this.background)
            g.SmoothingMode <- SmoothingMode.AntiAlias
            use shape = new GraphicsPath()
            let w,h = float32 this.size.width,float32 this.size.height
            let radius = max 0.5f (min (float32(Dpi.scale 3)) (min w h / 6.0f))
            let diameter = radius*2.0f
            shape.AddArc(0.0f,0.0f,diameter,diameter,180.0f,90.0f)
            shape.AddArc(w-diameter,0.0f,diameter,diameter,270.0f,90.0f)
            shape.AddArc(w-diameter,h-diameter,diameter,diameter,0.0f,90.0f)
            shape.AddArc(0.0f,h-diameter,diameter,diameter,90.0f,90.0f)
            shape.CloseFigure()
            // The outer edges fall half a pixel beyond the first and last pixel centres.
            g.TranslateTransform(-0.5f,-0.5f)
            g.FillPath(bg,shape)
            g.ResetTransform()
            NumberBadgeSprite.drawLabel g (Rectangle(Point.Empty,this.size.Size)) this.label (TextContrast.readable this.foreground this.background)
            img
        member _.children = List2()

module private TabButtonFace =
    let draw (g:Graphics) (bounds:RectangleF) (ink:Color) pressed =
        let radius = min (float32 (Dpi.scale 4)) (bounds.Width/4.f)
        use path = DrawingPaths.rounded bounds radius
        use brush = new SolidBrush(Color.FromArgb((if pressed then 60 else 34),ink))
        g.FillPath(brush,path)

type CloseButtonSprite = {
    hover: bool
    captured: bool
    material: TabMaterial option
    foreColor: Color
    rim: Color option
    size: Sz
    }
    with
    member private this.penColor =
        let c = this.foreColor
        if this.rim.IsSome || this.material.IsSome then c
        elif this.hover then Color.FromArgb(230, int c.R, int c.G, int c.B)
        else Color.FromArgb(150, int c.R, int c.G, int c.B)
    member private this.pen = new Pen(this.penColor, float32 (max 1 (Dpi.scale 1)) * 1.2f)
    interface ISpriteHitTest with
        member this.containsPoint(pt) =
            pt.x>=0 && pt.y>=0 && pt.x<this.size.width && pt.y<this.size.height
    interface ISprite with
        member this.image = 
            let bitmap = Img(this.size)
            use g = bitmap.graphics
            if this.hover then
                TabButtonFace.draw g (RectangleF.op_Implicit (Rectangle(Point.Empty,this.size.Size))) this.foreColor this.captured
            // Inset so the cross sits inside the hover square rather than
            // filling it corner to corner.
            let inset = float32 this.size.width * 0.25f
            let far = float32 this.size.width - inset
            let cross (pen:Pen) =
                g.DrawLine(pen, inset, inset, far, far)
                g.DrawLine(pen, inset, far, far, inset)
            use pen = this.pen
            match this.rim with
            | Some edge ->
                use outline = new Pen(edge,pen.Width+float32 (Dpi.scaleF 1.5))
                cross outline
            | None -> ()
            if this.material=Some(Decorative TabMotif.Pixel) then
                g.SmoothingMode <- SmoothingMode.None
                use square = new SolidBrush(this.penColor)
                let side = (far-inset)/5.f
                for i in 0..4 do
                    let x = inset+float32 i*side
                    g.FillRectangle(square,x,x,side,side)
                    g.FillRectangle(square,x,far-float32 (i+1)*side,side,side)
            elif this.material=Some Sketch then
                let u = float32 (Dpi.scaleF 1.0)
                pen.Width <- 1.45f*u
                pen.StartCap <- LineCap.Round
                pen.EndCap <- LineCap.Round
                g.DrawBezier(pen,inset,inset, inset+u,inset+2.f*u, far-2.f*u,far-u, far,far)
                g.DrawBezier(pen,inset,far, inset+3.f*u,far-2.f*u, far-u,inset+u, far,inset-0.4f*u)
            else cross pen
            bitmap
        member this.children = List2()

module PinGlyph =
    /// The filled pin Explorer shows by a pinned folder, from the icon font of Windows 11, or of
    /// Windows 10; none on a system with neither, where the pin is drawn by hand.
    let font = UiFace.icons

/// A pinned tab's pushpin, where its close button would be, in the quiet colour of that button.
type PinMarkSprite = {
    foreColor: Color
    size: Sz
    }
    with
    interface ISpriteHitTest with
        member this.containsPoint _ = false
    interface ISprite with
        member this.image =
            let bitmap = Img(this.size)
            use g = bitmap.graphics
            g.SmoothingMode <- SmoothingMode.AntiAlias
            let c = this.foreColor
            use brush = new SolidBrush(Color.FromArgb(170, int c.R, int c.G, int c.B))
            let side = float32 (min this.size.width this.size.height)
            match PinGlyph.font.Force() with
            | Some name ->
                // The font's pin is two glyphs, as Explorer draws it: the head's fill, and the
                // outline with the needle. Laid on each other solid, then faded as one: faded each,
                // their overlap showed as a lighter seam.
                let w,h = this.size.width,this.size.height
                use layer = new Bitmap(w, h)
                do
                    use lg = Graphics.FromImage(layer)
                    lg.TextRenderingHint <- Text.TextRenderingHint.AntiAlias
                    use font = new Font(name, side * 0.8f, GraphicsUnit.Pixel)
                    use format = new StringFormat(Alignment=StringAlignment.Center, LineAlignment=StringAlignment.Center)
                    use solid = new SolidBrush(Color.FromArgb(255, int c.R, int c.G, int c.B))
                    for glyph in ["";""] do
                        lg.DrawString(glyph, font, solid, RectangleF(0.0f, 0.0f, float32 w, float32 h), format)
                use fade = new ImageAttributes()
                fade.SetColorMatrix(ColorMatrix(Matrix33=170.0f/255.0f))
                g.DrawImage(layer, Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel, fade)
            | None ->
                use pen = new Pen(brush, float32 (max 1 (Dpi.scale 1)) * 1.2f)
                // Upright about its middle, then leaning as a pin pushed in at an angle.
                let s = side * 0.78f
                g.TranslateTransform(float32 this.size.width / 2.0f, float32 this.size.height / 2.0f)
                g.RotateTransform(45.0f)
                g.FillRectangle(brush, -s * 0.17f, -s * 0.5f, s * 0.34f, s * 0.34f)
                g.FillRectangle(brush, -s * 0.32f, -s * 0.2f, s * 0.64f, s * 0.12f)
                g.DrawLine(pen, 0.0f, -s * 0.1f, 0.0f, s * 0.5f)
            bitmap
        member this.children = List2()

/// Where the two tabs of a split view meet: it marks them as a pair and opens the split's menu.
/// Two panes side by side or one above the other, in the tabs' text colour.
type SplitJunctionSprite = {
    /// The tab the button answers for, boxed: the strip is generic over its tab ids.
    owner: obj
    axis: SplitAxis
    size: Sz
    fill: Color
    ink: Color
    hover: bool
    }
    with
    interface ISpriteHitTest with
        member this.containsPoint(pt) =
            pt.x>=0 && pt.y>=0 && pt.x<this.size.width && pt.y<this.size.height
    interface ISprite with
        member this.image =
            let bitmap = Img(this.size)
            use g = bitmap.graphics
            g.SmoothingMode <- SmoothingMode.AntiAlias
            let w,h = float32 this.size.width,float32 this.size.height
            let radius = min (h/2.0f) (float32(Dpi.scale 6))
            use outline = new GraphicsPath()
            let d = radius*2.0f
            outline.AddArc(0.5f,0.5f,d,d,180.0f,90.0f)
            outline.AddArc(w-d-0.5f,0.5f,d,d,270.0f,90.0f)
            outline.AddArc(w-d-0.5f,h-d-0.5f,d,d,0.0f,90.0f)
            outline.AddArc(0.5f,h-d-0.5f,d,d,90.0f,90.0f)
            outline.CloseFigure()
            use fill = new SolidBrush(this.fill)
            g.FillPath(fill,outline)
            let c = this.ink
            use border = new Pen(Color.FromArgb((if this.hover then 200 else 110),int c.R,int c.G,int c.B),1.0f)
            g.DrawPath(border,outline)
            // Two panes: their sizes follow the button so the glyph reads at any tab height.
            let inset = h*0.28f
            let gap = max 1.0f (h*0.08f)
            use pane = new SolidBrush(Color.FromArgb((if this.hover then 235 else 170),int c.R,int c.G,int c.B))
            let left,top,right,bottom = (w-(h-2.0f*inset)*1.5f)/2.0f,inset,(w+(h-2.0f*inset)*1.5f)/2.0f,h-inset
            if this.axis=SideBySide then
                let half = (right-left-gap)/2.0f
                g.FillRectangle(pane,left,top,half,bottom-top)
                g.FillRectangle(pane,left+half+gap,top,half,bottom-top)
            else
                let half = (bottom-top-gap)/2.0f
                g.FillRectangle(pane,left,top,right-left,half)
                g.FillRectangle(pane,left,top+half+gap,right-left,half)
            bitmap
        member this.children = List2()

type StackMark =
    | DropdownHead of count:int * isOpen:bool
    | AccordionHead of count:int * isOpen:bool
    | ExpandedMember
    member this.isExpandedHead = match this with AccordionHead(_,true) -> true | _ -> false
    member this.inAccordion = this=ExpandedMember || this.isExpandedHead

type private StackButton = {
    buttonBounds: Rect
    count: string
    badge: Sz
    angle: int
    opened: bool
    iconBounds: Rect
}

/// The editor and live strip use the same count, padding and chevron.
module internal StackCapsule =
    let draw (g:Graphics) (size:Sz) (badge:Sz) (count:string) (angle:int) opened surface hover =
        let saved = g.Save()
        let arrowWidth = size.width-badge.width
        let height = badge.height
        let top = (size.height-height)/2
        let accent = Theme.stackAccent surface
        let highContrast = SystemInformation.HighContrast
        // Pull the two glyphs together without shrinking the button's hit area.
        let inset = min (arrowWidth/5) (height/5)
        let box = RectangleF(float32 inset-0.5f,float32 top-0.5f,float32(size.width-2*inset),float32 height)
        let foreground =
            if opened then
                // Keep the outline inside the folded silhouette and let the tab colour show through.
                let ink = TextContrast.readable (if highContrast then SystemColors.WindowText else accent) surface
                let edge = if hover || highContrast then ink else Color.FromArgb(190,ink)
                use pen = new Pen(edge,float32(Dpi.scale 1))
                let path = RectangleF.Inflate(box,-pen.Width/2.f,-pen.Width/2.f)
                use shape = DrawingPaths.rounded path (path.Height/2.f)
                g.DrawPath(pen,shape)
                ink
            else
                let bg = if hover || highContrast then accent else Theme.blend 0.86 accent surface
                use shape = DrawingPaths.rounded box (box.Height/2.f)
                use fill = new SolidBrush(bg)
                g.FillPath(fill,shape)
                if highContrast then SystemColors.HighlightText
                elif Theme.darkBar accent then Color.White else Color.Black
        let offset = min (arrowWidth/4) (height/4)
        // With no room for a chevron the count spans the entire button. drawLabel
        // already leaves one physical pixel on each side of the ink.
        let pad = if arrowWidth=0 then min (badge.width/2) (Dpi.scale 2-1) else 0
        let label = Rectangle(arrowWidth-offset+pad,top,badge.width-2*pad,height)
        NumberBadgeSprite.drawLabel g label count foreground
        if arrowWidth>0 then
            let cx,cy = float32 (arrowWidth+offset)/2.f,float32 top+float32 height/2.f
            let r = float32 (min arrowWidth height)/5.f
            use pen = new Pen(foreground,max 1.f (r*0.42f),StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
            g.TranslateTransform(cx-0.5f,cy-0.5f)
            g.RotateTransform(float32 angle)
            g.DrawLines(pen,[|PointF(-r,-r/2.f);PointF(0.f,r/2.f);PointF(r,-r/2.f)|])
        g.Restore(saved)

type private StackButtonSprite(button:StackButton,surface:Color,hover:bool) =
    let size = button.buttonBounds.size
    interface ISpriteHitTest with
        member _.containsPoint pt = Rect(Pt.empty,size).containsPoint pt
    interface ISprite with
        member _.image =
            let image = Img(size)
            use g = image.graphics
            g.SmoothingMode <- SmoothingMode.AntiAlias
            StackCapsule.draw g size button.badge button.count button.angle button.opened surface hover
            image
        member _.children = List2()

/// A tick over the upper corner keeps the app icon and any lower-right badge visible.
type private SelectionTick(size:int,surface:Color) =
    interface ISpriteHitTest with member _.containsPoint _ = false
    interface ISprite with
        member _.image =
            let image = Img(Sz(size,size))
            use g = image.graphics
            g.SmoothingMode <- SmoothingMode.AntiAlias
            let accent = TextContrast.readable (SettingsColors.current().accent) surface
            let d = float32 size
            use edge = new SolidBrush(surface)
            use fill = new SolidBrush(accent)
            g.FillEllipse(edge,-0.5f,-0.5f,d,d)
            let inset = max 1.f (d/14.f)
            g.FillEllipse(fill,inset-0.5f,inset-0.5f,d-2.f*inset,d-2.f*inset)
            use pen = new Pen(TextContrast.readable surface accent,max 1.f (d/8.f),StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
            g.TranslateTransform(-0.5f,-0.5f)
            g.DrawLines(pen,[|PointF(d*0.28f,d*0.5f);PointF(d*0.44f,d*0.66f);PointF(d*0.73f,d*0.35f)|])
            image
        member _.children = List2()

type TabDisplayInfo = {
    tagDots: Color list
    selected: bool
    stack: StackMark option
    /// The block stays at the front even when an unpinned member represents it.
    pinnedStack: bool
    tint: Color option
    activeIndicator: string
    colorStyle: string
    numberBadge: string option
    bgColor : Color option
    text: string
    textFont: Font
    textBrush: Brush
    icon: Icon
    /// The tab's pane in a split view; the pair gets a button where the two tabs meet.
    splitOwner: System.IntPtr
    splitTrail: (SplitAxis * Side) list option
    isPinned: bool
    /// "ActiveAndHover", "Active" or "Never", as the setting says.
    closeButton: string
    } with

    /// A column needs each tab's bar shade without constructing a sprite and laying it out.
    member this.barColor highContrast normal =
        match Theme.tabTint highContrast this.tint with
        | Some tint when this.colorStyle="Fill" && this.bgColor.IsNone -> Theme.inactiveTabShade tint
        | _ -> normal

module private TabSurface =
    let paint (g:Graphics) (path:GraphicsPath) (color:Color) (gradient:(Color * float32 * RectangleF) option) =
        match gradient with
        | Some(last,angle,bounds) when bounds.Width>0.f && bounds.Height>0.f ->
            use brush = new LinearGradientBrush(bounds,color,last,angle)
            brush.WrapMode <- WrapMode.TileFlipXY
            g.FillPath(brush,path)
        | _ ->
            use brush = new SolidBrush(color)
            g.FillPath(brush,path)

type TabSprite<'id> = {
    id: 'id
    isTop: bool
    appearance: TabAppearanceInfo
    displayInfo: TabDisplayInfo
    size: Sz
    onlyIcon: bool
    dock: TabDock
    direction: TabDirection
    hover: TabPart option
    captured: TabPart option
    // Browser style: adjacent inactive tabs are told apart by a hairline rather
    // than by each having its own outline. Suppressed next to the active or
    // hovered tab, whose fill already separates it.
    showLeftSeparator: bool
    // Joined slots share a single stroke where their actual bounds touch.
    omitLeftStroke: bool
    omitRightStroke: bool
    // Position in the strip, not state: only the two ends are rounded.
    roundLeft: bool
    roundRight: bool
    } with

    member private this.dimIcon =
        not (SystemInformation.HighContrast || this.isTop || this.hover.IsSome || this.captured.IsSome)

    member private this.iconSprite =
        let background = this.fillColor
        let icon = TabIconImage.onBackground this.displayInfo.icon background
        let glyph = GroupIconFile.isGlyph icon
        {
            glyphColor = if glyph then GroupIconFile.glyphColor icon background (this.inkAt (Rect(this.iconLocation,this.iconSize).Rectangle)) else Color.Empty
            IconSprite.icon = icon
            size = this.iconSize
            opacity = if not glyph && this.dimIcon then 0.68f else 1.0f
            rim = not glyph && this.filled && not SystemInformation.HighContrast
        } :> ISprite
    
    member private this.closeButtonSprite =
        let area = Rect(this.closeButtonLocation,this.closeButtonSize).Rectangle
        let ink,rim = this.inkOver area TabMaterials.Glyph
        {
            CloseButtonSprite.size = this.closeButtonSize
            material = this.frameMaterial
            foreColor = ink
            rim = rim
            hover = this.hover = Some(TabClose)
            captured = this.captured = Some(TabClose)
        } :> ISprite
       
    member private this.inColumn = this.dock=TabDockLeft || this.dock=TabDockRight

    /// The gap beside a floating tab, between it and the tabs either side: 8 pixels at 125%.
    /// A column's rows stand apart already and keep a narrower one.
    member private this.floatingSideGap = Dpi.scale (if this.inColumn then 5 else 6)

    // Horizontal padding inside the tab. The old bezier edges needed 18px of
    // run-up on each side; rounded corners need only enough room to breathe.
    // A floating tab in a row keeps its contents a little in from its shape's edge.
    member private this.edgeWidth =
        if this.style=FloatingTabs && not this.inColumn then this.floatingSideGap+Dpi.scale 6
        else TabMetrics.scaled this.appearance.tabHeight 10

    // Proportional to the tab, the way a browser draws it: Edge measures about
    // 9px of corner on a 42px tab. A fixed radius looks tight on a tall tab and
    // swallows a short one.
    member private this.cornerRadius = max (Dpi.scale 4) (this.size.height * 30 / 100)

    member private this.style = this.appearance.tabStyle

    member private this.frameMaterial =
        match this.appearance.tabEffects.fill with
        | MaterialFill(((Sketch | Decorative _) as kind),_) when this.textured -> Some kind
        | _ -> None

    member internal this.decorated = this.frameMaterial.IsSome
    member private this.sketch = this.frameMaterial=Some Sketch
    member private this.tapeLabel = not this.inColumn && this.frameMaterial=Some(Decorative TabMotif.Cassette)
    member private this.drop =
        if this.style=JoinedTabs && not this.isTop && this.decorated then this.raisedInset else 0

    /// Folder and floating tabs set the active, hovered or flashing tab off as a shape raised on the
    /// bar; the other tabs are the bar itself.
    member this.isRaised =
        this.displayInfo.bgColor.IsSome || this.isTop || this.hover.IsSome || this.captured.IsSome

    /// The tab's own colour: its whole slot in the joined style, its raised shape otherwise.
    member this.tint = Theme.tabTint SystemInformation.HighContrast this.displayInfo.tint

    /// Quiet marks retain each tab's colour without competing with the selected tab.
    member this.stripeColor =
        match this.tint with
        | Some tint when this.displayInfo.colorStyle="Stripe" && this.displayInfo.bgColor.IsNone ->
            // A colour deep enough for white text all but vanishes as a thin line on a dark bar;
            // there the stripe takes the light shade of the same hue, and more of it.
            let dark = Theme.darkBar this.fillColor
            let tint = if dark then Theme.lightTabShade tint else tint
            let strength = if this.isTop then 1.0 elif this.hover.IsSome || this.captured.IsSome then 0.85 elif dark then 0.5 else 0.30
            Some(Theme.blend strength tint this.fillColor)
        | _ -> None

    /// A filled tab's text, chosen for its colour and kept in every state: white on the palette,
    /// which is made for it, and dark only on a colour picked by hand that is too light for white.
    /// The text colour setting is left out: no one colour reads on all of them, and one that
    /// applied to some tabs only looked like a mistake.
    member private this.fillText (tint:Color) =
        let dark = Theme.light.tabTextColor
        if TextContrast.ratio Color.White tint >= TextContrast.ratio dark tint then Color.White else dark

    member private this.fillColorFor isTop =
        match this.displayInfo.bgColor with
        | Some(color) -> color
        | None ->
            let active = this.appearance.tabActiveBgColor
            let inactive = this.appearance.tabNormalBgColor
            let highlight = this.appearance.tabHighlightBgColor
            let hovered = this.hover.IsSome || this.captured.IsSome
            let basis = if isTop then active elif hovered then highlight else inactive
            // A fill colours the whole tab in its colour as chosen, the tabs behind in darker shades
            // of it with less colour. The text gives way to the colour rather than the other way
            // round: colours pushed lighter or darker for one text colour came out uneven and muddy.
            // A stripe leaves the tab as it was.
            match this.tint with
            | Some tint when this.displayInfo.colorStyle="Fill" ->
                if isTop then tint
                elif hovered then Theme.hoveredTabShade tint
                else Theme.inactiveTabShade tint
            | _ -> basis

    member this.fillColor = this.fillColorFor this.isTop

    /// What a raised tab sits on in its slot: the bar, in the shade a filled tab's colour has when
    /// not raised, so a strip of coloured tabs reads as one coloured bar with the active tab on it
    /// rather than breaking to the plain bar round it.
    member this.barColor =
        this.displayInfo.barColor SystemInformation.HighContrast this.appearance.tabNormalBgColor

    /// The hairline between two plain tabs. On a filled colour it is drawn from the tab's own text
    /// and fill, as the plain bar's follows its text and bar colours: the bar's grey cut a coloured
    /// bar in two.
    /// Whether the tab is painted in its colour rather than marked with a stripe.
    member this.filled = this.displayInfo.colorStyle="Fill" && this.tint.IsSome && this.displayInfo.bgColor.IsNone

    member this.separatorColor =
        match this.tint with
        | Some _ when this.displayInfo.colorStyle="Fill" && this.displayInfo.bgColor.IsNone -> Theme.blend 0.25 this.textColor this.fillColor
        | _ -> this.appearance.tabBorderColor

    /// Quiet inactive titles and close buttons on every tab style, while preserving readable
    /// contrast. Hover, capture, attention and high contrast keep the full text colour.
    member private this.preferredInk =
        let chosen = this.appearance.tabTextColor
        let filled = this.filled
        let fade amount =
            let bar = this.fillColor
            let mix (a:byte) (b:byte) = int(Math.Round(float a+(float b-float a)*amount))
            Color.FromArgb(255,mix chosen.R bar.R,mix chosen.G bar.G,mix chosen.B bar.B)
        let chosen =
            if filled then
                // Behind the active tab the text is one grey on every colour, the darkest that
                // still reads on all the shades behind; pointing at the tab brings back white.
                // Dark text on a colour picked by hand fades part way towards it instead.
                let own = this.fillText this.tint.Value
                if this.isTop || this.hover.IsSome || this.captured.IsSome then own
                elif own=Color.White then Theme.inactiveFillText
                else
                    let bar = this.fillColor
                    let mix (a:byte) (b:byte) = int(Math.Round(float a+(float b-float a)*0.3))
                    Color.FromArgb(255,mix own.R bar.R,mix own.G bar.G,mix own.B bar.B)
            elif SystemInformation.HighContrast || this.displayInfo.bgColor.IsSome then chosen
            elif this.isRaised then
                let effects = this.appearance.tabEffects
                let ink = defaultArg effects.activeTextColor chosen
                if this.isTop then defaultArg effects.gradientTextColor ink else ink
            else this.appearance.tabEffects.inactiveTextColor |> Option.defaultWith(fun () -> fade 0.3)
        chosen

    /// How much bar shows beside a raised tab: about a tenth of the height, so a raised tab still
    /// fits its icon with room to spare on a tab as short as the default 25px.
    member private this.raisedInset = max 1 (this.size.height * 9 / 100)

    /// Folder tabs leave the top of the bar showing above the raised tab, so the contents of
    /// every tab sit lower to stay centred in it.
    member private this.contentInset = if this.style = FolderTabs then this.raisedInset else 0
    member private this.contentTop =
        if this.style = FloatingTabs && this.dock = TabDockBottom && this.direction = TabDown then 1
        elif this.direction = TabUp then this.contentInset
        else 0
    member private this.contentHeight =
        let height =
            if this.style = FloatingTabs && this.dock = TabDockBottom && this.direction = TabDown then this.size.height - 1
            else this.size.height - this.contentInset
        // Centre the caption above the printed bands even on short maximized rows.
        if this.tapeLabel then
            height - min (Dpi.scale 3) (max 0 (height-TabMetrics.iconSide this.appearance.tabHeight-Dpi.scale 2))
        else height

    /// Centre the plus inside the resting frame, clear of the cassette bands.
    member internal this.addButtonCenterY =
        let top = if this.direction=TabUp || this.tapeLabel then this.drop else 0
        this.contentTop + top + (this.contentHeight-this.drop)/2

    /// Rounding in proportion to the raised shape, as for the strip's ends, so a short tab is not
    /// all corner; capped so a tall one does not turn into a lozenge.
    member private this.raisedRadius (height:int) (cap:int) =
        max 1 (min (TabMetrics.scaled this.appearance.tabHeight cap) (height * 30 / 100))

    /// The rounding of a folder tab's top corners.
    member this.folderRadius = max 1 (min (TabMetrics.scaled this.appearance.tabHeight 10) (this.contentHeight * 40 / 100))

    /// The feet that run a folder tab into the bar are rounded half as much as its top, so they
    /// read as a slight flare rather than a second set of corners.
    member this.footRadius = max 1 (this.folderRadius / 2)

    /// The rounding of the strip's ends.
    member private this.endRadius = float32(min this.cornerRadius (this.size.height / 2))

    /// The raised shape. A folder tab is square where it meets the window and runs past it, so
    /// that edge is solid; side is how far inside the slot its sides lie, half a pixel outside it
    /// for the fill, half a pixel inside it for an outline.
    member private this.baseRaisedShape (side:float32) =
        let w,h = float32 this.size.width,float32 this.size.height
        let path = new GraphicsPath()
        match this.style with
        | FloatingTabs ->
            // A clear gap all round, in screen pixels rather than shrunk with the icon, so it shows
            // at any scale. A third as much above and below as at the sides: the same in both looked
            // wider above and below, on a shape far longer than it is tall.
            let sideGap = min this.floatingSideGap (max 0 ((this.size.width-1)/2))
            // Above a window or over a lower edge the tab runs to the strip's bottom row; under a
            // window it starts on the strip's first row. The extra pixel on that side goes into the
            // margin there so the shape keeps one height and stays centred in the strip.
            let above = if this.dock=TabDockBottom && this.direction=TabDown then 1 else 0
            let below = if this.direction=TabUp && not this.inColumn then 1 else 0
            let height = this.size.height - above - below
            let iconRoom = (height - TabMetrics.iconSide this.appearance.tabHeight)/2
            // A wider gap above and below shrinks the shape round an icon and title of the same size,
            // which then look cramped in it.
            let inset = max 1 (min ((sideGap+1)/3) (min iconRoom (height/4)))
            // Pixel k spans k-0.5 to k+0.5 here: the shape runs half a pixel up and left to sit in
            // the middle with crisp edges.
            // Give side marks their own space without moving the icon, title or close target.
            let side =
                match this.frameMaterial with
                | Some _ when this.size.width<=Dpi.scale 22 ->
                    // Leave a full face for the narrow add button.
                    float32 (min sideGap (Dpi.scale 3))
                | Some(Decorative (TabMotif.Pixel | TabMotif.Ink | TabMotif.Cassette)) when this.inColumn ->
                    float32 (min sideGap (Dpi.scale 3))
                | _ -> float32 sideGap
            let l,t,r,b = side - 0.5f,float32 (above + inset) - 0.5f,w - side - 0.5f,float32 (above + height - inset) - 0.5f
            // In a row the ends round to 40% of the shape's height at any tab height: rounder than a
            // box, short of a capsule.
            let d =
                if this.inColumn then 2.0f * float32(this.raisedRadius (height - 2 * inset) 6)
                else 0.8f * (b-t)
            let d = min d (r-l)
            path.AddArc(l,t,d,d,180.0f,90.0f)
            path.AddArc(r - d,t,d,d,270.0f,90.0f)
            path.AddArc(r - d,b - d,d,d,0.0f,90.0f)
            path.AddArc(l,b - d,d,d,90.0f,90.0f)
        | _ ->
            let rad = float32 this.folderRadius
            let inset = float32 this.raisedInset
            // Each side as its inset and corner radius. At an end of the strip the bar wraps the
            // tab's side as it does its top, with a corner that follows the bar's own; elsewhere
            // the side meets the next tab. A hovered tab fills its slot just as the active one does.
            // Pixel k spans k-0.5 to k+0.5 here: where the bar shows, the edge runs half a pixel up
            // and left onto a pixel's border, so it is crisp and the bar as wide at either end.
            let endRadius = max 1.0f (this.endRadius - inset)
            let l,rl = if this.roundLeft then inset - 0.5f,endRadius else side,rad
            // The final pixel ends at w-0.5. A stroke beyond it disappears at 1px.
            let r,rr = if this.roundRight then w - inset - 0.5f,endRadius else w - 0.5f,rad
            match this.direction with
            | TabUp ->
                let t,b = inset - 0.5f,h + 1.0f
                path.AddLine(l,b,l,t + rl)
                path.AddArc(l,t,rl * 2.0f,rl * 2.0f,180.0f,90.0f)
                path.AddArc(r - rr * 2.0f,t,rr * 2.0f,rr * 2.0f,270.0f,90.0f)
                path.AddLine(r,t + rr,r,b)
            | TabDown ->
                let t,b = -1.0f,h - inset - 0.5f
                path.AddLine(l,t,l,b - rl)
                path.AddArc(l,b - rl * 2.0f,rl * 2.0f,rl * 2.0f,180.0f,-90.0f)
                path.AddArc(r - rr * 2.0f,b - rr * 2.0f,rr * 2.0f,rr * 2.0f,90.0f,-90.0f)
                path.AddLine(r,b - rr,r,t)
        path.CloseFigure()
        path

    member private this.raisedShape side =
        match this.frameMaterial with
        | Some(Decorative motif) ->
            use shape = this.baseRaisedShape side
            let mutable box = RectangleF.Intersect(shape.GetBounds(),RectangleF(-0.5f,-0.5f,float32 this.size.width,float32 this.size.height))
            if this.style=FolderTabs && not this.isRaised then
                let drop = min (box.Height/10.f) (float32 this.raisedInset)
                box.Height <- box.Height-drop
                if this.direction=TabUp then box.Y <- box.Y+drop
            TabDecorations.shape motif box this.inColumn this.straightEdgeAtStart this.style
        | _ -> this.baseRaisedShape side

    /// A raised tab hardly lighter or darker than the bar (high contrast, or a palette that makes
    /// them alike) would vanish into it, so it is outlined.
    /// A raised tab the bar's own colour, as in high contrast, is outlined so it still shows. One
    /// only as light or dark as the bar, a deep tab colour on a dark bar, stands out by its colour.
    member private this.needsOutline =
        TextContrast.ratio this.fillColor this.barColor < 1.25 &&
        Theme.OkLab.distance this.fillColor this.barColor < 0.1

    // A pixel spans half a unit either side of its centre.
    member private this.baseFillPath =
        let path = new GraphicsPath()
        let separate = this.style=JoinedTabs && this.sketch
        let drop = float32 this.drop
        let l,t = -0.5f,(if this.direction=TabUp then drop else 0.f)-0.5f
        let rgt = float32 this.size.width-0.5f
        let btm = float32 this.size.height-0.5f-(if this.direction=TabDown then drop else 0.f)
        let r = if separate then min this.endRadius (float32 this.size.width/2.f) else this.endRadius
        let rl = if separate || this.roundLeft then r else 0.0f
        let rr = if separate || this.roundRight then r else 0.0f
        match this.direction with
        | TabUp ->
            path.AddLine(l, btm, l, t + rl)
            if rl > 0.0f then path.AddArc(l, t, rl * 2.0f, rl * 2.0f, 180.0f, 90.0f)
            path.AddLine(l + rl, t, rgt - rr, t)
            if rr > 0.0f then path.AddArc(rgt - rr * 2.0f, t, rr * 2.0f, rr * 2.0f, 270.0f, 90.0f)
            path.AddLine(rgt, t + rr, rgt, btm)
        | TabDown ->
            path.AddLine(l, t, l, btm - rl)
            if rl > 0.0f then path.AddArc(l, btm - rl * 2.0f, rl * 2.0f, rl * 2.0f, 180.0f, -90.0f)
            path.AddLine(l + rl, btm, rgt - rr, btm)
            if rr > 0.0f then path.AddArc(rgt - rr * 2.0f, btm - rr * 2.0f, rr * 2.0f, rr * 2.0f, 90.0f, -90.0f)
            path.AddLine(rgt, btm - rr, rgt, t)
        path.CloseFigure()
        path

    member internal this.fillPath =
        match this.frameMaterial with
        | Some(Decorative motif) when this.style=JoinedTabs ->
            let y = if this.direction=TabUp || motif=TabMotif.Cassette then this.drop else 0
            let box = RectangleF(-0.5f,float32 y-0.5f,float32 this.size.width,float32 (this.size.height-this.drop))
            TabDecorations.shape motif box this.inColumn this.straightEdgeAtStart this.style
        | _ -> this.baseFillPath

    /// Keep separate hit targets even when the whole strip only has room for icons.
    member private this.stackButton =
        let head =
            match this.displayInfo.stack with
            | Some(AccordionHead(n,opened)) when not this.inColumn -> Some(n,opened,if opened then 90 else -90)
            | Some(AccordionHead(n,opened) | DropdownHead(n,opened)) -> Some(n,opened,if opened then 180 else 0)
            | _ -> None
        match head with
        | None -> None
        | Some(n,opened,angle) ->
            let h = this.appearance.tabHeight
            let scaled = TabMetrics.scaled h
            let icon = TabMetrics.iconSide h
            let side = min this.contentHeight (scaled 16)
            let count = string n
            let badge = TabMetrics.stackCountWidth h count.Length
            let arrow = TabMetrics.stackArrowWidth h
            let gap = TabMetrics.stackIconGap h
            let rect x width height = Rect(Pt(x,this.contentTop+(this.contentHeight-height)/2),Sz(width,height))
            let bounds,glyph =
                if this.onlyIcon then
                    let available = max 2 (this.size.width-3*gap)
                    let compact = (available+1)/2 + (if badge>side+gap then available/10 else 0)
                    let button = min (badge+arrow) (max (available-icon) (min badge compact))
                    let glyph = max 1 (min icon (available-button))
                    let left = max 0 ((this.size.width-button-gap-glyph)/2)
                    rect left button (min this.contentHeight (scaled 22)),rect (left+button+gap) glyph glyph
                else
                    // The leading control and the usual trailing Close have the icon and title between them.
                    let room = this.size.width-2*this.edgeWidth-gap-icon-scaled 5
                    let reserve = if this.displayInfo.isPinned then this.closeButtonSize.width else scaled 8
                    let width = min (badge+arrow) (max 1 (room-reserve))
                    rect this.edgeWidth width (min this.contentHeight (scaled 22)),rect (this.edgeWidth+width+gap) icon icon
            // Trim the number's padding before dropping the arrow on the narrowest tabs.
            let available = bounds.width-scaled 10
            let labelWidth = if available<badge-scaled 5 then bounds.width else min available badge
            Some { buttonBounds=bounds; count=count; angle=angle; opened=opened; badge=Sz(labelWidth,side); iconBounds=glyph }

    member private this.iconSize =
        match this.stackButton with
        | Some button -> button.iconBounds.size
        | None ->
            let side = TabMetrics.iconSide this.appearance.tabHeight
            Sz(side,side)

    member private this.iconLocation =
        match this.stackButton with
        | Some button -> button.iconBounds.location
        | None ->
            let side = this.iconSize.width
            let x =
                // Keep icons aligned as the user resizes the column.
                if this.inColumn then min ((max 0 (this.size.width - side)) / 2) ((Dpi.scale (fst SettingsCatalog.columnWidthRange) - Dpi.scale 8 - side) / 2)
                elif this.onlyIcon then (this.size.width-side)/2
                else this.edgeWidth
            Pt(x,this.contentTop+(this.contentHeight-side)/2)

    /// Fit the dots into existing padding. Tagging never changes the icon, stack or title layout.
    member this.tagDots =
        let tags = this.displayInfo.tagDots
        if tags.IsEmpty then [] else
        let scaled = TabMetrics.scaled this.appearance.tabHeight
        let gap = scaled 2
        let left,right =
            match this.stackButton with
            | Some button when button.buttonBounds.x<=gap ->
                // A compact stack leaves only the gap between the count and the icon.
                button.buttonBounds.right,button.iconBounds.x
            | stack ->
                let right = match stack with Some button -> button.buttonBounds.x | None -> this.iconLocation.x
                let inset = if this.style=FloatingTabs then this.floatingSideGap else 0
                let side = Theme.activeIndicator this.displayInfo.activeIndicator this.appearance.tabEffects.indicator
                let beforeOrAfter x width =
                    if right-x-width>=scaled 3 then x+width,right else 0,min x right
                if side="Side" then
                    let edge = if this.style=FolderTabs && this.roundLeft then this.raisedInset else inset
                    let frame = this.stroke |> Option.map fst |> Option.defaultValue 0
                    beforeOrAfter (edge+TabMetrics.indicatorInset frame) (TabMetrics.sideIndicatorWidth())
                elif this.inColumn && this.stripeColor.IsSome then beforeOrAfter (Dpi.scale 2) (Dpi.scale 3)
                elif right-inset>=scaled 4 then inset,right
                else 0,right
        let room = right-left
        let padding =
            if room>=scaled 9 then gap
            elif room>=scaled 5 then scaled 1
            else 0
        let diameter = min (scaled 6) ((this.contentHeight-scaled 3-2*gap)/3)
        let size = min diameter (room-2*padding)
        if size<2 then [] else
        let x = right-padding-size
        let step = size+gap
        let y = this.contentTop+(this.contentHeight-size-(tags.Length-1)*step)/2
        tags |> List.mapi(fun index color -> Rectangle(x,y+index*step,size,size),color)

    /// Float beside the icon, aligned to its vertical centre.
    member private this.hintSprite =
        match this.displayInfo.numberBadge with
        | Some label when not this.isTop ->
            let side = min this.contentHeight (TabMetrics.scaled this.appearance.tabHeight 14)
            let width =
                if label.Length=1 then side
                else
                    use bitmap = new Bitmap(1,1)
                    use graphics = Graphics.FromImage(bitmap)
                    use font = TabMetrics.font (side-2) FontStyle.Bold
                    max side (int (ceil (graphics.MeasureString(label,font).Width)))
            let x =
                if this.displayInfo.tagDots.IsEmpty then max 0 (this.iconLocation.x-width-Dpi.scale 1)
                else this.iconLocation.x
            let point = Pt(x,this.iconLocation.y+(this.iconSize.height-side)/2)
            Some(point,NumberBadgeSprite.create label (Sz(width,side)) this.fillColor :> ISprite)
        | None when this.displayInfo.selected ->
            // A stack's count and arrow have their own leading space.
            let start = this.stackButton |> Option.map(fun button -> button.buttonBounds.right) |> Option.defaultValue 0
            let side = min (max 1 (this.size.width-start)) (min this.contentHeight (TabMetrics.scaled this.appearance.tabHeight 12))
            let left = if this.displayInfo.tagDots.IsEmpty then this.iconLocation.x-side/2 else this.iconLocation.x
            let x = min (this.size.width-side) (max start left)
            let y = max this.contentTop (this.iconLocation.y-side/3)
            Some(Pt(x,y),SelectionTick(side,this.fillColor) :> ISprite)
        | _ -> None

    // Beside a centred icon there is room only for a smaller button.
    member private this.closeButtonSize =
        let icon = TabMetrics.iconSide this.appearance.tabHeight
        let side = if this.onlyIcon then max 1 (icon * 5 / 8) else icon
        Sz(side,side)

    member private this.closeButtonLocation =
        let inset = if this.onlyIcon then TabMetrics.scaled this.appearance.tabHeight 4 else this.edgeWidth
        let x = this.size.width - inset - this.closeButtonSize.width
        let y = this.contentTop + (this.contentHeight - this.closeButtonSize.height) / 2
        Pt(x, y)

    /// A tight stack keeps the disclosure button. Middle-click and the tab menu still close.
    member private this.closeButtonFits =
        let scaled = TabMetrics.scaled this.appearance.tabHeight
        match this.stackButton with
        | Some button ->
            let space = if this.onlyIcon then scaled 8 else scaled 17
            this.closeButtonLocation.x >= button.iconBounds.right + space
        | None -> not this.onlyIcon || this.closeButtonLocation.x >= this.iconLocation.x + this.iconSize.width + scaled 2

    // Ordinary tabs reserve Close's space so titles stay still on hover. With icons only
    // it shows on the pointed-at tab alone, so the strip stays a row of icons.
    /// A pinned tab has a pin there instead: it closes from its menu, by middle-click or from
    /// its own window.
    /// Shown on the active tab only, a click on another tab cannot land on its close button.
    member this.showCloseButton =
        let pointed = this.hover.IsSome || this.captured.IsSome
        if this.displayInfo.isPinned || this.displayInfo.closeButton="Never" then false
        elif this.displayInfo.closeButton="Active" then this.isTop && not this.onlyIcon && this.closeButtonFits
        else (pointed || (this.isTop && not this.onlyIcon)) && this.closeButtonFits

    /// With no close button ever, the title takes its room; a pinned tab keeps it for the pin.
    member private this.closeButtonRoom =
        if this.displayInfo.closeButton="Never" && not this.displayInfo.isPinned then 0 else this.closeButtonSize.width

    member private this.titleWidth = TabTitle.measure this.displayInfo.text this.displayInfo.textFont this.contentHeight

    member this.textLocation =
        let x = this.iconLocation.x + this.iconSize.width + TabMetrics.scaled this.appearance.tabHeight 5
        Pt(x,this.contentTop)

    member this.textSize =
        let reserve =
            if this.displayInfo.stack.IsSome && not this.displayInfo.isPinned && not this.showCloseButton then 0
            else this.closeButtonRoom
        let width = this.size.width-this.edgeWidth-reserve-this.textLocation.x
        Sz(max 0 width,this.contentHeight)

    /// Whether the title shows only in part: cut by the ellipsis, or not drawn beside the icon.
    member this.titleCut =
        if this.onlyIcon then this.displayInfo.text<>""
        else this.titleWidth > this.textSize.width

    member internal this.photo =
        match this.appearance.tabEffects.fill with
        | ImageFill(_,ActiveOnlyImage,_) when not this.isTop -> false
        | ImageFill _ -> not this.filled && this.displayInfo.bgColor.IsNone && not SystemInformation.HighContrast
        | _ -> false

    member private this.inkOver (area:Rectangle) part =
        let preferred = this.preferredInk
        match this.appearance.tabEffects.fill with
        | ImageFill(image,layout,frame) when this.photo ->
            let extent =
                if frame.IsEmpty && this.style<>JoinedTabs && this.isRaised then
                    use shape = this.raisedShape -0.5f
                    shape.GetBounds()
                else RectangleF(-0.5f,-0.5f,float32 this.size.width,float32 this.size.height)
            TabMaterials.photoInk image layout frame extent this.fillColor this.isTop this.isRaised this.onlyIcon area preferred part
        | _ -> TextContrast.readable preferred this.fillColor,None

    member private this.inkAt area = this.inkOver area TabMaterials.Glyph |> fst

    member internal this.solidTextColor = TextContrast.readable this.preferredInk this.fillColor

    member private this.photoTitleInk (g:Graphics) (bounds:Rectangle) =
        let size = TabTitle.visibleSize g this.displayInfo.text this.displayInfo.textFont bounds
        let w,h = min bounds.Width (int (ceil size.Width)),min bounds.Height (int (ceil size.Height))
        let area = Rectangle(bounds.X,bounds.Y+(bounds.Height-h)/2,w,h)
        let ink,background = this.inkOver area TabMaterials.Title
        ink,background |> Option.map(fun color -> color,size.Width)

    member this.textColor =
        if not this.photo then this.solidTextColor
        elif this.onlyIcon || String.IsNullOrWhiteSpace this.displayInfo.text then
            this.inkAt (Rectangle(this.size.width/2,this.size.height/2,1,1))
        else
            use image = new Bitmap(1,1)
            use g = Graphics.FromImage(image)
            g.TextRenderingHint <- Text.TextRenderingHint.AntiAliasGridFit
            this.photoTitleInk g (Rect(this.textLocation,this.textSize).Rectangle) |> fst

    member this.drawSeparator(g:Graphics) =
        if this.showLeftSeparator then
            let inset = float32 this.size.height * 0.28f
            use pen = new Pen(this.separatorColor,1.0f)
            g.DrawLine(pen,0.0f,inset,0.0f,float32 this.size.height-inset)

    /// Bars follow the straight edge facing the window.
    member private this.straightEdgeAtStart = TabMetrics.straightEdgeAtStart this.dock this.direction

    member internal this.indicatorSource =
        if SystemInformation.HighContrast then SystemColors.Highlight
        else this.appearance.tabEffects.accentColor |> Option.defaultWith(fun () -> ThemeService.accent (Theme.darkBar this.fillColor))

    member internal this.indicatorColor = TextContrast.readable this.indicatorSource this.fillColor

    /// The exposed tape edge is the casing, not an entire strip of white paper.
    member internal this.collapsedColor =
        match this.frameMaterial with
        | Some(Decorative TabMotif.Cassette) ->
            let shell = this.appearance.tabBorderColor
            if this.isTop then this.indicatorSource else Theme.blend 0.18 this.fillColor shell
        | _ -> this.fillColor

    /// Stripes and indicators must agree on which edge is already occupied.
    member private this.indicator =
        let effects = this.appearance.tabEffects
        if this.isTop then
            Theme.activeIndicator this.displayInfo.activeIndicator effects.indicator
        elif effects.inactiveEdgeAccent &&
             not this.filled && this.displayInfo.bgColor.IsNone && not SystemInformation.HighContrast then "Edge"
        else "Off"

    /// An edge indicator takes precedence over a stripe. Column stripes keep their own inset.
    member this.stackLineColor =
        if this.indicator="Edge" then Some this.indicatorColor
        elif this.inColumn then None
        else this.stripeColor

    member internal this.drawIndicator(g:Graphics) =
        let style = this.indicator
        // Outlines follow the tab surface, including floating and side tabs.
        if style<>"Off" && style<>"Outline" then
            let state = g.Save()
            use path =
                if this.style=JoinedTabs || not (this.isRaised || this.decorated) then
                    this.fillPath
                else this.raisedShape -0.5f
            g.SetClip(path,CombineMode.Intersect)
            let bounds = path.GetBounds()
            let left,top = max 0 (int (ceil bounds.Left)),max 0 (int (ceil bounds.Top))
            let right,bottom = min this.size.width (int (ceil bounds.Right)),min this.size.height (int (ceil bounds.Bottom))
            let x,y,w,h = if this.inColumn then top,left,bottom-top,right-left else left,top,right-left,bottom-top
            let rectangle along across length depth =
                if this.inColumn then Rectangle(across,along,depth,length) else Rectangle(along,across,length,depth)
            let accent = this.indicatorColor
            use brush = new SolidBrush(accent)
            let thickness = max 1 (min (Dpi.scale 2) (min w h))
            // Leave the theme's frame visible, including when it uses a different colour.
            let frame = this.stroke |> Option.map fst |> Option.defaultValue 0
            let inset = TabMetrics.indicatorInset frame
            let edge gap = if this.straightEdgeAtStart then y+gap else y+h-thickness-gap
            match style with
            | "Edge" when this.sketch && this.inColumn ->
                let start,length = TabSketch.columnSpan bounds
                let gap = max (float32 (Dpi.scaleF 3.0)) (float32 (frame+thickness))
                let baseline = if this.straightEdgeAtStart then bounds.Left+gap else bounds.Right-gap
                g.SmoothingMode <- SmoothingMode.AntiAlias
                g.TranslateTransform(baseline,0.f)
                g.RotateTransform(90.f)
                TabSketch.underline g accent start (start+length) 0.f
            | "Edge" when this.sketch ->
                let margin = max frame (min (Dpi.scale 4) (w/5))
                let first,last = left+margin,right-margin
                let start,finish =
                    if this.onlyIcon || String.IsNullOrWhiteSpace this.displayInfo.text then first,last
                    else
                        let area = Rect(this.textLocation,this.textSize).Rectangle
                        let title = TabTitle.visibleSize g this.displayInfo.text this.displayInfo.textFont area
                        max first area.Left,min last (area.Left+int (ceil title.Width)+Dpi.scale 3)
                let gap = min (h/3) (max (frame+thickness) (h/6))
                let baseline = if this.straightEdgeAtStart then top+gap else bottom-gap
                g.SmoothingMode <- SmoothingMode.AntiAlias
                TabSketch.underline g accent (float32 start) (float32 finish) (float32 baseline)
            | "Side" ->
                // Stay beside the leading icon regardless of where the strip is docked.
                let width = min (TabMetrics.sideIndicatorWidth()) (right-left-inset-frame)
                let length = min (Dpi.scale 16) (bottom-top-2*inset)
                if width>0 && length>width then
                    let radius = float32 width/2.f
                    let cx = float32 (left+inset)+radius-0.5f
                    let cy = float32 (top+bottom-1)/2.f
                    let half = float32 length/2.f-radius
                    use pen = new Pen(accent,float32 width,StartCap=LineCap.Round,EndCap=LineCap.Round)
                    g.SmoothingMode <- SmoothingMode.AntiAlias
                    g.DrawLine(pen,cx,cy-half,cx,cy+half)
            | "Bar" ->
                let length = min w (max thickness (min (Dpi.scale 20) (w/2)))
                let gap = min inset (max 0 ((h-thickness)/2))
                let mark = rectangle (x+(w-length)/2) (edge gap) length thickness
                use pen = new Pen(accent,float32 thickness,StartCap=LineCap.Round,EndCap=LineCap.Round)
                let radius = float32 thickness/2.f
                let a,b = float32 mark.X+radius-0.5f,float32 mark.Y+radius-0.5f
                g.DrawLine(pen,a,b,a+float32(mark.Width-thickness),b+float32(mark.Height-thickness))
            | _ ->
                // Cover whole pixels at the edge without blending in the tab underneath.
                g.SmoothingMode <- SmoothingMode.None
                if w>2*frame && h>=2*frame+thickness then
                    g.FillRectangle(brush,rectangle (x+frame) (edge frame) (w-2*frame) thickness)
            g.Restore(state)

    member private this.textured =
        match this.appearance.tabEffects.fill with
        | ImageFill _ -> this.photo
        | MaterialFill _ -> not this.filled && this.displayInfo.bgColor.IsNone && not SystemInformation.HighContrast
        | _ -> false

    member private this.outlineColor =
        let effects = this.appearance.tabEffects
        let specified = effects.stroke |> Option.bind(fun s -> if s.activeWidth>0 then s.activeColor else None)
        // Title ink already accounts for the brightest part of a texture or gradient.
        if SystemInformation.HighContrast || (this.textured && specified.IsNone) then this.textColor
        else
            let ink = specified |> Option.map(fun c -> TextContrast.readable c this.fillColor)
                                |> Option.defaultWith(fun () -> this.indicatorColor)
            match this.gradient with
            | Some(last,_) when TextContrast.ratio ink last<3.0 -> this.textColor
            | _ -> ink

    member internal this.stroke =
        let effects = this.appearance.tabEffects
        // The theme owns each nonzero frame. Outline only supplies a missing active frame.
        match effects.stroke with
        | Some s when not SystemInformation.HighContrast && (if this.isTop then s.activeWidth else s.inactiveWidth)>0 ->
            let width,colour = if this.isTop then s.activeWidth,s.activeColor else s.inactiveWidth,s.inactiveColor
            let ink = colour |> Option.orElse effects.accentColor |> Option.defaultValue this.appearance.tabBorderColor
            Some(Dpi.scale width,ink)
        | _ when this.indicator="Outline" -> Some(Dpi.scale 2,this.outlineColor)
        | _ -> None

    member private this.gradient =
        match this.appearance.tabEffects.fill with
        | GradientFill(last,angle) when this.isTop && not this.filled && this.displayInfo.bgColor.IsNone && not SystemInformation.HighContrast ->
            Some(last,angle)
        | _ -> None

    member internal this.atOffset (point:Pt) =
        let appearance = TabMaterials.offset point.x point.y this.appearance
        if obj.ReferenceEquals(appearance,this.appearance) then this else {this with appearance=appearance}

    member private this.glass =
        this.appearance.tabEffects.glassLayer.IsSome && not this.filled &&
        this.displayInfo.bgColor.IsNone && not SystemInformation.HighContrast

    member internal this.paintFill (g:Graphics) (path:GraphicsPath) extent =
        if this.glass then
            let weight = if this.isTop then TabGlass.active elif this.isRaised then TabGlass.hovered else TabGlass.resting
            use brush = TabGlass.brush this.appearance this.fillColor this.textColor weight path
            // A raised tab replaces the translucent fill of its own slot.
            let mode = g.CompositingMode
            g.CompositingMode <- CompositingMode.SourceCopy
            g.FillPath(brush,path)
            g.CompositingMode <- mode
        elif this.decorated then
            TabSurface.paint g path this.fillColor None
        elif this.textured then
            let ink = if this.photo then Color.Empty else this.textColor
            TabMaterials.paint g path this.appearance this.fillColor ink this.isTop this.isRaised this.onlyIcon extent
        else
            let gradient = this.gradient |> Option.map(fun (last,angle) ->
                last,angle,extent |> Option.defaultWith path.GetBounds)
            TabSurface.paint g path this.fillColor gradient

    /// A folder's feet are separate sprites. Continue the surface across the seam.
    member internal this.paintFoot dx dy g path =
        let extent =
            if not this.textured && this.gradient.IsNone then None else
            use shape = this.raisedShape -0.5f
            let mutable bounds = shape.GetBounds()
            bounds.Offset(float32 dx,float32 dy)
            Some bounds
        this.paintFill g path extent

    member private this.paintShape(g:Graphics,path:GraphicsPath,stroke) =
        this.paintFill g path None
        match this.frameMaterial with
        | Some(Decorative motif) ->
            let cardLayout =
                if motif<>TabMotif.MagicCards then TabDecorations.CompactCard,None else
                let detail = TabDecorations.cardDetail this.appearance.tabHeight
                if detail=TabDecorations.CompactCard || not this.isTop || this.onlyIcon then detail,None else
                // Follow the trailing control, never the measured title.
                let x =
                    if this.showCloseButton || this.displayInfo.isPinned then this.closeButtonLocation.x - Dpi.scale 12
                    else this.size.width - this.edgeWidth - Dpi.scale 10
                detail,(if x >= this.textLocation.x+Dpi.scale 9 then Some x else None)
            TabDecorations.paint g path motif this.fillColor this.textColor this.appearance.tabBorderColor
                                 this.indicatorSource this.isTop this.inColumn this.straightEdgeAtStart
                                 this.displayInfo.icon cardLayout
        | _ -> ()
        match stroke with
        | None when this.sketch ->
            let ink = TextContrast.readable this.appearance.tabBorderColor this.fillColor
            TabSketch.frame g path ink this.isTop (this.style=FloatingTabs) this.inColumn this.straightEdgeAtStart
        | Some(width,ink:Color) when width>0 ->
            // Keep the entire stroke inside the same curves as the fill at every scale.
            let state = g.Save()
            g.SetClip(path,CombineMode.Intersect)
            let inner = this.size.height-2*width
            if inner>0 && this.omitLeftStroke then g.ExcludeClip(Rectangle(0,width,width,inner))
            if inner>0 && this.omitRightStroke then g.ExcludeClip(Rectangle(this.size.width-width,width,width,inner))
            use pen = new Pen(ink,2.f*float32 width,LineJoin=LineJoin.Round)
            g.DrawPath(pen,path)
            g.Restore(state)
        | _ -> ()

    /// The add button uses the same tab surface with its own glyph and hit target.
    member this.drawSurface(g:Graphics) =
        use path = this.fillPath
        let stroke = this.stroke
        match this.style with
        | JoinedTabs -> this.paintShape(g,path,stroke)
        | _ when this.textured && not this.decorated && not this.isRaised && stroke.IsNone -> this.paintFill g path None
        | FolderTabs | FloatingTabs ->
            let color = if this.isRaised then this.barColor else this.fillColor
            use bar =
                if this.glass || this.textured then TabMaterials.barBrush this.appearance color path
                else new SolidBrush(color) :> Brush
            g.FillPath(bar, path)
            if this.isRaised || stroke.IsSome || this.decorated then
                use raised = this.raisedShape -0.5f
                match this.frameMaterial with
                | Some(Decorative (TabMotif.Neon | TabMotif.MagicCards | TabMotif.Sticky | TabMotif.Comic as motif)) ->
                    TabDecorations.underlay g path raised motif this.appearance.tabBorderColor this.indicatorSource this.isTop
                | _ -> ()
                this.paintShape(g,raised,stroke)
                if stroke.IsNone && not this.decorated && not this.glass && this.needsOutline &&
                   (this.indicator<>"Outline" || SystemInformation.HighContrast) then
                    use outline = this.raisedShape 0.5f
                    use pen = new Pen(this.appearance.tabBorderColor, 1.0f)
                    g.DrawPath(pen, outline)
        if stroke.IsNone && not this.decorated then this.drawSeparator(g)

    interface ISpriteHitTest with
        member this.containsPoint pt =
            // The centre of the slot is filled even under a raised tab. Preserve pixel
            // testing at rounded edges and for custom transparent backgrounds.
            if not (Rect(Pt(),this.size).containsPoint pt) then false
            else
                let inset = int (ceil this.endRadius) + 1
                let background = if this.style<>JoinedTabs && this.isRaised then this.barColor else this.fillColor
                let drop = this.drop
                if background.A=255uy && pt.x>=inset && pt.x<this.size.width-inset && pt.y>drop && pt.y<this.size.height-1-drop then true
                else
                    let image = (this :> ISprite).image
                    try image.containsPoint pt
                    finally image.bitmap.Dispose()

    interface ISprite with
        member this.image =
            let img = Img(this.size)
            use g = img.graphics
            this.drawSurface(g)
            let indicator = this.indicator
            // Paint the attached edge once for the whole stack, including theme indicators.
            let stacked = this.displayInfo.stack |> Option.exists(fun mark -> mark.inAccordion)
            match this.stripeColor with
            | Some color when this.inColumn || not stacked || indicator="Edge" ->
                let state = g.Save()
                use path = this.fillPath
                g.SetClip(path)
                use stripe = new SolidBrush(color)
                match this.dock with
                | TabDockLeft | TabDockRight ->
                    let thickness = min this.size.width (Dpi.scale 3)
                    let inset = Dpi.scale 2
                    let opensLeft =
                        match indicator with
                        | "Off" | "Outline" -> not this.straightEdgeAtStart
                        | "Side" -> true
                        | _ -> this.straightEdgeAtStart
                    let x = if opensLeft then this.size.width-inset-thickness else inset
                    let length = max thickness (min (Dpi.scale 20) (this.size.height-Dpi.scale 12))
                    let y = (this.size.height-length)/2
                    use mark = new GraphicsPath()
                    mark.AddArc(x,y,thickness,thickness,180.0f,180.0f)
                    mark.AddArc(x,y+length-thickness,thickness,thickness,0.0f,180.0f)
                    mark.CloseFigure()
                    g.FillPath(stripe,mark)
                | TabDockTop | TabDockBottom ->
                    let thickness = TabMetrics.stripeThickness this.size.height
                    g.SmoothingMode <- SmoothingMode.None
                    let atBottom =
                        match indicator with
                        | "Off" | "Side" | "Outline" -> this.direction=TabUp
                        | _ -> this.straightEdgeAtStart
                    let y = if atBottom then this.size.height-thickness else 0
                    g.FillRectangle(stripe,0,y,this.size.width,thickness)
                g.Restore(state)
            | _ -> ()
            if not (stacked && indicator="Edge") then this.drawIndicator(g)
            match this.tagDots with
            | [] -> ()
            | dots ->
                let surface = this.fillColor
                let drop = if this.dimIcon then TagDot.dimming (this.fillColorFor true) surface else 0.0
                for bounds,color in dots do
                    TagDot.draw g surface drop bounds color
            if this.onlyIcon.not && not (String.IsNullOrWhiteSpace this.displayInfo.text) then
                let bounds = Rect(this.textLocation,this.textSize).Rectangle
                if bounds.Width>0 then
                    if this.glass || this.photo then g.TextRenderingHint <- Text.TextRenderingHint.AntiAliasGridFit
                    let ink,background =
                        if this.photo then this.photoTitleInk g bounds
                        else this.solidTextColor,None
                    use brush = new SolidBrush(ink)
                    TabTitle.layout g this.displayInfo.text this.displayInfo.textFont bounds (Some brush) background |> ignore
            img
        member this.children =
            // A member just entering the row can be narrower than its icon for a few frames.
            if this.onlyIcon && this.size.width<TabMetrics.iconSide this.appearance.tabHeight &&
               this.displayInfo.stack=Some ExpandedMember then List2() else
            List2([
                yield this.stackButton |> Option.map(fun button ->
                    button.buttonBounds.location,StackButtonSprite(button,this.fillColor,this.hover=Some TabStack) :> ISprite)
                yield this.hintSprite
                let icon = this.iconSprite
                let pad = (icon :?> IconSprite).padding
                yield Some(this.iconLocation.add(Pt(-pad,-pad)),icon)
                if this.showCloseButton then yield Some(this.closeButtonLocation, this.closeButtonSprite)
                elif this.displayInfo.isPinned && not this.onlyIcon then
                    let ink = this.inkAt (Rect(this.closeButtonLocation,this.closeButtonSize).Rectangle)
                    yield Some(this.closeButtonLocation, ({ foreColor=ink; size=this.closeButtonSize } : PinMarkSprite) :> ISprite)
                ]).choose(id)

/// The concave foot where an active folder tab meets the bar beside it. It is drawn over
/// the neighbouring tab, so it never takes the pointer from that tab.
type TabFootSprite = {
    paint: Graphics -> GraphicsPath -> unit
    radius: int
    onLeft: bool
    direction: TabDirection
    } with
    interface ISpriteHitTest with
        member this.containsPoint _ = false
    interface ISprite with
        member this.image =
            let img = Img(Sz(this.radius, this.radius))
            use g = img.graphics
            let r = float32 this.radius
            use path = new GraphicsPath()
            // Laid out as the left foot of an upward tab: the corner at the tab's foot is filled,
            // a quarter circle round the far corner cut away. It runs half a pixel past the tab's
            // side and the window edge so neither seam shows.
            path.AddLine(r, 0.0f, r + 0.5f, 0.0f)
            path.AddLine(r + 0.5f, 0.0f, r + 0.5f, r + 0.5f)
            path.AddLine(r + 0.5f, r + 0.5f, 0.0f, r + 0.5f)
            path.AddLine(0.0f, r + 0.5f, 0.0f, r)
            path.AddArc(-r, -r, 2.0f * r, 2.0f * r, 90.0f, -90.0f)
            path.CloseFigure()
            let mirrorX,mirrorY = not this.onLeft,this.direction = TabDown
            use flip = new Matrix((if mirrorX then -1.0f else 1.0f), 0.0f, 0.0f, (if mirrorY then -1.0f else 1.0f),
                                  (if mirrorX then r else 0.0f), (if mirrorY then r else 0.0f))
            path.Transform(flip)
            this.paint g path
            img
        member this.children = List2()

/// A bar an app keeps over its own window's edge, such as a remote desktop's connection bar over
/// its full-screen window, sits where the tabs would. The tabs keep their place when that is clear,
/// else take the nearest one that is, else stay where they were.
module StripRoom =
    let place (blocked:(float * float) list) (high:float) (span:float) (wanted:float) =
        let clear x = blocked |> List.forall(fun (left,right) -> x+span <= left || x >= right)
        if clear wanted then wanted
        else
            wanted :: (blocked |> List.collect(fun (left,right) -> [left-span; right]))
            |> List.filter(fun x -> x >= 0.0 && x+span <= high && clear x)
            |> List.sortBy(fun x -> abs(x-wanted))
            |> List.tryHead
            |> Option.defaultValue wanted

module TabAddButton =
    let width height = max 0 (min (Dpi.scale 22) (height-2))
    /// A hover button borrows space past the row when available. Fit only the shortfall
    /// beside the tabs before hover so the last tab and the caption buttons stay reachable.
    let hoverReserve (size:Sz) (room:Rectangle option) =
        match room with
        | Some area ->
            let side = min (width size.height) (max 0 (size.width-2))
            min size.width (max 0 (size.width+side-area.Right))
        | None -> 0

    let visible mode hovered = mode="Always" || (mode="Hover" && hovered)

    /// Expand the actual glyph by whole pixels on all four sides. A separately
    /// scaled square can land half a pixel off centre at fractional DPI.
    let faceBounds (glyph:Rectangle) =
        let pad = min (Dpi.scale 3) (min glyph.X glyph.Y)
        let mutable rect = RectangleF.op_Implicit (Rectangle.Inflate(glyph,pad,pad))
        rect.Offset(-0.5f,-0.5f)
        rect,pad

    let photoBacking (g:Graphics) glyph (color:Color) (ink:Color) =
        let bounds,pad = faceBounds glyph
        let mutable rect = bounds
        let radius = float32 (Dpi.scale 4)
        use shape = DrawingPaths.rounded rect radius
        use fill = new SolidBrush(color)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.FillPath(fill,shape)
        // Keep the lower edge visible when the photo is as dark as the backing.
        if pad>=2 then
            rect.Inflate(-0.5f,-0.5f)
            use edge = DrawingPaths.rounded rect (radius-0.5f)
            use pen = new Pen(Color.FromArgb(60,ink),1.f)
            g.DrawPath(pen,edge)

type AddButtonSprite = {
    drawSurface: Graphics -> unit
    frameCenterY: int option
    size: Sz
    inColumn: bool
    background: Color
    foreground: Color
    photoBacking: Color
    hover: bool
    captured: bool
    } with
    interface ISpriteHitTest with
        member this.containsPoint pt = Rect(Pt(),this.size).containsPoint pt
    interface ISprite with
        member this.children = List2()
        member this.image =
            let image = Img(this.size)
            use g = image.graphics
            g.SmoothingMode <- SmoothingMode.AntiAlias
            this.drawSurface g
            let available = min this.size.width this.size.height
            let length =
                if this.frameCenterY.IsSome then max 1 (min (Dpi.scale 9) (available*2/5))
                else max 1 (min (Dpi.scale 12) (available*2/3))
            let stroke = min length (Dpi.scale 2)
            // Matching parity puts both strokes on whole pixels with equally long arms.
            let arm = (length-stroke)/2
            let side = 2*arm+stroke
            let x = (this.size.width-side)/2
            let y =
                match this.frameCenterY with
                | Some center -> max 0 (min (this.size.height-side) (center-side/2))
                | None -> (this.size.height-side)/2
            let background = if this.photoBacking.IsEmpty then this.background else this.photoBacking
            use ink = new SolidBrush(TextContrast.readable this.foreground background)
            // In a column the whole row already highlights. Only outline the strokes on photos.
            if not this.inColumn then
                let glyph = Rectangle(x,y,side,side)
                if not this.photoBacking.IsEmpty then
                    TabAddButton.photoBacking g glyph this.photoBacking this.foreground
                elif this.hover || this.captured then
                    let face,_ = TabAddButton.faceBounds glyph
                    TabButtonFace.draw g face ink.Color this.captured
            g.SmoothingMode <- SmoothingMode.None
            let draw (brush:Brush) pad =
                g.FillRectangle(brush,x-pad,y+arm-pad,side+2*pad,stroke+2*pad)
                g.FillRectangle(brush,x+arm-pad,y-pad,stroke+2*pad,side+2*pad)
            if this.inColumn && not this.photoBacking.IsEmpty then
                use rim = new SolidBrush(this.photoBacking)
                draw rim (Dpi.scale 1)
            draw ink 0
            image

/// The collapsed row supplies the anchor and the range for dragging it along the window.
type ExpandedRow = {
    spans: (int * int) array
    foldedLayout: float * float
    foldedSpan: float
    /// Destination and original width of a tab sliding past unequal stack slots.
    dragSlot: (int * int) option
}

type ColumnReveal =
    /// The following rows move as one. With count zero only a closing gap remains.
    | RevealRows of first:int * count:int * pixels:int
    /// Several app stacks may fold at once, with other tabs between their members.
    | MovingRows of spans:(int * int) array * pixels:int
    member this.hidden step =
        match this with
        | RevealRows(_,count,pixels) -> count*step-pixels
        | MovingRows(spans,pixels) -> spans.Length*step-pixels
    member this.offset step index =
        match this with
        | RevealRows(first,count,pixels) ->
            let y = index*step
            if index>=first+count then y-this.hidden step
            else min y (first*step+pixels)
        | MovingRows(spans,_) -> fst spans.[index]
    member this.extent step index =
        match this with
        | RevealRows _ -> this.offset step (index+1) - this.offset step index
        | MovingRows(spans,_) -> let top,bottom = spans.[index] in bottom-top

type TabStripSprite<'id> when 'id : equality = {
    tabs: Map2<'id, TabDisplayInfo>
    appearance: TabAppearanceInfo
    hover: ('id * TabPart) option
    captured : ('id * TabPart) option
    lorder: List2<'id>
    zorder: List2<'id>
    size: Sz
    slide: ('id * int) option
    alignment: Bemo.TabAlignment
    direction: TabDirection
    transparent: bool
    onlyIcons: bool
    /// Tab length and left offset kept from before a tab was closed with the pointer,
    /// so the next tab's close button lands under it, as in a browser.
    held: (float * float) option
    expandedRow: ExpandedRow option
    columnReveal: ColumnReveal option
    /// How far right of the strip's middle the window's middle lies. Inside the title bar the
    /// strip leaves room for the caption buttons on the right only, so its middle is left of the window's.
    /// Centred tabs keep the same room free on the left.
    centerShift: float
    /// The part of a clipped window on this monitor, relative to the strip.
    visibleSpan: (int * int) option
    /// Stretches of the strip, left and right, that the app's own bars cover.
    blocked: (float * float) list
    /// Where the row was dragged to, as a share of the width left beside it, over the alignment.
    position: float option
    /// The row's left edge while it is being dragged along the strip.
    rowSlide: float option
    dock: TabDock
    reserveAddButton: bool
    showAddButton: bool
    /// Right edge of the group window in strip coordinates.
    windowRight: int option
    buttonScreen: Rectangle option
    scrollOffset: int
    scrollExpansion: float32
    } with

    member this.isVertical = this.dock=TabDockLeft || this.dock=TabDockRight
    member this.rowHeight = max (Dpi.scale 32) this.appearance.tabHeight
    member this.rowStep = TabMetrics.rowStep this.appearance.tabHeight
    member private this.addButtonSide = min (TabAddButton.width this.size.height) (max 0 (this.size.width-2))
    member private this.rowButtonWidth =
        if this.isVertical then 0
        elif this.reserveAddButton then this.addButtonSide
        else TabAddButton.hoverReserve this.size this.buttonScreen
    member private this.centredSpan =
        if this.isVertical || this.position.IsSome || this.alignment<>TabCenter then None
        else this.visibleSpan

    member this.tabAreaWidth =
        let available = this.size.width-this.rowButtonWidth
        match this.centredSpan with
        | Some(_,right) -> min available (max 0 (right - (if this.reserveAddButton then this.addButtonSide else 0)))
        | None -> available
    member this.tabAreaHeight =
        if this.reserveAddButton && this.isVertical then this.size.height-min this.rowStep (this.size.height/2)
        else this.size.height
    member this.columnContentHeight =
        let full = TabMetrics.columnHeight this.lorder.count this.appearance.tabHeight
        match this.columnReveal with Some frame -> full-frame.hidden this.rowStep | None -> full
    member private this.columnExtent index =
        match this.columnReveal with Some frame -> frame.extent this.rowStep index | None -> this.rowStep
    member this.scrollMaximum = max 0 (this.columnContentHeight-this.tabAreaHeight)
    member this.scrollTrack = Rect(Pt(this.size.width-Dpi.scale 14,Dpi.scale 4),Sz(Dpi.scale 14,max 1 (this.tabAreaHeight-Dpi.scale 8)))
    member this.scrollThumb =
        if not this.isVertical || this.scrollMaximum=0 then None
        else
            let track = this.scrollTrack
            let height = min track.height (max (Dpi.scale 24) (track.height*this.tabAreaHeight/(this.tabAreaHeight+this.scrollMaximum)))
            let y = track.y + (track.height-height)*this.scrollOffset/this.scrollMaximum
            Some(Rect(Pt(track.x,y),Sz(track.width,height)))

    member private this.tabOverlap = float(this.appearance.tabOverlap)
    /// Tab spacing is stored as a negative overlap; any gap at all parts the tabs.
    member private this.isSpaced = not this.isVertical && this.appearance.tabOverlap < 0
    member private this.tabMaxLen = float(this.appearance.tabMaxWidth)

    // A tab is "plain" when nothing about it is already drawing a fill that
    // sets it apart from its neighbour.
    member private this.indexOf (tab:'id) = this.lorder.list |> List.tryFindIndex (fun t -> t = tab)
    /// Where a tab is drawn among the others, a slid tab where it would go: its ends and the
    /// separator before it follow that. A tab dragged in from another strip is added last and
    /// slid to the pointer, and kept the rounded end and close-button side of the last tab
    /// wherever it went.
    member private this.placeOf (tab:'id) = this.adjustedLorder.tryFindIndex ((=) tab)

    member private this.isPlain (tab:'id) =
        let isActive =
            match this.zorder.tryHead with
            | Some(top) -> top = tab
            | None -> false
        let isHovered =
            match this.hover, this.captured, this.slide with
            | Some(id, _), _, _ when id = tab -> true
            | _, Some(id, _), _ when id = tab -> true
            | _, _, Some(id, _) when id = tab -> true
            | _ -> false
        isActive.not && isHovered.not

    /// Align a photo to the occupied slots. A short centred row should show
    /// the same crop as a left-aligned row with the same number of tabs.
    member private this.framedAppearance =
        match this.appearance.tabEffects.fill with
        | ImageFill(image,AcrossStrip,_) when this.isVertical && image.Side.IsSome ->
            let effects = {this.appearance.tabEffects with fill=ImageFill(image.Side.Value,EachTab,Rectangle.Empty)}
            {this.appearance with tabEffects=effects}
        | ImageFill(_,((AcrossStrip | RepeatImage) as layout),_) ->
            let frame =
                if this.isVertical then
                    let height = if layout=RepeatImage then this.rowHeight else this.size.height
                    Rectangle(0,0,this.size.width,max 1 height)
                else
                    let left,right =
                        match this.expandedRow with
                        | Some row when row.spans.Length>0 -> fst row.spans.[0],snd (Array.last row.spans)
                        | _ ->
                            let offset = this.alignmentOffset
                            int offset,int (this.rightOf this.tabLength offset)
                    let height = this.size.height - this.tabTop - (if this.direction=TabUp then 0 else 1)
                    Rectangle(left,this.tabTop,max 1 (right-left),max 1 height)
            TabMaterials.frame frame this.appearance
        | _ -> this.appearance

    member this.barAppearance =
        match this.framedAppearance.tabEffects.fill with
        | ImageFill(_,RepeatImage,_) -> this.framedAppearance
        | _ -> this.appearance

    member private this.tabSpriteAt (order:List2<'id>) place (tab:'id) : TabSprite<'id> =
        let size = this.tabSizeAt tab place
        let appearance = TabDecorations.forSlot (defaultArg place 0) this.framedAppearance
        {
            TabSprite.id = tab
            isTop =
                match this.zorder.tryHead with
                | Some(top) -> top = tab
                | None -> false 
            displayInfo = this.tabs.find(tab)
            // A column always raises its tabs as floating ones, as browsers' vertical tabs do: folder
            // tabs have no edge to stand on there, and joined rows read as one block until coloured.
            appearance = if this.isVertical then { appearance with tabStyle=FloatingTabs; tabHeight=this.rowHeight } else appearance
            size = size
            onlyIcon = if this.expandedRow.IsSome then this.onlyIcons || float size.width<this.compactLen else this.isCompact
            dock = this.dock
            direction = this.direction
            omitLeftStroke = false
            omitRightStroke = false
            showLeftSeparator =
                // Never before the first tab, never across a gap, and never where either side is
                // already set apart by its own fill.
                match place with
                | Some(index) when index > 0 ->
                    not this.isVertical && not this.isSpaced && this.isPlain(tab) && this.isPlain(order.at(index - 1))
                | _ -> false
            // Spaced tabs stand apart, so each is rounded at both ends like the whole strip.
            roundLeft =
                match place with
                | Some(index) -> this.isSpaced || index = 0
                | None -> false
            roundRight =
                match place with
                | Some(index) when index=this.lorder.length-1 ->
                    this.isVertical || not (this.buttonPlacement |> Option.exists(fun (edge,_) -> edge=DockStyle.Right))
                | Some _ -> this.isSpaced
                | None -> false
            hover = 
                match this.hover with
                | Some(id, part) when id = tab && part<>TabNew -> Some(part)
                | _ -> None
            // The tab being dragged is held up as a pressed one is, though it may not be the one chosen.
            captured =
                match this.captured,this.slide with
                | Some(id, part), _ when id = tab && part<>TabNew -> Some(part)
                | _, Some(slid, _) when slid = tab -> Some TabBackground
                | _ -> None
        }

    member private this.tabSpriteOf tab =
        let order = this.adjustedLorder
        this.tabSpriteAt order (order.tryFindIndex ((=) tab)) tab

    member private this.tabSprite (tab:'id) = this.tabSpriteOf tab :> ISprite

    member private this.count = this.lorder.length

    member private this.columnOutline(frame:Rectangle) =
        let path = new GraphicsPath()
        let w,h = float32(max 1 frame.Width),float32(max 1 frame.Height)
        let radius = min (float32(Dpi.scale 8)) (min w (h/2.0f))
        let diameter = radius*2.0f
        let roundLeft = (this.dock=TabDockRight) <> (this.direction=TabUp)
        if roundLeft then
            path.AddLine(radius,0.0f,w,0.0f)
            path.AddLine(w,0.0f,w,h)
            path.AddLine(w,h,radius,h)
            path.AddArc(0.0f,h-diameter,diameter,diameter,90.0f,90.0f)
            path.AddLine(0.0f,h-radius,0.0f,radius)
            path.AddArc(0.0f,0.0f,diameter,diameter,180.0f,90.0f)
        else
            path.AddLine(0.0f,0.0f,w-radius,0.0f)
            path.AddArc(w-diameter,0.0f,diameter,diameter,270.0f,90.0f)
            path.AddLine(w,radius,w,h-radius)
            path.AddArc(w-diameter,h-diameter,diameter,diameter,0.0f,90.0f)
            path.AddLine(w-radius,h,0.0f,h)
        path.CloseFigure()
        if frame.Location<>Point.Empty then
            use shift = new Matrix()
            shift.Translate(float32 frame.X,float32 frame.Y)
            path.Transform(shift)
        path

    member private this.places (order:List2<'id>) =
        if order.length<=4 then fun tab -> order.tryFindIndex ((=) tab)
        else
            let places = Collections.Generic.Dictionary<'id,int>(order.length,HashIdentity.Structural)
            order.iteri(fun index tab -> places.[tab] <- index)
            fun tab -> match places.TryGetValue tab with true,index -> Some index | _ -> None

    member private this.barColor highContrast id =
        (this.tabs.find id).barColor highContrast this.appearance.tabNormalBgColor

    /// A single fill covers a column of one colour. Only mixed columns need bands.
    member private this.columnColor highContrast =
        match this.lorder.list with
        | [] -> this.appearance.tabNormalBgColor,false
        | first::rest ->
            let bar = this.barColor highContrast first
            if rest |> List.forall(fun id -> this.barColor highContrast id=bar) then bar,false
            else this.appearance.tabNormalBgColor,true

    member private this.bgImage (position:'id -> Pt -> Pt) =
        let highContrast = this.isVertical && SystemInformation.HighContrast
        let bgColor,bands =
            if this.isVertical then this.columnColor highContrast
            elif this.transparent then Color.FromArgb(0, 0, 0, 0),false
            else Color.FromArgb(1, 1, 1, 1),false
        let img = Img(if this.size.isEmptyArea then Sz(1,1) else this.size)
        use gr = img.graphics
        let bounds = Rect(Pt(), this.size)
        if this.isVertical then
            gr.SmoothingMode <- SmoothingMode.AntiAlias
            // Cover the attached edge's whole pixel, so the app cannot bleed through the seam.
            gr.PixelOffsetMode <- PixelOffsetMode.Half
            use outline = this.columnOutline(this.columnFrame)
            use brush = TabMaterials.barBrush this.framedAppearance bgColor outline
            if this.appearance.tabEffects.glassLayer.IsSome then
                // As with a unified row, the glass behind each tab would hide
                // the live backdrop. Leave just the gaps and outer padding.
                for point,(tab:TabSprite<'id>) in this.tabSprites.list do
                    let at = position tab.id point
                    if tab.size.height>0 && at.y<this.size.height && at.y+tab.size.height>0 then
                        use slot = tab.fillPath
                        use shift = new Matrix()
                        shift.Translate(float32 at.x,float32 at.y)
                        slot.Transform(shift)
                        gr.SetClip(slot,CombineMode.Exclude)
            gr.FillPath(brush,outline)
            gr.ResetClip()
            // Tabs of different colours: each row's band, half the gap above and below it, in its
            // tab's own bar colour, as a row of tabs fills each tab's slot. Neighbours of one
            // colour join into one block, and the colour changes only where the tabs do.
            if bands then
                gr.SetClip(outline)
                gr.IntersectClip(Rectangle(0,0,this.size.width,this.tabAreaHeight))
                let gap = this.rowStep-this.rowHeight
                let half = gap/2
                let ids = this.lorder.list
                let last = List.last ids
                let placeOf = this.places this.adjustedLorder
                for id in ids do
                    let bar = this.barColor highContrast id
                    if bar<>bgColor then
                        let index = placeOf id
                        let location : Pt = this.tabLocationAt id index
                        // The first and last also take the column's padding before and after them, the
                        // gap's width, so no plain bar shows at its ends.
                        let top = location.y-(if id=List.head ids then gap else half)
                        let bottom = location.y+this.columnExtent (Option.get index)-(if id=last then 0 else half)
                        use band = new SolidBrush(bar)
                        gr.FillRectangle(band,Rectangle(0,top,this.size.width,bottom-top))
                gr.ResetClip()
        else
            use brush = new SolidBrush(bgColor)
            gr.FillRectangle(brush,bounds.Rectangle)
        this.scrollThumb |> Option.iter(fun thumb ->
            let t = if System.Windows.Forms.SystemInformation.HighContrast then 1.0f else this.scrollExpansion
            let thickness = float32(Dpi.scale 2)+float32(Dpi.scale 4)*t
            let x = float32(this.scrollTrack.x+this.scrollTrack.width-Dpi.scale 3)-thickness
            let pill y height color =
                use path = new System.Drawing.Drawing2D.GraphicsPath()
                path.AddArc(x,y,thickness,thickness,180.0f,180.0f)
                path.AddArc(x,y+height-thickness,thickness,thickness,0.0f,180.0f)
                path.CloseFigure()
                use brush = new SolidBrush(color)
                gr.FillPath(brush,path)
            gr.SmoothingMode <- System.Drawing.Drawing2D.SmoothingMode.AntiAlias
            if t>0.0f && not System.Windows.Forms.SystemInformation.HighContrast then
                pill (float32 this.scrollTrack.y) (float32 this.scrollTrack.height) (Color.FromArgb(int(35.0f*t),this.appearance.tabBorderColor))
            pill (float32 thumb.y) (float32 thumb.height)
                (if System.Windows.Forms.SystemInformation.HighContrast then SystemColors.WindowText else this.appearance.tabBorderColor))
        img

    /// Narrowest a tab gets: its icon with room either side to click it. Tabs that still do
    /// not fit run past the strip's end; tab search reaches them.
    member private this.tabMinLen =
        let h = this.appearance.tabHeight
        float(TabMetrics.iconSide h + 2*TabMetrics.scaled h 6)

    /// Below this a tab cannot show its icon, a few letters and the close button side by side.
    member private this.compactLen =
        let h = this.appearance.tabHeight
        float(2*TabMetrics.scaled h 10 + 2*TabMetrics.iconSide h + TabMetrics.scaled h 5 + TabMetrics.scaled h 20)

    /// Centred tabs leave the caption buttons' room free on the left too, so they stay on the
    /// window's middle even when they fill the row.
    member private this.leftReserveOf alignment =
        match alignment with
        | TabCenter ->
            let left =
                match this.centredSpan with
                | Some(l,_) -> float (max 0 l)
                | None -> 2.0 * this.centerShift
            min left (float this.tabAreaWidth)
        | _ -> 0.0

    /// A dragged row takes its share of the whole width, so it can reach the left edge.
    member private this.leftReserve =
        if this.isPlaced then 0.0 else this.leftReserveOf this.alignment

    /// A row put where it was dragged to; a column keeps its alignment.
    member private this.isPlaced = this.position.IsSome && not this.isVertical

    /// The pinned tabs at the front of the strip.
    member private this.leadingPinned =
        this.lorder.list |> List.takeWhile(fun tab ->
            let info = this.tabs.find tab
            info.isPinned || info.pinnedStack) |> List.length

    member private this.fittedLength =
        let tsWidth = float this.tabAreaWidth - this.leftReserve
        let tsWidth =
            if this.count < 2 then tsWidth 
            else 
                let tsWidth = tsWidth + float(this.count - 1) * this.tabOverlap
                tsWidth / float(this.count)
        max this.tabMinLen (min tsWidth this.tabMaxLen)

    member private this.rightOf (length:float) offset =
        offset + float(max 0 (this.count - 1)) * (length - this.tabOverlap) + length

    /// A held layout lasts only while the remaining tabs still fit inside it.
    member private this.heldLayout =
        this.held |> Option.filter(fun (length,offset) -> this.rightOf length offset <= float this.tabAreaWidth + 0.5)

    member private this.tabLength =
        match this.heldLayout with
        | Some(length,_) -> length
        | None -> this.fittedLength

    /// Tabs too narrow for their title show only the icon, as with "Show icons only".
    member this.isCompact = this.onlyIcons || (if this.isVertical then float this.size.width else this.tabLength) < this.compactLen

    member private this.tabOffset index =
        let tabOffset = this.tabLength - this.tabOverlap
        float(index) * tabOffset

    /// The row's left edge for an alignment. Never negative: when the tabs fill the strip the
    /// first one stays in view.
    member this.offsetOf alignment =
        let reserve = this.leftReserveOf alignment
        let length = this.rightOf this.tabLength 0.0
        let widthOfEmptySpace = float this.tabAreaWidth - reserve - length
        let offset =
            match alignment with
            | TabLeft | TabRight ->
                // A hover button may extend past a packed row. When there is room,
                // keep it inside the same inset as a permanent button, even before hover.
                let extra =
                    if this.buttonScreen.IsSome && not this.isVertical then max 0 (this.addButtonSide - this.rowButtonWidth)
                    else 0
                let spare = max 0.0 (widthOfEmptySpace - float extra)
                let inset = min (float (Dpi.scale 8)) (floor (spare / 2.0))
                if alignment=TabLeft then inset else spare - inset
            | TabCenter ->
                // A hover-only button constrains fit but does not count as a visible tab.
                let midpoint =
                    match this.centredSpan with
                    | Some(left,right) -> float (left+right) / 2.0
                    | None -> (float this.size.width + reserve) / 2.0
                let rowWidth = length + (if this.reserveAddButton then float this.addButtonSide else 0.0)
                min widthOfEmptySpace (midpoint - reserve - rowWidth / 2.0)
        reserve + max 0.0 offset

    /// How far the row can move along the strip: the width left beside it.
    member this.rowSpan =
        match this.expandedRow with
        | Some row -> row.foldedSpan
        | None -> max 0.0 (float this.tabAreaWidth - this.rightOf this.tabLength 0.0)

    member private this.alignmentOffset =
        match this.rowSlide, this.heldLayout with
        | Some offset, _ when not this.isVertical -> offset
        | _, Some(_,offset) -> offset
        | _, None ->
            let wanted =
                match this.position with
                | Some fraction when not this.isVertical -> fraction * this.rowSpan
                | _ -> this.offsetOf this.alignment
            if this.blocked.IsEmpty || this.isVertical then wanted
            else StripRoom.place this.blocked (float this.size.width) (this.rightOf this.tabLength 0.0 + float this.rowButtonWidth) wanted

    /// The current tab length and left offset, for holding while tabs are closed.
    member this.layout =
        match this.expandedRow with
        | Some row -> row.foldedLayout
        | None -> this.tabLength,this.alignmentOffset
            
    /// Lay out folded slots first. Opening a stack spends free space on its right, then
    /// shares the remaining width with later tabs. Earlier slots keep their screen positions.
    member private this.anchoredRow() =
        if this.isVertical || this.slide.IsSome || this.lorder.isEmpty then this else
        let sizes = ResizeArray<int>()
        let slots = this.lorder.where(fun tab ->
            match (this.tabs.find tab).stack with
            | Some ExpandedMember when sizes.Count>0 ->
                sizes.[sizes.Count-1] <- sizes.[sizes.Count-1]+1
                false
            | _ -> sizes.Add 1; true)
        if sizes.Count=this.count then this else
        let folded = {this with lorder=slots; expandedRow=None}
        let length,origin = folded.layout
        let gap = -this.tabOverlap
        let minimum = this.tabMinLen+gap
        let right =
            this.blocked |> List.fold(fun edge (left,_) ->
                if left>=origin then min edge (left-float this.rowButtonWidth) else edge) (float this.tabAreaWidth)
        let limit = right+gap
        let left = min origin (limit-float this.count*minimum)
        // Fall back to the ordinary fit if the row cannot stay in this clear part of the title bar.
        if left<0.0 || left<this.leftReserve || this.blocked |> List.exists(fun (a,b) -> a<right && b>left) then this else
        let spans = Array.zeroCreate this.count
        let mutable index = 0
        let mutable start = left
        let mutable step = length+gap
        for slot in 0..sizes.Count-1 do
            let members = sizes.[slot]
            for i in 0..members-1 do
                let room = limit-start
                let fit =
                    if members=1 then step else
                    let count = float (sizes.Count-slot+members-1-i)
                    // Reserve the same capsule as the folded slot before sharing title space.
                    let spare = max 0.0 (room-count*(this.compactLen+gap))
                    let h = this.appearance.tabHeight
                    let extra =
                        if i<>0 || this.onlyIcons then 0.0
                        else
                            let badge = TabMetrics.stackCountWidth h (string members).Length
                            min spare (float(badge + TabMetrics.stackArrowWidth h + TabMetrics.stackIconGap h))
                    (room-extra)/count+extra
                // Leave at least an icon for each later window, including other open stacks.
                let reserve = float(this.count-index-1)*minimum
                step <- max minimum (min step (min fit (room-reserve)))
                // Match tabSpan's multiplication and rounding until the first compressed
                // slot. Repeatedly adding fractional widths can shift the arrow one pixel.
                if step=length+gap then
                    spans.[index] <- int start,int (start+length)
                    start <- left+float(index+1)*step
                else
                    let finish = start+step
                    spans.[index] <- int start,int finish-int gap
                    start <- finish
                index <- index+1
        {this with expandedRow=Some {spans=spans;foldedLayout=(length,left);foldedSpan=folded.rowSpan;dragSlot=None}}

    member private this.limitSlot tab index =
        let pinned = this.leadingPinned
        if this.count=0 then 0
        elif this.indexOf tab |> Option.exists(fun at -> at<pinned) then max 0 (min (pinned-1) index)
        else max (min pinned (this.count-1)) (min (this.count-1) index)

    /// Cross the middle of a whole stack with the leading edge of the held tab. Always
    /// measure against the resting row, so the neighbour sliding away cannot undo the move.
    member private this.stackSlot tab x (span:int -> int * int) =
        let order = List.toArray this.lorder.list
        let held = Array.findIndex ((=) tab) order
        let left,right = span held
        let width = right-left
        let mutable index,i = 0,0
        while i<order.Length do
            let first = i
            i <- i+1
            while i<order.Length && (this.tabs.find order.[i]).stack=Some ExpandedMember do
                i <- i+1
            if first<>held then
                let middle = (fst (span first)+snd (span (i-1)))/2
                let edge = if first<held then x else x+width
                if edge>middle || (edge=middle && first>held) then index <- index+i-first
        this.limitSlot tab index,width

    member this.anchorStacks() =
        match this.slide with
        | Some(tab,x) when not this.isVertical && this.tabs.contains tab ->
            let resting = {this with slide=None;expandedRow=None}.anchoredRow()
            match resting.expandedRow with
            | None -> this
            | Some layout ->
                let index,width = this.stackSlot tab x (fun i -> layout.spans.[i])
                let next = {resting with lorder=this.lorder.move((=) tab,index);expandedRow=None}.anchoredRow()
                {this with expandedRow=next.expandedRow |> Option.map(fun row -> {row with dragSlot=Some(index,width)})}
        | _ -> this.anchoredRow()

    /// A tab's left and right edges in whole pixels. Each is cut down from its fractional
    /// position on its own, so a tab runs exactly to where the next one starts: one width
    /// for every tab left a column uncovered wherever two edges rounded a pixel further apart.
    member private this.tabSpan tab place =
        match this.slide with
        | Some(slideTab, x) when tab = slideTab->
            let width = this.expandedRow |> Option.bind(fun row -> row.dragSlot) |> Option.map snd |> Option.defaultValue (int this.tabLength)
            let bounds = (0, max 0 (this.tabAreaWidth - width))
            let x = between bounds x
            x, x + width
        | _ when this.expandedRow.IsSome -> this.expandedRow.Value.spans.[Option.get place]
        | _ ->
            let x = this.tabOffset (Option.get place) + this.alignmentOffset
            int(x), int(x + this.tabLength)

    member this.tabBounds tab : Rectangle =
        let place = this.placeOf tab
        let location,size = this.tabLocationAt tab place,this.tabSizeAt tab place
        Rectangle(location.x,location.y,size.width,size.height)

    member this.tabLocation tab = this.tabLocationAt tab (this.placeOf tab)

    member private this.tabLocationAt tab place : Pt =
        if this.isVertical then
            let y =
                match this.slide with
                | Some(id,y) when id=tab -> between (0,max 0 (this.tabAreaHeight-this.rowHeight)) y
                | _ ->
                    let index = Option.get place
                    let top = match this.columnReveal with Some frame -> frame.offset this.rowStep index | None -> index*this.rowStep
                    top + Dpi.scale 4 - this.scrollOffset
            Pt(Dpi.scale 4,y)
        else
            let x,_ = this.tabSpan tab place
            Pt(x, this.tabTop)

    /// In a column, the tab whose row takes a point that no tab covers: the gap between two rows,
    /// half to each, and the column's margins. The gap only parts the tabs to the eye; over no
    /// tab, the pointer put a tab's tip away and a click there chose nothing. Not on the scroll track.
    member this.rowAt(pt:Pt) =
        if not this.isVertical || pt.x<0 || pt.x>=this.size.width || pt.y<0 || pt.y>=this.tabAreaHeight then None
        elif this.scrollMaximum>0 && pt.x>=this.scrollTrack.x-Dpi.scale 2 then None
        else
            // Rows lie rowStep apart from the column's padding down; a gap goes half to the row
            // above it and half to the one below, the column's ends wholly to the first and last.
            let order = this.adjustedLorder
            let count = order.length
            let gap = this.rowStep-this.rowHeight
            let y = pt.y+this.scrollOffset-Dpi.scale 4
            let y =
                match this.columnReveal with
                | Some (RevealRows(first,_,pixels) as frame) when y+gap/2>=first*this.rowStep+pixels -> y+frame.hidden this.rowStep
                | Some (RevealRows(first,0,_)) when y+gap/2>=first*this.rowStep -> -this.rowStep
                | Some (MovingRows(spans,_)) ->
                    spans |> Array.tryFindIndex(fun (top,bottom) -> y+gap/2>=top && y+gap/2<bottom)
                    |> Option.map(fun index -> index*this.rowStep) |> Option.defaultValue (-this.rowStep)
                | _ -> y
            let row = int(floor(float(y+gap/2)/float this.rowStep))
            let row =
                if row<0 && y>= -gap then 0
                elif row>=count && y<(count-1)*this.rowStep+this.rowHeight+gap then count-1
                else row
            if row>=0 && row<count then Some(order.at row) else None

    // Tabs start one pixel into the strip. Above a window they then run to the strip's
    // bottom row, which overlaps the window's top edge by tabHeightOffset, so they cover
    // its border line. Inside the title bar the strip starts a pixel above the window and
    // that first row is already the window's edge. Under a window the strip's first row
    // overlaps the window's bottom edge, so the tabs start on it, to cover the border line
    // the same way, and stop a pixel short of the strip's last row.
    member private this.tabTop = if this.dock=TabDockBottom && this.direction=TabDown then 0 else 1

    member private this.tabSizeAt tab place =
        if this.isVertical then
            let height =
                match this.columnReveal,place with
                | Some frame,Some index -> min this.rowHeight (frame.extent this.rowStep index)
                | _ -> this.rowHeight
            Sz(max 1 (this.size.width-Dpi.scale (if this.scrollMaximum>0 then 18 else 8)),height)
        else
            let left,right = this.tabSpan tab place
            Sz(right - left, this.size.height - this.tabTop - (if this.direction = TabUp then 0 else 1))

    /// Where a slid tab would go. Pinned tabs stay among the pinned ones, the others after them.
    member this.movedTab =
        match this.slide with
        | Some(tab, x) ->
            let index =
                match this.expandedRow |> Option.bind(fun row -> row.dragSlot) with
                | Some(index,_) -> index
                | None when this.count=0 -> 0
                | None when this.tabs.contains tab && this.lorder.any(fun t -> (this.tabs.find t).stack |> Option.exists(fun m -> m.isExpandedHead)) ->
                    let span i =
                        if this.isVertical then
                            let y = i*this.rowStep + Dpi.scale 4 - this.scrollOffset
                            y,y+this.rowHeight
                        else
                            let left = this.tabOffset i + this.alignmentOffset
                            int left,int (left+this.tabLength)
                    fst (this.stackSlot tab x span)
                | None when this.isVertical ->
                    this.limitSlot tab ((x + this.scrollOffset + this.rowHeight/2 - Dpi.scale 4)/this.rowStep)
                | None ->
                    let mid = float x - this.alignmentOffset + this.tabLength / 2.0
                    this.limitSlot tab (int ((mid - this.tabOverlap / 2.0) / (this.tabLength - this.tabOverlap)))
            Some(tab, index)
        | None -> None

    member this.adjustedLorder : List2<'id> =
        match this.movedTab with
        | Some(tab, index) -> this.lorder.move((=)tab, index)
        | None -> this.lorder

    
    /// Every tab with its location, the top one first.
    member this.tabSprites : List2<Pt*TabSprite<'id>> =
        // A slide changes the order on each pointer move. Share it only within this layout.
        let order = this.adjustedLorder
        let placeOf = this.places order
        this.zorder.map(fun tab ->
            let place = placeOf tab
            this.tabLocationAt tab place,this.tabSpriteAt order place tab)

    /// Folder style: feet run the active tab into the bar on each side where a tab adjoins it.
    /// Tabs set apart by a gap have no bar between them to run into.
    member private this.feet =
        match this.appearance.tabStyle, this.zorder.tryHead with
        | FolderTabs, Some(top) when this.tabOverlap >= 0.0 && not this.isVertical ->
            let tab = this.tabSpriteOf top
            let location = this.tabLocation top
            let index = this.adjustedLorder.findIndex((=)top)
            let radius = tab.footRadius
            let y = if this.direction = TabUp then location.y + tab.size.height - radius else location.y
            let foot onLeft =
                let offset = if onLeft then radius else -tab.size.width
                let surface = tab.atOffset (Pt(location.x-offset,y))
                { TabFootSprite.paint=surface.paintFoot offset (location.y-y)
                  radius=radius; onLeft=onLeft; direction=this.direction } :> ISprite
            // A hovered neighbour is raised too and fills its slot, so the two tabs simply meet.
            let plainAt offset =
                let at = index + offset
                at >= 0 && at < this.count && not (this.tabSpriteOf (this.adjustedLorder.at at)).isRaised
            [ if plainAt -1 then yield Pt(location.x - radius, y), foot true
              if plainAt 1 then yield Pt(location.x + tab.size.width, y), foot false ]
        | _ -> []

    /// A split button sits on each seam between a split view's tabs while they are next to each
    /// other; not while a tab is being dragged along the strip.
    member private this.junction =
        if this.slide.IsSome then []
        else
            let order = this.adjustedLorder.list
            let paired = order |> List.filter(fun tab -> (this.tabs.find tab).splitTrail.IsSome)
            paired |> List.pairwise |> List.collect(fun (first,second) ->
                // The split that parts the two panes: the deepest one both are in, where their
                // trails first take different sides.
                let parting =
                    Seq.zip (this.tabs.find first).splitTrail.Value (this.tabs.find second).splitTrail.Value
                    |> Seq.tryFind(fun (a,b) -> a<>b) |> Option.map(fst >> fst)
                match parting with
                | Some axis when (this.tabs.find first).splitOwner=(this.tabs.find second).splitOwner && List.findIndex ((=) second) order = List.findIndex ((=) first) order + 1 ->
                    let location = this.tabLocation first
                    let tab = this.tabSpriteOf first
                    let hover = this.hover |> Option.exists(fun (id,part) -> id=second && part=TabSplit)
                    let button side = { owner=box second; axis=axis; size=side; fill=this.appearance.tabActiveBgColor; ink=tab.solidTextColor; hover=hover }
                    if this.isVertical then
                        let height = max (Dpi.scale 14) (this.rowHeight*45/100)
                        let side = Sz(height*3/2,height)
                        let y = location.y+tab.size.height+(this.rowStep-this.rowHeight)/2-side.height/2
                        let x = this.size.width-side.width-Dpi.scale (if this.scrollMaximum>0 then 22 else 12)
                        if y>=0 && y+side.height<=this.size.height then [Pt(x,y),button side :> ISprite] else []
                    else
                        // Small and down at the tabs' bottom edge, clear of the icon beside the seam.
                        let height = min (this.size.height-2) (max (Dpi.scale 11) (tab.size.height*38/100))
                        let side = Sz(height*3/2,height)
                        let seam = location.x+tab.size.width-int(this.tabOverlap/2.0)
                        // The strip's own bottom row: tabs stop a pixel or two short of it.
                        let y = this.size.height-side.height
                        [Pt(seam-side.width/2,y),button side :> ISprite]
                | _ -> [])

    /// A permanent button stays in the strip. A hover button can extend its surface to reach free screen space.
    member this.buttonPlacement : (DockStyle * Rectangle) option =
        if not this.showAddButton || this.slide.IsSome || this.lorder.isEmpty || this.addButtonSide<2 then None else
        let side = this.addButtonSide
        let last = this.tabBounds (List.last this.lorder.list)
        let bottom =
            if this.columnReveal.IsSome then this.columnContentHeight-Dpi.scale 4-this.scrollOffset
            else last.Bottom
        let right,bottom = min this.tabAreaWidth last.Right,min this.tabAreaHeight bottom
        let fitsScreen (r:Rectangle) = this.buttonScreen |> Option.forall(fun area -> area.Contains r)
        let candidates =
            if this.isVertical && this.reserveAddButton then
                let top = min this.columnContentHeight this.tabAreaHeight
                let height = min this.rowHeight (this.size.height-top)
                [DockStyle.Fill,Rectangle(last.Left,top,last.Width,height)]
            elif this.isVertical then
                let y = max 0 (bottom-side)
                let rightSide = DockStyle.Right,Rectangle(this.size.width,y,side,side)
                let leftSide = DockStyle.Left,Rectangle(-side,y,side,side)
                let padding = this.rowStep-this.rowHeight
                [yield DockStyle.Fill,Rectangle(0,bottom,this.size.width,this.rowStep+padding)
                 yield DockStyle.Fill,Rectangle(0,-this.rowStep,this.size.width,this.rowStep)
                 if this.dock=TabDockRight then yield leftSide; yield rightSide
                 else yield rightSide; yield leftSide]
            else
                [DockStyle.Right,Rectangle(right,last.Top,side,last.Height)]
        candidates |> List.tryFind(fun (edge,r) ->
            fitsScreen r && (edge<>DockStyle.Right || this.isVertical ||
                (this.blocked |> List.forall(fun (left,right) -> float r.Right<=left || float r.Left>=right))))

    member this.renderBounds =
        let viewport = Rectangle(Point.Empty,this.size.Size)
        match this.buttonPlacement with
        | Some(_,button) -> Rectangle.Union(viewport,button)
        | None -> viewport

    /// The hover row and tabs share one silhouette; a small side button stays outside it.
    member private this.columnFrame =
        let viewport = Rectangle(Point.Empty,this.size.Size)
        if not this.reserveAddButton && this.showAddButton then
            match this.buttonPlacement with
            | Some(DockStyle.Fill,button) -> Rectangle.Union(viewport,button)
            | _ -> viewport
        else viewport

    /// During a drag either end can move into the middle, and the other tabs can still be sliding.
    member this.outlineBoundsAt(position:('id -> Pt -> Pt) option) =
        if this.lorder.isEmpty then Rectangle.Empty
        elif this.isVertical then this.columnFrame
        else
            let row =
                if this.slide.IsNone && position.IsNone then
                    Rectangle.Union(this.tabBounds this.lorder.head,this.tabBounds (List.last this.lorder.list))
                else
                    let bounds tab =
                        let r = this.tabBounds tab
                        match position with
                        | Some at -> Rectangle((at tab r.Location.Pt).Point,r.Size)
                        | None -> r
                    this.lorder.list |> List.map bounds |> List.reduce(fun a b -> Rectangle.Union(a,b))
            match this.buttonPlacement with
            | Some(_,button) -> Rectangle.Union(row,button)
            | _ -> row

    member this.outlineBounds = this.outlineBoundsAt None

    member private this.addButtons =
        match this.buttonPlacement,this.zorder.tryHead with
        | Some(edge,bounds),Some top ->
            let hovered = this.hover=Some(top,TabNew)
            let pressed = this.captured=Some(top,TabNew)
            let last = List.last this.lorder.list
            let tab = this.tabSpriteOf last
            let afterTab = not this.isVertical && edge=DockStyle.Right
            // A motif belongs to the theme. The last window may override its
            // own colour, but its tint and icon do not belong to the plus.
            let themed =
                match tab.appearance.tabEffects.fill with
                | MaterialFill((Sketch | Decorative _),_) -> not SystemInformation.HighContrast
                | _ -> false
            let bar =
                if themed then this.appearance.tabNormalBgColor
                elif this.isVertical then fst (this.columnColor SystemInformation.HighContrast)
                else tab.barColor
            let tint = if not themed && not this.isVertical && tab.filled then tab.displayInfo.tint else None
            let slot =
                { tab with size=bounds.Size.Sz; isTop=false; roundLeft=false; roundRight=true
                           displayInfo={tab.displayInfo with tint=tint; icon=null; bgColor=None; activeIndicator="Off"}
                           appearance={tab.appearance with tabNormalBgColor=bar; tabEffects={tab.appearance.tabEffects with stroke=None;inactiveEdgeAccent=false}}
                           showLeftSeparator=afterTab && not this.isSpaced && this.isPlain last
                           hover=(if this.isVertical && edge=DockStyle.Fill && hovered then Some TabNew else None)
                           captured=(if this.isVertical && edge=DockStyle.Fill && pressed then Some TabNew else None) }
            let slot = slot.atOffset bounds.Location.Pt
            // A photo can change completely between the last title and the
            // plus. Give the glyph its own contrast without tinting the slot.
            let backing =
                if not slot.photo then Color.Empty
                elif pressed then Color.FromArgb(172,Color.White)
                elif hovered then Color.FromArgb(224,Color.White)
                else TabMaterials.titleBackground
            let ink =
                if not backing.IsEmpty then (if hovered || pressed then Color.Black else Color.White)
                elif not (hovered || pressed) then slot.textColor
                elif SystemInformation.HighContrast then SystemColors.HotTrack
                elif TextContrast.ratio Color.White slot.fillColor >= TextContrast.ratio Color.Black slot.fillColor then Color.White
                else Color.Black
            let drawSurface (g:Graphics) =
                if this.isVertical && not this.reserveAddButton && edge=DockStyle.Fill then
                    let frame = this.columnFrame
                    use outline = this.columnOutline(Rectangle(frame.X-bounds.X,frame.Y-bounds.Y,frame.Width,frame.Height))
                    use fill = TabMaterials.barBrush slot.appearance bar outline
                    let state = g.Save()
                    g.PixelOffsetMode <- PixelOffsetMode.Half
                    g.FillPath(fill,outline)
                    g.Restore(state)
                    if themed || hovered || pressed then
                        let shift = Pt((this.tabLocation last).x,(bounds.Height-tab.size.height)/2)
                        let row = { slot with size=tab.size }.atOffset shift
                        let state = g.Save()
                        g.TranslateTransform(float32 shift.x,float32 shift.y)
                        row.drawSurface g
                        g.Restore(state)
                elif not themed && (edge=DockStyle.Left || (edge=DockStyle.Right && (this.isVertical || this.windowRight |> Option.exists(fun right -> bounds.Right>right)))) then
                    let w,h = float32 bounds.Width,float32 bounds.Height
                    let r = min (float32 (Dpi.scale 8)) (min w h / 2.0f)
                    // Extend the rounded path across the joined edge so only the free end curves.
                    let shape =
                        if edge=DockStyle.Right then RectangleF(-r,0.0f,w+r,h)
                        else RectangleF(0.0f,0.0f,w+r,h)
                    use outline = DrawingPaths.rounded shape r
                    let state = g.Save()
                    g.PixelOffsetMode <- PixelOffsetMode.Half
                    slot.paintFill g outline None
                    g.Restore(state)
                    slot.drawSeparator(g)
                else
                    // Keep the rounded button's corners reachable on a layered window.
                    g.Clear(Color.FromArgb(1,0,0,0))
                    slot.drawSurface g
            [bounds.Location.Pt,({drawSurface=drawSurface; size=slot.size; background=slot.fillColor; foreground=ink
                                  frameCenterY=(if themed && edge<>DockStyle.Fill then Some slot.addButtonCenterY else None)
                                  inColumn=this.isVertical; photoBacking=backing; hover=hovered; captured=pressed} :> ISprite)]
        | _ -> []

    /// Crop the one row at the reveal edge without shrinking its text, icon or hit targets.
    member private this.rowSprite (tab:TabSprite<'id>) =
        if this.columnReveal.IsNone || tab.size.height=this.rowHeight then tab :> ISprite else
        let full = {tab with size=Sz(tab.size.width,this.rowHeight)} :> ISprite
        { new ISprite with
            member _.image =
                use source = full.render.bitmap
                let clipped = Img(tab.size)
                use g = clipped.graphics
                g.DrawImageUnscaled(source,0,0)
                clipped
            member _.children = List2()
          interface ISpriteHitTest with member _.containsPoint _ = false }

    /// The active frame wins both joins. Between resting tabs keep the left tab's
    /// right edge. Test the displayed positions so dragging a tab exposes whole frames.
    member private this.shareJoinedStrokes (tabs:(Pt*TabSprite<'id>) list) =
        match this.appearance.tabEffects.stroke with
        | Some frame when frame.inactiveWidth>0 && this.appearance.tabStyle=JoinedTabs &&
                          not this.isVertical && not SystemInformation.HighContrast ->
            let ends = System.Collections.Generic.HashSet<Point>()
            let right (pt:Pt) (tab:TabSprite<'id>) = Point(pt.x+tab.size.width,pt.y)
            let mutable activeLeft = None
            for pt,tab in tabs do
                if tab.stroke.IsSome then
                    ends.Add(right pt tab) |> ignore
                    if tab.isTop then activeLeft <- Some pt.Point
            tabs |> List.map(fun (pt,tab) ->
                if tab.isTop then pt,tab else
                pt,{tab with omitLeftStroke=ends.Contains pt.Point
                             omitRightStroke=Some(right pt tab)=activeLeft})
        | _ -> tabs

    member private this.bodySpriteAt(position:'id -> Pt -> Pt) =
        {
            new ISprite with
                member x.image = this.bgImage position
                // The split button and the feet come first so they are drawn over the tabs; of the tabs,
                // the one being dragged, over its neighbours whatever its place in the order: not chosen
                // as it is pressed in a group behind, nor while carried into another strip, it went
                // under the tabs it passed.
                member x.children =
                    let tabs = this.tabSprites.list |> List.map(fun (pt,tab) -> position tab.id pt,tab) |> List.filter(fun (location,tab) ->
                        not this.isVertical || (tab.size.height>0 && location.y<this.size.height && location.y+tab.size.height>0))
                    let tabs = this.shareJoinedStrokes tabs
                    let tabs =
                        match this.slide with
                        | Some(slid,_) ->
                            let dragged,others = tabs |> List.partition(fun (_,tab) -> tab.id=slid)
                            dragged @ others
                        | None -> tabs
                    List2(this.junction @ this.feet @ (tabs |> List.map(fun (location,tab) -> location,this.rowSprite (tab.atOffset location))))
            // Only a child can identify a tab. Empty strip space needs no background bitmap.
            interface ISpriteHitTest with member _.containsPoint _ = false
        }

    member private this.bodySprite = this.bodySpriteAt(fun _ pt -> pt)

    member this.sprite =
        let body = this.bodySprite
        { new ISprite with
            member _.image = body.image
            member _.children = List2(this.addButtons @ body.children.list) }


    member this.renderCarriedTab(tab,first,last,?memberInfo:TabDisplayInfo) =
        let sprite = this.tabSpriteOf tab
        let sprite = if TabEffects.usesPicture sprite.appearance.tabEffects then sprite.atOffset (this.tabLocation tab) else sprite
        let sprite = {sprite with displayInfo=defaultArg memberInfo sprite.displayInfo}
        ({sprite with roundLeft=first || this.isSpaced; roundRight=last || this.isSpaced} :> ISprite).render

    /// Only the two ends of a horizontal stack have an inset. The line bridges member seams.
    member private this.drawStackLines (image:Img) (position:'id -> Pt -> Pt) =
        let mark tab = (this.tabs.find tab).stack
        if this.lorder.any(fun tab -> mark tab |> Option.exists(fun m -> m.inAccordion)) then
            let start = TabMetrics.straightEdgeAtStart this.dock this.direction
            use g = image.graphics
            g.SmoothingMode <- SmoothingMode.None
            g.SetClip(Rectangle(0,0,this.tabAreaWidth,this.tabAreaHeight))
            use brush = new SolidBrush(Theme.stackAccent this.appearance.tabNormalBgColor)
            let stripes = ResizeArray<Rectangle * Color>()
            let effects = this.appearance.tabEffects
            let themedEdge = effects.inactiveEdgeAccent || effects.indicator=Some "Edge"
            let mutable bounds = Rectangle.Empty
            let finish() =
                if not bounds.IsEmpty then
                    let thickness = TabMetrics.stripeThickness (if this.isVertical then bounds.Width else bounds.Height)
                    if this.isVertical then
                        let x = if start then bounds.Left else bounds.Right-thickness
                        g.FillRectangle(brush,x,bounds.Top,thickness,bounds.Height)
                        for r,color in stripes do
                            use tint = new SolidBrush(color)
                            g.FillRectangle(tint,x,r.Top,thickness,r.Height)
                    else
                        let y = if start then bounds.Top else bounds.Bottom-thickness
                        let inset = min (Dpi.scale 3) ((bounds.Width-1)/2)
                        let left,right = bounds.Left+inset,bounds.Right-inset
                        g.FillRectangle(brush,left,y,right-left,thickness)
                        // Keep each member's colour on the same pixels, bridging only the gaps.
                        for r,color in stripes do
                            let a,b = max left r.Left,min right r.Right
                            if a<b then
                                use tint = new SolidBrush(color)
                                g.FillRectangle(tint,a,y,b-a,thickness)
                    stripes.Clear()
                    bounds <- Rectangle.Empty
            let order = this.adjustedLorder
            order.iteri(fun index tab ->
                match mark tab with
                | Some m when m.inAccordion ->
                    if m.isExpandedHead then finish()
                    let pt = position tab (this.tabLocationAt tab (Some index))
                    let r = Rectangle(pt.Point,(this.tabSizeAt tab (Some index)).Size)
                    let info = this.tabs.find tab
                    if themedEdge || info.activeIndicator="Edge" || (not this.isVertical && info.tint.IsSome) then
                        (this.tabSpriteAt order (Some index) tab).stackLineColor |> Option.iter(fun color -> stripes.Add(r,color))
                    if r.Height>0 then bounds <- if bounds.IsEmpty then r else Rectangle.Union(bounds,r)
                | _ -> finish())
            finish()

    /// Keep the handle in its slot and paint the bar behind any gaps during a member drag.
    member private this.sortingStack (body:ISprite) =
        let buttons = ResizeArray<Pt * ISprite>()
        let gaps = ResizeArray<Pt * TabSprite<'id>>()
        let tabs = body.children.map(fun (at,sprite) ->
            match sprite with
            | :? TabSprite<'id> as tab when tab.displayInfo.stack.IsSome ->
                let origin = this.tabLocation tab.id
                if origin=at then at,sprite else
                if not this.isVertical then gaps.Add(origin,tab)
                if not (tab.displayInfo.stack |> Option.exists(fun m -> m.isExpandedHead)) then at,sprite else
                let handle,content = sprite.children.list |> List.partition(fun (_,child) -> child :? StackButtonSprite)
                for pt,child in handle do buttons.Add(origin.add pt,child)
                at,{new ISprite with member _.image = sprite.image
                                     member _.children = List2(content)}
            | _ -> at,sprite)
        {new ISprite with
            member _.children = List2(List.ofSeq buttons @ tabs.list)
            member _.image =
                let image = body.image
                if gaps.Count>0 then
                    use g = image.graphics
                    use fill = new SolidBrush(this.appearance.tabNormalBgColor)
                    for pt,tab in gaps do
                        use path = tab.fillPath
                        g.TranslateTransform(float32 pt.x,float32 pt.y)
                        g.FillPath(fill,path)
                        g.ResetTransform()
                image }

    member this.renderAt(position,?sortingStack:bool) =
        let clip = if this.reserveAddButton || this.rowButtonWidth>0 then Some(Rectangle(0,0,this.tabAreaWidth,this.tabAreaHeight)) else None
        let sorting = defaultArg sortingStack false
        let body = this.bodySpriteAt position
        let image = (if sorting then this.sortingStack body else body).renderWithin(clip)
        this.drawStackLines image (if sorting then (fun _ pt -> pt) else position)
        if this.isVertical then
            use graphics = image.graphics
            use outline = this.columnOutline(this.columnFrame)
            graphics.SetClip(outline,CombineMode.Exclude)
            graphics.CompositingMode <- CompositingMode.SourceCopy
            use clear = new SolidBrush(Color.Transparent)
            graphics.FillRectangle(clear,Rectangle(Point.Empty,image.size.Size))
        match this.addButtons with
        | (point,button)::_ ->
            use glyph = button.image.bitmap
            let bounds = Rectangle.Union(Rectangle(Point.Empty,image.size.Size),Rectangle(point.Point,glyph.Size))
            let surface =
                if bounds.Size=image.size.Size then image else
                use original = image.bitmap
                let expanded = Img(bounds.Size.Sz)
                use g = expanded.graphics
                g.DrawImageUnscaled(original,-bounds.X,-bounds.Y)
                expanded
            use g = surface.graphics
            g.DrawImageUnscaled(glyph,point.x-bounds.X,point.y-bounds.Y)
            surface
        | [] -> image

    member this.render = this.renderAt(fun _ pt -> pt)

    member this.collapsedHeight = max 1 (min this.size.height (Dpi.scale 4))

    member this.collapsedOffset =
        if this.direction=TabUp then this.size.height-this.collapsedHeight else 0

    /// Keep a solid hover target at the window edge, without text or icons.
    member this.renderCollapsed =
        if this.isVertical then
            let image = Img(Sz(Dpi.scale 4,max 1 this.size.height))
            use graphics = image.graphics
            graphics.SmoothingMode <- SmoothingMode.AntiAlias
            graphics.PixelOffsetMode <- PixelOffsetMode.Half
            use outline = this.columnOutline(Rectangle(Point.Empty,image.size.Size))
            use background = new SolidBrush(this.appearance.tabNormalBgColor)
            graphics.FillPath(background,outline)
            for location,tab in this.tabSprites.list do
                let color = tab.stripeColor |> Option.defaultValue tab.collapsedColor
                use brush = new SolidBrush(color)
                let state = graphics.Save()
                graphics.SetClip(Rectangle(0,location.y,image.size.width,tab.size.height))
                graphics.CompositingMode <- CompositingMode.SourceCopy
                graphics.FillPath(brush,outline)
                graphics.Restore(state)
            image
        else this.renderHorizontalCollapsed

    member private this.renderHorizontalCollapsed =
        let image = Img(Sz(this.size.width,this.collapsedHeight))
        use graphics = image.graphics
        let gapInset = max 1 (Dpi.scale 2)
        let height = float32 this.collapsedHeight
        // Whole pixels stay sharp with antialiasing on: pixel centres sit at half coordinates.
        graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        graphics.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
        /// A segment of the bar, with round ends where it ends the whole bar.
        let fillSegment (brush:Brush) (x:int) (width:int) roundLeft roundRight =
            let left,right = float32 x,float32(x+width)
            // Each round end is a half circle as tall as the bar, or narrower on a short segment.
            let cap = min height (float32 width/2.0f)
            use path = new Drawing2D.GraphicsPath()
            if roundLeft then path.AddArc(left,0.0f,cap,height,90.0f,180.0f) else path.AddLine(left,height,left,0.0f)
            if roundRight then path.AddArc(right-cap,0.0f,cap,height,270.0f,180.0f) else path.AddLine(right,0.0f,right,height)
            path.CloseFigure()
            graphics.FillPath(brush,path)
        let order = this.adjustedLorder
        for location,tab in this.tabSprites.list do
            let first = tab.id=order.head
            let last = tab.id=order.list.[order.count-1]
            let leftInset = if first then 0 else gapInset
            let rightInset = if last then 0 else gapInset
            // A flashing tab keeps its colour here too, so a call for attention still shows.
            let color = tab.collapsedColor
            use fill = new SolidBrush(color)
            let width = tab.size.width-leftInset-rightInset
            if width>0 then
                fillSegment fill (location.x+leftInset) width first last
                match tab.stripeColor with
                | Some stripeColor ->
                    let state = graphics.Save()
                    let thickness = min this.collapsedHeight (Dpi.scale 3)
                    let y = if this.direction=TabUp then this.collapsedHeight-thickness else 0
                    graphics.SetClip(Rectangle(location.x+leftInset,y,width,thickness))
                    use stripe = new SolidBrush(stripeColor)
                    fillSegment stripe (location.x+leftInset) width first last
                    graphics.Restore(state)
                | _ -> ()
                // The active tab's colour matches its window, so over the title bar its segment all
                // but disappears. Between other tabs it still shows, as the gap in the bar; at either
                // end the bar only looks shorter. There a short mark in the inactive tabs' colour, so
                // it reads as part of the bar, closes the bar at its end. A lone tab needs none:
                // there is nothing else it could be.
                if tab.isTop && this.lorder.count>1 && (first || last) then
                    let markWidth = min (Dpi.scale 6) (width/2)
                    if markWidth>0 then
                        let x = if first then location.x+leftInset else location.x+leftInset+width-markWidth
                        let cap =
                            match this.appearance.tabEffects.fill with
                            | MaterialFill(Decorative TabMotif.Cassette,_) when tab.decorated -> this.appearance.tabBorderColor
                            | _ -> this.appearance.tabNormalBgColor
                        use ink = new SolidBrush(cap)
                        fillSegment ink x markWidth true true
        image

    member this.tryHit(pt:Pt) =
        if this.buttonPlacement |> Option.exists(fun (_,button) -> button.Contains(pt.Point)) then
            this.zorder.tryHead |> Option.map(fun tab -> tab,TabNew)
        else
        let path = if Rectangle(0,0,this.tabAreaWidth,this.tabAreaHeight).Contains(pt.Point) then this.bodySprite.hit(pt) else List2()
        match path.tryHead with
        | Some(:? SplitJunctionSprite as junction) -> Some(unbox<'id> junction.owner,TabSplit)
        | _ ->
        maybe {
            let! tab = path.tryPick <| fun sprite ->
                match sprite with
                | :? TabSprite<'id> as ts -> Some ts
                | _ -> None
            let part : TabPart =
                match path.head with
                | :? TabSprite<'id> -> TabBackground
                | :? IconSprite -> TabIcon
                | :? StackButtonSprite -> TabStack
                | :? CloseButtonSprite -> TabClose
                | _ -> TabBackground
            return tab.id,part
        }
