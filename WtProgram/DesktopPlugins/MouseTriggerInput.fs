namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// A small, non-activating surface for the configured part of the outer monitor boundary.
module ScreenGestureCue =
    let at table screens scale band cornerSize (pt:Point) =
        let px n = max 1 (int(Math.Round(float n*scale)))
        screens |> List.tryFind(fun (r:Rectangle) -> r.Contains pt) |> Option.bind(fun r ->
            let arm,thin = px 15,px 3
            let corner = MouseTriggers.cornerAt screens cornerSize pt.X pt.Y |> Option.filter table.corners.ContainsKey
            match corner with
            | Some c ->
                let x = if c=CornerTopLeft || c=CornerBottomLeft then r.Left else r.Right-arm
                let y = if c=CornerTopLeft || c=CornerTopRight then r.Top else r.Bottom-arm
                Some(Rectangle(x,y,arm,arm),Some c)
            | None ->
                MouseTriggers.edgeAt screens band pt.X pt.Y |> Option.filter table.edges.ContainsKey |> Option.map(fun edge ->
                    let length = px 32
                    let along pos low high = max low (min (high-length) (pos-length/2))
                    let bounds =
                        match edge with
                        | EdgeTop | EdgeBottom ->
                            Rectangle(along pt.X r.Left r.Right,(if edge=EdgeTop then r.Top else r.Bottom-thin),length,thin)
                        | EdgeLeft | EdgeRight ->
                            Rectangle((if edge=EdgeLeft then r.Left else r.Right-thin),along pt.Y r.Top r.Bottom,thin,length)
                    bounds,None))

    let draw (g:Graphics) (size:Size) corner color =
        use brush = new SolidBrush(color)
        let w,h = size.Width,size.Height
        match corner with
        | None ->
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
            use capsule = DrawingPaths.rounded (RectangleF(0.0f,0.0f,float32 w,float32 h)) (float32(min w h)/2.0f)
            g.FillPath(brush,capsule)
        | Some c ->
            let t = max 2 (w/5)
            g.FillRectangle(brush,(if c=CornerTopLeft || c=CornerBottomLeft then 0 else w-t),0,t,h)
            g.FillRectangle(brush,0,(if c=CornerTopLeft || c=CornerTopRight then 0 else h-t),w,t)

type private ScreenGestureIndicator() =
    let window = lazy (OS().createWindow (fun msg -> msg.def()) WindowsStyles.WS_POPUP
                          (WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
                           WindowsExtendedStyles.WS_EX_TOPMOST ||| WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TRANSPARENT))
    let surface = new LayeredSurface()
    let mutable artwork = None
    let mutable shown = None
    member _.hide() =
        if shown.IsSome then WinUserApi.ShowWindow(window.Value.hwnd,ShowWindowCommands.SW_HIDE) |> ignore
        shown <- None
    member this.show(bounds:Rectangle,corner,opacity:byte,flash) =
        let color = (SettingsColors.current()).accent
        let color = if flash then Color.FromArgb((int color.R+510)/3,(int color.G+510)/3,(int color.B+510)/3) else color
        let image = bounds.Size,corner,color
        let redraw = artwork<>Some image
        if redraw then
            use bitmap = new Bitmap(bounds.Width,bounds.Height,Imaging.PixelFormat.Format32bppPArgb)
            use g = Graphics.FromImage bitmap
            ScreenGestureCue.draw g bitmap.Size corner color
            g.Flush()
            surface.Render(bitmap)
            artwork <- Some image
        let hwnd = window.Value.hwnd
        let displaced = Win32Helper.GetWindowRectangle(hwnd)<>bounds
        if redraw || displaced || shown<>Some(bounds,opacity) then
            if surface.TryUpdate(hwnd,bounds.Location,opacity) then
                // A monitor transition or the shell can reposition or cover the layered window.
                let flags = SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOOWNERZORDER ||| SetWindowPosFlags.SWP_SHOWWINDOW
                if WinUserApi.SetWindowPos(hwnd,WindowHandleTypes.HWND_TOPMOST,bounds.X,bounds.Y,bounds.Width,bounds.Height,flags) then
                    shown <- Some(bounds,opacity)
                else this.hide()
            else this.hide()
    interface IDisposable with
        member _.Dispose() =
            surface.Dispose()
            if window.IsValueCreated then (window.Value :?> IDisposable).Dispose()

