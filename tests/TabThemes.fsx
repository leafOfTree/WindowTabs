// User theme storage and real WinForms previews on the test desktop.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Drawing
open System.Windows.Forms
open Bemo

let check ok message = if not ok then failwith message
let expect = function Ok value -> value | Result.Error error -> failwithf "%A" error
let find<'a when 'a :> Control> (parent:Control) name =
    match parent.Controls.Find(name,true) with
    | [|control|] -> control :?> 'a
    | found -> failwithf "Expected one %s, found %d" name found.Length
let click parent name = (find<Button> parent name).PerformClick(); Application.DoEvents()
let press (control:Control) key =
    let handler = typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
    handler.Invoke(control,[|box (KeyEventArgs(key))|]) |> ignore
let mouseButton button count (control:Control) action x y delta =
    let handler = typeof<Control>.GetMethod(action,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
    let args = MouseEventArgs(button,count,x,y,delta)
    handler.Invoke(control,[|box args|]) |> ignore
    Application.DoEvents()
let mouseClicks count (control:Control) action x y delta =
    mouseButton (if action="OnMouseMove" && control.Name="theme-table" then MouseButtons.None else MouseButtons.Left) count control action x y delta
let mouse = mouseClicks 1
let clickAt table x y = mouse table "OnMouseDown" x y 0
let rowY index = Dpi.scale 37+Dpi.scale 32+index*Dpi.scale 47+Dpi.scale 23
let headingY = Dpi.scale 37+Dpi.scale 16
let materialY index = rowY index
let locateCurrent gallery =
    let link = find<LinkLabel> gallery "theme-status"
    check (link.Links.Count=1 && link.LinkArea.Length=link.Text.Length) "Current theme not linked"
    let handler = typeof<LinkLabel>.GetMethod("OnLinkClicked",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
    handler.Invoke(link,[|box (LinkLabelLinkClickedEventArgs(link.Links.[0]))|]) |> ignore
    Application.DoEvents()
let tryKey (window:Form) (keys:Keys) =
    let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
    let handler = typeof<Form>.GetMethod("ProcessCmdKey",flags)
    handler.Invoke(window,[|box (Message());box keys|]) :?> bool
let key window keys =
    check (tryKey window keys) (sprintf "Did not handle %A" keys)
    Application.DoEvents()
let locate (window:Form) name =
    let search = find<TextBox> window "theme-search"
    if not search.Focused then key window (Keys.Control ||| Keys.F)
    search.Text <- name
    Application.DoEvents()
let show (window:Form) =
    window.ShowInTaskbar <- false
    window.StartPosition <- FormStartPosition.Manual
    window.Location <- Point(-10000,-10000)
    window.Show()
    Application.DoEvents()
let render (control:Control) =
    let image = new Bitmap(control.Width,control.Height)
    control.DrawToBitmap(image,Rectangle(Point.Empty,control.Size))
    image

/// Check all three fills in the painted row. Only one variant should be present.
let checkPreview table dark id =
    if not SystemInformation.HighContrast then
        use image = render table
        let hasSample side =
            let palette = PaletteEditing.original side id
            let expected = [|palette.tabActiveBgColor;palette.tabHighlightBgColor;palette.tabNormalBgColor|]
            let complete y =
                let mutable matched = 0
                // Look for a band of each fill. Text and icons can supply
                // isolated black, grey and white pixels in either variant.
                let mutable run = 0
                for x in 0..Dpi.scale 4..image.Width-1 do
                    if matched<expected.Length && image.GetPixel(x,y).ToArgb()=expected.[matched].ToArgb() then
                        run <- run+1
                        if run=4 then
                            matched <- matched+1
                            run <- 0
                    else run <- 0
                matched=expected.Length
            seq {0..Dpi.scale 3..image.Height-1} |> Seq.exists complete
        check (hasSample dark) ("Missing preview for "+id)
        if ThemeRegistry.paired (ThemeRegistry.tryFind id).Value then
            check (not (hasSample (not dark))) ("The gallery still shows the opposite variant of "+id)

let wallpaper() =
    let bounds = Rectangle(-480,-140,960,280)
    use scene = new Bitmap(bounds.Width,bounds.Height)
    use g = Graphics.FromImage(scene)
    let bands = [|Color.Black;Color.White;Color.DarkViolet;Color.RoyalBlue;Color.Turquoise;
                  Color.Gold;Color.Tomato;Color.DeepPink;Color.Black;Color.White|]
    for i in 0..bands.Length-1 do
        use brush = new SolidBrush(bands.[i])
        g.FillRectangle(brush,i*96,0,96,scene.Height)
    GlassWallpaper.FromImage(bounds,bounds,WallpaperPosition.Stretch,Color.Black,scene)

let testWallpaperLayouts() =
    use image = new Bitmap(160,80)
    use g = Graphics.FromImage(image)
    g.Clear(Color.Red)
    g.FillRectangle(Brushes.Blue,80,0,80,80)
    let bounds = Rectangle(-320,0,320,320)
    let desktop = Rectangle(-320,0,640,320)
    let expect position samples =
        let picture = GlassWallpaper.FromImage(bounds,desktop,position,Color.Black,image)
        for x,y,(color:Color) in samples do
            let pixel = picture.Sample(x,y,4)
            if pixel.ToArgb()<>color.ToArgb() then
                failwithf "%A wallpaper at %d,%d expected %A, got %A" position x y color pixel
    expect WallpaperPosition.Center [-286,160,Color.Black; -200,160,Color.Red; -120,160,Color.Blue; -120,100,Color.Black]
    expect WallpaperPosition.Fit [-286,160,Color.Red; -120,100,Color.Blue; -120,40,Color.Black]
    expect WallpaperPosition.Stretch [-286,20,Color.Red; -120,40,Color.Blue]
    expect WallpaperPosition.Fill [-286,20,Color.Red; -120,40,Color.Blue]
    expect WallpaperPosition.Tile [-300,20,Color.Red; -200,20,Color.Blue; -140,20,Color.Red; -40,200,Color.Blue]
    expect WallpaperPosition.Span [-286,20,Color.Red; -120,160,Color.Red; -20,300,Color.Red]

let testGlassPixels (picture:GlassWallpaper) =
    check ((picture.Sample(-481,0,12)).IsEmpty && (picture.Sample(-440,0,12)).R=0uy &&
           (picture.Sample(-340,0,12)).R=255uy) "Wallpaper ignored negative monitor bounds"
    let narrow,wide = picture.Sample(-399,0,4),picture.Sample(-399,0,64)
    check (narrow.R<10uy && wide.R>65uy && wide.R<145uy) "Blur radius did not average across the boundary"
    let style dark =
        let palette,effects = (ThemeRegistry.resolveVariant dark "frosted-glass").Value
        let a = Theme.resolveWith dark false true Theme.defaultGeometry palette effects
        check ((ThemeService.withWallpaper a).tabEffects.fill=SolidFill) "No wallpaper did not fall back to solid"
        let layer = Some {wallpaper=picture; origin=Point(-456,-18)}
        {a with tabEffects={effects with glassLayer=layer}}
    let same (a:Color) (b:Color) = a.ToArgb()=b.ToArgb()
    let tab a : TabSprite<int> =
        { id=1; isTop=true; appearance=a; size=Sz(912,36); dock=TabDockTop; direction=TabUp; onlyIcon=true
          displayInfo={ tint=None; colorStyle="Stripe"; bgColor=None; numberBadge=None; activeIndicator="Off"; closeButton="Never"
                        selected=false; stack=None; pinnedStack=false; text=""; textFont=SystemFonts.DefaultFont
                        textBrush=SystemBrushes.MenuText; icon=SystemIcons.Application; tagDots=[]; splitOwner=IntPtr.Zero; splitTrail=None; isPinned=false }
          hover=None; captured=None; showLeftSeparator=false; omitLeftStroke=false; omitRightStroke=false
          roundLeft=false; roundRight=false }
    let render (t:TabSprite<int>) = (t :> ISprite).image.bitmap
    let composite (back:Color) (image:Bitmap) =
        let result = new Bitmap(image.Width,image.Height)
        use g = Graphics.FromImage(result)
        g.Clear(back)
        g.DrawImageUnscaled(image,0,0)
        result
    if not SystemInformation.HighContrast then
        for dark in [false;true] do
            let a = style dark
            // Place one rendered row on two very different windows. The compositor
            // should change the material without fading the lettering or redrawing.
            let tile = {tab a with onlyIcon=false;size=Sz(220,36);displayInfo={(tab a).displayInfo with text="Documents"}}
            use surface = (tile :> ISprite).render.bitmap
            use onBlack = composite Color.Black surface
            use onWhite = composite Color.White surface
            let mutable solidLetters = 0
            for x in 45..135 do
                for y in 6..29 do
                    let c = surface.GetPixel(x,y)
                    if c.A=255uy && same (onBlack.GetPixel(x,y)) (onWhite.GetPixel(x,y)) then
                        solidLetters <- solidLetters+1
            check (solidLetters>8 && not (same (onBlack.GetPixel(170,15)) (onWhite.GetPixel(170,15))))
                  "The actual window must affect the glass but leave solid lettering intact"
            let middle = (surface.GetPixel(170,18)).A
            check (int middle>=TabGlass.minAlpha && middle<=175uy && (surface.GetPixel(170,3)).A=middle)
                  "The selected tab should transmit at least 80 levels of the live backdrop even under its title"
            let plain = {tile with appearance={a with tabEffects={a.tabEffects with indicator=None}}}
            use borderless = render plain
            use outlined = render {plain with displayInfo={plain.displayInfo with activeIndicator="Outline"}}
            check ((borderless.GetPixel(170,0)).A=middle && (outlined.GetPixel(170,0)).A>middle)
                  "Only a requested outline should draw a rim on glass"
            if dark then
                let upper,lower = onBlack.GetPixel(170,4),onBlack.GetPixel(170,30)
                check (int upper.G-int lower.G>=5) "Glass on a solid dark backdrop lost its diffuse reflection"
                // Two dark windows are a tighter check than pure black and white.
                let side = {plain with displayInfo={plain.displayInfo with activeIndicator="Side"}}
                let idle = {side with isTop=false}
                for name,state in ["active",side;"resting",idle;"hover",{idle with hover=Some TabBackground}] do
                    // Measure the background before the real title covers it.
                    use image = render {state with onlyIcon=true}
                    use dim = composite (Color.FromArgb(16,16,16)) image
                    use grey = composite (Color.FromArgb(64,64,64)) image
                    use white = composite Color.White image
                    let delta = int (grey.GetPixel(170,18)).G-int (dim.GetPixel(170,18)).G
                    let through = 255-int (image.GetPixel(170,18)).A
                    let ink = state.textColor
                    let contrast =
                        seq { for x in 16..200 do
                                  for y in 0..35 do yield TextContrast.ratio ink (white.GetPixel(x,y)) }
                        |> Seq.min
                    printfn "Dark glass %s transmits %d/255, dark delta %d, minimum contrast on white %.2f" name through delta contrast
                    check (through>=102 && delta>=19 && contrast>=TextContrast.minimum &&
                           (image.GetPixel(170,0)).A=(image.GetPixel(170,18)).A)
                          ("Dark glass lost transparency, legibility or its borderless surface on "+name)
            use fallback = surface.Clone(Rectangle(Point.Empty,surface.Size),surface.PixelFormat)
            TabGlass.protect fallback
            check ((fallback.GetPixel(170,18)).A=255uy) "Without host blur, unfiltered text can show through the fallback"
            let matchBar = UnifiedBar.matchCaption Color.Teal a
            check (matchBar.tabEffects.fill=SolidFill && matchBar.tabEffects.glassLayer.IsNone) "Caption kept wallpaper data"
            for shape in [JoinedTabs;FolderTabs;FloatingTabs] do
                for opacity in [0;GlassOptions.defaults.tintOpacity;54;100] do
                    let options = {GlassOptions.defaults with tintOpacity=opacity}
                    let active = tab {a with tabStyle=shape;tabEffects={a.tabEffects with fill=GlassFill options}}
                    let back = {active with isTop=false}
                    for state in [active;back;{back with hover=Some TabBackground};{back with captured=Some TabBackground}] do
                        use image = render state
                        let sample x = image.GetPixel(x,18)
                        check ((same (sample 23) (sample 117))=(opacity=100)) (sprintf "Wrong glass opacity on %A, %d" shape opacity)
                        let ink = state.textColor
                        use black = composite Color.Black image
                        use white = composite Color.White image
                        let behind (b:Bitmap) = b.GetPixel(23,18)
                        check ((same (behind black) (behind white))=(opacity=100))
                              (sprintf "Glass ignored a live backdrop change on %A at %d%%" shape opacity)
                        for x in 16..895 do
                            let alpha = (sample x).A
                            check (int alpha>=TabGlass.minAlpha && (opacity<>100 || alpha=255uy))
                                  "Glass leaked too much detail or ignored solid opacity"
                            for bg in [black.GetPixel(x,18);white.GetPixel(x,18)] do
                                if TextContrast.ratio ink bg<TextContrast.minimum then
                                    failwithf "Unreadable glass on %A, opacity %d at %d: %A on %A" shape opacity x ink bg
                let active = tab {a with tabStyle=shape}
                let fill = {active with displayInfo={active.displayInfo with colorStyle="Fill";tint=Some Color.OrangeRed}}
                let alert = {active with displayInfo={active.displayInfo with bgColor=Some Color.Lime}}
                for state in [fill;alert] do
                    use image = render state
                    check (same (image.GetPixel(23,18)) state.fillColor && same (image.GetPixel(117,18)) state.fillColor)
                          "A fill or alert kept the wallpaper"
                use stripe = render {active with displayInfo={active.displayInfo with tint=Some Color.Coral}}
                check (not (same (stripe.GetPixel(23,18)) (stripe.GetPixel(117,18)))) "A stripe removed glass"
            let previous = Dpi.value()
            try
                for dpi in [96;120;144;192] do
                    Dpi.set dpi
                    let slot = tab a
                    use whole = render slot
                    use part = render {slot with size=Sz(401,36);appearance=TabGlass.offset 175 0 a}
                    for x in 14..386 do
                        let left,right = whole.GetPixel(x+175,18),part.GetPixel(x,18)
                        if not (same left right) then
                            failwithf "Wallpaper restarted at a tab edge at %d DPI, x=%d: %A / %A" dpi x left right
            finally Dpi.set previous

let waitFor message ready =
    let timer = Diagnostics.Stopwatch.StartNew()
    while not (ready()) && timer.ElapsedMilliseconds<6000L do
        Application.DoEvents()
        Threading.Thread.Sleep(5)
    check (ready()) message

let testWallpaperCache picture =
    use dispatcher = new Invoker()
    use release = new Threading.ManualResetEventSlim()
    use started = new Threading.ManualResetEventSlim()
    let mutable reads,published = 0,0
    let read (_:Threading.CancellationToken) =
        reads <- reads+1
        if reads=1 then
            started.Set()
            release.Wait(5000) |> ignore
            Some picture
        elif reads=2 then None
        else Some picture
    use cache = new GlassWallpaperCache(dispatcher,read,fun () -> published <- published+1)
    check (reads=0 && cache.Get().IsNone && started.Wait(5000)) "Initial read was eager or blocked the UI"
    for _ in 1..30 do check (cache.Get().IsNone && not cache.Unavailable) "Loading was reported as a failure"
    cache.Invalidate()
    check (cache.Get().IsNone) "Invalidation kept an abandoned request"
    release.Set()
    waitFor "Failed wallpaper was not cached" (fun () -> cache.Unavailable)
    for _ in 1..30 do check (cache.Get().IsNone) "A stale picture was republished"
    check (reads=2 && published=1) "Cache missed a concurrent request or repeated a failed load"
    cache.Invalidate()
    cache.Get() |> ignore
    waitFor "New wallpaper was not delivered" (fun () -> published=2)
    check (reads=3 && cache.Get()=Some picture && not cache.Unavailable) "Reload did not recover from missing wallpaper"

let testGlassEditor (settings:ISettings) picture =
    let original = settings.appearance
    let theme = (ThemeRegistry.tryFind "frosted-glass").Value
    use dispatcher = new Invoker()
    let mutable reads = 0
    let read (_:Threading.CancellationToken) =
        reads <- reads+1
        Some picture
    use monitor = ThemeService.startMonitoring dispatcher read
    let demo = Theme.resolveWith false false true Theme.defaultGeometry Theme.lightPalette {TabEffects.plain with fill=GlassFill GlassOptions.defaults}
    check (reads=0 && (ThemeService.withWallpaper demo).tabEffects.fill=SolidFill) "A cold cache should give an immediate solid frame"
    waitFor "Glass never replaced its solid fallback" (fun () -> (ThemeService.withWallpaper demo).tabEffects.glassLayer.IsSome)
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    let bar = table.Controls |> Seq.cast<Control> |> Seq.pick (function :? SettingsScrollBar as bar -> Some bar | _ -> None)
    clickAt table (table.Width/3) (materialY 0)
    if not SystemInformation.HighContrast then
        check (ThemeService.currentAppearance().tabEffects.glassLayer.IsSome) "Selecting the glass row did not reach the tabs"
    let mutable scrolls = 0
    bar.changed.Add(fun _ -> scrolls <- scrolls+1)
    press bar Keys.End
    ThemeService.notifyChanged()
    Application.DoEvents()
    press bar Keys.End
    check (scrolls=1) "Refreshing the wallpaper scrolled away from the last gallery rows"
    locate gallery "毛玻璃"
    check (table.AccessibleName.StartsWith("毛玻璃")) "The localized name is not searchable"
    click gallery "theme-restore"
    click gallery "theme-close"
    check (ThemeService.currentAppearance().tabEffects.glassLayer.IsNone) "Restore did not clear the wallpaper"
    settings.updateAppearance(fun s -> {s with mode=LightTheme})
    use overview = new TabThemeGallery(settings)
    show overview
    let samples = find<Control> overview "theme-table"
    press samples Keys.Home
    locate overview "sunset-gradient"
    key overview Keys.Escape
    press samples Keys.Enter
    Application.DoEvents()
    check (samples.AccessibleName="日落渐变 · 浅色") "The list did not include the new light Sunset"
    press samples Keys.Down
    press samples Keys.Enter
    Application.DoEvents()
    check (samples.AccessibleName="极光渐变 · 浅色") "The light Aurora sample did not follow Sunset"
    click overview "theme-close"
    settings.updateAppearance(fun _ -> original)
    use editor = new TabThemeEditor(settings,None,theme,false)
    show editor
    let blur = find<SettingsNumberInput> editor "blurRadius"
    let opacity = find<SettingsNumberInput> editor "tintOpacity"
    let fill = find<SettingsCombo> editor "theme-fill"
    let side = find<SettingsCombo> editor "theme-variant"
    let sample = find<Control> editor "theme-preview"
    let angle = find<SettingsNumberInput> editor "gradientAngle"
    check (fill.SelectedIndex=2 && not angle.Visible && blur.Visible && opacity.Visible &&
           blur.Value=18M && opacity.Value=30M) "Glass opened with the wrong controls"
    let tintLabel = opacity.Parent.Controls.[0]
    check (TextRenderer.MeasureText(tintLabel.Text,tintLabel.Font).Width<=tintLabel.Width)
          "The glass slider wrapped the opacity unit onto a line of its own"
    use first = render sample
    let changed (a:Bitmap) (b:Bitmap) =
        seq { for y in 0..6..a.Height-1 do
                  for x in 0..6..a.Width-1 do
                      if a.GetPixel(x,y)<>b.GetPixel(x,y) then yield 1 } |> Seq.length
    blur.TextBox.Focus() |> ignore
    blur.TextBox.Text <- "48"
    use blurred = render sample
    if not SystemInformation.HighContrast then check (changed first blurred>20) "Typed blur did not reach the preview"
    let slider = find<Control> editor "tintOpacity-slider"
    check (slider.Bounds=(find<Control> editor "blurRadius-slider").Bounds)
          "The two glass sliders use different scales on screen"
    let drag name button x =
        let action = typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
        action.Invoke(slider,[|box (MouseEventArgs(button,1,x,slider.Height/2,0))|]) |> ignore
    drag "OnMouseDown" MouseButtons.Left 1
    drag "OnMouseMove" MouseButtons.Left slider.Width
    check (opacity.Value=100M) "The tint slider did not reach solid"
    use solid = render sample
    if not SystemInformation.HighContrast then check (changed blurred solid>20) "Dragging did not update the preview"
    drag "OnMouseUp" MouseButtons.Left slider.Width
    slider.Capture <- false
    opacity.Value <- 32M
    fill.SelectedIndex <- 1
    check (angle.Visible && not blur.Visible && not opacity.Visible) "Glass controls covered the gradient controls"
    angle.Value <- 29M
    let indicator = find<SettingsCombo> editor "theme-indicator"
    for i,(kind,key,label) in List.indexed TabTheme.materials do
        let index = i+3
        check (fill.ItemText(index)=tr label) ("Missing material in the fill menu: "+key)
        fill.SelectedIndex <- index
        check (not angle.Visible && not blur.Visible && not opacity.Visible && indicator.Parent.Top=fill.Parent.Bottom)
              "The material editor left irrelevant controls or an empty space"
        use texture = render sample
        if not SystemInformation.HighContrast then check (changed solid texture>20) "A material did not reach the preview"
        click editor "theme-json-page"
        let draft = TabThemeLibrary.validate (find<TextBox> editor "theme-json").Text |> expect
        check (draft.light.Value.fill=MaterialSpec kind && draft.dark.Value.fill=GlassSpec GlassOptions.defaults)
              "The material did not survive JSON editing or changed the opposite variant"
        click editor "theme-json-page"
        check (fill.SelectedIndex=index) "The JSON page changed the selected material"
    fill.SelectedIndex <- 1
    check (angle.Value=29M && angle.Visible) "Trying materials lost the previous gradient"
    fill.SelectedIndex <- 2
    check (opacity.Value=32M && blur.Value=48M) "Trying a gradient erased the glass settings"
    side.SelectedIndex <- 1
    check (opacity.Value=30M && blur.Value=18M)
          (sprintf "Glass changes leaked to the other variant: %M%% / %M" opacity.Value blur.Value)
    click editor "theme-json-page"
    let json = find<TextBox> editor "theme-json"
    let parsed = TabThemeLibrary.validate json.Text |> expect
    check (parsed.light.Value.fill=GlassSpec {blurRadius=48;tintOpacity=32} && parsed.dark.Value.fill=GlassSpec GlassOptions.defaults)
          "JSON lost the per-variant glass controls"
    json.Text <- json.Text.Replace("\"blurRadius\": 18","\"blurRadius\": 99")
    check (not (find<Button> editor "theme-save").Enabled) "An invalid radius could be saved"
    json.Text <- json.Text.Replace("\"blurRadius\": 99","\"blurRadius\": 12")
    click editor "theme-json-page"
    check (blur.Value=12M && reads=1) "A JSON edit failed to update glass or reloaded the image"
    key editor (Keys.Control ||| Keys.Enter)
    let fileId = editor.Saved.Value
    let file = (TabThemeLibrary.tryFile fileId).Value
    let loaded = TabThemeLibrary.read file.path |> expect |> TabThemeLibrary.validate |> expect
    check (settings.appearance.darkPreset=fileId && loaded.dark.Value.fill=GlassSpec {blurRadius=12;tintOpacity=30}) "Glass did not survive saving"
    if not SystemInformation.HighContrast then
        let effect = ThemeService.currentAppearance().tabEffects
        check (effect.glassLayer.IsSome && effect.fill=GlassFill {blurRadius=12;tintOpacity=30}) "The chosen glass did not reach the strip"
    TabThemeLibrary.delete settings file |> expect
    settings.updateAppearance(fun _ -> original)

let pickerSource (field:SettingsColorInput) source =
    find<SettingsRadio> field.Picker (field.Name+"-"+source)

let chooseSource (field:SettingsColorInput) source =
    if not field.PickerOpen then
        field.OpenPicker()
        Application.DoEvents()
    let choice = pickerSource field source
    check (field.PickerOpen && choice.Visible && choice.Bottom<=choice.Parent.Height &&
           choice.Parent.Bottom<=field.Picker.Height && field.Picker.Parent.ClientRectangle.Contains(field.Picker.Bounds))
          ("Hidden source for "+field.Name)
    choice.PerformClick()
    Application.DoEvents()
    check choice.Checked ("Source did not follow the draft for "+field.Name)

let testColorSources (settings:ISettings) =
    let before = settings.appearance
    use editor = new TabThemeEditor(settings,None,(ThemeRegistry.tryFind "adaptive-accent").Value,false)
    show editor
    let field name = find<SettingsColorInput> editor name
    let expected = ["text";"activeText";"inactiveText";"activeBg";"hoverBg";"inactiveBg";"flashBg";"border";"accent"]
    let rows = expected |> List.map(fun name -> (field name).Parent)
    check (rows=List.sortBy (fun (row:Control) -> row.Top) rows && rows |> List.mapi(fun i row -> i=row.TabIndex) |> List.forall id)
          "The editor and Appearance must put text first and use the same background order"
    for name in ["activeBg";"inactiveBg";"hoverBg";"flashBg";"border";"text";"accent";"activeText";"inactiveText"
                 "gradientEnd";"activeStroke";"inactiveStroke"] do
        let input = field name
        let optional = List.contains name ["accent";"activeText";"inactiveText";"activeStroke";"inactiveStroke"]
        check (editor.Controls.Find(name+"-source",true).Length=0 &&
               input.Picker.Controls.Find(name+"-auto",true).Length=(if optional then 1 else 0))
              ("Unexpected colour source options for "+name)
        for key in ["fixed";"windows";"adaptive"] do pickerSource input key |> ignore
    let active = field "activeBg"
    let originalBounds = active.Bounds
    let checkCodeVisible (input:SettingsColorInput) =
        let rect = input.TextBox.Bounds
        let dot = input.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Button)
        use image = render input
        let ink =
            seq { for y in rect.Top..rect.Bottom-1 do
                      for x in rect.Left..rect.Right-1 do
                          if image.GetPixel(x,y).ToArgb()<>input.TextBox.BackColor.ToArgb() then yield x }
            |> Seq.distinct |> Seq.length
        check (not (rect.IntersectsWith(dot.Bounds)) && ink>Dpi.scale 24)
              "The colour button covered the editable hex code"
    checkCodeVisible (field "inactiveBg")
    let linked dark =
        check (active.SourceLabel=tr Strings.Themes.adaptiveAccent && not active.TextBox.Visible &&
               active.TextBox.Text=SettingsHex.format (SystemAccent.fill dark) && (pickerSource active "adaptive").Checked)
              "A linked colour lost its name, resolved shade or selected source"
    linked false
    let side = find<SettingsCombo> editor "theme-variant"
    side.SelectedIndex <- 1
    linked true
    let sourceButton = active.Controls |> Seq.cast<Control> |> Seq.pick (function :? Button as b -> Some b | _ -> None)
    check (sourceButton.Right=active.Width-Dpi.scale 12 && (field "accent").SourceLabel=tr Strings.Themes.byBackground)
          "A linked shade reserved a second picker arrow or hid what the automatic colour follows"
    sourceButton.PerformClick()
    check active.PickerOpen "The linked colour did not open the picker"
    chooseSource active "windows"
    check (active.Picker.Color.ToArgb()=(SystemAccent.chosen()).ToArgb()) "Windows shade did not reach the colour square"
    chooseSource active "fixed"
    check (active.SourceLabel="" && active.TextBox.Visible && active.Bounds=originalBounds &&
           active.TextBox.Text=SettingsHex.format (SystemAccent.chosen()))
          "Pinning the current shade lost its colour"
    checkCodeVisible active
    chooseSource active "adaptive"
    let first = active.Picker.Controls |> Seq.cast<Control> |> Seq.pick (function :? Button as b -> Some b | _ -> None)
    first.PerformClick()
    Application.DoEvents()
    check (active.SourceLabel="" && active.TextBox.Text=SettingsHex.format first.BackColor && (pickerSource active "fixed").Checked)
          "Picking a swatch should switch a linked colour to a fixed value"
    press active.Picker Keys.Enter
    press active.TextBox (Keys.Alt ||| Keys.Down)
    check active.PickerOpen "A fixed colour could not reach its picker from the keyboard"
    press active.Picker Keys.Escape
    side.SelectedIndex <- 0
    linked false
    let ink = field "activeText"
    chooseSource ink "windows"
    chooseSource ink "auto"
    check (ink.SourceLabel=tr Strings.Themes.followText && ink.TextBox.Text=(field "text").TextBox.Text)
          "Automatic text did not follow the base text colour"
    press (pickerSource ink "auto") Keys.Enter
    check (not ink.PickerOpen && editor.Visible) "Enter did not close just the colour picker"
    click editor "theme-json-page"
    let draft = TabThemeLibrary.validate (find<TextBox> editor "theme-json").Text |> expect
    check (draft.light.Value.activeText.IsNone && (ThemeDraft.paletteSpec false draft.light.Value.palette).activeBg=(AccentToken AdaptiveAccent) &&
           (ThemeDraft.paletteSpec true draft.dark.Value.palette).activeBg=FixedColor first.BackColor)
          "Source edits did not round-trip independently"
    click editor "theme-cancel"
    check (settings.appearance=before) "A colour picker changed settings before saving"

let testIndicatorAccent (settings:ISettings) =
    if not SystemInformation.HighContrast then
        let before = settings.getValue "activeTabIndicator"
        settings.setValue("activeTabIndicator",box "Side")
        try
            use editor = new TabThemeEditor(settings,None,(ThemeRegistry.tryFind "black-gold").Value,true,editBuiltin=true)
            show editor
            let accent = find<SettingsColorInput> editor "accent"
            let label = accent.Parent.Controls.[0]
            let sample = find<Control> editor "theme-preview"
            let actual = "#5F4F2F"
            let matchesPreview() =
                use image = render sample
                let ink = (SettingsHex.parse actual).Value.ToArgb()
                seq { for y in 0..image.Height-1 do
                          for x in Dpi.scale 12..Dpi.scale 19 do
                              if image.GetPixel(x,y).ToArgb()=ink then yield () }
                |> Seq.length |> fun hits -> hits>Dpi.scale 6
            check (accent.TextBox.Text=actual && label.Text=tr Strings.Themes.accent && matchesPreview())
                  "Brushed Gold did not store the visible side bar colour"
            accent.TextBox.Text <- "#EDC575"
            let hint = tr (Strings.Themes.adjustedColor actual)
            check (label.Text.Contains(hint) && accent.AccessibleDescription=hint && matchesPreview())
                  "A contrast adjustment was not shown next to the indicator colour"
            settings.setValue("activeTabIndicator",box "Off")
            Application.DoEvents()
            check (label.Text=tr Strings.Themes.accent && accent.AccessibleDescription="")
                  "A hidden indicator still claimed its colour was adjusted"
            click editor "theme-json-page"
            let draft = TabThemeLibrary.validate (find<TextBox> editor "theme-json").Text |> expect
            check (draft.dark.Value.accent=Some(FixedColor(Color.FromRGB 0xEDC575)))
                  "A display-only adjustment overwrote a colour the user picked"
            click editor "theme-cancel"
        finally settings.setValue("activeTabIndicator",before)

let testEditor (settings:ISettings) =
    let before = settings.appearance
    let theme = ThemeRegistry.tryFind "Ocean" |> Option.get
    use editor = new TabThemeEditor(settings,None,theme,false)
    show editor
    let sample = find<Control> editor "theme-preview"
    checkPreview sample false theme.id
    let colors = find<Panel> editor "theme-colors"
    let effects = find<Panel> editor "theme-effects"
    let heading = find<Label> editor "theme-preview-label"
    check (colors.Visible && effects.Visible && colors.Right<effects.Left && colors.Top=effects.Top &&
           colors.Left=sample.Left && effects.Right=sample.Right && effects.Bottom<sample.Top &&
           sample.Height<=Dpi.scale 56 && sample.Bottom<(find<Button> editor "theme-save").Top)
          "The editor should show both columns above one permanent preview"
    let position = settings.getValue "tabPosition"
    let verifyShape placement style index =
        settings.setValue("tabPosition",box placement)
        settings.setValue("tabStyle",box style)
        Application.DoEvents()
        check (heading.Text.EndsWith(tr Strings.Appearance.tabStyles.[index]) &&
               sample.AccessibleName=heading.Text) ("Wrong live style for "+placement+" / "+style)
    try
        verifyShape "Top" "folder" 1
        verifyShape "Bottom" "joined" 0
        verifyShape "Right" "folder" 2
    finally
        settings.setValue("tabPosition",position)
        settings.updateAppearance(fun _ -> before)
        Application.DoEvents()
    let active = find<SettingsColorInput> editor "activeBg"
    let side = find<SettingsCombo> editor "theme-variant"
    let variants = find<SettingsCombo> editor "theme-variants"
    use original = render sample
    active.TextBox.Focus() |> ignore
    active.TextBox.Text <- "#D63691"
    Application.DoEvents()
    use recolored = render sample
    if not SystemInformation.HighContrast then
        let different =
            seq { for y in 0..6..original.Height-1 do
                      for x in 0..6..original.Width-1 do
                          yield original.GetPixel(x,y)<>recolored.GetPixel(x,y) }
            |> Seq.filter id |> Seq.length
        check (different>20) "Typed colour did not reach the live preview before focus left the editor"
    side.Focus() |> ignore
    side.SelectedIndex <- 1
    check (active.TextBox.Text<>"#D63691") "Light edits leaked into the dark variant"
    variants.SelectedIndex <- 2
    check (not side.Enabled) "A missing variant stayed selectable"
    variants.SelectedIndex <- 0
    side.SelectedIndex <- 0
    check (active.TextBox.Text="#D63691") "Removing and restoring a draft variant lost an edit"
    let flash = find<SettingsColorInput> editor "flashBg"
    flash.TextBox.Focus() |> ignore
    let beforeFlash = flash.TextBox.Text
    flash.TextBox.Text <- "#FA1"
    flash.TextBox.Text <- "#FA19"
    active.TextBox.Focus() |> ignore
    check (flash.TextBox.Text=beforeFlash) "An incomplete colour did not restore the previous hex code"
    click editor "theme-json-page"
    let draft = TabThemeLibrary.validate (find<TextBox> editor "theme-json").Text |> expect
    let light,_ = ThemeRegistry.resolve false draft.light.Value
    check (SettingsHex.format light.tabFlashBgColor=beforeFlash) "An incomplete hex code left a stale short colour in the draft"
    click editor "theme-json-page"
    flash.TextBox.Focus() |> ignore
    flash.TextBox.Text <- "#04E317"
    Application.DoEvents()
    let dot = flash.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Button)
    use swatch = render dot
    check (swatch.GetPixel(Dpi.scale 12,swatch.Height/2).ToArgb()=Color.FromArgb(4,227,23).ToArgb())
          "Typed colour did not reach the colour dot until focus moved"
    use flashing = render sample
    if not SystemInformation.HighContrast then
        let green = Color.FromArgb(4,227,23).ToArgb()
        check (seq { for y in 0..4..flashing.Height-1 do
                         for x in flashing.Width*2/3..4..flashing.Width-1 do
                             yield flashing.GetPixel(x,y).ToArgb() } |> Seq.contains green)
              "The colour of a tab asking for attention was not previewed while editing it"
    let fill = find<SettingsCombo> editor "theme-fill"
    fill.Focus() |> ignore
    use normal = render sample
    if not SystemInformation.HighContrast then
        let green = Color.FromArgb(4,227,23).ToArgb()
        check (seq { for y in 0..4..normal.Height-1 do
                         for x in normal.Width*2/3..4..normal.Width-1 do
                             yield normal.GetPixel(x,y).ToArgb() } |> Seq.contains green |> not)
              "Moving to the effects column kept the alert preview active"
    fill.SelectedIndex <- 1
    (find<SettingsNumberInput> editor "gradientAngle").Value <- 127M
    check (editor.Controls.Find("theme-font",true).Length=0 && editor.Controls.Find("theme-mono",true).Length=0)
          "Theme effects still offer a font override"
    check (editor.Controls.Find("inactiveEdgeAccent",true).Length=0 && (find<SettingsCombo> editor "inactiveStroke-width").Visible)
          "Inactive tabs should offer an outline without an extra indicator toggle"
    let outline = find<SettingsColorInput> editor "activeStroke"
    let width = find<SettingsCombo> editor "activeStroke-width"
    let inactiveOutline = find<SettingsColorInput> editor "inactiveStroke"
    let otherWidth = find<SettingsCombo> editor "inactiveStroke-width"
    check (width.ItemText(0)=tr (List.last Strings.Settings.indicatorStyles) && not outline.Visible && not inactiveOutline.Visible)
          "Disabled outlines should say Off and hide both colour inputs"
    width.SelectedIndex <- 2
    check (outline.Visible && not inactiveOutline.Visible) "Enabling one outline also showed the other colour"
    let originalWidthPosition = width.Left
    chooseSource outline "windows"
    press outline.Picker Keys.Enter
    check (outline.SourceLabel=tr Strings.Themes.systemAccent && not outline.TextBox.Visible &&
           width.Left=originalWidthPosition && width.Left=(find<SettingsCombo> editor "inactiveStroke-width").Left)
          "A linked outline should show its source in the colour field"
    width.SelectedIndex <- 0
    otherWidth.SelectedIndex <- 1
    check (not outline.Visible && inactiveOutline.Visible && width.Left=originalWidthPosition)
          "Turning off a line left its colour visible or moved its width selector"
    width.SelectedIndex <- 2
    otherWidth.SelectedIndex <- 0
    check (outline.Visible && outline.SourceLabel=tr Strings.Themes.systemAccent && not inactiveOutline.Visible)
          "Turning an outline back on forgot its linked colour"
    let indicator = find<SettingsCombo> editor "theme-indicator"
    check (indicator.ItemText(0)=tr (Strings.Themes.fromAppearance (tr Strings.Settings.indicatorStyles.[4])) && indicator.ItemText(5)=tr Strings.Settings.indicatorStyles.[4])
          "An explicit Off should be distinct from inheriting the default"
    for control in [find<SettingsCombo> editor "theme-fill" :> Control; width; otherWidth
                    find<SettingsColorInput> editor "gradientEnd"; find<SettingsNumberInput> editor "gradientAngle"] do
        check (control.Left=indicator.Left && control.Right=indicator.Right) ("Misaligned effect field: "+control.Name)
    indicator.SelectedIndex <- 3
    indicator.SelectedIndex <- 0
    click editor "theme-json-page"
    let json = find<TextBox> editor "theme-json"
    let text = json.Text
    check (json.Visible && not colors.Visible && not effects.Visible && sample.Visible &&
           side.AccessibleName=tr Strings.Themes.preview &&
           json.Parent.Parent.Width=sample.Width && json.Parent.Parent.Bottom<sample.Top)
          "JSON should use both columns and keep the preview in view"
    check (not (text.Contains("\"id\"") || text.Contains("\"category\""))) "Editor JSON exposed local identity"
    let parsed = TabThemeLibrary.validate text |> expect
    let v = parsed.light.Value
    check (v.indicator.IsNone && v.stroke.Value.activeWidth=2 && v.stroke.Value.activeColor=Some (AccentToken WindowsAccent))
          "Editor lost a stroke or Windows token"
    check (not (text.Contains("\"font\""))) "The editor exported a retired font setting"
    check (match v.fill with GradientSpec(_,127.f) -> true | _ -> false) "Angle was not carried to JSON"
    check (text.Contains("#D63691")) "JSON did not include a visual edit"
    json.Text <- text.Replace("#D63691","potato")
    let save = find<Button> editor "theme-save"
    check (not save.Enabled && not (find<Button> editor "theme-json-page").Enabled)
          "Invalid JSON can be saved or lost by switching views"
    json.Text <- text.Replace("#D63691","#2577CD")
    check save.Enabled "Fixing the invalid colour did not enable saving"
    click editor "theme-json-page"
    check (colors.Visible && effects.Visible && side.AccessibleName=tr Strings.Themes.editing &&
           active.TextBox.Text="#2577CD" &&
           (find<SettingsNumberInput> editor "gradientAngle").Value=127M)
          "JSON changes were not reflected in both columns"
    click editor "theme-cancel"
    check (settings.appearance=before && (ThemeRegistry.files()).IsEmpty) "Cancel published a draft"

    use pasted = new TabThemeEditor(settings,None,theme,false,source="{")
    show pasted
    let pasteBox = find<TextBox> pasted "theme-json"
    check (pasteBox.Visible && pasteBox.Text="{" && not (find<Button> pasted "theme-save").Enabled)
          "The import editor discarded malformed input or allowed it to be saved"
    pasteBox.Text <- """{"name":"From JSON","id":"from-json","dark":{"colors":{"activeBg":"#416388"}}}"""
    click pasted "theme-json-page"
    check ((find<SettingsCombo> pasted "theme-variant").SelectedIndex=1 &&
           (find<SettingsColorInput> pasted "activeBg").TextBox.Text="#416388") "Fixing imported JSON left a stale preview"
    key pasted (Keys.Control ||| Keys.S)
    let importedId = pasted.Saved.Value
    let imported = (TabThemeLibrary.tryFile importedId).Value
    check (settings.appearance=ThemeDraft.apply true importedId before &&
           importedId.StartsWith("user-") && imported.definition.name.en="From JSON")
          "Ctrl+S did not apply the imported dark variant"
    TabThemeLibrary.delete settings imported |> expect
    settings.updateAppearance(fun _ -> before)

