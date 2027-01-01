# Testing WindowTabs

## Local commands

Use Windows with .NET SDK 10 and .NET Framework 4.8. Native UI tests run
serially and require a desktop session. They run on a hidden desktop of their own,
because WinForms keeps dropdowns and tooltips on a screen even when the suite places
their owner off-screen; `-VisibleDesktop` runs them on the current desktop instead.
The test hosts load a separate build from `tests/Debug`. Like the app, the
regression, performance and smoke hosts run as AnyCPU (64-bit on 64-bit Windows).
Launching from any checkout replaces the current instance. If the user asks
to try each change, restart after each successful app build unless they ask
to skip it. Verify the app responds and notify the user. Run the relevant
suites in the background with isolated settings. Leave the foreground app
available throughout, including while a suite is queued.

Different checkouts can build test binaries at the same time. Each checkout
locks its own output from build through reporting so a second run there waits
before writing to the same files. Native suites and startup comparisons share
one Windows session lock. A busy runner prints what it is waiting for and
continues automatically when the lock is released. Ctrl+C cancels a queued run.
The timeout starts when each suite launches, after the build and any queue wait.
The default is 120 seconds, or 180 for `StartupGrouping` because it waits through
several real application launches and handoffs. Coverage runs allow 420 seconds
per suite. An explicit `-TimeoutSeconds` overrides all of these defaults.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-Tests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-Tests.ps1 -Coverage
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-Tests.ps1 -Suites GroupLifecycle -Repeat 10 -NoRetry
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Test-RunnerQueue.ps1
dotnet build WindowTabs.sln -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-ReleaseSmoke.ps1
```

`Test-RunnerQueue.ps1` checks both locks with a second PowerShell process.
Run it directly when changing the runner, outside the suites that hold the locks.

Coverage tools are pinned in `dotnet-tools.json`. Coverage runs instrument a
unique copy under `tests/coverage/<run-id>/instrumented`; normal binaries remain
unchanged. Only the application's WindowTabs and Win32 assemblies are measured,
with local source and source-visible branches. Third-party assemblies and test
hosts are excluded. HTML, Cobertura and a text summary are generated under
`tests/coverage/<run-id>/report`. F# sequence points, branches and generated code
mean that line percentages and AltCover's sequence-point percentages differ.
AltCover also instruments the per-character comparisons in settings search.
`SettingsTheme` checks both queries twice under coverage. Normal runs keep the
full 50 updates and the two-second limit. Both runs check each first result.

Set `WINDOWTABS_TEST_UI_CULTURE` to a culture such as `ko-KR` to run the suites with that display language while the app follows Windows.

With `WINDOWTABS_CHECK_THREADS=1` set, the suites and the app refuse a control touched
from a thread not its own, as WinForms does under a debugger; the suites pass with it, and a
run with it finds what a debugging session would stop at.

Each suite is still a standalone STA executable, not an individual test-case
runner. `tests/Debug/test-results.jsonl` records each attempt, exit code, timeout
status, execution time in milliseconds (`DurationMs`) and limit (`TimeoutSeconds`).
Process failures are not retried. A zero exit code also requires the final
`TEST_BODY_COMPLETE` marker, printed after the test body and cleanup checks.
Reports from failed or interrupted runs are partial.
Suites continue after a failure so the final run reports all observed failures.
Coverage is collected after each process exits to avoid losing later process data.
Optional `-MinimumLineCoverage` and `-MinimumBranchCoverage` percentages enforce
explicit gates; they require `-Coverage`. Empty coverage always fails. Thresholds
default to zero locally. Monthly coverage requires 50% lines and 50% branches;
this is not yet a changed-lines gate or an automatic comparison against the base
branch. The first complete local measurement on 2026-09-29 was 48.6% lines
(4351/8943) and 42.8% branches (1436/3349), with all seven suites passing on their
first attempt. The original native teardown failure was diagnosed and corrected
on 2026-09-30; see below. The floors were raised to 50% each on 2026-10-07 after
a complete local run reached 69.9% lines and 59.1% branches.

`-Suites` selects one or more suites (by default every suite in its list). `-Repeat` builds once
and runs fresh test processes for each round. `-NoRetry` remains accepted for old
commands but is no longer needed. Repeated runs include round numbers in filenames and JSON records. Use
the full default suite when evaluating the CI coverage floors.

`GroupOperations` runs all group sizes and checks on every run. Its dispatch
measurements normally use a warm-up and up to four repeats. Set
`WINDOWTABS_GROUP_BENCHMARKS=1` for the [full dispatch timing samples](performance.md#grouped-operations).

TagsAndFocus checks tag storage, rules, search, shortcut assignment and focus
transitions. Its native fixture opens ordinary windows in a separate process
on the runner's hidden desktop. It creates and toggles tags in one context menu,
checks name validation, keyboard and button submission, and verifies that the
hover highlight, draft and caret survive a toggle. It checks the first tag
editor in four languages at four DPI settings. The prompt and button must
fit without widening the menu, including when it opens to the left.
It checks the round menu markers and the searchable editor list. It exercises
the edit and delete buttons on filtered rows, cancellation by dragging off
a button, double clicks and immediate deletion from the details page. Back
preserves the selected tag and filter, including after a live color change.
Color changes must reach open tabs immediately and survive Esc, dismissal
and reopening. It also checks the unified tag list, repeated additions,
member removal, expanded tag search and removal on an inactive tab. It opens the switcher's context menu in all
four views, checks that tag dots refresh and omit the active scope,
compares the scope menus, cancels inline input, creates a tag from a
temporary mouse switcher and checks that deleting it restores normal Alt+Tab.
It checks that a left or right click on a tag dot reaches the tab, verifies each
monitor's mask and native stacking order, and adds and removes overlapping
selections through the focus bar and the tab's focus menu. It checks that each
group appears once, keeps the clicked tab in front and survives its closure.
It selects and clears multiple groups in a single open menu, checks that
manual selection leaves the Alt+Tab scope intact and tries a stale group
after its strip closes. The focus model checks that reselecting a merged
or split group keeps its remaining windows and overlapping tags removable.
The fixture checks the back button on filtered results and editor pages,
pinned applications, background placement, split groups and changes
between masking and minimizing. Mask checks cover exit menu placement,
Escape, a second press on another monitor, outside clicks and explicit exit.
The fixture checks quick add, toggle, timed and held peeks, releasing a
modifier, fade reversal, reduced motion and the floating handle. It checks
handle placement across DPIs, dragging from the six dots or the collapsed
handle, capture transfer, rollback on capture loss and one save per drop.
On multi-monitor hosts it drags the handle to a second display and checks
that it stays compact. It verifies menu direction and reminder placement.
It injects key states, hover events and window messages without moving
the desktop pointer. A controlled clock exercises pause, delayed ticks,
reminders and the end of a single Pomodoro. Tests compare the rendered
progress track lengths on the bar and the handle, including when paused.
They check progress and pause state across bar rebuilds, remaining time,
inline timer controls, the longest countdown, input, validation and
cancellation. They check the shared edge at
four DPI settings, the buffered background during reveal, native button
hit targets, cursor feedback and immediate expansion with reduced motion.
The suite verifies restoration when the last target closes or the
application exits. The native case skips on the interactive desktop so it
cannot minimize unrelated applications.

TagsAndFocus also checks the session-only Alt+Tab scope, including temporary
keyboard replacement, automatic rules, manual exclusions, empty tags,
overlapping tags and groups, optional focus following, title changes in
background windows, mask clicks and reset on deletion. The menu tests verify
that group names fit without a count column, unavailable groups stay hidden
unless selected, and single-window tags still show their count and remain
selectable. Header tests cover same-color tags, interleaved groups, narrow
layouts and native menu text rendering. They compare group icons with the
menu artwork at four DPI settings and check the position of each group
symbol. All four views must refresh without replacing the popup or shifting
its rows. Holding Enter during a refresh must toggle a tag only once.

PopupRendering checks forward and reverse navigation, search in all four
styles, unrestricted mouse gestures, candidate eligibility and loss of an
automatic tag before Alt release.

TabShadow compares tabs with zero to three tag dots at several scales,
widths and dock positions. It verifies that the dots stay in one column,
that icon and title positions stay fixed and that clicks reach the tab.
It checks that dots follow the background's drop in lightness on plain
and filled tabs, stay unchanged on lighter backgrounds and remain visible
on dark wood grain. WindowIcon checks that the center keeps its color at
the same dimming level across backgrounds and that the edge remains visible
on a matching surface.

GroupLifecycle exercises real, hidden helper HWNDs through the production desktop
and group STAs: add, duplicate add, queued remove-then-add, reorder, cross-group transfer, removal after
HWND destruction and ungrouping without closing application windows. Its duplicate
add assertion reproduced and now guards against duplicate entries in the desktop
snapshot. These are API-driven integration tests; they do not simulate mouse input
or assert foreground activation. Ten fresh-process runs passed with retries disabled.

Test hosts print remaining native window classes after managed cleanup and before
`TEST_BODY_COMPLETE`, without window titles. Framework windows alone are not proof
of a leak; the specific menu hook identified in the dump is checked separately.

The Release smoke test copies only the shipped EXE into an
isolated directory, then uses a separate Framework STA host to check type loading,
external dependencies, icon decoding, theme behavior and real control rendering.
The host initializes SystemEvents like production and registers a standalone
settings service in the staging directory before painting. UI exceptions use
`ThrowException` so a WinForms error dialog cannot be dismissed into a false pass.
A second process injects a paint exception through `DrawToBitmap`; the runner
requires a nonzero exit, the expected error and no PASS marker. Expected-failure
logs are named separately from the normal smoke logs.
It does **not** run the application's entry point or verify grouping, tray menus,
dragging, shortcuts or user settings. Those need a separate end-to-end harness.

## CI execution time

CI runs Release build/smoke checks and four groups of Debug regression tests in
parallel on separate runners. The final build check requires Release and every
regression group to succeed. A failing group does not cancel the other groups.
Each group uploads its own diagnostics. The [shared workflow](../.github/workflows/regressions.yml)
uses `tests/Run-Tests.ps1 -ListGroups` to distribute all 18 default suites across
four runners. The script checks for missing, duplicate and extra suites before
the jobs start. `GroupOperations` and `PrintWindowProbe` share
one runner so it builds their helper executable only once.

`StartupGrouping` exercises the chooser with the production 3 s handoff period.
Shorter fixtures use an 800 ms handoff period and a 500 ms workspace settling
period. The 200 ms polling interval and the final membership check stay the same.

Each job caches downloaded NuGet packages; each regression group restores the shared test-host
dependencies once, and the Release job reuses its exe when compiling the desktop driver.
Interactive desktop E2E still builds its own isolated Release copy. Native suites
remain serial within each runner.
Push and pull request builds run without
coverage instrumentation. The Monthly coverage workflow measures the full suite
on the default branch at 08:00 China Standard Time on the first day of each month,
enforces 50% line/branch coverage floors, and retains its reports for 90 days.
It can also be triggered manually. The [release workflow](../.github/workflows/release.yml)
uses the same regression workflow as PR builds without coverage instrumentation.
Its Full desktop E2E starts after the Release
build and smoke checks, in parallel with any remaining regression groups. Creating
the release draft requires the build, every regression group and Full E2E to pass.
The first cache miss still downloads dependencies; compare warm runs when measuring
the improvement.

## Split view on the real desktop

`SplitViewDesktop` is opt-in and not in the default list: it moves the real pointer, so it
needs an unlocked desktop left idle for about a minute, and fails as soon as anyone else moves
the pointer.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/Run-Tests.ps1 -Suites SplitViewDesktop -VisibleDesktop"
```