/// The mouse hook wakes the main STA timer. Only a dwell or flash needs more
/// frames after the pointer stops moving.
type MouseTriggerInput(?pointerSource:unit -> Point, ?runScreen:GestureAction -> IntPtr -> unit, ?allowMiddle:int * int * IntPtr -> bool) =
    let allowed = defaultArg allowMiddle (fun _ -> true)
    let mutable globalPress : (GestureAction * IntPtr * Point) option = None
    let pointer = defaultArg pointerSource (fun () -> Cursor.Position)
    let runScreen = defaultArg runScreen GestureActionRunner.runScreen
    let mutable hotCornerDelay = Services.settings.getValue("hotCornerDelay") :?> int
    let mutable table = Services.settings.getValue("mouseTriggers") :?> MouseTriggerTable
    let tracker = HotCornerTracker()
    let buffer = EdgeTriggerBuffer()
    let wheel = EdgeWheelDelta()
    let middle = EdgeMiddleClick()
    let cue = new ScreenGestureIndicator()
    let activeMs,idleMs = 50,2000
    let cornerTimer = new Timer(Interval=activeMs)
    // Keep the first deadline through a burst of moves. The hook runs before
    // Windows updates Cursor.Position and must not enumerate monitors itself.
    let wake() =
        if cornerTimer.Enabled && cornerTimer.Interval<>activeMs then cornerTimer.Interval <- activeMs
    let post action = (InvokerService.invoker :> IDispatcher).Post action
    let mutable flashUntil = DateTime.MinValue
    let flash (now:DateTime) (bounds,corner) =
        flashUntil <- now.AddMilliseconds(170.0)
        cue.show(bounds,corner,255uy,true)
        wake()
    let syncTimer() =
        if table.corners.IsEmpty then tracker.reset()
        if not table.edges.IsEmpty || not table.corners.IsEmpty then
            cornerTimer.Interval <- activeMs
            if not cornerTimer.Enabled then cornerTimer.Start()
        else
            if cornerTimer.Enabled then cornerTimer.Stop()
            flashUntil <- DateTime.MinValue
            cue.hide()
    let subscriptions = [
        FullScreenPause.changes.Subscribe(fun _ -> wake())
        Services.settings.notifyValue "hotCornerDelay" (fun value -> hotCornerDelay <- unbox value; wake())
        Services.settings.notifyValue "mouseTriggers" (fun value -> table <- unbox value; buffer.reset(); wheel.reset(); syncTimer()) ]
    let screens() =
        Win32Helper.GetMonitorHandles()
        |> Array.map(fun monitor -> (Win32Helper.GetMonitorInfo monitor).rcMonitor.ToRectangle())
        |> Array.filter(fun r -> r.Width>0 && r.Height>0)
        |> List.ofArray
    let edgeAt x y =
        let scale = float(Dpi.forPoint x y)/96.0
        let displays = screens()
        let band = buffer.band displays scale x y
        MouseTriggers.edgeAt displays band x y |> Option.map(fun edge -> edge,displays,scale,band)
    let middleTarget x y =
        if FullScreenPause.isPaused() || Services.desktop.isDragging then None
        else edgeAt x y |> Option.bind(fun (edge,displays,scale,band) ->
            (MouseTriggers.edgeBinding table edge).middle |> Option.map(fun action -> (edge,action),(displays,scale,band)))
    let postEdge x y displays scale band action =
        let expected = GestureTargets.foreground()
        post(fun () ->
            if cornerTimer.Enabled then
                ScreenGestureCue.at {table with corners=Map.empty} displays scale band 1 (Point(x,y))
                |> Option.iter (flash DateTime.UtcNow)
            runScreen action expected)
    let anyButtonDown() =
        [VirtualKeyCodes.VK_LBUTTON;VirtualKeyCodes.VK_RBUTTON;0x04]
        |> List.exists(fun key -> WinUserApi.GetAsyncKeyState(key)<0s)

    do
        cornerTimer.Tick.Add(fun _ ->
            let pt = pointer()
            let scale = float(Dpi.forPoint pt.X pt.Y)/96.0
            let leave = max 24 (int(Math.Round(32.0*scale)))
            let mutable dwelling = false
            if FullScreenPause.isPaused() || Services.desktop.isDragging || anyButtonDown() then
                if not middle.pending then buffer.reset()
                tracker.pause leave pt.X pt.Y
                flashUntil <- DateTime.MinValue
                cue.hide()
            else
                let size = max 4 (int(Math.Round(5.0*scale)))
                let displays = screens()
                let band = buffer.band displays scale pt.X pt.Y
                let now = DateTime.UtcNow
                let target = ScreenGestureCue.at table displays scale band size pt
                let fired = if table.corners.IsEmpty then None else tracker.update displays size leave hotCornerDelay pt.X pt.Y now
                dwelling <- not tracker.hasFired && (target |> Option.exists(fun (_,corner) -> corner.IsSome))
                if now>=flashUntil then
                    match target with
                    | Some(bounds,corner) ->
                        let opacity = if corner.IsSome then byte (80.0+140.0*tracker.progress(hotCornerDelay,now)) else 175uy
                        cue.show(bounds,corner,opacity,false)
                    | None -> cue.hide()
                match fired with
                | Some corner ->
                    MouseTriggers.cornerAction table corner |> Option.iter(fun action ->
                        target |> Option.iter (flash now)
                        if DebugLog.enabled then DebugLog.writef "Hot corner %A: %s" corner (Commands.gestureActionText action)
                        runScreen action (GestureTargets.foreground()))
                | None -> ()
            if cornerTimer.Enabled then
                cornerTimer.Interval <- if dwelling || DateTime.UtcNow<flashUntil then activeMs else idleMs)
        syncTimer()

    member _.pointerChanged() = wake()

    /// Whether edge scrolling should inspect wheel messages right now.
    member _.handlesWheel = table.edges |> Map.exists(fun _ binding -> binding.up.IsSome || binding.down.IsSome)
    member _.handlesMiddle = table.globalMiddle.IsSome || table.edges |> Map.exists(fun _ binding -> binding.middle.IsSome)
    member _.middlePending = middle.pending || globalPress.IsSome
    member _.middleDown(x,y) =
        let target = middleTarget x y
        target |> Option.iter(fun ((edge,_),(displays,_,_)) -> buffer.claim displays x y edge)
        if middle.down(target |> Option.map fst) then true else
        match table.globalMiddle with
        | Some action when not (FullScreenPause.isPaused() || Services.desktop.isDragging) ->
            let target = GestureTargets.foreground()
            if not (allowed(x,y,target)) then false else
            globalPress <- Some(action,target,Point(x,y))
            true
        | _ -> false
    member _.middleUp(x,y) =
        match globalPress with
        | Some(action,expected,start) ->
            globalPress <- None
            let drag = SystemInformation.DragSize
            if abs(x-start.X)<=drag.Width/2 && abs(y-start.Y)<=drag.Height/2 &&
               table.globalMiddle=Some action && not (FullScreenPause.isPaused() || Services.desktop.isDragging) then
                post(fun () -> runScreen action expected)
        | None ->
            let target = middleTarget x y
            match middle.up(target |> Option.map fst),target with
            | Some action,Some(_, (displays,scale,band)) -> postEdge x y displays scale band action
            | _ -> buffer.reset()

    /// Handles a low-level WM_MOUSEWHEEL event; returns true when consumed by an outer edge action.
    member _.handleWheel(x:int, y:int, mouseData:int) =
        if table.edges.IsEmpty || FullScreenPause.isPaused() || Services.desktop.isDragging then wheel.reset(); false
        else
            let delta = int16 ((mouseData >>> 16) &&& 0xFFFF)
            if delta=0s then false
            else
                match edgeAt x y with
                | Some(edge,displays,scale,band) ->
                    let binding = MouseTriggers.edgeBinding table edge
                    let action = if delta>0s then binding.up else binding.down
                    match action with
                    | Some act ->
                        for _ in 1..wheel.steps(edge,int delta) do
                            buffer.claim displays x y edge
                            postEdge x y displays scale band act
                        true
                    | None -> wheel.reset(); false
                | None -> wheel.reset(); false

    interface IDisposable with
        member _.Dispose() =
            for subscription in subscriptions do subscription.Dispose()
            cornerTimer.Stop()
            cornerTimer.Dispose()
            (cue :> IDisposable).Dispose()
