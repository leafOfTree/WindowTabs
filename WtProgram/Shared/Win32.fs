namespace Bemo
open System
open System.Drawing
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Windows.Forms

/// Let Windows see a neutral key while Alt or Win is down so releasing it does not open a menu.
module AltMenuMask =
    let private virtualKey = 0xE8
    /// A recorder may see this unused virtual key in a window message or in an older saved chord.
    let isMaskKey code = (code &&& 0xFF)=virtualKey
    let marker = 0x57544D
    let inputs() =
        [| for flags in [0; SendInputConstants.KEYEVENTF_KEYUP] do
            let mutable keyboard = KEYBDINPUT()
            keyboard.wVk <- int16 virtualKey
            keyboard.dwFlags <- flags
            keyboard.dwExtraInfo <- IntPtr(marker)
            let mutable union = MOUSEKEYBDHARDWAREINPUT()
            union.ki <- keyboard
            let mutable input = INPUT()
            input.``type`` <- 1
            input.mkhi <- union
            yield input |]
    let send() =
        let events = inputs()
        WinUserApi.SendInput(events.Length, events, Marshal.SizeOf(typeof<INPUT>)) |> ignore

/// What WindowTabs holds that the process's own counters do not tell apart, for the Support
/// page's resources: event hooks, and the pictures kept for covered tabs.
module WindowActivationTrace =
    let reported = Event<IntPtr * IntPtr * IntPtr * bool * bool * bool * bool>()

module ResourceCounters =
    let mutable private hooks = 0
    /// Hooks heard from every app on the desktop, not one process.
    let mutable private globalHooks = 0
    let mutable private captureBytes = 0L
    let hookAdded isGlobal =
        Threading.Interlocked.Increment(&hooks) |> ignore
        if isGlobal then Threading.Interlocked.Increment(&globalHooks) |> ignore
    let hookRemoved isGlobal =
        Threading.Interlocked.Decrement(&hooks) |> ignore
        if isGlobal then Threading.Interlocked.Decrement(&globalHooks) |> ignore
    let capturesChanged (delta:int64) = Threading.Interlocked.Add(&captureBytes,delta) |> ignore
    let hookCount() = Threading.Volatile.Read(&hooks)
    let globalHookCount() = Threading.Volatile.Read(&globalHooks)
    let captureByteCount() = Threading.Interlocked.Read(&captureBytes)

/// Tracks windows temporarily parked off-screen by Window.hideOffScreen so discovery
/// does not evict them from their groups while a move or tab drag is in flight.
module OffScreenHiding =
    let private locations = Collections.Concurrent.ConcurrentDictionary<IntPtr, Pt>()
    let mark hwnd (pt:Pt) = locations.[hwnd] <- pt
    let forget hwnd = locations.TryRemove(hwnd) |> ignore
    let isHidden hwnd (location:Pt) =
        match locations.TryGetValue(hwnd) with
        | true, saved when saved = location -> true
        | true, _ ->
            forget hwnd
            false
        | _ -> false

module FullScreenWindow =
    /// The window covers its whole monitor, as one in full screen does; by the same rule as the
    /// full-screen pause, so a maximized window over an auto-hidden taskbar is not taken for one.
    let covers (bounds:Rect) (screen:Rectangle) (maximized:bool) =
        FullScreenApps.Covers(bounds.Rectangle, screen, maximized)

/// The bars an app keeps over its own window, as a remote desktop's connection bar over its
/// full-screen window, that a group's tabs make way for.
module AppBars =
    /// The bars kept, from those seen before that are still a window of the group's, and the ones
    /// over the window in front now. Small ones only, a dialog it owns is not a bar; and where one
    /// rests, not on its way: sliding off the edge it no longer covers the tabs. A bar that hides
    /// keeps its place, so the tabs stay put when it slides back.
    let update (isWindow:IntPtr -> bool) (ownedByGroup:IntPtr -> bool) (window:Rect option) (bars:(IntPtr * Rect) list) (seen:Map<IntPtr,Rect>) =
        let seen = seen |> Map.filter(fun bar _ -> isWindow bar && ownedByGroup bar)
        match window with
        | None -> Map.empty
        | Some window ->
            bars
            |> List.filter(fun (_,bounds) -> bounds.height <= window.height/4 && bounds.y >= window.y)
            |> List.fold(fun (known:Map<IntPtr,Rect>) (bar,bounds) -> known.Add(bar,bounds)) seen

type MouseAction =
    | MouseDown
    | MouseUp
    | MouseDblClick

type MouseButton =
    | MouseLeft
    | MouseMiddle
    | MouseRight

type MouseEvent =
    | MouseMove of Pt
    | MouseClick of (Pt * MouseButton * MouseAction * Keys)
    | MouseLeave

type OSMouse = {
    pt : Pt
    btns : Set2<MouseButton>
    }

and OSWindowPlacement = {
    flags : int
    showCmd: int
    ptMinPosition: Pt
    ptMaxPosition: Pt
    rcNormalPosition: Rect
}

type WinEvent =
    | EVENT_SYSTEM_FOREGROUND = 0x0003
    | EVENT_SYSTEM_MOVESIZESTART = 0x000A
    | EVENT_SYSTEM_MOVESIZEEND = 0x000B
    | EVENT_SYSTEM_SWITCHSTART = 0x0014
    | EVENT_SYSTEM_SWITCHEND = 0x0015
    | EVENT_SYSTEM_DESKTOPSWITCH = 0x0020
    | EVENT_OBJECT_CREATE = 0x8000
    | EVENT_OBJECT_DESTROY = 0x8001
    | EVENT_OBJECT_SHOW = 0x8002
    | EVENT_OBJECT_HIDE = 0x8003
    | EVENT_OBJECT_REORDER = 0x8004
    | EVENT_OBJECT_LOCATIONCHANGE = 0x800B
    | EVENT_OBJECT_NAMECHANGE = 0x800C
    | EVENT_OBJECT_CLOAKED = 0x8017
    | EVENT_OBJECT_UNCLOAKED = 0x8018
    | EVENT_SYSTEM_MINIMIZESTART = 0x0016
    | EVENT_SYSTEM_MINIMIZEEND = 0x0017

