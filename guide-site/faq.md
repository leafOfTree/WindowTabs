# Common questions

## Why is a window missing its tab bar?

Move the pointer to the edge where the tabs usually appear to check [auto-hide](./appearance.md#troubleshooting). If nothing appears, check that [tabs are enabled for the app](./app-tabs.md). Try a regular window. Dialog boxes do not get tabs.

## Why does dropping something have no effect?

To group windows, drag the **WindowTabs tab above the window** onto another window’s tab bar. To [split a window](./split.md#drag), hold the tab just inside the window edge until the preview expands, then release. If you’re dragging a file, check whether the receiving app is running as administrator. Windows blocks file drops from an app running with normal permissions into an elevated app.

## Why does a tab group still have several taskbar buttons? {#taskbar-buttons}

Check that [taskbar icons are combined](./taskbar.md) for this group. If they are, check whether WindowTabs and the grouped apps are running with the same privileges. For example, if only WindowTabs is running as administrator, quit it and start it normally. [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## How can I use gestures only in File Explorer and keep right-drag in other apps? {#explorer-gestures}

In [gesture settings](./gestures.md), turn off **Everywhere**. Add your gestures to File Explorer (`explorer.exe`) and leave only that app enabled. If you only need right-drag in Photoshop, keep Everywhere on and turn off the Photoshop entry instead. [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## How do I keep Ctrl+number shortcuts for my app? {#number-shortcuts}

Switch to the app that needs those keys. Open the [command palette](./palette.md) and turn off **Switch tabs by number in this app**. You can still use numbered tab shortcuts in other apps. [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Other questions

[A shortcut doesn’t work](./shortcuts.md#troubleshooting) · [Windows are missing after restoring a workspace](./workspace.md)

## Still need help?

Open **Settings → Support**. Under **Troubleshooting report**, choose **Copy report as JSON**. Attach it to a [GitHub issue](https://github.com/leafOfTree/WindowTabs/issues) and describe the steps you took, what you expected and what actually happened.
