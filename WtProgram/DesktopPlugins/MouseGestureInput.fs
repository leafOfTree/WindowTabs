namespace Bemo
open System
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms

/// Where a press of the right button is on its way to being a gesture.
type GesturePress =
    | Idle
    /// Kept from the app until it moves far enough to be a gesture, or stays still.
    | Pressed of start:Point * target:IntPtr * path:string
    | Drawing of target:IntPtr * path:string
    /// Given back to the app, with the release that follows.
    | Passed
    /// Given up by another button pressed while drawing: nothing runs, and the right button's
    /// release is kept from the app as the press was.
    | Cancelled

module GestureTargets =
    let allowsMiddle table pathFor root target =
        let eligible hwnd = hwnd=IntPtr.Zero || MouseGestures.enabledFor table (pathFor hwnd)
        eligible root && (root=target || eligible target)

    /// Whether one of WindowTabs' own windows takes gestures, by its styles: one with a title bar
    /// that can be activated, as Settings, where someone who has just turned gestures on tries
    /// them; not a tab strip, menu, popup or the hint, which have none or never take the focus.
    let ordinary (style:int64) (exStyle:int64) =
        let caption = int64 WindowsStyles.WS_CAPTION
        style &&& caption=caption &&
        exStyle &&& int64 WindowsExtendedStyles.WS_EX_TOOLWINDOW=0L &&
        exStyle &&& int64 WindowsExtendedStyles.WS_EX_NOACTIVATE=0L

    let foreground() =
        WinUserApi.GetAncestor(WinUserApi.GetForegroundWindow(),GetAncestorConstants.GA_ROOT)

    /// Resolve the app and its top-level window once, where the right button went down.
    let atPress hit pathFor table =
        let root = WinUserApi.GetAncestor(hit,GetAncestorConstants.GA_ROOT)
        let accepts hwnd className =
            match className with
            | "Shell_TrayWnd" | "Shell_SecondaryTrayWnd" -> false
            | "Progman" | "WorkerW" -> true
            | _ ->
                let style index = WinUserApi.GetWindowLong(hwnd,index).ToInt64()
                hwnd<>IntPtr.Zero &&
                (Win32Helper.GetWindowProcessId(hwnd)<>WinBaseApi.GetCurrentProcessId() ||
                 ordinary (style WindowLongFieldOffset.GWL_STYLE) (style WindowLongFieldOffset.GWL_EXSTYLE))
        let hitClass = Win32Helper.GetClassName root
        if not (accepts root hitClass) || (Control.FromHandle(hit) :? GesturePad) then None
        else
            // Explorer hosts the desktop too; folder navigation presets only belong to its windows.
            let scope =
                match hitClass with
                | "Progman" | "WorkerW" -> Some ""
                | _ -> Some(pathFor root) |> Option.filter(String.IsNullOrEmpty >> not)
            scope |> Option.filter(MouseGestures.takesPresses table) |> Option.map(fun path -> root,path)

