namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// The tab text on each tab colour where it is adjusted: as chosen and as shown, with the
/// contrast of each, so the change can be judged by eye.
type ContrastComparison() as this =
    inherit Control()
    let mutable samples : (string*Color*Color*Color) list = []
    let chipWidth,chipHeight,gap = Dpi.scale 168,Dpi.scale 32,Dpi.scale 10
    let captionFont = SettingsUi.font (SettingsUi.smallFamily()) 9.0f FontStyle.Regular
    let columns () = max 1 ((this.Width+gap)/(chipWidth+gap))
    let rowHeight () = chipHeight+Dpi.scale 4+captionFont.Height+gap
    let fit () =
        let rows = (samples.Length+columns()-1)/columns()
        this.Height <- rows*rowHeight()
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        this.Tag <- "color-swatch"
        this.Margin <- Padding(0,Dpi.scale 10,0,0)
    /// Each as the tab name, its colour, the text as chosen and the text as shown.
    member this.Samples
        with get() = samples
        and set value =
            samples <- value
            this.Visible <- not value.IsEmpty
            fit()
            this.Invalidate()
    override this.OnResize e =
        base.OnResize e
        fit()
        this.Invalidate()
    override this.OnPaint e =
        let p = SettingsUi.palette()
        let g = e.Graphics
        g.Clear(p.background)
        samples |> List.iteri(fun index (name,background,before,after) ->
            let x = (index%columns())*(chipWidth+gap)
            let y = (index/columns())*rowHeight()
            let chip = Rectangle(x,y,chipWidth,chipHeight)
            use fill = new SolidBrush(background)
            g.FillRectangle(fill,chip)
            let half = chipWidth/2
            let flags = TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
            TextRenderer.DrawText(g,tr Strings.Appearance.textBefore,this.Font,Rectangle(x,y,half,chipHeight),before,background,flags)
            TextRenderer.DrawText(g,tr Strings.Appearance.textAfter,this.Font,Rectangle(x+half,y,half,chipHeight),after,background,flags)
            let caption = sprintf "%s  %.1f → %.1f" name (TextContrast.ratio before background) (TextContrast.ratio after background)
            TextRenderer.DrawText(g,caption,captionFont,Point(x,y+chipHeight+Dpi.scale 4),p.muted,p.background,TextFormatFlags.NoPrefix))

/// The tab preview, double-buffered so redrawing its tabs on a colour edit does not flicker.
type TabPreview() as this =
    inherit Panel()
    do
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
    member val Position = TabDockTop with get,set
    member val ColumnWidth = 220 with get,set
    member val ReserveAddButton = false with get,set
    /// Tabs in a row over or under the window, not in a column beside it.
    member this.IsRow = this.Position=TabDockTop || this.Position=TabDockBottom
    member this.TabBounds(tabHeight:int) =
        let inset = Dpi.scale 16
        let width = max 1 (this.ClientSize.Width-inset*2)
        match this.Position with
        | TabDockTop -> Rectangle(inset,Dpi.scale 14,width,tabHeight+2)
        | TabDockBottom -> Rectangle(inset,this.ClientSize.Height-Dpi.scale 14-(tabHeight+2),width,tabHeight+2)
        | TabDockLeft | TabDockRight ->
            let column = min (Dpi.scale this.ColumnWidth) (max 1 (width-Dpi.scale 64))
            let x = if this.Position=TabDockLeft then inset else inset+width-column
            Rectangle(x,Dpi.scale 14,column,TabMetrics.columnHeight (if this.ReserveAddButton then 4 else 3) tabHeight)