let testJsonScroll (settings:ISettings) =
    let before = settings.appearance
    settings.updateAppearance(fun s -> {s with mode=DarkTheme})
    Localization.setPreference "en"
    let theme = (ThemeRegistry.tryFind "retro-terminal").Value
    use editor = new TabThemeEditor(settings,None,theme,true,startInJson=true)
    show editor
    let json = find<TextBox> editor "theme-json"
    let vertical = find<SettingsScrollBar> editor "theme-json-vertical"
    let horizontal = find<SettingsScrollBar> editor "theme-json-horizontal"
    let firstLine() = WinUserApi.SendMessage(json.Handle,EditControlMessages.EM_GETFIRSTVISIBLELINE,IntPtr.Zero,IntPtr.Zero).ToInt32()
    let origin() = json.GetPositionFromCharIndex(0).X
    let text = json.Text
    check (vertical.Visible && not horizontal.Visible && json.ClientSize=json.Parent.ClientSize)
          "JSON should show one themed scrollbar and clip both native tracks"
    json.Select(0,0)
    if not SystemInformation.HighContrast then
        let panel = json.Parent.Parent
        use image = render panel
        check (image.GetPixel(panel.Width/2,panel.Height-2).ToArgb()=panel.BackColor.ToArgb())
              "A native scrollbar was painted across the bottom of the dark JSON editor"
    press vertical Keys.Down
    check (firstLine()=1) "The vertical JSON scrollbar did not scroll a line"
    press vertical Keys.End
    check (firstLine()>1) "The vertical JSON scrollbar could not reach the last page"
    press vertical Keys.Home
    json.Select(json.TextLength,0)
    json.ScrollToCaret()
    Application.DoEvents()
    check (firstLine()>1) "Caret navigation did not reveal the end of the draft"
    press vertical Keys.Home
    check (firstLine()=0) "The JSON thumb lost the caret position"
    if SystemInformation.MouseWheelScrollLines<>0 then
        mouse vertical "OnMouseWheel" 2 2 -120
        check (firstLine()>0) "The wheel over the JSON scrollbar did not scroll the text"
        press vertical Keys.Home
        check (firstLine()=0) "The vertical JSON thumb lost the wheel position"
    json.Text <- text.Replace("Retro Terminal",String.replicate 16 "Retro Terminal")
    Application.DoEvents()
    check (vertical.Visible && horizontal.Visible && json.ClientSize=json.Parent.ClientSize)
          "A wide JSON value did not get a horizontal scrollbar"
    let left = origin()
    press horizontal Keys.Right
    check (origin()<left) "Right arrow did not scroll a long JSON line"
    press horizontal Keys.Home
    mouse horizontal "OnMouseDown" (Dpi.scale 5) (horizontal.Height/2) 0
    mouse horizontal "OnMouseMove" (horizontal.Width-1) (horizontal.Height/2) 0
    mouse horizontal "OnMouseUp" (horizontal.Width-1) (horizontal.Height/2) 0
    // The line can overflow by less than one page on a wide display.
    let mutable range = SCROLLINFO(cbSize=Runtime.InteropServices.Marshal.SizeOf<SCROLLINFO>(),fMask=7)
    check (WinUserApi.GetScrollInfo(json.Handle,0,&range) && origin()<left && range.nPos=range.nMax-range.nPage+1)
          (sprintf "Dragging the horizontal thumb stopped at %d (range %d, page %d)" range.nPos range.nMax range.nPage)
    // Embedded PNG strings exceed the 16-bit WM_HSCROLL thumb position limit.
    json.Text <- """{"dark":{"effects":{"fill":"image","imagePng":"DATA"}}}""".Replace("DATA",String('A',16000))
    Application.DoEvents()
    let mutable wideRange = SCROLLINFO(cbSize=Runtime.InteropServices.Marshal.SizeOf<SCROLLINFO>(),fMask=7)
    check (WinUserApi.GetScrollInfo(json.Handle,0,&wideRange)) "Could not read wide horizontal scroll info"
    if wideRange.nMax-wideRange.nPage+1>0xFFFF then
        press horizontal Keys.Home
        mouse horizontal "OnMouseDown" (Dpi.scale 5) (horizontal.Height/2) 0
        mouse horizontal "OnMouseMove" (horizontal.Width-1) (horizontal.Height/2) 0
        mouse horizontal "OnMouseUp" (horizontal.Width-1) (horizontal.Height/2) 0
        Application.DoEvents()
        check (WinUserApi.GetScrollInfo(json.Handle,0,&wideRange) && wideRange.nPos>0xFFFF)
              (sprintf "Dragging past 65535 px wrapped or stalled at %d (range %d, page %d)" wideRange.nPos wideRange.nMax wideRange.nPage)
    json.Text <- "{}"
    Application.DoEvents()
    check (not horizontal.Visible && not vertical.Visible) "Short JSON kept empty scrollbars"
    json.Text <- text
    Application.DoEvents()
    check (vertical.Visible && not horizontal.Visible && firstLine()=0) "Restoring the draft left a stale scroll range"
    editor.Size <- editor.MinimumSize
    click editor "theme-json-page"
    let colors = find<Panel> editor "theme-colors"
    let colorBar = find<SettingsScrollBar> editor "theme-colors-scroll"
    let last = find<SettingsColorInput> editor "accent"
    let rows = last.Parent.Parent
    check (colorBar.Visible && not colors.AutoScroll && rows.Right<=colorBar.Left)
          "Compact colour rows need a themed scroll track clear of the controls"
    check (last.SelectNextControl(null,true,true,true,false) && rows.Top<0 && rows.Top+last.Parent.Bottom<=colors.ClientSize.Height)
          "Keyboard focus did not reveal the last colour row"
    last.OpenPicker()
    Application.DoEvents()
    press last.Picker Keys.Escape
    press colorBar Keys.Home
    check (rows.Top=0) "The colour scrollbar could not return to the top"
    if SystemInformation.MouseWheelScrollLines<>0 then
        mouse colors "OnMouseWheel" 4 4 -120
        waitFor "The colour page did not respond to the mouse wheel" (fun () -> rows.Top<0)
    let fill = find<SettingsCombo> editor "theme-fill"
    let effectBar = find<SettingsScrollBar> editor "theme-effects-scroll"
    fill.SelectedIndex <- 1
    check effectBar.Visible "Gradient controls did not make the compact effects page scrollable"
    press effectBar Keys.End
    check (fill.Parent.Parent.Top<0) "Scrolling did not reveal the lower effects"
    fill.SelectedIndex <- 0
    check (not effectBar.Visible && fill.Parent.Parent.Top=0) "Hidden gradient fields left a stale scroll range"
    click editor "theme-cancel"
    check (editor.Saved.IsNone && settings.appearance={before with mode=DarkTheme}) "Cancel saved an edited JSON draft"
    Localization.setPreference "zh"
    settings.updateAppearance(fun _ -> before)

