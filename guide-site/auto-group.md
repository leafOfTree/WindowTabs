# Auto-group an app’s windows

Keep File Explorer windows together as you open them.

1. Open a File Explorer window. Right-click its WindowTabs tab and enable **Auto-group windows**.
2. Open another Explorer window. Its tab should join the existing Explorer group.
3. To stop collecting new windows, turn off the same option in the tab menu.

<RuleSettings mode="auto" page="App rules" :labels='["Name", "Tabs", "Auto-group"]' caption="In Settings → App rules, enable Tabs and Auto-group on the explorer.exe row." />

A matching [cross-app rule](./rules.md) takes priority. Other new windows use the app’s Auto-group setting.

With auto-grouping on, a new Explorer window looks first for an automatic Explorer group on the same virtual desktop. If there is none, it can join a manual group there that already contains Explorer. Changing the setting does not send existing windows back to a manual group.

<ProductDemo kind="auto-group" label="File Explorer windows join one group. The merge animation was added for illustration." />

## What’s next {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Group windows from different apps by rule</strong><span>Set a rule so windows from different apps join the same group.</span></a>
<a href="./edit.html"><strong>Edit groups</strong><span>Move windows between groups, then save your changes.</span></a>
</div>
