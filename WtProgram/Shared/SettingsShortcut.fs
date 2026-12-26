namespace Bemo
open System
open System.Windows.Forms

/// While a shortcut is being recorded, the app's own global shortcuts stand aside: Windows hands
/// a registered key to its owner before any window sees it, so the box never got the key, and
/// the command bound to it ran instead. Only the UI changes registrations.
module ShortcutRecording =
    let mutable private count = 0
    let private changed = Event<bool>()
    /// Raw capture lets the SendKeys editor receive shortcuts before Windows dispatches them.
    /// Each registration gets a token so a box
    /// losing focus never clears a newer box's handler.
    let private rawToken = ref 0
    let mutable private rawCapture : (int * (int * bool * bool * bool * bool -> bool)) option = None
    /// True as the first recording starts, false as the last one ends.
    let Changed = changed.Publish
    let isActive() = Threading.Volatile.Read(&count)>0
    let start() =
        if Threading.Interlocked.Increment(&count)=1 then changed.Trigger true
    let stop() =
        if count>0 && Threading.Interlocked.Decrement(&count)=0 then changed.Trigger false
    /// The hook checks the native focus without touching controls or waiting for a UI message.
    type Target(owner:Control) =
        let hwnd = owner.Handle
        let tid = WinBaseApi.GetCurrentThreadId()
        let ui = InvokerService.invoker :> IDispatcher
        member _.Focused = Win32Helper.GetGUIThreadInfo(tid).hwndFocus=hwnd
        member _.Post action =
            ui.Post(fun () -> if not owner.IsDisposed && owner.Focused then action())
        member this.Deliver action =
            if WinBaseApi.GetCurrentThreadId()=tid then action() else this.Post action
    let registerRawCapture handler =
        rawToken.Value <- rawToken.Value+1
        let token = rawToken.Value
        Threading.Volatile.Write(&rawCapture,Some(token,handler))
        token
    let releaseRawCapture token =
        match Threading.Volatile.Read(&rawCapture) with
        | Some(active,_) when active=token -> Threading.Volatile.Write(&rawCapture,None)
        | _ -> ()
    let hasRawCapture() = Threading.Volatile.Read(&rawCapture).IsSome
    let tryCaptureRaw (vk,ctrl,alt,shift,win) =
        match Threading.Volatile.Read(&rawCapture) with
        | Some(_,handler) -> handler(vk,ctrl,alt,shift,win)
        | None -> false
    /// The keys whose press a recording took from Windows. Their repeats and their release are
    /// taken too, even once taking the key ended the recording, so Windows never keeps a key down
    /// whose release it did not see, nor gets a release whose press it did not.
    type RawKeys() =
        let taken = Collections.Generic.HashSet<struct (int * bool)>()
        let held = Collections.Generic.HashSet<struct (int * bool)>()
        let released = Event<unit>()
        let mutable heldCount = 0
        member _.HasHeldKeys = Threading.Volatile.Read(&heldCount)>0
        member _.Released = released.Publish
        /// A release on a different input desktop never reaches our hook.
        member _.reset() = taken.Clear(); held.Clear(); Threading.Volatile.Write(&heldCount,0)
        member _.contains(vk,injected) = taken.Contains(struct (vk,injected))
        /// Whether to take this key event from Windows; `capture` offers the press to the box.
        member _.take(vk:int, down:bool, up:bool, capture:unit -> bool, ?injected:bool, ?postRelease:((unit -> unit) -> unit)) =
            let key = struct (vk,defaultArg injected false)
            if up then
                let consume = taken.Remove key
                if held.Remove key then
                    Threading.Volatile.Write(&heldCount,held.Count)
                    match postRelease with
                    | Some post -> post (fun () -> released.Trigger())
                    | None -> released.Trigger()
                consume
            elif not down then false
            elif taken.Contains key then true
            elif hasRawCapture() && held.Add key then
                Threading.Volatile.Write(&heldCount,held.Count)
                if capture() then taken.Add key else false
            else false

    let rawKeys = RawKeys()
    /// Another hook may run before the input manager, even for repeats after recording has ended.
    let routesToRecorder vk flags = hasRawCapture() || rawKeys.contains(vk,flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0)

/// A held key belongs to whoever received its first press, even if the app or modifiers change.
type KeyGestureCapture() =
    let held = Collections.Generic.Dictionary<int,bool>()
    member _.reset() = held.Clear()
    member _.hasTaken = held.ContainsValue true
    member _.previous vk = match held.TryGetValue vk with true,taken -> Some taken | _ -> None
    member _.take(vk,down,up,firstPress:unit -> bool) =
        match held.TryGetValue vk with
        | true,taken ->
            if up then held.Remove vk |> ignore
            taken
        | _ when down ->
            let taken = firstPress()
            held.[vk] <- taken
            taken
        | _ -> false

