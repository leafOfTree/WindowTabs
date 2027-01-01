// Run through tests/Run-Tests.ps1 -Suites WindowIcon (STA + Application.Run).
#r "System.Drawing"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.Collections.Concurrent
open System.Diagnostics
open System.Threading
open System.Windows.Forms
open Bemo
open Bemo.Win32.Forms

let cacheChecks() =
    let check condition message = if not condition then failwith message
    // Simulate shell lookups that all missed the initial cache check and finished together.
    do
        let publish = typeof<AppIcons>.GetMethod("CachePackagedIcon",Reflection.BindingFlags.Static ||| Reflection.BindingFlags.NonPublic)
        use bitmap = SystemIcons.Information.ToBitmap()
        let finish() = publish.Invoke(null,[|box "WindowIcon fixture|32";box bitmap|]) :?> Icon
        let winner = finish()
        let _,before,_,_ = RuntimeDiagnostics.resourceCounts()
        for _ in 1..100 do
            check (obj.ReferenceEquals(winner,finish())) "Concurrent package icon loads replaced the shared icon"
        let _,after,_,_ = RuntimeDiagnostics.resourceCounts()
        check (after<=before+2) "Duplicate package icon loads leaked native icon handles"
        use pixels = winner.ToBitmap()
        check (pixels.Width>0) "The shared package icon depended on a temporary handle"
    let callbacks = ConcurrentQueue<unit -> unit>()
    let dispatcher = {new IDispatcher with
        member _.CheckAccess = true
        member _.Send action = action()
        member _.Post action = callbacks.Enqueue(action)}
    let pumpUntil predicate =
        let timer = Stopwatch.StartNew()
        let mutable satisfied = predicate()
        while not satisfied && timer.ElapsedMilliseconds<5000L do
            let mutable callback = Unchecked.defaultof<unit -> unit>
            while callbacks.TryDequeue(&callback) do callback()
            Application.DoEvents()
            Thread.Sleep(1)
            satisfied <- predicate()
        check satisfied "Icon cache did not complete"
    let created = ConcurrentBag<WindowIconPair>()
    use entered = new ManualResetEventSlim(false)
    use release = new ManualResetEventSlim(false)
    let mutable calls,changes,time = 0,0,0L
    let mutable source = SystemIcons.Information
    let loader _ =
        let selected = source
        if Interlocked.Increment(&calls)=1 then
            entered.Set()
            check (release.Wait(5000)) "Blocked icon loader was not released"
        let icons = new WindowIconPair(selected.Clone() :?> Icon,selected.Clone() :?> Icon)
        created.Add icons
        icons
    let hwnd = IntPtr(12345)
    use cache = new WindowIconCache(dispatcher,(fun _ -> changes <- changes+1),load=loader,
                                    clock=(fun () -> time),identity=(fun _ -> 1,1))
    cache.get(hwnd) |> ignore
    check (entered.Wait(5000)) "Background icon loader did not start"
    // A loader waiting on the application cannot hold up foreground UI reads.
    for _ in 1..100 do cache.get(hwnd) |> ignore
    check (calls=1 && changes=0 && not release.IsSet) "Repeated reads waited for or duplicated the icon query"
    release.Set()
    pumpUntil(fun () -> changes=1)
    let first,_ = cache.get(hwnd)
    for _ in 1..100 do check (obj.ReferenceEquals(first,fst(cache.get(hwnd)))) "Cached read replaced icons"
    check (calls=1) "Warm cache queried the application"
    time <- 1001L
    cache.get(hwnd) |> ignore
    pumpUntil(fun () -> calls=2 && created.Count=2 && created |> Seq.exists(fun icons -> icons.isDisposed))
    check (changes=1 && obj.ReferenceEquals(first,fst(cache.get(hwnd)))) "Unchanged icon refresh repainted/replaced the cache"
    source <- SystemIcons.Warning
    cache.get(hwnd,force=true) |> ignore
    pumpUntil(fun () -> changes=2)
    check (not(obj.ReferenceEquals(first,fst(cache.get(hwnd))))) "Changed application icon was not published"
    check (created |> Seq.filter(fun icons -> not icons.isDisposed) |> Seq.length = 1) "Replaced icon copies leaked"
    cache.remove hwnd
    check (created |> Seq.forall(fun icons -> icons.isDisposed)) "Removing a window leaked cached icons"

    // A queued completion must be disposed even when a closing dispatcher drops Post.
    use completed = new ManualResetEventSlim(false)
    let mutable abandoned : WindowIconPair option = None
    let closingDispatcher = {new IDispatcher with
        member _.CheckAccess = true
        member _.Send action = action()
        member _.Post _ = completed.Set()}
    use closingCache = new WindowIconCache(closingDispatcher,(fun _ -> failwith "Disposed cache applied a result"),
                            identity=(fun _ -> 1,1),load=(fun _ ->
                                let pair = new WindowIconPair(SystemIcons.Application.Clone() :?> Icon,SystemIcons.Application.Clone() :?> Icon)
                                abandoned <- Some pair
                                pair))
    closingCache.get(hwnd) |> ignore
    check (completed.Wait(5000)) "Completion was not posted"
    (closingCache :> IDisposable).Dispose()
    check abandoned.Value.isDisposed "Dropped dispatcher completion leaked icons"

    // Removing/re-adding the same HWND while a query runs discards its old generation.
    use staleEntered = new ManualResetEventSlim(false)
    use staleRelease = new ManualResetEventSlim(false)
    let mutable oldPair : WindowIconPair option = None
    let mutable staleCalls,staleChanges = 0,0
    use generations = new WindowIconCache(dispatcher,(fun _ -> staleChanges <- staleChanges+1),
        identity=(fun _ -> 1,1),load=(fun _ ->
            let index = Interlocked.Increment(&staleCalls)
            let pair = new WindowIconPair(SystemIcons.Warning.Clone() :?> Icon,SystemIcons.Warning.Clone() :?> Icon)
            if index=1 then
                oldPair <- Some pair
                staleEntered.Set()
                check (staleRelease.Wait(5000)) "Stale loader was not released"
            pair))
    generations.get(hwnd) |> ignore
    check (staleEntered.Wait(5000)) "Stale loader did not start"
    generations.remove hwnd
    generations.get(hwnd) |> ignore
    staleRelease.Set()
    pumpUntil(fun () -> staleChanges=1)
    check (oldPair.Value.isDisposed && staleCalls=2) "Reused HWND accepted/leaked an old query result"
    use forcedEntered = new ManualResetEventSlim(false)
    use forcedRelease = new ManualResetEventSlim(false)
    let mutable forcedCalls,forcedChanges = 0,0
    use forced = new WindowIconCache(dispatcher,(fun _ -> forcedChanges <- forcedChanges+1),
        identity=(fun _ -> 1,1),load=(fun _ ->
            let index = Interlocked.Increment(&forcedCalls)
            let icon = if index=1 then SystemIcons.Information else SystemIcons.Warning
            if index=1 then
                forcedEntered.Set()
                check (forcedRelease.Wait(5000)) "Forced-refresh loader was not released"
            new WindowIconPair(icon.Clone() :?> Icon,icon.Clone() :?> Icon)))
    forced.get(hwnd) |> ignore
    check (forcedEntered.Wait(5000)) "Forced-refresh loader did not start"
    for _ in 1..100 do forced.get(hwnd,force=true) |> ignore
    forcedRelease.Set()
    pumpUntil(fun () -> forcedChanges=2)
    check (forcedCalls=2) "Icon changes during a query were lost or caused duplicate workers"
    let mutable navigationReads,navigationChanges = 0,0
    use explorer = new WindowIconCache(dispatcher,(fun _ -> navigationChanges <- navigationChanges+1),
        clock=(fun () -> 0L),identity=(fun _ -> 1,1),load=(fun _ ->
            let index = Interlocked.Increment(&navigationReads)
            // Explorer still reports the previous folder when the title first changes.
            let icon = if index<3 then SystemIcons.Information else SystemIcons.Warning
            new WindowIconPair(icon.Clone() :?> Icon,icon.Clone() :?> Icon)))
    explorer.get(hwnd) |> ignore
    pumpUntil(fun () -> navigationChanges=1)
    explorer.explorerNavigation(hwnd)
    pumpUntil(fun () -> navigationChanges=2)
    check (navigationReads=3) "Explorer kept the previous folder icon after navigation"
    let home = "shell:::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}"
    check (WindowIconPair.forLocation @"C:\Home" |> Option.isNone) "A regular Home folder got the shell location icon"
    use homeImage = LaunchIcons.file home 32
    if not (isNull homeImage) then
        let expected = GroupIconFile.fromBitmap homeImage
        use template = new WindowIconPair(expected,expected)
        use tab = WindowIconPair.forLocation home |> Option.get
        check (tab.fingerprint=template.fingerprint) "Explorer Home did not use the template's shell icon"
    printfn "PASS: nonblocking icon cache, merged requests, unchanged/changed refresh, removal, HWND reuse and dropped-dispatcher disposal."

