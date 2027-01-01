# Background timers

Source review on 2026-12-13. Intervals are requested delays. A busy UI thread can
delay a tick. A tick can also skip work, especially a network request.

## What can keep running on an idle desktop

| Work and owner | Interval | Why it runs and what stops it |
| --- | --- | --- |
| [Update check](../WtProgram/ManagerViewService/UpdateDialog.fs) · one per tray plugin for unpackaged installs only | First at 30 s, then every 15 min | Checks whether a release lookup is due. Automatic updates default to on. A successful lookup or cached result is good for a day, a failure delays retry by an hour. Turning updates off suppresses automatic requests but the timer still wakes until the tray plugin is disposed. |
| [Native notification badges](../WtProgram/GroupPlugins/SuperBarPlugin.fs) · one per eligible combined button | First at 520 ms, then every 5 s | Settle temporary taskbar styles once. Request release of the proxy overlay slot so silent app badge changes reach Explorer. Stops when the last registered source leaves, membership changes or the button is disposed. |
| [Standalone pinned outlines](../WtProgram/WindowGroup.fs) · one shared fallback | 2 s | Recover missed window events and refresh the theme. Only windows pinned without a tab strip are tracked, even while hidden or minimized. Removing the last one releases the timer and event hooks. |
| [Screen edges and hot corners](../WtProgram/DesktopPlugins/MouseTriggerInput.fs) · one shared `cornerTimer` | 2 s when idle | Recover missed pointer events and monitor changes. Active only with an edge or corner binding. Stops when both maps are empty (the default) or the handler is disposed. |
| [Resource history](../WtProgram/Shared/RuntimeDiagnostics.fs) · one per app | Immediately, then every 5 s | Record counters for trends, even with Settings closed. This skips the live memory breakdown. Recording is off by default. Turning it off disposes the timer and clears the history. |
| [Deferred notices](../WtProgram/Notice.fs) · per notice window | 2 s | A full-screen window can cover the primary monitor while another monitor has focus. Once a notice encounters this, check until the monitor clears or the notice window is disposed. |
| [Command pipe recovery](../WtProgram/CommandLine.fs) · one listener thread | 500 ms after each listener error | Retry creating or waiting on the pipe until it works or the listener stops. A healthy listener blocks on the connection event and has no periodic wake-up. |

