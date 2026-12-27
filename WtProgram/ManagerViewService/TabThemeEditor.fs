namespace Bemo

open System
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms

/// Clip the native tracks so the text box still handles selection, wheel and caret scrolling.
type private ThemeJsonPanel() as this =
    inherit Panel(Tag="surface",Padding=Padding(Dpi.scale 8))
    let clip = new Panel(Dock=DockStyle.Fill,Tag="surface")
    let vertical = new SettingsScrollBar(Name="theme-json-vertical",Dock=DockStyle.Right,TabStop=false,Visible=false,LineStep=1)
    let horizontal = new SettingsScrollBar(Orientation.Horizontal,Name="theme-json-horizontal",Dock=DockStyle.Bottom,TabStop=false,Visible=false)
    let mutable syncScroll = ignore
    let editor =
        { new TextBox(Name="theme-json",AccessibleName="JSON",Multiline=true,AcceptsReturn=true,WordWrap=false,
                      BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Both,MaxLength=262145,
                      Font=SettingsUi.font "Consolas" 10.0f FontStyle.Regular) with
            override _.WndProc(m) =
                // A printed window can include child areas outside the parent clip.
                if m.Msg=WindowMessages.WM_PRINT then
                    m.LParam <- IntPtr(m.LParam.ToInt64() &&& ~~~2L) // PRF_NONCLIENT
                base.WndProc(&m)
                // A wheel step can move existing pixels without scheduling a paint.
                match m.Msg with
                | WindowMessages.WM_PAINT | WindowMessages.WM_MOUSEWHEEL
                | WindowMessages.WM_KEYDOWN | EditControlMessages.EM_SCROLLCARET -> syncScroll()
                | _ -> () }
    let range axis =
        let mutable info = SCROLLINFO(cbSize=Marshal.SizeOf<SCROLLINFO>(),fMask=7)
        WinUserApi.GetScrollInfo(editor.Handle,axis,&info) |> ignore
        info
    let sync (bar:SettingsScrollBar) axis =
        let info = range axis
        bar.configure(info.nMax-info.nMin+1-info.nPage,info.nPage,info.nPos)
    let arrange() =
        if editor.IsHandleCreated then
            let tracks = editor.Size-editor.ClientSize
            editor.Size <- clip.ClientSize+tracks
            syncScroll()
    do
        syncScroll <- fun () ->
            if editor.IsHandleCreated then
                sync vertical 1
                sync horizontal 0
        clip.Controls.Add(editor)
        this.Controls.AddRange([|clip;vertical;horizontal|])
        clip.Layout.Add(fun _ -> arrange())
        editor.HandleCreated.Add(fun _ -> arrange())
        editor.TextChanged.Add(fun _ -> syncScroll())
        // The native vertical range counts lines, while the horizontal range counts pixels.
        vertical.changed.Add(fun line ->
            WinUserApi.SendMessage(editor.Handle,EditControlMessages.EM_LINESCROLL,IntPtr.Zero,IntPtr(line-(range 1).nPos)) |> ignore
            syncScroll())
        horizontal.changed.Add(fun x ->
            if x<=0xFFFF then
                let thumbPosition = (x <<< 16) ||| 4
                WinUserApi.SendMessage(editor.Handle,WindowMessages.WM_HSCROLL,IntPtr thumbPosition,IntPtr.Zero) |> ignore
            else
                // WM_HSCROLL SB_THUMBPOSITION carries only a 16-bit offset.
                let delta = x-(range 0).nPos
                let charWidth = max 1 (TextRenderer.MeasureText("00000000",editor.Font,Size.Empty,TextFormatFlags.NoPadding).Width/8)
                let step = if delta<>0 && abs delta<charWidth then sign delta else delta/charWidth
                if step<>0 then
                    WinUserApi.SendMessage(editor.Handle,EditControlMessages.EM_LINESCROLL,IntPtr step,IntPtr.Zero) |> ignore
            syncScroll())
        for bar in [vertical;horizontal] do
            bar.MouseWheel.Add(fun e ->
                WinUserApi.SendMessage(editor.Handle,WindowMessages.WM_MOUSEWHEEL,IntPtr(e.Delta <<< 16),IntPtr.Zero) |> ignore)
    member _.Editor = editor

