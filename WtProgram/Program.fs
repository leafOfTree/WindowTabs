//namespace Bemo
open Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Diagnostics
open System.IO
open System.Text
open System.Reflection
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Forms
open Microsoft.FSharp.Reflection
open Bemo.Win32
open Bemo.Json
open Microsoft.Win32

/// The Windows Run entry that starts WindowTabs at sign-in.
module RunAtStartup =
    let command (exePath:string) = sprintf "\"%s\"" exePath
    /// The entry names another copy, or none: true for a copy moved or upgraded elsewhere since
    /// the setting was turned on, which would otherwise start the old one, or nothing.
    let isStale (registered:string) (exePath:string) =
        String.IsNullOrWhiteSpace registered ||
        not (String.Equals(registered.Trim().Trim('"'),exePath,StringComparison.OrdinalIgnoreCase))

type ProgramInput =
    | WinEvent of (IntPtr * WinEvent)
    | ShellEvent of (IntPtr * ShellEvent)

/// What discovery watches on each app window, besides the shell's notices.
/// The group a window is in, as the main thread's snapshots have it. While a tab moves between
/// groups the snapshots can list it in both, or in neither yet, so the group is found by the
/// tabs beside it: the one holding most of them, and the window itself where that ties.
module GroupLookup =
    let pick (windowsOf:'g -> IntPtr list) (groups:'g list) (hwnd:IntPtr) (peers:IntPtr list) =
        let holding = groups |> List.filter(fun group -> List.contains hwnd (windowsOf group))
        match holding with
        | [only] -> Some only
        | _ ->
            let others = peers |> List.filter((<>) hwnd)
            let candidates = if holding.IsEmpty then groups else holding
            candidates
            |> List.map(fun group -> group,(windowsOf group |> List.filter(fun window -> List.contains window others) |> List.length))
            |> List.filter(fun (group,shared) -> shared>0 || List.contains group holding)
            |> List.sortByDescending snd
            |> List.tryHead |> Option.map fst

/// The winning source determines both the destination and the metadata of a new group.
/// A saved token or rule without a live target still wins and starts its own group.
module GroupingPolicy =
    type Source = Dropped | Requested | PendingFolder | Restored of int | Rule of string | Automatic | Independent

    let choose dropped requested pendingFolder restored rule automatic =
        if dropped then Dropped,None else
        match requested() with
        | Some group -> Requested,Some group
        | None when pendingFolder() -> PendingFolder,None
        | None ->
            match restored() with
            | Some(token,group) -> Restored token,group
            | None ->
                match rule() with
                | Some(id,group) -> Rule id,group
                | None ->
                    match automatic() with
                    | Some group -> Automatic,group
                    | None -> Independent,None

    let mayRegroup manual exited retiring = not (manual || exited || retiring)

module DiscoveryEvents =
    let isBrowserTearOff className hwnd capture moving =
        (className = "Chrome_WidgetWin_1" || className = "MozillaWindowClass") &&
        (capture <> IntPtr.Zero || moving = hwnd)

    /// Shown and hidden; uncloaked too, as Chromium browsers cloak a new window themselves for a
    /// moment as it starts. Looked at then it is hidden and not grouped, and its uncloaking is the
    /// only sign it is shown: missed, the window joined at the next full scan, behind the tab in
    /// front and last in the strip. Moves only while the window is full screen.
    let forWindow fullScreen =
        [WinEvent.EVENT_OBJECT_SHOW;WinEvent.EVENT_OBJECT_HIDE;WinEvent.EVENT_OBJECT_UNCLOAKED] @
        (if fullScreen then [WinEvent.EVENT_OBJECT_LOCATIONCHANGE] else [])

