namespace Bemo

open System

/// The caller chooses the destination. All transfers go through the same main-STA
/// snapshot and wait for the source STA to release its native ownership.
module GroupPlacement =
    let live (group:GroupInfo) = not group.isExited && not group.isRetiring

    let transfer (destination:IGroup) (owner:IGroup option) hwnd =
        match owner with
        | Some source when obj.ReferenceEquals(source,destination) -> ()
        | Some source -> (destination :?> GroupInfo).addAfterDetaching(source :?> GroupInfo,hwnd)
        | None -> destination.addWindow(hwnd,false)

    let attach (destination:IGroup) hwnd =
        let owner = Services.desktop.groups.list |> List.tryFind(fun group ->
            not (obj.ReferenceEquals(group,destination)) && group.windows.contains((=) hwnd))
        transfer destination owner hwnd

    /// A staged add is visible to discovery before it is a real tab.
    let readMembers (group:GroupInfo) (reply:Set<IntPtr> -> unit) =
        if not (live group) then false else
        let dispatcher = InvokerService.invoker :> IDispatcher
        group.invokeGroup(fun () ->
            let members = Set.ofList group.group.lorder.list
            dispatcher.Post(fun () -> reply members))
        true

    let requestMembers (group:GroupInfo) reply =
        not group.hasPendingAdds && readMembers group reply