module WinEventRanges =
    /// SetWinEventHook includes both endpoints. Never bridge a gap and subscribe to extra events.
    let ofEvents (events:WinEvent list) =
        let extend ranges event =
            match ranges with
            | (first,last)::rest when int event = int last + 1 -> (first,event)::rest
            | _ -> (event,event)::ranges
        events |> List.distinct |> List.sort |> List.fold extend [] |> List.rev

type ShellEvent =
    | HSHELL_WINDOWCREATED = 1
    | HSHELL_WINDOWDESTROYED = 2
    | HSHELL_ACTIVATESHELLWINDOW = 3
    | HSHELL_WINDOWACTIVATED = 4
    | HSHELL_GETMINRECT = 5
    | HSHELL_REDRAW = 6
    | HSHELL_TASKMAN = 7
    | HSHELL_LANGUAGE = 8
    | HSHELL_SYSMENU = 9
    | HSHELL_ENDTASK = 10
    | HSHELL_FLASH = 0x8006
    //sent for maximized windows
    | HSHELL_RUDEAPPACTIVATED = 0x8004

type IWindow =
    abstract member hwnd : IntPtr

/// Work directly with the native snapshot when only handle positions are needed.
module WindowOrder =
    let rank (handles:IntPtr[]) (hwnd:IntPtr) =
        match Array.IndexOf(handles,hwnd) with
        | -1 -> 9999
        | index -> index

    let ranks (handles:IntPtr[]) =
        let positions = Collections.Generic.Dictionary<IntPtr,int>(handles.Length,HashIdentity.Structural)
        handles |> Array.iteri(fun index hwnd -> positions.[hwnd] <- index)
        Map2(positions)

type OS()= 
    member this.getTaskbar() = if this.isWin7OrHigher then Some(ShellApi.GetTaskbar()) else None
    
    member this.isWin7OrHigher =
        // Major > 6 matters once the manifest declares a supportedOS: Windows
        // then reports 10.0, and a plain "Minor >= 1" would read as false.
        let version = System.Environment.OSVersion.Version
        version.Major > 6 || (version.Major = 6 && version.Minor >= 1)
    
    member this.lockForeground() = WinUserApi.LockSetForegroundWindow(1)
    member this.unlockForeground() = WinUserApi.LockSetForegroundWindow(2).ignore

    member this.nullWindow = this.windowFromHwnd(IntPtr.Zero)

    member this.pid = WinBaseApi.GetCurrentProcessId()

    member this.createWindow wndProc style exStyle =
        let hModule = WinBaseApi.GetModuleHandle(IntPtr.Zero)
        let className = Guid.NewGuid().ToString()
        let wndProcDelegate = 
            let wndProc hwnd msg wParam lParam =
                let m = {hwnd=hwnd; msg=msg; wParam=wParam; lParam=lParam}
                wndProc(m)
            WNDPROC(wndProc)
        let delHandle = GCHandle.Alloc(wndProcDelegate)
        let mutable wc = WNDCLASS()
        wc.style <- ClassStyles.CS_DBLCLKS
        wc.lpfnWndProc <- wndProcDelegate
        wc.cbClsExtra <- 0
        wc.cbWndExtra <- 0
        wc.hInstance <- hModule
        wc.hIcon <- IntPtr.Zero
        wc.hCursor <- WinUserApi.LoadCursor(IntPtr.Zero, CursorIds.IDC_ARROW)
        wc.hbrBackground <- IntPtr.Zero
        wc.lpszMenuName <- ""
        wc.lpszClassName <- className
        WinUserApi.RegisterClass(ref wc) |> ignore

        let hwnd = WinUserApi.CreateWindowEx(
            exStyle,
            className,
            "",
            style,
            0, 0,
            0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            hModule,
            IntPtr.Zero
            )

        let mutable disposed = 0
        { 
            new IWindow with
                member this.hwnd = hwnd
            interface IDisposable with
                member this.Dispose() =
                    if Threading.Interlocked.Exchange(&disposed,1)=0 then
                        WinUserApi.DestroyWindow(hwnd).ignore
                        WinUserApi.UnregisterClass(className, hModule).ignore
                        delHandle.Free()
        }


    /// HWNDs are reused. Keep process information only for the lifetime of a lookup.
    member this.windowFromHwnd(hwnd) = Window(hwnd, this)

    member this.registerShellHooks proc : IDisposable =
        let shellHookMsg = WinUserApi.RegisterWindowMessage("SHELLHOOK")
        let handler (msg:Win32Message) =
            if msg.msg = shellHookMsg then
                let hwnd = msg.lParam
                let shellEvent = enum<ShellEvent>(int(msg.wParam))
                proc(hwnd,shellEvent)
            msg.def()

        let iWindow = this.createWindow handler 0 0
        let window = this.windowFromHwnd(iWindow.hwnd)
        window.registerShellHookWindow()
        iWindow :?> IDisposable

    member _.registerKeyboardLLHook(callback, ?onReset) =
        KeyboardHooks.register callback (defaultArg onReset ignore)

    // Caller owns the returned region and should dispose it. The accumulator and
    // the per-monitor regions are dead once union has produced the next one.
    member this.screenRegion =
        Mon.all.fold (new Rgn()) <| fun rgn mon ->
            use previous = rgn
            use monitorRegion = new Rgn(mon.displayRect)
            previous.union(monitorRegion)

    member this.isOnScreen (bounds:Rect) =
        use region = this.screenRegion
        region.containsRect(bounds)

    member this.capture =
        let hwnd = WinUserApi.GetCapture()
        if hwnd = IntPtr.Zero then None
        else Some(hwnd)
    
    member this.foreground =
        this.windowFromHwnd(WinUserApi.GetForegroundWindow())

    member this.windowAtPt (pt:Pt) =
        this.windowFromHwnd(WinUserApi.WindowFromPoint(pt.POINT))

    member this.windowsInZorder = 
        List2(List.ofArray (Win32Helper.GetWindowsInZOrder())).map(this.windowFromHwnd)

    /// The visible top-level windows another program keeps over `owner` as its own, and where they are.
    member this.ownedBars(owner:IntPtr) =
        let own = int this.pid
        Win32Helper.GetWindowsInZOrder() |> List.ofArray |> List.filter(fun hwnd ->
            WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=owner && WinUserApi.IsWindowVisible(hwnd) &&
            Win32Helper.GetWindowProcessId(hwnd)<>own && not(WindowCloaking.IsCloaked hwnd))
        |> List.map(fun hwnd -> hwnd,Win32Helper.GetWindowRectangle(hwnd).Rect)

    member this.windowZorders = WindowOrder.ranks (Win32Helper.GetWindowsInZOrder())

    member this.setZorder(hwnds:List2<IntPtr>) =
        let hdswp = ref(WinUserApi.BeginDeferWindowPos(hwnds.length))
        hwnds.pairwise.iter <| fun (hwndPrev, hwnd) ->
            hdswp := WinUserApi.DeferWindowPos(!hdswp,
                hwnd,
                hwndPrev, 0, 0, 0, 0,
                SetWindowPosFlags.SWP_NOOWNERZORDER |||
                SetWindowPosFlags.SWP_NOMOVE |||
                SetWindowPosFlags.SWP_NOSIZE |||
                SetWindowPosFlags.SWP_NOACTIVATE)
        WinUserApi.EndDeferWindowPos(!hdswp).ignore


    /// Only events about windows themselves, unless `anyObject`.
    member this.setWinEventHook(min:WinEvent, max:WinEvent, proc, pid, tid, ?anyObject:bool) =
        let anyObject = defaultArg anyObject false
        let proc hWinEventHook event hwnd idObject idChild dwEventThread dwmsEventTime =
            if anyObject || idObject = IntPtr.Zero then
                proc hWinEventHook event hwnd idObject idChild dwEventThread dwmsEventTime

        let del = WINEVENTPROC(proc)
        let delHandle = GCHandle.Alloc(del)
        let hhook = WinUserApi.SetWinEventHook(int(min), int(max), IntPtr.Zero, del, pid, tid, 0)
        let isGlobal = pid=0 && tid=0
        let counted = hhook<>IntPtr.Zero
        if counted then ResourceCounters.hookAdded isGlobal
        let mutable disposed = 0
        {
            new IDisposable with
            member this.Dispose() =
                if Threading.Interlocked.Exchange(&disposed,1)=0 then
                    if counted then ResourceCounters.hookRemoved isGlobal
                    try
                        WinUserApi.UnhookWinEvent(hhook).ignore
                        delHandle.Free()
                    with _ -> ()
        }

    member this.setSingleWinEvent (event:WinEvent) proc =
        let proc hWinEventHook _ hwnd idObject idChild dwEventThread dwmsEventTime =
            proc(hwnd)
        this.setWinEventHook(event, event, proc, 0, 0)

    /// Any change in the order of top-level windows. Windows reports it on the desktop window, as
    /// a change to its client area's children, which the window-only filter would drop.
    member this.setTopLevelOrderEvent (proc:unit -> unit) =
        let desktop = WinUserApi.GetDesktopWindow()
        let proc _ _ hwnd _ _ _ _ = if hwnd=desktop then proc()
        this.setWinEventHook(WinEvent.EVENT_OBJECT_REORDER, WinEvent.EVENT_OBJECT_REORDER, proc, 0, 0, anyObject=true)

