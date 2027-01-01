# Rendering performance

See [Background timers](background-timers.md) for what keeps running when the
desktop is idle, how often it runs and what stops it.

## Startup stalls

The isolated startup comparison host is documented in
[`tests/StartupPerf/README.md`](../tests/StartupPerf/README.md). Its completion
measurement waits for work on each group STA; discovery's optimistic window list
alone does not mean native grouping has finished. Hidden-desktop comparisons do
not reproduce Explorer's visible taskbar workload or a debugger restart.

For a real startup, set `WINDOWTABS_STARTUP_TRACE` to an absolute JSONL output path,
or create `startup-trace.enabled` beside the executable before launching it. The
marker writes `startup-trace.jsonl` in the same directory and works with an existing
VSCode session. Remove the marker to disable it. Tracing records only phase names,
elapsed start times, durations and managed thread IDs for the first 15 seconds,
including group icon/owner work, taskbar registration/updates and preview printing.
It writes on a background timer which stops after 16 seconds. Concurrent or nested
durations must not be added together as elapsed startup time. In particular,
`filter.path` runs inside `filter.window` after inexpensive window checks.
Each `startup.mainGapMs` over 100 ms records the timestamp of the returning
timer tick and the interval since the preceding tick. Subtract the interval to
find overlapping work. A timer gap alone cannot establish input latency.

A real startup trace recorded 7,035 ms in `scan.group` during a 7,263 ms
initial scan, before the first group was created. Check the desktop lookup
when that phase dominates. The main thread now reads a cached snapshot.
A single in-flight worker query per window posts a refresh on completion.