let checkHighlights (window:Form) picked =
    let table = find<Control> window "theme-table"
    let x = Dpi.scale 5
    use plain = render table
    mouse table "OnMouseMove" (Dpi.scale 16) headingY 0
    use hovered = render table
    let heading = hovered.GetPixel(table.Width/2,headingY)
    let selected = hovered.GetPixel(x,materialY picked)
    check (plain.GetPixel(table.Width/2,headingY)=heading && heading<>selected)
          "Hovering the disclosure arrow made its heading look selected"
    check (hovered.GetPixel(Dpi.scale 16,materialY picked-Dpi.scale 5).ToArgb()=(SettingsColors.current()).accent.ToArgb() &&
           hovered.GetPixel(x,rowY 0)<>selected)
          "The applied theme lost its accent check mark"
    mouse table "OnMouseMove" x (materialY 0) 0
    use overRow = render table
    check (overRow.GetPixel(x,materialY 0)<>selected && overRow.GetPixel(x,materialY picked)=selected)
          "The hovered row and the applied theme share a highlight"

let testRowChoice (owner:Settings) =
    let settings = owner :> ISettings
    let initial = settings.appearance
    // A previously chosen, opposite variant remains active until its row is picked.
    settings.updateAppearance(ThemeDraft.apply true "sunset-gradient")
    let before = settings.appearance
    let original = ThemeService.currentAppearance()
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    let restore = find<Button> gallery "theme-restore"
    let more = find<SettingsCombo> gallery "theme-more"
    check ([for i in 1..4 -> more.ItemText(i)]=List.map tr [Strings.Themes.importFile;Strings.Themes.paste;Strings.Themes.folder;Strings.Themes.reload] &&
           more.SeparatorsBefore=[3] && more.TriggerGlyph.IsSome && more.AccessibleName=tr Strings.Themes.more)
          "The library menu should contain only library actions"
    let checkMenuSize() =
        use menu = more.CreateDropDown().Value
        check (menu.Width>TextRenderer.MeasureText(more.ItemText(1),more.Font).Width && menu.Width>more.Width)
              "A compact More button clipped its menu"
    checkMenuSize()
    check (not restore.Enabled && settings.appearance=before && table.AccessibleName="日落渐变 · 深色")
          "The current theme lost a manual variant"
    press table Keys.Home
    check (table.AccessibleName.StartsWith(tr Strings.Themes.materials)) "A built-in was duplicated in My themes"
    if not SystemInformation.HighContrast then locateCurrent gallery
    check (settings.appearance=before) "Locating the current theme applied a different variant"
    if not SystemInformation.HighContrast then
        use screen = render table
        let resting = (PaletteEditing.original true "sunset-gradient").tabNormalBgColor
        check (table.AccessibleName="日落渐变 · 深色" && table.Focused &&
               (seq {Dpi.scale 37..screen.Height-1} |> Seq.exists(fun y -> screen.GetPixel(table.Width*4/5,y).ToArgb()=resting.ToArgb())))
              "The current-theme link did not reveal the checked row in its actual variant"
    press table Keys.Home
    check (not (find<Button> gallery "theme-expand-all").Enabled) "A new gallery should start fully expanded"
    press table Keys.Home
    if not SystemInformation.HighContrast then
        check ((find<Label> gallery "theme-status").Text.EndsWith("日落渐变 · 深色")) "The footer hid the active override"
    let mutable changes = 0
    use subscription = settings.notifyValue "appearance" (fun _ -> changes <- changes+1)
    mouse table "OnMouseMove" (table.Width*4/5) (materialY 1) 0
    check (changes=0 && settings.appearance=before) "Hovering changed the current theme"
    for x in [Dpi.scale 40;table.Width*2/5;table.Width*4/5] do
        clickAt table x (materialY 1)
        let s = settings.appearance
        check (s.lightPreset="carbon-fiber" && not s.lightPresetDark && s.mode=LightTheme && s.darkPalette=before.darkPalette &&
               restore.Enabled && gallery.Visible && not (ThemeService.currentIsDark()))
              "The name and the whole preview must apply the same theme immediately"
        if not SystemInformation.HighContrast then
            check (ThemeService.currentAppearance().tabNormalBgColor=(PaletteEditing.original false "carbon-fiber").tabNormalBgColor)
                  "Clicking the row did not apply the matching light variant"
    check (changes=1) "Clicking an already applied row repeated settings writes"
    checkHighlights gallery 1
    clickAt table (table.Width*4/5) (materialY 2)
    settings.updateAppearance(fun s -> {s with geometry={s.geometry with height=s.geometry.height+1}})
    Application.DoEvents()
    let size = settings.appearance.geometry
    click gallery "theme-restore"
    check (not restore.Enabled && settings.appearance={before with geometry=size} &&
           ThemeService.currentAppearance().tabEffects=original.tabEffects)
          "Restore lost the original opposite variant or reverted a concurrent layout update"
    locate gallery "sunset-gradient"
    press table Keys.Enter
    Application.DoEvents()
    check (settings.appearance.lightPreset="sunset-gradient" && not settings.appearance.lightPresetDark)
          "Picking the same theme did not switch a manual override back to automatic matching"
    click gallery "theme-close"
    owner.clearCaches()
    check (settings.appearance.lightPreset="sunset-gradient" && not settings.appearance.lightPresetDark)
          "Closing and reloading settings lost an immediately applied theme"
    settings.updateAppearance(fun _ -> {initial with mode=DarkTheme})
    Localization.setPreference "en"
    use dark = new TabThemeGallery(settings)
    show dark
    clickAt (find<Control> dark "theme-table") (Dpi.scale 300) (materialY 1)
    let status = find<Label> dark "theme-status"
    if not SystemInformation.HighContrast then
        check (status.Text.Contains("Carbon Fiber") && status.Width-status.Padding.Horizontal>=TextRenderer.MeasureText(status.Text,status.Font).Width)
              "The current Carbon Fiber variant wrapped in the English footer"
    clickAt (find<Control> dark "theme-table") (Dpi.scale 300) (materialY 2)
    check (settings.appearance.darkPreset="holographic-foil" && settings.appearance.darkPresetDark &&
           settings.appearance.lightPalette=initial.lightPalette && ThemeService.currentIsDark())
          "The row did not automatically apply the dark version in the dark interface"
    checkHighlights dark 2
    if not SystemInformation.HighContrast then
        let current = status.Text
        dark.Run ReloadThemes
        let link = status :?> LinkLabel
        check (link.Text.StartsWith(current) && link.Text.Length>current.Length && link.LinkArea.Length=current.Length)
              "Action feedback replaced the current-theme link"
    let chosen = settings.appearance
    settings.updateAppearance(fun s -> {s with mode=LightTheme})
    Application.DoEvents()
    clickAt (find<Control> dark "theme-table") (Dpi.scale 300) (materialY 1)
    let mixed = settings.appearance
    check (mixed.lightPreset="carbon-fiber" && mixed.darkPreset=chosen.darkPreset && mixed.darkPalette=chosen.darkPalette)
          "Changing interface mode in an open gallery lost the previous profile's choice"
    dark.Close()
    Localization.setPreference "zh"
    check (settings.appearance=mixed) "The window close button cancelled an immediate selection"
    settings.updateAppearance(fun _ -> {initial with mode=SystemTheme})
    let follow = settings.appearance
    use automatic = new TabThemeGallery(settings)
    show automatic
    let list = find<Control> automatic "theme-table"
    clickAt list 30 (materialY 1)
    clickAt list 30 (materialY 2)
    let expected = PaletteEditing.chooseTheme (ThemeService.isDarkFor follow) "holographic-foil" follow
    check (settings.appearance=expected) "System mode retained the first choice in the other profile"
    key automatic (Keys.Control ||| Keys.Z)
    check (settings.appearance=follow) "Undo did not restore both System profiles"
    clickAt list 30 (materialY 1)
    settings.updateAppearance(ThemeDraft.apply false "Ocean")
    Application.DoEvents()
    check (not (find<Button> automatic "theme-restore").Enabled) "An external choice could still be overwritten by Restore"
    automatic.Close()
    settings.updateAppearance(fun _ -> initial)

let testSections (settings:ISettings) =
    let initial = settings.appearance
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    let expand = find<Button> gallery "theme-expand-all"
    let collapse = find<Button> gallery "theme-collapse-all"
    let bar = table.Controls |> Seq.cast<Control> |> Seq.pick (function :? SettingsScrollBar as bar -> Some bar | _ -> None)
    let search = find<TextBox> gallery "theme-search"
    let status = find<LinkLabel> gallery "theme-status"
    check (status.LinkArea.Length>0 && status.LinkColor=(SettingsColors.current()).accentText)
          "The current theme link does not use the link colour"
    check (bar.Visible && search.Visible && search.Parent.Parent=table &&
           gallery.Controls.Find("theme-category",true).Length=0 && gallery.Controls.Find("theme-apply",true).Length=0)
          "The gallery should open with search in the table header"
    check (not expand.Enabled && collapse.Enabled && expand.AccessibleName=tr Strings.Themes.expandAll &&
           collapse.AccessibleName=tr Strings.Themes.collapseAll)
          "A new gallery should show every theme and offer Collapse all"
    click gallery "theme-collapse-all"
    check (not bar.Visible && expand.Enabled && not collapse.Enabled) "Collapse all took more than one click from the initial state"
    clickAt table 35 headingY
    check (expand.Enabled && collapse.Enabled) "Opening one group did not enable both actions"
    click gallery "theme-expand-all"
    check (not expand.Enabled && collapse.Enabled && bar.Visible) "Expand all took more than one click from a mixed state"
    // Walking the list must reach every built-in and Custom without switching pages.
    press table Keys.Home
    check (table.AccessibleName.StartsWith(tr Strings.Themes.materials)) "An empty personal group still showed the current theme"
    let names = ResizeArray<string>()
    let order = [Strings.Themes.materials,8; Strings.Themes.gradients,8; Strings.Themes.styled,16
                 Strings.Themes.vivid,4; Strings.Themes.classic,12; Strings.Themes.editors,8]
    let catalog = ThemeRegistry.all() @ [ThemeDraft.custom initial]
    for label,count in order do
        if names.Count>0 then press table Keys.Down
        check (table.AccessibleName=sprintf "%s  ·  %d" (tr label) count)
              (sprintf "Expected %s with %d rows, found %s" (tr label) count table.AccessibleName)
        for _ in 1..count do
            press table Keys.Down
            check (table.AccessibleDescription="") ("Wrong row count for "+tr label)
            names.Add(table.AccessibleName)
    let first =
        [ "毛玻璃";"碳纤维";"全息银箔";"青瓷釉";"黑金拉丝";"拉丝金属";"木纹";"山湖风景"
          "晨曦渐变";"樱花渐变";"鸢尾渐变";"海湾渐变";"青柠渐变";"月光渐变";"日落渐变";"极光渐变"
          "工程蓝图";"电影胶片";"手绘";"像素风";"便利贴";"水晶";"复古液晶";"缝线"
          "水墨";"Windows 95";"漫画";"磁带";"霓虹";"Magic 卡牌";"高对比度黑白";"复古终端" ]
    check (names.Count=catalog.Length && (first |> List.mapi(fun i name -> names.[i]=name+" · 浅色") |> List.forall id) &&
           (catalog |> List.forall(fun theme -> names |> Seq.exists(fun name -> name.StartsWith(tr theme.name+" · ")))))
          "The active theme should appear exactly once in its own group"
    check (names.[names.Count-9]=tr Strings.Appearance.custom+" · 浅色") "Manual colors should finish the Colors group"
    press bar Keys.Home
    press table Keys.Down
    check (table.AccessibleName=names.[0]) "Down jumped back to an offscreen theme after scrolling to the top"
    press bar Keys.End
    press table Keys.Up
    check (table.AccessibleName=names.[names.Count-1]) "Up ignored the last visible theme after scrolling to the bottom"
    press table Keys.Home
    clickAt table (table.Width/2) headingY
    check (expand.Enabled && table.AccessibleDescription=tr Strings.GroupEditor.expandRow) "The full group heading was not clickable"
    mouseClicks 2 table "OnMouseDown" (table.Width/2) headingY 0
    check (not expand.Enabled && table.AccessibleDescription=tr Strings.GroupEditor.collapseRow)
          "A quick second press on the same heading was ignored"
    clickAt table (Dpi.scale 16) headingY
    mouseClicks 2 table "OnMouseDown" (Dpi.scale 16) (rowY 1+Dpi.scale 32) 0
    check (settings.appearance=initial && table.AccessibleDescription=tr Strings.GroupEditor.expandRow)
          "A second press picked a preview that moved under the collapsed heading"
    press table Keys.Down
    check (table.AccessibleName.StartsWith(tr Strings.Themes.gradients)) "Folding Materials should reveal Gradients"
    ThemeService.notifyChanged()
    Application.DoEvents()
    press table Keys.Home
    check (table.AccessibleDescription=tr Strings.GroupEditor.expandRow) "A repaint reopened a folded group"
    press table Keys.Right
    press table Keys.Down
    check (table.AccessibleName=names.[0]) "Keyboard expansion did not restore the first material"
    press table Keys.Left
    check (table.AccessibleDescription=tr Strings.GroupEditor.expandRow) "Left arrow did not collapse the current group"
    click gallery "theme-expand-all"
    check (not expand.Enabled) "Expand all did not restore the sections"
    // Cache the same preview we will check after the scrollbar disappears.
    locate gallery "blueprint"
    key gallery Keys.Escape
    use withBar = render table
    click gallery "theme-collapse-all"
    check (not collapse.Enabled && not bar.Visible) "Collapsed groups left an empty scroll range"
    // The shorter styles group now has the full width for each preview.
    let headingAt index = headingY+Dpi.scale 32*index
    let styles = headingAt 2
    clickAt table 30 styles
    check (table.AccessibleName.StartsWith(tr Strings.Themes.styled)) "The third heading did not open Special styles"
    let sampleLine() =
        use image = render table
        [| for x in table.Width/3..table.Width-1 -> image.GetPixel(x,rowY 0+Dpi.scale 32*2) |]
    let reopened = sampleLine()
    ThemeService.notifyChanged()
    Application.DoEvents()
    check (reopened=sampleLine()) "A cached preview kept its old width after the scrollbar disappeared"
    clickAt table 30 styles
    clickAt table 30 (headingAt 5)
    press table Keys.Down
    check (table.AccessibleName="Nord · 浅色") "The collapsed editor heading did not open independently"
    locate gallery "Ocean"
    check (table.AccessibleName="蓝色 · 浅色" && expand.Enabled) "Find failed to open just the requested group"
    press table Keys.Down
    check (table.AccessibleName="蓝绿色 · 浅色") "Find filtered other themes instead of jumping in the full list"
    check (tr Strings.Themes.duplicate="复制到我的主题" && tr Strings.Themes.copy="复制主题 JSON")
          "Duplicating a theme and copying JSON need distinct labels"
    for query,label in ["Windows accent","系统色（全部标签）";"Adaptive accent","系统色（活动标签）"] do
        locate gallery query
        check (table.AccessibleName.StartsWith(label)) ("The manager could not find "+query)
    key gallery Keys.Escape
    check (gallery.Visible && search.Visible && search.TextLength=0 && table.Focused) "Escape did not clear Find"
    click gallery "theme-expand-all"
    let mutable scrolls = 0
    bar.changed.Add(fun _ -> scrolls <- scrolls+1)
    if SystemInformation.MouseWheelScrollLines>0 && SystemInformation.MouseWheelScrollLines<=10 then
        let moved n =
            // Home publishes only when the (possibly animated) thumb has left the top.
            waitFor "Wheel input left the gallery at the top" (fun () -> press bar Keys.Home; scrolls=n)
        mouse bar "OnMouseWheel" 4 4 -120
        moved 1
        mouse table "OnMouseWheel" 100 (rowY 1) -60
        mouse table "OnMouseWheel" 100 (rowY 1) -60
        moved 2
        mouse table "OnMouseWheel" 100 (rowY 1) -120
        waitFor "The list failed to move after using Home" (fun () ->
            use image = render bar
            let x = image.Width-Dpi.scale 4
            image.GetPixel(x,Dpi.scale 5)=image.GetPixel(x,0))
        clickAt table (table.Width/2) headingY
        check (expand.Enabled && table.AccessibleName.StartsWith(tr Strings.Themes.materials)) "Clicking the pinned heading selected a sample underneath"
    check (settings.appearance=initial) "Scrolling, finding or folding applied a theme"
    if expand.Enabled then click gallery "theme-expand-all"
    press table Keys.Home
    clickAt table 35 headingY
    clickAt table 35 (headingAt 1)
    clickAt table (table.Width*2/5) (rowY 3+Dpi.scale 32*2)
    check (settings.appearance.lightPreset="pixel" && not settings.appearance.lightPresetDark &&
           settings.appearance.mode=LightTheme) "The pixel art row missed its light variant"
    click gallery "theme-restore"
    check (settings.appearance=initial) "Folding a section broke Restore"
    click gallery "theme-close"

