namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// Handles wheel and middle-button input at outer screen edges and outer screen corner
/// dwell triggers (from a lightweight 50ms main-STA timer, only active while a corner has an action).
type MouseTriggerInput() =
    let mutable hotCornerDelay = Services.settings.getValue("hotCornerDelay") :?> int
    let mutable table = Services.settings.getValue("mouseTriggers") :?> MouseTriggerTable
    let tracker = HotCornerTracker()
    let wheel = EdgeWheelDelta()
    let middle = EdgeMiddleClick()
    let cornerTimer = new Timer(Interval=50)
    let post action = (InvokerService.invoker :> IDispatcher).Post action
    let syncTimer() =
        if not table.corners.IsEmpty then
            if not cornerTimer.Enabled then cornerTimer.Start()
        else
            if cornerTimer.Enabled then cornerTimer.Stop()
            tracker.reset()
    let subscriptions = [
        Services.settings.notifyValue "hotCornerDelay" (fun value -> hotCornerDelay <- unbox value)
        Services.settings.notifyValue "mouseTriggers" (fun value -> table <- unbox value; wheel.reset(); syncTimer()) ]
    let screens() = Screen.AllScreens |> Array.map(fun s -> s.Bounds) |> List.ofArray
    let edgeAt x y =
        let scale = float(Dpi.forPoint x y)/96.0
        MouseTriggers.edgeAt (screens()) (max 2 (int(Math.Round(3.0*scale)))) x y
    let middleTarget x y =
        if FullScreenPause.isPaused() || Services.desktop.isDragging then None
        else edgeAt x y |> Option.bind(fun edge -> (MouseTriggers.edgeBinding table edge).middle |> Option.map(fun action -> edge,action))
    let anyButtonDown() =
        [VirtualKeyCodes.VK_LBUTTON;VirtualKeyCodes.VK_RBUTTON;0x04]
        |> List.exists(fun key -> WinUserApi.GetAsyncKeyState(key)<0s)

    do
        cornerTimer.Tick.Add(fun _ ->
            if table.corners.IsEmpty || FullScreenPause.isPaused() || Services.desktop.isDragging || anyButtonDown() then
                tracker.reset()
            else
                let pt = Cursor.Position
                let scale = float(Dpi.forPoint pt.X pt.Y)/96.0
                let size = max 4 (int(Math.Round(5.0*scale)))
                let leave = max 24 (int(Math.Round(32.0*scale)))
                match tracker.update (screens()) size leave hotCornerDelay pt.X pt.Y DateTime.UtcNow with
                | Some corner ->
                    MouseTriggers.cornerAction table corner |> Option.iter(fun action ->
                        DebugLog.writef "Hot corner %A: %s" corner (Commands.gestureActionText action)
                        GestureActionRunner.run action IntPtr.Zero)
                | None -> ())
        syncTimer()

    /// Whether edge scrolling should inspect wheel messages right now.
    member _.handlesWheel = table.edges |> Map.exists(fun _ binding -> binding.up.IsSome || binding.down.IsSome)
    member _.handlesMiddle = table.edges |> Map.exists(fun _ binding -> binding.middle.IsSome)
    member _.middlePending = middle.pending
    member _.middleDown(x,y) = middle.down(middleTarget x y)
    member _.middleUp(x,y) =
        middle.up(middleTarget x y) |> Option.iter(fun action -> post(fun () -> GestureActionRunner.run action IntPtr.Zero))

    /// Handles a low-level WM_MOUSEWHEEL event; returns true when consumed by an outer edge action.
    member _.handleWheel(x:int, y:int, mouseData:int) =
        if table.edges.IsEmpty || FullScreenPause.isPaused() || Services.desktop.isDragging then wheel.reset(); false
        else
            let delta = int16 ((mouseData >>> 16) &&& 0xFFFF)
            if delta=0s then false
            else
                match edgeAt x y with
                | Some edge ->
                    let binding = MouseTriggers.edgeBinding table edge
                    let action = if delta>0s then binding.up else binding.down
                    match action with
                    | Some act ->
                        for _ in 1..wheel.steps(edge,int delta) do
                            post(fun () -> GestureActionRunner.run act IntPtr.Zero)
                        true
                    | None -> wheel.reset(); false
                | None -> wheel.reset(); false

    interface IDisposable with
        member _.Dispose() =
            for subscription in subscriptions do subscription.Dispose()
            cornerTimer.Stop()
            cornerTimer.Dispose()
