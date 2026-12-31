#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.IO
open System.Threading
open System.Windows.Forms
open Bemo

let check condition message = if not condition then failwith message
let toggleRow (editor:GroupEditorForm) index =
    let r = editor.Layout.rows.[index].toggle
    let p = Point(r.X+r.Width/2,r.Y+r.Height/2)
    editor.MouseDown p
    editor.MouseUp p
let sameColor (expected:Color) (actual:Color) = expected.ToArgb()=actual.ToArgb()
/// Checks the state it saw rather than asking again, which can catch a later change.
let pumpUntil description predicate =
    let clock = Diagnostics.Stopwatch.StartNew()
    let mutable satisfied = predicate()
    while not satisfied && clock.ElapsedMilliseconds < 10000L do
        Application.DoEvents()
        Thread.Sleep(5)
        satisfied <- predicate()
    check satisfied description

/// Exercise movement with a shell model on the hidden Win32 desktop. It has no
/// Explorer, so a live shell move there would only test missing registration.
let checkDesktopTransfers() =
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let first,second,third = IntPtr 301,IntPtr 302,IntPtr 303
    let source = {strip=Some(IntPtr 200);members=[first;second];origin=a;destination=b}
    let other = {strip=Some(IntPtr 201);members=[third];origin=c;destination=a}
    let initial = Map.ofList [first,a;second,a;third,c]
    let mutable positions = initial
    let attempted = ResizeArray<IntPtr * Guid>()
    let move h _ id =
        attempted.Add(h,id)
        positions <- positions.Add(h,id)
        true
    let shell =
        {available=set [c;b;a];location=(fun h -> positions.TryFind h)
         eligible=(fun _ _ _ -> true);move=move}
    let run handler =
        attempted.Clear()
        positions <- initial
        EditorDesktopTransfer.run handler [source;other]
    check (run shell=MovedToDesktop && positions=Map.ofList [first,b;second,b;third,a])
          "An intact batch did not follow desktop IDs after a reorder"
    for invalid in
        [{shell with available=set [a;b]}
         {shell with eligible=(fun h _ _ -> h<>third)}
         {shell with eligible=(fun h _ _ -> if h=second then failwith "shell exited" else true)}] do
        check (run invalid=DesktopMoveFailed && attempted.Count=0 && positions=initial)
              "A stale destination or unavailable member started a partial transfer"
    check (run {shell with location=(fun h -> if h=third then None else positions.TryFind h)}=DesktopMoveIncomplete (set [third]) && attempted.Count=0)
          "A missing source was silently accepted"
    let failLast h src dst =
        move h src dst |> ignore
        if h=third && dst=a then failwith "disconnected after move"
        true
    check (run {shell with move=failLast}=DesktopMoveFailed && positions=initial &&
           List.ofSeq attempted=[first,b;second,b;third,a;third,c;second,a;first,a])
          "Rollback ignored a window whose failing shell call actually moved it"
    let lie h src dst = if h=second && dst=b then true else move h src dst
    check (run {shell with move=lie}=DesktopMoveFailed && positions=initial)
          "An HRESULT without verified placement was reported as success"
    let partial h src dst = if (h=first && dst=a) || (h=second && dst=b) then false else move h src dst
    check (run {shell with move=partial}=DesktopMoveIncomplete(set [first]) && positions.[first]=b)
          "An incomplete rollback was reported as safe to retry"
    attempted.Clear()
    check (EditorDesktopTransfer.run shell [source;source]<>MovedToDesktop && attempted.Count=0)
          "The same native window could appear twice in a transaction"
    check (VirtualDesktopSession.KnownBuild 26300 && VirtualDesktopSession.KnownBuild 19045 &&
           not (VirtualDesktopSession.KnownBuild 22000) && not (VirtualDesktopSession.KnownBuild 99999))
          "Unsupported COM layouts must not receive internal desktop calls"

    // Explorer can finish after the editor has fallen back to its local view.
    let replies = ResizeArray<int>()
    use release = new ManualResetEventSlim()
    use waiting = new ManualResetEventSlim()
    let worker (token:CancellationToken) =
        waiting.Set()
        release.Wait(5000) |> ignore
        if token.IsCancellationRequested then 1 else 2
    EditorDesktopWorker.run 60 0 worker replies.Add
    check (waiting.Wait 2000) "The shell worker did not start"
    pumpUntil "A stalled shell kept the editor waiting" (fun () -> replies.Count=1)
    EditorDesktopWorker.run 100 3 (fun _ -> 4) replies.Add
    check (List.ofSeq replies=[0;3]) "A second shell request piled up behind a timeout"
    release.Set()
    let mutable retrying = false
    pumpUntil "The desktop worker did not recover" (fun () ->
        if not retrying then
            retrying <- true
            EditorDesktopWorker.run 1000 -1 (fun _ -> 5) (fun value ->
                if value = -1 then retrying <- false else replies.Add value)
        replies.Contains 5)
    check (List.ofSeq replies=[0;3;5]) "A late result changed the editor after fallback"

/// Exercise the real group STA and the main-thread monitoring guard on the hidden
/// desktop. Only Explorer's observations and writes are substituted.
let checkGroupDesktopSave (group:GroupInfo) (first:IntPtr) second loose (suspended:int ref) =
    let a,b = Guid.NewGuid(),Guid.NewGuid()
    let members = [first;second]
    let move = {strip=Some group.hwnd;members=members;origin=a;destination=b}
    let draft = DesktopDraft.ofDesktop [GroupDraft.ofGroup group.hwnd members Set.empty Single] [loose]
    let original = Map.ofList [first,a;second,a;loose,a]
    let data =
        {desktops={visible=a;tabs=[a,"A";b,"B"];locations=original;movable=set (loose::members)}
         identities=original |> Map.map(fun h _ -> EditorDesktopInventory.identity h)}
    let mutable positions = original
    let mutable writes = 0
    let mutable invalidated = Set.empty
    let mutable readAfterMove = false
    let report h =
        if positions.[first]=b then readAfterMove <- true
        positions.TryFind h
    let write h _ dest =
        check (suspended.Value=1) "A native desktop write ran outside the monitoring guard"
        writes <- writes+1
        positions <- positions.Add(h,dest)
        true
    let save before after moves read update =
        positions <- original
        writes <- 0
        invalidated <- Set.empty
        readAfterMove <- false
        let provider =
            {reported=read
             connect=(fun _ -> Some {available=set [a;b];location=(fun h -> positions.TryFind h)
                                     eligible=(fun _ _ _ -> true);move=update})}
        let result = ref None
        let invalidate h =
            VirtualDesktop.forget h
            invalidated <- invalidated.Add h
        EditorDesktopTransfer.applyWith provider data (Map.ofList [group.hwnd,group]) (before,after) moves [loose] invalidate
            (fun value -> result.Value <- Some value)
        pumpUntil "Moving a group never resumed monitoring" (fun () -> result.Value.IsSome)
        check (suspended.Value=0 && not group.isMovingDesktop) "A desktop move leaked the monitoring suspension"
        result.Value.Value
    let apply plan = save draft draft [plan]
    try
        check (apply {move with destination=Guid.NewGuid()} report write=DesktopMoveFailed && writes=0 && invalidated.IsEmpty)
              "A vanished destination touched the native group"
        let tab = {move with members=[first]}
        let extracted = DesktopDraft.newGroup first draft
        let stale = DesktopDraft.edit 0 (GroupDraft.removeWindow second) draft
        check (save stale extracted [tab] report write=DesktopMoveFailed && writes=0)
              "A stale group membership passed the final check"
        check (apply {move with strip=Some IntPtr.Zero} report write=DesktopMoveFailed && writes=0)
              "An uninitialized strip was allowed to move windows"
        let ungrouped = {move with strip=None;members=[loose]}
        check (apply {tab with strip=None} report write=DesktopMoveFailed && writes=0)
              "A grouped tab passed as a loose window"
        check (apply ungrouped report write=MovedToDesktop && writes=1 && positions=original.Add(loose,b) &&
               invalidated=set [loose]) "A loose window did not move without a taskbar group"
        let changedSibling h = if h=second then Some b else report h
        check (save draft extracted [tab] changedSibling write=DesktopMoveFailed && writes=0)
              "The source changed desktops but a partial group move still ran"
        let refuseLoose h src dest = if h=loose then false else write h src dest
        check (save draft extracted [tab;ungrouped] report refuseLoose=DesktopMoveFailed && writes=2 &&
               positions=original && invalidated=set [first;loose])
              "A refusal after a single-tab move left a partial result or touched its sibling"
        check (save draft extracted [tab] report write=MovedToDesktop && writes=1 && positions=original.Add(first,b) &&
               invalidated=set [first] && not group.group.isManual && not group.hasPendingAdds)
              "Moving one tab moved another window or marked the remaining group as manual"
        let failSecond h src dest = if h=second then false else write h src dest
        check (apply move report failSecond=DesktopMoveFailed && writes=2 && positions=original && invalidated=set members &&
               members |> List.forall(fun h -> VirtualDesktop.groupingDesktopId h=Some a))
              "A rollback did not restore the windows and republish their source desktop"
        let wrongAfterRollback h = if h=first && writes=2 then Some b else report h
        check (apply move wrongAfterRollback failSecond=DesktopMoveIncomplete(set [first]) && positions=original &&
               VirtualDesktop.groupingDesktopId first<>Some a)
              "A rebuilt taskbar button contradicted the rollback but the editor treated it as verified"
        let stale h = if h=loose && positions.[first]=b then Some b else report h
        check (apply move stale write=DesktopMoveIncomplete (set [loose]) && readAfterMove && invalidated.Contains loose &&
               not group.group.isManual && (group :> IGroup).windows.list=members)
              "A window moved during Save was still eligible for a dependent edit"
        let wrongOwner h = if h=first && positions.[first]=b then Some a else report h
        check (apply move wrongOwner write=DesktopMoveIncomplete(set [first]))
              "A restored taskbar owner on the wrong desktop passed verification"
        check (apply move report write=MovedToDesktop && readAfterMove && group.group.isManual &&
               members |> List.forall(fun h -> positions.[h]=b && VirtualDesktop.groupingDesktopId h=Some b))
              "An explicitly moved group lost its confirmed desktop or protection against automatic merging"
    finally
        group.group.isManual <- false
        for h in loose::members do VirtualDesktop.forget h

/// A desktop switch operates only on the editor. A failed shell call can still
/// have changed the desktop, so verify both records before deciding to roll back.
let checkDesktopSwitch() =
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let mutable current,editor = a,a
    let places = ResizeArray<Guid>()
    let switches = ResizeArray<Guid * Guid>()
    let place id =
        places.Add id
        editor <- id
        true
    let show src dst =
        switches.Add(src,dst)
        current <- dst
        true
    let shell = {current=(fun () -> Some current);editor=(fun () -> Some editor);moveEditor=place;switch=show}
    let run handler target token =
        current <- a
        editor <- a
        places.Clear()
        switches.Clear()
        EditorDesktopSwitch.run handler target token
    let normal handler = run handler b CancellationToken.None
    check (normal shell=Some b && List.ofSeq places=[b] && List.ofSeq switches=[a,b] && editor=b)
          "A switch did not bring the editor to the requested desktop"
    for id in [Guid("C2DDEA68-66F2-4CF9-8264-1BFD00FBBBAC");Guid("BB64D5B7-4DE3-4AB2-A87C-DB7601AEA7DC")] do
        let stationary = {shell with editor=(fun () -> Some id)}
        check (normal stationary=Some b && places.Count=0 && List.ofSeq switches=[a,b])
              "A pinned editor was relocated instead of staying on every desktop"
        check (normal {stationary with switch=(fun _ _ -> false)}=Some a && places.Count=0)
              "A refused switch tried to move a pinned editor back"
        let pinDuringMove _ = editor <- id; false
        check (normal {shell with moveEditor=pinDuringMove}=Some b && editor=id && List.ofSeq switches=[a,b])
              "Pinning during the first click lost the switch request"
    check (run shell a CancellationToken.None=Some a && places.Count=0 && switches.Count=0)
          "Selecting the current desktop moved a window"
    for source in [None;Some c] do
        check (normal {shell with editor=(fun () -> source)}=Some a && places.Count=0 && switches.Count=0)
              "A stale editor desktop was ignored"
    check (normal {shell with moveEditor=(fun _ -> false)}=Some a && editor=a && switches.Count=0)
          "A rejected editor move initiated a switch"
    check (normal {shell with moveEditor=(fun id -> place id |> ignore; id=a)}=Some a &&
           List.ofSeq places=[b;a] && switches.Count=0)
          "A failed public move that took effect stranded the editor"
    check (normal {shell with editor=(fun () -> if editor=a then Some a else None)}=Some a &&
           List.ofSeq places=[b;a] && switches.Count=0)
          "Losing the editor's desktop record during a move stranded the editor"
    check (normal {shell with switch=(fun _ _ -> false)}=Some a && editor=a && List.ofSeq places=[b;a])
          "A rejected switch left the draft on the target desktop"
    check (normal {shell with switch=(fun src dst -> show src dst |> ignore; failwith "late error")}=Some b &&
           editor=b && List.ofSeq places=[b])
          "A late shell error undid a confirmed switch"
    use cancelled = new CancellationTokenSource()
    let cancel id = cancelled.Cancel(); place id
    check (run {shell with moveEditor=cancel} b cancelled.Token=Some a && editor=a && switches.Count=0)
          "Cancellation between moving the editor and switching lost the draft"
    check (run shell b cancelled.Token=Some a && places.Count=0 && switches.Count=0)
          "A closed editor started a new switch"
    printfn "PASS: desktop switch verification, refusal, cancellation and rollback."

let checkDesktopIcons() =
    let x,y,z,t,w = IntPtr 1,IntPtr 2,IntPtr 3,IntPtr 4,IntPtr 5
    let group = GroupDraft.ofGroup (IntPtr 123) [x;y;z] Set.empty Single
    let page = DesktopDraft.ofDesktop [group] [t;w]
    let app h = if h=x || h=y then "Terminal" else string h
    let collect = EditorDesktopIcons.collect app Some
    check (collect page=([x;z;t],true)) "A fourth app did not mark the desktop icon overflow"
    check (collect {page with loose=[t]}=([x;z;t],false)) "A repeated app caused a false overflow for three apps"
    let grouped = [group;GroupDraft.ofGroup (IntPtr 124) [t] Set.empty Single;GroupDraft.ofGroup (IntPtr 125) [w] Set.empty Single]
    check (collect (DesktopDraft.ofDesktop grouped [])=([x;t;w],true)) "One group displaced the icons of later groups"
    let count = Strings.GroupEditor.desktopCount
    check ((count 10 16).zh="10 组" && (count 1 0).en="1 group" && (count 2 0).en="2 groups" &&
           (count 0 3).zh=(Strings.GroupEditor.windows 3).zh && (count 0 0).zh=Strings.GroupEditor.emptyDesktop.zh)
          "The desktop badge repeated the full title or confused loose windows with an empty desktop"
    let delayed h = if h=x then None else Some h
    check (EditorDesktopIcons.collect app delayed page=([y;z;t],true)) "An unloaded icon hid a later icon for the same app"
    check (EditorDesktopIcons.forDrag app (fun _ -> None) group.tabs=[None] &&
           EditorDesktopIcons.forDrag app delayed group.tabs=[Some y;Some z])
          "The drag label lost its group mark or kept it alongside available app icons"
    check (collect {page with groups=[];loose=[w];closing=[x]}=([w],false)) "A closed or moved window left its icon behind"
    check (collect (DesktopDraft.ofDesktop [] [])=([],false)) "An empty desktop displayed a stale icon"
    let contract name = typeof<VirtualDesktopSession>.GetNestedType(name,Reflection.BindingFlags.NonPublic)
    let slot name methodName =
        Runtime.InteropServices.Marshal.GetComSlotForMethodInfo((contract name).GetMethod(methodName))
    for manager in ["IManager10";"IManager11"] do
        check (slot manager "SwitchDesktop"=9 && isNull ((contract manager).GetMethod("SwitchDesktopWithAnimation")))
              "A desktop click could start a whole-screen slide that carries the pinned editor"
    check (slot "IManager10" "CreateDesktop"=10 && slot "IManager10" "RemoveDesktop"=11 &&
           slot "IManager11" "CreateDesktop23H2"=10 && slot "IManager11" "RemoveDesktop23H2"=12 &&
           slot "IManager11" "CreateDesktop24H2"=11 && slot "IManager11" "RemoveDesktop24H2"=13)
          "Creating or removing a desktop could call a different shell method"
    check (slot "IDesktop11" "GetName"=5 && slot "IManager11" "SetDesktopName23H2"=15 &&
           slot "IManager11" "SetDesktopName24H2"=16 && VirtualDesktopSession.SupportsRename 22631 &&
           VirtualDesktopSession.SupportsRename 26300 && not (VirtualDesktopSession.SupportsRename 19045) &&
           not (VirtualDesktopSession.SupportsRename 26099) && not (VirtualDesktopSession.SupportsRename 99999))
          "A desktop rename could use the wrong shell contract"
    check (slot "IPinnedViews" "IsViewPinned"=6 && slot "IPinnedViews" "PinView"=7 && slot "IPinnedViews" "UnpinView"=8 &&
           isNull(VirtualDesktopSession.KeepEditorVisible(IntPtr.Zero,ignore)))
          "An invalid editor handle or application-wide pin was accepted"
    printfn "PASS: desktop icon sampling, single-window pinning and direct desktop switch contracts."


let checkDesktopRename() =
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let hwnd = IntPtr 951
    let row = GroupDraft.ofGroup (IntPtr 952) [hwnd] Set.empty Single
    let draft = DesktopDraft.ofDesktop [row] []
    let windows = [{hwnd=hwnd;name="Test";icon=None;minimized=false}]
    let desktops = {visible=a;tabs=[a,"Work";b,"Work";c,""];locations=Map.ofList [hwnd,a];movable=set [hwnd]}
    let writes = ResizeArray<Guid * string * string * CancellationToken * (string option -> unit)>()
    let rename id current name token done' = writes.Add(id,current,name,token,done')
    let switches = ResizeArray<Guid * (Guid option -> unit)>()
    let visit _ id _ _ done' = switches.Add(id,done')
    let create request =
        let manage _ _ _ _ = failwith "Unexpected desktop change"
        let editor = GroupEditorForm(draft,[],windows,None,desktops=desktops,manageDesktops=manage,previews=false,switchDesktop=visit,?renameDesktop=request)
        editor.Show()
        Application.DoEvents()
        let host = Form.FromHandle editor.Handle
        let button (id:Guid) = host.Controls.Find("Desktop-"+id.ToString("N"),true).[0] :?> RadioButton
        let field = host.Controls.Find("DesktopName",true).[0] :?> TextBox
        editor,button,field
    let doubleClick (button:RadioButton) =
        button.PerformClick()
        let xy = IntPtr(((button.Height/2) <<< 16) ||| Dpi.scale 14)
        WinUserApi.SendMessage(button.Handle,WindowMessages.WM_LBUTTONDBLCLK,IntPtr 1,xy) |> ignore
        WinUserApi.SendMessage(button.Handle,WindowMessages.WM_LBUTTONUP,IntPtr.Zero,xy) |> ignore
        Application.DoEvents()
    let editor,button,field = create (Some rename)
    let key (key:Keys) =
        let mutable msg = Message.Create(field.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int key),IntPtr.Zero)
        check (field.PreProcessMessage(&msg)) "The desktop field did not handle its keyboard command"
    let finish index expected result =
        let id,old,name,token,done' = writes.[index]
        check ((id,old,name)=expected && not token.IsCancellationRequested) "A rename used a display suffix or the wrong desktop ID"
        done' result
    let footer() =
        use bitmap = new Bitmap(editor.Size.Width,editor.Size.Height)
        editor.Paint bitmap
        [| for y in bitmap.Height-Dpi.scale 46..2..bitmap.Height-1 do
               for x in 0..3..bitmap.Width/2 do yield bitmap.GetPixel(x,y).ToArgb() |]
    let before = footer()
    let frame = editor.Bounds,editor.DesktopTabs
    check ((button a).Text="Work (1)" && (button b).Text="Work (2)") "Duplicate desktop names were ambiguous"
    doubleClick (button a)
    check (field.Visible && field.Focused && field.SelectedText="Work" && switches.Count=0) "Double-click did not edit the raw desktop name inline"
    check (field.AccessibleDescription=tr Strings.GroupEditor.renameDesktopHint && footer()<>before &&
           (editor.Bounds,editor.DesktopTabs)=frame) "The immediate rename hint was missing or shifted the editor"
    field.Text <- "Cancelled"
    key Keys.Escape
    check (not field.Visible && not editor.IsClosed && writes.Count=0 && footer()=before)
          "Escape renamed the desktop, left a stale hint or dismissed the whole editor"
    editor.Press Keys.F2
    check (field.Focused && not editor.NameBox.Visible) "F2 on a desktop renamed a window"
    field.Text <- "  "
    key Keys.Enter
    check (not field.Visible && writes.Count=0) "A blank name overwrote a desktop"
    doubleClick (button b)
    field.Text <- "  资料 & Notes  "
    key Keys.Enter
    check (switches.Count=1 && writes.Count=0 && not field.Visible) "A rename competed with the initial desktop switch"
    snd switches.[0] (Some b)
    check (writes.Count=1 && (button b).Text="Work (2)") "A rename was lost or displayed without confirmation"
    finish 0 (b,"Work","资料 & Notes") (Some "资料 & Notes")
    check ((button a).Text="Work" && (button b).Text="资料 & Notes" && (button b).AccessibleName=(button b).Text &&
           editor.DesktopMoves.IsEmpty && not editor.IsClosed) "A successful rename left stale labels or touched group edits"
    editor.Press(Keys.Control ||| Keys.Shift ||| Keys.Tab)
    let menu = editor.RowMenu 0 |> List.pick(function CmiPopUp m when m.text=tr Strings.GroupEditor.moveToDesktop -> Some m.items.list | _ -> None)
    check (menu |> List.exists(function CmiRegular item -> item.text="资料 & Notes" | _ -> false)) "A destination menu retained the old desktop name"
    doubleClick (button c)
    check (field.Text=tr (Strings.TabSearch.desktop 3)) "An unnamed desktop had no editable default"
    snd switches.[1] (Some c)
    field.Text <- "Later"
    editor.Press(Keys.Control ||| Keys.S)
    finish 1 (c,"","Later") None
    check (not editor.IsClosed && (button c).Text=tr (Strings.TabSearch.desktop 3)) "Failed rename took effect or saved the whole draft"
    doubleClick (button c)
    field.Text <- "Mine"
    key Keys.Enter
    (button a).PerformClick()
    check (switches.Count=2) "A click started a second worker during a rename"
    finish 2 (c,"","Mine") (Some "External")
    check ((button c).Text="External" && switches.Count=3 && fst switches.[2]=a) "A stale name hid an external rename or swallowed a click"
    snd switches.[2] (Some a)
    doubleClick (button a)
    field.Text <- "Discard"
    (button b).Focus() |> ignore
    check (not field.Visible && writes.Count=3) "Losing focus wrote to the system desktop"
    doubleClick (button a)
    field.Text <- "Before close"
    key Keys.Enter
    editor.Close()
    let _,_,_,lifetime,reply = writes.[3]
    check lifetime.IsCancellationRequested "Closing the editor did not cancel a pending rename"
    reply (Some "Before close")
    let other,button,field = create (Some rename)
    try
        let target = button b
        let xy = IntPtr(((target.Height/2) <<< 16) ||| Dpi.scale 14)
        WinUserApi.SendMessage(target.Handle,WindowMessages.WM_RBUTTONDOWN,IntPtr 2,xy) |> ignore
        WinUserApi.SendMessage(target.Handle,WindowMessages.WM_RBUTTONUP,IntPtr.Zero,xy) |> ignore
        Application.DoEvents()
        let menu = OS().windowsInZorder.list |> List.pick(fun window ->
            match Control.FromHandle(window.hwnd) with
            | :? ThemedContextMenu as m when m.Visible -> Some m
            | _ -> None)
        check (menu.Items.Count=2 && menu.Items.[0].Text=tr Strings.GroupEditor.renameDesktopAction &&
               menu.Items.[1].Text=tr Strings.GroupEditor.removeDesktop &&
               menu.Items.[0].Text.EndsWith("…") && not (menu.Items.[1].Text.EndsWith("…")))
              "The desktop menu did not distinguish editing a name from immediate removal"
        let glyph (index:int) =
            let item = menu.Items.[index]
            check (not (isNull item.Image)) "A desktop action lost its icon"
            use image = new Bitmap(item.Image)
            [ for y in 0..image.Height-1 do
                  for x in 0..image.Width-1 do
                      if image.GetPixel(x,y).A>0uy then yield x,y ]
        let pencil,trash = glyph 0,glyph 1
        check (not pencil.IsEmpty && not trash.IsEmpty && pencil<>trash) "Desktop actions need distinct, visible icons"
        menu.Items.[0].PerformClick()
        if menu.Visible then menu.Close(ToolStripDropDownCloseReason.ItemClicked)
        pumpUntil "Right-click rename did not edit the target inline" (fun () -> field.Visible && field.Focused)
        check (field.Parent=target && field.SelectedText="Work" && other.ActiveDesktop=a && other.SystemDesktop=a)
              "Right-click rename changed pages or edited a disambiguation suffix"
        field.Text <- "Reading"
        other.Press Keys.Enter
        finish 4 (b,"Work","Reading") (Some "Reading")
        check (target.Text="Reading" && other.ActiveDesktop=a && other.SystemDesktop=a && switches.Count=3)
              "Renaming an inactive desktop switched to it or wrote the wrong label"
    finally other.Close()
    let fallback,button,field = create None
    doubleClick (button a)
    let offered = fallback.DesktopMenu a |> List.exists(function CmiRegular item -> item.text=tr Strings.GroupEditor.renameDesktopAction | _ -> false)
    check (not offered && not field.Visible && (button a).Text="Work (1)") "An unsupported shell offered a local-only rename"
    fallback.Close()
    printfn "PASS: inline desktop editing, duplicate names, shell confirmation, failure and cancellation."

[<Runtime.InteropServices.DllImport("gdi32.dll")>]
extern uint32 GetPixel(IntPtr dc,int x,int y)

let checkSlideClock() =
    let ui = InvokerService.invoker :> IDispatcher
    for wait in [None; Some(fun () -> false); Some(fun () -> raise (EntryPointNotFoundException()))] do
        let mutable frames = 0
        use clock = new EditorSlideClock(ui,wait,fun () ->
            check ui.CheckAccess "An animation frame left the editor STA"
            frames <- frames+1)
        clock.Start()
        pumpUntil "No timer fallback for a missing compositor clock" (fun () -> frames>=2)
    let mutable signals = 0
    let mutable pulses = 0
    let pulse() =
        Thread.Sleep 8
        Interlocked.Increment(&signals) |> ignore
        true
    do
        use clock = new EditorSlideClock(ui,Some pulse,fun () ->
            check ui.CheckAccess "The compositor worker tried to draw a frame"
            pulses <- pulses+1)
        clock.Start()
        pumpUntil "The compositor clock never drove the slide" (fun () -> pulses>=3)
        check (Volatile.Read(&signals)>=3) "The timer ran ahead of compositor signals"
    // Hold the UI thread until a frame has been queued, then cancel before
    // dispatch. A late signal must never touch a released thumbnail.
    use queued = new ManualResetEventSlim(false)
    let mutable waits = 0
    let mutable rendered = false
    let signal() =
        if Interlocked.Increment(&waits)=1 then true else
        queued.Set()
        false
    use pending = new EditorSlideClock(ui,Some signal,fun () -> rendered <- true)
    pending.Start()
    check (queued.Wait 2500) "The frame worker blocked on the editor"
    (pending :> IDisposable).Dispose()
    Application.DoEvents()
    check (not rendered) "A compositor callback repainted a cancelled slide"
    printfn "PASS: slide clock fallback, editor thread delivery and pending frame cancellation."

