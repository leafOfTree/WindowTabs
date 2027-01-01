namespace Bemo
open System
open System.Runtime.InteropServices

/// The deadline and foreground belong to the first press, not subsequent repeats.
type NumberLeaderState() =
    let mutable armed : (IntPtr * DateTime) option = None
    let mutable prefix = ""
    member _.hintPrefix = prefix
    member _.active = armed.IsSome
    member _.cancel() = armed <- None
    member _.arm foreground (now:DateTime) =
        prefix <- ""
        armed <- Some(foreground,now.AddSeconds(10.0))
    member _.validate foreground now =
        match armed with
        | Some(hwnd,deadline) when hwnd=foreground && now<deadline -> true
        | _ -> armed <- None; false
    member this.key foreground now key count keys =
        if not (this.validate foreground now) then false,None
        else
            let alphabet,labels = NumberLeaderKeys.hints keys count
            match NumberLeaderKeys.index alphabet key with
            | Some index ->
                let next = prefix + string alphabet.[index]
                let target = labels |> Array.tryFindIndex ((=) next)
                if target.IsNone && labels |> Array.exists(fun label -> label.StartsWith(next,StringComparison.Ordinal)) then prefix <- next
                else armed <- None
                true,target
            | None when key=0x1B -> armed <- None; true,None
            | None when List.contains key [0x14;0x10;0x11;0x12;0xA0;0xA1;0xA2;0xA3;0xA4;0xA5] -> false,None
            | None -> armed <- None; false,None

/// Remember passed presses too. A repeat with new modifiers cannot take over
/// a number or leader key whose first press already went to the application.
type NumericShortcutCapture() =
    let sources = KeyGestureSources()
    member _.reset() = sources.reset()
    member _.previous(key,flags) = (sources.capture flags).previous key
    member _.remember(key,flags,taken) =
        (sources.capture flags).take(key,true,false,fun () -> taken) |> ignore
    member _.handle(msg,key,target:int option,?flags) =
        let down = msg=WindowMessages.WM_KEYDOWN || msg=WindowMessages.WM_SYSKEYDOWN
        let up = msg=WindowMessages.WM_KEYUP || msg=WindowMessages.WM_SYSKEYUP
        let capture = sources.capture (defaultArg flags 0)
        let mutable activate = None
        let taken = capture.take(key,down,up,fun () -> activate <- target; target.IsSome)
        taken,activate

/// Number shortcuts typed faster than the group activates their tabs: until the last one is done,
/// the tab it asked for counts as current, not the foreground an earlier one has just reached.
/// Read against the foreground, a quick run of presses passed on the press for that earlier tab
/// and was left on a tab chosen before it.
/// A request a group never ran, as when it closed meanwhile, stops counting after a while.
type PendingActivation() =
    let gate = obj()
    let mutable pending = 0
    let mutable requested = IntPtr.Zero
    let mutable requestedAt = DateTime.MinValue
    member _.request(hwnd:IntPtr, now:DateTime) = lock gate (fun () -> pending <- pending+1; requested <- hwnd; requestedAt <- now)
    member _.completed() = lock gate (fun () -> pending <- max 0 (pending-1))
    member _.current(foreground:IntPtr, now:DateTime) =
        lock gate (fun () -> if pending>0 && now-requestedAt < TimeSpan.FromSeconds(2.0) then requested else foreground)

/// Keep a dismissal's repeats and release from reaching the window beneath it.
type EmptyPaneEscape() =
    let sources = KeyGestureSources()
    member _.reset() = sources.reset()
    member _.handle(msg:int,key:int,modified:bool,close:unit -> bool,?flags) =
        if key<>0x1B then false
        else
            let down = msg=WindowMessages.WM_KEYDOWN || msg=WindowMessages.WM_SYSKEYDOWN
            let up = msg=WindowMessages.WM_KEYUP || msg=WindowMessages.WM_SYSKEYUP
            (sources.capture (defaultArg flags 0)).take(key,down,up,fun () -> not modified && close())