and
    Window(hwnd:nativeint, os:OS) =
    let mutable cachedPid : Pid option = None

    member this.hwnd = hwnd
    
    member this.mon = Mon.fromHwnd(hwnd)

    override this.ToString() = this.hwnd.ToString()

    member this.pid =
        match cachedPid with
        | Some value -> value
        | None ->
            let value = Pid(Win32Helper.GetWindowProcessId(hwnd))
            cachedPid <- Some value
            value

    member this.tid = Win32Helper.GetWindowThreadId(hwnd)

    member this.zorder = WindowOrder.rank (Win32Helper.GetWindowsInZOrder()) hwnd

    member this.dwmPublishIconicLivePreview (image:Img) =
        if os.isWin7OrHigher then
            let mutable ptClient = POINT(0, 0)
            let hbitmap = image.hbitmap
            try
                let result = DwmApi.DwmSetIconicLivePreviewBitmap(hwnd, hbitmap, ref ptClient, 0)
                if result<0 then Diagnostics.Trace.TraceWarning("DWM Peek bitmap rejected: HRESULT=0x{0:X8}, bitmap={1}, client={2}",result,image.size,this.clientSize)
                result
            finally WinGdiApi.DeleteObject(hbitmap) |> ignore
        else 0

    member this.dwmSetIconicLivePreview (image:Img) = this.dwmPublishIconicLivePreview image |> ignore

    member this.dwmSetIconicThumbnail (image:Img) =
        if os.isWin7OrHigher then
            let hbitmap = image.hbitmap
            try DwmApi.DwmSetIconicThumbnail(hwnd, hbitmap, 0) |> ignore
            finally WinGdiApi.DeleteObject(hbitmap) |> ignore

    member this.style = WinUserApi.GetWindowLong(hwnd, WindowLongFieldOffset.GWL_STYLE)
    member this.styleEx = WinUserApi.GetWindowLong(hwnd, WindowLongFieldOffset.GWL_EXSTYLE)

    member this.hasStyle style = 
        Win32Helper.IntPtrAnd(this.style, nativeint(style)) = nativeint(style)

    member this.hasStyleEx style = 
        Win32Helper.IntPtrAnd(this.styleEx, nativeint(style)) = nativeint(style)

    member this.ptToClient (pt:Pt) = 
        let pt = pt.POINT
        let pt = Win32Helper.ScreenToClient(hwnd, pt)
        pt.ToPoint().Pt

    member this.ptToScreen (pt:Pt) =
        let pt = pt.POINT
        let pt = Win32Helper.ClientToScreen(hwnd, pt)
        pt.ToPoint().Pt

    member this.isWindow = WinUserApi.IsWindow(hwnd)

    member this.isVisible = WinUserApi.IsWindowVisible(hwnd)

    member this.isMinimized = WinUserApi.IsIconic(hwnd)

    member this.showWindow(cmd:int) = WinUserApi.ShowWindow(hwnd, cmd).ignore

    member this.isMaximized = WinUserApi.IsZoomed(hwnd)

    member this.isOwned = WinUserApi.GetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT) <> IntPtr.Zero

    member this.bounds = Win32Helper.GetWindowRectangle(hwnd).Rect

    /// What the user sees: bounds less the invisible resize borders, for drawing next to the window.
    member this.visibleBounds = Win32Helper.GetVisibleWindowRectangle(hwnd).Rect

    member this.size = this.bounds.size

    /// DWM limits Peek bitmaps to the client area, which can be smaller than the outer bounds.
    member this.clientSize =
        let mutable rect = RECT()
        if WinUserApi.GetClientRect(hwnd,&rect) then rect.Rect.size else Sz(0,0)
    
    member this.location = this.bounds.location

    member this.uiThreadInfo = Win32Helper.GetGUIThreadInfo(this.tid)

    member this.isInMoveSize = this.uiThreadInfo.hwndMoveSize = hwnd

    member private this.packagedIcon iconType =
        // UWP apps behind ApplicationFrameHost publish no window icon; use their package icon
        // (cached by AppIcons, so callers never dispose it).
        if this.className = "ApplicationFrameWindow" then
            let size = if iconType = IconTypeCodes.ICON_BIG then SystemInformation.IconSize.Width else SystemInformation.SmallIconSize.Width
            AppIcons.GetPackagedWindowIcon(hwnd, size)
        else null

    member this.icon iconType =
        let packaged = this.packagedIcon iconType
        if not (isNull packaged) then packaged
        else Ico.fromHandle(Win32Helper.GetWindowIcon(hwnd, iconType)).def(System.Drawing.SystemIcons.Application)

    member this.copyIcon iconType =
        let packaged = this.packagedIcon iconType
        if not(isNull packaged) then packaged.Clone() :?> Icon
        else
            match Ico.fromHandle(Win32Helper.GetWindowIcon(hwnd, iconType)) with
            | Some icon -> icon
            | None -> System.Drawing.SystemIcons.Application.Clone() :?> Icon

    member this.iconSmall = this.icon IconTypeCodes.ICON_SMALL

    member this.iconBig = this.icon IconTypeCodes.ICON_BIG

    member this.setIcons(icon:Icon) =
        for size in [IconTypeCodes.ICON_SMALL;IconTypeCodes.ICON_BIG] do
            WinUserApi.SendMessage(hwnd,WindowMessages.WM_SETICON,IntPtr(size),icon.Handle) |> ignore

    member this.text = Win32Helper.GetWindowText(hwnd)

    /// A clipped display caption cannot distinguish documents with a long common prefix.
    member this.fullTitle =
        let rec read (capacity:int) =
            let text = System.Text.StringBuilder(capacity)
            let count = WinUserApi.GetWindowText(hwnd,text,capacity)
            if count<capacity-1 then text.ToString()
            elif capacity>=32769 then ""
            else read (min 32769 (capacity*2))
        read 256
        
    member this.prevZorder =
        os.windowFromHwnd(WinUserApi.GetWindow(hwnd, GetWindowConstants.GW_HWNDPREV))

    member this.placement = 
        let wpStruct = Win32Helper.GetWindowPlacement(hwnd)
        {
            flags = wpStruct.flags
            showCmd = wpStruct.showCmd
            ptMinPosition = wpStruct.ptMinPosition.Pt
            ptMaxPosition = wpStruct.ptMaxPosition.Pt
            rcNormalPosition = wpStruct.rcNormalPosition.Rect
        }

    member this.setPlacement wp =
        let mutable wpStruct = WINDOWPLACEMENT()
        wpStruct.length <- Marshal.SizeOf(wpStruct)
        wpStruct.flags <- wp.flags
        wpStruct.showCmd <- wp.showCmd
        wpStruct.ptMinPosition <- wp.ptMinPosition.POINT
        wpStruct.ptMaxPosition <- wp.ptMaxPosition.POINT
        wpStruct.rcNormalPosition <- wp.rcNormalPosition.RECT
        WinUserApi.SetWindowPlacement(hwnd, ref wpStruct) |> ignore

    member this.setForeground(force) =
        let before = WinUserApi.GetForegroundWindow()
        let activate() =
            let alt = Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_MENU)
            let tab = Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_TAB)
            let accepted = WinUserApi.SetForegroundWindow(hwnd)
            WindowActivationTrace.reported.Trigger(hwnd,before,WinUserApi.GetForegroundWindow(),accepted,force,alt,tab)
        if force then
            let foregroundWindow = WinUserApi.GetForegroundWindow()
            let foregroundTID = Win32Helper.GetWindowThreadId(foregroundWindow)
            let targetTID = Win32Helper.GetWindowThreadId(hwnd)
            if foregroundTID = targetTID then
                activate()
            else
                //this is the most reliable way to ensure we can set foreground, case #729
                //does not matter what key code we send
                WinUserApi.keybd_event(0x3A, 0, 0, AltMenuMask.marker)
                WinUserApi.keybd_event(0x3A, 0, SendInputConstants.KEYEVENTF_KEYUP, AltMenuMask.marker)
                activate()
        else
            activate()

    member this.minimize() = WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_MINIMIZE).ignore
    
    member this.restore() =
        WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_RESTORE) |> ignore
        // ShowWindow reports prior visibility. An elevated window may still be minimized
        // but accept the same Restore command as its system menu.
        if this.isMinimized then
            WinUserApi.PostMessage(hwnd, WindowMessages.WM_SYSCOMMAND, IntPtr(SystemMenuCommandValues.SC_RESTORE), IntPtr.Zero) |> ignore

    member this.close() = WinUserApi.PostMessage(hwnd, WindowMessages.WM_SYSCOMMAND, IntPtr(SystemMenuCommandValues.SC_CLOSE), IntPtr.Zero).ignore

    member this.setForegroundOrRestore(force) =
        if this.isMinimized then
            this.restore()
            if not this.isMinimized && WinUserApi.GetForegroundWindow()<>hwnd then
                this.setForeground(force)
        else 
            this.setForeground(force)
    
    member this.setCapture() = WinUserApi.SetCapture(hwnd).ignore

    member this.releaseCapture() = if this.hasCapture then WinUserApi.ReleaseCapture().ignore

    member this.hasCapture = WinUserApi.GetCapture() = hwnd

    member this.bringToTop() = 
        WinUserApi.BringWindowToTop(hwnd).ignore

    /// Above every other window, its owners with it, without activating it. Activation alone can
    /// leave a window whose owner was set by another process (a combined taskbar's preview) under
    /// other windows: Windows raised the owner, already on top, and not the window.
    member this.raise() =
        WinUserApi.SetWindowPos(hwnd, WindowHandleTypes.HWND_TOP, 0, 0, 0, 0,
            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
    
    member this.insertAfter(hwndInsertAfter:IntPtr) =
        WinUserApi.SetWindowPos(hwnd,
            hwndInsertAfter, 0, 0, 0, 0,
            SetWindowPosFlags.SWP_NOOWNERZORDER |||
            SetWindowPosFlags.SWP_NOMOVE |||
            SetWindowPosFlags.SWP_NOSIZE |||
            SetWindowPosFlags.SWP_NOACTIVATE) |> ignore

    member this.makeTopMost() =
        this.insertAfter(WindowHandleTypes.HWND_TOPMOST)

    member this.makeNotTopMost() =
        if this.isTopMost then
            this.insertAfter(WindowHandleTypes.HWND_NOTOPMOST)

    member this.isTopMost = this.hasStyleEx WindowsExtendedStyles.WS_EX_TOPMOST

    /// A window of an elevated program, such as the frame another tab tool keeps over each window,
    /// refuses to be the reference, so this goes below the nearest window above it that accepts.
    member this.insertAfter(prev:Window) =
        let rec place (after:IntPtr) =
            let placed =
                WinUserApi.SetWindowPos(hwnd,
                    after, 0, 0, 0, 0,
                    SetWindowPosFlags.SWP_NOOWNERZORDER |||
                    SetWindowPosFlags.SWP_NOMOVE |||
                    SetWindowPosFlags.SWP_NOSIZE |||
                    SetWindowPosFlags.SWP_NOACTIVATE)
            if not placed && after <> IntPtr.Zero then
                let above = WinUserApi.GetWindow(after, GetWindowConstants.GW_HWNDPREV)
                if above <> hwnd then place above
        place prev.hwnd

    member this.parent = os.windowFromHwnd(WinUserApi.GetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT))

    member this.setParent (parent:Window) =
        if this.parent.hwnd <> parent.hwnd then
            WinUserApi.SetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT, parent.hwnd).ignore
            this.insertAfter(parent.prevZorder)

    /// Changes the owner but leaves this window where it is in the z-order.
    member this.setOwner (owner:Window) =
        if this.parent.hwnd <> owner.hwnd then
            WinUserApi.SetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT, owner.hwnd).ignore

    member private this.minimizeAnchor =
        // MonitorFromWindow remembers the pre-minimize frame, including a maximized
        // window moved away from the monitor holding its normal restore rectangle.
        let screen = Screen.FromHandle(hwnd)
        let x = screen.Bounds.Left + (screen.Bounds.Width-SystemInformation.MinimizedWindowSize.Width)/2
        let y =
            if Screen.AllScreens |> Array.exists(fun other -> other.Bounds.Contains(x,screen.Bounds.Bottom)) then
                SystemInformation.VirtualScreen.Bottom
            else screen.Bounds.Bottom
        let screenPoint = Pt(x,y)
        let workspacePoint =
            Pt(x,screen.WorkingArea.Bottom-SystemInformation.MinimizedWindowSize.Height)
                .sub(Pt(screen.WorkingArea.Left-screen.Bounds.Left,screen.WorkingArea.Top-screen.Bounds.Top))
        screenPoint,workspacePoint

    member this.needsMinimizeAnchor =
        this.isVisible && not this.isMinimized && this.parent.pid.isCurrentProcess && this.placement.ptMinPosition<>snd this.minimizeAnchor

    /// Includes the minimize destination in an existing placement update to avoid an extra SetWindowPlacement call.
    member this.withMinimizeAnchor(wp:OSWindowPlacement) =
        if this.isVisible && not this.isMinimized && this.parent.pid.isCurrentProcess &&
           (wp.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED || wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL || wp.showCmd=ShowWindowCommands.SW_SHOWNOACTIVATE) then
            let _,anchor = this.minimizeAnchor
            let normalBounds =
                if wp.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED then
                    let screen = Screen.FromHandle(hwnd)
                    let restoreScreen = Screen.FromRectangle(wp.rcNormalPosition.Rectangle)
                    if screen.DeviceName<>restoreScreen.DeviceName then
                        wp.rcNormalPosition.move(screen.Bounds.Left-restoreScreen.Bounds.Left,screen.Bounds.Top-restoreScreen.Bounds.Top)
                    else wp.rcNormalPosition
                else wp.rcNormalPosition
            { wp with
                flags=wp.flags ||| WindowPlacementFlags.WPF_SETMINPOSITION
                ptMinPosition=anchor
                rcNormalPosition=normalBounds }
        else wp

    /// Set the destination before minimizing, so both animations use the same monitor.
    member this.prepareMinimizeAnchor(isCurrent:unit -> bool) =
        if isCurrent() && this.needsMinimizeAnchor then
            let bounds = this.bounds
            let previous = this.prevZorder.hwnd
            let wp = this.placement
            let _,anchor = this.minimizeAnchor
            let normalBounds =
                let screen = Screen.FromHandle(hwnd)
                let restoreScreen = Screen.FromRectangle(wp.rcNormalPosition.Rectangle)
                if this.isMaximized && screen.DeviceName<>restoreScreen.DeviceName then
                    // Windows rejects a minimize destination on a different monitor from
                    // the normal restore frame, even while the maximized frame is there.
                    wp.rcNormalPosition.move(screen.Bounds.Left-restoreScreen.Bounds.Left,screen.Bounds.Top-restoreScreen.Bounds.Top)
                else wp.rcNormalPosition
            this.setPlacement({
                wp with
                    flags=wp.flags ||| WindowPlacementFlags.WPF_SETMINPOSITION
                    ptMinPosition=anchor
                    rcNormalPosition=normalBounds
                    showCmd=if wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL then ShowWindowCommands.SW_SHOWNOACTIVATE else wp.showCmd})
            if isCurrent() then
                // WINDOWPLACEMENT remembers the unsnapped restore rectangle.
                if wp.showCmd=ShowWindowCommands.SW_SHOWNORMAL && this.bounds<>bounds then this.move(bounds)
                if isCurrent() && not this.isMinimized && previous<>IntPtr.Zero && WinUserApi.IsWindow(previous) then this.insertAfter(previous)

    /// Realigns Chromium's cross-process GPU child window ("Intermediate D3D Window") to (0, 0)
    /// when a concurrent placement leaves it permanently offset in parent client coordinates.
    member this.realignCompositionChild() : bool =
        if not this.isWindow || this.isMinimized then false else
        let alignChild (child:IntPtr) =
            if not (WinUserApi.IsWindow child) then false else
            let parent = WinUserApi.GetParent child
            if parent=IntPtr.Zero || not (WinUserApi.IsWindow parent) then false else
            let mutable origin = POINT()
            let mutable rect = RECT()
            if WinUserApi.ClientToScreen(parent, &origin) <> 0 && WinUserApi.GetWindowRect(child, &rect) &&
               (rect.Left <> origin.X || rect.Top <> origin.Y) then
                WinUserApi.SetWindowPos(
                    child, IntPtr.Zero, 0, 0, 0, 0,
                    SetWindowPosFlags.SWP_NOSIZE |||
                    SetWindowPosFlags.SWP_NOZORDER |||
                    SetWindowPosFlags.SWP_NOACTIVATE |||
                    SetWindowPosFlags.SWP_NOOWNERZORDER |||
                    SetWindowPosFlags.SWP_ASYNCWINDOWPOS) |> ignore
                true
            else false
        let mutable foundDirect = false
        let mutable realigned = false
        let mutable after = IntPtr.Zero
        let mutable next = WinUserApi.FindWindowEx(hwnd, after, "Intermediate D3D Window", null)
        while next <> IntPtr.Zero do
            foundDirect <- true
            if alignChild next then realigned <- true
            after <- next
            next <- WinUserApi.FindWindowEx(hwnd, after, "Intermediate D3D Window", null)
        if not foundDirect && this.className <> "Chrome_WidgetWin_1" then
            WinUserApi.EnumChildWindows(hwnd, WNDENUMPROC(fun child _ ->
                if Win32Helper.IsClass(child, "Intermediate D3D Window") && alignChild child then
                    realigned <- true
                true), IntPtr.Zero) |> ignore
        realigned

    /// Owned minimized windows otherwise leave a small title bar above the taskbar.
    member this.parkIfMinimized() =
        let bar = this.bounds
        if this.isMinimized && this.parent.pid.isCurrentProcess then
            let anchor,_ = this.minimizeAnchor
            if bar.location<>anchor then
                WinUserApi.SetWindowPos(hwnd, IntPtr.Zero, anchor.x, anchor.y, 0, 0,
                SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE).ignore

    member this.showNoActivate() = WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_SHOWNOACTIVATE).ignore

    member this.update(image:Img, location:Pt, alpha) =       
        use imageWithBg = new Bitmap(image.width, image.height)
        do
            use gfx = Graphics.FromImage(imageWithBg)
            use brush = new SolidBrush(Color.Transparent)
            gfx.FillRectangle(brush, new Rectangle(Point.Empty, image.size.Size))
            gfx.DrawImage(image.bitmap, Point.Empty)
        Win32Helper.UpdateLayeredWindow(hwnd, location.Point, imageWithBg, alpha)
        this.showNoActivate()
    
    member this.updateLocation(location:Pt) =       
        Win32Helper.UpdateLayeredWindow(hwnd, location.Point)

    member this.hide() = WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_HIDE) |> ignore

    member this.destroy() = 
        WinUserApi.DestroyWindow(hwnd).ignore

    member this.defWndProc(msg, wParam, lParam) = WinUserApi.DefWindowProc(hwnd, msg, wParam, lParam)
        
    member this.setAppId appId = Win32Helper.SetWindowAppId(hwnd, appId) |> ignore
    
    member this.dwmInvalidateIconicBitmaps() = 
        if os.isWin7OrHigher then
            DwmApi.DwmInvalidateIconicBitmaps(hwnd) |> ignore

    member this.dwmSetAttribute attribute value =
        if os.isWin7OrHigher then
            let mutable value = value
            DwmApi.DwmSetWindowAttribute(
                hwnd, 
                attribute,
                ref value,
                Marshal.SizeOf(typeof<int>)) |> ignore

    member this.move (bounds:Rect) =
        WinUserApi.MoveWindow(
            hwnd,
            bounds.x,
            bounds.y,
            bounds.width,
            bounds.height,
            true) |> ignore

    member this.setText text = WinUserApi.SetWindowText(hwnd, text) |> ignore
    
    member this.className = Win32Helper.GetClassName(hwnd)

    member this.isConsoleWindow = this.className = "ConsoleWindowClass"

    member this.isAltTabWindow =
        WinUserApi.IsWindowVisible(hwnd) &&
        this.isOwned.not &&
        int(this.styleEx) &&& WindowsExtendedStyles.WS_EX_TOOLWINDOW = 0 &&
        not (WindowCloaking.IsHiddenOnCurrentDesktop hwnd)
    
    member this.registerShellHookWindow() = WinUserApi.RegisterShellHookWindow(this.hwnd) |> ignore 

    member this.registerHotKey(id, fsModifiers, vk, noRepeat) =  
        let fsModifiers = 
            if noRepeat && os.isWin7OrHigher then fsModifiers ||| HotKeyConstants.MOD_NOREPEAT
            else fsModifiers
        WinUserApi.RegisterHotKey(hwnd, id, fsModifiers, vk)

    member this.unregisterHotKey(id) =
        WinUserApi.UnregisterHotKey(hwnd, id)

    /// The process and thread whose events are the window's. A console window reports its client,
    /// as cmd.exe, but conhost raises its events: they are heard from conhost's process, any
    /// thread. Hooked across the desktop instead, each of its events heard every cursor and caret
    /// move of every app. Only when conhost cannot be read, as by a 32-bit WindowTabs on 64-bit
    /// Windows, is it still heard from everywhere.
    member this.eventSource =
        if this.isConsoleWindow then ConsoleHost.ProcessId(this.pid.pid),0
        else this.pid.pid, this.tid

    member internal this.setWinEventHooksFrom (pid,tid) events handler =
        let reorder = WinEvent.EVENT_OBJECT_REORDER
        let desktop = WinUserApi.GetDesktopWindow()
        let receive _ event target idObject _ _ _ =
            let evt = enum<WinEvent> event
            // Top-level reordering is reported on the desktop's client area by the app thread.
            // Other events in the same range, including hide, still concern only the window itself.
            if evt=reorder then
                if target=desktop then handler evt
            elif target=hwnd && idObject=IntPtr.Zero then handler evt
        let hooks = new LifetimeScope(ignore)
        try
            for first,last in WinEventRanges.ofEvents events do
                let includeDesktop = first<=reorder && reorder<=last
                hooks.Own(os.setWinEventHook(first,last,receive,pid,tid,anyObject=includeDesktop)) |> ignore
            hooks :> IDisposable
        with _ ->
            (hooks :> IDisposable).Dispose()
            reraise()

    member this.setWinEventHooks events handler =
        this.setWinEventHooksFrom this.eventSource events handler

    member this.setWinEventHook (event:WinEvent) handler =
        this.setWinEventHooks [event] (fun _ -> handler())

    member this.trackMouseLeave() =
        let mutable tme = TRACKMOUSEEVENT()
        tme.cbSize <- Marshal.SizeOf(tme)
        tme.dwFlags <- TrackMouseEventFlags.TME_LEAVE
        tme.hwndTrack <- hwnd
        WinUserApi.TrackMouseEvent(ref tme) |> ignore

    static member offScreenPoint(monitors:List<Rect>) =
        match monitors with
        | [] -> Pt(10000, 10000)
        | _ ->
            let right = monitors |> List.map(fun r -> r.right) |> List.max
            let bottom = monitors |> List.map(fun r -> r.bottom) |> List.max
            Pt(right + 100, bottom + 100)

    /// Moves the window outside every display with SetWindowPos; SetWindowPlacement
    /// clamps off-screen coordinates back onto a monitor.
    member this.hideOffScreen (size:Sz option) =
        if this.isMinimized then
            this.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
        let corner = Window.offScreenPoint (Mon.all.list |> List.map(fun monitor -> monitor.displayRect))
        OffScreenHiding.mark hwnd corner
        let flags =
            SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOOWNERZORDER
        match size with
        | Some sz ->
            WinUserApi.SetWindowPos(hwnd, IntPtr.Zero, corner.x, corner.y, sz.width, sz.height, flags) |> ignore
        | None ->
            WinUserApi.SetWindowPos(hwnd, IntPtr.Zero, corner.x, corner.y, 0, 0, flags ||| SetWindowPosFlags.SWP_NOSIZE) |> ignore
        if this.mon.IsNone then
            OffScreenHiding.mark hwnd this.bounds.location

    override this.Equals(yobj) =
        match yobj with
        | :? Window as yobj -> this.hwnd = yobj.hwnd
        | _ -> false
    override this.GetHashCode() = hash this.hwnd
    interface System.IComparable with
      member this.CompareTo yobj =
          match yobj with
          | :? Window as yobj -> compare this.hwnd yobj.hwnd
          | _ -> failwith "cannot compare values of different types"