let testMatchingPreviews (settings:ISettings) =
    let initial = settings.appearance
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    clickAt table 40 headingY
    for dark in [false;true] do
        settings.updateAppearance(fun s -> {s with mode=if dark then DarkTheme else LightTheme})
        Application.DoEvents()
        if dark then checkPreview table true "one-dark"
        press table Keys.Home
        for ids in
            [ ["sketch";"high-contrast-mono";"retro-terminal";"vivid-orange";"vivid-sky";"vivid-red";"vivid-green"]
              ["Accent";"adaptive-accent"]
              ["nord";"dracula";"gruvbox";"tokyo-night";"one-dark";"github"] ] do
            for id in ids do
                locate gallery id
                key gallery Keys.Escape
                checkPreview table dark id
                press table Keys.Enter
                Application.DoEvents()
                let prefs = settings.appearance
                check (ThemePresets.keyForProfile dark prefs=id && ThemePresets.variantForProfile dark prefs=dark &&
                       ThemePresets.profile dark prefs=(ThemeRegistry.resolveVariant dark id).Value)
                      ("The applied variant did not match the preview for "+id)
            if not SystemInformation.HighContrast then
                let original = settings.getValue "activeTabIndicator"
                let selected = table.AccessibleName
                let pixels() =
                    use image = render table
                    [|for y in 0..image.Height-1 -> image.GetPixel(image.Width*2/5,y).ToArgb()|]
                let plain = pixels()
                settings.setValue("activeTabIndicator",box "Outline")
                Application.DoEvents()
                check (table.AccessibleName=selected && pixels()<>plain) "Gallery cached a preview from before the outline change"
                settings.setValue("activeTabIndicator",original)
                Application.DoEvents()
                check (pixels()=plain) "A temporary outline changed the theme itself"
    click gallery "theme-restore"
    check (settings.appearance={initial with mode=DarkTheme}) "Restoring the paired selections changed interface mode"
    click gallery "theme-close"
    settings.updateAppearance(fun _ -> initial)

let testGallery (settings:ISettings) =
    let initial = settings.appearance
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    let search = find<TextBox> gallery "theme-search"
    key gallery Keys.F5
    locate gallery "no such theme 4835"
    check (search.Focused && not (tryKey gallery Keys.F2)) "An empty find result could be edited"
    ThemeService.notifyChanged()
    Application.DoEvents()
    check (table.AccessibleName=tr Strings.Themes.noneFound && not (tryKey gallery Keys.F2))
          "A refresh turned an empty find result into a selection"
    key gallery Keys.Escape
    check (table.AccessibleName<>tr Strings.Themes.noneFound && (find<Label> gallery "theme-status").Text<>tr Strings.Themes.noneFound)
          "Closing an empty search left stale feedback"
    key gallery (Keys.Control ||| Keys.F)
    search.Text <- "NorD"
    check (table.AccessibleName="Nord · "+tr Strings.Appearance.light) "Find missed light Nord"
    checkPreview table false "nord"
    press table Keys.Down
    press table Keys.Down
    check (table.AccessibleName="Solarized · "+tr Strings.Appearance.light) "Keyboard navigation skipped an editor theme"
    search.Text <- "渐变"
    check (table.AccessibleName="晨曦渐变 · 浅色") "Find missed the first gradient pair"
    search.Text <- "Moonlight"
    check (table.AccessibleName="月光渐变 · 浅色" && settings.appearance=initial) "Finding a theme applied it or missed another language"
    search.Text <- "Nord"
    press search Keys.Enter
    Application.DoEvents()
    let light = settings.appearance
    check (light.lightPreset="nord" && not light.lightPresetDark && light.mode=LightTheme && not (ThemeService.currentIsDark()) &&
           light.darkPreset=initial.darkPreset && light.darkPalette=initial.darkPalette)
          "Choosing Nord changed the interface or the other profile"
    if not SystemInformation.HighContrast then
        check (ThemeService.currentAppearance().tabNormalBgColor=(PaletteEditing.original false "nord").tabNormalBgColor)
              "Light Nord did not reach the real tab strip"
    click gallery "theme-close"
    use again = new TabThemeGallery(settings)
    show again
    let reopened = find<Control> again "theme-table"
    check (reopened.AccessibleName="Nord · "+tr Strings.Appearance.light &&
           not (find<Button> again "theme-expand-all").Enabled)
          "Reopening with Nord should show all groups"
    press reopened Keys.Left
    key again Keys.F5
    ThemeService.notifyChanged()
    Application.DoEvents()
    check (reopened.AccessibleName.StartsWith(tr Strings.Themes.editors) &&
           reopened.AccessibleDescription=tr Strings.GroupEditor.expandRow)
          "Reloading reopened the manually folded active section"
    settings.updateAppearance(ThemeDraft.apply false "Ocean")
    Application.DoEvents()
    check (reopened.AccessibleName="蓝色 · 浅色") "An external selection did not open Colors"
    settings.updateAppearance(fun _ -> light)
    Application.DoEvents()
    check (reopened.AccessibleName="Nord · 浅色") "A new selection did not reopen Editors"
    click again "theme-close"

    settings.updateAppearance(fun s -> {s with mode=DarkTheme})
    use opposite = new TabThemeGallery(settings)
    show opposite
    locate opposite "Ocean"
    let samples = find<Control> opposite "theme-table"
    checkPreview samples true "Ocean"
    press samples Keys.Space
    Application.DoEvents()
    let dark = settings.appearance
    check (dark.darkPreset="Ocean" && dark.darkPresetDark && dark.mode=DarkTheme && ThemeService.currentIsDark() &&
           dark.lightPreset="nord" && not dark.lightPresetDark && dark.lightPalette=light.lightPalette)
          "The automatic dark selection changed the other profile or the interface"
    click opposite "theme-close"

    // A launcher can hide the first native window even when Form.Visible is true.
    let work = (Screen.FromPoint Cursor.Position).WorkingArea
    TabThemeWindows.show null settings BrowseThemes
    Application.DoEvents()
    use standalone = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? TabThemeGallery as g -> Some g | _ -> None)
    check (work.Contains standalone.Bounds &&
           abs(standalone.Left-work.Left-(work.Width-standalone.Width)/2)<=2 &&
           abs(standalone.Top-work.Top-(work.Height-standalone.Height)/2)<=2)
          (sprintf "Standalone gallery opened at %A instead of the centre of %A" standalone.Bounds work)
    check ((find<Control> standalone "theme-table").AccessibleName="蓝色 · "+tr Strings.Appearance.dark &&
           not (find<Button> standalone "theme-expand-all").Enabled)
          "Reopening with dark Ocean should show all groups"
    let native = OS().windowFromHwnd(standalone.Handle)
    check native.isVisible "The standalone theme command opened an invisible gallery"
    native.hide()
    check (not native.isVisible) "Could not simulate a hidden native window"
    TabThemeWindows.show null settings BrowseThemes
    Application.DoEvents()
    check (native.isVisible && standalone.Visible) "The theme command failed to show the existing hidden gallery"
    click standalone "theme-close"

let testThemeDropdown (settings:ISettings) =
    let columns w h = SettingsChoiceList.FitColumns(3,42,Size(w,h),Size(200,30))
    check (columns 380 800=1 && columns 520 660=2 && columns 830 420=3 && columns 830 330=4)
          "The theme grid ignored a narrow or short work area"
    // An unusually large library can still need vertical scrolling.
    let overflowing() =
        let list = new SettingsChoiceList(columns=2,BorderStyle=BorderStyle.None,IntegralHeight=false,
                                          DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Dpi.scale 30)
        use frame = new SettingsListFrame(list,Size=Size(Dpi.scale 420,Dpi.scale 180))
        frame.Handle |> ignore
        list.Items.AddRange(Array.init 101 (fun i -> box (string i)))
        list.SelectedIndex <- 100
        let last = list.GetItemRectangle 100
        check (last.Left>0 && last.Top+list.Top>=0 && last.Bottom+list.Top<=frame.Height && list.Top<0)
              "The end of the second theme column was unreachable"
        list.SelectedIndex <- list.Rows
        check (list.Top=0 && (list.GetItemRectangle list.Rows).Top=0) "A column change scrolled past the first row"
    overflowing()
    let before = settings.appearance
    for language,dark in ["en",true;"zh",false] do
        Localization.setPreference language
        settings.updateAppearance(fun s -> {s with mode=if dark then DarkTheme else LightTheme}
                                           |> PaletteEditing.chooseTheme dark "Default")
        use form = new Form(ClientSize=Size(Dpi.scale 845,Dpi.scale 810),Font=SettingsUi.bodyFont())
        let view = AppearanceView() :> ISettingsView
        form.Controls.Add(view.control)
        SettingsUi.apply form
        show form
        let preset = find<SettingsCombo> form "palette-preset"
        let coding = find<SettingsCombo> form "tab-color-mode"
        let left (c:Control) = c.PointToScreen(Point.Empty).X
        check (left preset=left coding) (sprintf "Short theme and colour coding are misaligned in %s (%d, %d)" language (left preset) (left coding))
        // Cover both an immediate click and a menu opened after the UI goes idle.
        if dark then
            for _ in 1..8 do Application.RaiseIdle(EventArgs.Empty)
        let openMenu() =
            let popup = preset.CreateDropDown().Value
            popup.Show(popup.Location)
            Application.DoEvents()
            let host (i:int) = (popup.Items.[i] :?> ToolStripControlHost).Control
            let input = (host 0).Controls.[0] :?> TextBox
            let frame = host 1 :?> SettingsListFrame
            input.Focus() |> ignore
            popup,input,frame.List
        let popup,input,list = openMenu()
        let area = Screen.FromControl(popup).WorkingArea
        let itemRows (grid:SettingsChoiceList) =
            [for i in 0..grid.Items.Count-1 do if not (grid.IsHeading i) then yield i]
        let themeIndex id = ThemeRegistry.all() |> List.findIndex(fun theme -> theme.id=id)
        let rowFor (grid:SettingsChoiceList) id =
            let name = preset.ItemText(themeIndex id)
            itemRows grid |> List.find(fun row -> string grid.Items.[row]=name)
        let headers =
            [for i in 0..list.Items.Count-1 do
                 if list.IsHeading i && string list.Items.[i]<>"" then yield string list.Items.[i]]
            |> List.distinct
        let order =
            [Strings.Themes.personal;Strings.Themes.materials;Strings.Themes.gradients;Strings.Themes.styled
             Strings.Themes.vivid;Strings.Themes.classic;Strings.Themes.editors] |> List.map tr
        let manualRow = list.Items.IndexOf(tr Strings.Appearance.custom)
        let allTabs,activeTab =
            if language="en" then "Windows (all tabs)","Windows (active tab)"
            else "系统色（全部标签）","系统色（活动标签）"
        check (preset.ItemText(themeIndex "Accent")=allTabs && preset.ItemText(themeIndex "adaptive-accent")=activeTab &&
               rowFor list "adaptive-accent"=rowFor list "Accent"+1)
              "The two Windows themes should be adjacent and say which tabs change"
        check (headers=order && string list.Items.[1]="Aurora Studio" && string list.Items.[2]="Terminal Studio" &&
               manualRow>list.Items.IndexOf(tr Strings.Themes.classic) && manualRow<list.Items.IndexOf(tr Strings.Themes.editors) &&
               list.SelectedIndex=rowFor list "Default" &&
               (itemRows list |> List.map(fun row -> string list.Items.[row]))=
                 (preset.GridGroups |> List.collect snd |> List.map preset.ItemText))
              "The dropdown does not follow the gallery or lost its selected theme"
        check (preset.PreferredColumns=3 && (area.Width<Dpi.scale 800 || list.Columns>=3) &&
               (itemRows list).Length=preset.ItemColors.Length && area.Contains(popup.Bounds))
              (sprintf "Theme menu does not fit %A: %A, %d columns" area popup.Bounds list.Columns)
        check (list.ClientSize.Height=list.Height && list.ClientSize.Width=list.Width)
              "A native scrollbar took room from the theme grid"
        if area.Width>=Dpi.scale 800 && area.Height>=Dpi.scale 540 then
            check (list.Height<=list.Parent.ClientSize.Height) "The built-in themes should fit without scrolling"
        let centreOf (grid:SettingsChoiceList) i =
            let r = grid.GetItemRectangle i
            Point(r.Left+r.Width/2,r.Top+r.Height/2)
        let centre = centreOf list
        let pointAt grid row =
            let pt = centreOf grid row
            mouse grid "OnMouseMove" pt.X pt.Y 0
        for i in 0..list.Items.Count-1 do
            let cell = list.GetItemRectangle i
            check (cell.Top=i%list.Rows*list.ItemHeight && list.ClientRectangle.Contains cell &&
                   list.IndexFromPoint(centre i)=i)
                  (sprintf "Theme %d was clipped or misplaced: %A in %A, %d rows" i cell list.ClientRectangle list.Rows)
        if not SystemInformation.HighContrast then
            use painted = render list
            let swatch id =
                let cell = list.GetItemRectangle(rowFor list id)
                let height = Dpi.scale 16
                Rectangle(cell.Left+Dpi.scale 12,cell.Top+(cell.Height-height)/2,Dpi.scale preset.ItemGlyphWidth,height)
            let sample id x =
                let box = swatch id
                painted.GetPixel(box.Left+Dpi.scale x,box.Top+box.Height/2)
            for id in ["high-contrast-mono";"retro-terminal"] do
                let box = swatch id
                let stroke = (snd (ThemeRegistry.resolveVariant dark id).Value).stroke.Value
                let edge (expected:Color) x y =
                    let c = painted.GetPixel(x,y)
                    let near a b = abs(int a-int b)<=15
                    check (near c.R expected.R && near c.G expected.G && near c.B expected.B)
                          (sprintf "%s outline missing at %d,%d: %A instead of %A" id (x-box.Left) (y-box.Top) c expected)
                let split = box.Left+box.Width*3/5
                for y in box.Top..box.Bottom-1 do
                    edge stroke.activeColor.Value (split-1) y
                let middle = box.Top+box.Height/2
                edge (painted.GetPixel(split+Dpi.scale 3,middle)) split middle
                for x,ink in [box.Left,stroke.activeColor.Value;box.Right-1,stroke.inactiveColor.Value] do
                    edge ink x (box.Top+box.Height/2)
                    let mid = if x=box.Left then x+Dpi.scale 8 else x-Dpi.scale 6
                    edge ink mid box.Top
                    edge ink mid (box.Bottom-1)
            let carbon = sample "carbon-fiber" 8
            check (int carbon.R>int carbon.G+80 && carbon<>sample "carbon-fiber" 27)
                  "The carbon swatch lost its red active surface or its resting colour"
            let gradient = [for x in 3..17 -> (sample "sunset-gradient" x).ToArgb()] |> Set.ofList
            check (gradient.Count>6) "The gradient sample collapsed to a single colour"
            if dark then
                use cue = render input
                let contrast =
                    seq { for x in Dpi.scale 4..cue.Width/2 do
                              for y in 0..cue.Height-1 do yield TextContrast.ratio (cue.GetPixel(x,y)) input.BackColor }
                    |> Seq.max
                check (contrast>=3.) "The search hint disappeared against the dark menu"
        let preview = find<TabPreview> form "tab-preview"
        let pixels() =
            use image = render preview
            let bounds = preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)
            [|for x in bounds.Left+Dpi.scale 10..bounds.Right-Dpi.scale 10 do
                  yield image.GetPixel(x,bounds.Top+Dpi.scale 5).ToArgb()|]
        let original = settings.appearance
        let normal = pixels()
        let hoverRed grid =
            pointAt grid (rowFor grid "vivid-red")
            if not SystemInformation.HighContrast then
                let red = (PaletteEditing.original dark "vivid-red").tabActiveBgColor
                check (Array.contains (red.ToArgb()) (pixels())) "Hovering did not preview the highlighted theme"
            check (settings.appearance=original) "Hovering a theme changed live settings"
        hoverRed list
        // Moving between choices must not pull the distant selection into each repaint.
        do
            let repaints = ResizeArray<Rectangle>()
            use _ = list.Invalidated.Subscribe(fun e -> repaints.Add(e.InvalidRect))
            let next = rowFor list "frosted-glass"
            pointAt list next
            check (repaints.Contains(list.GetItemRectangle next) &&
                   not (repaints.Contains(list.GetItemRectangle list.SelectedIndex)))
                  "An unrelated selected cell was repainted on every hover"
        pointAt list 0
        let heading = centre 0
        mouse list "OnMouseClick" heading.X heading.Y 0
        check (popup.Visible && pixels()=normal && settings.appearance=original) "A heading previewed or selected a theme"
        hoverRed list
        mouse list "OnMouseLeave" 0 0 0
        check (pixels()=normal) "A preview outlived the pointer"
        if list.MultiColumn then
            list.SelectedIndex <- 1
            press input Keys.Right
            check (list.SelectedIndex=list.Rows+1 && not (list.IsHeading list.SelectedIndex))
                  "Right did not move to the next theme column"
            press input Keys.Left
            check (list.SelectedIndex=1) "Left did not return to the first theme column"
        hoverRed list
        for query,label in ["Windows accent",allTabs;"Adaptive accent",activeTab;"Windows 强调色",allTabs;"自适应强调色",activeTab] do
            input.Text <- query
            check (list.Items.Count=1 && string list.Items.[0]=label) ("Theme search lost "+query)
        input.Text <- "no-such-theme"
        check (list.Items.Count=0 && pixels()=normal) "An empty search retained a theme or its preview"
        input.Text <- "vivid"
        check (list.Items.Count=4) "A filtered grid kept headings or empty cells"
        pointAt list 1
        check (settings.appearance=original) "Hover in filtered results applied a theme"
        press input Keys.Escape
        Application.DoEvents()
        check (not popup.Visible && pixels()=normal && settings.appearance=original) "Escape kept a temporary theme"
        let popup,input,list = openMenu()
        input.Text <- "frosted-glass"
        check (list.Items.Count=1 && list.SelectedIndex=0 && list.IndexFromPoint(centreOf list 0)=0)
              "The grid did not narrow to the matching theme ID"
        press input Keys.Enter
        Application.DoEvents()
        check (not popup.Visible && ThemePresets.keyForProfile dark settings.appearance="frosted-glass")
              "The filtered menu applied the wrong theme"
        let next,field,grid = openMenu()
        field.Text <- "gradient"
        field.Clear()
        let at = grid.GetItemRectangle(rowFor grid "github")
        mouse grid "OnMouseClick" (at.Left+at.Width/2) (at.Top+at.Height/2) 0
        check (not next.Visible && preset.SelectedIndex=themeIndex "github" &&
               ThemePresets.keyForProfile dark settings.appearance="github") "A click in the last column chose another theme"
        if not SystemInformation.HighContrast then
            let edge() =
                use image = render preset
                image.GetPixel(image.Width/2,1)
            // The synthetic key bypasses Windows input processing. Set keyboard cues
            // on the focused control after the popup closes and keep them on for both paints.
            WinUserApi.SendMessage(preset.Handle,0x0128,IntPtr(0x10002),IntPtr.Zero) |> ignore
            let mouseEdge = edge()
            press preset Keys.Down
            check (preset.Focused && edge()<>mouseEdge) "Mouse selection kept the keyboard ring or keyboard navigation hid it"
    settings.updateAppearance(fun _ -> before)

