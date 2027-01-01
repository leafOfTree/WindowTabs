namespace Bemo
open System
open System.Windows.Forms
open Bemo.Json

/// A group across apps. `color` is a tab colour as `Theme.formatTabColor` writes it, or empty:
/// every tab in the group takes it unless the tab was given a colour of its own.
type AppGroupingTarget = { id:string; name:string; color:string }

/// What a grouping rule looks at beside the app: nothing, so the app's every window; or a window's
/// title, its class name, or the command line its process was started with, for apps that run
/// under a shared host such as pythonw.exe or java.exe.
type RuleField =
    | AppOnly
    | WindowTitle
    | TabTitle
    | WindowClass
    | CommandLine

/// A colour kept for the windows of an app that have a title (`TitleColors`).
[<RequireQualifiedAccess>]
type TabTitleColor = { processPath: string; title: string; matchType: int; color: string }

type AppGroupingRule = {
    id: string
    enabled: bool
    processPath: string
    /// The pattern a window's `field` is matched against; empty for the app's every window.
    title: string
    /// Additional patterns for the same field and match method. Any one can match.
    alternatives: string list
    /// How `title` is matched (`WindowTitleMatcher` kinds); -1 for the app's every window.
    matchType: int
    field: RuleField
    groupId: string
    groupName: string
}

type SettingsRec = {
    includedPaths: Set2<string>
    excludedPaths: Set2<string>
    autoGroupingPaths : Set2<string>
    appGroupingRules: AppGroupingRule list
    appGroupingTargets: AppGroupingTarget list
    version: string
    appearance: AppearancePreferences
    runAtStartup: bool
    hideInactiveTabs: bool
    keepInactiveOffScreen: bool
    /// Tabs without titles, in every group until a group's tab menu chooses otherwise.
    showIconsOnly: bool
    tabStacking: string
    tabBarMode: string
    unifiedBackground: string
    showGroupBorders: bool
    groupBorderStyle: GroupBorderStyle
    enableTabbingByDefault: bool
    replaceAltTab: bool
    switcherShortcuts: bool
    translucentWheel: bool
    groupWindowsInSwitcher: bool
    enableCtrlNumberHotKey: bool
    enableNumberLeader: bool
    appTabColors: Map<string,string>
    /// Colours kept by window title (`TitleColors`).
    tabTitleColors: TabTitleColor list
    /// Where each app's tabs were dragged to along their row (`AppTabPositions`).
    appTabPositions: Map<string,float>
    tabColorMode: string
    tabColorStyle: string
    numberLeaderKeys: string
    numberHotKeyModifier: string
    disabledNumberShortcutPaths: Set2<string>
    enabledNumberShortcutPaths: Set2<string>
    /// Apps that keep their tab keys (`ShortcutRules`).
    disabledShortcutPaths: Set2<string>
    /// Holding the right button and drawing a stroke runs what the stroke is bound to.
    enableMouseGestures: bool
    /// A small note by the pointer while drawing says what the stroke will do.
    showGestureHint: bool
    /// Draws the stroke line on screen while drawing a gesture.
    showGestureTrail: bool
    mouseGestures: MouseGestureTable
    freehandSimilarity: int
    /// Dwell delay in milliseconds before a hot corner fires.
    hotCornerDelay: int
    mouseTriggers: MouseTriggerTable
    globalGestureOrder: string list
    combineIconsInTaskbar: bool
    enableHoverActivate: bool
    /// Which tab titles are bold: "Never", "Active" or "All".
    tabTextWeight: string
    /// Where tabs show a close button: "ActiveAndHover", "Active" or "Never".
    tabAddButton: string
    activeTabIndicator: string
    tabCloseButton: string
    /// Percent the tabs are solid while the pointer is elsewhere.
    tabOpacity: int
    /// "Never", "Maximized" or "Always".
    autoHideMode: string
    autoHideStyle: string
    singleTabMode: string
    /// A window dragged by its title bar onto tabs joins them, or splits at an edge: "Always",
    /// only while "Shift" or "Ctrl" is held, or "Off".
    titleBarDrop: string
    /// Off, Windows (groups, positions and splits among the windows open) or Apps (their apps started too).
    sessionRestore: string
    /// Expand auto-hidden tabs for a moment after switching tabs.
    showTabsOnSwitch: bool
    enableShiftScroll: bool
    /// Ctrl + scroll over the tabs moves the current tab.
    enableCtrlScroll: bool
    enableMiddleClickClose: bool
    /// A picture of a tab's window while the pointer rests on the tab.
    tabHoverPreview: bool
    showTagDots: bool
    focusBackground: string
    focusMaskOpacity: int
    groupEditorPreviews: bool
    workspaceIncludeIndependent: bool
    workspaceLaunchMissing: bool
    /// While a full-screen app is in front, shortcuts let go of their keys and notices wait.
    pauseInFullScreen: bool
    /// The Support page's charts: a reading every five seconds in the background, kept in memory.
    automaticUpdates: bool
    prereleaseUpdates: bool
    ignoredReleaseTag: string
    recordResources: bool
    /// "Icons" (large icons in a row) or "List" (window titles in a column).
    switcherStyle: string
    wheelTabLayout: string
    tabSearchScope: string
    alignment: string
    tabPosition: string
    tabColumnWidth: int
    /// "system" or a code from Localization.languages, such as "en", "zh", "ja", "ar" or "ko".
    language: string
    }