type AppearanceView(?settings:ISettings) =
    let settings = defaultArg settings Services.settings
    do if not SystemInformation.HighContrast then TabMaterials.preparePreviews()
    let panel,table = SettingsUi.page()
    let mutable refreshing = false
    let mutable editingDark = ThemeService.currentIsDark()
    let update = settings.updateAppearance
    // Only the closed field needs a compact width. The popup measures the full catalogue.
    let preset =
        [| for theme in TabThemeBuiltins.all do yield tr theme.name
           yield tr Strings.Appearance.custom |] |> SettingsUi.choice
    let browse = ThemeUi.button "browse-themes" (tr Strings.Themes.browse)
    let coloring = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                       Margin=Padding.Empty,Padding=Padding.Empty)
    let fitPreset() =
        // Match the left edge of the two colour-coding fields across languages and DPI.
        let aligned = coloring.Width-browse.Width-browse.Margin.Horizontal
        preset.Width <- max aligned (min (Dpi.scale 250) preset.PreferredLabelWidth)
    let mutable themes : TabThemeDefinition[] = [||]
    let mutable swatches : (bool * (TabPalette * TabEffects))[] = [||]
    // The closed field, popup and search results all show the same swatches.
    let samples = Collections.Generic.Dictionary<int,Bitmap>()
    let clearSamples() =
        for image in samples.Values do image.Dispose()
        samples.Clear()
    let sample index (size:Size) =
        match samples.TryGetValue index with
        | true,image when image.Size=size -> image
        | _ ->
            if samples.Count>=128 || samples.ContainsKey index then clearSamples()
            let dark,colors = swatches.[index]
            let image = new Bitmap(size.Width,size.Height,Imaging.PixelFormat.Format32bppPArgb)
            samples.Add(index,image)
            use surface = Graphics.FromImage image
            TabThemePreview.swatch surface (Rectangle(Point.Empty,size)) dark colors
            image
    let paintSample index (g:Graphics) (box:Rectangle) _ =
        if index>=0 && index<swatches.Length then
            g.DrawImageUnscaled(sample index box.Size,box.Location)
    // First use of a material also initializes its renderer. Use short idle
    // slices after the page is visible. A click can draw any missing items.
    let prepareSamples() =
        let mutable next = 0
        let mutable idle : EventHandler = null
        idle <- EventHandler(fun _ _ ->
            let limit = if preset.Visible && preset.IsHandleCreated then min 64 swatches.Length else 0
            let timer = Diagnostics.Stopwatch.StartNew()
            while next<limit && timer.ElapsedMilliseconds<4L do
                sample next preset.ItemGlyphSize |> ignore
                next <- next+1
            if next>=limit then Application.Idle.RemoveHandler idle)
        Application.Idle.AddHandler idle
        preset.Disposed.Add(fun _ ->
            Application.Idle.RemoveHandler idle
            clearSamples())
    let tabStyle = SettingsUi.choice (SettingsBindings.labels "tabStyle")
    let resetColorsButton = new SettingsResetButton(tr Strings.Appearance.resetColors,Name="reset-colors")
    /// Trades the active and inactive tab colours, for a front tab lighter than the rest or back.
    let swapColorsButton = new SettingsIconButton(SwapIcon,tr Strings.Appearance.swapActiveInactive,Name="swap-colors")
    let resetLayoutButton =new SettingsResetButton(tr Strings.Appearance.resetTabLayout,Name="reset-tab-layout")
    // The light or dark look being edited, by the same rules the command palette edits colours.
    let choose index =
        if index<themes.Length then PaletteEditing.chooseTheme editingDark themes.[index].id
        else PaletteEditing.chooseCustom editingDark
    let resetColors() = update(PaletteEditing.resetColors editingDark)
    let preview = new TabPreview(Name="tab-preview",Height=Dpi.scale 100,Margin=Padding(0,Dpi.scale 4,0,0),
                                 AccessibleName=tr Strings.Appearance.explorerPreview)
    /// Where the preview draws its tabs: all that a colour edit changes.
    let mutable previewHovered = false
    let mutable previewChoice = None
    let mutable previewButton = Rectangle.Empty
    let previewTabs() =
        preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)
    /// What the rest of the preview is drawn from besides its size, so it is redrawn only when one changes.
    let mutable previewFrame = None
    let mutable unifiedTabs = false
    let mutable matchCaption = true
    let mutable unifiedColorRow : SettingsRow option = None
    let mutable showGroupBorders = false
    let mutable borderStyle = GroupBorderStyle.Default
    let mutable borderRow : SettingsRow option = None
    let borderSummary (style:GroupBorderStyle) =
        let color =
            match style.color with
            | None -> tr Strings.TabMenu.borderAuto
            | Some(PaletteColor i) -> tr Strings.Settings.tabColorNames.[i]
            | Some(AccentColor source) -> tr (SystemAccent.label source)
            | Some c -> Theme.formatTabColor c
        let radius = if style.radius<0 then tr Strings.TabMenu.borderAutoRadius else tr (Strings.TabMenu.borderRadiusSummary style.radius)
        if style.width=0 then tr Strings.TabMenu.borderOff
        else String.concat " · " [sprintf "%s %d" (tr Strings.TabMenu.borderThickness) style.width;tr (Strings.TabMenu.borderPercent style.opacity);radius;color]
    // The palette alone offers some, such as the colour of a tab asking for attention.
    let colors =
        PaletteEditing.colorFields
        |> List.filter(fun (key,_,_) -> not (SettingsCatalog.paletteOnly.Contains key))
        |> List.map(fun (key,_,_) -> key,new LinkedColorInput(key,Font=SettingsUi.bodyFont()))
    let dimensionFields = SettingsCatalog.geometryNumbers

    let low,high = SettingsCatalog.columnWidthRange
    let columnWidth = new SettingsNumberInput(Minimum=decimal low,Maximum=decimal high,Font=SettingsUi.bodyFont())
    let dimensions = dimensionFields |> List.map(fun (key,get,set) ->
        let low,high = SettingsCatalog.range key
        key,get,set,new SettingsNumberInput(Minimum=decimal low,Maximum=decimal high,Font=SettingsUi.bodyFont()))
    /// Says when the text colour is shown darker or lighter than chosen, so it stays readable.
    /// Under the Tab colors heading while color coding fills the tabs: the section stays, so a
    /// search that lands here still finds its settings, and says why they are not offered.
    let codingNote = new Label(Name="colors-by-coding",AutoSize=true,Tag="muted",UseMnemonic=false,Visible=false,
                               Text=tr Strings.Appearance.colorsByCoding,Margin=Padding(0,0,0,Dpi.scale 4))
    let contrastNote = new Label(Name="contrast-note",AutoSize=true,Tag="muted",UseMnemonic=false,Visible=false,Margin=Padding(0,Dpi.scale 8,0,0))
    let contrastComparison = new ContrastComparison(Name="contrast-comparison",Visible=false)
    let isFilled() = settings.getValue("tabColorMode") :?> string <> "Off" && settings.getValue("tabColorStyle") :?> string = "Fill"
    let updateContrastNote (palette:TabPalette,effects:TabEffects) =
        if isFilled() then
            // Filled tabs take white text by design, on colours made for it: nothing to explain.
            contrastComparison.Samples <- []
            contrastNote.Visible <- false
            contrastNote.Text <- ""
        elif TabEffects.usesPicture effects then
            // The actual ink depends on the pixels below each title, not a palette swatch.
            contrastComparison.Samples <- []
            contrastNote.Visible <- true
            contrastNote.Text <- tr Strings.Themes.imageText
        else
            // A flashing tab is rare and brief, so it is adjusted quietly and left out here.
            let active = defaultArg effects.activeTextColor palette.tabTextColor
            let inactive = defaultArg effects.inactiveTextColor palette.tabTextColor
            let resolved = Theme.readableEffects palette effects
            let samples =
                [ Strings.Settings.tabActiveBgColor,palette.tabActiveBgColor,active,defaultArg resolved.gradientTextColor active
                  Strings.Settings.tabHighlightBgColor,palette.tabHighlightBgColor,active,active
                  Strings.Settings.tabNormalBgColor,palette.tabNormalBgColor,inactive,inactive ]
                |> List.map(fun (name,background,before,ink) ->
                    tr name.caption,background,before,TextContrast.readable ink background)
                |> List.filter(fun (_,_,before,after) -> after <> before)
            let adjusted = not samples.IsEmpty
            contrastComparison.Samples <- samples
            let fallback = match effects.fill,resolved.fill with GradientFill _,SolidFill -> true | _ -> false
            contrastNote.Visible <- adjusted || fallback
            contrastNote.Text <-
                if fallback then tr Strings.Themes.badGradient
                elif adjusted then tr Strings.Appearance.textAdjusted
                else ""
    /// Filled by automatic color coding, every tab takes its own color and the text that reads on
    /// it: the color rows and presets then change nothing and only invite confusion, so they are
    /// put away under the heading, which says why. With coding off or a stripe, tabs leave their
    /// colors to these rows.
    let mutable colorRows : SettingsRow list = []
    let mutable colorsSection : Control list = []
    let updateFilled() =
        let filled = isFilled()
        for row in colorRows do row.Collapsed <- filled
        for part in colorsSection do part.Visible <- not filled
        codingNote.Visible <- filled
        updateContrastNote (ThemePresets.profile editingDark settings.appearance)
    let refresh() =
        refreshing <- true
        try
            editingDark <- ThemeService.currentIsDark()
            preview.Position <- match settings.getValue("tabPosition") :?> string with "Left" -> TabDockLeft | "Right" -> TabDockRight | "Bottom" -> TabDockBottom | _ -> TabDockTop
            unifiedTabs <- (settings.getValue("tabBarMode")=box "Unified")
            matchCaption <- (settings.getValue("unifiedBackground") :?> string)="Caption"
            unifiedColorRow |> Option.iter(fun row -> row.Collapsed <- not unifiedTabs)
            showGroupBorders <- settings.getValue("showGroupBorders") :?> bool
            borderStyle <- settings.getValue "groupBorderStyle" :?> GroupBorderStyle
            borderRow |> Option.iter(fun row ->
                row.Collapsed <- not showGroupBorders
                let labels = row.GetControlFromPosition(0,0) :?> TableLayoutPanel
                let summary = borderSummary borderStyle
                labels.GetControlFromPosition(0,1).Text <- summary
                row.GetControlFromPosition(1,0).AccessibleDescription <- summary)
            preview.ColumnWidth <- settings.getValue("tabColumnWidth") :?> int
            let buttonMode = settings.getValue("tabAddButton") :?> string
            preview.ReserveAddButton <- (buttonMode="Always")
            columnWidth.Value <- decimal preview.ColumnWidth
            let settings = settings.appearance
            let palette,effects = ThemePresets.profile editingDark settings
            for row in colorRows do
                let control = row.GetControlFromPosition(1,0)
                if control.Name="tabActiveBgColor" then
                    let caption = ThemeUi.activeCaption (match effects.fill with GradientFill _ -> true | _ -> false)
                    let labels = row.GetControlFromPosition(0,0) :?> TableLayoutPanel
                    labels.GetControlFromPosition(0,0).Text <- caption
                    control.AccessibleName <- caption
            let selected = PaletteEditing.selection editingDark settings
            let entries = ThemeRegistry.withCurrent selected
            themes <- List.toArray entries
            preset.GridGroups <-
                ThemeGallery.groups (entries @ [ThemeDraft.custom settings])
                |> List.map(fun (_,title,items) -> title,List.map fst items)
            let side = ThemePresets.variantForProfile editingDark settings
            let source (theme:TabThemeDefinition) =
                if selected=Some theme.id then side else ThemeRegistry.availableSide editingDark theme
            preset.ReplaceItems(
                [| for theme in themes do yield PaletteEditing.presetLabel (source theme) settings theme
                   yield tr Strings.Appearance.custom |])
            let current = themes |> Array.tryFindIndex(fun theme -> Some theme.id=selected) |> Option.defaultValue themes.Length
            // Resolve each choice exactly as a click would, without publishing a preference.
            clearSamples()
            swatches <-
                Array.init (themes.Length+1) (fun i ->
                    let candidate = if i=current then settings else choose i settings
                    ThemePresets.variantForProfile editingDark candidate,ThemePresets.profile editingDark candidate)
            preset.ItemColors <- swatches |> Array.map(fun (_,(colors,_)) -> colors.tabActiveBgColor)
            preset.Invalidate()
            preset.SelectedIndex <- current
            fitPreset()
            browse.AccessibleDescription <- PaletteEditing.currentLabel editingDark settings+"  ·  "+tr Strings.Themes.tryEffects
            for key,editor in colors do
                editor.ShowToken(side,PaletteEditing.colorToken editingDark key settings)
                editor.FitSource()
            updateContrastNote (palette,effects)
            let geometry = settings.geometry
            tabStyle.SelectedIndex <- TabStyle.names |> List.findIndex ((=) (TabStyle.serialize geometry.style))
            for key,read,write,editor in dimensions do
                let value = decimal (read geometry)
                // Opening the page must not rewrite a legacy out-of-range value.
                editor.Minimum <- min editor.Minimum value
                editor.Maximum <- max editor.Maximum value
                editor.Value <- value
            // One height for any usual tab height: the window next to the tabs gives up the room.
            // Only tabs too tall to leave its toolbar visible make the panel grow.
            let tabHeight = ThemeService.currentAppearance().scaled.tabHeight
            preview.Height <- if preview.IsRow then max (Dpi.scale 100) (tabHeight+Dpi.scale 56+2)
                              else
                                  let hoverRoom = if buttonMode="Hover" then TabMetrics.rowStep tabHeight else 0
                                  max (Dpi.scale 145) ((preview.TabBounds tabHeight).Bottom+hoverRoom+Dpi.scale 14)
            // A reset with nothing to undo would do nothing visible, so it is not offered.
            resetColorsButton.Offered <- PaletteEditing.canReset editingDark settings
            resetLayoutButton.Offered <- not (Theme.isDefaultLayout geometry) || preview.ColumnWidth<>SettingsCatalog.columnWidthDefault
            let frame = Some(SettingsColors.current(),editingDark,settings.geometry,preview.Position,preview.ColumnWidth,unifiedTabs,matchCaption,showGroupBorders,borderStyle)
            if frame=previewFrame then preview.Invalidate(previewTabs())
            else
                previewFrame <- frame
                preview.Invalidate()
        finally refreshing <- false

    do
        let themeRow = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                            ColumnCount=2,RowCount=1,Margin=Padding(0,0,0,Dpi.scale 6))
        themeRow.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        themeRow.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let themeLabel = new Label(Text=tr Strings.Settings.theme.caption,AutoSize=true,Font=SettingsUi.sectionFont(),
                                   Anchor=AnchorStyles.Left,Margin=Padding(0,0,Dpi.scale 16,0))
        let tiles = SettingsBindings.themeTiles()
        tiles.Margin <- Padding.Empty
        tiles.Anchor <- AnchorStyles.Right
        themeRow.Controls.Add(themeLabel,0,0)
        themeRow.Controls.Add(tiles,1,0)
        themeRow.SizeChanged.Add(fun _ ->
            let available = max 1 (themeRow.ClientSize.Width - themeLabel.PreferredWidth - Dpi.scale 16)
            let target = min (Dpi.scale 420) available
            if tiles.Width <> target then tiles.Width <- target)
        SettingsUi.add table themeRow
        SettingsUi.add table preview
        let hoverPreview hovered =
            if previewHovered<>hovered then
                previewHovered <- hovered
                preview.Invalidate()
        preview.MouseMove.Add(fun e -> hoverPreview ((previewTabs()).Contains(e.Location) || previewButton.Contains(e.Location)))
        preview.MouseLeave.Add(fun _ -> hoverPreview false)
        preview.Paint.Add(fun e ->
            let p = SettingsColors.current()
            let dark = ThemeService.currentIsDark()
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            use frame = SettingsShapes.rounded (SettingsShapes.outlineRect preview.Width preview.Height) (SettingsShapes.overlayRadius())
            use frameFill = new SolidBrush(if dark then Color.FromRGB(0x343432) else Color.FromRGB(0xE8E8E5))
            use border = new Pen(p.border)
            e.Graphics.FillPath(frameFill,frame)
            e.Graphics.DrawPath(border,frame)
            let appearance =
                match previewChoice with
                | Some index when index>=0 && index<swatches.Length ->
                    let side,(palette,effects) = swatches.[index]
                    Theme.resolveWith side SystemInformation.HighContrast true settings.appearance.geometry palette effects
                    |> ThemeService.withWallpaper
                | _ -> ThemeService.currentAppearance()
            let appearance = appearance.scaled
            let appearance = if preview.IsRow then appearance else {appearance with tabHeight=max (Dpi.scale 32) appearance.tabHeight}
            let tabs = previewTabs()
            let vertical = not preview.IsRow
            let left,top = Dpi.scale 16,Dpi.scale 14
            let width = max 1 (preview.ClientSize.Width-Dpi.scale 32)
            let bodyTop = if preview.Position=TabDockTop then tabs.Bottom else top
            // The panel keeps one height; taller tabs leave less room for the window next to them.
            // Over a row of tabs the window ends in the line just above it.
            let bodyHeight =
                if preview.Position=TabDockBottom then max 0 (tabs.Top-1-bodyTop)
                else max 0 (preview.Height-bodyTop-Dpi.scale 14)
            let fill color (rect:Rectangle) =
                use brush = new SolidBrush(color)
                e.Graphics.FillRectangle(brush,rect)
            let contentColor = if dark then Color.FromRGB(0x202020) else Color.White
            let chromeColor = if dark then Color.FromRGB(0x292929) else Color.FromRGB(0xF3F3F1)
            let placeholderColor = if dark then Color.FromRGB(0x555552) else Color.FromRGB(0xC8C8C3)
            let state = e.Graphics.Save()
            e.Graphics.SetClip(Rectangle(left,bodyTop,width,bodyHeight+1))
            fill contentColor (Rectangle(left,bodyTop,width,bodyHeight))
            let toolbarHeight = Dpi.scale 28
            fill chromeColor (Rectangle(left,bodyTop,width,toolbarHeight))
            let previewLabel = tr Strings.TabMenu.borderSample
            let previewLabelFont = SettingsUi.font (SettingsUi.smallFamily()) 9.0f FontStyle.Regular
            let labelFlags = TextFormatFlags.Right ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix
            let labelSize = TextRenderer.MeasureText(previewLabel,previewLabelFont,Size.Empty,TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix)
            let toolbarLeft = if preview.Position=TabDockLeft then tabs.Right else left
            let toolbarRight = if preview.Position=TabDockRight then tabs.Left else left+width
            let labelX = toolbarRight-Dpi.scale 12-labelSize.Width
            let showLabel = labelX >= toolbarLeft+Dpi.scale 8
            let barMax = if showLabel then max 0 (labelX-(left+Dpi.scale 24)) else width/2
            let barWidth = min (Dpi.scale 180) (min (width/2) barMax)
            if barWidth>0 then
                fill placeholderColor (Rectangle(left+Dpi.scale 12,bodyTop+Dpi.scale 13,barWidth,Dpi.scale 7))
            if showLabel then
                TextRenderer.DrawText(e.Graphics,previewLabel,previewLabelFont,
                                      Rectangle(labelX,bodyTop,toolbarRight-Dpi.scale 12-labelX,toolbarHeight),
                                      p.muted,chromeColor,labelFlags)
            let sidebarWidth = min (Dpi.scale 128) (width/3)
            fill chromeColor (Rectangle(left,bodyTop+toolbarHeight,sidebarWidth,bodyHeight-toolbarHeight))
            // Skip placeholder rows when the compact horizontal preview leaves only a narrow content strip.
            if bodyHeight-toolbarHeight >= Dpi.scale 28 then
                for index in 0..1 do
                    let bounds = Rectangle(left+Dpi.scale 6,bodyTop+toolbarHeight+Dpi.scale (3+index*24),sidebarWidth-Dpi.scale 12,Dpi.scale 23)
                    if index=1 then fill p.selection bounds
                    fill placeholderColor (Rectangle(bounds.X+Dpi.scale 8,bounds.Y+Dpi.scale 10,
                                                     max 1 (bounds.Width-Dpi.scale (26+index*8)),Dpi.scale 6))
                for index in 0..1 do
                    let x = left+sidebarWidth+Dpi.scale 16
                    let y = bodyTop+toolbarHeight+Dpi.scale (3+index*24)
                    fill placeholderColor (Rectangle(x,y+Dpi.scale 4,Dpi.scale 16,Dpi.scale 17))
                    fill placeholderColor (Rectangle(x+Dpi.scale 28,y+Dpi.scale 9,
                                                     min (Dpi.scale (150-index*24)) (max 1 (width-sidebarWidth-Dpi.scale 64)),Dpi.scale 7))
            e.Graphics.DrawRectangle(border,left,bodyTop,width-1,bodyHeight)
            e.Graphics.DrawLine(border,left,bodyTop+toolbarHeight,left+width-1,bodyTop+toolbarHeight)
            e.Graphics.Restore(state)
            let unified = unifiedTabs && preview.Position=TabDockTop
            let appearance =
                if unified && matchCaption && not SystemInformation.HighContrast then UnifiedBar.matchCaption chromeColor appearance
                else appearance
            // The font real tabs use, so the preview shrinks its text with short tabs too.
            use font = TabMetrics.fontWith appearance.tabEffects.font appearance.tabHeight FontStyle.Regular
            use boldFont = TabMetrics.fontWith appearance.tabEffects.font appearance.tabHeight FontStyle.Bold
            let weight = settings.getValue("tabTextWeight") :?> string
            let stack index =
                match settings.getValue("tabStacking") :?> string,index with
                | "Dropdown",1 -> Some(DropdownHead(2,false))
                | "Accordion",1 -> Some(AccordionHead(2,true))
                | "Accordion",2 -> Some ExpandedMember
                | _ -> None
            let tint index =
                if settings.getValue("tabColorMode") :?> string = "Off" then None
                else
                    let colors = Theme.tabPalette (Theme.darkBar appearance.tabNormalBgColor)
                    Some colors.[if index=3 then 4 else index]
            let info index (caption:string) : TabDisplayInfo = {
                textFont=(if weight="All" || (weight="Active" && index=1) then boldFont else font)
                tint=tint index; colorStyle=settings.getValue("tabColorStyle") :?> string
                selected=false; stack=stack index; pinnedStack=false; numberBadge=None; bgColor=None; text=caption; icon=SystemIcons.Application
                textBrush=SystemBrushes.MenuText; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail=None; isPinned=false
                activeIndicator=settings.getValue("activeTabIndicator") :?> string
                closeButton=settings.getValue("tabCloseButton") :?> string }
            let appearance = TabGlass.centered tabs.Size appearance
            let ts : TabStripSprite<int> = {
                tabs=Map2(List2(TabThemePreview.stateTabs info))
                lorder=List2([1;2;3]);zorder=List2([1;2;3]);size=Sz(tabs.Width,tabs.Height)
                slide=None;direction=(if preview.Position=TabDockTop then TabUp else TabDown);alignment=TabLeft;onlyIcons=((settings.getValue("showIconsOnly") :?> bool) || (vertical && preview.ColumnWidth=fst SettingsCatalog.columnWidthRange));transparent=true;held=None; expandedRow=None; columnReveal=None;position=None;rowSlide=None;showAddButton=TabAddButton.visible (settings.getValue("tabAddButton") :?> string) previewHovered; reserveAddButton=preview.ReserveAddButton; buttonScreen=None; windowRight=None; visibleSpan=None; centerShift=0.0;blocked=[]; dock=preview.Position; scrollOffset=0; scrollExpansion=0.0f
                appearance=appearance;hover=TabThemePreview.hovered;captured=None }
            let ts = ts.anchorStacks()
            let image = ts.render
            use bitmap = (if unified then UnifiedBar.compose ts.barAppearance ts.renderBounds ts.size.Size image else image).bitmap
            previewButton <-
                match ts.buttonPlacement with
                | Some(_,r) -> Rectangle(tabs.X+r.X,tabs.Y+r.Y,r.Width,r.Height)
                | None -> Rectangle.Empty
            e.Graphics.DrawImageUnscaled(bitmap,tabs.Left+ts.renderBounds.X,tabs.Top+ts.renderBounds.Y)
            if showGroupBorders then
                let color = GroupBorder.color (Theme.darkBar appearance.tabNormalBgColor) p.accent None borderStyle.color
                let ink = if SystemInformation.HighContrast then SystemColors.Highlight else color
                let radius = if borderStyle.radius<0 then GroupBorder.automaticRadius SystemCorners.supported.Value false 0 else borderStyle.radius
                let ink = Color.FromArgb(int (GroupBorder.alpha false true borderStyle.opacity),ink)
                let body = Rectangle(left,bodyTop,width,bodyHeight+1)
                let bar =
                    if unified then GroupBorder.extension body tabs
                    elif not borderStyle.includeTabs then Rectangle.Empty
                    else
                        let r = ts.outlineBounds
                        GroupBorder.extension body (Rectangle(tabs.X+r.X,tabs.Y+r.Y,r.Width,r.Height))
                if bar.IsEmpty then
                    let state = e.Graphics.Save()
                    e.Graphics.TranslateTransform(float32 left,float32 bodyTop)
                    GroupBorder.paint e.Graphics body.Size ink borderStyle.width radius
                    e.Graphics.Restore(state)
                else
                    use image = GroupBorder.renderJoined body bar ink borderStyle.width radius
                    e.Graphics.DrawImageUnscaled(image,Rectangle.Union(body,bar).Location))
        // Beside the preview, which shows the change at once.
        let styleCard = new SettingsCard()
        SettingsUi.add table styleCard
        // The quick picker and gallery change the same selection. Keep the
        // colour section below for edits to the chosen theme.
        let picker = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false)
        preset.Name <- "palette-preset"
        preset.AccessibleName <- tr Strings.Themes.title
        preset.PreferredColumns <- 3
        preset.RowHeight <- Some 26
        preset.SearchCue <- Some(tr Strings.Themes.search)
        preset.SearchAliases <- fun index ->
            if index>=0 && index<themes.Length then ThemeRegistry.searchNames themes.[index]
            else Localization.all Strings.Appearance.custom
        preset.ItemGlyphWidth <- 34
        preset.ItemGlyph <- Some paintSample
        prepareSamples()
        let fullName = SettingsPartHover(preset)
        preset.MouseHover.Add(fun _ ->
            if preset.PreferredLabelWidth>preset.Width then
                fullName.Show(preset.Text,preset.ClientRectangle))
        preset.MouseDown.Add(fun _ -> fullName.Hide())
        preset.TextChanged.Add(fun _ -> fullName.Hide())
        preset.Margin <- Padding.Empty
        browse.Margin <- Padding(Dpi.scale 8,0,0,0)
        browse.Anchor <- AnchorStyles.Left
        picker.Controls.AddRange [|preset :> Control;browse|]
        SettingsUi.row styleCard (tr Strings.Themes.title) "" picker
        browse.Click.Add(fun _ -> TabThemeWindows.show (panel.FindForm()) settings BrowseThemes)
        preset.PreviewItemChanged.Add(fun index ->
            previewChoice <- index
            if not preview.IsDisposed then preview.Invalidate())
        preset.SelectedIndexChanged.Add(fun _ ->
            if not refreshing && preset.SelectedIndex>=0 then update (choose preset.SelectedIndex))
        preset.Chosen.Add(fun index ->
            if not refreshing && ThemePresets.variantForProfile editingDark settings.appearance<>editingDark then
                update (choose index))
        SettingsUi.settingRow styleCard "tabStyle" tabStyle
        let indicator = SettingsBindings.choiceRow styleCard "active-tab-indicator"
        indicator.SelectedIndexChanged.Add(fun _ -> preview.Invalidate())
        // Which tabs get a color and how it shows, side by side in one row. Search still finds
        // each list by its own setting.
        let colorMode = SettingsBindings.choice "tab-color-mode"
        let colorStyle = SettingsBindings.choice "tab-color-style"
        colorMode.Margin <- Padding.Empty
        colorStyle.Margin <- Padding(Dpi.scale 8,0,0,0)
        coloring.Controls.Add(colorMode)
        coloring.Controls.Add(colorStyle)
        SettingsUi.settingRow styleCard "tab-color-mode" coloring
        coloring.Name <- "tab-color-coding"
        colorMode.Name <- "tab-color-mode"
        colorMode.AccessibleName <- tr Strings.Settings.tabColorMode.caption
        colorMode.AccessibleDescription <- coloring.AccessibleDescription
        colorStyle.Name <- "tab-color-style"
        colorStyle.AccessibleName <- tr Strings.Settings.tabColorStyle.caption
        coloring.SizeChanged.Add(fun _ -> fitPreset())
        browse.SizeChanged.Add(fun _ -> fitPreset())
        fitPreset()
        for choice in [colorMode;colorStyle] do choice.SelectedIndexChanged.Add(fun _ -> preview.Invalidate(); updateFilled())
        resetColorsButton.Margin <- Padding(0,0,Dpi.scale 6,0)
        swapColorsButton.Margin <- Padding.Empty
        SettingsUi.sectionHeading table (tr Strings.Appearance.tabColors) [resetColorsButton;swapColorsButton]
        codingNote.MaximumSize <- Size(Dpi.scale 700,0)
        SettingsUi.notice codingNote
        SettingsUi.add table codingNote
        let colorsCard = new SettingsCard()
        SettingsUi.add table colorsCard
        colorRows <-
            [ for key,editor in colors do
                yield SettingsUi.settingRowControl colorsCard key editor ]
        colorsSection <- [resetColorsButton;swapColorsButton;preset;colorsCard]
        contrastNote.MaximumSize <- Size(Dpi.scale 700,0)
        SettingsUi.notice contrastNote
        SettingsUi.add table contrastNote
        SettingsUi.add table contrastComparison
        resetColorsButton.Click.Add(fun _ -> resetColors())
        swapColorsButton.Click.Add(fun _ ->
            update (PaletteEditing.swapColors editingDark))
        let textCard = new SettingsCard(Margin=Padding(0,Dpi.scale 24,0,0))
        SettingsUi.add table textCard
        let textBold = SettingsBindings.choiceRow textCard "tab-text-bold"
        textBold.SelectedIndexChanged.Add(fun _ -> preview.Invalidate())
        SettingsUi.sectionHeading table (tr Strings.Appearance.show) []
        let showCard = new SettingsCard()
        SettingsUi.add table showCard
        SettingsBindings.toggleRow showCard "icons-only"
        let closeButton = SettingsBindings.choice "tab-close-button"
        closeButton.SelectedIndexChanged.Add(fun _ -> preview.Invalidate())
        SettingsUi.settingRow showCard "tab-close-button" closeButton
        let addButton = SettingsBindings.choiceRow showCard "tab-add-button"
        addButton.SelectedIndexChanged.Add(fun _ -> refresh())
        SettingsBindings.toggleRow showCard "group-borders"
        let editBorder = SettingsUi.button (tr Strings.Common.edit)
        let row = SettingsUi.settingRowWith showCard "group-border-style" (borderSummary borderStyle) editBorder
        row.Padding <- Padding(Dpi.scale 24,row.Padding.Top,0,row.Padding.Bottom)
        borderRow <- Some row
        row.Collapsed <- not showGroupBorders
        editBorder.Click.Add(fun _ -> BorderEditorPopup.showGlobal settings (panel.RectangleToScreen(panel.ClientRectangle)))
        SettingsUi.sectionHeading table (tr Strings.Appearance.tabBar) []
        let barCard = new SettingsCard()
        SettingsUi.add table barCard
        let barMode = SettingsBindings.choiceRow barCard "tab-bar-mode"
        let background = SettingsBindings.choice "unified-background"
        let backgroundRow = SettingsUi.settingRowControl barCard "unified-background" background
        backgroundRow.Padding <- Padding(Dpi.scale 24,backgroundRow.Padding.Top,0,backgroundRow.Padding.Bottom)
        unifiedColorRow <- Some backgroundRow
        backgroundRow.Collapsed <- not unifiedTabs
        let stacking = SettingsBindings.choiceRow barCard "tab-stacking"
        stacking.SelectedIndexChanged.Add(fun _ -> preview.Invalidate())
        let lists = [tabStyle;barMode;background;stacking;indicator;textBold;closeButton;addButton;preset]
        let listWidth = lists |> List.map(fun list -> list.Width) |> List.max
        for list in lists do list.Width <- listWidth
        let opacityLow,opacityHigh = SettingsCatalog.opacityRange
        let opacity = new SettingsNumberInput(Minimum=decimal opacityLow,Maximum=decimal opacityHigh,Font=SettingsUi.bodyFont(),
                                              Value=decimal (match settings.getValue("tabOpacity") with :? int as value -> value | _ -> SettingsCatalog.opacityDefault))
        opacity.ValueChanged.Add(fun _ -> settings.setValue("tabOpacity",box(int opacity.Value)))
        SettingsBindings.follow opacity "tabOpacity" (fun value ->
            match value with :? int as percent when decimal percent<>opacity.Value -> opacity.Value <- decimal percent | _ -> ())
        SettingsUi.settingRow textCard "tabOpacity" opacity
        SettingsUi.sectionHeading table (tr Strings.Appearance.tabLayout) [resetLayoutButton]
        let layoutCard = new SettingsCard()
        SettingsUi.add table layoutCard
        for key,read,write,editor in dimensions do SettingsUi.settingRow layoutCard key editor
        SettingsUi.settingRow layoutCard "tabColumnWidth" columnWidth
        columnWidth.ValueChanged.Add(fun _ ->
            if not refreshing then settings.setValue("tabColumnWidth",box(int columnWidth.Value)))
        resetLayoutButton.Click.Add(fun _ ->
            update Theme.resetLayout
            settings.setValue("tabColumnWidth",box SettingsCatalog.columnWidthDefault))
        updateFilled()
        refresh()
        tabStyle.SelectedIndexChanged.Add(fun _ ->
            if not refreshing && tabStyle.SelectedIndex>=0 then
                let style = TabStyle.parse TabStyle.names.[tabStyle.SelectedIndex]
                update(fun s -> {s with geometry={s.geometry with style=style}}))
        for key,editor in colors do
            editor.TokenChanged.Add(fun token ->
                if not refreshing then
                    token |> Option.iter(fun value -> update (PaletteEditing.setColor editingDark key value)))
        for key,read,write,editor in dimensions do
            editor.ValueChanged.Add(fun _ ->
                if not refreshing then
                    update(fun s -> {s with geometry=write (int editor.Value) s.geometry}))
        ThemeBinding.watch panel refresh
        let subscriptions =
            ["tabPosition";"tabColumnWidth";"showIconsOnly";"tabBarMode";"unifiedBackground";"showGroupBorders";"groupBorderStyle"] |> List.map(fun key ->
                settings.notifyValue key (fun _ ->
                    if not panel.IsDisposed && panel.IsHandleCreated then
                        try panel.BeginInvoke(Action(fun () -> if not panel.IsDisposed then refresh())) |> ignore
                        with :? InvalidOperationException -> ()))
        panel.Disposed.Add(fun _ -> subscriptions |> List.iter(fun subscription -> subscription.Dispose()))

    interface ISettingsView with
        member _.key = AppearanceSettings
        member _.title = tr Strings.Pages.appearance
        member _.control = panel :> Control