let testBuiltinEditing (settings:ISettings) =
    let before = settings.appearance
    let id = "celadon-gradient"
    let basis = (TabThemeBuiltins.tryFind id).Value
    let current() = (ThemeRegistry.tryFind id).Value
    let savedIds() = ThemeRegistry.all() |> List.map(fun theme -> theme.id)
    let order = savedIds()
    let apply = PaletteEditing.chooseTheme true id
    settings.updateAppearance(fun s -> apply {s with mode=DarkTheme})
    let quick = Color.FromArgb(8,87,67)
    settings.updateAppearance(PaletteEditing.edit true (fun p -> {p with tabNormalBgColor=quick}))
    let initial = ThemeDraft.current true settings.appearance
    let prefs = settings.appearance
    let indicatorBefore = settings.getValue "activeTabIndicator"
    settings.setValue("activeTabIndicator",box "Side")
    use dialog = new TabThemeEditor(settings,None,initial,true,editBuiltin=true)
    show dialog
    let name = find<TextBox> dialog "theme-name"
    let variants = find<SettingsCombo> dialog "theme-variants"
    let active = find<SettingsColorInput> dialog "activeBg"
    check (name.Text=tr basis.name && not name.Enabled && not variants.Enabled &&
           active.AccessibleName.Contains(tr Strings.Themes.startColor)) "A direct edit lost its identity or gradient label"
    check ((find<SettingsColorInput> dialog "inactiveBg").TextBox.Text=SettingsHex.format quick)
          "The direct editor did not include quick edits"
    let ink = find<SettingsColorInput> dialog "accent"
    ink.TextBox.Text <- "#006F99"
    check ((find<SettingsColorInput> dialog "activeStroke").SourceLabel=tr Strings.Themes.followAccent)
          "An automatic outline did not identify its inherited colour"
    (find<SettingsCombo> dialog "theme-fill").SelectedIndex <- 0
    let indicator = find<SettingsCombo> dialog "theme-indicator"
    let sample = find<Control> dialog "theme-preview"
    let follows style =
        indicator.SelectedIndex=0 && indicator.Enabled &&
        indicator.ItemText(0)=tr (Strings.Themes.fromAppearance (tr Strings.Settings.indicatorStyles.[style]))
    check (follows 2) "The editor should display the inherited side bar and allow a local change"
    use marked = render sample
    indicator.SelectedIndex <- 5
    use plain = render sample
    if not SystemInformation.HighContrast then
        check (seq {for y in 0..plain.Height-1 do for x in 0..Dpi.scale 36 -> plain.GetPixel(x,y)<>marked.GetPixel(x,y)}
               |> Seq.exists ((=) true)) "An explicit Off in the editor did not suppress a global side bar"
    click dialog "theme-json-page"
    let off = (find<TextBox> dialog "theme-json").Text |> TabThemeLibrary.validate |> expect
    check (off.dark.Value.indicator=Some "Off" && settings.getValue "activeTabIndicator"=box "Side")
          "A local Off changed the default or was lost in JSON"
    click dialog "theme-json-page"
    settings.setValue("activeTabIndicator",box "Outline")
    Application.DoEvents()
    check (indicator.SelectedIndex=5 && indicator.Enabled) "Appearance overrode a local Off"
    indicator.SelectedIndex <- 0
    check (follows 3) "The inherited option did not restore the latest default"
    settings.setValue("activeTabIndicator",box "Off")
    Application.DoEvents()
    check (follows 4) "An inherited Off was confused with an explicit local Off"
    indicator.SelectedIndex <- 3
    settings.setValue("activeTabIndicator",box "Outline")
    Application.DoEvents()
    check (indicator.SelectedIndex=3 && indicator.Enabled) "Changing the default overrode a local side bar"
    settings.setValue("activeTabIndicator",indicatorBefore)
    click dialog "theme-json-page"
    let json = find<TextBox> dialog "theme-json"
    let content = json.Text
    check (not (content.Contains("\"id\"") || content.Contains("\"category\""))) "Local identity leaked into editor JSON"
    json.Text <- content.Replace(tr basis.name,"Other")
    check (not (find<Button> dialog "theme-save").Enabled) "A pasted name could rename a built-in"
    json.Text <- content
    click dialog "theme-json-page"
    check (active.AccessibleName=tr Strings.Settings.tabActiveBgColor.caption)
          "A solid fill still claimed to edit a gradient"
    // In a non-English UI, pasting the canonical English export of a built-in must stay valid.
    let priorLocale = Localization.current()
    Localization.setPreference "zh"
    try
        use zhEditor = new TabThemeEditor(settings,None,basis,true,editBuiltin=true)
        show zhEditor
        click zhEditor "theme-json-page"
        let zhJson = find<TextBox> zhEditor "theme-json"
        let zhName = find<TextBox> zhEditor "theme-name"
        zhJson.Text <- TabThemeJson.share basis
        check ((find<Button> zhEditor "theme-save").Enabled && zhName.Text=tr basis.name)
              "Canonical English built-in JSON was rejected under a localized UI"
        zhJson.Text <- (TabThemeJson.share basis).Replace(basis.name.en,"Other")
        check (not (find<Button> zhEditor "theme-save").Enabled)
              "A localized built-in editor allowed renaming via JSON"
    finally Localization.setPreference priorLocale
    check (settings.appearance=prefs && current()=basis) "Editing published an unsaved change"
    click dialog "theme-save"
    let revision = (ThemeRegistry.tryOverride id).Value
    let valid() =
        let current = current()
        let p,e = ThemePresets.profile true settings.appearance
        check (savedIds()=order && current.name=basis.name && current.category=basis.category &&
               current.light=basis.light && current.dark.Value.fill=SolidSpec && (TabThemeLibrary.tryFile id).IsNone &&
               settings.appearance.darkPreset=id && settings.appearance.lightPreset=before.lightPreset &&
               p.tabNormalBgColor.ToArgb()=quick.ToArgb() && e.indicator=Some "Side" &&
               e.accentColor |> Option.exists(fun c -> SettingsHex.format c="#006F99"))
              "A saved override changed the catalogue, variant, name or active appearance"
        check (PaletteEditing.isEdited true settings.appearance id && not (PaletteEditing.isEdited false settings.appearance id)
               && not (settings.appearance.presetEdits.ContainsKey(ThemePresets.editKey true id)) &&
               not (revision.source.Contains("\"light\""))) "An edit was not confined to its variant"
    valid()
    check (TabThemeLibrary.reload settings=0) "Built-in edit was rejected on reload"
    valid()
    let shared = TabThemeJson.share (current())
    let import() =
        use editor = new TabThemeEditor(settings,None,TabThemeLibrary.validate shared |> expect,true,startInJson=true)
        show editor
        click editor "theme-save"
        let key = editor.Saved.Value
        check (settings.appearance.darkPreset=key) "Saving an imported theme did not apply it"
        (TabThemeLibrary.tryFile key).Value
    let copy1,copy2 = import(),import()
    check (copy1.definition.id<>copy2.definition.id && copy1.definition.id<>id &&
           copy1.definition.name.en<>copy2.definition.name.en && copy1.definition.dark=(current()).dark &&
           copy2.definition.light=(current()).light) "Repeated imports reused an identity or lost a version"
    TabThemeLibrary.delete settings copy1 |> expect
    TabThemeLibrary.delete settings copy2 |> expect
    settings.updateAppearance apply
    check (TabThemeLibrary.export revision.path basis=Result.Error ThemeFileChanged)
          "Export overwrote a managed built-in override"
    let outside = revision.source + " "
    File.WriteAllText(revision.path,outside)
    check (TabThemeLibrary.saveBuiltin settings (Some revision) basis=Result.Error ThemeFileChanged &&
           File.ReadAllText revision.path=outside) "Restore discarded an outside edit"
    check (TabThemeLibrary.reload settings=0) "An edited file could not be refreshed"
    settings.updateAppearance(PaletteEditing.edit true (fun p -> {p with tabTextColor=Color.Pink}))
    TabThemeLibrary.saveBuiltin settings (ThemeRegistry.tryOverride id) basis |> expect
    check (not (File.Exists revision.path) && current()=basis &&
           not (PaletteEditing.isEdited true settings.appearance id) &&
           settings.appearance.darkPreset=id && ThemePresets.profile true settings.appearance=ThemeRegistry.resolve true basis.dark.Value)
          "Restore failed to remove the saved override and quick edit together"
    settings.updateAppearance(fun _ -> before)

let testManagement (settings:ISettings) =
    let before = settings.appearance
    let add id name =
        let theme = (ThemeRegistry.tryFind id).Value
        TabThemeLibrary.save settings None {theme with name=Localization.literal name} |> expect
    let aurora = add "aurora-gradient" "Aurora Studio"
    let terminal = add "retro-terminal" "Terminal Studio"
    testThemeDropdown settings
    Localization.setPreference "en"
    settings.updateAppearance(fun s -> {s with mode=DarkTheme} |> PaletteEditing.chooseTheme true "carbon-fiber")
    let original = settings.appearance
    use gallery = new TabThemeGallery(settings)
    show gallery
    let table = find<Control> gallery "theme-table"
    let bar = table.Controls |> Seq.cast<Control> |> Seq.pick (function :? SettingsScrollBar as b -> Some b | _ -> None)
    let x = table.Width-bar.Width-Dpi.scale 20
    let pencilX,copyX = x-Dpi.scale 64,x-Dpi.scale 32
    let menu = find<SettingsCombo> gallery "theme-row-menu"
    let menuActions() = [for i in 1..4 -> menu.ItemText(i)]
    key gallery (Keys.Shift ||| Keys.F10)
    check (menu.AccessibleName="Carbon Fiber" && menuActions()=["Edit";"Copy to My themes";"Copy theme JSON";"Export theme…"] &&
           menu.SeparatorsBefore=[3]) "The keyboard menu did not target the focused built-in"
    menu.OpenDropDown()
    Application.DoEvents()
    press table Keys.Home
    check (gallery.Text="Manage themes" && table.AccessibleName="My themes  ·  2" &&
           not (find<Button> gallery "theme-expand-all").Enabled) "Saved themes are not first in a fully expanded manager"
    let library = find<Panel> gallery "theme-library-actions"
    let centre name =
        let button = find<Button> gallery name
        table.PointToClient(button.PointToScreen(Point(button.Width/2,button.Height/2)))
    let buttonPositions() = ["theme-new";"theme-more";"theme-expand-all";"theme-collapse-all"] |> List.map centre
    let positions = buttonPositions()
    check (library.Parent=table && library.Bottom<Dpi.scale 37 &&
           (positions |> List.pairwise |> List.forall(fun (a,b) -> a.X<b.X && a.Y=b.Y)))
          "The four library actions should line up in the fixed header"
    press table Keys.End
    check (buttonPositions()=positions) "Library actions moved when My themes scrolled away"
    press table Keys.Home
    check (gallery.Controls.Find("theme-edit",true).Length=0) "The footer still repeats the row pencil"
    let checkIcons y expected =
        use image = render table
        let visible cx =
            let r = Dpi.scale 10
            let background = image.GetPixel(cx-r,y-r)
            seq { for i in cx-r..cx+r do for j in y-r..y+r -> image.GetPixel(i,j) }
            |> Seq.exists ((<>) background)
        check ((visible pencilX,visible x)=expected && visible copyX=fst expected) (sprintf "Unexpected row icons at %d" y)
    let lines = SystemInformation.MouseWheelScrollLines
    if lines>0 && lines<=10 then
        // Send a move between wheel frames without pumping the timer. The final
        // hover must use this new point even if the mouse never moves again.
        let send name cx y delta =
            let handler = typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            handler.Invoke(table,[|box (MouseEventArgs(MouseButtons.None,0,cx,y,delta))|]) |> ignore
        let delta = 60/lines
        let travel = delta*lines*Dpi.scale 18/120
        let y = rowY 1-travel
        send "OnMouseWheel" (Dpi.scale 55) (rowY 0) -delta
        send "OnMouseMove" pencilX y 0
        if SystemInformation.UIEffectsEnabled then
            checkIcons (rowY 1) (false,false)
        waitFor "Wheel scrolling did not restore the latest row actions" (fun () -> table.Cursor=Cursors.Hand)
        checkIcons y (true,true)
        press table Keys.Home
        Application.DoEvents()
    let editRow cx y name title =
        let mutable opened = None
        let cancel() =
            Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? TabThemeEditor as d -> Some d | _ -> None)
            |> Option.iter(fun editor ->
                opened <- Some((find<TextBox> editor "theme-name").Text,editor.Text)
                click editor "theme-cancel")
        mouse table "OnMouseMove" cx y 0
        clickAt table cx y
        // The modal is posted after MouseUp, once the row has released capture.
        gallery.BeginInvoke(Action(fun () -> gallery.BeginInvoke(Action cancel) |> ignore)) |> ignore
        mouse table "OnMouseUp" cx y 0
        check (opened=Some(name,(tr title).TrimEnd('…'))) (sprintf "Expected editor for %s, got %A" name opened)
        check (settings.appearance=original && table.AccessibleName.StartsWith("My themes"))
              "Opening a row editor applied the theme or moved the keyboard cursor"
    let builtinY = rowY 2+Dpi.scale 32
    let carbonY = builtinY+Dpi.scale 47
    mouse table "OnMouseMove" x carbonY 0
    checkIcons carbonY (true,false)
    editRow pencilX carbonY "Carbon Fiber" Strings.Themes.edit
    checkIcons (rowY 0) (false,false)
    mouse table "OnMouseMove" x (rowY 0) 0
    checkIcons (rowY 0) (true,true)
    checkIcons (rowY 1) (false,false)
    editRow pencilX (rowY 0) "Aurora Studio" Strings.Themes.edit
    mouse table "OnMouseMove" (Dpi.scale 55) builtinY 0
    checkIcons (rowY 0) (false,false)
    checkIcons builtinY (true,false)
    mouse table "OnMouseMove" x builtinY 0
    check (table.Cursor=Cursors.Default) "The empty Delete column still advertised an action"
    clickAt table x builtinY
    mouse table "OnMouseUp" x builtinY 0
    check (settings.appearance=original && table.AccessibleName.StartsWith("My themes"))
          "Clicking the blank Delete column applied a built-in theme"
    editRow pencilX builtinY "Frosted Glass" Strings.Themes.edit
    check ((ThemeRegistry.files()).Length=2 && (ThemeRegistry.tryOverride "frosted-glass").IsNone)
          "Cancelling a built-in edit unexpectedly wrote a theme"
    mouse table "OnMouseMove" x (rowY 0) 0
    let confirm name accept action =
        let mutable prompted = None
        let answer() =
            let dialog = Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? SettingsAlertDialog as d -> Some d | _ -> None)
            dialog |> Option.iter(fun d ->
                prompted <- Some d.Text
                (if accept && d.Text=name then d.AcceptButton else d.CancelButton).PerformClick())
        // The row posts the confirmation after releasing mouse capture.
        gallery.BeginInvoke(Action(fun () -> gallery.BeginInvoke(Action answer) |> ignore)) |> ignore
        action()
        Application.DoEvents()
        check (prompted=Some name) (sprintf "Expected confirmation for %s, got %A" name prompted)
    let release() = mouse table "OnMouseUp" x (rowY 0) 0
    let glass = (TabThemeBuiltins.tryFind "frosted-glass").Value
    let edited = {glass with dark=Some {glass.dark.Value with indicator=Some "Bar"}}
    TabThemeLibrary.saveBuiltin settings None edited |> expect
    Application.DoEvents()
    mouse table "OnMouseMove" x builtinY 0
    checkIcons builtinY (true,true)
    let hint cx y =
        mouse table "OnMouseMove" cx y 0
        Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun w -> w.GetType().Name="SettingsHelpPopup" && w.Visible)
    let pencil,copy,reset = hint pencilX builtinY,hint copyX builtinY,hint x builtinY
    check (pencil.IsSome && copy.IsSome && reset.IsSome && not pencil.Value.Visible && not copy.Value.Visible && reset.Value.Visible)
          "Hovering across Edit, Duplicate and Restore did not replace the hint"
    check ((hint x (rowY 0)).IsSome && not reset.Value.Visible && (hint (Dpi.scale 64) (rowY 0)).IsNone)
          "Hovering from Restore to Delete or leaving the glyph kept the wrong hint"
    let duplicate name =
        ThemeRegistry.files() |> List.find(fun f -> f.definition.name.en=name)
    clickAt table copyX builtinY
    mouse table "OnMouseUp" copyX builtinY 0
    let glassCopy = duplicate "Frosted Glass (2)"
    check (glassCopy.definition.dark=edited.dark && glassCopy.definition.light=edited.light &&
           table.AccessibleName.StartsWith("Frosted Glass (2)") && settings.appearance=original)
          "One click on Duplicate lost edits, changed the applied theme or opened the editor"
    TabThemeLibrary.delete settings glassCopy |> expect
    Application.DoEvents()
    let restoreGlass accept =
        clickAt table x builtinY
        confirm "Frosted Glass" accept (fun () -> mouse table "OnMouseUp" x builtinY 0)
    restoreGlass false
    check ((ThemeRegistry.tryOverride glass.id).IsSome) "Cancelling restore lost an edit"
    restoreGlass true
    mouse table "OnMouseMove" x builtinY 0
    checkIcons builtinY (true,false)
    check ((ThemeRegistry.tryOverride glass.id).IsNone && settings.appearance=original && File.Exists aurora.path)
          "Restoring another row applied it or deleted a saved theme"
    // Repeated clicks at fixed coordinates must keep targeting the same files.
    for index,file in [1,terminal;1,terminal;0,aurora;1,terminal] do
        clickAt table (Dpi.scale 55) (rowY index)
        check (settings.appearance.darkPreset=file.definition.id && table.AccessibleName.StartsWith(file.definition.name.en))
              "Choosing a theme moved a personal row under the pointer"
    let selected = settings.appearance
    mouseButton MouseButtons.Right 1 table "OnMouseUp" (Dpi.scale 45) (rowY 0) 0
    check (menu.AccessibleName="Aurora Studio" && menu.ItemText(5)=tr Strings.Themes.remove &&
           table.AccessibleName.StartsWith("Terminal Studio") && settings.appearance=selected)
          "Right-clicking a different theme applied it or acted on the keyboard selection"
    menu.OpenDropDown()
    menu.Choose(2)
    Application.DoEvents()
    let second = duplicate "Aurora Studio (2)"
    check (second.definition.id<>aurora.definition.id && second.definition.dark=aurora.definition.dark &&
           File.Exists second.path && settings.appearance=selected && table.AccessibleName.StartsWith("Aurora Studio (2)"))
          "Duplicate from a row menu must create an independent file without applying it"
    key gallery (Keys.Control ||| Keys.D)
    let third = duplicate "Aurora Studio (3)"
    check (third.path<>second.path && settings.appearance=selected && third.definition.light=aurora.definition.light)
          "Duplicating the focused copy should number a new theme and leave the active one alone"
    TabThemeLibrary.delete settings third |> expect
    TabThemeLibrary.delete settings second |> expect
    Application.DoEvents()
    click gallery "theme-restore"
    check (settings.appearance=original) "Duplicating interrupted undo of the selection"
    clickAt table x (rowY 0)
    mouse table "OnMouseUp" (Dpi.scale 40) (rowY 0) 0
    check (File.Exists aurora.path && settings.appearance=original) "Dragging off Delete applied or removed a theme"
    clickAt table x (rowY 0)
    confirm "Aurora Studio" false release
    check (File.Exists aurora.path && settings.appearance=original) "Cancel removed a file or applied the row"
    clickAt table x (rowY 0)
    confirm "Aurora Studio" true release
    check (not (File.Exists aurora.path) && File.Exists terminal.path && settings.appearance=original)
          "Deleting an unused theme changed the selected theme"
    clickAt table (Dpi.scale 55) (rowY 0)
    check (settings.appearance.darkPreset=terminal.definition.id) "The remaining personal theme did not apply"
    check (table.AccessibleName.StartsWith("Terminal Studio")) "Focus lost the newly selected file"
    press table Keys.Home
    check (table.AccessibleName="My themes  ·  1") "The active user theme appeared twice"
    press table Keys.Down
    confirm "Terminal Studio" true (fun () -> key gallery Keys.Delete)
    check (not (File.Exists terminal.path) && settings.appearance.darkPreset="Default") "Delete did not restore the default"
    press table Keys.Home
    check (table.AccessibleName.StartsWith("Materials") && library.Visible && buttonPositions()=positions)
          "Deleting the last file left a duplicate built-in or moved the library actions"
    press table Keys.Down
    check (table.AccessibleName.StartsWith("Frosted Glass")) "A shortcut displaced the first material"
    let fallback = settings.appearance
    key gallery (Keys.Control ||| Keys.D)
    let firstCopy = duplicate "Frosted Glass (2)"
    check (table.AccessibleName.StartsWith(firstCopy.definition.name.en) && settings.appearance=fallback &&
           buttonPositions()=positions) "The first copy moved the header or changed the applied theme"
    press table Keys.Home
    check (table.AccessibleName="My themes  ·  1") "Copy did not bring back My themes"
    TabThemeLibrary.delete settings firstCopy |> expect
    Application.DoEvents()
    if not SystemInformation.HighContrast then
        locateCurrent gallery
        check (table.AccessibleName.StartsWith("Default")) "The current link missed the fallback after deleting a file"
        press table Keys.Left
        check (table.AccessibleName.StartsWith("Colors")) "The current link should reveal the original group"
        locateCurrent gallery
        check (table.AccessibleName.StartsWith("Default")) "The current link did not reopen a folded group"
    locate gallery "图片"
    check (table.AccessibleName.StartsWith("Mountain Lake")) "The image example lost its translated search label"
    locate gallery ThemePresets.customKey
    check (table.AccessibleName.StartsWith("Manual colors")) "The manual palette lost its search key"
    press table Keys.Left
    check (table.AccessibleName.StartsWith("Colors")) "Manual colors appeared among files"
    click gallery "theme-close"
    Localization.setPreference "zh"
    settings.updateAppearance(fun _ -> before)