type ISettings =
    abstract member setValue: (string * obj) -> unit
    abstract member getValue: string -> obj
    abstract member notifyValue: string -> (obj -> unit) -> IDisposable
    abstract member saveGestureActions: MouseGestureTable * MouseTriggerTable * string list -> unit
    abstract member appearance: AppearancePreferences
    abstract member updateAppearance: (AppearancePreferences -> AppearancePreferences) -> unit
    abstract member root : JObject with get,set
    /// The settings file in use: next to WindowTabs.exe for a portable copy, else in AppData.
    abstract member path : string
    /// The user's shortcut for a program hotkey (hotkey-control encoding; 0 = none), if changed.
    abstract member hotKey: string -> int option
    abstract member setHotKey: string -> int -> unit

type IFilterService =
    abstract member isAppWindow : IntPtr -> bool
    abstract member isAppWindowStyle : IntPtr -> bool
    abstract member isTabbableWindow : IntPtr -> bool
    abstract member isTabbingEnabledForAllProcessesByDefault : bool with get, set
    abstract member setIsTabbingEnabledForProcess : string -> bool -> unit
    abstract member setIsTabbingEnabledForProcesses : string list -> bool -> unit
    abstract member getIsTabbingEnabledForProcess : string -> bool

type SettingsViewType =
    | GeneralSettings
    | ProgramSettings
    | AppearanceSettings
    | DiagnosticsSettings
    | LayoutSettings
    | HotKeySettings
    | MouseGestureSettings

type ISettingsView =
    abstract key : SettingsViewType
    abstract title : string
    abstract control : Control

type IPropEditor =
    abstract member value : obj with get,set
    abstract member control : Control
    abstract member changed : IEvent<unit>

type IManagerView =
    abstract member show : unit -> unit
    abstract member show : SettingsViewType -> unit
    /// Opens the window on the page of a setting, scrolled to it, as choosing it in the search does.
    abstract member showSetting : string -> unit
    abstract member editGestureAction : string -> GestureAction option -> (GestureAction option -> unit) -> unit

/// What has a shortcut key already: its name, its settings key for a command or a key of the
/// lists, and how to take the key from it, and give it back when the key cannot be taken.
type ShortcutHolder = { name:string; key:string; release:unit -> unit; restore:unit -> unit }

/// Which rows the palette lists: the active group's tabs, every window, every group, or one of its pages.
type PaletteScope =
    | GroupTabs
    | AllTabs
    /// Open window groups, to switch to or bind a shortcut to.
    | GroupScope
    /// The commands and the settings, as one list.
    | ActionScope

type AutoGroupingState =
    { selected:bool; editable:bool }
    member state.effective = state.selected && state.editable

type TabMenuState = { newTabKey:int; splitNextKey:int; renameTabKey:int; closeTabKey:int; tabsEnabled:bool; autoGroup:AutoGroupingState }

[<RequireQualifiedAccess>]
type GroupRestoreStatus = Remembered | SharedTitle | PreviouslyShared | Temporary | Unidentified

[<RequireQualifiedAccess>]
type TabIconLayout = CustomMain | OriginalMain | CustomOnly

