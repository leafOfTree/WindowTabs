namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// Native radio selection, keyboard navigation and accessibility with a drawn
/// check mark so the selected color stays clear on both light and dark swatches.
type private BorderSwatch(ink:Color,name:string,theme:SettingsPalette) =
    inherit RadioButton(AccessibleName=name,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,
                        BackColor=theme.background,UseVisualStyleBackColor=false)
    override this.OnPaint(e) =
        let g = e.Graphics
        let px n = float32 (Dpi.scale n)
        let side = float32 (min this.ClientSize.Width this.ClientSize.Height)
        let rect = RectangleF((float32 this.ClientSize.Width-side)/2.0f,(float32 this.ClientSize.Height-side)/2.0f,side,side)
        let inset n = RectangleF.Inflate(rect,-px n,-px n)
        g.Clear(theme.background)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let fill = if this.Enabled then ink else Color.FromArgb(110,theme.disabledText)
        use brush = new SolidBrush(fill)
        g.FillEllipse(brush,inset 5)
        use edge = new Pen(Color.FromArgb(90,theme.text),1.0f)
        g.DrawEllipse(edge,inset 5)
        if this.Enabled && (this.Checked || this.Focused || this.ClientRectangle.Contains(this.PointToClient(Cursor.Position))) then
            use ring = new Pen((if this.Focused then theme.accent else theme.text),px (if this.Checked then 2 else 1))
            g.DrawEllipse(ring,inset 2)
        if this.Checked then
            let cx,cy = rect.X+side/2.0f,rect.Y+side/2.0f
            use mark = new Pen((if Theme.darkBar ink then Color.White else Color.Black),px 2)
            mark.LineJoin <- Drawing2D.LineJoin.Round
            g.DrawLines(mark,[|PointF(cx-px 5,cy);PointF(cx-px 1,cy+px 4);PointF(cx+px 5,cy-px 4)|])

/// The number field owns the value and keyboard focus, including during a drag.
type private BorderSlider(field:SettingsNumberInput,theme:SettingsPalette,dragChanged:bool -> unit) as this =
    inherit Control(TabStop=false,Cursor=Cursors.Hand,AccessibleRole=AccessibleRole.Slider,
                    AccessibleName=field.AccessibleName,BackColor=theme.background)
    let inset = Dpi.scale 9
    let span() = max 1 (this.Width-2*inset)
    let range = field.Maximum - field.Minimum
    let mutable dragOffset = None
    let setAt x =
        let offset = max 0 (min (span()) (x-inset))
        if dragOffset <> Some offset then
            let first = dragOffset.IsNone
            dragOffset <- Some offset
            if first then dragChanged true
            let value = field.Minimum + Math.Round(decimal offset * range / decimal (span()),MidpointRounding.AwayFromZero)
            if first || field.Value<>value then field.Value <- value
            this.Invalidate()
    let finish() =
        if dragOffset.IsSome then
            dragOffset <- None
            this.Invalidate()
            dragChanged false
    do
        this.DoubleBuffered <- true
        field.ValueChanged.Add(fun _ -> this.Invalidate())
        field.EnabledChanged.Add(fun _ -> this.Enabled <- field.Enabled)
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            field.TextBox.Focus() |> ignore
            this.Capture <- true
            setAt e.X
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        if dragOffset.IsSome && e.Button=MouseButtons.Left then setAt e.X
    override this.OnMouseUp(e) =
        if dragOffset.IsSome && e.Button=MouseButtons.Left then
            setAt e.X
            finish()
        base.OnMouseUp(e)
    override this.OnMouseCaptureChanged(e) =
        base.OnMouseCaptureChanged(e)
        if not this.Capture then finish()
    override this.OnPaint(e) =
        let g = e.Graphics
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let offset =
            match dragOffset with
            | Some pixels -> pixels
            | None -> int (Math.Round(decimal (span()) * (field.Value-field.Minimum) / range))
        let x = inset + offset
        let y = this.Height/2
        let ink = if this.Enabled then theme.accent else theme.disabledText
        use rail = new Pen((if this.Enabled then theme.muted else theme.border),float32 (Dpi.scale 3))
        rail.StartCap <- Drawing2D.LineCap.Round
        rail.EndCap <- Drawing2D.LineCap.Round
        g.DrawLine(rail,inset,y,inset+span(),y)
        rail.Color <- ink
        g.DrawLine(rail,inset,y,x,y)
        let circle color radius =
            let r = Dpi.scale radius
            use brush = new SolidBrush(color:Color)
            g.FillEllipse(brush,x-r,y-r,2*r,2*r)
        circle theme.border 8
        circle theme.surface 7
        circle ink (if dragOffset.IsSome then 4 else 5)

