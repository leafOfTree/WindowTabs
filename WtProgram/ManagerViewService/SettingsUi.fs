namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open System.Runtime.InteropServices

module SettingsUi =
    let defaultWindowSize() = Size(Dpi.scale 980,Dpi.scale 760)

    [<DllImport("dwmapi.dll")>]
    extern int private DwmSetWindowAttribute(IntPtr hwnd, int attribute, int& value, int size)
    [<DllImport("uxtheme.dll")>]
    extern int private SetWindowThemeAttribute(IntPtr hwnd, int attribute, uint32[] options, uint32 size)

    let private programFolder (target:string) =
        let path = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'))
        try
            if not (IO.Path.IsPathRooted(path)) then None
            elif IO.Directory.Exists(path) then Some(IO.Path.GetFullPath(path))
            else
                let folder = IO.Path.GetDirectoryName(IO.Path.GetFullPath(path))
                if IO.Directory.Exists(folder) then Some folder else None
        with :? ArgumentException | :? NotSupportedException | :? IO.IOException -> None

    let chooseFolder (owner:Form) title initial =
        try FolderPicker.Choose(owner.Handle,title,initial) |> Option.ofObj
        with ex ->
            MessageBox.Show(owner,ex.Message,title,MessageBoxButtons.OK,MessageBoxIcon.Error) |> ignore
            None

    let programFileDialog editingTarget =
        let desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        let personal = Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        let initial = editingTarget |> Option.bind programFolder |> Option.defaultValue desktop
        let picker = new OpenFileDialog(Title=tr Strings.MouseGestures.chooseProgram,Filter=Localization.plain Strings.MouseGestures.executableFiles,
                                        InitialDirectory=initial,CheckFileExists=true,DereferenceLinks=false,RestoreDirectory=true)
        if IO.Directory.Exists(personal) then picker.CustomPlaces.Add(personal)
        picker

    type ProgramEditor(target:TextBox, args:TextBox, name:TextBox) =
        let mutable autoName = true
        let mutable autoArgs = false
        let setName value =
            name.Text <- value
            autoName <- true
        do
            name.TextChanged.Add(fun _ -> autoName <- String.IsNullOrWhiteSpace name.Text)
            args.TextChanged.Add(fun _ -> autoArgs <- false)
            target.TextChanged.Add(fun _ ->
                if autoArgs then args.Clear()
                if autoName then setName (CustomCommands.displayName "" target.Text))
        member _.Sources = { nameFromTarget=autoName; argsFromPreset=autoArgs }
        member _.SelectFile path = target.Text <- path
        member _.SelectApp(path,caption) =
            target.Text <- path
            if autoName then setName caption
        member _.SelectPreset(path,arguments,caption) =
            target.Text <- path
            args.Text <- arguments
            autoArgs <- arguments<>""
            setName caption
        member _.Load(path,arguments,caption,sources) =
            target.Text <- path
            args.Text <- arguments
            name.Text <- caption
            match sources with
            | Some fields ->
                autoName <- fields.nameFromTarget
                autoArgs <- fields.argsFromPreset
            | None ->
                // Older saves have only the field values. Compare each against its own source.
                let presets = Strings.WindowsCommands.groups |> Array.collect snd |> Array.filter(fun (exe,_,_) ->
                    String.Equals(exe,path,StringComparison.OrdinalIgnoreCase))
                autoArgs <- arguments<>"" && presets |> Array.exists(fun (_,a,label) ->
                    a=arguments && Localization.all label |> List.contains caption)
                autoName <- String.IsNullOrWhiteSpace caption || CustomCommands.displayName "" path=caption ||
                            (presets |> Array.exists(fun (_,_,label) -> Localization.all label |> List.contains caption)) ||
                            Shell.tryApplicationName path=Some caption

    /// Keeps a window's text out of its own title bar. The taskbar and Windows' Alt+Tab still show
    /// the text, so the window can have a real title there and a clean title bar.
    let hideCaptionText (form:Form) =
        // WTA_NONCLIENT with WTNCA_NODRAWCAPTION in both the flags and the mask.
        form.HandleCreated.Add(fun _ ->
            try SetWindowThemeAttribute(form.Handle,1,[|1u;1u|],8u) |> ignore with _ -> ())


    let private fonts = Collections.Concurrent.ConcurrentDictionary<struct(string*float32*FontStyle*int),Font>()
    /// A font for the current thread's DPI. GDI sizes points at the system DPI, so on a monitor
    /// with another scale the size is in proportion, as WinForms rescales fonts when a window
    /// moves there. Shared and kept for the process: never dispose one.
    let font (family:string) (points:float32) (style:FontStyle) =
        let dpi = Dpi.value()
        fonts.GetOrAdd(struct(family,points,style,dpi),fun _ ->
            new Font(family,points*float32 dpi/float32(Dpi.system()),style))
    /// Windows 11's face, as WinUI sets its text; Segoe UI where it is missing, as on Windows 10.
    let defaultFamily() = UiFace.text "Segoe UI"
    let defaultBodyFont() = font (defaultFamily()) 10.5f FontStyle.Regular
    let private languageFaces = lazy (
        [ "zh","Microsoft YaHei UI"; "zh-Hant","Microsoft JhengHei UI"; "ja","Yu Gothic UI"
          "ko","Malgun Gothic"; "hi","Nirmala UI"; "th","Leelawadee UI"; "ar","Segoe UI" ]
        |> List.choose(fun (code,name) ->
            try
                use family = new FontFamily(name:string)
                if family.IsStyleAvailable(FontStyle.Regular) && family.IsStyleAvailable(FontStyle.Bold) then Some(code,name) else None
            with :? ArgumentException -> None)
        |> Map.ofList)
    let private languageFace() = languageFaces.Value |> Map.tryFind (Localization.current())
    let uiFamily() = defaultArg (languageFace()) (defaultFamily())
    let emphasizedFont points =
        match languageFace() with
        | Some family -> font family points FontStyle.Bold
        | None -> font (UiFace.semibold()) points FontStyle.Regular
    /// Keep the language-specific face at caption sizes, including classic Segoe UI for Arabic.
    let smallTextFamily family =
        if languageFace()=Some family then family else UiFace.small family
    let smallFamily() = smallTextFamily (uiFamily())
    let bodyFont() = font (uiFamily()) 10.5f FontStyle.Regular
    let rowFont() = bodyFont()
    /// An explicit weight also applies when Windows substitutes glyphs from another script.
    let sectionFont() = font (uiFamily()) 11.0f FontStyle.Bold
    /// A part of a page's section: the body size, a step smaller than the section heading.
    let subsectionFont() = font (uiFamily()) 10.5f FontStyle.Bold
    /// A setting's description under its name: the name's own size, told apart by its grey.
    let descriptionFont() = rowFont()

    let palette() = SettingsColors.current()

    /// The page's own colour, as Windows Settings has its navigation: a darker or warmer panel set
    /// the sidebar apart from everything Windows draws.
    let private sidebarColor (p:SettingsPalette) (_darkMode:bool) = p.background

    let rec private applyPalette p darkMode (control:Control) =
        let tag = if isNull control.Tag then "" else string control.Tag
        let rec inSidebar (item:Control) =
            if string item.Tag="sidebar" then true
            elif isNull item.Parent then false else inSidebar item.Parent
        let background =
            if tag="surface" || tag="search-box" || tag="search-input" then p.surface
            elif inSidebar control then sidebarColor p darkMode
            else p.background
        if tag <> "color-swatch" then
            control.BackColor <- background
            control.ForeColor <- if tag = "muted" then p.description else p.text
        match control with
        | :? Button as button when tag <> "color-swatch" ->
            // Even the same style lays an auto-size button's parent out again.
            if button.FlatStyle <> FlatStyle.Flat then button.FlatStyle <- FlatStyle.Flat
            button.FlatAppearance.BorderColor <- p.border
            button.FlatAppearance.MouseOverBackColor <- p.hover
            button.FlatAppearance.MouseDownBackColor <- p.selection
            if tag.StartsWith("nav") then
                button.FlatAppearance.BorderSize <- 0
                button.BackColor <- if tag = "nav-active" then p.selection else p.background
                button.ForeColor <- if tag = "nav-active" && SystemInformation.HighContrast then SystemColors.HighlightText else p.text
            else button.BackColor <- p.surface
        | :? TextBoxBase as editor -> editor.BackColor <- if tag="search-input" then background else p.surface
        | :? NumericUpDown as editor -> editor.BackColor <- p.surface
        | :? ComboBox as editor -> editor.BackColor <- p.surface
        | :? ToolStrip as strip ->
            strip.RenderMode <- ToolStripRenderMode.System
            for item in strip.Items do item.ForeColor <- p.text; item.BackColor <- p.background
        | _ -> ()
        for child in control.Controls do applyPalette p darkMode child
        match control with
        | :? SettingsInputFrame as editor -> editor.ApplyTheme()
        | :? Form as form when form.IsHandleCreated ->
            try
                let mutable dark = if darkMode && not SystemInformation.HighContrast then 1 else 0
                DwmSetWindowAttribute(form.Handle, 20, &dark, sizeof<int>) |> ignore
                let colorRef (color:Color) = int color.R ||| (int color.G <<< 8) ||| (int color.B <<< 16)
                let mutable caption = if SystemInformation.HighContrast then -1 else colorRef (sidebarColor p darkMode)
                let mutable captionText = if SystemInformation.HighContrast then -1 else colorRef p.text
                DwmSetWindowAttribute(form.Handle, 35, &caption, sizeof<int>) |> ignore
                DwmSetWindowAttribute(form.Handle, 36, &captionText, sizeof<int>) |> ignore
            with _ -> ()
        | _ -> ()
        control.Invalidate()

    let apply (control:Control) =
        applyPalette (palette()) (ThemeService.currentIsDark()) control

    /// Tints the setting row holding a control for a moment, then fades it back, so a search
    /// result shows where it landed. Labels and layout panels paint their own background, so
    /// they are tinted with the row; editors keep their own look. A choice outside any row, such
    /// as the sidebar's language picker, draws the highlight itself.
    let flash (control:Control) =
        match control with
        | :? SettingsCombo as combo when not (control.Parent :? SettingsRow) -> combo.Flash()
        | _ -> ()
        let rec rowOf (item:Control) =
            if isNull item then None
            elif item :? SettingsRow then Some item
            else rowOf item.Parent
        rowOf control |> Option.iter(fun row ->
            let rec tinted (item:Control) =
                match item with
                | :? Label | :? Panel when not (item :? SettingsInputFrame) ->
                    item :: (item.Controls |> Seq.cast<Control> |> Seq.collect tinted |> Seq.toList)
                | _ -> []
            let targets = tinted row |> List.map(fun item -> item,item.BackColor)
            let start = palette()
            let mix (a:Color) (b:Color) (t:float) =
                let channel (x:byte) (y:byte) = int(Math.Round(float x+(float y-float x)*t))
                Color.FromArgb(channel a.R b.R,channel a.G b.G,channel a.B b.B)
            let clock = Diagnostics.Stopwatch()
            let timer = new Timer(Interval=16)
            // The editors paint their own backgrounds in the row's colour, so they follow the tint.
            let repaint() = if not row.IsDisposed then row.Invalidate(true)
            let finish restore =
                timer.Stop()
                timer.Dispose()
                if restore then
                    for item,color in targets do if not item.IsDisposed then item.BackColor <- color
                    repaint()
            /// On screen: opened from the palette, the window is not up yet, and a blink before
            /// that would be over before it is seen. The clock runs only from then.
            let shown() =
                row.Visible && (match row.FindForm() with null -> false | form -> form.Visible && form.WindowState<>FormWindowState.Minimized)
            timer.Tick.Add(fun _ ->
                let p = palette()
                // A theme change repaints everything with the new colours; leave those alone.
                if row.IsDisposed || p.background<>start.background || p.accent<>start.accent then finish false
                elif not clock.IsRunning && not (shown()) then ()
                else
                    clock.Start()
                    let elapsed = clock.Elapsed.TotalMilliseconds
                    if elapsed >= SettingsFlash.hold+SettingsFlash.fade then finish true
                    else
                        let strength = 0.22*SettingsFlash.strength elapsed
                        for item,color in targets do item.BackColor <- mix color p.accent strength
                        repaint())
            timer.Start())

    let button caption =
        let button = new SettingsActionButton(Text=caption, AutoSize=true, MinimumSize=Size(Dpi.scale 76,Dpi.scale 30))
        button.Padding <- Padding(Dpi.scale 8,Dpi.scale 2,Dpi.scale 8,Dpi.scale 2)
        button.Font <- bodyFont()
        button

    let runHiddenRow() =
        let caption = tr Strings.MouseGestures.runHidden
        let hint = tr Strings.MouseGestures.runHiddenHelp
        let toggle = new SettingsToggle(AccessibleName=caption,AccessibleDescription=hint,Anchor=AnchorStyles.Left,Margin=Padding(0,0,Dpi.scale 8,0))
        let label = new Label(Text=caption,AutoSize=true,UseMnemonic=false,Cursor=Cursors.Hand,Anchor=AnchorStyles.Left,Margin=Padding.Empty)
        let help = new SettingsHelpButton(hint,AccessibleName=caption,Anchor=AnchorStyles.Left,Margin=Padding(Dpi.scale 4,0,0,0))
        label.Click.Add(fun _ -> toggle.Checked <- not toggle.Checked)
        let row = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Anchor=AnchorStyles.Left,
                                      Margin=Padding(0,Dpi.scale 6,0,0))
        row.Controls.AddRange [|toggle :> Control;label :> Control;help :> Control|]
        row,toggle

    let choice (items:string[]) =
        let combo = new SettingsCombo(items,Font=bodyFont())
        combo.FitToItems()
        combo

    /// The caller owns the bitmap. Avoid Shell lookups on UNC paths.
    let programIcon = LaunchIcons.file

    /// Keep Shell bitmaps with the control that paints them, including misses for unavailable apps.
    let programIconRenderer (owner:Control) =
        let icons = Collections.Generic.Dictionary<string * int,Bitmap>()
        owner.Disposed.Add(fun _ ->
            for image in icons.Values do
                if not (isNull image) then image.Dispose()
            icons.Clear())
        fun (graphics:Graphics) (bounds:Rectangle) (target:string) ->
            let path = target.Trim().Trim('"')
            let key = path,bounds.Width
            let image =
                match icons.TryGetValue key with
                | true,bitmap -> bitmap
                | _ ->
                    let bitmap = programIcon path bounds.Width
                    icons.[key] <- bitmap
                    bitmap
            if isNull image then
                let state = graphics.Save()
                graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                let side = float32 (min bounds.Width bounds.Height)
                graphics.TranslateTransform(float32 bounds.X+(float32 bounds.Width-side)/2.f,
                                            float32 bounds.Y+(float32 bounds.Height-side)/2.f)
                graphics.ScaleTransform(side/16.f,side/16.f)
                use pen = new Pen((SettingsColors.current()).text,1.25f)
                use window = SettingsShapes.rounded (RectangleF(1.5f,2.5f,12.f,10.f)) 2.f
                graphics.DrawPath(pen,window)
                graphics.DrawLine(pen,1.5f,5.5f,13.5f,5.5f)
                graphics.Restore(state)
            else graphics.DrawImage(image,bounds)

    /// Show the Shell display name at rest and keep the actual launch target available for editing.
    let programTargetInput width (target:TextBox) =
        let frame = new SettingsTextInput(target,Width=width)
        let caption = new Label(Name="program-app-name",Font=target.Font,Visible=false,UseMnemonic=false,
                                TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Cursor=Cursors.IBeam)
        frame.Controls.Add(caption)
        caption.BringToFront()
        let drawIcon = programIconRenderer frame
        let mutable lastTarget = ""
        let refresh() =
            if not target.Focused && lastTarget<>target.Text then
                lastTarget <- target.Text
                caption.Text <- Shell.tryApplicationName lastTarget |> Option.defaultValue ""
            caption.Visible <- not target.Focused && caption.Text<>""
            let inset = if String.IsNullOrWhiteSpace lastTarget || target.Text<>lastTarget then 0 else Dpi.scale 22
            if frame.LeadingSpace<>inset then
                frame.LeadingSpace <- inset
                frame.PerformLayout()
            frame.Invalidate()
        frame.Paint.Add(fun e ->
            if frame.LeadingSpace>0 then
                let side = Dpi.scale 16
                drawIcon e.Graphics (Rectangle(Dpi.scale 12,(frame.Height-side)/2,side,side)) lastTarget)
        frame.Layout.Add(fun _ -> caption.Bounds <- target.Bounds)
        target.TextChanged.Add(fun _ -> refresh())
        target.GotFocus.Add(fun _ -> refresh())
        target.LostFocus.Add(fun _ -> refresh())
        caption.MouseDown.Add(fun e -> if e.Button=MouseButtons.Left then target.Focus() |> ignore)
        refresh()
        frame

    let programPicker editing (target:TextBox) (editor:ProgramEditor) =
        let choose = button (tr Strings.MouseGestures.chooseApp)
        let more = new SettingsCombo([|tr Strings.MouseGestures.browseFile|],Font=bodyFont(),
                                     AccessibleName=tr Strings.MouseGestures.browseFile)
        let split = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                        Name="program-picker",Margin=Padding.Empty)
        choose.Name <- "choose-installed-app"
        choose.Margin <- Padding.Empty
        more.Margin <- Padding(Dpi.scale 6,0,0,0)
        more.Size <- Size(Dpi.scale 34,choose.PreferredSize.Height)
        split.Controls.AddRange [|choose :> Control;more|]
        let mutable menu : SettingsCombo option = None
        let mutable loading = false
        let mutable requested = false
        let show (list:SettingsCombo) =
            list.DropDownAnchor <- Some(choose.RectangleToScreen(choose.ClientRectangle))
            list.OpenDropDown()
        let loaded (apps:(string*string) array) =
            loading <- false
            if apps.Length>0 then
                let list = choice (apps |> Array.map fst)
                menu <- Some list
                list.Visible <- false
                choose.Controls.Add(list)
                list.AccessibleName <- choose.Text
                list.SearchCue <- Some(tr Strings.AppRules.findApplication)
                let drawIcon = programIconRenderer list
                list.ItemGlyph <- Some(fun index g bounds _ -> drawIcon g bounds (snd apps.[index]))
                list.MaxRows <- Some 12
                list.MatchDropDownWidth <- Some split.Parent
                list.Chosen.Add(fun index ->
                    let caption,path = apps.[index]
                    editor.SelectApp(path,caption))
            if requested && split.Visible then
                match menu with
                | Some list -> show list
                | None ->
                    MessageBox.Show(split.FindForm(),tr Strings.MouseGestures.noInstalledApps,choose.Text,
                                    MessageBoxButtons.OK,MessageBoxIcon.Information) |> ignore
            requested <- false
        // Enumerate AppsFolder on its own STA. Only names and targets cross to the dialog.
        let preload() =
            if not loading && menu.IsNone && split.IsHandleCreated then
                loading <- true
                let ui = Threading.SynchronizationContext.Current
                let worker = Threading.Thread(Threading.ThreadStart(fun () ->
                    let apps = try Shell.installedApplications() with _ -> [||]
                    ui.Post((fun _ -> if not split.IsDisposed then loaded apps),null)))
                worker.IsBackground <- true
                worker.SetApartmentState(Threading.ApartmentState.STA)
                worker.Start()
        split.VisibleChanged.Add(fun _ -> if split.Visible then preload() else requested <- false)
        split.HandleCreated.Add(fun _ -> if split.Visible then preload())
        choose.Click.Add(fun _ ->
            match menu with
            | Some list -> show list
            | None -> requested <- not requested; preload())
        more.Chosen.Add(fun _ ->
            more.SelectedIndex <- -1
            use picker = programFileDialog (if editing then Some target.Text else None)
            if picker.ShowDialog(split.FindForm())=DialogResult.OK then editor.SelectFile picker.FileName)
        split

    let page() =
        let panel = new SettingsPage()
        panel.Font <- bodyFont()
        panel :> Panel,panel.contentTable
    let add (table:TableLayoutPanel) (control:Control) =
        let row = table.RowCount
        table.RowCount <- row+1
        table.RowStyles.Add(RowStyle(SizeType.AutoSize)) |> ignore
        control.Dock <- DockStyle.Top
        table.Controls.Add(control,0,row)

    let section (table:TableLayoutPanel) caption =
        let label = new Label(Text=caption,AutoSize=true,Font=sectionFont())
        // Close to its first row, which has its own top padding.
        label.Margin <- Padding(0,(if table.RowCount=0 then 0 else Dpi.scale 24),0,Dpi.scale 4)
        add table label

    /// Marks a label as something the app says about the settings, such as a colour it adjusted:
    /// a bar down its left side in the accent colour, the text set in from it.
    let notice (label:Label) =
        label.Padding <- Padding(Dpi.scale 10,Dpi.scale 2,0,Dpi.scale 2)
        label.Paint.Add(fun e ->
            let p = SettingsColors.current()
            use bar = new SolidBrush(if SystemInformation.HighContrast then SystemColors.Highlight else p.accent)
            e.Graphics.FillRectangle(bar,Rectangle(0,0,Dpi.scale 3,label.Height)))

    let note (table:TableLayoutPanel) caption =
        let label = new Label(Text=caption,AutoSize=true,Tag="muted")
        label.Margin <- Padding(0,0,0,Dpi.scale 12)
        label.MaximumSize <- Size(Dpi.scale 550,0)
        add table label

    let private rowWithHelp program (table:TableLayoutPanel) caption description (help:string option) (editor:Control) =
        let row = new SettingsRow(AutoSize=true,ColumnCount=2,Padding=Padding(0,Dpi.scale 8,0,Dpi.scale 8),Margin=Padding.Empty)
        program |> Option.iter(fun (target,_) ->
            let size = Dpi.scale 24
            let draw = programIconRenderer row
            row.Padding <- Padding(size+Dpi.scale 10,Dpi.scale 5,0,Dpi.scale 5)
            row.Paint.Add(fun e -> draw e.Graphics (Rectangle(0,(row.Height-size)/2,size,size)) target))
        row.MinimumSize <- Size(0,Dpi.scale (if String.IsNullOrWhiteSpace(description) then 44 else 56))
        row.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        row.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        let labels = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,
                                         Anchor=(AnchorStyles.Left ||| AnchorStyles.Right),Margin=Padding(0,0,Dpi.scale 16,0))
        // Laid out once, in the table, instead of after each part is added.
        row.SuspendLayout()
        labels.SuspendLayout()
        labels.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let name = new Label(Text=caption,AutoSize=true,Dock=DockStyle.Fill,Font=rowFont(),UseMnemonic=false,Margin=Padding.Empty)
        let detail = new SettingsEllipsisLabel(Text=description,AutoSize=false,Font=descriptionFont(),Height=descriptionFont().Height,
                               MinimumSize=Size(0,descriptionFont().Height),Dock=DockStyle.Fill,Tag="muted",
                               Margin=Padding(0,Dpi.scale 4,0,0))
        detail.SingleLine <- program.IsSome
        labels.RowCount <- if String.IsNullOrWhiteSpace(description) then 1 else 2
        labels.RowStyles.Add(RowStyle(SizeType.AutoSize)) |> ignore
        if labels.RowCount=2 then
            let style = RowStyle(SizeType.Absolute,float32(descriptionFont().Height+detail.Margin.Vertical))
            labels.RowStyles.Add(style) |> ignore
            // The description wraps to as many lines as the column's width needs. Its height is set
            // here, on every layout, rather than by auto-size: an auto-size row collapses around
            // this docked label, and WinForms rescales absolute heights when a page is added to a
            // window that has already been laid out.
            // Every layout of the row asks again, mostly at the same width.
            let mutable measured = struct(0,(null:Font),0)
            if not detail.SingleLine then labels.Layout.Add(fun _ ->
                let width = max 40 (labels.ClientSize.Width-Dpi.scale 8)
                let font = descriptionFont()
                let textHeight =
                    match measured with
                    | struct(w,f,h) when w=width && obj.ReferenceEquals(f,font) -> h
                    | _ ->
                        let h = TextRenderer.MeasureText(description,font,Size(width,Int32.MaxValue),
                                                         TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak).Height
                        measured <- struct(width,font,h)
                        h
                let height = float32(max font.Height textHeight+detail.Margin.Vertical)
                if style.Height<>height then style.Height <- height)
        if not (String.IsNullOrWhiteSpace(description)) then labels.Controls.Add(detail,0,1)
        let helpButton = help |> Option.map(fun text ->
            new SettingsHelpButton(text,Anchor=AnchorStyles.Left,Margin=Padding(Dpi.scale 4,0,0,0),Font=rowFont(),
                                   AccessibleName=caption))
        let accessory =
            match program with
            | Some(_,actions) -> Some (actions:Control)
            | None -> helpButton |> Option.map(fun button -> button :> Control)
        match accessory with
        | None -> labels.Controls.Add(name,0,0)
        | Some button ->
            let heading = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                              Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty)
            name.Dock <- DockStyle.None
            name.Anchor <- AnchorStyles.Left
            heading.Controls.Add(name)
            heading.Controls.Add(button)
            labels.Controls.Add(heading,0,0)
        labels.SizeChanged.Add(fun _ ->
            let width=max 40 (labels.ClientSize.Width-Dpi.scale 8)
            let noticeWidth = accessory |> Option.map(fun button -> button.Width+button.Margin.Horizontal) |> Option.defaultValue 0
            name.MaximumSize <- Size(max 40 (width-noticeWidth),0)
            detail.MaximumSize <- Size(width,0))
        editor.Anchor <- AnchorStyles.Right
        editor.Margin <- Padding(0)
        editor.AccessibleName <- caption
        // Only the editor is disabled; labels keep their normal hierarchy and contrast.
        name.ForeColor <- (palette()).text
        detail.ForeColor <- (palette()).muted
        row.Controls.Add(labels,0,0)
        row.Controls.Add(editor,1,0)
        // A separator follows every row except the last one still shown.
        let isShown (control:Control) = match control with :? SettingsRow as other -> not other.Collapsed | _ -> true
        row.Paint.Add(fun e ->
            let below = table.Controls |> Seq.cast<Control> |> Seq.exists(fun other -> table.GetRow(other) > table.GetRow(row) && isShown other)
            if below then
                use pen = new Pen((palette()).border)
                e.Graphics.DrawLine(pen,row.Padding.Left,row.Height-1,row.Width,row.Height-1))
        add table row
        // Outermost first: the row places the labels, which then lay out at that width.
        row.ResumeLayout(true)
        labels.ResumeLayout(true)
        row

    let programRow table target actions caption description editor = rowWithHelp (Some(target,actions)) table caption description None editor
    let rowControl table caption description editor = rowWithHelp None table caption description None editor
    let row table caption description editor = rowControl table caption description editor |> ignore

    /// A catalog setting's row with a description and (i) text of its own, such as a file path.
    let settingRowWithHelp table id (description:string) (help:string option) (editor:Control) =
        let definition = SettingsCatalog.find id
        editor.Name <- id
        editor.AccessibleDescription <- String.concat " " (description :: Option.toList help)
        rowWithHelp None table (tr definition.text.caption) description help editor

    let settingRowWith table id description editor =
        settingRowWithHelp table id description (SettingsCatalog.help id |> Option.map tr) editor

    /// The row, for a setting that is collapsed while another one makes it meaningless.
    let settingRowControl table id (editor:Control) =
        settingRowWith table id (tr (SettingsCatalog.find id).text.description) editor

    let settingRow table id editor = settingRowControl table id editor |> ignore

    /// Clickable suggestions below a setting's description, keeping its editor aligned with other rows.
    let settingRowWithActions table id editor (actions:Control list) =
        let row = settingRowControl table id editor
        let labels = row.GetControlFromPosition(0,0) :?> TableLayoutPanel
        let height = actions |> List.fold(fun height action -> max height (action.Height+action.Margin.Vertical)) 0
        let buttons = new FlowLayoutPanel(Height=height,Dock=DockStyle.Fill,WrapContents=false,
                                         Margin=Padding(0,Dpi.scale 4,0,0))
        for action in actions do buttons.Controls.Add(action)
        let index = labels.RowCount
        labels.RowCount <- index+1
        labels.RowStyles.Add(RowStyle(SizeType.Absolute,float32(height+buttons.Margin.Vertical))) |> ignore
        labels.Controls.Add(buttons,0,index)
        row
    /// Keep dependent settings inset while their editors stay aligned on the right.
    let indentDependentRow (row:SettingsRow) =
        let padding = row.Padding
        row.Padding <- Padding(Dpi.scale 20,padding.Top,padding.Right,padding.Bottom)

    let sectionCard table caption =
        section table caption
        let card = new SettingsCard()
        add table card
        card :> TableLayoutPanel

    /// A section heading with controls at its right end, such as a reset button or a preset list.
    let sectionHeading (table:TableLayoutPanel) caption (actions:Control list) =
        let heading = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1+actions.Length,RowCount=1,
                                           Margin=Padding(0,(if table.RowCount=0 then 0 else Dpi.scale 24),0,Dpi.scale 4))
        heading.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        for _ in actions do heading.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        heading.Controls.Add(new Label(Text=caption,AutoSize=true,Font=sectionFont(),Anchor=AnchorStyles.Left,Margin=Padding.Empty),0,0)
        actions |> List.iteri(fun index action ->
            action.Anchor <- AnchorStyles.Right
            heading.Controls.Add(action,index+1,0))
        add table heading

    /// A section card whose heading has an (i) that explains the whole section.
    let sectionCardWithHelp (table:TableLayoutPanel) caption (help:string) =
        let heading = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                          Margin=Padding(0,(if table.RowCount=0 then 0 else Dpi.scale 24),0,Dpi.scale 4))
        let label = new Label(Text=caption,AutoSize=true,Font=sectionFont(),Anchor=AnchorStyles.Left,Margin=Padding.Empty)
        let button = new SettingsHelpButton(help,Anchor=AnchorStyles.Left,Margin=Padding(Dpi.scale 6,0,0,0),
                                            Font=rowFont(),AccessibleName=caption)
        heading.Controls.Add(label)
        heading.Controls.Add(button)
        add table heading
        let card = new SettingsCard()
        add table card
        card :> TableLayoutPanel

    let programFields width (targetBox:TextBox) (browse:Control) (nameBox:TextBox) (argsBox:TextBox) (hiddenRow:Control) makePresets =
        let target = programTargetInput (Dpi.scale 180) targetBox
        let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 180)
        let args = new SettingsTextInput(argsBox,Width=Dpi.scale 140)
        let stretch = AnchorStyles.Left ||| AnchorStyles.Right
        let label caption =
            new Label(Text=tr caption,AutoSize=true,UseMnemonic=false,Tag="muted",Anchor=AnchorStyles.Left,Margin=Padding.Empty)
        let fields = new TableLayoutPanel(ColumnCount=2,RowCount=5,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                          MinimumSize=Size(width,0),MaximumSize=Size(width,0),Margin=Padding.Empty)
        fields.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        fields.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let title = label Strings.MouseGestures.programTarget
        let header = new TableLayoutPanel(ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=stretch,Margin=Padding(0,0,0,Dpi.scale 4))
        header.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.f)) |> ignore
        header.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        header.Controls.Add(title,0,0)
        match makePresets with
        | Some create ->
            let presets : Control = create fields
            presets.Anchor <- AnchorStyles.Right
            presets.Margin <- Padding.Empty
            header.Controls.Add(presets,1,0)
        | None -> ()
        let path = new TableLayoutPanel(ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=stretch,Margin=Padding.Empty)
        path.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        path.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        target.Anchor <- stretch
        target.Margin <- Padding(0,0,Dpi.scale 6,0)
        browse.MinimumSize <- Size(Dpi.scale 72,target.Height)
        browse.Margin <- Padding.Empty
        path.Controls.Add(target,0,0)
        path.Controls.Add(browse,1,0)
        fields.Controls.Add(header,0,0)
        fields.Controls.Add(path,0,1)
        fields.SetColumnSpan(header,2)
        fields.SetColumnSpan(path,2)
        let gap = Dpi.scale 6
        for row,caption,input in [2,Strings.MouseGestures.programArgs,args;3,Strings.MouseGestures.programDisplayName,nameInput] do
            let fieldLabel = label caption
            fieldLabel.Margin <- Padding(0,gap,Dpi.scale 8,0)
            input.Anchor <- stretch
            input.Margin <- Padding(0,gap,0,0)
            fields.Controls.Add(fieldLabel,0,row)
            fields.Controls.Add(input,1,row)
        hiddenRow.Anchor <- AnchorStyles.Right
        fields.Controls.Add(hiddenRow,1,4)
        fields
