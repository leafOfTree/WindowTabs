// Run through tests/Run-Tests.ps1 -Suites TabShadow (STA + Application.Run).
// Creates temporary test HWNDs outside the desktop; does not alter running groups.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"

open System
open System.Drawing
open System.Drawing.Imaging
open System.Runtime.InteropServices
open Bemo
open Bemo.Win32.Forms

let referenceShadow width height (mask:byte[]) padding flush =
    let w = width + padding * 2
    let h = height + padding
    let sigma = float padding / 3.0
    let weights = Array.init (padding * 2 + 1) (fun i ->
        let d = float (i - padding)
        exp (-d * d / (2.0 * sigma * sigma)))
    let total = Array.sum weights
    let kernel = weights |> Array.map (fun v -> v / total)
    let sample x y =
        let sx = x - padding
        let sy = y - padding
        if sx < 0 || sx >= width || sy < 0 || sy >= height then 0.0
        else float mask.[sy * width + sx] / 255.0
    let horizontal = Array.zeroCreate<float> (w * h)
    for y in padding .. h - 1 do
        for x in 0 .. w - 1 do
            let mutable v = 0.0
            for k in -padding .. padding do
                v <- v + sample (x + k) y * kernel.[k + padding]
            horizontal.[y * w + x] <- v
    let pixels = Array.zeroCreate<byte> (w * h * 4)
    // Fade the side tails into the window junction, unless the strip stands flush on an edge that
    // goes on, where its last row is taken to go on below it. No bottom shadow row.
    let fadeHeight = max 1 (padding / 3)
    for y in 0 .. h - 1 do
        let fade = if flush then 1.0 else min 1.0 (float (h - 1 - y) / float fadeHeight)
        for x in 0 .. w - 1 do
            let mutable v = 0.0
            for k in -padding .. padding do
                let sy = y + k
                if sy >= 0 && sy < h then
                    v <- v + horizontal.[sy * w + x] * kernel.[k + padding]
                elif flush && sy >= h then
                    v <- v + horizontal.[(h - 1) * w + x] * kernel.[k + padding]
            // The helper is owned by (and above) the strip; cut the tabs out.
            let exterior = 1.0 - sample x y
            pixels.[(y * w + x) * 4 + 3] <- byte (Math.Round(64.0 * v * exterior * fade))
    let bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb)
    let data = bitmap.LockBits(Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb)
    try
        for y in 0 .. h - 1 do
            Marshal.Copy(pixels, y * w * 4, IntPtr.Add(data.Scan0, y * data.Stride), w * 4)
    finally
        bitmap.UnlockBits(data)
    bitmap