/// The settings page and each group's own STA use the same editor.
type BorderEditorWindow(initial:GroupBorderStyle,ink:TabColorChoice option -> Color,
                        hint:string,apply:GroupBorderStyle -> unit,?matchedRadius:int,
                        ?useGlobal:unit -> GroupBorderStyle,?followsGlobal:bool,?isGlobal:bool,?globalEnabled:unit -> bool,
                        ?readCurrent:unit -> GroupBorderStyle * bool) =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                 TopMost=true,KeyPreview=true,AutoScaleMode=AutoScaleMode.None,Text=tr Strings.TabMenu.groupBorder)
    let palette = SettingsColors.current()
    let px = Dpi.scale
    let globalEditor = defaultArg isGlobal false
    let drawClose (g:Graphics) (bounds:Rectangle) (color:Color) =
        let r = Rectangle.Inflate(bounds,-px 3,-px 3)
        use pen = new Pen(color,Dpi.scaleF 1.4 |> float32)
        g.DrawLine(pen,r.Left,r.Top,r.Right,r.Bottom)
        g.DrawLine(pen,r.Left,r.Bottom,r.Right,r.Top)
    let closeButton = new SettingsIconButton(CustomIcon drawClose,tr Strings.TabMenu.close,Name="border-close")
    let resetText = if useGlobal.IsSome then Strings.TabMenu.useGlobalBorder else Strings.TabMenu.borderReset
    let reset = new SettingsResetButton(tr resetText,Name="border-reset")
    let number caption minimum maximum current =
        let field = new SettingsNumberInput(AccessibleName=tr caption,Minimum=decimal minimum,Maximum=decimal maximum,
                                            Value=decimal current,Font=SettingsUi.bodyFont())
        field.ApplyTheme()
        field.PlaceOn(palette.background)
        field
    let thickness = number Strings.TabMenu.borderThickness 0 GroupBorder.widthLimit initial.width
    let automaticRadius = defaultArg matchedRadius (GroupBorder.automaticRadius SystemCorners.supported.Value false 0)
    let radiusValue n = if n<0 then automaticRadius else n
    let rounding = number Strings.TabMenu.borderCornerRadius 0 GroupBorder.radiusLimit (radiusValue initial.radius)
    let matchWindow = new SettingsToggle(Checked=(initial.radius<0),AccessibleName=tr Strings.TabMenu.borderMatch)
    let includeTabs = new SettingsToggle(Checked=initial.includeTabs,Name="border-include-tabs",AccessibleName=tr Strings.TabMenu.borderTabs)
    let activeText = Strings.TabMenu.borderActiveOnly
    let activeOnly = new SettingsToggle(Checked=initial.activeOnly,Name="active-group-border-only",
                                        AccessibleName=tr activeText)
    let opacity = number Strings.TabMenu.borderOpacityUnit 1 100 initial.opacity
    let auto = new SettingsToggle(AccessibleName=tr Strings.TabMenu.borderAuto)
    let colorInput = new SettingsColorInput(AccessibleName=tr Strings.TabMenu.borderPalette,Font=SettingsUi.bodyFont())
    let colorEditor = colorInput :> IPropEditor
    let hex = colorInput.TextBox
    let validHex() = (SettingsHex.parse hex.Text).IsSome
    let mutable last = initial
    let mutable inherited = defaultArg followsGlobal false
    let mutable visibility = initial.visibility
    let mutable selected = initial.color
    let values() =
        { visibility=visibility;width=int thickness.Value;radius=(if matchWindow.Checked then -1 else int rounding.Value)
          color=selected;opacity=int opacity.Value;includeTabs=includeTabs.Checked;activeOnly=activeOnly.Checked }
    let save() =
        let shape = values()
        if shape<>last then
            last <- shape
            inherited <- false
            apply shape
        reset.Offered <- if useGlobal.IsSome then not inherited else shape<>GroupBorderStyle.Default

    member val Area = Rectangle.Empty with get,set
    member _.Thickness = thickness
    member _.Rounding = rounding
    member _.MatchWindow = matchWindow
    member _.OpacityInput = opacity
    member _.HexInput = hex
    member _.GroupColorToggle = auto
    member _.ColorInput = colorInput

    override this.ProcessCmdKey(msg:byref<Message>,keys:Keys) =
        match keys with
        | Keys.Enter | Keys.Escape -> this.Close(); true
        | _ -> base.ProcessCmdKey(&msg,keys)

    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW
        cp.ClassStyle <- cp.ClassStyle ||| SystemCorners.shadowClassStyle()
        cp

    /// Let Windows handle caption drags, including moves between monitors.
    override this.WndProc(message:byref<Message>) =
        base.WndProc(&message)
        if message.Msg=WindowMessages.WM_NCHITTEST && message.Result=IntPtr(HitTestMousePositionCodes.HTCLIENT) then
            let point = this.PointToClient(Point(int (message.LParam.ToInt64())))
            if point.Y<px 50+this.AutoScrollPosition.Y && not (closeButton.Bounds.Contains point || (reset.Offered && reset.Bounds.Contains point)) then
                message.Result <- IntPtr(HitTestMousePositionCodes.HTCAPTION)

    override this.OnLoad(e) =
        this.DoubleBuffered <- true
        this.BackColor <- palette.background
        this.ForeColor <- palette.text
        this.Font <- SettingsUi.bodyFont()
        this.Text <- tr (if globalEditor then Strings.TabMenu.globalBorder else Strings.TabMenu.groupBorder)
        let area = if this.Area.IsEmpty then Screen.FromPoint(Cursor.Position).WorkingArea else this.Area
        let work = Screen.FromRectangle(area).WorkingArea
        // Keep the compact spacing available on short screens at high DPI.
        let switchSpace = if globalEnabled.IsSome then 42 else 0
        let expandedHeight n = 635+9*n+switchSpace
        let gap = [10.. -1..1] |> List.tryFind(fun n -> px (expandedHeight n+16)<=work.Height) |> Option.defaultValue 0
        this.ClientSize <- Size(px 400,px (expandedHeight gap))
        let place (c:Control) x y w h =
            c.SetBounds(px x,px y,px w,px h)
            this.Controls.Add(c)
        let label text y =
            let caption = new Label(Text=tr text,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false)
            place caption 22 y 210 34
            caption
        let titleWidth = TextRenderer.MeasureText(this.Text,SettingsUi.sectionFont()).Width
        place reset 0 13 28 28
        reset.Left <- px 28 + min titleWidth (px 288)
        place closeButton 352 11 32 32
        closeButton.Click.Add(fun _ -> this.Close())
        let mutable resetting = false
        let mutable syncVisibility = ignore
        let mutable dragging = false
        let edited() =
            if not resetting then
                // Preview locally so a drag neither updates every group nor collapses the row at zero.
                if dragging then
                    this.Invalidate(Rectangle(px 22,px 50+this.AutoScrollPosition.Y,px 356,px 76))
                else
                    save()
                    syncVisibility()
                    this.Invalidate()
        let dragChanged active =
            dragging <- active
            if not active then edited()
        this.FormClosing.Add(fun _ -> if dragging then save())
        let row (field:SettingsNumberInput) name y sliderName =
            let caption = label name y
            let height = max (px 20) (caption.GetPreferredSize(Size(caption.Width,0)).Height)
            caption.SetBounds(px 22,px (y+16)-height,px 210,height)
            let slider = new BorderSlider(field,palette,dragChanged,Name=sliderName)
            place slider 16 (y+16) 208 22
            place field 238 y 140 34
            field.ValueChanged.Add(fun _ -> edited())
            [caption :> Control;slider :> Control;field :> Control]
        let heading text y =
            let title = label text y
            title.Font <- SettingsUi.subsectionFont()
            title.Height <- max (px 24) (title.GetPreferredSize(Size(title.Width,0)).Height)
            title
        let appearance = heading Strings.Pages.appearance (134+gap+switchSpace)
        let toggleLabel text y =
            let caption = label text y
            caption.Width <- px 304
            caption.Height <- max caption.Height (caption.GetPreferredSize(Size(caption.Width,0)).Height)
            caption
        let switchRow = globalEnabled |> Option.map(fun enabled ->
            let caption = toggleLabel Strings.TabMenu.showGroupBorder (130+gap)
            let toggle = new SettingsToggle(Name="group-border-visible",AccessibleName=caption.Text)
            place toggle 336 (133+gap) 42 28
            let mutable syncing = false
            syncVisibility <- fun () ->
                syncing <- true
                try toggle.Checked <- (values()).enabledFor (enabled())
                finally syncing <- false
            toggle.CheckedChanged.Add(fun _ ->
                if not syncing then
                    let next = (values()).withVisibility toggle.Checked
                    visibility <- next.visibility
                    thickness.Value <- decimal next.width
                    edited())
            caption,toggle)
        let rowTop index = 166+gap+switchSpace+index*(42+gap)
        let widthRow = row thickness Strings.TabMenu.borderThickness (rowTop 0) "border-width-slider"
        let opacityRow = row opacity Strings.TabMenu.borderOpacityUnit (rowTop 1) "border-opacity-slider"
        let matchLabel = toggleLabel Strings.TabMenu.borderMatch (rowTop 2)
        let cornerHelp = new SettingsHelpButton(tr Strings.TabMenu.borderCornerHint,Name="border-corner-help",AccessibleName=matchLabel.Text)
        // Label and TextRenderer can disagree about wrapping on different Windows fonts.
        matchLabel.Width <- min (px 280) (matchLabel.GetPreferredSize(Size.Empty).Width + px 2)
        matchLabel.Height <- max (px 34) (matchLabel.GetPreferredSize(Size(matchLabel.Width,0)).Height)
        place cornerHelp 0 (rowTop 2+5) 24 24
        cornerHelp.Left <- matchLabel.Right+px 4
        place matchWindow 336 (rowTop 2+3) 42 28
        let radiusRow = row rounding Strings.TabMenu.borderCornerRadius (rowTop 3) "border-radius-slider"
        let autoLabel = toggleLabel Strings.TabMenu.borderAuto (rowTop 4)
        place auto 336 (rowTop 4+3) 42 28
        let tips = new ToolTip()
        this.Disposed.Add(fun _ -> tips.Dispose())
        let colorLabel = label Strings.TabMenu.borderPalette (rowTop 6)
        colorInput.ApplyTheme()
        colorInput.PlaceOn(palette.background)
        place colorInput 238 (rowTop 6) 140 34
        let swatches =
            Theme.tabColorOrder |> List.mapi(fun pos index ->
                let choice = PaletteColor index
                let name = tr Strings.Settings.tabColorNames.[index]
                let swatch = new BorderSwatch(ink (Some choice),name,palette)
                place swatch (20+(pos%9)*40) 0 38 36
                tips.SetToolTip(swatch,name)
                choice,swatch)
        let mutable syncing = false
        let mutable manual = defaultArg initial.color (CustomColor(ink None))
        let select choice =
            if not syncing then
                syncing <- true
                try
                    selected <- choice
                    choice |> Option.iter(fun c -> manual <- c)
                    auto.Checked <- choice.IsNone
                    for c,swatch in swatches do
                        swatch.Checked <- (choice=Some c)
                    colorEditor.value <- box (ink choice)
                    edited()
                finally syncing <- false
        auto.CheckedChanged.Add(fun _ -> select (if auto.Checked then None else Some manual))
        for c,swatch in swatches do
            swatch.CheckedChanged.Add(fun _ -> if swatch.Checked then select (Some c))
        let custom (color:Color) =
            if not syncing && not auto.Checked && color.ToArgb()<>(ink selected).ToArgb() then select (Some(CustomColor color))
        colorEditor.changed.Add(fun () -> custom (unbox colorEditor.value))
        hex.TextChanged.Add(fun _ ->
            GroupBorder.tryHex hex.Text |> Option.iter(fun c -> custom (ink (Some c)))
            colorLabel.Text <- tr (if validHex() then Strings.TabMenu.borderPalette else Strings.TabMenu.borderInvalid))
        let divider = new Panel(Name="border-divider",BackColor=palette.border)
        place divider 22 0 356 1
        let behavior = heading Strings.TabMenu.borderBehavior 0
        let tabsLabel = toggleLabel Strings.TabMenu.borderTabs 0
        place includeTabs 336 0 42 28
        includeTabs.CheckedChanged.Add(fun _ -> edited())
        let activeLabel = toggleLabel activeText 0
        place activeOnly 336 0 42 28
        activeOnly.CheckedChanged.Add(fun _ -> edited())
        select initial.color
        let loadStyle (style:GroupBorderStyle) =
            resetting <- true
            try
                visibility <- style.visibility
                thickness.Value <- decimal style.width
                matchWindow.Checked <- style.radius<0
                rounding.Value <- decimal (radiusValue style.radius)
                opacity.Value <- decimal style.opacity
                includeTabs.Checked <- style.includeTabs
                activeOnly.Checked <- style.activeOnly
                select style.color
            finally resetting <- false
            edited()
        reset.Click.Add(fun _ ->
            match useGlobal with
            | None -> loadStyle GroupBorderStyle.Default
            | Some inheritStyle ->
                last <- inheritStyle()
                inherited <- true
                loadStyle last)
        // The modeless editor may have been left open while the palette or another editor changed the settings.
        this.Activated.Add(fun _ ->
            readCurrent |> Option.iter(fun read ->
                let style,following = read()
                if style<>last || following<>inherited then
                    last <- style
                    inherited <- following
                    loadStyle style)
            syncVisibility()
            this.Invalidate())
        let dismiss = SettingsUi.button (tr Strings.TabMenu.close)
        dismiss.Name <- "border-footer-close"
        dismiss.Kind <- SettingsButtonKind.Primary
        dismiss.AutoSize <- false
        place dismiss 300 0 84 32
        dismiss.Click.Add(fun _ -> this.Close())
        let details : Control list =
            widthRow @ opacityRow @
            [appearance;matchLabel;cornerHelp;matchWindow;autoLabel;auto;divider;behavior;tabsLabel;includeTabs;activeLabel;activeOnly]
        let reflow() =
            this.AutoScrollPosition <- Point.Empty
            this.SuspendLayout()
            let expanded = switchRow |> Option.forall(fun (_,toggle) -> toggle.Checked)
            for control in details do control.Visible <- expanded
            let autoRow = if matchWindow.Checked then 3 else 4
            for control in radiusRow do control.Visible <- expanded && not matchWindow.Checked
            autoLabel.Top <- px (rowTop autoRow)
            auto.Top <- px (rowTop autoRow+3)
            let colorTop = rowTop (autoRow+1)
            let swatchTop = colorTop+40+gap/2
            let pitch = 36+gap/2
            for control in [colorLabel :> Control;colorInput :> Control] do
                control.Top <- px colorTop
                control.Visible <- expanded && not auto.Checked
            swatches |> List.iteri(fun i (_,swatch) ->
                swatch.Top <- px (swatchTop+i/9*pitch)
                swatch.Visible <- expanded && not auto.Checked)
            let bottom = if auto.Checked then auto.Top+auto.Height else px (swatchTop+pitch+36)
            divider.Top <- bottom+px (10+gap)
            behavior.Top <- divider.Bottom+px (8+gap/2)
            tabsLabel.Top <- behavior.Bottom+px 4
            includeTabs.Top <- tabsLabel.Top+px 3
            activeLabel.Top <- tabsLabel.Bottom+px (4+gap/2)
            activeOnly.Top <- activeLabel.Top+(activeLabel.Height-activeOnly.Height)/2
            let last = match switchRow with Some(caption,_) when not expanded -> caption | _ -> activeLabel
            dismiss.Top <- last.Bottom+px 12
            let currentWork = if this.Visible then Screen.FromControl(this).WorkingArea else work
            let height = dismiss.Bottom+px 16
            let available = currentWork.Height-px 16
            this.AutoScroll <- height>available
            this.AutoScrollMinSize <- if this.AutoScroll then Size(0,height) else Size.Empty
            this.ClientSize <- Size(px 400,min height available)
            if this.Bottom>currentWork.Bottom then this.Top <- max currentWork.Top (currentWork.Bottom-this.Height)
            this.ResumeLayout()
        matchWindow.CheckedChanged.Add(fun _ -> reflow(); edited())
        auto.CheckedChanged.Add(fun _ -> reflow())
        switchRow |> Option.iter(fun (_,toggle) -> toggle.CheckedChanged.Add(fun _ -> reflow()))
        reflow()
        SystemCorners.keep this (fun () -> palette.border) |> ignore
        this.Location <- Point(area.Left+(area.Width-this.Width)/2 |> min (work.Right-this.Width) |> max work.Left,
                               area.Top+(area.Height-this.Height)/2 |> min (work.Bottom-this.Height) |> max work.Top)
        base.OnLoad(e)

    override this.OnShown(e) =
        base.OnShown(e)
        this.Activate()
        this.ActiveControl <- null

    override this.OnScroll(e) =
        base.OnScroll(e)
        this.Invalidate()

    override this.OnPaint(e) =
        base.OnPaint(e)
        let g = e.Graphics
        g.TranslateTransform(0.f,float32 this.AutoScrollPosition.Y)
        TextRenderer.DrawText(g,this.Text,SettingsUi.sectionFont(),Rectangle(px 22,px 10,px 288,px 34),palette.text,
                              TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)
        if not SystemCorners.supported.Value then
            use pen = new Pen(palette.border)
            g.DrawRectangle(pen,0,0,this.ClientSize.Width-1,this.ClientSize.Height-1)
        let size = Size(px 356,px 76)
        let state = g.Save()
        g.TranslateTransform(float32 (px 22),float32 (px 50))
        let style = values()
        let style =
            match globalEnabled with
            | Some enabled when not (style.enabledFor (enabled())) -> {style with width=0}
            | _ -> style
        let radius = radiusValue style.radius
        let color = if SystemInformation.HighContrast then SystemColors.Highlight else ink selected
        let ink = Color.FromArgb(int (GroupBorder.alpha false true style.opacity),color)
        let top = if style.includeTabs then px 18 else 0
        let body = Rectangle(0,top,size.Width,size.Height-top)
        use sample = DrawingPaths.rounded (RectangleF.op_Implicit body) (min (float32 body.Height/2.f) (float32 (px radius)))
        use fill = new SolidBrush(palette.surface)
        g.FillPath(fill,sample)
        if style.includeTabs then
            let tabs = Rectangle(px 46,0,px 264,top)
            use header = DrawingPaths.rounded (RectangleF.op_Implicit tabs) (float32 (min (px radius) (top/2)))
            g.FillPath(fill,header)
            use separator = new Pen(palette.muted,float32 (max 1 (px 1)))
            for i in [1;2] do
                let x = tabs.Left+i*tabs.Width/3
                g.DrawLine(separator,x,px 7,x,top-px 1)
            use edge = GroupBorder.renderJoined body tabs ink style.width radius
            g.DrawImageUnscaled(edge,0,0)
        else GroupBorder.paint g size ink style.width radius
        g.Restore(state)
        let caption =
            match selected with
            | _ when style.width=0 -> tr Strings.TabMenu.borderOff
            | Some(PaletteColor i) when hint=tr Strings.TabMenu.borderSample -> tr Strings.Settings.tabColorNames.[i]
            | _ -> hint
        TextRenderer.DrawText(g,caption,this.Font,Rectangle(px 48,px 66+top/2,px 304,px 44),palette.text,
                              TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.WordBreak)

