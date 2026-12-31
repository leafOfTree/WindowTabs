namespace Bemo
open System
open Bemo.Json
open System.Drawing
open System.Drawing.Imaging
open System.Runtime.InteropServices
open System.Windows.Forms

/// Opt-in Peek diagnostics contain handles and sizes, never titles or window contents.
module TaskbarPreviewTrace =
    let private directory = AppDomain.CurrentDomain.BaseDirectory
    let private enabled = IO.File.Exists(IO.Path.Combine(directory,"peek-trace.enabled"))
    let private gate = obj()
    let write (stage:string) (proxy:IntPtr) (tab:string) (detail:string) =
        if enabled then
            let entry = JObject(
                JProperty("time",DateTime.UtcNow.ToString("O")),
                JProperty("stage",stage),
                JProperty("proxy",proxy.ToInt64()),
                JProperty("tab",tab),
                JProperty("detail",detail)).ToString(Formatting.None)
            Threading.ThreadPool.QueueUserWorkItem(fun _ ->
                lock gate (fun () ->
                    try IO.File.AppendAllText(IO.Path.Combine(directory,"peek-trace.jsonl"),entry+Environment.NewLine)
                    with _ -> ())) |> ignore

    do WindowActivationTrace.reported.Publish.Add(fun (target,before,after,accepted,force,alt,tab) ->
        write "foreground-call" target "" (sprintf "before=%d after=%d accepted=%b force=%b alt=%b tab=%b thread=%d" (before.ToInt64()) (after.ToInt64()) accepted force alt tab (WinBaseApi.GetCurrentThreadId())))

/// Preview producers transfer ownership of their bitmap to this request.
module TaskbarPreview =
    /// Explorer can leave its native button beside the clickable preview after a launch flash.
    let needsBadgeSource = function
        | "CabinetWClass" | "ExploreWClass" -> false
        | _ -> true

    /// Removing a temporary native button can clear Explorer's active indicator
    /// even when the foreground tab has not changed.
    let shouldRefreshActive released memberHwnd foreground owner active =
        not released && memberHwnd=foreground && owner<>IntPtr.Zero && owner=active

    type TaskbarCommand =
        | MinimizeGroup
        | RestoreGroup
        | ActivateGroup
        | IgnoreCommand

    /// Clicking a combined taskbar button arrives as SC_RESTORE because member windows, not the
    /// proxy, hold foreground. Toggle minimize when the group is already in front, reversing
    /// immediately on clicks while minimizing and ignoring only duplicate shell retries or brief
    /// external-restore follow-ups (Win+D / Win+Shift+M).
    let decideCommand requestedMinimize isBulkRestore minimizingInFlight restoringInFlight restoreDebouncing recentlyExternallyRestored anyMinimized allMinimized foregroundInGroup =
        if requestedMinimize then
            if allMinimized && not restoringInFlight then IgnoreCommand
            else MinimizeGroup
        elif isBulkRestore then
            // A Show Desktop bulk restore must never toggle an already-shown group back down.
            if anyMinimized || minimizingInFlight then RestoreGroup
            else IgnoreCommand
        elif minimizingInFlight then
            // A quick click while minimizing reverses immediately instead of being dropped.
            RestoreGroup
        elif allMinimized then
            if restoringInFlight && restoreDebouncing then IgnoreCommand
            else RestoreGroup
        elif foregroundInGroup then
            if recentlyExternallyRestored || (restoringInFlight && restoreDebouncing) then IgnoreCommand
            else MinimizeGroup
        elif restoringInFlight && not restoreDebouncing && not recentlyExternallyRestored then
            // A quick click while followers are still restoring reverses immediately even if
            // focus transiently shifted to the taskbar.
            MinimizeGroup
        elif anyMinimized then
            if restoringInFlight && restoreDebouncing then IgnoreCommand
            else RestoreGroup
        else
            ActivateGroup

    /// Place each preview before its right neighbour. Appending every tab
    /// in turn rotates the list if Explorer misses a move during registration.
    let applyOrder setBefore (handles:IntPtr list) =
        let mutable next = IntPtr.Zero
        for hwnd in List.rev handles do
            setBefore hwnd next
            next <- hwnd

    let buttonCreated = WinUserApi.RegisterWindowMessage("TaskbarButtonCreated")

    /// Explorer can forget a preview while its HWND and the group's button survive.
    /// Check each tab as the subject of SetTabOrder: a missing neighbour can still return S_OK.
    type Registrations(register:IntPtr -> int, order:IntPtr -> IntPtr -> int, activate:IntPtr -> int, report:string -> unit) =
        let known = Collections.Generic.HashSet<IntPtr>()
        let mutable ready = false
        let mutable retries = 0
        do report "waiting for TaskbarButtonCreated"
        member _.ButtonCreated() = ready <- true
        member _.Forget hwnd = known.Remove hwnd
        member _.Activate hwnd = not (known.Contains hwnd) || activate hwnd >= 0
        member _.Sync(handles:IntPtr list, active, restart) =
            if restart then retries <- 2
            if not ready || handles.IsEmpty then false
            else
                let mutable failure = None
                let mutable count = 0
                applyOrder (fun hwnd next ->
                    if known.Contains hwnd && order hwnd next >= 0 then count <- count+1
                    else
                        let hr = register hwnd
                        if hr>=0 then
                            known.Add hwnd |> ignore
                            let hr = order hwnd next
                            if hr>=0 then count <- count+1
                            else failure <- Some("SetTabOrder",hr)
                        else failure <- Some("RegisterTab",hr)) handles
                if count=handles.Length then
                    if known.Contains active then
                        let hr = activate active
                        if hr<0 then failure <- Some("SetTabActive",hr)
                match failure with
                | None ->
                    report (sprintf "ok %d/%d" count handles.Length)
                    false
                | Some(operation,hr) ->
                    let retry = retries>0
                    if retry then retries <- retries-1
                    report (sprintf "%s %d/%d %s=0x%08X" (if retry then "retrying" else "failed") count handles.Length operation hr)
                    retry

    /// Explorer can keep a hidden flyout per monitor. The first match may
    /// belong to a different taskbar from the one showing the previews.
    let popupVisible explorer findNext visible processId =
        let rec shown cls title after =
            let hwnd = findNext after cls title
            hwnd<>IntPtr.Zero && hwnd<>after &&
            ((visible hwnd && processId hwnd=explorer) || shown cls title hwnd)
        explorer<>0 &&
        (shown "XamlExplorerHostIslandWindow" "TaskbarExtendedUIFlyout" IntPtr.Zero ||
         shown "Xaml_WindowedPopupClass" "PopupHost" IntPtr.Zero ||
         shown "TaskListThumbnailWnd" null IntPtr.Zero)

    /// Only a live Peek request can identify an unfamiliar flyout by the
    /// window under the pointer. Background thumbnail refreshes cannot.
    let liveFlyout explorer pid (cls:string) topmost popup =
        explorer<>0 && pid=explorer &&
        match cls with
        | "" | "Shell_TrayWnd" | "Shell_SecondaryTrayWnd" | "#32768" | "tooltips_class32" -> false
        | _ -> (topmost && popup) || cls.StartsWith("Xaml",StringComparison.OrdinalIgnoreCase)

    let usesOwnFrame parked keepWindowSizes layout inFront =
        parked || (keepWindowSizes && layout=GroupLayout.Single && not inFront)

    /// Draw a background tab with its own frame at the group's preview origin.
    let contentBounds independent (anchor:Rect) (actual:Rect) =
        if independent then Rect(anchor.location,actual.size) else actual

    let relativeLocation (previewBounds:Rect) (windowBounds:Rect) =
        windowBounds.location.sub(previewBounds.location).Point

    let send (preview:unit -> Img option) (transform:Img -> Img) (publish:Img -> unit) =
        preview() |> Option.iter(fun source ->
            try
                let prepared = transform source
                try publish prepared
                finally
                    if not (obj.ReferenceEquals(prepared.bitmap,source.bitmap)) then prepared.bitmap.Dispose()
            finally source.bitmap.Dispose())

    let private composeAt scale (size:Sz) (contentLocation:Point) (stripLocation:Point) (content:unit -> Img) (strip:unit -> Img) =
        let contentImage = content()
        use contentBitmap = contentImage.bitmap
        let stripImage = strip()
        use stripBitmap = stripImage.bitmap
        let result = Img(TabCaptures.renderSize size scale)
        try
            use graphics = result.graphics
            graphics.Clear(Color.Transparent)
            if scale=1.0 then
                graphics.DrawImage(contentBitmap,contentLocation)
                graphics.DrawImage(stripBitmap,stripLocation)
            else
                let offset value = int (Math.Round(float value*scale))
                graphics.DrawImageUnscaled(contentBitmap,offset contentLocation.X,offset contentLocation.Y)
                // Round the seam like the content edge. Bicubic filtering must sample the
                // strip's edge pixels instead of transparent pixels beyond the bitmap.
                let x,y = stripLocation.X,stripLocation.Y
                let w,h = stripBitmap.Width,stripBitmap.Height
                let target = Rectangle.FromLTRB(offset x,offset y,offset (x+w),offset (y+h))
                if target.Width>0 && target.Height>0 then
                    use edges = new ImageAttributes()
                    edges.SetWrapMode(Drawing2D.WrapMode.TileFlipXY)
                    graphics.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                    graphics.DrawImage(stripBitmap,target,0,0,w,h,GraphicsUnit.Pixel,edges)
            result
        with _ ->
            result.bitmap.Dispose()
            reraise()

    let compose size contentLocation stripLocation content strip =
        composeAt 1.0 size contentLocation stripLocation content strip

    /// The taskbar lays out a preview at the largest thumbnail size it asks for, before the
    /// thumbnail arrives, and keeps that slot. Filling the slot with the image centred leaves
    /// the space around a tall window even on both sides instead of all at its right.
    let private centreFrom original (box:Sz) (image:Img) =
        use fitted = image.resizeFrom(original,box).bitmap
        let result = Img(box)
        try
            use graphics = result.graphics
            graphics.Clear(Color.Transparent)
            graphics.DrawImage(fitted,(box.width-fitted.Width)/2,(box.height-fitted.Height)/2,fitted.Width,fitted.Height)
            result
        with _ ->
            result.bitmap.Dispose()
            reraise()

    let centre box (image:Img) = centreFrom image.size box image

    /// Cached captures are at most 800 pixels on their longest side. Keep at least
    /// that detail and three samples per thumbnail pixel for the strip and its text.
    let render box (size:Sz) contentLocation stripLocation content strip =
        match box with
        | None -> compose size contentLocation stripLocation (fun () -> content 1.0) strip
        | Some (limit:Sz) ->
            let side = max TabCaptures.maxSide (3 * max limit.width limit.height)
            let scale = min 1.0 (float side / float (max size.width size.height))
            let image = composeAt scale size contentLocation stripLocation (fun () -> content scale) strip
            use bitmap = image.bitmap
            centreFrom size limit image

