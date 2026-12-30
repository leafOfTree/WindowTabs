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

[<System.Runtime.InteropServices.DllImport("kernel32.dll")>]
extern nativeint GetConsoleWindow()

let check condition message = if not condition then failwith message
let pumpUntil description predicate =
    let timeoutMs = if TestInit.isCoverage then 30000L else 15000L
    let clock = Diagnostics.Stopwatch.StartNew()
    let mutable satisfied = predicate()
    while not satisfied && clock.ElapsedMilliseconds<timeoutMs do
        Application.DoEvents()
        Thread.Sleep(5)
        satisfied <- predicate()
    check satisfied description

let cached moduleName name =
    let kind = typeof<WindowGroup>.Assembly.GetType("Bemo."+moduleName)
    kind.GetProperty(name,Reflection.BindingFlags.Static ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public).GetValue(null)

/// The restored strip has apps A, B, A. Open more B windows and then detach both.
let checkAutoJoin (program:Program.Program) (handles:ResizeArray<IntPtr>) (children:Collections.Generic.Dictionary<int,Diagnostics.Process>)
                  (path:string) (mixed:IGroup) =
    let api = program :> IProgram
    api.setAutoGroupingEnabled path true
    let before = mixed.windows.list
    // The hidden test desktop has no Explorer. Give only these HWNDs a confirmed desktop.
    let desktops = cached "VirtualDesktop" "lastDesktop" :?> Collections.Concurrent.ConcurrentDictionary<IntPtr,Guid>
    let desktop = VirtualDesktop.groupingDesktopId before.[1] |> Option.defaultWith Guid.NewGuid
    for hwnd in before do desktops.[hwnd] <- desktop
    let openWindow() =
        let child = Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(path,UseShellExecute=false,CreateNoWindow=true))
        children.Add(child.Id,child)
        let mutable hwnd = IntPtr.Zero
        pumpUntil "Auto-group child did not open" (fun () ->
            OS().windowsInZorder.list |> List.tryFind(fun window ->
                window.pid.pid=child.Id && window.text="WindowTabs template child middle")
            |> Option.iter(fun window -> hwnd <- window.hwnd)
            hwnd<>IntPtr.Zero)
        desktops.[hwnd] <- desktop
        hwnd
    let join hwnd =
        handles.Add hwnd
        let window = OS().windowFromHwnd hwnd
        program.ensureWindowIsSubscribed window
        program.addWindowToGroup window
    let first,second = openWindow(),openWindow()
    join first
    join second
    pumpUntil "Successive arrivals did not follow the matching tab in strip order" (fun () ->
        mixed.windows.list=[before.[0];before.[1];first;second;before.[2]])
    program.rememberGroups()
    let members = api.handMadeGroups() |> List.collect(fun (_,_,members) -> members)
    for hwnd in [first;second] do
        check (members |> List.exists(fun (app,_,window,status) ->
            window=hwnd && app=path && status=GroupRestoreStatus.SharedTitle))
            "A shared title replaced a live executable path with its uppercase matching key"
    let owner hwnd = Services.desktop.groups.list |> List.tryFind(fun group -> group.windows.contains((=) hwnd))
    let detach hwnd =
        api.detachTab hwnd
        pumpUntil "A detached window did not stay separate" (fun () ->
            owner hwnd |> Option.exists(fun group -> group.hwnd<>mixed.hwnd && group.windows.list=[hwnd] && (group :?> GroupInfo).group.isManual))
    detach second
    detach first
    program.refresh()
    let next = openWindow()
    // Deliver the foreground events in the opposite order to the actual stacking order.
    let ranks = OS().windowZorders
    let front,recent = if ranks.find first < ranks.find second then first,second else second,first
    let activate hwnd = program.receive(Program.ProgramInput.WinEvent(hwnd,WinEvent.EVENT_SYSTEM_FOREGROUND))
    activate front
    activate recent
    let single = (owner recent).Value
    handles.Add next
    program.updateChangedWindows [|next|]
    pumpUntil "The most recently activated detached window did not start the automatic group" (fun () ->
        single.windows.list=[recent;next] && not (single :?> GroupInfo).group.isManual &&
        WindowGroupToken.read next=Some (single :?> GroupInfo).group.groupToken && not (WindowGroupToken.madeByHand recent))
    let later = openWindow()
    activate front
    join later
    pumpUntil "A later activation displaced the existing automatic group" (fun () ->
        single.windows.list=[recent;next;later] && WindowGroupToken.read later=Some (single :?> GroupInfo).group.groupToken)
    check ((owner front).Value.windows.list=[front] && ((owner front).Value :?> GroupInfo).group.isManual)
          "The other detached tab lost its independence"
    check (mixed.windows.list=before && (mixed :?> GroupInfo).group.isManual)
          "Starting a new automatic group changed the original manual group"
    printfn "PASS: automatic arrivals followed the matching app, then the most recently used detached tab started its own group."

let rememberedGroupUpdates() =
    let m title = { app="APP.EXE"; title=title }
    let now = DateTime.UtcNow
    let saved = [{ id=1; seen=now.AddDays(-1.0); members=[m "a";m "b";m "c"]; paths=Map.empty; color="palette:2" }
                 { id=2; seen=now.AddDays(-40.0); members=[m "x";m "y"]; paths=Map.empty; color="" }]
    // "a" is open in group 1, "b" was dragged into group 3 with "d", "c" has closed.
    let next = RememberedGroups.update now [1,[m "a"];3,[m "b";m "d"]] [] saved
    let find id = next |> List.tryFind(fun group -> group.id=id) |> Option.map(fun group -> group.members)
    check (find 1 = Some [m "a";m "c"]) "A remembered group lost a closed window or kept one that moved"
    check (find 3 = Some [m "b";m "d"]) "A group in view was not remembered"
    check (find 2).IsNone "A group not seen for over a month was kept"
    // A window regrouped by a rule or auto grouping leaves the group it was dragged into.
    let regrouped = RememberedGroups.update now [] [m "d"] next
    check ((regrouped |> List.tryFind(fun group -> group.id=3)).IsNone) "A window regrouped by rule stayed in its hand-made group"
    let alone = RememberedGroups.update now [4,[m "a"]] [] next
    check ((alone |> List.tryFind(fun group -> group.id=1)).IsNone) "A group left with one window was kept"
    check (RememberedGroups.find next (m "c") = Some 1 && RememberedGroups.find next (m "z") = None) "A remembered window was not found by its title"
    // Where each program last ran is kept, saved and read back, so a closed window keeps its icon;
    // a program no longer in the group is dropped.
    let located = RememberedGroups.withPaths [1,[@"C:\Apps\App.exe";@"C:\Other\Other.exe"]] next
    let paths id = (located |> List.find(fun group -> group.id=id)).paths
    check (paths 1 = Map.ofList ["APP.EXE",@"C:\Apps\App.exe"] && paths 3 = Map.empty) "A group did not keep where its programs ran"
    let reread = RememberedGroups.read (RememberedGroups.write located)
    check (reread = located) "Where a group's programs ran was not saved and read back"
    // A group's colour stays with it as its windows come and go, is saved and read back, and
    // the colour chosen this run replaces it, or takes it away; a record from before has none.
    let color id (groups:RememberedGroup list) = (groups |> List.find(fun group -> group.id=id)).color
    check (color 1 next="palette:2" && color 3 next="") "A remembered group lost its colour, or a new group got one"
    check (color 1 reread="palette:2") "A group's colour was not saved and read back"
    let recolored = RememberedGroups.withColors [1,"";3,"#112233"] located
    check (color 1 recolored="" && color 3 recolored="#112233") "The colour chosen this run did not replace the group's"
    let uncolored = RememberedGroups.write located
    for group in uncolored do (group :?> JObject).Remove("color") |> ignore
    check (RememberedGroups.read uncolored |> List.forall(fun group -> group.color="")) "A record from before group colours read a colour"
    // Groups saved with every title their windows had are cut back once to the windows open; a
    // group saved since is not.
    check (RememberedGroups.trailed (RememberedGroups.write located) = Set.empty) "A group saved by its last titles was taken for one with a trail"
    let legacy = RememberedGroups.write located
    for group in legacy do (group :?> JObject).Remove("lastTitles") |> ignore
    check (RememberedGroups.trailed legacy = Set.ofList [1;3]) "A group saved with a trail of titles was not found"
    let saved = [{ id=1; seen=now; members=[m "a";m "x";m "c"]; paths=Map.empty; color="" }
                 { id=3; seen=now; members=[m "y";m "z"]; paths=Map.empty; color="" }
                 { id=4; seen=now; members=[m "b";m "w"]; paths=Map.empty; color="" }]
    let cut = RememberedGroups.dropClosed (Set.ofList [1]) (Set.ofList [m "a";m "c";m "b"]) saved
    check (cut |> List.map(fun group -> group.id,group.members) = [1,[m "a";m "c"];3,[m "y";m "z"];4,[m "b";m "w"]])
          "Cutting back a trailed group kept a closed title, or touched another group"
    check (RememberedGroups.dropClosed (Set.ofList [3]) (Set.ofList [m "y"]) cut |> List.forall(fun group -> group.id<>3))
          "A trailed group left with one open window was kept"
    check (RememberedGroups.shared [m "a";m "b";m "a";{ app="OTHER.EXE"; title="b" }] = [m "a"]) "Titles two windows had at once were not found"
    check (RememberedGroups.without (Set.ofList [m "a";m "x"]) saved |> List.map(fun group -> group.id) = [3;4]) "A shared title was kept, or its group kept with one window"
    // A window closed by hand leaves its group once Windows has had time to say it is signing out.
    let closedAt = now.AddSeconds(-1.0)
    let due,waiting = RememberedGroups.dueClosed now [m "a",now-RememberedGroups.closeGrace;m "b",closedAt]
    check (due=[m "a",now-RememberedGroups.closeGrace] && waiting=[m "b",closedAt]) "A window closed by hand left its group at once, or never"
    check (RememberedGroups.readShared (RememberedGroups.writeShared [m "a";m "b"]) = [m "a";m "b"]) "Shared titles were not saved and read back"
    let moved = RememberedGroups.update now [1,[{ app="NEW.EXE"; title="n" };{ app="NEW.EXE"; title="o" }]] [m "a";m "c"] located
    check ((moved |> List.find(fun group -> group.id=1)).paths = Map.empty) "A group kept the path of a program it no longer has"
    // The taskbar picture of a group made by hand goes once the group is neither remembered nor
    // open; named groups' and apps' pictures stay.
    let icons = Map.ofList ["hand:1","a.ico";"hand:9","b.ico";"hand:x","c.ico";"rule:g","d.ico";"app:APP.EXE","e.ico"]
    check (RememberedGroups.keptIcons (Set.ofList [1;3]) icons = Map.ofList ["hand:1","a.ico";"rule:g","d.ico";"app:APP.EXE","e.ico"])
          "A taken-apart group's taskbar picture was kept, or another picture was dropped"

let groupingPriority() =
    let unexpected() = failwith "A lower-priority source consumed the window"
    let none() = None
    let choose dropped requested restored rule automatic : Program.GroupingPolicy.Source * int option =
        Program.GroupingPolicy.choose dropped requested (fun () -> false) restored rule automatic
    let pending = Program.GroupingPolicy.choose false none (fun () -> true) unexpected unexpected unexpected
    check (pending = (Program.GroupingPolicy.PendingFolder,(None:int option)))
        "An unresolved Explorer launch reached restoration, rules or automatic grouping"
    check (choose true unexpected unexpected unexpected unexpected = (Program.GroupingPolicy.Dropped,None))
        "An explicit drop lost priority"
    check (choose false (fun () -> Some 10) unexpected unexpected unexpected = (Program.GroupingPolicy.Requested,Some 10))
        "A requested placement lost to restoration"
    check (choose false none (fun () -> Some(42,None)) unexpected unexpected = (Program.GroupingPolicy.Restored 42,None))
        "A saved group with no live target fell through to a rule"
    check (choose false none none (fun () -> Some("work",None)) unexpected = (Program.GroupingPolicy.Rule "work",None))
        "A rule without a live group fell through to automatic grouping"
    check (choose false none none none (fun () -> Some(Some 10)) = (Program.GroupingPolicy.Automatic,Some 10))
        "An automatic target was ignored"
    check (choose false none none none none = (Program.GroupingPolicy.Independent,None))
        "An unclaimed window did not stay independent"

