namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.IO
open System.Text.RegularExpressions
open System.Windows.Forms
open Bemo.Win32.Forms
open Bemo.Json

/// One field of an edit dialog; the settings UI builds the controls.
type EditField =
    | TextField of caption:string * editor:IPropEditor
    | ChoiceField of caption:string * choices:string[] * selected:int ref

type IEditInfo =
    abstract member title : string
    abstract member fields : EditField list
    abstract member ok : unit -> unit

[<AllowNullLiteral>]
type IWorkspaceNode =
    inherit INode
    abstract member beginEdit : unit -> IEditInfo
    abstract member remove : unit -> unit
    abstract member removed: IEvent<unit>

type WorkspaceWindowTitleMatchType =
    | ExactMatch = 0
    | StartsWith = 1
    | EndsWith = 2
    | Contains = 3
    | RegEx = 4

module MatchTypeText =
    let label (value:WorkspaceWindowTitleMatchType) =
        match value with
        | WorkspaceWindowTitleMatchType.ExactMatch -> tr Strings.Workspaces.exactMatch
        | WorkspaceWindowTitleMatchType.StartsWith -> tr Strings.Workspaces.startsWith
        | WorkspaceWindowTitleMatchType.EndsWith -> tr Strings.Workspaces.endsWith
        | WorkspaceWindowTitleMatchType.Contains -> tr Strings.Workspaces.contains
        | WorkspaceWindowTitleMatchType.RegEx -> tr Strings.Workspaces.regularExpression
        | other -> string other

type WorkspaceWindow() as this = 
    inherit Dynamic()
    let removedEvent = Event<_>()
    let data = ModelObject()
    let mutable savedProcessPath = ""

    member this.name 
        with get() = data.get("name").cast<string>()
        and set(value) = data.set("name", value)

    member _.processPath with get() = savedProcessPath and set(value) = savedProcessPath <- value

    member val appId = "" with get,set
    member this.launchKey = if this.appId="" then this.processPath else this.appId
    member this.launchItem = { WindowLaunch.item this.processPath with appId=this.appId }

    member this.title 
        with get() = data.get("title").cast<string>()
        and set(value) = data.set("title", value)

    member this.matchType 
        with get() = data.get("matchType").cast<WorkspaceWindowTitleMatchType>()
        and set(value) = data.set("matchType", value)

    member this.zorder 
        with get() = data.get("zorder").cast<int>()
        and set(value) = data.set("zorder", value)

    member this.children = List2<Dynamic>()
    interface IWorkspaceNode with
        member x.showSettings = true
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this.name
            let titleEditor = TextEditor() :> IPropEditor
            titleEditor.value <- this.title
            let matchTypes = [| WorkspaceWindowTitleMatchType.ExactMatch; WorkspaceWindowTitleMatchType.StartsWith;
                               WorkspaceWindowTitleMatchType.EndsWith; WorkspaceWindowTitleMatchType.Contains;
                               WorkspaceWindowTitleMatchType.RegEx |]
            let matchTypeIndex = ref (Array.IndexOf(matchTypes,this.matchType))
            { new IEditInfo with
                member x.title = this.name
                member x.fields =
                    [ TextField(tr Strings.Common.name, nameEditor)
                      TextField(tr Strings.Common.title, titleEditor)
                      ChoiceField(tr Strings.Workspaces.matchMethod, matchTypes |> Array.map MatchTypeText.label, matchTypeIndex) ]
                member x.ok() =
                    let matchType = matchTypes.[max 0 matchTypeIndex.Value]
                    WindowTitleMatcher.compile (int matchType) (titleEditor.value.cast<string>()) |> ignore
                    this.name <- nameEditor.value.cast<string>()
                    this.title <- titleEditor.value.cast<string>()
                    this.matchType <- matchType
            }

    member this.serialize() =
        let obj = JObject()
        obj.setString("name", this.name)
        obj.setString("title", this.title)
        obj.setString("processPath", this.processPath)
        if this.appId<>"" then obj.setString("appId", this.appId)
        obj.setInt32("zorder", this.zorder)
        obj.setInt32("matchType", int32(this.matchType))
        obj

    static member deserialize(obj:JObject) =
        let window = WorkspaceWindow()
        window.name <- obj.getString("name").Value
        window.title <-  obj.getString("title").Value
        window.processPath <- WorkspaceData.text obj "processPath" ""
        window.appId <- WorkspaceData.text obj "appId" ""
        window.zorder <- obj.getInt32("zorder").Value
        window.matchType <- enum<WorkspaceWindowTitleMatchType>(obj.getInt32("matchType").Value)
        window
    
    
and 
    [<AllowNullLiteral>]
    WorkspaceGroup() as this =
    inherit Dynamic()
    [<DefaultValue>] val mutable name : string
    [<DefaultValue>] val mutable placement : OSWindowPlacement
    [<DefaultValue>] val mutable workspace : Workspace
    let mutable _windows  = System.Collections.Generic.List<Dynamic>()
    let removedEvent = Event<_>()
    member val independent = false with get,set
    member val tabLayout : GroupTabLayout option = None with get,set
    member val behavior : GroupBehavior = {topmost=false;autoHide=None} with get,set
    member val taskbarChoice : bool option = None with get,set
    member val split : SavedSplit option = None with get,set

    member this.addWindow(window) =
        _windows.Add(window)
        window.cast<IWorkspaceNode>().removed.Add <| fun()-> this.removeWindow(window)

    member this.removeWindow(window) =
        _windows.Remove(window).ignore
        // A group without windows restores nothing, so deleting its last window deletes it too.
        if _windows.Count=0 then removedEvent.Trigger()

    member this.windows = List2(_windows)
    member this.children = this.windows
    
    interface IWorkspaceNode with
        member x.showSettings = false
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this?name
            { new IEditInfo with
                member x.title = this?name
                member x.fields = [TextField(tr Strings.Common.name, nameEditor)]
                member x.ok() = this?name <- nameEditor.value.cast<string>()
            }
    
    member this.serialize() =
        let placementObj = WorkspaceData.writePlacement this.placement
        let windowObjects = this.children.map <| fun child -> child?serialize()
        let groupObj = JObject()
        if this.independent then groupObj.setBool("independent",true)
        groupObj.setString("name", this.name)
        groupObj.setObject("placement", placementObj)
        groupObj.setObjectArray("windows", windowObjects)
        this.tabLayout |> Option.iter(fun layout -> groupObj.["tabLayout"] <- WorkspaceData.writeTabLayout layout)
        if this.behavior.topmost then groupObj.setBool("alwaysOnTop",true)
        this.behavior.autoHide |> Option.iter(fun mode -> groupObj.setString("autoHideMode",mode))
        this.taskbarChoice |> Option.iter(fun enabled -> groupObj.setBool("combineIconsInTaskbar",enabled))
        this.split |> Option.iter(fun split -> groupObj.["split"] <- WorkspaceData.writeSplit split)
        groupObj

    static member deserialize(obj:JObject) =
        let group = WorkspaceGroup(
            name = obj.getString("name").Value,
            placement = WorkspaceData.placement (obj.getObject("placement").Value))
        group.independent <- obj.["independent"] <> null && obj.["independent"].Type=JTokenType.Boolean && obj.getBool("independent")=Some true
        let hide =
            match obj.["autoHideMode"] with
            | value when value<>null && value.Type=JTokenType.String ->
                obj.getString("autoHideMode") |> Option.filter(fun mode -> List.contains mode ["Never";"Maximized";"Always"])
            | _ -> None
        let pinned = obj.["alwaysOnTop"]
        group.behavior <- {topmost=pinned<>null && pinned.Type=JTokenType.Boolean && obj.getBool("alwaysOnTop")=Some true;autoHide=hide}
        match obj.["combineIconsInTaskbar"] with
        | value when value<>null && value.Type=JTokenType.Boolean -> group.taskbarChoice <- obj.getBool("combineIconsInTaskbar")
        | _ -> ()
        obj.getObjectArray("windows").Value.map(WorkspaceWindow.deserialize).iter(group.addWindow)
        match obj.["tabLayout"] with
        | :? JObject as layout -> group.tabLayout <- Some(WorkspaceData.tabLayout layout)
        | _ -> ()
        match obj.["split"] with
        | :? JObject as split -> group.split <- (try Some(WorkspaceData.split split) with _ -> None)
        | _ -> ()
        group


