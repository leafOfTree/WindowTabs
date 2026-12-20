---
description: Return to a saved arrangement of groups and windows.
---

# Save and restore a workspace

A workspace saves your window groups, positions and split views. It includes ungrouped windows by default. To save just the groups, turn off **Include ungrouped windows** in the command palette.

1. Arrange the windows, then run **Save workspace** in the [command palette](./palette.md). WindowTabs saves the layout and assigns it a name.
2. Run **Restore workspace** to return to the workspace you most recently saved or restored.
3. To choose a specific layout, run **Restore workspace…** and select its name.

<GuideDiagram kind="workspace" caption="A and B were saved together on the left, with C on the right. After the three windows are separated and moved, restoring puts them back in the same groups and positions." />

## If a window is missing {#missing}

To restore a workspace or just one of its groups, select it in **Settings → Workspaces** and click **Restore selected**. By default, WindowTabs tries to start the app for each missing window and checks again. Turn off **Auto-launch missing apps** to skip this step during manual restores. If the results still list missing windows, open them yourself and try again.

## Pick up after signing in {#sign-in}

Restoring the previous session is off by default. In **Settings → General**, turn on **Start with Windows**. Under **Restore the last session after sign-in**, choose **Open windows only** or **Also reopen closed apps**. The session tracks grouped windows only and is saved separately from your workspaces.

## Manage several workspaces {#manage}

In **Settings → Workspaces**, double-click a workspace name or hover over it and click the edit button. Give it a name you’ll recognize, such as *Writing*. To delete a saved layout, run **Delete workspace…** in the command palette. Check the name before selecting it. Selection deletes the layout immediately and leaves the windows open.

## Group templates {#templates}

To reopen the same apps and folders in tab order, go to **Settings → Workspaces**, click **Save group as template…** and choose a group. Next time, select the template and click **Launch new group**. Templates don’t include unsaved changes or app sessions.

## What’s next {#next}

<div class="guide-next">
<a href="./palette.html"><strong>Use the command palette</strong><span>Find settings and edit groups without opening each window’s menu.</span></a>
<a href="./shortcuts.html"><strong>Keyboard shortcuts</strong><span>Look up the default keys or assign your own.</span></a>
</div>