type IProgram =
    abstract member version : string
    abstract member isFirstRun : bool
    /// Posted to the UI thread; returns before the work runs.
    abstract member refresh : unit -> unit
    /// Regroup the selected apps on the main STA without transient tab-setting changes.
    abstract member regroupApplications : string list -> unit
    /// Posted to the UI thread; returns before the work runs.
    abstract member shutdown : unit -> unit
    abstract member setWindowNameOverride : (IntPtr * Option<string>) -> unit
    abstract member getWindowNameOverride : IntPtr -> Option<string>
    abstract member getTabIconLayout : IntPtr -> TabIconLayout
    abstract member setTabIconLayouts : IntPtr list * TabIconLayout -> unit
    abstract member getTabIcon : IntPtr -> string option
    abstract member setTabIcons : IntPtr list * string option -> unit
    abstract member getTabColorOverride : IntPtr -> TabColorChoice option
    abstract member setTabColorOverrides : (IntPtr * TabColorChoice option) list -> unit
    abstract member getTabColor : IntPtr * IntPtr list -> TabColorChoice option
    /// Every tab's colour in one call, for a group whose tabs changed.
    abstract member getTabColors : IntPtr list * IntPtr list -> TabColorChoice option list
    /// The colour kept for the window's group, which every tab in it takes: a group across apps
    /// or one made by dragging, if it has one.
    abstract member getGroupColor : IntPtr -> TabColorChoice option
    /// Keeps a colour for the window's group, or with None forgets it; nothing for a group
    /// that cannot keep one.
    abstract member setGroupColor : (IntPtr * TabColorChoice option) -> unit
    /// Whether the window's group can keep a colour: a group across apps, or one made by dragging.
    abstract member canKeepGroupColor : IntPtr -> bool
    /// Groups made by dragging tabs, as remembered: each one's id and its windows' programs (the
    /// path last seen running, else the executable name), titles and, for a window that is open,
    /// its handle (zero when closed).
    /// Each group made by hand: its open windows as the strip has them, then the closed ones
    /// it keeps to take back, as (app, title, window or zero when closed, restore status).
    /// With each group, the colour its tabs take, as `Theme.formatTabColor` writes it, or empty.
    abstract member handMadeGroups : unit -> (int * string * (string * string * IntPtr * GroupRestoreStatus) list) list
    /// Forgets a group made by hand and takes its open windows apart, to be grouped as rules say.
    abstract member ungroupHandMade : int -> unit
    /// The picture chosen for the taskbar button of the group a window is in, if any.
    abstract member groupIcon : IntPtr -> string option
    /// Chooses, or with None clears, the picture for the taskbar button of a window's group.
    abstract member setGroupIcon : IntPtr * string option -> unit
    abstract member appWindows : List2<IntPtr>
    abstract member autoGroupingForApp : string -> AutoGroupingState
    abstract member setAutoGroupingEnabled : string -> bool -> unit
    abstract member tabAppearanceInfo : TabAppearanceInfo
    abstract member setHotKey: string -> int -> bool
    abstract member tabMenuState: string -> TabMenuState
    abstract member getHotKey: string -> int
    /// Starts the tab's program again. Posted to the UI thread; returns before the work runs.
    abstract member newTab : IntPtr -> unit
    /// Brings the window to the front, through its group when it has one. Posted to the UI thread.
    abstract member activateWindow : IntPtr -> unit
    abstract member suspendTabMonitoring : unit -> unit
    abstract member resumeTabMonitoring : unit -> unit
    abstract member llMouse : IEvent<int32 * IntPtr>
    /// Windows on this desktop. With a destination strip, offer only windows that can join it.
    abstract member windowCandidates : targetGroup:IntPtr option -> (IntPtr * string * string) list
    /// Opens the palette on a scope, the windows when none is given, or closes it when it is
    /// open on that scope already; open on another, it switches. Posted to the UI thread.
    abstract member switchGroupWindows : IntPtr -> unit
    abstract member toggleSearch : PaletteScope option -> unit
    /// Template actions are posted to the main STA, which owns launch tracking and settings.
    /// A zero handle opens the group picker instead of saving a specific window's group.
    abstract member saveGroupTemplate : IntPtr -> unit
    abstract member openGroupTemplate : string -> unit
    abstract member editGroupTemplate : string -> unit
    /// Saves the windows as a new workspace, as the Save workspace button does. Posted to the UI thread.
    abstract member saveWorkspace : unit -> unit
    /// Brings back the workspace last saved or restored. Posted to the UI thread.
    abstract member restoreWorkspace : unit -> unit
    /// Brings back the workspace of that name. Posted to the UI thread.
    abstract member restoreWorkspaceNamed : string -> unit
    /// Takes a tab out of its group into a group of its own, as dragging it out does.
    abstract member moveTabTargets : IntPtr list -> (string * IntPtr list * (unit -> unit)) list
    abstract member detachTab : IntPtr -> unit
    /// The group editor over the group of the window; open already, it closes.
    abstract member editGroups : IntPtr -> unit
    /// The keys given to windows from the search box.
    abstract member windowShortcuts : unit -> WindowShortcut list
    /// Gives a window its key, or with a code of 0 takes it away; false when another program
    /// holds the key.
    abstract member setWindowShortcut : WindowShortcut -> bool
    /// User-defined programs and commands that can be launched from shortcuts or the palette.
    abstract member customCommands : unit -> CustomCommand list
    /// Adds or updates a custom command and its global shortcut; false when another program holds the key.
    abstract member saveCustomCommand : CustomCommand -> bool
    /// Removes a custom command and unregisters its shortcut.
    abstract member deleteCustomCommand : string -> unit
    /// The keys given to groups from Switch groups.
    abstract member groupShortcuts : unit -> GroupShortcut list
    /// Gives a group its key, or with a code of 0 takes it away; false when another program
    /// holds the key.
    abstract member setGroupShortcut : GroupShortcut -> bool
    /// The window or group shortcut currently holding `code`, if any, releasing only that single key.
    abstract member shortcutHolder : int -> ShortcutHolder option