and Pid(pid:int) =
    let os = OS()
    let Cell = CellScope()

    member this.pid = pid
    
    member this.isCurrentProcess = this.pid = os.pid

    /// Reading an elevated app's name needs less access than reading its command line.
    member this.processPath = Cell.cacheProp this <| fun() ->
        let handle = WinBaseApi.OpenProcess(ProcessAccessRights.PROCESS_QUERY_LIMITED_INFORMATION, false, pid)
        if handle=IntPtr.Zero then "" else
        try
            let read (capacity:int) =
                let mutable size = capacity
                let buffer = StringBuilder(size)
                if WinBaseApi.QueryFullProcessImageName(handle,0,buffer,&size) then buffer.ToString() else ""
            let path = read 512
            if path="" && Marshal.GetLastWin32Error()=122 then read 32768 else path
        finally WinBaseApi.CloseHandle(handle) |> ignore

    member this.canQueryProcess = not(String.IsNullOrWhiteSpace this.processPath)

    member this.exeName = Path.GetFileName(this.processPath).ToLower()

    /// The command line the process was started with; empty when it cannot be read.
    member this.commandLine = Cell.cacheProp this <| fun() ->
        match ProcessCommandLine.Read(this.pid) with
        | null -> ""
        | line -> line

    /// The program's own description (e.g. "Windows Explorer"), or its file name without ".exe".
    member this.appName = Cell.cacheProp this <| fun() ->
        let description =
            try System.Diagnostics.FileVersionInfo.GetVersionInfo(this.processPath).FileDescription
            with _ -> null
        if String.IsNullOrWhiteSpace description then Path.GetFileNameWithoutExtension(this.processPath)
        else description.Trim()

