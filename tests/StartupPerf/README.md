# Startup comparison

This standalone performance host starts 20 fixture windows on a hidden desktop,
then runs production discovery and waits for the group STAs to finish their queued
adds. It does not inject input or use the user's settings. Comparisons wait for
other comparisons and native test runs in the same Windows session to finish.

Build a host for each application snapshot, preserving each output directory:

```powershell
dotnet build tests/StartupPerf/StartupPerf.fsproj -p:BenchmarkAppDir=C:/path/to/app -p:OutDir=C:/path/to/probe/
powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/StartupPerf/Run-Comparison.ps1 -AppDirectories C:/path/to/baseline-probe,C:/path/to/current-probe -RuleMode Named"
```

`None` leaves each window separate. `Legacy` enables grouping by application.
`Named` also supplies a named application rule; older builds ignore this rule
and retain legacy grouping. Both taskbar-combining modes run three times by
default. The unknown desktop IDs of hidden-desktop windows also exercise the
startup fallback when Windows cannot provide their desktop membership.

`-RuleMode Legacy -TaskbarStorm` calls the taskbar update 100 times on the first
completed group, simulating repeated z-order notifications. It supplies an
incompatible-input predicate when supported by the build. The host reports that
group's actual window count, duration and, when available, visibility changes.
Unknown desktop IDs may leave singleton groups, which do not exercise the
permission predicate. Only compare fallback timings for equivalent group sizes.
This measures redundant work; hidden-desktop timing does not establish the
effect of notifications on the interactive taskbar or desktop input latency.

Keep the same host revision when comparing readiness times: an earlier draft
only waited for the main thread's optimistic membership snapshot. Actual group
completion is slower and is the metric used by this host.

For the real application, set `WINDOWTABS_STARTUP_TRACE` to an absolute output
file before launching WindowTabs, or create `startup-trace.enabled` beside the
executable to write `startup-trace.jsonl` there during debugger restarts.
It records phase names, thread IDs and timings
for the first 15 seconds, without titles or application paths. Its background
writer stops after 16 seconds. Clear the environment variable after launching;
profiling is disabled by default. Remove the marker when finished.

`StartupPerf.exe --discovery-only` measures the current desktop's window
enumeration, process paths, native filtering, virtual desktop queries and temporary
show/hide subscriptions. It disposes subscriptions immediately and creates no
groups, moves no windows and installs no input hooks. Output contains only counts
and timings. This mode does not model debugger overhead or production membership.

## Current startup report

Run `powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-StartupPerf.ps1 -Label current -Repeat 5`.
The wrapper builds optimized production code with separate dependencies and the host,
runs both taskbar modes serially, and writes raw runs plus median/maximum summaries
to `tests/Debug/startup-current/results.json`. This is not the statically linked release EXE.
It uses fixture settings and does not alter the user's application settings.
The probe keeps its own `startup.jitprofile` in its output directory. Use a fresh
label to include profile creation in the first run. Compare subsequent runs
separately and check `ProcessBits` before comparing different host revisions.

- `InteractiveMs`: process creation to the first main-thread timer callback after
  production initialization. This is a message-loop responsiveness proxy, not injected input.
- `ReadyMs`: process creation to three consecutive successful group snapshots.
  All 20 fixture windows must be present; native group membership and placement queues
  must be ready, with unchanged group membership during each asynchronous snapshot.
- `MaxMainGapMs`: largest interval between 20 ms main-thread timer callbacks after
  the first response, until completion. Includes the intended interval and scheduler
  delay; it is not an exact blocked-thread duration. Constructor time is reported separately.
- A timeout is a failed run, never a successful readiness duration. Group counts must
  accompany comparisons, because hidden desktops can retain automatic singletons.

Real application traces now also emit `startup.interactiveMs`, `startup.readyMs`,
`startup.maxMainGapMs`, `startup.windows` and `startup.groups`. The first two timings
are measured from process creation, including replacement-instance handoff. Real readiness
also waits for known desktop-placement and remembered-group settling work. It samples the
currently discovered windows; it does not certify a later application launch or DWM's final
presentation. No input is injected. A run that does not settle emits `startup.timeoutMs`.
Monitoring is enabled only with the existing startup-trace environment variable or marker.
The heartbeat adds observation overhead; compare runs using the same instrumentation.
