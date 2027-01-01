namespace Bemo
open System
open System.Diagnostics
open System.Drawing
open System.Drawing.Imaging
open System.IO
open System.Reflection
open System.Threading
open System.Windows.Forms
open Bemo.Win32.Forms

/// EXPERIMENTAL: refreshing tabs moved maximized to a monitor of another scale.
///
/// Seen on Windows 11 24H2 with two monitors of different scales (100% and 125%): a maximized
/// group moved to the other monitor (Win+Shift+arrow) left the tabs behind drawing nothing.
/// Switched to, Edge went on showing the tab before it and a click went back there; Explorer
/// showed black; the taskbar preview was blank, even with WindowTabs closed. The window was in
/// place, at its size, with its new DPI, neither cloaked nor layered, until resized by hand.
/// Not seen on 26H2 (build 26300) nor between monitors of one scale, nor with restored windows.
///
/// Only a change of state made it draw: minimized and maximized again (or restored and
/// maximized). A redraw, SWP_FRAMECHANGED, WM_SIZE, WM_DISPLAYCHANGE, WM_DWMCOMPOSITIONCHANGED,
/// WM_THEMECHANGED, a 1 px move, a restack and a hide and show did nothing. Restoring the tabs
/// behind as they moved was tried and dropped: every window was seen resizing and the tabs went.
///
/// So the tabs behind are only marked as the group changes scale, and each is minimized and
/// maximized once, without the animation, as it first comes in front; the group ignores that
/// tab's own minimize and maximize meanwhile. A slight jolt shows on that one switch.
/// Set `enabled` to false to turn it off; remove this module and its uses in WindowGroup
/// (staleFrames, refreshing, refreshFrame, isRefreshing) to take it out.
module ScaleChangeRefresh =
    let enabled = true
    /// Windows 26H2 draws such a window again by itself.
    let applies = enabled && Environment.OSVersion.Version.Build < 26300

module TabNavigation =
    /// Right neighbour in tab order, or the left one when the closed tab was last.
    let neighbour (order:IntPtr list) closed =
        order |> List.tryFindIndex ((=) closed)
        |> Option.bind(fun index ->
            let remaining = order |> List.filter ((<>) closed)
            if remaining.IsEmpty then None
            else Some remaining.[min index (remaining.Length-1)])

    /// Closing hides a window before destroying it, and Windows activates the window
    /// below it before discovery removes it. Until then the tab is closing, not gone.
    let isClosing order isOpen hwnd = List.contains hwnd order && not(isOpen hwnd)

    /// An early foreground event for the window below a closing tab is not a selection.
    let rememberActive order isOpen previous foreground =
        if not(List.contains foreground order) then previous
        else
            match previous with
            | Some hwnd when isClosing order isOpen hwnd -> previous
            | _ -> Some foreground

    /// The tab in front before the one there now, to go back to: still a tab of the group, open,
    /// and not the one in front already.
    let lastActive (order:IntPtr list) isOpen previous foreground =
        previous |> Option.filter(fun hwnd -> hwnd<>foreground && List.contains hwnd order && isOpen hwnd)

    /// As in a browser, a tab closed before another tab was selected returns to the
    /// tab it was opened from; otherwise to its neighbour.
    let successor (order:IntPtr list) isOpen closed opener =
        match opener with
        | Some(tab,owner) when tab=closed && owner<>closed && List.contains owner order && isOpen owner -> Some owner
        | _ -> neighbour (order |> List.filter(fun item -> item=closed || isOpen item)) closed

    /// Only closing the active tab selects another. A removed HWND that is still open
    /// is being dragged or ungrouped, and a background group is never activated. Windows
    /// can activate a window outside the group as the active tab closes; the group is not
    /// in the background when the foreground left the tab for that close.
    let closeTarget (order:IntPtr list) isOpen closed foreground active opener leftOnClose =
        if isOpen closed || active<>Some closed then None
        elif foreground<>IntPtr.Zero && foreground<>closed && not(List.contains foreground order) && not leftOnClose then None
        else successor order isOpen closed opener

    /// Windows and some applications activate another window before hiding, destroying or
    /// minimizing the active one. A tab that goes soon after the foreground moved from it
    /// to another tab, with no selection since, was not left for that tab.
    let leftJustBefore (left:(IntPtr * IntPtr * int64) option) gone active now =
        match left with
        | Some(tab,next,time) -> tab=gone && active=Some next && now-time <= 500L
        | None -> false

    /// Closing the active tab activates the previously used window, which can be outside the
    /// group. A tab that goes soon after the foreground left it for another application closed
    /// in the foreground, unlike one the user left first.
    let leftGroupJustBefore (left:(IntPtr * int64) option) gone now =
        match left with
        | Some(tab,time) -> tab=gone && now-time <= 500L
        | None -> false

    /// Chromium browsers hide the window they close and destroy it a moment later. A successor
    /// activated between the two was undone at the destruction: the tab that took the foreground
    /// at the hide got it back. A hidden tab whose window still exists is settling until the
    /// window is destroyed, or until its app has kept it this long.
    let HideGraceMs = 250L
    let closeSettling (hiddenAt:int64 option) exists now =
        match hiddenAt with
        | Some at when exists -> now-at < HideGraceMs
        | _ -> false

    /// The successor of a closed tab may take the foreground by force only while the group had
    /// it: the closed tab was still in front, or the foreground left it once it was already
    /// closing. A user who chose another window first is not pulled back.
    let forceOnClose lastForeground closingWhenLeft closed =
        lastForeground=closed || closingWhenLeft=Some closed

    /// Selecting another tab forgets the opener, but Windows activating the window
    /// below a closing tab does not.
    let keepOpener order isOpen opener foreground =
        match opener with
        | Some(tab,_) when foreground<>tab && List.contains foreground order && not(isClosing order isOpen tab) -> None
        | _ -> opener

    /// Foreground events can arrive out of order. A late event for one tab must not undo
    /// the activation of another tab of the group that is in the foreground now.
    let currentForeground (order:IntPtr list) event actual =
        if actual<>event && List.contains actual order then actual else event

    /// A late reorder from a follower can arrive after the placement queue has gone idle.
    let focusedOrder (order:List2<IntPtr>) focused =
        if order.tryHead<>Some focused && order.contains((=) focused) then order.where((<>) focused).prepend focused
        else order

    /// Foreground events are asynchronous. Prefer current OS focus when it is in
    /// this group; a background group can still navigate from its last top tab.
    let currentTab (order:IntPtr list) foreground previousTop =
        if List.contains foreground order then Some foreground else previousTop

    let targetIndex (order:IntPtr list) foreground previousTop next =
        currentTab order foreground previousTop
        |> Option.bind(fun hwnd -> order |> List.tryFindIndex ((=) hwnd))
        |> Option.map(fun index -> (index + (if next then 1 else order.Length-1)) % order.Length)

    /// The tab a number of steps along from the current one, wrapping as switching does.
    let stepTarget (order:IntPtr list) current previousTop steps next =
        currentTab order current previousTop
        |> Option.bind(fun hwnd -> order |> List.tryFindIndex ((=) hwnd))
        |> Option.map(fun index ->
            let count = order.Length
            order.[((index + (if next then steps else -steps)) % count + count) % count])

    /// A wheel notch is 120. High-resolution wheels and touchpads send one in parts, so only
    /// whole notches count and the rest waits for the next part; turning back or pausing
    /// starts afresh. Returns the whole notches, negative towards the user, and the rest.
    let wheelNotches rest delta fresh =
        let rest = if fresh || (rest<>0 && sign rest<>sign delta) then 0 else rest
        let total = rest + delta
        total / 120, total % 120

    /// What a wheel turn does over a group: "move" the tab with Ctrl over the strip, "switch" tabs
    /// over the strip or with Shift over one of the group's windows, else nothing. With Shift over
    /// a window whose app keeps its tab keys, the turn is that app's; over the strip, the tabs'.
    let wheelAction ctrlScroll shiftScroll ctrl shift (overStrip:unit -> bool) (overWindow:unit -> bool) (keepsKeys:unit -> bool) =
        if ctrlScroll && ctrl then (if overStrip() then "move" else "")
        elif shiftScroll && shift then (if overStrip() || (overWindow() && not (keepsKeys())) then "switch" else "")
        elif overStrip() then "switch"
        else ""

    /// Notches still to be stepped through, negative towards the user. Each notch counts;
    /// turning the other way drops the steps still waiting and goes that way instead.
    let addSteps pending notches =
        if pending<>0 && sign pending<>sign notches then notches else pending+notches

    /// Each tab a step passes stays in front this long, a couple of frames, so it is drawn and
    /// the tabs are seen to move through it instead of jumping.
    let scrollStepInterval = 40

module StripOwner =
    /// Whether a window may own the tab strip, which then rises with it: one whose input the strip
    /// may share, but not a Store app's frame, as Windows Settings'. Owned by one, the strip shared
    /// its thread's input queue and took no clicks while the app was in front; owned by nothing it
    /// is watched instead, as for a window with other rights.
    let mayOwn (className:string) (sharesInput:bool) = sharesInput && className<>"ApplicationFrameWindow"

module TabOrder =
    /// The tabs after one along the strip; none for a tab not on it.
    let after (order:'a list) (tab:'a) =
        match List.tryFindIndex ((=) tab) order with
        | Some index -> List.skip (index+1) order
        | None -> []
/// Native window properties survive WindowTabs restarts and expire with their owning HWND.
module WindowTabLayout =
    let private key = "WindowTabs.TabLayout.v1"
    let private defaultsKey = "WindowTabs.ColumnDefaults.v1"
    // Two positive 32-bit properties keep the shape and the RGB or palette choice
    // across restarts without changing the existing layout marker.
    let private borderKey = "WindowTabs.Border.v1"
    let private colorKey = "WindowTabs.BorderColor.v1"
    let private saveBorder hwnd (style:GroupBorderStyle) =
        let visibility = match style.visibility with None -> 0 | Some true -> 1 | Some false -> 2
        let shape = (visibility <<< 21) ||| style.width ||| ((style.radius+1) <<< 5) ||| (style.opacity <<< 12) |||
                    (if style.includeTabs then 1 <<< 19 else 0) ||| (if style.activeOnly then 1 <<< 20 else 0)
        let color =
            match style.color with
            | None -> 0
            | Some(PaletteColor i) -> i+1
            | Some(AccentColor WindowsAccent) -> 0x2000000
            | Some(AccentColor AdaptiveAccent) -> 0x2000001
            | Some(CustomColor c) -> 0x1000000 ||| (c.ToArgb() &&& 0xffffff)
        WinUserApi.SetProp(hwnd,borderKey,IntPtr(shape)) |> ignore
        if color=0 then WinUserApi.RemoveProp(hwnd,colorKey) |> ignore
        else WinUserApi.SetProp(hwnd,colorKey,IntPtr(color)) |> ignore

    let private readBorder hwnd =
        let shape = int (WinUserApi.GetProp(hwnd,borderKey).ToInt64())
        let code = int (WinUserApi.GetProp(hwnd,colorKey).ToInt64())
        let color =
            if code>0 && code<=Theme.tabPaletteSize then Some(PaletteColor(code-1))
            elif code>=0x1000000 && code<=0x1ffffff then Some(CustomColor(Color.FromRGB(code &&& 0xffffff)))
            elif code=0x2000000 then Some(AccentColor WindowsAccent)
            elif code=0x2000001 then Some(AccentColor AdaptiveAccent)
            else None
        let visibility = match shape >>> 21 with 1 -> Some true | 2 -> Some false | _ -> None
        let style = { visibility=visibility; width=shape &&& 31; radius=((shape >>> 5) &&& 127)-1; opacity=(shape >>> 12) &&& 127
                      includeTabs=(shape &&& (1 <<< 19))<>0; activeOnly=(shape &&& (1 <<< 20))<>0; color=color }
        if style.valid then Some style else None

    let private markers = [|(0x57,false,false); (0x6f,true,true); (0x67,true,false); (0x77,false,true)|]
    let save hwnd (layout:GroupTabLayout) =
        match layout.border with
        | Some style -> saveBorder hwnd style
        | None ->
            WinUserApi.RemoveProp(hwnd,borderKey) |> ignore
            WinUserApi.RemoveProp(hwnd,colorKey) |> ignore
        let defaults = (if layout.inheritWidth then 1 else 0) ||| (if layout.inheritIcons then 2 else 0)
        if defaults=0 then WinUserApi.RemoveProp(hwnd,defaultsKey) |> ignore
        else WinUserApi.SetProp(hwnd,defaultsKey,IntPtr(defaults)) |> ignore
        let dock = match layout.dock with TabDockTop -> 0 | TabDockBottom -> 1 | TabDockLeft -> 2 | TabDockRight -> 3
        let alignment = function TabLeft -> 0 | TabCenter -> 1 | TabRight -> 2
        let width = between SettingsCatalog.columnWidthRange layout.columnWidth
        // A dragged row's place in 254 steps above the alignments; 0 for none, as before it was kept.
        let placed = match layout.position with Some fraction -> 1+int(Math.Round(254.0*max 0.0 (min 1.0 fraction))) | None -> 0
        let marker,_,_ = markers |> Array.find(fun (_,hide,keep) -> hide=layout.transparentMode && keep=layout.keepWindowSizes)
        // Old markers have both low bits set and represent explicit saved values.
        let marker = marker - (if layout.inheritDock then 1 else 0) - (if layout.inheritAlignment then 2 else 0)
        let value = (marker <<< 24) ||| width ||| (dock <<< 9) ||| (alignment layout.normalAlignment <<< 11) ||| (alignment layout.insideAlignment <<< 13) ||| (if layout.iconOnly then 1 <<< 15 else 0) ||| (placed <<< 16)
        WinUserApi.SetProp(hwnd,key,IntPtr(value)) |> ignore

    let read hwnd =
        let value = WinUserApi.GetProp(hwnd,key).ToInt64()
        let width = int(value &&& 511L)
        let normal,inside = int((value >>> 11) &&& 3L),int((value >>> 13) &&& 3L)
        let placed = int((value >>> 16) &&& 255L)
        // The old combined option added the second check automatically.
        let marker = match int (value >>> 24) with 0x5f -> 0x77 | tag -> tag
        match markers |> Array.tryFind(fun (tag,_,_) -> (marker ||| 3)=tag) with
        | Some(_,hide,keep) when width>=fst SettingsCatalog.columnWidthRange && width<=snd SettingsCatalog.columnWidthRange && normal<=2 && inside<=2 ->
            let alignment = function 0 -> TabLeft | 1 -> TabCenter | _ -> TabRight
            let dock = match int((value >>> 9) &&& 3L) with 0 -> TabDockTop | 1 -> TabDockBottom | 2 -> TabDockLeft | _ -> TabDockRight
            let defaults = WinUserApi.GetProp(hwnd,defaultsKey).ToInt32()
            Some {inheritWidth=defaults &&& 1<>0; inheritIcons=defaults &&& 2<>0
                  border=readBorder hwnd;dock=dock;columnWidth=width;normalAlignment=alignment normal;insideAlignment=alignment inside;iconOnly=value &&& 32768L <> 0L
                  inheritDock=marker &&& 1=0; inheritAlignment=marker &&& 2=0
                  transparentMode=hide; keepWindowSizes=keep
                  position=(if placed=0 then None else Some(float(placed-1)/254.0))}
        | _ -> None

/// A pane window's place in its group's split view, kept on the window itself as the group
/// token is, so a restarted WindowTabs shows the split again as the windows come back.
/// Properties hold a pointer-sized value, so the place is spread over a few, each within 31
/// bits for a 32-bit process: the path with its flags, a ratio per split above, and the frame.
module WindowSplitLayout =
    let private splitKey = "WindowTabs.Split.Id.v1"
    let private paneKey = "WindowTabs.Split.Pane.v1"
    let private ratioKey depth = sprintf "WindowTabs.Split.Ratio.v1.%d" depth
    let private frameKeys = ["WindowTabs.Split.Frame.v1.X";"WindowTabs.Split.Frame.v1.Y";"WindowTabs.Split.Frame.v1.W";"WindowTabs.Split.Frame.v1.H"]
    let private marker = 0x40000000
    /// Coordinates are kept positive; the frame is at most this far from the origin.
    let private offset = 0x20000000
    let maxDepth = 12
    let private value hwnd key = int(WinUserApi.GetProp(hwnd,key).ToInt64() &&& 0x7FFFFFFFL)
    let save hwnd (pane:SavedPane) (frame:Rect) =
        if pane.levels.Length<=maxDepth && [frame.x;frame.y;frame.width;frame.height] |> List.forall(fun v -> abs v<offset) then
            let levels =
                pane.levels |> List.mapi(fun depth (axis,side) ->
                    ((if axis=Stacked then 1 else 0) ||| (if side=Second then 2 else 0)) <<< (4+2*depth))
                |> List.fold (|||) 0
            let flags = (if pane.focused then 1<<<28 else 0) ||| (if pane.parked then 1<<<29 else 0)
            WinUserApi.SetProp(hwnd,splitKey,IntPtr(pane.splitId+1)) |> ignore
            WinUserApi.SetProp(hwnd,paneKey,IntPtr(marker ||| pane.levels.Length ||| levels ||| flags)) |> ignore
            pane.ratios |> List.iteri(fun depth ratio ->
                WinUserApi.SetProp(hwnd,ratioKey depth,IntPtr(marker ||| int(Math.Round(ratio*10000.0)))) |> ignore)
            for key,v in List.zip frameKeys [frame.x;frame.y;frame.width;frame.height] do
                WinUserApi.SetProp(hwnd,key,IntPtr(v+offset)) |> ignore
    let clear hwnd =
        if WinUserApi.IsWindow hwnd && value hwnd paneKey &&& marker <> 0 then
            WinUserApi.RemoveProp(hwnd,splitKey) |> ignore
            WinUserApi.RemoveProp(hwnd,paneKey) |> ignore
            for depth in 0..maxDepth-1 do WinUserApi.RemoveProp(hwnd,ratioKey depth) |> ignore
            for key in frameKeys do WinUserApi.RemoveProp(hwnd,key) |> ignore
    let read hwnd =
        let packed = value hwnd paneKey
        if packed &&& marker = 0 then None
        else
            let depth = packed &&& 15
            let levels =
                [for level in 0..depth-1 ->
                    let bits = (packed >>> (4+2*level)) &&& 3
                    (if bits &&& 1 = 1 then Stacked else SideBySide),(if bits &&& 2 = 2 then Second else First)]
            let ratios =
                [for level in 0..depth-1 ->
                    let stored = value hwnd (ratioKey level)
                    if stored &&& marker = 0 then 0.5 else float(stored &&& 0xFFFF)/10000.0]
            match frameKeys |> List.map(fun key -> value hwnd key-offset) with
            | [x;y;w;h] when w>0 && h>0 && depth<=maxDepth ->
                Some({splitId=max 0 (value hwnd splitKey-1);levels=levels;ratios=ratios;focused=(packed &&& (1<<<28))<>0;parked=(packed &&& (1<<<29))<>0},Rect(Pt(x,y),Sz(w,h)))
            | _ -> None

/// Where a tab dragged out onto the desktop puts its window. Sizes are of the visible frame.
module DragOutPlacement =
    /// The window's size now, as the group had it, maximized or not; where a side spans most of
    /// the screen, the whole window is scaled down, its proportions kept, until that side spans
    /// three fifths of it. Taken side by side, or from its size before any group, the window
    /// and its image in the drag came out of proportion with what was dragged.
    let size (current:Sz) (work:Rect) =
        let reach = max (float current.width/float(max 1 work.width)) (float current.height/float(max 1 work.height))
        if reach<=0.8 then current
        else
            let scale = 0.6/reach
            Sz(max 1 (int(Math.Round(float current.width*scale))),max 1 (int(Math.Round(float current.height*scale))))
    /// The monitor a drop at this point lands on: the one under it, else the nearest.
    let monitorAt (pt:Pt) =
        Mon.fromPoint pt |> Option.orElse(Mon.fromHMonitor(WinUserApi.MonitorFromPoint(pt.POINT,MonitorFlags.MONITOR_DEFAULTTONEAREST)))
    /// A window spanning displays can land mostly on the far side of the pointer.
    let monitorFor (frame:Rect) =
        let mutable bounds = frame.RECT
        Mon.fromHMonitor(WinUserApi.MonitorFromRect(&bounds,MonitorFlags.MONITOR_DEFAULTTONEAREST))

    let workspaceOffset frame =
        monitorFor frame |> Option.map(fun mon -> mon.workRect.location.sub mon.displayRect.location)
                         |> Option.defaultValue Pt.empty

    /// Keep a usable piece of the caption on any monitor, even when single tabs auto-hide.
    /// Use the same minimum as IndependentWindowParking when it restores a window.
    let reachable areas (frame:Rect) =
        let caption = min frame.height (Dpi.scale 32)
        let candidate (area:Rect) =
            let width = min area.width (min frame.width (Dpi.scale 48))
            let height = min area.height (min caption (Dpi.scale 12))
            let x = between (area.left+width-frame.width,area.right-width) frame.x
            let y = between (area.top+height-caption,area.bottom-height) frame.y
            Rect(Pt(x,y),frame.size)
        areas |> List.map candidate |> List.minBy(fun r -> frame.location.distance r.location)

    /// Only the grip and a draggable part of the caption need to stay in reach.
    let place (pt:Pt) (size:Sz) (work:Rect) areas measure =
        let centre = Pt(work.left+(work.width-size.width)/2,work.top+(work.height-size.height)/2)
        let align (frame:Rect) =
            let (grip:Pt),(tab:Rect) = measure frame
            let dx,dy = min tab.width (Dpi.scale 24),min tab.height (Dpi.scale 12)
            let delta = pt.sub grip
            let exposed area =
                let part = (tab.move(delta.x,delta.y)).intersection area
                part.width>=dx && part.height>=dy
            let target =
                if List.exists exposed areas then frame.move(delta.x,delta.y)
                else
                    let x = between (work.left+dx-tab.right,work.right-dx-tab.left) delta.x
                    let y = between (work.top+dy-tab.bottom,work.bottom-dy-tab.top) delta.y
                    frame.move(x,y)
            reachable areas target
        // Near the top or bottom the first move can flip the strip inside the frame.
        Rect(centre,size) |> align |> align

    /// Measure the tab after it becomes a singleton, using the same layout as the live strip.
    /// A tab compressed among neighbours can be much wider after release.
    let landing unified (pt:Pt) (drag:TabDragInfo) (size:Sz) (appearance:TabAppearanceInfo) buttonMode (work:Rect) areas =
        let layout = drag.layout
        let dock = layout.dock
        let always = buttonMode="Always"
        let height = appearance.tabHeight
        let onlyIcons = layout.iconOnly || ((dock=TabDockLeft || dock=TabDockRight) && layout.columnWidth=fst SettingsCatalog.columnWidthRange)
        let width = if onlyIcons then Dpi.scale 50 else appearance.tabMaxWidth
        let contentWidth = width + (if always then TabAddButton.width height else 0)
        let columnWidth = Dpi.scale (if onlyIcons then fst SettingsCatalog.columnWidthRange else layout.columnWidth)
        let measure (frame:Rect) =
            let decorator =
                {windowBounds=frame; monitorBounds=List2(areas); decoratorHeight=height
                 decoratorHeightOffset=appearance.tabHeightOffset; decoratorIndentNormal=appearance.tabIndentNormal
                 decoratorIndentFlipped=appearance.tabIndentFlipped}
            let strip =
                match dock with
                | TabDockTop -> decorator.topPlacement(contentWidth,unified=unified)
                | TabDockBottom -> decorator.bottomPlacement contentWidth
                | _ ->
                    let content = TabMetrics.columnHeight (if always then 2 else 1) height
                    decorator.sidePlacement(dock,columnWidth,contentHeight=content,alignment=layout.normalAlignment,?position=layout.position,dropped=true)
            let bounds = strip.bounds
            let insideTop = strip.showInside && dock=TabDockTop
            let room =
                if buttonMode="Never" || bounds.right>work.right then None else
                let right = if insideTop then min work.right bounds.right else work.right
                Some(Rectangle.FromLTRB(work.left-bounds.x,work.top-bounds.y,right-bounds.x,work.bottom-bounds.y))
            let tabs = List2([drag.tab])
            let row : TabStripSprite<Tab> =
                { tabs=Map2(); lorder=tabs; zorder=tabs; size=bounds.size; dock=dock
                  appearance={appearance with tabMaxWidth=width}; onlyIcons=onlyIcons
                  direction=(if (dock=TabDockBottom)<>strip.showInside then TabDown else TabUp)
                  alignment=(if strip.showInside then layout.insideAlignment else layout.normalAlignment)
                  centerShift=(if insideTop then float(appearance.tabIndentFlipped-appearance.tabIndentNormal)/2.0 else 0.0)
                  position=layout.position; reserveAddButton=always; showAddButton=false; buttonScreen=room
                  hover=None; captured=None; slide=None; held=None; expandedRow=None; columnReveal=None; visibleSpan=None; blocked=[]; rowSlide=None
                  windowRight=None; scrollOffset=0; scrollExpansion=0.0f; transparent=false }
            let tab = row.tabBounds drag.tab
            let rect = Rect(bounds.location.add(tab.Location.Pt),tab.Size.Sz)
            rect.location.add(drag.offsetIn rect.size),rect
        place pt size work areas measure

/// Which group a window was in, kept on the window itself, so a restarted WindowTabs puts
/// windows back together as they were, however they came to be grouped.
module GroupRestartState =
    let private prefix = "WindowTabs.Restart."
    let private number hwnd key = int(WinUserApi.GetProp(hwnd,prefix+key).ToInt64())
    let private put hwnd key value = WinUserApi.SetProp(hwnd,prefix+key,IntPtr(value:int)) |> ignore
    let read hwnd =
        let rank = number hwnd "Order"
        if rank<=0 then None else
        let hide = match number hwnd "Hide" with 1 -> Some "Never" | 2 -> Some "Maximized" | 3 -> Some "Always" | _ -> None
        Some(rank-1,number hwnd "Active"=1,hide)
    let topmost hwnd = number hwnd "Topmost"=1
    let stackByApp hwnd = match number hwnd "StackByApp" with 1 -> Some false | 2 -> Some true | _ -> None
    let save hwnd rank active hide topmost byApp =
        put hwnd "StackByApp" (match byApp with Some false -> 1 | Some true -> 2 | None -> 0)
        put hwnd "Topmost" (if topmost then 1 else 0)
        put hwnd "Order" (rank+1)
        put hwnd "Active" (if active then 1 else 0)
        put hwnd "Hide" (match hide with Some "Never" -> 1 | Some "Maximized" -> 2 | Some "Always" -> 3 | _ -> 0)
    let clear hwnd = for key in ["Order";"Active";"Hide";"Topmost";"StackByApp"] do WinUserApi.RemoveProp(hwnd,prefix+key) |> ignore
    let taskbar hwnd = match number hwnd "Taskbar" with 1 -> Some false | 2 -> Some true | _ -> None
    let saveTaskbar hwnd choice = put hwnd "Taskbar" (match choice with Some false -> 1 | Some true -> 2 | None -> 0)

/// A manual stack belongs to the open windows in this group, through a restart or a taskbar rebuild.
module private WindowTabStack =
    let private key = "WindowTabs.TabStack.v1"
    let private styleKey = "WindowTabs.TabStackStyle.v1"
    let style hwnd =
        match WinUserApi.GetProp(hwnd,styleKey).ToInt64() with
        | 1L -> StackDropdown
        | 2L -> StackAccordion
        | _ -> FollowStackSetting
    let read hwnd =
        match WinUserApi.GetProp(hwnd,key).ToInt64() with
        | -2L -> Some AppTab
        | -1L -> Some DissolvedTab
        | 1L -> Some SeparateTab
        | n when n>1L && n<=int64 Int32.MaxValue -> Some(InStack(int n - 1))
        | _ -> None
    let save hwnd choice style =
        match style with
        | FollowStackSetting -> WinUserApi.RemoveProp(hwnd,styleKey) |> ignore
        | StackDropdown -> WinUserApi.SetProp(hwnd,styleKey,IntPtr(1)) |> ignore
        | StackAccordion -> WinUserApi.SetProp(hwnd,styleKey,IntPtr(2)) |> ignore
        match choice with
        | Some(InStack id) -> WinUserApi.SetProp(hwnd,key,IntPtr(id+1)) |> ignore
        | Some AppTab -> WinUserApi.SetProp(hwnd,key,IntPtr(-2)) |> ignore
        | Some DissolvedTab -> WinUserApi.SetProp(hwnd,key,IntPtr(-1)) |> ignore
        | Some SeparateTab -> WinUserApi.SetProp(hwnd,key,IntPtr(1)) |> ignore
        | None -> WinUserApi.RemoveProp(hwnd,key) |> ignore

module WindowGroupToken =
    let private key = "WindowTabs.Group.v1"
    let private random = Random()
    let fresh() = lock random (fun () -> random.Next(1,Int32.MaxValue))
    let save hwnd (token:int) = WinUserApi.SetProp(hwnd,key,IntPtr(token)) |> ignore
    let read hwnd =
        match WinUserApi.GetProp(hwnd,key).ToInt64() with
        | value when value>0L && value<=int64 Int32.MaxValue -> Some(int value)
        | _ -> None
    /// Whether the window's group was made by hand: put back together after a restart, it stays
    /// so, though no title of it was remembered, and auto grouping keeps out of it.
    let private madeByHandKey = "WindowTabs.Manual.v1"
    let saveMadeByHand hwnd value = WindowFlag.set madeByHandKey hwnd value
    let madeByHand hwnd = WindowFlag.get madeByHandKey hwnd

    let recoverAfterRestart (window:Window) =
        BatchDragWindows.restore window.hwnd
        if IndependentWindowParking.parked window.hwnd then IndependentWindowParking.restore window.hwnd
        elif (read window.hwnd).IsSome then IndependentWindowParking.recoverUnmarked window

module private PreviewTiming =
    // DWM can request several sizes for one flyout and skip a pending publication on close.
    let reuseMs = 500L
    let publicationMs = 2000L
    let retryBlankMs = 5000L
    let fresh age publishing = age<reuseMs || (publishing && age<publicationMs)

/// Chromium and Electron windows stop painting while another window covers them, so a tab
/// behind the active one prints blank, and a minimized one prints only a placeholder. Each
/// tab's last good capture stands in for it, kept small: thumbnails are a few hundred pixels
/// and a peek at a hidden tab may be soft. Kept by the group, for every picture of a tab: the
/// strip's preview on hover, printed off its thread, as much as the taskbar's.
/// Each is kept as a PNG: as pixels, every tab of every group held over a megabyte that nothing
/// looked at until its preview.
type private TabCaptureState() =
    member val saved : byte[] option = None with get,set
    member val blank = false with get,set
    member val busy = false with get,set
    member val publishPending = false with get,set
    member val completed = -PreviewTiming.retryBlankMs with get,set
    member val notify : (unit -> unit) option = None with get,set

type private CaptureResult =
    | LiveCapture of Img
    | SavedCapture of byte[] option

