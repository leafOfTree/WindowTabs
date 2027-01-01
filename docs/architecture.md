# Runtime boundaries and maintenance

## Ownership and threading

- The main STA owns settings, window discovery and the desktop group registry.
- One background STA owns the low-level keyboard hooks. Its message loop starts with
  the first registration and stops after the last one is removed. The UI can wait for
  registration or removal. The keyboard thread never sends a synchronous request to
  the UI or to a group.
- Each group retains its own STA and native message loop. `GroupInfo` posts changes
  back through the injected `IDispatcher`; it must not synchronously call back into
  a caller that is waiting for group creation. Group initialization receives an
  appearance snapshot for this reason.
- Every cross-thread service is a typed `Dispatched*` adapter in `Services.fs`
  (settings, desktop, program, filter, settings window). `Send` completes a request
  on the owner thread; `Post` queues fire-and-forget work (`IProgram.refresh` and
  `shutdown`). There is no reflection or remoting proxy; a new service method needs a
  matching line in its adapter.
- Synchronous waits only point one way: group threads may `Send` to the main thread,
  and a drag source's group thread to a drop target's, but the main thread never waits
  on a group thread except for group creation. Keep it that way; a wait the other way
  round is a deadlock waiting for a coincidence.
- `SystemEvents` runs on its own thread (`ThemeService.moveSystemEventsOffMainThread`,
  first thing in `Bootstrap.main` and in `tests/TestInit.fsx`). It delivers each
  notification by waiting on every subscribing thread, WinForms' own controls included;
  on the main thread that deadlocked a light/dark switch against a group thread reading
  the appearance.
- Values that group threads read often do not wait on the main thread: the appearance
  (`ThemeService.publishPreferences`), `getValue` (fetched once per key into a cache the
  owner clears on every write) and window renames (an immutable map).
- Theme gallery choices use the same settings update as the Appearance page.
  Each group responds to `ThemeService.changed` asynchronously. Restore changes
  only the colour selections and keeps concurrent layout changes.
- Settings views can receive an `ISettings` dependency (Appearance currently does).
  The settings owner loads user themes from `Themes/*.json` and local built-in
  changes from `Themes/Overrides/*.json` at startup and on explicit reload.
  `ThemeRegistry` publishes an immutable catalogue shared by
  the gallery, editor, command palette and group threads. `ThemePresets` combines
  each variant with saved colours and `PaletteEditing` handles edits and pairing.
  The picker saves Windows colour sources separately from their RGB fallback.
  Group threads resolve the sources from the cached accent on theme changes.
- Glass appearances request the wallpaper lazily through `GlassWallpaperCache`.
  A single `LatestWork` worker reads the shell and reduces the images. The main
  dispatcher publishes immutable colour sums and triggers the usual appearance
  refresh. A group subscribes to theme changes and refreshes its construction
  snapshot before setting up the first strip frame. This covers a wallpaper
  read that finished while the strip was waiting for the group thread.
  Display and desktop preference events invalidate old requests.
  Tab strips and previews create their own short-lived brushes from those sums.
  The wallpaper tint is fixed relative to the strip.
- On supported Windows 11 desktops, `GlassBackdrop` keeps the strip's hit
  mask on the parent HWND and uploads titles, icons and tint to a transparent
  layered child. `HostBackdrop` places a clipped host backdrop brush beneath
  the child. The group's STA owns the composition objects and shares a
  dispatcher queue across its backdrops. Windows updates the blur during a move
  without screenshots, polling or a fresh strip image. If composition fails,
  `TabGlass.protect` makes the surface opaque and leaves outside hit targets intact.
- `TabMaterials` shares immutable intensity maps for metal, wood and carbon fibre.
  Blueprint grids align to the strip. Drafting arcs, foil reflections and
  film perforations follow each tab. No animation timer or image file is needed.
  `ThemeRegistry.resolveTheme` selects a fixed-width face only for the built-in
  Retro Terminal. All other tabs use the system font. Groups rebuild title
  fonts when the face, DPI or tab height changes.
- Destroyed HWND subscriptions are removed before disposing their hooks. Group exit
  removes the group from the main-thread registry and releases drag notifications.
  `WinEventRanges` combines only consecutive event IDs. For a known UI thread,
  the desktop shares one location and name hook across its windows. The other
  five hooks stay with each member. The hide hook on a known UI thread also
  receives the adjacent desktop reorder event from that thread. Reports from
  members on the same thread share one pending check on the group STA. An idle
  group in the single layout follows a member raised by its own app without
  moving keyboard focus. Windows marked `WS_EX_NOACTIVATE` and temporary
  reordering during placement or restore leave the selection alone.
  Console hosts and unknown sources keep all six hooks per member. Floating
  bar movement uses one hook per process because an owned bar can run on
  another thread.
  The desktop routes events by window handle (owner handle for floating bars)
  and posts to the group STA. Each membership has its own subscription so a
  transfer can attach the new group before detaching the old one. Disposal
  stops delivery immediately and releases the last hook on the desktop STA.
- The desktop shares one foreground WinEvent hook from the first group to the last.
  Each subscriber only posts the HWND to its group STA. Keep distinct activations in
  order for close and focus tracking. Shell redraws can share one pending icon read
  until a flash, activation or another window's redraw intervenes.
- Suspend/resume operations use `TemporaryState.run`; nested suspensions are counted.
  Native animation overrides also restore state in `finally`.

## Window reconciliation

Follower placement uses a shared `WindowPlacementQueue` with up to one native worker
per processor, between four and sixteen. Group STAs submit immutable bounds and
placement snapshots. Workers never read group cells or call group services.
Several windows can share a UI thread, as Word documents do. Only one native
placement can target that thread at a time. Workers use the thread ID captured
with the request and skip busy threads so unrelated windows can proceed.
After 20 ms of consecutive work on one thread, a worker finishes its current
request and leaves a 3 ms gap if another window on that thread is waiting.
The worker can serve other threads immediately. The wake-up only makes the
thread eligible again, so pending requests can still be replaced or cancelled.
Each HWND has one serial stream across group transfers, with only its newest
pending request retained. Ownership and generation checks cancel queued work,
including the second phase of a superseded move or placement operation.
PID/thread identity checks reject closed foreign HWNDs.
Already-running Win32 calls cannot be interrupted: a new owner's placement waits
behind that call, while its UI remains responsive. Releasing a group does not wait
for native calls and releases queue entries when outstanding work ends.
The same runtime claim guards taskbar adoption. A group claims a window before
publishing its membership, so a delayed refresh in its former group cannot adopt
it while the replacement's native taskbar owner is temporarily absent. Runtime
claims are distinct even when a rebuilt group retains the same persisted token.

Minimize/restore uses the same stream and acknowledges its own WinEvents to avoid
feeding an older transition back into the group. Native animation settings are
left unchanged. The placement queue publishes completion outside its lock; the
owning group posts reconciliation to its STA without requiring another foreground
event. A 16 ms timer only acknowledges pending native minimize/restore events, with
a one-second deadline per acknowledgement. It stops once those acknowledgements
are resolved or expire, even if a native call remains blocked.
Reconciliation also puts the strip immediately above its owner even when neither
the owner nor the group's tab order changed: native visibility alone does not
mean the strip is above restored windows. Placement completion also reconciles
the strip after maximize/snap, preserving its auto-hide state and
keeping its collapsed hover area above its owner. This does not activate the group.
Maximized cross-monitor positioning still moves before applying
placement; normal positioning still uses `MoveWindow` to preserve snapped bounds.
When a maximized follower returns to normal, restore it without activation, apply
the source's actual bounds (its saved restore rectangle may predate snapping), and
retain its native stacking position. The same stacking protection applies when
maximizing followers, including after a monitor change; owned followers can rise
above the source even without changing the active window. Each group request names
the originating top window: another follower's transient position is not a stable
stacking reference while native placements run concurrently.
Stacking correction follows the entire placement sequence, including restored
bounds and minimize-anchor preparation; correcting only SetWindowPlacement can
be undone by a later native move. Unchanged placement does not reorder windows.
During a move/resize, native reordering of owned followers does not replace the
group's top window. Its move-end event must still restore the strip and align the
followers; membership changes continue to apply immediately.
Maximize/restore placement has the same order protection until its completion
notification is handled. A follower's temporary native reordering is not a tab
selection and must not cancel its remaining stacking correction. A different
member becoming the actual foreground window still selects that tab immediately;
membership updates retain the remaining order throughout the transition. This
policy applies to every application and both shared and separate preview owners.

Selecting a follower during placement retains its pending geometry and show state,
but removes its old stacking anchor. Foreground notifications do not replace the
group's frame with that follower's unfinished native placement.
If the previous top's native show state changed before its event arrived, selection
captures that source state and queues its followers before promoting the new tab.
When a tab drops into a single group with a shared frame, activation precedes
alignment so the worker cannot place the new tab behind the one it replaces.
Windows that keep their own size still land at the pointer before activation.
When a foreground notification or restore completion observes a changed frame first,
it also queues the followers: caching that frame alone would lose the transition
if selection changed before the source's location notification arrived.

`WindowRefreshQueue` batches events for 30 ms without continually resetting its
deadline. Repeated events for an HWND collapse to one update. Ordinary show/hide,
uncloak and shell events reconcile dirty windows; explicit refresh, group removal/exit
and drag completion retain full reconciliation. A queued full refresh supersedes dirty
HWNDs. No periodic desktop polling was added. Uncloaking is watched because Chromium
browsers cloak a new window themselves for a moment as it starts: looked at then, the
window is hidden and not grouped, and nothing else says when it is shown.

## Grouping priority

On the main STA, `GroupingPolicy.choose` selects the first applicable source.
A drop takes precedence over a pending template, new tab or command-line launch.
Next come the window's restart token, a remembered application and title, a
grouping rule, automatic grouping by app, and finally an independent group.
Each lookup runs only when needed because matching a launch consumes a request.
A saved placement or rule can win even if its group still needs to be created.

A deliberate drop marks the destination as manual, including a same-app drop.
For a newly opened window with auto-group enabled, the app's own automatic
group on that desktop takes priority. If there is none, the most recently
activated detached tab of that app starts an automatic group in place when
the new window joins. Windows with no activation history this run use their
stacking order as a fallback.
A remembered group with only one window still open keeps its manual identity.
With no detached candidate, a new window can follow the app into its only
matching manual group. If several manual groups match, the new window starts a
separate group. A new arrival in a mixed group follows the last tab of its
app in strip order, keeping pinned tabs first and split panes together.

Startup scans and regrouping existing windows skip these manual destinations.
Manual and remembered groups are protected from rule edits, delayed title
matching, desktop reconciliation and automatic merging.
Explicitly enabling auto-group reclaims unremembered singletons once, so a
later detach still holds. A cross-app rule can reclaim such a singleton on
rule edits or restart. Restart checks the whole strip's token count before
treating the first window as a singleton. Explicitly turning Tabs on for an
app clears the independent workspace flag on its open windows only.
The manual flag survives taskbar rebuilds. A template cannot reclaim a window
the user moved into another manual group. Explicit placement, including new
tabs and workspace restoration, can still change membership. Ungroup removes
the manual record and detaches each open member into a separate group. Existing
rules still apply to future windows.

