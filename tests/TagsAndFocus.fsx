#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Collections.Generic
open System.Drawing
open System.IO
open System.Threading
open System.Windows.Forms
open Bemo
open Bemo.Json

let check condition message = if not condition then failwith message
let wait message test =
    let clock = Diagnostics.Stopwatch.StartNew()
    let limit = if TestInit.isCoverage then 30000L else 10000L
    let mutable satisfied = test()
    while not satisfied && clock.ElapsedMilliseconds<limit do
        Application.DoEvents()
        Thread.Sleep 8
        satisfied <- test()
    check satisfied message

let focusPlacement() =
    let corner = FocusPlacement.bottomRight
    let read text = FocusPlacement.read (JObject.Parse text)
    for text in ["""{}""";"""{"focusBarPosition":5}""";"""{"focusBarPosition":{"monitor":"test","x":-1,"y":8000}}"""] do
        check (read text=corner) "Invalid bar coordinates must fall back to the bottom right"
    for dpi in [96;120;144;192] do
        let scale = Dpi.scaleAt dpi
        let work = Rectangle(-2048,-425,2020,1152)
        let bar = Size(scale 380,scale 30+2*FocusPlacement.handleHeight scale)
        let handle = FocusPlacement.handleSize scale
        check (handle=Size(scale 76,scale 10)) "The compact focus handle changed size"
        let menu = Size(scale 185,scale 30)
        for x in [work.Left;work.Left+750;work.Right-1] do
            for y in [work.Top;work.Top+350;work.Bottom-1] do
                let click = Point(x,y)
                let popup = Rectangle(FocusPlacement.beside work click menu (scale 6),menu)
                check (work.Contains popup && not (popup.Contains click) &&
                       min (abs (x-popup.Left)) (abs (x-popup.Right))=scale 6 &&
                       min (abs (y-popup.Top)) (abs (y-popup.Bottom))=scale 6)
                    "The exit option covered the next click or escaped the clicked monitor"
        let locate = FocusPlacement.locations work scale bar handle
        let top,small = locate corner
        check (top.X+bar.Width=work.Right-scale 12 && small.X+handle.Width=work.Right-scale 12 &&
               small.Y+handle.Height=work.Bottom && top.Y+bar.Height=work.Bottom)
            "Both focus controls must meet the lower edge of the work area"
        for sourceDpi in [96;120;144;192] do
            let source = FocusPlacement.handleSize (Dpi.scaleAt sourceDpi)
            let grab = Point(source.Width/4,source.Height/2)
            for offset in [Point(-10000,-10000);Point(230,182);Point(10000,10000)] do
                let pointer = Point(work.X+offset.X,work.Y+offset.Y)
                let saved = FocusPlacement.drop "other" work scale source grab pointer
                let json = JObject()
                FocusPlacement.write json saved
                check (read (json.ToString())=saved) "A saved bar position did not round trip"
                let a,b = locate saved
                let large,small = Rectangle(a,bar),Rectangle(b,handle)
                check (work.Contains large && large.Contains small && (large.Bottom=small.Bottom || large.Top=small.Top))
                    "The small handle must stay attached to an edge of the expanded bar"
                let frame = FocusPlacement.reveal large small
                let mid = frame 0.5
                check (frame 0.0=small && frame 1.0=large && large.Contains mid && mid.Contains small &&
                       mid.Height>small.Height && mid.Height<large.Height)
                    "A transition left the working area or jumped to its endpoint"
                if offset.X=230 then
                    let x = float (pointer.X-b.X) / float handle.Width
                    let y = float (pointer.Y-b.Y) / float handle.Height
                    check (abs(x-float grab.X/float source.Width)*float handle.Width<=0.51 &&
                           abs(y-float grab.Y/float source.Height)*float handle.Height<=0.51)
                        "Changing scale moved the handle away from the original grab point"
                let popup = Size(scale 264,scale 98)
                let at = FocusPlacement.menu work large large popup (scale 6)
                let bounds = Rectangle(at,popup)
                check (work.Contains bounds && not(bounds.IntersectsWith large)) "A timer menu escaped the monitor or covered the controls"

let focusTiming() =
    let mutable time = 7300L
    let notices = ResizeArray<string * string>()
    use timer = new FocusTimer(now=(fun () -> time),notify=(fun title body -> notices.Add(title,body)))
    let advance ms =
        time <- time+ms
        timer.Refresh()
    let expect phase text paused =
        check (timer.Reading |> Option.exists(fun t -> t.phase=phase && t.Text=text && t.paused=paused))
            (sprintf "Expected %A %s, paused %b, saw %A" phase text paused timer.Reading)
    for invalid in ["";"0";"-1";"2.5";"1441";"999999999999";"1h"] do
        check ((FocusTimer.Minutes invalid).IsNone) ("Accepted an invalid duration "+invalid)
    check (FocusTimer.Minutes " 1 "=Some 1 && FocusTimer.Minutes "1440"=Some 1440) "Timer bounds"
    timer.Start 2
    check (timer.Reading.Value.Progress=0.0) "A countdown did not start empty"
    advance 60000L
    check (timer.Reading.Value.Progress=0.5) "The progress bar lost the chosen duration"
    timer.Pause()
    advance 60000L
    check (timer.Reading.Value.Progress=0.5) "Paused progress changed"
    timer.Resume()
    advance 30000L
    check (timer.Reading.Value.Progress=0.75) "Resuming restarted progress"
    timer.Start 1440
    expect FocusPhase.Countdown "24:00:00" false
    timer.Start 1
    advance 1525L
    timer.Pause()
    advance 300000L
    expect FocusPhase.Countdown "00:59" true
    timer.Resume()
    advance 58474L
    expect FocusPhase.Countdown "00:01" false
    advance 1L
    advance 1000L
    check (timer.Reading.IsNone && notices.Count=1) "Countdown did not end and notify exactly once"
    timer.Pomodoro()
    expect FocusPhase.Work "25:00" false
    advance 1502500L
    expect FocusPhase.Break "04:58" false
    check (timer.Reading.Value.Progress>0.0 && timer.Reading.Value.Progress<0.01 && timer.Reading.Value.duration=300)
        "The break inherited the work interval's progress"
    check (notices.Count=2 && snd notices.[1]=tr Strings.FocusTimer.takeBreak) "Missing break reminder"
    advance 297500L
    check (timer.Reading.IsNone && notices.Count=3) "Pomodoro should stop after one break"
    timer.Pomodoro()
    advance 2400000L
    check (timer.Reading.IsNone && notices.Count=4) "A late tick replayed missed breaks"
    timer.Start 1
    timer.Stop()
    advance 70000L
    check (timer.Reading.IsNone && notices.Count=4) "A cancelled timer raised a reminder"