/// Exercise the real Appearance entry and the modal editor without using the
/// machine's clipboard or sending input outside the test desktop.
let testAppearance (owner:Settings) =
    let settings = owner :> ISettings
    settings.updateAppearance(fun s -> {s with mode=LightTheme})
    let original = settings.appearance
    use form = new Form(ClientSize=Size(Dpi.scale 845,Dpi.scale 810),Font=SettingsUi.bodyFont())
    let view = AppearanceView() :> ISettingsView
    form.Controls.Add(view.control)
    SettingsUi.apply form
    show form
    let browse = find<Button> form "browse-themes"
    let preset = find<SettingsCombo> form "palette-preset"
    check (browse.Visible && browse.Enabled) "Theme gallery was not reachable from Appearance"
    check (preset.Parent=browse.Parent && preset.Right<browse.Left && preset.Visible && preset.ItemGlyph.IsSome)
          "The theme picker and gallery should share one row with a live colour sample"
    settings.updateAppearance(PaletteEditing.chooseTheme false "Ocean")
    Application.DoEvents()
    let input key = find<SettingsColorInput> form key
    for key in ["tabTextColor";"tabActiveBgColor";"tabHighlightBgColor";"tabNormalBgColor"] do
        let field = input key
        for source in ["fixed";"windows";"adaptive"] do pickerSource field source |> ignore
        check (field.Picker.Controls.Find(key+"-auto",true).Length=0) "Unexpected automatic source in Appearance"
    let active = input "tabActiveBgColor"
    chooseSource active "windows"
    press active.Picker Keys.Enter
    let text = input "tabTextColor"
    chooseSource text "adaptive"
    press text.Picker Keys.Enter
    owner.clearCaches()
    Application.DoEvents()
    let checkLinked() =
        check (active.SourceLabel=tr Strings.Themes.systemAccent && text.SourceLabel=tr Strings.Themes.adaptiveAccent &&
               PaletteEditing.colorToken false active.Name settings.appearance=AccentToken WindowsAccent &&
               PaletteEditing.colorToken false text.Name settings.appearance=AccentToken AdaptiveAccent)
              "A quick accent link did not survive a settings reload"
    checkLinked()
    let draft = ThemeDraft.current false settings.appearance |> TabThemeJson.share |> TabThemeLibrary.validate |> expect
    for accent,adaptive in [Color.Blue,Color.Yellow;Color.Green,Color.Red] do
        let p,_ = TabTheme.resolve false accent adaptive draft.light.Value
        check (p.tabActiveBgColor=accent && p.tabTextColor=adaptive) "A quick edit became fixed in the exported theme"
    click form "swap-colors"
    check (PaletteEditing.colorToken false "tabNormalBgColor" settings.appearance=AccentToken WindowsAccent)
          "Swapping colours left the active source behind"
    click form "swap-colors"
    checkLinked()
    chooseSource active "fixed"
    press active.Picker Keys.Enter
    check (active.SourceLabel="" && active.TextBox.Text=SettingsHex.format (SystemAccent.chosen()))
          "Pinning an identical shade remained linked to the Windows accent"
    click form "reset-colors"
    check ((ThemePresets.sources false "Ocean" settings.appearance).IsEmpty) "Resetting a palette kept its links"
    settings.updateAppearance(fun _ -> original)
    Application.DoEvents()
    check (form.Controls.Find("tab-font",true).Length=0 && form.Controls.Find("tab-text-bold",true).Length>0 &&
           (SettingsCatalog.all |> List.forall(fun item -> item.id<>"tab-font")))
          "Appearance must keep text weight without offering a font picker"
    settings.updateAppearance(PaletteEditing.chooseTheme false "retro-terminal")
    Application.DoEvents()
    let selectedSwatch() =
        let size = preset.ItemGlyphSize
        use image = new Bitmap(size.Width,size.Height)
        use g = Graphics.FromImage image
        preset.ItemGlyph.Value preset.SelectedIndex g (Rectangle(Point.Empty,size)) Color.Black
        image.GetPixel(size.Width/4,size.Height/2).ToArgb()
    let lightTerminal = selectedSwatch()
    if not SystemInformation.HighContrast then
        check (ThemeService.currentAppearance().tabEffects.font=MonospaceFont) "Retro Terminal lost its fixed-width face"
    settings.updateAppearance(fun _ -> original)
    Application.DoEvents()
    let indicator = find<SettingsCombo> form "active-tab-indicator"
    let shape = find<SettingsCombo> form "tabStyle"
    check (indicator.Parent.Parent=shape.Parent.Parent && indicator.Parent.Top>=shape.Parent.Bottom)
          "The indicator should sit below Tab style"
    let index = indicator.SelectedIndex
    let mark =
        match (SettingsCatalog.find "active-tab-indicator").binding with
        | Choice(_,keys,_) ->
            check (keys=["Edge";"Bar";"Side";"Outline";"Off"]) "The default cannot refer back to the theme"
            List.findIndex ((=) "Outline") keys
        | _ -> failwith "Missing indicator choice"
    check (indicator.ItemText(mark)="描边") "The active outline has no label"
    indicator.SelectedIndex <- mark
    Application.DoEvents()
    check (settings.getValue "activeTabIndicator"=box "Outline" && settings.appearance=original)
          "The Appearance dropdown changed the selected theme instead of its outline"
    settings.updateAppearance(fun s -> {s with mode=DarkTheme} |> PaletteEditing.chooseTheme true "retro-terminal")
    SettingsUi.apply form
    Application.DoEvents()
    let preview = find<TabPreview> form "tab-preview"
    if not SystemInformation.HighContrast then
        check (selectedSwatch()<>lightTerminal) "A cached preview survived a change of colour mode"
        let appearance = ThemeService.currentAppearance().scaled
        let bounds = preview.TabBounds(appearance.tabHeight)
        let borders() =
            use image = render preview
            let ink = appearance.tabEffects.stroke.Value
            let count (color:Color) =
                // The upper edge lies above the icons and text.
                [bounds.Top..bounds.Top+Dpi.scale 3]
                |> List.map(fun y ->
                    [bounds.Left..bounds.Right-1]
                    |> List.sumBy(fun x -> if image.GetPixel(x,y).ToArgb()=color.ToArgb() then 1 else 0))
                |> List.max
            count ink.activeColor.Value,count ink.inactiveColor.Value
        let active,idle = borders()
        check (active>Dpi.scale 50 && idle>active) "Outline hid Terminal's other two frames"
        for choice,name in [0,"edge";2,"side";4,"off"] do
            indicator.SelectedIndex <- choice
            Application.DoEvents()
            check (borders()=(active,idle)) ("The indicator changed Terminal's borders: "+name)
    settings.updateAppearance(fun _ -> original)
    SettingsUi.apply form
    indicator.SelectedIndex <- index
    Application.DoEvents()
    let normalCount = preset.ItemColors.Length
    settings.updateAppearance(PaletteEditing.chooseTheme false "minimal-outline")
    owner.clearCaches()
    Application.DoEvents()
    check (preset.Text=tr Strings.Appearance.minimalOutline && preset.ItemColors.Length=normalCount+1 &&
           (snd (ThemePresets.profile false settings.appearance)).stroke.Value.activeWidth=2)
          "The original Minimal Outline theme must keep its name and strokes after an upgrade"
    settings.updateAppearance(PaletteEditing.chooseTheme false "underline")
    owner.clearCaches()
    Application.DoEvents()
    let underline = tr Strings.Appearance.underline
    check (settings.appearance.lightPreset="underline" && preset.Text=underline && preset.ItemColors.Length=normalCount+1)
          "The retired Underline preset must stay visible for existing selections"
    // An offset owner distinguishes centring on Settings from centring on the desktop.
    let work = (Screen.FromControl form).WorkingArea
    form.Location <- Point(work.Left+max 0 ((work.Width-form.Width)*2/3),work.Top+max 0 ((work.Height-form.Height)/2))
    Application.DoEvents()
    click form "browse-themes"
    let gallery = form.OwnedForms |> Array.pick(function :? TabThemeGallery as gallery -> Some gallery | _ -> None)
    let x = form.Left+(form.Width-gallery.Width)/2 |> min (work.Right-gallery.Width) |> max work.Left
    let y = form.Top+(form.Height-gallery.Height)/2 |> min (work.Bottom-gallery.Height) |> max work.Top
    check (work.Contains gallery.Bounds && abs(gallery.Left-x)<=2 && abs(gallery.Top-y)<=2)
          (sprintf "Gallery %A was not centred over Settings %A on %A" gallery.Bounds form.Bounds work)
    check (gallery.Size=Size(min work.Width form.Width,min work.Height form.Height))
          "The manager did not match the Settings window"
    gallery.Location <- work.Location
    let moved = gallery.Location
    click form "browse-themes"
    check (form.OwnedForms.Length=1 && gallery.Location=moved) "A second click moved or duplicated the gallery"
    let table = find<Control> gallery "theme-table"
    check (table.AccessibleName.StartsWith(underline)) "The gallery lost the selected legacy theme"
    locate gallery "nord"
    press (find<TextBox> gallery "theme-search") Keys.Enter
    Application.DoEvents()
    locate gallery "underline"
    check (settings.appearance.lightPreset="nord" && table.AccessibleName=tr Strings.Themes.noneFound &&
           preset.ItemColors.Length=normalCount) "Switching themes left the retired preset in a picker"
    key gallery Keys.Escape
    click gallery "theme-restore"
    check (settings.appearance.lightPreset="underline" && preset.Text=underline && table.AccessibleName.StartsWith(underline))
          "Restore could not bring back the retired preset"
    settings.updateAppearance(fun _ -> original)
    Application.DoEvents()
    locate gallery "sunset-gradient"
    let mutable edited = false
    gallery.BeginInvoke(Action(fun () ->
        let editor = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? TabThemeEditor as editor -> Some editor | _ -> None)
        try
            (find<TextBox> editor "theme-name").Text <- "晚霞"
            (find<SettingsCombo> editor "theme-variant").SelectedIndex <- 1
            (find<SettingsNumberInput> editor "gradientAngle").Value <- 45M
            click editor "theme-save"
            edited <- editor.Saved.IsSome
        finally if editor.Visible then editor.Close())) |> ignore
    gallery.Run SaveThemeAs
    check (edited && gallery.Visible && not gallery.IsDisposed && table.AccessibleName="晚霞 · 深色" &&
           (find<TextBox> gallery "theme-search").TextLength=0)
          "Save should keep the manager open with the applied theme selected"
    let file = (TabThemeLibrary.tryFile settings.appearance.lightPreset).Value
    check (preset.Text="晚霞" && browse.AccessibleDescription.StartsWith(PaletteEditing.variantLabel true preset.Text) &&
           browse.AccessibleDescription.Contains(tr Strings.Themes.tryEffects))
          "Appearance did not follow the newly saved theme"
    click gallery "theme-close"
    check gallery.IsDisposed "The user could not close the manager after saving"
    // A fresh gallery follows the owner's new position and stays on screen.
    let small = Size(min work.Width (Dpi.scale 500),min work.Height (Dpi.scale 400))
    form.Bounds <- Rectangle(Point(work.Right-small.Width,work.Bottom-small.Height),small)
    Application.DoEvents()
    click form "browse-themes"
    use mine = form.OwnedForms |> Array.pick(function :? TabThemeGallery as g -> Some g | _ -> None)
    check (work.Contains mine.Bounds && abs(mine.Right-work.Right)<=2 && abs(mine.Bottom-work.Bottom)<=2)
          (sprintf "Reopened gallery %A did not stay by the owner at the edge of %A" mine.Bounds work)
    let saved = find<Control> mine "theme-table"
    check (saved.AccessibleName="晚霞 · 深色") "The copy lost its active dark variant"
    press saved Keys.Left
    check (saved.AccessibleName.StartsWith(tr Strings.Themes.personal)) "A saved gradient escaped My themes"
    click mine "theme-close"
    check (settings.appearance.geometry=original.geometry && settings.appearance.darkPreset=original.darkPreset &&
           settings.appearance.mode=LightTheme && settings.appearance.lightPresetDark)
          "Applying a dark copy changed the layout, interface, or other profile"
    owner.clearCaches()
    check (TabThemeLibrary.reload settings=0) "Saved theme did not load"
    check ((ThemeDraft.current false settings.appearance).name.en="晚霞" && settings.appearance.lightPresetDark)
          "Reloading lost a Unicode theme name or its selected variant"
    if not SystemInformation.HighContrast then
        match ThemeService.currentAppearance().tabEffects.fill with
        | GradientFill(_,45.0f) -> ()
        | _ -> failwith "The real tab strip did not receive the edited gradient"
    TabThemeLibrary.delete settings file |> expect
    settings.updateAppearance(fun _ -> original)
    Application.DoEvents()
    check (preset.Text<>"晚霞") "The quick picker kept a deleted theme"

let testLayout (settings:ISettings) =
    let theme = (ThemeRegistry.tryFind "minimal-outline").Value
    for language in ["en";"uk";"ja"] do
        Localization.setPreference language
        use editor = new TabThemeEditor(settings,None,theme,false)
        show editor
        editor.Size <- editor.MinimumSize
        let sample = find<Control> editor "theme-preview"
        let effects = find<Control> editor "theme-effects"
        let indicator = find<SettingsCombo> editor "theme-indicator"
        let defaultStyle =
            match (SettingsCatalog.find "active-tab-indicator").binding with
            | Choice(_,keys,_) -> keys |> List.findIndex (fun key -> box key=settings.getValue "activeTabIndicator")
            | _ -> failwith "Missing active indicator"
        let style = tr Strings.Settings.indicatorStyles.[defaultStyle]
        check (indicator.SelectedIndex<>0 || indicator.PreferredLabelWidth<=indicator.Width || indicator.Text.StartsWith(style))
              ("The effective indicator was cut off in "+language)
        let colors = find<Control> editor "theme-colors"
        check (colors.Visible && effects.Visible && colors.Right<effects.Left && colors.Top=effects.Top &&
               colors.Bottom=effects.Bottom && effects.Bottom<sample.Top && sample.Left=colors.Left &&
               sample.Right=effects.Right && sample.Bottom<(find<Button> editor "theme-save").Top)
              ("Compact editor overlapped controls in "+language)
        let cancel = find<Button> editor "theme-cancel"
        let save = find<Button> editor "theme-save"
        check (editor.Controls.Find("theme-save-apply",true).Length=0 && editor.CancelButton=cancel &&
               save.Left-cancel.Right=Dpi.scale 8 && cancel.Top=save.Top && save.Right=effects.Right)
              ("Cancel and save actions are misplaced in "+language)
        use gallery = new TabThemeGallery(settings)
        show gallery
        gallery.Size <- gallery.MinimumSize
        let actions =
            ["theme-new";"theme-more";"theme-restore"]
            |> List.map (find<Button> gallery)
        let status = find<Label> gallery "theme-status"
        let close = find<Button> gallery "theme-close"
        check (actions |> List.forall(fun button ->
                   button.Width=button.Height && not (String.IsNullOrEmpty button.AccessibleName)))
              ("The library lost an icon label in "+language)
        check (actions.[0].Parent=actions.[1].Parent && actions.[0].Right<actions.[1].Left &&
               actions.[2].Top=close.Top && actions.[2].Height=close.Height &&
               status.Right<actions.[2].Left && actions.[2].Right<close.Left &&
               status.Width-status.Padding.Horizontal>=TextRenderer.MeasureText("Current · Carbon Fiber · Dark",status.Font).Width)
              ("Too little room for the current theme in "+language)
        locate gallery "sunset-gradient"
        let box = (find<TextBox> gallery "theme-search").Parent
        check (box.Visible && box.Bottom<Dpi.scale 37 && box.Right<actions.[0].Parent.Left && box.Left>Dpi.scale 100)
              ("Find overlapped the header in "+language)
        if language="en" && not SystemInformation.HighContrast then
            (find<TextBox> gallery "theme-search").Text <- "retro-terminal"
            use table = render (find<Control> gallery "theme-table")
            // The preview must keep its text in a narrow window, including the monospace theme.
            let ink = (ThemeRegistry.resolveVariant false "retro-terminal").Value |> snd |> fun fx -> fx.activeTextColor.Value
            let hasText y =
                seq {table.Width/3..table.Width-1} |> Seq.exists(fun x -> table.GetPixel(x,y).ToArgb()=ink.ToArgb())
            check (seq {0..table.Height-1} |> Seq.exists hasText) "Narrowing the gallery hid the sample titles"
    Localization.setPreference "zh"

