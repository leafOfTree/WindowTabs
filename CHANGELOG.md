# Changelog

## v2026.12.24-beta.2 — 2026-12-24 (preview)

Changes since v2026.12.24-beta.1.

### Alt+Tab

- Switch windows immediately after choosing a switcher style in the command palette.
- Keep Alt+Tab open when you release another key while holding Alt.
- Keep icons and list rows in place when opening Alt+Q search where space allows.
- Make selected items and search matches easier to read on glass.

## v2026.12.24-beta.1 — 2026-12-24 (preview)

Changes since v2026.12.18-beta.1.

### Tabs and icons

- Stack tabs automatically by app or select tabs from different apps to
  create a stack. Fold it to save space or drag it to move the whole stack.
- Use a website icon or crop an image for a tab or taskbar button.

### Switching windows and shortcuts

- Choose Wheel for Alt+Tab to switch between apps and their windows.
  Open the switcher with a mouse gesture to use it without holding Alt.
- Assign mouse gestures to custom commands.
- Fixed cases where modifier keys could get stuck or keyboard shortcuts
  could stop responding under load.

## v2026.12.18-beta.1 — 2026-12-18 (preview)

Changes since v2026.12.17-beta.1.

### Tabs and groups

- Dragging near screen edges and merging whole groups is smoother. Tabs stay
  under the pointer on drop and slide into place when the strip recenters.
- Icon-only sidebars stay narrow on hover. The active tab indicator is now off
  by default.
- Group borders stay visible above raised windows and surround all tabs during
  a drag, without covering tabs inside the window.
- Launching a template reopens File Explorer folders in the correct group.

### Performance and taskbar previews

- Reduced background CPU use and memory use during dragging and taskbar previews.
  Live previews still use the full window size.
- Fixed translucent seams between tabs and windows in taskbar thumbnails.
  Single windows keep their original taskbar icons.
- Sped up command, settings and emoji searches and reduced the download size
  with lossless compression of language and emoji data.

## v2026.12.17-beta.1 — 2026-12-17 (preview)

Changes since v2026.11.20.

### Groups and workspaces

- Save a group as a template to reopen its apps and folders together.
- Move the tab bar to the bottom and keep multiple independent split views in a group.
- Customize the color, thickness and corners of group borders.
- Preserve each group's explicit taskbar choice across workspace and session restores. Groups without an override follow the global setting.

### Taskbar and troubleshooting

- Recover missing taskbar previews when switching tabs or rebuilding the taskbar button.
- Keep repeated minimize and restore requests from reversing the previous action.
- Identify more apps in settings and explain when different permissions prevent combining taskbar icons.
- Show which app failed to open a new tab and explain when no new window appeared.

### Shortcuts and the palette

- Search open groups in a box of their own (Ctrl + Alt + G), and give a group a shortcut with Alt + Enter on its row.
- List the available commands and their IDs with `--commands`, and saved workspace names with `--workspaces`.

### Languages

- Expand the choice of interface languages from five to 20.

### Updates

- Read release highlights in your interface language and mute reminders for an individual version.
- Turn on **Pre-release** in the update dialog to try new features early. Stable updates remain the default.

## v2026.11.20 — 2026-11-20

Changes since v2026.11.13-beta.1.

### Tabs and grouping

- Ctrl-click or Shift-click to select multiple tabs, then move or close them together, with a destination preview while dragging.
- Pin groups, launch another app window from the strip, or add existing windows using the improved picker.
- Allow windows in a group to retain separate positions and sizes.
- Keep manually detached browser windows separate when automatic grouping is on.

### Window switching and shortcuts

- Type to find windows in the Alt + Tab switcher.
- Improve keyboard hints for selecting tabs and windows.

### Languages and settings

- Add Korean, contributed by @sujissi.
- Improve translated settings searches, switch labels and accessibility in all five languages.

### Support and looks

- Make troubleshooting reports easier to read and refresh the app and tray icons.

### Fixes

- Retain window geometry, maximised state and focus during rapid tab changes and regrouping.
- Stop old groups from reclaiming transferred windows' taskbar buttons.
- Make split commands available only when a split exists.

## v2026.11.13-beta.1 — 2026-11-13 (preview)