type TabCaptures(?now:unit -> int64) =
    let gate = obj()
    let clock = Diagnostics.Stopwatch.StartNew()
    let now = defaultArg now (fun () -> clock.ElapsedMilliseconds)
    let entries = Collections.Generic.Dictionary<IntPtr,TabCaptureState>()
    let mutable disposed = false
    let current hwnd state =
        match entries.TryGetValue hwnd with
        | true,active -> obj.ReferenceEquals(active,state)
        | _ -> false
    let bytes (state:TabCaptureState) = state.saved |> Option.map(fun image -> int64 image.Length) |> Option.defaultValue 0L

    static member maxSide = 800

    static member renderSize (size:Sz) scale =
        if scale=1.0 then size else
        let side value = max 1 (int (Math.Round(float value*scale)))
        Sz(side size.width,side size.height)

    /// Sample more densely near all four edges, where a sparse window may
    /// have its only controls. Avoid the outermost border and stop on contrast.
    static member private blank (bitmap:Bitmap) includeFrame =
        let width,height = bitmap.Width,bitmap.Height
        if width < 8 || height < 8 then true
        else
            let first = bitmap.GetPixel(width/2,height/2)
            let steps = 6
            let coordinate length index =
                if includeFrame then
                    let step = min index (2*steps+1-index)
                    let inset = max 1 (length*step*step/(2*steps*(steps+1)))
                    if index<=steps then inset else length-1-inset
                else length*(index+2)/(2*steps+5)
            let mutable same = true
            let mutable row = 1
            while same && row<=2*steps do
                let y = coordinate height row
                let mutable column = 1
                while same && column<=2*steps do
                    same <- bitmap.GetPixel(coordinate width column,y)=first
                    column <- column+1
                row <- row+1
            same

    static member isBlank bitmap = TabCaptures.blank bitmap true

    static member private scaled (source:Image) (size:Size) =
        let result = new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb)
        try
            use g = Graphics.FromImage(result)
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBilinear
            g.DrawImage(source,Rectangle(Point.Empty,size))
            result
        with _ ->
            result.Dispose()
            reraise()

    member _.count = lock gate (fun () -> entries.Values |> Seq.filter(fun entry -> entry.saved.IsSome) |> Seq.length)
    member _.keptBytes = lock gate (fun () -> entries.Values |> Seq.sumBy bytes)

    member private _.request hwnd (state:TabCaptureState) minimized inFront (capture:unit -> Img) (notify:(unit -> unit) option) =
        let start,saved = lock gate (fun () ->
            let age = now() - state.completed
            // A covered window may resume drawing without becoming the front tab.
            let wanted = current hwnd state && not minimized && (inFront || not state.blank || age>=PreviewTiming.retryBlankMs)
            let fresh = notify.IsSome && PreviewTiming.fresh age state.publishPending
            if notify.IsSome then state.publishPending <- false
            if wanted && not fresh && notify.IsSome then state.notify <- notify
            let start = wanted && not fresh && not state.busy
            if start then state.busy <- true
            start,state.saved)
        let grab() =
            try
                let live = capture()
                try
                    let saved =
                        // A covered app may still paint its frame after its content goes
                        // blank. Prefer the last good image until it comes forward again.
                        let includeFrame = inFront || saved.IsNone
                        if TabCaptures.blank live.bitmap includeFrame then None else
                        let source = live.bitmap
                        let ratio = min 1.0 (float TabCaptures.maxSide / float (max source.Width source.Height))
                        use copy = TabCaptures.scaled source (Size(max 1 (int(float source.Width*ratio)),max 1 (int(float source.Height*ratio))))
                        use stream = new MemoryStream()
                        copy.Save(stream,ImageFormat.Png)
                        Some(stream.ToArray())
                    let fallback = lock gate (fun () ->
                        if current hwnd state then
                            match saved with
                            | Some data ->
                                let previous = bytes state
                                state.saved <- Some data
                                ResourceCounters.capturesChanged (int64 data.Length-previous)
                                state.blank <- false
                            | None -> state.blank <- not inFront
                            state.completed <- now()
                        state.saved)
                    // Only a synchronous request takes ownership of the live bitmap.
                    if saved.IsSome && notify.IsNone then LiveCapture live else
                        live.bitmap.Dispose()
                        SavedCapture fallback
                with _ ->
                    live.bitmap.Dispose()
                    reraise()
            finally
                let doneNotify = lock gate (fun () ->
                    state.busy <- false
                    let callback = if current hwnd state then state.notify else None
                    state.notify <- None
                    state.publishPending <- callback.IsSome
                    callback)
                doneNotify |> Option.iter(fun ready -> ready())
        if not start then SavedCapture saved
        elif notify.IsNone then grab()
        else
            ThreadHelper.queueBackground(fun () -> try grab() |> ignore with _ -> ())
            SavedCapture saved

    /// Bind the preview to this membership, even if the same HWND later rejoins the group.
    member this.bind hwnd =
        let state = lock gate (fun () ->
            match entries.TryGetValue hwnd with
            | true,state -> state
            | _ ->
                let state = TabCaptureState()
                if not disposed then entries.Add(hwnd,state)
                state)
        fun (size:Size) minimized inFront (placeholder:unit -> Img) (capture:unit -> Img) (notify:(unit -> unit) option) ->
            match this.request hwnd state minimized inFront capture notify with
            | LiveCapture live -> live
            | SavedCapture None -> placeholder()
            | SavedCapture (Some data) ->
                use stream = new MemoryStream(data)
                use image = Image.FromStream(stream)
                Img(TabCaptures.scaled image size)

    /// A refresh has no bitmap consumer. Only a later DWM request needs the saved PNG decoded.
    member this.refreshFront hwnd capture ready =
        let existing = lock gate (fun () ->
            match entries.TryGetValue hwnd with true,state -> Some state | _ -> None)
        existing |> Option.iter(fun state -> this.request hwnd state false true capture (Some ready) |> ignore)

    member _.needsFrontCapture hwnd = lock gate (fun () ->
        match entries.TryGetValue hwnd with true,state -> state.blank | _ -> false)
    member _.shown hwnd = lock gate (fun () ->
        match entries.TryGetValue hwnd with
        | true,state -> state.blank <- false; state.completed <- -PreviewTiming.retryBlankMs; state.publishPending <- false
        | _ -> ())
    member _.forget hwnd = lock gate (fun () ->
        match entries.TryGetValue hwnd with
        | true,state ->
            ResourceCounters.capturesChanged (-(bytes state))
            state.saved <- None
            state.notify <- None
            entries.Remove hwnd |> ignore
        | _ -> ())
    interface IDisposable with
        member _.Dispose() = lock gate (fun () ->
            disposed <- true
            for state in entries.Values do
                ResourceCounters.capturesChanged (-(bytes state))
                state.saved <- None
                state.notify <- None
            entries.Clear())

module GroupBorder =
    let widthLimit, radiusLimit = 24,64
    let defaultWidth, defaultRadius = GroupBorderStyle.Default.width,GroupBorderStyle.Default.radius
    let private sizes zero limit =
        (zero,0) :: [for n in 1..limit -> Strings.TabMenu.borderPixels n,n]
    let widths = sizes Strings.TabMenu.borderOff widthLimit
    let radii = sizes Strings.TabMenu.borderSquare radiusLimit @ [Strings.TabMenu.borderMatch,-1]
    let opacities = [for n in 1..100 -> Strings.TabMenu.borderPercent n,n]
    let tryHex (text:string) =
        let code = text.Trim()
        let digits = if code.StartsWith("#") then code.Substring(1) else code
        if digits.Length=6 && Seq.forall Uri.IsHexDigit digits then Theme.parseTabColor ("#"+digits) else None
    let colors =
        [ yield Strings.TabMenu.borderAuto,None
          for index in Theme.tabColorOrder do yield Strings.Settings.tabColorNames.[index],Some(PaletteColor index)
          for source in [WindowsAccent;AdaptiveAccent] do yield SystemAccent.label source,Some(AccentColor source) ]
    let visible count width = count>1 && width>0
    let alpha activeOnly active opacity =
        if activeOnly && not active then 0uy
        else byte ((opacity*255 + 50) / (if active then 100 else 200))
    let cornerRadius maximized radius = if maximized then 0 else radius
    let automaticRadius supported snapped preference =
        if not supported || snapped || preference=1 then 0
        elif preference=3 then 4 else 8
    let windowRadius hwnd (frame:Rectangle) maximized radius =
        if maximized || radius>=0 then cornerRadius maximized radius
        elif not SystemCorners.supported.Value then 0
        else
            let work = Screen.FromRectangle(frame).WorkingArea
            let snapped =
                (frame.Left=work.Left || frame.Right=work.Right) &&
                (frame.Top=work.Top || frame.Bottom=work.Bottom)
            automaticRadius true snapped (DwmApi.CornerPreference hwnd)
    let color dark accent saved choice =
        choice |> Option.orElse saved
        |> Option.map(Theme.tabColor dark) |> Option.defaultValue accent

    /// The outer curve is independent of the stroke width. A wide border with a
    /// small radius can have round outer corners and square inner ones.
    let paint (graphics:Graphics) (size:Size) (color:Color) width radius =
        let shortest = min size.Width size.Height
        if width>0 && shortest>=3 then
            let w = float32 (Dpi.scale width |> max 1 |> min ((shortest-1)/2))
            let r = min (float32 shortest/2.0f) (float32 (Dpi.scale radius))
            let rect = RectangleF(0.0f,0.0f,float32 size.Width,float32 size.Height)
            use outer = DrawingPaths.rounded rect r
            use inner = DrawingPaths.rounded (RectangleF.Inflate(rect,-w,-w)) (max 0.0f (r-w))
            outer.FillMode <- Drawing2D.FillMode.Alternate
            outer.AddPath(inner,false)
            use brush = new SolidBrush(color)
            graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            graphics.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
            graphics.FillPath(brush,outer)

    let renderBehindTabs (size:Size) color width radius (inside:Rectangle) =
        let image = new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb)
        use graphics = Graphics.FromImage(image)
        // The strip owns the layered outline, so Windows stacks it above the tabs.
        if not inside.IsEmpty then graphics.ExcludeClip(inside)
        paint graphics size color width radius
        image

    let render size color width radius = renderBehindTabs size color width radius Rectangle.Empty

    /// Only extend the edge touching the strip. An inside or collapsed strip adds no area.
    let extension (body:Rectangle) (tabs:Rectangle) =
        let gap = Dpi.scale 4
        let left,right = max body.Left tabs.Left,min body.Right tabs.Right
        let top,bottom = max body.Top tabs.Top,min body.Bottom tabs.Bottom
        if tabs.IsEmpty then Rectangle.Empty
        elif right>left && tabs.Bottom>=body.Top-gap && tabs.Top<body.Top && tabs.Bottom<body.Bottom then
            Rectangle.FromLTRB(left,tabs.Top,right,body.Top)
        elif right>left && tabs.Top<=body.Bottom+gap && tabs.Bottom>body.Bottom && tabs.Top>body.Top then
            Rectangle.FromLTRB(left,body.Bottom,right,tabs.Bottom)
        elif bottom>top && tabs.Right>=body.Left-gap && tabs.Left<body.Left then
            Rectangle.FromLTRB(tabs.Left,top,body.Left,bottom)
        elif bottom>top && tabs.Left<=body.Right+gap && tabs.Right>body.Right then
            Rectangle.FromLTRB(body.Right,top,tabs.Right,bottom)
        else Rectangle.Empty

    /// Draw both contours in one fill so no line or double opacity remains at the join.
    let renderJoined (body:Rectangle) (bar:Rectangle) (color:Color) width radius =
        let outer = Rectangle.Union(body,bar)
        let image = new Bitmap(outer.Width,outer.Height,PixelFormat.Format32bppPArgb)
        use g = Graphics.FromImage(image)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
        // Work with the tabs above the window, then orient the path for the dock.
        let w,h = float32 outer.Width,float32 outer.Height
        let span,height,start,finish,depth =
            if bar.Bottom=body.Top || bar.Top=body.Bottom then
                if bar.Top=body.Bottom then g.TranslateTransform(0.f,h); g.ScaleTransform(1.f,-1.f)
                w,h,bar.Left-body.Left,bar.Right-body.Left,bar.Height
            else
                use transform =
                    if bar.Right=body.Left then new Drawing2D.Matrix(0.f,1.f,1.f,0.f,0.f,0.f)
                    else new Drawing2D.Matrix(0.f,1.f,-1.f,0.f,w,0.f)
                g.Transform <- transform
                h,w,bar.Top-body.Top,bar.Bottom-body.Top,bar.Width
        let a,b,d = float32 start,float32 finish,float32 depth
        use path = new Drawing2D.GraphicsPath(Drawing2D.FillMode.Alternate)
        let contour inset =
            let r = max 0.f (float32 (Dpi.scale radius)-inset) |> min ((min span (height-d))/2.f-inset) |> max 0.f
            let corner x y limit angle =
                let n = max 0.f (min limit r)
                let dx = if angle=180.f || angle=90.f then 0.f else -2.f*n
                let dy = if angle>=180.f then 0.f else -2.f*n
                if n>0.f then path.AddArc(x+dx,y+dy,2.f*n,2.f*n,angle,90.f)
                else path.AddLine(x,y,x,y)
            let l,t,u,v = inset,d+inset,span-inset,height-inset
            if b-a>2.f*inset then
                let cap = min d ((b-a)/2.f-inset)
                if a>0.f then
                    corner l t a 180.f
                    path.AddLine(a+l,t,a+l,t)
                corner (a+l) l cap 180.f
                corner (b-l) l cap 270.f
                if b<span then
                    path.AddLine(b-l,t,b-l,t)
                    corner u t (span-b) 270.f
            else
                corner l t r 180.f
                corner u t r 270.f
            corner u v r 0.f
            corner l v r 90.f
            path.CloseFigure()
        contour 0.f
        contour (min (float32 (Dpi.scale width)) ((min span (height-d)-1.f)/2.f))
        use brush = new SolidBrush(color)
        g.FillPath(brush,path)
        image

/// One transparent surface for the whole group, retained by Windows between repaints.
module PinnedFrameDrawing =
    let margin maximized highContrast = if maximized || highContrast then 0 else Dpi.scale 12

    let render (size:Size) (accent:Color) maximized highContrast =
        let pad = margin maximized highContrast
        let bitmap = new Bitmap(size.Width+2*pad,size.Height+2*pad,PixelFormat.Format32bppPArgb)
        use graphics = Graphics.FromImage(bitmap)
        graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let stroke = float32(max 1 (Dpi.scale 1))
        let inset = (stroke-1.0f)/2.0f
        let rect = RectangleF(float32 pad+inset,float32 pad+inset,float32 size.Width-stroke,float32 size.Height-stroke)
        let radius = if maximized then 0.0f else max 0.0f (float32(Dpi.scale 8) - inset)
        for distance in pad .. -1 .. 1 do
            let offset = float32 distance
            let glow = RectangleF.Inflate(rect,offset,offset)
            use path = DrawingPaths.rounded glow (radius+offset)
            let falloff = 1.0 - float(distance-1)/float pad
            use pen = new Pen(Color.FromArgb(int(124.0*falloff*falloff),accent),1.5f)
            graphics.DrawPath(pen,path)
        use edge = DrawingPaths.rounded rect radius
        use ink = new Pen(accent,stroke)
        graphics.DrawPath(ink,edge)
        bitmap

type GroupFrame() =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                 AutoScaleMode=AutoScaleMode.None)
    let mutable appearance = (SettingsColors.current()).accent
    let mutable highContrast = SystemInformation.HighContrast
    let mutable drawn = None
    let mutable uploads = 0
    member _.bitmapUploads = uploads
    override _.ShowWithoutActivation = true
    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW ||| WindowsExtendedStyles.WS_EX_NOACTIVATE |||
                      WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TRANSPARENT
        cp
    member _.refreshTheme() =
        appearance <- (SettingsColors.current()).accent
        highContrast <- SystemInformation.HighContrast

    member this.place(owner:IntPtr,frame:Rectangle,maximized:bool,?border:Color * int * int * byte,?tabs:Rectangle,?insideTabs:Rectangle) =
        let pinned = border.IsNone
        let ink,width,radius,alpha = defaultArg border (appearance,1,8,255uy)
        let color = if highContrast then SystemColors.Highlight else ink
        let bar = GroupBorder.extension frame (defaultArg tabs Rectangle.Empty)
        let relative = if bar.IsEmpty then Rectangle.Empty else Rectangle(bar.X-frame.X,bar.Y-frame.Y,bar.Width,bar.Height)
        let cutout = defaultArg insideTabs Rectangle.Empty
        let state = frame.Size,Dpi.value(),color,maximized,highContrast,width,radius,pinned,alpha,relative,cutout
        let pad = if pinned then PinnedFrameDrawing.margin maximized highContrast else 0
        let outer = if bar.IsEmpty then Rectangle.Inflate(frame,pad,pad) else Rectangle.Union(frame,bar)
        if min frame.Width frame.Height<=Dpi.scale 4 then this.Hide()
        else
            if Some state<>drawn then
                use image =
                    if pinned then PinnedFrameDrawing.render frame.Size color maximized highContrast
                    elif not bar.IsEmpty then GroupBorder.renderJoined frame bar color width radius
                    else GroupBorder.renderBehindTabs frame.Size color width radius cutout
                Win32Helper.UpdateLayeredWindow(this.Handle,outer.Location,image,alpha)
                uploads <- uploads+1
                drawn <- Some state
            // A position-only layered update can leave Form.Location at the first
            // position, so moving back there would skip the update.
            elif Win32Helper.GetWindowRectangle(this.Handle).Location<>outer.Location then
                Win32Helper.UpdateLayeredWindow(this.Handle,outer.Location)
            if not this.Visible then
                if owner=IntPtr.Zero then this.Show()
                else this.Show({new IWin32Window with member _.Handle = owner})

/// The main STA tracks outlines for windows without a tab strip to own them.
module StandalonePinnedFrames =
    let private os = OS()
    let private frames = System.Collections.Generic.Dictionary<IntPtr,(int * int) * GroupFrame * IDisposable>()
    let private identity hwnd = Win32Helper.GetWindowProcessId(hwnd),Win32Helper.GetWindowThreadId(hwnd)
    let mutable private watch : (WindowRefreshQueue * IDisposable) option = None

    let private stopIfEmpty() =
        if frames.Count=0 then
            watch |> Option.iter(fun (_,resources) -> resources.Dispose())
            watch <- None

    let private remove hwnd =
        match frames.TryGetValue hwnd with
        | true,(_,_,resources) ->
            frames.Remove hwnd |> ignore
            resources.Dispose()
        | _ -> ()

    let private refresh hwnd =
        let saved,frame,_ = frames.[hwnd]
        let window = os.windowFromHwnd hwnd
        if not (WinUserApi.IsWindow hwnd) || identity hwnd<>saved || not window.isTopMost then
            remove hwnd
        elif GroupTopmost.marked hwnd || window.isMinimized || not window.isVisible || WindowCloaking.IsCloaked hwnd then
            frame.Hide()
        else
            let bounds = window.visibleBounds
            if os.isOnScreen bounds then
                let previousDpi = Dpi.value()
                try
                    Dpi.set(Dpi.forMonitor hwnd)
                    frame.refreshTheme()
                    frame.place(IntPtr.Zero,bounds.Rectangle,window.isMaximized)
                finally Dpi.set previousDpi
                if frame.Visible then
                    let outline = os.windowFromHwnd frame.Handle
                    let above = window.prevZorder
                    if not outline.isTopMost then outline.makeTopMost()
                    if above.hwnd<>outline.hwnd then
                        if above.hwnd=IntPtr.Zero || not above.isTopMost then outline.makeTopMost()
                        else outline.insertAfter above
            else frame.Hide()

    let private refreshWindows windows =
        for hwnd in windows do
            if frames.ContainsKey hwnd then refresh hwnd
        stopIfEmpty()

    /// Reordering can affect every outline. A move normally affects just one.
    let private watchFrames() =
        match watch with
        | Some(queue,_) -> queue
        | None ->
            let resources = new LifetimeScope(ignore)
            let refreshAll() = refreshWindows (frames.Keys |> Seq.toArray)
            let queue = resources.Own(new WindowRefreshQueue(16,refreshWindows,refreshAll))
            resources.Own(os.setTopLevelOrderEvent queue.RequestAll) |> ignore
            // Recover missed events and changes such as a new theme with stationary windows.
            let fallback = resources.Own(new Timer(Interval=2000))
            fallback.Tick.Add(fun _ -> queue.RequestAll())
            fallback.Start()
            watch <- Some(queue,resources)
            queue

    let show hwnd =
        remove hwnd
        let resources = new LifetimeScope(ignore)
        let frame = resources.Own(new GroupFrame())
        frames.Add(hwnd,(identity hwnd,frame,resources))
        refresh hwnd
        if frames.ContainsKey hwnd then
            let queue = watchFrames()
            let window = os.windowFromHwnd hwnd
            let events =
                [WinEvent.EVENT_OBJECT_LOCATIONCHANGE; WinEvent.EVENT_OBJECT_SHOW; WinEvent.EVENT_OBJECT_HIDE
                 WinEvent.EVENT_OBJECT_DESTROY; WinEvent.EVENT_OBJECT_CLOAKED; WinEvent.EVENT_OBJECT_UNCLOAKED
                 WinEvent.EVENT_SYSTEM_MINIMIZESTART; WinEvent.EVENT_SYSTEM_MINIMIZEEND]
            resources.Own(window.setWinEventHooks events (fun _ -> queue.RequestWindow hwnd)) |> ignore
        else stopIfEmpty()

    let hide hwnd =
        remove hwnd
        stopIfEmpty()

    let clear() =
        for hwnd in frames.Keys |> Seq.toArray do remove hwnd
        stopIfEmpty()

type GroupBehavior = { topmost:bool; autoHide:string option }

type GroupMenuChoices = {
    alwaysOnTop: bool
    border: GroupBorderStyle option
    stackByApp: bool option
    iconOnly: bool option
    transparentMode: bool
    keepWindowSizes: bool
    dock: TabDock option
    columnWidth: int option
    alignments: (TabDirection * Bemo.TabAlignment) list
    autoHideMode: string option }

/// A shell attention request can pulse about once a second after the launch
/// finishes. Follow only bursts that actually started during this launch.
type TemplateAttention() =
    let starting = Collections.Generic.HashSet<IntPtr>()
    let pulses = Collections.Generic.Dictionary<IntPtr,int64>()
    let mutable finishedAt = 0L
    member _.Start hwnd = starting.Add hwnd |> ignore
    member _.Starting hwnd = starting.Contains hwnd
    member _.Acknowledge hwnd = pulses.Remove hwnd |> ignore
    member _.Finish now =
        starting.Clear()
        finishedAt <- now
    member _.Suppress(hwnd,now) =
        if starting.Contains hwnd then
            pulses.[hwnd] <- now
            true
        else
            match pulses.TryGetValue hwnd with
            | true,last when now-last<=1500L && now-finishedAt<=5000L ->
                pulses.[hwnd] <- now
                true
            | true,_ -> pulses.Remove hwnd |> ignore; false
            | _ -> false

type private WindowEventRoutes = Collections.Generic.Dictionary<IntPtr,(obj * (WinEvent -> unit)) list>

/// The desktop owns one location/title hook per UI thread and one floating bar
/// location hook per process (thread zero). Membership can overlap during a transfer.
type ThreadWindowEvents(dispatcher:IDispatcher) =
    let os = OS()
    let sources = Collections.Generic.Dictionary<int * int, IDisposable * WindowEventRoutes>()

    member _.subscribe(source:int * int, hwnd:IntPtr, post:WinEvent -> unit) =
        let token = obj()
        let mutable disposed = 0
        let deliver evt = if Volatile.Read(&disposed)=0 then post evt
        let add() =
            let routes =
                match sources.TryGetValue source with
                | true,(_,routes) -> routes
                | _ ->
                    let routes = WindowEventRoutes()
                    let pid,tid = source
                    // A floating bar can be created on another thread of the same process.
                    // Match its owner once, before waking any group.
                    let receive _ event target _ _ _ _ =
                        let key = if tid=0 then WinUserApi.GetWindow(target,GetWindowConstants.GW_OWNER) else target
                        match routes.TryGetValue key with
                        | true,entries ->
                            for _,send in entries do send (enum<WinEvent> event)
                        | _ -> ()
                    let last = if tid=0 then WinEvent.EVENT_OBJECT_LOCATIONCHANGE else WinEvent.EVENT_OBJECT_NAMECHANGE
                    let hook = os.setWinEventHook(WinEvent.EVENT_OBJECT_LOCATIONCHANGE,last,receive,pid,tid)
                    sources.Add(source,(hook,routes))
                    routes
            let previous = match routes.TryGetValue hwnd with true,entries -> entries | _ -> []
            routes.[hwnd] <- (token,deliver)::previous
        if dispatcher.CheckAccess then add() else dispatcher.Send add
        let remove() =
            let hook,routes = sources.[source]
            match routes.[hwnd] |> List.filter(fun (id,_) -> not (obj.ReferenceEquals(id,token))) with
            | [] -> routes.Remove hwnd |> ignore
            | remaining -> routes.[hwnd] <- remaining
            if routes.Count=0 then
                sources.Remove source |> ignore
                hook.Dispose()
        { new IDisposable with
            member _.Dispose() =
                if Interlocked.Exchange(&disposed,1)=0 then
                    if dispatcher.CheckAccess then remove() else dispatcher.Post remove }

