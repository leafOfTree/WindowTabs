---
description: Set a rule so windows from different apps join the same group.
---

# Group windows from different apps by rule

1. Open **Settings → App rules → Groups across apps** and click **Add group**. Use the **+** button in the group’s row to add apps.
2. Each app starts with **All windows** selected. Click the app’s name to limit the rule to certain windows. Changes take effect immediately and can move windows that are already open. Groups you created by hand stay intact.

<GuideScreenshot kind="cross" caption="Clicking notepad.exe opens the list of conditions. All windows is currently selected for Notepad." />

For example, to group project windows, choose **Window title…**, select **Contains** and enter `Atlas`. Set the condition for each app you want to filter. Enter one value per line. Matching ignores case, and a match on any line is enough.

<GuideDiagram kind="rule" caption="A title condition for Atlas collects both Atlas windows. Notes stays outside the group." />

**Tab title…** uses the title on the tab, including a name you assigned. **Window class…** is useful if the window title changes often. **Command line…** checks only the launch arguments and skips the path to the program.

WindowTabs uses the first matching condition for the app. If none matches, it tries **All windows**, then [automatic grouping](./auto-group.md).

## A window joined the wrong group {#troubleshooting}

- Windows from the same app keep joining? Right-click a tab and check **Auto-group windows**.
- For windows from different apps, check the rules under **Groups across apps** and the list under **Groups created manually**. Use **Ungroup** to forget a manual group and separate its windows without closing them.
- After changing a rule, open another window to test it. To separate a window now, drag its tab out.

## What’s next {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Save and restore a workspace</strong><span>Return to a saved arrangement of groups and windows.</span></a>
<a href="./edit.html"><strong>Edit groups</strong><span>Move windows between groups, then save your changes.</span></a>
</div>