/// The hidden windows that stand in for groups on the taskbar; window lists leave them out.
module TaskbarProxies =
    let private windows = Collections.Concurrent.ConcurrentDictionary<IntPtr,unit>()
    let add hwnd = windows.TryAdd(hwnd,()) |> ignore
    let remove hwnd = windows.TryRemove(hwnd) |> ignore
    let contains hwnd = windows.ContainsKey(hwnd)
    /// Sent messages precede queued placement events. The proxy lives on the
    /// group STA, so SendNotifyMessage returns without blocking the keyboard hook.
    let prepareSnap hwnd =
        let proxy = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
        if contains proxy then
            WinUserApi.SendNotifyMessage(proxy,SnapShortcut.message,hwnd,IntPtr.Zero) |> ignore

    /// A group with combined icons owns its windows, so they follow it between desktops.
    let ownsWindow (hwnd:IntPtr) = contains (WinUserApi.GetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT))

/// A group's icon as its taskbar button shows it: the app's icon with the WindowTabs badge at the
/// bottom right. In a group of several apps the other apps line up small along the bottom right
/// instead, the main app keeping its full size; one in the corner showed only the second. The
/// window switcher draws a group the same way.
module GroupIconImage =
    /// The most apps one icon shows.
    let maxApps = 4
    let taskbarSurface() =
        if SystemInformation.HighContrast then SystemColors.Window
        elif ThemeService.taskbarIsDark() then Color.FromArgb(56,56,56)
        else Color.FromArgb(232,232,232)
    let compose (size:int) (app:Bitmap) (others:Bitmap list) =
        let canvas = new Bitmap(size,size,PixelFormat.Format32bppArgb)
        use g = Graphics.FromImage(canvas)
        g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
        match List.truncate (maxApps-1) others with
        | [] ->
            g.DrawImage(app,Rectangle(0,0,size,size))
            use badgeIcon = Services.openIcon("Bemo.ico")
            use badge = badgeIcon.ToBitmap()
            // The optically enlarged tray icon needs a smaller badge box to leave the app visible.
            let side = size*7/16
            g.DrawImage(badge,Rectangle(size-side,size-side,side,side))
        | rest ->
            g.DrawImage(app,Rectangle(0,0,size,size))
            // The other apps sit small along the bottom, the last at the right edge: the first of
            // them whole, each after it behind the one before with about a third showing, so
            // every app in the group can be told while the main one keeps its full size.
            let side = size*7/16
            let step = (side+2)/3
            let top = size-side
            let left = size-side-(rest.Length-1)*step
            // One clear ring round the whole row keeps it apart from the main app's icon; a ring
            // round each one cut dark seams between them. One pixel at taskbar size: a wider
            // one read as a dark border on the taskbar.
            let gap = max 1 (size/32)
            use clear = new SolidBrush(Color.Transparent)
            use path = new Drawing2D.GraphicsPath()
            // Half a pixel further out, so the ring's first column and row are cleared whole.
            let x,y = float32(left-gap)-0.5f,float32(top-gap)-0.5f
            let width,height = float32(size-left+2*gap)+0.5f,float32(side+2*gap)+0.5f
            let d = height*0.4f
            path.AddArc(x,y,d,d,180.0f,90.0f)
            path.AddArc(x+width-d,y,d,d,270.0f,90.0f)
            path.AddArc(x+width-d,y+height-d,d,d,0.0f,90.0f)
            path.AddArc(x,y+height-d,d,d,90.0f,90.0f)
            path.CloseFigure()
            g.CompositingMode <- Drawing2D.CompositingMode.SourceCopy
            g.FillPath(clear,path)
            g.CompositingMode <- Drawing2D.CompositingMode.SourceOver
            // From the back: each one draws itself over the ones after it, on a plate of its
            // own, so an icon drawn on nothing, as some apps' are, neither shows the one behind
            // through it nor fades into the taskbar.
            // The taskbar's own shade, which follows the system's theme, not the tabs' setting.
            use plateBrush = new SolidBrush(taskbarSurface())
            rest |> List.indexed |> List.rev |> List.iter(fun (index,icon) ->
                let box = Rectangle(left+index*step,top,side,side)
                let radius = max 2 (side/6)
                use shape = new Drawing2D.GraphicsPath()
                let d = float32(radius*2)
                let x,y,w,h = float32 box.X,float32 box.Y,float32 box.Width,float32 box.Height
                shape.AddArc(x,y,d,d,180.0f,90.0f)
                shape.AddArc(x+w-d,y,d,d,270.0f,90.0f)
                shape.AddArc(x+w-d,y+h-d,d,d,0.0f,90.0f)
                shape.AddArc(x,y+h-d,d,d,90.0f,90.0f)
                shape.CloseFigure()
                g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                g.FillPath(plateBrush,shape)
                g.SmoothingMode <- Drawing2D.SmoothingMode.None
                g.DrawImage(icon,box))
        canvas

/// A group's taskbar icon, drawn by GroupIconImage. Windows 11 draws an overlay icon at the top
/// right instead.
type TaskbarBadgedIcon(icon:Icon, ?stacked:Icon list) =
    let others = defaultArg stacked [] |> List.truncate TaskbarBadgedIcon.maxStacked
    // Some apps give a 256 pixel icon, which the Windows Alt+Tab drew across a group's whole tile.
    let size = min 64 (max 32 icon.Width)
    let handle =
        use app = icon.ToBitmap()
        let images = others |> List.map(fun other -> other.ToBitmap())
        try
            use canvas = GroupIconImage.compose size app images
            canvas.GetHicon()
        finally images |> List.iter(fun image -> image.Dispose())
    let badged = Icon.FromHandle(handle)
    /// The other apps' icons shown along the bottom right.
    static member maxStacked = GroupIconImage.maxApps-1
    member _.source = icon
    member _.stacked = others
    member _.icon = badged
    interface IDisposable with
        member _.Dispose() =
            badged.Dispose()
            WinUserApi.DestroyIcon(handle) |> ignore

type TbButton = {
    icon : Icon
    /// The icons of the group's other apps, front-most first.
    otherIcons : Icon list
    text : string
    bounds : Rect
    activate : unit -> unit
    setMinimized: bool -> unit
    tabs : List2<string * TbButtonTab>
    close : unit -> unit
    }

and TbButtonTab = {
    icon : Icon
    text : string
    activate : unit -> unit
    close : unit -> unit
    preview : Sz option -> Img option
    }

type DwmWindow = {
    style: int
    exStyle: int
    handler: Win32Message -> int
    icon: unit -> Icon
    activate: unit -> unit
    }   

/// Explorer may keep a stale overlay until the proxy releases its slot. The app supplies
/// the badge itself, including silent changes that arrive without a shell flash.
type private NativeBadgeRefresh(settle:unit -> unit, release:unit -> unit) =
    let timer = new Timer(Interval=520)
    let pulse = new CoalescedAction(160,fun () -> try release() with _ -> ())
    do
        timer.Tick.Add(fun _ ->
            if timer.Interval=520 then
                timer.Interval <- 5000
                settle()
            pulse.Request())
        timer.Start()

    member _.Flash() = pulse.Request()

    interface IDisposable with
        member _.Dispose() =
            timer.Dispose()
            (pulse :> IDisposable).Dispose()