let main () =
    cacheChecks()
    let check condition message = if not condition then failwith message
    let os = OS()
    let mutable replies = Map.empty<int,IntPtr>
    let wnd = os.createWindow (fun msg ->
        if msg.msg = WindowMessages.WM_GETICON then
            replies |> Map.tryFind (int msg.wParam) |> Option.defaultValue IntPtr.Zero |> fun icon -> icon.ToInt32()
        else msg.def()) WindowsStyles.WS_POPUP 0
    try
        let small = SystemIcons.Information.Handle
        let large = SystemIcons.Warning.Handle
        let query size = Win32Helper.GetWindowIcon(wnd.hwnd, size)
        replies <- Map.ofList [(IconTypeCodes.ICON_SMALL2, small)]
        // Regression: the old implementation overwrote this success with a null class icon.
        check (query IconTypeCodes.ICON_SMALL = small) "ICON_SMALL2 lost"
        check (query IconTypeCodes.ICON_BIG = small) "Large request missing SMALL2 fallback"
        replies <- Map.ofList [(IconTypeCodes.ICON_BIG, large)]
        check (query IconTypeCodes.ICON_SMALL = large) "Small request missing large fallback"
        replies <- Map.ofList [IconTypeCodes.ICON_SMALL, small; IconTypeCodes.ICON_BIG, large]
        check (query IconTypeCodes.ICON_SMALL = small) "Small icon priority changed"
        check (query IconTypeCodes.ICON_BIG = large) "Large icon priority changed"
        replies <- Map.empty
        WinUserApi.SetClassLong(wnd.hwnd, ClassLongFieldOffset.GCL_HICON, large) |> ignore
        check (query IconTypeCodes.ICON_SMALL <> IntPtr.Zero) "Class large icon fallback missing"
        WinUserApi.SetClassLong(wnd.hwnd, ClassLongFieldOffset.GCL_HICONSM, small) |> ignore
        check (query IconTypeCodes.ICON_SMALL = small) "Class small icon fallback missing"
        replies <- Map.ofList [(IconTypeCodes.ICON_SMALL2, large)]
        check (query IconTypeCodes.ICON_SMALL = large) "Class icon overwrites SMALL2"
        // A tab must retain a valid owned copy when the application destroys its icon.
        let original = SystemIcons.Information.Clone() :?> Icon
        use copy = Ico.fromHandle original.Handle |> Option.get
        check (copy.Handle <> original.Handle) "Icon still borrows application handle"
        original.Dispose()
        use pixels = copy.ToBitmap()
        check (pixels.Width > 0) "Copied icon became invalid"
        check (Ico.fromHandle IntPtr.Zero |> Option.isNone) "Null icon accepted"
        use old = SystemIcons.Information.Clone() :?> Icon
        use replacement = SystemIcons.Warning.Clone() :?> Icon
        let native = os.createWindow (fun msg -> msg.def()) WindowsStyles.WS_POPUP 0
        try
            let window = os.windowFromHwnd(native.hwnd)
            window.setIcons(old)
            window.setIcons(replacement)
            old.Dispose()
            check (Win32Helper.GetWindowIcon(native.hwnd,IconTypeCodes.ICON_SMALL)=replacement.Handle) "Native small icon retained a released cached handle"
            check (Win32Helper.GetWindowIcon(native.hwnd,IconTypeCodes.ICON_BIG)=replacement.Handle) "Native big icon retained a released cached handle"
        finally (native :?> IDisposable).Dispose()
        // Tray frames must use their small canvas rather than inherit logo whitespace.
        for side in [16;20;24;32;48] do
            use stream = typeof<IconSprite>.Assembly.GetManifestResourceStream("Bemo.ico")
            use icon = new Icon(stream,side,side)
            use bitmap = icon.ToBitmap()
            let occupied = [for y in 0..bitmap.Height-1 do
                                for x in 0..bitmap.Width-1 do
                                    if bitmap.GetPixel(x,y).A >= 128uy then yield x,y]
            check (not occupied.IsEmpty) "Application icon is empty"
            let xs,ys = occupied |> List.unzip
            check (List.max xs - List.min xs + 1 >= side-3 &&
                   List.max ys - List.min ys + 1 >= side-3) "Small application icon has excessive transparent padding"
        let rose = Color.FromArgb(214,73,113)
        for width in [5;6;7;8;12;16;24;32;48] do
            for drop in [0.0;0.10] do
                let expected =
                    if SystemInformation.HighContrast then SystemColors.WindowText
                    elif drop>0.0 then Color.FromArgb(168,56,88)
                    else rose
                for surface in [Color.Black;Color.White;Color.FromArgb(50,28,20);Color.FromArgb(122,99,34)] do
                    use marked = new Bitmap(width+4,width+4)
                    use g = Graphics.FromImage(marked)
                    let smoothing = g.SmoothingMode
                    TagDot.draw g surface drop (Rectangle(2,2,width,width)) rose
                    let center = marked.GetPixel(2+width/2,2+width/2)
                    check (center.ToArgb()=expected.ToArgb())
                        (sprintf "The %dpx tag dot changed on %A: %A" width surface center)
                    check (marked.GetPixel(0,0).A=0uy && g.SmoothingMode=smoothing) "The tag dot changed surrounding artwork"
                    for y in 0..marked.Height-1 do
                        for x in 0..marked.Width-1 do
                            let pixel = marked.GetPixel(x,y)
                            if pixel.A>128uy then
                                let same a b = abs (int a-int b)<=2
                                check (same pixel.R expected.R && same pixel.G expected.G && same pixel.B expected.B)
                                    "A distinct tag dot acquired a contrasting rim"
        if not SystemInformation.HighContrast then
            for surface in [Color.White;Color.Black;Color.FromArgb(40,72,130);Color.FromArgb(198,155,80);rose] do
                for width in [5;6;7;8;12] do
                    use marked = new Bitmap(width,width)
                    use g = Graphics.FromImage(marked)
                    g.Clear(surface)
                    TagDot.draw g surface 0.0 (Rectangle(0,0,width,width)) surface
                    let mid,last = width/2,width-1
                    check (marked.GetPixel(mid,mid).ToArgb()=surface.ToArgb()) "A matching background replaced the tag colour"
                    for x,y in [mid,0;mid,last;0,mid;last,mid] do
                        let contrast = TextContrast.ratio (marked.GetPixel(x,y)) surface
                        check (contrast>=3.0) (sprintf "A %dpx matching tag disappeared on %A at %d,%d: %.2f" width surface x y contrast)
        // A large icon with colour only in its bottom-right quadrant used to
        // render blank because IconSprite cropped the top-left 20x20 pixels.
        for side in [16;32;40;48;64;256] do
            use source = new Bitmap(side,side)
            do
                use g = Graphics.FromImage(source)
                g.Clear(Color.Transparent)
                let start = side*3/5
                g.FillRectangle(Brushes.Red,start,start,side-start,side-start)
            let handle = source.GetHicon()
            try
                use icon = Icon.FromHandle(handle)
                let sprite : IconSprite = { glyphColor=Color.Empty; icon=icon; size=Sz(20,20); opacity=1.0f; rim=false }
                use rendered = (sprite :> ISprite).image.bitmap
                let pixel = rendered.GetPixel(17,17)
                check (pixel.A > 0uy && pixel.R > 200uy) (sprintf "%dpx icon was cropped instead of scaled" side)
                check (rendered.GetPixel(2,2).A=0uy) (sprintf "%dpx icon lost its transparent quadrant" side)
            finally
                WinUserApi.DestroyIcon(handle) |> ignore
        printfn "Window icon fallback, priority, lifetime and scaling checks passed."
    finally
        (wnd :?> IDisposable).Dispose()
TestInit.run main
