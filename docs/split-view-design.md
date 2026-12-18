# In-group split view

## 1. Scope

A group can keep several independent split layouts. Each pane holds one
window and can split horizontally or vertically. Activating an ordinary
tab parks the current tree. Returning to a member brings its tree back.

See [split view checks](split-view-testing.md) for scenarios and
[testing](testing.md) for the suite runner. The [group editor](group-editor-design.md)
can also create and replace layouts when saving a draft.

## 2. What the user sees

### 2.1 Entering a split

- Right-click a tab, choose **Split in group**, then choose a side.
  The searchable window list opens before the layout changes. Esc leaves
  the group unchanged. `WindowGroup.placeBeside` splits the chosen tab's
  pane. `IDesktop.adoptBeside` transfers a window from another group.
  While split, the tab and divider menus share actions for swapping,
  equalizing, turning and ending the split.
- The model and `EmptySplitPane` also support an empty slot. It can accept
  a tab, a native window or a selection from **Choose window…**.
- [SplitTransition](../WtProgram/SplitViewChrome.fs) uses a click-through
  DWM cover for layout changes. Over 220 ms the thumbnails move to their
  new positions. A shrinking window keeps its old size until the image
  has moved (`transitionHold`). A growing window takes its new size at
  once. The cover can wait up to 600 ms for placement after the animation.
  Without composition, placement proceeds directly.
- The cover and thumbnail destinations stay inside the content rectangle
  below the live tabs or beside a vertical strip. Cropping source and
  destination equally preserves 1:1 pixels. The cover follows the strip
  as placement settles. A short hold (`HoldAfterMs`) gives the application
  time to repaint before the cover disappears.
- Clicking a tab to park or restore a split uses a stationary cover
  (`ClickMs`). Switching ordinary tabs uses a 120 ms crossfade to hide
  blank frames while the incoming application repaints. Divider drags,
  native pane resizing and focus changes skip the layout animation.
- Drag a tab to the left, right, top or bottom edge of a group's window: a half-window preview
  fades in, a clear tint with its edge drawn, glides to the next place as the aim moves and fades
  out when it goes (120ms each). No words go with it: the place lit up says what
  letting go does, and a label beside the dragged tab added little to it. The dragged image shows the
  window at half the size it would land at (`DragImage.windowScale`), solid, its frame alone
  without the invisible borders, with rounded corners and a soft shadow as Windows 11 draws a
  window (`DragImage.shadow`), and the tab at full size, placed over that half-size
  window (under it for a row under its window, which lands above its tab) as the strip places a
  lone tab, so it stays readable. The window's picture is printed
  on a worker thread and slots in a moment after the drag starts, under the tab shown at once:
  printed first, a large window held the drag up as it began. Letting go splits the group. The
  preview changes no membership; only the drop commits. Tabs
  of this group and of other groups on the same virtual desktop alike are offered the edge once
  the pointer has come to rest in one zone for 300ms, within 12 logical pixels of where it stopped
  (`LayoutDwell`): a hand's tremor keeps the rest, a pointer still moving, however slowly, starts
  it again where it is, as one passing along an edge does. Nothing
  shows before, so a tab passing over edges on its way lights none of them up, and a tab dropped
  in passing splits nothing; then the preview grows out of the edge it takes to the whole place in
  120ms, as Windows' snap preview does (`PreviewGrow`). A line that filled along the edge during the rest was tried first, and lit up every edge a
  pointer crossed. A drop splits only once the preview has grown in full (`LayoutDwell.armMs`,
  the same 120ms): let go while it is still growing, the tab comes out as its own window, as
  before the rest was over. From then on the preview follows the pointer over that window until
  it leaves the zones, or the pointer is flicked away faster than 1.5 logical pixels a
  millisecond, which takes the offer back and starts the rest again: 600ms over that window
  (`flungRestMs`), as a pointer stopping again over it is most often on its way elsewhere, until
  the pointer leaves it or a split is offered; other windows keep 300ms. A tab carried over a
  window on its way elsewhere, or let go over one where no free desktop was left, split it at
  once before; let go before the preview shows, it comes out as a window of its own. An empty
  pane takes a drop at once. Pressing a tab behind the panes parks them; once its drag takes
  it out of the group, the panes come back, so the drop aims at what is seen. A tab held in one
  strip moves to another group's strip in sight under the pointer: strips of groups at the top
  of the screen lie over one another, and the first strip crossed kept the tab across its whole
  width, so it joined a group out of sight. Within 24px of a group's tabs in sight
  (`DragRouting.stripMargin`), and only there, a tab counts as in their strip, joining it there
  and leaving it only beyond: just below another group's tabs, over its title bar, a tab carried
  to join them was offered that window's top edge instead. Across the group's whole width, or a
  column's whole height, a tab carried along the title bar or the side was taken in far from
  the tabs; the rest of the edge offers a split once the pointer rests there.