let main() =
    groupingPriority()
    rememberedGroupUpdates()
    // Exercise production initialization and the settings editor through its posted adapter.
    // Own-process fixture HWNDs are explicitly whitelisted instead of inspecting user apps.
    let runtimeDirectory = Path.Combine(__SOURCE_DIRECTORY__,"Debug","runtime-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(runtimeDirectory) |> ignore
    let previousDirectory = Environment.CurrentDirectory
    Environment.CurrentDirectory <- runtimeDirectory
    try
        let runtimeSettings = new Settings(true,saveDelay=0)
        let api = runtimeSettings :> ISettings
        api.setValue("replaceAltTab",box false)
        api.setValue("enableTabbingByDefault",box false)
        api.setValue("combineIconsInTaskbar",box false)
        api.setValue("autoHideMode",box "Never")
        let path = Diagnostics.Process.GetCurrentProcess().MainModule.FileName
        api.setValue("includedPaths",box(Set2(List2([path]))))
        // Groups remembered from windows that have since closed.
        let app = AppIdentity.key path
        let rememberedTitles = ["Remembered A";"Remembered B";"Remembered C"]
        runtimeSettings.rememberedGroups <-
            [{ id=5151; seen=DateTime.UtcNow; members=rememberedTitles |> List.map(fun title -> { app=app; title=title }); paths=Map.empty; color="" }]
        check ((runtimeSettings.rememberedGroups |> List.map(fun group -> group.id)) = [5151]) "Remembered groups were not kept in the settings"
        use lifetime = new LifetimeScope(fun error -> raise error)
        let mergeReads = Collections.Concurrent.ConcurrentDictionary<IntPtr,int>()
        let recoveredDesktop = Guid.NewGuid()
        let readDesktop hwnd =
            if mergeReads.ContainsKey hwnd then
                let count = mergeReads.AddOrUpdate(hwnd,1,fun _ n -> n+1)
                if count<=3 then None else Some recoveredDesktop
            else VirtualDesktop.readMergeDesktop hwnd
        let program = Program.Program(lifetime,settings=runtimeSettings,readMergeDesktop=readDesktop)
        // From the command line, a command that has nothing to act on for the window in front says
        // so, rather than doing nothing or offering choices that do nothing; no group exists yet.
        let closeTab = (Commands.find "close-tab").Value
        match program.execute(RunCommand("close-tab",None)) with
        | Result.Error text -> check (text=tr (Strings.CommandLine.unavailable (tr closeTab.text.caption))) (sprintf "The command line said %s" text)
        | Result.Ok _ -> failwith "The command line ran a tab command with no tab in front"
        match program.execute(RunCommand("tab-color",Some "Blue")) with
        | Result.Error _ -> ()
        | Result.Ok _ -> failwith "The command line chose a tab colour with no tab in front"
        match program.execute(RunCommand("no-such-command",None)) with
        | Result.Error text -> check (text=tr (Strings.CommandLine.unknownCommand "no-such-command")) (sprintf "An unknown command said %s" text)
        | Result.Ok _ -> failwith "The command line took a command that does not exist"
        // A key given to a window from the window search is kept, also while a box records keys,
        // as the search's own box does when it sets one.
        let programApi = program :> IProgram
        let exePath = Diagnostics.Process.GetCurrentProcess().MainModule.FileName
        for recording in [false;true] do
            let title = sprintf "Window key probe %b" recording
            let code = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| (if recording then Keys.F11 else Keys.F10))
            if recording then ShortcutRecording.start()
            let taken = programApi.setWindowShortcut { path=exePath; title=title; code=code }
            if recording then ShortcutRecording.stop()
            check taken (sprintf "A window key was refused (recording %b)" recording)
            check (programApi.windowShortcuts() |> List.exists(fun shortcut -> shortcut.title=title && shortcut.code=code)) (sprintf "A window key was not kept (recording %b)" recording)
            check (string (runtimeSettings :> ISettings).root.["windowShortcuts"] |> fun text -> text.Contains title) (sprintf "A window key was not written (recording %b)" recording)
            programApi.setWindowShortcut { path=exePath; title=title; code=0 } |> ignore
        // And as a user gives one: the window search, Alt+Enter on a window, then a key.
        do
            let title = "Window key target"
            use target = new Form(Text=title,StartPosition=FormStartPosition.Manual,Location=Drawing.Point(-20000,-20000))
            target.Show()
            Application.DoEvents()
            program.togglePalette None
            let cellField = typeof<Program.Program>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic) |> Array.find(fun field -> field.Name.StartsWith "tabSearchCell")
            let cell = cellField.GetValue(program)
            let search = (cell.GetType().GetProperty("value").GetValue(cell) :?> TabSearchForm option).Value
            search.Query <- title
            Application.DoEvents()
            check ((search.Selected |> Option.map(fun entry -> entry.title))=Some title) (sprintf "The window search did not list %s" title)
            search.BeginAssign()
            let editor = match search.ShortcutEditor with Some editor -> editor | None -> failwith "Alt+Enter on a window opened no key box"
            let code = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F9)
            let mutable message = Message()
            let processKey = editor.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
            processKey.Invoke(editor,[|box message;box (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F9)|]) |> ignore
            Application.DoEvents()
            let kept = programApi.windowShortcuts() |> List.exists(fun shortcut -> shortcut.title=title && shortcut.code=code)
            let said = editor.Message
            search.Close()
            programApi.setWindowShortcut { path=exePath; title=title; code=0 } |> ignore
            check kept (sprintf "A key given in the window search was not kept; the box said %A" said)
        let scansBefore,_,_ = RuntimeMetrics.snapshot()
        let input = {new IStartupInputPlugin with
                        member _.init() =
                            let scans,_,_ = RuntimeMetrics.snapshot()
                            check (scans>scansBefore) "Production startup installed input hooks before its queued discovery ran"} :> IPlugin
        // Bootstrap constructs the actual input plugin before initializePlugins registers IProgram.
        let keyboard = program.createInputPlugin()
        program.initializePlugins(List2([input; keyboard :> IPlugin]))
        check (KeyboardHooks.synchronize(fun () -> Thread.CurrentThread)<>Thread.CurrentThread)
              "Startup did not give the keyboard hooks their own message loop"
        // Another app's window that closes with no word from the shell, as one in a group with
        // combined taskbar icons does (the test desktop has no shell at all), has its event hooks
        // let go: at its next event, or else at the next full scan. They were kept for good.
        do
            let others = ResizeArray<Diagnostics.Process>()
            let otherAppWindow () =
                let title = "Watched window " + Guid.NewGuid().ToString("N")
                let script = "Add-Type -AssemblyName System.Windows.Forms; $f=New-Object Windows.Forms.Form; $f.Text='" + title +
                             "'; $f.StartPosition='Manual'; $f.Location=New-Object Drawing.Point(-20000,-20000); [Windows.Forms.Application]::Run($f)"
                let other = Diagnostics.Process.Start(Diagnostics.ProcessStartInfo("powershell.exe","-NoProfile -NonInteractive -Command \"" + script + "\"",
                                                                                   UseShellExecute=false,CreateNoWindow=true))
                others.Add other
                let started = Diagnostics.Stopwatch.StartNew()
                let mutable hwnd = IntPtr.Zero
                while hwnd=IntPtr.Zero && started.ElapsedMilliseconds<30000L do
                    Application.DoEvents()
                    Thread.Sleep(50)
                    other.Refresh()
                    if other.MainWindowTitle=title then hwnd <- other.MainWindowHandle
                check (hwnd<>IntPtr.Zero) (sprintf "Another app's window did not open: exited=%b title=%A" other.HasExited other.MainWindowTitle)
                other,hwnd
            let close (other:Diagnostics.Process,hwnd) =
                other.Kill()
                other.WaitForExit()
                pumpUntil "Another app's window did not close" (fun () -> not (WinUserApi.IsWindow hwnd))
            try
                let before = program.watchedWindowCount
                let first = otherAppWindow ()
                program.updateChangedWindows [|snd first|]
                check (program.watchedWindowCount=before+1) "Another app's window was not watched"
                let hwnd = snd first
                let parked = Pt(15000,15000)
                OffScreenHiding.mark hwnd parked
                use picture = new Drawing.Bitmap(24,24)
                MagicPreviewCache.save hwnd (MagicPreviewCache.identity hwnd) picture
                ImgHelper.knownWindowIcon (OS().windowFromHwnd hwnd) |> Option.iter(fun image -> image.Dispose())
                // Reading through the normal preview API would prune the cache and hide a leak.
                let hasPreview() =
                    cached "MagicPreviewCache" "entries" :?> (IntPtr * (int*int) * DateTime * Drawing.Bitmap) list
                    |> List.exists(fun (h,_,_,_) -> h=hwnd)
                let icons = cached "ImgHelper" "known" :?> Collections.IDictionary
                check (icons.Contains hwnd && hasPreview()) "The window's caches were not populated"
                close first
                program.updateChangedWindows [|snd first|]
                check (program.watchedWindowCount=before) "A window that closed kept its event hooks after its last event"
                check (not(icons.Contains hwnd || hasPreview() || OffScreenHiding.isHidden hwnd parked))
                      "A closed window kept its search icon, switcher preview or off-screen position"
                let second = otherAppWindow ()
                program.updateChangedWindows [|snd second|]
                check (program.watchedWindowCount=before+1) "Another app's second window was not watched"
                close second
                let beforeDrop,_,_ = RuntimeMetrics.snapshot()
                (program :> IDesktopNotification).dragEnd(true)
                let afterDrop,_,_ = RuntimeMetrics.snapshot()
                check (beforeDrop=afterDrop && program.watchedWindowCount=before)
                      "An in-strip drag rescanned the desktop or kept a closed window's hooks"
                let third = otherAppWindow ()
                program.updateChangedWindows [|snd third|]
                check (program.watchedWindowCount=before+1) "Another app's third window was not watched"
                close third
                (program :> IDesktopNotification).dragEnd(false)
                pumpUntil "A window that closed kept its event hooks after a full scan" (fun () -> program.watchedWindowCount=before)
            finally
                for other in others do
                    if not other.HasExited then (try other.Kill() with _ -> ())
                    other.Dispose()
        use first = new Form(ShowInTaskbar=false)
        use second = new Form(ShowInTaskbar=false)
        let handles = [first.Handle;second.Handle]
        // Windows grouped before a restart carry their group on the window and are found together
        // again, though nothing else (auto grouping is off) would group them.
        use keptA = new Form(ShowInTaskbar=false)
        use keptB = new Form(ShowInTaskbar=false)
        use apart = new Form(ShowInTaskbar=false)
        let restoredHandles = [keptA.Handle;keptB.Handle;apart.Handle]
        WindowGroupToken.save keptA.Handle 4242
        WindowGroupToken.save keptB.Handle 4242
        WindowGroupToken.save apart.Handle 4343
        // Their group was made by hand; the other one's was not.
        WindowGroupToken.saveMadeByHand keptA.Handle true
        WindowGroupToken.saveMadeByHand keptB.Handle true
        // Windows opened again with a remembered program and title go back into that group; a
        // window whose title only settles once open follows them, and another stays apart.
        use reopenedA = new Form(ShowInTaskbar=false,Text="Remembered A")
        use reopenedB = new Form(ShowInTaskbar=false,Text="Remembered B")
        use late = new Form(ShowInTaskbar=false,Text="Loading")
        use stranger = new Form(ShowInTaskbar=false,Text="Something else")
        // Made, and so listed, only once the others are in their groups.
        use twin = new Form(ShowInTaskbar=false,Text="Remembered B")
        let twinHandles = ref []
        // Hidden HWNDs are visible to this fixture's filter. Start the title-settling
        // clock only when these windows actually participate in discovery.
        let mutable reopenedHandles = []
        let mutable restoring = true
        let mutable discovering = true
        let filter = FilterService() :> IFilterService
        let templateHandles = ResizeArray<IntPtr>()
        let excluded = Collections.Generic.HashSet<IntPtr>()
        let mutable observeFilter : IntPtr -> unit = ignore
        let fixtureFilter = {new IFilterService with
            member _.isAppWindow hwnd = templateHandles.Contains hwnd || List.contains hwnd handles || List.contains hwnd restoredHandles || List.contains hwnd (reopenedHandles @ twinHandles.Value)
            member _.isAppWindowStyle hwnd = templateHandles.Contains hwnd || List.contains hwnd handles || List.contains hwnd restoredHandles || List.contains hwnd (reopenedHandles @ twinHandles.Value)
            member _.isTabbableWindow hwnd =
                observeFilter hwnd
                not (excluded.Contains hwnd) &&
                (templateHandles.Contains hwnd || discovering && List.contains hwnd handles || restoring && List.contains hwnd restoredHandles ||
                 restoring && List.contains hwnd (reopenedHandles @ twinHandles.Value)) &&
                filter.getIsTabbingEnabledForProcess path
            member _.isTabbingEnabledForAllProcessesByDefault with get()=false and set _=()
            member _.setIsTabbingEnabledForProcess value enabled = filter.setIsTabbingEnabledForProcess value enabled
            member _.setIsTabbingEnabledForProcesses values enabled = filter.setIsTabbingEnabledForProcesses values enabled
            member _.getIsTabbingEnabledForProcess value = filter.getIsTabbingEnabledForProcess value}
        let dispatcher = InvokerService.invoker :> IDispatcher
        Services.registerLocal<IFilterService>(DispatchedFilterService(fixtureFilter,dispatcher))
        let nativeWindows (group:GroupInfo) =
            let mutable result = None
            group.invokeGroup(fun () ->
                let windows = group.group.windows.items.list
                dispatcher.Post(fun () -> result <- Some windows))
            pumpUntil "Runtime group did not answer its membership request" (fun () -> result.IsSome || group.isExited)
            result |> Option.defaultValue []
        let groupOf hwnd = Services.desktop.groups.list |> List.tryFind(fun group -> group.windows.contains((=)hwnd))
        let starting (group:IGroup) hwnd =
            let info = group :?> GroupInfo
            let mutable state = None
            info.invokeGroup(fun () ->
                let value = info.group.isTemplateStarting hwnd
                dispatcher.Post(fun () -> state <- Some value))
            pumpUntil "Template attention state was unavailable" (fun () -> state.IsSome)
            state.Value
        do
            use probe = new Form(Text="Workspace ungrouped probe")
            probe.Show()
            let hwnd = probe.Handle
            twinHandles.Value <- [hwnd]
            let mutable filterCalls = 0
            observeFilter <- fun current -> if current=hwnd then filterCalls <- filterCalls+1
            program.updateChangedWindows([|hwnd|])
            observeFilter <- ignore
            check (filterCalls=1) "A changed window was filtered more than once before grouping"
            pumpUntil "The tabbable workspace probe was not grouped" (fun () -> (groupOf hwnd).IsSome)
            // Name notifications during a resize are coalesced. No second event is required on release.
            let info = (groupOf hwnd).Value :?> GroupInfo
            let onGroup action =
                let mutable result = None
                info.invokeGroup(fun () ->
                    let value = action info.group
                    dispatcher.Post(fun () -> result <- Some value))
                pumpUntil "No reply from the colour probe" (fun () -> result.IsSome)
                result.Value
            let original = probe.Text
            let after = "Changed while resizing"
            let rules = api.getValue "tabTitleColors"
            try
                TabTitleColors.save path original (Some(PaletteColor 1))
                TabTitleColors.save path after (Some(PaletteColor 2))
                let color() = onGroup (fun group -> group.tabColor hwnd)
                pumpUntil "Initial title colour was not applied" (fun () -> color()=Some(PaletteColor 1))
                onGroup (fun group -> group.onEnterMoveSize())
                probe.Text <- after
                onGroup (fun group -> group.main(hwnd,WinEvent.EVENT_OBJECT_NAMECHANGE))
                onGroup (fun group -> group.onExitMoveSize())
                check (color()=Some(PaletteColor 2)) "Releasing the window left its old title colour"
                probe.Text <- original
                onGroup (fun group -> group.main(hwnd,WinEvent.EVENT_OBJECT_NAMECHANGE))
                pumpUntil "A normal name change did not restore the colour" (fun () -> color()=Some(PaletteColor 1))

                let custom = "Project Notes"
                let current = api.getValue "tabTitleColors" :?> TabTitleColor list
                api.setValue("tabTitleColors",box (TitleColors.setPart current path "Project" (Some(PaletteColor 3))))
                onGroup (fun group -> group.setTabName(hwnd,Some custom))
                pumpUntil "A partial custom name lost to the exact window title" (fun () -> color()=Some(PaletteColor 3))
                TabTitleColors.save path custom (Some(PaletteColor 4))
                pumpUntil "The exact custom name did not win" (fun () -> color()=Some(PaletteColor 4))
                programApi.setWindowNameOverride(hwnd,Some "Unmatched name")
                onGroup (fun group -> group.refreshTabName hwnd)
                check (color()=Some(PaletteColor 1)) "An unmatched custom name hid the window title"
                probe.Text <- after
                onGroup (fun group -> group.main(hwnd,WinEvent.EVENT_OBJECT_NAMECHANGE))
                check (color()=Some(PaletteColor 2)) "A renamed tab stopped following its window title"
                onGroup (fun group -> group.setTabName(hwnd,Some custom))
                check (color()=Some(PaletteColor 4)) "Renaming did not restore the saved custom colour"
                onGroup (fun group -> group.setTabName(hwnd,None))
                check (color()=Some(PaletteColor 2)) "Resetting the name left the custom colour"
            finally
                probe.Text <- original
                api.setValue("tabTitleColors",rules)
            let ws = Workspace(name="Ungrouped probe")
            let saved = WorkspaceGroup(name="Probe",independent=true,placement=OS().windowFromHwnd(hwnd).placement)
            saved.addWindow(WorkspaceWindow(name="probe",title=probe.Text,processPath=path,zorder=0,matchType=WorkspaceWindowTitleMatchType.ExactMatch))
            ws.addGroup(saved)
            let model = WorkspaceModel()
            model.addWorkspace(ws)
            check ((model.restoreNamed(ws.name)).Value.restored=1) "The ungrouped workspace probe did not restore"
            pumpUntil "The restored window stayed in its previous group" (fun () -> (groupOf hwnd).IsNone)
            program.updateAppWindows()
            program.updateChangedWindows([|hwnd|])
            check ((groupOf hwnd).IsNone) "Discovery regrouped a restored ungrouped window"
            AppTabbing.setEnabled ["unrelated.exe"] true
            check (WorkspaceUngrouped.contains hwnd) "Enabling tabs for another app changed an independent window"
            AppTabbing.setEnabled [path] true
            program.updateChangedWindows([|hwnd|])
            pumpUntil "Enabling Tabs did not reclaim the independent window" (fun () ->
                not (WorkspaceUngrouped.contains hwnd) && (groupOf hwnd).IsSome)
            check ((model.restoreNamed(ws.name)).Value.restored=1) "The explicit Tabs choice rewrote the workspace"
            pumpUntil "Restoring the workspace no longer detached the window" (fun () -> (groupOf hwnd).IsNone)
            saved.independent <- false
            check ((model.restoreNamed(ws.name)).Value.restored=1 && not (WorkspaceUngrouped.contains hwnd)) "Restoring a grouped window kept its discovery exclusion"
            twinHandles.Value <- []
        do
            let links = lazy (System.Collections.Generic.HashSet<int * IntPtr>([101,10n;102,20n;103,30n]))
            let matches = WindowLaunch.matchesConsole links (Set.singleton 10n)
            check (matches (Some 102) 20n && matches (Some 103) 30n) "New console hosts were not matched"
            check (not (matches (Some 101) 10n)) "A console client took over an existing terminal window"
            check (not (matches (Some 102) 30n || matches (Some 103) 20n || matches None 20n))
                "A concurrent or unknown client claimed another terminal window"
        // Three windows of one excluded app. Only the two placed in the editor get tabs.
        do
            use first = new Form(Text="Temporary first")
            use second = new Form(Text="Temporary second")
            use other = new Form(Text="Excluded sibling")
            let a,b,c = first.Handle,second.Handle,other.Handle
            let all = [a;b;c]
            templateHandles.AddRange all
            excluded.UnionWith all
            for form in [first;second;other] do form.Show()
            let apply before after =
                let mutable doneApplying = false
                program.applyGroupEdits(DesktopPlan.make before after,fun _ -> doneApplying <- true)
                pumpUntil "Temporary group did not settle" (fun () -> doneApplying)
            let loose = DesktopDraft.ofDesktop [] all
            let joined = loose |> DesktopDraft.newGroup a |> DesktopDraft.moveToGroup b 0 None
            apply loose joined
            let group = (groupOf a).Value
            program.updateAppWindows()
            program.updateChangedWindows(Array.ofList all)
            check (set (nativeWindows (group :?> GroupInfo))=set [a;b] && (groupOf c).IsNone &&
                   all |> List.forall (fixtureFilter.isTabbableWindow >> not))
                "Discovery removed editor tabs or enabled an excluded sibling"
            program.rememberGroups()
            check (runtimeSettings.rememberedGroups |> List.forall(fun entry ->
                entry.members |> List.forall(fun m -> m.title<>first.Text && m.title<>second.Text)))
                "Temporary tabs entered the remembered group list"
            let grouped = DesktopDraft.ofDesktop [GroupDraft.ofGroup group.hwnd [a;b] Set.empty GroupLayout.Single] [c]
            apply grouped loose
            pumpUntil "A temporary tab survived ungrouping" (fun () -> all |> List.forall(fun h -> (groupOf h).IsNone))
            program.updateAppWindows()
            check (all |> List.forall(fun h -> (groupOf h).IsNone)) "A detached exception survived discovery"
            excluded.Clear()
            templateHandles.Clear()
        // Template launches use production discovery and group STAs, with a controlled launcher.
        // Returning this process lets fixtures exercise matching without starting desktop apps.
        do
            let forms = ResizeArray<Form>()
            let launchScreen = Screen.FromPoint(Cursor.Position)
            let otherScreen = Screen.AllScreens |> Array.tryFind(fun s -> s.DeviceName<>launchScreen.DeviceName)
            let makeForm title =
                let form = new Form(Text=title,ShowInTaskbar=false)
                if title.EndsWith(" - Template fixed") then
                    form.FormBorderStyle <- FormBorderStyle.FixedSingle
                    form.MaximizeBox <- false
                    form.ClientSize <- Drawing.Size(240,160)
                otherScreen |> Option.iter(fun screen ->
                    form.StartPosition <- FormStartPosition.Manual
                    form.Location <- Drawing.Point(screen.WorkingArea.Left+80,screen.WorkingArea.Top+80))
                forms.Add form
                templateHandles.Add form.Handle
                form.Show()
                program.refresh()
                form
            let old = makeForm "Template existing window"
            pumpUntil "Template baseline did not group" (fun () -> (groupOf old.Handle).IsSome)
            let originalGroup = (groupOf old.Handle).Value
            let beforeSave = GroupTemplates.list().Length
            let mutable openedFromMenu = false
            let mutable reachableEditor = false
            old.TopMost <- true
            use editorWatch = new System.Windows.Forms.Timer(Interval=100)
            editorWatch.Tick.Add(fun _ ->
                Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(fun form ->
                    match form with :? GroupTemplateEditor as editor -> Some editor | _ -> None)
                |> Option.iter(fun editor ->
                    editorWatch.Stop()
                    let zorder = OS().windowZorders
                    reachableEditor <- editor.TopMost && not editor.MinimizeBox &&
                                       zorder.find(editor.Handle)<zorder.find(old.Handle)
                    openedFromMenu <- true
                    editor.Close()))
            editorWatch.Start()
            let templateHwnd = old.Handle
            (originalGroup :?> GroupInfo).invokeGroup(fun () -> Services.program.saveGroupTemplate templateHwnd)
            pumpUntil "Saving from a group did not create a template" (fun () -> openedFromMenu || GroupTemplates.list().Length>beforeSave)
            check (not openedFromMenu) "Quick save opened the detailed editor"
            let quick = GroupTemplates.list() |> List.last
            check (quick.items.Length=1 && quick.name=tr (Strings.GroupTemplates.defaultName (beforeSave+1))) "Quick save lost the group or its default name"
            Services.program.editGroupTemplate quick.id
            pumpUntil "Editing a saved template did not open the editor" (fun () -> openedFromMenu)
            old.TopMost <- false
            check reachableEditor "Template editor was hidden behind its topmost source or could be minimized without a taskbar button"
            let mutable attempts = 0
            let mutable failLast = true
            let notices = ResizeArray<NoticeKind * string>()
            let errors = ResizeArray<string * string>()
            let onlyProgress() = notices |> Seq.forall(fun (kind,_) -> kind=Progress)
            Notice.install(fun kind title message ->
                if kind=NoticeKind.Error then errors.Add(title,message)
                if title="Runtime template" || message.Contains(tr Strings.GroupTemplates.locationUnavailable) then
                    notices.Add(kind,message))
            let start (item:GroupTemplateItem) =
                attempts <- attempts+1
                if item.arguments="last" && failLast then failwith "Fixture launch failure"
                if item.arguments<>"silent" then makeForm (Path.GetFileName(item.target)+" - Template "+item.arguments) |> ignore
                if item.arguments="handoff" || item.arguments="silent" || item.target=Path.GetFileName path then null
                else Diagnostics.Process.GetCurrentProcess()
            let settle = TimeSpan.FromMilliseconds 500.
            use launcher = new WindowLaunchTracker(start=start,settlePeriod=settle,timeout=TimeSpan.FromSeconds 2.0,associated=(fun _ -> path))
            let item value = {WindowLaunch.item path with arguments=value}
            let template = {id="runtime-template";name="Runtime template";items=[item "first";item "second";item "last"]}
            try
                launcher.Open template
                pumpUntil "Template did not finish partial launch" (fun () -> not launcher.IsBusy)
                let progress count total pending =
                    tr (Strings.GroupTemplates.grouped count total) + Environment.NewLine +
                    tr (Strings.GroupTemplates.waitingForWindows pending)
                let kind,report = Seq.last notices
                check (kind=Warning && report.Contains("Fixture launch failure") && not (report.Contains("3 · ")) &&
                       report.Contains(tr (Strings.GroupTemplates.grouped 2 3))) "The partial launch result had the wrong count or numbered items"
                notices.Clear()
                check (attempts=3 && forms.Count=3) "Unexpected number of launches after a partial failure"
                let first,second = forms.[1].Handle,forms.[2].Handle
                pumpUntil "Template windows did not join one group" (fun () ->
                    match groupOf first,groupOf second with
                    | Some a,Some b -> a.hwnd=b.hwnd && a.windows.list=[first;second]
                    | _ -> false)
                check ((groupOf old.Handle).Value.hwnd=originalGroup.hwnd && (groupOf first).Value.hwnd<>originalGroup.hwnd) "Template moved a pre-existing window"
                otherScreen |> Option.iter(fun screen ->
                    pumpUntil "Template did not follow the launch screen" (fun () ->
                        [first;second] |> List.forall(fun hwnd -> Screen.FromHandle(hwnd).DeviceName=launchScreen.DeviceName))
                    check (Screen.FromHandle(old.Handle).DeviceName=screen.DeviceName) "Template relocated the original group")
                check (not (starting (groupOf first).Value first)) "Partial failure kept a confirmed tab muted"
                failLast <- false
                launcher.Open template
                pumpUntil "Reopening after a partial failure did not finish" (fun () -> not launcher.IsBusy)
                check (onlyProgress()) "Reopening showed a success notification"
                check (attempts=6 && forms.Count=6) "Reopening did not launch the full recipe"
                let expected = [for i in 3..5 -> forms.[i].Handle]
                pumpUntil "Reopening changed the partial group or lost tab order" (fun () ->
                    (groupOf first).Value.windows.list=[first;second] && (groupOf expected.Head).Value.windows.list=expected)
                let silent = {template with items=[item "silent"]}
                notices.Clear()
                launcher.Open silent
                check (notices.Count=0) "A launch immediately popped a progress notice"
                pumpUntil "A launch without a new window never timed out" (fun () -> not launcher.IsBusy)
                check (notices.Count=2 && notices.[0]=(Progress,progress 0 1 1)) "A slow launch did not show one progress update before its result"
                check ((snd (Seq.last notices)).Contains(tr (Strings.GroupTemplates.noWindow 2))) "No matching window timeout was not explained"
                notices.Clear()
                let hostItem = {item "host" with target=Path.Combine(Environment.SystemDirectory,"ApplicationFrameHost.exe")}
                let missing = WindowLaunch.item (Path.Combine(runtimeDirectory,"gone.exe"))
                let invalid = [hostItem;WindowLaunch.item "";missing]
                let before = GroupTemplates.list()
                GroupTemplates.saveNew (Some template.name) (invalid |> List.map(fun item -> item,""))
                check (GroupTemplates.list()=before && notices.Count=1 && fst notices.[0]=Warning &&
                       (snd notices.[0]).Contains(tr Strings.GroupTemplates.noneSaved))
                    "Unrecognised items created an empty template or failed silently"
                notices.Clear()
                let kept = [item "first";item "second";WindowLaunch.item runtimeDirectory]
                GroupTemplates.saveNew (Some template.name)
                    (List.zip (kept.Head::(invalid@kept.Tail)) ["Private title";"Calendar";"";"";"";""])
                let saved = GroupTemplates.list() |> List.last
                let kind,summary = Seq.exactlyOne notices
                check (saved.items=kept && kind=Warning && summary.Contains(tr (Strings.GroupTemplates.partiallySaved 3 6)) &&
                       summary.Contains("Calendar") && summary.Contains(tr (Strings.GroupTemplates.sourceTab 3)) &&
                       summary.Contains("gone") && not (summary.Contains("Private title")) &&
                       not (summary.Contains("ApplicationFrameHost")))
                    "Quick save lost valid items or did not explain skipped items in one warning"
                check ((GroupTemplates.trySave {saved with items=invalid}).IsNone && GroupTemplates.list()=before@[saved])
                    "An invalid edit overwrote the original template"
                check ((GroupTemplates.trySave {saved with name="Renamed";items=kept@[missing]}).IsNone &&
                       GroupTemplates.list()=before@[saved] &&
                       (snd (Seq.last notices)).Contains(tr Strings.GroupTemplates.editNotSaved))
                    "A mixed edit silently removed unavailable items or changed the original template"
                GroupTemplates.delete saved.id
                notices.Clear()
                GroupTemplates.saveLive [None,"Unreadable folder";Some(WindowLaunch.item "shell:MyComputerFolder"),"This PC"]
                let partial = GroupTemplates.list() |> List.last
                let kind,summary = Seq.exactlyOne notices
                check (partial.items=[WindowLaunch.item "shell:MyComputerFolder"] && kind=Warning &&
                       summary.Contains("Unreadable folder") && summary.Contains(tr Strings.GroupTemplates.locationUnavailable))
                    "Unreadable Explorer location silently became a default Explorer launch"
                GroupTemplates.delete partial.id
                notices.Clear()
                launcher.Open {template with items=[hostItem]}
                pumpUntil "Host-only template did not finish" (fun () -> not launcher.IsBusy)
                check (notices.Count=1 && (snd (Seq.last notices)).Contains(tr Strings.GroupTemplates.hostOnly) &&
                       (snd (Seq.last notices)).Contains(tr Strings.GroupTemplates.unknownApp)) "Fast failure did not show just its result"
                check (attempts=7 && forms.Count=6 && (groupOf old.Handle).Value.hwnd=originalGroup.hwnd) "A launch without a new window took an existing window"
                let document = {item "handoff" with target=Path.Combine(runtimeDirectory,"handoff.txt")}
                File.WriteAllText(document.target,"fixture")
                launcher.Open {template with id="handoff-template";items=[document;document]}
                pumpUntil "Resident-process handoff never completed" (fun () -> not launcher.IsBusy)
                check (forms.Count=8 && (groupOf forms.[6].Handle).Value.hwnd=(groupOf forms.[7].Handle).Value.hwnd) "Resident-process windows did not join one group"
                check ((groupOf old.Handle).Value.hwnd=originalGroup.hwnd) "Resident-process handoff moved an existing window"
                let single = {template with id="single";items=[item "single"]}
                launcher.Open {single with items=[item "fixed"]}
                pumpUntil "Single item did not finish" (fun () -> not launcher.IsBusy)
                otherScreen |> Option.iter(fun _ ->
                    let fixedForm = forms.[8]
                    pumpUntil "Fixed-size template window stayed on its original monitor" (fun () ->
                        Screen.FromHandle(fixedForm.Handle).DeviceName=launchScreen.DeviceName)
                    check (fixedForm.ClientSize=Drawing.Size(240,160)) "Template resized a fixed-size window")
                let original = (groupOf forms.[8].Handle).Value.hwnd
                launcher.Open single
                pumpUntil "Reopening a completed template did not finish" (fun () -> not launcher.IsBusy)
                check (forms.Count=10 && (groupOf forms.[9].Handle).Value.hwnd<>original &&
                       (groupOf forms.[8].Handle).Value.hwnd=original) "Reopening a completed template reused its previous group"
                launcher.Open {template with items=[item "silent";item "later"]}
                check (forms.Count=11) "Later items waited for a timer tick instead of launching immediately"
                launcher.Open single
                check (forms.Count=12 && launcher.IsBusy) "A missing window blocked another template"
                pumpUntil "Independent launches never completed" (fun () -> not launcher.IsBusy)
                check ((groupOf forms.[10].Handle).Value.hwnd<>(groupOf forms.[11].Handle).Value.hwnd) "Concurrent templates shared a destination"
                check ((snd (Seq.last notices)).Contains(tr (Strings.GroupTemplates.noWindow 2))) "Missing item was lost during concurrent launch"
                launcher.Open single
                launcher.Open single
                pumpUntil "Concurrent opens of one template never completed" (fun () -> not launcher.IsBusy)
                check (forms.Count=14 && (groupOf forms.[12].Handle).Value.hwnd<>(groupOf forms.[13].Handle).Value.hwnd)
                    "Opening an active template did not create an independent group"
                notices.Clear()
                launcher.Open single
                let live = forms.[14].Handle
                let initial = launcher.TryGroup(OS().windowFromHwnd live) |> Option.get
                initial.destroy()
                program.refresh()
                pumpUntil "Live window was not confirmed after its initial group closed" (fun () -> not launcher.IsBusy)
                check (forms.Count=15 && onlyProgress() && (groupOf live).Value.windows.list=[live])
                    "A replacement group for the same live child was reported as a failed launch"
                let resident = {template with items=[item "handoff";item "handoff"]}
                launcher.Open resident
                pumpUntil "Executable handoff never finished" (fun () -> not launcher.IsBusy)
                let residentGroup = (groupOf forms.[15].Handle).Value
                check (onlyProgress()) "A resident executable reported a launch result"
                pumpUntil "Resident windows did not settle in template order" (fun () ->
                    residentGroup.windows.list=[forms.[15].Handle;forms.[16].Handle])
                check ((groupOf old.Handle).Value.hwnd=originalGroup.hwnd && residentGroup.hwnd<>originalGroup.hwnd)
                    "A resident executable reused or changed the original group"
                // The first discovery matched the template, but an automatic group got the
                // window before the destination acknowledged it.
                launcher.Open {template with items=[item "displaced";item "peer"]}
                let displaced,peer = forms.[17].Handle,forms.[18].Handle
                let peerGroup = (groupOf peer).Value :?> GroupInfo
                let target = launcher.TryGroup(OS().windowFromHwnd peer) |> Option.get
                (target :?> GroupInfo).addAfterDetaching(peerGroup,peer)
                let window = OS().windowFromHwnd displaced
                check ((launcher.TryGroup(window) |> Option.get).hwnd=target.hwnd)
                    "A second template item picked another destination"
                check ((launcher.TryGroup(window) |> Option.get).hwnd=target.hwnd)
                    "Rediscovery lost the template destination to automatic grouping"
                pumpUntil "Template never recovered its displaced window" (fun () -> not launcher.IsBusy)
                check (onlyProgress()) "Recovered window showed a launch result"
                check ((launcher.TryGroup(window)).IsNone) "A recovered window remained reserved after completion"
                pumpUntil "Recovered windows did not settle in template order" (fun () ->
                    target.windows.list=[displaced;peer] && (groupOf displaced).Value.hwnd=target.hwnd)
                check ((groupOf old.Handle).Value.hwnd=originalGroup.hwnd) "Recovery moved an unrelated window"
                launcher.Open {template with items=[item "manual"]}
                let moved = forms.[19].Handle
                let manualOwner = (groupOf moved).Value :?> GroupInfo
                manualOwner.group.isManual <- true
                check ((launcher.TryGroup(OS().windowFromHwnd moved)).IsNone)
                    "Template discovery overrode a manual move"
                pumpUntil "A manually moved template item never timed out" (fun () -> not launcher.IsBusy)
                check (fst (Seq.last notices)=Warning && (groupOf moved).Value.hwnd=manualOwner.hwnd)
                    "A template retry took a manually moved window"
                notices.Clear()
                launcher.Open {template with items=[item "silent";hostItem;item "silent"]}
                pumpUntil "Out-of-order failures did not finish" (fun () -> not launcher.IsBusy)
                check (notices.Contains(Progress,progress 0 3 2)) "An immediate failure counted as grouped or still waiting"
                let report = snd (Seq.last notices)
                let firstFailure = report.IndexOf(tr (Strings.GroupTemplates.noWindow 2),StringComparison.Ordinal)
                check (firstFailure>=0 && firstFailure<report.IndexOf(tr Strings.GroupTemplates.hostOnly,StringComparison.Ordinal))
                    "An immediate failure appeared before an earlier item that timed out"
                check (report.Contains(GroupTemplates.displayName (item "silent")+" ×2") &&
                       firstFailure=report.LastIndexOf(tr (Strings.GroupTemplates.noWindow 2),StringComparison.Ordinal))
                    "Identical failures should share one counted entry"
                let offset = forms.Count
                launcher.LaunchGroup [Path.GetFileName path;path]
                pumpUntil "Command-line group never settled" (fun () -> not launcher.IsBusy)
                let a,b = forms.[offset].Handle,forms.[offset+1].Handle
                let commandGroup = (groupOf a).Value :?> GroupInfo
                pumpUntil "Command-line group lost launch order" (fun () ->
                    (commandGroup :> IGroup).windows.list=[a;b])
                check (commandGroup.group.isManual && (groupOf old.Handle).Value.hwnd=originalGroup.hwnd)
                    "Command-line group reused an existing window"
                let byHand = makeForm "Manually opened"
                check ((launcher.TryGroup(OS().windowFromHwnd byHand.Handle)).IsNone)
                    "Command-line launch claimed an extra window"
                let checkStack change expected =
                    let mutable result = None
                    commandGroup.invokeGroup(fun () ->
                        let strip = commandGroup.group.ts
                        change strip
                        let members = strip.stackMembers(Tab a)
                        dispatcher.Post(fun () -> result <- Some members))
                    pumpUntil "The new tab's stack was unavailable" (fun () -> result.IsSome)
                    check (result.Value=List.map Tab expected) "Explicit New tab missed its anchor's manual stack"
                checkStack (fun (strip:TabStrip) -> strip.editStack(StackSelected [Tab a;Tab b]) |> ignore) [a;b]
                launcher.NewTab(commandGroup,a,path)
                let tab = forms.[forms.Count-1].Handle
                pumpUntil "New tab did not join beside its anchor" (fun () ->
                    not launcher.IsBusy && (commandGroup :> IGroup).windows.list=[a;tab;b])
                checkStack ignore [a;tab;b]
                // Explorer can show a pre-created, invisible folder HWND in its resident process.
                // No new process or HWND appears between New tab and discovery.
                do
                    let instance = WinBaseApi.GetModuleHandle(IntPtr.Zero)
                    let proc = WNDPROC(fun hwnd msg wp lp -> WinUserApi.DefWindowProc(hwnd,msg,wp,lp))
                    let mutable wc = WNDCLASS()
                    wc.lpfnWndProc <- proc
                    wc.hInstance <- instance
                    wc.lpszClassName <- "CabinetWClass"
                    check (WinUserApi.RegisterClass(ref wc)) "Could not register the Explorer fixture"
                    let created = ResizeArray<IntPtr>()
                    let folder visible =
                        let hwnd = WinUserApi.CreateWindowEx(0,wc.lpszClassName,"Home",WindowsStyles.WS_OVERLAPPEDWINDOW,
                                                             60,60,640,420,IntPtr.Zero,IntPtr.Zero,instance,IntPtr.Zero)
                        check (hwnd<>IntPtr.Zero) "Could not create a folder window"
                        created.Add hwnd
                        let window = OS().windowFromHwnd hwnd
                        if visible then window.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                        window
                    try
                        let anchor,existing,warm,owned = folder true,folder true,folder false,folder false
                        use unrelated = new Form(ShowInTaskbar=false)
                        let hidden = OS().windowFromHwnd unrelated.Handle
                        WindowGroupToken.save owned.hwnd 12345
                        templateHandles.Add anchor.hwnd
                        GroupPlacement.attach (commandGroup :> IGroup) anchor.hwnd
                        pumpUntil "The Explorer anchor was not attached" (fun () -> List.contains anchor.hwnd (nativeWindows commandGroup))
                        let join (strip:TabStrip) = strip.editStack(AddToStack([Tab anchor.hwnd],Tab a)) |> ignore
                        checkStack join [a;tab;b;anchor.hwnd]
                        let before = errors.Count
                        use resident = new WindowLaunchTracker(start=(fun _ -> null),timeout=TimeSpan.FromSeconds 2.)
                        resident.NewTab(commandGroup,anchor.hwnd,path)
                        check ((resident.TryGroup existing).IsNone && (resident.TryGroup warm).IsNone)
                            "An old or still hidden folder satisfied New tab"
                        unrelated.Show()
                        check ((resident.TryGroup hidden).IsNone) "An unrelated hidden window satisfied New tab"
                        owned.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                        check ((resident.TryGroup owned).IsNone) "A hidden folder already owned by a group was taken"
                        warm.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                        let destination = resident.TryGroup warm
                        check (destination |> Option.exists(fun group -> group.hwnd=commandGroup.hwnd))
                            "A preloaded Explorer window became visible but New tab did not recognise it"
                        templateHandles.Add warm.hwnd
                        GroupPlacement.attach destination.Value warm.hwnd
                        pumpUntil "A preloaded Explorer window did not settle" (fun () -> not resident.IsBusy)
                        check (errors.Count=before) "New tab timed out after its preloaded window had joined"
                        checkStack ignore [a;tab;b;anchor.hwnd;warm.hwnd]
                        let editorFolder = folder false
                        let explorer = WindowLaunch.item (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
                        let mutable result = None
                        use editor = new WindowLaunchTracker(start=(fun _ -> Diagnostics.Process.GetCurrentProcess()),
                                                             settlePeriod=TimeSpan.Zero,timeout=TimeSpan.FromSeconds 2.)
                        editor.LaunchEditorTabs([explorer],fun tabs failures -> result <- Some(tabs,failures))
                        editorFolder.showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                        editor.TryGroup editorFolder |> ignore
                        pumpUntil "The editor did not finish opening its folder" (fun () -> not editor.IsBusy)
                        check (result=Some([0,editorFolder.hwnd],[])) "The editor missed a preloaded folder"
                    finally
                        for hwnd in created do
                            templateHandles.Remove hwnd |> ignore
                            WinUserApi.DestroyWindow hwnd |> ignore
                        WinUserApi.UnregisterClass(wc.lpszClassName,instance) |> ignore
                        GC.KeepAlive(proc)
                        program.refresh()
                    pumpUntil "The Explorer fixture remained on the strip" (fun () ->
                        (commandGroup :> IGroup).windows.list=[a;tab;b])
                use silentTab = new WindowLaunchTracker(start=(fun _ -> null),timeout=TimeSpan.FromSeconds 1.)
                silentTab.NewTab(commandGroup,a,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
                pumpUntil "New tab never timed out" (fun () -> not silentTab.IsBusy)
                check (errors.Contains(tr (Strings.GroupTemplates.newTabFailed (tr Strings.MagicCards.fileExplorer)),
                                       tr (Strings.GroupTemplates.newTabTimeout 1)))
                    "New tab timeout lost the action, app or wait time"
                // One app creates a window, the other only activates its existing instance.
                let mutable starts = 0
                let mutable fresh = IntPtr.Zero
                let startEditor _ =
                    starts <- starts+1
                    if starts=1 then fresh <- (makeForm "Background editor tab").Handle
                    Diagnostics.Process.GetCurrentProcess()
                use editorLaunch = new WindowLaunchTracker(start=startEditor,settlePeriod=settle,timeout=TimeSpan.FromSeconds 4.)
                let row = GroupDraft.ofGroup commandGroup.hwnd [a;tab;b] Set.empty GroupLayout.Single
                let original = DesktopDraft.ofDesktop [row] []
                let pending = Map.ofList [-10001n,a;-10000n,b]
                let edited = {original with groups=[{row with tabs=[b;-10001n;tab;a;-10000n]}]}
                program.saveEditorDraft({original=original;draft=edited;pending=pending;names=Map.ofList [tab,Some "Saved now"]},editorLaunch)
                let order() = (commandGroup :> IGroup).windows.list
                pumpUntil "The editor did not start both launches" (fun () -> starts=2)
                check (editorLaunch.IsBusy && order()=[b;tab;a] && Services.program.getWindowNameOverride tab=Some "Saved now")
                    "A pending launch delayed the editor's title or order changes"
                pumpUntil "The new tab waited for the single-instance app" (fun () -> order()=[b;fresh;tab;a])
                check editorLaunch.IsBusy "The successful launch did not settle independently"
                pumpUntil "The single-instance launch never timed out" (fun () -> not editorLaunch.IsBusy)
                check (order()=[b;fresh;tab;a]) "A timeout moved an existing tab"
                let mutable editorReply = None
                let offset = forms.Count
                launcher.LaunchEditorTabs([item "first";item "second"],fun matches errors -> editorReply <- Some(List.sort matches,errors))
                pumpUntil "Editor launches did not settle" (fun () -> not launcher.IsBusy)
                check (editorReply=Some([0,forms.[offset].Handle;1,forms.[offset+1].Handle],[]))
                    "Editor launches did not preserve the placeholder for each requested window"
                let mutable workspaceReply = None
                launcher.LaunchMissing([path],false,fun handles errors -> workspaceReply <- Some(handles,errors))
                let workspaceWindow = forms.[forms.Count-1].Handle
                launcher.Open single
                let templateWindow = forms.[forms.Count-1].Handle
                pumpUntil "Workspace and template did not settle" (fun () -> not launcher.IsBusy)
                check (workspaceReply=Some(Set.singleton workspaceWindow,[]))
                    "Workspace claimed a pre-existing or concurrent template window"
                check ((groupOf templateWindow).Value.windows.list=[templateWindow] &&
                       (groupOf templateWindow).Value.hwnd<>(groupOf workspaceWindow).Value.hwnd)
                    "A concurrent template shared its destination with workspace launch"
                launcher.LaunchMissing([path],true,fun handles errors -> workspaceReply <- Some(handles,errors))
                let sessionFirst = forms.[forms.Count-1].Handle
                let sessionExtra = makeForm "Session extra window"
                pumpUntil "Session did not collect its additional window" (fun () -> not launcher.IsBusy)
                check (workspaceReply=Some(Set.ofList [sessionFirst;sessionExtra.Handle],[]))
                    "Session lost a second window restored by one launch"
                // A resident process shows just one chooser for three starts. Its
                // replacement windows appear outside the path-only handoff period.
                notices.Clear()
                use interactive = new WindowLaunchTracker(start=(fun _ -> null),timeout=TimeSpan.FromSeconds 10.0)
                interactive.Open {template with items=List.replicate 3 (item "interactive")}
                let chooser = makeForm "Choose a project"
                let chooserHandle = chooser.Handle
                let elapsed = Diagnostics.Stopwatch.StartNew()
                pumpUntil "Chooser was not confirmed" (fun () ->
                    elapsed.Elapsed>WindowLaunch.handoffPeriod + TimeSpan.FromMilliseconds 200. && notices.Contains(Progress,progress 1 3 2))
                let transient = (groupOf chooserHandle).Value :?> GroupInfo
                check (starting transient chooserHandle) "A slow template resumed attention before completion"
                templateHandles.Remove chooserHandle |> ignore
                chooser.Close()
                program.refresh()
                pumpUntil "Chooser group remained alive" (fun () -> not (GroupPlacement.live transient))
                check interactive.IsBusy "Closing the chooser cancelled the remaining launches"
                let projects = [for i in 1..3 -> (makeForm (sprintf "Project %d" i)).Handle]
                pumpUntil "Replacement windows did not settle" (fun () -> not interactive.IsBusy)
                let replacement = (groupOf projects.Head).Value
                check (not (starting replacement projects.Head)) "Completed template kept its tabs muted"
                check (onlyProgress() && not (obj.ReferenceEquals(transient,replacement)) &&
                       Set.ofList replacement.windows.list=Set.ofList projects &&
                       (groupOf old.Handle).Value.hwnd=originalGroup.hwnd)
                    "The chooser consumed a slot or its replacement group captured a pre-existing window"
                // One launcher exits without a new window while its app is already open.
                // A still-running launcher must retain its chance to supply a later window.
                notices.Clear()
                let quickExit = {single with items=[item "--template-exit"]}
                // Keep the chooser on the production deadline. Allow four tracker ticks here.
                let handoff = TimeSpan.FromMilliseconds 800.
                let pastHandoff = handoff + TimeSpan.FromMilliseconds 400.
                use early = new WindowLaunchTracker(handoffPeriod=handoff)
                let elapsed = Diagnostics.Stopwatch.StartNew()
                early.Open quickExit
                pumpUntil "An exited launcher waited for the full timeout" (fun () -> not early.IsBusy)
                check (elapsed.Elapsed>=handoff && elapsed.ElapsedMilliseconds<9000L &&
                       fst (Seq.last notices)=Warning &&
                       (snd (Seq.last notices)).Contains(tr (Strings.GroupTemplates.grouped 0 1)) &&
                       not ((snd (Seq.last notices)).Contains("1 · ")) &&
                       (snd (Seq.last notices)).Contains(tr Strings.GroupTemplates.alreadyOpen) &&
                       (groupOf old.Handle).Value.hwnd=originalGroup.hwnd)
                    "The early result skipped the handoff period, moved the old window or reported a generic timeout"
                notices.Clear()
                early.Open {quickExit with items=quickExit.items@[hostItem]}
                pumpUntil "Mixed launch result never arrived" (fun () -> not early.IsBusy)
                let kind,mixed = Seq.last notices
                let skipped = mixed.IndexOf(tr Strings.GroupTemplates.alreadyOpen,StringComparison.Ordinal)
                check (kind=Warning && skipped>=0 && skipped<mixed.IndexOf(tr Strings.GroupTemplates.hostOnly,StringComparison.Ordinal) &&
                       (notices |> Seq.filter(fun (kind,_) -> kind<>Progress) |> Seq.length)=1)
                    "A real failure and a skipped app should share one ordered warning"
                notices.Clear()
                use delayed = new WindowLaunchTracker(handoffPeriod=handoff,start=(fun _ -> Diagnostics.Process.GetCurrentProcess()))
                elapsed.Restart()
                delayed.Open single
                pumpUntil "Slow launch fixture did not pass the handoff period" (fun () -> elapsed.Elapsed>=pastHandoff)
                check delayed.IsBusy "An existing app window cut off a live launcher"
                let late = makeForm "Delayed application window"
                pumpUntil "The live launcher lost its late window" (fun () -> not delayed.IsBusy)
                check (onlyProgress() && (groupOf late.Handle).Value.hwnd<>originalGroup.hwnd)
                    "The late window did not receive its own group"
                // A later shell activation can hold the main STA past the handoff
                // deadline before discovery gets its first look at the earlier window.
                notices.Clear()
                let offset = forms.Count
                use batch = new WindowLaunchTracker(handoffPeriod=handoff,start=(fun entry ->
                    if entry.arguments="slow" then
                        Threading.Thread.Sleep(handoff + TimeSpan.FromMilliseconds 100.)
                    makeForm entry.arguments |> ignore
                    null))
                batch.Open {template with items=[item "early";item "slow"]}
                pumpUntil "Slow batch never finished" (fun () -> not batch.IsBusy)
                let first,second = forms.[offset].Handle,forms.[offset+1].Handle
                pumpUntil "Slow dispatch consumed an earlier handoff or changed its order" (fun () ->
                    onlyProgress() && (groupOf first |> Option.exists(fun group -> group.windows.list=[first;second])))
                notices.Clear()
                use moving = new WindowLaunchTracker(start=start,timeout=TimeSpan.FromSeconds 3.)
                let offset = forms.Count
                moving.Open {template with items=[item "leaving";item "staying";item "silent"]}
                pumpUntil "Two template tabs were not confirmed" (fun () -> notices.Contains(Progress,progress 2 3 1))
                let leaving = forms.[offset].Handle
                let owner = (groupOf leaving).Value :?> GroupInfo
                manualOwner.addAfterDetaching(owner,leaving)
                pumpUntil "Moving a confirmed tab prevented completion" (fun () -> not moving.IsBusy)
                let kind,report = Seq.last notices
                check (kind=Warning && report.Contains(tr (Strings.GroupTemplates.grouped 1 3)) &&
                       report.Contains(tr Strings.GroupTemplates.leftGroup) && (groupOf leaving).Value.hwnd=manualOwner.hwnd)
                    "Final counts included a moved tab or the template reclaimed it"
                use cancelled = new WindowLaunchTracker(start=(fun _ -> null))
                cancelled.Open {template with items=[item "open";item "waiting"]}
                let openingTab = (makeForm "Cancelled launch").Handle
                pumpUntil "Cancelled template never claimed its tab" (fun () ->
                    groupOf openingTab |> Option.exists(fun group -> cancelled.Owns(OS().windowFromHwnd openingTab,group)))
                let openingGroup = (groupOf openingTab).Value
                check (starting openingGroup openingTab) "A pending template did not mute its new tab"
                (cancelled :> IDisposable).Dispose()
                check (not (starting openingGroup openingTab)) "Disposing a template left its window muted"
                launcher.Open silent
                (launcher :> IDisposable).Dispose()
                check (not launcher.IsBusy) "Disposing a launcher left its timer running"
                use folderLaunch = new WindowLaunchTracker(start=(fun _ -> null))
                folderLaunch.Open {single with items=[WindowLaunch.item (Path.GetTempPath())]}
                check (not (folderLaunch.HasPendingFolderFor(OS().windowFromHwnd old.Handle)))
                      "HasPendingFolderFor matched a non-Explorer window"
                (folderLaunch :> IDisposable).Dispose()
                notices.Clear()
                use packagedExit = new WindowLaunchTracker(handoffPeriod=handoff)
                elapsed.Restart()
                packagedExit.Open {single with items=[{item "--template-exit" with appId="Example_8wekyb3d8bbwe!App"}]}
                pumpUntil "Packaged exit fixture did not pass the handoff period" (fun () -> elapsed.Elapsed>=pastHandoff)
                check (packagedExit.IsBusy && not (notices |> Seq.exists(fun (_,message) -> message.Contains(tr Strings.GroupTemplates.alreadyOpen))))
                      "Packaged alias launch failed at handoffPeriod as alreadyOpen"
                (packagedExit :> IDisposable).Dispose()
                notices.Clear()
                use docExisting = new WindowLaunchTracker(handoffPeriod=handoff,start=(fun _ -> null),associated=(fun _ -> path))
                let docItem = WindowLaunch.item (Path.Combine(Path.GetTempPath(),"template-doc-handoff.txt"))
                elapsed.Restart()
                docExisting.Open {single with items=[docItem]}
                pumpUntil "Document handoff with existing app did not finish promptly" (fun () -> not docExisting.IsBusy)
                check (elapsed.Elapsed>=handoff && elapsed.ElapsedMilliseconds<9000L &&
                       (snd (Seq.last notices)).Contains(tr Strings.GroupTemplates.alreadyOpen))
                      "Document handoff with an existing app window did not report alreadyOpen promptly"
            finally
                for form in forms do form.Dispose()
                templateHandles.Clear()
                program.refresh()
        do
            let item = WindowLaunch.item path
            let host = {item with target=Path.Combine(Environment.SystemDirectory,"ApplicationFrameHost.exe")}
            check (GroupTemplates.displayName host=tr Strings.AppRules.windowsApps) "Template exposed the Windows apps host name"
            use hostIcon = ApplicationNames.targetIcon host.target 20 |> Option.get
            check (hostIcon.Width=20 && hostIcon.Height=20) "The Windows apps icon was not scaled for the template"
            do
                use owner = new Form(ShowInTaskbar=false)
                owner.Show()
                use apps = new GroupingApplicationMenu(allowFilesAndFolders=true,Owner=owner)
                use rules = new GroupingApplicationMenu(Owner=owner)
                let store = {host with appId="Microsoft.WindowsStore_8wekyb3d8bbwe!App"}
                let settings = {host with appId="windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"}
                let running = [store;settings;store;host]
                apps.UpdateItems running
                rules.UpdateItems running
                check (apps.Applications.Length=2 && rules.Applications.Length=1)
                    "Template picker collapsed distinct hosted apps or split an app rule by package"
                let mutable picked = None
                apps.TemplatePicked.Add(fun item -> picked <- Some item)
                apps.Open(owner.RectangleToScreen(owner.ClientRectangle),[])
                let choice = apps.Choice.Value
                let expected = [store;settings] |> List.sortBy(fun app -> (GroupTemplates.displayName app).ToUpperInvariant())
                for i in 0..1 do
                    let app = expected.[i]
                    let name = AppIcons.GetAppDisplayName app.appId
                    if not (String.IsNullOrWhiteSpace name) && name<>app.appId then
                        check (choice.ItemText(i)=name && GroupTemplates.displayName app=name)
                            "The app picker and template editor disagreed about a hosted app"
                apps.UpdateItems [expected.Head]
                choice.Choose(1)
                check (picked=Some expected.[1]) "A late scan replaced the selected hosted app"
            let language = api.getValue "language"
            let theme = api.getValue "tabThemeMode"
            try
                for language,theme in ["en","dark";"zh","light";"zh","dark";"ja","light";"ar","dark";"ko","light"] do
                    api.setValue("language",box language)
                    api.setValue("tabThemeMode",box theme)
                    let app =
                        if language="zh" && theme="light" then {item with directory=Path.Combine(Path.GetTempPath(),"Projects","WindowTabs","Feedback")}
                        elif theme="light" then {item with directory=Path.GetPathRoot(path)}
                        else item
                    let seven = language="zh" && theme="dark"
                    let rows =
                        if seven then List.replicate 7 {app with target=Path.Combine(Environment.SystemDirectory,"notepad.exe")}
                        else [app;{item with target=Path.GetTempPath()}]
                    use editor = new GroupTemplateEditor({id="editor-test";name="Template editor";items=rows})
                    editor.Show()
                    Application.DoEvents()
                    let rec controls (parent:Control) = seq {
                        for child in parent.Controls |> Seq.cast<Control> do
                            yield child
                            yield! controls child }
                    if seven then
                        let add = controls editor |> Seq.find(fun control -> control.AccessibleName=tr Strings.GroupTemplates.addItem)
                        let page = controls editor |> Seq.find(fun control -> control :? SettingsPage)
                        check (page.RectangleToScreen(page.ClientRectangle).Contains(add.RectangleToScreen(add.ClientRectangle)))
                              "Seven launch items pushed the add button below the viewport"
                    let directoryButton label =
                        controls editor |> Seq.pick(function :? Button as button when button.Visible && button.AccessibleName=tr label -> Some button | _ -> None)
                    let working = controls editor |> Seq.pick(function :? TextBox as box when box.Visible && box.AccessibleName=tr Strings.GroupTemplates.directory -> Some box | _ -> None)
                    let browse = directoryButton Strings.GroupTemplates.chooseDirectory
                    check (working.Parent=browse.Parent && working.Parent :? SettingsTextInput)
                          "Browse and path should share one input frame"
                    check (browse.Text="…" && browse.PointToScreen(Drawing.Point.Empty).X >= working.PointToScreen(Drawing.Point(working.Width,0)).X)
                          "Browse must stay to the right of the editable path"
                    if theme="light" then
                        check (working.Text=app.directory) "An existing working directory was hidden"
                        check (working.TextAlign=HorizontalAlignment.Left) "Directory paths should line up on the left"
                        if language="zh" then
                            // DrawToBitmap paints overlapping children in reverse order. Check the front control.
                            let front = working.Parent.GetChildAtPoint(Drawing.Point(working.Left+2,working.Top+2))
                            check (front :? Label && front.Text.StartsWith("…") && front.Text.EndsWith("Feedback") && front.Text.Length>9)
                                  "The working directory should keep the visible path suffix"
                            editor.ActiveControl <- working
                            Application.DoEvents()
                            check (not front.Visible && working.Text=app.directory) "Editing should expose the complete path"
                            editor.ActiveControl <- browse
                            Application.DoEvents()
                            check front.Visible "Leaving the field did not restore the path suffix"
                        else check (working.Text=app.directory) "A short directory was truncated"
                        if language="ja" then
                            let width = working.Width
                            check ((working.Parent.Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c :? Button) |> Seq.length)=1)
                                  "Only the browse button should occupy the working directory field"
                            working.SelectAll()
                            working.SelectedText <- ""
                            check (working.Text="" && browse.Visible && working.Width=width)
                                  "Deleting the directory changed the path field layout"
                    if language="en" then
                        let boxes() = controls editor |> Seq.choose(fun control -> match control with :? TextBox as box -> Some box | _ -> None) |> Seq.toList
                        let targets() = boxes() |> List.filter(fun box -> box.AccessibleName=tr Strings.GroupTemplates.target)
                        check (targets().IsEmpty) "Existing template targets should not be editable"
                        let visibleFields label = boxes() |> List.filter(fun box -> box.Visible && box.AccessibleName=tr label)
                        check ((visibleFields Strings.GroupTemplates.arguments).Length=1) "Only the app should show arguments"
                        let args = (visibleFields Strings.GroupTemplates.arguments).Head
                        check (not working.ReadOnly && working.Text="")
                              "The working directory should use a folder picker"
                        let pos (box:Control) = box.PointToScreen(Drawing.Point(box.Width/2,box.Height/2))
                        check (abs ((pos args).Y-(pos working).Y)<=2 && (pos args).X<(pos working).X) "Launch fields should share one row"
                        check (controls editor |> Seq.exists(function :? Label as label -> label.Text=Path.GetFileNameWithoutExtension(path) | _ -> false))
                              "The app label should omit the ordinal and extension"
                        check (controls editor |> Seq.exists(function :? PictureBox as icon -> icon.Visible && not(isNull icon.Image) | _ -> false))
                              "Missing application icon"
                        let button text = controls editor |> Seq.choose(fun control -> match control with :? SettingsIconButton as button when button.AccessibleName=text -> Some button | _ -> None) |> Seq.toList
                        let addButton = (button (tr Strings.GroupTemplates.addItem)).Head
                        addButton.PerformClick()
                        pumpUntil "No application menu opened" (fun () -> editor.AddMenu.Choice.IsSome)
                        editor.AddMenu.DropDown |> Option.iter(fun menu -> menu.Close())
                        check ((button (tr Strings.GroupTemplates.removeItem)).Length=2) "Cancelling added a blank item"
                        editor.AddMenu.UpdateApplications [path]
                        editor.AddMenu.Open(addButton.RectangleToScreen(addButton.ClientRectangle),[])
                        editor.AddMenu.Choice.Value.Choose(0)
                        Application.DoEvents()
                        check (targets().IsEmpty && (visibleFields Strings.GroupTemplates.arguments).Length=2)
                              "Picking an app should append an item without a path input"
                        let removeButtons() = button (tr Strings.GroupTemplates.removeItem)
                        let removeLast = removeButtons() |> List.last
                        editor.Activate()
                        let name = boxes() |> List.find(fun box -> box.AccessibleName=tr Strings.Common.name)
                        editor.ActiveControl <- removeLast
                        let mutable nameEntered = false
                        name.Enter.Add(fun _ -> nameEntered <- true)
                        removeLast.PerformClick()
                        Application.DoEvents()
                        check (not nameEntered && obj.ReferenceEquals(editor.ActiveControl,List.last (removeButtons()))) "Deleting the last row did not focus the previous row"
                        check ((visibleFields Strings.GroupTemplates.arguments).Length=1) "Removing the new template item changed the remaining targets"
                        let page = controls editor |> Seq.pick(fun control -> match control with :? SettingsPage as page -> Some page | _ -> None)
                        page.reveal name
                        name.Focus() |> ignore
                        Application.DoEvents()
                    for button in controls editor |> Seq.choose(fun control -> match control with :? Button as button when obj.ReferenceEquals(button,editor.AcceptButton) || obj.ReferenceEquals(button,editor.CancelButton) -> Some button | _ -> None) do
                        let bounds = editor.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))
                        check (editor.ClientRectangle.Contains bounds) "A template editor button was clipped"
                    use bitmap = new Drawing.Bitmap(editor.Width,editor.Height)
                    editor.DrawToBitmap(bitmap,Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height))
                    bitmap.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "group-template-editor-%s-%s.png" language theme))
                    if language="en" then
                        let removeButtons() = controls editor |> Seq.filter(fun c -> c.AccessibleName=tr Strings.GroupTemplates.removeItem) |> Seq.cast<Button> |> Seq.toList
                        let first,second = (removeButtons().Head,removeButtons().[1])
                        editor.ActiveControl <- first
                        first.PerformClick()
                        Application.DoEvents()
                        check (editor.ActiveControl=second) "Deleting the first row did not focus the next row"
                        second.PerformClick()
                        Application.DoEvents()
                        check (controls editor |> Seq.exists(fun c -> c.AccessibleName=tr Strings.GroupTemplates.addItem && c=editor.ActiveControl))
                              "Deleting every item should focus Add instead of reselecting the name"
                    editor.Close()
            finally
                api.setValue("language",language)
                api.setValue("tabThemeMode",theme)
        let savedRoot = Services.settings.root
        let recorded = ResizeArray<NoticeKind * string>()
        Notice.install(fun kind _ message -> recorded.Add(kind,message))
        try
            let badRoot = JObject(savedRoot)
            badRoot.["groupTemplates"] <- JObject(JProperty("version",99),JProperty("items",JArray()))
            Services.settings.root <- badRoot
            check (GroupTemplates.list().IsEmpty && GroupTemplates.list().IsEmpty)
                  "Corrupt or unsupported groupTemplates JSON did not return an empty list"
            let errorCount = recorded |> Seq.filter(fst >> (=) Error) |> Seq.length
            check (errorCount=1) (sprintf "Repeated GroupTemplates.list() emitted %d errors instead of 1" errorCount)
            GroupTemplates.delete "missing-template"
            let afterDelete = recorded |> Seq.filter(fst >> (=) Error) |> Seq.length
            check (afterDelete=2) "GroupTemplates.delete threw or failed to report an error on unsupported JSON"
        finally
            Services.settings.root <- savedRoot
            GroupTemplates.tryList() |> ignore
            Notice.install(fun _ _ _ -> ())
        use sizeEditor = new GroupTemplateEditor({id="size-check";name="Size";items=[WindowLaunch.item path]})
        let area = Screen.FromPoint(Cursor.Position).WorkingArea
        check (sizeEditor.MinimumSize.Width<=area.Width && sizeEditor.MinimumSize.Height<=area.Height)
              (sprintf "GroupTemplateEditor MinimumSize %A exceeded working area %A" sizeEditor.MinimumSize area.Size)
        use emptyTracker = new WindowLaunchTracker()
        let singleLauncher = new GroupTemplateLauncher(emptyTracker)
        let editTemplate = {id="reentrant-edit";name="Edit test";items=[WindowLaunch.item path]}
        let mutable sawOneEditor = false
        let mutable stayedSingle = false
        let mutable ticks = 0
        let openEditors() =
            Application.OpenForms |> Seq.cast<Form>
            |> Seq.choose(function :? GroupTemplateEditor as form when not form.IsDisposed -> Some form | _ -> None)
            |> Seq.toList
        use driver = new System.Windows.Forms.Timer(Interval=60)
        driver.Tick.Add(fun _ ->
            ticks <- ticks+1
            let editors = openEditors()
            if not editors.IsEmpty then
                driver.Stop()
                sawOneEditor <- editors.Length=1
                singleLauncher.Edit editTemplate
                stayedSingle <- (openEditors()).Length=1
                (singleLauncher :> IDisposable).Dispose()
            elif ticks>80 then
                driver.Stop())
        driver.Start()
        singleLauncher.Edit editTemplate
        driver.Stop()
        (singleLauncher :> IDisposable).Dispose()
        check (sawOneEditor && stayedSingle && (openEditors()).IsEmpty)
              "GroupTemplateLauncher.Edit stacked a second modal editor or Dispose left it open"
        for form in [keptA;keptB;apart] do form.Show()
        program.refresh()
        pumpUntil "Windows grouped before a restart were not put back together" (fun () ->
            match groupOf keptA.Handle,groupOf keptB.Handle,groupOf apart.Handle with
            | Some a,Some b,Some c -> obj.ReferenceEquals(a,b) && not(obj.ReferenceEquals(c,a))
            | _ -> false)
        check (((groupOf keptA.Handle).Value :?> GroupInfo).group.groupToken=4242) "A restored group did not keep its windows' saved group"
        // A group made by hand is one still when put back together, or auto grouping took new
        // windows into it; one that was not stays automatic.
        let keptGroup = (groupOf keptA.Handle).Value :?> GroupInfo
        let apartGroup = (groupOf apart.Handle).Value :?> GroupInfo
        check (keptGroup.group.isManual && not apartGroup.group.isManual) "A group made by hand was not one after a restart, or an automatic one became one"
        // Destroy only WindowTabs' group, leaving its application windows alive, as an update does.
        let beforeMode = keptGroup.isSuperBarEnabled
        keptGroup.isTaskbarChosen <- true
        let mutable prepared = false
        let keptAHwnd,keptBHwnd = keptA.Handle,keptB.Handle
        keptGroup.invokeGroup(fun () ->
            keptGroup.group.run(SetTabOrder [keptBHwnd;keptAHwnd])
            keptGroup.group.run(SetAutoHide "Always")
            keptGroup.group.alwaysOnTop <- true
            keptGroup.group.tabActivate(Tab keptBHwnd,false)
            dispatcher.Post(fun () -> prepared <- true))
        pumpUntil "Restart state was not prepared" (fun () -> prepared)
        let seen = typeof<Program.Program>.GetField("groupedThisRun",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(program) :?> Collections.Generic.HashSet<IntPtr>
        // Pause grouping while the old group exits so a timer tick cannot put its windows back
        // into `seen` before the simulated restart scan runs, without making `apart` untabbable.
        programApi.suspendTabMonitoring()
        try
            (keptGroup :> IGroup).destroy()
            pumpUntil "The old group did not exit" (fun () ->
                keptGroup.isExited && not (Services.desktop.groups.contains(fun group -> obj.ReferenceEquals(group,keptGroup))))
            check (not (GroupTopmost.marked keptA.Handle)) "Shutdown left a topmost marker on the application"
            for hwnd in [keptA.Handle;keptB.Handle] do seen.Remove hwnd |> ignore
        finally
            programApi.resumeTabMonitoring()
        pumpUntil "The group's windows were not restored after restart" (fun () ->
            match groupOf keptA.Handle,groupOf keptB.Handle with
            | Some a,Some b -> obj.ReferenceEquals(a,b) && not(obj.ReferenceEquals(a,keptGroup))
            | _ -> false)
        let rebuilt = (groupOf keptA.Handle).Value :?> GroupInfo
        let mutable restoredState = None
        rebuilt.invokeGroup(fun () ->
            let state = rebuilt.group.lorder.list,rebuilt.group.topWindow,rebuilt.group.menuChoices.autoHideMode,rebuilt.group.alwaysOnTop
            rebuilt.group.alwaysOnTop <- false
            dispatcher.Post(fun () -> restoredState <- Some state))
        pumpUntil "The restarted group did not report its state" (fun () -> restoredState.IsSome)
        check (restoredState.Value=([keptB.Handle;keptA.Handle],keptB.Handle,Some "Always",true))
              (sprintf "Restart lost tab order, selection or auto-hide: %A" restoredState)
        check (rebuilt.isTaskbarChosen && rebuilt.isSuperBarEnabled=beforeMode) "Restart lost the explicit taskbar combining choice"
        apartGroup.group.isManual <- true
        pumpUntil "A group made by hand did not mark its windows so" (fun () -> WindowGroupToken.madeByHand apart.Handle)
        apartGroup.group.isManual <- false
        pumpUntil "A group no longer made by hand left its windows marked" (fun () -> not (WindowGroupToken.madeByHand apart.Handle))
        let reopened = [reopenedA;reopenedB;late;stranger]
        for form in reopened do form.Show()
        check ((groupOf late.Handle).IsNone) "The late title window was discovered before its test"
        reopenedHandles <- reopened |> List.map(fun form -> form.Handle)
        program.refresh()
        let tokenOf hwnd = groupOf hwnd |> Option.map(fun group -> (group :?> GroupInfo).group.groupToken)
        pumpUntil "Windows opened again were not put back into their remembered group" (fun () ->
            tokenOf reopenedA.Handle=Some 5151 && tokenOf reopenedB.Handle=Some 5151 && (tokenOf late.Handle).IsSome && (tokenOf stranger.Handle).IsSome)
        check (obj.ReferenceEquals((groupOf reopenedA.Handle).Value,(groupOf reopenedB.Handle).Value)) "Windows of one remembered group were split"
        check (tokenOf stranger.Handle<>Some 5151 && tokenOf late.Handle<>Some 5151) "A window with no remembered title joined a remembered group"
        // Capture A's initial title before the test renames it, independently of the debounce timer.
        program.rememberGroups()
        late.Text <- "Remembered C"
        pumpUntil "A window whose title settled late did not join its remembered group" (fun () -> tokenOf late.Handle=Some 5151)
        check (tokenOf stranger.Handle<>Some 5151) "A window with no remembered title joined a remembered group"
        // A restored group is recorded when it changes, not on a timer: a new title is saved.
        reopenedA.Text <- "Renamed A"
        // The old title goes with it: a window still open is not known by every title it had, or
        // a browser's new tab went back into the group.
        pumpUntil "A title change in a remembered group was not recorded, or the old title was kept" (fun () ->
            runtimeSettings.rememberedGroups |> List.exists(fun group ->
                group.id=5151 && List.contains { app=app; title="Renamed A" } group.members
                && List.contains { app=app; title="Remembered C" } group.members
                && not (List.contains { app=app; title="Remembered A" } group.members)) &&
            (program :> IProgram).handMadeGroups() |> List.exists(fun (id,_,members) ->
                id=5151 && members |> List.exists(fun (_,title,hwnd,_) -> title="Remembered C" && hwnd=late.Handle)))
        // A window of a group made by hand that closes stays in the group's record, to come back to
        // it, and App rules is told so it shows the window as closed.
        let announced = ref 0
        use watch = api.notifyValue "rememberedGroups" (fun _ -> announced.Value <- announced.Value+1)
        let lateHandle = late.Handle
        late.Close()
        // The hidden desktop has no shell to deliver the close notification.
        program.receive(Program.ProgramInput.ShellEvent(lateHandle,ShellEvent.HSHELL_WINDOWDESTROYED))
        pumpUntil "Closing a window of a group made by hand did not tell App rules" (fun () ->
            announced.Value>0 &&
            (program :> IProgram).handMadeGroups() |> List.exists(fun (id,_,members) ->
                id=5151 && members |> List.exists(fun (_,title,hwnd,_) -> title="Remembered C" && hwnd=IntPtr.Zero)))
        // Closed by hand rather than by Windows signing out, it leaves the group once the grace is
        // over, as a tab dragged out does.
        pumpUntil "A window closed by hand stayed in its group's record" (fun () ->
            runtimeSettings.rememberedGroups |> List.exists(fun group ->
                group.id=5151 && not (List.contains { app=app; title="Remembered C" } group.members)))
        // A new window with the title a window of the group has now is a new one, as every Neovide
        // opens showing its install folder: it stays out, and the title is no longer one to match by.
        twinHandles.Value <- [twin.Handle]
        twin.Show()
        program.refresh()
        pumpUntil "A window with a title another window had was not grouped" (fun () -> (tokenOf twin.Handle).IsSome)
        let settleTwin = Diagnostics.Stopwatch.StartNew()
        while settleTwin.ElapsedMilliseconds<1500L do Application.DoEvents(); Threading.Thread.Sleep(20)
        let twinTitle = { app=app; title="Remembered B" }
        check (tokenOf twin.Handle<>Some 5151) "A new window joined a group made by hand by a title another window had"
        pumpUntil "A title two windows had at once was kept or matched by" (fun () ->
            List.contains twinTitle runtimeSettings.sharedTitles &&
            runtimeSettings.rememberedGroups |> List.forall(fun group -> not (List.contains twinTitle group.members)))
        // App rules shows the group as it is: its open windows, the one whose title is no longer
        // kept among them, said not to come back after a restart; its closed ones after them.
        do
            let shown = (program :> IProgram).handMadeGroups() |> List.tryFind(fun (id,_,_) -> id=5151) |> Option.map(fun (_,_,members) -> members) |> Option.defaultValue []
            let openOnes = shown |> List.filter(fun (_,_,hwnd,_) -> hwnd<>IntPtr.Zero)
            check (openOnes |> List.exists(fun (_,_,hwnd,status) -> hwnd=reopenedB.Handle && status=GroupRestoreStatus.SharedTitle))
                  (sprintf "An open window of the group whose title is no longer kept is missing or said to come back: %A" shown)
            check (openOnes |> List.exists(fun (_,_,hwnd,status) -> hwnd=reopenedA.Handle && status=GroupRestoreStatus.Remembered))
                  (sprintf "An open window of the group that is kept is missing or said not to come back: %A" shown)
            let owner = (groupOf reopenedB.Handle).Value :?> GroupInfo
            owner.allowTemporaryTab reopenedB.Handle
            try
                check (programApi.handMadeGroups() |> List.exists(fun (id,_,members) ->
                    id=5151 && members |> List.exists(fun (_,_,hwnd,status) ->
                        hwnd=reopenedB.Handle && status=GroupRestoreStatus.Temporary)))
                    "A shared title hid the temporary grouping reason"
            finally owner.clearTemporaryTab reopenedB.Handle
            let firstClosed = shown |> List.tryFindIndex(fun (_,_,hwnd,_) -> hwnd=IntPtr.Zero)
            let lastOpen = shown |> List.tryFindIndexBack(fun (_,_,hwnd,_) -> hwnd<>IntPtr.Zero)
            check (match firstClosed,lastOpen with Some closed,Some opened -> opened<closed | _ -> true)
                  (sprintf "The group's closed windows are not after its open ones: %A" shown)
        twin.Text <- "Different title"
        program.rememberGroups()
        check (programApi.handMadeGroups() |> List.exists(fun (id,_,members) ->
            id=5151 && members |> List.exists(fun (_,_,hwnd,status) ->
                hwnd=reopenedB.Handle && status=GroupRestoreStatus.PreviouslyShared)))
            "A historical title collision still appeared as a current duplicate"
        pumpUntil "The original window did not reclaim its unique title" (fun () ->
            not (List.contains twinTitle runtimeSettings.sharedTitles) &&
            RememberedGroups.find runtimeSettings.rememberedGroups twinTitle=Some 5151)
        // Reusing a remembered strip without moving any tabs must still leave the manual list.
        do
            let owner = (groupOf reopenedA.Handle).Value :?> GroupInfo
            let members = (owner :> IGroup).windows.list
            let row = GroupDraft.ofGroup owner.hwnd members Set.empty GroupLayout.Single
            let draft = {DesktopDraft.ofDesktop [row] [] with manual=Map.ofList [owner.hwnd,5151]}
            let organized = DesktopDraft.groupByApp (fun _ -> "fixture") draft
            let mutable applied = false
            program.applyGroupEdits(DesktopPlan.make draft organized,fun _ -> applied <- true)
            pumpUntil "Group by app kept the manual flag on a restored strip" (fun () ->
                applied && not owner.group.isManual && members |> List.forall(WindowGroupToken.madeByHand >> not))
            program.rememberGroups()
            check (runtimeSettings.rememberedGroups |> List.forall(fun group -> group.id<>5151)
                   && (program :> IProgram).handMadeGroups() |> List.forall(fun (id,_,_) -> id<>5151)
                   && members |> List.forall(fun hwnd -> tokenOf hwnd=Some 5151))
                  "The manual group returned on the next scan or Group by app detached its windows"
            owner.group.isManual <- true
            program.rememberGroups()
        // A picture for a group's taskbar button is kept for that group, whichever of its windows
        // it was chosen from, and the default comes back on request.
        (program :> IProgram).setGroupIcon(reopenedA.Handle,Some @"C:\icons\work.ico")
        check ((program :> IProgram).groupIcon reopenedB.Handle=Some @"C:\icons\work.ico" && runtimeSettings.groupIcons.TryFind "hand:5151"=Some @"C:\icons\work.ico")
              "A group's taskbar picture was not kept for the group"
        (program :> IProgram).setGroupIcon(reopenedB.Handle,None)
        check ((program :> IProgram).groupIcon reopenedA.Handle=None && runtimeSettings.groupIcons.IsEmpty) "Restoring a group's taskbar picture left it set"
        // Set again, it goes with the group when the group is taken apart below.
        (program :> IProgram).setGroupIcon(reopenedA.Handle,Some @"C:\icons\work.ico")
        // Ungroup from App rules takes the group apart for good: its windows part, and it is
        // neither recorded again as they leave nor put back together. The shell reports a window
        // as destroyed when a group with combined taskbar icons takes its button; a window still
        // there stays one already grouped this run, not one to put back in its saved group.
        for hwnd in [reopenedA.Handle;reopenedB.Handle;lateHandle] do
            program.receive(Program.ProgramInput.ShellEvent(hwnd,ShellEvent.HSHELL_WINDOWDESTROYED))
        (program :> IProgram).ungroupHandMade 5151
        let together() =
            [reopenedA.Handle;reopenedB.Handle;lateHandle] |> List.choose groupOf |> List.countBy id |> List.exists(fun (_,count) -> count>1)
        pumpUntil "Ungrouping a remembered group left its windows together" (fun () -> not (together()))
        let settle = Diagnostics.Stopwatch.StartNew()
        while settle.ElapsedMilliseconds<1500L do Application.DoEvents(); Threading.Thread.Sleep(20)
        check (not (together()) && runtimeSettings.rememberedGroups |> List.forall(fun group -> group.id<>5151)
               && [reopenedA.Handle;reopenedB.Handle;lateHandle] |> List.forall(fun hwnd -> WindowGroupToken.read hwnd<>Some 5151))
              (sprintf "An ungrouped group came back: together %b, remembered %A" (together()) (runtimeSettings.rememberedGroups |> List.map(fun group -> group.id)))
        check (runtimeSettings.groupIcons.TryFind "hand:5151"=None) "An ungrouped group's taskbar picture was kept"
        restoring <- false
        program.refresh()
        pumpUntil "Restored fixture windows did not leave their groups" (fun () ->
            restoredHandles @ reopenedHandles @ twinHandles.Value |> List.forall(fun hwnd -> (groupOf hwnd).IsNone))
        let manual = Services.desktop.createGroup(false) :?> GroupInfo
        for hwnd in handles do (manual :> IGroup).addWindow(hwnd,false)
        pumpUntil "Runtime manual group did not settle" (fun () -> nativeWindows manual |> List.length = 2)
        try
            let mutable disabledDuringRegroup = false
            use tabChoice = api.notifyValue "excludedPaths" (fun value ->
                if (value :?> Set2<string>).contains path then disabledDuringRegroup <- true)
            // The same application also has a protected group while the editor changes its rules.
            use protectedA = new Form(ShowInTaskbar=false)
            use protectedB = new Form(ShowInTaskbar=false)
            let protectedWindows = [protectedA.Handle;protectedB.Handle]
            let protectedGroup = Services.desktop.createGroup(false) :?> GroupInfo
            protectedGroup.group.isManual <- true
            for hwnd in protectedWindows do
                templateHandles.Add hwnd
                (protectedGroup :> IGroup).addWindow(hwnd,false)
            let checkProtected reason =
                check (Set.ofList (nativeWindows protectedGroup)=Set.ofList protectedWindows &&
                       protectedWindows |> List.forall(fun hwnd -> (groupOf hwnd).Value.hwnd=protectedGroup.hwnd)) reason
            pumpUntil "Manual fixture did not settle" (fun () -> (nativeWindows protectedGroup).Length=2)
            use detached = new Form(ShowInTaskbar=false)
            let detachedHwnd = detached.Handle
            templateHandles.Add detachedHwnd
            program.updateChangedWindows [|detachedHwnd|]
            pumpUntil "Detached window was not discovered" (fun () -> (groupOf detachedHwnd).IsSome)
            let solo = (groupOf detachedHwnd).Value :?> GroupInfo
            solo.group.isManual <- true
            pumpUntil "Detached window was not alone" (fun () -> nativeWindows solo=[detachedHwnd])
            programApi.setAutoGroupingEnabled path true
            pumpUntil "Enabling auto-group skipped a detached singleton" (fun () ->
                groupOf detachedHwnd |> Option.exists(fun group ->
                    let info = group :?> GroupInfo
                    not info.group.isManual && List.contains detachedHwnd (nativeWindows info)))
            templateHandles.Remove detachedHwnd |> ignore
            detached.Dispose()
            checkProtected "Enabling automatic grouping split a same-app manual group"
            use form = new Form(ClientSize=Drawing.Size(900,320),ShowInTaskbar=false)
            let editor = new AppGroupingRulesView(Dock=DockStyle.Fill)
            form.Controls.Add(editor)
            form.Show()
            let rec controls (control:Control) = seq {
                yield control
                for child in control.Controls do yield! controls child }
            let click text =
                controls editor |> Seq.pick(function :? Button as button when button.Text=text -> Some button | _ -> None) |> fun button -> button.PerformClick()
            let selectApp target =
                pumpUntil "The application menu scan did not find the fixture app" (fun () -> Array.contains path editor.AddMenu.Applications)
                let tree = controls editor |> Seq.pick(function :? SettingsTreeList as tree -> Some tree | _ -> None)
                let targets = api.getValue("appGroupingTargets") :?> AppGroupingTarget list
                let root = tree.Roots.[targets |> List.findIndex(fun group -> group.id=target)]
                // The "+" after the group's apps opens the list of apps to add.
                let addAt = typeof<SettingsTreeList>.GetMethod("chipAddAt",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                let point =
                    seq { for y in 0..2..tree.Height-1 do for x in 0..2..tree.Width-1 -> Drawing.Point(x,y) }
                    |> Seq.find(fun point -> tree.ItemAt(point) |> Option.exists(fun row -> obj.ReferenceEquals(row,root))
                                             && not(isNull (addAt.Invoke(tree,[|box point|]))))
                let mouse = new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)
                let previous = editor.AddMenu.Choice
                typeof<SettingsTreeList>.GetMethod("OnMouseDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).Invoke(tree,[|box mouse|]) |> ignore
                pumpUntil "The refreshed application menu did not open" (fun () ->
                    editor.AddMenu.Choice |> Option.exists(fun choice -> previous<>Some choice))
                editor.AddMenu.Choice.Value.SelectedIndex <- Array.findIndex ((=)path) editor.AddMenu.Shown
                editor.AddMenu.DropDown |> Option.iter(fun window -> window.Close())
            let waitForTarget target =
                pumpUntil "Editing a rule did not regroup existing HWNDs through the production adapter" (fun () ->
                    let groups = Services.desktop.groups.list |> List.map(fun group -> group :?> GroupInfo)
                    let matching = groups |> List.filter(fun group -> group.ruleGroupId=Some target)
                    let moved = matching |> List.collect nativeWindows
                    handles |> List.forall(fun hwnd -> List.contains hwnd moved && (groups |> List.forall(fun group ->
                        not((group :> IGroup).windows.contains((=)hwnd)) || group.ruleGroupId=Some target))))
            click (tr Strings.AppRules.addGroup)
            let firstTarget = (api.getValue("appGroupingTargets") :?> AppGroupingTarget list).Head.id
            use single = new Form(ShowInTaskbar=false)
            templateHandles.Add single.Handle
            program.updateChangedWindows [|single.Handle|]
            pumpUntil "Singleton was not discovered" (fun () -> (groupOf single.Handle).IsSome)
            let alone = (groupOf single.Handle).Value :?> GroupInfo
            alone.group.isManual <- true
            pumpUntil "Manual singleton was not ready" (fun () -> nativeWindows alone=[single.Handle])
            selectApp firstTarget
            waitForTarget firstTarget
            programApi.setAutoGroupingEnabled path false
            let locked = programApi.autoGroupingForApp path
            check (locked.selected && not locked.editable && not locked.effective)
                  "An all-windows rule lost or applied the saved auto-group choice"
            pumpUntil "An enabled rule skipped an unremembered manual singleton" (fun () ->
                groupOf single.Handle |> Option.exists(fun g -> (g :?> GroupInfo).ruleGroupId=Some firstTarget))
            templateHandles.Remove single.Handle |> ignore
            single.Dispose()
            checkProtected "A new rule took windows out of a manual group"
            // #208: the old member and a relaunched app can have the same rule but separate
            // groups. Explorer returns unknown several times without any further window event.
            do
                use a = new Form(ShowInTaskbar=false)
                use b = new Form(ShowInTaskbar=false)
                let pair = [a.Handle;b.Handle]
                for hwnd in pair do
                    mergeReads.[hwnd] <- 0
                    templateHandles.Add hwnd
                    let group = Services.desktop.createGroup(false) :?> GroupInfo
                    group.ruleGroupId <- Some firstTarget
                    (group :> IGroup).addWindow(hwnd,false)
                pumpUntil "Split rule groups were not ready" (fun () ->
                    pair |> List.forall(fun h -> groupOf h |> Option.exists(fun g -> nativeWindows (g :?> GroupInfo)=[h])))
                program.updateChangedWindows(Array.ofList pair)
                pumpUntil "Desktop checks stopped after repeated unknown answers" (fun () ->
                    pair |> List.forall(fun h -> mergeReads.[h]>=3))
                check ((groupOf a.Handle).Value.hwnd<>(groupOf b.Handle).Value.hwnd) "Unknown desktops were merged"
                pumpUntil "Recovered rule members did not reunite automatically" (fun () ->
                    groupOf a.Handle |> Option.exists(fun g -> Set.ofList(nativeWindows (g :?> GroupInfo))=Set.ofList pair))
                checkProtected "Desktop recovery took windows from a manual group"
                for h in pair do templateHandles.Remove h |> ignore
            do
                use lone = new Form(ShowInTaskbar=false)
                use left = new Form(ShowInTaskbar=false)
                use right = new Form(ShowInTaskbar=false)
                let restarted = [lone.Handle,6551;left.Handle,6552;right.Handle,6552]
                for hwnd,token in restarted do
                    WindowGroupToken.save hwnd token
                    WindowGroupToken.saveMadeByHand hwnd true
                    templateHandles.Add hwnd
                program.updateChangedWindows(restarted |> List.map fst |> Array.ofList)
                pumpUntil "Restoring manual tokens lost the singleton rule or split a protected pair" (fun () ->
                    (groupOf lone.Handle |> Option.exists(fun g -> (g :?> GroupInfo).ruleGroupId=Some firstTarget && not (WindowGroupToken.madeByHand lone.Handle))) &&
                    (groupOf left.Handle |> Option.exists(fun g -> (g :?> GroupInfo).group.isManual && g.windows.contains((=)right.Handle))))
                for hwnd,_ in restarted do templateHandles.Remove hwnd |> ignore
            click (tr Strings.AppRules.addGroup)
            let secondTarget = (api.getValue("appGroupingTargets") :?> AppGroupingTarget list) |> List.last |> fun group -> group.id
            selectApp secondTarget
            waitForTarget secondTarget
            let root = api.root
            let before = AppGroupingRules.read root
            for rules in [before |> List.map(fun rule -> {rule with enabled=false}); []] do
                root.["appGroupingRules"] <- AppGroupingRules.write rules
                api.root <- root
                check ((programApi.autoGroupingForApp path).effective)
                      "Disabling or removing the rule did not resume auto-group"
            let renamedRules = before |> List.map(fun rule -> {rule with field=RuleField.TabTitle; title="game"; matchType=3})
            root.["appGroupingRules"] <- AppGroupingRules.write renamedRules
            api.root <- root
            check ((programApi.autoGroupingForApp path).effective) "A title rule blocked auto-group for unmatched windows"
            for hwnd in handles do (program :> IProgram).setWindowNameOverride(hwnd,Some "game")
            waitForTarget secondTarget
            for hwnd in handles do
                check ((program :> IProgram).getWindowNameOverride hwnd=Some "game") "Regrouping lost the custom title"
                check ((program.tryGroupingRule(OS().windowFromHwnd hwnd)).IsSome) "The production rule matcher did not recognize the custom title"
            let ruleOwners = handles |> List.map(fun hwnd -> (groupOf hwnd).Value.hwnd)
            programApi.setWindowNameOverride(protectedA.Handle,Some "game")
            checkProtected "A matching tab title took a window from a manual group"
            check (handles |> List.map(fun hwnd -> (groupOf hwnd).Value.hwnd) = ruleOwners)
                "Renaming a manual tab disturbed other windows of its application"
            programApi.setWindowNameOverride(handles.Head,Some "unmatched")
            pumpUntil "A renamed automatic tab did not leave its rule" (fun () ->
                groupOf handles.Head |> Option.exists(fun owner -> (owner :?> GroupInfo).ruleGroupId.IsNone))
            check ((groupOf handles.Tail.Head).Value.hwnd=ruleOwners.Tail.Head)
                "Renaming one automatic tab moved its peer"
            programApi.setWindowNameOverride(handles.Head,Some "game")
            waitForTarget secondTarget
            programApi.setWindowNameOverride(protectedA.Handle,None)
            for hwnd in protectedWindows do templateHandles.Remove hwnd |> ignore
            program.refresh()
            pumpUntil "The manual title fixture still appeared in Switch groups" (fun () ->
                protectedWindows |> List.forall(fun hwnd -> (groupOf hwnd).IsNone))
            let cellField = typeof<Program.Program>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic) |> Array.find(fun field -> field.Name.StartsWith "tabSearchCell")
            let currentSearch() =
                let cell = cellField.GetValue(program)
                cell.GetType().GetProperty("value").GetValue(cell) :?> TabSearchForm option
            // Switch groups: a live named rule group is listed, Alt+Enter binds a shortcut carrying
            // its ruleGroupId, and toggling between Command palette and Switch groups replaces cleanly.
            do
                program.togglePalette (Some ActionScope)
                program.togglePalette (Some GroupScope)
                let search = currentSearch().Value
                check (search.Scope=GroupScope) "Switch groups did not replace the open command palette"
                search.Query <- "game"
                Application.DoEvents()
                check (search.Selected.IsSome && search.Selected.Value.title.Contains "game")
                      (sprintf "Switch groups did not list the live rule group: %A" search.Selected)
                search.BeginAssign()
                let editor = match search.ShortcutEditor with Some editor -> editor | None -> failwith "Alt+Enter on a group opened no key box"
                let code = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F8)
                let mutable message = Message()
                let processKey = editor.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
                processKey.Invoke(editor,[|box message;box (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F8)|]) |> ignore
                Application.DoEvents()
                let saved = programApi.groupShortcuts() |> List.tryFind(fun shortcut -> shortcut.code=code)
                let said = editor.Message
                program.togglePalette (Some GroupScope)
                check (currentSearch().IsNone) "Toggling Switch groups again did not close it"
                check (saved.IsSome && saved.Value.ruleGroupId=secondTarget) (sprintf "A key given in Switch groups did not keep ruleGroupId=%s: %A (box said %A)" secondTarget saved said)
                // Pressing the group shortcut raises the target group's front window above other windows.
                first.Show()
                second.Show()
                use other = new Form(Text="Other foreground",StartPosition=FormStartPosition.Manual,Location=Drawing.Point(40,40),Size=Drawing.Size(200,140))
                other.Show()
                OS().windowFromHwnd(other.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
                Application.DoEvents()
                let zdepth hwnd = OS().windowZorders.tryFind(hwnd).def(Int32.MaxValue)
                check (handles |> List.forall(fun hwnd -> zdepth other.Handle < zdepth hwnd)) "Setup window was not above the target group"
                saved |> Option.iter program.switchToGroup
                pumpUntil "Group shortcut did not raise the target group above other windows" (fun () ->
                    handles |> List.exists(fun hwnd -> zdepth hwnd < zdepth other.Handle))
                // Pressing a shortcut whose rule group is not open shows a notice without crashing.
                program.switchToGroup { ruleGroupId="missing-rule-group"; groupToken=0; paths=[]; titles=[]; label="Missing group"; code=0 }
                Application.DoEvents()
                // Releasing a conflicting twin window shortcut removes only that code, leaving the other twin's key intact.
                let twinCode1 = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F6)
                let twinCode2 = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F7)
                let twinRoot = api.root
                twinRoot.["windowShortcuts"] <- WindowShortcuts.write [{ path=exePath; title="Twin"; code=twinCode1 };{ path=exePath; title="Twin"; code=twinCode2 }]
                api.root <- twinRoot
                let holder = (programApi.shortcutHolder twinCode1).Value
                holder.release()
                let remaining = programApi.windowShortcuts()
                check (remaining |> List.exists(fun s -> s.code=twinCode2) && remaining |> List.forall(fun s -> s.code<>twinCode1))
                      (sprintf "Releasing one twin window shortcut did not keep the other: %A" remaining)
                programApi.setWindowShortcut { path=exePath; title="Twin"; code=0 } |> ignore
                saved |> Option.iter(fun shortcut -> programApi.setGroupShortcut { shortcut with code=0 } |> ignore)
                check (string (runtimeSettings :> ISettings).root.["groupShortcuts"] |> fun text -> not (text.Contains secondTarget)) "Clearing a group shortcut did not remove it from settings"
            let dragged = Services.desktop.createGroup(false) :?> GroupInfo
            dragged.group.isManual <- true
            let draggedId = dragged.group.groupToken
            for hwnd in handles do
                let source = Services.desktop.groups.list |> List.find(fun group -> group.windows.contains((=)hwnd)) :?> GroupInfo
                dragged.addAfterDetaching(source,hwnd)
            pumpUntil "The manual drag fixture did not settle" (fun () -> nativeWindows dragged |> List.length = handles.Length)
            pumpUntil "The two-tab group did not publish its membership" (fun () -> (dragged :> IGroup).windows.count=handles.Length)
            do
                let settings = runtimeSettings :> ISettings
                let preference = settings.getValue "tabSearchScope"
                settings.setValue("tabSearchScope",box "All")
                try
                    let memberWindow = handles.Head
                    let group = dragged :> IGroup
                    programApi.switchGroupWindows memberWindow
                    let picker = currentSearch() |> Option.defaultWith(fun () -> failwith "No window picker opened for the two-tab group")
                    let results = picker.Results |> List.map(fun entry -> entry.hwnd)
                    check (picker.FixedGroup=Some group.hwnd && picker.Scope=GroupTabs && Set.ofList results=Set.ofList group.windows.list)
                          "The dedicated window picker did not show exactly the target group's tabs"
                    picker.SwitchScope()
                    check (picker.Scope=GroupTabs && not (picker.HasScope AllTabs)) "The dedicated window picker escaped to all windows"
                    picker.Query <- "group-only filter"
                    program.togglePalette None
                    let normal = currentSearch().Value
                    check (normal.FixedGroup.IsNone && normal.Scope=AllTabs && normal.Query<>"group-only filter" &&
                           settings.getValue "tabSearchScope"=box "All") "The group picker changed regular window search"
                    normal.Close()
                finally settings.setValue("tabSearchScope",preference)
            (program :> IProgram).ungroupHandMade draggedId
            pumpUntil "A matching rule immediately undid manual Ungroup" (fun () ->
                handles |> List.forall(fun hwnd ->
                    groupOf hwnd |> Option.exists(fun owner ->
                        let info = owner :?> GroupInfo
                        info.group.isManual && info.group.groupToken<>draggedId &&
                        info.ruleGroupId.IsNone && owner.windows.list=[hwnd])))
            check (runtimeSettings.rememberedGroups |> List.forall(fun group -> group.id<>draggedId))
                "Ungroup retained the original manual group record"
            use fresh = new Form(ShowInTaskbar=false)
            templateHandles.Add fresh.Handle
            programApi.setWindowNameOverride(fresh.Handle,Some "game")
            program.refresh()
            pumpUntil "Ungroup disabled the rule for future windows" (fun () ->
                groupOf fresh.Handle |> Option.exists(fun owner ->
                    (owner :?> GroupInfo).ruleGroupId=Some secondTarget && owner.windows.list=[fresh.Handle]))
            templateHandles.Remove fresh.Handle |> ignore
            program.refresh()
            check (not disabledDuringRegroup && filter.getIsTabbingEnabledForProcess path) "Rule editing transiently disabled the application's tabs"
            check (handles |> List.forall WinUserApi.IsWindow) "Rule editing destroyed an application HWND"
            form.Close()
            // Save through the real editor, then launch actual child processes through the production service.
            do
                use sourceA = new Form(Text="Template capture A",ShowInTaskbar=false)
                use sourceB = new Form(Text="Template capture B",ShowInTaskbar=false)
                templateHandles.Add sourceA.Handle
                templateHandles.Add sourceB.Handle
                sourceA.Show()
                sourceB.Show()
                program.refresh()
                pumpUntil "Template source windows were not discovered" (fun () -> (groupOf sourceA.Handle).IsSome && (groupOf sourceB.Handle).IsSome)
                let destination = Services.desktop.createGroup false :?> GroupInfo
                destination.group.isManual <- true
                for hwnd in [sourceA.Handle;sourceB.Handle] do
                    destination.addAfterDetaching((groupOf hwnd).Value :?> GroupInfo,hwnd)
                pumpUntil "Template source group did not combine" (fun () ->
                    [sourceA.Handle;sourceB.Handle] |> List.forall(fun hwnd -> groupOf hwnd |> Option.exists(fun group -> group.hwnd=destination.hwnd)))
                pumpUntil "Template source transfer was not acknowledged" (fun () -> (nativeWindows destination).Length=2)
                use host = new Form(ShowInTaskbar=false,Width=1000,Height=720)
                let page = WorkspaceView()
                host.Controls.Add(page.panel)
                SettingsUi.apply host
                host.Show()
                let mutable saved = false
                use saveWatch = new System.Windows.Forms.Timer(Interval=100)
                saveWatch.Tick.Add(fun _ ->
                    Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(fun form -> match form with :? GroupTemplateEditor as editor -> Some editor | _ -> None)
                    |> Option.iter(fun editor ->
                        saveWatch.Stop()
                        let rec descendants (control:Control) = seq { yield control; for child in control.Controls |> Seq.cast<Control> do yield! descendants child }
                        let boxes = descendants editor |> Seq.choose(fun control -> match control with :? TextBox as box -> Some box | _ -> None) |> Seq.toList
                        (boxes |> List.find(fun box -> box.AccessibleName=tr Strings.Common.name)).Text <- "Native launch round trip"
                        boxes |> List.filter(fun box -> box.AccessibleName=tr Strings.GroupTemplates.arguments)
                        |> List.iteri(fun i box -> box.Text <- sprintf "--template-child %d" i)
                        (boxes |> List.find(fun box -> box.AccessibleName=tr Strings.GroupTemplates.directory)).Text <- Path.GetTempPath()
                        editor.AcceptButton.PerformClick()
                        saved <- editor.Saved.IsSome))
                saveWatch.Start()
                let previousNames = GroupTemplates.list() |> List.map(fun t -> t.name)
                page.saveTemplateButton.PerformClick()
                pumpUntil "No group search opened for saving" (fun () -> (currentSearch()).IsSome)
                let picker = currentSearch().Value
                check (picker.Scope=GroupScope && picker.Query="") "Saving reused the switch group's filter"
                picker.Query <- "Template capture A"
                Application.DoEvents()
                check (picker.Selected |> Option.exists(fun entry -> entry.hwnd=IntPtr(destination.group.groupToken))) "Group search missed the template source"
                picker.BeginAssign()
                check picker.ShortcutEditor.IsNone "Saving exposed group shortcut editing"
                picker.Accept()
                pumpUntil "Group picker did not save directly" (fun () -> saved || not (isNull page.templateList.SelectedItem))
                check (not saved && not (List.contains page.templateList.SelectedItem.Text previousNames)) "Saving should assign distinct names without editing"
                program.togglePalette (Some GroupScope)
                check (currentSearch().Value.Query="game") "Saving replaced the switch group's search history"
                currentSearch().Value.Close()
                let row = page.templateList.SelectedItem
                check (not page.templateList.ShowHeader && not (isNull row.Icon) && row.MoreIcons.IsEmpty &&
                       page.templateList.IconsAfterName && row.value 1=Path.GetFileNameWithoutExtension(path)+" ×2" &&
                       page.templateList.ColumnSpans.Length=3)
                      "Repeated launches should share an icon and show their count inline without a total column"
                do
                    let list = page.templateList
                    use bitmap = new Drawing.Bitmap(list.Width,list.Height)
                    list.DrawToBitmap(bitmap,list.ClientRectangle)
                    bitmap.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-template-list.png"))
                programApi.editGroupTemplate (page.templateList.SelectedItem.Tag :?> string)
                pumpUntil "Template editor did not save the recipe" (fun () -> saved)
                let recipe = GroupTemplates.list() |> List.find(fun template -> template.name="Native launch round trip")
                check (recipe.items.Length=2) "Saving the current group lost a member"
                check (recipe.items.Head.directory=Path.GetTempPath()) "The typed working directory was not saved"
                sourceA.Close()
                sourceB.Close()
                templateHandles.Clear()
                program.refresh()
                let children = Collections.Generic.Dictionary<int,Diagnostics.Process>()
                // A distinct executable lets the workspace launch the missing middle tab without arguments.
                let middle = Path.Combine(Path.GetDirectoryName(path),"WorkspaceChild-"+Guid.NewGuid().ToString("N")+".exe")
                use discovery = new System.Windows.Forms.Timer(Interval=100)
                discovery.Tick.Add(fun _ ->
                    for window in OS().windowsInZorder.list do
                        if window.text.StartsWith("WindowTabs template child ",StringComparison.Ordinal) then
                            if not(children.ContainsKey window.pid.pid) then children.[window.pid.pid] <- Diagnostics.Process.GetProcessById window.pid.pid
                            if not(templateHandles.Contains window.hwnd) then templateHandles.Add window.hwnd
                    program.refresh())
                discovery.Start()
                try
                    check (page.openTemplateButton.Text=tr Strings.GroupTemplates.launchNewGroup &&
                           Strings.GroupTemplates.launchNewGroup.en="Launch new group") "Wrong template action caption"
                    check (page.openTemplateButton.Enabled && page.templateList.SelectedItem.Tag=box recipe.id) "New template was not ready to open"
                    page.openTemplateButton.PerformClick()
                    pumpUntil "Real template launches did not form an ordered group" (fun () ->
                        templateHandles.Count=2 &&
                        match groupOf templateHandles.[0],groupOf templateHandles.[1] with
                        | Some a,Some b -> a.hwnd=b.hwnd && a.windows.list |> List.map(fun hwnd -> OS().windowFromHwnd(hwnd).text) = ["WindowTabs template child 0";"WindowTabs template child 1"]
                        | _ -> false)
                    let launcherField = typeof<Program.Program>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic) |> Array.find(fun field -> field.FieldType=typeof<WindowLaunchTracker>)
                    let launcher = launcherField.GetValue(program) :?> WindowLaunchTracker
                    pumpUntil "Real template launch did not acknowledge completion" (fun () -> not launcher.IsBusy)
                    check ((nativeWindows ((groupOf templateHandles.[0]).Value :?> GroupInfo)).Length=2) "Template completion preceded native grouping"
                    printfn "PASS: group template save, close source, real process launch, ordered native grouping and completion."
                    File.Copy(path,middle)
                    let title suffix = "WindowTabs template child "+suffix
                    let first = templateHandles |> Seq.find(fun hwnd -> OS().windowFromHwnd(hwnd).text=title "0")
                    let oldGroup = (groupOf first).Value :?> GroupInfo
                    let ws = Workspace(name="Manual restore with a missing middle tab")
                    let saved = WorkspaceGroup(name="Ordered",placement=OS().windowFromHwnd(first).placement)
                    for index,(suffix,file) in List.indexed ["0",path;"middle",middle;"1",path] do
                        saved.addWindow(WorkspaceWindow(name=suffix,title=title suffix,processPath=file,zorder=index,
                                                        matchType=WorkspaceWindowTitleMatchType.ExactMatch))
                    ws.addGroup saved
                    page.wm.addWorkspace ws
                    Application.DoEvents()
                    check (page.restoreButton.Enabled && page.wm.autoLaunchMissing) "Workspace was not ready for automatic launch"
                    program.restoreWorkspaceNamed ws.name
                    program.restoreWorkspaceNamed ws.name
                    check (not page.restoreButton.Enabled) "A second restore was available while the command was pending"
                    pumpUntil "The manual restore never completed" (fun () -> page.restoreButton.Enabled)
                    let expected = ["0";"middle";"1"] |> List.map title
                    let ordered =
                        match groupOf first with
                        | Some (:? GroupInfo as info) when info.hwnd<>oldGroup.hwnd && info.group.isManual ->
                            let mutable answer = None
                            info.invokeGroup(fun () ->
                                let order = info.group.lorder.list
                                dispatcher.Post(fun () -> answer <- Some order))
                            pumpUntil "Restored group did not answer" (fun () -> answer.IsSome || info.isExited)
                            answer |> Option.exists(fun order -> (order |> List.map(fun hwnd -> OS().windowFromHwnd(hwnd).text))=expected)
                        | _ -> false
                    check ordered "Manual restore completed before the middle window was inserted in saved order"
                    check (children.Count=3 && templateHandles.Count=3) "Overlapping restores launched the same application twice"
                    printfn "PASS: repeated manual restore launched one process and restored native tab order."
                    // A shortcut sent to a running instance must leave the existing group intact.
                    let existing = (groupOf first).Value
                    let original = existing.windows.list
                    let pipe = "WindowTabs.Test.Template."+Guid.NewGuid().ToString("N")
                    use server = new CommandServer(pipe,fun args -> dispatcher.Send(fun () -> program.execute(CommandLine.parse args)))
                    let sent = Threading.Tasks.Task.Run(fun () ->
                        CommandPipe.send pipe [|"--command";"new-group-from-template";recipe.name|] 3000)
                    pumpUntil "Template shortcut did not get a reply" (fun () -> sent.IsCompleted)
                    check (sent.Result=Some(Result.Ok "")) "Running instance rejected the named template"
                    pumpUntil "Template shortcut did not finish" (fun () -> templateHandles.Count=5 && not launcher.IsBusy)
                    let fresh = templateHandles |> Seq.skip 3 |> Set.ofSeq
                    let opened = (groupOf (Set.minElement fresh)).Value
                    check (opened.hwnd<>existing.hwnd && Set.ofList opened.windows.list=fresh &&
                           (groupOf first).Value.hwnd=existing.hwnd && existing.windows.list=original)
                          "Template shortcut regrouped the existing windows"
                    discovery.Stop()
                    checkAutoJoin program templateHandles children middle existing
                finally
                    discovery.Stop()
                    for child in children.Values do
                        if not child.HasExited then
                            child.Kill()
                            child.WaitForExit(5000) |> ignore
                        child.Dispose()
                    if File.Exists middle then File.Delete middle
                    templateHandles.Clear()
                    GroupTemplates.delete recipe.id
                    program.refresh()
            // A concealed palette is still the active window when its posted command opens a dialog.
            // Its deferred disposal must not destroy that dialog through implicit WinForms ownership.
            do
                use palette = new Form(ShowInTaskbar=false,TopMost=true)
                palette.Show()
                palette.Activate()
                palette.Opacity <- 0.0
                let mutable survived = false
                let mutable removedAt = None
                use watch = new System.Windows.Forms.Timer(Interval=100)
                watch.Tick.Add(fun _ ->
                    Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(fun form ->
                        match form with :? GroupTemplateEditor as editor -> Some editor | _ -> None)
                    |> Option.iter(fun editor ->
                        match removedAt with
                        | None -> palette.Dispose(); removedAt <- Some DateTime.UtcNow
                        | Some time when DateTime.UtcNow-time>TimeSpan.FromMilliseconds 400.0 ->
                            survived <- editor.Visible && not editor.IsDisposed
                            watch.Stop()
                            editor.Close()
                        | _ -> ()))
                watch.Start()
                use tracker = new WindowLaunchTracker()
                use launcher = new GroupTemplateLauncher(tracker)
                launcher.Edit {id="palette-owner-test";name="Palette owner";items=[WindowLaunch.item path]}
                watch.Stop()
                check survived "Disposing the command palette closed its posted template editor"
        finally
            discovering <- false
            program.refresh()
            pumpUntil "Runtime review fixture left group STAs running" (fun () -> Services.desktop.groups.isEmpty)
    finally Environment.CurrentDirectory <- previousDirectory
    printfn "PASS: production startup waits for discovery and rule edits regroup existing HWNDs after native cleanup without disabling tabs."

TestInit.run(fun () ->
    let args = Environment.GetCommandLineArgs()
    let middle = Path.GetFileName(Application.ExecutablePath).StartsWith("WorkspaceChild-",StringComparison.Ordinal)
    if args.Length=2 && args.[1]="--template-exit" then ()
    elif middle || (args.Length=3 && args.[1]="--template-child") then
        check (GetConsoleWindow()=IntPtr.Zero) "A launch fixture opened a console on the user's desktop"
        use form = new Form(Text="WindowTabs template child "+(if middle then "middle" else args.[2]),ShowInTaskbar=false)
        form.Show()
        while not form.IsDisposed do
            Application.DoEvents()
            Thread.Sleep 10
    else main())
