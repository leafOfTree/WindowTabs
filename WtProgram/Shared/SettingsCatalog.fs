namespace Bemo
open System
open Bemo.Json

type SettingBinding =
    | Toggle of key:string * freshDefault:bool * existingDefault:bool
    | Number of minimum:int * maximum:int
    | Choice of key:string * values:string list * defaultValue:string
    | Shortcut of key:string * defaultCode:int
    | Text of key:string * defaultValue:string
    | Colour
    | Navigation
    | SystemPage of uri:string

type SettingDefinition = {
    id:string
    page:SettingsViewType
    text:SettingText
    binding:SettingBinding }

module SettingsCatalog =
    let stackStyles =
        [ Strings.Settings.stackDropdown,StackDropdown
          Strings.Settings.stackAccordion,StackAccordion
          Strings.TabMenu.useGlobalSettings,FollowStackSetting ]

    let tabSearchScopeDefault = "Group"
    let tabSearchScopeValues = ["Group";"All"]
    let normalizeTabSearchScope value =
        if List.contains value tabSearchScopeValues then value else tabSearchScopeDefault
    let columnWidthDefault = 220
    let columnWidthRange = 48,420
    /// Percent, solid at 100: below 30 the tabs would be hard to find.
    let opacityRange = 30,100
    let opacityDefault = 100
    let maskOpacityRange = 10,100
    let maskOpacityDefault = 75
    let hotCornerDelayRange = 0,1000
    let hotCornerDelayDefault = 200
    let freehandSimilarityRange = 0,100
    let freehandSimilarityDefault = 80
    let leaderKeyPresets = List.zip ["123456789";"QWERTYUIOP";"ASDFGHJKL;"] (Array.toList Strings.Settings.leaderKeyPresets)
    let focusShortcuts =
        [ for id,text,code in ["focus-mode",Strings.Tags.toggleFocus,0x0646
                               "peek-focus",Strings.Tags.peek,0x0620
                               "add-to-focus",Strings.Tags.addCurrent,0x0746] do
              yield { id=id; page=HotKeySettings; text=text; binding=Shortcut(id,code) } ]
    let private definitions = [
        { id="automatic-updates"; page=GeneralSettings; text={caption=Strings.Updates.automatic; description=Strings.Updates.description; keywords=Strings.Updates.title}; binding=Toggle("automaticUpdates",true,true) }
        { id="prerelease-updates"; page=GeneralSettings; text={caption=Strings.Updates.prereleases; description=Strings.Updates.prereleaseHint; keywords=Strings.Updates.title}; binding=Toggle("prereleaseUpdates",false,false) }
        { id="workspace-include-independent"; page=LayoutSettings; text={caption=Strings.Workspaces.includeIndependent; description=Strings.Workspaces.independentDescription; keywords=Strings.Pages.workspaces}; binding=Toggle("workspaceIncludeIndependent",true,true) }
        { id="workspace-launch-missing"; page=LayoutSettings; text={caption=Strings.Workspaces.launchMissing; description=Strings.Workspaces.launchMissingDescription; keywords=Strings.Pages.workspaces}; binding=Toggle("workspaceLaunchMissing",true,true) }
        { id="show-tag-dots"; page=GeneralSettings; text=Strings.Tags.dots; binding=Toggle("showTagDots",true,true) }
        { id="focus-background"; page=GeneralSettings; text=Strings.Tags.background; binding=Choice("focusBackground",["Mask";"Minimize"],"Mask") }
        { id="focusMaskOpacity"; page=GeneralSettings; text=Strings.Tags.maskOpacity; binding=Number(maskOpacityRange) }
        { id="group-editor-previews"; page=GeneralSettings; text=Strings.GroupEditor.previewSetting; binding=Toggle("groupEditorPreviews",false,false) }
        { id="tab-color-mode"; page=AppearanceSettings; text=Strings.Settings.tabColorMode; binding=Choice("tabColorMode",["Off";"ByWindow";"ByApp"],"Off") }
        { id="tab-color-style"; page=AppearanceSettings; text=Strings.Settings.tabColorStyle; binding=Choice("tabColorStyle",["Fill";"Stripe"],"Fill") }
        // Kept in the appearance, not under a key of its own: the palette lists the presets itself.
        { id="palette-preset"; page=AppearanceSettings; text=Strings.Settings.tabColorPreset; binding=Navigation }
        { id="theme"; page=AppearanceSettings; text=Strings.Settings.theme; binding=Choice("tabThemeMode",["system";"light";"dark"],"system") }
        { id="language"; page=GeneralSettings; text=Strings.Settings.language; binding=Choice("language",Localization.preferences,"system") }
        { id="launch-at-sign-in"; page=GeneralSettings; text=Strings.Settings.launchAtSignIn; binding=Toggle("runAtStartup",true,false) }
        { id="restore-session"; page=GeneralSettings; text=Strings.Settings.restoreSession; binding=Choice("sessionRestore",["Off";"Windows";"Apps"],"Off") }
        { id="enable-tabs-for-new-apps"; page=ProgramSettings; text=Strings.Settings.enableTabsByDefault; binding=Toggle("enableTabbingByDefault",true,false) }
        { id="dim-inactive-groups"; page=GeneralSettings; text=Strings.Settings.dimInactiveGroups; binding=Toggle("hideInactiveTabs",true,false) }
        { id="tab-alignment"; page=GeneralSettings; text=Strings.Settings.tabAlignment; binding=Choice("alignment",["Left";"Center";"Right"],"Center") }
        { id="tab-position"; page=GeneralSettings; text=Strings.Settings.tabPosition; binding=Choice("tabPosition",["Horizontal";"Bottom";"Left";"Right"],"Horizontal") }
        { id="tabColumnWidth"; page=AppearanceSettings; text=Strings.Settings.tabColumnWidth; binding=Number(columnWidthRange) }
        // "Maximized" also covers windows whose tabs sit inside them (top snaps); the stored value keeps its original name.
        { id="auto-hide-tabs"; page=GeneralSettings; text=Strings.Settings.autoHide; binding=Choice("autoHideMode",["Never";"Maximized";"Always"],"Maximized") }
        { id="auto-hide-style"; page=GeneralSettings; text=Strings.Settings.autoHideStyle; binding=Choice("autoHideStyle",["Strip";"Full"],"Strip") }
        { id="hide-single-tab"; page=GeneralSettings; text=Strings.Settings.hideSingleTab; binding=Choice("singleTabMode",["Follow";"Strip";"Full"],"Follow") }
        // Always by default: a first-time user groups and splits by dragging a title bar with nothing changed.
        { id="title-bar-drop"; page=GeneralSettings; text=Strings.Settings.titleBarDrop; binding=Choice("titleBarDrop",["Always";"Shift";"Ctrl";"Off"],"Off") }
        { id="keep-inactive-off-screen"; page=GeneralSettings; text=Strings.Settings.inactiveOffScreen; binding=Toggle("keepInactiveOffScreen",false,false) }
        { id="show-tabs-on-switch"; page=GeneralSettings; text=Strings.Settings.showTabsOnSwitch; binding=Toggle("showTabsOnSwitch",true,true) }
        { id="combine-taskbar-icons"; page=GeneralSettings; text=Strings.Settings.combineTaskbarIcons; binding=Toggle("combineIconsInTaskbar",false,true) }
        { id="use-windowtabs-for-alt-tab"; page=GeneralSettings; text=Strings.Settings.replaceAltTab; binding=Toggle("replaceAltTab",false,false) }
        { id="group-windows-in-the-switcher"; page=GeneralSettings; text=Strings.Settings.groupWindowsInSwitcher; binding=Toggle("groupWindowsInSwitcher",false,false) }
        { id="switcher-shortcuts"; page=GeneralSettings; text=Strings.Settings.switcherShortcuts; binding=Toggle("switcherShortcuts",true,true) }
        { id="switcher-style"; page=GeneralSettings; text=Strings.Settings.switcherStyle; binding=Choice("switcherStyle",["Icons";"List";"Wheel";"Magic"],"Icons") }
        { id="wheel-tab-layout"; page=GeneralSettings; text=Strings.Settings.wheelTabLayout; binding=Choice("wheelTabLayout",["Arc";"Cards"],"Arc") }
        { id="translucent-wheel"; page=GeneralSettings; text=Strings.Settings.translucentWheel; binding=Toggle("translucentWheel",false,false) }
        { id="pause-in-full-screen"; page=HotKeySettings; text=Strings.Settings.pauseInFullScreen; binding=Toggle("pauseInFullScreen",false,false) }
        { id="next-tab"; page=HotKeySettings; text=Strings.Settings.nextTab; binding=Shortcut("nextTab",3623) }
        { id="previous-tab"; page=HotKeySettings; text=Strings.Settings.previousTab; binding=Shortcut("prevTab",3621) }
        // Unbound, as the split view keys are: the key is picked in the palette.
        { id="last-used-tab"; page=HotKeySettings; text=Strings.Settings.lastUsedTab; binding=Shortcut("lastUsedTab",0) }
        { id="search-tabs"; page=HotKeySettings; text=Strings.Settings.searchTabs; binding=Shortcut("searchTabs",1620) }
        // Ctrl+Alt+G, beside Switch windows' Ctrl+Alt+T and Command palette's Ctrl+Alt+P.
        { id="switch-groups"; page=HotKeySettings; text=Strings.Settings.switchGroups; binding=Shortcut("switchGroups",1607) }
        // Ctrl+Alt+P, beside the window search's Ctrl+Alt+T.
        { id="command-palette"; page=HotKeySettings; text=Strings.Settings.commandPalette; binding=Shortcut("commandPalette",1616) }
        yield! focusShortcuts
        // Keys inside the palette and the window search, never registered for the whole desktop.
        { id="list-next"; page=HotKeySettings; text=Strings.Settings.listNext; binding=Shortcut("listNext",0) }
        { id="list-previous"; page=HotKeySettings; text=Strings.Settings.listPrevious; binding=Shortcut("listPrevious",0) }
        { id="new-tab"; page=HotKeySettings; text=Strings.Settings.newTab; binding=Shortcut("newTab",1614) }
        // Ctrl+Alt+W beside New tab's Ctrl+Alt+N; Ctrl+W alone belongs to the apps.
        { id="close-tab"; page=HotKeySettings; text=Strings.Settings.closeTab; binding=Shortcut("closeTab",1623) }
        // Split view keys ship unbound: nothing global is taken until the user picks a key.
        { id="split-next"; page=HotKeySettings; text=Strings.Commands.splitWithNext; binding=Shortcut("splitWithNext",0) }
        { id="split-pick-right"; page=HotKeySettings; text=Strings.Settings.splitPickRight; binding=Shortcut("splitPickRight",0) }
        { id="split-pick-below"; page=HotKeySettings; text=Strings.Settings.splitPickBelow; binding=Shortcut("splitPickBelow",0) }
        { id="split-pick-left"; page=HotKeySettings; text=Strings.Settings.splitPickLeft; binding=Shortcut("splitPickLeft",0) }
        { id="split-pick-above"; page=HotKeySettings; text=Strings.Settings.splitPickAbove; binding=Shortcut("splitPickAbove",0) }
        { id="split-focus-left"; page=HotKeySettings; text=Strings.Settings.splitFocusLeft; binding=Shortcut("splitFocusLeft",0) }
        { id="split-focus-right"; page=HotKeySettings; text=Strings.Settings.splitFocusRight; binding=Shortcut("splitFocusRight",0) }
        { id="split-focus-up"; page=HotKeySettings; text=Strings.Settings.splitFocusUp; binding=Shortcut("splitFocusUp",0) }
        { id="split-focus-down"; page=HotKeySettings; text=Strings.Settings.splitFocusDown; binding=Shortcut("splitFocusDown",0) }
        { id="split-focus-other"; page=HotKeySettings; text=Strings.Commands.splitFocusOther; binding=Shortcut("splitFocusOther",0) }
        { id="split-swap"; page=HotKeySettings; text=Strings.Commands.splitSwap; binding=Shortcut("splitSwap",0) }
        { id="split-equalize"; page=HotKeySettings; text=Strings.Commands.splitEqualize; binding=Shortcut("splitEqualize",0) }
        { id="split-turn"; page=HotKeySettings; text=Strings.Commands.splitTurn; binding=Shortcut("splitTurn",0) }
        { id="split-close-pane"; page=HotKeySettings; text=Strings.Commands.splitClosePane; binding=Shortcut("splitClosePane",0) }
        { id="split-end"; page=HotKeySettings; text=Strings.Commands.splitEnd; binding=Shortcut("splitEnd",0) }
        { id="edit-groups"; page=HotKeySettings; text=Strings.Settings.editGroups; binding=Shortcut("editGroups",0) }
        // Unbound too, for the same reason.
        { id="save-workspace"; page=HotKeySettings; text=Strings.Settings.saveWorkspace; binding=Shortcut("saveWorkspace",0) }
        { id="restore-workspace"; page=HotKeySettings; text=Strings.Settings.restoreWorkspace; binding=Shortcut("restoreWorkspace",0) }
        { id="switch-tabs-by-number"; page=HotKeySettings; text=Strings.Settings.switchTabsByNumber; binding=Toggle("enableCtrlNumberHotKey",true,true) }
        { id="number-shortcut"; page=HotKeySettings; text=Strings.Settings.numberShortcut; binding=Choice("numberHotKeyModifier",["Ctrl";"Alt"],"Ctrl") }
        { id="enable-number-leader"; page=HotKeySettings; text=Strings.Settings.enableNumberLeader; binding=Toggle("enableNumberLeader",false,false) }
        { id="number-leader"; page=HotKeySettings; text=Strings.Settings.numberLeader; binding=Shortcut("numberLeader",1094) }
        { id="leader-keys"; page=HotKeySettings; text=Strings.Settings.leaderKeys; binding=Text("numberLeaderKeys","123456789") }
        { id="activate-on-hover"; page=HotKeySettings; text=Strings.Settings.activateOnHover; binding=Toggle("enableHoverActivate",false,false) }
        { id="tab-hover-preview"; page=HotKeySettings; text=Strings.Settings.tabHoverPreview; binding=Toggle("tabHoverPreview",false,false) }
        { id="shift-scroll"; page=HotKeySettings; text=Strings.Settings.shiftScroll; binding=Toggle("enableShiftScroll",true,true) }
        { id="ctrl-scroll"; page=HotKeySettings; text=Strings.Settings.ctrlScroll; binding=Toggle("enableCtrlScroll",true,true) }
        { id="middle-click-close"; page=HotKeySettings; text=Strings.Settings.middleClickClose; binding=Toggle("enableMiddleClickClose",true,true) }
        // Off until asked for: on, every right-drag over any app is taken for a gesture.
        { id="mouse-gestures"; page=MouseGestureSettings; text=Strings.Settings.mouseGestures; binding=Toggle("enableMouseGestures",false,false) }
        { id="gesture-hint"; page=MouseGestureSettings; text=Strings.Settings.gestureHint; binding=Toggle("showGestureHint",true,true) }
        { id="gesture-trail"; page=MouseGestureSettings; text=Strings.Settings.gestureTrail; binding=Toggle("showGestureTrail",true,true) }
        { id="freehandSimilarity"; page=MouseGestureSettings; text=Strings.Settings.freehandSimilarity; binding=Number(freehandSimilarityRange) }
        { id="hotCornerDelay"; page=MouseGestureSettings; text=Strings.Settings.hotCornerDelay; binding=Number(hotCornerDelayRange) }
        { id="tabTextColor"; page=AppearanceSettings; text=Strings.Settings.tabTextColor; binding=Colour }
        { id="tabNormalBgColor"; page=AppearanceSettings; text=Strings.Settings.tabNormalBgColor; binding=Colour }
        { id="tabActiveBgColor"; page=AppearanceSettings; text=Strings.Settings.tabActiveBgColor; binding=Colour }
        { id="tabHighlightBgColor"; page=AppearanceSettings; text=Strings.Settings.tabHighlightBgColor; binding=Colour }
        { id="tabFlashBgColor"; page=AppearanceSettings; text=Strings.Settings.tabFlashBgColor; binding=Colour }
        // Kept with the tab sizes in the "tabAppearance" object, not at the top of the file.
        { id="tabStyle"; page=AppearanceSettings; text=Strings.Settings.tabStyle; binding=Choice("tabStyle",TabStyle.names,"joined") }
        { id="active-tab-indicator"; page=AppearanceSettings; text=Strings.Settings.activeTabIndicator; binding=Choice("activeTabIndicator",["Edge";"Bar";"Side";"Outline";"Off"],"Off") }
        { id="tab-text-bold"; page=AppearanceSettings; text=Strings.Settings.tabTextBold; binding=Choice("tabTextWeight",["Never";"Active";"All"],"Active") }
        { id="icons-only"; page=AppearanceSettings; text=Strings.Settings.iconsOnly; binding=Toggle("showIconsOnly",false,false) }
        { id="tab-add-button"; page=AppearanceSettings; text=Strings.Settings.tabAddButton; binding=Choice("tabAddButton",["Never";"Hover";"Always"],"Hover") }
        { id="tab-close-button"; page=AppearanceSettings; text=Strings.Settings.tabCloseButton; binding=Choice("tabCloseButton",["Never";"Active";"ActiveAndHover"],"ActiveAndHover") }
        { id="tab-stacking"; page=AppearanceSettings; text=Strings.Settings.tabStacking; binding=Choice("tabStacking",["Off";"Dropdown";"Accordion"],"Off") }
        { id="tab-bar-mode"; page=AppearanceSettings; text=Strings.Settings.tabBarMode; binding=Choice("tabBarMode",["Standard";"Unified"],"Standard") }
        { id="unified-background"; page=AppearanceSettings; text=Strings.Settings.unifiedBackground; binding=Choice("unifiedBackground",["Theme";"Caption"],"Caption") }
        { id="group-borders"; page=AppearanceSettings; text=Strings.Settings.showGroupBorders; binding=Toggle("showGroupBorders",false,false) }
        { id="group-border-style"; page=AppearanceSettings; text=Strings.Settings.groupBorderStyle; binding=Navigation }
        { id="border-includes-tabs"; page=AppearanceSettings; text=Strings.Settings.borderIncludesTabs; binding=Toggle("borderIncludesTabs",false,false) }
        { id="active-group-border-only"; page=AppearanceSettings; text=Strings.Settings.activeGroupBorderOnly; binding=Toggle("activeGroupBorderOnly",false,false) }
        { id="tabOpacity"; page=AppearanceSettings; text=Strings.Settings.tabOpacity; binding=Number(opacityRange) }
        { id="tabHeight"; page=AppearanceSettings; text=Strings.Settings.tabHeight; binding=Number(12,120) }
        { id="tabMaxWidth"; page=AppearanceSettings; text=Strings.Settings.tabMaxWidth; binding=Number(60,1000) }
        { id="tabOverlap"; page=AppearanceSettings; text=Strings.Settings.tabOverlap; binding=Number(0,100) }
        { id="tabIndentNormal"; page=AppearanceSettings; text=Strings.Settings.tabIndent; binding=Number(0,1000) }
        { id="app-rules"; page=ProgramSettings; text=Strings.Settings.appRules; binding=Navigation }
        { id="workspaces"; page=LayoutSettings; text=Strings.Settings.workspaces; binding=Navigation }
        { id="diagnostics"; page=DiagnosticsSettings; text=Strings.Settings.diagnostics; binding=Navigation }
        // Off until asked for: on, WindowTabs reads itself every five seconds for as long as it runs.
        { id="record-resources"; page=DiagnosticsSettings; text=Strings.Settings.recordResources; binding=Toggle("recordResources",false,false) }
        { id="settings-location"; page=DiagnosticsSettings; text=Strings.Settings.settingsLocation; binding=Navigation }
        { id="settings-backup"; page=DiagnosticsSettings; text=Strings.Settings.settingsBackup; binding=Navigation }
        { id="settings-reset"; page=DiagnosticsSettings; text=Strings.Settings.settingsReset; binding=Navigation }
    ]
    /// The Store owns updates and Windows owns the manifest's startup task.
    let packaged = PackagedApp.IsCurrentProcessPackaged()
    let forInstallation isPackaged =
        if not isPackaged then definitions
        else
            definitions |> List.choose(fun item ->
                match item.id with
                | "launch-at-sign-in" ->
                    Some { item with binding=SystemPage "ms-settings:startupapps" }
                | "automatic-updates" ->
                    Some { item with id="store-updates"; binding=SystemPage "ms-windows-store://downloadsandupdates"
                                     text={item.text with caption=Strings.Updates.title; description=Strings.Updates.store} }
                | "prerelease-updates" -> None
                | _ -> Some item)
    let all = forInstallation packaged
    let find id = all |> List.find(fun item -> item.id=id)
    /// The command palette offers these directly. They have no dedicated settings row.
    let paletteOnly = set ["tabFlashBgColor";"border-includes-tabs";"active-group-border-only"]
    /// Whether the settings window has a row for it: not one the palette alone offers, nor a
    /// shortcut with no key to begin with, which the palette gives like every other command's.
    let inSettingsWindow item =
        item.id<>"automatic-updates" && item.id<>"prerelease-updates" && item.id<>"store-updates" && not (paletteOnly.Contains item.id) && (match item.binding with Shortcut(_,code) -> code<>0 | _ -> true)
    /// The tab sizes, kept in the appearance's geometry: each read and written as the Appearance
    /// page shows it. The gap between tabs is shown positive and stored as a negative overlap.
    let geometryNumbers : (string * (TabGeometry -> int) * (int -> TabGeometry -> TabGeometry)) list = [
        "tabHeight",(fun g -> g.height),(fun v g -> {g with height=v})
        "tabMaxWidth",(fun g -> g.maxWidth),(fun v g -> {g with maxWidth=v})
        "tabOverlap",(fun g -> -g.overlap),(fun v g -> {g with overlap= -v})
        "tabIndentNormal",(fun g -> g.indentNormal),(fun v g -> {g with indentNormal=v}) ]
    /// The tab alignment's names: along the top, or down a side.
    /// Left and right stand the tabs in a column; the other places keep them in a row.
    let tabPositionIsColumn (value:string) = value="Left" || value="Right"
    let tabIconLayouts =
        [ TabIconLayout.CustomMain,Strings.TabMenu.customMain
          TabIconLayout.OriginalMain,Strings.TabMenu.originalMain
          TabIconLayout.CustomOnly,Strings.TabMenu.customOnly ]

    let alignmentLabels vertical =
        if vertical then [Strings.Common.top;Strings.Common.center;Strings.Common.bottom]
        else [Strings.Common.left;Strings.Common.center;Strings.Common.right]
    /// What each value of a Choice setting is called, in the order of its values: the settings
    /// pages and the palette both show these.
    let choiceLabels id =
        match id with
        | "tab-color-mode" -> [Strings.Settings.colorsOff;Strings.Settings.byWindow;Strings.Settings.byApp]
        | "tab-color-style" -> [Strings.Settings.fill;Strings.Settings.stripe]
        | "theme" -> [Strings.Appearance.system;Strings.Appearance.light;Strings.Appearance.dark]
        | "language" ->
            Strings.SettingsWindow.followWindows ::
                [for _,name,_ in Localization.languages -> Localization.literal name]
        | "restore-session" -> [Strings.General.sessionOff;Strings.General.sessionWindows;Strings.General.sessionApps]
        | "tab-alignment" -> alignmentLabels false
        | "tab-position" -> [Strings.TabMenu.top;Strings.TabMenu.bottom;Strings.Common.left;Strings.Common.right]
        | "auto-hide-tabs" -> [Strings.Common.never;Strings.Common.whenMaximized;Strings.Common.always]
        | "focus-background" -> [Strings.Tags.mask;Strings.Tags.minimizeOnFocus]
        | "auto-hide-style" -> [Strings.Settings.keepStrip;Strings.Settings.hideFully]
        | "hide-single-tab" -> [Strings.Settings.followAutoHide;Strings.Settings.keepStrip;Strings.Settings.hideFully]
        | "title-bar-drop" -> [Strings.Common.always;Strings.TitleBarDrop.holdShift;Strings.TitleBarDrop.holdCtrl;Strings.TitleBarDrop.off]
        | "switcher-style" -> [Strings.Appearance.switcherHorizontal;Strings.Appearance.switcherVertical;Strings.Appearance.switcherWheel;Strings.Appearance.switcherMagic]
        | "wheel-tab-layout" -> [Strings.Appearance.wheelArc;Strings.Appearance.wheelCards]
        | "number-shortcut" -> [Strings.Settings.numberShortcutCtrl;Strings.Settings.numberShortcutAlt]
        | "tabStyle" -> List.ofArray Strings.Appearance.tabStyles
        | "active-tab-indicator" -> Strings.Settings.indicatorStyles
        | "tab-text-bold" -> [Strings.Common.never;Strings.Settings.closeOnActive;Strings.Settings.boldAllTabs]
        | "tab-add-button" -> [Strings.Common.never;Strings.Settings.addButtonHover;Strings.Common.always]
        | "tab-stacking" -> [Strings.Settings.colorsOff;Strings.Settings.stackDropdown;Strings.Settings.stackAccordion]
        | "tab-bar-mode" -> [Strings.Settings.standardBar;Strings.Settings.unifiedBar]
        | "unified-background" -> [Strings.Settings.unifiedTheme;Strings.Settings.unifiedCaption]
        | "tab-close-button" -> [Strings.Common.never;Strings.Settings.closeOnActive;Strings.Settings.closeOnActiveAndHover]
        | other -> invalidArg "id" (sprintf "No labels for the choice %s" other)
    /// Shown from an (i) button beside the caption.
    let help id =
        if id="tabHeight" then Some Strings.Settings.tabHeightHint
        elif id="tabColumnWidth" then Some Strings.Settings.tabColumnWidthHint
        elif List.contains id ["tab-position";"icons-only";"group-borders";"auto-hide-tabs";"tab-alignment";
                               "keep-inactive-off-screen";"combine-taskbar-icons"] then Some Strings.General.tabMenuHint
        // A tab's own color, picked from its menu, comes before the automatic one.
        elif id="tab-color-mode" then Some Strings.Settings.tabColorMenuHint
        elif id="switch-tabs-by-number" then Some Strings.Settings.numberShortcutMenuHint
        // Said once, on the first of the tab commands' keys, for all of them.
        elif id="next-tab" then Some Strings.Settings.tabShortcutsHint
        else None
    /// A setting shown only while the one it depends on makes it meaningful.
    let parent id =
        match id with
        | "unified-background" -> Some "tab-bar-mode"
        | "number-leader" | "leader-keys" -> Some "enable-number-leader"
        | "auto-hide-style" | "show-tabs-on-switch" -> Some "auto-hide-tabs"
        | "wheel-tab-layout" | "translucent-wheel" -> Some "switcher-style"
        | "switcher-style" | "group-windows-in-the-switcher" | "switcher-shortcuts" -> Some "use-windowtabs-for-alt-tab"
        | "focusMaskOpacity" -> Some "focus-background"
        | "freehandSimilarity" | "hotCornerDelay" -> Some "add-gesture"
        | _ -> None
    let toggleKey id = match (find id).binding with Toggle(key,_,_) -> key | _ -> invalidArg "id" "Not a toggle"
    /// Every toggle's value on a fresh install. A reset writes these: a missing toggle in an
    /// existing settings file would take its existing-user default instead.
    let freshToggles =
        definitions |> List.choose(fun item -> match item.binding with Toggle(key,fresh,_) -> Some(key,fresh) | _ -> None)
    /// Settings that are the user's own records rather than preferences: a reset keeps them
    /// unless asked to clear them.
    let appRulePathKeys = ["includedPaths";"excludedPaths";"autoGroupingPaths"]
    let appGroupingMatchTypes = [-1]
    let appGroupingMatchDefault = -1
    let appRuleKeys = appRulePathKeys @ ["disabledNumberShortcutPaths";"enabledNumberShortcutPaths";"disabledShortcutPaths";"appTabColors";"tabTitleColors";"appTabPositions";"appGroupingRules";"appGroupingTargets";"mouseGestures";"mouseTriggers";"globalGestureOrder";"customCommands";"windowTags";"windowTagBindings"]
    let workspaceKeys = ["workspaces";"workspaceSchemaVersion";"workspaceRecovery";"session";"groupTemplates"]
    /// The settings a reset leaves: fresh-install toggles, the version (so the next start does
    /// not take the reset for an upgrade) and, unless cleared, app rules and saved workspaces.
    let resetRoot (current:JObject) clearAppRules clearWorkspaces =
        let fresh = JObject()
        let keep key = if not (isNull current.[key]) then fresh.[key] <- current.[key].DeepClone()
        keep "version"
        for key,value in freshToggles do fresh.[key] <- JValue(value)
        if not clearAppRules then List.iter keep appRuleKeys
        if not clearWorkspaces then List.iter keep workspaceKeys
        fresh
    let toggleDefault key existing =
        definitions |> List.pick(fun item -> match item.binding with Toggle(k,fresh,old) when k=key -> Some(if existing then old else fresh) | _ -> None)
    /// Option shortcuts are unbound by default. Lookups span every fixed choice.
    let private shortcutDefaults =
        all |> List.choose(fun item -> match item.binding with Shortcut(key,code) -> Some(key,code) | _ -> None) |> Map.ofList
    let shortcutDefault key = Map.tryFind key shortcutDefaults |> Option.defaultValue 0
    let textDefault key =
        all |> List.pick(fun item -> match item.binding with Text(k,value) when k=key -> Some value | _ -> None)

    let choiceDefault key =
        all |> List.pick(fun item -> match item.binding with Choice(k,_,value) when k=key -> Some value | _ -> None)
    let range id = match (find id).binding with Number(low,high) -> low,high | _ -> invalidArg "id" "Not a numeric setting"
    let normalizeNumber id value =
        let low,high = range id
        max low (min high value)
    let normalizeChoice key value =
        let value = if key="activeTabIndicator" && value="Dot" then "Side" else value
        all |> List.pick(fun item ->
            match item.binding with
            | Choice(k,values,fallback) when k=key -> Some(if List.contains value values then value else fallback)
            | _ -> None)
    let title id = tr (find id).text.caption
    /// Search and highlighting share case-insensitive substring matching.
    let private terms query = (SearchText.fold query).Split([|' ';'\t'|],StringSplitOptions.RemoveEmptyEntries)
    let matchRanges (query:string) (original:string) =
        let text = SearchText.fold original
        terms query
        |> Array.collect(fun term ->
            [| for index in 0 .. text.Length-term.Length do
                if String.Compare(text,index,term,0,term.Length,StringComparison.CurrentCultureIgnoreCase)=0 then
                    let range = index,term.Length
                    yield if text.Length=original.Length then range else SearchText.originalRange original range |])
        |> Array.distinct
        |> Array.sortBy fst
    let searchContext item =
        if item.id="language" then Strings.SettingsWindow.sidebar else Strings.Pages.title item.page
    /// The settings file key, so a setting can also be found by the name users see in settings.json.
    let storageKey item =
        match item.binding with
        | Toggle(key,_,_) | Choice(key,_,_) | Shortcut(key,_) | Text(key,_) -> key
        | Number _ -> item.id
        | _ -> ""
    /// Filtering checks every language. Collect highlight ranges only when drawing the result.
    let private containsFolded (term:string) (text:string) =
        let rec find index =
            index <= text.Length-term.Length &&
                (String.Compare(text,index,term,0,term.Length,StringComparison.CurrentCultureIgnoreCase)=0 || find (index+1))
        term.Length>0 && find 0
    let private contains term text = containsFolded term (SearchText.fold text)

    /// The weakest term determines the rank. A missing term excludes the setting.
    let private ranker item =
        let prepare texts =
            texts |> List.filter ((<>) "") |> List.map SearchText.fold |> List.distinct |> List.toArray
        let captions = prepare (Localization.all item.text.caption)
        let other = prepare (storageKey item :: (Localization.all item.text.keywords @ Localization.all (searchContext item)))
        let descriptions = prepare (Localization.all item.text.description)
        fun (words:string[]) ->
            let shown = SearchText.fold (tr item.text.caption)
            let rec rank index best =
                if index=words.Length then best
                else
                    let has = containsFolded words.[index]
                    if has shown then rank (index+1) best
                    elif Array.exists has captions then rank (index+1) (min best 2)
                    elif Array.exists has other then rank (index+1) (min best 1)
                    elif Array.exists has descriptions then rank (index+1) 0
                    else -1
            rank 0 3

    let matches query item = ranker item (terms query) >= 0
    let searchRank query item = max 0 (ranker item (terms query))

    /// Load all languages only on the first search and reuse them for the life of this window.
    let createSearch entries =
        let index = lazy (entries |> List.map(fun item -> item,ranker item))
        fun query ->
            let words = terms query
            index.Value
            |> List.choose(fun (item,rank) ->
                let score = rank words
                if score<0 then None else Some(score,item))
            |> List.sortByDescending fst
            |> List.map snd
            |> Array.ofList
    /// A description around its first match of the term, whole when short, ellipses marking cuts.
    let private snippet (term:string) (text:string) =
        match matchRanges term text |> Array.tryHead with
        | None -> None
        // Most descriptions are a short sentence: shown whole, they read better than a piece.
        | Some _ when text.Length<=72 -> Some text
        | Some(index,length) ->
            let before,after = 24,44
            // Up to before characters ahead of the match, from the start of a word.
            let start = if index<=before then 0 else (match text.IndexOf(' ',index-before,before) with -1 -> index-before | space -> space+1)
            let stop = min text.Length (index+length+after)
            let stop = if stop=text.Length then stop else (match text.IndexOf(' ',stop) with space when space>0 && space-stop<12 -> space | _ -> stop)
            Some((if start>0 then "…" else "")+text.Substring(start,stop-start).Trim()+(if stop<text.Length then "…" else ""))
    /// Why a result matched, for each term its caption and page name do not show: the keywords
    /// holding it (just those words; the list is long), the caption in another language or the
    /// settings-file key, else the part of the description around it.
    let evidence (query:string) (text:SettingText) (context:string) (extra:string list) =
        let shown = tr text.caption+" "+context
        let keywords = tr text.keywords :: Localization.all text.keywords |> List.collect(fun line -> line.Split(' ') |> List.ofArray)
        let texts = keywords @ ([text.caption;text.keywords] |> List.collect Localization.all) @ extra |> List.filter((<>) "")
        let descriptions = tr text.description :: Localization.all text.description
        terms query
        |> Array.filter(fun term -> not (contains term shown))
        |> Array.choose(fun term ->
            match texts |> List.tryFind (contains term) with
            | Some text -> Some text
            | None -> descriptions |> List.tryPick (snippet term))
        |> Array.distinct
        |> List.ofArray
    let searchEvidence (query:string) item =
        evidence query item.text (tr (searchContext item)) (Localization.all (searchContext item) @ [storageKey item])