[<AllowNullLiteral>]
type TaskBarButton(info, ?thumbnailPopupVisible:unit -> bool, ?reportPreviews:string -> unit) as this =
    let Cell = CellScope()
    let _os = OS()
    let taskbar = _os.getTaskbar().Value
    let mutable badgedIcon : TaskbarBadgedIcon option = None
    let infoCell = Cell.create(None)
    let tabWindowsCell = Cell.create(Map2())
    /// Each window has a class and a pinned procedure of its own, freed with it.
    let windows = Collections.Generic.Dictionary<IntPtr,IDisposable>()
    let appIdPrefix = "WindowTabs.Group."
    let appId = appIdPrefix + Guid.NewGuid().ToString()
    let sources = Collections.Generic.Dictionary<IntPtr,(int * int) * bool>()
    let snapOnly = Collections.Generic.Dictionary<IntPtr,(int * int) * bool>()
    let identity hwnd =
        let mutable pid = 0
        let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,tid
    let mutable badgeMembers = Set.empty<IntPtr>
    let mutable badges : NativeBadgeRefresh option = None
    let stopRefresh() =
        badges |> Option.iter(fun monitor -> (monitor :> IDisposable).Dispose())
        badges <- None
    let addTab hwnd =
        StartupTrace.measure "taskbar.proxy.add" (fun () -> taskbar.AddTab(hwnd) |> ignore)
    let registerTab hwndTab =
        let hr = StartupTrace.measure "taskbar.preview.register" (fun () -> taskbar.RegisterTab(hwndTab, this.window.hwnd))
        TaskbarPreviewTrace.write "register" hwndTab "" (sprintf "host=%d hr=0x%08X" (this.window.hwnd.ToInt64()) hr)
        hr
    let orderTab hwnd (next:IntPtr) =
        let hr = taskbar.SetTabOrder(hwnd,next)
        TaskbarPreviewTrace.write "order" hwnd "" (sprintf "next=%d hr=0x%08X" (next.ToInt64()) hr)
        hr
    let registrations = TaskbarPreview.Registrations(registerTab,orderTab,
                            (fun hwnd -> taskbar.SetTabActive(hwnd,this.window.hwnd,0)),defaultArg reportPreviews ignore)
    let forgetPreview hwnd =
        if registrations.Forget hwnd then taskbar.UnregisterTab(hwnd) |> ignore
    let tabOrder (config:TbButton) = config.tabs.map(fst).choose(tabWindowsCell.value.tryFind)
    let orderedPreviews() =
        match infoCell.value with
        | Some info -> (tabOrder info).list
        | None -> []
    /// A new window can leave its group and join again within moments (Neovide and Alacritty
    /// change their title as they start). Explorer can take the new preview's registration after
    /// the order that places it, and then shows it first, so the order is sent again once settled.
    let resendTabOrder = new System.Windows.Forms.Timer(Interval=500)
    let mutable verifyAfterSwitch = false
    /// Each application follows its preview's owner between virtual desktops, so this window
    /// owns the previews: a window without a taskbar button of its own shows on every desktop.
    /// Explorer, though, hands a click on a thumbnail to the last active window under the
    /// clicked preview's top owner, which opened the group's last active tab. So while the
    /// group's thumbnails are up the previews have no owner; their applications keep the desktop
    /// they were on meanwhile.
    let mutable previewsReleased = false
    let mutable activeTab = IntPtr.Zero
    let syncPreviews restart repeat =
        if not previewsReleased then
            let handles = orderedPreviews() |> List.map(fun (tab:TaskbarTab) -> tab.window.hwnd)
            let retry = registrations.Sync(handles,activeTab,restart)
            if retry || (repeat && handles.Length>1) then
                resendTabOrder.Stop()
                resendTabOrder.Start()
    do resendTabOrder.Tick.Add(fun _ ->
        resendTabOrder.Stop()
        let restart = verifyAfterSwitch
        verifyAfterSwitch <- false
        syncPreviews restart false)
    let showActive (preview:IntPtr) =
        activeTab <- preview
        taskbar.ActivateTab(this.window.hwnd)
        if not previewsReleased && not (registrations.Activate preview) then syncPreviews true false
    let refreshActive hwnd =
        let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
        if TaskbarPreview.shouldRefreshActive previewsReleased hwnd (WinUserApi.GetForegroundWindow()) owner activeTab then
            showActive owner
    let nativeSource hwnd = this.isNative hwnd && this.ownsApplication hwnd
    let snapSource hwnd =
        match snapOnly.TryGetValue hwnd with
        | true,(owner,_) -> identity hwnd=owner && this.ownsApplication hwnd
        | _ -> nativeSource hwnd
    let snap = new TaskbarSnap(snapSource,refreshActive)
    let mutable livePopup = IntPtr.Zero
    let detectPopup live =
        let tray = WinUserApi.FindWindow("Shell_TrayWnd",(null:string))
        let pid = Win32Helper.GetWindowProcessId
        let explorer = if tray=IntPtr.Zero then 0 else pid tray
        let visible hwnd = WinUserApi.IsWindowVisible hwnd && not (WindowCloaking.IsCloaked hwnd)
        let findNext after cls title = WinUserApi.FindWindowEx(IntPtr.Zero,after,cls,title)
        if livePopup<>IntPtr.Zero && (explorer=0 || pid livePopup<>explorer || not (visible livePopup)) then
            livePopup <- IntPtr.Zero
        if livePopup=IntPtr.Zero && live && explorer<>0 then
            let hwnd = Win32Helper.GetTopLevelWindowFromPoint(Control.MousePosition)
            if hwnd<>IntPtr.Zero && visible hwnd then
                let window = _os.windowFromHwnd hwnd
                let popup = int window.style &&& WindowsStyles.WS_POPUP <> 0
                if TaskbarPreview.liveFlyout explorer (pid hwnd) window.className window.isTopMost popup then
                    livePopup <- hwnd
        livePopup<>IntPtr.Zero || TaskbarPreview.popupVisible explorer findNext visible pid
    let thumbnailsShown live =
        match thumbnailPopupVisible with Some shown -> shown() | None -> detectPopup live
    let chainPreview (preview:IntPtr) =
        WinUserApi.SetWindowLong(preview,WindowLongFieldOffset.GWL_HWNDPARENT,
            (if previewsReleased then IntPtr.Zero else this.window.hwnd)) |> ignore
    let rechain = new System.Windows.Forms.Timer(Interval=400)
    let mutable hiddenChecks = 0
    do rechain.Tick.Add(fun _ ->
        // Explorer hides its popup before it activates the selected proxy.
        // Reparenting in between redirects the click to the last active tab.
        if thumbnailsShown false then hiddenChecks <- 0
        elif hiddenChecks=0 then hiddenChecks <- 1
        elif hiddenChecks<3 && WinUserApi.GetForegroundWindow()=WinUserApi.FindWindow("Shell_TrayWnd",(null:string)) then
            hiddenChecks <- hiddenChecks+1
        else
            rechain.Stop()
            hiddenChecks <- 0
            previewsReleased <- false
            TaskbarPreviewTrace.write "previews-restored" this.window.hwnd "" ""
            // A preview whose owner changes is no longer one of the button's tabs to Explorer:
            // each is registered again, in order, with the active one marked.
            for (tab:TaskbarTab) in orderedPreviews() do
                chainPreview tab.window.hwnd
                forgetPreview tab.window.hwnd
                // Explorer keeps thumbnails it was given; asked again, the previews are let go again.
                tab.invalidate()
            syncPreviews true true)
    // DWM can request all the images before Explorer shows the popup. Check
    // briefly after the first request, even if the remaining images are cached.
    let popupCheck = new System.Windows.Forms.Timer(Interval=50)
    let mutable checksLeft = 0
    let tryRelease live =
        if not previewsReleased && thumbnailsShown live then
            popupCheck.Stop()
            resendTabOrder.Stop()
            verifyAfterSwitch <- false
            previewsReleased <- true
            snap.previewOpened()
            TaskbarPreviewTrace.write "previews-released" this.window.hwnd "" ""
            for (tab:TaskbarTab) in orderedPreviews() do chainPreview tab.window.hwnd
            rechain.Start()
    do popupCheck.Tick.Add(fun _ ->
        checksLeft <- checksLeft-1
        if checksLeft<=0 then popupCheck.Stop()
        tryRelease false)
    let _window = lazy(
        let config() : TbButton = infoCell.value.Value
        
        let rec window = this.createDwmWindow {
            //if you don't assign popup, the style will default to WS_CAPTION which ends up performing
            //hittesting and stealing mouse input, i.e. the window will not be transparent to mouse in upper left corner
            style = WindowsStyles.WS_POPUP
            //a black window appears visible sized to group without this (after resizing group)
            exStyle = 
                WindowsExtendedStyles.WS_EX_LAYERED |||
                //set no activate so that this window doesn't get "ACTIVATE" events when a window in the group
                //is minimized
                WindowsExtendedStyles.WS_EX_NOACTIVATE |||
                //need to set this since we set NOACTIVATE - from MSDN, NOACTIVATE causes the window to
                //not be shown in taskbar, the result is that we can't update the icon for the button for some
                //reason unless we set appwindow style in addition to noactivate
                WindowsExtendedStyles.WS_EX_APPWINDOW
            activate = fun() ->
                syncPreviews true false
                config().activate()
            icon = fun() -> match badgedIcon with Some(badged) -> badged.icon | None -> config().icon
            handler = fun msg ->
                match msg.msg with
                | message when message=TaskbarPreview.buttonCreated && message<>0 ->
                    TaskbarPreviewTrace.write "button-created" msg.hwnd "" ""
                    registrations.ButtonCreated()
                    syncPreviews true true
                    0
                | WindowMessages.WM_SYSCOMMAND ->
                    match msg.wParam.ToInt32() &&& 0xFFF0 with
                    | SystemMenuCommandValues.SC_CLOSE ->
                        config().close()
                        0
                    | SystemMenuCommandValues.SC_RESTORE ->
                        config().setMinimized false
                        0
                    // Minimizing an owner hides the windows it owns, which would leave the group.
                    | SystemMenuCommandValues.SC_MINIMIZE ->
                        config().setMinimized true
                        0
                    | _ ->
                        msg.def()
                | WindowMessages.WM_CLOSE -> 0
                | WindowMessages.WM_DWMSENDICONICLIVEPREVIEWBITMAP ->
                    TaskbarPreviewTrace.write "host-request" msg.hwnd "" ""
                    msg.def()
                | WindowMessages.WM_NCCALCSIZE -> 0
                | _ -> msg.def()
        } 
                
        window.setAppId(appId)
        window)

    do 
        this.update info

    /// How a tab's preview is found from its window.
    static member key (hwnd:IntPtr) = hwnd.ToString()

    member this.os = _os

    member this.window : Window = _window.Force()

    member this.invalidate() =
        tabWindowsCell.value.values.iter <| fun (tab:TaskbarTab) ->
            tab.invalidate()

    /// Explorer is showing the group's thumbnails: a click on one must open that tab.
    member this.releasePreviews(?live:bool) =
        // DWM also refreshes cached images after registration with no popup open.
        let live = defaultArg live false
        if previewsReleased && (live || hiddenChecks>0) && thumbnailsShown live then hiddenChecks <- 0
        tryRelease live
        if not previewsReleased && not popupCheck.Enabled then
            checksLeft <- 5
            popupCheck.Start()

    /// Shows a preview as the group's active tab.
    member _.markActive(preview:IntPtr) = showActive preview

    /// Whether the previews are let go while thumbnails are up.
    member _.arePreviewsReleased = previewsReleased

    member this.update info =
        let findOrCreate (map:Cell<Map2<_,_>>) key create =
            match map.value.tryFind key with
            | Some(item) -> item
            | None ->
                let item = create()
                map.map(fun m -> m.add key item)
                item

        let tabs = Set2(info.tabs.map(fst))

        tabWindowsCell.value.items.iter <| fun (tab, tabWindow:TaskbarTab) ->
            if not(tabs.contains(tab)) then
                tabWindow.Dispose()
                tabWindowsCell.map(fun tabWindows -> tabWindows.remove(tab))

        let prevInfo = infoCell.value
        infoCell.set(Some(info))

        // Notify the shell before the group releases its previous icon copies.
        let sameIcons (badged:TaskbarBadgedIcon) =
            let others = List.truncate TaskbarBadgedIcon.maxStacked info.otherIcons
            obj.ReferenceEquals(badged.source,info.icon) &&
            badged.stacked.Length=others.Length && List.forall2 (fun a b -> obj.ReferenceEquals(a,b)) badged.stacked others
        if badgedIcon |> Option.exists sameIcons |> not then
            let previous = badgedIcon
            let badged = new TaskbarBadgedIcon(info.icon,info.otherIcons)
            badgedIcon <- Some badged
            this.window.setIcons(badged.icon)
            previous |> Option.iter(fun icon -> (icon :> IDisposable).Dispose())

        // Each change is a notice to Explorer; updates come with every title and focus change.
        let unchanged (read:TbButton -> 'a) = prevInfo |> Option.exists(fun previous -> read previous = read info)
        if not(unchanged(fun i -> i.bounds)) then this.window.move(info.bounds)
        if not(unchanged(fun i -> i.text)) then this.window.setText(info.text)
        // Explorer can sample the icon and choose a monitor as soon as the
        // host becomes visible. Publish only after both sizes and bounds exist.
        if prevInfo.IsNone then
            this.window.showNoActivate()
            addTab this.window.hwnd
        
        info.tabs.iter <| fun (tab, tabConfig) ->
            let isNew = not(tabWindowsCell.value.contains tab)
            let tabWindow = findOrCreate tabWindowsCell tab <| fun() ->
                let config() = infoCell.value.Value.tabs.find(fst >> (=) tab) |> snd
                let tabWindow = TaskbarTab(this, config, (fun() -> this.window.clientSize),tab)
                tabWindow.window.dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_FORCE_ICONIC_REPRESENTATION 1
                tabWindow.window.dwmSetAttribute DWMWINDOWATTRIBUTE.DWMWA_HAS_ICONIC_BITMAP 1
                tabWindow.window.setAppId(appId)
                chainPreview tabWindow.window.hwnd
                tabWindow

            let previous = prevInfo |> Option.bind(fun previous -> previous.tabs.tryFind(fst >> (=) tab)) |> Option.map snd
            if isNew || not(unchanged(fun i -> i.bounds)) then tabWindow.window.move(info.bounds)
            if isNew || previous |> Option.forall(fun config -> config.text<>tabConfig.text) then tabWindow.window.setText(tabConfig.text)
            if isNew || previous |> Option.forall(fun config -> not(obj.ReferenceEquals(config.icon,tabConfig.icon))) then
                tabWindow.window.setIcons(tabConfig.icon)
            
        let prevTabOrder = 
            match prevInfo with
            | Some(prevInfo) -> tabOrder prevInfo
            | None -> List2()

        let tabOrder = tabOrder info
        // Removed tabs are already absent from both lists. Only a new
        // registration needs the delayed repeat, not a drag within the strip.
        if tabOrder.count>prevTabOrder.count then syncPreviews true true
        elif tabOrder.list<>prevTabOrder.list || prevInfo |> Option.exists(fun old -> old.tabs.count<>info.tabs.count) then
            syncPreviews true false
       
    /// The order was just changed and is to be sent again.
    member this.isResendingTabOrder = resendTabOrder.Enabled

    /// Switching tabs need not activate the taskbar host. Coalesce rapid switches
    /// so a silent loss is checked once, outside the foreground change itself.
    member _.verifyAfterTabSwitch() =
        if not previewsReleased then
            verifyAfterSwitch <- true
            resendTabOrder.Start()

    /// Explorer keeps a destroyed preview in the group's list unless it is told the tab closed.
    member this.unregisterTab(hwnd:IntPtr) =
        forgetPreview hwnd
        if hwnd=activeTab then activeTab <- IntPtr.Zero

    /// A group can announce a window before its tab joins the strip, so the tab may have no preview window yet.
    member this.tryTabWindow key = tabWindowsCell.value.tryFind(key) |> Option.map(fun tab -> tab.window)

    member _.isNative hwnd =
        match sources.TryGetValue hwnd with
        | true,(owner,_) -> identity hwnd=owner
        | _ -> false

    member this.restoreNative(hwnd:IntPtr) =
        match snapOnly.TryGetValue hwnd with
        | true,(owner,originalBit) ->
            snapOnly.Remove hwnd |> ignore
            if identity hwnd=owner then snap.restore hwnd originalBit
        | _ -> ()
        match sources.TryGetValue hwnd with
        | true,(owner,originalBit) ->
            sources.Remove hwnd |> ignore
            if sources.Count=0 then stopRefresh()
            if WinUserApi.IsWindow hwnd && identity hwnd=owner then
                // An application can assign its own AppID while grouped. Restore only
                // the bit we borrowed and leave any replacement identity alone.
                snap.restore hwnd originalBit
                try
                    let current = Win32Helper.GetWindowAppId(hwnd)
                    if current=appId || (not (isNull current) && current.StartsWith(appIdPrefix,StringComparison.Ordinal)) then
                        Win32Helper.ClearWindowAppId hwnd
                with _ -> ()
                if this.ownsApplication hwnd then
                    try taskbar.DeleteTab(hwnd) |> ignore with _ -> ()
        | _ -> ()

    member this.restoreMembers() =
        badgeMembers <- Set.empty
        stopRefresh()
        for hwnd in List.ofSeq snapOnly.Keys do this.restoreNative hwnd
        for hwnd in List.ofSeq sources.Keys do this.restoreNative hwnd

    member this.startBadges(members:Set<IntPtr>) =
        let owned = members |> Set.filter this.ownsApplication
        let wanted = if owned.Count>=2 then owned else Set.empty
        if badgeMembers<>wanted then this.restoreMembers()
        if not wanted.IsEmpty && badgeMembers.IsEmpty then
            try
                badgeMembers <- wanted
                // An existing per-window AppID belongs to the application.
                for hwnd in wanted do
                    let owner = identity hwnd
                    if fst owner<>0 && not (TaskbarPreview.needsBadgeSource (Win32Helper.GetClassName hwnd)) then
                        snapOnly.Add(hwnd,(owner,TaskbarStyle.hasButton hwnd))
                        snap.settle hwnd |> ignore
                    elif fst owner<>0 && isNull(Win32Helper.GetWindowAppId hwnd) then
                        let originalBit = TaskbarStyle.hasButton hwnd
                        Win32Helper.SetWindowAppId(hwnd,appId)
                        sources.Add(hwnd,(owner,originalBit))
                        if not(TaskbarStyle.setButton hwnd true) then invalidOp "Taskbar registration failed"
                        addTab hwnd
                if sources.Count>0 then
                    let settle() =
                        for hwnd in List.ofSeq sources.Keys do
                            // DeleteTab would discard future native overlays.
                            if not(snap.settle hwnd) then this.restoreNative hwnd
                    // Releasing the proxy's slot reveals the latest member overlay, including
                    // the previous sender when the most recent one clears its badge.
                    let releaseOverlay() = taskbar.SetOverlayIcon(this.window.hwnd,IntPtr.Zero,"")
                    badges <- Some(new NativeBadgeRefresh(settle,releaseOverlay))
            with _ ->
                stopRefresh()
                for hwnd in List.ofSeq sources.Keys do this.restoreNative hwnd
                badgeMembers <- wanted

    member _.badgeFlash hwnd =
        if sources.ContainsKey hwnd then badges |> Option.iter(fun refresh -> refresh.Flash())

    /// Another group may already have taken over while this group's removal was queued.
    member _.ownsApplication(hwnd:IntPtr) = windows.ContainsKey(WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER))

    /// Peek must own only the application represented by that preview, rather than every tab.
    /// Whether the window took its owner, as `TabWindow.adoptWindow` says.
    member this.adoptWindow(hwnd:IntPtr, follow:bool, ?allowTakeover:bool) =
        let allowTakeover = defaultArg allowTakeover true
        match tabWindowsCell.value.tryFind(TaskBarButton.key hwnd) with
        | Some tab -> tab.adoptWindow(hwnd,follow,allowTakeover)
        | None ->
            // Discovery can announce a member before its preview joins the strip.
            let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
            if owner<>this.window.hwnd && (allowTakeover || not(TaskbarProxies.contains owner)) then
                WinUserApi.SetWindowLong(hwnd,WindowLongFieldOffset.GWL_HWNDPARENT,this.window.hwnd) |> ignore
            WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=this.window.hwnd

    member this.createDwmWindow (dwmWindow:DwmWindow) : Window =
        let wndProc m =
            let ({hwnd=hwnd; msg=msg; wParam=wParam; lParam=lParam}) = m
            // WM_ACTIVATE, WM_SHOWWINDOW, WM_ACTIVATEAPP, WM_MOUSEACTIVATE, WM_SYSCOMMAND
            if msg=0x06 || msg=0x18 || msg=0x1C || msg=0x21 || msg=0x112 then
                TaskbarPreviewTrace.write "message" hwnd "" (sprintf "msg=0x%X wParam=0x%X" msg (wParam.ToInt64()))
            match msg with
            | message when message=SnapShortcut.message ->
                // The flyout can already be closed while its click is still being delivered.
                if WinUserApi.GetWindow(wParam,GetWindowConstants.GW_OWNER)=hwnd then
                    snap.prepare(wParam,WinUserApi.GetForegroundWindow(),previewsReleased && thumbnailsShown false)
                0
            | WindowMessages.WM_ACTIVATE ->
                let state = WinDefApi.LOWORD(wParam)
                if state=int16 ActivateStateValues.WA_ACTIVE || state=int16 ActivateStateValues.WA_CLICKACTIVE then
                    dwmWindow.activate()
                    0
                else m.def()
            | WindowMessages.WM_GETICON -> int(dwmWindow.icon().Handle)
            | WindowMessages.WM_NCDESTROY ->
                TaskbarProxies.remove hwnd
                dwmWindow.handler(m)
            | _ -> dwmWindow.handler(m)

        let window = this.os.createWindow wndProc dwmWindow.style dwmWindow.exStyle 
        TaskbarProxies.add window.hwnd
        windows.[window.hwnd] <- window :?> IDisposable
        this.os.windowFromHwnd(window.hwnd)

    /// A tab's preview leaves with its tab, not with the whole group.
    member this.releaseWindow(hwnd:IntPtr) =
        match windows.TryGetValue hwnd with
        | true,window ->
            windows.Remove hwnd |> ignore
            // Shell window properties must be removed before DestroyWindow.
            try
                if TaskbarProxies.contains hwnd && Win32Helper.GetWindowAppId(hwnd)=appId then
                    Win32Helper.ClearWindowAppId hwnd
            with error ->
                TaskbarPreviewTrace.write "clear-app-id-failed" hwnd "" (sprintf "hr=0x%08X" error.HResult)
            window.Dispose()
        | _ -> ()

    /// The windows this button holds: its own and one per tab.
    member this.windowCount = windows.Count

    /// Each tab's preview window, which owns that tab's application window.
    member this.tabWindowHandles = tabWindowsCell.value.values.list |> List.map(fun (tab:TaskbarTab) -> tab.window.hwnd)

    interface IDisposable with
        member this.Dispose() =
            this.restoreMembers()
            (snap :> IDisposable).Dispose()
            resendTabOrder.Dispose()
            popupCheck.Dispose()
            rechain.Dispose()
            // Previews are unregistered while the window they belong to still exists.
            tabWindowsCell.value.items.iter <| fun (tab, tabWindow) ->
                tabWindow.Dispose()
            tabWindowsCell.set(Map2())
            for hwnd in List.ofSeq windows.Keys do this.releaseWindow hwnd
            badgedIcon |> Option.iter(fun icon -> (icon :> IDisposable).Dispose())
            badgedIcon <- None