The main STA checks each changed window's eligibility once before choosing a
group. During a tab drag the queue retains changed handles and full refresh
requests. A drop in the original uninterrupted strip capture resumes that
queue and releases hooks for silent closes. Once a tab leaves the strip,
even if it comes back, membership may have changed. Those drops, batch
moves and cancellations run a full scan that supersedes pending changes.

## Virtual desktops

Discovery's grouping decisions use `VirtualDesktop.groupingDesktopId` and
`isPlacedForGrouping`: these schedule one native query per HWND on the pool and
read completed snapshots without waiting on Explorer. Completion posts a dirty
window refresh to the main STA. The existing one-second placement grace period
still applies. After it expires, an unresolved window starts an independent group;
unknown membership never matches another group. If the background query later
confirms its desktop, an automatic singleton can join a confirmed target on that
desktop. A group extended manually is left alone. Known
answers refresh on demand after a second; unknown answers after 100 ms. Destroyed
HWNDs invalidate both saved answers and outstanding query tokens, so late results
cannot populate a reused handle. Grouping does not synchronously query the shell
again while choosing a target or adding a window.

Some Notepad windows lack taskbar registration and never report a direct desktop
ID. The worker resolves them through their owner or previously confirmed desktop
first. Only for a visible, uncloaked window that the shell confirms is on the current
desktop may it infer the ID from a registered, shell-confirmed current-desktop
anchor. It validates the anchor again after querying and retains the confirmed
window assignment, so later desktop switches do not reinterpret it as the newly
visible desktop. Missing or cloaked answers remain unresolved, never wildcards.
The shell's all-desktop sentinel IDs for pinned windows/apps are not concrete
desktop IDs. They are excluded from grouping, proxy placement and visible anchors;
a pinned target is not assigned a guessed current desktop.

Tab strips only use application owners when both processes have the same
integrity level. Cross-thread owners implicitly share input queues; unlike
permissions break mouse capture in applications such as Notepad and Word.
Unreadable integrity also leaves the strip unowned. Checks are cached for each
HWND's group membership and cleared on removal. Cloak/uncloak events reconcile
strip visibility even without a native owner. Combined taskbar groups retain
individual buttons while any member cannot safely share the proxy's input queue,
then resume combining when membership is compatible.

A window without a taskbar button belongs to no virtual desktop, so Windows shows it on
every desktop. A group with combined taskbar icons therefore owns each application through
its distinct preview proxy, which is itself owned by the stand-in taskbar window, before
removing their buttons. Directly owning every application with the same stand-in leaves
the current application over other tabs' Peek images. The per-tab ownership separates
their Peek contents while retaining the common root owner's desktop. A preview releases
its application before destroying its HWND, so closing a preview cannot close that app.

The stand-in gets its icon, bounds and title before its first show. On Windows 11
a group can return from another desktop with a blank icon on the other
monitor's taskbar. This can happen in either direction. Changing the icon
or repeating AddTab alone leaves that copy blank. The group thread checks
the shell's cloak flag on the stand-in when it receives a member event. The
group editor also asks each group thread to check the flag on opening and
after a confirmed Windows desktop change.
Both sources share one transition check. When the flag clears it waits 120 ms, checks
that both taskbars exist and the same group is still visible, then calls
DeleteTab and AddTab together on the stand-in. Its HWND,
ownership chain, desktop and icons stay intact. TaskbarButtonCreated restores
previews without triggering another renewal. A failed AddTab gets one retry
and then the existing window-style fallback.