/// A remapper can send A while the physical A that invoked it is still held.
type KeyGestureSources() =
    let physical,simulated = KeyGestureCapture(),KeyGestureCapture()
    member _.capture flags = if flags &&& LlKeyboardHookFlags.LLKHF_INJECTED=0 then physical else simulated
    member _.hasTaken = physical.hasTaken || simulated.hasTaken
    member _.reset() = physical.reset(); simulated.reset()

/// An earlier task-switcher hook can defer its Alt chords to a configured key gesture.
module KeyGestureRouting =
    let restoreModifierMarker = 0x575452
    // An intentional Alt+Tab must finish even though the switcher ignores
    // the temporary Alt releases used to isolate other shortcuts.
    let switchAltMarker = 0x575441
    // AutoHotkey v2's KEY_IGNORE passes the event on without firing another hook hotkey.
    // Its ordinary Send events use a different marker and remain eligible triggers.
    let private ahkIgnore = 0xFFC3D44Fu
    let remappedKeyMarker = if IntPtr.Size=8 then IntPtr(int64 ahkIgnore) else IntPtr(int ahkIgnore)
    // AutoHotkey encodes SendLevel 0..100 as KEY_IGNORE - 2 - level.
    let hasAutoHotkeySendMarker (data:KBDLLHOOKSTRUCT) =
        let levelZero = uint64 ahkIgnore - 2UL
        let marker = data.dwExtraInfo.ToUInt64()
        data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0 && marker>=levelZero-100UL && marker<=levelZero
    let isRemappedKey (data:KBDLLHOOKSTRUCT) =
        data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0 && data.dwExtraInfo.ToUInt64()=uint64 ahkIgnore
    let isShortcutInput (data:KBDLLHOOKSTRUCT) =
        data.dwExtraInfo=unativeint AltMenuMask.marker ||
        data.dwExtraInfo=unativeint switchAltMarker ||
        data.dwExtraInfo=unativeint restoreModifierMarker || isRemappedKey data
    let accepts (data:KBDLLHOOKSTRUCT) =
        not (isShortcutInput data) && data.flags &&& LlKeyboardHookFlags.LLKHF_LOWER_IL_INJECTED=0
    let mutable claims : (KBDLLHOOKSTRUCT -> bool) = fun _ -> false
    /// A popup hook may have been installed partway through a press.
    let mutable wasDown : (int -> int -> bool) = fun _ _ -> false

/// A release may be queued ahead of the gesture's SendInput batch. Only our own temporary
/// releases are invisible here. Even a remapper that bypasses bindings can release Ctrl.
type MappedModifiers() =
    let held = Collections.Generic.Dictionary<int,bool>()
    member _.reset() = held.Clear()
    /// After reinstallation keep only physical presses already observed on this
    /// desktop and still down outside the hook. Never infer a new press.
    member _.recover (isPressed:int -> bool) =
        for KeyValue(vk,physical) in Seq.toArray held do
            if not physical || not (isPressed vk) then held.Remove vk |> ignore
    member _.suppressRestore(data:KBDLLHOOKSTRUCT,up) =
        // A remapper can use VK_CONTROL where the physical key used VK_LCONTROL.
        let extended = data.flags &&& LlKeyboardHookFlags.LLKHF_EXTENDED<>0
        let vk =
            match data.vkCode with
            | VirtualKeyCodes.VK_CONTROL -> if extended then VirtualKeyCodes.VK_RCONTROL else VirtualKeyCodes.VK_LCONTROL
            | VirtualKeyCodes.VK_MENU -> if extended then VirtualKeyCodes.VK_RMENU else VirtualKeyCodes.VK_LMENU
            | VirtualKeyCodes.VK_SHIFT -> if data.scanCode=0x36 then VirtualKeyCodes.VK_RSHIFT else VirtualKeyCodes.VK_LSHIFT
            | other -> other
        let injected = data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED<>0
        if injected && data.dwExtraInfo=unativeint KeyGestureRouting.restoreModifierMarker then
            // Only a live hook that still sees this side held may cancel the
            // paired release. Physical releases always take the branch below.
            if up then held.ContainsKey vk else not (held.ContainsKey vk)
        else
            if not injected || (data.dwExtraInfo<>unativeint AltMenuMask.marker &&
                                data.dwExtraInfo<>unativeint KeyGestureRouting.switchAltMarker) then
                if up then held.Remove vk |> ignore else held.[vk] <- not injected
            false