and TaskbarTab(parent:TaskBarButton, config,size,key) =
    let os = OS()
    let mutable ownedWindow = IntPtr.Zero
    let rec _window = parent.createDwmWindow {
            style = WindowsStyles.WS_POPUP
            exStyle = WindowsExtendedStyles.WS_EX_LAYERED
            activate = fun() -> config().activate()
            icon = fun() -> config().icon
            handler = fun msg -> 
                match msg.msg with
                | WindowMessages.WM_SYSCOMMAND ->
                    match msg.wParam.ToInt32() with
                    | SystemMenuCommandValues.SC_CLOSE -> 
                        config().close()
                        0
                    | _ ->
                        msg.def()
                | WindowMessages.WM_DWMSENDICONICTHUMBNAIL ->
                    parent.releasePreviews()
                    let msgWindow = os.windowFromHwnd(msg.hwnd)
                    TaskbarPreviewTrace.write "thumbnail-request" msg.hwnd key ""
                    TaskbarPreview.send (fun () -> config().preview(Some msg.lParam.size))
                        id msgWindow.dwmSetIconicThumbnail
                    msg.def()
                | WindowMessages.WM_DWMSENDICONICLIVEPREVIEWBITMAP ->
                    parent.releasePreviews(live=true)
                    let msgWindow = os.windowFromHwnd(msg.hwnd)
                    TaskbarPreviewTrace.write "request" msg.hwnd key (sprintf "host=%d" (parent.window.hwnd.ToInt64()))
                    // Windows can trim a proxy's client area at the work-area edge.
                    let limit = size().intersect(msgWindow.clientSize)
                    if not limit.isEmptyArea then
                        TaskbarPreview.send (fun () ->
                            let image = config().preview(None)
                            TaskbarPreviewTrace.write "capture" msg.hwnd key (sprintf "%A" (image |> Option.map(fun img -> img.size.record)))
                            image)
                            (fun img -> img.crop(limit))
                            (fun img ->
                                let result = msgWindow.dwmPublishIconicLivePreview img
                                TaskbarPreviewTrace.write "publish" msg.hwnd key (sprintf "HRESULT=0x%08X bitmap=%A limit=%A" result img.size.record limit.record))
                    else TaskbarPreviewTrace.write "empty-client" msg.hwnd key (sprintf "%A" limit.record)
                    0
                // a ghost window is shown during peek preview if this isn't here
                | WindowMessages.WM_NCCALCSIZE -> 0
                | _ -> msg.def()
        }

    // Owned by the group's taskbar window, except while the group's thumbnails are up: see
    // TaskBarButton.releasePreviews.

    /// `follow`: the preview goes back just below its window if it is not there. Whether the
    /// window now has the preview for its owner: a Store app's frame, as Windows Settings', keeps
    /// none another process gives it.
    member this.adoptWindow(hwnd, follow:bool, allowTakeover:bool) =
        let ownedByPreview() = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=_window.hwnd
        let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
        if owner<>_window.hwnd && (allowTakeover || not(TaskbarProxies.contains owner) || owner=parent.window.hwnd) then
            StartupTrace.measure "taskbar.owner" (fun () ->
                WinUserApi.SetWindowLong(hwnd,WindowLongFieldOffset.GWL_HWNDPARENT,_window.hwnd) |> ignore
                // A new owner keeps its place in the z-order, which can be above the window it now
                // owns. Activating that window then raised nothing: Windows raises a window by its
                // top owner, already on top, so the window stayed under other tabs. The preview
                // goes just below the window, as an owner would be. Only once it is the owner:
                // moved with its owner, the group's taskbar window, the preview took every other
                // window of the group with it to just below a window that refused it, which came
                // back over the tab in front at each change of foreground.
                if ownedByPreview() then
                    WinUserApi.SetWindowPos(_window.hwnd,hwnd,0,0,0,0,
                        SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore)
        elif owner=_window.hwnd && follow && WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDNEXT)<>_window.hwnd then
            // Activating a window raises every window of the group's taskbar window with it, each
            // just above its preview, in the previews' order. The group stacks its windows and
            // leaves the previews behind, so the preview follows: else the next activation brought
            // an old order back, a tab behind a split over a pane, and the first window of an app
            // was not the one last used.
            WinUserApi.SetWindowPos(_window.hwnd,hwnd,0,0,0,0,
                SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE |||
                SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOOWNERZORDER) |> ignore
        let owned = ownedByPreview()
        if owned then ownedWindow <- hwnd
        owned

    /// Destroying an owner also destroys its owned windows; a preview never owns their lifetime.
    member private this.releaseOwnedWindow() =
        if ownedWindow<>IntPtr.Zero && WinUserApi.GetWindow(ownedWindow,GetWindowConstants.GW_OWNER)=_window.hwnd then
            WinUserApi.SetWindowLong(ownedWindow,WindowLongFieldOffset.GWL_HWNDPARENT,IntPtr.Zero) |> ignore
        ownedWindow <- IntPtr.Zero
    
    member this.window : Window = _window
    member this.invalidate() = this.window.dwmInvalidateIconicBitmaps()
    member this.Dispose() =
        this.releaseOwnedWindow()
        parent.unregisterTab(_window.hwnd)
        parent.releaseWindow(_window.hwnd)