module BorderEditorPopup =
    // Each group has its own STA, and the settings editor lives on the main STA.
    let private current = new Threading.ThreadLocal<BorderEditorWindow option>()
    let private openEditor create =
        match current.Value with
        | Some window when not window.IsDisposed -> window.Activate()
        | _ ->
            let window : BorderEditorWindow = create()
            current.Value <- Some window
            window.Disposed.Add(fun _ -> current.Value <- None)
            window.Show()

    let show (group:WindowGroup) (area:Rectangle) = openEditor <| fun () ->
        let hint =
            if group.alwaysOnTop then Strings.TabMenu.borderPinned
            elif group.windows.count<2 then Strings.TabMenu.borderSingle
            else Strings.TabMenu.borderSample
        let radius = GroupBorder.windowRadius group.topWindow area group.isMaximized.value -1
        let inheritStyle() =
            group.run UseGlobalBorder
            group.globalBorderStyle
        let window = new BorderEditorWindow(group.borderStyle,group.borderInk,tr hint,
                                            (SetGroupBorder >> group.run),matchedRadius=radius,Area=area,
                                            useGlobal=inheritStyle,followsGlobal=group.borderOverrideStyle.IsNone,
                                            globalEnabled=(fun () -> group.groupBordersEnabled),
                                            readCurrent=(fun () -> group.borderStyle,group.borderOverrideStyle.IsNone))
        window.Activated.Add(fun _ -> group.previewBorder true)
        window.Deactivate.Add(fun _ -> group.previewBorder false)
        window.FormClosed.Add(fun _ -> group.previewBorder false)
        let subscription = group.exited.Subscribe(fun () -> window.Close())
        window.Disposed.Add(fun _ -> subscription.Dispose())
        window

    let showGlobal (settings:ISettings) (area:Rectangle) = openEditor <| fun () ->
        let read() = settings.getValue "groupBorderStyle" :?> GroupBorderStyle
        let ink = GroupBorder.color (ThemeService.currentIsDark()) (SettingsColors.current()).accent None
        new BorderEditorWindow(read(),ink,tr Strings.TabMenu.borderPreview,
                               (fun value -> settings.setValue("groupBorderStyle",box value)),isGlobal=true,Area=area,
                               readCurrent=(fun () -> read(),false))
