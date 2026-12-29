# Virtual desktop tabs in Edit groups

[Issue #249](https://github.com/leafOfTree/WindowTabs/issues/249) asks to move
a whole group between desktops. [Edit groups](../website/guide/edit.md)
can move groups between Windows desktops and create or remove desktops.
Win+Tab and the ordinary window tab strips keep their usual roles.

## Editor behavior

[Program.editGroups](../WtProgram/Program.fs) collects window handles on the
main STA. A worker reads desktop IDs, names, native process and thread IDs, and
move eligibility. Each responsive group contributes its layout, order, stack
state and front tab from the group STA. The editor skips groups that time out
instead of reconstructing their layout from incomplete data.

[EditorPages](../WtProgram/GroupEditorDesktops.fs) splits the snapshot by
desktop GUID. Each row appears once, even if some of its windows have no
reliable desktop ID. Each undo entry keeps the active draft, the remaining
pages and the pending moves. Merely selecting a different page creates no
undo entry. Each tab shows the group count or, if there are no groups, the
number of loose windows or an empty label. The title shows both counts for
the page. An underline marks the last confirmed Windows desktop. Inactive
tabs have a neutral background and the selected page has a tinted background.
Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+PageDown and Ctrl+PageUp browse the pages
without asking Windows to switch desktops.

With desktop tabs the editor opens with a 4:3 client area, capped at three
quarters of the monitor's working height including the window frame.
An empty page opens at the same size as a populated one. The rows scroll
above the footer. Browsing, switching desktops or toggling previews keeps
the size chosen by the user. Without desktop tabs the editor sizes to its rows.

The [desktop bar](../WtProgram/GroupEditorDesktopBar.fs) shows up to three
distinct app icons per page. It takes one loaded icon from each group in
draft order before filling remaining places from other apps and loose
windows. It borrows the editor's loaded icons. An ellipsis follows the last
visible icon when other apps are available. Moving a window or row updates
both tabs, as does undo. Narrow tabs drop icons to keep the name and count legible.
Hover only highlights the tab. The editor's preview switch controls the
group rows independently.

When the tabs overflow, use the arrow buttons or turn the wheel over the
bar. Wheel down scrolls right and wheel up scrolls left, with one tab per
notch. The end buttons disappear independently without moving the tabs.
Scrolling the bar preserves both the selected page and the current Windows
desktop. A drag updates the highlighted destination under the pointer
immediately, even if the next pointer event is the release.

The **+** button creates a Windows desktop without switching to it. Right-click
a tab and choose **Remove desktop** to remove it. A verified empty desktop is
removed immediately. Otherwise the confirmation names both desktops and
defaults to Cancel. Open windows go to the desktop on the left,
or the one on the right when removing the first. The last desktop cannot be
removed. Before writing, the worker checks the desktop IDs, order and names
again. It then opens a new session to verify the result. A timeout or stale
snapshot never triggers an automatic retry.

Groups, loose windows, pending closes and outgoing moves all require
confirmation. For an empty draft page the worker also checks the live shell
placements of top-level windows, including minimized windows, taskbar proxies
and apps omitted by the editor. The editor itself is excluded. If another
window is found or enumeration is inconclusive, ask before submitting a new
request. A failed or timed-out write is never retried.

These operations take effect in Windows immediately, even with unsaved
group edits. The editor adds the new page or merges the removed page into
the receiving page in the current draft and every undo and redo entry.
It redirects pending moves and their original locations, dropping moves that
now end where they start. Undo and Cancel affect only the group edits.

On supported Windows 11 builds, right-click a tab and choose **Rename desktop**
to edit its name without switching to it. Double-clicking the name or pressing
F2 on a focused tab also starts an inline edit. Enter confirms immediately with
Windows. Escape, an empty field or leaving the field cancels the edit.
The first click of a double-click still selects the page and requests a switch. The same
worker serializes switches, name writes and Save. A rename compares the
desktop ID and original shell name, then reads the name back. Duplicate
names get a display suffix only. The suffix never enters the edit field or
the shell. A confirmed desktop name survives draft undo and Cancel.

Click a tab to select the page and switch Windows desktops. While the
desktop bar is available, a [dedicated worker](../Win32/VirtualDesktopEditor.cs)
pins only its application view. This leaves the normal window stacking order
intact. Closing the editor signals the worker to remove only the pin it created
and release the same view reference. A pre-existing window or app pin is
preserved. The pin never applies to a group, a taskbar proxy or the whole app.

A full-screen animation can move even a pinned editor. Clicking a tab
displays the new rows immediately and requests a direct desktop switch.
WindowTabs does not animate the background or the page, create a cover
window or change the system animation preference. Windows controls the
animation for external switches, including Win+Ctrl+Left/Right.

While pinned, the worker waits for Explorer's desktop registry key to change
and then reads the current desktop from the shell. A switch made outside the
editor updates the page and underline without issuing a second switch
or committing edits. Reopen the editor to pick up changes to the list of
desktops made outside WindowTabs.

If pinning is unavailable, the click handler checks the editor's identity,
foreground state and desktop, places it with the public manager, then asks
the shell to switch by ID. A failed switch leaves the page available for
editing and attempts to return the editor to its original desktop. Rapid
clicks keep the most recent pending destination. Save waits for the switch
to settle. Cancel discards edits without switching back.

Drag one window tab onto a desktop tab to move that window. A tab taken
from a group keeps its pin and starts its own group. A loose window stays
loose. A one-window group keeps its existing strip. Dragging a tab straight
back restores its original position, stack and split if the remaining row
is unchanged. Undo restores the full draft across desktops.

Drag the blank part of a row or use its context menu to move the whole group.
Dragging one of its tabs with the full row selected works too. The drag image
keeps the full row until the pointer approaches the desktop bar, then shrinks
to show up to three app icons and the window count. Moving away restores the
row. Both window and group images stay below the desktop bar. The pointer
determines the destination.
A valid target takes the accent color. A blocked target gets an outline, a
prohibited cursor and a reason in the footer.

The source page stays selected. Moving a row includes its current draft
members. The editor batches them by their original live strip and desktop,
so windows removed from the row stay behind. A second move replaces each
affected window's destination. Returning to the original desktop removes
its pending move. A group with a pending launch or a pinned-to-all,
unverified or incompatible member cannot move. A live strip spanning
multiple desktops also blocks the move.
Pinning a tab within its group is independent of pinning a window to all
Windows desktops.

Cancel discards all pages. Save or Ctrl+S combines them. The regular
[desktop plan](group-editor-design.md#from-save-to-the-desktop) detects
changes to membership and layout. An unchanged group that moves desktops
needs a separate move record. The editor defers launches, window renames, closes and
other dependent edits until the desktop moves have been verified. A new
window can only be requested from the local page. A draft with pending
launches must be saved on the desktop where those launches were requested.

## Windows compatibility

The [public manager](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ivirtualdesktopmanager)
supplies desktop IDs. Its move operation returned access denied
(`0x80070005`) for another process's window at the same integrity level in
our probe. WindowTabs uses the public operation to place its own taskbar
proxies and editor. Switching desktops and moving foreign windows require
undocumented shell interfaces.

[VirtualDesktopSession](../Win32/VirtualDesktopSession.cs) binds the common
prefix of each known interface on a single worker. The build list only
permits a capability check. It does not certify every Windows update.

| Windows build | Manager IID | Desktop IID | Create slot | Remove slot |
| --- | --- | --- | ---: | ---: |
| 19041–19045 | `F31574D6-B682-4CDC-BD56-1827860ABEC6` | `FF72FFDD-BE7E-43FC-9C03-AD81681E88E4` | 10 | 11 |
| 22621, 22631 | `53F5CA0B-158F-4124-900C-057158060B27` | `3F07F4BE-B107-441A-AF0F-39D82529072C` | 10 | 12 |
| 26100, 26200, 26300 | `53F5CA0B-158F-4124-900C-057158060B27` | `3F07F4BE-B107-441A-AF0F-39D82529072C` | 11 | 13 |

The shell must accept the exact interfaces, report matching counts and
unique, concrete IDs, and include its current ID in the list. One verified
desktop is sufficient. An unknown build, different interface, inconsistent snapshot or
enumeration timeout keeps the ordinary local editor. Never guess a
vtable on a new build. Check the manager signature, view collection and
desktop ID method first. See the [Windows 10](https://github.com/MScholtes/VirtualDesktop/blob/master/VirtualDesktop.cs)
and [Windows 11](https://github.com/MScholtes/VirtualDesktop/blob/master/VirtualDesktop11-24H2.cs)
interface references. Add a build only after checking the relevant layout.

Windows 11 23H2 and 24H2 share a manager IID. The
[23H2 layout](https://github.com/MScholtes/VirtualDesktop/blob/master/VirtualDesktop11.cs)
lacks the extra method after `SwitchDesktop` in the
[24H2 layout](https://github.com/MScholtes/VirtualDesktop/blob/master/VirtualDesktop11-24H2.cs).
Switching uses the common `SwitchDesktop` method (COM slot 9). Check the
source desktop and cancellation immediately before the request. Never
request a foreground-window move.

Reading a Windows 11 desktop name uses desktop slot 5. The name setter on
the manager uses slot 15 on 22621 and 22631, and slot 16 on 26100, 26200
and 26300. Never retry a failed call with the other layout. Windows 10
keeps desktop browsing and moves without the inline name editor. The
registry is a read-only fallback for names.

## Save and recovery

1. Check the full original membership even if only one tab is leaving.
   Verify group tokens and confirm that loose windows still have no group.
   Check window identities and the source and destination IDs. Reordering
   or renaming desktops cannot redirect a move. Refuse vanished targets or
   changed groups.
2. Suspend automatic grouping. On each group STA wait briefly for layout
   to settle. For [combined taskbar buttons](architecture.md#virtual-desktops)
   restore individual registrations while the owner still carries the
   correct desktop, then release the proxies and restore native styles.
   Never move only the taskbar root. The applications can revert to a
   different desktop as soon as their owners go away.
3. Obtain a fresh shell session. Check every independent window before
   writing. Reacquire its application view and check eligibility again
   for each write. Verify each destination with a direct public query.
4. If a write fails, walk the attempted windows in reverse order. A shell
   call that reported failure may still have moved its window. Only move
   it back if its identity still matches and it is on the intended target.
   An interrupted native call may finish late. Cancel further writes on
   timeout and report uncertainty. Never close a window during recovery.
5. Invalidate earlier desktop lookups. Publish verified IDs before
   rebuilding proxies. When only some members leave, keep independent taskbar
   buttons until the source has handed them all off to the new groups.
   A deliberately moved group is manual so automatic
   grouping cannot immediately merge it with a matching group. Keep
   independent buttons for an unconfirmed group. Verify the destination
   after a move and the source after a rollback. A direct desktop record
   must agree with the group's taskbar root when both are present. Recheck
   windows affected by subsequent edits. Resume monitoring on completion
   or failure.

A verified rollback leaves the draft open. If placement is uncertain, close
the stale draft and direct the user to Task View. The shell provides no
atomic multi-window move. See [timeouts](background-timers.md) for the
bounded checks. There is no recurring desktop enumeration.

## Verification

- [GroupEditor](../tests/GroupEditor.fsx) runs on a hidden Win32 desktop,
  where Explorer supplies no shell records. It uses a simulated shell with
  real group threads to test stale inputs, failed writes, rollback, late
  replies, monitoring, owner verification, editor switching and cancellation.
  It also checks app icon selection, overflow, compact counts, keyboard focus,
  duplicate names, inline editing and cancellation. Simulated additions and
  removals check last-desktop protection, empty and occupied desktops, draft preservation,
  undo and redo, redirected moves and stale snapshots. Native mouse messages
  test the rename menu on an inactive desktop, fractional wheel turns, the
  end buttons and dropping on a new target after scrolling. Two tabs leaving one row
  for different desktops must keep separate taskbar buttons until handoff.
  The remaining tabs must then recombine. A sparse page must keep its opening
  size, with only the visible footer accepting clicks. The first paint
  must show the target without an overlay. Confirmation must leave the
  label, icons and editor bounds in place.
  [Reliability](../tests/Reliability.fsx)
  covers superseding an in-flight lookup.
- The 32-bit and 64-bit Release probes checked the compiled COM slots on
  Windows 11 build 26300. A simulated manager exercised direct switches,
  failed calls, cancellation and changes to the source desktop. These checks
  leave the interactive desktop in place and cannot verify shell composition.
- The single-file executable read the three desktop names on that build.
  Simulated desktop and manager interfaces exercised Unicode name writes
  for both layouts with the compiled 32-bit and 64-bit callers. The probes
  left all real desktop names unchanged. [Release smoke](../tests/ReleaseSmoke.cs)
  checks the HSTRING handle signatures because the static linker can
  change the managed string marshalling attributes.
- On the same build, both architectures pinned and released a test window
  four times. Another window in the same process stayed on its original
  desktop. Closing a second observer preserved the existing pin. Tests
  covered immediate close, normal release and destruction during cleanup.
- On Windows 11 build 26300.10251, separate 32-bit and 64-bit probes loaded
  the single-file Release binary and moved foreign fixture windows between
  existing desktops and back. An isolated 64-bit group host also exercised
  separate and combined buttons on two non-current desktops. The fixtures
  were DWM-cloaked and shown without activation. Two groups spanning two
  processes exchanged desktops three times. In two additional attempts the
  probe returned failure immediately after the fourth successful shell
  write. All four windows returned to their starting desktops each time.
  Checks covered native IDs, tab order, selection, pins, owner release,
  restoration of mixed `WS_EX_APPWINDOW` styles and unchanged current desktop.
- The [interactive workload](desktop-e2e.md#virtual-desktops-and-combined-taskbar-icons)
  additionally checks user input, actual Explorer buttons and the full app.
  Run it only when explicitly requested on an idle Windows desktop.
