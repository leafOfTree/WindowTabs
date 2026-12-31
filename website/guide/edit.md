---
description: Move windows between groups, then save your changes.
---

# Edit groups

1. Open the [command palette](./palette.md) and run **Edit groups…**. Each row represents a group. Windows outside those groups appear under **Not grouped**.
2. Drag a tab to another row’s tab bar to join that group, or drop it on **New group** to start a group. To merge two groups, drag one row by its empty space onto the other.
3. Check each row, then select **Save** or press **Ctrl+S** to apply your changes.

<GuideScreenshot kind="edit" caption="Each row is a group. Each tab in the row represents one window." />

If tabs are off for an app, you can still add a window from that app temporarily. Its app rules stay unchanged. The window won’t rejoin the group when WindowTabs restarts.

<GuideDiagram kind="edit" caption="Drop the highlighted tab into the outlined slot on the other group’s tab bar." />

<GuideDiagram kind="merge-rows" caption="Press and hold the blank space to the right of A and B. Drag to the highlighted row containing C and D, then release. Both A and B join that group." />

## Move a window or group to another desktop {#desktops}

On supported versions of Windows, desktop tabs appear below the toolbar. The underline marks your current Windows desktop. The highlighted tab shows the page you're editing. Overlapping windows mark the group count. If there are only ungrouped windows, a single window icon shows how many. An empty desktop shows only its name.

Scroll over the bar to see more tabs without switching desktops. Click **+** to create a desktop. To remove one, right-click its tab and choose **Delete desktop**. Windows removes the desktop without asking for confirmation and moves its open windows to a neighboring desktop. Changes take effect immediately in Windows and keep your unsaved group edits. You can’t remove the last desktop.

On supported versions of Windows 11, double-click a desktop name to edit it. To rename a desktop without switching to it, right-click its tab and choose **Rename…**. Press **Enter** to rename the desktop in Windows immediately or **Esc** to cancel.

1. Each tab shows up to three app icons. An ellipsis means more apps are open. Click a tab to switch desktops. The editor stays in place when Windows supports pinning it. Press **Ctrl+Tab** to browse pages without switching desktops.
2. Drag a window tab onto another desktop tab to move just that window. To move a whole group, drag the row by its empty space. You can also right-click the row and choose **Move entire group to desktop**. Empty desktops work too.
3. The source page stays open. Check the destination, press **Ctrl+Z** to undo, or **Save** to apply edits on all pages. **Cancel** discards the whole draft.

Dragging a group moves the windows currently in its row, including any you just added. Windows must be able to move every member. A window shown on all desktops, a permission mismatch or an unavailable desktop can prevent the move. Use **Win+Tab** to create or switch desktops, or to check placement after an interrupted move. On unsupported Windows versions, you can still edit the current desktop.

## Organize stacks {#stacks}

Click the stack button (the count and arrow on the left of the tab) to show the tabs inline, even for a dropdown. Open two stacks, then drag a tab to the exact position you want in the other stack. To move them all, right-click the stack button and choose **Merge into another stack**. Choose **Save** to apply your changes. Expanding a stack here leaves its desktop view unchanged.

## Separate, ungroup or close?

- To separate one window, right-click its tab and choose **New group**. For a temporary tab, choose **Ungroup** to return the window to **Not grouped**.
- To separate all the windows in a group, right-click an empty area of its row and choose **Ungroup**. The windows stay open.
- To close a window when you save, drag its tab to **Close on save**. To undo this before saving, right-click the tab there and choose **Keep open**.

## What’s next {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Group windows from different apps by rule</strong><span>Set a rule so windows from different apps join the same group.</span></a>
<a href="./workspace.html"><strong>Save and restore a workspace</strong><span>Return to a saved arrangement of groups and windows.</span></a>
</div>