/// The preview stays fixed while a short window scrolls just the visible field rows.
type private ThemeFieldPage(name:string) as this =
    inherit Panel(Name=name)
    let rows = new Panel()
    let bar = new SettingsScrollBar(Name=name+"-scroll",Visible=false,TabStop=false)
    let offset() = -rows.Top
    let maximum() = max 0 (rows.Height-this.ClientSize.Height)
    let clamp value = max 0 (min value (maximum()))
    let move value =
        rows.Top <- -value
        bar.configure(maximum(),this.ClientSize.Height,value)
    let smooth = new SmoothScroller(offset,clamp,move)
    let arrange() =
        if this.Visible then
            let height =
                rows.Controls |> Seq.cast<Control> |> Seq.fold(fun edge row ->
                    if row.Visible then max edge row.Bottom else edge) 0
            let size = this.ClientSize
            bar.SetBounds(size.Width-bar.Width,0,bar.Width,size.Height)
            let width = if height>size.Height then bar.Left-Dpi.scale 4 else size.Width
            rows.Size <- Size(max 1 width,height)
            smooth.jump (offset())
    do
        this.Controls.AddRange([|rows;bar|])
        this.SizeChanged.Add(fun _ -> arrange())
        this.VisibleChanged.Add(fun _ -> if this.Visible then arrange() else smooth.stop())
        rows.ControlAdded.Add(fun e ->
            let row = e.Control
            row.Enter.Add(fun _ ->
                if row.Top<offset() then smooth.jump row.Top
                elif row.Bottom>offset()+this.ClientSize.Height then smooth.jump (row.Bottom-this.ClientSize.Height)))
        bar.changed.Add(smooth.jump)
        this.MouseWheel.Add(fun e ->
            smooth.by(SmoothScroller.wheelStep e.Delta this.ClientSize.Height)
            match e with :? HandledMouseEventArgs as handled -> handled.Handled <- true | _ -> ())
        this.Disposed.Add(fun _ -> (smooth :> IDisposable).Dispose())
    member _.Rows = rows
    member _.Arrange() = arrange()