let testLibrary (owner:Settings) =
    let settings = owner :> ISettings
    let folder = TabThemeLibrary.folder settings.path
    let theme = (ThemeRegistry.tryFind "Ocean").Value
    let draft = {theme with name=Localization.literal "深海 blue"}
    let key id = ChoiceShortcut.key SettingRows.presetId id
    check ((Commands.byShortcut (key theme.id)).IsSome) "No built-in theme shortcut"
    let file = TabThemeLibrary.save settings None draft |> expect
    let id = file.definition.id
    let path = file.path
    check (id<>theme.id && Path.GetDirectoryName path=folder && Directory.GetFiles(folder).Length=1)
          "A copy did not get its own file and ID under the selected settings directory"
    check (file.definition.category=UserTheme && file.source=File.ReadAllText(path)) "A copy was not stored as a user theme"
    check (TabThemeLibrary.save settings None draft=Result.Error DuplicateThemeName) "A duplicate name was silently accepted"
    let shortcut = key id
    let alternate = key (ThemeRegistry.alternateKey id)
    check ((Commands.byShortcut shortcut).IsSome) "A new theme cannot be assigned a shortcut until restart"
    check ((Commands.byShortcut alternate).IsSome) "A paired theme did not expose its other variant"
    let command = (Commands.byShortcut shortcut).Value
    command.run IntPtr.Zero |> ignore
    check (settings.appearance.darkPreset=id) "A direct theme command did not apply its preset"
    let before = settings.appearance
    let custom = before.darkCustomPalette
    settings.updateAppearance(PaletteEditing.edit true (fun p -> {p with tabActiveBgColor=Color.FromArgb(19,21,27)}))
    let edited = ThemeDraft.fromTheme settings.appearance file.definition
    let actual,_ = ThemeRegistry.resolve true edited.dark.Value
    check (actual.tabActiveBgColor.ToArgb()=Color.FromArgb(19,21,27).ToArgb()) "Sharing forgot a quick edit"
    let renamed = {edited with name=Localization.literal "Deep blue"}
    let revision = TabThemeLibrary.save settings (Some file) renamed |> expect
    check (path=revision.path && revision.definition.id=id) "Rename changed a filename or broke the stable key"
    check (not (settings.appearance.presetEdits.ContainsKey(ThemePresets.editKey true id))) "Saving a revision left an override behind"
    check ((Commands.byShortcut shortcut).Value.text.caption.en.Contains("Deep blue")) "The shortcut still shows the old name"
    check (TabThemeLibrary.save settings (Some file) draft=Result.Error ThemeFileChanged) "An old editor overwrote a newer revision"
    let output = Path.Combine(Path.GetDirectoryName settings.path,"export.json")
    TabThemeLibrary.export output revision.definition |> expect
    let shared = File.ReadAllText output
    let parsed = TabThemeLibrary.validate shared |> expect
    check (not (shared.Contains("\"id\"") || shared.Contains("\"category\"")) &&
           shared=TabThemeJson.share revision.definition && TabThemeJson.share parsed=shared &&
           revision.source.Contains(id) && not ((TabThemeLibrary.exportName revision.definition).Contains(id)))
          "Export leaked local metadata or changed the saved definition"
    check (TabThemeLibrary.export revision.path draft=Result.Error ThemeFileChanged) "Export overwrote a managed file"
    let manual = Color.FromArgb(22,44,98)
    settings.updateAppearance(PaletteEditing.edit true (fun p -> {p with tabNormalBgColor=manual}))
    let changed = revision.source.Replace("#13151B","#A208E1")
    File.WriteAllText(path,changed)
    check (TabThemeLibrary.delete settings revision=Result.Error ThemeFileChanged) "Deletion ignored an external edit"
    check (TabThemeLibrary.save settings (Some revision) renamed=Result.Error ThemeFileChanged) "Saving clobbered a file edited outside the app"
    File.WriteAllText(Path.Combine(folder,"broken.json"),"{")
    File.WriteAllText(Path.Combine(folder,"reserved.json"),TabThemeJson.serialize theme)
    File.WriteAllText(Path.Combine(folder,"zzz-duplicate.json"),changed)
    File.WriteAllText(Path.Combine(folder,"oversized.json"),String(' ',256*1024+1))
    File.WriteAllText(Path.Combine(folder,"unrelated.txt"),"leave me alone")
    let skipped = TabThemeLibrary.reload settings
    check (skipped=4 && (ThemeRegistry.files()).Length=1) (sprintf "Library did not isolate bad or duplicate files (%d)" skipped)
    owner.clearCaches()
    check (settings.appearance.darkPreset=id && (PaletteEditing.activePalette true settings.appearance).tabActiveBgColor.ToArgb()=Color.FromArgb(162,8,225).ToArgb())
          "Reading preferences again masked an external theme revision"
    check ((PaletteEditing.activePalette true settings.appearance).tabNormalBgColor.ToArgb()=manual.ToArgb())
          "Reloading an unrelated colour from a user file lost an explicit quick edit"
    let updated = (TabThemeLibrary.tryFile id).Value
    // A reader that does not share deletion used to fail this replacement
    // intermittently on machines indexing a newly loaded library.
    use reader = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)
    let release = Threading.Tasks.Task.Run(fun () ->
        Threading.Thread.Sleep(50)
        reader.Dispose())
    let oneSide = TabThemeLibrary.save settings (Some updated) {updated.definition with dark=None} |> expect
    release.Wait()
    check (Directory.GetFiles(folder,"*.tmp").Length=0) "A transient sharing violation left a temporary file behind"
    check (settings.appearance.darkPreset="Default" && (ThemeRegistry.tryForProfile true id).IsNone)
          "Saving a theme without its selected dark side left an invalid selection"
    check ((Commands.byShortcut alternate).IsNone) "A one-sided file kept its unavailable variant shortcut"
    use gallery = new TabThemeGallery(settings)
    show gallery
    locate gallery id
    check ((find<Control> gallery "theme-table").AccessibleName="Deep blue · 浅色")
          "The gallery did not preview the sole variant of a user theme"
    press (find<TextBox> gallery "theme-search") Keys.Enter
    Application.DoEvents()
    click gallery "theme-close"
    check (settings.appearance.darkPreset=id && not settings.appearance.darkPresetDark && settings.appearance.mode=DarkTheme)
          "Could not choose the sole light version while keeping the dark interface"
    TabThemeLibrary.delete settings oneSide |> expect
    check (not (File.Exists path) && settings.appearance.darkPreset="Default" && settings.appearance.darkPresetDark &&
           settings.appearance.darkCustomPalette=custom && settings.appearance.lightPreset=before.lightPreset)
          "Deletion did not fall back safely"
    check ((Commands.byShortcut shortcut).IsNone) "A deleted theme retained its shortcut command"
    check (File.Exists(Path.Combine(folder,"unrelated.txt"))) "Deleting a theme removed an unrelated file"

let testImageFill() =
    // A bicubic downsample must not pick up pixels outside the selected rectangle.
    use large = new Bitmap(2800,200)
    let area = Rectangle(50,25,2700,150)
    using (Graphics.FromImage large) (fun g ->
        g.Clear(Color.Red)
        g.FillRectangle(Brushes.Lime,area))
    let trimmed = TabImage.Crop(large,area)
    use stream = new MemoryStream(Convert.FromBase64String trimmed.Png)
    use pngImage = new Bitmap(stream)
    for x in [0;pngImage.Width/2;pngImage.Width-1] do
        for y in [0;pngImage.Height/2;pngImage.Height-1] do
            check (pngImage.GetPixel(x,y).ToArgb()=Color.Lime.ToArgb()) "Pixels outside the crop leaked into the saved theme"
    // Three bands make a repeated, misaligned or stretched image easy to distinguish.
    use bands = new Bitmap(720,40)
    using (Graphics.FromImage bands) (fun g ->
        for i,brush in List.indexed [Brushes.Red;Brushes.Lime;Brushes.Blue] do
            g.FillRectangle(brush,i*240,0,240,40))
    let picture = TabImage.Crop(bands,Rectangle(Point.Empty,bands.Size))
    let basis = (ThemeRegistry.tryFind "Default").Value
    let variant dark layout =
        let original = if dark then basis.dark.Value else basis.light.Value
        {original with fill=ImageSpec(picture,layout)}
    let pair = {basis with light=Some(variant false AcrossStrip);dark=Some(variant true EachTab)}
    let portable = TabThemeJson.share pair
    let parsed = TabThemeLibrary.validate portable |> expect
    check (parsed.light.Value.fill=pair.light.Value.fill && parsed.dark.Value.fill=pair.dark.Value.fill &&
           TabThemeJson.share parsed=portable && portable.Contains(picture.Png) &&
           not (portable.Contains("\"category\"") || portable.Contains("\"id\""))) "An image changed in a portable theme"
    let png = Convert.FromBase64String picture.Png
    let fake = Array.copy png
    fake.[16] <- 1uy
    for bad in ["not a PNG";picture.Png+" ";Convert.ToBase64String(fake);Convert.ToBase64String(png.[0..32])] do
        let invalid = portable.Replace(picture.Png,bad)
        check (TabThemeLibrary.validate invalid=Result.Error(InvalidThemeField "light.effects.imagePng"))
              "An invalid embedded image reached the renderer"
    let unbounded = """{"dark":{"effects":{"fill":"image","imagePng":"LOCATION"}}}"""
    let oversized = TabThemeLibrary.validate (unbounded.Replace("LOCATION",String('A',120156)))
    check (oversized=Result.Error(InvalidThemeField "dark.effects.imagePng")) "A theme exceeded its image allocation"
    let lake = (TabThemeBuiltins.tryFind "mountain-lake").Value
    let lakeJson = TabThemeJson.share lake
    let shared = TabThemeLibrary.validate lakeJson |> expect
    check (lakeJson.Contains("imageSidePng") && shared.light.Value.fill=lake.light.Value.fill &&
           shared.dark.Value.fill=lake.dark.Value.fill) "Sharing Mountain Lake lost its side images"
    let invalidSide = lakeJson.Replace("\"imageSidePng\": \"","\"imageSidePng\": \"!")
    check (TabThemeLibrary.validate invalidSide=Result.Error(InvalidThemeField "light.effects.imageSidePng"))
          "An invalid side image reached the renderer"
    // The default application icon has different transparent margins across Windows versions.
    use square = new Bitmap(16,16)
    using (Graphics.FromImage square) (fun g -> g.Clear(Color.Red))
    use icon = GroupIconFile.fromBitmap square
    let info : TabDisplayInfo =
        { tint=None; colorStyle="Stripe"; bgColor=None; numberBadge=None; activeIndicator="Off"; closeButton="Never"
          selected=false; stack=None; pinnedStack=false; text=""; textFont=SystemFonts.DefaultFont
          textBrush=SystemBrushes.MenuText; icon=icon; tagDots=[]; splitOwner=IntPtr.Zero; splitTrail=None; isPinned=false }
    let strip dark layout : TabStripSprite<int> =
        let palette,effects = ThemeRegistry.resolve dark (variant dark layout)
        let geometry = {Theme.defaultGeometry with height=31;maxWidth=180;style=JoinedTabs;indentNormal=0;overlap=0}
        let high = Theme.resolveWith dark true true geometry palette effects
        check (high.tabEffects.fill=SolidFill) "System contrast mode kept a photo"
        {tabs=Map2(List2([1,info;2,info;3,info])); lorder=List2([1;2;3]); zorder=List2([1;2;3])
         size=Sz(910,31); slide=None; direction=TabUp; alignment=TabCenter; onlyIcons=false; transparent=true
         appearance=Theme.resolveWith dark false true geometry palette effects
         held=None; expandedRow=None; columnReveal=None; position=None; rowSlide=None
         showAddButton=false; reserveAddButton=false; buttonScreen=None; windowRight=None
         visibleSpan=None; centerShift=0.0; blocked=[]; dock=TabDockTop; scrollOffset=0; scrollExpansion=0.0f
         hover=None; captured=None}
    if not SystemInformation.HighContrast then
        for dark in [false;true] do
            let baseRow = strip dark AcrossStrip
            let palette,effects = ThemeRegistry.resolveVariant dark "mountain-lake" |> Option.get
            let image = match effects.fill with ImageFill(img,AcrossStrip,_) -> img | _ -> failwith "Missing panorama"
            let appearance = Theme.resolveWith dark false true Theme.defaultGeometry palette effects
            for dock in [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight] do
                let side = dock=TabDockLeft || dock=TabDockRight
                let row = {baseRow with appearance=appearance;dock=dock
                                        size=(if side then Sz(192,320) else Sz(1100,22))
                                        direction=(if dock=TabDockBottom then TabDown else TabUp)}
                use rendered = row.render.bitmap
                for _,tab in row.tabSprites.list do
                    match tab.appearance.tabEffects.fill with
                    | ImageFill(pic,EachTab,frame) when side ->
                        check (frame.IsEmpty && Some pic=image.Side) "A column stretched the panorama over its tabs"
                    | ImageFill(pic,AcrossStrip,frame) when not side ->
                        check (pic=image && frame.Width>tab.size.width) "The panorama restarted at a tab boundary"
                    | _ -> failwithf "Wrong Mountain Lake layout on %A" dock
        // A 4:1 tile is 120 px wide at 30 px high. It must continue across
        // the 180 px tab boundary even when the whole row is centred.
        use pattern = new Bitmap(240,60)
        using (Graphics.FromImage pattern) (fun g ->
            for i,brush in List.indexed [Brushes.Red;Brushes.Lime;Brushes.Blue] do
                g.FillRectangle(brush,i*80,0,80,60))
        let tile = TabImage.Crop(pattern,Rectangle(Point.Empty,pattern.Size))
        let photo = {pair with light=Some {pair.light.Value with fill=ImageSpec(tile,RepeatImage)}}
        let copied = TabThemeJson.share photo |> TabThemeLibrary.validate |> expect
        check (copied.light.Value.fill=photo.light.Value.fill) "Sharing a tile lost the placement"
        let tiled = strip false RepeatImage
        let row =
            {tiled with appearance={tiled.appearance with
                                        tabEffects={tiled.appearance.tabEffects with fill=ImageFill(tile,RepeatImage,Rectangle.Empty)}}}
        use repeats = row.render.bitmap
        let left = (row.tabBounds 1).Left
        let pixel x = repeats.GetPixel(left+x,16).ToArgb()
        // Keep the sample points clear of the icons and the separators.
        check (pixel 225=pixel 345 && pixel 225<>pixel 295 && pixel 295=pixel 415)
              "A repeat stretched to the row or restarted at the second tab"
        // A unified bar should continue a repeating tile past the last tab.
        let unified = {row with alignment=TabLeft; size=Sz(910,31)}
        let unifiedImg = unified.render
        let bounds = unified.renderBounds
        use composed = (UnifiedBar.compose unified.barAppearance bounds unified.size.Size unifiedImg).bitmap
        let tabLeft = (unified.tabBounds 1).Left-bounds.X
        let barRight = composed.Width-12
        let tileColor = composed.GetPixel(tabLeft+225,16).ToArgb()
        let barSample = composed.GetPixel(tabLeft+225+120*((barRight-tabLeft-225)/120),16).ToArgb()
        check (barSample=tileColor && barSample<>unified.appearance.tabNormalBgColor.ToArgb())
              "UnifiedBar.compose did not continue a repeating image across the bar"
        let maxImg = unified.render
        use maximized = (UnifiedBar.maximizedWith unified.barAppearance false maxImg).bitmap
        let maxSample = maximized.GetPixel(tabLeft+225+120*((barRight-tabLeft-225)/120),16).ToArgb()
        check (maxSample=tileColor && maxSample<>unified.appearance.tabNormalBgColor.ToArgb())
              "UnifiedBar.maximizedWith did not continue a repeating image across the bar"
        let narrow = {tiled with tabs=Map2(List2([1,info]));lorder=List2([1]);zorder=List2([1])}
        // The short title lies in the first third of the picture. The centre
        // pixel and the rest of the tab have exactly the opposite brightness.
        let labelled (underText:Color) (away:Color) =
            use shot = new Bitmap(180,30)
            using (Graphics.FromImage shot) (fun g ->
                g.Clear(away)
                use brush = new SolidBrush(underText)
                g.FillRectangle(brush,0,0,70,30))
            let source = TabImage.Crop(shot,Rectangle(Point.Empty,shot.Size))
            let effects =
                {narrow.appearance.tabEffects with fill=ImageFill(source,AcrossStrip,Rectangle.Empty); activeTextColor=Some underText}
            {narrow with tabs=Map2(List2([1,{info with text="ABC"}]))
                         appearance={narrow.appearance with tabEffects=effects;tabActiveBgColor=Color.Gold}}
        for ink,bg in [Color.White,Color.Black;Color.Black,Color.White] do
            let scene = labelled bg ink
            use photo = scene.render.bitmap
            let rect = scene.tabBounds 1
            let drawn = scene.sprite.children.list |> List.pick(fun (_,s) ->
                match s with :? TabSprite<int> as tab -> Some tab | _ -> None)
            let behind,away = photo.GetPixel(rect.Left+50,rect.Top+3),photo.GetPixel(rect.Left+90,rect.Top+6)
            check (drawn.textColor.ToArgb()=ink.ToArgb() &&
                   TextContrast.ratio drawn.textColor behind>=TextContrast.minimum &&
                   TextContrast.ratio drawn.textColor away<1.5)
                  "The title was sampled from the whole picture or the theme colour"
        // Identical artwork under each slot isolates the highlight from the
        // icon opacity, selection indicator and the photograph's own details.
        for level in [0;128;255] do
            let grey = Color.FromArgb(level,level,level)
            let scene = labelled grey grey
            let states icons =
                let width = if icons then 62 else 180
                let row = {tiled with appearance=scene.appearance; onlyIcons=icons; size=Sz(3*width,31)
                                      hover=Some(2,TabBackground)}
                let sample (strip:TabStripSprite<int>) =
                    use image = strip.render.bitmap
                    [for id in [1;2;3] do
                        let rect = strip.tabBounds id
                        // With no title or close button this area is clear of both left and centred icons.
                        let pixel = image.GetPixel(rect.Right-rect.Width/8,rect.Top+rect.Height/2)
                        if pixel.R<>pixel.G || pixel.G<>pixel.B then
                            failwithf "Photo lighting tinted tab %d at %d DPI (icons %b, grey %d): %A" id (Dpi.value()) icons level pixel
                        yield int pixel.R]
                let values = sample row
                let selected,hovered,idle = values.[0],values.[1],values.[2]
                check (selected>=hovered+12 && hovered>=idle+12)
                      (sprintf "Photo states merged at grey %d, icons %b: %A" level icons values)
                check (sample {row with zorder=List2([3;1;2])}=[idle;hovered;selected])
                      "The photo highlight did not move with the selected tab"
                selected
            let full,compact = states false,states true
            if level=128 then
                check (compact>=full+20) "The active photo lost its stronger icon-only highlight"
            // The picture can be brighter or darker at the plus than under
            // the last title. Its backing must stay local to the glyph.
            let add = {scene with showAddButton=true; reserveAddButton=true; onlyIcons=true}
            for hover,press in [None,None;Some(1,TabNew),None;Some(1,TabNew),Some(1,TabNew)] do
                let strip = {add with hover=hover; captured=press}
                let point,button = strip.sprite.children.list |> List.pick(fun (point,child) ->
                    match child with :? AddButtonSprite -> Some(point,child) | _ -> None)
                use image = button.image.bitmap
                let x,y = image.Width/2,image.Height/2
                let glyph = image.GetPixel(x,y)
                let offset = max 2 (min (Dpi.scale 4) (min x y/2))
                let backing = image.GetPixel(x-offset,y-offset)
                check (TextContrast.ratio glyph backing>=TextContrast.minimum &&
                       (glyph.R=255uy)=hover.IsNone &&
                       strip.tryHit(point.add(Pt(x,y)))=Some(1,TabNew))
                      (sprintf "Photo hid the add button or changed its hit target on %d" level)
                if level=128 then
                    check (backing<>image.GetPixel(x,1)) "The add button backing covered its entire slot"
        let transparent = labelled Color.Transparent Color.Transparent
        use seeThrough = transparent.render.bitmap
        check (seeThrough.GetPixel((transparent.tabBounds 1).Left+95,14).ToArgb()=Color.Gold.ToArgb())
              "A transparent picture lost the tab background"
        // A gap between the letters crosses a bright patch on a mixed image.
        // An outline alone leaves this background white and the title illegible.
        let mixed = labelled Color.White Color.Black
        let withTitle (scene:TabStripSprite<int>) text =
            {scene with tabs=Map2(List2([1,{info with text=text}]))}
        let caption = "I                Wide"
        let longTitle = withTitle mixed caption
        let painted = longTitle.sprite.children.list |> List.pick(fun (_,s) ->
            match s with :? TabSprite<int> as tab -> Some tab | _ -> None)
        use blank = (withTitle mixed "").render.bitmap
        use titled = longTitle.render.bitmap
        let bounds = longTitle.tabBounds 1
        let middle = bounds.Top+bounds.Height/2
        let gap = bounds.Left+painted.textLocation.x+14
        let backing = titled.GetPixel(gap,middle)
        check (blank.GetPixel(gap,middle).ToArgb()=Color.White.ToArgb() &&
               backing.R>0uy && backing.R=backing.G && backing.G=backing.B &&
               TextContrast.ratio painted.textColor backing>=TextContrast.minimum &&
               painted.textColor.ToArgb()=Color.White.ToArgb())
              "A title across light and dark areas needs light ink on a translucent local background"
        let bright = labelled Color.White Color.Gold
        use bare = (withTitle bright "").render.bitmap
        use local = (withTitle bright caption).render.bitmap
        let unchanged x y = bare.GetPixel(x,y)=local.GetPixel(x,y)
        check (unchanged gap (bounds.Top+2) && unchanged (bounds.Left+12) middle &&
               unchanged (bounds.Right-14) middle && not (unchanged gap middle))
              "The title background spread over the icon, free space or the full tab height"
        use whole = narrow.render.bitmap
        let rect = narrow.tabBounds 1
        let edgeColor x = whole.GetPixel(rect.Left+x,16)
        let first,last = edgeColor 40,edgeColor (rect.Width-40)
        check (first.R>first.G && first.R>first.B && last.B>last.R && last.B>last.G)
              "Fitting a panorama to a short strip cut off its ends"
        for dark in [false;true] do
            for layout in [RepeatImage;AcrossStrip;EachTab;ActiveOnlyImage] do
                let row = strip dark layout
                use image = row.render.bitmap
                let sample id =
                    let box = row.tabBounds id
                    image.GetPixel(box.Left+box.Width/2,box.Top+box.Height/2)
                let red (c:Color) = c.R>c.G && c.R>c.B
                let green (c:Color) = c.G>c.R && c.G>c.B
                let blue (c:Color) = c.B>c.R && c.B>c.G
                let plain = row.appearance.tabNormalBgColor.ToArgb()
                let correct =
                    match layout with
                    | RepeatImage | AcrossStrip -> red (sample 1) && green (sample 2) && blue (sample 3)
                    | EachTab -> [1;2;3] |> List.forall (sample >> green)
                    | ActiveOnlyImage -> green (sample 1) && (sample 2).ToArgb()=plain && (sample 3).ToArgb()=plain
                check correct (sprintf "%A placed the crop on the wrong tabs: %A" layout (List.map sample [1;2;3]))
                if layout=RepeatImage || layout=AcrossStrip then
                    let first,second,third = sample 1,sample 2,sample 3
                    check (first.R=255uy && first.G=first.B && first.G>0uy && first.G<=45uy &&
                           second.G>=210uy && second.R=0uy && second.B=0uy &&
                           third.B>=210uy && third.R=0uy && third.G=0uy)
                          "A palette wash hid the original photo colours"
                // Only the actual draw tree has translated the shared photo into each
                // tab's coordinates. A centred row has a different origin on every tab.
                let drawn = row.sprite.children.list |> List.choose(fun (_,s) ->
                    match s with :? TabSprite<int> as tab -> Some tab | _ -> None)
                check (drawn.Length=3) "Expected three painted image tabs"
                for tab in drawn do
                    check (TextContrast.ratio tab.textColor (sample tab.id)>=TextContrast.minimum)
                          (sprintf "A photo obscured %A title %d on %A" layout tab.id (sample tab.id))
                let overrideInfo = {info with bgColor=Some Color.Coral}
                use alert = {row with tabs=Map2(List2([1,overrideInfo;2,info;3,info]))}.render.bitmap
                let first = row.tabBounds 1
                check (alert.GetPixel(first.Left+first.Width/2,first.Top+6).ToArgb()=Color.Coral.ToArgb())
                      "Photo covered an explicit alert colour"
                for style in [FolderTabs; FloatingTabs] do
                    let other = {row with appearance={row.appearance with tabStyle=style}}
                    use frame = other.render.bitmap
                    check (frame.Size=image.Size) "Photo changed the size of a raised tab"

