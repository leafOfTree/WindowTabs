#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Threading
open System.Collections.Concurrent
open Bemo
open Bemo.Json

let check condition message = if not condition then failwith message

[<System.Runtime.InteropServices.DllImport("user32.dll")>]
extern void NotifyWinEvent(int eventId, nativeint hwnd, int objectId, int childId)

module CloakProbe =
    [<System.Runtime.InteropServices.DllImport("dwmapi.dll")>]
    extern int DwmSetWindowAttribute(nativeint hwnd, int attribute, int& value, int size)
    [<System.Runtime.InteropServices.DllImport("user32.dll")>]
    extern nativeint SendMessage(nativeint hwnd, int msg, nativeint wParam, nativeint lParam)

/// Runs a check while handling a message sent from another thread, an input-synchronous call.
type SyncCallWindow(onMessage:unit -> unit) =
    inherit System.Windows.Forms.NativeWindow()
    override this.WndProc(m:System.Windows.Forms.Message byref) =
        if m.Msg = 0x8001 then onMessage() else base.WndProc(&m)

let keyboardRecovery() =
    let callbacks = ResizeArray<KeyboardHookCallback>()
    let removed = ResizeArray<int>()
    let delays = ResizeArray<int>()
    let resets = ResizeArray<int>()
    let calls = ResizeArray<int>()
    let mutable refuse = -1
    let mutable time = Int32.MaxValue-60
    let advance ms = time <- time+ms
    let install callback =
        let id = callbacks.Count
        callbacks.Add callback
        if id=refuse then None
        else Some {new IDisposable with member _.Dispose() = removed.Add id}
    use chain = new KeyboardHookChain(install,delays.Add,fun () -> time)
    let key id = callbacks.[id](nativeint WindowMessages.WM_KEYDOWN,KBDLLHOOKSTRUCT())
    let mutable take = false
    let mutable stall = false
    let dispatch id _ =
        calls.Add id
        if stall then
            advance 1100
            chain.Activity(time)
            check (chain.Check().IsNone) "Recovery re-entered a keyboard callback"
        if take then Some 1 else None
    use input = chain.Register(dispatch 0,fun () -> resets.Add 0)
    use switcher = chain.Register(dispatch 1,fun () -> resets.Add 1)
    advance 5000
    check (chain.Check().IsNone && delays.Count=0) "Idle time reset the hooks"
    take <- true
    check (key 1=Some 1) "The front hook did not take its key"
    chain.Activity(time)
    check (chain.Check().IsNone && delays.Count=0) "Taking a key made the older hook look dead"
    take <- false
    advance 500
    chain.Activity(time-500)
    check (chain.Check().IsNone && delays.Count=0) "A queued notification reset a healthy hook"
    chain.Activity(time)
    key 1 |> ignore
    key 0 |> ignore
    check (chain.Check().IsNone) "A late callback renewed a healthy chain"
    // Only the older hook stops getting events. Both must return in their original order.
    advance 500
    key 1 |> ignore
    chain.Activity(time)
    // The switcher takes Tab during the grace period. That explains this
    // event only, not the missing input-manager callback for the prior key.
    take <- true
    advance 10
    key 1 |> ignore
    take <- false
    advance 40
    check (chain.Check()=Some true && Seq.toList removed=[0;1] && Seq.toList resets=[0;1])
          "One missing hook did not recover the chain"
    calls.Clear()
    for id in [1;0;3;2] do key id |> ignore
    check (Seq.toList calls=[1;0]) "Replaced hooks ran a shortcut twice or reversed its priority"
    advance 200
    chain.Activity(time)
    check (Seq.last delays=1800 && callbacks.Count=4) "A second stall was lost or bypassed the cooldown"
    advance 1800
    // A partial installation must roll back without dropping the live hooks.
    refuse <- 5
    check (chain.Check()=Some false && Seq.last removed=4 && Seq.last delays=500 && resets.Count=2)
          "Failed replacement removed a working hook or did not schedule a retry"
    calls.Clear()
    key 3 |> ignore
    check (Seq.toList calls=[1] && chain.Check()=Some true) "The retry lost an existing subscription"
    calls.Clear()
    for id in [5;4;7;6] do key id |> ignore
    check (Seq.toList calls=[1;0]) "A discarded replacement came back after a retry"
    switcher.Dispose()
    stall <- true
    key 6 |> ignore
    stall <- false
    check (chain.Check()=Some true && Seq.last resets=0 && callbacks.Count=9)
          "A timed-out callback did not recover or revived a disabled switcher"
    advance 2500
    chain.Activity(time)
    input.Dispose()
    check (chain.Check().IsNone && chain.Count=0 && Seq.sort removed |> Seq.toList = [0;1;2;3;4;6;7;8])
          "Shutdown leaked hooks or ran a pending reinstall"

    // Closing a switcher during reset removes its transient hook from the new chain.
    let mutable popup = None
    let close() = popup |> Option.iter(fun (hook:IDisposable) -> hook.Dispose())
    use parent = chain.Register(dispatch 0,close)
    use temporary = chain.Register(dispatch 1,fun () -> failwith "Reset a closed switcher")
    popup <- Some temporary
    advance 2500
    chain.Activity(time)
    check (chain.Check()=Some true && chain.Count=1 && Seq.last removed=12)
          "Closing a switcher during recovery leaked its temporary keyboard hook"
    advance 2500
    let delayed (msg:int) flags =
        let data = KBDLLHOOKSTRUCT(flags=flags,time=time-1100)
        callbacks.[11](nativeint msg,data) |> ignore
    calls.Clear()
    delayed WindowMessages.WM_KEYDOWN LlKeyboardHookFlags.LLKHF_INJECTED
    check (chain.Check().IsNone && calls.Count=1) "An injected timestamp made a healthy hook look late"
    delayed WindowMessages.WM_SYSKEYDOWN 0
    delayed WindowMessages.WM_KEYDOWN 0
    check (calls.Count=1) "A timed-out physical press ran a stale action before recovery"
    delayed WindowMessages.WM_SYSKEYUP LlKeyboardHookFlags.LLKHF_UP
    check (calls.Count=2) "An old release could not clear its capture"
    check (chain.Check()=Some true) "A slow message pump escaped detection when the callback itself was fast"

    let attempts = ResizeArray<int>()
    use failed = new KeyboardHookChain((fun _ -> None),attempts.Add,fun () -> time)
    use disabled = failed.Register((fun _ -> None),ignore)
    for _ in 1..3 do failed.Check() |> ignore
    check (Seq.toList attempts=[50;500;1000]) "An unavailable keyboard hook caused an unbounded retry"
    advance 3000
    failed.Activity(time)
    check (Seq.last attempts=50) "New input could not retry a failed installation"

/// Post a notification to this process's message-only window. No keyboard input
/// is sent to Windows or to applications on the user's input desktop.
let nativeKeyboardRecovery() =
    let target() =
        let ok,hwnd = KeyboardActivityWindow.TryGetTarget()
        check ok "Could not read this process's raw input registration"
        Option.ofNullable hwnd
    check ((target()).IsNone) "An earlier keyboard activity window was still registered"
    let mutable resets = 0
    let register() = OS().registerKeyboardLLHook((fun _ -> None),onReset=(fun () -> resets <- resets+1))
    let waitFor count =
        let watch = Diagnostics.Stopwatch.StartNew()
        while resets<count && watch.ElapsedMilliseconds<3000L do
            Windows.Forms.Application.DoEvents()
            Thread.Sleep(5)
    let before = KeyboardHooks.counts()
    use first = register()
    let hwnd = target() |> Option.defaultWith(fun () -> failwith "No keyboard activity window")
    use second = register()
    use other = new KeyboardActivityWindow(Action<int> ignore)
    check (not other.Registered && target()=Some hwnd) "Another listener stole the activity window"
    Thread.Sleep(80)
    for _ in 1..3 do
        check (WinUserApi.PostMessage(hwnd,WindowMessages.WM_INPUT,1n,0n)) "Could not post a keyboard activity notification"
    waitFor 2
    check (resets=2 && KeyboardHooks.counts()=(fst before+1L,snd before))
          "Missed keyboard notifications did not trigger one native reinstallation"
    second.Dispose()
    check (target()=Some hwnd) "Removing one hook stopped recovery for another"
    first.Dispose()
    check ((target()).IsNone && not (WinUserApi.IsWindow hwnd)) "Keyboard activity window survived its last hook"

    // With the raw input slot taken, a blocked message pump is the fallback signal.
    use foreign = new KeyboardActivityWindow(Action<int> ignore)
    check foreign.Registered "Could not claim the vacant raw keyboard registration"
    use fallback = register()
    check (target()=Some foreign.Handle) "The fallback took over an existing raw keyboard registration"
    Thread.Sleep(1100)
    waitFor 3
    check (resets=3 && KeyboardHooks.counts()=(fst before+2L,snd before))
          "The fallback did not recover after the message pump stalled"
    fallback.Dispose()
    check (target()=Some foreign.Handle) "Closing the fallback removed another listener"

