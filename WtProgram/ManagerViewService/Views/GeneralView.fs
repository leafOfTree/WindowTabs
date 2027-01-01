namespace Bemo
open System
open System.Windows.Forms

type GeneralView() =
    let panel,table = SettingsUi.page()
    do
        let startup = SettingsUi.sectionCard table (tr Strings.General.startup)
        let launch = SettingsCatalog.find "launch-at-sign-in"
        match launch.binding with
        | SystemPage _ ->
            let button = SettingsUi.button (tr Strings.WindowsCommands.startupApps)
            button.Click.Add(fun _ -> SettingRows.run launch |> ignore)
            SettingsUi.settingRow startup launch.id button
        | _ -> SettingsBindings.toggleRow startup launch.id
        SettingsBindings.choiceRow startup "restore-session" |> ignore
        let behaviour = SettingsUi.sectionCard table (tr Strings.General.tabBehavior)
        SettingsBindings.toggleRow behaviour "dim-inactive-groups"
        let position = SettingsBindings.choiceRow behaviour "tab-position"
        let alignment = SettingsBindings.choiceRow behaviour "tab-alignment"
        let updateAlignmentLabels() =
            let column =
                match (SettingsCatalog.find "tab-position").binding with
                | Choice(_,values,_) -> List.tryItem position.SelectedIndex values |> Option.exists SettingsCatalog.tabPositionIsColumn
                | _ -> false
            SettingsCatalog.alignmentLabels column |> List.iteri(fun index label -> alignment.SetItemText(index,tr label))
            alignment.FitToItems()
        updateAlignmentLabels()
        position.SelectedIndexChanged.Add(fun _ -> updateAlignmentLabels())
        let autoHide = SettingsBindings.choiceRow behaviour "auto-hide-tabs"
        let hideStyle = SettingsBindings.choiceRow behaviour "auto-hide-style"
        let showOnSwitch = SettingsUi.settingRowControl behaviour "show-tabs-on-switch" (SettingsBindings.settingToggle "showTabsOnSwitch")
        let hideOptions = [hideStyle.Parent :?> SettingsRow;showOnSwitch]
        hideOptions |> List.iter SettingsUi.indentDependentRow
        let updateHideOptions() = for row in hideOptions do row.Collapsed <- autoHide.SelectedIndex = 0
        updateHideOptions()
        autoHide.SelectedIndexChanged.Add(fun _ -> updateHideOptions())
        SettingsBindings.choiceRow behaviour "hide-single-tab" |> ignore
        // After auto-hide, as the tab menu lists them.
        SettingsBindings.choiceRow behaviour "title-bar-drop" |> ignore
        SettingsBindings.toggleRow behaviour "keep-inactive-off-screen"
        let manageTags = SettingsUi.button (tr Strings.Tags.manage.caption)
        manageTags.AccessibleName <- tr Strings.Tags.manage.caption
        manageTags.Click.Add(fun _ -> Services.tryGet<IWindowTags>() |> Option.iter(fun service -> service.Run(ManageTags IntPtr.Zero)))
        SettingsUi.sectionHeading table (tr Strings.Tags.section) [manageTags]
        let tags = new SettingsCard()
        SettingsUi.add table tags
        SettingsBindings.toggleRow tags "show-tag-dots"
        let background = SettingsBindings.choiceRow tags "focus-background"
        let opacity = SettingsUi.settingRowControl tags "focusMaskOpacity" (SettingsBindings.number "focusMaskOpacity")
        SettingsUi.indentDependentRow opacity
        let showOpacity() = opacity.Collapsed <- background.SelectedIndex<>0
        background.SelectedIndexChanged.Add(fun _ -> showOpacity())
        showOpacity()
        let taskbar = SettingsUi.sectionCard table (tr Strings.General.taskbar)
        SettingsBindings.toggleRow taskbar "combine-taskbar-icons"
        // Last: its options unfold below it once it is on.
        let switcher = SettingsUi.sectionCard table (tr Strings.General.windowSwitcher)
        let enabled = SettingsBindings.settingToggle "replaceAltTab"
        let grouped = SettingsBindings.settingToggle "groupWindowsInSwitcher"
        SettingsUi.settingRow switcher "use-windowtabs-for-alt-tab" enabled
        let style = SettingsBindings.choiceRow switcher "switcher-style"
        let tabs = SettingsBindings.segmentedRow switcher "wheel-tab-layout"
        let translucent = SettingsUi.settingRowControl switcher "translucent-wheel" (SettingsBindings.settingToggle "translucentWheel")
        let groupedRow = SettingsUi.settingRowControl switcher "group-windows-in-the-switcher" grouped
        let shortcuts = SettingsUi.settingRowControl switcher "switcher-shortcuts" (SettingsBindings.settingToggle "switcherShortcuts")
        // These only matter while WindowTabs handles Alt+Tab.
        let dependents = [style.Parent :?> SettingsRow;tabs;translucent;groupedRow;shortcuts]
        dependents |> List.iter SettingsUi.indentDependentRow
        let update() =
            let selected = Services.settings.getValue("switcherStyle") :?> string
            for row in dependents do
                row.Collapsed <- not enabled.Checked || (row=translucent && selected="Magic") || (row=tabs && selected<>"Wheel")
        update()
        enabled.CheckedChanged.Add(fun _ -> update())
        style.SelectedIndexChanged.Add(fun _ -> update())
    interface ISettingsView with
        member _.key = GeneralSettings
        member _.title = tr Strings.Pages.general
        member _.control = panel :> Control