/// Exercise the actual paste and download handlers without touching the system clipboard or network.
let testImageSources() =
    let png width =
        use image = new Bitmap(width,160)
        using (Graphics.FromImage image) (fun g -> g.Clear(Color.FromArgb(128,0,100,240)))
        use output = new MemoryStream()
        image.Save(output,Imaging.ImageFormat.Png)
        output.ToArray()
    let variant = (ThemeRegistry.tryFind "Ocean").Value.light.Value
    let mutable clip = new DataObject()
    let mutable last = None
    use delayed = new Threading.ManualResetEvent(false)
    let fetch (uri:Uri) (token:Threading.CancellationToken) = async {
        last <- Some(uri,token)
        match uri.AbsolutePath with
        | "/slow" ->
            let! _ = Async.AwaitWaitHandle(delayed,3000)
            return Some (png 810)
        | "/missing" -> return None
        | _ -> return Some (png 1080) }
    use picker = new TabImagePicker(false,variant,"Off",fetch=fetch,clipboard=(fun () -> clip :> System.Windows.Forms.IDataObject))
    show picker
    let address = find<TextBox> picker "theme-image-url"
    let crop = find<ImageCropControl> picker "theme-image-crop"
    let ok = find<Button> picker "theme-image-ok"
    let load = find<Button> picker "theme-image-load"
    let status = find<Label> picker "theme-image-status"
    let paste text =
        clip <- new DataObject()
        clip.SetText text
        key picker (Keys.Control ||| Keys.V)
    paste "ordinary words"
    paste "http://example.com/photo.png"
    check (last.IsNone && not ok.Enabled && status.Text=tr Strings.TabMenu.invalidWebsite)
          "Plain text or a non-HTTPS source started an image request"
    use stream = new MemoryStream(png 720)
    clip <- new DataObject()
    use fallback = new Bitmap(360,100)
    clip.SetImage fallback
    clip.SetData("PNG",false,stream)
    click picker "theme-image-paste"
    check (crop.Selection.Width=720 && ok.Enabled && last.IsNone) "Paste failed to prefer the browser PNG"
    paste "https://example.com/photo?size=large#location"
    waitFor "URL paste did not fetch the image" (fun () -> ok.Enabled && crop.Selection.Width=1080)
    check (fst last.Value=Uri("https://example.com/photo?size=large")) "Lost an image query or requested its fragment"
    address.Text <- "https://example.com/missing"
    load.PerformClick()
    waitFor "Failed download did not restore the previous crop" (fun () -> status.Text=tr Strings.Themes.imageLinkError)
    check (ok.Enabled && crop.Selection.Width=1080) "Failed download cleared the crop"
    address.Text <- "https://example.com/slow"
    address.Focus() |> ignore
    key picker Keys.Enter
    waitFor "Enter did not load the image" (fun () -> (fst last.Value).AbsolutePath="/slow")
    let token = snd last.Value
    check (not ok.Enabled) "A pending request could save the old crop"
    clip <- new DataObject()
    clip.SetImage(new Bitmap(900,180))
    check (not (tryKey picker (Keys.Control ||| Keys.V)) && not (tryKey picker (Keys.Shift ||| Keys.Insert)))
          "ProcessCmdKey hijacked paste shortcuts while the URL box was focused"
    WinUserApi.SendMessage(address.Handle,0x0302,IntPtr.Zero,IntPtr.Zero) |> ignore
    Application.DoEvents()
    delayed.Set() |> ignore
    check (token.IsCancellationRequested && crop.Selection.Width=900 && address.Text="" && ok.Enabled)
          "A pending download survived a bitmap paste"
    // Plain text pasted while editing a URL must stay with the TextBox.
    let pasteInAddress =
        address.GetType().GetProperty("PasteContent",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).GetValue(address) :?> (unit -> bool)
    address.Text <- "https://example.com/"
    address.SelectionStart <- address.TextLength
    address.SelectionLength <- 0
    let beforePartial = last
    clip <- new DataObject()
    clip.SetText "banner.png"
    check (not (pasteInAddress()) && last=beforePartial && address.Text="https://example.com/")
          "Editing a URL hijacked a plain-text paste"
    clip <- new DataObject()
    clip.SetText ("data:image/png;base64,"+Convert.ToBase64String(png 540))
    WinUserApi.SendMessage(address.Handle,0x0302,IntPtr.Zero,IntPtr.Zero) |> ignore
    Application.DoEvents()
    check (crop.Selection.Width=540 && address.Text="") "An inline image reached the URL field"
    picker.Size <- picker.MinimumSize
    Application.DoEvents()
    check (address.Parent.Right<load.Left && address.Parent.Bottom<crop.Top &&
           (find<Button> picker "theme-image-fit").Right<(find<Button> picker "theme-image-cancel").Left)
          "Small image picker overlapped actions"
    click picker "theme-image-ok"
    match picker.Selected with
    | Some(ImageSpec(picture,RepeatImage)) ->
        use stream = new MemoryStream(Convert.FromBase64String picture.Png)
        use committed = new Bitmap(stream)
        check (committed.Width=540 && committed.GetPixel(0,0).A=128uy) "A stale network image replaced the paste or alpha was lost"
    | _ -> failwith "Could not accept a pasted image"

let testImagePicker (settings:ISettings) =
    let path = Path.Combine(Environment.CurrentDirectory,"dropped-picture.png")
    use photo = new Bitmap(1080,360)
    using (Graphics.FromImage photo) (fun g ->
        use paint = new Drawing2D.LinearGradientBrush(Rectangle(0,0,1080,360),Color.DarkViolet,Color.SkyBlue,20.f)
        g.FillRectangle(paint,0,0,1080,360)
        g.FillEllipse(Brushes.Gold,710,70,160,160)
        g.FillPolygon(Brushes.DarkSlateBlue,[|Point(0,325);Point(300,111);Point(620,300);Point(880,164);Point(1080,255);Point(1080,360);Point(0,360)|]))
    photo.Save(path,Imaging.ImageFormat.Png)
    let original = settings.appearance
    let basis = (ThemeRegistry.tryFind "Ocean").Value
    use editor = new TabThemeEditor(settings,None,basis,false)
    show editor
    let fill = find<SettingsCombo> editor "theme-fill"
    let adjust = find<Button> editor "theme-image-adjust"
    let index = 3+TabTheme.materials.Length
    check (fill.SeparatorsBefore=[index]) "Custom image was not separated from the material presets"
    let modal launch inspect =
        let mutable outcome = None
        editor.BeginInvoke(Action(fun () ->
            let picker = Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? TabImagePicker as p -> Some p | _ -> None)
            match picker with
            | None -> outcome <- Some "No crop dialog"
            | Some dialog ->
                try
                    inspect dialog
                    outcome <- Some ""
                with ex -> outcome <- Some(ex.ToString())
                if not dialog.IsDisposed && dialog.Visible then dialog.Close())) |> ignore
        launch()
        check (outcome=Some "") (sprintf "Image picker: %A" outcome)
    let choose() = fill.SelectedIndex <- index
    modal choose (fun dialog ->
        check (not (find<Button> dialog "theme-image-ok").Enabled) "Empty crop was accepted"
        click dialog "theme-image-cancel")
    check (fill.SelectedIndex=0 && not adjust.Visible) "Cancel changed a solid fill"
    modal choose (fun dialog ->
        let files = Collections.Specialized.StringCollection()
        files.Add(path) |> ignore
        let data = DataObject()
        data.SetFileDropList(files)
        let drop = typeof<Control>.GetMethod("OnDragDrop",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
        drop.Invoke(dialog,[|box(DragEventArgs(data,0,0,0,DragDropEffects.Copy,DragDropEffects.Copy))|]) |> ignore
        let crop = find<ImageCropControl> dialog "theme-image-crop"
        let placement = find<SettingsCombo> dialog "theme-image-layout"
        check (crop.Visible && crop.Selection=Rectangle(0,0,1080,360) && placement.SelectedIndex=0 &&
               placement.ItemText(0)=tr Strings.Themes.imageTile)
              "Tiling did not start with the complete picture"
        placement.SelectedIndex <- 1
        check (crop.Selection=Rectangle(0,150,1080,60)) "Strip placement did not start with a centred strip"
        File.Delete(path)
        let before = crop.Selection
        let x,y = crop.Width/2,crop.Height/2
        mouse crop "OnMouseWheel" x y 120
        check (crop.Zoom=1.25 && crop.Selection=before) "View zoom should leave the crop unchanged"
        click dialog "theme-image-plus"
        check (crop.Zoom>1.25 && (find<Button> dialog "theme-image-fit").Enabled) "The zoom toolbar had no effect"
        use first = render crop
        mouse crop "OnMouseDown" x (y/2) 0
        mouse crop "OnMouseMove" (x+60) (y/2+8) 0
        mouse crop "OnMouseUp" (x+60) (y/2+8) 0
        use shifted = render crop
        check (crop.Selection=before &&
               ([for p in 10..10..crop.Width-10 -> first.GetPixel(p,y)<>shifted.GetPixel(p,y)] |> List.exists id))
              "Panning moved the crop or failed to move the image"
        let scale = min (float (crop.Width-Dpi.scale 8*2)/1080.) (float (crop.Height-Dpi.scale 8*2)/360.)*crop.Zoom
        let edge = y+8-int (round (30.*scale))
        let stretch start finish =
            mouse crop "OnMouseDown" x start 0
            mouse crop "OnMouseMove" x finish 0
            mouse crop "OnMouseUp" x finish 0
        stretch edge (edge-20)
        check (crop.Selection.Width=before.Width && crop.Selection.Height>before.Height && crop.Selection.Bottom=before.Bottom)
              "A zoomed crop could not change its height without reaching a corner"
        stretch (edge-20) edge
        check (crop.Selection=before) "Restoring the top edge changed the crop"
        click dialog "theme-image-minus"
        click dialog "theme-image-fit"
        check (crop.Zoom=1. && crop.Selection=before && not (find<Button> dialog "theme-image-minus").Enabled)
              "Fit image lost the crop"
        for _ in 1..108 do press crop (Keys.Shift ||| Keys.Add)
        press crop Keys.Right
        let moved = crop.Selection
        check (moved.Width=972 && moved.Left>0) "The keyboard did not update the original-resolution crop"
        placement.SelectedIndex <- 2
        check (crop.Selection.Height=moved.Height*3) "The active-only frame retained the strip aspect ratio"
        placement.SelectedIndex <- 3
        placement.SelectedIndex <- 0
        check (crop.Selection=Rectangle(0,0,1080,360)) "Switching back to tiling lost the original selection"
        placement.SelectedIndex <- 1
        check (crop.Selection=moved) "Trying another image layout lost the strip crop"
        click dialog "theme-image-ok")
    check (fill.SelectedIndex=index && adjust.Visible && not (find<Control> editor "gradientEnd").Visible &&
           adjust.Parent.Bottom=(find<Control> editor "theme-indicator").Parent.Top)
          "Photo controls overlapped the indicator or gradient controls"
    if not SystemInformation.HighContrast then
        check ((find<Label> editor "theme-preview-note").Text=tr Strings.Themes.imageText)
              "Picture mode reported contrast against an unrelated solid colour"
    let read() =
        click editor "theme-json-page"
        let source = (find<TextBox> editor "theme-json").Text
        check (not (source.Contains(path))) "Theme export leaked the original picture location"
        let saved = TabThemeLibrary.validate source |> expect
        click editor "theme-json-page"
        check (saved.dark=basis.dark) "An image edited the other variant"
        saved.light.Value.fill
    let photoFill = read()
    match photoFill with
    | ImageSpec(image,AcrossStrip) -> check (image.Size=Size(972,54)) "Saved the original instead of the crop"
    | _ -> failwith "The crop did not reach the draft"
    fill.SelectedIndex <- 1
    fill.SelectedIndex <- index
    check (read()=photoFill) "Trying a gradient erased the photo"
    modal adjust.PerformClick (fun dialog ->
        (find<SettingsCombo> dialog "theme-image-layout").SelectedIndex <- 3
        click dialog "theme-image-cancel")
    check (read()=photoFill) "Cancelling a replacement changed the saved crop"
    modal adjust.PerformClick (fun dialog ->
        (find<SettingsCombo> dialog "theme-image-layout").SelectedIndex <- 2
        click dialog "theme-image-ok")
    match photoFill,read() with
    | ImageSpec(before,_),ImageSpec(after,ActiveOnlyImage) ->
        check (before=after) "Changing placement recropped the saved picture"
    | _ -> failwith "The adjustment button did not update placement"
    click editor "theme-cancel"
    check (settings.appearance=original) "Closing an image draft changed live settings"

let testValidation() =
    let example = Path.Combine(__SOURCE_DIRECTORY__,"..","docs","harbour.json")
    let sample = File.ReadAllText(example)
    let harbour = TabThemeLibrary.validate sample |> expect
    check (harbour.light.IsSome && harbour.dark.IsSome && harbour.name.en="Harbour" &&
           not (sample.Contains("\"id\"") || sample.Contains("\"category\""))) "The shareable example lost a variant or included local identity"
    let accents =
        TabThemeLibrary.validate """{"id":"accents","light":{"colors":{"accent":"@systemAccent"}},
                                    "dark":{"colors":{"accent":"@adaptiveAccent"}}}""" |> expect
    let exported = TabThemeJson.serialize accents
    check (accents.light.Value.accent=Some (AccentToken WindowsAccent) && accents.dark.Value.accent=Some (AccentToken AdaptiveAccent) &&
           exported.Contains("@systemAccent") && exported.Contains("@adaptiveAccent"))
          "The two Windows accent sources must remain distinct on import and export"
    match TabThemeLibrary.validate "{\n  \"bad\" : }" with
    | Result.Error(InvalidThemeField path) when path.StartsWith("JSON (2, ") -> ()
    | other -> failwithf "The JSON error omitted its location: %A" other
    let fullName = String('x',100)
    check (TabThemeLibrary.availableName fullName=fullName) "Import silently shortened a valid name"
    let astral = String('a',47)+"\U00020000"
    let exportedFile = TabThemeLibrary.exportName {TabThemeBuiltins.all.Head with name=Localization.literal astral}
    check (not (Seq.exists Char.IsHighSurrogate exportedFile) && not (Seq.exists Char.IsLowSurrogate exportedFile))
          "exportName split a UTF-16 surrogate pair"
    for theme in TabThemeBuiltins.all do
        let json = TabThemeJson.serialize theme
        check (not (json.Contains("\"font\""))) ("An exported theme contains a retired font: "+theme.id)
        let imported = TabThemeLibrary.validate json |> expect
        check (imported.category=UserTheme && imported.id=theme.id) ("An exported theme could not be imported: "+theme.id)
        let _,effects = ThemeRegistry.resolveTheme true (imported,imported.dark.Value)
        check (effects.font=SystemFont) ("A copied theme changed the system font: "+theme.id)
    let legacy =
        TabThemeLibrary.validate """{"id":"shared","light":{"effects":{"font":"family:Microsoft YaHei UI","fill":"wood"}},
                                      "dark":{"effects":{"font":"monospace"}}}""" |> expect
    check (legacy.light.Value.fill=MaterialSpec WoodGrain && not ((TabThemeJson.serialize legacy).Contains("\"font\"")))
          "Import should discard legacy font choices while preserving the material"
    for path,source in
        [ "light / dark","{}"
          "schemaVersion","""{"schemaVersion":2,"light":{}}"""
          "id","""{"id":"../outside","light":{}}"""
          "dark.colors.text","""{"dark":{"colors":{"text":"@typo"}}}"""
          "light.effects.gradientEnd","""{"light":{"effects":{"fill":"gradient"}}}"""
          "light.effects.fill","""{"light":{"effects":{"fill":"unknown-material"}}}"""
          "light.effects.blurRadius","""{"light":{"effects":{"fill":"glass","blurRadius":3}}}"""
          "dark.effects.blurRadius","""{"dark":{"effects":{"fill":"glass","blurRadius":65}}}"""
          "dark.effects.tintOpacity","""{"dark":{"effects":{"fill":"glass","tintOpacity":101}}}"""
          "dark.effects.tintOpacity","""{"dark":{"effects":{"fill":"glass","tintOpacity":2.5}}}"""
          "light.effects.wallpaper","""{"light":{"effects":{"fill":"glass","wallpaper":"image.png"}}}"""
          "dark.effects.stroke.activeWidth","""{"dark":{"effects":{"stroke":{"activeWidth":8}}}}"""
          "light.effects.font","""{"light":{"effects":{"font":"family:"}}}"""
          "light.effects.font","""{"light":{"effects":{"font":"family:Bad\nName"}}}"""
          "dark.effects.font","""{"dark":{"effects":{"font":"family: Trailing "}}}"""
          "dark.effects.font","""{"dark":{"effects":{"font":5}}}"""
          "light.effects.fnot","""{"light":{"effects":{"fnot":"monospace"}}}""" ] do
        check (TabThemeLibrary.validate source=Result.Error(InvalidThemeField path)) ("Import did not identify "+path)

let main() =
    Application.EnableVisualStyles()
    let cwd = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","tab-themes-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use owner = new Settings(true,saveDelay=0)
        let settings = owner :> ISettings
        Localization.setPreference "zh"
        settings.updateAppearance(fun s -> {s with mode=LightTheme})
        check (not (Directory.Exists(TabThemeLibrary.folder settings.path))) "Opening settings created a themes folder"
        testEditor settings
        testColorSources settings
        testIndicatorAccent settings
        testJsonScroll settings
        testRowChoice owner
        testSections settings
        testMatchingPreviews settings
        testGallery settings
        testWallpaperLayouts()
        let picture = wallpaper()
        testGlassPixels picture
        testWallpaperCache picture
        testGlassEditor settings picture
        testImageFill()
        testImageSources()
        testImagePicker settings
        testValidation()
        testBuiltinEditing settings
        testLibrary owner
        // The preceding library test deliberately left malformed files behind.
        for file in ["broken.json";"reserved.json";"zzz-duplicate.json";"oversized.json"] do
            File.Delete(Path.Combine(TabThemeLibrary.folder settings.path,file))
        testManagement settings
        testAppearance owner
        testLayout settings
        printfn "Theme gallery and live editor checks passed."
    finally
        Environment.CurrentDirectory <- cwd
        Directory.Delete(isolated,true)
TestInit.run main