let main() =
    let lookup = OS()
    let first = lookup.windowFromHwnd 123n
    let next = lookup.windowFromHwnd 123n
    check (first=next && not(obj.ReferenceEquals(first,next))) "Window lookup retained a previous HWND wrapper"
    let history = JObject()
    for n in 1..12 do TabIconChoices.remember (sprintf "C:/icons/%d.png" n) history
    TabIconChoices.remember "c:/ICONS/12.png" history
    TabIconChoices.remember "builtin:warning" history
    let recent = TabIconChoices.recent history
    check (recent.Length=10 && recent.Head="c:/ICONS/12.png") "Recent icons were not bounded and deduplicated"
    let glyph value = EmojiChoice.prefix+value
    for value in ["👩‍💻";"A";"a";"文";"👩‍💻"] do TabIconChoices.remember (glyph value) history
    TabIconChoices.remember "builtin:warning" history
    let expected = ["👩‍💻";"文";"a";"A"] |> List.map(fun text -> glyph text,text)
    check ((TabIconChoices.recent history).Length=10 && GroupIconFile.recentItems history=expected)
          "Recent glyphs should preserve case and joined emoji, move repeats first and exclude Windows icons"
    for path,_,_ in TabIconChoices.builtins do
        match GroupIconFile.load path with
        | Some icon -> icon.Dispose()
        | None -> failwith ("Built-in icon did not load: "+path)
    check (TabIconChoices.windows.Length=12) "Windows icon list must contain twelve choices"
    for path,_ in TabIconChoices.windows do
        match GroupIconFile.load path with
        | Some icon -> icon.Dispose()
        | None -> failwith ("Windows icon failed: "+path)
    for path,_,_,color in TabIconChoices.common do
        match GroupIconFile.load path with
        | Some icon ->
            use icon = icon
            use image = GroupIconFile.menuBitmap 16 icon
            let pixels = [for y in 0..15 do for x in 0..15 do yield image.GetPixel(x,y)]
            check ((pixels |> List.filter(fun pixel -> pixel.A>128uy) |> List.length)>=8) "System glyph rendered empty at menu size"
            use full = icon.ToBitmap()
            if path="builtin:star" || path="builtin:heart" then
                check (full.GetPixel(64,64).A=255uy) "A filled system glyph retained its hollow centre"
            if path="builtin:game" then
                check (full.GetPixel(35,64).A=0uy && full.GetPixel(90,51).A=0uy && full.GetPixel(64,64).A>128uy) "Game controller lost its controls"
            if path="builtin:globe" then
                check (full.GetPixel(42,64).A=0uy && full.GetPixel(64,40).A>128uy && full.GetPixel(43,50).A<128uy) "Globe lost its curved meridian"
        | None -> failwith ("Common icon failed to load: "+path)
    use themeIcon = Drawing.SystemIcons.Application.Clone() :?> Drawing.Icon
    for background in [Drawing.Color.White;Drawing.Color.FromArgb(40,40,40)] do
        let foreground = GroupIconFile.contrastColor background Drawing.Color.Goldenrod
        use image = GroupIconFile.menuBitmapOn 16 themeIcon "builtin:star" background
        let ink = [for y in 0..15 do for x in 0..15 do let pixel = image.GetPixel(x,y) in if pixel.A=255uy then yield pixel]
        check (not ink.IsEmpty && (ink |> List.filter(fun pixel -> abs(int pixel.R-int foreground.R)<=2 && abs(int pixel.G-int foreground.G)<=2 && abs(int pixel.B-int foreground.B)<=2) |> List.length)*2>=ink.Length) "System icon lost its theme-adapted preset colour"
        check (foreground.R<>foreground.B) "The coloured system glyph became monochrome"
    for side in [16;24;32] do
        for native in [16;32;64] do
            use icon = new Drawing.Icon(Drawing.SystemIcons.Application,Drawing.Size(native,native))
            use image = GroupIconFile.menuBitmap side icon
            check (image.Width=side && image.Height=side) "Menu icon dimensions depended on the source icon size"
    check (WindowsAppsIcon.matches "C:/Windows/System32/ApplicationFrameHost.exe") "Windows apps host was not recognized"
    match GroupIconFile.load "C:/Windows/System32/ApplicationFrameHost.exe" with
    | Some icon ->
        use icon = icon
        use bitmap = icon.ToBitmap()
        check (bitmap.GetPixel(8,8).B=212uy && bitmap.GetPixel(31,31).A=0uy) "Windows apps picker icon differed from App Rules"
    | None -> failwith "Windows apps icon did not load"
    let customWindow = IntPtr 123
    let identity hwnd = if hwnd=customWindow then Some(42,100L,17L) else None
    let custom = customWindow,Some "game",Some(PaletteColor 2),Some "custom.png",TabIconLayout.OriginalMain
    let root = JObject(JProperty("windowCustomizations",WindowCustomizations.write identity [custom]))
    check (WindowCustomizations.read identity root=[custom]) "Window name and colour did not survive serialization"
    check ((WindowCustomizations.read (fun _ -> Some(42,101L,17L)) root).IsEmpty) "A reused process inherited a window's custom name or colour"
    check ((WindowCustomizations.read (fun _ -> None) root).IsEmpty) "A closed window's customizations were restored"
    check ((WindowCustomizations.read (fun _ -> Some(42,100L,18L)) root).IsEmpty) "A reused HWND inherited another window's customizations"
    let cleared = JObject(JProperty("windowCustomizations",WindowCustomizations.write identity [customWindow,None,None,None,TabIconLayout.CustomMain]))
    check ((WindowCustomizations.read identity cleared).IsEmpty) "Resetting a name and colour left saved overrides"

    let iconOnly = customWindow,None,None,Some "custom.png",TabIconLayout.CustomOnly
    let iconRoot = JObject(JProperty("windowCustomizations",WindowCustomizations.write identity [iconOnly]))
    check (WindowCustomizations.read identity iconRoot=[iconOnly]) "An icon-only customization was lost"
    let legacy = JObject(JProperty("windowCustomizations",JArray(JObject(JProperty("hwnd",123),JProperty("pid",42),JProperty("started",100L),JProperty("stamp",17L),JProperty("name","legacy")))))
    check (WindowCustomizations.read identity legacy=[customWindow,Some "legacy",None,None,TabIconLayout.CustomMain]) "Old customizations without an icon stopped loading"
    let picture = IO.Path.Combine(IO.Path.GetTempPath(),Guid.NewGuid().ToString()+".png")
    try
        use bitmap = new Drawing.Bitmap(64,64)
        use graphics = Drawing.Graphics.FromImage bitmap
        graphics.Clear Drawing.Color.Red
        bitmap.Save(picture,Drawing.Imaging.ImageFormat.Png)
        use originalBitmap = new Drawing.Bitmap(32,32)
        use originalGraphics = Drawing.Graphics.FromImage originalBitmap
        originalGraphics.Clear Drawing.Color.Blue
        let handle = originalBitmap.GetHicon()
        use original = try Drawing.Icon.FromHandle(handle).Clone() :?> Drawing.Icon finally WinUserApi.DestroyIcon(handle) |> ignore
        use cache = new TabIconCache()
        let custom = cache.get(customWindow,Some picture,original)
        let render icon =
            let image = new Drawing.Bitmap(80,80)
            use ink = Drawing.Graphics.FromImage image
            TabIconImage.draw ink icon (Drawing.Rectangle(0,0,64,64))
            image
        use composed = render custom
        check (composed.GetPixel(8,8).R>240uy && composed.GetPixel(56,56).B>240uy) "Custom tab icon lost its original bottom-right badge"
        check (composed.GetPixel(24,24).R>240uy && composed.GetPixel(45,45).R>240uy && composed.GetPixel(46,46).B>240uy && composed.GetPixel(60,8).R>240uy && composed.GetPixel(76,76).B>240uy) "The app badge did not project beyond the custom picture at the bottom right"
        check (obj.ReferenceEquals(custom,cache.get(customWindow,Some picture,original))) "An unchanged tab icon was recreated"
        use reversed = render (cache.get(customWindow,Some picture,original,TabIconLayout.OriginalMain))
        check (reversed.GetPixel(8,8).B>240uy && reversed.GetPixel(76,76).R>240uy) "The custom badge did not swap places with the original icon"
        let plain = cache.get(customWindow,Some picture,original,TabIconLayout.CustomOnly)
        use alone = render plain
        check (alone.GetPixel(56,56).R>240uy && alone.GetPixel(76,76).A=0uy && TabIconImage.overhang plain 16=0) "A hidden badge still took space"
        check (obj.ReferenceEquals(original,cache.get(customWindow,None,original))) "Restoring a tab icon did not return its original"
        check (obj.ReferenceEquals(original,cache.get(customWindow,Some(picture+".missing"),original))) "A missing custom icon did not fall back to the original"
        let coffee = cache.get(customWindow,Some (EmojiChoice.prefix+"☕"),original)
        check (not (obj.ReferenceEquals(coffee,original)) && TabIconImage.overhang coffee 16=3) "The emoji lost its projecting application badge"
        use composite = render coffee
        check (composite.GetPixel(75,75).B=255uy && composite.GetPixel(40,40).ToArgb()<>Drawing.Color.Blue.ToArgb())
              "The emoji badge must identify the application without covering the center"
        use small = new Drawing.Bitmap(16,16)
        use canvas = Drawing.Graphics.FromImage small
        TabIconImage.draw canvas coffee (Drawing.Rectangle(0,0,16,16))
        let pixels = [for x in 0..15 do for y in 0..15 do if small.GetPixel(x,y).A>64uy then yield x,y]
        check (pixels.Length>50 && (pixels |> List.map fst |> List.distinct |> List.length)>=14) "The emoji did not fill the tab icon slot"
        use transferred = new TabIconCache()
        use transferredImage = render (transferred.get(customWindow,Some picture,original))
        check (transferredImage.GetPixel(8,8).R>240uy && transferredImage.GetPixel(56,56).B>240uy) "A new group could not rebuild the custom icon"
    finally
        IO.File.Delete picture

    let mixed = JObject(JProperty("windowCustomizations",JArray(root.["windowCustomizations"].[0].DeepClone(),JObject(JProperty("hwnd",999),JProperty("pid",42),JProperty("started",100L),JProperty("stamp",17L),JProperty("name","old")))))
    let mutable identityCalls = 0
    let restored,pending = WindowCustomizations.restore (fun hwnd -> identityCalls<-identityCalls+1;identity hwnd) mixed
    check (restored=[custom] && identityCalls=2 && pending.IsSome) "Startup cleanup repeated validation or lost a valid customization"
    check (WindowCustomizations.cleanup mixed pending.Value && identityCalls=2) "Deferred cleanup queried window identities again"
    check (WindowCustomizations.read identity mixed=[custom]) "Cleanup changed a valid name or colour"
    check ((snd (WindowCustomizations.restore identity mixed)).IsNone) "Clean settings scheduled an unnecessary write"
    mixed.["windowCustomizations"] <- JArray()
    check (not(WindowCustomizations.cleanup mixed pending.Value)) "Startup cleanup overwrote a newer reset"
    // Compare the old restore-only scan with restore plus cleanup planning; JSON parsing and disk IO are outside this measurement.
    for count in [100;1000] do
        let data = [1..count] |> List.map(fun n -> IntPtr n,Some "game",Some(PaletteColor 2),None,TabIconLayout.CustomMain)
        let all _ = Some(42,100L,17L)
        let sample = JObject(JProperty("windowCustomizations",WindowCustomizations.write all data))
        for stale in [false;true] do
            let identify (hwnd:IntPtr) = if stale && hwnd.ToInt64()%2L=0L then None else all hwnd
            let baseline() = WindowCustomizations.read identify sample |> ignore
            let planned() = WindowCustomizations.restore identify sample |> ignore
            let median action =
                for _ in 1..5 do action()
                [for _ in 1..31 do
                    let timer = Diagnostics.Stopwatch.StartNew()
                    action()
                    timer.Stop()
                    yield timer.Elapsed.TotalMilliseconds] |> List.sort |> List.item 15
            let before,after = median baseline,median planned
            printfn "PERF customization-startup entries=%d stale=%b restore=%.3fms with-cleanup=%.3fms overhead=%.3fms" count stale before after (after-before)
            check (after<=before*3.0+5.0) "Planning startup cleanup added excessive restore latency"

    let queued = ResizeArray<unit -> unit>()
    let mutable desktopReads = 0
    let desktopA,desktopB = Guid.NewGuid(),Guid.NewGuid()
    let mutable queriedDesktop = desktopA
    let mutable lookupTime = DateTime.UtcNow
    let lookup = DesktopLookup((fun _ -> desktopReads<-desktopReads+1;Some queriedDesktop),queued.Add,now=(fun () -> lookupTime))
    let mutable desktopReady = 0
    use desktopSubscription = lookup.Ready.Subscribe(fun _ -> desktopReady<-desktopReady+1)
    let probeHwnd = IntPtr(123)
    for _ in 1..100 do check ((lookup.TryGet probeHwnd).IsNone) "Discovery waited for or invented an unfinished shell answer"
    check (desktopReads=0 && queued.Count=1) "Discovery ran a shell query inline or duplicated pending work"
    queued.[0]()
    check (lookup.TryGet probeHwnd=Some(Some desktopA) && desktopReady=1) "A completed desktop query did not wake discovery"
    lookupTime <- lookupTime.AddSeconds(2.0)
    check (lookup.TryGet probeHwnd=Some(Some desktopA) && queued.Count=2) "Desktop moves could not refresh a cached answer"
    check ((lookup.Confirmed probeHwnd).IsNone) "A pending refresh exposed an obsolete desktop to merging"
    lookup.Forget probeHwnd
    check ((lookup.TryGet probeHwnd).IsNone && queued.Count=3) "A reused HWND inherited a previous desktop answer"
    queued.[1]()
    check ((lookup.TryGet probeHwnd).IsNone && desktopReady=1) "An obsolete shell query republished a destroyed window"
    queriedDesktop <- desktopB
    queued.[2]()
    check (lookup.TryGet probeHwnd=Some(Some desktopB) && desktopReady=2) "A reused HWND lost its new desktop answer"
    check (lookup.Confirmed probeHwnd=Some desktopB) "A fresh desktop was unavailable for merging"
    let desktop value () = value
    let unexpectedDesktop() = failwith "A confirmed desktop unnecessarily fell back to the visible desktop"
    check (VirtualDesktop.resolveGroupingDesktop (desktop(Some desktopB)) unexpectedDesktop unexpectedDesktop unexpectedDesktop=Some desktopB)
          "A known background desktop was replaced by the current visible desktop"
    check (VirtualDesktop.resolveGroupingDesktop (desktop None) (desktop(Some desktopB)) unexpectedDesktop unexpectedDesktop=Some desktopB)
          "A grouped window lost its taskbar owner's desktop"
    check (VirtualDesktop.resolveGroupingDesktop (desktop None) (desktop None) (desktop(Some desktopA)) unexpectedDesktop=Some desktopA)
          "An unregistered grouped window lost its previously confirmed desktop after a desktop switch"
    check (VirtualDesktop.resolveGroupingDesktop (desktop None) (desktop None) (desktop None) (desktop(Some desktopA))=Some desktopA)
          "A visible unregistered application window could not resolve its desktop"
    check ((VirtualDesktop.resolveGroupingDesktop (desktop None) (desktop None) (desktop None) (desktop None)).IsNone)
          "An unconfirmed desktop became a wildcard grouping target"
    check (VirtualDesktop.resolveMergeDesktop (desktop None) (desktop None) (desktop(Some desktopA))=Some desktopA)
          "An unregistered visible window could not join a rule group on its confirmed desktop"
    check (VirtualDesktop.resolveMergeDesktop (desktop(Some desktopB)) unexpectedDesktop unexpectedDesktop=Some desktopB)
          "Merging replaced a confirmed background desktop with the visible desktop"
    check ((VirtualDesktop.resolveMergeDesktop (desktop None) (desktop None) (desktop None)).IsNone)
          "Merging treated an unknown desktop as the current one"
    let appRule target kind title =
        { id=Guid.NewGuid().ToString("N");enabled=true;processPath = @"C:\Editor.exe";title=title;alternatives=[];matchType=kind;field=AppOnly
          groupId=target;groupName=target }
    let broad = appRule "General" -1 ""
    let legacy = appRule "Project A" 3 "Project A"
    let browser = {broad with id="browser";processPath = @"C:\Browser.exe"}
    let window path title = { path=path; title=title; tabTitle=title; className=""; commandLine=(fun () -> "") }
    check (AppGroupingRules.resolve [broad] (window @"c:\EDITOR.exe" "Any title")=GroupingTarget "General") "Application grouping compared titles or path case"
    check (AppGroupingRules.resolve [{broad with enabled=false}] (window broad.processPath "")=NoGroupingRule) "Disabled application rule was applied"
    check (AppGroupingRules.resolve [broad] (window browser.processPath "")=NoGroupingRule) "Application rule matched another executable"
    check (AppGroupingRules.hasEnabled [broad] @"c:\editor.exe") "Custom grouping did not claim its app case-insensitively"
    check (AppGroupingRules.resolve [broad] (window @"D:\Updated\EDITOR.exe" "")=GroupingTarget "General") "A custom grouping rule did not apply across installation directories"
    let rootRules = JObject(JProperty("appGroupingRules",AppGroupingRules.write [broad;browser]))
    check (AppGroupingRules.read rootRules=[broad;browser]) "Application grouping lost its paths or destination"
    let aliases = JObject(JProperty("appGroupingRules",AppGroupingRules.write [broad;{broad with id="alias";processPath= @"D:\Other\EDITOR.exe"}]))
    check (AppGroupingRules.read aliases=[broad]) "Imported aliases created multiple grouping destinations for one executable"
    // A file from before conditions names no field: its title rules are for the app's every window.
    let legacyJson = JObject(JProperty("id",legacy.id),JProperty("enabled",true),JProperty("processPath",legacy.processPath),JProperty("title",legacy.title),
                             JProperty("matchType",legacy.matchType),JProperty("groupId",legacy.groupId),JProperty("groupName",legacy.groupName))
    let migrated = JObject(JProperty("appGroupingRules",JArray(legacyJson,(AppGroupingRules.write [broad]).[0].DeepClone())))
    for item in migrated.["appGroupingRules"] :?> JArray do (item :?> JObject).Remove("field") |> ignore
    check (AppGroupingRules.read migrated=[{legacy with title="";matchType= -1}]) "Legacy title rules did not become one application mapping"
    // Rules for some of an app's windows: by title, window class or command line, before the app's own rule.
    let titled = {appRule "Project A" 3 "project a" with id="titled";field=WindowTitle}
    let multiple = {titled with alternatives=["Settings";"Calculator"]}
    let restored = AppGroupingRules.read (JObject(JProperty("appGroupingRules",AppGroupingRules.write [multiple])))
    check (restored=[multiple]) "Alternative titles did not round-trip as one rule"
    for value in ["project A";"Settings";"calculator"] do
        check (AppGroupingRules.resolve restored (window titled.processPath value)=GroupingTarget titled.groupId) "A saved alternative did not match"
    check (AppGroupingRules.resolve restored (window titled.processPath "Other")=NoGroupingRule) "Unrelated title matched an alternative"
    let classed = {appRule "Consoles" 0 "ConsoleWindowClass" with id="classed";field=WindowClass}
    let launched = {appRule "Anki" 3 "anki" with id="launched";field=CommandLine}
    let seen title cls (cmd:unit -> string) = { path= @"C:\Editor.exe"; title=title; tabTitle=title; className=cls; commandLine=cmd }
    let none () = ""
    check (AppGroupingRules.resolve [broad;titled] (seen "Project A - notes" "" none)=GroupingTarget "Project A") "A title condition did not take its window, or compared case"
    check (AppGroupingRules.resolve [broad;titled] (seen "Other" "" none)=GroupingTarget "General") "A window outside the title condition did not fall back to the app's rule"
    check (AppGroupingRules.resolve [titled] (seen "Other" "" none)=NoGroupingRule) "A window outside the only condition was still grouped by it"
    check (AppGroupingRules.resolve [classed] (seen "" "consolewindowclass" none)=GroupingTarget "Consoles") "A window class condition did not match"
    let renamed = {seen "Original" "" none with tabTitle="game"}
    let tabRule = {titled with field=RuleField.TabTitle;title="game"}
    check (AppGroupingRules.resolve [tabRule] renamed=GroupingTarget "Project A") "A renamed tab did not match its tab title"
    check (AppGroupingRules.resolve [{tabRule with field=WindowTitle}] renamed=NoGroupingRule) "A window title rule matched a tab rename"
    check (RuleField.parse (RuleField.serialize RuleField.TabTitle)=Some RuleField.TabTitle) "Tab title field did not round trip"
    let mutable asked = 0
    let counted () = asked <- asked+1; @"C:\Python\pythonw.exe -m anki"
    check (AppGroupingRules.resolve [broad;titled] (seen "x" "" counted)=GroupingTarget "General" && asked=0) "A rule without a command-line condition read the command line"
    check (AppGroupingRules.resolve [launched] (seen "x" "" counted)=GroupingTarget "Anki" && asked=1) "A command-line condition did not read the command line"
    check (AppGroupingRules.resolve [{launched with matchType=4;title="("}] (seen "x" "" (fun () -> "x"))=NoGroupingRule) "A pattern that cannot be compiled matched or raised"
    // A command-line rule sees only the arguments: the program is the app already, and its
    // quoted path would be in the way of an exact match or a starts-with.
    check (CommandLineText.arguments "\"C:\\Program Files\\App\\app.exe\" /SESSION:abc --x"="/SESSION:abc --x"
           && CommandLineText.arguments @"C:\Python\pythonw.exe -m anki"="-m anki"
           && CommandLineText.arguments "  \"C:\\a b\\x.exe\"  "="" && CommandLineText.arguments "x.exe"="" && CommandLineText.arguments null=""
           && CommandLineText.arguments "\"C:\\no close"="")
          "A command line's arguments were not taken past its program"
    check (AppGroupingRules.resolve [{launched with matchType=0;title="-m anki"}] (seen "x" "" (fun () -> "\"C:\\Python\\pythonw.exe\" -m anki"))=GroupingTarget "Anki")
          "An exact command-line condition did not match the arguments alone"
    check (not (AppGroupingRules.hasEnabled [titled] @"c:\editor.exe") && AppGroupingRules.hasEnabled [titled;broad] @"c:\editor.exe") "A rule for some windows claimed the whole app"
    check ((AppGroupingRules.problem {titled with title=" "}).IsSome && (AppGroupingRules.problem {titled with matchType=4;title="("}).IsSome
           && (AppGroupingRules.problem titled).IsNone && (AppGroupingRules.problem broad).IsNone) "A condition's problems were not reported"
    let second = {titled with id="second";title="project b"}
    let conditioned = JObject(JProperty("appGroupingRules",AppGroupingRules.write [broad;titled;second]))
    check (AppGroupingRules.read conditioned=[broad;titled;second]) "Rules for some of an app's windows were lost or merged on reading"
    // A group's colour is kept with it; a group with none writes none, a group known only from
    // its rules has none, and a file from before group colours reads none.
    let colored = [{id="g1";name="Group 1";color="palette:3"};{id="g2";name="Group 2";color="#1A2B3C"};{id="g3";name="Group 3";color=""}]
    let targetsRoot = JObject(JProperty("appGroupingTargets",AppGroupingRules.writeTargets colored),
                              JProperty("appGroupingRules",AppGroupingRules.write [{broad with groupId="g4";groupName="Group 4"}]))
    check (AppGroupingRules.readTargets targetsRoot=colored @ [{id="g4";name="Group 4";color=""}]) "A group's colour was not kept, or a rule's group got one"
    check (isNull ((AppGroupingRules.writeTargets colored).[2].["color"])) "A group with no colour wrote one"
    for item in targetsRoot.["appGroupingTargets"] :?> JArray do (item :?> JObject).Remove("color") |> ignore
    check (AppGroupingRules.readTargets targetsRoot |> List.forall(fun group -> group.color="")) "A file from before group colours read a colour"
    let malformedRules = rootRules.DeepClone() :?> JObject
    (malformedRules.["appGroupingRules"] :?> JArray).Add(JObject(JProperty("processPath","broken")))
    let invalidPath = (AppGroupingRules.write [broad]).[0].DeepClone()
    invalidPath.["processPath"] <- JValue("broken\u0000.exe")
    (malformedRules.["appGroupingRules"] :?> JArray).Add(invalidPath)
    check (AppGroupingRules.read malformedRules=[broad;browser]) "Malformed import erased valid application mappings"
    check (AppGroupingRules.read (SettingsCatalog.resetRoot rootRules false false)=[broad;browser]) "Reset discarded application grouping without clearing app rules"
    check (AppGroupingRules.read (SettingsCatalog.resetRoot rootRules true false)=[]) "Clearing app rules retained application grouping"
    let desktopA,desktopB = Guid.NewGuid(),Guid.NewGuid()
    let desktopOf hwnd = if hwnd=1 then Some desktopA elif hwnd=2 then Some desktopB else None
    let groupRules = ["A",[1];"A",[2];"B",[1]]
    let pick hwnd = AppGroupingRules.pick snd (fst >> Some) desktopOf groupRules "A" hwnd
    check (pick 1=Some("A",[1]) && pick 2=Some("A",[2])) "Named grouping crossed virtual desktops"
    check (pick 3=None) "An unresolved named-rule window joined another desktop's group"
    check (AppGroupingRules.pick snd (fst >> Some) (fun _ -> None) ["A",[1]] "A" 2=None)
          "Unresolved named-rule windows were assumed to share a desktop"
    let mutable resolvedDesktop = None
    let pendingDesktop hwnd = if hwnd=1 then Some desktopA else resolvedDesktop
    let pendingPick() = AppGroupingRules.pick snd (fst >> Some) pendingDesktop ["A",[1]] "A" 2
    check ((pendingPick()).IsNone) "A pending query could pull a new window onto the first desktop"
    resolvedDesktop <- Some desktopB
    check ((pendingPick()).IsNone) "Completing a query for a different desktop allowed adoption"
    resolvedDesktop <- Some desktopA
    check (pendingPick()=Some("A",[1])) "A confirmed same-desktop window could not join its target"
    // A system theme change deadlocked when SystemEvents ran on the main thread while a tab
    // group thread waited on it for the appearance.
    ThemeService.moveSystemEventsOffMainThread()
    let mutable eventsThread = null
    use delivered = new ManualResetEventSlim(false)
    Microsoft.Win32.SystemEvents.InvokeOnEventsThread(Action(fun () -> eventsThread <- Thread.CurrentThread.Name; delivered.Set()))
    check (delivered.Wait(5000) && eventsThread=".NET SystemEvents") "SystemEvents does not have a thread of its own"
    ThemeService.publishPreferences {
        geometry=Theme.defaultGeometry; legacyPalette=Theme.lightPalette; lightPalette=Theme.lightPalette; darkPalette=Theme.darkPalette
        lightCustomPalette=Theme.lightPalette; darkCustomPalette=Theme.darkPalette; mode=ThemeMode.parse "dark"; useCustomColors=false
        lightPreset=""; darkPreset=""; presetEdits=Map.empty }
    let mutable dark = false
    let reader = Thread(fun () -> dark <- ThemeService.currentIsDark())
    reader.Start()
    check (reader.Join(5000) && dark) "Reading the appearance off the settings thread went through Services.settings"

    let events = ResizeArray<int>()
    let errors = ResizeArray<exn>()
    let scope = new LifetimeScope(errors.Add)
    for value in 1..3 do
        scope.Own({new IDisposable with member _.Dispose() = events.Add(value); if value=2 then failwith "cleanup"}) |> ignore
    (scope :> IDisposable).Dispose()
    (scope :> IDisposable).Dispose()
    check (Seq.toList events=[3;2;1] && errors.Count=1) "Cleanup did not complete once in reverse order"
    keyboardRecovery()
    nativeKeyboardRecovery()
    let keyboardHook = OS().registerKeyboardLLHook(fun _ -> None)
    keyboardHook.Dispose()
    keyboardHook.Dispose()
    let helperWindow = OS().createWindow (fun message -> message.def()) 0 0
    (helperWindow :?> IDisposable).Dispose()
    (helperWindow :?> IDisposable).Dispose()
    let name = "WindowTabs-Test-"+Guid.NewGuid().ToString("N")
    use instance = new SingleInstance(name)
    check (instance.TryAcquire()) "First singleton lock failed"
    let mutable duplicate = true
    let thread = Thread(ThreadStart(fun () -> use other = new SingleInstance(name) in duplicate <- other.TryAcquire()))
    thread.Start()
    thread.Join()
    check (not duplicate) "Duplicate process lock accepted"
    // Sign-in follows the copy started last: an entry naming an older copy, or none, is replaced.
    let exe = @"C:\Apps\WindowTabs\WindowTabs.exe"
    check (not(Program.RunAtStartup.isStale (Program.RunAtStartup.command exe) exe)) "The current copy's sign-in entry was taken as stale"
    check (not(Program.RunAtStartup.isStale (Program.RunAtStartup.command (exe.ToLowerInvariant())) exe)) "A sign-in entry differing only in case was taken as stale"
    check (Program.RunAtStartup.isStale (Program.RunAtStartup.command @"C:\Old\WindowTabs.exe") exe && Program.RunAtStartup.isStale null exe)
          "A sign-in entry for another copy, or none, was kept"

    let registered = Collections.Generic.HashSet<int>()
    let operations = ResizeArray<string>()
    let mutable allow = true
    let mutable invoked = 0
    do
        let mutable busy = true
        let mutable id = 0
        let mutable tries = 0
        let mutable actions = 0
        let active = Collections.Generic.HashSet<int>()
        let install (next,_,_) =
            tries <- tries+1
            id <- next
            not busy && active.Add next
        use saved = new HotKeyBindings(install,fun key -> active.Remove key |> ignore)
        let fire() = actions <- actions+1
        check (not (saved.Restore "saved" (2,80) fire)) "Startup conflict reported success"
        let original = id
        check (not (saved.Register "rejected" (2,65) fire)) "Rejected shortcut was accepted"
        saved.Invoke original
        check (actions=0) "An unregistered startup shortcut ran"
        busy <- false
        saved.Hold(fun _ -> true) |> ignore
        saved.Invoke original
        check (actions=1 && tries=3 && active.Count=1) "Retry lost a saved shortcut or revived a rejected edit"
        saved.Hold(fun _ -> false) |> ignore
        saved.Invoke original
        check (actions=1 && active.Count=0) "An old WM_HOTKEY ran in an app keeping its keys"
        saved.Hold(fun _ -> true) |> ignore
        saved.Suspend()
        busy <- true
        saved.Resume()
        saved.Invoke original
        check (actions=1 && active.Count=0) "A shortcut lost during recording ran"
        busy <- false
        saved.Hold(fun _ -> true) |> ignore
        saved.Invoke original
        check (actions=2 && active.Count=1) "A foreground change did not recover a key after recording"
        let before = tries
        saved.Hold(fun _ -> true) |> ignore
        check (tries=before) "A healthy shortcut was registered again"
    use keys = new HotKeyBindings((fun (id,_,_) -> operations.Add("register"); allow && registered.Add(id)),
                                  (fun id -> operations.Add("release"); registered.Remove(id) |> ignore))
    check (keys.Register "action" (2,65) (fun () -> invoked <- invoked+1)) "Initial hotkey failed"
    let original = Seq.head registered
    allow <- false
    check (not(keys.Register "action" (2,66) ignore)) "Conflicting hotkey accepted"
    keys.Invoke original
    check (invoked=1 && registered.Contains(original)) "Failed replacement lost working hotkey"
    allow <- true
    operations.Clear()
    check (keys.Register "action" (2,66) ignore) "Replacement failed"
    check (Seq.toList operations=["register";"release"] && registered.Count=1) "Hotkey replacement was not transactional"
    keys.Register "action" (0,0) ignore |> ignore
    check (registered.Count=0) "Disabling hotkey leaked registration"
    // While a shortcut is recorded, every key is let go so the box can have it, and taken back after.
    invoked <- 0
    check (keys.Register "palette" (2,80) (fun () -> invoked <- invoked+1)) "Hotkey for recording test failed"
    let paletteId = Seq.head registered
    keys.Suspend()
    check (registered.Count=0) "Recording a shortcut kept the app's keys from the box"
    keys.Invoke paletteId
    check (invoked=0) "A key ran its command while a shortcut was recorded"
    keys.Resume()
    check (registered.Contains paletteId) "The keys were not taken back after recording"
    keys.Invoke paletteId
    check (invoked=1) "A key taken back did not run its command"
    // A shortcut set while the keys are let go, as in a full-screen game, waits to be taken with the rest.
    keys.Suspend()
    check (keys.Register "split" (2,81) ignore && registered.Count=0) "A shortcut set while the keys were let go took its key at once"
    keys.Resume()
    check (registered.Count=2) (sprintf "A shortcut set while the keys were let go was not taken with the rest: %d" registered.Count)
    // A key a full-screen game took while it was let go is tried again once the game lets it go.
    keys.Suspend()
    allow <- false
    keys.Resume()
    check (registered.Count=0) "Keys another program held were taken back"
    keys.Retry()
    check (registered.Count=0) "A retry took keys another program still held"
    check (not(keys.Register "palette" (2,80) ignore)) "A key another program held was said to be set"
    allow <- true
    keys.Retry()
    check (registered.Count=2) (sprintf "Keys another program let go were not taken back: %d" registered.Count)
    operations.Clear()
    keys.Retry()
    check (operations.Count=0) "A retry asked again for keys already held"
    // A tab command's key is held only while a window with tabs is in front: let go as the window
    // in front changes and taken back after, while a key held everywhere stays.
    check (keys.Hold(fun name -> name<>"split")) "Letting a key go for the window in front was not reported as a change"
    check (registered.Count=1 && registered.Contains paletteId) "A key let go for the window in front was kept, or one held everywhere let go with it"
    check (keys.Register "split" (2,81) ignore && registered.Count=1) "A key set again while let go was taken"
    check (keys.Hold(fun _ -> true)) "Taking a key back was not reported as a change"
    check (registered.Count=2) "A key let go was not taken back as a window with tabs came to the front"
    // Set while let go, the key is still tried, so one another program holds is refused.
    check (keys.Hold(fun name -> name<>"split")) "Letting a key go again was not reported as a change"
    operations.Clear()
    check (keys.Register "split" (2,82) ignore && registered.Count=1 && Seq.toList operations=["register";"release"]) "A key set while let go was not tried for being free"
    allow <- false
    check (not (keys.Register "split" (2,83) ignore)) "A key another program holds was said to be set while let go"
    allow <- true
    // Recorded over and taken back, the keys stay let go where the window in front has them.
    keys.Suspend()
    keys.Resume()
    check (registered.Count=1 && registered.Contains paletteId) "Taking the keys back after recording took one the window in front has"
    check (keys.Hold(fun _ -> true)) "Taking back a key let go through a recording was not reported as a change"
    check (registered.Count=2) "A key let go through a recording was not taken back after"
    keys.Register "split" (0,0) ignore |> ignore
    check (registered.Count=1) "Disabling a key held again leaked its registration"
    // A box's recording tells the program, once for the first and once for the last.
    let seen = ResizeArray<bool>()
    use watching = ShortcutRecording.Changed.Subscribe(seen.Add)
    ShortcutRecording.start()
    ShortcutRecording.start()
    ShortcutRecording.stop()
    check (ShortcutRecording.isActive() && List.ofSeq seen=[true]) "A second recording box let the keys back too soon"
    ShortcutRecording.stop()
    ShortcutRecording.stop()
    check (not (ShortcutRecording.isActive()) && List.ofSeq seen=[true;false]) "The keys did not come back once recording ended"

    // Settings files written by older versions (with Json.NET) read and write back unchanged.
    let seen = DateTime(2026,10,16,8,30,0,DateTimeKind.Utc)
    let written = JObject(JProperty("text","quote\" slash\\ tab\t nul\u0000 line\u2028 \u00e9"),JProperty("count",3),
                          JProperty("ratio",12.0),JProperty("big",9007199254740993L),JProperty("on",true),JProperty("none",null),
                          JProperty("list",JArray([1;2])),JProperty("empty",JObject()),JProperty("seen",seen))
    let expected =
        String.Join("\r\n",["{";"  \"text\": \"quote\\\" slash\\\\ tab\\t nul\\u0000 line\\u2028 \u00e9\",";"  \"count\": 3,";"  \"ratio\": 12.0,"
                            "  \"big\": 9007199254740993,";"  \"on\": true,";"  \"none\": null,";"  \"list\": [";"    1,";"    2";"  ],"
                            "  \"empty\": {},";"  \"seen\": \"2026-10-16T08:30:00Z\"";"}"])
    check (written.ToString()=expected) "Settings JSON is no longer written as older versions wrote it"
    let reread = JObject.Parse(expected)
    check (reread.ToString()=expected) "Settings JSON did not read and write back unchanged"
    check ((written.["count"] :?> JValue).Value :? int && (reread.["count"] :?> JValue).Value :? int64) "JSON integers changed type"
    check (reread.Value<DateTime>("seen")=seen && reread.Value<DateTime>("seen").Kind=DateTimeKind.Utc) "A saved time did not read back as UTC"
    // Hand-edited files that Json.NET accepted still load: comments, quotes, bare names, trailing
    // commas, octal and hex, repeated names and the NUL padding a crash can leave.
    let edited = JObject.Parse("// note\n{'a':1, b:[1,2,], /* c */ \"c\":010, \"d\":0x1F, \"c\":2,}\u0000\u0000")
    check (edited.ToString(Formatting.None)="""{"a":1,"b":[1,2],"c":2,"d":31}""") "A hand-edited settings file no longer loads as before"
    let nested depth = String.replicate depth "{\"a\":" + "1" + String.replicate depth "}"
    check ((JObject.Parse(nested 64)).Count=1) "Deep settings JSON was rejected"
    for broken in ["";"{";"{\"a\":}";"{\"a\":1}x";"[1]";"{\"a\":\"\\q\"}";nested 65] do
        check (try JObject.Parse(broken) |> ignore; false with _ -> true) ("Malformed settings JSON was accepted: "+broken)
    // A token already in a tree is copied when added to another, so later edits stay apart.
    let shared = JObject(JProperty("inner",JObject(JProperty("x",1))))
    let other = JObject()
    other.["copy"] <- shared.["inner"]
    (other.["copy"] :?> JObject).["x"] <- JValue(2)
    check (shared.ToString(Formatting.None)="""{"inner":{"x":1}}""") "A JSON token added to a second tree was shared, not copied"

    // Group templates must neither read nor overwrite workspace/session snapshots.
    let recipeRoot = JObject.Parse("""{"workspaces":[{"name":"unchanged"}],"session":{"name":"session"}}""")
    let workspaceBefore = recipeRoot.["workspaces"].ToString()
    let sessionBefore = recipeRoot.["session"].ToString()
    let image = System.Reflection.Assembly.GetExecutingAssembly().Location
    let item = {WindowLaunch.item image with arguments="--example \"two words\"";directory=Path.GetTempPath()}
    let recipe = {id="template-one";name="Project A";items=[item;{item with arguments="second";appId="Example_1234567890123!Editor"}]}
    GroupTemplates.write recipeRoot [recipe]
    check (GroupTemplates.read recipeRoot=[recipe]) "Template round-trip lost order, targets or arguments"
    check (GroupTemplates.read (SettingsCatalog.resetRoot recipeRoot false false)=[recipe]) "Default reset discarded group templates"
    check (GroupTemplates.read (SettingsCatalog.resetRoot recipeRoot false true)=[]) "Clearing the Workspaces page kept group templates"
    check (recipeRoot.["workspaces"].ToString()=workspaceBefore && recipeRoot.["session"].ToString()=sessionBefore) "Saving templates changed a workspace or session"
    check (GroupTemplates.read (JObject())=[]) "Legacy settings invented templates"
    check (GroupTemplates.read (JObject.Parse("""{"groupTemplates":null}"""))=[]) "Null groupTemplates was not treated as empty"
    check (try GroupTemplates.read (JObject.Parse("""{"groupTemplates":{"version":1,"items":[7]}}""")) |> ignore; false with :? InvalidOperationException -> true)
          "Malformed template entry did not raise InvalidOperationException"
    check (try GroupTemplates.read (JObject.Parse("""{"groupTemplates":123}""")) |> ignore; false with :? InvalidOperationException -> true)
          "Non-object groupTemplates did not raise InvalidOperationException"
    check (GroupTemplates.valid [] recipe) "An existing launch target was rejected"
    let locations =
        ["::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"
         "::{645FF040-5081-101B-9F08-00AA002F954E}";"::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}"
         "::{E88865EA-0E1C-4E20-9AA6-EDCD0212C87C}"]
        |> List.map(fun id -> Shell.locationTarget (id.ToLowerInvariant()) |> Option.get)
    let special = {recipe with items=List.map WindowLaunch.item locations}
    let specialRoot = JObject()
    GroupTemplates.write specialRoot [special]
    check (GroupTemplates.valid [] special && GroupTemplates.read specialRoot=[special]) "Lost a virtual Explorer location"
    for target in locations do
        let info = WindowLaunch.startInfo (WindowLaunch.item target)
        check (Path.GetFileName(info.FileName)="explorer.exe" && info.Arguments="/n,\""+target+"\"" && info.WorkingDirectory="")
            "Virtual location was used as a working directory or executable"
        for actual in locations do
            check (WindowLaunch.matches false None 1 (Some target) (Some actual) = (target=actual))
                "Explorer matched a different virtual location"
    check (not (Shell.isLocation "shell:AppsFolder") && Shell.locationTarget "::{unknown}"=None)
        "An unsupported virtual location was accepted"
    check (GroupTemplates.valid [] {recipe with items=[WindowLaunch.item @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"]})
          "A shell:AppsFolder target was rejected"
    check (not(GroupTemplates.valid [recipe] {recipe with id="other";name="project a"})) "Duplicate template names were accepted"
    check (not(GroupTemplates.valid [] {recipe with items=[]})) "An empty template was accepted"
    check (not(GroupTemplates.valid [] {recipe with items=[{item with target="missing-template-target.exe"}]})) "A missing launch target was accepted"
    check (GroupTemplates.valid [] {recipe with items=[WindowLaunch.item @"\\offline\share\project"]})
          "An unavailable network path was treated as a missing local target"
    check (isNull (PackagedApp.Resolve(null,""))) "Null target threw in PackagedApp.Resolve"
    check (isNull (PackagedApp.Resolve(@"C:\Apps\WindowsTerminal.exe",""))) "A loose executable was redirected by name"
    // Hosts without Terminal still exercise legacy settings and ordinary executables.
    let family = "Microsoft.WindowsTerminal_8wekyb3d8bbwe"
    let alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WindowsApps",family,"wt.exe")
    if File.Exists alias then
        let legacy = @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.0.0.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe"
        let app = PackagedApp.Resolve(legacy,"")
        check (not (isNull app) && app.Id=family+"!App" && app.Alias=alias && File.Exists app.Executable)
            "An old package path did not resolve to its registered launch alias and current window image"
        let captured = GroupTemplates.capture app.Executable IntPtr.Zero
        check (captured.appId=app.Id && captured.target=app.Executable && (PackagedApp.Resolve("",captured.appId)).Alias=alias)
            "Package capture lost the stable app ID or the actual image path"
        let info = WindowLaunch.aliasInfo app {captured with arguments=item.arguments;directory=item.directory}
        check (info.FileName=alias && info.WorkingDirectory=item.directory && info.Arguments=item.arguments)
            "Alias launch lost its arguments or working directory"
        check (isNull (PackagedApp.Resolve(Path.Combine(Path.GetDirectoryName legacy,"Other.exe"),"")))
            "A package helper executable launched an unrelated app"
    let start = WindowLaunch.startInfo item
    check (start.FileName=item.target && start.Arguments=item.arguments && start.WorkingDirectory=item.directory) "Launch recipe ignored explicit parameters"
    let roots : Shell.ShellFolder list =
        [{title="Downloads";path = @"D:\Incoming"};{title="Videos";path = @"E:\Videos"}
         {title="Desktop";path = @"D:\OneDrive\Desktop"}]
    check (Shell.resolveBreadcrumb roots ["Desktop"]=Some @"D:\OneDrive\Desktop") "Lost a redirected Desktop"
    let paths = List.map (Shell.resolveBreadcrumb roots) [["Downloads"];["Videos"];["Downloads";"preview"]]
    check (paths = [Some @"D:\Incoming";Some @"E:\Videos";Some @"D:\Incoming\preview"])
        "Explorer breadcrumbs lost the distinct redirected template folders"
    check (Shell.resolveBreadcrumb roots ["More";"This PC";"Local Disk (C:)";"Temp";"preview"]=Some @"C:\Temp\preview")
        "Explorer lost a drive-based address when Shell.Windows missed its window"
    check (Shell.resolveBreadcrumb roots ["Other";"Videos"]=None &&
           Shell.resolveBreadcrumb roots ["Videos";".."]=None &&
           Shell.resolveBreadcrumb (roots.Head::roots) ["Downloads"]=None)
        "An ambiguous or incomplete address was taken as a known folder"
    let folderStart = WindowLaunch.startInfo {item with target=Path.GetTempPath()}
    check (Path.GetFileName(folderStart.FileName)="explorer.exe" && folderStart.Arguments.Contains(Path.GetTempPath())) "Folder recipe did not open its saved folder"
    let driveStart = WindowLaunch.startInfo {item with target="C:\\"}
    check (driveStart.Arguments="/n,\"C:\\\\\"") (sprintf "Root drive folder arguments were improperly quoted: %s" driveStart.Arguments)
    ignore (WindowLaunch.startInfo (WindowLaunch.item @"shell:AppsFolder\Example!App"))
    let firefoxApp =
        let instance = Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof<PackagedApp>) :?> PackagedApp
        typeof<PackagedApp>.GetProperty("Alias").SetValue(instance,@"C:\Aliases\firefox.exe")
        instance
    let firefoxItem = WindowLaunch.item @"C:\Program Files\Mozilla Firefox\firefox.exe"
    check ((WindowLaunch.aliasInfo firefoxApp firefoxItem).Arguments="-new-window about:blank")
          "Packaged Firefox alias did not forward default new-window arguments"
    check ((WindowLaunch.aliasInfo firefoxApp {firefoxItem with arguments="-P dev"}).Arguments="-P dev")
          "Explicit arguments were overridden for packaged Firefox alias"
    check (not(WindowLaunch.matches true (Some 10) 10 None None)) "A pre-existing window could be claimed"
    check (WindowLaunch.matchesHosted true true true (Some 10) 10 &&
           WindowLaunch.matchesHosted false false false (Some 10) 10)
          "A new hosted window or a newly populated empty frame was missed"
    check (not (WindowLaunch.matchesHosted true false true (Some 10) 10 ||
                WindowLaunch.matchesHosted true true false (Some 10) 10 ||
                WindowLaunch.matchesHosted true true true (Some 10) 11 ||
                WindowLaunch.matchesHosted true true true None 0))
          "A populated frame, old process or unrelated hosted window was claimed"
    check (not(WindowLaunch.matches false (Some 10) 11 None None)) "An unrelated process could be claimed"
    check (not(WindowLaunch.matches false None 11 None None)) "An unknown launch claimed a window"
    check (WindowLaunch.matches false (Some 10) 10 None None) "A newly launched process was not matched"
    check (WindowLaunch.matches false None 11 (Some @"C:\Project") (Some @"c:\project\")) "An exact Explorer folder did not match"
    check (WindowLaunch.matches false None 11 (Some "C:/Project/") (Some @"C:\Project") &&
           WindowLaunch.matches false None 11 (Some @"C:\") (Some "c:/"))
          "Folder canonicalization failed on forward slashes or drive roots"
    check (not(WindowLaunch.matches false (Some 10) 10 (Some @"C:\Project") (Some @"C:\Other"))) "Explorer matched by process instead of folder"
    let browser = WindowLaunch.handoffTarget (fun _ -> null) @"C:\Apps\brave.exe"
    let handoff old seconds app = WindowLaunch.matchesHandoff WindowLaunch.handoffPeriod old false (TimeSpan.FromSeconds seconds) browser app ""
    check (handoff false 1.0 @"c:\apps\Brave.exe") "A resident application's new window was not matched"
    check (not(handoff true 1.0 @"C:\Apps\brave.exe")) "Handoff stole a pre-existing window"
    check (not(handoff false 1.0 @"C:\Other\brave.exe")) "Handoff matched only an executable name"
    check (not(handoff false 4.0 @"C:\Apps\brave.exe")) "Handoff took a later manual window"
    let short = TimeSpan.FromMilliseconds 500.
    let within = WindowLaunch.matchesHandoff short false false
    check (within short browser @"C:\Apps\brave.exe" "" &&
           not (within (short + TimeSpan.FromTicks 1L) browser @"C:\Apps\brave.exe" ""))
          "Handoff did not respect the configured deadline"
    let residentApp = WindowLaunch.handoffTarget (fun _ -> null) @"C:\Apps\CustomEditor.EXE"
    let resident old seconds app = WindowLaunch.matchesHandoff WindowLaunch.handoffPeriod old true (TimeSpan.FromSeconds seconds) residentApp app ""
    check (resident false 1.0 @"c:\apps\customeditor.exe") "A live launcher prevented matching a resident application's window"
    check (not(resident true 1.0 @"C:\Apps\CustomEditor.exe") && not(resident false 1.0 @"C:\Other\CustomEditor.exe") &&
           not(resident false 4.0 @"C:\Apps\CustomEditor.exe")) "A resident app matched an old, unrelated or late window"
    let document = WindowLaunch.handoffTarget (fun _ -> @"C:\Apps\editor.exe") @"C:\My Notes.txt"
    let mutable started = Some(DateTime(2026,1,1))
    let residents = WindowLaunch.Residents(fun _ -> started)
    let editor = @"c:\apps\customeditor.exe"
    residents.Remember(residentApp,10,editor)
    check (residents.HasApp residentApp && residents.Matches(residentApp,10,lazy editor))
        "The chooser's process could not supply a later window"
    check (not (residents.Matches(residentApp,11,lazy editor)) &&
           not (residents.Matches(residentApp,10,lazy @"C:\Other\CustomEditor.exe")) &&
           not (residents.Matches(Some(editor,Some "Notes.txt"),10,lazy editor)))
        "A different process, executable or document inherited chooser matching"
    started <- Some(DateTime(2026,1,2))
    check (not (residents.Matches(residentApp,10,lazy editor))) "A reused process ID matched a previous launch"
    started <- None
    check (not (residents.Matches(residentApp,10,lazy editor))) "An unverified process matched a previous launch"
    let accepts = WindowLaunch.matchesHandoff WindowLaunch.handoffPeriod false false TimeSpan.Zero document
    check (accepts @"C:\Apps\editor.exe" "My Notes.txt - Editor" &&
           accepts @"C:\Apps\editor.exe" "My Notes - Word" &&
           accepts @"C:\Apps\editor.exe" "*My Notes - Notepad" &&
           not(accepts @"C:\Apps\editor.exe" "Other.txt - Editor") &&
           not(accepts @"C:\Apps\editor.exe" "Other - Word") &&
           not(accepts @"C:\Apps\editor.exe" "Old My Notes.txt - Editor") &&
           not(accepts @"C:\Apps\editor.exe" "Old My Notes - Word") &&
           not(accepts @"C:\Other.exe" "My Notes.txt")) "File handoff ignored the associated executable or document title"
    check (WindowLaunch.handoffTarget (fun _ -> null) (Path.Combine(Path.GetTempPath(),"missing-shortcut.lnk"))=None)
          "Missing .lnk shortcut produced a handoff target"
    let commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
    if Directory.Exists commonPrograms then
        let rec findShortcut dir =
            let files = try Directory.GetFiles(dir,"*.lnk") with _ -> [||]
            let found = files |> Array.tryPick(fun lnk ->
                let target = ShellApi.ResolveShortcut lnk
                if not (String.IsNullOrEmpty target) && target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) then
                    Some(lnk,target)
                else None)
            match found with
            | Some _ -> found
            | None ->
                let subdirs = try Directory.GetDirectories dir with _ -> [||]
                subdirs |> Array.tryPick findShortcut
        match findShortcut commonPrograms with
        | Some(lnk,target) ->
            check (WindowLaunch.handoffTarget (fun _ -> null) lnk=Some(target,None))
                  "Resolved Start Menu .lnk did not yield its executable handoff target"
        | None -> ()
    for app,arg in ["brave.exe","--new-window";"chrome.exe","--new-window";"msedge.exe","--new-window";"firefox.exe","-new-window about:blank";"explorer.exe","/n"] do
        let launch = WindowLaunch.startInfo {item with target=Path.Combine(Path.GetTempPath(),app);arguments=""}
        check (launch.Arguments=arg) ("Template did not request a new window for "+app)
        check ((WindowLaunch.startInfo {item with target=launch.FileName;arguments="explicit"}).Arguments="explicit") "Default window arguments replaced explicit arguments"
    (recipeRoot.["groupTemplates"] :?> JObject).["version"] <- JValue(99)
    let future = recipeRoot.ToString()
    check (try GroupTemplates.read recipeRoot |> ignore; false
           with :? InvalidOperationException as ex -> ex.Message=tr Strings.GroupTemplates.unreadable)
          "A future template format must explain the problem with templates, not workspaces"
    check (recipeRoot.ToString()=future) "Reading an unsupported template format mutated it"
    for items in ["{}";"[null]";"""[{"items":{}}]""";"""[{"items":[1]}]"""] do
        let broken = JObject.Parse("""{"groupTemplates":{"version":1,"items":""" + items + "}}")
        check (try GroupTemplates.read broken |> ignore; false
               with :? InvalidOperationException as ex -> ex.Message=tr Strings.GroupTemplates.unreadable)
              "A malformed template exposed an internal conversion error"
    for read,expected in [(fun () -> WorkspaceData.number (JObject.Parse("""{"x":"wide"}""")) "x" 0 |> ignore),Strings.Workspaces.expectedNumber
                          (fun () -> WorkspaceData.number (JObject.Parse("""{"x":2147483648}""")) "x" 0 |> ignore),Strings.Workspaces.expectedNumber
                          (fun () -> WorkspaceData.text (JObject.Parse("""{"title":1}""")) "title" "" |> ignore),Strings.Workspaces.expectedText
                          (fun () -> WorkspaceData.placement (JObject.Parse("""{"width":-1,"height":800}""")) |> ignore),Strings.Workspaces.invalidDimensions] do
        check (try read(); false with :? ArgumentException as ex -> ex.Message.Contains(tr expected) && not (ex.Message.Contains "\n"))
              ("Untranslated workspace validation error: "+expected.en)

    let root = JObject.Parse("""{"workspaces":[{"name":"valid","groups":[{"placement":{"x":10,"y":20,"width":800,"height":600,"showCmd":1},"windows":[{"title":"Documents","matchType":0},{"title":"[","matchType":4}]}]},7]}""")
    let before = root.ToString()
    let workspaces,warnings,readOnly = WorkspaceData.read root
    check (workspaces.Length=1 && warnings.Length=2 && not readOnly) "Partial workspace recovery rejected valid entries"
    check (root.ToString()=before) "Workspace validation mutated saved data"
    let unnamed = JObject.Parse("""{"workspaces":[{"groups":[{"placement":{"width":800,"height":600},"windows":[{"title":"Title"}]},7]}]}""")
    try
        for code in ["zh";"ar";"ja";"de"] do
            Localization.setPreference code
            let restored,messages,_ = WorkspaceData.read unnamed
            let ws = Workspace.deserialize restored.Head
            let group = ws.groups.head :?> WorkspaceGroup
            let window = group.windows.head :?> WorkspaceWindow
            check (ws.name=Localization.plain Strings.Workspaces.workspace && group.name=Localization.plain Strings.Workspaces.group &&
                   window.name=Localization.plain Strings.MagicCards.window && messages.Head.Contains(tr Strings.Workspaces.group))
                  (code+" fallback names or warnings use the wrong language or contain display-only formatting")
    finally Localization.setPreference "system"
    let group = workspaces.Head.["groups"].[0] :?> JObject
    let placement = WorkspaceData.placement (group.["placement"] :?> JObject)
    check (placement.rcNormalPosition.x=10 && placement.rcNormalPosition.width=800) "Legacy placement migration lost bounds"
    let restored = WorkspaceData.placement (WorkspaceData.writePlacement placement)
    check (restored=placement) "Placement round trip lost geometry"
    // WorkspaceData.read rewrites numbers as Int32 JValues; the model must still load them.
    let loaded = Workspace.deserialize workspaces.Head
    let window = (group.["windows"].[0] :?> JObject)
    check (loaded.name="valid" && JObject(JProperty("n",JValue(7))).getInt32("n")=Some 7 && window.getInt32("matchType")=Some 0) "Normalized workspace could not be loaded"
    // New snapshots use app identity; older snapshots still match by title.
    let savedWindow title path zorder =
        let window = WorkspaceWindow()
        window.name <- "App"
        window.title <- title
        window.processPath <- path
        window.matchType <- WorkspaceWindowTitleMatchType.ExactMatch
        window.zorder <- zorder
        window
    let hostPath = Path.Combine(Environment.SystemDirectory,"ApplicationFrameHost.exe")
    let hosted id =
        let saved = savedWindow "Same title" hostPath 0
        saved.appId <- id
        WorkspaceWindow.deserialize(saved.serialize())
    let calc,store = hosted "Example_1!Calculator",hosted "Example_1!Store"
    let hostedGroup = WorkspaceGroup(name="apps",placement=placement)
    Workspace(name="hosted").addGroup hostedGroup
    hostedGroup.addWindow calc
    hostedGroup.addWindow store
    let recipe = WorkspaceGroupLaunch.recipe hostedGroup
    check (recipe.items |> List.map(fun item -> item.appId) = ["Example_1!Calculator";"Example_1!Store"])
        "Workspace group launch lost hosted app identities"
    check (WorkspaceRestore.launchTargets [store.appId] [store;calc;calc]=[calc.appId] &&
           WorkspaceRestore.launchTargets [] [calc;store]=[calc.appId;store.appId])
        "One running Windows app prevented launching another app with the same host"
    let frames = List2([IntPtr(31),"Same title",hostPath;IntPtr(32),"Same title",hostPath])
    let byIdentity = WindowResolver(frames,hostedId=(fun hwnd -> if hwnd=IntPtr(31) then store.appId else calc.appId))
    check (byIdentity.resolve(calc,true)=Some(IntPtr(32)) && byIdentity.resolveApp(store)=Some(IntPtr(31)))
        "Shared hosts with identical titles crossed workspace slots"
    let unknown = WindowResolver(frames,hostedId=(fun _ -> null))
    check (unknown.resolve(store,true).IsNone && unknown.resolve(store,false).IsNone && unknown.resolveApp(store).IsNone)
        "A title or host path alone was accepted as a packaged app identity"
    let first = savedWindow "Shared title" @"C:\Apps\Editor.exe" 1
    let second = savedWindow "Shared title" @"C:\Apps\Browser.exe" 0
    let savedGroup = WorkspaceGroup(name="ordered",placement=placement)
    savedGroup.addWindow first
    savedGroup.addWindow second
    let roundTrip = WorkspaceGroup.deserialize(savedGroup.serialize())
    check roundTrip.tabLayout.IsNone "Legacy workspace acquired an unintended tab layout"
    check (roundTrip.taskbarChoice.IsNone && savedGroup.serialize().["combineIconsInTaskbar"]=null)
          "A workspace following the global taskbar setting stored an override"
    for choice in [true;false] do
        savedGroup.taskbarChoice <- Some choice
        check ((WorkspaceGroup.deserialize(savedGroup.serialize())).taskbarChoice=Some choice) "Workspace lost its taskbar override"
    savedGroup.taskbarChoice <- None
    for dock in [TabDockTop;TabDockLeft;TabDockRight] do
        // A row's dragged place goes with the layout; a column has none.
        let layout = {border=Some {visibility=Some true;width=12;radius=34;includeTabs=true;activeOnly=true;color=Theme.parseTabColor "#0033CC";opacity=63};dock=dock;columnWidth=284;inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabRight;insideAlignment=TabLeft;transparentMode=(dock<>TabDockLeft);keepWindowSizes=(dock<>TabDockTop);iconOnly=(dock=TabDockLeft);position=(if dock=TabDockTop then Some 0.25 else None)}
        savedGroup.tabLayout <- Some layout
        let restored = WorkspaceGroup.deserialize(savedGroup.serialize())
        check (restored.tabLayout=Some layout) "Workspace lost tab position, logical width, alignment or the row's dragged place"
    let malformed = JObject(JProperty("visible","false"),JProperty("activeOnly",1),JProperty("includeTabs",JObject()),JProperty("width",6))
    check (BorderSettings.read malformed=Some {GroupBorderStyle.Default with width=6})
          "Invalid border switches should not discard valid settings or throw"
    let invalidLayout = root.DeepClone() :?> JObject
    invalidLayout.["workspaces"].[0].["groups"].[0].["tabLayout"] <- JObject(JProperty("position","invalid"))
    let originalLayout = invalidLayout.ToString()
    let validGroups,layoutWarnings,_ = WorkspaceData.read invalidLayout
    check (validGroups.Length=1 && layoutWarnings.Length=3 && invalidLayout.ToString()=originalLayout)
          "Damaged tab layout discarded windows or changed saved recovery data"
    check ((Workspace.deserialize validGroups.Head).groups.head.cast<WorkspaceGroup>().tabLayout.IsNone)
          "Damaged tab layout did not fall back to current defaults"
    let oversized = WorkspaceData.tabLayout (JObject(JProperty("position","Right"),JProperty("columnWidth",10000)))
    check (oversized.columnWidth=snd SettingsCatalog.columnWidthRange) "Workspace width escaped the supported range"
    check (not oversized.iconOnly) "A workspace saved before icons-only layouts hid its titles"
    check (not oversized.transparentMode && not oversized.keepWindowSizes) "An older workspace unexpectedly hid inactive windows"
    let combined = WorkspaceData.tabLayout (JObject(JProperty("independentWindows",true)))
    check (not combined.transparentMode && combined.keepWindowSizes) "The previous combined mode checked always-hide"
    let linked = WorkspaceData.tabLayout (JObject(JProperty("keepWindowSizes",true),JProperty("transparentMode",true)))
    check (linked=combined) "The previous automatic check became a separate preference"
    for schema in [1;2;3] do
        let compatible = JObject(JProperty("workspaceSchemaVersion",schema),JProperty("workspaces",JArray(savedGroup.serialize() |> fun group -> JObject(JProperty("groups",JArray(group))))))
        let entries,_,blocked = WorkspaceData.read compatible
        check (entries.Length=1 && not blocked) "A supported workspace schema became read-only"
    // A session save that finds the windows as they were, as read back from the file, does not
    // rewrite the settings; one with a title changed does, and so does the first.
    let writtenGroup = savedGroup.serialize()
    let readBack = JObject.Parse(JObject(JProperty("session",writtenGroup)).ToString()).["session"]
    check (WorkspaceModel.sameJson readBack (savedGroup.serialize())) "An unchanged session would rewrite the settings file"
    let retitled = savedGroup.serialize()
    (retitled.["windows"].[0] :?> JObject).["title"] <- JValue("Another title")
    check (not (WorkspaceModel.sameJson readBack retitled) && not (WorkspaceModel.sameJson null writtenGroup))
          "A changed or first session would not be written"
    let resolver = WindowResolver(List2([IntPtr(10),"Shared title",@"c:\apps\browser.EXE";
                                         IntPtr(20),"Shared title",@"c:\apps\editor.EXE"]))
    let restore resolver groups missing =
        (WorkspaceRestore.resolve resolver (List2(groups |> List.mapi(fun i windows -> i,windows))) missing raise).map snd
    let matched = (restore resolver [roundTrip.windows] (fun _ -> failwith "Missing saved app")).head
    check (matched.map snd |> fun handles -> handles.list=[IntPtr(20);IntPtr(10)]) "Restoring sorted tabs by z-order or matched another app"
    check ((WorkspaceRestore.zorder matched).list=[IntPtr(10);IntPtr(20)]) "Restoring tab order lost window z-order"
    // A missing window is named by its app and its whole title, however long.
    check (WorkspaceRestore.describe (first :> Dynamic)=(first.name,first.title)) "A missing window was not named by its app and full title"
    // Only apps that are not running, exist and start by their path are offered, once each.
    let launchable =
        WorkspaceRestore.launchable [@"C:\Apps\Running.exe"] (fun path -> not(path.Contains("Gone")))
            [@"C:\Apps\Editor.exe";@"c:\apps\EDITOR.exe";@"C:\apps\running.EXE";@"C:\Apps\Gone.exe";""
             @"C:\Windows\System32\ApplicationFrameHost.exe"]
    check (launchable=[@"C:\Apps\Editor.exe"]) (sprintf "Wrong apps offered to launch: %A" launchable)
    // Each window left out says why: its app open with no window for it, started without one in
    // time, would not start, a Store app, its file gone, not running, or saved without its app.
    let why = WorkspaceRestore.whyMissing [@"C:\Apps\Running.exe"] (fun path -> not(path.Contains("Gone")))
                  [@"C:\Apps\Slow.exe",None;@"C:\Apps\Denied.exe",Some "Access is denied."]
    let reasons = [@"c:\apps\running.EXE";@"C:\Apps\Slow.exe";@"C:\Apps\Denied.exe";@"C:\Windows\System32\ApplicationFrameHost.exe"
                   @"C:\Apps\Gone.exe";@"C:\Apps\Closed.exe";""] |> List.map why
    check (reasons=[NoWindowLeft;NoWindowAfterStart;StartFailed "Access is denied.";StoreApp;AppGone;NotRunning;UnknownApp])
          (sprintf "Wrong reasons for windows not found: %A" reasons)
    // After starting apps, the result knows which were started and which would not start, and
    // lists every window restored over both tries.
    let leftOut name title path =
        let window = savedWindow title path 0
        window.name <- name
        window
    let slow = leftOut "Slow.exe" "Report" @"C:\Apps\Slow.exe"
    let denied = leftOut "Denied.exe" "" @"C:\Apps\Denied.exe"
    let firstTry = { WorkspaceRestoreResult.Of("Session",1,[],[]) with windows=["Editor.exe","Notes"]
                                                                       launchable=[@"C:\Apps\Slow.exe";@"C:\Apps\Denied.exe"] }
    let secondTry = { WorkspaceRestoreResult.Of("Session",1,["Slow.exe","Report";"Denied.exe",""],[]) with
                        windows=["Other.exe","Mail"]; pending=[null,slow;null,denied] }
    let both = firstTry.Then(secondTry,["Denied.exe","Access is denied."])
    let packageTry = { WorkspaceRestoreResult.Of("Hosted",0,[],[]) with pending=[null,calc]; launchable=[calc.appId] }
    let packageFailure = packageTry.Then(packageTry,[calc.appId,"Failed"])
    check (packageFailure.launches=[calc.appId,Some "Failed"] && packageFailure.failed=[calc.name,"Failed"] &&
           (packageFailure.noticeLines(fun _ -> false)).Length=1)
        "The workspace reported the same failure again under the internal package ID"
    check (both.windows=["Editor.exe","Notes";"Other.exe","Mail"] && both.launches=[@"C:\Apps\Slow.exe",None;@"C:\Apps\Denied.exe",Some "Access is denied."])
          (sprintf "The second try lost the windows restored or the apps started: %A %A" both.windows both.launches)
    let notFound = both.notFound(fun _ -> true)
    check (notFound=["Slow.exe","Report",NoWindowAfterStart;"Denied.exe","",StartFailed "Access is denied."])
          (sprintf "Windows not found named the wrong reasons: %A" notFound)
    // The notice says the apps restored first, as its message does, then lists every window
    // left out as an entry: its title over its app and why, or its app alone over why.
    Localization.setPreference "en"
    let lines = { both with windows=both.windows@["notepad.exe","A";"Notepad.exe","B"] }.noticeLines(fun _ -> true)
    Localization.setPreference "system"
    check (lines=[Note "Restored: editor.exe, other.exe, notepad.exe ×2"
                  Entry("Report","Slow.exe · The app started, but no window appeared before the timeout")
                  Entry("Denied.exe","Couldn’t start the app: Access is denied.")])
          (sprintf "The restore notice listed the wrong lines: %A" lines)
    check ((lines |> List.map(fun line -> line.text))=["Restored: editor.exe, other.exe, notepad.exe ×2"
                                                       "Report — Slow.exe · The app started, but no window appeared before the timeout"
                                                       "Denied.exe — Couldn’t start the app: Access is denied."])
          (sprintf "The restore notice's lines read wrongly as text: %A" (lines |> List.map(fun line -> line.text)))
    // An app started once that opened fewer windows than were saved is started again, once for
    // each window still missing; not one that would not start, nor one that was never started.
    let again = WorkspaceRestore.startAgain [@"C:\Apps\Neovide.exe";@"C:\Apps\Running.exe";@"C:\Apps\Denied.exe"]
                    [@"c:\apps\neovide.EXE",None;@"C:\Apps\Denied.exe",Some "Access is denied.";@"C:\Apps\Slow.exe",None]
                    [@"C:\Apps\Neovide.exe";@"C:\Apps\Neovide.exe";@"C:\Apps\Running.exe";@"C:\Apps\Denied.exe";@"C:\Apps\Slow.exe";""]
    check (again=[@"C:\Apps\Neovide.exe";@"C:\Apps\Neovide.exe"]) (sprintf "Wrong apps started again: %A" again)
    let third = { both with launchable=[@"C:\Apps\Slow.exe";@"C:\Apps\Slow.exe"] }.Then({ secondTry with windows=["Slow.exe","Report"]; pending=[] },[])
    check (third.windows.Length=3 && third.launches.Length=4 && third.pending.IsEmpty)
          (sprintf "Starting apps again lost what the earlier tries did: %A %A" third.windows third.launches)
    check ((resolver.resolve(first,false)).IsNone) "A window was matched twice"
    let wrongApp = WindowResolver(List2([IntPtr(30),"Shared title",@"C:\Other.exe"]))
    check ((wrongApp.resolve(first,true)).IsNone) "A title from another app matched as the saved app"
    check (wrongApp.resolve(first,false)=Some(IntPtr(30))) "An app moved to another folder no longer matched by title"
    let legacy = WorkspaceWindow.deserialize window
    check (legacy.processPath="" && (WindowResolver(List2([IntPtr(30),"Documents",@"C:\Other.exe"]))).resolve(legacy,true)=Some(IntPtr(30))) "Old title-only workspaces stopped matching"
    let missingCount = ref 0
    let unavailable = WindowResolver(List2([IntPtr(40),"Shared title",""]))
    let fallback = restore unavailable [roundTrip.windows] (fun _ -> missingCount.Value <- missingCount.Value+1)
    check ((fallback.head.map snd).list=[IntPtr(40)] && missingCount.Value=1) "An unknown executable path did not fall back to the title or lost missing counts"
    // The editor is gone: its title fallback must not take the browser saved in a later group.
    let moved = WindowResolver(List2([IntPtr(50),"Shared title",@"C:\Other.exe";
                                      IntPtr(60),"Shared title",@"C:\Apps\Browser.exe"]))
    let split = restore moved [List2<Dynamic>([first :> Dynamic]);List2<Dynamic>([second :> Dynamic])] (fun _ -> failwith "Missing saved app")
    check (split.map(fun group -> (group.map snd).list).list=[[IntPtr(50)];[IntPtr(60)]]) "A title fallback took another saved app's window"
    let handles (groups:List2<List2<WorkspaceWindow * IntPtr>>) = groups.map(fun group -> (group.map snd).list).list
    let renamed = WindowResolver(List2([IntPtr(70),"Another document",@"c:\apps\EDITOR.exe"]))
    check (handles (restore renamed [List2<Dynamic>([first :> Dynamic])] (fun _ -> failwith "Missing saved app"))=[[IntPtr(70)]]) "A window whose title changed was not matched by its app"
    let movedApp = WindowResolver(List2([IntPtr(75),"Another document",@"D:\New\Editor.exe"]))
    check (movedApp.resolveApp(first)=Some(IntPtr(75))) "An app moved to another folder was not matched by its exe name"
    // The renamed note prefers the open "b" note by title, but a later group's title match needs it.
    let notesA = savedWindow "Notes - b2.txt" @"C:\Apps\Notes.exe" 0
    let notesB = savedWindow "Notes - b.txt" @"C:\Apps\Notes.exe" 1
    let notes () = WindowResolver(List2([IntPtr(80),"Notes - c.txt",@"C:\Apps\Notes.exe";
                                         IntPtr(90),"Notes - b.txt",@"C:\Apps\Notes.exe"]))
    let noteGroups = [List2<Dynamic>([notesA :> Dynamic]);List2<Dynamic>([notesB :> Dynamic])]
    check (handles (restore (notes()) noteGroups (fun _ -> failwith "Missing saved app"))=[[IntPtr(80)];[IntPtr(90)]]) "An app match took a window that a title match needed"
    check ((notes()).resolveApp(notesA)=Some(IntPtr(90))) "An app match did not prefer the most similar title"
    let otherMissing = ref 0
    let otherApp = WindowResolver(List2([IntPtr(100),"Something else",@"C:\Other.exe"]))
    check (handles (restore otherApp [List2<Dynamic>([first :> Dynamic])] (fun _ -> otherMissing.Value <- otherMissing.Value+1))=[[]] && otherMissing.Value=1) "A window of another app with a different title was taken"
    check ((roundTrip.windows.head :?> WorkspaceWindow).processPath=first.processPath) "Snapshot round trip lost app identity"
    // Monitor work areas are converted to WINDOWPLACEMENT's workspace coordinates.
    let screen x y w h = Rect(Pt(x,y),Sz(w,h))
    let primary = screen 0 0 1920 1080,screen 0 40 1920 1040
    let fit bounds = WorkspaceData.fitPlacement [primary] {placement with rcNormalPosition=bounds}
    check (fit placement.rcNormalPosition=placement) "An unchanged visible layout moved"
    let moved = fit (screen 2500 1500 800 600)
    check (moved.rcNormalPosition=screen 1120 440 800 600 && moved.showCmd=placement.showCmd) "Disconnected monitor layout was not fitted to the work area"
    let smaller = fit (screen -2000 -2000 3000 1800)
    check (smaller.rcNormalPosition=screen 0 0 1920 1040) "Oversized restored window is outside the screen"
    let secondary = screen -1280 0 1280 1024,screen -1280 0 1280 984
    let onSecondary = {placement with rcNormalPosition=screen -1200 30 800 600}
    check (WorkspaceData.fitPlacement [primary;secondary] onSecondary=onSecondary) "Valid negative monitor coordinates moved"
    let leftTaskbar = screen 0 0 1920 1080,screen 40 0 1880 1080
    let leftFit = WorkspaceData.fitPlacement [leftTaskbar] {placement with rcNormalPosition=screen 1800 20 800 600}
    check (leftFit.rcNormalPosition.x=1080) "Left taskbar offset was applied twice"
    let maximized = WorkspaceData.fitPlacement [primary] {placement with showCmd=3;ptMaxPosition=Pt(3000,0);rcNormalPosition=screen 3000 0 800 600}
    check (maximized.showCmd=3 && maximized.ptMaxPosition=Pt(-1,-1)) "Relocated layout kept obsolete maximize coordinates"
    let emptyGroups = JObject.Parse("""{"workspaces":[{"name":"w","groups":[{"placement":{"x":0,"y":0,"width":800,"height":600},"windows":[]},{"placement":{"x":0,"y":0,"width":800,"height":600}},{"placement":{"x":0,"y":0,"width":800,"height":600},"windows":[{"title":"Documents","matchType":0}]}]}]}""")
    let kept,emptyWarnings,_ = WorkspaceData.read emptyGroups
    check (emptyWarnings.IsEmpty && (kept.Head.["groups"] :?> JArray).Count=1) "Groups saved without windows were not dropped quietly"
    let workspace = Workspace(name="w")
    let wsGroup = WorkspaceGroup(name="g",placement=placement)
    let wsWindow = WorkspaceWindow()
    workspace.addGroup(wsGroup)
    wsGroup.addWindow(wsWindow)
    (box wsWindow :?> IWorkspaceNode).remove()
    check workspace.groups.isEmpty "Deleting a group's last window left an empty group"
    for schema in ["999";"\"bad\"";"0"] do
        let _,_,protectedData = WorkspaceData.read (JObject.Parse("{\"workspaceSchemaVersion\":"+schema+"}"))
        check protectedData "Unsupported schema was writable"
    let malicious = WindowTitleMatcher.compile 4 "^(a+)+$"
    let watch = Diagnostics.Stopwatch.StartNew()
    let mutable timedOut = false
    try malicious (String('a',100000)+"!") |> ignore
    with :? Text.RegularExpressions.RegexMatchTimeoutException -> timedOut <- true
    check (timedOut && watch.ElapsedMilliseconds<2000L) "Workspace regular expression did not time out"

    let delay = RuntimeMetrics.InputDelay()
    for ms in [-1;100;101;300;301;1000;1001] do
        delay.record Int32.MaxValue (Int32.MaxValue + ms)
    let totals = delay.summary()
    check (totals.["maxMs"].Value<int>()=1001 && totals.["over100ms"].Value<int>()=5 &&
           totals.["over300ms"].Value<int>()=3 && totals.["over1000ms"].Value<int>()=1)
          "Input delay thresholds or tick wraparound changed"
    RuntimeMetrics.modifierReleaseDelay.record 11 315
    RuntimeMetrics.skippedModifierRestore()
    RuntimeMetrics.partialShortcutSend()
    RuntimeMetrics.failedShortcutRelease()
    let report = RuntimeDiagnostics.report (JObject.Parse("""{"licenseKey":"SECRET","workspaces":[{"title":"SECRET"}],"path":"SECRET","runAtStartup":true,"alignment":"SECRET"}""")) 0 0
    let delays = report.["inputDelay"]
    check (not (isNull delays.["keyboardHookRecoveries"]) && not (isNull delays.["keyboardHookRecoveryFailures"]))
          "Troubleshooting report omitted keyboard hook recovery counts"
    check (["mouse";"keyboard"] |> List.forall(fun key -> not(isNull delays.[key].["maxMs"])))
          "Troubleshooting report omitted input delays"
    check (delays.["modifierRelease"].["over300ms"].Value<int>()=1 &&
           delays.["skippedModifierRestores"].Value<int>()=1 && delays.["partialShortcutSends"].Value<int>()=1 &&
           delays.["failedShortcutReleases"].Value<int>()=1)
          "The report did not distinguish delayed modifier releases from gesture recovery"
    check (not(report.ToString().Contains("SECRET"))) "Diagnostic report leaked private data"
    // Tab text stays readable on every tab colour: kept where it reads well, otherwise taken
    // darker or lighter just enough, keeping some of its own colour.
    do
        check (abs (TextContrast.ratio System.Drawing.Color.Black System.Drawing.Color.White-21.0) < 0.01) "Contrast of black on white is not 21:1"
        let pink,green = System.Drawing.Color.FromArgb(0xA9,0x79,0x79),System.Drawing.Color.FromArgb(0x71,0xD5,0x1A)
        let fixedText = TextContrast.readable pink green
        check (TextContrast.ratio fixedText green >= TextContrast.minimum && fixedText.ToArgb()<>System.Drawing.Color.Black.ToArgb() && fixedText.R>fixedText.G)
              (sprintf "Pink text on green is not made readable in its own hue: %A" fixedText)
        check (TextContrast.readable System.Drawing.Color.White System.Drawing.Color.Black = System.Drawing.Color.White) "Readable text was changed"
        // Each tab is judged on its own: a pale inactive tab does not change the text on a
        // dark active tab where the chosen colour already reads well.
        let teal,darkNavy,slate = System.Drawing.Color.FromArgb(0x00,0xB4,0xB4),System.Drawing.Color.FromArgb(0x11,0x18,0x27),System.Drawing.Color.FromArgb(0x4B,0x59,0x70)
        check (TextContrast.readable teal darkNavy = teal) "Text that reads on the active tab was adjusted for another tab"
        let onSlate = TextContrast.readable teal slate
        check (onSlate <> teal && TextContrast.ratio onSlate slate >= TextContrast.minimum) "Text on a low-contrast tab is not made readable"
        for palette in [Theme.lightPalette;Theme.darkPalette] do
            for background in [palette.tabActiveBgColor;palette.tabHighlightBgColor;palette.tabNormalBgColor] do
                check (TextContrast.readable palette.tabTextColor background = palette.tabTextColor)
                      (sprintf "A default theme's text is adjusted on %A" background)
        for dark in [false;true] do
            ThemePresets.palettes dark |> Array.iteri(fun index palette ->
                let low = [palette.tabActiveBgColor;palette.tabHighlightBgColor;palette.tabNormalBgColor;palette.tabFlashBgColor]
                          |> List.filter(fun background -> TextContrast.readable palette.tabTextColor background <> palette.tabTextColor)
                // Built-in presets read well as they are, so they look exactly as before.
                check low.IsEmpty (sprintf "Preset %s (%s) needs its text adjusted" ThemePresets.keys.[index] (if dark then "dark" else "light")))
    // A reset keeps the version, writes fresh-install toggles, and keeps app rules and
    // workspaces unless asked to clear them.
    do
        let current = JObject.Parse("""{"version":"1.2","tabThemeMode":"dark","runAtStartup":false,"hotKeys":{"nextTab":1},
                                        "includedPaths":["a.exe"],"excludedPaths":["b.exe"],"autoGroupingPaths":[],
                                        "workspaces":[{"name":"w"}],"workspaceSchemaVersion":2}""")
        let kept = SettingsCatalog.resetRoot current false false
        check (kept.["version"].ToString()="1.2" && isNull kept.["tabThemeMode"] && isNull kept.["hotKeys"]) "Reset kept a preference"
        check ((kept.["runAtStartup"] :?> JValue).Value=box true) "Reset did not write the fresh-install toggle default"
        check (not (isNull kept.["includedPaths"]) && not (isNull kept.["excludedPaths"]) && not (isNull kept.["workspaces"])
               && kept.["workspaceSchemaVersion"].ToString()="2") "Reset lost app rules or workspaces"
        let cleared = SettingsCatalog.resetRoot current true true
        check (isNull cleared.["includedPaths"] && isNull cleared.["excludedPaths"] && isNull cleared.["workspaces"]) "Reset did not clear what was asked"
        check (current.["tabThemeMode"].ToString()="dark") "Reset changed the settings it read"
    check (report.["settings"].["workspaceCount"].Value<int>()=1) "Diagnostic summary missing workspace count"
    // Most telling first; crashes (none here) would sit before the developer figures at the end.
    let order = ["version";"os";"dotNet";"settings";"otherTools";"environment";"monitors";"groups";"groupedWindows";"uptimeMinutes";"resources";"resourceHistory";"inputDelay";"scans"]
    let keys = report.Properties() |> Seq.map(fun property -> property.Name) |> Seq.toList
    check (keys=order) (sprintf "Diagnostic report fields are missing or out of order: %A" keys)
    check (["eventHooks";"desktopHooks";"tabPicturesKB"] |> List.forall(fun key -> not(isNull report.["resources"].[key])))
          (sprintf "The report's resources leave out hooks or tab pictures: %O" report.["resources"])
    check ((report.["monitors"] :?> JArray).Count >= 1) "Diagnostic report lists no displays"
    IO.File.WriteAllText(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","diagnostics-sample.json"),report.ToString())
    // Nothing that looks like a file path, whatever the machine has.
    check (not (report.ToString().Contains(":\\"))) "Diagnostic report contains a path"
    let rules = RuntimeDiagnostics.report (JObject.Parse("""{"includedPaths":["C:\\SECRET\\a.exe","b"],"excludedPaths":["c"],"tabAppearance":{"tabHeight":25,"tabMaxWidth":"SECRET"}}""")) 0 0
    check (rules.["settings"].["appRules"].["tabsOn"].Value<int>()=2 && rules.["settings"].["tabs"].["height"].Value<int>()=25) "Diagnostic summary missing rule counts or tab size"
    check (not (rules.ToString().Contains("SECRET"))) "Diagnostic summary leaked app rule paths or unexpected values"
    // The report lists the latest crashes, newest first, with their exception types and the
    // methods on their stacks, but never messages or source paths.
    let crashLog = IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WindowTabsCrash.log")
    let existingLog = if IO.File.Exists(crashLog) then Some(IO.File.ReadAllText(crashLog)) else None
    try
        // Starting the handler leaves no file behind; only a logged error writes one.
        if IO.File.Exists(crashLog) then IO.File.Delete(crashLog)
        let handler = new ExceptionHandlerPlugin()
        (handler :> IPlugin).init()
        check (not (IO.File.Exists(crashLog))) "Crash log was created before any error"
        handler.log "Test" (box (InvalidOperationException("probe")))
        (handler :> IDisposable).Dispose()
        check (IO.File.Exists(crashLog) && IO.File.ReadAllText(crashLog).Contains("probe")) "A logged error was not written to the crash log"
        let entry time kind =
            String.concat "\r\n" ["---------------------------------------------";"Time    : "+time;"Source  : Application.ThreadException"
                                  "Version : 1.2.3";"OS      : Windows 11 Pro 24H2 (26100.1) / .NET 4.8.1"
                                  kind+": Could not open C:\\SECRET\\file.txt ---> System.IO.IOException: SECRET title"
                                  "and a SECRET second message line"
                                  "   at Bemo.Somewhere() in C:\\SECRET\\Program.fs:line 12"
                                  "   在 Bemo.Elsewhere(String path) 位置 D:\\SECRET\\Other.fs:行号 3"
                                  "   --- End of inner exception stack trace ---";""]
        // An older version wrote oldest first; the report still starts with the newest.
        IO.File.WriteAllText(crashLog,entry "2026-01-01 10:00:00" "System.ArgumentException"+entry "2026-01-02 11:00:00" "System.InvalidOperationException")
        let withCrashes = RuntimeDiagnostics.report (JObject()) 0 0
        let keys = withCrashes.Properties() |> Seq.map(fun property -> property.Name) |> Seq.toList
        check (List.findIndex ((=) "crashes") keys = List.findIndex ((=) "uptimeMinutes") keys+1
               && List.findIndex ((=) "resources") keys = List.findIndex ((=) "crashes") keys+1)
              (sprintf "Crashes are not between the current state and the developer figures: %A" keys)
        let crashes = withCrashes.["crashes"]
        let latest = crashes.["latest"].[0]
        check (not (isNull crashes) && crashes.["inLog"].Value<int>()=2 && latest.["time"].Value<string>()="2026-01-02 11:00:00"
               && latest.["exception"].Value<string>()="System.InvalidOperationException ---> System.IO.IOException"
               && latest.["source"].Value<string>()="Application.ThreadException") (sprintf "Diagnostic report misread the crash log: %O" crashes)
        let frames = latest.["stack"] |> Seq.map string |> Seq.toList
        check (frames=["at Bemo.Somewhere()";"在 Bemo.Elsewhere(String path)";"--- End of inner exception stack trace ---"])
              (sprintf "Crash stack frames were not reduced to their methods: %A" frames)
        check (not (crashes.ToString().Contains("SECRET"))) "Diagnostic report copied a crash message or path"
        check (RuntimeDiagnostics.crashLogPath()=Some crashLog) "Crash log next to the exe was not found"
        // New entries go on top, old logs are put in order, and the oldest go past the limit.
        let log = RuntimeDiagnostics.CrashLog.prepend (entry "2026-01-03 09:00:00" "System.NullReferenceException") (IO.File.ReadAllText(crashLog)) 100000
        let times = RuntimeDiagnostics.CrashLog.entries log |> List.map(fun e -> e.Substring(e.IndexOf("Time    :")+10,19))
        check (log.StartsWith("-----") && log.IndexOf("2026-01-03") < log.IndexOf("2026-01-02") && log.IndexOf("2026-01-02") < log.IndexOf("2026-01-01"))
              (sprintf "Crash log is not newest first: %A" times)
        let short = RuntimeDiagnostics.CrashLog.prepend (entry "2026-01-03 09:00:00" "System.NullReferenceException") (IO.File.ReadAllText(crashLog)) 800
        check (short.Contains("2026-01-03") && not (short.Contains("2026-01-01"))) "Crash log limit did not drop the oldest entries"
        // A log left empty offers nothing to open.
        IO.File.WriteAllText(crashLog,"")
        check (RuntimeDiagnostics.crashLogPath()<>Some crashLog) "An empty crash log was offered to open"
    finally
        match existingLog with
        | Some text -> IO.File.WriteAllText(crashLog,text)
        | None -> IO.File.Delete(crashLog)
    let geometry = AppearanceJson.readGeometry (JObject.Parse("""{"tabHeight":-20,"tabMaxWidth":999999,"tabOverlap":30}""")) Theme.defaultGeometry
    check (geometry.height=12 && geometry.maxWidth=1000 && geometry.overlap=0) "Invalid persisted dimensions bypassed shared bounds"
    let gap = AppearanceJson.readGeometry (JObject.Parse("""{"tabOverlap":-30}""")) Theme.defaultGeometry
    check (gap.overlap= -30 && (AppearanceJson.normalizeGeometry {gap with overlap= -500}).overlap= -100) "Tab gap lost its stored sign or bounds"
    check (Theme.defaultGeometry.style=JoinedTabs) "Tabs no longer join into one bar by default"
    for style in [JoinedTabs;FolderTabs;FloatingTabs] do
        let stored = AppearanceJson.writeLegacy {Theme.defaultGeometry with style=style} Theme.lightPalette
        check ((AppearanceJson.readGeometry stored Theme.defaultGeometry).style=style) (sprintf "Tab style %A was not kept" style)
    check ((AppearanceJson.readGeometry (JObject.Parse("""{"tabStyle":"zigzag"}""")) {Theme.defaultGeometry with style=FloatingTabs}).style=JoinedTabs)
        "An unknown tab style was not read as the joined style"
    // Floating tabs are stored by their name, and the name earlier betas saved them under still reads as them.
    check ((AppearanceJson.readGeometry (JObject.Parse("""{"tabStyle":"pill"}""")) Theme.defaultGeometry).style=FloatingTabs
           && TabStyle.serialize FloatingTabs="floating")
        "Floating tabs are not stored as floating, or an earlier beta's choice of them was lost"
    check (SettingsCatalog.normalizeChoice "alignment" "invalid"="Center") "Invalid choice was not normalized"
    check (SettingsCatalog.normalizeChoice "language" "xx"="system") "Unknown language was not normalized"
    // File icons must resolve for paths outside the ANSI code page (SHGetFileInfo is called as Unicode).
    let unicodeDir = IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","图标 アイコン")
    IO.Directory.CreateDirectory(unicodeDir) |> ignore
    let unicodeExe = IO.Path.Combine(unicodeDir,"WindowTabs.exe")
    IO.File.Copy(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","WindowTabs.exe"),unicodeExe,true)
    let fileIcon = Win32Helper.GetFileIcon(unicodeExe)
    check (AppIcons.HasOwnIcon unicodeExe && not (AppIcons.IsGenericIcon fileIcon)) "File icon lost for a non-ASCII path"
    WinUserApi.DestroyIcon(fileIcon) |> ignore
    let windowCount = Strings.TabSearch.windows
    for count,ru,uk,pl in [1,"1 окно","1 вікно","1 okno"; 2,"2 окна","2 вікна","2 okna"
                           12,"12 окон","12 вікон","12 okien"; 21,"21 окно","21 вікно","21 okien"] do
        let label = windowCount count
        check (label.ru=ru && label.uk=uk && label.pl=pl) (sprintf "Incorrect window count at %d" count)
    for sample in [windowCount 2; Strings.GroupEditor.summary 2 2; Strings.GroupEditor.applied 2 2 2 2
                   Strings.Notices.restored 2 1; Strings.Notices.saved 2; Strings.Diagnostics.groupsMeaning] do
        check (Localization.all sample |> List.forall (fun label -> not (label.Contains "Windows")))
              ("Window counts and group descriptions must use the common noun for a window: "+sample.en)
    check (Strings.AppRules.addGroup.zhHant="新增群組" &&
           Strings.AppRules.noGroups.zhHant.Contains("「"+Strings.AppRules.addGroup.zhHant+"」"))
          "Traditional Chinese empty-state help must quote the Add group button"
    for count,windows,groups in [1,"نافذة واحدة","مجموعة واحدة"; 2,"نافذتان","مجموعتان"
                                 3,"3 نوافذ","3 مجموعات"; 11,"11 نافذة","11 مجموعة"
                                 103,"103 نوافذ","103 مجموعات"] do
        check ((windowCount count).ar=windows) "Incorrect Arabic window count"
        check ((Strings.GroupEditor.summary count 2).ar=sprintf "عدد المجموعات: %d، عدد النوافذ: 2" count)
              "Incorrect Arabic group summary"
        let edits = sprintf "نُقلت %s، فُصلت %s، أُنشئت %s، أُغلقت %s" windows windows groups windows
        check ((Strings.GroupEditor.applied count count count count).ar=edits)
              "Incorrect Arabic counts after editing groups"
        check ((Strings.Notices.saved count).ar=sprintf "تم الحفظ (عدد النوافذ: %d)" count)
              "Incorrect Arabic saved window count"
        check ((Strings.Notices.restored count 0).ar="استُعيدت "+windows &&
               (Strings.Notices.restored 2 count).ar=sprintf "استُعيدت نافذتان، عدد النوافذ التي لم يُعثر عليها: %d" count)
              "Incorrect Arabic restored or missing window count"
    check ((Strings.GroupEditor.applied 0 0 2 0).ar="أُنشئت مجموعتان") "Arabic group edits must omit zero counts"
    check ((Strings.GroupEditor.applied 1 1 1 1).hi="1 विंडो स्थानांतरित की गई, 1 विंडो अलग की गई, 1 समूह बनाया गया, 1 विंडो बंद की गई" &&
           (Strings.GroupEditor.applied 0 0 2 0).hi="2 समूह बनाए गए") "Hindi edit summaries must agree with each count"
    check ((Strings.Notices.restored 0 1).fr="Aucune fenêtre restaurée, 1 introuvable" &&
           (Strings.Notices.restored 0 1).ar.StartsWith("لم تُستعد أي نافذة")) "Zero restored windows need a separate message"
    check ((Strings.GroupEditor.summary 0 2).fr="0 groupe, 2 fenêtres" && (windowCount 0).fr="0 fenêtre")
          "French window and group counts must use the singular for zero"
    let missingSuffixes count =
        let text = Strings.Notices.restored 2 count
        [text.es; text.fr; text.pt; text.it] |> List.map (fun value -> value.Split(',') |> Array.last)
    check (missingSuffixes 1 = [" 1 no encontrada"; " 1 introuvable"; " 1 não encontrada"; " 1 non trovata"])
          "Restore notices must use the singular for one missing window"
    check (missingSuffixes 2 = [" 2 no encontradas"; " 2 introuvables"; " 2 não encontradas"; " 2 non trovate"])
          "Restore notices must use the plural for two missing windows"
    for restored,missing,expected in [1,0,"1 विंडो बहाल की गई"; 1,2,"1 विंडो बहाल की गई, 2 नहीं मिलीं"
                                      2,1,"2 विंडो बहाल की गईं, 1 नहीं मिली"] do
        check ((Strings.Notices.restored restored missing).hi=expected) "Incorrect Hindi restore notice"
    check (Strings.AppRules.handMadeHelp.ar.Contains("«"+Strings.AppRules.ungroup.ar+"»"))
          "Arabic group help must quote the Ungroup action shown in the UI"
    let swap = Strings.Commands.swapTabColors.description
    for text,action in [swap.es,"Intercambia"; swap.fr,"Permute"; swap.de,"Tauscht"; swap.pt,"Troca"
                        swap.it,"Scambia"; swap.ru,"Меняет местами"; swap.tr,"birbiriyle değiştirir"
                        swap.pl,"Zamienia miejscami"; swap.nl,"Verwisselt"; swap.uk,"Міняє місцями"
                        swap.ja,"入れ替え"; swap.ar,"يبدّل"; swap.ko,"서로 바꿉니다"] do
        check (text.Contains(action:string)) ("Tab color help must describe swapping the colors: "+text)
    check (Strings.AppRules.handMadeHelp.zhHant.Contains(Strings.AppRules.ungroup.zhHant))
          "Traditional Chinese group help must name the Ungroup action shown in the UI"
    let closeLabels =
        ["en","Close";"zh","关闭";"ja","閉じる";"ar","إغلاق";"ko","닫기";"zh-Hant","關閉"
         "es","Cerrar";"fr","Fermer";"de","Schließen";"pt-BR","Fechar";"it","Chiudi";"ru","Закрыть"
         "hi","बंद करें";"id","Tutup";"vi","Đóng";"tr","Kapat";"pl","Zamknij";"nl","Sluiten";"th","ปิด";"uk","Закрити"]
    check (List.map fst closeLabels |> Set.ofList = (Localization.languages |> Array.map (fun (code,_,_) -> code) |> Set.ofArray))
          "The language picker and the catalog disagree"
    for code,expected in closeLabels do
        Localization.setPreference code
        check (Localization.plain Strings.TabMenu.close=expected) ("Language override ignored: "+code)
        let instructions = Localization.plain Strings.Workspaces.help
        for button in [Strings.Workspaces.saveCurrent; Strings.Workspaces.restoreSelected] do
            check (instructions.Contains(Localization.plain button)) ("Workspace help uses a different button name: "+code)
        let methodName = Localization.plain Strings.Workspaces.exactMatch
        let ruleNote = Localization.plain (Strings.AppRules.conditionNote (Localization.plain Strings.AppRules.tabTitle) methodName "Tab 1")
        check (ruleNote.Contains methodName && ruleNote.Contains "Tab 1")
              ("The rule summary changed the match method or pattern: "+code)
        for help,label in [Strings.General.resetMessage,Strings.Pages.appRules
                           Strings.General.resetMessage,Strings.Pages.workspaces
                           Strings.Settings.theme.description,Strings.Appearance.system
                           Strings.Settings.tabStyle.description,Strings.Appearance.tabStyles.[2]
                           Strings.Settings.switcherStyle.description,Strings.Appearance.switcherHorizontal
                           Strings.Settings.switcherStyle.description,Strings.Appearance.switcherVertical
                           Strings.Settings.switcherStyle.description,Strings.Appearance.switcherMagic
                           Strings.Appearance.colorsByCoding,Strings.Settings.byWindow
                           Strings.Appearance.colorsByCoding,Strings.Settings.byApp
                           Strings.Appearance.colorsByCoding,Strings.Settings.fill
                           Strings.Settings.language.description,Strings.SettingsWindow.followWindows
                           Strings.GroupEditor.overviewHint,Strings.GroupEditor.newGroup
                           Strings.AppRules.noGroups,Strings.AppRules.addGroup
                           Strings.AppRules.handMadeHelp,Strings.GroupEditor.newGroup
                           Strings.AppRules.handMadeHelp,Strings.AppRules.ungroup
                           Strings.TabMenu.emojiUnavailable,Strings.TabMenu.emojiCategories.[0]
                           Strings.MouseGestures.noInstalledApps,Strings.MouseGestures.browseFile] do
            check ((Localization.plain help).Contains(Localization.plain label))
                  (sprintf "%s instructions refer to a different control than %s" code label.en)
        for help in [Strings.Commands.exit; Strings.Commands.refreshWindows; Strings.Commands.openSettings
                     Strings.Commands.tabShortcutsForApp] do
            check ((Localization.plain help.description).Contains "WindowTabs")
                  (sprintf "%s help no longer identifies WindowTabs for %s" code help.caption.en)
        check (Localization.plain Strings.Settings.tabStyle.description<>Localization.plain Strings.Settings.activeTabIndicator.description)
              (code+" tab shape and the active indicator are different settings")
        for prompt,inList in [Strings.Shortcuts.includeCtrlOrAlt,false; Strings.Shortcuts.includeCtrlAltOrTab,true] do
            let text = Localization.plain prompt
            check (text.Contains "F1" && text.Contains "F24" && text.Contains "Alt" && text.Contains("+Tab")=inList)
                  ("Shortcut hints must distinguish list keys from global shortcuts: "+code)
        let shortcuts = Localization.plain Strings.Settings.switcherShortcuts.description
        for key in ['Q';'F';'G';'T'] do
            check (shortcuts.Contains(string key)) (sprintf "%s switcher help omitted %c" code key)
        let iconParts = (Localization.plain Strings.TabMenu.taskbarIconFiles).Split('|')
        check (iconParts.Length=4 && iconParts.[1]="*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.exe;*.dll" && iconParts.[3]="*.*"
               && (iconParts.[1].Split(';') |> Array.forall(fun pattern -> iconParts.[0].Contains(pattern))))
              ("The icon filter and its description must include all supported extensions: "+code)
        let parts = (Localization.plain Strings.General.settingsImportFiles).Split('|')
        check (parts.Length=4 && parts.[1]="*.json;*.txt" && parts.[3]="*.*") ("Invalid settings import filter: "+code)
        use toggle = new SettingsIconButton(WindowDetailsIcon,"",toggle=true)
        check (toggle.AccessibleDescription=tr Strings.TabSearch.off) ("Missing initial toggle state: "+code)
        toggle.Checked <- true
        check (toggle.AccessibleDescription=tr Strings.TabSearch.on) ("Missing enabled toggle state: "+code)
        toggle.Checked <- false
        check (toggle.AccessibleDescription=tr Strings.TabSearch.off) ("Missing disabled toggle state: "+code)
    let thread = Thread.CurrentThread
    let savedCulture = thread.CurrentUICulture
    try
        Localization.setPreference "system"
        for code,_,_ in Localization.languages do
            thread.CurrentUICulture <- Globalization.CultureInfo.GetCultureInfo(code)
            check (Localization.current()=code) ("Follow Windows missed "+code)
        for name,expected in ["zh-TW","zh-Hant";"zh-HK","zh-Hant";"zh-CN","zh";"zh-SG","zh";"pt-PT","pt-BR";"fr-CA","fr";"fi-FI","en"] do
            thread.CurrentUICulture <- Globalization.CultureInfo.GetCultureInfo(name)
            check (Localization.current()=expected) ("Incorrect regional language for "+name)
    finally thread.CurrentUICulture <- savedCulture
    // Arabic is shown inside a right-to-left embedding; parsed and saved values stay unmarked.
    Localization.setPreference "ar"
    check (tr Strings.TabMenu.close="\u202Bإغلاق\u202C") "Arabic text must read right to left"
    check ((Localization.plain Strings.TabMenu.taskbarIconFiles).EndsWith("|*.*")) "File filter must not carry direction marks"
    Localization.setPreference "xx"
    check (tr Strings.TabMenu.close="Close") "Unsupported language must fall back to English"
    Localization.setPreference "system"
    // A text is either empty in every language or translated in every language.
    let partial =
        SettingsCatalog.all
        |> List.collect(fun item -> [item.text.caption; item.text.description; item.text.keywords])
        |> List.filter(fun text -> let values = Localization.all text in List.contains "" values && List.exists ((<>) "") values)
        |> List.map(fun text -> text.en)
    check partial.IsEmpty ("Settings text with a missing translation: " + String.concat " | " partial)
    check (SettingsCatalog.all |> List.forall(fun item -> item.text.caption.en<>"")) "Setting without a caption"
    check (SettingsCatalog.all |> List.exists(fun item -> SettingsCatalog.matches "テーマ" item)) "Settings search ignores Japanese"
    check (SettingsCatalog.all |> List.exists(fun item -> SettingsCatalog.matches "السمة" item)) "Settings search ignores Arabic"
    check (SettingsCatalog.all |> List.exists(fun item -> SettingsCatalog.matches "테마" item)) "Settings search ignores Korean"
    let found query = SettingsCatalog.all |> List.filter (SettingsCatalog.matches query) |> List.map(fun item -> item.id)
    check (List.contains "palette-preset" (found "預設")) "Traditional Chinese search missed a color preset"
    for query in ["autostart";"自启动";"スタートアップ";"자동 시작";"runAtStartup"] do
        check (List.contains "launch-at-sign-in" (found query)) ("Search keyword missed: "+query)
    // Keywords are synonyms of the setting's own name.
    for query in ["fade";"变暗";"暗く"] do
        check (List.contains "dim-inactive-groups" (found query)) ("Search keyword missed: "+query)

    let queue = ConcurrentQueue<unit -> unit>()
    let dispatcher = {new IDispatcher with
        member _.CheckAccess = true
        member _.Send action = action()
        member _.Post action = queue.Enqueue(action)}
    let drain() =
        let mutable action = Unchecked.defaultof<unit -> unit>
        while queue.TryDequeue(&action) do action()
    let until predicate =
        let watch = Diagnostics.Stopwatch.StartNew()
        let mutable satisfied = predicate()
        while not satisfied && watch.ElapsedMilliseconds<5000L do
            Thread.Sleep(2)
            satisfied <- predicate()
        check satisfied "Worker timed out"
    let applied,discarded = ResizeArray<int>(),ConcurrentBag<int>()
    let failures = ResizeArray<exn>()
    use started = new ManualResetEventSlim(false)
    use release = new ManualResetEventSlim(false)
    let mutable active,peak,finished = 0,0,0
    let work value (token:CancellationToken) =
        let count = Interlocked.Increment(&active)
        peak <- max count peak
        try
            if value=0 then started.Set(); release.Wait()
            value
        finally
            Interlocked.Decrement(&active) |> ignore
            Interlocked.Increment(&finished) |> ignore
    use scanner = new LatestWork<int>(dispatcher,applied.Add,discarded.Add,failures.Add)
    scanner.Request(work 0)
    check (started.Wait(5000)) "Worker did not start"
    for value in 1..200 do scanner.Request(work value)
    release.Set()
    until(fun () -> finished=2 && queue.Count>=1)
    Thread.Sleep(20)
    drain()
    check (peak=1 && Seq.toList applied=[200] && (discarded |> Seq.contains 0)) "Scan replacement ran concurrently or applied stale results"
    scanner.Request(work 201)
    until(fun () -> finished=3 && queue.Count>=1)
    (scanner :> IDisposable).Dispose()
    Thread.Sleep(20)
    drain()
    check (Seq.toList applied=[200] && (discarded |> Seq.contains 201) && failures.Count=0) "Closed page received a queued result"

    let logical = Theme.dark
    let originalDpi = Dpi.value()
    try
        for _ in 1..100 do
            for dpi in [96;120;144;192;96] do
                Dpi.set dpi
                check (logical.scaled.tabHeight=Dpi.scaleAt dpi logical.tabHeight) "DPI geometry accumulated scaling"
        check (logical.scaled.tabHeight=logical.tabHeight) "DPI round trip changed logical dimensions"
    finally Dpi.set originalDpi
    // The Alt+Tab switcher builds its list inside a low-level keyboard hook, an input-synchronous
    // call in which COM cannot reach another process. Asking there whether a cloaked window is on
    // this desktop failed, so a UWP app closed to the background (Realtek Audio Console) was listed.
    // The answer from the window's last check outside the hook now stands.
    do
        use cloaked = new System.Windows.Forms.Form(ShowInTaskbar=false, Text="Cloaked probe",
                                                     StartPosition=System.Windows.Forms.FormStartPosition.Manual,
                                                     Location=System.Drawing.Point(-20000,-20000))
        cloaked.Show()
        let mutable cloak = 1
        CloakProbe.DwmSetWindowAttribute(cloaked.Handle, 13, &cloak, 4) |> ignore
        let target = cloaked.Handle
        check (not(fst(WindowCloaking.TryGetVisibleDesktopId target))) "A cloaked window inherited the visible desktop and could cross-group"
        check (WindowCloaking.IsHiddenOnCurrentDesktop target) "A cloaked window on this desktop is not hidden"
        let insideCall = ref None
        let probe = SyncCallWindow(fun () -> insideCall.Value <- Some(WindowCloaking.IsHiddenOnCurrentDesktop target))
        probe.CreateHandle(System.Windows.Forms.CreateParams())
        try
            let handle = probe.Handle
            let sender = Thread(fun () -> CloakProbe.SendMessage(handle, 0x8001, 0n, 0n) |> ignore)
            sender.Start()
            while sender.IsAlive do
                System.Windows.Forms.Application.DoEvents()
                Thread.Sleep(5)
        finally probe.DestroyHandle()
        check (insideCall.Value = Some true) (sprintf "A cloaked window counted as shown inside an input-synchronous call: %A" insideCall.Value)
        VirtualDesktop.forget target
        let answers = typeof<WindowCloaking>.GetField("lastAnswer",Reflection.BindingFlags.Static ||| Reflection.BindingFlags.NonPublic).GetValue(null) :?> Collections.IDictionary
        check (not(answers.Contains target)) "A forgotten window retained its virtual desktop visibility"
    // Simulate a target that stays minimized after the direct restore request.
    do
        let mutable commands = 0
        use target =
            { new System.Windows.Forms.Form(ShowInTaskbar=false) with
                override this.WndProc(m) =
                    if m.Msg=WindowMessages.WM_SYSCOMMAND && m.WParam=IntPtr(SystemMenuCommandValues.SC_RESTORE) then
                        commands <- commands+1
                    base.WndProc(&m) }
        target.Show()
        let window = OS().windowFromHwnd target.Handle
        window.minimize()
        window.setForegroundOrRestore(false)
        System.Windows.Forms.Application.DoEvents()
        check (not window.isMinimized && commands=0) "Direct restore sent a redundant system command"
        window.minimize()
        let mutable rejectOnce = true
        target.Resize.Add(fun _ ->
            if rejectOnce && not window.isMinimized then
                rejectOnce <- false
                window.minimize())
        window.setForegroundOrRestore(false)
        check (not rejectOnce && window.isMinimized) "The fixture did not stay minimized after direct restore"
        System.Windows.Forms.Application.DoEvents()
        check (not window.isMinimized && commands=1) "Switcher did not request one system restore after direct restore failed"
    // Owned application windows bypass the ordinary Alt+Tab ownership filter, but
    // must still disappear when DWM cloaks them on another desktop.
    do
        let directory = System.IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","switch-desktop-"+Guid.NewGuid().ToString("N"))
        System.IO.Directory.CreateDirectory(directory) |> ignore
        let previous = Environment.CurrentDirectory
        Environment.CurrentDirectory <- directory
        try
            use settings = new Settings(true)
            use proxy = new System.Windows.Forms.Form(ShowInTaskbar=false)
            use current = new System.Windows.Forms.Form(Text="Current desktop probe",Owner=proxy,
                              StartPosition=System.Windows.Forms.FormStartPosition.Manual,
                              Location=System.Drawing.Point(-20000,-20000))
            use other = new System.Windows.Forms.Form(Text="Other desktop probe",Owner=proxy,
                            StartPosition=System.Windows.Forms.FormStartPosition.Manual,
                            Location=System.Drawing.Point(-20000,-20000))
            TaskbarProxies.add proxy.Handle
            try
                current.Show()
                other.Show()
                let mutable cloak = 1
                check (CloakProbe.DwmSetWindowAttribute(other.Handle,13,&cloak,4)=0) "Could not cloak switcher fixture"
                check (WindowCloaking.IsCloaked other.Handle && OS().windowFromHwnd(other.Handle).isVisible)
                      "Switcher fixture must be user32-visible but DWM-cloaked"
                let group = {new ITaskSwitchGroup with
                    member _.hwnd = proxy.Handle
                    member _.windows = Set2(List2([current.Handle;other.Handle]))
                    member _.orderedWindows = List2([current.Handle;other.Handle])}
                let desktop = {new ITaskSwitchDesktop with
                    member _.groups = List2([group])
                    member _.activate hwnd = OS().windowFromHwnd(hwnd).setForegroundOrRestore(false)}
                use switcher = new TaskSwitcher(settings,desktop)
                for grouped in [false;true] do
                    (settings :> ISettings).setValue("groupWindowsInSwitcher",box grouped)
                    let candidates() = switcher.windows.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd)
                    check (List.contains current.Handle (candidates())) "Switcher omitted a current-desktop owned window"
                    check (not(List.contains other.Handle (candidates()))) "Switcher listed a cloaked owned window from another desktop"
                    cloak <- 0
                    check (CloakProbe.DwmSetWindowAttribute(other.Handle,13,&cloak,4)=0) "Could not uncloak switcher fixture"
                    if not grouped then
                        check (List.contains other.Handle (candidates())) "Switcher did not refresh windows after a desktop visibility change"
                    cloak <- 1
                    CloakProbe.DwmSetWindowAttribute(other.Handle,13,&cloak,4) |> ignore
            finally TaskbarProxies.remove proxy.Handle
        finally Environment.CurrentDirectory <- previous
    // A console window's events are heard from its conhost, not from every app on the desktop,
    // and still reach its group: a move of the window is heard.
    do
        let token = string(Guid.NewGuid())
        let title = "WindowTabs console probe " + token
        // conhost has no 32-bit copy: a 32-bit host reaches the 64-bit one through Sysnative.
        let system =
            if Environment.Is64BitOperatingSystem && not Environment.Is64BitProcess then
                IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Sysnative")
            else Environment.SystemDirectory
        let start = Diagnostics.ProcessStartInfo(IO.Path.Combine(system,"conhost.exe"),"cmd.exe /k title " + title,UseShellExecute=false)
        use host = Diagnostics.Process.Start(start)
        try
            let pumpUntil (ready:unit -> bool) =
                let watch = Diagnostics.Stopwatch.StartNew()
                while not(ready()) && watch.ElapsedMilliseconds < 10000L do
                    System.Windows.Forms.Application.DoEvents()
                    Thread.Sleep(20)
            // By the title's own token: an elevated console, as on a build server, puts
            // "Administrator: " before the title it is given.
            let consoles() = OS().windowsInZorder.list |> List.filter(fun window -> window.className="ConsoleWindowClass")
            let mutable hwnd = IntPtr.Zero
            pumpUntil(fun () ->
                hwnd <- consoles() |> List.tryFind(fun window -> window.text.Contains(token)) |> Option.map(fun window -> window.hwnd) |> Option.defaultValue IntPtr.Zero
                hwnd<>IntPtr.Zero)
            check (hwnd<>IntPtr.Zero)
                  (sprintf "The console fixture did not open a window (conhost %s; consoles: %A)"
                       (if host.HasExited then sprintf "exited with %d" host.ExitCode else "running")
                       (consoles() |> List.map(fun window -> window.text)))
            let window = OS().windowFromHwnd(hwnd)
            check window.isConsoleWindow "The console fixture's window was not taken for a console"
            // Windows answers which conhost only to a 64-bit caller, as WindowTabs is on 64-bit
            // Windows; this 32-bit host falls back to hearing the window from everywhere.
            let expected = if Environment.Is64BitOperatingSystem && not Environment.Is64BitProcess then (0,0) else (host.Id,0)
            check (window.eventSource=expected) (sprintf "A console window's events were heard from %A, not %A (conhost %d)" window.eventSource expected host.Id)
            check (Environment.Is64BitProcess || not Environment.Is64BitOperatingSystem || ConsoleHost.ProcessId(window.pid.pid)=0)
                  "A 32-bit caller was expected to be refused which conhost a console has"
            let mutable moves = 0
            use hook = window.setWinEventHook WinEvent.EVENT_OBJECT_LOCATIONCHANGE (fun () -> moves <- moves+1)
            WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,120,140,0,0,SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            pumpUntil(fun () -> moves>0)
            check (moves>0) "A console window's move was not heard from its conhost"
        finally
            try host.Kill() with _ -> ()
    // Resource history: the last readings as taken, and each minute as its average CPU and its
    // highest of everything else; both stop at their capacity.
    do
        let history = ResourceHistory(5,2)
        // The overview and the history use different sampling intervals. Object limits
        // and the number of hooks are not constants supplied by the counters either.
        for meaning in [Strings.Diagnostics.cpuMeaning;Strings.Diagnostics.gdiObjectsMeaning;Strings.Diagnostics.userObjectsMeaning
                        Strings.Diagnostics.eventHooksMeaning;Strings.Diagnostics.desktopHooksMeaning] do
            for text in Localization.all meaning do
                check (not (Seq.exists Char.IsDigit text)) (sprintf "Fixed sampling interval, limit or hook count in: %s" text)
        let start = DateTime(2026,11,9,10,0,0,DateTimeKind.Utc)
        let reading seconds cpu memory =
            { time=start.AddSeconds(float seconds); cpu=cpu; privateMB=memory; physicalMB=memory; managedMB=1.0f; picturesKB=0.0f
              threads=1.0f; handles=1.0f; gdi=1.0f; user=1.0f; hooks=1.0f; desktopHooks=0.0f; groups=1.0f; tabs=1.0f }
        check (history.latest.IsNone && history.minutes.Length=0) "An empty resource history had readings"
        for seconds,cpu,memory in [0,1.0f,10.0f;20,3.0f,30.0f;40,2.0f,20.0f] do history.add(reading seconds cpu memory)
        let minute = history.minutes
        check (minute.Length=1 && minute.[0].cpu=2.0f && minute.[0].privateMB=30.0f && minute.[0].time=start)
              (sprintf "A minute under way was not its average CPU and highest memory: %A" minute)
        for seconds in [60;80;120;180] do history.add(reading seconds 0.0f 5.0f)
        check (history.recent.Length=5 && history.recent.[0].time=start.AddSeconds(40.0)) "The recent readings outgrew their capacity"
        check (history.minutes |> Array.map(fun s -> s.time.Minute)=[|1;2;3|]) (sprintf "The minutes kept were %A" (history.minutes |> Array.map(fun s -> s.time)))
        // Nothing is recorded until asked for; on, a reading comes at once, and off again the
        // history forgets what it held.
        do
            check (not (ResourceMonitor.isRecording()) && ResourceMonitor.history.latest.IsNone) "Resources were recorded before the charts were switched on"
            ResourceMonitor.record true (fun () -> 2,3)
            let waited = Diagnostics.Stopwatch.StartNew()
            while ResourceMonitor.history.latest.IsNone && waited.ElapsedMilliseconds<5000L do Threading.Thread.Sleep(10)
            check (ResourceMonitor.isRecording() && ResourceMonitor.history.latest |> Option.exists(fun s -> s.groups=2.0f && s.tabs=3.0f))
                  "Switching the charts on did not take a reading at once"
            ResourceMonitor.record false (fun () -> 0,0)
            check (not (ResourceMonitor.isRecording()) && ResourceMonitor.history.latest.IsNone && ResourceMonitor.history.minutes.Length=0)
                  "Switching the charts off kept recording or kept the history"
        // Only half the heap is resident. Pictures are already in managedMB, and the
        // much larger private commitment must never enter the bar.
        let checkSlices total sizes =
            check (List.length sizes=7 && List.forall (fun n -> n>=0.0f) sizes && abs(List.sum sizes-total)<0.001f)
                  (sprintf "Memory parts %A do not account for %.1f MB of RAM" sizes total)
        do
            let mb n = n*1048576L
            let parts = ProcessMemoryParts(DotNetHeap=mb 10L,HeapCommitted=mb 20L,CompiledCode=mb 2L,LibraryData=mb 3L,ThreadStacks=mb 1L)
            let sample = { reading 0 0.0f 100.0f with physicalMB=24.0f; managedMB=16.0f; picturesKB=4096.0f }
            let slices = ResourceMonitor.memoryDistribution sample parts
            check (slices=[6.0f;2.0f;2.0f;2.0f;3.0f;1.0f;8.0f]) (sprintf "Incorrect resident breakdown: %A" slices)
            for total in [0.0f;5.0f;24.0f] do
                let trimmed = { sample with physicalMB=total; picturesKB=65536.0f }
                checkSlices total (ResourceMonitor.memoryDistribution trimmed parts)
                checkSlices total (ResourceMonitor.memoryDistribution trimmed (ProcessMemoryParts()))
        let map = ProcessMemoryMap()
        let reading,slices = ResourceMonitor.readOverview map (ResourceMonitor.CpuClock()) (1,1)
        checkSlices reading.physicalMB slices
        check (slices.[0]>0.0f && slices.[3]>0.0f && slices.[4]>0.0f && slices.[5]>0.0f)
              (sprintf "A live reading missed a resident memory category: %A" slices)
        let historyReading = ResourceMonitor.read(1,1)
        check (abs(historyReading.threads-reading.threads)<=2.0f) "History lost the thread count without the live memory map"
        // Asked of Windows about this process alone, the figures are Process's own: threads by
        // their stacks, give or take one starting or ending meanwhile.
        do
            use current = Diagnostics.Process.GetCurrentProcess()
            let near (a:float32) (b:float) (allowed:float) = abs(float a-b)<=allowed
            check (near reading.threads (float current.Threads.Count) 2.0) (sprintf "Threads read %.0f by their stacks, %d by Process" reading.threads current.Threads.Count)
            check (near reading.handles (float current.HandleCount) 30.0) (sprintf "Handles read %.0f, %d by Process" reading.handles current.HandleCount)
            check (near reading.privateMB (float current.PrivateMemorySize64/1048576.0) 4.0) (sprintf "Private memory read %.1f MB, %d bytes by Process" reading.privateMB current.PrivateMemorySize64)
            // Physical memory is Task Manager's Memory column, the private working set: some of
            // the working set, without the libraries shared with other processes that made the
            // whole of it larger than private memory.
            let figures = ProcessFigures.Read()
            check (figures.PrivateWorkingSet>0L && figures.PrivateWorkingSet<figures.WorkingSet)
                  (sprintf "The private working set read %d of a working set of %d" figures.PrivateWorkingSet figures.WorkingSet)
            check (reading.physicalMB>1.0f && float reading.physicalMB<float current.WorkingSet64/1048576.0 && reading.physicalMB<=reading.privateMB*1.05f)
                  (sprintf "Physical memory read %.1f MB, with %.1f MB private and a working set of %d bytes" reading.physicalMB reading.privateMB current.WorkingSet64)
        // A reading costs about a millisecond, a tenth of what Process's figures did.
        // AltCover instruments Win32.dll's working-set/memory-map loops, so allow headroom under coverage.
        do
            let clock = ResourceMonitor.CpuClock()
            ResourceMonitor.readWith clock (1,1) |> ignore
            let watch = Diagnostics.Stopwatch.StartNew()
            for _ in 1..20 do ResourceMonitor.readWith clock (1,1) |> ignore
            let limitMs = if TestInit.isCoverage then 25.0 else 5.0
            check (watch.Elapsed.TotalMilliseconds/20.0 < limitMs) (sprintf "A resource reading took %.1f ms" (watch.Elapsed.TotalMilliseconds/20.0))
        // Event hooks are counted while they last, those heard from everywhere apart.
        let os = OS()
        let hooks,desktop = ResourceCounters.hookCount(),ResourceCounters.globalHookCount()
        let everywhere = os.setWinEventHook(WinEvent.EVENT_SYSTEM_FOREGROUND,WinEvent.EVENT_SYSTEM_FOREGROUND,(fun _ _ _ _ _ _ _ -> ()),0,0)
        let own = os.setWinEventHook(WinEvent.EVENT_SYSTEM_FOREGROUND,WinEvent.EVENT_SYSTEM_FOREGROUND,(fun _ _ _ _ _ _ _ -> ()),Diagnostics.Process.GetCurrentProcess().Id,0)
        check (ResourceCounters.hookCount()=hooks+2 && ResourceCounters.globalHookCount()=desktop+1) "Event hooks were not counted"
        everywhere.Dispose(); everywhere.Dispose(); own.Dispose()
        check (ResourceCounters.hookCount()=hooks && ResourceCounters.globalHookCount()=desktop) "Removed event hooks were still counted"
        let moved,named = WinEvent.EVENT_OBJECT_LOCATIONCHANGE,WinEvent.EVENT_OBJECT_NAMECHANGE
        let hidden = WinEvent.EVENT_OBJECT_HIDE
        let events = [named;hidden;moved;named]
        check (WinEventRanges.ofEvents events=[hidden,hidden; moved,named]) "Hook ranges included gaps or repeated events"
        use target = new System.Windows.Forms.Form()
        use other = new System.Windows.Forms.Form()
        let hwnd,otherHwnd = target.Handle,other.Handle
        let received = ResizeArray<WinEvent>()
        use subscription = (os.windowFromHwnd hwnd).setWinEventHooks events received.Add
        check (ResourceCounters.hookCount()=hooks+2 && ResourceCounters.globalHookCount()=desktop)
              "Adjacent events did not share a window-scoped hook"
        NotifyWinEvent(int named,otherHwnd,0,0)
        NotifyWinEvent(int named,hwnd,-4,0)
        NotifyWinEvent(int moved,hwnd,0,0)
        NotifyWinEvent(int named,hwnd,0,0)
        let wait = Diagnostics.Stopwatch.StartNew()
        while received.Count<2 && wait.ElapsedMilliseconds<2000L do
            System.Windows.Forms.Application.DoEvents()
            Thread.Sleep(5)
        check (List.ofSeq received=[moved;named]) (sprintf "Merged hook changed event identity, order or scope: %A" received)
        subscription.Dispose()
        check (ResourceCounters.hookCount()=hooks) "Merged hooks survived disposal"
        let shared = ThreadWindowEvents(InvokerService.invoker :> IDispatcher)
        let source = (os.windowFromHwnd hwnd).eventSource
        let routed = ResizeArray<IntPtr * WinEvent>()
        use first = shared.subscribe(source,hwnd,fun e -> routed.Add(hwnd,e))
        use second = shared.subscribe(source,otherHwnd,fun e -> routed.Add(otherHwnd,e))
        check (ResourceCounters.hookCount()=hooks+1) "Same-thread windows registered duplicate location hooks"
        let awaitCount count =
            wait.Restart()
            while routed.Count<count && wait.ElapsedMilliseconds<2000L do
                System.Windows.Forms.Application.DoEvents()
                Thread.Sleep(5)
        NotifyWinEvent(int moved,otherHwnd,-4,0)
        NotifyWinEvent(int moved,hwnd,0,0)
        NotifyWinEvent(int named,otherHwnd,0,0)
        awaitCount 2
        check (List.ofSeq routed=[hwnd,moved;otherHwnd,named]) "Shared hook crossed window or object boundaries"
        first.Dispose()
        first.Dispose()
        NotifyWinEvent(int moved,hwnd,0,0)
        NotifyWinEvent(int moved,otherHwnd,0,0)
        awaitCount 3
        check (List.ofSeq routed=[hwnd,moved;otherHwnd,named;otherHwnd,moved]) "Removing a window broke its sibling's hook"
        use replacement = shared.subscribe(source,otherHwnd,fun e -> routed.Add(otherHwnd,e))
        second.Dispose()
        NotifyWinEvent(int named,otherHwnd,0,0)
        awaitCount 4
        check (routed.Count=4 && routed.[3]=(otherHwnd,named)) "Removing an old group lost the new group's subscription"
        replacement.Dispose()
        check (ResourceCounters.hookCount()=hooks) "Last subscriber left its thread hook installed"
        use floating = new System.Windows.Forms.Form(Owner=target)
        let floatingHwnd = floating.Handle
        let barSource = fst source,0
        routed.Clear()
        use watchA = shared.subscribe(barSource,hwnd,fun e -> routed.Add(hwnd,e))
        use watchB = shared.subscribe(barSource,otherHwnd,fun e -> routed.Add(otherHwnd,e))
        check (ResourceCounters.hookCount()=hooks+1) "Floating bar moves registered multiple hooks for one process"
        NotifyWinEvent(int moved,hwnd,0,0)
        NotifyWinEvent(int named,floatingHwnd,0,0)
        NotifyWinEvent(int moved,floatingHwnd,0,0)
        awaitCount 1
        check (List.ofSeq routed=[hwnd,moved]) "An unrelated group received a floating bar move"
        watchA.Dispose()
        floating.Owner <- other
        NotifyWinEvent(int moved,floatingHwnd,0,0)
        awaitCount 2
        check (List.ofSeq routed=[hwnd,moved;otherHwnd,moved]) "Floating bar move did not follow its owner"
        watchB.Dispose()
        check (ResourceCounters.hookCount()=hooks) "Last group left its floating bar hook installed"
    printfn "PASS:startup ownership, singleton, transactional shortcuts, workspace recovery and regex timeout, private diagnostics, single-flight cancellation, DPI geometry and cloaked windows inside an input-synchronous call and the switcher, console windows heard from their conhost."

TestInit.run main
