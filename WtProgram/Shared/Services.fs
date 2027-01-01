namespace Bemo
open System
open System.Drawing
open System.Reflection
open System.Collections.Generic

type ServiceProvider() =
    [<DefaultValue>]
    [<ThreadStatic>]
    static val mutable private _localServices : Dictionary<Type, obj>

    let services = new Dictionary<Type, obj>()
    
    static member localServices
        with get() =
            if ServiceProvider._localServices = null then
                ServiceProvider._localServices <- new Dictionary<Type, obj>()
            ServiceProvider._localServices

    /// Services that other threads call are registered as Dispatched* wrappers, which
    /// marshal each member onto the owning thread explicitly.
    member this.register(service:'a) = services.Add(typeof<'a>, box service)

    member this.registerLocal(service:'a) = 
        ServiceProvider.localServices.Add(typeof<'a>, service)

    /// None for a service nobody registered, such as an optional one in a test host.
    member this.tryGet<'a>() : 'a option =
        let t = typeof<'a>
        match ServiceProvider.localServices.TryGetValue(t) with
        | true,service -> Some(unbox<'a> service)
        | _ ->
            match services.TryGetValue(t) with
            | true,service -> Some(unbox<'a> service)
            | _ -> None

    member this.get<'a>() =
        let t = typeof<'a>
        let service = 
            if ServiceProvider.localServices.ContainsKey(t) then
                ServiceProvider.localServices.Item(t)
            else
                services.Item(t)
        unbox<'a>(service)

    member this.has<'a>() =
        let t = typeof<'a>
        ServiceProvider.localServices.ContainsKey(t) || services.ContainsKey(t)

/// Typed service boundaries: each member is marshalled to the owning thread explicitly.
type DispatchedBatchMove(dispatcher:IDispatcher, commit) =
    interface IBatchMove with
        member _.drop(batch,target,pt) = dispatcher.Post(fun () -> commit(batch,target,pt))

type DispatchedSettings(inner:ISettings, dispatcher:IDispatcher, ?published:Collections.Concurrent.ConcurrentDictionary<string,obj>) =
    interface ISettings with
        member _.saveGestureActions(gestures,triggers,order) = dispatcher.Send(fun () -> inner.saveGestureActions(gestures,triggers,order))
        member _.appearance = dispatcher.Send(fun () -> inner.appearance)
        member _.updateAppearance change = dispatcher.Send(fun () -> inner.updateAppearance change)
        // Tab strips read settings on mouse moves. Off the owner thread a value is fetched once
        // and kept in published, which the owner clears on every write; storing it inside the
        // Send orders the store with those clears, so a stale value is never kept.
        member _.getValue key =
            match published with
            | Some cache when not dispatcher.CheckAccess ->
                match cache.TryGetValue key with
                | true,value -> value
                | _ -> dispatcher.Send(fun () -> let value = inner.getValue key in cache.[key] <- value; value)
            | _ -> dispatcher.Send(fun () -> inner.getValue key)
        member _.setValue value = dispatcher.Send(fun () -> inner.setValue value)
        member _.notifyValue key callback = dispatcher.Send(fun () -> inner.notifyValue key callback)
        member _.hotKey key = dispatcher.Send(fun () -> inner.hotKey key)
        member _.setHotKey key value = dispatcher.Send(fun () -> inner.setHotKey key value)
        member _.path = inner.path
        member _.root
            with get() = dispatcher.Send(fun () -> inner.root)
            and set value = dispatcher.Send(fun () -> inner.root <- value)

type DispatchedDesktop(inner:IDesktop, dispatcher:IDispatcher) =
    interface IDesktop with
        member _.isDragging = dispatcher.Send(fun () -> inner.isDragging)
        member _.isEmpty = dispatcher.Send(fun () -> inner.isEmpty)
        member _.createGroup enabled = dispatcher.Send(fun () -> inner.createGroup enabled)
        member _.restartGroup(hwnd, enabled) = dispatcher.Post(fun () -> inner.restartGroup(hwnd, enabled))
        member _.groups = dispatcher.Send(fun () -> inner.groups)
        member _.groupExited = dispatcher.Send(fun () -> inner.groupExited)
        member _.groupRemoved = dispatcher.Send(fun () -> inner.groupRemoved)
        member _.groupChanged = dispatcher.Send(fun () -> inner.groupChanged)
        member _.foregroundGroup = dispatcher.Send(fun () -> inner.foregroundGroup)
        member _.adoptIntoPane(group,hwnd,path) = dispatcher.Post(fun () -> inner.adoptIntoPane(group,hwnd,path))
        member _.addExistingWindow(group,hwnd) = dispatcher.Post(fun () -> inner.addExistingWindow(group,hwnd))
        member _.adoptBeside(group,hwnd,drop,partner) = dispatcher.Post(fun () -> inner.adoptBeside(group,hwnd,drop,partner))

/// Painting reads immutable snapshots. Commands run on the main STA.
type DispatchedWindowTags(inner:IWindowTags, dispatcher:IDispatcher) =
    interface IWindowTags with
        member _.Snapshot = inner.Snapshot
        member _.ScopeSnapshot() = dispatcher.Send(fun () -> inner.ScopeSnapshot())
        member _.DesktopSnapshot() = dispatcher.Send(fun () -> inner.DesktopSnapshot())
        member _.Dots = inner.Dots
        member _.Focusing = inner.Focusing
        member _.FollowingScope = inner.FollowingScope
        member _.AltTabScope = inner.AltTabScope
        member _.ScopeGroups() = dispatcher.Send(fun () -> inner.ScopeGroups())
        member _.FocusGroups hwnd = dispatcher.Send(fun () -> inner.FocusGroups hwnd)
        member _.CreateAndAssign(text,windows) = dispatcher.Send(fun () -> inner.CreateAndAssign(text,windows))
        member _.Run action =
            // The open submenu rebuilds its checks as soon as the click returns.
            match action with
            | ToggleTag _ | ToggleAltTabSource _ | SetAltTabScope _ | ToggleFocusGroup _ -> dispatcher.Send(fun () -> inner.Run action)
            | _ -> dispatcher.Post(fun () -> inner.Run action)
        member _.FocusChanged = inner.FocusChanged

type DispatchedProgram(inner:IProgram, dispatcher:IDispatcher) =
    interface IProgram with
        member _.version = dispatcher.Send(fun () -> inner.version)
        member _.isFirstRun = dispatcher.Send(fun () -> inner.isFirstRun)
        // Fire-and-forget: callers must not wait on a refresh or on shutdown.
        member _.refresh() = dispatcher.Post(fun () -> inner.refresh())
        member _.regroupApplications paths = dispatcher.Post(fun () -> inner.regroupApplications paths)
        member _.shutdown() = dispatcher.Post(fun () -> inner.shutdown())
        member _.setWindowNameOverride value = dispatcher.Send(fun () -> inner.setWindowNameOverride value)
        // Reads an immutable snapshot; called by tab strips on every title change.
        member _.getWindowNameOverride hwnd = inner.getWindowNameOverride hwnd
        member _.getTabIconLayout hwnd = inner.getTabIconLayout hwnd
        member _.setTabIconLayouts(windows,layout) = dispatcher.Send(fun () -> inner.setTabIconLayouts(windows,layout))
        member _.getTabIcon hwnd = inner.getTabIcon hwnd
        member _.setTabIcons(windows,path) = dispatcher.Send(fun () -> inner.setTabIcons(windows,path))
        member _.getTabColorOverride hwnd = inner.getTabColorOverride hwnd
        member _.setTabColorOverrides values = dispatcher.Send(fun () -> inner.setTabColorOverrides values)
        member _.getTabColor(hwnd,peers) = dispatcher.Send(fun () -> inner.getTabColor(hwnd,peers))
        member _.getTabColors(hwnds,peers) = dispatcher.Send(fun () -> inner.getTabColors(hwnds,peers))
        member _.getGroupColor hwnd = dispatcher.Send(fun () -> inner.getGroupColor hwnd)
        member _.setGroupColor value = dispatcher.Send(fun () -> inner.setGroupColor value)
        member _.canKeepGroupColor hwnd = dispatcher.Send(fun () -> inner.canKeepGroupColor hwnd)
        member _.handMadeGroups() = dispatcher.Send(fun () -> inner.handMadeGroups())
        member _.ungroupHandMade id = dispatcher.Send(fun () -> inner.ungroupHandMade id)
        member _.groupIcon hwnd = dispatcher.Send(fun () -> inner.groupIcon hwnd)
        member _.setGroupIcon(hwnd,path) = dispatcher.Send(fun () -> inner.setGroupIcon(hwnd,path))
        member _.appWindows = dispatcher.Send(fun () -> inner.appWindows)
        member _.autoGroupingForApp path = dispatcher.Send(fun () -> inner.autoGroupingForApp path)
        member _.setAutoGroupingEnabled path enabled = dispatcher.Send(fun () -> inner.setAutoGroupingEnabled path enabled)
        member _.tabAppearanceInfo = dispatcher.Send(fun () -> inner.tabAppearanceInfo)
        member _.setHotKey key value = dispatcher.Send(fun () -> inner.setHotKey key value)
        member _.tabMenuState path = dispatcher.Send(fun () -> inner.tabMenuState path)
        member _.getHotKey key = dispatcher.Send(fun () -> inner.getHotKey key)
        // Starting a program can take a while; the tab menu must not wait for it.
        member _.newTab hwnd = dispatcher.Post(fun () -> inner.newTab hwnd)
        member _.activateWindow hwnd = dispatcher.Post(fun () -> inner.activateWindow hwnd)
        member _.suspendTabMonitoring() = dispatcher.Send(fun () -> inner.suspendTabMonitoring())
        member _.resumeTabMonitoring() = dispatcher.Send(fun () -> inner.resumeTabMonitoring())
        member _.llMouse = dispatcher.Send(fun () -> inner.llMouse)
        member _.windowCandidates target = dispatcher.Send(fun () -> inner.windowCandidates target)
        member _.switchGroupWindows hwnd = dispatcher.Post(fun () -> inner.switchGroupWindows hwnd)
        member _.toggleSearch scope = dispatcher.Post(fun () -> inner.toggleSearch scope)
        member _.saveGroupTemplate hwnd = dispatcher.Post(fun () -> inner.saveGroupTemplate hwnd)
        member _.openGroupTemplate id = dispatcher.Post(fun () -> inner.openGroupTemplate id)
        member _.editGroupTemplate id = dispatcher.Post(fun () -> inner.editGroupTemplate id)
        member _.saveWorkspace() = dispatcher.Post(fun () -> inner.saveWorkspace())
        member _.restoreWorkspace() = dispatcher.Post(fun () -> inner.restoreWorkspace())
        member _.restoreWorkspaceNamed name = dispatcher.Post(fun () -> inner.restoreWorkspaceNamed name)
        member _.moveTabTargets windows = dispatcher.Send(fun () ->
            inner.moveTabTargets windows |> List.map(fun (name,apps,move) -> name,apps,(fun () -> dispatcher.Post(move))))
        member _.detachTab hwnd = dispatcher.Post(fun () -> inner.detachTab hwnd)
        member _.editGroups hwnd = dispatcher.Post(fun () -> inner.editGroups hwnd)
        member _.windowShortcuts() = dispatcher.Send(fun () -> inner.windowShortcuts())
        member _.setWindowShortcut shortcut = dispatcher.Send(fun () -> inner.setWindowShortcut shortcut)
        member _.customCommands() = dispatcher.Send(fun () -> inner.customCommands())
        member _.saveCustomCommand command = dispatcher.Send(fun () -> inner.saveCustomCommand command)
        member _.deleteCustomCommand id = dispatcher.Send(fun () -> inner.deleteCustomCommand id)
        member _.groupShortcuts() = dispatcher.Send(fun () -> inner.groupShortcuts())
        member _.setGroupShortcut shortcut = dispatcher.Send(fun () -> inner.setGroupShortcut shortcut)
        member _.shortcutHolder code =
            dispatcher.Send(fun () -> inner.shortcutHolder code)
            |> Option.map(fun holder ->
                { holder with
                    release=(fun () -> dispatcher.Send(fun () -> holder.release()))
                    restore=(fun () -> dispatcher.Send(fun () -> holder.restore())) })

type DispatchedFilterService(inner:IFilterService, dispatcher:IDispatcher) =
    interface IFilterService with
        member _.isAppWindow hwnd = dispatcher.Send(fun () -> inner.isAppWindow hwnd)
        member _.isAppWindowStyle hwnd = dispatcher.Send(fun () -> inner.isAppWindowStyle hwnd)
        member _.isTabbableWindow hwnd = dispatcher.Send(fun () -> inner.isTabbableWindow hwnd)
        member _.isTabbingEnabledForAllProcessesByDefault
            with get() = dispatcher.Send(fun () -> inner.isTabbingEnabledForAllProcessesByDefault)
            and set value = dispatcher.Send(fun () -> inner.isTabbingEnabledForAllProcessesByDefault <- value)
        member _.setIsTabbingEnabledForProcess path enabled = dispatcher.Send(fun () -> inner.setIsTabbingEnabledForProcess path enabled)
        member _.setIsTabbingEnabledForProcesses paths enabled = dispatcher.Send(fun () -> inner.setIsTabbingEnabledForProcesses paths enabled)
        member _.getIsTabbingEnabledForProcess path = dispatcher.Send(fun () -> inner.getIsTabbingEnabledForProcess path)

type DispatchedManagerView(inner:IManagerView, dispatcher:IDispatcher) =
    interface IManagerView with
        member _.show() = dispatcher.Send(fun () -> inner.show())
        member _.show(view:SettingsViewType) = dispatcher.Send(fun () -> inner.show(view))
        member _.showSetting id = dispatcher.Send(fun () -> inner.showSetting id)
        member _.editGestureAction title current apply = dispatcher.Send(fun () -> inner.editGestureAction title current apply)

type WtServiceProvider() =
    inherit ServiceProvider()
    member this.program = this.get<IProgram>()
    member this.desktop = this.get<IDesktop>()
    member this.managerView = this.get<IManagerView>()
    member this.filter = this.get<IFilterService>()
    member this.settings = this.get<ISettings>()
    member this.dragDrop = this.get<IDragDrop>()
    member this.openResource(name) = typeof<WtServiceProvider>.Assembly.GetManifestResourceStream(name)
    member this.openIcon(name) = new Icon(this.openResource(name))

[<AutoOpen>]
module GS =
    let Services = WtServiceProvider()

/// The app's own colour picker, which the settings editors draw: menus and commands compiled
/// before them open it through here. The program sets it at start.
module ColorPicker =
    /// Centred over a window's bounds, from a colour: each colour as it is picked, then whether
    /// the last was kept (Cancel or Esc gives false).
    let mutable show : Rectangle -> (bool*ThemeColorToken) -> (ThemeColorToken -> unit) -> (bool -> unit) -> unit =
        fun _ _ _ closed -> closed false