/// Both columns bind to the same draft. Rebinding after a change must leave the
/// caret alone in a partly typed hex code or angle.
type private ThemeVariantFields(settings:ISettings,indicatorSetting:unit -> string,showAlert:bool -> unit,change:TabThemeVariant -> unit) =
    let colorsPage = new ThemeFieldPage("theme-colors")
    let effectsPage = new ThemeFieldPage("theme-effects")
    let colors,effects = colorsPage.Rows,effectsPage.Rows
    let readers = ResizeArray<unit -> unit>()
    let mutable dark = false
    let mutable variant = TabTheme.plain AccentTints
    let mutable updating = false
    let mutable rebinding = false
    let refresh() =
        updating <- true
        try
            for read in readers do read()
            effectsPage.Arrange()
        finally updating <- false
    let update edit =
        if not updating then
            let next = edit variant
            if next<>variant then
                variant <- next
                refresh()
                change next

    let rowAt (page:Panel) index caption (controls:Control list) =
        let container = new Panel(Height=Dpi.scale 40,Top=index*Dpi.scale 40,TabIndex=index,Width=page.ClientSize.Width,
                                  Anchor=(AnchorStyles.Top ||| AnchorStyles.Left ||| AnchorStyles.Right))
        let label = ThemeUi.label (tr caption)
        container.Controls.Add(label)
        for control in controls do
            control.AccessibleName <- tr caption
            container.Controls.Add(control)
        // Keep the alert visible while the picker has focus, until another row is entered.
        container.Enter.Add(fun _ -> showAlert (controls |> List.exists(fun c -> c.Name="flashBg")))
        let layout() =
            let d = Dpi.scale
            let room = container.ClientSize.Width
            // Leave the same space for the selector on every row, even when a
            // second control (outline colour or glass slider) appears beside it.
            let width = min (d 190) (max (d 144) (room-d (if page=effects then 256 else 166)))
            (List.last controls).Width <- width
            match controls with
            | [(:? SettingsNumberSlider as slider);_] ->
                let measure text = TextRenderer.MeasureText(tr text,label.Font).Width
                let longest = max (measure Strings.Themes.blurRadius) (measure Strings.Themes.tintOpacity)
                slider.Width <- min (d 166) (max (d 72) (room-width-longest-d 20))
            | [extra;_] -> extra.Width <- min (d 166) (max (d 142) (room-width-d 124))
            | _ -> ()
            let edge = ThemeUi.placeRight room ((container.Height-d 34)/2) (d 34) controls
            label.SetBounds(0,0,max 1 edge,container.Height)
        container.SizeChanged.Add(fun _ -> layout())
        page.Controls.Add(container)
        layout()
        container

    let row (page:Panel) = rowAt page page.Controls.Count

    let tokenColor = function
        | FixedColor color -> color
        | AccentToken source -> SystemAccent.resolve dark source

    let colorField page name caption extra fallback get put =
        let input = new LinkedColorInput(name,inheritColor=Option.isSome fallback)
        input.TextBox.AccessibleName <- tr caption
        let container = row page caption ((input:>Control) :: extra)
        if name="activeBg" then
            readers.Add(fun () ->
                let text = ThemeUi.activeCaption (match variant.fill with GradientSpec _ -> true | _ -> false)
                container.Controls.[0].Text <- text
                input.AccessibleName <- text
                input.TextBox.AccessibleName <- text)
        readers.Add(fun () ->
            input.Bind(dark,get variant,Option.map(fun inheritColor -> inheritColor variant) fallback,
                       not rebinding && input.TextBox.Focused))
        input.TokenChanged.Add(fun token -> update (put token))
        input.TextBox.TextChanged.Add(fun _ ->
            if not updating && not input.Binding && input.SourceLabel="" then
                SettingsHex.parse input.TextBox.Text |> Option.iter(fun color -> update (put (Some(FixedColor color)))))
        container

    let specs (v:TabThemeVariant) = ThemeDraft.paletteSpec dark v.palette
    let palette name caption get =
        colorField colors name caption [] None (specs >> get >> Some)
            (fun token v -> {v with palette=TabTheme.withOverrides (Map.ofList [name,Option.get token]) v.palette}) |> ignore

    let optional name caption fallback get put =
        colorField colors name caption [] (Some fallback) get put |> ignore

    let stroke (v:TabThemeVariant) =
        v.stroke |> Option.defaultValue {activeWidth=0;inactiveWidth=0;activeColor=None;inactiveColor=None}
    let outline name caption active =
        let off = tr (List.last Strings.Settings.indicatorStyles)
        let width = ThemeUi.choice (name+"-width") (tr caption) [|yield off; for i in 1..4 -> string i|]
        let set edit (v:TabThemeVariant) =
            let next : ThemeStrokeSpec = edit (stroke v)
            {v with stroke=if next.activeWidth=0 && next.inactiveWidth=0 &&
                              next.activeColor.IsNone && next.inactiveColor.IsNone then None else Some next}
        let fallback (v:TabThemeVariant) =
            match v.accent with
            | Some accent -> Strings.Themes.followAccent,tokenColor accent
            | None -> Strings.Themes.followBorder,tokenColor (specs v).border
        let get v = if active then (stroke v).activeColor else (stroke v).inactiveColor
        let put color = set (fun s -> if active then {s with activeColor=color} else {s with inactiveColor=color})
        let line = colorField effects name caption [width] (Some fallback) get put
        let color = line.Controls.[name]
        readers.Add(fun () ->
            let size = if active then (stroke variant).activeWidth else (stroke variant).inactiveWidth
            width.SelectedIndex <- size
            color.Visible <- size>0)
        width.SelectedIndexChanged.Add(fun _ ->
            update (set (fun s -> if active then {s with activeWidth=width.SelectedIndex} else {s with inactiveWidth=width.SelectedIndex})))

    do
        palette "text" Strings.Settings.tabTextColor.caption (fun p -> p.text)
        let ink v = Strings.Themes.followText,tokenColor (specs v).text
        optional "activeText" Strings.Themes.activeInk ink (fun v -> v.activeText) (fun x v -> {v with activeText=x})
        optional "inactiveText" Strings.Themes.inactiveInk ink (fun v -> v.inactiveText) (fun x v -> {v with inactiveText=x})
        palette "activeBg" Strings.Settings.tabActiveBgColor.caption (fun p -> p.activeBg)
        palette "hoverBg" Strings.Settings.tabHighlightBgColor.caption (fun p -> p.hoverBg)
        palette "inactiveBg" Strings.Settings.tabNormalBgColor.caption (fun p -> p.inactiveBg)
        palette "flashBg" Strings.Settings.tabFlashBgColor.caption (fun p -> p.flashBg)
        palette "border" Strings.Themes.border (fun p -> p.border)
        let indicatorInk v =
            let background = tokenColor (specs v).activeBg
            Strings.Themes.byBackground,SystemAccent.fill (Theme.darkBar background)
        let accentRow =
            colorField colors "accent" Strings.Themes.accent [] (Some indicatorInk) (fun v -> v.accent) (fun x v -> {v with accent=x})
        readers.Add(fun () ->
            let p,e = ThemeRegistry.resolve dark variant
            let hint =
                TabThemePreview.adjustedAccent (indicatorSetting()) p e
                |> Option.map (SettingsHex.format >> Strings.Themes.adjustedColor >> tr)
                |> Option.defaultValue ""
            let label = tr Strings.Themes.accent
            accentRow.Controls.[0].Text <- if hint="" then label else label+" · "+hint
            accentRow.Controls.["accent"].AccessibleDescription <- hint)

        let materials = TabTheme.materials |> List.toArray
        let fills = [| yield Strings.Themes.solid; yield Strings.Themes.gradient; yield Strings.Themes.glass
                       for _,_,label in materials do yield label
                       yield Strings.TabMenu.customImage |]
        let imageIndex = fills.Length-1
        let fill = ThemeUi.choice "theme-fill" (tr Strings.Themes.fill) (Array.map tr fills)
        fill.SeparatorsBefore <- [imageIndex]
        row effects Strings.Themes.fill [fill] |> ignore
        let mutable previousGradient = Map.empty
        let mutable previousGlass = Map.empty
        let mutable previousImage = Map.empty
        let pickImage() =
            use dialog = new TabImagePicker(dark,variant,indicatorSetting(),settings=settings)
            dialog.ShowDialog(effects.FindForm()) |> ignore
            match dialog.Selected with
            | Some image -> update (fun v -> {v with fill=image})
            | None -> refresh()
        let gradient (v:TabThemeVariant) =
            match v.fill with
            | GradientSpec(last,angle) -> last,angle
            | _ -> previousGradient |> Map.tryFind dark |> Option.defaultValue (defaultArg v.accent (specs v).hoverBg,0.0f)
        let glass (v:TabThemeVariant) =
            match v.fill with
            | GlassSpec options -> options
            | _ -> previousGlass |> Map.tryFind dark |> Option.defaultValue GlassOptions.defaults
        let lastRow =
            colorField effects "gradientEnd" Strings.Themes.endColor [] None (gradient >> fst >> Some)
                (fun token v -> {v with fill=GradientSpec(Option.get token,snd (gradient v))})
        let angle = new SettingsNumberInput(Name="gradientAngle",Minimum=0M,Maximum=359M)
        angle.TextBox.AccessibleName <- tr Strings.Themes.angle
        let angleRow = row effects Strings.Themes.angle [angle]
        readers.Add(fun () ->
            let index =
                match variant.fill with
                | SolidSpec -> 0
                | GradientSpec _ -> 1
                | GlassSpec _ -> 2
                | ImageSpec _ -> imageIndex
                | MaterialSpec kind -> 3 + Array.findIndex (fun (value,_,_) -> kind=value) materials
            fill.SelectedIndex <- index
            lastRow.Visible <- (index=1)
            angleRow.Visible <- (index=1)
            let skipped = if index=1 || index=2 then 0 elif index=imageIndex then 1 else 2
            for control in effects.Controls |> Seq.cast<Control> do
                if control.TabIndex>angleRow.TabIndex then
                    control.Top <- (control.TabIndex-skipped)*angleRow.Height
            if rebinding || not angle.TextBox.Focused then angle.Value <- decimal (snd (gradient variant)))
        fill.SelectedIndexChanged.Add(fun _ ->
            if not updating then
                match variant.fill with
                | GradientSpec _ -> previousGradient <- Map.add dark (gradient variant) previousGradient
                | GlassSpec options -> previousGlass <- Map.add dark options previousGlass
                | ImageSpec _ -> previousImage <- Map.add dark variant.fill previousImage
                | SolidSpec | MaterialSpec _ -> ()
                let apply value = update (fun v -> {v with fill=value})
                if fill.SelectedIndex=imageIndex then
                    match Map.tryFind dark previousImage with
                    | Some image -> apply image
                    | None -> pickImage()
                else
                    match fill.SelectedIndex with
                    | 1 -> apply (GradientSpec(gradient variant))
                    | 2 -> apply (GlassSpec(glass variant))
                    | index when index>=3 ->
                        let kind,_,_ = materials.[index-3]
                        apply (MaterialSpec kind)
                    | _ -> apply SolidSpec)
        angle.ValueChanged.Add(fun _ -> update (fun v -> {v with fill=GradientSpec(fst (gradient v),float32 angle.Value)}))
        let keys,labels =
            match (SettingsCatalog.find "active-tab-indicator").binding with
            | Choice(_,values,_) ->
                List.toArray values,SettingsCatalog.choiceLabels "active-tab-indicator" |> List.map tr |> List.toArray
            | _ -> invalidOp "Expected indicator choices"
        // The first item describes the inherited effect without copying it to the file.
        let defaultStyle() = labels.[Array.findIndex ((=) (indicatorSetting())) keys]
        let available() =
            Array.append [|tr (Strings.Themes.fromAppearance (defaultStyle()))|] labels
        let indicator = ThemeUi.choice "theme-indicator" (tr Strings.Settings.activeTabIndicator.caption) (available())
        row effects Strings.Settings.activeTabIndicator.caption [indicator] |> ignore
        indicator.AccessibleDescription <- tr Strings.Settings.activeTabIndicator.description
        let fitIndicator() =
            // Keep the actual style visible first if the inherited label would be cut off.
            if indicator.SelectedIndex=0 then
                let full = indicator.ItemText(0)
                let width = TextRenderer.MeasureText(full,indicator.Font).Width+Dpi.scale 40
                indicator.Text <- if width<=indicator.Width then full else defaultStyle()+" · "+tr Strings.Pages.appearance
        indicator.SizeChanged.Add(fun _ -> fitIndicator())
        readers.Add(fun () ->
            indicator.ReplaceItems(available())
            indicator.SelectedIndex <-
                match variant.indicator with
                | None -> 0
                | Some style -> 1+Array.findIndex ((=) style) keys
            fitIndicator())
        indicator.SelectedIndexChanged.Add(fun _ ->
            let index = indicator.SelectedIndex
            update (fun v -> {v with indicator=if index<=0 then None else Some keys.[index-1]}))
        outline "activeStroke" Strings.Themes.activeStroke true
        outline "inactiveStroke" Strings.Themes.inactiveStroke false

        // Glass and gradient use the same two rows and keyboard order.
        let glassRow (other:Panel) name caption low high get put =
            let field = new SettingsNumberInput(Name=name,Minimum=decimal low,Maximum=decimal high)
            field.TextBox.AccessibleName <- tr caption
            let slider = new SettingsNumberSlider(field,ignore,Name=name+"-slider")
            let container = rowAt effects other.TabIndex caption [slider;field]
            readers.Add(fun () ->
                container.Visible <- (fill.SelectedIndex=2)
                if rebinding || not field.TextBox.Focused then field.Value <- decimal (get (glass variant)))
            field.ValueChanged.Add(fun _ ->
                update (fun v -> {v with fill=GlassSpec(put (int field.Value) (glass v))}))
        glassRow lastRow "blurRadius" Strings.Themes.blurRadius GlassOptions.minBlur GlassOptions.maxBlur
            (fun o -> o.blurRadius) (fun value o -> {o with blurRadius=value})
        glassRow angleRow "tintOpacity" Strings.Themes.tintOpacity 0 100
            (fun o -> o.tintOpacity) (fun value o -> {o with tintOpacity=value})
        let adjust = ThemeUi.button "theme-image-adjust" (tr Strings.Themes.imageAdjust)
        adjust.AutoSize <- false
        let imageRow = rowAt effects lastRow.TabIndex Strings.Themes.imageLayout [adjust]
        adjust.AccessibleName <- adjust.Text
        adjust.Click.Add(fun _ -> pickImage())
        readers.Add(fun () ->
            match variant.fill with
            | ImageSpec(_,layout) ->
                imageRow.Controls.[0].Text <- tr Strings.Themes.imageLayout+" · "+TabImageOptions.caption layout
                imageRow.Visible <- true
            | _ -> imageRow.Visible <- false)

    member _.Colors = colorsPage :> Panel
    member _.Effects = effectsPage :> Panel
    member _.Bind isDark current =
        // A slider leaves keyboard focus in its number box. A different
        // variant or a JSON edit must replace even the focused value.
        rebinding <- dark<>isDark || variant<>current
        dark <- isDark
        variant <- current
        try refresh()
        finally rebinding <- false

