# Group editor

[Edit groups](../website/guide/edit.md) lets the user rearrange windows across
virtual desktops and review the result before saving. The editor works on a
snapshot. Applications can still open or close windows while the editor is
open, so Save has to reconcile the draft with live membership.

## Editing a snapshot

[Program.editGroups](../WtProgram/Program.fs) opens the editor or brings the
existing one forward. [GroupEditorForm](../WtProgram/GroupEditor.fs) displays
a row for each group. Expand a row to edit its [split layout](split-view-design.md).
The **Not grouped** and **Close on save** sections distinguish windows that
should stand alone from ones that should receive a close request.

- Drag a tab to a slot or to **New group**. Ctrl and Shift select multiple
  tabs. Drag the blank part of a group row onto another row to merge them.
  Pointer movement previews the drop. Releasing commits the edit to the draft.
- Ctrl+Z undoes a draft edit. Ctrl+Y or Ctrl+Shift+Z redoes it.
- The toolbar keeps undo and redo beside the group-by-app and preview controls.
  Alt+Left and Alt+Right move the selection within its row. Right-click a tab
  or stack to edit stacking.
- On supported systems, [desktop tabs](group-editor-virtual-desktops.md) show
  up to three app icons. Overlapping frames indicate the group count.
  A single frame indicates the number of ungrouped windows on a desktop
  with no groups. An ellipsis indicates more apps.
  The fill marks the editor page and
  the underline marks the current Windows desktop. A click displays the new page immediately and requests
  a direct Windows desktop switch. On systems that support window pinning
  the editor stays in place across desktops.
  **Ctrl+Tab** and **Ctrl+Shift+Tab** browse pages while staying on the same
  Windows desktop. Drag a window tab to move just that window, or drag a row
  by its empty space to move a whole group. Both moves wait for Save.
  Each undo entry includes the other pages and their pending moves.
  Scroll over the bar to reveal more tabs without switching desktops.
  **+** creates a desktop. Right-click a desktop tab and choose **Delete desktop**.
  Removal needs no confirmation. Windows moves open windows to a neighboring desktop.
  Both actions take effect immediately and preserve unsaved group edits and their undo history.
  On supported Windows 11 builds, right-click a tab and choose **Rename…**
  to edit the name without switching desktops. Double-click and F2 also
  start an inline edit. Enter renames the Windows desktop
  immediately. Escape or clicking away cancels the name edit.
- F2 renames a single selected tab or the current tab when there is no
  explicit selection. Enter accepts the name and Esc abandons the edit.
- Outside the name editor, Esc cancels the current pointer operation, dismisses
  the flyout, clears the selection, collapses the expanded row, then closes
  the editor, one applicable action per press.
- Cancel discards the draft. Save or Ctrl+S passes the original and edited drafts,
  pending launches and names in `GroupEditorSave`.

`groupEditorPreviews` controls live previews in this editor. It defaults to
off and is available from settings and the command palette. Changing it
preserves the selection and scroll position. The editor clips DWM thumbnails
to the viewport and releases registrations that scroll out of view. It
splits a thumbnail around controls that must stay visible above the image.
The separate `tabHoverPreview` setting governs hovering over the tab strip.

## Draft invariants

[Shared/GroupDraft.fs](../WtProgram/Shared/GroupDraft.fs) contains the model
and the plan builder. Keep edits here independent of Win32 calls so tests
can use synthetic handles.

A `DesktopDraft` places each window in exactly one group, the loose list or
the closing list. It keeps the original manual-group tokens by strip. A
`GroupDraft` identifies an existing group by its strip HWND. A missing
handle means Save must create a group. A row records tab order, pinned
members, arrivals from grouping by app, the editable tree and its focus,
and any other parked trees.

`DesktopDraft.moveBlock`, `moveToLoose` and `moveToClosing` transfer
membership. Moving a selection preserves its relative order within the pin
constraints. `GroupDraft.normalize` restores membership and focus after an
edit. Pinned tabs precede unpinned tabs. `tabsInPaneOrder` keeps the tabs of
a split together.

The editor offers side-by-side and stacked pairs, three columns, one pane
beside two, and a two-by-two grid. Empty slots can exist in the draft.
Check the proposed geometry with `fits` before accepting it. `toLayout`
and `savedOthers` remove unused slots when converting the row back to live
layouts. Removing a pane can promote its sibling and change the path of a
surviving window. Identify the window by handle across edits.

**Group by app** tracks the arrivals it arranged in `appArrivals`. Save
can release the original manual protection for groups reorganized this way.
A subsequent deliberate addition protects its destination again. The
`releaseManual` map carries the original tokens so the program can check
that the protection still belongs to the snapshot.

## From Save to the desktop

The editor combines all pages first. A group that changes desktop can keep the same
membership, order and layout, so desktop moves have their own list. Confirm those
moves before applying any dependent edits, including close requests and launches.

`DesktopPlan.make` compares each row with the original group after removing
departed members. It compares both the primary and parked layouts. A pane
that disappears naturally with its window needs no additional layout edit.
Rows with no arrivals, ordering changes or layout changes produce no group
step. Multiple arrivals always require a final reorder because transfers
can finish in any order.

[GroupEditorApply](../WtProgram/GroupEditorApply.fs) divides the work between
the main STA and each group STA. The main thread never waits synchronously
for a group. See [thread ownership](architecture.md#ownership-and-threading).

1. The main thread suspends tab monitoring, detaches windows moved to the
   loose list and sends ordinary close requests to live windows in the
   closing list. An application can still ask the user to save its work.
2. Resolve each target against live groups. Skip vanished windows and
   retired targets. Create a new group only if it has live arrivals, using
   the current taskbar preference. Windows from apps with tabs disabled can
   join temporarily via `allowTemporaryTab` without changing app rules.
3. For a transfer, `addAfterDetaching` calls back after the source releases
   the window and the target adds it. Once the target's transfers finish,
   queue its layout and order work behind the other additions.
4. On the group STA, prune absent members and apply `ReplaceLayout` before
   `SetTabOrder`. Ordering keeps split blocks together, so it must see the
   new layout. Live tabs outside the requested order retain their relative
   order subject to pinning.
5. Each group posts completion to the main thread. After all pending steps
   settle, resume monitoring and report moves, groups created, detachments,
   close requests and skipped windows. A close request does not guarantee
   that the application exited.

A launch can finish after the rest of the save. `attachArrival` checks the
prior trees before applying a delayed layout. `insertArrival` places the
new tab beside a surviving neighbor in the intended order, preserving
intervening edits to the live group.

## Verification

Run the [suite runner](testing.md#local-commands) with `GroupEditor` and
`GroupOperations`. Check membership, undo and redo, parked trees, out-of-order
arrivals and targets that vanish before Save. Use [GroupEditorDesktop](../tests/GroupEditorDesktop.fsx)
only for an explicitly requested visible-desktop run. It moves the real pointer.
