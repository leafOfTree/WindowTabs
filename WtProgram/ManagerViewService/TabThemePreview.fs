namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

module internal ThemeUi =
    let error = function
        | InvalidThemeField path -> tr Strings.Themes.invalid + " · " + path
        | InvalidThemeName -> tr Strings.Themes.nameRequired
        | DuplicateThemeName -> tr Strings.Themes.nameUsed
        | ThemeFileChanged -> tr Strings.Themes.changed
        | ThemeFileTooLarge -> tr Strings.Themes.tooLarge
        | ThemeFileFailure reason -> reason

    let side dark = tr (if dark then Strings.Appearance.dark else Strings.Appearance.light)

    let activeCaption gradient =
        let label = tr Strings.Settings.tabActiveBgColor.caption
        if gradient then label+" · "+tr Strings.Themes.startColor else label

    let glassUnavailable (variant:TabThemeVariant) =
        match variant.fill with
        | GlassSpec _ -> ThemeService.wallpaperUnavailable()
        | _ -> false

    let overrideNotice (settings:ISettings) =
        if SystemInformation.HighContrast then tr Strings.Themes.highContrast
        elif settings.getValue "tabColorMode"<>box "Off" && settings.getValue "tabColorStyle"=box "Fill" then
            tr Strings.Appearance.colorsByCoding
        elif settings.getValue "tabBarMode"=box "Unified" && settings.getValue "unifiedBackground"=box "Caption" then
            tr Strings.Settings.unifiedBackground.caption+" · "+tr Strings.Settings.unifiedCaption
        else ""

    let button name caption =
        let b = SettingsUi.button caption
        b.Name <- name
        b.AccessibleName <- caption
        b

    let label caption =
        new Label(Text=caption,AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                  Font=SettingsUi.bodyFont(),Margin=Padding.Empty)

    let choice name caption items =
        new SettingsCombo(items,Name=name,AccessibleName=caption,Font=SettingsUi.bodyFont(),SelectedIndex=0)

    let setup (form:Form) title (size:Size) minWidth minHeight =
        form.AutoScaleDimensions <- SizeF(float32(Dpi.value()),float32(Dpi.value()))
        form.AutoScaleMode <- AutoScaleMode.Dpi
        form.Text <- title
        form.ShowIcon <- false
        form.MinimizeBox <- false
        form.StartPosition <- FormStartPosition.CenterParent
        form.Font <- SettingsUi.bodyFont()
        let work = Screen.FromPoint(Cursor.Position).WorkingArea
        let fit (s:Size) =
            Size(min s.Width (work.Width-Dpi.scale 12),min s.Height (work.Height-Dpi.scale 12))
        form.Size <- fit size
        form.MinimumSize <- fit (Size(Dpi.scale minWidth,Dpi.scale minHeight) + (form.Size - form.ClientSize))

    let bind (form:Form) refresh =
        let previous = Dpi.value()
        let apply() =
            SettingsUi.apply form
            refresh()
        ThemeBinding.watch form apply
        // The table's logical row offsets and bitmaps must follow the final size,
        // after WinForms has rescaled the child windows.
        form.DpiChanged.Add(fun e ->
            Dpi.set e.DeviceDpiNew
            form.BeginInvoke(Action(fun () -> if not form.IsDisposed then apply())) |> ignore)
        form.FormClosed.Add(fun _ ->
            let owner = form.Owner
            Dpi.set (if isNull owner || not owner.IsHandleCreated then previous else Dpi.forWindow owner.Handle))

    let placeRight (right:int) y height (controls:Control list) =
        let mutable edge = right
        for control in List.rev controls do
            let width = if control.AutoSize then control.PreferredSize.Width else control.Width
            edge <- edge-width
            control.SetBounds(edge,y,width,height)
            edge <- edge-Dpi.scale 8
        edge

    let fill (g:Graphics) color (rect:Rectangle) =
        use brush = new SolidBrush(color)
        g.FillRectangle(brush,rect)

    let text (g:Graphics) color (font:Font) (caption:string) (rect:Rectangle) align =
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis |||
                    TextFormatFlags.VerticalCenter ||| TextFormatFlags.PreserveGraphicsClipping ||| align
        TextRenderer.DrawText(g,caption,font,rect,color,flags)

    let smallFont() = SettingsUi.font (SettingsUi.smallFamily()) 9.5f FontStyle.Regular