and 
    [<AllowNullLiteral>]
    Workspace() as this =
    inherit Dynamic()
    let removedEvent = Event<_>()
    [<DefaultValue>] val mutable name : string
    let mutable _groups  = System.Collections.Generic.List<Dynamic>()
    
    member this.addGroup(group:Dynamic) =
        (group :?> WorkspaceGroup).workspace <- this
        group.cast<IWorkspaceNode>().removed.Add <| fun()-> this.removeGroup(group)
        _groups.Add(group)

    member this.removeGroup(group) =
        _groups.Remove(group).ignore

    member this.groups = List2(_groups)
    member this.children = this.groups

    interface IWorkspaceNode with
        member x.showSettings = false
        member x.remove() =
            removedEvent.Trigger()
        member x.removed = removedEvent.Publish
        member x.beginEdit() =
            let nameEditor = TextEditor() :> IPropEditor
            nameEditor.value <- this?name
            { new IEditInfo with
                member x.title = this?name
                member x.fields = [TextField(tr Strings.Common.name, nameEditor)]
                member x.ok() = this?name <- nameEditor.value.cast<string>()
            }

    member this.serialize() =
        let layoutObj = JObject()
        layoutObj.setString("name", this.name)
        layoutObj.setObjectArray("groups", this.children.map <| fun child-> child?serialize())
        layoutObj

    static member deserialize(obj:JObject) =
        let groups = obj.getObjectArray("groups").Value.map(WorkspaceGroup.deserialize)
        let ws = Workspace(
            name = obj.getString("name").Value
        )
        groups.iter(ws.addGroup)
        ws

/// Titles are restore criteria, not launch arguments. Preserve repeated apps in tab order.
module WorkspaceGroupLaunch =
    let private groupName (group:WorkspaceGroup) = group.workspace.name+" · "+group.name

    let recipe (group:WorkspaceGroup) =
        let items = group.windows.list |> List.map(fun saved ->
            (saved :?> WorkspaceWindow).launchItem)
        {id=Guid.NewGuid().ToString("N");name=groupName group;items=items}

    let save (group:WorkspaceGroup) =
        let items = group.windows.list |> List.map(fun saved ->
            let window = saved :?> WorkspaceWindow
            window.launchItem,window.title)
        GroupTemplates.saveNew (Some (groupName group)) items

    let launch group =
        Services.get<WindowLaunchTracker>().Open(recipe group)

type WindowResolver(?windows:List2<IntPtr * string * string>, ?candidates:Set<IntPtr>, ?excluded:Set<IntPtr>, ?singleGroup:bool, ?afterLaunch:bool, ?hostedId:IntPtr -> string) =
    let singleGroup = defaultArg singleGroup false
    let afterLaunch = defaultArg afterLaunch false
    let excluded = defaultArg excluded Set.empty
    let hostedId = defaultArg hostedId AppIcons.GetHostedAppId
    let identities = Dictionary<IntPtr,string>()
    let matchesIdentity (window:WorkspaceWindow) hwnd =
        if window.appId="" then true else
        if not (identities.ContainsKey hwnd) then identities.[hwnd] <- hostedId hwnd
        String.Equals(window.appId,identities.[hwnd],StringComparison.OrdinalIgnoreCase)
    let mutable remaining =
        match windows with
        | Some windows -> windows
        | None ->
            let os = OS()
            Services.program.appWindows.where(fun hwnd -> not(excluded.Contains hwnd) && (candidates |> Option.forall(Set.contains hwnd))).choose(fun hwnd ->
                try
                    let window = os.windowFromHwnd(hwnd)
                    let title = window.text
                    let path = try window.pid.processPath with _ -> ""
                    Some(hwnd,title,path)
                with _ -> None)

    /// Without samePath any window with the title matches, e.g. an app updated into a new folder.
    member _.resolve(windowInfo:WorkspaceWindow,samePath) =
        let isMatch = WindowTitleMatcher.compile (int windowInfo.matchType) windowInfo.title
        let matched = remaining.tryFind(fun (hwnd,title,path) ->
            (samePath || not singleGroup) &&
            (not samePath || String.IsNullOrEmpty windowInfo.processPath ||
             String.Equals(windowInfo.processPath,path,StringComparison.OrdinalIgnoreCase)) && isMatch title && matchesIdentity windowInfo hwnd)
        matched.map(fun (hwnd,_,_) ->
            remaining <- remaining.where(fun (candidate,_,_) -> candidate<>hwnd)
            hwnd)

    /// Ignores the title, so an editor or browser showing another document still matches.
    /// The same path wins over the same exe name, then the most similar title, then list order.
    member _.resolveApp(windowInfo:WorkspaceWindow) =
        let saved = windowInfo.processPath
        if String.IsNullOrEmpty saved || (singleGroup && not afterLaunch) then None else
        let exeName (path:string) = try Path.GetFileName(path) with _ -> ""
        let savedExe = exeName saved
        let samePrefix (title:string) =
            let savedTitle = if isNull windowInfo.title then "" else windowInfo.title
            let title = if isNull title then "" else title
            let limit = min savedTitle.Length title.Length
            let mutable i = 0
            while i < limit && savedTitle.[i] = title.[i] do i <- i+1
            i
        let rank (hwnd,title,path:string) =
            if not (matchesIdentity windowInfo hwnd) then None else
            if String.Equals(saved,path,StringComparison.OrdinalIgnoreCase) then Some(0,-samePrefix title)
            elif not singleGroup && savedExe<>"" && String.Equals(savedExe,exeName path,StringComparison.OrdinalIgnoreCase) then Some(1,-samePrefix title)
            else None
        let candidates = remaining.choose(fun window -> rank window |> Option.map(fun r -> r,window))
        if candidates.isEmpty then None else
        let _,(hwnd,_,_) = (candidates.sortBy fst).head
        remaining <- remaining.where(fun (candidate,_,_) -> candidate<>hwnd)
        Some hwnd