let checkBackgroundSlide() =
    checkSlideClock()
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let direction x y = EditorDesktopMotion.direction x y [a,"A";b,"B";c,"C"]
    check (direction a c=Some 1 && direction c b=Some -1 && direction a a=None && direction Guid.Empty c=None)
          "A slide followed a preview page or guessed an unknown desktop"
    let area = Rectangle(-2573,80,2573,1361)
    let right = Rectangle(0,-150,1920,1024)
    let canvas = Rectangle.Union(area,right)
    let spanning = Rectangle(-3100,10,3500,1700)
    // DWM's size can describe the visible frame but rcSource uses outer-window coordinates.
    let maximized = Rectangle.Inflate(area,9,9)
    let normal = Rectangle(-2460,150,784,532)
    let restored = Rectangle(normal.X-8,normal.Y,800,540)
    for visible,outer,inset in [area,maximized,Point(9,9);normal,restored,Point(8,0);right,right,Point.Empty] do
        for size in [visible.Size;outer.Size] do
            let bounds,margin = (EditorDesktopMotion.windowSource visible outer size).Value
            check (bounds=visible && inset=margin) "The slide confused the DWM source size with its origin"
            let work = if visible=right then right else area
            for delta in [0; -317; 251] do
                let dest,crop = (EditorDesktopMotion.thumbnailFrame canvas work bounds margin delta).Value
                check (dest.X+canvas.X=outer.X+crop.X+delta && dest.Y+canvas.Y=outer.Y+crop.Y &&
                       dest.Size=crop.Size && Rectangle(Point.Empty,outer.Size).Contains crop)
                      "An application jumped at the start of a slide or while clipping its border"
    check ((EditorDesktopMotion.windowSource area maximized (Size(300,260))).IsNone)
          "An incompatible DWM image was stretched into the slide"
    for step in [-1;1] do
        let offsets ms reply = EditorDesktopMotion.offsets area.Width step (EditorDesktopMotion.progress ms reply)
        let initial,_ = offsets 0.0 None
        check (step*initial<0 && abs initial<=area.Width/100) "The click did not submit a small moving first frame"
        let adjacent (a:Rectangle) (b:Rectangle) =
            if step=1 then a.Right=b.Left else a.Left=b.Right
        for delay in [0.0;15.0;65.0;220.0] do
            let pending,edge = offsets delay None
            check (abs pending>=abs initial && abs pending<=area.Width/100 && edge-pending=step*area.Width)
                  "Waiting for Explorer uncovered too much of the desktop"
            for bounds,inset in [area,Point(9,9);spanning,Point.Empty] do
                let moving,_ = (EditorDesktopMotion.thumbnailFrame canvas area bounds inset pending).Value
                let strip,crop = (EditorDesktopMotion.edgeFrame canvas area bounds inset pending).Value
                let column = if step=1 then area.Right-1 else area.Left
                check (adjacent moving strip && strip.Width+moving.Width=area.Width &&
                       strip.Top=moving.Top && strip.Height=area.Height &&
                       crop=Rectangle(column-bounds.Left+inset.X,area.Top-bounds.Top+inset.Y,1,area.Height))
                      "The pending desktop leaked wallpaper or sampled pixels outside this display"
            check ((EditorDesktopMotion.edgeFrame canvas area normal Point.Empty pending).IsNone)
                  "A window away from the edge was stretched into the wallpaper"
            check (offsets delay (Some delay)=(pending,edge))
                  "Confirmation restarted the slide or jumped to a different frame"
            let mutable last = abs pending
            let mutable remaining = abs edge
            for ms in 1..int EditorDesktopMotion.duration do
                let old,windows = offsets (delay+float ms) (Some delay)
                check (abs old>=last && abs windows<=remaining && windows-old=step*area.Width)
                      "A frame reversed direction or opened a seam between maximized windows"
                if abs old<area.Width then
                    let a,_ = (EditorDesktopMotion.thumbnailFrame canvas area area (Point(9,9)) old).Value
                    let b,_ = (EditorDesktopMotion.thumbnailFrame canvas area spanning Point.Empty windows).Value
                    check (adjacent a b && a.Width+b.Width=area.Width)
                          "The window crops exposed wallpaper at the moving boundary"
                last <- abs old
                remaining <- abs windows
            check (last=area.Width && remaining=0) "A delayed reply left the slide short of its destination"
        for percent in 0..100 do
            let time = EditorDesktopMotion.duration * float percent/100.0
            let progress = EditorDesktopMotion.progress time (Some 0.0)
            let first,second = EditorDesktopMotion.offsets area.Width step progress
            check (second-first=step*area.Width && step*first<=0 && step*second>=0)
                  "A background slide opened a gap or moved the wrong way"
            let pieces = [first;second] |> List.choose(EditorDesktopMotion.project area spanning)
            check (pieces |> List.sumBy(fun (r,_) -> r.Width) |> (=) area.Width)
                  "The old and new backgrounds did not cover exactly one monitor"
            let neighbour,_ = EditorDesktopMotion.offsets right.Width step progress
            check (abs(float neighbour/float right.Width-float first/float area.Width)<0.001)
                  "Monitors of different widths got out of sync"
            for work,delta in [area,first;right,neighbour] do
                match EditorDesktopMotion.frame canvas work spanning delta with
                | Some (dest,crop) ->
                    let at = Rectangle(dest.X+canvas.X,dest.Y+canvas.Y,dest.Width,dest.Height)
                    let src = Rectangle(crop.X+spanning.X,crop.Y+spanning.Y,crop.Width,crop.Height)
                    check (work.Contains at && work.Contains src && at.X=src.X+delta && at.Y=src.Y)
                          "A spanning window crossed into another display or the taskbar"
                | None -> ()
            for toRect,fromRect in pieces do
                let source = Rectangle(spanning.X+fromRect.X,spanning.Y+fromRect.Y,fromRect.Width,fromRect.Height)
                check (source.Size=toRect.Size && area.Contains source && Rectangle(Point.Empty,area.Size).Contains toRect)
                      "A slide scaled a window or exposed pixels from another monitor"
    // Only create the synthetic shell and compositor on the isolated test desktop.
    if WinUserApi.GetShellWindow()=IntPtr.Zero then
        let screen = Screen.PrimaryScreen
        let area = screen.WorkingArea
        use shell = new Form(FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=screen.Bounds)
        use background = new Form(StartPosition=FormStartPosition.Manual,Bounds=Rectangle(area.Left+20,area.Top+30,310,250))
        use editor = new Form(StartPosition=FormStartPosition.Manual,Bounds=Rectangle(area.Left+100,area.Top+90,380,280))
        shell.Show()
        background.Show()
        editor.Show()
        Application.DoEvents()
        let frame = editor.Bounds
        let make active = new EditorDesktopSlide(editor.Handle,editor.Bounds,[|screen|],shell.Handle,1,active,fun _ -> None)
        use inactive = make (fun () -> false)
        check (not (inactive.Start()) && inactive.Stopped && inactive.Handle=IntPtr.Zero) "An inactive editor created a desktop layer"
        let mutable sample = IntPtr.Zero
        if DwmApi.DwmRegisterThumbnail(editor.Handle,shell.Handle,&sample)=0 then
            DwmApi.DwmUnregisterThumbnail sample |> ignore
            use stale = make (fun () -> true)
            check (stale.Prepare() && not (WinUserApi.IsWindowVisible stale.Handle))
                  "The hidden first frame was displayed during preparation"
            background.Left <- background.Left+8
            check (not (stale.Start()) && stale.Stopped && stale.Handle=IntPtr.Zero && editor.Bounds=frame)
                  "A window moved during the press but its stale position was shown"
            background.Left <- background.Left-8
            use held = make (fun () -> true)
            check (held.Prepare()) "A held press could not prepare a slide"
            Thread.Sleep(int EditorDesktopMotion.waitLimit+10)
            Application.DoEvents()
            check (held.Start() && not held.Stopped) "A long mouse press consumed the shell's switch timeout"
            held.Stop()
            let previous hwnd = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)
            let interruptOrder layer =
                let flags = SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE
                check (WinUserApi.SetWindowPos(background.Handle,editor.Handle,0,0,0,0,flags) && previous layer=background.Handle)
                      "Could not insert a window behind the editor during the switch"
            for repeated in [false;true] do
                use back = new EditorDesktopSlide(editor.Handle,frame,[|screen|],shell.Handle,-1,(fun () -> true),fun _ -> None)
                check (back.Start()) "Could not start a return slide"
                let layer = back.Handle
                interruptOrder layer
                pumpUntil "The pending slide did not recover its position" (fun () -> back.Stopped || previous layer=editor.Handle)
                check (not back.Stopped && editor.Bounds=frame && WinUserApi.GetForegroundWindow()<>layer)
                      "A stacking change before the shell reply cancelled the return slide or disturbed the editor"
                if repeated then
                    interruptOrder layer
                    pumpUntil "The renderer kept competing for stacking order" (fun () -> back.Stopped || previous layer=editor.Handle)
                    check back.Stopped "The same pending slide tried to realign twice"
                else
                    let elapsed = Diagnostics.Stopwatch.StartNew()
                    back.Complete true
                    pumpUntil "The recovered return slide did not end" (fun () -> back.Stopped)
                    check (elapsed.Elapsed.TotalMilliseconds>=EditorDesktopMotion.duration && editor.Bounds=frame)
                          "The recovered return slide ended early or moved the editor"
                check (not (WinUserApi.IsWindow layer)) "The return slide leaked its layer"
            printfn "PASS: a return slide recovers one stacking change while waiting for the shell."

            use overlay = new Form(FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                                   Bounds=Rectangle(area.Left+10,area.Top+10,200,36),Opacity=0.8,ShowInTaskbar=false)
            overlay.Show()
            editor.BringToFront()
            Application.DoEvents()
            use transient = make (fun () -> true)
            check (transient.Start()) "Could not prepare a desktop with a temporary overlay"
            let snapshot = EditorDesktopMotion.snapshot editor.Handle transient.Handle shell.Handle [|area|]
            check (snapshot.[0] |> Array.exists(fun (hwnd,_,opaque) -> hwnd=overlay.Handle && not opaque))
                  "The temporary overlay was missing or suppressed the windows behind it"
            let elapsed = Diagnostics.Stopwatch.StartNew()
            transient.Complete true
            overlay.Close()
            pumpUntil "A disappearing overlay left the slide running" (fun () -> transient.Stopped)
            check (elapsed.Elapsed.TotalMilliseconds>=EditorDesktopMotion.duration && transient.Handle=IntPtr.Zero && editor.Bounds=frame)
                  "A destroyed overlay cancelled the remaining desktop thumbnails"
            printfn "PASS: the slide finishes when a temporary layered window disappears."
            for outcome in ["slide";"cancel";"focus";"timeout"] do
                let mutable active = true
                use slide = make (fun () -> active)
                check (slide.Start()) "Could not present a background layer on the isolated desktop"
                let layer = slide.Handle
                let styles = WinUserApi.GetWindowLong(layer,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64()
                let has style = styles &&& int64 style <> 0L
                check (has WindowsExtendedStyles.WS_EX_TOOLWINDOW && has WindowsExtendedStyles.WS_EX_NOACTIVATE &&
                       not (has WindowsExtendedStyles.WS_EX_APPWINDOW))
                      "A slide layer could acquire its own taskbar button or take focus"
                let sources = EditorDesktopMotion.windows editor.Handle layer shell.Handle area |> Array.map fst
                check (Array.contains background.Handle sources && not (Array.contains editor.Handle sources || Array.contains layer sources))
                      "The background included a second copy of the editor or its own layer"
                check (WinUserApi.GetWindow(layer,GetWindowConstants.GW_HWNDPREV)=editor.Handle &&
                       WinUserApi.GetForegroundWindow()<>layer && Win32Helper.GetWindowRectangle(layer)=area)
                      "The background covered the editor, took focus or covered the taskbar"
                let region = WinGdiApi.CreateRectRgn(0,0,0,0)
                try
                    let intersects r =
                        let mutable rect = RECT.FromRectangle r
                        WinGdiApi.RectInRegion(region,&rect)
                    check (WinUserApi.GetWindowRgn(layer,region)>0 && intersects (Rectangle(5,5,10,10)) &&
                           not (intersects (Rectangle(frame.X-area.X,frame.Y-area.Y,frame.Width,frame.Height))))
                          "The animation region did not protect every pixel of the editor"
                finally WinGdiApi.DeleteObject region |> ignore
                let elapsed = Diagnostics.Stopwatch.StartNew()
                match outcome with
                | "slide" ->
                    background.Hide()
                    slide.Complete true
                    check (not slide.Stopped) "A successful switch lost its first frame"
                | "cancel" ->
                    slide.Complete false
                    check slide.Stopped "A rejected switch kept its slide"
                | "focus" -> active <- false
                | _ -> ()
                pumpUntil "A desktop layer outlived its switch" (fun () -> slide.Stopped)
                if outcome="slide" then
                    check (elapsed.Elapsed.TotalMilliseconds>=EditorDesktopMotion.duration) "A frame failed during the slide"
                if outcome="timeout" then
                    check (elapsed.ElapsedMilliseconds>=EditorDesktopMotion.waitLimit) "The background disappeared before the switch timeout"
                slide.Complete true
                check (editor.Bounds=frame && not (WinUserApi.IsWindow layer) && slide.Handle=IntPtr.Zero)
                      "A late reply moved the editor or leaked the animation layer"
                if not background.Visible then
                    background.Show()
                    editor.Activate()
                    Application.DoEvents()
            printfn "PASS: DWM slide stays behind the editor, clips its bounds and releases on completion, failure, timeout or focus loss."
            let screens = Screen.AllScreens
            if screens.Length>1 then
                let second = screens |> Array.find(fun s -> not s.Primary)
                let displays = [|screen;second|]
                let union = Rectangle.Union(area,second.WorkingArea)
                let work = second.WorkingArea
                use picture = new Bitmap(second.Bounds.Width,second.Bounds.Height)
                do
                    use g = Graphics.FromImage picture
                    g.Clear Color.DarkGreen
                    g.FillRectangle(Brushes.White,work.Right-second.Bounds.Left-work.Width/4,0,work.Width/4,picture.Height)
                use wallpaper = new EditorSlideWallpaper(picture)
                let create lookup = new EditorDesktopSlide(editor.Handle,editor.Bounds,displays,shell.Handle,-1,(fun () -> true),lookup)
                use unsupported = create (fun _ -> None)
                check (not (unsupported.Start()) && unsupported.Handle=IntPtr.Zero) "Missing secondary wallpaper left a partial slide"
                let mutable found = 0
                use both = create (fun bounds ->
                    check (bounds=second.Bounds) "The primary desktop borrowed the other display's wallpaper"
                    found <- found+1
                    Some wallpaper)
                check (both.Start() && found=1) "An available secondary wallpaper did not join the slide"
                check (Win32Helper.GetWindowRectangle(both.Handle)=union) "The surface did not span both monitors"
                // Before any timer tick or shell reply the white right edge
                // must already wrap around to the left of the moving page.
                let dc = WinUserApi.GetDC both.Handle
                try
                    let pixel x = GetPixel(dc,work.Left-union.Left+x,work.Top-union.Top+work.Height/2)
                    check (pixel 0=0xffffffu && pixel (work.Width/2)<>0xffffffu)
                          "The click left a stationary first frame or exposed an unpainted edge"
                finally WinUserApi.ReleaseDC(both.Handle,dc) |> ignore
                let mask = WinGdiApi.CreateRectRgn(0,0,0,0)
                try
                    check (WinUserApi.GetWindowRgn(both.Handle,mask)>0) "Combined monitor mask missing"
                    let covered (at:Rectangle) =
                        let mutable r = RECT.FromRectangle(Rectangle(at.Left-union.Left,at.Top-union.Top,at.Width,at.Height))
                        WinGdiApi.RectInRegion(mask,&r)
                    check (covered area && covered second.WorkingArea && not (covered frame))
                          "The combined layer missed a screen or covered the editor"
                finally WinGdiApi.DeleteObject mask |> ignore
                let clock = Diagnostics.Stopwatch.StartNew()
                (wallpaper :> IDisposable).Dispose()
                check (wallpaper.Surface.Size=picture.Size) "A wallpaper refresh invalidated an active frame"
                both.Complete true
                pumpUntil "The multi-screen transition never stopped" (fun () -> both.Stopped)
                check (clock.Elapsed.TotalMilliseconds>=EditorDesktopMotion.duration && editor.Bounds=frame && both.Handle=IntPtr.Zero)
                      "A desktop frame failed, moved the editor or leaked the joined layer"
                check wallpaper.Surface.Size.IsEmpty "The slide retained an obsolete wallpaper"
                editor.Location <- Point(second.WorkingArea.Left+20,second.WorkingArea.Top+20)
                Application.DoEvents()
                let secondaryEditor = editor.Bounds
                use updated = new EditorSlideWallpaper(picture)
                use reverse = create (fun _ -> Some updated)
                check (reverse.Start() && WinUserApi.GetWindow(reverse.Handle,GetWindowConstants.GW_HWNDPREV)=editor.Handle)
                      "A switch from the secondary monitor lost the editor's stacking order"
                let excluded = WinGdiApi.CreateRectRgn(0,0,0,0)
                try
                    let mutable protectedArea = RECT.FromRectangle(Rectangle(secondaryEditor.X-union.X,secondaryEditor.Y-union.Y,
                                                                            secondaryEditor.Width,secondaryEditor.Height))
                    check (WinUserApi.GetWindowRgn(reverse.Handle,excluded)>0 && not (WinGdiApi.RectInRegion(excluded,&protectedArea)))
                          "The editor cutout was on the wrong monitor"
                finally WinGdiApi.DeleteObject excluded |> ignore
                reverse.Complete true
                check (not reverse.Stopped && editor.Bounds=secondaryEditor) "Starting the slide displaced the secondary editor"
                reverse.Stop()
                printfn "PASS: two monitors animate together and fall back together without moving the editor."
            editor.Hide()
            let shellHwnd = shell.Handle
            let ui = InvokerService.invoker :> IDispatcher
            use renderer = new EditorSlideRenderer()
            renderer.Refresh()
            pumpUntil "The slide renderer did not start" (fun () -> renderer.Ready)
            use blocked = new ManualResetEventSlim(false)
            use resume = new ManualResetEventSlim(true)
            use discarded = new ManualResetEventSlim(false)
            let mutable current : EditorSlideRequest option = None
            let mutable stagedHandle = IntPtr.Zero
            let mutable onEditor = false
            let createSlide (form:Form,step) =
                let owner,origin = form.Handle,form.Bounds
                stagedHandle <- IntPtr.Zero
                current <- renderer.TryPrepare(fun live _ ->
                    onEditor <- ui.CheckAccess
                    let stalled = not resume.IsSet
                    if stalled then
                        blocked.Set()
                        resume.Wait 3000 |> ignore
                    let slide = new EditorDesktopSlide(owner,origin,[|screen|],shellHwnd,step,live,fun _ -> None)
                    InvokerService.invoker.asyncInvoke(fun () ->
                        Volatile.Write(&stagedHandle,slide.Handle)
                        if stalled && slide.Stopped && slide.Handle=IntPtr.Zero then discarded.Set())
                    Some slide)
                current
            let desktops = {visible=a;tabs=[a,"A";b,"B"];locations=Map.empty;movable=Set.empty}
            let mutable count = 0
            let visit _ id _ beforeSwitch complete =
                count <- count+1
                let first = count=1
                ThreadHelper.queueBackground(fun () ->
                    beforeSwitch()
                    let presented = WinUserApi.IsWindowVisible(Volatile.Read(&stagedHandle))
                    ui.Post(fun () ->
                        if first then check presented "The first frame did not precede the desktop switch"
                        complete (Some id)))
            let host = GroupEditorForm(DesktopDraft.ofDesktop [] [],[],[],None,desktops=desktops,
                                       switchDesktop=visit,createDesktopSlide=createSlide,previews=false)
            try
                host.Show()
                host.ObserveDesktop a
                let original = host.Bounds
                let click id =
                    let r = host.DesktopTabs |> List.find(fst >> (=) id) |> snd
                    let p = Point(r.X+r.Width/2,r.Y+r.Height/2)
                    host.MouseDown p
                    host.MouseUp p
                let button (id:Guid) = (Control.FromHandle host.Handle).Controls.Find("Desktop-"+id.ToString("N"),true).[0] :?> RadioButton
                let target = button b
                let xy = IntPtr((target.Height/2 <<< 16) ||| (target.Width/2))
                let press() =
                    WinUserApi.SendMessage(target.Handle,WindowMessages.WM_LBUTTONDOWN,IntPtr 1,xy) |> ignore
                    pumpUntil "The renderer did not prepare the press" (fun () -> Volatile.Read(&stagedHandle)<>IntPtr.Zero)
                    check (not onEditor && count=0 && current.IsSome && not current.Value.Stopped &&
                           not (WinUserApi.IsWindowVisible stagedHandle) &&
                           host.ActiveDesktop=a && host.SystemDesktop=a && host.Bounds=original)
                          "Preparing a slide blocked the editor, revealed the layer or switched before a click"
                    current.Value
                let cancelled = press()
                target.Capture <- false
                pumpUntil "A cancelled press kept a hidden desktop layer" (fun () -> cancelled.Stopped && not (WinUserApi.IsWindow stagedHandle))
                check (count=0) "Losing capture initiated a switch"
                let staged = press()
                WinUserApi.SendMessage(target.Handle,WindowMessages.WM_LBUTTONUP,IntPtr.Zero,xy) |> ignore
                pumpUntil "The click did not finish switching" (fun () -> not host.SwitchingDesktop)
                let outgoing = current.Value
                check (obj.ReferenceEquals(staged,outgoing) && not outgoing.Stopped && host.Bounds=original && host.SystemDesktop=b)
                      "The click rebuilt its prepared frame or changed the editor"
                click a
                pumpUntil "The interruption did not switch directly" (fun () -> not host.SwitchingDesktop && not (WinUserApi.IsWindow stagedHandle))
                check (outgoing.Stopped && current.Value.Stopped && count=2 && host.SystemDesktop=a)
                      "Interrupting a slide left a stale layer or replayed the switch"
                // A stalled renderer cannot block mouse input or hold Explorer.
                resume.Reset()
                WinUserApi.SendMessage(target.Handle,WindowMessages.WM_LBUTTONDOWN,IntPtr 1,xy) |> ignore
                pumpUntil "No pending render for the slow press" (fun () -> blocked.IsSet)
                let slow = current.Value
                let mutable moved = false
                target.MouseMove.Add(fun _ -> moved <- true)
                WinUserApi.SendMessage(target.Handle,WindowMessages.WM_MOUSEMOVE,IntPtr 1,xy) |> ignore
                WinUserApi.SendMessage(target.Handle,WindowMessages.WM_LBUTTONUP,IntPtr.Zero,xy) |> ignore
                pumpUntil "A stalled first frame held the native switch" (fun () -> not host.SwitchingDesktop)
                check (moved && slow.Stopped && count=3 && host.SystemDesktop=b && host.Bounds=original)
                      "A slow renderer held input, kept its layer or lost the click"
                resume.Set()
                pumpUntil "A timed-out frame returned after the direct switch" (fun () -> discarded.IsSet)
                let back = button a
                WinUserApi.SendMessage(back.Handle,WindowMessages.WM_LBUTTONDOWN,IntPtr 1,xy) |> ignore
                pumpUntil "The renderer did not recover" (fun () -> Volatile.Read(&stagedHandle)<>IntPtr.Zero)
                WinUserApi.SendMessage(back.Handle,WindowMessages.WM_LBUTTONUP,IntPtr.Zero,xy) |> ignore
                let closing = current.Value
                check (not closing.Stopped && count=4) "Animation did not recover after an interruption"
                host.Close()
                pumpUntil "Closing the editor left a desktop layer behind" (fun () -> closing.Stopped && not (WinUserApi.IsWindow stagedHandle))
                printfn "PASS: independent slide rendering, live mouse handling, bounded fallback and asynchronous cancellation."
            finally
                resume.Set()
                if not host.IsClosed then host.Close()

let desktopMonitorPixels (bar:EditorDesktopBar) =
    use image = new Bitmap(bar.Width,bar.Height)
    bar.DrawToBitmap(image,bar.ClientRectangle)
    [| for y in 0..Dpi.scale 32-1 do
           for x in 0..Dpi.scale 32-1 do yield image.GetPixel(x,y).ToArgb() |]

let checkDesktopPages() =
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let x,y,z,loose = IntPtr 8001,IntPtr 8002,IntPtr 8003,IntPtr 8004
    let members = [x;y]
    let layout = Split {tree={axis=SideBySide;ratio=0.5;first=Leaf(Occupied x);second=Leaf(Occupied y)};focused=[Second]}
    let group = GroupDraft.ofGroup (IntPtr 8010) members (set [x]) layout
    let other = GroupDraft.ofGroup (IntPtr 8011) [z] Set.empty Single
    let draft = {DesktopDraft.ofDesktop [group;other] [loose] with manual=Map.ofList [group.group.Value,72]}
    let desktops =
        {visible=a;tabs=[a,"Work";b,"Personal";c,"New desktop"]
         locations=Map.ofList [x,a;y,a;z,b;loose,b];movable=set [x;y;z]}
    let windows = [x;y;z;loose] |> List.mapi(fun i h ->
        {hwnd=h;name=["Documents";"Project notes";"Terminal";"Archive"].[i];icon=None;minimized=true})
    let create model commit =
        GroupEditorForm(draft,[],windows,None,desktops=model,?commitDesktops=commit,previews=false)
    let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
    let tab (editor:GroupEditorForm) id = editor.DesktopTabs |> List.find(fst >> (=) id) |> snd |> centre
    let click (editor:GroupEditorForm) id =
        let p = tab editor id
        editor.MouseDown p
        editor.MouseUp p
    let startRow (editor:GroupEditorForm) =
        let row = editor.Layout.rows.Head
        let p = Point(row.toggle.X-Dpi.scale 36,row.band.Top+Dpi.scale 4)
        editor.MouseDown p
    let drop (editor:GroupEditorForm) target =
        startRow editor
        let p = tab editor target
        editor.MouseMove p
        editor.MouseUp p
    let moveMenu (editor:GroupEditorForm) =
        editor.RowMenu 0 |> List.tryPick(function CmiPopUp m when m.text=tr Strings.GroupEditor.moveToDesktop -> Some m.items.list | _ -> None)
    let next (editor:GroupEditorForm) = editor.Press(Keys.Control ||| Keys.Tab)
    let undo (editor:GroupEditorForm) = editor.Press(Keys.Control ||| Keys.Z)
    let redo (editor:GroupEditorForm) = editor.Press(Keys.Control ||| Keys.Y)
    let requests = ResizeArray<Guid * CancellationToken * (Guid option -> unit)>()
    let visit _ id token _ complete = requests.Add(id,token,complete)
    let respond n target actual =
        let id,_,finish = requests.[n]
        check (id=target) "An intermediate desktop won a rapid sequence of clicks"
        finish actual
    let createVisitor() =
        requests.Clear()
        GroupEditorForm(draft,[],windows,None,desktops=desktops,previews=false,switchDesktop=visit)
    let starts = ResizeArray<int>()
    let skip (_,step) =
        starts.Add step
        if step>0 then failwith "Simulated animation setup failure"
        None
    let trial = GroupEditorForm(draft,[],windows,None,desktops=desktops,previews=false,switchDesktop=visit,createDesktopSlide=skip)
    try
        trial.Show()
        click trial b
        respond 0 b (Some b)
        check (starts.Count=0 && trial.SystemDesktop=b) "An unconfirmed editor pin started a slide"
        trial.ObserveDesktop b
        next trial
        check (trial.ActiveDesktop=c && starts.Count=0) "Keyboard browsing started a background slide"
        click trial a
        click trial c
        respond 1 a (Some a)
        respond 2 c (Some c)
        check (List.ofSeq starts=[-1] && requests.Count=3 && trial.SystemDesktop=c)
              "A failed slide changed the direct switch or replayed a queued slide"
        trial.ObserveDesktop a
        check (starts.Count=1 && requests.Count=3) "An external switch started an animation or repeated the switch"
        click trial b
        respond 3 b (Some b)
        check (List.ofSeq starts=[-1;1] && requests.Count=4 && trial.SystemDesktop=b && not trial.SwitchingDesktop)
              "A slide setup exception blocked or repeated the direct desktop switch"
    finally trial.Close()
    let go = createVisitor()
    go.Show()
    Application.DoEvents()
    let desktopButton (editor:GroupEditorForm) id =
        let host = Form.FromHandle(editor.Handle)
        host.Controls.Find("Desktop-"+(id:Guid).ToString("N"),true).[0] :?> RadioButton
    let button = desktopButton go
    let confirmed = ResizeArray<Guid>()
    go.SystemDesktopChanged.Add(fun () -> confirmed.Add go.SystemDesktop)
    let strip = (button a).Parent :?> EditorDesktopBar
    let monitor = desktopMonitorPixels strip
    check ((button a).Left>=Dpi.scale 32 && (monitor |> Array.exists((<>) (strip.BackColor.ToArgb()))))
          "The desktop strip lost its leading monitor"
    let marker = Point(strip.Left+Dpi.scale 16,strip.Top+Dpi.scale 16)
    check (strip.Hit(marker).IsNone) "The monitor label became a desktop drop target"
    let desktopFill editor id =
        let b = desktopButton editor id
        use image = new Bitmap(b.Width,b.Height)
        b.DrawToBitmap(image,b.ClientRectangle)
        image.GetPixel(Dpi.scale 7,b.Height/2)
    let marked id = (button id).AccessibleDescription.StartsWith(tr Strings.GroupEditor.currentDesktop)
    check ((button c).AccessibleDescription=tr Strings.GroupEditor.emptyDesktop &&
           (button b).AccessibleDescription=tr (Strings.GroupEditor.desktopCount 1 1))
          "Desktop labels did not distinguish a group from an empty page"
    let badgePixels id =
        let tab = button id
        use image = new Bitmap(tab.Width,tab.Height)
        tab.DrawToBitmap(image,tab.ClientRectangle)
        let background = image.GetPixel(tab.Width-Dpi.scale 5,tab.Height/2)
        [| for y in Dpi.scale 9..tab.Height-Dpi.scale 9 do
               for x in tab.Width-Dpi.scale 34..tab.Width-Dpi.scale 10 do
                   let pixel = image.GetPixel(x,y)
                   yield if sameColor background pixel then 0 else pixel.ToArgb() |]
    let hasBadge id = badgePixels id |> Array.exists ((<>) 0)
    check (not (hasBadge c) && hasBadge b) "An empty desktop drew a badge or a populated one lost its count"
    let hasIcon id =
        let tab = button id
        use image = new Bitmap(tab.Width,tab.Height)
        tab.DrawToBitmap(image,tab.ClientRectangle)
        [0..tab.Width-1] |> List.exists(fun x -> sameColor Color.Magenta (image.GetPixel(x,tab.Height/2)))
    let loaded = new Bitmap(16,16)
    do
        use g = Graphics.FromImage(loaded)
        g.Clear Color.Magenta
    go.SetLoadedIcons [z,loaded]
    check (hasIcon b && not(hasIcon c)) "A late app icon did not reach the matching desktop tab"
    // Put the hidden form under the pointer without ever moving the real cursor.
    let host = Form.FromHandle go.Handle :?> Form
    let original = host.Location
    let target = button b
    let anchor = target.RectangleToScreen target.ClientRectangle
    let point = Control.MousePosition
    host.Location <- Point(original.X+point.X-anchor.Left-8,original.Y+point.Y-anchor.Top-8)
    Application.DoEvents()
    let hover name =
        typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            .Invoke(target,[|box EventArgs.Empty|]) |> ignore
    let openForms = Application.OpenForms.Count
    hover "OnMouseEnter"
    let elapsed = Diagnostics.Stopwatch.StartNew()
    while elapsed.ElapsedMilliseconds<650L do Application.DoEvents(); Thread.Sleep 8
    check (go.ActiveDesktop=a && requests.Count=0 && Application.OpenForms.Count=openForms &&
           host.OwnedForms |> Array.forall(fun popup -> not popup.Visible))
          "Hovering a desktop opened a popup or started a desktop switch"
    hover "OnMouseLeave"
    host.Location <- original
    let launch (editor:GroupEditorForm) hwnd =
        editor.TabMenu hwnd |> List.tryPick(function CmiRegular r when r.text=tr Strings.TabMenu.newTab -> Some r.click | _ -> None)
    next go
    check (requests.Count=0 && go.ActiveDesktop=b && go.SystemDesktop=a && marked a && not(marked b))
          "Keyboard browsing changed the system desktop"
    (button b).PerformClick()
    check (go.SwitchingDesktop && go.SystemDesktop=a && requests.Count=1 && (launch go z).IsNone)
          "Clicking an already previewed page did not wait for native confirmation"
    let labelPixels() =
        use image = new Bitmap(target.Width,target.Height)
        target.DrawToBitmap(image,target.ClientRectangle)
        [| for y in Dpi.scale 6..target.Height-Dpi.scale 6 do
               for x in Dpi.scale 6..target.Width-Dpi.scale 6 do yield image.GetPixel(x,y).ToArgb() |]
    let beforeSwitch = labelPixels()
    check (confirmed.Count=0) "A page change refreshed the taskbar before shell confirmation"
    respond 0 b (Some b)
    go.ObserveDesktop b
    check (List.ofSeq confirmed=[b]) "Click and pin confirmations did not coalesce into a single taskbar check"
    check (desktopMonitorPixels strip=monitor) "Changing desktops moved the strip's monitor marker"
    check (not go.SwitchingDesktop && go.SystemDesktop=b && marked b && not(marked a) && (launch go z).IsSome)
          "The current desktop marker or local actions stayed on the old desktop"
    check (beforeSwitch=labelPixels()) "Confirming the current desktop shifted its name or icons"
    (button b).Focus() |> ignore
    go.Press Keys.Right
    check (requests.Count=1 && go.ActiveDesktop=c && go.SystemDesktop=b)
          "Focusing the adjacent desktop tab triggered a native switch"
    go.Press Keys.Left
    check (requests.Count=1 && go.ActiveDesktop=b) "Keyboard navigation could not return to the local page"
    let oneGroup = badgePixels b
    drop go c
    check (requests.Count=1 && go.DesktopMoves.Length=1) "A row drop requested a Windows desktop switch"
    check (not(hasIcon b) && hasIcon c) "Dropping a group left its app icon on the source desktop"
    check (hasBadge b && hasBadge c) "A loose window or a group dropped on an empty desktop lost its count"
    check (oneGroup<>badgePixels b) "A single group and a single loose window used the same badge"
    check ((button b).AccessibleDescription.EndsWith(tr (Strings.GroupEditor.windows 1)))
          "A desktop with a loose window was marked empty after a group moved away"
    undo go
    check (requests.Count=1 && go.DesktopMoves.IsEmpty) "Undo navigated the Windows desktop"
    check (hasIcon b && not(hasIcon c)) "Undo did not restore the desktop tab icons"
    check (oneGroup=badgePixels b) "Undo did not restore the group badge"
    check (not (hasBadge c)) "Undo left a count on the newly empty desktop"
    go.ObserveDesktop a
    check (List.ofSeq confirmed=[b;a]) "An external switch missed the taskbar check or a draft edit triggered one"
    check (go.SystemDesktop=a && go.ActiveDesktop=a && marked a && requests.Count=1)
          "An external switch with a pinned editor sent a second switch request"
    go.ObserveDesktop b
    check (go.SystemDesktop=b && go.ActiveDesktop=b && marked b && requests.Count=1)
          "The editor could not follow an external switch back"
    let created = Guid.NewGuid()
    go.ObserveDesktop created
    check (go.SystemDesktop=created && not(marked b) && (launch go z).IsNone && go.ActiveDesktop=b)
          "A new external desktop retained the previous page's local launch actions"
    go.ObserveDesktop b
    click go a
    go.ObserveDesktop c
    check (go.SystemDesktop=b && go.ActiveDesktop=a) "A delayed desktop notification stole a pending click"
    click go b
    click go c
    check (requests.Count=2 && go.ActiveDesktop=c) "Concurrent switch calls raced each other"
    respond 1 a (Some a)
    check (requests.Count=3 && go.SwitchingDesktop && go.SystemDesktop=a) "The last tab click was lost"
    go.Save()
    check (not go.IsClosed) "Save closed a window while it was moving"
    respond 2 c (Some c)
    check (go.IsClosed && go.SystemDesktop=c) "Save was lost while switching desktops"
    check (List.ofSeq confirmed=[b;a;b;created;b;a;c]) "A stale notification or queued click changed the confirmed desktop sequence"
    let direct = createVisitor()
    let previous = TabReveal.forced
    try
        // Even with Windows effects enabled, the very first paint must already
        // match the target page, before the shell replies or a timer can tick.
        TabReveal.forced <- Some true
        direct.Show()
        Application.DoEvents()
        let host = Form.FromHandle direct.Handle :?> Form
        let frame = direct.Bounds,direct.DesktopTabs
        let opened = Application.OpenForms.Count
        let sample() =
            use image = new Bitmap(host.ClientSize.Width,host.ClientSize.Height)
            direct.Paint image
            [| for y in 0..9..image.Height-1 do
                   for x in 0..11..image.Width-1 do yield image.GetPixel(x,y).ToArgb() |]
        let source = sample()
        next direct
        let target = sample()
        direct.Press(Keys.Control ||| Keys.Shift ||| Keys.Tab)
        check (source<>target && sample()=source && requests.Count=0) "Desktop page references did not differ"
        direct.ObserveDesktop a
        click direct b
        check (direct.SwitchingDesktop && direct.SystemDesktop=a && direct.ActiveDesktop=b &&
               sample()=target && direct.Sliding.IsEmpty && not direct.Morphing)
              "A click showed the outgoing page or an intermediate frame"
        check (Application.OpenForms.Count=opened && (host.OwnedForms |> Array.forall(fun form -> not form.Visible)))
              "A desktop click opened an animation overlay"
        respond 0 b (Some b)
        check (direct.SystemDesktop=b && direct.Draft.groups=[other] && sample()=target &&
               (direct.Bounds,direct.DesktopTabs)=frame) "Confirmation moved the editor or redrew a different page"
        direct.ObserveDesktop a
        check (requests.Count=1 && sample()=source && (direct.Bounds,direct.DesktopTabs)=frame)
              "An external desktop change moved the editor or left stale content"
        click direct c
        click direct b
        direct.Close()
        respond 1 c (Some c)
        check (requests.Count=2 && direct.IsClosed) "A closed editor ran a queued switch"
    finally
        TabReveal.forced <- previous
        if not direct.IsClosed then direct.Close()
    printfn "PASS: desktop clicks show the target immediately without moving or covering the editor."
    let failed = createVisitor()
    click failed b
    respond 0 b (Some a)
    check (failed.ActiveDesktop=b && failed.SystemDesktop=a && failed.Draft.groups=[other] && (launch failed z).IsNone)
          "A failed switch hid the preview or allowed a launch on the wrong desktop"
    click failed b
    let _,lifetime,_ = requests.[1]
    failed.Close()
    respond 1 b (Some b)
    failed.ObserveDesktop b
    check (lifetime.IsCancellationRequested && failed.SystemDesktop=a && failed.IsClosed)
          "A late switch response revived a cancelled editor"
    let delayed = createVisitor()
    try
        let mutable checks = 0
        delayed.RecheckDesktop.Add(fun () -> checks <- checks+1)
        delayed.Show()
        delayed.ObserveDesktop a
        click delayed b
        delayed.ObserveDesktop c
        delayed.ObserveDesktop b
        check (delayed.SystemDesktop=a && delayed.ActiveDesktop=b) "A notification overtook the pending switch"
        respond 0 b None
        check (delayed.SystemDesktop=b && delayed.ActiveDesktop=b && checks=1 && (launch delayed z).IsSome)
              "A timeout lost the most recent desktop reported by the pinned editor"
        click delayed a
        check (requests.Count=2) "A stale current desktop suppressed the return click"
        delayed.ObserveDesktop c
        respond 1 a (Some a)
        check (checks=2 && delayed.SystemDesktop=a) "A conflicting reply did not request a fresh desktop observation"
        delayed.ObserveDesktop c
        check (delayed.ActiveDesktop=c && delayed.SystemDesktop=c && requests.Count=2)
              "The fresh observation replayed a switch or left local actions on a stale desktop"
        click delayed b
        delayed.ObserveDesktop b
        respond 2 b (Some b)
        check (checks=2 && delayed.SystemDesktop=b) "Matching replies caused unnecessary desktop checks"
    finally delayed.Close()
    let launching = createVisitor()
    (launch launching x).Value()
    drop launching b
    check (launching.DesktopMoves.IsEmpty && (moveMenu launching).IsNone &&
           launching.RowMenu 0 |> List.exists(function CmiNote n -> n=tr Strings.GroupEditor.saveGroupFirst | _ -> false))
          "A group with a pending launch could be sent to another desktop"
    click launching b
    respond 0 b (Some b)
    launching.Save()
    check (not launching.IsClosed && (launch launching z).IsNone)
          "Pending launches could be committed on a different desktop"
    click launching a
    respond 1 a (Some a)
    launching.Save()
    check launching.IsClosed "Returning to the launch desktop did not re-enable Save"
    let commits = ResizeArray<GroupEditorSave * EditorDesktopMove list>()
    let mutable answer = DesktopMoveFailed
    let save draft moves finish =
        commits.Add(draft,moves)
        finish answer
    let startTab (editor:GroupEditorForm) h =
        let l = editor.Layout
        let tabs = (l.rows |> List.collect(fun row -> row.tabs))@l.looseTabs
        editor.MouseDown(tabs |> List.find(fst >> (=) h) |> snd |> centre)
    let dropTab (editor:GroupEditorForm) h id =
        startTab editor h
        let dest = tab editor id
        editor.MouseMove dest
        editor.MouseUp dest
    for previews in [false;true] do
        let one = create desktops (Some save)
        one.SetPreviews previews
        let initial = one.Draft
        startTab one x
        one.MouseMove(tab one c)
        one.Press Keys.Escape
        one.MouseUp(tab one c)
        dropTab one x a
        check (one.Draft=initial && one.DesktopMoves.IsEmpty) "Escape or a drop onto the source moved a tab"
        // A reorder over the bin is a preview. Skip the final move event to
        // exercise release directly over a different desktop.
        startTab one x
        one.MouseMove(centre one.Layout.closing)
        one.MouseUp(tab one c)
        let first = {strip=group.group;members=[x];origin=a;destination=c}
        check (one.Draft.groups=[GroupDraft.removeWindow x group] && one.Draft.closing.IsEmpty &&
               one.DesktopMoves=[first] && one.ActiveDesktop=a && one.SystemDesktop=a && commits.Count=0)
              "Dropping one tab lost its source, closed a window, changed desktops or moved a sibling"
        click one c
        let single = {GroupDraft.fresh x with pinned=set [x]}
        check (one.Draft.groups=[single] && one.Plan.groups.Length=1 && one.Plan.groups.Head.joining=[x])
              "A tab from a split lost its pin or carried the rest of its group"
        undo one
        check (one.ActiveDesktop=a && one.Draft=initial && one.DesktopMoves.IsEmpty && DesktopPlan.isEmpty one.Plan)
              "Undo did not restore the original split and pin"
        redo one
        check (one.ActiveDesktop=c && one.Draft.groups=[single] && one.DesktopMoves=[first])
              "Redo lost a single-tab transfer"
        dropTab one x b
        click one b
        check (one.DesktopMoves=[{first with destination=b}] && one.Draft.groups=[other;single])
              "Redirecting a tab queued two writes or merged it into another group"
        dropTab one x a
        click one a
        check (one.Draft=initial && one.DesktopMoves.IsEmpty && DesktopPlan.isEmpty one.Plan)
              "Bringing a tab home did not restore its unchanged source"
        drop one b
        click one b
        dropTab one x c
        let second = {first with members=[y];destination=b}
        check (set one.DesktopMoves=set [first;second] && one.Draft.groups=[other;GroupDraft.removeWindow x group])
              "Redirecting one window from a pending whole-group move lost or duplicated a native write"
        one.Close()
    let looseMove = create {desktops with movable=desktops.movable.Add loose} (Some save)
    next looseMove
    dropTab looseMove loose c
    check (looseMove.Draft.loose.IsEmpty && looseMove.DesktopMoves=[{strip=None;members=[loose];origin=b;destination=c}])
          "An ungrouped window could not be sent to another desktop"
    next looseMove
    check (looseMove.Draft.loose=[loose] && looseMove.Draft.groups.IsEmpty && DesktopPlan.isEmpty looseMove.Plan)
          "Moving a loose window unexpectedly created a group"
    dropTab looseMove loose b
    check looseMove.DesktopMoves.IsEmpty "Returning a loose window did not clear its write"
    click looseMove b
    dropTab looseMove z c
    click looseMove c
    check (looseMove.Draft.groups=[other] && DesktopPlan.isEmpty looseMove.Plan)
          "Dragging a singleton tab recreated its group"
    looseMove.Close()
    let limited = create {desktops with movable=set [x;z]} (Some save)
    dropTab limited y c
    check (limited.DesktopMoves.IsEmpty && limited.Draft.groups=[group]) "An ineligible tab accepted a desktop drop"
    dropTab limited x c
    check (limited.DesktopMoves.Length=1 && limited.Draft.groups.Head.tabs=[y])
          "A blocked sibling prevented an eligible tab from moving by itself"
    limited.Close()
    check (commits.Count=0) "A desktop drop or cancellation committed the draft"
    printfn "PASS: single-tab and loose desktop drops, preview, retarget, undo and return."
    let editor = create desktops (Some save)
    let mutable saved = None
    editor.Saved.Add(fun edits -> saved <- Some edits)
    check (editor.ActiveDesktop=a && editor.Draft.groups=[group] && editor.Draft.loose=[] && editor.DesktopTabs.Length=3 &&
           editor.DesktopTabs |> List.forall(fun (_,r) -> r.Bottom<editor.Layout.rows.Head.band.Top))
          "The active desktop did not open above its own groups"
    editor.Show()
    Application.DoEvents()
    let form = Form.FromHandle(editor.Handle)
    let opening = editor.Bounds
    let palette = SettingsColors.current()
    let idle = desktopFill editor b
    if not SystemInformation.HighContrast then
        check (not(sameColor idle palette.background) && not(sameColor idle (desktopFill editor a)))
              "An inactive desktop blended into the background or looked selected"
    for hint in [Strings.GroupEditor.desktopHint;Strings.GroupEditor.compactDesktopHint;Strings.GroupEditor.desktopPending] do
        check (not ((tr hint).Contains("Ctrl+"))) "A desktop hint still advertised keyboard shortcuts"
    let area = Screen.FromControl(form).WorkingArea
    let chrome = form.Height-form.ClientSize.Height
    check (form.ClientSize.Height=min (form.ClientSize.Width*3/4) (area.Height*3/4-chrome) &&
           area.Contains opening) (sprintf "Short desktop opened at a content-dependent size %A in %A" opening area)
    check (editor.DesktopTabs |> List.forall(fun (_,r) -> form.ClientRectangle.Contains r))
          "The native dialog clipped the desktop bar"
    use shot = new Bitmap(form.Width,form.Height)
    form.DrawToBitmap(shot,Rectangle(Point.Empty,shot.Size))
    shot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-desktops.png"))
    check ((moveMenu editor).Value.Length=2) "The desktop menu included the current desktop or missed an empty one"
    next editor
    check (editor.ActiveDesktop=b && editor.Draft.groups=[other] && editor.Draft.loose=[loose] && DesktopPlan.isEmpty editor.Plan)
          "Page navigation changed the draft or lost loose windows"
    check (editor.TabMenu z |> List.forall(function CmiRegular r -> r.text<>tr Strings.TabMenu.newTab && r.text<>tr Strings.GroupEditor.goToWindow | _ -> true))
          "A remote window could unexpectedly switch the system desktop or launch on the local desktop"
    editor.Press(Keys.Control ||| Keys.PageUp)
    startTab editor x
    let top = (editor.DesktopTabs |> List.find(fst >> (=) b) |> snd).Bottom
    let imageWindow() =
        OS().windowsInZorder.list |> List.tryFind(fun w ->
            w.parent.hwnd=editor.Handle && w.isVisible && w.hasStyleEx WindowsExtendedStyles.WS_EX_LAYERED)
    editor.MouseMove(tab editor b)
    check (sameColor (desktopFill editor b) palette.accent &&
           imageWindow() |> Option.exists(fun w -> form.PointToClient(w.bounds.Rectangle.Location).Y>=top))
          "A floating tab covered its desktop destination or hid the highlight"
    editor.Press Keys.Escape
    check ((imageWindow()).IsNone && sameColor idle (desktopFill editor b))
          "Cancelling a window drag left a floating tab or a highlighted desktop"
    startRow editor
    let below gap = Point((tab editor b).X,top+Dpi.scale gap)
    editor.MouseMove(below 80)
    check ((imageWindow()).IsNone) "A row shrank before approaching the desktop bar"
    editor.MouseMove(below 12)
    check ((imageWindow()).IsSome) "A row reached the desktop bar without shrinking"
    editor.MouseMove(below 32)
    check ((imageWindow()).IsSome) "A small pointer reversal toggled the drag image"
    editor.MouseMove(below 55)
    check ((imageWindow()).IsNone && sameColor idle (desktopFill editor b))
          "A group remained compact after returning to the list"
    editor.MouseMove(tab editor b)
    check (sameColor (desktopFill editor b) palette.accent &&
           imageWindow() |> Option.exists(fun w ->
               form.PointToClient(w.bounds.Rectangle.Location).Y>=top && w.bounds.width<editor.Layout.rows.Head.band.Width/2))
          "A full-width row covered the desktop or failed to highlight it"
    editor.MouseMove(tab editor c)
    check (sameColor idle (desktopFill editor b) && sameColor (desktopFill editor c) palette.accent)
          "The row highlight did not follow the pointer"
    editor.Press Keys.Escape
    editor.MouseUp(tab editor b)
    check (editor.DesktopMoves.IsEmpty && editor.Draft.groups=[group] && (imageWindow()).IsNone)
          "Escape committed a desktop drop or left the group image visible"
    startRow editor
    editor.MouseMove(tab editor b)
    editor.MouseUp(Point(-2,-2))
    check (editor.DesktopMoves.IsEmpty) "A stale hover target accepted a drop outside the editor"
    drop editor c
    check (editor.ActiveDesktop=a && editor.Draft.groups.IsEmpty && commits.Count=0 && editor.DesktopMoves.Length=1)
          "A desktop drag changed the system immediately or navigated away from the source"
    click editor c
    check (editor.Draft.groups=[group] && editor.Draft.manual=draft.manual && DesktopPlan.isEmpty editor.Plan)
          "Moving a group changed its pin, split, manual token or membership"
    undo editor
    check (editor.Draft.groups=[group] && editor.ActiveDesktop=a && editor.DesktopMoves.IsEmpty)
          "Undo lost the source page or its group"
    redo editor
    check (editor.ActiveDesktop=c && editor.Draft.groups=[group]) "Redo lost the target page"
    drop editor a
    check (editor.DesktopMoves.IsEmpty && DesktopPlan.isEmpty editor.Plan) "Dropping back on the original desktop still moved native windows"
    click editor a
    drop editor b
    form.DrawToBitmap(shot,Rectangle(Point.Empty,shot.Size))
    shot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-move-pending.png"))
    editor.Save()
    check (not editor.IsClosed && saved.IsNone && commits.Count=1 && editor.DesktopMoves.Head.destination=b)
          "A recoverable shell failure discarded the editor or saved dependent edits"
    answer <- MovedToDesktop
    editor.Press(Keys.Control ||| Keys.S)
    check (editor.IsClosed && saved.IsSome && commits.Count=2 && (fst(saved.Value.Resolve Map.empty)).groups.IsEmpty &&
           saved.Value.draft.groups=[other;group] && saved.Value.draft.loose=[loose])
          "Save did not include the other page or treated the transfer as a group merge"
    let cancel = create desktops (Some save)
    drop cancel b
    cancel.Close()
    check (commits.Count=2) "Cancel moved a live window"
    let blocked = create {desktops with movable=set [x;z]} None
    check ((moveMenu blocked).IsNone) "An ineligible member still offered a transfer"
    check (blocked.RowMenu 0 |> List.exists(function CmiNote n -> n=tr Strings.GroupEditor.desktopUnavailable | _ -> false))
          "An unavailable move gave no reason"
    blocked.Show()
    Application.DoEvents()
    let blockedHost = Form.FromHandle blocked.Handle
    let bar = (desktopButton blocked b).Parent :?> EditorDesktopBar
    startRow blocked
    blocked.MouseMove(tab blocked b)
    check (blockedHost.Cursor=Cursors.No && (bar.Target |> Option.bind(fun t -> t.refusal))=Some(tr Strings.GroupEditor.desktopUnavailable) &&
           not(sameColor (desktopFill blocked b) palette.accent))
          "An ineligible row left the user guessing whether it could be dropped"
    blocked.MouseUp(tab blocked b)
    check (blocked.DesktopMoves.IsEmpty && blocked.Draft.groups=[group] && bar.Target.IsNone && blockedHost.Cursor<>Cursors.No)
          "An ineligible member was dropped or the blocked state persisted"
    blocked.Close()
    let mixed = create {desktops with locations=desktops.locations.Add(y,b)} None
    check ((moveMenu mixed).IsNone) "A mixed-desktop group was movable"
    mixed.Close()
    let pending = ResizeArray<DesktopMoveResult -> unit>()
    let busy = create desktops (Some(fun _ _ finish -> pending.Add finish))
    let mutable applied = false
    busy.Saved.Add(fun _ -> applied <- true)
    match (moveMenu busy).Value.Head with
    | CmiRegular item -> item.click()
    | _ -> failwith "Missing row menu destination"
    busy.Save()
    busy.Press(Keys.Control ||| Keys.S)
    busy.Press(Keys.Control ||| Keys.Z)
    busy.Close()
    check (pending.Count=1 && busy.DesktopMoves.Length=1 && not busy.IsClosed)
          "A pending save could be changed, repeated or abandoned"
    pending.[0] (DesktopMoveIncomplete(set [y]))
    check (busy.IsClosed && not applied) "A partially moved group applied dependent edits"
    let single = create EditorPages.single None
    check (single.DesktopTabs.IsEmpty && single.Draft=draft && (moveMenu single).IsNone)
          "The current-desktop fallback altered the ordinary editor"
    single.Close()
    let empty = create {desktops with visible=c} None
    check (empty.Draft.groups.IsEmpty && empty.DesktopTabs.Length=3) "An empty current desktop hid populated pages"
    empty.Show()
    Application.DoEvents()
    check (empty.Bounds=opening) "Opening on an empty desktop changed the window bounds"
    let blank = empty.Layout
    if blank.height<empty.Size.Height-(blank.height-blank.body) then
        for button in [blank.cancel;blank.save] do
            empty.MouseDown(centre button)
            empty.MouseUp(centre button)
            check (not empty.IsClosed) "Blank space above the footer still activated a button"
    click empty a
    check (empty.Draft.groups=[group] && empty.Bounds=opening) "Browsing from an empty page resized the editor"
    let host = Form.FromHandle(empty.Handle)
    host.ClientSize <- Size(host.ClientSize.Width-Dpi.scale 50,host.ClientSize.Height-Dpi.scale 50)
    let resized = empty.Bounds
    empty.SetPreviews true
    click empty c
    check (empty.Bounds=resized && resized<>opening) "Changing desktop pages or previews undid a manual resize"
    let cancel = centre empty.Layout.cancel
    let visible = Point(cancel.X,cancel.Y+empty.Size.Height-empty.Layout.height)
    empty.MouseDown visible
    empty.MouseUp visible
    check empty.IsClosed "The visible Cancel button failed after a resize"
    let many = {desktops with tabs=desktops.tabs @ [for i in 4..30 -> Guid.NewGuid(),String.replicate 12 (string i)]}
    let narrow = create many None
    narrow.Resize(Size(Dpi.scale 480,Dpi.scale 380))
    narrow.Press(Keys.Control ||| Keys.Shift ||| Keys.Tab)
    check (narrow.ActiveDesktop=fst (List.last many.tabs) &&
           narrow.DesktopTabs |> List.exists(fun (id,r) -> id=narrow.ActiveDesktop && r.Left>=0 && r.Right<=narrow.Size.Width))
          "The narrow desktop bar lost its active page on wraparound"
    narrow.Close()
    printfn "PASS: virtual desktop pages, whole-row drops, cancellation and undo."

/// A row can wrap, gain and lose members, and contain windows that came from
/// different virtual desktops before Save. Only its displayed members should move.
let checkEditedDesktopRows() =
    let a,b,c = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let six = [for i in 1..6 -> IntPtr(9000+i)]
    let extra,stay,loose = IntPtr 9007,IntPtr 9008,IntPtr 9009
    let row = GroupDraft.ofGroup (IntPtr 9010) six (set [six.Head]) Single
    let single = GroupDraft.ofGroup (IntPtr 9011) [extra] Set.empty Single
    let third = GroupDraft.ofGroup (IntPtr 9012) [stay] Set.empty Single
    let group = six@[extra]
    let all = group@[stay;loose]
    let before = {DesktopDraft.ofDesktop [row;single;third] [loose] with manual=Map.ofList [row.group.Value,89]}
    let desks = {visible=a;tabs=[a,"A";b,"B";c,"C"];movable=set all;locations=all |> List.map(fun h -> h,a) |> Map.ofList}
    let windows = all |> List.map(fun h -> {hwnd=h;name=sprintf "Long title for a wrapped window %O" h;minimized=true;icon=None})
    let editor = GroupEditorForm(before,[],windows,None,desktops=desks,previews=false)
    let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
    let room i =
        let r = editor.Layout.rows.[i].band
        Point(r.Right-Dpi.scale 8,r.Bottom-Dpi.scale 4)
    let target id = editor.DesktopTabs |> List.find(fst >> (=) id) |> snd |> centre
    let expected id =
        set [{strip=row.group;origin=a;destination=id;members=six}
             {strip=single.group;origin=a;destination=id;members=[extra]}]
    let effects = TabReveal.forced
    try
        TabReveal.forced <- Some false
        editor.Show()
        Application.DoEvents()
        let form = Form.FromHandle editor.Handle
        let button = form.Controls.Find("Desktop-"+b.ToString("N"),true).[0]
        let bar = button.Parent :?> EditorDesktopBar
        editor.MouseDown(room 1)
        editor.MouseMove(room 0)
        editor.MouseUp(room 0)
        let merged = editor.Draft
        check (merged.groups.Head.tabs=group && (editor.Layout.rows.Head.tabs |> List.distinctBy(fun (_,r) -> r.Top)).Length>1)
              "The setup did not produce a wrapped seven-window row"
        // Exercise native capture across child controls. Content scrolls but
        // desktop targets always use unscrolled client coordinates.
        let send message buttons (p:Point) =
            let xy = IntPtr((p.Y <<< 16) ||| p.X)
            WinUserApi.SendMessage(editor.Handle,message,IntPtr(int buttons),xy) |> ignore
        let opening = form.ClientSize
        form.ClientSize <- Size(opening.Width,Dpi.scale 350)
        let offset = Dpi.scale 22
        check (editor.Layout.height-editor.Size.Height>=offset) "Scroll fixture did not overflow"
        editor.ScrollTo offset
        let grab = room 0
        send WindowMessages.WM_LBUTTONDOWN 1 (Point(grab.X,grab.Y-offset))
        send WindowMessages.WM_MOUSEMOVE 1 (target b)
        check (form.Capture && bar.Target=Some {desktopId=b;refusal=None} && editor.DesktopMoves.IsEmpty)
              "An unsaved membership edit suppressed the row highlight or moved windows on hover"
        send WindowMessages.WM_LBUTTONUP 0 (target b)
        form.ClientSize <- opening
        check (editor.Draft.groups=[third] && editor.Draft.loose=[loose] && set editor.DesktopMoves=expected b && bar.Target.IsNone)
              "The edited row lost a window or used its draft strip as a native owner"
        editor.Press(Keys.Control ||| Keys.Tab)
        check (editor.Draft.groups=[merged.groups.Head] && editor.Draft.manual=before.manual)
              "A wrapped row lost its order, pins or manual token"
        editor.Press(Keys.Control ||| Keys.Z)
        check (editor.Draft=merged && editor.ActiveDesktop=a && editor.DesktopMoves.IsEmpty)
              "Undo should preserve the preceding membership change"
        editor.MouseDown(room 0)
        editor.MouseUp(room 0)
        check (set editor.MarkedTabs=set group) "The row click did not select its windows"
        editor.MouseDown(centre (snd editor.Layout.rows.Head.tabs.Head))
        editor.MouseMove(target b)
        editor.MouseUp(target c)
        check (set editor.DesktopMoves=expected c && editor.Draft.groups=[third])
              "Dragging the selected row by a tab lost the group or used the previous hover destination"
    finally
        editor.Close()
        TabReveal.forced <- effects

    let local,pages = EditorPages.split desks before
    let edited = local |> DesktopDraft.moveToGroup extra 0 None |> DesktopDraft.moveToGroup loose 0 None |> DesktopDraft.newGroup six.Head
    let rest,book = EditorPages.transfer 0 c edited pages
    let pending = {strip=None;origin=a;destination=c;members=[loose]}
    let included = {strip=row.group;origin=a;destination=c;members=six.Tail}
    let added = {strip=single.group;origin=a;destination=c;members=[extra]}
    check (set book.moves=set [included;added;pending] && rest.groups |> List.exists(fun r -> r.tabs=[six.Head]))
          "An edited row moved an unseen sibling, dropped a loose member or duplicated a write"
    let atC,book = EditorPages.select c rest book
    let _,book = EditorPages.transfer 0 a atC book
    check (book.moves.IsEmpty && book.others.[a].manual=before.manual)
          "Returning an edited row did not clear all its native writes"
    let blocked = {desks with movable=desks.movable.Remove extra}
    let _,restricted = EditorPages.split blocked before
    check (EditorPages.transfer 0 b edited restricted=(edited,restricted))
          "A blocked member allowed a partial row move"
    let newRow,book = EditorPages.transfer 2 b edited pages
    check (newRow.groups.Length=2 && book.others.[b].groups=[edited.groups.[2]] &&
           book.moves=[{strip=row.group;members=[six.Head];origin=a;destination=b}])
          "A new draft row did not retain the original owner of its window"
    printfn "PASS: edited and wrapped desktop rows, selected group drag and original owners."

/// Exercise the editor's controls and callbacks without changing Windows desktops.
let checkDesktopManagement() =
    let a,b,c,d = Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()
    let x,y,z = IntPtr 9101,IntPtr 9102,IntPtr 9103
    let first = GroupDraft.ofGroup (IntPtr 9110) [x;y] (set [x]) Single
    let second = GroupDraft.ofGroup (IntPtr 9111) [z] Set.empty Single
    let before = DesktopDraft.ofDesktop [first;second] []
    let baseTabs = [a,"Work";b,"Reading"]
    let original = {visible=a;tabs=baseTabs;locations=Map.ofList [x,a;y,a;z,b];movable=set [x;y;z]}
    let windows = [x;y;z] |> List.map(fun h -> {hwnd=h;name=string h;minimized=false;icon=None})
    let mutable live = original
    let requests = ResizeArray<EditorDesktopChange * (EditorDesktopResult -> unit)>()
    let management tabs action (token:CancellationToken) complete =
        check (tabs=live.tabs && not token.IsCancellationRequested) "The request used labels or a stale desktop order"
        requests.Add(action,complete)
    let respond expected id visible tabs =
        let action,complete = requests.[requests.Count-1]
        check (action=expected) "The request targeted another desktop"
        let actual = EditorDesktopChange.verify live action id visible tabs
        actual |> Option.iter(fun update -> live <- update)
        complete (match actual with Some update -> DesktopUpdated update | None -> DesktopChangeFailed)
    let create() = GroupEditorForm(before,[],windows,None,desktops=live,manageDesktops=management,previews=false)
    let plus (editor:GroupEditorForm) = (Form.FromHandle editor.Handle).Controls.Find("AddDesktop",true).[0] :?> Button
    let arrows (editor:GroupEditorForm) =
        let find name = (Form.FromHandle editor.Handle).Controls.Find(name,true).[0] :?> Button
        find "PreviousDesktops",find "NextDesktops"
    let remove (editor:GroupEditorForm) id =
        editor.DesktopMenu id |> List.pick(function CmiRegular item when item.text=tr Strings.GroupEditor.removeDesktop -> Some item | _ -> None)
    let disabled editor id = (remove editor id).flags.list |> List.contains MenuFlags.MF_GRAYED
    let undo (editor:GroupEditorForm) = editor.Press(Keys.Control ||| Keys.Z)
    let checkSave model delete =
        let mutable pending = None
        let mutable saved = false
        let commit _ _ reply = pending <- Some reply
        let change _ action _ reply =
            check (action=RemoveDesktop(b,a)) "The wrong desktop was removed before saving"
            reply (DesktopUpdated (EditorDesktopChange.verify model action b a [a,"Work"]).Value)
        let guard = GroupEditorForm(before,[],windows,None,desktops=model,manageDesktops=change,commitDesktops=commit,previews=false)
        try
            guard.Saved.Add(fun _ -> saved <- true)
            guard.Show()
            let close = guard.TabMenu x |> List.pick(function CmiRegular item when item.text=tr Strings.GroupEditor.closeOnSave -> Some item | _ -> None)
            close.click()
            if delete then (remove guard b).click()
            guard.Save()
            check (pending.IsSome && not saved && not guard.IsClosed) "Save skipped window validation on the last desktop"
            guard.ObserveDesktop c
            pending.Value DesktopMoveFailed
            check (guard.SystemDesktop=c && guard.Plan.closing=[x] && not saved && not guard.IsClosed)
                  "An unsuccessful save forwarded Close or lost an external desktop change"
            guard.Save()
            pending.Value MovedToDesktop
            check (saved && guard.IsClosed) "A verified retry did not save the single desktop"
        finally if not guard.IsClosed then guard.Close()
    checkSave {original with tabs=[a,"Work"];locations=original.locations.Add(z,a)} false
    checkSave original true
    checkSave original false
    let fallback = GroupEditorForm(before,[],windows,None,desktops=EditorPages.single,previews=false,
                                   commitDesktops=(fun _ _ _ -> failwith "Local fallback called the unavailable desktop manager"))
    fallback.Save()
    check fallback.IsClosed "An unsupported shell blocked ordinary local editing"
    let interrupted = create()
    try
        interrupted.Show()
        (plus interrupted).PerformClick()
        interrupted.ObserveDesktop b
        snd requests.[0] DesktopChangeFailed
        check (interrupted.SystemDesktop=b && interrupted.ActiveDesktop=b && interrupted.Draft.groups=[second])
              "A failed desktop creation swallowed an external desktop switch"
        (plus interrupted).PerformClick()
        interrupted.ObserveDesktop a
        snd requests.[1] (DesktopUpdated {original with tabs=baseTabs@[d,""]})
        check (interrupted.SystemDesktop=a && interrupted.ActiveDesktop=a && interrupted.Draft.groups=[first])
              "A confirmed creation updated the desktop marker without following the external switch"
    finally interrupted.Close()
    requests.Clear()
    let editor = create()
    try
        editor.Show()
        Application.DoEvents()
        let host = Form.FromHandle editor.Handle
        let add = plus editor
        let left,right = arrows editor
        check (not left.Visible && not right.Visible) "All desktop tabs fit but scrolling arrows were visible"
        let bounds = editor.Bounds
        check (add.Visible && add.Enabled && add.AccessibleName=tr Strings.GroupEditor.addDesktop &&
               editor.DesktopTabs |> List.forall(fun (_,r) -> r.Right<add.Left+add.Parent.Left))
              "The new desktop button was missing or obscured the last desktop tab"
        editor.TakeOut x
        let edited = editor.Draft
        check (not (disabled editor b)) "A draft edit disabled removal on another desktop"
        let removeBackground = remove editor b
        removeBackground.click()
        removeBackground.click()
        check (requests.Count=1 && fst requests.[0]=RemoveDesktop(b,a) && not host.Enabled &&
               editor.DesktopTabs.Length=2 && editor.Draft=edited)
              "Removing an occupied background desktop did not issue one direct request or published an unverified change"
        snd requests.[0] DesktopChangeFailed
        check (requests.Count=1 && host.Enabled && editor.Draft=edited && editor.DesktopTabs.Length=2 &&
               editor.ActiveDesktop=a && editor.SystemDesktop=a)
              "Failed removal retried, changed desktops or lost a pending edit"
        requests.Clear()
        add.PerformClick()
        add.PerformClick()
        editor.Press(Keys.Control ||| Keys.S)
        check (requests.Count=1 && not host.Enabled && not editor.IsClosed && editor.DesktopTabs.Length=2)
              "Creation repeated, closed the editor or published a speculative desktop"
        let three = baseTabs@[c,""]
        respond AddDesktop c a three
        check (host.Enabled && editor.DesktopTabs.Length=3 && editor.Bounds=bounds && editor.Draft=edited &&
               editor.ActiveDesktop=a && editor.SystemDesktop=a) "Adding a desktop lost the pending draft or switched away"
        undo editor
        check (editor.Draft.groups=[first] && editor.DesktopTabs.Length=3 && not (disabled editor b))
              "Undo removed an actual desktop or left removal disabled"
        editor.Press(Keys.Control ||| Keys.Y)
        check (editor.Draft=edited && editor.DesktopTabs.Length=3) "Redo lost the new desktop"
        undo editor
        (remove editor a).click()
        check (requests.Count=2 && not host.Enabled && editor.DesktopTabs.Length=3)
              "An occupied desktop did not go directly to Windows"
        respond (RemoveDesktop(a,b)) a b [b,"Reading";c,""]
        let merged = {before with groups=[second;first]}
        check (editor.SystemDesktop=b && editor.ActiveDesktop=b && editor.Draft=merged &&
               editor.DesktopTabs.Length=2 && editor.Bounds=bounds && DesktopPlan.isEmpty editor.Plan)
              "Deleting the current desktop lost a group, reordered its tabs or edited membership"
        editor.Press(Keys.Control ||| Keys.Y)
        check (editor.Draft.groups=second::edited.groups && editor.DesktopTabs.Length=2)
              "Redo lost the edit or resurrected a deleted desktop"
        undo editor
        let destination = editor.DesktopTabs |> List.find(fst >> (=) c) |> snd
        let r = editor.Layout.rows.[1].band
        let point = Point(destination.Left+Dpi.scale 8,destination.Top+Dpi.scale 8)
        editor.MouseDown(Point(r.Right-Dpi.scale 6,r.Bottom-Dpi.scale 4))
        editor.MouseMove point
        editor.MouseUp point
        check (editor.DesktopMoves=[{strip=first.group;members=[x;y];origin=b;destination=c}])
              "The editor attempted a subsequent move from a deleted desktop"
        undo editor
        (remove editor c).click()
        check (requests.Count=3) "An empty desktop required another removal request"
        respond (RemoveDesktop(c,b)) c b [b,"Reading"]
        check (disabled editor b && add.Enabled && editor.DesktopTabs.Length=1 && editor.Draft=merged)
              "The last desktop could be deleted or another could no longer be created"
        (remove editor b).click()
        check (requests.Count=3) "Removal reached the shell without a fallback"
        add.PerformClick()
        respond AddDesktop d b [b,"Reading";d,"";a,"Unexpected"]
        check (editor.DesktopTabs.Length=1 && host.Enabled && editor.Draft=merged)
              "An unverified change left a phantom desktop or discarded the draft"
    finally editor.Close()

    let fresh = GroupEditorForm(before,[],windows,None,desktops=live,manageDesktops=management,previews=false,
                                createDesktopSlide=(fun _ -> None),switchDesktop=(fun _ _ _ _ _ -> failwith "Unexpected desktop switch"))
    let effects = TabReveal.forced
    let mutable refreshes = 0
    fresh.SlideRefreshRequested.Add(fun () -> refreshes <- refreshes+1)
    try
        fresh.Show()
        Application.DoEvents()
        TabReveal.forced <- Some true
        fresh.ObserveDesktop b
        check (refreshes=0) "A single desktop started the background renderer"
        check (fresh.DesktopTabs.Length=1 && (plus fresh).Visible) "A single supported desktop had no way to create a second"
        (plus fresh).PerformClick()
        respond AddDesktop d b [b,"Reading";d,""]
        let expected = if SystemInformation.HighContrast || SystemInformation.TerminalServerSession then 0 else 1
        check (refreshes=expected) "Adding the second desktop did not respect the Windows animation preference"
        TabReveal.forced <- Some false
        fresh.ObserveDesktop b
        check (not (EditorDesktopMotion.enabled()) && refreshes=expected)
              "Reduced motion still prepared a desktop slide"
        check (fresh.DesktopTabs.Length=2 && fresh.Draft=before && not (disabled fresh d))
              "Creation from a single desktop did not enable desktop editing"
        fresh.TakeOut x
        let adjusted = fresh.Draft
        fresh.Press(Keys.Control ||| Keys.Tab)
        check (fresh.Draft.groups.IsEmpty && not (disabled fresh d)) "An edit elsewhere blocked an empty desktop"
        (remove fresh d).click()
        respond (RemoveDesktop(d,b)) d b [b,"Reading"]
        check (fresh.ActiveDesktop=b && fresh.Draft=adjusted && fresh.DesktopTabs.Length=1)
              "Removing the empty desktop lost an edit on the remaining page"
        undo fresh
        check (fresh.Draft=before && fresh.DesktopTabs.Length=1) "Undo restored the removed desktop"
        fresh.Press(Keys.Control ||| Keys.Y)
        check (fresh.Draft=adjusted && fresh.DesktopTabs.Length=1) "Redo lost the remaining page's changes"
        (plus fresh).PerformClick()
        respond AddDesktop d b [b,"Reading";d,""]
        let start = requests.Count
        (remove fresh b).click()
        check (requests.Count=start+1 && fresh.DesktopTabs.Length=2 && fresh.Draft=adjusted)
              "Removing a desktop with unsaved edits changed the draft before Windows responded"
        respond (RemoveDesktop(b,d)) b d [d,""]
        check (fresh.DesktopTabs.Length=1 && fresh.ActiveDesktop=d && fresh.SystemDesktop=d &&
               fresh.Draft=adjusted && fresh.DesktopMoves.IsEmpty && disabled fresh d)
              "Removing an occupied desktop lost edits or left the wrong destination"
        undo fresh
        check (fresh.Draft=before && fresh.DesktopTabs.Length=1 && fresh.SystemDesktop=d)
              "Undo after direct removal changed the Windows desktop"
    finally
        TabReveal.forced <- effects
        fresh.Close()
    let many = baseTabs @ [for i in 3..32 -> Guid.NewGuid(),string i]
    let overflow = GroupEditorForm(before,[],windows,None,desktops={original with tabs=many},manageDesktops=management,previews=false)
    try
        overflow.Show()
        Application.DoEvents()
        let left,right = arrows overflow
        let layout() = overflow.DesktopTabs |> List.map snd,(plus overflow).Bounds
        let fixedBounds = layout()
        let strip = right.Parent :?> EditorDesktopBar
        let marker = desktopMonitorPixels strip
        check (not left.Visible && right.Visible && right.Width=Dpi.scale 32 && right.Height=right.Width)
              "The start of the desktop list showed a dead arrow or a small scroll target"
        right.PerformClick()
        check (left.Left>=Dpi.scale 32 && desktopMonitorPixels strip=marker && (plus overflow).Right<=strip.Width)
              "Scrolling the desktop list obscured its monitor marker or clipped the add button"
        check (left.Visible && right.Visible && layout()=fixedBounds && fst overflow.DesktopTabs.Head=b)
              "Scrolling away from the start moved the controls or lost a direction"
        for _ in many do if right.Visible then right.PerformClick()
        check (left.Visible && not right.Visible && layout()=fixedBounds &&
               fst (List.last overflow.DesktopTabs)=fst (List.last many))
              "The end of the desktop list showed a dead arrow or lost the final desktop"
        for _ in many do if left.Visible then left.PerformClick()
        check (not left.Visible && right.Visible && layout()=fixedBounds && fst overflow.DesktopTabs.Head=a &&
               overflow.ActiveDesktop=a && overflow.SystemDesktop=a) "Scrolling back changed the active desktop or left a dead arrow"
        let form = Form.FromHandle overflow.Handle
        let bar = right.Parent :?> EditorDesktopBar
        let tab (id:Guid) = form.Controls.Find("Desktop-"+id.ToString("N"),true).[0]
        let wheel (control:Control) (point:Point) (delta:int) =
            let p = form.PointToScreen point
            let xy = IntPtr((p.Y <<< 16) ||| (p.X &&& 0xffff))
            WinUserApi.SendMessage(control.Handle,WindowMessages.WM_MOUSEWHEEL,IntPtr(delta <<< 16),xy) |> ignore
        let slot = snd overflow.DesktopTabs.[1]
        let over = Point(slot.Left+slot.Width/2,slot.Top+slot.Height/2)
        wheel (tab b) over -60
        check (fst overflow.DesktopTabs.Head=a) "A partial wheel turn moved a desktop tab"
        wheel form over -60
        check (fst overflow.DesktopTabs.Head=b && left.Visible) "Wheel turns over a desktop button did not reach the bar"
        wheel bar over -240
        check (fst overflow.DesktopTabs.Head=fst many.[3]) "A fast wheel turn lost steps or scrolled twice"
        let row = overflow.Layout.rows.Head.band
        let origin = Point(row.Right-Dpi.scale 6,row.Bottom-Dpi.scale 5)
        wheel (tab b) origin 120
        check (fst overflow.DesktopTabs.Head=fst many.[3]) "A focused button scrolled desktops while the pointer was over the rows"
        wheel form over 600
        check (not left.Visible && fst overflow.DesktopTabs.Head=a && overflow.ActiveDesktop=a &&
               overflow.SystemDesktop=a && overflow.DesktopMoves.IsEmpty) "The wheel wrapped, selected a desktop or changed a draft"
        overflow.MouseDown origin
        overflow.MouseMove over
        check (bar.Target |> Option.exists(fun target -> target.desktopId=b)) "No initial desktop drag target"
        wheel form over -120
        let third = fst many.[2]
        check (bar.Target |> Option.exists(fun target -> target.desktopId=third)) "Wheel scrolling left a stale drag highlight"
        overflow.MouseUp over
        check (overflow.DesktopMoves=[{strip=first.group;members=first.tabs;origin=a;destination=third}])
              "Dropping without another mouse move used the previous desktop"
        bar.Display(Rectangle(0,0,Dpi.scale 420,bar.Height),a,a,Map.empty,fun _ -> [],false)
        check (bar.Tabs.Length=2 && (snd bar.Tabs.Head).Left>=left.Right &&
               (snd (List.last bar.Tabs)).Right<=right.Left && (plus overflow).Right<=bar.Width)
              "The monitor marker displaced a drop target on a narrow desktop strip"
    finally overflow.Close()
    let loose = IntPtr 9177
    let tabs = {original with tabs=baseTabs@[c,"Third"];locations=original.locations.Add(loose,c);movable=original.movable.Add loose}
    let draft = {before with loose=[loose];manual=Map.ofList [first.group.Value,501]}
    let here,book = EditorPages.split tabs draft
    let here,book = EditorPages.transfer 0 b here book
    let there,book = EditorPages.select b here book
    let there,book = EditorPages.transfer 0 c there book
    let third,book = EditorPages.select c there book
    let third,book = EditorPages.transferTab draft loose b third book
    let remaining,book = EditorPages.remove b a book third book
    let outbound = {strip=second.group;members=[z];origin=a;destination=c}
    let inbound = {strip=None;members=[loose];origin=c;destination=a}
    check (book.active=c && remaining.groups=[second] && book.others.[a].groups=[first] &&
           book.others.[a].manual=draft.manual && book.others.[a].loose=[loose] &&
           book.sources.[z]=(second.group,a) && set book.moves=set [outbound;inbound])
          "Removal did not rebase the move source, destination and now-redundant transfer"
    check ((EditorDesktopChange.verify original (RemoveDesktop(b,a)) b a [c,"Work"]).IsNone &&
           (EditorDesktopChange.verify original AddDesktop c a [b,"Reading";a,"Work";c,""]).IsNone &&
           (EditorDesktopChange.verify original AddDesktop c d (baseTabs@[c,""])).IsNone &&
           not (EditorDesktopChange.valid (RemoveDesktop(a,c)) (baseTabs@[c,""])))
          "A changed desktop order, wrong fallback, missing current desktop or reused name passed verification"
    printfn "PASS: desktop creation, direct removal, fallback, history and stale shell results."

/// The full order can alternate between two apps even though the strip has just two stops.
let checkInlineStacks() =
    let browser = [for i in 1..6 -> IntPtr i]
    let editor = [for i in 7..10 -> IntPtr i]
    let b,n = List.head browser,List.head editor
    let interleaved = [browser.[0];browser.[1];n] @ List.skip 2 browser @ editor.Tail
    let app h = if List.contains h browser then "brave.exe" else "Neovim.exe"
    let titles = ["Issues · WindowTabs";"New Tab - Brave";"Pull requests";"leafOfTree/WindowTabs";"Releases · WindowTabs";"New Tab - Brave";
                  "CLAUDE.md";"A11-Audio-Seconds.csv";"WindowTabs$";"WindowTabs$"]
    use web = SystemIcons.Information.ToBitmap()
    use file = SystemIcons.Application.ToBitmap()
    let windows = List.zip (browser@editor) titles |> List.map(fun (hwnd,title) ->
        {hwnd=hwnd;name=title;minimized=true;icon=Some((if List.contains hwnd browser then web else file) :> Image)})
    let row = GroupDraft.ofGroup (IntPtr 100) interleaved Set.empty Single
    let original = DesktopDraft.ofDesktop [row] []
    let make (draft:DesktopDraft) mode =
        let rows = [{group=row.group;frame=Rect(Pt(),Sz(1280,800));active=n}]
        let form = GroupEditorForm(draft,rows,windows,None,previews=false,stackMode=mode,appKey=app,stackFront=[n;browser.[1];b])
        form.Resize(Size(Dpi.scale 720,Dpi.scale 800))
        form
    let form = make original "Accordion"
    let first() = form.Layout.rows.Head
    let blocks() = (first()).blocks |> List.map(fun b -> b.members)
    let blockOf h = (first()).blocks |> List.find(fun block -> List.contains h block.members)
    let visible() = (first()).tabs |> List.map fst
    let opened() = (first()).blocks |> List.filter(fun b -> b.opened) |> List.map(fun b -> b.members)
    let point (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
    let endPoint (r:Rectangle) = Point(r.Right-Dpi.scale 8,(point r).Y)
    let header h = point (blockOf h).capsule
    let rect h = (first()).tabs |> List.find(fst >> (=) h) |> snd
    let memberAt h = point (rect h)
    let outside (block:GroupEditorBlock) =
        let r = snd (List.last block.items)
        Point(r.Right+Dpi.scale 5,(point r).Y)
    let click p = form.MouseDown p; form.MouseUp p
    let drop start finish =
        let prior = form.Draft
        form.MouseDown start
        form.MouseMove finish
        check (form.Draft=prior) "The inline drop moved its target before release"
        form.MouseUp finish
    let undo() = form.Press(Keys.Control ||| Keys.Z)
    let redo() = form.Press(Keys.Control ||| Keys.Y)
    let move key = form.Press(Keys.Alt ||| key)
    check (blocks()=[browser;editor] && visible()=[browser.[1];n] && (opened()).IsEmpty)
        "The folded row ignored the most recent window or repeated a stack"
    click (header b)
    check (visible()=browser@[n] && opened()=[browser] && form.Expanded=None && form.Draft=original && DesktopPlan.isEmpty form.Plan)
        "Opening a stack edited the group or hid a neighbouring stack"
    click (header n)
    check (opened()=[browser;editor] && visible()=browser@editor && form.Draft=original)
        "Opening the second stack closed the first or duplicated its members"
    let rows = (first()).tabs |> List.map(fun (_,r) -> r.Y) |> List.distinct
    check (rows.Length>=2 && (first()).band.Bottom=(snd (List.last (first()).tabs)).Bottom+Dpi.scale GroupEditorMetrics.rowPadding &&
           (first()).tabs |> List.forall(fun (_,r) -> r.Height=Dpi.scale GroupEditorMetrics.tabHeight && r.Right<=(first()).toggle.Left))
        "Inline stacks retained a second panel, an extra preview or an oversized tab"
    let lines = (blockOf b).items |> List.countBy(fun (_,r) -> r.Y) |> List.map snd
    check (lines=[3;3]) (sprintf "Wrapped a six-window stack into uneven lines: %A" lines)
    use picture = form.Render()
    picture.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-inline.png"))

    // Test both directions including the two ends, the seam between members and wrapped lines.
    let insert source target index =
        let r = rect (if index=List.length target then List.last target else List.item index target)
        let destination = Point((if index=List.length target then r.Right-2 else r.Left+2),(point r).Y)
        form.MouseDown (memberAt source)
        form.MouseMove destination
        check (form.Drag |> Option.exists(fun drag ->
            match drag.aim with
            | Some(StackSlot(0,AmongMembers(anchor,slot),line)) -> anchor=List.head target && slot=index && line.Width=0 && line.Y=r.Y
            | _ -> false)) (sprintf "No insertion mark for %A at %d" source index)
        check (form.Draft=original) "Hovering over a member committed the transfer"
        form.MouseUp destination
        let next = List.insertAt index source target
        let rest = (if target=browser then editor else browser) |> List.filter((<>) source)
        let expected = if target=browser then [next;rest] else [rest;next]
        check (blocks()=expected && opened()=expected && visible()=List.concat expected && form.Plan.groups.Head.tabs=List.concat expected)
            (sprintf "Moving %A to position %d closed a stack or changed member order: %A" source index (blocks()))
        undo()
        check (form.Draft=original && opened()=[browser;editor]) "Undo did not restore both open stacks"
        redo()
        check (opened()=expected) "Redo lost the target slot or the independent expansion state"
        undo()
    for i in 0..editor.Length do insert b editor i
    for i in 0..browser.Length do insert n browser i
    let lastAbove,firstBelow = rect browser.[2],rect browser.[3]
    for nearLine in [Point(lastAbove.Right-2,lastAbove.Bottom);Point(firstBelow.Left+2,firstBelow.Top-1)] do
        drop (memberAt n) nearLine
        check (opened()=[List.insertAt 3 n browser;editor.Tail]) "The gap inside a wrapped stack detached a member"
        undo()
    click (header n)
    check (opened()=[browser] && visible()=browser@[n] && form.Draft=original) "Closing the second stack changed the first"
    click (header b)
    check ((opened()).IsEmpty && visible()=[browser.[1];n] && form.Draft=original) "Second click did not restore the folded representatives"
    click (header b)
    move Keys.Right
    check (blocks()=[editor;browser] && form.Plan.groups.Head.tabs=editor@browser && opened()=[browser]) "The arrow moved a single window instead of the whole stack"
    undo()
    check (form.Draft=original && opened()=[browser]) "Undo flattened an interleaved draft"
    drop (header b) (endPoint (blockOf n).bounds)
    check (blocks()=[editor;browser] && form.Plan.groups.Head.tabs=editor@browser) "Capsule drag did not move the complete stack"
    undo()
    drop (memberAt b) (memberAt browser.[1])
    let swapped = [browser.[1];b] @ List.skip 2 browser
    check (blocks()=[swapped;editor] && form.Draft.groups.Head.tabs=[browser.[1];b]@List.skip 2 interleaved &&
           form.Plan.groups.Head.stackChange.IsNone) "Member drag moved the other stack or changed membership"
    click (memberAt b)
    move Keys.Left
    check (form.Draft=original && DesktopPlan.isEmpty form.Plan) "Moving a member back left hidden order changes"
    move Keys.Left
    check (form.Draft=original) "A step past the edge unexpectedly detached a member"
    drop (memberAt b) (outside (blockOf b))
    check (blocks()=[browser.Tail;[b];editor] && form.Draft.groups.Head.stackState.choices.[Tab b]=SeparateTab &&
           opened()=[browser.Tail]) "Detaching an automatic member rejoined it or moved the whole stack"
    let detached = form.Draft
    undo()
    redo()
    check (form.Draft=detached) "Redo lost a detached member"
    drop (memberAt b) (memberAt browser.[2])
    check (blocks()=[browser.[1]::b::List.skip 2 browser;editor]) "Dropping onto a member did not insert at its slot"
    undo()
    undo()
    drop (memberAt b) (point (blockOf n).bounds)
    check (blocks()=[browser.Tail;editor@[b]] && opened()=[browser.Tail;editor@[b]]) "Dropping on a collapsed stack lost either stack"
    undo()
    form.MouseDown (memberAt b)
    form.MouseMove (header n)
    form.Press Keys.Escape
    check (form.Draft=original && form.Drag.IsNone) "Cancelling an inline drag left an edit"
    form.SetPreviews true
    check (opened()=[browser] && (first()).tabs |> List.forall(fun (_,r) -> r.Height>Dpi.scale 96)) "Previews lost the open stack"
    drop (memberAt b) (outside (blockOf b))
    check (blocks()=[browser.Tail;[b];editor]) "Turning previews on scrolled the drop target out from under the pointer"
    undo()
    form.SetPreviews false
    toggleRow form 0
    check (form.Expanded=Some 0 && opened()=[browser] && (first()).picture.Top>(snd (List.last (first()).tabs)).Bottom)
        "The split panel overwrote the stack editor"
    toggleRow form 0
    check (form.Draft=original && opened()=[browser]) "Closing the split panel closed the stack"
    form.Close()

    let pair = {row with tabs=[b;n;browser.[1]]; stackState={StackState.empty with choices=Map.ofList [Tab b,InStack 1;Tab browser.[1],InStack 1]}}
    let manual = make (DesktopDraft.ofDesktop [pair] []) "Off"
    let take (f:GroupEditorForm) p q = f.MouseDown p; f.MouseMove q; f.MouseUp q
    let top = point manual.Layout.rows.Head.blocks.Head.bounds
    manual.MouseDown top
    manual.MouseUp top
    let stack = manual.Layout.rows.Head.blocks.Head
    take manual (point stack.bounds) (outside stack)
    check (manual.Layout.rows.Head.blocks.IsEmpty &&
           manual.Draft.groups.Head.stackState.choices.IsEmpty && manual.Draft.groups.Head.tabs=[browser.[1];b;n])
        "A two-member stack left a phantom header or lost its last tab"
    manual.Close()

    // Both the current split and a parked split are one step each, even going left.
    let panes first second =
        {tree={axis=Stacked;ratio=0.5;first=Leaf(Occupied first);second=Leaf(Occupied second)};focused=[Second]}
    let current,parked = panes n editor.[1],panes editor.[2] editor.[3]
    let members = [b;browser.[1]]
    let splitRow = {pair with tabs=editor@members;panes=Some(Branch current.tree);focused=current.focused;others=[parked]}
    let beside = make (DesktopDraft.ofDesktop [splitRow] []) "Off"
    try
        let stack = beside.Layout.rows.Head.blocks |> List.find(fun block -> block.members=members)
        let handle = point stack.capsule
        beside.MouseDown handle
        beside.MouseUp handle
        let middle = List.take 2 editor @ members @ List.skip 2 editor
        for key,expected in [Keys.Left,middle;Keys.Left,members@editor;Keys.Right,middle;Keys.Right,editor@members] do
            beside.Press(Keys.Alt ||| key)
            check (beside.Draft.groups.Head={splitRow with tabs=expected})
                (sprintf "Moving a stack %A across a split expected %A, got %A" key expected beside.Draft.groups.Head)
        check (DesktopPlan.isEmpty beside.Plan) "Moving a stack back past two splits left a pending edit"
    finally beside.Close()

    let a = {row with tabs=List.take 2 browser; stackState={StackState.empty with styles=Map.ofList [AppStack "BRAVE.EXE",StackDropdown]}}
    let c = {row with group=Some(IntPtr 101);tabs=List.skip 2 browser}
    let between = make (DesktopDraft.ofDesktop [a;c] []) "Accordion"
    let from = point between.Layout.rows.Head.blocks.Head.bounds
    between.MouseDown from
    between.MouseUp from
    let firstTab = between.Layout.rows.Head.blocks.Head.bounds
    let destination = between.Layout.rows.[1].blocks.Head.bounds
    take between (point firstTab) (Point(destination.Right-2,(point destination).Y))
    check (between.Draft.groups.[1].stackState.choices.[Tab b]=SeparateTab &&
           (between.Layout.rows.[1].blocks |> List.map(fun block -> block.members))=[c.tabs;[b]])
        "A member dropped beside another stack silently joined it"
    between.Press(Keys.Control ||| Keys.Z)
    let target = between.Layout.rows.[1].blocks.Head.bounds
    take between (point between.Layout.rows.Head.blocks.Head.capsule) (Point(target.Right-2,(point target).Y))
    let combined = between.Draft.groups.Head
    let firstChoice = combined.stackState.choices.[Tab b]
    check (between.Draft.groups.Length=1 && (between.Layout.rows.Head.blocks |> List.map(fun h -> h.members))=[c.tabs;a.tabs] &&
           (match firstChoice with InStack id -> combined.stackState.style (ManualStack id)=StackDropdown | _ -> false))
        "Transferring a whole stack merged same-app stacks or lost its display mode"
    between.Close()

    // A pair should stay the height of a normal row, including when open.
    let terminals = {row with tabs=[b;browser.[1]]}
    let term = make (DesktopDraft.ofDesktop [terminals] []) "Dropdown"
    let pairHeight = term.Layout.rows.Head.band.Height
    check (term.Layout.rows.Head.blocks.Head.angle=0) "A dropdown stack did not start with a down arrow"
    // The gap between the chevron and number shows the tab surface only when open.
    let solid() =
        use image = term.Render()
        let r = term.Layout.rows.Head.blocks.Head.capsule
        let y = (point r).Y
        image.GetPixel(r.X+Dpi.scale 17,y)<>image.GetPixel(r.Right+Dpi.scale 1,y)
    check (solid()) "The folded editor stack did not have a filled capsule"
    let badge = point term.Layout.rows.Head.blocks.Head.capsule
    term.MouseDown badge
    term.MouseUp badge
    let two = term.Layout.rows.Head
    check (not(solid())) "The open editor stack hid the tab surface inside its outline"
    check (two.band.Height=pairHeight && two.tabs.Length=2 && two.blocks.Head.segments.Length=1 &&
           two.blocks.Head.dropdown && two.blocks.Head.angle=180 && DesktopPlan.isEmpty term.Plan)
        "Opening a pair of windows grew a separate panel or lost the dropdown chevron"
    term.Close()

    // The other stack must clear the first line before newly revealed tabs can occupy it.
    let styles = Map.ofList [AppStack "NEOVIM.EXE",StackDropdown]
    let flow = make (DesktopDraft.ofDesktop [{row with stackState={StackState.empty with styles=styles}}] []) "Accordion"
    flow.Resize(Size(Dpi.scale 1000,Dpi.scale 600))
    let toggleFlow i =
        let at = point flow.Layout.rows.Head.blocks.[i].capsule
        flow.MouseDown at
        flow.MouseUp at
    let folded = flow.Layout
    toggleFlow 1
    let singleLine = flow.Layout
    toggleFlow 0
    let wrapped = flow.Layout
    let across (l:GroupEditorLayout) = l.rows.Head.blocks.Head.bounds.Top=l.rows.Head.blocks.[1].bounds.Top
    check (across singleLine && not(across wrapped)) "The animation fixture did not cross a line break"
    for start,finish in [folded,singleLine;singleLine,wrapped;wrapped,singleLine;singleLine,folded] do
        let motion = GroupEditorStackMotion(start,finish,0,0)
        for frame in 1..19 do
            check (motion.Advance(TabReveal.duration*float frame/20.0)) "The transition ended early"
            let blocks = motion.Frame.rows.Head.blocks
            let first,second = blocks.Head,blocks.[1]
            let overlaps = first.segments |> List.exists(fun r -> second.segments |> List.exists r.IntersectsWith)
            check (abs first.angle=90 && (second.angle=0 || second.angle=180))
                "A moving chevron briefly indicated the other desktop style"
            check (not overlaps && first.capsule.Left=start.rows.Head.blocks.Head.capsule.Left &&
                   first.members=browser && second.members=editor)
                (sprintf "A moving stack covered its neighbour or shifted the first capsule at frame %d" frame)
        check (not(motion.Advance TabReveal.duration) && motion.Frame=finish) "A stack stopped short of its final layout"
    flow.Close()

    // Each manual stack keeps its own display mode and its desktop expansion state.
    let manualGroup =
        let slots = [b;n;browser.[1];editor.[1];browser.[2]]
        let choices = slots |> List.map(fun h -> Tab h,InStack(if List.contains h browser then 7 else 9)) |> Map.ofList
        let state = {StackState.empty with choices=choices;expanded=Set.singleton(ManualStack 7)
                                           styles=Map.ofList [ManualStack 9,StackDropdown]}
        {row with tabs=slots; stackState=state}
    let staged = DesktopDraft.ofDesktop [manualGroup] []
    let mixed = make staged "Off"
    mixed.Resize(Size(Dpi.scale 800,Dpi.scale 500))
    let visibleRow() = mixed.Layout.rows.Head
    let toggle i =
        let at = point (visibleRow()).blocks.[i].capsule
        mixed.MouseDown at
        mixed.MouseUp at
    toggle 0
    toggle 1
    let left,right = (visibleRow()).blocks.Head,(visibleRow()).blocks.[1]
    check (left.bounds.Top=right.bounds.Top && left.segments.Length=1 && right.segments.Length=1 &&
           right.bounds.Left-left.segments.Head.Right>=Dpi.scale GroupEditorMetrics.tabGap)
        "The first stack took the entire line or ran into its neighbour"
    let source = point (visibleRow()).blocks.Head.bounds
    let target = (visibleRow()).blocks.[1].bounds
    take mixed source (endPoint target)
    let after = mixed.Draft.groups.Head
    check ((visibleRow()).blocks |> List.forall(fun stack -> stack.opened) &&
           after.tabs=[browser.[1];browser.[2];n;b;editor.[1]] && after.stackState.choices.[Tab b]=InStack 9 &&
           after.stackState.styles=manualGroup.stackState.styles && after.stackState.expanded=manualGroup.stackState.expanded)
        "An exact manual-stack insertion lost a display choice, member position or expansion"
    let mutable saved = None
    mixed.Saved.Add(fun edits -> saved <- Some edits)
    mixed.Save()
    let plan,_ = saved.Value.Resolve Map.empty
    check (plan.groups.Head.reorder && plan.groups.Head.tabs=after.tabs && snd plan.groups.Head.stackChange.Value=after.stackState)
        "Saving a cross-stack insert changed the staged order or copied the editor's disclosure state"

    // Exercise keyboard reordering, Ctrl-selection and the independent stack capsule.
    let native = GroupEditorForm(original,[{group=row.group;frame=Rect(Pt(),Sz(1280,800));active=n}],windows,None,
                                 previews=false,stackMode="Accordion",appKey=app,stackFront=[n;browser.[1];b])
    let effects = TabReveal.forced
    try
        TabReveal.forced <- Some true
        native.Show()
        let host = Control.FromHandle(native.Handle)
        host.ClientSize <- Size(Dpi.scale 720,Dpi.scale 568)
        let top() = native.Layout.rows.Head
        let click p = native.MouseDown p; native.MouseUp p
        let mark p = native.MouseDown(p,Keys.Control); native.MouseUp p
        let clicked i = click (point (top()).blocks.[i].capsule)
        let pick h = mark (point (snd ((top()).tabs |> List.find(fst >> (=) h))))
        let settled() = pumpUntil "The stack transition never settled" (fun () -> not native.Morphing)
        let folded = (top()).tabs
        check ((top()).blocks.Head.angle= -90) "An accordion stack did not start with a right arrow"
        clicked 0
        check (native.Morphing && (top()).blocks.Head.angle=90 && native.Draft=original)
            "The accordion did not start animating or edited the draft"
        Thread.Sleep(30)
        Application.DoEvents()
        clicked 0
        settled()
        check ((top()).tabs=folded && not native.MenuOpen && DesktopPlan.isEmpty native.Plan)
            "A second click failed to restore the folded positions or opened a menu"
        let neighbour = point (top()).blocks.[1].capsule
        clicked 0
        click neighbour
        check ((top()).blocks |> List.forall(fun b -> b.opened))
            "A click on the moving second capsule went to a newly revealed member instead"
        settled()
        native.Press Keys.Escape
        settled()
        check ((top()).blocks.Head.opened && not (top()).blocks.[1].opened && native.Draft=original)
            "Closing the latest stack disturbed the previous one"
        clicked 0
        settled()
        TabReveal.forced <- Some false
        clicked 1
        check (not native.Morphing && (top()).blocks.[1].opened) "A stack ignored reduced motion"
        let moving,source = (top()).blocks.[1].items.[1]
        TabReveal.forced <- Some true
        clicked 0
        native.MouseDown(point source)
        let target = snd (top()).blocks.Head.items.[1]
        native.MouseMove(Point(target.Left+2,(point target).Y))
        check (not native.Morphing && native.Drag |> Option.exists(fun d ->
            d.hwnd=moving && d.stack.IsNone &&
            match d.aim with Some(StackSlot(0,AmongMembers(anchor,1),_)) -> anchor=b | _ -> false))
            "Starting a drag during expansion picked the wrong member or missed its destination"
        native.Press Keys.Escape
        check (native.Draft=original && native.Drag.IsNone) "Cancelling a drag during expansion edited the draft"
        TabReveal.forced <- Some false
        clicked 0
        clicked 1
        TabReveal.forced <- Some true
        clicked 0
        settled()
        native.Press(Keys.Alt ||| Keys.Left)
        check (native.Draft=original) "Alt+Left moved the first stack past the beginning"
        host.Refresh()
        use rendered = new Bitmap(host.Width,host.Height)
        host.DrawToBitmap(rendered,Rectangle(Point.Empty,rendered.Size))
        rendered.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-inline-window.png"))
        native.Press(Keys.Alt ||| Keys.Right)
        check ((top()).blocks.Head.members=editor) "Alt+Right lost the selection or moved individual members"
        native.Press(Keys.Alt ||| Keys.Left)
        check ((top()).blocks.Head.members=browser) "Moving a stack back did not restore the first visible position"
        pick b
        let bounds = (top()).blocks.[1].bounds
        mark (Point(bounds.Left+Dpi.scale 32,(point bounds).Y))
        pick n
        check (native.MarkedTabs=[b;n])
            "Switching stacks during multi-select discarded the first member"
        check (native.TabMenu b |> List.exists(function CmiDeferred(title,_) -> title=tr Strings.TabMenu.stack | _ -> false))
              "The context menu lost stack operations for selected tabs in different stacks"
        native.ButtonDown(MouseButtons.Right,point (top()).blocks.[1].capsule)
        check native.MenuOpen "The stack header had no context menu"
        let menu = OS().windowsInZorder.list |> List.pick(fun window ->
            match Control.FromHandle(window.hwnd) with
            | :? ThemedContextMenu as m when m.Visible -> Some m
            | _ -> None)
        let offers label = menu.Items |> Seq.cast<ToolStripItem> |> Seq.exists(fun item -> item.Text=tr label)
        check (offers Strings.TabMenu.mergeStacks && offers Strings.TabMenu.unstack &&
               not (offers Strings.TabMenu.addToStack || offers Strings.TabMenu.removeFromStack || offers Strings.TabMenu.removeSelectedFromStack))
            "The stack capsule offered a single-tab edit or hid the whole-stack actions"
        native.DismissMenu()
        host.ClientSize <- Size(Dpi.scale 486,Dpi.scale 480)
        check ((top()).blocks |> List.forall(fun b -> b.bounds.Right<=(top()).toggle.X)) "Narrow stack headers covered the split control"
    finally
        TabReveal.forced <- effects
        native.Close()

/// The group editor's model, its plan and the apply pipeline: the pure parts on handles that
/// stand for windows, then the pipeline on real hidden windows through the production desktop.
let main() =
    let owned = ResizeArray<Img>()
    try
        let side = Dpi.scale 16
        let icon badge =
            let image = new Bitmap(side,side)
            image.SetPixel(0,0,Color.Blue)
            image.SetPixel(1,1,badge)
            image :> Image
        let strip = [Color.Red;Color.Red;Color.Green] |> Seq.map icon |> MenuImages.groupStrip owned |> Option.get
        check (strip.bitmap.Width=side*2+Dpi.scale 3 && strip.bitmap.GetPixel(side+Dpi.scale 3+1,1).ToArgb()=Color.Green.ToArgb())
              "Stack icons must collapse identical copies and retain distinct badges in order"
        let many = seq {
            for i in 1..6 do yield icon (Color.FromArgb(i,0,0))
            failwith "The menu read past the sixth distinct icon" }
        let capped = MenuImages.groupStrip owned many |> Option.get
        check (capped.bitmap.Width=6*side+5*Dpi.scale 3) "The menu truncated distinct icons too early"
    finally
        for image in owned do image.bitmap.Dispose()
    check ((Strings.GroupEditor.applied 2 0 1 3).zh="移动了 2 个窗口，新建了 1 个分组，关闭了 3 个窗口")
          "The Chinese save summary did not describe completed changes"
    let summary = Strings.GroupEditor.applied 2 0 1 0
    check (summary.ja="2 個のウィンドウを移動しました。1 個のグループを作成しました" &&
           summary.ko="창 2개를 이동했습니다. 그룹 1개를 만들었습니다")
          "The Japanese or Korean save summary lost its completed actions"
    let a,b,c,d,e,f = IntPtr 11,IntPtr 22,IntPtr 33,IntPtr 44,IntPtr 55,IntPtr 66
    let pair x y = {tree={axis=SideBySide;ratio=0.5;first=Leaf(Occupied x);second=Leaf(Occupied y)};focused=[First]}
    let occupied hwnd = Leaf(Occupied hwnd)

    // The strip's order as SetTabOrder sets it: the named first, the rest as they were, pinned first.
    check (StripOrder.arrange (fun h -> h=a) [b;a;c;d] [d;c]=[a;d;c;b]) "The order named did not go first with the pinned tab kept first"
    check (StripOrder.arrange (fun _ -> false) [a;b;c] [c;IntPtr 99;a;c]=[c;a;b]) "A window named twice, or not in the strip, changed the order"

    // A group as it stands, parked or not; panes only of its windows.
    let g = GroupDraft.ofGroup (IntPtr 1) [b;a;c;d] (set [a]) (Split(pair a b))
    check (g.tabs=[a;b;c;d] && GroupDraft.paneWindows g=[a;b] && g.focused=[First]) "A group's draft did not keep its panes with the pinned tab first"
    check (GroupDraft.toLayout (GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty (Parked(pair a b)))=Split(pair a b)) "A parked split was not kept as the layout"
    check ((GroupDraft.ofGroup (IntPtr 1) [a;c] Set.empty (Split(pair a b))).panes.IsNone) "A pane of a window not in the group survived"
    check (GroupDraft.toLayout (GroupDraft.ofGroup (IntPtr 1) [a;c] Set.empty GroupLayout.Single)=GroupLayout.Single) "A group with no split got a layout"
    // Tabs along the strip, pinned ones among themselves.
    check ((GroupDraft.moveTab c 0 g).tabs=[a;b;c;d]) (sprintf "A tab moved to the front went before the pinned tab, or between the panes' tabs: %A" (GroupDraft.moveTab c 0 g).tabs)
    check ((GroupDraft.moveTab a 3 g).tabs=[a;b;c;d]) "A pinned tab left the pinned ones"
    let plain = GroupDraft.ofGroup (IntPtr 1) [b;a;c;d] (set [a]) GroupLayout.Single
    check ((GroupDraft.moveTab d 1 plain).tabs=[a;d;b;c]) "A tab did not move to its index"
    check ((GroupDraft.addTab e (Some 1) plain).tabs=[a;e;b;c;d] && (GroupDraft.addTab e None plain).tabs=[a;b;c;d;e] && GroupDraft.addTab b None plain=plain) "Adding a tab went wrong"
    // Among the panes' tabs, a tab moved or added lands after them instead.
    check ((GroupDraft.moveTab d 1 g).tabs=[a;b;d;c] && (GroupDraft.addTab e (Some 1) g).tabs=[a;b;e;c;d]) (sprintf "A tab moved or added between the panes' tabs did not land after them: %A, %A" (GroupDraft.moveTab d 1 g).tabs (GroupDraft.addTab e (Some 1) g).tabs)
    // A window out: its pane closes; a pane out: the window stays a tab.
    let r = GroupDraft.removeWindow b g
    check (r.tabs=[a;c;d] && r.panes.IsNone && r.focused=[]) "Removing a pane window did not end a two-pane split"
    let r2 = GroupDraft.removeFromPane a g
    check (r2.tabs=[a;b;c;d] && r2.panes.IsNone) "Taking a pane out of the split took its window out of the group"
    // Into a cell: the occupant goes back to being a tab; a window not a tab yet joins.
    let p = GroupDraft.putInPane c [Second] g
    check (GroupDraft.paneWindows p=[a;c] && p.focused=[Second] && p.tabs=[a;c;b;d]) (sprintf "A window put in a cell did not take it, with the one put out after the pane tabs: %A" p.tabs)
    let p2 = GroupDraft.putInPane e [Second] g
    check (List.contains e p2.tabs && GroupDraft.paneWindows p2=[a;e]) "A window from outside put in a cell did not join"
    check (GroupDraft.putInPane a [First] g=g) "A window put in its own cell changed something"
    let s = GroupDraft.swapPanes [First] [Second] g
    check (GroupDraft.paneWindows s=[b;a] && s.focused=[Second]) "Swapping two cells did not keep the focus with its window"
    // A pane's tab moved past the other pane's carries its pane: the panes stand in their tabs'
    // order; a tab in no pane moved among them lands after them and changes nothing below.
    let g2 = GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty (Split(pair a b))
    let multi = {g2 with others=[pair c d]}
    check (GroupDraft.seamAfter a multi && not(GroupDraft.seamAfter b multi) && GroupDraft.seamAfter c multi) "The editor joined adjacent splits"
    let second = GroupDraft.forWindow c multi
    check (GroupDraft.paneWindows second=[c;d] && GroupDraft.savedOthers second=[pair a b]) "Selecting another split lost the first one"
    let rows row = DesktopDraft.ofDesktop [row] []
    let change = DesktopPlan.make (rows multi) (rows (GroupDraft.removeFromPane d multi))
    check (change.groups.Head.parkedLayouts=Some [pair a b]) "Editing the second split lost the first one"
    let withParked = {GroupDraft.ofGroup (IntPtr 1) [e;a;b;c;d] Set.empty (Split(pair c d)) with others=[pair a b]}
    check ((GroupDraft.moveTab e 1 withParked).tabs=[a;b;e;c;d]) "Moving a tab into a parked split broke its tab contiguity"
    let separatedParked = {GroupDraft.ofGroup (IntPtr 1) [a;c;b;d;e] Set.empty (Split(pair d e)) with others=[pair a b]}
    check ((GroupDraft.removeFromPane d separatedParked).tabs=[a;b;c;d;e]) "Removing a pane did not restore contiguity for parked splits"
    let m = GroupDraft.moveTab a 1 g2
    check (m.tabs=[b;a;c;d] && GroupDraft.paneWindows m=[b;a] && m.focused=[Second]) (sprintf "A pane tab moved past the other did not take its pane along: %A" m)
    check ((GroupDraft.moveTab c 1 g2).tabs=[a;b;c;d] && GroupDraft.paneWindows (GroupDraft.moveTab c 1 g2)=[a;b]) (sprintf "A tab in no pane moved among the panes' tabs did not land after them, or changed the panes: %A" (GroupDraft.moveTab c 1 g2).tabs)
    // A pane's tab moved away from the other panes' tabs leaves its pane, staying a tab where it
    // was dropped: of two panes, the split ends; of three, the other two remain.
    let away = GroupDraft.moveTab a 3 g2
    check (away.tabs=[b;c;d;a] && away.panes.IsNone) (sprintf "A pane tab moved away from the other's did not leave the split: %A" away)
    let trio = {tree={axis=SideBySide;ratio=0.5;first=Leaf(Occupied a);second=Branch {axis=Stacked;ratio=0.5;first=Leaf(Occupied b);second=Leaf(Occupied c)}};focused=[First]}
    let g3 = GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty (Split trio)
    let third = GroupDraft.moveTab c 3 g3
    check (third.tabs=[a;b;d;c] && GroupDraft.paneWindows third=[a;b] && third.focused=[First]) (sprintf "A pane tab moved away from two others' did not leave its pane alone: %A" third)
    check ((GroupDraft.moveTab c 0 g3).tabs=[c;a;b;d] && GroupDraft.paneWindows (GroupDraft.moveTab c 0 g3)=[c;a;b]) (sprintf "A pane tab moved to the front, still among the panes' tabs, left its pane: %A" (GroupDraft.moveTab c 0 g3))
    // The panes' tabs stand together from the first of them, as on the strip: a window from far
    // along the strip split in beside the one shown brings its tab next to the other's.
    let far = GroupDraft.beside a d SideBySide Second (GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty GroupLayout.Single)
    check (far.tabs=[a;d;b;c] && GroupDraft.paneWindows far=[a;d]) (sprintf "The tab of a window split in from along the strip did not join the other pane's tab: %A" far.tabs)
    let farBack = GroupDraft.beside c b Stacked First (GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty GroupLayout.Single)
    check (farBack.tabs=[a;b;c;d] && GroupDraft.paneWindows farBack=[b;c]) (sprintf "The pane tabs did not stand together from the first of them: %A" farBack.tabs)
    // At an edge: the pane splits, the whole group at the root, and a pane moved leaves its old place.
    let t = GroupDraft.splitAt c [Second] SideBySide Second g
    check (GroupDraft.paneWindows t=[a;b;c] && t.focused=[Second;Second] && GroupDraft.pathOf c t=Some [Second;Second]) "A tab dropped on a pane's edge did not split that pane"
    let t2 = GroupDraft.splitAt c [] Stacked First g
    check (GroupDraft.paneWindows t2=[c;a;b] && t2.focused=[First]) "A tab dropped on the outer edge did not split the whole group"
    // The panes' tabs take the cells' order, the pinned one staying first.
    check (t2.tabs=[a;c;b;d]) (sprintf "The tabs did not take the panes' order once a pane was placed: %A" t2.tabs)
    let t3 = GroupDraft.splitAt a [Second] Stacked Second g
    check (GroupDraft.paneWindows t3=[b;a] && GroupDraft.pathOf a t3=Some [Second] && t3.focused=[Second]) "A pane moved to another edge kept its old place"
    check (GroupDraft.splitAt c [Second;First] SideBySide First g=g) "A split at a path that is not there changed something"
    // Beside the window shown: the first pair with no split; the anchor's pane with one.
    let single = GroupDraft.ofGroup (IntPtr 2) [a;b;c] Set.empty GroupLayout.Single
    let bs = GroupDraft.beside a c SideBySide First single
    check (GroupDraft.paneWindows bs=[c;a] && bs.focused=[First]) "A window put beside the window shown did not make the first pair"
    check (GroupDraft.beside a a SideBySide First single=single && GroupDraft.beside e c SideBySide First single=single) "A window went beside itself or beside a window not in the group"
    check (GroupDraft.paneWindows (GroupDraft.beside b c Stacked Second g)=[a;b;c]) "Beside a pane's window did not split that pane"
    // The split button: the cell cut into the shape, its window first, the rest empty.
    let cut = GroupDraft.cut a [] OneBesideTwo single
    check ((GroupDraft.emptyCells cut).Length=2 && GroupDraft.shapeOf [] cut=Some OneBesideTwo && cut.focused=[First] && GroupDraft.paneWindows cut=[a]) "Cutting the whole content did not leave the other slots empty"
    check (GroupDraft.toLayout cut=GroupLayout.Single) "Empty slots alone made a split at Save"
    let filled = GroupDraft.putInPane b [Second;First] cut
    check (GroupDraft.toLayout filled=Split {pair a b with focused=[Second]}) "A slot filled did not close the other at Save, or lost the focus"
    for shape in GroupDraft.shapes do
        let cut = GroupDraft.cut a [] shape single
        check (GroupDraft.shapeOf [] cut=Some shape && GroupDraft.paneWindows cut=[a]) (sprintf "The %A shape did not read back" shape)
    let cut2 = GroupDraft.cut a [Second] StackedPair g
    // The whole, a pane beside a stacked pair, now has a shape of its own too.
    check (GroupDraft.emptyCells cut2=[[Second;Second]] && GroupDraft.shapeOf [Second] cut2=Some StackedPair && cut2.focused=[Second;First] && GroupDraft.shapeOf [] cut2=Some OneBesideTwo)
          "Cutting a cell in a split did not cut that cell alone"
    check (GroupDraft.paneWindows (GroupDraft.removeCell [Second;Second] cut2)=[a;b] && GroupDraft.removeCell [First] cut2=cut2) "Removing an empty cell went wrong"
    check (GroupDraft.cut e [] StackedPair single=single) "A cut for a window not in the group changed something"
    check (GroupDraft.fits 0 120 (Rect(Pt(),Sz(1000,600))) g && not(GroupDraft.fits 0 120 (Rect(Pt(),Sz(200,600))) g)) "fits did not follow the frame"

    // The desktop: rows and loose windows; moves between them.
    let g1 = GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty (Split(pair a b))
    let g2 = GroupDraft.ofGroup (IntPtr 2) [d] Set.empty GroupLayout.Single
    let desk = DesktopDraft.ofDesktop [g1;g2] [e;f;a]
    check (desk.loose=[e;f] && DesktopDraft.find a desk=InGroup 0 && DesktopDraft.find e desk=Loose && DesktopDraft.find (IntPtr 99) desk=Nowhere) "The desktop draft did not place its windows"
    let appPath h =
        if h=a then @"C:\Tools\One.exe"
        elif h=b || h=e then "one.EXE"
        elif h=c || h=d then "two.exe"
        else ""
    let organize = DesktopDraft.groupByApp (appPath >> AppIdentity.key)
    let organized = organize desk
    check ((organized.groups |> List.map(fun row -> row.group,row.tabs))=[g1.group,[a;b;e];g2.group,[c;d]]
           && organized.loose=[f] && organized.groups.Head.panes=g1.panes)
          "Grouping by app lost a strip, a split, tab order or an unknown window"
    check (organize organized=organized) "Grouping twice changed the draft"
    let staged = desk |> DesktopDraft.moveToClosing e |> organize
    check (staged.closing=[e] && staged.groups.Head.tabs=[a;b]) "Grouping reclaimed a window staged for closing"
    let looseOnly = DesktopDraft.ofDesktop [] [a;c;e;f] |> organize
    check ((looseOnly.groups |> List.map(fun row -> row.tabs))=[[a;e]] && looseOnly.loose=[c;f])
          "Grouping loose windows did not leave singletons alone"
    let reused = {organized with manual=Map.ofList [IntPtr 1,31;IntPtr 2,32]}
    let cleared = organize reused
    let metadata = DesktopPlan.make reused cleared
    check (metadata.groups.IsEmpty && not(DesktopPlan.isEmpty metadata) && metadata.releaseManual=reused.manual)
          "An unchanged app layout kept its manual groups"
    check (DesktopPlan.isEmpty (DesktopPlan.make reused reused)) "An untouched draft cleared its manual groups"
    check ((DesktopDraft.groupByApp (fun _ -> "") reused).manual=reused.manual) "Unknown apps lost their manual group"
    let edited = DesktopDraft.moveToGroup f 0 None cleared |> DesktopPlan.make reused
    check (edited.releaseManual=Map.ofList [IntPtr 2,32]) "A manual move after organizing lost its destination"
    let byApp = DesktopPlan.make desk organized
    check (byApp.groups.Length=2 && byApp.groups |> List.forall(fun step -> set step.joining=step.appArrivals))
          "Save lost the origin of arrivals from other groups or loose windows"
    let movedFirst = desk |> DesktopDraft.moveToGroup e 0 None |> organize |> DesktopPlan.make desk
    check (movedFirst=byApp) "A manual move before Group by app still made the destination manual"
    let splitOff = DesktopDraft.ofDesktop [g1] [] |> organize
    check (splitOff.groups.[1].appArrivals=set [c] && looseOnly.groups.Head.appArrivals=set [a;e])
          "A new group made by app was treated as a manual group"
    let mixed = organized |> DesktopDraft.moveToGroup f 0 None |> DesktopPlan.make desk
    check (mixed.groups.Head.appArrivals=set [e] && mixed.groups.Head.joining=[e;f])
          "A later manual addition inherited the automatic grouping"
    let selection = TabSelection()
    let order = [a;b;c;d;e]
    let strip = TabSelection(explicitMarks=true)
    strip.press(order,a,false,false,a)
    strip.single a
    for clicked in [a;c] do
        strip.press(order,clicked,false,true,a)
        check (strip.items order=[clicked]) "Ctrl-click should mark only the clicked tab, including the active one"
        strip.press(order,clicked,false,true,a)
        check (strip.items order=[]) "A second Ctrl-click should clear the mark"
    selection.press(order,c,false,true,a)
    check (selection.items order=[a;c]) "Ctrl-click did not keep the active window"
    selection.press(order,e,true,false,a)
    check (selection.items order=[c;d;e]) "Shift-click did not extend from the anchor"
    selection.press(order,d,false,true,a)
    check (selection.items order=[c;e]) "Ctrl-click did not remove the clicked window"
    check (not(selection.canDoubleClickRename(false,false))) "Releasing Ctrl before the second click allowed rename"
    selection.press(order,c,false,false,a)
    selection.single c
    check (not(selection.canDoubleClickRename(false,false))) "Collapsing a multi-selection on release allowed rename"
    selection.press(order,c,false,false,a)
    check (selection.canDoubleClickRename(false,false) && not(selection.canDoubleClickRename(true,false)) && not(selection.canDoubleClickRename(false,true)))
          "Only an unmodified double-click on a single tab should rename it"
    let block = DesktopDraft.moveBlock [a;b;c;e] 1 0 desk
    check (block.groups.Length=1 && block.groups.Head.tabs=[a;b;c;e;d] && block.loose=[f]) "A batch lost its destination when its source row emptied"
    let stackRow (id:int) tabs style =
        let stacks = {StackState.empty with choices=tabs |> List.map(fun h -> Tab h,InStack 12) |> Map.ofList
                                            styles=Map.ofList [ManualStack 12,style]}
        {GroupDraft.ofGroup (IntPtr id) tabs Set.empty GroupLayout.Single with stackState=stacks}
    let separateRows = DesktopDraft.ofDesktop [stackRow 1 [a;b] StackDropdown;stackRow 2 [c;d] StackAccordion] []
    let merged = DesktopDraft.moveBlock [a;b] 1 2 separateRows
    let mergedStacks = merged.groups.Head.stackState
    let stackKey h = match mergedStacks.choices.[Tab h] with InStack id -> ManualStack id | _ -> failwith "Missing stack"
    check (merged.groups.Length=1 && stackKey a=stackKey b && stackKey c=stackKey d && stackKey a<>stackKey c &&
           mergedStacks.style (stackKey a)=StackDropdown && mergedStacks.style (stackKey c)=StackAccordion)
          "A group merge joined two unrelated stacks that had the same local id or changed their styles"
    let singleMove = DesktopDraft.moveToGroup a 1 None separateRows
    check (singleMove.groups.Head.stackState=StackState.empty && not (singleMove.groups.[1].stackState.choices.ContainsKey(Tab a)))
          "Moving one member in the editor left a one-tab stack or carried its old membership"
    let pinnedDesk = DesktopDraft.ofDesktop [{g1 with pinned=Set.singleton a};g2] []
    let movedPins = DesktopDraft.moveBlock [a;c] 1 1 pinnedDesk
    check (movedPins.groups.[1].tabs=[a;d;c] && movedPins.groups.[1].pinned=Set.singleton a)
          "A multi-tab move placed a pinned arrival behind unpinned tabs"
    check ((DesktopDraft.moveToGroup a 1 None pinnedDesk).groups.[1].tabs=[a;d] &&
           (DesktopDraft.newGroup a pinnedDesk).groups.[2].pinned=Set.singleton a)
          "Moving a pinned tab to another strip lost its pin"
    let m = DesktopDraft.moveToGroup c 1 (Some 0) desk
    check (m.groups.[0].tabs=[a;b] && m.groups.[1].tabs=[c;d]) "A tab moved to another row did not land at its index"
    let m2 = DesktopDraft.moveToGroup d 0 None desk
    check (m2.groups.Length=1 && m2.groups.[0].tabs=[a;b;c;d]) "A row emptied by a move stayed"
    let m3 = DesktopDraft.moveToGroup c 0 (Some 0) desk
    check (m3.groups.[0].tabs=[c;a;b] && GroupDraft.paneWindows m3.groups.[0]=[a;b]) "A tab moved within its row lost the panes"
    let m4 = DesktopDraft.moveToLoose b desk
    check (m4.groups.[0].tabs=[a;c] && m4.groups.[0].panes.IsNone && m4.loose=[e;f;b] && DesktopDraft.moveToLoose b m4=m4) "A pane window made loose did not close its pane"
    let m5 = DesktopDraft.moveToGroup e 0 None desk |> DesktopDraft.edit 0 (GroupDraft.putInPane e [Second])
    check (m5.loose=[f] && GroupDraft.paneWindows m5.groups.[0]=[a;e] && m5.groups.[0].tabs=[a;e;b;c]) (sprintf "A loose window put in a pane did not join the row next to the other pane tab: %A" m5.groups.[0].tabs)
    let m6 = DesktopDraft.newGroup f desk |> DesktopDraft.newGroup d
    check (m6.loose=[e] && (m6.groups |> List.map(fun g -> g.group,g.tabs))=[Some(IntPtr 1),[a;b;c];None,[f];None,[d]]) "New rows did not come above the loose row, or the row left empty stayed"
    check (DesktopDraft.newGroup (IntPtr 99) desk=desk) "A window from nowhere made a row"
    // The bin: a window put in it leaves its group and its pane, closes on Save, and comes back
    // out as any window moves.
    let binned = DesktopDraft.moveToClosing b desk |> DesktopDraft.moveToClosing e
    check (binned.closing=[b;e] && binned.loose=[f] && binned.groups.[0].tabs=[a;c] && binned.groups.[0].panes.IsNone && DesktopDraft.find b binned=Closing)
          (sprintf "A window put in the bin did not leave its row and pane: %A" binned)
    check (DesktopDraft.moveToClosing b binned=binned && DesktopDraft.moveToClosing (IntPtr 99) desk=desk) "The bin took a window twice, or one from nowhere"
    let back = DesktopDraft.moveToLoose b binned |> DesktopDraft.moveToGroup e 1 None
    check (back.closing.IsEmpty && back.loose=[f;b] && back.groups.[1].tabs=[d;e]) (sprintf "A window taken out of the bin stayed in it: %A" back)
    let planClose = DesktopPlan.make desk binned
    check (planClose.closing=[b;e] && planClose.detached.IsEmpty && not (DesktopPlan.isEmpty planClose)
           && planClose.groups |> List.forall(fun step -> not (List.contains b step.tabs)))
          (sprintf "Save did not plan to close the bin's windows, or kept one in its group: %A" planClose)
    check (DesktopDraft.emptyCells (DesktopDraft.edit 0 (GroupDraft.cut a [First] ThreeColumns) desk)=2) "The desktop did not count its empty cells"
    let withEmptyOther = DesktopDraft.ofDesktop [{g1 with others=[{pair a b with tree={axis=SideBySide;ratio=0.5;first=occupied a;second=Leaf Empty}}]}] [d;e;f]
    check (DesktopDraft.emptyCells withEmptyOther=1) "The desktop did not count empty cells in parked splits"
    let deskOthers = DesktopDraft.ofDesktop [{GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty GroupLayout.Single with others=[pair a b]};g2] [e;f]
    check ((DesktopDraft.moveBlock [d;e] 0 1 deskOthers).groups.[0].tabs=[a;b;d;e;c]) "Moving a block into a parked split broke its pane tab contiguity"

    // The plan: only what changed, per group.
    check (DesktopPlan.isEmpty (DesktopPlan.make desk desk)) "An unchanged desktop made a plan"
    let planMove = DesktopPlan.make desk m
    check (planMove.detached=[] && planMove.groups.Length=1) "Moving one window planned work for the group it left"
    let step = planMove.groups.Head
    check (step.group=Some(IntPtr 2) && step.joining=[c] && step.reorder && step.layout=None && step.tabs=[c;d]) "A window joining at the front was not planned as joining and reordering"
    let planLoose = DesktopPlan.make desk m4
    check (planLoose.detached=[b] && planLoose.groups.IsEmpty) "A window made loose was not planned as detached, or its pane's closing was"
    let planNew = DesktopPlan.make desk m6
    check ((planNew.groups |> List.map(fun p -> p.group,p.joining,p.reorder,p.layout))=[None,[f],false,None;None,[d],false,None] && planNew.detached=[]) "New groups were not planned"
    let planSplit = DesktopPlan.make desk (DesktopDraft.edit 0 (GroupDraft.splitAt c [Second] Stacked Second) desk)
    let expected = Split {tree={axis=SideBySide;ratio=0.5;first=occupied a;second=Branch {axis=Stacked;ratio=0.5;first=occupied b;second=occupied c}};focused=[Second;Second]}
    check ((planSplit.groups |> List.map(fun p -> p.group,p.joining,p.reorder,p.layout))=[Some(IntPtr 1),[],false,Some expected]) "A split alone was not planned as a layout"
    let planPane = DesktopPlan.make desk m5
    check ((planPane.groups |> List.map(fun p -> p.joining,p.reorder,p.layout))=[[e],true,Some(Split {pair a e with focused=[Second]})]) "A window joining into a pane was not planned as joining, next to the other pane tab, with the layout"
    check ((DesktopPlan.make desk (DesktopDraft.moveToGroup e 0 None desk |> DesktopDraft.moveToGroup f 0 None)).groups.Head.reorder) "Two windows joining did not set the order"

    // ReplaceLayout: the layout itself, pruned by the group; None ends the split.
    check (SplitView.apply a (ReplaceLayout(Some(pair a b))) GroupLayout.Single=Split(pair a b)) "ReplaceLayout did not start a split"
    check (SplitView.apply a (ReplaceLayout None) (Split(pair a b))=GroupLayout.Single) "ReplaceLayout None did not end the split"
    check (SplitView.apply a (ReplaceLayout(Some(pair b c))) (Parked(pair a b))=Split(pair b c)) "ReplaceLayout on a parked split did not show the new one"
    check (SplitView.apply a (ReplaceLayout(Some {pair a b with focused=[Second;First]})) GroupLayout.Single=Split(pair a b)) "A focus on no pane was not put on a window"

    // The pipeline on real windows: one group gives a window to another and one to a new group,
    // loses one to the desktop, takes one in at the front and splits two side by side.
    let directory = Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(directory) |> ignore
    let previousDirectory = Environment.CurrentDirectory
    Environment.CurrentDirectory <- directory
    try
        use settings = new Settings(true)
        let api = settings :> ISettings
        api.setValue("enableCtrlNumberHotKey",box false)
        api.setValue("autoHideMode",box "Never")
        let organizer = GroupEditorForm(desk,[],[],None,appKey=appPath)
        try
            organizer.Show()
            Application.DoEvents()
            let host = Control.FromHandle(organizer.Handle)
            let children = host.Controls |> Seq.cast<Control> |> Seq.collect(fun c -> c.Controls |> Seq.cast<Control>)
            let button = children |> Seq.pick(function :? SettingsActionButton as b when b.Text=tr Strings.GroupEditor.groupByApp -> Some b | _ -> None)
            let label = children |> Seq.find(fun c -> c.Text=tr Strings.GroupEditor.previews)
            check (button.Visible && button.Text=tr Strings.GroupEditor.groupByApp && button.Left>=0 && button.Right<label.Left)
                  "Group by app was not visible beside Show previews"
            use header = new Bitmap(button.Parent.Width,button.Parent.Height)
            button.Parent.DrawToBitmap(header,button.Parent.ClientRectangle)
            header.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-header.png"))
            let historyButton name = children |> Seq.find(fun c -> c.AccessibleName=tr name) :?> Button
            let undo = historyButton Strings.GroupEditor.undo
            let redo = historyButton Strings.GroupEditor.redo
            let tools = children |> Seq.filter(fun c -> c.Visible && c.Left<button.Left) |> Seq.toList
            check (tools=[undo :> Control;redo :> Control]) "Extra buttons returned beside Undo and Redo"
            check (not undo.Enabled && not redo.Enabled && redo.Right<button.Left) "The history buttons started active or overlapped Group by app"
            button.PerformClick()
            check (organizer.Draft=organized && not organizer.IsClosed && organizer.Plan=DesktopPlan.make desk organized)
                  "Group by app did not stage the expected changes for Save"
            button.PerformClick()
            check (undo.Enabled && not redo.Enabled) "The first edit did not enable Undo alone"
            undo.PerformClick()
            check (organizer.Draft=desk && DesktopPlan.isEmpty organizer.Plan && not undo.Enabled && redo.Enabled)
                  "Undo did not reverse Group by app as a single edit"
            organizer.SetPreviews(not organizer.Previews)
            redo.PerformClick()
            check (organizer.Draft=organized && not redo.Enabled) "A preview change consumed Redo"
            organizer.Press(Keys.Control ||| Keys.Z)
            organizer.Press(Keys.Control ||| Keys.Shift ||| Keys.Z)
            check (organizer.Draft=organized) "Ctrl+Shift+Z did not redo the grouping"
            organizer.Press(Keys.Control ||| Keys.Z)
            organizer.TakeOut b
            let branch = organizer.Draft
            organizer.Press(Keys.Control ||| Keys.Y)
            check (branch<>desk && organizer.Draft=branch && not redo.Enabled) "A new edit retained the old redo branch"
        finally organizer.Close()
        // Preview cards wrap without changing the draft, and clipping keeps the source scale.
        check (GroupEditorPicture.dragOffset (Size(180,126)) (Size(60,30)) (Point(179,125))=Point(59,29)) "A corner grab lay outside the carried title"
        check (GroupEditorPicture.dragOffset (Size(60,30)) (Size(60,30)) (Point(20,15))=Point(20,15)) "A compact tab changed its grab point"
        let cropped = GroupEditorPreview.projection true (Size(1000,800)) (Rectangle(10,20,200,96)) (Rectangle(0,50,500,500))
        check (cropped=Some(Rectangle(10,50,200,66),Rectangle(0,150,1000,330))) "Scrolling stretched or exposed the cropped source"
        let fitted = GroupEditorPreview.projection false (Size(1000,800)) (Rectangle(0,0,400,200)) (Rectangle(0,0,400,200))
        check (fitted=Some(Rectangle(75,0,250,200),Rectangle(0,0,1000,800))) "The hover preview cropped the complete window"
        let previewHandles = [1..8] |> List.map(fun i -> IntPtr(10000+i))
        let previewDraft = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 90) previewHandles Set.empty Single] []
        let previewWindows = previewHandles |> List.map(fun h -> {hwnd=h;name="Window "+string h;icon=None;minimized=true})
        let previewFrame = Rect(Pt(0,0),Sz(1200,800))
        let previewEditor = GroupEditorForm(previewDraft,[{group=Some(IntPtr 90);frame=previewFrame;active=previewHandles.Head}],previewWindows,None)
        try
            previewEditor.Resize(Size(Dpi.scale 820,Dpi.scale 600))
            previewEditor.SetPreviews true
            let row = previewEditor.Layout.rows.Head
            check ((row.tabs |> List.map fst)=previewHandles) "Preview wrapping changed tab order"
            check ((row.tabs |> List.map(fun (_,r) -> r.Y) |> List.distinct).Length=2) "Eight preview cards did not wrap into two rows"
            check (row.tabs |> List.forall(fun (_,r) -> r.Height=Dpi.scale 126 && r.Right<=row.band.Right)) "Preview cards escaped the group or changed height"
            check (previewEditor.Draft=previewDraft && DesktopPlan.isEmpty previewEditor.Plan) "Changing preview mode edited the draft"
            previewEditor.Resize(Size(Dpi.scale 820,Dpi.scale 320))
            previewEditor.Show()
            let host = Control.FromHandle(previewEditor.Handle)
            let bar = host.Controls |> Seq.cast<Control> |> Seq.pick(fun c -> match c with :? SettingsScrollBar as bar -> Some bar | _ -> None)
            check bar.Visible "Overflowing preview rows did not show the settings scrollbar"
            if not SystemInformation.HighContrast then
                let sample() =
                    use image = new Bitmap(bar.Width,bar.Height)
                    bar.DrawToBitmap(image,bar.ClientRectangle)
                    image.GetPixel(Dpi.scale 6,Dpi.scale 8).ToArgb()
                let thin = sample()
                typeof<SettingsScrollBar>.GetMethod("OnMouseEnter",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).Invoke(bar,[|box EventArgs.Empty|]) |> ignore
                pumpUntil "The editor scrollbar did not widen on hover" (fun () -> sample()<>thin)
            previewEditor.Resize(Size(Dpi.scale 820,Dpi.scale 600))
            use previewImage = previewEditor.Render()
            previewImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-previews.png"))
            let start = snd row.tabs.[4]
            let target = snd row.tabs.[1]
            previewEditor.MouseDown(Point(start.X+10,start.Y+10))
            previewEditor.MouseMove(Point(target.X+2,target.Y+10))
            previewEditor.MouseUp(Point(target.X+2,target.Y+10))
            check (previewEditor.Draft.groups.Head.tabs.[1]=previewHandles.[4]) "Dragging across wrapped preview rows did not reorder"
            toggleRow previewEditor 0
            let expandedPreview = previewEditor.Layout.rows.Head
            check (expandedPreview.expanded && expandedPreview.picture.Y>=(expandedPreview.tabs |> List.map(fun (_,r) -> r.Bottom) |> List.max)) "Expanded content overlapped wrapped preview cards"
            check expandedPreview.splitButton.IsSome "Preview mode removed the existing split editor"
            let edited = previewEditor.Draft
            previewEditor.SetPreviews false
            check (previewEditor.Draft=edited && previewEditor.Layout.rows.Head.tabs |> List.forall(fun (_,r) -> r.Height=Dpi.scale 30)) "Turning previews off lost edits or kept card heights"
            let r = snd previewEditor.Layout.rows.Head.tabs.Head
            previewEditor.MouseDown(Point(r.X+10,r.Y+10))
            previewEditor.SetPreviews true
            check (not previewEditor.Previews) "A preference change rearranged cards during a gesture"
            previewEditor.Press Keys.Escape
            check (previewEditor.Previews && previewEditor.Draft=edited) "Cancelling the gesture lost edits or the pending preview preference"
        finally previewEditor.Close()
        // Half-width groups pair in order; crossing the size threshold waits for the drop.
        let packingDpi = Dpi.value()
        try
            for dpi in [96;144;192] do
                Dpi.set dpi
                let handles = [21..28] |> List.map IntPtr
                let drafts = [[handles.[0];handles.[1]];[handles.[2];handles.[3]];[handles.[4];handles.[5];handles.[6]];[handles.[7]]]
                             |> List.mapi(fun i tabs -> GroupDraft.ofGroup (IntPtr(200+i)) tabs Set.empty Single)
                let packedDraft = DesktopDraft.ofDesktop drafts []
                let rows = drafts |> List.map(fun g -> {group=g.group;frame=previewFrame;active=g.tabs.Head})
                let windows = handles |> List.map(fun h -> {hwnd=h;name="W";icon=None;minimized=true})
                let packed = GroupEditorForm(packedDraft,rows,windows,None,previews=true)
                try
                    packed.Resize(Size(Dpi.scale 1000,Dpi.scale 900))
                    let bands() = packed.Layout.rows |> List.map(fun r -> r.band)
                    let original = bands()
                    let grab = snd packed.Layout.rows.Head.tabs.Head
                    let corner = Point(grab.Right-2,grab.Bottom-2)
                    packed.MouseDown corner
                    let offset = packed.Drag.Value.offset
                    check (offset.X>=0 && offset.X<Dpi.scale 100 && offset.Y>=0 && offset.Y<Dpi.scale 30) "Dragging a short title from a preview corner left it away from the pointer"
                    packed.MouseMove(Point(corner.X+20,corner.Y+20))
                    check (packed.Drag.Value.offset=offset) "Beginning the drag changed its grab point"
                    packed.Press Keys.Escape
                    check (original.[0].Y=original.[1].Y && original.[0].Right<original.[1].Left) "Adjacent small groups did not share a line"
                    check (original.[2].Width>original.[0].Width && original.[2].Y>=original.[0].Bottom) "A large group did not occupy a full line"
                    check (original.[3].Width=original.[0].Width && original.[3].Left=original.[0].Left && original.[3].Y>=original.[2].Bottom) "An unpaired group moved out of order or filled the line"
                    for index in [1;0] do
                        let beforeTabs = packed.Layout.rows.[index].tabs
                        toggleRow packed index
                        let expanded = packed.Layout.rows.[index]
                        let neighbour = packed.Layout.rows.[1-index]
                        check (expanded.expanded && expanded.band=original.[index] && expanded.tabs=beforeTabs) "Expansion moved the original group or its preview cards"
                        check (expanded.picture.Left=original.[2].Left+Dpi.scale 10 && expanded.picture.Width=original.[2].Width-Dpi.scale 20 && expanded.picture.Top>original.[index].Bottom) "Expanded content did not span the width below the original row"
                        check (neighbour.band=original.[1-index]) "Expansion moved the paired neighbour"
                        check (packed.Draft=packedDraft && (packed.Layout.rows |> List.map(fun row -> row.index))=[0;1;2;3]) "Visual expansion reordered draft groups or layout indices"
                        check (packed.Layout.rows.[2].band.Top>expanded.picture.Bottom) "Expansion overlapped the following row"
                        if dpi=96 && index=1 then
                            use image = packed.Render()
                            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-expanded-inline.png"))
                        let neighbourTab = snd neighbour.tabs.Head
                        packed.MouseDown(Point(neighbourTab.X+10,neighbourTab.Y+10))
                        packed.MouseMove(Point(expanded.picture.Left+1,expanded.picture.Top+expanded.picture.Height/2))
                        check (packed.Drag |> Option.exists(fun d -> match d.aim with Some(CellEdge(row,_,_,_)) -> row=index | _ -> false)) "The full-width panel did not accept a drop outside its original half row"
                        packed.Press Keys.Escape
                        check (packed.Draft=packedDraft && packed.Layout.rows.[1-index].band=original.[1-index]) "Cancelling a panel drag moved or edited the neighbouring group"
                        while packed.Expanded.IsSome do packed.Press Keys.Escape
                        check (bands()=original) "Collapsing a half-row group did not restore the layout"
                    if dpi=96 then
                        use image = packed.Render()
                        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-packed.png"))
                    let source = snd packed.Layout.rows.[0].tabs.Head
                    let target = snd packed.Layout.rows.[1].tabs.[1]
                    let at = Point(target.Right+3,target.Y+10)
                    packed.MouseDown(Point(source.X+10,source.Y+10))
                    packed.MouseMove at
                    check (bands()=original && packed.Draft=packedDraft) "A half-width target moved or changed membership before release"
                    packed.Press Keys.Escape
                    check (bands()=original && packed.Draft=packedDraft) "Cancelling a preview drag changed its layout"
                    packed.MouseDown(Point(source.X+10,source.Y+10))
                    packed.MouseMove at
                    packed.MouseUp at
                    check (packed.Draft.groups.[1].tabs=[handles.[2];handles.[3];handles.[0]]) "Dropping into the right-hand group lost tab order"
                    check (packed.Layout.rows.[1].band.Width=original.[2].Width) "A group crossing half-width did not grow after release"
                    toggleRow packed 0
                    check (packed.Layout.rows.Head.expanded && packed.Layout.rows.Head.picture.Width=original.[2].Width-Dpi.scale 20) "An expanded small group did not have full-width content"
                    while packed.Expanded.IsSome do packed.Press Keys.Escape
                    let beforeLast = bands()
                    let lastSource = snd packed.Layout.rows.Head.tabs.Head
                    let lastTarget = snd packed.Layout.rows.[1].tabs.Head
                    let lastAt = Point(lastTarget.X+2,lastTarget.Y+10)
                    packed.MouseDown(Point(lastSource.X+10,lastSource.Y+10))
                    packed.MouseMove lastAt
                    let lastDrag = packed.Drag
                    check (bands()=beforeLast && packed.Draft.groups.Length=4) "A group's last tab removed its band before release"
                    packed.MouseUp lastAt
                    check (packed.Draft.groups.Length=3) (sprintf "The emptied group remained after release: dpi=%d closed=%b expanded=%A drag=%A source=%A target=%A groups=%A" dpi packed.IsClosed packed.Expanded lastDrag lastSource lastTarget (packed.Draft.groups |> List.map(fun g -> g.tabs)))
                    // A narrow editor cannot fit even one card into a half row.
                    packed.Resize(Size(Dpi.scale 400,Dpi.scale 900))
                    let narrow = packed.Layout.rows
                    check (narrow |> List.pairwise |> List.forall(fun (a,b) -> a.band.Bottom<=b.band.Top)) "Narrow groups overlapped instead of using full lines"
                finally packed.Close()
                let multi = GroupEditorForm(packedDraft,rows,windows,None,previews=true)
                try
                    multi.Resize(Size(Dpi.scale 1000,Dpi.scale 900))
                    for _,r in multi.Layout.rows.Head.tabs do
                        let pt = Point(r.X+10,r.Y+10)
                        multi.MouseDown(pt,keys=Keys.Control)
                        multi.MouseUp pt
                    let before = multi.Layout.rows |> List.map(fun r -> r.band)
                    let source = snd multi.Layout.rows.Head.tabs.Head
                    let target = snd multi.Layout.rows.[1].tabs.[1]
                    let at = Point(target.Right+3,target.Y+10)
                    multi.MouseDown(Point(source.X+10,source.Y+10))
                    multi.MouseMove at
                    check (multi.Draft=packedDraft && (multi.Layout.rows |> List.map(fun r -> r.band))=before) "Moving multiple cards rearranged groups before release"
                    multi.MouseUp at
                    check (multi.Draft.groups.Head.tabs=[handles.[2];handles.[3];handles.[0];handles.[1]]) "A block drop lost the destination or selected order"
                finally multi.Close()
        finally Dpi.set packingDpi
        // Live DWM cards remain inline; clicking expands and collapses with a transition.
        use previewSource = new Form(Text="Preview fixture",Size=Size(640,480))
        previewSource.Show()
        let sourceHandle = previewSource.Handle
        let nativeDraft = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 91) [sourceHandle] Set.empty Single] []
        let nativeEditor = GroupEditorForm(nativeDraft,[{group=Some(IntPtr 91);frame=previewFrame;active=sourceHandle}],
                                          [{hwnd=sourceHandle;name="Preview fixture";icon=None;minimized=false}],None,previews=true)
        try
            nativeEditor.Show()
            Application.DoEvents()
            check (nativeEditor.PreviewCount=1) "The visible card did not register a live thumbnail"
            let r = snd nativeEditor.Layout.rows.Head.tabs.Head
            nativeEditor.MouseMove(Point(r.X+10,r.Y+Dpi.scale 40))
            let host = Control.FromHandle(nativeEditor.Handle) :?> Form
            let owned = host.OwnedForms.Length
            Thread.Sleep(450)
            Application.DoEvents()
            check (host.OwnedForms.Length=owned) "Hovering a card opened an unwanted preview window"
            let click = Point(r.X+10,r.Y+10)
            nativeEditor.MouseDown click
            nativeEditor.MouseUp click
            check (nativeEditor.Expanded.IsNone && nativeEditor.MarkedTabs.Length=1) "A preview click should only select"
            toggleRow nativeEditor 0
            check (nativeEditor.Expanded=Some 0) "The chevron did not expand the group"
            if SystemInformation.UIEffectsEnabled then check nativeEditor.Morphing "Click expansion lost its transition"
            pumpUntil "Expansion animation did not finish" (fun () -> not nativeEditor.Morphing)
            toggleRow nativeEditor 0
            check nativeEditor.Expanded.IsNone "The chevron did not collapse the group"
            if SystemInformation.UIEffectsEnabled then check nativeEditor.Morphing "Click collapse lost its transition"
            pumpUntil "Collapse animation did not finish" (fun () -> not nativeEditor.Morphing)
            nativeEditor.ScrollTo 0
            nativeEditor.SetPreviews false
            check (nativeEditor.PreviewCount=0) "Turning previews off retained thumbnail registrations"
            nativeEditor.SetPreviews true
            check (nativeEditor.PreviewCount=1) "Turning previews back on lost the live thumbnail"
            for _ in 1..10 do
                nativeEditor.SetPreviews false
                check (nativeEditor.PreviewCount=0) "Repeated toggles retained live thumbnails"
                nativeEditor.SetPreviews true
            use secondSource = new Form(Text="Second preview",Size=Size(640,480))
            secondSource.Show()
            let handles = [sourceHandle;secondSource.Handle]
            let stackRow = GroupDraft.ofGroup (IntPtr 92) handles Set.empty Single
            let cards = handles |> List.map(fun h -> {hwnd=h;name="Stack preview";icon=None;minimized=false})
            let stacked = GroupEditorForm(DesktopDraft.ofDesktop [stackRow] [],[],cards,None,previews=true,
                                          appKey=(fun _ -> "fixture.exe"),stackMode="Dropdown")
            try
                stacked.Show()
                let header = stacked.Layout.rows.Head.blocks.Head.bounds
                let p = Point(header.X+Dpi.scale 30,header.Y+Dpi.scale 12)
                check (stacked.PreviewCount=1) "The folded header lost the representative's live preview"
                stacked.MouseDown p
                stacked.MouseUp p
                check (stacked.Morphing=TabReveal.enabled() && not stacked.MenuOpen && stacked.Layout.rows.Head.blocks.Head.angle=180)
                    "The editor did not expand a dropdown stack inline with an up arrow"
                pumpUntil "Previews did not settle after opening a stack" (fun () -> not stacked.Morphing)
                check (stacked.PreviewCount=2) "An expanded stack duplicated or lost its first window preview"
                stacked.MouseDown p
                stacked.MouseUp p
                check (stacked.Morphing=TabReveal.enabled() && stacked.Layout.rows.Head.blocks.Head.angle=0)
                    "Folding a dropdown stack lost its animation or down arrow"
                pumpUntil "Previews did not settle after closing a stack" (fun () -> not stacked.Morphing)
                check (stacked.PreviewCount=1) "Folding a stack retained hidden previews"
                stacked.SetPreviews false
                check (stacked.PreviewCount=0) "The stack preview survived turning previews off"
            finally stacked.Close()
            previewSource.Close()
            nativeEditor.ScrollTo 0
            check (nativeEditor.PreviewCount=0) "A destroyed source retained its thumbnail"
        finally nativeEditor.Close()
        // The popup with one row expanded, drawn without a screen, in both looks: the tabs along
        // the top with the selected one in the accent, the content under them; keys select, move
        // and take out; Save plans what changed.
        for mode in ["dark";"light"] do
            api.setValue("tabThemeMode",box mode)
            let palette = SettingsColors.current()
            let names = ["Edge – Docs";"Notepad – notes.txt";"Terminal";"Downloads"]
            let shown = List.zip [a;b;c;d] names |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty (Split(pair a b))] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a}],shown,Some 0)
            let l = editor.Layout.rows.[0]
            check (editor.Expanded=Some 0 && (l.tabs |> List.map fst)=[a;b;c;d] && l.tabs |> List.forall(fun (_,r) -> r.Right<=l.picture.Right)) "The strip did not list the tabs in order within the width"
            check (l.cells.Length=2 && l.focused=Some [First]) "A selected pane tab did not show the split with its cell focused"
            // The panes' tabs stand together, a sliver apart; the rest keep the usual gap.
            check ((snd l.tabs.[0]).Right+Dpi.scale 2=(snd l.tabs.[1]).X && (snd l.tabs.[1]).Right+Dpi.scale 8=(snd l.tabs.[2]).X) (sprintf "The panes' tabs did not stand together, apart from the rest: %A" (l.tabs |> List.map snd))
            use image = editor.Render()
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-"+mode+".png"))
            check (image.Width=editor.Size.Width && image.Height=editor.Layout.height) "The picture is not the popup's size"
            // Under a tab's text: the block's own colour.
            let under (r:Rectangle) = image.GetPixel(r.X+r.Width/2,r.Bottom-Dpi.scale 6)
            check (sameColor palette.selection (under (snd l.tabs.[2]))) (sprintf "A tab in no pane is not in the %s look's block colour" mode)
            // The split is one selected piece: every tab of its panes is in the content's colour.
            check (sameColor palette.background (under (snd l.tabs.[0])) && sameColor palette.background (under (snd l.tabs.[1]))) "The panes' tabs are not in the content's colour"
            check (sameColor palette.background (image.GetPixel(Dpi.scale 6,Dpi.scale 8))) (sprintf "The popup is not in the %s look's background, as Settings is" mode)
            let band = image.GetPixel(l.band.X+Dpi.scale 12,l.band.Y+Dpi.scale 5)
            if mode="light" && not SystemInformation.HighContrast then
                let contrast = palette.background.GetBrightness()-band.GetBrightness()
                check (contrast>0.025f && contrast<0.04f) "The group band blends into the light background"
            elif mode="dark" then check (sameColor palette.surface band) "The dark group band lost its surface colour"
            check (sameColor palette.background (image.GetPixel(l.picture.X+l.picture.Width/2,l.picture.Bottom-2))) "The content is not in the background colour"
            // Save and Cancel as the settings' buttons beside them: the accent with the colour that
            // reads on it, where white sat on a light accent, and the plain buttons' fill.
            if not SystemInformation.HighContrast then
                let save,cancel = editor.Layout.save,editor.Layout.cancel
                check (sameColor palette.accent (image.GetPixel(save.X+Dpi.scale 6,save.Y+save.Height/2))) (sprintf "Save is not filled in the %s look's accent" mode)
                let plain,_ = SettingsShapes.neutralColors palette false false
                check (sameColor plain (image.GetPixel(cancel.X+Dpi.scale 6,cancel.Y+cancel.Height/2))) (sprintf "Cancel is not a plain button in the %s look" mode)
                let light (c:Color) = int c.R+int c.G+int c.B
                let text = [for y in save.Top+2..save.Bottom-3 do for x in save.Left+Dpi.scale 8..save.Right-Dpi.scale 8 -> image.GetPixel(x,y)]
                let strongest = if light palette.onAccent<light palette.accent then text |> List.minBy light else text |> List.maxBy light
                check (abs(light strongest-light palette.onAccent)<90) (sprintf "Save's text is %A in the %s look, not %A, the colour that reads on the accent" strongest mode palette.onAccent)
            // The strip's seam button stands over the seam between the panes' tabs, at their bottom
            // edge: its glyph's ink is there, where the band showed through the gap.
            let seam = Point(((snd l.tabs.[0]).Right+(snd l.tabs.[1]).X)/2-Dpi.scale 3,(snd l.tabs.[0]).Bottom-Dpi.scale 6)
            let ink = image.GetPixel(seam.X,seam.Y)
            check (not(sameColor palette.background ink) && not(sameColor palette.surface ink)) (sprintf "No seam button stands between the panes' tabs in the %s look" mode)
            // The active pane's tab bears the accent along its foot; the other pane's does not.
            let foot (r:Rectangle) = image.GetPixel(r.X+r.Width/2,r.Bottom-Dpi.scale 1)
            check (sameColor palette.accent (foot (snd l.tabs.[0]))) (sprintf "The active pane's tab bears no accent along its foot in the %s look" mode)
            check (not(sameColor palette.accent (foot (snd l.tabs.[1])))) (sprintf "The other pane's tab bears the accent along its foot in the %s look" mode)
            // The seam button stays over the tabs: lit under the pointer, the second pane's tab is
            // drawn again, and the button still shows over it.
            let second = snd l.tabs.[1]
            editor.MouseMove(Point(second.X+second.Width/2,second.Y+second.Height/2))
            use lit = editor.RenderHovered()
            let h = max (Dpi.scale 11) ((snd l.tabs.[0]).Height*38/100)
            let mid = ((snd l.tabs.[0]).Right+second.X)/2
            // Covered: an ink pixel of the button turned into the lit tab's flat colour (its edge
            // pixels blend with the tab under them, so a shade off is not a tab over it).
            let hotBody = lit.GetPixel(second.Right-Dpi.scale 3,second.Bottom-Dpi.scale 6)
            let covered =
                [ for x in mid-h*3/4 .. mid+h*3/4 do
                    for y in second.Bottom-h .. second.Bottom-1 do
                        if sameColor ink (image.GetPixel(x,y)) && sameColor hotBody (lit.GetPixel(x,y)) then yield (x,y) ]
            check covered.IsEmpty (sprintf "The tab lit under the pointer covered the seam button in the %s look at %A" mode covered)
            // A selected tab answers the hover too, a shade apart from the content it is joined
            // to, which keeps its colour under the tab.
            // At the tab's far corner, clear of its text and of the seam button at its near one.
            let probe = Point(second.Right-Dpi.scale 3,second.Bottom-Dpi.scale 6)
            check (not(sameColor (image.GetPixel(probe.X,probe.Y)) (lit.GetPixel(probe.X,probe.Y)))) (sprintf "The selected tab under the pointer is not lit in the %s look" mode)
            check (sameColor (image.GetPixel(probe.X,second.Bottom+Dpi.scale 3)) (lit.GetPixel(probe.X,second.Bottom+Dpi.scale 3))) (sprintf "The content under the lit tab changed colour in the %s look" mode)
            editor.MouseMove(Point(l.band.X+Dpi.scale 2,l.band.Bottom-Dpi.scale 2))
            // The split button is a block of its own on the content, in the tabs' colour.
            let button = l.splitButton.Value
            check (sameColor palette.selection (image.GetPixel(button.X+Dpi.scale 4,button.Y+button.Height/2))) "The split button has no block of its own on the content"
            // Clicking a tab selects it; one in no pane fills the content on its own.
            let tabRect hwnd = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=hwnd) |> snd
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            let click hwnd = editor.MouseDown(centre (tabRect hwnd)); editor.MouseUp(centre (tabRect hwnd))
            click c
            let joined = tabRect c
            editor.MouseMove(centre joined)
            use markedHover = editor.RenderHovered()
            let bottom = markedHover.GetPixel((centre joined).X,joined.Bottom)
            check (not(sameColor palette.accent bottom)) "Hover added a bottom border to the active tab"
            check (sameColor palette.accent (markedHover.GetPixel(joined.Left,(centre joined).Y))) "Hover lost the selection outline"
            check (editor.Selected=c && editor.Layout.rows.[0].cells=[[],Occupied c,editor.Layout.rows.[0].picture] && editor.Layout.rows.[0].focused=Some [] && editor.Layout.rows.[0].splitButton.IsSome) "A tab in no pane did not fill the content with the split button on it"
            click b
            check (editor.Selected=b && editor.Layout.rows.[0].cells.Length=2 && editor.Layout.rows.[0].focused=Some [Second]) "A pane tab chosen did not focus its cell"
            // Taking the selected tab out, as its menu does, closes its pane and gives it a row of
            // its own; the plan is just that row.
            editor.TakeOut b
            check (editor.Draft.groups.[0].tabs=[a;c;d] && editor.Draft.groups.[1].tabs=[b] && editor.Draft.loose.IsEmpty && editor.Selected=c && editor.Draft.groups.[0].panes.IsNone) "Taking the tab out did not close its pane or give it a row"
            check (editor.Plan.detached=[] && (editor.Plan.groups |> List.map(fun p -> p.group,p.tabs,p.joining))=[None,[b],[b]]) (sprintf "A tab taken out alone planned more than its own row: %A" editor.Plan)
            // Save hands the plan on and the popup ends; Esc ends it with nothing.
            let planned = ref None
            let endings = ref 0
            editor.Saved.Add(fun edits -> planned.Value <- Some(fst (edits.Resolve Map.empty)))
            editor.Ended.Add(fun () -> endings.Value <- endings.Value+1)
            editor.Save()
            check (editor.IsClosed && endings.Value=1) "Save did not end the editor"
            check (planned.Value |> Option.exists(fun plan -> plan.detached=[] && (plan.groups |> List.map(fun p -> p.group,p.tabs))=[None,[b]])) "Save did not hand on the plan"
            let left = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a}],shown,Some 0)
            let plannedLeft = ref false
            left.Saved.Add(fun _ -> plannedLeft.Value <- true)
            left.Press Keys.Escape
            check (left.Expanded=None && not left.IsClosed) "Esc on an expanded row did not go back to the overview"
            left.Press Keys.Escape
            check (left.IsClosed && not plannedLeft.Value) "Esc saved"
            // A selected window not in the group: the first tab is selected instead.
            check ((GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=IntPtr 99}],shown,Some 0)).Selected=a) "A selection of no tab was kept"
        api.setValue("tabThemeMode",box "dark")
        // Dragging within the row, taking a tab out, the split button and its empty cells, driven
        // as the mouse drives them.
        do
            let names = ["Edge – Docs";"Notepad – notes.txt";"Terminal";"Downloads"]
            let shown = List.zip [a;b;c;d] names |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c;d] Set.empty (Split(pair a b))] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a}],shown,Some 0)
            // This fixture uses layout coordinates; keep its controls visible on small CI desktops.
            editor.Resize(Size(Dpi.scale 900,Dpi.scale 900))
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            let cellRect path = editor.Layout.rows.[0].cells |> List.find(fun (each,_,_) -> each=path) |> fun (_,_,r) -> r
            let tabRect hwnd = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=hwnd) |> snd
            let cellCrossPt (r:Rectangle) = Point(r.Right-Dpi.scale 6-Dpi.scale 8,r.Y+Dpi.scale 6+Dpi.scale 8)
            let panes() = GroupDraft.paneWindows editor.Draft.groups.[0]
            let tabsNow() = editor.Draft.groups.[0].tabs
            // A tab dragged onto a cell's right edge, the seam between the two, splits that cell for
            // it; at the content's own edge it would split the whole.
            let otherPane = centre (cellRect [Second])
            editor.MouseDown otherPane
            editor.MouseUp otherPane
            let press = centre (tabRect c)
            editor.MouseDown(press)
            let target = cellRect [First]
            let edgePt = Point(target.Right-Dpi.scale 8,target.Y+target.Height/2)
            editor.MouseMove(Point(edgePt.X-100,edgePt.Y))
            editor.MouseMove(edgePt)
            check (editor.Drag |> Option.exists(fun d -> d.begun && d.aim=Some(CellEdge(0,[First],SideBySide,Second)) && d.fits)) (sprintf "A tab over a cell's right edge was not aimed at it: %A" editor.Drag)
            // Over the content the tab is out of the strip, which closes up; back over the strip it
            // stands in its place again.
            check (editor.Layout.rows.[0].tabs |> List.map fst=[a;b;d]) (sprintf "The tab in hand still stood in the strip while over the content: %A" (editor.Layout.rows.[0].tabs |> List.map fst))
            editor.MouseMove(press)
            check (editor.Layout.rows.[0].tabs |> List.map fst=[a;b;c;d]) (sprintf "The tab in hand did not stand in its place again back over the strip: %A" (editor.Layout.rows.[0].tabs |> List.map fst))
            editor.MouseMove(edgePt)
            editor.MouseUp(edgePt)
            check (editor.Drag.IsNone && panes()=[a;c;b] && editor.Selected=c) (sprintf "Dropping a tab on a cell's edge did not split that cell: %A" (panes()))
            editor.Press(Keys.Control ||| Keys.Z)
            check (editor.Draft=desk && editor.Selected=a && editor.Layout.rows.Head.focused=Some [Second])
                  "Undo did not restore the split, active tab and focused pane before the drag"
            editor.Press(Keys.Control ||| Keys.Y)
            check (panes()=[a;c;b] && editor.Selected=c) "Redo did not restore the pane drop"
            // The pane tabs stand in the order of their cells: the one just split in stands with them.
            check (tabsNow()=[a;c;b;d]) (sprintf "The tabs did not take the panes' order: %A" (tabsNow()))
            // A pane's window leaves its pane by its tab's menu, staying a tab.
            (match editor.TabMenu b |> List.tryPick(function CmiRegular r when r.text=tr Strings.GroupEditor.leavePane -> Some r | _ -> None) with Some r -> r.click() | None -> failwith "The pane tab's menu did not offer to take it out of the pane")
            check (panes()=[a;c] && tabsNow()=[a;c;b;d]) (sprintf "Taking a pane's window out by its tab's menu went wrong: %A %A" (panes()) (tabsNow()))
            // A pane's tab carried away from the other pane's tab leaves its pane, the split
            // ending; carried back among the panes' tabs before the drop, it is in it again.
            let back = centre (tabRect c)
            editor.MouseDown(back)
            let last = tabRect d
            let awayPt = Point(last.Right-2,last.Y+last.Height/2)
            editor.MouseMove(Point(awayPt.X-40,awayPt.Y))
            editor.MouseMove(awayPt)
            check (tabsNow()=[a;b;d;c] && (panes()).IsEmpty) (sprintf "A pane tab carried away from the other's did not leave the split: %A %A" (tabsNow()) (panes()))
            editor.MouseMove(back)
            check (tabsNow()=[a;c;b;d] && panes()=[a;c]) (sprintf "A pane tab carried back among the panes' tabs was not in its pane again: %A %A" (tabsNow()) (panes()))
            editor.MouseUp(back)
            check (tabsNow()=[a;c;b;d] && panes()=[a;c] && editor.Drag.IsNone) (sprintf "Dropping the pane tab back where it was changed something: %A %A" (tabsNow()) (panes()))
            // A pane's tab dragged to the strip's start goes first, its pane staying.
            editor.MouseDown(centre (tabRect c))
            let first = tabRect a
            let slotPt = Point(first.X+2,first.Y+first.Height/2)
            editor.MouseMove(slotPt)
            editor.MouseUp(slotPt)
            check (tabsNow()=[c;a;b;d] && panes()=[c;a]) (sprintf "Dropping a pane's tab at the strip's start did not place the tab, its pane staying: %A %A" (tabsNow()) (panes()))
            // The tabs the drop moved slide from where they were; the picture leaves them out meanwhile.
            let slidFrom = editor.Sliding
            check (editor.SlideDuration=GroupEditorMetrics.slideMs) "A normal drop used the slow bin transition"
            check (slidFrom.ContainsKey a && slidFrom.ContainsKey b && slidFrom |> Map.forall(fun hwnd from -> from<>tabRect hwnd)) (sprintf "The tabs the drop moved are not on their way from where they were: %A" slidFrom)
            // Once the slide ends the picture is drawn again with the tabs in place, so the
            // active pane's tab bears its accent without waiting for the next change.
            pumpUntil "The tabs' slide did not end" (fun () -> editor.Sliding.IsEmpty)
            let row = editor.Layout.rows.[0]
            let active = row.focused |> Option.bind(fun path -> row.cells |> List.tryPick(fun (each,pane,_) -> match pane with Occupied h when each=path -> Some h | _ -> None))
            check active.IsSome "No cell of the split is the active one"
            use settled = editor.Render()
            let activeTab = row.tabs |> List.find(fun (each,_) -> each=active.Value) |> snd
            check (sameColor (SettingsColors.current().accent) (settled.GetPixel(activeTab.X+activeTab.Width/2,activeTab.Bottom-Dpi.scale 1))) "The active pane's tab bore no accent once its slide had ended"
            // Taking a tab out, as its menu does, leaves it loose.
            editor.TakeOut d
            check (tabsNow()=[c;a;b] && (List.last editor.Draft.groups).tabs=[d]) (sprintf "Taking the tab out did not give it a row of its own: %A" (tabsNow()))
            // The split button on the focused cell opens the shapes; one cuts the cell, its slots empty.
            // (The window put in a pane was selected by its drop; another tab first, so the click
            // on it selects rather than folds.)
            editor.MouseDown(centre (tabRect b))
            editor.MouseUp(centre (tabRect b))
            editor.MouseDown(centre (tabRect a))
            editor.MouseUp(centre (tabRect a))
            check (editor.Selected=a && editor.Layout.rows.[0].focused=Some [Second] && editor.Layout.rows.[0].splitButton.IsSome) "Clicking a pane tab did not focus its cell"
            // A short viewport needs scrolling and client coordinates, just like a real click.
            let fullSize = editor.Size
            editor.Resize(Size(fullSize.Width,Dpi.scale 480))
            let shortLayout = editor.Layout
            let button = shortLayout.rows.[0].splitButton.Value
            let body = editor.Size.Height-(shortLayout.height-shortLayout.body)
            let offset = button.Bottom-body+Dpi.scale 8
            check (offset>0) "The short viewport did not put the split button below the visible rows"
            editor.ScrollTo offset
            let at = centre button
            editor.MouseDown(Point(at.X,at.Y-offset))
            check (editor.FlyoutOpen && editor.Layout.rows.[0].shapes.Length=GroupDraft.shapes.Length) "The visible split button did not open the shapes after scrolling"
            editor.Resize fullSize
            editor.ScrollTo 0
            editor.MouseDown(centre (editor.Layout.rows.[0].shapes |> List.find(fun (shape,_) -> shape=StackedPair) |> snd))
            check (not editor.FlyoutOpen && GroupDraft.emptyCells editor.Draft.groups.[0]=[[Second;Second]] && panes()=[c;a]) (sprintf "A shape did not cut the cell with an empty slot: %A" editor.Draft.groups.[0].panes)
            check (editor.Plan.groups.Head.layout=Some(Split {pair c a with focused=[Second]})) "The empty slot did not close in the plan"
            // The empty cell's cross removes it; cut again, a tab dropped on it fills it.
            let withSlot = editor.Draft
            let empty = cellRect [Second;Second]
            editor.MouseMove(centre empty)
            editor.MouseDown(cellCrossPt empty)
            editor.MouseUp(cellCrossPt empty)
            check (GroupDraft.emptyCells editor.Draft.groups.[0]=[] && panes()=[c;a]) "The empty cell's cross did not remove it"
            editor.Press(Keys.Control ||| Keys.Z)
            check (editor.Draft=withSlot && editor.Expanded=Some 0) "Undo did not restore the empty cell and expanded group"
            editor.Press(Keys.Control ||| Keys.Z)
            check (DesktopDraft.emptyCells editor.Draft=0) "Undo did not reverse the split"
            editor.Press(Keys.Control ||| Keys.Y)
            editor.Press(Keys.Control ||| Keys.Y)
            check (DesktopDraft.emptyCells editor.Draft=0) "Redo did not restore the split edits"
            editor.MouseDown(centre editor.Layout.rows.[0].splitButton.Value)
            editor.MouseDown(centre (editor.Layout.rows.[0].shapes |> List.find(fun (shape,_) -> shape=SideBySidePair) |> snd))
            // An empty cell is there to be filled: at its edge as at its middle, the tab is aimed
            // at the cell itself, not at a split of it.
            editor.MouseDown(centre (tabRect b))
            let empty = cellRect [Second;Second]
            editor.MouseMove(Point(empty.Right-Dpi.scale 8,empty.Y+empty.Height/2))
            check (editor.Drag |> Option.exists(fun d -> d.aim=Some(CellMiddle(0,[Second;Second])))) (sprintf "A tab over the empty cell's edge was not aimed at the cell itself: %A" editor.Drag)
            editor.MouseMove(centre empty)
            check (editor.Drag |> Option.exists(fun d -> d.aim=Some(CellMiddle(0,[Second;Second])) && d.fits)) (sprintf "A tab over the empty cell was not aimed at it: %A" editor.Drag)
            editor.MouseUp(centre empty)
            check (panes()=[c;a;b] && GroupDraft.emptyCells editor.Draft.groups.[0]=[]) (sprintf "A tab dropped on the empty cell did not fill it: %A" (panes()))
            // A pane's tab dropped on another pane's middle swaps the two, their tabs with them:
            // already in a pane, the window takes no second place, and the split keeps its cells.
            editor.MouseDown(centre (tabRect b))
            editor.MouseMove(centre (cellRect [First]))
            check (editor.Drag |> Option.exists(fun d -> d.begun && d.aim=Some(CellMiddle(0,[First])))) (sprintf "A pane's tab over another pane's middle was not aimed at it: %A" editor.Drag)
            editor.MouseUp(centre (cellRect [First]))
            check (panes()=[b;a;c] && tabsNow()=[b;a;c] && editor.Layout.rows.[0].cells.Length=3) (sprintf "Dropping a pane's tab on another pane did not swap the two: %A %A" (panes()) (tabsNow()))
            // Esc closes the shapes, not the editor.
            editor.MouseDown(centre editor.Layout.rows.[0].splitButton.Value)
            editor.Press Keys.Escape
            check (not editor.FlyoutOpen && not editor.IsClosed) "Esc with the shapes open closed the editor"
            editor.Close()
            // A drop that would leave a pane under the minimum is refused.
            let narrow = GroupEditorForm(DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty (Split(pair a b))] [],[{group=Some(IntPtr 1); frame=Rect(Pt(),Sz(300,900)); active=a}],shown,Some 0)
            let cell = narrow.Layout.rows.[0].cells |> List.find(fun (each,_,_) -> each=[Second]) |> fun (_,_,r) -> r
            let tab = narrow.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=c) |> snd
            narrow.MouseDown(centre tab)
            let at = Point(cell.Right-Dpi.scale 8,cell.Y+cell.Height/2)
            narrow.MouseMove(Point(at.X-100,at.Y))
            narrow.MouseMove(at)
            check (narrow.Drag |> Option.exists(fun d -> d.aim.IsSome && not d.fits)) (sprintf "A drop too narrow for its panes was not refused: %A" narrow.Drag)
            narrow.MouseUp(at)
            check (GroupDraft.paneWindows narrow.Draft.groups.[0]=[a;b]) "A refused drop changed the panes"
            narrow.Close()
        // The overview: every group a row of its tabs, the loose row, a new
        // group's band; rows expand, and tabs drag between rows and from the keys.
        do
            let names = ["Edge – Docs";"Notepad – notes.txt";"Terminal";"Downloads";"report.pdf";"Spotify"]
            let shown = List.zip [a;b;c;d;e;f] names |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty (Split(pair a b)); GroupDraft.ofGroup (IntPtr 2) [d] Set.empty GroupLayout.Single] [e;f]
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=d}],shown,None)
            do
                let create() = GroupEditorForm(desk,[],shown,None)
                let draft = create()
                let mutable submitted = None
                draft.Saved.Add(fun edits -> submitted <- Some edits)
                let click h caption =
                    draft.TabMenu h |> List.pick(function CmiRegular r when r.text=tr caption -> Some r.click | _ -> None) |> fun action -> action()
                draft.Show()
                let originalTabs = draft.Layout.rows.Head.tabs
                let first = snd originalTabs.Head
                draft.DoubleClick(Point(first.X+4,first.Y+4))
                let rect = snd draft.Layout.rows.Head.tabs.Head
                check (rect.Width=max first.Width (Dpi.scale 140) && rect.Right<=(snd draft.Layout.rows.Head.tabs.[1]).Left)
                    "Renaming did not reserve 140 logical pixels or overlapped the next tab"
                check (draft.NameBox.Text=names.Head) "Double click did not edit the tab title"
                let box = draft.NameBox
                check (box.BorderStyle=BorderStyle.None && rect.Contains box.Bounds &&
                       box.Left>=rect.Left+Dpi.scale (GroupEditorMetrics.iconSize+8) &&
                       abs (box.Top*2+box.Height-rect.Top*2-Dpi.scale GroupEditorMetrics.tabHeight)<=1)
                    "The inline title field covered the icon, left the tab or was not centred"
                use picture = draft.RenderHovered()
                check (sameColor box.BackColor (picture.GetPixel(box.Left,box.Top))) "The editor background broke the tab fill"
                let host = Control.FromHandle(draft.Handle)
                use capture = new Bitmap(host.Width,host.Height)
                host.DrawToBitmap(capture,Rectangle(Point.Empty,capture.Size))
                capture.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-rename.png"))
                draft.NameBox.Text <- "Discard"
                draft.FinishName false
                check (draft.Layout.rows.Head.tabs=originalTabs) "Cancelling rename retained the edit width"
                click a Strings.TabMenu.renameTab
                check (draft.NameBox.Text=names.Head) "Esc retained the edited name"
                draft.NameBox.Text <- "Docs"
                draft.FinishName true
                check ((snd draft.Layout.rows.Head.tabs.Head).Width<Dpi.scale 140) "The saved short title kept its editing width"
                draft.Press(Keys.Control ||| Keys.Z)
                click a Strings.TabMenu.renameTab
                check (draft.NameBox.Text=names.Head) "Undo kept the new title"
                draft.FinishName false
                draft.Press(Keys.Control ||| Keys.Y)
                click b Strings.TabMenu.newTab
                let id = draft.Draft.groups.Head.tabs.[2]
                let mutable exported = []
                draft.SaveTemplate.Add(fun tabs -> exported <- tabs)
                draft.RowMenu 0 |> List.pick(function CmiRegular r when r.text=tr Strings.GroupTemplates.saveAsTemplate -> Some r.click | _ -> None) |> fun action -> action()
                check (exported=[a,false;b,false;b,true;c,false] && submitted.IsNone) "Template export lost draft order or submitted edits"
                click id Strings.GroupEditor.closeOnSave
                draft.Press(Keys.Control ||| Keys.Z)
                draft.Save()
                let edits = submitted.Value
                let plan,changes = edits.Resolve (Map.ofList [id,IntPtr 9000])
                check (edits.Launches=[id,b] && changes=[a,Some "Docs"] && plan.groups.Head.tabs=[a;b;IntPtr 9000;c]) "Save lost a title or misplaced the new window"
                check (DesktopPlan.isEmpty (fst (edits.Resolve Map.empty))) "Failed launch changed the layout"
                let arriving = IntPtr 9000
                let prior,step = edits.Arrival(Map.ofList [id,arriving],arriving).Value
                check (prior.tabs=[a;b;c] && step.joining=[arriving]) "A late tab tried to move existing windows again"
                check (GroupEditorApply.insertArrival arriving step.tabs [c;b;a;arriving]=[c;b;arriving;a])
                    "A late tab reset the live order"
                check (GroupEditorApply.insertArrival arriving step.tabs [c;arriving]=[arriving;c])
                    "A late tab ignored the remaining neighbour"
                let binned = {edits with draft=DesktopDraft.moveToClosing id edits.draft}
                check (binned.Launches.IsEmpty && DesktopPlan.isEmpty (fst (binned.Resolve Map.empty))) "Binned placeholder created native work"
                let cancel = create()
                cancel.Saved.Add(fun _ -> failwith "Cancel submitted a draft")
                cancel.TabMenu a |> List.pick(function CmiRegular r when r.text=tr Strings.TabMenu.newTab -> Some r.click | _ -> None) |> fun action -> action()
                cancel.Close()
            let l = editor.Layout
            check (editor.Expanded=None && l.rows.Length=2 && l.rows |> List.forall(fun row -> not row.expanded) && (l.looseTabs |> List.map fst)=[e;f]) "The overview did not list the rows and the loose windows"
            check (l.rows |> List.forall(fun row -> row.cells.IsEmpty && row.tabs |> List.forall(fun (_,t) -> t.Right<=row.band.Right))) "A folded row did not keep to its tabs"
            check (l.rows.[0].band.Bottom<=l.rows.[1].band.Y && l.rows.[1].band.Bottom<=l.loose.Y && l.loose.Bottom<=l.newGroup.Y && l.newGroup.Bottom<=l.closing.Y && l.closing.Bottom<=l.save.Y) "The rows are not stacked in order"
            use image = editor.Render()
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-overview.png"))
            check (image.Height=l.height) "The overview picture is not its own height"
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            let tabIn (row:GroupEditorRowLayout) hwnd = row.tabs |> List.find(fun (each,_) -> each=hwnd) |> snd
            checkInlineStacks()
            checkDesktopTransfers()
            checkDesktopSwitch()
            checkBackgroundSlide()
            checkDesktopIcons()
            checkDesktopRename()
            checkDesktopPages()
            checkEditedDesktopRows()
            checkDesktopManagement()
            do
                let row = GroupDraft.ofGroup (IntPtr 1) [a;b;c;d;e] Set.empty Single
                let original = DesktopDraft.ofDesktop [row] [f]
                let create mode = GroupEditorForm(original,[],shown,None,previews=false,stackMode=mode,appKey=(fun h -> if h=b || h=d then "viewer.exe" else ""))
                let draft = create "Off"
                let mutable saved = None
                draft.Saved.Add(fun edits -> saved <- Some edits)
                let mark hwnd =
                    let p = centre (tabIn draft.Layout.rows.Head hwnd)
                    draft.MouseDown(p,Keys.Control)
                    draft.MouseUp p
                let action caption items = items |> List.pick(function CmiRegular r when r.text=tr caption -> Some r.click | _ -> None)
                let images = ResizeArray<Img>()
                let submenu caption items = items |> List.pick(function CmiDeferred(label,load) when label=tr caption -> Some(load images) | _ -> None)
                let stack (form:GroupEditorForm) hwnd = form.TabMenu hwnd |> submenu Strings.TabMenu.stack
                let byApp form hwnd = stack form hwnd |> List.pick(function
                    | CmiRegular r when r.text=tr Strings.TabMenu.stackByApp -> Some r
                    | _ -> None)
                let ticked form hwnd = (byApp form hwnd).flags.list |> List.contains MenuFlags.MF_CHECKED
                let state() = draft.Draft.groups.Head.stackState
                let width() = (tabIn draft.Layout.rows.Head a).Width
                let plainWidth = width()
                mark a
                mark c
                action Strings.TabMenu.stackSelected (stack draft a) ()
                let choice = (state()).choices.[Tab a]
                let opened = draft.Layout.rows.Head.blocks.Head
                check ((state()).choices.[Tab c]=choice && draft.MarkedTabs.IsEmpty && saved.IsNone &&
                       opened.opened && opened.members=[a;c] && List.map fst opened.items=[a;c])
                    "Stack selected did not reveal both members or took effect outside the editor"
                draft.Press(Keys.Control ||| Keys.Z)
                check (draft.Draft=original && width()=plainWidth && draft.Layout.rows.Head.blocks.IsEmpty) "Undo did not clear the staged stack"
                draft.Press(Keys.Control ||| Keys.Y)
                action Strings.Settings.stackDropdown (stack draft a) ()
                let manual = draft.Draft
                check (not (ticked draft a)) "The editor treated a manual stack as the group setting"
                (byApp draft e).click()
                check (ticked draft a && (state()).byApp=Some true && (state()).choices=manual.groups.Head.stackState.choices &&
                       (draft.Layout.rows.Head.blocks |> List.map(fun x -> x.members))=[[a;c];[b;d];[e]] && saved.IsNone)
                      "The editor missed a different app, replaced a manual stack or applied the switch before Save"
                (byApp draft b).click()
                check (draft.Draft=manual && not (ticked draft c)) "Switching off failed to restore the manual stacks"
                draft.Press(Keys.Control ||| Keys.Z)
                check (ticked draft e && (state()).byApp=Some true) "Undo did not restore the group's stacking override"
                let targets = stack draft a |> submenu Strings.TabMenu.addToStack
                check (match targets with [CmiRegular r] -> r.text.Contains(" · ") && not (r.text.Contains("(2)") || r.text.StartsWith("2 · ")) | _ -> false)
                    "The stack destination should show titles without a number or count"
                let add = stack draft e |> submenu Strings.TabMenu.addToStack |> List.pick(function CmiRegular r -> Some r.click | _ -> None)
                add()
                check ((state()).choices.[Tab e]=choice) "Add to stack changed the wrong stack"
                action Strings.TabMenu.removeFromStack (stack draft e) ()
                check ((state()).choices.TryFind(Tab e)=Some SeparateTab && (state()).choices.[Tab c]=choice) "Remove dissolved the other members or forgot a manual exclusion"
                action Strings.TabMenu.newTab (draft.TabMenu a) ()
                let pending = draft.Draft.groups.Head.tabs.[1]
                check ((state()).choices.[Tab pending]=choice && draft.Draft.groups.Head.tabs=[a;pending;b;c;d;e]) "A draft new tab missed its source stack"
                pumpUntil "The stack badges did not settle" (fun () -> draft.Sliding.IsEmpty)
                use picture = draft.Render()
                picture.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-stacks.png"))
                draft.Save()
                let edits = saved.Value
                let arriving = IntPtr 9123
                let opened = Map.ofList [pending,arriving]
                let step = (fst (edits.Resolve opened)).groups.Head
                let _,applied = step.stackChange.Value
                check (applied.choices.[Tab arriving]=choice && not (applied.choices.ContainsKey(Tab pending)) &&
                       applied.styles |> Map.exists(fun _ style -> style=StackDropdown)) "Save lost the stack style or retained a temporary id"
                let _,late = edits.Arrival(opened,arriving).Value
                check ((snd late.stackChange.Value).choices.[Tab arriving]=choice) "Late arrival lost its draft stack"
                let failed = (fst (edits.Resolve Map.empty)).groups.Head
                check (not failed.reorder && (snd failed.stackChange.Value).byApp=Some true &&
                       (snd failed.stackChange.Value).choices=(state()).choices.Remove(Tab pending)) "Failed launch lost a stack-only edit"
                let auto = create "Accordion"
                auto.Saved.Add(fun _ -> failwith "Cancel applied stack edits")
                check (ticked auto a) "The editor ignored the global stack setting"
                (byApp auto a).click()
                check (auto.Draft.groups.Head.stackState.byApp=Some false && auto.Layout.rows.Head.blocks.IsEmpty &&
                       not (ticked auto b) && not auto.Plan.groups.Head.reorder) "The editor did not opt out of automatic stacks"
                (byApp auto b).click()
                check (auto.Draft=original && DesktopPlan.isEmpty auto.Plan) "Returning to the global stack choice produced a draft change"
                action Strings.TabMenu.unstack (stack auto b) ()
                check (auto.Draft.groups.Head.stackState.choices=Map.ofList [Tab b,DissolvedTab;Tab d,DissolvedTab])
                    "Unstack in the editor did not exclude automatic members"
                auto.Close()
                for image in images do image.bitmap.Dispose()
            do
                let source = DesktopDraft.ofDesktop [g1;g2;GroupDraft.ofGroup (IntPtr 3) [e;f] Set.empty Single] []
                let nearby = GroupEditorForm(source,[],shown,None,previews=false)
                nearby.Resize(Size(Dpi.scale 900,Dpi.scale 800))
                let click pt keys =
                    nearby.MouseDown(pt,keys)
                    nearby.MouseUp pt
                let mark i hwnd keys = click (centre (tabIn nearby.Layout.rows.[i] hwnd)) keys
                let create h =
                    nearby.TabMenu h |> List.pick(function CmiRegular item when item.text=tr Strings.GroupEditor.newGroup -> Some item.click | _ -> None)
                    |> fun run -> run()
                let order() = nearby.Draft.groups |> List.map(fun row -> row.tabs)
                let moveTo h destination =
                    let items = nearby.TabMenu h |> List.pick(function CmiPopUp p when p.text=tr Strings.GroupEditor.moveTo -> Some p.items.list | _ -> None)
                    let name = (shown |> List.find(fun w -> w.hwnd=destination)).name
                    items |> List.pick(function CmiRegular item when item.text.StartsWith name -> Some item.click | _ -> None)
                    |> fun run -> run()
                mark 1 d Keys.None
                mark 0 b Keys.Control
                moveTo d e
                check (order()=[[a;c];[e;f;b;d]] && nearby.MarkedTabs.IsEmpty && nearby.Draft.groups.[1].group=Some(IntPtr 3))
                      "Move to lost the selection order or changed the destination as a source emptied"
                nearby.Press(Keys.Control ||| Keys.Z)
                check (nearby.Draft=source) "Undo did not restore the whole Move to selection"
                nearby.Press(Keys.Control ||| Keys.Y)
                check (order()=[[a;c];[e;f;b;d]]) "Redo lost part of the Move to selection"
                nearby.Press(Keys.Control ||| Keys.Z)
                mark 0 a Keys.None
                mark 0 b Keys.Shift
                mark 2 e Keys.Control
                moveTo e e
                check (order()=[[c];[d];[e;f;a;b]]) "Move to reordered tabs already in the destination"
                nearby.Press(Keys.Control ||| Keys.Z)
                mark 0 a Keys.None
                mark 0 b Keys.Shift
                moveTo d e
                check (order()=[[a;b;c];[e;f;d]]) "Move to on an unmarked tab moved other selected tabs"
                nearby.Press(Keys.Control ||| Keys.Z)
                mark 1 d Keys.None
                mark 0 b Keys.Control
                create d
                check (order()=[[a;c];[b;d];[e;f]] && nearby.Draft.groups.[1].group.IsNone && nearby.MarkedTabs.IsEmpty)
                      "New group on a selected singleton did not gather the selection at the last source"
                nearby.Press(Keys.Control ||| Keys.Z)
                check (nearby.Draft=source) "Undo did not restore all the source rows and split"
                nearby.Press(Keys.Control ||| Keys.Y)
                check (order()=[[a;c];[b;d];[e;f]]) "Redo misplaced the new group"
                nearby.Press(Keys.Control ||| Keys.Z)
                mark 0 c Keys.None
                click (centre nearby.Layout.newGroup) Keys.None
                check (order()=[[a;b];[c];[d];[e;f]]) "Clicking New group appended the selection after unrelated rows"
                nearby.Press(Keys.Control ||| Keys.Z)
                mark 0 a Keys.None
                mark 0 b Keys.Shift
                create a
                check (order()=[[c];[a;b];[d];[e;f]]) "New group did not preserve Shift selection order"
                nearby.Press(Keys.Control ||| Keys.Z)
                nearby.Resize(Size(Dpi.scale 900,Dpi.scale 300))
                create e
                let compact = nearby.Layout
                let body = nearby.Size.Height-(compact.height-compact.body)
                let destination = tabIn compact.rows.[3] e
                check (destination.Bottom>body) "The new row was already visible in the short fixture"
                let visible = Point((centre destination).X,body-Dpi.scale 37)
                click visible Keys.None
                check (nearby.MarkedTabs=[e]) "New group did not scroll just enough to expose the new tab"
                nearby.Close()
            let multi = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=d}],shown,None)
            let point h = centre (tabIn multi.Layout.rows.[0] h)
            multi.MouseDown(point a,Keys.Control)
            multi.MouseUp(point a)
            multi.MouseDown(point c,Keys.Shift)
            multi.MouseUp(point c)
            check (multi.MarkedTabs=[a;b;c]) "Shift-click did not paint a contiguous mark set"
            multi.MouseDown(point b)
            let drop = centre multi.Layout.newGroup
            multi.MouseMove(drop)
            multi.MouseUp(drop)
            check ((multi.Draft.groups |> List.map(fun g -> g.tabs))=[[d];[a;b;c]]) "Dragging a range by its middle did not create one group in strip order"
            multi.Show()
            let opened = multi.Handle
            let window = OS().windowFromHwnd opened
            window.minimize()
            multi.ActivateEditor()
            check (multi.Handle=opened && window.isVisible && not window.isMinimized && multi.Draft.groups.Head.tabs=[d])
                  "Returning to a minimized editor lost its window or its draft"
            window.hide()
            check (not window.isVisible) "The native hide fixture stayed visible"
            multi.ActivateEditor()
            check (multi.Handle=opened && window.isVisible && multi.Draft.groups.Head.tabs=[d])
                  "Returning to a natively hidden editor did not show its existing draft"
            Control.FromHandle(opened).Hide()
            multi.ActivateEditor()
            check (window.isVisible && multi.Draft.groups.Head.tabs=[d])
                  "Returning to a managed-hidden editor did not show its existing draft"
            check (multi.MarkedTabs.IsEmpty && multi.Drag.IsNone) "A completed batch leaked into the next drag"
            let loaded = new Bitmap(12,12)
            multi.SetLoadedIcons [a,loaded]
            check ((multi.Draft.groups |> List.map(fun g -> g.tabs))=[[d];[a;b;c]]) "Loading icons discarded an edit made after opening"
            for row,h in [0,d;1,b] do
                let pt = centre (tabIn multi.Layout.rows.[row] h)
                multi.MouseDown(pt,Keys.Control)
                multi.MouseUp(pt)
            let menuAction h caption =
                multi.TabMenu h |> List.pick(function CmiRegular item when item.text=tr caption -> Some item.click | _ -> None)
            menuAction a Strings.GroupEditor.closeOnSave |> ignore
            menuAction b Strings.GroupEditor.closeSelectedOnSave ()
            check (multi.Draft.closing=[d;b] && multi.Draft.groups.Head.tabs=[a;c] && multi.MarkedTabs.IsEmpty)
                  "Close selected on save did not stage exactly the marked windows across rows"
            multi.Close()
            let late = new Bitmap(12,12)
            multi.SetLoadedIcons [b,late]
            for image in [loaded;late] do
                let disposed = try ignore image.Width; false with :? ArgumentException -> true
                check disposed "The editor retained an icon after closing"
            let tabsOf i = editor.Draft.groups.[i].tabs
            let clickTab (row:GroupEditorRowLayout) hwnd = editor.MouseDown(centre (tabIn row hwnd)); editor.MouseUp(centre (tabIn row hwnd))
            // A tab dragged to another row's tabs joins it there as the pointer arrives, the drop changing nothing more.
            editor.MouseDown(centre (tabIn l.rows.[0] c))
            let slot = let r = tabIn l.rows.[1] d in Point(r.Right+Dpi.scale 20,r.Y+r.Height/2)
            editor.MouseMove(slot)
            check (tabsOf 0=[a;b] && tabsOf 1=[d;c] && editor.Drag |> Option.exists(fun d -> d.begun && d.aim=None)) (sprintf "A tab over another row's tabs did not join it there: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            // The row it left keeps a faded copy of it where it was, so its tabs do not close up.
            let after = editor.Layout
            check (after.ghost=Some(GhostInRow(0,2)) && (after.rows.[0].tabs |> List.map fst)=[a;b;c] && tabIn after.rows.[0] c=tabIn l.rows.[0] c && (after.rows.[1].tabs |> List.map fst)=[d;c]) (sprintf "The row the tab left did not keep its place: %A %A" after.ghost (after.rows |> List.map(fun row -> row.tabs |> List.map fst)))
            // The copy is drawn there, faded: neither the tab's own colour nor the band's.
            do
                use picture = editor.Render()
                let ghost = tabIn after.rows.[0] c
                let px = picture.GetPixel(ghost.X+ghost.Width/2,ghost.Bottom-3)
                let colors = SettingsColors.current()
                check (px.ToArgb()<>colors.selection.ToArgb() && px.ToArgb()<>colors.surface.ToArgb()) (sprintf "The faded copy was not drawn where the tab came from: %A" px)
            // Above the tabs' line, still past the first tab's middle: the same slot, not the first.
            editor.MouseMove(Point(slot.X,(tabIn editor.Layout.rows.[1] d).Y-Dpi.scale 4))
            check (tabsOf 1=[d;c]) (sprintf "A tab carried above the tabs' line was put at its start: %A" (tabsOf 1))
            editor.MouseUp(slot)
            check (tabsOf 0=[a;b] && tabsOf 1=[d;c]) (sprintf "A tab dropped on another row did not stay there: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            check (editor.Layout.ghost=None && (editor.Layout.rows.[0].tabs |> List.map fst)=[a;b]) "The faded copy outlived the drop"
            // A tab carried off the rows goes back to where it was taken from; dropped there, nothing changes.
            let l = editor.Layout
            editor.MouseDown(centre (tabIn l.rows.[1] c))
            let slot = let r = tabIn l.rows.[0] b in Point(r.Right+Dpi.scale 20,r.Y+r.Height/2)
            editor.MouseMove(slot)
            check (tabsOf 0=[a;b;c] && tabsOf 1=[d]) (sprintf "A tab carried back over its old row did not join it: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            let off = Point(slot.X,-Dpi.scale 10)
            editor.MouseMove(off)
            check (tabsOf 0=[a;b] && tabsOf 1=[d;c] && editor.Drag |> Option.exists(fun d -> d.begun && d.aim=None)) (sprintf "A tab carried off the rows did not go back: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            editor.MouseUp(off)
            check (tabsOf 0=[a;b] && tabsOf 1=[d;c] && editor.Drag.IsNone) (sprintf "A tab dropped off the rows changed something: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            // A tab dragged to + New group starts a row of its own, its pane closing.
            let l = editor.Layout
            editor.MouseDown(centre (tabIn l.rows.[0] b))
            editor.MouseMove(centre l.newGroup)
            check (editor.Drag |> Option.exists(fun d -> d.aim=Some NewGroupRow)) "A tab over + New group was not aimed at it"
            editor.MouseUp(centre l.newGroup)
            check (tabsOf 0=[a] && (List.last editor.Draft.groups).tabs=[b] && editor.Draft.loose=[e;f] && editor.Draft.groups.[0].panes.IsNone)
                  (sprintf "A tab dropped on + New group did not start a row of its own, or kept its pane: %A" editor.Draft)
            // Into the bin and out again: over it the tab is in it, closing on Save; taken back
            // to + New group it is a row of its own again.
            do
                let l = editor.Layout
                let binColor() =
                    let bin = editor.Layout.closing
                    use image = new Bitmap(editor.Size.Width,editor.Layout.height)
                    editor.Paint(image)
                    image.GetPixel(bin.Right-Dpi.scale 12,bin.Top+bin.Height/2)
                let beforeDrop = editor.Draft
                let idle = binColor()
                editor.MouseDown(centre (tabIn (List.last l.rows) b))
                editor.MouseMove(centre l.closing)
                let lit = binColor()
                check (lit<>idle) "The bin background did not light up on entry"
                editor.MouseMove(Point((centre l.closing).X+1,(centre l.closing).Y))
                check (binColor()=lit) "The live move lost the bin highlight"
                editor.MouseUp(centre l.closing)
                check (editor.Sliding.ContainsKey b && editor.SlideDuration>GroupEditorMetrics.slideMs)
                      "A drop into the bin did not ease from the carried title"
                check (binColor()=idle) "The bin remained lit after release"
                let dropped = editor.Draft
                editor.Press(Keys.Control ||| Keys.Z)
                check (editor.Draft=beforeDrop) "Undo stopped at an intermediate drag position"
                editor.Press(Keys.Control ||| Keys.Y)
                check (editor.Draft=dropped) "Redo did not stage the drop again"
                check (editor.Draft.closing=[b] && editor.Draft.loose=[e;f] && not (editor.Draft.groups |> List.exists(fun g -> List.contains b g.tabs))) (sprintf "A tab dropped on the bin did not go in it: %A" editor.Draft)
                let l = editor.Layout
                check (l.closingTabs |> List.exists(fun (hwnd,_) -> hwnd=b)) "The bin does not show the tab put in it"
                editor.MouseDown(centre (l.closingTabs |> List.find(fun (hwnd,_) -> hwnd=b) |> snd))
                editor.MouseMove(centre l.newGroup)
                editor.MouseUp(centre l.newGroup)
                check (editor.Draft.closing.IsEmpty && (List.last editor.Draft.groups).tabs=[b]) (sprintf "A tab taken out of the bin stayed in it: %A" editor.Draft)
            // Windows in no group are listed to drag from, after the rows; the list is not a drop.
            do
                let l = editor.Layout
                check (l.loose.Height>0 && (l.looseTabs |> List.map fst)=[e;f] && l.loose.Bottom<=l.newGroup.Y) "The windows in no group are not listed before + New group"
                let row = editor.Draft.groups |> List.findIndex(fun g -> g.tabs.Length>1)
                let x = List.last (editor.Draft.groups.[row]).tabs
                let before = editor.Draft
                let press = centre (tabIn l.rows.[row] x)
                editor.MouseDown(press)
                editor.MouseMove(Point(press.X+Dpi.scale 8,press.Y))
                editor.MouseMove(centre l.loose)
                check (editor.Drag |> Option.exists(fun d -> d.begun && d.aim=None) && editor.Draft=before) "The windows in no group took a drop"
                editor.MouseUp(centre l.loose)
                check (editor.Draft=before) "Dropping on the windows in no group changed something"
            // The tab menu does what a drag does: Move to another row or New group, the bin; a
            // window in New group goes to a row or the bin; one in the bin is kept open or put in
            // a row. A row's menu starts with expanding it.
            do
                let texts (items:ContextMenuItem list) = items |> List.choose(function CmiRegular r -> Some r.text | CmiPopUp p -> Some p.text | _ -> None)
                let item hwnd text = editor.TabMenu hwnd |> List.tryPick(function CmiRegular r when r.text=text -> Some r | _ -> None)
                let click hwnd text = match item hwnd text with Some r -> r.click() | None -> failwithf "The menu of %A offers no %s" hwnd text
                let moveTo hwnd = editor.TabMenu hwnd |> List.tryPick(function CmiPopUp p when p.text=tr Strings.GroupEditor.moveTo -> Some p.items.list | _ -> None) |> Option.defaultValue []
                let row = editor.Draft.groups |> List.findIndex(fun g -> g.tabs.Length>1)
                let x = (editor.Draft.groups.[row]).tabs.Head
                check (texts (editor.TabMenu x)=[tr Strings.GroupEditor.goToWindow;tr Strings.TabMenu.newTab;tr Strings.TabMenu.renameTab;tr Strings.GroupEditor.moveTo;tr Strings.GroupEditor.newGroup;tr Strings.GroupEditor.closeOnSave] && not (texts (moveTo x) |> List.contains (tr Strings.GroupEditor.newGroup)))
                      (sprintf "A row tab's menu is not Go to window, Move to, New group, Close on save: %A / %A" (texts (editor.TabMenu x)) (texts (moveTo x)))
                // A window in no group has the same, and comes back among them from the bin.
                check (texts (editor.TabMenu e)=[tr Strings.GroupEditor.goToWindow;tr Strings.TabMenu.newTab;tr Strings.TabMenu.renameTab;tr Strings.GroupEditor.moveTo;tr Strings.GroupEditor.newGroup;tr Strings.GroupEditor.closeOnSave])
                      (sprintf "The menu of a window in no group is not Move to (ending in New group), Close on save: %A" (texts (editor.TabMenu e)))
                click e (tr Strings.GroupEditor.closeOnSave)
                check (editor.Draft.closing=[e] && editor.Draft.loose=[f]) (sprintf "Close on save from the menu did not put the window in the bin: %A" editor.Draft)
                check (texts (editor.TabMenu e)=[tr Strings.GroupEditor.goToWindow;tr Strings.GroupEditor.keepOpen;tr Strings.GroupEditor.moveTo]) (sprintf "A binned window's menu is not Go to window, Keep open, Move to: %A" (texts (editor.TabMenu e)))
                click e (tr Strings.GroupEditor.keepOpen)
                check (editor.Draft.closing.IsEmpty && List.sort editor.Draft.loose=List.sort [e;f]) (sprintf "Keep open did not put the window back among those in no group: %A" editor.Draft)
                // A row's tab kept open from the bin gets a row of its own; a tab alone in its row
                // is not offered New group.
                click b (tr Strings.GroupEditor.closeOnSave)
                check (editor.Draft.closing=[b] && not (editor.Draft.groups |> List.exists(fun g -> List.contains b g.tabs))) (sprintf "Close on save did not take the row tab: %A" editor.Draft)
                click b (tr Strings.GroupEditor.keepOpen)
                check (editor.Draft.closing.IsEmpty && (List.last editor.Draft.groups).tabs=[b] && not (List.contains b editor.Draft.loose)) (sprintf "Keep open did not give the row tab a row of its own: %A" editor.Draft)
                check (not (texts (editor.TabMenu b) |> List.contains (tr Strings.GroupEditor.newGroup))) "A tab alone in its row was offered New group"
                clickTab (List.last editor.Layout.rows) b
                check (not (texts (editor.TabMenu b) |> List.contains (tr Strings.GroupEditor.newGroup))) "A selected singleton row was offered New group"
                let countBeforeSingletonClick = editor.Draft.groups.Length
                editor.MouseDown(centre editor.Layout.newGroup)
                editor.MouseUp(centre editor.Layout.newGroup)
                check (editor.Draft.groups.Length=countBeforeSingletonClick) "Clicking New group split a singleton row"
                editor.Press Keys.Escape
                for hwnd in editor.Draft.groups.[row].tabs do
                    editor.MouseDown(centre (tabIn editor.Layout.rows.[row] hwnd),Keys.Control)
                    editor.MouseUp(centre (tabIn editor.Layout.rows.[row] hwnd))
                check (not (texts (editor.TabMenu x) |> List.contains (tr Strings.GroupEditor.newGroup))) "Selecting a whole existing row offered New group"
                editor.MouseDown(centre editor.Layout.newGroup)
                editor.MouseUp(centre editor.Layout.newGroup)
                check (editor.Draft.groups.Length=countBeforeSingletonClick) "Clicking New group duplicated a whole existing row"
                editor.Press Keys.Escape
                // Move to New group from a row, by the menu, and back.
                let loose = editor.Draft.loose
                click x (tr Strings.GroupEditor.newGroup)
                check (editor.Draft.loose=loose && editor.Draft.groups.[row+1].tabs=[x]) (sprintf "Move to New group did not give the tab a row of its own: %A" editor.Draft)
                let rowName = (shown |> List.find(fun s -> s.hwnd=(editor.Draft.groups.[row]).tabs.Head)).name
                (match moveTo x |> List.tryPick(function CmiRegular r when r.text.StartsWith rowName -> Some r | _ -> None) with
                 | Some r -> r.click() | None -> failwith "Move to does not list the row")
                check (editor.Draft.loose=loose && List.contains x (tabsOf row)) (sprintf "Move to did not put the tab back in its row: %A" editor.Draft)
                check ((texts (editor.RowMenu 0)).Head=tr Strings.GroupEditor.expandRow) (sprintf "A row's menu does not start with Expand: %A" (texts (editor.RowMenu 0)))
            // The dashed band under New group starts a group of the one window, so a second
            // group can be made while New group holds windows; a window alone in its row is not
            // offered one. The band stays whatever is in New group.
            do
                let l = editor.Layout
                let row = editor.Draft.groups |> List.findIndex(fun g -> g.tabs.Length>1)
                let x = List.last (editor.Draft.groups.[row]).tabs
                let rows = editor.Draft.groups.Length
                let press = centre (tabIn l.rows.[row] x)
                editor.MouseDown(press)
                editor.MouseMove(Point(press.X+Dpi.scale 8,press.Y))
                editor.MouseMove(centre l.newGroup)
                check (editor.Drag |> Option.exists(fun d -> d.aim=Some NewGroupRow)) "A tab over the band under New group was not aimed at it"
                editor.MouseUp(centre l.newGroup)
                check (editor.Draft.groups.Length=rows+1 && (List.last editor.Draft.groups).tabs=[x] && (List.last editor.Draft.groups).group=None)
                      (sprintf "A tab dropped on the band did not start a row of its own: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
                let l = editor.Layout
                let alone = editor.Draft.groups |> List.findIndex(fun g -> g.tabs.Length=1)
                let y = (editor.Draft.groups.[alone]).tabs.Head
                let press = centre (tabIn l.rows.[alone] y)
                editor.MouseDown(press)
                editor.MouseMove(Point(press.X+Dpi.scale 8,press.Y))
                editor.MouseMove(centre l.newGroup)
                check (editor.Drag |> Option.exists(fun d -> d.begun && d.aim=None)) "A window alone in its row was offered a group of its own"
                editor.MouseUp(centre l.newGroup)
                check (editor.Layout.newGroup.Height>0 && editor.Draft.groups.Length=rows+1) "The band went, or the drop changed the rows"
            let rowOf hwnd = editor.Draft.groups |> List.findIndex(fun g -> List.contains hwnd g.tabs)
            let l = editor.Layout
            clickTab l.rows.[rowOf d] d
            check (editor.Expanded.IsNone && editor.MarkedTabs=[d]) "A folded tab click changed expansion"
            toggleRow editor (rowOf d)
            check (editor.Expanded=Some(rowOf d) && editor.Selected=d) "Expansion ignored the selected tab"
            // Expanded, the row's tabs stay where the folded row had them: only the content opens under them.
            check (tabIn editor.Layout.rows.[rowOf d] d=tabIn l.rows.[rowOf d] d) (sprintf "Expanding moved the row's tabs: %A to %A" (tabIn l.rows.[rowOf d] d) (tabIn editor.Layout.rows.[rowOf d] d))
            clickTab editor.Layout.rows.[rowOf d] d
            check (editor.Expanded=Some(rowOf d) && editor.MarkedTabs.IsEmpty)
                  "Clicking the selected tab should unmark it without folding its group"
            clickTab editor.Layout.rows.[rowOf c] c
            check (editor.Expanded=Some(rowOf d) && editor.MarkedTabs=[c]) "Selection switched the expanded group"
            toggleRow editor (rowOf c)
            check (editor.Expanded=Some(rowOf c) && editor.Selected=c) "The chevron did not switch groups"
            editor.Press Keys.Escape
            editor.Press Keys.Escape
            check editor.Expanded.IsNone "Escape did not clear selection then fold"
            let toggle = editor.Layout.rows.[rowOf d].toggle
            editor.MouseDown(centre toggle)
            editor.Press Keys.Escape
            editor.MouseUp(centre toggle)
            check (editor.Expanded.IsNone && not editor.IsClosed) "Escape did not cancel a pressed toggle button without closing the editor"
            // A window in no group dragged onto a row's tabs joins that group.
            let rowsBefore = editor.Draft.groups.Length
            let l = editor.Layout
            editor.MouseDown(centre (l.looseTabs |> List.find(fun (each,_) -> each=e) |> snd))
            let slot = let r = tabIn l.rows.[rowOf d] d in Point(r.Right+Dpi.scale 20,r.Y+r.Height/2)
            editor.MouseMove(Point(slot.X,slot.Y+Dpi.scale 60))
            editor.MouseMove(slot)
            editor.MouseUp(slot)
            check (tabsOf (rowOf d)=[d;e] && editor.Draft.loose=[f] && editor.Draft.groups.Length=rowsBefore) (sprintf "A window in no group dragged onto a row's tabs did not join the group: %A" editor.Draft)
            let plan = editor.Plan
            check (plan.detached=[] && (plan.groups |> List.exists(fun p -> p.tabs=[d;e] && List.contains e p.joining && p.layout.IsNone)))
                  (sprintf "The overview's plan is not as expected: %A" plan)
            // The rows of one made above go to the bin, out of the way of what follows.
            for hwnd in [b;c] do
                (match editor.TabMenu hwnd |> List.tryPick(function CmiRegular r when r.text=tr Strings.GroupEditor.closeOnSave -> Some r | _ -> None) with
                 | Some r -> r.click() | None -> failwith "No Close on save")
            check ((editor.Draft.groups |> List.map(fun g -> g.tabs))=[[a];[d;e]]) (sprintf "The rows are not as the next checks expect: %A" editor.Draft)
            // A window alone in its row carried to another row's tabs empties its own: its band stays
            // while the drag lasts, so the row below does not move up under the pointer, and takes
            // a drop as New group does; the drop where the pointer is leaves the tab where it joined.
            let l = editor.Layout
            editor.MouseDown(centre (tabIn l.rows.[0] a))
            let slot = let r = tabIn l.rows.[1] e in Point(r.Right+Dpi.scale 20,r.Y+r.Height/2)
            editor.MouseMove(slot)
            let after = editor.Layout
            check (editor.Draft.groups.Length=1 && tabsOf 0=[d;e;a] && after.vacated=[l.rows.[0].band] && after.rows.[0].band=l.rows.[1].band) (sprintf "The emptied row did not keep its band under the rows: %A %A" after.vacated (after.rows |> List.map(fun row -> row.band)))
            check (after.ghost=Some GhostInVacated) (sprintf "The emptied row's band did not keep the faded copy of its tab: %A" after.ghost)
            // Carried back onto the band, the window puts its group back as it was: the drag undone.
            editor.MouseMove(centre after.vacated.Head)
            check (editor.Draft.groups.Length=2 && tabsOf 0=[a] && editor.Draft.groups.[0].group=Some(IntPtr 1) && tabsOf 1=[d;e] && editor.Layout.vacated.IsEmpty) (sprintf "The window carried back onto its row's band did not put the group back: %A" editor.Draft)
            editor.MouseMove(slot)
            editor.MouseUp(slot)
            check (editor.Draft.groups.Length=1 && tabsOf 0=[d;e;a] && editor.Layout.vacated.IsEmpty) (sprintf "A lone window carried to the row below did not stay there with its own row gone: %A" (editor.Draft.groups |> List.map(fun g -> g.tabs)))
            editor.Close()
        // A window in a pane leaves it, staying a tab, by its tab's menu.
        do
            let shown = List.zip [a;b;c] ["One";"Two";"Three"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let opened() =
                let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c] Set.empty (Split(pair a b))] []
                GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a}],shown,Some 0)
            let panes (editor:GroupEditorForm) = GroupDraft.paneWindows editor.Draft.groups.[0]
            let editor = opened()
            let offersLeave hwnd = editor.TabMenu hwnd |> List.exists(function CmiRegular r -> r.text=tr Strings.GroupEditor.leavePane | _ -> false)
            check (panes editor=[a;b] && not (offersLeave c) && offersLeave a) "The menu of a tab in a pane did not offer to take it out of the pane"
            (match editor.TabMenu a |> List.tryPick(function CmiRegular r when r.text=tr Strings.GroupEditor.leavePane -> Some r | _ -> None) with Some r -> r.click() | None -> failwith "The tab's menu did not offer to take it out of the pane")
            check (not(List.contains a (panes editor)) && editor.Draft.groups.[0].tabs=[a;b;c]) (sprintf "Taking a window out of its pane by the menu did not keep it a tab: %A" editor.Draft)
            editor.Close()
        // Opened as the app opens it: every row folded, centred on the screen of the window in
        // front, and tall enough already for any one row expanded, so expanding resizes nothing.
        do
            let shown = List.zip [a;b;c] ["One";"Two";"Three"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b] Set.empty GroupLayout.Single; GroupDraft.ofGroup (IntPtr 2) [c] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=c}],shown,None,frame)
            check (editor.Expanded=None && editor.Selected=IntPtr.Zero) "Opened over a group, a row started expanded"
            // The caption carries the counts of groups and windows after the title.
            check (editor.Summary=tr (Strings.GroupEditor.summary 2 3)) (sprintf "The caption's counts are wrong: %s" editor.Summary)
            editor.Show()
            let area = Screen.FromRectangle(frame.Rectangle).WorkingArea
            let bounds = editor.Bounds
            let centred (at:int) (size:int) (from:int) (span:int) = abs((at+size/2)-(from+span/2))<=2
            check (centred bounds.X bounds.Width area.X area.Width && centred bounds.Y bounds.Height area.Y area.Height) (sprintf "The popup did not open centred on the screen: %A in %A" bounds area)
            let folded = editor.Size.Height
            toggleRow editor 0
            // The expanded row fits in the height set as it opened, where that height keeps within half the screen.
            let fits = editor.Layout.height<=editor.Size.Height || editor.Layout.height>area.Height/2
            check (editor.Expanded=Some 0 && fits && editor.Size.Height=folded) (sprintf "Expanding a row resized the popup, or did not fit: %d then %d for %d" folded editor.Size.Height editor.Layout.height)
            // The whole content, unsplit, takes no drop at its middle: a tab carried there from the
            // strip is aimed at nothing, and dropped there stays where it was.
            let l = editor.Layout
            let from = snd l.rows.[0].tabs.[1]
            editor.MouseDown(Point(from.X+from.Width/2,from.Y+from.Height/2))
            let picture = l.rows.[0].picture
            // Past the top edge's zone (a fifth of the content), and still within the popup's view.
            let middle = Point(picture.X+picture.Width/2,picture.Y+picture.Height/4)
            editor.MouseMove(Point(middle.X,middle.Y+Dpi.scale 12))
            editor.MouseMove(middle)
            check (editor.Drag |> Option.exists(fun d -> d.begun && d.aim=None)) (sprintf "A tab over the unsplit content's middle was aimed at it: %A" (editor.Drag |> Option.map(fun d -> d.aim)))
            editor.MouseUp(middle)
            check (editor.Draft.groups.Length=2 && editor.Draft.groups.[0].tabs=[a;b] && editor.Draft.groups.[0].panes=None) (sprintf "A tab dropped on the unsplit content's middle changed the group: %A" editor.Draft)
            editor.Close()
        // A window's picture is whole in its cell at the window's proportions, centred: a wide
        // window in a tall cell is as wide as the cell and stands in its middle, a tall one in a
        // wide cell as tall, and a window of the cell's shape fills it exactly.
        do
            let cell = Rectangle(10,20,300,500)
            let wide = GroupEditorPicture.fit cell (Sz(1600,900))
            let wideHeight = int(int64 cell.Width*900L/1600L)
            check (wide=Rectangle(cell.X,cell.Y+(cell.Height-wideHeight)/2,cell.Width,wideHeight)) (sprintf "A wide window was not whole across its tall cell's middle: %A" wide)
            let tall = GroupEditorPicture.fit (Rectangle(10,20,500,300)) (Sz(900,1600))
            let tallWidth = int(300L*900L/1600L)
            check (tall=Rectangle(10+(500-tallWidth)/2,20,tallWidth,300)) (sprintf "A tall window was not whole down its wide cell's middle: %A" tall)
            let same = GroupEditorPicture.fit cell (Sz(600,1000))
            check (same=cell) (sprintf "A window of the cell's shape did not fill it exactly: %A" same)
            check (GroupEditorPicture.fit cell (Sz(0,0))=cell) "A window with no size did not take the cell"
            // Around the split button's corner the picture is shown in two pieces that leave the
            // corner out: the whole width above it, and what lies beside it under that.
            let shown = Rectangle(10,20,300,500)
            let above,beside = GroupEditorPicture.aroundCorner shown (Rectangle(270,480,40,40))
            check (above=Rectangle(10,20,300,460) && beside=Rectangle(10,480,260,40)) (sprintf "The pieces around the corner did not leave it out: %A, %A" above beside)
            let whole,none = GroupEditorPicture.aroundCorner shown (Rectangle(270,600,40,40))
            check (whole=shown && (none.Width<=0 || none.Height<=0)) (sprintf "A corner below the picture cut it: %A, %A" whole none)
        // A tab that cuts its name short shows the whole name in a tip once the pointer rests on
        // it; a tab whose name fits shows none, and a click puts the tip away.
        do
            let long = "A very long window title that no tab along the strip can hold in full"
            let shown = List.zip [a;b] [long;"Short"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a}],shown,None,frame)
            editor.Show()
            let tabs = editor.Layout.rows.Head.tabs
            let short = snd tabs.[1]
            let font = SettingsUi.defaultBodyFont()
            let text = TextRenderer.MeasureText("Short",font,Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine)
            let padding = [8;GroupEditorMetrics.iconSize;6;5;12] |> List.sumBy Dpi.scale
            check (short.Width=text.Width+padding && (snd tabs.Head).Width=Dpi.scale GroupEditorMetrics.tabMaxWidth)
                "The close button crowded a short title or widened a capped tab"
            let centre hwnd = let r = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=hwnd) |> snd in Point(r.X+r.Width/2,r.Y+r.Height/2)
            editor.MouseMove(centre a)
            check (editor.TitleTipFor=Some a && not editor.TitleTipShown) "Resting on a cut tab did not wait to show its name, or showed it at once"
            editor.ShowTitleTip()
            check editor.TitleTipShown "The cut tab's full name was not shown once the pointer had rested"
            editor.MouseMove(centre b)
            check (editor.Layout.rows.Head.tabs=tabs && editor.TitleTipFor=None && not editor.TitleTipShown) "Hover moved tabs or clipped a short title"
            editor.MouseMove(centre a)
            editor.ShowTitleTip()
            editor.ButtonDown(MouseButtons.Left,centre a)
            check (editor.TitleTipFor=None && not editor.TitleTipShown) "A click did not put the title away"
            editor.ButtonUp(MouseButtons.Left,centre a)
            editor.Close()
        // The row's menu holds what a drag does less handily with many rows: merging the row into
        // another, named there by its first tab, and ungrouping it.
        do
            use icon = SystemIcons.Application.ToBitmap()
            let shown = List.zip [a;b;c] ["One";"Two";"Three"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=Some(icon :> Image); minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b] Set.empty GroupLayout.Single; GroupDraft.ofGroup (IntPtr 2) [c] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=c}],shown,None)
            let merges index = editor.RowMenu index |> List.tryPick(function CmiPopUp p -> Some p.items.list | _ -> None) |> Option.defaultValue []
            let names index = merges index |> List.choose(function CmiRegular r -> Some r.text | _ -> None)
            check (names 0=["Three"] && (names 1).Head.StartsWith "One" && (names 1).Head<>"One") (sprintf "The merge targets did not name the other rows by their first tab: %A, %A" (names 0) (names 1))
            let targets items =
                items |> List.choose(function CmiRegular r -> Some(r.text,r.image |> Option.map(fun img -> img.bitmap.Size)) | _ -> None)
            let moveTargets =
                editor.TabMenu c |> List.pick(function CmiPopUp p when p.text=tr Strings.GroupEditor.moveTo -> Some(targets p.items.list) | _ -> None)
            let mergeTargets = targets (merges 1)
            check (mergeTargets=moveTargets && List.exists (snd >> Option.isSome) mergeTargets)
                  "Merge into and Move to must show the same group labels and app icons"
            // The click that closes a menu from outside closes it and nothing more, with either
            // button: the rows fill the popup, so it lands on them.
            let band = editor.Layout.rows.[1].band
            let room = Point(band.Right-Dpi.scale 6,band.Y+band.Height/2)
            editor.ButtonDown(MouseButtons.Right,room)
            check editor.MenuOpen "A right click on the row's empty room opened no menu"
            editor.DismissMenu()
            // A right click that closes one menu opens the next: the row it is on gets its menu.
            editor.ButtonDown(MouseButtons.Right,room)
            editor.ButtonUp(MouseButtons.Right,room)
            check editor.MenuOpen "The right click that closed the menu did not open the next"
            editor.DismissMenu()
            let tab = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=b) |> snd
            let onTab = Point(tab.X+tab.Width/2,tab.Y+tab.Height/2)
            editor.ButtonDown(MouseButtons.Left,onTab)
            check editor.Drag.IsNone "The left click that closed the menu took a tab in hand"
            editor.ButtonUp(MouseButtons.Left,onTab)
            check (editor.Expanded=None && not editor.MenuOpen) "The left click that closed the menu did more than close it"
            editor.ButtonDown(MouseButtons.Left,onTab)
            check editor.Drag.IsSome "The left click after the one that closed the menu took no tab in hand"
            editor.ButtonUp(MouseButtons.Left,onTab)
            if editor.Expanded.IsSome then editor.Press Keys.Escape
            pumpUntil "The row did not settle after the click" (fun () -> not editor.Morphing)
            (match merges 0 with [CmiRegular r] -> r.click() | items -> failwithf "Unexpected merge items: %A" items)
            check (editor.Draft.groups.Length=1 && editor.Draft.groups.[0].tabs=[c;a;b] && editor.Draft.groups.[0].group=Some(IntPtr 2)) (sprintf "Merging by the menu did not join the other group: %A" editor.Draft)
            check ((merges 0).IsEmpty) "A lone row still offered rows to merge into"
            // Ungroup, then the bin's item last: what closes windows stands apart at the end.
            (match List.last (editor.RowMenu 0) with
             | CmiRegular r -> check (r.text=tr Strings.GroupEditor.closeRow) (sprintf "The row's menu did not end with putting it in the bin: %s" r.text)
             | _ -> failwith "The row's menu did not end with an item")
            (match editor.RowMenu 0 |> List.tryPick(function CmiRegular r when r.text=tr Strings.GroupEditor.ungroup -> Some r | _ -> None) with
             | Some r -> r.click()
             | None -> failwith "The row's menu offered no Ungroup")
            check ((editor.Draft.groups |> List.map(fun g -> g.tabs))=[[c];[a];[b]] && editor.Draft.loose.IsEmpty) (sprintf "Ungroup by the menu did not leave each window a row of its own: %A" editor.Draft)
            editor.Close()
        do
            let shown = [a;b] |> List.map(fun h -> {hwnd=h; name="Terminal"; icon=None; minimized=true})
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[],shown,None,temporary=Set.singleton b)
            let ungroup items = items |> List.pick(function CmiRegular r when r.text=tr Strings.GroupEditor.ungroup -> Some r.click | _ -> None)
            ungroup (editor.TabMenu b) ()
            check (editor.Draft.loose=[b] && editor.Draft.groups.Head.tabs=[a]) "Temporary tab did not return to ungrouped windows"
            editor.Close()
            for previews in [false;true] do
                let editor = GroupEditorForm(desk,[],shown,None,temporary=Set.singleton b,previews=previews)
                let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
                let drag (source:Rectangle) (target:Rectangle) =
                    editor.MouseDown(centre source)
                    editor.MouseMove(centre target)
                    editor.MouseUp(centre target)
                let tab() = editor.Layout.rows.Head.tabs |> List.find(fst >> (=) b) |> snd
                check (editor.Layout.loose.Height>0 && editor.Layout.looseTabs.IsEmpty) "Temporary tabs lost their empty return target"
                drag (tab()) editor.Layout.loose
                check (editor.Draft.loose=[b] && (DesktopPlan.make desk editor.Draft).detached=[b]) "Dropping a temporary tab did not detach it"
                drag (snd editor.Layout.looseTabs.Head) (snd editor.Layout.rows.Head.tabs.Head)
                check (editor.Draft.loose.IsEmpty && editor.Layout.loose.Height>0) "Joining the last temporary window hid the return target"
                drag (tab()) editor.Layout.loose
                check (editor.Draft.loose=[b] && editor.Draft.closing.IsEmpty) "A temporary window could not be dragged back"
                editor.Close()
        // A row with a long first title is named short in the menus, so one title does not set
        // the submenu's width.
        do
            let long = String.replicate 6 "A long window title "
            let shown = List.zip [a;b] [long;"Two"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a] Set.empty GroupLayout.Single; GroupDraft.ofGroup (IntPtr 2) [b] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=b}],shown,None)
            let names = editor.RowMenu 1 |> List.tryPick(function CmiPopUp p -> Some(p.items.list |> List.choose(function CmiRegular r -> Some r.text | _ -> None)) | _ -> None) |> Option.defaultValue []
            check (names.Length=1 && names.Head.EndsWith "…" && names.Head.Length<=GroupEditorMetrics.menuNameLength && names.Head.StartsWith "A long window title")
                  (sprintf "A long title was not cut short in the menu: %A" names)
            editor.Close()
        // A whole row taken by its band's empty room: dropped on another row, its windows join that
        // group; dropped on the bin, they close on Save.
        do
            let shown = List.zip [a;b;c] ["One";"Two";"Three"] |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let frame = Rect(Pt(100,100),Sz(1600,900))
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b] Set.empty GroupLayout.Single; GroupDraft.ofGroup (IntPtr 2) [c] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=c}],shown,None)
            let room (r:Rectangle) = Point(r.Right-Dpi.scale 80,r.Y+r.Height/2)
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            let pick i keys =
                let p = room editor.Layout.rows.[i].band
                editor.MouseDown(p,keys)
                editor.MouseUp p
            let row = editor.Layout.rows.Head
            let tab = snd row.tabs.Head
            let checkToggleHover() =
                let arrow = editor.Layout.rows.Head.toggle
                editor.MouseMove(room row.band)
                use normal = editor.RenderHovered()
                editor.MouseMove(centre arrow)
                use hot = editor.RenderHovered()
                editor.MouseMove(room row.band)
                use left = editor.RenderHovered()
                let x = (centre arrow).X
                let pixels (image:Bitmap) = [for y in arrow.Top..arrow.Bottom-1 -> image.GetPixel(x,y)]
                check (pixels hot<>pixels normal && pixels left=pixels normal) "The arrow did not respond to pointer entry and exit"
            checkToggleHover()
            toggleRow editor 0
            checkToggleHover()
            toggleRow editor 0
            let edge (image:Bitmap) (r:Rectangle) = image.GetPixel(r.Left,r.Top+r.Height/2)
            use plain = editor.Render()
            pick 0 Keys.None
            use grouped = editor.Render()
            grouped.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-editor-selected.png"))
            let outline = edge grouped row.band
            check (outline<>edge plain row.band && edge grouped tab<>outline)
                  "Group selection should outline the band alone"
            editor.MouseDown(centre tab)
            editor.MouseUp(centre tab)
            use individual = editor.Render()
            check (edge individual row.band=edge plain row.band && edge individual tab=outline)
                  "An individual click should restore the tab outline"
            editor.MouseDown(centre tab)
            editor.MouseUp(centre tab)
            check editor.MarkedTabs.IsEmpty "Clicking the same tab did not clear its selection"
            pick 0 Keys.None
            pick 0 Keys.None
            check (editor.MarkedTabs.IsEmpty && editor.Expanded.IsNone) "Clicking the same group did not clear its selection"
            pick 0 Keys.None
            check (editor.Expanded.IsNone && editor.MarkedTabs=[a;b]) "Group click did not select all its tabs"
            pick 1 Keys.Control
            check (editor.MarkedTabs=[a;b;c]) "Ctrl did not add a group"
            pick 0 Keys.Control
            check (editor.MarkedTabs=[c]) "Ctrl did not remove a group"
            pick 0 Keys.None
            pick 1 Keys.Shift
            check (editor.MarkedTabs=[a;b;c]) "Shift did not include the first group"
            pick 1 Keys.None
            check (editor.MarkedTabs=[a;b]) "Unmarking a group changed the rest of the selection"
            pick 1 Keys.None
            pick 0 Keys.Shift
            check (editor.MarkedTabs=[a;b;c]) "Shift did not select through the first group"
            toggleRow editor 0
            check (editor.Expanded=Some 0 && editor.MarkedTabs=[a;b;c]) "Expansion changed selection"
            toggleRow editor 0
            check editor.Expanded.IsNone "The chevron did not fold the group"
            let reverse = GroupEditorForm({desk with groups=List.rev desk.groups},[],shown,None)
            let second = room reverse.Layout.rows.[1].band
            reverse.MouseDown second
            reverse.MouseUp second
            let first = centre (snd reverse.Layout.rows.Head.tabs.Head)
            reverse.MouseDown(first,Keys.Shift)
            reverse.MouseUp first
            check (reverse.MarkedTabs=[c;a;b]) "A backwards Shift-click dropped part of the anchor group"
            reverse.Close()
            let closing = GroupEditorForm(desk,[],shown,None)
            let closeAt (near:Point) (p:Point) =
                closing.MouseMove near
                use before = closing.RenderHovered()
                closing.MouseMove p
                use hot = closing.RenderHovered()
                let x = p.X+Dpi.scale 6
                check (before.GetPixel(x,p.Y)<>hot.GetPixel(x,p.Y)) "The close button did not light up on hover"
                hot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "group-editor-close-%d.png" closing.Draft.closing.Length))
                closing.MouseDown p
                use pressed = closing.RenderHovered()
                check (hot.GetPixel(x,p.Y)<>pressed.GetPixel(x,p.Y)) "The close button lost the tab strip's pressed state"
                closing.MouseUp p
            let tab = snd closing.Layout.rows.Head.tabs.Head
            closeAt (centre tab) (Point(tab.Right-Dpi.scale 12,tab.Y+Dpi.scale 15))
            check (closing.Sliding.ContainsKey a && closing.SlideDuration>GroupEditorMetrics.slideMs)
                  "Closing a tab used the short reorder transition"
            check (closing.Draft.closing=[a]) "Tab close did not stage only its window"
            let arrow = closing.Layout.rows.[1].toggle
            closeAt (room closing.Layout.rows.[1].band) (Point(arrow.Left-arrow.Width/2,arrow.Y+arrow.Height/2))
            check (closing.Draft.closing=[a;c]) "Group close did not stage its windows"
            closing.Press(Keys.Control ||| Keys.Z)
            check (closing.Draft.closing=[a]) "Undo restored more than one close"
            closing.Press(Keys.Control ||| Keys.Z)
            check (closing.Draft=desk && DesktopPlan.isEmpty closing.Plan) "Undo retained a pending close"
            closing.Close()
            let l = editor.Layout
            editor.MouseDown(room l.rows.[0].band)
            editor.MouseMove(Point((room l.rows.[0].band).X,(room l.rows.[0].band).Y+Dpi.scale 12))
            editor.MouseMove(room l.rows.[1].band)
            editor.MouseUp(room l.rows.[1].band)
            check (editor.Draft.groups.Length=1 && editor.Draft.groups.[0].tabs=[c;a;b] && editor.Draft.groups.[0].group=Some(IntPtr 2)) (sprintf "A row dropped on another did not join its group: %A" editor.Draft)
            // With no window in no group there is no row for them; a row dropped on + New group,
            // which takes tabs alone, stays as it is.
            let l = editor.Layout
            check (l.loose.Height=0 && l.looseTabs.IsEmpty) "A row for windows in no group shows with none"
            check (l.newGroup.Height=l.closing.Height) (sprintf "The + New group band is %d tall beside an empty bin %d tall" l.newGroup.Height l.closing.Height)
            editor.MouseDown(room l.rows.[0].band)
            editor.MouseMove(Point((room l.rows.[0].band).X,(room l.rows.[0].band).Y+Dpi.scale 12))
            editor.MouseMove(centre l.newGroup)
            editor.MouseUp(centre l.newGroup)
            check (editor.Draft.groups.Length=1 && editor.Draft.groups.[0].tabs=[c;a;b] && editor.Expanded=None) (sprintf "A row dropped on + New group changed something: %A" editor.Draft)
            let beforeRowEscape = editor.Draft
            editor.MouseDown(room editor.Layout.rows.[0].band)
            editor.MouseMove(Point((room editor.Layout.rows.[0].band).X,(room editor.Layout.rows.[0].band).Y+Dpi.scale 12))
            editor.Press Keys.Escape
            editor.MouseUp(Point((room editor.Layout.rows.[0].band).X,(room editor.Layout.rows.[0].band).Y+Dpi.scale 12))
            check (not editor.IsClosed && editor.Draft=beforeRowEscape) "Escape did not cancel a row drag without closing the editor"
            // A whole row dropped on the bin puts every window of it there, to close on Save.
            do
                let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=frame; active=a};{group=Some(IntPtr 2); frame=frame; active=c}],shown,None)
                let l = editor.Layout
                editor.MouseDown(room l.rows.[0].band)
                editor.MouseMove(Point((room l.rows.[0].band).X,(room l.rows.[0].band).Y+Dpi.scale 12))
                editor.MouseMove(centre l.closing)
                editor.MouseUp(centre l.closing)
                check (editor.Draft.groups.Length=1 && editor.Draft.closing=[a;b] && editor.Draft.loose.IsEmpty) (sprintf "A row dropped on the bin did not put its windows in it: %A" editor.Draft)
                editor.Close()
            // The bin's edge is in the red Windows warns in, so it reads as where windows close,
            // and dashed, so it reads as a place to drop into: along its left side some pixels
            // are red and some are the band's own colour.
            if not SystemInformation.HighContrast then
                let l = editor.Layout
                use image = editor.RenderHovered()
                let warning = if ThemeService.currentIsDark() then Color.FromRGB(0xFF99A4) else Color.FromRGB(0xC42B1C)
                let distance (x:Color) (y:Color) = abs(int x.R-int y.R)+abs(int x.G-int y.G)+abs(int x.B-int y.B)
                let middle = l.closing.Y+l.closing.Height/2
                let side y = [for x in l.closing.X-1..l.closing.X+2 -> image.GetPixel(x,y)] |> List.minBy (distance warning)
                let edge = [for y in middle-6..middle+6 -> side y]
                // Light, so a dash is only a tint of the red over the band: redder than it is
                // green or blue, and nearer the red than a solid line's full strength would be far.
                let reddish (pixel:Color) = int pixel.R-int pixel.G>=20 && int pixel.R-int pixel.B>=12 && distance pixel warning<300
                check (edge |> List.exists reddish) (sprintf "The bin's edge is %A, not a tint of the warning red %A" (side middle) warning)
                check (edge |> List.exists(fun pixel -> not (reddish pixel))) "The bin's edge is a solid line, not dashed"
                check (edge |> List.forall(fun pixel -> distance pixel warning>60)) (sprintf "The bin's edge is the full warning red, not a lighter tint: %A" (side middle))
            editor.Close()
        // A row whose tabs wrap: a tab carried into the gap between the lines keeps its line, rather
        // than flipping between two layouts as the nearer line changes; on the other line, it moves.
        do
            let names = List.init 6 (fun i -> sprintf "A window with a long enough name to wrap %d" i)
            let shown = List.zip [a;b;c;d;e;f] names |> List.map(fun (hwnd,name) -> {hwnd=hwnd; name=name; icon=None; minimized=true})
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c;d;e;f] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=Rect(Pt(100,100),Sz(1600,900)); active=a}],shown,None)
            let tabRect hwnd = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=hwnd) |> snd
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            check ((tabRect f).Y>(tabRect a).Y && (tabRect e).Y>(tabRect a).Y) "Six long tabs did not wrap to a second line"
            editor.MouseDown(centre (tabRect f))
            editor.MouseMove(Point((tabRect f).X+2,(tabRect f).Y+2))
            let gap = Point((tabRect b).Right+2,(tabRect a).Bottom+2)
            editor.MouseMove(gap)
            check (editor.Draft.groups.[0].tabs=[a;b;c;d;e;f]) (sprintf "A tab carried into the gap under its line left its line: %A" editor.Draft.groups.[0].tabs)
            editor.MouseMove(Point(gap.X,(tabRect a).Y+(tabRect a).Height/2))
            check (editor.Draft.groups.[0].tabs=[a;b;f;c;d;e]) (sprintf "A tab carried onto the line above did not take its slot there: %A" editor.Draft.groups.[0].tabs)
            editor.MouseUp(gap)
            editor.Close()
            // Alone on the last line, the tab in hand holds that line: on it, its slot stays the
            // last; carried onto the line above it moves up, and back onto its line it comes back.
            let desk = DesktopDraft.ofDesktop [GroupDraft.ofGroup (IntPtr 1) [a;b;c;d;e] Set.empty GroupLayout.Single] []
            let editor = GroupEditorForm(desk,[{group=Some(IntPtr 1); frame=Rect(Pt(100,100),Sz(1600,900)); active=a}],shown,None)
            let tabRect hwnd = editor.Layout.rows.[0].tabs |> List.find(fun (each,_) -> each=hwnd) |> snd
            let tabs() = editor.Draft.groups.[0].tabs
            check ((tabRect e).Y>(tabRect d).Y) "Five long tabs did not leave the fifth alone on a second line"
            editor.MouseDown(centre (tabRect e))
            let onLine2 = Point((tabRect b).Right+2,(tabRect e).Y+(tabRect e).Height/2)
            editor.MouseMove(Point((tabRect e).X+2,(tabRect e).Y+2))
            editor.MouseMove(onLine2)
            check (tabs()=[a;b;c;d;e]) (sprintf "A tab alone on its line moved while the pointer stayed on that line: %A" (tabs()))
            editor.MouseMove(Point(onLine2.X,(tabRect a).Y+(tabRect a).Height/2))
            check (tabs()=[a;b;e;c;d]) (sprintf "A tab carried onto the line above did not take its slot there: %A" (tabs()))
            editor.MouseMove(onLine2)
            check (tabs()=[a;b;c;d;e]) (sprintf "A tab carried back onto its own line did not come back: %A" (tabs()))
            editor.MouseMove(Point(onLine2.X+1,onLine2.Y))
            check (tabs()=[a;b;c;d;e]) (sprintf "A tab alone on its line flipped back up: %A" (tabs()))
            editor.MouseUp(onLine2)
            editor.Close()
        // A desktop of many rows is laid out and drawn in a fraction of a second, and the layout is
        // not measured again while nothing it depends on has changed.
        do
            let many = DesktopDraft.ofDesktop [for i in 1..12 -> GroupDraft.ofGroup (IntPtr(100+i)) [IntPtr(1000+i*3);IntPtr(1001+i*3);IntPtr(1002+i*3)] Set.empty GroupLayout.Single] []
            let shownMany = many.groups |> List.collect(fun g -> g.tabs) |> List.map(fun h -> {hwnd=h; name=sprintf "Window %d" (int h); icon=None; minimized=true})
            let rowsMany = many.groups |> List.map(fun g -> {group=g.group; frame=Rect(Pt(),Sz(1600,900)); active=g.tabs.Head})
            let editor = GroupEditorForm(many,rowsMany,shownMany,Some 0)
            let clock = Diagnostics.Stopwatch.StartNew()
            let l = editor.Layout
            let layoutMs = clock.Elapsed.TotalMilliseconds
            clock.Restart()
            use image = editor.Render()
            let renderMs = clock.Elapsed.TotalMilliseconds
            clock.Restart()
            for _ in 1..50 do editor.Layout |> ignore
            let cachedMs = clock.Elapsed.TotalMilliseconds
            printfn "PERF group-editor rows=%d layout=%.1fms render=%.1fms layout-cached-x50=%.2fms" l.rows.Length layoutMs renderMs cachedMs
            check (cachedMs<layoutMs+5.0) "The layout was measured again with nothing changed"
            check (renderMs<2000.0) (sprintf "Drawing a desktop of 12 rows took %.0fms" renderMs)
            // The drop targets and actions share a single GDI pass at the
            // bottom of the full bitmap, below the visible editor viewport.
            let lettered (r:Rectangle) =
                let inside = Rectangle.Inflate(r,-Dpi.scale 8,-Dpi.scale 6)
                let fill = image.GetPixel(inside.Left,inside.Top)
                seq { for y in inside.Top..inside.Bottom-1 do
                          for x in inside.Left..inside.Right-1 -> image.GetPixel(x,y) }
                |> Seq.exists(fun color -> not (sameColor fill color))
            check (List.forall lettered [l.newGroup;l.closing;l.cancel;l.save]) "A tall page lost a drop target or button label"
            editor.Press Keys.Escape
            let measureDrag previews =
                editor.SetPreviews previews
                let rows = editor.Layout.rows
                let tabs = rows |> List.take 3 |> List.collect(fun row -> row.tabs)
                let h,first = tabs.Head
                let start = Point(first.X+10,first.Y+10)
                use frame = new Bitmap(editor.Size.Width,editor.Size.Height)
                editor.Paint frame
                let before = editor.Draft
                editor.MouseDown start
                clock.Restart()
                for _,r in tabs.Tail do
                    editor.MouseMove(Point(r.X+r.Width/2,r.Y+10))
                    editor.Paint frame
                let elapsed = clock.Elapsed.TotalMilliseconds
                use expected = editor.Render()
                let slot = editor.Layout.rows.Head.tabs |> List.tryFind(fun (each,_) -> each=h)
                slot |> Option.iter(fun (_,r) ->
                    let x,y = r.X+Dpi.scale 5,r.Y+Dpi.scale 10
                    check (sameColor (frame.GetPixel(x,y)) (expected.GetPixel(x,y))) "Drag left a stale source tab in the cached picture")
                check (editor.Drag |> Option.exists(fun d -> d.hwnd=h && d.begun)) "The measured gesture did not drag a tab"
                printfn "PERF group-editor drag previews=%b %.2fms/move with paint" previews (elapsed/float tabs.Tail.Length)
                editor.Press Keys.Escape
                check (editor.Draft=before) "Cancelling the measured drag retained a move"
            measureDrag false
            measureDrag true
            let cards = editor.Layout
            let card = snd cards.rows.Head.tabs.Head
            let point = Point(card.X+10,card.Y+10)
            use viewport = new Bitmap(editor.Size.Width,editor.Size.Height)
            editor.Paint viewport
            clock.Restart()
            for _ in 1..6 do
                editor.MouseDown point
                editor.MouseUp point
                editor.Paint viewport
            check (obj.ReferenceEquals(cards,editor.Layout) && editor.MarkedTabs.IsEmpty)
                  "Preview selection rebuilt the layout or left the card marked"
            printfn "PERF group-editor preview selection with paint %.2fms/click" (clock.Elapsed.TotalMilliseconds/6.0)
            toggleRow editor 0
            clock.Restart()
            for i in 1..6 do
                let hwnd,r = editor.Layout.rows.Head.tabs.[i%2]
                let p = Point(r.X+10,r.Y+10)
                editor.MouseDown p
                editor.MouseUp p
                editor.Paint viewport
                check (editor.Selected=hwnd) "Preview click did not change the expanded content"
            printfn "PERF group-editor expanded preview switch with paint %.2fms/click" (clock.Elapsed.TotalMilliseconds/6.0)
            editor.Close()
        // The popup takes the size its window is given: wider, the rows take the width; taller than
        // the rows need, the expanded row's content grows into the room. A tab lit under the
        // pointer in a row cut at the rows' foot keeps within them: its name does not show over
        // the footer.
        do
            let many = DesktopDraft.ofDesktop [for i in 1..12 -> GroupDraft.ofGroup (IntPtr(100+i)) [IntPtr(1000+i*3);IntPtr(1001+i*3);IntPtr(1002+i*3)] Set.empty GroupLayout.Single] []
            let shownMany = many.groups |> List.collect(fun g -> g.tabs) |> List.map(fun h -> {hwnd=h; name=sprintf "Window %d" (int h); icon=None; minimized=true})
            let rowsMany = many.groups |> List.map(fun g -> {group=g.group; frame=Rect(Pt(),Sz(1600,900)); active=g.tabs.Head})
            let editor = GroupEditorForm(many,rowsMany,shownMany,Some 0)
            let palette = SettingsColors.current()
            let before = editor.Layout
            let size = editor.Size
            let wider = Size(size.Width+Dpi.scale 200,before.height+Dpi.scale 300)
            editor.Resize(wider)
            let l = editor.Layout
            check (editor.Size=wider && l.rows.[0].band.Width=before.rows.[0].band.Width+Dpi.scale 200) (sprintf "The rows did not take the window's width: %A %A" editor.Size l.rows.[0].band)
            check (l.rows.[0].picture.Height>before.rows.[0].picture.Height && l.height<=wider.Height) (sprintf "The expanded row's content did not grow into the taller window: %A -> %A, %d of %d" before.rows.[0].picture l.rows.[0].picture l.height wider.Height)
            let shorter = Size(size.Width,Dpi.scale 400)
            editor.Resize(shorter)
            let l = editor.Layout
            check (editor.Size=shorter && l.rows.[0].picture.Height=before.rows.[0].picture.Height) (sprintf "The content did not come back as the window shrank: %A" l.rows.[0].picture)
            let body = shorter.Height-(l.height-l.body)
            let tab = snd l.rows.[3].tabs.[0]
            editor.ScrollTo(tab.Y-(body-Dpi.scale 8))
            editor.MouseMove(Point(tab.X+Dpi.scale 4,body-Dpi.scale 4))
            use painted = new Bitmap(shorter.Width,shorter.Height)
            editor.Paint(painted)
            let under = painted.GetPixel(tab.X+tab.Width/2,body+Dpi.scale 3)
            check (sameColor palette.background under) (sprintf "The tab lit under the pointer showed over the footer: %A" under)
            // Save and Cancel light under the pointer, as the settings' buttons do, where the footer
            // stands in the view.
            if not SystemInformation.HighContrast then
                let inView (r:Rectangle) = Point(r.X+Dpi.scale 6,r.Y-l.body+body+r.Height/2)
                let litAt (r:Rectangle) =
                    editor.MouseMove(inView r)
                    use shown = new Bitmap(shorter.Width,shorter.Height)
                    editor.Paint(shown)
                    let p = inView r in shown.GetPixel(p.X,p.Y)
                let save = litAt l.save
                check (not(sameColor palette.accent save)) (sprintf "Save did not light under the pointer: %A" save)
                let hot,_ = SettingsShapes.neutralColors palette true false
                let cancel = litAt l.cancel
                check (sameColor hot cancel) (sprintf "Cancel is %A under the pointer, not the plain buttons' hover %A" cancel hot)
            editor.Close()
        let mouse = Event<int * IntPtr>()
        let detached = Collections.Generic.List<IntPtr>()
        let desktopRef : IDesktop option ref = ref None
        let suspended = ref 0
        Services.register<IProgram>({new IProgram with
            member _.version = "test"
            member _.isFirstRun = false
            member _.refresh() = ()
            member _.regroupApplications _ = ()
            member _.shutdown() = ()
            member _.setWindowNameOverride _ = ()
            member _.getWindowNameOverride _ = None
            member _.getTabIconLayout _ = TabIconLayout.CustomMain
            member _.setTabIconLayouts(_,_) = ()
            member _.getTabIcon _ = None
            member _.setTabIcons(_,_) = ()
            member _.getTabColorOverride _ = None
            member _.setTabColorOverrides _ = ()
            member _.getTabColor(_,_) = None
            member _.getTabColors(hwnds,_) = hwnds |> List.map(fun _ -> None)
            member _.getGroupColor _ = None
            member _.setGroupColor _ = ()
            member _.canKeepGroupColor _ = false
            member _.handMadeGroups() = []
            member _.ungroupHandMade _ = ()
            member _.groupIcon _ = None
            member _.setGroupIcon(_,_) = ()
            member _.appWindows = List2()
            member _.autoGroupingForApp _ = { selected=false; editable=true }
            member _.setAutoGroupingEnabled _ _ = ()
            member _.tabAppearanceInfo = ThemeService.currentAppearance()
            member _.setHotKey _ _ = true
            member self.tabMenuState path = TabMenuState.read self Services.filter path
            member _.getHotKey _ = 0
            member _.newTab _ = ()
            member _.activateWindow _ = ()
            member _.suspendTabMonitoring() = suspended.Value <- suspended.Value+1
            member _.resumeTabMonitoring() = suspended.Value <- suspended.Value-1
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
            // As the program's: the window leaves its group and stands on its own.
            member _.moveTabTargets _ = []
            member _.detachTab hwnd =
                detached.Add hwnd
                desktopRef.Value |> Option.iter(fun desktop ->
                    desktop.groups.tryFind(fun group -> group.windows.contains((=) hwnd)) |> Option.iter(fun group -> group.removeWindow hwnd))
            member _.editGroups _ = ()
            member _.windowShortcuts() = []
            member _.setWindowShortcut _ = true
            member _.customCommands() = []
            member _.saveCustomCommand _ = true
            member _.deleteCustomCommand _ = ()
            member _.groupShortcuts() = []
            member _.setGroupShortcut _ = true
            member _.shortcutHolder _ = None})
        let desk = Guid.NewGuid()
        use combine = new ManualResetEventSlim()
        let desktop = Desktop({new IDesktopNotification with
                                member _.dragDrop _ = ()
                                member _.dragEnd _ = ()}, api, InvokerService.invoker :> IDispatcher,
                              taskbarPlugin=(fun () -> SuperBarPlugin((fun h -> combine.IsSet && Services.get<WindowGroup>().canShareInput h),
                                  desktopOf=(fun _ -> Some desk),placeDesktop=(fun _ -> true)) :> IPlugin))
        let desktopApi = desktop :> IDesktop
        desktopRef.Value <- Some desktopApi
        let onGroup (info:GroupInfo) action =
            let mutable result = None
            info.invokeGroup(fun () -> result <- Some(try Choice1Of2(action info.group) with error -> Choice2Of2 error))
            pumpUntil "Group dispatcher did not complete" (fun () -> result.IsSome)
            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
        let order (info:GroupInfo) = onGroup info (fun group -> group.lorder.list)
        // On screen, so the split has a frame to fit: off screen, a frame is not saved.
        let shown x =
            let form = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=Rectangle(x,60,900,600),Text="Group editor fixture")
            OS().windowFromHwnd(form.Handle).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
            form
        let forms = [for x in [60;70;80;90;100;110] -> shown x]
        let transfers = [for x in [120;130;140;150] -> shown x]
        let recovery = [for x in 160..10..270 -> shown x]
        let w1,w2,w3,w4,w5,loose = forms.[0].Handle,forms.[1].Handle,forms.[2].Handle,forms.[3].Handle,forms.[4].Handle,forms.[5].Handle
        let groupA = desktopApi.createGroup(false) :?> GroupInfo
        let groupB = desktopApi.createGroup(false) :?> GroupInfo
        try
            for hwnd in [w1;w2;w3] do (groupA :> IGroup).addWindow(hwnd,false)
            for hwnd in [w4;w5] do (groupB :> IGroup).addWindow(hwnd,false)
            pumpUntil "The fixture groups did not take their windows" (fun () -> order groupA=[w1;w2;w3] && order groupB=[w4;w5])
            pumpUntil "The fixture groups did not settle" (fun () -> onGroup groupA (fun g -> g.isPlacementIdle) && onGroup groupB (fun g -> g.isPlacementIdle))
            checkGroupDesktopSave groupB w4 w5 loose suspended
            check (order groupB=[w4;w5]) "Moving a group reordered its tabs"
            // The order set: the windows named first, the rest after as they were.
            (groupA :> IGroup).run(SetTabOrder [w3;w1])
            pumpUntil "SetTabOrder did not put the named windows first" (fun () -> order groupA=[w3;w1;w2])
            (groupA :> IGroup).run(SetTabOrder [w1;w2;w3])
            pumpUntil "SetTabOrder did not put the order back" (fun () -> order groupA=[w1;w2;w3])
            let before =
                DesktopDraft.ofDesktop
                    [GroupDraft.ofGroup groupA.hwnd (order groupA) Set.empty (onGroup groupA (fun g -> g.layout))
                     GroupDraft.ofGroup groupB.hwnd (order groupB) Set.empty (onGroup groupB (fun g -> g.layout))]
                    [loose]
            let after =
                before
                |> DesktopDraft.moveToGroup w4 0 (Some 0)
                |> DesktopDraft.newGroup loose
                |> DesktopDraft.moveToGroup w3 2 None
                |> DesktopDraft.moveToLoose w2
                |> DesktopDraft.edit 0 (GroupDraft.beside w1 w4 SideBySide Second)
            let plan = DesktopPlan.make before after
            check (plan.detached=[w2] && plan.groups.Length=2) (sprintf "The fixture plan is not as expected: %A" plan)
            let outcome = ref None
            GroupEditorApply.run plan (fun result -> outcome.Value <- Some result)
            check (suspended.Value=1) "Tab monitoring was not suspended for the run"
            pumpUntil "The plan did not finish" (fun () -> outcome.Value.IsSome)
            check (suspended.Value=0) "Tab monitoring was not resumed after the run"
            let result = outcome.Value.Value
            check (result.moved=3 && result.made=1 && result.detached=1 && result.skipped=[]) (sprintf "The outcome is not as expected: %A" result)
            check (result.movedIncluding (set [w4;w5])=4)
                  "The save summary counted a window twice when it changed both desktop and group"
            check (detached.Count=1 && detached.[0]=w2) "The window made loose was not detached"
            // The split's tabs keep layout order in the strip, so the pair reads left to right.
            pumpUntil "The first group did not end up with its two windows" (fun () -> List.sort (order groupA)=List.sort [w1;w4])
            pumpUntil "The second group did not keep its window" (fun () -> order groupB=[w5])
            let made =
                desktopApi.groups.list |> List.choose(fun group ->
                    match group with
                    | :? GroupInfo as info when info.hwnd<>groupA.hwnd && info.hwnd<>groupB.hwnd && not info.isExited -> Some info
                    | _ -> None)
            check (made.Length=1) (sprintf "One new group was expected, found %d" made.Length)
            pumpUntil "The new group did not get its windows in order" (fun () -> order made.Head=[loose;w3])
            check (onGroup made.Head (fun g -> g.isManual)) "The new group was not marked as made by hand"
            check (onGroup groupA (fun g -> g.isManual)) "The group that took a window was not marked as made by hand"
            pumpUntil "The first group was not split side by side" (fun () ->
                onGroup groupA (fun g -> match g.layout with Split s -> SplitView.windows s=[w1;w4] && s.focused=[Second] | _ -> false))
            pumpUntil "The split did not settle" (fun () -> onGroup groupA (fun g -> g.isPlacementIdle))
            check (order groupA=[w1;w4]) (sprintf "The pane tabs did not take layout order: %A" (order groupA))
            let applyPlan plan =
                let doneApplying = ref None
                GroupEditorApply.run plan (fun result -> doneApplying.Value <- Some result)
                pumpUntil "The split plan did not finish" (fun () -> doneApplying.Value.IsSome)
                doneApplying.Value.Value
            let initial = GroupDraft.ofGroup made.Head.hwnd [loose;w3] Set.empty Single
            let automatic = {initial with stackState={StackState.empty with byApp=Some true}}
            applyPlan (DesktopPlan.make (rows initial) (rows automatic)) |> ignore
            check (onGroup made.Head (fun g -> g.ts.stackByApp && g.ts.stackGroups=[[Tab loose;Tab w3]]) &&
                   onGroup groupB (fun g -> g.ts.stackByAppChoice.IsNone))
                  "A stacking-only edit missed the live group or affected its neighbour"
            applyPlan (DesktopPlan.make (rows automatic) (rows initial)) |> ignore
            check (onGroup made.Head (fun g -> g.ts.stackByAppChoice.IsNone && not g.ts.hasStacks))
                  "Saving an inherited stacking setting left an automatic stack"
            let state = {StackState.empty with choices=Map.ofList [Tab loose,InStack 344;Tab w3,InStack 344]
                                               styles=Map.ofList [ManualStack 344,StackDropdown]}
            let stacked = {initial with stackState=state}
            let plan = DesktopPlan.make (rows initial) (rows stacked)
            check (not plan.groups.Head.reorder && plan.groups.Head.stackChange.IsSome) "Stack-only edits reordered live windows"
            applyPlan plan |> ignore
            check (onGroup made.Head (fun g -> g.ts.stackGroups=[[Tab loose;Tab w3]] && g.ts.stackStyle(Tab loose)=Some StackDropdown))
                "A stack-only save missed the live strip or its local style"
            // A single save can exchange groups across pages. The native strips
            // keep their own tab state while Explorer changes the desktop IDs.
            let firstDesk,secondDesk = Guid.NewGuid(),Guid.NewGuid()
            let splitRow = {strip=Some groupA.hwnd;members=[w1;w4];origin=firstDesk;destination=secondDesk}
            let stackRow = {strip=Some made.Head.hwnd;members=[loose;w3];origin=secondDesk;destination=firstDesk}
            let snapshot = DesktopDraft.ofDesktop [GroupDraft.ofGroup groupA.hwnd splitRow.members Set.empty Single;stacked] []
            let initialDesks = Map.ofList [w1,firstDesk;w4,firstDesk;loose,secondDesk;w3,secondDesk]
            let mutable desks = initialDesks
            let desktopOf h = desks.TryFind h
            let shell =
                {available=set [secondDesk;firstDesk];location=desktopOf;eligible=(fun _ _ _ -> true)
                 move=(fun h _ target -> desks <- desks.Add(h,target); true)}
            let inventory =
                {desktops={visible=firstDesk;tabs=[firstDesk,"One";secondDesk,"Two"];locations=desks;movable=set (Map.keys desks)}
                 identities=initialDesks |> Map.map(fun h _ -> EditorDesktopInventory.identity h)}
            let splitState() = onGroup groupA (fun g -> g.layout,g.lorder.list,g.topWindow,PinnedTabs.contains w1)
            let stackState() = onGroup made.Head (fun g -> g.ts.stackGroups,g.ts.stackStyle(Tab loose),g.lorder.list,g.topWindow)
            let groups = Map.ofList [groupA.hwnd,groupA;made.Head.hwnd,made.Head]
            onGroup groupA (fun g -> g.setTabPinned(w1,true))
            try
                let splitBefore,stackBefore = splitState(),stackState()
                let mutable saved = None
                EditorDesktopTransfer.applyWith {reported=desktopOf;connect=(fun _ -> Some shell)} inventory groups
                    (snapshot,snapshot) [splitRow;stackRow] [] VirtualDesktop.forget (fun result -> saved <- Some result)
                pumpUntil "The two-way desktop save did not finish" (fun () -> saved.IsSome)
                check (saved=Some MovedToDesktop && suspended.Value=0 &&
                       desks=Map.ofList [w1,secondDesk;w4,secondDesk;loose,firstDesk;w3,firstDesk] &&
                       splitState()=splitBefore && stackState()=stackBefore)
                      "A desktop save lost a pin, split, stack, order or active tab"
            finally
                onGroup groupA (fun g -> g.setTabPinned(w1,false))
                for h in Map.keys initialDesks do VirtualDesktop.forget h
            let inlineEditor = GroupEditorForm(rows stacked,[],[],None,previews=false)
            let centre (r:Rectangle) = Point(r.X+r.Width/2,r.Y+r.Height/2)
            let head = centre inlineEditor.Layout.rows.Head.blocks.Head.bounds
            inlineEditor.MouseDown head
            inlineEditor.MouseUp head
            let members = inlineEditor.Layout.rows.Head.blocks.Head.items
            let second = centre (snd members.[1])
            inlineEditor.MouseDown (centre (snd members.[0]))
            inlineEditor.MouseMove second
            inlineEditor.MouseUp second
            check (order made.Head=[loose;w3]) "Dragging in the editor changed live windows before Save"
            let mutable submitted = None
            inlineEditor.Saved.Add(fun edit -> submitted <- Some edit)
            inlineEditor.Save()
            let saved,_ = submitted.Value.Resolve Map.empty
            applyPlan saved |> ignore
            check (order made.Head=[w3;loose] && onGroup made.Head (fun g ->
                g.ts.stackGroups=[[Tab w3;Tab loose]] && g.ts.stackStyle(Tab loose)=Some StackDropdown))
                "Saving member order failed to update the live stack or changed its display style"
            applyPlan (DesktopPlan.make (rows {stacked with tabs=[w3;loose]}) (rows initial)) |> ignore
            check (onGroup made.Head (fun g -> g.ts.stackGroups.IsEmpty)) "Unstack in the editor left a live stack behind"
            // Only one window of a dragged pair arrives. It joins as a tab, leaving the destination intact.
            let missing = IntPtr 0x5555
            let partial = {group=Some groupA.hwnd; tabs=[w1;w4;w2;missing]; joining=[w2;missing]; appArrivals=Set.empty
                           reorder=true; layout=Some(Split(pair w2 missing)); parkedLayouts=None; stackChange=None}
            let landed = applyPlan {detached=[];releaseManual=Map.empty;groups=[partial];closing=[]}
            check (landed.skipped=[missing] && order groupA=[w1;w4;w2] &&
                   onGroup groupA (fun g -> g.layouts |> List.map SplitView.paneOrder)=[[w1;w4]])
                  "A missing member of a dragged split cleared the destination split"
            // Save a move out of one split past another. The old pair must not pull its tab back.
            let first,second = pair w1 w4,pair w2 w3
            let both = {partial with tabs=[w1;w4;w2;w3]; joining=[w3]; layout=Some(Split first); parkedLayouts=Some [second]}
            applyPlan {detached=[];releaseManual=Map.empty;groups=[both];closing=[]} |> ignore
            let row = {GroupDraft.ofGroup groupA.hwnd both.tabs Set.empty (Split first) with others=[second]}
            check (onGroup groupA (fun g -> g.layouts.Length=2)) "The editor did not establish both splits"
            applyPlan (DesktopPlan.make (rows row) (rows (GroupDraft.moveTab w4 3 row))) |> ignore
            check (order groupA=[w1;w2;w3;w4] &&
                   onGroup groupA (fun g -> g.layouts |> List.map SplitView.paneOrder)=[[w2;w3]])
                  "The old split undid a tab move when the editor saved"
            // The automatic destination stays eligible for new windows, while a manual one stays manual.
            let snapshot (info:GroupInfo) = GroupDraft.ofGroup info.hwnd (order info) Set.empty GroupLayout.Single
            let start = DesktopDraft.ofDesktop [snapshot groupB; snapshot groupA; snapshot made.Head] []
            let app hwnd = if hwnd=w5 || hwnd=loose then "one" else "two"
            let regrouped = DesktopDraft.groupByApp app start
            let result = applyPlan (DesktopPlan.make start regrouped)
            check (result.moved=1 && onGroup groupB (fun g -> not g.isManual) && onGroup groupA (fun g -> g.isManual))
                  "Group by app promoted an automatic destination or cleared an existing manual group"
            // A window gone before Save is skipped, and no group is made for it alone.
            let skipped = ref None
            GroupEditorApply.run {detached=[];releaseManual=Map.empty;groups=[{group=None;tabs=[IntPtr 0x5555];joining=[IntPtr 0x5555];appArrivals=Set.empty;stackChange=None;reorder=false;layout=None;parkedLayouts=None}];closing=[IntPtr 0x5556]} (fun result -> skipped.Value <- Some result)
            pumpUntil "The plan for a window that is gone did not finish" (fun () -> skipped.Value.IsSome)
            let gone = skipped.Value.Value
            check (gone.made=0 && gone.skipped=[IntPtr 0x5555] && gone.moved=0 && gone.closed=0) (sprintf "A window gone was not skipped, or one gone from the bin counted as closed: %A" gone)
            // Nothing to do finishes at once.
            let nothing = ref None
            GroupEditorApply.run {detached=[];releaseManual=Map.empty;groups=[];closing=[]} (fun result -> nothing.Value <- Some result)
            check (nothing.Value.IsSome && nothing.Value.Value.moved=0) "An empty plan did not finish at once"
            // On the hidden desktop there is no Explorer to release proxy owners.
            // Make the source eligible to combine just as the first write succeeds.
            let source = desktopApi.createGroup(true) :?> GroupInfo
            let handles = transfers |> List.map(fun f -> f.Handle)
            for h in handles do (source :> IGroup).addWindow(h,false)
            pumpUntil "The transfer group did not settle" (fun () ->
                order source=handles && onGroup source (fun g -> g.isPlacementIdle))
            let one,two = handles.Head,List.last handles
            let staying = handles.[1..2]
            let target,other = Guid.NewGuid(),Guid.NewGuid()
            let mutable positions = handles |> List.map(fun h -> h,desk) |> Map.ofList
            let info =
                {desktops={visible=desk;tabs=[desk,"A";target,"B";other,"C"];locations=positions;movable=set handles}
                 identities=positions |> Map.map(fun h _ -> EditorDesktopInventory.identity h)}
            let before = DesktopDraft.ofDesktop [snapshot source] []
            let first,pages = EditorPages.split info.desktops before
            let next,pages = EditorPages.transferTab before one target first pages
            let rest,pages = EditorPages.transferTab before two other next pages
            let after = EditorPages.combine rest pages
            let location h = positions.TryFind h
            let shell =
                {available=set [desk;target;other];location=location;eligible=(fun _ _ _ -> true)
                 move=(fun h _ toDesk -> positions <- positions.Add(h,toDesk); combine.Set(); true)}
            let mutable result = None
            EditorDesktopTransfer.applyWith {reported=location;connect=(fun _ -> Some shell)} info (Map.ofList [source.hwnd,source])
                (before,after) pages.moves handles VirtualDesktop.forget (fun finished -> result <- Some finished)
            pumpUntil "A multi-destination tab move did not finish" (fun () -> result.IsSome)
            check (result=Some MovedToDesktop && suspended.Value=0 && positions=info.desktops.locations.Add(one,target).Add(two,other) &&
                   not (List.exists TaskbarProxies.ownsWindow handles))
                  "A source re-adopted a departing window or a single-tab move affected another tab"
            let saved = applyPlan (DesktopPlan.make before after)
            check (saved.joined=set [one;two] && saved.movedIncluding (set [one;two])=2 && saved.made=2 && saved.skipped.IsEmpty)
                  "A tab that changed both desktop and group was missed or counted twice"
            pumpUntil "The remaining windows did not recombine" (fun () ->
                order source=staying && List.forall TaskbarProxies.ownsWindow staying)
            for h in [one;two] do
                check (not(TaskbarProxies.ownsWindow h) &&
                       desktopApi.groups.any(fun g -> g.windows.list=[h] && (g :?> GroupInfo).group.isManual))
                      "A transferred tab did not end up in its own group"
            // The two singleton strips have no Explorer-owned taskbar buttons.
            // Merge them across desktops, then send their edited row elsewhere.
            let singleton h = desktopApi.groups.list |> List.find(fun g -> g.windows.list=[h]) :?> GroupInfo
            let destination,incoming = singleton two,singleton one
            let info = {info with desktops={info.desktops with visible=other;locations=positions}}
            let before = DesktopDraft.ofDesktop [snapshot destination;snapshot incoming] []
            let local,pages = EditorPages.split info.desktops before
            let remote,pages = EditorPages.select target local pages
            let remote,pages = EditorPages.transferTab before one other remote pages
            let local,pages = EditorPages.select other remote pages
            let combined = DesktopDraft.moveToGroup one 0 None local
            let rest,pages = EditorPages.transfer 0 desk combined pages
            let after = EditorPages.combine rest pages
            let owners = Map.ofList [destination.hwnd,destination;incoming.hwnd,incoming]
            let send connection =
                let mutable outcome = None
                EditorDesktopTransfer.applyWith {reported=location;connect=(fun _ -> Some connection)}
                    info owners (before,after) pages.moves handles VirtualDesktop.forget (fun value -> outcome <- Some value)
                pumpUntil "An edited row did not finish moving" (fun () -> outcome.IsSome)
                outcome.Value
            let writes = ResizeArray<IntPtr * Guid * Guid>()
            let refuse h src dst =
                writes.Add(h,src,dst)
                h<>one && shell.move h src dst
            check (send {shell with move=refuse}=DesktopMoveFailed && positions=info.desktops.locations && suspended.Value=0 &&
                   List.ofSeq writes=[two,other,desk;one,target,desk;two,desk,other])
                  "A late refusal left part of the edited row on another desktop"
            check (send shell=MovedToDesktop && suspended.Value=0 && handles |> List.forall(fun h -> location h=Some desk))
                  "Saving the merged draft used the wrong desktop or moved only part of the group"
            let applied = applyPlan (DesktopPlan.make before after)
            check (applied.skipped.IsEmpty && applied.joined=set [one] && order destination=[two;one] && order source=staying)
                  "The verified destination lost a window while applying the membership change"
            printfn "PASS: edited rows across live owners, rollback, retry and save."
            for h in handles do VirtualDesktop.forget h
            printfn "PASS: individual desktop moves, taskbar ownership, handoff and remaining membership."
            // Drive the same live handoff with a rejected draft. A late validation
            // failure or a refused rollback must leave one desktop per strip.
            let checkRecovery partial closeSibling (forms:Form list) =
                combine.Reset()
                let source = desktopApi.createGroup(true) :?> GroupInfo
                let handles = forms |> List.map(fun f -> f.Handle)
                let first,last = handles.Head,List.last handles
                for h in handles do (source :> IGroup).addWindow(h,false)
                pumpUntil "Recovery fixture did not settle" (fun () ->
                    order source=handles && onGroup source (fun g -> g.isPlacementIdle))
                let mutable positions = handles |> List.map(fun h -> h,desk) |> Map.ofList
                let data =
                    {desktops={visible=desk;tabs=[desk,"A";target,"B";other,"C"];locations=positions;movable=set handles}
                     identities=positions |> Map.map(fun h _ -> EditorDesktopInventory.identity h)}
                let before = DesktopDraft.ofDesktop [snapshot source] []
                let home,pages = EditorPages.split data.desktops before
                let home,pages = EditorPages.transferTab before first target home pages
                let home,pages = EditorPages.transferTab before last other home pages
                let rejected = EditorPages.combine (DesktopDraft.moveToClosing handles.[2] home) pages
                let mutable writes = 0
                let move h _ destination =
                    writes <- writes+1
                    if partial && writes>1 then false else
                    positions <- positions.Add(h,destination)
                    combine.Set()
                    true
                let read h = positions.TryFind h
                let ui = InvokerService.invoker
                use closed = new ManualResetEventSlim()
                let reported h =
                    if partial || writes=0 || h<>handles.[1] then read h else
                    if closeSibling && not closed.IsSet then
                        ui.asyncInvoke(fun () ->
                            (source :> IGroup).removeWindow h
                            source.invokeGroup(fun () -> ui.asyncInvoke(fun () ->
                                forms.[1].Dispose()
                                closed.Set())))
                        closed.Wait(3000) |> ignore
                    None
                let shell = {available=set [desk;target;other];location=read;eligible=(fun _ _ _ -> true);move=move}
                let mutable result = None
                EditorDesktopTransfer.applyWith {reported=reported;connect=(fun _ -> Some shell)} data (Map.ofList [source.hwnd,source])
                    (before,rejected) pages.moves handles VirtualDesktop.forget (fun value -> result <- Some value)
                pumpUntil "Recovery never resumed monitoring" (fun () -> result.IsSome)
                let survivors = if closeSibling then List.removeAt 1 handles else handles
                let remaining = survivors |> List.filter(fun h -> positions.[h]=desk)
                let missing = if partial then last else handles.[1]
                check (result=Some(DesktopMoveIncomplete (set [missing])) && writes=(if partial then 3 else 2) &&
                       suspended.Value=0 && not source.isMovingDesktop && order source=remaining &&
                       closed.IsSet=closeSibling && List.forall WinUserApi.IsWindow survivors)
                      "Recovery replayed a write, applied Close or left the source spanning desktops"
                pumpUntil "An abandoned draft kept the source's taskbar buttons separate" (fun () ->
                    remaining |> List.forall(fun h -> TaskbarProxies.ownsWindow h=(remaining.Length>1)))
                let owners = desktopApi.groups.list |> List.filter(fun g -> g.windows.list |> List.exists positions.ContainsKey)
                let rows = owners |> List.map(fun g -> snapshot (g :?> GroupInfo))
                let reopened,pages = EditorPages.split {data.desktops with locations=positions} (DesktopDraft.ofDesktop rows [])
                check (reopened.groups.Head.tabs=remaining && pages.sources.Count=survivors.Length &&
                       pages.others.[other].groups.Head.tabs=[last] &&
                       (if partial then pages.others.[target].groups.IsEmpty else pages.others.[target].groups.Head.tabs=[first]) &&
                       rows |> List.collect(fun row -> row.tabs) |> List.sort = List.sort survivors)
                      "Reopening after an incomplete save lost, duplicated or stranded a desktop tab"
                for h in handles do VirtualDesktop.forget h
            checkRecovery false false recovery.[0..3]
            checkRecovery true false recovery.[4..7]
            checkRecovery false true recovery.[8..11]
            printfn "PASS: desktop membership recovery after late validation failure and partial rollback."
            printfn "PASS: group editor model, plan and apply pipeline."
        finally
            for group in desktopApi.groups.list do group.destroy()
            pumpUntil "Groups did not exit" (fun () -> desktop.retainedGroupCount=0)
            for form in forms@transfers@recovery do form.Dispose()
    finally Environment.CurrentDirectory <- previousDirectory

TestInit.run main
