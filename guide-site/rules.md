# Group windows from different apps by rule

Set a rule so windows from different apps join the same group.

1. Open **Settings → App rules → Groups across apps**. Create a group and add the apps you want to collect.
2. If only some windows belong there, open the app’s menu in the group and set a title, window class or command-line condition.
3. Open a matching window and check its tab. If your rule matches a title, open a window with a title that doesn’t match. It should stay outside the group.

<RuleSettings mode="cross" page="App rules" :labels='["Groups across apps", "Add group", "Window title", "Window class", "Command line"]' caption="Choose Add group, then use + in the group row to add apps. Click an app in the row to choose which of its windows to include." />

<GuideDiagram kind="rule" caption="A title condition for Atlas collects both Atlas windows. Notes stays outside the group." />

## A window joined the wrong group {#troubleshooting}

- Windows from the same app keep joining? Right-click a tab and check **Auto-group windows**.
- Windows from different apps keep joining? In **Settings → App rules**, check the cross-app rules and the remembered manual groups below them.
- After changing a rule, open another window to test it. To separate a window now, drag its tab out.

## What’s next {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Save and restore a workspace</strong><span>Return to a saved arrangement of groups and windows.</span></a>
<a href="./edit.html"><strong>Edit groups</strong><span>Move windows between groups, then save your changes.</span></a>
</div>