let model() =
    let code = SettingsShortcut.encodeWithWin (Keys.Control ||| Keys.F9) true
    let first = {WindowTags.create "Project A" WindowTags.empty with cycleKey=code}
    let state = WindowTags.update first WindowTags.empty
    let focusKey = SettingsShortcut.encode(Keys.Control ||| Keys.Alt ||| Keys.F)
    let peekKey = SettingsShortcut.encode(Keys.Control ||| Keys.Alt ||| Keys.Space)
    let addKey = SettingsShortcut.encode(Keys.Control ||| Keys.Alt ||| Keys.Shift ||| Keys.F)
    for id,expected in ["focus-mode",focusKey; "peek-focus",peekKey; "add-to-focus",addKey] do
        check (SettingsCatalog.shortcutDefault id=expected && SettingsCatalog.inSettingsWindow (SettingsCatalog.find id))
            ("Missing focus shortcut "+id)
    let prior = JObject.Parse(sprintf """{"hotKeys":{"searchTabs":%d}}""" peekKey)
    let taken = WindowTags.update {first with cycleKey=addKey} state
    check (FocusShortcuts.suppressedDefaults prior taken=set ["peek-focus";"add-to-focus"])
        "A new focus shortcut shadowed an existing shortcut"
    let mutable down = set [int Keys.ControlKey;int Keys.RWin;int Keys.F9]
    let held = FocusPeek.held (fun key -> down.Contains key) code
    check (held()) "A remapped peek did not accept the right Windows key"
    down <- down.Remove (int Keys.ControlKey)
    check (not (held())) "Releasing a modifier left peek active"
    let second = {WindowTags.create "测试" state with rules=[TitleContains "Readme";TagApplication "calc.exe";PathContains @"\tools\";TagDocument("edit.exe","design")]}
    let state = WindowTags.update second state
    let identity = 1,1234L,9L
    let pinned = WindowTags.set first.tagId true 1n identity state |> WindowTags.set second.tagId true 1n identity
    let both = WindowTags.forWindow pinned 1n (fun () -> "","")
    check (both=[first;second]) "More than one tag must be kept on a window"
    check (WindowTags.byName "project A" state=Some first) "Tag names should ignore case"
    for input in ["#";" ";String('a',49);"a#b";"a\nb";"a\"b"] do
        check ((WindowTags.name input).IsNone) "Invalid tag name accepted"
    check (WindowTags.name "  #测试  "=Some "测试") "Trimmed tag name"
    let automatic = WindowTags.forWindow state 2n
    for path,title in [@"C:\a\Calc.EXE","";@"E:\Tools\custom.exe","";"","README.md";"edit.exe","Design"] do
        check (automatic (fun () -> path,title)=[second]) "Tag rule did not match"
    check (automatic (fun () -> "edit.exe","design 2")=[]) "Document rules matched a different window"
    let excluded = WindowTags.set second.tagId false 1n identity pinned
    check (WindowTags.forWindow excluded 1n (fun () -> "","readme")=[first]) "Explicit removal must override a rule"
    let root = JObject()
    let rename = WindowTags.update {first with tagName="Work"} excluded
    WindowTags.write rename root
    let restored = WindowTags.read (fun _ -> Some identity) (JObject.Parse(root.ToString()))
    check (restored=rename) "Tag IDs, colors, rules, assignments and shortcut did not round-trip"
    let afterReset clear = WindowTags.read (fun _ -> Some identity) (SettingsCatalog.resetRoot root clear true)
    check (afterReset false=rename && afterReset true=WindowTags.empty) "Tag rules and membership ignored the reset choice"
    check (Strings.General.resetMessage.en.Contains("all tags") && Strings.General.resetMessage.en.Contains("window assignments"))
        "Clearing app rules no longer warns that tags and their assignments are deleted"
    let document = TagDocument("editor.exe"," Report "+String('x',1025)+" ")
    let saved = JObject()
    WindowTags.write (WindowTags.update {first with rules=[document]} WindowTags.empty) saved
    let read = WindowTags.read (fun _ -> None) (JObject.Parse(saved.ToString()))
    check (read.tags.Head.rules=[document]) "Reload trimmed a document's exact title"
    let common = String('p',255)
    use a = new Form(Text=common+"-A")
    use b = new Form(Text=common+"-B")
    let _,left = WindowTags.details a.Handle
    let _,right = WindowTags.details b.Handle
    check (WindowTags.matches "editor.exe" right (TitleContains "-B") &&
           not (WindowTags.matches "editor.exe" right (TagDocument("editor.exe",left))))
        "A shared display prefix hid the distinguishing part of a document title"
    check (WindowTags.validKey code) "A valid Windows-key shortcut was rejected"
    for code in [0;-1;0x2000;int Keys.F; SettingsShortcut.encode(Keys.Alt ||| Keys.Enter); SettingsShortcut.encode(Keys.Control ||| Keys.Menu)] do
        check (not(WindowTags.validKey code)) (sprintf "Unsafe tag shortcut %d" code)
    let replaced = WindowTags.read (fun _ -> Some(1,1234L,10L)) root
    check (replaced.bindings.IsEmpty && replaced.tags=rename.tags) "A reused HWND inherited tags"
    let removed = WindowTags.remove first.tagId restored |> WindowTags.remove second.tagId
    check (removed=WindowTags.empty) "Deleting tags kept stale window references"
    let malformed = JObject.Parse("""{"windowTags":[null,{},{"id":"junk","name":"wrong"}],"windowTagBindings":[{}]}""")
    check (WindowTags.read (fun _ -> None) malformed=WindowTags.empty) "Corrupt tag records were accepted"
    check (TagSearch.parse state "mail #1"=TagSearch.Ordinary) "A literal hash in a title turned on tag filtering"
    check (TagSearch.parse state "#"=TagSearch.Browse "") "Bare hash did not browse tags"
    check (TagSearch.parse state "#Pro"=TagSearch.Browse "Pro") "Partial tag name"
    check (TagSearch.parse state "#\"Project A\" #测试 editor"=TagSearch.Filter(set [first.tagId;second.tagId],"editor")) "Quoted tags and intersection"
    let order,next = WindowTags.cycle [] 1n [1n;2n;3n]
    check (next=Some 2n) "First cycle did not move"
    let order,next = WindowTags.cycle order 2n [2n;1n;3n]
    check (next=Some 3n) "Changing recency trapped the cycle between two windows"
    let _,next = WindowTags.cycle order 3n [3n;1n]
    check (next=Some 1n) "A closed window blocked wraparound"

let focusTransitions() =
    let minimized = Dictionary<IntPtr,bool>()
    let stamps = Dictionary<IntPtr,int64>()
    let mutable groups = [[1n;2n];[3n];[4n];[5n];[6n]]
    for hwnd in List.concat groups do
        minimized.[hwnd] <- hwnd=4n
        stamps.[hwnd] <- int64 hwnd
    let presented = ResizeArray<_>()
    let mutable activations = 0
    let changed = ResizeArray<_>()
    let frames _ =
        [for windows in groups do
            yield { handles=windows; minimized=minimized.[windows.Head]; mayHide=windows.Head<>5n
                    change=fun value ->
                        changed.Add(windows,value)
                        for hwnd in windows do minimized.[hwnd] <- value
                    restoreOnExit=fun _ -> failwith "Unexpected application shutdown"
                    present=fun active hwnd ->
                        if active then activations <- activations+1
                        presented.Add hwnd }]
    let mutable shade = 0
    let show order = shade <- if Option.isSome order then 1 else 0
    use focus = new FocusMode(frames,(fun hwnd -> Some stamps.[hwnd]),(fun hwnd -> stamps.[hwnd]),show)
    check (not(focus.Start([99n],false,true)) && changed.Count=0 && not focus.Active) "Empty focus minimized the desktop"
    check (focus.Start([2n],false,true)) "Could not start focus"
    check (not minimized.[1n] && not minimized.[2n] && minimized.[3n] && minimized.[4n] && not minimized.[5n]) "Split siblings, minimized windows or topmost windows were disturbed"
    check (presented |> Seq.toList=[2n]) "The wrong matching tab was raised"
    check (focus.Start([3n],true,true) && not minimized.[3n] && not minimized.[1n]) "Extending focus replaced it"
    check (focus.Start([4n],false,true) && not minimized.[4n] && minimized.[1n]) "Switching focus failed"
    stamps.[6n] <- 12L
    focus.Stop()
    check (not minimized.[1n] && not minimized.[3n] && minimized.[4n] && minimized.[6n]) "Exit restored an original minimize or reused HWND"
    let startGroup hwnd extend =
        let snapshot = frames None
        let members = FocusDesktop.group hwnd snapshot
        focus.Start(members,extend,false,snapshot=snapshot,source=FocusGroup hwnd)
    let before = activations
    check (focus.Start([2n;1n],true,false,activate=false) && focus.Start([3n],true,false,activate=false))
        "Selecting groups from the menu failed"
    check (focus.GroupSources.[set [1n;2n]]=FocusGroup 2n && focus.GroupSources.Count=2)
        "The selected tab changed the group's checkmark"
    focus.Remove(FocusGroup 2n,activate=false)
    check (focus.Targets=[3n] && shade=1 && activations=before) "A live group choice took focus away from the menu"
    focus.Remove(FocusGroup 3n,activate=false)
    check (not focus.Active && shade=0) "Unchecking the last group left the mask up"
    check (startGroup 3n false && focus.Targets=[3n]) "An independent window focused unrelated windows"
    focus.Closed 3n
    check (not focus.Active && shade=0) "Closing a focused independent window left the mask up"
    check (startGroup 2n false && presented.[presented.Count-1]=2n && focus.Targets=[2n;1n])
        "Group focus did not present the clicked tab or include its sibling"
    check (startGroup 1n true && focus.Parts.Length=1 && presented.[presented.Count-1]=1n)
        "Focusing a sibling duplicated its group"
    focus.Closed 1n
    check (focus.Active && shade=1 && focus.Targets=[2n]) "Group focus lost a surviving tab"
    focus.Closed 2n
    check (not focus.Active && shade=0) "The mask outlived the original group"
    check (focus.Start([1n;3n],false,false) && shade=1 && not minimized.[2n]) "Dim focus changed minimize state"
    focus.Closed 1n
    check (focus.Active && shade=1) "Closing one focused window stopped the rest"
    focus.Closed 3n
    check (not focus.Active && shade=0) "Closing the final target kept the shade"
    minimized.[6n] <- false
    changed.Clear()
    let project = FocusTag "project"
    let other = FocusTag "other"
    // A fresh group selection can cover two old strips or just one side of a split.
    let original = groups
    check (startGroup 1n false && startGroup 3n true && focus.Start([1n;5n],true,false,source=project))
        "Could not prepare overlapping tag and group selections"
    groups <- [[1n;2n;3n];[4n];[5n];[6n]]
    check (startGroup 1n true && focus.Parts.Length=2 &&
           focus.GroupSources=Map.ofList [set [1n;2n;3n],FocusGroup 1n])
        "Selecting a merged group left duplicate focus chips"
    groups <- original
    check (startGroup 1n true && focus.Parts.Length=3 && focus.GroupSources.[set [3n]]=FocusGroup 3n)
        "Selecting one side of a split lost the other side's independent remove action"
    focus.Remove(FocusGroup 1n,activate=false)
    check (set focus.Targets=set [1n;3n;5n] && focus.Parts.Length=2)
        "Removing the reselected group also removed the overlapping tag or the detached tab"
    focus.Remove project
    check (focus.Targets=[3n]) "The detached tab still shared the old group's removal key"
    focus.Stop()
    check (focus.Start([1n;3n],false,false,source=project)) "Mask did not start"
    focus.Start([3n;6n],true,false,source=other) |> ignore
    focus.Start([3n;6n],true,false,source=other) |> ignore
    check (focus.Parts.Length=2 && changed.Count=0) "Overlapping mask selections changed background windows or duplicated a chip"
    focus.Remove project
    check (focus.Active && focus.Masked && Set.ofList focus.Targets=set [3n;6n]) "Removing one source dropped the other source's members"
    focus.Remove other
    check (not focus.Active && shade=0 && changed.Count=0) "Removing the last source did not release the mask"
    check (focus.Start([1n],false,true) && minimized.[3n]) "Could not start a new session"
    focus.Minimized 3n
    minimized.[3n] <- false
    focus.Foreground 3n
    minimized.[3n] <- true
    focus.Stop()
    check minimized.[3n] "Exit undid a later user minimize"
    minimized.[3n] <- false
    focus.Start([1n],false,true) |> ignore
    focus.Foreground 3n
    focus.Stop()
    check (not minimized.[3n]) "An earlier activation discarded the pending restore"
    focus.Start([1n],false,true) |> ignore
    groups <- [[1n;2n;3n];[4n];[5n];[6n]]
    changed.Clear()
    focus.Stop()
    check (not(changed |> Seq.exists(fun (handles,_) -> List.contains 1n handles))) "Exit touched a newly regrouped window"

let closedTagMember() =
    for minimize in [true;false] do
        let mutable groups = [[1n;2n];[3n];[4n]]
        let mutable minimized = Set.empty
        let mutable mask = None
        let frames _ =
            [ for group in groups ->
                { handles=group; minimized=Set.contains group.Head minimized; mayHide=true
                  change=fun value ->
                      for h in group do minimized <- if value then Set.add h minimized else Set.remove h minimized
                  restoreOnExit=ignore; present=fun _ _ -> () } ]
        use focus = new FocusMode(frames,(int64 >> Some),int64,fun order -> mask <- order)
        check (focus.Start([1n;3n],false,minimize,source=FocusTag "project")) "Could not focus tag"
        groups <- [[2n];[3n];[4n];[5n]]
        focus.Closed 1n
        check (focus.Targets=[3n]) "Closing one tagged tab lost the other target"
        if minimize then
            check (minimized=set [2n;4n]) "An untagged sibling stayed up or a newly opened window was minimized"
        else
            check (mask.Value.selected=set [3n] && mask.Value.others.Contains 2n) "Mask retained an untagged sibling"
        focus.Stop()
        check (minimized.IsEmpty && mask.IsNone) "Closing a tagged tab left changes after focus ended"

/// The last focus selection wins even when no earlier native request has settled.
let pendingTransitions() =
    let queue = ResizeArray<bool>()
    let exits = ResizeArray<bool>()
    let frames _ =
        [ for hwnd in [11n;12n] ->
            { handles=[hwnd]; minimized=false; mayHide=true
              change=fun minimized -> if hwnd=12n then queue.Add minimized
              restoreOnExit=fun minimized -> if hwnd=12n then exits.Add minimized
              present=fun _ _ -> () } ]
    use focus = new FocusMode(frames,(int64 >> Some),int64,(fun order -> if order.IsSome then failwith "unexpected shade"))
    focus.Start([11n],false,true) |> ignore
    focus.Start([12n],true,true) |> ignore
    focus.Start([11n],false,true) |> ignore
    focus.Stop()
    check (List.ofSeq queue=[true;false;true;false]) "A pending minimize or restore outlived the focus session"
    focus.Start([11n],false,true) |> ignore
    focus.Stop(shutdown=true)
    check (List.ofSeq exits=[false] && queue.Count=5) "Shutdown queued a restore that group destruction can cancel"

[<Runtime.InteropServices.DllImport("user32.dll")>]
extern IntPtr GetThreadDesktop(int threadId)
[<Runtime.InteropServices.DllImport("user32.dll",CharSet=Runtime.InteropServices.CharSet.Unicode)>]
extern bool GetUserObjectInformation(IntPtr handle,int index,Text.StringBuilder name,int size,int& needed)

/// The native case is allowed to minimize only the runner's isolated windows.
let onHiddenDesktop() =
    let name = Text.StringBuilder(256)
    let mutable needed = 0
    let desktop = GetThreadDesktop(WinBaseApi.GetCurrentThreadId())
    GetUserObjectInformation(desktop,2,name,512,&needed) && name.ToString().StartsWith("WindowTabsTests-",StringComparison.Ordinal)

let fixture() =
    let forms =
        [for i in 1..5 ->
            new Form(Text=sprintf "Tag fixture %d" i,StartPosition=FormStartPosition.Manual,
                     Location=Point(30+i*22,30+i*28),Size=Size(420,280))]
    try
        for form in forms do form.Show()
        let clock = Diagnostics.Stopwatch.StartNew()
        while List.exists(fun (form:Form) -> not form.IsDisposed) forms && clock.ElapsedMilliseconds<100000L do
            Application.DoEvents()
            Thread.Sleep 10
    finally for form in forms do form.Dispose()

let checkScopeIndicator active (item:ToolStripMenuItem) =
    check (item.Checked=active && not (isNull item.Image)) "The scope indicator did not reflect its selection"
    let image = item.Image :?> Bitmap
    let blank = seq {for x in 0..image.Width-1 do for y in 0..image.Height-1 -> image.GetPixel(x,y).A} |> Seq.forall ((=) 0uy)
    check (image.Size=Size(Dpi.scale 16,Dpi.scale 16) && (if active then image.GetPixel(image.Width/2,image.Height/2).A=255uy else blank))
        "Only a restricted scope should show a dot in the menu gutter"

/// Scope items reserve space for bold text even when they paint a regular label.
let paintedBold (item:ToolStripMenuItem) =
    use canvas = new Bitmap(max 1 item.Width,max 1 item.Height)
    use g = Graphics.FromImage canvas
    let e = new ToolStripItemTextRenderEventArgs(g,item,item.Text,item.ContentRectangle,item.ForeColor,item.Font,TextFormatFlags.SingleLine)
    item.Owner.Renderer.DrawItemText(e)
    e.TextFont.Bold

/// Drive a real switcher, including its menu-to-picker transition, on the test desktop.
let switcherMembership (api:ISettings) (service:IWindowTags) (controller:unit -> TaskSwitcher option)
                       (review:WindowTag) b c d =
    let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
    let active() =
        controller() |> Option.bind(fun switcher ->
            (typeof<TaskSwitcher>.GetField("switcherCell",flags).GetValue(switcher) :?> Cell<TaskSwitchAction option>).value)
    let current() = (active()).Value
    let view action = typeof<TaskSwitchAction>.GetField("form",flags).GetValue(action) :?> ITaskSwitchView
    let bar action = (typeof<TaskSwitchAction>.GetProperty("TagBar",flags).GetValue(action) :?> SwitchTagBar option).Value
    let index action hwnd =
        let field = typeof<TaskSwitchAction>.GetFields(flags) |> Array.find(fun info -> info.Name.StartsWith("windows@"))
        let items = field.GetValue(action) :?> List2<TaskWindowItem>
        items.list |> List.findIndex(fun (TaskWindowItem(handle,_)) -> handle=hwnd)
    let render name action =
        let ui = view action
        let host = ui.inputControl.FindForm()
        use frame =
            match ui with
            | :? TaskSwitchIconView as icons -> icons.Render()
            | :? TaskSwitchWheelView as wheel -> wheel.Render()
            | _ ->
                let image = new Bitmap(host.Width,host.Height)
                host.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image
        frame.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","switch-members-"+name+".png"))
    let mouse (target:Control) button (at:Point) =
        let args = MouseEventArgs(button,1,at.X,at.Y,0)
        for event in ["OnMouseDown";"OnMouseClick";"OnMouseUp"] do
            if not target.IsDisposed then typeof<Control>.GetMethod(event,flags).Invoke(target,[|box args|]) |> ignore
    let clickWindow button hwnd =
        let action = current()
        let i = index action hwnd
        let ui = view action
        let where =
            match ui with
            | :? TaskSwitchIconView as icons ->
                seq { for y in 5..10..icons.Size.Height do
                          for x in 5..10..icons.Size.Width do yield Point(x,y) }
                |> Seq.find(fun p -> icons.IndexAt p=Some i && not ((bar action).Hit p))
            | :? TaskSwitchWheelView as wheel ->
                let slot = wheel.Layout.slots |> Array.find(fun slot -> slot.index=i)
                SwitchWheel.point wheel.Layout slot.angle wheel.Layout.radius
            | _ ->
                let list = ui.inputControl :?> SettingsTreeList
                let row = list.Roots.[i]
                check (unbox<IntPtr> row.Tag=hwnd) "List and switcher window order differ"
                let rect = (list.RowBounds row).Value
                Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2)
        mouse ui.inputControl button where
    let headerTarget() =
        let popup = current()
        let ui,button = view popup,bar popup
        let control =
            match ui.inputControl with
            | :? SettingsTreeList as list ->
                list.FindForm().Controls |> Seq.cast<Control> |> Seq.find(fun child -> child.AccessibleName=button.Caption)
            | other -> other
        let bounds = button.Bounds
        check (bounds.Width>0 && control.ClientRectangle.Contains bounds) "Switcher scope outside its hit area"
        control,button,Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2)
    let header() =
        let control,button,point = headerTarget()
        mouse control MouseButtons.Left point
        check (button.Menu |> Option.exists(fun m -> m.Visible)) ("Header did not open a menu for "+control.GetType().Name)
        check (button.Menu.Value.Items.Count>0) "Empty Alt+Tab tag menu"
    let menu() =
        let button = bar (current())
        wait "Tag menu did not open" (fun () -> button.Menu |> Option.exists(fun m -> m.Visible))
        button.Menu.Value
    let renderMenu name (popup:ThemedContextMenu) =
        use frame = new Bitmap(popup.Width,popup.Height)
        popup.DrawToBitmap(frame,Rectangle(Point.Empty,frame.Size))
        frame.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","switch-members-"+name+".png"))
    let choose caption =
        let popup = menu()
        let entry = popup.Items |> Seq.cast<ToolStripItem> |> Seq.find(fun item -> item.Text=caption)
        entry.PerformClick()
        if popup.Visible then popup.Close(ToolStripDropDownCloseReason.ItemClicked)
    let entry caption =
        (menu()).Items |> Seq.cast<ToolStripItem> |> Seq.find(fun row -> row.Text=caption) :?> ToolStripMenuItem
    let hasReview hwnd = WindowTags.onWindow service.Snapshot hwnd |> List.contains review
    let key message vk flags =
        let switcher = (controller()).Value
        KeyboardHooks.synchronize(fun () -> switcher.Handle(message,KBDLLHOOKSTRUCT(vkCode=int vk,flags=flags)))
    let alt,up = LlKeyboardHookFlags.LLKHF_ALTDOWN,LlKeyboardHookFlags.LLKHF_UP
    let release() =
        key WindowMessages.WM_SYSKEYUP Keys.LMenu up |> ignore
        Application.DoEvents()
    let sendPopup (switcher:TaskSwitcher) vk message state =
        let data = KBDLLHOOKSTRUCT(vkCode=int vk,flags=state)
        KeyboardHooks.synchronize(fun () ->
            typeof<TaskSwitcher>.GetMethod("HandlePopup",flags).Invoke(switcher,[|box message;box data|]) :?> int option)
    let popupKey vk =
        let send = sendPopup (controller()).Value vk
        check (send WindowMessages.WM_KEYDOWN 0=Some 1 && send WindowMessages.WM_KEYUP up=Some 1)
            (sprintf "A tag menu leaked %A" vk)
        Application.DoEvents()
    let holdMenuEnter caption =
        let item = (menu()).Items |> Seq.cast<ToolStripItem> |> Seq.find(fun item -> item.Text=caption)
        item.Select()
        let send = sendPopup (controller()).Value Keys.Enter
        check (send WindowMessages.WM_KEYDOWN 0=Some 1) "The tag menu missed Enter"
        fun () ->
            check (send WindowMessages.WM_KEYDOWN 0=Some 1 && send WindowMessages.WM_KEYUP up=Some 1)
                "The tag menu passed a held Enter to the foreground app"
            Application.DoEvents()
    let openSwitcher style =
        api.setValue("switcherStyle",box style)
        wait "Missing keyboard replacement" (fun () -> (controller()).IsSome)
        check (key WindowMessages.WM_SYSKEYDOWN Keys.Tab alt=Some 1 &&
               key WindowMessages.WM_SYSKEYUP Keys.Tab (alt ||| up)=Some 1) "Alt+Tab did not open the switcher"
        wait "Switcher failed to appear" (fun () -> (active()).IsSome)
        Application.DoEvents()
        if style="Magic" then
            let clock = Diagnostics.Stopwatch.StartNew()
            wait "Card layout" (fun () -> clock.ElapsedMilliseconds>=300L)
        current()
    let all = tr Strings.AppRules.allWindows
    let original = service.Snapshot
    let oldStyle = api.getValue "switcherStyle"
    let oldDots = api.getValue "showTagDots"
    api.setValue("showTagDots",box true)
    api.setValue("replaceAltTab",box true)
    for style in ["Icons";"Wheel";"Magic";"List"] do
        let popup = openSwitcher style
        check ((bar popup).Dots b=[review.tintColor] && ((bar popup).Dots d).IsEmpty) "Wrong initial switcher dots"
        render ("dots-"+style) popup
        check ((bar popup).Caption=all) (style+" did not start in All windows")
        clickWindow MouseButtons.Right d
        let context = menu()
        release()
        check (context.Visible && active()=Some popup) (style+" closed on Alt-up")
        check ((entry (tr Strings.Commands.closeWindow.caption)).Enabled &&
               (entry (tr Strings.Tags.manage.caption)).Enabled) "Missing window actions"
        let row() = entry review.tagName
        check (not (row()).Checked && (row()).ShortcutKeyDisplayString="2") "Incorrect initial count"
        if style="List" then renderMenu "context" context
        (row()).PerformClick()
        Application.DoEvents()
        check (active()=Some popup && context.Visible && (row()).Checked && (row()).ShortcutKeyDisplayString="3" &&
               hasReview d && hasReview b && hasReview c && service.AltTabScope.IsEmpty)
            (style+" did not apply a tag directly to the clicked window")
        check ((bar popup).Dots d=[review.tintColor]) "Tag changes left a stale switcher dot"
        let project = original.tags |> List.find(fun t -> t.tagName="Project A")
        (entry project.tagName).PerformClick()
        check ((bar popup).Dots d=[project.tintColor;review.tintColor]) "Multi-tag dots lost their order"
        render ("multi-"+style) popup
        (entry project.tagName).PerformClick()
        let releaseEnter = holdMenuEnter review.tagName
        Application.DoEvents()
        releaseEnter()
        check (context.Visible && not (row()).Checked && not (hasReview d) && (row()).ShortcutKeyDisplayString="2")
            "A keyboard toggle closed the menu or repeated"
        popupKey Keys.Escape
        check (active()=Some popup && not (bar popup).Busy) "Escape did not release the window menu"
        check (bar popup).Bounds.IsEmpty "All windows reserved a scope button"
        clickWindow MouseButtons.Right d
        let scope = entry (tr Strings.Tags.altTab.caption)
        checkScopeIndicator false scope
        let menuWidth = scope.Owner.Width
        scope.Select()
        popupKey Keys.Right
        let options = scope.DropDownItems |> Seq.cast<ToolStripMenuItem> |> Seq.toList
        check (scope.DropDown.Visible && options.Head.Checked && options.Head.Text=all) "Missing current scope in the window menu"
        let expectedOrder = [all;review.tagName;"Project A"]
        check (List.map (fun (row:ToolStripMenuItem) -> row.Text) options=expectedOrder) "Empty scope was not last in the window menu"
        let reviewRow = options |> List.find(fun row -> row.Text=review.tagName)
        let empty = options |> List.find(fun row -> row.Text="Project A")
        check (paintedBold options.Head && not (paintedBold reviewRow) && reviewRow.Enabled && reviewRow.ShortcutKeyDisplayString="2" && not empty.Enabled &&
               empty.ShortcutKeyDisplayString="0" && int options.Head.ShortcutKeyDisplayString>=2) "Wrong submenu counts"
        reviewRow.Select()
        popupKey Keys.Enter
        wait "The scope menu did not refresh the popup" (fun () -> (active()).IsSome && service.AltTabScope=[ScopeTag review.tagId])
        let fresh = current()
        checkScopeIndicator true scope
        check (scope.Owner.Width=menuWidth && fresh=popup && scope.DropDown.Visible && reviewRow.Checked && paintedBold reviewRow && not (paintedBold options.Head) && not options.Head.Checked)
            (style+" replaced a live menu or failed to refresh the checks")
        popupKey Keys.Escape
        popupKey Keys.Escape
        check (((bar fresh).Dots b).IsEmpty) "The current scope was repeated on each icon"
        render ("scope-"+style) fresh
        check (fresh.browsingWithoutAlt && (bar fresh).Caption=review.tagName && (view fresh).inputControl.Visible &&
               set[index fresh b;index fresh c]=set[0;1]) (style+" did not refresh the scoped windows")
        header()
        let control,button,point = headerTarget()
        let mutable press = Message.Create(control.Handle,WindowMessages.WM_LBUTTONDOWN,IntPtr(1),IntPtr((point.Y <<< 16) ||| point.X))
        check (Application.FilterMessage(&press) && button.Menu.IsNone && active()=Some fresh)
            (style+" did not consume the second press on the scope button")
        header()
        let headerOrder = (menu()).Items |> Seq.cast<ToolStripItem> |> Seq.map(fun row -> row.Text) |> Seq.toList
        check (headerOrder=expectedOrder) "Scope order differed between the header and window menu"
        check ((entry all).Image.Size=(entry review.tagName).Image.Size) "The uncolored check and tag dots occupy different gutters"
        check (paintedBold (entry review.tagName) && not (paintedBold (entry all)) && (entry review.tagName).ShortcutKeyDisplayString="2" && not (entry "Project A").Enabled &&
               (entry "Project A").ShortcutKeyDisplayString="0") "The header did not show disabled empty tags"
        // Tag membership can overlap. Compare the rendered rows as well as
        // the sources and make a complete round trip inside this same popup.
        popupKey Keys.Escape
        service.Run(ToggleTag(project.tagId,[b;d]))
        header()
        let scopeMenu = menu()
        let extra = entry project.tagName
        let activeReview = entry review.tagName
        let width = scopeMenu.Width
        extra.PerformClick()
        Application.DoEvents()
        check (active()=Some fresh && scopeMenu.Visible && scopeMenu.Width=width && extra.Checked && activeReview.Checked &&
               service.AltTabScope=[ScopeTag review.tagId;ScopeTag project.tagId] &&
               (bar fresh).Caption=review.tagName+", "+project.tagName &&
               set [index fresh b;index fresh c;index fresh d]=set [0;1;2] &&
               (bar fresh).Dots b=[project.tintColor;review.tintColor])
            (style+" failed to merge overlapping tags in the open switcher")
        if style="Magic" then
            let frame = view fresh
            let previous = typeof<TaskSwitchIconView>.GetFields(flags) |> Array.find(fun field -> field.Name.StartsWith "searchPrevious")
            wait "The previous scope never faded out of Magic" (fun () -> isNull (previous.GetValue frame))
        render ("union-"+style) fresh
        if style="List" then renderMenu "union" scopeMenu
        activeReview.PerformClick()
        Application.DoEvents()
        check (extra.Checked && not activeReview.Checked && scopeMenu.Visible && service.AltTabScope=[ScopeTag project.tagId] &&
               set [index fresh b;index fresh d]=set [0;1]) (style+" failed to remove one of several tags")
        activeReview.PerformClick()
        extra.PerformClick()
        Application.DoEvents()
        check (not extra.Checked && activeReview.Checked && scopeMenu.Visible && (bar fresh).Caption=review.tagName)
            (style+" retained stale selections")
        service.Run(ToggleTag(project.tagId,[b;d]))
        if style="List" then popupKey Keys.Escape
        else
            choose all
            wait "Scope reset action did not run" (fun () -> service.AltTabScope.IsEmpty)
            check (service.AltTabScope.IsEmpty && (current()).browsingWithoutAlt && (bar (current())).Bounds.IsEmpty)
                (style+" did not refresh to All windows")
        popupKey Keys.Escape
        wait "Escape did not close the refreshed popup" (fun () -> (active()).IsNone)
    let members() =
        (controller()).Value.windows.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd) |> Set.ofList
    check (service.AltTabScope=[ScopeTag review.tagId] && members()=set[b;c] && not service.Focusing)
        "Choosing a scope changed membership"
    let scoped = openSwitcher "List"
    check ((bar scoped).Caption=review.tagName) "Wrong tag name on scope button"
    header()
    release()
    let scopeMenu = menu()
    renderMenu "scope" scopeMenu
    popupKey Keys.Down
    check (scopeMenu.Items |> Seq.cast<ToolStripItem> |> Seq.exists(fun entry -> entry.Selected))
        "Menu navigation changed the background switcher"
    popupKey Keys.Escape
    check ((bar scoped).Menu.IsNone && active()=Some scoped) "Esc dismissed the switcher together with the menu"
    clickWindow MouseButtons.Right b
    (entry "Project A").PerformClick()
    check ((bar scoped).Dots b=[original.tags.Head.tintColor]) "Scope should hide only its own dot"
    (entry "Project A").PerformClick()
    (entry review.tagName).PerformClick()
    check (service.AltTabScope=[ScopeTag review.tagId] && members()=set[c]) "Removing a member changed the scope"
    (entry review.tagName).PerformClick()
    popupKey Keys.Escape
    popupKey Keys.Escape
    wait "The scoped switcher stayed open" (fun () -> (active()).IsNone && members()=set[b;c])
    api.setValue("replaceAltTab",box false)
    openSwitcher "List" |> ignore
    header()
    release()
    let releaseAllKey = holdMenuEnter all
    wait "All windows did not clear the session tag" (fun () -> service.AltTabScope.IsEmpty && (active()).IsSome)
    releaseAllKey()
    check ((menu()).Visible && (entry all).Checked) "Reset closed the menu or lost its check"
    popupKey Keys.Escape
    popupKey Keys.Escape
    wait "Temporary scope controller stayed open" (fun () -> (controller()).IsNone)
    api.setValue("replaceAltTab",box true)
    let shortcuts = api.getValue "switcherShortcuts"
    api.setValue("switcherShortcuts",box false)
    for style in ["Icons";"Wheel";"Magic"] do
        let popup = openSwitcher style
        clickWindow MouseButtons.Right d
        release()
        let scope = entry (tr Strings.Tags.altTab.caption)
        scope.ShowDropDown()
        let row = scope.DropDownItems |> Seq.cast<ToolStripMenuItem> |> Seq.find(fun item -> item.Text=review.tagName)
        row.PerformClick()
        if (bar popup).Menu.IsSome then (menu()).Close(ToolStripDropDownCloseReason.ItemClicked)
        wait "Scope action did not run" (fun () -> service.AltTabScope=[ScopeTag review.tagId])
        check ((current()).browsingWithoutAlt && service.AltTabScope=[ScopeTag review.tagId] && members()=set[b;c])
            (style+" scope menu did not select a tag")
        popupKey Keys.Escape
        service.Run(SetAltTabScope [])
    api.setValue("switcherShortcuts",shortcuts)
    api.setValue("switcherStyle",box "List")
    api.setValue("replaceAltTab",box false)
    wait "Temporary switcher did not retire" (fun () -> (controller()).IsNone)
    let beginTemporary() =
        Services.get<IWindowSwitcher>().OpenForMouse()
        wait "Gesture switcher did not open" (fun () -> (active()).IsSome)
        Application.DoEvents()
        clickWindow MouseButtons.Right b
        let width = (menu()).Width
        (entry (tr Strings.Tags.create)).PerformClick()
        Application.DoEvents()
        check ((menu()).Width=width) (sprintf "Switcher New tag resized menu from %d to %d" width (menu()).Width)
        let host = (menu()).Items |> Seq.cast<ToolStripItem> |> Seq.pick(function :? ToolStripControlHost as h -> Some h | _ -> None)
        let input = host.Control.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as b -> Some b | _ -> None)
        check input.Focused "The switcher did not give the editor keyboard focus"
        check (bar (current())).Editing "The switcher missed the editor focus event"
        for vk in [Keys.Space;Keys.Enter] do
            let send = sendPopup (controller()).Value vk
            check (send WindowMessages.WM_KEYDOWN 0=None && send WindowMessages.WM_KEYUP up=None)
                "The switcher took a key from the inline editor"
        input
    let draft = beginTemporary()
    draft.Text <- "Discard"
    popupKey Keys.Escape
    popupKey Keys.Escape
    wait "Cancelling leaked a mouse-only controller" (fun () -> (controller()).IsNone)
    check (service.AltTabScope.IsEmpty && service.Snapshot.tags=original.tags) "Cancelling created a new tag"
    let input = beginTemporary()
    let name = "新标记 A"
    input.Text <- name
    WinUserApi.SendMessage(input.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
    check ((entry name).Checked && (entry name).ShortcutKeyDisplayString="1" && input.Focused && input.Text="" &&
           service.AltTabScope.IsEmpty && api.getValue "replaceAltTab"=box false) "Creating a tag changed scope or lost the editor"
    renderMenu "created" (menu())
    popupKey Keys.Escape
    popupKey Keys.Escape
    wait "The temporary switcher stayed open" (fun () -> (controller()).IsNone)
    api.setValue("switcherStyle",oldStyle)
    api.setValue("showTagDots",oldDots)
    name

/// Exercise the maximum icon strip and a mixed-language title in a real submenu.
let groupPreviews() =
    let shellIcon name (fallback:Icon) =
        let copy() = fallback.Clone() :?> Icon
        try
            Icon.ExtractAssociatedIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),name))
            |> Option.ofObj |> Option.defaultWith copy
        with _ -> copy()
    use folder = shellIcon "explorer.exe" SystemIcons.Application
    use notes = shellIcon "notepad.exe" SystemIcons.Warning
    use tabs = Services.openIcon ThemeService.appIconName
    use terminal = shellIcon "System32\\cmd.exe" SystemIcons.Information
    use a = new Form(Icon=folder)
    use b = new Form(Icon=notes)
    use c = new Form(Icon=tabs)
    use d = new Form(Icon=terminal)
    use e = new Form(Icon=terminal)
    let mutable sources = [
        {token=1;groupLabel="Reports & notes · 分组文档 · "+String.replicate 10 "Long title ";groupWindows=[a.Handle;b.Handle;c.Handle;d.Handle]},12
        {token=2;groupLabel="Project";groupWindows=[d.Handle;e.Handle]},2
        {token=3;groupLabel="File Explorer";groupWindows=[b.Handle]},0 ]
    let groupsForHeader = sources
    let mutable selection = []
    let mutable tags = WindowTags.empty
    let mutable counts = Map.empty
    let fixture =
        {new IWindowTags with
            member _.Snapshot = tags
            member _.ScopeSnapshot() = tags,17,counts,sources
            member _.AltTabScope = selection
            member _.ScopeGroups() = List.map fst sources
            member _.FocusGroups _ = sources |> List.map(fun (group,_) -> group,false)
            member _.DesktopSnapshot() = WindowTags.empty,Map.empty
            member _.FollowingScope = false
            member _.Focusing = false
            member _.FocusChanged = Event<unit>().Publish
            member _.Dots = true
            member _.Run _ = failwith "Unexpected tag action"
            member _.CreateAndAssign(_,_) = failwith "Unexpected new tag"}
    let images = ResizeArray<Img>()
    try
        let toggle source = selection <- WindowTags.toggleScope source selection
        match TagMenu.focus fixture a.Handle with
        | CmiDeferred(title,load) ->
            check (title="Focus" && load images |> List.exists(function CmiDeferred("Groups",_) -> true | _ -> false))
                "Several groups need a Focus submenu even before the first tag is created"
        | _ -> failwith "The direct focus shortcut hid the other groups"
        let rows = TagMenu.scopes fixture toggle images
        use menu = new ThemedContextMenu(List2(rows),ignore)
        menu.Show(Point(40,40))
        let groups = menu.Items.[menu.Items.Count-1] :?> ToolStripMenuItem
        groups.ShowDropDown()
        let list = groups.DropDown
        let first = list.Items.[0] :?> ToolStripMenuItem
        let width = list.Width
        first.PerformClick()
        check (first.Checked && first.Text.EndsWith("…") && String.IsNullOrEmpty first.ShortcutKeyDisplayString &&
               list.Visible && list.Width=width && width<=Dpi.scale 430 && list.Items.Count=2 && list.Items.[1].Text="Project")
            "Checking a group added a count, grew the menu or listed an unavailable group"
        check (first.Image.Width=Dpi.scale 20+3*Dpi.scale 16+2*Dpi.scale 3 && list.Items.[1].Image.Width=first.Image.Width)
            "A group preview needs a check slot and up to three distinct icons with aligned titles"
        use rendered = new Bitmap(width,list.Height)
        list.DrawToBitmap(rendered,Rectangle(Point.Empty,list.Size))
        rendered.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-wide-groups.png"))
        menu.Close()
        Application.DoEvents()
        sources <- [List.last sources]
        selection <- []
        check ((TagMenu.scopes fixture toggle images).Length=1 && (Commands.altTabChoices false fixture).Length=1)
            "No available groups should leave just All windows, without a separator or submenu"
        selection <- [ScopeGroup 3]
        let current = TagMenu.scopes fixture toggle images
        match List.last current with
        | CmiDeferred(_,load) ->
            match load images |> List.exactlyOne |> ContextMenuItem.current with
            | CmiRegular row ->
                check (row.flags.list |> List.contains MenuFlags.MF_CHECKED && not (row.flags.list |> List.contains MenuFlags.MF_GRAYED))
                    "An unavailable selected group could not be unchecked"
                row.click()
                check (selection.IsEmpty && (TagMenu.scopes fixture toggle images).Length=1) "The cleared group stayed in the next menu"
            | _ -> failwith "No selected group row"
        | _ -> failwith "An unavailable selected group was stranded"
        sources <- []
        let first = {WindowTags.create "hii" tags with tintColor=Color.FromArgb(22,133,103)}
        tags <- WindowTags.update first tags
        let next = {WindowTags.create "hi" tags with tintColor=Color.FromArgb(206,103,53)}
        tags <- WindowTags.update next tags
        counts <- Map.ofList [first.tagId,7;next.tagId,1]
        use root = new ThemedContextMenu(List2([TagMenu.scopeMenuWith fixture toggle]),ignore)
        root.Show(Point(40,40))
        let command = root.Items.[0] :?> ToolStripMenuItem
        command.ShowDropDown()
        let submenu = command.DropDown
        let all = submenu.Items.[0] :?> ToolStripMenuItem
        let one = submenu.Items.[1] :?> ToolStripMenuItem
        let snapshot name =
            Application.DoEvents()
            use image = new Bitmap(submenu.Width,submenu.Height)
            submenu.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-width-"+name+".png"))
            checkScopeIndicator (not selection.IsEmpty) command
            check (paintedBold all=selection.IsEmpty && paintedBold one=not selection.IsEmpty) "Wrong label weight after changing scope"
            check (all.Width>=submenu.Width-Dpi.scale 2 && one.Width=all.Width) "Scope menu rows did not fill the popup"
            root.Width,submenu.Width,all.Width
        let initial = snapshot "all"
        one.PerformClick()
        let filtered = snapshot "filtered"
        all.PerformClick()
        let reset = snapshot "reset"
        root.Close()
        Application.DoEvents()
        check (initial=filtered && filtered=reset) "All windows resized the scope menu"
        sources <- groupsForHeader
        let named text tint =
            let tag = {WindowTags.create text tags with tintColor=tint}
            tags <- WindowTags.update tag tags
            tag
        let third = named "j..." first.tintColor
        let fourth = named "oiiiiiii" (Color.FromArgb(214,73,113))
        let four = [first;next;third;fourth] |> List.map(fun tag -> ScopeTag tag.tagId)
        let bar = SwitchTagBar(Some fixture,None)
        try
            let render name width =
                let room = Rectangle(0,Dpi.scale 3,Dpi.scale width,Dpi.scale 22)
                let frame = new Bitmap(room.Width,Dpi.scale 28,Imaging.PixelFormat.Format32bppPArgb)
                use g = Graphics.FromImage frame
                bar.Draw(g,room)
                frame.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-scope-"+name+".png"))
                let b = bar.Bounds
                check (b.Width>0 && room.Contains b && bar.Hit(Point(b.Left,b.Top)) &&
                       bar.Hit(Point(b.Right-1,b.Bottom-1)) && not (bar.Hit(Point(b.Right,b.Top))))
                    "The scope must remain a single button inside the switcher"
                frame
            let choose choices =
                selection <- choices
                bar.SetScope(WindowTags.resolveScope fixture)
            choose four
            check (bar.Caption="hii, hi, j..., oiiiiiii") "The caption hid a selected tag or repeated a window count"
            use frame = render "text" 420
            // A transparent frame should preserve native menu text, including its antialiased edges.
            use font = ThemeMenuRenderer.menuFont()
            let flags = TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding
            let palette = SettingsColors.current()
            let fill = if SystemInformation.HighContrast then SystemColors.Window else palette.hover
            let inset = Dpi.scale 1
            use context = Graphics.FromImage frame
            let measure (text:string) = TextRenderer.MeasureText(context,text,font,Size.Empty,flags).Width
            let checkText (image:Bitmap) left (text:string) =
                let width = measure text
                use reference = new Bitmap(width,bar.Bounds.Height-2*inset,Imaging.PixelFormat.Format24bppRgb)
                use graphics = Graphics.FromImage reference
                graphics.Clear fill
                TextRenderer.DrawText(graphics,text,font,Rectangle(Point.Empty,reference.Size),palette.text,fill,
                                      flags ||| TextFormatFlags.VerticalCenter)
                for x in 0..width-1 do
                    for y in 0..reference.Height-1 do
                        check (image.GetPixel(left+x,bar.Bounds.Top+inset+y)=reference.GetPixel(x,y))
                            ("The scope changed the position, font or antialiasing of "+text)
                left+width
            let mutable x = bar.Bounds.Left+Dpi.scale 8
            for tag in [first;next;third;fourth] do
                if tag<>first then x <- x+Dpi.scale 11
                let tint = if SystemInformation.HighContrast then SystemColors.WindowText else tag.tintColor
                check (frame.GetPixel(x+Dpi.scale 5,bar.Bounds.Top+bar.Bounds.Height/2).ToArgb()=tint.ToArgb())
                    "A tag lost its marker when another tag had the same color"
                x <- checkText frame (x+Dpi.scale 10+Dpi.scale 4) tag.tagName
            check (x=bar.Bounds.Right-Dpi.scale 8-Dpi.scale 13) "Unexpected count after the last scope label"
            choose [four.[0];ScopeGroup 2;four.[1];ScopeGroup 1]
            check (bar.Caption="hii, Project, hi, "+(fst sources.Head).groupLabel)
                "Mixed groups and tags lost selection order or the full accessible name"
            use mixed = render "mixed" 490
            let groupStart = checkText mixed (bar.Bounds.Left+Dpi.scale 8+Dpi.scale 10+Dpi.scale 4) "hii" + Dpi.scale 11
            // Reuse the menu's expected artwork. Multiple windows of one app need just one icon.
            let checkGroup compact (image:Bitmap) start token count =
                let glyph = Dpi.scale (if compact then 12 else 15)
                let middle = bar.Bounds.Top+bar.Bounds.Height/2
                let ink =
                    seq {for x in start..start+glyph-1 do
                             for y in middle-glyph/2..middle+glyph/2 -> image.GetPixel(x,y).ToArgb()}
                check (ink |> Seq.exists ((<>) (fill.ToArgb()))) "Group marker missing before its app icons"
                let left = start+glyph+Dpi.scale (if compact then 2 else 4)
                let side = Dpi.scale (if compact then 14 else 16)
                let group = sources |> List.map fst |> List.find(fun g -> g.token=token)
                let strip = (GroupMenu.icons images group.groupWindows).Value.bitmap
                let width = count*side+(count-1)*Dpi.scale 3
                check (strip.Width>=width) "The group fixture did not provide enough distinct app icons"
                use reference = new Bitmap(width,side,Imaging.PixelFormat.Format24bppRgb)
                use g = Graphics.FromImage reference
                g.Clear fill
                if compact then
                    g.DrawImage(strip,Rectangle(0,0,width,side),Rectangle(0,0,strip.Height,strip.Height),GraphicsUnit.Pixel)
                else g.DrawImageUnscaled(strip,0,0)
                let top = bar.Bounds.Top+Dpi.scale 1+(bar.Bounds.Height-2*Dpi.scale 1-side)/2
                for x in 0..width-1 do
                    for y in 0..side-1 do
                        check (image.GetPixel(left+x,top+y)=reference.GetPixel(x,y))
                            "Scope header icon did not match its group menu"
                left+width
            let afterProject = checkGroup false mixed groupStart 2 1
            let afterHi = checkText mixed (afterProject+Dpi.scale 11+Dpi.scale 10+Dpi.scale 4) "hi"
            let last = checkGroup false mixed (afterHi+Dpi.scale 11) 1 3
            check (last=bar.Bounds.Right-Dpi.scale 8-Dpi.scale 13) "A mixed header repeated a group title or count"
            use small = render "wheel" 104
            check (bar.Caption.Contains("Project") && bar.Bounds.Width<=small.Width) "Compact view changed the accessible names"
            let start = bar.Bounds.Left+Dpi.scale 5
            let second = checkGroup true small (start+Dpi.scale 8+Dpi.scale 3) 2 1
            let afterMarks = checkGroup true small (second+Dpi.scale 8+2*Dpi.scale 3) 1 1
            check (afterMarks=bar.Bounds.Right-Dpi.scale 5-Dpi.scale 13) "The wheel repeated a group title or count"
            use narrow = render "overflow" 74
            check (narrow.Width>=bar.Bounds.Width && bar.Caption.Contains("Project")) "The narrow header lost its selection"
            choose [ScopeGroup 2;ScopeGroup 1]
            use groups = render "groups-only" 360
            check (bar.Caption="Project, "+(fst sources.Head).groupLabel) "The group-only header added a count or hid a group"
            let checkPair compact image =
                let pad = Dpi.scale (if compact then 5 else 8)
                let first = checkGroup compact image (bar.Bounds.Left+pad) 2 1
                let second = checkGroup compact image (first+Dpi.scale (if compact then 6 else 11)) 1 (if compact then 1 else 3)
                check (second=bar.Bounds.Right-pad-Dpi.scale 13) "Group-only header should have only markers and app icons"
            checkPair false groups
            use tight = render "tight" 110
            checkPair true tight
            // Change DPI on the same selection, so stale cached icon strips cannot pass.
            let originalDpi = Dpi.value()
            try
                for dpi in [96;144;192;120] do
                    Dpi.set dpi
                    use scaled = render ("apps-"+string dpi) 360
                    checkPair false scaled
            finally Dpi.set originalDpi
            choose four
            use again = render "again" 420
            check (again.Size=frame.Size && bar.Caption.StartsWith "hii, hi, j...") "The cached scope did not refresh"
            choose []
            check (bar.Bounds.IsEmpty && not bar.HasScope) "All windows left the scope button active"
        finally bar.Close()
    finally for image in images do image.bitmap.Dispose()