Changes since v2026.11.05-beta.1. This remains a preview release.

### Grouping and dragging

- Group apps by window and rework the group editor.
- Drag a window by its title bar onto another group's visible tabs to join it.
- Bring an app's new windows into the group it was dragged into, sizing them in one step.
- Show each destination group's apps and tabs when moving a tab.

### Tabs and menus

- Switch back to the last used tab.
- Move the strip along the window edge by dragging with the right button.
- Set group colours from the tab menu and see them in App rules.
- Close tabs to the right from the tab menu.
- Round the floating tabs and restore their spacing.
- Tidy menu ticks and offer preset tab colours in the palette.

### Mouse gestures

- Clarify the gesture hint and leave the right button to apps where no gesture applies.

### Performance and Support

- Reduce idle resource use and chart resources on the Support page.
- Read resource usage only while shown and record charts only when enabled.

### Fixes

- Switch away from grouped Store apps correctly.
- Release event hooks when windows close.

## v2026.11.05-beta.1 — 2026-11-05 (preview)

Changes since v2026.10.25-beta.1. This remains a preview release.

### Mouse gestures

- Hold the right button and draw one or two strokes, up, down, left or right, to run a
  WindowTabs command or send a shortcut to the window under the pointer. Off until turned on
  under Settings → Gestures. A hint by the pointer says what the stroke will do.
- Gestures for all apps, and an app's own over them. Browsers and File Explorer start with
  back, forward, refresh and close tab, or up one folder, and an app can have gestures off.
- A right click without a stroke still opens the app's menu, and a press held still goes to
  the app, so right-drags in File Explorer work.

### Group editor

- Edit groups… (palette or shortcut) shows every group on the desktop as a row of tabs, with
  the loose windows and a New group band below. Drag tabs between rows, onto a window's edge
  to split it, or onto New group; drag a whole row onto another to merge them. Nothing moves
  until Save, which says what it did.

### Tabs

- Show close buttons on the active tab and on hover, on the active tab only, or never.
- Bold tab text is Never, Active tab only (the default) or All tabs. Dim tabs in inactive
  groups softens the front tab only half as much, so it stays recognisable.
- Show icons only, under Settings → General, starts new groups with icons only and
  reaches the open ones; a group's own choice is saved with its layout and goes with a tab
  dragged out. Contributed by @hawdgeal.
- An icons-only vertical column slides open to a sidebar's width when the pointer comes onto it,
  as a browser's collapsed tab bar does, and slides shut when the pointer leaves. A column inside the
  window opens over it; dragging the open column's edge keeps it at that width, with titles.
- New tab (Ctrl + Alt + N or the tab menu) opens its window in the same group, right after
  the tab it came from.
- A window closed by hand leaves the group it was dragged into; windows closed by a sign-out
  or restart are kept, so the group comes back with them.
- The tab after a closed one comes to the front instead of flashing its taskbar button,
  also as browser windows open and close.
- A full-screen window keeps its tabs, clear of the bars its app shows over it, such as
  Remote Desktop's connection bar.
- Tab names take the last part of a path only when the title holds a path.

### Tab colours

- Automatic colours cycle through eight distinct hues, then grey; neighbouring tabs always
  differ clearly, also for red-green colour blindness. Inactive filled tabs are a darker
  shade, and every icon on a filled tab gets a soft dark edge, so it stays clear on any colour.
- Colours are named for how they look: Yellow, Cyan, Lime, Coral and Lavender are now
  Mustard, Petrol, Moss, Rust and Violet. The tab colour menu shows each as a swatch with
  "Aa", and Custom… opens the app's own picker over the window, with the code to read or type.
- Floating tabs stand further apart, with the icon and title as far inside their edge.

### Grouping and dragging

- New windows stay out of groups made by hand: auto grouping joins or starts the app's own
  group. A group made by hand stays so after a restart, and remembered groups keep each
  window's last title only.
- A dragged tab joins a strip only near its tabs; the rest of the edge offers a split.
  Carrying a tab over a group no longer raises it, and a tab dragged from a side column
  carries its window shown small and lands under the pointer.
- A covered tab's hover preview shows its last picture, for Chromium and Electron apps that
  stop painting covered windows. A column's preview stays up from tab to tab.
