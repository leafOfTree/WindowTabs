namespace Bemo
open System

/// What applying a plan did, told once every group has settled.
type GroupEditorOutcome = {
    /// Windows that joined a group.
    joined: Set<IntPtr>
    /// Groups made.
    made: int
    /// Windows taken out to stand on their own.
    detached: int
    /// Windows asked to close, from the bin.
    closed: int
    /// Windows that were to join a group and could not: gone meanwhile, or their group was.
    skipped: IntPtr list }
with
    member this.moved = this.joined.Count
    /// A window can change both desktop and group in the same save.
    member this.movedIncluding transferred = Set.union this.joined transferred |> Set.count

/// Save in the group editor: the plan's steps on the main thread, which owns membership; each
/// group's order and layout on its own thread once its windows have arrived. The main thread
/// never waits on a group's; the groups post back through the main invoker.
module GroupEditorApply =
    /// The desktop's groups still at work.
    let private liveGroups() =
        Services.desktop.groups.list |> List.choose(fun group ->
            match group with
            | :? GroupInfo as info when not info.isExited && not info.isRetiring -> Some info
            | _ -> None)
    let private groupOf (groups:GroupInfo list) hwnd = groups |> List.tryFind(fun info -> (info :> IGroup).windows.contains((=) hwnd))

    /// Runs the plan; `finished` is called on the main thread once every group has settled.
    /// A late arrival follows its closest surviving neighbour without reordering live tabs.
    let insertArrival hwnd wanted live =
        let rest = live |> List.filter ((<>) hwnd)
        let before,after = List.splitAt (List.findIndex ((=) hwnd) wanted) wanted
        let index h = List.tryFindIndex ((=) h) rest
        let slot =
            List.rev before |> List.tryPick index |> Option.map ((+) 1)
            |> Option.orElseWith(fun () -> after |> List.tail |> List.tryPick index)
            |> Option.defaultValue rest.Length
        List.insertAt slot hwnd rest

    let private apply (arrival:GroupDraft option) draggedOut afterDrop (temporary:Set<IntPtr>) (plan:DesktopPlan) (finished:GroupEditorOutcome -> unit) =
        let main = InvokerService.invoker
        let program = Services.program
        let groups = liveGroups()
        let skipped = Collections.Generic.List<IntPtr>()
        let joined = Collections.Generic.HashSet<IntPtr>()
        let made = ref 0
        // The run itself, then one per group with work queued.
        let pending = ref 1
        let closing = plan.closing |> List.filter WinUserApi.IsWindow
        program.suspendTabMonitoring()
        let settle() =
            pending.Value <- pending.Value-1
            if pending.Value=0 then
                program.resumeTabMonitoring()
                finished {joined=set joined; made=made.Value; detached=plan.detached.Length; closed=closing.Length; skipped=List.ofSeq skipped}
        for hwnd in plan.detached do program.detachTab hwnd
        // Asked as their close buttons ask, so an app with unsaved work can still ask about it;
        // each leaves its group as any closed window does.
        for hwnd in closing do OS().windowFromHwnd(hwnd).close()
        for step in plan.groups do
            let joining,gone = step.joining |> List.partition WinUserApi.IsWindow
            skipped.AddRange gone
            let target =
                match step.group with
                | Some strip -> groups |> List.tryFind(fun info -> info.hwnd=strip)
                | None when joining.IsEmpty -> None
                | None ->
                    match Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar") :?> bool) with
                    | :? GroupInfo as info -> made.Value <- made.Value+1; Some info
                    | _ -> None
            match target with
            | None -> skipped.AddRange joining
            | Some target ->
                pending.Value <- pending.Value+1
                // Once every window handed over from another group is in: the order and the
                // layout, queued behind the windows added from no group.
                let apply() =
                    target.invokeGroup(fun () ->
                        if not target.isExited then
                            if joining |> List.exists (step.appArrivals.Contains >> not) then target.group.isManual <- true
                            let unchanged =
                                arrival |> Option.forall(fun prior ->
                                    let expected = GroupDraft.toLayout prior :: (GroupDraft.savedOthers prior |> List.map Parked)
                                    let trees layouts = layouts |> List.choose SplitView.layoutOf |> List.map(fun s -> s.tree)
                                    trees target.group.layouts = trees expected)
                            step.layout |> Option.filter(fun _ -> unchanged) |> Option.iter(fun layout ->
                                let split = SplitView.prune target.group.windows.contains layout |> SplitView.layoutOf
                                // Only an editor snapshot can clear a split. A dragged pair may arrive as one tab.
                                if split.IsSome || step.parkedLayouts.IsSome || layout=GroupLayout.Single then
                                    target.group.execute(ReplaceLayout split,?parkedLayouts=step.parkedLayouts))
                            // SetTabOrder keeps panes together, so it needs the layout being saved.
                            target.group.ts.withUpdate(fun () ->
                                if step.reorder then
                                    let order =
                                        match arrival,joining with
                                        | Some _,[hwnd] -> insertArrival hwnd step.tabs target.group.lorder.list
                                        | _ -> step.tabs
                                    target.group.run(SetTabOrder order)
                                step.stackChange |> Option.iter target.group.ts.applyStackEdits
                                afterDrop target.group.ts)
                        main.asyncInvoke settle)
                let waiting = ref 0
                let arrived hwnd added =
                    main.asyncInvoke(fun () ->
                        if added then joined.Add hwnd |> ignore else skipped.Add hwnd
                        waiting.Value <- waiting.Value-1
                        if waiting.Value=0 then apply())
                for hwnd in joining do
                    match groupOf groups hwnd with
                    | Some source when source.hwnd<>target.hwnd ->
                        waiting.Value <- waiting.Value+1
                        target.addAfterDetaching(source,hwnd,afterAdd=arrived hwnd,draggedOut=draggedOut)
                    | Some _ -> ()
                    | None ->
                        if temporary.Contains hwnd then target.allowTemporaryTab hwnd
                        joined.Add hwnd |> ignore
                        (target :> IGroup).addWindow(hwnd,false)
                if waiting.Value=0 then apply()
        settle()

    let runWithTemporaryTabs temporary plan finished = apply None false ignore temporary plan finished
    let attachArrival prior temporary step finished =
        apply (Some prior) false ignore temporary {groups=[step];detached=[];closing=[];releaseManual=Map.empty} finished
    let run plan finished = runWithTemporaryTabs Set.empty plan finished

    /// A batch torn off to the desktop must not activate the source's successor on removal.
    let drop (step:GroupPlan) stacks separate finished =
        let afterDrop (strip:TabStrip) =
            // An explicitly extracted member must not disappear into an automatic destination stack.
            if separate then strip.editStack(RemoveFromStack(List.map Tab step.joining)) |> ignore
            elif not (List.isEmpty stacks) then strip.acceptStacks stacks
        apply None step.group.IsNone afterDrop Set.empty {groups=[step]; detached=[]; closing=[]; releaseManual=Map.empty} finished