let main () =
    let check condition message = if not condition then failwith message
    let pixels (bitmap:Bitmap) =
        let data = bitmap.LockBits(Rectangle(0,0,bitmap.Width,bitmap.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb)
        try
            let bytes = Array.zeroCreate<byte> (bitmap.Width*bitmap.Height*4)
            for y in 0..bitmap.Height-1 do
                Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),bytes,y*bitmap.Width*4,bitmap.Width*4)
            bytes
        finally bitmap.UnlockBits(data)
    let renderer = TabShadow.Renderer()
    let groups = Array.init 20 (fun _ -> TabShadow.Renderer())
    let blank = Array.zeroCreate<byte> (1200*40)
    let before = GC.GetTotalMemory(true)
    for group in groups do
        use shadow = group.Render(1200,40,blank,15,TabUp)
        check (shadow.Width=1230) "Unexpected shadow width"
    let retained = GC.GetTotalMemory(true) - before
    GC.KeepAlive(groups)
    // A retained double buffer per group would cost over 10 MiB here.
    check (retained < 4L*1024L*1024L) (sprintf "Idle shadow workspaces retained %d bytes" retained)
    let random = Random(42)
    // Compare every alpha value with the original convolution, including
    // partial alpha, direction changes and reused buffers after larger frames.
    for width,height,padding in [315,42,22;160,26,15;40,12,3;280,35,20;60,18,8] do
      for partial in [false;true] do
        let mask = Array.init (width*height) (fun i ->
            if partial then byte(random.Next(256))
            elif i%width>width/5 && i%width<width*4/5 && i/width>1 then 255uy else 0uy)
        for direction in [TabUp;TabDown] do
          for flush in [false;true] do
            let input = if direction=TabUp then mask else Array.init mask.Length (fun i -> mask.[(height-1-i/width)*width+i%width])
            use expected = referenceShadow width height input padding flush
            if direction=TabDown then expected.RotateFlip(RotateFlipType.RotateNoneFlipY)
            use actual = renderer.Render(width,height,mask,padding,direction,flush=flush)
            check (pixels actual = pixels expected) "Optimized shadow pixels differ from the original convolution"
    let padding = 15
    let width, height = 160, 26
    let mask = Array.init (width * height) (fun i ->
        let x, y = i % width, i / width
        if x >= 20 && x < 140 && y >= 1 && y < height - 1 then 255uy else 0uy)
    use empty = TabShadow.render width height (Array.zeroCreate (width * height)) padding
    check (TabShadow.silhouette empty |> Array.forall ((=) 0uy)) "Empty strip casts a shadow"
    use hitArea = new Bitmap(width, height)
    do
        use g = Graphics.FromImage(hitArea)
        g.Clear(Color.FromArgb(1, 1, 1, 1))
    check (TabShadow.silhouette hitArea |> Array.forall ((=) 0uy)) "Hit-test background casts a shadow"
    use glass = new Bitmap(5,1)
    let alphas = [|1;80;TabGlass.minAlpha;235;255|]
    alphas |> Array.iteri(fun x a -> glass.SetPixel(x,0,Color.FromArgb(a,Color.Black)))
    check (TabShadow.glassSilhouette glass=[|0uy;80uy;255uy;255uy;255uy|])
          "Changing glass tint or title changed the shadow inside the strip"
    check ((TabShadow.silhouette glass).[3]=235uy) "Ordinary shadows lost partial opacity"

    // A preview generated by the actual tab renderer, on white and dark backgrounds.
    let appearance : TabAppearanceInfo = {
        tabEffects=TabEffects.plain; tabStyle=JoinedTabs; tabHeight=26; tabMaxWidth=210; tabOverlap=0; tabHeightOffset=0
        tabIndentFlipped=0; tabIndentNormal=0; tabTextColor=Color.Black; tabFlashBgColor=Color.Orange
        tabNormalBgColor=Color.FromArgb(204,204,204)
        tabActiveBgColor=Color.White; tabHighlightBgColor=Color.FromArgb(228,228,228)
        tabBorderColor=Color.FromArgb(168,168,168) }
    let info text : TabDisplayInfo = {
        tint=None; colorStyle="Stripe"; selected=false; stack=None; pinnedStack=false; numberBadge=None; bgColor=None; text=text; icon=SystemIcons.Application
        textFont=SystemFonts.MenuFont; textBrush=Brushes.Black; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail=None; isPinned=false; activeIndicator="Off"; closeButton="ActiveAndHover" }
    let ts : TabStripSprite<int> = {
        tabs=Map2(List2([1,info "Active tab"; 2,info "Another window"]))
        lorder=List2([1;2]); zorder=List2([1;2]); size=Sz(420,28)
        slide=None; direction=TabUp; alignment=TabLeft; onlyIcons=false; held=None; expandedRow=None; columnReveal=None; position=None; rowSlide=None; showAddButton=false; reserveAddButton=false; buttonScreen=None; windowRight=None; visibleSpan=None; centerShift=0.0; blocked=[]; dock=TabDockTop; scrollOffset=0; scrollExpansion=0.0f
        transparent=true; appearance=appearance; hover=None; captured=None }
    if not System.Windows.Forms.SystemInformation.HighContrast then
        use scene = new Bitmap(560,240)
        let area = Rectangle(Point.Empty,scene.Size)
        let picture = GlassWallpaper.FromImage(area,area,WallpaperPosition.Stretch,Color.Blue,scene)
        let palette,effects = (ThemeRegistry.resolveVariant true "frosted-glass").Value
        let style = Theme.resolveWith true false true Theme.defaultGeometry palette
                        {effects with glassLayer=Some {wallpaper=picture;origin=picture.PreviewCenter}}
        let clear = {info "" with closeButton="Never"}
        for shape in [JoinedTabs;FolderTabs;FloatingTabs] do
            let row = {ts with tabs=Map2(List2([1,clear;2,clear]));appearance={style with tabStyle=shape;tabHeight=28;tabMaxWidth=210}}
            for dock in [TabDockTop;TabDockLeft;TabDockRight] do
                let strip = if dock=TabDockTop then row else {row with dock=dock;size=Sz(210,90)}
                use image = strip.render.bitmap
                for id in [1;2] do
                    let bounds = strip.tabBounds id
                    let x,y = bounds.X+bounds.Width*2/3,bounds.Y+bounds.Height/2
                    let alpha = (image.GetPixel(x,y)).A
                    check (alpha<255uy && int alpha>=TabGlass.minAlpha) (sprintf "Glass lost transparency on %A, %A" dock shape)
                    if dock=TabDockTop then
                        use joined = (UnifiedBar.compose row.appearance row.renderBounds row.size.Size row.render).bitmap
                        use maximized = (UnifiedBar.maximizedWith row.appearance false row.render).bitmap
                        check ((joined.GetPixel(x,y)).A=alpha && (maximized.GetPixel(x,y)).A=alpha)
                              "A second layer of glass changed the transparency of a unified tab"
    let originalVerticalDpi = Dpi.value()
    try
        for dpi in [96;120;144;192] do
            Dpi.set dpi
            let tags = [Color.FromArgb(61,123,225);Color.FromArgb(172,83,204);Color.FromArgb(22,133,103)]
            let marked = {info "Project notes" with tagDots=tags}
            use titleFont = new Font(SystemFonts.MenuFont.FontFamily,float32 (Dpi.scale 12),GraphicsUnit.Pixel)
            let tagged text dots = {info text with textFont=titleFont; tagDots=dots}
            let titles =
                {ts with appearance=Theme.dark.scaled; size=Dpi.scaleSize(Sz(630,28))
                         tabs=Map2(List2([
                             1,tagged "资料" [tags.Head]
                             2,tagged "项目笔记" tags.Tail
                             3,tagged "WindowTabs — Build Release" [tags.Head]]))
                         lorder=List2([1;2;3]); zorder=List2([1;2;3])}
            use measureSurface = new Bitmap(1,1)
            use measure = Graphics.FromImage(measureSurface)
            let iconLeft (tab:TabSprite<int>) =
                (tab :> ISprite).children.list |> List.pick(fun (at,child) ->
                    match child with :? IconSprite as icon -> Some(at.x+icon.padding) | _ -> None)
            let firstX (tab:TabSprite<int>) = (fst tab.tagDots.Head).Left
            for _,tab in titles.tabSprites.list do
                let plain = {tab with displayInfo={tab.displayInfo with tagDots=[]}}
                check (firstX tab>0 && (fst (List.last tab.tagDots)).Right < iconLeft plain)
                    "Tags did not fit in the original margin before the app icon"
                check (iconLeft tab=iconLeft plain && tab.textLocation=plain.textLocation &&
                       tab.textSize=plain.textSize && tab.titleCut=plain.titleCut)
                    "Adding the first tag moved the icon or reduced title space"
                let width = measure.MeasureString(tab.displayInfo.text,titleFont).Width |> ceil |> int
                check (tab.titleCut=(width>tab.textSize.width)) "The title tooltip disagrees with the space left by the tags"
                for stack in [None; Some(DropdownHead(2,false))] do
                    let idle = {tab with isTop=false; displayInfo={tab.displayInfo with stack=stack}}
                    let hover = {idle with hover=Some TabBackground}
                    check (hover.showCloseButton && idle.tagDots=hover.tagDots) "Showing Close shifted a dot under the pointer"
            let _,short = titles.tabSprites.head
            let idle = {short with isTop=false}
            let dotColor (tab:TabSprite<int>) =
                let rect,_ = tab.tagDots.Head
                use image = (tab :> ISprite).image.bitmap
                image.GetPixel(rect.Left+rect.Width/2,rect.Top+rect.Height/2).ToArgb()
            let highContrast = System.Windows.Forms.SystemInformation.HighContrast
            let full = (if highContrast then SystemColors.WindowText else tags.Head).ToArgb()
            let light = {idle with appearance=Theme.light.scaled}
            let lightness c = let l,_,_ = Theme.OkLab.ofColor c in l
            for tab in [light;{light with onlyIcon=true;displayInfo=marked}
                        {idle with displayInfo={marked with tint=Some Color.RoyalBlue; colorStyle="Fill"}}] do
                let active = {tab with isTop=true}
                let expected = if highContrast then 0.0 else lightness active.fillColor - lightness tab.fillColor
                let actual = lightness (Color.FromArgb(full)) - lightness (Color.FromArgb(dotColor tab))
                check (abs (expected-actual)<0.004) (sprintf "Tag dimmed by %.3f while its background dimmed by %.3f" actual expected)
            for tab in [short;idle;{idle with appearance={idle.appearance with tabActiveBgColor=idle.fillColor}}
                        {light with hover=Some TabBackground};{light with captured=Some TabBackground}] do
                check (dotColor tab=full) "A selected, hovered or pressed tag stayed dim"
            if not highContrast then
                // The same rose tag used to turn pale pink on the gold wood grain.
                let rose = Color.FromArgb(214,73,113)
                let muted = Color.FromArgb(123,38,62)
                let palette,effects = (ThemeRegistry.resolveVariant true "wood-grain").Value
                let wood = Theme.resolveWith true false true Theme.defaultGeometry palette effects
                let wood = {wood with tabActiveBgColor=Color.FromArgb(122,99,34); tabStyle=JoinedTabs; tabHeight=24}
                let fixture =
                    {titles with appearance=wood.scaled;size=Dpi.scaleSize(Sz(600,24));zorder=List2([2;1;3])
                                 tabs=Map2(List2([for i in 1..3 -> i,tagged "bash.exe" [rose]]))}
                for _,tab in fixture.tabSprites.list do
                    let expected = if tab.isTop then rose else muted
                    check (dotColor tab=expected.ToArgb()) (sprintf "Wood grain changed the tag at %d DPI on %A" dpi tab.fillColor)
                    check (dotColor {tab with hover=Some TabBackground}=rose.ToArgb()) "A hover recoloured the tag"
                if dpi=120 then
                    use sample = fixture.render.bitmap
                    sample.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-wood.png"))
            // The active side indicator can occupy part of the usual left margin.
            for style in [JoinedTabs;FolderTabs;FloatingTabs] do
                for width in [28;50;210] do
                    let tab =
                        {short with onlyIcon=width<90; size=Dpi.scaleSize(Sz(width,28))
                                    appearance={short.appearance with tabStyle=style}
                                    displayInfo={marked with activeIndicator="Side"}}
                    let plain = {tab with displayInfo={tab.displayInfo with tagDots=[]}}
                    let off = {plain with displayInfo={plain.displayInfo with activeIndicator="Off"}}
                    use side = (plain :> ISprite).image.bitmap
                    use without = (off :> ISprite).image.bitmap
                    let label = sprintf "Side indicator on %A at %d DPI, %dpx" style dpi width
                    check (tab.tagDots.Length=tags.Length && iconLeft tab=iconLeft plain) (label+" displaced the icon or dots")
                    if dpi=120 then
                        use tagged = (tab :> ISprite).image.bitmap
                        let name = sprintf "window-tags-side-%A-%d.png" style width
                        tagged.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",name))
                    for rect,_ in tab.tagDots do
                        let x,y = rect.X+rect.Width/2,rect.Y+rect.Height/2
                        check (side.GetPixel(x,y)=without.GetPixel(x,y)) (sprintf "%s ran under a dot at %d,%d" label x y)
            let renamed = {short with displayInfo=tagged "📌 Notes" [tags.Head]}
            let long = {short with displayInfo=tagged (String.replicate 12 "👩🏽‍💻 Notes ") [tags.Head]}
            check (not renamed.titleCut && firstX renamed=firstX short) "Renaming an emoji title shifted its tag"
            check (long.titleCut && firstX long=firstX short) "A truncated title moved its tag"
            if dpi=120 then
                use image = titles.render.bitmap
                image.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-title-layout.png"))
                let states =
                    {titles with hover=Some(3,TabBackground)
                                 tabs=Map2(List2([1,tagged "当前标签" tags;2,tagged "未激活" tags;3,tagged "鼠标悬停" tags]))}
                use sample = states.render.bitmap
                sample.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-states.png"))
                let examples = [
                    1,tagged "一个标记" [tags.Head]
                    2,tagged "两个标记" (List.take 2 tags)
                    3,tagged "三个标记" tags ]
                let counts = {titles with tabs=Map2(List2 examples)}
                use columns = counts.render.bitmap
                columns.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-columns.png"))
                let examples = [
                    1,tagged "没有标记" []
                    2,tagged "一个标记" [tags.Head]
                    3,tagged "三个标记" tags ]
                for theme,name in [Theme.dark,"dark"; Theme.light,"light"] do
                    let row = {titles with appearance=theme.scaled; tabs=Map2(List2 examples)}
                    use sample = row.render.bitmap
                    sample.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-padding-"+name+".png"))
            for dock,width in [TabDockTop,28;TabDockTop,50;TabDockLeft,48;TabDockBottom,90;TabDockTop,210;TabDockRight,190] do
                let column = dock=TabDockLeft || dock=TabDockRight
                for stack in [None;Some(DropdownHead(2,false))] do
                    let row =
                        {ts with dock=dock; onlyIcons=width<90; appearance=Theme.dark.scaled; hover=Some(1,TabBackground)
                                 size=Dpi.scaleSize(if column then Sz(width,70) else Sz(width*2,28))
                                 tabs=Map2(List2([1,{marked with stack=stack};2,{info "Research" with tagDots=[tags.Head]}]))}
                    let origin,tab = row.tabSprites.head
                    let slots = tab.tagDots
                    let label = sprintf "Tag dots at %d DPI on %A, %dpx, %A" dpi dock width stack
                    check (List.map snd slots=tags) (label+" dropped or reordered a colour")
                    let icon = iconLeft tab
                    let plain = {tab with displayInfo={tab.displayInfo with tagDots=[]}}
                    check (iconLeft plain=icon && plain.textLocation=tab.textLocation &&
                           plain.textSize=tab.textSize && plain.showCloseButton=tab.showCloseButton)
                        (label+" moved the icon, title or close button")
                    for bounds,_ in slots do
                        check (bounds.Width=bounds.Height && bounds.X>=0 && bounds.Right<=icon &&
                               bounds.Y>=0 && bounds.Bottom<=tab.size.height) (sprintf "%s misplaced a dot %A" label bounds)
                        check (slots |> List.filter(fun (other,_) -> bounds.IntersectsWith(other)) |> List.length = 1)
                            (label+" merged two dots")
                        let pt = origin.add(Pt(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2))
                        check (row.tryHit(pt)=Some(1,TabBackground)) (sprintf "%s intercepted the tab click at %A" label pt)
                    if width=50 && stack.IsNone then check tab.showCloseButton "Adding tags removed the icon-only close button"
                    let first = fst slots.Head
                    let last = fst (List.last slots)
                    check (first.Width<=Dpi.scale 6 && last.Bottom>first.Bottom &&
                           List.forall(fun (rect:Rectangle,_) -> rect.X=first.X && rect.Width=first.Width) slots)
                        (label+" did not fit in a single column of small dots")
                    for count in [1;2;3] do
                        let fewer = {tab with displayInfo={tab.displayInfo with tagDots=List.take count tags}}
                        let top = fst fewer.tagDots.Head
                        let bottom = fst (List.last fewer.tagDots)
                        check (top.X=first.X && top.Width=first.Width && iconLeft fewer=icon &&
                               abs ((top.Top+bottom.Bottom)-(first.Top+last.Bottom))<=1 &&
                               fewer.textLocation=tab.textLocation) (label+" shifted when changing the number of tags")
                    if dpi=120 && (dock=TabDockTop || dock=TabDockBottom) then
                        use image = row.render.bitmap
                        let file = sprintf "window-tags-strip-%d%s.png" width (if stack.IsSome then "-stack" else "")
                        image.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",file))
            // Icon-only rows and scrolled sidebars must leave both the icon and the count clickable.
            for dock,width in [TabDockTop,28;TabDockTop,50;TabDockLeft,48;TabDockRight,48;TabDockBottom,90;TabDockTop,210;TabDockRight,190] do
                let vertical = dock=TabDockLeft || dock=TabDockRight
                for mark in [DropdownHead(2,false);AccordionHead(12,false);AccordionHead(12,true);DropdownHead(2,true)] do
                    let row =
                        { ts with dock=dock; appearance=Theme.dark.scaled; onlyIcons=width<90; hover=Some(1,TabBackground)
                                  size=Dpi.scaleSize(if vertical then Sz(width,43) else Sz(width*2,28))
                                  tabs=Map2(List2([1,{info "Top" with stack=Some mark};2,info "Next"])) }
                    let pt,tab = row.tabSprites.head
                    let children = (tab :> ISprite).children.list
                    let icon,side = children |> List.pick(fun (p,s) ->
                        match s with :? IconSprite as i -> Some(p.x+i.padding,i.size.width) | _ -> None)
                    let close = children |> List.tryPick(fun (p,s) ->
                        match s with :? CloseButtonSprite as c -> Some(p.x,c.size.width) | _ -> None)
                    let button,action = children.Head
                    use bitmap = action.image.bitmap
                    let fits =
                        match close with
                        | Some(x,w) -> x>=icon+side+Dpi.scale 8 && x+w<=tab.size.width
                        | None -> width<190
                    check (fits && button.x>=0 && button.x+bitmap.Width<=icon && icon+side<=tab.size.width && bitmap.Width>=Dpi.scale 9)
                        (sprintf "Stack targets overlap at %d DPI on %A (%d): %A" dpi dock width mark)
                    check (row.tryHit(pt.add(button).add(Pt(bitmap.Width/2,bitmap.Height/2)))=Some(1,TabStack))
                        "The stack control cannot be pressed"
                    let selected = {tab with displayInfo={tab.displayInfo with selected=true}}
                    let tick,_ = (selected :> ISprite).children.list.[1]
                    check (tick.x>=button.x+bitmap.Width) "A selection mark overlapped the stack count or arrow"
                    if not tab.onlyIcon then
                        let pinned = {tab with displayInfo={tab.displayInfo with isPinned=true}}
                        let parts = (pinned :> ISprite).children.list
                        let pin,_ = List.last parts
                        let at,glyph = parts |> List.pick(fun (at,s) ->
                            match s with :? IconSprite as i -> Some(at.x+i.padding,i.size.width) | _ -> None)
                        check (at+glyph<=pin.x) "A stack count pushed the app icon under its pin"
                    if width=28 && mark=AccordionHead(12,true) then
                        let edge = Dpi.scale 1
                        let y = bitmap.Height/2
                        for x in [edge;bitmap.Width-1-edge] do
                            check (bitmap.GetPixel(x,y).A<64uy)
                                (sprintf "The two-digit count touched its outline at %d DPI" dpi)
                    if width=50 && mark=AccordionHead(12,false) then
                        let opened = {tab with displayInfo={tab.displayInfo with stack=Some(AccordionHead(12,true))}}
                        let pos,handle = (opened :> ISprite).children.head
                        use flipped = handle.image.bitmap
                        check (pos=button && flipped.Size=bitmap.Size &&
                               seq {for x in 0..bitmap.Width-1 do
                                        for y in 0..bitmap.Height-1 -> bitmap.GetPixel(x,y)<>flipped.GetPixel(x,y)}
                               |> Seq.exists id) "A two-digit icon-only stack lost the chevron on expansion"
                    let over = {row with hover=Some(1,TabStack)}
                    check (over.tryHit(pt.add(button).add(Pt(bitmap.Width/2,bitmap.Height/2)))=Some(1,TabStack) &&
                           over.tryHit(pt.add(Pt(icon+side/2,tab.size.height/2)))=Some(1,TabIcon))
                        "Hovering changed a stack target or covered its icon"
                    if width>=190 then
                        let _,hotTab = over.tabSprites.head
                        let _,hotAction = (hotTab :> ISprite).children.head
                        use hot = hotAction.image.bitmap
                        let left,right = bitmap.Width/4,bitmap.Width*3/4
                        let y = bitmap.Height/2
                        let opened = match mark with AccordionHead(_,value) | DropdownHead(_,value) -> value | _ -> false
                        let edge = (bitmap.Height-Dpi.scale 16)/2
                        for x in left..right do
                            check (row.tryHit(pt.add(button).add(Pt(x,y)))=Some(1,TabStack))
                                  (sprintf "Gap in the stack hit area at %d DPI on %A: %A" dpi dock mark)
                            for image in [bitmap;hot] do
                                if opened then
                                    check (image.GetPixel(x,edge).A>0uy && image.GetPixel(x,edge+Dpi.scale 2).A=0uy)
                                        (sprintf "An open stack lost its outline or filled on hover at %d DPI on %A: %A" dpi dock mark)
                                else
                                    check (image.GetPixel(x,y).A=255uy) "A folded capsule lost its fill"
                        if not System.Windows.Forms.SystemInformation.HighContrast then
                            let sample = if opened then edge else y-Dpi.scale 5
                            for x in [left;right] do
                                check (bitmap.GetPixel(x,sample)<>hot.GetPixel(x,sample))
                                      "Hover did not highlight the whole stack capsule"
            // The glyphs change ink when the fill disappears, but their positions stay fixed.
            for count in [4;12] do
                let render mark =
                    let row = {ts with size=Dpi.scaleSize(Sz(420,28)); appearance=Theme.dark.scaled
                                       tabs=Map2(List2([1,{info "First" with stack=Some mark};2,info "Next"]))}
                    let _,tab = row.tabSprites.head
                    let pos,action = (tab :> ISprite).children.head
                    let bitmap = action.image.bitmap
                    (pos,bitmap.Size,tab.textLocation),bitmap
                let first,folded = render (AccordionHead(count,false))
                use closed = folded
                let same mark =
                    let geometry,image = render mark
                    check (geometry=first) (sprintf "Stack capsule moved at %d DPI: %A" dpi mark)
                    image
                use expanded = same (AccordionHead(count,true))
                use down = same (DropdownHead(count,false))
                use up = same (DropdownHead(count,true))
                use different = same (DropdownHead(count+1,true))
                use otherClosed = same (AccordionHead(count+1,false))
                let changes (a:Bitmap) (b:Bitmap) =
                    [for x in 0..a.Width-1 do
                        if Seq.exists (fun y -> a.GetPixel(x,y)<>b.GetPixel(x,y)) (seq {0..a.Height-1}) then yield x]
                let digit,foldedDigit = changes up different,changes closed otherClosed
                check (not digit.IsEmpty && not foldedDigit.IsEmpty &&
                       abs(digit.Head-foldedDigit.Head)<=1 && abs(List.last digit-List.last foldedDigit)<=1)
                      (sprintf "The count vanished or moved when the stack opened at %d DPI" dpi)
                for arrow in [changes closed down;changes expanded up] do
                    check (not arrow.IsEmpty && List.last arrow<List.head digit &&
                           List.head digit-List.last arrow<=Dpi.scale 8)
                          (sprintf "The chevron vanished or drifted away from the count at %d DPI" dpi)
                if dpi=144 && count=4 then
                    let w,h = closed.Width+Dpi.scale 8,closed.Height+Dpi.scale 6
                    use sample = new Bitmap(4*w,h)
                    use g = Graphics.FromImage(sample)
                    g.Clear(Theme.dark.tabActiveBgColor)
                    [closed;expanded;down;up] |> List.iteri(fun i image ->
                        g.DrawImageUnscaled(image,i*w+(w-image.Width)/2,(h-image.Height)/2))
                    sample.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","stack-capsules.png"),ImageFormat.Png)
            // The attached edge reverses when the row moves inside the window.
            for dock,direction in List.allPairs [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight] [TabUp;TabDown] do
                let vertical = dock=TabDockLeft || dock=TabDockRight
                let row =
                    { ts with dock=dock; direction=direction
                              size=Dpi.scaleSize(if vertical then Sz(200,140) else Sz(480,28))
                              appearance={Theme.dark.scaled with tabStyle=FloatingTabs}
                              lorder=List2([1;2;3]); zorder=List2([1;2;3])
                              tabs=Map2(List2([1,{info "First" with stack=Some(AccordionHead(2,true))}
                                               2,{info "Second" with stack=Some ExpandedMember}
                                               3,info "Next app"])) }
                let a,b = row.tabBounds 1,row.tabBounds 2
                let start,finish,depth =
                    if vertical then a.Top,b.Bottom,a.Width else a.Left,b.Right,a.Height
                let atStart = if vertical then (dock=TabDockLeft) <> (direction=TabUp) else direction=TabDown
                let edge = if atStart then 0 else depth-1
                let changed (plain:Bitmap) (painted:Bitmap) along across =
                    let x,y = if vertical then a.Left+across,along else along,a.Top+across
                    plain.GetPixel(x,y)<>painted.GetPixel(x,y)
                use plain = row.sprite.render.bitmap
                use painted = row.render.bitmap
                let differs = changed plain painted
                let middle = (start+finish)/2
                let inset = if vertical then 0 else Dpi.scale 3
                let onLine p = start+inset<=p && p<finish-inset
                check ([start..finish-1] |> List.forall(fun p -> differs p edge=onLine p))
                      (sprintf "A stack line missed the window edge or broke at a seam on %A %A at %d DPI" dock direction dpi)
                check (not (differs middle (depth-1-edge) || differs start (depth/2) || differs (finish-1) (depth/2) ||
                            differs finish edge))
                      (sprintf "Stack frame survived or the line reached the next app on %A %A at %d DPI" dock direction dpi)
                if not System.Windows.Forms.SystemInformation.HighContrast then
                    // The stack line is painted after the tabs, even when no member has a colour stripe.
                    // Underline specifies its own Edge. Vivid inherits the Appearance setting.
                    for theme,id,style,marked in ["underline",1,"Side",true; "underline",1,"Off",true
                                                  "vivid-green",1,"Edge",true; "vivid-green",1,"Off",false
                                                  "vivid-green",2,"Edge",false] do
                        let palette,effects = ThemeRegistry.resolveVariant true theme |> Option.get
                        let appearance = TabPalette.composeWith (TabGeometry.fromAppearance row.appearance) palette effects
                        let tabs = row.tabs.add id {row.tabs.find id with activeIndicator=style}
                        let strip = {row with tabs=tabs;appearance=appearance}
                        use image = strip.render.bitmap
                        let r = strip.tabBounds id
                        let x,y = if vertical then r.Left+edge,r.Top+r.Height/2 else r.Left+r.Width/2,r.Top+edge
                        let background = if id=1 then palette.tabActiveBgColor else palette.tabNormalBgColor
                        let expected =
                            if marked then TextContrast.readable effects.accentColor.Value background
                            else Theme.stackAccent palette.tabNormalBgColor
                        check (image.GetPixel(x,y).ToArgb()=expected.ToArgb())
                              (sprintf "Stack edge ignored %s (%s) on %A %A at %d DPI" theme style dock direction dpi)
                let normal = {row with tabs=Map2(List2([1,info "First";2,info "Second";3,info "Next app"]))}
                use ordinary = normal.render.bitmap
                let x,y = b.Left+Dpi.scale 4,b.Top+b.Height/2
                check (painted.GetPixel(x,y)=ordinary.GetPixel(x,y)) "An expanded member has an extra background"
                let second (strip:TabStripSprite<int>) = strip.tabSprites.list |> List.find (fun (_,tab) -> tab.id=2) |> snd
                let last,hover = second row,second {row with hover=Some(2,TabBackground)}
                check (not last.showCloseButton && hover.showCloseButton && last.textSize.width>hover.textSize.width &&
                       last.textLocation=(second normal).textLocation && last.textLocation=hover.textLocation)
                      "An expanded title lost space to a hidden Close or moved on hover"
                let inactive = {row with zorder=List2([3;1;2])}
                use inactiveBase = inactive.sprite.render.bitmap
                use inactiveLine = inactive.render.bitmap
                check ([start..finish-1] |> List.forall(fun p -> changed inactiveBase inactiveLine p edge=onLine p))
                      "Switching to another app erased an explicitly opened stack's line"
                let shift = if vertical then Pt(0,a.Height/3) else Pt(a.Width/3,0)
                let moved tab (pt:Pt) = if tab=1 then pt.add shift else pt
                use moving = inactive.renderAt(moved,sortingStack=true).bitmap
                check ([start+inset..finish-inset-1] |> List.forall(fun p -> not (changed inactiveLine moving p edge)))
                      "Sorting a stack member shortened its line"
                if not vertical then
                    let y = a.Top+a.Height/2
                    let button = [a.Left..a.Left+shift.x-1] |> List.filter(fun x -> inactive.tryHit(Pt(x,y))=Some(1,TabStack))
                    check (not button.IsEmpty && button |> List.forall(fun x ->
                        moving.GetPixel(x,y).A=255uy && [y-3..y+3] |> List.forall(fun py -> moving.GetPixel(x,py)=inactiveLine.GetPixel(x,py))))
                          "The leading handle moved or left a hole while sorting a tab"
                    if not System.Windows.Forms.SystemInformation.HighContrast then
                        for style in [JoinedTabs;FloatingTabs;FolderTabs] do
                            for stack in [None;Some(AccordionHead(2,false));Some(AccordionHead(2,true))] do
                                let second = if stack=Some(AccordionHead(2,true)) then Some ExpandedMember else None
                                let colored mark color = {info "Tab" with stack=mark; tint=Some color; colorStyle="Stripe";activeIndicator="Side"}
                                let strip = {row with appearance={row.appearance with tabStyle=style}
                                                      tabs=Map2(List2([1,colored stack Color.Red;2,colored second Color.Green;3,info "Next"]))}
                                use image = strip.render.bitmap
                                if second.IsSome then
                                    use baseRow = strip.sprite.render.bitmap
                                    let first,last = strip.tabBounds 1,strip.tabBounds 2
                                    let y = if atStart then first.Top else first.Bottom-1
                                    for x in first.Left..last.Right-1 do
                                        let painted = image.GetPixel(x,y)<>baseRow.GetPixel(x,y)
                                        check (painted=(x>=first.Left+inset && x<last.Right-inset))
                                              (sprintf "Coloured stack end gap or inner seam at %A %A, %d DPI, x=%d" style direction dpi x)
                                for at,tab in strip.tabSprites.list |> List.filter(fun (_,tab) -> tab.id<>3) do
                                    let line = tab.stripeColor.Value
                                    let x = at.x+tab.size.width/2
                                    let expected = min tab.size.height (Dpi.scale 2)
                                    for i in 0..expected+1 do
                                        let y = at.y+(if atStart then i else tab.size.height-i-1)
                                        check ((image.GetPixel(x,y).ToArgb()=line.ToArgb())=(i<expected))
                                              (sprintf "Stripe thickness or tint changed at %A, %A, %A, %A, %d DPI, pixel %d" dock direction style stack dpi i)
                        let indicator first =
                            let active = {info "Marked" with stack=first;activeIndicator="Edge";tint=Some Color.Red}
                            let next = {info "Next" with stack=first |> Option.map(fun _ -> ExpandedMember)}
                            {row with appearance={row.appearance with tabStyle=JoinedTabs}
                                      tabs=Map2(List2([1,active;2,next;3,info "Other"]))}
                        let expanded = indicator (Some(AccordionHead(2,true)))
                        use marked = expanded.render.bitmap
                        use solo = (indicator None).render.bitmap
                        let rect = expanded.tabBounds 1
                        let x = rect.Left+rect.Width/2
                        use indicatorBase = {expanded with tabs=row.tabs}.sprite.render.bitmap
                        for i in 0..Dpi.scale 2-1 do
                            let attach = if atStart then rect.Top+i else rect.Bottom-1-i
                            for at in rect.Left..rect.Left+inset-1 do
                                check (marked.GetPixel(at,attach)=indicatorBase.GetPixel(at,attach))
                                      "The active indicator filled the stack's leading gap"
                            for y in [rect.Top+i;rect.Bottom-1-i] do
                                check (marked.GetPixel(x,y)=solo.GetPixel(x,y))
                                      "An expanded stack covered the active edge indicator or its opposite colour stripe"
                    let memberOf first = {info "Member" with stack=Some(if first then AccordionHead(2,true) else ExpandedMember)}
                    let across =
                        { row with size=Dpi.scaleSize(Sz(800,28)); lorder=List2([1;2;3;4;5]); zorder=List2([3;1;2;4;5])
                                   tabs=Map2(List2([1,memberOf true;2,memberOf false;3,info "Gap";4,memberOf true;5,memberOf false])) }
                    let y = (across.tabBounds 1).Top+edge
                    let changes (line:TabStripSprite<int>) =
                        use before = line.sprite.render.bitmap
                        use after = line.render.bitmap
                        [for x in 0..after.Width-1 -> before.GetPixel(x,y)<>after.GetPixel(x,y)] |> List.toArray
                    let bands = changes across
                    let gap = across.tabBounds 3
                    check (bands.[gap.Left-inset-1] && bands.[gap.Right+inset] &&
                           not (Array.exists id bands.[gap.Left-inset..gap.Right+inset-1]))
                          "The stack line ran through an unrelated window"
                    let together = {across with lorder=List2([1;2;4;5;3])}
                    let bands = changes together
                    let seam = (together.tabBounds 4).Left
                    check (bands.[seam-inset-1] && bands.[seam+inset] &&
                           not (Array.exists id bands.[seam-inset..seam+inset-1]))
                          "Two adjacent expanded stacks shared a single line"
                let folded = {row with tabs=Map2(List2([1,{info "First" with stack=Some(DropdownHead(2,false))}
                                                        2,info "Other";3,info "Next app"]))}
                use foldedPlain = folded.sprite.render.bitmap
                use foldedPainted = folded.render.bitmap
                let extra = changed foldedPlain foldedPainted
                let mid = (start+middle)/2
                check (not (extra mid 0 || extra mid (depth-1) || extra start (depth/2))) "A folded stack has a frame"
            // The folded row is the reference even for a placed row or a narrow title bar.
            for width in [403;617;815;1250] do
                for align,position,inside in [TabLeft,None,false;TabCenter,None,false;TabRight,None,false
                                              TabCenter,None,true;TabCenter,Some 0.78,true] do
                    for spacing in [0;3] do
                        let appearance = {Theme.dark.scaled with tabOverlap= -(Dpi.scale spacing)}
                        let expanded =
                            {ts with appearance=appearance;size=Dpi.scaleSize(Sz(width,28));alignment=align;position=position
                                     direction=(if inside then TabDown else TabUp)
                                     centerShift=(if inside then float (Dpi.scale 72) else 0.0)
                                     showAddButton=true;reserveAddButton=true
                                     lorder=List2([1;2;3;4;5]); zorder=List2([3;1;2;4;5])
                                     tabs=Map2(List2([1,info "Left";2,info "Before"
                                                      3,{info "First" with stack=Some(AccordionHead(2,true))}
                                                      4,{info "Second" with stack=Some ExpandedMember}
                                                      5,info "Next"]))}
                        let folded = {expanded with lorder=List2([1;2;3;5]);zorder=List2([3;1;2;5])}
                        let opened = expanded.anchorStacks()
                        let same = [1;2] |> List.forall(fun tab -> opened.tabBounds tab=folded.tabBounds tab)
                        check (same && (opened.tabBounds 3).Left=(folded.tabBounds 3).Left && opened.rowSpan=folded.rowSpan)
                              (sprintf "Expanding moved the left anchor at %d DPI, width %d, %A, %A, inside=%b, gap=%d" dpi width align position inside spacing)
                        let button = opened.buttonPlacement |> Option.map snd
                        check ((opened.tabBounds 5).Right<=opened.tabAreaWidth &&
                               button |> Option.exists(fun r -> r.Left=(opened.tabBounds 5).Right && r.Right<=opened.size.width))
                              "An anchored expansion clipped the last tab or the add button"
                        for tab in [1;2;3;4;5] do
                            let b = opened.tabBounds tab
                            let hit = opened.tryHit(Pt(b.Left+b.Width/2,b.Top+b.Height/2))
                            check (hit |> Option.exists(fun (id,_) -> id=tab)) "Expanded hit testing missed the painted tab"
            // Six additions of 579/9 can truncate to 385. The ordinary slot starts at 386.
            let ids = [1..10]
            let dense =
                {ts with appearance={Theme.dark.scaled with tabOverlap=0}; size=Dpi.scaleSize(Sz(579,28));alignment=TabCenter
                         lorder=List2(ids);zorder=List2(ids)
                         tabs=Map2(List2(ids |> List.map(fun id ->
                            let mark = if id=7 || id=8 then Some(if id=7 then AccordionHead(2,true) else ExpandedMember) else None
                            id,{info "Dense" with stack=mark})))}
            let baseIds = List2(List.except [8] ids)
            let folded = {dense with lorder=baseIds; zorder=baseIds}
            let opened = dense.anchorStacks()
            check ((opened.tabBounds 7).Left=(folded.tabBounds 7).Left &&
                   [1..6] |> List.forall(fun id -> opened.tabBounds id=folded.tabBounds id))
                  "An accordion accumulated rounding errors before the clicked tab"
            // Reserve the app's bar and keep the stack control in its old slot even at odd widths.
            for width in [597;751;907;1371;1491] do
                let info = info "Window"
                let ids = [1..8]
                let offset = Dpi.scale (width-35)
                let row =
                    {ts with appearance=Theme.dark.scaled; size=Dpi.scaleSize(Sz(width,28));alignment=TabCenter
                             lorder=List2(ids);zorder=List2(ids);blocked=[float offset,float(Dpi.scale width)]
                             tabs=Map2(List2(ids |> List.map(fun id ->
                                let mark = if id=5 || id=6 then Some(if id=5 then AccordionHead(2,true) else ExpandedMember) else None
                                id,{info with stack=mark})))}
                let baseRow = {row with lorder=List2(List.except [6] ids)}
                let opened = row.anchorStacks()
                check ([1..4] |> List.forall(fun tab -> opened.tabBounds tab=baseRow.tabBounds tab))
                      (sprintf "Opening after four tabs moved an earlier slot at %d DPI, width %d" dpi width)
                check ((opened.tabBounds 5).Left=(baseRow.tabBounds 5).Left)
                      "A fractional tab width moved the arrow by a pixel"
                if (baseRow.tabBounds 8).Right<=offset then
                    check ((opened.tabBounds 8).Right<=offset) "An expansion covered a neighbouring app bar"
            // A full row borrows any space on its right. A screen or caption boundary
            // takes the missing width from the resting layout, before hover.
            let full = {ts with size=Dpi.scaleSize(Sz(300,28)); appearance=Theme.dark.scaled; showAddButton=true}
            let w,h = full.size.width,full.size.height
            let buttonImage (strip:TabStripSprite<int>) =
                strip.sprite.children.list |> List.pick(fun (_,child) ->
                    match child with :? AddButtonSprite -> Some(child.image.bitmap) | _ -> None)
            let joined = {full with reserveAddButton=true; appearance={full.appearance with tabStyle=JoinedTabs; tabOverlap=0}}
            if not System.Windows.Forms.SystemInformation.HighContrast then
                let palette,effects = (ThemeRegistry.resolveVariant true "high-contrast-mono").Value
                let frame = effects.stroke.Value
                let clear = {info "" with closeButton="Never"}
                let outlined =
                    {ts with size=Dpi.scaleSize(Sz(480,28)); lorder=List2([1;2;3])
                             appearance={joined.appearance with tabEffects=effects; tabNormalBgColor=palette.tabNormalBgColor}
                             tabs=Map2(List2([1,clear;2,clear;3,clear]))}
                for theme in ["sticky-notes";"comic";"cassette";"stitch";"pixel";"magic-cards"] do
                    let palette,effects = ThemeRegistry.resolveVariant true theme |> Option.get
                    let profile = TabPalette.composeWith (TabGeometry.fromAppearance joined.appearance) palette effects
                    let strip =
                        {outlined with appearance={profile with tabStyle=FloatingTabs}; zorder=List2([1;2;3])
                                       showAddButton=true; reserveAddButton=true}
                    use cap = buttonImage strip
                    let last = strip.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.id=3)
                    use panel = (last :> ISprite).image.bitmap
                    let backing (image:Bitmap) = image.GetPixel(Dpi.scale 2,image.Height/2)
                    check (backing cap=backing panel) ("Add button broke the floating strip's backing for "+theme)
                    // Check the surface without the glyph. A plain end cap or an
                    // empty hover row would show only the strip colour.
                    for dock in [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight] do
                        let column = dock=TabDockLeft || dock=TabDockRight
                        let sample =
                            { strip with dock=dock; reserveAddButton=false
                                         size=if column then Dpi.scaleSize(Sz(180,240)) else strip.size }
                        let button = sample.sprite.children.list |> List.pick(fun (_,child) ->
                            match child with :? AddButtonSprite as add -> Some add | _ -> None)
                        use surface = new Bitmap(button.size.width,button.size.height)
                        use g = Graphics.FromImage(surface)
                        button.drawSurface g
                        let colors =
                            [for y in 0..surface.Height-1 do
                                let pixel = surface.GetPixel(surface.Width/2,y)
                                if pixel.A=255uy then yield pixel.ToArgb()] |> List.distinct
                        check (colors.Length>1) (sprintf "Missing %s add button frame on %A at %d DPI" theme dock dpi)
                for order in [[1;2;3];[2;1;3];[3;1;2]] do
                    let row = {outlined with zorder=List2(order)}
                    use pixels = row.render.bitmap
                    for id in [1;2] do
                        let box = row.tabBounds id
                        let x,y = box.Right,box.Top+box.Height/2
                        let ink = if order.Head=id || order.Head=id+1 then frame.activeColor else frame.inactiveColor
                        let edge,other = if order.Head=id+1 then x,x-1 else x-1,x
                        check (pixels.GetPixel(edge,y).ToArgb()=ink.Value.ToArgb() &&
                               pixels.GetPixel(other,y).ToArgb()=palette.tabNormalBgColor.ToArgb())
                              (sprintf "Joined outlines doubled or lost the active edge at %d DPI, %A, %d" dpi order id)
            let active = joined.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.isTop)
            for style in [JoinedTabs;FolderTabs;FloatingTabs] do
                let tab = {active with appearance={active.appearance with tabStyle=style}; roundLeft=true; roundRight=true}
                let image = (tab :> ISprite).image
                use pixels = image.bitmap
                for x in [-1;0;1;tab.size.width/2;tab.size.width-1;tab.size.width] do
                    for y in [0;1;tab.size.height/2;tab.size.height-1] do
                        let pt = Pt(x,y)
                        check ((tab :> ISpriteHitTest).containsPoint pt=image.containsPoint pt)
                              (sprintf "Tab hit region disagrees with painted pixels at %A, %A" style pt)
            let emojiTab = {active with displayInfo={active.displayInfo with text="*👍❤️ - Notes";activeIndicator="Off"}}
            use emojiTitle = (emojiTab :> ISprite).image.bitmap
            let longTitle = {emojiTab with displayInfo={emojiTab.displayInfo with text=String.replicate 20 "Text👩🏽‍💻"}}
            check longTitle.titleCut "A clipped title with joined emoji needs its tooltip"
            use clippedTitle = (longTitle :> ISprite).image.bitmap
            check (clippedTitle.Size=emojiTitle.Size) "A long emoji title changed the tab bounds"
            let titleRect = Rect(emojiTab.textLocation,emojiTab.textSize).Rectangle
            let titleInk = seq { for x in titleRect.Left..titleRect.Right-1 do
                                     for y in 0..emojiTitle.Height-1 do yield emojiTitle.GetPixel(x,y) }
            check (titleInk |> Seq.exists(fun c -> int c.R-int c.B>100 && int c.G>120)) "The thumbs-up in the title lost its colour"
            check (titleInk |> Seq.exists(fun c -> int c.R-int c.G>100)) "The heart in the title lost its colour"
            for dock in [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight] do
                let vertical = dock=TabDockLeft || dock=TabDockRight
                let near = dock=TabDockTop || dock=TabDockLeft
                let sample style =
                    let tab = {active with dock=dock; onlyIcon=true; size=Sz(w/2,h)
                                           displayInfo={active.displayInfo with activeIndicator=style}}
                    (tab :> ISprite).image.bitmap
                use plain = sample "Off"
                let atEdge (image:Bitmap) outer gap =
                    let offset = if outer=near then gap else (if vertical then image.Width else image.Height)-1-gap
                    let x,y = if vertical then offset,image.Height/2 else image.Width/2,offset
                    image.GetPixel(x,y)<>plain.GetPixel(x,y)
                for style in ["Edge";"Bar";"Outline"] do
                    use image = sample style
                    let innerBar = (style="Bar" || style="Edge") && dock<>TabDockBottom
                    let innerMark = innerBar || style="Outline"
                    let outerMark = not innerBar
                    let gap = if style="Bar" then Dpi.scale 2 else 0
                    if style="Bar" then
                        check (not (atEdge image (not innerBar) 0)) "The short bar touches the tab edge"
                    check (atEdge image true gap=outerMark && atEdge image false gap=innerMark)
                          (sprintf "Wrong edge for %s on %A at %d DPI" style dock dpi)
                if dock=TabDockTop then
                    use bar = sample "Bar"
                    let y = bar.Height-2-Dpi.scale 2
                    let width = [0..bar.Width-1] |> List.filter(fun x -> bar.GetPixel(x,y)<>plain.GetPixel(x,y)) |> List.length
                    check (abs(width-Dpi.scale 20)<=1) "Short bar width should follow DPI"
                use side = sample "Side"
                let changed x y = side.GetPixel(x,y)<>plain.GetPixel(x,y)
                let middle = side.Height/2
                let column = Dpi.scale 3
                let rows = [0..side.Height-1] |> List.filter(changed column)
                check (changed column middle && abs(rows.Length-Dpi.scale 16)<=2)
                      (sprintf "Side bar should be centered on the left on %A at %d DPI" dock dpi)
                check (not (changed 0 middle) && not (changed (Dpi.scale 6) middle)) "Side bar should leave an inset and clear the icon"
            // A maximized window flips the corners down, but the row is still docked at the top.
            let inside style =
                { joined with direction=TabDown; dock=TabDockTop
                              tabs=Map2(List2([1,{info "Desktop" with activeIndicator=style; colorStyle="Fill"}
                                               2,info "Local"])) }
            let position,firstTab = (inside "Edge").tabSprites.list |> List.find(fun (_,tab) -> tab.isTop)
            let mid = position.x+firstTab.size.width/2
            use baseline = (inside "Off").render.bitmap
            for style in ["Edge";"Bar"] do
                use row = (inside style).render.bitmap
                let changed y = row.GetPixel(mid,y)<>baseline.GetPixel(mid,y)
                let gap = if style="Bar" then Dpi.scale 2 else 0
                for y in position.y..position.y+gap-1 do
                    check (not (changed y)) "Maximized short bar lost its gap"
                check (changed (position.y+gap+1) && not (changed (row.Height-2))) (sprintf "Maximized %s indicator is not at the top at %d DPI" style dpi)
                if style="Edge" then
                    let solid = row.GetPixel(mid,position.y+1)
                    for y in position.y..position.y+Dpi.scale 2-1 do
                        check (row.GetPixel(mid,y)=solid && solid.A=255uy)
                              (sprintf "Active edge has a seam at row %d, %d DPI: %A vs %A" y dpi (row.GetPixel(mid,y)) solid)
                    check (not (changed (position.y+Dpi.scale 2))) "The active edge bleeds past its thickness"
            for direction in [TabUp;TabDown] do
                let folder style =
                    let strip = inside style
                    {strip with direction=direction; appearance={strip.appearance with tabStyle=FolderTabs}}
                use plain = (folder "Off").render.bitmap
                use edge = (folder "Edge").render.bitmap
                let point,tab = (folder "Edge").tabSprites.list |> List.find(fun (_,tab) -> tab.isTop)
                use outlined = (folder "Outline").render.bitmap
                let lastColumn = point.x+tab.size.width-1
                let middle = point.y+tab.size.height/2
                check (TextContrast.ratio (outlined.GetPixel(lastColumn,middle)) (plain.GetPixel(lastColumn,middle)) >= 2.0)
                      (sprintf "Folder right outline clipped beside the next tab at %d DPI (%A)" dpi direction)
                let center = point.x+tab.size.width/2
                let marked y = edge.GetPixel(center,y)<>plain.GetPixel(center,y)
                check (marked point.y=(direction=TabDown) && marked (point.y+tab.size.height-1)=(direction=TabUp))
                      (sprintf "Folder long bar missed the straight edge for %A at %d DPI" direction dpi)
            for direction in [TabUp;TabDown] do
                let render style = {inside style with direction=direction}.render.bitmap
                use outline = render "Outline"
                use plain = render "Off"
                let stroke y = outline.GetPixel(mid,y)<>plain.GetPixel(mid,y)
                check (stroke position.y && stroke (position.y+firstTab.size.height-1))
                      (sprintf "Active outline missed an edge for %A at %d DPI" direction dpi)
                let endY = if direction=TabUp then firstTab.size.height-1 else 0
                let cornerY = if direction=TabUp then 0 else firstTab.size.height-1
                for left,right in [true,false; false,true; true,true; false,false] do
                    let tab = {firstTab with direction=direction; roundLeft=left; roundRight=right
                                             displayInfo={firstTab.displayInfo with activeIndicator="Outline"}}
                    use pixels = (tab :> ISprite).image.bitmap
                    for x,rounded in [0,left; pixels.Width-1,right] do
                        let corner = pixels.GetPixel(x,cornerY)
                        check ((if rounded then corner.A=0uy else corner.A=255uy))
                              (sprintf "Wrong corner coverage at %d,%d for %A at %d DPI" x cornerY direction dpi)
                        let side = pixels.GetPixel(x,pixels.Height/2)
                        let last = pixels.GetPixel(x,endY)
                        check (side<>tab.fillColor && last=side)
                              (sprintf "Outline stops before the straight edge at %d,%d for %A at %d DPI" x endY direction dpi)
            for background in [Color.Black; Color.White] do
                let tab = {active with displayInfo={active.displayInfo with activeIndicator="Outline"; bgColor=Some background}}
                use pixels = (tab :> ISprite).image.bitmap
                let center = pixels.Width/2
                let contrast = TextContrast.ratio (pixels.GetPixel(center,0)) tab.fillColor
                let depth = Dpi.scale 2
                check (contrast>=3.0 && pixels.GetPixel(center,depth-1)=pixels.GetPixel(center,0) &&
                       pixels.GetPixel(center,depth).ToArgb()=tab.fillColor.ToArgb())
                      "The active outline must remain distinct and scale with DPI"
                let middle = {tab with roundLeft=false; roundRight=false}
                use outlined = (middle :> ISprite).image.bitmap
                for x in [0;outlined.Width-1] do
                    let side = outlined.GetPixel(x,outlined.Height/2)
                    check (side=outlined.GetPixel(center,0)) "The sides must use the same ink as the rest of the outline"
            use glyph = (GroupIconFile.load (EmojiChoice.prefix+"好")).Value
            use emoji = (GroupIconFile.load (EmojiChoice.prefix+"🚀")).Value
            use panda = (GroupIconFile.load (EmojiChoice.prefix+"🐼")).Value
            use ball = (GroupIconFile.load (EmojiChoice.prefix+"⚽")).Value
            check (GroupIconFile.isGlyph glyph && not (GroupIconFile.isGlyph emoji) &&
                   not (GroupIconFile.isGlyph panda) && not (GroupIconFile.isGlyph ball))
                  "Colour emoji and title glyphs were confused"
            for ch in ["●";"©";"®";"™";"✓";"★";"▶";"⌘";"①";"㈱"] do
                check (EmojiChoice.matches ch |> Seq.isEmpty) (sprintf "Ordinary symbol %s was treated as an emoji" ch)
            for ch in ["❤️";"☝🏻";"©️";"⭐"] do
                check (not (EmojiChoice.matches ch |> Seq.isEmpty) && EmojiChoice.valid ch) (sprintf "Valid emoji %s was rejected" ch)
            let catalogEntries = (EmojiCatalog.current()).names.Value.Result.Keys |> Seq.toArray
            check (catalogEntries.Length>3000 && Array.forall EmojiChoice.valid catalogEntries) "An EmojiCatalog entry failed EmojiChoice.valid"
            do
                use darkModeGlyph = Bemo.Win32.Forms.EmojiBitmap.RenderGrid([|"好"|],1,32,Color.White)
                let brightest =
                    [for y in 0..darkModeGlyph.Height-1 do for x in 0..darkModeGlyph.Width-1 do yield darkModeGlyph.GetPixel(x,y)]
                    |> List.filter(fun p -> p.A>128uy)
                check (not brightest.IsEmpty && brightest |> List.forall(fun p -> p.R>200uy && p.G>200uy && p.B>200uy))
                      "RenderGrid with white ink did not render light pixels for dark mode"
            let iconPixels icon background =
                let tab = {active with displayInfo={active.displayInfo with icon=icon; bgColor=Some background}}
                let sprite = (tab :> ISprite).children.list |> List.pick(fun (_,child) ->
                    match child with :? IconSprite as icon -> Some icon | _ -> None)
                (sprite :> ISprite).image.bitmap
            for background in [Color.Black;Color.White] do
                use pixels = iconPixels glyph background
                let ink = [for y in 0..pixels.Height-1 do for x in 0..pixels.Width-1 do yield pixels.GetPixel(x,y)] |> List.maxBy(fun pixel -> pixel.A)
                check (ink.A>0uy && TextContrast.ratio ink background>=4.5) "Text icon disappeared on a custom tab background"
            do
                let mark (color:Color) =
                    use image = new Bitmap(32,32)
                    use brush = new SolidBrush(color)
                    using (Graphics.FromImage image) (fun g -> g.FillRectangle(brush,5,5,22,22))
                    image.SetPixel(4,4,Color.FromArgb(15,70,0,0))
                    GroupIconFile.websitePicture image
                use black = mark (Color.FromArgb(23,21,21))
                use white = mark Color.White
                use green = mark Color.LimeGreen
                use tile = new Bitmap(32,32)
                using (Graphics.FromImage tile) (fun g -> g.Clear Color.Black)
                use solid = GroupIconFile.websitePicture tile
                using (Graphics.FromImage tile) (fun g -> g.FillRectangle(Brushes.White,0,0,16,16))
                for y in 24..31 do for x in 0..31 do tile.SetPixel(x,y,Color.Transparent)
                use shaded = GroupIconFile.websitePicture tile
                check (GroupIconFile.isGlyph black && GroupIconFile.isGlyph white &&
                       not (List.exists GroupIconFile.isGlyph [green;solid;shaded])) "Website contrast should only change transparent single-ink logos"
                for background in [Color.FromArgb(40,40,43);Color.White;Color.FromArgb(114,114,114)] do
                    for icon in [black;white] do
                        use pixels = iconPixels icon background
                        use menu = GroupIconFile.menuBitmapOn (Dpi.scale 16) icon "logo.png" background
                        for bitmap in [pixels;menu] do
                            let center = bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2)
                            check (center.A>240uy && bitmap.GetPixel(0,0).A<16uy &&
                                   (System.Windows.Forms.SystemInformation.HighContrast || TextContrast.ratio center background>=TextContrast.minimum))
                                  "A website logo lost contrast or transparency"
                use red = mark Color.Red
                use blue = mark Color.Blue
                let prepared,alternate = GroupIconFile.prepareVariants (mark (Color.FromArgb(23,21,21))) None
                TabIconImage.attach prepared blue TabIconLayout.CustomMain alternate
                try
                    for background,expected in [Color.White,Color.Black;Color.Black,Color.White;Color.White,Color.Black] do
                        let selected = TabIconImage.onBackground prepared background
                        check (obj.ReferenceEquals(selected,if background=Color.Black then alternate.Value else prepared) &&
                               (GroupIconFile.glyphColor selected background Color.Red).IsEmpty)
                              "The cached website icon was replaced or recoloured during painting"
                        use pixels = iconPixels prepared background
                        check (pixels.GetPixel(pixels.Width/2,pixels.Height/2).ToArgb()=expected.ToArgb() &&
                               pixels.GetPixel(0,0).A=0uy && pixels.GetPixel(pixels.Width*4/5,pixels.Height*4/5).B>220uy)
                              "Cached website ink lost the silhouette or badge"
                finally TabIconImage.dispose prepared
                let unchanged,other = GroupIconFile.prepareVariants green None
                check (obj.ReferenceEquals(unchanged,green) && other.IsNone) "A coloured website image acquired generated variants"
                TabIconImage.attach red blue TabIconLayout.CustomMain (Some green)
                for background,isDark in [Color.Black,true; Color.White,false] do
                    use pixels = iconPixels red background
                    let middle = pixels.GetPixel(pixels.Width/2,pixels.Height/2)
                    let badge = pixels.GetPixel(pixels.Width*4/5,pixels.Height*4/5)
                    check ((if isDark then middle.G>150uy else middle.R>220uy) && badge.B>220uy)
                          "Changing the tab fill did not switch the website icon while preserving its app badge"
            let floatingIcon indicator =
                let tab = {active with appearance={active.appearance with tabStyle=FloatingTabs}
                                       displayInfo={active.displayInfo with activeIndicator=indicator}}
                (tab :> ISprite).image.bitmap
            use noMark = floatingIcon "Off"
            use outlined = floatingIcon "Outline"
            let center = noMark.Width/2
            let changed y = noMark.GetPixel(center,y)<>outlined.GetPixel(center,y)
            check (not (changed 0) && ([1..noMark.Height/2] |> List.exists changed))
                  "The outline should follow the floating tab inside the slot"
            for pinned in [false;true] do
                let tab = {active with displayInfo={active.displayInfo with activeIndicator="Side";isPinned=pinned}}
                let hovered = {tab with hover=Some TabBackground}
                let plain = {hovered with displayInfo={hovered.displayInfo with activeIndicator="Off"}}
                check (hovered.showCloseButton=plain.showCloseButton && tab.textSize=plain.textSize)
                      "The side bar should not occupy the close button or title"
                use marked = (hovered :> ISprite).image.bitmap
                use normal = (plain :> ISprite).image.bitmap
                check (marked.GetPixel(Dpi.scale 3,h/2)<>normal.GetPixel(Dpi.scale 3,h/2))
                      "The side bar disappeared on hover"
            let floating = {full with appearance={full.appearance with tabStyle=FloatingTabs}; hover=Some(1,TabNew)}
            let add = floating.sprite.children.list |> List.pick(fun (_,child) ->
                match child with :? AddButtonSprite as add -> Some add | _ -> None)
            let paintedBounds (bitmap:Bitmap) matches =
                let pixels =
                    [ for y in 0..bitmap.Height-1 do
                          for x in 0..bitmap.Width-1 do
                              if matches (bitmap.GetPixel(x,y)) then yield x,y ]
                let xs,ys = List.unzip pixels
                Rectangle.FromLTRB(List.min xs,List.min ys,List.max xs+1,List.max ys+1)
            let bare = {add with drawSurface=ignore}
            use glyph = (({bare with hover=false} :> ISprite).image).bitmap
            use hot = (bare :> ISprite).image.bitmap
            use pressed = (({bare with captured=true} :> ISprite).image).bitmap
            let ink = paintedBounds glyph (fun pixel -> pixel.A>1uy)
            check (ink.Width=ink.Height) "The add glyph was flattened"
            let sample (image:Bitmap) = image.GetPixel(ink.Left+1,ink.Top+1).A
            check (sample glyph=0uy && sample hot=34uy && sample pressed=60uy &&
                   paintedBounds hot (fun pixel -> pixel.A=255uy)=ink)
                  "The plus must gain the close button's hover and press backgrounds without moving the strokes"
            let photoAdd = {add with drawSurface=ignore;photoBacking=Color.FromArgb(176,Color.Black);foreground=Color.White}
            use backed = (photoAdd :> ISprite).image.bitmap
            use outlined = ({photoAdd with inColumn=true} :> ISprite).image.bitmap
            check (sample outlined=0uy && outlined.GetPixel(ink.Left-1,ink.Top+ink.Height/2).A>0uy)
                  "The vertical photo plus should outline the strokes without a square backing"
            let face = paintedBounds backed (fun pixel -> pixel.A>100uy)
            let plus = paintedBounds backed (fun pixel -> pixel.A=255uy)
            let pad = ink.Left-face.Left
            check (plus=ink && pad>0 && face=Rectangle.Inflate(ink,pad,pad))
                  (sprintf "Photo plus not centred at %d DPI: %A in %A" dpi plus face)
            for x in 0..ink.Width-1 do
                for y in 0..ink.Height-1 do
                    check (glyph.GetPixel(ink.X+x,ink.Y+y)=glyph.GetPixel(ink.X+y,ink.Y+x))
                          "The two add glyph strokes have different weights"
            // A row of tabs sits flat on the edge row of the window it is against and covers its
            // border line: the strip's last row above a window, the first row under one, the second
            // row over a title bar, the last row over a lower edge.
            for dock,direction,first,last in [TabDockTop,TabUp,1,h-1; TabDockTop,TabDown,1,h-2; TabDockBottom,TabDown,0,h-2; TabDockBottom,TabUp,1,h-1] do
                let row = {full with dock=dock; direction=direction; showAddButton=false}
                use image = row.render.bitmap
                let tab = row.tabBounds 1
                let covered = [ for y in 0..image.Height-1 do if image.GetPixel(tab.X+tab.Width/2,y).A>=250uy then yield y ]
                check (covered=[first..last]) (sprintf "A %A row drawn %A covered the strip rows %A, not %d to %d" dock direction covered first last)
            // Over a window's lower edge a row stands on an edge that goes on, the taskbar or the
            // desktop: its shadow's sides run on to the row's last row. Beside a junction with a
            // window they fade into it.
            check (TabShadow.flushOn TabDockBottom TabUp &&
                   not ([TabDockTop,TabUp; TabDockTop,TabDown; TabDockBottom,TabDown; TabDockLeft,TabDown; TabDockRight,TabUp]
                        |> List.exists(fun (dock,direction) -> TabShadow.flushOn dock direction)))
                  "Only a row over a window's lower edge should run its shadow on to the edge"
            let lowerRow = {full with dock=TabDockBottom; direction=TabUp; showAddButton=false}
            use lowerImage = lowerRow.render.bitmap
            let lowerMask = TabShadow.silhouette lowerImage
            let reach = max 3 (Dpi.scale 15)
            let lastRow = lowerImage.Height-1
            let edge = [0..lowerImage.Width-1] |> List.find(fun x -> lowerMask.[lastRow*lowerImage.Width+x]>0uy)
            // The shadow beside the row's left end, at the row's last and middle rows.
            let sides flush =
                use shadow = TabShadow.Renderer().Render(lowerImage.Width,lowerImage.Height,lowerMask,reach,TabUp,flush=flush)
                int(shadow.GetPixel(reach+edge-3,reach+lastRow).A),int(shadow.GetPixel(reach+edge-3,reach+lastRow/2).A)
            let flushLast,flushMid = sides true
            let fadedLast,fadedMid = sides false
            check (flushMid>0 && flushLast*10>=flushMid*9) "The sides of a shadow standing on an edge fade out before reaching it"
            check (fadedMid>0 && fadedLast*2<fadedMid) "The sides of a shadow beside a window junction no longer fade into it"
            for style in [JoinedTabs;FolderTabs;FloatingTabs] do
                for hover,capture in [Some(2,TabBackground),None;Some(1,TabNew),None;None,Some(1,TabNew)] do
                    let shown = {full with appearance={full.appearance with tabStyle=style}; hover=hover; captured=capture}
                    use onHover = buttonImage shown
                    use always = buttonImage {shown with reserveAddButton=true}
                    if hover=Some(1,TabNew) || capture.IsSome then
                        use idle = buttonImage {shown with hover=None; captured=None}
                        let changed x y = idle.GetPixel(x,y)<>onHover.GetPixel(x,y)
                        check (changed (ink.Left+1) (ink.Top+1) && not (changed 0 (idle.Height/2)) &&
                               not (changed (idle.Width/2) 0))
                              (sprintf "Missing or oversized plus button background in %A" style)
                    check (onHover.Size=always.Size &&
                           (seq { for x in 0..always.Width-1 do for y in 0..always.Height-1 -> x,y }
                            |> Seq.forall(fun (x,y) -> onHover.GetPixel(x,y)=always.GetPixel(x,y))))
                          (sprintf "Hover and Always drew different add buttons in %A" style)
            let neighbour = joined.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.id=2)
            use divider = (({neighbour with roundLeft=false; showLeftSeparator=true} :> ISprite).image).bitmap
            use button = buttonImage joined
            let mid = button.Height/2
            check (button.GetPixel(0,mid)<>button.GetPixel(1,mid) &&
                   ([1..button.Height-2] |> List.forall(fun y -> button.GetPixel(0,y)=divider.GetPixel(0,y))))
                  "The permanent add button did not use the same short divider as a plain tab"
            use raised = buttonImage {joined with zorder=List2([2;1])}
            check (raised.GetPixel(0,mid)=raised.GetPixel(1,mid)) "A divider remained beside a raised tab"
            let wideWidth = Dpi.scale 1200
            for always,hover in [false,false;true,false;false,true] do
                for extra in [0;Dpi.scale 80] do
                    let room = if hover then Some(Rectangle(0,0,wideWidth+extra,h)) else None
                    let left = {full with size=Sz(wideWidth,h); alignment=TabLeft; reserveAddButton=always
                                          showAddButton=always; buttonScreen=room}
                    let right = {left with alignment=TabRight}
                    let shown = {right with showAddButton=always || hover}
                    let edge = match shown.buttonPlacement with Some(_,r) -> r.Right | None -> (shown.tabBounds 2).Right
                    check ((left.tabBounds 1).Left=Dpi.scale 8 && wideWidth-edge=Dpi.scale 8 &&
                           (shown.tabBounds 2)=(right.tabBounds 2) && shown.buttonPlacement.IsSome=(always || hover))
                          "Aligned rows should keep equal scaled margins without shifting on hover"
            for alignment in [TabLeft;TabCenter;TabRight] do
                let row = {full with alignment=alignment; reserveAddButton=true}
                let _,button = row.buttonPlacement.Value
                check (button.Left=(row.tabBounds 2).Right && button.Right<=w && row.renderBounds.Size=row.size.Size)
                      "The permanent button did not fit beside the final horizontal tab"
            for extra in [Dpi.scale 40;Dpi.scale 7;0] do
                let room = Rectangle(0,0,w+extra,h+Dpi.scale 40)
                let row = {full with buttonScreen=Some room; windowRight=Some(w+Dpi.scale 4)}
                let edge,button = row.buttonPlacement.Value
                check (room.Contains button && (row.lorder.list |> List.forall(fun id -> not(button.IntersectsWith(row.tabBounds id)))))
                      "The floating button covered a tab or fell off the screen"
                let centre = Pt(button.X+button.Width/2,button.Y+button.Height/2)
                use pixels = row.render.bitmap
                let frame = row.renderBounds
                check (pixels.Size=frame.Size && pixels.GetPixel(centre.x-frame.X,centre.y-frame.Y).A>0uy &&
                       row.tryHit centre=Some(1,TabNew)) "The outboard button was clipped or could not receive a click"
                use cap = buttonImage row
                let x,y = cap.Width-1,cap.Height-1
                let resting = {row with showAddButton=false}
                check (edge=System.Windows.Forms.DockStyle.Right && button.Left=(row.tabBounds 2).Right &&
                       row.renderBounds.Height=h && (row.lorder.list |> List.forall(fun id -> row.tabBounds id=resting.tabBounds id)))
                      "A horizontal hover button moved the tabs or wrapped below the title bar"
                check (button.Right=min room.Right (w+button.Width)) "The row did not use the available space to its right"
                if button.Right>row.windowRight.Value then
                    check (cap.GetPixel(x,0).A=0uy && cap.GetPixel(x,y).A=0uy &&
                           cap.GetPixel(0,0).A=255uy && cap.GetPixel(0,y).A=255uy)
                          "The exposed button did not round its free end or keep its joined edge solid"
                use supported = buttonImage {row with windowRight=Some button.Right}
                check (supported.GetPixel(x,y).A=255uy) "The button rounded its lower corner while still on the window"
            for dock,direction in [for dock in [TabDockLeft;TabDockRight] do for direction in [TabUp;TabDown] do yield dock,direction] do
                let column = { ts with dock=dock; direction=direction; size=Dpi.scaleSize(Sz(220,300)); appearance=Theme.dark.scaled }
                let first = column.tabLocation 1
                let second = column.tabLocation 2
                let natural = {column with reserveAddButton=true; showAddButton=true; size=Sz(column.size.width,column.columnContentHeight+column.rowStep)}
                let resting = {column with size=Sz(column.size.width,column.columnContentHeight)}
                let viewport = Rectangle(Point.Empty,resting.size.Size)
                for above in [false;true] do
                    let room = Rectangle(0,(if above then -column.rowStep else 0),viewport.Width,viewport.Height+column.rowStep)
                    let shown = {resting with showAddButton=true; buttonScreen=Some room}
                    let edge,button = shown.buttonPlacement.Value
                    check (edge=System.Windows.Forms.DockStyle.Fill && button.Width=viewport.Width && shown.renderBounds=room &&
                           shown.tabBounds 2=resting.tabBounds 2 && shown.scrollMaximum=resting.scrollMaximum)
                          "The vertical hover row changed the tab layout or did not extend the full column"
                    use pixels = shown.render.bitmap
                    use highlighted = ({shown with hover=Some(1,TabNew)}).render.bitmap
                    let sample = Point(button.Width/4,button.Top-room.Top+button.Height/2)
                    check (highlighted.GetPixel(sample.X,sample.Y)<>pixels.GetPixel(sample.X,sample.Y)) "The floating vertical add row lost its hover highlight"
                    let outerX = if (dock=TabDockRight) <> (direction=TabUp) then 0 else pixels.Width-1
                    let attachedX = pixels.Width-1-outerX
                    let seam = if above then -room.Top else viewport.Height
                    check (pixels.GetPixel(outerX,0).A=0uy && pixels.GetPixel(outerX,pixels.Height-1).A=0uy &&
                           pixels.GetPixel(attachedX,0).A=255uy && pixels.GetPixel(attachedX,pixels.Height-1).A=255uy)
                          "The hover row lost the column's rounded outer corners or its flush attached edge"
                    for x in [outerX;attachedX] do
                        for y in seam-2..seam+2 do
                            check (pixels.GetPixel(x,y).A=255uy) "The old column corner left a notch at the hover row"
                        check (shown.tryHit(Pt(x,button.Top+button.Height/2))=Some(1,TabNew))
                              "The full-width hover row did not receive clicks at its edges"
                for hovered in [false;true] do
                    let tab = natural.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.id=2)
                    use expected = (({tab with onlyIcon=true; hover=(if hovered then Some TabBackground else None)} :> ISprite).image).bitmap
                    use actual = buttonImage {natural with hover=(if hovered then Some(1,TabNew) else None)}
                    for x in 0..actual.Width/3 do
                        for y in 0..actual.Height-1 do
                            check (expected.GetPixel(x,y)=actual.GetPixel(x,y)) "The add row's fill or hover inset differed from a vertical tab"
                for pressed in [false;true] do
                    let action = Some(1,TabNew)
                    use row = buttonImage {natural with hover=action; captured=(if pressed then action else None)}
                    let offset = Dpi.scale 4
                    let x,y = row.Width/2,row.Height/2
                    check (row.GetPixel(x-offset,y-offset)=row.GetPixel(x-3*offset,y-offset) &&
                           row.GetPixel(x,y)<>row.GetPixel(x-offset,y-offset))
                          "A vertical add row should highlight only once and keep its plus visible"
                let short = {natural with size=Sz(natural.size.width,natural.size.height-natural.rowStep)}
                for bar in [natural;short;{short with scrollOffset=short.scrollMaximum}] do
                    let _,button = bar.buttonPlacement.Value
                    check (button.Width=(bar.tabBounds 2).Width && button.Height=bar.rowHeight &&
                           button.Top=bar.tabAreaHeight && button.Bottom<=bar.size.height &&
                           bar.tryHit(Pt(button.Right-2,button.Top+button.Height/2))=Some(1,TabNew))
                          "The permanent button did not occupy a clickable row below the tabs"
                let scrolled = {short with scrollOffset=short.scrollMaximum}
                check (natural.scrollMaximum=0 && (scrolled.tabBounds 2).Bottom<=scrolled.tabAreaHeight &&
                       scrolled.buttonPlacement=short.buttonPlacement && short.scrollTrack.bottom<=short.tabAreaHeight)
                      "Scrolling a short column hid its final tab or moved its permanent button"
                check (first.x=second.x && second.y>first.y) "Vertical tabs did not stack in rows"
                check (column.tryHit(second.add(Pt(Dpi.scale 12,Dpi.scale 16))) |> Option.exists(fun (id,_) -> id=2)) "Vertical hit testing selected a neighbouring row"
                let sprite = snd (column.tabSprites.list |> List.find(fun (_,tab) -> tab.id=1))
                let closeLocation,closeSprite = (sprite :> ISprite).children.list |> List.find(fun (_,child) -> match child with :? CloseButtonSprite -> true | _ -> false)
                use closeImage = closeSprite.image.bitmap
                let close = first.add(closeLocation).add(Pt(closeImage.Width/2,closeImage.Height/2))
                check (column.tryHit close=Some(1,TabClose)) "Vertical close button does not match its drawn position"
                check (({ column with slide=Some(1,column.rowStep) }).movedTab=Some(1,1)) "Vertical dragging still uses horizontal geometry"
                // A tab dragged along the strip is drawn over the others, held up as a pressed one,
                // though another is the one chosen: not chosen as it was pressed in a group behind, or
                // carried into another strip, it went under the tabs it passed.
                for strip in [column;{ ts with size=Dpi.scaleSize(Sz(520,28)); appearance=Theme.dark.scaled }] do
                    let buttons = {strip with showAddButton=true}
                    let parts = buttons.sprite.children.list |> List.choose(fun (pt,child) ->
                        match child with
                        | :? AddButtonSprite as button ->
                            Some(buttons.tryHit(pt.add(Pt(button.size.width/2,button.size.height/2))))
                        | _ -> None)
                    check (parts=[Some(1,TabNew)]) "The single add button did not target the front tab"
                    check (buttons.layout=strip.layout && buttons.scrollMaximum=strip.scrollMaximum &&
                           (strip.lorder.list |> List.forall(fun id -> buttons.tabBounds id=strip.tabBounds id)))
                          "The add button changed tab alignment, size or scrolling"
                    let last = buttons.tabBounds 2
                    let pt,button = buttons.sprite.children.list |> List.pick(fun (pt,child) ->
                        match child with :? AddButtonSprite as button -> Some(pt,button) | _ -> None)
                    check ((if strip.isVertical then pt.y=last.Bottom else pt.x=last.Right)) "The add button left a gap after the last tab"
                    use joined = buttons.render.bitmap
                    let crossing =
                        if strip.isVertical then
                            let x = pt.x+button.size.width/2
                            [for y in pt.y-2..pt.y+button.size.height/2 -> Pt(x,y)]
                        else
                            [for y in [pt.y+1;pt.y+button.size.height/2;pt.y+button.size.height-2] do
                                for x in pt.x-2..pt.x+button.size.width/2 -> Pt(x,y)]
                    for pixel in crossing do
                        check (joined.GetPixel(pixel.x,pixel.y).A>0uy && (buttons.tryHit pixel).IsSome)
                              "The pointer crossed a transparent or inactive pixel on its way to the add button"
                    let tabsDrawn (s:TabStripSprite<int>) =
                        s.sprite.children.list |> List.choose(fun (_,sprite) -> match sprite with :? TabSprite<int> as tab -> Some tab | _ -> None)
                    let dragged = { strip with slide=Some(2,(if strip.isVertical then strip.rowStep/2 else 40)) }
                    match tabsDrawn dragged with
                    | top::_ -> check (top.id=2 && top.captured.IsSome) (sprintf "A dragged tab behind the one chosen was drawn under it (%A)" strip.dock)
                    | [] -> failwith "No tabs drawn"
                check ((column.tryHit(Pt(-1,second.y))).IsNone) "An off-column tab received pointer input"
                use image = column.render.bitmap
                check (image.Width=Dpi.scale 220 && image.Height=Dpi.scale 300) "Vertical rendering ignored the viewport size"
                let roundLeft = (dock=TabDockRight) <> (direction=TabUp)
                let contentX = if roundLeft then 0 else image.Width-1
                let edgeX = if roundLeft then image.Width-1 else 0
                check (image.GetPixel(contentX,0).A=0uy && image.GetPixel(contentX,image.Height-1).A=0uy)
                      "Vertical column did not round the corners away from its attached window edge"
                check (image.GetPixel(edgeX,0).A>0uy && image.GetPixel(edgeX,image.Height-1).A>0uy)
                      "Vertical column rounded the corners next to its attached window edge"
                check ([0..image.Height-1] |> List.forall(fun y -> image.GetPixel(edgeX,y).A=255uy))
                      "Vertical column lets the application bleed through its attached edge"
                check (image.GetPixel(image.Width/2,image.Height/2).A=255uy) "Column background no longer covers the underlying scrollbar"
                for y in [0;image.Height-1] do
                    let edge = image.GetPixel(image.Width/2,y)
                    let background = column.appearance.tabNormalBgColor
                    check (edge.R=background.R && edge.G=background.G && edge.B=background.B)
                          "Vertical column still draws an outer border"
                if dpi=96 then
                    let preview = {column with size=Sz(220,76)}
                    use rounded = preview.render.bitmap
                    let renderer = TabShadow.Renderer()
                    use shadow = renderer.Render(rounded.Width,rounded.Height,TabShadow.silhouette rounded,15,TabUp)
                    use canvas = new Bitmap(280,120)
                    use graphics = Graphics.FromImage(canvas)
                    graphics.Clear(Color.FromArgb(45,45,45))
                    graphics.DrawImageUnscaled(shadow,15,10)
                    graphics.DrawImageUnscaled(rounded,30,25)
                    canvas.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "vertical-rounded-%A-%A.png" dock direction),Imaging.ImageFormat.Png)
                use collapsed = column.renderCollapsed.bitmap
                check (collapsed.Width=Dpi.scale 4 && collapsed.Height=image.Height) "Vertical auto-hide changed height instead of width"
                let collapsedContentX = if roundLeft then 0 else collapsed.Width-1
                let collapsedEdgeX = if roundLeft then collapsed.Width-1 else 0
                for y in [0;collapsed.Height-1] do
                    check (collapsed.GetPixel(collapsedContentX,y).A=0uy) "Collapsed vertical tabs have square content-side corners"
                    check (collapsed.GetPixel(collapsedEdgeX,y).A>0uy) "Collapsed vertical tabs rounded their attached edge"
                check (collapsed.GetPixel(collapsed.Width/2,collapsed.Height/2).A=255uy) "Collapsed vertical tabs lost their solid hover target"
                let overflow = { column with size=Dpi.scaleSize(Sz(220,40)) }
                check overflow.scrollThumb.IsSome "An overflowing column has no scrollbar"
                let thumb = overflow.scrollThumb.Value
                check (thumb.x+thumb.width<=overflow.size.width) "Scrollbar escaped the column at high DPI"
                if not System.Windows.Forms.SystemInformation.HighContrast then
                    use thin = overflow.render.bitmap
                    use wide = { overflow with scrollExpansion=1.0f }.render.bitmap
                    let different = seq { for y in 0..thin.Height-1 do for x in max 0 (thin.Width-Dpi.scale 14)..thin.Width-1 do yield thin.GetPixel(x,y)<>wide.GetPixel(x,y) } |> Seq.exists id
                    check different "Hovering did not widen the vertical tab scrollbar"
                let bottom = { overflow with scrollOffset=overflow.scrollMaximum }
                check (bottom.scrollThumb.Value.bottom=bottom.scrollTrack.bottom) "Scrollbar thumb cannot reach the last row"
                check (column.scrollThumb.IsNone) "A short column shows an unnecessary scrollbar"
                let icons = { column with onlyIcons=true; size=Dpi.scaleSize(Sz(48,300)) }
                check ((snd icons.tabSprites.head).onlyIcon) "The vertical icon rail still shows titles"
    finally Dpi.set originalVerticalDpi
    // A pinned tab keeps its title and width, shows a pin for a close button, and keeps its place.
    let pinnedRow = { ts with tabs=Map2(List2([1,{info "Pinned" with isPinned=true}; 2,info "Two"; 3,info "Three"]))
                              lorder=List2([1;2;3]); zorder=List2([1;2;3]) }
    let spriteOf (row:TabStripSprite<int>) id = snd (row.tabSprites.list |> List.find(fun (_,tab) -> tab.id=id))
    let pinnedSprite = spriteOf pinnedRow 1
    let has kind (tab:TabSprite<int>) = (tab :> ISprite).children.list |> List.exists(fun (_,child) -> kind child)
    let isClose (child:ISprite) = child :? CloseButtonSprite
    let isPin (child:ISprite) = child :? PinMarkSprite
    check (not pinnedSprite.onlyIcon && pinnedSprite.size.width=(spriteOf pinnedRow 2).size.width) "Pinning changed how the tab shows its icon and title"
    check (not (has isClose pinnedSprite) && not (has isClose { pinnedSprite with hover=Some TabBackground })) "A pinned tab showed a close button"
    check (has isPin pinnedSprite && not (has isPin (spriteOf pinnedRow 2))) "The pin was missing, or shown on a tab not pinned"
    check (not (has isPin (spriteOf { pinnedRow with onlyIcons=true } 1))) "A pin crowded a tab that shows its icon only"
    check (({ pinnedRow with slide=Some(3,0) }).movedTab=Some(3,1)) "A tab dragged before a pinned one went among the pinned tabs"
    check (({ pinnedRow with slide=Some(1,pinnedRow.size.width) }).movedTab=Some(1,0)) "A pinned tab dragged right left the pinned tabs"
    let ids = [1..30]
    let many = { ts with lorder=List2(ids); zorder=List2(List.rev ids)
                         tabs=Map2(List2(ids |> List.map(fun id -> id,{info (string id) with isPinned=id<=2}))) }
    for dock in [TabDockTop;TabDockRight] do
        for slide in [Some(1,300);Some(30,0);Some(5,172);None] do
            let row = { many with dock=dock; slide=slide }
            let sprites = row.tabSprites.list
            check (List.map (fun (_,tab:TabSprite<int>) -> tab.id) sprites=row.zorder.list) "Layout changed the painting order"
            for point,tab in sprites do
                check (row.tabBounds tab.id=Rectangle(point.Point,tab.size.Size))
                      "Sliding tab and its hit target disagree"
    for appearance in [Theme.light;Theme.dark] do
        for icons in [false;true] do
            let badges = { ts with appearance=appearance;onlyIcons=icons;tabs=Map2(List2([1,{info "One" with numberBadge=Some "1"};2,{info "Ten" with numberBadge=Some "LA"}])) }
            let drawn = badges.sprite.children.list |> List.collect(fun (_,tab) -> tab.children.list) |> List.choose(fun (_,child) -> match child with :? NumberBadgeSprite as badge -> Some badge | _ -> None)
            check (drawn.Length=1 && drawn.Head.label="LA") "Active tab hint was shown or inactive letter hint was missing"
            check (drawn.Head.size.width < 2*drawn.Head.size.height) "Two-letter hint still reserves two full squares"
            use hint = ((drawn.Head :> ISprite).image).bitmap
            let ink = [| for y in 0..hint.Height-1 do
                             for x in 0..hint.Width-1 do
                                 let pixel = hint.GetPixel(x,y)
                                 if pixel.A>200uy && abs(int pixel.R-int drawn.Head.foreground.R)<100 then yield x,y |]
            let centred length coords = abs (Array.min coords + Array.max coords - (length-1)) <= 2
            check (ink.Length>0 && centred hint.Width (Array.map fst ink) && centred hint.Height (Array.map snd ink))
                  "Visible hint letters were off-centre"
            for y in [0;hint.Height-1] do
                let alpha x = int (hint.GetPixel(x,y).A)
                check (alpha 0 < 128 && abs (alpha 0-alpha (hint.Width-1)) < 20)
                      "The hint's left and right corners have different coverage"
            let children = (spriteOf badges 2 :> ISprite).children.list
            let badgePoint = children |> List.pick(fun (pt,s) -> match s with :? NumberBadgeSprite -> Some pt | _ -> None)
            let iconBounds (tab:TabSprite<int>) =
                (tab :> ISprite).children.list |> List.pick(fun (pt,s) -> match s with :? IconSprite as icon -> Some(pt.add(Pt(icon.padding,icon.padding)),icon.size) | _ -> None)
            let hinted = spriteOf badges 2
            let plain = { hinted with displayInfo={hinted.displayInfo with numberBadge=None} }
            let iconPoint,iconSize = iconBounds hinted
            check (abs (2*(badgePoint.y-iconPoint.y)+drawn.Head.size.height-iconSize.height)<=1) "Floating hint missed the icon's vertical centre"
            check (badgePoint.x < iconPoint.x && iconBounds hinted = iconBounds plain &&
                   hinted.textLocation = plain.textLocation && hinted.textSize = plain.textSize)
                  "Floating hint shifted the tab contents or missed the left side of the icon"
    for appearance in [Theme.light;Theme.dark] do
        for style in [JoinedTabs;FolderTabs;FloatingTabs] do
            let plain = { ts with appearance={appearance with tabStyle=style} }
            let active = plain.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.isTop)
            let inactive = plain.tabSprites.list |> List.map snd |> List.find(fun tab -> not tab.isTop)
            check (active.textColor=appearance.tabTextColor) "Active title lost its full text colour"
            check (inactive.textColor<>active.textColor &&
                   TextContrast.ratio inactive.textColor inactive.fillColor<TextContrast.ratio active.textColor inactive.fillColor &&
                   TextContrast.ratio inactive.textColor inactive.fillColor>=TextContrast.minimum)
                  "Inactive title was not quieter and readable on every tab style"
            for highlighted in [{inactive with hover=Some TabBackground};{inactive with captured=Some TabBackground}] do
                check (highlighted.textColor=appearance.tabTextColor) "Hover or capture did not restore full title colour"
            for colorStyle in ["Stripe";"Fill"] do
                let tinted = { ts with appearance={appearance with tabStyle=style}; tabs=Map2(List2([1,{info "One" with tint=Some Color.Blue;colorStyle=colorStyle};2,{info "Two" with tint=Some Color.Blue;colorStyle=colorStyle}])) }
                let tabs = tinted.sprite.children.list |> List.choose(fun (_,child) -> match child with :? TabSprite<int> as tab -> Some tab | _ -> None)
                let active,inactive = tabs |> List.find(fun t -> t.isTop),tabs |> List.find(fun t -> not t.isTop)
                check (not inactive.isRaised) "Tint raised an inactive tab"
                if colorStyle="Fill" then
                    // The active tab in its colour exactly as chosen, the others darker shades of it
                    // with less colour. Colours pushed lighter or darker for the text came out muddy.
                    let text = appearance.tabTextColor
                    let hovered = {inactive with hover=Some TabBackground}
                    check (active.fillColor=Color.Blue) "A fill changed the colour of the active tab"
                    check (inactive.fillColor=Theme.inactiveTabShade Color.Blue) "An inactive filled tab is not a darker, quieter shade of its colour"
                    check (hovered.fillColor=Theme.hoveredTabShade Color.Blue) "Hovering a filled tab gives no feedback"
                    // Raised, the active tab sits on the colour's own bar, as its neighbours are,
                    // so a coloured strip does not break to the plain bar round it.
                    if style<>JoinedTabs then
                        check (active.barColor=inactive.fillColor) "A raised filled tab sits on the plain bar"
                        check (inactive.separatorColor<>appearance.tabBorderColor) "The plain bar's separator cuts a coloured bar"
                        use image = (active :> ISprite).render.bitmap
                        let corner = image.GetPixel(0,image.Height/2)
                        check (corner.ToArgb()=inactive.fillColor.ToArgb()) (sprintf "A raised filled tab's slot is %A, not its colour's bar" corner)
                        // Four tabs, the third in front, as the screenshot of a coloured strip had them.
                        let strip = { tinted with size=Sz(760,tinted.size.height)
                                                  lorder=List2([1;2;3;4]); zorder=List2([3;1;2;4])
                                                  tabs=Map2(List2([ for index in 1..4 -> index,{info (sprintf "Tab %d" index) with tint=Some Color.Blue;colorStyle="Fill"} ])) }
                        use whole = strip.sprite.render.bitmap
                        whole.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "filled-strip-%A.png" style))
                    check (TextContrast.luminance inactive.fillColor<TextContrast.luminance hovered.fillColor &&
                           TextContrast.luminance hovered.fillColor<TextContrast.luminance active.fillColor) "The active filled tab is not the brightest"
                    // The text gives way instead, chosen for the colour whatever the text setting says:
                    // white where it reads better, as on every palette colour, otherwise dark.
                    let own = if TextContrast.ratio Color.White Color.Blue>=TextContrast.ratio Theme.light.tabTextColor Color.Blue then Color.White else Theme.light.tabTextColor
                    check (active.textColor=TextContrast.readable own Color.Blue && hovered.textColor=active.textColor)
                          "The active or hovered filled tab does not take the text that reads on its colour"
                    // Tabs behind grey theirs a little, still readable; light or dark never flips.
                    let darker (tab:TabSprite<int>) = TextContrast.luminance tab.textColor < TextContrast.luminance tab.fillColor
                    check ((own<>Color.White || inactive.textColor=Theme.inactiveFillText) && inactive.textColor<>active.textColor && darker inactive=darker active &&
                           TextContrast.ratio inactive.textColor inactive.fillColor>=TextContrast.minimum)
                          "Text behind the active filled tab does not grey, flipped, or became hard to read"
                    // Grey text reads on neither a light nor a deep colour: the colour stays, the text goes.
                    let greyAppearance = {appearance with tabStyle=style; tabTextColor=Color.FromRGB(0x929292)}
                    let grey = { tinted with appearance=greyAppearance; tabs=Map2(List2([1,{info "One" with tint=Some Color.Orange;colorStyle="Fill"};2,{info "Two" with tint=Some Color.Orange;colorStyle="Fill"}])) }
                    let greyActive = grey.sprite.children.list |> List.pick(fun (_,child) -> match child with :? TabSprite<int> as tab when tab.isTop -> Some tab | _ -> None)
                    check (greyActive.fillColor=Color.Orange && TextContrast.ratio greyActive.textColor Color.Orange>=TextContrast.minimum)
                          "Unreadable text changed the tab's colour instead of its own"
                else
                    check (active.fillColor<>inactive.fillColor) "Tint hid the active tab"
                    check (inactive.fillColor=appearance.tabNormalBgColor) "A stripe mixed its color into the tab"
                for tab in tabs do check (TextContrast.ratio tab.textColor tab.fillColor>=4.5) "Tint made text unreadable"
                let flash = {inactive with displayInfo={inactive.displayInfo with bgColor=Some Color.Orange}}
                check (flash.fillColor=Color.Orange) "Tint overrode attention"
    // The anchored edge carries the stripe, opposite the rounded side, inside or outside.
    for dpi in [96;144] do
        let previousDpi = Dpi.value()
        Dpi.set dpi
        use scope = {new IDisposable with member _.Dispose() = Dpi.set previousDpi}
        for dock in [TabDockLeft;TabDockRight] do
            for direction in [TabUp;TabDown] do
                let column = {ts with dock=dock;direction=direction;appearance=Theme.dark.scaled;size=Dpi.scaleSize(Sz(220,160))
                                      tabs=Map2(List2([1,{info "One" with tint=Some Color.Red;colorStyle="Stripe"};2,{info "Two" with tint=Some Color.Red;colorStyle="Stripe"}]))}
                let tab = column.tabSprites.list |> List.map snd |> List.find(fun tab -> tab.isTop)
                // On the dark bar a stripe takes the light shade of its colour: deep red as a thin
                // line all but vanished there.
                let mark = Theme.lightTabShade Color.Red
                check (TextContrast.ratio mark tab.fillColor>=3.0 && TextContrast.ratio mark tab.fillColor>TextContrast.ratio Color.Red tab.fillColor)
                      "A stripe on the dark bar is no easier to see than its deep colour"
                use image = (tab :> ISprite).render.bitmap
                let inset = Dpi.scale 2 + Dpi.scale 3/2
                let opensLeft = (dock=TabDockRight) <> (direction=TabUp)
                let x = if opensLeft then image.Width-Dpi.scale 2-Dpi.scale 3+Dpi.scale 3/2 else inset
                let opposite = if opensLeft then inset else image.Width-inset-1
                if not System.Windows.Forms.SystemInformation.HighContrast then
                    check (image.GetPixel(x,image.Height/2).ToArgb()=mark.ToArgb()) "Vertical stripe is not on the anchored edge for its expansion direction"
                    check (image.GetPixel(opposite,image.Height/2).ToArgb()<>mark.ToArgb()) "Vertical stripe also appears on the rounded edge"
                    check (image.GetPixel(x,Dpi.scale 3).ToArgb()<>mark.ToArgb() &&
                           image.GetPixel(x,image.Height-Dpi.scale 3-1).ToArgb()<>mark.ToArgb()) "Vertical color mark is not shortened and centered"
                    use collapsed = column.renderCollapsed.bitmap
                    let location = column.tabLocation tab.id
                    check (collapsed.GetPixel(1,location.y+tab.size.height/2).ToArgb()=mark.ToArgb()) "Collapsed vertical strip lost its color mark"
                // Filled with one colour, floating tabs in a column stand on that colour's bar, as in
                // a row: the plain bar's grey between and round them broke it into pieces.
                let filled tint = {info "Tab" with tint=Some tint;colorStyle="Fill"}
                let coloured = {column with tabs=Map2(List2([1,filled Color.Blue;2,filled Color.Blue]))}
                if not System.Windows.Forms.SystemInformation.HighContrast then
                    use image = coloured.render.bitmap
                    image.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "filled-column-%A-%A-%d.png" dock direction dpi))
                    let shade = Theme.inactiveTabShade Color.Blue
                    check (image.GetPixel(image.Width/2,image.Height-Dpi.scale 4).ToArgb()=shade.ToArgb())
                          "A column of tabs filled with one colour stands on the plain bar"
                    // Tabs of different colours: each row's band in its tab's own bar colour, so two
                    // of one colour join across the gap between them and the colour changes only
                    // where the tabs do; the plain bar below the last.
                    let mixed = {column with size=Dpi.scaleSize(Sz(220,300)); lorder=List2([1;2;3;4]); zorder=List2([1;2;3;4])
                                             tabs=Map2(List2([1,filled Color.Blue;2,filled Color.Blue;3,info "Plain";4,filled Color.Red]))}
                    use mixedImage = mixed.render.bitmap
                    mixedImage.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "mixed-column-%A-%A-%d.png" dock direction dpi))
                    let plain = Theme.dark.scaled.tabNormalBgColor.ToArgb()
                    let at y = mixedImage.GetPixel(mixedImage.Width/2,y).ToArgb()
                    let below (id:int) = (mixed.tabLocation id).y+mixed.rowHeight
                    check (at (mixedImage.Height-Dpi.scale 4)=plain) "A column of tabs in different colours lost the plain bar below them"
                    check (at (below 1)=shade.ToArgb()) "Two tabs of one colour do not join across the gap between them"
                    check (at (below 2)=shade.ToArgb() && at ((mixed.tabLocation 3).y-1)=plain) "A coloured tab's band does not end halfway to a plain tab"
                    check (at ((mixed.tabLocation 4).y-1)=(Theme.inactiveTabShade Color.Red).ToArgb()) "A tab of another colour does not stand on its own band"
                    // At the column's ends the first and last bands take its padding too.
                    let gap = mixed.rowStep-mixed.rowHeight
                    check (at 1=shade.ToArgb()) "The plain bar shows above the first coloured tab"
                    check (at (below 4+gap-1)=(Theme.inactiveTabShade Color.Red).ToArgb()) "The plain bar shows below the last coloured tab"
                    let moving = { mixed with slide=Some(4,(mixed.tabLocation 2).y) }
                    use bands = moving.sprite.image.bitmap
                    let rowColour id = bands.GetPixel(bands.Width/2,(moving.tabLocation id).y+moving.rowHeight/2).ToArgb()
                    check (rowColour 4=(Theme.inactiveTabShade Color.Red).ToArgb() && rowColour 2=shade.ToArgb())
                          "A sliding tab left its colour behind or covered a neighbour's band"
                let inactive = column.tabSprites.list |> List.map snd |> List.find(fun tab -> not tab.isTop)
                let inactive = {inactive with hover=None;captured=None}
                if not System.Windows.Forms.SystemInformation.HighContrast then
                    use quiet = (inactive :> ISprite).render.bitmap
                    let quietX = x
                    let color = quiet.GetPixel(quietX,quiet.Height/2)
                    check (color.ToArgb()=(Theme.blend 0.5 mark inactive.fillColor).ToArgb()) "Inactive stripe is not faint"
                    let hovered = {inactive with hover=Some TabBackground}
                    use highlighted = (hovered :> ISprite).render.bitmap
                    check (highlighted.GetPixel(quietX,highlighted.Height/2).R>color.R &&
                           highlighted.GetPixel(quietX,highlighted.Height/2).ToArgb()<>mark.ToArgb())
                          "Hovered stripe does not stay between the inactive and active colors"
                    check (highlighted.GetPixel(quietX,highlighted.Height/2).ToArgb()=(Theme.blend 0.85 mark hovered.fillColor).ToArgb())
                          "Hovered stripe is not close to the active color"
                if dpi=96 && direction=TabUp then
                    use preview = column.render.bitmap
                    preview.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "vertical-stripe-%A.png" dock),ImageFormat.Png)
                let flash = {tab with displayInfo={tab.displayInfo with bgColor=Some Color.Orange}}
                use flashing = (flash :> ISprite).render.bitmap
                check (flashing.GetPixel(x,flashing.Height/2).ToArgb()<>mark.ToArgb()) "Vertical stripe overrode an attention color"
    check (Theme.tabTint true (Some Color.Red)=None) "High contrast retained tint"
    let tabImage = ts.render
    // GDI already sizes points at the system DPI: tab text matches the menu font there and
    // grows only in proportion on a monitor with another scale.
    do
        let before = Dpi.value()
        try
            for dpi,factor in [Dpi.system(),1.0f; Dpi.system()*2,2.0f] do
                Dpi.set dpi
                use font = TabMetrics.font 0 FontStyle.Regular
                check (abs(font.SizeInPoints-SystemFonts.MenuFont.SizeInPoints*factor)<0.01f)
                      (sprintf "Tab font is %.2fpt at %d DPI with the system at %d DPI" font.SizeInPoints dpi (Dpi.system()))
        finally Dpi.set before
    // Short tabs shrink their contents to fit instead of clipping them.
    for h in [12;18;26] do
        use font = TabMetrics.font h FontStyle.Regular
        check (font.Height <= max h (SystemFonts.MenuFont.Height)) (sprintf "Text line does not fit a %dpx tab" h)
        let info text : TabDisplayInfo = { tint=None; colorStyle="Stripe"; selected=false; stack=None; pinnedStack=false; numberBadge=None; bgColor=None; text=text; icon=SystemIcons.Application; textFont=font; textBrush=Brushes.Black; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail=None; isPinned=false; activeIndicator="Off"; closeButton="ActiveAndHover" }
        let strip = { ts with appearance={ appearance with tabHeight=h }; size=Sz(420,h+1)
                              tabs=Map2(List2([1,info "Active tab"; 2,info "Another window"])) }
        for _,tab in strip.sprite.children.list do
            for location,child in tab.children.list do
                // An edged icon's image takes in the room for its edge round the icon itself.
                let size,pad = match child with :? IconSprite as icon -> icon.size,icon.padding | :? CloseButtonSprite as close -> close.size,0 | _ -> Sz(0,0),0
                check (location.y+pad >= 0 && location.y+pad+size.height <= h) (sprintf "Icon or close button overflows a %dpx tab" h)
    // A logo the colour of its tab, such as an orange browser on red, stays clear behind a dark
    // edge; a stripe leaves the bar as it was, so its icons need none.
    do
        let rims style =
            let info : TabDisplayInfo = { tint=Some Color.Red; colorStyle=style; selected=false; stack=None; pinnedStack=false; numberBadge=None; bgColor=None; text="Tab"; icon=SystemIcons.Application; textFont=SystemFonts.MenuFont; textBrush=Brushes.White; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail=None; isPinned=false; activeIndicator="Off"; closeButton="ActiveAndHover" }
            let strip = { ts with size=Sz(420,28); tabs=Map2(List2([1,info; 2,info])) }
            strip.sprite.children.list |> List.collect(fun (_,tab) ->
                tab.children.list |> List.choose(fun (_,child) -> match child with :? IconSprite as icon -> Some icon.rim | _ -> None))
        check (rims "Fill" |> List.forall id) "An icon on a filled tab has no dark edge"
        check (rims "Stripe" |> List.forall not) "An icon on a striped tab has a dark edge"
        use logo = new Bitmap(16,16,PixelFormat.Format32bppArgb)
        using (Graphics.FromImage logo) (fun g -> g.FillRectangle(Brushes.Red,4,4,8,8))
        IconRim.add logo 16
        let edge,corner,inside,away = logo.GetPixel(3,8),logo.GetPixel(3,3),logo.GetPixel(8,8),logo.GetPixel(0,0)
        check (edge.A>110uy && edge.A<170uy && edge.R<30uy && edge.G<30uy) (sprintf "The icon's edge is not a soft dark one: %A" edge)
        check (corner.A>0uy && corner.A<edge.A) (sprintf "The edge's corners are square: %A" corner)
        check (inside.ToArgb()=Color.Red.ToArgb()) (sprintf "The edge changed the icon: %A" inside)
        check (away.A=0uy) "The edge spread away from the icon"
        // An icon that fills its square, as a folder does from side to side, is edged on every
        // side: its image leaves room for the edge and sits that much further out.
        use square = new Bitmap(16,16,PixelFormat.Format32bppArgb)
        using (Graphics.FromImage square) (fun g -> g.Clear(Color.Gold))
        let handle = square.GetHicon()
        try
            use icon = Icon.FromHandle(handle)
            let sprite : IconSprite = { glyphColor=Color.Empty; icon=icon; size=Sz(16,16); opacity=1.0f; rim=true }
            use edged = (sprite :> ISprite).image.bitmap
            let pad = sprite.padding
            check (pad>0 && edged.Width=16+2*pad) "An edged icon has no room for its edge"
            for x,y in [pad-1,8+pad;pad+16,8+pad;8+pad,pad-1;8+pad,pad+16] do
                check (edged.GetPixel(x,y).A>100uy) (sprintf "An icon filling its square lost its edge at %d,%d" x y)
            check (edged.GetPixel(pad+8,pad+8).ToArgb()=Color.Gold.ToArgb()) "The edged icon moved within its image"
        finally WinUserApi.DestroyIcon(handle) |> ignore
    // Icons only: the icon is centred; a smaller close button shows beside it on the pointed-at
    // tab only, and not at all when the tab is too narrow for both.
    do
        let parts (strip:TabStripSprite<int>) =
            strip.sprite.children.list |> List.map(fun (_,tab) ->
                let tab = tab :?> TabSprite<int>
                let find kind = (tab :> ISprite).children.list |> List.tryPick(fun (location,child:ISprite) -> kind location child)
                let icon = find (fun location child -> match child with :? IconSprite as icon -> Some(location.add(Pt(icon.padding,icon.padding)),icon.size) | _ -> None)
                let close = find (fun location child -> match child with :? CloseButtonSprite as close -> Some(location,close.size) | _ -> None)
                tab.id,tab.size,icon.Value,close)
        // As TabStrip sizes icon-only tabs.
        let icons = { ts with onlyIcons=true; appearance={ appearance with tabMaxWidth=Dpi.scale 50 } }
        for _,size,(location,icon),close in parts icons do
            check (abs (location.x+icon.width/2-size.width/2) <= 1) "An icon-only tab does not centre its icon"
            check close.IsNone "An icon-only tab shows a close button without the pointer"
        let pointed = parts { icons with hover=Some(2,TabBackground) }
        for id,size,(icon,iconSize),close in pointed do
            match close with
            | Some(location,closeSize) ->
                check (id=2) "An icon-only tab the pointer is not on shows a close button"
                check (location.x >= icon.x+iconSize.width && location.x+closeSize.width <= size.width) "The close button overlaps the centred icon"
                check (closeSize.width < iconSize.width) "The icon-only close button is not smaller than the icon"
            | None -> check (id<>2) "The pointed-at icon-only tab shows no close button"
        let narrow = parts { icons with appearance={ appearance with tabMaxWidth=Dpi.scale 30 }; hover=Some(2,TabBackground) }
        check (narrow |> List.forall(fun (_,_,_,close) -> close.IsNone)) "A tab too narrow for icon and button shows a close button"
        // Show close buttons: on the active tab only, a hovered tab has none to click by mistake;
        // never, no tab has one and the title takes its room.
        let withClose mode (strip:TabStripSprite<int>) = { strip with tabs=Map2(strip.tabs.items.map(fun (id,info) -> id,{ info with closeButton=mode })) }
        let titled = { ts with size=Sz(420,28); tabs=Map2(List2([1,info "Active tab"; 2,info "Another window"])) }
        let closes (strip:TabStripSprite<int>) =
            strip.sprite.children.list |> List.map(fun (_,tab) ->
                let tab = tab :?> TabSprite<int>
                tab.id,tab.isTop,(tab :> ISprite).children.list |> List.exists(fun (_,child) -> child :? CloseButtonSprite))
        for id,isTop,shown in closes (withClose "Active" { titled with hover=Some(2,TabBackground) }) do
            check (shown=isTop) (sprintf "With close buttons on the active tab only, tab %d (active %b) showed one: %b" id isTop shown)
        let hoveredId = 2
        check (closes (withClose "ActiveAndHover" { titled with hover=Some(hoveredId,TabBackground) }) |> List.exists(fun (id,isTop,shown) -> id=hoveredId && not isTop && shown))
              "The hovered tab lost its close button in the default mode"
        let never = withClose "Never" { titled with hover=Some(hoveredId,TabBackground) }
        check (closes never |> List.forall(fun (_,_,shown) -> not shown)) "A tab showed a close button set to never"
        let titleWidth (strip:TabStripSprite<int>) = strip.sprite.children.list |> List.map(fun (_,tab) -> (tab :?> TabSprite<int>).textSize.width) |> List.max
        check (titleWidth never > titleWidth (withClose "ActiveAndHover" titled)) "With no close buttons the titles did not take their room"
    // Many tabs: titles give way to icons, tabs stop at a clickable width and the first stays in view.
    do
        let strip count = { ts with alignment=TabCenter; size=Sz(420,28)
                                    tabs=Map2(List2([for i in 1..count -> i,info "Window"]))
                                    lorder=List2([1..count]); zorder=List2([1..count]) }
        let tabs (s:TabStripSprite<int>) = s.sprite.children.list |> List.map(fun (location,tab) -> location,(tab :?> TabSprite<int>))
        check (not (strip 3).isCompact && (tabs (strip 3)) |> List.forall(fun (_,tab) -> not tab.onlyIcon)) "Three tabs lost their titles"
        check ((strip 6).isCompact && (tabs (strip 6)) |> List.forall(fun (_,tab) -> tab.onlyIcon)) "Tabs too narrow for a title kept it"
        let crowded = tabs (strip 40)
        let minimum = TabMetrics.iconSide 26 + 2*TabMetrics.scaled 26 6
        check (crowded |> List.forall(fun (_,tab) -> tab.size.width >= minimum)) "Crowded tabs shrank below a clickable width"
        check (crowded |> List.forall(fun (location,_) -> location.x >= 0)) "Crowded centred tabs pushed the first tab out of view"
        let held = { strip 3 with held=Some(100.0,60.0) }
        let first = tabs held |> List.find(fun (_,tab) -> tab.id=1)
        check ((fst first).x=60 && (snd first).size.width=100) "A held layout moved the tabs after a close"
        let overflowing = { strip 5 with held=Some(100.0,60.0) }
        check ((tabs overflowing) |> List.forall(fun (_,tab) -> tab.size.width<100)) "A held layout that no longer fits was kept"
        // Inside the title bar centred tabs centre on the window, not the narrower strip; once
        // they fill the row they keep the caption buttons' room free on both sides.
        let span (s:TabStripSprite<int>) =
            let all = tabs s
            all |> List.map(fun (location,_) -> location.x) |> List.min,
            all |> List.map(fun (location,tab) -> location.x+tab.size.width) |> List.max
        let wide count = { strip count with size=Sz(800,28) }
        for l,r in [0,560;240,800] do
            let first,last = span { wide 2 with visibleSpan=Some(l,r) }
            check (abs(first+last-l-r)<=1) "Clipped tabs missed the visible midpoint"
        let crowded = { wide 6 with visibleSpan=Some(0,480); buttonScreen=Some(Rectangle(0,0,480,28)); showAddButton=true }
        check (crowded.buttonPlacement |> Option.exists(fun (_,r) -> r.Right<=480)) "The hover button fell off the exposed row"
        check (span { wide 2 with visibleSpan=Some(0,480);position=Some 0.6 } = span { wide 2 with position=Some 0.6 })
              "Clipping overrode a manually positioned row"
        let left,right = span { wide 2 with centerShift=40.0 }
        let plainLeft,plainRight = span (wide 2)
        check (left-plainLeft=40 && right-plainRight=40) "Centred tabs in the title bar did not centre on the window"
        let crowdedLeft,crowdedRight = span { wide 6 with centerShift=40.0 }
        check (crowdedRight = 800) "Centred tabs ran into the caption buttons or left the row unfilled"
        check (crowdedLeft = 80) "Centred tabs that fill the row are not symmetric about the window"
        // An app's own bar over the middle of the row, such as a remote desktop's connection bar:
        // centred tabs move to the nearest clear side of it and stay put for a bar elsewhere.
        let barLeft,barRight = span { wide 1 with blocked=[(300.0,500.0)] }
        check (barRight<=300 || barLeft>=500) (sprintf "A centred tab stayed under the app's bar: %d-%d" barLeft barRight)
        check (span { wide 1 with blocked=[(0.0,100.0)] } = span (wide 1)) "A tab moved for a bar that did not cover it"
        check (span { wide 2 with blocked=[(300.0,500.0)] } = (plainLeft,plainRight)) "Tabs too wide for either side of a bar left their alignment"
        let bottomAdd = { wide 1 with dock=TabDockBottom; direction=TabUp; alignment=TabLeft; showAddButton=true }
        let _,addRect = bottomAdd.buttonPlacement.Value
        check ({ bottomAdd with blocked=[float addRect.Left, float addRect.Right] }.buttonPlacement = None)
              "A bottom row put its add button over an app's own bar"
    // Folder and floating styles: the inactive tabs are the bar, the active tab a shape raised on it.
    // Three 140px tabs, the middle one active, each 27px tall from y=1.
    do
        let strip style = { ts with appearance={ appearance with tabStyle=style }
                                    tabs=Map2(List2([1,info "Window"; 2,info "Window"; 3,info "Window"]))
                                    lorder=List2([1;2;3]); zorder=List2([2;1;3]) }
        // Tabs a fraction of a pixel wide, up and down: every column from the first tab to the last
        // is covered, or the window behind shows through as a dark line beside the active tab.
        for direction in [TabUp;TabDown] do
            for style in [JoinedTabs;FloatingTabs;FolderTabs] do
                let uneven = { strip style with size=Sz(637,28); direction=direction
                                                appearance={ appearance with tabStyle=style; tabMaxWidth=400 } }
                use bitmap = uneven.render.bitmap
                let spans = uneven.tabSprites.list |> List.map(fun (location,tab) -> location.x,location.x+tab.size.width)
                let left,right = spans |> List.map fst |> List.min,spans |> List.map snd |> List.max
                check (right-left>=636 && [left..right-1] |> List.forall(fun x -> bitmap.GetPixel(x,14).A=255uy))
                    (sprintf "A column between %A tabs facing %A is left uncovered" style direction)
        // The active floating tab sits in the middle of the strip, as much bar above it as below,
        // with no half-covered row at its edges, along either horizontal edge and facing either way.
        let heights =
            [ for dock in [TabDockTop;TabDockBottom] do
                for direction in [TabUp;TabDown] ->
                let floating = { strip FloatingTabs with size=Sz(420,28); dock=dock; direction=direction }
                use bitmap = floating.render.bitmap
                let location,tab = floating.tabSprites.list |> List.find(fun (_,tab) -> tab.id=2)
                let fill = appearance.tabActiveBgColor.ToArgb()
                let column x = [ for y in 0..bitmap.Height-1 -> bitmap.GetPixel(x,y) ]
                let isFill (pixel:Color) = pixel.ToArgb()=fill
                let isBar (pixel:Color) = pixel.A=0uy || pixel.ToArgb()=appearance.tabNormalBgColor.ToArgb()
                // A column clear of the icon, title and close button: only the raised tab and the bar.
                let x =
                    [location.x+tab.size.width/2..location.x+tab.size.width-1]
                    |> List.tryFind(fun x -> column x |> List.forall(fun pixel -> isFill pixel || isBar pixel) && column x |> List.exists isFill)
                match x with
                | None -> failwithf "No plain column in the active floating tab on %A facing %A" dock direction
                | Some x ->
                    let pixels = column x
                    let above = pixels |> List.takeWhile isBar |> List.length
                    let below = pixels |> List.rev |> List.takeWhile isBar |> List.length
                    check (above=below) (sprintf "The floating tab on %A facing %A is off the middle: %d rows above, %d below" dock direction above below)
                    // No more bar above and below the shape than a third of the gap at its sides, so
                    // the icon and title have room in it.
                    let shape = bitmap.Height-above-below
                    let most = (Dpi.scale 6+1)/3
                    check (shape >= tab.size.height-1-2*most)
                        (sprintf "The floating tab on %A facing %A leaves more than %dpx of bar above and below: %d of %d rows" dock direction most shape tab.size.height)
                    shape ]
        check (List.distinct heights |> List.length=1) (sprintf "The floating tab is not the same height across edges and directions: %A" heights)
        // A raised folder tab's edge over the bar is crisp, as much bar showing along either edge and
        // facing either way, and at an end of the strip as much bar beside it at the left end as at the right.
        let isBar (pixel:Color) = pixel.A=0uy || pixel.ToArgb()=appearance.tabNormalBgColor.ToArgb()
        let isFill (pixel:Color) = pixel.ToArgb()=appearance.tabActiveBgColor.ToArgb()
        let showing =
            [ for dock in [TabDockTop;TabDockBottom] do
                for direction in [TabUp;TabDown] ->
                let folders = { strip FolderTabs with size=Sz(420,28); dock=dock; direction=direction }
                use bitmap = folders.render.bitmap
                let location,tab = folders.tabSprites.list |> List.find(fun (_,tab) -> tab.id=2)
                let column x = [ for y in 0..bitmap.Height-1 -> bitmap.GetPixel(x,y) ]
                let plain x = column x |> List.forall(fun pixel -> isFill pixel || isBar pixel) && column x |> List.exists isFill
                match [location.x+tab.size.width/2..location.x+tab.size.width-1] |> List.tryFind plain with
                | None -> failwithf "The raised folder tab on %A facing %A has a half-covered edge" dock direction
                | Some x ->
                    let pixels = column x
                    if direction=TabUp then pixels |> List.takeWhile isBar |> List.length
                    else pixels |> List.rev |> List.takeWhile isBar |> List.length ]
        check (List.distinct showing |> List.length=1) (sprintf "A folder tab shows a different amount of bar across edges and directions: %A" showing)
        let beside front =
            let folders = { strip FolderTabs with size=Sz(420,28); zorder=List2(front :: ([1;2;3] |> List.filter((<>) front))) }
            use bitmap = folders.render.bitmap
            let location,tab = folders.tabSprites.list |> List.find(fun (_,tab) -> tab.id=front)
            let row = [ for x in location.x..location.x+tab.size.width-1 -> bitmap.GetPixel(x,bitmap.Height-4) ]
            check (row |> List.forall(fun pixel -> isFill pixel || isBar pixel)) (sprintf "Folder tab %d at an end of the strip has a half-covered side" front)
            if front=1 then row |> List.takeWhile isBar |> List.length else row |> List.rev |> List.takeWhile isBar |> List.length
        check (beside 1=beside 3) (sprintf "Folder tabs at the two ends of the strip show different bar beside them: %d and %d" (beside 1) (beside 3))
        let folder = strip FolderTabs
        check (match folder.tryHit(Pt(138,26)) with Some(1,_) -> true | _ -> false) "A folder tab's foot takes the pointer from the tab beneath it"
        // Spaced tabs stand apart: each is rounded at both ends and no hairline divides them.
        let plain = { strip JoinedTabs with zorder=List2([1;2;3]) }
        let joined = plain.tabSprites.list |> List.map(fun (_,tab) -> tab.showLeftSeparator,tab.roundLeft,tab.roundRight)
        // Tab 1 is active, so only the hairline between the two plain tabs shows.
        check (joined = [false,true,false;false,false,false;true,false,true]) (sprintf "Joined tabs are divided or rounded wrongly: %A" joined)
        // A tab slid along the row, as one dragged in from another strip is, added last: its ends
        // follow where it is going, not its place in the order.
        let slid = { plain with slide=Some(3,0) }
        let ends id = slid.tabSprites.list |> List.find(fun (_,tab) -> tab.id=id) |> fun (_,tab) -> tab.roundLeft,tab.roundRight
        check (slid.movedTab=Some(3,0) && ends 3=(true,false) && ends 1=(false,false) && ends 2=(false,true))
            (sprintf "A tab slid to the front kept the ends of its place in the order: %A" [for id in [1;2;3] -> id,ends id])
        let spaced = { plain with appearance={ plain.appearance with tabOverlap= -4 } }
        check (spaced.tabSprites.list |> List.forall(fun (_,tab) -> not tab.showLeftSeparator && tab.roundLeft && tab.roundRight))
            "Spaced tabs keep the divider or square corners"
    let originalDpi = Dpi.value()
    try
        for dpi in [96;144;192] do
            Dpi.set dpi
            let close : ISprite =
                { CloseButtonSprite.hover=false; captured=false; material=None; foreColor=Color.Black; rim=None; size=Dpi.scaleSize(Sz(16,16)) } :> ISprite
            let extent = Dpi.scale 16
            use closePixels = close.image.bitmap
            check (closePixels.GetPixel(1,1).A=0uy) "Close hit-test test point is not transparent"
            for x,y in [1,1;extent-2,1;1,extent-2;extent-2,extent-2;extent/2,extent/2] do
                check (not (close.hit(Pt(x,y))).isEmpty) "Transparent area of close button cannot be clicked"
            for x,y in [-1,0;0,-1;extent,0;0,extent] do
                check ((close.hit(Pt(x,y))).isEmpty) "Close button captures neighboring pixels"
            for direction in [TabUp;TabDown] do
                let strip = { ts with appearance=appearance.scaled; size=Dpi.scaleSize(Sz(420,28)); direction=direction }
                use bar = strip.renderCollapsed.bitmap
                check (bar.Height=Dpi.scale 4 && bar.Width=strip.size.width) "Minimal bar does not scale with DPI"
                let expectedOffset = if direction=TabUp then strip.size.height-bar.Height else 0
                check (strip.collapsedOffset=expectedOffset) "Minimal bar is not at the window edge"
                check (bar.GetPixel(Dpi.scale 80,bar.Height/2).A=255uy) "Minimal bar lacks a solid hover target"
                let sameColor (a:Color) (b:Color) = a.ToArgb()=b.ToArgb()
                let pixel (bar:Bitmap) x = bar.GetPixel(x,bar.Height/2)
                let segment (strip:TabStripSprite<int>) id =
                    strip.sprite.children.list |> List.pick(fun (location,sprite) ->
                        let tab = sprite :?> TabSprite<int>
                        if tab.id=id then Some(location.x,tab.size.width) else None)
                let three = { strip with tabs=Map2(List2([1,info "One";2,info "Two";3,info "Three"])); lorder=List2([2;1;3]); zorder=List2([1;2;3]) }
                // A tab calling for attention shows its flashing colour in the bar as well.
                let flashing = { three with tabs=Map2(List2([1,info "One";2,{ info "Two" with bgColor=Some appearance.tabFlashBgColor };3,info "Three"])) }
                use flashingBar = flashing.renderCollapsed.bitmap
                let x,width = segment flashing 2
                check (sameColor (pixel flashingBar (x+width/2)) appearance.tabFlashBgColor) "A flashing tab does not show in the minimal bar"
                check ((strip.tryHit(Pt(Dpi.scale 80,strip.collapsedOffset+bar.Height/2))).IsSome) "Minimal bar cannot reveal its tabs"
                let tabLocation,tabSprite = strip.sprite.children.list |> List.find(fun (_,sprite) -> sprite.children.list |> List.exists(fun (_,child) -> child :? CloseButtonSprite))
                let closeLocation,_ = tabSprite.children.list |> List.find(fun (_,child) -> child :? CloseButtonSprite)
                let point = tabLocation.add(closeLocation).add(Pt(1,1))
                check (strip.tryHit(point) |> Option.exists(fun (_,part) -> part=TabClose)) "Strip does not route the full close-button region to close"
    finally Dpi.set originalDpi
    use tabBitmap = tabImage.bitmap
    printfn "Rendering checks passed."

    // Real HWNDs outside the desktop: ownership, flags, move/hide/restore and cleanup.
    let os = OS()
    let mutable helper : TabShadowWindow option = None
    let handler (msg:Win32Message) =
        let result = msg.def()
        if msg.msg = WindowMessages.WM_WINDOWPOSCHANGED then
            helper |> Option.iter (fun shadow -> shadow.sync())
        result
    let owner = os.createWindow handler WindowsStyles.WS_POPUP WindowsExtendedStyles.WS_EX_LAYERED
    try
        let foreground = os.foreground.hwnd
        let ownerWindow = os.windowFromHwnd(owner.hwnd)
        let layer = new TabShadowWindow(os, owner.hwnd)
        helper <- Some layer
        try
            ownerWindow.update(tabImage, Pt(-10000,-10000), 255uy)
            layer.update(tabImage, 255uy, TabUp)
            let owned = os.windowsInZorder.list |> List.find (fun w -> w.parent.hwnd = owner.hwnd)
            let hwnd = owned.hwnd
            check owned.isVisible "Shadow not shown"
            check (owned.hasStyleEx WindowsExtendedStyles.WS_EX_TRANSPARENT) "Shadow intercepts clicks"
            check (owned.hasStyleEx WindowsExtendedStyles.WS_EX_NOACTIVATE) "Shadow can activate"
            check (owned.hasStyleEx WindowsExtendedStyles.WS_EX_TOOLWINDOW) "Shadow is not a tool window"
            check (not owned.isTopMost) "Shadow is globally topmost"
            let distance = Dpi.scale 15
            check (owned.location.x = -10000-distance) "Wrong initial position"
            // A retained shadow must recover even if its outline did not change.
            let initial = owned.location
            WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,-12000,-12000,0,0,
                SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            layer.update(tabImage,255uy,TabUp)
            check (owned.location=initial) "A cached shadow kept a stale position"
            owned.hide()
            layer.update(tabImage,255uy,TabUp)
            check owned.isVisible "A hidden cached shadow was not restored by repainting the strip"
            // SetWindowPos notifies the owner; layered bitmap updates refresh
            // both layers explicitly, as TabStrip.update does.
            let move x y =
                WinUserApi.SetWindowPos(owner.hwnd, IntPtr.Zero, x, y, 0, 0,
                    SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE |||
                    SetWindowPosFlags.SWP_NOZORDER) |> ignore
            move -9900 -9800
            check (owned.location.x = -9900-distance && owned.location.y = -9800-distance) "Shadow did not follow"
            ownerWindow.hide()
            check (not owned.isVisible) "Shadow left behind after hide"
            ownerWindow.showNoActivate()
            check owned.isVisible "Shadow not restored"
            // Simulate Windows hiding the owned popup after a frame update.
            // The deferred activation refresh must recover even with no new bitmap.
            owned.hide()
            check (not owned.isVisible) "Could not simulate hidden owned popup"
            layer.sync()
            check owned.isVisible "Activation sync did not restore the shadow"
            check (ownerWindow.prevZorder.hwnd = hwnd) "Shadow not adjacent to strip"
            layer.hide()
            move -9800 -9700
            check (not owned.isVisible) "Disabled shadow reappeared"
            ownerWindow.update(tabImage, Pt(-9700,-9600), 128uy)
            layer.update(tabImage, 128uy, TabUp)
            check (owned.location.x = -9700-distance && owned.location.y = -9600-distance) "Layered update did not follow"
            check (os.foreground.hwnd = foreground) "Shadow changed foreground"
            layer.update(tabImage, 255uy, TabDown)
            check (owned.location.y = -9600) "Down shadow offset is wrong"
            move -9600 -9500
            check (owned.location.y = -9500) "Down shadow did not follow"
            layer.update(tabImage, 255uy, TabUp)
            check (owned.location.y = -9500-distance) "Restore did not reset shadow direction"
            (layer :> IDisposable).Dispose()
            helper <- None
            check (not (WinUserApi.IsWindow(hwnd))) "Shadow HWND leaked"
            use backdrop = new GlassBackdrop(owner.hwnd)
            let paint() = backdrop.TryPresent(Point(-9600,-9500),glass,255uy,byte TabGlass.minAlpha)
            if paint() then
                let first = backdrop.ShadowMask
                check (first=TabShadow.glassSilhouette glass) "The shared glass mask changed the shadow"
                glass.SetPixel(4,0,Color.FromArgb(211,Color.Blue))
                check (paint() && obj.ReferenceEquals(first,backdrop.ShadowMask)) "Recolouring discarded the glass shadow"
                glass.SetPixel(4,0,Color.FromArgb(66,Color.Red))
                check (paint() && backdrop.ShadowMask=TabShadow.glassSilhouette glass && first.[4]=255uy)
                      "A new glass silhouette mutated the previous shadow"
                glass.SetPixel(4,0,Color.FromArgb(33,Color.Red))
                check (paint() && backdrop.ShadowMask.[4]=33uy) "A partially covered edge kept its previous alpha"
                backdrop.Suspend()
                check (isNull backdrop.ShadowMask) "The glass mask survived on a non-glass frame"
            printfn "Native window lifecycle checks passed."
        finally
            if helper.IsSome then
                helper <- None
                (layer :> IDisposable).Dispose()
    finally
        (owner :?> IDisposable).Dispose()
TestInit.run main