- A tab carried into a strip and not let go yet keeps its window out of sight
  (`WindowGroup.holdForDrag`): the group's window in front stays where it is in the order, and
  the taskbar button takes the window over only at the drop. Placed at once, the dragged window,
  the foreground one, raised the group over the windows the drag only passed.
- A tab dragged out onto the desktop becomes a window of its own at the size its group has
  now. Where a side spans most of the screen, a maximized group's or the height of one snapped
  to half the screen, the whole window is scaled down, its proportions kept, until that side
  spans three fifths of the work area: it came out as a second screenful before, and sized side
  by side, or at its size before any group, it came out of proportion with what was dragged. The own size alone,
  read once at joining, brought back a size the group had long left. The
  monitor under the pointer decides (`DragOutPlacement`); the window lands with its tab under the
  pointer at that size, below a row over the window and above one under it, as the strip's
  alignment places a lone tab, wholly inside the work area,
  and the drag image shows the carried tabs at their strip size. It comes in front, active: its old group took the
  foreground as the tab left it, to show panes the tab had parked, and the window landed under
  them.
- Splitting again: while split, the same ways apply to a pane. Split in group on a tab divides
  that tab's pane; a tab dragged to
  a pane's edge splits that pane (as VS Code does), and at the group's own edge (`outerZone`:
  36px at an edge's ends, up to 72px at its middle) a new column or row for the whole group.
  With another tab shown over parked panes, the drop goes beside that window. Its new
  split stays at that tab's position. The other splits keep their panes. In a group in front a
  pressed tab is chosen at once, as a browser's is, and panes parked by that press come back as
  the tab leaves the strip, so they are aimed at. In a group behind, only a click chooses it,
  once the button is up before a drag began: a tab pressed to be dragged leaves its group where
  it is in the order. The tab behind the one carried out shows in place, not chosen: chosen, the
  group came up over the group the tab was carried to.
  A pane window dropped elsewhere leaves its pane, whose neighbour takes the room. The panes'
  tabs stay a run of their own in the strip: a pane's tab dragged out of it, past another tab,
  takes its window out of the split the same way (the window stays in the group), the last but
  one ending the split; another tab dropped among them goes after them
  (`WindowGroup.onTabsReordered`). Parted, they still made a split, with nothing in the strip to
  show it. There is no
  fixed number of panes. Each pane is at least 120px and at least what its window lets itself
  be sized to (its `WM_GETMINMAXINFO` least track size, read with a 100ms timeout, less the
  invisible borders): every command's ratios move as little as that takes
  (`SplitGeometry.fitToPanes`), and a split with no room for it is refused. A terminal of 600px
  at least, put in a 400px pane, kept its width and lay over the pane beside it.
- The four directional picker shortcuts open the same list for the foreground tab.

### 2.2 While split

- The panes' tabs stay next to each other in the strip in layout order (as in Brave), and a
  split button sits on each seam between them at the bottom of the strip. It marks the panes
  and opens the split menu: swap, equalize, toggle direction, end split, and "Show split" while
  parked. Tab titles get no prefix. The button between two pane tabs shows the split that parts
  those two panes, the deepest one holding both (`SplitView.commonSplit`): in two rows of two,
  the button between the top row's tabs shows side by side and the one between the rows
  stacked, and its menu acts on that split.
  Dragging a seam button carries all the tabs in that split together. Adjacent splits
  have no button between them. Clicking a member restores its own tree and focuses it.
  The focused pane keeps the selected tab style. While split, the group's front window is
  always the focused pane and the other panes are stacked just below it, so the tabs belong to
  the focused pane and stay over all of them. Dragging two neighbouring panes' tabs into the
  other order in the strip swaps those panes (`onTabsReordered`) instead of being put back at
  the next click.
- Clicking a shown tab only moves the focus. Clicking another tab C makes C fill the group and
  parks the panes; choosing any pane's tab again restores the whole tree, the directions, the
  ratios and any empty pane. Shortcuts, tab search and taskbar activation follow the same rule.
  A tab chosen from outside the panes comes to the front before they are parked, so no tab
  behind shows over it while the windows are re-placed, and the strip stays over it. A window
  joining with the focus, as a tab dragged onto the strip has from its drag, parks the panes
  the same way: placed as a tab behind, it waited under the panes with the focus.
- Dividers: one per split, each dragged for its own ratio, double-clicked to return that split
  to 50:50, right-clicked for the same menu as the seam button, acting on that split. The 4px
  bar shows only when hovered or dragged, inside a 14px band (`dividerGrab`) that takes the
  pointer and just covers both panes' invisible resize borders at the seam: a press near the
  seam always drags the divider, and no more of a pane than that, a scroll bar at the seam say,
  is covered. With the band no wider than the bar, a press a few pixels off it
  started a pane's own resize, which the other pane followed (`resizePane`); that was kept for
  a while as the smoother drag, but it could not be told apart from the divider by eye, and the
  divider's drag has since been made to keep up with the pointer.
  While dragged, the bar follows the pointer itself and places the panes itself, straight into
  the placement queue from its own thread, which keeps only the newest request for a window.
  Sent through the group's thread, a ratio waited behind the storm of WinEvents the apps raise
  as they resize, which reach that thread first, and the panes trailed the pointer by a few
  steps. The group's own layout follows one ratio at a time, the next sent only once the group
  reports the one before: taken as the word for any ratio, every pointer move sent one and they
  queued up on the group's thread for hundreds of milliseconds. A ratio-only change also leaves
  the tabs' details alone.
- Ending the split: the divider menu, the tab menu or a shortcut. The focused tab fills the group;
  no window closes and no tab is removed.

### 2.3 Leaving the split, and failures

- Closing or moving away a pane window, or closing its pane from the menu or by shortcut: its
  neighbour in that split takes the room, and the focus if it was there; losing the last other
  pane ends the split and the survivor fills the group. Closing a tab behind does not affect the
  layout.
- A member closed or moved away while the panes are parked leaves the parked tree without it.
  Starting a new split or ending the split clears it too.
- An app that does not fully accept the size it is given (a terminal rounding to its character
  grid, a larger minimum size): after two seconds the group stops waiting, and the split stays
  with no message. Only a window off its pane by more than 3px in position or 40px in size counts
  as moved or resized by its app; the layout is then recomputed from its actual rectangle
  (`resizePane`), and the split ends only when the panes no longer fit. A message appears only
  when the group itself is too small for two panes as the split starts.
- Dragging a tab out of the group or onto another group's strip keeps the existing behaviour;
  if it was a shown side, the split ends.

## 3. Model (pure state, no Win32)

[Shared/SplitView.fs](../WtProgram/Shared/SplitView.fs) defines `GroupLayout`
(`Single`, `Split` or `Parked`). A `SplitLayout` pairs a binary tree with its
focused path. Each branch stores an axis, a ratio and two children. A leaf
is empty or holds a window handle.

`WindowGroup.groupLayout` drives placement for the visible or most recently parked
tree. The remaining trees wait in `otherSplits`. A window belongs to at most one tree.
Native properties and workspace snapshots store a split ID with each pane. ID zero
identifies the primary tree and is the default for data from older versions.

Invariants: the root is a split, so there are at least two panes; at least one is `Occupied`;
no HWND is in two panes; and `focused` is the path of an `Occupied` pane (`refocus` puts it on
the first one when its pane goes). A node is addressed by its path, so a node's path can change
when a pane elsewhere goes and its neighbour moves up a level: the helper windows look their
path up again by their window, and commands that name a pane are issued at the time they act.
The group's frame lives only in WindowGroup's existing `placement`; the layout keeps no copy of
bounds or restore bounds. "Fill the work area / restore" is group-level state, `splitRestore`,
at the same level as maximizing a single window.

Menus, dividers, shortcuts and drops produce `SplitCommand` values.
`DropInto` addresses a node by path, with `[]` meaning the whole group.
`ClosePane` removes a pane and keeps the window as a tab. `ReplaceLayout`
applies the group editor's tree after pruning absent members.

`LayoutDrop = FillEmpty of PanePath | SplitAt of PanePath * SplitAxis * Side` is what a drop at
a point means, turned into a command by `SplitView.dropCommand`.

Events (WindowGroup translates OS events for the model): a window activated, a window removed,
and a pane moved or resized natively.

Pure functions:

- `SplitView.apply : current:IntPtr -> SplitCommand -> GroupLayout -> GroupLayout`
- `SplitView.onActivated / onRemoved : IntPtr -> GroupLayout -> GroupLayout`, and `prune`.
- `SplitView.plan : GroupLayout -> frame:Rect -> gap -> members:IntPtr list -> top:IntPtr -> Placement list`,
  where `Placement = { hwnd; rect; below: IntPtr option }`. For `Single` and `Parked` the plan is
  the followers' placement under the top window; for `Split` each pane window takes its own
  rectangle and the tabs behind wait under the host pane (`SplitView.host`, the first occupied
  pane) at its rectangle. The host does not follow the focus, so moving between the panes moves
  none of them. Both modes go through the same `applyLayout`.
- `SplitTree`: the tree alone, with `node`, `leaves` and `branches` by path, and the two edits
  every command is made of: `insert`, which wraps a node in a new split, and `remove`, which
  lets a pane's neighbour take their parent's place.
- Geometry: `rectangles` for one split, `leafRects` and `seams` for the whole tree, `nodeRect`,
  `ratioAt`, `fits`, `resizePane` and `dropAt` (`edgeDrop` for one rectangle). `resizePane`
  takes the pane's rectangle when its native move or resize began and its rectangle now: a move
  carries the frame; an edge moved is either the seam of the nearest split above the pane along
  that axis, whose ratio follows, or the group's own edge, which moves with it while every split
  on the way gives the room to the pane's side so the other side keeps its size. Constants live
  in `SplitMetrics`, in logical pixels: no gap between the panes, a 4px divider bar inside a
  14px band that takes the pointer, panes at
  least 120px, ratios from 0.15 to 0.85, a 3px position tolerance, a 40px size tolerance for
  apps on a character grid, a 2000ms wait for panes to settle, edge drop zones 36px deep at
  their ends that deepen to a fifth of the window (`edgeShare`) at the middle of each edge, and
  an `outerZone` at the group's own edge, 36px at an edge's ends and 8% of the frame
  (`outerShare`, at most 72px) at its middle, where a drop splits the whole group rather than
  the pane there. Where two zones overlap, the one the point is relatively deeper in wins.

## 4. Drag and drop

A tab dragged onto a strip joins at the insertion point and can leave
again during the same drag. A drop onto a member window instead uses
the pane and edge hit tests in `SplitGeometry`.

- `IDragDrop` exposes `registerLayoutTarget(hwnd, target)` and `unregisterLayoutTarget(hwnd, target)`,
  which removes only that target's registration: a window that moved to another group is that
  group's surface, and the old group's late removal leaves it. TabStripDecorator registers the strip,
  every member HWND and the empty pane's window as drop surfaces, and keeps the registrations in
  step with membership. The empty pane runs on a thread of its own with no owner, so it is
  registered by its own window as it appears and removed as it goes (`emptyPaneChanged`).
  Hit-testing takes the top-level window under the pointer (`DragRouting.windowsAt`), since the
  pointer is often over an app's child window such as a browser page, then one dictionary
  lookup, with the window's owner as a second chance for helper windows the strip owns.
- `ILayoutDropTarget`: `probe(data, pt, rest) : LayoutProbe`, `clearPreview()` and
  `commit(data, pt) : bool`. In `DragFloatingState.mouseMove`, a hit on a strip goes through the
  existing `dragEnter`; a hit on a window goes to `probe`, one call per pointer move, which
  answers the strip to join when the point lies near its tabs, or else what a drop would do
  and, when the dwell says so or for an empty pane at once, shows the half-window or
  empty-pane preview; leaving clears it. Asked the strip, the aim and the preview in three
  calls, the drag waited on the group's thread three times a move. Letting go over a window
  calls `commit`, which returns false when no pane was offered so the drop then ends as one
  anywhere else.
- A dropped tab joins and takes its pane through `WindowGroup.dropTab`. A tab dragged from
  elsewhere arrives put away off screen by its drag and, activated by it, as the top window, so
  the group's frame is read from the tab shown before the dropped tab joins; read afterwards,
  the split was laid out off screen.
- The keyboard hook routes Esc to the drag. Loss of capture also cancels
  the operation. The drag checks target dwell every 25 ms and capture
  every 500 ms.
- `Desktop` transfers tabs between groups and handles native windows released
  over an empty pane on `MOVESIZEEND`.
- Dragging a native title bar onto a strip follows the separate `titleBarDrop`
  setting (Off by default, Always, Shift or Ctrl). It can merge a whole group.
  The edge preview for splitting a pane belongs to a tab drag.

## 5. Keyboard

[SettingsCatalog](../WtProgram/Shared/SettingsCatalog.fs) defines 15 split
shortcuts. All are unbound by default. Commands target the foreground group
through `splitWithNext`, `pickPane` or `executeSplit`.

| Action | Setting IDs |
|---|---|
| Split with the next tab | `split-next` |
| Choose a window for a side | `split-pick-left`, `split-pick-right`, `split-pick-above`, `split-pick-below` |
| Move focus | `split-focus-left`, `split-focus-right`, `split-focus-up`, `split-focus-down`, `split-focus-other` |
| Edit the split | `split-swap`, `split-equalize`, `split-turn` |
| Remove a pane or end the split | `split-close-pane`, `split-end` |

## 6. Window behaviour

| Situation | Behaviour |
| --- | --- |
| Dragging the strip or either shown window's title bar | The whole group moves by the same offset and keeps its ratio; the offset comes from the source window's starting rectangle and the group's starting frame |
| Resizing a shown window by its native edge | An outer edge changes the group's frame, an inner edge the ratio (`resizePane`); the split ends only when the panes no longer fit |
| An app resizing itself (a terminal keeping to its character grid) | Recomputed the same way; nothing is judged while the placement queue is busy |
| An app's native maximize | The whole group fills the work area and keeps both panes; maximizing again goes back to the previous frame |
| A pane snapped with Win+Left or Win+Right | Both of a pair of opposite edges move at once, which no drag at an edge does: the whole group takes the pane's new rectangle and the panes keep their shares (`SplitGeometry.resizePane`). Read as one edge moving the frame and the other the seam, a snap sent the other pane off the screen |
| Windows Snap, exclusive full screen | Back to a single window, keeping the tabs and the group's frame |
| Minimize and restore | The whole group; both sides and the focused side come back |
| An app's dialogs | Owner relationships are kept; focus handling never takes a dialog for a pane |
| Changing how taskbar buttons combine (the group is rebuilt) | The layout is captured asynchronously and applied once the members have moved over; a missing member means a single window |
| Exiting WindowTabs | Every member is visible natively again; the dividers and the empty panes are released. Each pane window keeps its place in the split on itself (`WindowSplitLayout`, window properties beside the group token: its path with the axis at each level, a ratio per split above, the frame, focus and parked), so the next start shows the split again as the windows regroup, growing as each arrives; a window closed meanwhile leaves its room to its neighbour, and empty panes are not kept. Across a sign-in the windows are new: workspaces keep each group's split by the windows' places in its list (`SavedSplit`), and the session, a workspace written on its own as the groups change, brings groups, positions and splits back at a start that finds no window from the last run, when the setting asks for it |
| DPI or monitor changes | Logical sizes are scaled again for the monitor holding the group's frame |
| A pane raised over the tabs by its own app, with no foreground change | While split, the group listens for changes in the order of top-level windows (reported on the desktop window); a guard runs once per burst of them and puts the tabs back over both panes |
| A tab behind the panes above one of them | Put below the backdrop once placement settles, and by the same guard: an app that keeps to its own grid is a little larger than the pane it waits under, and above another pane its edge showed at the seam |
| An app that paints less than its frame (a frameless Electron window's clear resize margin, about 4px inside the frame DWM reports), or one still catching up with a size | A backdrop window (`SplitBackdrop`) the colour of the theme's surface covers the group's frame just below the lowest pane and above the tabs behind, so the seam shows it rather than whatever waits behind |

## 7. Modules and threads

- `Shared/SplitView.fs`: the types of section 3, `SplitMetrics`, `SplitGeometry` and the
  pure `SplitView` functions. It references no WinForms and is checked by `tests/SplitView.fsx`
  with no native windows. It is compiled before `TabStripTypes.fs`, so that `TabInfo.splitTrail`
  can refer to `SplitAxis` and `Side`.
- `SplitViewChrome.fs`: two kinds of helper window, `SplitDivider` (one per split, told its
  path with each update; drag, double-click to equalize, right-click menu for its own split;
  per-pixel layered so its transparent band still takes the mouse) and `EmptySplitPane` (one
  per empty pane; dashed drop box, "Choose window…" button, close button, resizable edges,
  opening animation; it asks the group by its window, since its path can change while it
  stays). They only draw and turn mouse actions into commands, and hook nothing
  globally. Both run on a UI thread of their own per group, owned by nothing: the strip is owned
  by an app window, which joins the group thread's input queue to that app's, so dragging from
  the group thread waited at every step for the app to repaint (beside a slow app the empty pane
  trailed the pointer by about 55ms instead of about 2ms). The group keeps their stacking itself,
  strip over divider over panes, once placement settles, when a member comes to the foreground
  and when the order changes; otherwise an app window raised by a click covers the empty pane's
  edges with its invisible resize border. Calls are posted to that thread with the group
  thread's DPI, and their actions are posted back.
- `SplitPanePicker.fs`: the "Choose window…" list, a tab search box with a picking mode, sorted by
  app with system apps last and sized to show most rows without scrolling.
- `WindowGroup.fs`: holds `groupLayout` and `splitRestore`. `execute`
  calls `SplitView.apply`; `setLayout` places the windows for Split, Single and Parked
  (`applyLayout`, `collapseTo`); `dropTab` takes a dragged tab into a pane. OS events come in at
  four points: foreground changes and `tabActivate` (`onActivated`), member removal and
  HIDE/DESTROY (`onRemoved`), MOVESIZE and LOCATIONCHANGE (`followPane`), and minimize/restore
  (`applyLayout`). While split, the focused pane leads the group's order (`paneFront`), so its
  tab shows in front and the strip belongs to it. Settling is checked on the placement queue's
  Idle event, with a 100ms timer only as a fallback while DWM catches up, for at most 2 seconds.
  When the order changes outside a split, the window coming to the front loses only the
  placements that put it under another window; one that leads (`below=None`), the whole frame
  `collapseTo` gives the tab that parks the pair, stays, or the tab kept its pane's size whenever
  the worker had not started it before the order changed.
- `TabStripDecorator.fs`: menu items only issue commands; each pane tab carries
  `TabInfo.splitTrail`, the splits above its pane with the side taken at each, from which the
  strip finds the split parting two neighbouring tabs for the button on their seam, while
  `TabInfo.text` stays clean; `refreshLayoutTabs`
  keeps the pair's tabs adjacent; it implements `ILayoutDropTarget` and registers the strip,
  every member and the empty pane as drop surfaces; `dragCancel` puts a cancelled tab back where
  it started.
- `DragDropController.fs`: the state machine. `DragFloatingState` decides by `DragRouting.resolve`
  whether to join a strip, preview a pane or float; letting go commits the pane offered, or else
  hands the tab to the desktop for a new group; cancelling, losing capture and the source strip
  disappearing each have a path.
- `Desktop.fs`: the MOVESIZE hooks recognise a window dragged by its title bar onto an empty pane
  and hand it over (including `addAfterDetaching` between groups); a rebuilt group receives a
  snapshot of the layout.
- Threads: `probe` and `commit` are synchronous calls from the drag's source STA to the target
  group's STA, in the same direction as the existing `dragEnter`, as the architecture document
  allows. The main thread gains no waits on group threads.
