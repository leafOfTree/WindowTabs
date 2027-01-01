#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Threading
open System.Windows.Forms
open Bemo
open Bemo.Json

let check condition message = if not condition then failwith message
/// Checks the state it saw rather than asking again, which can catch a later change.
let pumpUntil description predicate =
    let timeoutMs = if TestInit.isCoverage then 20000L else 5000L
    let clock = Diagnostics.Stopwatch.StartNew()
    let mutable satisfied = predicate()
    while not satisfied && clock.ElapsedMilliseconds < timeoutMs do
        Application.DoEvents()
        Thread.Sleep(5)
        satisfied <- predicate()
    check satisfied description
/// As pumpUntil, with the state seen at the timeout in the message, for a wait that fails only now and then.
let pumpUntilShowing description (state:unit -> string) predicate =
    try pumpUntil description predicate
    with error -> raise (Exception(sprintf "%s: %s" description (state()), error))

let checkSnapDispatch() =
    let queued = SnapShortcut.message + 1
    let received = ResizeArray<int>()
    use proxy =
        { new Form() with
            override this.WndProc(message) =
                if message.Msg=queued || message.Msg=SnapShortcut.message then received.Add message.Msg
                else base.WndProc(&message) }
    use app = new Form(Owner=proxy)
    let owner,hwnd = proxy.Handle,app.Handle
    TaskbarProxies.add owner
    try
        WinUserApi.PostMessage(owner,queued,IntPtr.Zero,IntPtr.Zero) |> ignore
        let sender = Thread(ThreadStart(fun () -> TaskbarProxies.prepareSnap hwnd))
        sender.Start()
        // Join on an STA can pump sent messages, hiding a blocking send.
        check (SpinWait.SpinUntil((fun () -> not sender.IsAlive),2000)) "Snap blocked the input thread"
        pumpUntil "Snap did not reach the preview owner" (fun () -> received.Count>=2)
        check (received.[0]=SnapShortcut.message) "Snap waited behind ordinary queued messages"
    finally TaskbarProxies.remove owner