/// Gallery cells and editor samples use the real tab paths, typeface and contrast rules.
/// Both previews use the same default indicator as the live tab strip.
module internal TabThemePreview =
    type Sample = States | Alert

    let currentStyle (settings:ISettings) =
        if SettingsCatalog.tabPositionIsColumn (unbox (settings.getValue "tabPosition")) then FloatingTabs
        else settings.appearance.geometry.style

    let styleName style =
        let index = TabStyle.names |> List.findIndex ((=) (TabStyle.serialize style))
        tr Strings.Appearance.tabStyles.[index]

    /// Keep each state in the same position in Appearance, the gallery and the editor.
    let stateTabs make =
        [ 1,make 1 (tr Strings.Themes.active)
          2,make 2 (tr Strings.Themes.hover)
          3,make 3 (tr Strings.Themes.inactive) ]
    let hovered = Some(2,TabBackground)

    let appearance dark style height (palette,effects) =
        let geometry = {Theme.defaultGeometry with style=style; height=height; maxWidth=520; indentNormal=0}
        let a = Theme.resolveWith dark SystemInformation.HighContrast true geometry palette effects
        (ThemeService.withWallpaper a).scaled

    let private info font indicator text : TabDisplayInfo =
        { textFont=font; tint=None; colorStyle="Stripe"
          selected=false; stack=None; pinnedStack=false; numberBadge=None; bgColor=None
          text=text; icon=SystemIcons.Application; textBrush=SystemBrushes.MenuText
          tagDots=[]; splitOwner=IntPtr.Zero; splitTrail=None; isPinned=false; activeIndicator=indicator; closeButton="Never" }

    let private sampleTab appearance content active x width height : TabSprite<int> =
        { id=x; isTop=active; appearance=appearance; size=Sz(width,height); displayInfo=content
          onlyIcon=false; dock=TabDockTop; direction=TabUp; hover=None; captured=None
          showLeftSeparator=false; omitLeftStroke=false; omitRightStroke=false; roundLeft=false; roundRight=false }

    /// The indicator can use a different ink on textures and gradients. A theme's own frame takes precedence.
    let adjustedAccent setting (palette:TabPalette) (effects:TabEffects) =
        match Theme.activeIndicator setting effects.indicator with
        | "Off" -> None
        | "Outline" when effects.stroke |> Option.exists(fun s -> s.activeWidth>0) -> None
        | _ when SystemInformation.HighContrast -> None
        | style ->
            let rendered = if style="Outline" then Theme.readableEffects palette effects else effects
            let appearance = TabPalette.composeWith Theme.defaultGeometry palette rendered
            let tab = sampleTab appearance (info (SettingsUi.bodyFont()) setting "") true 0 appearance.tabMaxWidth appearance.tabHeight
            let shown = if style="Outline" then tab.stroke |> Option.map snd else Some tab.indicatorColor
            shown |> Option.filter(fun color -> color.ToArgb()<>tab.indicatorSource.ToArgb())

    /// Two small tab surfaces keep gradients, texture and the difference between
    /// active and resting tabs visible even in the closed picker.
    let swatch (g:Graphics) (box:Rectangle) dark resolved =
        let a = appearance dark JoinedTabs 16 resolved |> TabGlass.centered box.Size
        let a = TabMaterials.frame (Rectangle(Point.Empty,box.Size)) a
        let split = box.Width*3/5
        let content = info (SettingsUi.bodyFont()) "Theme" ""
        use image = new Bitmap(box.Width,box.Height,Imaging.PixelFormat.Format32bppPArgb)
        use surface = Graphics.FromImage image
        let paint active x width =
            let tab = sampleTab (TabMaterials.offset x 0 a) content active x width box.Height
            surface.ResetTransform()
            surface.TranslateTransform(float32 x,0.f)
            if tab.decorated then
                surface.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                tab.drawSurface surface
                tab.drawIndicator surface
            else
                use fill = tab.fillPath
                tab.paintFill surface fill None
            tab.stroke
        let active = paint true 0 split
        let resting = paint false split (box.Width-split)
        let state = g.Save()
        try
            g.TranslateTransform(float32 box.Left,float32 box.Top)
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let bounds = RectangleF(-0.5f,-0.5f,float32 box.Width,float32 box.Height)
            let radius = SettingsShapes.controlRadius()
            use mask = SettingsShapes.rounded bounds radius
            use texture = new TextureBrush(image)
            g.FillPath(texture,mask)
            let edge = if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(58,(SettingsColors.current()).text)
            // Draw on the final rounded path. Clipping square tab outlines to
            // this path would cut off their corners and the last pixel row.
            let outline x width stroke =
                let thickness,color = defaultArg stroke (1,edge)
                let inset = float32 thickness/2.f
                let clip = g.Save()
                g.SetClip(Rectangle(x,0,width,box.Height),Drawing2D.CombineMode.Intersect)
                use path = SettingsShapes.rounded (RectangleF.Inflate(bounds,-inset,-inset)) (radius-inset)
                use pen = new Pen(color,float32 thickness)
                g.DrawPath(pen,path)
                if stroke.IsSome && (x=0 || active.IsNone) then
                    let seam = if x=0 then split-thickness else split
                    use brush = new SolidBrush(color)
                    // A one-pixel divider should occupy a single pixel column.
                    g.SmoothingMode <- Drawing2D.SmoothingMode.None
                    g.FillRectangle(brush,seam,0,thickness,box.Height)
                g.Restore clip
            if active.IsNone && resting.IsNone then outline 0 box.Width None
            else
                outline 0 split active
                outline split (box.Width-split) resting
        finally g.Restore state

    /// The caller owns the resulting image, including when it is kept across paints.
    let private renderRow style dock weight dark indicator sample width resolved =
        let a = appearance dark style 32 resolved
        let a = TabGlass.centered (Size(width,a.tabHeight)) a
        use font = TabMetrics.fontWith a.tabEffects.font a.tabHeight FontStyle.Regular
        use bold = TabMetrics.fontWith a.tabEffects.font a.tabHeight FontStyle.Bold
        let tabs = stateTabs (fun index caption ->
            let heavy = weight="All" || (weight="Active" && index=1)
            let tab = info (if heavy then bold else font) indicator caption
            if sample=Alert && index=3 then
                {tab with text=tr Strings.Themes.alert; bgColor=Some a.tabFlashBgColor}
            else tab)
        let order = List2(List.map fst tabs)
        let strip : TabStripSprite<int> =
            { tabs=Map2(List2(tabs)); lorder=order; zorder=order; size=Sz(max 1 width,a.tabHeight)
              slide=None; direction=(if dock=TabDockBottom then TabDown else TabUp); alignment=TabLeft; onlyIcons=false; transparent=true
              held=None; expandedRow=None; columnReveal=None; position=None; rowSlide=None
              showAddButton=false; reserveAddButton=false; buttonScreen=None; windowRight=None
              visibleSpan=None; centerShift=0.0; blocked=[]; dock=dock; scrollOffset=0; scrollExpansion=0.0f
              appearance=a; hover=hovered; captured=None }
        strip.render.bitmap

    let render dark style = renderRow style TabDockTop "Active" dark

    /// Side columns use floating pills. Keep the three states on a single row.
    let renderCurrent (settings:ISettings) dark =
        let dock = if settings.getValue "tabPosition"=box "Bottom" then TabDockBottom else TabDockTop
        renderRow (currentStyle settings) dock (unbox (settings.getValue "tabTextWeight")) dark

    let draw (g:Graphics) (bounds:Rectangle) (bitmap:Bitmap) =
        let x = bounds.Left+(bounds.Width-bitmap.Width)/2
        let y = bounds.Top+(bounds.Height-bitmap.Height)/2
        g.DrawImageUnscaled(bitmap,x,y)