/// Keep the target outside editable JSON. Pasting a definition cannot redirect a save.
type TabThemeEditor(settings:ISettings, original:TabThemeFile option, initial:TabThemeDefinition,
                    initialDark:bool, ?source:string, ?startInJson:bool, ?editBuiltin:bool) as this =
    inherit Form()
    let builtin = defaultArg editBuiltin false && (TabThemeBuiltins.tryFind initial.id).IsSome
    let previous = if builtin then ThemeRegistry.tryOverride initial.id else None
    let mutable dark = if (ThemeDraft.variant initialDark initial).IsSome then initialDark else not initialDark
    let mutable draft =
        if builtin then {initial with name=Localization.literal (Localization.plain initial.name)}
        else
            let id,name =
                match original with
                | Some file -> file.definition.id,initial.name.en
                | None -> "user-"+Guid.NewGuid().ToString("N"),TabThemeLibrary.availableName (Localization.plain initial.name)
            {initial with id=id; name=Localization.literal name; category=UserTheme}
    let mutable saved : string option = None
    let mutable removed = Map.empty<bool,TabThemeVariant>
    let mutable syncing = false
    let mutable editingJson = false
    let mutable problem = None
    let nameLabel = ThemeUi.label (tr Strings.Common.name)
    let name = new TextBox(Name="theme-name",AccessibleName=nameLabel.Text,Text=draft.name.en,MaxLength=100)
    let nameFrame = new SettingsTextInput(name)
    let variantsLabel = ThemeUi.label (tr Strings.Themes.variants)
    let variants = ThemeUi.choice "theme-variants" variantsLabel.Text [|tr Strings.Themes.both;ThemeUi.side false;ThemeUi.side true|]
    let sideLabel = ThemeUi.label (tr Strings.Themes.editing)
    let side = ThemeUi.choice "theme-variant" sideLabel.Text [|ThemeUi.side false;ThemeUi.side true|]
    let colorsLabel = ThemeUi.label (tr Strings.Appearance.tabColors)
    let effectsLabel = ThemeUi.label (tr Strings.Themes.effects)
    let previewLabel = ThemeUi.label ""
    let sample = new ThemeSample(settings)
    let note = ThemeUi.label ""
    let status = ThemeUi.label ""
    let jsonButton = ThemeUi.button "theme-json-page" "JSON"
    let jsonPanel = new ThemeJsonPanel()
    let json = jsonPanel.Editor
    let save = ThemeUi.button "theme-save" (tr Strings.Common.save)
    let cancel = ThemeUi.button "theme-cancel" (tr Strings.Common.cancel)
    let current() = ThemeDraft.variant dark draft |> Option.get
    let validate() =
        let error =
            match problem with
            | Some issue -> Some issue
            | None when builtin -> None
            | None ->
                match TabThemeLibrary.validName (original |> Option.map(fun file -> file.definition.id)) draft.name.en with
                | Result.Error issue -> Some issue
                | Ok _ -> None
        status.Text <- error |> Option.map ThemeUi.error |> Option.defaultValue ""
        status.ForeColor <- (SettingsColors.current()).error
        save.Enabled <- error.IsNone
        jsonButton.Enabled <- problem.IsNone

    let mutable indicatorSetting = settings.getValue "activeTabIndicator" :?> string
    let preview() =
        let v = current()
        sample.ShowVariant dark v indicatorSetting
        let p,e = ThemeRegistry.resolve dark v
        let rendered = Theme.readableEffects p e
        let active = defaultArg e.activeTextColor p.tabTextColor
        let inactive = defaultArg e.inactiveTextColor p.tabTextColor
        let adjusted =
            [active,p.tabActiveBgColor;active,p.tabHighlightBgColor;inactive,p.tabNormalBgColor]
            |> List.exists(fun (ink,bg) -> (TextContrast.readable ink bg).ToArgb()<>ink.ToArgb())
        let overridden = ThemeUi.overrideNotice settings
        note.Text <-
            if overridden<>"" then overridden
            elif ThemeUi.glassUnavailable v then tr Strings.Themes.glassFallback
            elif TabEffects.usesPicture rendered then tr Strings.Themes.imageText
            elif e.fill<>SolidFill && rendered.fill=SolidFill then tr Strings.Themes.badGradient
            elif adjusted || (defaultArg rendered.gradientTextColor active).ToArgb()<>active.ToArgb() then tr Strings.Appearance.textAdjusted
            else ""
    let fields = ThemeVariantFields(settings,(fun () -> indicatorSetting),sample.PreviewAlert,fun v ->
        draft <- ThemeDraft.setVariant dark (Some v) draft
        preview())

    let sync() =
        syncing <- true
        try
            if (ThemeDraft.variant dark draft).IsNone then dark <- not dark
            if name.Text<>draft.name.en then name.Text <- draft.name.en
            variants.SelectedIndex <- if draft.dark.IsNone then 1 elif draft.light.IsNone then 2 else 0
            side.SelectedIndex <- if dark then 1 else 0
            side.Enabled <- (variants.SelectedIndex=0)
            nameFrame.Enabled <- not builtin && not editingJson
            variants.Enabled <- not builtin && not editingJson
            if not editingJson then fields.Bind dark (current())
            preview()
            validate()
        finally syncing <- false

    let switchPage useJson =
        editingJson <- useJson
        sample.PreviewAlert false
        // JSON contains both variants. Here the choice only changes the sample.
        sideLabel.Text <- tr (if useJson then Strings.Themes.preview else Strings.Themes.editing)
        side.AccessibleName <- sideLabel.Text
        jsonButton.Text <- if useJson then "← "+tr Strings.Common.edit else "JSON"
        jsonButton.AccessibleName <- if useJson then tr Strings.Common.edit else "JSON"
        for control in [colorsLabel :> Control;effectsLabel;fields.Colors;fields.Effects] do
            control.Visible <- not useJson
        jsonPanel.Visible <- useJson
        if useJson then
            syncing <- true
            json.Text <- TabThemeJson.share draft
            syncing <- false
        sync()
        this.Invalidate()

    let updateVariants() =
        let includeSide value =
            match variants.SelectedIndex with 1 -> not value | 2 -> value | _ -> true
        let basis = current()
        for value in [false;true] do
            match ThemeDraft.variant value draft,includeSide value with
            | Some v,false ->
                removed <- removed |> Map.add value v
                draft <- ThemeDraft.setVariant value None draft
            | None,true ->
                let v = removed |> Map.tryFind value |> Option.defaultValue basis
                draft <- ThemeDraft.setVariant value (Some v) draft
            | _ -> ()
        sync()

    let readJson() =
        match TabThemeLibrary.validate json.Text with
        | Ok theme when builtin && theme.name.en<>draft.name.en && theme.name.en<>initial.name.en -> problem <- Some(InvalidThemeField "name")
        | Ok theme when builtin && not (ThemeRegistry.paired theme) -> problem <- Some(InvalidThemeField "light / dark")
        | Ok theme ->
            draft <- {theme with id=draft.id; name=(if builtin then draft.name else theme.name); category=draft.category}
            problem <- None
        | Result.Error error -> problem <- Some error
        sync()

    let commit() =
        let result =
            if builtin then TabThemeLibrary.saveBuiltin settings previous draft |> Result.map(fun () -> draft.id)
            else TabThemeLibrary.save settings original draft |> Result.map(fun file -> file.definition.id)
        match result with
        | Result.Error error -> SettingsAlert.show AlertKind.Error this.Text (ThemeUi.error error)
        | Ok id ->
            settings.updateAppearance(ThemeDraft.apply dark id)
            saved <- Some id
            this.DialogResult <- DialogResult.OK
            this.Close()

    let layout() =
        let d = Dpi.scale
        let w,h = this.ClientSize.Width,this.ClientSize.Height
        let edge,gap = d 22,d 32
        let usable = w-2*edge-gap
        let left = usable*46/100
        let right = usable-left
        let split = edge+left+gap
        let buttonWidth = min (d 138) (max (d 88) (TextRenderer.MeasureText("← "+tr Strings.Common.edit,jsonButton.Font).Width+d 24))
        let sideWidth = min (d 152) ((right-buttonWidth-d 20)*2/5)
        let variantWidth = right-buttonWidth-sideWidth-d 20
        nameLabel.SetBounds(edge,d 6,left,d 24)
        nameFrame.SetBounds(edge,d 32,left,d 34)
        variantsLabel.SetBounds(split,d 6,variantWidth,d 24)
        variants.SetBounds(split,d 32,variantWidth,d 34)
        let sideLeft = split+variantWidth+d 10
        sideLabel.SetBounds(sideLeft,d 6,sideWidth,d 24)
        side.SetBounds(sideLeft,d 32,sideWidth,d 34)
        jsonButton.SetBounds(w-edge-buttonWidth,d 32,buttonWidth,d 34)

        let top = d 106
        let bottom = h-d 154
        colorsLabel.SetBounds(edge,d 76,left,d 28)
        effectsLabel.SetBounds(split,d 76,right,d 28)
        fields.Colors.SetBounds(edge,top,left,max 1 (bottom-top))
        fields.Effects.SetBounds(split,top,right,max 1 (bottom-top))
        jsonPanel.SetBounds(edge,d 80,w-2*edge,max 1 (bottom-d 80))

        let style = TabThemePreview.currentStyle settings |> TabThemePreview.styleName
        previewLabel.Text <- tr Strings.Themes.preview+" · "+style
        sample.AccessibleName <- previewLabel.Text
        let width = min (usable/2) (TextRenderer.MeasureText(previewLabel.Text,previewLabel.Font).Width+d 6)
        previewLabel.SetBounds(edge,bottom+d 3,width,d 28)
        let noteLeft = previewLabel.Right+d 12
        note.SetBounds(noteLeft,bottom+d 3,max 1 (w-edge-noteLeft),d 28)
        sample.SetBounds(edge,bottom+d 34,w-2*edge,d 50)

        let start = ThemeUi.placeRight (w-edge) (h-d 50) (d 34) [cancel;save]
        status.SetBounds(edge,h-d 58,max 1 (start-edge),d 56)

    do
        this.SuspendLayout()
        this.Name <- "tab-theme-editor"
        let title = if original.IsSome || builtin then Strings.Themes.edit else Strings.Themes.newTheme
        ThemeUi.setup this ((tr title).TrimEnd('…')) (Size(Dpi.scale 940,Dpi.scale 680)) 840 462
        for title in [colorsLabel;effectsLabel;previewLabel] do title.Font <- SettingsUi.sectionFont()
        previewLabel.Name <- "theme-preview-label"
        note.Name <- "theme-preview-note"
        note.Tag <- "muted"
        jsonButton.AutoSize <- false
        jsonButton.Kind <- SettingsButtonKind.Subtle
        save.Kind <- SettingsButtonKind.Primary
        cancel.Kind <- SettingsButtonKind.Subtle
        cancel.DialogResult <- DialogResult.Cancel
        this.CancelButton <- cancel
        this.Controls.AddRange([|nameLabel;nameFrame;variantsLabel;variants;sideLabel;side;jsonButton
                                 colorsLabel;fields.Colors;effectsLabel;fields.Effects;jsonPanel
                                 previewLabel;note;sample;status;cancel;save|])
        jsonButton.Click.Add(fun _ ->
            switchPage (not editingJson)
            if editingJson then json.Focus() |> ignore)
        for control in [nameFrame :> Control;variants;side] do
            control.Enter.Add(fun _ -> sample.PreviewAlert false)
        name.TextChanged.Add(fun _ ->
            if not syncing then
                draft <- {draft with name=Localization.literal name.Text}
                validate())
        variants.SelectedIndexChanged.Add(fun _ -> if not syncing then updateVariants())
        side.SelectedIndexChanged.Add(fun _ ->
            if not syncing then
                dark <- (side.SelectedIndex=1)
                sync())
        json.TextChanged.Add(fun _ -> if not syncing then readJson())
        save.Click.Add(fun _ -> commit())
        cancel.Click.Add(fun _ -> this.Close())
        this.SizeChanged.Add(fun _ -> layout())
        this.Paint.Add(fun e ->
            use pen = new Pen((SettingsColors.current()).border)
            if not editingJson then
                let middle = (fields.Colors.Right+fields.Effects.Left)/2
                e.Graphics.DrawLine(pen,middle,colorsLabel.Top+Dpi.scale 5,middle,fields.Colors.Bottom)
            let y = this.ClientSize.Height-Dpi.scale 61
            e.Graphics.DrawLine(pen,0,y,this.ClientSize.Width,y))
        this.ResizeRedraw <- true
        ThemeUi.bind this (fun () -> layout(); sync())
        SettingsBindings.followWith settings this "activeTabIndicator" (fun value ->
            indicatorSetting <- unbox value
            sync())
        for key in ["tabAppearance";"tabPosition";"tabTextWeight"] do
            SettingsBindings.followWith settings this key (fun _ -> layout(); sample.Invalidate())
        this.ResumeLayout(false)
        layout()
        switchPage (source.IsSome || defaultArg startInJson false)
        source |> Option.iter(fun text ->
            json.Text <- text
            if text="" then readJson())
        this.Shown.Add(fun _ ->
            if editingJson then json.Focus() |> ignore
            elif builtin then side.Focus() |> ignore
            else
                name.Focus() |> ignore
                name.SelectAll())
    member _.Saved = saved
    override _.ProcessCmdKey(msg:byref<Message>,keys:Keys) =
        if keys=(Keys.Control ||| Keys.S) || keys=(Keys.Control ||| Keys.Enter) then
            save.Focus() |> ignore
            save.PerformClick()
            true
        else base.ProcessCmdKey(&msg,keys)