/// One key as the keyboard hook sees it, with what it needs of the desktop at that moment.
type ShortcutKey = {
    msg: int
    vk: int
    alt: bool
    control: bool
    shift: bool
    win: bool
    now: DateTime
    foreground: IntPtr
    /// The tabs of the foreground window's group, in order; None outside a group.
    tabs: IntPtr list option
    numberModifier: string
    /// Number shortcuts are not turned off for the foreground window's app.
    numberShortcutsEnabled: bool
    leaderEnabled: bool
    leaderCode: int
    leaderKeys: string
    /// The group the leader was armed in is still the one in front.
    leaderInSameGroup: bool }

/// What the hook does with a key: takes it from the app, activates a tab (its index and window),
/// masks Alt so the app's menu does not open, and ends the leader's badges.
type ShortcutOutcome = { swallow: bool; activate: (int * IntPtr) option; maskAlt: bool; leaderEnded: bool }

/// The keyboard hook's decisions, apart from the hook, the desktop and the groups' threads.
/// `cancelDrag` and `closeEmptyPane` say whether there was a drag or a pane to end.
type ShortcutKeys(cancelDrag:unit -> bool, closeEmptyPane:unit -> bool) =
    let capture = NumericShortcutCapture()
    let leaderState = NumberLeaderState()
    let pending = PendingActivation()
    let pass = { swallow=false; activate=None; maskAlt=false; leaderEnded=false }
    member _.leader = leaderState
    member _.activation = pending
    member _.reset() =
        leaderState.cancel()
        capture.reset()
    member _.previous(vk,flags) = capture.previous(vk,flags)
    member _.release(msg,vk,flags) = capture.handle(msg,vk,None,flags=flags) |> fst
    member _.remember(vk,flags,taken) = capture.remember(vk,flags,taken)
    member this.handleFrom(key:ShortcutKey,flags) =
        let leader,activation = leaderState,pending
        let down = key.msg=WindowMessages.WM_KEYDOWN || key.msg=WindowMessages.WM_SYSKEYDOWN
        let previous = this.previous(key.vk,flags)
        if not down then { pass with swallow=this.release(key.msg,key.vk,flags) }
        elif previous.IsSome then { pass with swallow=previous.Value }
        // Escape during a tab drag cancels it and goes no further.
        elif key.vk=VirtualKeyCodes.VK_ESCAPE && cancelDrag() then { pass with swallow=true }
        // Escape beside an empty pane closes it.
        elif key.vk=VirtualKeyCodes.VK_ESCAPE &&
             not (key.alt || key.control || key.shift || key.win) && closeEmptyPane() then
            capture.remember(key.vk,flags,true)
            { pass with swallow=true }
        else
        let wasArmed = leader.active
        if wasArmed then
            if not key.leaderInSameGroup then leader.cancel()
            leader.validate key.foreground key.now |> ignore
        let code = key.leaderCode
        let chordMatches = key.vk=(code &&& 0xFF) && key.control=((code &&& 0x200)<>0) && key.alt=((code &&& 0x400)<>0) && key.shift=((code &&& 0x100)<>0)
        let count = key.tabs |> Option.map List.length |> Option.defaultValue 0
        let leaderConsumed,leaderTarget =
            if not chordMatches then leader.key key.foreground key.now key.vk count key.leaderKeys
            else false,None
        let target =
            if wasArmed || key.shift || key.win || (key.leaderEnabled && chordMatches) then None
            else key.tabs |> Option.bind(fun tabs ->
                NumericShortcutTarget.index key.msg key.vk key.control key.alt key.numberModifier
                |> Option.filter(NumericShortcutTarget.available tabs (activation.current(key.foreground,key.now))))
        let target = target |> Option.filter(fun _ -> key.numberShortcutsEnabled)
        let consumed = leaderConsumed || target.IsSome
        capture.remember(key.vk,flags,consumed)
        let activate = if leaderConsumed then leaderTarget else target
        let activate = activate |> Option.bind(fun index -> key.tabs |> Option.map(fun tabs -> index,tabs.[index]))
        activate |> Option.iter(fun (_,hwnd) -> activation.request(hwnd,key.now))
        { swallow=consumed
          activate=activate
          maskAlt=(activate.IsSome || leaderConsumed) && key.alt
          leaderEnded=wasArmed && not leader.active }
    member this.handle(key:ShortcutKey) = this.handleFrom(key,0)