and Win32Message = {
    hwnd : IntPtr
    msg : int
    wParam : nativeint
    lParam : nativeint
    } with
    member this.def() = WinUserApi.DefWindowProc(this.hwnd, this.msg, this.wParam, this.lParam)

[<AutoOpen>]
module WindowExtensions =
    type System.IntPtr with
        member this.hiword = WinDefApi.HIWORD(this)
        member this.loword = WinDefApi.LOWORD(this)
        member this.size = Sz(this.hiword.int32, this.loword.int32)
        member this.location = Pt(this.loword.int32, this.hiword.int32)

/// The marker distinguishes our topmost windows during discovery and survives an interrupted session.
module GroupTopmost =
    let private key = "WindowTabs.GroupTopmost.v1"
    let marked hwnd = WinUserApi.GetProp(hwnd,key)<>IntPtr.Zero
    let private remember (window:Window) =
        marked window.hwnd || WinUserApi.SetProp(window.hwnd,key,IntPtr(if window.isTopMost then 2 else 1))
    /// Raising an owner can also raise another member before its turn.
    let pinAll windows =
        let remembered = List.filter remember windows
        for window in remembered do window.makeTopMost()
    let release (window:Window) =
        match WinUserApi.GetProp(window.hwnd,key).ToInt32() with
        | 1 ->
            window.makeNotTopMost()
            if not window.isTopMost then WinUserApi.RemoveProp(window.hwnd,key) |> ignore
        | 2 ->
            if not window.isTopMost then window.makeTopMost()
            if window.isTopMost then WinUserApi.RemoveProp(window.hwnd,key) |> ignore
        | _ -> ()