/// Shortcuts use the hotkey control's encoding: virtual key in the low byte,
/// HOTKEYF_* modifier flags in the high byte.
module SettingsShortcut =
    [<Runtime.InteropServices.DllImport("user32.dll")>]
    extern uint32 private MapVirtualKey(uint32 code, uint32 mapType)
    let private shiftFlag,controlFlag,altFlag,extendedFlag,winFlag = 1,2,4,8,16
    let private extendedKeys =
        set [Keys.Insert;Keys.Delete;Keys.Home;Keys.End;Keys.PageUp;Keys.PageDown
             Keys.Left;Keys.Right;Keys.Up;Keys.Down;Keys.Divide;Keys.NumLock;Keys.PrintScreen;Keys.LWin;Keys.RWin]
    let isModifier key =
        key=Keys.ControlKey || key=Keys.ShiftKey || key=Keys.Menu ||
        key=Keys.LControlKey || key=Keys.RControlKey || key=Keys.LShiftKey ||
        key=Keys.RShiftKey || key=Keys.LMenu || key=Keys.RMenu || key=Keys.LWin || key=Keys.RWin
    let hookModifiers (data:KBDLLHOOKSTRUCT) =
        let pressed = Win32Helper.IsKeyPressed
        pressed VirtualKeyCodes.VK_CONTROL, data.flags &&& LlKeyboardHookFlags.LLKHF_ALTDOWN<>0,
        pressed VirtualKeyCodes.VK_SHIFT, (pressed (int Keys.LWin) || pressed (int Keys.RWin))
    let isFunctionKey key = key>=Keys.F1 && key<=Keys.F24
    let encodeVk (vk:int) (ctrl:bool) (alt:bool) (shift:bool) (win:bool) =
        let key = enum<Keys>(vk &&& 0xFF)
        let flags =
            (if shift then shiftFlag else 0) |||
            (if ctrl then controlFlag else 0) |||
            (if alt then altFlag else 0) |||
            (if extendedKeys.Contains key then extendedFlag else 0) |||
            (if win then winFlag else 0)
        (flags <<< 8) ||| (vk &&& 0xFF)
    let encodeWithWin (keyData:Keys) (win:bool) =
        encodeVk (int (keyData &&& Keys.KeyCode)) (keyData.HasFlag(Keys.Control)) (keyData.HasFlag(Keys.Alt)) (keyData.HasFlag(Keys.Shift)) win
    let encode (keyData:Keys) = encodeWithWin keyData false
    let hasWin code = ((code >>> 8) &&& winFlag) <> 0
    let keyName (key:Keys) =
        match key with
        | k when (k>=Keys.A && k<=Keys.Z) || (k>=Keys.D0 && k<=Keys.D9) -> string(char k)
        | k when k>=Keys.NumPad0 && k<=Keys.NumPad9 -> "Num " + string(int k-int Keys.NumPad0)
        | k when isFunctionKey k -> k.ToString()
        | Keys.PageUp -> "PgUp" | Keys.PageDown -> "PgDn" | Keys.Home -> "Home" | Keys.End -> "End"
        | Keys.Insert -> "Ins" | Keys.Delete -> "Del" | Keys.Back -> "Backspace" | Keys.Return -> "Enter"
        | Keys.Space -> "Space" | Keys.Tab -> "Tab" | Keys.Escape -> "Esc" | Keys.PrintScreen -> "PrtSc"
        | Keys.Left -> "←" | Keys.Right -> "→" | Keys.Up -> "↑" | Keys.Down -> "↓"
        | Keys.LWin | Keys.RWin -> "Win"
        | Keys.ShiftKey -> "Shift"
        | Keys.VolumeMute -> "Mute" | Keys.VolumeDown -> "Vol-" | Keys.VolumeUp -> "Vol+"
        | Keys.MediaPlayPause -> "Play/Pause" | Keys.MediaStop -> "Stop"
        | Keys.MediaNextTrack -> "Next" | Keys.MediaPreviousTrack -> "Prev"
        | Keys.BrowserBack -> "Back" | Keys.BrowserForward -> "Forward"
        | k ->
            let character = MapVirtualKey(uint32 k,2u) &&& 0x7FFFu
            if character>32u then string(Char.ToUpperInvariant(char character)) else k.ToString()
    let private modifierNames (control,alt,shift,win) =
        [if win then "Win"
         if control then "Ctrl"
         if alt then "Alt"
         if shift then "Shift"]
    let parts code =
        let flags = (code >>> 8) &&& 0xFF
        let key = enum<Keys>(code &&& 0xFF)
        if key=Keys.None then []
        else modifierNames (flags &&& controlFlag<>0,flags &&& altFlag<>0,flags &&& shiftFlag<>0,flags &&& winFlag<>0) @ [keyName key]
    /// As menus show shortcuts, e.g. "Ctrl+Alt+T"; empty for none.
    let text code = String.Join("+",parts code)
    /// Keys pressed one after another, as "Ctrl+K, Ctrl+C".
    let sequenceText (codes:int list) = String.Join(", ",codes |> List.map text)
    let heldPartsWithWin (modifiers:Keys) (win:bool) =
        modifierNames (modifiers.HasFlag(Keys.Control),modifiers.HasFlag(Keys.Alt),modifiers.HasFlag(Keys.Shift),win)
    /// Kept by the palette for setting a shortcut: taken, it could not set one any more. Keys
    /// Windows uses, such as Alt+F4 or Ctrl+Esc, are the user's to take; one Windows will not
    /// give up is refused as in use when it is set.
    let private reserved =
        [Keys.Alt ||| Keys.Enter,Strings.Shortcuts.usedByPalette]
        |> List.map(fun (keys,why) -> encode keys,why)
    /// Why a key cannot be a shortcut, for one the palette keeps.
    let reservedFor (keyData:Keys) = reserved |> List.tryPick(fun (code,why) -> if code=encode keyData then Some why else None)
    let isReserved (keyData:Keys) = (reservedFor keyData).IsSome
    /// A global shortcut without Ctrl or Alt would swallow ordinary typing.
    let isAcceptable (keyData:Keys) =
        let key = keyData &&& Keys.KeyCode
        not (isModifier key) && (keyData.HasFlag(Keys.Control) || keyData.HasFlag(Keys.Alt) || isFunctionKey key)
    /// A key of the lists, used only in the palette and the window search, never for the whole
    /// desktop: Tab, with Shift or not, may be one too. Keys that type into the box still may not.
    let isAcceptableInList (keyData:Keys) =
        isAcceptable keyData || (keyData &&& Keys.KeyCode)=Keys.Tab && (keyData &&& Keys.Modifiers &&& ~~~Keys.Shift)=Keys.None

    /// A registered hotkey bypasses the focused input control.
    let registeredElsewhere handle code =
        let chord = Bemo.Win32.HotKeyShortcut(HotKeyControlCode=int16 code)
        let id = 0x5371
        if WinUserApi.RegisterHotKey(handle,id,chord.RegisterHotKeyModifierFlags,chord.RegisterHotKeyVirtualKeyCode) then
            WinUserApi.UnregisterHotKey(handle,id) |> ignore
            false
        else Runtime.InteropServices.Marshal.GetLastWin32Error()=1409

