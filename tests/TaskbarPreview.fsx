// Preview ownership and native HBITMAP lifecycle without touching the taskbar.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open Bemo

let check condition message = if not condition then failwith message
let disposed (bitmap:Bitmap) =
    try bitmap.Width |> ignore; false
    with :? ArgumentException -> true

let main() =
    // AddTab alone doesn't replace a blank copy on the other taskbar.
    let owner = IntPtr 73
    let renew remove add =
        let calls = ResizeArray<string * IntPtr>()
        TaskbarRegistration.renew
            (fun h -> calls.Add("remove",h); remove())
            (fun h -> calls.Add("add",h); add())
            (fun h -> calls.Add("restore",h)) owner
        check (calls |> Seq.forall(fun (_,h) -> h=owner)) "Renewal touched a member instead of its group"
        calls |> Seq.map fst |> Seq.toList
    let ok() = 0
    check (renew ok ok = ["remove";"add"]) "Desktop return did not replace the stale taskbar entry exactly once"
    check (renew (fun () -> failwith "Explorer restarted") ok = ["remove";"add"]) "A removal error skipped AddTab"
    let mutable failed = false
    let retry() = if failed then 0 else failed <- true; -1
    check (renew ok retry = ["remove";"add";"add"]) "A failed add removed the taskbar entry twice"
    check (renew ok (fun () -> failwith "Explorer unavailable") = ["remove";"add";"add";"restore"])
          "An unavailable shell left the host without a fallback"
    let strip = [IntPtr(4);IntPtr(1);IntPtr(2);IntPtr(3)]
    let previews = ResizeArray<IntPtr>([IntPtr(1);IntPtr(2);IntPtr(3);IntPtr(4)])
    let place hwnd next =
        previews.Remove hwnd |> ignore
        if next=IntPtr.Zero then previews.Add hwnd else previews.Insert(previews.IndexOf next,hwnd)
    TaskbarPreview.applyOrder place strip
    check (List.ofSeq previews=strip) "The first tab remained last in the preview list"
    TaskbarPreview.applyOrder (fun hwnd next -> if hwnd<>IntPtr(2) then place hwnd next) strip
    check (List.ofSeq previews=strip) "A missed registration-time move rotated correctly ordered previews"
    let registered = ResizeArray<IntPtr>()
    let mutable status = ""
    let mutable selected = IntPtr.Zero
    let mutable refuse = false
    let register hwnd =
        registered.Add hwnd
        if refuse then -2147467259 else previews.Add hwnd; 0
    let order hwnd next =
        if not (previews.Contains hwnd) || (next<>IntPtr.Zero && not (previews.Contains next)) then -1
        else place hwnd next; 0
    let tabs = TaskbarPreview.Registrations(register,order,(fun hwnd -> selected <- hwnd; 0),(fun s -> status <- s))
    let sync restart = tabs.Sync(strip,strip.Head,restart)
    previews.Clear()
    check (not (sync true) && registered.Count=0 && status.StartsWith("waiting")) "Registered before the button existed"
    tabs.ButtonCreated()
    check (not (sync true) && List.ofSeq previews=strip && selected=strip.Head) "Initial registration lost order or selection"
    registered.Clear()
    previews.Remove(IntPtr(2)) |> ignore
    tabs.ButtonCreated()
    check (not (sync true) && List.ofSeq registered=[IntPtr(2)] && List.ofSeq previews=strip) "Did not repair just the lost tab"
    previews.Clear()
    refuse <- true
    check (sync true && sync false && not (sync false) && status="failed 0/4 RegisterTab=0x80004005") "Registration retries did not stop"
    check (sync true) "A new event did not restart recovery"
    refuse <- false
    check (not (sync false) && List.ofSeq previews=strip && status="ok 4/4") "Delayed recovery failed"
    check (not (TaskbarPreview.needsBadgeSource "CabinetWClass") &&
           not (TaskbarPreview.needsBadgeSource "ExploreWClass") &&
           TaskbarPreview.needsBadgeSource "Chrome_WidgetWin_1")
        "Explorer registered duplicate native previews or other apps lost their notification badges"
    // Combined taskbar command routing: toggle minimize when in front, reverse immediately while
    // minimizing, debounce duplicate shell retries, and preserve Win+D / external-restore protection.
    check (TaskbarPreview.decideCommand true false false false false false false false true = TaskbarPreview.MinimizeGroup) "SC_MINIMIZE on open group did not minimize"
    check (TaskbarPreview.decideCommand true false false false false false true true false = TaskbarPreview.IgnoreCommand) "Repeated SC_MINIMIZE on idle minimized group did not stay ignored"
    check (TaskbarPreview.decideCommand true false false true false false true true false = TaskbarPreview.MinimizeGroup) "SC_MINIMIZE during active restore did not switch to minimize"
    check (TaskbarPreview.decideCommand false true false false false false true false false = TaskbarPreview.RestoreGroup) "Bulk SC_RESTORE with minimized members did not restore"
    check (TaskbarPreview.decideCommand false true false false false false false false true = TaskbarPreview.IgnoreCommand) "Bulk SC_RESTORE on already-shown foreground group minimized it"
    check (TaskbarPreview.decideCommand false true true false false false false false true = TaskbarPreview.RestoreGroup) "Bulk SC_RESTORE while minimizing did not reverse to restore"
    check (TaskbarPreview.decideCommand false false true false false false false false true = TaskbarPreview.RestoreGroup) "SC_RESTORE while minimizing did not reverse immediately"
    check (TaskbarPreview.decideCommand false false true false false false true true false = TaskbarPreview.RestoreGroup) "SC_RESTORE while minimizing (iconic) did not reverse immediately"
    check (TaskbarPreview.decideCommand false false false true true false false false true = TaskbarPreview.IgnoreCommand) "SC_RESTORE during restore debounce was not ignored"
    check (TaskbarPreview.decideCommand false false false true true false true true false = TaskbarPreview.IgnoreCommand) "SC_RESTORE during restore debounce re-entered restore"
    check (TaskbarPreview.decideCommand false false false true false false false false true = TaskbarPreview.MinimizeGroup) "SC_RESTORE after debounce while followers finish did not minimize immediately"
    check (TaskbarPreview.decideCommand false false false true false false true false false = TaskbarPreview.MinimizeGroup) "SC_RESTORE after debounce while followers finish (focus on taskbar) did not minimize immediately"
    check (TaskbarPreview.decideCommand false false false false false false true true false = TaskbarPreview.RestoreGroup) "SC_RESTORE on fully minimized group did not restore"
    check (TaskbarPreview.decideCommand false false false false false true true true false = TaskbarPreview.RestoreGroup) "SC_RESTORE on fully minimized group did not restore even after external restore"
    check (TaskbarPreview.decideCommand false false false false false true false false true = TaskbarPreview.IgnoreCommand) "SC_RESTORE right after external restore (Win+D / shell retry) minimized the group"
    check (TaskbarPreview.decideCommand false false false false false false false false true = TaskbarPreview.MinimizeGroup) "SC_RESTORE right after taskbar-button restore did not minimize"
    check (TaskbarPreview.decideCommand false false false false false false false false false = TaskbarPreview.ActivateGroup) "SC_RESTORE on unminimized background group did not activate"
    check (TaskbarPreview.decideCommand false false false false false false true false false = TaskbarPreview.RestoreGroup) "SC_RESTORE on partially minimized background group did not restore"
    // Win+D / Win+M / Win+Shift+M and multi-proxy burst coordination.
    do
        let mutable nowMs = 100L
        let desktopHwnd = IntPtr(900)
        let trayHwnd = IntPtr(901)
        let w1, w2, w3 = IntPtr(101), IntPtr(102), IntPtr(103)
        let p1, p2 = IntPtr(201), IntPtr(202)
        let iconic = Collections.Generic.HashSet<IntPtr>()
        let state =
            ShowDesktopState(
                now=(fun () -> nowMs),
                isShellDesktop=(fun h -> h = IntPtr.Zero || h = desktopHwnd || h = trayHwnd),
                isIconic=(fun h -> iconic.Contains h),
                isWindow=(fun h -> h <> IntPtr.Zero),
                isDesktopSurface=(fun h -> h = desktopHwnd))
        let mutable restoreEvents = 0
        state.bulkRestoreStarted.Add(fun () -> restoreEvents <- restoreEvents + 1)
        state.observeForeground w2
        state.observeForeground w1
        // 1st Win+D snapshots foreground + MRU order and enters BulkMinimizing -> ShowingDesktop.
        state.notifyWinD w1
        check (state.isBulkMinimizing() && state.shouldSuppressFlash() && not (state.isBulkRestoring())) "1st Win+D did not enter BulkMinimizing"
        check (state.savedRestoreSnapshot() = (w1, [w1; w2])) "1st Win+D did not snapshot foreground and MRU order"
        iconic.Add w1 |> ignore
        iconic.Add w2 |> ignore
        nowMs <- nowMs + 700L
        check (not (state.isBulkMinimizing())) "BulkMinimizing did not advance to ShowingDesktop"
        // 2nd Win+D enters BulkRestoring, fires bulkRestoreStarted once, suppresses flash and returns BulkRestore.
        state.notifyWinD desktopHwnd
        check (state.isBulkRestoring() && state.shouldSuppressFlash() && restoreEvents = 1) "2nd Win+D did not start BulkRestoring"
        check (state.observeProxyCommand(p1, false, desktopHwnd) = BulkRestore) "Proxy SC_RESTORE during Win+D restore was not BulkRestore"
        check (restoreEvents = 1) "Repeated proxy SC_RESTORE fired bulkRestoreStarted more than once"
        // Calling Win+D again while BulkRestoring must immediately switch back to BulkMinimizing, keeping the snapshot.
        state.notifyWinD desktopHwnd
        check (state.isBulkMinimizing() && not (state.isBulkRestoring())) "Win+D during BulkRestoring did not switch back to BulkMinimizing"
        check (state.savedRestoreSnapshot() = (w1, [w1; w2])) "Win+D during BulkRestoring lost the saved restore snapshot"
        state.notifyWinD desktopHwnd
        check (state.isBulkRestoring() && restoreEvents = 2) "Follow-up Win+D did not switch back to BulkRestoring"
        nowMs <- nowMs + 700L
        check (not (state.isBulkRestoring())) "BulkRestoring did not return to Idle after 600ms"
        nowMs <- nowMs + 900L
        check (not (state.shouldSuppressFlash())) "Flash suppression did not expire"
        // Win+M / Win+Shift+M transitions.
        iconic.Clear()
        state.observeForeground w3
        state.notifyWinM w3
        check (state.isBulkMinimizing() && fst (state.savedRestoreSnapshot()) = w3) "Win+M did not snapshot and enter BulkMinimizing"
        state.notifyWinShiftM()
        check (state.isBulkRestoring() && restoreEvents = 3) "Win+Shift+M did not enter BulkRestoring"
        // Multi-proxy SC_MINIMIZE burst with normal foreground waits for 2nd proxy; shell/tray foreground enters immediately.
        state.reset()
        restoreEvents <- 0
        iconic.Clear()
        state.observeForeground w2
        state.observeForeground w1
        state.observeProxyCommand(p1, true, w1) |> ignore
        check (not (state.isBulkMinimizing())) "Single proxy SC_MINIMIZE with normal foreground should not enter BulkMinimizing"
        state.observeProxyCommand(p2, true, w1) |> ignore
        check (state.isBulkMinimizing() && fst (state.savedRestoreSnapshot()) = w1) "Multi-proxy SC_MINIMIZE burst did not enter BulkMinimizing"
        state.reset()
        iconic.Clear()
        state.observeForeground w2
        state.observeForeground w1
        state.observeProxyCommand(p1, true, IntPtr.Zero) |> ignore
        check (not (state.isBulkMinimizing())) "Single proxy SC_MINIMIZE with null foreground should not enter BulkMinimizing"
        state.reset()
        iconic.Clear()
        state.observeForeground w2
        state.observeForeground w1
        state.observeProxyCommand(p1, true, trayHwnd) |> ignore
        check (state.isBulkMinimizing() && fst (state.savedRestoreSnapshot()) = w1) "Show Desktop corner SC_MINIMIZE with tray foreground did not enter BulkMinimizing immediately"
        // SC_RESTORE while still inside BulkMinimizing defers as MaybeBulkRestore on Proxy 1 and promotes on Proxy 2.
        check (state.observeProxyCommand(p1, false, trayHwnd) = MaybeBulkRestore) "First proxy SC_RESTORE while BulkMinimizing should defer as MaybeBulkRestore"
        check (state.observeProxyCommand(p2, false, trayHwnd) = BulkRestore && state.isBulkRestoring() && restoreEvents = 1) "Second proxy SC_RESTORE while BulkMinimizing did not promote to BulkRestore"
        // Rapid SC_MINIMIZE while BulkRestoring immediately switches back to BulkMinimizing.
        state.observeProxyCommand(p1, true, w1) |> ignore
        check (state.isBulkMinimizing() && not (state.isBulkRestoring())) "Rapid SC_MINIMIZE during BulkRestoring did not immediately cancel BulkRestoring"
        // Multi-proxy SC_RESTORE burst while ShowingDesktop enters BulkRestoring.
        nowMs <- nowMs + 700L
        check (state.observeProxyCommand(p1, false, desktopHwnd) = MaybeBulkRestore) "First proxy SC_RESTORE while ShowingDesktop should defer as MaybeBulkRestore"
        check (state.observeProxyCommand(p2, false, desktopHwnd) = BulkRestore && state.isBulkRestoring() && restoreEvents = 2) "Multi-proxy SC_RESTORE burst did not promote to BulkRestore"
        // notifyUserActivated and observeForeground clear ShowingDesktop back to Idle.
        nowMs <- nowMs + 700L
        state.notifyWinM w1
        nowMs <- nowMs + 700L
        check (state.observeProxyCommand(p1, false, w1) = MaybeBulkRestore) "Expected MaybeBulkRestore while ShowingDesktop"
        state.notifyUserActivated()
        check (state.observeProxyCommand(p1, false, w1) = SingleClick) "notifyUserActivated did not clear ShowingDesktop"
        state.notifyWinM w1
        nowMs <- nowMs + 700L
        state.observeForeground w2
        check (state.observeProxyCommand(p1, false, w2) = SingleClick) "observeForeground did not clear ShowingDesktop"
        // Focusing Shell_TrayWnd while Idle must not delay a normal taskbar click as MaybeBulkRestore.
        check (state.observeProxyCommand(p1, false, trayHwnd) = SingleClick) "Taskbar focus while Idle should remain SingleClick"
        check (state.observeProxyCommand(p1, false, desktopHwnd) = MaybeBulkRestore) "Desktop surface focus while Idle should defer as MaybeBulkRestore"
        state.notifyWinD w1
        state.notifyWinD desktopHwnd
        state.observeForeground w2
        check (fst (state.savedRestoreSnapshot())=w1) "An intermediate shell activation cancelled the restore"
        state.notifyUserActivated(restoreOnly=true)
        check (state.savedRestoreSnapshot()=(IntPtr.Zero,[]) && state.isBulkRestoring() &&
               not (state.isBulkRestoring(foreground=w1)))
            "Explicit user input left the old focus target or lost shell retry protection"
    do
        // Hold a real cross-thread placement until the calling STA has returned.
        use ready = new Threading.ManualResetEventSlim()
        use entered = new Threading.ManualResetEventSlim()
        use release = new Threading.ManualResetEventSlim()
        use finished = new Threading.ManualResetEventSlim()
        let mutable target = IntPtr.Zero
        let mutable armed = 0
        let owner = Threading.Thread(Threading.ThreadStart(fun () ->
            use window = {new System.Windows.Forms.Form() with
                             override this.WndProc(msg) =
                                 if msg.Msg=WindowMessages.WM_WINDOWPOSCHANGING && Threading.Interlocked.Exchange(&armed,0)=1 then
                                     entered.Set()
                                     release.Wait(5000) |> ignore
                                 base.WndProc(&msg)}
            window.Shown.Add(fun _ -> target <- window.Handle; ready.Set())
            System.Windows.Forms.Application.Run window))
        owner.IsBackground <- true
        owner.SetApartmentState(Threading.ApartmentState.STA)
        owner.Start()
        try
            check (ready.Wait(5000)) "The slow restore target did not open"
            use other = new System.Windows.Forms.Form()
            other.Show()
            Threading.Interlocked.Exchange(&armed,1) |> ignore
            ShowDesktopCoordinator.restoreOrder (fun () -> true) [target] finished.Set
            check (entered.Wait(5000) && not finished.IsSet) "Bulk placement blocked the calling STA or skipped its target"
            release.Set()
            check (finished.Wait(5000)) "Bulk placement did not complete after its target responded"
        finally
            release.Set()
            if target<>IntPtr.Zero then WinUserApi.PostMessage(target,WindowMessages.WM_CLOSE,0n,0n) |> ignore
            owner.Join(5000) |> ignore
    let changes = ResizeArray<IntPtr * bool>()
    let mutable shell = IntPtr(1)
    let visibility = TaskbarVisibility(changes.Add,shellIdentity=(fun () -> shell))
    for _ in 1..100 do visibility.set(IntPtr(10),true)
    check (changes.Count=1) "Repeated visibility notifications called the taskbar again"
    visibility.set(IntPtr(10),false)
    visibility.set(IntPtr(10),true)
    check (changes.Count=3) "Taskbar visibility transitions were lost"
    shell <- IntPtr(2)
    visibility.set(IntPtr(10),true)
    check (changes.Count=4) "Explorer restart did not restore the taskbar button"
    visibility.forget(IntPtr(10))
    visibility.set(IntPtr(10),true)
    check (changes.Count=5) "Reused window handle retained old taskbar visibility"
    let source() = Img(Sz(64,32))
    for fails in [false;true] do
      for sameImage in [false;true] do
        let original = source()
        let mutable transformed : Img option = None
        let mutable published = false
        try
            TaskbarPreview.send (fun () -> Some original)
                (fun image ->
                    let result = image.crop(if sameImage then image.size else Sz(32,16))
                    transformed <- Some result
                    result)
                (fun image ->
                    check (image.width>0 && original.width>0) "Preview disposed before publication"
                    published <- true
                    if fails then failwith "injected publish failure")
        with ex when ex.Message="injected publish failure" -> ()
        check (published && disposed original.bitmap && disposed transformed.Value.bitmap) "Preview leaked on success/failure or same-image crop"
    let original = source()
    try TaskbarPreview.send (fun () -> Some original) (fun _ -> failwith "injected transform failure") ignore
    with ex when ex.Message="injected transform failure" -> ()
    check (disposed original.bitmap) "Failed transform leaked its source"
    TaskbarPreview.send (fun () -> None) (fun _ -> failwith "unexpected transform") (fun _ -> failwith "unexpected publication")
    let content,strip = source(),source()
    use result = (TaskbarPreview.compose (Sz(64,64)) Point.Empty (Point(0,32)) (fun () -> content) (fun () -> strip)).bitmap
    check (result.Height=64 && disposed content.bitmap && disposed strip.bitmap) "Composition leaked source bitmaps"
    let content = source()
    try TaskbarPreview.compose (Sz(64,64)) Point.Empty Point.Empty (fun () -> content) (fun () -> failwith "injected strip failure") |> ignore
    with ex when ex.Message="injected strip failure" -> ()
    check (disposed content.bitmap) "Composition failure leaked captured content"
    // The drag preview window owns its image: replacing or closing it frees the bitmap.
    let animation = AnimationWindow(OS())
    let first,second = source(),source()
    animation.setImage(first)
    animation.setImage(second)
    check (disposed first.bitmap && not (disposed second.bitmap)) "Replaced drag preview image leaked or current one was freed"
    animation.Dispose()
    check (disposed second.bitmap) "Closed drag preview window leaked its image"
    let colored (color:Color) (size:Sz) =
        let image = Img(size)
        use graphics = image.graphics
        graphics.Clear(color)
        image
    // A dragged window's picture arrives after the tab-only image may already show.
    let shown = AnimationWindow(OS())
    shown.setLocation(Pt(-32000,-32000))
    shown.setImage(colored Color.Red (Sz(20,10)))
    shown.setIsVisible(true)
    shown.setImage(colored Color.Red (Sz(60,40)))
    let drawn = Win32Helper.GetWindowRectangle(shown.hwnd)
    shown.Dispose()
    check (drawn.Width=60 && drawn.Height=40) (sprintf "A drag image set while showing was not drawn: %dx%d" drawn.Width drawn.Height)
    // A desktop origin must be subtracted before drawing into the preview canvas.
    let origin = Pt(300,200)
    let anchor = Rect(Pt(300,220),Sz(640,480))
    let parked = Rect(Pt(5000,220),Sz(1920,1080))
    check (TaskbarPreview.contentBounds true anchor parked = Rect(anchor.location,parked.size) &&
           TaskbarPreview.contentBounds false anchor parked = parked) "Parking coordinates clipped a taskbar preview"
    let visibleTab = Rect(Pt(1200,100),Sz(320,200))
    let independent = TaskbarPreview.usesOwnFrame false true GroupLayout.Single false
    check (TaskbarPreview.contentBounds independent anchor visibleTab = Rect(anchor.location,visibleTab.size) &&
           not (TaskbarPreview.usesOwnFrame false true GroupLayout.Single true))
          "A visible independent background window was drawn outside its taskbar thumbnail"
    let location = TaskbarPreview.relativeLocation (Rect(origin,Sz(64,52))) (Rect(Pt(300,220),Sz(64,32)))
    use positioned = (TaskbarPreview.compose (Sz(64,52)) location Point.Empty
                        (fun () -> colored Color.CornflowerBlue (Sz(64,32)))
                        (fun () -> colored Color.Red (Sz(64,20)))).bitmap
    check (positioned.GetPixel(0,20).ToArgb()=Color.CornflowerBlue.ToArgb()
           && positioned.GetPixel(63,51).ToArgb()=Color.CornflowerBlue.ToArgb()
           && positioned.GetPixel(0,0).ToArgb()=Color.Red.ToArgb()) "Preview content shifted or clipped at a nonzero desktop origin"
    // DWM may never paint an entirely off-screen window, even after Refresh.
    let area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea
    use captureForm = { new System.Windows.Forms.Form(ShowInTaskbar=false,
                        StartPosition=System.Windows.Forms.FormStartPosition.Manual,
                        Location=Point(area.Left+40,area.Top+40),Size=Size(320,200),BackColor=Color.CornflowerBlue) with
                            override _.ShowWithoutActivation = true }
    captureForm.Show()
    // The window search shows each window's icon as last read: every list gets a copy of its own,
    // disposed with it, and the next opening still has the icon.
    do
        captureForm.Icon <- SystemIcons.Information
        let window = OS().windowFromHwnd captureForm.Handle
        let first = ImgHelper.knownWindowIcon window
        first |> Option.iter(fun image -> image.Dispose())
        let second = ImgHelper.knownWindowIcon window
        check (first.IsSome && second |> Option.exists(fun image -> image.Width>0)) "A window's icon kept for the window search was lost once a list let it go"
        second |> Option.iter(fun image -> image.Dispose())
    captureForm.Refresh()
    // Let the compositor present the first frame before asking for its surface.
    let firstFrame = Diagnostics.Stopwatch.StartNew()
    while firstFrame.ElapsedMilliseconds<250L do
        System.Windows.Forms.Application.DoEvents()
        System.Threading.Thread.Sleep(10)
    let mutable captured = false
    use capturedBitmap = Win32Helper.PrintWindow(captureForm.Handle,&captured)
    check (captured && capturedBitmap.Size=captureForm.Size) "Full-window capture failed or changed its coordinate extent"
    let pixel = capturedBitmap.GetPixel(capturedBitmap.Width/2,capturedBitmap.Height/2)
    check (pixel.A=255uy && pixel.ToArgb()=Color.CornflowerBlue.ToArgb()) (sprintf "Captured client content is blank or transparent: %A" pixel)
    captureForm.Close()
    let os = OS()
    let helper = os.createWindow (fun msg -> msg.def()) WindowsStyles.WS_POPUP WindowsExtendedStyles.WS_EX_TOOLWINDOW
    use cleanup = helper :?> IDisposable
    // The HWND belongs to this process and remains hidden; no real preview is shown.
    let window = os.windowFromHwnd(helper.hwnd)
    // At the work-area edge Windows may trim the client area below the requested outer size.
    let peekHelper = os.createWindow (fun msg -> if msg.msg=WindowMessages.WM_NCCALCSIZE then 0 else msg.def())
                         WindowsStyles.WS_POPUP WindowsExtendedStyles.WS_EX_LAYERED
    use peekCleanup = peekHelper :?> IDisposable
    let peekWindow = os.windowFromHwnd(peekHelper.hwnd)
    peekWindow.move(Rect(Pt(area.Left-1,area.Top-2),Sz(area.Width,area.Height+5)))
    peekWindow.dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_FORCE_ICONIC_REPRESENTATION 1
    peekWindow.dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_HAS_ICONIC_BITMAP 1
    let mutable peekClient = RECT()
    check (WinUserApi.GetClientRect(peekWindow.hwnd,&peekClient)) "Peek proxy has no native client area"
    check (peekWindow.clientSize=peekClient.Rect.size && not peekWindow.clientSize.isEmptyArea) "Peek bitmap limit differs from the native client area"
    let publishPeek (image:Bitmap) =
        let handle = image.GetHbitmap(Color.Transparent)
        try
            let mutable offset = POINT(0,0)
            DwmApi.DwmSetIconicLivePreviewBitmap(peekWindow.hwnd,handle,ref offset,0)
        finally WinGdiApi.DeleteObject(handle) |> ignore
    // Windows without live preview (a CI runner's session) refuses every Peek bitmap as not
    // supported; the size checks below only mean something where Peek works.
    let peekSupported =
        use probe = new Bitmap(1,1)
        publishPeek probe <> 0x80070032
    if not peekSupported then printfn "Peek bitmap checks skipped: live preview is not supported in this session."
    else
        use oversizedPeek = (Img(Sz(peekWindow.clientSize.width,peekWindow.clientSize.height+1))).bitmap
        check (publishPeek oversizedPeek<0) "DWM unexpectedly accepted a Peek bitmap beyond the proxy client area"
        TaskbarPreview.send (fun () -> Some(Img(peekWindow.size)))
            (fun image -> image.crop(peekWindow.clientSize))
            (fun image ->
                let result = publishPeek image.bitmap
                check (result>=0) (sprintf "DWM rejected client-sized Peek bitmap: 0x%08X" result))
    let send() =
        TaskbarPreview.send (fun () -> Some(Img(Sz(512,256))))
            (fun image -> image.resize(Sz(128,64))) window.dwmSetIconicThumbnail
        TaskbarPreview.send (fun () -> Some(Img(Sz(512,256))))
            (fun image -> image.crop(Sz(128,64))) window.dwmSetIconicLivePreview
    send()
    let gdi0,_,_,_ = RuntimeDiagnostics.resourceCounts()
    for _ in 1..200 do send()
    let gdi1,_,_,_ = RuntimeDiagnostics.resourceCounts()
    check (gdi1-gdi0<=2) "Preview requests retain GDI resources without a forced collection"

    // A tall window fills the taskbar's thumbnail box centred, not at its left with the rest empty.
    let tall = Img(Sz(64,128))
    do
        use g = tall.graphics
        g.Clear(Color.Red)
    use centred = (TaskbarPreview.centre (Sz(250,135)) tall).bitmap
    tall.bitmap.Dispose()
    check (centred.Width=250 && centred.Height=135) "Thumbnail does not fill the taskbar's box"
    check (centred.GetPixel(125,67).A=255uy && centred.GetPixel(5,67).A=0uy && centred.GetPixel(244,67).A=0uy) "Tall thumbnail is not centred in the taskbar's box"

    let solidImage size colour =
        let img = Img(size:Sz)
        use g = img.graphics
        g.Clear(colour)
        img
    let box = Sz(320,180)
    let area = Sz(3840,2160)
    for left in [true;false] do
        let contentX,stripX = if left then 240,0 else 0,3600
        let thumbnail =
            TaskbarPreview.render (Some box) area (Point(contentX,0)) (Point(stripX,0))
                (fun scale ->
                    let size = TabCaptures.renderSize (Sz(3600,2160)) scale
                    check (size=Sz(900,540)) "A thumbnail decoded a full desktop-sized capture"
                    solidImage size Color.Red)
                (fun () -> solidImage (Sz(240,2160)) Color.Blue)
        use bitmap = thumbnail.bitmap
        check (bitmap.Size=box.Size && bitmap.GetPixel(160,90).R=255uy &&
               bitmap.GetPixel((if left then 10 else 310),90).B=255uy)
              "A scaled thumbnail lost its strip or moved the content"
    // Fractional boundaries used to leave a translucent line between two opaque images.
    for side in [true;false] do
        let stripSize,location,outer =
            if side then Sz(167,731),Point(1365,0),Sz(1532,731)
            else Sz(1365,33),Point(0,731),Sz(1365,764)
        let image =
            TaskbarPreview.render (Some box) outer Point.Empty location
                (fun scale -> solidImage (TabCaptures.renderSize (Sz(1365,731)) scale) Color.Red)
                (fun () -> solidImage stripSize Color.Blue)
        use bitmap = image.bitmap
        let _,height = outer.resize box
        let seam =
            if side then location.X*box.width/outer.width
            else (box.height-int height)/2+location.Y*box.width/outer.width
        for i in seam-2..seam+2 do
            let pixel = if side then bitmap.GetPixel(i,90) else bitmap.GetPixel(160,i)
            check (pixel.A=255uy) "Taskbar thumbnail has a translucent seam beside the tab strip"
    let live =
        TaskbarPreview.render None (Sz(1024,64)) Point.Empty Point.Empty
            (fun scale -> check (scale=1.0) "Live Peek was downscaled"; solidImage (Sz(1024,64)) Color.Red)
            (fun () -> Img(Sz(1,1)))
    use liveBitmap = live.bitmap
    check (liveBitmap.Width=1024) "Live Peek lost the original window width"

    // A group's taskbar icon carries the badge at the bottom right and leaves the rest of the app's icon.
    use solid = new Bitmap(32,32)
    do
        use g = Graphics.FromImage(solid)
        g.Clear(Color.FromArgb(255,200,0,0))
    let appHandle = solid.GetHicon()
    use app = Icon.FromHandle(appHandle)
    let badged = new TaskbarBadgedIcon(app)
    let pixels = badged.icon.ToBitmap()
    let isAppColour (c:Color) = c.A=255uy && c.R>190uy && c.G<10uy && c.B<10uy
    try
        check (pixels.Width=32 && pixels.Height=32) (sprintf "Badged taskbar icon is %dx%d" pixels.Width pixels.Height)
        check (isAppColour(pixels.GetPixel(4,4)) && isAppColour(pixels.GetPixel(28,4)) && isAppColour(pixels.GetPixel(4,28))) "Badge covered more than the bottom right of the app's icon"
        check (not(isAppColour(pixels.GetPixel(24,24)))) "Taskbar icon has no badge at the bottom right"
        // A tray icon with less padding must not grow across the main app's centre.
        for side in [32;48;64] do
            use composed = GroupIconImage.compose side solid []
            let changed = [for y in 2..side-3 do
                               for x in 2..side-3 do
                                   if not(isAppColour(composed.GetPixel(x,y))) then yield x,y]
            check (not changed.IsEmpty) "Taskbar icon has no visible group badge"
            check (changed |> List.forall(fun (x,y) -> x>side/2 && y>side/2)) "Group badge covers the main app's centre"
    finally pixels.Dispose()
    // Explorer receives a native icon, so a website mark must already contrast with its surface.
    if not System.Windows.Forms.SystemInformation.HighContrast then
        use mark = new Bitmap(32,32)
        using (Graphics.FromImage mark) (fun g -> g.FillRectangle(Brushes.Black,4,4,24,24))
        use logo = GroupIconFile.websitePicture mark
        for background in [Color.FromArgb(56,56,56);Color.FromArgb(232,232,232)] do
            use prepared = GroupIconFile.forSurface background logo
            use icon = new TaskbarBadgedIcon(prepared)
            use shown = icon.icon.ToBitmap()
            let sample = shown.GetPixel(shown.Width/3,shown.Height/3)
            check (sample.A=255uy && TextContrast.ratio sample background>=TextContrast.minimum && shown.GetPixel(0,0).A=0uy)
                  "A website icon on the taskbar lost contrast or transparency"
    let handle = badged.icon.Handle
    (badged :> IDisposable).Dispose()
    check (not(WinUserApi.DestroyIcon(handle))) "Badged taskbar icon kept its native handle"
    // A 256 pixel app icon made a badged icon the Windows Alt+Tab drew across a group's whole tile.
    do
        use huge = new Bitmap(256,256)
        let hugeHandle = huge.GetHicon()
        use hugeIcon = Icon.FromHandle(hugeHandle)
        let capped = new TaskbarBadgedIcon(hugeIcon)
        let width = capped.icon.Width
        (capped :> IDisposable).Dispose()
        WinUserApi.DestroyIcon(hugeHandle) |> ignore
        check (width = 64) (sprintf "A 256 pixel app icon made a %d pixel taskbar icon" width)
    // A group of several apps keeps the main app's icon at its full size, the other apps small
    // along the bottom right, the last at the right edge, each after the first behind the one
    // before with about a third showing, one clear ring round the row, so every app in
    // the group can be told. One in the corner showed only the second.
    do
        use blue = new Bitmap(32,32)
        do
            use g = Graphics.FromImage(blue)
            g.Clear(Color.FromArgb(255,0,0,200))
        let blueHandle = blue.GetHicon()
        use other = Icon.FromHandle(blueHandle)
        let stacked = new TaskbarBadgedIcon(app,[other])
        use pixels = stacked.icon.ToBitmap()
        let isOther (c:Color) = c.A=255uy && c.B>190uy && c.R<10uy && c.G<10uy
        // Two apps: the other one 14 pixels square in the corner, a clear ring round it.
        check (pixels.Width=32 && [4,4;28,4;4,28;12,12;28,12] |> List.forall(fun (x,y) -> isAppColour(pixels.GetPixel(x,y))))
            "The main app's icon is not at its full size"
        check (isOther(pixels.GetPixel(24,24)) && isOther(pixels.GetPixel(30,30))) "The other app's icon is not at the bottom right"
        // An icon drawn on nothing sits on a plate of its own: the main icon does not show through it.
        do
            use clear = new Bitmap(32,32)
            let clearHandle = clear.GetHicon()
            use seeThrough = Icon.FromHandle(clearHandle)
            let plated = new TaskbarBadgedIcon(app,[seeThrough])
            use platedPixels = plated.icon.ToBitmap()
            let under = platedPixels.GetPixel(24,24)
            check (under.A=255uy && not(isAppColour under)) (sprintf "A see-through app icon in the corner had no plate under it: %A" under)
            (plated :> IDisposable).Dispose()
            WinUserApi.DestroyIcon(clearHandle) |> ignore
        check (pixels.GetPixel(17,25).A=0uy && pixels.GetPixel(25,17).A=0uy) "No clear ring parts the other app's icon from the main one"
        // Four apps: three along the bottom right, the first whole and each after it showing a third.
        let more = new TaskbarBadgedIcon(app,[other;other;other;other])
        use morePixels = more.icon.ToBitmap()
        check (more.stacked.Length=3 && more.stacked.Length=TaskbarBadgedIcon.maxStacked) "The taskbar icon did not keep three other apps"
        check (isAppColour(morePixels.GetPixel(4,25)) && isAppColour(morePixels.GetPixel(16,10))) "The other apps covered more than the bottom right of the main app's icon"
        check ([9;20;24;29] |> List.forall(fun x -> isOther(morePixels.GetPixel(x,25))) && morePixels.GetPixel(7,25).A=0uy && morePixels.GetPixel(25,17).A=0uy)
              "The other apps do not line up along the bottom right with one ring round the row"
        (more :> IDisposable).Dispose()
        (stacked :> IDisposable).Dispose()
        WinUserApi.DestroyIcon(blueHandle) |> ignore
    WinUserApi.DestroyIcon(appHandle) |> ignore
    // A hidden Chromium tab prints blank: its last capture from the front stands in for it,
    // and it is not printed again until it has been in front.
    let drawn (size:Sz) =
        let image = solidImage size Color.White
        do
            use g = image.graphics
            use brush = new SolidBrush(Color.SeaGreen)
            g.FillRectangle(brush, size.width/4, size.height/4, size.width/2, size.height/2)
        image
    do
        use blankImage = (solidImage (Sz(64,48)) Color.Black).bitmap
        use drawnImage = (drawn (Sz(64,48))).bitmap
        check (TabCaptures.isBlank blankImage && not(TabCaptures.isBlank drawnImage)) "Blank captures are not told from drawn ones"
        use g = Graphics.FromImage(blankImage)
        g.FillRectangle(Brushes.Gray,0,0,64,4)
        check (not(TabCaptures.isBlank blankImage)) "An editor with only a toolbar was replaced by its icon"
        use tall = (solidImage (Sz(640,1200)) Color.Black).bitmap
        use title = Graphics.FromImage(tall)
        title.FillRectangle(Brushes.Gray,0,0,640,30)
        check (not(TabCaptures.isBlank tall)) "A tall window with a single title row was mistaken for a blank capture"
        use wide = (solidImage (Sz(1600,400)) Color.White).bitmap
        use sidebar = Graphics.FromImage(wide)
        sidebar.FillRectangle(Brushes.Gray,1570,0,30,400)
        check (not(TabCaptures.isBlank wide)) "A window with only a narrow side panel lost its preview"
    do
        let mutable time = 0L
        use cache = new TabCaptures(now=(fun () -> time))
        let request = cache.bind (IntPtr 42) (Size(64,48)) false false (fun () -> solidImage (Sz(64,48)) Color.Gray)
        let mutable prints = 0
        let capture() =
            prints <- prints+1
            if prints=1 then solidImage (Sz(64,48)) Color.Black else drawn (Sz(64,48))
        (request capture None).bitmap.Dispose()
        time <- 4999L
        (request capture None).bitmap.Dispose()
        check (prints=1) "Repeated requests retried a blank background window too soon"
        use ready = new Threading.AutoResetEvent(false)
        let refresh() = (request capture (Some(fun () -> ready.Set() |> ignore))).bitmap.Dispose()
        time <- 5000L
        refresh()
        check (ready.WaitOne(3000) && prints=2 && cache.count=1) "A background tab stayed blank after it resumed drawing"
        // Explorer closed the flyout without requesting the completed image.
        time <- 8000L
        refresh()
        check (ready.WaitOne(3000) && prints=3) "A missed publication suppressed the next flyout's capture"
    // A picture chosen for a group's button: a picture comes square and whole, a program gives
    // its icon, and a file that is gone gives none.
    do
        let folder = IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-icons")
        IO.Directory.CreateDirectory(folder) |> ignore
        let wide = IO.Path.Combine(folder,"wide.png")
        do
            use picture = new Bitmap(200,100)
            use g = Graphics.FromImage(picture)
            g.Clear(Color.Red)
            picture.Save(wide,Imaging.ImageFormat.Png)
        match GroupIconFile.load wide with
        | Some icon ->
            use shown = icon.ToBitmap()
            let middle,corner = shown.GetPixel(shown.Width/2,shown.Height/2),shown.GetPixel(1,1)
            icon.Dispose()
            check (shown.Width=shown.Height && middle.R>200uy && middle.A=255uy && corner.A=0uy)
                  (sprintf "A wide picture did not come square and whole: %dx%d middle %A corner %A" shown.Width shown.Height middle corner)
            let item = TaskWindowItem(IntPtr.Zero,Some(GroupPicture wide))
            for size in [32;64] do
                use expected = GroupIconImage.compose size shown []
                use actual = (TaskWindowIcons.item item size).Value
                for y in size/2..size-1 do
                    for x in size/2..size-1 do
                        check (actual.GetPixel(x,y)=expected.GetPixel(x,y)) "Custom switcher icon lost its taskbar group badge"
        | None -> check false "A picture could not be used as a group's taskbar icon"
        let program = Diagnostics.Process.GetCurrentProcess().MainModule.FileName
        check (GroupIconFile.load program |> Option.exists(fun icon -> let ok = icon.Width>0 in icon.Dispose(); ok)) "A program's icon could not be used for a group"
        check (GroupIconFile.load (IO.Path.Combine(folder,"gone.png")) = None) "A missing picture was used for a group"
    let captures = new TabCaptures()
    let picturesBefore = ResourceCounters.captureByteCount()
    let hwnd = IntPtr(0x1234)
    check (not (captures.needsFrontCapture hwnd)) "A tab nobody previewed requested a front capture"
    let size = Size(1600,1000)
    let mutable bound = captures.bind hwnd
    let preview size minimized front placeholder capture = bound size minimized front placeholder capture None
    let unexpectedPlaceholder() = failwith "Unexpected preview placeholder"
    let mutable printed = 0
    let print (image:unit -> Img) = fun () -> printed <- printed + 1; image()
    // In front, the live capture is shown and kept, smaller than the window.
    let front = drawn (Sz(1600,1000))
    let shown = preview size false true unexpectedPlaceholder (print (fun () -> front))
    check (obj.ReferenceEquals(shown.bitmap, front.bitmap) && captures.count = 1) "A capture from the front was not shown and kept"
    // Kept compressed: as pixels, each tab of every group held over a megabyte.
    let pixelBytes = int64(TabCaptures.maxSide * TabCaptures.maxSide * 1000 / 1600 * 4)
    check (captures.keptBytes > 0L && captures.keptBytes < pixelBytes/4L)
          (sprintf "A kept capture held %d bytes, against %d as pixels" captures.keptBytes pixelBytes)
    // The Support page's resources count what the kept captures hold.
    check (ResourceCounters.captureByteCount()-picturesBefore=captures.keptBytes) "The resources did not count a kept capture"
    shown.bitmap.Dispose()
    // Hidden and printing black, the kept capture comes back at the window's size.
    let black = solidImage (Sz(1600,1000)) Color.Black
    let standIn = preview size false false unexpectedPlaceholder (print (fun () -> black))
    check (disposed black.bitmap) "A blank capture was kept instead of released"
    check (standIn.bitmap.Width = 1600 && standIn.bitmap.GetPixel(800,500).ToArgb() = Color.SeaGreen.ToArgb()) "A blank hidden tab did not show its last capture"
    standIn.bitmap.Dispose()
    // Known to print blank, it is not printed again while hidden.
    check (captures.needsFrontCapture hwnd) "A blank background preview did not request a refreshed picture"
    let before = printed
    let again = preview size false false unexpectedPlaceholder (print (fun () -> failwith "printed a tab known to print blank"))
    check (printed = before && again.bitmap.Width = 1600) "A tab known to print blank was printed again"
    again.bitmap.Dispose()
    // Minimized, the last capture stands in for the placeholder.
    let placeholder() = failwith "A minimized tab ignored its saved image"
    let minimized = preview (Size(400,250)) true false placeholder (fun () -> failwith "Printed a minimized tab")
    check (minimized.bitmap.GetPixel(200,125).ToArgb() = Color.SeaGreen.ToArgb()) "A minimized tab did not show its last capture"
    minimized.bitmap.Dispose()
    // Back in front, it is printed again; a window that left takes its capture with it.
    captures.shown hwnd
    let printedAgain = preview size false false unexpectedPlaceholder (print (fun () -> drawn (Sz(1600,1000))))
    check (printed = before + 1) "A tab that was in front again was not printed"
    printedAgain.bitmap.Dispose()
    captures.forget hwnd
    bound <- captures.bind hwnd
    let unknown = solidImage (Sz(64,48)) Color.Black
    let placeholder() = drawn (Sz(64,48))
    let beforeBlank = printed
    for attempt in 1..3 do
        let result = preview (Size(64,48)) false false placeholder (print (fun () -> unknown))
        use bitmap = result.bitmap
        check (bitmap.GetPixel(32,24).ToArgb()=Color.SeaGreen.ToArgb()) "A first blank capture had no fallback"
    check (printed=beforeBlank+1 && disposed unknown.bitmap && captures.count=0 && captures.needsFrontCapture hwnd)
          "An uncached blank tab was printed repeatedly or lost its refresh"
    check (ResourceCounters.captureByteCount()=picturesBefore) "The resources still counted a forgotten tab's capture"
    (captures :> IDisposable).Dispose()
    // The worker updates the cache. Only the caller displaying the preview needs a fallback.
    do
        use cache = new TabCaptures()
        let bound = cache.bind hwnd
        let mutable placeholders = 0
        let fallback() =
            Threading.Interlocked.Increment(&placeholders) |> ignore
            drawn (Sz(64,48))
        use ready = new Threading.ManualResetEventSlim()
        let blank = solidImage (Sz(64,48)) Color.Black
        use initial = (bound (Size(64,48)) false false fallback (fun () -> blank) (Some ready.Set)).bitmap
        check (ready.Wait(3000) && disposed blank.bitmap && placeholders=1 && cache.needsFrontCapture hwnd)
              "A blank background capture rendered a second fallback or failed to request a refresh"
        cache.shown hwnd
        let front = drawn (Sz(64,48))
        use refreshed = new Threading.ManualResetEventSlim()
        cache.refreshFront hwnd (fun () -> front) refreshed.Set
        check (refreshed.Wait(3000) && disposed front.bitmap && cache.count=1)
              "A front refresh did not publish its capture and release the source"
        use saved = (bound (Size(128,96)) true false unexpectedPlaceholder (fun () -> failwith "Unexpected print") None).bitmap
        check (saved.GetPixel(64,48).ToArgb()=Color.SeaGreen.ToArgb()) "A refreshed preview was unavailable to DWM"
    // While PrintWindow is blocked, both DWM requests return immediately. A late result
    // belongs to the membership that started it, even when the HWND rejoins the same group.
    for closeGroup in [false;true] do
        use cache = new TabCaptures()
        use started = new Threading.ManualResetEventSlim()
        use release = new Threading.ManualResetEventSlim()
        let mutable calls = 0
        let mutable notified = 0
        let slow() =
            Threading.Interlocked.Increment(&calls) |> ignore
            started.Set()
            if not (release.Wait(3000)) then failwith "A preview blocked the requesting thread"
            drawn (Sz(64,48))
        let old = cache.bind hwnd
        let ready() = Threading.Interlocked.Increment(&notified) |> ignore
        let request() = old (Size(64,48)) false true placeholder slow (Some ready)
        try
            (request()).bitmap.Dispose()
            check (started.Wait(1000)) "The background capture did not start"
            (request()).bitmap.Dispose()
            let overlap = old (Size(64,48)) false true placeholder slow None
            overlap.bitmap.Dispose()
            check (calls=1) "Concurrent requests printed the slow window again"
            if closeGroup then (cache :> IDisposable).Dispose() else cache.forget hwnd
            if not closeGroup then
                let next = cache.bind hwnd
                (next (Size(64,48)) false true placeholder (fun () -> drawn (Sz(64,48))) None).bitmap.Dispose()
        finally release.Set()
        // Use a synchronous in-flight capture to check completion without relying on sleeps.
        let cache2 = new TabCaptures()
        let bound2 = cache2.bind hwnd
        let during() =
            if closeGroup then (cache2 :> IDisposable).Dispose() else cache2.forget hwnd
            drawn (Sz(64,48))
        (bound2 (Size(64,48)) false true placeholder during None).bitmap.Dispose()
        check (cache2.count=0 && cache2.keptBytes=0) "A late capture repopulated released storage"
        (cache2 :> IDisposable).Dispose()
        check (notified=0 && cache.count=(if closeGroup then 0 else 1)) "An obsolete preview was published"
    // Captures still kept as their group closes leave the count with it.
    do
        use closing = new TabCaptures()
        let picture = closing.bind (IntPtr(0x5678)) (Size(400,300)) false true unexpectedPlaceholder (fun () -> drawn (Sz(400,300))) None
        picture.bitmap.Dispose()
        check (ResourceCounters.captureByteCount()>picturesBefore) "The resources did not count a second capture"
    check (ResourceCounters.captureByteCount()=picturesBefore) "The resources still counted a closed group's captures"
    printfn "PASS: preview ownership on success/failure, crop identity, composition, 400 native bitmap publications without forced GC, centred thumbnails, the badged taskbar icon and stand-in captures for hidden tabs."

TestInit.run main