/// Ordinary groups reclaim buttons removed by a previous combined session.
/// Shell calls are needed on visibility transitions, not on every z-order notification.
type TaskbarVisibility(setVisible:IntPtr * bool -> unit, ?shellIdentity:unit -> IntPtr) =
    let states = Collections.Generic.Dictionary<IntPtr,bool>()
    let shellIdentity = defaultArg shellIdentity (fun () -> WinUserApi.FindWindow("Shell_TrayWnd",null))
    let mutable shell = shellIdentity()
    let mutable changes = 0
    member _.set(hwnd,visible) =
        let current = shellIdentity()
        if current<>shell then states.Clear(); shell <- current
        match states.TryGetValue hwnd with
        | true,previous when previous=visible -> ()
        | _ ->
            setVisible(hwnd,visible)
            states.[hwnd] <- visible
            changes <- changes+1
    member _.forget hwnd = states.Remove hwnd |> ignore
    member _.changeCount = changes

/// AddTab can restore the icon without restoring the shell record used by Win+Arrow.
module TaskbarRegistration =
    // A transfer may retire the source STA before its check completes.
    let private pendingKey = "WindowTabs.CheckTaskbar.v1"
    let mark hwnd = WindowFlag.set pendingKey hwnd true
    let pending hwnd = WindowFlag.get pendingKey hwnd
    let private app = int64 WindowsExtendedStyles.WS_EX_APPWINDOW
    let private tool = int64 WindowsExtendedStyles.WS_EX_TOOLWINDOW
    let private style hwnd = WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64()
    let private identity hwnd = Win32Helper.GetWindowProcessId hwnd,Win32Helper.GetWindowThreadId hwnd
    let private independent hwnd =
        WinUserApi.IsWindowVisible hwnd && not (WindowCloaking.IsCloaked hwnd) &&
        WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=IntPtr.Zero &&
        style hwnd &&& tool=0L

    /// Reconsider the button without hiding the app, taking focus or changing its bounds.
    let refresh hwnd =
        let original = style hwnd
        let owner = identity hwnd
        if fst owner<>0 && independent hwnd then
            let write value = WinUserApi.SetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE,IntPtr(value:int64)) |> ignore
            try write ((original &&& ~~~app) ||| tool)
            finally
                if identity hwnd=owner then
                    let current = style hwnd
                    if current &&& tool<>0L then
                        write ((current &&& ~~~(app ||| tool)) ||| (original &&& app))

    /// Either taskbar can lose the copy of a group on the other monitor.
    /// The host's own screen does not tell us which copy needs repair.
    let mirroredOn primaryBar secondaryBar hwnd =
        primaryBar<>IntPtr.Zero && secondaryBar<>IntPtr.Zero && primaryBar<>secondaryBar && independent hwnd

    let mirrored hwnd =
        Environment.OSVersion.Version.Build>=22000 &&
        mirroredOn (WinUserApi.FindWindow("Shell_TrayWnd",null)) (WinUserApi.FindWindow("Shell_SecondaryTrayWnd",null)) hwnd

    /// WM_SETICON and AddTab alone leave the stale entry intact. Always
    /// restore the same host, including when Explorer fails during removal.
    let renew remove add fallback hwnd =
        let invoke call = try call hwnd with error -> error.HResult
        let removed = invoke remove
        let added = invoke add
        TaskbarPreviewTrace.write "desktop-return" hwnd "" (sprintf "remove=0x%08X add=0x%08X" removed added)
        if added<0 && invoke add<0 then fallback hwnd

    /// All members share their owner's desktop. Only the first notification
    /// after the shell reveals that owner starts the one-shot repair.
    type DesktopReturn(repair:unit -> unit) =
        let mutable away = false
        let pending = new CoalescedAction(120,repair)
        member _.Observe hidden =
            if hidden then pending.Cancel()
            elif away then pending.Request()
            away <- hidden
        member _.Reset() =
            pending.Cancel()
            away <- false
        interface IDisposable with
            member _.Dispose() = (pending :> IDisposable).Dispose()

    /// Let Explorer finish AddTab first. A transfer may have installed a new owner meanwhile.
    let verify hwnd (stillCurrent:unit -> bool) complete =
        let original = identity hwnd
        let token = WindowGroupToken.read hwnd
        if fst original=0 || not (independent hwnd) then complete() else
        let dispatcher = InvokerService.invoker
        Threading.Tasks.Task.Delay(200).ContinueWith((fun (_:Threading.Tasks.Task) ->
            let missing = try WindowCloaking.MissingTaskbarRegistration hwnd with _ -> false
            dispatcher.asyncInvoke(fun () ->
                try
                    if stillCurrent() && identity hwnd=original && WindowGroupToken.read hwnd=token && independent hwnd then
                        if missing then refresh hwnd
                        WindowFlag.set pendingKey hwnd false
                finally complete())),Threading.Tasks.TaskScheduler.Default) |> ignore

type TaskbarRestorePlugin(restoreWindow:IntPtr -> unit) =
    let restore hwnd = if WinUserApi.IsWindow hwnd then restoreWindow hwnd

    new() =
        let taskbar = OS().getTaskbar()
        TaskbarRestorePlugin(fun hwnd -> taskbar |> Option.iter(fun bar -> bar.AddTab(hwnd) |> ignore))

    interface IPlugin with
        member _.init() =
            let group = Services.get<WindowGroup>()
            group.added.Add(fun hwnd ->
                restore hwnd
                if group.restoringAfterRestart || TaskbarRegistration.pending hwnd then
                    TaskbarRegistration.verify hwnd (fun () -> group.windows.contains hwnd) ignore)
            group.exited.Add(fun () -> group.windows.items.iter restore)

/// A stable member/desktop context gets three attempts; unrelated UI events cannot restart it.
type TaskbarPlacementAttempts(?now:unit -> int64) =
    let watch = Diagnostics.Stopwatch.StartNew()
    let clock = defaultArg now (fun () -> watch.ElapsedMilliseconds)
    let mutable context : (Set<IntPtr> * Guid option * bool) option = None
    let mutable attempts = 0
    let mutable nextAt = 0L
    member _.Observe(members:Set<IntPtr>,desktop:Guid option,compatible:bool) =
        let value = members,desktop,compatible
        if context<>Some value then
            context <- Some value
            attempts <- 0
            nextAt <- 0L
    member _.TryBegin() =
        match context with
        | Some(_,Some desktop,true) when WindowCloaking.IsConcreteDesktopId desktop && attempts<3 && clock()>=nextAt ->
            attempts <- attempts+1
            true
        | _ -> false
    member _.Failed() = nextAt <- clock() + (if attempts=1 then 1000L else 2000L)
    member _.Succeeded() = attempts <- 0;nextAt <- 0L
    member _.RetryDelay = if attempts>0 && attempts<3 then Some(max 1 (int(nextAt-clock()))) else None
    member _.Count = attempts

