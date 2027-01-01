# <sup><img src="docs/images/logo.svg" width="48" height="48" alt="" align="middle"></sup> WindowTabs

WindowTabs brings browser-style tabs for your desktop windows. Group windows from any apps and switch
between them with a click or a shortcut.

Website: [windowtabs.app](https://windowtabs.app/)




https://github.com/user-attachments/assets/a5e18feb-970a-4a38-8da4-8819cbb34ac6




**Beta preview · v2026.12.24-beta.2** — Alt+Tab responds more reliably after
style changes and keeps items steadier when search opens. See the [preview notes](CHANGELOG.md#v20261224-beta2--2026-12-24-preview).

[![Downloads](https://img.shields.io/github/downloads/leafoftree/windowtabs/total)](https://github.com/leafOfTree/WindowTabs/releases)
[![Build](https://github.com/leafOfTree/WindowTabs/actions/workflows/build.yml/badge.svg)](https://github.com/leafOfTree/WindowTabs/actions/workflows/build.yml)

> [!NOTE]
> **What's new in [v2026.11.20](https://github.com/leafOfTree/WindowTabs/releases/tag/v2026.11.20)**: 
> A major redesign since the previous stable release, v2025.06.30: reworked tab styles
> and colours, redesigned settings and menus, and new ways to organize and switch windows.
>
> - **Flexible grouping:** group windows by app, title, window class or command line, with rules spanning multiple apps.
> - **More ways to switch:** use keyboard shortcuts, mouse scrolling, gestures, window search or the Alt+Tab replacement.
> - **Split view:** arrange windows side by side or stacked within a tab group.
> - **Command palette:** find and run actions or change settings by typing their names.
> - **Group editing:** select, move and close multiple tabs, and organize groups visually.
> - **Workspaces:** save groups and window positions, then restore them and launch missing apps.
>
> [See all changes →](https://github.com/leafOfTree/WindowTabs/compare/v2025.06.30...v2026.11.20)

<a href="docs/images/light.png"><img src="docs/images/light-rounded.svg" width="600" alt="Light tabs grouping three File Explorer windows" /></a>

<a href="docs/images/dark.png"><img src="docs/images/dark-rounded.svg" width="600" alt="Dark tabs grouping three File Explorer windows" /></a>

## Get started

Download `WindowTabs.exe` from
[Releases](https://github.com/leafOfTree/WindowTabs/releases) and run it.
It runs in the system tray.

- Hover over the tab bar to reveal **+** and click it to open another window of the current app. Under **Settings → Appearance → Show new tab button** you can choose **Never**, **On hover** (default), or **Always**.
- Right-click **+** to find an existing window by title or app name and add it to the group.
- You can also drag a tab onto another tab bar to group windows, or drag it away to ungroup.
- **Work with several tabs.** Ctrl-click to select tabs or Shift-click to select a range.
  Drag any selected tab to move the selection together. Right-click a selected tab to change
  colours and icons, pin or unpin, stack, move or close the selection. Selected tabs share
  one highlight and show a tick. Clear the selection to see their own colours again.
- **Group an app automatically:** right-click its tab → **Auto-group windows**.
- **Stack tabs within a group.** Check **Stack → Stack by app (entire group)** in the tab menu, or select
  tabs from different apps and choose **Stack → Stack selected tabs**.
  [See how stacks work](#tab-stacks).
- **Put the tabs where you like:** hold the right mouse button on a tab and drag the tabs
  along the window's edge, across the top or down the side. New windows of that app start
  there; **Align tabs** in the tab menu puts them back.
- **Run any command or change any setting:** press **Ctrl + Alt + P** and type its name
  (see [Command palette](#command-palette-and-command-line)).
- **Settings:** right-click a tab or the tray icon.

Enable **Show group borders** in Appearance to outline groups of two or more
windows by default. To turn the border on or off for just one group, right-click
a tab, choose **Group border**, and toggle **Show border for this group**.
This works even when the global switch is off. **Use global settings** restores
the global visibility, appearance and behavior settings. When borders are enabled globally, **Default group border**
shows the current style. Choose **Edit** to change it for all groups that
follow the default. Inactive groups use half the selected
opacity. Turn on **Hide rather than dim inactive borders** under **Behavior**
in the default border editor or in an individual group’s border editor.
Turn on **Include tab bar** in the default border editor or in an individual
group’s border editor to follow the outline of an external tab bar. When it retracts, the border follows the window alone.
Pinning temporarily replaces the group border with the pin outline.

Right-click a tab and choose **Group border** to preview a thickness of 0–24 px,
opacity of 1–100%, and a color from the palette or a six-digit HEX value such
as `#2864DC`. **Use group color** follows the saved group color and falls back
to the app accent. Zero thickness hides the border.

**Match window corners** estimates the corner radius from Windows’ corner preference
and the window’s position. Turn off **Match window corners** to choose a fixed radius of 0–64 px.
Maximized windows use square corners and full-screen windows hide the group
border. **Reset** in the global editor restores 2 px, automatic corners,
full opacity and group color. Choose **Use global settings** on an individual
group to clear its override and follow future changes.
Drag the title bar to move the editor. It stays open when you switch windows.
Changes save automatically. Click × or press Enter or Esc to close. The border
style is saved with the group’s layout in workspaces and restored sessions.

By default, grouped windows move and resize together. To keep their individual sizes
and positions, right-click a tab → **Window behavior** → **Keep each window’s size and position**.
Tabs hide on maximized windows; point at the tab edge to show them, or set **Auto-hide tabs**
to **Never**.

## Tab stacks

The stack button on the left of a tab shows the tab count and an arrow.
Click anywhere on the button to open the stack, then click again to fold it.
Switching windows leaves stacks as you set them.
[See the illustrated guide](https://windowtabs.app/guide/tabs.html#stacks).

**Stack by app (current app)** affects only the clicked tab’s app in this group.
**Stack by app (entire group)** applies to all apps in the group. Each app with at least two eligible windows gets a
stack, and new windows join automatically. Uncheck the option to separate automatic
stacks. The tabs slide together or apart when Windows animations are enabled.
Dissolving one stack clears the check mark without affecting other stacks.
Check it again to regroup dissolved tabs. Individually removed tabs stay separate.
To set the default for all groups, choose **Settings → Appearance → Tab bar → Stack tabs by app**.
It starts off. Matching the default makes a group follow future changes again.
Pinned tabs can join a stack manually. Split panes stay separate.

- **Choose how a stack opens.** Right-click a member and choose **Stack → Dropdown list**,
  **Accordion** or **Use global settings**. An accordion opens to the right on a horizontal
  bar and down on a side bar. Manual stacks use Accordion when automatic stacking is off.
  Both modes follow the Windows animation preference. Membership and display choices
  stay with open windows when WindowTabs restarts.
- **Add or remove tabs.** **New tab** opens beside its source in the same stack.
  **Add tab to stack** lists available stacks. **Remove tab from stack** takes a tab out.
  Both actions work on a selection. **Dissolve this stack** separates all its members
  and leaves their windows open.
- **Scroll or move.** The wheel and **Next tab** and **Previous tab** follow the visible
  tabs. A folded stack counts as one. Open an accordion to step through its members.
  **Ctrl + scroll** and the move commands move the whole folded stack or just the
  active member within an open accordion.
- **Drag.** Drag the stack button or a folded stack to move the whole stack. Drag a member
  out of an accordion or dropdown to place it separately on the bar, in another group
  or on the desktop. To move between two open accordions, drop on the left or right
  half of a member to insert before or after it. On a side bar, use the top or bottom
  half. Press Esc to cancel.
- **Edit groups.** Click the stack button to show members inline. An underline connects each
  open stack. Drag between members to insert, onto a folded stack to append, or into
  a gap between stacks to take a tab out. To combine stacks, right-click the stack button
  and choose **Merge into another stack**. Choose **Save** to apply the changes.
  Opening a stack in the editor leaves its desktop view unchanged.

## Tags and focus mode

Available in development builds. A tag is a virtual group. A window can have several tags and keep its place in a tab group or split view.
For example, tag a browser tab, an editor and an ungrouped terminal with **Atlas**.

1. Right-click a tab and open **Tags**. Choose **New tag…** just below the
   list of tags. Type a name and press **Enter** or click **Add** to apply
   the tag to the selected tabs. The field stays open for another name.
   An existing name reuses the same tag. Click a tag to add or remove it.
   A check inside the colored dot shows which tags are applied. The number
   on the right shows how many windows on this desktop have that tag. The menu
   stays open and updates the counts as you work. To tag several tabs, select them first.
   For a window without tabs, bring it to the front, press **Ctrl + Alt + P**
   and choose **Assign tags…**.
2. Look for up to three colored dots in the margin to the left of the app
   icon. Adding a tag leaves the icon and title in place. If the background
   darkens on an inactive tab, the dots dim with it.
   Click or drag over the dots to select or move the tab as usual. Right-click
   anywhere on the tab and choose **Tags** to change its tags.
3. Choose **Tags → Search by tag…** to see the windows on this desktop
   under each tag. Tags start expanded. Click a tag to fold or unfold it and
   click a window to switch to it. Type a tag name, window title or app name
   to filter the list. Use the back button or **Esc** to return from one tag to all tags.

Choose **Tags → Manage tags…** to see all tags, including those with no open
windows. Type to filter the list. Use **New tag…** or **Ctrl + N** to create one.

- Click a tag to see its windows. Click a window to switch to it or **×** to
  remove its tag. **Add an existing window** lets you pick several windows
  in succession. **Back** and **Esc** keep your filter and selection.
- Click the pencil or press **F2** to rename the tag, change its color or
  edit automatic rules. Each color change takes effect immediately.
- Click the trash can to delete the tag from all windows immediately.
  The windows stay open. You can create a new tag even if the list is empty.
- Press **Alt + Enter** on a tag to set a global shortcut to cycle through
  its windows.

The command palette also lets you show,
minimize or group tagged windows. **Move tagged windows to a new group** asks for
confirmation before changing physical groups.

WindowTabs remembers manual tags while the same window is open, including across a WindowTabs
restart. To tag reopened windows, use **Automatic tags…**. Match the app's executable name,
part of its path, part of a title, or an exact app and title pair. Any rule can match.
Removing a tag manually overrides matching rules for that window.

### Switch within tags and groups

Open **Tags → Alt+Tab scope…** on a tab, or right-click a window in the
WindowTabs switcher and choose **Alt+Tab scope…**. Check any combination
of tags and entries under **Groups**. The menu stays open while you pick.
Each change refreshes the switcher and keeps the current window selected if
it still matches. Click a checked item to remove it. A solid dot beside
**Alt+Tab scope…** appears only while a restriction is active.

For example, if **Atlas** contains two windows and an open group contains
one of those windows plus a third, selecting both gives you three windows.
**Alt + Tab** cycles forward through them and **Alt + Shift + Tab** goes
backward. Each matching tab has its own entry even when you normally
combine tabs in the switcher.

- Numbers beside **All windows** and each tag count windows on this desktop.
  You can select a tag with a single window. Empty tags appear last and
  stay disabled unless already selected. A selected tag can match new
  windows later. Groups with no switchable windows stay hidden unless
  you already selected them.
- **Groups** and **Move tab to group…** show up to three distinct app icons
  beside each group. Long titles end in an ellipsis.
- Click the scope at the top of the switcher to adjust it. Tags show a
  colored dot and name. Each group shows a tabbed window symbol followed
  by up to three distinct app icons. In tight spaces the row keeps the
  first app icon for each group and hides tag names as needed. Open the
  menu for group names and tag counts. The tray and command palette
  also offer **Alt+Tab scope…**.
- Right-click a window in the switcher to add or remove tags. To create
  one, choose **New tag…**, type a name and press **Enter**.
- Up to three dots appear beside each window icon in all four views.
  A single selected tag's dot appears in the header instead. The **Show
  tag colors on tabs** setting applies to the switcher and tab strip.

Choose **All windows** or uncheck the last item to reset the scope and
hide the header. Deleting a tag or closing a group removes that choice.
Restarting WindowTabs resets the scope. Your usual Alt+Tab preference
stays saved. Window search and mouse gestures can still reach other windows.

### Focus without rearranging your desktop

Press **Ctrl + Alt + F** to focus the current window and any tabs in its
group. Press the same shortcut again to exit, even after switching apps.
You can also choose **Toggle focus mode** in the command palette.

Right-click a tab and choose **Focus → This group** to start with
that tab in front. Closing it keeps the remaining members in focus.
Multi-selecting tabs still focuses the whole group.

To focus several groups, open **Focus → Groups** and check the ones you
want. The current group comes first. Each click updates the desktop and
keeps the menu open. Uncheck a group to remove it. Removing the last
selection ends focus.

Choose **By tag…** to focus windows that share a tag across groups.
If only the current group is available and you have no tags or Alt+Tab
selection, **Focus** starts directly.

Focus works independently by default. To link it to your current selection,
choose **Focus → Follow Alt+Tab scope**. Focus will update as you
change the scope or its members. Uncheck **Follow Alt+Tab scope** to keep
the current focus selection. Adding or removing a focus item manually also
stops following. Choosing **All windows** while following ends focus.
Exiting focus always leaves your Alt+Tab choices in place.

By default a black mask fades in and dims the working area of each monitor by 75%. Background
windows keep their positions, sizes and minimized states. The taskbar and
always-on-top windows remain available, and you can still switch to other apps.
A pinned app can join a virtual group and stay pinned. Unpin it before moving
it into a new physical tab group.

- Hold **Ctrl + Alt + Space** to see behind the mask. Releasing the shortcut
  restores the same mask without switching tabs. **Peek through the mask** in
  the command palette shows the background for 1.5 seconds.
- Switch to another window and press **Ctrl + Alt + Shift + F** to add it
  and its tabs. Your previous selections stay in focus.
- The focus bar opens against the bottom edge of the work area, on the
  right. It folds into a small handle after a moment. Hover over the handle
  to expand it. Drag the handle directly or grab the six dots on the left.
  The bar folds into the handle while you drag and stays compact when you
  let go. WindowTabs remembers the new position. Move away and hover over
  the handle again to expand it.
- For a countdown, click **Timer**, type the number of minutes and press
  **Enter**. Choose **Pomodoro** for one 25-minute focus period followed
  by a 5-minute break. The thin bar fills as time passes and starts over
  for the break. Hover over the handle to see the remaining time beside
  the progress bar. Use the buttons next to the time to pause, resume or
  stop the timer. A notice marks the break and the end of the timer.
  Focus stays on until you exit.
- Use **Add** on that bar or **Focus → Add to focus** on a tab.
  Each tab group appears once with the titles of its windows. The tab menu
  puts your group first if it can be added. Independent windows and tags
  are also available. Focus includes the matching windows open on the current
  desktop when you add them. Split panes stay together.
- Click a name to return to that selection. Click its **×** to remove it. A window
  shared with another selection stays in focus. Use **+N** to manage an overflowing list.
- Click the mask and choose **Exit focus mode** beside the pointer. Press
  **Esc** or click the mask again to dismiss the menu and keep working.
  You can also choose **Exit** on the floating bar, press **Ctrl + Alt + F**,
  or choose **Focus → Exit focus mode** on a tab. Removing the last selection,
  closing its last window or quitting WindowTabs also ends focus.

In **Settings → General → Tags and focus**, set **Mask opacity (%)** to 100 for a
black background. Windows animation effects control the fade. You can also
hide the dots or set **Focus background** to **Minimize other windows**.
Peek is available only with a mask. On exit, WindowTabs restores windows it minimized
and returns initially minimized targets to their previous state.

Focus starts without a timer. **Focus timer…** in the command palette opens
the timer setup or reveals the controls for a running or paused timer.
Leaving focus cancels any running timer.

## Shortcuts

| Action | Default |
| --- | --- |
| Next / previous tab | Ctrl + Alt + → / ← |
| Tab 1–9 | Ctrl + 1–9 |
| Search tabs | Ctrl + Alt + T; Alt + Enter on a window gives it a key of its own |
| New window of the current app | Ctrl + Alt + N |
| Toggle focus mode | Ctrl + Alt + F |
| Peek through the mask | Hold Ctrl + Alt + Space |
| Add the current window and its tabs to focus | Ctrl + Alt + Shift + F |
| Switch tabs with the mouse | Scroll over the tab bar, or Shift + scroll over the window |
| Move the current tab | Ctrl + scroll over the tab bar |
| Close a tab | Ctrl + Alt + W, or middle-click |

Change the main shortcuts under **Settings → Shortcuts**. To assign a shortcut to any
command, find it in the command palette and press **Alt + Enter**. **Switch tabs by number**
defaults to **Ctrl + 1–9**; choose **Alt + 1–9** or **Off** in Settings. Enable or disable
number switching for an individual app from its tab's right-click menu.

**Optional, off by default:** switch on hover, a picture of a tab's window when the pointer
rests on it, a leader key to pick tabs (Alt + F, then the displayed selection key), automatic
tab colors, and an Alt+Tab replacement.

Turn on **Use WindowTabs for Alt+Tab** in **Settings → General** and choose a
**Switcher style**. Hold **Alt** and press **Tab** to cycle. Release **Alt** to
switch or press **Esc** to cancel. With **Use switcher shortcuts** on, every
style uses **A** to enter the selected window's group and **G** for the group
you started in. Press **Tab** to cycle through the group's tabs and **A** or
**G** to return to all windows.

In **Settings → Gestures**, assign **Open window switcher** to a drawn gesture or
a screen-edge wheel action. It opens the selected style on the pointer's monitor
and stays open without Alt. Wheel opens around the pointer and shifts inward
near screen edges to keep the tabs visible. Alt+Tab keeps the wheel centered
on the monitor. Click a window to activate it, or click outside
the switcher or press **Esc** to cancel.

In any of the four views, release **Alt** to switch immediately when using
the keyboard. Move the mouse at least five logical pixels before releasing
**Alt** to keep the switcher open. Click a window or press **Enter** to
switch. Click outside or press **Esc** to cancel.

Choose **Wheel** for the **Radial Window Switcher**. Under **Wheel tab layout**,
choose **Arc** (default) to show tabs around the wheel or **Card**
to stack tabs beside the selected app. Cards fill the nearest column first,
then a second column farther out. With **Use switcher shortcuts** on,
scrolling on the wheel, clicking its centre or pressing **Space** also
keeps the wheel open.

The wheel always opens with focus on the application ring. It grows with the window
count and uses pages if it runs out of screen space. With **Group windows in
Alt+Tab** on, tabs fan out from the selected group. Keep holding **Alt**
and press **A** to focus those tabs without moving the ring. Press **Tab**
or **Shift+Tab** to cycle them, then release **Alt** to switch or press
**A** to return to the ring. **↑** enters the selected group and **↓** returns
to its app. **←** and **→** cycle through the current layer. You can also
point to a tab and scroll.

Right-click an outer tab for its tags and close command. The close command on
an inner group icon closes all unpinned tabs in that group, including tabs
outside the search results.
The wheel stays open as windows close so you can close another group. Pinned tabs
and windows that decline to close remain available.

Horizontal icons, the vertical list and the wheel share a solid background by
default. Turn on **Frosted glass background** to blur the desktop behind the
switcher when it opens. Magic Cards keeps its own background.

Drag files onto a tab and pause to bring that window forward. On a **File Explorer**
tab, let go to drop them into its folder as Explorer would: Ctrl copies, Shift moves,
right-drag asks, and **Ctrl + Z** in Explorer undoes it.

## Features

- **Appearance:** light, dark or follow Windows; horizontal or vertical tabs;
  Joined, Folder or Floating styles; per-tab, per-title, per-app or per-group colors.
- **[Tab themes](docs/tab-themes.md)** — Open **Settings → Appearance → Manage themes…**
  to compare themes in one scrollable list. Each preview follows the current
  interface mode. Click a row to apply it. Set the default active tab
  indicator in **Appearance** or choose one for a theme under **Effects**.
  **Frosted Glass** blurs windows behind your tabs on supported Windows 11
  desktops. Try **Carbon Fiber**, **Holographic Foil**, **Blueprint** or
  **Filmstrip** for a textured fill. Use **Effects → Tab fill → Custom image**
  to crop a picture from a file, the clipboard or an HTTPS image link.
  Tile it across the row or use one picture across the strip or on each tab.
  Tabs use the system font, with a fixed-width face for Retro Terminal.
  Click the pencil to edit a built-in theme. You can restore its original
  settings or share both variants in a single JSON file.
- **Custom icons** — Right-click a tab and open **Tab icon** to choose an app,
  file, emoji or character. Under **Choose website icon**, paste a site or image
  URL, or paste an image directly. Drag the square to crop it or turn off
  **Crop** to keep the entire picture. Choose which icon gets the corner badge
  or show the custom icon alone. The same image sources work for group taskbar icons.
- **Pinned tabs:** right-click a tab → **Pin tab** to keep it at the front of its group, out of
  reach of **Close others**, **Close tabs to the right** and **Close all**, across restarts.
- **App rules:** choose which running apps get tabs and which group automatically.
  Under **Groups across apps**, add groups so windows of different apps join
  one group; an app's menu there takes only the windows whose title, window class or
  command line matches, as for apps that run under pythonw.exe or java.exe. Groups made
  by dragging tabs are remembered and listed in a panel of their own below. Either kind
  of group can keep a color: right-click a tab → **Tab color** → **Remember color for this
  group**, and every tab in the group takes it.
- **Split view:** show two or more of a group's windows side by side or stacked, as in a
  browser or editor. Right-click a tab → **Split view** and pick a window for each side, or
  drag a tab to a window's edge. Drag the bar between the panes to resize them, right-click
  it to swap, equalize, switch direction or end the split. To keep a second split in the same
  group, select a tab outside the first split and split it with another free tab. Click any
  member to bring its split back. Drag the button between two panes' tabs to move the whole
  split, or click it to open the split menu. Split commands have no shortcuts
  by default; find a command in the palette and press **Alt + Enter** to assign one.
- **Group editor:** **Edit groups…** in the palette shows every group as a row of tabs, with
  the loose windows below. Drag tabs between rows, onto a window to split it, or onto **New
  group**. On supported Windows versions, click a
  [desktop tab](https://windowtabs.app/guide/edit.html#desktops) to switch desktops
  with the editor. Drag a window tab or the blank part of a group row onto a desktop
  tab to move one window or the whole group on **Save**. Use **+** to create a
  desktop or right-click a desktop tab to remove it. Removal takes effect
  immediately and moves open windows to a neighboring desktop. Both actions
  preserve unsaved group edits. Scroll over the bar to see more tabs.
- **Workspaces:** save groups and window positions, then restore them onto open windows;
  apps that are not running can be launched and their windows restored. **Save workspace**
  and **Restore workspace** have no shortcuts by default; assign them with
  **Alt + Enter** in the command palette.
- **Mouse gestures:** turn them on under **Settings → Gestures**, then hold the right
  button and drag, such as up then right for the next tab. A gesture runs a WindowTabs command,
  sends a shortcut (including `Win` combinations and media keys), or runs a custom program or
  command; an app can have its own, and browsers and File Explorer start with back, forward and
  the like. Choose **Add action → Freehand gesture** and draw in one stroke. Each drawing
  adds a sample beneath the canvas. Use **Test gesture** to try a variation and choose
  **Save as sample** to keep it. Start at the same point on the shape and draw in the same
  direction each time. The **Freehand gesture similarity threshold (%)** defaults to **80%**
  and applies to both practice and desktop gestures.
  A live trail follows the pointer, and the hint shows possible second strokes while drawing.
  A right click without dragging still opens the app's menu. Under
  **Everywhere → Add action → Mouse or screen**, select **Middle click** to assign a
  global action such as **Open window switcher**. This replaces normal middle clicks
  in eligible apps until you remove the binding. Screen edge assignments take priority.
  To bind an edge instead, pick an outer screen edge and choose
  scroll up, scroll down, or middle click, or pick a hot corner.
  Assign each trigger its own action. Shared seams between displays are ignored. Bindings appear
  under **Everywhere** and take effect when saved. Removing the last binding of either
  kind turns that kind off. The corner delay appears once a hot corner is configured.
- **Custom programs and commands:** under **Settings → Shortcuts**, add apps, scripts or URIs
  to launch directly from a global shortcut, the command palette or a gesture — useful for
  common apps as well as linking external tools such as Windows Snipping Tool (`Win + Shift + S`
  or `ms-screenclip:`), PowerToys Text Extractor (`Win + Shift + T`), or offline OCR tools like
  Umi-OCR (`Umi-OCR.exe --screenshot`). For Windows power actions, choose
  `shutdown.exe` as the program and enter `/r /t 0` to restart, `/s /t 0` to shut down,
  or `/l` to sign out. Bind each action to its own shortcut.
- **Taskbar:** optionally combine each group into one taskbar button. Windows shows
  one native notification badge at a time on supported combined buttons. Tabs still
  flash when an app requests attention and show any count included in its title.
- **Languages:** 20 interface languages. Follow Windows or choose a language in Settings.

<a href="docs/images/settings.png"><img src="docs/images/settings.png" width="600" alt="WindowTabs settings" /></a>

## Command palette and command line

**Ctrl + Alt + P** opens the command palette: type a command's name and press Enter.
Every tab menu action, split view command, workspace command and setting is there,
with its shortcut beside it. A setting that is on or off shows a switch and is turned in
place; a choice is picked from its list, a size typed and saved as you type, a colour picked,
and anything else opens the settings window on it. **Restore workspace…** lists the saved
workspaces. Alt + Enter on an action sets its shortcut, as **Settings → Shortcuts** does; a
setting's shortcut opens the palette on its choices or its box. The window search (**Ctrl + Alt + T**) and group search (**Ctrl + Alt + G**) are boxes
of their own: Switch windows searches the group's tabs or every window, and Switch groups lists open groups (with **Alt + Enter** to bind a global shortcut to a whole group).

Searching works the same in all three boxes:

- Type words in any order; each can be part of a name, an app or a word a command is known
  by, so `color tab` finds **Tab color…** and `merge` finds **Group this app**.
- Leave out the spaces, or type the first letters of the words: `movedown` or `md` finds
  **Move down the list**. These come after rows that have the words themselves.
- Type a shortcut, starting with its modifier or function key, such as `ctrl+alt+t` or `f5`,
  to see which command or window has it.
- The last search and recently used actions come first.
- **↑ / ↓** and **Page Up / Page Down** move, **Enter** runs, **Esc** goes back or closes,
  **Tab** goes round the window search's scopes, **Ctrl + U** clears what is typed and
  **Ctrl + Backspace** deletes a word.

Run the same commands from PowerShell in the folder containing `WindowTabs.exe`:

```powershell
.\WindowTabs.exe --command next-tab
.\WindowTabs.exe --command tab-color Blue
.\WindowTabs.exe --command browse-tab-themes
.\WindowTabs.exe --command alt-tab-scope "Atlas"
.\WindowTabs.exe --command alt-tab-scope "All windows"
.\WindowTabs.exe --command focus-tag "Atlas"
.\WindowTabs.exe --command add-tag-to-focus "Review"
.\WindowTabs.exe --command end-focus
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group "C:\Program Files\App\app.exe" notepad.exe
.\WindowTabs.exe --commands
.\WindowTabs.exe --workspaces
```

`--group` starts the programs and puts the windows they open into one group, and
`--workspace` restores a saved workspace; either also starts WindowTabs when it is not
running. `--commands` lists every command with its id, and `--workspaces` lists every saved
workspace name. For a tag command, quote names containing spaces. For example,
`--command cycle-tag "Project Atlas"` switches to the next window tagged **Project Atlas**.
To reset `alt-tab-scope`, use the **All windows** label shown in your interface language.

## Settings and updates

Settings save automatically to `%AppData%\WindowTabs\WindowTabsSettings.json`.
For portable use, put that file next to `WindowTabs.exe`.
Export, import and reset are under **Settings → Support**.

To update, exit WindowTabs from the tray and replace the exe. Settings are kept.

## Troubleshooting

- **No tabs on a window?** Check **Settings → App rules**. Dialogs don't get tabs.
- **Odd behavior after upgrading?** **Settings → Support → Reset to defaults**
  (your old settings are backed up first).
- **Run as administrator?** Not needed and not recommended. Windows blocks some
  input between admin and normal windows, and groups of normal windows keep a
  taskbar button each even with **Combine taskbar icons** on; the group's tab menu
  says why.
- **Dropping files on a tab does nothing?** Windows blocks dragging from an app into
  one running as administrator.

Still stuck? [Open an issue](https://github.com/leafOfTree/WindowTabs/issues) and paste
the troubleshooting report from **Settings → Support**. It leaves out window titles
and paths.

## Development

### Build and run

WindowTabs is an F# WinForms app on .NET Framework 4.8, with a small C# project for
Win32 interop. To build on Windows 10 or 11:

**1. Install the tools**

- [.NET 10.0 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0): choose the Windows SDK installer (usually **x64**).
- [.NET Framework 4.8 Developer Pack](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48): the runtime alone is not enough to build.

**2. Download, build and run**

Open a new **PowerShell** window in the folder where you want to keep the source:

```powershell
git clone https://github.com/leafOfTree/WindowTabs
cd WindowTabs
dotnet build WindowTabs.sln                 # Debug: WtProgram\bin\Debug\WindowTabs.exe
dotnet build WindowTabs.sln -c Release      # Release: WtProgram\bin\Release\WindowTabs.exe (single exe)
```

The first build downloads NuGet dependencies and needs internet access. Run the
generated exe to start WindowTabs in the system tray. Debug builds can be rebuilt
while the app runs; start the newly built exe to replace the running copy. Exit a
running Release copy before rebuilding Release, as it locks the output. If `dotnet`
is not found, reopen PowerShell after installation.

**Alternatively, use Visual Studio**

Install [Visual Studio 2026](https://visualstudio.microsoft.com/downloads/), select
the **.NET desktop development** workload, and keep its default recommended
components. Open `WindowTabs.sln`, set `WtProgram` as the startup project, and press
**F5**.

AI-assisted contributions are welcome. Make sure you
understand and have tested your changes. See [AGENTS.md](AGENTS.md), [architecture](docs/architecture.md) and
[testing](docs/testing.md). 

### Things to know before changing code

- **Threads:** each tab group runs on its own UI thread, and the main thread owns
  settings and window discovery. Calls between them go through the adapters in
  `Shared/Services.fs`. Read [architecture](docs/architecture.md) before touching this.
- **UI text:** every visible string lives in `Shared/Strings.fs` with translations for every
  supported language listed above. Machine translation is fine for a first draft; native speakers can refine it.
- **Settings:** names, defaults and ranges are declared once in
  `Shared/SettingsCatalog.fs`; the Settings window, search and reset all read from it.
- **DPI and themes:** use logical pixels and scale with `Dpi.scale`; check your UI in
  light, dark and high-contrast modes.


## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io),
certificate by [SignPath Foundation](https://signpath.org).

- Committers and reviewers: [contributors](https://github.com/leafOfTree/WindowTabs/graphs/contributors)
- Approvers: [@leafOfTree](https://github.com/leafOfTree)

Release binaries are built from source by GitHub Actions
([release.yml](.github/workflows/release.yml)), and every signing request is
approved by a maintainer. AI coding agents assist with development, but all
changes are reviewed and merged by a human maintainer.

### Privacy policy

This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or
operating it.

## Credits and license

Created by Maurice Flanagan in 2009 ([mauricef/WindowTabs](https://github.com/mauricef/WindowTabs)),
continued by [redgis](https://github.com/redgis/WindowTabs) and
[payaneco](https://github.com/payaneco/WindowTabs). [MIT license](LICENSE).