[Native badge refresh](performance.md#grouped-notification-badges) starts after placement
when the combined button owns at least two members and at least one registers
without overriding an application AppID. Explorer-only groups have no badge timer.

## Checks that end with an operation

| Trigger | Interval and stopping condition |
| --- | --- |
| [Keyboard hook recovery](../WtProgram/Shared/KeyboardHooks.fs) | One check on the shared keyboard STA 50 ms after a failed installation, a callback taking at least 1 s or a physical keyboard event delayed by at least 1 s. Defer until outside callbacks. A fresh callback clears the timeout for that hook. Retry failed repairs after 500 ms and 1 s. Stop after success, cleared timeouts, exhausted retries or removal of the last hook. No idle polling. |
| [Focus mask placement](../WtProgram/FocusOverlay.fs) | After presenting the selection, check the native stacking order every 40 ms until each chosen frame has arrived or 12 ticks have elapsed. Changing the selection restarts the check. Exiting focus or switching to minimize cancels it. |
| [Focus mask fade](../WtProgram/FocusOverlay.fs) | One main-thread timer for all screens updates opacity every 15 ms during entry (170 ms), exit (150 ms), peek (100 ms) or return (130 ms). A reversal starts at the displayed opacity. Stop on completion, a direct opacity change or teardown. Skip animation in high contrast or with Windows animations off. |
| [Focus peek](../WtProgram/FocusOverlay.fs) | During a held peek only, check the registered chord every 25 ms until any required key is released. Palette, gesture and command-line previews use one 1.5 s timeout. Ending the mask or disposing the overlay cancels either. |
| [Focus bar](../WtProgram/FocusOverlay.fs) | One main-thread delay opens the handle after 180 ms of hover, giving an immediate drag priority. The bar starts folding 200 ms after the pointer leaves. Opening the bar by command or closing the timer menu allows 2.2 s to read it. A press, pointer entry on the bar, leaving the handle, a peek or disposal cancels the pending delay. A drop keeps the handle compact until the pointer leaves. |
| [Focus bar drag](../WtProgram/FocusOverlay.fs) | A 15 ms main-thread fallback checks the pointer and primary button only during a physical press on the handle or the six dots. A nonactivating window can miss moves or the release over another app. Mouse events still update the position immediately. Release, capture loss, peek or disposal stops the fallback. |
| [Focus bar animation](../WtProgram/FocusOverlay.fs) | A 15 ms main-thread timer clips the bar to the area expanding from or returning to the handle. Start on first presentation, hover, automatic collapse or return from a peek. A complete transition takes 150 ms, shortened on reversal. Stop at the endpoint, on drag, opening the timer menu, peek or disposal. Skip the animation in high contrast, with Windows animations off or if the bar cannot present a buffered frame. |
| [Focus timer](../WtProgram/FocusTimer.fs) | One main-thread timer tracks an optional countdown or a single 25-minute Pomodoro followed by a 5-minute break. Schedule each tick for the next second of the remaining time (1–1000 ms), using a monotonic deadline. The collapsed handle shows progress for the current phase. The expanded bar shows the remaining time next to its timer controls. Pause stops ticks until resume. Completion, manual stop, leaving focus and disposal stop the clock. Untimed focus needs no ticks. |
| [Group template capture](../WtProgram/GroupTemplateLauncher.fs) | Check Explorer queries every 100 ms during a save. Stop when all finish, after 3 s or on disposal. Keep completed results and report unavailable locations. |
| [Explorer title change](../WtProgram/Shared/WindowIconCache.fs) | Read the icon immediately and once more after 250 ms because Explorer can update it after the title. A new navigation restarts the delay for that window. Removing the entry or closing the group cancels it. |
| [Standalone outline changes](../WtProgram/WindowGroup.fs) | Coalesce WinEvents for 16 ms. Refresh affected windows on movement, visibility, minimization or destruction. A desktop stacking change refreshes all tracked windows. |
| [Screen gesture input](../WtProgram/DesktopPlugins/InputManagerPlugin.fs) | Mouse movement, button changes and full-screen pause transitions request a check within one 50 ms tick. Keep that rate for corner dwell and flash feedback, then return to the 2 s fallback. |
| [Overlay release](../WtProgram/GroupPlugins/SuperBarPlugin.fs) | Batch refresh requests and new shell flashes for 160 ms so the app can publish its overlay first. Stops on delivery or when native badge refresh ends. |
| [Full-screen state change](../WtProgram/Program.fs) | Check immediately on the first event, then every 250 ms for eight ticks. New events renew the budget. |
| [Window discovery and grouping](../WtProgram/Program.fs) | One 30 ms main-thread timer coalesces native events. A drag holds pending changes without polling. Reordering within the strip resumes pending work. Other drops refresh all windows. Stops when drained, cancelled or disposed. A full refresh supersedes pending windows and runs to completion. Queue a refresh after 100 ms while waiting for desktop placement (up to 1 s) or browser drag release. Recheck settling titles every 1 s with a 10 s deadline per window. Automatic merging schedules another 1 s pass after finding a pair or when a drag ends after deferring a pass. After membership changes or rule edits, retry unknown desktops every 1 s for up to 10 s, stopping when confirmed or disposed. An outstanding query wakes the main thread on completion. The existing 500 ms group recording delay rechecks a formerly ambiguous title while the original window is the sole candidate. Stop on confirmation, loss of eligibility or shutdown. |
| [Remembered window closes](../WtProgram/RememberedGroups.fs) | [Recheck pending closes](../WtProgram/Program.fs) every 1 s until the 5 s grace expires for each window or shutdown cancels the queue. |
| [Native window changes](../WtProgram/WindowGroup.fs) | Check pending minimize or restore events every 16 ms for up to 1 s and hidden closes every 16 ms within a 250 ms grace period. Check split placement every 100 ms until settled or the [2 s deadline](../WtProgram/Shared/SplitView.fs). |
| [Shared UI thread placement](../WtProgram/Shared/WindowPlacementQueue.fs) | After 20 ms of consecutive placements, leave the target thread 3 ms to process input if another window on it is waiting. One [single-shot timer](../Win32/PlacementDelay.cs) per busy target thread releases the thread for more work, even if the pending request was cancelled. Older systems use a delayed task. No timer runs between batches unless more work is waiting. |
| [Restored window order](../WtProgram/WindowGroup.fs) | After a group finishes minimizing or restoring, check once after 250 ms for a window that Windows raised late. Each outstanding check belongs to the group and is cancelled when it closes. Skip the correction if the group has split, changed its selected tab or started another placement that is still settling. |
| [Show Desktop restore](../WtProgram/Desktop.fs) | Wait 80 ms after a bulk Show Desktop restore starts and retry up to four times at 80 ms intervals while saved uncloaked windows remain minimized. A worker restores cross-group order serially before the desktop reconciles strips and restores focus. A physical click or Alt+Tab releases the saved order and focus. A newer restore or the end of the bulk transition cancels outstanding work. |
| [Group border order](../WtProgram/WindowGroup.fs) | While a group border is visible, window order changes trigger a check for apps that cover it after activation. The strip and split guards combine events within 30 ms. Unowned strips also check immediately. Hiding the border ends its watch. Closing the group disposes the guards. |
| [Combined taskbar buttons](../WtProgram/GroupPlugins/SuperBarPlugin.fs) | Member events and the editor's confirmed desktop changes share a single check. After the shell reveals a previously cloaked group, wait 120 ms for Explorer to populate both taskbars. Renew a visible group's host entry once on Windows 11 when both taskbars exist, regardless of which monitor contains the group. Cancel on another cloak, a group move, removal or exit. Skip a visible thumbnail popup. Retry failed placement after 1 s and 2 s. Repeat preview ordering once after 500 ms for new registrations, a recreated button or a burst of group z-order changes. Retry failed syncs twice at 500 ms intervals, stopping on success, popup release or disposal. When previews are released for a thumbnail popup, check every 400 ms until the popup closes to restore ownership. During exit or a desktop move, check restoration every 50 ms until confirmed or 3 s elapse. If registration is still unconfirmed after 2.5 s, abandon a move while the owner is intact. |
| [Edit groups desktop moves](../WtProgram/GroupEditorDesktops.fs) | Fall back to the local editor after 1.5 s of enumeration. Allow 2 s for each parallel group snapshot. On Save the main STA allows 3 s for preflight, 4.5 s per group in parallel to release the taskbar buttons, 10 s to move and verify the batch, 1.5 s per group in parallel for cleanup and 3 s for the final placement check. An incomplete move allows one further 3 s read of affected members to recover strip membership. During preparation retry a busy group's placement check every 50 ms for up to 1.2 s, stopping on idle, membership change, drag or group exit. One-shot deadlines end on completion, group exit or expiry. Ignore late replies and cancel further writes on timeout. |
| [Edit groups desktop switches and names](../WtProgram/GroupEditorDesktops.fs) | A click or a confirmed rename starts a 2 s shell deadline once its worker starts. Renaming checks the original name and reads back the new name once. If Explorer accepts a switch but still reports the old desktop, recheck on the worker every 20 ms for at most 400 ms. Stop on a changed or missing ID, cancellation, completion or timeout. Closing the editor cancels outstanding requests. |
| [Edit groups desktop creation and removal](../WtProgram/GroupEditorDesktops.fs) | Each request has one 3.5 s deadline to check the desktop list and removal destination, change the layout and verify the result. Stop on completion, cancellation or timeout. Never repeat a write on timeout. |
| [Edit groups window pin](../Win32/VirtualDesktopEditor.cs) | Only while the editor has a desktop bar. If its newly shown window has no shell view yet, retry every 50 ms up to five times. Stop on registration, close or failure. The pinning thread then waits for a registry notification, a one-off recheck after a failed or conflicting reply, or a close event. It has no periodic wake-up. Closing the editor releases its own pin and stops the thread. |
| [Window launches](../WtProgram/Workspace/WindowLaunchTracker.fs) | One 200 ms timer while launches are active. Path-only handoff lasts 3 s from the end of batch dispatch. A new tab can match a preloaded Explorer window once it becomes visible. Requests for a specific folder wait for identification before automatic grouping. The same tick releases unmatched windows when their path is known or the launch ends. Templates and new tabs allow 20 s for a match and again for attachment, command-line groups allow 60 s. After other edits save, each group editor placeholder independently waits for one new window, settling for 1.5 s with a 20 s total limit. Workspace launches collect matching windows until stable for 1.5 s or 20 s total. |
| [Shortcut launch](../WtProgram/Shared/CustomCommands.fs) | Every 100 ms until foreground handling finishes, the child exits, another launch supersedes it or 5 s elapse. |
| [Settings write failure](../WtProgram/SettingsFileStore.fs) | Retry transient errors after 200 ms, up to three attempts including the first write. Disposal uses a separate bounded synchronous retry. |
| [Startup tracing](performance.md#startup-stalls) | Opt-in only. [Readiness](../WtProgram/Program.fs) ticks every 20 ms until ready or the 14 s startup deadline. The [trace writer](../WtProgram/Shared/RuntimeDiagnostics.fs) flushes every 1 s and disposes itself after 16 s. |

## Visible UI and input

- The [Alt+Tab switcher](../WtProgram/TaskSwitch.fs) fades the previous icon grid
  or list every 15 ms for 165 ms when entering or leaving a group. Changing
  direction restarts the fade from the visible frame. Finishing the fade,
  opening search or hints, or hiding the popup releases the timer and bitmap.
  Magic Cards uses an 8 ms UI timer from show until hide for the 220 ms
  opening draw, 180 ms group slide, 200 ms row movement, pointer tilt,
  preview completion and search caret. During a physical card press the
  same timer checks pointer position and release outside the non-activating
  popup. A cancelled drag returns to the hand over 140 ms. The first draw
  starts when the popup is visible. A selection queues one immediate frame
  and a timer tick can satisfy it first. Cards slide out from under their neighbours and lift
  along their original angles. Draws adapt from 140 ms to 200 ms as the
  interval between selections grows from 100 ms to 180 ms. Up to two
  cards ease back over at most 180 ms. The older one has at most 90 ms
  left after the next handoff. The hand samples up to 12 ms ahead to
  account for half of the previous paint. On confirmation, a single click-through
  overlay starts with the last visible frame and draws the hand and played
  card together on one 8 ms UI timer. The hand fades in place over 140 ms,
  even on a quick release. The rim turns from cyan to gold over 60 ms.
  An upward drag already has a gold rim and continues from the drop point.
  The card peaks at 160 ms and eases back as it fades out by 260 ms.
  Window activation proceeds immediately. After at least 250 ms of
  browsing, Esc instead folds the entire hand over 140 ms on an 8 ms
  timer. Both paths release the timer and bitmaps when the animation
  ends or the overlay closes. Group transitions respect the
  Windows menu animation and high contrast settings.

- The [Alt+Tab wheel](../WtProgram/TaskSwitch.fs) uses one 15 ms animation timer
  for a new selection (135 ms) and for moving focus between the application
  ring and its tabs (165 ms). Changing applications retracts the previous
  tabs in 90 ms and expands the next ones in 150 ms for keyboard,
  pointer and scroll wheel navigation alike.
  Opening search stops current motion. Pointer navigation can restart it
  during search, but typing replaces results immediately. The timer stops
  when motion finishes. While the wheel is visible, a 32 ms check
  catches pointer moves missed by the layered window. Alt release checks
  the pointer once more before committing a keyboard selection. The same tick
  checks each window in a single or group close request until the window disappears,
  the wheel closes or five seconds pass. A refused close keeps the tab in place.
  Crossing an icon on the way to the tabs or back from the tab
  layer allows 60 ms before selecting it. Leaving that icon or using the
  keyboard cancels the pending choice. The search caret
  blinks at the Windows caret interval only while searching. Closing the wheel
  disposes all four timers.

- [Diagnostics](../WtProgram/ManagerViewService/Views/DiagnosticsView.fs) reads live
  resources and estimates the memory breakdown when the overview appears and once per
  second while shown. Visible trends and advanced diagnostics share that update.
  Folding the section, leaving the page, or minimizing or closing Settings stops the
  timer and releases the overview's page buffer. An outstanding read can finish.
- [Appearance](../WtProgram/ManagerViewService/Views/AppearanceView.fs) prepares the
  theme menu on the first visit. One worker builds immutable material patterns
  on demand. The UI thread draws up to 64 swatches during existing idle events,
  checking a 4 ms budget between images. This schedules no periodic wake-ups.
  The handler detaches when the pass finishes, when it finds the picker hidden
  or when the picker is disposed. Opening the menu can fill any gaps immediately.
- [Manage themes](../WtProgram/ManagerViewService/TabThemeGallery.fs) uses the
  shared 10 ms settings scroll timer for up to 180 ms after wheel input when
  Windows UI effects are enabled. Row actions stay hidden while the list moves.
  The last tick restores hover at the latest pointer position. Direct scrollbar movement, clicking a row,
  keyboard navigation, search, hiding the table or closing it stops the animation.
- [Settings help](../WtProgram/ManagerViewService/SettingsControls.fs) checks pointer
  and focus every 200 ms while the popup is shown. [Number shortcuts](../WtProgram/DesktopPlugins/InputManagerPlugin.fs)
  validate the foreground every 50 ms while the leader is armed (up to 10 s).
- [Unified tab bars](../WtProgram/TabStrip.fs) check the pointer every 15 ms
  during a left press on empty bar space, so crossing the edge of an inactive
  strip keeps moving the window. Release, capture loss or disposal stops it.
- [Auto-hide](../WtProgram/TabStripDecorator.fs) checks every 80 ms while the
  pointer rests within 16 logical pixels of a revealed maximized group's tabs
  after leaving them. Beyond that margin the same group timer waits at least
  350 ms and checks once more before hiding. Repeated leave notifications do
  not reset the wait. Returning to the tabs, disabling auto-hide or destroying
  the group cancels it. If a switch preview holds the tabs open, the margin
  still applies when that preview ends.
- [Tab strips](../WtProgram/TabStrip.fs) recheck a suspect pointer leave every
  30 ms until capture ends and, for vertical strips, the pointer moves outside.
  A leave over a horizontal hover-only plus also uses this check until the
  strip can track the pointer again, the pointer leaves or the strip hides.
  After a click, a new window can cover the button for up to one second
  without dismissing it.
  A 15 ms timer expands the scrollbar in an overflowing tab column on hover
  or press. Leaving the track or column, or releasing a drag or resize, keeps
  it expanded for 600 ms before it shrinks. The timer stops when the animation
  settles, the rows fit, the dock changes or the strip is destroyed.
  A 15 ms repaint timer slides tabs into place on entry, reordering and release.
  It stops when the strip hides, the tab leaves or the 180 ms transition ends.
  When a visible tab closes, the same timer moves the remaining tabs into place
  for up to 150 ms. Hiding, dragging or changing the layout ends it early.
  The same timer animates accordion toggles and changes to stacking by app
  (current app or whole group) in rows and columns for up to 150 ms. A second
  click reverses from the displayed positions. A changed layout, hiding or
  disposal ends it early. Reduced motion skips these transitions.
- [Edit groups](../WtProgram/GroupEditor.fs) reuses its 15 ms tab slide timer
  for inline stack transitions when Windows animations are enabled. Each click
  moves the tabs and live thumbnails for up to 150 ms. A second click starts
  from the displayed positions. Settling, dragging, relayout or closing stops it.
- The [desktop slide](../WtProgram/GroupEditorDesktopSlide.fs) is on by default.
  A pinned editor starts a renderer STA when there are at least two desktops
  and stops it on close. Remote sessions, high contrast and reduced motion
  skip preparation. Mouse down prepares a hidden layer without starting
  a timer. A click starts one clock for all monitors. On Windows 11
  a pool worker waits for compositor signals with a 50 ms timeout and posts
  at most one outstanding frame to the renderer STA. A 60 ms timer there checks
  for a stalled worker. A wait failure, missing signals or an older OS selects
  the 15 ms renderer timer for the rest of this slide. The outgoing desktop moves
  up to 1% while Explorer responds. If Explorer changes the stacking order
  during that wait, the renderer can restore the layer behind the focused
  editor once.
  The clock stops and releases the layer after 250 ms without confirmation
  or 210 ms after success. Interruption, loss of focus, geometry change,
  cancellation, close or a failed frame on either monitor stops it early.
  A failed thumbnail for a destroyed layered window drops out individually.
  Pin notifications trigger secondary wallpaper preparation without polling.
- [Stack dropdowns](../WtProgram/Shared/ThemedMenu.fs) fade in every 15 ms
  for 120 ms from opening. Closing or disposing the menu stops the fade.
  Both stack effects respect the Windows animation preference.
- [Title bar drags](../WtProgram/TitleBarDrag.fs) check the target every 30 ms
  from move start until cancellation or release. A target or gap change animates
  the incoming tabs and their neighbours every 15 ms for 180 ms, stopping early
  when the drag leaves the target or is cancelled. A title bar drop keeps the
  preview until the animation ends and the destination paints, up to 500 ms
  after release. A new drag cancels the previous preview.
  [Drag and drop](../WtProgram/DragDropController.fs) checks
  target dwell every 25 ms and lost capture every 500 ms during the drag.

## Keeping this list current

Prefer events. When a check must repeat, record its owner, reason, interval,
trigger and stop condition here. Include callbacks that reschedule themselves
and retry loops that sleep. Remove entries when the work goes away.

To review the app and interop code, start with
`rg -n 'Timer\b|SetTimer|Sleep|Delay\(|CoalescedAction|RegisterWait' WtProgram Win32 -g '*.fs' -g '*.cs'`.
Follow the start, rearm and disposal paths. A [coalesced action](../WtProgram/Shared/Lifetime.fs)
stops before its callback and only repeats if requested again. Ordinary one-shot
delays, animation frames, test harnesses and event subscriptions are outside this list.