Keep this repair tied to the combined host. An independent application can
also have [one blank taskbar icon](group-editor-virtual-desktops.md#verification)
with a valid desktop record. Re-registering a native button can change its
position on both taskbars. A visible window or a missing image alone does
not establish that the shell lost the window's registration.

Explorer hands a thumbnail click to the last active window under the clicked preview's
top owner, so while the group's thumbnails are up the previews have no owner.
A thumbnail or Peek request briefly watches for Explorer's popup if the images
are requested before it appears. Only live Peek requests can also identify an
unrecognized flyout under the pointer. It must be a visible, uncloaked XAML
host or topmost popup in the taskbar process. The preview tracks that window
until it hides, even if the pointer moves away. Explorer hides the popup before delivering
the click. The previews remain independent through the first hidden check and
get a bounded extra wait while the taskbar still has focus. The applications
keep their desktop meanwhile. Owned again, each preview is registered again, in order,
with the active one marked, or Explorer shows the group as a single window.
Each preview is placed before its right neighbour in strip order. Only new
registrations schedule a second ordering pass after 500 ms to accommodate
late registration by Explorer. Opening the flyout cancels that pending pass.

Auto-grouping keeps one group of an app per desktop. When windows move between desktops
(closing a desktop moves its windows to the next), two automatic groups of one app can
end up together; the smaller joins the larger, checked at most once a second, using only
desktops the shell reports for the front windows, never a remembered or guessed one.
A pending refresh invalidates the last result for merging. For up to ten seconds
after a membership change or rule edit, retry unknown desktops for groups sharing
an application or rule. The main thread rechecks membership after shell queries finish.

A title collision removes the saved match. Only the original live window in its
original manual group can reclaim it after at least 500 ms alone. This evidence
is session-local so a different window cannot inherit it on restart.
The stand-in starts on the desktop in view and is moved once to its
windows' confirmed desktop. Placement is marked complete only after success.
Until then the applications keep their native owners and individual taskbar buttons;
failed placement gets at most three attempts on the group STA, with one- and
two-second delays before the final attempts. Exhaustion stops the retry timer and
keeps individual taskbar buttons. Only changed membership, a different confirmed
desktop or changed input compatibility starts a fresh attempt budget; title, focus
and z-order refreshes cannot reset it or bypass its cooldown. Unknown desktop IDs
wait for the background query's completion notification without a polling timer.
Successful placement, incompatible membership and group exit stop the retry timer.
Windows hides a group on another desktop, which is not the app hiding
its window, so the filter keeps owned windows in their group. Owned Explorer windows
report no desktop of their own; `VirtualDesktop.desktopId` asks the owner and root owner first, then the
desktop a window was last seen on. Auto-grouping waits up to a second for a new window
to be placed on a desktop, and joins it only to a group on the same desktop. Windows
shows a minimized owned window as a small title bar above the taskbar, so the group moves
it off screen (`Window.parkIfMinimized`), where a window with its own button would be.
Before minimization, the placement queue sets its destination at the bottom centre
of its current monitor, in WINDOWPLACEMENT workspace coordinates. After minimization,
the title bar is parked just below that monitor. MonitorFromWindow retains the
pre-minimize frame, so a maximized window moved between monitors uses the current
screen rather than the monitor of an older normal restore rectangle.
When those monitors differ for a maximized window, move its normal restore rectangle
to the current monitor, keeping its size and relative position. Windows otherwise
rejects the minimize destination on the new monitor and resets it to its default.

The WindowTabs Alt+Tab switcher excludes DWM-cloaked windows, including application
windows owned by a combined taskbar proxy. Discovery retains windows on other
desktops, but the switcher lists those shown on the current desktop. Its cloak
check precedes the ownership bypass and does not query COM desktop membership
inside the low-level keyboard hook. Empty UWP frames are also excluded.

The main STA publishes the ordered list of selected tag IDs and live group
tokens for this session. An empty list means All windows. The keyboard hook
only tests whether the list is empty. The UI queue resolves groups and rules
when the switcher opens, filters the native Z-order once and validates the
target again on activation. A matching window appears once even when several
sources include it. Restricted views bypass group collapsing and group
navigation. Search intersects its results with these handles because the
shared index can include other tabs. An empty tag leaves the foreground
alone and stays selected. Exiting a group removes its token while retaining
other choices. Mouse gestures can open the unrestricted switcher.

The tray, tab strip, switcher context menu and scope header use
`TagMenu.scopes`. `ScopeSnapshot` counts eligible windows on the main STA
before group collapsing. The menus and command palette use
`WindowTags.scopeChoices` to omit groups without eligible windows while
keeping existing selections available to uncheck. Scope rows reserve bold
label widths, so changing the selection only repaints the text and marks.
`SwitchTagBar` holds the popup through Alt release. Changing the selection
refreshes the existing view, its search filter and keyboard navigation.
The controller retains the monitor and held keys until dismissal, even
when switching back to All windows with keyboard replacement disabled.
The scope header uses the same ordered snapshot as filtering. It builds
group icon strips with the menu helper and caches them until the selection
or DPI changes. Each group symbol stays with its icons. The header keeps
group names in its accessible description. Only the All windows and tag rows
in the scope menu display counts. The header caches its row on an opaque
background so the layered views preserve native menu text rendering.
The switcher caches up to three dot colors per window and hides the
redundant dot for a single selected tag. Editing membership clears this
cache and repaints the view, including cached Magic card faces.
The context menu uses the tab strip's `TagMenu.membership` to apply each
change immediately after checking the target window's identity. The menu
refreshes in place. The hook passes typing through to the inline name editor.
Commands that open another surface run after the switcher closes.

The opening Alt+Tab chord normally selects the second candidate for forward
switching or the last for Alt+Shift+Tab. In a restricted scope it advances from the
original window when present, otherwise it selects the first or last member.
The first paint already contains that choice.
Subsequent chords advance the existing selection in either direction. The hook
queues one Alt release per run of Tab presses, even when the popup has yet to
open. The popup hook queues hint drawing, group lookup, navigation, search and
activation on that same UI queue. It uses group membership from opening the
popup and tracks pending mode changes so a hint typed immediately after F
stays in order. Closing the popup invalidates pending actions. Hint selection
leaves modifiers and CapsLock alone.

All four styles use a topmost popup that leaves the original window active
while cycling. Activating the popup mid-chord can route subsequent Tab presses
to the Windows switcher. Q shows the search field immediately. It takes focus
after Alt is released so the original window finishes the chord. The popup
clears `WS_EX_NOACTIVATE` while editing. The popup handles Tab and Shift+Tab
before dialog focus traversal. A fresh Alt press restores the original
foreground window so the switcher can consume the rest of the chord.
When Alt+Tab replacement is off, a mouse-opened switcher leaves Alt+Tab
to Windows. Its temporary hooks keep ownership of keys they already captured
until release, including repeats after the popup closes. Ctrl and Windows
modifiers leave new presses available to other handlers, including AltGr input.
With replacement enabled, Alt+Tab and Alt+Shift+Tab cycle through search results and releasing Alt
activates the selected result. Plain Tab and Shift+Tab keep the editor open.
Magic Cards applies pending search text before navigation or activation.
Pressing a card fixes the mouse target until release. The first 6 logical
pixels allow click jitter. Dragging up 64 logical pixels arms the gold
rim and returning below 48 disarms it. A separate click-through surface
follows the pointer beyond the hand. The popup keeps ownership of input
and the card bitmap. While a card is held, the UI ignores navigation and
switcher shortcuts except Esc, which cancels the switch. Releasing Alt
defers the choice to mouse-up and still gives a pending search editor
focus. Cancelling a drag also cancels the pending Alt choice until another
selection. A successful drop starts the existing play animation at the
released position.
Esc or Alt+Q restores the pre-search rows and selection together
in latched browsing. A second Esc cancels the switch.
Only an Alt key release ends the chord. An unrelated event without the Alt
flag cannot commit the selection. Recovery keeps queued navigation while Alt
is down. If the switcher hook times out and Alt is already up with no release
queued, it cancels stale navigation and keeps inline search open.
A foreground event
for a different window cancels the switch. Esc cancels without also running
Windows' Alt+Esc. All four views keep the popup open on Alt release if the
pointer moved at least five logical pixels on either axis since opening.
The mouse hook records movement, and Alt release samples the cursor again
in case the move event is still queued. With switcher shortcuts enabled,
Space, scrolling over the wheel or clicking its hub also keeps it open.
While visible, the wheel observes mouse button presses with a low-level
hook. It passes each press through and posts a screen point to the UI
queue. Presses outside both the disk and the visible tabs cancel the
switch even when the original foreground window retains focus.
The same hook posts wheel notches over the wheel surface directly to the
popup and consumes them only if posting succeeds. This works independently
of the system setting for scrolling inactive windows.
G toggles the original
window's group and A toggles the selected window's group. The target list
changes immediately, so the user can press Tab or release Alt during the
transition. The icon and list views fade a snapshot of their own controls
over the new contents. Magic cards slide in the direction of the change.

The radial wheel uses the same switch order and group setting. Icons share
one radius that grows with the number of entries. The wheel scales to the
work area and pages when the icons would get too small. The radius stays
fixed across pages and selections. Each tab has rounded corners, with 4 logical
pixels between tabs and 5 between rings. Picking follows the raised tab shape.
The focused layer uses the full accent colour. The other layer uses a soft
tint. Pointing at a tab gives it the stronger highlight.
The optional background transparency leaves icons and
text opaque and is ignored in high contrast.

A collapsed group's fan follows its WindowTabs tab order, including tabs
from the same app. Picking a member with the pointer or the mouse wheel
overrides the target for this switch only. Scrolling over a tab resets the pointer
movement threshold and suspends hover on the tile under the pointer until
it leaves that tile. Explicit clicks still select the clicked item.
Outside search, Up enters the
selected fan and Down restores its parent. Repeating either key stays on
the requested layer. Left and Right wrap within that layer. Tab normally
cycles the main ring. A keeps that ring in place and focuses the existing fan.
Tab and Shift+Tab wrap through the group's members, paging the fan as needed.
The next A restores the parent selection. Dwelling over another application
also returns to the main ring. When changing apps, the old tabs retract before
the new ones unfold. Only the incoming tabs accept input. Hints label the active layer.
Search opens above the heading in the hub without moving the wheel or hiding
the fan. Filtering preserves the radius and only expands matching group members.

## Taskbar recovery and remembered layouts

Ordinary groups reclaim each window's taskbar button when it joins, including
windows rediscovered at startup after a combined session ended unexpectedly.
Combined groups recreate their proxy and previews through the existing z-order
updates. Both kinds restore remaining live windows' buttons when the group exits.
Recovery only reconciles managed windows and needs no recovery file or periodic
taskbar scan. The [notification badge fallback](background-timers.md) runs separately.
When badge registration settles, clear `WS_EX_APPWINDOW` before Explorer builds
its thumbnail list. Keep the group AppID and native overlay registration.
File Explorer windows skip native overlay registration so a startup flash cannot
leave a second, unresponsive thumbnail beside the group's preview. They still
participate in temporary button changes for Snap.
For Win+Arrow (including Shift), the keyboard hook posts to the foreground
window's preview before looking up app rules. It never waits for the group STA.
The group checks ownership, focus and whether the thumbnail flyout is still
visible before temporarily setting the flag for native Snap. A 100 ms check
runs only during this operation and ends on Windows key release or focus loss.
Opening previews also ends the operation. On separation, each member regains
its original flag.

Preview capture samples the entire frame with higher density near its edges.
Adjacent thumbnail and Peek requests reuse a capture for 500 ms. A completed
frame awaiting publication can be reused for up to two seconds. A blank
background capture becomes eligible for retry on demand after five seconds.
These intervals do not schedule periodic screen captures.
Shutdown destroys whole groups rather than removing their members one at a time.
Combined groups restore buttons while their preview owners still carry the desktop,
then confirm the shell's direct desktop records on workers before releasing owners.
Applications without `WS_EX_APPWINDOW` temporarily receive that flag during this
registration: Explorer otherwise ignores the restored button while it is owned.
After proxies are released, only the added flag is removed and each surviving,
unowned application receives one final AddTab, regardless of the visibility cache.
An icon alone does not ensure Win+Arrow works. After release, a worker checks
the direct desktop record once Explorer has had 200 ms to process AddTab. Only
an explicit missing record on the current desktop warrants a brief tool-window
style change on the group STA. This keeps the window visible and restores the
original taskbar bits. A pending window property follows transfers if the
source STA retires. Exit reserves the final 500 ms of its existing deadline
for this check.
PID/thread checks prevent restoring styles to a closed window's reused HWND.
The group STA keeps pumping messages while confirmation runs. Its 50 ms timer
exists only during exit preparation and stops on completion or after three seconds;
single-flight queries and invalidated lookup tokens prevent duplicate work or late
results. If Explorer cannot finish within that deadline, cleanup proceeds and
opt-in Peek diagnostics record the timeout. Whole-group teardown also disposes
every per-window WinEvent subscription. Exit preparations finish on the group STA
once, even if a continuation or shutdown request is repeated.
Rebuilds and deferred automatic regrouping stage target membership on the main
STA, but queue its native add only after the source STA finishes removing the HWND.
Old cleanup checks its own proxy identity and does not restore a taskbar button
for an application already owned by another group. Ownership reconciliation uses
actual membership: the deferred z-order snapshot can still contain a removed HWND.
Staged transfers carry a main-thread token; removing a pending member invalidates
that token so its late source-cleanup callback cannot reattach it after a newer
rule edit.

Combined-icon Peek images are cropped to both the host and tab proxy's native
client areas, rather than their outer bounds. Windows can trim a proxy at the
work-area edge; even a one-pixel excess makes DWM reject the live preview.
Failed bitmap submissions emit a diagnostic trace with the HRESULT and sizes.

Each managed application HWND stores tab position, logical column width, alignment,
icons-only mode and the dragged row position (a fraction in 254 steps). Separate
flags record which settings follow global changes, even when an explicit choice
matches the current default. Older saved layouts retain their explicit values.
Group discovery reads the first window's properties unless a workspace or group
rebuild supplied a layout. These properties survive a WindowTabs restart and
expire when the application destroys its window.

On shutdown, WindowTabs records the group's topmost and auto-hide choices on
its windows before releasing any topmost state it applied. A restored group
reapplies the topmost choice as windows join.
Maximized side columns attach to the monitor work-area edge, without the top
strip's one-pixel placement offset, so the visible side edge does not leave a seam.
Outside side columns overlap the visible window frame by one logical pixel to
cover its antialiased border, including at a half-screen window's inward edge.

## Settings persistence

`Settings` updates its in-memory snapshot immediately and issues existing change
notifications. `SettingsFileStore` debounces writes by 250 ms; shutdown explicitly
flushes pending changes. Paths are resolved once at construction.

Writes use a same-directory temporary file, flushed to disk, then `File.Replace`
with a `.bak` backup (or `File.Move` on first save). Failed writes retain pending
data and report one warning per failure episode; the next edit or explicit flush
retries. This does not guarantee persistence of the last 250 ms after a forced kill.

On malformed JSON, a valid backup is restored and the broken primary is retained
as `.corrupt-<id>`. Without a valid backup, loading still reports failure. The legacy
appearance fields remain compatible. A legacy palette supplies only the light or
dark palette matching its tab background; the other theme keeps its default.
Explicit per-theme palettes take precedence. The old paid version's license key and ticket are
dropped from the file on the next save. Unused activation UI,
version notification stubs and the uncalled launcher have been removed.

## Settings popups

`SettingsPopupLifetime` owns dropdown and picker disposal. Settings and stack menus use
`PopupToggle` to catch a second press on the opening button in the UI thread's message
filter. The filter is removed on close or disposal. The themed menu's outside-click hook
leaves that press to the filter so the release cannot reopen the menu.
Transient menus are disposed on the next UI timer turn, never synchronously inside
`ToolStripDropDown.Closed`. Colour pickers are reused until their editor is disposed.
Search results are an owned in-form overlay; its message filter is released even
when the form is disposed without first being shown.

## Verification

Run `powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-Tests.ps1` from
the checkout. It uses the .NET SDK to perform a full Debug build (including resources),
then compiles the selected STA test executables through `tests/TestHost.fsproj` and runs them
serially with per-process timeouts. Logs and render snapshots are under
`tests/Debug`; CI uploads them and also builds Release.
Coverage, targeted repetition and Release smoke commands are in [testing.md](testing.md).

Each script calls `TestInit.run main` to execute inside a real `Application.Run`
message loop. A native crash dump identified the former 0xC0020001/0xC000041D exit
failure as a still-active ToolStrip hosted message hook calling back during CLR
shutdown. `DoEvents` alone did not supply the message-loop lifetime popup menus
expect. The host now checks for that leftover hook before declaring completion;
it does not modify WinForms internals. Process failures are never retried, and
missing completion markers also fail the run. Failures are retained while the
remaining suites run, then fail the overall run.

Architecture tests cover atomic save/backup/retry, deferred write batching, handle
reuse, temporary state restoration, dirty/full reconciliation precedence, actual
cross-thread settings calls, repeated native group teardown and popup disposal.
The UI suites cover light/dark appearance, inputs, search and theme changes; native
rendering suites cover tab shadows and window icons.

## Startup and shortcuts

Closing the active tab selects its right neighbor in tab order, or its left
neighbor at the end. As in Firefox and Chrome, a tab that joined the group in the
foreground and is closed before another tab is selected returns instead to the tab
that was active when it joined; selecting any other tab forgets that opener.

A tab counts as closed once its HWND is hidden or destroyed. When the active tab
closes, Windows activates the previously used window, not the window below it in
z-order, before discovery removes the closed tab. That is the opener in the case
above, so it needs no correction. Otherwise the group selects the successor on the
first of the closed tab's destroy event or the next foreground event inside the
group, which keeps the wrong tab on screen as briefly as possible. A tab hidden
while its window still exists waits for the window's destruction, or 250 ms if the
app keeps it: Chromium browsers hide the window they close and destroy it a moment
later, and a successor activated between the two was undone at the destruction, the
tab that took the foreground at the hide getting it back, so the tabs flickered and
the wrong one stayed in front. Discovery lets the hidden tab go, often before the
window is destroyed; the successor then waits the same way, the group looking every
16 ms whether the window it no longer hears from has gone. Whether the successor may
take the foreground by force is decided at the hide, as the foreground has moved on
by the destruction. The
successor comes up without the cross-fade a tab switch has: the window it would fade
from is the one Windows chose, not one the user was looking at. Selection preserves
the closed active tab across those early foreground events and does not activate a
background group. The previously used window can be outside the group,
such as the window that was active before a launcher opened the closed tab. A group
whose last foreground was the closed tab, or which lost the foreground to another
application within 500 ms of the close, is not in the background and still selects
the successor. Removing a visible HWND for a drag or ungroup is not a close.

Some applications, such as Notepad and Explorer, activate another window before
hiding the one they close, so the close first looks like a switch to that tab. A
tab hidden or destroyed within 500 ms of losing the foreground to another tab of
the group, with no selection since, is treated as the closed active tab. Foreground
events can also arrive out of order, after the successor was already activated; an
event for one tab while another tab of the group is in the foreground uses the real
foreground. When discovery removes the closed tab, the selected successor becomes
the active tab even if Windows still shows the tab it activated itself.

Minimizing the active tab likewise makes Windows activate another tab of the group
before the group minimizes it too. Neither activation selects that tab: the
minimized tab stays active, so a window that later opens into the minimized group
gets it as opener and closes back to it.

Plugins marked `IStartupInputPlugin` install global input hooks
only after the initial window scan and synchronous group creation finish. The
Alt+Tab replacement is likewise created after that scan. The main STA retains
the low-level mouse hooks, registered hotkeys and window reconciliation.
Initialization calls the owner-thread refresh directly so discovery completes
before input starts.

The keyboard STA owns each press, repeat and release, including presses that
pass through to Windows. It decides whether to swallow each event immediately.
The main STA publishes immutable settings, tab order, foreground key bindings
and switcher state. A gesture binding applies only while its published window
is still in front. If the foreground changed before the UI could resolve the
new bindings, pass the key through. Never read a UI cell, query a dispatched
service or inspect a control from a keyboard callback. Post visual changes and command execution
to the dispatcher captured on the owner thread. A queued switcher command
can predict the next mode until the UI has processed it. This preserves fast
chords and Alt releases that arrive before the first paint. Unregister hooks
before disposing their target queues.

Windows can silently remove a slow low-level keyboard hook. A failed registration,
a callback taking at least one second or a physical event delayed by at least
one second schedules a [one-shot check](background-timers.md). Stale presses
pass through without starting actions. Releases still clear captures. A fresh
callback clears that hook’s timeout. An idle message-loop stall does not trigger
recovery. A removal without an observed timeout can go undetected.

Repair starts at the oldest affected registration. Windows inserts hooks at
the front, so newer registrations are reattached in order to preserve priority.
Older hooks remain installed. Failed attempts discard only the replacements.
Only owners of timed-out hooks receive a recovery callback. Other owners keep
their pending actions and key captures. The input manager keeps only observed
physical modifiers still down on the same side. Missed input is never replayed.
Registered hotkeys use their own `WM_HOTKEY` route and keep their registrations.

The troubleshooting report's `inputDelay` section measures the age of mouse and
keyboard events at the main input plugin's low-level callbacks. Modifier key
releases also have a separate `modifierRelease` breakdown. Each records the
maximum and cumulative counts over 100, 300 and 1000 ms since startup. The delay
measurements exclude injected events. Counters track stale modifier presses
blocked during gesture cleanup (`skippedModifierRestores`), shortcut batches
Windows accepted only in part (`partialShortcutSends`) and batches with releases
still refused after a retry (`failedShortcutReleases`). Successful hook renewals
and failed attempts have separate counts (`keyboardHookRecoveries` and
`keyboardHookRecoveryFailures`). These count actions, since Windows does not
report whether a hook actually timed out. The report keeps no keys, positions
or input timestamps.
Earlier hooks and scheduling can also contribute. Events intercepted upstream or
missed entirely cannot be measured here. Measuring delays requires no polling.

The entry point installs exception reporting and acquires the single-instance mutex
before constructing services. `LifetimeScope` owns resources immediately and releases
them in reverse order, continuing when one cleanup fails. OLE drop targets revoke
registration before the native HWND is destroyed and balance `OleInitialize`.
Hotkeys reserve a new native registration before releasing the old one. A conflict
preserves the working shortcut and does not persist the rejected value.
While any shortcut box records (`ShortcutRecording`), every hotkey is released
so Windows can send the key to the box. Registration resumes when the last
recording ends. Saved shortcuts blocked at startup or on resumption are
retried when the foreground or command scope changes. Dispatch ignores
messages for keys currently released, suspended or unavailable.
While a shortcut box has focus and records, a temporary keyboard hook detects chords
already registered elsewhere before Windows dispatches them. The hook checks the
native focus for the editor's thread and probes using its own thread queue.
Only conflicts are swallowed and reported on the next UI turn. Ending recording
disposes the hook and invalidates queued notices.

Each command has a scope (`CommandScope`): a tab, group or split command's key is held only
while the command is `enabled` for the window in front, one with tabs, and more than one for
Next tab, since the command could do nothing with it elsewhere and the key would only be kept
from the application (Ctrl+Tab from a browser, say); the search, the palette, the group
editor, the workspace commands, the app switches and the window shortcuts are held everywhere.
The `WhileEnabled` scope supports commands that work with independent windows or depend
on a running focus session. The toggle can always end an active session.
Leaving focus releases its peek, exit and extension shortcuts. Peek requires
a mask. A new focus default yields to a chord already saved for a command,
list, window, group or tag. Explicit assignments always take precedence.
Adding the first tag or removing the last one also updates shortcut availability.
`HotKeyBindings.Hold` takes a predicate over registration names and registers or releases each
key to match; `Program.holdHotKeys` recomputes it on every foreground change, group change and
rule change, on top of the recording and full-screen suspension. An application can keep its
tab keys (`ShortcutRules`, `disabledShortcutPaths`, toggled from the tab menu or the palette):
with its window in front the tab commands' keys and the number keys are its own, as on a
window with no tabs, and so is Shift+scroll over its windows, whichever window is in front;
scrolling over the strip still switches tabs (`TabNavigation.wheelAction`). The rule is read
for the window under the pointer, as a group behind is scrolled too and can hold several apps.
A key set while let go is still registered once to be sure it is
free, then released again.

Window search includes grouped tabs and switchable application windows without
tabs, keeping each HWND only once. Ungrouped windows act as individual entries in
the existing group/recency ordering; helper windows and taskbar proxies are excluded.
An explicit search scope change is persisted as `tabSearchScope`. Missing or invalid
values retain the group default, while a saved global choice opens globally even
inside a group. Falling back to global when no searchable group exists does not
overwrite the preferred scope.

The tag browser keeps its scope separate from the user's query. It derives
member rows and counts from the same set of windows on the current desktop.
The expanded tree starts directly under the search box. Filtering within a tag
adds a row for its name, matching count and way back to the full tree.
This row and the palette's choice pages share an outlined back button. The
caption fits between the button and a right-aligned Esc hint regardless of
the number of window icons in a result.
Each tag has its own member rows, which borrow icons from the window list.
Matching a tag shows the whole branch,
while matching a window shows it under each of its tags. Neither view
overwrites the last ordinary search. `WindowTagSearch` indexes the open
windows from a read-only tag snapshot. The tag browser only filters,
expands and activates results. Tag editing, shortcut assignment and focus
remain available through menus and the command palette. Explicit `#` queries and command-line
tag arguments with that prefix remain supported. For `alt-tab-scope`, the prefix
distinguishes a tag named after the localized All windows action from the action itself.
The search parser accepts quoted names and intersects consecutive tags. Tag choices use synthetic row IDs that
never reach window activation. A tag shortcut is registered under its stable
`tag:<id>` key and shares the regular shortcut conflict checks.
The palette lists `manage-tags` once and indexes the former Edit tags caption.
The old `edit-tags` command remains an alias for saved gestures and command lines.
On reading settings, a lone editor shortcut moves to the manager. Two distinct
shortcuts continue to work.

`WindowTagActions` owns tag edits and the focus session on the main STA.
Group menus use `DispatchedWindowTags`. Opening the tag submenu requests the
same desktop counts as Manage tags. Painting tab dots only reads the saved snapshot.
Tag toggles and inline creation complete on the main STA before the open submenu
refreshes its checks and counts. Choosing New tag replaces the command with an
editor. Rebuilding the rows around that editor preserves the caret and draft.
Menus with an editor track the pointer independently of keyboard focus so
the row under it stays highlighted through a toggle.
The native menu falls back to the palette editor. Other actions are posted.
Only the clicked tab or an explicit selection can receive tags from the strip.
The background menu opens tag search. Manage tags opens the same searchable
list from the tab menu, tray, settings and palette. A row opens its members
and the pencil opens its properties. The member list can activate a window
or remove its tag. The add picker filters out ineligible windows and stays
open for successive additions. Both paths recheck membership before writing.
Returning refreshes the color and count while preserving the filter and selection.
The editor pairs each row with its tag ID so the pencil and trash can act on
the correct tag even after filtering. A click must start and end on the
same button. Both the trash can and the delete action in the details remove
the tag immediately, release its shortcut and remove it from focus.
The list stays open with New tag available when the last tag is deleted.
Painting reads an immutable tag snapshot. `windowTags` holds persistent IDs, names, colors,
rules and cycle shortcuts. `windowTagBindings` holds per-window inclusions
and exclusions guarded by PID, process start time and the window property
shared with tab customizations. A rule matches the native title or process,
independently of a renamed tab.

A tab carries up to three tag colors. `TabSprite` paints them as small dots
in one vertical column to the left of the app icon, including on icon-only
tabs. Their bounds use existing padding, so the first tag leaves icon,
stack and title positions unchanged. Active, hovered and pressed tabs use the
same tag color as the menu. When the tab background gets darker, its dots
lose the same amount of OKLab lightness, up to a third of their own lightness.
They keep their hue and stay opaque. A background that stays the same or
gets lighter leaves them unchanged. A close match in both luminance and
OKLab color gets extra contrast along the inside edge only. High contrast
uses the system text color. The menu draws
the check on a copy of the dot for assigned tags. Dots have no input handlers
or hit targets. Mouse input goes to the tab itself.
A switchable, standalone always-on-top app can be a virtual member. The
normal application filter still governs automatic grouping, and an explicit
merge checks the physical eligibility of every member again on confirmation.

The tab menu starts focus on the entire group, including for a multiselection.
The Groups submenu shares its icons and title measurement with the
Alt+Tab scope menu. Both show group names without a count column. The main
STA checks the strip token and membership on each selection. Changes present
the selected frames without activating them so the menu can keep input.
Live rows update the checks and switch between start and exit actions in
place. The command palette and shortcuts use the same toggle and quick-add
actions for a group or an independent window. Existing start-only, exit-only
and group-specific IDs still work in scripts and saved bindings. During
focus the menu and floating bar share a picker with one row per frame.
Opening the picker from a tab puts its group first. Choosing that group
presents the clicked tab.

`FocusMode` snapshots each added frame or tag as a separate selection
with stamped HWNDs. Its effective set is their union. Removing one selection
retains shared windows. Selecting a regrouped strip consolidates its previous
group selections. Detached members keep their own remove action and tag
selections stay intact. A close notification prunes the corresponding
handle and ends focus when the last target disappears. Each physical group presents
one matching tab and keeps its split panes together. The owning STA verifies
membership and defers presentation during a restore.

Following the Alt+Tab scope is opt-in for the current focus session.
Changes to the selected sources or their live members reconcile the whole
union in one pass. A window name-change hook is active only while following a
title or document rule, including windows without a strip. Unchanged stamped
members and frames skip presentation.
Unlinking or editing a focus selection keeps the other sources as snapshots.
Clearing the scope while linked ends focus. Ending focus leaves the scope intact.

`FocusOverlay` owns a nonactivating floating bar and one nonactivating black
layer per monitor working area on the main STA. On changes to the selection,
the layers rise and only the selected frames are presented. A short
[placement check](background-timers.md) puts the layers behind the selected
windows as asynchronous requests finish. The mask consumes both halves of a
click before opening a single exit command beside the release point. All
layers share one menu. A second press on any layer dismisses it. The exit
action checks its session before running on the next UI turn. There is no
persistent Z-order enforcement. Settings can change opacity in place or
switch between masking and minimizing.

The mask uses one elapsed-time fade for all screens, respecting Windows
animation effects and high contrast. A reversal reuses the current opacity.
Peek keeps the layers in place at zero opacity with click-through enabled,
so returning needs no foreground request or group presentation. A hotkey
captures the assigned chord and checks for release only during the peek.
Other entry points use a short timeout. Shutdown clears layers synchronously.
The bar and handle share the bottom edge of the first target's work area by
default. The handle fits inside the bar's padding, away from its buttons.
The bar draws its controls into an opaque layered surface before expanding
the window region. Only the clip changes during the animation. Hover and
timer changes update the image. The native buttons keep their hit targets
and accessibility names. A reversal uses the current extent. High contrast,
reduced motion and a failed layered transfer skip the transition.
The handle waits briefly on hover so a press can start a drag immediately.
The six dots also start a drag. Once the pointer crosses the drag threshold,
the handle takes capture before the bar hides. It follows the original
grab point or centers on the pointer for a drag from the dots. A fallback
samples the pointer only during a physical press. A drop saves the monitor
and the handle's relative position. The handle stays compact until the
pointer leaves, including after a rebuild at a different DPI. Losing
capture cancels an unfinished drag. If the saved screen is unavailable,
the controls use the target's screen. A notice moves up if it would cover
the focus controls.

`FocusOverlay` owns a `FocusTimer` independently of the bar's lifetime.
The collapsed handle shows progress for the current phase. The expanded
bar uses the same track width and adds the remaining time beside it. The
timer menu only starts a countdown or a Pomodoro. During a session the
bar exposes separate pause/resume and stop buttons. The command palette
reveals those controls without changing the timer or opening a menu.
A pause keeps the precise remaining duration and original phase length.
The countdown uses a monotonic deadline even if a late tick crosses from
Pomodoro work into the break. Finishing raises a nonactivating notice
and clears only the timer. Exiting focus cancels it without notification.

`FocusMode` remembers the original minimized state of windows it changes,
guarded by a property stamp against handle reuse. One minimize-start hook
distinguishes a real manual restore from a delayed foreground event. On
shutdown, each group restores surviving windows during exit preparation, after
its placement queue has been released and native owners detached.

The same form is the command palette (`Ctrl+Alt+P` by default), opened with the actions page
in place of the window scopes (`windows=false`); saved workspaces are restored through Restore
workspace…, which lists them. With one page there is nothing for Tab to go round, so the line
under the box only takes room for the way back from a command's choices. It is a row's
height, so a name chosen keeps its place as its choices or its box open under it. Each key closes its own box or
puts it up in the other's place. Each box offers what was typed when it last closed, selected,
so typing starts afresh; the actions chosen last from the palette (`recentActions` in the
settings file, eight at most) come first while nothing is typed and win ties after. Alt+Enter on a window in the search gives it a key
(`WindowShortcut`, kept by program path and name in `windowShortcuts`, registered as
`window:<app>|<name>|<code>`): pressed, it brings the window it was given to while that is open
(remembered in memory only, so windows with the same name can hold a key each), else the
program's window with that name, else its most recent window, and starts the program when none
is open. A window shows only the keys that would bring it, so of several windows with the same
name and no key given, as after a restart, only the most recent shows it. They are seen and
changed in the window search alone, beside each window's name. The actions page is one list: the commands (`Commands.all`,
those listed, in their categories, dimmed when they can do nothing for the window that was in
front, with their shortcuts beside them), then the settings by page, leaving out the catalog's
shortcut entries, which are commands already; a setting that is on or off shows a switch and
is turned in place by its toggle command, the palette staying up; a choice shows what it is set
to and, chosen, lists its values by the catalog's `choiceLabels`, the current one ticked, and
sets the one picked; a size or the leader keys asks for a value (`Ask`) in the settings pages' own
box under the line naming it: the box holds the value now, selected, a valid value is saved as
it is typed (`live`), as the settings pages save, Enter closes the palette, Esc goes back
keeping what was saved, and a value Enter cannot take is explained under the box; a colour shows its dot before its code at the right and is asked for
in the settings pages' colour box (`SettingsColorInput`) with its picker open, the palette kept
up while the picker has the keys, and saved as it changes through `PaletteEditing`, as the
Appearance page edits it; a page opens the settings window. What a setting's row does lives
in `SettingRows`, ahead of the commands, so a hidden command for each setting
(`SettingRows.commandId`, `setting-<id>` in kebab-case) does the same from a key of its own;
Alt+Enter is offered only while the chosen row can take a key. A row's value at the right is
kept while typing and worked out again once the value is set from that row. The tab
colour command offers what the tab menu does, with `AppTabColors` and `TabTitleColors` shared between them. Sizes and
the tab style are read and written by key (`SettingsCatalog.geometryNumbers`), so the palette
and the command line set them as any other setting. Rows are found by their caption, keywords and description in every
language, and matches are drawn in the accent colour, as the settings search shows them. A command that leaves a choice (`Choose`) shows its options in place under the
command's name, with Esc or Backspace the way back; a hotkey for such a command opens the
palette on them. Commands take the window that was in front when they were asked for, since
the palette is in front itself by then. A group's own tab position, alignment and auto-hide mode
live on its thread: the palette asks for them as it opens (`GroupInfo.readShownChoices`, posted
back, never waited for) and lists its rows again once they are in, the value beside each command.
The pages are built in `CommandPalette` and given to
`TabSearchForm` as `PalettePage`s. Alt+Enter on a command records a shortcut for it in a
`SettingsShortcutInput` over its row, as the Shortcuts page does: a key another command, a key of
the lists or another window has moves to the row pressed for, the box saying where it came from,
and a key another program holds is refused; every listed command can take one, kept under the catalog's key when the
catalog names the command and under its id otherwise. The Shortcuts page lists only the
shortcuts with a key to begin with, the window search's and the palette's first on a card of
their own; the palette gives every other command its key.

