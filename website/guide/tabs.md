---
description: Drag tabs into order and pin the ones you use most.
---

# Switch, reorder and pin tabs

Drag tabs into order and pin the ones you use most.

Click a tab to bring its window to the front. Scroll the mouse wheel over the tab bar to switch tabs.

By default, the `+` button appears when you move the pointer over the tab bar. Click it to open another window of the current app, or right-click it to add a window that’s already open.

To close a window, middle-click its tab. You can turn **Middle-click closes a tab** on or off under **Settings → Shortcuts**.

## Reorder tabs {#reorder}

Drag a tab along the bar to change its position. To move several tabs together, hold `Ctrl` and click each one, then drag any of the selected tabs.

To select a range, click the first tab, then hold `Shift` and click the last. Drag any selected tab to move them together.

<GuideDiagram kind="reorder" caption="Drag C left along the bar and release before B. The order becomes A, C, B." />

## Stack tabs within a group {#stacks}

Right-click a tab and open **Stack**. Choose **Stack by app (current app)** for just that app or **Stack by app (entire group)** for all apps in the group. Turning off the group option separates app stacks and keeps manually selected stacks together. To mix apps, hold `Ctrl`, select two or more tabs, then right-click one and choose **Stack → Stack selected tabs**.

The stack button on the left of the tab shows a count and an arrow. Click anywhere on the button to open or close the stack. In the **Stack** menu, choose **Dropdown list** or **Accordion** for this stack. An accordion opens to the right, or down on a side bar. The `+` button opens a new tab in the same stack.

<GuideDiagram kind="stack" caption="The count stays at 3. The arrow turns and a line connects A, B and C when the stack opens." />

When you scroll, a folded stack counts as one tab. With the stack open on the bar, scroll through its tabs in order. Use `Ctrl + scroll` to move the entire folded stack or just the active tab within an open stack.

Drag the stack button to move the whole stack. Drag a tab out to separate it. **Remove tab from stack** takes out one tab. **Dissolve this stack** separates every tab in that stack and keeps the windows open.

## Pin a tab {#pin}

Right-click a tab and choose **Pin tab**. Pinned tabs stay at the start of the group and remain open when you close tabs in bulk.

<GuideDiagram kind="pin" caption="Pinning C moves it ahead of the unpinned tabs A and B. A pushpin marks its new position." />

## Tell similar windows apart {#rename}

If two File Explorer tabs have the same title, select one and run **Rename tab** in the [command palette](./palette.md). Name it “Project”, then repeat for the other tab and name it “Reference”. Run **Reset tab name** to show the window title again.

<GuideDiagram kind="rename" :tab-names="['Folder', 'Project', 'Reference']" caption="The same two tabs before and after renaming. Choose Project or Reference to switch windows." />

To change the active tab’s color, run **Tab color…** in the palette. For groups you created manually or with a cross-app rule, you can also run **Remember tab color for this group** after choosing a color.

## What’s next {#next}

<div class="guide-next">
<a href="./edit.html"><strong>Edit groups</strong><span>Move windows between groups, then save your changes.</span></a>
<a href="./split.html"><strong>Work in split view</strong><span>Read one window while working in another.</span></a>
</div>
