# Settings and tab appearance architecture

## Data flow

`Settings` → `AppearancePreferences` → `ThemeService` → `ThemePresets.profile` → `Theme.resolveWith` → renderer snapshot

- `AppearanceModel.fs` defines `TabGeometry`, `TabPalette`, `ThemeMode` and `AppearancePreferences`. Palettes cannot contain layout fields.
- `Theme.fs` contains shared defaults and pure resolution functions. It handles system high contrast and gradient readability.
- [The theme framework](theme-framework-design.md) keeps token-based definitions in `TabTheme.fs` and `TabThemeBuiltins.fs`. `ThemeRegistry` lists variants by profile and resolves their stable IDs using cached Windows colours. The settings page and the command palette both use `PaletteEditing`.
- [Tab themes](tab-themes.md) are stored as individual UTF-8 files by `TabThemeLibrary.fs`. `TabThemeGallery` compares built-ins and user files. `TabThemeEditor` holds both variants in a local draft. Each interface mode remembers a theme ID, a variant and fallback colours. The optional `tabLightPresetDark` and `tabDarkPresetDark` flags default to false and true. Both modes can use any available variant and share quick edits to the same variant.
- `tabTextWeight` controls bold tab titles. The system font applies to every theme except the built-in Retro Terminal. Saving settings drops any legacy `tabFont` override.
- `activeTabIndicator` supplies the default style. A variant can set its own indicator, including `Off`. Omitting it uses the default. Theme strokes are independent of this choice.
- `tabColorSources` stores per-field links alongside the fallback palettes, keyed by variant and theme ID. Both `@systemAccent` and `@adaptiveAccent` resolve from the cached Windows palette. The same values can be stored as tab, app, group and border colour choices. A fixed RGB can also override a built-in link even when the current shades match.
- `ThemeService.fs` bridges settings and system preferences. It caches the system theme and owns the change event and system monitoring lifetime. Choosing a gallery row immediately saves the matching or sole variant. Restore uses the previous pair of colour profiles while preserving the current geometry and interface mode.
- `AppearanceJson.fs` is the legacy persistence boundary. The on-disk `tabAppearance`, `tabLightColors`, `tabDarkColors`, `tabThemeMode` and `tabUseCustomColors` names remain compatible. Unknown top-level settings are retained. Invalid individual appearance fields fall back independently.
- `TabAppearanceInfo` is a rendering/compatibility snapshot, not a stored palette. `WindowGroup` uses one scaled snapshot for rendering and placement; geometry changes notify `TabStripDecorator`, palette-only changes do not reposition windows.

## Updating settings

Defaults keep new optional behavior off. New installations retain core tabbing,
startup at sign-in, inactive-group dimming, auto-hide when maximized, Ctrl+Alt+Left/Right
navigation, Ctrl+1–9 and Shift+scroll. Theme/language follow the system and the tab layout
uses the standard joined style. Switching briefly expands auto-hidden tabs, and
Ctrl+Alt+N opens a new tab and Ctrl+Alt+W closes one; middle-clicking a tab closes it.
The Alt+Tab replacement, taskbar icon combining, leader
selection, hover activation and automatic coloring are opt-in. Search defaults to
Ctrl+Alt+T (windows) and Ctrl+Alt+G (groups) to leave common launcher shortcuts available. The configured leader
is Alt+F when enabled.

Stored preferences take priority. Missing optional settings and a full reset use the
minimal defaults from `SettingsCatalog`; explicit legacy auto-hide settings retain
their behavior. App auto-grouping and workspaces start empty and run only when chosen.

