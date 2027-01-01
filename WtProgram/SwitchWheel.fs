namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

module SwitchGlass =
    /// Average desktop detail once, then reuse a screen-aligned texture as the fan moves.
    let blur dark scale (source:Bitmap) =
        let reduce n = max 2 (int (float n/(30.0*scale)))
        use reduced = new Bitmap(reduce source.Width,reduce source.Height)
        use blurred = new Bitmap(source.Width,source.Height)
        use edges = new Imaging.ImageAttributes()
        edges.SetWrapMode(WrapMode.TileFlipXY)
        let resize (input:Bitmap) (output:Bitmap) mode =
            use g = Graphics.FromImage(output)
            g.InterpolationMode <- mode
            g.PixelOffsetMode <- PixelOffsetMode.Half
            g.DrawImage(input,Rectangle(Point.Empty,output.Size),0,0,input.Width,input.Height,GraphicsUnit.Pixel,edges)
        resize source reduced InterpolationMode.HighQualityBilinear
        // Protect text against extreme desktop colours before enlarging the blurred image.
        for y in 0..reduced.Height-1 do
            for x in 0..reduced.Width-1 do
                let c = reduced.GetPixel(x,y)
                let luma = (213*int c.R+715*int c.G+72*int c.B)/1000
                // Compress brightness separately from colour so dark wallpaper stays luminous
                // under light glass without washing out the hues of nearby windows.
                let tone = if dark then min 158 luma else 184+71*luma/255
                let channel value =
                    let delta = int value-luma
                    tone + delta*115/100 |> max (tone-85) |> min (tone+110) |> max 0 |> min 255
                reduced.SetPixel(x,y,Color.FromArgb(channel c.R,channel c.G,channel c.B))
        resize reduced blurred InterpolationMode.HighQualityBilinear
        new TextureBrush(blurred,WrapMode.TileFlipXY)

    let capture (bounds:Rectangle) create =
        try
            use desktop = new Bitmap(bounds.Width,bounds.Height,Imaging.PixelFormat.Format32bppRgb)
            use g = Graphics.FromImage(desktop)
            g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size,CopyPixelOperation.SourceCopy)
            Some(create (ThemeService.currentIsDark()) desktop)
        with :? System.Runtime.InteropServices.ExternalException -> None

    let sheen (g:Graphics) (edge:GraphicsPath) lightGlass =
        // A low-alpha gradient quantizes into visible bands on large, flat desktops.
        // Keep the desktop variation and use a uniform veil at the old midpoint.
        use veil = new SolidBrush(Color.FromArgb((if lightGlass then 85 else 24),Color.White))
        g.FillPath(veil,edge)
        use shade = new SolidBrush(Color.FromArgb((if lightGlass then 4 else 8),Color.Black))
        g.FillPath(shade,edge)

    let panel dark (source:Bitmap) =
        use texture = blur dark (float (Dpi.scale 100)/100.) source
        let bounds = RectangleF(0.f,0.f,float32 source.Width,float32 source.Height)
        use bitmap = new Bitmap(source.Width,source.Height)
        use g = Graphics.FromImage(bitmap)
        g.FillRectangle(texture,bounds)
        use tint = new SolidBrush(Color.FromArgb((if dark then 131 else 102),(SettingsColors.current()).surface))
        g.FillRectangle(tint,bounds)
        use edge = new GraphicsPath()
        edge.AddRectangle(bounds)
        sheen g edge (not dark)
        new TextureBrush(bitmap,WrapMode.TileFlipXY)