/// Shared execution of a GestureAction (WindowTabs command, SendKeys sequence, or external program),
/// used by right-click mouse gestures, screen edge scroll, and hot corners.
module GestureActionRunner =
    let private send (inputs:INPUT[]) = int (WinUserApi.SendInput(inputs.Length,inputs,Marshal.SizeOf(typeof<INPUT>)))
    /// Keys in the hotkey control's encoding, each pressed and let go with its modifiers, one
    /// after another.
    let chordInputs fromAutoHotkey (held:(int * bool) list) (codes:int list) =
        let key marker vk up extended =
            let mutable keyboard = KEYBDINPUT()
            keyboard.wVk <- int16 vk
            keyboard.dwFlags <- (if up then SendInputConstants.KEYEVENTF_KEYUP else 0) ||| (if extended then SendInputConstants.KEYEVENTF_EXTENDEDKEY else 0)
            keyboard.dwExtraInfo <- marker
            let mutable union = MOUSEKEYBDHARDWAREINPUT()
            union.ki <- keyboard
            let mutable input = INPUT()
            input.``type`` <- 1
            input.mkhi <- union
            input
        let chordKey = key (IntPtr AltMenuMask.marker)
        let restore = key (IntPtr KeyGestureRouting.restoreModifierMarker)
        let switchAlt = key (IntPtr KeyGestureRouting.switchAltMarker)
        let destinationKey = if fromAutoHotkey then key KeyGestureRouting.remappedKeyMarker else chordKey
        let press code =
            let flags = (code >>> 8) &&& 0xFF
            let modifiers = [ if flags &&& 2<>0 then yield 0x11,false
                              if flags &&& 4<>0 then yield 0x12,false
                              if flags &&& 1<>0 then yield 0x10,false
                              if flags &&& 16<>0 then yield 0x5B,true ]
            let vk = code &&& 0xFF
            [| if vk<>0 then
                for modifier,ext in modifiers do yield chordKey modifier false ext
                yield destinationKey vk false (flags &&& 8<>0)
                yield destinationKey vk true (flags &&& 8<>0)
                for modifier,ext in List.rev modifiers do
                    if modifier=VirtualKeyCodes.VK_MENU && vk=VirtualKeyCodes.VK_TAB then
                        yield switchAlt modifier true ext
                    else yield chordKey modifier true ext |]
        [| for vk,extended in held do yield chordKey vk true extended
           for code in codes do yield! press code
           // Windows can silently remove a slow hook. Pair each restore in the batch
           // itself so losing the hook even halfway through cannot leave a key down.
           for vk,extended in List.rev held do yield restore vk false extended
           if held |> List.exists(fun (vk,_) -> List.contains vk [0x5B;0x5C;0xA4;0xA5]) then yield! AltMenuMask.inputs()
           for vk,extended in held do yield restore vk true extended |]
    let isolatedChordInputs isPressed fromAutoHotkey codes =
        let modifiers = [0xA0,false;0xA1,false;0xA2,false;0xA3,true;0xA4,false;0xA5,true;0x5B,true;0x5C,true]
        chordInputs fromAutoHotkey (modifiers |> List.filter(fun (vk,_) -> isPressed vk)) codes

    /// A short SendInput can stop after Ctrl down, even during a restore.
    /// Keep the original release markers and never replay a press.
    let sendChordInputs sendBatch (inputs:INPUT[]) =
        let sent = if inputs.Length=0 then 0 else sendBatch inputs
        if sent>0 && sent<inputs.Length then
            RuntimeMetrics.partialShortcutSend()
            let pending = Collections.Generic.HashSet<int16>()
            let up (key:KEYBDINPUT) = key.dwFlags &&& SendInputConstants.KEYEVENTF_KEYUP<>0
            for i in 0..sent-1 do
                let key = inputs.[i].mkhi.ki
                if up key then pending.Remove key.wVk |> ignore
                else pending.Add key.wVk |> ignore
            let releases =
                [| for i in sent..inputs.Length-1 do
                    let key = inputs.[i].mkhi.ki
                    if up key && pending.Remove key.wVk then yield inputs.[i] |]
            let rec finish retry (remaining:INPUT[]) =
                if remaining.Length>0 then
                    let count = sendBatch remaining
                    if count>0 && count<remaining.Length then finish retry remaining.[count..]
                    elif count=0 && retry then finish false remaining
                    elif count=0 then RuntimeMetrics.failedShortcutRelease()
            finish true releases

    let private sendKeys fromAutoHotkey codes =
        isolatedChordInputs Win32Helper.IsKeyPressed fromAutoHotkey codes |> sendChordInputs send
    let private execute sendShortcut runProgram action target =
        match Commands.resolveGestureAction action with
        | GestureCommand id ->
            Commands.find id |> Option.iter(fun command ->
                if command.enabled target then command.run target |> ignore)
        | GestureKeys(codes,_) -> sendShortcut codes
        | GestureRun(program,args,hidden,name,_) -> runProgram name program args hidden

    let runScreen action expected =
        // System-wide commands can also run on a desktop with no foreground window.
        if GestureTargets.foreground()=expected then
            execute (sendKeys false) Commands.runProgram action expected

    let runDrawn action target =
        if WinUserApi.IsWindow target then
            let sendToTarget codes =
                if GestureTargets.foreground()<>target then
                    WinUserApi.SetForegroundWindow(target) |> ignore
                if GestureTargets.foreground()=target then sendKeys false codes
            execute sendToTarget Commands.runProgram action target

    let runMapped fromAutoHotkey action expected =
        if expected<>IntPtr.Zero && GestureTargets.foreground()=expected then
            execute (sendKeys fromAutoHotkey) (Commands.runProgramFromShortcut expected) action expected