App Rules places the new-app default at the top right, the running apps below, and
Groups across apps underneath, as tall as its rows up to six. Each group is one row
with no name (the settings file numbers them by their place, Group 1, Group 2…, closed
up when one is deleted): its apps as chips that wrap onto more lines, a "+" after
them that opens a list of running apps with Browse… last, its Enabled box beside the
delete button, and its chips dimmed while it is off. A cut-off chip says its whole name
on hover. A chip is a menu, with an arrow
after its name: which of the app's windows the group takes, all (`AppOnly`) or those
whose title, command line or window class, in that order, matches a pattern (exact,
starts or ends with, contains or a regular expression, ignoring case), asked for in a small dialog
(`RuleConditionDialog`) that says what the field is, lists the field's values in the
app's windows open now for a click to take, and refuses a pattern it cannot use; and, set apart last,
removing the app. Such a chip has a dashed edge. A rule for some windows comes
before the app's rule for all of them, and leaves the app in the list above with its
own Auto-group; the command line is read from the process (`ProcessCommandLine`) only
for a rule that asks for it, and the rule sees only its arguments past the program
(`CommandLineText.arguments`), as the dialog lists them. Rules saved without a `field`
are for the app's every window.
Empty groups persist in `appGroupingTargets`. Adding an already-mapped
app to another group moves its single mapping instead of creating competing rules.
A chip for some of an app's windows shows its condition under the app's name in small
type, so the group reads at a glance. Groups made by dragging tabs are a panel of
their own under the named groups, shown only while there are any and folded to its
heading, which counts them, until opened (`handMadeGroupsOpen` in the settings file
keeps that); their rows are read only, open windows showing their own icon, closed
ones their app's icon in grey, and one button takes the group apart. The named
groups' list says what goes in it while it is empty.

Application identity is the case-insensitive executable filename, independent of
its installation directory. App Rules and the application picker merge same-name
executables into one entry. Only running apps are listed; a saved rule for an app
that is not running still applies when it runs. Full paths remain in settings to
locate executables and icons, while tabbing, grouping, number-shortcut and
app-colour rules match through `AppIdentity`.

`tabTitleColors` stores a title and colour in `title` and `color`. Exact titles
(`matchType` 0, the default) and **Contains** rules (3) apply across applications.
Both ignore case and any `processPath` saved by older versions. Old entries keep
their order and app metadata on disk. If two have the same condition, the first
wins and removing it reveals the next. Handwritten prefix (1), suffix (2) and
regular expression (4) rules retain their `processPath` scope.

On a renamed tab, both menu actions use the custom name. Matching tries that name first, then the original window
title if no rule matched. For each name, an exact match takes priority. If the first
matching pattern is a **Contains** rule, the longest matching **Contains** text wins.
Equal lengths keep file order. A handwritten pattern that matches first keeps priority.
Unchecking the partial title action removes the longest matching **Contains** rule,
using the same tie-break. Clearing a tab's colour leaves shared patterns in place.
**Manage colors saved by title…** lists the stored rules in file order, including rules
without an open window. The list follows changes to `tabTitleColors` on the main STA.
The editor appends new rules and replaces edited rules in place. It checks for
duplicate conditions ignoring case and rechecks the original rule on save, so
another change cannot silently overwrite it. Deleting a row removes only that entry.

A tab's own colour comes first, then its title's, its group's, its app's and the automatic
one. Each group remembers what its tabs' titles matched, so a changed title asks the main
thread for a colour only when it matches something else.

The default applies to newly discovered applications. Discovery records each valid
app's effective tab choice in `includedPaths` or `excludedPaths`, and changing the
default snapshots currently running apps before applying the new value. Existing
choices survive either direction of a default change and subsequent launches.

An enabled all-windows rule turns tabs on and makes the app's row read-only.
The saved choice in `autoGroupingPaths` stays checked if selected. Disabling,
deleting or narrowing the last all-windows rule restores that choice for windows
outside any remaining rules. Settings, tab menus and commands share the same state.
Editing a rule or explicitly enabling Auto-group regroups existing windows. Both grouping
paths still require compatible virtual desktop membership. Older title-based rows
migrate to application-only mappings, keeping the first row per executable.

The rule editor selects applications from a background scan of running app windows,
showing executable names rather than requiring typed paths. Multiple windows of
the same executable share a choice across different folders. The list shows the
icons the apps' windows show, leaves out the group's own apps, and ends with
Browse… for an app that has not been opened yet.