/// Why a saved window was not found, as the restore log and notice say it.
type MissingReason =
    /// Saved without the path of its app.
    | UnknownApp
    /// A Store app, which cannot be started by its path.
    | StoreApp
    /// Its app is open, but every window of it went to another saved window or none was there.
    | NoWindowLeft
    /// Its app was started, but showed no window in time.
    | NoWindowAfterStart
    | StartFailed of string
    /// The app's file is no longer there.
    | AppGone
    /// Its app is not running and was not started.
    | NotRunning

/// The saved list is tab order; z-order only determines which restored window sits on top.
module WorkspaceRestore =
    type private Slot =
        | Unmatched of Dynamic
        | Matched of WorkspaceWindow * IntPtr
        | Failed

    /// Every saved window first claims a window of its own app, anywhere in the workspace, so
    /// the title-only fallback cannot take the window of another saved app with the same title.
    /// Only after every title pass does a window whose title changed take any window of its app.
    let resolve (resolver:WindowResolver) (groups:List2<'group * List2<Dynamic>>) missing failed =
        let pass find slot =
            match slot with
            | Unmatched item ->
                try
                    let window = item :?> WorkspaceWindow
                    match find window with
                    | Some hwnd -> Matched(window,hwnd)
                    | None -> slot
                with ex -> failed ex; Failed
            | _ -> slot
        let passAll find (groups:List2<'group * List2<Slot>>) = groups.map(fun (group,slots) -> group,slots.map(pass find))
        groups.map(fun (group,windows) -> group,windows.map Unmatched)
        |> passAll (fun window -> resolver.resolve(window,true))
        |> passAll (fun window -> resolver.resolve(window,false))
        |> passAll resolver.resolveApp
        |> fun resolved -> resolved.map(fun (group,slots) ->
            group,slots.choose(function
                | Matched(window,hwnd) -> Some(window,hwnd)
                | Unmatched item -> missing item; None
                | Failed -> None))

    let zorder (windows:List2<WorkspaceWindow * IntPtr>) =
        windows.sortBy(fun (window,_) -> window.zorder).map snd

    /// Store apps run inside ApplicationFrameHost, which cannot start them by its path.
    let isStoreHost (path:string) =
        String.Equals(Path.GetFileName path,"ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)

    /// A saved window as the result names it: its app and its full title.
    let describe (item:Dynamic) =
        match item with
        | :? WorkspaceWindow as window -> window.name,(if isNull window.title then "" else window.title.Trim())
        | _ -> string item,""

    /// The apps worth starting for windows that were not found: one per path, only when none of
    /// its windows is open (a running app is asked for nothing), the file exists and it can be
    /// started by its path, which Store apps behind ApplicationFrameHost cannot.
    let launchable (openPaths:string seq) (exists:string -> bool) (paths:string seq) =
        let running = HashSet<string>(openPaths,StringComparer.OrdinalIgnoreCase)
        paths
        |> Seq.filter(fun path ->
            not(String.IsNullOrEmpty path) && not(running.Contains path) &&
            not(isStoreHost path) && exists path)
        |> Seq.distinctBy(fun path -> path.ToUpperInvariant())
        |> List.ofSeq

    /// A shared host path can represent several independently launchable apps.
    let launchTargets openApps (pending:WorkspaceWindow list) =
        let keys = pending |> List.map(fun window -> window.launchKey)
        let packages = pending |> List.choose(fun window -> if window.appId="" then None else Some window.appId) |> Set.ofList
        launchable openApps (fun key -> packages.Contains key || File.Exists key) keys

    /// Why a saved window was not found, in the order `launchable` decides whether to start its
    /// app: `launches` are the apps started, each with the error when it would not start.
    let whyMissing (openPaths:string seq) (exists:string -> bool) (launches:(string*string option) list) (path:string) =
        let same (other:string) = String.Equals(other,path,StringComparison.OrdinalIgnoreCase)
        if String.IsNullOrEmpty path then UnknownApp
        else
            match launches |> List.tryFind(fst >> same) with
            | Some(_,Some error) -> StartFailed error
            | launched ->
                if isStoreHost path then StoreApp
                elif openPaths |> Seq.exists same then NoWindowLeft
                elif launched.IsSome then NoWindowAfterStart
                elif not(exists path) then AppGone
                else NotRunning

    let reasonText = function
        | UnknownApp -> tr Strings.Notices.unknownApp
        | StoreApp -> tr Strings.Notices.storeApp
        | NoWindowLeft -> tr Strings.Notices.noWindowLeft
        | NoWindowAfterStart -> tr Strings.Notices.noWindowAfterStart
        | StartFailed error -> tr (Strings.Notices.startFailed error)
        | AppGone -> tr Strings.Notices.appGone
        | NotRunning -> tr Strings.Notices.notRunning

    /// Apps started once that opened fewer windows than were saved, as most do: started again
    /// once for each window still missing. Only apps that started and run now; an app that
    /// restores its own windows found them all on the first start.
    let startAgain (openPaths:string seq) (launches:(string*string option) list) (paths:string list) =
        let same (path:string) (other:string) = String.Equals(other,path,StringComparison.OrdinalIgnoreCase)
        paths |> List.filter(fun path ->
            not(String.IsNullOrEmpty path) &&
            launches |> List.exists(fun (started,error) -> same path started && error.IsNone) &&
            openPaths |> Seq.exists(same path))

/// What a restore did, for the result shown afterwards. Missing and failed windows are
/// (app, title or error) pairs; a failure that concerns no single window has no app.
type WorkspaceRestoreResult = {
    workspace:string
    restored:int
    missing:(string*string) list
    failed:(string*string) list
    /// The windows not found, with their saved group, for another try once their apps run.
    pending:(Dynamic*WorkspaceWindow) list
    /// Where each saved group went, so another try adds to the same group.
    groups:(Dynamic*IGroup) list
    /// The window found for each saved window so far, so a split whose panes arrive over
    /// several tries, one open and one started, is rebuilt once they are all there.
    placed:(Dynamic*IntPtr*GroupInfo option) list
    /// A single-group retry may only claim windows that appeared after its last attempt.
    priorWindows:Set<IntPtr> option
    /// Apps of windows not found that are not running and can be started.
    launchable:string list
    /// The windows restored, as (app, title) pairs.
    windows:(string*string) list
    /// The apps with a window open when the try ended, to say why a window was not found.
    openApps:string list
    /// The apps started before this try, each with the error when it would not start.
    launches:(string*string option) list }
    with
    static member Of(workspace,restored,missing,failed) =
        { workspace=workspace; restored=restored; missing=missing; failed=failed; pending=[]; groups=[]; placed=[]; launchable=[]
          windows=[]; openApps=[]; launches=[]; priorWindows=None }
    /// Desktop membership is optimistic. Read each strip on its STA after queued
    /// transfers and layout changes, without blocking the main message loop.
    member result.confirm(complete:WorkspaceRestoreResult -> unit) =
        if result.placed.IsEmpty then complete result else
        let timer = new Timer(Interval=50)
        let clock = Diagnostics.Stopwatch.StartNew()
        let groups = result.placed |> List.choose(fun (_,_,target) -> target) |> List.distinct
        let waiting = HashSet<GroupInfo>()
        let replies = Dictionary<GroupInfo,Set<IntPtr>>()
        let settled = HashSet<GroupInfo>()
        let independent = result.placed |> List.filter(fun (_,_,target) -> target.IsNone)
        let mutable lastProgress = 0L
        let mutable nextSample = 0L
        let mutable finished = false
        let check() =
            // One delayed transfer must not erase all the tabs already on the strip.
            let sample = clock.ElapsedMilliseconds>=nextSample
            if sample then nextSample <- clock.ElapsedMilliseconds+250L
            for info in groups do
                if not (GroupPlacement.live info) then
                    replies.[info] <- Set.empty
                    settled.Add info |> ignore
                elif not (settled.Contains info || waiting.Contains info) && (sample || not info.hasPendingAdds) then
                    // An early snapshot never replaces the final read queued after layout.
                    let finalRead = not info.hasPendingAdds
                    let requested = GroupPlacement.readMembers info (fun members ->
                        if not finished then
                            waiting.Remove info |> ignore
                            let previous = match replies.TryGetValue info with true,old -> old.Count | _ -> 0
                            if members.Count>previous then lastProgress <- clock.ElapsedMilliseconds
                            if finalRead && not info.hasPendingAdds then settled.Add info |> ignore
                            replies.[info] <- members)
                    if requested then waiting.Add info |> ignore
            let detached (_,hwnd,_) =
                not (Services.desktop.groups.list |> List.exists(fun group -> group.windows.contains((=) hwnd)))
            let elapsed = clock.ElapsedMilliseconds
            let timedOut = elapsed-lastProgress>=5000L || elapsed>=20000L
            if timedOut || (settled.Count=groups.Length && List.forall detached independent) then
                finished <- true
                timer.Stop()
                timer.Dispose()
                let confirmed ((_,hwnd,target) as entry) =
                    WinUserApi.IsWindow hwnd &&
                    match target with
                    | None -> WorkspaceUngrouped.contains hwnd && detached entry
                    | Some info ->
                        match replies.TryGetValue info with
                        | true,members -> GroupPlacement.live info && members.Contains hwnd && (info :> IGroup).windows.contains((=) hwnd)
                        | _ -> false
                let placed,failed = result.placed |> List.partition confirmed
                if DebugLog.enabled then
                    DebugLog.writef "Workspace confirmation: elapsed=%dms groups=%d settled=%d timedOut=%b restored=%d failed=%d"
                        elapsed groups.Length settled.Count timedOut placed.Length failed.Length
                let windows = placed |> List.map(fun (saved,_,_) -> WorkspaceRestore.describe saved)
                let errors = failed |> List.map(fun (saved,_,_) -> fst (WorkspaceRestore.describe saved),tr Strings.Workspaces.attachmentFailed)
                complete {result with restored=placed.Length;placed=placed;windows=windows;failed=result.failed@errors}
        timer.Tick.Add(fun _ -> check())
        timer.Start()
        check()
    /// A second try after starting apps: everything restored so far counts, what is still
    /// missing is what the second try did not find, and apps that would not start count as failed.
    member first.Then(second:WorkspaceRestoreResult,launchFailures:(string*string) list) =
        let failure (path:string) =
            launchFailures |> List.tryFind(fun (app,_) -> String.Equals(app,Path.GetFileName path,StringComparison.OrdinalIgnoreCase)) |> Option.map snd
        // Keep package IDs for retry matching, but use the same label as the
        // missing window so the result lists each launch failure only once.
        let label (key,error) =
            let name = first.pending |> List.tryPick(fun (_,window) ->
                if window.appId<>"" && String.Equals(window.appId,key,StringComparison.OrdinalIgnoreCase)
                then Some window.name else None)
            defaultArg name key,error
        { second with restored=first.restored+second.restored; failed=first.failed@(List.map label launchFailures)@second.failed
                      windows=first.windows@second.windows
                      launches=first.launches@(first.launchable |> List.map(fun path -> path,failure path)) }
    /// The windows not found, as (app, title, reason).
    member result.notFound(exists:string -> bool) =
        result.pending |> List.map(fun (_,window) ->
            let app,title = WorkspaceRestore.describe window
            app,title,WorkspaceRestore.whyMissing result.openApps (fun path -> window.appId<>"" || exists path) result.launches window.launchKey)
    /// The notice's list, in the message's order: a note of the apps restored, with how many
    /// windows of each, then each window left out, by its title with its app and why under
    /// it, and each failure. The notice cuts the entries to its height itself.
    member result.noticeLines(exists:string -> bool) =
        let named (app:string) (detail:string) =
            if String.IsNullOrEmpty app then Entry(detail,"")
            else Entry(app,detail)
        let notFound = result.notFound exists
        // An app that would not start is said once, with its windows.
        let explained = notFound |> List.choose(function app,_,StartFailed error -> Some(app.ToLowerInvariant(),error) | _ -> None)
        let left =
            (notFound |> List.map(fun (app,title,why) ->
                let reason = WorkspaceRestore.reasonText why
                if String.IsNullOrEmpty title then named app reason
                elif String.IsNullOrEmpty app then Entry(title,reason)
                else Entry(title,app+" · "+reason)))
            @ (result.failed |> List.filter(fun (app,error) -> not(List.contains (app.ToLowerInvariant(),error) explained))
                             |> List.map(fun (app,error) -> named app error))
        let restored =
            result.windows |> List.countBy(fun (app,_) -> app.ToLowerInvariant())
            |> List.map(fun (app,count) -> if count=1 then app else sprintf "%s ×%d" app count)
        (if restored.IsEmpty then [] else [Note(tr (Strings.Notices.restoredApps (String.concat ", " restored)))]) @ left

/// Workspace models from the settings page and commands run on the same STA
/// as discovery. Share its outstanding launches, including concurrent templates.
module WorkspaceLaunch =
    let start session (result:WorkspaceRestoreResult) complete =
        let items = result.pending |> List.map(fun (_,window) -> window.launchKey,window.launchItem) |> Map.ofList
        Services.get<WindowLaunchTracker>().LaunchMissingItems(result.launchable |> List.map(fun key -> items.[key]),session,complete)

type IWorkspaceModel =
    abstract member list : List2<Workspace>
    abstract member create : string -> unit
    abstract member restore : int
    abstract member update : int * Workspace -> unit
    abstract member delete : int -> unit
      
type WorkspaceModel() as this =
    inherit Dynamic()
    let os = OS()
    let workspaceAddedEvt = Event<_>()
    let selectedChangedEvt = Event<_>()
    let canRestoreChangedEvt = Event<_>()
    let _workspaces = System.Collections.Generic.List<Workspace>()
    let mutable _selected = null : obj
    let mutable loading = false
    let mutable creating = false
    let mutable readOnly = false
    let mutable recovery : JToken option = None
    /// Each group's tab layout and split as last read from its thread, by group token, so the
    /// session can be written at exit without waiting on the groups. The split names its windows
    /// by handle: by their places in the list read then, it named the wrong windows once a tab
    /// had closed or moved since.
    let layouts = Dictionary<int,GroupTabLayout option * GroupBehavior * (bool * Rect * (IntPtr * SavedPane) list) option>()
    /// A shortcut saves through a model of its own, so an open Settings page reads the list again.
    static let savedEvt = Event<WorkspaceModel>()
    // Settings and shortcut commands create separate models on the same main STA.
    static let mutable restoring = false
    static let restoreChangedEvt = Event<unit>()

    do
        Observable.init(this)

    /// The saved workspaces changed; the model that wrote them is given.
    static member saved = savedEvt.Publish
    static member restoreChanged = restoreChangedEvt.Publish
    static member beginRestore(action:(unit -> unit) -> unit) =
        if not restoring then
            restoring <- true
            let mutable finished = false
            let finish() =
                if not finished then
                    finished <- true
                    restoring <- false
                    restoreChangedEvt.Trigger()
            try
                restoreChangedEvt.Trigger()
                action finish
            with _ ->
                finish()
                reraise()

    member this.workspaces =  _workspaces.list
    member _.isReadOnly = readOnly
    member this.workspaceAdded = workspaceAddedEvt.Publish

    member this.selected
        with get() = _selected
        and set(value) =
            _selected <- value
            selectedChangedEvt.Trigger(value)
            canRestoreChangedEvt.Trigger(this.canRestore)

    member this.selectedChanged = selectedChangedEvt.Publish

    member private this.newWorkspaceName() =
        // Continue the sequence after a language change without renaming saved workspaces.
        let prefixes = Localization.all Strings.Workspaces.workspace |> List.map(fun name -> name+" ")
        let number (workspace:Workspace) =
            prefixes |> List.tryPick(fun prefix ->
                if workspace.name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) then
                    workspace.name.Substring(prefix.Length).tryToInt()
                else None)
        let last = this.workspaces.choose(number).maxBy 0 id
        let rec unused index =
            let name = sprintf "%s %d" (Localization.plain Strings.Workspaces.workspace) index
            if this.workspaces.list |> List.exists(fun w -> String.Equals(w.name,name,StringComparison.OrdinalIgnoreCase)) then
                unused (index+1L)
            else name
        unused (int64 last+1L)

    /// The groups as they are. Their tab layouts and splits are read on their own threads
    /// unless `fromCache`, which takes what was last read, for a save that cannot wait.
    member private this.createWorkspace(fromCache:bool, includeIndependent:bool, complete:Workspace -> unit) =
        let zorder = os.windowZorders
        let capture hwnd z =
            let window = os.windowFromHwnd(hwnd)
            let path = window.pid.processPath
            let id = if WindowsAppsIcon.matches path then (GroupTemplates.capture path hwnd).appId else ""
            WorkspaceWindow(name=window.pid.exeName,title=window.text,processPath=path,appId=id,
                            zorder=z,matchType=WorkspaceWindowTitleMatchType.ExactMatch)
        let desktopGroups = Services.desktop.groups
        let groups = desktopGroups.where(fun group -> not group.windows.isEmpty).enumerate.map <| fun (i, group) ->
            let windowsInZorder = group.windows.sortBy(zorder.find)
            let innerZorder = Map2(windowsInZorder.enumerate.map(fun(innerZorder, hwnd) -> hwnd, innerZorder))
            let wsGroup = WorkspaceGroup(
                name = Localization.plain (Strings.AppRules.newGroup (i + 1)),
                taskbarChoice = (group :?> GroupInfo).taskbarChoice,
                placement = (
                    let hwnd = windowsInZorder.head
                    os.windowFromHwnd(hwnd).placement)
            )
            group.windows.enumerate.iter <| fun (j, hwnd) ->
                wsGroup.addWindow(capture hwnd (innerZorder.find(hwnd)))
            // The split names its windows by their place in the list just saved.
            let indexOf = Map2(group.windows.enumerate.map(fun (j,hwnd) -> hwnd,j))
            let toSaved (parked:bool,frame:Rect,panes:(IntPtr * SavedPane) list) =
                let panes = panes |> List.choose(fun (hwnd,pane) -> indexOf.tryFind hwnd |> Option.map(fun index -> index,pane))
                if panes.Length>=2 then Some {parked=parked;frame=frame;panes=panes} else None
            group :?> GroupInfo,wsGroup,toSaved

        let ws = Workspace(
            name = this.newWorkspaceName()
        )

        let independent =
            if includeIndependent then
                let grouped = desktopGroups.collect(fun group -> group.windows).list |> Set.ofList
                Services.program.appWindows.list |> List.choose(fun hwnd ->
                    if grouped.Contains hwnd then None
                    else
                        try
                            let window = capture hwnd 0
                            let saved = WorkspaceGroup(name=window.name,placement=os.windowFromHwnd(hwnd).placement,independent=true)
                            saved.addWindow(window)
                            Some saved
                        with _ -> None)
            else []
        let finish ws =
            independent |> List.iter(fun group -> (ws:Workspace).addGroup(group))
            complete ws
        let mutable remaining = groups.count
        if remaining=0 then finish ws
        elif fromCache then
            groups.iter(fun (info,saved,toSaved) ->
                match layouts.TryGetValue info.group.groupToken with
                | true,(layout,behavior,split) ->
                    saved.behavior <- behavior
                    saved.tabLayout <- layout
                    saved.split <- split |> Option.bind toSaved
                | _ -> ()
                ws.addGroup(saved))
            finish ws
        else
            // Group STAs read their own layout; saving never blocks them from reading settings.
            groups.iter(fun (info,saved,toSaved) ->
                info.captureLayout(fun captured ->
                    captured |> Option.iter(fun (layout,behavior,_,split) ->
                        saved.behavior <- behavior
                        saved.tabLayout <- Some layout
                        saved.split <- split |> Option.bind toSaved
                        layouts.[info.group.groupToken] <- (saved.tabLayout,behavior,split))
                    remaining <- remaining-1
                    if remaining=0 then
                        groups.iter(fun (_,group,_) -> ws.addGroup(group))
                        finish ws))

    /// Restores saved groups of windows; a group already restored into (by an earlier try)
    /// takes the windows found now.
    member private this.restoreInto(name:string, saved:List2<Dynamic * List2<Dynamic>>, existing:(Dynamic*IGroup) list, placedBefore:(Dynamic*IntPtr*GroupInfo option) list, ?priorWindows:Set<IntPtr>, ?afterLaunch:bool, ?session:bool, ?candidates:Set<IntPtr>) =
        let excluded = Set.union (defaultArg priorWindows Set.empty) (placedBefore |> List.map(fun (_,hwnd,_) -> hwnd) |> Set.ofList)
        let resolver = WindowResolver(excluded=excluded,?candidates=candidates,singleGroup=priorWindows.IsSome,?afterLaunch=afterLaunch)
        // Reserve exact sibling matches before applying a selected group's broader title rules.
        if priorWindows.IsSome && not (defaultArg afterLaunch false) then
            let selected = fst saved.head :?> WorkspaceGroup
            if not (isNull selected.workspace) then
                for sibling in selected.workspace.groups.list do
                    if not (obj.ReferenceEquals(sibling,selected)) then
                        for item in (sibling :?> WorkspaceGroup).windows.list do
                            let window = item :?> WorkspaceWindow
                            if window.matchType=WorkspaceWindowTitleMatchType.ExactMatch then
                                resolver.resolve(window,true) |> ignore
        let errors = ResizeArray<string*string>()
        let mutable restored = 0
        let restoredWindows = ResizeArray<string*string>()
        let placedAll = ResizeArray<_>(placedBefore)
        let missing = ResizeArray<string*string>()
        let notFound = HashSet<obj>(HashIdentity.Reference)
        let lost (item:Dynamic) =
            notFound.Add(item) |> ignore
            missing.Add(WorkspaceRestore.describe item)
        let used = ResizeArray<Dynamic*IGroup>(existing |> List.filter(fun (_,group) ->
            let info = group :?> GroupInfo
            not info.isExited && not info.isRetiring))
        TemporaryState.run Services.program.suspendTabMonitoring Services.program.resumeTabMonitoring (fun () ->
            let owners = Map2(Services.desktop.groups.collect(fun group -> group.windows.map(fun hwnd -> hwnd,group)))
            let groups = WorkspaceRestore.resolve resolver saved lost (fun ex -> errors.Add("",ex.Message))
            groups.iter(fun (groupInfo:Dynamic,resolved) ->
                // Never split an unrelated live group to satisfy a partial match.
                let resolved =
                    // On retry the resolver already excludes every pre-existing HWND.
                    if priorWindows.IsNone || defaultArg afterLaunch false then resolved else
                    let matched = resolved.list |> List.map snd |> Set.ofList
                    resolved.where(fun (item,hwnd) ->
                        match owners.tryFind hwnd with
                        | Some owner when not (owner.windows.list |> List.forall matched.Contains) -> lost item; false
                        | _ -> true)
                if not resolved.isEmpty then
                    let mutable destination = used |> Seq.tryFind(fun (each,_) -> obj.ReferenceEquals(each,groupInfo)) |> Option.map snd
                    let successful = ResizeArray<WorkspaceWindow * IntPtr>()
                    let monitors = Mon.all.map(fun mon -> mon.displayRect,mon.workRect).list
                    resolved.iter(fun (saved,hwnd) ->
                        try
                            let window = os.windowFromHwnd(hwnd)
                            if window.isWindow then
                                // Complete native placement before detaching from the old group.
                                WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_RESTORE) |> ignore
                                // Kept on screen by its visible frame: the window frame sticks out of the
                                // work area by its invisible border, which pulled every edge window in.
                                window.setPlacement(WorkspaceData.fitPlacementOf monitors window.bounds window.visibleBounds (groupInfo?placement))
                                let savedGroup = groupInfo :?> WorkspaceGroup
                                if destination.IsNone && not savedGroup.independent then
                                    let combined = savedGroup.taskbarChoice |> Option.defaultWith(fun () -> Services.settings.getValue("combineIconsInTaskbar").cast<bool>())
                                    let next = Services.desktop.createGroup(combined) :?> GroupInfo
                                    next.isTaskbarChosen <- savedGroup.taskbarChoice.IsSome
                                    if not (defaultArg session false) then next.group.isManual <- true
                                    next.invokeGroup(fun () ->
                                        savedGroup.tabLayout |> Option.iter next.group.applyTabLayout
                                        next.group.applyBehavior savedGroup.behavior)
                                    destination <- Some next
                                    used.Add(groupInfo,next)
                                match destination,owners.tryFind hwnd with
                                | None,owner ->
                                    WorkspaceUngrouped.mark hwnd
                                    owner |> Option.iter(fun group -> group.removeWindow hwnd)
                                | Some target,owner -> GroupPlacement.transfer target owner hwnd
                                successful.Add(saved,hwnd)
                                restored <- restored+1
                                restoredWindows.Add(WorkspaceRestore.describe saved)
                            else lost saved
                        with ex -> errors.Add(fst (WorkspaceRestore.describe saved),ex.Message))
                    try os.setZorder(WorkspaceRestore.zorder (List2(successful))) with ex -> errors.Add("",ex.Message)
                    // The split comes back among the windows found, those of an earlier try too,
                    // once they are all in the group, its frame kept on screen on its own: the
                    // placement's correction allows for a window frame that sticks out by its
                    // invisible border, which a visible frame does not.
                    let windows = (groupInfo?windows : List2<Dynamic>).list
                    let found = successful |> Seq.map(fun (saved,hwnd) -> saved :> Dynamic,hwnd) |> List.ofSeq
                    let target = destination |> Option.map(fun group -> group :?> GroupInfo)
                    placedAll.AddRange(found |> List.map(fun (saved,hwnd) -> saved,hwnd,target))
                    let present =
                        (placedBefore |> List.choose(fun (saved,hwnd,owner) -> if owner=target then Some(saved,hwnd) else None)) @ found
                    match destination with
                    | Some group when present.Length>=2 ->
                        let byIndex =
                            present |> List.choose(fun (saved,hwnd) ->
                                windows |> List.tryFindIndex(fun item -> obj.ReferenceEquals(item,saved)) |> Option.map(fun index -> index,hwnd))
                            |> Map.ofList
                        let order = byIndex |> Map.toList |> List.map snd
                        let layout =
                            (groupInfo :?> WorkspaceGroup).split |> Option.map(fun split ->
                                let panes = split.panes |> List.choose(fun (index,pane) -> byIndex.TryFind index |> Option.map(fun hwnd -> hwnd,pane))
                                SplitPersistence.rebuildAll panes,WorkspaceData.fitRect (Mon.all.map(fun mon -> mon.workRect).list) split.frame)
                        let info = group :?> GroupInfo
                        info.afterPendingAdds(fun () ->
                            info.group.run(SetTabOrder order)
                            layout |> Option.iter(fun (splits,frame) -> info.group.restoreLayouts(splits,frame)))
                    | _ -> ()))
        let pending =
            saved.list |> List.collect(fun (groupInfo,windows) ->
                windows.list |> List.choose(fun item ->
                    match item with
                    | :? WorkspaceWindow as window when notFound.Contains(item) -> Some(groupInfo,window)
                    | _ -> None))
        let openWindows = Services.program.appWindows
        let openPaths = openWindows.list |> List.collect(fun hwnd ->
            try
                let path = os.windowFromHwnd(hwnd).pid.processPath
                if WindowsAppsIcon.matches path then
                    match AppIcons.GetHostedAppId hwnd with null | "" -> [path] | id -> [path;id]
                else [path]
            with _ -> [])
        { workspace=name; restored=restored; missing=List.ofSeq missing; failed=List.ofSeq errors; pending=pending
          groups=List.ofSeq used
          placed=List.ofSeq placedAll
          priorWindows=priorWindows |> Option.map(fun earlier -> Set.union earlier (Set.ofList openWindows.list))
          launchable=WorkspaceRestore.launchTargets (if priorWindows.IsSome then [] else openPaths) (List.map snd pending)
          windows=List.ofSeq restoredWindows; openApps=openPaths; launches=[] }

    member private this.restoreWorkspace(workspace:Workspace, ?session:bool) =
        this.restoreInto(workspace.name,workspace.children.map(fun groupInfo -> groupInfo,(groupInfo?windows : List2<Dynamic>)),[],[],?session=session)

    /// Tries the windows an earlier restore did not find again, after their apps have started.
    member this.retry(result:WorkspaceRestoreResult, ?session:bool, ?candidates:Set<IntPtr>) =
        let saved = result.pending |> List.groupBy fst |> List.map(fun (groupInfo,windows) -> groupInfo,List2(windows |> List.map(fun (_,window) -> window :> Dynamic)))
        this.restoreInto(result.workspace,List2(saved),result.groups,result.placed,?priorWindows=result.priorWindows,afterLaunch=true,?session=session,?candidates=candidates)

    /// A manual restore may need another window from an app that is already open.
    member _.manualResult(result:WorkspaceRestoreResult) =
        {result with launchable=WorkspaceRestore.launchTargets [] (List.map snd result.pending)}

    member _.autoLaunchMissing = Services.settings.getValue "workspaceLaunchMissing" :?> bool

    member this.launchMissing(first:WorkspaceRestoreResult, show:WorkspaceRestoreResult -> unit) =
        let complete (result:WorkspaceRestoreResult) = result.confirm show
        let fail (result:WorkspaceRestoreResult) (ex:exn) =
            complete {result with failed=result.failed @ [result.workspace,ex.Message]}
        let attempt (result:WorkspaceRestoreResult) doneWith =
            WorkspaceLaunch.start false result (fun candidates failures ->
                let next = try Ok(result.Then(this.retry(result,candidates=candidates),failures)) with ex -> Result.Error ex
                match next with
                | Ok value -> doneWith value
                | Result.Error ex -> fail result ex)
        if first.launchable.IsEmpty then complete first else
        attempt first (fun second ->
            // Only request additional windows when the first launch restored one.
            let restoredPaths =
                second.placed |> List.skip first.placed.Length
                |> List.map(fun (item,_,_) -> (item :?> WorkspaceWindow).launchKey)
            let remaining = second.pending |> List.map(fun (_,window) -> window.launchKey)
            let again = WorkspaceRestore.startAgain restoredPaths second.launches remaining
            if again.IsEmpty then complete second
            else
                try attempt {second with launchable=again} complete
                with ex -> fail second ex)

    member this.addWorkspace(ws:Workspace) =
        ws.cast<IWorkspaceNode>().removed.Add <| fun() -> this.onWorkspaceRemoved(ws)
        _workspaces.Add(ws)
        this.saveSettings()
        // Reading the list again after a shortcut's save is no new workspace to open up.
        if not loading then workspaceAddedEvt.Trigger(ws)
         
    /// `added` is told the workspace once it is saved.
    member this.create(?added:Workspace -> unit) =
        if not readOnly && not creating then
            creating <- true
            try
                this.createWorkspace(false,unbox (Services.settings.getValue "workspaceIncludeIndependent"),fun ws ->
                    creating <- false
                    if not readOnly then
                        this.addWorkspace(ws)
                        this.markUsed ws
                        added |> Option.iter(fun f -> f ws))
            with _ ->
                creating <- false
                reraise()

    /// The restore shortcut brings back the workspace last saved or restored, by its name.
    member private this.markUsed(ws:Workspace) =
        let root = Services.settings.root
        root.setString("lastWorkspace",ws.name)
        Services.settings.root <- root

    /// The workspace last saved or restored; the newest one when that one is gone or renamed.
    member this.lastUsed : Workspace option =
        let name = Services.settings.root.getString("lastWorkspace")
        let named = name |> Option.bind(fun name -> this.workspaces.tryFind(fun ws -> ws.name=name))
        named |> Option.orElse(List.tryLast this.workspaces.list)

    /// What restoring the last used workspace did, or None when none is saved.
    member this.restoreLast() =
        this.lastUsed |> Option.map(fun ws ->
            this.markUsed ws
            this.restoreWorkspace ws)

    /// What restoring the workspace of that name did, or None when there is none.
    member this.restoreNamed(name:string) =
        this.workspaces.tryFind(fun ws -> ws.name=name) |> Option.map(fun ws ->
            this.markUsed ws
            this.restoreWorkspace ws)

    /// The windows as they are now, kept on their own as the session: written as the groups
    /// change and brought back at the next start after a sign-in, when no window is left from
    /// the last run. Apart from the saved workspaces, which are the user's.
    member private this.writeSession(ws:Workspace) =
        ws.name <- "Session"
        let root = Services.settings.root
        let session = ws.serialize()
        // A save that finds the windows as they were leaves the settings file alone.
        if not (WorkspaceModel.sameJson root.["session"] session) then
            root.["session"] <- session
            Services.settings.root <- root

    /// Whether two pieces of JSON say the same, as written.
    static member sameJson (saved:JToken) (current:JToken) =
        not (isNull saved) && saved.ToString(Formatting.None)=current.ToString(Formatting.None)

    member this.saveSession() = this.createWorkspace(false,false,this.writeSession)

    /// Written at once from the layouts last read, for an exit that cannot wait on the groups.
    member this.saveSessionNow() = this.createWorkspace(true,false,this.writeSession)

    member this.loadSession() =
        match Services.settings.root.["session"] with
        | :? JObject as saved -> WorkspaceData.readOne saved |> Option.map Workspace.deserialize
        | _ -> None

    /// Brings the session back among the windows open, and, when `launch`, starts the apps of
    /// the windows not found and tries those again; `launching` is told how many.
    member this.restoreSession(launch:bool, launching:int -> unit, complete:WorkspaceRestoreResult -> unit) =
        let complete (result:WorkspaceRestoreResult) = result.confirm complete
        match this.loadSession() with
        | None -> ()
        | Some ws ->
            let tried (stage:string) (result:WorkspaceRestoreResult) =
                if DebugLog.enabled then
                    DebugLog.writef "Session %s: %d restored, not found %A, failed %A, to start %A" stage result.restored
                        (result.pending |> List.map(fun (_,window) -> window.name+" · "+window.title)) result.failed result.launchable
            let first = this.restoreWorkspace(ws,session=true)
            tried "first try" first
            if launch && not first.launchable.IsEmpty then
                launching first.launchable.Length
                WorkspaceLaunch.start true first (fun candidates failures ->
                    let second = first.Then(this.retry(first,session=true,candidates=candidates),failures)
                    let again = WorkspaceRestore.startAgain second.openApps second.launches (second.pending |> List.map(fun (_,window) -> window.launchKey))
                    tried "after starting apps" second
                    if again.IsEmpty then complete second
                    else
                        launching again.Length
                        let second = { second with launchable=again }
                        WorkspaceLaunch.start true second (fun candidates failures ->
                            let third = second.Then(this.retry(second,session=true,candidates=candidates),failures)
                            tried "after starting apps again" third
                            complete third))
            else complete first
    
    member this.remove() =
        if not readOnly && this.selected <> null then
            this.selected?remove()
            this.saveSettings()

    member this.canRestore =
        not restoring && (this.selected :? Workspace || this.selected :? WorkspaceGroup)

    member this.canRestoreChanged = canRestoreChangedEvt.Publish

    /// A group selection scopes both the first restore and any missing-window retry to that group.
    member this.restore() =
        match this.selected with
        | :? Workspace as ws ->
            this.markUsed ws
            Some(this.restoreWorkspace ws)
        | :? WorkspaceGroup as group ->
            Some(this.restoreInto(group.name,List2([group :> Dynamic,group.windows]),[],[],priorWindows=Set.empty))
        | _ -> None

    /// The selected node's edit fields, or None when it cannot be edited.
    member this.beginEdit() : IEditInfo option =
        if not readOnly && this.selected <> null then Some(this.selected?beginEdit()) else None

    /// Applies an edit and saves it; throws when a field is invalid.
    member this.commitEdit(editInfo:IEditInfo) =
        editInfo.ok()
        this.saveSettings()

    member this.init() =
        this.loadSettings()

    member this.loadSettings() =
        let root = Services.settings.root
        let workspaces,warnings,unsupported = WorkspaceData.read root
        readOnly <- unsupported
        recovery <- if warnings.IsEmpty || isNull root.["workspaces"] then None else Some(root.["workspaces"].DeepClone())
        loading <- true
        try
            _workspaces.Clear()
            workspaces |> List.iter(fun json -> this.addWorkspace(Workspace.deserialize(json)))
        finally loading <- false
        if not warnings.IsEmpty then
            Alert.show AlertKind.Warning (tr Strings.Workspaces.dataWarnings) (String.concat "\n" (warnings |> List.truncate 8))

    member this.saveSettings() =
        if not loading && not readOnly then
            let root = Services.settings.root
            let workspaceObjs = this.workspaces.map(fun ws -> ws.serialize())
            root.setObjectArray("workspaces",workspaceObjs)
            root.setInt32("workspaceSchemaVersion",WorkspaceData.version)
            recovery |> Option.iter(fun data -> root.["workspaceRecovery"] <- data.DeepClone())
            Services.settings.root <- root
            savedEvt.Trigger this


    member this.onWorkspaceRemoved(ws) =
        _workspaces.Remove(ws).ignore
        this.saveSettings()