let main() =
    checkSnapDispatch()
    let burst = TemplateAttention()
    let noisy,quiet = IntPtr(41),IntPtr(42)
    burst.Start noisy
    burst.Start quiet
    check (burst.Suppress(noisy,0L)) "A startup pulse escaped"
    burst.Finish 501L
    check (not (burst.Suppress(quiet,502L))) "A new alert on a quiet startup tab was suppressed"
    for at in [613L;1667L;2730L;3792L;4855L] do
        check (burst.Suppress(noisy,at)) "The startup flash sequence resumed after the batch ended"
    check (not (burst.Suppress(noisy,5918L))) "A repeating alert was muted indefinitely"
    burst.Start noisy
    burst.Suppress(noisy,6000L) |> ignore
    burst.Finish 6100L
    check (not (burst.Suppress(noisy,8000L))) "A separate alert after a quiet interval was lost"
    do
        let area = Rect(Pt(-800,20),Sz(800,600))
        let over x y = TitleBarHover.contains (Dpi.scaleAt 144) area (Pt(x,y))
        check (over -400 60 && not (over -400 68) && not (over -100 40)) "Title hover ignored DPI or included caption buttons"
        let changes = ResizeArray<IntPtr>()
        let hover = TitleBarHover.Tracker(changes.Add)
        hover.move 1n
        check (List.ofSeq changes=[1n]) "Entering a title bar did not reveal tabs immediately"
        hover.move 1n
        hover.move 2n
        hover.move 0n
        check (List.ofSeq changes=[1n;2n;0n]) "Caption moves repeated or missed a hover transition"
    check (SwitchActivation.shouldRetry 1n 2n 1n) "An unchanged foreground should allow one switcher retry"
    check (not(SwitchActivation.shouldRetry 1n 2n 2n)) "A completed activation must not be repeated"
    check (not(SwitchActivation.shouldRetry 1n 2n 3n)) "A switcher retry must not steal focus from another window"
    check ((GroupSnapshot.mergeOrder (List2([1n;2n])) (List2([1n])) ((=) 2n)).list = [1n;2n])
          "An earlier tab's order update hid a pending optimistic add"
    check ((GroupSnapshot.mergeOrder (List2([1n;2n])) (List2([1n])) (fun _ -> false)).list = [1n])
          "A non-pending tab survived an authoritative order update"
    check ((GroupSnapshot.mergeOrder (List2([1n;2n])) (List2([2n;1n])) ((=) 2n)).list = [2n;1n])
          "Merging pending adds duplicated a tab already in the group's order"
    let press = POINT(100,100)
    check (BrowserTabDrag.moved press (POINT(450,200))) "A completed browser drag lost its displacement"
    check (not (BrowserTabDrag.moved press press)) "A browser click looked like a drag"
    let browserDrag = Program.DiscoveryEvents.isBrowserTearOff "Chrome_WidgetWin_1" (IntPtr 2)
    check (browserDrag (IntPtr 1) IntPtr.Zero) "Dragging from a Chromium window lost the tear-off"
    check (not (browserDrag IntPtr.Zero IntPtr.Zero)) "An ordinary browser window looked like a tear-off"
    // Explorer windows 1 and 3 are on desktop 1, window 4 on desktop 2; window 5's desktop is unknown.
    let desk1, desk2 = Guid.NewGuid(), Guid.NewGuid()
    let pathOf (hwnd:IntPtr) = if hwnd = IntPtr(2) then "chrome.exe" else "explorer.exe"
    let deskOf (hwnd:IntPtr) =
        match hwnd.ToInt32() with 1 | 2 | 3 -> Some desk1 | 4 -> Some desk2 | _ -> None
    let chromeGroup, explorerGroup = List2([IntPtr(2)]), List2([IntPtr(1)])
    let pickFrom groups (hwnd:int) = AutoGroup.pick true id (fun _ -> AutoGroup.Automatic) pathOf deskOf (List2(groups)) (IntPtr(hwnd))
    let picked expected result = match result with Some g -> obj.ReferenceEquals(g, expected) | None -> false
    let handMade = List2([IntPtr(1);IntPtr(2)])
    let otherManual = List2([IntPtr(6)])
    let detached,another = List2([7n]),List2([8n])
    let kind group =
        if obj.ReferenceEquals(group,explorerGroup) then AutoGroup.Automatic
        elif obj.ReferenceEquals(group,detached) || obj.ReferenceEquals(group,another) then AutoGroup.Detached
        else AutoGroup.Manual
    let handPick fresh groups (hwnd:int) =
        AutoGroup.pick fresh id kind pathOf
            (fun w -> if List.contains w [6n;7n;8n] then Some desk1 else deskOf w) (List2(groups)) (IntPtr(hwnd))
    check (picked explorerGroup (handPick true [handMade; explorerGroup] 3))
          "Auto-grouping put a new window into a group made by hand ahead of its app's own group"
    check (picked handMade (handPick true [handMade] 3)) "A new window missed its only manual group"
    check (handPick true [handMade; otherManual] 3 = None) "A new window chose between two manual groups"
    check (picked detached (handPick true [handMade;detached] 3))
          "The detached tab did not start its own automatic group ahead of the original mixed group"
    check (picked explorerGroup (handPick true [detached;handMade;explorerGroup] 3))
          "A detached tab took a new window away from an existing automatic group"
    check (picked detached (handPick true [handMade;detached;another] 3) &&
           picked another (handPick true [another;handMade;detached] 3))
          "The most recently used detached tab did not start the automatic group"
    check (handPick false [detached] 3=None && handPick true [detached] 4=None)
          "An existing window or one on another desktop reclaimed a detached tab"
    check (handPick false [handMade] 3 = None) "Regrouping moved an existing window into a manual group"
    check (handPick true [handMade] 4 = None && handPick true [handMade] 5 = None)
          "A new window followed a manual group without a shared desktop"
    check (pickFrom [chromeGroup; explorerGroup] 4 = None) "Auto-grouping joined a window to a group on another virtual desktop"
    check (picked explorerGroup (pickFrom [chromeGroup; explorerGroup] 3)) "Auto-grouping missed a group on the same virtual desktop"
    let installedPath hwnd = if hwnd=IntPtr(1) then @"C:\Windows\explorer.exe" else @"D:\Updated\EXPLORER.exe"
    check (picked explorerGroup (AutoGroup.pick true id (fun _ -> AutoGroup.Automatic) installedPath deskOf (List2([explorerGroup])) (IntPtr(3))))
          "Same-name executables in different directories did not share an automatic group"
    check (pickFrom [chromeGroup; explorerGroup] 5=None) "An unresolved new window joined another desktop's taskbar group"
    let unknownGroup = List2([IntPtr(5)])
    check (pickFrom [unknownGroup] 4=None) "A known desktop matched an unresolved target group"
    // Closing a virtual desktop moves its windows to the next one: two automatic groups of one
    // program that end up together become one, the smaller joining the larger.
    let groupsOf = [ "big",("brave",Some desk1,3); "small",("brave",Some desk1,1); "away",("brave",Some desk2,2)
                     "other",("explorer",Some desk1,2); "unknown",("brave",None,1) ] |> Map.ofList
    let merge name others =
        AutoGroup.mergePair (fun g -> let _,_,n = groupsOf.[g] in n) (fun g -> let app,_,_ = groupsOf.[g] in Some app)
                            (fun g -> let _,desk,_ = groupsOf.[g] in desk) name others
    check (merge "small" ["away";"other";"big"]=Some("big","small") && merge "big" ["small"]=Some("big","small"))
          "Two automatic groups of one program on one virtual desktop stayed apart"
    check (merge "away" ["big";"small";"other"]=None && merge "unknown" ["big"]=None && merge "big" ["unknown";"away"]=None)
          "Automatic groups merged across virtual desktops, programs, or with an unknown desktop"
    check (pickFrom [unknownGroup] 5=None) "Two unresolved windows were assumed to share a desktop"
    Application.EnableVisualStyles()
    let directory = Path.Combine(__SOURCE_DIRECTORY__, "Debug", "groups-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(directory) |> ignore
    let previousDirectory = Environment.CurrentDirectory
    Environment.CurrentDirectory <- directory
    try
        use settings = new Settings(true)
        let api = settings :> ISettings
        api.setValue("enableCtrlNumberHotKey", box false)
        api.setValue("autoHideMode", box "Never")
        let mouse = Event<int * IntPtr>()
        let autoGroupingOn = ref false
        let mutable workspaceWindows = List2<IntPtr>()
        let mutable overrides : Map<IntPtr,TabColorChoice> = Map.empty
        let mutable iconLayouts : Map<IntPtr,TabIconLayout> = Map.empty
        let mutable icons : Map<IntPtr,string> = Map.empty
        let mutable moveSelection = []
        let mutable colourSaves,iconSaves = 0,0
        Services.register(DispatchedFilterService(FilterService(),InvokerService.invoker :> IDispatcher) :> IFilterService)
        Services.register<IProgram>({new IProgram with
            member _.version = "test"
            member _.isFirstRun = false
            member _.refresh() = ()
            member _.regroupApplications _ = ()
            member _.shutdown() = ()
            member _.setWindowNameOverride _ = ()
            member _.getWindowNameOverride _ = None
            member _.getTabIconLayout hwnd = defaultArg (iconLayouts.TryFind hwnd) TabIconLayout.CustomMain
            member _.setTabIconLayouts(windows,value) =
                for hwnd in windows do iconLayouts <- iconLayouts.Add(hwnd,value)
            member _.getTabIcon hwnd = icons.TryFind hwnd
            member _.setTabIcons(windows,value) =
                iconSaves <- iconSaves+1
                for hwnd in windows do icons <- icons.Change(hwnd,fun _ -> value)
            member _.getTabColorOverride hwnd = overrides.TryFind hwnd
            member _.setTabColorOverrides changes =
                colourSaves <- colourSaves+1
                for hwnd,value in changes do overrides <- overrides.Change(hwnd,fun _ -> value)
            member _.getTabColor(hwnd,_) = overrides.TryFind hwnd
            member _.getTabColors(hwnds,_) = hwnds |> List.map overrides.TryFind
            member _.getGroupColor _ = None
            member _.setGroupColor _ = ()
            member _.canKeepGroupColor _ = false
            member _.handMadeGroups() = []
            member _.ungroupHandMade _ = ()
            member _.groupIcon _ = None
            member _.setGroupIcon(_,_) = ()
            member _.appWindows = workspaceWindows
            member _.autoGroupingForApp _ = { selected=autoGroupingOn.Value; editable=true }
            member _.setAutoGroupingEnabled _ _ = ()
            member _.tabAppearanceInfo = ThemeService.currentAppearance()
            member _.setHotKey _ _ = true
            member self.tabMenuState path = TabMenuState.read self Services.filter path
            member _.getHotKey _ = 0
            member _.newTab _ = ()
            member _.activateWindow _ = ()
            member _.suspendTabMonitoring() = ()
            member _.resumeTabMonitoring() = ()
            member _.llMouse = mouse.Publish
            member _.windowCandidates _ = []
            member _.switchGroupWindows _ = ()
            member _.toggleSearch _ = ()
            member _.saveGroupTemplate _ = ()
            member _.openGroupTemplate _ = ()
            member _.editGroupTemplate _ = ()
            member _.saveWorkspace() = ()
            member _.restoreWorkspace() = ()
            member _.restoreWorkspaceNamed _ = ()
            member _.moveTabTargets windows = moveSelection <- windows; []
            member _.detachTab _ = ()
            member _.editGroups _ = ()
            member _.windowShortcuts() = []
            member _.setWindowShortcut _ = true
            member _.customCommands() = []
            member _.saveCustomCommand _ = true
            member _.deleteCustomCommand _ = ()
            member _.groupShortcuts() = []
            member _.setGroupShortcut _ = true
            member _.shortcutHolder _ = None})
        let mutable simulatedForeground : IntPtr option = None
        let desktop = Desktop({new IDesktopNotification with
                                member _.dragDrop _ = ()
                                member _.dragEnd _ = ()}, api, InvokerService.invoker :> IDispatcher,
                              taskbarPlugin=(fun () -> SuperBarPlugin((fun hwnd -> Services.get<WindowGroup>().canShareInput hwnd),
                                  desktopOf=(fun _ -> Some desk1),placeDesktop=(fun _ -> true),
                                  getForeground=(fun () -> simulatedForeground |> Option.defaultWith WinUserApi.GetForegroundWindow)) :> IPlugin))
        let desktopApi = desktop :> IDesktop
        let dragTargetFor hwnd =
            let field = typeof<DragDropController>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                        |> Array.find(fun field -> field.FieldType=typeof<Cell<Map2<IntPtr,IDragDropTarget>>>)
            let targets = field.GetValue(Services.dragDrop) :?> Cell<Map2<IntPtr,IDragDropTarget>>
            targets.value.find hwnd
        let baselineHooks = ResourceCounters.globalHookCount()
        let source = desktopApi.createGroup(false) :?> GroupInfo
        let target = desktopApi.createGroup(false) :?> GroupInfo
        let combined = desktopApi.createGroup(true) :?> GroupInfo
        check (ResourceCounters.globalHookCount()=baselineHooks+1) "Groups did not share one foreground hook"
        let onGroup (info:GroupInfo) action =
            let mutable result = None
            info.invokeGroup(fun () ->
                result <- Some(try Choice1Of2(action info.group) with error -> Choice2Of2 error))
            pumpUntil "Group dispatcher did not complete" (fun () -> result.IsSome)
            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
        // At startup the wallpaper can finish after a group takes its snapshot
        // but before its strip subscribes. No second theme change should be needed.
        if not SystemInformation.HighContrast then
            let before = api.appearance
            use bitmap = new Drawing.Bitmap(8,8)
            let bounds = Drawing.Rectangle(0,0,8,8)
            let picture = GlassWallpaper.FromImage(bounds,bounds,WallpaperPosition.Fill,Drawing.Color.Black,bitmap)
            use ready = new ManualResetEventSlim(false)
            let read (token:CancellationToken) = ready.Wait(token); Some picture
            let dispatcher = InvokerService.invoker :> IDispatcher
            use monitor = ThemeService.startMonitoring dispatcher read
            api.updateAppearance(PaletteEditing.chooseTheme (ThemeService.isDarkFor before) "frosted-glass")
            let late = GroupInfo(false,api,dispatcher)
            try
                let cold = onGroup late (fun group -> group.tabAppearance.tabEffects)
                check (cold.fill=SolidFill && cold.glassLayer.IsNone) "Expected a cold glass snapshot"
                ready.Set()
                pumpUntil "Wallpaper did not finish before strip setup" (fun () ->
                    ThemeService.currentAppearance().tabEffects.glassLayer.IsSome)
                let first = onGroup late (fun group ->
                    TabStripDecorator(group) |> ignore
                    group.tabAppearance.tabEffects)
                check (first.glassLayer |> Option.exists (fun layer -> layer.wallpaper=picture))
                      "A group missed the wallpaper notification before strip setup"
            finally
                ready.Set()
                (late :> IGroup).destroy()
                pumpUntil "Delayed glass group did not exit" (fun () -> late.isExited)
                api.updateAppearance(fun _ -> before)
        // Discovery and a retiring source can both see focus changes with no tabs.
        for info in [source;combined] do
            onGroup info (fun group ->
                let previous = group.foreground
                group.foreground <- if previous=IntPtr.Zero then 1n else IntPtr.Zero
                check (group.foreground<>previous && group.zorder.value.isEmpty) "Empty group missed the foreground event"
                group.foreground <- previous)
        // The setting reaches every group at once and new ones start with it; a group's menu choice
        // holds until the setting changes again.
        let iconOnly info = onGroup info (fun group -> group.ts.isIconOnly)
        check (not(iconOnly source)) "Missing icons-only setting hid tab titles"
        check (not (api.getValue("borderIncludesTabs") :?> bool)) "Including tabs should be opt-in"
        api.setValue("borderIncludesTabs",box true)
        api.setValue("showGroupBorders",box true)
        api.setValue("keepInactiveOffScreen",box true)
        api.setValue("showIconsOnly",box true)
        settings.Flush() |> ignore
        settings.clearCaches()
        check (api.getValue("showGroupBorders") :?> bool) "Group borders did not survive reload"
        check (api.getValue("borderIncludesTabs") :?> bool) "Including tabs did not survive reload"
        api.setValue("borderIncludesTabs",box false)
        pumpUntil "Existing group missed the global border preference" (fun () -> onGroup source (fun group -> group.groupBordersEnabled))
        check (api.getValue("showIconsOnly") :?> bool) "Icons-only setting did not survive reload"
        pumpUntil "Showing icons only did not reach an existing group" (fun () -> iconOnly source)
        let iconDefaults = desktopApi.createGroup(false) :?> GroupInfo
        try
            check (onGroup iconDefaults (fun group -> group.transparentMode)) "New group missed off-screen placement after reload"
            api.setValue("keepInactiveOffScreen",box false)
            pumpUntil "The global switch did not restore shared frames" (fun () ->
                onGroup iconDefaults (fun group -> not group.transparentMode))
            check (onGroup iconDefaults (fun group -> group.groupBordersEnabled && group.borderStyle.width=2)) "New groups should inherit 2 px borders"
            let custom = {visibility=None;width=6;radius=14;includeTabs=true;activeOnly=true;opacity=83;color=Theme.parseTabColor "#884CF2"}
            onGroup iconDefaults (fun group -> group.run(SetGroupBorderWidth 5))
            api.setValue("groupBorderStyle",box custom)
            settings.Flush() |> ignore
            settings.clearCaches()
            check ((api.getValue "groupBorderStyle" :?> GroupBorderStyle)=custom) "The global border style did not survive reload"
            pumpUntil "The default border did not reach an existing group" (fun () -> onGroup source (fun group -> group.borderStyle=custom))
            check (onGroup iconDefaults (fun group -> group.borderStyle.width=5)) "Global edits replaced an override"
            onGroup iconDefaults (fun group -> group.run UseGlobalBorder)
            check (onGroup iconDefaults (fun group -> group.borderStyle=custom && group.tabLayout.border.IsNone)) "Returning to global style left an override"
            api.setValue("groupBorderStyle",box GroupBorderStyle.Default)
            api.setValue("showGroupBorders",box false)
            check (iconOnly iconDefaults) "New group ignored the icons-only setting"
            onGroup iconDefaults (fun group -> group.ts.isIconOnly <- false)
            check (not(iconOnly iconDefaults)) "Group could not show titles over the setting"
            check (iconOnly source) "One group's menu choice changed another group"
            api.setValue("showIconsOnly",box false)
            pumpUntil "Showing titles did not reach every group" (fun () -> not(iconOnly source) && not(iconOnly iconDefaults))
            onGroup iconDefaults (fun group -> group.ts.isIconOnly <- true)
            check (iconOnly iconDefaults) "Group could not hide titles over the setting"
            api.setValue("showIconsOnly",box true)
            api.setValue("showIconsOnly",box false)
            check (iconOnly iconDefaults) "Changing the default replaced the icons choice"
            onGroup iconDefaults (fun group -> group.run UseGlobalIcons)
            check (not(iconOnly iconDefaults)) "Reset did not show titles again"
            let titleDefaults = desktopApi.createGroup(false) :?> GroupInfo
            try
                check (not(iconOnly titleDefaults)) "New group ignored the restored title setting"
            finally
                (titleDefaults :> IGroup).destroy()
                pumpUntil "Title-default fixture did not exit" (fun () -> titleDefaults.isExited)
        finally
            api.setValue("showIconsOnly",box false)
            pumpUntil "Showing titles did not reach the source group" (fun () -> not(iconOnly source))
            (iconDefaults :> IGroup).destroy()
            pumpUntil "Icon-default fixture did not exit" (fun () -> iconDefaults.isExited)
        let nativeOrder info = onGroup info (fun group -> group.lorder.list)
        let publicOrder (info:GroupInfo) = (info :> IGroup).windows.list
        // Exercise the real menu and its deferred command on the owning group's STA.
        do
            use first = new Form(Text="Reports & notes",ShowInTaskbar=false,Size=Drawing.Size(720,440))
            use second = new Form(Text="Other folder",ShowInTaskbar=false,Size=first.Size)
            first.Show()
            second.Show()
            let a,b = first.Handle,second.Handle
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            let run action = onGroup fixture action
            let count() = run (fun g -> g.ts.tabSprites.count)
            let menuOf() =
                OS().windowsInZorder.list |> List.tryPick(fun window ->
                    match Control.FromHandle(window.hwnd) with
                    | :? ThemedContextMenu as menu when menu.Visible -> Some menu
                    | _ -> None)
                |> Option.defaultWith(fun () -> failwith "Right-click did not open the tab menu")
            let hitsOn (g:WindowGroup) hwnd part =
                let strip = g.ts
                let tab = Tab(defaultArg hwnd g.topWindow)
                let row = strip.rowTab tab
                let y = row.y-strip.bounds.y+row.height/2
                if part=TabClose then
                    let over = IntPtr((y <<< 16) ||| (row.x-strip.bounds.x+row.width/2))
                    WinUserApi.SendMessage(strip.hwnd,WindowMessages.WM_MOUSEMOVE,IntPtr.Zero,over) |> ignore
                let hits =
                    [row.x-strip.bounds.x..row.right-strip.bounds.x-1]
                    |> List.filter(fun x -> strip.tryHit(Pt(x,y))=Some(tab,part))
                row,(hits |> List.map(fun x -> IntPtr((y <<< 16) ||| x)))
            let pointsOn g hwnd part =
                let row,hits = hitsOn g hwnd part
                check (not hits.IsEmpty) (sprintf "No %A on stacked tab %A" part row)
                hits
            let clickOn hwnd part =
                run (fun g ->
                    let hits = pointsOn g hwnd part
                    let at = hits.[hits.Length/2]
                    for message in [WindowMessages.WM_MOUSEMOVE;WindowMessages.WM_LBUTTONDOWN;WindowMessages.WM_LBUTTONUP] do
                        WinUserApi.SendMessage(g.ts.hwnd,message,IntPtr.Zero,at) |> ignore)
            let click = clickOn None
            let titlePoint (strip:TabStrip) hwnd =
                let row = strip.rowTab(Tab hwnd)
                Pt(row.x-strip.bounds.x+row.width/2,row.y-strip.bounds.y+row.height/2)
            let titleReady (g:WindowGroup) hwnd = g.ts.tryHit(titlePoint g.ts hwnd)=Some(Tab hwnd,TabBackground)
            let separated (g:WindowGroup) = g.ts.tabSprites.count=2 && titleReady g a && titleReady g b
            let pressTab (g:WindowGroup) hwnd ctrl =
                let strip = g.ts
                let pt = titlePoint strip hwnd
                let x,y = pt.x,pt.y
                check (strip.tryHit(Pt(x,y))=Some(Tab hwnd,TabBackground)) "Target is not the visible tab title"
                let at = IntPtr((y <<< 16) ||| x)
                let send window message flags = WinUserApi.SendMessage(window,message,flags,at) |> ignore
                if ctrl then
                    let keys = IntPtr(MouseMessageKeyStateMask.MK_CONTROL)
                    send strip.hwnd WindowMessages.WM_LBUTTONDOWN keys
                    let capture = WinUserApi.GetCapture()
                    // A synthetic press can already have finished as a quick click.
                    send (if capture=IntPtr.Zero then strip.hwnd else capture) WindowMessages.WM_LBUTTONUP keys
                else
                    send strip.hwnd WindowMessages.WM_RBUTTONDOWN IntPtr.Zero
                    send strip.hwnd WindowMessages.WM_RBUTTONUP IntPtr.Zero
            let saveMenu name (menu:ToolStripDropDown) =
                use bitmap = new Drawing.Bitmap(menu.Width,menu.Height)
                menu.DrawToBitmap(bitmap,Drawing.Rectangle(Drawing.Point.Empty,bitmap.Size))
                bitmap.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","stack-context-"+name+".png"),Drawing.Imaging.ImageFormat.Png)
            let find label (items:ToolStripItemCollection) =
                let caption = Localization.tr label
                items |> Seq.cast<ToolStripItem>
                |> Seq.tryPick(function :? ToolStripMenuItem as item when item.Text=caption -> Some item | _ -> None)
                |> Option.defaultWith(fun () -> failwithf "Missing tab menu item: %s" caption)
            let withMenu hwnd choose =
                run (fun g ->
                    pressTab g hwnd false
                    let menu = menuOf()
                    try choose menu
                    finally
                        if menu.Visible then menu.Close())
            let stackMenu hwnd choose =
                withMenu hwnd (fun menu ->
                    let stack = find Strings.TabMenu.stack menu.Items
                    stack.ShowDropDown()
                    choose (fun label -> find label stack.DropDownItems))
            let visible() = run (fun g -> let (Tab hwnd) = g.ts.visibleTabs.Head in hwnd)
            let unstack() = stackMenu (visible()) (fun item ->
                let action = item Strings.TabMenu.unstack
                saveMenu "member" (action.Owner :?> ToolStripDropDown)
                action.PerformClick())
            let preference = api.getValue("language") :?> string
            try
                Localization.setPreference "zh"
                for hwnd in [a;b] do (fixture :> IGroup).addWindow(hwnd,false)
                pumpUntil "Stack fixture was not ready" (fun () -> count()=2 && run (fun g -> g.ts.visible && g.isPlacementIdle))
                run (fun g -> g.tabActivate(Tab a,true))
                pumpUntil "The first tab was not activated" (fun () -> run (fun g -> g.topWindow=a))
                let order = nativeOrder fixture
                stackMenu a (fun item ->
                    check (not (item Strings.TabMenu.stackSelected).Enabled && not (item Strings.TabMenu.addToStack).Enabled)
                          "A single tab could stack a selection or join a missing stack"
                    let byApp = item Strings.TabMenu.stackByApp
                    check (byApp.Enabled && not byApp.Checked) "Stack by app did not start at the global Off setting"
                    saveMenu "single" (byApp.Owner :?> ToolStripDropDown)
                    let popup = byApp.Owner
                    let local () = item Strings.TabMenu.stackThisApp
                    (local()).PerformClick()
                    check (popup.Visible && (local()).Checked && not (item Strings.TabMenu.stackByApp).Checked)
                          "Local stacking changed the group switch or closed the menu"
                    (local()).PerformClick()
                    check (popup.Visible && not (local()).Checked) "Local toggle failed to clear"
                    (item Strings.TabMenu.stackByApp).PerformClick()
                    check (popup.Visible && (item Strings.TabMenu.stackByApp).Checked && (item Strings.TabMenu.unstack).Enabled)
                          "Stack by app closed the submenu or failed to refresh its actions"
                    (item Strings.TabMenu.unstack).PerformClick()
                    check (not popup.Visible) "Dissolving the stack kept the menu open")
                pumpUntil "Dissolve did not separate the two tabs" (fun () -> run separated)
                stackMenu a (fun item ->
                    let popup = (item Strings.TabMenu.stackByApp).Owner
                    check (not (item Strings.TabMenu.unstack).Enabled && not (item Strings.TabMenu.stackByApp).Checked)
                          "Dissolve left stale actions when the menu reopened"
                    (item Strings.TabMenu.stackByApp).PerformClick()
                    check (popup.Visible && (item Strings.TabMenu.unstack).Enabled)
                          "Rechecking Stack by app did not restore the only stack")
                pumpUntil "Stack by app did not run from the real menu" (fun () -> count()=1)
                do
                    use arrival = new Form(Text="Same app, added later",ShowInTaskbar=false,Size=first.Size)
                    arrival.Show()
                    let arriving = arrival.Handle
                    (fixture :> IGroup).addWindow(arriving,false)
                    pumpUntil "A new same-app window missed the group's automatic stack" (fun () ->
                        run (fun g -> g.ts.stackGroups.Length=1 && g.ts.stackMembers(Tab arriving).Length=3 && g.isPlacementIdle))
                    (fixture :> IGroup).removeWindow arriving
                    pumpUntil "Removing the newcomer lost the group switch" (fun () ->
                        run (fun g -> g.ts.stackByApp && g.lorder.list=order && g.ts.visibleTabs.Length=1))
                    run (fun g -> g.tabActivate(Tab a,true))
                    pumpUntil "The original representative was not restored" (fun () -> visible()=a)
                stackMenu a (fun item ->
                    let byApp = item Strings.TabMenu.stackByApp
                    check (byApp.Enabled && byApp.Checked) "A folded stack disabled the group switch or lost its tick"
                    let inheritStyle = item (Strings.TabMenu.useGlobalValue Strings.Settings.stackAccordion)
                    let items = inheritStyle.Owner.Items
                    let at label = items.IndexOf(item label)
                    check (at Strings.TabMenu.removeFromStack=at Strings.TabMenu.addToStack+1)
                          "Adding and removing stack members were separated"
                    check (at Strings.TabMenu.unstack=at Strings.TabMenu.removeFromStack+2 &&
                           items.[at Strings.TabMenu.unstack-1] :? ToolStripSeparator)
                          "Dissolving a stack was grouped with single-tab actions"
                    let section = at Strings.TabMenu.unstack+1
                    check (items.[section] :? ToolStripSeparator && items.[section].Text=Localization.tr Strings.TabMenu.stackDisplay &&
                           at Strings.Settings.stackDropdown=section+1 && at Strings.Settings.stackAccordion=section+2 &&
                           items.[section+3] :? ToolStripSeparator && items.IndexOf(inheritStyle)=section+4 && items.Count=section+5)
                          "The stack display section had a duplicate divider or did not end in a separate global setting"
                    check inheritStyle.Checked "The stack did not start with the global style"
                    (item Strings.Settings.stackDropdown).PerformClick())
                pumpUntil "A local dropdown did not reach both members" (fun () ->
                    run (fun g -> g.ts.stackStyle(Tab b)=Some StackDropdown && g.ts.stackMode="Off"))
                click TabStack
                pumpUntil "A local dropdown opened horizontally" OpenMenus.any
                run (fun g ->
                    let badge() = (snd g.ts.tabSprites.head).displayInfo.stack
                    check (badge()=Some(DropdownHead(2,true))) "An open dropdown did not turn the count's chevron"
                    (menuOf()).Close()
                    check (badge()=Some(DropdownHead(2,false))) "Closing the dropdown left its chevron up")
                stackMenu a (fun item ->
                    check (item Strings.Settings.stackDropdown).Checked "The local dropdown tick was missing"
                    saveMenu "styles" ((item Strings.Settings.stackDropdown).Owner :?> ToolStripDropDown)
                    (item Strings.Settings.stackAccordion).PerformClick())
                pumpUntil "A stack could not switch back to an accordion" (fun () ->
                    run (fun g -> g.ts.stackStyle(Tab b)=Some StackAccordion))
                stackMenu a (fun item -> (item Strings.TabMenu.stackByApp).PerformClick())
                pumpUntil "The checked menu item could not turn off group stacking" (fun () ->
                    run (fun g -> separated g && g.ts.stackByAppChoice.IsNone && g.lorder.list=order))
                stackMenu b (fun item ->
                    let byApp = item Strings.TabMenu.stackByApp
                    check (byApp.Enabled && not byApp.Checked) "A neighbour showed the wrong group setting"
                    byApp.PerformClick())
                pumpUntil "Re-enabling app stacking lost the stack's local style" (fun () ->
                    run (fun g -> g.ts.stackStyle(Tab a)=Some StackAccordion))
                stackMenu a (fun item -> (item (Strings.TabMenu.useGlobalValue Strings.Settings.stackAccordion)).PerformClick())
                pumpUntil "The stack kept its explicit accordion" (fun () ->
                    run (fun g -> g.ts.stackStyle(Tab a)=Some FollowStackSetting))
                stackMenu a (fun item -> (item Strings.TabMenu.stackByApp).PerformClick())
                pumpUntil "Could not restore separate tabs after checking inheritance" (fun () -> run separated)
                run (fun g -> pressTab g a true; pressTab g b true)
                let batch label = withMenu b (fun menu -> (find label menu.Items).PerformClick())
                withMenu b (fun menu ->
                    let item label = find label menu.Items
                    check (not (item Strings.TabMenu.closeOthers).Enabled && not (item Strings.TabMenu.closeToRight).Enabled)
                          "An all-tab selection offered to close one of its members"
                    saveMenu "batch" menu
                    (item Strings.TabMenu.moveSelected).ShowDropDown()
                    check (moveSelection=order) "The move list received only the clicked tab")
                batch Strings.TabMenu.pinTab
                pumpUntil "Pin missed part of the selection" (fun () -> List.forall PinnedTabs.contains order)
                withMenu b (fun menu ->
                    check (not (find Strings.TabMenu.closeSelected menu.Items).Enabled) "A pinned selection could be closed"
                    (find Strings.TabMenu.unpinTab menu.Items).PerformClick())
                pumpUntil "Unpin missed part of the selection" (fun () -> List.forall (PinnedTabs.contains >> not) order)
                let colour label =
                    withMenu b (fun menu ->
                        let colors = find Strings.Settings.tabColors menu.Items
                        colors.ShowDropDown()
                        let names = colors.DropDownItems |> Seq.cast<ToolStripItem> |> Seq.map(fun item -> item.Text) |> set
                        check (not (names.Contains(Localization.tr Strings.Settings.rememberTabColor) ||
                                    names.Contains(Localization.tr Strings.Settings.rememberGroupColor))) "Batch colour exposed app or group changes"
                        (find label colors.DropDownItems).PerformClick())
                let beforeColour,beforeIcons = colourSaves,iconSaves
                colour Strings.Settings.tabColorNames.[3]
                check (colourSaves=beforeColour+1) "A batch colour saved once per tab"
                check (run (fun g -> order |> List.forall(fun h -> g.tabColor h=Some(PaletteColor 3)))) "A colour missed a selected window"
                colour Strings.Settings.tabColorNames.[3]
                pumpUntil "Choosing the checked colour again left overrides" (fun () -> overrides.IsEmpty)
                colour Strings.Settings.tabColorNames.[3]
                run (fun g -> g.setTabColor(a,Some(PaletteColor 5)))
                let show = ColorPicker.show
                let mutable preview = false
                try
                    ColorPicker.show <- fun _ _ paint finish ->
                        paint (FixedColor Drawing.Color.Gold)
                        preview <- order |> List.forall(fun h -> overrides.TryFind h=Some(CustomColor Drawing.Color.Gold))
                        finish false
                    colour Strings.Settings.customTabColor
                    pumpUntil "Custom colour preview did not reach all selected windows" (fun () -> preview)
                    check (run (fun g -> g.tabColor a=Some(PaletteColor 5) && g.tabColor b=Some(PaletteColor 3)))
                          "Cancel did not put back each tab's own colour"
                    let mutable applied = false
                    ColorPicker.show <- fun _ _ paint finish ->
                        paint (AccentToken AdaptiveAccent)
                        finish true
                        applied <- true
                    colour Strings.Settings.customTabColor
                    pumpUntil "The second custom picker did not run" (fun () -> applied)
                    check (run (fun g -> order |> List.forall(fun h -> g.tabColor h=Some(AccentColor AdaptiveAccent))))
                          "Applying a system colour to multiple tabs stored a fixed RGB"
                finally ColorPicker.show <- show
                colour Strings.Settings.clearTabColor
                pumpUntil "Clearing colour left a selected window tinted" (fun () -> overrides.IsEmpty)
                withMenu b (fun menu ->
                    let icon = find Strings.TabMenu.tabIcon menu.Items
                    icon.ShowDropDown()
                    let choices = find Strings.TabMenu.systemTabIcons icon.DropDownItems
                    choices.ShowDropDown()
                    choices.DropDownItems.[0].PerformClick())
                check (icons.Count=2 && icons.[a]=icons.[b] && iconSaves=beforeIcons+1) "An icon missed a selected tab or saved more than once"
                withMenu b (fun menu ->
                    let icon = find Strings.TabMenu.tabIcon menu.Items
                    icon.ShowDropDown()
                    (find Strings.TabMenu.customOnly icon.DropDownItems).PerformClick())
                // Layout actions run after the menu has closed.
                pumpUntilShowing "The icon layout did not follow the selected tabs" (fun () -> sprintf "%A" iconLayouts)
                    (fun () -> iconLayouts=Map.ofList [a,TabIconLayout.CustomOnly;b,TabIconLayout.CustomOnly])
                withMenu b (fun menu ->
                    let icon = find Strings.TabMenu.tabIcon menu.Items
                    icon.ShowDropDown()
                    (find Strings.TabMenu.restoreTabIcon icon.DropDownItems).PerformClick())
                check icons.IsEmpty "The selected icons did not reset together"
                // Right-clicking a neighbour must keep both its commands and the selection's scope.
                use neighbour = new Form(Text="Outside the selection",ShowInTaskbar=false,Size=first.Size)
                neighbour.Show()
                let outside = neighbour.Handle
                (fixture :> IGroup).addWindow(outside,false)
                pumpUntil "The unselected neighbour did not appear" (fun () -> count()=3 && run (fun g -> g.isPlacementIdle))
                withMenu outside (fun menu ->
                    let labels = menu.Items |> Seq.cast<ToolStripItem> |> Seq.map(fun item -> item.Text) |> set
                    check (not (labels.Contains(Localization.tr Strings.TabMenu.closeSelected))) "A right click on another tab targeted the selection"
                    let stack = find Strings.TabMenu.stack menu.Items
                    stack.ShowDropDown()
                    check (not (find Strings.TabMenu.stackSelected stack.DropDownItems).Enabled) "A neighbour borrowed the selection")
                batch Strings.TabMenu.closeOthers
                pumpUntil "Close others did not spare the selected windows" (fun () -> not (WinUserApi.IsWindow outside))
                check (WinUserApi.IsWindow a && WinUserApi.IsWindow b) "Close others closed a selected window"
                (fixture :> IGroup).removeWindow outside
                pumpUntil "The closed neighbour remained on the strip" (fun () -> count()=2)
                stackMenu b (fun item ->
                    let selected = item Strings.TabMenu.stackSelected
                    check (selected.Enabled && (item Strings.TabMenu.stackByApp).Enabled)
                        "Multi-select did not offer both manual stacking and the group switch"
                    check (not (item Strings.TabMenu.addSelectedToStack).Enabled && not (item Strings.TabMenu.removeSelectedFromStack).Enabled)
                        "Multi-select offered single-tab actions or a missing stack"
                    saveMenu "selection" (selected.Owner :?> ToolStripDropDown)
                    let popup = selected.Owner
                    selected.PerformClick()
                    check (not popup.Visible) "Stack selected kept the menu open")
                pumpUntil "A manual stack did not fold or selection was left active" (fun () -> count()=1)
                use third = new Form(Text="Third",ShowInTaskbar=false,Size=first.Size)
                third.Show()
                let c = third.Handle
                (fixture :> IGroup).addWindow(c,false)
                pumpUntil "A manual stack swallowed the next window" (fun () -> count()=2 && run (fun g -> g.isPlacementIdle))
                for enabled in [true;false] do
                    stackMenu c (fun item ->
                        let byApp = item Strings.TabMenu.stackByApp
                        check (byApp.Enabled && byApp.Checked<>enabled) "A lone eligible window could not change the group option"
                        byApp.PerformClick())
                    pumpUntil "The group switch altered a manually created stack" (fun () ->
                        run (fun g -> g.ts.stackByApp=enabled && g.ts.stackGroups=[List.map Tab order]))
                // Use the real press, capture and release on the hidden desktop. A folded
                // stack can show a different window from the one that determines its slot.
                let lead,last = order.Head,List.last order
                run (fun g ->
                    g.run(SetTabOrder [lead;c;last])
                    g.ts.setStackStyle(Tab lead,StackDropdown)
                    g.tabActivate(Tab last,true))
                pumpUntil "The manual stack did not show its second member" (fun () ->
                    run (fun g -> g.ts.visibleTabs=[Tab last;Tab c] && g.isPlacementIdle))
                // The unrelated window sits between the members in the saved order only.
                let checkCloseAfter label folded =
                    let mutable closed = []
                    let intercept (form:Form) = form.FormClosing.Subscribe(fun args ->
                        args.Cancel <- true
                        closed <- form.Handle::closed)
                    use _first = intercept first
                    use _second = intercept second
                    use _third = intercept third
                    let checkMenu tab enabled =
                        withMenu tab (fun menu ->
                            let close = find Strings.TabMenu.close menu.Items
                            close.ShowDropDown()
                            check ((find label close.DropDownItems).Enabled=enabled)
                                "Close after used the saved order for menu availability")
                    checkMenu c false
                    checkMenu last true
                    run (fun g ->
                        g.run(CloseTabsAfter c)
                        g.run(CloseTabsAfter last))
                    pumpUntil "Close after missed the visible neighbour" (fun () -> not closed.IsEmpty)
                    check (closed=[c]) "Close after targeted a member to the left or above"
                    if folded then
                        closed <- []
                        run (fun g -> g.run(CloseOtherTabs last))
                        pumpUntil "Close others missed the visible neighbour" (fun () -> not closed.IsEmpty)
                        check (closed=[c]) "Close others closed a hidden member of the selected stack"
                checkCloseAfter Strings.TabMenu.closeToRight true
                let beforeWheel = run (fun g ->
                    let dock = g.ts.dock
                    g.ts.dock <- TabDockRight
                    g.ts.setStackStyle(Tab lead,StackAccordion)
                    g.ts.toggleStack(Tab last)
                    dock)
                let turnWheel (delta:int) =
                    let point (g:WindowGroup) =
                        let row = g.ts.rowTab(Tab lead)
                        Pt(row.x+row.width/2,row.y+row.height/2)
                    pumpUntil "The wheel test missed the strip" (fun () ->
                        run (fun g -> g.isPlacementIdle && g.isPointInTs(point g)))
                    run (fun g -> g.postMouseLL(WindowMessages.WM_MOUSEWHEEL,point g,IntPtr(delta <<< 16)))
                let wheel delta expected =
                    turnWheel delta
                    pumpUntilShowing "The wheel missed the next visible tab"
                        (fun () -> run (fun g -> sprintf "delta %d, expected %A, active %A, strip %A, saved %A" delta expected g.topWindow g.ts.visibleTabs g.lorder.list))
                        (fun () -> run (fun g -> g.topWindow=expected))
                // The middle title is hittable before the column finishes growing.
                // The first right-click below targets the bottom row.
                pumpUntil "Wheel fixture did not show the expanded sidebar" (fun () ->
                    run (fun g -> g.ts.visibleTabs=[Tab lead;Tab last;Tab c] && g.topWindow=last &&
                                  g.ts.bounds.height>=g.ts.columnContentHeight && titleReady g last && titleReady g c))
                checkCloseAfter Strings.TabMenu.closeBelow false
                wheel 120 lead
                wheel -120 last
                wheel -120 c
                wheel -120 lead
                wheel 120 c
                wheel 120 last
                wheel -240 lead
                wheel 240 last
                let moveCurrent right moved saved visible =
                    let changed,active,order,row = run (fun g ->
                        let changed = g.moveCurrentTab(right)
                        changed,g.topWindow,g.lorder.list,g.ts.visibleTabs)
                    check (changed=moved && active=last && order=saved && row=List.map Tab visible)
                        (sprintf "Ctrl + scroll right=%b gave moved=%b, active=%A, saved=%A, strip=%A" right changed active order row)
                // The last member cannot move past its stack, even with a loose tab below it.
                moveCurrent true false [lead;c;last] [lead;last;c]
                moveCurrent false true [last;c;lead] [last;lead;c]
                moveCurrent false false [last;c;lead] [last;lead;c]
                moveCurrent true true [lead;c;last] [lead;last;c]
                run (fun g -> g.ts.toggleStack(Tab last))
                pumpUntil "The second member did not represent the folded accordion" (fun () ->
                    run (fun g -> g.ts.visibleTabs=[Tab last;Tab c] && titleReady g c))
                wheel 120 c
                wheel -120 last
                // A representative at the very end of the saved order can still move right.
                moveCurrent true true [c;lead;last] [c;last]
                moveCurrent true false [c;lead;last] [c;last]
                moveCurrent false true [lead;last;c] [last;c]
                run (fun g ->
                    g.run(SetTabOrder [lead;c;last])
                    g.ts.setStackStyle(Tab lead,StackDropdown)
                    g.ts.dock <- beforeWheel)
                wheel -120 c
                wheel 120 last
                check (run (fun g -> g.ts.visibleTabs=[Tab last;Tab c] && g.lorder.list=[lead;c;last] && not (OpenMenus.any())))
                      "Switching past a folded stack opened the menu or changed the saved order"
                for next,expected in [false,c;true,last] do
                    run (fun g -> g.switchWindow(next,true))
                    pumpUntil "Next/previous stepped into a hidden stack member" (fun () ->
                        run (fun g -> g.topWindow=expected && g.ts.visibleTabs=[Tab last;Tab c] && g.isPlacementIdle))
                moveCurrent true true [c;lead;last] [c;last]
                run (fun g ->
                    g.run(MoveTab(c,1))
                    check (g.lorder.list=[lead;last;c] && g.ts.visibleTabs=[Tab last;Tab c] &&
                           g.ts.stackStyle(Tab last)=Some StackDropdown && not (OpenMenus.any()))
                          "A loose tab stepped into the dropdown stack or changed its style"
                    g.run(SetTabOrder [lead;c;last]))
                let dragTo fromList offset grab part destination right cancel =
                    if fromList then clickOn (Some last) TabStack
                    run (fun g ->
                        let strip = g.ts
                        let mutable departed = ""
                        let controller =
                            DragDropController({new IDragDropParent with
                                                    member _.dragBegin() = ()
                                                    member _.dragDrop _ = departed <- "single window"
                                                    member _.dragEnd _ = ()},fun () -> true) :> IDragDrop
                        let decorator = Services.get<TabStripDecorator>()
                        controller.registerTarget(strip.hwnd,decorator)
                        for h in g.lorder.list do controller.registerLayoutTarget(h,decorator)
                        let current = g.lorder.list
                        let originalStack = strip.stackMembers(Tab grab)
                        let endTab = strip.rowTab(Tab (defaultArg destination grab))
                        let finish = Pt((if right then endTab.right-5 else endTab.left+5)+Dpi.scale offset,endTab.top+endTab.height/2)
                        let old = ServiceProvider.localServices.TryGetValue(typeof<IDragDrop>)
                        ServiceProvider.localServices.[typeof<IDragDrop>] <- controller
                        Services.registerLocal({new IBatchMove with
                            member _.drop(batch,slot,pt) =
                                departed <-
                                    if batch.members=[grab] && batch.stacks.IsEmpty && slot.IsNone then "one member"
                                    else sprintf "batch=%A slot=%A pt=%A" batch.members slot pt})
                        try
                            if fromList then
                                let menu = menuOf()
                                let row = menu.Items.[List.findIndex ((=) (Tab grab)) originalStack].Bounds
                                let move message x y =
                                    WinUserApi.SendMessage(menu.Handle,message,IntPtr(1),IntPtr((y <<< 16) ||| (x &&& 0xffff))) |> ignore
                                let x,y = row.Left+row.Width/2,row.Top+row.Height/2
                                move WindowMessages.WM_LBUTTONDOWN x y
                                let pressed = WinUserApi.GetCapture()
                                move WindowMessages.WM_MOUSEMOVE (x+10) y
                                check (menu.Visible && WinUserApi.GetCapture()=menu.Handle)
                                    (sprintf "The menu lost capture inside a row. Visible %b, menu %A, press %A, move %A" menu.Visible menu.Handle pressed (WinUserApi.GetCapture()))
                                move WindowMessages.WM_MOUSEMOVE (menu.Width+10) y
                                check (not menu.Visible && WinUserApi.GetCapture()<>menu.Handle) "The dropdown did not hand over its pressed row"
                            else
                                let starts = pointsOn g (Some grab) part
                                WinUserApi.SendMessage(strip.hwnd,WindowMessages.WM_LBUTTONDOWN,IntPtr(1),starts.[starts.Length/2]) |> ignore
                            let capture = WinUserApi.GetCapture()
                            check (capture<>IntPtr.Zero) (sprintf "The stack's %A did not take drag capture" part)
                            let send message point =
                                let pt = (OS().windowFromHwnd capture).ptToClient(point)
                                WinUserApi.SendMessage(capture,message,IntPtr.Zero,IntPtr((pt.y <<< 16) ||| (pt.x &&& 0xFFFF))) |> ignore
                            let before = DragRouting.windowsAt finish
                            if part<>TabStack && strip.visibleTabs.Length=3 then
                                let outside = finish.add(Pt(0,Dpi.scale 300))
                                send WindowMessages.WM_MOUSEMOVE outside
                                check (not (BatchDragWindows.isHidden lead && BatchDragWindows.isHidden last)) "A single member drag hid the entire stack"
                            let release = if destination.IsNone then finish.add(Pt(0,Dpi.scale 300)) else finish
                            send WindowMessages.WM_MOUSEMOVE release
                            let after = DragRouting.windowsAt release
                            check (g.lorder.list=current && strip.stackMembers(Tab grab)=originalStack)
                                  "Previewing a stack drag changed the real group"
                            if cancel then check (controller.cancelDrag()) "The stack drag did not cancel"
                            else send WindowMessages.WM_LBUTTONUP release
                            let expected = if destination.IsNone && not cancel then "one member" else ""
                            check (departed=expected) (sprintf "Unexpected stack transfer: %s strip=%A members=%A end=%A before=%A after=%A" departed strip.hwnd current endTab before after)
                        finally
                            ServiceProvider.localServices.Remove(typeof<IBatchMove>) |> ignore
                            match old with
                            | true,previous -> ServiceProvider.localServices.[typeof<IDragDrop>] <- previous
                            | _ -> ServiceProvider.localServices.Remove(typeof<IDragDrop>) |> ignore)
                let dragTowards = dragTo false 0
                let dragStack grab part = dragTowards grab part (Some c)
                let dragFromList = dragTo true 0
                let folded() = run (fun g -> WinUserApi.GetCapture()=IntPtr.Zero && g.lorder.list=[lead;c;last] && g.ts.visibleTabs=[Tab last;Tab c])
                dragFromList lead TabBackground (Some c) true true
                pumpUntil "Cancelling a dropdown drag activated or unstacked its hidden member" folded
                dragFromList lead TabBackground None true false
                pumpUntil "A dropdown transfer changed the stack before handoff" folded
                dragFromList lead TabBackground (Some c) true false
                pumpUntil "A hidden member could not leave a dropdown on its own" (fun () ->
                    run (fun g -> g.lorder.list=[last;c;lead] && not g.ts.hasStacks))
                run (fun g ->
                    g.run(SetTabOrder [lead;c;last])
                    check (g.ts.editStack(StackSelected [Tab lead;Tab last])) "Cannot restore the dropdown stack"
                    g.ts.setStackStyle(Tab lead,StackDropdown)
                    g.tabActivate(Tab last,true))
                pumpUntil "The dropdown did not return to its original slot" folded
                dragStack last TabBackground true true
                pumpUntil "Cancelling the stack drag changed its membership or order" (fun () ->
                    run (fun g -> WinUserApi.GetCapture()=IntPtr.Zero && g.lorder.list=[lead;c;last] && g.ts.visibleTabs=[Tab last;Tab c]))
                dragStack last TabStack true true
                pumpUntil "Dragging the folded badge opened its menu or changed the order on cancellation" (fun () ->
                    run (fun g -> WinUserApi.GetCapture()=IntPtr.Zero && not (OpenMenus.any()) && g.lorder.list=[lead;c;last]))
                dragStack last TabBackground true false
                pumpUntil "The folded stack did not move to the right as a unit" (fun () ->
                    publicOrder fixture=[c;lead;last] && run (fun g ->
                        g.lorder.list=[c;lead;last] && g.ts.visibleTabs=[Tab c;Tab last] && g.ts.stackStyle(Tab last)=Some StackDropdown))
                run (fun g ->
                    g.ts.setStackStyle(Tab last,StackAccordion)
                    g.ts.toggleStack(Tab last))
                pumpUntil "The moved stack did not open" (fun () ->
                    run (fun g -> g.ts.visibleTabs=[Tab c;Tab lead;Tab last] && titleReady g last))
                let expanded expected =
                    publicOrder fixture=expected && run (fun g ->
                        WinUserApi.GetCapture()=IntPtr.Zero && g.ts.visibleTabs=List.map Tab expected &&
                        g.ts.stackStyle(Tab lead)=Some StackAccordion && titleReady g lead && titleReady g last)
                dragTowards last TabBackground None false true
                pumpUntil "Cancelling an internal reorder changed the stack" (fun () -> expanded [c;lead;last])
                dragTowards last TabBackground None false false
                pumpUntil "A transfer preview changed the source before handoff" (fun () -> expanded [c;lead;last])
                dragTowards last TabBackground (Some lead) false false
                pumpUntil "Returning over the first member did not reorder inside the stack" (fun () -> expanded [c;last;lead])
                dragStack last TabStack false true
                pumpUntil "Cancelling a handle drag folded or moved the stack" (fun () -> expanded [c;last;lead])
                dragStack last TabStack false false
                pumpUntil "Dragging the new leading handle did not move the open stack intact" (fun () -> expanded [last;lead;c])
                dragTowards last TabIcon (Some lead) true false
                pumpUntil "The leading tab's icon moved the whole stack instead of reordering it" (fun () -> expanded [lead;last;c])
                dragStack last TabBackground true true
                pumpUntil "Cancelling a same-strip extraction changed the stack" (fun () -> expanded [lead;last;c])
                dragStack last TabBackground true false
                pumpUntil "Dropping beyond the stack did not free just the dragged member" (fun () ->
                    run (fun g -> g.lorder.list=[lead;c;last] && not g.ts.hasStacks))
                run (fun g ->
                    g.run(SetTabOrder [lead;last;c])
                    check (g.ts.editStack(StackSelected [Tab lead;Tab last])) "Cannot restore the stack after extraction"
                    g.ts.setStackStyle(Tab lead,StackAccordion)
                    g.ts.toggleStack(Tab lead))
                pumpUntil "The stack failed to reopen after extraction" (fun () -> expanded [lead;last;c])
                run (fun g -> check (g.ts.editStack(AddToStack([Tab c],Tab lead))) "Could not fill the row with one stack")
                pumpUntil "The three-member stack did not settle" (fun () -> expanded [lead;last;c])
                // Keep both runs open through a native drag in either direction.
                do
                    use fourth = new Form(Text="Fourth",ShowInTaskbar=false,Size=first.Size)
                    use fifth = new Form(Text="Fifth",ShowInTaskbar=false,Size=first.Size)
                    fourth.Show()
                    fifth.Show()
                    let d,e = fourth.Handle,fifth.Handle
                    for h in [d;e] do (fixture :> IGroup).addWindow(h,false)
                    pumpUntil "The second stack's windows did not arrive" (fun () -> run (fun g -> g.lorder.count=5 && g.isPlacementIdle))
                    run (fun g ->
                        g.run(SetTabOrder [lead;last;c;d;e])
                        check (g.ts.editStack(StackSelected [Tab d;Tab e])) "Could not set up a second stack"
                        g.ts.setStackStyle(Tab d,StackAccordion)
                        g.ts.toggleStack(Tab d))
                    // On the narrower right-hand stack the icon can cover the midpoint.
                    let both left right =
                        let order = left @ right
                        publicOrder fixture=order && run (fun g ->
                            g.ts.stackGroups=List.map (List.map Tab) [left;right] &&
                            g.ts.visibleTabs=List.map Tab order && g.isPlacementIdle &&
                            (g.ts.tryHit(titlePoint g.ts last) |> Option.exists(fun (t,part) -> t=Tab last && (part=TabIcon || part=TabBackground))) &&
                            WinUserApi.GetCapture()=IntPtr.Zero)
                    pumpUntil "Both accordion stacks did not open" (fun () -> both [lead;last;c] [d;e])
                    dragTowards last TabBackground (Some d) true true
                    pumpUntil "Cancelling a cross-stack drag changed membership" (fun () -> both [lead;last;c] [d;e])
                    dragTowards last TabBackground (Some d) true false
                    pumpUntil "The member did not land after the first target" (fun () -> both [lead;c] [d;last;e])
                    dragTowards last TabIcon (Some c) false false
                    pumpUntil "The member did not return before the second target" (fun () -> both [lead;last;c] [d;e])
                    for h in [d;e] do (fixture :> IGroup).removeWindow h
                    pumpUntil "The first stack did not survive removal of its neighbour" (fun () -> expanded [lead;last;c])
                dragTo false 35 last TabBackground (Some c) true false
                pumpUntil "Dropping beside the only stack left the group, or lost the two remaining members" (fun () ->
                    expanded [lead;c;last] && run (fun g -> g.ts.stackMembers(Tab lead)=[Tab lead;Tab c] && g.ts.stackStyle(Tab last).IsNone))
                run (fun g ->
                    check (g.ts.editStack(AddToStack([Tab last],Tab lead)) && g.ts.editStack(RemoveFromStack [Tab c]))
                          "Could not restore the stack after dropping beside it"
                    g.run(SetTabOrder [lead;last;c]))
                pumpUntil "The original stack did not settle" (fun () -> expanded [lead;last;c])
                clickOn (Some lead) TabStack
                pumpUntil "Clicking the handle after a drag did not fold the stack" (fun () -> count()=2)
                run (fun g -> g.ts.setStackStyle(Tab lead,FollowStackSetting))
                pumpUntil "The third tab did not settle after folding" (fun () -> run (fun g -> titleReady g c))
                stackMenu c (fun item ->
                    check (not (item Strings.TabMenu.stackSelected).Enabled) "Stacking left the previous selection marked"
                    let add = item Strings.TabMenu.addToStack
                    check add.Enabled "A third tab could not join the existing stack"
                    saveMenu "adding" (add.Owner :?> ToolStripDropDown)
                    add.ShowDropDown()
                    saveMenu "destination" add.DropDown
                    check (add.DropDownItems.Count=1 && not (add.DropDownItems.[0].Text.Contains("(2)")) &&
                           add.DropDownItems.[0].Text.Contains("Reports && notes")) "The stack destination showed a count or lost its escaped title"
                    let icons = add.DropDownItems.[0].Image
                    check (not (isNull icons) && icons.Width=icons.Height) "Same-app stack showed duplicate icons"
                    let popup = add.Owner
                    add.DropDownItems.[0].PerformClick()
                    check (not popup.Visible) "Adding a tab kept the stack submenu open")
                pumpUntil "Add to stack did not add the third tab" (fun () -> count()=1 && run (fun g -> g.ts.stackMembers(Tab c) |> List.length = 3))
                run (fun g -> g.tabActivate(Tab c,true))
                pumpUntil "Switching a manual stack opened it" (fun () -> count()=1 && visible()=c)
                stackMenu c (fun item ->
                    let remove = item Strings.TabMenu.removeFromStack
                    let popup = remove.Owner
                    remove.PerformClick()
                    check (not popup.Visible) "Removing a tab kept the menu open")
                pumpUntil "Remove from stack changed the other members" (fun () ->
                    count()=2 && run (fun g -> g.ts.stackGroups=[List.map Tab order]))
                (fixture :> IGroup).removeWindow c
                pumpUntil "Manual stack lost its members on a neighbour's removal" (fun () -> count()=1)
                third.Close()
                unstack()
                pumpUntil "Unstack did not put the windows back in order" (fun () ->
                    count()=2 && run (fun g -> g.ts.visibleTabs=List.map Tab order && g.ts.stackMode="Off"))
                run (fun g -> g.tabActivate(Tab a,true))
                pumpUntil "The first member did not reactivate after Unstack" (fun () -> run (fun g -> g.topWindow=a))
                api.setValue("tabStacking",box "Dropdown")
                pumpUntil "Two real windows did not fold" (fun () -> count()=1)
                stackMenu a (fun item ->
                    let byApp = item Strings.TabMenu.stackByApp
                    check (byApp.Checked && byApp.Enabled) "The inherited global mode was not checked"
                    byApp.PerformClick())
                pumpUntil "Opting out of global stacking left hidden tabs" (fun () ->
                    run (fun g -> separated g && g.ts.stackByAppChoice=Some false && g.ts.stackMode="Dropdown"))
                run (fun g -> pressTab g a true; pressTab g b true; g.run ToggleStackByApp)
                pumpUntil "The group command did not restore global stacking" (fun () ->
                    count()=1 && run (fun g -> g.ts.stackByAppChoice.IsNone))
                run (fun g -> g.run ToggleStackByApp)
                pumpUntil "The group command did not separate the tabs" (fun () -> run separated)
                stackMenu b (fun item ->
                    check (not (item Strings.TabMenu.stackSelected).Enabled) "A group command left an invisible multi-selection"
                    (item Strings.TabMenu.stackByApp).PerformClick())
                // The command changes the logical layout before the button arrives in its new slot.
                pumpUntil "Restoring the global dropdown left no usable stack button" (fun () ->
                    count()=1 && run (fun g -> not (snd (hitsOn g None TabStack)).IsEmpty))
                let choose target =
                    click TabStack
                    run (fun g ->
                        let menu = menuOf()
                        let row = g.ts.rowTab(Tab g.topWindow)
                        let strip = OS().windowFromHwnd(g.ts.hwnd).bounds
                        check (menu.Items.Count=2 && menu.Left=row.x && menu.Width>=row.width &&
                               (menu.Top=strip.bottom || menu.Bottom=strip.y)) "Stack menu missed its tab"
                        let items = menu.Items |> Seq.cast<ToolStripMenuItem> |> List.ofSeq
                        let label hwnd = (g.ts.tabInfo(Tab hwnd)).text.Replace("&","&&")
                        check (List.map (fun (item:ToolStripMenuItem) -> item.Text) items=List.map label order) "Stack menu lost a title or reordered its members"
                        check ((items |> List.map(fun item -> item.Checked))=List.map ((=) g.topWindow) order) "Wrong checked window"
                        let row = items.[List.findIndex ((=) target) order].Bounds
                        let x = min (menu.Width/2) (row.Left+row.Width/2)
                        let at = IntPtr(((row.Top+row.Height/2) <<< 16) ||| x)
                        for message,buttons in [WindowMessages.WM_MOUSEMOVE,0;WindowMessages.WM_LBUTTONDOWN,1;WindowMessages.WM_LBUTTONUP,0] do
                            WinUserApi.SendMessage(menu.Handle,message,IntPtr(buttons),at) |> ignore)
                    pumpUntil "Choosing a stack window did not activate it" (fun () ->
                        run (fun g -> g.topWindow=target && (snd g.ts.tabSprites.head).id=Tab target && not (OpenMenus.any())))
                choose b
                choose a
                run (fun g ->
                    for hwnd in [a;b] do
                        let tab = Tab hwnd
                        g.ts.setTabInfo(tab,{g.ts.tabInfo tab with text="Same & same"}))
                // Identical titles keep their original text. The window id determines which row activates.
                choose b
                choose a
                let target = run (fun g -> dragTargetFor g.ts.hwnd)
                target.dragBegin()
                check (count()=1) "Starting a tab drag unfolded a stack"
                target.dragEnd()
                pumpUntil "Ending the drag left the stack expanded" (fun () -> count()=1)
                let titleDrag = target :?> ITitleBarDropTarget
                let mutable slots = None
                titleDrag.titleBarDrag(true,fun report -> slots <- Some report.tabs)
                pumpUntil "Title bar drag did not report tab bounds" (fun () -> slots.IsSome)
                check ((slots.Value |> List.distinct).Length=2) "Title bar drag reported the same slot for both windows"
                titleDrag.titleBarDrag(false,ignore)
                pumpUntil "Ending the title bar drag did not restore the stack" (fun () -> count()=1)
                click TabStack
                click TabStack
                check (not (OpenMenus.any())) "A second click left the stack menu open"
                // Queue the press so it runs through WinForms' outside-click filter. Let go
                // after the menu has been disposed, over both halves of the capsule.
                for down,quarter in [WindowMessages.WM_LBUTTONDOWN,1;WindowMessages.WM_LBUTTONDBLCLK,3] do
                    click TabStack
                    let owner,at,menu = run (fun g ->
                        let menu = menuOf()
                        let hits = pointsOn g None TabStack
                        let at = hits.[quarter*hits.Length/4]
                        WinUserApi.PostMessage(g.ts.hwnd,down,IntPtr(1),at) |> ignore
                        g.ts.hwnd,at,menu)
                    pumpUntil "A press on the stack did not dismiss its own dropdown" (fun () -> run (fun _ -> menu.IsDisposed))
                    run (fun g ->
                        WinUserApi.SendMessage(owner,WindowMessages.WM_LBUTTONUP,IntPtr.Zero,at) |> ignore
                        check ((snd g.ts.tabSprites.head).displayInfo.stack=Some(DropdownHead(2,false)))
                              "Dismissing the stack on a second press did not reset the arrow"
                        let mutable next = Message.Create(owner,WindowMessages.WM_LBUTTONDOWN,IntPtr(1),at)
                        check (not (OpenMenus.any()) && not (Application.FilterMessage(&next)))
                              "The release reopened the menu or the dismissed menu took the next press")
                run (fun g ->
                    // Leave before measuring the column: the hover-only + extends it by one row.
                    WinUserApi.SendMessage(g.ts.hwnd,WindowMessages.WM_MOUSELEAVE,IntPtr.Zero,IntPtr.Zero) |> ignore
                    g.ts.dock <- TabDockLeft)
                pumpUntil "Dropdown sidebar did not shrink to its visible row" (fun () ->
                    run (fun g -> g.ts.isVertical && g.ts.bounds.height=g.ts.columnContentHeight))
                let collapsed = run (fun g -> g.ts.bounds.height)
                click TabStack
                run (fun g ->
                    let menu = menuOf()
                    let strip = OS().windowFromHwnd(g.ts.hwnd).bounds
                    check (menu.Left=strip.right || menu.Right=strip.x) "The menu covered its sidebar")
                api.setValue("tabStacking",box "Accordion")
                pumpUntil "Changing mode opened the accordion or left its old menu open" (fun () ->
                    run (fun g -> g.ts.stackMode="Accordion" && g.ts.tabSprites.count=1 && g.ts.bounds.height=collapsed && not (OpenMenus.any())))
                let alone = run (fun g -> g.topWindow)
                turnWheel -240
                run (fun g ->
                    check (g.topWindow=alone) "The wheel switched inside a lone folded stack"
                    g.switchWindow(true,true)
                    check (g.topWindow=alone) "Next tab switched inside a lone folded stack")
                let effects = TabReveal.forced
                let buttonMode = run (fun g -> g.ts.addButtonMode)
                try
                    TabReveal.forced <- Some true
                    run (fun g -> g.ts.addButtonMode <- "Never")
                    for dock,align in [TabDockLeft,TabCenter;TabDockRight,TabRight] do
                        let from = run (fun g ->
                            g.ts.dock <- dock
                            g.ts.setAlignment(TabUp,align)
                            g.ts.bounds)
                        click TabStack
                        pumpUntil "Opening an accordion did not finish growing the column" (fun () ->
                            run (fun g -> g.ts.tabSprites.count=2 && g.ts.bounds.height=g.ts.columnContentHeight && g.ts.bounds.height>from.height))
                        let opened = run (fun g -> g.ts.bounds)
                        check (run (fun g -> g.topWindow=alone)) "Wheel steps from the folded stack leaked into the open one"
                        check (opened.x=from.x && (if align=TabCenter then opened.y=from.y else opened.bottom=from.bottom))
                              (sprintf "A %A stack jumped away from its anchor: %A -> %A" dock from opened)
                        clickOn (Some order.Head) TabStack
                        pumpUntil "Closing a side stack did not return to its anchor" (fun () ->
                            run (fun g -> g.ts.tabSprites.count=1 && g.ts.bounds=from))
                    run (fun g -> g.ts.setAlignment(TabUp,TabCenter))
                    click TabStack
                    pumpUntil "A second expansion lost its column" (fun () ->
                        run (fun g -> g.ts.tabSprites.count=2 && g.ts.bounds.height=g.ts.columnContentHeight))
                finally
                    TabReveal.forced <- effects
                    run (fun g -> g.ts.addButtonMode <- buttonMode)
                run (fun g -> g.ts.dock <- TabDockTop)
                run (fun g -> g.tabActivate(Tab(List.last order),true))
                pumpUntil "Last pane was not active" (fun () -> run (fun g -> g.topWindow=List.last order))
                clickOn (Some order.Head) TabStack
                check (count()=1 && run (fun g -> g.topWindow=List.last order)) "Collapse changed the active window"
                run (fun g -> g.tabActivate(Tab order.Head,true))
                pumpUntil "Switching opened a collapsed stack" (fun () ->
                    run (fun g -> g.topWindow=order.Head && g.ts.visibleTabs=[Tab order.Head]))
                click TabStack
                check (count()=2) "Reopening the current stack needed another activation"
                api.setValue("tabStacking",box "Off")
                pumpUntil "Turning stacking off changed the group's order" (fun () ->
                    run (fun g -> g.ts.stackMode="Off" && g.lorder.list=order && g.ts.tabSprites.count=2))
                api.setValue("tabStacking",box "Dropdown")
                pumpUntil "Re-enabling stacking did not fold the group" (fun () -> count()=1)
                click TabStack
                let behind = run (fun g -> if g.topWindow=a then b else a)
                run (fun g -> g.removeWindow behind)
                pumpUntil "Detaching the other window left a stale menu or stack badge" (fun () ->
                    run (fun g -> not (OpenMenus.any()) && g.lorder.count=1 && not g.ts.hasStacks))
                (fixture :> IGroup).addWindow(behind,false)
                pumpUntil "Adding a second window did not rebuild the stack" (fun () -> run (fun g -> g.ts.hasStacks))
                api.setValue("tabStacking",box "Accordion")
                pumpUntil "The restored pair opened automatically" (fun () ->
                    run (fun g -> g.ts.stackMode="Accordion" && g.ts.tabSprites.count=1))
                click TabStack
                pumpUntil "The restored pair did not expand" (fun () -> count()=2)
                let active = run (fun g -> g.topWindow)
                let other = if active=a then b else a
                pumpUntil "The new member's close target did not settle" (fun () ->
                    run (fun g ->
                        let strip = g.ts
                        let row = strip.rowTab(Tab other)
                        let left,y = row.left-strip.bounds.x,row.y-strip.bounds.y+row.height/2
                        let over = IntPtr((y <<< 16) ||| (left+row.width/2))
                        WinUserApi.SendMessage(strip.hwnd,WindowMessages.WM_MOUSEMOVE,IntPtr.Zero,over) |> ignore
                        [left+row.width/2..left+row.width-1] |> List.exists(fun x -> strip.tryHit(Pt(x,y))=Some(Tab other,TabClose))))
                clickOn (Some other) TabClose
                pumpUntil "Closing the background member did not reach its window" (fun () -> not (WinUserApi.IsWindow other))
                check (WinUserApi.IsWindow active && run (fun g -> g.topWindow=active)) "Close also affected the active window"
                // Discovery removes a closed window in the app. This fixture hosts the desktop alone.
                (fixture :> IGroup).removeWindow other
                pumpUntil "The survivor still had a stack after closing its neighbour" (fun () ->
                    run (fun g -> g.lorder.list=[active] && not g.ts.hasStacks))
            finally
                Localization.setPreference preference
                api.setValue("tabStacking",box "Off")
                (fixture :> IGroup).destroy()
                pumpUntil "Stack fixture did not exit" (fun () -> fixture.isExited)
        // A restart reconstructs manual stacks from their open windows, regardless of discovery order.
        do
            use first = new Form(Text="Stack restore 1",ShowInTaskbar=false)
            use second = new Form(Text="Stack restore 2",ShowInTaskbar=false)
            use third = new Form(Text="Stack restore 3",ShowInTaskbar=false)
            for window in [first;second;third] do window.Show()
            let a,b,c = first.Handle,second.Handle,third.Handle
            let withFixture restore handles action =
                let fixture = desktopApi.createGroup(false) :?> GroupInfo
                try
                    onGroup fixture (fun g -> g.restoringAfterRestart <- restore)
                    for hwnd in handles do (fixture :> IGroup).addWindow(hwnd,false)
                    pumpUntil "Stack restart fixture did not attach" (fun () -> (nativeOrder fixture).Length=3)
                    onGroup fixture action
                finally
                    (fixture :> IGroup).destroy()
                    pumpUntil "Stack restart fixture did not exit" (fun () -> fixture.isExited)
            withFixture false [a;b;c] (fun g ->
                check (g.ts.editStack(StackSelected [Tab a;Tab c])) "Creating a stack before a restart failed"
                g.ts.setStackStyle(Tab c,StackDropdown)
                g.run ToggleStackByApp)
            withFixture true [c;b;a] (fun g ->
                check (g.ts.stackByAppChoice=Some true && g.ts.stackMode="Off") "Restart lost a group's automatic stacking override"
                check (g.ts.stackGroups=[[Tab a;Tab c]] && g.ts.visibleTabs.Length=2) "Restart lost a stack or included a neighbour"
                check (g.ts.stackStyle(Tab a)=Some StackDropdown && g.ts.stackStyle(Tab b)=None) "Restart lost or spread a local stack style")
            withFixture false [a;b;c] (fun g ->
                check (not g.ts.hasStacks && g.ts.stackByAppChoice.IsNone) "Stacks or the group switch followed individual windows into another group")
        // Per-window properties alone cannot carry the last member through a group rebuild.
        do
            use one = new Form(ShowInTaskbar=false)
            use two = new Form(ShowInTaskbar=false)
            use three = new Form(ShowInTaskbar=false)
            use four = new Form(ShowInTaskbar=false)
            use separate = new Form(ShowInTaskbar=false)
            use peer = new Form(ShowInTaskbar=false)
            for w in [one;two;three;four;separate;peer] do w.Show()
            let a,b,c,d,e,f = one.Handle,two.Handle,three.Handle,four.Handle,separate.Handle,peer.Handle
            let order = [a;b;c;d;e]
            let mutable current = desktopApi.createGroup(false) :?> GroupInfo
            let destination = desktopApi.createGroup(false) :?> GroupInfo
            let rebuild enabled members =
                let saved h = WinUserApi.GetProp(h,"WindowTabs.TabStack.v1")
                let id = saved a
                let next() =
                    desktopApi.groups.list |> List.map(fun group -> group :?> GroupInfo)
                    |> List.tryFind(fun info -> info.isSuperBarEnabled=enabled && not info.isRetiring &&
                                                List.contains a (publicOrder info))
                desktopApi.restartGroup(current.hwnd,Some enabled)
                pumpUntil "A rebuilt group did not receive all stack members" (fun () ->
                    next() |> Option.exists(fun info -> (nativeOrder info).Length=order.Length))
                current <- (next()).Value
                onGroup current (fun g ->
                    check (g.lorder.list=order && g.ts.stackByAppChoice=Some true &&
                           g.ts.stackGroups=[List.map Tab members;[Tab b;Tab d]] &&
                           g.ts.stackStyle(Tab a)=Some StackAccordion && g.ts.stackStyle(Tab b)=Some StackDropdown &&
                           List.forall (fun h -> List.contains (Tab h) g.ts.visibleTabs) members)
                        "Taskbar rebuild changed membership, order, expansion or display style"
                    check (id.ToInt64()>1L && members |> List.forall(fun h -> saved h=id))
                        "A rebuilt stack lost its window properties")
            try
                for h in order do (current :> IGroup).addWindow(h,false)
                (destination :> IGroup).addWindow(f,false)
                pumpUntil "Stack rebuild fixture did not attach" (fun () -> (nativeOrder current).Length=5 && nativeOrder destination=[f])
                onGroup current (fun g ->
                    g.run(SetTabOrder order)
                    g.run ToggleStackByApp
                    check (g.ts.editStack(StackSelected [Tab a;Tab c]) && g.ts.editStack(RemoveFromStack [Tab e]))
                        "Could not create stacks for a taskbar rebuild"
                    g.ts.setStackStyle(Tab a,StackAccordion)
                    g.ts.toggleStack(Tab a)
                    g.ts.setStackStyle(Tab b,StackDropdown))
                rebuild true [a;c]
                onGroup current (fun g -> check (g.ts.editStack(AddToStack([Tab e],Tab a))) "Could not extend the rebuilt stack")
                rebuild false [a;c;e]
                // Title-bar hit testing exposes individual windows on the target strip.
                onGroup current (fun g ->
                    check (g.ts.editStack(RemoveFromStack [Tab e])) "Could not prepare the excluded tab"
                    g.ts.showDropSlots true)
                onGroup destination (fun g ->
                    g.ts.stackMode <- "Accordion"
                    g.ts.showDropSlots true)
                let join = typeof<Desktop>.GetMethod("joinWhole",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                let mutable landed = false
                join.Invoke(desktop,[|box current;box destination;box a;box 1;box(fun () -> landed <- true)|]) |> ignore
                pumpUntil "Whole group title-bar drop never landed" (fun () -> landed)
                onGroup destination (fun g ->
                    g.ts.showDropSlots false
                    check (g.lorder.list=f::order && g.ts.stackByAppChoice.IsNone && g.ts.stackGroups=[[Tab a;Tab c];[Tab b;Tab d]] &&
                           g.ts.stackStyle(Tab c)=Some StackAccordion && g.ts.stackStyle(Tab d)=Some StackDropdown &&
                           g.ts.visibleTabs.Length=5 && g.ts.stackStyle(Tab f).IsNone && g.ts.stackStyle(Tab e).IsNone)
                        "A title-bar drop lost a stack, its style, an exclusion or the destination's group setting")
            finally
                for info in [current;destination] do
                    if not info.isExited then (info :> IGroup).destroy()
                pumpUntil "Stack rebuild groups did not exit" (fun () -> current.isExited && destination.isExited)
        // A multi-selection can carry several stacks to a group that already has the same app.
        do
            use one = new Form(ShowInTaskbar=false)
            use two = new Form(ShowInTaskbar=false)
            use three = new Form(ShowInTaskbar=false)
            use four = new Form(ShowInTaskbar=false)
            use stay = new Form(ShowInTaskbar=false)
            use peer = new Form(ShowInTaskbar=false)
            let windows = [one;two;three;four;stay;peer]
            for w in windows do w.Show()
            let a,b,c,d,e,f = one.Handle,two.Handle,three.Handle,four.Handle,stay.Handle,peer.Handle
            let fromGroup = desktopApi.createGroup(false) :?> GroupInfo
            let toGroup = desktopApi.createGroup(false) :?> GroupInfo
            try
                for h in [a;b;c;d;e] do (fromGroup :> IGroup).addWindow(h,false)
                (toGroup :> IGroup).addWindow(f,false)
                pumpUntil "The transfer fixture did not attach" (fun () ->
                    (nativeOrder fromGroup).Length=5 && nativeOrder toGroup=[f])
                let members,stacks = onGroup fromGroup (fun g ->
                    g.run(SetTabOrder [a;b;c;d;e])
                    g.ts.stackMode <- "Dropdown"
                    check (g.ts.editStack(StackSelected [Tab b;Tab d]) && g.ts.editStack(RemoveFromStack [Tab e]))
                          "Could not prepare an automatic and a manual stack"
                    g.ts.setStackStyle(Tab d,StackAccordion)
                    g.ts.toggleStack(Tab d)
                    let members,stacks = g.ts.dragMembers [Tab a;Tab d]
                    check (members=[Tab a;Tab c;Tab b;Tab d] && stacks.Head.automatic && stacks.[1].isExpanded)
                          "Selection did not carry each stack once in visible order"
                    members |> List.map(fun (Tab h) -> h),stacks)
                onGroup toGroup (fun g -> g.ts.stackMode <- "Dropdown")
                let step = {group=Some toGroup.hwnd;tabs=f::members;joining=members;reorder=true
                            appArrivals=Set.empty;stackChange=None;parkedLayouts=None;layout=None}
                let mutable reply = None
                GroupEditorApply.drop step stacks false (fun result -> reply <- Some result)
                pumpUntil "The grouped drop did not settle" (fun () -> reply.IsSome)
                check (reply.Value.moved=4 && reply.Value.skipped.IsEmpty && nativeOrder fromGroup=[e])
                      "A stack transfer took extra windows or left members behind"
                onGroup toGroup (fun g ->
                    check (g.lorder.list=f::members && g.ts.stackGroups=[[Tab a;Tab c];[Tab b;Tab d]] &&
                           g.ts.visibleTabs.Length=4 && g.ts.stackStyle(Tab f)=None &&
                           g.ts.stackStyle(Tab d)=Some StackAccordion && g.ts.rowTab(Tab d)<>g.ts.rowTab(Tab b))
                          "Dropping two stacks changed their style, expansion or membership")
                reply <- None
                use neighbour = new Form(ShowInTaskbar=false)
                neighbour.Show()
                let other = neighbour.Handle
                (fromGroup :> IGroup).addWindow(other,false)
                pumpUntil "The destination peer did not arrive" (fun () -> (nativeOrder fromGroup).Length=2)
                let single = {step with group=Some fromGroup.hwnd;tabs=[e;other;b];joining=[b]}
                GroupEditorApply.drop single [] true (fun result -> reply <- Some result)
                pumpUntil "The single stack member did not transfer" (fun () -> reply.IsSome)
                check (reply.Value.moved=1 && nativeOrder fromGroup=single.tabs &&
                       onGroup fromGroup (fun g -> g.ts.visibleTabs=List.map Tab single.tabs && not g.ts.hasStacks) &&
                       onGroup toGroup (fun g -> g.lorder.list=[f;a;c;d] && g.ts.stackMembers(Tab a)=[Tab a;Tab c]))
                      "A single member drop joined an automatic stack or disturbed other stacks"
            finally
                for info in [fromGroup;toGroup] do (info :> IGroup).destroy()
                pumpUntil "Stack transfer groups did not exit" (fun () -> fromGroup.isExited && toGroup.isExited)
        // An earlier tab's publishOrder must not hide a second window still queued on the group STA.
        do
            let pendingGroup = desktopApi.createGroup(false) :?> GroupInfo
            use firstWin = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000))
            use secondWin = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000))
            use entered = new ManualResetEventSlim(false)
            use release = new ManualResetEventSlim(false)
            use afterFirst = new ManualResetEventSlim(false)
            use releaseSecond = new ManualResetEventSlim(false)
            try
                pendingGroup.invokeGroup(fun () ->
                    entered.Set()
                    release.Wait(5000) |> ignore)
                pumpUntil "Pending-add fixture did not reach the STA gate" (fun () -> entered.IsSet)
                (pendingGroup :> IGroup).addWindow(firstWin.Handle,false)
                pendingGroup.invokeGroup(fun () ->
                    afterFirst.Set()
                    releaseSecond.Wait(5000) |> ignore)
                (pendingGroup :> IGroup).addWindow(secondWin.Handle,false)
                release.Set()
                pumpUntil "Pending-add fixture did not finish the first add" (fun () -> afterFirst.IsSet)
                // Pump firstWin's posted publishOrder([firstWin]) while secondWin is still blocked behind releaseSecond.
                for _ in 1..20 do Application.DoEvents(); Thread.Sleep(5)
                check (publicOrder pendingGroup = [firstWin.Handle;secondWin.Handle])
                      (sprintf "publishOrder dropped a pending add: %A" (publicOrder pendingGroup))
                releaseSecond.Set()
                pumpUntil "Pending-add fixture did not attach both windows" (fun () ->
                    nativeOrder pendingGroup = [firstWin.Handle;secondWin.Handle] &&
                    publicOrder pendingGroup = [firstWin.Handle;secondWin.Handle])
                // A stalled source must not make the destination's other tabs fail.
                use third = new Form(ShowInTaskbar=false)
                use unblock = new ManualResetEventSlim(false)
                let slow = desktopApi.createGroup(false) :?> GroupInfo
                try
                    (slow :> IGroup).addWindow(third.Handle,false)
                    pumpUntil "Slow source did not acquire its tab" (fun () -> nativeOrder slow=[third.Handle])
                    slow.invokeGroup(fun () -> unblock.Wait(12000) |> ignore)
                    pendingGroup.addAfterDetaching(slow,third.Handle)
                    let placed =
                        [firstWin;secondWin;third] |> List.mapi(fun i form ->
                            WorkspaceWindow(name=string i) :> Dynamic,form.Handle,Some pendingGroup)
                    let result = {WorkspaceRestoreResult.Of("Slow transfer",3,[],[]) with placed=placed}
                    let mutable confirmed = None
                    result.confirm(fun reply -> confirmed <- Some reply)
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while confirmed.IsNone && clock.ElapsedMilliseconds<8000L do
                        Application.DoEvents()
                        Thread.Sleep(10)
                    check (confirmed |> Option.exists(fun reply -> reply.restored=2 && List.map fst reply.failed=["2"]))
                          "A stalled transfer hid confirmed tabs or counted an optimistic add"
                    unblock.Set()
                    pumpUntil "Late transfer did not finish" (fun () -> nativeOrder pendingGroup |> List.contains third.Handle)
                finally
                    unblock.Set()
                    if not slow.isExited then (slow :> IGroup).destroy()
            finally
                release.Set()
                releaseSecond.Set()
                (pendingGroup :> IGroup).destroy()
                pumpUntil "Pending-add fixture did not exit" (fun () -> pendingGroup.isExited)
        let checkStripOwner info =
            onGroup info (fun group ->
                let owner = WinUserApi.GetWindow(group.hwnd, GetWindowConstants.GW_OWNER)
                let expected =
                    if not(WindowInputOwnership.CanShareWithCurrentProcess group.topWindow) then IntPtr.Zero
                    else group.topWindow
                check (owner=expected) (sprintf "Strip input isolation/ownership changed: owner=%A expected=%A" owner expected))
        let closedHandle =
            use closedWindow = new Form(ShowInTaskbar=false)
            closedWindow.Handle
        check (not(WinUserApi.IsWindow closedHandle)) "Input-ownership fixture did not close"
        check (onGroup source (fun group -> not(group.canShareInput closedHandle))) "Unknown window bypassed the input-ownership check"
        // Win+Right restores maximized followers to the snapped frame, not the
        // unsnapped restore rectangle kept in WINDOWPLACEMENT.
        use snapOwner = new Form(ShowInTaskbar=false)
        use snapSource = new Form(ShowInTaskbar=false)
        use snapFollower = new Form(ShowInTaskbar=false)
        let sourceWindow = OS().windowFromHwnd(snapSource.Handle)
        let followerWindow = OS().windowFromHwnd(snapFollower.Handle)
        let snapOwnerWindow = OS().windowFromHwnd(snapOwner.Handle)
        sourceWindow.setOwner(snapOwnerWindow)
        followerWindow.setOwner(snapOwnerWindow)
        let hiddenBounds = sourceWindow.bounds
        sourceWindow.prepareMinimizeAnchor(fun () -> true)
        check (not sourceWindow.isVisible && sourceWindow.bounds=hiddenBounds) "Preparing a hidden window exposed or moved it"
        snapFollower.Show()
        followerWindow.showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
        snapSource.Show()
        let normalPlacement = sourceWindow.placement
        let work = Screen.PrimaryScreen.WorkingArea
        let snapped = Rect(Pt(work.Left+work.Width/2,work.Top),Sz(work.Width/2,work.Height))
        sourceWindow.move(snapped)
        sourceWindow.setForeground(false)
        check (WinUserApi.GetActiveWindow()=snapSource.Handle) "Snap fixture did not activate its source"
        do
            use fixedForm = new Form(FormBorderStyle=FormBorderStyle.FixedSingle,MinimizeBox=true,MaximizeBox=false)
            fixedForm.Show()
            let fixedWindow = OS().windowFromHwnd fixedForm.Handle
            let filter = FilterService()
            check (filter.isAppWindowStyle fixedWindow) "An independent minimize-only window was filtered out"
            use tool = new Form(FormBorderStyle=FormBorderStyle.FixedToolWindow,MinimizeBox=true,MaximizeBox=false)
            check (not (filter.isAppWindowStyle (OS().windowFromHwnd tool.Handle))) "A tool window passed the app style filter"
            // Shell progress uses its own class, not the ordinary #32770 dialog class.
            let instance = WinBaseApi.GetModuleHandle(IntPtr.Zero)
            let proc = WNDPROC(fun hwnd msg wp lp -> WinUserApi.DefWindowProc(hwnd,msg,wp,lp))
            let mutable wc = WNDCLASS()
            wc.lpfnWndProc <- proc
            wc.hInstance <- instance
            wc.lpszClassName <- "OperationStatusWindow"
            check (WinUserApi.RegisterClass(ref wc)) "Could not register the Shell progress fixture"
            try
                let style = WindowsStyles.WS_OVERLAPPEDWINDOW &&& ~~~WindowsStyles.WS_MAXIMIZEBOX
                let progress = WinUserApi.CreateWindowEx(0,wc.lpszClassName,"Copying files",style,
                                                        0,0,400,200,IntPtr.Zero,IntPtr.Zero,instance,IntPtr.Zero)
                check (progress<>IntPtr.Zero) "Could not create the Shell progress fixture"
                try
                    let window = OS().windowFromHwnd progress
                    check (window.hasStyle WindowsStyles.WS_MINIMIZEBOX && not(window.hasStyle WindowsStyles.WS_MAXIMIZEBOX))
                          "The progress fixture did not reproduce the relaxed style filter"
                    check (not(filter.isAppWindowStyle window)) "Shell file progress was admitted as a tabbing candidate"
                    check (filter.isAppWindowStyle fixedWindow) "Excluding Shell progress also excluded independent fixed-size windows"
                finally WinUserApi.DestroyWindow(progress) |> ignore
            finally
                WinUserApi.UnregisterClass(wc.lpszClassName,instance) |> ignore
                GC.KeepAlive(proc)
            let size = fixedWindow.bounds.size
            let owner = obj()
            FollowerPlacement.queue.claim(owner,fixedForm.Handle)
            try
                for cmd in [ShowWindowCommands.SW_SHOWNORMAL;ShowWindowCommands.SW_SHOWMAXIMIZED] do
                    let request = FollowerPlacement.request fixedForm.Handle snapped {normalPlacement with showCmd=cmd}
                    FollowerPlacement.queue.submit(owner,fixedForm.Handle,request)
                    pumpUntil "Fixed window placement did not settle" (fun () -> FollowerPlacement.queue.isIdle owner)
                    check (fixedWindow.bounds=Rect(snapped.location,size) && not fixedWindow.isMaximized) "A fixed-size follower lost its dimensions"
            finally FollowerPlacement.queue.release(owner,fixedForm.Handle)
            let anchor = fixedWindow.bounds.location
            IndependentWindowParking.park fixedWindow anchor
            check (IndependentWindowParking.parked fixedForm.Handle && Mon.fromHwnd(fixedForm.Handle).IsNone) "The inactive fixed window remained on a display"
            IndependentWindowParking.restore fixedForm.Handle
            check (fixedWindow.bounds=Rect(anchor,size) && not (IndependentWindowParking.parked fixedForm.Handle)) "Recovery lost a parked window"
            let work = Screen.FromHandle(fixedForm.Handle).WorkingArea
            let corner = Pt(work.Right-1,work.Bottom-1)
            IndependentWindowParking.park fixedWindow corner
            IndependentWindowParking.restore fixedForm.Handle
            check (work.Contains(fixedForm.Bounds) && fixedWindow.bounds.size=size)
                  "Restoring a tab at a one-pixel corner left its title bar off screen"
            let overhang = Pt(work.Right-size.width/2,work.Bottom-size.height/2)
            IndependentWindowParking.park fixedWindow overhang
            IndependentWindowParking.restore fixedForm.Handle
            check (fixedWindow.bounds=Rect(overhang,size)) "A reachable window was moved away from its chosen edge position"
            do
                use stranded = new Form()
                stranded.Show()
                let window = OS().windowFromHwnd stranded.Handle
                let bounds = window.bounds
                IndependentWindowParking.park window bounds.location
                let outside = window.bounds.location
                // Simulate a window left behind by a version which forgot both coordinates.
                for key in ["WindowTabs.ParkedX.v1"; "WindowTabs.ParkedY.v1"] do
                    WinUserApi.RemoveProp(stranded.Handle,key) |> ignore
                WindowGroupToken.recoverAfterRestart window
                check (window.bounds.location=outside) "Startup moved an unrelated off-screen window"
                WindowGroupToken.save stranded.Handle (WindowGroupToken.fresh())
                WindowGroupToken.recoverAfterRestart window
                check (window.mon.IsSome && window.bounds.size=bounds.size) "Startup left a grouped tab in the parking column"
                IndependentWindowParking.park window bounds.location
                IndependentWindowParking.restore stranded.Handle
                // A queued move was accepted but the window ended up parked anyway.
                IndependentWindowParking.move stranded.Handle outside |> ignore
                WindowGroupToken.recoverAfterRestart window
                check (window.bounds=bounds) "Startup forgot the destination of an uncompleted restore"
            use maximized = new Form(WindowState=FormWindowState.Maximized)
            maximized.Show()
            let maxWindow = OS().windowFromHwnd maximized.Handle
            let area = Screen.FromHandle(maximized.Handle).WorkingArea
            for y in [area.Top; area.Top + 160] do
                fixedForm.Location <- Drawing.Point(area.Left + 90,y)
                let visibleOffset = fixedWindow.visibleBounds.top - fixedWindow.bounds.top
                let target = (IndependentWindowParking.returnPoint 30 maxWindow fixedWindow).Value
                check (target.y=max y (area.Top + 30 - visibleOffset))
                      "A maximized neighbour changed the window's height on screen beyond what the strip needed"
            fixedForm.Height <- area.Height
            fixedForm.Location <- Drawing.Point(area.Left + 90,area.Top + 160)
            check (fixedForm.Bottom>area.Bottom && fixedForm.Top=area.Top+160)
                  "The tall window fixture did not extend below the work area"
            check (IndependentWindowParking.returnPoint 30 maxWindow fixedWindow=Some fixedWindow.bounds.location)
                  "Switching to a maximized neighbour pulled a full-height restored window to the top"
            snapSource.Activate()
        let snapQueueOwner = obj()
        FollowerPlacement.queue.claim(snapQueueOwner,snapFollower.Handle)
        // A window under a hidden owner that went to the top on its own (Windows raises a window by
        // its owner) stayed under the other tabs when activated; raising takes it above them all.
        do
            let shown() =
                let form = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=Drawing.Rectangle(-18000,-18000,300,200))
                OS().windowFromHwnd(form.Handle).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                form
            use first = shown()
            use second = shown()
            use tab = shown()
            use preview = new Form(ShowInTaskbar=false)
            let window = OS().windowFromHwnd(tab.Handle)
            window.setOwner(OS().windowFromHwnd(preview.Handle))
            OS().windowFromHwnd(preview.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
            for other in [second;first] do OS().windowFromHwnd(other.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
            let stacking() =
                let rec scan (h:IntPtr) acc =
                    if h=IntPtr.Zero then List.rev acc
                    else scan (WinUserApi.GetWindow(h,GetWindowConstants.GW_HWNDNEXT)) (if List.contains h [first.Handle;second.Handle;tab.Handle] then h::acc else acc)
                scan (WinUserApi.GetTopWindow(IntPtr.Zero)) []
            check ((stacking() |> List.last)=tab.Handle) "Raise fixture did not start under the other windows"
            window.raise()
            check ((stacking() |> List.head)=tab.Handle) "A raised window under a hidden owner stayed under the others"
        // Windows with resize borders of different widths line up by what is seen, as the tabs do.
        do
            use wide = new Form(ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.Sizable,StartPosition=FormStartPosition.Manual,Bounds=Drawing.Rectangle(-20000,-20000,640,420))
            use narrow = new Form(ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=Drawing.Rectangle(-19000,-19000,500,300))
            let source,follower = OS().windowFromHwnd(wide.Handle),OS().windowFromHwnd(narrow.Handle)
            // Shown without activation: the snap checks below expect their own window to stay active.
            for window in [source;follower] do window.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
            let borders (window:Window) = window.visibleBounds.x-window.bounds.x
            let frameOwner = obj()
            FollowerPlacement.queue.claim(frameOwner,narrow.Handle)
            try
                FollowerPlacement.queue.submit(frameOwner,narrow.Handle,
                    FollowerPlacement.alignFrameRequest narrow.Handle source.bounds source.visibleBounds source.placement None)
                pumpUntil "Visible-frame placement did not finish" (fun () -> FollowerPlacement.queue.isIdle(frameOwner))
                check (borders source<>borders follower) "Visible-frame fixture windows have the same borders"
                check (follower.visibleBounds=source.visibleBounds)
                      (sprintf "Windows with different borders were aligned by their window bounds: %A vs %A" follower.visibleBounds source.visibleBounds)
            finally FollowerPlacement.queue.release(frameOwner,narrow.Handle)
        try
            // Disposing the preceding fixture windows can clear this thread's active window.
            WinUserApi.SetActiveWindow(snapSource.Handle)
            check (WinUserApi.GetActiveWindow()=snapSource.Handle) "Snap fixture did not reactivate its source"
            let snapForeground = WinUserApi.GetForegroundWindow()
            FollowerPlacement.queue.submit(snapQueueOwner,snapFollower.Handle,
                FollowerPlacement.request snapFollower.Handle snapped normalPlacement)
            pumpUntil "Snapped follower placement did not finish" (fun () -> FollowerPlacement.queue.isIdle(snapQueueOwner))
            check (followerWindow.bounds=snapped) "A maximized follower restored to unsnapped bounds"
            check (sourceWindow.zorder<followerWindow.zorder) "A snapped follower rose above the originating window"
            check (WinUserApi.GetForegroundWindow()=snapForeground) "A snapped follower stole activation"
            check (WinUserApi.GetActiveWindow()=snapSource.Handle) "A snapped follower changed the active tab"
            sourceWindow.showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
            // Another worker may already have raised this owned window. Its current
            // predecessor is not a stable reference for restoring the group's order.
            followerWindow.insertAfter(WindowHandleTypes.HWND_TOP)
            FollowerPlacement.queue.submit(snapQueueOwner,snapFollower.Handle,
                FollowerPlacement.alignBelowRequest snapFollower.Handle sourceWindow.bounds sourceWindow.placement snapSource.Handle)
            pumpUntil "Maximized follower placement did not finish" (fun () -> FollowerPlacement.queue.isIdle(snapQueueOwner))
            check followerWindow.isMaximized "A follower did not maximize"
            check (sourceWindow.zorder<followerWindow.zorder) "A maximized follower covered the originating tab"
            check (WinUserApi.GetActiveWindow()=snapSource.Handle) "Maximizing a follower changed the active tab"
            // Another placement can supersede the one that restored the follower before its
            // stacking correction. The new request already has the right frame.
            followerWindow.insertAfter(WindowHandleTypes.HWND_TOP)
            check (followerWindow.zorder<sourceWindow.zorder) "The fixture did not raise the synchronized follower"
            FollowerPlacement.queue.submit(snapQueueOwner,snapFollower.Handle,
                FollowerPlacement.alignBelowRequest snapFollower.Handle sourceWindow.bounds sourceWindow.placement snapSource.Handle)
            pumpUntil "Repeated placement did not finish" (fun () -> FollowerPlacement.queue.isIdle(snapQueueOwner))
            check (sourceWindow.zorder<followerWindow.zorder) "An already-sized follower stayed over the selected tab"
            // hideOffScreen must place windows strictly past every display (even with staggered
            // multi-monitor layouts) and must not rely on SetWindowPlacement clamping them back.
            let staggered = [Rect(Pt(0,0),Sz(1920,1080)); Rect(Pt(1920,400),Sz(1920,1080))]
            let offStaggered = Window.offScreenPoint staggered
            check (staggered |> List.forall(fun r -> offStaggered.x>r.right && offStaggered.y>r.bottom))
                  "Off-screen point overlapped a staggered secondary display"
            let leftSecondary = [Rect(Pt(-2048,0),Sz(2048,1152)); Rect(Pt(0,0),Sz(2048,1152))]
            let offLeft = Window.offScreenPoint leftSecondary
            check (leftSecondary |> List.forall(fun r -> offLeft.x>r.right && offLeft.y>r.bottom))
                  "Off-screen point overlapped a display with a left secondary monitor"
            followerWindow.hideOffScreen(None)
            check (Mon.fromHwnd(snapFollower.Handle).IsNone) "hideOffScreen left a maximized follower on a display"
            check (OffScreenHiding.isHidden snapFollower.Handle followerWindow.bounds.location)
                  "hideOffScreen did not mark the hidden window for discovery"
            FollowerPlacement.queue.submit(snapQueueOwner,snapFollower.Handle,
                FollowerPlacement.alignBelowRequest snapFollower.Handle sourceWindow.bounds sourceWindow.placement snapSource.Handle)
            pumpUntil "Restoring an off-screen maximized follower did not finish" (fun () -> FollowerPlacement.queue.isIdle(snapQueueOwner))
            check (Mon.fromHwnd(snapFollower.Handle).IsSome && followerWindow.isMaximized)
                  "AlignWindow left an off-screen maximized follower off screen"
            // Combined Peek uses one preview owner per tab, below a common taskbar root.
            use sourcePreview = new Form(ShowInTaskbar=false)
            use followerPreview = new Form(ShowInTaskbar=false)
            let sourcePreviewWindow = OS().windowFromHwnd(sourcePreview.Handle)
            let followerPreviewWindow = OS().windowFromHwnd(followerPreview.Handle)
            sourcePreviewWindow.setOwner(snapOwnerWindow)
            followerPreviewWindow.setOwner(snapOwnerWindow)
            sourceWindow.setOwner(sourcePreviewWindow)
            followerWindow.setOwner(followerPreviewWindow)
            let mutable resizedWithoutOccluding = false
            use resizeSubscription = snapFollower.Resize.Subscribe(fun _ ->
                resizedWithoutOccluding <- followerWindow.hasStyleEx WindowsExtendedStyles.WS_EX_TRANSPARENT)
            for command in [ShowWindowCommands.SW_SHOWNOACTIVATE;ShowWindowCommands.SW_SHOWMAXIMIZED;ShowWindowCommands.SW_SHOWNOACTIVATE] do
                sourceWindow.showWindow(command)
                sourceWindow.setForeground(false)
                let focused = WinUserApi.GetForegroundWindow()
                resizedWithoutOccluding <- false
                FollowerPlacement.queue.submit(snapQueueOwner,snapFollower.Handle,
                    FollowerPlacement.alignBelowRequest snapFollower.Handle sourceWindow.bounds sourceWindow.placement snapSource.Handle)
                pumpUntil "Separate preview-owner placement did not finish" (fun () -> FollowerPlacement.queue.isIdle(snapQueueOwner))
                check resizedWithoutOccluding "The resizing follower could occlude the foreground browser"
                check (not(followerWindow.hasStyleEx WindowsExtendedStyles.WS_EX_TRANSPARENT)) "Placement left the follower transparent"
                check (sourceWindow.zorder<followerWindow.zorder) "A follower with its own Peek owner covered the originating tab"
                check (WinUserApi.GetForegroundWindow()=focused && WinUserApi.GetActiveWindow()=snapSource.Handle)
                      "A follower with its own Peek owner changed activation"
            sourceWindow.setOwner(snapOwnerWindow)
            followerWindow.setOwner(snapOwnerWindow)
            for screen in Screen.AllScreens do
                sourceWindow.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                let frame = Rect(Pt(screen.WorkingArea.Left+100,screen.WorkingArea.Top+100),Sz(640,480))
                sourceWindow.move(frame)
                sourceWindow.prepareMinimizeAnchor(fun () -> true)
                check (sourceWindow.bounds=frame) "Preparing the minimize destination moved the window"
                let anchor = sourceWindow.placement.ptMinPosition
                let x = screen.Bounds.Left+(screen.Bounds.Width-SystemInformation.MinimizedWindowSize.Width)/2
                check (anchor.x=x-(screen.WorkingArea.Left-screen.Bounds.Left)) (sprintf "Minimize destination is not centred: anchor=%A expectedX=%d frame=%A screen=%A owner=%A needs=%b" anchor x sourceWindow.bounds screen.Bounds sourceWindow.parent.hwnd sourceWindow.needsMinimizeAnchor)
                sourceWindow.showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE)
                check (sourceWindow.bounds.x=x) "Windows minimized to a different horizontal position"
                sourceWindow.parkIfMinimized()
                check (not(SystemInformation.VirtualScreen.IntersectsWith(sourceWindow.bounds.Rectangle))) "A centred minimized title bar remains on screen"
                sourceWindow.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                check (sourceWindow.bounds=frame) "Restoring from the centred destination changed the window frame"
            // A maximized window can move to another monitor while its normal restore
            // rectangle remains on the old one; both animations must use the current screen.
            sourceWindow.showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
            for screen in Screen.AllScreens do
                let work = screen.WorkingArea
                sourceWindow.move(Rect(Pt(work.Left,work.Top),Sz(work.Width,work.Height)))
                check (sourceWindow.isMaximized && Screen.FromHandle(snapSource.Handle).DeviceName=screen.DeviceName) "Maximized fixture did not move to the target monitor"
                sourceWindow.prepareMinimizeAnchor(fun () -> true)
                let x = screen.Bounds.Left+(screen.Bounds.Width-SystemInformation.MinimizedWindowSize.Width)/2
                check (sourceWindow.placement.ptMinPosition.x=x-(work.Left-screen.Bounds.Left)) (sprintf "A maximized window kept its previous monitor's minimize destination: anchor=%A expectedX=%d screen=%s actualScreen=%s bounds=%A normal=%A" sourceWindow.placement.ptMinPosition x screen.DeviceName (Screen.FromHandle(snapSource.Handle).DeviceName) sourceWindow.bounds sourceWindow.placement.rcNormalPosition)
                sourceWindow.showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE)
                check (sourceWindow.bounds.x=x) "A maximized window did not minimize to its current monitor's centre"
                sourceWindow.parkIfMinimized()
                check (sourceWindow.bounds.x=x && not(SystemInformation.VirtualScreen.IntersectsWith(sourceWindow.bounds.Rectangle))) "Parking a maximized window moved its restore origin away from the current monitor's centre"
                sourceWindow.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                check (sourceWindow.isMaximized && Screen.FromHandle(snapSource.Handle).DeviceName=screen.DeviceName) "Restoring a maximized window selected its old monitor or lost maximization"
            sourceWindow.showWindow(ShowWindowCommands.SW_SHOWNORMAL)
            check (sourceWindow.bounds.size=Sz(640,480)) "Moving the maximize restore frame changed the window's normal size"
            let anchoredScreen = Screen.FromHandle(snapSource.Handle)
            let anchoredX = anchoredScreen.Bounds.Left+(anchoredScreen.Bounds.Width-SystemInformation.MinimizedWindowSize.Width)/2
            let anchoredExpected = anchoredX-(anchoredScreen.WorkingArea.Left-anchoredScreen.Bounds.Left)
            let stalePlacement = { sourceWindow.placement with flags=0; ptMinPosition=Pt(0,0) }
            let mergedPlacement = sourceWindow.withMinimizeAnchor stalePlacement
            check ((mergedPlacement.flags &&& WindowPlacementFlags.WPF_SETMINPOSITION)<>0 && mergedPlacement.ptMinPosition.x=anchoredExpected)
                  (sprintf "withMinimizeAnchor did not merge WPF_SETMINPOSITION/ptMinPosition: flags=0x%X ptMin=%A expectedX=%d" mergedPlacement.flags mergedPlacement.ptMinPosition anchoredExpected)
            printfn "PASS: centred minimize/restore for normal and maximized windows on %d monitors." Screen.AllScreens.Length
        finally
            FollowerPlacement.queue.release(snapQueueOwner,snapFollower.Handle)
            snapSource.Hide()
            snapFollower.Hide()
        // #46: a taskbar proxy also links input queues. Falling back releases existing
        // ownership, and compatible membership can resume combining without losing tabs.
        use permissionFirst = new Form(ShowInTaskbar=false)
        use permissionSecond = new Form(ShowInTaskbar=false)
        let first,second = permissionFirst.Handle,permissionSecond.Handle
        let permissionHandles = [first;second]
        let exStyle hwnd = WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64()
        let appBit = int64 WindowsExtendedStyles.WS_EX_APPWINDOW
        let hasBit hwnd = exStyle hwnd &&& appBit<>0L
        WinUserApi.SetWindowLong(first,WindowLongFieldOffset.GWL_EXSTYLE,IntPtr(exStyle first ||| appBit)) |> ignore
        let permissionStyles = permissionHandles |> List.map(fun hwnd -> WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE))
        let permissionProbe = desktopApi.createGroup(false) :?> GroupInfo
        let mutable compatible = true
        use permissionCleanup = new ManualResetEventSlim(false)
        let permissionPlugin = onGroup permissionProbe (fun group ->
            let plugin = SuperBarPlugin((fun hwnd -> compatible && group.canShareInput hwnd),
                                        desktopOf=(fun _ -> Some desk1),placeDesktop=(fun _ -> true))
            (plugin :> IPlugin).init()
            // This probe adds its plugin after GroupInfo registered the handler that
            // sets isExited. Observe the end of the plugin's handler before checking cleanup.
            group.exited.Add(fun () -> permissionCleanup.Set())
            plugin)
        try
            for hwnd in permissionHandles do (permissionProbe :> IGroup).addWindow(hwnd,false)
            pumpUntil "Permission probe did not acquire windows" (fun () -> nativeOrder permissionProbe=permissionHandles)
            let owner hwnd = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
            pumpUntil "Compatible input queues did not combine taskbar ownership" (fun () ->
                permissionHandles |> List.forall TaskbarProxies.ownsWindow)
            let stateOf (group:GroupInfo) = TaskbarCombineStates.tryGet (group :> IGroup).hwnd
            check (stateOf permissionProbe=Some Combined) "A combined group did not report itself combined"
            let combinedBadges() =
                let badgeId = Win32Helper.GetWindowAppId(owner (owner first))
                not(String.IsNullOrEmpty badgeId) &&
                permissionHandles |> List.forall(fun hwnd -> Win32Helper.GetWindowAppId(hwnd)=badgeId)
            pumpUntil "Combining the group did not automatically register badges" combinedBadges
            pumpUntil "Badge registration did not release the borrowed APPWINDOW style" (fun () -> not(hasBit second))
            pumpUntil "A duplicate native thumbnail remained before Explorer requested previews" (fun () -> not(hasBit first))
            check (combinedBadges()) "Settling registration detached a native overlay source from its group"
            let preview = owner first
            let refresh released foreground active =
                TaskbarPreview.shouldRefreshActive released first foreground preview active
            check (refresh false first preview && not(refresh false second preview) &&
                   not(refresh true first preview) && not(refresh false first (owner second)))
                  "Snap cleanup must mark only the still-active foreground preview"
            let badgeId = Win32Helper.GetWindowAppId first
            for arrow in [Keys.Left;Keys.Right;Keys.Up;Keys.Down] do
                check (SnapShortcut.matches (int arrow) true false false) "A native Snap shortcut was skipped"
            for key,win,ctrl,alt in [Keys.LWin,true,false,false;Keys.E,true,false,false;Keys.D,true,false,false
                                     Keys.Left,true,true,false;Keys.Up,false,false,false;Keys.Right,true,false,true] do
                check (not(SnapShortcut.matches (int key) win ctrl alt)) "An unrelated key prepared a Snap window"
            // Cover both a native APPWINDOW and an app that borrowed the flag for registration.
            for target,other in [first,second;second,first] do
                onGroup permissionProbe (fun _ ->
                    use snap = new TaskbarSnap(TaskbarProxies.ownsWindow,ignore)
                    snap.prepare(target,other,false)
                    snap.prepare(target,target,true)
                    check (not(hasBit target)) "A stale request or visible flyout changed the taskbar"
                    snap.prepare(target,target,false)
                    check (hasBit target && not(hasBit other)) "Win+Arrow did not prepare just the requested window"
                    check (snap.settle target && hasBit target) "Badge registration interrupted Snap"
                    snap.previewOpened()
                    check (not(hasBit target)) "A preview kept the temporary native button"
                    snap.prepare(target,target,false))
                pumpUntil "Snap left a duplicate native thumbnail or lost the overlay registration" (fun () ->
                    not(hasBit target) && Win32Helper.GetWindowAppId(target)=badgeId && combinedBadges())
            // An app's own count remains part of its title and does not take over the tab icon.
            let title = "[3 unread] A"
            permissionFirst.Text <- title
            pumpUntil "The app's unread title did not reach the tab" (fun () ->
                onGroup permissionProbe (fun group -> (group.ts.tabInfo(Tab first)).text=title))
            check (combinedBadges()) "A title change detached a native badge source"
            permissionFirst.Text <- "A"
            // The shell flashes the button and owns its notification overlay.
            onGroup permissionProbe (fun group ->
                let hwnd = permissionHandles.[1]
                let button = owner (owner hwnd)
                let icon() = Win32Helper.GetWindowIcon(button,IconTypeCodes.ICON_BIG)
                let before = icon()
                check (before<>IntPtr.Zero) "The combined taskbar icon is missing"
                group.flashTab(Tab(hwnd),true)
                check (icon()=before) "Flashing replaced the combined taskbar icon"
                group.flashTab(Tab(hwnd),false)
                check (icon()=before) "Stopping a flash replaced the combined taskbar icon")
            let cloakTarget = onGroup permissionProbe (fun group -> group.topWindow)
            let combinedButton = owner (owner permissionHandles.[1])
            let combinedIcon() = Win32Helper.GetWindowIcon(combinedButton,IconTypeCodes.ICON_BIG)
            let beforeCloak = combinedIcon()
            let mutable cloak = 1
            check (DwmApi.DwmSetWindowAttribute(cloakTarget,13,&cloak,4)=0) "Could not cloak input-isolation fixture"
            try
                onGroup permissionProbe (fun group -> group.main(cloakTarget,WinEvent.EVENT_OBJECT_CLOAKED))
                pumpUntil "A cloaked application left its tab strip visible" (fun () -> onGroup permissionProbe (fun group -> not group.ts.visible))
            finally
                cloak <- 0
                DwmApi.DwmSetWindowAttribute(cloakTarget,13,&cloak,4) |> ignore
            onGroup permissionProbe (fun group -> group.main(cloakTarget,WinEvent.EVENT_OBJECT_UNCLOAKED))
            pumpUntil "An uncloaked application did not restore its tab strip" (fun () -> onGroup permissionProbe (fun group -> group.ts.visible))
            check (owner (owner permissionHandles.[1])=combinedButton && combinedIcon()=beforeCloak)
                  "An app cloaking its own window replaced the group's button or icon"
            Win32Helper.SetWindowAppId(first,"WindowTabs.Tests.Changed")
            onGroup permissionProbe (fun _ -> compatible <- false;permissionPlugin.onZorderChanged())
            check (hasBit first && isNull(Win32Helper.GetWindowAppId second))
                  "Separating buttons did not restore the app style and clear the borrowed AppID"
            check (Win32Helper.GetWindowAppId(first)="WindowTabs.Tests.Changed") "Separating buttons erased a replacement AppID"
            Win32Helper.ClearWindowAppId first
            check (permissionHandles |> List.forall(fun hwnd -> owner hwnd=IntPtr.Zero)) "Incompatible input queues retained taskbar proxy owners"
            check (nativeOrder permissionProbe=permissionHandles) "Taskbar input isolation changed tab membership"
            // #84: the tab menu and the diagnostics report say why the windows keep their buttons.
            check (stateOf permissionProbe=Some DifferentPermissions) "Incompatible permissions were not reported as the reason"
            let changes = onGroup permissionProbe (fun _ -> permissionPlugin.taskbarVisibilityChanges)
            onGroup permissionProbe (fun _ -> for _ in 1..100 do permissionPlugin.onZorderChanged())
            check (onGroup permissionProbe (fun _ -> permissionPlugin.taskbarVisibilityChanges)=changes)
                  "Repeated incompatible-group notifications kept adding already-visible taskbar buttons"
            onGroup permissionProbe (fun _ -> compatible <- true;permissionPlugin.onZorderChanged())
            check (permissionHandles |> List.forall TaskbarProxies.ownsWindow) "Compatible input queues did not resume taskbar combining"
            pumpUntil "Recombining the group did not resume badges" combinedBadges
            // Unowned extra handles must not prevent owned members from keeping their badge group.
            use third = new Form(ShowInTaskbar=false)
            let thirdHwnd = third.Handle
            onGroup permissionProbe (fun _ ->
                let field = typeof<SuperBarPlugin>.GetField("taskbarButton",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                let button = field.GetValue(permissionPlugin) :?> TaskBarButton
                button.startBadges(set [first;second;thirdHwnd]))
            check (combinedBadges()) "An unowned extra member cleared badges for owned members"
            onGroup permissionProbe (fun group -> group.alwaysOnTop <- true)
            check (permissionHandles |> List.forall(fun hwnd -> GroupTopmost.marked hwnd && (OS().windowFromHwnd hwnd).isTopMost))
                  "Pinning a combined group missed a member"
            let leaving = permissionFirst.Handle
            onGroup permissionProbe (fun group ->
                // A final native restack while detaching the taskbar owner can raise the window.
                group.removed.Add(fun hwnd -> (OS().windowFromHwnd hwnd).makeTopMost())
                group.removeDraggedWindow leaving)
            check (not(GroupTopmost.marked leaving || (OS().windowFromHwnd leaving).isTopMost))
                  "Dragging a window out left it pinned after its taskbar owner was released"
        finally
            (permissionProbe :> IGroup).destroy()
            pumpUntil "Permission probe did not finish exit handlers" (fun () -> permissionProbe.isExited && permissionCleanup.IsSet)
        check ((TaskbarCombineStates.tryGet (permissionProbe :> IGroup).hwnd).IsNone) "An exited group kept its taskbar state"
        check (permissionHandles |> List.forall(fun hwnd -> isNull(Win32Helper.GetWindowAppId hwnd))) "A separated window kept a badge AppID"
        check (permissionHandles |> List.forall(fun hwnd -> WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=IntPtr.Zero)) "Taskbar isolation probe left an owner after shutdown"
        check (permissionHandles |> List.map(fun hwnd -> WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_EXSTYLE)) = permissionStyles)
              "Taskbar exit registration changed the application's original window styles"

        // A window running with other rights leaves its strip owned by nothing, so Windows does
        // not raise the strip with it. Activated over another window, the window's tabs came up
        // with it rather than staying under the window it came over.
        do
            use isolated = new Form(Text="Isolated tab",ShowInTaskbar=false)
            use cover = new Form(Text="Covering window",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual)
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            onGroup fixture (fun group -> group.shareInput <- (fun _ -> false))
            try
                isolated.Show()
                (fixture :> IGroup).addWindow(isolated.Handle,false)
                pumpUntil "The isolated window did not join its group" (fun () -> nativeOrder fixture=[isolated.Handle])
                let strip = onGroup fixture (fun group -> group.ts.hwnd)
                check (WinUserApi.GetWindow(strip,GetWindowConstants.GW_OWNER)=IntPtr.Zero) "A strip took an owner whose input it may not share"
                cover.Bounds <- isolated.Bounds
                cover.Show()
                // The group places its strip as the window joins; the cover goes on top after that.
                let settle = Diagnostics.Stopwatch.StartNew()
                while settle.ElapsedMilliseconds<500L do
                    Application.DoEvents()
                    Thread.Sleep(10)
                OS().windowFromHwnd(cover.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
                // Left behind as the strip of a window that went under another.
                OS().windowFromHwnd(strip).insertAfter(cover.Handle)
                let rank hwnd = OS().windowFromHwnd(hwnd).zorder
                check (rank cover.Handle<rank strip)
                      (sprintf "The test could not put a window over the isolated strip: cover %d, strip %d, window %d, strip topmost %b"
                          (rank cover.Handle) (rank strip) (rank isolated.Handle)
                          (WinUserApi.GetWindowLong(strip,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 8L <> 0L))
                let isolatedHwnd = isolated.Handle
                OS().windowFromHwnd(isolatedHwnd).insertAfter(WindowHandleTypes.HWND_TOP)
                onGroup fixture (fun group -> group.main(isolatedHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                pumpUntil (sprintf "An isolated window came to the front without its tabs: strip %d, window %d, cover %d" (rank strip) (rank isolatedHwnd) (rank cover.Handle)) (fun () ->
                    rank strip<rank isolatedHwnd && rank strip<rank cover.Handle)
                // Maximized, or its title bar clicked, a window already in front rises over the strip
                // with no change of foreground; the strip goes back over it. The strip is put just
                // under the window, where that leaves it.
                // The group sees that change of order and may put the strip back before this
                // thread can look, so only where it ends up is checked.
                OS().windowFromHwnd(strip).insertAfter(isolatedHwnd)
                pumpUntil "An isolated window raised over its strip kept its tabs under it" (fun () -> rank strip<rank isolatedHwnd)
                // A click on its tab raises the window and puts the strip back over it in the same
                // step, read here before the group's thread could do anything else: the tabs did
                // not flash.
                OS().windowFromHwnd(strip).insertAfter(isolatedHwnd)
                let afterClick = onGroup fixture (fun group ->
                    group.tabActivate(Tab(isolatedHwnd),false)
                    rank strip,rank isolatedHwnd)
                check (fst afterClick<snd afterClick) (sprintf "A tab clicked raised its window over the strip for a moment: strip %d, window %d" (fst afterClick) (snd afterClick))
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Isolated fixture did not exit" (fun () -> fixture.isExited)

        do
            use fixedForm = new Form(FormBorderStyle=FormBorderStyle.FixedSingle,MaximizeBox=false)
            use other = new Form()
            fixedForm.Show()
            other.Show()
            let a,b = fixedForm.Handle,other.Handle
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for h in [a;b] do (fixture :> IGroup).addWindow(h,false)
                for selected,background in [a,b;b,a;a,b] do
                    onGroup fixture (fun group -> group.tabActivate(Tab(selected),true))
                    pumpUntil "Switching did not park only the background tab" (fun () ->
                        IndependentWindowParking.parked background && Mon.fromHwnd(background).IsNone &&
                        not (IndependentWindowParking.parked selected) && Mon.fromHwnd(selected).IsSome)
                onGroup fixture (fun group -> group.tabActivate(Tab(b),true))
                other.WindowState <- FormWindowState.Maximized
                pumpUntil "The maximized tab did not park its fixed-size neighbour" (fun () -> IndependentWindowParking.parked a && other.WindowState=FormWindowState.Maximized)
                onGroup fixture (fun group -> group.tabActivate(Tab(a),true))
                pumpUntil "The fixed-size tab returned outside the work area" (fun () ->
                    not (IndependentWindowParking.parked a) && Screen.FromHandle(a).WorkingArea.Contains(fixedForm.Bounds))
                let stripAbove = onGroup fixture (fun group -> group.tabAppearance.tabHeight - group.tabAppearance.tabHeightOffset)
                let front = OS().windowFromHwnd b
                let follower = OS().windowFromHwnd a
                pumpUntil "The maximized background remained visible" (fun () -> IndependentWindowParking.parked b && Mon.fromHwnd(b).IsNone)
                check (IndependentWindowParking.returnPoint stripAbove front follower=Some follower.bounds.location)
                      "An off-screen maximized tab changed its neighbour's return point"
                onGroup fixture (fun group -> group.tabActivate(Tab(b),true))
                pumpUntil "The maximized tab did not return to its monitor" (fun () -> Mon.fromHwnd(b).IsSome && front.isMaximized && not (IndependentWindowParking.parked b))
                onGroup fixture (fun group -> group.tabActivate(Tab(a),true))
                pumpUntil "The maximized tab was not parked again" (fun () -> IndependentWindowParking.parked b)
                onGroup fixture (fun group -> group.removeWindow b)
                pumpUntil "Detached window stayed parked" (fun () -> Mon.fromHwnd(b).IsSome && not (IndependentWindowParking.parked b))
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Independent fixture did not exit" (fun () -> fixture.isExited)

        do
            // Each on-screen frame casts a native shadow, even when another covers it (#275).
            use first = new Form()
            use second = new Form()
            use third = new Form()
            let windows = [first;second;third]
            for form in windows do form.Show()
            let handles = windows |> List.map(fun form -> form.Handle)
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            let visibleFrames() = handles |> List.filter(fun hwnd -> Mon.fromHwnd(hwnd).IsSome)
            try
                for hwnd in handles do (fixture :> IGroup).addWindow(hwnd,false)
                pumpUntil "Expected all three frames on screen by default" (fun () ->
                    visibleFrames()=handles && onGroup fixture (fun group -> group.lorder.list.Length=3 && group.isPlacementIdle))
                api.setValue("keepInactiveOffScreen",box true)
                pumpUntil "The global preference missed an existing group" (fun () ->
                    onGroup fixture (fun group -> group.transparentMode))
                for hwnd in handles do
                    onGroup fixture (fun group -> group.tabActivate(Tab(hwnd),true))
                    pumpUntil "A background window could still cast a shadow" (fun () ->
                        visibleFrames()=[hwnd] && onGroup fixture (fun group -> group.topWindow=hwnd && group.isPlacementIdle))
                onGroup fixture (fun group -> group.transparentMode <- false)
                check (api.getValue("keepInactiveOffScreen")=box true) "A group override changed the global preference"
                pumpUntil "Disabling off-screen placement did not restore all three windows" (fun () ->
                    visibleFrames()=handles && onGroup fixture (fun group -> group.isPlacementIdle))
            finally
                api.setValue("keepInactiveOffScreen",box false)
                (fixture :> IGroup).destroy()
                pumpUntil "Shadow fixture did not exit" (fun () -> fixture.isExited)

        do
            use terminal = new Form(Opacity=0.6)
            use browser = new Form(Opacity=0.6)
            terminal.Show()
            browser.Show()
            let a,b = terminal.Handle,browser.Handle
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for hwnd in [a;b] do (fixture :> IGroup).addWindow(hwnd,false)
                onGroup fixture (fun group -> group.tabActivate(Tab(a),true))
                pumpUntil "The translucent window did not come to the front" (fun () ->
                    onGroup fixture (fun group -> group.topWindow=a && group.isPlacementIdle))
                onGroup fixture (fun group -> group.transparentMode <- true)
                let switched front back = Mon.fromHwnd(front).IsSome && Mon.fromHwnd(back).IsNone && IndependentWindowParking.parked back
                pumpUntil "The browser remained behind the translucent window" (fun () -> switched a b)
                terminal.WindowState <- FormWindowState.Maximized
                pumpUntil "The terminal did not maximize" (fun () -> onGroup fixture (fun group -> group.isMaximized.value))
                let select hwnd = onGroup fixture (fun group -> group.tabActivate(Tab(hwnd),true))
                select b
                pumpUntil "Transparency alone lost the shared maximized state" (fun () -> switched b a && browser.WindowState=FormWindowState.Maximized)
                let mutable overlap = None
                let observe _ =
                    if overlap.IsNone && Mon.fromHwnd(a).IsSome && Mon.fromHwnd(b).IsSome then
                        overlap <- Some(terminal.Bounds,browser.Bounds,IndependentWindowParking.parked a,IndependentWindowParking.parked b)
                let observers = [terminal.LocationChanged.Subscribe observe; browser.LocationChanged.Subscribe observe]
                try
                    for front,back in [a,b; b,a; a,b; b,a] do
                        select front
                        pumpUntil "The two maximized translucent tabs did not exchange places" (fun () ->
                            switched front back && onGroup fixture (fun group -> group.topWindow=front && group.isPlacementIdle))
                    check overlap.IsNone (sprintf "Both translucent tabs were on screen during the switch: %A" overlap)
                finally
                    observers |> List.iter(fun observer -> observer.Dispose())
                browser.WindowState <- FormWindowState.Normal
                browser.Size <- Drawing.Size(580,390)
                pumpUntil "The shared frame did not follow the browser" (fun () ->
                    onGroup fixture (fun group -> group.layoutFrame=(OS().windowFromHwnd b).visibleBounds))
                select a
                pumpUntilShowing "Transparency alone lost the restored shared size" (fun () ->
                    sprintf "%A %A, bounds %A / %A, parked %b / %b" terminal.WindowState browser.WindowState terminal.Bounds browser.Bounds
                        (IndependentWindowParking.parked a) (IndependentWindowParking.parked b)) (fun () ->
                    switched a b && terminal.WindowState=FormWindowState.Normal && terminal.Size=browser.Size &&
                    onGroup fixture (fun group -> group.topWindow=a && group.isPlacementIdle))
                onGroup fixture (fun group ->
                    group.keepWindowSizes <- true
                    check (group.layoutFrame=(OS().windowFromHwnd a).visibleBounds)
                          "Enabling independent mode did not use the front window frame")
                let browserSize = browser.Size
                terminal.WindowState <- FormWindowState.Maximized
                pumpUntil "The independent terminal did not maximize" (fun () -> onGroup fixture (fun group -> group.isMaximized.value))
                for front,back in [b,a; a,b] do
                    onGroup fixture (fun group -> group.tabActivate(Tab(front),true))
                    pumpUntil "Both choices did not preserve independent states" (fun () ->
                        switched front back &&
                        terminal.WindowState=FormWindowState.Maximized && browser.WindowState=FormWindowState.Normal && browser.Size=browserSize)
                select b
                pumpUntil "The restored tab did not appear" (fun () -> switched b a)
                pumpUntil "Independent switching left the strip at the previous window frame" (fun () ->
                    onGroup fixture (fun group -> group.bounds.value=Some((OS().windowFromHwnd b).visibleBounds)))
                let work = Screen.FromHandle(b).WorkingArea
                let location = Drawing.Point(work.Left + 90, work.Top + 160)
                browser.Height <- work.Height
                browser.Location <- location
                pumpUntil "The strip did not follow the moved window" (fun () ->
                    onGroup fixture (fun group -> group.layoutFrame=(OS().windowFromHwnd b).visibleBounds))
                for _ in 1..2 do
                    select a
                    pumpUntil "The maximized tab did not return" (fun () -> switched a b)
                    select b
                    pumpUntil "Switching back pulled the restored tab up to the screen edge" (fun () ->
                        switched b a && browser.Location=location)
                browser.Size <- browserSize
                select a
                pumpUntil "The maximized tab did not park its neighbour" (fun () -> switched a b)
                onGroup fixture (fun group -> group.transparentMode <- false)
                check (switched a b && onGroup fixture (fun group -> group.keepWindowSizes && not group.transparentMode))
                      "Clearing always-hide exposed an independent window or changed the size switch"
                select b
                pumpUntil "Size alone changed one of the window states" (fun () ->
                    onGroup fixture (fun group -> group.topWindow=b) &&
                    browser.Size=browserSize && browser.WindowState=FormWindowState.Normal && terminal.WindowState=FormWindowState.Maximized && switched b a)
                select a
                pumpUntil "The maximized terminal did not return" (fun () -> onGroup fixture (fun group -> group.topWindow=a && group.isMaximized.value))
                terminal.WindowState <- FormWindowState.Normal
                pumpUntil "The terminal did not restore" (fun () -> onGroup fixture (fun group -> not group.isMaximized.value))
                onGroup fixture (fun group -> group.keepWindowSizes <- false)
                pumpUntil "Turning off independent mode left the browser parked" (fun () ->
                    Mon.fromHwnd(b).IsSome && not (IndependentWindowParking.parked b) &&
                    (OS().windowFromHwnd b).visibleBounds=(OS().windowFromHwnd a).visibleBounds)
                onGroup fixture (fun group -> group.keepWindowSizes <- true)
                pumpUntil "Independent frames should park the other window without checking always-hide" (fun () ->
                    switched a b && onGroup fixture (fun group -> not group.transparentMode && not group.tabLayout.transparentMode))
                onGroup fixture (fun group -> group.keepWindowSizes <- false)
                pumpUntil "Returning to a shared frame left the other window off-screen" (fun () ->
                    Mon.fromHwnd(b).IsSome && not (IndependentWindowParking.parked b) &&
                    onGroup fixture (fun group -> not group.transparentMode && group.isPlacementIdle))
                onGroup fixture (fun group ->
                    group.transparentMode <- true
                    group.keepWindowSizes <- true
                    group.keepWindowSizes <- false
                    check group.transparentMode "Turning off independent sizing cleared always-hide")
                pumpUntil "Always-hide did not survive returning to a shared frame" (fun () -> switched a b)
                onGroup fixture (fun group ->
                    group.keepWindowSizes <- true
                    group.transparentMode <- false
                    let saved = group.tabLayout
                    group.keepWindowSizes <- false
                    group.applyTabLayout saved
                    check (group.keepWindowSizes && not group.transparentMode) "Restoring independent frames checked always-hide")
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Translucent window fixture did not exit" (fun () -> fixture.isExited)

        do
            use first = new Form()
            use second = new Form()
            use third = new Form()
            let forms = [first;second;third]
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for form in forms do form.Show()
                onGroup fixture (fun group -> group.keepWindowSizes <- true)
                for form in forms do (fixture :> IGroup).addWindow(form.Handle,false)
                let select (form:Form) =
                    let formHwnd = form.Handle
                    onGroup fixture (fun group -> group.tabActivate(Tab(formHwnd),true))
                    pumpUntil "The independent window did not return" (fun () ->
                        Mon.fromHwnd(formHwnd).IsSome && onGroup fixture (fun group -> group.topWindow=formHwnd))
                let area = Screen.FromHandle(first.Handle).WorkingArea
                let frames = forms |> List.mapi(fun i form ->
                    select form
                    let frame = Drawing.Rectangle(area.Left+40+i*90,area.Top+70+i*60,320+i*35,240+i*20)
                    form.Bounds <- frame
                    let formHwnd = form.Handle
                    pumpUntil "The strip did not follow its moved window" (fun () ->
                        onGroup fixture (fun group -> group.layoutFrame=(OS().windowFromHwnd formHwnd).visibleBounds))
                    form,frame)
                for form,frame in frames @ List.rev frames do
                    select form
                    check (form.Bounds=frame) "Switching independent tabs replaced the window's own size or position"
                let carried = third.Handle
                let afterDrop = onGroup fixture (fun group ->
                    TitleBarJoin.settle group [carried] carried 0
                    group.topWindow,group.layoutFrame)
                check (afterDrop=(carried,(OS().windowFromHwnd carried).visibleBounds))
                      "A title-bar drop selected the carried window but left its tabs at the previous window's frame"
                select first
                first.Left <- first.Left + 35
                onGroup fixture (fun group -> group.onExitMoveSize())
                for form,frame in frames.Tail do
                    select form
                    check (form.Bounds=frame) "Dragging an independent tab moved another window"
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Independent position fixture did not exit" (fun () -> fixture.isExited)

        // Maximized, the group's frame is the work area itself, where the window shows: a pixel up
        // and left, the tab shown faded out off its place and a split from it left a pixel of
        // desktop along its right and bottom.
        do
            use first = new Form(Text="First maximized tab",ShowInTaskbar=false)
            use second = new Form(Text="Second maximized tab",ShowInTaskbar=false)
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for form in [second;first] do
                    form.Show()
                    OS().windowFromHwnd(form.Handle).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
                for form in [first;second] do (fixture :> IGroup).addWindow(form.Handle,false)
                let firstHwnd,secondHwnd = first.Handle,second.Handle
                pumpUntil "The maximized fixture did not form its group" (fun () -> (nativeOrder fixture).Length=2)
                // The hidden desktop can leave a tab on top without delivering a foreground
                // event. A switch preview needs two consecutive members, not just a new z-order.
                let select (group:WindowGroup) hwnd =
                    group.tabActivate(Tab hwnd,false)
                    group.foreground <- hwnd
                let switchState() = onGroup fixture (fun group ->
                    sprintf "first=%A second=%A top=%A foreground=%A hidden=%b" firstHwnd secondHwnd
                            group.topWindow group.foreground group.ts.isShrunk)
                onGroup fixture (fun group -> select group firstHwnd)
                pumpUntilShowing "The maximized fixture did not show its first tab" switchState (fun () ->
                    onGroup fixture (fun group -> group.topWindow=firstHwnd && group.foreground=firstHwnd && group.bounds.value.IsSome) &&
                    OS().windowFromHwnd(secondHwnd).isMaximized)
                let work = (Mon.fromHwnd(firstHwnd)).Value.workRect
                let frame,shown = onGroup fixture (fun group -> group.layoutFrame,group.bounds.value)
                check (frame=work && shown=Some work) (sprintf "A maximized group's frame is %A, not its work area %A" frame work)
                let previousStyle = api.getValue "autoHideStyle"
                try
                    api.setValue("autoHideStyle",box "Full")
                    onGroup fixture (fun group -> group.bb.write("autoHideMode","Maximized"))
                    let hidden() = onGroup fixture (fun group -> group.ts.isShrunk)
                    let hover value = onGroup fixture (fun group -> group.bb.write("titleBarHover",value))
                    pumpUntil "Maximized tabs did not auto-hide" (fun () ->
                        onGroup fixture (fun group -> group.ts.hideCollapsedBar && group.ts.isShrunk))
                    hover true
                    check (not (hidden())) "Title hover did not reveal maximized tabs"
                    let pointBelow distance =
                        onGroup fixture (fun group ->
                            let row = group.ts.visibleTabBounds
                            let point = Drawing.Point(row.left+row.width/2,row.bottom+Dpi.scale distance)
                            let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
                            typeof<TabStrip>.GetProperty("pointer",flags).SetValue(group.ts,box(fun () -> point)))
                    pointBelow 14
                    hover false
                    let clock = Diagnostics.Stopwatch.StartNew()
                    pumpUntil "Waiting inside the expanded margin" (fun () -> clock.ElapsedMilliseconds>=550L)
                    check (not (hidden())) "A small overshoot hid the maximized tabs"
                    pointBelow 24
                    clock.Restart()
                    pumpUntil "Waiting for a brief pointer overshoot" (fun () -> clock.ElapsedMilliseconds>=245L)
                    check (not (hidden())) "Maximized tabs collapsed during a brief pointer overshoot"
                    hover true
                    pumpUntil "Waiting out the original hide delay" (fun () -> clock.ElapsedMilliseconds>=450L)
                    check (not (hidden())) "Returning to maximized tabs did not cancel auto-hide"
                    hover false
                    pumpUntil "Maximized tabs stayed open after a sustained leave" hidden
                    api.setValue("autoHideStyle",box "Strip")
                    pumpUntil "The thin strip did not return" (fun () ->
                        onGroup fixture (fun group -> not group.ts.hideCollapsedBar && group.ts.isShrunk))
                    let leaveStrip() =
                        pointBelow 14
                        onGroup fixture (fun group ->
                            let strip = group.ts
                            let row = strip.rowTab(Tab group.topWindow)
                            let x = row.x + row.width/2 - strip.bounds.x
                            let at = IntPtr((2 <<< 16) ||| x)
                            WinUserApi.SendMessage(strip.hwnd,WindowMessages.WM_MOUSEMOVE,IntPtr.Zero,at) |> ignore
                            check (strip.isMouseOver.value && not strip.isShrunk) "The maximized strip did not reveal on hover"
                            WinUserApi.SendMessage(strip.hwnd,WindowMessages.WM_MOUSELEAVE,IntPtr.Zero,IntPtr.Zero) |> ignore
                            check (not strip.isMouseOver.value) "Pointer leave did not clear hover")
                    let staysOpen ms message =
                        clock.Restart()
                        pumpUntil message (fun () -> hidden() || clock.ElapsedMilliseconds>=ms)
                        check (not (hidden())) (sprintf "%s after %d ms" message clock.ElapsedMilliseconds)
                    leaveStrip()
                    staysOpen 550L "The maximized thin strip lost its margin"
                    pointBelow 24
                    pumpUntil "The thin strip stayed open after a sustained leave" hidden
                    onGroup fixture (fun group ->
                        // The margin checks above pump native events for several seconds.
                        group.foreground <- firstHwnd
                        select group secondHwnd)
                    pumpUntilShowing "The tab switch did not reveal the strip" switchState (fun () ->
                        onGroup fixture (fun group -> group.topWindow=secondHwnd && group.foreground=secondHwnd && not group.ts.isShrunk))
                    leaveStrip()
                    staysOpen 1450L "The switch preview ended inside the pointer margin"
                    pointBelow 24
                    pumpUntil "The switch preview stayed open outside the margin" hidden
                finally api.setValue("autoHideStyle",previousStyle)
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Maximized fixture did not exit" (fun () -> fixture.isExited)

        // A tab whose window flashes for attention takes the attention colour, and loses it once
        // its window comes to the front however that happened: by a shortcut or the switcher as
        // much as by a click on the tab.
        do
            use first = new Form(Text="Quiet tab",ShowInTaskbar=false)
            use second = new Form(Text="Tab asking for attention",ShowInTaskbar=false)
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for form in [second;first] do form.Show()
                for form in [first;second] do (fixture :> IGroup).addWindow(form.Handle,false)
                let firstHwnd,secondHwnd = first.Handle,second.Handle
                pumpUntil "The attention fixture did not form its group" (fun () -> (nativeOrder fixture).Length=2)
                OS().windowFromHwnd(firstHwnd).setForeground(false)
                onGroup fixture (fun group -> group.main(firstHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                pumpUntil "The attention fixture did not show its first tab" (fun () -> onGroup fixture (fun group -> group.topWindow=firstHwnd))
                let colour() = onGroup fixture (fun group -> group.ts.attentionColor(Tab(secondHwnd)))
                let attention = onGroup fixture (fun group -> group.tabAppearance.tabFlashBgColor)
                let mutable changes = []
                onGroup fixture (fun group ->
                    let watch = group.flash.Subscribe(fun (Tab hwnd,active) ->
                        if hwnd=secondHwnd then changes <- active::changes)
                    let redraw() = group.shellEvents(secondHwnd,ShellEvent.HSHELL_REDRAW)
                    redraw()
                    redraw()
                    group.shellEvents(secondHwnd,ShellEvent.HSHELL_FLASH)
                    redraw()
                    redraw()
                    group.invokeAsync(fun () -> watch.Dispose()))
                let observed = onGroup fixture (fun _ -> List.rev changes)
                check (observed=[false;true;false]) (sprintf "Redraw batching lost shell event order: %A" observed)
                onGroup fixture (fun group ->
                    group.flashTab(Tab secondHwnd,true)
                    group.quietTemplateStart secondHwnd
                    group.shellEvents(secondHwnd,ShellEvent.HSHELL_FLASH)
                    group.shellEvents(firstHwnd,ShellEvent.HSHELL_FLASH))
                pumpUntil "A template launch muted another tab's attention" (fun () ->
                    onGroup fixture (fun group -> group.ts.attentionColor(Tab firstHwnd)=Some attention))
                check (colour()=None) "A template tab flashed during startup"
                onGroup fixture (fun group ->
                    group.flashTab(Tab firstHwnd,false)
                    group.shellEvents(secondHwnd,ShellEvent.HSHELL_FLASH)
                    group.finishTemplateLaunch()
                    group.shellEvents(secondHwnd,ShellEvent.HSHELL_FLASH)
                    group.shellEvents(firstHwnd,ShellEvent.HSHELL_FLASH))
                pumpUntil "Post-launch shell events did not drain" (fun () ->
                    onGroup fixture (fun group -> group.ts.attentionColor(Tab firstHwnd)=Some attention))
                check (colour()=None) "A queued startup flash coloured the tab after launch"
                OS().windowFromHwnd(secondHwnd).setForeground(false)
                onGroup fixture (fun group -> group.main(secondHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                OS().windowFromHwnd(firstHwnd).setForeground(false)
                onGroup fixture (fun group -> group.main(firstHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                onGroup fixture (fun group ->
                    group.flashTab(Tab firstHwnd,false)
                    group.shellEvents(secondHwnd,ShellEvent.HSHELL_FLASH))
                pumpUntil "A template tab stayed muted after startup" (fun () -> colour()=Some attention)
                OS().windowFromHwnd(secondHwnd).setForeground(false)
                onGroup fixture (fun group -> group.main(secondHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                pumpUntil "A tab brought to the front kept asking for attention" (fun () -> colour()=None)
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Attention fixture did not exit" (fun () -> fixture.isExited)

        // EXPERIMENTAL (ScaleChangeRefresh): before Windows 26H2, a maximized tab taken behind its
        // tab to a monitor of another scale drew nothing more until its state changed. Marked so,
        // it is minimized and maximized once as it comes in front, and the tab in front stays.
        // Whether that makes it draw needs 24H2 and two scales; here only the mechanism is checked.
        do
            use front = new Form(Text="Front tab",ShowInTaskbar=false)
            use behind = new Form(Text="Tab behind",ShowInTaskbar=false)
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            try
                for form in [behind;front] do
                    form.Show()
                    OS().windowFromHwnd(form.Handle).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
                for form in [front;behind] do (fixture :> IGroup).addWindow(form.Handle,false)
                pumpUntil "The refresh fixture did not form its group" (fun () -> (nativeOrder fixture).Length=2)
                let states = ResizeArray<FormWindowState>()
                behind.Resize.Add(fun _ -> states.Add behind.WindowState)
                let stale (group:WindowGroup) =
                    typeof<WindowGroup>.GetField("staleFrames",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(group)
                    :?> Collections.Generic.HashSet<IntPtr>
                let behindHwnd = behind.Handle
                onGroup fixture (fun group -> (stale group).Add behindHwnd |> ignore)
                let comeInFront () =
                    OS().windowFromHwnd(behindHwnd).setForeground(false)
                    onGroup fixture (fun group -> group.main(behindHwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
                comeInFront()
                pumpUntil "A marked tab was not minimized and maximized as it came in front" (fun () ->
                    states.Contains FormWindowState.Minimized && behind.WindowState=FormWindowState.Maximized)
                let settle = Diagnostics.Stopwatch.StartNew()
                while settle.ElapsedMilliseconds<300L do
                    Application.DoEvents()
                    Thread.Sleep(10)
                check (OS().windowFromHwnd(front.Handle).isMaximized && not(OS().windowFromHwnd(front.Handle).isMinimized))
                      "Refreshing a tab minimized the tab in front"
                check (onGroup fixture (fun group -> not((stale group).Contains behindHwnd))) "A refreshed tab stayed marked"
                // Once only: the next time it comes in front it is left as it is.
                let refreshes = states |> Seq.filter((=) FormWindowState.Minimized) |> Seq.length
                comeInFront()
                let settle = Diagnostics.Stopwatch.StartNew()
                while settle.ElapsedMilliseconds<300L do
                    Application.DoEvents()
                    Thread.Sleep(10)
                check ((states |> Seq.filter((=) FormWindowState.Minimized) |> Seq.length)=refreshes) "A tab was refreshed again as it came in front"
                let removed = behind.Handle
                onGroup fixture (fun group ->
                    let refreshing =
                        typeof<WindowGroup>.GetField("refreshing",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(group)
                        :?> Collections.Generic.Dictionary<IntPtr,int64>
                    refreshing.[removed] <- Int64.MaxValue
                    group.removeWindow removed
                    check (not(refreshing.ContainsKey removed)) "A removed window retained its DPI refresh deadline")
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Refresh fixture did not exit" (fun () -> fixture.isExited)

        // Placement failure keeps real windows independent; a later successful attempt may combine them.
        do
            use first = new Form(ShowInTaskbar=false)
            use second = new Form(ShowInTaskbar=false)
            let handles = [first.Handle;second.Handle]
            let fixture = desktopApi.createGroup(false) :?> GroupInfo
            let mutable knownDesktop = None
            let mutable placeSucceeded = false
            let mutable attempts = 0
            let plugin = onGroup fixture (fun group ->
                let plugin = SuperBarPlugin(group.canShareInput,desktopOf=(fun _ -> knownDesktop),
                    placeDesktop=(fun _ -> attempts <- attempts+1;placeSucceeded))
                (plugin :> IPlugin).init()
                plugin)
            try
                for hwnd in handles do (fixture :> IGroup).addWindow(hwnd,false)
                pumpUntil "Unknown desktop did not defer taskbar ownership" (fun () -> nativeOrder fixture=handles)
                check (attempts=0 && (handles |> List.forall(fun hwnd -> not(TaskbarProxies.ownsWindow hwnd))))
                      "Unknown desktop attempted placement or adopted an application"
                check (not(onGroup fixture (fun _ -> plugin.isAwaitingDesktopPlacement))) "Unknown desktop started an automatic retry loop"
                check (onGroup fixture (fun _ -> plugin.combineState)=DesktopUnknown) "An unknown desktop was not reported as the reason"
                onGroup fixture (fun _ -> knownDesktop <- Some desk1;plugin.onZorderChanged())
                check (attempts=1 && (handles |> List.forall(fun hwnd -> not(TaskbarProxies.ownsWindow hwnd))))
                      "Failed desktop placement adopted an application"
                check (onGroup fixture (fun _ -> plugin.isAwaitingDesktopPlacement)) "Failed placement was marked complete"
                check (onGroup fixture (fun _ -> plugin.combineState)=PlacementFailed) "A failed placement was not reported as the reason"
                onGroup fixture (fun _ -> placeSucceeded <- true)
                pumpUntil "Failed placement did not retry and resume combining" (fun () ->
                    handles |> List.forall TaskbarProxies.ownsWindow)
                check (attempts>=2 && not(onGroup fixture (fun _ -> plugin.isAwaitingDesktopPlacement)))
                      "Successful desktop placement retained a retry timer"
                let failedStart = attempts
                let secondHandle = second.Handle
                onGroup fixture (fun group ->
                    placeSucceeded <- false
                    group.removeWindow secondHandle
                    group.addWindow(secondHandle,false))
                pumpUntil "Failed placement did not reach its attempt limit" (fun () ->
                    attempts-failedStart=3 && not(onGroup fixture (fun _ -> plugin.isAwaitingDesktopPlacement)))
                onGroup fixture (fun _ ->
                    for _ in 1..100 do
                        plugin.updateTaskbar()
                        plugin.onForegroundChanged()
                        plugin.onZorderChanged())
                check (attempts-failedStart=3 && not(onGroup fixture (fun _ -> plugin.isAwaitingDesktopPlacement)))
                      "Title/focus/z-order refresh restarted exhausted placement retries"
                check (handles |> List.forall(fun hwnd -> not(TaskbarProxies.ownsWindow hwnd))) "Exhausted retries retained native owners"
                check (onGroup fixture (fun _ -> plugin.combineState)=PlacementFailed) "Exhausted retries were not reported as the reason"
                onGroup fixture (fun _ -> knownDesktop <- Some desk2;placeSucceeded <- true;plugin.onZorderChanged())
                check (attempts-failedStart=4 && (handles |> List.forall TaskbarProxies.ownsWindow))
                      "A changed confirmed desktop did not resume combining"
            finally
                (fixture :> IGroup).destroy()
                pumpUntil "Placement fixture did not exit" (fun () -> fixture.isExited)
            check (handles |> List.forall WinUserApi.IsWindow) "Placement fixture closed an application"

        // A replacement STA may take over before a delayed removal on the previous STA.
        do
            let oldGroup = desktopApi.createGroup(true) :?> GroupInfo
            let newGroup = desktopApi.createGroup(true) :?> GroupInfo
            let forms = [for _ in 1..5 -> new Form(ShowInTaskbar=false)]
            let handles = forms |> List.map(fun form -> form.Handle)
            let a,b,c,d,e = handles.[0],handles.[1],handles.[2],handles.[3],handles.[4]
            let owner hwnd = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
            use releaseSource = new Threading.ManualResetEvent(false)
            try
                for hwnd in [a;b;c] do (oldGroup :> IGroup).addWindow(hwnd,false)
                for hwnd in [d;e] do (newGroup :> IGroup).addWindow(hwnd,false)
                pumpUntil "Owner handoff fixtures did not settle" (fun () ->
                    nativeOrder oldGroup=[a;b;c] && nativeOrder newGroup=[d;e] && (handles |> List.forall TaskbarProxies.ownsWindow))
                let oldOwner = owner a
                // Native ownership can be absent while the replacement prepares its previews.
                // The runtime group claim must still keep a stale source refresh out.
                FollowerPlacement.queue.claim(obj(),a)
                WinUserApi.SetWindowLong(a,WindowLongFieldOffset.GWL_HWNDPARENT,IntPtr.Zero) |> ignore
                forms.Head.Text <- "Claimed by the replacement group"
                pumpUntil "The old group did not refresh the claimed window" (fun () ->
                    onGroup oldGroup (fun group -> group.ts.tabInfo(Tab a).text.Contains("Claimed by the replacement group")))
                check (owner a=IntPtr.Zero) "A stale group adopted a window claimed by its replacement while it had no native owner"
                (newGroup :> IGroup).addWindow(a,false)
                pumpUntil "Replacement group did not adopt the window" (fun () ->
                    nativeOrder newGroup=[d;e;a] && owner a<>oldOwner && TaskbarProxies.ownsWindow a)
                let newOwner = owner a
                // The old group still lists the window until its removal arrives; a refresh there
                // meanwhile (here a title change) must not take the window back.
                forms.Head.Text <- "Moved to the replacement group"
                pumpUntil "The old group did not see the moved window's new title" (fun () ->
                    onGroup oldGroup (fun group -> group.ts.tabInfo(Tab a).text.Contains("Moved to the replacement group")))
                check (owner a=newOwner) (sprintf "The group a window left took it back from its new group: owner %d, new %d, old %d, proxy %b"
                                              ((owner a).ToInt64()) (newOwner.ToInt64()) (oldOwner.ToInt64()) (TaskbarProxies.contains (owner a)))
                let afterCleanup = onGroup oldGroup (fun group -> group.removeWindow a;owner a)
                check (afterCleanup=newOwner) "Old cleanup detached the replacement group's owner"

                let beforeTransfer = owner b
                let mutable sourceHeld = false
                oldGroup.invokeGroup(fun () -> sourceHeld <- true;releaseSource.WaitOne() |> ignore)
                pumpUntil "Source dispatcher was not held for the transfer probe" (fun () -> sourceHeld)
                newGroup.addAfterDetaching(oldGroup,b)
                check (nativeOrder newGroup=[d;e;a] && owner b=beforeTransfer)
                      "Replacement attached before source cleanup completed"
                (newGroup :> IGroup).removeWindow b
                check (not((newGroup :> IGroup).windows.contains((=)b))) "Cancelling a staged transfer retained optimistic membership"
                releaseSource.Set() |> ignore
                pumpUntil "A cancelled transfer was attached after source cleanup" (fun () ->
                    nativeOrder oldGroup=[c] && nativeOrder newGroup=[d;e;a] && owner b=IntPtr.Zero)
                (oldGroup :> IGroup).addWindow(b,false)
                pumpUntil "Cancelled transfer could not be grouped again" (fun () -> nativeOrder oldGroup=[c;b] && TaskbarProxies.ownsWindow b)
                let beforeTransfer = owner b
                releaseSource.Reset() |> ignore
                sourceHeld <- false
                oldGroup.invokeGroup(fun () -> sourceHeld <- true;releaseSource.WaitOne() |> ignore)
                pumpUntil "Source dispatcher was not held for the replacement transfer" (fun () -> sourceHeld)
                newGroup.addAfterDetaching(oldGroup,b)
                check (nativeOrder newGroup=[d;e;a] && owner b=beforeTransfer) "A replacement transfer attached before native cleanup"
                releaseSource.Set() |> ignore
                pumpUntil "Ordered owner transfer did not complete" (fun () ->
                    nativeOrder oldGroup=[c] && nativeOrder newGroup=[d;e;a;b] && TaskbarProxies.ownsWindow b)
                releaseSource.Reset() |> ignore
                sourceHeld <- false
                oldGroup.invokeGroup(fun () -> sourceHeld <- true;releaseSource.WaitOne() |> ignore)
                pumpUntil "Source dispatcher was not held for its exit" (fun () -> sourceHeld)
                (oldGroup :> IGroup).destroy()
                newGroup.addAfterDetaching(oldGroup,c)
                releaseSource.Set() |> ignore
                pumpUntil "Source exit discarded a staged transfer" (fun () ->
                    oldGroup.isExited && nativeOrder newGroup=[d;e;a;b;c] && WinUserApi.IsWindow c)
                // A window gone before it could attach is reported so, on the group's thread: a
                // rebuilt group waits for every transfer to be settled before it restores its split.
                let gone =
                    use closed = new Form()
                    closed.Handle
                let outcome = ref None
                newGroup.addAfterDetaching(oldGroup,gone,afterAdd=(fun added -> outcome.Value <- Some added))
                // The group reports the result on its STA and posts membership cleanup to the desktop.
                pumpUntil "A transfer of a window that is gone did not settle" (fun () ->
                    outcome.Value.IsSome && not newGroup.hasPendingAdds)
                check (outcome.Value=Some false && nativeOrder newGroup=[d;e;a;b;c] && publicOrder newGroup=[d;e;a;b;c])
                      "A transfer of a window that is gone was reported as added or kept as a member"
            finally
                releaseSource.Set() |> ignore
                for fixture in [oldGroup;newGroup] do
                    if not fixture.isExited then
                        onGroup fixture (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
                        (fixture :> IGroup).destroy()
                pumpUntil "Owner handoff fixtures did not exit" (fun () -> oldGroup.isExited && newGroup.isExited)
                for form in forms do form.Dispose()
        api.setValue("tabPosition",box "Right")
        api.setValue("tabColumnWidth",box 280)
        let defaults = desktopApi.createGroup(false) :?> GroupInfo
        check (onGroup defaults (fun group -> group.ts.dock,group.ts.columnWidth)=(TabDockRight,280))
              "New group ignored the saved tab defaults"
        onGroup defaults (fun group ->
            let original = group.tabLayout
            check (not original.iconOnly) "A titled group's layout claimed icons only"
            group.applyTabLayout {original with inheritWidth=false;inheritIcons=false;inheritDock=false;dock=TabDockLeft; columnWidth=300; iconOnly=true}
            check (group.isIconOnly && group.tabLayout.iconOnly) "Restoring a vertical icons-only layout showed titles"
            group.ts.columnWidth <- 320
            check group.isIconOnly "Changing column width programmatically discarded icons-only mode"
            group.applyTabLayout original
            check (not group.isIconOnly) "Replaying a titled layout kept icons only"
            group.isIconOnly <- true
            group.isIconOnly <- false
            check (not group.isIconOnly) "The group's Show tab titles override stopped working")
        api.setValue("tabPosition",box "Left")
        api.setValue("tabColumnWidth",box 320)
        for info in [source;target;combined;defaults] do
            pumpUntil "Global layout settings did not update an existing group" (fun () ->
                onGroup info (fun group -> group.ts.dock,group.ts.columnWidth)=(TabDockLeft,320))
        (defaults :> IGroup).destroy()
        pumpUntil "Default layout group did not exit" (fun () -> defaults.isExited)
        api.setValue("tabPosition",box "Horizontal")
        api.setValue("tabColumnWidth",box 220)
        // Hidden real HWNDs avoid changing the user's foreground window. Exercise
        // the production group and tab-strip implementations on their own STAs.
        let forms = [ for name in ["First"; "Second"; "Third"] ->
                        new Form(Text=name, ShowInTaskbar=false,
                                 StartPosition=FormStartPosition.Manual,
                                 Location=Drawing.Point(-20000,-20000), Size=Drawing.Size(640,480)) ]
        let handles = forms |> List.map (fun form -> form.Handle)
        let a,b,c = handles.[0],handles.[1],handles.[2]
        try
            forms.[0].Show()
            let original = forms.[0].Bounds
            let mutable sawToolStyle = false
            use standalone =
                { new Form(StartPosition=FormStartPosition.Manual,Bounds=original) with
                    override this.WndProc(message) =
                        // SetWindowLong sends WM_STYLECHANGED directly, bypassing WinForms.UpdateStyles.
                        if message.Msg=0x7D && int message.WParam = -20 &&
                           WinUserApi.GetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& int64 WindowsExtendedStyles.WS_EX_TOOLWINDOW<>0L then
                            sawToolStyle <- true
                        base.WndProc(&message) }
            standalone.Show()
            let style() = WinUserApi.GetWindowLong(standalone.Handle,WindowLongFieldOffset.GWL_EXSTYLE)
            let before = style(),standalone.Bounds,WinUserApi.GetForegroundWindow()
            TaskbarRegistration.refresh standalone.Handle
            check sawToolStyle "A standalone window did not refresh its shell style"
            let after = style(),standalone.Bounds,WinUserApi.GetForegroundWindow()
            check (standalone.Visible && after=before)
                  (sprintf "Shell refresh changed the window: %A -> %A, visible=%b" before after standalone.Visible)
            standalone.Owner <- forms.[0]
            sawToolStyle <- false
            TaskbarRegistration.refresh standalone.Handle
            check (not sawToolStyle) "Shell registration repair touched an owned window"
            standalone.Close()
            for hwnd in [a;b] do BatchDragWindows.hide hwnd
            check (not(WinUserApi.IsWindowVisible a)) "A dragged window was left visible"
            for hwnd in [a;b] do WindowGroupToken.recoverAfterRestart (OS().windowFromHwnd hwnd)
            check (WinUserApi.IsWindowVisible a && forms.[0].Bounds=original && not(WinUserApi.IsWindowVisible b))
                  "Drag recovery moved a window or showed one that was already hidden"
            forms.[0].Hide()
            let restored = Collections.Generic.List<IntPtr>()
            onGroup source (fun _ -> (TaskbarRestorePlugin(restored.Add) :> IPlugin).init())
            api.setValue("singleTabMode",box "Full")
            pumpUntil "The first tab would flash before hiding" (fun () -> onGroup source (fun group -> group.ts.isShrunk && group.ts.hideCollapsedBar))
            (source :> IGroup).addWindow(a,false)
            pumpUntil "The single window did not join" (fun () -> nativeOrder source=[a])
            check (onGroup source (fun group -> group.ts.isShrunk && group.ts.hideCollapsedBar)) "A single window kept its tab"
            let titleHover value = onGroup source (fun group -> group.bb.write("titleBarHover",value))
            let hidden() = onGroup source (fun group -> group.ts.isShrunk)
            titleHover true
            check (hidden()) "Title hover revealed a fully hidden single tab"
            titleHover false
            api.setValue("singleTabMode",box "Strip")
            pumpUntil "Single-tab strip did not override Never" (fun () -> onGroup source (fun group -> group.ts.isShrunk && not group.ts.hideCollapsedBar))
            titleHover true
            check (hidden()) "Title hover opened a thin strip"
            titleHover false
            api.setValue("singleTabMode",box "Follow")
            pumpUntil "Follow ignored Never" (fun () -> not (hidden()))
            api.setValue("autoHideStyle",box "Full")
            api.setValue("autoHideMode",box "Always")
            pumpUntil "The single tab did not follow full auto-hide" (fun () -> onGroup source (fun group -> group.ts.isShrunk && group.ts.hideCollapsedBar))
            titleHover true
            check (hidden()) "Title hover revealed a single tab following full auto-hide"
            titleHover false
            api.setValue("autoHideMode",box "Never")
            api.setValue("autoHideStyle",box "Strip")
            api.setValue("singleTabMode",box "Full")
            pumpUntil "Single tab did not hide again" hidden
            api.setValue("titleBarDrop",box "Off")
            onGroup source (fun group -> group.onEnterMoveSize())
            check (onGroup source (fun group -> not group.ts.isShrunk)) "Moving a lone window did not reveal its tab with title-bar grouping off"
            let released = Diagnostics.Stopwatch.StartNew()
            onGroup source (fun group -> group.onExitMoveSize())
            pumpUntil "The tab stayed open after moving a lone window" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            check (released.ElapsedMilliseconds>=450L) "The tab hid before the pointer could reach it after a move"
            let dropTarget = onGroup source (fun group -> dragTargetFor group.ts.hwnd)
            dropTarget.dragBegin()
            pumpUntil "A tab drag did not reveal the hidden drop target" (fun () -> onGroup source (fun group -> not group.ts.isShrunk))
            dropTarget.dragEnd()
            pumpUntil "A cancelled drag left the single tab visible" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            onGroup source (fun group -> group.bb.write("renamingTab",true))
            check (onGroup source (fun group -> not group.ts.isShrunk)) "Renaming did not reveal a hidden single tab"
            onGroup source (fun group -> group.bb.write("renamingTab",false))
            pumpUntil "Finishing a rename left the single tab open" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            (source :> IGroup).addWindow(b,false)
            pumpUntil "A second window did not restore the tab bar" (fun () -> onGroup source (fun group -> not group.ts.isShrunk && not group.ts.hideCollapsedBar))
            (source :> IGroup).addWindow(c,false)
            api.setValue("singleTabMode",box "Follow")
            pumpUntil "Native group did not acquire three windows" (fun () -> nativeOrder source = handles)
            pumpUntil "Desktop registry did not acquire three windows" (fun () -> publicOrder source = handles)
            checkStripOwner source
            check (onGroup source (fun _ -> restored |> Seq.toList) = handles)
                  "Startup grouping did not reclaim every ordinary taskbar button"
            api.setValue("showTabsOnSwitch",box true)
            api.setValue("autoHideMode",box "Always")
            onGroup source (fun group -> group.foreground <- IntPtr.Zero)
            pumpUntil "Automatic hiding did not collapse the group" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            api.setValue("autoHideStyle",box "Full")
            pumpUntil "Fully hidden group kept the strip" (fun () -> onGroup source (fun group -> group.ts.hideCollapsedBar))
            titleHover true
            check (not (hidden())) "Title hover did not reveal the group"
            titleHover false
            pumpUntil "Leaving the title kept the group open" hidden
            api.setValue("autoHideStyle",box "Strip")
            pumpUntil "Switching back did not restore the thin strip" (fun () -> onGroup source (fun group -> not group.ts.hideCollapsedBar))
            titleHover true
            check (hidden()) "Title hover opened a multi-window thin strip"
            titleHover false
            onGroup source (fun group -> group.foreground <- a)
            check (onGroup source (fun group -> group.ts.isShrunk)) "Entering the group opened auto-hidden tabs"
            onGroup source (fun group -> group.foreground <- b)
            pumpUntil "Switching between group tabs did not show its tabs" (fun () -> onGroup source (fun group -> not group.ts.isShrunk))
            onGroup source (fun group -> group.foreground <- IntPtr.Zero)
            pumpUntil "Leaving the group for another screen or tray kept the switch peek open" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            onGroup source (fun group -> group.foreground <- a)
            check (onGroup source (fun group -> group.ts.isShrunk)) "Returning from another window reopened auto-hidden tabs"
            api.setValue("showTabsOnSwitch",box false)
            onGroup source (fun group -> group.foreground <- b)
            check (onGroup source (fun group -> group.ts.isShrunk)) "Disabled switch reveals still opened auto-hidden tabs"
            api.setValue("showTabsOnSwitch",box true)
            onGroup source (fun group -> group.foreground <- IntPtr.Zero)
            pumpUntil "Leaving the group did not finish hiding its tabs" (fun () -> onGroup source (fun group -> group.ts.isShrunk))
            onGroup source (fun group -> group.removeWindow c;group.addWindow(c,false))
            pumpUntil "Regrouping did not restore its window" (fun () -> nativeOrder source=handles)
            check (onGroup source (fun group -> group.ts.isShrunk)) "A background z-order change opened auto-hidden tabs"
            api.setValue("autoHideMode",box "Never")
            let localLayout = {border=None;dock=TabDockRight;columnWidth=264;inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabRight;insideAlignment=TabCenter;transparentMode=false;keepWindowSizes=false;iconOnly=false;position=None}
            onGroup source (fun group -> group.applyTabLayout localLayout)
            api.setValue("tabPosition",box "Left")
            check (onGroup source (fun group -> group.tabLayout)=localLayout) "Global position replaced the group choice"
            onGroup source (fun group -> group.run UseGlobalDock)
            pumpUntil "Resetting position did not keep both alignment choices" (fun () ->
                onGroup source (fun group -> group.tabLayout)={localLayout with inheritDock=true;dock=TabDockLeft})
            api.setValue("tabColumnWidth",box 320)
            check (onGroup source (fun group -> group.ts.columnWidth)=264) "Global width replaced a resized group"
            onGroup source (fun group -> group.run UseGlobalWidth)
            let updatedLayout = {localLayout with inheritWidth=true;inheritDock=true;dock=TabDockLeft;columnWidth=320}
            pumpUntil "Reset did not restore the latest global width" (fun () ->
                onGroup source (fun group -> group.tabLayout)=updatedLayout)
            check (handles |> List.forall(fun hwnd -> WindowTabLayout.read hwnd=Some updatedLayout))
                  "Live global settings left stale remembered window layouts"
            api.setValue("tabPosition",box "Horizontal")
            api.setValue("tabColumnWidth",box 220)
            pumpUntil "Switching back to Top did not update the live group" (fun () ->
                onGroup source (fun group -> group.ts.dock,group.ts.columnWidth)=(TabDockTop,220))
            onGroup source (fun group -> group.ts.setAlignment(TabUp,TabLeft);group.ts.setAlignment(TabDown,TabLeft))
            let beforeDuplicate = onGroup source (fun _ -> restored.Count)
            (source :> IGroup).addWindow(a,false)
            check (nativeOrder source = handles) "Duplicate add created a duplicate tab"
            check (publicOrder source = handles) "Duplicate add corrupted desktop membership"
            check (onGroup source (fun _ -> restored.Count) = beforeDuplicate) "Duplicate grouping repeatedly restored a taskbar button"
            (source :> IGroup).removeWindow b
            (source :> IGroup).addWindow(b,false)
            pumpUntil "Queued remove-then-add lost the window" (fun () -> nativeOrder source = [a;c;b] && publicOrder source = [a;c;b])
            onGroup source (fun group -> group.ts.moveTab(Tab(c),0))
            pumpUntil "Tab reorder did not reach desktop registry" (fun () -> publicOrder source = [c;a;b])
            check (nativeOrder source = [c;a;b]) "Native tab order differs from registry"

            (source :> IGroup).removeWindow b
            pumpUntil "Pinned insertion fixture did not detach" (fun () -> publicOrder source=[c;a])
            PinnedTabs.set b true
            try
                (source :> IGroup).addWindow(b,false)
                pumpUntil "Pinned insertion did not synchronize the full strip order" (fun () ->
                    nativeOrder source=[b;c;a] && publicOrder source=[b;c;a])
            finally PinnedTabs.set b false
            onGroup source (fun group -> group.ts.moveTab(Tab(b),2))
            pumpUntil "Pinned insertion fixture did not restore order" (fun () -> publicOrder source=[c;a;b])

            // The detach completion is observed before attaching to the other STA.
            (source :> IGroup).removeWindow b
            pumpUntil "Detach did not remove source membership" (fun () -> publicOrder source = [c;a])
            (target :> IGroup).addWindow(b,false)
            pumpUntil "Attach did not update target membership" (fun () -> nativeOrder target = [b] && publicOrder target = [b])
            check (nativeOrder source = [c;a]) "Transfer changed unrelated source tabs"
            check ((desktop.findGroupContainingHwnd b).Value.hwnd = target.hwnd) "Transferred window resolves to wrong group"
            checkStripOwner source
            checkStripOwner target

            // A dead foreign HWND is removed by reconciliation; exercise that
            // removal after destruction rather than only while the HWND is valid.
            let beforeClose = onGroup source (fun _ -> restored.Count)
            forms.[2].Dispose()
            check (not(WinUserApi.IsWindow c)) "Helper window did not close"
            (source :> IGroup).removeWindow c
            pumpUntil "Closed window left a stale tab" (fun () -> nativeOrder source = [a] && publicOrder source = [a])
            onGroup source (fun group -> group.removeWindow(c))
            check (nativeOrder source = [a]) "Repeated removal damaged remaining tabs"
            check (onGroup source (fun _ -> restored.Count) = beforeClose) "Taskbar restoration used a destroyed window"

            for info in [source;target;combined] do
                for hwnd in publicOrder info do (info :> IGroup).removeWindow hwnd
                pumpUntil "Group did not empty" (fun () -> nativeOrder info = [] && publicOrder info = [])
            check (WinUserApi.IsWindow a && WinUserApi.IsWindow b) "Ungrouping closed application windows"

            // A new window is the group's foreground before it joins; its tab info
            // reaches the combined taskbar button before its tab reaches the strip.
            use joining = new Form(Text="Joining", ShowInTaskbar=false, StartPosition=FormStartPosition.Manual,
                                   Location=Drawing.Point(-20000,-20000), Size=Drawing.Size(640,480))
            let d = joining.Handle
            for hwnd in [a;b] do (combined :> IGroup).addWindow(hwnd,false)
            pumpUntil "Combined group did not acquire two windows" (fun () -> nativeOrder combined = [a;b])
            // Off screen, the group saves no placement; its previews still need the window's area.
            let area,top = onGroup combined (fun group -> group.previewArea, group.topWindow)
            check (not area.size.isEmptyArea && area = OS().windowFromHwnd(top).bounds) (sprintf "A group never on screen has no preview area: %A" area)
            // The window standing in for the group on the taskbar is an Alt+Tab window the switcher must skip.
            let proxies() = OS().windowsInZorder.where(fun w -> TaskbarProxies.contains w.hwnd).map(fun w -> w.hwnd).list
            let proxy = proxies() |> List.filter(fun hwnd -> OS().windowFromHwnd(hwnd).isAltTabWindow)
            check (proxy.Length=1) "Combined group's taskbar window is not known as a taskbar proxy"
            // A joining window's first details come with its added event; announcing them as a change
            // as well updated the taskbar twice for every window at startup.
            let detailChanges = ref 0
            onGroup combined (fun group ->
                group.tabInfoChanged.Add(fun hwnd -> if hwnd=d then detailChanges.Value <- detailChanges.Value+1)
                group.foreground <- d
                group.addWindow(d,false))
            check (detailChanges.Value=0) "A joining window's first details were announced as a change"
            check (nativeOrder combined = [a;b;d]) "Combined taskbar button failed a foreground window joining its group"
            // Without taskbar buttons of their own the windows would show on every virtual desktop.
            // Owned by distinct preview proxies they do not share Peek contents, and the previews are
            // owned by the group's taskbar window: an ownerless preview has no desktop, so its window
            // showed on all of them.
            let owner hwnd = WinUserApi.GetWindow(hwnd, GetWindowConstants.GW_OWNER)
            pumpUntil "A combined group's windows are not owned by its preview windows" (fun () ->
                [a;b;d] |> List.forall(fun hwnd -> TaskbarProxies.ownsWindow hwnd && TaskbarProxies.contains (owner(owner hwnd))))
            check ([a;b;d] |> List.map owner |> List.distinct |> List.length = 3) "Combined tabs share a native Peek owner"
            // Each preview sits below the window it owns. Above it, activating the window raised
            // nothing and it stayed under the other tabs.
            let below (window:IntPtr) (other:IntPtr) =
                let rec scan (h:IntPtr) = h<>IntPtr.Zero && (h=other || scan (WinUserApi.GetWindow(h,GetWindowConstants.GW_HWNDNEXT)))
                scan (WinUserApi.GetWindow(window,GetWindowConstants.GW_HWNDNEXT))
            check ([a;b;d] |> List.forall(fun hwnd -> below hwnd (owner hwnd))) "A preview is above the window it owns"
            check (FilterService().isValidOwner(OS().windowFromHwnd d)) "The filter drops windows a combined group owns"
            match WindowCloaking.TryGetDesktopId(proxy.Head) with
            | true, desktop -> check (VirtualDesktop.desktopId d = Some desktop) "A combined group's window is not on its taskbar window's desktop"
            | _ -> ()
            // Moving a maximized owned window restores its followers without activation,
            // which can raise one above it before the move-end notification arrives.
            let moving = onGroup combined (fun group -> group.topWindow)
            let tabsBeforeMove = nativeOrder combined
            onGroup combined (fun group -> group.onEnterMoveSize())
            pumpUntil "Move followers did not settle" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
            let follower = tabsBeforeMove |> List.find ((<>) moving)
            OS().windowFromHwnd(follower).insertAfter(WindowHandleTypes.HWND_TOP)
            onGroup combined (fun group -> group.main(follower,WinEvent.EVENT_OBJECT_REORDER))
            onGroup combined (fun group -> group.main(moving,WinEvent.EVENT_SYSTEM_MOVESIZEEND))
            pumpUntil "A reordered follower swallowed move-end and left the strip hidden" (fun () ->
                onGroup combined (fun group -> group.ts.visible))
            check (nativeOrder combined = tabsBeforeMove) "Moving a combined group changed its tab positions"
            // Activating a window raises every window of the group's taskbar window, each just above
            // its preview, in the previews' order. The group stacks its windows without their owners;
            // previews left behind brought an old order back at the next activation, a tab behind
            // a split over a pane.
            for hwnd in [a;b;d] do WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
            let stacked = onGroup combined (fun group -> group.zorder.value.list) |> List.rev
            OS().windowFromHwnd(stacked.Head).insertAfter(WindowHandleTypes.HWND_TOP)
            for above,hwnd in List.pairwise stacked do OS().windowFromHwnd(hwnd).insertAfter(above)
            onGroup combined (fun group -> group.main(stacked.Head,WinEvent.EVENT_OBJECT_REORDER))
            pumpUntil "A preview stayed where its window was before it was stacked" (fun () ->
                [a;b;d] |> List.forall(fun hwnd -> WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDNEXT)=owner hwnd))
            let raised = stacked.[1]
            WinUserApi.SetWindowPos(raised,WindowHandleTypes.HWND_TOP,0,0,0,0,
                SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            let rank hwnd = OS().windowFromHwnd(hwnd).zorder
            check (rank raised < rank stacked.[0] && rank stacked.[0] < rank stacked.[2])
                  (sprintf "Raising a tab reordered the others: %A" ([a;b;d] |> List.sortBy rank))
            // Exercise the group hooks as well as the worker: no mouse move events
            // or later tab click are available to repair keyboard snapping.
            let keyboardSource = OS().windowFromHwnd(a)
            for hwnd in [a;b;d] do WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
            keyboardSource.setForeground(false)
            onGroup combined (fun group -> group.tabActivate(Tab(a),false))
            // The group spreads a maximize only from its top window, and Windows may refuse this test
            // the foreground, as on a busy desktop or a CI runner: the tab is put on top without it.
            keyboardSource.insertAfter(WindowHandleTypes.HWND_TOP)
            onGroup combined (fun group -> group.main(a,WinEvent.EVENT_OBJECT_REORDER))
            pumpUntilShowing "The originating tab did not come to the front"
                (fun () -> sprintf "top %A, foreground %A" (onGroup combined (fun group -> group.topWindow)) (WinUserApi.GetForegroundWindow()))
                (fun () -> onGroup combined (fun group -> group.topWindow=a))
            checkStripOwner combined
            let titleA,titleB = forms.[0].Text,forms.[1].Text
            forms.[0].Text <- "Home - File Explorer"
            forms.[1].Text <- "Home - File Explorer"
            for target in [b;a;b;a] do
                combined.activateFromSwitcher target
                pumpUntil "Switcher activation did not raise the requested same-title window" (fun () ->
                    onGroup combined (fun group -> group.topWindow=target))
            // Finish the switcher's delayed foreground confirmation before testing unrelated placement.
            let settled = Diagnostics.Stopwatch.StartNew()
            while settled.ElapsedMilliseconds<200L do
                Application.DoEvents()
                Thread.Sleep(5)
            forms.[0].Text <- titleA
            forms.[1].Text <- titleB
            // From windows a user could have, on screen: these were made off screen, and Windows had
            // parked them a pixel inside the screen's corner, (1023,719) on a CI runner's small
            // screen, where maximizing the one in front did not hold.
            let start =
                let work = Screen.PrimaryScreen.WorkingArea
                Rect(Pt(work.Left+100,work.Top+100),Sz(640,480))
            keyboardSource.move(start)
            pumpUntilShowing "Combined followers did not reach the starting frame"
                (fun () -> [a;b;d] |> List.map(fun hwnd -> sprintf "%A" (OS().windowFromHwnd(hwnd).bounds)) |> String.concat "; ")
                (fun () ->
                    onGroup combined (fun group -> group.isPlacementIdle) &&
                    [a;b;d] |> List.forall (fun hwnd -> OS().windowFromHwnd(hwnd).bounds=start))
            // A browser opening a link can raise its existing window without taking keyboard focus.
            // The strip follows the window that surfaced, even if the page title arrives first.
            do
                let active = WinUserApi.GetActiveWindow()
                let foreground = WinUserApi.GetForegroundWindow()
                let selected hwnd = onGroup combined (fun group ->
                    group.topWindow=hwnd && group.ts.zorder.head=Tab hwnd &&
                    (snd group.ts.tabSprites.head).id=Tab hwnd && owner group.hwnd=hwnd)
                forms.[1].Text <- "Background page"
                pumpUntil "The background title did not reach the strip" (fun () ->
                    onGroup combined (fun group -> group.ts.tabInfo(Tab b).text="Background page"))
                check (selected a) "A title change selected a background window"
                for hwnd in [b;d;a] do
                    OS().windowFromHwnd(hwnd).raise()
                    if hwnd=d then joining.Text <- "Opened link"
                    pumpUntil "A group member raised without activation kept the previous tab highlighted" (fun () -> selected hwnd)
                check (WinUserApi.GetActiveWindow()=active && WinUserApi.GetForegroundWindow()=foreground)
                      "Following a raised window stole keyboard focus"
                check (nativeOrder combined=tabsBeforeMove) "Following a raised window moved the tabs"
                forms.[1].Text <- titleB
                joining.Text <- "Joining"
            // A taskbar update while followers are aligning must not move a transiently raised
            // follower's preview above the active tab's preview; settling restores stacking and previews.
            do
                let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
                let reconcileField = typeof<WindowGroup>.GetField("reconcilePlacementState", flags)
                let finishMethod = typeof<WindowGroup>.GetMethod("finishPlacementReconciliation", flags)
                let infoEvent = typeof<WindowGroup>.GetField("tabInfoChangedEvent", flags)
                onGroup combined (fun group -> reconcileField.SetValue(group, true))
                try
                    OS().windowFromHwnd(b).insertAfter(WindowHandleTypes.HWND_TOP)
                    onGroup combined (fun group ->
                        (infoEvent.GetValue(group) :?> Event<IntPtr>).Trigger(b))
                    check (onGroup combined (fun group -> group.topWindow=a)) "A temporary raise during placement selected the follower"
                    check (OS().windowFromHwnd(owner a).zorder < OS().windowFromHwnd(owner b).zorder)
                          "Updating the taskbar during follower placement moved a follower's preview above the active tab's preview"
                finally
                    onGroup combined (fun group -> finishMethod.Invoke(group, [||]) |> ignore)
                check (keyboardSource.zorder < OS().windowFromHwnd(b).zorder &&
                       OS().windowFromHwnd(owner a).zorder < OS().windowFromHwnd(owner b).zorder)
                      "Settling follower placement did not restore the originating tab and its preview ahead of the follower"
                // Both followers can land just below the same active tab, in reverse order.
                onGroup combined (fun group ->
                    let order = group.zorder.value.list
                    let stacking() = order |> List.sortBy (OS().windowZorders.find)
                    reconcileField.SetValue(group, true)
                    OS().windowFromHwnd(order.[2]).insertAfter(order.Head)
                    check (stacking() = [order.Head;order.[2];order.[1]]) "The placement fixture did not swap the two followers"
                    finishMethod.Invoke(group, [||]) |> ignore
                    check (stacking() = order && group.zorder.value.list = order)
                          "Settling placement left the followers out of order behind the active tab")
            for attempt in 1..3 do
                keyboardSource.showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
                let followerState() =
                    let window hwnd =
                        let w = OS().windowFromHwnd(hwnd)
                        sprintf "%d maximized=%b minimized=%b bounds=%A" (hwnd.ToInt64()) w.isMaximized w.isMinimized w.bounds
                    sprintf "round %d, top %A, placement idle=%b; %s" attempt (onGroup combined (fun group -> group.topWindow))
                        (onGroup combined (fun group -> group.isPlacementIdle))
                        ([a;b;d] |> List.map window |> String.concat "; ")
                pumpUntilShowing "Combined followers did not maximize" followerState (fun () ->
                    onGroup combined (fun group -> group.isPlacementIdle) &&
                    [a;b;d] |> List.forall (fun hwnd -> OS().windowFromHwnd(hwnd).isMaximized))
                let stackingState() =
                    let pa,pb,pd = owner a, owner b, owner d
                    let strip = onGroup combined (fun g -> g.hwnd)
                    [("a",a);("pa",pa);("b",b);("pb",pb);("d",d);("pd",pd);("strip",strip)]
                    |> List.map(fun (name,h) -> sprintf "%s=%d" name (OS().windowFromHwnd(h).zorder))
                    |> String.concat ", "
                check ([b;d] |> List.forall(fun hwnd -> keyboardSource.zorder<OS().windowFromHwnd(hwnd).zorder))
                      (sprintf "Maximizing several owned followers covered the originating tab (%s)" (stackingState()))
                check ([b;d] |> List.forall(fun hwnd -> OS().windowFromHwnd(owner a).zorder<OS().windowFromHwnd(owner hwnd).zorder))
                      (sprintf "Maximizing several owned followers left a follower's preview above the originating tab's preview (%s)" (stackingState()))
                check (nativeOrder combined=tabsBeforeMove && onGroup combined (fun group -> group.topWindow=a)) "Returning from half-screen to maximized changed the active tab or tab positions"
                check (WinUserApi.GetActiveWindow()=a) "Returning from half-screen to maximized activated a follower"
                pumpUntil "Returning from half-screen to maximized left the strip hidden or behind its owner" (fun () ->
                    onGroup combined (fun group ->
                        let strip = OS().windowFromHwnd(group.hwnd)
                        strip.isVisible && strip.zorder<keyboardSource.zorder))
                keyboardSource.showWindow(ShowWindowCommands.SW_SHOWNORMAL)
                keyboardSource.move(snapped)
                pumpUntil "Combined followers did not reach the snapped frame" (fun () ->
                    onGroup combined (fun group -> group.isPlacementIdle) &&
                    [a;b;d] |> List.forall (fun hwnd -> OS().windowFromHwnd(hwnd).bounds=snapped))
                check (nativeOrder combined=tabsBeforeMove) "Keyboard snapping changed the tab positions"
                check (onGroup combined (fun group -> group.topWindow=a)) "Keyboard snapping displaced the originating tab"
                check (WinUserApi.GetActiveWindow()=a) "Keyboard snapping activated a follower"
                check (onGroup combined (fun group ->
                    let strip = OS().windowFromHwnd(group.hwnd)
                    strip.isVisible && strip.zorder<keyboardSource.zorder)) "Keyboard snapping left the strip hidden behind its window"
            // Restored without activation, an owned tab rises above the one in front. Restoring the
            // group keeps the tab it is restored from in front and the order of the others.
            let zorder() = onGroup combined (fun group -> group.zorder.value.list)
            let before = zorder()
            onGroup combined (fun group -> group.minimizeAll())
            pumpUntil "A combined group did not minimize" (fun () -> before |> List.forall WinUserApi.IsIconic)
            pumpUntil "A minimized combined group lost its tab order" (fun () -> zorder() = before)
            let sendGroupCommand (command:int) =
                let host = owner(owner before.Head)
                check (TaskbarProxies.contains host) "Missing combined taskbar host"
                WinUserApi.SendMessage(host,WindowMessages.WM_SYSCOMMAND,IntPtr(command),IntPtr.Zero) |> ignore
            let groupCommand command = onGroup combined (fun _ -> sendGroupCommand command)
            try
                pumpUntil "Combined minimize did not finish" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
                groupCommand SystemMenuCommandValues.SC_MINIMIZE
                onGroup combined (fun _ -> ())
                pumpUntil "Repeated taskbar minimize did not settle" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
                check (before |> List.forall WinUserApi.IsIconic) "A repeated taskbar minimize restored a grouped window"
                WinUserApi.ShowWindow(before.Head, ShowWindowCommands.SW_RESTORE) |> ignore
                pumpUntil "A combined group did not restore with its tab" (fun () -> before |> List.forall (WinUserApi.IsIconic >> not))
                // Follower alignment can outlast the 150 ms retry guard. Send the duplicate
                // on the group thread as soon as restoration finishes, then check placement.
                pumpUntilShowing "Combined group did not restore in its original order"
                    (fun () -> sprintf "order %A, expected %A" (zorder()) before) (fun () ->
                        onGroup combined (fun group ->
                            if group.isChangingMinimizeState || group.zorder.value.list<>before then false else
                            check group.wasRecentlyExternallyRestored "External restore did not arm the taskbar retry guard"
                            simulatedForeground <- Some before.Head
                            sendGroupCommand SystemMenuCommandValues.SC_RESTORE
                            // The group STA is busy until after the grace period. This is still a retry.
                            Thread.Sleep(225)
                            true))
                onGroup combined (fun _ -> ())
                pumpUntil "Repeated taskbar restore did not settle" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
                check (before |> List.forall (WinUserApi.IsIconic >> not)) "A repeated taskbar restore minimized a grouped window"
                check (zorder()=before) "A repeated taskbar restore changed the tab order"
                // Once settled past the external-restore grace period, clicking the combined button
                // (which Explorer delivers as SC_RESTORE) minimizes and restores the whole group.
                pumpUntil "External-restore grace period did not expire" (fun () -> onGroup combined (fun group -> not group.wasRecentlyExternallyRestored))
                groupCommand SystemMenuCommandValues.SC_RESTORE
                pumpUntil "SC_RESTORE on a foreground combined group did not minimize all members" (fun () ->
                    (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                check (zorder() = before) "Taskbar toggle minimize changed the tab order"
                // Windows can leave GetForegroundWindow() on an iconic member after minimize.
                groupCommand SystemMenuCommandValues.SC_RESTORE
                pumpUntil "SC_RESTORE on a minimized combined group did not restore all members" (fun () ->
                    (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                check (zorder() = before && onGroup combined (fun group -> group.topWindow = before.Head)) "Taskbar toggle restore changed the tab order or active tab"
                // A taskbar-button restore does not arm the external-restore lockout, so rapid follow-up clicks work right after debounce.
                check (onGroup combined (fun group -> not group.wasRecentlyExternallyRestored))
                      "Taskbar-button restore armed the external-restore lockout"
                pumpUntil "Restore debounce did not expire" (fun () -> onGroup combined (fun group -> not group.isRestoreDebouncing))
                groupCommand SystemMenuCommandValues.SC_RESTORE
                pumpUntil "Rapid SC_RESTORE after taskbar restore did not minimize all members" (fun () ->
                    (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                groupCommand SystemMenuCommandValues.SC_RESTORE
                pumpUntil "Rapid SC_RESTORE after minimize did not restore all members" (fun () ->
                    (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                // An owned dialog/popup of a member counts as the group being in front.
                pumpUntil "External-restore grace period did not expire before owned dialog test" (fun () -> onGroup combined (fun group -> not group.wasRecentlyExternallyRestored))
                do
                    use ownedDialog = new Form(ShowInTaskbar=false, StartPosition=FormStartPosition.Manual, Bounds=Drawing.Rectangle(160,160,240,160))
                    ownedDialog.Show()
                    WinUserApi.SetWindowLong(ownedDialog.Handle, WindowLongFieldOffset.GWL_HWNDPARENT, before.Head) |> ignore
                    simulatedForeground <- Some ownedDialog.Handle
                    groupCommand SystemMenuCommandValues.SC_RESTORE
                    pumpUntil "SC_RESTORE with a member's owned dialog focused did not minimize all members" (fun () ->
                        (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                    ownedDialog.Close()
                simulatedForeground <- Some before.Head
                groupCommand SystemMenuCommandValues.SC_RESTORE
                pumpUntil "SC_RESTORE after owned dialog minimize did not restore all members" (fun () ->
                    (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                // A background, unminimized group is brought forward instead of minimized.
                pumpUntil "External-restore grace period did not expire before background click test" (fun () -> onGroup combined (fun group -> not group.wasRecentlyExternallyRestored))
                do
                    use standalone = new Form(ShowInTaskbar=false, StartPosition=FormStartPosition.Manual, Bounds=Drawing.Rectangle(120,120,300,200))
                    standalone.Show()
                    simulatedForeground <- Some standalone.Handle
                    groupCommand SystemMenuCommandValues.SC_RESTORE
                    onGroup combined (fun _ -> ())
                    pumpUntil "Background combined taskbar activation did not settle" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
                    check (before |> List.forall (WinUserApi.IsIconic >> not)) "SC_RESTORE on a background combined group minimized it"
                    let restored = zorder()
                    check (restored=before)
                          (sprintf "SC_RESTORE on a background combined group changed the tab order to %A, was %A" restored before)
                    standalone.Close()
                // Win+D bulk minimize/restore preserves active tab order and suppresses transient red flashes.
                do
                    try
                        ShowDesktopCoordinator.reset()
                        ShowDesktopCoordinator.notifyWinD(before.Head)
                        groupCommand SystemMenuCommandValues.SC_MINIMIZE
                        pumpUntil "Win+D bulk minimize did not minimize all members" (fun () ->
                            (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                        ShowDesktopCoordinator.notifyWinD(IntPtr.Zero)
                        let backgroundTab = before.[1]
                        WinUserApi.ShowWindow(backgroundTab, ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                        WinUserApi.SetWindowPos(backgroundTab, WindowHandleTypes.HWND_TOP, 0, 0, 0, 0,
                            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
                        onGroup combined (fun group ->
                            group.main(backgroundTab, WinEvent.EVENT_SYSTEM_MINIMIZEEND)
                            group.shellEvents(before.Head, ShellEvent.HSHELL_FLASH))
                        groupCommand SystemMenuCommandValues.SC_RESTORE
                        pumpUntilShowing "Win+D bulk restore did not restore all members"
                            (fun () ->
                                let iconic = before |> List.map(fun h -> h, WinUserApi.IsIconic h)
                                onGroup combined (fun group ->
                                    sprintf "iconic=%A idle=%b minFlight=%b resFlight=%b debounce=%b extRecent=%b bulkRestore=%b bulkMin=%b top=%A zorder=%A"
                                        iconic group.isPlacementIdle group.isMinimizingInFlight group.isRestoringInFlight
                                        group.isRestoreDebouncing group.wasRecentlyExternallyRestored
                                        (ShowDesktopCoordinator.isBulkRestoring()) (ShowDesktopCoordinator.isBulkMinimizing())
                                        group.topWindow group.zorder.value.list))
                            (fun () ->
                                (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                        onGroup combined (fun group -> group.main(before.Head, WinEvent.EVENT_SYSTEM_MINIMIZEEND))
                        ShowDesktopCoordinator.reset()
                        onGroup combined (fun group -> group.main(before.Head, WinEvent.EVENT_OBJECT_REORDER))
                        check (zorder().Head = before.Head) (sprintf "Win+D bulk restore displaced active tab: %A, was %A" (zorder()) before)
                        check (OS().windowFromHwnd(before.Head).zorder < OS().windowFromHwnd(backgroundTab).zorder)
                              "Win+D bulk restore left a background tab stacked above the active tab"
                        check (onGroup combined (fun group -> group.ts.attentionColor(Tab before.Head).IsNone))
                              "Win+D bulk restore flashed the tab red"
                        // Repeated Win+D cycles must keep all members restored, preserve the active tab,
                        // and keep the tab strip natively visible.
                        let stripHwnd = onGroup combined (fun group -> group.ts.hwnd)
                        for cycle in 1..3 do
                            ShowDesktopCoordinator.notifyWinD(before.Head)
                            groupCommand SystemMenuCommandValues.SC_MINIMIZE
                            pumpUntil (sprintf "Win+D cycle %d minimize did not complete" cycle) (fun () ->
                                (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                            ShowDesktopCoordinator.notifyWinD(IntPtr.Zero)
                            groupCommand SystemMenuCommandValues.SC_RESTORE
                            pumpUntil (sprintf "Win+D cycle %d restore did not complete" cycle) (fun () ->
                                (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                            check (zorder().Head = before.Head) (sprintf "Win+D cycle %d displaced active tab: %A, was %A" cycle (zorder()) before)
                            pumpUntil (sprintf "Win+D cycle %d left tab strip hidden" cycle) (fun () -> WinUserApi.IsWindowVisible stripHwnd)
                        // A strip hidden natively by Windows during Show Desktop must be restored even
                        // when isVisibleCell stayed true.
                        WinUserApi.ShowWindow(stripHwnd, ShowWindowCommands.SW_HIDE) |> ignore
                        pumpUntil "Could not hide tab strip natively" (fun () -> not (WinUserApi.IsWindowVisible stripHwnd))
                        onGroup combined (fun group -> group.reconcileAfterBulkRestore())
                        pumpUntil "reconcileAfterBulkRestore did not re-show hidden tab strip" (fun () -> WinUserApi.IsWindowVisible stripHwnd)
                        WinUserApi.ShowWindow(stripHwnd, ShowWindowCommands.SW_HIDE) |> ignore
                        pumpUntil "Could not hide tab strip natively for MINIMIZEEND" (fun () -> not (WinUserApi.IsWindowVisible stripHwnd))
                        onGroup combined (fun group -> group.main(before.Head, WinEvent.EVENT_SYSTEM_MINIMIZEEND))
                        pumpUntil "EVENT_SYSTEM_MINIMIZEEND did not re-show hidden tab strip" (fun () -> WinUserApi.IsWindowVisible stripHwnd)
                    finally
                        ShowDesktopCoordinator.reset()
                // A stale MINIMIZESTART for a background tab arriving during restore must not erase
                // the pending restore request or let its MINIMIZEEND steal active tab order.
                do
                    let bg = before.[1]
                    onGroup combined (fun group -> group.minimizeAll())
                    pumpUntil "Stale-event test minimize did not complete" (fun () ->
                        (before |> List.forall WinUserApi.IsIconic) && onGroup combined (fun group -> group.isPlacementIdle))
                    onGroup combined (fun group ->
                        group.restoreAll()
                        group.main(bg, WinEvent.EVENT_SYSTEM_MINIMIZESTART))
                    pumpUntil "Stale-event test restore did not complete" (fun () ->
                        (before |> List.forall (WinUserApi.IsIconic >> not)) && onGroup combined (fun group -> group.isPlacementIdle))
                    check (zorder() = before) (sprintf "Stale MINIMIZESTART/MINIMIZEEND displaced active tab: %A, was %A" (zorder()) before)
                    check (onGroup combined (fun group -> not group.wasRecentlyExternallyRestored))
                          "Stale MINIMIZESTART/MINIMIZEEND armed external-restore lockout"
            finally
                simulatedForeground <- None
            // Windows lays an owned window out above the taskbar when minimized, as a small title bar.
            let minimizedBar = OS().windowFromHwnd d
            WinUserApi.ShowWindow(d, ShowWindowCommands.SW_SHOWMINNOACTIVE) |> ignore
            WinUserApi.SetWindowPos(d, IntPtr.Zero, 0, 0, 0, 0,
                SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            check (minimizedBar.isMinimized && SystemInformation.VirtualScreen.IntersectsWith(minimizedBar.bounds.Rectangle)) "The test could not put a minimized window's title bar on screen"
            minimizedBar.parkIfMinimized()
            check (minimizedBar.isMinimized && not (SystemInformation.VirtualScreen.IntersectsWith(minimizedBar.bounds.Rectangle))) (sprintf "A minimized window of a combined group shows above the taskbar: %A" minimizedBar.bounds)
            // Outside the display, so an owned window leaves no miniature title bar behind.
            check (minimizedBar.bounds.y >= SystemInformation.VirtualScreen.Bottom) (sprintf "A minimized window of a combined group was parked away from where it minimizes to: %A" minimizedBar.bounds)
            // A minimized tab's thumbnail is its app's icon at a third of the window's shorter side:
            // drawn at 32 pixels in a window-sized image, it shrank to a dot in the taskbar.
            do
                use stand = (onGroup combined (fun group -> group.ts.tabInfo(Tab d).preview())).bitmap
                let side = max 32 (min 256 (min stand.Width stand.Height / 3))
                let background = stand.GetPixel(2,2)
                let row = stand.Height/2
                let drawn = [0..stand.Width-1] |> List.filter(fun x -> stand.GetPixel(x,row)<>background)
                let span = if drawn.IsEmpty then 0 else List.last drawn - List.head drawn + 1
                check (side<64 || span>=side/2)
                      (sprintf "A minimized tab's thumbnail icon spans %d of %d pixels, not about %d" span stand.Width side)
            pumpUntil "Combined minimize did not settle" (fun () -> onGroup combined (fun group -> group.isPlacementIdle))
            onGroup combined (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
            pumpUntil "Taskbar proxies outlived their combined taskbar button" (fun () -> not(TaskbarProxies.contains proxy.Head))
            for hwnd in [a;b;d] do
                if (OS().windowFromHwnd hwnd).isMinimized then
                    WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                    if (OS().windowFromHwnd hwnd).isMinimized then
                        WinUserApi.ShowWindow(hwnd, ShowWindowCommands.SW_RESTORE) |> ignore
            pumpUntil "Combined group left a window minimized" (fun () -> [a;b;d] |> List.forall(fun hwnd -> not (OS().windowFromHwnd hwnd).isMinimized))
            check ([a;b;d] |> List.forall WinUserApi.IsWindow) "Removing Peek proxies destroyed application windows"
            check ([a;b;d] |> List.forall(fun hwnd -> owner hwnd = IntPtr.Zero)) "Windows that left a combined group are still owned by its taskbar window"

            // Restart discovers the same HWNDs; reclaim buttons without showing or activating them.
            let restarted = desktopApi.createGroup(false) :?> GroupInfo
            let reclaimed = Collections.Generic.List<IntPtr>()
            onGroup restarted (fun _ -> (TaskbarRestorePlugin(reclaimed.Add) :> IPlugin).init())
            let wasVisible = [a;b] |> List.map WinUserApi.IsWindowVisible
            for hwnd in [a;b] do (restarted :> IGroup).addWindow(hwnd,false)
            pumpUntil "Restart grouping did not acquire its windows" (fun () -> nativeOrder restarted=[a;b])
            check (onGroup restarted (fun _ -> reclaimed |> Seq.toList) = [a;b]) "Restart did not restore ordinary taskbar buttons"
            check ([a;b] |> List.map WinUserApi.IsWindowVisible = wasVisible) "Taskbar recovery changed application visibility"
            (restarted :> IGroup).destroy()
            pumpUntil "Group exit did not restore remaining taskbar buttons" (fun () -> restarted.isExited && reclaimed.Count=4)
            check (reclaimed |> Seq.skip 2 |> Set.ofSeq = Set.ofList [a;b]) "Group exit restored unrelated taskbar windows"
            check (WinUserApi.IsWindow a && WinUserApi.IsWindow b) "Taskbar recovery closed application windows"

            // Menu choices survive full group teardown while the foreign windows stay open.
            let remembered = desktopApi.createGroup(false) :?> GroupInfo
            (remembered :> IGroup).addWindow(a,false)
            pumpUntil "Remembered group did not acquire its window" (fun () -> nativeOrder remembered=[a])
            // Icons only too, so a window leaving its group takes that choice to the next one.
            let rememberedLayout = {border=None;dock=TabDockRight;columnWidth=308;inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabRight;insideAlignment=TabLeft;transparentMode=false;keepWindowSizes=false;iconOnly=true;position=None}
            onGroup remembered (fun group -> group.applyTabLayout rememberedLayout)
            check (WindowTabLayout.read a=Some rememberedLayout) "Menu layout was not saved immediately on its window"
            onGroup remembered (fun group -> group.removeWindow a)
            (remembered :> IGroup).destroy()
            pumpUntil "Remembered group did not exit" (fun () -> remembered.isExited)
            api.setValue("tabPosition",box "Left")
            api.setValue("tabColumnWidth",box 180)
            let reopened = desktopApi.createGroup(false) :?> GroupInfo
            (reopened :> IGroup).addWindow(a,false)
            pumpUntil "Restarted group did not acquire its window" (fun () -> nativeOrder reopened=[a])
            check (onGroup reopened (fun group -> group.tabLayout)=rememberedLayout)
                  "Restarted group replaced menu choices with global defaults"
            onGroup reopened (fun group -> group.run UseGlobalAlignment)
            let reset = onGroup reopened (fun group -> group.tabLayout)
            check (reset.inheritAlignment && not reset.inheritDock && reset.dock=TabDockRight && WindowTabLayout.read a=Some reset)
                  "Resetting alignment lost the saved dock or left a stale alignment"
            let previousAlignment = api.getValue "alignment"
            api.setValue("alignment",box "Right")
            api.setValue("tabPosition",box "Bottom")
            onGroup reopened (fun group -> group.applyTabLayout reset)
            pumpUntil "Restoring a mixed layout did not resolve the latest global alignment" (fun () ->
                onGroup reopened (fun group -> group.tabLayout)={reset with normalAlignment=TabRight;insideAlignment=TabRight})
            api.setValue("alignment",previousAlignment)
            api.setValue("tabPosition",box "Left")
            let explicitLayout = {rememberedLayout with dock=TabDockLeft;columnWidth=264}
            onGroup reopened (fun group -> group.applyTabLayout explicitLayout)
            check (WindowTabLayout.read a=Some explicitLayout) "Updated menu choice left stale window metadata"
            onGroup reopened (fun group -> group.removeWindow a)
            let explicit = desktopApi.createGroup(false) :?> GroupInfo
            onGroup explicit (fun group -> group.applyTabLayout rememberedLayout)
            (explicit :> IGroup).addWindow(a,false)
            pumpUntil "Explicit group did not acquire its window" (fun () -> nativeOrder explicit=[a])
            check (onGroup explicit (fun group -> group.tabLayout)=rememberedLayout)
                  "Stale window metadata overrode an explicit restored layout"
            onGroup explicit (fun group -> group.removeWindow a)
            (explicit :> IGroup).destroy()
            pumpUntil "Explicit group did not exit" (fun () -> explicit.isExited)
            // A tab carried over another group's row and on out keeps its own group's layout: the
            // row it passed wrote its icons-only layout on it, and the group it started took that.
            // Let go there, it takes that row's layout.
            let passedLayout = {rememberedLayout with dock=TabDockTop;iconOnly=false}
            let passed = desktopApi.createGroup(false) :?> GroupInfo
            onGroup passed (fun group -> group.applyTabLayout passedLayout)
            let carryIn() =
                onGroup passed (fun group -> group.holdForDrag a)
                (passed :> IGroup).addWindow(a,false)
                pumpUntil "A row did not take in a tab carried over it" (fun () -> nativeOrder passed=[a])
            check (WindowTabLayout.read a=Some rememberedLayout) "The window lost its layout before it was carried"
            carryIn()
            check (WindowTabLayout.read a=Some rememberedLayout) "A row a tab was only carried over wrote its layout on the tab's window"
            onGroup passed (fun group -> group.releaseDrag(a,false); group.removeWindow a)
            pumpUntil "A tab carried on did not leave the row" (fun () -> nativeOrder passed=[])
            check (WindowTabLayout.read a=Some rememberedLayout) "A tab carried on out of a row took that row's layout"
            carryIn()
            onGroup passed (fun group -> group.releaseDrag(a,true))
            check (WindowTabLayout.read a=Some passedLayout) "A tab let go in a row did not take that row's layout"
            onGroup passed (fun group -> group.removeWindow a)
            (passed :> IGroup).destroy()
            pumpUntil "The row passed did not exit" (fun () -> passed.isExited)
            use unrelated = new Form(Text="Unrelated",ShowInTaskbar=false)
            check ((WindowTabLayout.read unrelated.Handle).IsNone) "New application window inherited another window's layout"
            check ((WindowTabLayout.read c).IsNone) "Closed HWND retained another window's layout"
            api.setValue("tabPosition",box "Horizontal")
            api.setValue("tabColumnWidth",box 220)

            // Save and restore the production workspace across group STAs, after defaults change.
            let left = desktopApi.createGroup(false) :?> GroupInfo
            let right = desktopApi.createGroup(false) :?> GroupInfo
            left.isTaskbarChosen <- true
            let leftLayout = {border=None;dock=TabDockLeft;columnWidth=284;inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabRight;insideAlignment=TabCenter;transparentMode=false;keepWindowSizes=false;iconOnly=true;position=None}
            let rightLayout = {border=Some {visibility=Some false;width=6;radius= -1;includeTabs=true;activeOnly=true;opacity=75;color=Some(PaletteColor 4)};dock=TabDockRight;columnWidth=316;inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabLeft;insideAlignment=TabRight;transparentMode=false;keepWindowSizes=false;iconOnly=false;position=None}
            for info,hwnd,layout in [left,a,leftLayout;right,b,rightLayout] do
                onGroup info (fun group -> group.applyTabLayout layout)
                (info :> IGroup).addWindow(hwnd,false)
            pumpUntil "Workspace groups did not acquire windows" (fun () -> nativeOrder left=[a] && nativeOrder right=[b])
            let behavior = {topmost=true;autoHide=Some "Maximized"}
            onGroup left (fun group -> group.applyBehavior behavior)
            workspaceWindows <- List2([a;b;unrelated.Handle])
            check (api.getValue "workspaceIncludeIndependent" :?> bool) "Workspace saves should include ungrouped windows by default"
            api.setValue("workspaceIncludeIndependent",box false)
            let model = WorkspaceModel()
            model.init()
            model.create()
            model.create()
            pumpUntil "Workspace save did not collect group layouts" (fun () -> model.workspaces.length=1)
            let groupsOnly = model.workspaces.head
            let savedLayouts = groupsOnly.groups.list |> List.map(fun group -> group.cast<WorkspaceGroup>().tabLayout)
            check (savedLayouts.Length=2 && List.contains (Some leftLayout) savedLayouts && List.contains (Some rightLayout) savedLayouts)
                  "Workspace snapshot lost different groups' layouts"
            let reloaded = WorkspaceModel()
            reloaded.init()
            api.setValue("workspaceIncludeIndependent",box true)
            model.create()
            pumpUntil "The inclusive workspace was not saved" (fun () -> model.workspaces.length=2)
            api.setValue("tabPosition",box "Horizontal")
            api.setValue("tabColumnWidth",box 220)
            api.setValue("alignment",box "Left")
            reloaded.loadSettings()
            let saved = List.last reloaded.workspaces.list
            let independent = saved.groups.list |> List.filter(fun group -> (group :?> WorkspaceGroup).independent)
            check (independent.Length=1) "The independent window was lost or a grouped window was saved twice"
            let selectedGroup = reloaded.workspaces.head.groups.list |> List.map(fun group -> group :?> WorkspaceGroup) |> List.find(fun group -> group.tabLayout=Some leftLayout)
            check (selectedGroup.taskbarChoice=Some false &&
                   (reloaded.workspaces.head.groups.list |> List.exists(fun group -> (group :?> WorkspaceGroup).taskbarChoice.IsNone)))
                  "Workspace save confused a group's explicit taskbar choice with the global default"
            let untouchedBounds = OS().windowFromHwnd(b).bounds
            let untouchedLayout = onGroup right (fun group -> group.tabLayout)
            let workspaceBefore = reloaded.workspaces.head.serialize().ToString()
            reloaded.selected <- selectedGroup
            check reloaded.canRestore "A selected workspace group could not be restored"
            workspaceWindows <- List2([b])
            let absent = reloaded.restore().Value
            check (absent.restored=0 && absent.pending.Length=1 && nativeOrder right=[b])
                  "Restoring a closed group took a sibling window of the same application"
            workspaceWindows <- List2([a;b;unrelated.Handle])
            let single = reloaded.restore().Value
            check (single.restored=1 && single.groups.Length=1 && single.pending.IsEmpty && single.failed.IsEmpty)
                  (sprintf "Single-group restore included another group: %A" single)
            check (obj.ReferenceEquals(fst single.groups.Head,selectedGroup) && single.workspace=selectedGroup.name)
                  "Single-group restore did not identify the selected group"
            let mutable verified = None
            single.confirm(fun result -> verified <- Some result)
            check verified.IsNone "A queued transfer was reported as a completed restoration"
            pumpUntil "Single-group restore did not confirm its window" (fun () -> verified.IsSome)
            check (verified.Value.restored=1 && nativeOrder (snd single.groups.Head :?> GroupInfo)=[a]) "Confirmed restore lacked its native tab"
            check (selectedGroup.behavior=behavior && onGroup (snd single.groups.Head :?> GroupInfo) (fun g -> g.behavior)=behavior)
                  "Workspace did not restore topmost and auto-hide together"
            let wrongGroup = {single with placed=single.placed |> List.map(fun (saved,hwnd,_) -> saved,hwnd,Some right)}
            verified <- None
            wrongGroup.confirm(fun result -> verified <- Some result)
            pumpUntil "Failed membership check did not return" (fun () -> verified.IsSome)
            check (verified.Value.restored=0 && verified.Value.windows.IsEmpty && verified.Value.failed.Length=1)
                  "A window in another group was reported as successfully restored"
            check ((snd single.groups.Head :?> GroupInfo).group.isManual) "Auto grouping could merge a manually restored group"
            check ((snd single.groups.Head :?> GroupInfo).taskbarChoice=Some false) "Restore lost the group's taskbar choice"
            check (nativeOrder right=[b] && OS().windowFromHwnd(b).bounds=untouchedBounds && onGroup right (fun group -> group.tabLayout)=untouchedLayout)
                  "Restoring one saved group changed another live group's membership, placement or layout"
            check (reloaded.workspaces.head.serialize().ToString()=workspaceBefore) "Restoring a single group changed the saved workspace"
            let missing = WorkspaceWindow(name="Missing in selected group",title="Missing in selected group",processPath=OS().windowFromHwnd(b).pid.processPath,matchType=WorkspaceWindowTitleMatchType.ExactMatch)
            selectedGroup.addWindow missing
            let partial = reloaded.restore().Value
            check (partial.pending.Length=1 && obj.ReferenceEquals(fst partial.pending.Head,selectedGroup))
                  "A partial single-group restore included missing windows from another group"
            // The UI confirms the transfer before offering a retry or another restore.
            // Otherwise both the old and staged groups can still list a.
            verified <- None
            partial.confirm(fun result -> verified <- Some result)
            pumpUntil "Partial restore did not confirm the matched window" (fun () -> verified.IsSome)
            check (verified.Value.restored=1 && verified.Value.failed.IsEmpty && verified.Value.pending.Length=1)
                  "Partial restore lost the matched window or its missing sibling"
            let retried = reloaded.retry verified.Value
            check (retried.restored=0 && retried.pending.Length=1 && retried.groups.Length=1 && nativeOrder right=[b])
                  "Retrying a selected group restored another group"
            selectedGroup.removeWindow missing
            reloaded.selected <- selectedGroup.windows.head
            check (not reloaded.canRestore && reloaded.restore().IsNone) "A saved window was treated as a restorable group"
            reloaded.selected <- saved
            let result = reloaded.restore()
            check (result |> Option.exists(fun result -> result.restored=3 && result.missing.IsEmpty)) (sprintf "Workspace restore result miscounted: %A" result)
            // #82: the restore shortcut brings back the workspace last saved or restored, and the
            // newest one when that one is gone or renamed.
            check (reloaded.lastUsed |> Option.exists(fun ws -> ws.name=saved.name)) "A restored workspace was not the one the shortcut restores"
            let root = api.root
            root.setString("lastWorkspace","No such workspace")
            api.root <- root
            check (reloaded.lastUsed |> Option.exists(fun ws -> obj.ReferenceEquals(ws,List.last reloaded.workspaces.list)))
                  "A renamed last workspace left the restore shortcut with nothing to restore"
            let restoredGroup hwnd =
                match desktopApi.groups.list |> List.filter(fun group -> group.windows.contains((=)hwnd)) with
                | [group] -> Some(group :?> GroupInfo)
                | _ -> None
            // The single-group restore already moved a. Check the actual destinations
            // of this restore, not the strip handles of groups that may have retired.
            let expected = [a;b] |> List.map(fun hwnd ->
                hwnd, result.Value.placed |> List.pick(fun (_,placed,target) -> if placed=hwnd then target else None))
            pumpUntilShowing "Workspace restore did not transfer both windows"
                (fun () -> expected |> List.map(fun (hwnd,target) ->
                    hwnd,target.hwnd,restoredGroup hwnd |> Option.map(fun actual -> actual.hwnd)) |> sprintf "%A")
                (fun () -> expected |> List.forall(fun (hwnd,target) ->
                    restoredGroup hwnd |> Option.exists(fun actual -> obj.ReferenceEquals(actual,target))))
            check ((restoredGroup unrelated.Handle).IsNone) "The independent window restored into a tab group"
            unrelated.Hide()
            for hwnd,layout in [a,leftLayout;b,rightLayout] do
                check (onGroup (restoredGroup hwnd).Value (fun group -> group.tabLayout)=layout)
                      "Workspace restore used new defaults instead of the saved tab layout"
            check (result |> Option.exists(fun result -> result.failed.IsEmpty)) "Workspace layout restore reported a failure"
            // Trying again once an app has started adds its window to the group its saved group
            // already went to, rather than starting another.
            use late = new Form(Text="Late window",ShowInTaskbar=false)
            let earlier = result.Value
            let duplicate = reloaded.retry {earlier with pending=[fst earlier.groups.Head,missing]}
            check (duplicate.restored=0 && duplicate.pending.Length=1) "A retry reused a window already placed by the full workspace restore"
            let savedGroup,target = earlier.groups |> List.find(fun (_,group) -> group.windows.contains((=)a))
            let lateSaved = WorkspaceWindow(name="late",title="Late window",processPath=OS().windowFromHwnd(a).pid.processPath,
                                            matchType=WorkspaceWindowTitleMatchType.ExactMatch)
            workspaceWindows <- List2([a;b;late.Handle])
            let again = reloaded.retry {earlier with pending=[savedGroup,lateSaved]}
            check (again.restored=1 && again.missing.IsEmpty && (earlier.Then(again,[])).restored=4)
                  (sprintf "Trying a workspace again miscounted: %A" again)
            pumpUntil "A window tried again did not join its saved group's restored group" (fun () ->
                restoredGroup late.Handle |> Option.exists(fun info -> info.hwnd=target.hwnd))
            for info in desktopApi.groups.list |> List.map(fun group -> group :?> GroupInfo) do
                if not info.isExited then onGroup info (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
            workspaceWindows <- List2()
            let closing = desktopApi.createGroup(false) :?> GroupInfo
            let deferredExit = desktopApi.createGroup(false) :?> GroupInfo
            use exitMember = new Form(ShowInTaskbar=false)
            use lateMember = new Form(ShowInTaskbar=false)
            let retainedMember = exitMember.Handle
            let ignoredMember = lateMember.Handle
            (deferredExit :> IGroup).addWindow(retainedMember,false)
            pumpUntil "Exit fixture did not acquire its member" (fun () -> nativeOrder deferredExit=[retainedMember])
            let mutable exitContinuation : (unit -> unit) option = None
            let mutable secondExitContinuation : (unit -> unit) option = None
            let mutable preparations = 0
            let mutable exits = 0
            onGroup deferredExit (fun group ->
                group.alwaysOnTop <- true
                group.addExitPreparation(fun complete -> preparations <- preparations+1;exitContinuation <- Some complete)
                group.addExitPreparation(fun complete -> preparations <- preparations+1;secondExitContinuation <- Some complete)
                group.exited.Add(fun () -> exits <- exits+1))
            let retainedHwnd = deferredExit.hwnd
            (deferredExit :> IGroup).destroy()
            (deferredExit :> IGroup).destroy()
            pumpUntil "Exit preparation did not start" (fun () -> exitContinuation.IsSome)
            check (preparations=1 && not deferredExit.isExited && WinUserApi.IsWindow retainedHwnd)
                  "Repeated destroy bypassed pending shell registration or destroyed its owner"
            onGroup deferredExit (fun group ->
                group.removeWindow retainedMember
                group.addWindow(ignoredMember,false)
                check (group.windows.items.list=[retainedMember] && group.lorder.list=[retainedMember])
                      "Late membership updates released an owner while exit registration was pending")
            exitContinuation.Value()
            exitContinuation.Value()
            pumpUntil "Second exit preparation did not start once" (fun () -> secondExitContinuation.IsSome && preparations=2)
            check (not deferredExit.isExited && WinUserApi.IsWindow retainedHwnd) "Repeated completion bypassed another pending exit preparation"
            (OS().windowFromHwnd retainedMember).makeTopMost()
            secondExitContinuation.Value()
            secondExitContinuation.Value()
            pumpUntil "Prepared group did not finish exiting" (fun () -> deferredExit.isExited && exits=1 && not(WinUserApi.IsWindow retainedHwnd))
            check (exits=1 && not(WinUserApi.IsWindow retainedHwnd)) "Exit completion destroyed the group twice or retained native windows"
            check (not(GroupTopmost.marked retainedMember || (OS().windowFromHwnd retainedMember).isTopMost))
                  "A window raised during deferred group teardown stayed pinned after exit"
            let mutable captured : GroupTabLayout option option = None
            let mutable captures = 0
            (closing :> IGroup).destroy()
            closing.captureTabLayout(fun value -> captures <- captures+1;captured <- Some value)
            pumpUntil "Layout snapshot hung behind group exit" (fun () -> closing.isExited && captured.IsSome)
            check (captured=Some None && captures=1) "Closed group returned stale or duplicate layout snapshots"

            // Neovide and Alacritty windows join, leave and join again as they start. Explorer can
            // register the returning preview after the order that places it and show it first, so a
            // changed order is sent again once settled.
            do
                let previewRequests = ResizeArray<string * bool>()
                let previewActivations = ResizeArray<string>()
                let tab text : string * TbButtonTab =
                    text, { icon=Drawing.SystemIcons.Application; text=text; activate=(fun () -> previewActivations.Add text); close=ignore
                            preview=fun thumbnail -> previewRequests.Add(text,thumbnail.IsSome); Some(Img(Sz(320,200))) }
                let info texts : TbButton =
                    { icon=Drawing.SystemIcons.Application; otherIcons=[]; text="Order"; bounds=Rect(Pt(-20000,-20000),Sz(320,200))
                      activate=ignore; setMinimized=ignore; close=ignore; tabs=List2(texts |> List.map tab) }
                // After DestroyWindow even a leaked property is no longer observable by HWND.
                let observeAppId hwnd =
                    check (not (isNull (Win32Helper.GetWindowAppId hwnd))) "Missing taskbar AppID before teardown"
                    let mutable cleared = false
                    let observer =
                        { new NativeWindow() with
                            override this.WndProc(message) =
                                if message.Msg=WindowMessages.WM_DESTROY then
                                    cleared <- try isNull (Win32Helper.GetWindowAppId hwnd) with _ -> false
                                base.WndProc(&message) }
                    observer.AssignHandle hwnd
                    fun () ->
                        GC.KeepAlive observer
                        cleared && not (WinUserApi.IsWindow hwnd)
                let hostCleared,remainingCleared =
                    use groupButton = new TaskBarButton(info ["a";"b";"c"])
                    let hwnd = groupButton.window.hwnd
                    // Read the icons stored by Windows, bypassing the proxy's WM_GETICON handler.
                    let nativeIcon (kind:int) = WinUserApi.DefWindowProc(hwnd,WindowMessages.WM_GETICON,IntPtr kind,IntPtr.Zero)
                    let initial = nativeIcon 1
                    check (initial<>0 && nativeIcon 0=initial) "The combined button was missing a native icon"
                    let firstBar,otherBar = IntPtr 11,IntPtr 12
                    check (not (TaskbarRegistration.mirroredOn firstBar IntPtr.Zero hwnd) &&
                           not (TaskbarRegistration.mirroredOn firstBar firstBar hwnd))
                          "A single taskbar triggered a mirrored button repair"
                    let original = groupButton.window.bounds
                    for display in Screen.AllScreens do
                        let at = display.WorkingArea.Location
                        groupButton.window.move(Rect(Pt(at.X,at.Y),Sz(160,100)))
                        check (TaskbarRegistration.mirroredOn firstBar otherBar hwnd)
                              (sprintf "A visible group on %s could not renew its other taskbar copy" display.DeviceName)
                    groupButton.window.move original
                    let mutable renewals = 0
                    use desktopReturn = new TaskbarRegistration.DesktopReturn(fun () -> renewals <- renewals+1)
                    desktopReturn.Observe false
                    desktopReturn.Observe true
                    for _ in 1..12 do desktopReturn.Observe false
                    pumpUntil "Returning to the desktop missed the group" (fun () -> renewals=1)
                    for _ in 1..3 do
                        WinUserApi.SendMessage(hwnd,TaskbarPreview.buttonCreated,IntPtr.Zero,IntPtr.Zero) |> ignore
                        desktopReturn.Observe false
                    let mutable cancelled = 0
                    use leaving = new TaskbarRegistration.DesktopReturn(fun () -> cancelled <- cancelled+1)
                    leaving.Observe true
                    leaving.Observe false
                    leaving.Observe true
                    use moving = new TaskbarRegistration.DesktopReturn(fun () -> cancelled <- cancelled+1)
                    moving.Observe true
                    moving.Observe false
                    moving.Reset()
                    let mutable elapsed = false
                    use delay = new CoalescedAction(240,fun () -> elapsed <- true)
                    delay.Request()
                    pumpUntil "Desktop return did not settle" (fun () -> elapsed)
                    check (cancelled=0 && renewals=1 && nativeIcon 1=initial && nativeIcon 0=initial)
                          "A duplicate, cancelled or recreated button renewed the group again"
                    let watch key = observeAppId (groupButton.tryTabWindow key).Value.hwnd
                    let removed = watch "c"
                    groupButton.update(info ["a";"b"])
                    check (removed()) "A departing preview retained its AppID at destruction"
                    observeAppId groupButton.window.hwnd,watch "a"
                check (hostCleared() && remainingCleared()) "A closing group retained its taskbar or preview AppID"
                let mutable popupVisible = false
                let flyout after cls title =
                    if cls<>"XamlExplorerHostIslandWindow" || title<>"TaskbarExtendedUIFlyout" then IntPtr.Zero
                    elif after=IntPtr.Zero then IntPtr(11)
                    elif after=IntPtr(11) then IntPtr(12)
                    else IntPtr.Zero
                let visible hwnd = hwnd=IntPtr(12) && popupVisible
                check (not (TaskbarPreview.popupVisible 7 flyout (fun _ -> true) (fun _ -> 8)))
                    "A flyout outside Explorer released the previews"
                check (TaskbarPreview.liveFlyout 7 7 "XamlNewTaskbarHost" false false &&
                       TaskbarPreview.liveFlyout 7 7 "NewShellFlyout" true true)
                    "Live Peek depended on an exact popup title or window class"
                for pid,cls,topmost,popup in
                    [8,"XamlNewTaskbarHost",true,true; 7,"CabinetWClass",false,false
                     7,"Shell_TrayWnd",true,true; 7,"Shell_SecondaryTrayWnd",true,true
                     7,"#32768",true,true; 7,"tooltips_class32",true,true] do
                    check (not (TaskbarPreview.liveFlyout 7 pid cls topmost popup))
                        (sprintf "A non-preview window was treated as a taskbar flyout: %s" cls)
                let mutable popupChecks = 0
                let button = new TaskBarButton(info ["a";"b"], thumbnailPopupVisible=(fun () ->
                    popupChecks <- popupChecks+1
                    TaskbarPreview.popupVisible 7 flyout visible (fun _ -> 7)))
                try
                    // The taskbar window owns the previews, so their windows keep to its virtual desktop.
                    let previewOwner key = WinUserApi.GetWindow((button.tryTabWindow key).Value.hwnd,GetWindowConstants.GW_OWNER)
                    check (["a";"b"] |> List.forall(fun key -> previewOwner key=button.window.hwnd))
                        "A tab preview is not owned by the group's taskbar window"
                    // Taking a window over says whether it took the owner: a window that keeps none,
                    // as a Store app's frame, is neither counted taken over nor has the group's
                    // windows moved below it, which brought it back over the tab in front.
                    do
                        use taken = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000))
                        taken.Show()
                        let gone = new Form(ShowInTaskbar=false)
                        let goneHandle = gone.Handle
                        gone.Dispose()
                        check (button.adoptWindow(taken.Handle,false) && WinUserApi.GetWindow(taken.Handle,GetWindowConstants.GW_OWNER)=button.window.hwnd && button.ownsApplication taken.Handle)
                            "A window that took the group's button is not reported taken over"
                        check (not (button.adoptWindow(goneHandle,false)) && not (button.ownsApplication goneHandle))
                            "A window that kept no owner is reported taken over"
                        WinUserApi.SetWindowLong(taken.Handle,WindowLongFieldOffset.GWL_HWNDPARENT,IntPtr.Zero) |> ignore
                    // A refresh already past its plugin's ownership check must not take a
                    // window back after another group's native adoption finishes.
                    do
                        use moved = new Form(ShowInTaskbar=false)
                        let key = TaskBarButton.key moved.Handle
                        use previous = new TaskBarButton(info [key])
                        use replacement = new TaskBarButton(info [key])
                        check (previous.adoptWindow(moved.Handle,false)) "Previous preview did not adopt the fixture"
                        check (replacement.adoptWindow(moved.Handle,false)) "Replacement preview did not adopt the fixture"
                        let owner = WinUserApi.GetWindow(moved.Handle,GetWindowConstants.GW_OWNER)
                        check (not(previous.adoptWindow(moved.Handle,true,allowTakeover=false)) &&
                               WinUserApi.GetWindow(moved.Handle,GetWindowConstants.GW_OWNER)=owner)
                              "A stale preview refresh took back the replacement's window"
                        previous.update(info [])
                        check (WinUserApi.GetWindow(moved.Handle,GetWindowConstants.GW_OWNER)=owner)
                              "Disposing the previous preview detached the replacement's window"
                    pumpUntil "First preview order was not sent again" (fun () -> not button.isResendingTabOrder)
                    button.update(info ["a";"b";"c"])
                    button.update(info ["a";"b"])
                    button.update(info ["a";"b";"c"])
                    check button.isResendingTabOrder "A preview that rejoined is not ordered again"
                    pumpUntil "Preview order was not sent again" (fun () -> not button.isResendingTabOrder)
                    button.update(info ["a";"b";"c"])
                    check (not button.isResendingTabOrder) "An unchanged order is sent again"
                    button.update(info ["c";"a";"b"])
                    check (not button.isResendingTabOrder) "A drag without a new preview scheduled another sort"
                    button.verifyAfterTabSwitch()
                    check button.isResendingTabOrder "A tab switch did not schedule preview verification"
                    pumpUntil "Preview verification did not settle" (fun () -> not button.isResendingTabOrder)
                    button.update(info ["a";"b";"c"])
                    let backgroundPreview = (button.tryTabWindow "b").Value.hwnd
                    for message in [WindowMessages.WM_DWMSENDICONICTHUMBNAIL; WindowMessages.WM_DWMSENDICONICLIVEPREVIEWBITMAP] do
                        WinUserApi.SendMessage(backgroundPreview,message,IntPtr.Zero,IntPtr((160 <<< 16) ||| 120)) |> ignore
                        check (not button.arePreviewsReleased && previewOwner "b"=button.window.hwnd)
                            "A background bitmap request detached the taskbar preview"
                    popupVisible <- true
                    pumpUntil "Explorer showed cached thumbnails after the request but the previews kept their common owner" (fun () ->
                        button.arePreviewsReleased && previewOwner "b"=IntPtr.Zero)
                    // Hover requests must use the requested tab, including an inactive one, without activating it.
                    previewRequests.Clear()
                    for key in ["b";"a";"c"] do
                        let preview = (button.tryTabWindow key).Value
                        WinUserApi.SendMessage(preview.hwnd,WindowMessages.WM_DWMSENDICONICLIVEPREVIEWBITMAP,IntPtr.Zero,IntPtr.Zero) |> ignore
                    check (List.ofSeq previewRequests=["b",false;"a",false;"c",false]) "Inactive Peek requests reuse another tab's preview"
                    check (previewActivations.Count=0) "Hovering a Peek preview activates the window"
                    // While thumbnails are up the previews have no owner: owned, a click on one opened
                    // the group's last active tab. Once they are gone the taskbar window owns them again.
                    check (button.arePreviewsReleased && ["a";"b";"c"] |> List.forall(fun key -> previewOwner key=IntPtr.Zero))
                        "Previews kept their owner while their thumbnails were requested"
                    let activate key (state:int) =
                        let proxy = (button.tryTabWindow key).Value.hwnd
                        WinUserApi.SendMessage(proxy,WindowMessages.WM_ACTIVATE,IntPtr(state),IntPtr.Zero) |> ignore
                    // Explorer dismisses the popup before delivering WM_ACTIVATE.
                    // Reopen between checks to exercise several clicks in one release cycle.
                    for key,state in ["b",ActivateStateValues.WA_CLICKACTIVE;"c",ActivateStateValues.WA_ACTIVE;"a",ActivateStateValues.WA_ACTIVE] do
                        popupVisible <- true
                        button.releasePreviews()
                        popupVisible <- false
                        let before = popupChecks
                        pumpUntil "The dismissed preview was not checked" (fun () -> popupChecks>before)
                        check (button.arePreviewsReleased && previewOwner key=IntPtr.Zero)
                            "A dismissed thumbnail regained its owner before Explorer delivered the click"
                        activate key state
                        activate key ActivateStateValues.WA_INACTIVE
                    check (List.ofSeq previewActivations=["b";"c";"a"]) "A thumbnail click missed its tab or activated the wrong one"
                    popupVisible <- true
                    button.update(info ["c";"a";"b"])
                    check (not button.isResendingTabOrder) "A pending sort could move the preview under the pointer"
                    popupVisible <- false
                    pumpUntil "Previews were not owned again once their thumbnails were gone" (fun () ->
                        not button.arePreviewsReleased && ["a";"b";"c"] |> List.forall(fun key -> previewOwner key=button.window.hwnd))
                    check button.isResendingTabOrder "Re-registering previews did not schedule a fresh strip order"
                    pumpUntil "Re-registered preview order did not settle" (fun () -> not button.isResendingTabOrder)
                    // A preview that leaves frees its window, class and procedure then, not with the group.
                    let leaving = (button.tryTabWindow "c").Value.hwnd
                    for _ in 1..20 do
                        button.update(info ["a";"b"])
                        button.update(info ["a";"b";"c"])
                    check (button.windowCount = 4) (sprintf "Previews that left kept %d windows" (button.windowCount-4))
                    check (not(WinUserApi.IsWindow leaving) && not(TaskbarProxies.contains leaving)) "A preview that left kept its window"
                finally (button :> IDisposable).Dispose()

            // The setting rebuilds open groups that follow it, keeping what their tab menu chose.
            api.setValue("combineIconsInTaskbar", box false)
            let groupsOf hwnd = desktopApi.groups.list |> List.filter(fun g -> g.windows.contains((=)hwnd)) |> List.map(fun g -> g :?> GroupInfo)
            let soleGroup hwnd combinedIcons =
                match groupsOf hwnd with
                | [g] when g.isSuperBarEnabled=combinedIcons && not g.isRetiring -> Some g
                | _ -> None
            let following = desktopApi.createGroup(false) :?> GroupInfo
            following.ruleGroupId <- Some "project-a"
            let chosen = desktopApi.createGroup(false) :?> GroupInfo
            (following :> IGroup).addWindow(a,false)
            (chosen :> IGroup).addWindow(b,false)
            pumpUntil "Groups did not acquire their windows" (fun () -> nativeOrder following = [a] && nativeOrder chosen = [b])
            let choices = { alwaysOnTop=true; stackByApp=Some true; border=Some {visibility=Some true;width=17; radius=45;includeTabs=true;activeOnly=true; color=Some(PaletteColor 2); opacity=73}; transparentMode=true;keepWindowSizes=true; iconOnly=Some true; dock=Some TabDockLeft; columnWidth=Some 280; alignments=[TabUp,TabRight]; autoHideMode=Some "Always" }
            let savedChoices = onGroup following (fun group -> group.applyMenuChoices choices; group.menuChoices)
            chosen.group.isManual <- true
            pumpUntil "The existing window did not retain its manual group marker for restart"
                (fun () -> WindowGroupToken.madeByHand b)
            desktopApi.restartGroup(chosen.hwnd, Some true)
            pumpUntil "Tab menu did not combine its group's taskbar icons" (fun () -> (soleGroup b true).IsSome)
            let chosenNow = (soleGroup b true).Value
            check chosenNow.group.isManual "A taskbar rebuild lost manual group protection"
            api.setValue("combineIconsInTaskbar", box true)
            pumpUntil "Setting did not combine an open group's taskbar icons" (fun () -> (soleGroup a true).IsSome)
            let rebuilt = (soleGroup a true).Value
            pumpUntil "Rebuilt group lost its window" (fun () -> nativeOrder rebuilt = [a])
            check (rebuilt.ruleGroupId=Some "project-a") "Taskbar rebuild lost the named grouping target"
            check (onGroup rebuilt (fun group -> group.menuChoices) = savedChoices) "Rebuilt group lost its tab menu choices"
            api.setValue("combineIconsInTaskbar", box false)
            pumpUntil "Setting did not separate an open group's taskbar icons" (fun () -> (soleGroup a false).IsSome)
            check (soleGroup b true = Some chosenNow) "Setting overrode a group's taskbar choice from its tab menu"
            // Turned back before the rebuild runs, the group stays as it is.
            let separate = (soleGroup a false).Value
            api.setValue("combineIconsInTaskbar", box true)
            api.setValue("combineIconsInTaskbar", box false)
            pumpUntil "Group stayed retiring after the setting was turned back" (fun () -> not separate.isRetiring)
            check (soleGroup a false = Some separate) "Setting turned back still rebuilt the group"
            desktopApi.restartGroup(chosenNow.hwnd,None)
            pumpUntil "Reset did not restore global taskbar combining" (fun () -> soleGroup b false |> Option.exists(fun info -> not info.isTaskbarChosen))
            for info in [separate;(soleGroup b false).Value] do
                onGroup info (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
            // Exercise production drag targets on their owning STAs without taking over the mouse.
            for sourceDock,targetDock in [TabDockTop,TabDockLeft;TabDockTop,TabDockTop;TabDockLeft,TabDockTop;
                                          TabDockTop,TabDockRight;TabDockRight,TabDockTop;
                                          TabDockLeft,TabDockRight;TabDockRight,TabDockLeft] do
                // Keep parked windows and saved layouts from the taskbar cases out of each drop.
                // Leave room for the batch below the pointer so fitting it on screen cannot shift the grip.
                let sourceSize = Drawing.Size(min 640 (work.Width/2),min 480 (work.Height/2))
                let makeWindow title =
                    new Form(Text=title, ShowInTaskbar=false, StartPosition=FormStartPosition.Manual,
                             Location=Drawing.Point(work.Left+120,work.Top+150), Size=sourceSize)
                use first = makeWindow "Source"
                use incomingForm = makeWindow "Carried"
                use destination = makeWindow "Destination"
                destination.Bounds <- Drawing.Rectangle(work.Left+42,work.Top+55,800,520)
                let a,b,d = first.Handle,incomingForm.Handle,destination.Handle
                for hwnd in [a;b;d] do WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                let dragSource = desktopApi.createGroup(false) :?> GroupInfo
                let dragTarget = desktopApi.createGroup(false) :?> GroupInfo
                let wideRow = sourceDock=TabDockTop && targetDock=TabDockTop
                let independent = sourceDock=TabDockTop && (targetDock=TabDockLeft || wideRow)
                for hwnd in [a;b] do (dragSource :> IGroup).addWindow(hwnd,false)
                (dragTarget :> IGroup).addWindow(d,false)
                pumpUntil "Drag groups did not acquire and place their windows" (fun () ->
                    onGroup dragSource (fun group -> group.lorder.list=[a;b] && group.isPlacementIdle) &&
                    onGroup dragTarget (fun group -> group.lorder.list=[d] && group.isPlacementIdle))
                if wideRow then
                    let pointer = Pt(work.Left+work.Width/2,work.Top+work.Height/3)
                    let covering = OS().windowFromHwnd d
                    covering.raise()
                    let rank hwnd = OS().windowFromHwnd(hwnd).zorder
                    pumpUntil "The covering window was not above the batch before landing" (fun () ->
                        rank d < min (rank a) (rank b))
                    let carried = onGroup dragSource (fun group ->
                        let tab = Tab b
                        let row = group.ts.rowTab tab
                        let drag = {sourceInFront=true; tab=tab; tabSize=row.size; tabOffset=Pt(row.width/2,row.height/2)
                                    layout=group.tabLayout }
                        Services.get<TabStripDecorator>().landBatch(drag,pointer)
                        drag)
                    let grip (group:WindowGroup) =
                        let tab = group.ts.rowTab carried.tab
                        tab.location.add(carried.offsetIn tab.size)
                    pumpUntilShowing "Dropping a batch by its second tab lost the grab point"
                        (fun () -> onGroup dragSource (fun group ->
                            sprintf "work=%A frame=%A pointer=%A grip=%A" work group.layoutFrame pointer (grip group)))
                        (fun () -> onGroup dragSource (fun group -> (grip group).distance(pointer)<=3.0))
                    pumpUntil "The dropped batch settled behind the covering window" (fun () ->
                        onGroup dragSource (fun group -> group.isPlacementIdle && rank group.topWindow < rank d))
                    let infos = onGroup dragSource (fun g -> [for h in [a;b] -> Tab h,g.ts.tabInfo(Tab h)])
                    let batch = {split=None; frame=None; source=dragSource.hwnd; grabbed=carried; members=[a;b]; infos=infos; stacks=[]; memberDrag=None}
                    let hasPaint (strip:TabStrip) =
                        let image,_ = strip.rowImage()
                        use bitmap = image.bitmap
                        seq { for y in 0..3..bitmap.Height-1 do
                                  for x in 0..3..bitmap.Width-1 do yield bitmap.GetPixel(x,y).A }
                        |> Seq.exists(fun alpha -> alpha>1uy)
                    onGroup dragSource (fun g ->
                        let source = Services.get<TabStripDecorator>() :> IBatchSlot
                        try
                            source.mask([Tab a;Tab b],false)
                            check (not(hasPaint g.ts)) "The source still painted the tabs carried out of it"
                            source.mask([Tab a],false)
                            check (hasPaint g.ts && g.lorder.list=[a;b]) "Hiding one carried tab hid its neighbour or changed membership"
                        finally source.mask([],false)
                        check (hasPaint g.ts) "The source strip did not return after the drag"
                        let mutable ended = false
                        let action = DragAction {
                            targets=Map2(); layoutTargets=Map2(); notifications=Set2()
                            initialHwnd=g.ts.hwnd; initialPt=Pt.empty; imageOffset=Pt.empty
                            image=(fun () -> Img(Sz(1,1))); data=box batch; buttonDown=(fun () -> true)
                            clicked=ignore; onCancel=ignore; onBegin=ignore; onDrop=ignore; onEnd=(fun _ -> ended <- true) }
                        let floating = AnimationWindow(OS())
                        try
                            action.start()
                            let vanished _ _ = raise(ObjectDisposedException("target"))
                            action.setNextState(BatchDragState(batch,source,vanished,floating,Pt.empty))
                            try action.captureEnded(Pt.empty) with :? ObjectDisposedException -> ()
                            check (ended && WinUserApi.GetCapture()=IntPtr.Zero && hasPaint g.ts)
                                  "Losing the target during release left the batch drag active"
                        finally floating.Dispose())
                    onGroup dragTarget (fun g ->
                        g.ts.dock <- TabDockTop
                        g.ts.setPlacement({bounds=Rect(Pt(-20000,-20000),Sz(800,40));showInside=false})
                        let decorator = Services.get<TabStripDecorator>()
                        let strips = Map2(List2([g.ts.hwnd,decorator :> IDragDropTarget]))
                        let layouts = Map2(List2([d,decorator :> ILayoutDropTarget]))
                        let row = g.ts.rowTab(Tab d)
                        let below = Pt(row.right-1,row.bottom+1)
                        for hit,owner in [g.ts.hwnd,IntPtr.Zero; d,IntPtr.Zero; IntPtr.Zero,d] do
                            match DragRouting.batchSlot strips layouts batch.members below hit owner None with
                            | Some(target,(strip,order)) ->
                                check (strip=g.ts.hwnd && order=[d;a;b]) "A batch near the target row did not merge at the indicated slot"
                                let scene = target.picture(batch,order,None)
                                try
                                    target.mask([],true)
                                    check (not(hasPaint g.ts)) "The destination still painted its original row under the preview"
                                finally target.mask([],false)
                                check (hasPaint g.ts) "Leaving the destination did not restore its row"
                                let positions = scene.positions below
                                let painted = positions.Add(Tab d,positions.[Tab d].add(Pt(40,0)))
                                let bounds = scene.screenBounds painted
                                let neighbour = bounds.[Tab d]
                                let mid = neighbour.left+neighbour.width/2
                                let orderAt direction edge =
                                    let right = direction>0
                                    let origin = if right then bounds.[Tab b].right else bounds.[Tab a].left
                                    let next = bounds |> Map.map(fun tab r -> if tab=Tab d then r else r.move(edge-origin,0))
                                    let frame = {order=(if right then [a;b;d] else [d;a;b]);motion=Pt(direction,0);painted=bounds;next=next}
                                    let grip = if right then mid-20 else mid+20
                                    target.slot(Pt(grip,neighbour.top+neighbour.height/2),batch.members,Some frame) |> Option.map snd
                                check (orderAt 1 (mid-1)=Some [a;b;d] && orderAt 1 mid=Some [d;a;b] &&
                                       orderAt -1 (mid+1)=Some [d;a;b] && orderAt -1 mid=Some [a;b;d])
                                      "The leading edge should swap at half overlap regardless of the grab point"
                                let earlier = scene.positions (scene.location.sub(Pt(2000,0)))
                                let later = scene.positions (scene.location.add(Pt(2000,0)))
                                let delta = later.[Tab a].sub(earlier.[Tab a])
                                check (delta.x>0 && later.[Tab d]=earlier.[Tab d] && delta=later.[Tab b].sub(earlier.[Tab b]))
                                      (sprintf "Expected the batch to move together across the row: %A -> %A" earlier later)
                                let img = scene.draw positions
                                use picture = img.bitmap
                                check (picture.Width>1 && picture.Height>1 && g.lorder.list=[d]) "Merge preview failed or moved a window before release"
                            | None -> failwith "The target title bar did not accept the dragged tabs"
                        check ((DragRouting.batchSlot strips layouts batch.members below IntPtr.Zero IntPtr.Zero None).IsNone) "A covered row accepted the batch")
                let data = onGroup dragSource (fun group ->
                    if sourceDock=TabDockTop && targetDock=TabDockLeft then group.keepWindowSizes <- true
                    group.ts.dock <- sourceDock
                    let size = if group.ts.isVertical then Sz(220,400) else Sz(600,40)
                    group.ts.setPlacement({bounds=Rect(Pt(-20000,-20000),size);showInside=false})
                    let tab = Tab b
                    let _,sprite = group.ts.tabSprites.pick(fun (location,sprite) -> if sprite.id=tab then Some(location,sprite) else None)
                    let data = {sourceInFront=true; tab=tab;tabSize=sprite.size;tabOffset=Pt(sprite.size.width/2,sprite.size.height/2);layout=group.tabLayout }
                    let proportional = {data with tabSize=Sz(200,32);tabOffset=Pt(100,16)}
                    check (proportional.offsetIn(Sz(300,48))=Pt(150,24)) "Cross-DPI drag lost its grabbed point"
                    check (proportional.offsetIn(Sz(120,64))=Pt(60,32)) "Cross-orientation drag lost its grabbed point"
                    let target = dragTargetFor group.ts.hwnd
                    check (target.dragEnter (box data) (group.ts.tabLocation(tab).add(data.tabOffset))) "Source rejected a drag"
                    target.dragExit()
                    data)
                pumpUntil "Drag source retained moved window" (fun () -> nativeOrder dragSource=[a] && publicOrder dragSource=[a])
                if independent then
                    destination.Bounds <- Drawing.Rectangle(work.Left+70,work.Top+140,(if wideRow then work.Width-140 else 540),360)
                    pumpUntilShowing "The destination group did not see its landing frame"
                      (fun () -> onGroup dragTarget (fun group ->
                        sprintf "dock=%A/%A top=%A expected=%A frame=%A native=%A minimized=%b placementIdle=%b"
                            sourceDock targetDock group.topWindow d group.layoutFrame (OS().windowFromHwnd d).visibleBounds
                            (OS().windowFromHwnd d).isMinimized group.isPlacementIdle)) (fun () ->
                        onGroup dragTarget (fun group ->
                            let window = OS().windowFromHwnd d
                            group.isPlacementIdle && not window.isMinimized && not group.layoutFrame.size.isEmptyArea &&
                            group.layoutFrame=window.visibleBounds))
                let targetFrame = (OS().windowFromHwnd d).visibleBounds
                let incomingSize = (OS().windowFromHwnd b).bounds.size
                let backgroundJoin = sourceDock=TabDockRight && targetDock=TabDockLeft
                if backgroundJoin then
                    unrelated.Show()
                    unrelated.Activate()
                let foregroundBeforeDrop = WinUserApi.GetForegroundWindow()
                let mutable releasedAt = Pt.empty
                let mutable dropSlot = None
                onGroup dragTarget (fun group ->
                    if independent then group.keepWindowSizes <- true
                    group.ts.dock <- targetDock
                    let size = if group.ts.isVertical then Sz(220,400) else Sz(600,40)
                    if wideRow then
                        // Release left of centre in the first slot even on a wide monitor.
                        group.ts.setAlignment(TabUp,TabCenter)
                        group.ts.setAlignment(TabDown,TabCenter)
                    else group.ts.setPlacement({bounds=Rect(Pt(-20000,-20000),size);showInside=false})
                    let target = dragTargetFor group.ts.hwnd
                    check (target.dragEnter (box data) (Pt(1,1))) "Destination rejected a drag"
                    if wideRow then
                        let local = Pt(group.ts.bounds.width/2-Dpi.scale 100,group.ts.bounds.height/2)
                        target.dragMove(local)
                        releasedAt <- (OS().windowFromHwnd group.ts.hwnd).ptToScreen(local)
                    // Carried in and not let go, the tab's window waits out of sight: the group's
                    // window in front stays so, and the windows the drag passes stay over it.
                    check (group.topWindow=d) (sprintf "A tab carried into a strip brought its window to the front before the drop: %A" group.topWindow)
                    // Hovering preserves the selected tab until the drop.
                    let front = group.ts.tabSprites.list |> List.filter(fun (_,sprite) -> sprite.isTop) |> List.map(fun (_,sprite) -> sprite.id)
                    check (front=[Tab d]) (sprintf "Hovering over the strip changed its selected tab: %A" front)
                    dropSlot <- group.ts.movedTab
                    target.dragEnd())
                pumpUntilShowing "Cross-orientation drag lost its insertion order"
                    (fun () -> sprintf "dock=%A/%A release=%A slot=%A expected=%A native=%A public=%A"
                                    sourceDock targetDock releasedAt dropSlot [b;d] (nativeOrder dragTarget) (publicOrder dragTarget))
                    (fun () -> nativeOrder dragTarget=[b;d] && publicOrder dragTarget=[b;d])
                if wideRow then
                    pumpUntil "A narrower window jumped left of the grabbed tab on drop" (fun () ->
                        onGroup dragTarget (fun group ->
                            let tab = group.ts.rowTabs.Head
                            let grabbed = tab.location.add(data.offsetIn tab.size)
                            abs(grabbed.x-releasedAt.x)<=2 && (OS().windowFromHwnd b).bounds.size=incomingSize))
                    let window = OS().windowFromHwnd b
                    let beforeCancel = window.bounds
                    onGroup dragTarget (fun group ->
                        let target = dragTargetFor group.ts.hwnd
                        check (target.dragEnter (box data) (group.ts.tabLocation(Tab b))) "The independent tab drag did not start"
                        target.dragExit()
                        target.dragCancel(box data)
                        target.dragEnd())
                    pumpUntil "Cancelling a drag left the independent window away from its original position" (fun () ->
                        window.bounds=beforeCancel && onGroup dragTarget (fun group -> group.topWindow=b))
                if sourceDock=TabDockTop && targetDock=TabDockLeft then
                    let incoming = OS().windowFromHwnd b
                    pumpUntilShowing "A tab dropped into an independent group did not land at its destination at its own size"
                      (fun () -> sprintf "visible=%A target=%A bounds=%A incomingSize=%A max=%b layoutFrame=%A"
                                    incoming.visibleBounds targetFrame incoming.bounds incomingSize incoming.isMaximized
                                    (onGroup dragTarget (fun group -> group.layoutFrame))) (fun () ->
                        incoming.visibleBounds.location=targetFrame.location && incoming.bounds.size=incomingSize &&
                        onGroup dragTarget (fun group -> group.layoutFrame=incoming.visibleBounds))
                // A follower placement can put the dropped window back under its former neighbour.
                // Check the selection and the native order together after placement has settled.
                pumpUntilShowing "The destination did not keep the dropped tab in front"
                    (fun () -> onGroup dragTarget (fun group ->
                        sprintf "dock=%A/%A top=%A dropped=%A target=%A frame=%A actual=%A idle=%b"
                            sourceDock targetDock group.topWindow b d targetFrame (OS().windowFromHwnd b).visibleBounds group.isPlacementIdle))
                    (fun () -> onGroup dragTarget (fun group ->
                        group.isPlacementIdle && group.topWindow=b && group.ts.zorder.head=Tab b &&
                        (independent ||
                            let order = OS().windowZorders
                            order.find b<order.find d && (OS().windowFromHwnd b).visibleBounds=targetFrame)))
                if backgroundJoin then
                    let order = OS().windowZorders
                    check (WinUserApi.GetForegroundWindow()=foregroundBeforeDrop && order.find unrelated.Handle < order.find b)
                          "Selecting a dropped tab raised its background group over the foreground window"
                    unrelated.Hide()
                check (onGroup dragTarget (fun group -> group.ts.dock)=targetDock) "Drag changed the destination orientation"
                // Only the group a tab was dropped into is one made by hand, to be remembered.
                check (onGroup dragTarget (fun group -> group.isManual) && not(onGroup dragSource (fun group -> group.isManual)))
                    "A dropped tab did not mark its new group as made by hand, or a tab dragged out marked its old one"
                autoGroupingOn.Value <- true
                check (onGroup dragSource (fun group -> group.joinedByHand(); group.isManual))
                    "A deliberate drop into a same-app group lost manual protection"
                autoGroupingOn.Value <- false
                for info in [dragSource;dragTarget] do
                    onGroup info (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
                    (info :> IGroup).destroy()
                pumpUntil "Drag groups did not exit" (fun () -> dragSource.isExited && dragTarget.isExited)
            // A tab in front is pictured once it has painted; behind, printing one colour as an app
            // that stops painting covered windows does (Chromium's, Electron's), its picture shows
            // what it last showed: the strip's preview on hover was blank.
            do
                // On the (test's own) screen, one over the other: printed far off it, a window has
                // no picture to give.
                let form text = new Form(Text=text,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(100,100),
                                         Size=Drawing.Size(320,240),BackColor=Drawing.Color.Black)
                use pictured = form "Pictured"
                // Part of the window: one colour all over reads as a window that drew nothing.
                use stripe = new Panel(BackColor=Drawing.Color.SeaGreen,Bounds=Drawing.Rectangle(40,30,200,120))
                pictured.Controls.Add(stripe)
                use other = form "Other"
                for shown in [pictured;other] do shown.Show()
                Application.DoEvents()
                let group = desktopApi.createGroup(false) :?> GroupInfo
                let picturedHwnd,otherHwnd = pictured.Handle,other.Handle
                for hwnd in [picturedHwnd;otherHwnd] do (group :> IGroup).addWindow(hwnd,false)
                pumpUntil "The pictured pair did not form" (fun () -> nativeOrder group |> List.length = 2)
                let wait (ms:int64) =
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while clock.ElapsedMilliseconds<ms do Application.DoEvents(); Thread.Sleep(10)
                onGroup group (fun g -> g.tabActivate(Tab picturedHwnd,false))
                pumpUntil "The pictured tab did not come in front" (fun () -> onGroup group (fun g -> g.topWindow=picturedHwnd))
                wait 900L
                // PrintWindow sends paint messages to the form's owner. Fetch the callback
                // on the group STA, then render on the thread that owns the form.
                let picturedTab = Tab picturedHwnd
                let preview() =
                    let render = onGroup group (fun g -> g.ts.tabInfo(picturedTab).preview)
                    render()
                (preview()).bitmap.Dispose()
                // It stops painting, and goes behind.
                stripe.Visible <- false
                pictured.Refresh()
                onGroup group (fun g -> g.tabActivate(Tab otherHwnd,false))
                pumpUntil "The other tab did not come in front" (fun () -> onGroup group (fun g -> g.topWindow=otherHwnd))
                let shows =
                    use bitmap = (preview()).bitmap
                    seq { for x in 1..7 do for y in 2..7 -> bitmap.GetPixel(bitmap.Width*x/8,bitmap.Height*y/8) }
                    |> Seq.exists(fun pixel -> pixel.G>100uy && pixel.R<80uy)
                check shows "A tab behind that no longer paints did not show its last picture"
                for hwnd in [picturedHwnd;otherHwnd] do (group :> IGroup).removeWindow hwnd
                (group :> IGroup).destroy()
                pumpUntil "The pictured pair did not exit" (fun () -> group.isExited)
            // A split is kept with a workspace by the windows' places in the group, and the session,
            // the same record written on its own, puts the groups and their splits back.
            do
                use d = new Form(Text="Pane D",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000),Size=Drawing.Size(640,480))
                use e = new Form(Text="Pane E",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000),Size=Drawing.Size(640,480))
                let hd,he = d.Handle,e.Handle
                workspaceWindows <- List2([a;b;hd;he])
                let pair = desktopApi.createGroup(false) :?> GroupInfo
                for hwnd in [hd;he] do (pair :> IGroup).addWindow(hwnd,false)
                pumpUntil "Pair did not form" (fun () -> nativeOrder pair=[hd;he])
                let frame = Rect(Pt(100,100),Sz(900,700))
                let tree = {axis=Stacked;ratio=0.3;first=Leaf(Occupied hd);second=Leaf(Occupied he)}
                onGroup pair (fun group -> group.restoreLayout(Split {tree=tree;focused=[Second]},frame))
                pumpUntil "The pair did not split" (fun () -> onGroup pair (fun group -> group.splitLayout.IsSome && group.isPlacementIdle))
                let sessions = WorkspaceModel()
                sessions.saveSession()
                pumpUntil "The session was not written" (fun () -> match api.root.["session"] with :? JObject as saved -> (saved.["groups"] :? JArray) | _ -> false)
                let savedPair =
                    sessions.loadSession() |> Option.bind(fun ws ->
                        ws.groups.list |> List.tryPick(fun group ->
                            let group = group :?> WorkspaceGroup
                            if group.windows.list |> List.exists(fun window -> (window :?> WorkspaceWindow).title="Pane D") then Some group else None))
                check (savedPair |> Option.exists(fun group ->
                        group.split |> Option.exists(fun split ->
                            not split.parked && split.frame=frame && (split.panes |> List.map fst)=[0;1] &&
                            (snd split.panes.[1]).levels=[Stacked,Second] && abs((snd split.panes.[0]).ratios.[0]-0.3)<0.001 && (snd split.panes.[1]).focused)))
                      (sprintf "The session did not keep the pair's split: %A" (savedPair |> Option.map(fun group -> group.split)))
                // A save that cannot wait on the groups takes the split last read, by window: with
                // the group's list changed since, the panes went to the wrong places by index.
                do
                    onGroup pair (fun group -> group.removeWindow hd)
                    pumpUntil "The pane did not leave the pair" (fun () -> (pair :> IGroup).windows.list=[he])
                    (pair :> IGroup).addWindow(hd,false)
                    pumpUntil "The pair's list did not change order" (fun () -> (pair :> IGroup).windows.list=[he;hd])
                    sessions.saveSessionNow()
                    let cachedPair =
                        sessions.loadSession() |> Option.bind(fun ws ->
                            ws.groups.list |> List.tryPick(fun group ->
                                let group = group :?> WorkspaceGroup
                                if group.windows.list |> List.exists(fun window -> (window :?> WorkspaceWindow).title="Pane D") then Some group else None))
                    let titleAt (group:WorkspaceGroup) index = (group.windows.list.[index] :?> WorkspaceWindow).title
                    check (cachedPair |> Option.exists(fun group ->
                            group.split |> Option.exists(fun split ->
                                split.panes |> List.exists(fun (index,pane) -> pane.levels=[Stacked,First] && titleAt group index="Pane D") &&
                                split.panes |> List.exists(fun (index,pane) -> pane.levels=[Stacked,Second] && titleAt group index="Pane E"))))
                          (sprintf "A session written from the cache named the panes by stale places: %A" (cachedPair |> Option.map(fun group -> group.split,group.windows.list |> List.map(fun window -> (window :?> WorkspaceWindow).title))))
                // Taken apart and put away, as a sign-in leaves them, the session puts them back split.
                onGroup pair (fun group -> group.removeWindow hd; group.removeWindow he)
                (pair :> IGroup).destroy()
                pumpUntil "The pair did not exit" (fun () -> pair.isExited)
                for hwnd in [hd;he] do OS().windowFromHwnd(hwnd).move(Rect(Pt(-20000,-20000),Sz(640,480)))
                let mutable restored : WorkspaceRestoreResult option = None
                sessions.restoreSession(false,ignore,fun result -> restored <- Some result)
                pumpUntil "The session did not restore" (fun () -> restored.IsSome)
                let groupOf hwnd = desktopApi.groups.list |> List.tryFind(fun group -> group.windows.contains((=) hwnd)) |> Option.map(fun group -> group :?> GroupInfo)
                // The frame comes back fitted to a work area, as a restore keeps it on screen: on a
                // small screen, a single one of 768 lines say, that is not the frame saved.
                let fitted = WorkspaceData.fitRect (Mon.all.map(fun mon -> mon.workRect).list) frame
                pumpUntil "The pair did not come back split from the session" (fun () ->
                    match groupOf hd with
                    | Some info ->
                        onGroup info (fun group ->
                            group.splitLayout |> Option.exists(fun s -> SplitView.windows s=[hd;he] && s.tree.axis=Stacked && abs(s.tree.ratio-0.3)<0.001) &&
                            group.layoutFrame=fitted)
                    | None -> false)
                groupOf hd |> Option.iter(fun info ->
                    onGroup info (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
                    (info :> IGroup).destroy())
                pumpUntil "The restored pair did not exit" (fun () -> (groupOf hd).IsNone && (groupOf he).IsNone)
                // One pane open and the other found only on a later try, after its app started:
                // the split is rebuilt once both are there. Rebuilt from each try's own windows,
                // neither try had two of them, and the pair came back as plain tabs.
                do
                    for hwnd in [hd;he] do OS().windowFromHwnd(hwnd).move(Rect(Pt(-20000,-20000),Sz(640,480)))
                    // Only the first pane is open: the other is not among the windows at all, as
                    // any window of its app would stand in for it by the title-free pass.
                    workspaceWindows <- List2([hd])
                    let mutable first : WorkspaceRestoreResult option = None
                    sessions.restoreSession(false,ignore,fun result -> first <- Some result)
                    pumpUntil "The session did not restore its first try" (fun () -> first.IsSome && (groupOf hd).IsSome)
                    check (first.Value.pending |> List.exists(fun (_,window) -> window.title="Pane E") && (groupOf he).IsNone)
                          (sprintf "The first try did not leave the other pane pending: %A" (first.Value.pending |> List.map(fun (_,window) -> window.title)))
                    workspaceWindows <- List2([he])
                    let again = sessions.retry first.Value
                    check (again.restored>=1) (sprintf "The later try did not find the other pane: %A" again.missing)
                    pumpUntil "The pair did not come back split over two tries" (fun () ->
                        match groupOf hd with
                        | Some info -> onGroup info (fun group -> group.splitLayout |> Option.exists(fun s -> SplitView.windows s=[hd;he] && s.tree.axis=Stacked))
                        | None -> false)
                    workspaceWindows <- List2([a;b;hd;he])
                    groupOf hd |> Option.iter(fun info ->
                        onGroup info (fun group -> for hwnd in group.windows.items.list do group.removeWindow hwnd)
                        (info :> IGroup).destroy())
            // A tab dragged out onto the desktop keeps the size the group had; where a side spans most
            // of the screen, the whole window is scaled down with its proportions kept.
            do
                use f = new Form(Text="Own size",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000),Size=Drawing.Size(640,480))
                let hwnd = f.Handle
                let alone = desktopApi.createGroup(false) :?> GroupInfo
                (alone :> IGroup).addWindow(hwnd,false)
                pumpUntil "Own-size window did not group" (fun () -> nativeOrder alone=[hwnd])
                let work = Screen.PrimaryScreen.WorkingArea
                let workRect = Rect(Pt(work.X,work.Y),Sz(work.Width,work.Height))
                let tabSize = Sz(100,24)
                let layout = onGroup alone (fun group ->
                    group.chooseAlignment(TabCenter,hwnd)
                    group.tabLayout)
                let centred = {sourceInFront=true; tab=Tab hwnd; tabSize=tabSize; tabOffset=Pt(10,10); layout=layout}
                let mutable sourceInFront = true
                let dropAt (pt:Pt) (size:Sz) =
                    OS().windowFromHwnd(hwnd).move(Rect(Pt(-20000,-20000),size))
                    let data = {centred with sourceInFront=sourceInFront; layout=onGroup alone (fun group -> group.tabLayout)}
                    (desktop :> IDragDropParent).dragDrop((pt,box data))
                    pumpUntil "The dropped window was not placed" (fun () -> OS().windowFromHwnd(hwnd).placement.rcNormalPosition.x<> -20000)
                    // Shown, as the program shows a dropped window, so its frame can be read.
                    OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                    OS().windowFromHwnd(hwnd).visibleBounds
                let dropped (size:Sz) = (dropAt (Pt(work.X+200,work.Y+200)) size).size
                // Resized since it joined, the group's size is what comes out; read once at joining,
                // the window's own size brought back a size the group had long left.
                let modestGroup = Sz(work.Width/2,work.Height/2)
                OS().windowFromHwnd(hwnd).move(Rect(Pt(-20000,-20000),modestGroup))
                let groupVisible = OS().windowFromHwnd(hwnd).visibleBounds.size
                let landed = dropped modestGroup
                check (landed=groupVisible) (sprintf "A tab dragged out of a modest group did not keep the group's size: %dx%d instead of %dx%d" landed.width landed.height groupVisible.width groupVisible.height)
                // Screen-sized, maximized or snapped to half the screen, the window comes out scaled
                // as a whole, its widest share of the screen at three fifths. Taken side by side, a
                // half-screen group came out squashed; judged whole without scaling, it came out the
                // screen's full height, pushed up to its top.
                for group in [Sz(work.Width,work.Height);Sz(work.Width/2,work.Height)] do
                    OS().windowFromHwnd(hwnd).move(Rect(Pt(-20000,-20000),group))
                    let before = OS().windowFromHwnd(hwnd).visibleBounds.size
                    let landed = dropAt (Pt(work.X+work.Width/2,work.Y+work.Height/2)) group
                    let ratio (size:Sz) = float size.width/float size.height
                    let share = max (float landed.width/float work.Width) (float landed.height/float work.Height)
                    check (abs(ratio landed.size-ratio before)<0.01 && abs(share-0.6)<0.01 && landed.top>work.Y)
                          (sprintf "A tab dragged out of a %dx%d group did not keep its proportions at three fifths of the screen: %A, %dx%d" before.width before.height landed landed.width landed.height)
                // Made smaller, the window lands with its centred tab still under the pointer: placed
                // by the group's width, it came out hundreds of pixels to the left.
                let mid = Pt(work.X+work.Width/2,work.Y+work.Height/3)
                let landed = dropAt mid (Sz(work.Width,work.Height))
                let grip() = onGroup alone (fun group ->
                    let r = group.ts.rowTab centred.tab
                    r.location.add(centred.offsetIn r.size))
                pumpUntilShowing "The resized tab did not stay under the pointer"
                    (fun () -> sprintf "pointer=%A grip=%A frame=%A" mid (grip()) landed)
                    (fun () -> (grip()).distance mid<=2.0)
                // From a row under its window, the window lands above the tab, its row beneath it, instead of
                // starting below the pointer with the row a window's height further down.
                onGroup alone (fun group -> group.ts.dock <- TabDockBottom)
                let low = Pt(work.X+work.Width/2,work.Y+work.Height*4/5)
                let landedBelow = dropAt low (Sz(work.Width,work.Height))
                pumpUntilShowing "The bottom row did not stay under the pointer"
                    (fun () -> sprintf "pointer=%A grip=%A frame=%A" low (grip()) landedBelow)
                    (fun () -> (grip()).distance low<=2.0 && landedBelow.y<low.y)
                // Compare against the real strip after a drop, including a manually moved icon column.
                for dock in [TabDockLeft;TabDockRight] do
                    onGroup alone (fun group -> group.applyTabLayout {layout with inheritDock=false;inheritIcons=false;dock=dock; iconOnly=true; position=Some 0.75})
                    let x = if dock=TabDockLeft then work.Width/4 else 3*work.Width/4
                    let pointer = Pt(work.X+x,work.Y+work.Height/2)
                    let side = dropAt pointer modestGroup
                    pumpUntilShowing "The side tab did not stay under the pointer"
                        (fun () -> sprintf "%A pointer=%A grip=%A frame=%A" dock pointer (grip()) side)
                        (fun () -> (grip()).distance pointer<=2.0)
                onGroup alone (fun group -> group.applyTabLayout layout)
                for corner in [Pt(work.X+5,work.Y+5);Pt(work.Right-5,work.Bottom-5);Pt(work.X+5,work.Bottom-5);Pt(work.Right-5,work.Y+5)] do
                    let at = dropAt corner (Sz(work.Width,work.Height))
                    let areas = Mon.all.list |> List.map(fun m -> m.workRect)
                    check (DragOutPlacement.reachable areas at=at && not (workRect.completlyContains at))
                          (sprintf "A tab dropped at %A lost its reachable overhang: %A in %A" corner at work)
                // Let go, the window comes in front of what lay over it: its old group took the
                // foreground as the tab left it, showing the panes the tab had parked, and the window
                // landed under them.
                do
                    use cover = new Form(Text="Cover",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(work.X,work.Y),Size=Drawing.Size(work.Width,work.Height))
                    cover.Show()
                    OS().windowFromHwnd(cover.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
                    let isAbove (upper:IntPtr) (lower:IntPtr) =
                        let rec walk (current:IntPtr) = current<>IntPtr.Zero && (current=upper || walk (WinUserApi.GetWindow(current,GetWindowConstants.GW_HWNDPREV)))
                        walk (WinUserApi.GetWindow(lower,GetWindowConstants.GW_HWNDPREV))
                    check (isAbove cover.Handle hwnd) "The test could not put a window over the one it drops"
                    sourceInFront <- false
                    cover.Activate()
                    let foreground = WinUserApi.GetForegroundWindow()
                    dropAt mid (Sz(work.Width,work.Height)) |> ignore
                    pumpUntil "A dropped background tab stayed behind the covering window" (fun () -> isAbove hwnd cover.Handle)
                    sourceInFront <- true
                    dropAt mid (Sz(work.Width,work.Height)) |> ignore
                    pumpUntil "The dropped window did not come in front" (fun () -> isAbove hwnd cover.Handle)
                onGroup alone (fun group -> group.removeWindow hwnd)
                (alone :> IGroup).destroy()
            printfn "PASS: real HWND grouping, duplicate add, reorder, cross-STA transfer, six cross-orientation drags, destroyed-window removal, ungrouping, taskbar recovery, taskbar icon rebuilds and the session's splits."
        finally
            let rest = desktopApi.groups.list |> List.map(fun g -> g :?> GroupInfo)
            for info in List.distinct([source;target;combined] @ rest) do
                if not info.isExited then
                    onGroup info (fun group ->
                        for hwnd in group.windows.items.list do group.removeWindow hwnd)
                    (info :> IGroup).destroy()
            pumpUntil "Groups remained registered after teardown" (fun () -> desktop.retainedGroupCount = 0)
            check (ResourceCounters.globalHookCount()=baselineHooks) "The last group left a global hook installed"
            for form in forms do form.Dispose()
    finally
        Environment.CurrentDirectory <- previousDirectory
TestInit.run main
