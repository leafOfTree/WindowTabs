---
description: Choose any of the four window edges for the tab bar and adjust its style and visibility.
---

# Adjust the tab bar

## Position tabs {#position}

Right-click a WindowTabs tab and open **Position tabs**. Choose **Top** or **Bottom** for a row of tabs, or **Left** or **Right** for a column. Set the default under **Settings → General → Position tabs**.

You can also hold down the right mouse button on a tab and drag toward the middle of any window edge. When the bar moves to that edge, slide it along the edge to fine-tune its position, then release.

<GuideDiagram kind="position" caption="The same two tabs on each of the four edges of a window." />

## Show icons only {#icons}

Right-click a tab in the group and select **Show icons only**. Select it again to show titles.

<GuideDiagram kind="icons" caption="With titles hidden, the folder and note still have their own tabs." />

## Style, color and auto-hide {#style}

Choose a tab style in **Settings → Appearance**.

Automatic stacking is off by default. In Settings, use **Appearance → Tab bar → Stack tabs by app** to choose how to [stack tabs within a group](./tabs.md#stacks).

Right-click a tab and choose a color under **Tab color**. The menu stays open so you can decide where to reuse it.

- **Remember color for this title** applies to the same full title in any app.
- **Remember color if title contains…** matches part of the title across apps. For example, enter `Project A` to give an editor, browser and terminal the same color when their titles contain `Project A`. Both title options ignore case.
- **Remember color for this app** sets the default for that app.
- **Remember color for this group** is available for groups you create manually or with a cross-app rule.

You can also enter text for a window you plan to open later. If the current title doesn’t contain it, an info icon appears beside the hint. Press Enter to save anyway.

Choose **Tab color → Manage colors saved by title…** or search for **Manage colors saved by title** in the command palette. You can work with rules even when no matching windows are open.

- Click **+ Add**, choose **Contains** or **Exact match**, enter the text and pick a color. Click **Save** to apply the rule across apps.
- Click the pencil, double-click a row or select it and press Enter to edit. Saving keeps the rule in its original position. If a condition already exists, edit that rule to change its color.
- Click the trash icon or select a row and press Delete to remove the rule immediately.

If you rename a tab, both title options use your custom name. WindowTabs checks that name first and falls back to the original window title only if no rule matches. For example, a rule for `Project` in the custom name `Project Notes` wins even if the original window title has an exact match.

A color picked directly on a tab takes priority over title, group and app colors. For each name, an exact match wins over a partial match. If several **Contains** rules match, the longest text wins. For example, `Project A` takes priority over `Project`. For equal lengths, the first rule in the list wins.

Uncheck a **Remember** option to forget just that choice. **Clear color** removes the saved colors for the exact title, group and app. It leaves partial matches in place.

<GuideDiagram kind="colors" caption="The same two tab colors shown as fills and as stripes." />

Under **Settings → General → Auto-hide tabs**, choose when to hide the bar. The default is **Maximized**. For a window on its own, also check **Single-window hide style**.

To change this for just one group, right-click a WindowTabs tab in that group and choose **Auto-hide tabs**.

<GuideDiagram kind="reveal" caption="With auto-hide enabled, move the pointer to the window edge where the bar normally sits to reveal it." />

## Can’t see the tab bar? {#troubleshooting}

1. Move the pointer to the edge where the tabs usually appear. If the bar appears, check the auto-hide setting under **General**.
2. If the edge stays empty, open **Settings → App rules** from the tray and check that the app is allowed to show tabs.
3. Test a normal window of the same app. Dialog boxes do not get tabs.

## What’s next {#next}

<div class="guide-next">
<a href="./tabs.html"><strong>Switch, reorder and pin tabs</strong><span>Drag tabs into order and pin the ones you use most.</span></a>
<a href="./palette.html"><strong>Use the command palette</strong><span>Find settings and edit groups without opening each window’s menu.</span></a>
</div>