Use `ISettings.appearance` and `updateAppearance` for all new appearance code. Update multiple fields in one function so persistence and theme notification occur once. Identical updates do not write or notify. Use `Theme.resetLayout` to reset geometry without touching any palette.

String-based appearance `getValue`/`setValue` remain only as compatibility adapters; the settings UI and theme service do not use them. Other legacy settings can migrate incrementally without changing the JSON format.

Every `notifyValue` subscription returns `IDisposable`. The owner must dispose it when the form/group/application exits. `ThemeBinding.watch` handles control lifetime and coalesces queued UI callbacks. Application-list scans use a generation guard so stale work cannot update a disposed page.

## UI responsibilities

- `SettingsCatalog.fs`: stable IDs, localized labels/descriptions and search keywords.
- `SettingsStyle.fs`: palettes and drawing shapes.
- `SettingsControls.fs`: navigation, toggles, theme previews, instant choice popup and scrollbar.
- `SettingsColorSources.fs` shares the linked colour picker across the editor, Appearance, borders, menu popups and the command palette.
- `SettingsPage.fs`: layout, scrolling and revealing search targets.
- `SettingsUi.fs`: row/card construction, shared fonts and applying styles.
- `SettingsBindings.fs`: preference-backed controls.
- `ThemeBinding.fs`: marshals/coalesces theme notifications and releases subscriptions.
- `DesktopManagerForm.fs`: lazy page registration, navigation, search and the native window frame.

Search must not instantiate unopened pages. Page selection reuses controls. Theme changes invalidate the visible shell and mark detached pages for styling on next visit; geometry/palette changes do not restyle the settings shell unnecessarily.

## When settings take effect

No setting exposed by the settings UI requires restarting WindowTabs after the live-update fixes below.
The taskbar default is deliberately scoped to **new groups**, which its description states. Settings a group can override from its tab menu (tab position, auto-hide, taskbar icons) carry an (i) button that says so.
Changing tab position or column width updates existing groups, including
those with a local override for that setting. Changing one preserves the other.
The global alignment changes only directions without a group override.