module BrowserTabDrag =
    let mutable private press : (IntPtr * POINT) option = None
    let mutable private release : (int64 * POINT) option = None

    let buttonDown point =
        let source = WinUserApi.GetAncestor(WinUserApi.WindowFromPoint(point),GetAncestorConstants.GA_ROOT)
        press <- Some(source,point)
        release <- None

    let buttonUp point = release <- Some(Diagnostics.Stopwatch.GetTimestamp(),point)

    let moved (start:POINT) (finish:POINT) =
        let size = System.Windows.Forms.SystemInformation.DragSize
        abs(finish.X-start.X) >= size.Width || abs(finish.Y-start.Y) >= size.Height

    /// The shell can announce a torn-off tab after Chromium has already released mouse capture.
    let matches (window:Window) =
        match press,release with
        | Some(source,start),ended when source<>IntPtr.Zero && source<>window.hwnd &&
                                        (ended |> Option.forall(fun (at,_) -> Diagnostics.Stopwatch.GetTimestamp()-at < Diagnostics.Stopwatch.Frequency / 2L)) ->
            let finish = match ended with Some(_,pt) -> pt | None -> Win32Helper.GetCursorLocation()
            moved start finish && window.tid=Win32Helper.GetWindowThreadId(source) &&
            (window.className="Chrome_WidgetWin_1" || window.className="MozillaWindowClass") &&
            window.className=Win32Helper.GetClassName(source)
        | _ -> false

/// Custom title bars can report client hits. Use the visible frame and leave the caption buttons clear.
module TitleBarHover =
    let contains scale (frame:Rect) (point:Pt) =
        frame.containsPoint point && point.y < frame.top + scale TitleBarDrop.caption &&
        point.x < frame.right - scale TabGeometry.captionButtonsReserve

    /// Resolve the group on entry, not on every move along the same caption.
    type Tracker(changed:IntPtr -> unit) =
        let mutable current = IntPtr.Zero
        member _.move hwnd =
            if hwnd<>current then
                current <- hwnd
                changed hwnd

/// One immutable set of rules per settings change. A callback must never call a dispatched service.
type private KeyboardRules = {
    numberModifier: string
    numbersEnabled: IntPtr -> bool
    leaderCode: int
    leaderEnabled: bool
    leaderKeys: string }

/// An old key's queued dismissal cannot turn off the next set of badges.
type private LeaderSession = { group:GroupInfo; foreground:IntPtr; started:DateTime }

