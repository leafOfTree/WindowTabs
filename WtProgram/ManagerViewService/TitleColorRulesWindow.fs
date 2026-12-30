namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// One list on the main STA, independent of which tabs are open.
module TitleColorRulesWindow =
    let mutable private current : Form = null

    let private create (hwnd:IntPtr) =
        let px = Dpi.scale
        let work = (if hwnd=IntPtr.Zero then Screen.FromPoint(Cursor.Position) else Screen.FromHandle(hwnd)).WorkingArea
        let caption = tr Strings.Settings.savedTitleColors
        let form = new Form(Name="title-color-rules",Text=caption,Font=SettingsUi.bodyFont(),ShowIcon=false,
                            StartPosition=FormStartPosition.Manual,Padding=Padding(px 12),KeyPreview=true,
                            MinimumSize=Size(min work.Width (px 560),min work.Height (px 200)),
                            Size=Size(min work.Width (px 700),min work.Height (px 360)))
        form.Location <- Point(work.Left+(work.Width-form.Width)/2,work.Top+(work.Height-form.Height)/2)
        let columns =
            [ TreeListColumn(tr Strings.Settings.titleColorApp,154,TextColumn)
              TreeListColumn(tr Strings.Settings.titleCondition,0,TextColumn)
              TreeListColumn(tr Strings.TabMenu.borderPalette,130,TextColumn)
              TreeListColumn("",32,ActionColumn) ]
        let list = new SettingsTreeList(columns,AccessibleName=caption,ShowExpanders=false,RowHeight=36,TruncatedValueTipColumn=Some 1,
                                        RowActions=[DeleteGlyph],EmptyText=tr Strings.Settings.noTitleColors)
        form.Controls.Add(new SettingsListCard(list,Dock=DockStyle.Fill))
        let refresh() =
            let dark = ThemeService.currentIsDark()
            list.Roots.Clear()
            for rule in TabTitleColors.rules() do
                let app =
                    if TitleColors.allApps rule then tr Strings.MouseGestures.allApps
                    else try IO.Path.GetFileName rule.processPath with :? ArgumentException -> rule.processPath
                let condition = tr (Strings.Settings.titleColorCondition rule.matchType rule.title)
                let color = Theme.parseTabColor rule.color
                let colorName =
                    match color with
                    | Some(PaletteColor index) -> tr Strings.Settings.tabColorNames.[index]
                    | _ -> rule.color
                list.Roots.Add(TreeListItem(app,Tag=rule,Values=[|"";condition;colorName|],AlwaysShowActions=true,
                                            ValueSwatch=Option.map (Theme.tabColor dark) color))
            list.Rebuild()
        let remove (item:TreeListItem) = TabTitleColors.remove (item.Tag :?> TabTitleColor)
        list.ActionInvoked.Add(fun (item,_) -> remove item)
        form.KeyDown.Add(fun e ->
            match e.KeyData with
            | Keys.Escape -> e.Handled <- true; form.Close()
            | Keys.Delete when not (isNull list.SelectedItem) -> e.Handled <- true; remove list.SelectedItem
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