/// Drawing and picking use the same coordinates, measured clockwise from twelve o'clock.
module SwitchWheel =
    type Slot = { index:int; angle:float }
    type Layout = {
        size:int; width:int; cardWidth:float; cardRows:int; scale:float; radius:float; hub:float; rim:float; slots:Slot[]
        count:int; pageSize:int; fanRings:int }
    type Sector = { memberIndex:int; angle:float; sweep:float; inner:float; outer:float; card:RectangleF option }
    type Hit = Icon of int | Member of int | More | Page of int

    let private turn = Math.PI*2.0
    let private depth = 100.0
    let private sectors rim = int (turn*(rim+depth/2.0)/150.0)

    let private slots count selected pageSize =
        let start = max 0 selected/pageSize*pageSize
        let visible = max 0 (min pageSize (count-start))
        // The opening Alt+Tab normally selects the second item at twelve o'clock.
        let top = if visible>1 then 1 else 0
        Array.init visible (fun i -> { index=start+i; angle=turn*float(i-top)/float visible })

    /// Filtering changes only the candidates, never the size of the wheel.
    let filtered layout count selected =
        let capacity = if count<=layout.count then layout.pageSize else min layout.pageSize (max 12 layout.count)
        { layout with count=count; pageSize=capacity; slots=slots count selected capacity }

    /// Keep every icon on one circle. Beyond twelve windows, each extra 14px
    /// of radius adds about 88px of circumference for the next icon.
    let layout dpi (area:Size) count selected largestGroup =
        let unit = float (Dpi.scaleAt dpi 100)/100.0
        let available = float (min area.Width area.Height/2)
        let fan = if largestGroup>1 then 1 else 0
        let extent radius bands = radius+54.0+depth*float bands+24.0
        let growth = 14.0
        let minScale = max 0.8 (unit*0.55)
        let spare = available/minScale-extent 160.0 fan
        let pageSize = 12+max 0 (int (spare/growth))
        // A short last page and smaller groups keep the same footprint.
        let n = min pageSize count
        let baseRadius = if n<=12 then 100.0+5.0*float n else 160.0+growth*float(n-12)
        let hub = max (baseRadius*0.56) (baseRadius-70.0)
        let rim = baseRadius+54.0
        let radius = (hub+rim)/2.0
        let scale = min unit (available/extent baseRadius fan)
        let mutable bands = fan
        let mutable places = sectors rim
        while places<largestGroup && extent baseRadius (bands+1)*scale<=available do
            places <- places+sectors(rim+depth*float bands)
            bands <- bands+1
        let outer = extent baseRadius bands
        { size=2*int(min available (ceil (scale*outer))); scale=scale; radius=radius; hub=hub; rim=rim
          width=2*int(min available (ceil (scale*outer))); cardWidth=0.0; cardRows=0
          slots=slots count selected pageSize; count=count; pageSize=pageSize; fanRings=bands }

    let private cardPitch = 60.0

    /// Reserve space on both sides so changing apps never moves the wheel.
    let withCards (area:Size) largest layout =
        if layout.fanRings=0 then layout else
        let rows = max 1 (int ((float area.Height/layout.scale-32.0)/cardPitch))
        let columns = if largest>rows then 2.0 else 1.0
        let margin = layout.rim+36.0+(columns-1.0)*8.0
        let available = float (area.Width/2)
        let scale = min layout.scale (available/(margin+columns*160.0))
        let width = min 264.0 ((available/scale-margin)/columns)
        let height = (float (min largest rows)*cardPitch+32.0)*scale
        { layout with cardWidth=width; cardRows=rows; scale=scale
                      size=max layout.size (2*int (ceil (height/2.0)) |> min (area.Height/2*2))
                      width=2*int (min available (ceil ((margin+columns*width)*scale))) }

    let private cardSlots layout angle count =
        let left = sin angle < -0.001
        let side = if left then -Math.PI/2.0 else Math.PI/2.0
        let height = float (min count layout.cardRows)*cardPitch-8.0
        let limit = max 0.0 (float layout.size/(2.0*layout.scale)-height/2.0-16.0)
        let center = -cos angle*layout.radius |> max (-limit) |> min limit
        Array.init count (fun i ->
            let column,row = i/layout.cardRows,i%layout.cardRows
            let edge = layout.rim+12.0+float column*(layout.cardWidth+8.0)
            let x = if left then -edge-layout.cardWidth else edge
            let y = center-height/2.0+float row*cardPitch
            side,RectangleF(float32 x,float32 y,float32 layout.cardWidth,52.f))

    let pages layout = (layout.count+layout.pageSize-1)/layout.pageSize
    let pageTarget layout selected step =
        let total = max 1 (pages layout)
        let page = (selected/layout.pageSize+step+total)%total
        min (layout.count-1) (page*layout.pageSize+selected%layout.pageSize)

    let private fanRadii layout = Array.init layout.fanRings (fun i -> layout.rim+float i*depth)
    let private capacity layout =
        if layout.cardRows>0 then 2*layout.cardRows else fanRadii layout |> Array.sumBy sectors

    let memberPage layout memberCount index =
        let room = capacity layout
        if room>1 && memberCount>room then max 0 index/(room-1) else 0

    /// Long groups wrap onto successive outer arcs. On short displays one sector
    /// steps through the rest without making the titles tiny.
    let filteredFan (layout:Layout) selected memberCount page =
        match layout.slots |> Array.tryFind(fun slot -> slot.index=selected) with
        | Some slot when memberCount>0 && layout.fanRings>0 ->
            let radii = fanRadii layout

            let room = capacity layout
            let pages = if memberCount<=room then 1 else (memberCount+room-2)/(room-1)
            let mutable next = (page%pages)*(room-1)
            let mutable left = min room (memberCount-next+(if pages>1 then 1 else 0))
            let tiles =
                if layout.cardWidth>0.0 then
                    let cards = cardSlots layout slot.angle left
                    Array.init left (fun i ->
                        let angle,bounds = cards.[i]
                        { memberIndex=(if pages>1 && i=left-1 then -1 else next+i)
                          angle=angle; sweep=0.0; inner=0.0; outer=0.0; card=Some bounds })
                else
                    [| for inner in radii do
                           let n = min left (sectors inner)
                           let sweep = turn/float(sectors inner)
                           for i in 0..n-1 do
                               let more = pages>1 && left=1
                               yield { memberIndex=(if more then -1 else next); angle=slot.angle+float i*sweep
                                       sweep=sweep; inner=inner+5.0; outer=inner+depth; card=None }
                               next <- next+1
                               left <- left-1 |]
            tiles,pages
        | _ -> [||],1

    let fan layout selected memberCount page =
        if memberCount<2 then [||],1 else filteredFan layout selected memberCount page

    let private xy angle radius = PointF(float32(sin angle*radius),float32(-cos angle*radius))

    let point (layout:Layout) angle radius =
        let p = xy angle (radius*layout.scale)
        Point(layout.width/2+int(round p.X),layout.size/2+int(round p.Y))

    /// A straight path from a group to a distant tab can cut through other icons.
    /// Test whether the ray from the selected icon passes through a fan target.
    let towardFan layout selected (tiles:Sector[]) (point:Point) =
        let slot = layout.slots |> Array.find(fun slot -> slot.index=selected)
        let start = xy slot.angle layout.radius
        let dx = float (point.X-layout.width/2)/layout.scale-float start.X
        let dy = float (point.Y-layout.size/2)/layout.scale-float start.Y
        let length = sqrt(dx*dx+dy*dy)
        tiles |> Array.exists(fun tile ->
            let target = xy tile.angle ((tile.inner+tile.outer)/2.0)
            let target =
                match tile.card with
                | Some box -> PointF(box.Left+box.Width/2.f,box.Top+box.Height/2.f)
                | None -> target
            let x,y = float(target.X-start.X),float(target.Y-start.Y)
            let halfWidth = if tile.card.IsSome then 30.0 else tile.sweep*(tile.inner+tile.outer)/4.0
            x*dx+y*dy>0.0 && abs(x*dy-y*dx)<=halfWidth*length)

    let private centerScale layout = max 1.0 (min 1.5 (layout.hub/90.0))
    let pageArrow layout =
        let zoom = centerScale layout
        49.0*zoom,min (layout.hub*0.61) (60.0*zoom)

    let private square (p:PointF) radius =
        RectangleF(p.X-radius,p.Y-radius,radius*2.f,radius*2.f)

    let private selectedRadius progress focus = 24.f+4.f*progress*(1.f-focus)
    let private iconBacking center radius = SettingsShapes.rounded (square center (radius+9.f)) 12.f

    let overSelection (layout:Layout) selected progress focus (pointer:Point) =
        let slot = layout.slots |> Array.find(fun slot -> slot.index=selected)
        use path = iconBacking (xy slot.angle layout.radius) (selectedRadius progress focus)
        let local size value = float32 (float (value-size/2)/layout.scale)
        path.IsVisible(local layout.width pointer.X,local layout.size pointer.Y)

    /// Inset both sides by the same distance at each radius, even around a full circle.
    let private arcPath (tile:Sector) =
        let path = new GraphicsPath()
        let inner,outer = tile.inner,tile.outer
        let left r = tile.angle-tile.sweep/2.0+2.0/r
        let right r = tile.angle+tile.sweep/2.0-2.0/r
        let degrees angle = float32(angle*360.0/turn-90.0)
        let arc radius start finish =
            path.AddArc(square PointF.Empty (float32 radius),degrees start,degrees finish-degrees start)
        let corner (from:PointF) (via:PointF) (finish:PointF) =
            let control (p:PointF) = PointF(p.X+(via.X-p.X)*0.56f,p.Y+(via.Y-p.Y)*0.56f)
            path.AddBezier(from,control from,control finish,finish)
        let radius = min 11.0 ((outer-inner)*0.48)
        let a,b = left outer+radius/outer,right outer-radius/outer
        let c,d = right inner-radius/inner,left inner+radius/inner
        let side edge r = xy (edge r) r
        arc outer a b
        corner (xy b outer) (side right outer) (side right (outer-radius))
        corner (side right (inner+radius)) (side right inner) (xy c inner)
        arc inner c d
        corner (xy d inner) (side left inner) (side left (inner+radius))
        corner (side left (outer-radius)) (side left outer) (xy a outer)
        path.CloseFigure()
        path

    let private tabPath tile =
        match tile.card with
        | None -> arcPath tile
        | Some bounds -> SettingsShapes.rounded bounds (min 13.f (min bounds.Width bounds.Height/2.f))

    /// Keep the angular positions fixed as each band emerges from the rim.
    let revealTabs rim amount (tiles:Sector[]) =
        if amount>=1.0 then tiles
        elif amount<=0.0 then [||]
        else
            tiles |> Array.choose(fun tile ->
                match tile.card with
                | Some box ->
                    // Grow from the edge nearest the wheel, staying within the final hit box.
                    let anchor a b = min b (max a 0.f)
                    let t = float32 amount
                    let x = box.Left*t+anchor box.Left box.Right*(1.f-t)
                    let y = box.Top*t+anchor box.Top box.Bottom*(1.f-t)
                    if box.Height*t<1.f then None
                    else Some { tile with card=Some(RectangleF(x,y,box.Width*t,box.Height*t)) }
                | None ->
                    let inner = rim+(tile.inner-rim)*amount
                    let outer = rim+(tile.outer-rim)*amount
                    if outer-inner<1.0 then None else Some { tile with inner=inner; outer=outer })

    /// Only bridge shared edges for hover. The open ends and click targets stay unchanged.
    let betweenTabs (layout:Layout) (fan:Sector[]) (point:Point) =
        let x,y = float (point.X-layout.width/2)/layout.scale,float (point.Y-layout.size/2)/layout.scale
        let r = sqrt(x*x+y*y)
        let angle = atan2 x -y
        let mutable left,right = false,false
        for tile in fan do
            match tile.card with
            | Some bounds ->
                // Cover the entire 8px gutter, including both rounded corners.
                // A point inside a resting card can also be exposed by its lift.
                if bounds.Contains(float32 x,float32 y) then
                    left <- true
                    right <- true
                elif (RectangleF.Inflate(bounds,9.f,9.f)).Contains(float32 x,float32 y) then
                    if left then right <- true else left <- true
            | None ->
                if tile.inner<=r && r<=tile.outer then
                    let delta = Math.IEEERemainder(angle-tile.angle,turn)
                    // Allow for the 2px inset and the rounded corners on each side.
                    if abs(abs delta-tile.sweep/2.0)*r<=14.0 then
                        if delta<0.0 then left <- true else right <- true
        left && right

    let hit (layout:Layout) (fan:Sector[]) (point:Point) =
        let x,y = float (point.X-layout.width/2)/layout.scale,float (point.Y-layout.size/2)/layout.scale
        let r = sqrt(x*x+y*y)
        let angle = atan2 x -y
        let delta other = abs (Math.IEEERemainder(angle-other,turn))
        let arrowX,arrowY = pageArrow layout
        if r>layout.rim then
            fan |> Array.tryPick(fun tile ->
                if tile.card.IsNone && (r<tile.inner || r>tile.outer || delta tile.angle>tile.sweep/2.0) then None
                else
                    use path = tabPath tile
                    if not(path.IsVisible(float32 x,float32 y)) then None
                    elif tile.memberIndex<0 then Some More
                    else Some(Member tile.memberIndex))
        elif pages layout>1 && abs(y-arrowY)<=12.0*centerScale layout &&
             abs(abs x-arrowX)<=11.0*centerScale layout then
            Some(Page(if x<0.0 then -1 else 1))
        elif r<layout.hub || layout.slots.Length=0 then None
        else
            let slot = layout.slots |> Array.minBy(fun slot -> delta slot.angle)
            Some(Icon slot.index)

    let private text (g:Graphics) (font:Font) color (box:RectangleF) (value:string) highlights =
        // Keep single filenames and app names together. CJK titles can wrap between glyphs.
        let word = value |> Seq.forall(fun c -> c<'\u2e80' && not(Char.IsWhiteSpace c))
        let flags = if word then StringFormatFlags.NoWrap else StringFormatFlags.LineLimit
        use format = new StringFormat(Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                                      FormatFlags=flags,Trimming=StringTrimming.EllipsisCharacter)
        use ink = new SolidBrush(color)
        let runs = highlights |> List.filter(fun (i,n) -> i>=0 && n>0 && i+n<=value.Length) |> List.truncate 32
        // Keep a late match visible even when the title ends in an ellipsis.
        let value,runs =
            match runs with
            | (start,length)::_ when start>0 ->
                let prefix = value.Substring(0,start+length)
                let fits =
                    if word then g.MeasureString(prefix,font).Width<=box.Width
                    else g.MeasureString(prefix,font,int box.Width).Height<=box.Height
                if fits then value,runs else
                let mutable offset = max 1 (start-12)
                while offset<start && g.MeasureString("…"+prefix.Substring(offset),font).Width>box.Width do
                    offset <- offset+1
                if Char.IsLowSurrogate(value.[offset]) then offset <- offset-1
                "…"+value.Substring(offset),runs |> List.map(fun (i,n) -> i-offset+1,n)
            | _ -> value,runs
        if not runs.IsEmpty then
            format.SetMeasurableCharacterRanges(runs |> List.map(fun (i,n) -> CharacterRange(i,n)) |> List.toArray)
            use mark = new SolidBrush(Color.FromArgb(110,(SettingsColors.current()).accent))
            for region in g.MeasureCharacterRanges(value,font,box,format) do
                use region = region
                g.FillRegion(mark,region)
        g.DrawString(value,font,ink,box,format)

    let private shadow (g:Graphics) (path:GraphicsPath) glass =
        let saved = g.Save()
        g.TranslateTransform(0.f,4.f)
        for spread in [32;24;18;12;8;4] do
            use edge = new Pen(Color.FromArgb((if glass then 4 else 7),10,20,40),float32 spread,LineJoin=LineJoin.Round)
            g.DrawPath(edge,path)
        g.Restore(saved)

    let frost dark (layout:Layout) (source:Bitmap) =
        let brush = SwitchGlass.blur dark layout.scale source
        use transform = new Matrix()
        let step = 1.f/float32 layout.scale
        transform.Translate(-float32 layout.width*step/2.f,-float32 layout.size*step/2.f)
        transform.Scale(step,step)
        brush.Transform <- transform
        brush

    let private surface (g:Graphics) (layout:Layout) (edge:GraphicsPath) (p:SettingsPalette) contrast (glass:TextureBrush option) =
        let lightGlass = glass.IsSome && not contrast && not (ThemeService.currentIsDark())
        let alpha =
            match glass with
            | Some brush when not contrast ->
                g.FillPath(brush,edge)
                if lightGlass then 102 else 131
            | _ -> 255
        use bg = new SolidBrush(Color.FromArgb(alpha,p.surface))
        g.FillPath(bg,edge)
        if glass.IsSome && not contrast then
            let extent = float32 layout.size/(2.f*float32 layout.scale)
            let halfWidth = float32 layout.width/(2.f*float32 layout.scale)
            let bounds = RectangleF(-halfWidth,-extent,2.f*halfWidth,2.f*extent)
            SwitchGlass.sheen g edge lightGlass
            use glint = new LinearGradientBrush(bounds,Color.FromArgb(78,Color.White),Color.FromArgb(10,Color.White),90.f)
            use outline = new Pen(glint,0.8f)
            g.DrawPath(outline,edge)

    let private hubShadow (g:Graphics) (layout:Layout) (p:SettingsPalette) contrast glass =
        if not contrast then
            let lightGlass = Option.isSome glass && not (ThemeService.currentIsDark())
            let radius = float32 layout.hub
            let bounds = square PointF.Empty radius
            if glass.IsSome && not lightGlass then
                // Feather both sides of the shadow so even a bright desktop shows no hard rim.
                use circle = new GraphicsPath()
                circle.AddEllipse(bounds)
                use shadow = new PathGradientBrush(circle)
                let fade = new ColorBlend(4)
                fade.Positions <- [|0.f; 4.f/radius; 18.f/radius; 1.f|]
                fade.Colors <- [|Color.FromArgb(0,Color.Black); Color.FromArgb(32,Color.Black)
                                 Color.FromArgb(10,p.text); Color.FromArgb(10,p.text)|]
                shadow.InterpolationColors <- fade
                g.FillEllipse(shadow,bounds)
            else
                use well = new SolidBrush(Color.FromArgb(12,p.text))
                g.FillEllipse(well,bounds)
            if lightGlass then
                use shade = new SolidBrush(Color.FromArgb(12,Color.Black))
                g.FillEllipse(shade,bounds)
                // Fade the shadow inward and catch light along the lower lip.
                for i in 0..11 do
                    let inset = float32 i+0.5f
                    let shadow = Color.FromArgb(3*(12-i),Color.Black)
                    use pen = new Pen(shadow,1.f)
                    g.DrawEllipse(pen,square PointF.Empty (radius-inset))
                use light = new LinearGradientBrush(bounds,Color.FromArgb(12,Color.White),Color.FromArgb(108,Color.White),90.f)
                use lip = new Pen(light,1.f)
                g.DrawEllipse(lip,bounds)

    type Display = {
        selected:int; hovered:Hit option; activeMember:int; progress:float32; glass:TextureBrush option
        inFan:bool; tabFocus:float32; previousMember:int
        icon:int -> Bitmap option; hints:string[]; memberTitle:int -> string
        memberIcon:int -> Bitmap option; layerShortcut:bool
        dots:bool -> int -> Color list
        name:string; title:string; highlights:(int*int) list; nameHighlights:(int*int) list }

    let private hint (g:Graphics) (p:SettingsPalette) (font:Font) (labels:string[]) index x y =
        if index>=0 && index<labels.Length && labels.[index]<>"" then
            let label = labels.[index]
            let width = max 20.f (g.MeasureString(label,font).Width+6.f)
            let badge = RectangleF(x,y,width,21.f)
            use shape = SettingsShapes.rounded badge 6.f
            use fill = new SolidBrush(p.text)
            g.FillPath(fill,shape)
            text g font p.surface badge label []

    /// Leave the next band clear when a long group occupies several rings.
    let liftTabs (tiles:Sector[]) active previous progress focus =
        if focus=0.f || tiles.Length=0 then tiles else
        let outside = (Array.last tiles).outer
        tiles |> Array.map(fun tile ->
            let weight =
                if tile.memberIndex<0 then 0.f
                elif tile.memberIndex=active then (if previous<0 then 1.f else progress)
                elif tile.memberIndex=previous then 1.f-progress
                else 0.f
            let lift = float (focus*weight)*9.0
            match tile.card with
            | Some box ->
                let offset = xy tile.angle (lift*0.6)
                { tile with card=Some(RectangleF(box.X+offset.X,box.Y+offset.Y,box.Width,box.Height)) }
            | None ->
                { tile with inner=tile.inner+lift; outer=tile.outer+(if tile.outer=outside then lift else 0.0) })

    let previewColor (p:SettingsPalette) =
        if SystemInformation.HighContrast then p.accent
        else Theme.blend (if ThemeService.currentIsDark() then 0.50 else 0.32) p.accent p.surface

    let private drawFan (g:Graphics) (tiles:Sector[]) (view:Display) (p:SettingsPalette) contrast =
        use font = new Font(SettingsUi.uiFamily(),12.5f,FontStyle.Bold,GraphicsUnit.Pixel)
        use lines = new StringFormat(FormatFlags=StringFormatFlags.LineLimit,LineAlignment=StringAlignment.Center,
                                     Alignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter)
        let side = float32 TabMetrics.logicalIconSide
        for tile in tiles do
            let index = tile.memberIndex
            let active = if index<0 then view.hovered=Some More else index=view.activeMember
            let saved = g.Save()
            use path = tabPath tile
            let weight =
                if active then
                    if view.previousMember>=0 then 0.35f+0.65f*view.progress else 1.f
                elif index>=0 && index=view.previousMember then 0.65f*(1.f-view.progress)
                else 0.f
            let emphasis =
                if contrast || (active && (index<0 || view.hovered=Some(Member index))) then 1.f
                else view.tabFocus
            let ink =
                if weight<=0.f then p.text else
                let color = Theme.blend (float emphasis) p.accent p.selection
                let alpha = float32 p.selection.A + emphasis*float32 (255-int p.selection.A)
                let opacity = alpha*weight/255.f
                use fill = new SolidBrush(Color.FromArgb(int(alpha*weight),color))
                g.FillPath(fill,path)
                if contrast then p.onAccent else
                let background = Theme.blend (float opacity) color p.surface
                let preferred = if weight*emphasis>=0.5f then p.onAccent else p.text
                TextContrast.readable preferred background
            g.SetClip(path,CombineMode.Intersect)
            let lift = float (weight*view.tabFocus)*2.0
            let point = xy tile.angle ((tile.inner+tile.outer)/2.0+lift)
            let width = float32(86.0+42.0*abs(cos tile.angle)**6.0)
            let title = if index<0 then "•••" else (view.memberTitle index).Replace('\r',' ').Replace('\n',' ')
            let image = if index<0 then None else view.memberIcon index
            match tile.card with
            | Some bounds ->
                let y = bounds.Top+bounds.Height/2.f
                let offset = if image.IsSome then side+10.f else 0.f
                let hintWidth = if view.inFan && view.hints.Length>0 then 26.f else 0.f
                image |> Option.iter(fun bitmap ->
                    let icon = RectangleF(bounds.Left+14.f,float32 y-side/2.f,side,side)
                    TagDot.besideIcon g (Rectangle.Round icon) 5 active (view.dots true index)
                    g.DrawImage(bitmap,icon))
                use brush = new SolidBrush(ink)
                lines.Alignment <- StringAlignment.Near
                let room = bounds.Width-28.f-offset-hintWidth
                if room>1.f then
                    g.DrawString(title,font,brush,RectangleF(bounds.Left+14.f+offset,y-21.f,room,42.f),lines)
                if view.inFan then hint g p font view.hints index (bounds.Right-30.f) (float32 y-10.f)
            | None ->
                let offset = if image.IsSome then side+4.f else 0.f
                let lineCount = if g.MeasureString(title,font).Width>width then 2.f else 1.f
                let height = lineCount*font.GetHeight(g)+1.f
                let top = point.Y-(offset+height)/2.f
                image |> Option.iter(fun bitmap ->
                    let icon = RectangleF(point.X-side/2.f,top,side,side)
                    TagDot.besideIcon g (Rectangle.Round icon) 5 active (view.dots true index)
                    g.DrawImage(bitmap,icon))
                use brush = new SolidBrush(ink)
                g.DrawString(title,font,brush,RectangleF(point.X-width/2.f,top+offset,width,height),lines)
                if view.inFan then
                    let corner = xy (tile.angle-tile.sweep/2.0+20.0/(tile.outer-20.0)) (tile.outer-20.0)
                    hint g p font view.hints index (corner.X-10.f) (corner.Y-10.f)
            g.Restore(saved)

    let private drawIcons (g:Graphics) (layout:Layout) (view:Display) (p:SettingsPalette) contrast =
        // GDI+ high-quality prefiltering shifts the sample origin as the icon grows.
        let saved = g.Save()
        g.InterpolationMode <- InterpolationMode.Bicubic
        g.PixelOffsetMode <- PixelOffsetMode.Half
        use hintFont = new Font(SettingsUi.uiFamily(),13.f,FontStyle.Bold,GraphicsUnit.Pixel)
        let progress = if view.previousMember>=0 then 1.f else view.progress
        for slot in layout.slots do
            let center = xy slot.angle layout.radius
            let active = view.selected=slot.index
            let radius = if active then selectedRadius progress view.tabFocus else 24.f
            let box = square center radius
            if active && (not contrast || not view.inFan) then
                use shape = iconBacking center radius
                let focus = match view.hovered with Some(Member _) -> 1.f | _ -> view.tabFocus
                let tint = Theme.blend (float focus) p.selection p.accent
                let alpha = 255.f+focus*float32 (int p.selection.A-255)
                use backing = new SolidBrush(Color.FromArgb(int alpha,tint))
                g.FillPath(backing,shape)
            TagDot.besideIcon g (Rectangle.Round box) 5 active (view.dots false slot.index)
            match view.icon slot.index with
            | Some image -> g.DrawImage(image,box)
            | None ->
                use pen = new Pen((if active && not view.inFan then p.onAccent else p.text),2.f)
                g.DrawRectangle(pen,center.X-16.f,center.Y-13.f,32.f,26.f)
                g.DrawLine(pen,center.X-16.f,center.Y-6.f,center.X+16.f,center.Y-6.f)
            if not view.inFan then hint g p hintFont view.hints slot.index (box.X-5.f) (box.Y-5.f)
        g.Restore(saved)

    /// Keep the editor above the same heading bounds used outside search.
    let searchInset layout fieldHeight =
        let radius = int(layout.hub*layout.scale)
        let zoom = centerScale layout
        let clearance = if layout.hub/zoom<73.0 then 26.0 else 35.0
        max (int (ceil (clearance*zoom*layout.scale))) (min (radius-fieldHeight-Dpi.scale 5) (radius*2/5))

    let private layerKey = SettingsShortcut.encode (Keys.Alt ||| Keys.A) |> SettingsShortcut.text
    let private drawLayerKey (g:Graphics) (font:Font) (color:Color) y =
        let width = g.MeasureString(layerKey,font).Width+10.f
        let x = -(width+20.f)/2.f
        let cap = RectangleF(x,y-10.f,width,20.f)
        use outline = SettingsShapes.rounded cap 5.f
        use edge = new Pen((if SystemInformation.HighContrast then color else Color.FromArgb(150,color)),1.f)
        g.DrawPath(edge,outline)
        text g font color cap layerKey []
        use pen = new Pen(color,1.5f,StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
        for direction in [-1.f;1.f] do
            let tip = cap.Right+14.f+5.5f*direction
            let row = y-2.5f*direction
            g.DrawLines(pen,[|PointF(tip-11.f*direction,row);PointF(tip,row);PointF(tip-3.f*direction,row-3.f*direction)|])

    let private drawCenter (g:Graphics) (layout:Layout) (view:Display) (p:SettingsPalette) =
        let zoom = float32(centerScale layout)
        g.ScaleTransform(zoom,zoom)
        let radius = float32 layout.hub/zoom
        let width = 1.8f*radius
        let small = radius<73.f
        use heading = new Font(SettingsUi.uiFamily(),(if small then 14.f else 16.f),FontStyle.Bold,GraphicsUnit.Pixel)
        use body = new Font(SettingsUi.uiFamily(),12.f,GraphicsUnit.Pixel)
        let detail = view.title<>"" && view.title<>view.name
        let h = if small then 19.f else 36.f
        let y = -(25.f+h)/2.f
        text g heading p.text (RectangleF(-width/2.f,y,width,24.f)) view.name view.nameHighlights
        if detail then
            text g body p.text (RectangleF(-width/2.f,y+25.f,width,h)) view.title view.highlights
        if view.layerShortcut then
            let ink = if view.glass.IsSome && not SystemInformation.HighContrast then Theme.blend 0.55 p.text p.muted else p.muted
            drawLayerKey g body ink (min (radius-21.f) (radius*0.73f))
        if not view.inFan && pages layout>1 then
            let arrowX,arrowY = pageArrow layout
            let y = float32 arrowY/zoom
            for step in [-1;1] do
                let direction = float32 step
                let x = direction*float32 arrowX/zoom
                use pen = new Pen((if view.hovered=Some(Page step) then p.accentText else p.text),1.8f,LineJoin=LineJoin.Round)
                g.DrawLines(pen,[|PointF(x-direction*2.f,y-4.f);PointF(x+direction*2.f,y);PointF(x-direction*2.f,y+4.f)|])

    let private setup (g:Graphics) (layout:Layout) =
        let center = float32 layout.size/2.f
        g.TranslateTransform(float32 layout.width/2.f,center)
        g.ScaleTransform(float32 layout.scale,float32 layout.scale)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.InterpolationMode <- InterpolationMode.HighQualityBicubic
        g.TextRenderingHint <- Drawing.Text.TextRenderingHint.AntiAliasGridFit

    /// One popup owns one desktop capture. Selection and search can change its slots
    /// without changing the physical disk or its texture coordinates.
    type GlassCache() =
        let mutable image:Bitmap = null
        let mutable key = None
        member _.Get(layout:Layout, brush:TextureBrush, palette:SettingsPalette, render:Graphics -> unit) =
            let next = Some(layout.width,layout.size,layout.scale,layout.rim,layout.hub,brush,
                            palette.surface,palette.text,ThemeService.currentIsDark())
            if key<>next then
                key <- None
                if not(isNull image) then image.Dispose()
                image <- new Bitmap(layout.width,layout.size,Imaging.PixelFormat.Format32bppPArgb)
                use bg = Graphics.FromImage(image)
                setup bg layout
                render bg
                key <- next
            image
        interface IDisposable with
            member _.Dispose() =
                if not(isNull image) then image.Dispose()
                image <- null
                key <- None

    let drawCached (cache:GlassCache option) (g:Graphics) (layout:Layout) (fan:Sector[]) (view:Display) =
        let saved = g.Save()
        setup g layout
        let p = SettingsColors.current()
        let contrast = SystemInformation.HighContrast
        // Tint the actual backdrop so the preview remains distinct over light and dark desktops.
        let preview =
            if view.glass.IsSome && not contrast then Color.FromArgb(124,p.accent)
            else previewColor p
        let p = { p with selection=preview }
        let fan = liftTabs fan view.activeMember view.previousMember view.progress view.tabFocus
        use edge = new GraphicsPath()
        edge.AddEllipse(square PointF.Empty (float32 layout.rim))
        use tabs = new GraphicsPath()
        for tile in fan do
            use path = tabPath tile
            tabs.AddPath(path,false)
        let cached =
            match cache,view.glass with
            | Some store,Some brush when not contrast ->
                let background = store.Get(layout,brush,p,fun bg ->
                    surface bg layout edge p false view.glass
                    hubShadow bg layout p false view.glass)
                Some background
            | _ -> None
        if fan.Length>0 then edge.AddPath(tabs,false)
        // The shadow must exclude both shapes, even as the gap opens and closes.
        if not contrast then
            let state = g.Save()
            g.SetClip(edge,CombineMode.Exclude)
            shadow g edge view.glass.IsSome
            g.Restore(state)
        match cached with
        | None ->
            surface g layout edge p contrast view.glass
            hubShadow g layout p contrast view.glass
        | Some background ->
            let state = g.Save()
            g.ResetTransform()
            g.DrawImageUnscaled(background,0,0)
            g.Restore(state)
            if fan.Length>0 then surface g layout tabs p contrast view.glass
        // A title needs more contrast than the large app icon on the inner ring.
        let tabPreview =
            if contrast then p.accent
            elif view.glass.IsSome then Color.FromArgb(56,p.accent)
            else Theme.blend 0.44 p.selection p.surface
        drawFan g fan view { p with selection=tabPreview } contrast
        drawIcons g layout view p contrast
        drawCenter g layout view p
        g.Restore(saved)

    let draw g layout fan view = drawCached None g layout fan view