Opening either box reads nothing slow per row. Settings are read from one parse of the
file (`Settings.readJson`), dropped with every write: each row asking for its key parsed the
whole file, a third of a second on a large one. The window search shows each window's icon as
last read (`ImgHelper.knownWindowIcon`, by window and process) and reads them again in the
background for the next time.

The tab menu's actions are commands too. `IGroup.run` takes a `GroupCommand` (rename, reset
name, pin, close others or all, sort, move a tab, a tab's colour, icons only, dock, alignment,
the group's auto-hide) onto the group's thread: what the group keeps it does itself, and what the
strip owns it asks of the decorator through `commandRequested`, as a pick is asked. Taking a tab
out into a group of its own marks it as dropped, as a drag to the desktop does, and lets the next
scan start the group; moving it to another group goes through `addAfterDetaching`. The app
toggles (tabs, auto-grouping and number switching for the app of the window in front) and the
workspace choices (restore by name, delete) are commands as well.

A pinned tab (`PinnedTabs`) is a property on its window, as its tab layout is, so it stays
pinned in whatever group the window moves to and when WindowTabs starts again, and goes with the
window. The group keeps its pinned tabs first (`keepPinnedFirst`, as a window joins or a tab is
pinned or unpinned); a drag, Move tab and sorting keep each tab within its part, and closing
tabs together leaves the pinned ones. A pinned tab keeps its icon and title, the system icon
font's pin (`PinGlyph`, its fill and outline) drawn where its close button would be.

