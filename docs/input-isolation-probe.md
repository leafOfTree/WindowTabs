# Mouse selection with elevated WindowTabs (#46)

The fix leaves the tab strip unowned when the application's integrity level
differs from WindowTabs, or its integrity cannot be read. Both reconciliation
and tab activation use this choice. Positioning still follows the application
window. Permission checks are cached for each HWND's group membership and
cleared on removal. Same-integrity windows retain their usual owners.

Combined taskbar proxies also share input queues through ownership. A group
containing an incompatible window keeps individual taskbar buttons; its saved
combine preference remains enabled. Compatible membership resumes combining.
Cloak/uncloak events reconcile strip visibility, since an unowned tool window
does not automatically follow its application's virtual desktop visibility.

Debug and Release use the same permission checks. Cross-thread ownership can
attach input queues across integrity levels. The probe records ownership and
capture to help diagnose selection failures without assuming their cause.

## Manual comparison

Build with `dotnet build WindowTabs.sln`. Open one ordinary-permission Notepad
with some text, and exit any existing WindowTabs from its tray menu.

Run the current build from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Start-InputIsolationProbe.ps1
```

Accept the UAC prompt. Enable Notepad tabs, keep combined taskbar icons disabled,
then hold the left mouse button and drag across several words. Repeat during the
45-second collection. Record whether selection works. To compare another
build, exit WindowTabs from the tray and supply its executable path and a label:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Start-InputIsolationProbe.ps1 -ExecutablePath 'C:\path\to\comparison\WindowTabs.exe' -Label comparison
```

Repeat the same selection with the same configuration. The launcher prints the log directory under
`tests/Debug/input-probe`. `metadata.json` records integrity RIDs (8192 = medium,
12288 = high). `samples.jsonl` records mouse-button state, foreground HWND,
per-window owner, and per-thread capture/focus/active HWNDs. Missing native query
results are null; a zero capture handle means a successful query found no capture.
Sampling at 50 ms may miss brief transitions. The collector does not inject input
or record document text. The app stays open when collection ends.

The launcher ignores background Notepad processes without a main window.
For multiple Notepad windows, or for Word, specify `-ApplicationId <PID>` in both commands.
The target application must remain at ordinary permissions. The collector must
run elevated to inspect the elevated WindowTabs process.

## Acceptance checks

- Drag across text in ordinary Notepad and Word with WindowTabs elevated.
  Verify continuous selection with combined taskbar icons both on and off.
  Confirm the selection by eye. Capture samples alone cannot prove which text
  was selected.
- Move a window into and out of a group with a different integrity level.
  Check that incompatible members keep individual taskbar buttons, and
  compatible groups resume combining when the saved preference allows it.
- Switch tabs, move and resize the window, minimize and restore it, then
  switch virtual desktops. The strip should follow the visible window and
  disappear with it.

The [hidden-desktop tests](testing.md) cover group behavior. Use the manual
comparison above for applications running at different integrity levels.