| Setting | Effect and limitations | Runtime path |
| --- | --- | --- |
| Launch at sign-in | Updates the Windows startup registration immediately; launches on the next Windows sign-in. | `Program.updateRunAtStartup` |
| Use tabs for new apps; per-app tabs | Both on the App rules page, and both refresh current windows immediately. An app turned on or off there is kept in `includedPaths` or `excludedPaths` and keeps that choice when the default changes; the default covers every other app. An app in both lists (from before both were kept) follows the list of the current default, as it used to. The page lists running apps, other than those in a group across apps, rescanning when it is shown or the settings window is activated. | `FilterService` → `Program.refresh`; `ProgramView` |
| Dim inactive groups | Updates existing groups immediately. | `HideTabsOnInactiveGroupPlugin` subscription |
| Auto-hide tabs (Never / When maximized / Always) | Updates existing groups immediately; "maximized" means the window is maximized or its tabs sit inside it for lack of room above (`TabStrip.isShownInside`), which covers top snaps and windows moved against the top edge; a mode chosen in a group's tab menu takes priority. Pointer, drag and menu state still control expansion. Replaces the former `autoHide` and `minimalMode` toggles, which are migrated on load (minimal mode → Always) and dropped on save. | `TabStripDecorator.initAutoHide` subscription |
| Show tabs briefly after switching | Updates existing groups immediately; expands auto-hidden tabs for about a second after a tab switch, in either auto-hide mode. Defaults on, except for legacy minimal mode; an explicitly saved value is preserved. Hidden in the page while auto-hide is Never. | `TabStripDecorator.initAutoHide` subscription |
| Align tabs | Updates both normal and maximized positions in existing groups. A position explicitly chosen in the tab menu stays overridden for that direction. Previously applied only to new groups. | `TabStripDecorator` → `TabStrip.setDefaultAlignment` |
| Position tabs and vertical column width | Apply immediately to open groups and seed new ones. The column defaults to 220 logical pixels and accepts 48–420. At 48 it shows icons only. | `SettingsCatalog` → `TabStripDecorator` subscriptions → `TabStrip` |
| Show icons only | Off by default. Updates existing groups immediately and seeds new tab strips; like the tab position, it replaces a group's menu choice when it changes. A group's choice from its tab menu is part of its tab layout, so it is saved on its windows and in workspaces and goes with a window into the next group it starts. A width from the settings or a layout keeps icons only. Hovering a vertical icon keeps the column narrow and shows the title after a pause. When window previews are enabled, inactive tabs also show a thumbnail. Dragging the column edge out restores titles. Layouts saved before this choice existed show titles. | `SettingsCatalog` → `Settings` → `TabStrip` initialization; `GroupTabLayout` |
| Window behavior | The tab menu and palette save both switches independently. Keeping each window’s size and position parks inactive windows so their edges cannot stick out behind the active window. **Keep inactive windows off-screen** prevents overlapping window shadows in single-pane groups. It defaults to off. Changing it in General updates existing groups and seeds new ones. A group can override it from the tab menu or restore a saved layout until the global setting changes again. Older layouts with an automatic second check restore only the first switch. | `WindowGroup`, `WindowTabLayout`, `WorkspaceData` |
| Combine taskbar icons per group | Global preference applies to new groups. Use an existing group's tab menu to change that group without restarting the app. Taskbar plugin and preview-window lifetime are tied to the group; the existing menu action rebuilds it. Automatically rebuilding every group could discard its local state and interrupt interaction, so this remains explicitly scoped. | `GroupInfo` plugin creation; `Desktop.restartGroup` |
| Notification badges | Follow the group's actual taskbar combination automatically. Only windows without their own explicit AppID participate. Separating buttons restores the borrowed window style and clears only IDs assigned by WindowTabs. | `SuperBarPlugin` |
| Replace Alt+Tab | Updates the switcher immediately. A selected tag or group keeps it enabled temporarily without changing the saved preference. | `Program.updateTaskSwitcher` |
| Alt+Tab scope | The main thread keeps a session-only list of tag IDs and group tokens. The switcher shows their union. Follow Alt+Tab scope links the current focus session until detached. All windows clears the list, as does restarting. | `SwitchTagBar`, `TagMenu`, `WindowTagActions` |
| Group windows in Alt+Tab | Applies on the next opening. A restricted scope shows individual windows even with grouping enabled. | `TaskSwitcher.windows` |
| Fixed palette choices | Alt+Enter on a parent opens its shortcut editor for showing the choices. On a fixed value it binds that value directly. Pressing the same shortcut again returns to the preceding value in this session. A two-value setting switches to the other value even with no history. Picking a value from the list always applies it. Keys use `choice:<parent>:<stored value>` in `hotKeys` and keep the parent scope. Existing commands such as Clear tab color reuse their own key. Dynamic lists, submenus and input prompts have no value shortcut. | `CommandChoice.shortcutKey`, `Commands.choiceCommands`, `TabSearchForm` |
| Tab shortcuts (next/previous tab, switch windows, switch groups, command palette, new tab, close tab) | Registers immediately. A conflict rejects the edit and preserves the working shortcut. Close tab closes the window of the tab in front, and only a tab's. Boxes start at the standard editor width. The three focus shortcuts share space for the longest default chord. A clear button appears on hover or focus. The page lists only the shortcuts with a key to begin with; every other command, the split view's, the workspaces', the tab menu's and the settings', gets its key in the command palette, which shows it beside the command's name, and the settings window's search leaves them out (`SettingsCatalog.inSettingsWindow`). | `Program.setHotKey` → `HotKeyManager` |
| List keys (Move down / Move up the list) | Move the choice in the command palette and the window search, beside the arrows; unbound by default, and set in the palette alone (Enter or Alt+Enter on their rows), not on the Shortcuts page. Kept in the settings and never registered for the whole desktop, so one may also be Tab alone, with or without Shift (`SettingsShortcut.isAcceptableInList`); it is checked before Tab goes round the scopes. A key pressed for a shortcut that another command or a key of the lists has moves to the one it was pressed for, which says where it came from (`Commands.holderOf`); one another program holds is refused as in use. Only Alt+Enter, which sets a shortcut in the palette, is refused for every shortcut; keys Windows uses, such as Alt+F4 or Ctrl+Esc, are the user's to take. Enter alone while recording removes one. | `Commands.listKeys`, `Commands.holderOf`, `TabSearchForm` key handling, `SettingsShortcut.reservedFor` |
| Switch tabs by number (Off / Ctrl + 1–9 / Alt + 1–9) | One choice; enables/disables on existing groups immediately. The plugin is always installed and checks the current setting on key-down; key-up does not activate a tab. Off, an app switched on from the tab menu still uses the last key, shown on a row of its own only then. | `NumericTabHotKeyPlugin`; `HotKeyView` |
| Hover activation; Shift + scroll; middle-click closes a tab | Used on the next matching pointer/wheel event. | `TabStrip.processMouse`; `MouseScrollPlugin`; `TabStripDecorator` |
| Preview a tab's window on hover | Off by default. Read as the pointer rests on a tab behind, whose window then shows under its title in the tip. | `TabStrip.showTitle`; `TabTitleTip` |
| Group taskbar icon | Chosen from the tab menu of a group with combined taskbar icons (an .ico, a picture or a program's icon) and shown on its taskbar button at once, without the other apps' icons beside it. Kept in `groupIcons` by a named group's id, a dragged group's token, or the app of an automatic group. A dragged group's icon is dropped once the group is ungrouped or forgotten. | `Program.setGroupIcon`; `SuperBarPlugin.chosenIcon` |
| Tags and focus | `showTagDots` refreshes existing tabs. `focusBackground` defaults to `Mask` and can switch to `Minimize` during a session. `focusMaskOpacity` defaults to 75 and updates visible masks immediately (10–100%). The Shortcuts page and palette share `focus-mode`, `peek-focus` and `add-to-focus`. An existing assignment wins over a new default. Saved tag definitions and live bindings follow the app-rule reset choice. | `WindowTagActions`, `WindowTags`, `FocusMode` |
| Focus bar location | `focusBarPosition` is saved on drop as the monitor name and two fractions of available travel in ten-thousandths. Missing or invalid coordinates place the bar at the bottom right. If the monitor is absent, the first target’s screen provides the work area. | `FocusPlacement`, `FocusOverlay`, `WindowTagActions` |
| Theme, colors, presets, layout and resets | Updates existing tab strips and settings UI immediately. Color changes affect the current light/dark profile. Centered tabs use the side margin when they fill the row. | `ThemeService.changed` → `WindowGroup`, `ThemeBinding` |
| Language | Recreates the open settings window on the same page and rebuilds tray text; tab menus use the language when opened. | `Program`, `ManagerViewService`, `NotifyIconPlugin` |
| Per-app automatic grouping | Enabling requests regrouping of current windows. Disabling affects future grouping and preserves existing groups; the UI explains this. | `Program.setAutoGroupingEnabled` |
| Settings file | Location shows the file chosen at startup: `WindowTabsSettings.json` next to `WindowTabs.exe` when it or the legacy `WindowTabsSettings.txt` is there (portable), else `%AppData%\WindowTabs`; debug and test runs use the working directory. Until the `.json` file exists, settings are read from `WindowTabsSettings.txt`, which is never written. Import keeps the current file as `WindowTabsSettings.before-import.json`, replaces the in-memory settings and restarts (`--restart` waits for the old instance to exit and write them). | `Settings`, `DiagnosticsView` (Support page), `Bootstrap.main` |
| Remembered groups | `rememberedGroups` in the settings file, outside the settings record and pages, records the windows of each group made by hand (a tab dropped into it, or dragged out to start it; an automatic group of one app that a tab of that app is dropped into stays automatic) by program name and title, kept after Windows closes them to sign out or restart and recorded half a second after such a group's windows, titles or hand-made state change (no polling); a window moved into any other group leaves it, as does one closed at any other time, five seconds on unless Windows has begun to sign out by then (groups unseen for 30 days are dropped). A window seen for the first time joins the group it was in before a WindowTabs restart (a native window property), else the group a window with its program and title was last in, ahead of grouping rules and auto grouping; a title that settles within 10 seconds of opening is matched again. A window is known by its last title only, and a title two windows of a program have at once (every new Neovide shows its install folder) is kept in `sharedTitles` and neither recorded nor matched; groups saved with a trail of older titles are cut back once to their open windows. A group made by hand marks its windows so (a native window property), and stays made by hand when put back together after a restart, though no titles of it were kept. Later regrouping follows rules as usual. App rules lists them under Groups across apps and is told at once when one of their windows closes or opens; Ungroup there forgets the group and takes its open windows apart. | `RememberedGroups`, `Settings.rememberedGroups`, `WindowGroupToken`, `Program.savedPlacement` |
| Workspaces | Two parts: Groups now, with Edit groups… opening the group editor over the desktop as it is; and Saved workspaces, where Save/edit changes stored layouts (Edit, or double-click or Enter on an item) and Restore applies them when invoked. | `WorkspaceModel`, `Program.editGroups` |

New group subscriptions marshal changes onto the group thread and are disposed on group exit.

## Vertical tabs

Choose Left or Right under **Position tabs** for a column. The tab menu
changes just that group. Its position, width and alignment travel with the
open windows across group rebuilds and restarts. Workspaces store these
choices separately. See [remembered layouts](architecture.md#taskbar-recovery-and-remembered-layouts).

`WindowDecorator.sideFit` chooses the monitor with the largest overlap with
the owner. The column sits outside when it fits on that monitor. Otherwise
it overlays the visible edge below a 32-pixel caption inset. Maximized windows
use the work area to exclude invisible borders. The overlay may cover an app
scrollbar. All sizes here are logical pixels.

Rows are at least 32 pixels high. Alignment runs from top to bottom. An
overflowing column scrolls to the selected tab. During a drag, holding a tab
near the top or bottom scrolls one row every 80 ms. Moving away or leaving
the target stops scrolling. Transfers between rows and columns preserve the
relative grab point.

Auto-hide reveals the column from its attached edge. Its collapsed strip is
4 pixels wide and the revealed area allows 16 pixels of pointer tolerance
beyond the outside edge. Revealing an icon column keeps its narrow width.
See [TabInteraction and DpiLayout](testing.md#local-commands) for hover,
resizing, transfer and placement checks.

## Validation

Run `tests/Run-Tests.ps1 -Suites SettingsTheme,TabThemes,SettingsEditors` from PowerShell. The harness uses isolated settings files and off-screen windows. It covers legacy migration, typed round-trips, reset isolation, disposable/coalesced callbacks, geometry calculations, lazy loading, search, themes, choice-menu sizing, and keyboard cancellation/commit. `TabThemes` exercises the gallery, live editor, file operations and changes to the catalogue while the app is running.

`tests/Architecture.fsx` also checks live settings on an existing group thread: both tab positions, per-group overrides, numeric shortcut enable/disable and key filtering, maximized auto-hide collapse/expansion, and cleanup over 100 group lifetimes. `tests/SettingsTheme.fsx` checks the visible and accessible taskbar scope label.

`tests/TabShadow.fsx` covers tab shadow rendering and native window handling. Desktop multi-monitor positioning and live system theme changes should additionally be checked in the running application.

The project retains the existing embedded resource names. Release output is `WtProgram/bin/Release/WindowTabs.exe`. When experimenting with SDK migration, isolate generated NuGet metadata from the legacy project build.
