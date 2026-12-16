---
description: Group new File Explorer windows automatically and see when a cross-app rule takes priority.
---

# Auto-group an app’s windows

1. Open File Explorer. In **Settings → App rules**, select **Auto-group** on the `explorer.exe` row. This also turns on **Tabs**. Enabling tabs alone keeps the windows separate unless a rule groups them.
2. Open a second File Explorer window on the same virtual desktop. A new tab inside File Explorer won’t trigger grouping. You can also turn grouping on or off by right-clicking a WindowTabs tab and choosing **Auto-group windows**.

<GuideScreenshot kind="auto" caption="File Explorer has both Tabs and Auto-group selected. Notepad has only Tabs selected." />

<ProductDemo kind="auto-group" label="File Explorer windows join one group. The merge animation was added for illustration." />

## Which group will a window join? {#priority}

1. After a restart, WindowTabs first tries to return windows that are still open to their previous groups. For new windows, a matching [cross-app rule](./rules.md) takes priority over automatic grouping.
2. With **Auto-group** on, other new windows join an automatic group for the same app on this virtual desktop. If none exists, the first window starts a new group. Groups you made by hand stay separate.
3. If a rule for **All windows** is active, the app’s row is unavailable. Your choices are preserved. To change them, narrow the rule to a condition such as a window title or disable the rule.

## What’s next {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Group windows from different apps by rule</strong><span>Set a rule so windows from different apps join the same group.</span></a>
<a href="./edit.html"><strong>Edit groups</strong><span>Move windows between groups, then save your changes.</span></a>
</div>