/// Remember which windows the drag hid so a replacement instance can show them again.
module BatchDragWindows =
    let private key = "WindowTabs.HiddenForDrag.v1"
    let isHidden hwnd = WinUserApi.GetProp(hwnd,key)<>IntPtr.Zero
    let private visibility hwnd flag =
        WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,0,0,0,0,flag ||| SetWindowPosFlags.SWP_NOACTIVATE |||
            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER |||
            SetWindowPosFlags.SWP_NOOWNERZORDER ||| SetWindowPosFlags.SWP_ASYNCWINDOWPOS)
    let restore hwnd =
        if WinUserApi.GetProp(hwnd,key)<>IntPtr.Zero && visibility hwnd SetWindowPosFlags.SWP_SHOWWINDOW then
            WinUserApi.RemoveProp(hwnd,key) |> ignore
    let hide hwnd =
        if WinUserApi.IsWindowVisible hwnd && not(WinUserApi.IsIconic hwnd) && WinUserApi.SetProp(hwnd,key,IntPtr(1)) then
            if not(visibility hwnd SetWindowPosFlags.SWP_HIDEWINDOW) then WinUserApi.RemoveProp(hwnd,key) |> ignore

/// Store the return point on the foreign window so a replacement instance can recover it.
module IndependentWindowParking =
    let private xKey = "WindowTabs.ParkedX.v1"
    let private yKey = "WindowTabs.ParkedY.v1"
    let private restoredXKey = "WindowTabs.RestoredX.v1"
    let private encode value = nativeint (value * 2 + 1)
    let private decode (value:IntPtr) = (int value - 1) / 2
    let parked hwnd = WinUserApi.GetProp(hwnd,xKey)<>IntPtr.Zero
    let fixedSize (window:Window) =
        window.hasStyle WindowsStyles.WS_MINIMIZEBOX &&
        not (window.hasStyle WindowsStyles.WS_MAXIMIZEBOX || window.hasStyle WindowsStyles.WS_THICKFRAME)
    let move hwnd (point:Pt) =
        WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,point.x,point.y,0,0,
            SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_ASYNCWINDOWPOS)
    let private readPoint hwnd xKey =
        let x,y = WinUserApi.GetProp(hwnd,xKey),WinUserApi.GetProp(hwnd,yKey)
        if x<>IntPtr.Zero && y<>IntPtr.Zero then Some(Pt(decode x,decode y)) else None
    let private savedPoint hwnd = readPoint hwnd xKey
    let locationBeforeDrag (window:Window) =
        match savedPoint window.hwnd with
        | Some point -> point
        | None when window.mon.IsNone -> readPoint window.hwnd restoredXKey |> Option.defaultValue window.bounds.location
        | None -> window.bounds.location
    let private parkingX() =
        let right = Mon.all.list |> List.maxBy(fun monitor -> monitor.displayRect.right)
        right.displayRect.right+32
    /// An app can leave one pixel on screen when parked. Recover that saved point too,
    /// while leaving a deliberately overhanging window with a reachable title bar alone.
    let private reachablePoint hwnd (point:Pt) =
        let size = Win32Helper.GetWindowRectangle(hwnd).Size
        let title = Rectangle(point.x,point.y,max 1 size.Width,max 1 (min size.Height (Dpi.scale 32)))
        let area = Screen.FromRectangle(title).WorkingArea
        let overlap = Rectangle.Intersect(area,title)
        if overlap.Width>=min title.Width (Dpi.scale 48) && overlap.Height>=min title.Height (Dpi.scale 12) then point
        else Pt(area.Left + max 0 ((area.Width-size.Width)/2),area.Top + max 0 ((area.Height-size.Height)/2))
    let restoreAt hwnd point =
        if move hwnd point then
            // A posted move can succeed before the app has returned to the monitor.
            // Keep its destination even after it stops counting as a parked tab.
            if WinUserApi.SetProp(hwnd,restoredXKey,encode point.x) && WinUserApi.SetProp(hwnd,yKey,encode point.y) then
                WinUserApi.RemoveProp(hwnd,xKey) |> ignore
    let restore hwnd =
        savedPoint hwnd |> Option.iter (reachablePoint hwnd >> restoreAt hwnd)
    /// Older copies could leave a grouped window at our parking column with neither coordinate.
    let recoverUnmarked (window:Window) =
        if window.isVisible && not window.isMinimized && window.mon.IsNone && window.bounds.x=parkingX() then
            let point = readPoint window.hwnd restoredXKey |> Option.defaultWith(fun () -> window.bounds.location)
            restoreAt window.hwnd (reachablePoint window.hwnd point)
    let returnPoint stripAbove (front:Window) (window:Window) =
        // Restoring a parked tab posts its move to the app. Its off-screen frame must
        // not become the return point for the next tab while that move is pending.
        if front.mon.IsNone then
            if parked window.hwnd || window.mon.IsNone then None else Some window.bounds.location
        elif not front.isMaximized then Some front.bounds.location
        elif parked window.hwnd then None
        else
            // A maximized frame extends past the monitor. Keep the tab at its last normal
            // position on this monitor, with enough space for the strip above its title.
            let area = (Screen.FromHandle(front.hwnd).WorkingArea).Rect
            let bounds = window.bounds
            let clamp low high value = max low (min high value)
            let top = area.top + stripAbove - (window.visibleBounds.top - bounds.top)
            // A tall restored window can deliberately extend below its monitor. Fitting
            // its bottom edge as well would pull its title and tabs back to the top.
            let bottom = if window.mon=front.mon then area.bottom - max 1 (Dpi.scale 32)
                         else area.bottom-bounds.height
            Some(Pt(clamp area.left (area.right-bounds.width) bounds.x,
                    clamp top bottom bounds.y))
    let park (window:Window) (anchor:Pt) =
        let hwnd = window.hwnd
        // A maximized tab must return to its own monitor, with its OS restore rectangle intact.
        let anchor =
            if window.isMaximized && parked hwnd then
                Pt(decode (WinUserApi.GetProp(hwnd,xKey)),decode (WinUserApi.GetProp(hwnd,yKey)))
            elif window.isMaximized then window.bounds.location
            else anchor
        if not window.isMinimized &&
           WinUserApi.SetProp(hwnd,yKey,encode anchor.y) && WinUserApi.SetProp(hwnd,xKey,encode anchor.x) then
            let point = Pt(parkingX(),anchor.y)
            if window.bounds.location<>point then move hwnd point |> ignore

    /// The return point belongs to this window, including while another tab is dragged.
    let parkInPlace (window:Window) =
        if window.mon.IsSome then
            let point = savedPoint window.hwnd |> Option.defaultWith(fun () -> window.bounds.location)
            park window (if window.isMaximized then point else reachablePoint window.hwnd point)