module TabMenuState =
    let read (program:IProgram) (filter:IFilterService) path =
        {newTabKey=program.getHotKey "newTab"; splitNextKey=program.getHotKey "splitWithNext"
         renameTabKey=program.getHotKey "rename-tab"; closeTabKey=program.getHotKey "closeTab"; tabsEnabled=filter.getIsTabbingEnabledForProcess path
         autoGroup=program.autoGroupingForApp path}

/// Whether a group set to combine its taskbar icons has its one button, and if not, why its
/// windows keep their own: else the setting looked on while nothing was combined.
type TaskbarCombineState =
    | Combined
    | SingleWindow
    /// WindowTabs and a window run with different rights, such as one as administrator.
    | DifferentPermissions
    /// Windows has not told which virtual desktop the windows are on.
    | DesktopUnknown
    /// Windows did not let the group's button move to the windows' virtual desktop.
    | PlacementFailed

/// Each group's state by its strip's handle, written on the group's thread and read from any.
module TaskbarCombineStates =
    let private states = Collections.Concurrent.ConcurrentDictionary<IntPtr,TaskbarCombineState>()
    let set (group:IntPtr) state = states.[group] <- state
    let tryGet (group:IntPtr) = match states.TryGetValue group with | true,state -> Some state | _ -> None
    let private previews = Collections.Concurrent.ConcurrentDictionary<IntPtr,string>()
    let setPreviews group status = previews.[group] <- status
    let tryPreviews group = match previews.TryGetValue group with | true,status -> Some status | _ -> None
    let clearPreviews (group:IntPtr) = previews.TryRemove(group) |> ignore
    let remove (group:IntPtr) =
        clearPreviews group
        states.TryRemove(group) |> ignore
    /// Not combined although the group should be, for a reason the user can act on.
    let isBlocked = function DifferentPermissions | DesktopUnknown | PlacementFailed -> true | Combined | SingleWindow -> false

