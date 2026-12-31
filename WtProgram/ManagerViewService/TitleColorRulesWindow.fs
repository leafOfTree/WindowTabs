namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// One list on the main STA, independent of which tabs are open.
module TitleColorRulesWindow =
    let mutable private current : Form = null

    let private edit (owner:Form) (original:TabTitleColor option) =
        let px = Dpi.scale
        let width = px 368
        let initial = original |> Option.defaultValue
                        { processPath=""; title=""; matchType=TitleColors.contains; color=Theme.formatTabColor (PaletteColor Theme.tabColorOrder.Head) }
        let action = tr (if original.IsSome then Strings.Common.edit else Strings.Settings.addTitleColor)
        use dialog = new Form(Name="title-color-editor",Text=action+" · "+owner.Text,Font=SettingsUi.bodyFont(),
                              StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                              MaximizeBox=false,MinimizeBox=false,ShowIcon=false,ShowInTaskbar=false,
                              AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink)
        let layout = new TableLayoutPanel(ColumnCount=1,RowCount=8,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                         Padding=Padding(px 18,px 4,px 18,px 16))
        dialog.Controls.Add layout
        let field label (control:Control) =
            let caption = tr label
            layout.Controls.Add(new Label(Text=caption,AutoSize=true,UseMnemonic=false,Margin=Padding(0,px 12,0,px 5)))
            control.AccessibleName <- caption
            control.Margin <- Padding.Empty
            control.Width <- width
            layout.Controls.Add control

        // A handwritten pattern keeps its method and scope when its text or colour is edited.
        let kinds = if TitleColors.allApps initial then [|TitleColors.contains;TitleColors.exact|] else [|initial.matchType|]
        let method = SettingsUi.choice (kinds |> Array.map(fun kind -> tr WindowTitleMatcher.labels.[kind]))
        method.Name <- "title-color-method"
        method.SelectedIndex <- Array.findIndex ((=) initial.matchType) kinds
        method.Enabled <- kinds.Length>1
        field Strings.Workspaces.matchMethod method
        let text = new TextBox(Name="title-color-text",Text=initial.title,AccessibleName=tr Strings.Settings.titleColorText)
        field Strings.Settings.titleColorText (new SettingsTextInput(text))

        let palette = Array.ofList Theme.tabColorOrder
        let labels = palette |> Array.map(fun index -> tr Strings.Settings.tabColorNames.[index])
        let colors = SettingsUi.choice (Array.append labels [|tr Strings.Settings.customTabColor|])
        colors.Name <- "title-color-palette"
        colors.AccessibleName <- tr Strings.TabMenu.borderPalette
        colors.PreferredColumns <- 2
        let custom = new LinkedColorInput("title-color-custom",AccessibleName=tr Strings.Settings.customTabColor,Width=px 172)
        let colorRow = new Panel(Height=colors.Height)
        colorRow.Controls.AddRange [|colors;custom|]
        field Strings.TabMenu.borderPalette colorRow
        custom.Left <- width-custom.Width
        let choice = Theme.parseTabColor initial.color |> Option.defaultValue (PaletteColor palette.[0])
        colors.SelectedIndex <- palette |> Array.tryFindIndex(fun index -> PaletteColor index=choice) |> Option.defaultValue palette.Length
        let customSelected() = colors.SelectedIndex=palette.Length
        let arrangeColor() =
            custom.Visible <- customSelected()
            colors.Width <- if customSelected() then custom.Left-px 8 else width
        colors.SelectedIndexChanged.Add(fun _ -> arrangeColor())
        arrangeColor()
        let customToken dark = custom.Token |> Option.defaultWith(fun () -> Theme.colorToken dark choice)
        let updateSwatches() =
            let dark = ThemeService.currentIsDark()
            let shades = palette |> Array.map(fun index -> Theme.tabColor dark (PaletteColor index))
            colors.ItemColors <- Array.append shades [|Theme.tabColor dark (Theme.colorChoice (customToken dark))|]
        custom.TokenChanged.Add(fun _ -> updateSwatches())
        ThemeBinding.watch dialog (fun () ->
            SettingsUi.apply dialog
            let dark = ThemeService.currentIsDark()
            custom.ShowToken(dark,customToken dark)
            updateSwatches())

        let note = new Label(Name="title-color-error",AutoSize=true,MaximumSize=Size(width,0),UseMnemonic=false,
                             Margin=Padding(0,px 6,0,0),Visible=false)
        let buttons = new FlowLayoutPanel(AutoSize=true,WrapContents=false,Anchor=AnchorStyles.Right,Margin=Padding(0,px 18,0,0))
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        let save = SettingsUi.button (tr Strings.Common.save)
        cancel.DialogResult <- DialogResult.Cancel
        cancel.Margin <- Padding(0,0,px 8,0)
        save.Margin <- Padding.Empty
        save.Kind <- SettingsButtonKind.Primary
        buttons.Controls.AddRange [|cancel;save|]
        layout.Controls.AddRange [|note;buttons|]
        dialog.AcceptButton <- save
        dialog.CancelButton <- cancel
        let validate() =
            let color =
                if not (customSelected()) then Some(PaletteColor palette.[colors.SelectedIndex])
                elif custom.SourceLabel<>"" then custom.Token |> Option.map Theme.colorChoice
                else SettingsHex.parse custom.TextBox.Text |> Option.map CustomColor
            let result =
                match color with
                | None -> Result.Error Strings.TabMenu.borderInvalid
                | Some value ->
                    let next = { initial with title=text.Text; matchType=kinds.[method.SelectedIndex]; color=Theme.formatTabColor value }
                    TitleColors.edit (TabTitleColors.rules()) original next
            note.Text <- match result with Result.Error message when not (String.IsNullOrWhiteSpace text.Text) -> tr message | _ -> ""
            note.Visible <- note.Text<>""
            save.Enabled <- Result.isOk result
            result
        let refresh _ = validate() |> ignore
        text.TextChanged.Add refresh
        method.SelectedIndexChanged.Add refresh
        colors.SelectedIndexChanged.Add refresh
        custom.TextBox.TextChanged.Add refresh
        custom.TokenChanged.Add refresh
        use subscription = Services.settings.notifyValue "tabTitleColors" refresh
        save.Click.Add(fun _ ->
            match validate() with
            | Result.Error _ -> ()
            | Ok rules ->
                Services.settings.setValue("tabTitleColors",box rules)
                dialog.DialogResult <- DialogResult.OK)
        dialog.Shown.Add(fun _ ->
            refresh()
            text.Focus() |> ignore
            text.SelectAll())
        dialog.ShowDialog(owner) |> ignore

    let private create (hwnd:IntPtr) =
        let px = Dpi.scale
        let work = (if hwnd=IntPtr.Zero then Screen.FromPoint(Cursor.Position) else Screen.FromHandle(hwnd)).WorkingArea
        let caption = tr Strings.Settings.savedTitleColors
        let form = new Form(Name="title-color-rules",Text=caption,Font=SettingsUi.bodyFont(),ShowIcon=false,
                            StartPosition=FormStartPosition.Manual,Padding=Padding(px 12),KeyPreview=true,
                            MinimumSize=Size(min work.Width (px 460),min work.Height (px 220)),
                            Size=Size(min work.Width (px 620),min work.Height (px 360)))
        form.Location <- Point(work.Left+(work.Width-form.Width)/2,work.Top+(work.Height-form.Height)/2)
        let columns =
            [ TreeListColumn(tr Strings.Settings.titleCondition,0,TextColumn)
              TreeListColumn(tr Strings.TabMenu.borderPalette,140,TextColumn)
              TreeListColumn("",58,ActionColumn) ]
        let list = new SettingsTreeList(columns,Name="title-color-list",AccessibleName=caption,ShowExpanders=false,
                                        RowHeight=36,ExpandOnDoubleClick=false,RowActions=[EditGlyph;DeleteGlyph],
                                        EmptyText=tr Strings.Settings.noTitleColors,TabIndex=1)
        list.GlyphTips <- Map.ofList [EditGlyph,tr Strings.Common.edit;DeleteGlyph,tr Strings.AppRules.deleteRule]
        let add = SettingsUi.button ("+ "+tr Strings.Settings.addTitleColor)
        add.Name <- "title-color-add"
        add.Kind <- SettingsButtonKind.Primary
        add.Margin <- Padding(0,0,0,px 10)
        let toolbar = new FlowLayoutPanel(Dock=DockStyle.Top,FlowDirection=FlowDirection.RightToLeft,
                                          WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,TabIndex=0)
        toolbar.Controls.Add add
        form.Controls.Add(new SettingsListCard(list,Dock=DockStyle.Fill,TabIndex=1))
        form.Controls.Add toolbar
        let refresh() =
            let dark = ThemeService.currentIsDark()
            list.Roots.Clear()
            for rule in TabTitleColors.rules() do
                let condition = tr (Strings.Settings.titleColorCondition rule.matchType rule.title)
                let label =
                    if TitleColors.allApps rule then condition else
                    let app = try IO.Path.GetFileName rule.processPath with :? ArgumentException -> rule.processPath
                    app+" · "+condition
                let color = Theme.parseTabColor rule.color
                let colorName =
                    match color with
                    | Some(PaletteColor index) -> tr Strings.Settings.tabColorNames.[index]
                    | _ -> rule.color
                list.Roots.Add(TreeListItem(label,Tag=rule,Values=[|"";colorName|],AlwaysShowActions=true,
                                            ValueSwatch=Option.map (Theme.tabColor dark) color))
            list.Rebuild()
        let remove (item:TreeListItem) = TabTitleColors.remove (item.Tag :?> TabTitleColor)
        let editRow (item:TreeListItem) = edit form (Some(item.Tag :?> TabTitleColor))
        add.Click.Add(fun _ -> edit form None)
        list.ItemActivated.Add editRow
        list.ActionInvoked.Add(fun (item,action) -> if action=0 then editRow item else remove item)
        form.KeyDown.Add(fun e ->
            match e.KeyData with
            | Keys.Escape -> e.Handled <- true; form.Close()
            | Keys.Delete when list.ContainsFocus && not (isNull list.SelectedItem) -> e.Handled <- true; remove list.SelectedItem
            | _ -> ())
        let subscription = Services.settings.notifyValue "tabTitleColors" (fun _ -> refresh())
        form.Disposed.Add(fun _ ->
            subscription.Dispose()
            current <- null)
        ThemeBinding.watch form (fun () -> SettingsUi.apply form; refresh())
        form

    let show hwnd =
        if isNull current then current <- create hwnd
        let form = current
        if not form.Visible then
            try form.Show()
            with _ -> form.Dispose(); reraise()
        // A hidden startup can suppress the first native Show while WinForms reports Visible.
        let native = OS().windowFromHwnd(form.Handle)
        if not native.isVisible then native.showNoActivate()
        native.setForegroundOrRestore(true)
        form.Activate()