/// Registered hotkeys never reach a focused control. Catch conflicts before Windows dispatches
/// them, so recording can explain the refusal without activating the other application.
type ShortcutConflictCapture(owner:Control, refused:Keys -> unit) =
    let target = ShortcutRecording.Target owner
    let mutable active = true
    let captured = KeyGestureSources()
    let handle message (keys:Keys) flags win =
        let key = int (keys &&& Keys.KeyCode)
        let down = message=WindowMessages.WM_KEYDOWN || message=WindowMessages.WM_SYSKEYDOWN
        let up = message=WindowMessages.WM_KEYUP || message=WindowMessages.WM_SYSKEYUP
        let probe() =
            if win || not target.Focused ||
               KeyGestureRouting.wasDown key flags || not (SettingsShortcut.isAcceptable keys) then false
            elif SettingsShortcut.registeredElsewhere IntPtr.Zero (SettingsShortcut.encode keys) then
                target.Post(fun () -> if active then refused keys)
                true
            else false
        Threading.Volatile.Read(&active) && (captured.capture flags).take(key,down,up,probe)

    let hook =
        OS().registerKeyboardLLHook((fun (message,data) ->
            let ctrl,alt,shift,win = SettingsShortcut.hookModifiers data
            let keys = enum<Keys> data.vkCode
                       ||| (if ctrl then Keys.Control else Keys.None)
                       ||| (if shift then Keys.Shift else Keys.None)
                       ||| (if alt then Keys.Alt else Keys.None)
            if handle (message.ToInt32()) keys data.flags win then Some 1 else None), onReset=captured.reset)

    /// The same event path is exercised with a real competing registration on the test desktop.
    member _.Handle(message:int, keys:Keys, ?flags, ?win) =
        handle message keys (defaultArg flags 0) (defaultArg win false)

    interface IDisposable with
        member _.Dispose() =
            Threading.Volatile.Write(&active,false)
            hook.Dispose()
            captured.reset()
