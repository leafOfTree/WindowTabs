// Run through tests/Run-Tests.ps1 -Suites CommandPalette.
// Walks the command palette end to end on a real desktop of groups and windows: every command
// is run with a tab in front and with none, every row of the Actions page is chosen, searched for
// and given a key, and the palette itself is driven as a user would. Problems are collected and
// reported together, so one run shows everything that is missing or broken.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Collections.Concurrent
open System.Diagnostics
open System.Drawing
open System.IO
open System.Threading
open System.Windows.Forms
open Bemo

let check condition message = if not condition then failwith message
let pumpUntil (what:string) predicate =
    let timer = Stopwatch.StartNew()
    let mutable satisfied = predicate()
    while not satisfied && timer.ElapsedMilliseconds<10000L do
        Application.DoEvents()
        Thread.Sleep(2)
        satisfied <- predicate()
    check satisfied (what+" timed out")
let pump milliseconds =
    let timer = Stopwatch.StartNew()
    while timer.ElapsedMilliseconds<int64 milliseconds do
        Application.DoEvents()
        Thread.Sleep(2)

/// An application window off screen, on a thread of its own, that never takes the foreground.
type HelperWindow(title:string) =
    inherit Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),Size=Size(640,480),Text=title)
    override this.CreateParams =
        let parameters = base.CreateParams
        parameters.ExStyle <- parameters.ExStyle ||| 0x08000000 ||| 0x80
        parameters
    // Off screen, Windows moves these windows between monitors of different DPI; a Form would then
    // pin its least size and no longer fit a pane.
    override this.WndProc(message:Message byref) = if message.Msg<>0x2E0 then base.WndProc(&message)