type SuperBarPlugin(canShareInput:IntPtr -> bool, ?desktopOf:IntPtr -> Guid option, ?placeDesktop:IntPtr * Guid -> bool, ?getForeground:unit -> IntPtr) as this =
    let _os = OS()
    let getForeground = defaultArg getForeground WinUserApi.GetForegroundWindow

    let _taskbar = _os.getTaskbar().Value
    let taskbarVisibility = TaskbarVisibility(fun (hwnd,visible) ->
        StartupTrace.measure (if visible then "taskbar.window.show" else "taskbar.window.hide") (fun () ->
            (if visible then _taskbar.AddTab(hwnd) else _taskbar.DeleteTab(hwnd)) |> ignore))

    let previewInvoker = InvokerService.invoker
    let mutable taskbarButton : TaskBarButton = null
    /// Each member's program, looked up once: the icon is rebuilt on every title change.
    let apps = Collections.Generic.Dictionary<IntPtr,string>()
    /// The picture chosen for this group's button and its file, looked up again when the group's
    /// windows or the chosen pictures change.
    let mutable customIcon : (string * Icon) option = None
    let mutable customIconKnown = false
    let mutable iconSurface = Color.Empty
    let loadCustomIcon path =
        customIcon |> Option.iter(fun (_,icon) -> icon.Dispose())
        iconSurface <- Color.Empty
        let surface() =
            iconSurface <- GroupIconImage.taskbarSurface()
            iconSurface
        customIcon <- path |> Option.bind(fun path -> GroupIconFile.loadPicture surface path |> Option.map(fun icon -> path,icon))
    let mutable iconSubscription : IDisposable option = None
    /// The preview last shown as active, None while the group is not in front.
    let mutable activePreview : IntPtr option = None
    let flashingTabs = Collections.Generic.HashSet<string>()
    /// The windows the taskbar window owns.
    let adopted = Collections.Generic.HashSet<IntPtr>()
    let adoptionAttempts = Collections.Generic.HashSet<IntPtr>()
    /// Windows that kept no owner the group gave them, as a Store app's frame: each keeps its own button.
    let refusedOwner = Collections.Generic.HashSet<IntPtr>()
    /// The taskbar window last placed on the group's desktop.
    let mutable placedOwner = IntPtr.Zero
    let desktopOf = defaultArg desktopOf VirtualDesktop.groupingDesktopId
    let moveToDesktop (owner,desktop) =
        match WindowCloaking.TryGetDesktopId(owner) with
        | true,current when current=desktop -> true
        | _ -> WindowCloaking.MoveToDesktop(owner,desktop)
    let placeDesktop = defaultArg placeDesktop moveToDesktop
    /// Preview windows already on the group's desktop.
    let placedTabs = Collections.Generic.HashSet<IntPtr>()
    let placementRetry = new System.Windows.Forms.Timer(Interval=1000)
    let placementAttempts = TaskbarPlacementAttempts()
    let mutable placementMembers = Set.empty
    let mutable placementDesktop : Guid option = None
    let mutable desktopSubscription : IDisposable option = None
    let mutable disposed = false
    let mutable movingDesktop = false
    let mutable restoringButtons = false
    let mutable pendingRestore = None
    let mutable pendingExit : (unit -> unit) option = None
    let mutable unconfirmedMembers = Set.empty<IntPtr>
    let mutable departingMembers = Set.empty<IntPtr>
    let mutable exitCleanedUp = false
    let mutable currentCombineState = SingleWindow
    let desktopReturn = new TaskbarRegistration.DesktopReturn(fun () ->
        let owner = placedOwner
        if not disposed && not movingDesktop && not restoringButtons && currentCombineState=Combined &&
           taskbarButton<>null && not taskbarButton.arePreviewsReleased && owner<>IntPtr.Zero &&
           owner=taskbarButton.window.hwnd && TaskbarProxies.contains owner && TaskbarRegistration.mirrored owner then
            TaskbarRegistration.renew _taskbar.DeleteTab _taskbar.AddTab TaskbarRegistration.refresh owner)

    new() = SuperBarPlugin(fun hwnd -> Services.get<WindowGroup>().canShareInput hwnd)

    member this.os = _os
    
    member this.taskbar = _taskbar

    member this.wtGroup = Services.get<WindowGroup>()
    
    member this.ts = this.wtGroup.ts
    
    member this.invokeAsync(f) = this.wtGroup.invokeAsync(f)

    member this.tabActivate(hwnd, force) = this.wtGroup.tabActivate(hwnd, force)

    member this.foregroundTab = this.wtGroup.foregroundTab

    member this.zorder = this.wtGroup.zorder.value

    /// Removal notifies plugins before the deferred z-order refresh has dropped that HWND.
    /// A tab carried in and not let go yet is not one: the group's button came up for it, and the
    /// window in front, now owned by that new button, rose over the windows the drag passed.
    member private this.members = this.zorder.where(fun hwnd -> this.wtGroup.windows.contains hwnd && not(this.wtGroup.isHeldByDrag hwnd))

    /// The proxy must not attach an application's input queue across integrity levels.
    member private this.canCombine = this.members.count > 1 && this.members.all canShareInput

    member private this.appOf(hwnd:IntPtr) =
        match apps.TryGetValue hwnd with
        | true,app -> app
        | _ ->
            let app = try AppIdentity.key(this.os.windowFromHwnd(hwnd).pid.processPath) with _ -> ""
            apps.[hwnd] <- app
            app

    member private this.showInTaskbar(hwnd, visible) =
        if visible then
            this.release hwnd
            if not(TaskbarProxies.ownsWindow hwnd) then taskbarVisibility.set(hwnd,true)
        elif taskbarButton<>null && (taskbarButton:TaskBarButton).isNative hwnd then
            taskbarVisibility.forget hwnd
        else taskbarVisibility.set(hwnd,false)

    /// Member events can be missed while Explorer moves a group between desktops.
    member internal _.recheckDesktop() =
        if not disposed && not movingDesktop && not restoringButtons && placedOwner<>IntPtr.Zero then
            desktopReturn.Observe(WindowCloaking.IsCloakedByShell placedOwner)

    member _.taskbarVisibilityChanges = taskbarVisibility.changeCount
    member _.isAwaitingDesktopPlacement = placementRetry.Enabled
    member _.combineState = currentCombineState

    /// The tab menu and the diagnostics report say why the group's windows keep their own buttons.
    member private this.setCombineState state =
        currentCombineState <- state
        TaskbarCombineStates.set this.ts.hwnd state

    /// A window without a taskbar button is on no virtual desktop and shows on all of them;
    /// a window the taskbar window owns follows that window's desktop instead.
    member private this.adopt(desktop:Guid option) =
        if taskbarButton <> null && this.canCombine then
            let owner = (taskbarButton:TaskBarButton).window.hwnd
            // A new taskbar window starts on the desktop in view, which is not always the group's.
            let placed = owner=placedOwner ||
                         (desktop |> Option.exists(fun target ->
                             WindowCloaking.IsConcreteDesktopId target && placeDesktop(owner,target)))
            if placed then
                if owner<>placedOwner then desktopReturn.Observe(WindowCloaking.IsCloakedByShell owner)
                placedOwner <- owner
                // Each application follows the desktop of the preview that owns it, so the
                // previews go to the group's desktop before they take their applications.
                let tabs = taskbarButton.tabWindowHandles
                placedTabs.IntersectWith(tabs)
                let target =
                    desktop |> Option.orElse(
                        match WindowCloaking.TryGetDesktopId(owner) with
                        | true,current -> Some current
                        | _ -> None)
                target |> Option.filter WindowCloaking.IsConcreteDesktopId |> Option.iter(fun target ->
                    for tab in tabs do
                        if not(placedTabs.Contains tab) && moveToDesktop(tab,target) then placedTabs.Add tab |> ignore)
                this.members.iter <| fun hwnd ->
                    // A window this group held that another group's button now holds has moved
                    // there; its removal has not arrived yet. Taking it back would let this group's
                    // cleanup leave it with no owner. It stays marked as held, or the next refresh
                    // would take it as new; its removal clears that. A window new to this group may
                    // be taken over.
                    let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
                    let movedAway = adoptionAttempts.Contains hwnd && owner<>IntPtr.Zero && TaskbarProxies.contains owner && not(taskbarButton.ownsApplication hwnd)
                    if not movedAway && this.wtGroup.ownsWindow hwnd then
                        // Not while the group minimizes, restores or aligns followers: Windows raises each
                        // owned window during placement, and moving its preview above the active tab's preview
                        // makes a later follower placement re-stack the owner group with that tab in front.
                        // Native ownership becomes visible before the call returns. Remember the
                        // attempt first, so a concurrent transfer cannot make a refresh look new.
                        let firstAttempt = adoptionAttempts.Add hwnd
                        let owned = taskbarButton.adoptWindow(hwnd,this.wtGroup.isPlacementIdle && not this.wtGroup.isChangingMinimizeState && not(WinUserApi.IsIconic hwnd),allowTakeover=firstAttempt)
                        // A window that keeps no owner of ours is not taken over: it keeps its own button.
                        if owned then refusedOwner.Remove hwnd |> ignore else refusedOwner.Add hwnd |> ignore
                        if owned && adopted.Add hwnd then
                            TaskbarRegistration.mark hwnd
                            this.os.windowFromHwnd(hwnd).parkIfMinimized()
                            this.wtGroup.prepareMinimizeAnchor hwnd
            placed
        else false

    member private this.release(hwnd:IntPtr) =
        if taskbarButton<>null then taskbarButton.restoreNative hwnd
        adoptionAttempts.Remove hwnd |> ignore
        if adopted.Remove hwnd then
            if taskbarButton<>null && taskbarButton.ownsApplication hwnd then
                WinUserApi.SetWindowLong(hwnd, WindowLongFieldOffset.GWL_HWNDPARENT, IntPtr.Zero) |> ignore
            if not disposed && not movingDesktop then TaskbarRegistration.verify hwnd (fun () -> not disposed && not (adopted.Contains hwnd)) ignore

    member private this.releaseAll() =
        for hwnd in List.ofSeq adopted do this.release hwnd
        adoptionAttempts.Clear()

    member private this.clearTaskbarButton() =
        if taskbarButton<>null then
            desktopReturn.Reset()
            this.releaseAll()
            (taskbarButton :> IDisposable).Dispose()
            taskbarButton <- null
            TaskbarCombineStates.clearPreviews this.ts.hwnd
            activePreview <- None
            placedOwner <- IntPtr.Zero
            placedTabs.Clear()

    member private this.retryPlacement() =
        placementRetry.Stop()
        placementAttempts.RetryDelay |> Option.iter(fun interval ->
            placementRetry.Interval <- interval
            placementRetry.Start())

    member this.updateTaskbar(?refreshDesktop:bool) =
        if not disposed && not movingDesktop then
            StartupTrace.measure "taskbar.update" (fun () -> this.updateTaskbarCore(defaultArg refreshDesktop false))

    member private this.updateTaskbarCore(refreshDesktop) =
        if this.os.isWin7OrHigher then
            let members = this.members
            let memberSet = Set.ofSeq members.list
            if memberSet<>unconfirmedMembers then unconfirmedMembers <- Set.empty
            // Save moves the native windows before handing tabs to their new strips.
            // Adopting a departing window here would pull it back across desktops.
            if not departingMembers.IsEmpty then departingMembers <- Set.intersect departingMembers memberSet
            if refreshDesktop || memberSet<>placementMembers then placementDesktop <- members.tryPick desktopOf
            placementMembers <- memberSet
            let desktop = placementDesktop
            placementAttempts.Observe(memberSet,desktop,this.canCombine)
            if not this.canCombine || not unconfirmedMembers.IsEmpty || not departingMembers.IsEmpty ||
               (desktop.IsNone && placedOwner=IntPtr.Zero) then
                this.setCombineState(
                    if members.count<=1 then SingleWindow
                    elif not this.canCombine then DifferentPermissions
                    else DesktopUnknown)
                this.clearTaskbarButton()
                members.iter(fun hwnd -> this.showInTaskbar(hwnd,true))
                // The asynchronous desktop query publishes completion; no timer polls an unknown answer.
                placementRetry.Stop()
            elif placedOwner=IntPtr.Zero && not(placementAttempts.TryBegin()) then
                this.setCombineState PlacementFailed
                members.iter(fun hwnd -> this.showInTaskbar(hwnd,true))
                this.retryPlacement()
            elif members.isEmpty.not then
                // A hidden strip has no bounds; the preview is then the window alone.
                let stripShown = this.ts.visible && not(this.ts.bounds.size.isEmptyArea)
                let previewBounds =
                    if stripShown then this.ts.bounds.union(this.wtGroup.previewArea)
                    else this.wtGroup.previewArea
                let top = members.head
                let topTab = Tab(top)
                let chosen = this.chosenIcon top
                let tbButtonInfo = {
                    text = this.ts.tabInfo(topTab).text
                    bounds = previewBounds
                    // A chosen picture stands alone: it is the point, not the apps inside.
                    icon = chosen |> Option.defaultWith(fun () -> this.ts.tabInfo(topTab).iconBig)
                    otherIcons =
                        if chosen.IsSome then [] else
                        let topApp = this.appOf top
                        members.list |> List.filter(fun hwnd -> this.appOf hwnd <> topApp)
                        |> List.distinctBy this.appOf |> List.truncate TaskbarBadgedIcon.maxStacked
                        |> List.map(fun hwnd -> this.ts.tabInfo(Tab(hwnd)).iconBig)
                    activate = fun() ->
                        let source = taskbarButton
                        this.invokeAsync(fun () ->
                            let current = this.members
                            if not disposed && not movingDesktop && source<>null && obj.ReferenceEquals(source,taskbarButton) && current.isEmpty.not then
                                TaskbarPreviewTrace.write "group-proxy-activate" current.head "" (sprintf "foreground=%d" (WinUserApi.GetForegroundWindow().ToInt64()))
                                this.tabActivate(Tab(current.head), true))
                    setMinimized = fun minimized ->
                        // A queued Explorer retry can outlive the restore grace period or its proxy.
                        let foreground = getForeground()
                        let externalAtArrival = this.wtGroup.wasRecentlyExternallyRestored
                        let button = taskbarButton
                        let proxyHwnd = if button<>null then button.window.hwnd else IntPtr.Zero
                        let restoreMode = ShowDesktopCoordinator.observeProxyCommand(proxyHwnd, minimized, foreground)
                        this.invokeAsync(fun () ->
                            let current = this.members
                            if not disposed && not movingDesktop && button<>null && obj.ReferenceEquals(button,taskbarButton) && current.isEmpty.not then
                                let anyMinimized = current.any(fun hwnd -> WinUserApi.IsIconic hwnd)
                                let allMinimized = current.all(fun hwnd -> WinUserApi.IsIconic hwnd)
                                let rec ownsForeground depth hwnd =
                                    if hwnd=IntPtr.Zero || depth>8 then false
                                    elif current.any((=) hwnd) then WinUserApi.IsIconic(hwnd).not
                                    else ownsForeground (depth+1) (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER))
                                let foregroundInGroup =
                                    foreground<>IntPtr.Zero &&
                                    WinUserApi.IsIconic(foreground).not &&
                                    ((foreground=button.window.hwnd && not allMinimized) || ownsForeground 0 foreground)
                                let minimizingInFlight = this.wtGroup.isMinimizingInFlight
                                let restoringInFlight = this.wtGroup.isRestoringInFlight
                                let restoreDebouncing = this.wtGroup.isRestoreDebouncing
                                let recentlyExternallyRestored = externalAtArrival || this.wtGroup.wasRecentlyExternallyRestored
                                let isBulkRestore =
                                    restoreMode = BulkRestore ||
                                    ShowDesktopCoordinator.isBulkRestoring() ||
                                    (restoreMode = MaybeBulkRestore && ShowDesktopCoordinator.isBulkMinimizing())
                                let action =
                                    TaskbarPreview.decideCommand minimized isBulkRestore minimizingInFlight restoringInFlight restoreDebouncing
                                        recentlyExternallyRestored anyMinimized allMinimized foregroundInGroup
                                TaskbarPreviewTrace.write "proxy-set-minimized" current.head ""
                                    (sprintf "minimized=%b foreground=%d inGroup=%b anyMin=%b allMin=%b minFlight=%b resFlight=%b debounce=%b extRecent=%b mode=%A action=%A"
                                        minimized (foreground.ToInt64()) foregroundInGroup anyMinimized allMinimized minimizingInFlight restoringInFlight restoreDebouncing recentlyExternallyRestored restoreMode action)
                                // The proxy's WM_ACTIVATE hands foreground to the top tab; activating
                                // a member directly makes Explorer retry SC_RESTORE over a change it
                                // never asked for, and those retries re-enter this decision.
                                let activateViaProxy() =
                                    if WinUserApi.GetForegroundWindow()=button.window.hwnd then
                                        this.tabActivate(Tab(current.head), true)
                                    else
                                        this.os.windowFromHwnd(button.window.hwnd).setForeground(true)
                                let scheduleActivate() =
                                    if not isBulkRestore then
                                        match restoreMode with
                                        | BulkRestore -> ()
                                        | SingleClick ->
                                            ShowDesktopCoordinator.notifyUserActivated()
                                            activateViaProxy()
                                        | MaybeBulkRestore ->
                                            let targetButton = button
                                            Threading.Tasks.Task.Delay(40).ContinueWith((fun (_:Threading.Tasks.Task) ->
                                                this.invokeAsync(fun () ->
                                                    if not disposed && not movingDesktop && obj.ReferenceEquals(taskbarButton,targetButton) &&
                                                       not (ShowDesktopCoordinator.isBulkTransition()) && this.members.isEmpty.not then
                                                        ShowDesktopCoordinator.notifyUserActivated()
                                                        activateViaProxy())),
                                                Threading.Tasks.TaskScheduler.Default) |> ignore
                                match action with
                                | TaskbarPreview.MinimizeGroup ->
                                    this.wtGroup.minimizeAll()
                                | TaskbarPreview.RestoreGroup ->
                                    this.wtGroup.restoreAll()
                                    scheduleActivate()
                                | TaskbarPreview.ActivateGroup ->
                                    scheduleActivate()
                                | TaskbarPreview.IgnoreCommand -> ())
                    tabs = this.ts.lorder.map <| fun tab ->
                        let (Tab(hwnd)) = tab
                        TaskBarButton.key hwnd, {
                            close = fun() -> 
                                let (Tab(hwnd)) = tab
                                this.os.windowFromHwnd(hwnd).close()
                            preview = fun box ->
                                try
                                    let (Tab(hwnd)) = tab
                                    let window = this.os.windowFromHwnd(hwnd)
                                    // A minimized window sits far off screen; it shows where the group's windows are restored to.
                                    let anchor = this.wtGroup.previewArea
                                    let independent = TaskbarPreview.usesOwnFrame (IndependentWindowParking.parked hwnd)
                                                          this.wtGroup.keepWindowSizes this.wtGroup.layout (hwnd=top)
                                    let area =
                                        if window.isMinimized then anchor
                                        else TaskbarPreview.contentBounds independent anchor window.bounds
                                    let previewBounds =
                                        if not independent then previewBounds
                                        elif stripShown then this.ts.bounds.union(area)
                                        else area
                                    let contentLocation = TaskbarPreview.relativeLocation previewBounds area
                                    Some(TaskbarPreview.render box previewBounds.size
                                        contentLocation
                                        (this.ts.bounds.location.sub(previewBounds.location).Point)
                                        // The group stands in its last picture for a tab its app no longer paints.
                                        (fun scale ->
                                            let button = taskbarButton
                                            this.ts.tabInfo(tab).cachedPreview(scale,fun () ->
                                                previewInvoker.asyncInvoke(fun () ->
                                                    if button<>null && obj.ReferenceEquals(button,taskbarButton) then
                                                        button.tryTabWindow(TaskBarButton.key hwnd)
                                                        |> Option.iter(fun window -> window.dwmInvalidateIconicBitmaps()))))
                                        (fun () -> if stripShown then this.ts.renderTs(Some(tab)) else Img(Sz(1,1))))
                                with _ -> None
                            activate = fun() ->
                                let (Tab(hwnd)) = tab
                                let source = taskbarButton
                                TaskbarPreviewTrace.write "tab-activate" hwnd "" ""
                                this.invokeAsync <| fun() ->
                                    if not disposed && not movingDesktop && source<>null && obj.ReferenceEquals(source,taskbarButton) then
                                        this.tabActivate(tab, false)
                                        TaskbarPreviewTrace.write "tab-activated" hwnd ""
                                            (sprintf "foreground=%d" (WinUserApi.GetForegroundWindow().ToInt64()))
                            text = this.ts.tabInfo(tab).text
                            icon = this.ts.tabInfo(tab).iconSmall
                        }
                    close = fun() ->
                        this.ts.lorder.iter <| fun tab ->
                            let (Tab(hwnd)) = tab
                            this.os.windowFromHwnd(hwnd).close()
                        
                    }

                let button = 
                    match taskbarButton with
                    | null -> 
                        activePreview <- None
                        let button = new TaskBarButton(tbButtonInfo,reportPreviews=TaskbarCombineStates.setPreviews this.ts.hwnd)
                        taskbarButton <- button
                        button
                    | button -> 
                        button.update(tbButtonInfo)
                        button
                        

                // Only when it changes: the group's titles change far more often than its front tab.
                let active = this.foregroundTab |> Option.bind(fun (Tab(hwnd)) -> button.tryTabWindow(TaskBarButton.key hwnd)) |> Option.map(fun w -> w.hwnd)
                if active <> activePreview then
                    activePreview <- active
                    active |> Option.iter button.markActive

                if this.adopt desktop then
                    button.startBadges(memberSet)
                    this.setCombineState Combined
                    placementRetry.Stop()
                    placementAttempts.Succeeded()
                    // A window that refused the group's button, as a Store app's frame, keeps its own:
                    // hidden, it could only be reached through its tab.
                    members.iter(fun hwnd -> this.showInTaskbar(hwnd,refusedOwner.Contains hwnd))
                else
                    this.setCombineState PlacementFailed
                    // Keep each application's desktop and button until the proxy is safely placed.
                    this.clearTaskbarButton()
                    members.iter(fun hwnd -> this.showInTaskbar(hwnd,true))
                    placementAttempts.Failed()
                    this.retryPlacement()

    member this.onForegroundChanged() =
        this.updateTaskbar(refreshDesktop=placementDesktop.IsNone)

    /// The picture chosen for this group's button, if any: asked of the program once for each
    /// change of the group's windows or of the chosen pictures, and read from its file then.
    member private this.chosenIcon(member':IntPtr) =
        if not customIconKnown then
            customIconKnown <- true
            let path = try Services.program.groupIcon member' with _ -> None
            match path,customIcon with
            | Some path,Some(file,_) when file=path -> ()
            | _ -> loadCustomIcon path
        customIcon |> Option.map snd

    member this.onAdded(hwnd) =
        customIconKnown <- false
        this.updateTaskbar(refreshDesktop=true)
        if this.wtGroup.windows.count=1 && (this.wtGroup.restoringAfterRestart || TaskbarRegistration.pending hwnd) then
            TaskbarRegistration.verify hwnd (fun () -> not disposed && this.wtGroup.windows.contains hwnd && not (adopted.Contains hwnd)) ignore

    member this.onRemoved(hwnd) =
        customIconKnown <- false
        apps.Remove hwnd |> ignore
        refusedOwner.Remove hwnd |> ignore
        flashingTabs.Remove(TaskBarButton.key hwnd) |> ignore
        this.updateTaskbar()
        this.showInTaskbar(hwnd, true)
        taskbarVisibility.forget hwnd

    /// A tab stops flashing when its window redraws, which it also does when printed for a
    /// preview. Invalidating then would make the taskbar print it again, over and over.
    member this.onFlash(Tab(hwnd), flash) =
        if taskbarButton <> null then
            let key = TaskBarButton.key hwnd
            if flash && not(flashingTabs.Contains key) then taskbarButton.badgeFlash hwnd
            taskbarButton.tryTabWindow(key) |> Option.iter(fun tabWindow ->
                if flash || flashingTabs.Contains key then
                    if flash then flashingTabs.Add key |> ignore else flashingTabs.Remove key |> ignore
                    let flags = if flash then FlashWindowExFlags.FLASHW_TRAY else FlashWindowExFlags.FLASHW_STOP
                    Win32Helper.FlashWindow(tabWindow.hwnd, flags, 0).ignore
                    Win32Helper.FlashWindow(taskbarButton.window.hwnd, flags, 0).ignore
                    taskbarButton.invalidate())

    member this.onBoundsChanged() =
        if taskbarButton <> null then taskbarButton.invalidate()

    member this.onZorderChanged() =
        this.updateTaskbar(refreshDesktop=true)
        if taskbarButton<>null then taskbarButton.verifyAfterTabSwitch()

    member private this.syncPreviewOrder() =
        if not disposed && not movingDesktop && taskbarButton<>null && this.wtGroup.isPlacementIdle && not this.wtGroup.isChangingMinimizeState then
            for hwnd in this.members.list do
                if adopted.Contains hwnd && WinUserApi.IsWindow hwnd && not(WinUserApi.IsIconic hwnd) && this.wtGroup.ownsWindow hwnd then
                    taskbarButton.adoptWindow(hwnd,true,allowTakeover=false) |> ignore

    member this.onTabMoved(tab, index) =
        this.updateTaskbar()

    /// Explorer registers restored buttons asynchronously; their owners carry the desktop until then.
    member private this.restoreButtons(exiting:bool,complete:bool -> unit) =
        placementRetry.Stop()
        desktopReturn.Reset()
        if taskbarButton=null || adopted.Count=0 then
            if not exiting then this.clearTaskbarButton()
            complete true
        else
            restoringButtons <- true
            let button = taskbarButton
            let owner = button.window.hwnd
            button.restoreMembers()
            let members = List.ofSeq adopted |> List.filter(fun hwnd -> WinUserApi.IsWindow hwnd && button.ownsApplication hwnd)
            let identity hwnd =
                let mutable pid = 0
                let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
                pid,tid
            let identities = members |> List.map(fun hwnd -> hwnd,identity hwnd) |> Map.ofList
            let alive hwnd = WinUserApi.IsWindow hwnd && identity hwnd=identities.[hwnd]
            // Without APPWINDOW, Explorer ignores AddTab while a preview still owns the application.
            let registrationStyles = members |> List.choose(fun hwnd ->
                if not(TaskbarStyle.hasButton hwnd) && TaskbarStyle.setButton hwnd true then Some hwnd
                else None)
            for hwnd in members do taskbarVisibility.set(hwnd,true)
            let lookup = DesktopLookup((fun hwnd ->
                match WindowCloaking.TryGetDesktopId hwnd with true,id -> Some id | _ -> None),ThreadHelper.queueBackground)
            let watch = Diagnostics.Stopwatch.StartNew()
            let timer = new System.Windows.Forms.Timer(Interval=50)
            let mutable released = false
            let mutable completed = false
            let restoreStyles() =
                for hwnd in registrationStyles do
                    if alive hwnd then TaskbarStyle.setButton hwnd false |> ignore
            let finish ok =
                if not completed then
                    completed <- true
                    timer.Dispose()
                    restoringButtons <- false
                    let exit = pendingExit
                    pendingExit <- None
                    complete (ok && exit.IsNone)
                    let restore = pendingRestore
                    pendingRestore <- None
                    match exit with
                    | Some resume -> this.prepareExit resume
                    | None -> restore |> Option.iter this.endDesktopMove
            let release() =
                if not released then
                    released <- true
                    for hwnd in owner::members do lookup.Forget hwnd
                    if exiting then this.onGroupExited() else this.clearTaskbarButton()
                    restoreStyles()
                    // Owner/style changes can discard the earlier button; publish it once after teardown.
                    for hwnd in members do
                        if alive hwnd && WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=IntPtr.Zero then
                            taskbarVisibility.forget hwnd
                            taskbarVisibility.set(hwnd,true)
                    // Check again after the owner has gone, within the same exit deadline.
                    let mutable remaining = members.Length
                    let checkedOne() =
                        remaining <- remaining-1
                        if remaining=0 then finish true
                    if remaining=0 then finish true
                    for hwnd in members do
                        if alive hwnd then TaskbarRegistration.verify hwnd (fun () -> not completed && alive hwnd) checkedOne
                        else checkedOne()
            let check() =
                if released then
                    if watch.ElapsedMilliseconds>=3000L then finish false
                else
                let desktop = lookup.TryGet owner
                let answers = members |> List.map(fun hwnd ->
                    if alive hwnd && button.ownsApplication hwnd then Some(lookup.TryGet hwnd)
                    else None)
                let registered =
                    match desktop with
                    | Some(Some desktop) ->
                        answers |> List.forall(function None -> true | Some answer -> answer=Some(Some desktop))
                    | _ -> false
                if registered then release()
                // Reserve the last half second for checking the unowned records.
                elif watch.ElapsedMilliseconds>=2500L then
                    TaskbarPreviewTrace.write "restore-timeout" owner "" (sprintf "members=%d" members.Length)
                    if exiting then release()
                    else
                        // A move can be cancelled while the original owner is still intact.
                        restoreStyles()
                        finish false
            timer.Tick.Add(fun _ -> check())
            timer.Start()
            check()

    member private this.prepareExit(complete:unit -> unit) =
        disposed <- true
        if restoringButtons then pendingExit <- Some complete
        else this.restoreButtons(true,fun _ -> complete())

    /// Each application must have a real shell view before a cross-process move.
    member internal this.beginDesktopMove(ready:bool -> unit) =
        if disposed || movingDesktop then ready false
        else
            movingDesktop <- true
            this.restoreButtons(false,ready)

    /// Never adopt members onto a guessed desktop after a partial rollback.
    member internal this.endDesktopMove(confirmed:bool,leaving:Set<IntPtr>) =
        if restoringButtons then pendingRestore <- Some(confirmed,leaving)
        elif movingDesktop && not disposed then
            movingDesktop <- false
            unconfirmedMembers <- if confirmed then Set.empty else Set.ofSeq this.members.list
            departingMembers <- leaving
            placementMembers <- Set.empty
            this.updateTaskbar(refreshDesktop=true)

    /// A failed save may hand off fewer windows than the draft requested.
    member internal this.recoverDesktopMove(expected,leaving) =
        if not disposed && not movingDesktop && not restoringButtons && departingMembers<>leaving &&
           Set.ofSeq this.members.list=expected then
            departingMembers <- leaving
            this.updateTaskbar(refreshDesktop=true)

    member this.onGroupExited() =
        if not exitCleanedUp then
            exitCleanedUp <- true
            disposed <- true
            TaskbarCombineStates.remove this.ts.hwnd
            desktopSubscription |> Option.iter(fun subscription -> subscription.Dispose())
            desktopSubscription <- None
            iconSubscription |> Option.iter(fun subscription -> subscription.Dispose())
            iconSubscription <- None
            this.wtGroup.windows.items.iter(fun hwnd ->
                if WinUserApi.IsWindow hwnd then this.showInTaskbar(hwnd,true))
            placementRetry.Dispose()
            (desktopReturn :> IDisposable).Dispose()
            this.releaseAll()
            if taskbarButton <> null then
                (taskbarButton :> IDisposable).Dispose()
                taskbarButton <- null
            loadCustomIcon None

    interface IPlugin with
        member x.init() =
            let group = this.wtGroup
            group.addExitPreparation this.prepareExit
            desktopSubscription <- Some(VirtualDesktop.groupingReady.Subscribe(fun hwnd ->
                group.invokeAsync(fun () ->
                    if not disposed && group.windows.contains hwnd then this.updateTaskbar(refreshDesktop=true))))
            iconSubscription <- Some(Services.settings.notifyValue "groupIcons" (fun _ ->
                group.invokeAsync(fun () ->
                    if not disposed then
                        customIconKnown <- false
                        this.updateTaskbar())))
            let theme = ThemeService.changed.Subscribe(fun () ->
                group.invokeAsync(fun () ->
                    if not disposed && not iconSurface.IsEmpty && iconSurface<>GroupIconImage.taskbarSurface() then
                        loadCustomIcon (customIcon |> Option.map fst)
                        this.updateTaskbar()))
            group.exited.Add(fun _ -> theme.Dispose())
            this.wtGroup.foregroundChanged.Add this.onForegroundChanged
            group.cloakingChanged.Add this.recheckDesktop
            this.wtGroup.tabInfoChanged.Add(fun _ -> this.updateTaskbar())
            this.wtGroup.added.Add this.onAdded
            // A tab carried in is taken over once it is let go.
            this.wtGroup.dragReleased.Add(fun _ -> this.updateTaskbar())
            this.wtGroup.removed.Add this.onRemoved
            this.wtGroup.flash.Add this.onFlash
            this.wtGroup.previewBoundsChanged.Add this.onBoundsChanged
            this.wtGroup.previewReady.Add(fun hwnd ->
                if not disposed && taskbarButton<>null then
                    taskbarButton.tryTabWindow(TaskBarButton.key hwnd)
                    |> Option.iter(fun window -> window.dwmInvalidateIconicBitmaps()))
            this.wtGroup.zorder.changed.Add this.onZorderChanged
            this.wtGroup.placementSettled.Add this.syncPreviewOrder
            this.ts.tabMoved.Add this.onTabMoved
            this.wtGroup.exited.Add this.onGroupExited
            placementRetry.Tick.Add(fun _ ->
                placementRetry.Stop()
                this.updateTaskbar())
