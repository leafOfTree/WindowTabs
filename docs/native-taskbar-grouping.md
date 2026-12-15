# Native taskbar grouping: prototype findings

"Combine taskbar icons per group" currently hides each window's own taskbar button and
shows a stand-in button with a hidden proxy window per tab (`SuperBarPlugin.fs`). The
taskbar lays out a proxy's thumbnail at its largest size (250×135 at 125%) before the
thumbnail arrives, so tall windows get wide slots, and our thumbnails are printed rather
than live.

The alternative is to give every window in a group the same AppUserModelID and let the
taskbar group them itself. These findings come from experiments on Windows 11 (125%)
with throwaway windows in separate processes, setting properties from another process
through `SHGetPropertyStoreForWindow`.

## What works

- **Grouping.** Setting the same `PKEY_AppUserModel_ID` on windows of other processes
  merges them into one taskbar button. Previews are native: right proportions, live
  content, peek.
- **Order.** Thumbnails appear in the order the ID was set. Moving a window to the end
  works by setting another ID and then the group's again, so tab order can be kept by
  re-applying IDs; the window's button briefly flickers.
- **Name.** `PKEY_AppUserModel_RelaunchDisplayNameResource` (with `RelaunchCommand` and
  `RelaunchIconResource` also set) names the button ("WTProto group - 3 running windows").
- **Icon and badge.** `PKEY_AppUserModel_RelaunchIconResource` set to an `.ico` file
  path replaces the button's icon. A badged icon (app icon with the WindowTabs badge at
  the bottom right) needs to be written to a file first. Without it the button shows the
  window's own icon. `ITaskbarList3::SetOverlayIcon` also works on another process's
  window, but Windows 11 draws the overlay at the top right.
- **Restoring.** Clearing the ID fails: `SetValue` with `VT_EMPTY` or an empty string
  returns `0x8007007B`. Setting the window's original ID back works and returns it to
  its app's button. Reading the property of another process's window returns `VT_EMPTY`,
  so the original ID has to come from the shell's undocumented app resolver
  (`IApplicationResolver8::GetAppIDForWindow`, CLSID
  `660b90c8-73a9-4b58-8cae-355b7f55341b`), for example
  `{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe` or a
  package ID such as `Microsoft.WindowsNotepad_8wekyb3d8bbwe!App`. A window whose ID was
  set keeps it until it closes, so a crash leaves it in its group's button.

## What does not

- **UWP windows** (`ApplicationFrameWindow`, tested with Calculator): the resolver reports
  the new ID, but the taskbar keeps the window on its app's own button. These need the
  current proxy approach or stay ungrouped.
- **Elevated windows**, when WindowTabs is not elevated: `SetValue` returns
  `0x80070005` (access denied) and the window stays on its app's button. Same fallback
  as UWP.

- **A changed icon** needs a new ID: the taskbar keeps a button's icon for as long as its
  ID, even when the relaunch icon changes and the ID is set again.

## In WindowTabs

`TaskbarGroupPlugin` gives a group of two or more windows the ID
`WindowTabs.Group.<guid>.<generation>`, in tab order, with relaunch properties naming the
first tab's app and pointing at its badged icon in `%LOCALAPPDATA%\WindowTabs\TaskbarIcons`.
The generation moves on when that icon changes. A window gets its original ID back when it
leaves the group, the group falls to one window, or WindowTabs exits; `TaskbarGroups` keeps
the originals for all groups under one lock, since a window can move between groups on
different threads. UWP and elevated windows keep their own button.

Checked on a real desktop: Explorer, Notepad, alacritty, Neovide, Brave and Obsidian
(Chromium and Electron windows with their own IDs) group with native previews and badged
icons, and exiting from the tray gave every window its own ID back, Explorer windows
returning to the pinned File Explorer button. Killing WindowTabs leaves windows on their
group's button until they close.

## Clicks

The button belongs to Windows, which tells no app about clicks on it. A click on a
button with several windows opens the preview list, and while it is open no window can
come to the front: `SetForegroundWindow` fails from WindowTabs, from the process that
sent the click, and after `AttachThreadInput` to the list's thread. So the mouse hook
takes left clicks on a group's button itself and brings the group forward, or minimizes
it when it was in front. It finds the button from a list of group buttons' bounds, kept
by a background thread with UI Automation while the pointer is over the taskbar; UI
Automation's point lookup stops at `Shell_TrayWnd` and does not enter the taskbar's XAML
island. Each button's `AutomationId` is `Appid: ` and the ID it stands for. Group buttons
can then no longer be dragged along the taskbar. Without this, the Windows option
`LastActiveClick` (HKCU `...\Explorer\Advanced`) makes every multi-window button bring up
its last active window, which for a group is its active tab.

## Still open

- **Apps with their own ID** (Chromium, Electron): whether they set it again later, for
  example on a profile switch, and so leave the group.
- **Pinned apps.** Grouped windows leave their pinned app's button, as with the proxies.