/// The preview stays visible while the field list scrolls or the JSON is being edited.
type internal ThemeSample(settings:ISettings) as this =
    inherit Control()
    let mutable sample : (bool * TabThemeVariant * string) option = None
    let mutable state = TabThemePreview.States
    do
        this.SetStyle(ControlStyles.AllPaintingInWmPaint ||| ControlStyles.OptimizedDoubleBuffer |||
                      ControlStyles.UserPaint ||| ControlStyles.ResizeRedraw,true)
        this.Name <- "theme-preview"
        this.AccessibleRole <- AccessibleRole.Graphic
        this.AccessibleName <- tr Strings.Themes.preview
    member _.ShowVariant dark variant indicator =
        sample <- Some(dark,variant,indicator)
        this.Invalidate()
    member _.PreviewAlert alert =
        state <- if alert then TabThemePreview.Alert else TabThemePreview.States
        this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(p.surface)
        match sample with
        | None -> ()
        | Some(dark,variant,indicator) ->
            let inset = Dpi.scale 12
            let width = max 1 (this.Width-inset*2)
            use image = TabThemePreview.renderCurrent settings dark indicator state width (ThemeRegistry.resolve dark variant)
            TabThemePreview.draw g this.ClientRectangle image
        use pen = new Pen(p.border)
        g.DrawRectangle(pen,0,0,this.Width-1,this.Height-1)
