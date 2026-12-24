namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open System.Runtime.InteropServices

module SettingsBindings =
    open SettingsUi
    /// Keeps a control showing its setting as the palette, a shortcut or a reset changes it, on
    /// the control's own thread.
    let follow (control:Control) key (show:obj -> unit) =
        let subscription = Services.settings.notifyValue key (fun value ->
            if not control.IsDisposed then
                if control.InvokeRequired then
                    try control.BeginInvoke(Action(fun () -> if not control.IsDisposed then show value)) |> ignore
                    with :? InvalidOperationException -> ()
                else show value)
        control.Disposed.Add(fun _ -> subscription.Dispose())

    let settingToggle key =
        let check = new SettingsToggle()
        check.Checked <- Services.settings.getValue(key) :?> bool
        check.CheckedChanged.Add(fun _ ->
            if key="enableTabbingByDefault" then Services.filter.isTabbingEnabledForAllProcessesByDefault <- check.Checked
            else Services.settings.setValue(key,box check.Checked))
        follow check key (fun value -> match value with :? bool as on when on<>check.Checked -> check.Checked <- on | _ -> ())
        check

    let toggleRow table id =
        let key = SettingsCatalog.toggleKey id
        let control = settingToggle key
        SettingsUi.settingRow table id control

    /// A Choice setting's labels as the catalog names them, in the order of its values.
    let labels id = SettingsCatalog.choiceLabels id |> List.map tr |> Array.ofList

    /// A dropdown for a Choice setting, without a row, its labels the catalog's.
    let choice id =
        match (SettingsCatalog.find id).binding with
        | Choice(key,values,fallback) ->
            let values = Array.ofList values
            let choice = SettingsUi.choice (labels id)
            let indexOf value = Array.tryFindIndex ((=) value) values
            choice.SelectedIndex <- indexOf (Services.settings.getValue(key) :?> string)
                                    |> Option.orElse (indexOf fallback) |> Option.defaultValue 0
            choice.SelectedIndexChanged.Add(fun _ ->
                if choice.SelectedIndex >= 0 then Services.settings.setValue(key,box values.[choice.SelectedIndex]))
            follow choice key (fun value ->
                match value with
                | :? string as chosen -> indexOf chosen |> Option.iter(fun index -> if index<>choice.SelectedIndex then choice.SelectedIndex <- index)
                | _ -> ())
            choice
        | _ -> invalidArg "id" "Not a choice"

    /// Two visible choices with native radio-button navigation and accessibility.
    let segmentedRow table id =
        match (SettingsCatalog.find id).binding with
        | Choice(key,[first;second],fallback) ->
            let captions = labels id
            let width = captions |> Array.map(fun text -> (TextRenderer.MeasureText(text,bodyFont())).Width) |> Array.max
            let segment = Size(max (Dpi.scale 66) (width+Dpi.scale 26),Dpi.scale 28)
            let panel = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                            WrapContents=false,Margin=Padding.Empty,Padding=Padding(Dpi.scale 3))
            let paintTrack (g:Graphics) (origin:Point) =
                let state = g.Save()
                g.TranslateTransform(-float32 origin.X,-float32 origin.Y)
                use baseFill = new SolidBrush(panel.BackColor)
                g.FillRectangle(baseFill,panel.ClientRectangle)
                let p = SettingsColors.current()
                use track = SettingsShapes.rounded (SettingsShapes.outlineRect panel.Width panel.Height) (float32 (panel.Height-1)/2.f)
                use fill = new SolidBrush(p.background)
                use pen = new Pen(p.border)
                g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                g.FillPath(fill,track)
                g.DrawPath(pen,track)
                g.Restore(state)
            panel.Paint.Add(fun e -> paintTrack e.Graphics Point.Empty)
            let values = [|first;second|]
            let buttons = captions |> Array.mapi(fun index label ->
                let button =
                    { new RadioButton(UseMnemonic=false,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,
                                      Text=label,AccessibleName=label,Font=bodyFont(),Margin=Padding.Empty) with
                        // A transparent radio button can replay the sibling's buffered pixels.
                        // Repaint its own slice of the shared track on every state change.
                        override _.OnPaintBackground(_) = ()
                        override this.OnPaint(e) =
                            let p = SettingsColors.current()
                            paintTrack e.Graphics this.Location
                            let hot = this.ClientRectangle.Contains(this.PointToClient(Cursor.Position))
                            let bg = if this.Checked then p.accent elif hot then p.hover else p.background
                            let ink = if this.Checked then p.onAccent else p.text
                            if this.Checked || hot then
                                use fill = new SolidBrush(bg)
                                use path = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (float32 (this.Height-1)/2.f)
                                e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                                e.Graphics.FillPath(fill,path)
                            TextRenderer.DrawText(e.Graphics,this.Text,this.Font,this.ClientRectangle,ink,
                                TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix)
                            if this.Focused && this.ShowFocusCues then
                                ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(this.ClientRectangle,-3,-3),ink,bg) }
                button.Size <- segment
                button.CheckedChanged.Add(fun _ ->
                    if button.Checked && (Services.settings.getValue(key) :?> string) <> values.[index] then
                        Services.settings.setValue(key,box values.[index]))
                panel.Controls.Add button
                button)
            let show (value:obj) =
                let value = match value with :? string as v when Array.contains v values -> v | _ -> fallback
                buttons.[if value=first then 0 else 1].Checked <- true
            show (Services.settings.getValue key)
            follow panel key show
            SettingsUi.settingRowControl table id panel
        | _ -> invalidArg "id" "Expected two choices"

    let choiceRow table id =
        let choice = choice id
        SettingsUi.settingRow table id choice
        choice

    let number id =
        let low,high = SettingsCatalog.range id
        let editor = new SettingsNumberInput(Minimum=decimal low,Maximum=decimal high,Value=decimal (Services.settings.getValue id :?> int))
        editor.ValueChanged.Add(fun _ -> Services.settings.setValue(id,box (int editor.Value)))
        follow editor id (fun value -> match value with :? int as v when int editor.Value<>v -> editor.Value <- decimal v | _ -> ())
        editor

    let themeTiles() =
        let table = new TableLayoutPanel(ColumnCount=3,RowCount=1,Height=Dpi.scale 92,
                                        MinimumSize=Size(0,Dpi.scale 92),MaximumSize=Size(Dpi.scale 450,Dpi.scale 92),
                                        Margin=Padding(0,0,0,Dpi.scale 8))
        table.Name <- "theme"
        table.RowStyles.Add(RowStyle(SizeType.Absolute,float32(Dpi.scale 92))) |> ignore
        for _ in 1..3 do table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f/3.0f)) |> ignore
        let mutable refreshing = false
        let choices =
            Array.zip [|"system";"light";"dark"|] (labels "theme")
            |> Array.mapi (fun index (mode,label) ->
                let tile = new SettingsThemeTile(mode,Text=label,Font=bodyFont(),AccessibleName=label)
                table.Controls.Add(tile,index,0)
                tile.CheckedChanged.Add(fun _ ->
                    if tile.Checked && not refreshing then Services.settings.updateAppearance(fun s -> {s with mode=ThemeMode.parse mode}))
                mode,tile)
        let refresh() =
            refreshing <- true
            try
                let current = Services.settings.appearance.mode |> ThemeMode.serialize
                for mode,tile in choices do tile.Checked <- (mode=current)
            finally refreshing <- false
        refresh()
        ThemeBinding.watch table refresh
        table