The group STA keeps stack membership and expansion in `TabStrip`. `TabStacks.layout` builds
a visible row from the full window order. A folded stack occupies its first member's slot
and shows its most recently used window. The leading capsule keeps its count in both
states. It has a solid fill when folded and an outline when open. Dropdown entries
keep duplicate titles intact. The
window handle identifies the checked item and the selection. Only untitled windows
fall back to a position number. The dropdown follows the lifetime of its own menu,
independent of accordion expansion. On very narrow tabs the count takes priority.
Only the stack control changes expansion, so activation preserves the row.
The wheel and next/previous commands use the visible strip order. A folded
stack contributes its displayed member. An open accordion contributes all its members.
Ctrl + scroll and the move commands share `MoveTab`. A folded stack or a loose
tab moves past whole neighbouring stacks. Inside an open accordion, a step
reorders only the stack's own slots, keeping other windows in place even if
the saved order interleaves them. Both moves stop at the pin boundary.
The group STA posts changes in stack styles and whether a folded stack fills the
strip to the main STA. This keeps commands and hotkeys current without opening
the palette. A lone folded stack releases shortcuts that need another visible tab.
Numeric shortcuts keep the full window order used by the number hints.
Side columns align using their folded height. An accordion reveals full-size
rows below its head and moves the following rows down. Only the space missing
at the bottom lifts the column. The owner keeps its final layout while the
layered window, shadow and pointer targets follow each animation frame.
Selection ranges, Close others and Close tabs to the right or below follow visible
tabs. The menu captures its targets when it opens and skips any that have since left.
Number hints and title-bar drops temporarily expose every member.

The group switch `StackState.byApp` overrides automatic stacking for the whole group.
`None` follows the global mode. Switching back to the global value restores inheritance.
The current-app switch marks matching windows with `AppTab` when the group switch
is off. New matching windows join while a marked member remains. Toggling the group
clears local app markers and preserves manual stacks and individual exclusions.
The global mode still determines how stacks open, with an accordion as the fallback
when the global mode is off. The tab menu, group editor and palette share this choice.
`GroupRestartState` restores it on the first returning window and `GroupMenuChoices`
carries it across a taskbar rebuild. A rebuild snapshots the full stack state before
the first detach and restores membership, styles and expansion after the last arrival.
Members moving between groups adopt the destination's switch. Manual stacks and
individual exclusions take precedence over automatic app
matching. `WindowTabStack` records the manual stack identifier or exclusion and any
local display choice on each open window, scoped to its group through `WindowGroupToken`.
A restart restores membership and display choices with stacks folded. Moving a single
window to another group clears its old choice.