Both automatic grouping paths require matching, known desktop IDs. After the
placement grace period an unresolved window gets its own group. It can join
a confirmed target later. The worker can use a registered current-desktop
anchor for a visible window without a direct ID. Preserve owner and cached
assignments and exclude cloaked windows from this fallback. See
[virtual desktops](architecture.md#virtual-desktops) for the full rules.

The [2026-11-22 baseline](performance/startup/2026-11-22-baseline.md) used an x86
fixture host. Compare runs with the same process bitness, workload and desktop.

## 64-bit baseline, 2026-12-19

Local measurements from the working tree based on `9b60734c`, with .NET Framework
4.8 and optimized builds with separate dependencies. Startup used the named rule
on a hidden desktop with 20 windows in 20 groups. Times are medians in ms.

| Taskbar icons | Runs | Interactive | Ready |
| --- | ---: | ---: | ---: |
| Separate, profiling off | 5 | 777.55 | 3026.41 |
| Combined, profiling off | 5 | 766.42 | 3154.76 |
| Separate, profiling on (includes first run) | 5 | 492.56 | 2235.00 |
| Combined, profiling on (existing profile) | 5 | 500.08 | 2316.15 |

A separate comparison used identical copies of the startup host with profiling
switched on for one copy. Both taskbar modes ran twice per block, with two
profiled blocks between two control blocks. Across both modes the eight control
runs took 786 ms to respond and 3144 ms to become ready. After the first run
created the profile, the seven remaining profiled runs took 525 ms and 2352 ms.
The median longest gap between main-thread timer callbacks rose from 262 ms to
406 ms. Measurement starts at the first response, which came earlier with a
profile. These figures describe the fixture, without sign-in or instance replacement.

The desktop app starts CLR profile optimization after taking the instance lock.
It keeps `startup.jitprofile` beside the settings file. Short-lived command-line
clients skip profiling. The profile can be regenerated and is optional on a
read-only drive. The performance host keeps its profile in its own output directory.

Sprite rendering used 300 samples per case with `-VerifyOwnership`. Two runs
matched on all 36 pixel hashes. These are the second run's median / p95 in ms.

| DPI | 1 tab | 10 tabs | 30 tabs |
| ---: | ---: | ---: | ---: |
| 96 | 0.404 / 0.759 | 3.177 / 5.381 | 6.939 / 10.799 |
| 144 | 0.527 / 1.063 | 4.692 / 7.826 | 9.540 / 13.440 |
| 192 | 1.026 / 1.765 | 7.489 / 10.646 | 11.738 / 20.922 |

## Run and compare

On Windows with the .NET SDK and .NET Framework 4.8:

```powershell
# Run on the baseline revision.
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Label before -VerifyOwnership

# Repeat after the change.
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Label after -VerifyOwnership

powershell -NoProfile -ExecutionPolicy Bypass -File tests/Compare-RenderingPerf.ps1 -Before tests/Debug/performance/before/results.json -After tests/Debug/performance/after/results.json
```

The runner builds optimized Release production code with static linking disabled
so a separate F# host can reference the public types. This is not the packaged
Release EXE. Each label preserves its own binaries and JSON/logs under the ignored
`tests/Debug/performance/` directory; reusing a label overwrites that run.
`-ForceGc` models the old collection after disposing each rendered strip. It is
not a production setting. Running that switch on new code isolates the collection
cost, not the complete old implementation.

The STA host measures render/dispose and hit testing separately for 1, 10 and 30
tabs at 96, 144 and 192 DPI. It warms each scenario for 20 operations, then times
300 operations by default (`-Iterations` changes this). Render samples rotate the
hovered close button. Width is capped at 1800 logical pixels, so larger groups
have narrower tabs. Hit samples visit the first 300 physical x coordinates by
default, not the entire strip. This is a fixed reproducible workload, not a
representative distribution of mouse movement.

Add `-Glass` to a sprite run to compare each solid strip with its glass
equivalent in the same process. Cases ending in `-glass` sample a synthetic
wallpaper prepared before timing. They include texture generation, drawing
and disposal at the default blur radius and tint opacity. They never read
the Windows wallpaper. Compare runs with the same flags and iteration count.

Reports include median/p95/p99 wall time, process CPU time, generation 0/1/2
collection counts, and GDI/USER/handle/private-byte deltas. Collection before and
after each scenario is outside timing; the explicit per-render collection is
inside timing when requested. Private-byte deltas include managed heap and native
allocator retention and do not by themselves demonstrate a leak. GDI counters
do not account for every GDI+ allocation. This harness does not measure bytes
allocated per operation.

Thirty-six pixel hashes cover both tab directions and normal/hovered states in
the nine configurations. Comparison fails if pixels differ. Ownership checks
verify compositing, ownership of returned images, temporary bitmap disposal on
hits and misses, and cleanup when nested rendering fails. Keep these separate
from hardware-sensitive timing thresholds; no timing gate is imposed in CI.

For repeated measurements, reuse the saved binaries in fresh processes, alternate
before/after, and keep the desktop workload stable. For example, from each saved
output directory, `RenderingPerf.exe repeat-1.json False 300` repeats the
sprite benchmark without forced collection. Repeat at least three times. Do not run UI tests,
coverage instrumentation or builds concurrently with timed runs.

## Popup first paint

The dark-mode white-flash report led to a separate first-show change: initialize
the task-switcher list and form palette before HWND creation, select its first
item before showing, prepare the shadow while hidden, and synchronously paint
before returning from show. Choice dropdowns and the task-switcher form use
`WS_EX_COMPOSITED` to buffer their child HWNDs together with the popup background;
per-control double buffering alone does not cover the complete subtree. See
[Microsoft's composited-window documentation](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles).

`tests/Run-Tests.ps1 -Suites PopupRendering -Repeat 3` checks dark/light/dark
initialization, native WM_PAINT theme state, painting before Show returns, native
compositing styles, output pixels and repeated open/close cycles. It is also part
of the default regression suite. These off-screen checks do not record actual
DWM presentation or prove an intermittent visible flash is eliminated on every
desktop. Repeated first opens and Alt+Tab holds on the user's display remain the
manual confirmation. No system-wide animation or theme settings are changed.

## Tab movement and interaction

Use `-Native` with distinct labels on both revisions to include hit testing,
layered-window uploads and shadows. The host sends mouse messages to
off-screen windows. It excludes input delivery and final display presentation.
Native reports contain no pixel hashes. Use `-CommonScenarios` on the comparison
only when the native reports have different sets of scenarios.

The `native-cross-tab-title-tip` case jumps between five long titles at 96 and
144 DPI with window previews off. The `native-cross-tab-title-tip-sweep` case
sends ten mouse moves per crossing to include the icon and other parts of the
tab along the way. Both check that the tip follows each tab before timing.
One iteration crosses to the next tab and paints its tip. Compare CPU time
per crossing (`cpuMs / iterations`), median and p95 against the same case on
the other build. The short-title `native-cross-tab-mousemove` case is a
control for the strip redraw.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Label interaction-before -Native
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Label interaction-after -Native
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Compare-RenderingPerf.ps1 -Before tests/Debug/performance/interaction-before/results.json -After tests/Debug/performance/interaction-after/results.json
```

`TabInteraction` checks hover, selection, dragging and placement. Repeated
hover within one tab and unchanged attention or z-order can skip a redraw.
Leaving a row or a column whose tabs fit clears hover without starting the
scrollbar timer. To check for delayed repaints, count frames after the leave
message returns and let the message loop run for a full second. An overflowing
column should still animate its scrollbar.
A position-only move reuses the strip and shadow pixels. A resize hides
the strip until the move-size loop finishes. Check activation and recovery
from an externally hidden popup separately.

Use `-Native -Glass` on both builds for a five-tab comparison at 96 and
144 DPI. The cases cover caption drags (`window-drag`), plain position
notifications (`window-move`), reordering a tab (`tab-slide`) and crossing
tabs with the pointer. The synthetic wallpaper covers the off-screen strip.
On supported desktops Windows blurs the live backdrop beneath the foreground.
The strip reuses the composition visuals and hit mask until the shape changes.
Timings include foreground upload, any mask changes and shadow work. They
exclude the compositor's presentation time. Check moving and stationary
strips on the same Windows build with the same transparency settings.

During a title-bar move, the row keeps its horizontal layout and hover button
margin until release or a change of size or edge. On release, centred tabs ease
over 180 ms to the part of the frame visible in the monitor work area. Grabbing
the window again freezes the current frame. A row that moved inside
waits for eight extra logical pixels of clearance before moving outside again
during the drag. Releasing the window removes this margin immediately.

While a merge preview represents the moving group, the source hides its layered
row and restores it at the latest position. Changes to its contents cause a
fresh paint on return. A border that changes shape over the target can keep
one hidden alternate frame until the drag ends.
A title bar drag caches up to four row bitmaps across all destinations.
The displayed row stays in the cache even if earlier requests arrive late.
Revisiting an evicted gap requests a fresh row from the destination.
For whole groups the preview slides the carried tabs together and moves their
neighbours over 180 ms.
Only the preview updates during the transition, with no per-frame calls into
the groups. Both transitions respect the Windows animation preference.

## Capture and visible content

To run the controlled probe without capturing personal application windows:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/Run-Tests.ps1 -Suites PrintWindowProbe"
```

`PrintWindowHelper` is a separate bounded process with a nonactivating off-screen
form. The probe records actual API duration/status and the delay of a queued UI
callback, then sends a direct slow `WM_PRINT` as a separate response-delay control.
No drawing DC is passed across processes for that control. Both parent and child
cleanup must complete successfully. The helper has a 30-second lifetime limit,
and the parent terminates only its own helper if orderly shutdown fails.

Check the API success flag. A grey fallback bitmap is a failed capture.
A delayed `WM_PRINT` response does not imply the production API uses that
message on every version of Windows.

The opt-in `Run-DesktopLatency.ps1` driver runs the shipped Release entry point
with temporary settings and real Edge app windows, using a separate browser
profile and three local pages. It sends native mouse clicks, verifies the exact
expected tab's foreground HWND and strip owner, then checks a visible 3 x 3
desktop pixel patch against that page's colour. It does not use PrintWindow.
Cursor movement and its 20 ms settling delay happen before timing starts;
polling/capture overhead remains included. These are observed content-visibility
bounds, not photon latency or a proof that the whole frame has finished painting.

Run this on a dedicated interactive desktop only when real input is requested.

## Grouped operations

Activation takes a single z-order snapshot for the group. Placement skips
unchanged bounds to avoid sending redundant messages to applications.

Adding a window batches its initial tab information, insertion and final stacking
order into one strip update. Keep that update open until the group's listeners
have run. An icon arriving asynchronously can still trigger a later paint.

Follower movement, maximization, drag hiding and minimize/restore submit
immutable requests to a shared queue with a worker limit of four to sixteen,
depending on processor count. Windows on the same UI thread take turns, so
opening more documents in one application does not fill its message queue
with concurrent placements. Each HWND retains only its latest pending state.
A transfer invalidates the previous owner's requests. Removing a window drops
queued work immediately, even when other workers are busy. Generation checks
prevent an obsolete move from issuing its second placement call.
Workers check PID/thread identity and never access
group cells or services. Normal movement preserves snapped bounds, and maximized
cross-monitor movement still moves before applying placement.

Minimize and restore notifications acknowledge propagated requests. A native
call in progress must finish before the next placement of that HWND.
Foreground and z-order calls still run on the group STA.

For full timing samples, run the following from PowerShell at the repository
root. The environment variable is scoped to the child process.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -Command '$env:WINDOWTABS_GROUP_BENCHMARKS=1; & ./tests/Run-Tests.ps1 -Suites GroupOperations'
```

`GroupOperations` measures dispatch, subsequent work queued to the group
and completion of native placement separately. Each sample waits for the
previous placement to finish. The 2026-10-04 off-screen control used 21
windows and five samples per handler delay.

| Foreign handler delay | Dispatch median ms | Queued group work median ms | Placement completion median ms |
| --- | ---: | ---: | ---: |
| 0 ms | 0.490 | 0.496 | 186.006 |
| 50 ms | 0.513 | 0.519 | 311.410 |
| 100 ms | 0.454 | 0.460 | 405.052 |

A responsive group can still have windows in flight. None of these three
measurements includes the final frame presented by DWM. Treat the table
as a historical comparison on one machine, not a CI timing threshold.

## Settings window pages

`SettingsPage` now holds its panels' layout while it is built, while WinForms rescales
it and while it is hidden after a rescale; it is laid out widths-first then
heights-first in one pass each. A new page is themed and laid out before it has
windows. See [architecture](architecture.md#dpi-and-stress-verification) for the rules.

Run on each revision with the corresponding label. Settings mode cannot
be combined with `-Native`, `-ForceGc` or `-VerifyOwnership`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Settings -Label settings-before -Iterations 100 -TimeoutSeconds 1800
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-RenderingPerf.ps1 -Settings -Label settings-after -Iterations 100 -TimeoutSeconds 1800
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Compare-RenderingPerf.ps1 -Before tests/Debug/performance/settings-before/results.json -After tests/Debug/performance/settings-after/results.json
```

Settings mode uses isolated settings and off-screen controls. It times
opening General, building Appearance and Shortcuts, revisiting a built page,
and synthetic DPI changes between 120 and 96 DPI. Inspect the saved PNGs
if the pixel comparison fails.

On 2026-12-20 the 64-bit off-screen host measured the following times at
120 DPI, with 20 warmups and 100 samples per scenario. The three pages were
General, Appearance and Shortcuts.

| Operation | Median (ms) | p95 (ms) |
| --- | ---: | ---: |
| Open General | 108.5 | 164.5 |
| First visit to Appearance | 296.8 | 425.8 |
| First visit to Shortcuts | 187.0 | 259.4 |
| Switch between built pages | 2.1 | 4.3 |
| Rescale once after visiting all three pages | 607.4 | 979.0 |
| Rescale repeatedly without revisiting hidden pages | 885.9 | 1078.0 |

A separate probe timed synchronous `WM_NULL` replies on the same UI thread
during a single simulated move from 120 to 96 DPI. After one warmup, the
median of six waits was 243 ms with General alone and 626 ms with all three
pages built and General visible. Most of the elapsed time fell between
the form's `DpiChanged` and `Rescaled` handlers. These synthetic messages
measure responsiveness during scaling, without measuring keyboard hook latency.

## Main thread responsiveness and resident resources, 2026-12-20

A temporary 64-bit Release host ran on a hidden desktop twice per taskbar
mode. It started with 20 fixture windows, combined three into a group, then
opened 12 more individually. It supplied the shell creation notification for
each new window and simulated reordering through the strip's drag target.
A worker sent a synchronous `WM_NULL` to a hidden main-thread form 4 ms after
each reply. These are pooled message waits during each phase, including the
time between actions. They do not measure input-to-paint latency.

| Phase | Actions | Message samples | p95 (ms) | Max (ms) |
| --- | ---: | ---: | ---: | ---: |
| Switch tabs | 144 | 1038 | 3.1 | 7.8 |
| Switch between groups | 96 | 682 | 2.0 | 11.0 |
| Open a window | 48 | 900 | 1.5 | 6.2 |
| Drag within one strip | 32 | 855 | 2.1 | 12.1 |
| Release the tab | 32 | 390 | 17.4 | 31.8 |

All 144 tab selections and 32 reorders took effect. No scans ran during
movement. Before the change, each release triggered one synchronous full
scan of 32 windows in 30 groups, with a median of 21.2 ms and a maximum
of 31.3 ms.

Repeating this fixture with the in-strip release path gave 32 successful
reorders and zero scans on release. Across 372 release-phase messages the
p95 was 9.3 ms and the maximum was 15.4 ms. The fixture calls the strip and
desktop callbacks directly. GroupOperations separately checks that the
controller distinguishes an uninterrupted drag from a tab that leaves
and returns.

When switching between three separate groups about every 105 ms, the target
ranked first among their windows at the next check in 79 of 96 cases. Spacing
requests about 300 ms apart gave 48 of 48 at both 105 ms and 300 ms. During
that follow-up Windows rejected all foreground activation attempts on the
hidden desktop, including retries. Stacking order alone cannot confirm focus
or predict the time to switch on the interactive desktop.

On the regular desktop the Release process managed 56 windows in 30 groups.
Sampling once per second for 90 seconds after startup showed average CPU
use of 0.086% across 28 logical processors. Over the final 45 seconds it used
0.015% (0.42% of one logical processor), with 96.5 MiB private bytes, a
230.5 MiB working set and 1247–1248 handles. The working set includes shared
pages. This short observation cannot establish long-term memory trends.

### Memory by group count

A separate Release host on a hidden desktop used one external WinForms
process for all test windows. Each size started in a fresh host. The 30-window
host then moved all windows into one existing group. Each row shows medians
in MiB from four runs, two per taskbar mode. The host waited 2.5 seconds
after placement and collected garbage before taking each reading. Only the
test host ran a forced collection. No preview images were cached.

| Windows | Groups | Private bytes | Private working set | Live managed | Committed .NET heap | Thread stacks |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 1 | 40.4 | 23.1 | 4.2 | 7.6 | 0.6 |
| 10 | 10 | 49.7 | 31.4 | 5.1 | 10.7 | 2.0 |
| 30 | 30 | 67.5 | 45.6 | 6.9 | 18.2 | 3.2 |
| 30 | 1 | 60.5 | 39.8 | 4.5 | 17.1 | 1.6 |

Adding 29 windows with their own groups cost about 27 MiB of private
memory. With the same 30 windows, combining the groups released a median
of 6.5 MiB of private memory and 29 threads across paired observations.
The managed heap kept much of its committed space. Live objects are part
of that heap. Per-window hooks and cached data also remain after grouping.

### Closing windows after a group transfer

A hidden-desktop Release probe moved 30 external WinForms windows from
30 groups to one group, then closed 29 windows and finally the last one.
It populated the search icon cache and marked a temporary off-screen position
for each window. It also saved a synthetic 600 × 400, four-byte-per-pixel
image per window in the Magic switcher cache, independently of the tab
preview cache. The probe inspected cache contents without reopening search
or the switcher. Both taskbar modes gave the same counts.

| Open windows | Watched windows | WinEvent hooks | Search icons | Off-screen positions | Magic previews |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 30 in separate groups, before populating caches | 30 | 246 | 0 | 0 | 0 |
| 30 in one group | 30 | 217 | 30 | 30 | 30 |
| 1 | 1 | 14 | 1 | 1 | 1 |
| 0 | 0 | 3 | 0 | 0 | 0 |

Previously all three caches retained 30 entries after closing the windows.
The Magic bitmaps alone accounted for 27.5 MiB of pixel data until the next
cache trim. This measures the test images, not a typical working set saving.
Window hooks already returned to the host's three global hooks. Search and
switcher consumers keep independent copies of images they are displaying.

## Idle memory: 2026-11-09

Reported against 2026.11.5: about 200 MB working set and 155 MB private bytes at idle,
46 threads, creeping up while watched. Measured on a Debug build, 64-bit, with N
single-window groups on a hidden desktop, after groups settled:

| Groups | Private | Working set | Live managed after a full GC |
|---:|---:|---:|---:|
| 1 | 37.9 MB | 63 MB | 2.4 MB |
| 10 | 49.2 MB | 76 MB | 5.4 MB |
| 30 | 68.3 MB | 95 MB | 14.1 MB |

So roughly 38 MB fixed (24 MB of it the CLR, WinForms and FSharp.Core before `Program`
starts) and about 1 MB, one STA thread and some 30 USER objects per group. In a real
session the GC committed about 44 MB for 18 MB of live objects, and looking up Store app
icons through `shell:AppsFolder` loads `Windows.UI.Xaml` and the state repository once.

The rest was the stand-in captures added in 2026.11.5 (`TabCaptures`): every tab of a
group with more than one tab kept its last picture as a 32-bit bitmap up to 800 pixels
on its long side, about 1.4 MB of native GDI+ memory the GC never sees, collected as
tabs came to the front. Forty kept captures of 1920×1080 windows added 56.8 MB of
private bytes. They are now kept as PNG: an 800×450 capture of a real desktop took
124 KB instead of 1,406 KB, with a 4.4 ms encode and a 2.6 ms decode, lossless, so
previews look the same. The same forty captures now add 2.5 MB. `TaskbarPreview`
checks that a kept capture is stored compressed.

Idle CPU on this machine was 0 ms over 15 seconds on every thread. A grouped console
window (`ConsoleWindowClass`, the default for cmd and PowerShell on Windows 10) hooked
its ten window events across the whole desktop, because the window reports its
client's process while conhost raises its events. A global `LOCATIONCHANGE` hook also
receives every cursor and caret move; one received about 110 events a second under
light use. A hook filtered to the conhost process (`NtQueryInformationProcess` with
`ProcessConsoleHostProcess` on the client) received every move and title change the
global hook did for that window, so console windows are now hooked there
(`Window.eventSource`); only a console whose conhost cannot be read is still hooked
globally. `Reliability` checks a real conhost window's hooks and that its move is heard.

### Watching resources

The Support overview refreshes once a second while visible. Enabling
`recordResources` records a sample every five seconds on the thread pool.
Only the group and tab counts need the main thread. History lives in
memory and is discarded when recording stops. The most recent hour retains
each sample. The 24-hour view stores minute averages for CPU and peaks for
the other readings.

The overview shows the private working set, falling back to the working set
when Windows cannot report the private portion separately. Its bar estimates
how that RAM is used. Only while the overview is open, `QueryWorkingSetEx`
checks private resident pages in recognized managed heap segments, compiled
code, writable image data and thread stacks. It queries page metadata without
reading the contents. The split within the resident heap estimates the shares
of managed objects, saved previews and reusable space. Unclassified pages
remain in Other. Closing or minimizing Settings stops this work.

Advanced diagnostics shows private committed bytes alongside managed memory.
Compare their trends with the overview's memory trend. Growth in retained
allocator space alone does not demonstrate a leak. Background history counts
threads by their stack guards but skips the per-page checks.

Watch `ResourceCounters` for saved tab pictures and event hooks, especially
hooks listening across the whole desktop. The troubleshooting report includes
current, lowest, highest and hour-old readings under `resourceHistory`.

## Grouped notification badges

Windows displays one application overlay at a time on a combined taskbar button.
Eligible windows temporarily share the proxy's AppID. After 520 ms the group
restores the borrowed taskbar style while keeping the native overlay registration.

Explorer can keep the previous badge until the proxy releases its overlay slot.
The group calls `SetOverlayIcon` with a null icon after registration, on a new
flash and every five seconds for silent changes. A 160 ms delay batches requests
and allows the application to publish its icon. The group stops both timers when
it loses its registered sources. WindowTabs leaves the count to Windows and
the application. Tab attention comes from shell flashes. No accessibility tree
or notification history is queried for badges.