- A tab menu with no room at the pointer turns left or up at it, as a Windows menu does.

### Shortcuts and the palette

- A tab, group or split command's key is held only while it can act on the window in
  front, so Ctrl + Tab works in a browser with no tabs from WindowTabs. Use tab shortcuts in
  the tab menu leaves an app its tab keys. Keys another program took while full screen
  are asked for again.
- A key set in the window search goes to the window it was given, even after its title
  changes; windows with the same title can each hold one. A window key, the window search
  and Alt + Tab bring a split's panes up together.
- Ungroup this group and Group this app are in the palette. Rows whose name holds the words
  as typed come first; names typed without spaces or as initials (`md`) and shortcuts typed
  as keys (`ctrl+alt+t`) are found. Ctrl + U clears the search, Ctrl + Backspace deletes a word.
- Any key Windows uses can be a shortcut; only Alt + Enter stays reserved. A key given to a
  command moves over from whatever had it.
- Pause while a full-screen app runs, off by default: shortcuts and notices leave a
  full-screen app alone until it leaves full screen.

### Sessions, notices and looks

- Restoring the last session starts an app again for each window still missing, and the
  notice lists every window left out, with the reason. The session is saved as groups change
  and at exit, not every two minutes.
- Notices stay above other apps' topmost windows, wait while the session is locked, and a
  warning is not replaced by a later notice. Confirmations stay three seconds.
- The tab menu, the palette, the task switcher, the settings lists and notices take Windows
  11's rounded corners and shadow; on Windows 10 they get a soft, even shadow.
- Settings pages follow changes made in the palette while open. Tab colors has a button that
  swaps the active and inactive colours. Holding − or + on a number field keeps stepping it.

### Fixes

- A maximized window over an auto-hidden taskbar is no longer taken for a full-screen one.
- Floating tabs sit in the middle of the strip with crisp edges, facing up or down alike.
- The floating tab style is stored as `floating`; `pill` from an earlier beta still reads.

## v2026.10.25-beta.1 — 2026-10-25 (preview)

Changes since v2026.10.17-beta.1. This remains a preview release.

### Command palette and command line

- Open a command palette with Ctrl + Alt + P. Every tab menu action, split view and
  workspace command and every setting is there by name, with its shortcut beside it: a
  setting that is on or off turns in place, a choice is picked from a list, a size is typed
  and a colour picked. Recently used actions and the last search come first.
- Give any command a shortcut with Alt + Enter on its row, and give a window a key of its
  own the same way in the window search (Ctrl + Alt + T).
- Run commands from the command line in the running WindowTabs: `--command`, `--workspace`
  to restore a saved workspace, and `--group` to start programs and group their windows.
  `--help` lists the options with examples, and a mistyped one is named.

### Split view

- Show two or more of a group's windows side by side or stacked: right-click a tab and
  choose Split view, or drag a tab to a window's edge. Drag the divider to resize the panes,
  and right-click it to swap, equalize, turn or end the split. Splits come back after a
  restart.
- Shortcuts for a window on the right or below and for moving the focus between panes,
  unset by default.

### Tabs

- Pin a tab: it stays at the front of its group with a pin in place of its close button, is
  left open by Close others and Close all, and stays pinned when WindowTabs starts again.
- Preview a tab's window when the pointer rests on its tab, off by default.
- Fade the window shown into the next when switching tabs, and switch maximized tabs
  without a jolt.
- Drag a tab out at its group's size, see what letting go will do beside it, and drop it on
  the strip in sight under the pointer.
- Set a tab opacity, and try tab colours on the tab as the palette moves through them.
- Show tab text at the system menu font size on scaled displays.

### Workspaces, taskbar and notices

- Add shortcuts to save a workspace and restore the last one, and an option to restore the
  last session after signing in.
- Show every app of a group on its combined taskbar icon, and say why a group's icons are
  not combined.
- Show notices as cards that slide in at the bottom right, stay while pointed at and have a
  close button.

### Languages

- Add Arabic.

### Fixes

- A quick click on a tab no longer swallows the next click.
- Number shortcuts typed in quick succession switch to the last tab asked for.
- Tabs stay over their windows when WindowTabs runs with other rights.

