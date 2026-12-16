---
description: Troubleshoot hidden tabs, drag and drop, taskbar buttons, gestures and shortcut conflicts.
---

# Common questions

## Why is a window missing its tab bar?

Move the pointer to the edge where the tabs usually appear to check [auto-hide](./appearance.md#troubleshooting). If nothing appears, check that [tabs are enabled for the app](./app-tabs.md). Try a regular window. Dialog boxes do not get tabs.

## Why does dropping something have no effect?

To group windows, drag a **WindowTabs tab** onto the other window’s tab bar. For [split view](./split.md#drag), drag the tab just inside the other window’s edge. Hold it still until the preview expands, then release. If a file won’t drop, check the apps’ permissions. Windows can block drops from a regular app into one running as administrator.

## Why does a tab group still have several taskbar buttons? {#taskbar-buttons}

Check that [taskbar icons are combined](./taskbar.md) for this group. If they are, check whether WindowTabs and the grouped apps are running with the same privileges. For example, if only WindowTabs is running as administrator, quit it and start it normally. [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## How can I use gestures only in File Explorer and keep right-drag in other apps? {#explorer-gestures}

Leave **Use gestures** on. In [gesture settings](./gestures.md), turn off **Everywhere**. Add your gestures to File Explorer (`explorer.exe`) and leave only that app enabled. If you only need right-drag in Photoshop, keep Everywhere on and turn off the Photoshop entry instead. [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## How do I keep Ctrl+number shortcuts for my app? {#number-shortcuts}

Switch to the app that needs those keys. Open the [command palette](./palette.md) and turn off **Switch tabs by number in this app**. You can still use numbered tab shortcuts in other apps. [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Other questions

[A shortcut doesn’t work](./shortcuts.md#troubleshooting) · [Windows are missing after restoring a workspace](./workspace.md#missing)

## Still need help?

Open **Settings → Support**, expand **Troubleshooting report** and select **Copy report as JSON**. Paste the report into a text editor and review it before sharing. When you [report the issue on GitHub](https://github.com/leafOfTree/WindowTabs/issues), include the relevant details, the steps to reproduce the problem, what you expected and what happened.