It runs its own group in the test process with windows kept out of the taskbar and Alt+Tab, so
a WindowTabs already running leaves them alone. It drives Windows' own move-size loops through
the empty pane's edges, a pane window's edge and the divider, and records for every step how
long the dragged edge trailed the pointer and how long the other pane took to follow. It also
checks the panes meet, the tabs stay over both panes after clicks, the tabs behind come back
after a drag, and the empty pane's frame colour. One pass sits beside a window that spends 40ms
on each resize, and one beside a window of another process, clicked first so that it is raised,
as a slow app such as Explorer is in use.

## Comparing off-screen placement with shared frames

The global **Keep inactive windows off-screen** option defaults to off.
`SettingsTheme` checks the default. `CommandPalette` checks both switch values,
the group override and resets. `GroupLifecycle` checks native window placement
on a hidden desktop, including three-window switching and recovery.

For a compatibility trial, use a dedicated interactive session. Compare the
same build with the setting off and on, then repeat in reverse order. Use new
groups of resizable windows with **Keep each window’s size and position** off.
That option and fixed-size windows can already move inactive windows off screen.
Confirm the effective group setting before each run.

- Run the [real application scenarios](desktop-e2e.md#manual-real-application-scenario)
  with Explorer, Notepad and Windows Terminal. Include a Chromium browser and
  an Electron app in manual switching and taskbar preview checks. Record app
  versions, Windows build, monitor scaling and whether taskbar icons are combined.
- Switch rapidly, maximize and restore, cancel a tab drag and move the group
  between monitors with different scaling. Check the selected window, focus,
  title bar access, previews and any blank frames. Compare median and p95 time
  from selection to visible content. The desktop latency runner writes its own
  settings, so set `keepInactiveOffScreen` explicitly in its fixture for each run.
- Ungroup, exit normally and restart. In a disposable session, also interrupt
  WindowTabs with a background tab off screen and restart it. Check that every
  window is reachable when selected and that reopening each app restores it on
  a connected display.

Investigate any lost window, wrong focus, stale preview or repeatable switching
slowdown before considering a default change. Record which cases were tested on
real applications separately from the hidden-desktop results.

## Remaining coverage plan

The separate [desktop E2E suite](desktop-e2e.md) exercises the actual Release
entry point, real mouse drag grouping, frequent foreground switching, maximized
tabs, closing the active window, tray-menu exit and restart. It requires an idle
interactive desktop and is not part of the focus-safe default suite.
GitHub's separate **Desktop E2E Hosted** workflow runs Full on pull requests
using an isolated `windows-2022` VM, verifying exit/restart and 1,320 switches
like the release does; Quick remains a manual choice. See the linked E2E guide
for diagnostics, activation requirements and remaining limitations.

| Risk | Existing evidence | Next validation |
| --- | --- | --- |
| Persistence and recovery | Architecture, Reliability | Generated malformed data, interrupted writes |
| Threads and resource ownership | Architecture, Reliability, menu-hook teardown guard | Randomized event ordering, broader shutdown scenarios |
| Settings and visuals | SettingsTheme, TabThemes, SettingsEditors | Reviewed screenshot baselines per DPI/theme/language |
| DPI | DpiLayout message transitions, settings page layout passes | Physical mixed-monitor movement and docking |
| Release packaging | Isolated assembly smoke; desktop E2E startup, exit and restart | UI-driven settings edits and import-triggered restart |
| Window grouping | GroupLifecycle plus desktop E2E drag/focus on foreign helper HWNDs | Third-party application scenarios, drag-out and cancellation |
| Split view | SplitView pure model: geometry, commands, parking, placement plans; GroupOperations native pair placement | Drag transactions, native resize reconciliation, third-party applications |
| Frequent tab switching | Desktop E2E clicks, numeric and next/previous shortcuts, maximized/closed tabs; deterministic stale-focus and Ctrl snapshot checks | Mixed-monitor switching, minimize/restore, prolonged soak |
| Command palette | CommandPalette: every command with a tab in front and with none, every action chosen, searched for in each language and given a key, and the palette driven | Real key presses through the global hotkeys, command lines against a running copy |
| Long-running desktop | Short resource-cycle tests | Multi-hour soak, sleep/resume, Explorer restart |

Establish a repeatable coverage baseline before increasing thresholds. Prioritize
uncovered failure paths and core behavior rather than removing hard-to-test code
from the denominator. Candidate future targets are 90% line / 85% branch coverage
for pure core logic and 90% changed-line coverage, with reviewed exceptions.
Neither percentage proves correctness. Each fixed defect should get a reproducing
regression assertion. Real desktop E2E should use isolated test accounts/settings
and deterministic helper windows before adding third-party application scenarios.

## Native test teardown

Run each suite through `TestInit.run main`. It enables visual styles, starts a
WinForms message loop, runs the body once on Idle and propagates failures.
Calling `DoEvents` alone can leave WinForms' hosted menu hook installed. A
callback during CLR shutdown caused intermittent crashes in SettingsEditors.
TestEntry checks the hook before reporting completion and fails if the
private .NET Framework fields used for that check change.

## Passive desktop sampling

[Measure-P1Scenario.ps1](../tests/Measure-P1Scenario.ps1) samples foreground,
capture, placement and resource counters without injecting input. Supply the
actual WindowTabs PID and any application PIDs. The collector writes metadata
and JSONL samples under ignored `tests/Debug/p1/`. It omits titles and paths.
For selection problems across permission levels, use the
[input isolation procedure](input-isolation-probe.md).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Measure-P1Scenario.ps1 -WindowTabsId 1234 -ApplicationIds 5678 -DurationSeconds 60 -IntervalMs 100 -Label native-alt-tab
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Measure-P1Scenario.ps1 -WindowTabsId 1234 -DurationSeconds 10800 -IntervalMs 5000 -Label lifecycle-soak -ResourcesOnly
```

Samples are sequential and may miss short events. A null counter means
unavailable. The CLR heap counter reflects the last collection. Process exit
or PID reuse fails the run and leaves partial evidence for inspection.