let main() =
    let origin = PopupOrigin()
    let left = Rectangle(-2560,0,2560,1440)
    let right = Rectangle(0,0,2560,1440)
    let locate hwnd = if hwnd=1n then Some left elif hwnd=2n then Some right else None
    let resolve hwnd = origin.Resolve(hwnd,locate)
    check (resolve 0n=(0n,None)) "A first launch invented a foreground window"
    check (resolve 1n=(1n,Some left) && resolve 0n=(1n,Some left) && resolve 3n=(1n,Some left))
          "A missing foreground window or hidden popup moved the palette to the primary screen"
    check (origin.Resolve(0n,fun _ -> None)=(0n,Some left)) "A closed window remained a command target"
    check (resolve 2n=(2n,Some right)) "The search ignored a real switch to the other monitor"
    check (origin.Resolve(0n,locate,cloaked=((=) 2n))=(0n,Some right))
          "A cloaked window remained a palette action target or lost its placement"

    let issues = ResizeArray<string>()
    let note ok (message:string) = if not ok then issues.Add message
    /// A command that throws is a finding too; where it threw is kept for the log.
    let attempt (name:string) action =
        try action()
        with error ->
            let trace = error.StackTrace.Split([|'\n'|]) |> Array.truncate 8 |> String.concat "\n"
            issues.Add(sprintf "%s threw %s: %s\n%s" name (error.GetType().Name) error.Message trace)
    let original = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","command-palette-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        BorderEditor.showGlobal <- BorderEditorPopup.showGlobal
        TabTitleColors.promptPart <- TitleColorPrompt.show
        TabTitleColors.manage <- TitleColorRulesWindow.show
        use settings = new Settings(true)
        let api = settings :> ISettings
        api.setValue("enableCtrlNumberHotKey",box false)
        api.setValue("autoHideMode",box "Never")
        // Every alert a command raises is a finding: none should, on a desktop like this.
        let alerts = ConcurrentQueue<string>()
        Alert.install(fun kind title text -> alerts.Enqueue(sprintf "%A %s: %s" kind title text))
        // What the program was asked to do, in order.
        let calls = ConcurrentQueue<string>()
        let called (text:string) = calls |> Seq.contains text
        let names = ConcurrentDictionary<IntPtr,string>()
        let tabColors = ConcurrentDictionary<IntPtr,TabColorChoice>()
        let layouts = System.Collections.Concurrent.ConcurrentDictionary<IntPtr,TabIconLayout>()
        let tabIcons = ConcurrentDictionary<IntPtr,string>()
        /// The colour the program keeps for the group, as a group made by hand would.
        let groupColor = ref (None : TabColorChoice option)
        let hotKeys = ConcurrentDictionary<string,int>()
        let heldElsewhere = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F12)
        let mutable groupingEditable = true
        let autoGrouped = ConcurrentDictionary<string,bool>(StringComparer.OrdinalIgnoreCase)
        let mouse = Event<int * IntPtr>()
        let mutable candidates : (IntPtr * string * string) list = []
        let windowKeys = ref ([] : WindowShortcut list)
        let customCmds = ref ([] : CustomCommand list)
        Services.register<IProgram>({new IProgram with
            member _.version = "test"
            member _.isFirstRun = false
            member _.refresh() = calls.Enqueue "refresh"
            member _.regroupApplications _ = ()
            member _.shutdown() = calls.Enqueue "shutdown"
            member _.setWindowNameOverride((hwnd,name)) =
                match name with
                | Some name -> names.[hwnd] <- name
                | None -> names.TryRemove(hwnd) |> ignore
            member _.getWindowNameOverride hwnd = match names.TryGetValue hwnd with | true,name -> Some name | _ -> None
            member _.getTabIconLayout hwnd = layouts.GetOrAdd(hwnd,TabIconLayout.CustomMain)
            member _.setTabIconLayouts(windows,layout) = for hwnd in windows do layouts.[hwnd] <- layout
            member _.getTabIcon hwnd = match tabIcons.TryGetValue hwnd with | true,path -> Some path | _ -> None
            member _.setTabIcons(windows,path) =
                for hwnd in windows do
                    match path with
                    | Some path -> tabIcons.[hwnd] <- path
                    | None -> tabIcons.TryRemove(hwnd) |> ignore
            member _.getTabColorOverride hwnd = match tabColors.TryGetValue hwnd with | true,color -> Some color | _ -> None
            member _.setTabColorOverrides changes =
                for hwnd,color in changes do
                    match color with
                    | Some color -> tabColors.[hwnd] <- color
                    | None -> tabColors.TryRemove(hwnd) |> ignore
            member _.getTabColor(hwnd,_) = match tabColors.TryGetValue hwnd with | true,color -> Some color | _ -> None
            member this.getTabColors(hwnds,peers) = hwnds |> List.map(fun hwnd -> this.getTabColor(hwnd,peers))
            member _.getGroupColor _ = groupColor.Value
            member _.setGroupColor((_,color)) = groupColor.Value <- color
            member _.canKeepGroupColor _ = true
            member _.handMadeGroups() = []
            member _.ungroupHandMade _ = ()
            member _.groupIcon _ = None
            member _.setGroupIcon(_,path) = calls.Enqueue(sprintf "setGroupIcon %A" path)
            member _.appWindows = List2()
            member _.autoGroupingForApp path = { selected=(match autoGrouped.TryGetValue path with | true,on -> on | _ -> false); editable=groupingEditable }
            member _.setAutoGroupingEnabled path enabled = autoGrouped.[path] <- enabled
            member _.tabAppearanceInfo = ThemeService.currentAppearance()
            member _.setHotKey key code = if code=heldElsewhere then false else (hotKeys.[key] <- code; true)
            member self.tabMenuState path = TabMenuState.read self Services.filter path
            member _.getHotKey key = match hotKeys.TryGetValue key with | true,code -> code | _ -> SettingsCatalog.shortcutDefault key
            member _.newTab hwnd = calls.Enqueue(sprintf "newTab %d" hwnd)
            member _.activateWindow _ = ()
            member _.suspendTabMonitoring() = ()
            member _.resumeTabMonitoring() = ()
            member _.llMouse = mouse.Publish
            member _.windowCandidates _ = candidates
            member _.switchGroupWindows hwnd = calls.Enqueue(sprintf "switchGroupWindows %A" hwnd)
            member _.toggleSearch scope = calls.Enqueue(sprintf "toggleSearch %A" scope)
            member _.saveGroupTemplate _ = calls.Enqueue "saveGroupTemplate"
            member _.openGroupTemplate id = calls.Enqueue("openGroupTemplate "+id)
            member _.editGroupTemplate id = calls.Enqueue("editGroupTemplate "+id)
            member _.saveWorkspace() = calls.Enqueue "saveWorkspace"
            member _.restoreWorkspace() = calls.Enqueue "restoreWorkspace"
            member _.restoreWorkspaceNamed name = calls.Enqueue("restoreWorkspaceNamed "+name)
            member _.moveTabTargets _ = []
            member _.detachTab hwnd = calls.Enqueue(sprintf "detachTab %d" hwnd)
            member _.editGroups hwnd = calls.Enqueue(sprintf "editGroups %d" hwnd)
            member _.windowShortcuts() = windowKeys.Value
            member _.setWindowShortcut s = windowKeys.Value <- WindowShortcuts.set windowKeys.Value s; true
            member _.customCommands() = customCmds.Value
            member _.saveCustomCommand c = customCmds.Value <- CustomCommands.upsert customCmds.Value c; true
            member _.deleteCustomCommand id = customCmds.Value <- CustomCommands.remove customCmds.Value id
            member _.groupShortcuts() = []
            member _.setGroupShortcut _ = true
            // As the app answers: a window's key, then a program of the user's.
            member _.shortcutHolder code =
                match windowKeys.Value |> List.tryFind(fun other -> other.code=code) with
                | Some other ->
                    Some { name=other.title; key=""
                           release=(fun () -> windowKeys.Value <- WindowShortcuts.set windowKeys.Value { other with code=0 })
                           restore=(fun () -> windowKeys.Value <- WindowShortcuts.set windowKeys.Value other) }
                | None ->
                    customCmds.Value |> List.tryFind(fun other -> other.code=code) |> Option.map(fun other ->
                        { name=CustomCommands.displayName other.name other.target; key=CustomCommands.key other
                          release=(fun () -> customCmds.Value <- CustomCommands.upsert customCmds.Value { other with code=0 })
                          restore=(fun () -> customCmds.Value <- CustomCommands.upsert customCmds.Value other) })})
        let tabbing = ConcurrentDictionary<string,bool>(StringComparer.OrdinalIgnoreCase)
        Services.register<IFilterService>({new IFilterService with
            member _.isAppWindow _ = false
            member _.isAppWindowStyle _ = false
            member _.isTabbableWindow _ = false
            member _.isTabbingEnabledForAllProcessesByDefault with get()=true and set _=()
            member _.setIsTabbingEnabledForProcess path enabled = tabbing.[path] <- enabled
            member _.setIsTabbingEnabledForProcesses paths enabled = for path in paths do tabbing.[path] <- enabled
            member _.getIsTabbingEnabledForProcess path = match tabbing.TryGetValue path with | true,on -> on | _ -> true})
        let mutable editTrigger : string -> GestureAction option -> (GestureAction option -> unit) -> unit = fun _ _ _ -> ()
        Services.register<IManagerView>({new IManagerView with
            member _.show() = calls.Enqueue "settings"
            member _.show(view:SettingsViewType) = calls.Enqueue(sprintf "settings %A" view)
            member _.showSetting id = calls.Enqueue("setting "+id)
            member _.editGestureAction title current apply = editTrigger title current apply})
        let closeRequests = ResizeArray<IntPtr * (IntPtr * string * string) list>()
        Services.register<IWindowSwitcher>({new IWindowSwitcher with
            member _.OpenForMouse() = calls.Enqueue("open-window-switcher")})
        Services.register<ITabThemeActions>({new ITabThemeActions with
            member _.Run action = calls.Enqueue(sprintf "themes %A" action)})
        Services.register<IWindowClosePicker>({new IWindowClosePicker with
            member _.show(owner,windows) = closeRequests.Add(owner,windows)})
        let picks = ConcurrentQueue<int>()
        Services.register<ISplitPanePicker>({new ISplitPanePicker with
            member _.show(_,_,windows,_) = picks.Enqueue windows.Length
            member _.showWithin(_,_,windows,_) = picks.Enqueue windows.Length
            member _.showForMerge(strip,prompt,confirmText,windows,choose) =
                check (WinUserApi.IsWindow strip) "The merge picker needs its originating tab strip"
                check (confirmText=tr Strings.TabMenu.addSelectedCount || confirmText=tr Strings.TabMenu.createGroupCount) "Wrong confirmation action for the merge picker"
                windows |> List.tryHead |> Option.iter(fun (hwnd,_,_) -> choose hwnd)})
        // Groups whose taskbar button would be the real one get a stand-in, as no taskbar is needed here.
        let noTaskbar() = {new IPlugin with member _.init() = ()}
        let desktop = Desktop({new IDesktopNotification with
                                member _.dragDrop _ = ()
                                member _.dragEnd _ = ()},api,InvokerService.invoker :> IDispatcher,taskbarPlugin=noTaskbar)
        let groups() = Services.desktop.groups.list |> List.choose(function :? GroupInfo as info -> Some info | _ -> None)
        let groupOf hwnd = groups() |> List.tryFind(fun info -> (info :> IGroup).windows.contains((=)hwnd))
        let onGroup (info:GroupInfo) action =
            let mutable result = None
            info.invokeGroup(fun () -> result <- Some(try Choice1Of2(action info.group) with error -> Choice2Of2 error))
            pumpUntil "A group's reply" (fun () -> result.IsSome)
            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
        let onGroupOf hwnd action = match groupOf hwnd with Some info -> onGroup info action | None -> failwithf "No group holds %d" hwnd
        /// A command's work done: the group's queue and the main thread's both empty.
        let settle hwnd =
            pump 60
            groupOf hwnd |> Option.iter(fun info -> onGroup info ignore)
            pump 60
        // Windows, each group of them under one title pattern so sorting and searching can tell them apart.
        let titles = ["Charlie";"Alpha";"Bravo";"Delta";"Echo";"Split one";"Split two";"Close one";"Close two";"Close three";"Close four";"All one";"All two"]
        let windows,helper = ThreadHelper.startOnThreadAndWait(fun () ->
            let forms = titles |> List.map(fun title -> new HelperWindow(title))
            for form in forms do form.Show()
            forms |> List.map(fun form -> form.Text,form.Handle),InvokerService.invoker)
        let hwndOf title = windows |> List.find(fun (name,_) -> name=title) |> snd
        let makeGroup members =
            let info = (Services.desktop.createGroup false) :?> GroupInfo
            for title in members do (info :> IGroup).addWindow(hwndOf title,false)
            pumpUntil "A group taking its windows" (fun () -> onGroup info (fun group -> group.lorder.count)=List.length members)
            info
        let groupA = makeGroup ["Charlie";"Alpha";"Bravo"]
        let groupB = makeGroup ["Delta";"Echo"]
        let groupSplit = makeGroup ["Split one";"Split two"]
        let groupClose = makeGroup ["Close one";"Close two";"Close three";"Close four"]
        let groupAll = makeGroup ["All one";"All two"]
        let active = hwndOf "Alpha"
        let path = OS().windowFromHwnd(active).pid.processPath
        do
            let original = MouseGestureRules.table()
            let wasEnabled = api.getValue("enableMouseGestures")
            let code = SettingsShortcut.encode Keys.F5
            let binding = { gesture=MouseGestures.keyId code; samples=[]; action=GestureCommand "sort-tabs" }
            use outside = new Form()
            use input = new MouseGestureInput(fun _ -> path)
            try
                api.setValue("enableMouseGestures",box true)
                MouseGestureRules.save { MouseGestures.empty with everywhere=[binding] }
                check (input.keyBinding code active=Some binding && (input.keyBinding code outside.Handle).IsNone)
                      "F5 must run Sort tabs inside the group and pass through outside it"
                check (Map.tryFind code (input.keyBindings active)=Some binding.action &&
                       Map.tryFind code (input.keyBindings outside.Handle)=None)
                      "A disabled group command took F5 in a window without tabs"
            finally
                MouseGestureRules.save original
                api.setValue("enableMouseGestures",wasEnabled)
        candidates <- [hwndOf "Delta","Delta","app"]
        let lorderOf hwnd = onGroupOf hwnd (fun group -> group.lorder.list)
        let tabTitles hwnd = lorderOf hwnd |> List.map(fun tab -> windows |> List.find(fun (_,h) -> h=tab) |> fst)
        let commandsRun = Collections.Generic.HashSet<string>()
        let run (id:string) hwnd =
            commandsRun.Add id |> ignore
            match Commands.find id with
            | Some command -> command.run hwnd
            | None -> issues.Add(sprintf "No command is called %s" id); Done
        let runDone id hwnd =
            match run id hwnd with
            | Done | Stay -> ()
            | other -> issues.Add(sprintf "%s left %A instead of doing its work" id other)
        let choicesOf id hwnd =
            match run id hwnd with
            | Choose options -> options
            | other -> issues.Add(sprintf "%s did not list its choices: %A" id other); []

        // Commands needing a split stay dimmed until one exists; commands needing a tab
        // stay dimmed with no tab, and running them without a target must do no harm.
        let needsSplit = set ["split-focus-left";"split-focus-right";"split-focus-up";"split-focus-down";"split-focus-other";"split-swap";"split-equalize";"split-turn";"split-close-pane";"split-end"]
        let needsTab = set [TabCommands;GroupCommands;SplitCommands]
        // Listed with the tab and group commands, but open a box wherever the user is.
        let anywhere = set ["open-window-switcher";"close-windows";"search-tabs";"switch-groups";"command-palette";"edit-groups";"new-group";"manage-title-colors";"manage-tags";"edit-tags";"search-tags"]
        // Dimmed while there is no workspace or group template to choose.
        let needsFocusOrTags = set ["follow-alt-tab-scope";"alt-tab-scope";"cycle-tag";"show-tag-windows";"minimize-tag-windows";"merge-tag-windows";"focus-tag";"add-to-focus";"peek-focus";"focus-timer";"add-window-to-focus";"add-group-to-focus";"add-tag-to-focus";"end-focus"]
        let needsWorkspace = set ["restore-workspace-named";"delete-workspace";"new-group-from-template";"manage-group-templates"]
        // Open a system dialog and wait on the user: listed, but not run unattended.
        let interactive = set ["custom-tab-color";"change-group-icon";"change-tab-icon";"new-group";"open-system-screenshot";"manage-title-colors"]
        for command in Commands.all do
            let withTab = command.enabled active
            let withNone = command.enabled IntPtr.Zero
            if command.id="setting-freehand-similarity" then note (not withNone) "Similarity was offered without freehand bindings"
            elif needsWorkspace.Contains command.id then ()
            elif needsTab.Contains command.category && not (anywhere.Contains command.id) then
                note (not withNone) (sprintf "%s is offered with no tab in front" command.id)
            else note withNone (sprintf "%s is dimmed with no tab in front, though it needs none" command.id)
            // These wait on the tab's colour or the group's combined taskbar button.
            if command.id="setting-freehand-similarity" then note (not withTab) "An active tab alone enabled similarity"
            elif command.id="clear-tab-color" then
                note (not withTab) "Clear was offered without a manual or remembered color"
            elif needsFocusOrTags.Contains command.id then
                note (not withTab) (sprintf "%s offered without tags or a focus session" command.id)
            elif command.id.StartsWith "switch-to-tab-" then
                let position = int (command.id.Substring("switch-to-tab-".Length))
                note (withTab=(position<=(lorderOf active).Length)) (sprintf "%s availability ignored the group size" command.id)
            elif command.id="stack-display" then
                note (not withTab) "Stack display was offered on a single tab outside a stack"
            elif needsSplit.Contains command.id then
                note (not withTab) (sprintf "%s is offered before starting split view" command.id)
            elif command.id="move-window-next-monitor" && Screen.AllScreens.Length<=1 then
                note (not withTab) "move-window-next-monitor is offered on a single monitor"
            elif not (needsWorkspace.Contains command.id) && command.id<>"change-group-icon" && command.id<>"restore-group-icon" && command.id<>"remember-tab-color" && command.id<>"remember-title-color" && command.id<>"remember-title-part-color" && command.id<>"remember-group-color" && command.id<>"restore-tab-icon" then
                note withTab (sprintf "%s is dimmed with a tab in front" command.id)
        for command in Commands.all do
            // Settings toggles are walked below, each turned and turned back.
            if not (interactive.Contains command.id) && command.id<>"exit" && not (command.id.StartsWith "toggle-") then
                // Keys and the command line skip a dimmed command; run anyway, it must still do no harm.
                attempt (command.id+" with nothing in front") (fun () -> command.run IntPtr.Zero |> ignore)
        pump 200
        while not alerts.IsEmpty do
            match alerts.TryDequeue() with
            | true,alert -> issues.Add("With nothing in front, a command raised: "+alert)
            | _ -> ()
        while not calls.IsEmpty do calls.TryDequeue() |> ignore

        // 2. Every command with a tab in front, its effect checked where one can be seen.
        attempt "tags and focus" (fun () ->
            note ((Commands.find "edit-group-tags").IsNone) "The palette still offers a whole-group tag edit"
            for id in ["focus-group";"add-group-to-focus"] do
                note ((Commands.find id).Value.scope=TabbedWindow) (id+" took shortcuts away from independent windows")
            for id in ["edit-window-tags";"edit-tags";"focus-mode";"peek-focus";"focus-timer";"add-to-focus";"focus-window";"focus-tag";"add-tag-to-focus";"end-focus"] do
                note ((Commands.find id).Value.scope=WhileEnabled) (id+" held a shortcut while disabled")
            let tag = WindowTags.create "Alpha project" WindowTags.empty
            let mutable state = WindowTags.update tag WindowTags.empty
            let mutable focusing = false
            let mutable scope = []
            let changed = Event<unit>()
            let actions = ResizeArray<TagAction>()
            Services.register<IWindowTags>({new IWindowTags with
                member _.Snapshot = state
                member _.ScopeSnapshot() = state,0,Map.empty,[]
                member _.DesktopSnapshot() = state,Map.empty
                member _.Dots = false
                member _.Focusing = focusing
                member _.AltTabScope = scope
                member _.ScopeGroups() = []
                member _.FocusGroups _ = []
                member _.FollowingScope = false
                member _.CreateAndAssign(_,_) = failwith "Unexpected inline tag edit"
                member _.FocusChanged = changed.Publish
                member _.Run action =
                    actions.Add action
                    match action with
                    | StartFocus _ -> focusing <- true
                    | EndFocus -> focusing <- false
                    | SetAltTabScope value -> scope <- value
                    | ToggleAltTabSource source -> scope <- WindowTags.toggleScope source scope
                    | _ -> ()})
            let expect id action =
                note ((Commands.find id).Value.enabled active) (id+" was disabled")
                actions.Clear()
                match run id active with
                | Choose [row] ->
                    note (row.label="Alpha project" && row.swatch=Some tag.tintColor) (id+" listed the wrong tag")
                    row.run() |> ignore
                | Done -> ()
                | _ -> issues.Add(id+" did not run or offer the tag")
                note (Seq.toList actions=[action]) (sprintf "%s sent %A" id (Seq.toList actions))
            expect "edit-window-tags" (EditTags [active])
            expect "edit-tags" (ManageTags active)
            note (tr (Commands.find "edit-window-tags").Value.text.caption<>tr (Commands.find "edit-tags").Value.text.caption)
                "Assigning tags and editing their properties share a caption"
            expect "manage-tags" (ManageTags active)
            note (Commands.forPalette active |> List.filter(fun item -> item.id="manage-tags" || item.id="edit-tags")
                  |> List.map(fun item -> item.id) = ["manage-tags"]) "The palette offered more than one tag manager"
            expect "search-tags" (BrowseTags None)
            let setScope enabled =
                match run "alt-tab-scope" active with
                | Choose [all;project] ->
                    note (all.label=tr Strings.AppRules.allWindows && project.label=tag.tagName && project.swatch=Some tag.tintColor)
                        "Alt+Tab scope lost its reset row or the tag color"
                    note ((if enabled then all else project).detail="✓") "Alt+Tab scope did not mark the current choice"
                    (if enabled then project else all).run() |> ignore
                    note (scope=(if enabled then [ScopeTag tag.tagId] else []) && not focusing) "Setting Alt+Tab scope affected focus"
                | _ -> issues.Add "Alt+Tab scope must offer all windows and each tag"
            setScope true
            expect "follow-alt-tab-scope" ToggleFollowScope
            setScope false
            for id,op in ["cycle-tag",NextTagged; "show-tag-windows",ShowTagged
                          "minimize-tag-windows",MinimizeTagged; "merge-tag-windows",MergeTagged] do
                expect id (ApplyTagOperation(tag.tagId,op))
            let focusCommands hwnd =
                Commands.forPalette hwnd |> List.map(fun item -> item.id) |> List.filter(fun id ->
                    List.contains id ["focus-mode";"add-to-focus";"peek-focus";"end-focus";"focus-window";"focus-group";"add-window-to-focus";"add-group-to-focus"])
            for hwnd in [active;IntPtr.Zero] do
                note (focusCommands hwnd=["focus-mode";"peek-focus";"add-to-focus"]) "The palette offered duplicate or missing focus shortcuts"
            hotKeys.["focus-group"] <- 0x0771
            note (List.contains "focus-group" (focusCommands active)) "A saved start-only shortcut was no longer editable"
            hotKeys.["focus-group"] <- 0
            expect "focus-mode" (StartFocus(FocusGroup active))
            note ((Commands.find "focus-mode").Value.enabled IntPtr.Zero) "Toggle could not exit over the desktop"
            expect "peek-focus" (PeekFocus None)
            expect "focus-timer" ShowFocusTimer
            api.setValue("focusBackground",box "Minimize")
            note (not ((Commands.find "peek-focus").Value.enabled active)) "Peek held a key without a mask"
            api.setValue("focusBackground",box "Mask")
            expect "add-to-focus" (ExtendFocus(FocusGroup active))
            expect "focus-mode" EndFocus
            expect "focus-window" (StartFocus(FocusGroup active))
            expect "focus-group" (StartFocus(FocusGroup active))
            expect "focus-tag" (StartFocus(FocusTag tag.tagId))
            expect "add-window-to-focus" (ExtendFocus(FocusGroup active))
            expect "add-group-to-focus" (ExtendFocus(FocusGroup active))
            expect "add-tag-to-focus" (ExtendFocus(FocusTag tag.tagId))
            expect "end-focus" EndFocus
            state <- WindowTags.empty
            for id in needsFocusOrTags do
                note (not ((Commands.find id).Value.enabled active)) (id+" stayed enabled"))
        attempt "next-tab" (fun () -> runDone "next-tab" active; settle active)
        attempt "previous-tab" (fun () -> runDone "previous-tab" active; settle active)
        attempt "switch to a numbered tab" (fun () ->
            let order = lorderOf active
            let gestureCommands = Commands.forGestures() |> List.map(fun command -> command.id)
            for number in 1..9 do
                let id = $"switch-to-tab-{number}"
                note (List.contains id gestureCommands) (id+" is missing from gesture actions")
                let before = onGroupOf active (fun group -> group.topWindow)
                runDone id active
                settle active
                let expected = order |> List.tryItem (number-1) |> Option.defaultValue before
                note (onGroupOf active (fun group -> group.topWindow)=expected) (id+" did not respect tab order or group size"))
        attempt "last-used-tab" (fun () -> runDone "last-used-tab" active; settle active)
        attempt "switch-group-windows" (fun () ->
            runDone "switch-group-windows" active
            note (called (sprintf "switchGroupWindows %A" active)) "The group window picker lost its target")
        attempt "search-tabs" (fun () -> runDone "search-tabs" active; note (called "toggleSearch None") "Switch windows did not open the window search")
        attempt "open-window-switcher" (fun () ->
            runDone "open-window-switcher" IntPtr.Zero
            note (called "open-window-switcher") "Mouse switcher command did not run"
            note (Commands.forGestures() |> List.exists(fun c -> c.id="open-window-switcher")) "Switcher missing from gestures")
        attempt "switch-groups" (fun () -> runDone "switch-groups" active; note (called (sprintf "toggleSearch %A" (Some GroupScope))) "Switch groups did not open the group search")
        attempt "command-palette" (fun () -> runDone "command-palette" active; note (called (sprintf "toggleSearch %A" (Some ActionScope))) "Command palette did not open the palette")
        for id,_,action in TabThemeActions.entries do
            attempt id (fun () ->
                runDone id IntPtr.Zero
                note (called (sprintf "themes %A" action)) ("Did not open "+id))
        attempt "Apply and restore a theme on open groups" (fun () ->
            let before = api.appearance
            let tabs hwnd = onGroupOf hwnd (fun group -> group.tabAppearance)
            let openGroups = [active;hwndOf "Delta"] |> List.map(fun hwnd -> hwnd,tabs hwnd)
            let methods = Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance
            let command = typeof<Form>.GetMethod("ProcessCmdKey",methods)
            let down = typeof<Control>.GetMethod("OnKeyDown",methods)
            try
                for dark in [false;true] do
                    let baseline = {before with mode=(if dark then DarkTheme else LightTheme)}
                    api.updateAppearance(fun _ -> baseline)
                    use gallery = new TabThemeGallery(api,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-10000,-10000))
                    gallery.Show()
                    command.Invoke(gallery,[|box(Message());box(Keys.Control ||| Keys.F)|]) |> ignore
                    let search = gallery.Controls.Find("theme-search",true).[0]
                    let table = gallery.Controls.["theme-table"]
                    for id in ["sunset-gradient";"aurora-gradient";"retro-terminal";"vivid-red";"vivid-green";"nord";"high-contrast-mono"] do
                        search.Text <- id
                        down.Invoke(table,[|box(KeyEventArgs(Keys.Enter))|]) |> ignore
                        check (api.appearance=PaletteEditing.chooseTheme dark id baseline)
                              "Selecting a row did not apply the matching variant immediately"
                        let expected = ThemeService.currentAppearance()
                        pumpUntil "Theme change on both group threads" (fun () ->
                            openGroups |> List.forall(fun (hwnd,_) ->
                                let actual = tabs hwnd
                                actual.tabNormalBgColor=expected.tabNormalBgColor && actual.tabActiveBgColor=expected.tabActiveBgColor &&
                                actual.tabEffects=expected.tabEffects))
                    (gallery.Controls.["theme-restore"] :?> Button).PerformClick()
                    check (api.appearance=baseline) "Restore failed to undo a sequence of choices"
                    gallery.Close()
            finally api.updateAppearance(fun _ -> before)
            // The default light theme's named White round-trips through settings as #FFFFFF.
            pumpUntil "Restoring both group threads" (fun () ->
                openGroups |> List.forall(fun (hwnd,saved) ->
                    let actual = tabs hwnd
                    Theme.sameColors actual saved && actual.tabEffects=saved.tabEffects &&
                    TabGeometry.fromAppearance actual=TabGeometry.fromAppearance saved &&
                    actual.tabIndentFlipped=saved.tabIndentFlipped)))
        attempt "new-tab" (fun () -> runDone "new-tab" active; note (called (sprintf "newTab %d" active)) "New tab did not start the app again")
        attempt "number-leader" (fun () -> runDone "number-leader" active)
        attempt "rename-tab" (fun () ->
            runDone "rename-tab" active
            pumpUntil "Renaming" (fun () -> onGroupOf active (fun group -> group.bb.read("renamingTab",false)))
            // Leave the name as it was.
            onGroupOf active (fun _ ->
                for form in List.ofSeq (Seq.cast<Form> Application.OpenForms) do
                    if form.GetType().Name="FloatingTextBox" then form.Close()))
        attempt "reset-tab-name" (fun () ->
            names.[active] <- "Renamed"
            runDone "reset-tab-name" active
            settle active
            note (not (names.ContainsKey active)) "Reset tab name left the tab's own name")
        attempt "tab-color" (fun () ->
            let options = choicesOf "tab-color" active
            let labels = options |> List.map(fun option -> option.label)
            note (options.Length>=Theme.tabPaletteSize) "Tab color… left out colours of the palette"
            note (List.contains (tr Strings.Settings.customTabColor) labels) "Tab color… has no custom color"
            note (List.contains (tr Strings.Settings.clearTabColor) labels=(Commands.find "clear-tab-color").Value.enabled active)
                "Clear color did not follow the command availability"
            options.Head.run() |> ignore
            settle active
            note (tabColors.ContainsKey active) "A colour picked in Tab color… was not set on the tab"
            let next = (Commands.byShortcut options.[1].shortcutKey.Value).Value
            next.run active |> ignore
            settle active
            note (tabColors.[active]=PaletteColor Theme.tabColorOrder.[1]) "A colour key did not set the colour"
            next.run active |> ignore
            settle active
            note (tabColors.[active]=PaletteColor Theme.tabColorOrder.Head) "A repeated colour key did not restore the previous colour"
            // The colour a title remembers follows the key and comes back with it.
            let title = TabTitleColors.titleOf active
            let before = PaletteColor Theme.tabColorOrder.Head
            TabTitleColors.save title (Some before)
            next.run active |> ignore
            settle active
            note (TabTitleColors.colorOf title=Some(PaletteColor Theme.tabColorOrder.[1])) "A colour key did not change the title's remembered colour"
            next.run active |> ignore
            settle active
            note (TabTitleColors.colorOf title=Some before) "A repeated colour key did not restore the title's remembered colour"
            TabTitleColors.save title None)
        attempt "remember-tab-color" (fun () ->
            note ((Commands.find "remember-tab-color").Value.enabled active) "Remember tab color is dimmed on a coloured tab"
            runDone "remember-tab-color" active
            note (AppTabColors.remembered path) "Remember tab color did not remember the app's colour"
            runDone "remember-tab-color" active
            note (not (AppTabColors.remembered path)) "Remember tab color run again did not forget it")
        attempt "remember-title-color" (fun () ->
            let title = TabTitleColors.titleOf active
            note (title<>"" && (Commands.find "remember-title-color").Value.enabled active) "Remember tab color for this title is dimmed on a coloured tab"
            runDone "remember-title-color" active
            note (TabTitleColors.remembered title) "Remember tab color for this title did not remember it"
            runDone "remember-title-color" active
            note (not (TabTitleColors.remembered title)) "Remember tab color for this title run again did not forget it")
        let saveForm (form:Form) name =
            use image = new Bitmap(form.Width,form.Height)
            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",name))
        attempt "remember-title-part-color" (fun () ->
            let title = TabTitleColors.titleOf active
            let rules() = api.getValue "tabTitleColors" :?> TabTitleColor list
            let original = rules()
            let option() = choicesOf "tab-color" active |> List.find(fun item -> item.shortcutKey=Some "remember-title-part-color")
            let prompt expected =
                pump 50
                let form = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Name="title-color-prompt")
                let editor = form.Controls.Find("title-part",true).[0] :?> TextBox
                note (editor.Text=expected && editor.SelectedText=expected) "The prompt did not preselect the current tab name"
                form,editor
            try
                note ((Commands.find "remember-title-part-color").Value.enabled active) "A coloured tab could not remember part of its title"
                runDone "remember-title-part-color" active
                let form,editor = prompt title
                editor.Text <- "   "
                note (not (form.AcceptButton :?> Control).Enabled) "A blank title pattern could be saved"
                editor.Text <- String('x',4097)
                note (not (form.AcceptButton :?> Control).Enabled) "The prompt accepted an overlong rule"
                editor.Text <- "unrelated text"
                note ((form.AcceptButton :?> Control).Enabled && editor.AccessibleDescription=tr Strings.Settings.titlePartNoMatch)
                     "An unmatched rule was blocked or lacked a hint"
                form.CancelButton.PerformClick()
                note (form.IsDisposed && rules()=original) "Cancel kept the title prompt or changed the rules"
                note ((option()).label=tr Strings.Settings.rememberTitlePartColor) "An unsaved partial title showed a value"
                let custom = "Project Notes"
                Services.program.setWindowNameOverride(active,Some custom)
                TabTitleColors.save title (Some(PaletteColor 2))
                (option()).run() |> ignore
                let form,editor = prompt custom
                let expected = Some(PaletteColor Theme.tabColorOrder.Head)
                let future = "Future release"
                editor.Text <- future
                let message = tr Strings.Settings.titlePartNoMatch
                let hint = form.Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
                           |> Seq.find(fun c -> c.Visible && c.Text=message)
                saveForm form "title-color-hint.png"
                note ((form.AcceptButton :?> Control).Enabled && hint.Padding.Left>0)
                     "A renamed tab did not offer to save a future match"
                editor.Text <- title
                note (editor.AccessibleDescription=tr Strings.Settings.titlePartHint && hint.Padding.Left=0) "The original title was ignored on a renamed tab"
                editor.Text <- future
                form.AcceptButton.PerformClick()
                note (form.IsDisposed && TitleColors.colorOf (rules()) "AnotherApp.exe" ("New "+future)=expected && TitleColors.matchingPart (rules()) custom=None)
                     "An unmatched rule was lost or applied to the current name"
                (option()).run() |> ignore
                let form,editor = prompt custom
                let part = "PROJECT"
                editor.Text <- part
                note (editor.AccessibleDescription=tr Strings.Settings.titlePartHint) "A partial custom name showed a mismatch"
                form.AcceptButton.PerformClick()
                let saved = option()
                note (form.IsDisposed && saved.detail="✓" && saved.label.Contains part && not (saved.label.Contains custom))
                     "The palette did not show the saved part of the title beside its check mark"
                note (TitleColors.colorOf (rules()) path ("New "+custom)=expected && not (TabTitleColors.remembered custom))
                     "A partial title was saved as an exact one"
                runDone "remember-title-color" active
                runDone "remember-title-part-color" active
                note (TabTitleColors.remembered custom && TitleColors.matchingPart (rules()) custom=None)
                     "Removing a partial title changed the exact rule or left the partial rule"
                runDone "remember-title-color" active
                note (not (TabTitleColors.remembered custom) && TabTitleColors.colorOf title=Some(PaletteColor 2))
                     "Forgetting a custom name changed the original title rule"
            finally
                Services.program.setWindowNameOverride(active,None)
                api.setValue("tabTitleColors",box original))
        attempt "manage-title-colors" (fun () ->
            let original = TabTitleColors.rules()
            let exact = TitleColors.set [] "Future release" (Some(PaletteColor 1))
            let both = TitleColors.setPart exact "Future release" (Some(PaletteColor 2))
            try
                api.setValue("tabTitleColors",box both)
                runDone "manage-title-colors" IntPtr.Zero
                pump 50
                let managers() = Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.Name="title-color-rules")
                use form = managers() |> Seq.exactlyOne
                let list = form.Controls.Find("title-color-list",true).[0] :?> SettingsTreeList
                let native = OS().windowFromHwnd(form.Handle)
                note native.isVisible "The rule manager opened an invisible window"
                native.hide()
                check (not native.isVisible) "Could not simulate a hidden rule manager"
                (choicesOf "tab-color" active |> List.last).run() |> ignore
                pump 50
                note (native.isVisible && form.Visible) "Opening the rule manager left the existing window hidden"
                note (Seq.length (managers())=1 && list.Roots.Count=2) "The rule manager opened twice or hid unmatched rules"
                let added = TitleColors.setPart both "Another project" (Some(PaletteColor 3))
                api.setValue("tabTitleColors",box added)
                let row = list.Roots.[1]
                note (form.Text=tr Strings.Settings.savedTitleColors && list.Roots.Count=3 && list.ColumnSpans.Length=3 &&
                      row.Text=tr (Strings.Settings.titleColorCondition 3 "Future release") &&
                      list.Roots.[0].Text=tr (Strings.Settings.titleColorCondition 0 "Future release") &&
                      row.value 1=tr Strings.Settings.tabColorNames.[2] && row.ValueSwatch.IsSome)
                     "A saved colour lost its condition or colour"
                note ((Strings.Settings.titleColorCondition 3 "Brave").zh="标题包含「Brave」" &&
                      (Strings.Settings.titleColorCondition 0 "WindowTabs").zh="标题等于「WindowTabs」")
                     "The condition did not say which text the title must match"
                saveForm form "title-color-rules.png"
                let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
                let clickRow index action () =
                    let bounds = (list.RowBounds list.Roots.[index]).Value
                    let handler,x =
                        match action with
                        | Some i -> "OnMouseDown",fst (Array.last list.ColumnSpans) + Dpi.scale (12+26*i)
                        | None -> "OnMouseDoubleClick",Dpi.scale 80
                    let click = MouseEventArgs(MouseButtons.Left,(if action.IsSome then 1 else 2),x,bounds.Top+bounds.Height/2,0)
                    typeof<Control>.GetMethod(handler,flags).Invoke(list,[|box click|]) |> ignore
                clickRow 1 (Some 1) ()
                note (TabTitleColors.rules()=[exact.Head;List.last added] && list.Roots.Count=2)
                     "Deleting a future rule changed another match method or title"
                list.SelectedItem <- list.Roots.[0]
                typeof<Control>.GetMethod("OnKeyDown",flags).Invoke(form,[|box (KeyEventArgs(Keys.Delete))|]) |> ignore
                note (TabTitleColors.rules()=[List.last added]) "Delete did not remove only the selected title rule"
                api.setValue("tabTitleColors",box ([]:TabTitleColor list))
                note (list.Roots.Count=0 && list.EmptyText<>"") "The last rule left no empty state"
                let add = form.Controls.Find("title-color-add",true).[0] :?> Button
                let withEditor openEditor action =
                    let mutable ran = false
                    form.BeginInvoke(Action(fun () ->
                        let dialog = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Name="title-color-editor")
                        try
                            attempt "title colour editor" (fun () ->
                                pump 30
                                let field name = dialog.Controls.Find(name,true).[0]
                                let method = field "title-color-method" :?> SettingsCombo
                                let input = field "title-color-text" :?> TextBox
                                let color = field "title-color-palette" :?> SettingsCombo
                                action dialog method input color (dialog.AcceptButton :?> Button)
                                ran <- true)
                        finally
                            if dialog.Visible then dialog.Close())) |> ignore
                    openEditor()
                    pump 30
                    check ran "The title colour editor did not open"
                withEditor add.PerformClick (fun dialog method input color save ->
                    note (method.SelectedIndex=0 && input.Text="" && not save.Enabled) "New rule was not an empty Contains rule"
                    input.Text <- "Project A"
                    color.SelectedIndex <- 2
                    saveForm dialog "title-color-editor.png"
                    save.PerformClick())
                let saved = TabTitleColors.rules()
                check (saved.Length=1 && TitleColors.colorOf saved "Browser.exe" "My Project A"=Some(PaletteColor Theme.tabColorOrder.[2]))
                      "The editor did not save the chosen colour across apps"
                withEditor add.PerformClick (fun dialog method input _ save ->
                    input.Text <- "project a"
                    note (not save.Enabled && dialog.Controls.Find("title-color-error",true).[0].Visible) "An equivalent condition was accepted"
                    method.SelectedIndex <- 1
                    note save.Enabled "Exact and contains could not share text"
                    dialog.CancelButton.PerformClick())
                note (TabTitleColors.rules()=saved) "Cancel changed the rules"
                TabTitleColors.save "Keep" (Some(PaletteColor 4))
                withEditor (clickRow 0 (Some 0)) (fun dialog method input color save ->
                    note (input.Text="Project A" && color.SelectedIndex=2 && method.SelectedIndex=0) "Edit did not fill in the rule"
                    method.SelectedIndex <- 1
                    input.Text <- "Project B"
                    color.SelectedIndex <- Theme.tabColorOrder.Length
                    let custom = dialog.Controls.Find("title-color-custom",true).[0]
                    let hex = custom.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as field -> Some field | _ -> None)
                    hex.Text <- "#123456"
                    save.PerformClick())
                let edited = TabTitleColors.rules()
                check (edited.Length=2 && edited.Head.title="Project B" && edited.Head.matchType=0 && edited.Head.color="#123456" &&
                       edited.[1].title="Keep") "Editing did not replace the rule in place with the custom colour"
                withEditor (clickRow 0 None) (fun dialog method input color _ ->
                    note (input.Text="Project B" && method.SelectedIndex=1 && color.SelectedIndex=Theme.tabColorOrder.Length)
                         "Double-click did not restore the exact rule and custom colour"
                    dialog.CancelButton.PerformClick())
                form.Close()
            finally api.setValue("tabTitleColors",box original))
        attempt "remember-group-color" (fun () ->
            note ((Commands.find "remember-group-color").Value.enabled active) "Remember tab color for this group is dimmed on a coloured tab"
            runDone "remember-group-color" active
            note (groupColor.Value=Some(PaletteColor Theme.tabColorOrder.Head)) "Remember tab color for this group did not keep the tab's colour for the group"
            runDone "remember-group-color" active
            note groupColor.Value.IsNone "Remember tab color for this group run again did not forget it")
        attempt "clear-tab-color" (fun () ->
            runDone "remember-tab-color" active
            runDone "remember-title-color" active
            runDone "remember-group-color" active
            note (AppTabColors.remembered path && TabTitleColors.remembered (TabTitleColors.titleOf active) && groupColor.Value.IsSome) "No remembered colours to clear"
            runDone "clear-tab-color" active
            settle active
            note (not (AppTabColors.remembered path) && not (TabTitleColors.remembered (TabTitleColors.titleOf active)) && groupColor.Value.IsNone) "Clear tab color left an app, title or group colour"
            let help = Strings.Commands.clearTabColor.description
            note (help.en.Contains "app" && help.en.Contains "title" && help.en.Contains "group")
                "Clear tab color must mention all three sources of remembered colours"
            note (help.zh.Contains Strings.Common.title.zh && help.zhHant.Contains Strings.Common.title.zhHant)
                "The Chinese Clear tab color descriptions must include the title"
            note (not (tabColors.ContainsKey active)) "Clear tab color left the colour"
            let canClear() = (Commands.find "clear-tab-color").Value.enabled active
            note (not (canClear())) "Clear stayed enabled after removing all overrides"
            let original = TabTitleColors.rules()
            try
                let title = TabTitleColors.titleOf active
                api.setValue("tabTitleColors",box (TitleColors.setPart original title (Some(PaletteColor 2))))
                let options = choicesOf "tab-color" active
                note (options |> List.exists(fun item -> item.shortcutKey=Some "remember-title-part-color" && item.detail="✓"))
                    "Expected a matching title pattern"
                note (not (canClear()) && not (options |> List.exists(fun item -> item.label=tr Strings.Settings.clearTabColor)))
                    "A title pattern alone offered a Clear action that cannot remove it"
                TabTitleColors.save title (Some(PaletteColor 3))
                note (canClear()) "An exact override on top of a pattern disabled Clear"
                runDone "clear-tab-color" active
                settle active
                note (not (canClear()) && (TitleColors.matchingPart (TabTitleColors.rules()) title).IsSome)
                    "Clearing an exact override also removed the title pattern"
            finally api.setValue("tabTitleColors",box original))
        commandsRun.Add "custom-tab-color" |> ignore
        commandsRun.Add "change-tab-icon" |> ignore
        attempt "tab-icon" (fun () ->
            let options = choicesOf "tab-icon" active
            note ((options |> List.find(fun item -> item.label=tr Strings.TabMenu.restoreTabIcon)).detail="") "Restore icon was shown as a checked state instead of an action"
            note (options |> List.exists(fun item -> item.label=tr Strings.TabMenu.restoreTabIcon)) "The icon picker omitted restore"
            let layout text = choicesOf "tab-icon" active |> List.find(fun item -> item.label=tr text)
            (layout Strings.TabMenu.customOnly).run() |> ignore
            settle active
            note ((layout Strings.TabMenu.customOnly).detail="✓" && (layout Strings.TabMenu.customMain).detail="") "Tab icon layout did not update"
            match options.Head.run() with
            | Choose icons ->
                let shortcut = (Commands.byShortcut icons.Head.shortcutKey.Value).Value
                note (shortcut.scope=TabbedWindow) "System icon shortcut was global"
                shortcut.run active |> ignore
                settle active
                note (tabIcons.[active]="builtin:application") "Choosing a built-in icon did not update the tab"
                let selected = choicesOf "tab-icon" active
                match selected.Head.run() with
                | Choose icons -> note (icons.Head.detail=tr Strings.TabMenu.currentIcon) "The selected icon did not use a text status"
                | _ -> failwith "Missing icon choices"
                shortcut.run active |> ignore
                settle active
                note (not (tabIcons.ContainsKey active)) "A repeated icon shortcut did not restore the original icon"
                options |> List.find(fun item -> item.label=tr Strings.TabMenu.restoreTabIcon) |> fun item -> item.run() |> ignore
                settle active
            | _ -> failwith "Built-in icons did not open a choice list")
        attempt "restore-tab-icon" (fun () ->
            note (List.forall2 (<>) (Localization.all Strings.Commands.restoreTabIcon.description)
                                    (Localization.all Strings.Commands.changeTabIcon.description))
                 "Restore tab icon must not describe choosing a custom picture"
            note (not ((Commands.find "restore-tab-icon").Value.enabled active)) "Restore tab icon is offered without a custom icon"
            let group = groups() |> List.find(fun group -> (group :> IGroup).windows.contains((=)active))
            (group :> IGroup).run(SetTabIcon(active,Some "missing-test-icon.png"))
            settle active
            note (tabIcons.ContainsKey active) "Setting a tab icon did not reach the owning service"
            note ((Commands.find "restore-tab-icon").Value.enabled active) "Restore tab icon is dimmed with a custom icon"
            runDone "restore-tab-icon" active
            settle active
            note (not (tabIcons.ContainsKey active)) "Restore tab icon left the override")
        attempt "move-tab-right" (fun () ->
            let before = lorderOf active |> List.findIndex ((=) active)
            runDone "move-tab-right" active
            settle active
            note (lorderOf active |> List.findIndex ((=) active)=before+1) "Move tab right did not move the tab")
        attempt "move-tab-left" (fun () ->
            let before = lorderOf active |> List.findIndex ((=) active)
            runDone "move-tab-left" active
            settle active
            note (lorderOf active |> List.findIndex ((=) active)=before-1) "Move tab left did not move the tab")
        attempt "sort-tabs" (fun () ->
            runDone "sort-tabs" active
            settle active
            note (tabTitles active=["Alpha";"Bravo";"Charlie"]) (sprintf "Sort tabs left %A" (tabTitles active)))
        attempt "detach-tab" (fun () ->
            runDone "detach-tab" active
            note (called (sprintf "detachTab %d" active)) "Move tab to a new group did not take the tab out")
        attempt "edit-groups" (fun () ->
            runDone "edit-groups" active
            note (called (sprintf "editGroups %d" active)) "Edit groups did not open the editor over the tab in front")
        attempt "ungroup-tabs" (fun () ->
            while not calls.IsEmpty do calls.TryDequeue() |> ignore
            runDone "ungroup-tabs" active
            note (called (sprintf "detachTab %d" (hwndOf "Bravo")) && called (sprintf "detachTab %d" (hwndOf "Charlie")))
                 "Ungroup this group did not take every other tab out"
            note (not (called (sprintf "detachTab %d" active))) "Ungroup this group took out the tab in front too"
            note ((Commands.find "ungroup-tabs").Value.enabled (hwndOf "Delta")) "Ungroup this group is dimmed in a group of two")
        attempt "group-stack-by-app" (fun () ->
            let command = (Commands.find "group-stack-by-app").Value
            let read() =
                let mutable doneReading = false
                groupA.readShownChoices(fun () -> doneReading <- true)
                pumpUntil "Reading group stacking" (fun () -> doneReading)
            read()
            let order = lorderOf active
            note (command.state active=Some false && command.state IntPtr.Zero=None) "Stack by app ignored the global default or lacked a target"
            try
                api.setValue("tabStacking",box "Dropdown")
                note (command.state active=Some true) "An inherited stack switch kept the old global value until the palette reopened"
            finally api.setValue("tabStacking",box "Off")
            settle active
            for enabled in [true;false] do
                runDone command.id active
                note (command.state active=Some enabled) "The palette did not immediately reflect the group stacking switch"
                read()
                note (command.state active=Some enabled && onGroup groupA (fun g ->
                    g.ts.stackByApp=enabled && g.ts.hasStacks=enabled && g.lorder.list=order))
                    "The group stacking switch disagreed with the palette or reordered windows"
                for id in ["next-tab";"previous-tab";"move-tab-left";"move-tab-right";"close-other-tabs";"close-tabs-after"] do
                    note ((Commands.find id).Value.enabled active <> enabled)
                         (sprintf "%s did not follow the visible tabs when the group became one stack or separated" id)
                note ((Commands.find "number-leader").Value.enabled active)
                     "Folding the only stack disabled direct access to its windows"
                if enabled then
                    let showNumbers (g:WindowGroup) value = g.ts.numberBadges <- value
                    let showDropSlots (g:WindowGroup) value = g.ts.showDropSlots value
                    for temporary in [showNumbers;showDropSlots] do
                        try
                            onGroup groupA (fun g -> temporary g true)
                            settle active
                            note ((Commands.find "stack-display").Value.enabled active && not ((Commands.find "next-tab").Value.enabled active))
                                 "Number hints or drag slots changed the shortcuts for a folded stack"
                        finally onGroup groupA (fun g -> temporary g false)
                    for opened in [true;false] do
                        onGroup groupA (fun g -> g.ts.toggleStack(Tab active))
                        settle active
                        note ((Commands.find "next-tab").Value.enabled active=opened)
                             "Expanding or folding the only stack left the switch shortcut in the wrong state"
                note (not (onGroup groupB (fun g -> g.ts.stackByApp)) && (api.getValue "tabStacking" :?> string)="Off")
                    "The palette changed another group or the global stack mode")
        attempt "stack-display" (fun () ->
            let other = hwndOf "Bravo"
            let read() =
                let mutable doneReading = false
                groupA.readShownChoices(fun () -> doneReading <- true)
                pumpUntil "Stack display choices" (fun () -> doneReading)
            let display = (Commands.find "stack-display").Value
            let edit operation = onGroup groupA (fun group -> group.ts.editStack operation)
            // A hotkey or CLI command can run before the palette has ever read this group.
            groupA.shownChoices <- None
            note (edit (StackSelected [Tab active;Tab other])) "The palette fixture could not create a manual stack"
            try
                settle active
                note (display.enabled active && display.current other=tr Strings.TabMenu.useGlobalSettings)
                     "Stack display required opening the palette first"
                read()
                note (display.enabled active && not(display.enabled (hwndOf "Charlie"))) "Stack display was offered to the wrong tabs"
                let options = choicesOf "stack-display" active
                note (options |> List.map(fun item -> item.label,item.detail) =
                        [tr Strings.Settings.stackDropdown,""; tr Strings.Settings.stackAccordion,""; tr Strings.TabMenu.useGlobalSettings,"✓"])
                     "Stack display should end with the checked global default after the two local choices"
                let row = (CommandPalette.actionsPage active).entries |> List.find(fun entry -> entry.title=tr Strings.TabMenu.stackDisplay)
                for label in display.choiceLabels do
                    note (TabSearch.matches (tr label) row) "The palette did not find a local stack style"
                for label,style in [Strings.Settings.stackDropdown,StackDropdown;Strings.Settings.stackAccordion,StackAccordion;Strings.TabMenu.useGlobalSettings,FollowStackSetting] do
                    let item = options |> List.find(fun item -> item.label=tr label)
                    item.run() |> ignore
                    settle active
                    note (display.current other=tr label && onGroup groupA (fun g -> g.ts.stackStyle(Tab active)=Some style && g.ts.stackMode="Off"))
                         "A palette style failed to update the stack or changed the global mode"
            finally
                edit (Unstack(Tab active)) |> ignore
                settle active
            note (not (display.enabled active) && display.current other="") "A dismantled stack kept its command until the next palette read")
        attempt "move-tab-to-group" (fun () ->
            note (not (Strings.Commands.moveTabToGroup.description.en.Contains "first tab"))
                 "Move tab to group still describes only the first tab"
            let bravo = hwndOf "Bravo"
            let options = choicesOf "move-tab-to-group" bravo
            // Each group by an icon for each of its apps and the title of its window in front, then
            // its other tabs, so groups whose front windows share a title can still be told apart.
            note ((Strings.TabSearch.windows 1).en="1 window") "One window is counted as \"1 windows\""
            match options |> List.tryFind(fun option -> option.label.Contains "Delta") with
            | Some delta ->
                let front = delta.windows |> List.tryHead |> Option.map(fun hwnd -> windows |> List.find(fun (_,h) -> h=hwnd) |> fst)
                note (delta.windows.Length=2 && front.IsSome && delta.label.StartsWith front.Value && delta.label.Contains "Echo")
                     (sprintf "Move tab to group… names the group of Delta and Echo %A, its front window %A" delta.label front)
                note (delta.detail=tr (Strings.TabSearch.windows 2)) (sprintf "Move tab to group… counts the group of two as %A" delta.detail)
                delta.run() |> ignore
                let holds (info:GroupInfo) = onGroup info (fun group -> group.lorder.list |> List.contains bravo)
                try pumpUntil "Moving a tab to another group" (fun () -> holds groupB && not (holds groupA))
                with _ -> issues.Add(sprintf "Move tab to group… left the tab: first group %A, second %A, windows %A/%A"
                                         (tabTitles (hwndOf "Alpha")) (onGroup groupB (fun group -> group.lorder.list))
                                         ((groupA :> IGroup).windows.list) ((groupB :> IGroup).windows.list))
                note groupB.group.isManual "Moving a tab by command did not protect its destination"
            | None -> issues.Add(sprintf "Move tab to group… did not offer the other group, only %A" (options |> List.map(fun option -> option.label))))
        attempt "Move selected tabs" (fun () ->
            let batch = [hwndOf "Echo";hwndOf "Bravo"]
            let move (label:string) source target =
                let option = Commands.moveTabChoices batch |> List.find(fun choice -> choice.label.Contains label)
                option.run() |> ignore
                let order info = onGroup info (fun g -> g.lorder.list |> List.filter(fun hwnd -> List.contains hwnd batch))
                pumpUntil "Moving both selected tabs in order" (fun () -> (order source).IsEmpty && order target=batch)
            move "Alpha" groupB groupA
            note (onGroup groupB (fun g -> g.lorder.list=[hwndOf "Delta"])) "Batch move included an unselected window"
            move "Delta" groupA groupB)
        // The groups to move a tab to, each with its apps' icons, in a light and a dark theme,
        // pictures kept with the logs. The helper windows are one app, so a row for a group of
        // three apps stands beside them, with three of them given other programs' icons.
        let otherApps = ["Split one","explorer.exe";"Close one",@"System32\notepad.exe";"All one",@"System32\cmd.exe"]
        let iconsSet = ref false
        helper.asyncInvoke(fun () ->
            for title,program in otherApps do
                let path = Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.Windows,program)
                Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun form -> form.Text=title)
                |> Option.iter(fun form -> try form.Icon <- Icon.ExtractAssociatedIcon path with _ -> ())
            iconsSet.Value <- true)
        pumpUntil "Other programs' icons on the helper windows" (fun () -> iconsSet.Value)
        let mixed = { label=otherApps |> List.map fst |> String.concat " · "; detail=tr (Strings.TabSearch.windows 3); swatch=None
                      shortcutKey=None; templateTargets=[]; windows=hwndOf "Split one" :: (otherApps |> List.map(fst >> hwndOf)); run=(fun () -> Done); preview=None; undo=None; concealed=false }
        let themeBefore = api.getValue "tabThemeMode"
        for mode in ["light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            let groupsPalette = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
            groupsPalette.Show()
            groupsPalette.ShowChoices(tr Strings.Commands.moveTabToGroup.caption,mixed::choicesOf "move-tab-to-group" active)
            pump 150
            let icons = groupsPalette.RowIcons
            note (icons.Length>1 && List.head icons=3 && List.forall (fun count -> count>=1) icons)
                 (sprintf "Move tab to group… rows show %A icons in the %s theme, not three for three apps and one for each other" icons mode)
            // Every row's name starts after the most icons a row has, so the names stay lined up.
            note (groupsPalette.RowNameLefts |> List.distinct |> List.length=1) (sprintf "Move tab to group… names start at %A" groupsPalette.RowNameLefts)
            // The one opened last, should one before it still be on its way out.
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible && form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
            |> Seq.tryLast
            |> Option.iter(fun form ->
                use image = new Bitmap(form.Width,form.Height)
                form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "command-palette-groups-%s.png" mode)))
            groupsPalette.Close()
            pump 100
        api.setValue("tabThemeMode",themeBefore)
        attempt "group-icons-only" (fun () ->
            runDone "group-border-inherit" active
            runDone "group-icons-only" active
            note (onGroupOf active (fun group -> group.isIconOnly)) "Show icons only did not take the titles away"
            runDone "group-icons-only" active
            note (not (onGroupOf active (fun group -> group.isIconOnly))) "Show icons only run again did not bring them back")
        attempt "group-tab-position" (fun () ->
            let options = choicesOf "group-tab-position" active
            note (options.Length=5) "Position tabs for this group… does not offer top, bottom, left and right"
            if options.Length=5 then
                if options.[4].detail="✓" then
                    options.[1].preview.Value()
                    options.[1].undo.Value()
                    note (onGroupOf active (fun group -> group.ts.dockChoice.IsNone)) "Preview pinned the inherited position"
                let bottom = (Commands.byShortcut options.[1].shortcutKey.Value).Value
                note (bottom.scope=TabbedWindow && not (bottom.enabled IntPtr.Zero)) "A group choice took keys outside tabbed windows"
                bottom.run active |> ignore
                note (onGroupOf active (fun group -> group.ts.dock)=TabDockBottom) "Position tabs for this group… bottom did not move the tabs"
                let other = hwndOf "Delta"
                options.[2].run() |> ignore
                bottom.run other |> ignore
                bottom.run active |> ignore
                bottom.run active |> ignore
                note (onGroupOf other (fun group -> group.ts.dock)=TabDockBottom) "A group shortcut affected another group"
                bottom.run other |> ignore
                note (onGroupOf other (fun group -> group.ts.dock)=TabDockTop) "A group shortcut lost its previous value"
                note (onGroupOf active (fun group -> group.ts.dock)=TabDockLeft) "Position tabs for this group… left did not move the tabs"
                options.[4].run() |> ignore
                note (onGroupOf active (fun group -> group.ts.dockChoice.IsNone)) "Position reset left an override"
                options.[0].run() |> ignore
                note (onGroupOf active (fun group -> group.ts.dock)=TabDockTop) "Position tabs for this group… top did not bring them back")
        attempt "group-tab-alignment" (fun () ->
            let options = choicesOf "group-tab-alignment" active
            note (options.Length=4) "Align tabs for this group… does not offer three places"
            if options.Length=4 then
                options.[0].run() |> ignore
                note (onGroupOf active (fun group -> group.ts.getAlignment TabUp)=TabLeft) "Align tabs for this group… did not align the tabs"
                options.[3].run() |> ignore
                note (onGroupOf active (fun group -> group.ts.inheritsAlignment && group.ts.dockChoice=Some TabDockTop)) "Alignment reset changed position"
                options.[0].run() |> ignore
                let pos = choicesOf "group-tab-position" active
                if pos.Length=5 then
                    pos.[2].run() |> ignore
                    let alignmentCmd = (Commands.find "group-tab-alignment").Value
                    pumpUntil "Vertical alignment label did not update after docking left" (fun () -> alignmentCmd.current active=tr Strings.Common.top)
                    let verticalLabels = choicesOf "group-tab-alignment" active |> List.map(fun item -> item.label)
                    note (verticalLabels=[tr Strings.Common.top;tr Strings.Common.center;tr Strings.Common.bottom;tr (Strings.TabMenu.useGlobalValue Strings.Common.center)])
                         (sprintf "Vertical group alignment offered %A instead of Top/Center/Bottom" verticalLabels)
                    pos.[0].run() |> ignore
                    pumpUntil "Horizontal alignment label did not restore after docking top" (fun () -> alignmentCmd.current active=tr Strings.Common.left))
        attempt "group-auto-hide" (fun () ->
            let options = choicesOf "group-auto-hide" active
            note (options.Length=4) "Auto-hide needs three modes and a reset"
            if options.Length=4 then
                let always = (Commands.byShortcut options.[2].shortcutKey.Value).Value
                always.run active |> ignore
                always.run active |> ignore
                note (onGroupOf active (fun group -> group.menuChoices.autoHideMode.IsNone)) "Auto-hide failed to return to following the global setting"
                options.[2].run() |> ignore
                note (onGroupOf active (fun group -> group.bb.read("autoHideMode",""))="Always") "Auto-hide tabs for this group… did not set the group's mode"
                options.[3].run() |> ignore
                note (onGroupOf active (fun group -> group.behavior.autoHide.IsNone)) "Auto-hide reset left an override"
                options.[0].run() |> ignore)
        attempt "group-defaults" (fun () ->
            let resets = choicesOf "group-defaults" active
            let labels = [Strings.Settings.tabPosition.caption; Strings.Settings.tabAlignment.caption; Strings.Settings.autoHide.caption
                          Strings.TabMenu.showIconsOnly; Strings.Settings.tabColumnWidth.caption; Strings.TabMenu.combineTaskbarIcons
                          Strings.TabMenu.groupBorder; Strings.TabMenu.stackByApp; Strings.TabMenu.transparentMode
                          Strings.Commands.restoreAllGroupDefaults]
            let toggle key = if api.getValue key :?> bool then Strings.TabSearch.on else Strings.TabSearch.off
            let values = [Strings.TabMenu.top;Strings.Common.center;Strings.Common.never;toggle "showIconsOnly"
                          Strings.TabMenu.borderPixels (api.getValue "tabColumnWidth" :?> int);toggle "combineIconsInTaskbar";toggle "showGroupBorders";Strings.Settings.colorsOff
                          toggle "keepInactiveOffScreen"]
            let expected = List.map2 Strings.TabMenu.withValue (List.take values.Length labels) values @ [List.last labels]
            note (List.map (fun (item:CommandChoice) -> item.label) resets=List.map tr expected) "Group reset choices lost their global values"
            api.setValue("autoHideMode",box "Maximized")
            let changed = choicesOf "group-defaults" active
            note (changed.[2].label=tr (Strings.TabMenu.withValue Strings.Settings.autoHide.caption Strings.Common.whenMaximized)) "Group override hid the new global value"
            api.setValue("autoHideMode",box "Never")
            note (not (Commands.find "group-border-inherit").Value.listed && resets.[6].shortcutKey=Some "group-border-inherit") "Duplicate border reset or lost shortcut"
            let keys = resets |> List.choose(fun item -> item.shortcutKey)
            note (List.distinct keys |> List.length = labels.Length) "Group reset shortcuts share a binding"
            let shortcuts = keys |> List.map(fun key -> (Commands.byShortcut key).Value)
            note (shortcuts |> List.forall(fun cmd -> cmd.scope=TabbedWindow && not (cmd.enabled IntPtr.Zero))) "Group reset shortcuts escaped tabbed windows"
            match run "group-column-width" active with
            | Ask q ->
                note (q.accept "315"=None && onGroupOf active (fun g -> g.ts.widthChoice=Some 315)) "Group width not applied"
                resets.[3].run() |> ignore
                note (onGroupOf active (fun g -> g.ts.widthChoice=Some 315 && g.ts.iconChoice.IsNone)) "Resetting icons changed width"
                shortcuts.[4].run active |> ignore
                note (onGroupOf active (fun g -> g.ts.widthChoice.IsNone)) "Group width reset lost inheritance"
                let other = hwndOf "Delta"
                let before = onGroupOf other (fun g -> g.menuChoices)
                let globalHide = api.getValue "keepInactiveOffScreen" :?> bool
                let info = (groupOf active).Value
                info.isTaskbarChosen <- true
                onGroupOf active (fun g ->
                    g.run(SetTabDock TabDockRight)
                    g.run(SetTabAlignment TabRight)
                    g.run(SetAutoHide "Always")
                    g.run(SetGroupColumnWidth 310)
                    g.run ToggleIconsOnly
                    g.run ToggleStackByApp
                    g.transparentMode <- not globalHide
                    g.run(SetGroupBorderWidth 5))
                (List.last shortcuts).run active |> ignore
                pumpUntil "Reset all left a group override" (fun () ->
                    groupOf active |> Option.exists(fun current ->
                        not current.isTaskbarChosen && onGroup current (fun g ->
                            let s = g.menuChoices
                            s.dock.IsNone && s.alignments.IsEmpty && g.ts.position.IsNone && s.autoHideMode.IsNone &&
                            s.columnWidth.IsNone && s.iconOnly.IsNone && s.stackByApp.IsNone && s.border.IsNone &&
                            s.transparentMode=globalHide)))
                note (onGroupOf other (fun g -> g.menuChoices)=before) "Reset all affected a different group"
                onGroupOf active (fun g -> g.run(SetTabDock TabDockTop); g.run(SetTabAlignment TabLeft); g.run(SetAutoHide "Never"))
            | _ -> note false "Missing group width editor")
        attempt "group border editor" (fun () ->
            let initial = {visibility=None;width=3;radius=8;includeTabs=false;activeOnly=false;color=Some(PaletteColor 6);opacity=100}
            let mutable shape = initial
            let matches (w,r,i) = shape={initial with width=w;radius=r;color=Option.map PaletteColor i}
            let ink = GroupBorder.color false Color.Blue None
            let edit() = new BorderEditorWindow(initial,ink,"Sample",(fun values -> shape <- values))
            let swatches (window:BorderEditorWindow) =
                window.Controls |> Seq.cast<Control> |> Seq.choose(function :? RadioButton as r -> Some r | _ -> None) |> Seq.toList
            use editor = edit()
            editor.Show()
            let colors = swatches editor
            note (colors.Length=Theme.tabPaletteSize && (colors |> List.filter(fun c -> c.Checked)).Length=1)
                 "The border editor should offer the entire palette and a single current selection"
            note ((colors |> List.find(fun c -> c.Checked)).AccessibleName=tr Strings.Settings.tabColorNames.[6])
                 "The border editor lost the group's existing choice"
            for i in 0..Theme.tabPaletteSize-1 do
                colors.[i].PerformClick()
                editor.Refresh()
                note (matches (3,8,Some Theme.tabColorOrder.[i])) "A swatch changed the shape or selected the wrong color"
            editor.GroupColorToggle.Checked <- true
            editor.Refresh()
            note (matches (3,8,None)) "The automatic color option should clear the override"
            note (colors |> List.forall(fun c -> not c.Visible)) "Automatic color left palette swatches visible"
            editor.GroupColorToggle.Checked <- false
            note (colors |> List.forall(fun c -> c.Visible && c.Top>=editor.ColorInput.Bottom)) "Manual colors should appear below the color input"
            colors.[0].PerformClick()
            let sendMouse (slider:Control) name x =
                let method = typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                method.Invoke(slider,[|box (MouseEventArgs(MouseButtons.Left,1,x,slider.Height/2,0))|]) |> ignore
            let drag (slider:Control) =
                let before = shape
                sendMouse slider "OnMouseDown" 0
                sendMouse slider "OnMouseMove" slider.Width
                note (shape=before) "A slider applied intermediate values outside the editor"
                slider.Capture <- false
            let widthSlider = editor.Controls.["border-width-slider"]
            let radiusSlider = editor.Controls.["border-radius-slider"]
            editor.OpacityInput.Value <- 47M
            drag editor.Controls.["border-opacity-slider"]
            note (editor.OpacityInput.Value=100M && shape.opacity=100) "Losing capture did not save the last opacity"
            drag widthSlider
            drag radiusSlider
            note (editor.Thickness.Value=24M && editor.Rounding.Value=64M) "Dragging did not update both number fields"
            let expanded = editor.Height
            editor.MatchWindow.Checked <- true
            note (not radiusSlider.Visible && not editor.Rounding.Visible && widthSlider.Visible && editor.Height<expanded) "Automatic corners should collapse only radius editing"
            editor.MatchWindow.Checked <- false
            note (radiusSlider.Visible && editor.Height=expanded && editor.Rounding.Value=64M) "Manual corners did not restore the radius slider"
            editor.Refresh()
            note (matches (24,64,Some Theme.tabColorOrder.Head)) "Changing either field must redraw the new border with both values"
            editor.Thickness.Value <- 0M
            editor.Rounding.Value <- 0M
            editor.Refresh()
            note (matches (0,0,Some Theme.tabColorOrder.Head)) "Zero must be reachable in both fields"
            editor.HexInput.Text <- "#2e80BF"
            editor.OpacityInput.Value <- 47M
            editor.Refresh()
            note (shape.color=Theme.parseTabColor "#2E80BF" && shape.opacity=47) "HEX and opacity did not preview"
            editor.HexInput.Text <- "#zzzzzz"
            editor.Refresh()
            note (shape.color=Theme.parseTabColor "#2E80BF") "Invalid HEX replaced a valid color"
            let key = typeof<Form>.GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            key.Invoke(editor,[|box (Message());box Keys.Escape|]) |> ignore
            note (editor.IsDisposed && shape.width=0 && shape.radius=0 && shape.opacity=47 && shape.color=Theme.parseTabColor "#2E80BF")
                 "Escape should close and keep the last valid border edits"
            use kept = edit()
            kept.Show()
            let reset = kept.Controls.["border-reset"] :?> SettingsResetButton
            let titleEnd = Dpi.scale 22 + TextRenderer.MeasureText(kept.Text,SettingsUi.sectionFont()).Width
            note (reset.Left>=titleEnd && reset.Left<=titleEnd+Dpi.scale 10)
                 "The reset icon should sit immediately after the border title"
            kept.Rounding.Value <- 62M
            reset.PerformClick()
            note (not reset.Offered) "Reset should disappear at the default style"
            kept.Refresh()
            note (shape=GroupBorderStyle.Default) "Reset did not restore the automatic color with the default shape"
            kept.GroupColorToggle.Checked <- false
            (swatches kept).[1].PerformClick()
            kept.Thickness.Value <- 12M
            kept.MatchWindow.Checked <- false
            kept.Rounding.Value <- 37M
            let close = kept.Controls.["border-close"] :?> Button
            let hit point =
                let p = kept.PointToScreen(point)
                let packed = (p.Y <<< 16) ||| (p.X &&& 0xffff)
                WinUserApi.SendMessage(kept.Handle,WindowMessages.WM_NCHITTEST,IntPtr.Zero,IntPtr(packed))
            note (reset.Offered && hit (Point(reset.Left+5,reset.Top+5))=IntPtr(HitTestMousePositionCodes.HTCLIENT) &&
                  hit (Point(Dpi.scale 40,Dpi.scale 24))=IntPtr(HitTestMousePositionCodes.HTCAPTION) &&
                  hit (Point(close.Left+5,close.Top+5))=IntPtr(HitTestMousePositionCodes.HTCLIENT) &&
                  hit (Point(Dpi.scale 40,Dpi.scale 100))=IntPtr(HitTestMousePositionCodes.HTCLIENT))
                 "Only the title should start a border editor drag"
            // The hidden desktop need not grant another form foreground activation.
            let mutable deactivated = false
            kept.Deactivate.Add(fun _ -> deactivated <- true)
            WinUserApi.SendMessage(kept.Handle,WindowMessages.WM_ACTIVATE,IntPtr.Zero,IntPtr.Zero) |> ignore
            note deactivated "The editor did not receive deactivation"
            note (kept.Visible && not kept.IsDisposed) "Changing focus closed the border editor"
            kept.Activate()
            close.PerformClick()
            note kept.IsDisposed "The title bar close button left the editor open"
            note (matches (12,37,Some Theme.tabColorOrder.[1])) "Closing before the next repaint lost the last field values"
            let saves = ResizeArray<GroupBorderStyle>()
            use closing = new BorderEditorWindow(initial,ink,"Sample",saves.Add)
            closing.Show()
            let opacitySlider = closing.Controls.["border-opacity-slider"]
            sendMouse opacitySlider "OnMouseDown" 0
            sendMouse opacitySlider "OnMouseMove" (opacitySlider.Width/2)
            let pending = int closing.OpacityInput.Value
            closing.Close()
            note (pending<>initial.opacity && Seq.toList saves=[{initial with opacity=pending}])
                 "Closing during a drag should save the pending border exactly once"
            let mutable local = Some initial
            let mutable defaults = GroupBorderStyle.Default
            use groupEditor = new BorderEditorWindow(initial,ink,"Sample",(fun style -> local <- Some style),
                                                      globalEnabled=(fun () -> false),
                                                      readCurrent=(fun () -> defaultArg local defaults,local.IsNone),
                                                      useGlobal=(fun () -> local <- None; defaults))
            groupEditor.Show()
            let visible = groupEditor.Controls.["group-border-visible"] :?> SettingsToggle
            note (not visible.Checked && local=Some initial) "Opening the editor should leave global borders off"
            let compact = groupEditor.Height
            let collapsed() =
                visible.Visible && groupEditor.Controls.["border-footer-close"].Visible &&
                not groupEditor.Thickness.Visible && not groupEditor.Rounding.Visible &&
                not groupEditor.ColorInput.Visible && not groupEditor.Controls.["border-divider"].Visible &&
                not groupEditor.Controls.["border-include-tabs"].Visible && not groupEditor.Controls.["active-group-border-only"].Visible &&
                groupEditor.Height=compact
            note (collapsed()) "Inherited off should hide appearance and behavior"
            visible.Checked <- true
            note (local=Some {initial with visibility=Some true}) "The editor did not opt this group in"
            let width = groupEditor.Controls.["border-width-slider"]
            sendMouse width "OnMouseDown" 0
            note (width.Visible && width.Capture && groupEditor.Thickness.Value=0M && local.Value.width=3)
                 "Passing through zero collapsed the editor or saved mid-drag"
            sendMouse width "OnMouseMove" (width.Width/2)
            note (groupEditor.Thickness.Value=12M && local.Value.width=3) "Dragging should preview locally"
            sendMouse width "OnMouseUp" width.Width
            width.Capture <- false
            note (local.Value.width=24) "Mouse release did not commit the final pointer position"
            groupEditor.Thickness.Value <- decimal initial.width
            let includeTabs = groupEditor.Controls.["border-include-tabs"] :?> SettingsToggle
            let activeOnly = groupEditor.Controls.["active-group-border-only"] :?> SettingsToggle
            activeOnly.Checked <- true
            includeTabs.Checked <- true
            groupEditor.OpacityInput.Value <- 42M
            visible.Checked <- false
            note (collapsed()) "The group switch should collapse all border details"
            visible.Checked <- true
            note (groupEditor.Height>compact && groupEditor.Rounding.Visible && groupEditor.ColorInput.Visible &&
                  activeOnly.Visible && activeOnly.Checked && includeTabs.Checked && groupEditor.OpacityInput.Value=42M)
                 "Re-enabling the border should restore the previous controls and values"
            note (local=Some {initial with visibility=Some true;opacity=42;includeTabs=true;activeOnly=true}) "Opacity should save before repaint or close"
            groupEditor.Thickness.Value <- 0M
            note (not visible.Checked) "A zero-width border should not appear enabled"
            visible.Checked <- true
            note (groupEditor.Thickness.Value=2M && local.Value.visibility=Some true) "Enabling a zero-width border should restore its default width"
            let follow = groupEditor.Controls.["border-reset"] :?> SettingsResetButton
            note (follow.Offered && follow.AccessibleName=tr Strings.TabMenu.useGlobalBorder) "Group reset should offer the global style"
            follow.PerformClick()
            note (not visible.Checked && collapsed()) "Reset should follow the disabled global switch"
            note (not includeTabs.Checked && not activeOnly.Checked) "Reset did not restore the inherited border behavior"
            note (not follow.Offered) "Inherited borders should hide reset"
            note local.IsNone "Use global style should clear the override immediately"
            defaults <- {defaults with width=9;opacity=52}
            WinUserApi.SendMessage(groupEditor.Handle,WindowMessages.WM_ACTIVATE,IntPtr.Zero,IntPtr.Zero) |> ignore
            WinUserApi.SendMessage(groupEditor.Handle,WindowMessages.WM_ACTIVATE,IntPtr(1),IntPtr.Zero) |> ignore
            note (local.IsNone && groupEditor.Thickness.Value=9M && groupEditor.OpacityInput.Value=52M)
                 "Returning to an open group editor should load changed defaults without creating an override"
            groupEditor.Close()
            note local.IsNone "Closing recreated a group override")
        // Each shows the group's value now beside it once read from the group, ticked among its choices.
        attempt "group values shown" (fun () ->
            let info = (groupOf active).Value
            let mutable read = false
            info.readShownChoices(fun () -> read <- true)
            pumpUntil "The group's choices read" (fun () -> read)
            let palettePage = CommandPalette.actionsPage active
            let keepId,hideId = "group-keep-window-sizes","group-inactive-off-screen"
            let behaviorRow id =
                let command = (Commands.find id).Value
                palettePage.entries |> List.find(fun entry -> entry.title=tr command.text.caption)
            let keep,hide = behaviorRow keepId,behaviorRow hideId
            let globalId = "toggle-keep-inactive-off-screen"
            let globalHide = behaviorRow globalId
            for entry in [hide;globalHide] do
                note (TabSearch.matches "shadow" entry && TabSearch.matches "阴影" entry)
                     "Window shadow settings were missing from palette search"
            let turn id row =
                commandsRun.Add id |> ignore
                match palettePage.choose row with Stay -> () | _ -> issues.Add(id+" closed the palette")
            let checkModes keepSize offScreen =
                pumpUntil "The palette updating both window behavior switches" (fun () ->
                    (palettePage.aside "" keep).switch=Some keepSize && (palettePage.aside "" hide).switch=Some offScreen)
                note (onGroupOf active (fun group -> group.keepWindowSizes,group.transparentMode)=(keepSize,offScreen))
                     "The palette and tab menu disagree about window behavior"
            for enabled in [true;false] do
                turn globalId globalHide
                note ((palettePage.aside "" globalHide).switch=Some enabled) "The global off-screen switch stayed stale"
                checkModes false enabled
                turn hideId hide
                checkModes false (not enabled)
                let reset() =
                    choicesOf "group-defaults" active
                    |> List.find(fun item -> item.shortcutKey=Some(ChoiceShortcut.key "group-defaults" "inactive-off-screen"))
                note ((reset()).detail="") "A group override was marked as following the global off-screen setting"
                (reset()).run() |> ignore
                checkModes false enabled
                note ((reset()).detail="✓") "Reset did not mark the global off-screen setting"
            note (TabSearch.matches "window behavior" keep && TabSearch.matches "window behavior" hide && TabSearch.matches "透明" hide)
                 "Window behavior switches were missing from palette search"
            use standalone = new Form()
            standalone.StartPosition <- FormStartPosition.Manual
            standalone.Location <- Screen.PrimaryScreen.WorkingArea.Location + Size(40,80)
            standalone.Show()
            let outlines() =
                Application.OpenForms |> Seq.cast<Form>
                |> Seq.choose(function :? GroupFrame as frame when frame.Visible -> Some frame | _ -> None)
                |> Seq.toList
            let outlineCount = outlines().Length
            let hookCount = ResourceCounters.hookCount()
            let standaloneCommand = (Commands.find "group-always-on-top").Value
            note (standaloneCommand.scope=Everywhere && standaloneCommand.enabled standalone.Handle) "Standalone topmost command is unavailable"
            for expected in [true;false] do
                standaloneCommand.run standalone.Handle |> ignore
                note (standaloneCommand.state standalone.Handle=Some expected) "Standalone window topmost did not toggle"
                note (outlines().Length=outlineCount+(if expected then 1 else 0)) "Standalone topmost outline did not toggle"
            note (ResourceCounters.hookCount()=hookCount) "Unpinning left outline hooks installed"
            standaloneCommand.run standalone.Handle |> ignore
            let pinned = OS().windowFromHwnd standalone.Handle
            let outline = outlines() |> List.find(fun frame -> (OS().windowFromHwnd frame.Handle).isTopMost && frame.Bounds.Contains(pinned.visibleBounds.Rectangle))
            let outlineWindow = OS().windowFromHwnd outline.Handle
            note (outlineWindow.isTopMost && outlineWindow.zorder<pinned.zorder) "Standalone outline is behind the pinned window"
            pump 100
            let beforeMove = outlineWindow.bounds.Rectangle
            let original = standalone.Location
            standalone.Location <- original + Size(52,42)
            pump 400
            let afterMove = outlineWindow.bounds.Rectangle
            note (afterMove<>beforeMove && afterMove.Contains(pinned.visibleBounds.Rectangle))
                 "Standalone outline did not follow a move before the fallback"
            standalone.Location <- original
            pump 400
            note (outlineWindow.bounds.Rectangle=beforeMove) "The outline stayed behind on returning to the original position"
            standalone.Hide()
            pumpUntil "Standalone outline hiding with its window" (fun () -> not outline.Visible)
            standalone.Close()
            pumpUntil "Standalone outline disposal on close" (fun () -> outline.IsDisposed)
            note (ResourceCounters.hookCount()=hookCount) "Closing the last pinned window left outline hooks installed"
            let topId = "group-always-on-top"
            let top = behaviorRow topId
            // WindowTabs only lays out chrome for on-screen windows.
            let front = onGroupOf active (fun group -> group.topWindow)
            let originalPosition = (OS().windowFromHwnd front).bounds.location
            let moveFront (point:Point) = helper.asyncInvoke(fun () -> (Control.FromHandle(front) :?> Form).Location <- point)
            let work = Screen.PrimaryScreen.WorkingArea
            moveFront (Point(work.Left+40,work.Top+80))
            pumpUntil "The on-screen group getting a frame" (fun () -> onGroupOf active (fun group -> group.bounds.value.IsSome))
            let size = Size(160,100)
            let accent = Color.MediumVioletRed
            let body = Rectangle(100,100,200,140)
            let inset = Dpi.scale 2
            note (SplitTransition.contentBounds(body,Rectangle.Empty,borderInset=inset)=Rectangle.Inflate(body,-inset,-inset))
                 "The tab switch cover would flash over the live border"
            let inside = Rectangle(100,100,200,30)
            let cover = SplitTransition.contentBounds(body,inside,borderInset=inset)
            note (cover.Top=inside.Bottom && cover.Left=body.Left+inset && cover.Right=body.Right-inset)
                 "The fade must clear both inside tabs and the side borders"
            note ((GroupBorder.extension body inside).IsEmpty) "Inside tabs should keep the ordinary outline"
            for bar,edge,seam,empty in
                [ Rectangle(140,70,120,30),Point(100,0),Point(100,30),Point(10,10)
                  Rectangle(140,240,120,30),Point(100,169),Point(100,139),Point(10,160)
                  Rectangle(70,120,30,100),Point(0,70),Point(30,70),Point(10,5)
                  Rectangle(300,120,30,100),Point(229,70),Point(199,70),Point(220,5) ] do
                note (GroupBorder.extension body bar=bar) "Lost the visible tab bar at a dock edge"
                use joined = GroupBorder.renderJoined body bar accent 2 8
                let pixel (p:Point) = joined.GetPixel(p.X,p.Y).A
                note (pixel edge=255uy && pixel seam=0uy && pixel empty=0uy) ("Incorrect tab outline at "+string bar)
            let borderVisible() =
                onGroupOf active (fun group ->
                    outlines() |> List.exists(fun frame ->
                        let window = OS().windowFromHwnd frame.Handle
                        window.parent.hwnd=group.ts.hwnd && not window.isTopMost &&
                        window.zorder<(OS().windowFromHwnd group.topWindow).zorder &&
                        (group.bounds.value |> Option.exists(fun bounds -> frame.Bounds=bounds.Rectangle)) &&
                        (WinUserApi.GetWindowLong(frame.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x20L)<>0L))
            note (not (GroupBorder.visible 1 3) && not (GroupBorder.visible 2 0) && GroupBorder.visible 2 3)
                 "An ordinary border needs two windows and a nonzero width"
            note (GroupBorder.color false accent (Some(CustomColor Color.Green)) None=Color.Green &&
                  GroupBorder.color false accent None None=accent &&
                  GroupBorder.color false accent (Some(CustomColor Color.Green)) (Some(PaletteColor 1))=Theme.tabColor false (PaletteColor 1))
                 "A border must prefer its own color, then the saved group color, then the accent"
            note (GroupBorder.alpha false true 100=255uy && GroupBorder.alpha false false 100=127uy &&
                  GroupBorder.alpha true false 100=0uy && GroupBorder.alpha true true 60=153uy)
                 "Focus must dim or hide inactive borders without changing the active opacity"
            note (GroupBorder.automaticRadius false false 0=0 && GroupBorder.automaticRadius true true 0=0 &&
                  GroupBorder.automaticRadius true false 1=0 && GroupBorder.automaticRadius true false 3=4 &&
                  GroupBorder.automaticRadius true false 0=8) "Automatic corners ignored the desktop or window preference"
            use band = GroupBorder.render size accent 3 8
            note (band.Size=size && band.GetPixel(1,50).ToArgb()=accent.ToArgb() &&
                  band.GetPixel(Dpi.scale 3+1,50).A=0uy && band.GetPixel(80,50).A=0uy)
                 "The ordinary border should have a clear center and no glow outside the group"
            note (GroupBorder.cornerRadius false 32=32) "Restoring a group must preserve the chosen radius"
            use square = GroupBorder.render size accent 24 (GroupBorder.cornerRadius true 32)
            use curved = GroupBorder.render size accent 24 64
            use tiny = GroupBorder.render (Size(11,7)) accent 24 64
            note (square.GetPixel(0,0).A=255uy && curved.GetPixel(0,0).A=0uy &&
                  curved.GetPixel(10,50).A=255uy && curved.GetPixel(80,50).A=0uy &&
                  tiny.GetPixel(5,3).A=0uy) "A thick border must preserve both the selected corners and a clear center"
            let widthOptions = choicesOf "group-border-width" active
            let widthKey = (Commands.byShortcut widthOptions.[7].shortcutKey.Value).Value
            widthKey.run active |> ignore
            note (onGroupOf active (fun g -> g.borderStyle.width=7)) "Border shortcut did not set the width"
            widthKey.run active |> ignore
            note (onGroupOf active (fun g -> g.borderOverrideStyle.IsNone)) "Border shortcut lost global inheritance"
            widthOptions.[7].preview.Value()
            pumpUntil "Preview overrides global width" (fun () -> onGroupOf active (fun g -> g.borderStyle.width=7))
            widthOptions.[7].undo.Value()
            pumpUntil "Cancel restores inheritance" (fun () -> onGroupOf active (fun g -> g.borderOverrideStyle.IsNone))
            let radiusOptions = choicesOf "group-border-radius" active
            let colorOptions = choicesOf "group-border-color" active
            note (not (api.getValue "showGroupBorders" :?> bool) && not (borderVisible())) "Group borders should default to off"
            runDone "group-border-visible" active
            pumpUntil "An individual group can show its border with global borders off" borderVisible
            note (not (api.getValue "showGroupBorders" :?> bool)) "Showing one border changed the global switch"
            runDone "group-border-visible" active
            pumpUntil "The group can switch its border back off" (fun () -> not (borderVisible()))
            api.setValue("showGroupBorders",box true)
            pumpUntil "The group received the global change" (fun () -> onGroupOf active (fun group -> group.groupBordersEnabled))
            note (not (borderVisible())) "The global switch replaced an explicit opt-out"
            (choicesOf "group-defaults" active).[6].run() |> ignore
            pumpUntil "An ordinary group has a click-through border without being pinned" borderVisible
            // A link can bring Chrome over the outline while its strip stays in front.
            // Recreate that order without changing focus, placement or the selected tab.
            let covered = onGroupOf active (fun group ->
                let os = OS()
                let strip = os.windowFromHwnd group.ts.hwnd
                let app = os.windowFromHwnd group.topWindow
                let outline = outlines() |> List.map(fun f -> os.windowFromHwnd f.Handle)
                                         |> List.find(fun w -> w.parent.hwnd=strip.hwnd)
                outline.setOwner(os.nullWindow)
                try outline.insertAfter(app)
                finally outline.setOwner(strip)
                strip.zorder<app.zorder && app.zorder<outline.zorder)
            check covered "Could not put the application between its strip and border"
            pumpUntil "Recovering the covered border without another tab switch" borderVisible
            api.setValue("borderIncludesTabs",box true)
            pumpUntil "The outline follows the displayed row" (fun () ->
                onGroupOf active (fun group ->
                    let body = group.bounds.value.Value.Rectangle
                    let tabs = group.ts.outlineAt body
                    let bar = GroupBorder.extension body tabs
                    let expected = if bar.IsEmpty then body else Rectangle.Union(body,bar)
                    // UpdateLayeredWindow can leave the WinForms bounds at their original location.
                    let actual = outlines() |> List.tryPick(fun frame ->
                        let window = OS().windowFromHwnd frame.Handle
                        if window.parent.hwnd=group.ts.hwnd then Some window.bounds.Rectangle else None)
                    not tabs.IsEmpty && actual=Some expected))
            runDone "group-border-tabs" active
            pumpUntil "A group can exclude tabs while the default includes them" (fun () ->
                onGroupOf active (fun group -> group.globalBorderStyle.includeTabs && not group.borderStyle.includeTabs))
            onGroupOf active (fun group -> group.run UseGlobalBorder)
            api.setValue("borderIncludesTabs",box false)
            pumpUntil "Disabling tab outlines restores window bounds" borderVisible
            let previous = onGroupOf active (fun group -> group.foreground)
            runDone "group-border-active-only" active
            pumpUntil "Only this group hides its inactive border" (fun () ->
                onGroupOf active (fun group -> not group.globalBorderStyle.activeOnly && group.borderStyle.activeOnly))
            onGroupOf active (fun group -> group.foreground <- IntPtr.Zero)
            pumpUntil "Local focus setting hides the inactive outline" (fun () -> not (borderVisible()))
            onGroupOf active (fun group -> group.foreground <- group.topWindow)
            pumpUntil "Activating the group restores the local outline" borderVisible
            runDone "group-border-active-only" active
            api.setValue("activeGroupBorderOnly",box true)
            pumpUntil "Local dimming survives a global focus change" (fun () ->
                onGroupOf active (fun group -> group.globalBorderStyle.activeOnly && not group.borderStyle.activeOnly))
            onGroupOf active (fun group -> group.foreground <- IntPtr.Zero)
            note (borderVisible()) "A global change replaced local dimming"
            onGroupOf active (fun group -> group.run UseGlobalBorder)
            pumpUntil "An inactive group hides its border" (fun () -> not (borderVisible()))
            onGroupOf active (fun group -> group.foreground <- group.topWindow)
            pumpUntil "The newly focused group regains its border" borderVisible
            api.setValue("activeGroupBorderOnly",box false)
            onGroupOf active (fun group -> group.foreground <- previous)
            let hideTabs = choicesOf "group-auto-hide" active
            hideTabs.[2].run() |> ignore
            pumpUntil "Auto-hidden tabs retain the group border" (fun () ->
                onGroupOf active (fun group -> group.bb.read("autoHideMode","")="Always") && borderVisible())
            hideTabs.[0].run() |> ignore
            widthOptions.[0].run() |> ignore
            pumpUntil "Hiding the border" (fun () -> not (borderVisible()))
            match (List.last colorOptions).run() with
            | Ask q ->
                note ((q.accept "#yz").IsSome && (q.accept "abcdef").IsNone) "Custom color must accept only RGB hex"
                pumpUntil "Custom border color" (fun () -> onGroupOf active (fun g -> g.borderStyle.color=Theme.parseTabColor "#ABCDEF"))
            | _ -> failwith "Missing custom border color input"
            (choicesOf "group-border-opacity" active).[65].run() |> ignore
            colorOptions.[1].run() |> ignore
            widthOptions.[19].run() |> ignore
            radiusOptions.[39].run() |> ignore
            pumpUntil "Changing this group's border width, corners and color" (fun () ->
                borderVisible() && onGroupOf active (fun group ->
                    group.borderStyle={visibility=None;width=19;radius=39;includeTabs=false;activeOnly=false;opacity=66;color=Some(PaletteColor Theme.tabColorOrder.Head)} &&
                    group.windows.items.list |> List.forall(fun h -> not (OS().windowFromHwnd h).isTopMost)))
            colorOptions.[0].run() |> ignore
            widthOptions.[3].run() |> ignore
            radiusOptions.[8].run() |> ignore
            onGroupOf active (fun group ->
                let valid = {visibility=None;width=11;radius=29;includeTabs=false;activeOnly=false;color=Some(PaletteColor 7);opacity=77}
                group.run(SetGroupBorder valid)
                group.run(SetGroupBorder {valid with color=Some(PaletteColor Theme.tabPaletteSize)})
                group.run(SetGroupBorderOpacity 101)
                note (group.borderStyle=valid) "Invalid border settings changed the previous style"
                group.run(SetGroupBorder GroupBorderStyle.Default))
            let pad = PinnedFrameDrawing.margin false false
            note (pad>=Dpi.scale 12) "Pinned shadow should extend beyond the native border"
            use rounded = PinnedFrameDrawing.render size accent false false
            let side x = rounded.GetPixel(x,rounded.Height/2)
            note ((side pad).ToArgb()=accent.ToArgb() && (side (pad+max 1 (Dpi.scale 1))).A=0uy && (side (pad-1)).A>(side (pad-3)).A &&
                  (side (pad-3)).A>0uy && (side (rounded.Width/2)).A=0uy &&
                  rounded.GetPixel(pad,pad).A<(side pad).A) "Pinned outline lost its accent, rounded corners, clear center or fading shadow"
            use maximized = PinnedFrameDrawing.render size accent true false
            note (maximized.Size=size && maximized.GetPixel(0,size.Height/2).A>0uy) "Maximized outline did not follow the square frame"
            for expected in [true;false] do
                turn topId top
                pumpUntil "The palette reflecting group topmost" (fun () -> (palettePage.aside "" top).switch=Some expected)
                note (onGroupOf active (fun group -> group.windows.items.list |> List.forall(fun hwnd ->
                    (OS().windowFromHwnd hwnd).isTopMost=expected && GroupTopmost.marked hwnd=expected)))
                     "Group topmost did not update every native member"
                let framed = onGroupOf active (fun group ->
                    Application.OpenForms |> Seq.cast<Form> |> Seq.choose(function :? GroupFrame as f -> Some f | _ -> None)
                    |> Seq.exists(fun f ->
                        let outline = OS().windowFromHwnd f.Handle
                        f.Visible && outline.isTopMost && outline.zorder<(OS().windowFromHwnd group.topWindow).zorder &&
                        (group.bounds.value |> Option.exists(fun bounds -> f.Bounds=Rectangle.Inflate(bounds.Rectangle,PinnedFrameDrawing.margin group.isMaximized.value SystemInformation.HighContrast,PinnedFrameDrawing.margin group.isMaximized.value SystemInformation.HighContrast))) &&
                        (WinUserApi.GetWindowLong(f.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x20L)<>0L))
                note (framed=expected) (sprintf "Pinned group outline should show only its click-through edges (pinned=%b)" expected)
                if expected && framed then
                    onGroupOf active (fun group ->
                        let frame = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? GroupFrame as f when f.Visible && (OS().windowFromHwnd f.Handle).parent.hwnd=group.ts.hwnd -> Some f | _ -> None)
                        let outline = OS().windowFromHwnd frame.Handle
                        group.onEnterMoveSize()
                        outline.makeNotTopMost()
                        group.onExitMoveSize()
                        note (outline.isTopMost && outline.zorder<(OS().windowFromHwnd group.topWindow).zorder)
                             "The stationary pinned outline stayed below its window after a move")
            pumpUntil "Unpinning restores the ordinary border" borderVisible
            api.setValue("showGroupBorders",box false)
            pumpUntil "Disabling group borders removes existing outlines" (fun () -> not (borderVisible()))
            moveFront originalPosition.Point
            turn keepId keep
            checkModes true false
            turn hideId hide
            checkModes true true
            turn keepId keep
            checkModes false true
            turn keepId keep
            checkModes true true
            turn hideId hide
            checkModes true false
            turn keepId keep
            checkModes false false
            for id,expected in ["group-tab-position",tr Strings.TabMenu.top
                                "group-tab-alignment",tr Strings.Common.left
                                "group-auto-hide",tr Strings.Common.never] do
                let command = (Commands.find id).Value
                note (command.current active=expected) (sprintf "%s shows %s, not %s" id (command.current active) expected)
                let ticked = choicesOf id active |> List.filter(fun option -> option.detail="✓") |> List.map(fun option -> option.label)
                note (ticked=[expected]) (sprintf "%s ticks %A, not %s" id ticked expected)
                let entry = palettePage.entries |> List.find(fun entry -> entry.title=tr command.text.caption)
                let aside = palettePage.aside "" entry
                note (aside.detail=expected && aside.dropdown) (sprintf "%s's row shows %A beside it" id aside)
            // A switch turned in the palette shows its new value as the row is drawn again, at
            // once, not the value read before; then the group's own read agrees with it.
            let icons = (Commands.find "group-icons-only").Value
            let before = icons.state active
            icons.run active |> ignore
            note (icons.state active=(before |> Option.map not)) (sprintf "Show icons only for this group shows %A at once after turning from %A" (icons.state active) before)
            let mutable reread = false
            info.readShownChoices(fun () -> reread <- true)
            pumpUntil "The group's choices read again" (fun () -> reread)
            note (icons.state active=Some(onGroupOf active (fun group -> group.isIconOnly))) "Show icons only for this group disagrees with the group"
            icons.run active |> ignore
            note ((Commands.find "group-tab-position").Value.current IntPtr.Zero="") "A group's value is shown with no group in front")
        attempt "tabs-for-app" (fun () ->
            let before = Services.filter.getIsTabbingEnabledForProcess path
            runDone "tabs-for-app" active
            note (Services.filter.getIsTabbingEnabledForProcess path<>before) "Use tabs for this app did not change the app's tabs"
            runDone "tabs-for-app" active)
        attempt "auto-group-app" (fun () ->
            runDone "auto-group-app" active
            note ((Services.program.autoGroupingForApp path).selected) "Auto-group this app did not turn auto-grouping on"
            let toggle = (Commands.find "auto-group-app").Value
            groupingEditable <- false
            note (toggle.state active=Some true && not (toggle.enabled active)) "A covered preference must remain checked and unavailable"
            groupingEditable <- true
            runDone "auto-group-app" active
            note (not ((Services.program.autoGroupingForApp path).selected)) "Auto-group this app run again did not turn it off")
        attempt "number-shortcut-for-app" (fun () ->
            let before = NumberShortcutRules.enabled path
            runDone "number-shortcut-for-app" active
            note (NumberShortcutRules.enabled path<>before) "Switch tabs by number in this app did not change it"
            runDone "number-shortcut-for-app" active)
        attempt "tab-shortcuts-for-app" (fun () ->
            let before = ShortcutRules.enabled path
            runDone "tab-shortcuts-for-app" active
            note (ShortcutRules.enabled path<>before) "Use tab shortcuts in this app did not change it"
            runDone "tab-shortcuts-for-app" active
            note (ShortcutRules.enabled path=before) "Use tab shortcuts in this app run again did not turn it back")
        attempt "mouse-gestures-for-app" (fun () ->
            let before = MouseGestureRules.enabled path
            runDone "mouse-gestures-for-app" active
            note (MouseGestureRules.enabled path<>before) "Use gestures in this app did not change it"
            runDone "mouse-gestures-for-app" active
            note (MouseGestureRules.enabled path=before) "Use gestures in this app run again did not turn it back")
        attempt "full-width-background-menu" (fun () ->
            onGroupOf active (fun _ ->
                let decorator = Services.get<TabStripDecorator>()
                let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
                let items = typeof<TabStripDecorator>.GetMethod("buildMenu",flags).Invoke(decorator,[|box active;box true|]) :?> List2<ContextMenuItem>
                let labels = items.list |> List.choose(function CmiRegular item -> Some(item.text.Split('\t').[0]) | _ -> None)
                check (List.contains (tr Strings.TabMenu.groupTopmost) labels &&
                       not (List.contains (tr Strings.TabMenu.renameTab) labels) &&
                       not (List.contains (tr Strings.Settings.closeTab.caption) labels) &&
                       not (items.list |> List.exists(function CmiSection _ -> true | _ -> false)))
                      "The strip background should offer group actions without tab or app commands"))
        let taskbarIconMenu hwnd = onGroupOf hwnd (fun _ ->
            let decorator = Services.get<TabStripDecorator>()
            let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
            let items = typeof<TabStripDecorator>.GetMethod("contextMenu",flags).Invoke(decorator,[|box hwnd|]) :?> List2<ContextMenuItem>
            let label = tr Strings.TabMenu.taskbarIcon
            items.list |> List.tryPick(function
                | CmiDeferred(text,_) when text=label -> Some true
                | CmiRegular item when item.text=label -> Some(not (List.contains MenuFlags.MF_GRAYED item.flags.list))
                | _ -> None))
        // The replacement group lists incoming windows before its tab strip has attached them.
        let combined hwnd = groupOf hwnd |> Option.exists(fun info -> info.isSuperBarEnabled && not info.hasPendingAdds)
        attempt "combine-group-taskbar-icons" (fun () ->
            let combine = (Commands.find "combine-group-taskbar-icons").Value
            let before = combine.state active
            note (taskbarIconMenu active=None) "Taskbar icon should be hidden when combining is off"
            runDone "combine-group-taskbar-icons" active
            // Shown turned at once, as the palette draws the row again, not after the rebuild.
            note (combine.state active=(before |> Option.map not)) (sprintf "Combine taskbar icons for this group shows %A at once after turning from %A" (combine.state active) before)
            pumpUntil "Combining the group's taskbar icons" (fun () -> combined active)
            note (taskbarIconMenu active=Some true) "A combined group should offer the taskbar icon picker"
            note ((Commands.find "change-group-icon").Value.enabled active && (Commands.find "restore-group-icon").Value.enabled active)
                 "The group's taskbar icon commands stay dimmed once its icons are combined"
            let taskbarIcons = choicesOf "change-group-icon" active
            note (taskbarIcons |> List.exists(fun item -> item.label=tr Strings.TabMenu.websiteIcons)) "Missing website icon picker"
            note (taskbarIcons |> List.exists(fun item -> item.label=tr Strings.TabMenu.chooseEmoji)) "Missing direct emoji picker"
            note (taskbarIcons |> List.exists(fun item -> item.label=tr Strings.TabMenu.restoreTaskbarIcon && item.detail="")) "Taskbar picker omitted its restore action"
            match taskbarIcons.Head.run() with
            | Choose icons -> icons.Head.run() |> ignore
            | _ -> failwith "Taskbar system icons were not selectable"
            note (called (sprintf "setGroupIcon %A" (Some "builtin:application"))) "Taskbar picker did not apply the chosen icon"
            runDone "restore-group-icon" active
            note (called "setGroupIcon None") "Restore taskbar icon did not restore it"
            runDone "combine-group-taskbar-icons" active
            pumpUntil "Separating the group's taskbar icons" (fun () -> groupOf active |> Option.exists(fun info -> not info.isSuperBarEnabled)))
        commandsRun.Add "change-group-icon" |> ignore
        attempt "a group just made" (fun () ->
            let fresh = Services.desktop.createGroup false
            // Its tab strip comes a moment later, on its own thread: a command reaching it meanwhile,
            // as Combine taskbar icons run twice does, finds no handle yet rather than an error.
            fresh.hwnd |> ignore
            fresh.destroy())
        // The split view's commands, on a group of their own.
        let splitOne,splitTwo = hwndOf "Split one",hwndOf "Split two"
        let layout() = onGroupOf splitOne (fun group -> group.layout)
        let isSplit() = match layout() with Split _ -> true | _ -> false
        for id,expected in ["split-pick-right",1;"split-pick-below",2;"split-pick-left",3;"split-pick-above",4] do
            attempt id (fun () ->
                runDone id splitOne
                pumpUntil (id+"'s window list") (fun () -> picks.Count>=expected))
        attempt "split view" (fun () ->
            // A group keeps the frame of its window only once that is on screen.
            let frame = Rect(Pt(60,60),Sz(900,600))
            helper.asyncInvoke(fun () -> for hwnd in [splitOne;splitTwo] do OS().windowFromHwnd(hwnd).move(frame))
            pumpUntil "The split group's windows on screen" (fun () -> [splitOne;splitTwo] |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).bounds=frame))
            // Split with the next tab: the tab in front on the left, the other on its right,
            // with no list to choose from; End split view takes them back to tabs.
            let shown = onGroupOf splitOne (fun group -> group.topWindow)
            let other = if shown=splitOne then splitTwo else splitOne
            let before = picks.Count
            runDone "split-next" splitOne
            pumpUntil "Split with the next tab" isSplit
            api.setValue("showGroupBorders",box true)
            pumpUntil "One border surrounds both split panes" (fun () ->
                onGroupOf splitOne (fun group ->
                    Application.OpenForms |> Seq.cast<Form>
                    |> Seq.choose(function
                        | :? GroupFrame as f when f.Visible && (OS().windowFromHwnd f.Handle).parent.hwnd=group.ts.hwnd -> Some f.Bounds
                        | _ -> None)
                    |> Seq.toList = [group.layoutFrame.Rectangle]))
            api.setValue("showGroupBorders",box false)
            for id in needsSplit do
                note ((Commands.find id).Value.enabled splitOne) (id+" is dimmed during split view")
            for id in ["group-keep-window-sizes";"group-inactive-off-screen"] do
                note (not ((Commands.find id).Value.enabled splitOne)) (id+" was offered in split view")
            let pair = onGroupOf splitOne (fun group -> group.splitLayout |> Option.map(fun s -> s.tree.axis,s.tree.first,s.tree.second))
            note (pair=Some(SideBySide,Leaf(Occupied shown),Leaf(Occupied other)) && picks.Count=before)
                 (sprintf "Split with the next tab did not put the next tab on the right of the one in front: %A" pair)
            onGroupOf splitOne (fun group -> group.execute(EndSplit None))
            pumpUntil "Ending the split" (isSplit >> not)
            // With the other tab in front, the pair comes the other way round: each time the tab
            // in front on the left, whether its partner is after it in the strip or before it.
            onGroupOf splitOne (fun group -> group.tabActivate(Tab other,false))
            pumpUntil "The other tab in front" (fun () -> onGroupOf splitOne (fun group -> group.topWindow)=other)
            runDone "split-next" splitOne
            pumpUntil "Split with the next tab again" isSplit
            let again = onGroupOf splitOne (fun group -> group.splitLayout |> Option.map(fun s -> s.tree.first,s.tree.second))
            note (again=Some(Leaf(Occupied other),Leaf(Occupied shown))) (sprintf "Split with the next tab did not keep the tab in front on the left: %A" again)
            onGroupOf splitOne (fun group -> group.execute(EndSplit None))
            pumpUntil "Ending the split again" (isSplit >> not)
            onGroupOf splitOne (fun group -> group.execute(SplitWith(splitTwo,SideBySide),current=splitOne))
            pumpUntil "Splitting" isSplit
            for id in ["split-focus-left";"split-focus-right";"split-focus-up";"split-focus-down";"split-focus-other";"split-swap";"split-equalize";"split-turn"] do
                attempt id (fun () ->
                    runDone id splitOne
                    settle splitOne
                    note (isSplit()) (sprintf "%s ended the split" id))
            runDone "split-close-pane" splitOne
            pumpUntil "Closing a pane" (fun () -> not (isSplit()))
            onGroupOf splitOne (fun group -> group.execute(SplitWith(splitTwo,SideBySide),current=splitOne))
            pumpUntil "Splitting again" isSplit
            runDone "split-end" splitOne
            pumpUntil "Ending the split" (fun () -> not (isSplit()))
            for id in needsSplit do
                note (not ((Commands.find id).Value.enabled splitOne)) (id+" remains enabled after ending split view"))
        attempt "save-group-template" (fun () -> runDone "save-group-template" active; note (called "saveGroupTemplate") "Group template did not capture the current group")
        note (not ((Commands.find "new-group-from-template").Value.enabled active) &&
              not ((Commands.find "manage-group-templates").Value.enabled active))
             "Template commands were enabled with no templates saved"
        let cmdItem = WindowLaunch.item (Path.Combine(Environment.SystemDirectory,"cmd.exe"))
        let template = {id="palette-template";name="Template fixture";items=[cmdItem;cmdItem]}
        GroupTemplates.update template
        note ((Commands.find "new-group-from-template").Value.enabled active &&
              (Commands.find "manage-group-templates").Value.enabled active)
             "Template commands stayed dimmed after saving a template"
        attempt "new-group-from-template" (fun () ->
            match (Commands.find "new-group-from-template").Value.run active with
            | Choose [option] ->
                note (option.detail="cmd ×2") "Template choice did not summarize repeated apps"
                let picker = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
                picker.Show()
                picker.ShowChoices(tr Strings.GroupTemplates.openGroup,[option])
                pump 100
                note (picker.RowIcons=[1]) "Template choice did not show one icon per app"
                picker.Query <- "cmd.exe"
                note (picker.Results.Length=1) "Template target path was no longer searchable"
                picker.Back()
                picker.Close()
                option.run() |> ignore
                note (called "openGroupTemplate palette-template") "Template choice did not open its recipe"
            | _ -> failwith "Templates were not listed"
            commandsRun.Add "new-group-from-template" |> ignore)
        attempt "manage-group-templates" (fun () ->
            match (Commands.find "manage-group-templates").Value.run active with
            | Choose [option] ->
                note (option.detail="cmd ×2") "Manage templates used a different summary"
                match option.run() with
                | Choose actions ->
                    actions.[0].run() |> ignore
                    note (called "editGroupTemplate palette-template") "Template could not be edited from the palette"
                    actions.[2].run() |> ignore
                    note (GroupTemplates.list().IsEmpty) "Template deletion kept the recipe"
                    note (not ((Commands.find "new-group-from-template").Value.enabled active) &&
                          not ((Commands.find "manage-group-templates").Value.enabled active))
                         "Template commands remained enabled after deleting the last template"
                | _ -> failwith "Template management did not offer actions"
            | _ -> failwith "Template management did not list templates"
            commandsRun.Add "manage-group-templates" |> ignore)
        // Workspaces and the settings window, which the program and the settings window do.
        attempt "save-workspace" (fun () -> runDone "save-workspace" active; note (called "saveWorkspace") "Save workspace did not save")
        attempt "restore-workspace" (fun () -> runDone "restore-workspace" active; note (called "restoreWorkspace") "Restore workspace did not restore")
        attempt "restore-workspace-named" (fun () ->
            note (not ((Commands.find "restore-workspace-named").Value.enabled active)) "Restore workspace… is offered with no workspace saved"
            commandsRun.Add "restore-workspace-named" |> ignore)
        attempt "delete-workspace" (fun () ->
            note (not ((Commands.find "delete-workspace").Value.enabled active)) "Delete workspace… is offered with no workspace saved"
            commandsRun.Add "delete-workspace" |> ignore)
        // The buttons beside the Appearance page's preset list: swapped twice is as before, and a
        // reset leaves the preset's own colours.
        attempt "swap-tab-colors" (fun () ->
            let before = api.appearance
            let dark = ThemeService.currentIsDark()
            let palette() = PaletteEditing.activePalette dark api.appearance
            let front,back = (palette()).tabActiveBgColor,(palette()).tabNormalBgColor
            runDone "swap-tab-colors" active
            note ((palette()).tabActiveBgColor=back && (palette()).tabNormalBgColor=front) "Swap active and inactive tab colors did not swap them"
            runDone "reset-tab-colors" active
            note (not (PaletteEditing.canReset dark api.appearance)) "Reset tab colors left the preset's colors changed"
            api.updateAppearance(fun _ -> before))
        attempt "open-settings" (fun () -> runDone "open-settings" active; note (called "settings") "Open settings did not open them")
        for command in Commands.all |> List.filter(fun command -> command.id.StartsWith "open-settings-") do
            attempt command.id (fun () ->
                let before = calls.Count
                runDone command.id active
                note (calls.Count>before) (sprintf "%s did not open its page" command.id))
        for command in Commands.all |> List.filter(fun command -> command.id.StartsWith "toggle-") do
            attempt command.id (fun () ->
                match (SettingsCatalog.find (command.id.Substring 7)).binding with
                | Toggle(key,_,_) ->
                    let before = api.getValue key :?> bool
                    runDone command.id active
                    note ((api.getValue key :?> bool)<>before) (sprintf "%s did not turn %s" command.id key)
                    runDone command.id active
                    note ((api.getValue key :?> bool)=before) (sprintf "%s run again did not turn %s back" command.id key)
                | _ -> issues.Add(sprintf "%s has no setting to turn" command.id))
        attempt "add button visibility" (fun () ->
            let page = CommandPalette.actionsPage active
            let row = page.entries |> List.find(fun entry -> entry.title=tr Strings.Settings.tabAddButton.caption)
            match page.choose row with
            | Choose choices ->
                let labels = [Strings.Common.never;Strings.Settings.addButtonHover;Strings.Common.always] |> List.map tr
                note ((choices |> List.map(fun choice -> choice.label))=labels) "Add button visibility choices were out of order"
                let previous = api.getValue "tabAddButton"
                for mode,choice in List.zip ["Never";"Hover";"Always"] choices do
                    note (TabSearch.matches choice.label row) "The palette did not find an add button visibility choice"
                    choice.run() |> ignore
                    pumpUntil "Add button mode reaching the open group" (fun () -> onGroupOf active (fun g -> g.ts.addButtonMode)=mode)
                api.setValue("tabAddButton",previous)
            | _ -> issues.Add "The add button visibility row did not offer its choices")
        attempt "theme choices" (fun () ->
            let saved = api.appearance
            let indicator = api.getValue "activeTabIndicator"
            let optionsFor (caption:LocalizedText) =
                let page = CommandPalette.actionsPage active
                let row = page.entries |> List.find(fun entry -> entry.title=tr caption)
                match page.choose row with
                | Choose choices -> row,choices
                | _ -> failwith ("No choices for "+tr caption)
            let presets() = optionsFor Strings.Settings.tabColorPreset.caption
            let choice id (choices:CommandChoice list) =
                let key = ChoiceShortcut.key SettingRows.presetId id
                note ((Commands.byShortcut key).IsSome) ("Missing theme shortcut for "+id)
                choices |> List.find(fun item -> item.shortcutKey=Some key)
            try
                api.updateAppearance(fun s -> {s with mode=DarkTheme; presetEdits=Map.empty})
                for id,name in ["catppuccin",tr Strings.Appearance.catppuccin; "nord",tr Strings.Appearance.nord
                                "sunset-gradient",tr Strings.Appearance.sunsetGradient
                                "Accent",tr Strings.Themes.windowsAllTabs; "adaptive-accent",tr Strings.Themes.windowsActiveTab
                                "lagoon-gradient",tr Strings.Appearance.lagoonGradient
                                "frosted-glass",tr Strings.Themes.glass
                                "carbon-fiber",tr Strings.Themes.carbon; "holographic-foil",tr Strings.Themes.foil
                                "blueprint",tr Strings.Themes.blueprint; "filmstrip",tr Strings.Themes.film
                                "sketch",tr Strings.Themes.sketch
                                "pixel",tr Strings.Themes.pixel
                                "sticky-notes",tr Strings.Themes.sticky
                                "crystal",tr Strings.Themes.crystal
                                "retro-lcd",tr Strings.Themes.lcd
                                "stitch",tr Strings.Themes.stitch
                                "ink-wash",tr Strings.Themes.ink
                                "windows-95",tr Strings.Themes.win95
                                "comic",tr Strings.Themes.comic
                                "cassette",tr Strings.Themes.cassette
                                "neon",tr Strings.Themes.neon
                                "magic-cards",tr Strings.Appearance.switcherMagic
                                "celadon-gradient",tr Strings.Themes.celadon; "black-gold",tr Strings.Themes.gold] do
                    let before = api.appearance
                    let row,choices = presets()
                    let option = choice id choices
                    let theme = (ThemeRegistry.tryFind id).Value
                    let label = if ThemeRegistry.paired theme then PaletteEditing.variantLabel true name else name
                    note (option.label=label) (sprintf "Wrong label for %s (expected %s, got %s)" id label option.label)
                    for query in Localization.all theme.name |> List.distinct do
                        note (TabSearch.matches query row) ("Search did not find "+query)
                    if id="Accent" then
                        note (TabSearch.matches "Windows accent" row && TabSearch.matches "Adaptive accent" row)
                             "The palette lost the previous Windows theme names"
                    if id="frosted-glass" then
                        note (TabSearch.matches "Frosted Glass" row && TabSearch.matches "毛玻璃" row)
                             "The palette did not find the glass theme across languages"
                    option.preview.Value()
                    note (api.appearance.darkPreset=id) ("Preview ignored "+name)
                    option.undo.Value()
                    note (api.appearance=before) ("Preview undo lost preferences for "+name)
                    option.run() |> ignore
                    note (api.appearance.darkPreset=id && api.appearance.lightPalette=before.lightPalette) ("Could not apply "+name)
                api.updateAppearance(fun s -> {s with mode=LightTheme})
                let lightRow,lightChoices = presets()
                let lightBefore = api.appearance
                note (lightRow.title=tr Strings.Themes.title && TabSearch.matches (tr Strings.Settings.oldTabColorPreset) lightRow)
                     "The theme command lost the settings heading or its previous name"
                for dark in [false;true] do
                    api.updateAppearance(fun s -> PaletteEditing.chooseVariant dark dark "pixel" {s with mode=if dark then DarkTheme else LightTheme})
                    let initial = api.appearance
                    let picker = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
                    try
                        picker.Show()
                        picker.Query <- tr Strings.Themes.title
                        picker.Accept()
                        pump 50
                        let pixel = tr Strings.Themes.pixel
                        note (picker.Depth=1 && (picker.Selected |> Option.exists(fun row -> row.title=pixel && row.program.Contains("✓"))))
                             "The theme list did not open on the current variant"
                        note (picker.Results.Length=(ThemeRegistry.all()).Length+1 && picker.RowNameLefts |> List.forall(fun x -> x>Dpi.scale 34))
                             "The theme list duplicated variants or lost the wide samples"
                        Application.OpenForms |> Seq.cast<Form>
                        |> Seq.filter(fun form -> form.Visible && form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
                        |> Seq.tryLast |> Option.iter(fun form ->
                            use image = new Bitmap(form.Width,form.Height)
                            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                            let mode = if dark then "dark" else "light"
                            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "command-palette-themes-%s.png" mode)))
                        picker.Query <- tr Strings.Themes.win95
                        note ((picker.Results |> List.filter(fun row -> row.title.StartsWith picker.Query)).Length=1)
                             "A theme name beginning with Win was mistaken for a shortcut"
                        picker.Query <- pixel
                        note ((picker.Results |> List.filter(fun row -> row.title.StartsWith pixel)).Length=1) "Filtering repeated a paired theme"
                        picker.Query <- tr (if dark then Strings.Appearance.light else Strings.Appearance.dark)
                        let alternate = PaletteEditing.variantLabel (not dark) pixel
                        note (picker.Results |> List.exists(fun row -> row.title=alternate)) "Explicit variant search lost the opposite theme"
                        picker.Query <- ""
                        picker.SelectNext()
                        note (api.appearance<>initial) "Moving through grouped themes did not preview a new theme"
                        picker.Back()
                        note (api.appearance=initial) "Cancelling the theme list kept the preview"
                    finally picker.Close()
                api.updateAppearance(fun _ -> lightBefore)
                for id in ["vivid-green";"vivid-orange";"vivid-sky";"vivid-red";"retro-terminal"
                           "nord";"dracula";"gruvbox";"tokyo-night";"one-dark";"high-contrast-mono"] do
                    let name = tr (ThemeRegistry.tryFind id).Value.name
                    note ((choice id lightChoices).label=PaletteEditing.variantLabel false name &&
                          (choice (ThemeRegistry.alternateKey id) lightChoices).label=PaletteEditing.variantLabel true name)
                         ("Missing matching or alternate variant for "+id)
                let nord = choice "nord" lightChoices
                note (TabSearch.matches "Nord" lightRow && nord.label=PaletteEditing.variantLabel false (tr Strings.Appearance.nord)) "The light interface hid light Nord"
                nord.preview.Value()
                note (api.appearance.lightPreset="nord" && not api.appearance.lightPresetDark && api.appearance.mode=LightTheme &&
                      api.appearance.darkPreset=lightBefore.darkPreset) "Previewing Nord changed the interface or the other profile"
                let other = choice (ThemeRegistry.alternateKey "github") lightChoices
                note (other.label=PaletteEditing.variantLabel true (tr Strings.Appearance.github)) "The other version was not labelled"
                other.preview.Value()
                note (api.appearance.lightPreset="github" && api.appearance.lightPresetDark) "The chosen preview used the wrong variant"
                other.undo.Value()
                note (api.appearance=lightBefore) "Cancelling a cross-mode preview kept the other variant"
                other.run() |> ignore
                let _,updated = presets()
                note ((choice (ThemeRegistry.alternateKey "github") updated).detail="✓" && (choice "github" updated).detail="" &&
                      api.appearance.mode=LightTheme) "The palette ticked the wrong variant after applying a dark sample"
                let oldKey = ChoiceShortcut.key SettingRows.presetId "underline"
                note (lightChoices |> List.forall(fun item -> item.shortcutKey<>Some oldKey)) "Underline is still listed as a colour theme"
                let legacy = (Commands.byShortcut oldKey).Value
                legacy.run active |> ignore
                note (api.appearance.lightPreset="underline" && (snd (ThemePresets.profile false api.appearance)).indicator=Some "Edge")
                     "The old Underline shortcut lost its indicator"
                legacy.run active |> ignore
                note (api.appearance.lightPreset="github" && api.appearance.lightPresetDark) "The old shortcut did not restore the previous variant"
                let oldOutline = ChoiceShortcut.key SettingRows.presetId "minimal-outline"
                note (lightChoices |> List.forall(fun item -> item.shortcutKey<>Some oldOutline))
                     "Minimal Outline is still listed as a colour theme"
                let legacyOutline = (Commands.byShortcut oldOutline).Value
                legacyOutline.run active |> ignore
                note (api.appearance.lightPreset="minimal-outline" &&
                      (snd (ThemePresets.profile false api.appearance)).stroke.Value.activeWidth=2)
                     "The saved Minimal Outline shortcut no longer selects its original theme"
                legacyOutline.run active |> ignore
                note (api.appearance.lightPreset="github" && api.appearance.lightPresetDark)
                     "Minimal Outline did not restore the previous variant"
                api.updateAppearance(fun s ->
                    {s with mode=SystemTheme; lightPreset="";darkPreset="";lightPalette=Theme.lightPalette;darkPalette=Theme.darkPalette})
                let before = api.appearance
                let _,choices = presets()
                (choice "catppuccin" choices).preview.Value()
                let github = choice "github" choices
                github.preview.Value()
                note (api.appearance.lightPreset="github" && api.appearance.darkPreset="github") "Preview inherited a previous preview's paired theme"
                github.undo.Value()
                note (api.appearance=before) "Cancelling a paired preview kept one of its profiles"
                let layout = {before.geometry with height=34}
                api.updateAppearance(fun s -> {s with geometry=layout})
                github.preview.Value()
                github.undo.Value()
                note (api.appearance.geometry=layout) "A stale preview reset a newer layout"
                api.setValue("activeTabIndicator",box "Off")
                let row,options = optionsFor Strings.Settings.activeTabIndicator.caption
                note (options |> List.forall(fun o -> o.shortcutKey<>Some(ChoiceShortcut.key "active-tab-indicator" "Theme")))
                     "The default indicator should not offer Follow theme"
                note (TabSearch.matches "Underline" row && TabSearch.matches "下划线" row &&
                      SettingsCatalog.matches "下划线" (SettingsCatalog.find "active-tab-indicator"))
                     "Underline should lead to the indicator setting in both search boxes"
                note (TabSearch.matches "极简描边" row && TabSearch.matches "Outline" row &&
                      SettingsCatalog.matches "描边" (SettingsCatalog.find "active-tab-indicator"))
                     "Outline searches did not lead to the shared indicator setting"
                let outline = options |> List.find(fun option -> option.shortcutKey=Some(ChoiceShortcut.key "active-tab-indicator" "Outline"))
                let prefs = api.appearance
                outline.run() |> ignore
                note (api.getValue "activeTabIndicator"=box "Outline" && api.appearance=prefs)
                     "The active outline changed the chosen palette or failed to apply"
                pumpUntil "Global outline reaching the open group" (fun () ->
                    onGroupOf active (fun group -> group.ts.activeIndicator)="Outline")
                let off = options |> List.find(fun option -> option.shortcutKey=Some(ChoiceShortcut.key "active-tab-indicator" "Off"))
                off.run() |> ignore
                note (api.getValue "activeTabIndicator"=box "Off") "Off did not change the default indicator"
                pumpUntil "Turning off the default outline" (fun () ->
                    onGroupOf active (fun group -> group.ts.activeIndicator)="Off")
            finally
                api.updateAppearance(fun _ -> saved)
                api.setValue("activeTabIndicator",indicator))
        // Bold tab text reaches each group's strip as it is turned, and back.
        attempt "tab text bold" (fun () ->
            let weight = api.getValue "tabTextWeight"
            api.setValue("tabTextWeight",box "All")
            pumpUntil "Bold tab text reaching the group" (fun () -> onGroupOf active (fun group -> group.ts.textWeight)="All")
            api.setValue("tabTextWeight",weight)
            pumpUntil "Bold tab text leaving the group" (fun () -> onGroupOf active (fun group -> group.ts.textWeight)=unbox weight)
            // And the tabs' opacity, kept within its range.
            api.setValue("tabOpacity",box 10)
            pumpUntil "Tab opacity reaching the group" (fun () -> onGroupOf active (fun group -> group.ts.opacity)=fst SettingsCatalog.opacityRange)
            api.setValue("tabOpacity",box SettingsCatalog.opacityDefault)
            pumpUntil "Full tab opacity reaching the group" (fun () -> onGroupOf active (fun group -> group.ts.opacity)=SettingsCatalog.opacityDefault))
        attempt "refresh-windows" (fun () -> runDone "refresh-windows" active; note (called "refresh") "Rescan windows did not refresh")
        attempt "exit" (fun () -> runDone "exit" active; note (called "shutdown") "Exit WindowTabs did not exit")
        // A pinned tab goes first and stays among the pinned ones; closing tabs together leaves it.
        let three = hwndOf "Close three"
        let isPinned () = onGroupOf three (fun group -> group.ts.tabInfo(Tab three).isPinned)
        attempt "pin-tab" (fun () ->
            runDone "pin-tab" three
            pumpUntil "Pinning a tab" (fun () -> isPinned() && List.head (lorderOf three)=three)
            note (Commands.textFor (Commands.find "pin-tab").Value three=Strings.Commands.unpinTab) "A pinned tab's command still offered to pin it"
            // Kept on the window, as its tab layout is, for a WindowTabs started again to find.
            note (WinUserApi.GetProp(three,"WindowTabs.Pinned.v1")<>IntPtr.Zero) "A pin was not kept on its window, so a restart lost it"
            runDone "move-tab-right" three
            settle three
            note (List.head (lorderOf three)=three) "Move tab right took a pinned tab past the others"
            runDone "pin-tab" three
            pumpUntil "Unpinning a tab" (fun () -> not (isPinned()))
            runDone "pin-tab" three
            pumpUntil "Pinning a tab again" isPinned)
        // Closing, last, on groups of their own.
        attempt "close-tab" (fun () ->
            let four = hwndOf "Close four"
            runDone "close-tab" four
            pumpUntil "Closing a tab" (fun () -> not (WinUserApi.IsWindow four)))
        // The pinned tab is first, so after "Close one" come "Close two" and nothing else.
        attempt "close-tabs-after" (fun () ->
            runDone "close-tabs-after" (hwndOf "Close one")
            pumpUntil "Closing the tabs to the right" (fun () -> not (WinUserApi.IsWindow (hwndOf "Close two")))
            pump 200
            note (WinUserApi.IsWindow (hwndOf "Close one") && WinUserApi.IsWindow three) "Close tabs to the right closed the tab itself or the pinned tab before it")
        attempt "close-other-tabs" (fun () ->
            runDone "close-other-tabs" (hwndOf "Close one")
            pumpUntil "Closing the other tabs" (fun () -> not (WinUserApi.IsWindow (hwndOf "Close two")))
            pump 200
            note (WinUserApi.IsWindow (hwndOf "Close one")) "Close other tabs closed the tab in front"
            note (WinUserApi.IsWindow three) "Close other tabs closed a pinned tab")
        attempt "close-app-tabs" (fun () ->
            runDone "close-app-tabs" (hwndOf "Close one")
            pumpUntil "Closing the app's tabs" (fun () -> not (WinUserApi.IsWindow (hwndOf "Close one")))
            pump 200
            note (WinUserApi.IsWindow three) "Closing the app's tabs closed a pinned tab")
        attempt "single window taskbar icon" (fun () ->
            runDone "combine-group-taskbar-icons" three
            pumpUntil "Combining with only the pinned tab left" (fun () -> combined three)
            note ((Commands.find "combine-group-taskbar-icons").Value.state three=Some true) "Combining should stay checked for a lone window"
            note (taskbarIconMenu three=Some false) "A lone window should show Taskbar icon disabled"
            for id in ["change-group-icon";"restore-group-icon"] do
                note (not ((Commands.find id).Value.enabled three)) (id+" should be disabled for a lone window"))
        attempt "close-all-tabs" (fun () ->
            runDone "close-all-tabs" (hwndOf "All one")
            pumpUntil "Closing all tabs" (fun () -> not (WinUserApi.IsWindow (hwndOf "All one")) && not (WinUserApi.IsWindow (hwndOf "All two"))))
        attempt "add-existing-window" (fun () ->
            note (Strings.Commands.addExisting.description.en.Contains "windows")
                 "The command description must allow for selecting several windows"
            let picked = hwndOf "Delta"
            let sibling = hwndOf "Echo"
            candidates <- [picked,"Delta","app"; sibling,"Echo","app"]
            runDone "add-existing-window" active
            pumpUntil "Adding the picked window" (fun () ->
                onGroupOf active (fun g -> g.windows.contains picked) && onGroup groupB (fun g -> not (g.windows.contains picked)))
            note (onGroup groupB (fun g -> g.windows.contains sibling)) "Picking one window moved another tab from its group")
        attempt "close-windows" (fun () ->
            runDone "close-windows" active
            note (closeRequests |> Seq.exists(fun (owner,windows) -> owner=active && windows=candidates)) "Close command did not open the picker with all candidates"
            note ((Commands.find "close-windows").Value.scope=Everywhere) "Close picker must be available without a tab")
        attempt "new-group" (fun () ->
            let picked = hwndOf "Delta"
            candidates <- [picked,"Delta","app"]
            runDone "new-group" active
            pumpUntil "Creating a new group" (fun () ->
                onGroupOf picked (fun g -> g.windows.contains picked && not (g.windows.contains active)))
            note ((Commands.find "new-group").Value.enabled IntPtr.Zero) "New group requires an existing group")
        // Last, as it gathers every window of this app: all of them join the group in front.
        attempt "group-app" (fun () ->
            let delta = hwndOf "Delta"
            let grouped hwnd = groups() |> List.exists(fun info -> (info :> IGroup).windows.contains((=)hwnd))
            let others = windows |> List.map snd |> List.filter(fun hwnd -> hwnd<>delta && WinUserApi.IsWindow hwnd && grouped hwnd)
            note ((Commands.find "group-app").Value.enabled delta) "Group this app is dimmed with the app's windows in other groups"
            runDone "group-app" delta
            pumpUntil "Grouping the app's windows" (fun () -> let order = lorderOf delta in others |> List.forall(fun hwnd -> List.contains hwnd order))
            note (not ((Commands.find "group-app").Value.enabled delta)) "Group this app is offered with every window of the app in the group")
        // General window commands on a standalone scratch window: snap left/right, maximize/restore,
        // minimize, move to next monitor, and close.
        attempt "window commands" (fun () ->
            use scratch = new Form(Text="Scratch Window",StartPosition=FormStartPosition.Manual,Bounds=Rectangle(120,120,500,400),ShowInTaskbar=false)
            scratch.Show()
            pump 50
            let h = scratch.Handle
            let area = Screen.FromHandle(h).WorkingArea
            runDone "snap-window-left" h
            pump 50
            let leftRect = OS().windowFromHwnd(h).visibleBounds
            note (abs(leftRect.x-area.Left)<=4 && abs(leftRect.width-area.Width/2)<=4) (sprintf "snap-window-left placed window at %A (area %A)" leftRect area)
            runDone "snap-window-right" h
            pump 50
            let rightRect = OS().windowFromHwnd(h).visibleBounds
            note (abs(rightRect.x-(area.Left+area.Width/2))<=4 && abs(rightRect.width-(area.Width-area.Width/2))<=4) (sprintf "snap-window-right placed window at %A (area %A)" rightRect area)
            runDone "maximize-window" h
            pumpUntil "Maximizing scratch" (fun () -> OS().windowFromHwnd(h).isMaximized)
            runDone "maximize-window" h
            pumpUntil "Restoring scratch" (fun () -> not (OS().windowFromHwnd(h).isMaximized))
            // The queued move can restore a minimized window. Verify the move before testing Minimize.
            let beforeMove = Screen.FromHandle(h).DeviceName
            runDone "move-window-next-monitor" h
            if Screen.AllScreens.Length>1 then
                pumpUntil "Moving scratch to another monitor" (fun () -> Screen.FromHandle(h).DeviceName<>beforeMove)
            runDone "minimize-window" h
            pumpUntil "Minimizing scratch" (fun () -> OS().windowFromHwnd(h).isMinimized)
            runDone "close-window" h
            pumpUntil "Closing scratch" (fun () -> not (WinUserApi.IsWindow h))
            // Opens Windows Snipping Tool externally: verify it is listed and enabled everywhere.
            note ((Commands.find "open-system-screenshot").Value.enabled IntPtr.Zero) "Take screenshot should be enabled everywhere"
            commandsRun.Add "open-system-screenshot" |> ignore)
        attempt "snap a busy window" (fun () ->
            let scratch,h = helper.invoke(fun () ->
                let f = new HelperWindow("Busy scratch")
                f.Show()
                f,f.Handle)
            try
                for maximized in [false;true] do
                    helper.invoke(fun () -> scratch.WindowState <- if maximized then FormWindowState.Maximized else FormWindowState.Normal)
                    let area = Screen.FromHandle(h).WorkingArea
                    use started = new ManualResetEventSlim(false)
                    use resume = new ManualResetEventSlim(false)
                    helper.asyncInvoke(fun () ->
                        started.Set()
                        let timeout = Stopwatch.StartNew()
                        while not resume.IsSet && timeout.ElapsedMilliseconds<4000L do Thread.Sleep(5))
                    check (started.Wait(3000)) "The scratch window did not start its busy section"
                    let elapsed = Stopwatch.StartNew()
                    try runDone (if maximized then "snap-window-right" else "snap-window-left") h
                    finally resume.Set()
                    note (elapsed.ElapsedMilliseconds<2000L) "Snap waited for the target window to pump messages"
                    let left = if maximized then area.Left+area.Width/2 else area.Left
                    pumpUntil "Busy window applying its snap" (fun () ->
                        let rect = OS().windowFromHwnd(h).visibleBounds
                        abs(rect.x-left)<=4 && abs(rect.width-area.Width/2)<=4)
                    helper.invoke ignore
            finally helper.invoke(fun () -> scratch.Dispose()))
        // Each screen edge's scroll and each corner: set to a command, then to nothing again.
        attempt "screen edges and corners" (fun () ->
            for command in Commands.all |> List.filter(fun c -> c.id.StartsWith "edge-" || c.id.StartsWith "corner-" || c.id="global-middle-click") do
                match command.run IntPtr.Zero with
                | Choose(none::target::_) ->
                    (Commands.byShortcut target.shortcutKey.Value).Value.run IntPtr.Zero |> ignore
                    note (command.current IntPtr.Zero=target.label) (sprintf "%s did not take %s" command.id target.label)
                    for next in [GestureKeys([0x1153],"Clip");GestureRun("demo.exe","--clip",true,"Clip tool",None)] do
                        let previous = command.current IntPtr.Zero
                        editTrigger <- fun title initial apply ->
                            check (title=tr command.text.caption && (initial |> Option.map Commands.gestureActionText)=Some previous) "The trigger editor lost its title or current action"
                            apply (Some next)
                        let edit = choicesOf command.id IntPtr.Zero |> List.find(fun option -> option.label=tr Strings.Common.edit)
                        edit.run() |> ignore
                        note (command.current IntPtr.Zero=Commands.gestureActionText next) "The palette editor did not save the trigger"
                    none.run() |> ignore
                    note (command.current IntPtr.Zero=tr Strings.MouseGestures.noAction) (sprintf "%s kept its action after None" command.id)
                | _ -> note false (sprintf "%s listed nothing to choose" command.id)
                commandsRun.Add command.id |> ignore)
        for command in Commands.all do
            note (commandsRun.Contains command.id || command.id.StartsWith "open-settings-" || command.id.StartsWith "toggle-" || command.id.StartsWith "setting-")
                 (sprintf "%s was never run by this walk: add it" command.id)
        pump 200
        while not alerts.IsEmpty do
            match alerts.TryDequeue() with
            | true,alert -> issues.Add("A command raised: "+alert)
            | _ -> ()

        // 3. Every row of the Actions page: shown, found by its name in every language, chosen,
        // and given a key where it takes one.
        let page = CommandPalette.actionsPage active
        let titles = page.entries |> List.map(fun entry -> entry.title)
        for title,count in titles |> List.countBy id do
            note (count=1) (sprintf "The Actions page lists %s %d times" title count)
        // A command for the group in front is not named as the setting for every group is: the two
        // read alike in a search, a "…" apart, with nothing to tell which is which.
        let bare (text:string) = text.TrimEnd('…').Trim().ToLowerInvariant()
        let settingNames = SettingsCatalog.all |> List.filter(fun item -> match item.binding with Shortcut _ -> false | _ -> true) |> List.collect(fun item -> Localization.all item.text.caption) |> List.map bare |> set
        for command in Commands.all |> List.filter(fun command -> command.listed) do
            for caption in Localization.all command.text.caption do
                note (not (settingNames.Contains (bare caption)) || (Commands.find command.id).Value.category=SettingsCommands)
                     (sprintf "%s is named \"%s\" as a setting is" command.id caption)
        let turkish = Globalization.CultureInfo.GetCultureInfo("tr-TR")
        for command in Commands.forPalette active do
            note (List.contains (tr command.text.caption) titles) (sprintf "%s is not on the Actions page" command.id)
            let entry = page.entries |> List.find(fun entry -> entry.title=tr command.text.caption)
            let label = command.text.caption
            let unmarked = Text.RegularExpressions.Regex.Replace(label.ar,@"[\u0640\u064b-\u0652\u0670]","")
            for caption in label.tr.ToUpper(turkish) :: unmarked :: Localization.all label do
                note (TabSearch.matches caption entry) (sprintf "%s is not found by its name \"%s\"" command.id caption)
        // Moving the tabs is how many put it: "move tab" finds where they sit and line up too.
        for text in [Strings.Settings.tabPosition.caption;Strings.Settings.tabAlignment.caption;Strings.Commands.groupTabPosition.caption;Strings.Commands.groupTabAlignment.caption] do
            match page.entries |> List.tryFind(fun entry -> entry.title=tr text) with
            | Some entry -> note (TabSearch.matches "move tab" entry) (sprintf "\"move tab\" does not find %s" entry.title)
            | None -> issues.Add(sprintf "%s is not on the Actions page" (tr text))
        for item in SettingsCatalog.all do
            match item.binding with
            | Shortcut _ -> ()
            // Its modifier is one of Switch tabs by number's three values.
            | _ when item.id="number-shortcut" ->
                note (not (List.contains (tr item.text.caption) titles)) "The number keys' modifier has a row of its own beside their three values"
            | _ -> note (List.contains (tr item.text.caption) titles) (sprintf "The setting %s is not on the Actions page" item.id)
        // The app's own switches show whether they are on for the app in front.
        for id in ["tabs-for-app";"auto-group-app";"number-shortcut-for-app";"tab-shortcuts-for-app";"mouse-gestures-for-app";"combine-group-taskbar-icons";"group-icons-only"] do
            let command = (Commands.find id).Value
            let entry = page.entries |> List.find(fun entry -> entry.title=tr command.text.caption)
            note ((page.aside "" entry).switch=command.state active && (command.state active).IsSome) (sprintf "%s shows no switch" id)
            note (not (page.concealed entry)) (sprintf "%s hides the palette to be turned" id)
        // One that only lists choices keeps the palette up: hidden and shown again, it flickered.
        // One that acts on the window in front, such as renaming its tab, still stands clear.
        for command in Commands.all |> List.filter(fun command -> command.listed) do
            match page.entries |> List.tryFind(fun entry -> entry.title=tr command.text.caption) with
            | Some entry when command.chooses -> note (not (page.concealed entry)) (sprintf "%s hides the palette to list its choices" command.id)
            | Some entry when command.id="rename-tab" -> note (page.concealed entry) "Renaming a tab leaves the palette over it"
            | _ -> ()
        for entry in page.entries do
            attempt ("row "+entry.title) (fun () ->
                let aside = page.aside "" entry
                note (aside.switch.IsNone || aside.detail="") (sprintf "%s shows both a switch and a value" entry.title))
        // Settings: each kind as the settings pages change it.
        for entry in page.entries do
            match SettingsCatalog.all |> List.tryFind(fun item -> tr item.text.caption=entry.title) with
            // A shortcut's row is its command's, walked above.
            | Some { binding=Shortcut _ } -> ()
            // Off, or Ctrl or Alt with 1–9: one list for two settings, as the Shortcuts page has it.
            | Some item when item.id="switch-tabs-by-number" ->
                attempt "switch tabs by number" (fun () ->
                    let enabled() = api.getValue "enableCtrlNumberHotKey" :?> bool
                    let modifier() = api.getValue "numberHotKeyModifier" :?> string
                    let before = enabled(),modifier()
                    match page.choose entry with
                    | Choose options ->
                        note (options.Length=3 && (options |> List.filter(fun option -> option.detail="✓")).Length=1) "Switch tabs by number does not offer off, Ctrl and Alt, the one it has ticked"
                        options.[2].run() |> ignore
                        note (enabled() && modifier()="Alt") "Alt + 1–9 did not turn switching by number on with Alt"
                        options.[0].run() |> ignore
                        note (not (enabled())) "Off did not turn switching by number off"
                        options.[1].run() |> ignore
                        note (enabled() && modifier()="Ctrl") "Ctrl + 1–9 did not turn it on with Ctrl"
                    | outcome -> issues.Add(sprintf "Switch tabs by number answered %A" outcome)
                    api.setValue("numberHotKeyModifier",box (snd before))
                    api.setValue("enableCtrlNumberHotKey",box (fst before)))
            // The Support page's buttons, done from the palette: File Explorer, the file dialogs and
            // a confirmation are not opened here. Backing up offers both ways, without opening
            // the settings window.
            | Some item when item.id="settings-location" || item.id="settings-reset" ->
                note (page.concealed entry) (sprintf "%s runs with the palette still up" item.id)
                note ((page.aside "" entry).detail="") (sprintf "%s, run here, names a page it does not open" item.id)
            | Some item when item.id="settings-backup" ->
                attempt ("setting "+item.id) (fun () ->
                    match page.choose entry with
                    | Choose options ->
                        note (options |> List.map(fun option -> option.label)=[tr Strings.General.export;tr Strings.General.import])
                             (sprintf "%s does not offer to export and import: %A" item.id (options |> List.map(fun option -> option.label)))
                        note (not (called ("setting "+item.id))) (sprintf "%s opened the settings window" item.id)
                        note ((page.aside "" entry).detail="") (sprintf "%s, run here, names a page it does not open" item.id)
                    | outcome -> issues.Add(sprintf "%s answered %A" item.id outcome))
            // The tab colour presets, picked in place as the Appearance page's list picks them.
            | Some item when item.id="group-border-style" ->
                attempt item.id (fun () ->
                    page.choose entry |> ignore
                    let window = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? BorderEditorWindow as w -> Some w | _ -> None)
                    window.Close())
            | Some item when item.id=SettingRows.presetId ->
                attempt ("setting "+item.id) (fun () ->
                    note (not (page.concealed entry)) "The color presets hide the palette to list them"
                    note ((page.aside "" entry).dropdown && (page.aside "" entry).detail=SettingRows.presetNow()) "The color presets row does not show the one chosen"
                    let before = api.appearance
                    match page.choose entry with
                    | Choose options ->
                        let available = (ThemeRegistry.forProfile false).Length+(ThemeRegistry.forProfile true).Length
                        note (options.Length=available+2 && (options |> List.filter(fun option -> option.detail="✓")).Length=1)
                             (sprintf "The color presets do not list each preset and Custom, the one chosen ticked: %A" (options |> List.map(fun option -> option.label,option.detail)))
                        note (options |> List.forall(fun option -> option.swatch.IsSome)) "A color preset has no dot"
                        note (not (called ("setting "+item.id))) "The color presets opened the settings window"
                        let dark = ThemeService.currentIsDark()
                        let accent = ChoiceShortcut.key SettingRows.presetId ThemePresets.accentKey
                        (options |> List.find(fun item -> item.shortcutKey=Some accent)).run() |> ignore
                        note (PaletteEditing.selection dark api.appearance=Some ThemePresets.accentKey) "Choosing a color preset did not choose it"
                    | outcome -> issues.Add(sprintf "The color presets answered %A" outcome)
                    api.updateAppearance(fun _ -> before))
            | Some item ->
                attempt ("setting "+item.id) (fun () ->
                    match item.binding,page.choose entry with
                    | Number _,Stay when item.id="freehandSimilarity" -> note (page.dimmed entry) "Inactive similarity was not dimmed"
                    | Toggle(key,_,_),Stay ->
                        let after = api.getValue key :?> bool
                        page.choose entry |> ignore
                        note ((api.getValue key :?> bool)<>after) (sprintf "%s did not turn back" item.id)
                    | Choice(key,values,_),Choose options ->
                        if key="switcherStyle" then
                            note (options |> List.forall(fun option -> not option.concealed))
                                 "An invisible palette can take the first Alt+Tab after a style change"
                        note (options.Length=values.Length) (sprintf "%s lists %d values for %d" item.id options.Length values.Length)
                        note (options |> List.filter(fun option -> option.detail="✓") |> List.length=1) (sprintf "%s does not tick the one value it has" item.id)
                        let before = api.getValue key :?> string
                        for value,option in List.zip values options do
                            note (option.shortcutKey=Some(ChoiceShortcut.key item.id value) && (option.shortcutKey |> Option.bind Commands.byShortcut).IsSome)
                                 (sprintf "%s has no shortcut for %s" item.id value)
                        // Language and theme change the whole app; the others are tried in turn.
                        let tried = if key="language" || key="tabThemeMode" then [] else List.zip values options
                        for value,option in tried do
                            let previous = values |> List.find((<>) value)
                            api.setValue(key,box previous)
                            let press() = (Commands.byShortcut option.shortcutKey.Value).Value.run IntPtr.Zero |> ignore
                            press()
                            note ((api.getValue key :?> string)=value) (sprintf "%s did not take %s" item.id value)
                            press()
                            note ((api.getValue key :?> string)=previous) (sprintf "%s did not return from %s to %s" item.id value previous)
                            option.run() |> ignore
                            option.run() |> ignore
                            note ((api.getValue key :?> string)=value) (sprintf "Picking %s twice toggled it" item.id)
                            if values.Length=2 then
                                press()
                                note ((api.getValue key :?> string)=previous) (sprintf "%s did not toggle an already selected value" item.id)
                        api.setValue(key,box before)
                    | Number(low,high),Ask question ->
                        note (question.live && question.kind=NumberQuestion(low,high)) (sprintf "%s does not ask for a number in its range" item.id)
                        let before = question.value
                        note (question.accept (string high)).IsNone (sprintf "%s refused its highest value" item.id)
                        note ((api.getValue item.id :?> int)=high) (sprintf "%s was not set to its highest value" item.id)
                        note (question.accept (string (high+1))).IsSome (sprintf "%s took a value past its range" item.id)
                        note (question.accept "many").IsSome (sprintf "%s took a value that is no number" item.id)
                        question.accept before |> ignore
                    | Text(key,_),Ask question ->
                        note (question.accept "aa").IsSome (sprintf "%s took repeated keys" item.id)
                        note (question.accept question.value).IsNone (sprintf "%s refused the value it had" item.id)
                    | Colour,Ask question ->
                        note (match question.kind with ColorQuestion _ -> true | _ -> false) (sprintf "%s does not ask for a colour" item.id)
                        let previous = api.appearance
                        for token in ["@systemAccent";"@adaptiveAccent"] do
                            note ((question.accept token).IsNone && (PaletteEditing.colorToken (ThemeService.currentIsDark()) item.id api.appearance |> Theme.formatColorToken)=token)
                                 (sprintf "%s did not keep the accent source" item.id)
                        api.updateAppearance(fun _ -> previous)
                        note (question.accept question.value).IsNone (sprintf "%s refused the colour it had" item.id)
                        note (question.accept "#12").IsSome (sprintf "%s took a colour that is no colour" item.id)
                    | Navigation,Done ->
                        note (called ("setting "+item.id)) (sprintf "%s did not open its page" item.id)
                        let aside = page.aside "" entry
                        let place = tr (SettingsCatalog.searchContext item)
                        note (aside.small && aside.detail=(if place=entry.title then "" else place))
                             (sprintf "%s does not name its page, in the smaller type, once: %A" item.id aside)
                        // Out of the way first, so the settings window, already open behind another, comes to the front.
                        note (page.concealed entry) (sprintf "%s opens its page with the palette still up" item.id)
                    | binding,outcome -> issues.Add(sprintf "The setting %s (%A) answered %A" item.id binding outcome))
            | None -> ()
        // Keys: every row that takes one is given one, and a key another action has is refused by name.
        // Incrementing an encoded shortcut past VK 255 spills into its modifiers.
        let defaults = SettingsCatalog.all |> List.choose(fun item ->
            match item.binding with Shortcut(_,code) when code<>0 -> Some code | _ -> None) |> set
        for key in ["focus-mode";"add-to-focus";"peek-focus"] do
            note ((Commands.anyHolderOf "" (SettingsCatalog.shortcutDefault key)) |> Option.exists(fun owner -> owner.key=key))
                ("Could not identify the focus shortcut "+key)
        let testKeys =
            [| for win,mods in [false,Keys.Control ||| Keys.Alt ||| Keys.Shift
                                true,Keys.Control ||| Keys.Alt ||| Keys.Shift
                                true,Keys.Control ||| Keys.Shift
                                true,Keys.Alt ||| Keys.Shift
                                true,Keys.Control ||| Keys.Alt] do
                   for vk in [int Keys.A..int Keys.Z] @ [int Keys.D0..int Keys.D9] @ [int Keys.F1..int Keys.F24] do
                       let code = SettingsShortcut.encodeWithWin (mods ||| enum<Keys> vk) win
                       if not (defaults.Contains code) then yield code |]
        let mutable keyIndex = 0
        for entry in page.entries do
            match page.shortcut entry with
            | Some assignment ->
                let code = testKeys.[keyIndex]
                keyIndex <- keyIndex+1
                attempt ("key for "+entry.title) (fun () ->
                    note (assignment.usedBy code).IsNone (sprintf "%s: a free key was said to be taken" entry.title)
                    note (assignment.set code) (sprintf "%s did not take a free key" entry.title)
                    let taken = page.shortcut entry |> Option.map(fun given -> given.current)
                    note (taken=Some code) (sprintf "%s did not keep its new key" entry.title)
                    note ((page.aside "" entry).shortcut=SettingsShortcut.text code) (sprintf "%s does not show its new key beside its name" entry.title)
                    // The lists' own keys are never registered for the desktop, so no program holds one.
                    let listKey = entry.title=tr Strings.Settings.listNext.caption || entry.title=tr Strings.Settings.listPrevious.caption
                    if not listKey then note (not (assignment.set heldElsewhere)) (sprintf "%s took a key another program holds" entry.title))
            | None -> ()
        let first,second = page.entries |> List.choose(fun entry -> page.shortcut entry |> Option.map(fun given -> entry,given)) |> fun bound -> bound.[0],bound.[1]
        // Pressed for another action, a key one action has moves to it, and the first is left without.
        match (snd second).usedBy (snd first).current with
        | Some holder ->
            let moved = (snd first).current
            holder.release()
            note ((snd second).set moved) "A key given up by another action was not taken"
            let currentOf entry = page.shortcut entry |> Option.map(fun given -> given.current)
            note (currentOf (fst first)=Some 0 && currentOf (fst second)=Some moved) "A key taken over stayed with the action that had it"
        | None -> issues.Add "A key one action has was not found for another"
        // A key typed finds the action that has it, to see where a key is used.
        let keyedPage = CommandPalette.actionsPage active
        match keyedPage.entries |> List.tryFind(fun entry -> (keyedPage.aside "" entry).shortcut<>"") with
        | Some keyed ->
            let key = (keyedPage.aside "" keyed).shortcut
            note (TabSearch.best key keyedPage.entries |> Option.map(fun entry -> entry.hwnd)=Some keyed.hwnd)
                 (sprintf "Typing %s did not find %s, which has it" key keyed.title)
        | None -> issues.Add "No action had a key to search for"
        // The window search and the palette, driven as a user would.
        let entries = TabSearch.tabs (fun _ -> None) active (groups() |> List.map(fun info -> (info :> IGroup).windows.list))
        api.setValue("switcherStyle",box "Icons")
        let palette = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
        palette.Show()
        pump 100
        note (palette.Scope=ActionScope) "The palette did not open on the actions"
        for query in ["vertical";"switcher vertical";"纵向";"radial wheel";"切换器 轮盘";"alt tab";"Alt+Tab";"alttab";"alt tab 样式"] do
            palette.Query <- query
            note (palette.Results |> List.exists(fun entry -> entry.title=tr Strings.Settings.switcherStyle.caption))
                 (sprintf "The unselected switcher style was missing for %s" query)
        for query in ["horizontal cards";"轮盘 横向卡片"] do
            palette.Query <- query
            note (palette.Results |> List.exists(fun entry -> entry.title=tr Strings.Settings.wheelTabLayout.caption))
                 (sprintf "Wheel tab layout missing for %s" query)
        for query in ["frosted glass";"轮盘 磨砂";"translucent wheel";"轮盘 半透明";"轮盘 实心"] do
            palette.Query <- query
            note (palette.Results |> List.exists(fun entry -> entry.title=tr Strings.Settings.translucentWheel.caption))
                 (sprintf "The wheel background setting was missing for %s" query)
        for query in ["bottom";"底部";"下部"] do
            palette.Query <- query
            note (palette.Results |> List.exists(fun entry -> entry.title=tr Strings.Settings.tabPosition.caption))
                 (sprintf "Position tabs was missing for %s" query)
            note (palette.Results |> List.exists(fun entry -> entry.title=tr Strings.Commands.groupTabPosition.caption))
                 (sprintf "Position tabs for this group was missing for %s" query)
        palette.Query <- ""
        // Its rows keep the colours it opened with, as the rest of it does: a theme tried from its
        // choices painted the rows in the new theme over the old background.
        let rec trees (control:Control) : SettingsTreeList list =
            (match control with :? SettingsTreeList as tree -> [tree] | _ -> []) @ (control.Controls |> Seq.cast<Control> |> Seq.collect trees |> List.ofSeq)
        let opened = SettingsColors.current()
        let paletteTrees =
            Application.OpenForms |> Seq.cast<Form>
            |> Seq.filter(fun form -> form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
            |> Seq.collect trees |> List.ofSeq
        note (not paletteTrees.IsEmpty && paletteTrees |> List.forall(fun tree -> tree.FixedColors=Some opened))
             "The palette's rows follow the theme while it is open"
        // One page: no scopes to go round, so no line for them until a command leaves a choice.
        note (not palette.ScopeLineShown) "The palette's one page shows a line of scopes"
        note palette.SearchBoxUnderlined "The palette's search box is outlined rather than underlined"
        // A picture of it searching, kept with the logs.
        palette.Query <- "app"
        pump 100
        Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun form -> form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
        |> Option.iter(fun form ->
            use image = new Bitmap(form.Width,form.Height)
            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","command-palette.png"))
            // The chosen row's highlight stands as far from the right edge as from the left.
            let selection = (SettingsColors.current()).selection.ToArgb()
            let middle = image.Width/2
            match [0..image.Height-1] |> List.tryFind(fun y -> image.GetPixel(middle,y).ToArgb()=selection) with
            | Some top ->
                let y = top+Dpi.scale 6
                let lit = [0..image.Width-1] |> List.filter(fun x -> image.GetPixel(x,y).ToArgb()=selection)
                let left,right = List.min lit,image.Width-1-List.max lit
                note (abs(left-right)<=1) (sprintf "The chosen row stands %d px from the left edge and %d px from the right" left right)
            | None -> issues.Add "The palette's picture shows no chosen row")
        palette.Query <- ""
        palette.SwitchScope()
        note (palette.Scope=ActionScope) "Tab left the palette's one page"
        for query in ["virtual groups";"虚拟分组";"window tags";"窗口标记"] do
            palette.Query <- query
            for item in [Strings.Tags.manage;Strings.Tags.search] do
                note (palette.Results |> List.exists(fun entry -> entry.title=tr item.caption))
                     (sprintf "Searching %s did not find %s" query (tr item.caption))
        // The tabs' text is found as tab text, in English and as one Chinese word.
        for query in ["tab text";"标签文本"] do
            palette.Query <- query
            let titles = palette.Results |> List.map(fun entry -> entry.title)
            for setting in [Strings.Settings.tabTextColor;Strings.Settings.tabTextBold] do
                note (List.contains (tr setting.caption) titles) (sprintf "Searching \"%s\" did not find %s: %A" query (tr setting.caption) titles)
        // A setting for the group in front comes before the one for every group, its name a little
        // longer: the group in front is what the palette was opened over.
        // Every translation of a name outranks a description, even after that command was used.
        try
            for language,_,_ in Localization.languages do
                Localization.setPreference language
                let entries = (CommandPalette.actionsPage active).entries
                let edit = entries |> List.find(fun entry -> entry.title=tr Strings.Settings.editGroups.caption)
                let rename = entries |> List.find(fun entry -> entry.title=tr Strings.Commands.renameTab.caption)
                let rows = [0,{ rename with recency=0 };1,{ edit with recency=10000 }]
                note (TabSearch.shown "edit" rows |> List.map fst = [1;0])
                     (sprintf "Edit groups lost to Rename tab's description in %s" language)
                for name in Localization.all Strings.Settings.editGroups.caption do
                    let description = { rename with keywords=[SearchText.key name] }
                    note (TabSearch.best name [description;edit]=Some edit)
                         (sprintf "Translated name %s lost to a description in %s" name language)
            note (Strings.Commands.renameTab.caption.en="Rename tab") "Rename tab's English name changed"
        finally Localization.setPreference (api.getValue "language" :?> string)
        note (TabSearch.highlights "md" "Move down M-D" = [10,1;12,1])
             "Joined letters lost priority over earlier initials"
        note (TabSearch.highlights "md" "Move down" = [0,1;5,1])
             "The initials did not highlight the matching word starts"
        note (TabSearch.highlights "movedown" "Move - down" = [0,4;7,4])
             "Joined letters did not keep their original positions"
        note (TabSearch.highlights "ctrl+]" "Ctrl+Alt+T" = [])
             "Shortcut punctuation was discarded"
        let englishEntries =
            Localization.setPreference "en"
            try (CommandPalette.actionsPage active).entries |> List.map(fun entry -> (),entry)
            finally Localization.setPreference (api.getValue "language" :?> string)
        for query,groupCommand,setting in ["tab po",Strings.Commands.groupTabPosition,Strings.Settings.tabPosition
                                           "align",Strings.Commands.groupTabAlignment,Strings.Settings.tabAlignment
                                           "auto hide",Strings.Commands.groupAutoHide,Strings.Settings.autoHide
                                           "combine",Strings.Commands.combineGroupIcons,Strings.Settings.combineTaskbarIcons] do
            let titles = TabSearch.shown query englishEntries |> List.map(fun (_,entry) -> entry.title)
            match List.tryFindIndex ((=) groupCommand.caption.en) titles,List.tryFindIndex ((=) setting.caption.en) titles with
            | Some forGroup,Some forAll -> note (forGroup<forAll) (sprintf "Searching \"%s\" listed %s above %s" query setting.caption.en groupCommand.caption.en)
            | _ -> issues.Add(sprintf "Searching \"%s\" did not find both %s and %s: %A" query groupCommand.caption.en setting.caption.en titles)
        // What can do nothing for the window in front comes after what can.
        let shownPage = CommandPalette.actionsPage active
        for query in ["icon";"app";"tab";"workspace"] do
            palette.Query <- query
            let dimmed = palette.Results |> List.map(fun entry -> shownPage.dimmed entry)
            if query="icon" then note (List.contains true dimmed) "Searching \"icon\" found no dimmed row to place"
            match List.tryFindIndex id dimmed, List.tryFindIndexBack not dimmed with
            | Some firstDimmed,Some lastLive when lastLive>firstDimmed ->
                issues.Add(sprintf "Searching \"%s\" listed a dimmed row above one that can act: %A" query (palette.Results |> List.map(fun entry -> entry.title)))
            | _ -> ()
        for command in Commands.forPalette active do
            palette.Query <- tr command.text.caption
            match palette.Results with
            | first::_ -> note (first.title=tr command.text.caption) (sprintf "Searching \"%s\" put %s first" (tr command.text.caption) first.title)
            | [] -> issues.Add(sprintf "Searching \"%s\" found nothing" (tr command.text.caption))
        // Alt+Enter is offered for a row that takes a key, a setting's among them, its key opening
        // its row; not for a button run in place.
        for caption,offered in [tr Strings.Commands.renameTab.caption,true; tr Strings.Settings.switchTabsByNumber.caption,true
                                tr Strings.Settings.settingsLocation.caption,false] do
            palette.Query <- caption
            note ((palette.Results |> List.tryHead |> Option.map(fun entry -> entry.title))=Some caption) (sprintf "Searching \"%s\" did not put it first" caption)
            note (palette.ShortcutOffered=offered) (sprintf "With %s chosen, Alt+Enter was %s" caption (if offered then "not offered" else "offered, though it sets no key"))
        match Commands.find "setting-switch-tabs-by-number" with
        | Some command ->
            match command.run active with
            | Choose options -> note (options.Length=3) (sprintf "Switch tabs by number's key listed %d choices" options.Length)
            | other -> issues.Add(sprintf "Switch tabs by number's key left %A instead of its choices" other)
        | None -> issues.Add "Switch tabs by number has no command for a key of its own"
        let paletteForm () =
            Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun form -> form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
        palette.Query <- tr Strings.Commands.tabColor.caption
        palette.Accept()
        note (palette.Depth=1 && not palette.IsClosed) "Tab color… did not list its colours in the palette"
        note palette.ScopeLineShown "A command's choices show no way back"
        let back = (paletteForm()).Controls.Find("palette-back",true) |> Array.exactlyOne :?> SettingsActionButton
        note (back.Visible && back.Kind=SettingsButtonKind.Subtle && back.Width>=Dpi.scale 24 &&
              back.AccessibleName=tr Strings.MouseGestures.back) "Missing outlined back button"
        let checkEscape() =
            let line = back.Parent
            use image = new Bitmap(line.Width,line.Height)
            line.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            let x = line.Width-Dpi.scale 4-1
            let ink = image.GetPixel(x,line.Height/2)
            note (ink.ToArgb()<>line.BackColor.ToArgb()) "Esc did not stay at the right edge of the header"
        checkEscape()
        back.PerformClick()
        note (palette.Depth=0 && palette.Query=tr Strings.Commands.tabColor.caption && palette.Caret=palette.Query.Length) "Back did not restore the search with the caret at its end"
        note (not palette.ScopeLineShown) "The way back stayed after going back"
        palette.Query <- tr Strings.Settings.tabHeight.caption
        // The name stays where the row had it as its box opens under it: where the line above the
        // box set it higher, it jumped up as Enter was pressed.
        let form = paletteForm()
        let tree = trees form |> List.find(fun tree -> tree.Visible)
        let left = form.PointToClient(tree.PointToScreen(Point(tree.NameLeft(tree.SelectedItem),0))).X
        let width = TextRenderer.MeasureText(tree.SelectedItem.Text,tree.Font,Size.Empty,TextFormatFlags.SingleLine).Width
        let nameTop () =
            pump 50
            let form = paletteForm()
            use image = new Bitmap(form.Width,form.Height)
            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            // The outlined back button can occupy the previous row's text inset.
            let start = if back.Visible then form.PointToClient(back.PointToScreen(Point(back.Width,0))).X else left
            let distance (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)
            [Dpi.scale 54..Dpi.scale 100] |> List.tryFind(fun y ->
                let background = image.GetPixel(form.Width/2,y)
                [start..start+width-1] |> List.exists(fun x -> distance (image.GetPixel(x,y)) background>120))
        let onRow = nameTop()
        palette.Accept()
        checkEscape()
        let onLine = nameTop()
        note (onRow.IsSome && onRow=onLine) (sprintf "The setting's name moved as its box opened: its top at %A on the row, %A above the box" onRow onLine)
        note (palette.AskBox |> Option.exists(fun box -> box :? SettingsNumberInput)) "Tab height did not ask for a number in the number box"
        // Saved as it is typed or stepped, with no Enter, as the settings pages save; back on the
        // row, it shows the value now, not the one it was opened with.
        match palette.AskBox with
        | Some(:? SettingsNumberInput as number) ->
            let height () = Services.settings.getValue "tabHeight" :?> int
            let before = height()
            note (number.Value=decimal before) (sprintf "The tab height's box opened at %M, not the %d saved" number.Value before)
            let typed = if before=40 then 41 else 40
            number.TextBox.Text <- string typed
            pump 50
            note (height()=typed) (sprintf "A typed tab height waited for Enter: %d saved, %d typed" (height()) typed)
            number.Value <- decimal (typed+1)
            pump 50
            note (height()=typed+1) (sprintf "A tab height stepped with + waited for Enter: %d saved" (height()))
            palette.Back()
            let shown = palette.RowNotes |> List.tryHead |> Option.map snd
            note (shown=Some(string (typed+1))) (sprintf "Back from the box, the tab height's row showed %A, not %d" shown (typed+1))
            Services.settings.setValue("tabHeight",box before)
        | _ -> palette.Back()
        palette.Query <- tr Strings.Settings.tabTextColor.caption
        palette.Accept()
        pump 200
        note (palette.AskBox |> Option.exists(fun box -> box :? SettingsColorInput && (box :?> SettingsColorInput).PickerOpen)) "A colour did not open the colour box with its picker"
        note (not palette.IsClosed) "The colour picker closed the palette"
        // Esc in the picker goes back at once, as it does in the box: not a first Esc to close it.
        match palette.AskBox with
        | Some(:? SettingsColorInput as color) ->
            // The drop-down takes Esc itself and closes for the keyboard, as here.
            let popup = typeof<SettingsColorInput>.GetField("popup",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(color) :?> ToolStripDropDown
            popup.Close(ToolStripDropDownCloseReason.Keyboard)
            pump 100
            note (palette.Depth=0 && palette.AskBox.IsNone) "Esc in the colour picker did not go back"
        | _ -> ()
        // Opened again with its search, the box chooses the row it had, not the best match.
        palette.Query <- "next"
        palette.SelectNext()
        let chosen = palette.Selected |> Option.map(fun entry -> entry.title)
        let row = palette.BaseRow
        palette.Close()
        pump 100
        do
            let again = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
            again.Query <- "next"
            row |> Option.iter again.ChooseRow
            let back = again.Selected |> Option.map(fun entry -> entry.title)
            note (chosen.IsSome && back=chosen) (sprintf "Opened again, the palette chose %A, not %A as it had" back chosen)
            again.Close()
            pump 100
        // The value at a row's right end is found as its name is, and lit there.
        let trial = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
        trial.Show()
        pump 100
        let trialPage = CommandPalette.actionsPage active
        for entry in trialPage.entries do
            let aside = trialPage.aside "" entry
            if aside.detail<>"" && not aside.small && aside.switch.IsNone then
                trial.Query <- aside.detail
                note (trial.Results |> List.exists(fun found -> found.title=entry.title)) (sprintf "Searching its value \"%s\" did not find %s" aside.detail entry.title)
        // The lists' own keys move the choice as the arrows do; a command cannot take one of them.
        let nextKey,previousKey = SettingsShortcut.encode (Keys.Control ||| Keys.J),SettingsShortcut.encode (Keys.Control ||| Keys.K)
        api.setHotKey "listNext" nextKey
        api.setHotKey "listPrevious" previousKey
        trial.Query <- "tab"
        let first = trial.Selected |> Option.map(fun entry -> entry.title)
        trial.Press(Keys.Control ||| Keys.J)
        let second = trial.Selected |> Option.map(fun entry -> entry.title)
        trial.Press(Keys.Control ||| Keys.K)
        note (second<>first && (trial.Selected |> Option.map(fun entry -> entry.title))=first) "The lists' own keys did not move the choice"
        // As the program reads them: from the settings.
        let settingsKey key = api.hotKey key |> Option.defaultValue (SettingsCatalog.shortcutDefault key)
        // A key of the lists pressed for a command moves to it, and comes back if it cannot be taken.
        match Commands.holderOf settingsKey (fun _ _ -> true) (fun key code -> api.setHotKey key code) "newTab" nextKey with
        | Some holder ->
            note (holder.name=tr Strings.Settings.listNext.caption) (sprintf "A key of the lists was said to be %s's" holder.name)
            holder.release()
            note (settingsKey "listNext"=0) "A key of the lists taken for a command stayed with the list"
            holder.restore()
            note (settingsKey "listNext"=nextKey) "A key of the lists did not come back"
        | None -> issues.Add "A key of the lists was not found for a command"
        api.setHotKey "listNext" 0
        api.setHotKey "listPrevious" 0
        // Set in the palette: Enter on their row records the key over it.
        trial.Query <- tr Strings.Settings.listNext.caption
        note ((trial.Selected |> Option.map(fun entry -> entry.title))=Some(tr Strings.Settings.listNext.caption)) "Move down the list is not in the palette"
        trial.Accept()
        note (trial.ShortcutEditor.IsSome && not trial.IsClosed) "Enter on Move down the list did not record its key"
        // A key pressed in its box is the list's from then on, and the box goes.
        trial.ShortcutEditor |> Option.iter(fun editor ->
            let mutable message = Message()
            let processKey = editor.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
            processKey.Invoke(editor,[|box message;box (Keys.Control ||| Keys.J)|]) |> ignore)
        pumpUntil "A taken key's box going" (fun () -> trial.ShortcutEditor.IsNone)
        note (api.hotKey "listNext"=Some nextKey) "A key recorded for Move down the list was not kept"
        // Used only in these boxes, a key of the lists may be Tab alone, which then moves the
        // choice rather than going round the scopes.
        trial.Query <- tr Strings.Settings.listNext.caption
        trial.Accept()
        trial.ShortcutEditor |> Option.iter(fun editor ->
            let mutable message = Message()
            let processKey = editor.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
            processKey.Invoke(editor,[|box message;box Keys.Tab|]) |> ignore)
        pumpUntil "Tab's box going" (fun () -> trial.ShortcutEditor.IsNone)
        note (api.hotKey "listNext"=Some(SettingsShortcut.encode Keys.Tab)) "Tab was not taken as a key of the lists"
        trial.Query <- "tab"
        let beforeTab = trial.Selected |> Option.map(fun entry -> entry.title)
        trial.Press Keys.Tab
        note ((trial.Selected |> Option.map(fun entry -> entry.title))<>beforeTab) "Tab set as a key of the lists did not move the choice"
        api.setHotKey "listNext" 0
        // Bidirectional shortcut conflict resolution across built-in, custom and window shortcuts.
        do
            let sharedKey = SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F9)
            Services.program.saveCustomCommand { id="ocr"; name="Umi-OCR"; target="Umi-OCR.exe"; args="--screenshot"; hidden=true; code=sharedKey; autofill=None } |> ignore
            let original = Services.program.customCommands() |> List.head
            let ids,picker = GestureUi.commandChoice()
            use customPicker = picker
            let index = ids |> List.findIndex ((=) (CustomCommands.key original))
            note (picker.ItemText(index+1)=original.name) "Gesture picker omitted the custom command name"
            let linked = GestureCommand ids.[index] |> MouseGestures.writeAction |> MouseGestures.readAction |> Option.get
            Services.program.saveCustomCommand { original with name="Edited"; target="other.exe"; args="new"; hidden=false } |> ignore
            note (Commands.gestureActionText linked="Edited" && Commands.resolveGestureAction linked=GestureRun("other.exe","new",false,"Edited",None))
                 "Gesture did not follow the edited custom command"
            Services.program.deleteCustomCommand original.id
            note (Commands.resolveGestureAction linked=linked) "Deleted command kept its launch details"
            Services.program.saveCustomCommand original |> ignore
            match Commands.anyHolderOf "newTab" sharedKey with
            | Some holder ->
                note (holder.name="Umi-OCR" && holder.key="custom:ocr") (sprintf "Custom holder mismatch: %s (%s)" holder.name holder.key)
                holder.release()
                note ((Services.program.customCommands() |> List.head).code=0) "Releasing custom command shortcut left its code set"
                holder.restore()
                note ((Services.program.customCommands() |> List.head).code=sharedKey) "Restoring custom command shortcut did not put its code back"
            | None -> issues.Add "anyHolderOf did not find custom command shortcut"
            Services.program.deleteCustomCommand "ocr"
            Services.program.setWindowShortcut { path="notepad.exe"; title="Notes"; code=sharedKey } |> ignore
            match Commands.anyHolderOf "custom:ocr" sharedKey with
            | Some holder ->
                note (holder.name="Notes") (sprintf "Window shortcut holder mismatch: %s" holder.name)
                holder.release()
                note (Services.program.windowShortcuts().IsEmpty) "Releasing window shortcut did not remove it"
            | None -> issues.Add "anyHolderOf did not find window shortcut"
        // Ctrl+U clears what is typed.
        trial.Query <- "move down"
        trial.Press(Keys.Control ||| Keys.U)
        note (trial.Query="") (sprintf "Ctrl+U left %A in the box" trial.Query)
        trial.Query <- ""
        // A switch turned with Enter keeps its row chosen, not the first row again.
        trial.Query <- "dim tabs"
        let boldTitle = tr Strings.Settings.dimInactiveGroups.caption
        let mutable steps = 0
        while (trial.Selected |> Option.map(fun entry -> entry.title))<>Some boldTitle && steps<10 do
            trial.SelectNext()
            steps <- steps+1
        let boldBefore = api.getValue "hideInactiveTabs" :?> bool
        trial.Accept()
        note ((api.getValue "hideInactiveTabs" :?> bool)<>boldBefore) "Enter on Dim tabs in inactive groups did not turn it"
        note ((trial.Selected |> Option.map(fun entry -> entry.title))=Some boldTitle) "Turning a switch with Enter chose another row"
        trial.Accept()
        // Back from a value or a list of values, the row it was opened from is chosen again.
        trial.Query <- ""
        for title in [tr Strings.Settings.tabTextColor.caption;tr Strings.Settings.tabStyle.caption] do
            let mutable steps = 0
            while (trial.Selected |> Option.map(fun entry -> entry.title))<>Some title && steps<200 do
                trial.SelectNext()
                steps <- steps+1
            trial.Accept()
            pump 100
            note (trial.Depth=1) (sprintf "%s did not open" title)
            trial.Back()
            note ((trial.Selected |> Option.map(fun entry -> entry.title))=Some title)
                 (sprintf "Back from %s chose %A" title (trial.Selected |> Option.map(fun entry -> entry.title)))
        // A picture of a list of values under its name, kept with the logs.
        trial.Query <- tr Strings.Commands.groupTabAlignment.caption
        trial.Accept()
        pump 100
        Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun form -> form.Visible && form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
        |> Option.iter(fun form ->
            use image = new Bitmap(form.Width,form.Height)
            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","command-palette-choices.png"))
            // The name over the values starts where their names do, its arrow in the margin before.
            let selection = (SettingsColors.current()).selection.ToArgb()
            let middle = image.Width/2
            match [0..image.Height-1] |> List.tryFind(fun y -> image.GetPixel(middle,y).ToArgb()=selection) with
            | Some rowTop ->
                let inked (y0:int) (y1:int) (background:int) (from:int) =
                    [from..middle] |> List.filter(fun x -> [y0..y1] |> List.exists(fun y -> image.GetPixel(x,y).ToArgb()<>background))
                let rowLeft = [0..middle] |> List.find(fun x -> image.GetPixel(x,rowTop+Dpi.scale 8).ToArgb()=selection)
                let rowText = inked (rowTop+Dpi.scale 6) (rowTop+Dpi.scale 30) selection (rowLeft+Dpi.scale 4) |> List.head
                let surface = image.GetPixel(middle,rowTop-Dpi.scale 17).ToArgb()
                let line = inked (rowTop-Dpi.scale 28) (rowTop-Dpi.scale 6) surface 1
                let button = form.Controls.Find("palette-back",true) |> Array.exactlyOne
                let right = form.PointToClient(button.PointToScreen(Point(button.Width,0))).X
                match line |> List.tryFind(fun x -> x>=right) with
                | Some nameStart ->
                    note (abs(nameStart-rowText)<=Dpi.scale 2) (sprintf "The name over the values starts at %d, their names at %d" nameStart rowText)
                    note (List.head line<right && right<=nameStart-Dpi.scale 4) "The back button overlaps the title"
                | None -> issues.Add "The line over the values shows no arrow apart from its name"
            | None -> issues.Add "The list of values shows no chosen row")
        trial.Back()
        // Moving through the tab colours tries each on the tab alone; Esc puts back its own colour.
        let colourBefore = Services.program.getTabColorOverride active
        let rememberedBefore = AppTabColors.remembered path
        trial.Query <- tr Strings.Commands.tabColor.caption
        trial.Accept()
        trial.SelectNext()
        attempt "tab colour preview" (fun () ->
            pumpUntil "A tab colour tried" (fun () -> settle active; Services.program.getTabColorOverride active<>colourBefore)
            note (AppTabColors.remembered path=rememberedBefore) "Trying a tab colour changed the app's colour"
            trial.Back()
            pumpUntil "The tab's own colour put back" (fun () -> settle active; Services.program.getTabColorOverride active=colourBefore))
        // While the app remembers its colour, a tab of the app that follows that colour is tried
        // with it too, and follows the app again after.
        let appColorsBefore = api.getValue "appTabColors"
        let follower = hwndOf "Bravo"
        if WinUserApi.IsWindow follower && (Services.program.getTabColorOverride follower).IsNone then
            AppTabColors.save path (Some(PaletteColor 0))
            attempt "remembered app colour preview" (fun () ->
                let options = choicesOf "tab-color" active
                options.[1].preview.Value()
                pumpUntil "The app's other tab tried with the colour" (fun () -> settle follower; (Services.program.getTabColorOverride follower).IsSome)
                options.[1].undo.Value()
                pumpUntil "The app's other tab back on the app's colour" (fun () -> settle follower; (Services.program.getTabColorOverride follower).IsNone))
            attempt "title colour preview" (fun () ->
                let previous = api.getValue "tabTitleColors"
                try
                    let title = TabTitleColors.titleOf follower
                    Services.program.setWindowNameOverride(follower,Some "Unmatched name")
                    TabTitleColors.save title (Some(PaletteColor 2))
                    let option = (choicesOf "tab-color" active).[1]
                    option.preview.Value()
                    settle active
                    settle follower
                    note ((Services.program.getTabColorOverride follower).IsNone) "App preview overwrote another title's colour"
                    option.undo.Value()
                    settle active
                    // A matching pattern protects its tabs from the same app-wide preview.
                    Services.program.setWindowNameOverride(follower,Some "Project Notes")
                    let pattern : TabTitleColor = { processPath=path; title="Project"; matchType=3; color="palette:2" }
                    api.setValue("tabTitleColors",box [pattern])
                    let patterned = (choicesOf "tab-color" active).[1]
                    patterned.preview.Value()
                    settle active
                    settle follower
                    note ((Services.program.getTabColorOverride follower).IsNone) "App preview overwrote a title pattern"
                    patterned.undo.Value()
                    settle active
                finally
                    Services.program.setWindowNameOverride(follower,None)
                    api.setValue("tabTitleColors",previous))
            api.setValue("appTabColors",appColorsBefore)
        else issues.Add "No tab of the app without a colour of its own to try the remembered colour on"
        // The second choice used to edit the second command, even on a filtered list.
        attempt "shortcuts on individual values" (fun () ->
            let previous = Services.program.getHotKey "prevTab"
            let parent = Services.program.getHotKey "setting-tab-style"
            let before = api.getValue "tabStyle"
            let key = ChoiceShortcut.key "tabStyle" "folder"
            let chord = Keys.Control ||| Keys.Shift ||| Keys.A
            let code = SettingsShortcut.encode chord
            let record chord =
                trial.Press(Keys.Alt ||| Keys.Enter)
                let editor = trial.ShortcutEditor.Value
                let processKey = editor.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
                processKey.Invoke(editor,[|box (Message());box chord|]) |> ignore
                pumpUntil "The option's shortcut editor closing" (fun () -> trial.ShortcutEditor.IsNone)
            api.setValue("tabStyle",box "joined")
            trial.Query <- tr Strings.Settings.tabStyle.caption
            trial.Accept()
            trial.Query <- tr Strings.Appearance.tabStyles.[1]
            note (trial.ShortcutOffered && trial.Selected.Value.hwnd=2n) "No shortcut offered for the filtered second option"
            record chord
            trial.Back()
            note (Services.program.getHotKey key=code && Services.program.getHotKey "prevTab"=previous && Services.program.getHotKey "setting-tab-style"=parent)
                 "Recording a choice shortcut changed a command or its parent"
            note (api.getValue "tabStyle" :?> string="joined") "Recording committed a preview"
            let command = (Commands.byShortcut key).Value
            command.run IntPtr.Zero |> ignore
            note (api.getValue "tabStyle" :?> string="folder") "Running the option shortcut did not apply it"
            trial.Accept()
            note (trial.RowNotes.[1]=(SettingsShortcut.text code,"✓")) "The shortcut and check mark did not survive reopening"
            trial.Query <- SettingsShortcut.text code
            note (trial.Results.Length=1 && trial.Selected.Value.hwnd=2n) "Searching a recorded key did not find the option"
            trial.Query <- ""
            trial.ChooseRow 1n
            record chord
            note (fst trial.RowNotes.[1]="" && fst trial.RowNotes.[0]=SettingsShortcut.text code && Services.program.getHotKey key=0)
                 "Moving a shortcut between choices left the old binding"
            trial.Back()
            Services.program.setHotKey (ChoiceShortcut.key "tabStyle" "joined") 0 |> ignore
            api.setValue("tabStyle",before)
            trial.Query <- tr Strings.Commands.groupDefaults.caption
            trial.Accept()
            let resets = choicesOf "group-defaults" active
            for index,item in List.indexed resets do
                trial.ChooseRow(nativeint (index+1))
                note trial.ShortcutOffered (sprintf "Alt+Enter missing on %s" item.label)
                record chord
                note (Services.program.getHotKey item.shortcutKey.Value=code) (sprintf "Wrong shortcut target for %s" item.label)
            trial.Back()
            Services.program.setHotKey (List.last resets).shortcutKey.Value 0 |> ignore)
        // Moving through a setting's values shows each; Esc puts back the one it had.
        let style() = api.getValue "tabStyle" :?> string
        let before = style()
        trial.Query <- tr Strings.Settings.tabStyle.caption
        trial.Accept()
        note (trial.Depth=1 && (trial.Selected |> Option.exists(fun entry -> entry.program="✓"))) "A setting's values did not open on the one it has"
        trial.SelectNext()
        note (style()<>before) "Moving to another value did not show it"
        trial.Back()
        note (style()=before) (sprintf "Esc left the style %s, not %s" (style()) before)
        trial.Accept()
        trial.SelectNext()
        let shown = style()
        trial.Accept()
        note (style()=shown && style()<>before && trial.IsClosed) "Enter on a value shown did not keep it"
        // Done, the palette is out of sight at once, but stays in front, see-through, until the
        // command has taken the foreground or a moment has passed: put away in front, it handed the
        // foreground to the window under it, which a command choosing another took back at once.
        do
            let paletteForms() =
                Application.OpenForms |> Seq.cast<Form>
                |> Seq.filter(fun form -> not form.IsDisposed && form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
                |> List.ofSeq
            note (paletteForms() |> List.forall(fun form -> not form.Visible || form.Opacity=0.0)) "The palette stayed in sight after its command"
            attempt "palette put away after its command" (fun () ->
                pumpUntil "The palette was never put away after its command" (fun () -> paletteForms() |> List.forall(fun form -> not form.Visible)))
        api.setValue("tabStyle",box before)
        pump 100
        // Alt+Tab can start before the next message-loop turn.
        let originalSwitcher = api.getValue "switcherStyle"
        let switchStyles = TabSearchForm([],[],settings=api,pages=[CommandPalette.actionsPage active],scope=ActionScope,windows=false)
        switchStyles.Show()
        let styleForm = paletteForm()
        switchStyles.Query <- tr Strings.Settings.switcherStyle.caption
        switchStyles.Accept()
        switchStyles.SelectNext()
        switchStyles.Accept()
        note (switchStyles.IsClosed && not styleForm.Visible && api.getValue "switcherStyle"<>originalSwitcher)
             "Changing the switcher style left the palette visible to Alt+Tab"
        api.setValue("switcherStyle",originalSwitcher)
        pump 100
        let candidates = [for i in 1..6 -> TabSearch.create (nativeint i) (string i) (string i) ""]
        for screen in Screen.AllScreens do
            use strip = new Form(StartPosition=FormStartPosition.Manual,Bounds=Rectangle(screen.WorkingArea.Location,Size(100,50)))
            let before = Application.OpenForms |> Seq.cast<Form> |> Seq.toArray
            (SplitPanePicker() :> ISplitPanePicker).showForMerge(strip.Handle,"Pick",tr Strings.TabMenu.addSelectedCount,[(1n,"Window","App")],ignore)
            let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Visible && not(Array.contains f before))
            check (Screen.FromHandle(popup.Handle).DeviceName=screen.DeviceName) "Merge picker opened on another strip's monitor"
            popup.Close()
        let mutable picked = []
        let merge = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids))
        merge.Show()
        let checkGestureHints() =
            let hint = defaultArg merge.FooterNote ""
            check (hint.StartsWith(tr Strings.TabMenu.click+" ")) "The picker should show the click before its action"
            for key,label in ["Ctrl",Strings.TabMenu.pickMultiple;"Shift",Strings.TabMenu.pickRange] do
                check (hint.Contains(key+"+"+tr Strings.TabMenu.click+" "+tr label)) "The picker should show each modified click before its action"
        checkGestureHints()
        merge.SelectWindow(1n,Keys.Control)
        merge.SelectWindow(2n,Keys.Control)
        checkGestureHints()
        let oneSelectedHint = merge.FooterNote
        merge.SelectWindow(4n,Keys.Shift)
        check (merge.FooterNote=oneSelectedHint) "Changing the selected count should leave the gesture hints stable"
        merge.SelectWindow(4n,Keys.Shift)
        merge.SelectWindow(6n,Keys.Control)
        merge.Accept()
        check (picked=[1n;6n]) "Repeating a fully selected range should clear that range and retain selections outside it"
        picked <- []
        let keyboard = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids))
        keyboard.Show()
        keyboard.ChooseRow(6n)
        keyboard.Press(Keys.Control ||| Keys.Enter)
        keyboard.ChooseRow(2n)
        keyboard.Press(Keys.Control ||| Keys.Enter)
        keyboard.Press(Keys.Down)
        keyboard.Press(Keys.Down)
        keyboard.Press(Keys.Shift ||| Keys.Enter)
        keyboard.Press(Keys.Shift ||| Keys.Up)
        keyboard.Press(Keys.Control ||| Keys.Enter)
        check picked.IsEmpty "Modified Enter confirmed before selection was complete"
        keyboard.Press(Keys.Enter)
        check (picked=[2n;4n;6n]) "Shift+Enter and Shift+arrow should retain previous selections even when the range shrinks"
        let clickPicker = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids))
        clickPicker.Show()
        let confirmFor (rows:SettingsTreeList) =
            rows.FindForm().Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
            |> Seq.pick(function :? SettingsActionButton as b when b.Text=tr Strings.TabMenu.confirmSelection -> Some b | _ -> None)
        let pickerRows() =
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.Visible)
            |> Seq.collect(fun f -> f.Controls |> Seq.cast<Control>)
            |> Seq.pick(function :? SettingsTreeList as t when t.ColumnSpans.Length=2 -> Some t | _ -> None)
        let click (rows:SettingsTreeList) x y =
            let args = MouseEventArgs(MouseButtons.Left,1,x,y,0)
            for handler in ["OnMouseMove";"OnMouseDown";"OnMouseUp";"OnMouseClick"] do
                typeof<Control>.GetMethod(handler,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(rows,[|box args|]) |> ignore
        let rows = pickerRows()
        check (not (confirmFor rows).Visible) "The initial picker should hide confirmation"
        let left,width = rows.ColumnSpans.[1]
        let height = Dpi.scale rows.RowHeight
        picked <- []
        click rows (left+width/2) (height/2)
        check (picked=[1n]) (sprintf "Clicking the indicator area should activate the row like a title click (picked %A, modifiers %A, closed %b, columns %A, rows %d)"
                                  picked Control.ModifierKeys clickPicker.IsClosed rows.ColumnSpans rows.Roots.Count)
        let batch = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids))
        batch.Show()
        let rows = pickerRows()
        picked <- []
        batch.SelectWindow(1n,Keys.Control)
        batch.ChooseRow(1n)
        let secondRowColor() =
            use image = new Bitmap(rows.Width,rows.Height)
            rows.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.GetPixel(rows.Width/2,height+height/2)
        let resting = secondRowColor()
        batch.Press(Keys.Down)
        check (secondRowColor()<>resting && not(rows.RowSelection.Value rows.Roots.[1]))
              "Moving down should highlight the keyboard target without marking it"
        click rows (left+width/2) (height+height/2)
        click rows (Dpi.scale 60) (2*height+height/2)
        check (picked.IsEmpty && [0..2] |> List.forall(fun i -> rows.RowSelection.Value rows.Roots.[i])) "Selection marks should reflect clicks anywhere on a row in multi-select mode"
        let confirm = confirmFor rows
        check confirm.Visible "Entering multi-select should show confirmation"
        let doubleClick = MouseEventArgs(MouseButtons.Left,2,Dpi.scale 60,height/2,0)
        typeof<Control>.GetMethod("OnMouseDoubleClick",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(rows,[|box doubleClick|]) |> ignore
        check (not(rows.RowSelection.Value rows.Roots.[0]) && confirm.Enabled) "The second rapid click should toggle the marked row exactly once"
        click rows (Dpi.scale 60) (height/2)
        let form = rows.FindForm()
        let footer = confirm.Parent
        check (form.ClientSize.Height-footer.Bottom=Dpi.scale 5 && footer.Top-rows.Bottom=Dpi.scale 5)
              "The picker footer should have equal space above and below its controls"
        for index in 0..2 do click rows (Dpi.scale 60) (index*height+height/2)
        check (picked.IsEmpty && not confirm.Enabled) "Emptying a selection should disable confirmation and keep the picker open"
        click rows (Dpi.scale 60) (height/2)
        check (picked.IsEmpty && confirm.Enabled) "Clearing all checks must not restore single-click activation"
        confirm.PerformClick()
        check (picked=[1n]) "Confirmation should add only the marked windows"
        for label in [Strings.TabMenu.addSelectedCount;Strings.TabMenu.createGroupCount] do
            let mutable merged = []
            let showMerge() =
                (SplitPanePicker() :> ISplitPanePicker).showForMerge(active,"Pick",tr label,
                    [(1n,"First","App");(2n,"Second","App")],fun hwnd -> merged <- merged@[hwnd])
                let rows = pickerRows()
                let button = rows.FindForm().Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
                             |> Seq.pick(function :? SettingsActionButton as b -> Some b | _ -> None)
                rows,button
            let rows,button = showMerge()
            check (button.Visible && not button.Enabled && button.Text=String.Format(tr label,0)) "Merge must begin with an empty selection and visible action"
            click rows (Dpi.scale 60) (height/2)
            check (merged.IsEmpty && button.Text=String.Format(tr label,1)) "First merge click must select without executing"
            let press key = typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(rows,[|box (KeyEventArgs(key))|]) |> ignore
            press Keys.Enter
            check (not button.Enabled && merged.IsEmpty) "Merge Enter must toggle the marked row"
            press Keys.Enter
            press Keys.Down
            press Keys.Enter
            check (button.Text=String.Format(tr label,2) && merged.IsEmpty) "Merge keyboard selection must accumulate before confirmation"
            press (Keys.Control ||| Keys.Enter)
            check (merged=[1n;2n]) "Merge Ctrl+Enter must submit the selected windows"
            merged <- []
            let rows,button = showMerge()
            click rows (Dpi.scale 60) (height/2)
            rows.FindForm().Close()
            check merged.IsEmpty "Cancelling merge must not create or change a group"
            let rows,button = showMerge()
            click rows (Dpi.scale 60) (height/2)
            button.PerformClick()
            check (merged=[1n]) "Merge confirmation must allow just one window"
        // The three actions share the same keyboard, filtering and confirmation contract.
        for label in [Strings.TabMenu.addSelectedCount;Strings.TabMenu.createGroupCount;Strings.TabMenu.closeSelectedCount] do
            let mutable submitted = []
            let mutable submissions = 0
            let picker = TabSearchForm(candidates,[],confirmText=(fun count -> String.Format(tr label,count)),
                                       pickMany=(fun ids -> submitted <- ids; submissions <- submissions+1))
            picker.Show()
            let rows = pickerRows()
            picker.Press(Keys.Control ||| Keys.Enter)
            check (submissions=0 && rows.FindForm().Visible) "Empty keyboard confirmation must leave every picker open"
            click rows (Dpi.scale 60) (height/2)
            picker.ChooseRow(1n)
            picker.Press(Keys.Enter)
            check (not(rows.RowSelection.Value rows.Roots.[0]) && submissions=0) "Click and Enter must toggle the same selection without executing"
            picker.Press(Keys.Enter)
            picker.ChooseRow(3n)
            picker.Press(Keys.Shift ||| Keys.Enter)
            check ([0..2] |> List.forall(fun i -> rows.RowSelection.Value rows.Roots.[i])) "Shift+Enter must select the visible range in every picker"
            picker.Query <- "6"
            check (picker.FooterNote=Some(String.Format(tr Strings.TabMenu.selectionHidden,3))) "Search must retain and disclose hidden selections for every action"
            picker.Press(Keys.Enter)
            picker.Query <- ""
            check ([0;1;2;5] |> List.forall(fun i -> rows.RowSelection.Value rows.Roots.[i])) "Clearing search must restore the same selection marks"
            picker.Query <- "no matching window"
            check (picker.Results.IsEmpty && picker.FooterNote=Some(String.Format(tr Strings.TabMenu.selectionHidden,4))) "Empty search results must preserve all selections"
            picker.Press(Keys.Enter)
            check (submissions=0) "Enter with no results must not submit hidden selections"
            picker.Press(Keys.Control ||| Keys.Enter)
            check (submitted=[1n;2n;3n;6n] && submissions=1) "Ctrl+Enter must submit hidden and visible selections exactly once"
            submitted <- []
            let single = TabSearchForm(candidates,[],confirmText=(fun count -> String.Format(tr label,count)),pickMany=(fun ids -> submitted <- ids))
            single.Show()
            single.ChooseRow(2n)
            single.Press(Keys.Enter)
            single.Press(Keys.Control ||| Keys.Enter)
            check (submitted=[2n]) "Every action must allow keyboard confirmation of one window"
            submitted <- []
            let cancel = TabSearchForm(candidates,[],confirmText=(fun count -> String.Format(tr label,count)),pickMany=(fun ids -> submitted <- ids))
            cancel.Show()
            cancel.Press(Keys.Enter)
            cancel.Query <- "no matching window"
            cancel.Press(Keys.Escape)
            check submitted.IsEmpty "Escape must cancel hidden selections for every action"
        picked <- []
        let closing = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids),confirmText=(fun n -> sprintf "Close (%d)" n),blocked=((=) 3n))
        closing.Show()
        let closeRows = pickerRows()
        let closeButton = closeRows.FindForm().Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
                          |> Seq.pick(function :? SettingsActionButton as b -> Some b | _ -> None)
        check (closeButton.Visible && not closeButton.Enabled && closeButton.Text="Close (0)") "Close picker must start with no selection and visible disabled confirmation"
        check (closeButton.Height=Dpi.scale 28 && closeButton.Top=(closeButton.Parent.ClientSize.Height-closeButton.Height)/2) "Close confirmation must retain compact height and stay vertically centered"
        check (closing.FooterNote.Value.Contains(tr Strings.TabMenu.click) && closing.FooterNote.Value.Contains("Shift+")) "Close picker must retain click and range hints"
        closing.Accept()
        check (picked.IsEmpty && closeRows.FindForm().Visible) "Enter must not close an unmarked window"
        click closeRows (Dpi.scale 60) (height/2)
        check (picked.IsEmpty && closeButton.Text="Close (1)") "First click must only select a close target"
        closing.SelectWindow(3n,Keys.Shift)
        check (closeButton.Text="Close (2)") "Range selection must exclude protected windows"
        closing.SelectWindow(3n,Keys.Shift)
        check (closeButton.Text="Close (0)" && not closeButton.Enabled) "Repeating a range across protected rows must clear all selectable rows"
        closing.SelectWindow(3n,Keys.Shift)
        check (closeButton.Text="Close (2)") "A cleared protected range must be selectable again"
        closing.ChooseRow(2n)
        closing.Press(Keys.Enter)
        check (picked.IsEmpty && closeButton.Text="Close (1)") "Enter must unmark the current window without closing"
        closing.Press(Keys.Enter)
        check (picked.IsEmpty && closeButton.Text="Close (2)") "Enter must mark the current window without submitting"
        closing.ChooseRow(3n)
        closing.Press(Keys.Enter)
        check (closeButton.Text="Close (2)") "Enter must not mark a protected window"
        closing.Query <- "6"
        check (closing.FooterNote=Some(String.Format(tr Strings.TabMenu.selectionHidden,2))) "Filtered-out selections must remain counted and disclosed"
        closing.SelectWindow(6n,Keys.Control)
        closing.Press(Keys.Control ||| Keys.Enter)
        check (picked=[1n;2n;6n]) "Close confirmation must include hidden selections and exclude protected windows"
        picked <- []
        let cancelled = TabSearchForm(candidates,[],pickMany=(fun ids -> picked <- ids),confirmText=string)
        cancelled.Show()
        cancelled.SelectWindow(1n,Keys.Control)
        cancelled.Press(Keys.Escape)
        check picked.IsEmpty "Escape must not submit close targets"
        use closable = new Form(Text="Close fixture")
        use refusing = new Form(Text="Unsaved fixture")
        use protectedWindow = new Form(Text="Pinned fixture")
        use stale = new Form(Text="Gone fixture")
        for form in [closable;refusing;protectedWindow;stale] do form.Show()
        refusing.FormClosing.Add(fun e -> e.Cancel <- true)
        PinnedTabs.set protectedWindow.Handle true
        let closeTargets = [closable;refusing;protectedWindow;stale] |> List.map(fun form -> form.Handle,form.Text,"fixture")
        (SplitPanePicker() :> IWindowClosePicker).show(active,closeTargets)
        let nativeRows = pickerRows()
        let nativeButton = nativeRows.FindForm().Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
                           |> Seq.pick(function :? SettingsActionButton as b -> Some b | _ -> None)
        for index in 0..3 do click nativeRows (Dpi.scale 60) (index*height+height/2)
        check (not closable.IsDisposed && not(nativeRows.RowSelection.Value nativeRows.Roots.[2])) "Close picker must defer closing and block pinned windows"
        stale.Dispose()
        nativeButton.PerformClick()
        pump 100
        check (closable.IsDisposed && not refusing.IsDisposed && not protectedWindow.IsDisposed) "Normal close must honor application cancellation and pinned protection"
        PinnedTabs.set protectedWindow.Handle false
        let search = TabSearchForm(entries,[active],settings=api)
        search.Show()
        pump 100
        note (search.HasWindows && search.Results |> List.exists(fun entry -> entry.hwnd=active))
             (sprintf "The window search did not list the window in front: %d windows given, %A listed under %A" entries.Length (search.Results |> List.map(fun entry -> entry.title)) search.Scope)
        note ((List.last search.Results).hwnd=active || search.Scope=GroupTabs) "The window in front is not listed last"
        search.Close()
        pump 100
        // The command line takes every command by its id.
        for command in Commands.all do
            note (CommandLine.parse [|"--command";command.id|]=RunCommand(command.id,None)) (sprintf "The command line does not take %s" command.id)
        for command in Commands.all |> List.filter(fun command -> command.listed) do
            note (CommandLine.listing().Contains command.id) (sprintf "--commands leaves out %s" command.id)

        helper.asyncInvoke(fun () -> for form in Seq.cast<Form> (List.ofSeq (Seq.cast<Form> Application.OpenForms)) do form.Close())
        pump 200
        printfn "Command palette walk: %d commands, %d actions, %d issues" Commands.all.Length page.entries.Length issues.Count
        for issue in issues do printfn "ISSUE: %s" issue
        check (issues.Count=0) (sprintf "The command palette walk found %d issues" issues.Count)
        printfn "PASS: every command run with a tab in front and with none, every action chosen, searched for and given a key, and the palette driven."
    finally
        Environment.CurrentDirectory <- original

TestInit.run main