Dragging a single tab in an open stack reorders only its members on the same side of
the pin boundary. The drag uses the original slot midpoints and replaces only those
slots in the full order, so interleaved windows keep their positions. In the same
group, the two halves of each member of another open stack accept a drop before or
after it. The group thread captures those slots at drag start so changes in the
preview cannot move the target under the pointer. The preview uses the same
membership rules as the drop. Releasing commits membership and order together
before uncovering the strip. Returning to the original bounds resumes sorting.
A dropdown keeps capture until the pointer crosses its edge, then hands the
pressed member to the same drag controller. Dropping beside a stack keeps the
member separate even if the destination has other windows of its app. If the
last remaining member returns to automatic grouping, both the preview and its
drop targets reflect that change.

Dragging the leading capsule, a folded stack or a selection carries each touched
stack once in member order. The preview keeps folded slots
and expanded runs, and neighbours cross at the midpoint of the whole run. A single
tab's visible drop slot maps back to the first window of the following block in the
full order. A batch released in its own strip commits the preview order on the group
STA before uncovering the row. A transfer rebuilds stacks from the windows that arrived,
keeping their display choices. Automatic stacks remain automatic when the destination
has no other eligible windows of that app. Otherwise the incoming stack gets a manual id.
A whole group dropped by its title bar also carries manual membership and individual
exclusions. It reads the stacks independently of the temporary drop slots.

A horizontal expansion starts at the folded slot and shares the space to its right.
`StackMotion` interpolates those edges without keeping icons alive. Hit testing follows
the painted geometry and ignores moving close buttons. The final layout is available
immediately to previews and commands. Toggling stacking by app for a group
or a single application interpolates the union of the old and new slots.
A second click starts from the current painted bounds. Disappearing slots
collapse at the nearest edge, including in vertical columns.
The open stack and horizontal colour stripes
share one two-logical-pixel line on the window-facing edge. The line leaves three
logical pixels free at each end of the stack. Each coloured member paints its own
segment and the line bridges seams between members.

A multi-selected tab uses the selection highlight in place of its fill or stripe until
selection clears. The check mark floats over the icon without taking clicks. The
multi-selection menu targets visible selected windows
in strip order. Its colour operations leave remembered title, group and application colours
alone. Cancelling a preview restores each window's individual override.
Clear color is available for individual overrides and, on a single tab, for
saved app, exact title and group colors. Substring rules remain in the title
color manager.

Resting on a tab, the tip shows a title cut short in full (`TabTitleTip`). With the hover
preview on, a tab behind also shows its window under the title: printed off the strip's
thread, shrunk to fit (`TabPreviewPicture`), and dropped if the pointer has moved on by then;
a minimized window's stand-in, its app's icon, is drawn on the strip's thread.

The command line (`CommandLine.parse`) asks for a command by id, a workspace by name, or
programs to start into one group. A start that finds a copy running sends its arguments to it
over a named pipe (`CommandPipe`, per sign-in session; `CommandServer` listens in the running
copy and answers on the main thread) and prints the reply to the console it was started from
(`ConsoleOutput`); without a running copy it starts one, which does the request once its first
scan is over. An explicit workspace or named template takes the session restore's
place. A template client passes foreground permission to the connected server
before sending its request so the tray process can activate the launch. A command-line group
gets a minute to match its windows. A bare executable name supplied to `--group`
can match by file name during the three-second handoff period. Explicit paths
still require a full path match for handoffs. The first match creates a manual group. Its final
tab order follows the command line.

With nothing typed the list keeps that group order. Once a query is typed the
matches are listed best first, without group separators, and the first one is the
initial choice. Word-start matches rank above word-internal matches, then earlier
positions of equally strong matches, then windows on the desktop in view, then
recency. Each query term uses its strongest, earliest occurrence across the title,
original title and app name; quality and position are summed across terms, so
changing query word order does not change the order. A window the shell cloaks
because it is on another virtual desktop shows that desktop's name, or its number,
after the app name.

## Workspace data and background work

Workspace schema 3 stores placement points and rectangles as separate objects
and an optional per-group tab layout (position, logical width, both alignments and,
for a row dragged to a place of its own, `rowPosition`).
Groups with explicit taskbar and auto-hide choices store `combineIconsInTaskbar`
and `autoHideMode` respectively. Missing choices inherit the global settings.
Pinned groups store `alwaysOnTop`. Workspace and session restores apply these
choices when creating the group.
Saving collects layouts asynchronously on their group STAs and publishes the
workspace once all snapshots complete. Restore queues the saved layout before
adding windows. Schemas 1 and 2 still load; absent or damaged layouts use current
defaults (or remembered choices on live windows), and a damaged layout does not
discard its group or windows.
The reader accepts the previous flat placement format, validates each entry, and
retains valid siblings. Unsupported schema versions are read-only. Rejected data
is retained in `workspaceRecovery` on subsequent save. Opening the workspace page
does not save or migrate its contents. Title regexes have a 100 ms match timeout.
New workspace snapshots record the executable path alongside each title. Restore
first matches both (paths ignore case) for every saved window in the workspace,
then falls back to the title alone for windows still unmatched, so an app updated
into a new folder is still found without taking another saved app's window. Older
snapshots without a path match by title. The saved window array retains tab order, while each window's zorder
restores stacking separately. Normal bounds are fitted to a current monitor's
work area using WINDOWPLACEMENT workspace coordinates; moved layouts discard stale
minimize/maximize points. Restore reports restored, missing and failed windows and
restores monitoring in
`finally`.

`LatestWork` runs one scan at a time and keeps only the latest pending request.
Cancellation is cooperative between native calls; it cannot interrupt a Win32 call
already in progress. Generation checks discard queued stale results, and stale node
trees release their owned icons. Closing the view cancels its worker.

## Group templates

The Workspaces tree's Restore selected action accepts either a workspace or one
of its groups. A group selection passes only that group's saved windows to the
existing restore pipeline, including placement, tab layout, missing-window
reporting and retries. It neither rewrites the snapshot nor changes the last-used
workspace shortcut target. Individual saved window rows are not restorable.
The first pass requires the saved title rule and, when available, the app path.
A partial match cannot pull windows out of a larger live group. Missing apps
can be started even when another group uses them. Only newly visible candidates
with the saved path can use app-only matching on retry. All restore modes exclude
handles already placed by earlier attempts.

Manual workspace and group restores reuse matching windows before requesting
missing ones. The Workspaces page and command palette share the default-on
`workspaceLaunchMissing` setting. With it off, the result dialog still offers
the manual launch action. The first request starts each eligible app once.
Only apps that supplied a window get additional requests for remaining windows.
Startup session restoration continues to use its own mode. Both use the main STA's
`WindowLaunchTracker` for missing apps. A single launch can supply multiple windows.
The batch collects them for 1.5 seconds after the last arrival once all launches
have responded, with a 20-second deadline. Only handles collected by that batch
are candidates for its retry. The initial restore still searches existing windows.

The settings page and command handlers share one manual restore on the main
STA. It starts before the command's delayed scan and stays active through both
launch attempts, even if the user dismisses the progress dialog. A manually
restored group is marked as hand-made before its first member arrives so that
automatic grouping leaves it intact. Transfers use `addAfterDetaching`. The
destination waits for staged transfers and pending adds to finish before it
applies the saved tab order and split on its own STA. Each retry rebuilds the
order from the saved indices of both earlier and newly restored windows.
While transfers are pending the main thread asynchronously samples each
destination's actual tabs, then requests a final snapshot after its queued
layout. Confirmation stops after five seconds without membership growth or
twenty seconds overall. Only live windows confirmed on a live destination's
strip and still in its desktop snapshot count, so a stalled transfer does not
invalidate an entire group. Independent windows must be outside all groups.

Group templates are launch recipes under a separate `groupTemplates` settings
object (schema 1). They do not change workspace snapshots or session restoration.
Each template has a stable ID, a name and an ordered list of targets, arguments
and working directories. Saving captures only the current group. Explorer's
active location is queried off the main STA. File-system folders, including
Desktop, keep their paths. Home, This PC, Recycle Bin, Network and Gallery
use stable Shell targets for both launch and window matching. These virtual
locations cannot receive file drops. If Shell.Windows misses a window, capture
checks the Windows 11 address bar for a supported location and verifies that
any resulting directory exists. Unreadable Explorer tabs join the skipped
items warning, including queries still pending after three seconds.
Saving assigns a unique numbered
name immediately. Double-clicking the saved template opens the editor for
renaming, adding or removing targets and supplying launch arguments.

Quick saves skip unidentified launchers and missing files or folders on fixed
local drives. A single warning lists skipped items. If no items remain, no
template is created. Editing an existing template requires all items to pass
these checks. A failed edit leaves the original recipe intact and the editor
open for correction. Unavailable network paths and
removable drives remain in the recipe. A working directory that fails validation
keeps the editor open for correction.

Packaged apps retain their image path and an optional registered application
ID (`appId`). Older recipes can resolve a versioned WindowsApps path by
package family and an unambiguous package-relative executable in the current
manifest. A unique package-scoped execution alias preserves arguments and
working directory. Without an alias, activation by application ID accepts
arguments only, so an explicit working directory produces a diagnostic.
Discovery matches the current executable or application ID, not the alias.
An existing frame is eligible only if it was cloaked and empty before activation
and now hosts the newly started process with the requested application ID.
An unidentified shared host still cannot stand in for a specific application.
Workspace snapshots also retain the application ID for shared host windows.
Restore, relaunch and template conversion use that identity. Only a frame's
own child establishes its hosted identity. Matching a detached child by title
is limited to choosing a display icon.

Template actions use posted `IProgram` adapters. Templates, new tabs, command-line
groups and workspace launches share a main-STA tracker and a single timer for
window discovery and attachment checks. New tabs keep the requesting group and
anchor. `PlaceNewTabAfter` joins the anchor's stack when the window arrives.
Passive placement uses `PlaceTabAfter` and only changes the order.
`GroupPlacement` transfers windows and reads confirmed membership on
the destination STA after pending adds. Each template launch
issues all launch requests in recipe order without waiting for a timer tick
or an earlier window. Every open starts a separate run, even if the
same template is still launching.
Each new HWND can satisfy only one launch. Direct process matches take priority
over handoffs. A hidden `PseudoConsoleWindow` links a live console client PID
to its specific terminal owner HWND. The pre-launch snapshot excludes existing
terminal windows even when they host a new console tab. Folder launches require the exact Explorer
folder. A snapshot of existing top-level HWNDs excludes windows that predate each
launch. A New tab request from Explorer or the group editor can also use a folder
window that Explorer prepared in advance. The window must have been hidden,
uncloaked, unminimized and ungrouped when the request started. It must then
become visible in the same process and pass the usual application matching checks.
The matching timers start once the batch has issued all launch requests,
so slow activation cannot consume the first item's discovery period.
For three seconds after dispatch, any executable can hand off to a new
window with the same executable path, even if the launched process stays alive.
A document handoff requires an exited or absent launcher, the associated executable
and a title containing the file name. Browsers
and Explorer request new windows by default; explicit arguments remain unchanged.
No app-name or title fallback takes an existing window. An application that
reuses an old window or opens only an internal tab may time out instead of being
grouped. Shell folder queries retry while a new
window is still initializing.