let native() =
    let previous = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","tag-tests-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory isolated |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use lifetime = new LifetimeScope(fun error -> raise error)
        File.WriteAllText(Path.Combine(isolated,"WindowTabsSettings.json"),"""{"minimizeOnFocus":true,"hotKeys":{"edit-tags":118}}""")
        let settings = new Settings(true,saveDelay=0)
        let api = settings :> ISettings
        check (api.hotKey "manage-tags"=Some 118 && (api.hotKey "edit-tags").IsNone)
            "The legacy editor shortcut did not move to the visible manager"
        api.setHotKey "manage-tags" 119
        api.setHotKey "edit-tags" 118
        check (api.hotKey "manage-tags"=Some 119 && api.hotKey "edit-tags"=Some 118)
            "Merging the commands lost a second assigned shortcut"
        api.setHotKey "edit-tags" 0
        api.setHotKey "manage-tags" 0
        check (api.getValue("focusBackground")=box "Mask" && api.getValue("focusMaskOpacity")=box 75) "Mask at 75% must be the default"
        let hint = Strings.Tags.maskOpacity.description
        check (hint.en.Contains("exit focus") && hint.zh.Contains("退出专注") &&
               Strings.Tags.exitHint.en.Contains(Strings.Tags.stop.caption.en) &&
               Strings.Tags.exitHint.zh.Contains(Strings.Tags.stop.caption.zh))
            "Mask settings and accessible names should describe the explicit exit option"
        api.setValue("replaceAltTab",box false)
        api.setValue("autoHideMode",box "Never")
        api.setValue("enableTabbingByDefault",box false)
        // Exercise the exit preparation that detaches taskbar proxy owners before focus restores.
        api.setValue("combineIconsInTaskbar",box true)
        let program = Program.Program(lifetime,settings=settings)
        program.initializePlugins(List2())
        let preferredLanguage = api.getValue("language") :?> string
        try
            Localization.setPreference "en"
            groupPreviews()
        finally Localization.setPreference preferredLanguage
        let service = Services.get<IWindowTags>()
        let programCell (name:string) =
            typeof<Program.Program>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            |> Array.find(fun field -> field.Name.StartsWith name)
            |> fun field -> field.GetValue(program)
        let cell = programCell "tabSearchCell"
        let current() = cell.GetType().GetProperty("value").GetValue(cell) :?> TabSearchForm option
        let switchCell = programCell "taskSwitchCell"
        let controller() = switchCell.GetType().GetProperty("value").GetValue(switchCell) :?> TaskSwitcher option
        let targets() =
            (controller()).Value.windows.list
            |> List.map(fun (TaskWindowItem(hwnd,group)) ->
                check group.IsNone "A scoped Alt+Tab item included its physical group"
                hwnd)
            |> Set.ofList
        let setScope id =
            let scope = id |> Option.map ScopeTag |> Option.toList
            service.Run(SetAltTabScope scope)
            wait "Alt+Tab scope or keyboard replacement did not update" (fun () ->
                service.AltTabScope=scope && (controller()).IsSome=(id.IsSome || api.getValue("replaceAltTab")=box true))
        let checkScopedKeys expected =
            let switcher = (controller()).Value
            let field = typeof<TaskSwitcher>.GetField("switcherCell",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            let active = field.GetValue(switcher) :?> Cell<TaskSwitchAction option>
            let send message key flags =
                KeyboardHooks.synchronize(fun () -> switcher.Handle(message,KBDLLHOOKSTRUCT(vkCode=int key,flags=flags)))
            let alt,up = LlKeyboardHookFlags.LLKHF_ALTDOWN,LlKeyboardHookFlags.LLKHF_UP
            check (send WindowMessages.WM_SYSKEYDOWN Keys.Tab alt=Some 1 &&
                   send WindowMessages.WM_SYSKEYUP Keys.Tab (alt ||| up)=Some 1)
                "A tag did not intercept Alt+Tab while regular replacement was off"
            Application.DoEvents()
            check (active.value |> Option.map(fun popup -> popup.selectedHwnd) = expected)
                "Scoped Alt+Tab chose an unrelated window"
            switcher.Cancel()
            send WindowMessages.WM_SYSKEYUP Keys.LMenu up |> ignore
            Application.DoEvents()
        let palette action =
            service.Run action
            try wait "Tag menu never opened" (fun () -> current().IsSome)
            with :? ComponentModel.Win32Exception as error ->
                use process = Diagnostics.Process.GetCurrentProcess()
                eprintfn "Failed to create %A, Win32 error %d, process handles %d" action error.NativeErrorCode process.HandleCount
                reraise()
            current().Value
        let renderControl name (control:Control) =
            use image = new Bitmap(control.Width,control.Height)
            control.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-"+name+".png"))
        let creationRow (menu:ToolStripDropDown) =
            let rows = menu.Items
            let divider = rows |> Seq.cast<ToolStripItem> |> Seq.findIndex(fun row -> row :? ToolStripSeparator)
            check (divider>=1 && rows.Count=divider+(if divider=1 then 3 else 4) &&
                   rows.[divider+1].Text=tr Strings.Tags.search.caption &&
                   rows.[divider+2].Text=tr Strings.Tags.manage.caption &&
                   not (rows.[divider+2] :?> ToolStripMenuItem).HasDropDownItems &&
                   (divider=1 || rows.[divider+3].Text=tr Strings.Tags.altTab.caption))
                "Search, Manage tags and the available Alt+Tab scope should follow the divider"
            rows.[divider-1]
        let newTagRow (menu:ToolStripDropDown) =
            check (menu.Items |> Seq.cast<ToolStripItem> |> Seq.forall(fun row -> not (row :? ToolStripControlHost)))
                "Opening Tags should not create an editor before New tag is chosen"
            let row = creationRow menu :?> ToolStripMenuItem
            check (row.Visible && row.Enabled && row.Text=tr Strings.Tags.create && not (isNull row.Image) && not row.HasDropDownItems)
                "New tag should be a single add command right after the tags"
            row
        let menuEditor (menu:ToolStripDropDown) =
            check menu.Visible "Tag submenu closed during creation"
            let host = creationRow menu :?> ToolStripControlHost
            let children = host.Control.Controls |> Seq.cast<Control>
            let box = children |> Seq.pick(function :? TextBox as box -> Some box | _ -> None)
            let add = children |> Seq.pick(function :? Button as button -> Some button | _ -> None)
            check (box.Visible && add.Visible && add.Right<=host.Control.Width && box.Right<=add.Left) "Inline controls overlap or are hidden"
            check (menu.ClientRectangle.Contains host.Bounds && menu.ClientRectangle.Contains host.Control.Bounds && menu.Width<=Dpi.scale 600)
                (sprintf "The new tag field overflowed the menu %A in %A" host.Bounds menu.Bounds)
            check (TextRenderer.MeasureText(box.AccessibleName,box.Font).Width<=box.Width &&
                   TextRenderer.MeasureText(add.Text,add.Font).Width<=add.Width) (sprintf "Inline text is clipped: %s needs %d, has %d in %A" box.AccessibleName (TextRenderer.MeasureText(box.AccessibleName,box.Font).Width) box.Width menu.Bounds)
            box,add
        // With no tags yet, the editor can be wider than every command.
        let checkFirstTagLayout mode =
            let dpi = Dpi.value()
            // The palette's shadow and owner can still be releasing focus. Give
            // these standalone layout checks an owner as the native strip does.
            use owner = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(10,10))
            owner.Show()
            Application.DoEvents()
            try
                for scale in [96;120;144;192] do
                    Dpi.set scale
                    let input = CmiAdd {prompt=tr Strings.Tags.create; submit=tr Strings.Tags.add
                                        accept=fun _ -> failwith "Esc submitted a draft"
                                        fallback=fun () -> failwith "Unexpected native fallback"}
                    let action text = CmiRegular {text=tr text; image=None; click=ignore; flags=List2()}
                    let content = [input;CmiSeparator;action Strings.Tags.search.caption;action Strings.Tags.manage.caption]
                    let tags = CmiDeferred(tr Strings.Tags.titleMenu,fun _ -> content)
                    use root = new ThemedContextMenu(List2([tags]),ignore,fun _ -> true)
                    let area = Screen.FromControl(owner).WorkingArea
                    // The wider editor must also fit when the submenu has opened to the left.
                    let at = if scale=192 then Point(area.Right-10,area.Bottom-10) else Point(area.Left+10,area.Top+10)
                    root.Show(owner.Handle,at.X,at.Y)
                    Application.DoEvents()
                    let row = root.Items.[0] :?> ToolStripMenuItem
                    row.ShowDropDown()
                    Application.DoEvents()
                    let create = newTagRow row.DropDown
                    renderControl (sprintf "%s-add-%d" mode scale) row.DropDown
                    let originalWidth = row.DropDown.Width
                    let wasLeft = row.DropDown.Left<root.Left
                    create.PerformClick()
                    Application.DoEvents()
                    check (row.DropDown.Width=originalWidth) (sprintf "First tag changed width %d to %d" originalWidth row.DropDown.Width)
                    let box,_ = menuEditor row.DropDown
                    check box.Focused "Choosing New tag required another click to type"
                    check (area.Contains(row.DropDown.Bounds) && (not wasLeft || row.DropDown.Right<=root.Left+Dpi.scale 4))
                        (sprintf "Expanding New tag covered its parent or left the screen: %A beside %A in %A" row.DropDown.Bounds root.Bounds area)
                    renderControl (sprintf "%s-empty-%d" mode scale) row.DropDown
                    box.Text <- "Draft"
                    check (OpenMenus.dismissLatest()) "Escape did not reach the tag menu"
                    wait "Escape did not dismiss the tag menu" (fun () -> root.IsDisposed)
                    check box.IsDisposed "Closed tag menu kept its text editor alive"
            finally Dpi.set dpi
        let shown name =
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.Name=name && f.Visible) |> List.ofSeq
        let bar() = List.exactlyOne (shown "FocusBar")
        // A shown bar can still be clipped to the handle during its first frames.
        let expandedBar() =
            match shown "FocusBar" with
            | [form] ->
                let visible x y = form.Region.IsVisible(Point(x,y))
                visible 1 (form.Height/2) && visible (form.Width-2) (form.Height/2) &&
                visible (form.Width/2) 1 && visible (form.Width/2) (form.Height-2)
            | _ -> false
        let buttons name = (bar()).Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c.Name=name) |> List.ofSeq
        let sendAt hwnd message (point:Pt) =
            let flags = if message=WindowMessages.WM_LBUTTONDOWN then 1 else 0
            WinUserApi.SendMessage(hwnd,message,IntPtr flags,IntPtr((point.y <<< 16) ||| (point.x &&& 0xffff))) |> ignore
        // TrackMouseEvent sends a real leave for a synthetic move on the hidden desktop.
        // Drive the hover boundary explicitly without moving the user's pointer.
        let setHover (tool:Control) inside =
            let name = if inside then "OnMouseEnter" else "OnMouseLeave"
            let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
            typeof<Control>.GetMethod(name,flags).Invoke(tool,[|box EventArgs.Empty|]) |> ignore
        let dragTo (tool:Form) (target:Point) release =
            let scale = Dpi.scaleAt (Dpi.forMonitor tool.Handle)
            let start = Pt(scale 12,tool.Height/2)
            let size = FocusPlacement.handleSize scale
            let offset = if tool.Name="FocusHandle" then start else Pt(size.Width/2,size.Height/2)
            sendAt tool.Handle WindowMessages.WM_LBUTTONDOWN start
            let move = Pt(target.X-tool.Left+offset.x,target.Y-tool.Top+offset.y)
            WinUserApi.SendMessage(tool.Handle,WindowMessages.WM_MOUSEMOVE,1n,IntPtr((move.y <<< 16) ||| (move.x &&& 0xffff))) |> ignore
            let handle = List.exactlyOne (shown "FocusHandle")
            check (handle.Capture && (shown "FocusBar").IsEmpty && handle.Location=target)
                (sprintf "The small handle did not take over at %A, got %A, capture %b" target handle.Bounds handle.Capture)
            if release then
                sendAt handle.Handle WindowMessages.WM_LBUTTONUP offset
                check (not handle.Capture && handle.Visible && (shown "FocusBar").IsEmpty)
                    "Releasing the drag reopened the bar or held capture"
            else handle.Capture <- false
        let clickControl (control:Control) =
            let middle = Pt(control.Width/2,control.Height/2)
            sendAt control.Handle WindowMessages.WM_LBUTTONDOWN middle
            sendAt control.Handle WindowMessages.WM_LBUTTONUP middle
        let clickButton name = buttons name |> List.exactlyOne |> clickControl
        let noTools() = ["FocusBar";"FocusHandle";"FocusShade"] |> List.forall(fun name -> (shown name).IsEmpty)
        let render name =
            let form =
                Application.OpenForms |> Seq.cast<Form>
                |> Seq.filter(fun form -> form.Visible && form.Controls |> Seq.cast<Control> |> Seq.exists(fun control -> control :? SettingsSearchBox))
                |> Seq.last
            renderControl name form
        let choose (box:TabSearchForm) title =
            match box.Results |> List.tryFind(fun row -> row.title=title) with
            | Some entry -> box.ChooseRow entry.hwnd; box.Accept()
            | None -> failwithf "Missing tag action %s among %A" title (box.Results |> List.map(fun row -> row.title))
        let captions (form:TabSearchForm) = form.Results |> List.map(fun row -> row.title)
        let editorList() =
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible)
            |> Seq.collect(fun form -> form.Controls |> Seq.cast<Control>)
            |> Seq.pick(function :? SettingsTreeList as list when list.Visible -> Some list | _ -> None)
        let tagButton (list:SettingsTreeList) name glyph =
            let row = list.Roots |> Seq.find(fun row -> row.Text=name)
            let bounds = (list.RowBounds row).Value
            Pt(bounds.Right-Dpi.scale (if glyph=EditGlyph then 46 else 20),bounds.Top+bounds.Height/2)
        let clickTagButton name glyph =
            let list = editorList()
            let point = tagButton list name glyph
            sendAt list.Handle WindowMessages.WM_MOUSEMOVE point
            check (list.Cursor=Cursors.Hand) "A tag action did not show a hand cursor"
            sendAt list.Handle WindowMessages.WM_LBUTTONDOWN point
            sendAt list.Handle WindowMessages.WM_LBUTTONUP point
        let checkTagHeader (manager:TabSearchForm) mode =
            let list = editorList()
            let line = list.FindForm().Controls.Find("palette-scope",true) |> Array.exactlyOne
            let esc = line.Controls.Find("palette-escape",false) |> Array.exactlyOne
            let back = line.Controls.Find("palette-back",false) |> Array.exactlyOne
            check (esc.Visible && esc.Cursor=Cursors.Hand && esc.Text="Esc" && back.Cursor=Cursors.Hand &&
                   esc.Right=line.ClientSize.Width-Dpi.scale 4) "Missing clickable Esc at the right edge"
            let depth = manager.Depth
            for x in [back.Right+Dpi.scale 26;line.Width/2] do
                let point = Pt(x,line.Height/2)
                sendAt line.Handle WindowMessages.WM_MOUSEMOVE point
                check (line.Cursor=Cursors.Default) "The tag heading or its blank space still looks clickable"
                sendAt line.Handle WindowMessages.WM_LBUTTONDOWN point
                sendAt line.Handle WindowMessages.WM_LBUTTONUP point
                check (not manager.IsClosed && manager.Depth=depth) "Clicking the tag caption navigated back"
            let background() =
                use image = new Bitmap(esc.Width,esc.Height)
                esc.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image.GetPixel(Dpi.scale 4,esc.Height/2).ToArgb()
            sendAt esc.Handle WindowMessages.WM_MOUSELEAVE Pt.empty
            let idle = background()
            sendAt esc.Handle WindowMessages.WM_MOUSEMOVE (Pt(esc.Width/2,esc.Height/2))
            check (background()<>idle) "Esc did not highlight on hover"
            renderControl (mode+"-esc-hover") line
            sendAt esc.Handle WindowMessages.WM_MOUSELEAVE Pt.empty
            check (background()=idle) "Esc kept its highlight after the pointer left"
            esc
        let checkEditor (box:TabSearchForm) =
            let list = editorList()
            let form = list.FindForm()
            let tags = service.Snapshot.tags
            check (box.Depth=1 && captions box=List.map WindowTags.label tags &&
                   (list.Roots |> Seq.map(fun row -> row.Swatch) |> List.ofSeq)=List.map(fun tag -> Some tag.tintColor) tags)
                "Edit tags must start with every tag and its current dot"
            check (list.RowActions=[EditGlyph;DeleteGlyph] && list.Roots |> Seq.forall(fun row -> row.AlwaysShowActions) &&
                   not (list.GlyphTips.ContainsKey EditGlyph || list.GlyphTips.ContainsKey DeleteGlyph))
                "Edit and delete should stay visible without hover tips"
            check (form.Controls.Find("tag-picker",true).Length=0 && list.Height>=Dpi.scale (5*TabSearchMetrics.rowHeight) &&
                   form.Controls |> Seq.cast<Control> |> Seq.exists(fun c -> c.Visible && c :? SettingsSearchBox))
                "A small dropdown took the place of the searchable list"
        let properties id hwnd =
            let box = palette (ManageTags hwnd)
            checkEditor box
            clickTagButton (WindowTags.label (WindowTags.find id service.Snapshot).Value) EditGlyph
            box
        let addButton() =
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible)
            |> Seq.collect(fun form -> form.Controls.Find("tag-add",true))
            |> Seq.find(fun button -> button.Visible)
        let clickBack() =
            Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible)
            |> Seq.collect(fun form -> form.Controls.Find("palette-back",true))
            |> Seq.find(fun button -> button.Visible) |> clickControl
        let colorPopup (field:SettingsColorInput) =
            typeof<SettingsColorInput>.GetField("popup",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(field) :?> ToolStripDropDown
        let pickColor (box:TabSearchForm) code =
            choose box (tr Strings.Tags.color)
            // Let the picker receive focus before sending mouse input.
            Application.DoEvents()
            let field = box.AskBox.Value :?> SettingsColorInput
            let swatch = field.Picker.Controls |> Seq.cast<Control> |> Seq.find(fun button -> button.AccessibleName=code)
            clickControl swatch
            let popup = colorPopup field
            check (field.PickerOpen && popup.Visible) "The color picker closed before a selection"
            swatch.BackColor.ToArgb(),popup
        use child = Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(Application.ExecutablePath,"--tag-fixture",UseShellExecute=false,CreateNoWindow=true))
        let fixtures() =
            OS().windowsInZorder.list |> List.filter(fun window ->
                window.pid.pid=child.Id && window.text.StartsWith("Tag fixture ")) |> List.sortBy(fun w -> w.text)
        try
            wait "Tag fixtures failed to open" (fun () -> (fixtures()).Length=5)
            let handles = fixtures() |> List.map(fun w -> w.hwnd)
            let a,b,c,d,e = handles.[0],handles.[1],handles.[2],handles.[3],handles.[4]
            program.refresh()
            let command id = (Commands.find id).Value
            let execute id choice =
                match program.execute (RunCommand(id,choice)) with
                | Result.Ok _ -> ()
                | Result.Error error -> failwithf "%s: %s" id error
            check ((command "edit-window-tags").enabled a && (command "focus-window").enabled a && not ((command "focus-group").enabled a)) "Independent window action scope"
            let commands = (CommandPalette.actionsPage a).entries
            let managed = commands |> List.filter(fun entry -> entry.title=tr Strings.Tags.manage.caption)
            check (managed.Length=1 && (managed.Head.keywords |> List.contains (SearchText.key (tr Strings.Tags.edit.caption))) &&
                   not (commands |> List.exists(fun entry -> entry.title=tr Strings.Tags.edit.caption)))
                "Searching the old command name did not lead to a single Manage tags row"
            let checkSearchOnly (search:TabSearchForm) =
                let query = search.Query
                search.Press(Keys.Control ||| Keys.T)
                check (not search.IsClosed && search.Query=query && search.Depth=0) "Ctrl+T opened an editor in search"
                search.Press(Keys.Alt ||| Keys.Enter)
                check (not search.ShortcutOffered && search.ShortcutEditor.IsNone && search.FooterNote.IsNone)
                    "Tag search offered shortcut editing"
            let emptyBrowser = palette (BrowseTags None)
            check (not emptyBrowser.ScopeLineShown) "Empty tag search kept a redundant heading"
            check (emptyBrowser.Message=tr Strings.Tags.empty && not (emptyBrowser.Message.Contains "Ctrl+T")) "Invalid empty tag hint"
            checkSearchOnly emptyBrowser
            render "empty-search"
            emptyBrowser.Close()
            let manager = palette (ManageTags a)
            check (manager.Results.IsEmpty && manager.Message=tr Strings.Tags.empty && (addButton()).AccessibleName=tr Strings.Tags.create)
                "The empty manager must still offer New tag"
            render "manage-empty"
            clickControl(addButton())
            manager.Answered <- "Scratch"
            manager.Answer()
            check (manager.Depth=2 && manager.Results.IsEmpty && (addButton()).AccessibleName=tr Strings.TabMenu.addExisting)
                "New tag did not open its empty window list"
            clickBack()
            clickTagButton "Scratch" DeleteGlyph
            check (not manager.IsClosed && manager.Results.IsEmpty) "Deleting the final tag should leave New tag available"
            manager.Close()
            let editor = palette (EditTags [a;b])
            choose editor (tr Strings.Tags.create)
            check editor.AskBox.IsSome "New tag did not ask for a name"
            editor.Answered <- "Project A"
            editor.Answer()
            let tag = service.Snapshot.tags.Head
            check (WindowTags.onWindow service.Snapshot a=[tag] && WindowTags.onWindow service.Snapshot b=[tag]) "Creating a tag did not apply it to the selection"
            let extra = palette (CreateTag [b;c])
            check extra.AskBox.IsSome "The fallback command should open the name editor directly"
            extra.Answered <- "Review"
            extra.Answer()
            let review = service.Snapshot.tags |> List.find(fun t -> t.tagName="Review")
            let created =
                Localization.setPreference "zh"
                service.Run(ToggleTag(tag.tagId,[a;b]))
                try switcherMembership api service controller review b c d
                finally
                    service.Run(ToggleTag(tag.tagId,[a;b]))
                    Localization.setPreference (unbox (api.getValue "language"))
            service.Run(SetAltTabScope [ScopeTag (WindowTags.byName created service.Snapshot).Value.tagId])
            let manage = palette (ManageTags a)
            check (captions manage |> List.contains created) "The new switcher tag is missing from Manage tags"
            clickTagButton created DeleteGlyph
            manage.Close()
            wait "Deleting the active tag did not restore native switching" (fun () ->
                service.AltTabScope.IsEmpty && (controller()).IsNone)
            let all = tr Strings.AppRules.allWindows
            check (service.CreateAndAssign(all,[d]).IsNone) "Could not create a tag named after the reset row"
            let sameName = (WindowTags.byName all service.Snapshot).Value
            execute "alt-tab-scope" (Some("#"+all))
            wait "An explicit tag name selected the reset row" (fun () -> service.AltTabScope=[ScopeTag sameName.tagId])
            execute "alt-tab-scope" (Some all)
            wait "A tag with the same name hid the reset row" (fun () -> service.AltTabScope.IsEmpty)
            let cleanup = palette (ManageTags a)
            clickTagButton all DeleteGlyph
            cleanup.Close()
            let scopePalette() =
                execute "alt-tab-scope" None
                wait "The scope command did not open its searchable choices" (fun () -> current().IsSome)
                current().Value
            let picker = scopePalette()
            check (captions picker=[all;tag.tagName;review.tagName] && picker.Selected.Value.title=all)
                "Alt+Tab should initially offer all windows followed by each tag"
            choose picker review.tagName
            wait "Choosing a tag did not temporarily enable Alt+Tab" (fun () ->
                service.AltTabScope=[ScopeTag review.tagId] && (controller()).IsSome)
            check (targets()=set[b;c] && not service.Focusing && api.getValue("replaceAltTab")=box false)
                "Alt+Tab changed focus, the saved preference or the selected members"
            picker.Close()
            service.Run(ToggleTag(review.tagId,[c]))
            wait "Alt+Tab retained a removed window" (fun () -> targets()=set[b])
            checkScopedKeys (Some b)
            service.Run(ToggleTag(review.tagId,[b]))
            wait "Alt+Tab fell back to unrelated windows when its tag became empty" (fun () -> (targets()).IsEmpty)
            checkScopedKeys None
            service.Run(ToggleTag(review.tagId,[b;c]))
            wait "Alt+Tab forgot the scope when members returned" (fun () -> targets()=set[b;c])
            let pickedScope = scopePalette()
            check (pickedScope.Selected.Value.title=review.tagName && WindowTags.altTabName service=Some review.tagName)
                "The Alt+Tab menu did not identify the active tag"
            render "alt-tab-scope"
            choose pickedScope all
            pickedScope.Close()
            wait "All windows did not hand Alt+Tab back to Windows" (fun () -> service.AltTabScope.IsEmpty && (controller()).IsNone)
            api.setValue("replaceAltTab",box true)
            wait "Normal Alt+Tab replacement did not start" (fun () -> (controller()).IsSome)
            let normal = (controller()).Value
            setScope (Some tag.tagId)
            check (targets()=set[a;b]) "Switching scope returned stale windows"
            setScope None
            check (obj.ReferenceEquals(normal,(controller()).Value) && api.getValue("replaceAltTab")=box true)
                "Clearing a tag removed the user's regular Alt+Tab replacement"
            api.setValue("replaceAltTab",box false)
            wait "Normal Alt+Tab replacement did not stop" (fun () -> (controller()).IsNone)
            let color = palette (ManageTags b)
            checkEditor color
            check (captions color=["Project A";"Review"]) "A tag was preselected instead of offering all tags"
            render "edit-list"
            color.Query <- "rev"
            check (captions color=["Review"]) "Filtering the editor did not narrow the list"
            clickTagButton review.tagName EditGlyph
            check (color.Depth=2 && color.ScopeLineShown && (editorList()).RowActions.IsEmpty)
                "The pencil did not open the filtered tag's actions or left the list buttons visible"
            render "direct-options"
            let picked,popup = pickColor color "#494949"
            render "color-editor"
            let tint() = (WindowTags.find review.tagId service.Snapshot).Value.tintColor.ToArgb()
            check (tint()=picked && color.AskBox.IsSome) "A tag color needed an extra confirmation"
            popup.Close(ToolStripDropDownCloseReason.Keyboard)
            wait "Esc did not return from the picker to the tag editor" (fun () -> color.Depth=2 && color.AskBox.IsNone)
            check (not color.IsClosed && tint()=picked &&
                   (color.RowNotes |> List.exists(fun (_,detail) -> detail="#494949"))) "The live color went stale on returning"
            clickBack()
            check (color.Depth=1 && color.Query="rev" && color.Selected.Value.title=review.tagName &&
                   (editorList()).Roots.[0].Swatch.Value.ToArgb()=picked) "Returning to tags lost the filter, selection or live color"
            color.Query <- ""
            clickTagButton review.tagName EditGlyph
            choose color (tr Strings.Tags.color)
            let input = color.AskBox.Value :?> SettingsColorInput
            (colorPopup input).Close()
            input.TextBox.Focus() |> ignore
            color.Answered <- "#1685"
            check (tint()=picked) "An incomplete color code changed the tag"
            color.Answered <- "#168567"
            check (tint()=Color.FromArgb(22,133,103).ToArgb()) "A complete tag color code was not applied immediately"
            WinUserApi.SendMessage(input.TextBox.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.Escape),IntPtr.Zero) |> ignore
            check (not color.IsClosed && color.Depth=2 && color.AskBox.IsNone && tint()=Color.FromArgb(22,133,103).ToArgb())
                "Esc in the code field lost the live tag color"
            color.Close()
            let review = (WindowTags.find review.tagId service.Snapshot).Value
            check (review.tintColor.ToArgb()=Color.FromArgb(22,133,103).ToArgb()) "Tag color edit did not reach the tag"
            Services.program.toggleSearch None
            wait "Window search did not open" (fun () -> current() |> Option.exists(fun form -> form.HasWindows))
            let windows = current().Value
            windows.Query <- "Project A"
            windows.Press(Keys.Control ||| Keys.T)
            check (not windows.IsClosed && not windows.IsTagSearch && windows.ShortcutOffered &&
                   (windows.Results |> List.map(fun row -> row.hwnd) |> set)=set [a;b])
                "Ordinary search should match tag names and retain window shortcuts without opening tag actions"
            render "window-search"
            windows.Query <- "#"
            check (not windows.ScopeLineShown) "The expanded tag list kept the window scopes"
            windows.Query <- ""
            check windows.ScopeLineShown "Clearing a tag query did not restore the window scopes"
            windows.Query <- "#Review"
            checkSearchOnly windows
            windows.Press(Keys.Control ||| Keys.Enter)
            check (not service.Focusing) "A filtered window search started focus mode"
            windows.Close()
            let previousLanguage = api.getValue "language"
            let previousMode = api.getValue "tabThemeMode"
            // A long Add caption or prompt can need more space than the longest command.
            for language in ["de";"fr"] do
                Localization.setPreference language
                checkFirstTagLayout language
            for language,mode in ["zh","light";"en","dark"] do
                api.setValue("language",box language)
                api.setValue("tabThemeMode",box mode)
                Localization.setPreference language
                check (tr Strings.Tags.titleMenu=(if language="zh" then "标记" else "Tags")) "Tag menu has a redundant window prefix"
                checkFirstTagLayout mode
                let manager = palette (ManageTags a)
                let list = editorList()
                let firstRow = (list.RowBounds list.Roots.[0]).Value
                for point in [Pt(Dpi.scale 60,firstRow.Top+firstRow.Height/2)
                              tagButton list "Project A" EditGlyph
                              tagButton list "Project A" DeleteGlyph] do
                    sendAt list.Handle WindowMessages.WM_MOUSEMOVE point
                    check (list.Cursor=Cursors.Hand) "Tag rows and their actions should share the hand cursor"
                sendAt list.Handle WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale 60,list.Height-1))
                check (list.Cursor=Cursors.Default) "Blank space below the tags should not be clickable"
                checkTagHeader manager (mode+"-overview") |> ignore
                manager.ChooseRow (manager.Results |> List.find(fun row -> row.title="Project A")).hwnd
                check manager.ShortcutOffered "Tag shortcuts should still be available in Manage tags"
                choose manager "Project A"
                check (set (captions manager)=set ["Tag fixture 1";"Tag fixture 2"] &&
                       (editorList()).RowActions=[RemoveGlyph] && (addButton()).AccessibleName=tr Strings.TabMenu.addExisting)
                    "A tag should lead straight to the member list with add and remove controls"
                render (mode+"-manage")
                clickControl (checkTagHeader manager (mode+"-members"))
                check (not manager.IsClosed && manager.Depth=1) "Esc should return one level from the member list"
                clickControl (checkTagHeader manager (mode+"-root"))
                check manager.IsClosed "Esc should exit the tag manager at the top level"
                let browser = palette (BrowseTags None)
                let list =
                    Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible)
                    |> Seq.collect(fun form -> form.Controls |> Seq.cast<Control>)
                    |> Seq.pick(function :? SettingsTreeList as list when list.Visible -> Some list | _ -> None)
                let first = list.Roots.[0]
                let box = list.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? SettingsSearchBox)
                check (not browser.ScopeLineShown && list.Top=box.Bottom+Dpi.scale 6)
                    "The tag list should start directly below the search box"
                checkSearchOnly browser
                check (list.Parent.Controls |> Seq.cast<Control> |> Seq.forall(fun c -> c.Dock<>DockStyle.Bottom || c.Height=0))
                    "Tag search left space for an editing footer"
                let handles() = browser.Results |> List.map(fun row -> row.hwnd)
                check (list.Roots.Count=2 && list.Roots |> Seq.forall(fun row ->
                    row.Expanded && row.Children.Count=2 && row.value 1=tr (Strings.TabSearch.windows 2))) "Tags did not open expanded with matching counts"
                check (browser.Results.Length=6 && set (handles().[1..2])=set [a;b] && set (handles().[4..5])=set [b;c])
                    "A shared window is missing or in the wrong tag"
                render (mode+"-list")
                check (browser.Query="" && first.Text="Project A" && list.Roots.[1].Text="Review") "Browse exposed search syntax"
                let point = Pt(Dpi.scale 86,(list.RowBounds first).Value.Top+Dpi.scale 12)
                sendAt list.Handle WindowMessages.WM_RBUTTONDOWN point
                sendAt list.Handle WindowMessages.WM_RBUTTONUP point
                check (not browser.IsClosed && first.Expanded) "A right click opened tag actions in the search"
                let leftClick point =
                    sendAt list.Handle WindowMessages.WM_LBUTTONDOWN point
                    sendAt list.Handle WindowMessages.WM_LBUTTONUP point
                leftClick point
                check (not first.Expanded && browser.Results.Length=4) "Clicking the tag name did not fold its members"
                leftClick (Pt(Dpi.scale 16,point.y))
                check (first.Expanded && browser.Results.Length=6) "Clicking the chevron toggled the tag twice"
                browser.Press Keys.Down
                check (browser.Selected.Value.hwnd=handles().[1]) "Down skipped the first expanded member"
                browser.Press Keys.Up
                browser.Accept()
                check (browser.Results.Length=4 && not first.Expanded) "Enter did not collapse just the chosen tag"
                browser.Accept()
                check (browser.Results.Length=6 && first.Expanded) "A collapsed tag did not reopen"
                browser.Query <- "Project A"
                check (not browser.ScopeLineShown) "Typing a tag name brought back the heading"
                check (browser.Results.Length=3 && browser.Results.Head.title="Project A" && set (handles().Tail)=set [a;b])
                    "Entering the tag name did not show all its members"
                render (mode+"-members")
                browser.Query <- "fixture 2"
                checkSearchOnly browser
                check (browser.Results.Length=4 && handles().[1]=b && handles().[3]=b && browser.Selected.Value.hwnd=b)
                    "Searching by window did not find both occurrences or select the matching window"
                check (list.Roots |> Seq.forall(fun root -> root.value 1=tr (Strings.TabSearch.windows 1)))
                    "Filtered member counts were stale"
                let memberRow = list.Roots.[0].Children.[0]
                leftClick (Pt(point.x,(list.RowBounds memberRow).Value.Top+Dpi.scale 12))
                check (browser.IsClosed && current().IsNone) "Clicking a member did not switch straight to the window"
            api.setValue("language",previousLanguage)
            api.setValue("tabThemeMode",previousMode)
            Localization.setPreference (unbox<string> previousLanguage)
            let direct = palette (BrowseTags(Some tag.tagId))
            check direct.ScopeLineShown "A single tag lost its count and back navigation"
            checkSearchOnly direct
            check (direct.Query="" && (direct.Results |> List.map(fun row -> row.hwnd) |> set)=set [a;b]) "Opening a tag from its name exposed a query or lost its scope"
            direct.Query <- "#Review"
            check (direct.Results |> List.map(fun row -> row.hwnd)=[b]) "Tag intersection on live windows"
            direct.Query <- ""
            direct.Press(Keys.Back)
            check (not direct.ScopeLineShown) "Returning to the expanded tags left an empty heading"
            check (direct.Query="" && direct.Results.Length=6 && direct.Results.Head.title="Project A") "Backspace did not return to expanded tags"
            direct.Query <- "#\"Project A\" #Review"
            check direct.ScopeLineShown "An explicit tag filter lost its navigation"
            check (direct.Results |> List.map(fun row -> row.hwnd)=[b]) "Legacy pasted tag queries no longer work"
            clickBack()
            check (not direct.IsClosed && not direct.ScopeLineShown && direct.Results.Length=6)
                "The back button did not return to the expanded tags"
            direct.Close()
            WinUserApi.EnableWindow(c,false) |> ignore
            try
                let limited = palette (BrowseTags None)
                let reviewRows = limited.Results |> List.skipWhile(fun row -> row.title<>"Review")
                check (reviewRows.Head.program=tr (Strings.TabSearch.windows 1) && (reviewRows.Tail |> List.map(fun row -> row.hwnd))=[b])
                    "Tag search counted or listed an unavailable window"
                limited.Close()
            finally WinUserApi.EnableWindow(c,true) |> ignore
            setScope (Some review.tagId)
            let menu = properties review.tagId b
            check (captions menu=List.map tr [Strings.Tags.rename;Strings.Tags.color;Strings.Tags.rules;Strings.Tags.delete])
                "Tag properties included unrelated window operations"
            render "options"
            choose menu (tr Strings.Tags.delete)
            check (service.AltTabScope.IsEmpty && (controller()).IsNone) "Deleting the active tag left Alt+Tab trapped"
            check (menu.Depth=1 && captions menu=[tag.tagName]) "Deleting from tag details did not return directly to the list"
            menu.Close()
            check (WindowTags.onWindow service.Snapshot b=[tag]) "Deleting one tag removed another"
            let search = palette (BrowseTags None)
            check (search.Query="" && search.Results.Length=3) "Tag browser missing members"
            search.Query <- "2"
            check (search.Results.Tail |> List.map(fun row -> row.hwnd)=[b]) "Tag and window title filtering"
            search.Query <- ""
            search.Press(Keys.Control ||| Keys.Enter)
            check (not search.IsClosed && not service.Focusing && search.Results.Length=1) "Ctrl+Enter should only fold the selected tag"
            search.Close()
            let savedSettings = api.root.ToString()
            execute "alt-tab-scope" (Some tag.tagName)
            wait "Command line did not select Alt+Tab by tag name" (fun () -> service.AltTabScope=[ScopeTag tag.tagId])
            check (api.root.ToString()=savedSettings) "A temporary Alt+Tab tag was persisted to settings"
            let options = properties tag.tagId a
            choose options (tr Strings.Tags.rename)
            options.Answered <- "Research"
            options.Answer()
            check ((WindowTags.onWindow service.Snapshot a).Head.tagName="Research") "Rename lost membership"
            check (WindowTags.altTabName service=Some "Research" && targets()=set[a;b])
                "Renaming a tag lost its Alt+Tab scope"
            check (not options.IsClosed && options.Depth=2) "Renaming closed Manage tags"
            choose options (tr Strings.Tags.rules)
            choose options (tr Strings.Tags.title)
            options.Answered <- "fixture 3"
            options.Answer()
            check (not options.IsClosed && options.Depth=2) "Adding a rule lost the selected tag"
            clickBack()
            check (captions options=["Research"] && options.Selected.Value.title="Research")
                "Editing a tag left its previous name or selection in the manager"
            options.Close()
            let hasTag hwnd = WindowTags.onWindow service.Snapshot hwnd |> List.exists(fun t -> t.tagId=tag.tagId)
            check (hasTag c && not(hasTag d)) "Automatic title rule missed a live window"
            check (targets()=set[a;b;c]) "Alt+Tab did not apply a new automatic rule"
            let menu = palette (ManageTags a)
            menu.Query <- "res"
            choose menu "Research"
            check (set (captions menu)=set ["Tag fixture 1";"Tag fixture 2";"Tag fixture 3"])
                "Member list included windows outside the tag"
            menu.Query <- "fixture 3"
            clickTagButton "Tag fixture 3" RemoveGlyph
            check (not(hasTag c) && not menu.IsClosed && menu.Results.IsEmpty && menu.Query="fixture 3" && WinUserApi.IsWindow c)
                "Removing a member closed a window or lost the query"
            check (targets()=set[a;b]) "A manual exclusion did not override an automatic Alt+Tab match"
            execute "alt-tab-scope" (Some(tr Strings.AppRules.allWindows))
            wait "All windows from the command line did not reset Alt+Tab" (fun () -> service.AltTabScope.IsEmpty && (controller()).IsNone)
            menu.Query <- ""
            clickControl(addButton())
            check (menu.Results |> List.forall(fun row -> not (List.contains row.title ["Tag fixture 1";"Tag fixture 2"])))
                "The manager offered to add an existing member"
            check ((editorList()).RowActions=[AddGlyph]) "Missing add buttons"
            render "manage-add"
            menu.Query <- "fixture"
            service.Run(ToggleTag(tag.tagId,[c]))
            choose menu "Tag fixture 3"
            check (hasTag c && not menu.IsClosed && menu.Query="fixture" && not(List.contains "Tag fixture 3" (captions menu)))
                "Add toggled off an existing member or failed to refresh the open picker"
            clickTagButton "Tag fixture 4" AddGlyph
            check (hasTag d && menu.Depth=3 && not(List.contains "Tag fixture 4" (captions menu))) "Repeated add failed"
            clickBack()
            check (menu.Depth=2 && menu.Query="" && menu.Results.Length=4) "Back left the tag's members stale"
            service.Run(ToggleTag(tag.tagId,[c]))
            clickTagButton "Tag fixture 3" RemoveGlyph
            clickTagButton "Tag fixture 4" RemoveGlyph
            check (not(hasTag c || hasTag d) && hasTag a && hasTag b) "Remove added a window back or affected other members"
            clickBack()
            check (menu.Query="res" && menu.Selected.Value.title="Research" && menu.Results.Head.program=tr (Strings.TabSearch.windows 2))
                "Returning to tags lost the filter, selection or fresh count"
            choose menu "Research"
            choose menu "Tag fixture 1"
            wait "A member click should switch windows and close the manager" (fun () -> menu.IsClosed && current().IsNone)
            let menu = properties tag.tagId a
            choose menu (tr Strings.Tags.rules)
            choose menu (tr Strings.Tags.removeRule)
            choose menu (tr Strings.Tags.removeRule)
            check (service.Snapshot.tags.Head.rules.IsEmpty && hasTag a && hasTag b) "Removing the rule disturbed manual tags"
            let key = WindowTags.key tag.tagId
            let chord = SettingsShortcut.encode(Keys.Control ||| Keys.Shift ||| Keys.Alt ||| Keys.F11)
            check (Services.program.setHotKey key chord) "Could not register a tag shortcut"
            check (Services.program.getHotKey key=chord && (Commands.anyHolderOf "" chord).Value.key=key && (Commands.anyHolderOf key chord).IsNone) "Tag shortcut not accounted for in conflicts"
            settings.Flush() |> ignore
            let persisted = WindowTags.read WindowCustomizations.identity (File.ReadAllText(settings.path) |> JObject.Parse)
            check (persisted=service.Snapshot) "Settings on disk did not restore the current tags and shortcut"
            check (Services.program.setHotKey key 0 && (Commands.anyHolderOf "" chord).IsNone) "Could not release tag shortcut"
            let minimize h = WinUserApi.ShowWindowAsync(h,ShowWindowCommands.SW_SHOWMINNOACTIVE) |> ignore
            let small = WinUserApi.IsIconic
            minimize e
            wait "Initial minimize" (fun () -> small e)
            // The zoom bit can change before the foreign UI thread commits its
            // new bounds. Capture the baseline only once both have arrived.
            let work = Screen.FromHandle(d).WorkingArea
            WinUserApi.ShowWindowAsync(d,ShowWindowCommands.SW_SHOWMAXIMIZED) |> ignore
            wait "Initial maximize" (fun () ->
                let bounds = OS().windowFromHwnd(d).bounds
                WinUserApi.IsZoomed d && bounds.width>=work.Width && bounds.height>=work.Height)
            let background() = [c;d;e] |> List.map(fun hwnd -> (OS().windowFromHwnd hwnd).bounds,small hwnd,WinUserApi.IsZoomed hwnd)
            let beforeMask = background()
            let above (front:IntPtr) back =
                let order = Win32Helper.GetWindowsInZOrder()
                let index hwnd = order |> Array.tryFindIndex ((=) hwnd)
                match index front,index back with Some i,Some j -> i<j | _ -> false
            let masked() =
                (shown "FocusShade").Length=Screen.AllScreens.Length && expandedBar()
            let shadeFor hwnd =
                let area = Screen.FromHandle(hwnd).WorkingArea
                shown "FocusShade" |> List.find(fun layer -> layer.Bounds=area)
            let runFocus id hwnd =
                let action = command id
                check (action.enabled hwnd) (id+" unavailable")
                action.run hwnd |> ignore
            runFocus "focus-mode" a
            wait "Shortcut did not focus a loose window" (fun () -> masked() && service.Focusing && above a (shadeFor a).Handle)
            let originalShade = shadeFor a
            let screen = Screen.FromHandle a
            let work = screen.WorkingArea
            let scale = Dpi.scaleAt (Dpi.forMonitor a)
            let bottomRight = (bar()).Location
            check ((bar()).Right=work.Right-scale 12 && (bar()).Bottom=work.Bottom)
                "The bar did not start at the bottom right"
            let view = bar()
            let dots = Pt(scale 12,view.Height/2)
            let plain = Pt(view.Width/2,view.Height-scale 4)
            sendAt view.Handle WindowMessages.WM_MOUSEMOVE dots
            check (view.Cursor=Cursors.SizeAll) "The six drag dots lost the move cursor"
            sendAt view.Handle WindowMessages.WM_MOUSEMOVE plain
            check (view.Cursor=Cursors.Default) "Blank space on the bar still has a move cursor"
            sendAt view.Handle WindowMessages.WM_LBUTTONDOWN plain
            sendAt view.Handle WindowMessages.WM_MOUSEMOVE (Pt(plain.x-scale 30,plain.y-scale 14))
            sendAt view.Handle WindowMessages.WM_LBUTTONUP plain
            check (view.Location=bottomRight) "An accidental press outside the grip moved the bar"
            for child in view.Controls |> Seq.cast<Control> |> Seq.filter(fun child -> child.Visible) do
                let middle = child.PointToScreen(Point(child.Width/2,child.Height/2))
                check (child.Cursor=Cursors.Hand && WinUserApi.WindowFromPoint(middle.Pt.POINT)=child.Handle)
                    (child.Name+" no longer receives pointer input on the focus bar")
            let proposed = Point(work.Left+scale 37,work.Top+scale 40)
            let active = WinUserApi.GetForegroundWindow()
            dragTo (bar()) proposed false
            check ((bar()).Location=bottomRight && (settings.readJson.getObject "focusBarPosition").IsNone &&
                   WinUserApi.GetForegroundWindow()=active) "Losing capture moved the bar, stole focus or saved an unfinished drag"
            let timerButton() = buttons "FocusTimer" |> List.exactlyOne
            let progressAt (text:string) =
                let button = timerButton()
                button.Text=text && button.AccessibleName.Contains(text)
            let focusPopup name = Win32Helper.GetWindowsInZOrder() |> Array.tryPick(fun hwnd ->
                match Control.FromHandle hwnd with
                | :? ThemedContextMenu as menu when menu.Visible && menu.Name=name -> Some menu
                | _ -> None)
            let timerMenu() = focusPopup "FocusTimerMenu"
            let exitMenu() = focusPopup "FocusExitMenu"
            let openExit (surface:Form) (at:Pt) =
                let foreground = WinUserApi.GetForegroundWindow()
                sendAt surface.Handle WindowMessages.WM_LBUTTONDOWN at
                Application.DoEvents()
                check (surface.Visible && (exitMenu()).IsNone) "The mask reacted before button-up"
                sendAt surface.Handle WindowMessages.WM_LBUTTONUP at
                wait "Clicking the mask did not offer to exit" (fun () -> (exitMenu()).IsSome)
                let popup = (exitMenu()).Value
                let point = surface.PointToScreen at.Point
                check (popup.Items.Count=1 && popup.Items.[0].Text=tr Strings.Tags.stop.caption &&
                       WinUserApi.GetForegroundWindow()=foreground)
                    "The mask should offer just Exit focus mode without taking keyboard focus"
                check (surface.Bounds.Contains popup.Bounds && not (popup.Bounds.Contains point) &&
                       min (abs (popup.Left-point.X)) (abs (popup.Right-point.X))<=Dpi.scale 16 &&
                       min (abs (popup.Top-point.Y)) (abs (popup.Bottom-point.Y))<=Dpi.scale 16)
                    (sprintf "Exit menu %A did not fit beside %A on %A" popup.Bounds point surface.Bounds)
                popup
            let openClock invoke =
                invoke()
                wait "The timer menu did not open" (fun () -> (timerMenu()).IsSome)
                let menu = (timerMenu()).Value
                check (menu.Items.Count=2 && not (menu.Bounds.IntersectsWith((bar()).Bounds)) &&
                       (Screen.FromHandle((bar()).Handle)).WorkingArea.Contains(menu.Bounds))
                    "The two-row timer menu must fit beside the controls"
                menu
            let timerIcon name label =
                let icon = buttons name |> List.exactlyOne
                let middle = icon.PointToScreen(Point(icon.Width/2,icon.Height/2))
                check (icon.Visible && icon.Cursor=Cursors.Hand && icon.AccessibleName=tr label &&
                       icon.Width>=scale 24 && WinUserApi.WindowFromPoint(middle.Pt.POINT)=icon.Handle)
                    ("Missing or unreachable timer action "+name)
                icon
            let clickTimerIcon name label =
                clickControl (timerIcon name label)
                check ((timerMenu()).IsNone) "An inline timer button opened a menu"
            let timerAction (index:int) label =
                let menu = openClock (fun () -> clickButton "FocusTimer")
                let row = menu.Items.[index]
                check (row.Text=tr label) ("Unexpected timer command "+row.Text)
                row.PerformClick()
                wait "Timer command menu stayed open" (fun () -> menu.IsDisposed)
            let timerFields (menu:ThemedContextMenu) =
                let field = (menu.Items.[0] :?> ToolStripControlHost).Control
                let input = field.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as box -> Some box | _ -> None)
                let submit = field.Controls |> Seq.cast<Control> |> Seq.pick(function :? Button as b -> Some b | _ -> None)
                check ((timerButton()).Text=tr Strings.FocusTimer.timer && input.AccessibleName=tr Strings.FocusTimer.minutes &&
                       submit.Visible && submit.Text=tr Strings.FocusTimer.start && menu.Items.[1].Text=tr Strings.FocusTimer.pomodoro)
                    "Expected a minutes field and one Pomodoro action"
                wait "The minutes field needs an extra click" (fun () -> input.Focused)
                input,submit
            let clockMenu = openClock (fun () -> runFocus "focus-timer" a)
            let input,submit = timerFields clockMenu
            renderControl "timer-menu" clockMenu
            let menuHeight = clockMenu.Height
            input.Text <- "0"
            submit.PerformClick()
            check (clockMenu.Visible && input.AccessibleDescription=tr Strings.FocusTimer.range) "Invalid time started a countdown"
            check (clockMenu.Height>menuHeight && clockMenu.Bottom<=(bar()).Top && input.Focused) "The error overlapped the bar or lost the editor"
            renderControl "timer-invalid" clockMenu
            WinUserApi.PostMessage(input.Handle,WindowMessages.WM_CHAR,IntPtr(int '2'),1n) |> ignore
            wait "Typing did not replace the invalid duration" (fun () -> input.Text="2" && input.AccessibleDescription="" && clockMenu.Height=menuHeight)
            WinUserApi.PostMessage(input.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
            WinUserApi.PostMessage(input.Handle,WindowMessages.WM_KEYUP,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
            wait "Enter did not start a countdown" (fun () -> clockMenu.IsDisposed && progressAt "02:00")
            wait "The clock stalled" (fun () -> progressAt "01:59")
            clickTimerIcon "FocusTimerToggle" Strings.FocusTimer.pause
            let paused = (timerButton()).AccessibleName
            renderControl "timer-paused" (bar())
            let beforeDrop = WinUserApi.GetForegroundWindow()
            dragTo (bar()) proposed true
            let saved = FocusPlacement.read settings.readJson
            let dropped = List.exactlyOne (shown "FocusHandle")
            check (dropped.Location=proposed && dropped.AccessibleName=paused && saved.displayName=screen.DeviceName &&
                   WinUserApi.GetForegroundWindow()=beforeDrop && (timerMenu()).IsNone)
                (sprintf "Dragging interrupted the timer or missed the drop at %A, got %A and %A" proposed dropped.Bounds saved)
            settings.Flush() |> ignore
            check (FocusPlacement.read (JObject.Parse(File.ReadAllText settings.path))=saved)
                "The completed drag was not written to the isolated settings file"
            runFocus "focus-timer" a
            wait "The timer command did not expand the dropped handle" expandedBar
            check ((timerMenu()).IsNone && (timerButton()).AccessibleName=paused)
                "The timer command opened a second menu or resumed a paused countdown"
            timerIcon "FocusTimerToggle" Strings.FocusTimer.resume |> ignore
            runFocus "add-to-focus" c
            wait "Quick add replaced the original window" (fun () ->
                masked() && (buttons "FocusItem").Length=2 && above a originalShade.Handle && above c originalShade.Handle)
            runFocus "peek-focus" IntPtr.Zero
            wait "Palette peek did not reveal the desktop" (fun () ->
                service.Focusing && originalShade.Opacity=0.0 && (shown "FocusBar").IsEmpty)
            wait "Palette peek did not restore the same session" (fun () ->
                masked() && (buttons "FocusItem").Length=2 && abs(originalShade.Opacity-0.75)<0.01)
            let expected,_ = FocusPlacement.locations work scale (bar()).Size (FocusPlacement.handleSize scale) saved
            check ((timerButton()).AccessibleName=paused && (bar()).Location=expected && (bar()).Left<work.Left+work.Width/4)
                "Adding a window or peeking lost the paused countdown or moved the bar to the default corner"
            clickTimerIcon "FocusTimerToggle" Strings.FocusTimer.resume
            wait "Resume did not restart the countdown" (fun () -> (timerButton()).AccessibleName<>paused)
            clickTimerIcon "FocusTimerStop" Strings.FocusTimer.stop
            check (service.Focusing && (timerButton()).Text=tr Strings.FocusTimer.timer) "Stopping the clock ended focus"
            timerAction 1 Strings.FocusTimer.pomodoro
            wait "Pomodoro did not start immediately" (fun () -> progressAt "25:00")
            renderControl "timer-running" (bar())
            wait "Timer not visible when collapsed" (fun () ->
                shown "FocusHandle" |> List.exists(fun h -> h.AccessibleName.Contains("24:")))
            let timerHandle = List.exactlyOne (shown "FocusHandle")
            check (timerHandle.Cursor=Cursors.Default) "The collapsed timer shows a move cursor"
            renderControl "timer-handle" timerHandle
            let nearBottom = Point(work.Right-timerHandle.Width-scale 12,work.Bottom-timerHandle.Height)
            sendAt timerHandle.Handle WindowMessages.WM_MOUSEMOVE (Pt(scale 12,timerHandle.Height/2))
            check ((shown "FocusBar").IsEmpty) "The hover left no time to grab the small handle"
            dragTo timerHandle nearBottom true
            let placed = FocusPlacement.read settings.readJson
            check (timerHandle.Visible && timerHandle.Location=nearBottom && (timerMenu()).IsNone &&
                   placed.down=FocusPlacement.bottomRight.down && placed.across=FocusPlacement.bottomRight.across)
                (sprintf "Dragging the small clock triggered a click or missed the corner, got %A and %A" timerHandle.Bounds placed)
            clickControl timerHandle
            wait "Clicking the handle did not reveal the inline controls" expandedBar
            check ((timerMenu()).IsNone) "The handle opened another timer menu"
            timerIcon "FocusTimerToggle" Strings.FocusTimer.pause |> ignore
            runFocus "focus-mode" IntPtr.Zero
            wait "Shortcut could not exit over the desktop" (fun () -> not service.Focusing && noTools())
            check (background()=beforeMask) "Peek or quick add moved a background window"
            // A native always-on-top tool stays usable. No shade should inherit
            // that bit, even when the tool itself is the only selected window.
            let pinned = OS().windowFromHwnd c
            pinned.makeTopMost()
            wait "The test tool was not on top" (fun () -> pinned.isTopMost)
            check ((command "focus-window").enabled c && (command "edit-window-tags").enabled c && not(Services.filter.isAppWindow c))
                "A pinned app should remain taggable and focusable without changing automatic tabbing"
            service.Run(ToggleTag(tag.tagId,[c]))
            wait "Pinned windows did not appear in a virtual group" (fun () ->
                hasTag c && (FocusDesktop.frames None |> List.exists(fun frame -> List.contains c frame.handles)))
            service.Run(ToggleTag(tag.tagId,[c]))
            wait "Removing a tag unpinned its window" (fun () -> not(hasTag c) && pinned.isTopMost)
            setScope (Some tag.tagId)
            service.Run(StartFocus(FocusGroup c))
            wait "A pinned target was covered by its mask" (fun () ->
                masked() && (shown "FocusShade" |> List.forall(fun shade ->
                    pinned.isTopMost && above c shade.Handle && not(OS().windowFromHwnd(shade.Handle).isTopMost))))
            check ((timerButton()).Text=tr Strings.FocusTimer.timer && (bar()).Right=work.Right-scale 12)
                "A new focus session should retain placement and clear the timer"
            check (service.AltTabScope=[ScopeTag tag.tagId] && not ((targets()).Contains c))
                "Starting focus overwrote the independent Alt+Tab scope"
            service.Run(StartFocus(FocusGroup a))
            wait "An unrelated pinned window was changed" (fun () ->
                masked() && pinned.isTopMost && above c (shadeFor c).Handle && above a (shadeFor a).Handle)
            service.Run EndFocus
            wait "End focus did not remove the pinned window's overlay" (fun () -> not service.Focusing && noTools())
            check (service.AltTabScope=[ScopeTag tag.tagId]) "Ending focus cleared Alt+Tab scope"
            setScope None
            check pinned.isTopMost "Exit reset a pinned window"
            let afterPin = background()
            check (beforeMask=afterPin) (sprintf "A pinned session changed placement from %A to %A" beforeMask afterPin)
            pinned.makeNotTopMost()
            wait "Test tool stayed pinned" (fun () -> not pinned.isTopMost)
            check (not service.FollowingScope && not ((command "follow-alt-tab-scope").enabled a))
                "Follow should be off until a scope is chosen"
            setScope (Some tag.tagId)
            runFocus "follow-alt-tab-scope" a
            wait "Follow did not start with the scoped tag" (fun () ->
                service.FollowingScope && masked() && (buttons "FocusItem").Length=1 && above a (shadeFor a).Handle && above b (shadeFor a).Handle)
            let followedShade = shadeFor a
            service.Run(ToggleTag(tag.tagId,[c]))
            wait "Focus did not follow live tag membership" (fun () -> above c followedShade.Handle)
            service.Run(ToggleTag(tag.tagId,[c]))
            wait "A removed window remained above the shade" (fun () -> above followedShade.Handle c)
            check (service.CreateAndAssign("Follow fixture",[b;c]).IsNone) "Cannot create a second source for Follow"
            let second = (WindowTags.byName "Follow fixture" service.Snapshot).Value
            let rules = properties second.tagId a
            choose rules (tr Strings.Tags.rules)
            choose rules (tr Strings.Tags.title)
            rules.Answered <- "follow-title"
            rules.Answer()
            rules.Close()
            service.Run(ToggleAltTabSource(Some (ScopeTag second.tagId)))
            wait "Focus did not follow the second source" (fun () -> masked() && (buttons "FocusItem").Length=2)
            check (shadeFor a=followedShade && (targets()).Count>=2) "An overlapping scope replaced the mask"
            let rename (text:string) = WinUserApi.SendMessage(d,WindowMessages.WM_SETTEXT,IntPtr.Zero,text) |> ignore
            let originalTitle = OS().windowFromHwnd(d).text
            try
                rename (originalTitle+" follow-title")
                wait "A background window matching a new title stayed under the shade" (fun () ->
                    (targets()).Contains d && above d followedShade.Handle)
            finally rename originalTitle
            wait "A window no longer matching the rule stayed above the shade" (fun () ->
                not ((targets()).Contains d) && above followedShade.Handle d)
            service.Run ToggleFollowScope
            wait "Follow could not detach" (fun () -> not service.FollowingScope && service.Focusing)
            setScope None
            check (service.Focusing && (buttons "FocusItem").Length=2) "Changing the detached scope ended manual focus"
            service.Run EndFocus
            wait "Detached session stayed open" (fun () -> not service.Focusing && noTools())
            setScope (Some tag.tagId)
            service.Run ToggleFollowScope
            wait "Second follow session did not start" (fun () -> service.FollowingScope && masked())
            setScope None
            wait "All windows should end only a following session" (fun () -> not service.FollowingScope && not service.Focusing && noTools())
            check (background()=beforeMask) "Follow moved a background window"
            let cleanup = palette (ManageTags a)
            clickTagButton second.tagName DeleteGlyph
            cleanup.Close()
            api.setValue("language",box "zh")
            Localization.setPreference "zh"
            service.Run(StartFocus(FocusTag tag.tagId))
            wait "Default focus did not show a mask per screen and one bar" (fun () -> service.Focusing && masked())
            let layer = shadeFor a
            let describeOrder() =
                let known =
                    [ for hwnd in handles do yield hwnd,OS().windowFromHwnd(hwnd).text
                      for f in shown "FocusShade" do yield f.Handle,"mask"+string f.Bounds
                      for f in shown "FocusBar" do yield f.Handle,"bar" ] |> Map.ofList
                Win32Helper.GetWindowsInZOrder() |> Array.choose(fun hwnd ->
                    known.TryFind hwnd |> Option.map(fun text ->
                        let w = OS().windowFromHwnd hwnd
                        sprintf "%s%s%s%s" text (if w.isTopMost then "(topmost)" else "") (if small hwnd then "(min)" else "")
                            (if WinUserApi.GetForegroundWindow()=hwnd then "(active)" else "")))
            try wait "A tagged window or the background was on the wrong side of the mask" (fun () ->
                    above a layer.Handle && above b layer.Handle && above layer.Handle c && above layer.Handle d)
            with ex -> failwithf "%s. Top to bottom %A" ex.Message (describeOrder())
            for form in (bar())::shown "FocusShade" do
                let window = OS().windowFromHwnd form.Handle
                check (window.hasStyleEx WindowsExtendedStyles.WS_EX_NOACTIVATE && not(window.hasStyleEx WindowsExtendedStyles.WS_EX_TRANSPARENT)) "The focus tool steals focus or passes clicks through"
                check (WinUserApi.SendMessage(form.Handle,WindowMessages.WM_MOUSEACTIVATE,IntPtr.Zero,IntPtr.Zero)=IntPtr(MouseActivateReturnCodes.MA_NOACTIVATE)) "Mouse activation of a focus tool"
            wait "Wrong default mask opacity" (fun () -> shown "FocusShade" |> List.forall(fun form -> abs(form.Opacity-0.75)<0.01))
            check ((buttons "FocusItem").Head.Text="Research" && background()=beforeMask) "The mask changed a background window or lost the tag name"
            api.setValue("focusMaskOpacity",box 101)
            check (api.getValue("focusMaskOpacity")=box 100 && layer.Opacity=1.0) "Full black failed"
            api.setValue("focusMaskOpacity",box 0)
            check (api.getValue("focusMaskOpacity")=box 10 && abs(layer.Opacity-0.1)<0.01) "Invisible mask accepted"
            api.setValue("focusMaskOpacity",box 75)
            renderControl "focus-bar" (bar())
            clickButton "FocusAdd"
            wait "The focus bar did not offer more windows" (fun () -> current().IsSome)
            render "focus-add"
            choose (current()).Value "Tag fixture 3"
            wait "The extra window was not added" (fun () -> masked() && (buttons "FocusItem").Length=2 && above c layer.Handle)
            renderControl "focus-combined" (bar())
            clickControl (List.last(buttons "FocusRemove"))
            wait "Removing a window did not place it under the mask" (fun () ->
                masked() && (buttons "FocusItem").Length=1 && above layer.Handle c && above a layer.Handle && above b layer.Handle)
            check (background()=beforeMask) "Adding and removing a window changed its placement"
            sendAt layer.Handle WindowMessages.WM_LBUTTONDOWN (Pt(25,25))
            sendAt layer.Handle WindowMessages.WM_LBUTTONUP (Pt(layer.Width+1,25))
            Application.DoEvents()
            check (service.Focusing && layer.Visible && (exitMenu()).IsNone) "A cancelled mask click opened the exit menu"
            wait "The bar did not collapse before a mask click" (fun () -> (shown "FocusHandle").Length=1 && (shown "FocusBar").IsEmpty)
            let prompt = openExit layer (Pt(25,25))
            check (service.Focusing && layer.Visible && (shown "FocusBar").IsEmpty)
                "Clicking the mask should wait for a choice beside the pointer"
            renderControl "focus-exit" prompt
            check (OpenMenus.dismissLatest()) "Escape did not reach the exit menu"
            wait "Escape did not dismiss the mask menu" (fun () -> prompt.IsDisposed)
            check (service.Focusing && layer.Visible) "Escape ended focus instead of dismissing the menu"
            let edge = openExit layer (Pt(layer.Width-2,layer.Height-2))
            let other = shown "FocusShade" |> List.tryFind((<>) layer) |> Option.defaultValue layer
            let mutable press = Message.Create(other.Handle,WindowMessages.WM_LBUTTONDOWN,IntPtr(1),IntPtr((30 <<< 16) ||| 40))
            check (Application.FilterMessage(&press) && not edge.Visible) "Another mask press did not dismiss the open menu"
            sendAt other.Handle WindowMessages.WM_LBUTTONUP (Pt(40,30))
            wait "Second click kept the exit menu alive" (fun () -> edge.IsDisposed)
            check ((exitMenu()).IsNone && service.Focusing) "Another mask click reopened the menu or ended focus"
            let outside = openExit other (Pt(35,35))
            outside.dismissOutside(Point(outside.Right+20,outside.Bottom+20))
            wait "An outside click did not dismiss the exit option" (fun () -> outside.IsDisposed)
            check (service.Focusing && layer.Visible && beforeMask=background()) "Dismissing exit touched the desktop"
            let leave = openExit layer (Pt(layer.Width/2,layer.Height/2))
            leave.Items.[0].PerformClick()
            wait "Choosing Exit focus mode did not exit" (fun () -> leave.IsDisposed && not service.Focusing && noTools())
            check (beforeMask=background()) "Click exit touched a background window"
            let overflow() =
                use preview = new FocusOverlay()
                let mutable managed = false
                use sub = preview.Actions.Subscribe(fun command -> managed <- command=ManageFocus)
                let items =
                    [for i in 1..15 do
                        yield {target=FocusTag(string i);label=String('測',32)+string i;color=Some Color.Orange;window=a}]
                preview.ShowBar(a,items)
                wait "The overflow button did not appear" expandedBar
                check ((bar()).Bounds |> Screen.FromRectangle |> fun screen -> screen.WorkingArea.Contains((bar()).Bounds)) "Focus bar did not fit the screen"
                check ((buttons "FocusExit").Length=1 && (buttons "FocusAdd").Length=1 && (buttons "FocusMore").Length=1) "Overflow hid focus actions"
                let shownCount = (buttons "FocusItem").Length
                check (shownCount<items.Length && (buttons "FocusMore").Head.Text="+"+string(items.Length-shownCount)) "Incorrect overflow count"
                renderControl "focus-overflow" (bar())
                clickButton "FocusMore"
                wait "Overflow management is unreachable" (fun () -> managed)
            overflow()
            check (noTools()) "Overflow preview leaked a form"
            let restoredPosition destination =
                let writes = ResizeArray<FocusPlacement>()
                use preview = new FocusOverlay(placement=destination,savePlacement=writes.Add)
                preview.ShowBar(a,[{target=FocusGroup a;label="Research";color=None;window=a}])
                wait "The floating bar did not expand" expandedBar
                let view = bar()
                let expected,_ = FocusPlacement.locations work scale view.Size Size.Empty saved
                check (view.Location=expected && work.Contains view.Bounds) "Restarting did not restore a reachable bar"
                clickControl view
                check (writes.Count=0 && view.Location=expected) "A click was mistaken for a drag"
                dragTo view (Point(work.Left+scale 96,work.Top+scale 122)) true
                let handle = List.exactlyOne (shown "FocusHandle")
                check (writes.Count=1 && handle.Left=work.Left+scale 96) "A single drag saved more than once"
                let initial = handle.Location
                dragTo handle (Point(work.Left+scale 190,work.Top+scale 25)) false
                check (writes.Count=1 && handle.Visible && handle.Location=initial && (shown "FocusBar").IsEmpty)
                    "Losing capture during a compact drag moved, saved or expanded the handle"
                if destination.displayName<>screen.DeviceName then
                    Application.DoEvents()
                    setHover handle false
                    setHover handle true
                    wait "The handle did not reopen after a drag" expandedBar
                    check handle.Visible "Hover removed the original target before it could be dragged"
                    let next = Point(work.Left+scale 210,work.Top+scale 160)
                    dragTo handle next true
                    check (writes.Count=2 && handle.Location=next && (shown "FocusBar").IsEmpty)
                        "Dragging after the hover reveal lost the original grab point"
                else
                    Screen.AllScreens |> Array.tryFind(fun other -> other.DeviceName<>screen.DeviceName)
                    |> Option.iter(fun other ->
                        let target = Point(other.WorkingArea.Left+scale 162,other.WorkingArea.Top+scale 125)
                        dragTo handle target true
                        wait "The handle did not move to the new display" (fun () ->
                            handle.IsDisposed && (shown "FocusHandle").Length=1)
                        let moved = List.exactlyOne (shown "FocusHandle")
                        check (writes.Count=2 && writes.[1].displayName=other.DeviceName &&
                               other.WorkingArea.Contains moved.Bounds && (shown "FocusBar").IsEmpty)
                            "A monitor change reopened the bar, lost the drop or saved more than once")
            restoredPosition saved
            restoredPosition {saved with displayName="Disconnected display"}
            check (noTools()) "Restored bar leaked a form"
            let timedOverlay() =
                let mutable ms = 0L
                use preview = new FocusOverlay(timerNow=(fun () -> ms))
                preview.ShowBar(a,[{target=FocusGroup a;label="Research";color=None;window=a}])
                wait "The floating bar did not expand" expandedBar
                let railPixels (control:Control) =
                    use frame = new Bitmap(control.Width,control.Height)
                    control.DrawToBitmap(frame,control.ClientRectangle)
                    let mutable longest,current = 0,0
                    for x in 0..frame.Width-1 do
                        let painted = frame.GetPixel(x,frame.Height/2).ToArgb()<>control.BackColor.ToArgb()
                        current <- if painted then current+1 else 0
                        longest <- max longest current
                    longest
                let button = timerButton()
                let idle = button.Parent.Bounds
                let exitAt() = (buttons "FocusExit" |> List.exactlyOne).PointToScreen(Point.Empty)
                let exitPosition = exitAt()
                let start = openClock (fun () -> clickButton "FocusTimer")
                let input,submit = timerFields start
                renderControl "timer-menu-zh" start
                input.Text <- "1440"
                submit.PerformClick()
                wait "The longest timer did not display its hours" (fun () -> start.IsDisposed && progressAt "24:00:00")
                let layout = button.Parent.Bounds
                check (layout.Right=idle.Right && layout.Width>idle.Width && exitAt()=exitPosition)
                    "The timer moved the docked Exit button or left unused space for hidden icons"
                renderControl "timer-day-zh" button.Parent
                clickTimerIcon "FocusTimerStop" Strings.FocusTimer.stop
                wait "The long timer did not stop" (fun () -> button.Text=tr Strings.FocusTimer.timer)
                check (button.Parent.Bounds=idle && exitAt()=exitPosition) "Stopping left empty space where the buttons were"
                renderControl "timer-idle-zh" button.Parent
                let menu = openClock (fun () -> clickButton "FocusTimer")
                menu.Items.[1].PerformClick()
                wait "One click did not start a Pomodoro" (fun () -> menu.IsDisposed && progressAt "25:00")
                let toggle = timerIcon "FocusTimerToggle" Strings.FocusTimer.pause
                let stop = timerIcon "FocusTimerStop" Strings.FocusTimer.stop
                let toggleBox = toggle.Bounds
                check (button.Right<=toggle.Left && toggle.Right<=stop.Left && button.Cursor=Cursors.Default &&
                       button.AccessibleRole=AccessibleRole.StaticText) "Timer controls overlap or the readout looks clickable"
                clickControl button
                preview.ShowTimer()
                ms <- 750000L
                wait "Reading the remaining time paused the timer" (fun () -> progressAt "12:30")
                check ((timerMenu()).IsNone && button.Parent.Bounds=layout) "A running timer moved the bar or displayed a menu"
                clickTimerIcon "FocusTimerToggle" Strings.FocusTimer.pause
                check (toggle.AccessibleName=tr Strings.FocusTimer.resume && toggle.Bounds=toggleBox && button.Parent.Bounds=layout && progressAt "12:30")
                    "Pause did not change in place to Resume"
                renderControl "timer-paused-zh" button.Parent
                let pausedWidth = railPixels button
                wait "The paused clock did not collapse" (fun () -> (shown "FocusHandle").Length=1)
                let pausedHandle = List.exactlyOne (shown "FocusHandle")
                renderControl "timer-paused-handle" pausedHandle
                check (SystemInformation.HighContrast || railPixels pausedHandle=pausedWidth)
                    "The pause symbol shortened the collapsed progress track"
                preview.ShowTimer()
                wait "The paused clock did not reopen" expandedBar
                clickTimerIcon "FocusTimerToggle" Strings.FocusTimer.resume
                check (toggle.AccessibleName=tr Strings.FocusTimer.pause && toggle.Bounds=toggleBox && button.Parent.Bounds=layout && progressAt "12:30")
                    "Resume did not restore the Pause button"
                renderControl "timer-progress-zh" button.Parent
                let trackWidth = railPixels button
                let active = WinUserApi.GetForegroundWindow()
                let notice() = Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function
                    | :? NoticeWindow as n when n.Visible && n.Opacity=1.0 -> Some n
                    | _ -> None)
                let locked = NoticeWindow.isLocked
                let covered = NoticeWindow.monitorCovered
                try
                    NoticeWindow.isLocked <- fun () -> false
                    NoticeWindow.monitorCovered <- fun () -> false
                    wait "The resting timer did not collapse" (fun () -> (shown "FocusHandle").Length=1)
                    let smallClock = (shown "FocusHandle").Head
                    check (smallClock.Size=FocusPlacement.handleSize scale && smallClock.Bottom=work.Bottom &&
                           smallClock.AccessibleName.Contains("12:30")) "The timer handle grew or moved off the bottom"
                    let hasProgressRail() =
                        use image = new Bitmap(smallClock.Width,smallClock.Height)
                        smallClock.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                        let y = image.Height/2
                        [scale 8..image.Width-scale 8] |> List.exists(fun x ->
                            image.GetPixel(x,y).ToArgb()<>smallClock.BackColor.ToArgb())
                    check (hasProgressRail()) "The collapsed timer lost its progress bar"
                    renderControl "timer-progress-handle" smallClock
                    if not SystemInformation.HighContrast then
                        check (trackWidth=railPixels smallClock && pausedWidth=trackWidth &&
                               abs(trackWidth-FocusPlacement.progressWidth scale)<=1)
                            (sprintf "Unequal timer tracks: expanded %d paused %d compact %d" trackWidth pausedWidth (railPixels smallClock))
                    ms <- 1500000L
                    wait "Break did not start" (fun () ->
                        smallClock.AccessibleName.Contains("05:00") && smallClock.AccessibleName.Contains(tr Strings.FocusTimer.rest) &&
                        button.Text="05:00" && button.AccessibleName=smallClock.AccessibleName)
                    wait "No break reminder" (fun () -> (notice()).IsSome)
                    renderControl "timer-notice-zh" (notice()).Value
                    check (smallClock.Visible && not ((notice()).Value.Bounds.IntersectsWith smallClock.Bounds))
                        "The break reminder covered the collapsed clock"
                    setHover smallClock true
                    wait "The reminder blocked expansion" expandedBar
                    check (not smallClock.Visible || not (hasProgressRail())) "The expanded bar repeated progress on its handle"
                    renderControl "timer-break-zh" button.Parent
                    check (SystemInformation.HighContrast || railPixels button=trackWidth)
                        "The break icon shortened the progress track"
                    check (not ((notice()).Value.Bounds.IntersectsWith button.Parent.Bounds)) "A reminder hid the timer controls"
                    check (WinUserApi.GetForegroundWindow()=active) "The break reminder took keyboard focus"
                    Notice.hideNow()
                    preview.ShowTimer()
                    check ((timerMenu()).IsNone) "The break opened a timer menu"
                    timerIcon "FocusTimerToggle" Strings.FocusTimer.pause |> ignore
                    timerIcon "FocusTimerStop" Strings.FocusTimer.stop |> ignore
                    ms <- 1800000L
                    wait "The Pomodoro kept running" (fun () -> button.Text=tr Strings.FocusTimer.timer && (notice()).IsSome)
                    check (not toggle.Visible && not stop.Visible && button.Cursor=Cursors.Hand && button.Parent.Bounds=idle)
                        "The timer controls did not return to idle after the break"
                    check (not ((notice()).Value.Bounds.IntersectsWith button.Parent.Bounds)) "The final notice covered the open bar"
                    check (not(noTools()) && WinUserApi.GetForegroundWindow()=active) "The end of a Pomodoro interrupted focus"
                finally
                    Notice.hideNow()
                    NoticeWindow.isLocked <- locked
                    NoticeWindow.monitorCovered <- covered
            timedOverlay()
            check (noTools()) "Timer preview leaked a form"
            let overlayTransitions() =
                let mutable pressed = set [int Keys.ControlKey;int Keys.Menu;int Keys.Space]
                let code = SettingsCatalog.shortcutDefault "peek-focus"
                use preview = new FocusOverlay(keyDown=(fun key -> pressed.Contains key))
                let order = Some {requested=set [a];selected=set [a];others=set [b;c;d]}
                let chip = {target=FocusGroup a;label="Group";color=None;window=a}
                let layersAt value =
                    (shown "FocusShade").Length=Screen.AllScreens.Length &&
                    shown "FocusShade" |> List.forall(fun f -> abs(f.Opacity-value)<0.005)
                let transparent (form:Form) =
                    OS().windowFromHwnd(form.Handle).hasStyleEx WindowsExtendedStyles.WS_EX_TRANSPARENT
                TabReveal.forced <- Some true
                preview.SetMask(order,75)
                preview.ShowBar(a,[chip])
                let first = shadeFor a
                if not SystemInformation.HighContrast then
                    wait "Mask entry skipped the fade" (fun () -> first.Opacity>0.0 && first.Opacity<0.75)
                wait "Fade never finished" (fun () -> layersAt 0.75)
                let front = WinUserApi.GetForegroundWindow()
                let beforePeek = openExit first (Pt(65,65))
                preview.Peek(Some code)
                wait "A held shortcut did not reveal the desktop or left the mask menu up" (fun () ->
                    beforePeek.IsDisposed && layersAt 0.0 && (shown "FocusBar").IsEmpty && transparent first)
                preview.SetOpacity 100
                check (layersAt 0.0) "An opacity edit cancelled the held peek"
                pressed <- pressed.Remove (int Keys.Menu)
                wait "Releasing Alt did not restore full black" (fun () -> masked() && layersAt 1.0 && not (transparent first))
                check (front=WinUserApi.GetForegroundWindow()) "Peek activated another window"
                preview.Peek(Some code)
                check (masked() && layersAt 1.0) "A released chord started a timed peek"
                let beforeStop = openExit first (Pt(50,50))
                preview.SetMask(None,100)
                check (not beforeStop.Visible) "The exit option stayed up after the mask was removed"
                if not SystemInformation.HighContrast then
                    wait "No click-through fade on exit" (fun () -> first.Opacity<1.0 && first.Opacity>0.0 && transparent first)
                preview.SetMask(order,60)
                wait "Reopening during fade left duplicate or transparent layers" (fun () -> layersAt 0.6 && not (transparent (shadeFor a)))
                if not SystemInformation.HighContrast then check (first=shadeFor a) "A reversed fade recreated the mask"
                let view = bar()
                let full() = view.Region.IsVisible(Point(view.Width/2,2))
                wait "The bar did not finish opening" full
                check (OS().windowFromHwnd(view.Handle).hasStyleEx WindowsExtendedStyles.WS_EX_LAYERED)
                    "A focus reveal uncovered a live, unbuffered window"
                let mutable intermediate = false
                let mutable stable = true
                let mutable clipped = true
                use frame = new Bitmap(view.Width,view.Height,Imaging.PixelFormat.Format24bppRgb)
                let colors() =
                    view.DrawToBitmap(frame,view.ClientRectangle)
                    [ for x in [scale 20;view.Width/2;view.Width-scale 20] do
                          for y in [scale 4;view.Height-scale 4] do yield frame.GetPixel(x,y)
                      for x in [scale 3;view.Width-scale 3] do yield frame.GetPixel(x,view.Height/2)
                      for child in view.Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c.Visible) do
                          yield frame.GetPixel(child.Left+child.Width/2,child.Top+child.Height/2) ]
                let complete = colors()
                view.RegionChanged.Add(fun _ ->
                    if view.Visible && not (isNull view.Region) then
                        use g = view.CreateGraphics()
                        let box = Rectangle.Round(view.Region.GetBounds(g))
                        if box.Width>(FocusPlacement.handleSize scale).Width && box.Width<view.Width then
                            intermediate <- true
                            // The full backing image stays painted, including the area about to be revealed.
                            if colors()<>complete then stable <- false
                            let at = Point(scale 12,view.Height/2)
                            if box.Left>at.X && WinUserApi.WindowFromPoint((view.PointToScreen at).Pt.POINT)=view.Handle then
                                clipped <- false)
                wait "The focus bar did not collapse" (fun () -> (shown "FocusHandle").Length=1 && (shown "FocusBar").IsEmpty)
                check (SystemInformation.HighContrast || intermediate) "The bar vanished without folding into the handle"
                intermediate <- false
                let grip = List.exactlyOne (shown "FocusHandle")
                let work = Screen.FromHandle(a).WorkingArea
                check (work.Contains grip.Bounds && grip.Bottom=work.Bottom && grip.Size=FocusPlacement.handleSize scale &&
                       OS().windowFromHwnd(grip.Handle).hasStyleEx WindowsExtendedStyles.WS_EX_NOACTIVATE)
                    (sprintf "Bottom handle %A outside %A or activatable (exStyle %A)" grip.Bounds work (OS().windowFromHwnd(grip.Handle).styleEx))
                check (grip.Cursor=Cursors.Default) "Hovering the collapsed bar should leave the cursor alone"
                renderControl "focus-handle" grip
                setHover grip true
                wait "Hover did not bring the focus bar back" (fun () -> masked() && full())
                check (view.Bottom=work.Bottom && view.Bounds.Contains grip.Bounds && (SystemInformation.HighContrast || intermediate))
                    "Expanding the bar jumped past the handle or left a bottom gap"
                check stable "Revealing the bar changed the buffered edges or button contents"
                check clipped "The bar received pointer input outside the revealed region"
                check (front=WinUserApi.GetForegroundWindow()) "Hover stole keyboard focus"
                check (grip.Cursor=Cursors.Default && view.Cursor=Cursors.Default)
                    "The reveal switched the handle or surrounding space to a move cursor"
                let checkLeave (control:Control) =
                    let elapsed = Diagnostics.Stopwatch.StartNew()
                    setHover control false
                    wait "Leaving the focus bar did not collapse it" (fun () -> grip.Visible && not view.Visible)
                    check (TestInit.isCoverage || elapsed.ElapsedMilliseconds<800L)
                        (sprintf "Leaving %s took %d ms to fold the bar" control.Name elapsed.ElapsedMilliseconds)
                checkLeave grip
                setHover grip true
                wait "The handle did not reopen the focus bar" expandedBar
                let timer = timerButton()
                setHover grip false
                setHover timer true
                let resting = Diagnostics.Stopwatch.StartNew()
                wait "Moving from the handle to the timer" (fun () -> resting.ElapsedMilliseconds>=400L)
                check (not grip.Visible && expandedBar()) "Moving to the timer button folded the bar"
                checkLeave timer
                pressed <- pressed.Add(int Keys.Menu)
                preview.Peek(Some code)
                wait "A peek kept the collapsed handle over the desktop" (fun () -> layersAt 0.0 && not grip.Visible)
                pressed <- pressed.Remove(int Keys.Space)
                wait "Releasing Space reopened a collapsed bar" (fun () ->
                    layersAt 0.6 && grip.Visible && (shown "FocusBar").IsEmpty)
                pressed <- pressed.Add(int Keys.Space)
                preview.Peek(Some code)
                wait "A repeated peek did not start" (fun () -> layersAt 0.0)
                preview.SetMask(None,60)
                preview.HideBar()
                pressed <- Set.empty
                wait "A held peek left an overlay after stop" noTools
                TabReveal.forced <- Some false
                preview.SetMask(order,75)
                check (layersAt 0.75) "The mask animated despite reduced motion"
                preview.ShowBar(a,[chip])
                let expanded = bar()
                check (expanded.Region.IsVisible(Point(expanded.Width/2,2))) "The bar animated despite reduced motion"
                preview.HideBar()
                preview.SetMask(None,75)
                check (noTools()) "Reduced-motion exit left a layer"
            let motion = TabReveal.forced
            try overlayTransitions() finally TabReveal.forced <- motion
            check (noTools()) "Transition preview leaked a tool"
            service.Run(StartFocus(FocusGroup e))
            wait "An initially minimized target did not appear" (fun () -> masked() && not(small e))
            clickButton "FocusExit"
            wait "Exit failed to restore a minimized focus target" (fun () -> noTools() && not service.Focusing && small e)
            api.setValue("focusBackground",box "Minimize")
            service.Run(StartFocus(FocusTag tag.tagId))
            wait "Tag focus missed independent windows" (fun () -> service.Focusing && small c && small d && not(small a || small b))
            service.Run(ExtendFocus(FocusGroup c))
            wait "Adding a window failed" (fun () -> not(small c))
            service.Run EndFocus
            wait "Exit did not restore the desktop" (fun () -> not service.Focusing && not(small d) && small e)
            check (WinUserApi.IsZoomed d) "Exit lost an independent window's maximized state"
            service.Run(ApplyTagOperation(tag.tagId,MinimizeTagged))
            wait "Batch minimize" (fun () -> small a && small b && not(small c || small d))
            service.Run(ApplyTagOperation(tag.tagId,ShowTagged))
            wait "Batch show" (fun () -> not(small a || small b) && small e)
            execute "focus-tag" (Some "#research")
            wait "Command line tag focus" (fun () -> service.Focusing && small c && small d)
            execute "add-tag-to-focus" (Some "Research")
            execute "end-focus" None
            wait "Command line end focus" (fun () -> not service.Focusing && not(small c || small d))
            service.Run(StartFocus(FocusGroup c))
            wait "Before switching to dim" (fun () -> service.Focusing && small a && small b && small d)
            api.setValue("focusBackground",box "Mask")
            wait "No shade" (fun () -> service.Focusing && Application.OpenForms |> Seq.cast<Form> |> Seq.exists(fun f -> f.GetType().Name="FocusShade" && f.Visible))
            wait "Dim mode left windows minimized" (fun () -> not(small a || small b || small d) && small e)
            try wait "Switching modes put the restored background on the wrong side" (fun () ->
                    masked() && (shown "FocusShade" |> List.forall(fun shade ->
                        above c shade.Handle && ([a;b;d] |> List.forall(above shade.Handle)))))
            with ex -> failwithf "%s. Top to bottom %A" ex.Message (describeOrder())
            api.setValue("focusBackground",box "Minimize")
            wait "Switching back did not hide other windows" (fun () -> small a && small b && small d)
            service.Run EndFocus
            wait "Focus shade survived exit" (fun () -> not service.Focusing && (Application.OpenForms |> Seq.cast<Form> |> Seq.forall(fun f -> f.GetType().Name<>"FocusShade")))
            wait "Exiting the toggled mode lost windows" (fun () -> not(small a || small b || small d) && small e)
            let menu = palette (ApplyTagOperation(tag.tagId,MergeTagged))
            check (menu.Results.Head.title=tr Strings.Common.cancel) "Merge must ask before changing physical membership"
            choose menu (tr Strings.Tags.merge)
            let grouped() = Services.desktop.groups.list |> List.tryFind(fun g -> set g.windows.list=set [a;b])
            wait "Merge did not create the expected group" (fun () -> (grouped()).IsSome)
            check ((command "focus-group").enabled a) "Focus group unavailable"
            let group = (grouped()).Value :?> GroupInfo
            check group.isSuperBarEnabled "Fixture group did not combine taskbar buttons"
            let onGroup read =
                let mutable reply = None
                group.invokeGroup(fun () -> reply <- Some(try Result.Ok(read group.group) with error -> Result.Error error))
                wait "Group read did not complete" (fun () -> reply.IsSome)
                match reply.Value with Result.Ok value -> value | Result.Error error -> raise error
            let colors() = onGroup (fun strip ->
                [a;b] |> List.map(fun hwnd -> (strip.ts.tabInfo (Tab hwnd)).tagDots))
            let bothDots = [[tag.tintColor];[tag.tintColor]]
            wait "Merged windows lost their tag dots" (fun () -> colors()=bothDots)
            let live = properties tag.tagId a
            // Place the test editor away from the pointer without moving the pointer itself.
            let editorForm = (editorList()).FindForm()
            if editorForm.Bounds.Contains(Control.MousePosition) then
                editorForm.Left <- Control.MousePosition.X + editorForm.Width
            let picked,popup = pickColor live "#6D6D6D"
            wait "Changing a color did not update the open tabs immediately" (fun () ->
                colors() |> List.forall(fun dots -> dots.Length=1 && dots.Head.ToArgb()=picked))
            popup.Close(ToolStripDropDownCloseReason.AppClicked)
            wait "Leaving the color editor did not dismiss it" (fun () -> live.IsClosed)
            settings.Flush() |> ignore
            let persisted = WindowTags.read WindowCustomizations.identity (File.ReadAllText(settings.path) |> JObject.Parse)
            check ((WindowTags.find tag.tagId persisted).Value.tintColor.ToArgb()=picked)
                "Leaving the tag editor without Enter discarded the saved color"
            let reopened = properties tag.tagId a
            check (reopened.RowNotes |> List.exists(fun (_,detail) -> detail="#6D6D6D")) "Reopening the editor lost the color"
            let _,popup = pickColor reopened "#494949"
            reopened.Answered <- SettingRows.hex tag.tintColor
            popup.Close(ToolStripDropDownCloseReason.AppFocusChange)
            wait "Changing apps left the color editor open" (fun () -> reopened.IsClosed)
            wait "Restoring the initial color failed" (fun () -> colors()=bothDots)
            api.setValue("showTagDots",box false)
            wait "Dots were not hidden" (fun () -> colors()=[[];[]])
            api.setValue("showTagDots",box true)
            wait "Dots were not restored" (fun () -> colors()=bothDots)
            service.Run(ToggleTag(tag.tagId,[b]))
            wait "Changing membership disturbed the other tab" (fun () -> colors()=[[tag.tintColor];[]])
            service.Run(ToggleTag(tag.tagId,[a;b]))
            wait "Partial selection did not tag every member" (fun () -> colors()=bothDots)
            let menuNow() =
                Win32Helper.GetWindowsInZOrder() |> Array.tryPick(fun hwnd ->
                    match Control.FromHandle hwnd with
                    | :? ThemedContextMenu as menu when menu.Visible -> Some menu
                    | _ -> None)
            // Drive the real deferred submenu on the strip STA. Each toggle must
            // reflect the main STA's new snapshot before the next click is possible.
            let extra = palette (CreateTag [b])
            extra.Answered <- "Review"
            extra.Answer()
            let review = service.Snapshot.tags |> List.find(fun t -> t.tagName="Review")
            let expanded = palette (BrowseTags None)
            render "expanded"
            expanded.Close()
            let beforeReuse = service.Snapshot
            check (service.CreateAndAssign("research",[a;b]).IsNone && service.Snapshot=beforeReuse)
                "Reusing a checked name changed membership on the selection"
            check (service.CreateAndAssign("Gone",[IntPtr.Zero])=Some(tr Strings.Tags.noWindows) && service.Snapshot=beforeReuse)
                "A closed target left an unused tag"
            let openTabMenu() =
                onGroup(fun strip ->
                    let row = strip.ts.rowTab (Tab a)
                    let point = row.location.sub(strip.ts.bounds.location).add(Pt(row.width/2,row.height/2))
                    sendAt strip.ts.hwnd WindowMessages.WM_RBUTTONDOWN point
                    sendAt strip.ts.hwnd WindowMessages.WM_RBUTTONUP point)
                wait "Tab context menu did not open" (fun () -> onGroup(fun _ -> (menuNow()).IsSome))
            openTabMenu()
            let item (rows:ToolStripItemCollection) name =
                rows |> Seq.cast<ToolStripItem> |> Seq.find(fun r -> r.Text=name) :?> ToolStripMenuItem
            let tagsMenu() = item (menuNow()).Value.Items (tr Strings.Tags.titleMenu)
            let tagItem name =
                let index = service.Snapshot.tags |> List.findIndex(fun tag -> tag.tagName=name)
                (tagsMenu()).DropDownItems.[index] :?> ToolStripMenuItem
            let pickFocus active label =
                openTabMenu()
                onGroup(fun _ ->
                    let root = (menuNow()).Value
                    let focus = item root.Items (tr Strings.Tags.focusMenu)
                    let first = root.Items.IndexOf(item root.Items (tr Strings.TabMenu.split))
                    check (first>1 && root.Items.[first-2].Text=tr Strings.TabMenu.tabIcon &&
                           root.Items.[first-1] :? ToolStripSeparator &&
                           root.Items.[first+1].Text=tr Strings.TabMenu.stack &&
                           root.Items.[first+2].Text=tr Strings.Tags.titleMenu &&
                           root.Items.[first+3]=focus && root.Items.[first+4] :? ToolStripSeparator)
                        "Split view, Stack, Tags and Focus should form one block"
                    let labels (items:ToolStripItemCollection) =
                        items |> Seq.cast<ToolStripItem> |> Seq.choose(function
                            | :? ToolStripMenuItem as row when row.Available -> Some row.Text
                            | _ -> None) |> List.ofSeq
                    let start = [Strings.Tags.thisGroup;Strings.Tags.byTag;Strings.Tags.followScope.caption]
                    let during = [Strings.Tags.addFocus;Strings.Tags.followScope.caption;Strings.Tags.stop.caption]
                    let old = [Strings.Tags.focusWindow.caption;Strings.Tags.focusGroup.caption;Strings.Tags.focusTag.caption
                               Strings.Tags.extendWindow.caption;Strings.Tags.extendGroup.caption]
                    let entries = labels root.Items
                    check (entries |> List.filter(fun name -> List.contains name (List.map tr (Strings.Tags.focusMenu::start@during@old))) = [tr Strings.Tags.focusMenu])
                        (sprintf "Focus commands leaked into the main menu: %A" entries)
                    focus.ShowDropDown()
                    let actions = labels focus.DropDownItems
                    check (actions=List.map tr (if active then during else start))
                        (sprintf "Unexpected focus menu actions %A" actions)
                    let follow = item focus.DropDownItems (tr Strings.Tags.followScope.caption)
                    check (follow.Enabled=not service.AltTabScope.IsEmpty && follow.Checked=service.FollowingScope)
                        "The focus menu did not reflect scope availability or the current link"
                    renderControl (if active then "focus-active" else "focus-start") focus.DropDown
                    if not active then renderControl "focus-root" root
                    (item focus.DropDownItems (tr label)).PerformClick()
                    if root.Visible then root.Close())
            onGroup(fun _ ->
                let tags = tagsMenu()
                tags.ShowDropDown()
                let actions = tags.DropDownItems |> Seq.cast<ToolStripItem> |> Seq.choose(function
                    | :? ToolStripMenuItem as row -> Some row.Text
                    | _ -> None) |> List.ofSeq
                check (actions=["Research";"Review";tr Strings.Tags.create;tr Strings.Tags.search.caption;tr Strings.Tags.manage.caption;tr Strings.Tags.altTab.caption])
                    (sprintf "Unexpected tag submenu actions %A" actions)
                check ((tagItem "Research").ShortcutKeyDisplayString="2" && (tagItem "Review").ShortcutKeyDisplayString="1")
                    "Window counts should occupy the right column, separate from tag names"
                newTagRow tags.DropDown |> ignore
                renderControl "inline-collapsed" tags.DropDown
                for name in ["Research";"Review"] do
                    let image = (tagItem name).Image :?> Bitmap
                    let middle = image.Width/2
                    check (image.Width=image.Height && image.Width=Dpi.scale 16 && image.GetPixel(0,0).A=0uy &&
                           image.GetPixel(middle,middle).A=255uy) "Tag menu dots must be round and match the tab dots")
            // Return to the strip's message loop between clicks. A delayed close
            // must not force the user to reopen the menu before the next change.
            let chooseTag name first second =
                onGroup(fun _ ->
                    let menu = (menuNow()).Value
                    let tags = tagsMenu()
                    check tags.DropDown.Visible "The tag submenu closed between clicks"
                    (tagItem name).PerformClick()
                    check (menu.Visible && tags.DropDown.Visible) "A tag toggle closed its submenu"
                    for name,selected in ["Research",first;"Review",second] do
                        let row = tagItem name
                        check (row.Checked=selected && row.Font.Bold=selected && row.Text=name && row.ShortcutKeyDisplayString=(if selected then "2" else "1"))
                            ("A tag toggle left a stale check or count for "+name))
            let editor() = menuEditor (tagsMenu()).DropDown
            let moveToTag name x =
                let menu = (tagsMenu()).DropDown
                let bounds = (tagItem name).Bounds
                sendAt menu.Handle WindowMessages.WM_MOUSEMOVE (Pt(bounds.Left+Dpi.scale x,bounds.Top+bounds.Height/2))
            let checkHover name expected =
                let menu = (tagsMenu()).DropDown
                let palette = SettingsColors.current()
                use image = new Bitmap(menu.Width,menu.Height)
                menu.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","window-tags-"+name+".png"))
                for tag in ["Research";"Review";"项目 A"] do
                    let row = tagItem tag
                    let bounds = row.Bounds
                    let actual = image.GetPixel(bounds.Right-Dpi.scale 10,bounds.Top+bounds.Height/2)
                    let color = if tag=expected then palette.selection else palette.surface
                    check (actual.ToArgb()=color.ToArgb())
                        (sprintf "%s: %s rendered %A instead of %A (selected=%b)" name tag actual color row.Selected)
            let enter (box:TextBox) =
                WinUserApi.SendMessage(box.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
                WinUserApi.SendMessage(box.Handle,WindowMessages.WM_KEYUP,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
            chooseTag "Review" true true
            chooseTag "Review" true false
            let originalWidth = onGroup(fun _ -> (tagsMenu()).DropDown.Width)
            onGroup(fun _ ->
                let menu = (tagsMenu()).DropDown
                let bounds = (newTagRow menu).Bounds
                let middle = Pt(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2)
                for msg in [WindowMessages.WM_MOUSEMOVE;WindowMessages.WM_LBUTTONDOWN;WindowMessages.WM_LBUTTONUP] do
                    sendAt menu.Handle msg middle)
            onGroup(fun _ ->
                let box,add = editor()
                check ((tagsMenu()).DropDown.Width=originalWidth) (sprintf "New tag resized menu from %d to %d" originalWidth (tagsMenu()).DropDown.Width)
                check box.Focused "Clicking New tag did not put the caret in the editor"
                check (ForegroundOverlays.contains (tagsMenu()).DropDown.Handle) "The inline editor would dim its owning tab"
                renderControl "inline-empty" (tagsMenu()).DropDown
                clickControl box
                check box.Focused "Clicking the new tag field did not focus it"
                box.Text <- "   "
                enter box
                check (not add.Enabled && service.Snapshot.tags.Length=2) "Blank name created a tag"
                box.Text <- String('x',49)
                enter box
                check (box.AccessibleDescription=tr Strings.Tags.nameHint && service.Snapshot.tags.Length=2) "Invalid name was not explained in place"
                renderControl "inline-invalid" (tagsMenu()).DropDown
                box.Text <- "项目 A"
                WinUserApi.SendMessage(box.Handle,WindowMessages.WM_IME_STARTCOMPOSITION,IntPtr.Zero,IntPtr.Zero) |> ignore
                enter box
                WinUserApi.SendMessage(box.Handle,WindowMessages.WM_IME_ENDCOMPOSITION,IntPtr.Zero,IntPtr.Zero) |> ignore
                check (service.Snapshot.tags.Length=2 && box.Text="项目 A") "An IME confirmation submitted an unfinished name"
                check (add.Enabled && box.AccessibleDescription="") "Correcting the name did not clear the error"
                renderControl "inline-edit" (tagsMenu()).DropDown
                WinUserApi.PostMessage(box.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
                WinUserApi.PostMessage(box.Handle,WindowMessages.WM_KEYUP,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore)
            wait "Posted Enter did not reach the menu editor" (fun () -> service.Snapshot.tags.Length=3)
            let added = service.Snapshot.tags |> List.find(fun t -> t.tagName="项目 A")
            check (current().IsNone && List.contains added (WindowTags.onWindow service.Snapshot a) &&
                   not (List.contains added (WindowTags.onWindow service.Snapshot b))) "Inline creation opened a palette or assigned the wrong tab"
            onGroup(fun _ ->
                let box,add = editor()
                check (box.Focused && box.Text="" && not add.Enabled && (tagItem added.tagName).Checked &&
                       (tagItem added.tagName).ShortcutKeyDisplayString="1")
                    "The new tag was not checked immediately or the input stopped accepting names"
                renderControl "inline-created" (tagsMenu()).DropDown
                box.Text <- "  #项目 A  "
                add.PerformClick()
                check (service.Snapshot.tags.Length=3 && (tagItem added.tagName).Checked) "Reusing a checked tag duplicated or removed it"
                box.Text <- "Draft"
                box.SelectionStart <- 2
                moveToTag "Research" 12
                checkHover "hover-checked" "Research"
                moveToTag "Review" 50
                checkHover "hover-unchecked" "Review"
                moveToTag added.tagName 110
                checkHover "hover-before-toggle" added.tagName
                (tagItem added.tagName).PerformClick()
                checkHover "hover-after-toggle" added.tagName
                sendAt (tagsMenu()).DropDown.Handle WindowMessages.WM_MOUSELEAVE (Pt(0,0))
                checkHover "hover-left" ""
                check (obj.ReferenceEquals(fst (editor()),box) && box.Focused && box.Text="Draft" && box.SelectionStart=2 &&
                       not (tagItem added.tagName).Checked && (tagItem added.tagName).ShortcutKeyDisplayString="0")
                    "Toggle lost the editor, draft or caret, or did not refresh the empty tag"
                box.Text <- "review"
                clickControl add
                check ((tagItem "Review").Checked && service.Snapshot.tags.Length=3) "Submit button failed to apply an existing tag")
            onGroup(fun _ -> renderControl "tag-checks" (tagsMenu()).DropDown)
            chooseTag "Research" false true
            chooseTag "Review" false false
            chooseTag "Research" true false
            let editorWindow = onGroup(fun _ ->
                let menu = (menuNow()).Value
                let box,_ = editor()
                box.Text <- "Not saved"
                let handle = (tagsMenu()).DropDown.Handle
                menu.dismissOutside(Point(menu.Right+1000,menu.Bottom+1000))
                handle)
            wait "The menu left an overlay registered" (fun () -> not(ForegroundOverlays.contains editorWindow))
            check ((WindowTags.byName "Not saved" service.Snapshot).IsNone) "Dismissing the menu saved a draft"
            wait "An outside click did not close the tag menu" (fun () -> onGroup(fun _ -> (menuNow()).IsNone))
            check (not(List.contains review (WindowTags.onWindow service.Snapshot a)) &&
                   List.contains review (WindowTags.onWindow service.Snapshot b)) "Repeated tag edits affected the wrong window"
            let oldIcons = onGroup(fun strip ->
                let previous = strip.isIconOnly
                strip.isIconOnly <- true
                previous)
            let clickDot hwnd right =
                onGroup(fun strip ->
                    let tab = Tab hwnd
                    let start = (strip.ts.rowTab tab).location.sub(strip.ts.bounds.location)
                    let sprite = strip.ts.tabSprites.list |> List.find(fun (_,s) -> s.id=tab) |> snd
                    let bounds,_ = List.head sprite.tagDots
                    let pt = start.add(Pt(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2))
                    check (strip.ts.tryHit(pt)=Some(tab,TabBackground)) "The dot took the pointer from the tab"
                    let send = sendAt strip.ts.hwnd
                    send WindowMessages.WM_MOUSEMOVE pt
                    if right then
                        send WindowMessages.WM_RBUTTONDOWN pt
                        send WindowMessages.WM_RBUTTONUP pt
                    else
                        send WindowMessages.WM_LBUTTONDOWN pt
                        send WindowMessages.WM_LBUTTONUP pt)
            wait "The icon-only tab lost its two dots" (fun () ->
                onGroup(fun strip ->
                    strip.ts.tabSprites.list |> List.exists(fun (_,tab) ->
                        tab.id=Tab b && tab.onlyIcon && List.map snd tab.tagDots=[tag.tintColor;review.tintColor])))
            clickDot b false
            wait "Clicking an icon-only dot did not select its tab" (fun () ->
                onGroup(fun strip -> strip.topWindow=b && (menuNow()).IsNone))
            onGroup(fun strip -> strip.isIconOnly <- oldIcons)
            let openTagCommand label =
                openTabMenu()
                onGroup(fun _ ->
                    let root = (menuNow()).Value
                    let tags = tagsMenu()
                    tags.ShowDropDown()
                    let command = item tags.DropDownItems label
                    check (not command.HasDropDownItems) "Tag actions should not open a second submenu"
                    command.PerformClick()
                    if root.Visible then root.Close())
                wait "Choosing a tag in the menu did not open its command" (fun () -> current().IsSome)
                current().Value
            let oldGrouping = api.getValue("groupWindowsInSwitcher")
            api.setValue("groupWindowsInSwitcher",box true)
            let chooseScope name expected =
                openTabMenu()
                onGroup(fun _ ->
                    let root = (menuNow()).Value
                    let tags = tagsMenu()
                    tags.ShowDropDown()
                    let command = item tags.DropDownItems (tr Strings.Tags.altTab.caption)
                    command.ShowDropDown()
                    let rows = command.DropDownItems
                    check ((item rows expected).Checked && rows.[0].Text=tr Strings.AppRules.allWindows)
                        "The tab scope menu lost its selection or All windows"
                    let target = item rows name
                    check target.Enabled "Available scope was disabled"
                    let single = item rows review.tagName
                    check (single.Enabled && single.ShortcutKeyDisplayString="1") "Single-window scopes should be selectable and show 1"
                    check (int target.ShortcutKeyDisplayString>0) "Missing switchable window count"
                    renderControl "scope-menu" command.DropDown
                    let parentWidth = tags.DropDown.Width
                    checkScopeIndicator (not service.AltTabScope.IsEmpty) command
                    if name="Research" then renderControl "scope-all" tags.DropDown
                    target.PerformClick()
                    checkScopeIndicator (not service.AltTabScope.IsEmpty) command
                    if name="Research" then renderControl "scope-filtered" tags.DropDown
                    check (command.DropDown.Visible && target.Checked && command.Text=tr Strings.Tags.altTab.caption &&
                           tags.DropDown.Width=parentWidth) "Scope changes closed or resized the parent menu"
                    if name="Research" then
                        single.PerformClick()
                        let groups = item rows (tr Strings.TabSearch.groups)
                        groups.ShowDropDown()
                        let first = groups.DropDownItems.[0] :?> ToolStripMenuItem
                        check (first.Enabled && String.IsNullOrEmpty first.ShortcutKeyDisplayString && first.Image.Width>Dpi.scale 20) "Scope groups should show icons and no count"
                        let groupWidth = groups.DropDown.Width
                        first.PerformClick()
                        check (groups.DropDown.Visible && groups.DropDown.Width=groupWidth && first.Checked && paintedBold first && target.Checked && single.Checked)
                            "A group selection lost its sibling tags or dismissed the group menu"
                        renderControl "scope-groups" groups.DropDown
                        check (service.AltTabScope=[ScopeTag tag.tagId;ScopeTag review.tagId;ScopeGroup group.group.groupToken])
                            "The selected group did not use the live strip identity"
                        first.PerformClick()
                        check (not first.Checked && target.Checked && single.Checked) "Toggling the group affected other sources"
                        groups.HideDropDown()
                        single.PerformClick()
                    if root.Visible then root.Close())
            chooseScope "Research" (tr Strings.AppRules.allWindows)
            wait "Tab menu did not select an Alt+Tab scope" (fun () -> service.AltTabScope=[ScopeTag tag.tagId])
            setScope (Some review.tagId)
            check (targets()=set[b]) "A sibling without the tag leaked into Alt+Tab"
            let physical = ScopeGroup group.group.groupToken
            service.Run(ToggleAltTabSource(Some physical))
            check (targets()=set[a;b] && (controller()).Value.windows.length=2)
                "A physical group overlapping a tag duplicated or collapsed a member"
            service.Run(ToggleAltTabSource(Some (ScopeTag review.tagId)))
            check (service.AltTabScope=[physical] && targets()=set[a;b]) "Group-only scope lost a member"
            service.Run(ToggleAltTabSource(Some physical))
            wait "Unchecking the last group did not restore All windows" (fun () -> service.AltTabScope.IsEmpty && (controller()).IsNone)
            setScope (Some tag.tagId)
            check (targets()=set[a;b]) "Alt+Tab collapsed tagged siblings into one window"
            chooseScope (tr Strings.AppRules.allWindows) "Research"
            wait "Tab menu could not restore all windows" (fun () -> service.AltTabScope.IsEmpty && (controller()).IsNone)
            api.setValue("groupWindowsInSwitcher", oldGrouping)
            let openEditor() = openTagCommand (tr Strings.Tags.manage.caption)
            let options = openEditor()
            checkEditor options
            render "edit-from-menu"
            clickTagButton added.tagName EditGlyph
            check (options.Depth=2) "The edit button did not open the tag's properties"
            render "edit-actions"
            choose options (tr Strings.Tags.rename)
            render "rename-editor"
            check (options.Answered=added.tagName) "Editing from the menu opened the wrong tag"
            clickBack()
            check (not options.IsClosed && options.Depth=2) "Back from a name field lost the selected tag"
            clickBack()
            checkEditor options
            check (options.Selected.Value.title=added.tagName) "Back did not select the tag being edited"
            let actions = editorList()
            let trash = tagButton actions review.tagName DeleteGlyph
            let pencil = tagButton actions review.tagName EditGlyph
            sendAt actions.Handle WindowMessages.WM_MOUSEMOVE trash
            render "delete-editor"
            sendAt actions.Handle WindowMessages.WM_LBUTTONDOWN trash
            sendAt actions.Handle WindowMessages.WM_LBUTTONUP pencil
            sendAt actions.Handle WindowMessages.WM_LBUTTONDOWN pencil
            sendAt actions.Handle WindowMessages.WM_LBUTTONUP trash
            check (options.Depth=1 && service.Snapshot.tags.Length=3) "Dragging between buttons activated an action"
            clickTagButton review.tagName DeleteGlyph
            check (not options.IsClosed && options.Depth=1 && captions options=["Research";added.tagName] &&
                   options.Selected.Value.title=added.tagName && (WindowTags.find review.tagId service.Snapshot).IsNone)
                "One click should remove only the intended tag and keep its neighbor selected"
            sendAt actions.Handle WindowMessages.WM_LBUTTONDBLCLK trash
            sendAt actions.Handle WindowMessages.WM_LBUTTONUP trash
            check (options.Depth=1 && service.Snapshot.tags.Length=2 && (WindowTags.find added.tagId service.Snapshot).IsSome)
                "A double click also acted on the next tag"
            options.Query <- "项目"
            clickTagButton added.tagName DeleteGlyph
            check (not options.IsClosed && options.Depth=1 && options.Query="项目" && options.Results.IsEmpty &&
                   (WindowTags.find added.tagId service.Snapshot).IsNone && (WindowTags.find tag.tagId service.Snapshot).IsSome)
                "Deleting a filtered result changed the query or targeted an unfiltered row"
            options.Query <- ""
            checkEditor options
            options.Close()
            wait "Repeated tag edits left stale tab colors" (fun () -> colors()=bothDots)
            api.setValue("focusBackground",box "Mask")
            service.Run(ToggleAltTabSource(Some physical))
            pickFocus false Strings.Tags.followScope.caption
            wait "The menu did not start focus on a physical group" (fun () ->
                service.FollowingScope && masked() && (buttons "FocusItem").Length=1 && targets()=set[a;b])
            service.Run(ToggleAltTabSource(Some(ScopeTag tag.tagId)))
            wait "Following a tag and a group lost a source or duplicated a window" (fun () ->
                masked() && (buttons "FocusItem").Length=2 && targets()=set[a;b])
            pickFocus true Strings.Tags.followScope.caption
            wait "The focus menu did not unlink the scope" (fun () -> not service.FollowingScope && service.Focusing)
            setScope None
            check (service.Focusing && (buttons "FocusItem").Length=2) "Unlinking the group lost a focus source"
            service.Run EndFocus
            wait "Stopping the unlinked group left a mask" noTools
            let original = onGroup(fun strip -> strip.topWindow)
            let other = if original=a then b else a
            clickDot other true
            wait "A right click on a dot did not open the tab menu" (fun () -> onGroup(fun _ -> (menuNow()).IsSome))
            onGroup(fun _ ->
                let root = (menuNow()).Value
                let tags = tagsMenu()
                tags.ShowDropDown()
                let row = tagItem "Research"
                check row.Checked "Right-clicking the dot did not address that tab"
                row.PerformClick()
                root.Close())
            wait "Removing a tag on an inactive tab affected the wrong window" (fun () ->
                not(hasTag other) && hasTag original && (grouped()).IsSome && onGroup(fun strip -> strip.topWindow=original))
            service.Run(ToggleTag(tag.tagId,[other]))
            wait "The tag did not return to the inactive tab" (fun () -> colors()=bothDots)
            clickDot other false
            wait "Clicking a dot did not activate the tab" (fun () ->
                onGroup(fun strip -> strip.topWindow=other && (menuNow()).IsNone))
            let edit = openEditor()
            checkEditor edit
            check (captions edit=["Research"]) "The one remaining tag was skipped"
            render "edit-single"
            edit.Press Keys.F2
            choose edit (tr Strings.Tags.rename)
            check (edit.Answered="Research") "Editing targeted the wrong tag"
            clickBack()
            clickBack()
            checkEditor edit
            edit.Close()
            check (hasTag a && hasTag b) "Returning from the editor changed the tag"
            service.Run(ToggleTag(tag.tagId,[c;d;e]))
            let five = palette (BrowseTags(Some tag.tagId))
            check (five.IsTagSearch && five.Results.Length=5 && (five.Results |> List.map(fun r -> r.hwnd) |> set)=set handles)
                "The scoped search did not show exactly the five tagged windows"
            render "five-members"
            five.Close()
            service.Run(ToggleTag(tag.tagId,[c;d;e]))
            pickFocus false Strings.Tags.byTag
            wait "The focus menu did not open the tag picker" (fun () -> current().IsSome)
            choose (current()).Value "Research"
            wait "Tag focus did not put the strip above its mask" (fun () ->
                masked() && service.Focusing && not(small c || small d) && small e &&
                above (onGroup(fun strip -> strip.topWindow)) (shadeFor a).Handle)
            pickFocus true Strings.Tags.addFocus
            wait "Could not add a physical group to a tag" (fun () -> current().IsSome)
            let choices = (current()).Value.Results
            let groupChoice = choices.Head
            check (groupChoice.title.Contains("Tag fixture 1") && groupChoice.title.Contains("Tag fixture 2"))
                "The right-clicked group was not offered first"
            check (choices |> List.filter(fun r -> r.title.Contains("Tag fixture 1") || r.title.Contains("Tag fixture 2")) |> List.length=1)
                "The picker offered individual tabs alongside their group"
            render "focus-add-menu"
            choose (current()).Value groupChoice.title
            wait "A virtual and physical group coalesced into a single chip" (fun () -> masked() && (buttons "FocusItem").Length=2)
            clickControl (buttons "FocusRemove").Head
            wait "Removing a tag hid a shared physical group" (fun () ->
                masked() && (buttons "FocusItem").Length=1 && not(small a || small b) && above (onGroup(fun strip -> strip.topWindow)) (shadeFor a).Handle)
            clickButton "FocusAdd"
            wait "Could not add another tag to focus" (fun () -> current().IsSome)
            choose (current()).Value "Research"
            wait "Adding a tag replaced the existing focus" (fun () -> masked() && (buttons "FocusItem").Length=2)
            clickControl (List.last (buttons "FocusRemove"))
            wait "Removing the last added chip did not leave the group in focus" (fun () ->
                masked() && (buttons "FocusItem").Length=1)
            clickButton "FocusRemove"
            wait "The final chip did not end focus" (fun () -> not service.Focusing && noTools())
            pickFocus false Strings.Tags.thisGroup
            wait "Starting group focus failed" (fun () -> masked() && service.Focusing)
            runFocus "add-to-focus" b
            wait "Adding the other tab duplicated the group" (fun () ->
                masked() && (buttons "FocusItem").Length=1 && onGroup(fun strip -> strip.topWindow=b))
            let more = palette (ChooseFocusAddition b)
            check (more.Results |> List.forall(fun r -> not (r.title.Contains("Tag fixture 1") || r.title.Contains("Tag fixture 2"))))
                "A focused group reappeared as individual tabs"
            check (more.Results |> List.exists(fun r -> r.title="Tag fixture 3")) "The picker lost independent windows"
            more.Close()
            pickFocus true Strings.Tags.stop.caption
            wait "Leaving focus from the tab menu left a mask" (fun () -> not service.Focusing && noTools())
            // A second manual strip provides another target without changing the loose fixtures.
            let secondGroup = Services.desktop.createGroup(false) :?> GroupInfo
            secondGroup.group.isManual <- true
            // Automatic tabbing is off in this fixture. Keep c as the editor would on a manual join.
            secondGroup.allowTemporaryTab c
            secondGroup.addWindow(c,false)
            let mutable attached = false
            secondGroup.invokeGroup(fun () -> attached <- secondGroup.group.windows.contains c)
            wait "Second focus group was unavailable" (fun () -> attached && (service.FocusGroups a).Length=2)
            let secondChoice = (service.FocusGroups a).[1] |> fst
            let focusRows() =
                let root = (menuNow()).Value
                let parent = item root.Items (tr Strings.Tags.focusMenu)
                let groupMenu = item parent.DropDownItems (tr Strings.TabSearch.groups)
                let rows = groupMenu.DropDownItems
                check (root.Visible && parent.DropDown.Visible && groupMenu.DropDown.Visible && rows.Count=2)
                    "Selecting a focus group dismissed the menus"
                root,parent,groupMenu,rows.[0] :?> ToolStripMenuItem,rows.[1] :?> ToolStripMenuItem
            let openGroups() =
                openTabMenu()
                onGroup(fun _ ->
                    let parent = item (menuNow()).Value.Items (tr Strings.Tags.focusMenu)
                    parent.ShowDropDown()
                    (item parent.DropDownItems (tr Strings.TabSearch.groups)).ShowDropDown())
            openGroups()
            onGroup(fun _ ->
                let _,parent,_,first,second = focusRows()
                check (not first.Checked && not second.Checked && String.IsNullOrEmpty first.ShortcutKeyDisplayString &&
                       String.IsNullOrEmpty second.ShortcutKeyDisplayString && not (isNull first.Image) && first.Text.Contains("Tag fixture 1"))
                    "Focus group rows should keep the icons and numbers in titles without a count column"
                renderControl "focus-multiple" parent.DropDown
                first.PerformClick())
            wait "First selection did not start focus" (fun () -> masked() && (buttons "FocusItem").Length=1)
            onGroup(fun _ ->
                let _,parent,_,first,second = focusRows()
                check (first.Checked && paintedBold first && not second.Checked &&
                       (item parent.DropDownItems (tr Strings.Tags.stop.caption)).Available &&
                       not (item parent.DropDownItems (tr Strings.Tags.thisGroup)).Available)
                    "Starting focus did not update the parent menu"
                check second.Enabled "The other group became unavailable"
                second.PerformClick()
                check (first.Checked && second.Checked) "The second group was not checked immediately")
            check ((service.FocusGroups a) |> List.filter snd |> List.length=2)
                "The menu and the focus session disagree about the selected groups"
            // A selected automatic strip must remain removable down to its last tab.
            secondGroup.group.isManual <- false
            try
                check (service.FocusGroups a |> List.exists(fun (g,selected) -> selected && g.token=secondChoice.token))
                    "The last tab of a focused automatic strip disappeared from the group menu"
                check (service.ScopeGroups() |> List.forall(fun g -> g.token<>secondChoice.token))
                    "The focus selection leaked into the Alt+Tab group list"
            finally secondGroup.group.isManual <- true
            try wait "Selecting two groups did not reveal both" (fun () ->
                    masked() && (buttons "FocusItem").Length=2 && above c (shadeFor c).Handle &&
                    above (onGroup(fun strip -> strip.topWindow)) (shadeFor a).Handle && above (shadeFor d).Handle d)
            with ex -> failwithf "%s. Groups %A, top to bottom %A" ex.Message (service.FocusGroups a) (describeOrder())
            onGroup(fun _ ->
                let _,parent,groups,first,second = focusRows()
                check (first.Checked && second.Checked && service.AltTabScope.IsEmpty) "Focus changed Alt+Tab or replaced a group"
                renderControl "focus-multiple-active" parent.DropDown
                renderControl "focus-groups" groups.DropDown
                first.PerformClick())
            try wait "Removing the first group removed the second" (fun () ->
                    masked() && (buttons "FocusItem").Length=1 && above c (shadeFor c).Handle && above (shadeFor a).Handle a)
            with ex -> failwithf "%s. Groups %A, top to bottom %A" ex.Message (service.FocusGroups a) (describeOrder())
            onGroup(fun _ ->
                let root,parent,_,first,second = focusRows()
                check (not first.Checked && second.Checked) "Wrong group check after removal"
                second.PerformClick()
                check (not second.Checked && (item parent.DropDownItems (tr Strings.Tags.thisGroup)).Available &&
                       not (item parent.DropDownItems (tr Strings.Tags.stop.caption)).Available)
                    "The last unchecked group did not restore the initial focus menu"
                root.Close())
            wait "Unchecking the last group left the overlay" (fun () -> not service.Focusing && noTools())
            service.Run(ToggleAltTabSource(Some physical))
            service.Run ToggleFollowScope
            wait "Following did not select the first group" (fun () -> service.FollowingScope && masked())
            openGroups()
            onGroup(fun _ ->
                let root,parent,_,first,second = focusRows()
                let follow = item parent.DropDownItems (tr Strings.Tags.followScope.caption)
                check (first.Checked && not second.Checked && follow.Checked) "A focused group was unchecked on reopening"
                second.PerformClick()
                check (first.Checked && second.Checked && not follow.Checked) "Manual focus did not detach from Alt+Tab"
                root.Close())
            check (service.AltTabScope=[physical] && not service.FollowingScope) "Manual focus changed the switcher scope"
            service.Run EndFocus
            setScope None
            wait "Focus tools remained after manual editing" noTools
            // A first choice can minimize every other strip. They must still be selectable.
            api.setValue("focusBackground",box "Minimize")
            openGroups()
            onGroup(fun _ ->
                let _,_,_,first,_ = focusRows()
                first.PerformClick())
            wait "The first group did not minimize the background" (fun () -> service.Focusing && small c && small d)
            onGroup(fun _ ->
                let _,_,_,_,second = focusRows()
                check second.Enabled "A minimized strip was disabled"
                second.PerformClick())
            wait "Adding a minimized group did not restore it" (fun () -> not(small a || small b || small c) && small d && small e)
            onGroup(fun _ ->
                let root,_,_,first,second = focusRows()
                check (first.Checked && second.Checked) "A group lost its check after being restored"
                root.Close())
            service.Run EndFocus
            wait "Leaving group focus changed original minimize states" (fun () ->
                not service.Focusing && noTools() && not(small a || small b || small c || small d) && small e)
            (secondGroup :> IGroup).destroy()
            wait "Second focus group did not exit" (fun () -> secondGroup.isExited)
            service.Run(ToggleFocusGroup secondChoice)
            check (not service.Focusing) "A stale group menu acted on a loose window"
            api.setValue("language",previousLanguage)
            Localization.setPreference (unbox<string> previousLanguage)
            api.setValue("focusBackground",box "Minimize")
            let order = onGroup(fun strip -> strip.lorder.list)
            let same = palette (ApplyTagOperation(tag.tagId,MergeTagged))
            choose same (tr Strings.Tags.merge)
            check (obj.ReferenceEquals((grouped()).Value,group) && onGroup(fun strip -> strip.lorder.list)=order)
                  "Merging an identical group replaced it or moved its tabs"
            service.Run(ApplyTagOperation(tag.tagId,MinimizeTagged))
            try wait "Minimizing tagged group" (fun () -> small a && small b && onGroup(fun strip -> strip.isPlacementIdle))
            with ex -> failwithf "%s, iconic %A, idle %b, membership %A" ex.Message (List.map small handles) (onGroup(fun g -> g.isPlacementIdle)) (List.map hasTag handles)
            service.Run(StartFocus(FocusGroup b))
            wait "Focus did not reveal the selected tab of a minimized group" (fun () ->
                service.Focusing && not(small a || small b) && onGroup(fun strip -> strip.isPlacementIdle && strip.topWindow=b))
            service.Run EndFocus
            wait "An originally minimized group was left visible" (fun () ->
                not service.Focusing && small a && small b && not(small c || small d) && onGroup(fun strip -> strip.isPlacementIdle))
            service.Run(ApplyTagOperation(tag.tagId,ShowTagged))
            wait "Restoring tagged group" (fun () -> not(small a || small b) && onGroup(fun strip -> strip.isPlacementIdle))
            service.Run(StartFocus(FocusGroup a))
            wait "Group focus minimized a group member" (fun () -> service.Focusing && small c && small d && not(small a || small b))
            service.Run(ExtendFocus(FocusGroup c))
            wait "Group and independent focus" (fun () -> not(small a || small b || small c) && small d)
            service.Run EndFocus
            wait "Group focus did not restore" (fun () -> not(small c || small d))
            service.Run(StartFocus(FocusGroup c))
            wait "Independent focus failed to minimize a group" (fun () -> small a && small b && small d)
            service.Run(ExtendFocus(FocusTag tag.tagId))
            wait "Window and virtual group focus" (fun () -> not(small a || small b || small c) && small d)
            service.Run(StartFocus(FocusGroup c))
            try wait "Replacing combined focus failed" (fun () -> small a && small b && small d)
            with ex ->
                let states = FocusDesktop.frames None |> List.map(fun frame -> frame.handles,frame.mayHide,frame.minimized)
                failwithf "%s, iconic %A, frames %A" ex.Message (List.map small handles) states
            OS().windowFromHwnd(c).close()
            wait "Last target did not close" (fun () -> not(WinUserApi.IsWindow c))
            wait "Closing the last target did not end focus" (fun () -> not service.Focusing)
            try wait "Closing the last target failed to restore the original group" (fun () -> not(small a || small b || small d) && small e)
            with ex -> failwithf "%s, iconic %A" ex.Message (List.map small handles)
            // A tag spans one pane and a loose window. Adding it to a physical group
            // must include the other window and keep the untagged pane and its ratio.
            wait "Group still settling before split" (fun () -> onGroup(fun strip -> strip.isPlacementIdle))
            let tree = {axis=SideBySide;ratio=0.4;first=Leaf(Occupied a);second=Leaf(Occupied b)}
            let frame = Rect(Pt(100,100),Sz(900,600))
            onGroup(fun strip -> strip.restoreLayout(Split {tree=tree;focused=[Second]},frame))
            let splitReady() = onGroup(fun strip ->
                strip.isPlacementIdle && strip.splitLayout |> Option.exists(fun split -> split.tree=tree))
            wait "The test pair did not split" splitReady
            // Creating the split orders the tabs by pane, independently of their old z-order.
            let splitState() = onGroup(fun strip -> strip.layoutFrame,strip.lorder.list)
            let placed,splitOrder = splitState()
            check (splitOrder=[a;b]) "Split setup did not put the tabs in pane order"
            service.Run(ToggleTag(tag.tagId,[b]))
            service.Run(ToggleTag(tag.tagId,[d]))
            wait "The tag did not cross groups" (fun () -> hasTag a && not(hasTag b) && hasTag d)
            api.setValue("focusBackground",box "Mask")
            service.Run(StartFocus(FocusGroup b))
            wait "Group focus left the loose window above the split" (fun () ->
                masked() && above a (shadeFor a).Handle && above b (shadeFor b).Handle && above (shadeFor d).Handle d)
            clickButton "FocusAdd"
            wait "Could not add a tag to a split" (fun () -> current().IsSome)
            choose (current()).Value "Research"
            let splitMasked() =
                masked() && (shown "FocusShade" |> List.forall(fun shade ->
                    above a shade.Handle && above b shade.Handle && above d shade.Handle))
            try wait "A tagged pane and a loose window should keep both split panes above the mask" (fun () ->
                    splitMasked() && (buttons "FocusItem").Length=2 && splitReady() && small e && WinUserApi.IsZoomed d)
            with ex -> failwithf "%s. Top to bottom %A" ex.Message (describeOrder())
            clickControl (buttons "FocusRemove").Head
            wait "Removing the group hid the tag's split sibling" (fun () ->
                splitMasked() && (buttons "FocusItem").Length=1 && splitReady())
            service.Run(StartFocus(FocusGroup d))
            wait "The replaced split was left in front" (fun () ->
                masked() && splitReady() && (shown "FocusShade" |> List.forall(fun shade ->
                    above shade.Handle a && above shade.Handle b && above d shade.Handle)))
            service.Run EndFocus
            wait "Masking changed a background split" (fun () -> noTools() && splitReady() && splitState()=(placed,splitOrder))
            api.setValue("focusBackground",box "Minimize")
            service.Run(StartFocus(FocusGroup b))
            wait "The split lost a pane during focus" (fun () -> small d && not(small a || small b) && splitReady())
            service.Run(ExtendFocus(FocusTag tag.tagId))
            wait "Adding the tag did not restore the independent window" (fun () ->
                service.Focusing && not(small a || small b || small d) && small e && splitReady())
            service.Run(StartFocus(FocusGroup d))
            wait "The other split did not minimize together" (fun () -> small a && small b && splitReady())
            service.Run(StartFocus(FocusTag tag.tagId))
            wait "A single tagged pane did not restore its split" (fun () -> not(small a || small b || small d) && splitReady())
            service.Run EndFocus
            wait "Focus exit broke a split" (fun () -> not service.Focusing && splitReady())
            let result = splitState()
            check (result=(placed,splitOrder)) (sprintf "Focus moved or reordered the split from %A to %A" (placed,splitOrder) result)
            let menu = palette (ManageTags a)
            let openWindows() = handles |> List.filter WinUserApi.IsWindow
            let beforeDelete = openWindows()
            clickTagButton "Research" DeleteGlyph
            check (not menu.IsClosed && menu.Results.IsEmpty && (addButton()).Visible) "The empty manager lost New tag"
            menu.Close()
            check (openWindows()=beforeDelete && splitReady()) "Deleting a tag closed a window or changed the split"
            check (service.Snapshot=WindowTags.empty && (WindowTags.read WindowCustomizations.identity api.root)=WindowTags.empty) "Deletion left tags behind"
            // With no tags and an explicit selection, the only target needs no submenu.
            onGroup(fun strip ->
                let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
                let selection = strip.ts.GetType().GetProperty("tabSelection",flags).GetValue(strip.ts) :?> TabSelection
                selection.selectBlock(strip.lorder.list,[a;b],false,false))
            openTabMenu()
            onGroup(fun _ ->
                let root = (menuNow()).Value
                let focus = item root.Items (tr Strings.Tags.focusMenu)
                let stack = root.Items.IndexOf(item root.Items (tr Strings.TabMenu.stack))
                check (root.Items.[stack-1] :? ToolStripSeparator && root.Items.[stack+1].Text=tr Strings.Tags.titleMenu &&
                       root.Items.[stack+2]=focus && root.Items.[stack+3] :? ToolStripSeparator)
                    "The multi-selected tab menu split up the Stack, Tags and Focus actions"
                check (not focus.HasDropDownItems) "A single focus target opened a redundant submenu"
                focus.PerformClick()
                if root.Visible then root.Close())
            wait "Focusing a selection did not keep both panes" (fun () ->
                service.Focusing && small d && not(small a || small b) && splitReady())
            service.Run EndFocus
            wait "The direct focus command did not restore the desktop" (fun () -> noTools() && not(small d) && splitReady())
            service.Run(StartFocus(FocusGroup d))
            wait "Focus before shutdown" (fun () -> service.Focusing && small a && small b && onGroup(fun g -> g.isPlacementIdle))
            (program :> IProgram).shutdown()
            wait "Shutdown did not restore the group" (fun () ->
                not service.Focusing && Services.desktop.groups.isEmpty && not(small a || small b || small d) && small e)
            check (WinUserApi.IsZoomed d) "Shutdown disturbed the focused maximized window"
            check ([a;b] |> List.forall(fun hwnd -> WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)=IntPtr.Zero))
                  "Shutdown left a taskbar proxy on a restored window"
        finally
            current() |> Option.iter(fun palette -> palette.Close())
            if service.Focusing then service.Run EndFocus
            Application.DoEvents()
            for window in fixtures() do window.close()
            if not (child.WaitForExit 3000) then child.Kill(); child.WaitForExit()
            if not Services.desktop.groups.isEmpty then program.refresh()
            wait "Test windows left running groups" (fun () -> Services.desktop.groups.isEmpty)
    finally
        Environment.CurrentDirectory <- previous
        for file in ["WindowTabsSettings.json";"WindowTabsSettings.json.bak"] do
            File.Delete(Path.Combine(isolated,file))
        if Directory.EnumerateFileSystemEntries(isolated) |> Seq.isEmpty then Directory.Delete isolated

let groupLabels() =
    use font = ThemeMenuRenderer.menuFont()
    use bold = new Font(font,FontStyle.Bold)
    let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine
    for face in [font;bold] do
        check (GroupMenu.label face "R&D\tProject"="R&&D Project") "A group title was interpreted as a shortcut"
        for text in ["浏览器中的文档";"Project · File Explorer";"🚀 e\u0301"] do
            let short = GroupMenu.label face (String.replicate 30 text)
            check (short.EndsWith("…") && not (Char.IsHighSurrogate short.[short.Length-2]) &&
                   TextRenderer.MeasureText(short,face,Size.Empty,flags).Width<=Dpi.scale 240)
                "Long group titles exceeded their menu column or split a character"

let main() =
    if Environment.GetCommandLineArgs() |> Array.contains "--tag-fixture" then fixture()
    else
        model()
        groupLabels()
        focusPlacement()
        focusTiming()
        focusTransitions()
        closedTagMember()
        pendingTransitions()
        if onHiddenDesktop() then native()
        else printfn "Skipping native focus outside the runner's hidden desktop"
        printfn "PASS: window tags, rules, search, shortcuts, focus and restoration."

TestInit.run main