type InputManagerPlugin(msgSet:Set2<Int32>, keyboardGroup:IntPtr -> (GroupInfo * IntPtr list) option) as this =
    // Most moves never need the full structure. Injected events can supply their own timestamps.
    let mouseFlags = int (Marshal.OffsetOf<MSLLHOOKSTRUCT>("flags"))
    let mouseTime = int (Marshal.OffsetOf<MSLLHOOKSTRUCT>("time"))
    let hookProcDelegate = HOOKPROC(this.llHook)
    let mutable kbHook = null
    let OS = OS()
    let mappedModifiers = MappedModifiers()
    let ui = InvokerService.invoker :> IDispatcher
    let dragDrop = Services.dragDrop
    let keys = ShortcutKeys(dragDrop.cancelDrag,(fun () -> this.closeEmptyPane()))
    let menuEscape = EmptyPaneEscape()
    let leader = keys.leader
    let mutable session : LeaderSession option = None
    let mutable generation = 0
    let post action =
        let version = Threading.Volatile.Read(&generation)
        ui.Post(fun () -> if version=Threading.Volatile.Read(&generation) then action())
    let timer = new System.Windows.Forms.Timer(Interval=50)
    let mutable hoverEnabled = false
    let mutable hoverPosted = false
    let mutable hovered : GroupInfo option = None
    let setHovered next =
        let post (info:GroupInfo) value =
            if not info.isExited then info.invokeGroup(fun () -> info.group.bb.write("titleBarHover",value))
        if next<>hovered then
            hovered |> Option.iter(fun info -> post info false)
            hovered <- next
            next |> Option.iter(fun info -> post info true)
    let titleAtPointer() =
        let pt = System.Windows.Forms.Cursor.Position.Pt
        let hwnd = WinUserApi.GetAncestor(WinUserApi.WindowFromPoint(pt.POINT),GetAncestorConstants.GA_ROOT)
        if hwnd=IntPtr.Zero || FullScreenPause.isPaused() then IntPtr.Zero
        else
            let frame = Win32Helper.GetVisibleWindowRectangle(hwnd).Rect
            if TitleBarHover.contains (Dpi.scaleAt (Dpi.forPoint pt.x pt.y)) frame pt then hwnd
            else IntPtr.Zero
    let titleHover = TitleBarHover.Tracker(fun target ->
        if target=IntPtr.Zero then setHovered None
        else
            Services.desktop.groups.tryFind(fun group -> group.windows.contains((=) target))
            |> Option.map(fun group -> group.cast<GroupInfo>()) |> setHovered)
    // Coalesce mouse moves on the main STA. Never query other windows in the hook.
    let pointerChanged() =
        if hoverEnabled && not hoverPosted then
            hoverPosted <- true
            (InvokerService.invoker :> IDispatcher).Post(fun () ->
                hoverPosted <- false
                if hoverEnabled then titleHover.move (titleAtPointer()))
    let updateHover() =
        hoverEnabled <- Services.settings.getValue("autoHideStyle")=box "Full"
        if hoverEnabled then pointerChanged() else titleHover.move IntPtr.Zero
    let owned = new LifetimeScope(ignore)
    let readRules() =
        let settings = Services.settings
        let paths key = settings.getValue key :?> Set2<string>
        let enabled,disabled = paths "enabledNumberShortcutPaths",paths "disabledNumberShortcutPaths"
        let excluded = paths "disabledShortcutPaths"
        let byDefault = settings.getValue "enableCtrlNumberHotKey" :?> bool
        let numbersEnabled hwnd =
            if enabled.isEmpty && disabled.isEmpty && excluded.isEmpty then byDefault else
            let path = try OS.windowFromHwnd(hwnd).pid.processPath with _ -> ""
            NumberShortcutRules.allows byDefault enabled disabled path && not (AppIdentity.contains excluded path)
        { numberModifier=settings.getValue "numberHotKeyModifier" :?> string
          numbersEnabled=numbersEnabled
          leaderCode=Services.program.getHotKey "numberLeader"
          leaderEnabled=settings.getValue "enableNumberLeader" :?> bool
          leaderKeys=settings.getValue "numberLeaderKeys" :?> string }
    // Bootstrap constructs the plugin before the program service is registered.
    let mutable rules = Unchecked.defaultof<KeyboardRules>
    let mutable bindings : IntPtr * Map<int,GestureAction> = IntPtr.Zero,Map.empty
    let mutable mouseHook = IntPtr.Zero
    let mutable gestures : MouseGestureInput option = None
    let mutable triggers : MouseTriggerInput option = None
    let mutable cachedPath = (IntPtr.Zero, "")
    let pathFor hwnd =
        if fst cachedPath <> hwnd then
            let path = try OS.windowFromHwnd(hwnd).pid.processPath with _ -> ""
            cachedPath <- (hwnd,path)
        snd cachedPath

    let rawKeys = ShortcutRecording.rawKeys
    // Only the keyboard thread mutates a press, its repeats and its release.
    let mutable observed : LeaderSession option = None
    let endLeader() =
        leader.cancel()
        let ending = observed
        if ending.IsSome then
            post (fun () -> if obj.ReferenceEquals(session,ending) then this.cancelLeader())
    let updateLeader() =
        let current = Threading.Volatile.Read(&session)
        if not (obj.ReferenceEquals(current,observed)) then
            observed <- current
            leader.cancel()
            current |> Option.iter(fun armed -> leader.arm armed.foreground armed.started)
    let resolve (data:KBDLLHOOKSTRUCT) =
        let vk = data.vkCode
        let target,actions = Threading.Volatile.Read(&bindings)
        if actions.IsEmpty || ShortcutRecording.isActive() ||
           SettingsShortcut.isModifier (enum<System.Windows.Forms.Keys> vk) || FullScreenPause.isPaused() then None
        else
            let ctrl,alt,shift,win = SettingsShortcut.hookModifiers data
            let code = SettingsShortcut.encodeVk vk ctrl alt shift win
            match Map.tryFind code actions with
            | Some action when target=GestureTargets.foreground() -> Some(action,target,(win || alt))
            | _ -> None

    member this.foregroundGroup = Services.desktop.foregroundGroup

    member private _.cancelLeader() =
        let previous = session
        Threading.Volatile.Write(&session,None)
        timer.Stop()
        previous |> Option.iter(fun armed ->
            armed.group.invokeGroup(fun () -> armed.group.group.bb.write("numberBadges",false)))

    member private this.validateLeader() =
        match session with
        | Some armed when DateTime.UtcNow < armed.started.AddSeconds(10.0) &&
                          WinUserApi.GetForegroundWindow()=armed.foreground &&
                          (keyboardGroup armed.foreground |> Option.exists(fun (info,_) -> info=armed.group)) -> ()
        | Some _ -> this.cancelLeader()
        | None -> ()

    member private this.toggleLeader() =
        if session.IsSome then this.cancelLeader()
        elif rules.leaderEnabled then
            let hwnd = WinUserApi.GetForegroundWindow()
            keyboardGroup hwnd |> Option.iter(fun (info,_) ->
                Threading.Volatile.Write(&session,Some {group=info; foreground=hwnd; started=DateTime.UtcNow})
                let keys = rules.leaderKeys
                info.invokeGroup(fun() ->
                    info.group.bb.write("numberBadgeKeys",(keys,""))
                    info.group.bb.write("numberBadges",true))
                timer.Start())

    member this.llHook nCode (wParam:IntPtr) (lParam:IntPtr) =
        if nCode>=0 && Marshal.ReadInt32(lParam,mouseFlags) &&& LlKeyboardHookFlags.LLMHF_INJECTED = 0 then
            RuntimeMetrics.mouseDelay.record (Marshal.ReadInt32(lParam,mouseTime)) Environment.TickCount
        let msg = wParam.ToInt32()
        if nCode>=0 && msg=WindowMessages.WM_MOUSEMOVE then pointerChanged()
        let button =
            msg=WindowMessages.WM_LBUTTONDOWN || msg=WindowMessages.WM_RBUTTONDOWN ||
            msg=WindowMessages.WM_MBUTTONDOWN || msg=WindowMessages.WM_XBUTTONDOWN
        if nCode>=0 && button && Marshal.ReadInt32(lParam,mouseFlags) &&& LlKeyboardHookFlags.LLMHF_INJECTED=0 then
            ShowDesktopCoordinator.interruptRestore()
        // Moves, and other buttons' releases, are read only while a press is on its way to being a
        // gesture, or one given up still has a release to keep.
        let released = msg=WindowMessages.WM_LBUTTONUP || msg=WindowMessages.WM_MBUTTONUP || msg=WindowMessages.WM_XBUTTONUP
        if nCode>=0 && (msg=WindowMessages.WM_MOUSEMOVE || button || released || msg=WindowMessages.WM_RBUTTONUP) then
            match triggers with
            | Some input -> input.pointerChanged()
            | None -> ()
        if nCode>=0 && (msg=WindowMessages.WM_LBUTTONDOWN || msg=WindowMessages.WM_LBUTTONUP) then
            let data = unbox<MSLLHOOKSTRUCT>(Marshal.PtrToStructure(lParam,typeof<MSLLHOOKSTRUCT>))
            if msg=WindowMessages.WM_LBUTTONDOWN then BrowserTabDrag.buttonDown data.pt
            else BrowserTabDrag.buttonUp data.pt
        let gesture =
            match gestures with
            | Some input when nCode>=0 && (button || msg=WindowMessages.WM_RBUTTONUP || ((msg=WindowMessages.WM_MOUSEMOVE || released) && input.busy)) ->
                let hookStruct = unbox<MSLLHOOKSTRUCT>(Marshal.PtrToStructure(lParam, typeof<MSLLHOOKSTRUCT>))
                input.handle(msg,hookStruct.pt.X,hookStruct.pt.Y,hookStruct.dwExtraInfo)
            | _ -> false
        if gesture then 1 else
        let edgeHandled =
            match triggers with
            | Some input when nCode>=0 && msg=WindowMessages.WM_MOUSEWHEEL && input.handlesWheel ->
                let hookStruct = unbox<MSLLHOOKSTRUCT>(Marshal.PtrToStructure(lParam, typeof<MSLLHOOKSTRUCT>))
                input.handleWheel(hookStruct.pt.X,hookStruct.pt.Y,int hookStruct.mouseData)
            | Some input when nCode>=0 && msg=WindowMessages.WM_MBUTTONUP && input.middlePending ->
                let data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam)
                input.middleUp(data.pt.X,data.pt.Y)
                true
            | Some input when nCode>=0 && msg=WindowMessages.WM_MBUTTONDOWN && input.handlesMiddle &&
                              not (gestures |> Option.exists(fun gesture -> gesture.busy)) ->
                let data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam)
                input.middleDown(data.pt.X,data.pt.Y)
            | _ -> false
        if edgeHandled then 1 else
        if nCode>=0 && button && session.IsSome then this.cancelLeader()
        if nCode>=0 && msgSet.contains(msg) then
            this.foregroundGroup.iter <| fun group ->
                let hookStruct = unbox<MSLLHOOKSTRUCT>(Marshal.PtrToStructure(lParam, typeof<MSLLHOOKSTRUCT>))
                let pt = hookStruct.pt.Pt
                let data = hookStruct.mouseData.IntPtr
                let groupInfo = group.cast<GroupInfo>()
                groupInfo.invokeGroup <| fun() ->
                    groupInfo.group.postMouseLL(msg, pt, data)

        WinUserApi.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam)

    member this.registerMouseLLHook() =
        mouseHook <- WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_MOUSE_LL, hookProcDelegate, IntPtr.Zero, 0)

    /// The group of the active window, if an empty pane is shown beside it, is told to close it.
    member private this.closeEmptyPane() =
        match keyboardGroup (WinUserApi.GetForegroundWindow()) with
        | Some(info,_) ->
            if info.group.emptyPaneHwnds |> List.exists WinUserApi.IsWindowVisible then
                info.invokeGroup(fun () -> info.group.closeEmptyPane())
                true
            else false
        | None -> false

    member this.registerKeyboardLLHook() =
        let reset() =
            Threading.Interlocked.Increment(&generation) |> ignore
            rawKeys.reset()
            menuEscape.reset()
            keys.reset()
            observed <- Threading.Volatile.Read(&session)
            endLeader()
        let recover() =
            mappedModifiers.recover Win32Helper.IsKeyPressed
            reset()
        owned.Own(OS.setSingleWinEvent WinEvent.EVENT_SYSTEM_DESKTOPSWITCH (fun _ ->
            KeyboardHooks.synchronize (fun () ->
                mappedModifiers.reset()
                reset()))) |> ignore
        KeyboardHooks.synchronize (fun () ->
            rawKeys.reset()
            KeyGestureRouting.wasDown <- fun vk flags ->
                (keys.previous(vk,flags)).IsSome || rawKeys.contains(vk,flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0)
            KeyGestureRouting.claims <- fun data ->
                KeyGestureRouting.accepts data &&
                (match keys.previous(data.vkCode,data.flags) with
                 | Some taken -> taken
                 | None -> (resolve data).IsSome))
        kbHook <- OS.registerKeyboardLLHook(this.handleKey,onReset=recover)

    member _.handleKey(key:IntPtr, data:KBDLLHOOKSTRUCT) =
        updateLeader()
        let msg = int key
        let down = msg=WindowMessages.WM_KEYDOWN || msg=WindowMessages.WM_SYSKEYDOWN
        let up = msg=WindowMessages.WM_KEYUP || msg=WindowMessages.WM_SYSKEYUP
        let modifier = SettingsShortcut.isModifier (enum<System.Windows.Forms.Keys> data.vkCode)
        let injected = data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0
        if not injected then
            let now = Environment.TickCount
            RuntimeMetrics.keyboardDelay.record data.time now
            if modifier && up then RuntimeMetrics.modifierReleaseDelay.record data.time now
            if down && data.vkCode=VirtualKeyCodes.VK_TAB && data.flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN<>0 then
                ShowDesktopCoordinator.interruptRestore()
        let capture() =
            let ctrl,alt,shift,win = SettingsShortcut.hookModifiers data
            let taken = ShortcutRecording.tryCaptureRaw(data.vkCode,ctrl,alt,shift,win)
            // Mask Win/Alt so releasing them does not open the Start menu or menu bar.
            if taken && (win || alt) then AltMenuMask.send()
            taken
        let remap() =
            match resolve data with
            | None -> false
            | Some(action,hwnd,maskMenu) ->
                if maskMenu then AltMenuMask.send()
                let fromAutoHotkey = KeyGestureRouting.hasAutoHotkeySendMarker data
                post (fun () -> GestureActionRunner.runMapped fromAutoHotkey action hwnd)
                true
        let previous = keys.previous(data.vkCode,data.flags)
        if modifier && mappedModifiers.suppressRestore(data,up) then
            if down then RuntimeMetrics.skippedModifierRestore()
            Some 1
        elif KeyGestureRouting.isShortcutInput data then None
        elif data.vkCode=VirtualKeyCodes.VK_ESCAPE &&
             (let ctrl,alt,shift,win = SettingsShortcut.hookModifiers data
              menuEscape.handle(msg,data.vkCode,ctrl || alt || shift || win,OpenMenus.dismissLatest,flags=data.flags)) then Some 1
        // End an existing press before checking who may start a new one.
        // Recording or a full-screen pause can start between down and up.
        elif up then
            let taken = keys.release(msg,data.vkCode,data.flags)
            let recorded = rawKeys.take(data.vkCode,false,true,capture,injected=injected,postRelease=post)
            if taken || recorded then Some 1 else None
        elif previous.IsSome then if previous.Value then Some 1 else None
        elif rawKeys.take(data.vkCode,down,up,capture,injected=injected) then Some 1
        elif modifier then
            if leader.active && (data.vkCode=0x5B || data.vkCode=0x5C) then endLeader()
            None
        elif KeyGestureRouting.accepts data && remap() then
            keys.remember(data.vkCode,data.flags,true)
            Some 1
        // Observe Win+D / Win+M / Win+Shift+M without consuming them so bulk transitions coordinate.
        elif down && not injected && (data.vkCode=0x44 || data.vkCode=0x4D) &&
             SnapShortcut.winHeld() &&
             not (Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_CONTROL)) &&
             (data.flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN = 0) then
            let shift = Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_SHIFT)
            if data.vkCode=0x44 && not shift then
                ShowDesktopCoordinator.notifyWinD(WinUserApi.GetForegroundWindow())
            elif data.vkCode=0x4D && shift then
                ShowDesktopCoordinator.notifyWinShiftM()
            elif data.vkCode=0x4D then
                ShowDesktopCoordinator.notifyWinM(WinUserApi.GetForegroundWindow())
            keys.remember(data.vkCode,data.flags,false)
            None
        // Ordinary typing needs no process path, settings lookup or group query.
        elif ShortcutRecording.isActive() || FullScreenPause.isPaused() ||
             (not leader.active && data.vkCode<>VirtualKeyCodes.VK_ESCAPE &&
              (data.vkCode<0x31 || data.vkCode>0x39) &&
              (data.vkCode<VirtualKeyCodes.VK_LEFT || data.vkCode>VirtualKeyCodes.VK_DOWN)) then
            keys.remember(data.vkCode,data.flags,false)
            None
        else
        // The group runs asynchronously; Ctrl may be released before it handles
        // this key. Preserve the modifier state belonging to this input event.
        let foregroundHwnd = WinUserApi.GetForegroundWindow()
        let win = SnapShortcut.winHeld()
        let control = Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_CONTROL)
        let alt = data.flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN <> 0
        if down && SnapShortcut.matches data.vkCode win control alt then
            TaskbarProxies.prepareSnap foregroundHwnd
        let foreground = keyboardGroup foregroundHwnd
        let rules = Threading.Volatile.Read(&rules)
        let numberChord =
            foreground.IsSome && not leader.active && not win &&
            (NumericShortcutTarget.index msg data.vkCode control alt rules.numberModifier).IsSome
        let previousPrefix = leader.hintPrefix
        let shortcut =
            { msg=int key
              vk=data.vkCode
              alt=alt
              control=control
              shift=Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_SHIFT)
              win=win
              now=DateTime.UtcNow
              foreground=foregroundHwnd
              tabs=foreground |> Option.map snd
              numberModifier=rules.numberModifier
              numberShortcutsEnabled=numberChord && rules.numbersEnabled foregroundHwnd
              leaderEnabled=rules.leaderEnabled
              leaderCode=rules.leaderCode
              leaderKeys=rules.leaderKeys
              leaderInSameGroup=observed |> Option.exists(fun armed ->
                  foreground |> Option.exists(fun (info,_) -> info=armed.group)) }
        let outcome = keys.handleFrom(shortcut,data.flags)
        if outcome.leaderEnded then endLeader()
        elif leader.active && previousPrefix<>leader.hintPrefix then
            let hints = rules.leaderKeys,leader.hintPrefix
            observed |> Option.iter(fun armed ->
                armed.group.invokeGroup(fun () -> armed.group.group.bb.write("numberBadgeKeys",hints)))
        if outcome.maskAlt then AltMenuMask.send()
        outcome.activate |> Option.iter(fun (index,_) ->
            foreground |> Option.iter(fun (info,_) ->
                info.invokeGroup(fun () ->
                    try info.group.activateIndex(index,true)
                    finally keys.activation.completed())))
        if outcome.swallow then Some 1 else None

    interface IStartupInputPlugin

    interface IPlugin with
        member x.init() =
            rules <- readRules()
            updateHover()
            owned.Own(Services.settings.notifyValue "autoHideStyle" (fun _ -> updateHover())) |> ignore
            for name in ["numberHotKeyModifier";"enableCtrlNumberHotKey";"enabledNumberShortcutPaths";
                         "disabledNumberShortcutPaths";"disabledShortcutPaths";"numberLeaderKeys";"hotKeys";"enableNumberLeader"] do
                owned.Own(Services.settings.notifyValue name (fun _ ->
                    Threading.Volatile.Write(&rules,readRules())
                    if name="numberLeaderKeys" || name="hotKeys" || name="enableNumberLeader" then this.cancelLeader())) |> ignore
            let input = new MouseGestureInput(pathFor)
            gestures <- Some input
            let refreshBindings() =
                let hwnd = GestureTargets.foreground()
                Threading.Volatile.Write(&bindings,(hwnd,input.keyBindings hwnd))
            refreshBindings()
            for name in ["enableMouseGestures";"mouseGestures";"customCommands"] do
                owned.Own(Services.settings.notifyValue name (fun _ -> refreshBindings())) |> ignore
            owned.Own(Services.desktop.groupChanged.Subscribe(fun _ -> refreshBindings())) |> ignore
            owned.Own(Services.desktop.groupExited.Subscribe(fun _ -> refreshBindings())) |> ignore
            let allowed point = gestures |> Option.forall(fun input -> input.allowsGlobalMiddle point)
            triggers <- Some(new MouseTriggerInput(allowMiddle=allowed))
            this.registerMouseLLHook()
            this.registerKeyboardLLHook()
            owned.Own(NumberLeaderRequest.toggle.Publish.Subscribe(fun() -> this.toggleLeader())) |> ignore
            owned.Own(OS.setSingleWinEvent WinEvent.EVENT_SYSTEM_FOREGROUND (fun hwnd ->
                pointerChanged()
                cachedPath <- (IntPtr.Zero, "")
                gestures |> Option.iter(fun input ->
                    input.foregroundChanged(WinUserApi.GetAncestor(hwnd,GetAncestorConstants.GA_ROOT))
                    input.seen(GestureTargets.foreground()))
                refreshBindings()
                this.validateLeader())) |> ignore
            timer.Tick.Add(fun _ -> this.validateLeader())

    interface IDisposable with
        member _.Dispose() =
            this.cancelLeader()
            timer.Dispose()
            hoverEnabled <- false
            titleHover.move IntPtr.Zero
            (owned :> IDisposable).Dispose()
            KeyboardHooks.synchronize (fun () ->
                KeyGestureRouting.claims <- fun _ -> false
                KeyGestureRouting.wasDown <- fun _ _ -> false)
            if mouseHook<>IntPtr.Zero then WinUserApi.UnhookWindowsHookEx(mouseHook) |> ignore
            if not (isNull kbHook) then kbHook.Dispose()
            Threading.Interlocked.Increment(&generation) |> ignore
            gestures |> Option.iter(fun input -> (input :> IDisposable).Dispose())
            triggers |> Option.iter(fun input -> (input :> IDisposable).Dispose())
