namespace Bemo
open System

/// A group as a window carried by its own title bar finds it: read once on the group's thread
/// as the drag begins, so the main thread aims with no call into the group while it moves.
/// `tabs`: each tab's place on screen in the strip's order; `frame`: the group's frame;
/// `shown`: the window in front.
[<NoComparison>]
type TitleBarTarget = {
    strip:IntPtr
    tabs:Rect list
    dock:TabDock
    pinned:int
    frame:Rect
    shown:IntPtr
    windows:IntPtr list }

/// What letting go of a window carried by its title bar would do: nothing, or join a group's
/// tabs in a gap. It never splits: moving a window is how one is lined up beside another, and a
/// pointer stopped by another window's edge to do so offered a split; the tab drag splits.
[<NoComparison>]
type TitleBarAim =
    | OffTarget
    | OnBar of strip:IntPtr * index:int

/// The active tab relative to its frame, and the visible run of tabs relative to that centre.
type TitleBarGrip = { middle:Pt; fromBottom:bool; span:Rect }

/// The cached preview and its tab rectangles in screen coordinates. No group-owned
/// icons or drawing callbacks are needed to move the tabs on the desktop thread.
[<NoEquality; NoComparison>]
type TitleBarRow = {
    image:Img
    origin:Pt
    slots:(Tab * Rect) list
    original:Map<Tab,Rect>
    vertical:bool }

/// A group's strip as the target of a window carried by its own title bar.
type ITitleBarDropTarget =
    /// The drag began (true) or ended: the tabs come out for it, or may hide again. Begun, the
    /// group as the drag finds it is handed to `report` on the group's thread.
    abstract member titleBarDrag : bool * (TitleBarTarget -> unit) -> unit
    /// The row drawn out in full as it would stand with the tabs brought put in at the gap,
    /// `front`, the window carried, in front as a drop puts it and held up as a tab dragged in
    /// is, each tab shaped by its place in it, and its top left on screen, handed over
    /// on the group's thread. With the group's own tabs' places as the row stands now, read at
    /// the same moment: read as the drag began, the row may still have been coming out, and the
    /// gap was aimed beside it.
    abstract member rowImage : brought:(Tab * TabInfo) list * index:int * front:IntPtr * (TitleBarRow -> unit) -> unit
    /// Keep the strip hittable beneath the preview. Signal when its own pixels are back.
    abstract member coverRow : bool * (unit -> unit) -> unit
    /// The tabs a title bar drop would bring, with what they show, handed over on the group's
    /// thread: the window's own, or with `whole` every tab of the group in its order, as a group
    /// of several joins whole. With where the window's own tab's middle is from the frame's top
    /// left, as the tab rides on the window: the gap is aimed from there, where the tab is seen.
    abstract member tabInfos : whole:bool * IntPtr * ((Tab * TabInfo) list * TitleBarGrip option -> unit) -> unit
    /// The window's own tabs are shown in another group's row, where a release puts them: its own
    /// row, carried along with it, hides meanwhile, so they show in one place, as a tab drag's do.
    abstract member shownElsewhere : bool -> unit

/// Sizes in screen pixels, scaled for the monitor under the pointer.
type TitleBarMetrics = {
    /// Around the tabs, as a tab drag takes them.
    margin:int
    /// The title bar under the tabs, taken with them: a standard one's height.
    caption:int
    /// Along the monitor's edges, left to the system's snapping.
    band:int }

/// Where a window carried by its own title bar would go: the decisions only, over rectangles and
/// the groups as read, so tests check them without moving a window.
module TitleBarDrop =
    /// Logical pixels.
    let reach = 48
    let caption = 32
    let band = 8

    let isVertical dock = dock=TabDockLeft || dock=TabDockRight

    let metrics (scale:int -> int) margin =
        { margin=scale (max margin reach); caption=scale caption; band=scale band }

    /// Keep scrolled rows in the insertion order but out of the drop area.
    let tabBounds (t:TitleBarTarget) =
        match t.tabs with
        | [] -> None
        | first::rest ->
            let area = List.fold (fun (area:Rect) tab -> area.union tab) first rest
            let visible =
                if isVertical t.dock then area.intersection(Rect(Pt(area.left,t.frame.top),Sz(area.width,t.frame.height)))
                else area
            if visible.isEmpty then None else Some visible

    let withinBar (m:TitleBarMetrics) (t:TitleBarTarget) bounds (pt:Pt) =
        bounds |> Option.exists(fun (r:Rect) ->
            pt.x>=r.left-m.margin && pt.x<r.right+m.margin &&
            ((pt.y>=r.top-m.margin && pt.y<r.bottom+m.margin) ||
             (pt.y>=t.frame.top && pt.y<t.frame.top+min m.caption t.frame.height)))

    let onBar m t pt = withinBar m t (tabBounds t) pt

    /// The gap among the tabs nearest the pointer, never ahead of the pinned tabs.
    let insertion (t:TitleBarTarget) (pt:Pt) =
        let before =
            t.tabs |> List.filter(fun r ->
                if isVertical t.dock then r.top+r.height/2<pt.y else r.left+r.width/2<pt.x)
            |> List.length
        max t.pinned before

    /// Within `band` of the monitor's edges, where the system snaps and shows its layouts.
    let inBand bandWidth (monitor:Rect) (pt:Pt) =
        pt.x<monitor.left+bandWidth || pt.x>=monitor.right-bandWidth ||
        pt.y<monitor.top+bandWidth || pt.y>=monitor.bottom-bandWidth

    let private nearest (r:Rect) (p:Pt) =
        Pt(between (r.left,r.right-1) p.x,between (r.top,r.bottom-1) p.y)

    /// Prefer the active tab. Across a gap, check visibility on the nearest real tab,
    /// since the space between the two rows often belongs to the desktop.
    let aim (m:TitleBarMetrics) (monitor:Rect) (pt:Pt) (tab:Pt) (span:Rect) targets hitAt =
        if inBand m.band monitor pt then OffTarget else
        let direct =
            if targets |> Seq.exists(fun (t,bounds) -> withinBar m t bounds tab) then hitAt tab
            else None
        match direct with
        | Some t when onBar m t tab -> OnBar(t.strip,insertion t tab)
        | _ ->
            targets |> Seq.choose(fun (t,bounds) ->
                bounds |> Option.bind(fun r ->
                    let edge = nearest r tab
                    let contact = nearest span edge
                    if abs(contact.x-edge.x)<=m.margin && abs(contact.y-edge.y)<=m.margin then
                        // A missed hit over the target frame means an occluder, not empty space.
                        let probe = if t.frame.containsPoint contact then contact else edge
                        Some(t,probe,contact)
                    else None))
            |> Seq.sortBy(fun (_,probe,_) -> probe.distance tab)
            |> Seq.tryPick(fun (t,probe,contact) ->
                if probe<>tab && (hitAt probe |> Option.exists(fun visible -> visible.strip=t.strip)) then
                    Some(OnBar(t.strip,insertion t contact))
                else None)
            |> Option.defaultValue OffTarget