While a template is still waiting for windows, a chooser can close after it
has already joined the group. A destroyed executable window frees its slot
again. If no other member remains, the next match creates a fresh group.
Moving a live window never frees its slot. After the three-second handoff
period a template stops waiting for an executable if its launcher has exited,
a pre-existing window of that exact executable is still open and no window
has matched that app in this run. Other slots normally wait twenty seconds.
Only a slot whose window disappeared can wait up to one minute from launch
for a replacement from a verified process. No user input is tracked. Beyond
the short path-only handoff, a resident process must match the recorded
executable path, PID and process start time. The tracker cannot distinguish
another new window opened by hand in that same process during this interval.
Completed templates stop tracking immediately.

Discovery can assign a verified new window directly to the template group.
Windows discovered before verification transfer through `addAfterDetaching`,
waiting for their previous group to finish cleanup. A group-STA acknowledgement
confirms each attachment independently. A final asynchronous membership read
excludes closed or moved tabs from both the success count and the final order
without moving them back. The final order follows the
recipe. Failures leave successful items in their group. The next open always
launches the entire recipe in a fresh group. The template captures the pointer's
monitor before starting any app. The group seeds its first frame on that monitor
if still connected. Workspace restores keep their own positioning.
Confirmed template items keep
their process handles until the run finishes or the tracker is disposed.
During a multi-item template launch, only its matched tabs ignore shell flash
requests. After the final tab order is queued, tabs that never flashed accept
alerts immediately. A burst that began during launch can continue pulsing.
Ignore its repeats until focus returns, the gap exceeds 1.5 seconds or five
seconds have passed since completion. This uses event timestamps without a timer.

## Settings and diagnostics

The group editor uses [virtual desktop pages](group-editor-virtual-desktops.md)
when the shell can enumerate desktops on a supported Windows build.
Desktop queries, switches, renames, creation, removal and cross-process moves
run on a worker. The main STA owns the draft and its app icons and coordinates
each taskbar owner through the group's STA. Adding or removing a desktop
updates the draft and its undo and redo history after shell verification.
While the desktop bar is available, a separate MTA holds the editor's shell
view, waits for desktop change or
close notifications and releases only the view pin it created.

The group editor lists eligible windows even when app rules disable tabs.
Saving a move into a group gives just that window a temporary exception on
the destination group. It follows transfers and taskbar rebuilds. Detaching,
closing or restarting clears it. Discovery still applies app rules to new
windows, and temporary members are omitted from remembered groups.

The editor captures strip order, activation order, split layouts and immutable stack
state in one read on the group STA. Each folded stack occupies one tab showing its
most recently used window. The editor opens both stack styles inline so several
stacks can stay open together. The capsule keeps the count and indicates the
desktop style with a vertical chevron for dropdowns and a horizontal chevron for
accordions. Opening and closing stacks affects only the editor. A 150 ms transition
moves the tabs, underlines and live thumbnails together when Windows animations
are enabled. A second click reverses from the visible frame. Every visible window
has one card and at most one card thumbnail.

Dragging the capsule moves the whole stack. The move buttons and Alt + Left or Right
cross a neighbouring split in one step, including parked splits. Dragging a member within its stack
changes only its slots in the original order. Dropping on the left or right half
of a member in another open stack inserts before or after it. Dropping on a folded
stack appends to it. Gaps outside the underline detach a member. Targets stay in
place until release and each drop is one undoable edit.
Both menus use `TabStacks.plan` for availability and membership changes. A new tab's
temporary identifier is replaced in stack choices when the window arrives. On save,
only changed choices, styles and expansion flags are applied to the live strip.

The group editor's `groupEditorPreviews` preference is shared with the command
palette through `SettingsCatalog`. Adjacent preview groups that fit within half
the available width share a line without reordering groups. Larger groups use the
full width. Expanding a group keeps both preview bands and all cards in their
original positions. A separate full-width content panel opens below their shared
line, pushing only subsequent lines down without changing draft order. Preview
drags only show a destination until release, so changing membership cannot resize
or remove a drop target mid-drag. Preview cards wrap in the existing tab order
and preserve the draft, expanded split and scroll anchor when toggled. Only visible
cards register DWM thumbnails; their source rectangles are clipped with the viewport
so scrolling does not distort the image. Hovering never opens a separate window
preview. Clicking a card expands or collapses the split editor with a short
transition; subsequent rows and their inline thumbnails move together while the
selected row's cards stay in place. Closing releases all DWM registrations.

Taskbar button visibility is remembered per HWND, so unchanged z-order
notifications do not repeatedly call Explorer to add or delete a button.
A new Shell_TrayWnd handle invalidates this state after Explorer restarts;
removing a tab forgets its state so HWND reuse does not inherit it. Ownership
release still happens independently of the visibility cache.

`WINDOWTABS_STARTUP_TRACE` enables phase timings for the first 15 seconds of a
launch. The background writer stops after 16 seconds; the default performs no
file writes. Events contain phase names and durations rather than window titles
or executable paths. The isolated comparison host is documented in
`tests/StartupPerf/README.md`.

`WINDOWTABS_CHECK_THREADS=1` makes WinForms refuse a control touched from a thread not
its own, as it does under a debugger, in the app and in the test hosts. The suites pass
with it set; a run with it finds what a debugging session would stop at, such as a helper
window's handle read on the group thread instead of the chrome thread that owns it.

App grouping rules map each executable to one persistent target group ID and name,
with an enabled flag. Paths ignore case; titles do not participate. Older exports
normalize title rows into the first application mapping per executable. The main
STA evaluates the mapping for newly discovered windows, joining a rule-created
group only after compatible desktop membership is confirmed. Target IDs survive
taskbar group rebuilds. Enabled mappings exclude their app from legacy automatic
grouping in persistence, runtime selection, and the Group by app checkbox.
App Rules places a group-root application tree below its app list, with the new-app
default in the header. Empty group roots persist independently of their applications.
Changing an enabled mapping uses the established app regroup path; disabling or
deleting one leaves legacy automatic grouping off until the user enables it.
The editor posts `regroupApplications` to the main STA. It enables the affected
apps once and removes only eligible automatic or rule memberships. Enabling
automatic grouping uses the same path. A tab rename rechecks only that window
and moves it only if its rule target changed. Removal notifications rediscover
windows after native cleanup without toggling tabs off during the refresh.
`StartupGrouping` exercises both startup and the actual editor/service boundary on
a hidden desktop, with isolated settings and explicit fixture HWNDs.
Dragging does not create rules.

`SettingsCatalog` shares setting IDs, labels, boolean defaults, numeric
ranges and choice values between search and editors. Appearance values are normalized
at load and update boundaries. Display text comes from `Strings` as `LocalizedText`
and is shown with `tr`. `Localization.languages` lists the
supported languages, and the `language` setting overrides the Windows display language.
Diagnostics report resource counts, scan timing and an allow-list of non-identifying
settings; paths and titles are excluded. Full settings export is a
separate user-selected action and reads the current in-memory root, including pending
debounced edits.

### Translation tables

Edit the keyed TSV files in [Resources/Locale](../WtProgram/Resources/Locale/).
[PackLocales.fsx](../packaging/PackLocales.fsx) writes one shared key table in
English source order and one file of escaped values per language in `Locale.zip`.
It matches keys by name so translators can reorder rows independently.
Missing entries use English at build time. Empty values remain empty. The
[release checks](releasing.md) still require complete translations.

`LocaleStore` builds the index under the load lock before publishing any
language table. The index is then read-only. Opening one language reads only
the index and that language's values. Multilingual search can load the rest.
The Architecture suite compares every packed value with its source by key.

## Lists

`SettingsTreeList` is the one list control: App rules, Workspaces and the Alt+Tab
switcher use it. It is owner-drawn with `SettingsColors` (so it follows the theme),
sizes everything with `Dpi`, and takes plain `TreeListItem` rows: a tree column with
chevron and icon, text columns and check-box columns. Items do not own their icons;
views dispose icons they create (`ImgHelper.disposeItems`). It replaced the vendored
2009 TreeViewAdv library.

### Emoji search data

The picker reads `catalog.tsv` from `EmojiAnnotations.zip` and at most one
additional language table. The row index joins each localized label to its
emoji. Preserve the order in `EmojiCatalog.txt` and regenerate all tables
together with [the importer](../packaging/import_emoji_annotations.py).
Install the [packaging requirements](../packaging/requirements.txt) and
pass the directory containing the two pinned CLDR archives listed in the
importer's header. Normal builds use the checked-in ZIP.

`EmojiCatalog.find` checks each search word against both names and keywords
by substring. The base catalog keeps the first copy of each extra keyword
and omits terms already covered by a name. A row with no extra terms has
three fields in the source and an empty final field in the ZIP. If matching
changes, recheck this rule before updating the catalog. Run `GroupOperations`
for multilingual search and `TabShadow` for rendering.

## DPI and stress verification

The manifest opts the process into PerMonitorV2. WinForms rescales forms only when its
`DpiAwareness` option is PerMonitorV2, which it normally reads from a .config file;
`Dpi.enableWinFormsRescaling`, first in `Bootstrap.main`, supplies it so the exe ships
alone. WinForms owns form rescaling; `Dpi` tracks the current UI thread's scale for
custom painting and lazy page creation. GDI sizes point fonts at the system DPI, so
settings UI takes its fonts from `SettingsUi.font` (and `bodyFont()` etc.), which sizes
them for `Dpi.value()`; a fixed `new Font` comes out too large or too small on a monitor
with another scale. Native groups recompute appearance from logical values when the
host monitor changes. Fonts and shadows are rebuilt for the new scale and disposed.
Never scale persisted settings or an already-scaled appearance snapshot.

A settings page is nested auto-size `TableLayoutPanel`s, where each layout measures
every row below it. `SettingsPage` therefore keeps its panels' layout suspended while
it is built, and `DesktopManagerForm` lays a new page out at the host's size before it
has window handles (`Prepare`), so it lays out once. Showing a built page again drops
the layout WinForms would run for every panel; a new size still arrives through the
host. Add rows through `SettingsUi` helpers and keep the release out of `OnLayout`.
WinForms drops layouts a control asks for during its own.

Moving the settings window at the same scale needs no new layout. On a title-bar
drag (`WM_MOVING`), the first `WM_GETDPISCALEDSIZE` arrives before PerMonitorV2
updates child fonts. `SettingsDpiMove` copies the client area into a memory DC and
temporarily reparents the top-level child HWNDs to a hidden window on the original
monitor. The managed control tree stays intact. Windows moves, scales and snaps
the real frame while the form paints the copy. Border resizing uses live layout.

At the end of the drag, the form restores the children and applies the final
`WM_DPICHANGED` once at the drop bounds, with redraw suspended until the frame
and controls are ready. A round trip to the original DPI skips rescaling.
`HoldForDpi` suspends panel layout while WinForms scales the visible page.
On a drop at a new DPI, inactive `SettingsPage` HWNDs stay on the hidden window.
Selecting a page restores its native parent and scales the children once from
their last layout DPI before showing them, avoiding drift in fixed rows. The
last page to return releases the hidden window. Closing settings also restores
any remaining children before the form handle is destroyed.