## v2026.10.17-beta.1 — 2026-10-17 (preview)

Changes since v2026.10.10-beta.1, including those first shipped in v2026.10.13-beta.1.
This remains a preview release.

### Grouping and app rules

- Group different apps together automatically: App rules now has Groups across apps,
  where named groups are edited inline and apps are added from the running ones.
  Rules match apps by executable name, and apps in a cross-app group keep their tabs.
- Remember groups across restarts. Groups made by dragging tabs come back when their
  windows reopen, matched by app and window title, and can be ungrouped in one click
  from App rules.
- Group windows by virtual desktop: a window opened on another desktop starts its own
  group, and automatic groups of one app that end up on the same desktop merge.
- App rules lists only running apps, folds the rest under one row, shows Windows
  (Store) apps with their own icon and explains both kinds of grouping on hover.
  Task Manager can have tabs when WindowTabs runs elevated.

### Workspaces

- Show the restore result in front of the restored windows, with counts and every
  window that was not found or failed.
- Restore windows whose title changed by matching their app.
- Offer to launch apps that are not running, wait for their windows and add them to
  the restored groups. Windows (Store) apps are not offered.

### Tabs, taskbar and shortcuts

- Keep drag-selecting text working in apps that run with a different permission level
  than WindowTabs, such as Word while WindowTabs runs as administrator. Such groups
  keep separate taskbar buttons.
- Keep groups with combined taskbar icons on their own virtual desktop. Clicking a
  taskbar thumbnail opens that tab, and every thumbnail shows again after the group's
  thumbnails close. Minimized tabs show their app icon.
- Show the front app's icon with the next app's icon in its corner on a combined
  taskbar icon, or choose an icon file for the group from the tab menu.
- Add vertical tabs on the left or right, with resizable, scrolling columns that stay
  on their monitor. Each group remembers its tab layout across restarts and workspace
  restores.
- Keep tabs stable when minimizing, maximizing and snapping, and line up grouped
  windows by their visible frames.
- Add a Close tab shortcut (Ctrl + Alt + W) and a setting to turn off middle-click
  closing. Choose switching tabs by number from off, Ctrl + 1-9 or Alt + 1-9.
- Tab search can switch directly to matching windows in any app, sorts results by
  match while typing and marks windows on other virtual desktops.
- Simplify the tab menu, which now names the app, and round both ends of spaced tabs.

### Startup and releases

- Starting WindowTabs while it runs makes the running copy exit and takes over;
  run at startup points to the copy started last.
- On exit, restore every window's virtual desktop and taskbar button.
- Drop the Json.NET dependency, making WindowTabs.exe 0.7 MB smaller.
- Release executables can be signed through SignPath.

Exit WindowTabs before replacing the exe. Existing settings are kept.

## v2026.10.10-beta.1 — 2026-10-10 (preview)

Changes since v2026.10.07. This remains a preview release.

### Tabs, menus and shortcuts

- Theme tab and tray menus to match the application, improve submenu activation,
  show full truncated titles on hover, and keep title tips out of open menus.
- Improve automatic tab colors, contrast for inactive tabs and groups, caption-button
  clearance, hover help, and auto-hide animations during dragging and menu use.
- Add tab sorting by app and title, and Ctrl + scroll to move the current tab.
- Switch one tab per mouse-wheel notch and show each tab during rapid scrolling.
- Use Alt + F as the default letter-selection leader and clarify shortcut settings.
- Keep tab strips below windows that cover their group, including when an elevated
  window is elsewhere above it.

### Explorer, taskbar and window switching

- Drop files onto Explorer tabs with native copy/move behavior, right-drag choices,
  drag feedback and undo support, including long paths and Unicode filenames.
- Refresh affected Explorer folders after drops and preserve foreground activation.
- Improve combined taskbar icons and previews: apply changes to existing groups,
  retain tab order, fit tall windows, show minimized/hidden tabs, and release closed
  tabs' previews without unnecessary updates.
- Exclude cloaked windows and empty UWP frames from the Alt+Tab replacement, improve
  list icons, and avoid waiting inside its keyboard hook.
- Show the crash-log link only when a crash was recorded, and improve settings search
  and popup cleanup.

### Testing and releases

