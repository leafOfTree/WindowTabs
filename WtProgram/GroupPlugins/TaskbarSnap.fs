namespace Bemo

open System
open System.Windows.Forms

/// Always read the current style so an app's other changes survive a temporary override.
module TaskbarStyle =
    let private bit = int64 WindowsExtendedStyles.WS_EX_APPWINDOW
    let private read hwnd = WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64()
    let hasButton hwnd = read hwnd &&& bit <> 0L
    let setButton hwnd enabled =
        let current = read hwnd
        let next = if enabled then current ||| bit else current &&& ~~~bit
        if next<>current then
            WinUserApi.SetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE,IntPtr(next)) |> ignore
        hasButton hwnd = enabled

/// The keyboard hook only posts to the owner. All style changes stay on the group STA.
module SnapShortcut =
    let message = 0x8000 + 68
    let winHeld() = Win32Helper.IsKeyPressed(int Keys.LWin) || Win32Helper.IsKeyPressed(int Keys.RWin)
    let matches vk win control alt =
        win && not control && not alt &&
        match vk with
        | VirtualKeyCodes.VK_LEFT | VirtualKeyCodes.VK_UP
        | VirtualKeyCodes.VK_RIGHT | VirtualKeyCodes.VK_DOWN -> true
        | _ -> false

/// Borrow the button only for native window positioning. Explorer would
/// otherwise include the app alongside its proxy in the thumbnail list.
type TaskbarSnap(owns:IntPtr -> bool, refreshActive:IntPtr -> unit) =
    let timer = new Timer(Interval=100)
    let mutable target = IntPtr.Zero
    let reset() =
        timer.Stop()
        target <- IntPtr.Zero
    let finish() =
        let hwnd = target
        reset()
        if hwnd<>IntPtr.Zero && owns hwnd && TaskbarStyle.setButton hwnd false then refreshActive hwnd
    do timer.Tick.Add(fun _ ->
        // Key-up can go to another desktop or window.
        if WinUserApi.GetForegroundWindow()<>target || not(SnapShortcut.winHeld()) then finish())

    member _.prepare(hwnd,foreground,flyoutVisible) =
        if hwnd=foreground && hwnd<>target && not flyoutVisible && owns hwnd then
            finish()
            if TaskbarStyle.setButton hwnd true then
                target <- hwnd
                timer.Start()

    member _.settle hwnd =
        if hwnd=target || not(owns hwnd) then true
        elif TaskbarStyle.setButton hwnd false then
            refreshActive hwnd
            true
        else false

    member _.previewOpened() = finish()
    member _.restore hwnd original =
        if hwnd=target then reset()
        TaskbarStyle.setButton hwnd original |> ignore
    interface IDisposable with
        member _.Dispose() =
            finish()
            timer.Dispose()