`DpiLayout` sends repeated `WM_DPICHANGED` transitions at 96/120/144/192 DPI to a real
form under the production manifest and startup option, and checks that a settings page
first created after a change has fonts for the new scale. It also counts settings page
layout passes on opening, switching and rescaling, and checks that fixed sizes do not
drift over moves made while a page is hidden. Architecture tests measure GDI,
USER and process handles across 100 native group cycles after warmup. These tests do not
replace physical mixed-monitor dragging, sleep/resume, Explorer restart or multi-hour
soak testing; those environmental scenarios still need manual validation.

## Mouse gestures

Holding the right button and drawing one or two strokes along the four directions runs what the
stroke is bound to (`MouseGestures`, kept as `mouseGestures` with the switches
`enableMouseGestures`, off until asked for, and `showGestureHint`). A binding runs a command of
`Commands.all` that runs at once, or sends a key in the hotkey control's encoding to the window
the stroke was drawn over, brought to the front first since its press was kept from it. The
gestures every app has (`everywhere`) apply unless an app has its own for the same stroke; an
app's switch off leaves it the right button and every gesture. An app with a preset
(`MouseGesturePresets`: browsers and File Explorer) joins the list the first time a window of it
comes to the front while gestures are on; one removed by hand is remembered in `dismissed` and
does not come back. Reset keeps the table with the other app rules.

`MouseGestureInput` reads the low-level mouse hook's events first, on the main thread, and does
nothing slow there: only the right button's press, release, the other buttons and, while a
press is pending, the moves. A right press locks the top-level window under the pointer and uses its app bindings for the
whole stroke. The desktop uses Everywhere bindings and the taskbar keeps its native right click.
A matched command receives the locked window. A shortcut requests focus for that window and
is sent only if it becomes foreground. An independent foreground change during the stroke cancels it. Released
within 10 logical pixels of where it went down, the click is sent again; held there for 300 ms,
or another button pressed meanwhile, the press is sent again and the rest goes to the app, as a
right-drag in File Explorer needs. Further, it is a stroke: the release is kept too and the stroke
read (`MouseGestures.read`, steps of 8 logical pixels at the monitor's scale; strokes shorter than
24 pixels dropped as wobble and the rest joined, then those under 18% of the whole dropped as the
small detour of a turn; a path with less than 70% left is a scribble and not read). Another button
pressed while the stroke is drawn gives it up: that button's press and release and the right
button's release are kept from the app, and nothing runs. What it does runs posted after the hook
returns. Presses and keys sent again carry their own `dwExtraInfo` marks so
the hooks let them by. A shortcut temporarily releases held modifiers. The
switcher ignores those releases and the intervening keys when waiting for Alt
to be released. An intentional Alt+Tab marks its final Alt release separately.
Each restore includes a matching release in the same input batch. For a side still
held, the input hook allows the marked press and suppresses its marked release.
For a side already released, it blocks the press. External releases count even
if their source bypasses shortcut bindings. Switching input desktops clears
that state. If Windows removes the hook after a timeout, the matching release
still reaches Windows even if the restore press already went through.
After a partial send, cleanup sends only the missing releases with their original
markers. It retries a refused release batch once without waiting or polling.
Windows keeps input from crossing the integrity boundary, so an unelevated
WindowTabs cannot send gestures or keys to an application run as administrator.

`GestureHint` is the note by the pointer while drawing, updated from a 16 ms timer, never from the
hook. `GestureGlyph` draws a gesture as a dashed line from the circle where the button goes down
to an arrowhead, whole or part way for an animation; the page, its dialog and the note share it.
The Gestures page draws its app list and table itself (`MouseGestureEditor`): each row's
picture plays once as the page or another app is shown and loops under the pointer, and stands
still with the system's animations off. Its dialog (`MouseGestureDialog`) offers the 16 gestures
to pick from, keyboard and screen reader included, and a box to draw one in with either button.

## Number shortcuts and tab colours

The first press determines whether repeats and the matching release go to
the foreground application. The input manager tracks physical and simulated
keys separately across mappings, number shortcuts and the leader. A popup
or recorder opened during a press respects that decision. Releases clear
the capture even during recording or full-screen pause. Ordinary typing
outside leader mode skips tab and application lookups for number shortcuts.

Direct number shortcuts retain Ctrl as their installation/reset default. They pass
through when the target is absent or already foreground. Alt selections inject a
marked menu-mask key; the keyboard hook ignores that marker. Per-app rules apply
only to direct shortcuts; an app that keeps all its tab keys (`ShortcutRules`) keeps
these too. Global numeric shortcuts retain their enabled default.
Per-app rules also default to enabled; the tab context menu toggles a
case-insensitive set of disabled application paths. The settings pages do not expose
these rules. The independent leader (Alt+F, disabled by default) arms the
foreground group for ten seconds and posts badge visibility and the selection-key
order to its STA. Unique letters, digits and unshifted US punctuation are configurable;
the default is 123456789. Badges replace inactive tab icons at full contrast; the
active tab keeps its index but has no badge. Selection keys
and Escape capture matching releases; other keys cancel and pass through. Mouse
buttons, foreground changes and timeout cancel the leader.

The palette has 16 colours: seven main colours, eight extra colours, then grey.
The menu uses this order; stored indices stay unchanged. By-window allocation cycles
through indices 1-8 and grey only, the most distinct hues, so neighbouring tabs never get two
similar colours; the rest are picked by hand. Colours ignore icons: on filled tabs `IconRim`
edges each icon in translucent near-black, so an orange logo stays clear on red or pink
whichever way the colour was chosen. By-app colours retain their stable hash over all sixteen.
WindowTabColors is owned by the main STA. By-window indices and per-window overrides
stay with the HWND across group transfers and are removed when it is destroyed.
App colours keep their path, match it ignoring case and survive settings reset with
other app rules. Palette colours are stored by index (`palette:N`) so they follow the
light or dark theme; only custom colours are stored as `#RRGGBB`. A group asks the main
STA for a tab's colour when the tab appears, a colour setting changes or a new title
changes the matched colour. Each group caches the matcher for a window when it joins or
the rules change. Exact and contains rules apply across apps. The matcher filters out
other apps' handwritten patterns before checking titles. A tab rename triggers the same
check as a window title change. The matcher tries the custom name first and only reads
the full window title if needed. For each name it checks exact matches before patterns.
During a move or resize the group records affected windows and checks each
once on release. The main STA caches each window's process path.
The rendering priority is attention, window override, title colour, group colour, app colour,
automatic colour.
High contrast suppresses tints, and tints never make an inactive tab raised. A stripe leaves
the tab colors in place; a fill colors the whole tab, the active one in its color and the
others in a paler shade on a light bar or a deeper one on a dark bar. Whether the
lighter or darker tints are used depends on the bar's own luminance, not the theme mode,
so a custom palette with a dark bar in the light theme still gets readable tints.
NativeContextMenu owns copied HBITMAPs until after its menu is destroyed; callers
retain and dispose their source images. An item image replaces the check mark, so a
checked item gets a copy with a mark drawn on it. Custom tab colours open `ColorPickerWindow`,
the settings picker with its code under it, centred over the window being coloured. Menus and
commands compiled before it reach it through `ColorPicker.show`, which `Bootstrap.main` sets.
It is a window rather than a drop-down so a click in another app closes it: Enter or a click
elsewhere keeps the colour, Esc gives the previous one back.
Tab right-click menus use ThemedContextMenu with the shared SettingsColors palette,
including submenus, check marks and shortcut text. Each menu owns copies of its
images. Closing releases the auto-hide hold immediately; disposal and the selected
command run on the next UI timer turn, after WinForms finishes closing the menu.
The group's exit also disposes its last menu. NativeContextMenu remains in use for
the drag-and-drop action menu.
While a themed menu is open, its group STA owns a low-level mouse hook so clicks
in other processes dismiss it too. The hook posts dismissal to the menu thread,
always passes input through, and is removed on close or disposal. Hit testing
includes visible submenus and their rounded regions.

Custom tab icons use the same window lifetime validation and persistence as names
and colours. The main STA publishes immutable path snapshots; each group owns its
custom icons and disposes them when replaced, removed, or shut down. By default the custom
picture keeps its full size and the original app icon appears as a bottom-right
badge with its own overflow space. Each tab can swap the two icons or hide the
badge and reclaim its space. The layout follows the window independently of the
picture. The menu previews borrow the strip's icons and use a sample star until
a custom icon is set. File loading is shared with taskbar icons. Missing files
fall back to the original. The tab menu and command
palette share the picker and group command, including restoring the original icon.
The taskbar icon picker uses the same categories and file validation. Stable `builtin:`
IDs select Windows stock icons or coloured system-font symbols; file paths select
custom images. `recentTabIcons` keeps the last ten distinct icons shared between
tabs and taskbar groups. File paths ignore case, emoji and text match exactly,
and built-in Windows icons are excluded. Restoring an icon is an action; the selected
choice is labelled Current without covering its preview. Common menu symbols use
contrast-adjusted colours, or the system menu foreground in high contrast.

Pasting a complete web address or domain starts an icon lookup immediately.
Typing an address requires Enter or the fetch button. Only confirmation applies the icon.
The initial GET retains the path and query but omits the fragment. The response
is decoded as an image or inspected for HTML without another page request.
Relative icon URLs resolve against the final page URL. The picker checks icon
links, including `prefers-color-scheme` variants, with `/favicon.ico` as a
fallback. Only HTTPS is accepted. Redirects and page icons stay on the same
site and port, allowing a `www` alias. Each request pins a resolved address
while retaining the original HTTPS host for TLS. Loopback and unspecified
addresses are rejected, including mixed DNS answers. Private LANs remain
supported. For GitHub the picker knows the two official
PNG paths on `github.githubassets.com`. Requests omit cookies and default
credentials. A direct image starts with the largest centered square selected in the inline
preview. Dragging or resizing edits source-pixel coordinates. Full image mode
fits the entire image with transparent padding. Only the confirmed result is
saved, at up to 256 pixels per side. Website favicons bypass the editor.
Direct images are limited to 4 MiB
and 4096 pixels per side. An explicit paste also accepts clipboard
PNG or bitmap data, raw Base64 and Base64 image data URLs. Local images use the
same preview and fixed-color storage without contacting a server. Clipboard
images are read only on paste. Editing the address or closing the
dialog cancels the lookup.
The picker does not read browser data. The Names subfolder stores a display
label per confirmed icon: the website host, the final image filename, or a
clipboard/Base64 marker. No full URL or query is retained.

Static SVG icons up to 256 KiB are parsed with DTDs disabled. Only simple
geometry is passed to Direct2D on a transparent WIC target. Unsupported
documents and unavailable device contexts allow website discovery to continue
with the next candidate. Only the resulting PNG is cached.

Only a confirmed choice is saved in `%LOCALAPPDATA%\WindowTabs\WebsiteIcons`.
The content hash identifies one PNG or a pair with a `.dark.png` companion.
The group owns both icons and chooses between them using the tab's actual
fill. The taskbar follows the Windows system colour mode and the switcher
uses its own surface colour. For a single transparent neutral mark, the tab
cache builds black and white variants once on load and releases both when
the icon is replaced or the tab closes. A manual choice or direct image is
saved as `.fixed.png` and preserves its colours.