type WindowGroup(enableSuperBar:bool, plugins:List2<IPlugin>, initialAppearance:TabAppearanceInfo, ?foregroundEvents:IEvent<IntPtr>, ?threadEvents:ThreadWindowEvents) as this =
    let Cell = CellScope(true)
    let inputOwnership = Collections.Generic.Dictionary<IntPtr,bool>()
    let _bb = Blackboard()
    let invoker = InvokerService.invoker
    let _os = OS()
    let mutable hasSavedTabLayout = false
    let mutable transparentModeChosen = false
    let mutable topmostChosen = false
    let mutable bordersEnabled = false
    let mutable globalBorder = GroupBorderStyle.Default
    let mutable borderOverride : GroupBorderStyle option = None
    let currentBorder() = defaultArg borderOverride globalBorder
    let borderEnabled() = (currentBorder()).enabledFor bordersEnabled
    let mutable editingBorder = false
    let mutable savedGroupColor : TabColorChoice option = None
    let mutable groupFrame : GroupFrame option = None
    let mutable parkedFrame : GroupFrame option = None
    let mutable keepWindowSizesChosen = false
    let mutable token = WindowGroupToken.fresh()
    let addedEvent = Event<_>()
    let movedEvent = Event<IntPtr*int>()
    let removedEvent = Event<_>()
    let exitedEvent = Event<_>()
    let exitPreparations = Collections.Generic.List<(unit -> unit) -> unit>()
    let mouseLLEvent = Event<Int32 * Pt * IntPtr>()
    let flashEvent = Event<_>()
    let keyboardLLEvent = Event<Int32 * KBDLLHOOKSTRUCT * bool>()
    let foregroundEvent = Event<_>()
    let cloakingChangedEvent = Event<unit>()
    let geometryChangedEvent = Event<unit>()
    let tabInfoChangedEvent = Event<IntPtr>()
    let previewReadyEvent = Event<IntPtr>()
    let placementSettledEvent = Event<unit>()
    /// A window of the group hidden or destroyed, before discovery takes it out of the group.
    let closingEvent = Event<IntPtr>()
    let madeByHandEvent = Event<unit>()
    let mutable isMadeByHand = false
    // Supplied by the caller: the main thread waits while this constructor runs.
    // Calling the settings service here would synchronously invoke that blocked thread.
    let mutable logicalAppearance = initialAppearance
    let mutable appearanceSnapshot = logicalAppearance.scaled

    let isDestroyed = Cell.create(false)
    let zorderCell = Cell.create(List2<IntPtr>())
    let prevTop = Cell.create(None)
    /// Bounds to restore windows to, their placement, and the visible frame the tabs sit on.
    let placement = Cell.create(None:Option<Rect * OSWindowPlacement * Rect>)
    let mutable initialScreen : string option = None
    let placementOwner = obj()
    let mutable groupLayout : GroupLayout = GroupLayout.Single
    // Only the visible (or most recently parked) split drives native placement.
    let mutable otherSplits : SplitLayout list = []
    let allLayouts() =
        match groupLayout with
        | GroupLayout.Single -> []
        | layout -> layout :: List.map Parked otherSplits
    let findLayout hwnd =
        allLayouts() |> List.tryFind(fun layout ->
            SplitView.layoutOf layout |> Option.exists(SplitView.contains hwnd))
        |> Option.defaultValue GroupLayout.Single
    let activation hwnd =
        match findLayout hwnd with
        | Parked s -> SplitView.onActivated hwnd (Parked s)
        | _ -> SplitView.onActivated hwnd groupLayout
    let promote next =
        match next,otherSplits with
        | GroupLayout.Single,head::tail ->
            otherSplits <- tail
            Parked head
        | _ -> next
    /// The frame before the split filled the work area, for the toggle back.
    let mutable splitRestore : Rect option = None
    /// The split came from what the windows remembered before a restart: their places are left
    /// as they are for a while, so a window still to arrive finds the layout it was saved with.
    let mutable splitFromProps = false
    let splitRestoreClock = Stopwatch()
    /// A pane window moved or sized natively: the window, its frame and the group's at the start.
    let mutable splitMove : (IntPtr * Rect * Rect * SplitTree) option = None
    let mutable splitPending = false
    let mutable splitDeadline = 0L
    /// Collapsing to one window: the top window's bounds are not the frame until placement ends.
    let mutable splitMerging = false
    let splitSettleTimer = new System.Windows.Forms.Timer(Interval=100)
    /// Each tab's last picture that showed it, for when it is behind and its app no longer paints.
    let captures = new TabCaptures()
    let printWindow hwnd () =
        try StartupTrace.measure "preview.print" (fun () -> Img(Win32Helper.PrintWindow(hwnd)))
        with _ -> Img(Sz(1, 1))
    /// The tab in front, readable off the group's thread, as a tab's picture is printed.
    let mutable frontWindow = IntPtr.Zero
    let mutable frontCount = 0
    /// A tab that comes to the front is pictured once it has painted, for when it is behind again.
    let captureTimer = new System.Windows.Forms.Timer(Interval=500)
    /// Told of every change in the order of top-level windows, while split or while the strip is
    /// owned by nothing: a window raised over the tabs gives the group no other notice.
    let mutable reorderHook : IDisposable option = None
    /// The process whose windows' bars the tabs make way for, and its hooks.
    let mutable appBarHooks : (int * IDisposable list) option = None
    /// Where each bar the group's windows have shown was last seen, and the window in front they
    /// were last looked for over.
    let mutable appBarsSeen : Map<IntPtr,Rect> = Map.empty
    let mutable appBarsOwner = IntPtr.Zero
    /// Looks, while split, for a pane raised over the tabs; once for a burst of order changes,
    /// a split's own transitions making many.
    let mutable splitGuardSoon : CoalescedAction option = None
    /// When the strip owned by nothing was last put back over its window, on transitionClock.
    let mutable lastStripLift = Int64.MinValue/2L
    let mutable stripLiftSoon : CoalescedAction option = None
    /// One divider per split and one window per empty pane, by their place in the layout.
    let mutable splitDividers : Map<PanePath,SplitDivider * IntPtr> = Map.empty
    let mutable emptySplitPanes : Map<PanePath,EmptySplitPane * IntPtr> = Map.empty
    /// The least size of each pane's window, read once per command: asking a window is a call
    /// into its process.
    let mutable paneLeastCache : Map<IntPtr,Sz> = Map.empty
    /// The images moving the windows of a split just started, until they are in place.
    let mutable splitTransition : SplitTransition option = None
    /// Windows already in the split before it changed: placed once the images have moved, so
    /// their image shrinks smoothly from what they showed rather than jumping to their new size.
    let mutable transitionHold : IntPtr list = []
    /// Places the held windows once the images have moved.
    let transitionRelease = new System.Windows.Forms.Timer(Interval=SplitTransition.DurationMs)
    /// While a tab is dragged, the layout changes at once: the panes a dragged tab had parked
    /// came back with a transition, started on the thread the drag runs on, and the drag paused.
    let mutable dragPause = false
    /// Whether the images moving now lead into a split; out of one, they stay until the windows
    /// are placed.
    let mutable transitionIntoSplit = false
    /// A tab click put the cover up before activating its window; the layout change that
    /// follows needs no second one.
    let mutable coverAhead = false
    /// How many covers have been shown: a cover with no steps can come and go within a few
    /// milliseconds, too quick for a test to see it on screen.
    let mutable coversShown = 0
    /// The empty panes' handles, read by the desktop thread to recognize a native drop on one.
    let mutable emptyPaneHandles : IntPtr list = []
    /// The root split's divider, which the panes go just below.
    let mutable dividerHandle = IntPtr.Zero
    /// Behind every pane, over the tabs behind them; read by the placement workers as what those go below.
    let mutable splitBackdrop : SplitBackdrop option = None
    let mutable backdropHandle = IntPtr.Zero
    /// What the chrome's thread was last told to show, for this thread to act on.
    let mutable emptyPaneShown = false
    let mutable dividerShown = false
    /// The divider's and empty pane's own thread, made with the first split.
    let mutable chromeInvoker : Invoker option = None
    /// A new empty pane is opening out over the window, which takes its half once it has.
    let mutable emptyReveal = false
    /// The window the tabs behind were last placed under.
    let mutable splitHost = IntPtr.Zero
    let revealMs = 230
    /// An empty pane's edges being dragged: its path, its bounds, the group's frame and the tree at the start.
    let mutable emptyPaneResize : (PanePath * Rect * Rect * SplitTree) option = None
    /// The latest size of that drag, waiting for the next turn.
    let mutable pendingPaneBounds : Rect option = None
    /// A pane, the empty pane or the divider is being dragged: only the panes follow, live.
    let mutable liveResize = false
    let layoutChangedEvent = Event<unit>()
    let pickRequestedEvent = Event<SplitAxis * Side>()
    let commandRequestedEvent = Event<GroupCommand>()
    /// An empty pane's window gone (first) or made (second): a drop surface of its own, owned by nothing.
    let emptyPaneChangedEvent = Event<IntPtr * IntPtr>()
    let windowsCell = Cell.create(Set2())
    let _ts = ref None 
    let inMoveSize = Cell.create(false)
    /// Where the window in front is while the system moves it: its tabs follow it there, and
    /// nothing else of the group moves until the move ends.
    let moveFrameCell : Cell<Rect option> = Cell.create(None)
    /// The window's size as its move went on, to tell a move from a resize; none until known
    /// for a window that was maximized, which the system restores as the move begins.
    let mutable moveSize : Sz option = None
    let mutable captionMoving = false
    let mutable fullWidthTop = false
    let mutable nativeCaption : (IntPtr * Rect * Rect * IDisposable) option = None
    let stopNativeCaption() =
        let old = nativeCaption
        nativeCaption <- None
        old |> Option.iter(fun (_,_,_,hook) -> hook.Dispose())
    let sinceMove = Stopwatch()
    let foregroundCell = Cell.create(_os.foreground.hwnd)
    /// A tab carried into the strip and not let go yet: its window stays out of sight, last in the
    /// group's order, until the drop. Placed at once as the tab in front, the window it brought
    /// raised the group over the windows the drag only passed.
    let mutable heldByDrag : IntPtr option = None
    let dragReleasedEvent = Event<IntPtr>()
    let mutable lastActiveTab : IntPtr option = None
    /// The tab that was in front before `lastActiveTab`, for the command that goes back to it.
    let mutable previousActiveTab : IntPtr option = None
    /// A closing tab and the successor already selected for it before discovery removed it.
    let mutable followedClose : (IntPtr * IntPtr) option = None
    /// When each tab was last hidden (`TabNavigation.closeSettling`), and whether its successor may
    /// then take the foreground by force, kept until the tab leaves the group: the foreground has
    /// usually moved on by the time the successor is selected.
    let hiddenAt = Collections.Generic.Dictionary<IntPtr,int64 * bool>()
    /// A closed tab let go while its hidden window still existed, as discovery lets a hidden tab
    /// go, with the tab chosen to follow it and whether that may take the foreground by force.
    let mutable settlingSuccessor : (IntPtr * IntPtr * bool) option = None
    /// Looks again, a frame at a time, whether a closed tab's hidden window has gone or been kept
    /// past the grace; the group hears nothing of a window it has let go.
    let hiddenCloseTimer = new System.Windows.Forms.Timer(Interval=16)
    let nativeZorderTimer = new System.Windows.Forms.Timer(Interval=250)
    /// The active tab that joined the group in the foreground, and the tab active before it.
    let mutable opener : (IntPtr * IntPtr) option = None
    /// The last switch between tabs not made by WindowTabs: from, to and when, with the opener before it.
    let mutable leftTab : (IntPtr * IntPtr * int64) option = None
    let mutable leftOpener : (IntPtr * IntPtr) option = None
    /// The last tab the foreground left for a window outside the group, and when.
    let mutable leftGroup : (IntPtr * int64) option = None
    /// That tab, when it was already closing as the foreground left it: Windows moved the foreground, not the user.
    let mutable leftGroupClosing : IntPtr option = None
    let isMinimized hwnd = this.os.windowFromHwnd(hwnd).isMinimized
    let isOpen hwnd = WinUserApi.IsWindow(hwnd) && WinUserApi.IsWindowVisible(hwnd)
    let hookCleanup = Cell.create(Map2<IntPtr, IDisposable>())
    let shellHookWindow = Cell.create(None)
    let mutable pendingRedraw : IntPtr option = None
    let winEventHandler = Cell.create(None)
    let mutable themeSubscription : IDisposable option = None
    let mutable placementCompletion : IDisposable option = None
    /// Each tab's colour as chosen, turned into a colour for the current theme when drawn.
    let mutable tabColors : Map<IntPtr,TabColorChoice> = Map.empty
    /// Resolve the app once per membership or rule edit, never on a stream of name changes.
    let mutable titleMatchers : Map<IntPtr,string -> TabColorChoice option> = Map.empty
    let mutable titleColors : Map<IntPtr,TabColorChoice> = Map.empty
    let mutable pendingTitles : Set<IntPtr> = Set.empty
    let isDraggingCell = Cell.create(false)
    let isDraggingExport = Cell.export <| fun() -> isDraggingCell.value
    let zorderExport = Cell.export <| fun() -> zorderCell.value
    // Joining or leaving a tab can change the outline without changing the bounds.
    let groupedExport = Cell.export <| fun() -> windowsCell.value.count > 1
    let isVisibleCell = Cell.create(false)
    let locationGate = obj()
    let pendingLocations = Collections.Generic.HashSet<IntPtr>()
    let pendingOrderThreads = Collections.Generic.HashSet<int>()
    let mutable nativePlacementVersion = 0
    let mutable nativeZorderVersion = 0
    let pendingMinimizeStates = Collections.Generic.Dictionary<IntPtr,bool * int64>()
    let requestedMinimizeStates = Collections.Generic.Dictionary<IntPtr,bool>()
    let minimizeStateTimer = new System.Windows.Forms.Timer(Interval=16)
    // Several restores can finish before the first delayed order check runs.
    let restoreOrderTimers = ResizeArray<System.Windows.Forms.Timer>()
    let mutable reconcileMinimizeState = false
    let mutable restoringMinimizeState = false
    let mutable externalRestorePending = false
    // Activation must follow a focus restore. Activating an iconic member would queue another
    // restore which could arrive after the next focus selection has minimized the group again.
    let mutable pendingFocusTab : (IntPtr * bool) option = None
    let mutable lastExternalRestoredAt : int64 option = None
    let mutable lastRestoreStartedAt : int64 option = None
    let mutable reconcilePlacementState = false
    /// The tab the group was last minimized from, which comes back first.
    let mutable minimizedFrom : IntPtr option = None
    let transitionClock = Stopwatch.StartNew()
    let templateAttention = TemplateAttention()
    /// EXPERIMENTAL (ScaleChangeRefresh): tabs to refresh as they come in front, and the time until
    /// which a refreshed tab's own minimize and maximize are not the group's to follow.
    let staleFrames = Collections.Generic.HashSet<IntPtr>()
    let refreshing = Collections.Generic.Dictionary<IntPtr,int64>()
    let tabIconCache = new TabIconCache()
    let iconCache = new WindowIconCache(invoker :> IDispatcher,fun hwnd ->
        Cell.beginUpdate()
        try
            if not isDestroyed.value && this.windows.contains(hwnd) then this.setTabInfo(hwnd)
        finally Cell.endUpdate())

    /// The window in front is being moved by its title bar, its tabs on it.
    let isMovingExport = Cell.export <| fun() -> moveFrameCell.value.IsSome

    // Taskbar pictures depend on settled geometry. Only the strip follows each drag step.
    let previewBoundsExport = Cell.export <| fun() ->
        if isVisibleCell.value then placement.value |> Option.map(fun (_,_,visible) -> visible) else None

    let isMaximizedExport = Cell.export <| fun() ->
        zorderCell.value.tryHead.exists(fun hwnd -> this.os.windowFromHwnd(hwnd).isMaximized)
 
    let boundsExport = Cell.export <| fun() ->
        match moveFrameCell.value with
        | Some frame when isVisibleCell.value -> Some frame
        | _ ->
            placement.value.bind <| fun(_,_,visible) ->
                if isVisibleCell.value then Some(visible) else None

    let isForegroundExport = Cell.export <| fun() ->
        zorderCell.value.any((=) foregroundCell.value)

    member this.isSuperBarEnabled = enableSuperBar
    /// A tab was dragged into it, or it was made by dragging a tab out: only such groups are
    /// remembered after their windows close, as rules and auto grouping remake the others.
    member val restoringAfterRestart = false with get,set
    member val restoredOrder : Map<IntPtr,int> = Map.empty with get,set
    member val restoredActive : IntPtr option = None with get,set

    member this.isManual
        with get() = isMadeByHand
        and set value =
            if value<>isMadeByHand then
                // Publish before posting: the group STA may run the callback immediately.
                isMadeByHand <- value
                invoker.asyncInvoke(fun () -> for hwnd in this.windows.items.list do WindowGroupToken.saveMadeByHand hwnd isMadeByHand)
                if value then madeByHandEvent.Trigger()
    /// A deliberate drop protects the group even when every tab belongs to the same app.
    member this.joinedByHand() = this.isManual <- true
    /// The group became one made by hand, after the tabs that made it so had joined.
    member this.madeByHand = madeByHandEvent.Publish
    /// Saved on each window it holds; a group restored after a restart takes its windows' token.
    member this.groupToken
        with get() = System.Threading.Volatile.Read(&token)
        and set value = System.Threading.Volatile.Write(&token,value)

    /// Native owners can disappear during a transfer; the runtime claim remains authoritative.
    member _.ownsWindow hwnd = FollowerPlacement.queue.ownsWindow(placementOwner,hwnd)

    member private this.finishPlacementReconciliation() =
        if not isDestroyed.value then
            // WinEvents report the start of restoration, before ShowWindow and its
            // owned-popup visibility changes finish on the placement worker.
            if reconcileMinimizeState && FollowerPlacement.queue.isIdle(placementOwner) then
                reconcileMinimizeState <- false
                let wasRestoring = restoringMinimizeState
                restoringMinimizeState <- false
                let wasExternal = externalRestorePending
                externalRestorePending <- false
                let mutable allMinimized = false
                this.withUpdate(fun () ->
                    // Minimizing sends the tab in front to the bottom; once the whole group is
                    // minimized, it goes back in front, so restoring the group brings it back first.
                    let order =
                        match minimizedFrom with
                        | Some hwnd when this.windows.contains(hwnd) && zorderCell.value.all isMinimized ->
                            if not (ShowDesktopCoordinator.isBulkMinimizing()) then
                                // Windows gives the focus to the next window, often another tab, and a
                                // click on the taskbar button would then restore that tab instead.
                                let focused = WinUserApi.GetForegroundWindow()
                                if focused<>hwnd && this.windows.contains(focused) then
                                    this.os.windowFromHwnd(hwnd).setForeground(true)
                            zorderCell.value.where((<>) hwnd).prepend hwnd
                        | _ -> zorderCell.value
                    minimizedFrom <- None
                    let order = order.where(fun hwnd -> this.windows.contains(hwnd) && WinUserApi.IsWindow(hwnd))
                    allMinimized <- order.all isMinimized
                    if not (allMinimized && ShowDesktopCoordinator.isBulkMinimizing()) then
                        this.os.setZorder(order)
                    this.setZorder(order)
                    if not allMinimized then
                        if not wasRestoring then this.saveZorder()
                        if wasExternal then
                            lastExternalRestoredAt <- Some transitionClock.ElapsedMilliseconds
                        if not this.isEmpty then this.reconcileTopWindowPlacement()
                    this.updateIsVisible()
                    this.foreground <- this.os.foreground.hwnd
                    if not allMinimized || wasRestoring then this.checkRestoredOrder(order))
                if this.isSplit && not allMinimized then this.applyLayout()
                if not allMinimized && not this.isEmpty then this.restoreTabStrip()
                let show = pendingFocusTab
                pendingFocusTab <- None
                if wasRestoring && not allMinimized then
                    show |> Option.iter(fun (hwnd,active) -> this.presentTab(hwnd,active))
                if this.isPlacementIdle then placementSettledEvent.Trigger()
            if reconcilePlacementState && FollowerPlacement.queue.isIdle(placementOwner) then
                if groupLayout=GroupLayout.Single && not this.isEmpty then
                    let wanted = zorderCell.value.where(fun hwnd -> this.windows.contains hwnd && WinUserApi.IsWindow hwnd && not(isMinimized hwnd))
                    let actual : List2<IntPtr> = this.inZorder(wanted)
                    // Followers can finish in any order just behind the same top window.
                    // Restore their order before the next activation reads it back.
                    if wanted.list.Length>1 && actual.list<>wanted.list then
                        this.os.setZorder(wanted)
                    wanted.iter(fun hwnd -> this.os.windowFromHwnd(hwnd).realignCompositionChild() |> ignore)
                reconcilePlacementState <- false
                splitMerging <- false
                // One window fills the group now: the images that covered the change can go.
                if not this.isSplit then this.settleTransition()
                this.withUpdate(fun () -> this.updateIsVisible())
                this.restoreTabStrip()
                this.checkNativeZorder()
                placementSettledEvent.Trigger()
            if splitPending && FollowerPlacement.queue.isIdle(placementOwner) then this.checkSplitSettled()
            if pendingMinimizeStates.Count=0 then minimizeStateTimer.Stop()

    member private this.restoreOrderIfIdle(order:List2<IntPtr>) =
        // A newer placement owns the stacking order until its completion has been handled.
        if not isDestroyed.value && not this.isSplit && this.isPlacementIdle then
            let wanted = order.where(fun hwnd -> this.windows.contains hwnd && WinUserApi.IsWindow hwnd && not(isMinimized hwnd))
            let actual : List2<IntPtr> = this.inZorder(wanted)
            if wanted.list.Length>1 && wanted.tryHead=zorderCell.value.tryHead && actual.list<>wanted.list then
                this.os.setZorder(wanted)
                placementSettledEvent.Trigger()
            if not wanted.isEmpty then
                this.updateIsVisible()
                if isVisibleCell.value then this.restoreTabStrip()

    /// A tab can finish restoring after the order was put back, and Windows raises it as it does,
    /// over another tab behind. Once that has had the time, the order is put back again, unless
    /// another tab has come to the front meanwhile.
    member private this.checkRestoredOrder(order:List2<IntPtr>) =
        let timer = new System.Windows.Forms.Timer(Interval=250)
        timer.Tick.Add(fun _ ->
            timer.Stop()
            timer.Dispose()
            try this.restoreOrderIfIdle(order)
            finally restoreOrderTimers.Remove(timer) |> ignore)
        timer.Start()
        restoreOrderTimers.Add(timer)

    /// Native snap events arrive for every follower. Wait for them to go quiet before fixing
    /// their transient Z-order, so a subsequent arrow-key snap is never interrupted.
    member private this.checkNativeZorder() =
        nativeZorderVersion <- Volatile.Read(&nativePlacementVersion)
        nativeZorderTimer.Stop()
        nativeZorderTimer.Start()

    member this.init(ts:TabStrip) =
        _ts := Some(ts)
        splitSettleTimer.Tick.Add(fun _ -> this.checkSplitSettled())
        captureTimer.Tick.Add(fun _ -> this.captureFront())
        nativeZorderTimer.Tick.Add(fun _ ->
            nativeZorderTimer.Stop()
            if nativeZorderVersion=Volatile.Read(&nativePlacementVersion) && FollowerPlacement.queue.isIdle(placementOwner) && not reconcilePlacementState then
                if groupLayout=GroupLayout.Single then
                    let focused = this.os.foreground.hwnd
                    if this.windows.contains(focused) && not(isMinimized focused) then
                        let order = zorderCell.value.where((<>) focused).prepend focused
                        this.setZorder(order)
                        this.os.setZorder(order)
                for hwnd in this.windows.items.list do
                    if not(isMinimized hwnd) then
                        this.os.windowFromHwnd(hwnd).realignCompositionChild() |> ignore
                if enableSuperBar && not inMoveSize.value && not this.isEmpty then
                    this.prepareMinimizeAnchor this.topWindow)
        hiddenCloseTimer.Tick.Add(fun _ ->
            hiddenCloseTimer.Stop()
            if not isDestroyed.value then this.withUpdate(fun () -> this.settleClosedTab()))
        splitGuardSoon <- Some(new CoalescedAction(30,fun () -> this.guardSplitStrip()))
        stripLiftSoon <- Some(new CoalescedAction(30,fun () -> if not isDestroyed.value then this.guardUnownedStrip()))
        transitionRelease.Tick.Add(fun _ ->
            transitionRelease.Stop()
            if not transitionHold.IsEmpty then
                transitionHold <- []
                if this.isSplit && not isDestroyed.value then this.withUpdate(fun () -> this.applyLayout()))
        placementCompletion <- Some(FollowerPlacement.queue.Idle.Subscribe(fun owner ->
            if obj.ReferenceEquals(owner,placementOwner) then
                invoker.asyncInvoke(fun () -> this.finishPlacementReconciliation())))
        minimizeStateTimer.Tick.Add(fun _ ->
            let now = transitionClock.ElapsedMilliseconds
            for hwnd,(minimized,deadline) in pendingMinimizeStates |> Seq.map(fun pair -> pair.Key,pair.Value) |> Seq.toList do
                if this.windows.contains(hwnd).not || not(WinUserApi.IsWindow(hwnd)) || now>=deadline then pendingMinimizeStates.Remove(hwnd) |> ignore
                elif this.os.windowFromHwnd(hwnd).isMinimized=minimized then
                    pendingMinimizeStates.Remove(hwnd) |> ignore
                    this.main(hwnd,if minimized then WinEvent.EVENT_SYSTEM_MINIMIZESTART else WinEvent.EVENT_SYSTEM_MINIMIZEEND)
            this.finishPlacementReconciliation())

        let foreground hwnd = this.main(hwnd, WinEvent.EVENT_SYSTEM_FOREGROUND)
        winEventHandler.set(Some(
            match foregroundEvents with
            | Some events -> events.Subscribe foreground
            | None -> _os.setSingleWinEvent WinEvent.EVENT_SYSTEM_FOREGROUND foreground))
            
        shellHookWindow.set(Some(_os.registerShellHooks this.shellEvents))
        
            
        isMaximizedExport.init()
        isMovingExport.init()
        isDraggingExport.init()
        zorderExport.init()
        boundsExport.init()
        groupedExport.init()
        let refreshFrame() = this.updateGroupFrame()
        groupedExport.changed.Add refreshFrame
        boundsExport.changed.Add refreshFrame
        isMaximizedExport.changed.Add refreshFrame
        previewBoundsExport.init()
        isForegroundExport.init()
        isForegroundExport.changed.Add(fun () -> if borderEnabled() then refreshFrame())
        zorderExport.changed.Add(fun () -> if borderEnabled() && (currentBorder()).radius<0 then refreshFrame())
        let styleSubscription = Services.settings.notifyValue "groupBorderStyle" (fun value ->
            this.invokeAsync(fun () ->
                if not isDestroyed.value then
                    globalBorder <- unbox value
                    if borderOverride.IsNone then this.updateGroupFrame()))
        exitedEvent.Publish.Add(fun _ -> styleSubscription.Dispose())
        globalBorder <- Services.settings.getValue "groupBorderStyle" :?> GroupBorderStyle
        this.ts.outlineChanged.Add refreshFrame
        this.ts.captionLayers <- fun () ->
            not this.isSplit, (groupFrame |> Option.bind(fun frame -> if frame.Visible then Some frame.Handle else None))
        this.ts.captionMove.Add(fun step ->
            if not isDestroyed.value then
                this.withUpdate(fun () ->
                    match step with
                    | Some(Tab hwnd,frame) when not this.isSplit && this.isTop(hwnd) && (captionMoving || not inMoveSize.value) ->
                        if not captionMoving then
                            captionMoving <- true
                            this.onEnterMoveSize(hwnd)
                        moveFrameCell.set(Some frame)
                    | None when captionMoving -> this.onExitMoveSize()
                    | _ -> ()))

        themeSubscription <- Some(ThemeService.changed.Subscribe(fun () ->
            this.invokeAsync <| fun() ->
                if not isDestroyed.value then
                    logicalAppearance <- ThemeService.currentAppearance()
                    this.applyTabColors()
                    let next = logicalAppearance.scaled
                    let geometryChanged = TabGeometry.fromAppearance next <> TabGeometry.fromAppearance appearanceSnapshot
                    if next <> appearanceSnapshot then
                        appearanceSnapshot <- next
                        this.ts.setTabAppearance(next)
                        this.updateSplitChrome()
                        if geometryChanged then geometryChangedEvent.Trigger()
                    groupFrame |> Option.iter(fun frame -> frame.refreshTheme(); this.updateGroupFrame())))
        // The wallpaper or a theme edit can arrive between the initial
        // snapshot and strip setup. Subscribe before taking the first frame.
        logicalAppearance <- ThemeService.currentAppearance()
        appearanceSnapshot <- logicalAppearance.scaled
        this.ts.setTabAppearance(appearanceSnapshot)
        let borderSubscription = Services.settings.notifyValue "showGroupBorders" (fun value ->
            this.invokeAsync(fun () ->
                if not isDestroyed.value then
                    bordersEnabled <- unbox value
                    if bordersEnabled then this.refreshTabColors()
                    this.updateGroupFrame()))
        exitedEvent.Publish.Add(fun _ -> borderSubscription.Dispose())
        bordersEnabled <- Services.settings.getValue "showGroupBorders" :?> bool
        let offScreenSubscription = Services.settings.notifyValue "keepInactiveOffScreen" (fun value ->
            this.invokeAsync(fun () ->
                if not isDestroyed.value then this.transparentMode <- unbox value))
        exitedEvent.Publish.Add(fun _ -> offScreenSubscription.Dispose())
        transparentModeChosen <- Services.settings.getValue "keepInactiveOffScreen" :?> bool
        let appColorsSubscription = Services.settings.notifyValue "appTabColors" (fun _ ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.refreshTabColors()))
        exitedEvent.Publish.Add(fun _ -> appColorsSubscription.Dispose())
        let colorModeSubscription = Services.settings.notifyValue "tabColorMode" (fun _ ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.refreshTabColors()))
        exitedEvent.Publish.Add(fun _ -> colorModeSubscription.Dispose())
        // A group given a colour, or its colour taken away, recolours its tabs: a group across
        // apps keeps it with its rule, one made by hand says so under "groupColors".
        for key in ["appGroupingTargets";"groupColors"] do
            let groupColorsSubscription = Services.settings.notifyValue key (fun _ ->
                this.invokeAsync(fun() -> if not isDestroyed.value then this.refreshTabColors()))
            exitedEvent.Publish.Add(fun _ -> groupColorsSubscription.Dispose())
        let titleSubscription = Services.settings.notifyValue "tabTitleColors" (fun value ->
            this.invokeAsync(fun () ->
                if not isDestroyed.value then
                    titleMatchers <- Map.empty
                    this.windows.items.iter (this.watchTitleColor (unbox value))
                    this.refreshTabColors()))
        exitedEvent.Publish.Add(fun _ -> titleSubscription.Dispose())
        let colorStyleSubscription = Services.settings.notifyValue "tabColorStyle" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.colorStyle <- unbox value))
        exitedEvent.Publish.Add(fun _ -> colorStyleSubscription.Dispose())
        let textBoldSubscription = Services.settings.notifyValue "tabTextWeight" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.textWeight <- unbox value))
        exitedEvent.Publish.Add(fun _ -> textBoldSubscription.Dispose())
        let addButtonSubscription = Services.settings.notifyValue "tabAddButton" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.addButtonMode <- unbox value))
        exitedEvent.Publish.Add(fun _ -> addButtonSubscription.Dispose())
        let activeIndicatorSubscription = Services.settings.notifyValue "activeTabIndicator" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.activeIndicator <- unbox value))
        exitedEvent.Publish.Add(fun _ -> activeIndicatorSubscription.Dispose())
        let closeButtonSubscription = Services.settings.notifyValue "tabCloseButton" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.closeButton <- unbox value))
        exitedEvent.Publish.Add(fun _ -> closeButtonSubscription.Dispose())
        let opacitySubscription = Services.settings.notifyValue "tabOpacity" (fun value ->
            this.invokeAsync(fun() -> if not isDestroyed.value then this.ts.opacity <- unbox value))
        exitedEvent.Publish.Add(fun _ -> opacitySubscription.Dispose())

        Cell.listen <| fun() ->
            this.ts.zorder <- zorderCell.value.map(Tab)
            // A new tab in front, or a tab joining: the one alone till then was never pictured, and
            // went behind the newcomer printing blank.
            let front = zorderCell.value.tryHead |> Option.defaultValue IntPtr.Zero
            let count = this.windows.count
            if front<>frontWindow || count<>frontCount then
                frontWindow <- front
                frontCount <- count
                captureTimer.Stop()
                // Alone, the tab is never behind another to be pictured for.
                if count>1 then captureTimer.Start()
            
        Cell.listen <| fun() ->
            this.ts.foreground <- this.foregroundTab
        
        Cell.listen <| fun() ->
            //this is important, we dont' want to leave the parent set to the previous hwnd
            //which was removed, this can cause issues when that window gets added to another
            //group on another thread during drag / drop
            this.setTsParent(if this.isEmpty.not then zorderCell.value.head else IntPtr.Zero)

        Cell.listen <| fun() ->
            this.updateStripVisibility()

        this.ts.layoutChanged.Add(this.saveTabLayout)
        this.ts.stackChoiceChanged.Add(fun (Tab hwnd,choice,style) ->
            if this.windows.contains hwnd && WindowGroupToken.read hwnd=Some this.groupToken then
                WindowTabStack.save hwnd choice style)
        Services.registerLocal(this)

        plugins.iter <| fun p -> p.init()

    member this.foreground
        with get() = foregroundCell.value
        // The command palette in front over the group leaves it the group in front, whichever
        // event read the foreground then.
        and set(value) = if not (ForegroundOverlays.contains value) then this.takeForeground value

    member private this.takeForeground(value) =
            let value = TabNavigation.currentForeground this.lorder.list value this.os.foreground.hwnd
            if this.windows.contains(value) && heldByDrag<>Some value && not(isMinimized value) && not reconcileMinimizeState then this.onActivated(value)
            let active = TabNavigation.rememberActive this.lorder.list isOpen lastActiveTab value
            // Minimizing the active tab activates another tab that the group minimizes next.
            let active =
                match lastActiveTab,active with
                | Some left,Some next when left<>next && isMinimized left && this.isMinimizing next -> lastActiveTab
                | _ -> active
            match lastActiveTab,active with
            | Some left,Some next when left<>next ->
                leftTab <- Some(left,next,transitionClock.ElapsedMilliseconds)
                leftOpener <- opener
                previousActiveTab <- Some left
            // No tab taken as active yet: the one on top was the one left.
            | None,Some next ->
                (match zorderCell.value.tryHead with Some top when top<>next -> previousActiveTab <- Some top | _ -> ())
            | _ -> ()
            lastActiveTab <- active
            let prev = foregroundCell.value
            if prev <> value then
                if List.contains prev this.lorder.list && not(List.contains value this.lorder.list) then
                    leftGroup <- Some(prev,transitionClock.ElapsedMilliseconds)
                    leftGroupClosing <- if isOpen prev then None else Some prev
                opener <- TabNavigation.keepOpener this.lorder.list isOpen opener value
                foregroundCell.set(value)
                foregroundEvent.Trigger()

    member this.foregroundTab =
        if this.windows.contains(this.foreground) then
            Some(Tab(this.foreground))
        else
            None

    member this.postMouseLL(msg, pt, data) = mouseLLEvent.Trigger(msg, pt, data)
    member this.postKeyboardLL(key, data, controlPressed) = keyboardLLEvent.Trigger(key, data, controlPressed)
    member this.mouseLL = mouseLLEvent.Publish
    member this.keyboardLL = keyboardLLEvent.Publish
    member this.bb = _bb
    member this.ts : TabStrip = _ts.Value.Value
    
    member this.isPointInTs (pt:Pt) =
        let hwnd = Win32Helper.GetTopLevelWindowFromPoint(pt.Point)
        this.ts.hwnd = hwnd

    member this.isPointInGroup (pt:Pt) =
        let hwnd = Win32Helper.GetTopLevelWindowFromPoint(pt.Point)
        this.ts.hwnd = hwnd || this.windows.contains(hwnd)
    
    member this.topWindow = zorderCell.value.head
    member _.frontHwnd = frontWindow
   

    member this.windows : Set2<IntPtr> = windowsCell.value

    
    // .scaled converts the stored logical pixels to physical ones. The stored
    // record stays logical because Settings writes it back to the settings file.
    member this.tabAppearance = appearanceSnapshot
    member this.geometryChanged = geometryChangedEvent.Publish

    member private this.withUpdate<'a> (f:unit -> 'a) : 'a =
        Cell.beginUpdate()
        try f()
        finally Cell.endUpdate()

    member this.invokeSync f =
        invoker.invoke (fun() -> this.withUpdate f)

    member this.invokeAsync f =
        invoker.asyncInvoke <| fun() -> this.withUpdate f

    member private this.updateIsVisible() =
        isVisibleCell.value <-
            this.isEmpty.not &&
            zorderCell.value.tryFind(isMinimized >> not).exists(fun hwnd -> not(WindowCloaking.IsCloaked hwnd)) &&
            // Moved by its title bar, the window keeps its tabs on it; a split hides them until
            // the move ends, as its panes follow the one moved.
            (inMoveSize.value.not || moveFrameCell.value.IsSome)
        this.updateSplitChrome()

    /// Check the real HWND even when a browser enters full screen without
    /// changing its maximized state or the group's work-area placement.
    member this.updateStripVisibility(?fullWidth:bool) =
        fullWidthTop <- defaultArg fullWidth fullWidthTop
        let visible = isVisibleCell.value
        let fullScreen =
            visible && fullWidthTop && not this.isSplit && not inMoveSize.value && not this.isEmpty &&
            (let window = this.os.windowFromHwnd(this.topWindow)
             FullScreenWindow.covers window.bounds (Screen.FromHandle(window.hwnd).Bounds) window.isMaximized)
        this.ts.visible <- visible && not fullScreen

    /// A snap or maximize can hide the owned strip after its desired visibility stayed true.
    /// Ask the strip to reconcile its native HWND and put it back over the selected window.
    member private this.restoreTabStrip() =
        this.updateStripVisibility()
        if isVisibleCell.value && not this.isEmpty then this.setTsParent(this.topWindow)

    member private this.updatePlacements() = this.applyLayout()

    member private this.adjustChildWindows = fun() ->
        this.updatePlacements()

    member private this.hasFixedWindow =
        this.windows.items.any(fun hwnd -> IndependentWindowParking.fixedSize(this.os.windowFromHwnd hwnd))

    /// Windows with their own frames can stick out behind the active tab.
    /// Park them without changing the user's choice for shared frames.
    member private this.parkInactive =
        groupLayout=GroupLayout.Single && this.windows.count>1 &&
        (keepWindowSizesChosen || transparentModeChosen || this.hasFixedWindow)

    member private this.keepSizes = groupLayout=GroupLayout.Single && (keepWindowSizesChosen || this.hasFixedWindow)

    /// A hidden follower takes the shared frame when revealed. Maximizing it while parked
    /// would bring it back onto a monitor behind the translucent window.
    member private this.revealWindow previous hwnd =
        if IndependentWindowParking.parked hwnd then
            if this.parkInactive && this.os.windowFromHwnd(hwnd).isMaximized then
                previous |> Option.iter(fun old ->
                    let outgoing = this.os.windowFromHwnd old
                    if old<>hwnd && this.windows.contains old && outgoing.isMaximized && not (IndependentWindowParking.parked old) then
                        IndependentWindowParking.park outgoing outgoing.bounds.location)
            IndependentWindowParking.restore hwnd
            if transparentModeChosen && not this.keepSizes && this.windows.contains hwnd then
                placement.value |> Option.iter(fun (bounds,wp,visible) ->
                    let request = FollowerPlacement.alignFrameRequest hwnd bounds visible wp None
                    FollowerPlacement.queue.submit(placementOwner,hwnd,request)
                    reconcilePlacementState <- true)
        elif this.windows.contains hwnd then IndependentWindowParking.recoverUnmarked (this.os.windowFromHwnd hwnd)

    member private this.hideChildWindows() =
        if not this.parkInactive && not this.keepSizes then
            zorderCell.value.tail.iter(fun hwnd -> FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.hideRequest hwnd))

    member private this.inZorder(windows:List2<IntPtr>) =
        // Most groups have just one window. Only rank members of this group.
        match windows.list with
        | [] | [_] -> windows
        | _ ->
            let ranks = Collections.Generic.Dictionary<IntPtr,int>()
            windows.iter(fun hwnd -> ranks.[hwnd] <- 9999)
            Win32Helper.GetWindowsInZOrder() |> Array.iteri(fun i hwnd ->
                if ranks.ContainsKey hwnd then ranks.[hwnd] <- i)
            windows.sortBy(fun hwnd -> ranks.[hwnd])

    member private this.setZorder(newZorder:List2<_>) =
        // In a split the pane in focus leads: its tab shows as the one in front and the strip
        // belongs to it. Read from the stacking alone, a background tab or the other pane could
        // lead, and the focused app then covered the tabs as it raised itself.
        let newZorder =
            match groupLayout with
            | Split s -> match this.paneFront s with Some front -> newZorder.where((<>) front).prepend front | None -> newZorder
            | _ -> newZorder
        let newZorder =
            match heldByDrag with
            | Some held when newZorder.contains((=) held) -> newZorder.where((<>) held).append held
            | _ -> newZorder
        if zorderCell.value.list <> newZorder.list then
            if not this.isSplit && newZorder.tryHead<>zorderCell.value.tryHead then
                // A tab can be selected before the old top's native maximize/restore event arrives.
                // Capture that change while it is still the source, not from the unfinished follower.
                if groupLayout=GroupLayout.Single && not this.keepSizes then
                    zorderCell.value.tryHead |> Option.iter(fun old ->
                        let window = this.os.windowFromHwnd old
                        let aligning = FollowerPlacement.queue.isWindowBusyWith(placementOwner,old,fun (_,request) ->
                            match request with AlignWindow _ -> true | _ -> false)
                        if not aligning && not window.isMinimized &&
                           (placement.value |> Option.exists(fun (_,wp,_) -> wp.showCmd<>window.placement.showCmd)) then
                            this.saveWindowPlacement old
                            this.adjustChildWindows())
                // In front now, the window no longer goes under another; a placement that leads
                // stays: the frame a tab takes as the split parks behind it was cancelled here,
                // whenever the worker had not started it yet, and the tab kept its pane's size.
                newZorder.tryHead.iter(fun hwnd ->
                    FollowerPlacement.queue.mapPending(placementOwner,hwnd,fun (identity,request) ->
                        match request with
                        | AlignWindow(bounds,wp,Some _,visible) -> Some(identity,AlignWindow(bounds,wp,None,visible))
                        | _ -> None)
                    FollowerPlacement.queue.cancel(placementOwner,hwnd,whenValue=(fun (_,request) ->
                        match request with
                        | SetMinimized _ | AlignWindow(_,_,None,_) -> false
                        | _ -> true)))
            newZorder.tryHead |> Option.iter (this.revealWindow zorderCell.value.tryHead)
            prevTop.set(zorderCell.value.tryHead)
            zorderCell.set(newZorder)
            if this.keepSizes && prevTop.value<>newZorder.tryHead then
                newZorder.tryHead |> Option.iter this.saveWindowPlacement
            if this.parkInactive && not newZorder.isEmpty then this.applyLayout()

    /// While the group minimizes or restores, Windows reorders its windows one by one; restored
    /// without activation, a tab owned by the taskbar window even rises above the one in front.
    /// The order is put back and saved once the transition ends.
    member private this.saveZorder() =
        // Restoring owned followers during a move can raise them above its source;
        // keep that source on top so its move-end event still restores the strip.
        let focused = this.os.foreground.hwnd
        let hasFocus = this.windows.contains(focused) && not(isMinimized focused)
        let preserveOrder =
            not zorderCell.value.isEmpty &&
            zorderCell.value.count=this.windows.count &&
            (ShowDesktopCoordinator.isBulkTransition() ||
             zorderCell.value.all isMinimized ||
             (not hasFocus && zorderCell.value.any isMinimized))
        if not reconcileMinimizeState && not inMoveSize.value && not preserveOrder then
            let selected = hasFocus && zorderCell.value.tryHead<>Some focused
            // Placement can raise a follower before its stacking correction. Only an
            // actual foreground change may select another tab while that work is pending.
            if not reconcilePlacementState || selected then
                let order = this.inZorder(this.windows.items)
                let preferFocus = reconcilePlacementState || (groupLayout=GroupLayout.Single && not(isMinimized focused))
                this.setZorder(if preferFocus then TabNavigation.focusedOrder order focused else order)

    member private this.setWindows(newWindows) =
        windowsCell.set(newWindows)
        // Tabs that join or leave during a transition change the order at once; the others keep theirs.
        if reconcileMinimizeState || reconcilePlacementState || inMoveSize.value then
            let kept = zorderCell.value.where(this.windows.contains)
            let joined = this.inZorder(this.windows.items.where(fun hwnd -> not (kept.contains((=) hwnd))))
            this.setZorder(List2(kept.list @ joined.list))
            this.saveZorder()
        else this.saveZorder()
        this.updateIsVisible()

    member private this.isEmpty : bool = this.windows.items.isEmpty

    member private this.bringToTop hwnd =
        this.setZorder(zorderCell.value.moveToEnd((=)hwnd))

    member this.isRenamed hwnd = Services.program.getWindowNameOverride(hwnd).IsSome

    /// The name the window itself gives the tab: its title, or the last part of a path in it.
    member this.windowName hwnd = WindowTitle.tabName(this.os.windowFromHwnd(hwnd).text)

    /// The tab's name as the user reads and edits it: their own, else the window's.
    member this.tabName hwnd = Services.program.getWindowNameOverride(hwnd).def(this.windowName hwnd)

    member private this.getTabInfo(hwnd) =
        let window = this.os.windowFromHwnd(hwnd)

        let small,big = StartupTrace.measure "group.icons" (fun () -> iconCache.get(hwnd))
        let placeholder (size:Sz) scale () =
            try
                let side = max 32 (min 256 (min size.width size.height / 3))
                let shellIcon =
                    try
                        if window.className="ApplicationFrameWindow" then AppIcons.GetAppIcon(AppIcons.GetHostedIconAppId(hwnd),side)
                        else
                            let path = window.pid.processPath
                            if AppIcons.HasOwnIcon(path) then AppIcons.GetFileIcon(path,side) else null
                    with _ -> null
                use large = if isNull shellIcon then (let _,icon = iconCache.get(hwnd) in icon.ToBitmap()) else shellIcon
                let img = Img(TabCaptures.renderSize size scale)
                try
                    use g = img.graphics
                    if scale<>1.0 then g.ScaleTransform(float32 scale,float32 scale)
                    use background = new SolidBrush(if ThemeService.currentIsDark() then Color.FromArgb(56,56,56) else Color.FromArgb(232,232,232))
                    g.FillRectangle(background, Rect(Pt(), size).Rectangle)
                    g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                    g.DrawImage(large, Rectangle((size.width-side)/2, (size.height-side)/2, side, side))
                    img
                with _ ->
                    img.bitmap.Dispose()
                    reraise()
            with _ -> Img(Sz(1, 1))
        let layout = findLayout hwnd
        let capture = captures.bind hwnd
        let preview scale notify =
            let minimized = window.isMinimized
            let size = if minimized then this.previewArea.size else window.bounds.size
            capture (TabCaptures.renderSize size scale).Size minimized (frontWindow=hwnd) (placeholder size scale) (printWindow hwnd) notify
        {
            text = this.tabName hwnd
            tagDots =
                match Services.tryGet<IWindowTags>() with
                | Some service when service.Dots ->
                    WindowTags.onWindow service.Snapshot hwnd |> List.truncate 3 |> List.map(fun tag -> tag.tintColor)
                | _ -> []
            isRenamed = this.isRenamed hwnd
            splitOwner = layout |> SplitView.paneOrder |> List.tryHead |> Option.defaultValue IntPtr.Zero
            splitTrail = SplitView.trail hwnd layout
            isPinned = PinnedTabs.contains hwnd
            iconSmall = tabIconCache.get(hwnd,Services.program.getTabIcon hwnd,small,Services.program.getTabIconLayout hwnd)
            iconBig = big
            // Called off the group's thread too: the tab in front is read from a field, not a cell.
            preview = fun() -> preview 1.0 None
            cachedPreview = fun (scale,ready) -> preview scale (Some ready)
        }
    
    member private this.tintTab dark hwnd =
        this.ts.setTabTint(Tab(hwnd), tabColors.TryFind hwnd |> Option.map(Theme.tabColor dark))

    member private this.tintsDark = Theme.darkBar logicalAppearance.tabNormalBgColor

    member private this.applyTabColors() =
        this.windows.items.iter(this.tintTab this.tintsDark)

    member private this.watchTitleColor rules hwnd =
        match rules with
        | [] -> ()
        | _ ->
            TitleColors.forApp rules (this.appPathOf hwnd |> Option.defaultValue "")
            |> Option.iter(fun lookup -> titleMatchers <- titleMatchers.Add(hwnd,lookup))

    member private this.titleColorOf hwnd =
        titleMatchers.TryFind hwnd |> Option.bind (TabTitleColors.tryMatch hwnd)

    member private this.noteTitleColor hwnd color =
        titleColors <- match color with Some value -> titleColors.Add(hwnd,value) | None -> titleColors.Remove hwnd

    /// Coalesce repeated notifications while resizing, including those for background tabs.
    member private this.followTitleColor hwnd =
        if titleMatchers.ContainsKey hwnd then
            if inMoveSize.value then pendingTitles <- pendingTitles.Add hwnd
            else
                let color = this.titleColorOf hwnd
                if color<>titleColors.TryFind hwnd then
                    this.noteTitleColor hwnd color
                    this.fetchTabColor hwnd
                    this.tintTab this.tintsDark hwnd

    member private this.flushTitleColors() =
        let pending = pendingTitles
        pendingTitles <- Set.empty
        for hwnd in pending do this.followTitleColor hwnd

    /// Asks the main thread, so only for a new tab or a changed colour; titles change far more often.
    member private this.fetchTabColor hwnd =
        let order = this.lorder.list
        let peers = if List.contains hwnd order then order else order @ [hwnd]
        tabColors <-
            match Services.program.getTabColor(hwnd,peers) with
            | Some color -> tabColors.Add(hwnd,color)
            | None -> tabColors.Remove hwnd

    member private this.refreshTabColor hwnd =
        this.noteTitleColor hwnd (this.titleColorOf hwnd)
        this.fetchTabColor hwnd
        this.tintTab this.tintsDark hwnd

    /// One call to the main thread for the whole group: a call per tab made adding each
    /// window to a large group at startup cost a round trip for every tab already in it.
    member private this.refreshTabColors() =
        let order = this.lorder.list
        let hwnds = this.windows.items.list
        let peers = order @ (hwnds |> List.filter(fun hwnd -> not(List.contains hwnd order)))
        titleColors <- titleMatchers |> Map.toList |> List.choose(fun (hwnd,lookup) ->
            TabTitleColors.tryMatch hwnd lookup |> Option.map(fun color -> hwnd,color)) |> Map.ofList
        let colors = Services.program.getTabColors(hwnds,peers)
        // Keep main-thread colour reads out of the move and resize path.
        let saved = if defaultArg (currentBorder()).visibility bordersEnabled && hwnds.Length>1 then Services.program.getGroupColor hwnds.Head else None
        if saved<>savedGroupColor then
            savedGroupColor <- saved
            this.updateGroupFrame()
        tabColors <- List.zip hwnds colors |> List.fold (fun known (hwnd,color) ->
            match color with
            | Some color -> known.Add(hwnd,color)
            | None -> known.Remove hwnd) tabColors
        this.applyTabColors()

    member this.tabColor hwnd = tabColors.TryFind hwnd

    member private this.setTabInfo(hwnd) =
        let isNew = not(this.ts.hasTabInfo(Tab(hwnd)))
        if isNew then this.refreshTabColor(hwnd)
        let info = this.getTabInfo(hwnd)
        let previous = this.ts.tabInfo(Tab(hwnd))
        if isNew || info.text <> previous.text || info.tagDots <> previous.tagDots || info.isRenamed <> previous.isRenamed || info.splitOwner <> previous.splitOwner || info.splitTrail <> previous.splitTrail || info.isPinned <> previous.isPinned ||
           not(obj.ReferenceEquals(info.iconSmall,previous.iconSmall)) ||
           not(obj.ReferenceEquals(info.iconBig,previous.iconBig)) then
            this.ts.setTabInfo(Tab(hwnd),info)
            // A new tab's first details come as it joins, and its added event follows: telling
            // listeners twice updated the taskbar twice for every window at startup.
            if not isNew then tabInfoChangedEvent.Trigger(hwnd)

    member private this.setTsOwner(owner:Window) =
        let strip = this.os.windowFromHwnd(this.ts.hwnd)
        let className = try owner.className with _ -> ""
        let shared = StripOwner.mayOwn className (this.canShareInput owner.hwnd)
        StartupTrace.measure "group.owner" (fun () ->
            strip.setOwner(if shared then owner else this.os.nullWindow))
        // Windows raises an owned strip with its window; one owned by nothing is watched instead.
        this.watchOrder()

    /// Chromium can raise itself under the strip but over its outline without a focus change.
    member private _.hasVisibleBorder =
        not topmostChosen && (groupFrame |> Option.exists(fun frame -> frame.Visible))

    member private this.needsOrderWatch =
        not isDestroyed.value && not this.isEmpty &&
        (this.isSplit || this.hasVisibleBorder || this.os.windowFromHwnd(this.ts.hwnd).parent.hwnd=IntPtr.Zero)

    /// Windows reports every change in the order of top-level windows on the desktop window: an
    /// app raising itself again a moment after it is activated, as Chromium browsers do, or a
    /// title bar click. Listened to only while it matters, in place of looking every so often.
    member private this.watchOrder() =
        if not this.needsOrderWatch then this.unwatchOrder()
        elif reorderHook.IsNone then
            reorderHook <- Some(this.os.setTopLevelOrderEvent(fun () -> this.onOrderChanged()))

    member private this.unwatchOrder() =
        reorderHook |> Option.iter(fun hook -> hook.Dispose())
        reorderHook <- None

    /// Bars the app shows over the window in front, such as a remote desktop's connection bar
    /// over its full-screen window. Small ones only: a dialog it owns is not a bar. A bar that
    /// hides keeps its place, whichever tab is in front: one that slid away and back under the
    /// pointer moved the tabs each time, and so did choosing another tab.
    member private this.refreshAppBars() =
        let owner = if this.isEmpty then IntPtr.Zero else this.topWindow
        let ownedByGroup bar = this.windows.contains(WinUserApi.GetWindow(bar,GetWindowConstants.GW_OWNER))
        let window,bars =
            if owner=IntPtr.Zero then None,[]
            else Some (this.os.windowFromHwnd owner).bounds,this.os.ownedBars owner
        appBarsSeen <- AppBars.update WinUserApi.IsWindow ownedByGroup window bars appBarsSeen
        this.ts.appBars <- appBarsSeen |> Map.toList |> List.map snd

    /// The app's windows coming, going and moving, watched in its own process only. The bars are
    /// looked for when the window in front changes; from then on its events say when to look again.
    member private this.watchAppBars(owner:IntPtr) =
        let pid = if owner=IntPtr.Zero then 0 else Win32Helper.GetWindowProcessId(owner)
        if appBarHooks |> Option.map fst <> Some pid || (threadEvents.IsSome && appBarsOwner<>owner) then
            this.unwatchAppBars()
            if pid<>0 then
                let onEvent _ _ (hwnd:IntPtr) _ _ _ _ =
                    if not this.isEmpty && WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=this.topWindow then
                        this.refreshAppBars()
                let moves =
                    match threadEvents with
                    | Some shared ->
                        shared.subscribe((pid,0),owner,fun _ ->
                            this.invokeAsync(fun () ->
                                if not isDestroyed.value && not this.isEmpty && this.topWindow=owner then
                                    this.refreshAppBars()))
                    | None -> this.os.setWinEventHook(WinEvent.EVENT_OBJECT_LOCATIONCHANGE,WinEvent.EVENT_OBJECT_LOCATIONCHANGE,onEvent,pid,0)
                appBarHooks <- Some(pid,[this.os.setWinEventHook(WinEvent.EVENT_OBJECT_SHOW,WinEvent.EVENT_OBJECT_HIDE,onEvent,pid,0); moves])
        if appBarsOwner<>owner then
            appBarsOwner <- owner
            this.refreshAppBars()

    member private this.unwatchAppBars() =
        appBarHooks |> Option.iter(fun (_,hooks) -> for hook in hooks do hook.Dispose())
        appBarHooks <- None

    /// Not unhooked from inside its own report: setTsOwner and destroy unhook it once not needed.
    member private this.onOrderChanged() =
        if this.needsOrderWatch then
            if this.isSplit then splitGuardSoon |> Option.iter(fun soon -> soon.Request())
            elif this.os.windowFromHwnd(this.ts.hwnd).parent.hwnd=IntPtr.Zero then this.guardUnownedStrip()
            else stripLiftSoon |> Option.iter(fun soon -> soon.Request())

    /// A strip owned by nothing goes back just above the window, if the window has come over it.
    /// Done in the same step as whatever raised the window, the tabs do not flash.
    member private this.liftUnownedStrip(hwnd:IntPtr) =
        let strip = this.os.windowFromHwnd(this.ts.hwnd)
        // Its place is just above the window, which is all that is asked: hidden windows of every
        // app lie between, and a strip left far below, a hundred and more of them, was out of
        // reach of a walk up from it.
        if strip.parent.hwnd=IntPtr.Zero && this.windows.contains hwnd && not(isMinimized hwnd) && not this.isSplit then
            let previous = this.os.windowFromHwnd(hwnd).prevZorder
            if previous.hwnd<>strip.hwnd then
                lastStripLift <- transitionClock.ElapsedMilliseconds
                strip.insertAfter(previous)

    /// A window already in front raises itself over a strip it does not own when it is maximized
    /// or its title bar is clicked, with no foreground change to tell the group: its tabs went
    /// under it until another window was activated.
    /// Each move of the strip is itself a change of order reported back here: against a window
    /// that keeps itself over everything, the two would take turns for good. Reported again too
    /// soon after the last move, the strip goes back once that time is up instead.
    member private this.guardUnownedStrip() =
        if isVisibleCell.value && not liveResize && not inMoveSize.value && not reconcileMinimizeState then
            if transitionClock.ElapsedMilliseconds-lastStripLift<30L then
                stripLiftSoon |> Option.iter(fun soon -> soon.Request())
            elif not this.isEmpty then
                this.liftUnownedStrip this.topWindow
                if this.hasVisibleBorder then this.syncGroupFrameOrder()

    /// Permission checks stay off the placement hot path and expire with group membership.
    member this.canShareInput hwnd =
        if hwnd=IntPtr.Zero then false
        else
            match inputOwnership.TryGetValue hwnd with
            | true,compatible -> compatible
            | _ ->
                let compatible = this.shareInput hwnd
                inputOwnership.[hwnd] <- compatible
                compatible

    /// Whether a window's input may be linked with this process's; a suite stands in for one
    /// running with other rights.
    member val shareInput : IntPtr -> bool = WindowInputOwnership.CanShareWithCurrentProcess with get,set

    member private this.setTsParent(parentHwnd) =
        let strip = this.os.windowFromHwnd(this.ts.hwnd)
        let parent = this.os.windowFromHwnd(parentHwnd)
        this.setTsOwner(parent)
        this.watchAppBars(parentHwnd)
        // Restore can leave an owned popup visible but behind its unchanged owner.
        // Keep it adjacent to that window without activating or raising the group.
        if parentHwnd<>IntPtr.Zero && not parent.isMinimized then
            let previous = parent.prevZorder
            if previous.hwnd<>strip.hwnd then strip.insertAfter(previous)
        this.keepPanesBelowStrip(parentHwnd)
        this.syncGroupFrameOrder()
        this.ts.refreshShadow()

    /// In a split the strip covers both panes but belongs to the focused one. The other pane,
    /// raised by a click or by its own app, is put back just below the focused pane. Kept just
    /// below the strip, over the focused pane, it led the group's order. Only stacking, and only
    /// for a pane with no placement pending, so no move is replaced.
    member private this.keepPanesBelowStrip(owner) =
        match groupLayout with
        | Split s when not liveResize && not inMoveSize.value ->
            let front = this.paneFront s |> Option.defaultValue owner
            let panes = SplitView.windows s |> List.filter(fun hwnd -> not(isMinimized hwnd))
            for hwnd in panes do
                if hwnd<>front && FollowerPlacement.queue.isWindowIdle(placementOwner,hwnd) && this.isAbove(hwnd,front) then
                    FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.stackBelowRequest hwnd front)
            // The tabs behind go under every pane, not only the one they wait under: an app that
            // keeps to its own grid is a little larger than that pane, and above another pane its
            // edge showed through at the seam.
            this.tabsBehindBelowPanes panes
            // The divider and the empty pane, owned by nothing, are put back under the strip too.
            this.updateSplitChrome()
        | _ -> ()

    /// Rank the panes against one snapshot. Each Window.zorder enumerates the entire desktop.
    member private this.lowestPane(panes:IntPtr list) =
        match panes with
        | [] | [_] -> List.tryHead panes
        | _ ->
            let order = Win32Helper.GetWindowsInZOrder()
            Some(List.maxBy (WindowOrder.rank order) panes)

    /// A tab behind the panes found above any of them, or above the backdrop, goes below the backdrop.
    member private this.tabsBehindBelowPanes(panes:IntPtr list) =
        this.lowestPane panes |> Option.iter(fun lowest ->
            let under = if backdropHandle<>IntPtr.Zero && WinUserApi.IsWindow backdropHandle then backdropHandle else lowest
            for hwnd in this.windows.items.list do
                if not(List.contains hwnd panes) && not(isMinimized hwnd) && FollowerPlacement.queue.isWindowIdle(placementOwner,hwnd) &&
                   this.isAbove(hwnd,under) then
                    FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.stackBelowRequest hwnd under))

    /// Where each of the handles stands in the z-order, from the top down: one walk for them
    /// all. Walked once per pair instead, the guard's every tick cost a group of many tabs
    /// thousands of steps. A handle not met, gone or never shown, has no rank.
    member private this.zorderRanks(handles:IntPtr list) =
        let wanted = Set.ofList handles
        let rec walk (current:IntPtr) rank (found:Map<IntPtr,int>) =
            if current=IntPtr.Zero || found.Count=wanted.Count then found
            else
                let found = if wanted.Contains current then found.Add(current,rank) else found
                walk (WinUserApi.GetWindow(current,GetWindowConstants.GW_HWNDNEXT)) (rank+1) found
        walk (WinUserApi.GetTopWindow(IntPtr.Zero)) 0 Map.empty

    member _.backdropHwnd = System.Threading.Volatile.Read(&backdropHandle)

    /// The pane window in focus, which the strip belongs to and the other pane waits under.
    member private this.paneFront(s:SplitLayout) =
        SplitView.focusedWindow s |> Option.filter(fun hwnd -> this.windows.contains hwnd && not(isMinimized hwnd))

    /// Whether a window is somewhere above another in the z-order, a few dozen windows up at most.
    member private this.isAbove(hwnd:IntPtr, reference:IntPtr) =
        let rec walk (current:IntPtr) steps =
            if current=IntPtr.Zero || steps=0 then false
            elif current=hwnd then true
            else walk (WinUserApi.GetWindow(current,GetWindowConstants.GW_HWNDPREV)) (steps-1)
        walk (WinUserApi.GetWindow(reference,GetWindowConstants.GW_HWNDPREV)) 64

    /// The tabs stay over both panes. A pane raised over them with no notice to the group, by its
    /// own app or with the taskbar window it belongs to, came with no foreground change: the
    /// tabs stayed under it, cut short or hidden, until the next click. The order is read again
    /// and the tabs go back over the window in front.
    member private this.guardSplitStrip() =
        match groupLayout with
        | Split s when not isDestroyed.value ->
            if isVisibleCell.value && not liveResize && not inMoveSize.value && not reconcileMinimizeState then
                let panes = SplitView.windows s |> List.filter(fun hwnd -> not(isMinimized hwnd))
                let behind = this.windows.items.list |> List.filter(fun hwnd -> not(List.contains hwnd panes) && not(isMinimized hwnd))
                let covers = if backdropHandle<>IntPtr.Zero && WinUserApi.IsWindow backdropHandle then backdropHandle::panes else panes
                let dividers = if dividerShown then splitDividers |> Map.toList |> List.map(snd >> snd) else []
                let ranks = this.zorderRanks(this.ts.hwnd::behind@covers@dividers)
                let above a b = match ranks.TryFind a,ranks.TryFind b with Some x,Some y -> x<y | _ -> false
                // A pane over the tabs, or a tab behind the panes over any of them or the backdrop.
                let covered = panes |> List.exists(fun hwnd -> above hwnd this.ts.hwnd)
                let behindAbove = behind |> List.exists(fun hwnd -> covers |> List.exists(fun over -> above hwnd over))
                // A browser can rise under its owned strip and still cover the unowned seam.
                let dividerCovered = dividers |> List.exists(fun divider -> panes |> List.exists(fun pane -> above pane divider))
                if covered || behindAbove then
                    this.withUpdate(fun () ->
                        this.saveZorder()
                        if covered && not this.isEmpty then this.setTsParent(this.topWindow)
                        elif behindAbove && not this.isEmpty then this.keepPanesBelowStrip(this.topWindow))
                elif dividerCovered then this.updateSplitChrome()
                if this.hasVisibleBorder then this.syncGroupFrameOrder()
        | _ -> this.watchOrder()

    /// What the panes go just below: the divider, which lies over their edges, or else the strip.
    member private this.paneAnchor =
        if dividerShown then System.Threading.Volatile.Read(&dividerHandle) else this.ts.hwnd
    member this.isIconOnly 
        with get() = this.ts.isIconOnly
        and set(value) = this.ts.isIconOnly <- value

    member this.tabLayout : GroupTabLayout = {
        border=borderOverride
        dock=this.ts.dock; columnWidth=this.ts.columnWidth
        inheritWidth=this.ts.widthChoice.IsNone; inheritIcons=this.ts.iconChoice.IsNone
        inheritDock=this.ts.dockChoice.IsNone; inheritAlignment=this.ts.inheritsAlignment
        normalAlignment=this.ts.getAlignment (this.ts.directionFor false); insideAlignment=this.ts.getAlignment (this.ts.directionFor true)
        iconOnly=this.ts.iconSetting; position=this.ts.position; transparentMode=transparentModeChosen; keepWindowSizes=keepWindowSizesChosen }

    member private this.saveTabLayout chosen =
        if chosen then hasSavedTabLayout <- true
        if hasSavedTabLayout then
            this.windows.items.iter(fun hwnd -> if heldByDrag<>Some hwnd then WindowTabLayout.save hwnd this.tabLayout)

    member private this.setWindowModes(hide,keep) =
        if (transparentModeChosen,keepWindowSizesChosen)<>(hide,keep) then
            let layoutChanged = not (keep && keepWindowSizesChosen)
            transparentModeChosen <- hide
            keepWindowSizesChosen <- keep
            this.saveTabLayout true
            if layoutChanged && groupLayout=GroupLayout.Single && this.windows.count>1 then
                if not this.parkInactive then this.windows.items.iter IndependentWindowParking.restore
                // The first independent layout starts at the live front window's frame.
                if keep then this.saveTopWindowPlacement()
                this.applyLayout()
                this.restoreTabStrip()

    /// An owned WinForms popup can still be in the ordinary z-order band while its owner is pinned.
    member private this.syncGroupFrameOrder() =
        match groupFrame with
        | Some frame when frame.Visible && topmostChosen && not this.isEmpty ->
            let outline = this.os.windowFromHwnd(frame.Handle)
            let strip = this.os.windowFromHwnd(this.ts.hwnd)
            if not outline.isTopMost || not(this.isAbove(outline.hwnd,strip.hwnd)) then
                let above = strip.prevZorder
                if above.hwnd=IntPtr.Zero || above.hwnd=outline.hwnd then outline.makeTopMost()
                else outline.insertAfter(above)
        | Some frame when frame.Visible && not this.isEmpty && not (isMinimized this.topWindow) ->
            let strip = this.os.windowFromHwnd(this.ts.hwnd)
            let app = this.os.windowFromHwnd(this.topWindow)
            if not (this.isAbove(strip.hwnd,app.hwnd)) then strip.insertAfter(app.prevZorder)
            if not (this.isAbove(frame.Handle,strip.hwnd)) then
                lastStripLift <- transitionClock.ElapsedMilliseconds
                (this.os.windowFromHwnd frame.Handle).insertAfter(strip.prevZorder)
        | _ -> ()

    member private _.releaseParkedFrame() =
        parkedFrame |> Option.iter(fun frame -> frame.Dispose())
        parkedFrame <- None

    /// Reuse the joined and body-only outlines while crossing a merge target.
    member this.setMergePreview shown =
        if not isDestroyed.value && shown<>this.ts.inMergePreview && (not shown || moveFrameCell.value.IsSome) then
            if parkedFrame.IsSome || (not topmostChosen && groupFrame.IsSome &&
                                       not (this.ts.outlineAt Rectangle.Empty).IsEmpty &&
                                       ((currentBorder()).includeTabs || this.ts.isShownInside.value)) then
                let active = groupFrame
                active |> Option.iter(fun frame -> frame.Hide())
                groupFrame <- parkedFrame
                parkedFrame <- active
                groupFrame |> Option.iter(fun frame -> frame.refreshTheme())
            this.ts.setMergePreview shown
            this.updateGroupFrame()

    member private this.clearGroupFrame() =
        this.releaseParkedFrame()
        groupFrame |> Option.iter(fun frame -> frame.Dispose())
        groupFrame <- None

    member private _.transitionInset =
        match groupFrame with
        | Some frame when frame.Visible -> Dpi.scale (if topmostChosen then 1 else (currentBorder()).width)
        | _ -> 0

    member private this.updateGroupFrame() =
        if not isDestroyed.value then
            let style = currentBorder()
            let alpha = GroupBorder.alpha style.activeOnly (editingBorder || isForegroundExport.value) style.opacity
            let grouped = borderEnabled() && GroupBorder.visible this.windows.count style.width
            this.ts.trackOutline (grouped && not topmostChosen)
            match boundsExport.value with
            | _ when not topmostChosen && not grouped -> this.clearGroupFrame()
            | _ when not topmostChosen && alpha=0uy -> groupFrame |> Option.iter(fun frame -> frame.Hide())
            // Visible bounds exclude the native resize margin. Use the raw window
            // to distinguish full screen from maximized over an auto-hidden taskbar.
            | Some bounds when not topmostChosen && not this.isEmpty &&
                               FullScreenWindow.covers (this.os.windowFromHwnd(this.topWindow).bounds)
                                   (Screen.FromRectangle(bounds.Rectangle).Bounds) isMaximizedExport.value ->
                groupFrame |> Option.iter(fun frame -> frame.Hide())
            | Some bounds when not this.isEmpty ->
                let frame =
                    match groupFrame with
                    | Some frame -> frame
                    | None ->
                        let frame = new GroupFrame()
                        groupFrame <- Some frame
                        frame
                let wasVisible = frame.Visible
                let border =
                    if topmostChosen then None
                    else
                        let radius = GroupBorder.windowRadius this.topWindow bounds.Rectangle isMaximizedExport.value style.radius
                        Some(this.borderInk style.color, style.width, radius, alpha)
                let inside = this.ts.isShownInside.value
                let tabs = if (style.includeTabs || this.ts.isUnified) && not inside then this.ts.outlineAt bounds.Rectangle else Rectangle.Empty
                let cutout = if inside then this.ts.outlineAt Rectangle.Empty else Rectangle.Empty
                frame.place(this.ts.hwnd,bounds.Rectangle,isMaximizedExport.value,?border=border,tabs=tabs,insideTabs=cutout)
                if not wasVisible then this.syncGroupFrameOrder()
            | _ -> groupFrame |> Option.iter(fun frame -> frame.Hide())
            this.watchOrder()

    member this.alwaysOnTop
        with get() = topmostChosen
        and set(value) =
            if topmostChosen<>value then
                topmostChosen <- value
                let members = List.rev zorderCell.value.list |> List.map this.os.windowFromHwnd
                // The owned overlay inherits its owner's z-order band when first shown.
                // Recreate it after changing bands, in either direction.
                this.clearGroupFrame()
                if value then GroupTopmost.pinAll members
                if not this.isEmpty then
                    let strip = this.os.windowFromHwnd this.ts.hwnd
                    if value then strip.makeTopMost() else strip.makeNotTopMost()
                    if not value then members |> List.iter GroupTopmost.release
                    this.setTsParent(this.topWindow)
                this.updateGroupFrame()

    member this.borderInk choice = GroupBorder.color this.tintsDark (SettingsColors.current()).accent savedGroupColor choice
    member this.groupBordersEnabled = bordersEnabled
    member this.borderStyle = currentBorder()
    member this.borderOverrideStyle = borderOverride
    member this.globalBorderStyle = globalBorder
    member this.previewBorder value =
        editingBorder <- value
        this.updateGroupFrame()

    member private this.setBorder(value:GroupBorderStyle option) =
        let validColor = function PaletteColor i -> i>=0 && i<Theme.tabPaletteSize | CustomColor _ | AccentColor _ -> true
        if value<>borderOverride && Option.forall (fun (style:GroupBorderStyle) -> style.valid && Option.forall validColor style.color) value then
            let wasEnabled = borderEnabled()
            borderOverride <- value
            if not wasEnabled && borderEnabled() then this.refreshTabColors()
            this.saveTabLayout true
            this.updateGroupFrame()

    member this.transparentMode
        with get() = transparentModeChosen
        and set(value) = this.setWindowModes(value,keepWindowSizesChosen)

    member this.keepWindowSizes
        with get() = keepWindowSizesChosen
        and set(value) = this.setWindowModes(transparentModeChosen,value)

    member this.applyTabLayout(layout:GroupTabLayout) =
        this.setBorder layout.border
        this.setWindowModes(layout.transparentMode,layout.keepWindowSizes)
        this.ts.restoreDock (if layout.inheritDock then None else Some layout.dock)
        this.ts.restoreWidth (if layout.inheritWidth then None else Some layout.columnWidth)
        let choices =
            if layout.inheritAlignment then [] else
            [this.ts.directionFor false,layout.normalAlignment; this.ts.directionFor true,layout.insideAlignment]
        this.ts.restoreAlignment(choices,layout.position)
        this.ts.restoreIcons (if layout.inheritIcons then None else Some layout.iconOnly)
        // Even a fully inherited workspace layout supersedes the first window's old choices.
        this.saveTabLayout true

    /// The program a window belongs to, for what is remembered by app.
    member this.appPathOf(hwnd:IntPtr) =
        match (try this.os.windowFromHwnd(hwnd).pid.processPath with _ -> "") with
        | "" -> None
        | path -> Some path

    /// An alignment picked from the tab menu or the palette: over the window and inside it
    /// alike, as a choice made over a normal window held only until it was maximized and the
    /// tabs moved inside. It replaces a dragged place, for this group and the app's next groups.
    member this.chooseAlignment(alignment:Bemo.TabAlignment, hwnd:IntPtr) =
        for direction in [TabUp;TabDown] do this.ts.setAlignment(direction,alignment)
        this.appPathOf hwnd |> Option.iter AppTabPositions.forget

    member this.behavior = {topmost=topmostChosen; autoHide=Option.ofObj(this.bb.read<string>("autoHideMode",null))}

    member this.applyBehavior (behavior:GroupBehavior) =
        this.alwaysOnTop <- behavior.topmost
        match behavior.autoHide with
        | Some mode -> this.bb.write("autoHideMode",mode)
        | None -> this.bb.clear "autoHideMode"

    member this.menuChoices = {
        alwaysOnTop = topmostChosen
        border = borderOverride
        transparentMode = transparentModeChosen
        keepWindowSizes = keepWindowSizesChosen
        stackByApp = this.ts.stackByAppChoice
        iconOnly = this.ts.iconChoice
        dock = this.ts.dockChoice
        columnWidth = this.ts.widthChoice
        alignments = this.ts.alignmentChoices
        autoHideMode = Option.ofObj(this.bb.read<string>("autoHideMode", null)) }

    member this.applyMenuChoices(choices:GroupMenuChoices) =
        this.setBorder choices.border
        this.alwaysOnTop <- choices.alwaysOnTop
        this.updateGroupFrame()
        this.setWindowModes(choices.transparentMode,choices.keepWindowSizes)
        this.ts.restoreDock choices.dock
        this.ts.restoreWidth choices.columnWidth
        this.ts.restoreIcons choices.iconOnly
        this.ts.restoreStackByApp choices.stackByApp
        choices.alignments |> List.iter this.ts.setAlignment
        choices.autoHideMode |> Option.iter(fun mode -> this.bb.write("autoHideMode", mode))

    /// Zero until the tab strip is attached, a moment after the group is listed on the desktop.
    member this.hwnd = match _ts.Value with Some (ts:TabStrip) -> ts.hwnd | None -> IntPtr.Zero

    member private this.os : OS = _os
       
    member private this.windowCount = this.windows.count

    member this.placementBounds : Rect = placement.value.map(fun(bounds,_,_) -> bounds).def(Rect())

    member _.layout = groupLayout
    member _.layouts = allLayouts()
    member _.layoutFor hwnd = findLayout hwnd
    /// Commands also check availability on the desktop thread, before dispatch to this group.
    member _.canChangeWindowBehavior = System.Threading.Volatile.Read(&groupLayout)=GroupLayout.Single
    member _.hasSplitView = match System.Threading.Volatile.Read(&groupLayout) with Split _ | Parked _ -> true | Single -> false
    /// Set by the strip for the length of a tab drag, on this thread.
    member _.transitionsPaused with get() = dragPause and set(value) = dragPause <- value
    member this.splitLayout = match groupLayout with Split s -> Some s | _ -> None
    member _.layoutChanged = layoutChangedEvent.Publish
    member _.isSplitFilled = splitRestore.IsSome
    member private this.isSplit = match groupLayout with Split _ -> true | _ -> false
    member private this.splitGap = Dpi.scale SplitMetrics.gap

    /// The least a pane may be: what its window lets itself be sized to, less the invisible
    /// borders round it, and never under `SplitMetrics.minPane`.
    member private this.paneLeast(pane:Pane) : Sz =
        let floor = Dpi.scale SplitMetrics.minPane
        match pane with
        | Empty -> Sz(floor,floor)
        | Occupied hwnd ->
            match paneLeastCache.TryFind hwnd with
            | Some size -> size
            | None ->
                let track = Win32Helper.GetMinTrackSize(hwnd)
                let window = this.os.windowFromHwnd(hwnd)
                let bounds,visible = window.bounds,window.visibleBounds
                let size = Sz(max floor (track.Width-max 0 (bounds.width-visible.width)),
                              max floor (track.Height-max 0 (bounds.height-visible.height)))
                paneLeastCache <- paneLeastCache.Add(hwnd,size)
                size
    /// The whole group's frame: what the panes divide and what one tab fills.
    member this.layoutFrame : Rect = placement.value |> Option.map(fun (_,_,visible) -> visible) |> Option.defaultValue this.placementBounds

    member private this.setFrame(frame:Rect) =
        let wp =
            match placement.value with
            | Some(_,wp,_) -> wp
            | None -> this.os.windowFromHwnd(this.topWindow).placement
        placement.set(Some(frame,{wp with showCmd=ShowWindowCommands.SW_SHOWNORMAL},frame))

    /// The empty pane under a point, while the panes are shown.
    member this.emptyPaneAt(pt:Pt) =
        match groupLayout with
        | Split s when emptyPaneShown ->
            SplitGeometry.leafRects this.splitGap this.layoutFrame (SplitView.root s) []
            |> List.tryPick(fun (path,pane,rect) -> if pane=Empty && rect.containsPoint pt then Some(path,rect) else None)
        | _ -> None

    /// The divider and the empty pane run on a thread of their own, owned by nothing. The strip,
    /// owned by an app window, ties this thread's input to that app's: dragged from here they
    /// waited at every step for the app, busy resizing, and trailed the pointer by its paint.
    /// Calls go there posted; their actions come back here posted too, so neither thread waits.
    member private this.chrome =
        match chromeInvoker with
        | Some invoker -> invoker
        | None ->
            let invoker = ThreadHelper.startOnThreadAndWait(fun () -> InvokerService.invoker)
            chromeInvoker <- Some invoker
            invoker

    /// The DPI is kept per thread: the chrome's takes the group's, monitor and all, with each call.
    member private this.onChrome(action:unit -> unit) =
        let dpi = Dpi.value()
        this.chrome.asyncInvoke(fun () ->
            Dpi.set dpi
            action())

    /// Back on the group's thread, inside an update, unless the group is gone.
    member private this.fromChrome(action:unit -> unit) =
        this.invokeAsync(fun () -> if not isDestroyed.value then action())

    member private this.updateSplitChrome() =
        match groupLayout with
        | Split s ->
            this.watchOrder()
            let strip,gap,frame = this.ts.hwnd,this.splitGap,this.layoutFrame
            let visible =
                SplitView.windows s |> List.forall(fun hwnd -> this.windows.contains hwnd && not(isMinimized hwnd || WindowCloaking.IsCloaked hwnd)) &&
                not inMoveSize.value
            // No divider over the window while an empty pane is still opening out beside it.
            let dividerVisible = visible && not emptyReveal
            dividerShown <- dividerVisible
            let dpi = Dpi.value()
            // One divider per split, by its place; splits gone lose theirs. The root's stays for
            // the next split, as the panes are placed just below it.
            let seams = SplitGeometry.seams gap frame (SplitView.root s) []
            for KeyValue(path,(divider,_)) in splitDividers do
                if not path.IsEmpty && not(seams |> List.exists(fun (at,_,_,_) -> at=path)) then
                    splitDividers <- splitDividers.Remove path
                    this.onChrome(fun () -> divider.Dispose())
            let execute command = this.fromChrome(fun () -> this.execute command)
            let live active = this.fromChrome(fun () -> if active then this.beginLive() else this.endLive())
            for path,branch,splitFrame,_ in seams do
                // A handle is read on its window's own thread: read from here, the control refuses
                // under a debugger, as the thread is not its own.
                let divider =
                    match splitDividers.TryFind path with
                    | Some(divider,_) -> divider
                    | None ->
                        let divider,handle = this.chrome.invoke(fun () ->
                            Dpi.set dpi
                            let divider = new SplitDivider(execute,live)
                            divider.initialize()
                            divider,divider.Handle)
                        if path.IsEmpty then System.Threading.Volatile.Write(&dividerHandle,handle)
                        splitDividers <- splitDividers.Add(path,(divider,handle))
                        divider
                // While a divider is dragged it places the panes of its split itself, straight into
                // the placement queue from its own thread. Sent through this thread, a ratio waited
                // behind the storm of WinEvents the apps raise as they resize, delivered here first,
                // and the panes trailed the pointer by a few steps.
                let place =
                    match placement.value with
                    | Some(_,wp,_) ->
                        let front = this.paneFront s |> Option.defaultValue IntPtr.Zero
                        let anchor = this.paneAnchor
                        let minimized = SplitView.windows s |> List.filter isMinimized
                        fun (ratio:float) ->
                            for _,pane,rect in SplitGeometry.leafRects gap splitFrame (Branch {branch with ratio=ratio}) path do
                                match pane with
                                | Occupied hwnd when not(List.contains hwnd minimized) ->
                                    let below = if hwnd<>front then Some(if front<>IntPtr.Zero then front else anchor) else None
                                    FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.alignFrameRequest hwnd rect rect wp below)
                                | _ -> ()
                    | None -> ignore
                this.onChrome(fun () -> if not divider.IsDisposed then divider.update(path,branch,gap,splitFrame,strip,dividerVisible,place))
            // The backdrop goes just below the lowest pane; the tabs behind go below it. A drop
            // surface of the group's too, registered as the empty panes are.
            let backdrop =
                match splitBackdrop with
                | Some backdrop -> backdrop
                | None ->
                    let backdrop,handle = this.chrome.invoke(fun () ->
                        Dpi.set dpi
                        let backdrop = new SplitBackdrop()
                        backdrop,backdrop.Handle)
                    System.Threading.Volatile.Write(&backdropHandle,handle)
                    splitBackdrop <- Some backdrop
                    emptyPaneChangedEvent.Trigger(IntPtr.Zero,handle)
                    backdrop
            let lowestPane =
                SplitView.windows s |> List.filter(fun hwnd -> this.windows.contains hwnd && not(isMinimized hwnd))
                |> this.lowestPane |> Option.defaultValue IntPtr.Zero
            this.onChrome(fun () -> if not backdrop.IsDisposed then backdrop.update(frame,lowestPane,visible))
            // One window per empty pane, by its place; panes filled or gone lose theirs.
            let empties = SplitGeometry.leafRects gap frame (SplitView.root s) [] |> List.filter(fun (_,pane,_) -> pane=Empty)
            for path in emptySplitPanes |> Map.toList |> List.map fst do
                if not(empties |> List.exists(fun (at,_,_) -> at=path)) then this.disposeEmptyPane path
            let shown = visible || emptyPaneResize.IsSome
            emptyPaneShown <- shown && not empties.IsEmpty
            for path,_,rect in empties do
                let pane =
                    match emptySplitPanes.TryFind path with
                    | Some(pane,_) -> pane
                    | None ->
                        // The pane asks by its window: its place in the layout can change while it stays.
                        let created : EmptySplitPane option ref = ref None
                        let at() = created.Value |> Option.bind this.emptyPanePath
                        let actions = {
                            candidates = (fun () -> Services.program.windowCandidates None)
                            choose = (fun hwnd -> this.fromChrome(fun () -> at() |> Option.iter(fun path -> this.fillEmptyPane(path,hwnd))))
                            close = (fun () -> this.fromChrome(fun () -> at() |> Option.iter(fun path -> this.execute(ClosePane(Some path)))))
                            resizeStarted = (fun () -> this.fromChrome(fun () -> at() |> Option.iter this.beginEmptyPaneResize))
                            resized = (fun bounds -> this.fromChrome(fun () -> this.resizeEmptyPane bounds))
                            resizeEnded = (fun () -> this.fromChrome(fun () -> this.endEmptyPaneResize())) }
                        let pane,handle = this.chrome.invoke(fun () ->
                            Dpi.set dpi
                            let pane = new EmptySplitPane(actions)
                            pane.initialize()
                            pane,pane.Handle)
                        created.Value <- Some pane
                        emptySplitPanes <- emptySplitPanes.Add(path,(pane,handle))
                        this.addEmptyPaneHandle handle
                        pane
                // Below the strip and its split's divider, so tabs shown inside the title bars cover
                // its top as they do a window's. Its own drag keeps it on screen while the move-size
                // puts the rest away.
                let below =
                    if dividerVisible then splitDividers.TryFind(SplitTree.parent path) |> Option.map snd |> Option.defaultValue strip
                    else strip
                // A sliver at its split's edge on its side, to open out from: from the right or the
                // bottom for a second pane, the left or the top for a first.
                let from =
                    if not emptyReveal then None
                    else
                        SplitView.position path s |> Option.map(fun (axis,side) ->
                            match axis,side with
                            | SideBySide,Second -> Rect(Pt(rect.right-1,rect.y),Sz(1,rect.height))
                            | SideBySide,First -> Rect(rect.location,Sz(1,rect.height))
                            | Stacked,Second -> Rect(Pt(rect.x,rect.bottom-1),Sz(rect.width,1))
                            | Stacked,First -> Rect(rect.location,Sz(rect.width,1)))
                let occupied = SplitView.windows s
                this.onChrome(fun () -> if not pane.IsDisposed then pane.update(rect,below,shown,from,occupied))
        | _ ->
            dividerShown <- false
            for KeyValue(_,(divider,_)) in splitDividers do this.onChrome(fun () -> if not divider.IsDisposed then divider.Hide())
            splitBackdrop |> Option.iter(fun backdrop -> this.onChrome(fun () -> if not backdrop.IsDisposed then backdrop.Hide()))
            this.disposeEmptyPanes()

    /// Where an empty pane's window stands in the layout now.
    member private this.emptyPanePath(pane:EmptySplitPane) =
        emptySplitPanes |> Map.tryPick(fun path (window,_) -> if obj.ReferenceEquals(window,pane) then Some path else None)

    /// The empty pane's edges dragged: the same move-size as a pane window's, the strip and
    /// divider put away and only the panes following until it ends.
    member private this.beginEmptyPaneResize(path:PanePath) =
        match groupLayout with
        | Split s ->
            let frame = this.layoutFrame
            SplitGeometry.paneRect this.splitGap frame s path |> Option.iter(fun rect ->
                emptyPaneResize <- Some(path,rect,frame,s.tree)
                inMoveSize.set(true)
                this.beginLive()
                this.updateIsVisible())
        | _ -> ()

    /// Sizes arrive at every step of the drag; only the latest is applied, once per turn.
    member private this.resizeEmptyPane(actual:Rect) =
        let scheduled = pendingPaneBounds.IsSome
        pendingPaneBounds <- Some actual
        if not scheduled then
            this.invokeAsync(fun () ->
                let latest = pendingPaneBounds
                pendingPaneBounds <- None
                match groupLayout,emptyPaneResize,latest with
                | Split s,Some(path,initial,startFrame,startTree),Some bounds ->
                    // A size the layout cannot take is skipped; the pane snaps back when the drag ends.
                    this.followSide(path,initial,startFrame,startTree,s,bounds) |> ignore
                | _ -> ())

    member private this.endEmptyPaneResize() =
        if emptyPaneResize.IsSome then
            emptyPaneResize <- None
            pendingPaneBounds <- None
            inMoveSize.set(false)
            this.flushTitleColors()
            this.endLive()
            this.updateIsVisible()

    /// A window chosen from the empty pane's list: a tab of this group goes straight in, any
    /// other window is handed over by the desktop first.
    member private this.fillEmptyPane(path:PanePath,hwnd) =
        match groupLayout with
        | Split s when SplitView.pane path s=Some Empty ->
            if this.windows.contains hwnd then this.execute(FillPane(hwnd,path))
            else Services.desktop.adoptIntoPane(this.ts.hwnd,hwnd,path)
        | _ -> ()

    /// A window chosen from the list to go on one side of the tab `beside`: that tab's pane splits
    /// to take it, or, with no split, the tab and the window share the group. A tab of this
    /// group goes straight in; any other window is handed over by the desktop first. Chosen
    /// first, the window needs no empty pane to wait in.
    member this.placeBeside(beside:IntPtr, chosen:IntPtr, axis:SplitAxis, side:Side) =
        if this.windows.contains beside && chosen<>beside && WinUserApi.IsWindow chosen && not isDestroyed.value then
            if this.topWindow<>beside && not (this.splitLayout |> Option.exists (SplitView.contains beside)) then
                this.tabActivate(Tab beside,false)
            let path =
                match groupLayout with
                | Split s -> SplitView.pathOf beside s |> Option.defaultValue []
                | _ -> []
            let drop = SplitAt(path,axis,side)
            if this.windows.contains chosen then this.dropTab(chosen,drop,beside)
            else Services.desktop.adoptBeside(this.ts.hwnd,chosen,drop,beside)

    /// The tab a tab splits with: the one after it in the strip, or for the last tab the one
    /// before it. In a split, the next tab not yet in a pane, so the command needs no list where
    /// the strip's order already says which window. None for a tab with no other tab to take.
    member this.splitPartner(tab:IntPtr) =
        if isDestroyed.value || this.isEmpty then None else
        let inPane hwnd = findLayout hwnd<>GroupLayout.Single
        let order = this.lorder.list |> List.filter WinUserApi.IsWindow
        match List.tryFindIndex ((=) tab) order with
        | Some index ->
            let upTo,after = List.splitAt (index+1) order
            (after @ List.rev (List.take index upTo)) |> List.tryFind(fun hwnd -> hwnd<>tab && not (inPane hwnd))
        | None -> None

    /// A tab side by side with its partner, on its right.
    member this.splitWithNextOf(tab:IntPtr) =
        this.splitPartner tab |> Option.iter(fun partner -> this.placeBeside(tab,partner,SideBySide,Second))

    /// The tab in front with its partner, for the command.
    member this.splitWithNext() = if not isDestroyed.value && not this.isEmpty then this.splitWithNextOf this.topWindow

    /// What the list for a split offers: every window on this desktop but the tab it goes beside.
    member this.splitCandidates(beside:IntPtr) =
        Services.program.windowCandidates None |> List.filter(fun (hwnd,_,_) -> hwnd<>beside)

    /// For the strip, once it has moved: the empty panes depend on where the tabs are.
    member this.refreshSplitChrome() = if this.isSplit && not isDestroyed.value then this.updateSplitChrome()

    member private this.addEmptyPaneHandle(hwnd:IntPtr) =
        System.Threading.Volatile.Write(&emptyPaneHandles,hwnd::emptyPaneHandles)
        emptyPaneChangedEvent.Trigger(IntPtr.Zero,hwnd)

    member private this.disposeEmptyPane(path:PanePath) =
        emptySplitPanes.TryFind path |> Option.iter(fun (pane,handle) ->
            emptySplitPanes <- emptySplitPanes.Remove path
            System.Threading.Volatile.Write(&emptyPaneHandles,emptyPaneHandles |> List.filter((<>) handle))
            emptyPaneChangedEvent.Trigger(handle,IntPtr.Zero)
            this.onChrome(fun () -> pane.Dispose()))

    member private this.disposeEmptyPanes() =
        emptyPaneShown <- false
        for path in emptySplitPanes |> Map.toList |> List.map fst do this.disposeEmptyPane path

    member _.emptyPaneHwnds = System.Threading.Volatile.Read(&emptyPaneHandles)
    member this.isEmptyPane(hwnd:IntPtr) = hwnd<>IntPtr.Zero && List.contains hwnd this.emptyPaneHwnds

    /// Closes an empty pane, as its close button does; Esc beside one comes here. The focused
    /// pane's empty neighbour first. Checked again on this thread: it may have been filled since.
    member this.closeEmptyPane() =
        match groupLayout with
        | Split s -> SplitView.emptyToClose s |> Option.iter(fun path -> this.execute(ClosePane(Some path)))
        | _ -> ()
    member _.emptyPaneChanged = emptyPaneChangedEvent.Publish

    /// Badges follow the layout, and the panes' tabs stay next to each other in its order.
    member private this.arrangeSplits(anchor:IntPtr option) =
        let order =
            (this.lorder.list,allLayouts()) ||> List.fold(fun order layout ->
                let panes = SplitView.paneOrder layout |> List.filter(fun h -> List.contains h order)
                let memberOf h = List.contains h panes
                let first = anchor |> Option.filter memberOf |> Option.orElseWith(fun () -> List.tryFind memberOf order)
                match first with
                | None -> order
                | Some at ->
                    let before = order |> List.takeWhile ((<>) at) |> List.filter(memberOf >> not)
                    let rest = order |> List.skipWhile ((<>) at) |> List.filter(memberOf >> not)
                    before @ panes @ rest)
        order |> List.iteri(fun i h -> if this.lorder.list.[i]<>h then this.ts.moveTab(Tab h,i))

    member private this.refreshLayoutTabs(?anchor:IntPtr) =
        this.windows.items.iter this.setTabInfo
        this.arrangeSplits(anchor)
        this.updateSplitChrome()
        layoutChangedEvent.Trigger()

    /// Every member goes where the layout says; a single layout keeps the follower path.
    member private this.applyLayout() =
        match groupLayout with
        | Split _ when emptyReveal ->
            // The window keeps the whole frame while the empty pane opens out over it.
            this.setFrame this.layoutFrame
            this.updateSplitChrome()
        | Split _ when not reconcileMinimizeState ->
            let frame = this.layoutFrame
            this.setFrame frame
            let _,wp,_ = placement.value.Value
            let moving = splitMove |> Option.map(fun (source,_,_,_) -> source)
            let pane hwnd = match groupLayout with Split s -> SplitView.contains hwnd s | _ -> false
            // The tabs behind wait under the host pane. When another window becomes the host, a swap
            // say, in the same place, they only need restacking under it: an unchanged placement
            // restacks nothing.
            let host = match groupLayout with Split s -> SplitView.window (SplitView.host s) s |> Option.defaultValue IntPtr.Zero | _ -> IntPtr.Zero
            let hostChanged = host<>splitHost
            splitHost <- host
            // The tabs behind go under the backdrop, once there is one, which is under every pane.
            let behind = if backdropHandle<>IntPtr.Zero then backdropHandle else host
            let placed = this.windows.items.list |> List.filter(fun hwnd -> heldByDrag<>Some hwnd)
            for target in SplitView.plan groupLayout frame this.splitGap placed this.topWindow do
              if hostChanged && not liveResize && not(pane target.hwnd) && host<>IntPtr.Zero && not(isMinimized target.hwnd) &&
                 FollowerPlacement.queue.isWindowIdle(placementOwner,target.hwnd) &&
                 this.os.windowFromHwnd(target.hwnd).visibleBounds=target.rect then
                FollowerPlacement.queue.submit(placementOwner,target.hwnd,FollowerPlacement.stackBelowRequest target.hwnd behind)
              else
                // While dragging, the tabs behind are off screen until the drag ends, and a pane
                // already in place is not asked again: each request moved and restacked windows
                // under the pointer at every step.
                let wanted =
                    if not liveResize then true
                    else pane target.hwnd &&
                         not(FollowerPlacement.queue.isWindowIdle(placementOwner,target.hwnd) &&
                             this.os.windowFromHwnd(target.hwnd).visibleBounds=target.rect)
                // The strip rides above the focused pane, which it belongs to; the other pane goes
                // just below that one, under the tabs over its title bar too.
                let front = match groupLayout with Split s -> this.paneFront s | _ -> None
                let below =
                    if pane target.hwnd && Some target.hwnd<>front then Some(front |> Option.defaultValue this.paneAnchor)
                    elif not(pane target.hwnd) && target.below.IsSome then Some behind
                    else target.below
                if wanted && not(isMinimized target.hwnd) && moving<>Some target.hwnd && not(List.contains target.hwnd transitionHold) then
                    FollowerPlacement.queue.submit(placementOwner,target.hwnd,FollowerPlacement.alignFrameRequest target.hwnd target.rect target.rect wp below)
            if not splitPending then splitDeadline <- transitionClock.ElapsedMilliseconds+int64 SplitMetrics.settleMs
            splitPending <- true
            splitSettleTimer.Start()
            this.updateSplitChrome()
            this.saveSplitProps()
        | Split _ -> ()
        | _ ->
            let followers = zorderCell.value.tail
            if not followers.isEmpty then
                let park,keep = this.parkInactive,this.keepSizes
                followers.iter(fun hwnd -> this.placeWindow(hwnd,park,keep))

    /// A drag of a pane, the empty pane or the divider: the other tabs go off screen, as a
    /// single window's followers do while it moves, and come back when it ends.
    member private this.beginLive() =
        match groupLayout with
        | Split s when not liveResize ->
            liveResize <- true
            for hwnd in this.windows.items.list do
                if not(SplitView.contains hwnd s) && not(isMinimized hwnd) then
                    FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.hideRequest hwnd)
        | _ -> ()

    member private this.endLive() =
        if liveResize then
            liveResize <- false
            this.applyLayout()

    /// Both panes at their rectangles, within tolerance; DWM can report a frame after the worker finished.
    member private this.panesSettled() =
        match groupLayout with
        | Split s when splitMove.IsNone && not reconcileMinimizeState ->
            // In place, sized within what an app on a character grid rounds to.
            let tolerance = Dpi.scale SplitMetrics.tolerance
            let snap = Dpi.scale SplitMetrics.snap
            let frame = this.layoutFrame
            SplitView.windows s |> List.forall(fun hwnd ->
                isMinimized hwnd ||
                let expected = (SplitGeometry.paneRect this.splitGap frame s (SplitView.pathOf hwnd s).Value).Value
                let actual = this.os.windowFromHwnd(hwnd).visibleBounds
                abs(actual.x-expected.x)<=tolerance && abs(actual.y-expected.y)<=tolerance &&
                abs(actual.width-expected.width)<=snap && abs(actual.height-expected.height)<=snap)
        | _ -> true

    /// The split changes: each window's image moves from where it was to its new place, one
    /// coming in sliding from its side and fading in, one leaving the split fading where it was,
    /// while the windows are placed underneath. A pane closed, the split ended, swapped, evened
    /// out or turned all move so, and so does a tab clicked over the panes, growing from behind
    /// them to the whole group while they fade, or the panes coming back from behind it: placed
    /// at once, a tab behind rose pane-sized with the desktop showing round it. Not while a
    /// divider is dragged, for the focus alone, for a window that has gone (`gone`), nor
    /// without the system's animations.
    member private this.beginTransition(before:GroupLayout, next:GroupLayout, current:IntPtr, ?focus:IntPtr, ?gone:IntPtr, ?durationMs:int) =
        let gone = defaultArg gone IntPtr.Zero
        let shown hwnd = hwnd<>gone && this.windows.contains hwnd && isOpen hwnd && not(isMinimized hwnd)
        let frame = this.layoutFrame
        let gap = this.splitGap
        let paneOf (layout:SplitLayout) hwnd = SplitView.pathOf hwnd layout |> Option.bind(SplitGeometry.paneRect gap frame layout)
        // The panes of the layout before, shown or parked behind the tab shown.
        let inBefore = SplitView.layoutOf before |> Option.map SplitView.windows |> Option.defaultValue [] |> List.filter shown
        // What was seen: the panes, or the one window shown, which the parked panes wait under.
        let seenBefore = match before with Split b -> SplitView.windows b |> List.filter shown | _ -> List.filter shown [current]
        // Where a window was: its pane; behind the panes, the host pane the tabs behind wait
        // under; with no split shown, the frame.
        let from hwnd =
            match before with
            | Split b -> paneOf b hwnd |> Option.orElse(SplitGeometry.paneRect gap frame b (SplitView.host b)) |> Option.defaultValue frame
            | _ -> frame
        let move hwnd from target fade =
            let window = this.os.windowFromHwnd hwnd
            let bounds,visible = window.bounds,window.visibleBounds
            { hwnd=hwnd; from=from; target=target; fade=fade
              border=Pt(visible.x-bounds.x,visible.y-bounds.y)
              borderSize=Sz(bounds.width-visible.width,bounds.height-visible.height) }
        let moves =
            match before,next with
            | _ when not SystemInformation.UIEffectsEnabled || liveResize || dragPause || this.isEmpty -> []
            | _,Split s ->
                let wasSplit = match before with Split _ -> true | _ -> false
                let windows = SplitView.windows s |> List.filter shown
                let into =
                    windows |> List.choose(fun hwnd ->
                        paneOf s hwnd |> Option.map(fun target ->
                            if List.contains hwnd inBefore || (not wasSplit && hwnd=current) then move hwnd (from hwnd) target NoFade
                            else
                                // In from its side: out past the split's edge by its own length.
                                let path = (SplitView.pathOf hwnd s).Value
                                let axis = match SplitTree.node (SplitTree.parent path) (SplitView.root s) with Some(Branch branch) -> branch.axis | _ -> s.tree.axis
                                let sign = if List.last path=Second then 1 else -1
                                let slid = if axis=SideBySide then target.move(sign*target.width,0) else target.move(0,sign*target.height)
                                move hwnd slid target FadeIn))
                let leaving = seenBefore |> List.filter(fun hwnd -> not(List.contains hwnd windows)) |> List.map(fun hwnd -> move hwnd (from hwnd) (from hwnd) FadeOut)
                into @ leaving
            // Ended or parked: the window kept, or the tab clicked, grows to the frame and the
            // panes fade where they were.
            | Split b,(GroupLayout.Single | Parked _) ->
                match focus |> Option.orElse(SplitView.focusedWindow b) |> Option.filter shown with
                | Some keep ->
                    move keep (from keep) frame NoFade ::
                    (seenBefore |> List.filter((<>) keep) |> List.map(fun hwnd -> move hwnd (from hwnd) (from hwnd) FadeOut))
                | None -> []
            | _ -> []
        if moves |> List.exists(fun move -> move.fade<>NoFade || move.from<>move.target) then
            splitTransition |> Option.iter(fun previous -> this.onChrome(fun () -> previous.close()))
            splitTransition <- None
            transitionHold <- []
            transitionIntoSplit <- (match next with Split _ -> true | _ -> false)
            let dpi = Dpi.value()
            let strip = this.ts.hwnd
            let inset = this.transitionInset
            let transition,shown = this.chrome.invoke(fun () ->
                Dpi.set dpi
                let transition = new SplitTransition(frame,moves,?durationMs=durationMs,strip=strip,borderInset=inset)
                transition,transition.start())
            if shown then coversShown <- coversShown+1
            match next with
            | Split _ when shown ->
                splitTransition <- Some transition
                // A window made smaller, or leaving, waits while its image moves, so the image
                // shrinks from what it showed rather than the window jumping to its new size; one
                // made larger, or coming in, goes to its place at once, so its image shows it at
                // its new size, cut to the rectangle while that grows.
                // Nothing waits when the images do not move.
                transitionHold <-
                    if defaultArg durationMs SplitTransition.DurationMs<=0 then []
                    else
                        moves |> List.filter(fun move ->
                            move.fade=FadeOut || (move.fade=NoFade && move.target.width<=move.from.width && move.target.height<=move.from.height))
                        |> List.map(fun move -> move.hwnd)
                // One timer, started afresh: a timer per transition let an earlier one, still
                // running, place the windows a later transition was holding.
                transitionRelease.Stop()
                transitionRelease.Interval <- max 1 (defaultArg durationMs SplitTransition.DurationMs)
                if not transitionHold.IsEmpty then transitionRelease.Start()
            // Out of the split nothing waits for the windows: the images go once they have
            // moved and the windows are placed.
            | _ when shown -> splitTransition <- Some transition
            | _ -> ()

    /// The windows are in place: the images close once their steps are done.
    member private this.settleTransition() =
        splitTransition |> Option.iter(fun transition -> this.onChrome(fun () -> transition.settle()))
        splitTransition <- None

    member private this.checkSplitSettled() =
        if splitPending && not isDestroyed.value then
            let idle = FollowerPlacement.queue.isIdle(placementOwner)
            if idle && this.panesSettled() then
                this.settleTransition()
                splitPending <- false
                splitSettleTimer.Stop()
                // Placement restacks the apps' windows; ours, owned by nothing, are put back over them.
                if not this.isEmpty then this.keepPanesBelowStrip(this.topWindow)
            elif transitionClock.ElapsedMilliseconds>=splitDeadline then
                // A window that keeps a size of its own, a terminal on its character grid, an app
                // with a larger minimum, stays where it put itself: the split goes on, with no
                // message. Ending it here, with a dialog, came up every so often for such apps.
                this.settleTransition()
                splitPending <- false
                splitSettleTimer.Stop()
                if not this.isEmpty then this.keepPanesBelowStrip(this.topWindow)

    /// One window fills the frame and the others line up under it, as a single layout has them.
    member private this.collapseTo(target:IntPtr option) =
        let frame = this.layoutFrame
        splitMove <- None
        liveResize <- false
        splitPending <- false
        splitSettleTimer.Stop()
        let target =
            match target with
            | Some hwnd when this.windows.contains hwnd && isOpen hwnd -> Some hwnd
            | _ -> this.lorder.list |> List.tryFind isOpen
        target |> Option.iter(fun target ->
            splitMerging <- true
            let wp = {this.os.windowFromHwnd(target).placement with showCmd=ShowWindowCommands.SW_SHOWNORMAL}
            placement.set(Some(frame,wp,frame))
            this.windows.items.iter(fun window ->
                FollowerPlacement.queue.submit(placementOwner,window,FollowerPlacement.alignFrameRequest window frame frame wp (if window=target then None else Some target)))
            reconcilePlacementState <- true)

    /// Moves to a layout and places the windows for it.
    member private this.setLayout(next:GroupLayout, ?focus:IntPtr, ?retain:bool, ?anchor:IntPtr, ?forceRefresh:bool) =
        let before = groupLayout
        let next = promote next
        let layoutChanged = next<>before
        let refreshNeeded = defaultArg forceRefresh false
        if layoutChanged then
            this.windows.items.iter IndependentWindowParking.restore
            let switching = defaultArg retain false
            let members = SplitView.paneOrder next |> Set.ofList
            let parked =
                if switching then allLayouts() |> List.choose SplitView.layoutOf
                else otherSplits
            otherSplits <- parked |> List.choose(fun s ->
                if SplitView.windows s |> List.forall members.Contains then None
                else SplitView.prune (members.Contains >> not) (Parked s) |> SplitView.layoutOf)
            groupLayout <- next
            // Out of the split, the images of its start go at once: left until their wait ran
            // out, they stayed over the group, topmost, in the way of what came next. Those
            // covering the way out stay until the windows are placed.
            match next with
            | Split _ -> ()
            | _ when transitionIntoSplit ->
                splitTransition |> Option.iter(fun transition -> this.onChrome(fun () -> transition.close()))
                splitTransition <- None
                transitionHold <- []
            | _ ->
                transitionHold <- []
            // A new empty pane opens out over the window first; the window takes its half after,
            // under the pane, so no app is resized frame by frame.
            match before,next with
            | (GroupLayout.Single | Parked _),Split s when SplitView.hasEmpty s && SystemInformation.UIEffectsEnabled ->
                emptyReveal <- true
                let timer = new System.Windows.Forms.Timer(Interval=revealMs)
                timer.Tick.Add(fun _ ->
                    timer.Stop()
                    timer.Dispose()
                    if emptyReveal && not isDestroyed.value then
                        emptyReveal <- false
                        this.withUpdate(fun () -> this.applyLayout())
                    else emptyReveal <- false)
                timer.Start()
            | _ -> ()
            match before,next with
            | Split s,GroupLayout.Single -> this.collapseTo(focus |> Option.orElse(SplitView.focusedWindow s))
            | Split s,Parked _ -> this.collapseTo(focus |> Option.orElse(SplitView.focusedWindow s))
            // Only the focus moved between the panes: nothing needs placing, and placing every
            // window again at each switch was work for nothing.
            | Split a,Split b when {a with focused=b.focused}=b ->
                this.setZorder(zorderCell.value)
                this.keepPanesBelowStrip(this.topWindow)
            | _,Split _ -> this.applyLayout()
            | _ -> ()
        if layoutChanged || refreshNeeded then
            // The same panes, only resized or focused differently: their tabs are as they were.
            // Read again at every step of a divider drag, every tab's details, its name asked of
            // the main thread among them, made each step slow and the steps pile up.
            // Parked and shown again alike: a tab's place in the panes is the same either way, and
            // reading every tab again at each such switch held the strip back a fifth of a second.
            match before,next with
            | Split a,Split b when not refreshNeeded && SplitTree.sameShape (SplitView.root a) (SplitView.root b) -> layoutChangedEvent.Trigger()
            | (Split a | Parked a),(Split b | Parked b) when not refreshNeeded && SplitTree.sameShape (SplitView.root a) (SplitView.root b) ->
                this.updateSplitChrome()
                layoutChangedEvent.Trigger()
            | _ -> this.refreshLayoutTabs(?anchor=anchor)
            this.saveSplitProps()

    /// Runs a command for the window on top, or for `current` when the caller knows better.
    member this.execute(command:SplitCommand, ?current:IntPtr, ?keepFrame:bool, ?parkedLayouts:SplitLayout list) = this.withUpdate(fun () ->
        if not this.isEmpty && not isDestroyed.value then
            // A command is the user's: the layout is theirs now, not the restart's.
            splitFromProps <- false
            match command with
            | ToggleFill -> this.toggleFill()
            | _ ->
                let current = defaultArg current this.topWindow
                let wasSplit = this.isSplit
                if not wasSplit && not(defaultArg keepFrame false) then this.saveTopWindowPlacement()
                // Each pane gets at least the size its window lets itself be sized to, the ratios
                // moved as far as that takes. Asked again at every step of a divider drag, each
                // pane's app, busy resizing, held the group thread up to the timeout per step.
                (match command with SetRatio _ -> () | _ -> paneLeastCache <- Map.empty)
                let least = this.paneLeast
                let frame = this.layoutFrame
                let fitsAll (tree:SplitTree) =
                    SplitGeometry.fits this.splitGap (Dpi.scale SplitMetrics.minPane) frame tree &&
                    SplitGeometry.fitsPanes this.splitGap least frame tree
                let mutable next =
                    match SplitView.apply current command groupLayout with
                    | Split s -> Split {s with tree=SplitGeometry.fitToPanes this.splitGap least frame s.tree}
                    | other -> other
                let previousOthers = otherSplits
                let mutable newOthers = otherSplits
                parkedLayouts |> Option.iter(fun saved ->
                    let pruned = saved |> List.choose(fun s -> SplitView.prune this.windows.contains (Parked s) |> SplitView.layoutOf)
                    // Deleting another split in the editor must not collapse the split currently on screen.
                    let pruned =
                        match next,groupLayout with
                        | GroupLayout.Single,Split active ->
                            let activeSet = SplitView.windows active |> Set.ofList
                            match pruned |> List.tryFind(fun s -> SplitView.windows s |> Set.ofList = activeSet) with
                            | Some keep ->
                                next <- Split {keep with tree=SplitGeometry.fitToPanes this.splitGap least frame keep.tree}
                                pruned |> List.filter(fun s -> s<>keep)
                            | None -> pruned
                        | _ -> pruned
                    let members = SplitView.paneOrder next |> Set.ofList
                    newOthers <- pruned |> List.filter(fun s -> SplitView.windows s |> List.forall(members.Contains >> not)))
                // A layout that no longer fits, the group made smaller since, still takes commands.
                let fitsNow = match groupLayout with Split s -> fitsAll s.tree | _ -> true
                match next with
                | Split s when fitsNow && not(fitsAll s.tree) ->
                    // A ratio or axis that does not fit is ignored; a split that cannot start says so.
                    if not wasSplit then Notice.remind (tr Strings.TabMenu.split) (tr Strings.TabMenu.splitFailed)
                | _ ->
                    let keep = match command with EndSplit keep -> keep | _ -> None
                    (match next with GroupLayout.Single -> splitRestore <- None | _ -> ())
                    // A divider dragged is already where the user put it.
                    (match command with SetRatio _ -> () | _ -> this.beginTransition(groupLayout,next,current,?focus=keep))
                    let creating =
                        match groupLayout,command with
                        | (GroupLayout.Single | Parked _),(DropInto _ | SplitWith _ | NewEmptyPane _) -> true
                        | _ -> false
                    let incoming =
                        match command,groupLayout with
                        | ReplaceLayout(Some s),(Split previous | Parked previous) ->
                            SplitView.windows s |> List.forall(fun h -> not(SplitView.contains h previous))
                        | _ -> false
                    let othersChanged = parkedLayouts.IsSome && newOthers<>previousOthers
                    if parkedLayouts.IsSome then otherSplits <- newOthers
                    this.setLayout(next,?focus=keep,retain=(creating || (incoming && parkedLayouts.IsNone)),?anchor=(if creating then Some current else None),forceRefresh=othersChanged)
                    let activate hwnd =
                        if hwnd<>this.os.foreground.hwnd && this.windows.contains hwnd then this.tabActivate(Tab(hwnd),false)
                    match next with
                    | Split s -> SplitView.focusedWindow s |> Option.iter activate
                    | _ -> keep |> Option.iter activate)

    /// A dragged tab dropped into a pane beside the tab shown, joining the group first if it is
    /// not a member. The frame is read before it joins: it comes put away off screen by its drag
    /// and, activated by it, as the top window, which the frame was read from after. The split
    /// was laid out off screen then, and the dropped window seemed to vanish.
    member this.dropTab(hwnd:IntPtr, drop:LayoutDrop, partner:IntPtr) = this.withUpdate(fun () ->
        if not this.isEmpty && not isDestroyed.value then
            // The pair is the dropped tab and the window shown: a drag takes its tab out of the
            // group, so the pane left fills the group and is the one shown when the tab comes back.
            let top = this.topWindow
            let partner = if top<>hwnd && this.windows.contains top then top else partner
            // The frame comes from the partner only once it is the window shown, in place: a
            // tab behind waits pane-sized, and a window still being placed is where it was.
            let frame =
                if this.isSplit then None
                else
                    if this.windows.contains partner && partner=this.topWindow && FollowerPlacement.queue.isWindowIdle(placementOwner,partner) then
                        this.saveWindowPlacement partner
                    placement.value
            if not(this.windows.contains hwnd) then
                this.addWindow(hwnd,false)
                this.joinedByHand()
            frame |> Option.iter(fun saved -> placement.set(Some saved))
            this.execute(SplitView.dropCommand hwnd drop,current=partner,keepFrame=frame.IsSome))

    /// A shortcut asks for the list of windows to put beside the tab in front: the strip shows
    /// it, as it does for the tab menu.
    member this.requestPick(axis:SplitAxis, side:Side) =
        if not this.isEmpty && not isDestroyed.value then pickRequestedEvent.Trigger(axis,side)
    member _.pickRequested = pickRequestedEvent.Publish

    /// A tab menu command from outside: what the group itself keeps is done here; what the strip
    /// owns (renaming, closing, sorting) is asked of it, as a pick is.
    member this.run(command:GroupCommand) =
        if not isDestroyed.value then
            match command with
            | ActivateTabAt index -> this.activateIndex(index,true)
            | ResetTabName hwnd -> if this.windows.contains hwnd then this.setTabName(hwnd,None)
            | SetTabIconLayouts(windows,layout) ->
                let current = windows |> List.filter this.windows.contains
                if not current.IsEmpty then
                    Services.program.setTabIconLayouts(current,layout)
                    current |> List.iter this.setTabInfo
            | SetActiveTabIcon path -> if not this.isEmpty then this.setTabIcon(this.topWindow,path)
            | SetTabIcon(hwnd,path) -> if this.windows.contains hwnd then this.setTabIcon(hwnd,path)
            | SetTabColor(hwnd,color) -> if this.windows.contains hwnd then this.setTabColor(hwnd,color)
            | SetTabPinned(hwnd,pinned) -> if this.windows.contains hwnd then this.setTabPinned(hwnd,pinned)
            | SetStackStyle(hwnd,style) -> if this.windows.contains hwnd then this.ts.setStackStyle(Tab hwnd,style)
            | ToggleStackByApp -> this.ts.toggleStackByApp()
            | UseGlobalStacking -> this.ts.restoreStackByApp None
            | MoveTab(hwnd,places) when this.ts.hasStacks ->
                this.ts.stackMoveOrder(Tab hwnd,places)
                |> Option.iter(fun order -> this.ts.withUpdate(fun () -> this.run(SetTabOrder order)))
            | MoveTab(hwnd,places) ->
                StripOrder.moveIndex PinnedTabs.contains this.lorder.list hwnd places
                |> Option.iter(fun target -> this.ts.moveTab(Tab hwnd,target))
            | PlaceNewTabAfter(hwnd,anchor) ->
                // Only an explicit New tab inherits a manual stack. Passive app placement just sets the order.
                this.ts.withUpdate(fun () ->
                    this.run(PlaceTabAfter(hwnd,anchor))
                    this.ts.editStack(AddToStack([Tab hwnd],Tab anchor)) |> ignore)
            | PlaceTabAfter(hwnd,anchor) ->
                let order = this.lorder.list
                match List.tryFindIndex ((=) hwnd) order,List.tryFindIndex ((=) anchor) order with
                | Some index,Some at when not (PinnedTabs.contains hwnd) ->
                    let pinned = order |> List.filter PinnedTabs.contains |> List.length
                    let target = max pinned (if index<at then at else at+1)
                    if target<>index then this.ts.moveTab(Tab(hwnd),target)
                | _ -> ()
            | SetTabOrder wanted ->
                StripOrder.arrange PinnedTabs.contains this.lorder.list wanted
                |> List.iteri(fun index hwnd -> if this.lorder.list.[index]<>hwnd then this.ts.moveTab(Tab(hwnd),index))
                this.arrangeSplits(None)
            | ToggleGroupTopmost -> this.alwaysOnTop <- not topmostChosen
            | SetGroupBorderWidth width -> this.setBorder (Some {(currentBorder()) with width=width})
            | SetGroupBorderRadius radius -> this.setBorder (Some {(currentBorder()) with radius=radius})
            | SetGroupBorderColor color -> this.setBorder (Some {(currentBorder()) with color=color})
            | ToggleGroupBorder -> this.setBorder (Some ((currentBorder()).withVisibility (not (borderEnabled()))))
            | ToggleBorderActiveOnly ->
                let style = currentBorder()
                this.setBorder (Some {style with activeOnly=not style.activeOnly})
            | ToggleBorderTabs ->
                let style = currentBorder()
                this.setBorder (Some {style with includeTabs=not style.includeTabs})
            | SetGroupBorderOpacity opacity -> this.setBorder (Some {(currentBorder()) with opacity=opacity})
            | SetGroupBorder style -> this.setBorder (Some style)
            | UseGlobalBorder -> this.setBorder None
            | ToggleIconsOnly -> this.isIconOnly <- not this.isIconOnly
            | ToggleKeepWindowSizes -> if this.canChangeWindowBehavior then this.keepWindowSizes <- not this.keepWindowSizes
            | ToggleInactiveOffScreen -> if this.canChangeWindowBehavior then this.transparentMode <- not this.transparentMode
            | UseGlobalInactiveOffScreen -> this.transparentMode <- Services.settings.getValue "keepInactiveOffScreen" :?> bool
            | UseGlobalIcons -> this.ts.restoreIcons None
            | UseGlobalWidth -> this.ts.restoreWidth None
            | UseGlobalAutoHide -> this.bb.clear "autoHideMode"
            | UseGlobalTaskbar -> Services.desktop.restartGroup(this.hwnd,None)
            | SetGroupColumnWidth width -> this.ts.columnWidth <- width
            | UseGlobalDock -> this.ts.restoreDock None
            | UseGlobalAlignment -> this.ts.restoreAlignment([],None)
            | SetTabDock dock -> this.ts.dock <- dock
            // The tabs' direction in view, as the tab menu's alignment items set.
            | SetTabAlignment alignment -> this.chooseAlignment(alignment,zorderCell.value.tryHead |> Option.defaultValue IntPtr.Zero)
            | SetAutoHide mode -> this.bb.write("autoHideMode",mode)
            | RenameTab _ | CloseOtherTabs _ | CloseTabsAfter _ | CloseAppTabs _ | CloseAllTabs | SortTabs | AddExistingWindow -> commandRequestedEvent.Trigger(command)
    member _.commandRequested = commandRequestedEvent.Publish

    /// A pane window coming to the front focuses its side; another tab parks the pair.
    /// A tab clicked over the panes, or a pane's tab clicked to bring them back: the cover with
    /// no steps, up before the window is activated where the click comes through `tabActivate`.
    member private this.onActivated(hwnd) =
        if this.windows.contains hwnd then
            let next = activation hwnd
            if next<>groupLayout && not coverAhead then this.beginTransition(groupLayout,next,hwnd,focus=hwnd,durationMs=SplitTransition.ClickMs)
            coverAhead <- false
            this.setLayout(next,focus=hwnd,retain=(next<>groupLayout && List.exists (SplitView.contains hwnd) otherSplits))

    /// Losing a pane window: its neighbour takes its room, and the last other pane fills the frame.
    member private this.onRemoved(hwnd) =
        staleFrames.Remove(hwnd) |> ignore
        refreshing.Remove(hwnd) |> ignore
        match groupLayout with
        | Split s when SplitView.contains hwnd s ->
            splitRestore <- None
            match SplitView.onRemoved hwnd groupLayout with
            | Split next ->
                this.beginTransition(groupLayout,Split next,this.topWindow,gone=hwnd)
                this.setLayout(Split next)
            | _ ->
                let survivor =
                    SplitView.windows s |> List.tryFind(fun window -> window<>hwnd && this.windows.contains window && isOpen window)
                    |> Option.orElse(this.lorder.list |> List.tryFind(fun window -> window<>hwnd && isOpen window))
                this.beginTransition(groupLayout,GroupLayout.Single,this.topWindow,?focus=survivor,gone=hwnd)
                this.setLayout(GroupLayout.Single,?focus=survivor)
                // A drop can arrive before the placement worker raises the surviving pane.
                survivor |> Option.iter(fun h -> this.setZorder(zorderCell.value.where((<>) h).prepend h))
        | Parked s when SplitView.contains hwnd s ->
            groupLayout <- promote (SplitView.onRemoved hwnd groupLayout)
            this.refreshLayoutTabs()
            this.saveSplitProps()
        | _ when List.exists (SplitView.contains hwnd) otherSplits ->
            otherSplits <- otherSplits |> List.choose(fun s -> SplitView.onRemoved hwnd (Parked s) |> SplitView.layoutOf)
            this.refreshLayoutTabs()
            this.saveSplitProps()
        | _ -> ()

    /// The split fills the work area, or goes back to the frame it had.
    member private this.toggleFill() =
        match groupLayout with
        | Split s ->
            splitMove <- None
            let frame =
                match splitRestore with
                | Some restore ->
                    splitRestore <- None
                    restore
                | None ->
                    let current = this.layoutFrame
                    splitRestore <- Some current
                    SplitView.focusedWindow s |> Option.bind Mon.fromHwnd |> Option.map(fun monitor -> monitor.workRect) |> Option.defaultValue current
            this.setFrame frame
            this.applyLayout()
        | _ -> ()

    /// The frame follows a pane moved natively; a resize changes the frame or the ratio.
    member private this.followPane(source,initial:Rect,startFrame:Rect,startTree:SplitTree,s:SplitLayout,actual:Rect) =
        SplitView.pathOf source s |> Option.iter(fun path ->
            if not(this.followSide(path,initial,startFrame,startTree,s,actual)) then this.leaveSplitNative source)

    /// One pane, a window or an empty one, moved or sized from `initial`: a move carries the
    /// whole frame, a resize changes the frame at an outer edge and a split's ratio at a seam.
    /// Worked out from the frame and tree at the start of the drag at every step: from the
    /// ratios of the step before, meant for a frame already grown, the other panes drifted.
    /// False when the layout cannot take the new size.
    member private this.followSide(path:PanePath,initial:Rect,startFrame:Rect,startTree:SplitTree,s:SplitLayout,actual:Rect) =
        if actual.size=initial.size then
            splitRestore <- None
            this.setFrame(startFrame.move(actual.x-initial.x,actual.y-initial.y))
            this.applyLayout()
            true
        else
            let frame,tree = SplitGeometry.resizePane path initial actual this.splitGap startFrame startTree
            let next = {s with tree=tree}
            if SplitGeometry.fits this.splitGap (Dpi.scale SplitMetrics.minPane) frame tree then
                splitRestore <- None
                groupLayout <- Split next
                this.setFrame frame
                this.applyLayout()
                true
            else false

    /// A pane went where the layout cannot follow: the group keeps that window's own frame.
    member private this.leaveSplitNative(hwnd) =
        groupLayout <- promote GroupLayout.Single
        splitMove <- None
        liveResize <- false
        splitPending <- false
        splitSettleTimer.Stop()
        splitRestore <- None
        this.windows.items.iter(fun window -> FollowerPlacement.queue.cancel(placementOwner,window))
        this.setZorder(zorderCell.value.where((<>) hwnd).prepend hwnd)
        this.refreshLayoutTabs()
        this.saveSplitProps()
        this.saveTopWindowPlacement()
        this.adjustChildWindows()

    /// The split kept on its windows, saved as it changes and cleared as it ends. Not for a
    /// few seconds after it was restored from them: the windows still to arrive were saved with
    /// the whole layout, which a save of the part present would spoil.
    member private this.saveSplitProps() =
        if not(splitFromProps && splitRestoreClock.ElapsedMilliseconds<5000L) then
            splitFromProps <- false
            let entries = SplitPersistence.entriesFor (allLayouts())
            let frame = this.layoutFrame
            for hwnd,pane in entries do WindowSplitLayout.save hwnd pane frame
            let saved = entries |> List.map fst |> Set.ofList
            for hwnd in this.windows.items.list do
                if not(saved.Contains hwnd) then WindowSplitLayout.clear hwnd

    /// A window arriving with a place in a split its windows remembered: the layout those present
    /// remember together comes back, and grows as the rest arrive.
    member private this.restoreSplitProps(hwnd) =
        match WindowSplitLayout.read hwnd with
        | Some(_,frame) when groupLayout=GroupLayout.Single || splitFromProps ->
            let saved =
                this.windows.items.list |> List.choose(fun member' ->
                    WindowSplitLayout.read member' |> Option.filter(fun (_,at) -> at=frame) |> Option.map(fun (pane,_) -> member',pane))
            match SplitPersistence.rebuildAll saved with
            | [] -> ()
            | restored ->
                splitFromProps <- true
                splitRestoreClock.Restart()
                this.restoreLayouts(restored,frame)
        | _ -> ()

    /// The split as a workspace keeps it: parked or shown, its frame, and each pane window's place.
    member this.savedSplit =
        match groupLayout with
        | GroupLayout.Single -> None
        | Split _ | Parked _ -> Some((match groupLayout with Parked _ -> true | _ -> false),this.layoutFrame,SplitPersistence.entriesFor (allLayouts()))

    member this.landSplit(layout:SplitLayout, frame:Rect) = this.withUpdate(fun () ->
        if not frame.isEmpty then this.setFrame frame
        match SplitView.prune this.windows.contains (Split layout) with
        | Split pruned ->
            let next = Split {pruned with tree=SplitGeometry.fitToPanes this.splitGap this.paneLeast frame pruned.tree}
            groupLayout <- next
            this.applyLayout()
            this.refreshLayoutTabs()
            this.saveSplitProps()
        | _ -> ())

    /// A rebuilt group takes over the old one's layout once its members have arrived.
    member this.restoreLayout(next:GroupLayout, frame:Rect) = this.restoreLayouts([next],frame)

    member this.restoreLayouts(saved:GroupLayout list, frame:Rect) = this.withUpdate(fun () ->
        match saved |> List.map (SplitView.prune this.windows.contains) |> List.filter ((<>) GroupLayout.Single) with
        | [] -> ()
        | pruned::rest ->
            otherSplits <- rest |> List.choose SplitView.layoutOf
            if not frame.isEmpty then this.setFrame frame
            groupLayout <- pruned
            (match pruned with Split _ -> this.applyLayout() | _ -> ())
            this.refreshLayoutTabs())

    /// Where the group's windows are, for previews: nothing is saved for a group that has not
    /// been on screen since WindowTabs started, minimized from the start, say.
    member this.previewArea : Rect =
        let saved = this.placementBounds
        match zorderCell.value.tryHead with
        | Some top when saved.size.isEmptyArea ->
            let window = this.os.windowFromHwnd(top)
            if window.isMinimized then window.placement.rcNormalPosition else window.bounds
        | _ -> saved

    member private this.isTop(hwnd) = zorderCell.value.tryFind(isMinimized >> not) = Some(hwnd)

    member this.startOnScreen device = initialScreen <- Some device

    /// Seed the shared frame once. A later move by the user must always win.
    member private this.placeInitialFrame hwnd device =
        match placement.value, Screen.AllScreens |> Array.tryFind(fun screen -> screen.DeviceName=device) with
        | Some(bounds,wp,visible),Some target ->
            let source = Screen.FromRectangle(visible.Rectangle)
            if source.DeviceName<>device then
                let dest = target.WorkingArea.Rect
                let fit (area:Rect) (frame:Rect) =
                    let w,h = min frame.width area.width,min frame.height area.height
                    let x = max area.left (min (area.right-w) frame.x)
                    let y = max area.top (min (area.bottom-h) frame.y)
                    Rect(Pt(x,y),Sz(w,h))
                // WINDOWPLACEMENT uses workspace coordinates, without taskbar offsets.
                let normal = wp.rcNormalPosition
                let restore = Screen.FromRectangle(normal.Rectangle).Bounds
                let dx,dy = target.Bounds.Left,target.Bounds.Top
                let area = Rect(Pt(dx,dy),dest.size)
                let moved = fit area (normal.move(dx-restore.Left,dy-restore.Top))
                let next = {wp with rcNormalPosition=moved}
                if wp.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED then
                    placement.set(Some(dest.move(-1,-1),next,dest))
                else
                    let frame = fit dest (visible.move(dest.left-source.WorkingArea.Left,dest.top-source.WorkingArea.Top))
                    let outer = Rect(bounds.location.add(Pt(frame.x-visible.x,frame.y-visible.y)),
                                     Sz(frame.width+bounds.width-visible.width,frame.height+bounds.height-visible.height))
                    // Fixed-size windows skip shared alignment. Move without resizing or activating.
                    if this.keepSizes then IndependentWindowParking.move hwnd outer.location |> ignore
                    placement.set(Some(outer,next,frame))
        | _ -> ()

    member private this.saveTopWindowPlacement() = this.saveWindowPlacement zorderCell.value.head

    /// Foreground and restore completion can observe a new frame before its location event.
    member private this.reconcileTopWindowPlacement() =
        let aligning = FollowerPlacement.queue.isWindowBusyWith(placementOwner,this.topWindow,fun (_,request) ->
            match request with AlignWindow _ -> true | _ -> false)
        if not aligning then
            let previous = placement.value
            this.saveTopWindowPlacement()
            if placement.value<>previous then this.adjustChildWindows()

    /// The group's frame from one of its windows.
    member private this.saveWindowPlacement(hwnd:IntPtr) =
        let window = this.os.windowFromHwnd(hwnd)
        let dpi = Dpi.forMonitor window.hwnd
        if dpi <> Dpi.value() then
            // EXPERIMENTAL (ScaleChangeRefresh): moved maximized to a monitor of another scale,
            // the tabs behind went with it and are refreshed as they come in front.
            if placement.value.IsSome && window.isMaximized && ScaleChangeRefresh.applies then
                for other in zorderCell.value.where((<>) hwnd).list do staleFrames.Add other |> ignore
            Dpi.set dpi
            appearanceSnapshot <- logicalAppearance.scaled
            this.ts.setTabAppearance(appearanceSnapshot)
            geometryChangedEvent.Trigger()
        if  not this.isSplit && not splitMerging && window.isMinimized.not &&
            this.os.isOnScreen(window.bounds)
            then
            // Maximized, a window's rect reaches past the screen by its invisible frame: the
            // monitor's work area stands for it. The followers are moved to that a pixel up and
            // left, as ever; what is seen is the work area itself. Shifted with them, the tab
            // shown faded out a pixel off and a split from a maximized window left a pixel of
            // desktop along its right and bottom.
            let workArea = if window.isMaximized then Mon.fromHwnd(window.hwnd).map(fun mon -> mon.workRect) else None
            let bounds = workArea.map(fun area -> area.move(-1,-1)).def(window.bounds)
            let visible =
                match workArea with
                | Some area -> area
                | None ->
                    let seen = window.visibleBounds
                    if not seen.isEmpty && bounds.Rectangle.Contains seen.Rectangle then seen else bounds
            placement.set(Some(bounds, window.placement, visible))
            // Parked panes come back at the frame the group has now.
            (match groupLayout with Parked _ -> this.saveSplitProps() | _ -> ())
            if enableSuperBar && window.needsMinimizeAnchor then this.checkNativeZorder()

    member this.prepareMinimizeAnchor hwnd =
        if FollowerPlacement.queue.isWindowIdle(placementOwner,hwnd) && this.os.windowFromHwnd(hwnd).needsMinimizeAnchor then
            FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.prepareMinimizeRequest hwnd)
            reconcilePlacementState <- true
            this.finishPlacementReconciliation()
           
    member private this.adjustWindowPlacement(hwnd) =
        this.placeWindow(hwnd,this.parkInactive,this.keepSizes)

    member private this.placeWindow(hwnd,park,keep) =
        let changingMinimizeState =
            match requestedMinimizeStates.TryGetValue(hwnd) with
            | true,expected -> this.os.windowFromHwnd(hwnd).isMinimized<>expected && FollowerPlacement.isChangingMinimizeState placementOwner hwnd
            | _ -> false
        // A tab carried in is placed once it is let go.
        if heldByDrag=Some hwnd then ()
        elif this.isSplit then this.applyLayout()
        elif park && not this.isEmpty && hwnd<>this.topWindow then
            let front = this.os.windowFromHwnd this.topWindow
            if not front.isMinimized then
                FollowerPlacement.queue.cancel(placementOwner,hwnd,whenValue=(fun (_,request) -> match request with AlignWindow _ -> true | _ -> false))
                let follower = this.os.windowFromHwnd hwnd
                if keepWindowSizesChosen then IndependentWindowParking.parkInPlace follower
                else
                    // Only a row above the window needs room for itself there.
                    let stripAbove = if this.ts.isVertical || this.ts.dock=TabDockBottom then 0 else max 0 (this.tabAppearance.tabHeight - this.tabAppearance.tabHeightOffset)
                    IndependentWindowParking.returnPoint stripAbove front follower |> Option.iter (IndependentWindowParking.park follower)
        elif keep then
            FollowerPlacement.queue.cancel(placementOwner,hwnd,whenValue=(fun (_,request) -> match request with AlignWindow _ -> true | _ -> false))
        elif placement.value.IsSome && not changingMinimizeState then
            let bounds,wp,visible = placement.value.Value
            let below = zorderCell.value.tryHead |> Option.filter((<>) hwnd)
            let request = FollowerPlacement.alignFrameRequest hwnd bounds visible wp below
            FollowerPlacement.queue.submit(placementOwner,hwnd,request)
            // Maximize/snap can hide or cover the owned strip after its early events.
            reconcilePlacementState <- true
            this.finishPlacementReconciliation()

    /// Minimizing or restoring, as Windows does it window by window.
    member this.isChangingMinimizeState = reconcileMinimizeState || pendingMinimizeStates.Count>0

    /// Active minimize or restore placement queued on the worker pool.
    member this.isMinimizingInFlight = reconcileMinimizeState && not restoringMinimizeState
    member this.isRestoringInFlight = reconcileMinimizeState && restoringMinimizeState

    /// True briefly after an external (non-taskbar-button) restore from minimized so a follow-up
    /// SC_RESTORE from Win+D, Win+Shift+M or Explorer does not immediately minimize the group back down.
    member this.wasRecentlyExternallyRestored =
        lastExternalRestoredAt |> Option.exists(fun at -> transitionClock.ElapsedMilliseconds - at < 150L)

    /// Brief debounce right after a restore starts to ignore duplicate SC_RESTORE delivery.
    member this.isRestoreDebouncing =
        lastRestoreStartedAt |> Option.exists(fun at -> transitionClock.ElapsedMilliseconds - at < 50L)

    member this.isPlacementIdle = FollowerPlacement.queue.isIdle(placementOwner) && not reconcileMinimizeState && not reconcilePlacementState && not splitPending && not emptyReveal
                     
    member this.setTabIcon(hwnd,path) = this.setTabIcons([hwnd],path)

    member this.setTabIcons(windows,path) =
        let current = List.filter this.windows.contains windows
        if not current.IsEmpty then
            Services.program.setTabIcons(current,path)
            this.ts.withUpdate(fun () ->
                for hwnd in current do
                    tabIconCache.remove hwnd
                    this.setTabInfo(hwnd))

    member this.setTabColor(hwnd,color) = this.setTabColors [hwnd,color]

    /// A live colour preview can touch many windows on every pointer move. Save once and paint once.
    member this.setTabColors changes =
        let current = changes |> List.filter(fun (hwnd,_) -> this.windows.contains hwnd)
        if not current.IsEmpty then
            Services.program.setTabColorOverrides current
            match current with
            | [hwnd,_] -> this.refreshTabColor hwnd
            | _ -> this.ts.withUpdate this.refreshTabColors

    member this.refreshTabName hwnd =
        if this.windows.contains hwnd then
            this.setTabInfo(hwnd)
            this.followTitleColor hwnd

    member this.setTabName(hwnd,name) =
        Services.program.setWindowNameOverride(hwnd, name)
        this.refreshTabName hwnd

    /// Pinned, the tab goes after the other pinned ones; unpinned, first after them.
    member this.setTabPinned(hwnd,pinned) = this.setTabsPinned([hwnd],pinned)

    member this.setTabsPinned(windows,pinned) =
        let changed = windows |> List.filter(fun hwnd -> this.windows.contains hwnd && PinnedTabs.contains hwnd<>pinned)
        for hwnd in changed do
            PinnedTabs.set hwnd pinned
            this.setTabInfo(hwnd)
        if not changed.IsEmpty then this.keepPinnedFirst()

    member private this.keepPinnedFirst() =
        PinnedTabs.ordered PinnedTabs.contains this.lorder.list |> List.iteri(fun index hwnd ->
            if this.lorder.list.[index]<>hwnd then this.ts.moveTab(Tab(hwnd),index))

    member this.isMaximized = isMaximizedExport :> ICellOutput<bool>
    member this.isMoving = isMovingExport :> ICellOutput<bool>
    member _.timeSinceMove = if sinceMove.IsRunning then Some sinceMove.ElapsedMilliseconds else None

    member this.isMouseOver = this.ts.isMouseOver

    member this.isDragging = isDraggingExport :> ICellOutput<bool>

    member this.flashTab(tab, flash) =
        flashEvent.Trigger(tab, flash)
        this.ts.setTabBgColor(tab, if flash then Some(this.tabAppearance.tabFlashBgColor) else None)

    /// Windows can signal attention when several launching apps compete for focus.
    /// Each multi-item template run owns a fresh group. Other tabs stay responsive.
    member this.quietTemplateStart hwnd =
        templateAttention.Start hwnd
        // Windows may already be flashing the native button before discovery claims the window.
        Win32Helper.FlashWindow(hwnd,FlashWindowExFlags.FLASHW_STOP,0)
        if this.ts.attentionColor(Tab hwnd).IsSome then this.flashTab(Tab hwnd,false)
    member _.finishTemplateLaunch() =
        templateAttention.Finish transitionClock.ElapsedMilliseconds
        if DebugLog.enabled then DebugLog.write "Template launch finished"
    member _.isTemplateStarting hwnd = templateAttention.Starting hwnd
        
    member private this.suppressStartupFlash hwnd =
        if not (templateAttention.Suppress(hwnd,transitionClock.ElapsedMilliseconds)) then false else
        if this.windows.contains(hwnd) then Win32Helper.FlashWindow(hwnd,FlashWindowExFlags.FLASHW_STOP,0)
        true

    member private this.suppressBulkFlash hwnd =
        if not (ShowDesktopCoordinator.shouldSuppressFlash()) then false else
        if this.windows.contains(hwnd) then Win32Helper.FlashWindow(hwnd,FlashWindowExFlags.FLASHW_STOP,0)
        true

    member this.shellEvents(hwnd, evt) =
        // The shell hook runs on the group STA. A queued callback can run after
        // the launch has finished, so discard startup flashes at receipt too.
        match evt with
        | ShellEvent.HSHELL_REDRAW ->
            // Read the latest icon once per burst. A flash between redraws must still clear.
            if pendingRedraw<>Some hwnd then
                pendingRedraw <- Some hwnd
                this.dispatchShellEvent(hwnd,evt)
        | ShellEvent.HSHELL_FLASH
        | ShellEvent.HSHELL_WINDOWACTIVATED
        | ShellEvent.HSHELL_RUDEAPPACTIVATED ->
            pendingRedraw <- None
            if evt=ShellEvent.HSHELL_FLASH && (this.suppressStartupFlash hwnd || this.suppressBulkFlash hwnd) then
                if DebugLog.enabled then DebugLog.writef "Startup or bulk attention suppressed: hwnd=%A" hwnd
            else this.dispatchShellEvent(hwnd,evt)
        | _ -> ()

    member private this.dispatchShellEvent(hwnd, evt) = this.invokeAsync <| fun() ->
        match evt with
        | ShellEvent.HSHELL_FLASH ->
            // A launch can claim the tab between receipt and dispatch.
            if this.windows.contains(hwnd) &&
               this.windows.count > 1 && not (this.suppressStartupFlash hwnd) && not (this.suppressBulkFlash hwnd) then
                if DebugLog.enabled then DebugLog.writef "Tab attention shown: hwnd=%A" hwnd
                this.flashTab(Tab(hwnd), true)
        | ShellEvent.HSHELL_REDRAW ->
            if pendingRedraw=Some hwnd then pendingRedraw <- None
            if this.windows.contains(hwnd) then
                this.flashTab(Tab(hwnd), false)
                iconCache.get(hwnd,force=true) |> ignore
                this.setTabInfo(hwnd)
        | ShellEvent.HSHELL_WINDOWACTIVATED 
        | ShellEvent.HSHELL_RUDEAPPACTIVATED ->
            if this.windows.contains(hwnd) then
                this.saveZorder()
                this.setTabInfo(hwnd)
        | _ -> ()
        

    /// In a split the moved pane leads and the other follows; a single layout hides the followers.
    /// DWM's visible bounds may trail GetWindowRect during a translation. Keep
    /// the initial resize margins until the window changes size or is released.
    member private this.nativeCaptionFrame(hwnd:IntPtr) =
        match nativeCaption with
        | Some(owner,raw,visible,_) when owner=hwnd && moveFrameCell.value.IsSome && this.isTop(hwnd) ->
            let current = this.os.windowFromHwnd(hwnd).bounds
            if current.size<>raw.size then None
            else Some(Rect(visible.location.add(current.location.sub raw.location),visible.size))
        | _ -> None

    member this.onEnterMoveSize(?source:IntPtr) =
        stopNativeCaption()
        sinceMove.Reset()
        inMoveSize.set(true)
        match groupLayout with
        | Split s ->
            let source = defaultArg source this.os.foreground.hwnd
            if SplitView.contains source s then
                splitMove <- Some(source,this.os.windowFromHwnd(source).visibleBounds,this.layoutFrame,s.tree)
                this.beginLive()
        | _ ->
            this.hideChildWindows()
            zorderCell.value.tryHead |> Option.iter(fun top ->
                let window = this.os.windowFromHwnd(top)
                let visible = window.visibleBounds
                moveSize <- if window.isMaximized then None else Some visible.size
                moveFrameCell.set(Some visible)
                if not captionMoving && this.ts.isUnified && moveSize.IsSome then
                    // Listen on the group's STA during the gesture. The shared desktop
                    // route still handles normal placement and the final reconciliation.
                    let raw = window.bounds
                    let hook = window.setWinEventHook WinEvent.EVENT_OBJECT_LOCATIONCHANGE (fun () ->
                        this.nativeCaptionFrame(top) |> Option.iter this.ts.followNativeCaption)
                    nativeCaption <- Some(top,raw,visible,hook))
        this.updateIsVisible()

    member this.onExitMoveSize() =
        stopNativeCaption()
        captionMoving <- false
        // The drag restores its row after the receiving group has finished joining.
        this.releaseParkedFrame()
        // A resize cleared the moving frame already and needs no reveal after release.
        if moveFrameCell.value.IsSome then sinceMove.Restart()
        inMoveSize.set(false)
        this.flushTitleColors()
        moveFrameCell.set(None)
        moveSize <- None
        // The final location notification may still be queued behind MOVESIZEEND.
        splitMove |> Option.iter(fun (source,initial,frame,startTree) ->
            match groupLayout with
            | Split s ->
                let window = this.os.windowFromHwnd(source)
                if not window.isMaximized && not window.isMinimized then this.followPane(source,initial,frame,startTree,s,window.visibleBounds)
            | _ -> ())
        splitMove <- None
        // Every window, the tabs behind included, goes back into place below.
        liveResize <- false
        this.saveTopWindowPlacement()
        this.adjustChildWindows()
        this.updateIsVisible()
        this.syncGroupFrameOrder()

    /// Opening a link can raise an existing browser window without changing keyboard focus.
    /// Each member on that app thread hears the same notice on the group STA.
    member private this.onMemberOrderChanged tid =
        let canFollow() =
            not isDestroyed.value && groupLayout=GroupLayout.Single && this.windows.count>1 &&
            not (inMoveSize.value || isDraggingCell.value || heldByDrag.IsSome) &&
            not reconcilePlacementState && not this.isChangingMinimizeState && restoreOrderTimers.Count=0
        if canFollow() && pendingOrderThreads.Add tid then
            this.invokeAsync(fun () ->
                pendingOrderThreads.Remove tid |> ignore
                if canFollow() && this.isPlacementIdle && not (ShowDesktopCoordinator.isBulkTransition()) then
                    let members = this.windows
                    let mutable front = IntPtr.Zero
                    WinUserApi.EnumWindows(WNDENUMPROC(fun hwnd _ ->
                        if members.contains hwnd then front <- hwnd
                        front=IntPtr.Zero),IntPtr.Zero) |> ignore
                    // An ordinary window can rise without requesting activation. A tool window
                    // marked NOACTIVATE can rise just by resizing and should not select itself.
                    if front<>IntPtr.Zero && front<>this.topWindow && Win32Helper.GetWindowThreadId(front)=tid &&
                       this.ownsWindow front && isOpen front && isOpen this.topWindow &&
                       not (this.os.windowFromHwnd(front).hasStyleEx WindowsExtendedStyles.WS_EX_NOACTIVATE) &&
                       not (IndependentWindowParking.parked front || WindowCloaking.IsCloaked front || zorderCell.value.any isMinimized) then
                        this.setZorder(zorderCell.value.where((<>) front).prepend front))

    member this.main(hwnd, evt) =
        let location = evt = WinEvent.EVENT_OBJECT_LOCATIONCHANGE
        let post = not location || lock locationGate (fun () ->
            Interlocked.Increment(&nativePlacementVersion) |> ignore
            pendingLocations.Add(hwnd))
        if post then
            this.invokeAsync(fun () ->
                if location then lock locationGate (fun () -> pendingLocations.Remove(hwnd) |> ignore)
                // The window may have joined another group while this notice was queued.
                let routed = location || evt=WinEvent.EVENT_OBJECT_NAMECHANGE
                if not isDestroyed.value && (not routed || this.windows.contains hwnd) && not (this.isRefreshing(hwnd,evt)) then
                    this.handleWindowEvent(hwnd,evt)
                    if location then this.checkNativeZorder())

    /// EXPERIMENTAL (ScaleChangeRefresh): a tab moved maximized to a monitor of another scale is
    /// minimized and maximized again, without the animation, as it comes in front; the only
    /// change that made it draw.
    member private this.refreshFrame(hwnd:IntPtr) =
        let window = this.os.windowFromHwnd(hwnd)
        if window.isMaximized then
            refreshing.[hwnd] <- transitionClock.ElapsedMilliseconds+1000L
            window.dwmSetAttribute 3 1
            WinUserApi.ShowWindowAsync(hwnd,ShowWindowCommands.SW_SHOWMINNOACTIVE) |> ignore
            WinUserApi.ShowWindowAsync(hwnd,ShowWindowCommands.SW_SHOWMAXIMIZED) |> ignore
            // Its animations back once the window has done both.
            let timer = new System.Windows.Forms.Timer(Interval=500)
            timer.Tick.Add(fun _ ->
                timer.Stop()
                timer.Dispose()
                if WinUserApi.IsWindow(hwnd) then window.dwmSetAttribute 3 0)
            timer.Start()

    /// A refreshed tab minimizing and maximizing: the group stays as it is.
    member private this.isRefreshing(hwnd:IntPtr,evt) =
        match refreshing.TryGetValue(hwnd) with
        | true,until when transitionClock.ElapsedMilliseconds<until ->
            evt=WinEvent.EVENT_SYSTEM_MINIMIZESTART || evt=WinEvent.EVENT_SYSTEM_MINIMIZEEND || evt=WinEvent.EVENT_OBJECT_LOCATIONCHANGE
        | true,_ -> refreshing.Remove(hwnd) |> ignore; false
        | _ -> false

    member private this.handleWindowEvent(hwnd,evt) =
        // These native events announce the start of a transition. A group STA
        // can receive them before the source's IsIconic state has changed.
        let minimizeEvent = evt=WinEvent.EVENT_SYSTEM_MINIMIZESTART || evt=WinEvent.EVENT_SYSTEM_MINIMIZEEND
        if minimizeEvent then pendingMinimizeStates.Remove(hwnd) |> ignore
        let minimizeReady =
            if minimizeEvent && this.windows.contains(hwnd) then
                let expected = evt=WinEvent.EVENT_SYSTEM_MINIMIZESTART
                if this.os.windowFromHwnd(hwnd).isMinimized=expected then true
                else
                    pendingMinimizeStates.[hwnd] <- expected,transitionClock.ElapsedMilliseconds+1000L
                    minimizeStateTimer.Start()
                    false
            else true
        // Acknowledge our own propagated events instead of reissuing the group
        // operation. An older event cannot reverse a newer request still in flight.
        let propagated =
            if minimizeEvent then
                match requestedMinimizeStates.TryGetValue(hwnd) with
                | true,expected ->
                    let observed = evt=WinEvent.EVENT_SYSTEM_MINIMIZESTART
                    if expected=observed then
                        if minimizeReady then requestedMinimizeStates.Remove(hwnd) |> ignore
                        true
                    elif reconcileMinimizeState || FollowerPlacement.isChangingMinimizeState placementOwner hwnd then true
                    else requestedMinimizeStates.Remove(hwnd) |> ignore; false
                | _ -> false
            else false
        match evt with
        | WinEvent.EVENT_SYSTEM_MINIMIZESTART -> 
            // Queued notifications may be overtaken by a fast restore.
            if minimizeReady && this.windows.contains(hwnd) && this.os.windowFromHwnd(hwnd).isMinimized then
                this.os.windowFromHwnd(hwnd).parkIfMinimized()
                if not propagated && not this.isRestoringInFlight && not (ShowDesktopCoordinator.isBulkRestoring()) then
                    this.reclaimLeftTab(hwnd)
                    let needsMinimized = zorderCell.value.any <| fun hwnd -> this.os.windowFromHwnd(hwnd).isMinimized.not
                    if needsMinimized then
                        if ShowDesktopCoordinator.isBulkMinimizing() then
                            minimizedFrom <- zorderCell.value.tryHead
                            this.minimizeAll()
                        else
                            minimizedFrom <- Some hwnd
                            this.minimizeAll()
                            this.os.setZorder(zorderCell.value.moveToEnd((=)hwnd))
                this.updateIsVisible()
        //this happens when a window is restored from minimize
        | WinEvent.EVENT_SYSTEM_MINIMIZEEND ->
            if minimizeReady && this.windows.contains(hwnd) && this.os.windowFromHwnd(hwnd).isMinimized.not then
                if ShowDesktopCoordinator.isBulkRestoring() then
                    if not propagated && not this.isMinimizingInFlight && not this.isRestoringInFlight then
                        let needsRestore = zorderCell.value.any <| fun hwnd -> this.os.windowFromHwnd(hwnd).isMinimized
                        if needsRestore then
                            externalRestorePending <- true
                            lastExternalRestoredAt <- Some transitionClock.ElapsedMilliseconds
                            this.restoreAll()
                    if not (zorderCell.value.any isMinimized) then
                        this.restoreOrderIfIdle(zorderCell.value)
                        this.checkRestoredOrder(zorderCell.value)
                        if this.isSplit then this.applyLayout()
                elif not propagated && not this.isMinimizingInFlight && not this.isRestoringInFlight then
                    let needsRestore = zorderCell.value.any <| fun hwnd -> this.os.windowFromHwnd(hwnd).isMinimized
                    if needsRestore then
                        externalRestorePending <- true
                        lastExternalRestoredAt <- Some transitionClock.ElapsedMilliseconds
                        // Only promote the restored tab if it actually took foreground; when a
                        // background group restores (e.g. Win+D with another window in front),
                        // whichever tab finishes first must not replace the active tab.
                        if this.os.foreground.hwnd=hwnd then
                            this.setZorder(zorderCell.value.where((<>) hwnd).prepend hwnd)
                        this.restoreAll()
                this.updateIsVisible()
                if isVisibleCell.value then this.restoreTabStrip()
                //foreground status may have changed
                this.foreground <- this.os.foreground.hwnd
        | WinEvent.EVENT_OBJECT_REORDER ->
            this.saveZorder()
        | WinEvent.EVENT_OBJECT_NAMECHANGE ->
            if this.windows.contains(hwnd) then
                // Some windows fire name changes constantly as they are resized.
                if not inMoveSize.value then
                    if Win32Helper.GetClassName(hwnd)="CabinetWClass" then
                        iconCache.explorerNavigation(hwnd)
                    this.setTabInfo hwnd
                this.followTitleColor hwnd
        | WinEvent.EVENT_SYSTEM_MOVESIZESTART ->
            if this.isTop(hwnd) || (this.splitLayout |> Option.exists(SplitView.contains hwnd)) then
                this.onEnterMoveSize(hwnd)

        | WinEvent.EVENT_SYSTEM_MOVESIZEEND ->
            if this.isTop(hwnd) || (this.splitLayout |> Option.exists(SplitView.contains hwnd)) then
                this.onExitMoveSize()

        //this is here to detect transitions between maximized and
        //restored (both directions). MOVESIZE does not get triggered in this case
        //however, we need to be careful because some apps (Skype.exe) will trigger this
        //event when they loose focus, we don't want to automatically give them focus in this case
        //so make sure that the window HAD focus before reapplying it
        | WinEvent.EVENT_OBJECT_LOCATIONCHANGE ->
            match groupLayout with
            | Split s ->
                let window = this.os.windowFromHwnd(hwnd)
                let pane = SplitView.contains hwnd s
                if pane && window.isMaximized && (not splitPending || FollowerPlacement.queue.isIdle(placementOwner)) && not reconcileMinimizeState then
                    // Native maximize of a pane fills the work area with the whole split.
                    this.toggleFill()
                else
                    match splitMove with
                    | Some(source,initial,frame,startTree) when hwnd=source -> this.followPane(source,initial,frame,startTree,s,window.visibleBounds)
                    | None when pane && not splitPending && not reconcileMinimizeState && not window.isMinimized && FollowerPlacement.queue.isWindowIdle(placementOwner,hwnd) ->
                        // The application moved or sized itself: take its frame while the layout still fits.
                        // Not for a size a little off its pane: apps on a character grid round every
                        // size they are given, and following that rounding resized both panes again
                        // and again, a little smaller each time.
                        let expected = (SplitGeometry.paneRect this.splitGap this.layoutFrame s (SplitView.pathOf hwnd s).Value).Value
                        let actual = window.visibleBounds
                        let tolerance = Dpi.scale SplitMetrics.tolerance
                        let snap = Dpi.scale SplitMetrics.snap
                        if abs(actual.x-expected.x)>tolerance || abs(actual.y-expected.y)>tolerance || abs(actual.width-expected.width)>snap || abs(actual.height-expected.height)>snap then
                            this.followPane(hwnd,expected,this.layoutFrame,s.tree,s,actual)
                    | _ -> ()
            // Caption drags already placed the strip with the pointer. Queued locations
            // can trail it by a frame. Read back the real bounds on release.
            | _ when captionMoving && this.isTop(hwnd) -> ()
            | _ when this.isTop(hwnd) && inMoveSize.value && moveFrameCell.value.IsSome ->
                // Its tabs go along with it; the group's frame waits for the move's end. A resize
                // hides them as before: drawn again at every width, they held up each step.
                let window = this.os.windowFromHwnd(hwnd)
                let frame =
                    match this.nativeCaptionFrame(hwnd) with
                    | Some frame ->
                        this.ts.followNativeCaption(frame)
                        frame
                    | None -> window.visibleBounds
                match moveSize with
                | Some size when size<>frame.size && not window.isMaximized ->
                    stopNativeCaption()
                    moveFrameCell.set(None)
                    this.updateIsVisible()
                | _ when not window.isMinimized ->
                    // Still maximized, the window is yet to be restored for the move: its size
                    // is taken once it is.
                    if not window.isMaximized then moveSize <- Some frame.size
                    moveFrameCell.set(Some frame)
                    // Maximized as the move began, it is restored by it: its tabs, shown on it, are
                    // no longer those of a maximized window, which hide away.
                    isMaximizedExport.update()
                | _ -> ()
            | _ when this.isTop(hwnd) && inMoveSize.value.not ->
                //you can miss EVENT_SYSTEM_MOVESIZESTART events
                //when a window is created and is immediatly in move size, we subscribe
                //to the event too late (Chrome tab dragging is prime example)
                //could be solved by subscribing only once for MOVESIZESTART gobally for all hwnds
                //but instead, to keep it simple, we just check on all location changes if its in move size
                let window = this.os.windowFromHwnd(hwnd)
                if window.isInMoveSize then
                    this.onEnterMoveSize()
                elif not window.isMinimized && not reconcileMinimizeState && not (ShowDesktopCoordinator.isBulkTransition()) then
                    this.saveTopWindowPlacement()
                    this.adjustChildWindows()
                    this.foreground <- this.os.foreground.hwnd
                    isMaximizedExport.update()
                    // Maximized or restored, a window rises over a strip it does not own.
                    this.liftUnownedStrip hwnd
                    this.restoreTabStrip()
            | _ -> ()
        // The command palette in front over the group: none of the rest, which would follow a
        // closed tab or reorder the group for a foreground the group is not leaving.
        | WinEvent.EVENT_SYSTEM_FOREGROUND when ForegroundOverlays.contains hwnd -> ()
        | WinEvent.EVENT_SYSTEM_FOREGROUND ->
            // Activated some other way (Alt+Tab, its own window), an owned tab can stay under the
            // others in the same way as one activated from the strip. Not for an event that came
            // late, its window in front no more: raised over the strip, a pane left a moment ago
            // came up over the tabs, and they took turns.
            if this.windows.contains(hwnd) then
                let window = this.os.windowFromHwnd(hwnd)
                if window.isOwned && not window.isMinimized && this.os.foreground.hwnd=hwnd then window.raise()
                if not window.isMinimized then window.realignCompositionChild() |> ignore
                if staleFrames.Remove(hwnd) then this.refreshFrame hwnd
                // In front, a tab asking for attention has it, however it was brought there: by
                // its shortcut or the switcher as much as by a click, which clears it on its own.
                templateAttention.Acknowledge hwnd
                this.flashTab(Tab(hwnd), false)
            // Location events can accompany focus changes without a move (Notepad).
            // Reconciliation must respect the newly selected foreground window.
            this.foreground <- hwnd
            this.followClosedTab(this.os.foreground.hwnd)
            this.saveZorder()
            // Windows can hide an owned strip during minimize/restore after our last
            // update. Reconcile even when focus and tab order have not changed.
            if this.windows.contains(hwnd) then
                // Foreground can arrive before this tab has taken the group's maximized frame.
                this.reconcileTopWindowPlacement()
                this.updateIsVisible()
                if isVisibleCell.value then this.restoreTabStrip()
                else
                    // An app raised by a click comes over the divider and the empty pane, which are
                    // owned by nothing: its invisible resize border then took their edges.
                    this.keepPanesBelowStrip(this.topWindow)
                    this.syncGroupFrameOrder()
            this.ts.refreshShadow()
        | WinEvent.EVENT_OBJECT_HIDE | WinEvent.EVENT_OBJECT_DESTROY ->
            if evt=WinEvent.EVENT_OBJECT_HIDE && BatchDragWindows.isHidden hwnd then ()
            else
                if evt=WinEvent.EVENT_OBJECT_HIDE && this.windows.contains hwnd then
                    hiddenAt.[hwnd] <- transitionClock.ElapsedMilliseconds,this.forceOnCloseNow hwnd
                if evt=WinEvent.EVENT_OBJECT_DESTROY || not(isMinimized hwnd) then
                    this.onRemoved(hwnd)
                    closingEvent.Trigger hwnd
                this.reclaimLeftTab(hwnd)
                if lastActiveTab=Some hwnd then this.followClosedTab(this.os.foreground.hwnd)
        | WinEvent.EVENT_OBJECT_CLOAKED | WinEvent.EVENT_OBJECT_UNCLOAKED ->
            if this.windows.contains(hwnd) then
                this.updateIsVisible()
                cloakingChangedEvent.Trigger()
        | _ -> ()
      
    member this.addWindow(hwnd, withDelay, ?afterApp:string) =
        if not isDestroyed.value && not(this.windows.contains hwnd) then
            // The group's listeners publish the final stacking order. Keep the strip's
            // update open through that step so it paints the new tab only once.
            this.ts.withUpdate(fun () -> this.addWindowCore(hwnd,withDelay,afterApp))

    member private this.addWindowCore(hwnd,withDelay,afterApp) =
        this.withUpdate <| fun () ->
            if withDelay then System.Threading.Thread.Sleep(250)
            let restart = if this.restoringAfterRestart then GroupRestartState.read hwnd else None
            if this.windows.isEmpty && restart.IsSome then
                if GroupRestartState.topmost hwnd then topmostChosen <- true
                this.ts.restoreStackByApp (GroupRestartState.stackByApp hwnd)
            GroupRestartState.clear hwnd
            let window = this.os.windowFromHwnd(hwnd)
            if this.windows.isEmpty && not hasSavedTabLayout then
                match WindowTabLayout.read hwnd with
                | Some layout -> this.applyTabLayout layout
                // The app's tabs were dragged along their row before: its next group starts there.
                | None -> this.appPathOf hwnd |> Option.bind AppTabPositions.tryFind |> Option.iter(fun fraction -> this.ts.position <- Some fraction)
            if this.windows.isEmpty && GroupTopmost.marked hwnd then topmostChosen <- true
            if topmostChosen then GroupTopmost.pinAll [window]
            elif GroupTopmost.marked hwnd then GroupTopmost.release window
            FollowerPlacement.queue.claim(placementOwner,hwnd)
            this.setWindows(this.windows.add hwnd)
            let choice,style = WindowTabStack.read hwnd,WindowTabStack.style hwnd
            if choice.IsSome || style<>FollowStackSetting then
                if restart.IsSome || WindowGroupToken.read hwnd=Some this.groupToken then
                    this.ts.restoreStack(Tab hwnd,choice,style)
                else WindowTabStack.save hwnd None FollowStackSetting
            WindowGroupToken.save hwnd this.groupToken
            WindowGroupToken.saveMadeByHand hwnd isMadeByHand
            if prevTop.value.IsNone then
                prevTop.set(Some(hwnd))
                this.saveTopWindowPlacement()
                initialScreen |> Option.iter (this.placeInitialFrame hwnd)
                initialScreen <- None
            // Placed before its tab is read and drawn, some 30 to 50 ms: a window opening at its own
            // size stood that much longer before it took the group's. A split places its panes once
            // the tab is in, below.
            if not this.isSplit then this.adjustWindowPlacement(hwnd)
            let pid,tid = window.eventSource
            let events =
                [
                    WinEvent.EVENT_OBJECT_NAMECHANGE
                    WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                    WinEvent.EVENT_SYSTEM_MOVESIZESTART
                    WinEvent.EVENT_SYSTEM_MOVESIZEEND
                    WinEvent.EVENT_SYSTEM_MINIMIZESTART
                    WinEvent.EVENT_SYSTEM_MINIMIZEEND
                    WinEvent.EVENT_OBJECT_HIDE
                    if pid<>0 && tid<>0 then WinEvent.EVENT_OBJECT_REORDER
                    WinEvent.EVENT_OBJECT_DESTROY
                    WinEvent.EVENT_OBJECT_CLOAKED
                    WinEvent.EVENT_OBJECT_UNCLOAKED
                ]
            let notify evt =
                if evt=WinEvent.EVENT_OBJECT_REORDER then this.onMemberOrderChanged tid
                else this.main(hwnd,evt)
            let subscription =
                match threadEvents with
                | Some shared when pid<>0 && tid<>0 ->
                    let other = events |> List.filter(fun evt -> evt<>WinEvent.EVENT_OBJECT_LOCATIONCHANGE && evt<>WinEvent.EVENT_OBJECT_NAMECHANGE)
                    let hooks = new LifetimeScope(ignore)
                    try
                        hooks.Own(window.setWinEventHooksFrom (pid,tid) other notify) |> ignore
                        hooks.Own(shared.subscribe((pid,tid),hwnd,notify)) |> ignore
                        hooks :> IDisposable
                    with _ ->
                        (hooks :> IDisposable).Dispose()
                        reraise()
                | _ -> window.setWinEventHooksFrom (pid,tid) events notify
            hookCleanup.map(fun hooks -> hooks.add hwnd subscription)
            this.watchTitleColor (Services.settings.getValue "tabTitleColors" :?> TabTitleColor list) hwnd
            StartupTrace.measure "group.add.info" (fun () -> this.setTabInfo hwnd)
            StartupTrace.measure "group.add.strip" (fun () -> this.ts.addTab(Tab(hwnd)))
            // A pinned tab from another group joins the pinned ones; any other joins after them.
            this.keepPinnedFirst()
            // Read the strip here so two arrivals queued together follow each other. Keep a split intact.
            afterApp |> Option.iter(fun path ->
                this.lorder.list
                |> List.tryFindBack(fun other -> other<>hwnd && (this.appPathOf other |> Option.exists(AppIdentity.same path)))
                |> Option.iter(fun sibling ->
                    let anchor = findLayout sibling |> SplitView.paneOrder |> List.tryLast |> Option.defaultValue sibling
                    this.run(PlaceTabAfter(hwnd,anchor))))
            StartupTrace.measure "group.add.colors" this.refreshTabColors
            // Only a window that opens in the foreground has an opener. Windows found at
            // startup or dropped in the background then close like any other tab.
            let foreground = this.os.foreground.hwnd
            if foreground=hwnd then
                opener <- lastActiveTab |> Option.filter(fun owner -> owner<>hwnd && this.windows.contains(owner) && isOpen owner) |> Option.map(fun owner -> hwnd,owner)
            lastActiveTab <- TabNavigation.rememberActive this.lorder.list isOpen lastActiveTab foreground
            // Joining with the focus, as a tab dragged here has from its drag, a window from outside
            // the panes parks them, as choosing it does: placed as a tab behind, it waited under the
            // panes with the focus. A pane coming back with its place saved is put among them.
            if foreground=hwnd && heldByDrag<>Some hwnd && this.isSplit && (WindowSplitLayout.read hwnd).IsNone then
                this.onActivated(hwnd)
                this.setZorder(zorderCell.value.where((<>) hwnd).prepend hwnd)
            StartupTrace.measure "group.add.placement" (fun () -> this.adjustWindowPlacement(hwnd))
            // A tab only carried in keeps the layout of the group it came from until it is let go
            // here: carried on and out onto the desktop, its new group took this one's row.
            if hasSavedTabLayout && heldByDrag<>Some hwnd then WindowTabLayout.save hwnd this.tabLayout
            this.restoreSplitProps(hwnd)
            restart |> Option.iter(fun (rank,active,hide) ->
                this.restoredOrder <- this.restoredOrder.Add(hwnd,rank)
                if active then this.restoredActive <- Some hwnd
                hide |> Option.iter(fun value -> this.bb.write("autoHideMode",value))
                let order = this.lorder.list |> List.sortBy(fun hwnd -> this.restoredOrder.TryFind hwnd |> Option.defaultValue Int32.MaxValue)
                this.run(SetTabOrder order)
                this.restoredActive |> Option.filter this.windows.contains |> Option.iter(fun selected ->
                    this.setZorder(zorderCell.value.where((<>)selected).prepend selected)))
            StartupTrace.measure "group.add.notify" (fun () -> addedEvent.Trigger(hwnd))
            // A visible window joining a minimized group restores it, as restoring any tab does,
            // so closing that window shows the previous tab instead of minimizing the group again.
            let others = this.windows.items.where((<>) hwnd)
            // Not a tab only carried in: the group came up mid-drag over the windows passed.
            if not window.isMinimized && heldByDrag<>Some hwnd && not others.isEmpty && others.all isMinimized then
                this.setZorder(zorderCell.value.where((<>) hwnd).prepend hwnd)
                others.iter(fun other ->
                    requestedMinimizeStates.[other] <- false
                    FollowerPlacement.queue.submit(placementOwner,other,FollowerPlacement.restoreBelowRequest other hwnd))
                this.watchMinimizeCompletion()

    member this.removeWindow(hwnd) = this.removeWindowCore(hwnd,true)
    /// A tab carried out of the group: the tab behind it shows where the group is, not chosen and
    /// brought to the front over the windows the drag goes to.
    member this.removeDraggedWindow(hwnd) = this.removeWindowCore(hwnd,false)

    member private this.removeWindowCore(hwnd, chooseNext:bool) = this.withUpdate <| fun() ->
        IndependentWindowParking.restore hwnd
        // Discovery can detach and reattach the same HWND during startup.
        if not (templateAttention.Starting hwnd) then templateAttention.Acknowledge hwnd
        inputOwnership.Remove hwnd |> ignore
        if not isDestroyed.value && this.windows.contains(hwnd) then
            this.onRemoved(hwnd)
            WindowSplitLayout.clear hwnd
            captures.forget hwnd
            this.reclaimLeftTab(hwnd)
            let foreground = this.os.foreground.hwnd
            let next = TabNavigation.closeTarget this.lorder.list isOpen hwnd foreground lastActiveTab opener (this.leftOnClose hwnd)
            if opener |> Option.exists(fun (tab,owner) -> tab=hwnd || owner=hwnd) then opener <- None
            FollowerPlacement.queue.release(placementOwner,hwnd)
            //CASE 777 - chrome windows can close when you merge a single chrome tab
            //into another chrome group, need to exit the move/size and restore windows on screen in this case
            if inMoveSize.value then
                this.onExitMoveSize()
            if chooseNext then this.ts.removeTab(Tab(hwnd))
            else this.ts.removeDraggedTab(Tab(hwnd))
            tabColors <- tabColors.Remove hwnd
            titleMatchers <- titleMatchers.Remove hwnd
            titleColors <- titleColors.Remove hwnd
            pendingTitles <- pendingTitles.Remove hwnd
            this.setWindows(this.windows.remove hwnd)
            if not this.parkInactive then this.windows.items.iter IndependentWindowParking.restore
            hookCleanup.value.find(hwnd).Dispose()
            hookCleanup.map(fun hooks -> hooks.remove(hwnd))
            removedEvent.Trigger(hwnd)
            pendingMinimizeStates.Remove(hwnd) |> ignore
            requestedMinimizeStates.Remove(hwnd) |> ignore
            tabIconCache.remove hwnd
            iconCache.remove(hwnd)
            // The successor, not the current foreground: Windows may still show the tab it
            // activated itself while our selection is on its way.
            let successor =
                match followedClose with
                | Some(closed,target) when closed=hwnd -> Some target
                | _ -> next
            if lastActiveTab=Some hwnd then
                lastActiveTab <-
                    match successor with
                    | Some target -> Some target
                    | None -> if this.windows.contains(foreground) then Some foreground else None
            if previousActiveTab=Some hwnd then previousActiveTab <- None
            if followedClose |> Option.exists(fun (closed,_) -> closed=hwnd) then followedClose <- None
            elif chooseNext then
                next |> Option.iter(fun target ->
                    let force = this.forceOnClose hwnd
                    // Let go before its window was destroyed, the tab was hidden by a Chromium
                    // browser closing it: brought up now, its successor lost the foreground again
                    // at the destruction, as it did when selected at the hide.
                    if this.isSettling hwnd then
                        settlingSuccessor |> Option.iter(fun (previous,_,_) -> if previous<>hwnd then hiddenAt.Remove previous |> ignore)
                        settlingSuccessor <- Some(hwnd,target,force)
                        hiddenCloseTimer.Start()
                    else this.activateSuccessor(target,force))
            if settlingSuccessor |> Option.forall(fun (closed,_,_) -> closed<>hwnd) then hiddenAt.Remove hwnd |> ignore
            this.releaseGroupTopmost hwnd

    /// Taskbar owner changes can restack a leaving window. Restore it after those changes,
    /// while it still belongs to us rather than a group that has already taken it over.
    member private this.releaseGroupTopmost hwnd =
        if topmostChosen && WindowGroupToken.read hwnd=Some this.groupToken then
            GroupTopmost.release (this.os.windowFromHwnd hwnd)

    /// The tab shown before `hwnd`, the one the foreground left for it, comes to the front, once
    /// `hwnd` has left the group by a drag. Nothing else is known to have been shown: a tab
    /// chosen over parked panes stacked every other tab under it in no particular order, so the
    /// window on top then was any of them.
    member this.showTabBefore(hwnd:IntPtr) =
        match leftTab with
        | Some(left,next,_) when next=hwnd && left<>hwnd && this.windows.contains left && isOpen left && not(isMinimized left) ->
            this.tabActivate(Tab left,false)
        | _ -> ()

    /// The foreground left this tab just before it closed or minimized: it is still the active tab.
    member private this.reclaimLeftTab(hwnd) =
        if lastActiveTab<>Some hwnd && (not(isOpen hwnd) || isMinimized hwnd) &&
           TabNavigation.leftJustBefore leftTab hwnd lastActiveTab transitionClock.ElapsedMilliseconds then
            lastActiveTab <- Some hwnd
            opener <- leftOpener
            leftTab <- None

    /// The group's last foreground event is still this tab, or the foreground left it for
    /// another application just before it closed: Windows chose that window for the close.
    member private this.leftOnClose(hwnd) =
        foregroundCell.value=hwnd || TabNavigation.leftGroupJustBefore leftGroup hwnd transitionClock.ElapsedMilliseconds

    /// Refused, the successor's taskbar button only flashes and the tab stays behind. As decided
    /// when the tab was hidden, too, since the foreground has moved on by its destruction.
    member private this.forceOnClose(hwnd) =
        (match hiddenAt.TryGetValue hwnd with | true,(_,force) -> force && not (isOpen hwnd) | _ -> false) || this.forceOnCloseNow hwnd

    member private this.forceOnCloseNow(hwnd) =
        this.leftOnClose hwnd && TabNavigation.forceOnClose foregroundCell.value leftGroupClosing hwnd

    /// Windows activates the previously used window when a tab closes, before discovery
    /// removes it. Select the successor as soon as the active tab is destroyed or loses the
    /// foreground, so the wrong tab shows as briefly as possible; hidden with its window still
    /// there, once the window is destroyed or the app has kept it for the grace.
    member private this.followClosedTab(foreground) =
        match lastActiveTab with
        | Some closed when followedClose |> Option.forall(fun (followed,_) -> followed<>closed) ->
            TabNavigation.closeTarget this.lorder.list isOpen closed foreground lastActiveTab opener (this.leftOnClose closed)
            |> Option.iter(fun target ->
                if this.isSettling closed then hiddenCloseTimer.Start()
                else
                    if target<>foreground then this.activateSuccessor(target,this.forceOnClose closed)
                    // Activation can be refused; a later foreground event or removal retries.
                    if this.os.foreground.hwnd=target then followedClose <- Some(closed,target))
        | _ -> ()

    /// Hidden with its window still there, and not kept past the grace (`TabNavigation.closeSettling`).
    member private this.isSettling(hwnd) =
        let hidden = match hiddenAt.TryGetValue hwnd with | true,(at,_) -> Some at | _ -> None
        TabNavigation.closeSettling hidden (WinUserApi.IsWindow hwnd) transitionClock.ElapsedMilliseconds

    /// A closed tab's window gone, or kept past the grace: the tab chosen to follow it comes up,
    /// whether the group still has the closed tab or has let it go already.
    member private this.settleClosedTab() =
        match settlingSuccessor with
        | Some(closed,target,force) when not (this.isSettling closed) ->
            settlingSuccessor <- None
            hiddenAt.Remove closed |> ignore
            if this.windows.contains target && isOpen target && this.os.foreground.hwnd<>target then
                this.activateSuccessor(target,force)
        | Some _ -> hiddenCloseTimer.Start()
        | None -> ()
        this.followClosedTab(this.os.foreground.hwnd)

    member this.activateIndex(index, force) =
        let nextTab = this.ts.lorder.tryAt(index)
        nextTab.iter <| fun(Tab(hwnd)) ->
            this.activate(hwnd,force,true,shortcut=true)

    /// A folded stack contributes only its displayed member. Number keys still use the full order.
    member internal this.navigationOrder = this.ts.visibleTabs |> List.map(fun (Tab hwnd) -> hwnd)

    /// Resolve focus before looking for a neighbour. Even the last window in the
    /// saved order can represent the first folded stack on the strip.
    member this.moveCurrentTab(right) =
        let before = this.lorder.list
        TabNavigation.currentTab before this.os.foreground.hwnd zorderCell.value.tryHead
        |> Option.iter(fun hwnd -> this.run(MoveTab(hwnd,if right then 1 else -1)))
        this.lorder.list<>before

    member this.switchWindow(next,force) =
        let order = this.navigationOrder
        if order.Length > 1 then
            // A second shortcut can arrive before the foreground WinEvent from
            // the previous activation. Navigate from the actual foreground HWND
            // instead of repeating/skipping a tab from the delayed snapshot.
            let foreground = this.os.foreground.hwnd
            TabNavigation.targetIndex order foreground zorderCell.value.tryHead next
            |> Option.iter(fun index -> this.activate(order.[index],force,true,shortcut=true))

    /// Back to the tab that was in front before this one; from there, the same key returns.
    /// The tab taken as active, and the one before it, as the tests see them.
    member _.activeTabs = lastActiveTab,previousActiveTab

    /// The tab Switch to last used tab goes to, if any: the tab before the one in front. The tab
    /// in front is the foreground when it is a tab, else the group's top window, as when the
    /// palette is in front.
    member this.lastUsedTab =
        let order = this.ts.lorder.list |> List.map(fun(Tab(hwnd)) -> hwnd)
        let foreground = this.os.foreground.hwnd
        let current = if List.contains foreground order then foreground else this.topWindow
        TabNavigation.lastActive order isOpen previousActiveTab current

    member this.switchToLastActive(force) =
        this.lastUsedTab |> Option.iter(fun target -> this.activate(target,force,true,shortcut=true))

    /// A plugin can retain its native owners until asynchronous shell registration finishes.
    member _.addExitPreparation(action:(unit -> unit) -> unit) = exitPreparations.Add action

    member private this.finishDestroy() =
        this.ts.destroy()
        shellHookWindow.value.iter <| fun d -> d.Dispose()
        winEventHandler.value.iter <| fun d -> d.Dispose()
        this.windows.items.iter this.releaseGroupTopmost
        exitedEvent.Trigger()
        (tabIconCache :> IDisposable).Dispose()
        (iconCache :> IDisposable).Dispose()
        (invoker :> IDisposable).Dispose()

    /// The tab in front, once it has painted: pictured for when it is behind again, its app no
    /// longer painting it there, as Chromium's and Electron's do not.
    member private this.captureFront() =
        captureTimer.Stop()
        let front = frontWindow
        if not isDestroyed.value && this.windows.contains front && captures.needsFrontCapture front then
            captures.shown front
            if not (this.os.windowFromHwnd(front).isMinimized) then
                // Explorer may still be showing the placeholder from the covered window.
                captures.refreshFront front (printWindow front) (fun () ->
                    this.invokeAsync(fun () ->
                        if not isDestroyed.value && this.windows.contains front then previewReadyEvent.Trigger front))

    member this.destroy() =
        if isDestroyed.value.not then
            let active = if this.isEmpty then IntPtr.Zero else this.topWindow
            let hide = Option.ofObj(this.bb.read<string>("autoHideMode",null))
            this.lorder.list |> List.iteri(fun rank hwnd -> GroupRestartState.save hwnd rank (hwnd=active) hide topmostChosen this.ts.stackByAppChoice)
            isDestroyed.set(true)
            stopNativeCaption()
            this.clearGroupFrame()
            this.windows.items.iter IndependentWindowParking.restore
            splitSettleTimer.Dispose()
            captureTimer.Dispose()
            hiddenCloseTimer.Dispose()
            nativeZorderTimer.Dispose()
            (captures :> IDisposable).Dispose()
            this.unwatchOrder()
            this.unwatchAppBars()
            for soon in [splitGuardSoon;stripLiftSoon] do soon |> Option.iter(fun soon -> (soon :> IDisposable).Dispose())
            transitionRelease.Dispose()
            // The chrome's thread disposes its windows and ends; nothing here waits for it.
            chromeInvoker |> Option.iter(fun invoker ->
                let dividers = splitDividers |> Map.toList |> List.map(snd >> fst)
                let panes = emptySplitPanes |> Map.toList |> List.map(snd >> fst)
                let backdrop = splitBackdrop
                let transition = splitTransition
                invoker.asyncInvoke(fun () ->
                    transition |> Option.iter(fun window -> window.close(); window.Dispose())
                    for window in dividers do window.Dispose()
                    for window in panes do window.Dispose()
                    backdrop |> Option.iter(fun window -> window.Dispose())
                    System.Windows.Forms.Application.ExitThread()))
            chromeInvoker <- None
            splitTransition <- None
            splitDividers <- Map.empty
            emptySplitPanes <- Map.empty
            splitBackdrop <- None
            let handles = emptyPaneHandles@(if backdropHandle<>IntPtr.Zero then [backdropHandle] else [])
            System.Threading.Volatile.Write(&emptyPaneHandles,[])
            System.Threading.Volatile.Write(&backdropHandle,IntPtr.Zero)
            for handle in handles do emptyPaneChangedEvent.Trigger(handle,IntPtr.Zero)
            placementCompletion |> Option.iter(fun subscription -> subscription.Dispose())
            placementCompletion <- None
            this.windows.items.iter(fun hwnd -> FollowerPlacement.queue.release(placementOwner,hwnd))
            lock locationGate (fun () -> pendingLocations.Clear())
            minimizeStateTimer.Dispose()
            for timer in restoreOrderTimers do timer.Dispose()
            restoreOrderTimers.Clear()
            pendingMinimizeStates.Clear()
            requestedMinimizeStates.Clear()
            restoringMinimizeState <- false
            externalRestorePending <- false
            lastExternalRestoredAt <- None
            lastRestoreStartedAt <- None
            hookCleanup.value.values.iter(fun hook -> hook.Dispose())
            hookCleanup.set(Map2())
            themeSubscription |> Option.iter (fun subscription -> subscription.Dispose())
            themeSubscription <- None
            let rec prepare index =
                if index=exitPreparations.Count then this.finishDestroy()
                else
                    let mutable completed = false
                    exitPreparations.[index](fun () -> invoker.asyncInvoke(fun () ->
                        if not completed then
                            completed <- true
                            prepare (index+1)))
            prepare 0

   

    /// Minimized, or about to be by a group minimize in progress.
    member private this.isMinimizing hwnd =
        isMinimized hwnd ||
        (match requestedMinimizeStates.TryGetValue(hwnd) with | true,minimized -> minimized | _ -> false)

    /// Skips windows already there with no request of ours in flight. The tab that started the
    /// change never acknowledges a request, and while it is queued that tab's next change looks like ours.
    member private this.needsMinimizeState minimized hwnd =
        isMinimized hwnd<>minimized || requestedMinimizeStates.ContainsKey hwnd

    member private this.watchMinimizeCompletion() =
        reconcileMinimizeState <- true
        this.finishPlacementReconciliation()

    member this.minimizeAll = fun() ->
        pendingFocusTab <- None
        restoringMinimizeState <- false
        externalRestorePending <- false
        lastExternalRestoredAt <- None
        lastRestoreStartedAt <- None
        minimizedFrom <- minimizedFrom |> Option.orElse zorderCell.value.tryHead
        zorderCell.value.reverse.where(this.needsMinimizeState true).iter <| fun hwnd ->
            requestedMinimizeStates.[hwnd] <- true
            FollowerPlacement.queue.submit(placementOwner,hwnd,FollowerPlacement.minimizeRequest hwnd true)
        this.watchMinimizeCompletion()
        
    member this.restoreAll = fun() ->
        restoringMinimizeState <- true
        lastRestoreStartedAt <- Some transitionClock.ElapsedMilliseconds
        // Keep every follower anchored below the active tab while restoring, even when all tabs start minimized.
        let top = zorderCell.value.tryHead
        zorderCell.value.where(this.needsMinimizeState false).iter <| fun hwnd ->
            requestedMinimizeStates.[hwnd] <- false
            let request =
                match top with
                | Some top when top<>hwnd -> FollowerPlacement.restoreBelowRequest hwnd top
                | _ -> FollowerPlacement.minimizeRequest hwnd false
            FollowerPlacement.queue.submit(placementOwner,hwnd,request)
        this.watchMinimizeCompletion()

    member this.reconcileAfterBulkRestore() =
        if not isDestroyed.value && not this.isEmpty then
            this.withUpdate(fun () ->
                this.updateIsVisible()
                if isVisibleCell.value && not this.isSplit && this.isPlacementIdle then
                    this.restoreOrderIfIdle(zorderCell.value))
            if isVisibleCell.value then
                this.restoreTabStrip()
        
    /// A plain switch to another tab, with no split shown: the window shown fades out over the
    /// one coming up (`SplitTransition.CrossFadeMs`). An app that stops painting while covered,
    /// as Chromium ones do, paints its background first when it comes up, and that blank showed
    /// for a tenth of a second. The image is of the window shown, live, cut to the group's frame.
    member private this.crossFadeTo(hwnd:IntPtr) =
        let shown = this.topWindow
        if SystemInformation.UIEffectsEnabled && not dragPause && not this.isSplit && shown<>hwnd &&
           this.windows.contains shown && isOpen shown && not(isMinimized shown) && not(isMinimized hwnd) && isVisibleCell.value then
            let window = this.os.windowFromHwnd shown
            let bounds,visible = window.bounds,window.visibleBounds
            let frame = this.layoutFrame
            let move = { hwnd=shown; from=frame; target=frame; fade=NoFade
                         border=Pt(visible.x-bounds.x,visible.y-bounds.y)
                         borderSize=Sz(bounds.width-visible.width,bounds.height-visible.height) }
            let dpi = Dpi.value()
            let strip = this.ts.hwnd
            let inset = this.transitionInset
            let shownNow =
                this.chrome.invoke(fun () ->
                    Dpi.set dpi
                    let fade = new SplitTransition(frame,[move],durationMs=SplitTransition.CrossFadeMs,crossFade=true,strip=strip,borderInset=inset)
                    fade.start())
            if shownNow then coversShown <- coversShown+1

    /// A window carried in by its tab joins out of sight; let go, or taken back out, it is not
    /// held any more. Let go in the strip, it is placed and comes to the front as the tab chosen.
    member this.holdForDrag(hwnd:IntPtr) = heldByDrag <- Some hwnd
    member this.isHeldByDrag(hwnd:IntPtr) = heldByDrag=Some hwnd
    member this.releaseDrag(hwnd:IntPtr, dropped:bool, ?landing:(Window -> Pt)) =
        if heldByDrag=Some hwnd then
            heldByDrag <- None
            if dropped && this.windows.contains hwnd && WinUserApi.IsWindow hwnd then
                if hasSavedTabLayout then WindowTabLayout.save hwnd this.tabLayout
                let window = this.os.windowFromHwnd hwnd
                let oldTop = this.topWindow
                let aboveTarget =
                    if oldTop=hwnd || this.windows.contains(this.os.foreground.hwnd) then None
                    else
                        let previous = (this.os.windowFromHwnd oldTop).prevZorder
                        Some(if previous.hwnd=this.ts.hwnd then previous.prevZorder.hwnd else previous.hwnd)
                // Aligning a shared-size tab as a follower would put it behind the tab it
                // replaces. Let activation choose the new top before taking the stacking anchor.
                let alignAfterActivation = oldTop<>hwnd && groupLayout=GroupLayout.Single && not this.parkInactive
                match landing with
                | Some place when this.keepSizes && placement.value.IsSome && not (window.isMaximized || window.isMinimized) ->
                    let origin = (place window).add(window.bounds.location.sub(window.visibleBounds.location))
                    IndependentWindowParking.restoreAt hwnd origin
                | _ -> if not alignAfterActivation then this.adjustWindowPlacement hwnd
                dragReleasedEvent.Trigger hwnd
                // Placement can already expose the dropped window. Fading the previous tab
                // over it here briefly brings that tab back after the drop.
                this.activate(hwnd,true,false,?aboveTarget=aboveTarget)
                if alignAfterActivation then this.adjustWindowPlacement hwnd
    member this.dragReleased = dragReleasedEvent.Publish

    /// The tab after a closed one. No fade: the window shown is the one Windows brought up for
    /// the close, not a tab the user was looking at, and it faded out over the successor for an
    /// eighth of a second, a second wrong tab after the first.
    member private this.activateSuccessor(hwnd, force) =
        if DebugLog.enabled then DebugLog.writef "Closed tab followed by %A (force %b), %A in front" hwnd force this.os.foreground.hwnd
        this.activate(hwnd,force,false)

    /// A secondary focus group presents its matching tab without taking keyboard focus.
    member this.presentTab(hwnd,active) =
        if this.windows.contains hwnd && not isDestroyed.value then
            if this.isRestoringInFlight then pendingFocusTab <- Some(hwnd,active)
            elif not (this.isMinimizingInFlight || isMinimized hwnd) then
                if active then this.activate(hwnd,true,false)
                else this.activate(hwnd,false,false,aboveTarget=WindowHandleTypes.HWND_TOP)

    member this.tabActivate(Tab(hwnd), force) = this.activate(hwnd,force,true)

    member private this.activate(hwnd, force, fade, ?shortcut:bool, ?aboveTarget:IntPtr) =
        if defaultArg shortcut false && zorderCell.value.tryHead<>Some hwnd then this.ts.prepareShortcutMove(Tab hwnd)
        else this.ts.cancelShortcutMove()
        let window = this.os.windowFromHwnd(hwnd)
        // Activating a parked maximized window can bring it back on screen immediately.
        // Exchange it with the outgoing tab before handing foreground to its application.
        // A shared-size follower may need a restore or maximize on the placement worker.
        // Start that work after activation so it cannot put the old tab back in front.
        let previous = zorderCell.value.tryHead
        if previous=Some hwnd || window.isMinimized || this.keepSizes ||
           (window.isMaximized && previous |> Option.exists(fun old -> this.os.windowFromHwnd(old).isMaximized)) then
            this.revealWindow previous hwnd
        // The cover goes up before the window comes to the front: raised first, a parked pane
        // showed at the group's size over the tab shown for a frame, and a tab clicked over the
        // panes rose pane-sized among them, before the layout followed.
        if this.windows.contains(hwnd) then
            let next = activation hwnd
            if next<>groupLayout then
                this.beginTransition(groupLayout,next,hwnd,focus=hwnd,durationMs=SplitTransition.ClickMs)
                coverAhead <- true
            elif groupLayout=GroupLayout.Single && fade && not (this.parkInactive || this.keepSizes) then this.crossFadeTo hwnd
        // The strip is owned by the top window and only follows a new top window once the
        // foreground event comes back through the group. Until then the activated window
        // covers it, which flashes whenever the tabs sit inside the title bar. Owned windows
        // are raised with their owner, so hand the strip over before activating.
        if this.windows.contains(hwnd) then this.setTsOwner(window)
        match aboveTarget with
        | Some above -> if above<>hwnd then window.insertAfter(above)
        | None ->
            window.setForegroundOrRestore(force)
            window.bringToTop()
        // Activated but still under the other tabs when its owner is a combined taskbar's preview;
        // only once it is in front, as a refused activation leaves the strip with the real top window.
        if this.os.foreground.hwnd=hwnd then window.raise()
        // Raised just now over a strip it does not own: the strip goes back over it at once.
        this.liftUnownedStrip hwnd
        // Taken as the active tab here, ahead of the foreground event, the tab left is still the
        // one to go back to: the event finds nothing changed. With no tab taken as active yet,
        // the one on top was the one left.
        if this.windows.contains(hwnd) then
            match lastActiveTab |> Option.orElse zorderCell.value.tryHead with
            | Some left when left<>hwnd -> previousActiveTab <- Some left
            | _ -> ()
        if this.os.foreground.hwnd=hwnd then lastActiveTab <- Some hwnd
        // The layout follows once the tab is in front: parking a split first re-placed every window
        // while the tab chosen was still under them, and a tab behind showed for a moment. Active,
        // or raised over the other tabs, the tab is the group's front window at once, in the same
        // update as the layout: the strip follows the front window, and seeing the layout change
        // first it went back to the pane, which the rising tab then covered.
        let top = this.inZorder(this.windows.items).tryHead
        let inFront = this.os.foreground.hwnd=hwnd || top=Some hwnd
        // The strip shows the tab as the one in front now, before the layout follows: told only
        // when the update below ended, the tab behind stayed lit for as long as the layout took,
        // a fifth of a second when a split parked or came back, and two tabs looked chosen.
        if inFront && this.windows.contains(hwnd) then
            this.ts.zorder <- zorderCell.value.where((<>) hwnd).prepend(hwnd).map(Tab)
        this.withUpdate(fun () ->
            if this.windows.contains(hwnd) then
                this.onActivated(hwnd)
                if inFront then
                    this.setZorder(zorderCell.value.where((<>) hwnd).prepend hwnd)
                    // A window carried by its title bar may already have focus. No new
                    // foreground event will correct a strip still sized for the old tab.
                    if this.keepSizes && this.topWindow=hwnd then this.saveWindowPlacement hwnd)
        if not inFront then
            this.ts.cancelShortcutMove()
            if this.parkInactive then
                zorderCell.value.tryHead |> Option.iter (this.revealWindow (Some hwnd))
                this.applyLayout()
            // Activation can be refused (foreground lock), and the strip then goes back to the real
            // top window. Windows can also take a moment to raise it, so that is only decided once
            // it has had the time: handed back at once, the strip went under the tab as it rose.
            let timer = new System.Windows.Forms.Timer(Interval=300)
            timer.Tick.Add(fun _ ->
                timer.Stop()
                timer.Dispose()
                if not isDestroyed.value && this.os.foreground.hwnd<>hwnd then
                    this.inZorder(this.windows.items).tryHead |> Option.iter(fun top ->
                        if top<>hwnd then this.setTsOwner(this.os.windowFromHwnd(top))))
            timer.Start()

    member this.onTabMoved(hwnd, index) = movedEvent.Trigger(hwnd, index)

    /// A tab dragged along the strip (`moved`). The panes' tabs stay a run of their own: a pane's
    /// tab dragged out of it takes its window out of the split, the last but one ending it, as
    /// dragging it out of the group would; another tab dropped among them goes after them. Parted,
    /// they still made a split, with nothing in the strip to show it.
    member this.onTabsReordered(moved:IntPtr) =
        for layout in allLayouts() do
            let s = (SplitView.layoutOf layout).Value
            let order = this.lorder.list
            let panes = SplitView.windows s |> List.filter(fun hwnd -> List.contains hwnd order)
            let indexOf hwnd = List.findIndex ((=) hwnd) order
            let together (windows:IntPtr list) =
                match windows |> List.map indexOf with
                | [] -> true
                | indices -> List.max indices-List.min indices+1=indices.Length
            if not (together panes) then
                if List.contains moved panes then
                    if layout=groupLayout then
                        SplitView.pathOf moved s |> Option.iter(fun path -> this.execute(ClosePane(Some path)))
                    else this.onRemoved moved
                else
                    // After the last of the panes' tabs: taken out first, it sat before that one.
                    let last = panes |> List.map indexOf |> List.max
                    this.ts.moveTab(Tab moved,last)
            if together panes && List.contains moved panes then this.onPaneTabsReordered(moved)

    /// The pair's tabs dragged into the other order swap the panes to match. Kept as they were,
    /// the tabs were put back in pane order at the next click, undoing the drag.
    member private this.onPaneTabsReordered(moved) =
        match SplitView.layoutOf (findLayout moved) with
        | Some s ->
            let order = this.lorder.list
            // A split of two pane windows whose tabs are the other way round.
            SplitTree.branches [] (SplitView.root s) |> List.tryPick(fun (path,branch) ->
                match branch.first,branch.second with
                | Leaf(Occupied a),Leaf(Occupied b) ->
                    match List.tryFindIndex ((=) a) order,List.tryFindIndex ((=) b) order with
                    | Some first,Some second when second<first -> Some path
                    | _ -> None
                | _ -> None)
            |> Option.iter(fun path -> this.executeForPane(moved,Swap(Some path)))
        | None -> ()

    /// A parked seam belongs to its own layout, even when a different split is visible.
    member this.executeForPane(hwnd,command) =
        match findLayout hwnd with
        | GroupLayout.Single -> ()
        | Parked s as parked when parked<>groupLayout ->
            match command with
            | EndSplit _ ->
                otherSplits <- List.filter ((<>) s) otherSplits
                this.refreshLayoutTabs()
                this.saveSplitProps()
            | FocusOther -> this.tabActivate(Tab hwnd,false)
            | Swap _ | ToggleAxis _ | Equalize _ | ClosePane _ | SetRatio _ ->
                this.withUpdate(fun () ->
                    let current =
                        if SplitView.contains hwnd s then hwnd
                        else SplitView.focusedWindow s |> Option.defaultValue hwnd
                    otherSplits <-
                        otherSplits |> List.collect(fun each ->
                            if each<>s then [each]
                            else
                                match SplitView.apply current command (Parked each) with
                                | Parked updated | Split updated -> [updated]
                                | GroupLayout.Single -> [])
                    this.refreshLayoutTabs()
                    this.saveSplitProps())
            | _ ->
                this.tabActivate(Tab hwnd,false)
                this.execute(command,current=hwnd)
        | _ -> this.execute(command,current=hwnd)

    member x.exited = exitedEvent.Publish
    member this.bounds = boundsExport :> ICellOutput<_>
    member this.previewBoundsChanged = previewBoundsExport.changed
    member this.previewReady = previewReadyEvent.Publish
    member this.placementSettled = placementSettledEvent.Publish
    member this.isForeground = isForegroundExport :> ICellOutput<_>
    member this.zorder = zorderExport :> ICellOutput<_>
    member this.added = addedEvent.Publish
    member this.moved = movedEvent.Publish
    member this.foregroundChanged = foregroundEvent.Publish
    member _.cloakingChanged = cloakingChangedEvent.Publish
    member this.tabInfoChanged = tabInfoChangedEvent.Publish
    member this.closing = closingEvent.Publish
    member this.flash = flashEvent.Publish
    member this.removed = removedEvent.Publish
    member this.lorder : List2<IntPtr> = this.ts.lorder.map(fun(Tab(hwnd)) -> hwnd)
