namespace Bemo
open System
open System.Collections.Generic
open Bemo.Win32
open Bemo.Json

module FocusShortcuts =
    /// New defaults must not displace a shortcut saved before focus mode existed.
    let suppressedDefaults (root:JObject) (state:WindowTagState) =
        let used =
            set [ match root.getObject("hotKeys") with
                  | Some keys ->
                      for property in keys.Properties() do
                          yield! keys.getInt32(property.Name) |> Option.toList
                  | None -> ()
                  for window in WindowShortcuts.read root.["windowShortcuts"] do yield window.code
                  for group in GroupShortcuts.read root.["groupShortcuts"] do yield group.code
                  for command in CustomCommands.read root.["customCommands"] do yield command.code
                  for tag in state.tags do yield tag.cycleKey ]
        SettingsCatalog.focusShortcuts |> List.map(fun item -> item.id)
        |> List.filter(SettingsCatalog.shortcutDefault >> used.Contains)
        |> Set.ofList

/// Settings, shortcut registrations, the focus session and all user actions live on the main STA.
type WindowTagActions(settings:Settings, hotKeys:HotKeyManager, activate:IntPtr -> unit,
                      showChoices:string * CommandChoice list -> unit, showQuestion:string * CommandQuestion -> unit,
                      showEditor:TagEditorPage -> unit,
                      browse:WindowTag option -> unit,
                      merge:DesktopPlan * (GroupEditorOutcome -> unit) -> unit) =
    let mutable state = WindowTags.read WindowCustomizations.identity settings.readJson
    let mutable dots = settings.settings.showTagDots
    // Neither selection nor following is a saved preference.
    let mutable altTabScope : SwitchSource list = []
    let mutable following = false
    let altTabChanged = Event<unit>()
    let mutable titleHook : IDisposable option = None
    let stopTitleWatch() =
        titleHook |> Option.iter(fun hook -> hook.Dispose())
        titleHook <- None
    let detach() =
        Threading.Volatile.Write(&following,false)
        stopTitleWatch()
    let cycles = Dictionary<string,IntPtr list>()
    let savePosition position =
        let root = settings.settingsJson
        FocusPlacement.write root position
        settings.settingsJson <- root
    let overlay = new FocusOverlay(placement=FocusPlacement.read settings.readJson,savePlacement=savePosition)
    let focus = new FocusMode(FocusDesktop.frames,FocusDesktop.stamp,WindowIdentity.stamp,
                              fun order -> overlay.SetMask(order,settings.settings.focusMaskOpacity))
    let invoker = InvokerService.invoker
    let mutable disposed = false
    let windowTitle hwnd =
        let title = Services.program.getWindowNameOverride hwnd |> Option.defaultWith(fun () -> OS().windowFromHwnd(hwnd).text)
        if String.IsNullOrWhiteSpace title then tr Strings.Tags.window
        else title.Replace("\r"," ").Replace("\n"," ").Replace("\t"," ")
    let groupMembersFor keepSingle =
        Services.desktop.groups.list |> List.choose(function
            | :? GroupInfo as info when not info.isExited && not info.isRetiring ->
                let token = info.group.groupToken
                let handles = (info :> IGroup).windows.list |> List.filter WinUserApi.IsWindow
                // A lone automatic strip isn't a group choice. Keep an existing
                // choice addressable when all but its last tab have closed.
                if handles.IsEmpty || (handles.Length=1 && info.ruleGroupId.IsNone && not info.group.isManual &&
                                        not (keepSingle token handles.Head)) then None
                else Some(token,info.ruleGroupId,handles)
            | _ -> None)
    let liveGroups() = groupMembersFor (fun token _ -> List.contains (ScopeGroup token) altTabScope)
    let describeGroups groups =
        let names = settings.settings.appGroupingTargets |> List.map(fun target -> target.id,target.name) |> Map.ofList
        let short hwnd =
            let title = Globalization.StringInfo(windowTitle hwnd)
            if title.LengthInTextElements>24 then title.SubstringByTextElements(0,23)+"…" else title.String
        groups |> List.map(fun (token,rule,handles) ->
            let label =
                rule |> Option.bind(fun id -> names.TryFind id) |> Option.filter(String.IsNullOrWhiteSpace >> not)
                |> Option.defaultWith(fun () -> handles |> List.truncate 2 |> List.map short |> String.concat " · ")
            {token=token;groupLabel=label;groupWindows=handles})
    let scopeGroups() = describeGroups (liveGroups())
    let focusGroups preferred =
        let current (_,_,windows) = List.contains preferred windows
        let selected = focus.GroupSources
        let candidates = groupMembersFor (fun _ hwnd -> hwnd=preferred || selected.ContainsKey(Set.singleton hwnd))
        // The single-group shortcut needs neither titles nor a desktop-wide window scan.
        if candidates |> List.forall current then [] else
        candidates |> List.filter(fun (_,_,windows) -> List.forall FocusDesktop.eligible windows)
        |> List.sortBy(current >> not) |> describeGroups
        |> List.map(fun group -> group,selected.ContainsKey(set group.groupWindows))
    let toggleFocusGroup (group:SwitchGroup) =
        // A menu can outlive a strip or its membership. Never apply a stale click to a new group.
        let members = set group.groupWindows
        let current = groupMembersFor (fun token _ -> token=group.token)
        if current |> List.exists(fun (token,_,windows) -> token=group.token && set windows=members) then
            match focus.GroupSources.TryFind members with
            | Some source ->
                detach()
                focus.Remove(source,activate=false)
            | None ->
                let frames = FocusDesktop.frames None
                match frames |> List.tryFind(fun frame -> set frame.handles=members) with
                | Some frame ->
                    // Keep the menu in charge of input while the mask changes underneath it.
                    if focus.Start(frame.handles,true,settings.settings.focusBackground="Minimize",
                                   snapshot=frames,activate=false) then detach()
                | None -> ()
    let tagMembers tag = WindowTags.label tag,Some tag.tintColor
    let chips() =
        focus.Parts |> List.choose(fun part ->
            let live = part.stamped |> List.choose(fun (hwnd,stamp) ->
                if WindowIdentity.stamp hwnd=stamp then Some hwnd else None)
            match live with
            | [] -> None
            | head::_ ->
                let label,color =
                    match part.source with
                    | FocusTag id ->
                        WindowTags.find id state |> Option.map tagMembers
                        |> Option.defaultWith(fun () -> tr (Strings.TabSearch.windows live.Length),None)
                    | FocusGroup _ when live.Length>1 -> tr Strings.Workspaces.group+" · "+windowTitle head,None
                    | FocusGroup _ -> windowTitle head,None
                Some {target=part.source;label=label;color=color;window=head})
    let updateBar() =
        match focus.Targets with
        | [] -> overlay.HideBar()
        | primary::_ -> overlay.ShowBar(primary,chips())
    let refresh affected =
        for group in Services.desktop.groups.list do
            match group with
            | :? GroupInfo as info when not info.isExited && group.windows.contains affected ->
                info.invokeGroup(fun () ->
                    if not info.isExited then
                        info.group.ts.withUpdate(fun () ->
                            for hwnd in info.group.windows.items.list do
                                if affected hwnd then info.group.refreshTabName hwnd))
            | _ -> ()

    let noWindows() = Notice.remind (tr Strings.Tags.section) (tr Strings.Tags.noWindows)
    let mutable syncQueued = false
    let rec syncFocus starting =
        if following then
            let selected = altTabScope |> List.choose(function ScopeTag id -> WindowTags.find id state | _ -> None)
            let byTitle = selected |> List.exists(fun tag ->
                tag.rules |> List.exists(function TitleContains _ | TagDocument _ -> true | _ -> false))
            // A loose window can match or leave a rule without becoming the foreground window.
            if byTitle && titleHook.IsNone then
                titleHook <- Some(OS().setSingleWinEvent WinEvent.EVENT_OBJECT_NAMECHANGE (fun hwnd ->
                    if hwnd<>IntPtr.Zero && WinUserApi.GetAncestor(hwnd,GetAncestorConstants.GA_ROOT)=hwnd &&
                       not (OS().windowFromHwnd(hwnd).pid.isCurrentProcess) then queueSync()))
            elif not byTitle then stopTitleWatch()
            let frames = if altTabScope.IsEmpty then [] else FocusDesktop.frames None
            let available = frames |> List.collect(fun frame -> frame.handles) |> Set.ofList
            let groups = lazy (liveGroups())
            let windows =
                if frames.IsEmpty then [] else
                (SwitchCandidates.windows()).list |> List.choose(fun w ->
                    if available.Contains w.hwnd && WinUserApi.IsWindowEnabled w.hwnd then Some w.hwnd else None)
            let tagged = {state with tags=selected}
            let memberships = lazy (windows |> List.map(fun hwnd -> hwnd,WindowTags.onWindow tagged hwnd))
            let sources = altTabScope |> List.choose(function
                | ScopeTag id ->
                    let matches = memberships.Value |> List.choose(fun (hwnd,tags) ->
                        if List.exists (fun t -> t.tagId=id) tags then Some hwnd else None)
                    Some(FocusTag id,matches)
                | ScopeGroup token ->
                    groups.Value |> List.tryPick(fun (key,_,members) ->
                        if token<>key then None else
                        match members |> List.filter(fun hwnd -> List.contains hwnd windows) with
                        | [] -> None
                        | head::_ as live -> Some(FocusGroup head,live)))
            if not (focus.Follow(sources,frames,settings.settings.focusBackground="Minimize")) then
                detach()
                // An empty choice must leave an existing manual session alone.
                if not starting then focus.Stop()
                if not altTabScope.IsEmpty then noWindows()
    and queueSync() =
        if following && not syncQueued && not disposed then
            syncQueued <- true
            invoker.asyncInvoke(fun () ->
                syncQueued <- false
                if not disposed then syncFocus false)
    let setScope next =
        let groups = lazy (liveGroups() |> List.map(fun (token,_,_) -> token) |> Set.ofList)
        let valid = function
            | ScopeTag id -> (WindowTags.find id state).IsSome
            | ScopeGroup token -> groups.Value.Contains token
        let next = List.distinct next
        if next<>altTabScope && List.forall valid next then
            Threading.Volatile.Write(&altTabScope,next)
            altTabChanged.Trigger()
            syncFocus false
    let save next =
        if state<>next then
            let root = settings.settingsJson
            WindowTags.write next root
            settings.settingsJson <- root
            let before = state
            Threading.Volatile.Write(&state,next)
            settings.announce "windowTags"
            syncFocus false
            if dots then
                // Changing a key or name leaves the strip alone. Manual edits only touch
                // affected tabs, while rule or color changes may affect any open group.
                let appearance tags = tags |> List.map(fun tag -> tag.tagId,tag.tintColor,tag.rules)
                if appearance before.tags<>appearance next.tags then refresh (fun _ -> true)
                elif before.bindings<>next.bindings then
                    refresh (fun hwnd -> before.bindings.TryFind hwnd<>next.bindings.TryFind hwnd)
    let change id edit =
        WindowTags.find id state |> Option.iter(fun tag -> save (WindowTags.update (edit tag) state))
    let setMembers tag enable windows source =
        let mutable result = source
        let mutable failed = false
        for hwnd in windows do
            match WindowCustomizations.identity hwnd with
            | Some identity -> result <- WindowTags.set tag.tagId enable hwnd identity result
            | None -> failed <- true
        save result
        if failed then Notice.warn (WindowTags.label tag) (tr Strings.Tags.cannotEdit) []

    let tagged tag hwnd = WindowTags.onWindow state hwnd |> List.exists(fun t -> t.tagId=tag.tagId)
    let toggle tag windows =
        let live = windows |> List.filter WinUserApi.IsWindow
        if not live.IsEmpty then setMembers tag (not(List.forall (tagged tag) live)) live state
    let matchingHandles tag frames =
        frames |> List.collect(fun frame -> frame.handles) |> List.filter (tagged tag)
    let members tag = FocusDesktop.frames None |> matchingHandles tag
    let cycle id =
        WindowTags.find id state |> Option.iter(fun tag ->
            let previous = match cycles.TryGetValue id with true,order -> order | _ -> []
            let order,next = WindowTags.cycle previous (WinUserApi.GetForegroundWindow()) (members tag)
            cycles.[id] <- order
            match next with Some hwnd -> activate hwnd | None -> noWindows())
    let register saved id code =
        let key = WindowTags.key id
        if code=0 then hotKeys.unregister key; true
        else
            let shortcut = HotKeyShortcut(HotKeyControlCode=int16 code)
            let bind = if saved then hotKeys.restore else hotKeys.register
            bind key (shortcut.RegisterHotKeyModifierFlags,shortcut.RegisterHotKeyVirtualKeyCode) (fun () -> cycle id)
    let setKey id code =
        match WindowTags.find id state with
        | None -> false
        | Some _ when (code=0 || WindowTags.validKey code) && register false id code -> change id (fun tag -> {tag with cycleKey=code}); true
        | _ -> false

    let groupMembers hwnd =
        Services.desktop.groups.list |> List.tryFind(fun g -> g.windows.contains((=) hwnd))
        |> Option.map(fun g -> hwnd :: List.filter ((<>) hwnd) g.windows.list)
        |> Option.defaultValue []
    let start extend target =
        let frames = FocusDesktop.frames None
        let wanted =
            match target with
            | FocusGroup hwnd -> FocusDesktop.group hwnd frames
            | FocusTag id -> WindowTags.find id state |> Option.map(fun tag -> matchingHandles tag frames) |> Option.defaultValue []
        if focus.Start(wanted,extend,(settings.settings.focusBackground="Minimize"),snapshot=frames,source=target) then detach()
        else noWindows()

    let choice label detail run : CommandChoice =
        { label=label; detail=detail; swatch=None; shortcutKey=None; windows=[]; templateTargets=[]
          run=run; preview=None; undo=None; concealed=false }
    let run caption action =
        {choice (tr caption) "" (fun () -> action(); Done) with concealed=true}
    let tagChoice tag detail action =
        {choice (WindowTags.label tag) detail action with swatch=Some tag.tintColor; shortcutKey=Some(WindowTags.key tag.tagId)}
    let ask caption initial hint accept =
        Ask {kind=TextQuestion; prompt=tr caption; value=initial; hint=tr hint; live=false; accept=accept}
    // The menu and palette share validation. Reusing a name only adds membership.
    let saveName (editing:WindowTag option) (windows:IntPtr list) text =
        match WindowTags.name text with
        | None -> Some(tr Strings.Tags.nameHint)
        | Some value ->
            match WindowTags.byName value state,editing with
            | Some found,Some tag when found.tagId<>tag.tagId -> Some(tr Strings.Tags.duplicate)
            | _,Some tag ->
                change tag.tagId (fun current -> {current with tagName=value})
                None
            | Some _,None when windows.IsEmpty -> Some(tr Strings.Tags.duplicate)
            | existing,None ->
                let tag = existing |> Option.defaultWith(fun () -> WindowTags.create value state)
                setMembers tag true windows (WindowTags.update tag state)
                None
    let nameQuestion (editing:WindowTag option) (windows:IntPtr list) =
        let prompt = if editing.IsSome then Strings.Tags.rename else Strings.Tags.create
        let initial = editing |> Option.map(fun tag -> tag.tagName) |> Option.defaultValue ""
        ask prompt initial Strings.Tags.nameHint (saveName editing windows)
    let create windows = choice (tr Strings.Tags.create) "" (fun () -> nameQuestion None windows)

    let memberCounts windows =
        windows |> List.collect(WindowTags.onWindow state) |> List.countBy(fun tag -> tag.tagId) |> Map.ofList
    let desktopCounts() = if state.tags.IsEmpty then Map.empty else FocusDesktop.tagWindows() |> memberCounts

    let rec edit windows =
        let counts = memberCounts windows
        [ yield create windows
          for tag in state.tags do
              let count = counts.TryFind tag.tagId |> Option.defaultValue 0
              let detail = if count=0 then "" elif count=windows.Length then "✓" else sprintf "%d / %d" count windows.Length
              yield tagChoice tag detail (fun () -> toggle tag windows; Again(edit windows)) ]

    let ruleLabel = function
        | TagApplication app -> tr Strings.Tags.app,app
        | TitleContains text -> tr Strings.Tags.title,text
        | PathContains text -> tr Strings.Tags.path,text
        | TagDocument(app,text) -> app,text
    let confirm caption detail action =
        Choose [choice (tr Strings.Common.cancel) "" (fun () -> Done)
                {run caption action with detail=detail}]
    let ruleOptions tag hwnd =
        let path,title = WindowTags.details hwnd
        let app = try IO.Path.GetFileName(path) with _ -> ""
        let add rule =
            change tag.tagId (fun current ->
                if List.contains rule current.rules then current else {current with rules=current.rules @ [rule]})
        let rule caption initial build =
            choice (tr caption) "" (fun () ->
                ask caption initial Strings.Tags.ruleHint (fun text ->
                    if String.IsNullOrWhiteSpace text || text.Length>1024 then Some(tr Strings.Tags.ruleHint)
                    else add (build text); None))
        [ if not(String.IsNullOrWhiteSpace app || String.IsNullOrWhiteSpace title) && title.Length<=1024 then
              yield choice (tr Strings.Tags.document) title (fun () -> add (TagDocument(app,title)); Done)
          yield rule Strings.Tags.app app TagApplication
          yield rule Strings.Tags.title title TitleContains
          yield rule Strings.Tags.path path PathContains
          for existing in tag.rules do
              let kind,value = ruleLabel existing
              let description = kind+" · "+value
              yield choice (tr Strings.Tags.removeRule) description (fun () ->
                  confirm Strings.Tags.removeRule description (fun () ->
                      change tag.tagId (fun current -> {current with rules=List.filter ((<>) existing) current.rules}))) ]

    let colorQuestion tag =
        let dark = ThemeService.currentIsDark()
        Ask { kind=ColorQuestion dark; live=true; prompt=tr Strings.Tags.color
              value=SettingRows.hex tag.tintColor; hint=WindowTags.label tag
              accept=fun text ->
                  match Theme.parseColorToken text with
                  | None -> Some(tr Strings.TabSearch.colorRefused)
                  | Some token ->
                      let color = Theme.tabColor dark (Theme.colorChoice token)
                      change tag.tagId (fun current -> {current with tintColor=color})
                      None }

    let matches tag =
        let frames = FocusDesktop.frames None
        let wanted = matchingHandles tag frames |> Set.ofList
        FocusDesktop.matching wanted frames
    let batch tag minimize =
        match matches tag with
        | [] -> noWindows()
        | frames ->
            let afterFocus = focus.Active
            focus.Stop()
            // Exiting focus can queue the opposite action on a still-minimized group.
            if minimize then
                for frame,_ in frames do if afterFocus || not frame.minimized then frame.change true
            else FocusDesktop.show afterFocus frames
    let combine tag =
        // Preserve the normal tabbing rules for a physical merge. A standalone
        // pinned app can remain in its virtual group without losing its pin.
        let groupable hwnd = Services.filter.isAppWindow hwnd || not (List.isEmpty (groupMembers hwnd))
        let windows = members tag
        if not(List.forall groupable windows) then Notice.warn (WindowTags.label tag) (tr Strings.Tags.cannotEdit) []; Done else
        if windows.Length<2 then Notice.remind (WindowTags.label tag) (tr Strings.Tags.needTwo); Done else
        let expected = windows |> List.map(fun hwnd -> hwnd,FocusDesktop.stamp hwnd)
        confirm Strings.Tags.merge (tr (Strings.TabSearch.windows windows.Length)) (fun () ->
            let live = members tag |> Set.ofList
            let joining = expected |> List.choose(fun (hwnd,stamp) ->
                if live.Contains hwnd && groupable hwnd && stamp=Some(WindowIdentity.stamp hwnd) then Some hwnd else None)
            if joining.Length<>windows.Length then Notice.warn (WindowTags.label tag) (tr Strings.Tags.cannotEdit) [] else
            focus.Stop()
            // A matching group already exists. Keep its layout, pins and tab order.
            if set (groupMembers joining.Head)=set joining then activate joining.Head else
            let step = {group=None; tabs=joining; joining=joining; appArrivals=Set.empty; stackChange=None
                        reorder=true; layout=None; parkedLayouts=None}
            let plan = {groups=[step]; detached=[]; closing=[]; releaseManual=Map.empty}
            merge(plan,fun result ->
                if not result.skipped.IsEmpty then Notice.warn (WindowTags.label tag) (tr Strings.Tags.cannotEdit) []
                joining |> List.tryFind(fun hwnd -> not(List.contains hwnd result.skipped)) |> Option.iter activate))
    // A rule or another menu may have changed membership while the picker was open.
    // An explicit Add or Remove must never toggle the window in the opposite direction.
    let setMember id adding hwnd =
        match WindowTags.find id state with
        | Some tag when WinUserApi.IsWindow hwnd && tagged tag hwnd<>adding ->
            setMembers tag adding [hwnd] state
        | _ -> ()
    let memberRows id adding =
        match WindowTags.find id state with
        | None -> []
        | Some tag ->
            FocusDesktop.tagWindows()
            |> List.choose(fun hwnd ->
                if not(WinUserApi.IsWindow hwnd) || tagged tag hwnd=adding then None else
                let apply() =
                    if adding then setMember id true hwnd; Stay
                    else
                        if WinUserApi.IsWindow hwnd && tagged tag hwnd then activate hwnd
                        Done
                Some {choice (windowTitle hwnd) "" apply with windows=[hwnd]; concealed=not adding})

    let deleteTag id =
        setScope (List.filter ((<>) (ScopeTag id)) altTabScope)
        hotKeys.unregister (WindowTags.key id)
        cycles.Remove id |> ignore
        focus.Remove(FocusTag id)
        save (WindowTags.remove id state)
    let options tag hwnd =
        [ choice (tr Strings.Tags.rename) "" (fun () -> nameQuestion (Some tag) [])
          {choice (tr Strings.Tags.color) (SettingRows.hex tag.tintColor) (fun () -> colorQuestion tag) with swatch=Some tag.tintColor}
          choice (tr Strings.Tags.rules) (string tag.rules.Length) (fun () -> Choose(ruleOptions tag hwnd))
          choice (tr Strings.Tags.delete) "" (fun () ->
              deleteTag tag.tagId
              Again []) ]
    let browseTag id =
        match WindowTags.find id state with
        | Some tag -> browse (Some tag)
        | None -> noWindows()
    let tagRows includeEmpty row =
        let counts = desktopCounts()
        state.tags |> List.choose(fun tag ->
            let count = counts.TryFind tag.tagId |> Option.defaultValue 0
            if includeEmpty || count>0 then Some(row tag (tr (Strings.TabSearch.windows count)))
            else None)
    let listing includeEmpty action =
        tagRows includeEmpty (fun tag count -> tagChoice tag count (fun () -> action tag))

    let manage hwnd =
        let rows() =
            tagRows true (fun tag count ->
                tag.tagId,tagChoice tag count (fun () -> Choose(memberRows tag.tagId false)))
        let properties id =
            WindowTags.find id state |> Option.map(fun tag -> WindowTags.label tag,options tag hwnd)
        showEditor {listTags=rows;createTag=create [];properties=properties;deleteTag=deleteTag
                    members=memberRows;removeMember=(fun id -> setMember id false)}

    let addToFocus preferred =
        let frames = FocusDesktop.frames None
        let present target = focus.Parts |> List.exists(fun part -> part.source=target)
        let append target =
            if focus.Active then start true target
            Done
        let pick label detail target handles =
            {choice label detail (fun () -> append target) with windows=handles; concealed=true}
        let counts = frames |> List.collect(fun frame -> frame.handles) |> memberCounts
        let included = focus.GroupSources
        let rows =
            [ for tag in state.tags do
                  let target = FocusTag tag.tagId
                  match counts.TryFind tag.tagId with
                  | Some n when not(present target) ->
                      yield {tagChoice tag (tr (Strings.TabSearch.windows n)) (fun () -> append target) with concealed=true}
                  | _ -> ()
              // Each frame appears once. Loose windows are one-member frames.
              for frame in frames |> List.sortBy(fun frame -> frame.handles.Length=1) do
                  let windows = frame.handles
                  if not (included.ContainsKey (Set.ofList windows)) then
                      let anchor =
                          preferred |> Option.filter(fun hwnd -> List.contains hwnd windows)
                          |> Option.defaultValue windows.Head
                      let label = windows |> List.map windowTitle |> String.concat " · "
                      let detail = if windows.Length=1 then Strings.Tags.window else Strings.Workspaces.group
                      yield pick label (tr detail) (FocusGroup anchor) windows ]
        let rows =
            match preferred with
            | Some hwnd -> rows |> List.sortBy(fun row -> not (List.contains hwnd row.windows))
            | None -> rows
        if rows.IsEmpty then noWindows() else showChoices(tr Strings.Tags.addFocus,rows)

    let handleBar action =
        if focus.Active then
            match action with
            | LeaveFocus -> focus.Stop()
            | AddToFocus -> addToFocus None
            | RemoveFromFocus source -> detach(); focus.Remove source
            | ShowFocused source ->
                chips() |> List.tryFind(fun chip -> chip.target=source) |> Option.iter(fun chip -> activate chip.window)
            | ManageFocus ->
                let rows = chips() |> List.map(fun chip ->
                    {choice chip.label (tr Strings.Tags.removeFocus) (fun () -> detach(); focus.Remove chip.target; Done) with
                        swatch=chip.color; concealed=true})
                showChoices(tr Strings.Tags.removeFocus,rows)

    let subscriptions = new LifetimeScope(ignore)
    let mutable minimizeHook : IDisposable option = None
    do
        subscriptions.Own(overlay.Actions.Subscribe handleBar) |> ignore
        subscriptions.Own(focus.Changed.Subscribe(fun () ->
            if focus.Active && minimizeHook.IsNone then
                minimizeHook <- Some(OS().setSingleWinEvent WinEvent.EVENT_SYSTEM_MINIMIZESTART focus.Minimized)
            elif not focus.Active then
                detach()
                minimizeHook |> Option.iter(fun hook -> hook.Dispose())
                minimizeHook <- None
            updateBar())) |> ignore
        let api = settings :> ISettings
        for key in ["language";"windowTags"] do
            subscriptions.Own(api.notifyValue key (fun _ -> if focus.Active then updateBar())) |> ignore
        subscriptions.Own(ThemeService.changed.Subscribe(fun () ->
            if focus.Active then invoker.asyncInvoke(fun () ->
                if not disposed && focus.Active then
                    if focus.Masked && overlay.ScreensChanged then focus.RefreshMask()
                    else updateBar()))) |> ignore
        subscriptions.Own(api.notifyValue "focusMaskOpacity" (fun value -> overlay.SetOpacity(unbox value))) |> ignore
        subscriptions.Own(api.notifyValue "showTagDots" (fun value ->
            Threading.Volatile.Write(&dots,unbox<bool> value)
            if not state.tags.IsEmpty then refresh (fun _ -> true))) |> ignore
        subscriptions.Own(api.notifyValue "focusBackground" (fun value ->
            focus.SetMinimize((value = box "Minimize")))) |> ignore
    member _.AltTabChanged = altTabChanged.Publish
    member _.DesktopChanged() = queueSync()
    member _.GroupExited() =
        if not disposed && altTabScope |> List.exists(function ScopeGroup _ -> true | _ -> false) then
            let live = liveGroups() |> List.map(fun (token,_,_) -> token) |> Set.ofList
            setScope (altTabScope |> List.filter(function ScopeGroup token -> live.Contains token | _ -> true))
        queueSync()
    member _.Register() =
        for tag in state.tags do if tag.cycleKey<>0 then register true tag.tagId tag.cycleKey |> ignore
    member _.GetKey id = WindowTags.find id state |> Option.map(fun tag -> tag.cycleKey) |> Option.defaultValue 0
    member _.SetKey id code = setKey id code
    member _.Holder code =
        state.tags |> List.tryFind(fun tag -> tag.cycleKey=code && code<>0)
        |> Option.map(fun tag ->
            { name=WindowTags.label tag; key=WindowTags.key tag.tagId
              release=(fun () -> setKey tag.tagId 0 |> ignore)
              restore=(fun () -> setKey tag.tagId code |> ignore) })
    member _.Foreground hwnd =
        queueSync()
        if focus.Active && WinUserApi.GetForegroundWindow()=hwnd then focus.Foreground hwnd
    member _.Closed hwnd =
        focus.Closed hwnd
        if state.bindings.ContainsKey hwnd then
            Threading.Volatile.Write(&state,{state with bindings=state.bindings.Remove hwnd})
    member _.StopForShutdown() =
        focus.Stop(shutdown=true)
        overlay.ClearMask()

    interface IWindowTags with
        member _.Snapshot = Threading.Volatile.Read(&state)
        member _.ScopeSnapshot() = SwitchCandidates.counts (FocusDesktop.tagWindows >> Set.ofList) state (scopeGroups())
        member _.DesktopSnapshot() = state,desktopCounts()
        member _.ScopeGroups() = scopeGroups()
        member _.FocusGroups hwnd = focusGroups hwnd
        member _.AltTabScope = Threading.Volatile.Read(&altTabScope)
        member _.FollowingScope = Threading.Volatile.Read(&following)
        member _.Dots = Threading.Volatile.Read(&dots)
        member _.Focusing = focus.Active
        member _.CreateAndAssign(text,windows) =
            match windows |> List.filter WinUserApi.IsWindow with
            | [] -> Some(tr Strings.Tags.noWindows)
            | live -> saveName None live text
        member _.FocusChanged = focus.Changed
        member this.Run action =
            match action with
            | SetAltTabScope selected ->
                setScope selected
                let label = WindowTags.altTabName (this :> IWindowTags) |> Option.defaultValue (tr Strings.AppRules.allWindows)
                Notice.show ((tr Strings.Tags.altTab.caption).TrimEnd('…')) label
            | ToggleAltTabSource source -> setScope (WindowTags.toggleScope source altTabScope)
            | ToggleFocusGroup group -> toggleFocusGroup group
            | ToggleFollowScope ->
                if following then detach()
                elif not altTabScope.IsEmpty then
                    Threading.Volatile.Write(&following,true)
                    syncFocus true
            | EditTags windows ->
                let live = windows |> List.filter WinUserApi.IsWindow
                if live.IsEmpty then noWindows() else showChoices(tr Strings.Tags.assign.caption,edit live)
            | CreateTag windows ->
                let live = windows |> List.filter WinUserApi.IsWindow
                if live.IsEmpty then noWindows() else
                match nameQuestion None live with
                | Ask question -> showQuestion(tr Strings.Tags.titleMenu,question)
                | _ -> ()
            | ToggleTag(id,windows) -> WindowTags.find id state |> Option.iter(fun tag -> toggle tag windows)
            | ManageTags hwnd -> manage hwnd
            | ApplyTagOperation(id,operation) ->
                WindowTags.find id state |> Option.iter(fun tag ->
                    match operation with
                    | NextTagged -> cycle id
                    | ShowTagged -> batch tag false
                    | MinimizeTagged -> batch tag true
                    | MergeTagged ->
                        match combine tag with
                        | Choose choices -> showChoices(tr Strings.Tags.merge,choices)
                        | _ -> ())
            | BrowseTags None -> browse None
            | BrowseTags(Some id) -> browseTag id
            | StartFocus target -> start false target
            | ExtendFocus target -> if focus.Active then start true target
            | PeekFocus code -> if focus.Masked then overlay.Peek code
            | ShowFocusTimer -> if focus.Active then overlay.ShowTimer()
            | ChooseFocusAddition target -> if focus.Active then addToFocus (Some target)
            | ChooseFocusTag extend ->
                let caption = if extend then Strings.Tags.extendTag else Strings.Tags.focusTag
                if state.tags.IsEmpty then Notice.remind (tr caption.caption) (tr Strings.Tags.empty)
                else
                    match listing false (fun tag -> start extend (FocusTag tag.tagId); Done) with
                    | [] -> noWindows()
                    | rows -> showChoices(tr caption.caption,rows)
            | EndFocus -> focus.Stop()

    interface IDisposable with
        member _.Dispose() =
            disposed <- true
            detach()
            (focus :> IDisposable).Dispose()
            (overlay :> IDisposable).Dispose()
            (subscriptions :> IDisposable).Dispose()