- Run three regression groups on separate Windows runners alongside Release checks.
  Release Full desktop E2E tests the shipped exe while regression groups complete.
- Measure full-suite coverage monthly instead of instrumenting every build/release.
- Add seeded random operations to daily Soak tests, with action logs and fixed-batch
  replay for investigating failures. Quick and Full retain their fixed workloads.

Exit WindowTabs before replacing the exe. Existing settings are kept.

## v2026.10.07

This release modernizes WindowTabs across the desktop runtime, tab rendering,
settings, keyboard input, workspaces, native interop, build system and test coverage.
The changes below are relative to v2025.06.30.

### A new settings experience

- Replaced the old settings UI with searchable General, Appearance, Shortcuts,
  App rules, Workspaces and Support pages.
- Added complete English, Chinese and Japanese UI text and a language picker.
- Provided light, dark and follow-Windows themes, with consistent themed inputs,
  dropdowns, tooltips and shortcut recording.
- Added live tab previews, palette presets, custom colors and simpler layout controls.
- Added automatic saving. Atomic writes, backups and recovery protect against
  interrupted or malformed settings files.
- Added settings export, import, reset and portable JSON storage. Read legacy settings
  without overwriting the original file.

### Tabs and navigation

- Redesigned tab rendering with Joined, Folder and Floating styles, clearer active
  states, rounded edges and theme-aware text, icons and close buttons.
- Scaled tabs, icons and settings across monitors with different DPI.
- Added automatic colors by window or app, using fills or stripes. Choose individual
  colors from the tab menu and optionally remember them for an app.
- Added leader selection with tab badges, a configurable key sequence and number or
  keyboard-row presets. The configured leader is Alt + S; the feature starts off.
- Allowed direct number shortcuts to use Ctrl or Alt, with per-app exclusions in the tab
  menu. Keep the active tab's position in both number and leader selection.
- Added tab search, with Ctrl + Alt + T as the default shortcut for new installations.
- Improved icon retrieval, including UWP icons, and readability on inactive tabs.
- Preserved next/previous tab navigation, Ctrl + Alt + N for new windows,
  Shift + scroll, startup at sign-in and brief tab visibility after switching.
  Hover switching, leader selection, automatic colors and the Alt+Tab replacement
  remain opt-in.

### Grouping, workspaces and reliability

- Restored saved workspace groups in tab order, match changing window titles and
  keep restored positions within available screens. Restoration uses open windows.
- Improved grouping, drag/drop, tab closure, minimize/restore and foreground-window
  reconciliation, including rapid transitions and mixed-DPI desktops.
- Prevented deadlocks during startup and system theme changes by making thread
  ownership and cross-thread service calls explicit.
- Batched window discovery and placement work to reduce UI stalls and redundant work.
- Fixed leaked native handles, shutdown cleanup and crashes when reopening Support.
- Added crash logging and a troubleshooting report that excludes private window titles
  and paths. Link the displayed version to Releases without changing its appearance.
- Hidden internal window IDs in Release builds, including when a debugger is attached.

### Building, testing and releasing

- Converted to SDK-style projects and current F# tooling while retaining .NET Framework
  4.8. Ship a standalone Release exe without companion DLLs or a config file.
- Replaced legacy remoting proxies with typed dispatch adapters and remove unused
  projects, bundled binaries, controls and obsolete activation code.
- Added regression suites for settings, rendering, input, lifecycle, workspaces and
  architecture, plus Release smoke tests and real desktop E2E scenarios.
- Added build and hosted desktop E2E checks for PRs. Require both to pass on the latest
  commit before merging; enforce 50% line and branch coverage in build checks.
- Added builds and tests for version tags before creating a GitHub Release draft with the exe.
  Use the tag version in the app and review the draft before publishing.
- Rewrote the getting-started guide and refresh screenshots with neutral Explorer
  examples in light and dark tab themes.

### Upgrading

Exit WindowTabs, replace the old `WindowTabs.exe` with the new one and run it.
Your settings are kept. See the
[installation and update guide](README.md#settings-and-updates).

## v2025.06.30

The previously published release and the baseline for the modernization above.
See its [release page](https://github.com/leafOfTree/WindowTabs/releases/tag/v2025.06.30)
for the original download.