type Program(lifetime:LifetimeScope, ?settings:Settings, ?readMergeDesktop:IntPtr -> Guid option) as this =
    let version = AssemblyInfo.informationalVersion
    let isStandAlone = System.Diagnostics.Debugger.IsAttached 

    let Cell = CellScope()
    let os = OS()
    let invoker = InvokerService.invoker
    do Notice.useThread (invoker :> IDispatcher)
    let taskSwitchCell = Cell.create(None)
    let mutable initialDiscoveryComplete = false
    let mutable startupInputReady = false
    let tabSearchCell = Cell.create(None:TabSearchForm option)
    let groupEditorCell = Cell.create(None:GroupEditorForm option)
    let mutable loadingEditor = false
    let popupOrigin = PopupOrigin()
    /// What was typed when each box last closed, offered again, selected, the next time it opens.
    let mutable lastWindowQuery = ""
    let mutable lastGroupQuery = ""
    let mutable lastPaletteQuery = ""
    /// The row each box had chosen as it closed, chosen again with its search.
    let mutable lastWindowRow : IntPtr option = None
    let mutable lastGroupRow : IntPtr option = None
    let mutable lastPaletteRow : IntPtr option = None
    let isTabMonitoringSuspendedCell = Cell.create(0)
    let llMouseEvent = Event<_>()

    // case 727 outlook calendar items appear behind outlook main window
    let delayTabExeNames = Set2(List2(["outlook.exe"]))

    let settingsManager = lifetime.Own(settings |> Option.defaultWith(fun () -> new Settings(isStandAlone)))
    let themeMonitor = lifetime.Own(ThemeService.startMonitoring invoker GlassWallpaper.Read)
    do lifetime.Own({new IDisposable with member _.Dispose() = StandalonePinnedFrames.clear()}) |> ignore

    let inShutdown = Cell.create(false)
    let isSubscribed = lifetime.Own(new OwnedSubscriptions<IntPtr>())
    /// Minimize and always-on-top can change stacking order without activating a window.
    let lastActivated = Dictionary<IntPtr,int64>()
    /// Subscribed while full screen, with their moves: watched anew once they are windows again.
    let subscribedFullScreen = HashSet<IntPtr>()
    let isDroppedAndAwaitingGrouping = Cell.create(Set2())
    let droppedTabs = HashSet<IntPtr>()
    let browserDrags = HashSet<IntPtr>()
    let windowColors = WindowTabColors()
    let mutable iconLayouts : Map<IntPtr,TabIconLayout> = Map.empty
    let iconLayout hwnd = iconLayouts.TryFind hwnd |> Option.defaultValue TabIconLayout.CustomMain
    let mutable windowIcons : Map<IntPtr,string> = Map.empty
    // An immutable map swapped whole on the main thread, so tab strips on group threads
    // read renames without waiting for it: tab text is rebuilt on every title change.
    let mutable windowNameOverride : Map2<IntPtr,string option> = Map2()
    let restoredCustomizations,pendingCustomizationCleanup =
        WindowCustomizations.restore WindowCustomizations.identity settingsManager.settingsJson
    do
        for hwnd,name,color,icon,layout in restoredCustomizations do
            if layout<>TabIconLayout.CustomMain then iconLayouts <- iconLayouts.Add(hwnd,layout)
            icon |> Option.iter(fun path -> windowIcons <- windowIcons.Add(hwnd,path))
            windowNameOverride <- windowNameOverride.add hwnd name
            windowColors.setOverride hwnd color
    let saveWindowCustomizations() =
        let entries = os.windowsInZorder.toArray |> Array.choose(fun window ->
            let name = windowNameOverride.tryFind(window.hwnd).bind(id)
            let color = windowColors.getOverride window.hwnd
            let icon = windowIcons.TryFind window.hwnd
            let layout = iconLayout window.hwnd
            if name.IsNone && color.IsNone && icon.IsNone && layout=TabIconLayout.CustomMain then None
            else Some(window.hwnd,name,color,icon,layout)) |> Array.toList
        let root = settingsManager.settingsJson
        root.["windowCustomizations"] <- WindowCustomizations.write WindowCustomizations.identity entries
        settingsManager.settingsJson <- root

   
    let isFirstRun = settingsManager.fileExists.not
    do Localization.setPreference settingsManager.settings.language

    // The old default tab overlap. Tabs used to be bezier trapezoids, drawn to
    // slide under one another; the rounded rectangles that replaced them cannot
    // overlap without eating each other's corners.
    let legacyTabOverlap = 20

    do
        let original = settingsManager.settings.version
        settingsManager.update <| fun s ->
            // Runs once, on the startup that first sees a new version: an
            // overlap the user picked after upgrading must not be reset on the
            // next launch. An overlap they chose themselves is left alone, even
            // though it will look tighter than it used to.
            let appearance =
                if original <> String.Empty && original <> version && s.appearance.geometry.overlap = legacyTabOverlap
                then { s.appearance.geometry with overlap = 0 }
                else s.appearance.geometry
            { s with version = version; appearance = {s.appearance with geometry=appearance} }

    let registerShellHooks =
        lifetime.Own(os.registerShellHooks <| fun (hwnd, shellEvent) ->
            match shellEvent with
            | ShellEvent.HSHELL_WINDOWCREATED -> this.receive(ShellEvent(hwnd, shellEvent))
            | ShellEvent.HSHELL_WINDOWDESTROYED -> this.receive(ShellEvent(hwnd, shellEvent))
            | ShellEvent.HSHELL_FLASH when ShowDesktopCoordinator.shouldSuppressFlash() ->
                if hwnd<>IntPtr.Zero && WinUserApi.IsWindow hwnd then
                    Win32Helper.FlashWindow(hwnd, FlashWindowExFlags.FLASHW_STOP, 0) |> ignore
            | _ -> ())


    // Each hotkey runs the command its shortcut key belongs to; the commands and their default
    // shortcuts live in Commands and SettingsCatalog.
    let hotKeyManager = lifetime.Own(new HotKeyManager())
    let tags = lifetime.Own(new WindowTagActions(settingsManager,hotKeyManager,this.activateWindow,
                                            this.showChoices,this.showQuestion,this.showTagEditor,this.browseTags,this.applyGroupEdits))
    let suppressedDefaults = FocusShortcuts.suppressedDefaults settingsManager.readJson (tags :> IWindowTags).Snapshot
    /// The window each key was given to in the window search, by its code: the key goes there while
    /// it is open, whatever its name has become or however many share it.
    let boundWindows = Dictionary<int,IntPtr>()
    /// The live group each key was given to in Switch groups, by its code -> groupToken.
    let boundGroups = Dictionary<int,int>()
    // Native events can pump during startup, before the filter is registered in run.
    // The initial full refresh processes those windows once the services are ready.
    let refreshQueue = lifetime.Own(new WindowRefreshQueue(30, this.updateChangedWindows, this.updateAppWindows,
                                            isReady=(fun () -> Services.has<IFilterService>() && Services.has<IProgram>() && not Services.desktop.isDragging)))
    /// When each new auto-grouped window was first seen before Windows placed it on a desktop.
    let awaitingDesktop = Dictionary<IntPtr,DateTime>()
    /// Windows this run has grouped. Only the first grouping of a window restores its saved
    /// group; later regrouping (rule edits, auto grouping turned on) must apply the new choice.
    let groupedThisRun = HashSet<IntPtr>()
    /// Keep first placement eligible across desktop retries, but never on startup or regrouping.
    let newAutoWindows = HashSet<IntPtr>()
    /// Groups made by hand, kept after their windows close.
    let mutable remembered = settingsManager.rememberedGroups
    // During restoration the first window of a multi-window strip also looks like a singleton.
    // Count native tokens before deciding whether a matching rule may claim it.
    let restartCounts = lazy (
        os.windowsInZorder.list |> List.choose(fun window -> WindowGroupToken.read window.hwnd)
        |> List.countBy id |> Map.ofList)
    let rememberedToken token = remembered |> List.exists(fun saved -> saved.id=token)
    /// Groups saved with a trail of titles, cut back to their open windows once they are found.
    let mutable trailed = settingsManager.trailedRememberedGroups
    /// Titles two windows of a program had at once, newest first: neither recorded nor matched.
    let mutable sharedTitles = settingsManager.sharedTitles
    /// Shared titles found as a window opened, saved with the next record of the groups.
    let mutable sharedUnsaved = false
    /// The open windows of each group made by hand when App rules was last told.
    let mutable shownOpen : (int * (IntPtr * string * bool) list) list = []
    /// Each window's program, looked up once.
    let appKeys = Dictionary<IntPtr,string>()
    /// New windows of an app with remembered windows whose title may still settle into a
    /// remembered one: when each was first seen and the group it was put in.
    let settling = Dictionary<IntPtr,DateTime * GroupInfo>()
    /// The program and title each grouped window was last recorded with: a window still open whose
    /// title changed is no longer known by the old one.
    // Only a previously recorded live member can reclaim a title after a collision.
    let mutable titleOwners = Map.empty<RememberedMember,IntPtr * int>
    let mutable uniqueSince = Map.empty<RememberedMember,DateTime>
    let recordedAs = Dictionary<IntPtr,RememberedMember>()
    /// Checks settling titles once a second, only while there are any.
    let settleTimer = lifetime.Own(new System.Windows.Forms.Timer(Interval=1000))
    /// Groups are recorded a moment after they change, once for a burst of changes.
    let rememberSoon = lifetime.Own(new CoalescedAction(500, fun () -> this.rememberGroups()))
    /// Remembered windows that closed while Windows was not signing out, each with when: closed
    /// by hand, they leave their group as a tab dragged out does, once the grace is over.
    let closedByHand = ResizeArray<RememberedMember * DateTime>()
    let forgetSoon = lifetime.Own(new CoalescedAction(1000, fun () -> this.forgetClosed()))
    /// The session, written as the groups change, as Windows signs out and at exit, so a
    /// sign-in finds the last state; a window moved or retitled since is kept by the last two.
    /// A window carrying a group token at start means WindowTabs alone restarted: the tokens
    /// put the groups back and the session is left alone.
    let sessions = WorkspaceModel()
    let sessionSoon = lifetime.Own(new CoalescedAction(3000, fun () -> this.saveSession()))
    let mutable tokensSeen = false
    /// Each group's members as last seen, so a title change alone writes no session.
    let sessionMembers = Dictionary<IntPtr,IntPtr list>()
    /// Nothing is written until the start has decided about the last session: the groups the
    /// first scan forms on its own came to be saved over it before it was restored.
    let mutable sessionReady = false
    /// Windows is signing out: the session is written now, while the apps are still open, and not
    /// again at exit, when some have closed already and would be missing from it.
    let mutable sessionEnding = false
    /// What the command line that started this copy asked for, done once the first scan is over.
    let mutable startupRequest : CommandLineRequest option = None
    let launches = lifetime.Own(new WindowLaunchTracker(isManual=(fun group -> this.isHandMade group),
                                                        rediscover=refreshQueue.RequestWindow))
    let groupTemplates = lifetime.Own(new GroupTemplateLauncher(launches))
    /// Automatic groups of one app that have come to share a desktop are looked for at most once a second.
    let mergeDesktops = DesktopLookup(defaultArg readMergeDesktop VirtualDesktop.readMergeDesktop,
                            (fun work -> ThreadPool.QueueUserWorkItem(WaitCallback(fun _ -> work())) |> ignore),notifyRefresh=true)
    let mergePending = HashSet<IntPtr>()
    let mutable mergeRetryUntil = DateTime.MinValue
    let mutable mergeAfterDrag = false
    let mergeSoon = lifetime.Own(new CoalescedAction(1000, fun () ->
        if Services.desktop.isDragging then mergeAfterDrag <- true
        else this.mergeAutoGroups true))
    let checkNewMembership() =
        mergeRetryUntil <- DateTime.UtcNow.AddSeconds(10.0)
        mergeSoon.Request()
    let mutable recordingShortcut = false
    /// The shell sees a window go full screen a moment after it does, so an event is followed by
    /// a few checks over the next two seconds rather than one; nothing runs between events.
    let fullScreenFollowUp = lifetime.Own(new System.Windows.Forms.Timer(Interval=250))
    let mutable fullScreenChecksLeft = 0
    let mutable fullScreenStateSeen = -1
    let ownProcess = Diagnostics.Process.GetCurrentProcess().Id
    let mutable fullScreenBefore = false
    let mutable fullScreenForeground : IDisposable option = None
    let mutable fullScreenResize : IDisposable option = None
    let mutable fullScreenResizePid = 0
    let desktopRetry = lifetime.Own(new CoalescedAction(100, fun () ->
                                        for hwnd in List.ofSeq awaitingDesktop.Keys @ List.ofSeq browserDrags do refreshQueue.RequestWindow hwnd))

    do
        // A new window waiting only for its desktop is grouped as soon as Windows tells it, not a
        // refresh later: it stood at its own size the longer before taking its group's.
        lifetime.Own(VirtualDesktop.groupingReady.Subscribe(fun hwnd ->
            invoker.asyncInvoke(fun () ->
                if awaitingDesktop.ContainsKey hwnd then this.updateChangedWindows [|hwnd|]
                else refreshQueue.RequestWindow hwnd))) |> ignore
        lifetime.Own(mergeDesktops.Ready.Subscribe(fun hwnd ->
            invoker.asyncInvoke(fun () ->
                if mergePending.Remove hwnd && mergePending.Count=0 && not inShutdown.value then
                    this.mergeAutoGroups false))) |> ignore
        Services.registerLocal launches
    let inputDesktop = Desktop(this :> IDesktopNotification, Services.settings, invoker :> IDispatcher)
    do
        lifetime.Own({new IDisposable with
            member _.Dispose() = taskSwitchCell.value.iter(fun switcher -> (switcher :> IDisposable).Dispose())}) |> ignore
        lifetime.Own({new IDisposable with
            member _.Dispose() = tabSearchCell.value.iter(fun search -> search.Close())}) |> ignore
        Services.register(DispatchedWindowTags(tags,invoker :> IDispatcher) :> IWindowTags)
        this.registerHotKeys()
        // A reload can remove a file temporarily. Release its chord, retaining the
        // binding in settings so putting the file back restores it without a restart.
        lifetime.Own(ThemeRegistry.fileChoicesChanged.Subscribe(fun (removed,added) ->
            let key = ChoiceShortcut.key SettingRows.presetId
            for id in removed do hotKeyManager.unregister (key id)
            for id in added do
                let name = key id
                let code = (this :> IProgram).getHotKey name
                if code<>0 then Commands.byShortcut name |> Option.iter(fun command -> this.restoreCommandKey command name code))) |> ignore
        this.holdHotKeys()
        lifetime.Own((tags :> IWindowTags).FocusChanged.Subscribe(fun () -> this.holdHotKeys())) |> ignore
        let mutable hadTags = not (tags :> IWindowTags).Snapshot.tags.IsEmpty
        lifetime.Own(Services.settings.notifyValue "windowTags" (fun _ ->
            let any = not (tags :> IWindowTags).Snapshot.tags.IsEmpty
            if any<>hadTags then
                hadTags <- any
                this.holdHotKeys())) |> ignore
        // While a shortcut is recorded, the keys go to the box rather than to what they run.
        lifetime.Own(ShortcutRecording.Changed.Subscribe(fun recording ->
            recordingShortcut <- recording
            this.holdHotKeys())) |> ignore
        // The tab commands' keys follow the window in front: as it changes, as a window gets or
        // loses its tabs, and as an app is set to keep its keys.
        lifetime.Own(os.setSingleWinEvent WinEvent.EVENT_SYSTEM_FOREGROUND (fun hwnd ->
            this.receive(WinEvent(hwnd,WinEvent.EVENT_SYSTEM_FOREGROUND)))) |> ignore
        lifetime.Own(Services.settings.notifyValue "disabledShortcutPaths" (fun _ -> this.holdHotKeys())) |> ignore
        Services.desktop.groupChanged.Add <| fun _ ->
            tags.DesktopChanged()
            invoker.asyncInvoke(fun() -> this.holdHotKeys())
        Services.desktop.groupExited.Add <| fun _ ->
            tags.GroupExited()
            invoker.asyncInvoke(fun() -> this.holdHotKeys())
        lifetime.Own({new IDisposable with
            member _.Dispose() = for hook in [fullScreenForeground;fullScreenResize] do hook |> Option.iter(fun hook -> hook.Dispose())}) |> ignore
        fullScreenFollowUp.Tick.Add(fun _ ->
            this.checkFullScreen()
            fullScreenChecksLeft <- fullScreenChecksLeft-1
            if fullScreenChecksLeft<=0 then
                fullScreenChecksLeft <- 0
                fullScreenFollowUp.Stop())
        this.watchFullScreen()
        lifetime.Own(Services.settings.notifyValue "pauseInFullScreen" (fun _ -> this.watchFullScreen())) |> ignore
        lifetime.Own(Services.settings.notifyValue "enableNumberLeader" (fun value ->
            if unbox<bool> value then
                if not ((this :> IProgram).setHotKey "numberLeader" ((this :> IProgram).getHotKey "numberLeader")) then
                    Services.settings.setValue("enableNumberLeader",box false)
                    // Said beside the switch just turned, not in a box to dismiss.
                    Notice.error (tr Strings.Settings.numberLeader.caption) (tr Strings.Shortcuts.inUse)
            else hotKeyManager.unregister "numberLeader")) |> ignore
        if not SettingsCatalog.packaged then
            lifetime.Own(Services.settings.notifyValue "runAtStartup" this.updateRunAtStartup) |> ignore
        let switcherSubscription = Services.settings.notifyValue "replaceAltTab" (fun value ->
            if initialDiscoveryComplete then this.updateTaskSwitcher value)
        lifetime.Own(tags.AltTabChanged.Subscribe(fun () ->
            if initialDiscoveryComplete && not inShutdown.value &&
               not (taskSwitchCell.value |> Option.exists(fun (controller:TaskSwitcher) -> controller.RefreshingScope)) then
                taskSwitchCell.value.iter(fun (controller:TaskSwitcher) -> controller.Cancel())
                this.updateTaskSwitcher(Services.settings.getValue "replaceAltTab"))) |> ignore
        let languageSubscription = Services.settings.notifyValue "language" (fun value -> Localization.setPreference (unbox value))
        lifetime.Own(switcherSubscription) |> ignore
        lifetime.Own(languageSubscription) |> ignore
        Services.desktop.groupExited.Add <| fun _ -> invoker.asyncInvoke(fun() -> refreshQueue.RequestAll())
        Services.desktop.groupRemoved.Add <| fun _ -> invoker.asyncInvoke(fun() -> refreshQueue.RequestAll())
    
    member this.desktop = Services.desktop
    member this.isTabMonitoringSuspended
        with get() = isTabMonitoringSuspendedCell.value > 0

    member private this.updateRunAtStartup(value)=
        let runAtStartup = value.cast<bool>()
        use key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true)
        let keyName = "WindowTabs"
        if runAtStartup then
            let entryAssembly = System.Reflection.Assembly.GetEntryAssembly()
            let exeUri = Uri(entryAssembly.CodeBase)
            key.SetValue(keyName, RunAtStartup.command exeUri.LocalPath)
        else
            key.DeleteValue(keyName, false)

    /// With the setting on, the entry follows the copy started last, as that copy replaced the
    /// running one; the setting alone only writes it when changed.
    member this.claimRunAtStartup() =
        if not SettingsCatalog.packaged && settingsManager.settings.runAtStartup then
            try
                let exePath = Uri(System.Reflection.Assembly.GetEntryAssembly().CodeBase).LocalPath
                use key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false)
                let registered = if isNull key then null else key.GetValue("WindowTabs") :?> string
                if RunAtStartup.isStale registered exePath then this.updateRunAtStartup(box true)
            with _ -> ()

    member this.isAppWindow(window:Window) =
        Services.filter.isAppWindow(window.hwnd)

    member this.isTabbableWindow(window:Window) = 
        Services.filter.isTabbableWindow(window.hwnd)

    member this.isAppWindowStyle(window:Window) =
        Services.filter.isAppWindowStyle(window.hwnd)

    /// An explicit new tab goes back to its source group before passive placement.
    member this.openNewTab(hwnd:IntPtr) =
        match this.desktop.groups.tryFind(fun group -> group.windows.contains((=)hwnd)) with
        | Some(:? GroupInfo as group) ->
            let path = os.windowFromHwnd(hwnd).pid.processPath
            launches.NewTab(group,hwnd,path)
        | _ -> ()

    member private this.autoGroupKind(group:IGroup) =
        let info = group :?> GroupInfo
        if not (this.isHandMade info) then AutoGroup.Automatic
        elif group.windows.count=1 && not (rememberedToken info.group.groupToken) then AutoGroup.Detached
        else AutoGroup.Manual

    member this.tryAutoGroup(window:Window) =
        if ((this :> IProgram).autoGroupingForApp(window.pid.processPath)).effective then
            let hwndZorders = os.windowZorders
            let groups = this.desktop.groups
            let groups = groups.where(fun g ->
                g.windows.count > 0 && not(g.windows.contains((=)window.hwnd)) &&
                (g :?> GroupInfo).ruleGroupId.IsNone && not (g :?> GroupInfo).isRetiring && not (g :?> GroupInfo).isExited &&
                not (g :?> GroupInfo).awaitsGroupingDesktop)
            let groups = groups.sortBy(fun g ->
                let front = g.windows.map(fun hwnd -> hwndZorders.tryFind(hwnd).def(Int32.MaxValue)).minBy(id)
                let recent =
                    match g.windows.list with
                    | [hwnd] when this.autoGroupKind g=AutoGroup.Detached ->
                        match lastActivated.TryGetValue hwnd with true,at -> at | _ -> 0L
                    | _ -> 0L
                -recent,front)
            Some(AutoGroup.pick (newAutoWindows.Contains window.hwnd) (fun (g:IGroup) -> g.windows)
                    this.autoGroupKind this.appKey VirtualDesktop.groupingDesktopId groups window.hwnd)
        else None

    /// Promote the singleton only on a new arrival. Until then passive scans must leave it alone.
    member private this.prepareJoin(window:Window,source,target:IGroup) =
        if not (newAutoWindows.Contains window.hwnd) then None else
        match source with
        | GroupingPolicy.Automatic ->
            match this.autoGroupKind target with
            | AutoGroup.Detached ->
                (target :?> GroupInfo).group.isManual <- false
                None
            | AutoGroup.Manual -> Some window.pid.processPath
            | AutoGroup.Automatic -> None
        | GroupingPolicy.Rule _ -> Some window.pid.processPath
        | _ -> None

    /// A window that was in a group before WindowTabs restarted goes back to it, ahead of rules
    /// and auto grouping, so groups made by hand are kept; the first of its group starts it again.
    member this.restoredToken(hwnd:IntPtr) =
        if groupedThisRun.Contains hwnd then None
        else
            let token = WindowGroupToken.read hwnd
            if token.IsSome then tokensSeen <- true
            token

    member private this.sessionMode = string(Services.settings.getValue("sessionRestore"))

    /// The shortcuts let go of their keys while one is being recorded or a full-screen app runs.
    /// The tab commands' keys, besides, are the app's while the command could do nothing for the
    /// window in front: one with no tabs, or alone in its group for Next tab, or one whose app
    /// keeps its keys (`ShortcutRules`). The keys held everywhere stay.
    member private this.holdHotKeys() =
        if recordingShortcut || FullScreenPause.isPaused() then hotKeyManager.suspend()
        else
            let foreground = WinUserApi.GetForegroundWindow()
            let path = try os.windowFromHwnd(foreground).pid.processPath with _ -> ""
            let keepsKeys = lazy (not (ShortcutRules.enabled path))
            let changed =
                hotKeyManager.hold (fun name ->
                    match Commands.byShortcut name with
                    | Some command when command.scope=CommandScope.TabbedWindow -> command.enabled foreground && not keepsKeys.Value
                    | Some command when command.scope=CommandScope.WhileEnabled -> command.enabled foreground
                    | _ -> true)
            if DebugLog.enabled && changed then
                DebugLog.writef "Shortcuts follow %A (%s), keeps keys %b" foreground (IO.Path.GetFileName path) keepsKeys.Value
            hotKeyManager.resume()

    member private this.pausesInFullScreen = unbox<bool>(Services.settings.getValue("pauseInFullScreen"))

    /// Looked at only while the setting is on, as Windows tells of it rather than on a timer: as
    /// the foreground changes, and as the foreground window changes size, for one that goes full
    /// screen in place, as a video does. Off, nothing is watched.
    member private this.watchFullScreen() =
        FullScreenPause.watching <- this.pausesInFullScreen
        if this.pausesInFullScreen then
            if fullScreenForeground.IsNone then
                fullScreenForeground <- Some(os.setSingleWinEvent WinEvent.EVENT_SYSTEM_FOREGROUND (fun _ ->
                    this.watchForegroundSize()
                    this.checkFullScreenSoon "foreground"))
            this.watchForegroundSize()
        else
            fullScreenForeground |> Option.iter(fun hook -> hook.Dispose())
            fullScreenForeground <- None
            fullScreenResize |> Option.iter(fun hook -> hook.Dispose())
            fullScreenResize <- None
            fullScreenResizePid <- 0
            fullScreenChecksLeft <- 0
            fullScreenFollowUp.Stop()
        this.checkFullScreenSoon "setting"

    /// Checks now and a few times over the next two seconds; a burst of events only renews them.
    member private this.checkFullScreenSoon (cause:string) =
        if fullScreenChecksLeft=0 then
            if DebugLog.enabled then
                let foreground = WinUserApi.GetForegroundWindow()
                DebugLog.writef "Full-screen check on %s: foreground %A covers its monitor %b, shell state %d"
                    cause foreground (FullScreenApps.CoversMonitor foreground) (FullScreenApps.State())
            this.checkFullScreen()
        fullScreenChecksLeft <- 8
        fullScreenFollowUp.Start()

    /// Size changes of the foreground window only: the hook is limited to its process, so other
    /// apps' moves are never sent here, and a burst, as while it is dragged, is looked at once.
    member private this.watchForegroundSize() =
        let foreground = WinUserApi.GetForegroundWindow()
        let mutable pid = 0
        WinUserApi.GetWindowThreadProcessId(foreground,&pid) |> ignore
        if pid<>fullScreenResizePid then
            fullScreenResize |> Option.iter(fun hook -> hook.Dispose())
            fullScreenResizePid <- pid
            fullScreenResize <-
                if pid=0 then None
                else Some(os.setWinEventHook(WinEvent.EVENT_OBJECT_LOCATIONCHANGE,WinEvent.EVENT_OBJECT_LOCATIONCHANGE,
                                             (fun _ _ hwnd _ _ _ _ -> if hwnd=WinUserApi.GetForegroundWindow() then this.checkFullScreenSoon "size"),
                                             pid,0))

    /// Pauses while a full-screen game, video or presentation is in front, as Windows holds back
    /// its own notifications then, unless the setting is off. The shell's word, or a window of
    /// another app in front that covers its whole monitor: the shell was seen not to say so.
    member private this.checkFullScreen() =
        if DebugLog.enabled then
            let state = if this.pausesInFullScreen then FullScreenApps.State() else 0
            if state<>fullScreenStateSeen then
                fullScreenStateSeen <- state
                DebugLog.writef "Shell notification state %d, foreground %A" state (WinUserApi.GetForegroundWindow())
        let foreground = WinUserApi.GetForegroundWindow()
        let mutable pid = 0
        WinUserApi.GetWindowThreadProcessId(foreground,&pid) |> ignore
        let covers = pid<>ownProcess && FullScreenApps.CoversMonitor foreground
        let fullScreen = this.pausesInFullScreen && (FullScreenApps.Running() || covers)
        // Begun only when two checks in a row agree, a quarter of a second apart: a window on its
        // way out of full screen passed through the monitor's size and paused for a moment.
        // Ended at once.
        let paused = fullScreen && (FullScreenPause.isPaused() || fullScreenBefore)
        fullScreenBefore <- fullScreen
        if paused<>FullScreenPause.isPaused() then
            if DebugLog.enabled then DebugLog.writef "Full-screen pause %s, foreground %A" (if paused then "begins" else "ends") (WinUserApi.GetForegroundWindow())
            FullScreenPause.set paused
            this.holdHotKeys()

    /// Not once Windows is signing out: the session was written then, with every app still
    /// open, and a save after it, as the apps close one by one, would leave their windows out.
    member private this.saveSession() =
        if this.sessionMode<>"Off" && sessionReady && not sessionEnding && not inShutdown.value && not this.desktop.isDragging then
            try sessions.saveSession() with error -> Diagnostics.Trace.TraceWarning("Session save failed: {0}",error.Message)

    /// After a sign-in, once the first scan is done: no window has a group token, so the
    /// session is what puts the groups, positions and splits back. A moment later, as apps
    /// started with Windows still open their windows. Saving waits for it.
    member private this.restoreSessionAtStart() =
        let mode = this.sessionMode
        let explicitLayout = startupRequest |> Option.exists CommandLine.replacesSession
        if DebugLog.enabled then
            DebugLog.writef "Started, pid %d; session restore: mode %s, group tokens seen %b, explicit layout %b"
                (Diagnostics.Process.GetCurrentProcess().Id) mode tokensSeen explicitLayout
        if mode="Off" || tokensSeen || explicitLayout then sessionReady <- true
        else
            let timer = new System.Windows.Forms.Timer(Interval=4000)
            timer.Tick.Add(fun _ ->
                timer.Stop()
                timer.Dispose()
                if not inShutdown.value then
                    match sessions.loadSession() with
                    | None ->
                        if DebugLog.enabled then DebugLog.write "Session restore: no session saved"
                        sessionReady <- true
                    | Some _ ->
                        // Said on screen first, so a user leaves the windows alone while they move.
                        let title = tr Strings.Notices.lastSession
                        Notice.hold title (tr Strings.Notices.restoring)
                        let go = new System.Windows.Forms.Timer(Interval=50)
                        go.Tick.Add(fun _ ->
                            go.Stop()
                            go.Dispose()
                            try
                                sessions.restoreSession((mode="Apps"),
                                    (fun apps -> Notice.hold title (tr (Strings.Notices.launching apps))),
                                    fun result ->
                                        sessionReady <- true
                                        sessionSoon.Request()
                                        if DebugLog.enabled then DebugLog.writef "Session restored: %d windows, %d not found, %d failed" result.restored result.pending.Length result.failed.Length
                                        try this.noticeRestored title result
                                        with error -> if DebugLog.enabled then DebugLog.writef "Session restore notice failed: %O" error
                                        Diagnostics.Trace.TraceInformation("Session restored: {0} windows, {1} not found, {2} failed",result.restored,result.pending.Length,result.failed.Length))
                            with error ->
                                if DebugLog.enabled then DebugLog.writef "Session restore failed: %O" error
                                sessionReady <- true
                                Notice.error title (tr (Strings.Notices.restoreFailed error.Message))
                                Diagnostics.Trace.TraceWarning("Session restore failed: {0}",error.Message))
                        go.Start())
            timer.Start()

    member private this.appKey(hwnd:IntPtr) =
        match appKeys.TryGetValue hwnd with
        | true,app -> app
        | _ ->
            let app = try os.windowFromHwnd(hwnd).pid.processPath with _ -> ""
            appKeys.[hwnd] <- app
            app

    member private this.rememberedMember(hwnd:IntPtr) =
        RememberedGroups.memberOf (this.appKey hwnd) (os.windowFromHwnd(hwnd).text)

    member private this.liveGroupWithToken(token:int) =
        this.desktop.groups.list |> List.tryPick(fun group ->
            match group with
            | :? GroupInfo as info when not info.isExited && not info.isRetiring && info.group.groupToken=token -> Some info
            | _ -> None)

    /// A window joins a group on another virtual desktop only if neither desktop is known.
    member private this.sameDesktop (group:GroupInfo) (hwnd:IntPtr) =
        match VirtualDesktop.groupingDesktopId hwnd with
        | None -> true
        | Some desktop ->
            (group :> IGroup).windows.isEmpty ||
            (group :> IGroup).windows.any(fun other ->
                match VirtualDesktop.groupingDesktopId other with
                | Some known -> known=desktop
                | None -> true)

    /// Titles found shared are no longer kept: the groups remembered by them leave them out.
    /// Titles found shared are no longer kept: the groups remembered by them leave them out. Saved
    /// by the caller, with the groups; true when there were new ones.
    member private this.learnShared(found:RememberedMember list) =
        let fresh = found |> List.distinct |> List.filter(fun m -> not (List.contains m sharedTitles))
        if not fresh.IsEmpty then
            sharedTitles <- List.truncate RememberedGroups.maxShared (fresh @ sharedTitles)
            remembered <- RememberedGroups.without (Set.ofList sharedTitles) remembered
        not fresh.IsEmpty

    /// Whether a window's program and title tell it apart: not when another window has them now,
    /// as each new Neovide shows its install folder, or a program's windows had them at once.
    /// Only the program's own windows' titles are read: every window's, for each new window.
    member private this.identifies (hwnd:IntPtr) (m:RememberedMember) =
        let others =
            this.desktop.groups.list |> List.exists(fun group ->
                group.windows.list |> List.exists(fun other ->
                    other<>hwnd && AppIdentity.key (this.appKey other)=m.app && this.rememberedMember other=Some m))
        // Kept now, saved with the groups' next record.
        if others && this.learnShared [m] then
            sharedUnsaved <- true
            rememberSoon.Request()
        not others && not (List.contains m sharedTitles)

    /// The group a window seen for the first time this run belongs back in: the one it was in
    /// before WindowTabs restarted, else the one a window with its program and title was last in.
    member this.savedPlacement(window:Window) =
        match this.restoredToken window.hwnd with
        | Some token -> Some token
        | None when groupedThisRun.Contains window.hwnd || remembered.IsEmpty -> None
        | None ->
            this.rememberedMember window.hwnd
            |> Option.filter(this.identifies window.hwnd)
            |> Option.bind(RememberedGroups.find remembered)
            |> Option.filter(fun token ->
                match this.liveGroupWithToken token with
                | Some group -> this.sameDesktop group window.hwnd
                | None -> true)

    member private this.restoredDestination(window:Window) =
        this.savedPlacement window |> Option.map(fun token ->
            let target =
                this.liveGroupWithToken token
                |> Option.filter(fun info -> not ((info :> IGroup).windows.contains((=)window.hwnd)))
                |> Option.map(fun info -> info :> IGroup)
            token,target)

    /// Records the groups made by hand that are in view, and drops windows now in other groups
    /// from them. Windows whose title may still change are left as they were.
    member this.rememberGroups() =
        // A group drops a window that closed on its own thread, with no word from the shell.
        for hwnd in List.ofSeq recordedAs.Keys do
            if not (WinUserApi.IsWindow hwnd) then this.noteClosed hwnd
        let renamed = ResizeArray<RememberedMember>()
        let recorded hwnd =
            let current = this.rememberedMember hwnd
            match recordedAs.TryGetValue hwnd,current with
            | (true,before),Some now when before<>now -> renamed.Add before
            | _ -> ()
            current |> Option.iter(fun now -> recordedAs.[hwnd] <- now)
            current
        let observed =
            this.desktop.groups.list |> List.choose(fun group ->
                match group with
                | :? GroupInfo as info when not info.isExited && not info.isRetiring ->
                    let members = group.windows.list |> List.choose(fun hwnd ->
                        if not (WinUserApi.IsWindow hwnd) then None else
                        let eligible = not (settling.ContainsKey hwnd || info.isTemporaryTab hwnd)
                        (if eligible then recorded hwnd else this.rememberedMember hwnd)
                        |> Option.map(fun m -> hwnd,m,eligible))
                    Some(info,members)
                | _ -> None)
        let seen = observed |> List.map(fun (info,members) ->
            info,members |> List.choose(fun (_,m,eligible) -> if eligible then Some m else None))
        let byTitle =
            observed |> List.collect snd |> List.distinctBy (fun (hwnd,_,_) -> hwnd)
            |> List.groupBy (fun (_,m,_) -> m) |> Map.ofList
        let duplicates = byTitle |> Map.toList |> List.choose(function m,_::_::_ -> Some m | _ -> None)
        let learned = this.learnShared duplicates || sharedUnsaved
        let now = DateTime.UtcNow
        let mutable pending = Map.empty
        let stable = initialDiscoveryComplete && awaitingDesktop.Count=0 && not this.desktop.isDragging && not sessionEnding && not inShutdown.value
        let previous = sharedTitles
        let mutable owners = Map.empty
        for info,members in observed do
            if this.isHandMade info then
                for hwnd,m,eligible in members do
                    let owner = hwnd,info.group.groupToken
                    if eligible && (not (List.contains m sharedTitles) || titleOwners.TryFind m=Some owner) then
                        owners <- Map.add m owner owners
        titleOwners <- owners
        sharedTitles <- sharedTitles |> List.filter(fun m ->
            match byTitle.TryFind m,titleOwners.TryFind m with
            | Some [hwnd,_,true],Some(original,_) when stable && hwnd=original ->
                match uniqueSince.TryFind m with
                | Some since when now-since>=TimeSpan.FromMilliseconds(500.0) -> false
                | since ->
                    pending <- Map.add m (defaultArg since now) pending
                    true
            | _ -> true)
        uniqueSince <- pending
        if not pending.IsEmpty then rememberSoon.Request()
        let learned = learned || previous<>sharedTitles
        sharedUnsaved <- false
        if learned then settingsManager.sharedTitles <- sharedTitles
        let inView =
            seen |> List.choose(fun (info,members) ->
                let members = members |> List.filter(fun m -> not (List.contains m sharedTitles))
                if members.IsEmpty then None else Some(info,members))
        // Once the windows open at start are in their groups.
        let trimmed = initialDiscoveryComplete && not trailed.IsEmpty
        if trimmed then
            remembered <- RememberedGroups.dropClosed trailed (inView |> List.collect snd |> Set.ofList) remembered
            trailed <- Set.empty
        let live,elsewhere = inView |> List.partition(fst >> this.isHandMade)
        let running =
            live |> List.map(fun (info,_) ->
                info.group.groupToken,
                (info :> IGroup).windows.list |> List.filter(info.isTemporaryTab >> not) |> List.map this.appKey |> List.filter(String.IsNullOrEmpty >> not))
        // A title a window still open has left is not one to come back by: each page a browser
        // showed was kept, and a new tab of it went into the group.
        let next =
            RememberedGroups.update DateTime.UtcNow
                (live |> List.map(fun (info,members) -> info.group.groupToken,members))
                ((elsewhere |> List.collect snd) @ List.ofSeq renamed) remembered
            |> RememberedGroups.withPaths running
            |> RememberedGroups.withColors (live |> List.choose(fun (info,_) -> info.groupColor |> Option.map(fun color -> info.group.groupToken,color)))
        let shape (groups:RememberedGroup list) = groups |> List.map(fun group -> group.id,group.members,group.paths,group.color)
        let changed = trimmed || learned || shape next <> shape remembered
        remembered <- next
        if changed then
            settingsManager.rememberedGroups <- next
            this.pruneGroupIcons()
        // A closed window stays in its group's record, to come back to it; the record is the
        // same, but App rules shows which windows are open, so it is told.
        // Every window of each group made by hand, kept or not: App rules shows them all, so one
        // that joins with a title that cannot be kept, as Explorer's Home, is news to it as well.
        let openNow =
            this.desktop.groups.list |> List.choose(fun group ->
                match group with
                // A window gone is no longer open, though its group drops it only on its next scan.
                | :? GroupInfo as info when not info.isExited && not info.isRetiring && this.isHandMade info ->
                    let shown = group.windows.list |> List.filter WinUserApi.IsWindow |> List.map(fun hwnd ->
                        let title = os.windowFromHwnd(hwnd).text
                        let shared = RememberedGroups.memberOf (this.appKey hwnd) title |> Option.exists(fun m -> List.contains m duplicates)
                        hwnd,title,shared)
                    Some(info.group.groupToken,shown)
                | _ -> None)
            |> List.sort
        if openNow<>shownOpen then
            shownOpen <- openNow
            if not changed then settingsManager.announce "rememberedGroups"

    /// A grouped window is gone: one a remembered group holds waits to leave it, unless Windows is
    /// signing out or restarting, which closes the apps without anyone closing them.
    member private this.noteClosed(hwnd:IntPtr) =
        match recordedAs.TryGetValue hwnd with
        | true,m when not sessionEnding && not inShutdown.value && (RememberedGroups.find remembered m).IsSome ->
            // App rules needs the closed state before the grace period expires, even if no group event follows.
            rememberSoon.Request()
            closedByHand.Add((m,DateTime.UtcNow))
            forgetSoon.Request()
        | _ -> ()
        titleOwners <- titleOwners |> Map.filter(fun _ (owner,_) -> owner<>hwnd)
        if not sharedTitles.IsEmpty && not inShutdown.value then rememberSoon.Request()
        recordedAs.Remove hwnd |> ignore

    member private this.forgetClosed() =
        if sessionEnding || inShutdown.value then closedByHand.Clear()
        else
            let due,waiting = RememberedGroups.dueClosed DateTime.UtcNow (List.ofSeq closedByHand)
            closedByHand.Clear()
            closedByHand.AddRange waiting
            if not waiting.IsEmpty then forgetSoon.Request()
            let next = RememberedGroups.without (due |> List.map fst |> Set.ofList) remembered
            if next<>remembered then
                remembered <- next
                settingsManager.rememberedGroups <- next
                this.pruneGroupIcons()

    /// Forgets the taskbar pictures of groups made by hand that are gone for good.
    member private this.pruneGroupIcons() =
        let icons = settingsManager.groupIcons
        let tokens =
            (remembered |> List.map(fun group -> group.id))
            @ (this.desktop.groups.list |> List.choose(function :? GroupInfo as info -> Some info.group.groupToken | _ -> None))
            |> Set.ofList
        let kept = RememberedGroups.keptIcons tokens icons
        if kept.Count<>icons.Count then settingsManager.groupIcons <- kept

    /// A window whose title has settled into a remembered one moves to that group, unless it
    /// was moved meanwhile.
    member private this.recheckSettling() =
        let now = DateTime.UtcNow
        for KeyValue(hwnd,(since,placed)) in List.ofSeq settling do
            let current =
                this.desktop.groups.list |> List.tryPick(fun group ->
                    match group with
                    | :? GroupInfo as info when group.windows.contains((=)hwnd) -> Some info
                    | _ -> None)
            let moved = current |> Option.forall(fun info -> not(obj.ReferenceEquals(info,placed)))
            if not(WinUserApi.IsWindow hwnd) || now-since > TimeSpan.FromSeconds(10.0) || moved || not (this.mayRegroup placed) ||
               launches.Owns(os.windowFromHwnd hwnd,placed) then
                settling.Remove hwnd |> ignore
            elif not this.desktop.isDragging then
                match this.rememberedMember hwnd |> Option.filter(this.identifies hwnd) |> Option.bind(RememberedGroups.find remembered) with
                | Some token when token<>placed.group.groupToken ->
                    settling.Remove hwnd |> ignore
                    match this.liveGroupWithToken token |> Option.filter(fun target -> this.sameDesktop target hwnd) with
                    | Some target -> target.addAfterDetaching(placed,hwnd)
                    | None when (placed :> IGroup).windows.count=1 ->
                        placed.group.groupToken <- token
                        WindowGroupToken.save hwnd token
                    | None ->
                        let target = Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar").cast<bool>()) :?> GroupInfo
                        target.group.groupToken <- token
                        target.addAfterDetaching(placed,hwnd)
                | _ -> ()

    member private this.settleTick() =
        this.recheckSettling()
        if settling.Count=0 then
            settleTimer.Stop()
            // Windows that settled were left out of the record until now.
            rememberSoon.Request()

    /// Only groups made by hand, or restored from memory, are recorded; others change all the
    /// time (browser titles) and need no record.
    member private this.onGroupChanged(group:IGroup) =
        // Only membership: a group changes at every title too, and the session was written to
        // disk every few seconds while a browser's title ran. The timer picks up the rest.
        let members = group.windows.list
        match sessionMembers.TryGetValue group.hwnd with
        | true,known when known=members -> ()
        | _ ->
            sessionMembers.[group.hwnd] <- members
            sessionSoon.Request()
        match group with
        | :? GroupInfo as info when this.isHandMade info || not titleOwners.IsEmpty && not sharedTitles.IsEmpty ->
            rememberSoon.Request()
        | _ -> ()

    /// The group a window goes to by the rules across apps. Its command line is read only for a
    /// rule that asks for it.
    member private this.groupingRule(window:Window) =
        AppGroupingRules.resolve settingsManager.settings.appGroupingRules
            { path=window.pid.processPath; title=window.text; tabTitle=(windowNameOverride.tryFind(window.hwnd).bind(id) |> Option.defaultValue (WindowTitle.tabName window.text)); className=window.className; commandLine=(fun () -> window.pid.commandLine) }

    member this.tryGroupingRule(window:Window) =
        match this.groupingRule window with
        | NoGroupingRule -> None
        | GroupingTarget target ->
            let groups = this.desktop.groups.list |> List.choose(fun group ->
                match group with
                | :? GroupInfo as info when this.mayRegroup info &&
                                           not info.awaitsGroupingDesktop && not ((info :> IGroup).windows.contains((=)window.hwnd)) -> Some info
                | _ -> None)
            let found = AppGroupingRules.pick (fun (group:GroupInfo) -> (group :> IGroup).windows.list)
                            (fun group -> group.ruleGroupId) VirtualDesktop.groupingDesktopId groups target window.hwnd
            Some(target,found |> Option.map(fun group -> group :> IGroup))

    member this.updateAppWindows() = RuntimeMetrics.measure(fun () ->
        if this.desktop.isDragging then refreshQueue.RequestAll()
        else
            if inShutdown.value.not then
                let windows = StartupTrace.measure "scan.enumerate" (fun () -> os.windowsInZorder)
                windows.iter <| fun window ->
                    StartupTrace.measure "scan.subscribe" (fun () -> this.ensureWindowIsSubscribed(window))
                    if this.isTabMonitoringSuspended.not then
                        StartupTrace.measure "scan.group" (fun () ->
                            if this.isTabbableWindow window then this.groupTabbableWindow window)
            this.destroyEmptyGroups()
            this.removeUntabableWindows()
            this.forgetClosedWindows()

        this.exitIfNeeded() )

    member this.updateChangedWindows(handles:IntPtr array) = RuntimeMetrics.measure(fun () ->
        if this.desktop.isDragging then
            for hwnd in handles do refreshQueue.RequestWindow hwnd
        elif not inShutdown.value then
            for hwnd in handles do
                let window = os.windowFromHwnd(hwnd)
                let exists = window.isWindow
                if exists then this.ensureWindowIsSubscribed(window)
                if exists && this.isTabbableWindow(window) then
                    if not this.isTabMonitoringSuspended then this.groupTabbableWindow window
                else
                    this.desktop.groups.iter(fun group ->
                        if group.windows.contains((=)hwnd) && (not exists || not (this.keepExcludedOrFullScreen group window)) then
                            group.removeWindow(hwnd))
                    if not exists then this.forgetWindow hwnd
            this.destroyEmptyGroups()
        this.exitIfNeeded() )

    member this.ensureWindowIsSubscribed(window:Window) =
        let hwnd = window.hwnd
        // Watched for its moves while full screen, a window back to normal is watched as any other:
        // its moves no longer matter, and each asked for a look.
        if subscribedFullScreen.Contains hwnd && this.isAppWindowStyle(window) then
            isSubscribed.Remove(hwnd)
            subscribedFullScreen.Remove hwnd |> ignore
        let appStyle = isSubscribed.Contains(hwnd).not && window.pid.isCurrentProcess.not && this.isAppWindowStyle(window)
        // A full-screen window, as Remote Desktop's, has no caption buttons until it leaves full
        // screen, which only resizes it: its moves are watched too, or it waited for a full scan.
        let fullScreen =
            not appStyle && isSubscribed.Contains(hwnd).not && window.pid.isCurrentProcess.not && window.isVisible &&
            FullScreenWindow.covers window.bounds (Screen.FromHandle(hwnd).Bounds) window.isMaximized
        if fullScreen then subscribedFullScreen.Add hwnd |> ignore
        if appStyle || fullScreen then
            if initialDiscoveryComplete && not (groupedThisRun.Contains hwnd) then
                let path = window.pid.processPath
                if ((this :> IProgram).autoGroupingForApp path).effective ||
                   (settingsManager.settings.appGroupingRules |> List.exists(fun rule -> rule.enabled && AppIdentity.same rule.processPath path)) then
                    newAutoWindows.Add hwnd |> ignore
            let events = DiscoveryEvents.forWindow fullScreen
            let hooks = window.setWinEventHooks events (fun evt -> this.receive(WinEvent(hwnd,evt)))
            isSubscribed.Add(hwnd,hooks)
            if WinUserApi.GetForegroundWindow()=hwnd then lastActivated.[hwnd] <- Stopwatch.GetTimestamp()

    member private this.groupTabbableWindow(window:Window) =
        if not (WorkspaceUngrouped.contains window.hwnd) then
            match this.desktop.groups.tryFind(fun group -> group.windows.contains((=)window.hwnd)) with
            | None when browserDrags.Contains window.hwnd ||
                        (initialDiscoveryComplete && not (groupedThisRun.Contains window.hwnd) && BrowserTabDrag.matches window) ->
                browserDrags.Add window.hwnd |> ignore
                if Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_LBUTTON) then desktopRetry.Request()
                else
                    browserDrags.Remove window.hwnd |> ignore
                    isDroppedAndAwaitingGrouping.map(fun s -> s.add window.hwnd)
                    this.addWindowToGroup(window)
            | None -> if not (this.awaitsDesktop window) then this.addWindowToGroup(window)
            | Some group ->
                let info = group :?> GroupInfo
                if info.awaitsGroupingDesktop then
                    if group.windows.count<>1 || not (this.mayRegroup info) then info.awaitsGroupingDesktop <- false
                    elif (VirtualDesktop.groupingDesktopId window.hwnd).IsSome then
                        info.awaitsGroupingDesktop <- false
                        let source,destination = this.findGroupForWindow window
                        destination |> Option.iter(fun target ->
                            let afterApp = this.prepareJoin(window,source,target)
                            (target :?> GroupInfo).addAfterDetaching(info,window.hwnd,?afterApp=afterApp))
                    if not info.awaitsGroupingDesktop then newAutoWindows.Remove window.hwnd |> ignore
                else checkNewMembership()

    /// What keeps the group of a window recognisable for its taskbar picture: a named group's id,
    /// a group made by hand's token, else the one app of an automatic group, so each of that
    /// app's groups shows it.
    member private this.groupIconKey(hwnd:IntPtr) =
        this.desktop.groups.list |> List.tryPick(function
            | :? GroupInfo as info when (info :> IGroup).windows.contains((=)hwnd) ->
                let apps = (info :> IGroup).windows.list |> List.map(fun window -> AppIdentity.key (this.appKey window)) |> List.distinct
                match info.ruleGroupId,apps with
                | Some id,_ -> Some("rule:"+id)
                | None,_ when this.isHandMade info -> Some(sprintf "hand:%d" info.group.groupToken)
                | None,[app] when app<>"" -> Some("app:"+app)
                | None,_ -> Some(sprintf "hand:%d" info.group.groupToken)
            | _ -> None)

    /// Made by hand, or restored from groups made by hand: never merged or taken apart unasked.
    member private this.isHandMade(info:GroupInfo) =
        info.group.isManual || rememberedToken info.group.groupToken

    member private this.mayRegroup(info:GroupInfo) =
        not info.isMovingDesktop && GroupingPolicy.mayRegroup (this.isHandMade info) info.isExited info.isRetiring

    /// Auto-grouping keeps one group of an app on each virtual desktop. Windows that move between
    /// desktops (closing a desktop moves its windows to the next one) can leave two such groups on
    /// one desktop; the smaller joins the larger. Checked a moment after windows change, one
    /// merge at a time.
    member private this.mergeAutoGroups refresh =
        let appOf (group:GroupInfo) =
            let windows = (group :> IGroup).windows.list
            match group.ruleGroupId with
            | Some target when windows |> List.forall(fun hwnd -> this.groupingRule(os.windowFromHwnd hwnd)=GroupingTarget target) -> Some("rule:"+target)
            | Some _ -> None
            | None ->
                match windows |> List.map(fun hwnd -> AppIdentity.key (this.appKey hwnd)) |> List.distinct with
                | [app] when app<>"" && ((this :> IProgram).autoGroupingForApp(this.appKey windows.Head)).effective -> Some("app:"+app)
                | _ -> None
        let auto =
            this.desktop.groups.list |> List.choose(function
                | :? GroupInfo as group when
                    this.mayRegroup group && (group :> IGroup).windows.count>0 ->
                    appOf group |> Option.map(fun key -> key,group)
                | _ -> None)
            |> List.groupBy fst
            |> List.collect(fun (_,groups) -> if groups.Length>1 then groups |> List.map snd else [])
        mergePending.Clear()
        if this.desktop.isDragging then
            mergeAfterDrag <- true
        elif not auto.IsEmpty && not inShutdown.value then
            // A group is where its front tab is, as Windows reports it now: a desktop remembered or
            // guessed from the one in view merged groups from different desktops.
            let zorders = os.windowZorders
            let desktopOf (group:GroupInfo) =
                let hwnd = (group :> IGroup).windows.list |> List.minBy(fun hwnd -> zorders.tryFind(hwnd).def(Int32.MaxValue))
                if refresh then
                    mergeDesktops.TryGet hwnd |> ignore
                    if mergeDesktops.IsPending hwnd then mergePending.Add hwnd |> ignore
                mergeDesktops.Confirmed hwnd
            let desktops = auto |> List.map(fun group -> group,desktopOf group) |> dict
            let size (group:GroupInfo) = (group :> IGroup).windows.count
            let pair = auto |> List.tryPick(fun group ->
                AutoGroup.mergePair size appOf (fun other -> desktops.[other]) group (auto |> List.filter(fun other -> not (obj.ReferenceEquals(other,group)))))
            match pair with
            | Some(keep,leave) ->
                mergePending.Clear()
                keep.awaitsGroupingDesktop <- false
                leave.awaitsGroupingDesktop <- false
                for hwnd in (leave :> IGroup).windows.list do keep.addAfterDetaching(leave,hwnd)
                mergeSoon.Request()
            | None when DateTime.UtcNow < mergeRetryUntil && desktops.Values |> Seq.exists Option.isNone ->
                // Explorer can return unknown repeatedly without another window event.
                if mergePending.Count=0 then mergeSoon.Request()
            | None -> ()

    /// Auto-grouping waits, up to a second, for a new window to be placed on a virtual desktop,
    /// or it would match groups on every desktop.
    member this.awaitsDesktop(window:Window) =
        let hwnd = window.hwnd
        let waiting =
            (this.savedPlacement window).IsNone &&
            (((this :> IProgram).autoGroupingForApp(window.pid.processPath)).effective ||
             this.groupingRule window <> NoGroupingRule) &&
            not (VirtualDesktop.isPlacedForGrouping hwnd) &&
            (match awaitingDesktop.TryGetValue hwnd with
             | true, first -> DateTime.UtcNow - first < TimeSpan.FromSeconds(1.0)
             | _ ->
                awaitingDesktop.[hwnd] <- DateTime.UtcNow
                true)
        if waiting then desktopRetry.Request()
        else awaitingDesktop.Remove hwnd |> ignore
        waiting

    member this.destroyEmptyGroups() =
        this.desktop.groups.iter <| fun gi ->
        if gi.windows.isEmpty then
            gi.destroy()

    /// A grouped window gone full screen, as a remote desktop or a video player does, drops its
    /// frame and caption buttons and no longer looks like an app window. It stays in its group
    /// while it covers its monitor; taken out, its tabs were gone for good.
    member private this.keepExcludedOrFullScreen (group:IGroup) (window:Window) =
        let info = group :?> GroupInfo
        let temporary = info.isTemporaryTab window.hwnd
        (info.isMovingDesktop && window.isWindow) ||
        (temporary && this.isAppWindow window) ||
        (window.isWindow && window.isVisible &&
         (temporary || Services.filter.getIsTabbingEnabledForProcess(window.pid.processPath)) &&
         FullScreenWindow.covers window.bounds (Screen.FromHandle(window.hwnd).Bounds) window.isMaximized &&
         // Gone to another desktop, it leaves its group as any other window does.
         (TaskbarProxies.ownsWindow window.hwnd || not (WindowCloaking.IsHiddenOnCurrentDesktop window.hwnd)))

    member this.removeUntabableWindows() =
        this.desktop.groups.iter <| fun gi ->
            gi.windows.iter <| fun hwnd ->
                let window = os.windowFromHwnd hwnd
                if this.isTabbableWindow window then
                    (gi :?> GroupInfo).clearTemporaryTab hwnd
                elif not (this.keepExcludedOrFullScreen gi window) then gi.removeWindow hwnd

    member _.launchGroup(paths:string list) = launches.LaunchGroup paths

    /// What a command line asks for, done here; what the console is told, or why not.
    member this.execute(request:CommandLineRequest) : Result<string,string> =
        match request with
        | RunCommand(id,choice) ->
            match Commands.find id with
            | None -> Result.Error (tr (Strings.CommandLine.unknownCommand id))
            | Some command ->
                let hwnd = WinUserApi.GetForegroundWindow()
                if not (command.enabled hwnd) then Result.Error (tr (Strings.CommandLine.unavailable (tr command.text.caption))) else
                let run() =
                    if id="alt-tab-scope" && choice.IsSome then Choose(Commands.altTabChoices true (tags :> IWindowTags))
                    else command.run hwnd
                match run() with
                | Done | Stay | Again _ -> Result.Ok ""
                // The value on the command line, as typed in the palette.
                | Ask question ->
                    match choice with
                    | None -> this.showQuestion(tr command.text.caption,question); Result.Ok ""
                    | Some value ->
                        match question.accept value with
                        | None -> Result.Ok ""
                        | Some reason -> Result.Error reason
                | Choose options ->
                    match choice with
                    | None -> this.showChoices(tr command.text.caption,options); Result.Ok ""
                    | Some wanted ->
                        // A hash identifies a tag even if it shares the localized
                        // "All windows" label. The reset row has no tag color.
                        let matches (option:CommandChoice) =
                            let isTag =
                                match option.shortcutKey with
                                | Some key -> key.StartsWith("tag:",StringComparison.Ordinal)
                                | None -> id="alt-tab-scope" && option.swatch.IsSome
                            if isTag then
                                String.Equals(option.label,wanted.TrimStart('#'),StringComparison.OrdinalIgnoreCase)
                            else String.Equals(option.label,wanted,StringComparison.CurrentCultureIgnoreCase)
                        match options |> List.tryFind matches with
                        | Some option ->
                            match option.run() with
                            | Done | Stay | Again _ -> Result.Ok ""
                            | Ask question -> this.showQuestion(option.label,question); Result.Ok ""
                            | Choose nested -> this.showChoices(option.label,nested); Result.Ok ""
                        | None -> Result.Error (tr (Strings.CommandLine.noSuchChoice wanted (options |> List.map(fun option -> option.label))))
        | RestoreWorkspace name ->
            if this.workspaceSummaries() |> List.exists(fun (saved,_) -> saved=name) then this.restoreWorkspaceNamed name; Result.Ok ""
            else Result.Error (tr (Strings.CommandLine.noSuchWorkspace name))
        | StartGroup paths -> this.launchGroup paths; Result.Ok ""
        | ListCommands -> Result.Ok (CommandLine.listing())
        | ListWorkspaces -> this.workspaceSummaries() |> List.map fst |> String.concat Environment.NewLine |> Result.Ok
        | Invalid given -> Result.Error (CommandLine.invalid given)
        | Start | Restart | Help -> Result.Ok (CommandLine.usage())

    /// Done once the first scan is over, as the windows are in their groups by then.
    member this.queueRequest(request:CommandLineRequest) = startupRequest <- Some request

    member private this.findGroupForWindow(window:Window) : GroupingPolicy.Source * IGroup option =
        GroupingPolicy.choose (isDroppedAndAwaitingGrouping.value.contains window.hwnd)
            (fun () -> launches.TryGroup window)
            (fun () -> launches.DeferFolder window)
            (fun () -> this.restoredDestination window)
            (fun () -> this.tryGroupingRule window)
            (fun () -> this.tryAutoGroup window)

    member this.addWindowToGroup(window:Window) =
        let source,target = this.findGroupForWindow window
        if source<>GroupingPolicy.PendingFolder then this.placeWindow(window,source,target)

    member private this.placeWindow(window:Window,source,target:IGroup option) =
        let hwnd = window.hwnd
        let isDropped = source=GroupingPolicy.Dropped
        let group =
            match target with
            | Some existing -> existing
            | None ->
                let taskbarChoice =
                    match source with
                    | GroupingPolicy.Restored _ -> GroupRestartState.taskbar hwnd
                    | _ -> None
                let combined = taskbarChoice |> Option.defaultWith(fun () -> Services.settings.getValue("combineIconsInTaskbar").cast<bool>())
                let info = Services.desktop.createGroup(combined) :?> GroupInfo
                info.isTaskbarChosen <- taskbarChoice.IsSome
                match source with
                | GroupingPolicy.Dropped -> info.group.isManual <- true
                | GroupingPolicy.Restored token ->
                    info.group.restoringAfterRestart <- true
                    info.group.groupToken <- token
                    let manual = WindowGroupToken.madeByHand hwnd
                    if rememberedToken token then info.group.isManual <- true
                    else
                        match this.groupingRule window with
                        | GroupingTarget id when not manual || restartCounts.Value.TryFind token=Some 1 ->
                            info.ruleGroupId <- Some id
                        | _ -> info.group.isManual <- manual
                | GroupingPolicy.Rule id ->
                    info.ruleGroupId <- Some id
                    info.awaitsGroupingDesktop <- (VirtualDesktop.groupingDesktopId hwnd).IsNone
                | GroupingPolicy.Automatic ->
                    info.awaitsGroupingDesktop <- (VirtualDesktop.groupingDesktopId hwnd).IsNone
                | _ -> ()
                info :> IGroup
        let afterApp = target |> Option.bind(fun existing -> this.prepareJoin(window,source,existing))
        groupedThisRun.Add hwnd |> ignore
        if not (group :?> GroupInfo).awaitsGroupingDesktop then newAutoWindows.Remove hwnd |> ignore
        //need to add this now so we don't end up creating another group for it while waiting for the WgnWindowAdded notification
        if droppedTabs.Remove hwnd && isDropped then
            let info = group :?> GroupInfo
            let frame = window.visibleBounds
            info.invokeGroup(fun () -> info.group.ts.anchorDrop frame)
        isDroppedAndAwaitingGrouping.map(fun s -> s.remove hwnd)
        let withDelay = not isDropped && target.IsNone && delayTabExeNames.contains(window.pid.exeName)
        (group :?> GroupInfo).addWindow(hwnd,withDelay,?afterApp=afterApp)
        if source=GroupingPolicy.Automatic || (group :?> GroupInfo).ruleGroupId.IsSome then checkNewMembership()
        let canSettle =
            match source with
            | GroupingPolicy.Independent | GroupingPolicy.Rule _ | GroupingPolicy.Automatic -> this.mayRegroup (group :?> GroupInfo)
            | _ -> false
        if canSettle &&
           RememberedGroups.hasApp remembered (AppIdentity.key (this.appKey hwnd)) then
            settling.[hwnd] <- (DateTime.UtcNow,group :?> GroupInfo)
            if initialDiscoveryComplete then settleTimer.Start()

    member this.receive message =
        match message with
        | WinEvent(hwnd,WinEvent.EVENT_SYSTEM_FOREGROUND) ->
            tags.Foreground hwnd
            taskSwitchCell.value.iter(fun (switcher:TaskSwitcher) -> switcher.foregroundChanged hwnd)
            if isSubscribed.Contains hwnd then lastActivated.[hwnd] <- Stopwatch.GetTimestamp()
            this.holdHotKeys()
        | WinEvent(hwnd, evt) ->
            if evt<>WinEvent.EVENT_OBJECT_LOCATIONCHANGE then tags.DesktopChanged()
            refreshQueue.RequestWindow(hwnd)
        | ShellEvent(hwnd, evt) ->
            match evt with
            // Capture the drag before the queued scan: the mouse may already be up by then.
            | ShellEvent.HSHELL_WINDOWCREATED when initialDiscoveryComplete && not (groupedThisRun.Contains hwnd) &&
                                                  Win32Helper.IsKeyPressed(VirtualKeyCodes.VK_LBUTTON) ->
                let window = os.windowFromHwnd hwnd
                let info = window.uiThreadInfo
                if DiscoveryEvents.isBrowserTearOff window.className hwnd info.hwndCapture info.hwndMoveSize then
                    browserDrags.Add hwnd |> ignore
            // The shell also says so when a window only loses its taskbar button, as one does when a
            // group with combined icons takes it; forgetting that window let ungrouped windows be
            // put back together by their saved group.
            | ShellEvent.HSHELL_WINDOWDESTROYED when not (WinUserApi.IsWindow hwnd) -> this.forgetWindow hwnd
            | _ ->()
            refreshQueue.RequestWindow(hwnd)

    /// What was kept about a window that is gone. The shell says a window closed only while it has
    /// a taskbar button of its own, which a window in a group with combined icons no longer has:
    /// its event hooks, three to a window, were kept for as long as WindowTabs ran.
    member private this.forgetWindow(hwnd:IntPtr) =
        isSubscribed.Remove(hwnd)
        lastActivated.Remove hwnd |> ignore
        subscribedFullScreen.Remove hwnd |> ignore
        browserDrags.Remove hwnd |> ignore
        groupedThisRun.Remove hwnd |> ignore
        newAutoWindows.Remove hwnd |> ignore
        appKeys.Remove hwnd |> ignore
        settling.Remove hwnd |> ignore
        this.noteClosed hwnd
        droppedTabs.Remove hwnd |> ignore
        isDroppedAndAwaitingGrouping.map(fun s -> s.remove hwnd)
        windowNameOverride <- windowNameOverride.remove hwnd
        windowColors.remove hwnd
        tags.Closed hwnd
        iconLayouts <- iconLayouts.Remove hwnd
        windowIcons <- windowIcons.Remove hwnd
        ImgHelper.forgetWindowIcon hwnd
        MagicPreviewCache.forget hwnd
        OffScreenHiding.forget hwnd
        Commands.forgetChoiceHistory hwnd
        VirtualDesktop.forget hwnd
        mergeDesktops.Forget hwnd
        if mergePending.Remove hwnd then mergeSoon.Request()
        awaitingDesktop.Remove hwnd |> ignore

    /// A full scan lets go of windows that closed with no word from the shell or an event since.
    member private this.forgetClosedWindows() =
        let known = List.ofSeq browserDrags @ isSubscribed.Keys @ List.ofSeq appKeys.Keys @ List.ofSeq settling.Keys @ List.ofSeq awaitingDesktop.Keys
        for hwnd in List.distinct known do
            if not (WinUserApi.IsWindow hwnd) then this.forgetWindow hwnd

    /// How many windows have their events watched, one set of hooks each.
    member this.watchedWindowCount = isSubscribed.Count

    member this.exitIfNeeded() =
        if inShutdown.value then
            if this.desktop.isEmpty then Application.ExitThread()

    member this.saveSettingsAndUpdateAppWindows(f) =
        settingsManager.update f
        this.updateAppWindows()

    member this.updateTaskSwitcher(value) =
        let replaceAltTab = value.cast<bool>()
        let tagService = tags :> IWindowTags
        if replaceAltTab || not tagService.AltTabScope.IsEmpty then
            if taskSwitchCell.value.IsNone then
                let tsDesktop = {
                    new ITaskSwitchDesktop with
                        member x.groups = this.desktop.groups.map <| fun(gi) ->
                            { new ITaskSwitchGroup with
                                member y.hwnd = gi.hwnd
                                member y.windows = Set2(gi.windows)
                                member y.orderedWindows = gi.windows
                            }
                        member x.activate hwnd = this.activateWindow hwnd
                }
                let search (original,windows:List2<TaskWindowItem>) =
                    let fronts = windows.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd) |> Set.ofList
                    let groups = this.desktop.groups.list |> List.map(fun group -> group.windows.list)
                    let eligible = groups |> List.filter(List.exists fronts.Contains) |> List.concat |> Set.ofList |> Set.union fronts
                    let name hwnd = windowNameOverride.tryFind(hwnd).bind(id)
                    let entries = TabSearch.tabs name original groups |> List.filter(fun entry -> eligible.Contains entry.hwnd && entry.desktop="")
                    if settingsManager.settings.switcherStyle="Wheel" then
                        entries |> List.map(fun entry -> TabSearch.wheelEntry (name entry.hwnd) entry) |> TabSearch.switcherResults
                    else TabSearch.switcherResults entries
                let tagCandidates() = FocusDesktop.tagWindows() |> Set.ofList
                let controller = new TaskSwitcher(settingsManager, tsDesktop,search=search,highlight=TabSearch.highlights,
                                                  popupOrigin=popupOrigin,tags=tagService,tagCandidates=tagCandidates)
                controller.Dismissed.Add(fun () ->
                    if not settingsManager.settings.replaceAltTab && tagService.AltTabScope.IsEmpty &&
                       taskSwitchCell.value=Some controller then
                        taskSwitchCell.set None
                        controller.Retire())
                taskSwitchCell.set(Some controller)
        else
            let previous = taskSwitchCell.value
            taskSwitchCell.set(None)
            previous.iter(fun controller -> controller.Retire())
        


    member this.foregroundGroup = this.desktop.foregroundGroup

    /// Release the saved identity too, or the next scan restores the manual flag by token.
    member this.applyGroupEdits(plan:DesktopPlan, finished) =
        let released =
            plan.releaseManual |> Map.toList |> List.choose(fun (strip,token) ->
                match this.liveGroupWithToken token with
                | Some info when info.hwnd=strip ->
                    info.group.isManual <- false
                    Some token
                | _ -> None) |> set
        if not released.IsEmpty then
            remembered <- remembered |> List.filter(fun group -> not (released.Contains group.id))
            settingsManager.rememberedGroups <- remembered
            this.pruneGroupIcons()
        let temporary =
            plan.groups |> List.collect(fun step -> step.joining)
            |> List.filter(fun hwnd -> Services.filter.isAppWindow hwnd && not (Services.filter.isTabbableWindow hwnd))
            |> Set.ofList
        GroupEditorApply.runWithTemporaryTabs temporary plan finished

    member this.saveEditorDraft(edits:GroupEditorSave,launcher:WindowLaunchTracker,?desktopMoves:Set<IntPtr>) =
        let title = tr Strings.GroupEditor.title
        let transferred = defaultArg desktopMoves Set.empty
        let rename (hwnd,name) =
            if WinUserApi.IsWindow hwnd then
                (this :> IProgram).setWindowNameOverride(hwnd,name)
                this.groupInfoOf hwnd |> Option.iter(fun (info:GroupInfo) ->
                    info.invokeGroup(fun () -> info.group.refreshTabName hwnd))

        // Capture the recipe before Save can close its source window.
        let requests = edits.Launches |> List.map(fun (id,source) ->
            let item =
                try
                    if not(WinUserApi.IsWindow source) then None else
                    Some(GroupTemplates.capture (os.windowFromHwnd(source).pid.processPath) source)
                with _ -> None
            id,item)
        let plan,changes = edits.Resolve Map.empty
        changes |> List.iter rename

        // Start independently, but settle one attachment before looking up the next destination.
        let arrivals = Queue<IntPtr * IntPtr>()
        let mutable attaching = false
        let mutable opened = Map.empty
        let rec drain() =
            if not attaching && arrivals.Count>0 then
                let id,hwnd = arrivals.Dequeue()
                let next = Map.add id hwnd opened
                let finish attached =
                    if attached then opened <- next
                    else Notice.error title (tr Strings.GroupTemplates.attachFailed)
                    attaching <- false
                    drain()
                attaching <- true
                if not(WinUserApi.IsWindow hwnd) then finish false else
                edits.names.TryFind id |> Option.iter(fun name -> rename(hwnd,name))
                match edits.Arrival(next,hwnd) with
                | None -> finish true
                | Some(prior,step) ->
                    // A row created on Save has no strip in the draft. Find it by its members.
                    let strip =
                        prior.tabs |> List.tryPick(fun h ->
                            this.groupInfoFor h prior.tabs |> Option.map(fun (info:GroupInfo) -> info.hwnd)
                            |> Option.filter(fun strip -> step.group |> Option.forall ((=) strip)))
                    if strip.IsNone && not prior.tabs.IsEmpty then finish false else
                    let temporary =
                        if Services.filter.isAppWindow hwnd && not (Services.filter.isTabbableWindow hwnd) then Set.singleton hwnd
                        else Set.empty
                    GroupEditorApply.attachArrival prior temporary {step with group=strip}
                        (fun outcome -> finish outcome.skipped.IsEmpty)
        let launch() =
            for id,item in requests do
                match item with
                | None -> Notice.error title (tr Strings.Notices.noWindowLeft)
                | Some recipe ->
                    launcher.LaunchEditorTabs([recipe],fun matches failures ->
                        match matches with
                        | [_,hwnd] ->
                            arrivals.Enqueue(id,hwnd)
                            drain()
                        | _ ->
                            let app = GroupTemplates.displayName recipe
                            match failures with
                            | (_,reason)::_ -> Notice.error app reason
                            | [] -> Notice.warn app (tr Strings.GroupEditor.noNewWindow) [])
        let saved message =
            if message<>"" then Notice.show title message
            if not requests.IsEmpty then InvokerService.invoker.asyncInvoke launch
        if DesktopPlan.isEmpty plan then
            saved (if not transferred.IsEmpty then tr (Strings.GroupEditor.applied transferred.Count 0 0 0)
                   elif changes.IsEmpty && requests.IsEmpty then tr Strings.GroupEditor.nothingChanged else "")
        else
            this.applyGroupEdits(plan,fun outcome ->
                let summary = tr (Strings.GroupEditor.applied (outcome.movedIncluding transferred) outcome.detached outcome.made outcome.closed)
                saved (if summary="" && not plan.releaseManual.IsEmpty then tr Strings.GroupEditor.groupedByApp else summary))

    /// Explorer briefly cloaks the editor while it follows a desktop click.
    member this.editGroups(hwnd:IntPtr) =
        let elsewhere (editor:GroupEditorForm) = WindowCloaking.IsCloakedByShell editor.Handle
        match groupEditorCell.value with
        | _ when loadingEditor -> ()
        | Some editor when editor.SwitchingDesktop -> ()
        | Some editor when not(elsewhere editor) -> editor.ActivateEditor()
        | existing ->
            existing |> Option.iter(fun editor -> editor.Close())
            let grouped = this.desktop.groups.list |> List.collect(fun group -> group.windows.list)
            let candidates = os.windowsInZorder.list |> List.choose(fun w ->
                if w.isVisible && not w.isOwned && not (TaskbarProxies.contains w.hwnd) && this.isAppWindowStyle w then Some w.hwnd
                else None)
            loadingEditor <- true
            EditorDesktopInventory.load grouped candidates (fun inventory ->
                this.showGroupEditor(hwnd,inventory))

    member private this.showGroupEditor(hwnd:IntPtr,inventory:EditorDesktopInventory option) =
        if inShutdown.value || groupEditorCell.value.IsSome then loadingEditor <- false
        else
            let desktops = inventory |> Option.map(fun data -> data.desktops) |> Option.defaultValue EditorPages.single
            let nameOverride each = windowNameOverride.tryFind(each).bind(id)
            let live =
                this.desktop.groups.list |> List.choose(fun group ->
                    match group with
                    | :? GroupInfo as info when not info.isExited && not info.isRetiring && group.windows.count>0 -> Some info
                    | _ -> None)
            let desktopWindows = os.windowsInZorder.list
            let zorder = desktopWindows |> List.mapi(fun i w -> w.hwnd,i) |> Map.ofList
            let grouped = live |> List.collect(fun info -> (info :> IGroup).windows.list) |> set
            let titles = Dictionary<IntPtr,string>()
            let title hwnd =
                match titles.TryGetValue hwnd with
                | true,name -> name
                | _ ->
                    let name = os.windowFromHwnd(hwnd).text
                    titles.[hwnd] <- name
                    name
            let onDesktop hwnd =
                (desktops.locations.ContainsKey hwnd || not(WindowCloaking.IsCloakedByShell hwnd)) &&
                not(String.IsNullOrEmpty(title hwnd))
            let groups = live |> List.filter(fun info -> (info :> IGroup).windows.list |> List.exists onDesktop)
            let loose = desktopWindows |> List.choose(fun window ->
                let hwnd = window.hwnd
                if not(grouped.Contains hwnd) && not(TaskbarProxies.contains hwnd) && window.isVisible &&
                   onDesktop hwnd && window.isAltTabWindow && title hwnd<>"Microsoft Text Input Application" && window.className<>"Windows.UI.Core.CoreWindow" &&
                   Services.filter.isAppWindow hwnd then Some hwnd else None)
            if groups.IsEmpty && loose.IsEmpty && inventory.IsNone then
                loadingEditor <- false
                Notice.remind (tr Strings.GroupEditor.title) (tr Strings.GroupEditor.noGroup)
            else
                let activeOf (info:GroupInfo) = (info :> IGroup).windows.list |> List.minBy(fun each -> zorder.TryFind each |> Option.defaultValue Int32.MaxValue)
                // The tab's name as the strip shows it: the rename, or the last part of a path; a
                // window with no title goes by its program.
                let nameOf each =
                    let window = os.windowFromHwnd(each)
                    match nameOverride each |> Option.defaultValue (WindowTitle.tabName (title each)) with
                    | "" -> (try IO.Path.GetFileNameWithoutExtension(window.pid.exeName) with _ -> "")
                    | name -> name
                let windowOf each =
                    let window = os.windowFromHwnd(each)
                    { hwnd=each; name=nameOf each; icon=None; minimized=window.isMinimized }
                // Rows by their first tab's name, and the loose windows by name: an order that
                // holds from one opening to the next, where the window search's would shuffle them.
                let byName (name:'a -> string) (a:'a) (b:'a) = String.Compare(name a,name b,StringComparison.CurrentCultureIgnoreCase)
                let captured = Dictionary<IntPtr,GroupLayout list * Rect>()
                // The tabs as the strip orders them: the group's windows alone are in no order of its own.
                let orders = Dictionary<IntPtr,IntPtr list>()
                let stacks = Dictionary<IntPtr,StackState>()
                let stackFront = ResizeArray<IntPtr>()
                let remaining = ref groups.Length
                let finish() =
                    loadingEditor <- false
                    if groupEditorCell.value.IsNone && not inShutdown.value then
                        // Omit a group that did not answer. A fabricated single-pane
                        // layout could overwrite a live split when the editor saves.
                        let groups = groups |> List.filter(fun info ->
                            info.hwnd<>IntPtr.Zero && orders.ContainsKey info.hwnd && not info.isExited &&
                            not info.isRetiring && not info.hasPendingAdds && (info :> IGroup).windows.count>0)
                        let rows =
                            groups |> List.map(fun info ->
                                let live = (info :> IGroup).windows.list
                                let members =
                                    match orders.TryGetValue info.hwnd with
                                    | true,order -> (order |> List.filter(fun each -> List.contains each live))@(live |> List.filter(fun each -> not(List.contains each order)))
                                    | _ -> live
                                let active = activeOf info
                                let layouts,frame =
                                    match captured.TryGetValue info.hwnd with
                                    | true,(layout,frame) -> layout,frame
                                    | _ -> [],os.windowFromHwnd(active).visibleBounds
                                let layout = List.tryHead layouts |> Option.defaultValue GroupLayout.Single
                                let row = GroupDraft.ofGroup info.hwnd members (members |> List.filter PinnedTabs.contains |> set) layout
                                let state = match stacks.TryGetValue info.hwnd with true,s -> s | _ -> StackState.empty
                                {GroupEditorRow.group=Some info.hwnd; frame=frame; active=active},
                                GroupDraft.normalize {row with stackState=state; others=layouts |> List.skip (min 1 layouts.Length) |> List.choose SplitView.layoutOf})
                            |> List.sortWith(byName (fun (_,g:GroupDraft) -> nameOf (List.head g.tabs)))
                        let loose = loose |> List.sortWith(byName nameOf)
                        let drafts = rows |> List.map snd
                        let windows = (drafts |> List.collect(fun g -> g.tabs))@loose |> List.distinct |> List.map windowOf
                        let manual =
                            groups |> List.choose(fun info ->
                                if this.isHandMade info then Some(info.hwnd,info.group.groupToken) else None) |> Map.ofList
                        let draft = {DesktopDraft.ofDesktop drafts loose with manual=manual}
                        // Every row folded, the overview first; the popup opens on the screen of the window in front.
                        let front = if hwnd=IntPtr.Zero then None else Some(os.windowFromHwnd(hwnd).visibleBounds)
                        let temporary = windows |> List.choose(fun w ->
                            if Services.filter.getIsTabbingEnabledForProcess(this.appKey w.hwnd) then None else Some w.hwnd) |> set
                        let originals = groups |> List.map(fun info -> info.hwnd,info) |> Map.ofList
                        let invalidate h =
                            VirtualDesktop.forget h
                            mergeDesktops.Forget h
                            mergePending.Remove h |> ignore
                        // Desk changes are immediate. Save must validate later moves
                        // against the confirmed new locations and original HWND identities.
                        let mutable inventory = inventory
                        let manage =
                            inventory |> Option.map(fun _ tabs action lifetime complete ->
                                let data = inventory.Value
                                EditorDesktopInventory.change {data.desktops with tabs=tabs} action lifetime (fun result ->
                                    match result with
                                    | DesktopUpdated updated ->
                                        inventory <- Some {data with desktops=updated}
                                        for KeyValue(hwnd,id) in updated.locations do
                                            if data.desktops.locations.TryFind hwnd<>Some id then
                                                invalidate hwnd
                                                VirtualDesktop.movedTo hwnd id
                                    | DesktopChangeFailed -> ()
                                    complete result))
                        let commit (edits:GroupEditorSave) moves done' =
                            let complete result =
                                done' result
                                match result with
                                | MovedToDesktop -> ()
                                | DesktopMoveFailed -> Notice.error (tr Strings.GroupEditor.title) (tr Strings.GroupEditor.desktopFailed)
                                | DesktopMoveIncomplete _ -> Notice.error (tr Strings.GroupEditor.title) (tr Strings.GroupEditor.desktopIncomplete)
                            match inventory with
                            | None -> complete DesktopMoveFailed
                            | Some data ->
                                let plan,renamed = edits.Resolve Map.empty
                                let touched =
                                    (plan.groups |> List.collect(fun step -> step.tabs)) @ plan.closing @ plan.detached @
                                    (renamed |> List.map fst) @ (edits.Launches |> List.map snd)
                                EditorDesktopTransfer.apply data originals (edits.original,edits.draft) moves touched invalidate complete
                        let rename =
                            if VirtualDesktopSession.SupportsRename Environment.OSVersion.Version.Build then Some EditorDesktopInventory.rename
                            else None
                        let slide,refreshSlide,releaseSlide =
#if DESKTOP_SLIDE_PREVIEW
                            let renderer = new EditorSlideRenderer()
                            let create (form:Form,step) =
                                let owner,origin = form.Handle,form.Bounds
                                renderer.TryPrepare(fun live wallpaper -> EditorDesktopSlide.TryCreate(owner,origin,step,live,wallpaper))
                            Some create,renderer.Refresh,(renderer :> IDisposable).Dispose
#else
                            None,ignore,ignore
#endif
                        let editor = GroupEditorForm(draft,rows |> List.map fst,windows,None,?front=front,appKey=this.appKey,stackMode=settingsManager.settings.tabStacking,stackFront=List.ofSeq stackFront,originalTitle=(title >> WindowTitle.tabName),temporary=temporary,previews=(Services.settings.getValue "groupEditorPreviews" :?> bool),
                                                     desktops=desktops,?manageDesktops=manage,switchDesktop=EditorDesktopSwitch.request,?createDesktopSlide=slide,?renameDesktop=rename,commitDesktops=commit)
                        // Sample the actual hosts on their group threads, even if a member
                        // missed the cloak or uncloak event. Browsing draft pages stays local.
                        if not desktops.tabs.IsEmpty then
                            let recheckTaskbars() = for info in groups do info.recheckTaskbarDesktop()
                            recheckTaskbars()
                            editor.SystemDesktopChanged.Add recheckTaskbars
                        editor.PreviewChanged.Add(fun value -> Services.settings.setValue("groupEditorPreviews",box value))
                        let previewSubscription = Services.settings.notifyValue "groupEditorPreviews" (fun value -> editor.SetPreviews(unbox value))
                        editor.Ended.Add(fun () -> previewSubscription.Dispose())
                        editor.SlideRefreshRequested.Add refreshSlide
                        editor.Ended.Add releaseSlide
                        editor.Ended.Add(fun () -> groupEditorCell.set None)
                        editor.SaveTemplate.Add(fun tabs -> groupTemplates.Capture(tabs,true))
                        editor.Saved.Add(fun edits ->
                            let moved = editor.DesktopMoves |> List.collect(fun row -> row.members) |> set
                            this.saveEditorDraft(edits,launches,desktopMoves=moved))
                        groupEditorCell.set(Some editor)
                        editor.Show()
                        let ui = InvokerService.invoker
                        if not editor.IsClosed && not desktops.tabs.IsEmpty then
                            let pin = VirtualDesktopSession.KeepEditorVisible(editor.Handle,fun id ->
                                ui.asyncInvoke(fun () -> editor.ObserveDesktop id))
                            if not(isNull pin) then
                                editor.RecheckDesktop.Add pin.Recheck
                                editor.Ended.Add(fun () -> pin.Dispose())
                        Threading.ThreadPool.QueueUserWorkItem(fun _ ->
                            let icons = windows |> List.choose(fun w ->
                                try ImgHelper.knownWindowIcon(os.windowFromHwnd w.hwnd) |> Option.map(fun image -> w.hwnd,image)
                                with _ -> None)
                            ui.asyncInvoke(fun () -> editor.SetLoadedIcons icons)) |> ignore
                for info in groups do
                    info.captureEditorLayout(fun result ->
                        (match result with
                         | Some(order,split,state,front) ->
                             orders.[info.hwnd] <- order
                             stacks.[info.hwnd] <- state
                             stackFront.AddRange front
                             (match split with
                              | Some(_,frame,panes) -> captured.[info.hwnd] <- (SplitPersistence.rebuildAll panes,frame)
                              | None -> ())
                         | None -> ())
                        remaining.Value <- remaining.Value-1
                        if remaining.Value=0 then finish())
                if groups.IsEmpty then finish()

    /// Opens the palette on a scope, the windows when none is asked for, or closes it when it is
    /// open on that scope already; open on another scope, it goes there instead.
    member this.togglePalette(scope:PaletteScope option) =
        match tabSearchCell.value with
        // The window search, group search and command palette are separate boxes: the key of the
        // one open closes it, another's puts its box up instead.
        | Some search when search.FixedGroup.IsSome || (match scope with None -> not search.HasWindows | Some wanted -> search.HasWindows || not (search.HasScope wanted)) ->
            search.Close()
            (this.openPalette(scope) : TabSearchForm).Show()
        | Some search when (match scope with None -> true | Some wanted -> search.Scope=wanted) -> search.Close()
        | Some search -> scope |> Option.iter search.SetScope
        | None -> (this.openPalette(scope) : TabSearchForm).Show()

    member private this.browseTags(tag:WindowTag option) =
        tabSearchCell.value |> Option.iter(fun search -> search.Close())
        // The tag browser lists switchable members of this desktop.
        // Ordinary window search also includes windows from other desktops.
        let handles = FocusDesktop.tagWindows()
        let search = this.openPalette(None,tagWindows=handles)
        search.ShowTags(tag)

    member private this.showTagEditor(page:TagEditorPage) =
        tabSearchCell.value |> Option.iter(fun search -> search.Close())
        let _,screen = popupOrigin.Current()
        let editor = TabSearchForm([],[],screen=screen,tagEditor=page)
        editor.Ended.Add(fun () -> tabSearchCell.set None)
        tabSearchCell.set(Some editor)
        editor.Show()

    member private this.switchGroupWindows(hwnd:IntPtr) =
        match this.desktop.groups.tryFind(fun group -> group.windows.contains((=)hwnd) && group.windows.count>1) with
        | Some group ->
            match tabSearchCell.value with
            | Some search when search.FixedGroup=Some group.hwnd -> search.Close()
            | current ->
                current |> Option.iter(fun search -> search.Close())
                this.openPalette(Some GroupTabs,groupTarget=(hwnd,group)).Show()
        | None -> ()

    /// The box over the window in front, built but not shown: the window search for no scope,
    /// else Switch groups or the command palette on that scope.
    member private this.openPalette(scope:PaletteScope option, ?groupTarget:IntPtr*IGroup, ?saveTemplate:bool, ?tagWindows:IntPtr list) : TabSearchForm =
        let saving = defaultArg saveTemplate false
        // Capture the window and its monitor together before building the command and window lists.
        let active,screen =
            match groupTarget with
            | Some(hwnd,_) -> hwnd,Screen.FromHandle hwnd
            | None -> popupOrigin.Current()
        let mutable activeGroupId = IntPtr.Zero
        let nameOverride hwnd = windowNameOverride.tryFind(hwnd).bind(id)
        let tagSearch entries = WindowTagSearch((tags :> IWindowTags).Snapshot,entries)
        let search =
            match scope with
            | None when tagWindows.IsSome ->
                let entries = TabSearch.groupTabs nameOverride IntPtr.Zero tagWindows.Value
                TabSearchForm(entries,[],settings=(settingsManager :> ISettings),pick=this.activateWindow,
                              screen=screen,tagSearch=tagSearch entries)
            | None | Some GroupTabs ->
                // The desktop keeps each group's windows in tab order.
                let group,rows =
                    match groupTarget with
                    | Some(_,target) ->
                        let members = target.windows.list
                        members,TabSearch.groupTabs nameOverride active members
                    | None ->
                        let groups = this.desktop.groups.list |> List.map(fun group -> group.windows.list)
                        let members = this.desktop.foregroundGroup |> Option.map(fun group -> group.windows.list) |> Option.defaultValue []
                        members,TabSearch.tabs nameOverride active groups
                // The windows' keys read once for all the rows, and again once one is set.
                let known : WindowShortcut list option ref = ref None
                let shortcuts() =
                    match known.Value with
                    | Some saved -> saved
                    | None ->
                        let saved = this.windowShortcuts()
                        known.Value <- Some saved
                        saved
                let windows = lazy (this.shortcutWindows())
                let bound shortcut = this.boundWindow shortcut
                let shortcutOf (entry:TabSearchEntry) path = WindowShortcuts.shownOn bound windows (shortcuts()) entry.hwnd path entry.title
                // Alt+Enter on a window gives it a key, kept by its program and name, and going to
                // this very window while it is open.
                let windowShortcut (entry:TabSearchEntry) =
                    let path = try os.windowFromHwnd(entry.hwnd).pid.processPath with _ -> ""
                    if path="" then None
                    else
                        let program = this :> IProgram
                        let saved() : WindowShortcut list = shortcuts()
                        let current() = shortcutOf entry path |> Option.map(fun s -> s.code) |> Option.defaultValue 0
                        // A row's keys go together: one left over from a window gone, that brings this
                        // one, is not shown in place of the key just moved or replaced.
                        let landing hwnd = WindowShortcuts.landingOn bound windows.Value (saved()) hwnd |> List.map(fun key -> key,bound key)
                        let replace removed added =
                            let done' = this.replaceWindowShortcuts removed added
                            known.Value <- None
                            done'
                        Some { current=current()
                               usedBy=fun code ->
                                   if code=0 then None
                                   else
                                       let settings = settingsManager :> ISettings
                                       match Commands.holderOf program.getHotKey program.setHotKey (fun key code -> settings.setHotKey key code) "" code with
                                       | Some holder -> Some holder
                                       | None ->
                                           // Another window's key moves to this one, as a command's does.
                                           let lands = landing entry.hwnd |> List.map fst
                                           saved() |> List.tryFind(fun other -> other.code=code && not (List.contains other lands))
                                           |> Option.map(fun other ->
                                               let window = WindowShortcuts.target bound windows.Value other
                                               let keys = match window with Some hwnd -> landing hwnd | None -> [other,bound other]
                                               let name = windows.Value |> List.tryPick(fun (hwnd,_,title) -> if Some hwnd=window then Some title else None)
                                               { name=defaultArg name other.title; key=""
                                                 release=(fun () -> replace keys [] |> ignore)
                                                 restore=(fun () -> replace [] keys |> ignore) })
                                           |> Option.orElseWith(fun () -> this.groupShortcutHolder(code))
                                           |> Option.orElseWith(fun () -> this.customCommandHolder(code))
                                           |> Option.orElseWith(fun () -> tags.Holder code)
                               // The row's keys give way to this one, which goes to this window.
                               set=fun code -> replace (landing entry.hwnd) [{ path=path; title=entry.title; code=code },Some entry.hwnd]
                               inList=false }
                let windowShortcutText (entry:TabSearchEntry) =
                    let path = try os.windowFromHwnd(entry.hwnd).pid.processPath with _ -> ""
                    shortcutOf entry path |> Option.map(fun s -> SettingsShortcut.text s.code) |> Option.defaultValue ""
                // A window's key finds it, as a command's does in the palette.
                let entries =
                    rows |> List.map(fun entry ->
                        match windowShortcutText entry with
                        | "" -> entry
                        | key -> { entry with keys=[key.ToLowerInvariant()] })
                TabSearchForm(entries,group,settings=(settingsManager :> ISettings),pick=this.activateWindow,
                              ?fixedGroup=(groupTarget |> Option.map(fun (_,g) -> g.hwnd)),
                              screen=screen,
                              ?tagSearch=(if groupTarget.IsSome then None else Some(tagSearch entries)),
                              windowShortcut=windowShortcut,windowShortcutText=windowShortcutText)
            | Some GroupScope ->
                let snapshots = this.groupSnapshots()
                let candidates = snapshots |> List.map(fun (candidate,_,_,_,_) -> candidate)
                let activeGroup = snapshots |> List.tryFind(fun (group,_,_,_,_) -> List.contains active group.windows)
                activeGroup |> Option.iter(fun (group,_,_,_,_) -> activeGroupId <- IntPtr(group.groupToken))
                // The group in front last: Enter switches to the previous group, while the active
                // group stays listed to be found by name and given a shortcut.
                let ordered =
                    match activeGroup with
                    | Some _ when saving -> snapshots
                    | Some(current,_,_,_,_) -> (snapshots |> List.filter(fun (group,_,_,_,_) -> group.groupToken<>current.groupToken)) @ [activeGroup.Value]
                    | None -> snapshots
                let byId = ordered |> List.map(fun (group,icons,_,_,_) -> IntPtr(group.groupToken),(group,icons)) |> Map.ofList
                let known : GroupShortcut list option ref = ref None
                let shortcuts() =
                    match known.Value with
                    | Some saved -> saved
                    | None ->
                        let saved = this.groupShortcuts()
                        known.Value <- Some saved
                        saved
                let liveGroups = lazy candidates
                let bound shortcut = this.boundGroup shortcut
                let shortcutOf (group:GroupShortcutCandidate) = GroupShortcuts.shownOn bound liveGroups (shortcuts()) group.groupToken
                let shortcutText (group:GroupShortcutCandidate) =
                    if saving then "" else shortcutOf group |> Option.map(fun s -> SettingsShortcut.text s.code) |> Option.defaultValue ""
                let groupShortcut (entry:TabSearchEntry) =
                    Map.tryFind entry.hwnd byId |> Option.map(fun (group,_) ->
                        let program = this :> IProgram
                        let saved() : GroupShortcut list = shortcuts()
                        let current() = shortcutOf group |> Option.map(fun s -> s.code) |> Option.defaultValue 0
                        let replaceable token code = GroupShortcuts.replaceableOn bound liveGroups.Value (saved()) token code |> List.map(fun key -> key,bound key)
                        let replace removed added =
                            let done' = this.replaceGroupShortcuts removed added
                            known.Value <- None
                            done'
                        { current=current()
                          usedBy=fun code ->
                              if code=0 then None
                              else
                                  let settings = settingsManager :> ISettings
                                  match Commands.holderOf program.getHotKey program.setHotKey (fun key code -> settings.setHotKey key code) "" code with
                                  | Some holder -> Some holder
                                  | None ->
                                      let owned = replaceable group.groupToken code |> List.map fst
                                      saved() |> List.tryFind(fun other -> other.code=code && not (List.contains other owned))
                                      |> Option.map(fun other ->
                                          let target = GroupShortcuts.target bound liveGroups.Value other
                                          let keys = [other,bound other]
                                          let name = target |> Option.map(fun g -> g.label) |> Option.defaultValue (if String.IsNullOrWhiteSpace other.label then tr Strings.Settings.switchGroups.caption else other.label)
                                          { name=name; key=""
                                            release=(fun () -> replace keys [] |> ignore)
                                            restore=(fun () -> replace [] keys |> ignore) })
                                      |> Option.orElseWith(fun () -> this.windowShortcutHolder(code))
                                      |> Option.orElseWith(fun () -> this.customCommandHolder(code))
                                      |> Option.orElseWith(fun () -> tags.Holder code)
                          set=fun code ->
                              replace (replaceable group.groupToken code)
                                      [{ ruleGroupId=defaultArg group.ruleGroupId ""; groupToken=group.groupToken; paths=group.paths; titles=group.titles; label=group.label; code=code },Some group.groupToken]
                          inList=false })
                let entries =
                    ordered |> List.mapi(fun index (group,_,origTitles,programs,desktop) ->
                        let keywords =
                            (group.label :: group.titles @ origTitles @ programs @ [desktop])
                            |> List.filter(fun text -> not (String.IsNullOrWhiteSpace text))
                            |> List.distinct
                            |> List.map SearchText.key
                        let key = (shortcutText group).ToLowerInvariant()
                        { hwnd=IntPtr(group.groupToken)
                          title=group.label
                          names=[]
                          program=tr (Strings.TabSearch.windows group.windows.Length)
                          keywords=keywords
                          keys=(if key="" then [] else [key])
                          group=index
                          recency=index
                          desktop=desktop })
                let page : PalettePage =
                    { scope=GroupScope
                      caption=tr (if saving then Strings.GroupTemplates.saveFromGroup else Strings.TabSearch.groups)
                      prompt=tr (if saving then Strings.GroupTemplates.choose else Strings.TabSearch.groupPrompt)
                      noMatches=tr Strings.TabSearch.noGroups
                      noEntries=tr Strings.TabSearch.noOpenGroups
                      glyph=GroupGlyph
                      icons=(fun entry -> Map.tryFind entry.hwnd byId |> Option.map snd |> Option.defaultValue [])
                      entries=entries
                      choose=(fun entry ->
                          if saving then
                              // A tab may have moved since the picker opened. Follow the group itself.
                              this.desktop.groups.list
                              |> List.tryPick(function
                                  | :? GroupInfo as info when not info.isExited && not info.isRetiring && IntPtr(info.group.groupToken)=entry.hwnd ->
                                      (info :> IGroup).windows.list |> List.tryHead
                                  | _ -> None)
                              |> Option.defaultValue IntPtr.Zero
                              |> groupTemplates.Save
                          else
                              Map.tryFind entry.hwnd byId
                              |> Option.bind(fun (group,_) -> List.tryHead group.windows)
                              |> Option.iter this.activateWindow
                          Done)
                      shortcut=(if saving then fun _ -> None else groupShortcut)
                      dimmed=(fun _ -> false)
                      invalidateShortcuts=ignore; assignOnEnter=(fun _ -> false)
                      aside=(fun _ entry ->
                          let shortcut = Map.tryFind entry.hwnd byId |> Option.map (fst >> shortcutText) |> Option.defaultValue ""
                          { detail=TabSearch.source entry; switch=None; swatch=None; shortcut=shortcut; dropdown=false; small=false })
                      concealed=(fun _ -> false)
                      hideOnChoose=true }
                TabSearchForm([],[],settings=(settingsManager :> ISettings),pick=this.activateWindow,screen=screen,pages=[page],scope=GroupScope,windows=false)
            | Some wanted ->
                let pages = [CommandPalette.actionsPage active]
                let palette = TabSearchForm([],[],settings=(settingsManager :> ISettings),pick=this.activateWindow,screen=screen,pages=pages,scope=wanted,windows=false)
                // The group's own choices, read on its thread, shown beside their commands once in.
                match this.desktop.groups.tryFind(fun group -> group.windows.contains((=)active)) with
                | Some(:? GroupInfo as info) ->
                    let changes = info.shownChoicesChanged.Subscribe(fun () -> palette.Refresh())
                    palette.Ended.Add(fun () -> changes.Dispose())
                    info.readShownChoices ignore
                | _ -> ()
                palette
        match scope with
        | Some GroupScope when saving -> search.SelectFirst()
        | Some GroupTabs -> search.SelectFirst()
        | None when tagWindows.IsSome -> ()
        | None ->
            search.Query <- lastWindowQuery
            search.SelectFirst(?preferred=(lastWindowRow |> Option.filter((<>) active)))
        | Some GroupScope ->
            search.Query <- lastGroupQuery
            search.SelectFirst(?preferred=(lastGroupRow |> Option.filter((<>) activeGroupId)))
        | Some _ ->
            search.Query <- lastPaletteQuery
            lastPaletteRow |> Option.iter search.ChooseRow
        search.Ended.Add(fun () ->
            match scope with
            | Some GroupScope when saving -> ()
            | Some GroupTabs -> ()
            | None when search.IsTagSearch -> ()
            | None ->
                lastWindowQuery <- search.BaseQuery
                lastWindowRow <- search.BaseRow
            | Some GroupScope ->
                lastGroupQuery <- search.BaseQuery
                lastGroupRow <- search.BaseRow
            | Some _ ->
                lastPaletteQuery <- search.BaseQuery
                lastPaletteRow <- search.BaseRow
            tabSearchCell.set(None))
        tabSearchCell.set(Some(search))
        search

    /// A command's choices, from a hotkey: the palette opens on them.
    member this.showChoices(caption:string, options:CommandChoice list) = this.paletteOpen().ShowChoices(caption,options)

    /// A value a command asks for, from a hotkey: the palette opens on it.
    member this.showQuestion(caption:string, question:CommandQuestion) = this.paletteOpen().Ask(caption,question)

    member private this.paletteOpen() : TabSearchForm =
        match tabSearchCell.value with
        | Some search -> search
        | None ->
            let search = this.openPalette(Some ActionScope)
            search.Show()
            search

    /// Each saved workspace's name and how many windows it holds.
    member private this.workspaceSummaries() : (string * int) list =
        let workspaces : WorkspaceModel = this.readWorkspaces()
        workspaces.workspaces.list |> List.map(fun (ws:Workspace) ->
            ws.name,ws.groups.list |> List.sumBy(fun group -> group.cast<WorkspaceGroup>().windows.count))

    /// The saved workspaces as Settings last wrote them, which an open Settings page may have changed.
    member private this.readWorkspaces() =
        let workspaces = WorkspaceModel()
        workspaces.loadSettings()
        workspaces

    /// What a restore did. Windows left out are listed in full with why, and the apps restored,
    /// on a warning that stays to be read.
    member private this.noticeRestored title (result:WorkspaceRestoreResult) =
        let message = tr (Strings.Notices.restored result.restored result.pending.Length)
        if result.pending.IsEmpty && result.failed.IsEmpty then Notice.show title message
        else Notice.warn title message (result.noticeLines IO.File.Exists)

    /// As Save workspace in Settings, said on screen since nothing else shows it.
    member this.saveWorkspace() =
        let workspaces = this.readWorkspaces()
        let title = tr Strings.Pages.workspaces
        if workspaces.isReadOnly then Notice.error title (tr Strings.Workspaces.unsupportedVersion)
        else
            try
                workspaces.create(fun ws ->
                    let windows = ws.groups.list |> List.sumBy(fun group -> group.cast<WorkspaceGroup>().windows.count)
                    Notice.show ws.name (tr (Strings.Notices.saved windows)))
            with error ->
                Notice.error title (tr (Strings.Notices.saveFailed error.Message))
                Diagnostics.Trace.TraceWarning("Workspace save failed: {0}",error.Message)

    /// Brings a workspace back, with the result on screen rather than in a dialog.
    member private this.restoreWith (chosen:WorkspaceModel -> Workspace option) (restore:WorkspaceModel -> WorkspaceRestoreResult option) =
        let workspaces = this.readWorkspaces()
        match chosen workspaces with
        | None -> Notice.show (tr Strings.Pages.workspaces) (tr Strings.Workspaces.noneSaved)
        | Some ws -> WorkspaceModel.beginRestore(fun finish ->
            // Said first, and painted before the windows move, so a user leaves them alone meanwhile.
            Notice.hold ws.name (tr Strings.Notices.restoring)
            let go = new System.Windows.Forms.Timer(Interval=50)
            go.Tick.Add(fun _ ->
                go.Stop()
                go.Dispose()
                try
                    match restore workspaces with
                    | None -> finish()
                    | Some result ->
                        let show next =
                            try this.noticeRestored result.workspace next
                            finally finish()
                        let manual = workspaces.manualResult result
                        if workspaces.autoLaunchMissing && not manual.launchable.IsEmpty then
                            Notice.hold result.workspace (tr (Strings.Notices.launching manual.launchable.Length))
                            workspaces.launchMissing(manual,show)
                        else result.confirm show
                with error ->
                    finish()
                    Notice.error ws.name (tr (Strings.Notices.restoreFailed error.Message))
                    Diagnostics.Trace.TraceWarning("Workspace restore failed: {0}",error.Message))
            go.Start())

    /// Brings back the workspace last saved or restored.
    member this.restoreWorkspace() =
        this.restoreWith (fun workspaces -> workspaces.lastUsed) (fun workspaces -> workspaces.restoreLast())

    /// Brings back the workspace of that name, as choosing it in the palette does.
    member this.restoreWorkspaceNamed(name:string) =
        this.restoreWith (fun workspaces -> workspaces.workspaces.tryFind(fun ws -> ws.name=name))
                         (fun workspaces -> workspaces.restoreNamed name)

    member private this.restoreCommandKey command key (code:int) =
        let shortcut = HotKeyShortcut(HotKeyControlCode=int16 code)
        hotKeyManager.restore key (shortcut.RegisterHotKeyModifierFlags, shortcut.RegisterHotKeyVirtualKeyCode) (this.runCommand command) |> ignore

    /// Saved shortcuts blocked at startup are retried by the usual foreground handler.
    member this.registerHotKeys() =
        let program = this.cast<IProgram>()
        for command in Commands.all @ Commands.boundChoices program.getHotKey do
            command.shortcut |> Option.iter(fun key ->
                let shortcut = if key="numberLeader" && not settingsManager.settings.enableNumberLeader then 0 else program.getHotKey key
                this.restoreCommandKey command key shortcut)
        for shortcut in this.windowShortcuts() do this.registerWindowShortcut(shortcut,saved=true) |> ignore
        for shortcut in this.groupShortcuts() do this.registerGroupShortcut(shortcut,saved=true) |> ignore
        for command in this.customCommands() do this.registerCustomCommand(command,saved=true) |> ignore
        tags.Register()

    member private _.bindShortcut saved =
        if defaultArg saved false then hotKeyManager.restore else hotKeyManager.register

    member private this.customCommands() : CustomCommand list = CustomCommands.read (Services.settings.root.["customCommands"])

    member private this.runCustomCommand(command:CustomCommand) =
        Commands.runProgramFromShortcut (GestureTargets.foreground()) command.name command.target command.args command.hidden

    member private this.registerCustomCommand(command:CustomCommand, ?saved) =
        let key = CustomCommands.key command
        if command.code=0 then
            hotKeyManager.unregister key
            true
        else
            let chord = HotKeyShortcut(HotKeyControlCode=int16 command.code)
            // Looked up when pressed: a key kept from an earlier registration runs what is saved now.
            this.bindShortcut saved key (chord.RegisterHotKeyModifierFlags,chord.RegisterHotKeyVirtualKeyCode) (fun () ->
                this.customCommands() |> List.tryFind(fun other -> other.id=command.id) |> Option.iter this.runCustomCommand)

    member private this.saveCustomCommand(command:CustomCommand) =
        let existing = this.customCommands()
        let previous = existing |> List.tryFind(fun other -> other.id=command.id)
        let displaced =
            if command.code=0 then []
            else existing |> List.filter(fun other -> other.id<>command.id && other.code=command.code)
        for other in displaced do hotKeyManager.unregister (CustomCommands.key other)
        previous |> Option.iter(fun old -> if old.code<>command.code then hotKeyManager.unregister (CustomCommands.key old))
        let write() =
            let root = Services.settings.root
            root.["customCommands"] <- CustomCommands.write (CustomCommands.upsert existing command)
            Services.settings.root <- root
            settingsManager.announce "customCommands"
        // The same key it already had, that another program still holds: what else changed is
        // kept all the same, the key staying as it was at start.
        let keepsKey = previous |> Option.exists(fun old -> old.code=command.code)
        if this.registerCustomCommand command || keepsKey then
            write()
            true
        else
            previous |> Option.iter(fun old -> this.registerCustomCommand(old,saved=true) |> ignore)
            for other in displaced do this.registerCustomCommand(other,saved=true) |> ignore
            false

    /// The program of the user's holding `code`, giving up only that key.
    member private this.customCommandHolder(code:int) : ShortcutHolder option =
        this.customCommands() |> List.tryFind(fun other -> other.code=code)
        |> Option.map(fun other ->
            { name=CustomCommands.displayName other.name other.target; key=CustomCommands.key other
              release=(fun () -> this.saveCustomCommand { other with code=0 } |> ignore)
              restore=(fun () -> this.saveCustomCommand other |> ignore) })

    member private this.deleteCustomCommand(id:string) =
        let existing = this.customCommands()
        existing |> List.tryFind(fun other -> other.id=id) |> Option.iter(fun old -> hotKeyManager.unregister (CustomCommands.key old))
        let root = Services.settings.root
        root.["customCommands"] <- CustomCommands.write (CustomCommands.remove existing id)
        Services.settings.root <- root
        settingsManager.announce "customCommands"

    member private this.windowShortcuts() : WindowShortcut list = WindowShortcuts.read (Services.settings.root.["windowShortcuts"])

    member private this.registerWindowShortcut(shortcut:WindowShortcut, ?saved) =
        let chord = HotKeyShortcut(HotKeyControlCode=int16 shortcut.code)
        this.bindShortcut saved (WindowShortcuts.key shortcut) (chord.RegisterHotKeyModifierFlags,chord.RegisterHotKeyVirtualKeyCode) (fun () -> this.switchToWindow shortcut)

    member private this.boundWindow(shortcut:WindowShortcut) =
        match boundWindows.TryGetValue shortcut.code with
        | true,hwnd -> Some hwnd
        | _ -> None

    /// Takes these keys out and puts those in, each given to its window if it has one; the keys
    /// taken out come back if one put in cannot be had.
    member private this.replaceWindowShortcuts (removed:(WindowShortcut * IntPtr option) list) (added:(WindowShortcut * IntPtr option) list) =
        for shortcut,_ in removed do
            hotKeyManager.unregister (WindowShortcuts.key shortcut)
            boundWindows.Remove shortcut.code |> ignore
        let registered = added |> List.forall(fun (shortcut,_) -> this.registerWindowShortcut shortcut)
        let kept,taken = if registered then added,removed else removed,added
        if not registered then
            for shortcut,_ in added do hotKeyManager.unregister (WindowShortcuts.key shortcut)
            for shortcut,_ in removed do this.registerWindowShortcut(shortcut,saved=true) |> ignore
        for shortcut,hwnd in kept do
            if shortcut.code<>0 then hwnd |> Option.iter(fun hwnd -> boundWindows.[shortcut.code] <- hwnd)
        let root = Services.settings.root
        root.["windowShortcuts"] <- WindowShortcuts.write (WindowShortcuts.replace (this.windowShortcuts()) (List.map fst taken) (List.map fst kept))
        Services.settings.root <- root
        registered

    /// The windows a key can go to, most recent first, with their program and name.
    member private this.shortcutWindows() =
        let nameOverride hwnd = windowNameOverride.tryFind(hwnd).bind(id)
        os.windowsInZorder.list
        |> List.filter(fun window -> window.isAltTabWindow || this.isInGroup window.hwnd)
        |> List.map(fun window -> window.hwnd,(try window.pid.processPath with _ -> ""),(nameOverride window.hwnd |> Option.defaultValue window.text))

    /// A window brought to the front from outside its strip: a tab through its group, as its click
    /// does, so a split's other pane comes up with it rather than flashing unpainted after.
    member this.activateWindow(hwnd:IntPtr) =
        match this.desktop.groups.tryFind(fun group -> group.windows.contains((=)hwnd)) with
        | Some(:? GroupInfo as group) -> group.activateFromSwitcher hwnd
        | Some group -> group.activate hwnd
        | None -> os.windowFromHwnd(hwnd).setForegroundOrRestore(true)

    /// The window a key names comes to the front; with none of its program open, the program starts.
    member private this.switchToWindow(shortcut:WindowShortcut) =
        match WindowShortcuts.target this.boundWindow (this.shortcutWindows()) shortcut with
        | Some hwnd -> this.activateWindow hwnd
        | None ->
            try Process.Start(ProcessStartInfo(shortcut.path,UseShellExecute=true)) |> ignore
            with error -> Notice.error (IO.Path.GetFileName shortcut.path) error.Message

    member private this.groupShortcuts() : GroupShortcut list = GroupShortcuts.read (Services.settings.root.["groupShortcuts"])

    member private this.registerGroupShortcut(shortcut:GroupShortcut, ?saved) =
        let chord = HotKeyShortcut(HotKeyControlCode=int16 shortcut.code)
        this.bindShortcut saved (GroupShortcuts.key shortcut) (chord.RegisterHotKeyModifierFlags,chord.RegisterHotKeyVirtualKeyCode) (fun () -> this.switchToGroup shortcut)

    member private this.boundGroup(shortcut:GroupShortcut) =
        match boundGroups.TryGetValue shortcut.code with
        | true,token -> Some token
        | _ -> None

    member private this.replaceGroupShortcuts (removed:(GroupShortcut * int option) list) (added:(GroupShortcut * int option) list) =
        for shortcut,_ in removed do
            hotKeyManager.unregister (GroupShortcuts.key shortcut)
            boundGroups.Remove shortcut.code |> ignore
        let registered = added |> List.forall(fun (shortcut,_) -> this.registerGroupShortcut shortcut)
        let kept,taken = if registered then added,removed else removed,added
        if not registered then
            for shortcut,_ in added do hotKeyManager.unregister (GroupShortcuts.key shortcut)
            for shortcut,_ in removed do this.registerGroupShortcut(shortcut,saved=true) |> ignore
        for shortcut,token in kept do
            if shortcut.code<>0 then token |> Option.iter(fun token -> boundGroups.[shortcut.code] <- token)
        let root = Services.settings.root
        root.["groupShortcuts"] <- GroupShortcuts.write (GroupShortcuts.replace (this.groupShortcuts()) (List.map fst taken) (List.map fst kept))
        Services.settings.root <- root
        registered

    /// Open groups with each window's metadata queried once, most recently used first.
    member private this.groupSnapshots() : (GroupShortcutCandidate * IntPtr list * string list * string list * string) list =
        let nameOverride hwnd = windowNameOverride.tryFind(hwnd).bind(id)
        let zorders = os.windowZorders
        let depth hwnd = zorders.tryFind(hwnd).def(Int32.MaxValue)
        let ruleNames =
            settingsManager.settings.appGroupingTargets
            |> List.map(fun target -> target.id,target.name)
            |> Map.ofList
        this.desktop.groups.list
        |> List.choose(fun group ->
            let live = match group with :? GroupInfo as info -> not info.isExited && not info.isRetiring | _ -> true
            let windows = group.windows.list
            if not live || windows.IsEmpty then None
            else
                let front = windows |> List.minBy depth
                let ordered = front :: List.filter ((<>) front) windows
                let groupToken,ruleGroupId =
                    match group with
                    | :? GroupInfo as info -> info.group.groupToken,info.ruleGroupId
                    | _ -> int group.hwnd,None
                let ruleName = ruleGroupId |> Option.bind(fun id -> Map.tryFind id ruleNames)
                let details =
                    ordered |> List.map(fun hwnd ->
                        let window = os.windowFromHwnd hwnd
                        let origTitle = try window.text with _ -> ""
                        let title = nameOverride hwnd |> Option.defaultValue origTitle
                        let path = try window.pid.processPath with _ -> ""
                        let program =
                            if window.className="ApplicationFrameWindow" || String.IsNullOrWhiteSpace path then None
                            else try Some(IO.Path.GetFileNameWithoutExtension path) with _ -> None
                        hwnd,title,origTitle,path,program)
                let titles = details |> List.choose(fun (_,title,_,_,_) -> if String.IsNullOrWhiteSpace title then None else Some title)
                let origTitles = details |> List.choose(fun (_,_,orig,_,_) -> if String.IsNullOrWhiteSpace orig then None else Some orig)
                let paths =
                    details
                    |> List.choose(fun (_,_,_,path,_) -> if String.IsNullOrWhiteSpace path then None else Some path)
                    |> List.distinctBy AppIdentity.key
                let programs = details |> List.choose(fun (_,_,_,_,program) -> program) |> List.distinct
                let iconWindows =
                    details
                    |> List.distinctBy(fun (hwnd,_,_,path,_) -> match AppIdentity.key path with "" -> string hwnd | key -> key)
                    |> List.truncate 6
                    |> List.map(fun (hwnd,_,_,_,_) -> hwnd)
                let label =
                    match Option.toList ruleName @ titles with
                    | [] -> paths |> List.map(fun path -> try IO.Path.GetFileNameWithoutExtension path with _ -> path) |> String.concat " · "
                    | parts -> parts |> String.concat " · "
                let desktop = TabSearch.desktopOf (os.windowFromHwnd front)
                let candidate = { groupToken=groupToken; ruleGroupId=ruleGroupId; paths=paths; titles=titles; label=label; windows=ordered }
                Some(depth front,(candidate,iconWindows,origTitles,programs,desktop)))
        |> List.sortBy fst
        |> List.map snd

    /// Open groups a shortcut can target, most recently used first.
    member private this.shortcutGroups() : GroupShortcutCandidate list =
        this.groupSnapshots() |> List.map(fun (candidate,_,_,_,_) -> candidate)

    /// Releases only the single conflicting window shortcut holding `code`, preserving any twin's shortcut.
    member private this.windowShortcutHolder(code:int) : ShortcutHolder option =
        this.windowShortcuts() |> List.tryFind(fun other -> other.code=code)
        |> Option.map(fun other ->
            let windows = this.shortcutWindows()
            let window = WindowShortcuts.target this.boundWindow windows other
            let keys = [other,this.boundWindow other]
            let name = windows |> List.tryPick(fun (hwnd,_,title) -> if Some hwnd=window then Some title else None)
            { name=defaultArg name other.title; key=""
              release=(fun () -> this.replaceWindowShortcuts keys [] |> ignore)
              restore=(fun () -> this.replaceWindowShortcuts [] keys |> ignore) })

    /// Releases only the single conflicting group shortcut holding `code`.
    member private this.groupShortcutHolder(code:int) : ShortcutHolder option =
        this.groupShortcuts() |> List.tryFind(fun other -> other.code=code)
        |> Option.map(fun other ->
            let groups = this.shortcutGroups()
            let target = GroupShortcuts.target this.boundGroup groups other
            let keys = [other,this.boundGroup other]
            let name = target |> Option.map(fun g -> g.label) |> Option.defaultValue (if String.IsNullOrWhiteSpace other.label then tr Strings.Settings.switchGroups.caption else other.label)
            { name=name; key=""
              release=(fun () -> this.replaceGroupShortcuts keys [] |> ignore)
              restore=(fun () -> this.replaceGroupShortcuts [] keys |> ignore) })

    /// The group a key names comes to the front with its active tab in view, or says it is not open.
    member this.switchToGroup(shortcut:GroupShortcut) =
        match GroupShortcuts.target this.boundGroup (this.shortcutGroups()) shortcut with
        | Some group -> group.windows |> List.tryHead |> Option.iter this.activateWindow
        | None ->
            let title = if String.IsNullOrWhiteSpace shortcut.label then tr Strings.Settings.switchGroups.caption else shortcut.label
            Notice.show title (tr Strings.Notices.groupNotOpen)

    /// A command from its hotkey, for the window in front; a choice it leaves opens the palette.
    member this.runCommand (command:Command) () =
        let hwnd = WinUserApi.GetForegroundWindow()
        // Its key does nothing where the palette would show it dimmed, rather than offer choices that do nothing.
        if not (command.enabled hwnd) then ()
        elif command.id="peek-focus" then
            // A fast tap may already be up when WM_HOTKEY arrives. Only a palette/CLI
            // invocation should run a timed preview in that case.
            (tags :> IWindowTags).Run(PeekFocus(command.shortcut |> Option.map (this :> IProgram).getHotKey))
        else
            match command.run hwnd with
            | Done | Stay | Again _ -> ()
            | Choose options -> this.showChoices(tr command.text.caption,options)
            | Ask question -> this.showQuestion(tr command.text.caption,question)

   
    member this.isInGroup hwnd : bool =
        this.desktop.groups.any(fun group -> group.windows.contains((=)hwnd))

    
    member this.refresh() =
        refreshQueue.Cancel()
        this.updateAppWindows()

    member private this.groupInfoOf hwnd = this.groupInfoFor hwnd []

    /// The window's group, told apart by the tabs beside it while it moves between groups.
    member private this.groupInfoFor hwnd (peers:IntPtr list) =
        let groups =
            this.desktop.groups.list |> List.choose(fun group ->
                match group with
                | :? GroupInfo as info when not info.isExited && not info.isRetiring -> Some info
                | _ -> None)
        GroupLookup.pick (fun (info:GroupInfo) -> (info :> IGroup).windows.list) groups hwnd peers

    /// The colour kept for a window's group: a group across apps keeps it with its rule, one made
    /// by hand with its record, or as chosen this run before the record catches up.
    member private this.groupColorOf hwnd (peers:IntPtr list) =
        this.groupInfoFor hwnd peers |> Option.bind(fun info ->
            match info.ruleGroupId with
            | Some id -> settingsManager.settings.appGroupingTargets |> List.tryFind(fun target -> target.id=id) |> Option.map(fun target -> target.color)
            | None when this.isHandMade info ->
                info.groupColor |> Option.orElse (remembered |> List.tryFind(fun saved -> saved.id=info.group.groupToken) |> Option.map(fun saved -> saved.color))
            | None -> None)
        |> Option.bind Theme.parseTabColor

    interface IProgram with
        member x.version = version
        member x.isFirstRun = isFirstRun
        member x.refresh() = this.refresh()
        member _.regroupApplications paths =
            let paths = paths |> List.filter(String.IsNullOrWhiteSpace >> not) |> List.distinct
            if not paths.IsEmpty then
                Services.filter.setIsTabbingEnabledForProcesses paths true
                // Removal notifications refresh discovery after native owner cleanup finishes.
                for group in this.desktop.groups.list do
                    let info = group :?> GroupInfo
                    let eligible = this.mayRegroup info
                    let single = not info.isExited && not info.isRetiring && group.windows.count=1 &&
                                 not (rememberedToken info.group.groupToken)
                    if eligible || single then
                        for hwnd in group.windows.list do
                            let window = os.windowFromHwnd hwnd
                            let path = window.pid.processPath
                            // An explicit rule change can reclaim a detached singleton. Passive scans still respect it.
                            if (paths |> List.exists(AppIdentity.same path)) &&
                               (eligible || this.groupingRule window<>NoGroupingRule ||
                                ((this :> IProgram).autoGroupingForApp path).effective) then
                                group.removeWindow hwnd
                this.refresh()
                checkNewMembership()
        member x.suspendTabMonitoring() = 
            isTabMonitoringSuspendedCell.map(fun depth -> depth+1)

        member x.resumeTabMonitoring() = 
            isTabMonitoringSuspendedCell.map(fun depth -> max 0 (depth-1))
            this.refresh()

        member x.shutdown() =
            if DebugLog.enabled then DebugLog.writef "Shutting down, pid %d" (Diagnostics.Process.GetCurrentProcess().Id)
            sessionSoon.Cancel()
            tags.StopForShutdown()
            // From the layouts last read: the groups are about to go and cannot be asked.
            if this.sessionMode<>"Off" && sessionReady && not sessionEnding then
                try sessions.saveSessionNow() with error -> Diagnostics.Trace.TraceWarning("Session save failed: {0}",error.Message)
            settingsManager.Flush() |> ignore
            settleTimer.Stop()
            rememberSoon.Cancel()
            this.rememberGroups()
            inShutdown.set(true)
            // Keep group ownership intact until its exit preparation restores native desktop records.
            this.desktop.groups.iter(fun group -> group.destroy())
            this.updateAppWindows()
                   
     
        member x.setWindowNameOverride((hwnd, name)) = 
            windowNameOverride <- windowNameOverride.add hwnd name
            saveWindowCustomizations()
            let path = os.windowFromHwnd(hwnd).pid.processPath
            if settingsManager.settings.appGroupingRules |> List.exists(fun rule -> rule.enabled && rule.field=RuleField.TabTitle && AppIdentity.same path rule.processPath) then
                // A tab title can only change the match for this window.
                match this.groupInfoOf hwnd with
                | Some group when this.mayRegroup group ->
                    let target =
                        match this.groupingRule (os.windowFromHwnd hwnd) with
                        | GroupingTarget id -> Some id
                        | NoGroupingRule -> None
                    if group.ruleGroupId<>target then (group :> IGroup).removeWindow hwnd
                | _ -> ()

        member x.getWindowNameOverride(hwnd) =
            windowNameOverride.tryFind(hwnd).bind(id)

        member _.getTabIconLayout hwnd = iconLayout hwnd
        member _.setTabIconLayouts(windows,layout) =
            for hwnd in windows do
                iconLayouts <- if layout=TabIconLayout.CustomMain then iconLayouts.Remove hwnd else iconLayouts.Add(hwnd,layout)
            saveWindowCustomizations()
        member _.getTabIcon hwnd = windowIcons.TryFind hwnd
        member _.setTabIcons(windows,path) =
            for hwnd in windows do
                windowIcons <- windowIcons.Change(hwnd,fun _ -> path)
            saveWindowCustomizations()
            path |> Option.iter(fun path ->
                let root = settingsManager.settingsJson
                TabIconChoices.remember path root
                settingsManager.settingsJson <- root)

        member _.getTabColorOverride hwnd = windowColors.getOverride hwnd
        member _.setTabColorOverrides changes =
            for hwnd,color in changes do windowColors.setOverride hwnd color
            saveWindowCustomizations()

        member x.getTabColor(hwnd,peers) =
            let path = windowColors.path hwnd (fun () -> try os.windowFromHwnd(hwnd).pid.processPath with _ -> "")
            // A colour kept for the window's title says more about it than its group's or its app's.
            let kept =
                TabTitleColors.matching settingsManager.settings.tabTitleColors path hwnd
                |> Option.orElseWith(fun () -> this.groupColorOf hwnd peers)
            windowColors.resolveIn kept hwnd path settingsManager.settings.tabColorMode settingsManager.settings.appTabColors peers

        member x.getTabColors(hwnds,peers) = hwnds |> List.map(fun hwnd -> (x :> IProgram).getTabColor(hwnd,peers))

        member _.getGroupColor hwnd = this.groupColorOf hwnd []

        member _.canKeepGroupColor hwnd =
            this.groupInfoOf hwnd |> Option.exists(fun info -> info.ruleGroupId.IsSome || this.isHandMade info)

        // A group across apps keeps its colour with its rule, which tells the open groups; one
        // made by hand keeps it on the group until its record is written, and is told here.
        member _.setGroupColor((hwnd,color)) =
            let value = color |> Option.map Theme.formatTabColor |> Option.defaultValue ""
            this.groupInfoOf hwnd |> Option.iter(fun info ->
                match info.ruleGroupId with
                | Some id ->
                    let targets = settingsManager.settings.appGroupingTargets |> List.map(fun target -> if target.id=id then {target with color=value} else target)
                    (settingsManager :> ISettings).setValue("appGroupingTargets",box targets)
                | None when this.isHandMade info ->
                    info.groupColor <- Some value
                    rememberSoon.Request()
                    settingsManager.announce "groupColors"
                | None -> ())

        member x.handMadeGroups() =
            let open' = Dictionary<RememberedMember,IntPtr>(HashIdentity.Structural)
            let duplicates = HashSet<RememberedMember>()
            for group in this.desktop.groups.list do
                for hwnd in group.windows.list do
                    this.rememberedMember hwnd |> Option.iter(fun m ->
                        match open'.TryGetValue m with
                        | true,other when other<>hwnd -> duplicates.Add m |> ignore
                        | _ -> open'.[m] <- hwnd)
            let hwndOf m = match open'.TryGetValue m with | true,hwnd -> hwnd | _ -> IntPtr.Zero
            // Where the app was last seen running, when known, which finds its icon while closed.
            let appOf (paths:Map<string,string>) (m:RememberedMember) = paths.TryFind m.app |> Option.defaultValue m.app
            // Kept by its program and title: not a title shared with another window, such as
            // Home in Explorer, which could not tell it apart after a restart.
            let status hwnd memberInfo =
                if this.desktop.groups.any(fun group -> (group :?> GroupInfo).isTemporaryTab hwnd) then GroupRestoreStatus.Temporary
                else
                    match memberInfo with
                    | Some m when duplicates.Contains m -> GroupRestoreStatus.SharedTitle
                    | Some m when List.contains m sharedTitles -> GroupRestoreStatus.PreviouslyShared
                    | Some _ -> GroupRestoreStatus.Remembered
                    | None -> GroupRestoreStatus.Unidentified
            // The group as it is: its open windows in the strip's order, every one of them, kept
            // or not; then the closed ones it waits for.
            let members (token:int) (saved:RememberedMember list) (paths:Map<string,string>) =
                let live = this.liveGroupWithToken token |> Option.map(fun info -> (info :> IGroup).windows.list) |> Option.defaultValue []
                let liveMembers = live |> List.choose this.rememberedMember |> Set.ofList
                (live |> List.map(fun hwnd ->
                    let memberInfo = this.rememberedMember hwnd
                    // A shared title may have no saved entry. Keep the live executable for rules and icons.
                    this.appKey hwnd,os.windowFromHwnd(hwnd).text,hwnd,status hwnd memberInfo))
                @ (saved |> List.filter(fun m -> not (liveMembers.Contains m)) |> List.map(fun m -> appOf paths m,m.title,hwndOf m,GroupRestoreStatus.Remembered))
            // The colour chosen this run, before the record catches up, else the record's.
            let colorOf (token:int) (saved:string) =
                this.liveGroupWithToken token |> Option.bind(fun info -> info.groupColor) |> Option.defaultValue saved
            let recorded = remembered |> List.map(fun group -> group.id,colorOf group.id group.color,members group.id group.members group.paths)
            // A group made by hand whose windows are not kept, or not yet: shown all the same.
            let unrecorded =
                this.desktop.groups.list |> List.choose(fun group ->
                    match group with
                    | :? GroupInfo as info when info.group.isManual && not info.isExited && not info.isRetiring && group.windows.count>1
                                                && not (remembered |> List.exists(fun saved -> saved.id=info.group.groupToken)) ->
                        Some(info.group.groupToken,colorOf info.group.groupToken "",members info.group.groupToken [] Map.empty)
                    | _ -> None)
            recorded @ unrecorded

        member x.ungroupHandMade id =
            remembered <- remembered |> List.filter(fun group -> group.id<>id)
            settingsManager.rememberedGroups <- remembered
            // Treat each window as a detached tab so a matching rule cannot undo Ungroup.
            this.liveGroupWithToken id |> Option.iter(fun group ->
                // Taken apart for good: leaving a group with combined taskbar icons is slow, and
                // still made by hand and under its token, the windows not yet out were recorded
                // again and the group came back.
                group.group.isManual <- false
                group.group.groupToken <- WindowGroupToken.fresh()
                for hwnd in (group :> IGroup).windows.list do
                    isDroppedAndAwaitingGrouping.map(fun windows -> windows.add hwnd)
                    (group :> IGroup).removeWindow hwnd)
            this.pruneGroupIcons()
            refreshQueue.RequestAll()

        member x.groupIcon hwnd =
            this.groupIconKey hwnd |> Option.bind(fun key -> settingsManager.groupIcons.TryFind key)

        member x.setGroupIcon(hwnd,path) =
            this.groupIconKey hwnd |> Option.iter(fun key ->
                let icons = settingsManager.groupIcons
                settingsManager.groupIcons <- match path with Some path -> icons.Add(key,path) | None -> icons.Remove key
                path |> Option.iter(fun path ->
                    let root = settingsManager.settingsJson
                    TabIconChoices.remember path root
                    settingsManager.settingsJson <- root))

        member x.appWindows =
            os.windowsInZorder.where(this.isAppWindow).map(fun w -> w.hwnd)

        member _.autoGroupingForApp procPath =
            let settings = settingsManager.settings
            { selected=AppIdentity.contains settings.autoGroupingPaths procPath
              editable=not (AppGroupingRules.hasEnabled settings.appGroupingRules procPath) }

        member x.setAutoGroupingEnabled procPath enabled =
            if not ((this :> IProgram).autoGroupingForApp procPath).editable then ()
            elif enabled then
                this.saveSettingsAndUpdateAppWindows <| fun s -> { s with autoGroupingPaths = (AppIdentity.without s.autoGroupingPaths procPath).add procPath }
                (this :> IProgram).regroupApplications [procPath]
            else
                this.saveSettingsAndUpdateAppWindows <| fun s -> { s with autoGroupingPaths = AppIdentity.without s.autoGroupingPaths procPath }
  
        // Logical pixels. The Appearance page both displays and saves this,
        // so scaling here would persist scaled values and compound them on
        // every load. Drawing code scales at the point of use instead.
        member x.tabAppearanceInfo = 
            ThemeService.currentAppearance()

        member _.tabMenuState path = TabMenuState.read (this :> IProgram) Services.filter path
        member x.getHotKey key =
            if key.StartsWith("tag:",StringComparison.Ordinal) then tags.GetKey(key.Substring(4)) else
            (settingsManager :> ISettings).hotKey key
            |> Option.defaultWith(fun () -> if suppressedDefaults.Contains key then 0 else SettingsCatalog.shortcutDefault key)

        member x.setHotKey key value =
            if key.StartsWith("tag:",StringComparison.Ordinal) then tags.SetKey (key.Substring(4)) value else
            match Commands.byShortcut key with
            | None -> false
            | Some command ->
                let shortcut = HotKeyShortcut(HotKeyControlCode=int16(value))
                let registered = hotKeyManager.register key (shortcut.RegisterHotKeyModifierFlags,shortcut.RegisterHotKeyVirtualKeyCode) (this.runCommand command)
                if registered then
                    (settingsManager :> ISettings).setHotKey key value
                    if key="numberLeader" && not settingsManager.settings.enableNumberLeader then hotKeyManager.unregister key
                registered

        member x.newTab hwnd = this.openNewTab hwnd
        member x.activateWindow hwnd = this.activateWindow hwnd

        member x.llMouse = llMouseEvent.Publish

        member x.windowCandidates target =
            let nameOverride hwnd = windowNameOverride.tryFind(hwnd).bind(id)
            let liveGroups = this.desktop.groups.list
            let groups = liveGroups |> List.map(fun group -> group.windows.list)
            let eligible =
                match target with
                | None -> fun _ -> true
                | Some strip ->
                    let grouped = groups |> List.concat |> Set.ofList
                    let own = liveGroups |> List.tryFind(fun group -> group.hwnd=strip)
                    fun hwnd -> own |> Option.exists(fun group ->
                        not (group.windows.contains((=) hwnd)) && (grouped.Contains hwnd || Services.filter.isTabbableWindow hwnd))
            TabSearch.tabs nameOverride (WinUserApi.GetForegroundWindow()) groups
            |> List.filter(fun entry -> entry.desktop="" && eligible entry.hwnd)
            |> fun entries -> if target.IsSome then entries else List.sortBy(fun entry -> entry.recency) entries
            |> List.map(fun entry -> entry.hwnd,entry.title,entry.program)

        member x.switchGroupWindows hwnd = this.switchGroupWindows hwnd
        member x.toggleSearch scope = this.togglePalette scope
        member x.saveGroupTemplate hwnd =
            if hwnd=IntPtr.Zero then
                tabSearchCell.value |> Option.iter(fun search -> search.Close())
                this.openPalette(Some GroupScope,saveTemplate=true).Show()
            else groupTemplates.Save hwnd
        member x.openGroupTemplate id = GroupTemplates.list() |> List.tryFind(fun template -> template.id=id) |> Option.iter launches.Open
        member x.editGroupTemplate id = GroupTemplates.list() |> List.tryFind(fun template -> template.id=id) |> Option.iter groupTemplates.Edit
        member x.saveWorkspace() = this.saveWorkspace()
        member x.restoreWorkspace() = this.restoreWorkspace()
        member x.restoreWorkspaceNamed name = this.restoreWorkspaceNamed name
        member x.windowShortcuts() = this.windowShortcuts()
        // By program and name: every key of windows with that name gives way to this one.
        member x.setWindowShortcut shortcut =
            let old = this.windowShortcuts() |> List.filter(fun other -> WindowShortcuts.same other shortcut || (shortcut.code<>0 && other.code=shortcut.code))
            this.replaceWindowShortcuts (old |> List.map(fun other -> other,this.boundWindow other))
                                        (if shortcut.code=0 then [] else [shortcut,None])
        member x.customCommands() = this.customCommands()
        member x.saveCustomCommand command = this.saveCustomCommand command
        member x.deleteCustomCommand id = this.deleteCustomCommand id
        member x.groupShortcuts() = this.groupShortcuts()
        member x.setGroupShortcut shortcut =
            let old = this.groupShortcuts() |> List.filter(fun other -> GroupShortcuts.same other shortcut || (shortcut.code<>0 && other.code=shortcut.code))
            this.replaceGroupShortcuts (old |> List.map(fun other -> other,this.boundGroup other))
                                       (if shortcut.code=0 then [] else [shortcut,None])
        member x.shortcutHolder code =
            if code=0 then None
            else
                this.windowShortcutHolder(code)
                |> Option.orElseWith(fun () -> this.groupShortcutHolder(code))
                |> Option.orElseWith(fun () -> this.customCommandHolder(code))
                |> Option.orElseWith(fun () -> tags.Holder code)

        // As a tab dragged out onto the desktop: marked as dropped, it starts a group by hand when
        // the next scan finds it on its own.
        member _.moveTabTargets windows =
            Commands.moveTabChoices windows
            |> List.map(fun choice -> choice.label,choice.windows,(fun () -> choice.run() |> ignore))
        member x.detachTab hwnd =
            this.desktop.groups.tryFind(fun group -> group.windows.contains((=)hwnd)) |> Option.iter(fun group ->
                if (group :?> GroupInfo).isTemporaryTab hwnd then
                    group.removeWindow hwnd
                    refreshQueue.RequestAll()
                elif group.windows.count>1 then
                    isDroppedAndAwaitingGrouping.map(fun s -> s.add hwnd)
                    group.removeWindow hwnd
                    refreshQueue.RequestAll())
        member x.editGroups hwnd = this.editGroups hwnd

    interface IDesktopNotification with
        member x.dragDrop(hwnd) =
            droppedTabs.Add hwnd |> ignore
            isDroppedAndAwaitingGrouping.map <| fun s -> s.add hwnd

        member x.dragEnd(stayedInStrip) =
            if mergeAfterDrag then
                mergeAfterDrag <- false
                mergeSoon.Request()
            if stayedInStrip then
                // Only windows reported during the drag need discovery. Silent closes can still leave hooks.
                this.forgetClosedWindows()
                refreshQueue.Resume()
                this.exitIfNeeded()
            else this.refresh()
            

    member this.initializePlugins(plugins:List2<IPlugin>) =
        let dispatcher = InvokerService.invoker :> IDispatcher
        Services.register(DispatchedBatchMove(dispatcher,fun (batch,target,pt) ->
                this.desktop.groups.tryFind(fun g -> g.hwnd=batch.source) |> Option.iter(fun source ->
                    let members = batch.members |> List.filter(fun h -> WinUserApi.IsWindow h && source.windows.contains((=) h))
                    if not members.IsEmpty then
                        let strip,order = match target with Some(h,order) -> Some h,order | None -> None,members
                        let deferSplit = strip.IsNone && batch.split.IsSome
                        let step = {group=strip; tabs=order; appArrivals=Set.empty; stackChange=None; joining=(if strip=Some batch.source then [] else members); reorder=true; parkedLayouts=None; layout=(if strip=Some batch.source || deferSplit then None else batch.split |> Option.map Split)}
                        GroupEditorApply.drop step batch.stacks batch.memberDrag.IsSome (fun outcome ->
                            let (Tab grabbed) = batch.grabbed.tab
                            if strip.IsNone && not(List.contains grabbed outcome.skipped) then
                                this.desktop.groups.tryFind(fun g -> g.windows.contains((=) grabbed))
                                |> Option.iter(fun g ->
                                    let target = g :?> GroupInfo
                                    target.invokeGroup(fun () ->
                                        if not target.isExited then Services.get<TabStripDecorator>().landBatch(batch.grabbed,pt,?split=batch.split,?splitFrame=batch.frame)))))) :> IBatchMove)
        Services.register(DispatchedProgram(this, dispatcher) :> IProgram)
        Services.register(DispatchedFilterService(FilterService(), dispatcher) :> IFilterService)
        this.holdHotKeys()
        Services.register(DispatchedManagerView(ManagerViewService(), dispatcher) :> IManagerView)
        TabTitleColors.manage <- fun hwnd -> dispatcher.Post(fun () -> TitleColorRulesWindow.show hwnd)
        Services.register<ITabThemeActions>(
            { new ITabThemeActions with
                member _.Run action =
                    dispatcher.Post(fun () -> TabThemeWindows.show null Services.settings action) })
        // Not dispatched: it builds its drop-down on the group thread that opens it.
        Services.register(WebsiteIconPicker() :> IWebsiteIconPicker)
        Services.register(EmojiPicker() :> IEmojiPicker)
        Services.register(SplitPanePicker() :> ISplitPanePicker)
        Services.register(SplitPanePicker() :> IWindowClosePicker)
        Services.register<IWindowSwitcher>(
            { new IWindowSwitcher with
                member _.OpenForMouse() =
                    dispatcher.Post(fun () ->
                        if initialDiscoveryComplete && not inShutdown.value then
                            // A gesture can use the switcher without replacing normal Alt+Tab.
                            let temporary = taskSwitchCell.value.IsNone
                            if temporary then this.updateTaskSwitcher(box true)
                            taskSwitchCell.value.iter(fun controller ->
                                if controller.OpenForMouse().IsNone && temporary then
                                    this.updateTaskSwitcher(box false))) })
        SettingsAlert.install()
        plugins.iter(fun plugin ->
            match plugin with
            | :? IDisposable as resource -> lifetime.Own(resource) |> ignore
            | _ -> ())
        StartupPlugins.initialize plugins.list (fun () ->
            this.refresh()
            initialDiscoveryComplete <- true
            pendingCustomizationCleanup |> Option.iter(fun cleanup ->
                invoker.asyncInvoke(fun () ->
                    if not inShutdown.value then
                        let root = settingsManager.settingsJson
                        if WindowCustomizations.cleanup root cleanup then settingsManager.settingsJson <- root))
            // The Support page's charts: nothing is read in the background until they are switched on.
            let recordResources (on:obj) =
                ResourceMonitor.record (unbox<bool> on) (fun () ->
                    let groups = Services.desktop.groups
                    groups.count,groups.collect(fun group -> group.windows).count)
            recordResources (Services.settings.getValue("recordResources"))
            lifetime.Own(Services.settings.notifyValue "recordResources" recordResources) |> ignore
            lifetime.Own({ new IDisposable with member _.Dispose() = recordResources (box false) }) |> ignore
            if not trailed.IsEmpty then rememberSoon.Request()
            settleTimer.Tick.Add(fun _ -> this.settleTick())
            if settling.Count>0 then settleTimer.Start()
            Services.desktop.groupChanged.Add this.onGroupChanged
            Services.desktop.groupExited.Add(fun group -> if sessionMembers.Remove group.hwnd then sessionSoon.Request())
            this.updateTaskSwitcher(Services.settings.getValue("replaceAltTab"))
            this.restoreSessionAtStart()
            startupRequest |> Option.iter(fun request -> this.execute request |> ignore)
            // Later command lines reach this copy here; each is done on the main thread.
            lifetime.Own(new CommandServer(CommandPipe.name,fun argv -> dispatcher.Send(fun () -> this.execute (CommandLine.parse argv)))) |> ignore
            Microsoft.Win32.SystemEvents.SessionEnding.Add(fun _ ->
                if not sessionEnding then
                    sessionEnding <- true
                    sessionSoon.Cancel()
                    if this.sessionMode<>"Off" && sessionReady then
                        try
                            sessions.saveSessionNow()
                            settingsManager.Flush() |> ignore
                        with error -> Diagnostics.Trace.TraceWarning("Session save failed: {0}",error.Message)))

    /// Opt-in timing observes the main queue and group placement without injecting user input.
    member private this.measureStartup() =
        use own = Diagnostics.Process.GetCurrentProcess()
        let elapsedAtStart = (DateTime.UtcNow-own.StartTime.ToUniversalTime()).TotalMilliseconds
        let clock = Diagnostics.Stopwatch.StartNew()
        let timer = lifetime.Own(new Timer(Interval=20))
        let mutable first = true
        let mutable previous = 0.0
        let mutable longest = 0.0
        let mutable checking = false
        let mutable passes = 0
        let mutable stopped = false
        let finish ready =
            if not stopped then
                stopped <- true
                timer.Stop()
                StartupTrace.metric (if ready then "startup.readyMs" else "startup.timeoutMs") (elapsedAtStart+clock.Elapsed.TotalMilliseconds)
                StartupTrace.metric "startup.maxMainGapMs" longest
                StartupTrace.metric "startup.windows" (float(this.desktop.groups.collect(fun group -> group.windows).count))
                StartupTrace.metric "startup.groups" (float this.desktop.groups.count)
        timer.Tick.Add(fun _ ->
            let now = clock.Elapsed.TotalMilliseconds
            if first && startupInputReady then
                first <- false
                StartupTrace.metric "startup.interactiveMs" (elapsedAtStart+now)
            elif not first then
                let gap = now-previous
                longest <- max longest gap
                if gap>100.0 then StartupTrace.metric "startup.mainGapMs" gap
            previous <- now
            if elapsedAtStart+now>14000.0 then finish false
            elif startupInputReady && initialDiscoveryComplete && not checking && not stopped then
                checking <- true
                let signature() = this.desktop.groups.list |> List.map(fun group -> group.hwnd,group.windows.list) |> List.sortBy fst
                let before = signature()
                let groups = this.desktop.groups.list
                let mutable remaining = groups.Length
                let mutable idle = awaitingDesktop.Count=0 && settling.Count=0 && not this.desktop.isDragging
                let complete() =
                    checking <- false
                    if idle && before=signature() then passes <- passes+1 else passes <- 0
                    if passes>=3 then finish true
                if remaining=0 then complete()
                for group in groups do
                    let expected = group.windows.count
                    let info = group :?> GroupInfo
                    info.invokeGroup(fun () ->
                        let ready = not info.isExited && info.group.windows.count=expected && info.group.isPlacementIdle
                        invoker.asyncInvoke(fun () ->
                            idle <- idle && ready
                            remaining <- remaining-1
                            if remaining=0 && not stopped then complete())))
        timer.Start()

    member _.createInputPlugin() =
        new InputManagerPlugin(Set2(List2([WindowMessages.WM_MOUSEWHEEL])),inputDesktop.keyboardGroup)

    member this.run(plugins:List2<IPlugin>) =
        if StartupTrace.enabled then this.measureStartup()
        this.initializePlugins plugins
        startupInputReady <- true
        Application.Run()

module Bootstrap =
    [<STAThread; EntryPoint>]
    let main argv =
        Dpi.enableWinFormsRescaling()
        ThemeService.moveSystemEventsOffMainThread()
        ColorPicker.show <- ColorPickerPopup.show
        TabTitleColors.promptPart <- TitleColorPrompt.show
        BorderEditor.show <- BorderEditorPopup.show
        BorderEditor.showGlobal <- BorderEditorPopup.showGlobal
        Application.SetCompatibleTextRenderingDefault(false)
        use logger = new ExceptionHandlerPlugin()
        (logger :> IPlugin).init()
        let request = CommandLine.parse argv
        let useConsoleLanguage() =
            SettingsPaths.resolve Diagnostics.Debugger.IsAttached |> CommandLine.savedLanguage |> Localization.setPreference
        try
            match request with
            | _ when argv.Length=2 && argv.[0]="--show-update-success" && UpdateDialog.validVersion argv.[1] ->
                Application.EnableVisualStyles()
                use settings = new Settings(false)
                Localization.setPreference settings.settings.language
                use notice = new NoticeWindow()
                use context = new ApplicationContext()
                notice.VisibleChanged.Add(fun _ -> if not notice.Visible then context.ExitThread())
                notice.show(tr Strings.Updates.title,String.Format(tr Strings.Updates.installed,"v"+argv.[1]),NoticeKind.Info)
                Application.Run(context)
                0
            | Help ->
                useConsoleLanguage()
                ConsoleOutput.write (CommandLine.usage())
                0
            // What was wrong, briefly, rather than the whole help.
            | Invalid given ->
                useConsoleLanguage()
                ConsoleOutput.write (CommandLine.invalid given)
                2
            | ListCommands ->
                useConsoleLanguage()
                ConsoleOutput.write (CommandLine.listing())
                0
            | ListWorkspaces ->
                match CommandPipe.send CommandPipe.name argv 3000 with
                | Some(Result.Ok text) -> (if text<>"" then ConsoleOutput.write text); 0
                | Some(Result.Error text) -> ConsoleOutput.write text; 1
                | None ->
                    let text = CommandLine.savedWorkspaces Diagnostics.Debugger.IsAttached
                    if text<>"" then ConsoleOutput.write text
                    0
            | _ ->
            use instance = new SingleInstance("BemoSoftware.WindowTabs")
            // Starting WindowTabs again replaces the running copy, whichever build or folder either
            // came from: the running one exits as from its tray menu, and this one takes over.
            use replaceRequest = new Threading.EventWaitHandle(false,Threading.EventResetMode.AutoReset,"BemoSoftware.WindowTabs.Replace")
            // A restart (after importing settings) waits for the previous instance to exit.
            let wait = if request=Restart then 10000 else 0
            // A command line with something to do goes to the running copy, which stays.
            let forwarded = match request with RunCommand _ | RestoreWorkspace _ | StartGroup _ -> true | _ -> false
            if forwarded && not (instance.TryAcquire(0)) then
                match CommandPipe.send CommandPipe.name argv 3000 with
                | Some(Result.Ok text) -> (if text<>"" then ConsoleOutput.write text); 0
                | Some(Result.Error text) -> ConsoleOutput.write text; 1
                | None ->
                    useConsoleLanguage()
                    ConsoleOutput.write (tr Strings.CommandLine.notListening)
                    1
            else
            // Only a copy that does not exit in time is reported as already running.
            let acquired = instance.TryAcquire(wait) || (replaceRequest.Set() && instance.TryAcquire(15000))
            if not acquired then
                useConsoleLanguage()
                Alert.showSystem AlertKind.Info "WindowTabs" (tr Strings.Messages.alreadyRunning)
                0
            else
                // Only the instance that runs the desktop should train the profile.
                let settingsPath,_ = SettingsPaths.resolve Diagnostics.Debugger.IsAttached
                StartupProfile.start (Path.GetDirectoryName settingsPath)
                Application.EnableVisualStyles()
                // As under a debugger: WinForms then refuses a control touched from a thread not its
                // own, so a run outside the debugger can find what the debugger would stop at.
                if Environment.GetEnvironmentVariable("WINDOWTABS_CHECK_THREADS")="1" then Control.CheckForIllegalCrossThreadCalls <- true
                use lifetime = new LifetimeScope(fun error -> logger.log "Shutdown" error)
                OS().windowsInZorder.iter WindowGroupToken.recoverAfterRestart
                let program = StartupTrace.measure "program.initialize" (fun () -> Program(lifetime))
                if forwarded then program.queueRequest request
                program.claimRunAtStartup()
                // Its own request was taken by the instance it replaced, or none was made.
                replaceRequest.Reset() |> ignore
                // The invoker is per thread: the main thread's, taken here, not the pool thread's.
                let mainThread = InvokerService.invoker
                let replaced = Threading.ThreadPool.RegisterWaitForSingleObject(replaceRequest,
                                   Threading.WaitOrTimerCallback(fun _ _ ->
                                       mainThread.asyncInvoke(fun () -> Services.program.shutdown())),null,-1,true)
                try
                    program.run(List2<IPlugin>([
                        program.createInputPlugin() :> IPlugin
                        new NotifyIconPlugin() :> IPlugin ]))
                finally replaced.Unregister(null) |> ignore
                0
        with error ->
            logger.log "Startup/runtime" error
            Alert.showSystem AlertKind.Error (tr Strings.Messages.couldNotContinue) error.Message
            1