/// Holding the right button and drawing a stroke. The low-level mouse hook hands each event here
/// first, on the main thread, and nothing slow happens in it: what a gesture does runs after.
/// A press is kept from the app until it is plainly a gesture or plainly not. Released where it
/// went down, the click is sent again for the app's menu; held still for a moment, the press is
/// sent again and the app gets the rest, as a right-drag in File Explorer needs.
type MouseGestureInput(pathFor:IntPtr -> string) =
    /// On the presses and keys sent again, so the hooks let them through.
    static let marker = IntPtr(0x57544E)
    let points = ResizeArray<int * int>()
    let mutable state = Idle
    // Let Windows move the real cursor. A non-activating window takes ordinary hover
    // hit tests only after the right drag is claimed. Zero alpha would pass them through.
    let hoverWindow = lazy (
        let window = OS().createWindow (fun msg ->
            // Recover even if the hook missed a release (e.g. across a desktop switch).
            if msg.msg=WindowMessages.WM_RBUTTONUP || msg.msg=WindowMessages.WM_LBUTTONDOWN ||
               msg.msg=WindowMessages.WM_RBUTTONDOWN || msg.msg=WindowMessages.WM_CANCELMODE then
                WinUserApi.ShowWindow(msg.hwnd,ShowWindowCommands.SW_HIDE) |> ignore
                state <- Idle
            msg.def()) WindowsStyles.WS_POPUP
                         (WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
                          WindowsExtendedStyles.WS_EX_NOACTIVATE)
        WinUserApi.SetLayeredWindowAttributes(window.hwnd,0,1uy,LayeredWindowAttributes.LWA_ALPHA) |> ignore
        window)
    let mutable hoverArea = Rectangle.Empty
    let mutable hoverPoint = Point.Empty
    let mutable hoverPending = false
    let hideHoverWindow() =
        hoverArea <- Rectangle.Empty
        if hoverWindow.IsValueCreated then WinUserApi.ShowWindow(hoverWindow.Value.hwnd,ShowWindowCommands.SW_HIDE) |> ignore
    // A desktop-sized topmost layer also covers unrelated monitors and their taskbars.
    // Keep a margin around the pointer so ordinary moves need no native window update.
    let trackHover (point:Point) =
        hoverPoint <- point
        if not (hoverArea.Contains point) && not hoverPending then
            hoverPending <- true
            (InvokerService.invoker :> IDispatcher).Post(fun () ->
                hoverPending <- false
                match state with
                | Drawing _ ->
                    let point = hoverPoint
                    let radius = Dpi.scaleAt (Dpi.forPoint point.X point.Y) 96
                    let area = Rectangle.Intersect(Screen.FromPoint(point).Bounds,
                                                   Rectangle(point.X-radius,point.Y-radius,2*radius+1,2*radius+1))
                    if WinUserApi.SetWindowPos(hoverWindow.Value.hwnd,WindowHandleTypes.HWND_TOPMOST,area.X,area.Y,area.Width,area.Height,
                                               SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_SHOWWINDOW) then
                        hoverArea <- area
                | _ -> ())
    /// The releases still to keep from the app of the buttons that gave a gesture up: their
    /// presses were.
    let heldUp = Collections.Generic.HashSet<int>()
    let mutable scale = 1.0
    let mutable enabled = Services.settings.getValue("enableMouseGestures") :?> bool
    let mutable similarity = Services.settings.getValue("freehandSimilarity") :?> int
    let mutable showHint = Services.settings.getValue("showGestureHint") :?> bool
    let mutable showTrail = Services.settings.getValue("showGestureTrail") :?> bool
    let mutable table = MouseGestureRules.table()
    let keyTriggers (value:MouseGestureTable) =
        seq { yield! MouseGestures.everywhereInUse value
              for app in value.apps do if app.enabled then yield! app.bindings }
        |> Seq.choose(fun b -> MouseGestures.tryKey b.gesture |> Option.map(fun code -> code,b.gesture))
        |> Map.ofSeq
    let mutable triggers = keyTriggers table
    let holdTimer = new Timer(Interval=300)
    let hintTimer = new Timer(Interval=16)
    /// How long the note that a press held still went back to the app stays, unless let go first.
    let passedTimer = new Timer(Interval=800)
    let mutable hint : GestureHint option = None
    let mutable trail : GestureTrail option = None
    /// The stroke and pointer the hint was last shown for: with the pointer at rest, the reading
    /// and the hint's place are as they were, so there is nothing to measure or paint again.
    let mutable hinted = (-1,Point.Empty)
    let mutable trailed = -1
    let mutable lastForeground = GestureTargets.foreground()
    let mutable foregroundAtPress = lastForeground
    let mutable focusRevision = 0L
    let observeForeground hwnd =
        if hwnd<>lastForeground then
            lastForeground <- hwnd
            focusRevision <- focusRevision+1L
    let subscriptions = [
        Services.settings.notifyValue "enableMouseGestures" (fun value ->
            enabled <- unbox value
            if not enabled then
                match state with
                | Drawing _ ->
                    state <- Cancelled
                    hideHoverWindow()
                | _ -> ()
                hint |> Option.iter(fun window -> window.hide())
                trail |> Option.iter(fun window -> window.hide()))
        Services.settings.notifyValue "freehandSimilarity" (fun value -> similarity <- unbox value)
        Services.settings.notifyValue "showGestureHint" (fun value ->
            showHint <- unbox value
            if not showHint then hint |> Option.iter(fun window -> window.hide()))
        Services.settings.notifyValue "showGestureTrail" (fun value ->
            showTrail <- unbox value
            if not showTrail then trail |> Option.iter(fun window -> window.hide()))
        Services.settings.notifyValue "mouseGestures" (fun value -> table <- unbox value; triggers <- keyTriggers table) ]
    let post action = (InvokerService.invoker :> IDispatcher).Post action
    let mouse flags =
        let mutable input = INPUT()
        input.``type`` <- 0
        let mutable union = MOUSEKEYBDHARDWAREINPUT()
        let mutable data = MOUSEINPUT()
        data.dwFlags <- flags
        data.dwExtraInfo <- marker
        union.mi <- data
        input.mkhi <- union
        input
    let send (inputs:INPUT[]) = WinUserApi.SendInput(inputs.Length,inputs,Marshal.SizeOf(typeof<INPUT>)) |> ignore
    let target (x:int) (y:int) =
        if not enabled || FullScreenPause.isPaused() || Services.desktop.isDragging then None
        else
            let front = GestureTargets.foreground()
            observeForeground front
            foregroundAtPress <- front
            GestureTargets.atPress (WinUserApi.WindowFromPoint(POINT(x,y))) pathFor table
    let hintWindow() = match hint with Some window -> window | None -> (let window = new GestureHint() in hint <- Some window; window)
    let trailWindow() = match trail with Some window -> window | None -> (let window = new GestureTrail() in trail <- Some window; window)
    let hideHint() =
        hintTimer.Stop()
        passedTimer.Stop()
        hinted <- (-1,Point.Empty)
        trailed <- -1
        hint |> Option.iter(fun window -> window.hide())
        trail |> Option.iter(fun window -> window.hide())
    let run gesture (hwnd:IntPtr) path =
        match MouseGestures.resolve table path gesture with
        | Some binding ->
            if DebugLog.enabled then DebugLog.writef "Mouse gesture %s: %s" gesture (Commands.gestureAction binding)
            GestureActionRunner.runDrawn binding.action hwnd
        | _ -> ()
    do
        holdTimer.Tick.Add(fun _ ->
            holdTimer.Stop()
            match state with
            | Pressed _ when foregroundAtPress<>GestureTargets.foreground() -> state <- Cancelled
            | Pressed _ ->
                state <- Passed
                send [|mouse SendInputConstants.MOUSEEVENTF_RIGHTDOWN|]
                // Said by the pointer, so the drag that follows is known to be the app's own.
                if showHint then
                    (hintWindow()).show(None,tr Strings.MouseGestures.passedToApp,false,[],Cursor.Position)
                    passedTimer.Start()
            | _ -> ())
        passedTimer.Tick.Add(fun _ ->
            passedTimer.Stop()
            match state with
            | Drawing _ -> ()
            | _ -> hideHint())
        hintTimer.Tick.Add(fun _ ->
            match state with
            | Drawing(_,path) when showHint || showTrail ->
                if showTrail && points.Count<>trailed && points.Count>=2 then
                    trailed <- points.Count
                    (trailWindow()).show(points)
                if showHint then
                    let now = points.Count,Cursor.Position
                    if now<>hinted then
                        hinted <- now
                        let window = hintWindow()
                        match MouseGestures.drawingHint similarity table path scale (List.ofSeq points) with
                        | Some(gesture,binding,sample,next) ->
                            let caption = binding |> Option.map Commands.gestureAction |> Option.defaultValue ""
                            let following = next |> List.map(fun b -> b.gesture,Commands.gestureAction b)
                            window.show(Some gesture,caption,binding.IsNone,following,snd now,?sample=sample)
                        | None -> window.hide()
            | _ -> hideHint())

    /// Use the event window so switching away and back during a stroke still cancels it.
    member _.foregroundChanged(hwnd:IntPtr) =
        observeForeground hwnd
        match state with
        | Pressed _ | Drawing _ when foregroundAtPress<>hwnd ->
            holdTimer.Stop()
            state <- Cancelled
            hideHoverWindow()
            hideHint()
        | _ -> ()

    /// Whether the hook takes the event from the app.
    member _.handle(msg:int, x:int, y:int, extra:IntPtr) =
        if extra=marker then false
        elif heldUp.Remove msg then true
        elif msg=WindowMessages.WM_RBUTTONDOWN then
            // A press whose release never came, as when the hook was held up: start again.
            if state<>Idle || passedTimer.Enabled then
                holdTimer.Stop()
                hideHoverWindow()
                hideHint()
                state <- Idle
            // With Shift, Ctrl or Alt held, the press is the app's at once: no gesture uses them,
            // and apps do, as File Explorer's longer menu and its copy or move on a right-drag.
            let modified = [VirtualKeyCodes.VK_SHIFT;VirtualKeyCodes.VK_CONTROL;VirtualKeyCodes.VK_MENU]
                           |> List.exists(fun key -> WinUserApi.GetAsyncKeyState(key)<0s)
            match (if modified then None else target x y) with
            | Some(hwnd,path) ->
                points.Clear()
                points.Add((x,y))
                scale <- float(Dpi.forPoint x y)/96.0
                state <- Pressed(Point(x,y),hwnd,path)
                holdTimer.Start()
                true
            | None -> false
        elif msg=WindowMessages.WM_MOUSEMOVE then
            match state with
            | Pressed(start,hwnd,path) ->
                points.Add((x,y))
                let dx,dy = float(x-start.X),float(y-start.Y)
                if Math.Sqrt(dx*dx+dy*dy)>=10.0*scale then
                    holdTimer.Stop()
                    state <- Drawing(hwnd,path)
                    trackHover (Point(x,y))
                    if showHint || showTrail then hintTimer.Start()
                false
            | Drawing _ ->
                trackHover (Point(x,y))
                if points.Count<4096 then points.Add((x,y))
                false
            | _ -> false
        elif msg=WindowMessages.WM_RBUTTONUP then
            match state with
            | Pressed _ ->
                holdTimer.Stop()
                state <- Idle
                post(fun () -> send [|mouse SendInputConstants.MOUSEEVENTF_RIGHTDOWN;mouse SendInputConstants.MOUSEEVENTF_RIGHTUP|])
                true
            | Drawing(hwnd,path) ->
                state <- Idle
                hideHoverWindow()
                hideHint()
                if points.Count<4096 && points.[points.Count-1]<>(x,y) then points.Add((x,y))
                let front = foregroundAtPress
                if GestureTargets.foreground()=front then
                    let finished = List.ofSeq points
                    let dpiScale,revision = scale,focusRevision
                    post(fun () ->
                        if enabled && focusRevision=revision && GestureTargets.foreground()=front then
                            match MouseGestures.recognize similarity (MouseGestures.effective table path) dpiScale finished with
                            | Gesture gesture -> run gesture hwnd path
                            | _ -> ())
                true
            | Cancelled -> state <- Idle; true
            | Passed ->
                state <- Idle
                hideHint()
                false
            | Idle -> false
        elif msg=WindowMessages.WM_LBUTTONDOWN || msg=WindowMessages.WM_MBUTTONDOWN || msg=WindowMessages.WM_XBUTTONDOWN then
            let up = if msg=WindowMessages.WM_LBUTTONDOWN then WindowMessages.WM_LBUTTONUP
                     elif msg=WindowMessages.WM_MBUTTONDOWN then WindowMessages.WM_MBUTTONUP
                     else WindowMessages.WM_XBUTTONUP
            // Pressed again, the button's release kept for it was missed: this one is the app's.
            heldUp.Remove up |> ignore
            match state with
            // Another button while the right one is still held back: the app gets both, in the
            // order they came, so the right press is sent before this one goes on.
            | Pressed _ ->
                holdTimer.Stop()
                state <- Passed
                send [|mouse SendInputConstants.MOUSEEVENTF_RIGHTDOWN|]
                false
            // While drawing, it gives the gesture up, and clicks nothing: its press and release
            // are kept from the app.
            | Drawing _ | Cancelled ->
                hideHoverWindow()
                hideHint()
                state <- Cancelled
                heldUp.Add up |> ignore
                true
            | _ -> false
        else false

    member _.allowsGlobalMiddle(x,y,target) =
        let root = WinUserApi.GetAncestor(WinUserApi.WindowFromPoint(POINT(x,y)),GetAncestorConstants.GA_ROOT)
        GestureTargets.allowsMiddle table pathFor root target

    member _.HasKeyTriggers = enabled && not triggers.IsEmpty
    member _.keyBinding code hwnd =
        if not enabled || hwnd=IntPtr.Zero then None else
        triggers |> Map.tryFind code |> Option.bind(fun id ->
            let path = pathFor hwnd
            if String.IsNullOrEmpty path then None else MouseGestures.resolve table path id)
        |> Option.filter(fun binding ->
            match Commands.resolveGestureAction binding.action with
            | GestureCommand id -> Commands.find id |> Option.exists(fun command -> command.enabled hwnd)
            | _ -> true)
    /// Command availability can consult settings or a group. Resolve it on the UI thread.
    member this.keyBindings hwnd =
        if not this.HasKeyTriggers then Map.empty
        else
            triggers |> Map.toSeq |> Seq.choose(fun (code,_) ->
                this.keyBinding code hwnd |> Option.map(fun binding -> code,binding.action))
            |> Map.ofSeq
    /// A window in front for the first time: an app with a preset joins the list, while gestures are on.
    member _.seen(hwnd:IntPtr) =
        if enabled && hwnd<>IntPtr.Zero then
            let path = pathFor hwnd
            if path<>"" then
                MouseGestures.seen table path (MouseGesturePresets.bindings path) |> Option.iter MouseGestureRules.save

    /// A press under way, or a release still to keep: the hook hands moves and releases here.
    member _.busy = state<>Idle || heldUp.Count>0

    interface IDisposable with
        member _.Dispose() =
            state <- Idle
            if hoverWindow.IsValueCreated then (hoverWindow.Value :?> IDisposable).Dispose()
            for subscription in subscriptions do subscription.Dispose()
            holdTimer.Dispose()
            hintTimer.Dispose()
            passedTimer.Dispose()
            hint |> Option.iter(fun window -> window.Dispose())
            trail |> Option.iter(fun window -> (window :> IDisposable).Dispose())