/// What the tab menu does, asked for from outside the group, such as from the palette or a
/// hotkey; the window is the tab's, where one is needed.
type GroupCommand =
    | ActivateTabAt of index:int
    | RenameTab of IntPtr
    | ResetTabName of IntPtr
    | CloseOtherTabs of IntPtr
    /// Every tab after the window's along the strip: to its right, or below it in a column.
    | CloseTabsAfter of IntPtr
    /// Every tab of the window's program.
    | CloseAppTabs of IntPtr
    | CloseAllTabs
    | AddExistingWindow
    | SortTabs
    /// By that many places along the strip, backwards when negative.
    | MoveTab of IntPtr * int
    /// The first window's tab right after the second's, kept behind the pinned tabs.
    | PlaceTabAfter of IntPtr * IntPtr
    | PlaceNewTabAfter of IntPtr * IntPtr
    /// The strip's order: the windows named, in that order, then any not named in the order
    /// they had; the pinned ones kept first either way.
    | SetTabOrder of IntPtr list
    | SetTabIconLayouts of IntPtr list * TabIconLayout
    | SetActiveTabIcon of string option
    | SetTabIcon of IntPtr * string option
    | SetTabColor of IntPtr * TabColorChoice option
    | SetTabPinned of IntPtr * bool
    | SetStackStyle of IntPtr * StackStyle
    | ToggleStackByApp
    | UseGlobalStacking
    | ToggleIconsOnly
    | ToggleGroupTopmost
    | SetGroupBorderWidth of int
    | SetGroupBorderRadius of int
    | SetGroupBorder of GroupBorderStyle
    | UseGlobalBorder
    | SetGroupBorderColor of TabColorChoice option
    | SetGroupBorderOpacity of int
    | ToggleGroupBorder
    | ToggleBorderTabs
    | ToggleBorderActiveOnly
    | ToggleKeepWindowSizes
    | ToggleInactiveOffScreen
    | UseGlobalInactiveOffScreen
    | SetTabDock of TabDock
    | UseGlobalAutoHide
    | UseGlobalIcons
    | UseGlobalWidth
    | UseGlobalTaskbar
    | SetGroupColumnWidth of int
    | UseGlobalDock
    | UseGlobalAlignment
    | SetTabAlignment of Bemo.TabAlignment
    /// "Never", "Maximized" or "Always", for this group.
    | SetAutoHide of string

type IGroup =
    abstract member hwnd : IntPtr
    /// A tab menu command, run on the group's thread.
    abstract member run : GroupCommand -> unit
    abstract member addWindow: IntPtr * bool -> unit
    abstract member removeWindow: IntPtr -> unit
    abstract member switchWindow: bool * bool -> unit
    /// Back to the tab that was in front before the one there now.
    abstract member switchToLastActive: bool -> unit
    /// Brings one of its windows to the front as clicking its tab does: a split's panes come up
    /// together under a cover, rather than the other pane catching up unpainted.
    abstract member activate: IntPtr -> unit
    /// Split-view commands from outside the group, such as program hotkeys.
    abstract member executeSplit: SplitCommand -> unit
    /// Lists the windows to put on that side of the tab in front, as the tab menu does.
    abstract member pickPane: SplitAxis * Side -> unit
    /// Puts the tab after the one in front beside it, on its right.
    abstract member splitWithNext: unit -> unit
    abstract member windows: List2<IntPtr>
    abstract member destroy: unit -> unit

type IDesktop =
    abstract member isDragging : bool
    abstract member isEmpty : bool
    abstract member createGroup: bool -> IGroup
    abstract member restartGroup: IntPtr * bool option -> unit
    abstract member groups : List2<IGroup>
    abstract member groupExited: IEvent<IGroup>
    abstract member groupRemoved: IEvent<IGroup>
    /// A group's windows, their titles, or whether it was made by hand changed. Main thread.
    abstract member groupChanged: IEvent<IGroup>
    abstract member foregroundGroup: IGroup option
    /// Puts a window, grouped elsewhere or not at all, into the empty pane at the path of the
    /// group whose strip is given.
    abstract member adoptIntoPane: IntPtr * IntPtr * PanePath -> unit
    /// Puts a window, grouped elsewhere or not at all, beside the partner tab of the group whose
    /// strip is given, as the drop says.
    abstract member addExistingWindow: IntPtr * IntPtr -> unit
    abstract member adoptBeside: IntPtr * IntPtr * LayoutDrop * IntPtr -> unit

type IPlugin =
    abstract member init: unit -> unit

/// Global input hooks must not be active while initial discovery waits for group STAs.
type IStartupInputPlugin =
    inherit IPlugin

module StartupPlugins =
    let initialize (plugins:IPlugin list) discover =
        let input,other = plugins |> List.partition(fun plugin -> plugin :? IStartupInputPlugin)
        other |> List.iter(fun plugin -> plugin.init())
        discover()
        input |> List.iter(fun plugin -> plugin.init())
