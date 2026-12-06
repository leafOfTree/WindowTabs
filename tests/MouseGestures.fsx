// Run through tests/Run-Tests.ps1 -Suites MouseGestures (STA + Application.Run).
// Reading strokes, the gesture table as kept and resolved, presets, the hook's handling of a
// press, and the Mouse gestures page and its dialog in light and dark, from an isolated
// settings directory.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Drawing
open System.Drawing.Imaging
open System.Windows.Forms
open Bemo
open Bemo.Json

let check condition message = if not condition then failwith message
let pump milliseconds =
    let watch = Diagnostics.Stopwatch.StartNew()
    while watch.ElapsedMilliseconds<int64 milliseconds do
        Application.DoEvents()
        Threading.Thread.Sleep(5)

/// A stroke through the corners, a point every 4 pixels, with a wobble of up to `wobble` pixels.
let stroke (corners:(int * int) list) wobble =
    let random = Random(7)
    corners |> List.pairwise |> List.collect(fun ((x0,y0),(x1,y1)) ->
        let steps = max 1 (max (abs(x1-x0)) (abs(y1-y0))/4)
        [ for step in 0..steps-1 ->
            x0+(x1-x0)*step/steps+random.Next(-wobble,wobble+1),y0+(y1-y0)*step/steps+random.Next(-wobble,wobble+1) ])
    |> fun points -> points @ [List.last corners]

let smoothTrail() =
    let segments scale (points:(int * int) list) =
        let at (x,y) = PointF(float32 x*scale,float32 y*scale)
        let path = GestureStroke(at points.Head,scale)
        let lines = ResizeArray<PointF * PointF>()
        let draw a b = lines.Add(a,b)
        for point in points.Tail do path.add(at point,draw)
        path.drawTip(at (List.last points),draw)
        List.ofSeq lines
    let jitter = [0,0;3,2;-2,3;1,-2;0,0]
    check (List.isEmpty (segments 1.0f jitter)) "Small stationary movements left ink outside the anchor"
    let straight = segments 1.0f [0,0;110,0]
    check (straight=segments 1.0f [for x in 0..110 -> x,0]) "The straight stroke changed with mouse sampling frequency"
    check (fst straight.Head=PointF.Empty && snd (List.last straight)=PointF(110.0f,0.0f)) "The line missed a stroke endpoint"
    check (straight |> List.pairwise |> List.forall(fun ((_,tip),(next,_)) -> tip=next)) "The line has gaps between segments"
    let wobble = [yield 0,0
                  for x in 1..120 -> x,(if x%2=0 then 3 else -3)]
    let lines = segments 1.0f wobble
    check (lines.Length>=10 && (lines |> List.take 9 |> List.forall(fun (a,b) -> abs a.Y<1.0f && abs b.Y<1.0f)))
          "An otherwise horizontal stroke followed the full height of the hand tremor"
    let turn = [0,0;100,0;100,100;30,100]
    let corners = segments 1.0f turn
    let includesCorner lines (x,y) =
        lines |> List.exists(fun (_,b) -> b=PointF(float32 x,float32 y))
    check (turn.Tail |> List.forall (includesCorner corners)) "The trail missed a fast turn or its endpoint"
    let dense = [for x in 0..100 -> x,0] @ [for y in 1..100 -> 100,y]
    check (includesCorner (segments 1.0f dense) (100,0)) "Small pointer steps erased a right-angle corner"
    check (includesCorner (segments 1.0f [0,0;100,0;50,0]) (100,0)) "Reversing erased the tip of the stroke"
    let twice (p:PointF) = PointF(2.0f*p.X,2.0f*p.Y)
    check (segments 2.0f turn=(corners |> List.map(fun (a,b) -> twice a,twice b))) "The trail changed shape at 200% DPI"

let freehandRecognition() =
    check (GestureUi.emptyMessage true false true=Strings.MouseGestures.appGesturesOff) "A disabled app claimed to inherit global gestures"
    check (GestureUi.emptyMessage true true true=Strings.MouseGestures.noOwnGestures) "An enabled app omitted its inherited gestures"

    let z = [0,0;100,0;0,90;100,90]
    let sample points = (FreehandGesture.sample 1.0 points).Value
    let binding = { gesture="free:z"; samples=[sample z]; action=GestureKeys([0x250],"Test") }
    // This flatter Z scores about 83% against the template.
    let flat = [0,0;100,0;0,50;100,50]
    let matches minimum = MouseGestures.recognize minimum [binding] 1.0 flat=Gesture binding.gesture
    check (matches 80 && not (matches 87)) "Changing the minimum did not change the same drawing's outcome"
    check (MouseGestures.meetsSimilarity 87 0.13 && not (MouseGestures.meetsSimilarity 87 0.1301)) "The exact cutoff used rounded similarity"
    let right = { gesture="R"; samples=[]; action=GestureCommand "next-tab" }
    let bindings = [right;binding]
    let read = MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault bindings 1.0
    let transformed =
        stroke z 1 |> List.map(fun (x,y) ->
            let px,py = float x,float y
            350+int (1.8*px-0.2*py),160+int (0.2*px+1.8*py))
    check (read transformed=Gesture binding.gesture) "A resized, tilted and unevenly sampled Z was lost"
    check (read (List.rev z)<>Gesture binding.gesture) "Drawing backwards ran the same custom gesture"
    check (read [80,90;82,91;80,90]=NoGesture) "A tiny movement ran a custom gesture"
    check (read [0,0;0,100;80,60;40,0;-30,90]<>Gesture binding.gesture) "An unrelated shape ran the custom action"
    check (read (stroke [10,100;120,101] 1)=Gesture "R") "A freehand binding hid the right gesture"
    let ambiguous = { binding with gesture="free:other"; action=GestureCommand "previous-tab" }
    check (MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault [binding;ambiguous] 1.0 z=Unrecognized) "Ambiguous freehand actions ran"
    check (MouseGestures.recognize 80 [binding;ambiguous] 1.0 flat=Unrecognized) "Lowering similarity let two competing shapes trigger"
    let line = { binding with samples=[sample [0,0;100,0]] }
    check (MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault [right;line] 1.0 [0,0;100,0]=Unrecognized) "An identical direction and freehand shape ran an action"
    let other = [0,0;5,80;55,30;100,85;110,0]
    let trained = { binding with samples=[sample z;sample transformed;sample other] }
    for points in [z;other] do
        check (MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault [trained] 1.0 points=Gesture binding.gesture) "Examples of the same action competed or were ignored"
    let config = { MouseGestures.empty with everywhere=[right]; apps=[{ path="editor.exe"; enabled=true; bindings=[trained] }] }
    let restored = MouseGestures.writeTable config |> string |> JToken.Parse |> MouseGestures.readTable
    check (restored=config) "Freehand samples, keys or scope were lost when reopening settings"
    check (MouseGestures.effective restored "EDITOR.EXE"=[trained;right] && MouseGestures.effective restored "other.exe"=[right]) "Freehand gesture escaped its app scope"
    let paused = MouseGestures.updateApp restored "editor.exe" (fun app -> { app with enabled=false })
    check ((MouseGestures.effective paused "editor.exe").IsEmpty) "A disabled app still recognizes freehand gestures"

let recognizer() =
    let read corners wobble = MouseGestures.read 1.0 (stroke corners wobble)
    check (read [0,0;0,-120] 0=Gesture "U") "A stroke up was not read as up"
    check (read [0,0;0,-100;120,-100] 2=Gesture "UR") "Up then right, with a wobble, was not read"
    check (read [0,0;0,-100;-90,-100] 3=Gesture "UL") "Up then left, with a wobble, was not read"
    // Left, a short way down at the turn, then right: the small detour is dropped.
    check (read [200,0;20,10;10,40;180,48] 3=Gesture "LR") "A sloppy left-then-back stroke was not read as left, right"
    check (read [0,0;0,-100;8,-100;8,0] 2=Gesture "UD") "Up and back down beside itself was not read as up, down"
    check (read [0,0;100,6] 0=Gesture "R") "A slightly slanted line was not read as one stroke"
    check (read [0,0;10,4] 0=NoGesture) "A twitch was read as a gesture"
    check (read [0,0;0,-100;100,-100;100,0] 0=Unrecognized) "Three strokes were read as a gesture"
    // Up, the wrong way left, then back right past where it turned: the left was a slip.
    check (read [0,0;0,-100;-80,-100;70,-100] 2=Gesture "UR") (sprintf "Up, left, then back right was read as %A" (read [0,0;0,-100;-80,-100;70,-100] 2))
    check (read [0,0;-100,0;-100,90;-100,-80] 2=Gesture "LU") "Left, down, then back up was not read as left, up"
    // Turned back only part of the way, short of where it turned, the slip is not put right.
    check (read [0,0;0,-100;-100,-100;-40,-100] 0=Unrecognized) (sprintf "Up, left, then back right part of the way was read as %A" (read [0,0;0,-100;-100,-100;-40,-100] 0))
    check (read [0,0;0,-100;-100,-100;0,-100] 0=Unrecognized) "Up, left, then back right just to the turn was read as a gesture"
    // Back to the first stroke's way is a zigzag, and a wrong first stroke is not put right.
    check (read [0,0;0,-100;8,0;16,-100] 0=Unrecognized) "Up, down, up was read as a gesture"
    check (read [0,0;0,-100;0,0;100,0] 0=Unrecognized) "Up, back down, then right was read as a gesture"
    // A scribble of loops back and forth is not a gesture, however much of it points one way.
    let scribble = [228,74;85,48;75,80;90,110;280,110;430,78;435,98;280,112;200,104;175,60;228,74]
    check (read scribble 3=Unrecognized) (sprintf "A scribble was read as %A" (read scribble 3))
    // Mostly one way, with long detours dropped: too much of the path would go unread.
    let detours = [0,0;-200,0;-200,30;-160,30;-160,60;-120,60;-120,90;-80,90;-80,120]
    check (read detours 0=Unrecognized) (sprintf "A path mostly left out was read as %A" (read detours 0))
    // A curve from going up into going right is still one turn.
    check (read [0,0;0,-80;10,-100;30,-110;140,-112] 2=Gesture "UR") (sprintf "A rounded turn was read as %A" (read [0,0;0,-80;10,-100;30,-110;140,-112] 2))
    // At twice the scale the same small move is still too short.
    check (MouseGestures.read 2.0 (stroke [0,0;40,0] 0)=NoGesture) "Strokes were not measured in logical pixels"
    check (MouseGestures.all.Length=16 && MouseGestures.all |> List.forall(fun gesture -> gesture.Length<=2)) "The gestures to pick from are not the 16 of one or two strokes"

let table() =
    let chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe"
    let editor = @"C:\Tools\editor.exe"
    let back = { samples=[]; gesture="L"; action=GestureKeys([MouseGesturePresets.altLeft],"") }
    let close = { samples=[]; gesture="DR"; action=GestureKeys([MouseGesturePresets.ctrlW],"") }
    let mine = { samples=[]; gesture="RD"; action=GestureKeys([0x0274],"Mine") }
    // Ctrl+K, Ctrl+C, one after another.
    let comment = { samples=[]; gesture="RU"; action=GestureKeys([0x024B;0x0243],"") }
    let start = { MouseGestures.empty with apps=[{ path=chrome; enabled=true; bindings=[back;close] }; { path=editor; enabled=false; bindings=[] }] }
    // An app's own binding wins; others fall back to everything's; an app switched off has none.
    check (MouseGestures.resolve start chrome "L"=Some back) "Chrome's own gesture was not used"
    check (MouseGestures.resolve start "CHROME.EXE" "DR"=Some close) "An app's binding did not override everything's for the same gesture"
    check (MouseGestures.resolve start chrome "UR"=Some { samples=[]; gesture="UR"; action=GestureCommand "next-tab" }) "An app lost the gestures every app has"
    check (MouseGestures.resolve start editor "UR"=None && not (MouseGestures.enabledFor start editor)) "An app switched off still had gestures"
    check (MouseGestures.resolve start @"C:\other.exe" "U"=Some { samples=[]; gesture="U"; action=GestureCommand "search-tabs" }) "An unlisted app lacked everything's gestures"
    check ((MouseGestures.overrides start close).IsSome && (MouseGestures.overrides start back).IsNone) "Overrides were not told apart"
    // A right press is held back only where a gesture does something: with gestures for one app
    // alone, another app's right-drag reaches it.
    let one = { start with everywhere=[] }
    check (MouseGestures.takesPresses one chrome) "The one app given gestures did not take them"
    check (not (MouseGestures.takesPresses one @"C:\other.exe")) "An app with no gestures had its right-drag held back"
    check (not (MouseGestures.takesPresses start editor) && MouseGestures.takesPresses start @"C:\other.exe")
        "Presses were not held back as an app's switch and everything's gestures say"
    // Everywhere's switch off: its gestures are kept but used nowhere; listed apps keep their own.
    let paused = { start with everywhereEnabled=false }
    check (not (MouseGestures.takesPresses paused @"C:\other.exe") && MouseGestures.resolve paused @"C:\other.exe" "U"=None)
        "An unlisted app still had the gestures for all apps with their switch off"
    check (MouseGestures.resolve paused chrome "L"=Some back && MouseGestures.resolve paused chrome "UR"=None)
        "With all apps' gestures off, a listed app lost its own or still borrowed everyone's"
    check (paused.everywhere=start.everywhere) "Switching off the gestures for all apps dropped them"
    let pausedAgain = MouseGestures.readTable (MouseGestures.writeTable paused)
    check (not pausedAgain.everywhereEnabled && pausedAgain.everywhere=start.everywhere) "The switch for all apps' gestures was not kept"
    check (MouseGestures.readTable (JToken.Parse """{"global":[],"apps":[]}""")).everywhereEnabled
        "Settings kept before the switch came read as all apps' gestures off"
    let bare = { one with apps=[{ path=chrome; enabled=true; bindings=[] }] }
    check (not (MouseGestures.takesPresses bare chrome)) "A listed app with no gestures anywhere had its right-drag held back"
    // Kept and read back, field for field.
    let added = MouseGestures.updateApp start chrome (fun app -> { app with bindings=MouseGestures.bind (MouseGestures.bind app.bindings mine) comment })
    let again = MouseGestures.readTable (MouseGestures.writeTable added)
    check (again=added) (sprintf "The gesture table did not survive being written and read: %A" again)
    // One key is kept as a number, as before sequences, so an older version still reads it.
    let written = MouseGestures.writeTable added
    check (written.ToString().Contains("\"keys\":628") || written.ToString().Contains("\"keys\": 628")) (sprintf "One key was not kept as a number: %s" (written.ToString()))
    // Alt+Tab, Alt+menu mask, Alt+Down. The real arrow survives a reload.
    let masked = JToken.Parse """{"keys":[1033,1256,3112],"name":"Switch"}"""
    check (MouseGestures.readAction masked=Some(GestureKeys([0x0409;0x0C28],"Switch"))) "A saved menu mask was replayed or a real key was removed"
    let legacy = MouseGestures.readTable (JToken.Parse """{"global":[{"gesture":"UD","keys":116,"name":""}],"apps":[],"dismissed":[]}""")
    check (legacy.everywhere=[{ samples=[]; gesture="UD"; action=GestureKeys([0x74],"") }]) (sprintf "A key kept as a number was read as %A" legacy.everywhere)
    check (MouseGesturePresets.keysName [0x024B;0x0243] ""="Ctrl+K, Ctrl+C") "Keys one after another were not named in order"
    check (MouseGestures.readTable null=MouseGestures.empty) "A settings file without gestures did not start with the defaults"
    // After one stroke, what a second would do there: everything's up-left and up-right.
    check (MouseGestures.continuations MouseGestures.empty @"C:\other.exe" "U" |> List.map(fun binding -> binding.gesture)=["UL";"UR"]) "The strokes that could follow up were not up-left and up-right"
    check (MouseGestures.continuations MouseGestures.empty @"C:\other.exe" "UL"=[]) "A gesture of two strokes had strokes to follow"
    check (MouseGestures.continuations start editor "U"=[]) "An app switched off had strokes to follow"
    // Binding a gesture already there replaces it in place.
    let replaced = MouseGestures.bind [back;close] { back with action=GestureCommand "next-tab" }
    check (replaced.Length=2 && replaced.Head.action=GestureCommand "next-tab") "Binding a gesture again added a second one"
    // Changing a gesture keeps its place; changed to another's gesture, that one gives way.
    let moved = MouseGestures.rebind [back;close] back.gesture { back with gesture="UR" }
    check (moved=[{ back with gesture="UR" };close]) (sprintf "A changed gesture did not keep its place: %A" moved)
    let taken = MouseGestures.rebind [back;close] back.gesture { back with gesture=close.gesture }
    check (taken=[{ back with gesture=close.gesture }]) (sprintf "A gesture changed to another's did not replace it: %A" taken)
    // Seen running, a browser joins with its preset; taken off, it stays off.
    let seen = MouseGestures.seen MouseGestures.empty @"D:\Edge\msedge.exe" (MouseGesturePresets.bindings "msedge.exe")
    check (seen |> Option.exists(fun t -> t.apps.Length=1 && t.apps.Head.bindings=MouseGesturePresets.browser)) "A browser seen running did not get its preset"
    let removed = MouseGestures.removeApp seen.Value @"D:\Edge\msedge.exe" true
    check (removed.apps.IsEmpty && removed.dismissed=["msedge.exe"]) "Removing a preset app did not remember it"
    check ((MouseGestures.seen removed @"C:\Edge\MSEDGE.EXE" (MouseGesturePresets.bindings "msedge.exe")).IsNone) "A removed preset came back when the app was seen again"
    check ((MouseGestures.addApp removed @"C:\Edge\msedge.exe" []).dismissed.IsEmpty) "Adding an app back by hand kept it dismissed"
    check ((MouseGestures.seen MouseGestures.empty editor None).IsNone) "An app without a preset joined the list on its own"
    check (MouseGesturePresets.bindings "explorer.exe"=Some MouseGesturePresets.explorer && (MouseGesturePresets.bindings "notepad.exe").IsNone) "Presets went to the wrong apps"
    // File Explorer refreshes as a browser does: up and back down sends F5.
    check (MouseGesturePresets.explorer |> List.exists(fun binding -> binding.gesture="UD" && binding.action=GestureKeys([MouseGesturePresets.f5],""))) "File Explorer's preset has no refresh"
    // Keys are named by the preset, the user's name, or else the keys.
    check (MouseGesturePresets.keysName [MouseGesturePresets.altLeft] ""=tr Strings.MouseGestures.back) "Alt+Left was not called Back"
    let row codes name = GestureUi.rowText (GestureKeys(codes,name))
    check (row [0x0409] ""=(Some "Alt+Tab","") && row [0x0409] "Alt+Tab"=(Some "Alt+Tab","")) "Alt+Tab appeared beside its own keycap"
    check (row [0x024B;0x0243] ""=(Some "Ctrl+K, Ctrl+C","")) "A sequence repeated its keycap"
    check (row [0x0409] "Switch windows"=(Some "Alt+Tab","Switch windows")) "The keycap lost its custom name"
    check (snd (row [MouseGesturePresets.altLeft] "")=tr Strings.MouseGestures.back) "The keycap lost its preset name"
    check (MouseGesturePresets.keysName [MouseGesturePresets.altLeft] "Mine"="Mine") "A name of the user's was not kept"
    check (MouseGesturePresets.keysName [0x0274] ""=SettingsShortcut.text 0x0274) "Keys without a name did not show as keys"
    check (tr (Strings.MouseGestures.drawn "UR")<>"" && Localization.all (Strings.MouseGestures.drawn "LD") |> List.forall(fun text -> text<>"")) "A gesture had no words"

/// A key as the box gets it before the window does, while it records.
let pressKey (control:Control) (keys:Keys) =
    let mutable msg = Message()
    let processKey = control.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
    unbox<bool>(processKey.Invoke(control,[|box msg;box keys|]))

/// WindowTabs' own windows take gestures where they have a title bar and can be activated, as
/// Settings, where gestures are tried just after turning them on; not tab strips, menus or popups.
let ownWindows() =
    let caption,popup = int64 WindowsStyles.WS_CAPTION,int64 WindowsStyles.WS_POPUP
    let tool,noActivate = int64 WindowsExtendedStyles.WS_EX_TOOLWINDOW,int64 WindowsExtendedStyles.WS_EX_NOACTIVATE
    check (GestureTargets.ordinary caption 0L) "A window of WindowTabs with a title bar, as Settings, takes no gestures"
    check (not (GestureTargets.ordinary popup tool) && not (GestureTargets.ordinary popup noActivate) && not (GestureTargets.ordinary caption tool) && not (GestureTargets.ordinary popup 0L))
          "A tab strip, menu, popup or tool window of WindowTabs takes gestures"
    // Settings itself, as the app builds it, takes them.
    use form = new Form(ShowInTaskbar=false)
    let style index = WinUserApi.GetWindowLong(form.Handle,index).ToInt64()
    check (GestureTargets.ordinary (style WindowLongFieldOffset.GWL_STYLE) (style WindowLongFieldOffset.GWL_EXSTYLE)) "An ordinary window of the app takes no gestures"

/// Another button pressed while a stroke is drawn gives the gesture up and clicks nothing: its
/// press and release, and the right button's release, are all kept from the app.
let cancelling() =
    use input = new MouseGestureInput(fun _ -> "app.exe")
    let field = typeof<MouseGestureInput>.GetField("state",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
    for down,up in [WindowMessages.WM_LBUTTONDOWN,WindowMessages.WM_LBUTTONUP;WindowMessages.WM_MBUTTONDOWN,WindowMessages.WM_MBUTTONUP] do
        field.SetValue(input,box (Drawing(IntPtr(1),"app.exe")))
        check (input.handle(down,0,0,IntPtr.Zero)) "A button pressed while drawing reached the app"
        check (input.handle(up,0,0,IntPtr.Zero)) "The release of the button that gave the gesture up reached the app"
        check (input.handle(WindowMessages.WM_RBUTTONUP,0,0,IntPtr.Zero) && not input.busy) "The right button's release after giving up reached the app, or left it waiting"
        check (not (input.handle(up,0,0,IntPtr.Zero)) && not (input.handle(down,0,0,IntPtr.Zero))) "A later click was kept from the app"
    // Released in the other order, the right button first, the other release is still kept.
    field.SetValue(input,box (Drawing(IntPtr(1),"app.exe")))
    input.handle(WindowMessages.WM_LBUTTONDOWN,0,0,IntPtr.Zero) |> ignore
    check (input.handle(WindowMessages.WM_RBUTTONUP,0,0,IntPtr.Zero) && input.busy) "Letting the right button go first forgot the left release"
    check (input.handle(WindowMessages.WM_LBUTTONUP,0,0,IntPtr.Zero) && not input.busy) "The left release after the right one reached the app"
    // Two buttons pressed while drawing: each one's release is kept, not only the last one's.
    field.SetValue(input,box (Drawing(IntPtr(1),"app.exe")))
    input.handle(WindowMessages.WM_LBUTTONDOWN,0,0,IntPtr.Zero) |> ignore
    input.handle(WindowMessages.WM_MBUTTONDOWN,0,0,IntPtr.Zero) |> ignore
    check (input.handle(WindowMessages.WM_LBUTTONUP,0,0,IntPtr.Zero) && input.busy) "The first of two buttons pressed while drawing let its release through"
    check (input.handle(WindowMessages.WM_RBUTTONUP,0,0,IntPtr.Zero) && input.busy) "The right release forgot the second button's"
    check (input.handle(WindowMessages.WM_MBUTTONUP,0,0,IntPtr.Zero) && not input.busy) "The second button's release reached the app, or was left waiting"

let render (control:Control) name =
    use image = new Bitmap(max 1 control.Width,max 1 control.Height)
    control.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
    image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",name+".png"),ImageFormat.Png)

let triggersAndKeys() =
    // Win modifier & media key encoding round-trip (backwards-compatible with HOTKEYF_*).
    let winShiftS = SettingsShortcut.encodeVk (int Keys.S) false false true true
    check (SettingsShortcut.hasWin winShiftS && SettingsShortcut.text winShiftS="Shift+Win+S")
          (sprintf "Win+Shift+S encoded as %x (%s)" winShiftS (SettingsShortcut.text winShiftS))
    let hk = Bemo.Win32.HotKeyShortcut(HotKeyControlCode=int16 winShiftS)
    check (hk.IsWinModifier && hk.IsShiftModifier && (hk.RegisterHotKeyModifierFlags &&& HotKeyConstants.MOD_WIN)<>0)
          "HotKeyShortcut lost Win modifier flag"
    let volUp = SettingsShortcut.encodeVk (int Keys.VolumeUp) false false false false
    check (SettingsShortcut.text volUp="Vol+") (sprintf "VolumeUp was named %s" (SettingsShortcut.text volUp))
    // CustomCommands CRUD & JSON round-trip.
    let cmd1 = { id="c1"; name="OCR"; target="Umi-OCR.exe"; args="--screenshot"; hidden=true; code=0x064F }
    let cmd2 = { id="c2"; name=""; target = @"C:\Tools\calc.exe"; args=""; hidden=false; code=0x064F }
    let list1 = CustomCommands.upsert [] cmd1
    let list2 = CustomCommands.upsert list1 cmd2
    check (list2.Length=2 && list2.[0].code=0 && list2.[1].code=0x064F) "Conflicting custom command shortcut was not cleared"
    check (CustomCommands.displayName "" @"C:\Tools\calc.exe"="calc" && CustomCommands.displayName "OCR" "Umi-OCR.exe"="OCR") "CustomCommand display name mismatch"
    check (CustomCommands.read (CustomCommands.write list2)=list2) "CustomCommands did not survive JSON round-trip"
    // GestureRun JSON round-trip.
    let runBinding = { samples=[]; gesture="DL"; action=GestureRun("Umi-OCR.exe","--screenshot",true,"OCR") }
    let runTable = { MouseGestures.empty with everywhere=MouseGestures.bind MouseGestures.empty.everywhere runBinding }
    check (MouseGestures.readTable (MouseGestures.writeTable runTable)=runTable) "GestureRun did not survive JSON round-trip"
    check (Commands.gestureAction runBinding="OCR") "GestureRun was not named properly"
    // MouseTriggers JSON round-trip.
    let trig =
        MouseTriggers.empty
        |> fun t -> MouseTriggers.setEdge t EdgeLeft { up=Some(GestureKeys([volUp],"")); down=Some(GestureCommand "previous-tab"); middle=Some runBinding.action }
        |> fun t -> MouseTriggers.setCorner t CornerTopLeft (Some(GestureCommand "search-tabs"))
    check (MouseTriggers.read (MouseTriggers.write trig)=trig) "MouseTriggers did not survive JSON round-trip"
    let old = MouseTriggers.write trig
    let left = old.["edges"].["left"] :?> JObject
    left.Remove("middle") |> ignore
    let wheelOnly = MouseTriggers.setAction trig (EdgeInput(EdgeLeft,MiddleClick)) None
    check (MouseTriggers.read old=wheelOnly) "Loading wheel-only bindings changed an existing scroll action"
    // Multi-monitor outer edges & corners ignore shared internal borders.
    let leftScreen = Rectangle(-1920,0,1920,1080)
    let mainScreen = Rectangle(0,0,1920,1080)
    let dual = [leftScreen;mainScreen]
    check (MouseTriggers.edgeAt dual 4 -1920 500=Some EdgeLeft) "Outer left edge on negative-coord monitor not detected"
    check (MouseTriggers.edgeAt dual 4 1919 500=Some EdgeRight) "Outer right edge on main monitor not detected"
    check (MouseTriggers.edgeAt dual 4 0 500=None) "Shared internal left edge on main monitor misfired"
    check (MouseTriggers.edgeAt dual 4 -1 500=None) "Shared internal right edge on left monitor misfired"
    check (MouseTriggers.cornerAt dual 6 -1920 0=Some CornerTopLeft) "Outer top-left corner not detected"
    check (MouseTriggers.cornerAt dual 6 1919 1079=Some CornerBottomRight) "Outer bottom-right corner not detected"
    check (MouseTriggers.cornerAt dual 6 0 0=None) "Internal shared top-left corner on main monitor misfired"
    check (MouseTriggers.cornerAt dual 6 -1 0=None) "Internal shared top-right corner on left monitor misfired"
    let offset = [Rectangle(-1280,180,1280,720); mainScreen]
    let buffer = EdgeTriggerBuffer()
    for edge,atEdge,jitter,away in [EdgeTop,0,8,16;EdgeBottom,1079,1071,1063] do
        let band y = buffer.band dual 1.0 200 y
        check (band jitter=3) "Hover alone widened the edge"
        buffer.claim dual 200 atEdge edge
        check (band jitter=12 && band away=3 && band jitter=3) "An edge did not tolerate jitter and then release"
    buffer.claim offset 0 100 EdgeLeft
    check (buffer.band offset 1.0 6 500=3) "A buffered edge activated on a shared seam"

    let cueAt x y = ScreenGestureCue.at trig offset 1.0 3 5 (Point(x,y))
    check ((cueAt 0 500).IsNone && (cueAt 200 100).IsNone) "An internal seam or the desktop interior showed a screen cue"
    check (cueAt 0 100=Some(Rectangle(0,84,3,32),None)) "A configured exposed edge lacked its flush marker"
    check (cueAt 0 0=Some(Rectangle(0,0,15,15),Some CornerTopLeft)) "A bound corner did not take precedence over the edge marker"
    for corner,pt,origin in [CornerTopLeft,Point(0,0),Point(0,0)
                             CornerTopRight,Point(1919,0),Point(1905,0)
                             CornerBottomLeft,Point(-1280,899),Point(-1280,885)
                             CornerBottomRight,Point(1919,1079),Point(1905,1065)] do
        let bound = MouseTriggers.setCorner trig corner (Some(GestureCommand "next-tab"))
        check (ScreenGestureCue.at bound offset 1.0 3 5 pt=Some(Rectangle(origin,Size(15,15)),Some corner)) "The corner cue missed an outer edge"
    for edge,pt,expected in [EdgeRight,Point(1919,500),Rectangle(1917,484,3,32)
                             EdgeTop,Point(500,0),Rectangle(484,0,32,3)
                             EdgeBottom,Point(500,1079),Rectangle(484,1077,32,3)] do
        let bound = MouseTriggers.setAction trig (EdgeInput(edge,ScrollUp)) (Some(GestureCommand "next-tab"))
        check (ScreenGestureCue.at bound offset 1.0 3 5 pt=Some(expected,None)) "The edge marker missed the outermost pixel"
    check ((cueAt 1919 500).IsNone) "An unbound outer edge showed a marker"
    let target x y =
        MouseTriggers.edgeAt offset 4 x y |> Option.bind(fun edge ->
            MouseTriggers.action trig (EdgeInput(edge,MiddleClick)) |> Option.map(fun action -> edge,action))
    let click = EdgeMiddleClick()
    check (not (click.down(target 0 500)) && not click.pending) "A middle press on a shared seam was claimed"
    check (click.down(target 0 100) && click.up(target 0 100)=Some runBinding.action && not click.pending)
          "The exposed part of a partially shared edge did not accept a middle click"
    check ((click.up(target 0 100)).IsNone) "An unmatched release repeated the edge action"
    check (click.down(target 0 100) && (click.up(target 0 500)).IsNone && not click.pending) "Dragging away still triggered a click"
    check (click.down(target 0 100) && (click.up(None)).IsNone && not click.pending) "Removing a binding during a click fired the old action"
    let wheel = EdgeWheelDelta()
    check ([for _ in 1..4 -> wheel.steps(EdgeLeft,30)] = [0;0;0;1]) "One high-resolution notch fired more than once"
    check (wheel.steps(EdgeLeft,-270)=2 && wheel.steps(EdgeLeft,-90)=1) "A multi-notch wheel event lost steps or its remainder"
    check (wheel.steps(EdgeLeft,90)=0 && wheel.steps(EdgeLeft,-90)=0) "Reversing a partial notch fired a step"
    check (wheel.steps(EdgeLeft,90)=0 && wheel.steps(EdgeRight,30)=0) "A different edge inherited fractional movement"
    wheel.reset()
    check (wheel.steps(EdgeRight,90)=0) "An inactive binding retained fractional movement"
    // HotCornerTracker dwell delay & leave hysteresis.
    let tracker = HotCornerTracker()
    let t0 = DateTime(2026,1,1,0,0,0,DateTimeKind.Utc)
    check ((tracker.update dual 6 32 200 -1920 0 t0).IsNone) "Hot corner fired immediately before dwell delay"
    check ((tracker.update dual 6 32 200 -1919 1 (t0.AddMilliseconds 150.0)).IsNone) "Hot corner fired early"
    check (tracker.progress(200,t0.AddMilliseconds 100.0)=0.5) "The corner cue did not track half of the configured dwell"
    check (tracker.update dual 6 32 200 -1919 1 (t0.AddMilliseconds 220.0)=Some CornerTopLeft) "Hot corner did not fire after dwell delay"
    check (tracker.progress(200,t0.AddMilliseconds 221.0)=0.0) "A fired corner kept charging its cue"
    check ((tracker.update dual 6 32 200 -1919 1 (t0.AddMilliseconds 500.0)).IsNone) "Hot corner fired twice without leaving"
    check ((tracker.update dual 6 32 200 -1910 10 (t0.AddMilliseconds 600.0)).IsNone) "Hot corner reset inside leave radius"
    check ((tracker.update dual 6 32 200 -1800 100 (t0.AddMilliseconds 700.0)).IsNone) "Leaving corner fired unexpectedly"
    check ((tracker.update dual 6 32 200 -1920 0 (t0.AddMilliseconds 800.0)).IsNone) "Re-entering corner fired before delay"
    check (tracker.update dual 6 32 200 -1920 0 (t0.AddMilliseconds 1050.0)=Some CornerTopLeft) "Hot corner did not re-fire after leaving and dwelling again"
    // Raw capture token ownership: releasing a stale token must not clear a newer active handler.
    let mutable seen = 0
    let t1 = ShortcutRecording.registerRawCapture (fun _ -> seen <- 1; true)
    let t2 = ShortcutRecording.registerRawCapture (fun _ -> seen <- 2; true)
    ShortcutRecording.releaseRawCapture t1
    check (ShortcutRecording.hasRawCapture() && ShortcutRecording.tryCaptureRaw(0x53,false,false,true,true) && seen=2)
          "Releasing an older raw capture token cleared a newer active handler"
    ShortcutRecording.releaseRawCapture t2
    check (not (ShortcutRecording.hasRawCapture())) "Releasing the active raw capture token left it registered"
    // A key whose press a recording took has its repeats and release taken too, even when taking it
    // ended the recording; a later recording takes nothing of a press it let through.
    let s = 0x53
    let keys = ShortcutRecording.RawKeys()
    let mutable offered = 0
    let mutable token = ShortcutRecording.registerRawCapture (fun _ -> true)
    let taking() =
        offered <- offered+1
        // Taking the third key of a sequence ends the recording in the same press.
        ShortcutRecording.releaseRawCapture token
        true
    check (keys.take(s,true,false,taking) && offered=1) "A Win chord pressed while recording was not taken"
    check (keys.take(s,true,false,taking) && offered=1) "A repeat reached Windows after capture ended"
    check (keys.take(s,false,true,taking)) "The release of a key taken as recording ended reached Windows"
    token <- ShortcutRecording.registerRawCapture (fun _ -> true)
    check (not (keys.take(s,true,false,(fun () -> false)))) "A press the box did not take was kept from Windows"
    check (not (keys.take(s,false,true,(fun () -> false)))) "A later recording took the release of a press it let through"
    // Held down, a taken key repeats: recorded once.
    offered <- 0
    let counting() = offered <- offered+1; true
    for _ in 1..3 do keys.take(s,true,false,counting) |> ignore
    check (offered=1) (sprintf "A held key was recorded %d times" offered)
    check (keys.take(s,false,true,counting)) "The release of a held taken key reached Windows"
    // A release that never came, as across a locked screen, does not take the next one.
    keys.take(s,true,false,counting) |> ignore
    ShortcutRecording.releaseRawCapture token
    keys.reset()
    check (not (keys.take(s,true,false,counting)) && not (keys.take(s,false,true,counting)))
          "After a lost release, the next press's release was kept from Windows"
    // An entry written by hand without an id reads back with the same one each time, so its
    // shortcut can be found and let go.
    let handWritten = JToken.Parse("""[{"target":"notepad.exe","code":1617},{"target":"calc.exe"}]""")
    let ids() = CustomCommands.read handWritten |> List.map(fun c -> c.id)
    check (ids()=ids() && (ids() |> List.distinct |> List.length)=2) (sprintf "Custom commands without ids read back as %A, then %A" (ids()) (ids()))
    check (CustomCommands.tryExecute "  " "" false=Result.Error None) "A blank target was not reported for the caller to word"

let main() =
    smoothTrail()
    freehandRecognition()
    recognizer()
    table()
    triggersAndKeys()
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","gesture-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    let original = Environment.CurrentDirectory
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true, saveDelay=0)
        let api = settings :> ISettings
        Services.register<IFilterService>({ new IFilterService with
            member _.isAppWindow _ = false
            member _.isAppWindowStyle _ = false
            member _.isTabbableWindow _ = false
            member _.isTabbingEnabledForAllProcessesByDefault with get() = true and set _ = ()
            member _.setIsTabbingEnabledForProcess _ _ = ()
            member _.setIsTabbingEnabledForProcesses _ _ = ()
            member _.getIsTabbingEnabledForProcess _ = true })
        check (not (api.getValue("enableMouseGestures") :?> bool)) "Mouse gestures were on before being asked for"
        check (api.getValue("showGestureHint") :?> bool) "The hint by the pointer was off to begin with"
        check (api.getValue("showGestureTrail") :?> bool) "The gesture trail was off to begin with"
        check ((api.getValue("mouseTriggers") :?> MouseTriggerTable)=MouseTriggers.empty) "New settings had active screen triggers"
        let minimum() = api.getValue("freehandSimilarity") :?> int
        check (minimum()=70) "The default freehand similarity changed"
        for input,expected in [-1,0;101,100;80,80] do
            api.setValue("freehandSimilarity",box input)
            check (minimum()=expected) "The saved similarity is outside the setting's range"
        settings.Flush() |> ignore
        settings.clearCaches()
        check (minimum()=80) "The selected similarity did not survive a settings reload"
        api.setValue("freehandSimilarity",box 87)
        check ((api.getValue("hotCornerDelay") :?> int)=200) "Hot corner delay did not default to 200 ms"
        api.setValue("hotCornerDelay",box 9999)
        check ((api.getValue("hotCornerDelay") :?> int)=snd SettingsCatalog.hotCornerDelayRange) "Hot corner delay was not clamped to upper bound on setValue"
        api.setValue("hotCornerDelay",box -25)
        check ((api.getValue("hotCornerDelay") :?> int)=fst SettingsCatalog.hotCornerDelayRange) "Hot corner delay was not clamped to lower bound on setValue"
        api.setValue("hotCornerDelay",box 200)
        // GestureTrail renders and hides without taking focus or leaking.
        do
            use trail = new GestureTrail()
            let origin = Screen.PrimaryScreen.WorkingArea.Location
            let cornerStroke = ResizeArray [origin.X+40,origin.Y+40; origin.X+140,origin.Y+40; origin.X+140,origin.Y+140]
            trail.show(cornerStroke)
            check trail.isVisible "GestureTrail did not show"
            // A stroke that goes on adds to the surface it has rather than painting a new one each tick.
            let surface() =
                typeof<GestureTrail>.GetField("surface",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(trail)
                :?> (Bitmap * Rectangle) option
            let tipVisible (x,y) =
                let bitmap,area = surface().Value
                bitmap.GetPixel(x-area.X,y-area.Y).A>0uy
            check (tipVisible cornerStroke.[cornerStroke.Count-1]) "The live overlay stopped short of the mouse"
            let first = surface()
            cornerStroke.Add((origin.X+150,origin.Y+150))
            trail.show(cornerStroke)
            check (tipVisible cornerStroke.[cornerStroke.Count-1]) "The live tip missed a change of direction"
            check (first.IsSome && surface().IsSome && obj.ReferenceEquals(fst first.Value,fst (surface().Value)))
                  "GestureTrail allocated a new surface for a stroke that stayed within it"
            trail.hide()
            let screen = SystemInformation.VirtualScreen
            let edge = ResizeArray [screen.Left+30,screen.Top;screen.Left+32,screen.Top]
            trail.show(edge)
            let initial = fst (surface()).Value
            for x in 33..48 do
                edge.Add((screen.Left+x,screen.Top))
                trail.show(edge)
                check (obj.ReferenceEquals(initial,fst (surface()).Value)) "A stroke along the screen edge reallocated the trail"
            trail.hide()
            check (not trail.isVisible && (surface()).IsNone) "GestureTrail did not hide, or kept its surface after the stroke"
            let x,y = screen.Left+20,screen.Top+20
            let route = stroke [x+22,y+83;x+88,y+39;x+164,y+36;x+218,y+66;x+248,y+89;x+296,y+87;x+353,y+33] 3
            let snapshot() =
                let bitmap,area = (surface()).Value
                bitmap.Clone(Rectangle(x-area.X,y-area.Y,380,120),PixelFormat.Format32bppPArgb)
            trail.show(ResizeArray route)
            use whole = snapshot()
            trail.hide()
            let samples = ResizeArray()
            for group in List.chunkBySize 7 route do
                samples.AddRange group
                trail.show(samples)
            use incremental = snapshot()
            for row in 0..whole.Height-1 do
                for col in 0..whole.Width-1 do
                    check (whole.GetPixel(col,row)=incremental.GetPixel(col,row)) "The solid line changed between timer ticks"
            incremental.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","gesture-trail-smooth.png"),ImageFormat.Png)
        check (MouseGestureRules.table()=MouseGestures.empty) "A new settings file did not start with the default gestures"
        // The app's switch, as the palette turns it, lists the app with its preset.
        MouseGestureRules.setEnabled @"C:\Program Files\Mozilla Firefox\firefox.exe" false
        settings.Flush() |> ignore
        settings.clearCaches()
        let kept = MouseGestureRules.table()
        check (kept.apps.Length=1 && not kept.apps.Head.enabled && kept.apps.Head.bindings=MouseGesturePresets.browser) "Switching an app off did not keep it, with its preset, across a reload"
        check (not (MouseGestureRules.enabled "firefox.exe")) "The app's switch did not read back off"
        // The page's switch says what it does rather than repeat the page's name above it.
        check (Localization.all Strings.Settings.mouseGestures.caption |> List.forall(fun text -> not (Localization.all Strings.Pages.mouseGestures |> List.contains text)))
              "The gestures switch is called what its page is"
        check ((Commands.find "mouse-gestures-for-app").IsSome && (Commands.find "toggle-mouse-gestures").IsSome && (Commands.find "open-settings-mouse-gestures").IsSome)
              "The palette cannot reach the gestures, their switch or their page"
        // Each edge's scroll and each corner is set from the palette, as on the page.
        let triggers() = api.getValue("mouseTriggers") :?> MouseTriggerTable
        check ([for edge in ["top";"bottom";"left";"right"] do for way in ["up";"down";"middle"] -> "edge-"+edge+"-"+way] @ ["corner-top-left";"corner-top-right";"corner-bottom-left";"corner-bottom-right"]
               |> List.forall(fun id -> (Commands.find id) |> Option.exists(fun command -> command.listed && command.chooses)))
              "The palette cannot set every screen edge's scroll and every corner"
        let corner = (Commands.find "corner-top-left").Value
        let nextTab = tr (Commands.find "next-tab").Value.text.caption
        match corner.run IntPtr.Zero with
        | Choose choices ->
            (choices |> List.find(fun choice -> choice.label=nextTab)).run() |> ignore
            check (MouseTriggers.cornerAction (triggers()) CornerTopLeft=Some(GestureCommand "next-tab") && corner.current IntPtr.Zero=nextTab)
                  "Choosing a command for a corner in the palette did not set it"
        | _ -> failwith "A corner's palette row did not list what it can be set to"
        match (Commands.find "edge-left-down").Value.run IntPtr.Zero with
        | Choose choices ->
            (choices |> List.find(fun choice -> choice.label=nextTab)).run() |> ignore
            check ((MouseTriggers.edgeBinding (triggers()) EdgeLeft).down=Some(GestureCommand "next-tab")) "Choosing a command for an edge's scroll in the palette did not set it"
        | _ -> failwith "An edge's palette row did not list what it can be set to"
        match corner.run IntPtr.Zero with
        | Choose(none::_) ->
            none.run() |> ignore
            check ((MouseTriggers.cornerAction (triggers()) CornerTopLeft).IsNone) "Choosing None for a corner in the palette left its action"
        | _ -> failwith "A corner's palette row did not offer None first"
        api.setValue("mouseTriggers",box MouseTriggers.empty)
        // Start from saved bindings, then change each kind while the input listener is running.
        do
            let action = Some(GestureCommand "next-tab")
            let edge = EdgeInput(EdgeLeft,ScrollDown)
            let corner = HotCorner CornerTopLeft
            let bind slot value = api.setValue("mouseTriggers",box (MouseTriggers.setAction (triggers()) slot value))
            bind corner action
            use input = new MouseTriggerInput()
            let timerField = typeof<MouseTriggerInput>.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                             |> Array.find(fun field -> field.FieldType=typeof<System.Windows.Forms.Timer>)
            let timer = timerField.GetValue(input) :?> System.Windows.Forms.Timer
            check (timer.Enabled && not input.handlesWheel) "A saved corner did not start corner tracking independently"
            bind edge action
            check (timer.Enabled && input.handlesWheel) "Adding an edge while tracking corners did not enable wheel handling"
            bind corner None
            check (timer.Enabled && input.handlesWheel) "Removing the last corner disabled edge feedback"
            bind corner action
            bind edge None
            check (timer.Enabled && not input.handlesWheel) "Removing the last edge also affected corner tracking"
            bind corner None
            check (not timer.Enabled && not input.handlesWheel) "Removing all bindings left screen gestures active"
        // A reset keeps the gestures, as the user's own records, unless app rules are cleared.
        check (not (isNull (SettingsCatalog.resetRoot api.root false false).["mouseGestures"])) "A reset lost the mouse gestures"
        check (isNull (SettingsCatalog.resetRoot api.root true false).["mouseGestures"]) "Clearing app rules kept the mouse gestures"
        MouseGestureRules.setEnabled "firefox.exe" true
        MouseGestureRules.save (MouseGestures.addApp (MouseGestureRules.table()) @"C:\Windows\explorer.exe" MouseGesturePresets.explorer)
        cancelling()
        ownWindows()
        // The commands a gesture can run are listed as the palette lists them: the one used last
        // first, then by category, each in the order defined.
        CommandPalette.remember "close-tab"
        let listed = Commands.inPaletteOrder (Commands.forGestures()) |> List.map(fun command -> command.id)
        let byCategory =
            Commands.forGestures() |> List.filter(fun command -> command.id<>"close-tab")
            |> List.sortBy(fun command -> List.findIndex ((=) command.category) Commands.categories) |> List.map(fun command -> command.id)
        check (listed.Head="close-tab" && listed.Tail=byCategory) (sprintf "The gesture commands were not in the palette's order: %A" listed)
        check (List.findIndex ((=) "previous-tab") listed+1=List.findIndex ((=) "next-tab") listed || List.findIndex ((=) "next-tab") listed+1=List.findIndex ((=) "previous-tab") listed)
              "The next and previous tab commands were not side by side"
        try
            Localization.setPreference "zh"
            use dialog = new MouseGestureDialog(None,MouseGestureRules.table())
            dialog.Show()
            dialog.Choose "DR"
            dialog.Kind.SelectedIndex <- 1
            use popup = dialog.Command.CreateDropDown().Value
            let input = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsSearchBox).Controls.[0] :?> TextBox
            let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
            let caption = (Commands.find "close-tab").Value.text.caption
            let labels() = list.Items |> Seq.cast<string> |> List.ofSeq
            let all = labels()
            check (all |> List.contains caption.zh) "The Chinese command picker did not show the translated label"
            for query in [caption.zh;"  "+caption.en.ToUpperInvariant()+"  "] do
                input.Text <- query
                check (labels() |> List.contains caption.zh) "A localized or English query missed Close tab in Chinese"
                check (not (labels() |> List.contains caption.en)) "English search replaced the displayed translation"
            input.Text <- ""
            check (labels()=all) "Clearing bilingual search changed the command order"
            input.Text <- caption.en
            list.SelectedIndex <- list.Items.IndexOf(caption.zh)
            let keyDown = typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            keyDown.Invoke(input,[|box (KeyEventArgs(Keys.Enter))|]) |> ignore
            dialog.AddButton.PerformClick()
            check (dialog.Result |> Option.exists(fun b -> b.action=GestureCommand "close-tab")) "Choosing an English match saved a different command"
        finally Localization.setPreference (api.getValue "language" :?> string)
        for mode,name in [DarkTheme,"dark";LightTheme,"light"] do
            api.updateAppearance(fun appearance -> { appearance with mode=mode })
            use form = new Form(ClientSize=Size(900,720),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
            let leftUp = EdgeInput(EdgeLeft,ScrollUp)
            let leftDown = EdgeInput(EdgeLeft,ScrollDown)
            let upperLeft = HotCorner CornerTopLeft
            let savedUp = GestureRun("tool.exe","--test",true,"Tool")
            api.setValue("mouseTriggers",box (MouseTriggers.setAction MouseTriggers.empty leftUp (Some savedUp)))
            let view = MouseGestureView()
            let page = (view :> ISettingsView).control
            page.Dock <- DockStyle.Fill
            form.Controls.Add(page)
            SettingsUi.apply form
            form.Show()
            pump 200
            let editor = view.Editor
            let similarity = form.Controls.Find("freehandSimilarity",true).[0] :?> SettingsNumberInput
            let originalGestures = MouseGestureRules.table()
            let drawn = { gesture="free:test"; samples=[(FreehandGesture.sample 1.0 (stroke [0,0;100,0;0,90;100,90] 0)).Value]; action=GestureCommand "next-tab" }
            check (similarity.Visible && not similarity.Enabled && similarity.Parent.Top>=editor.Bottom) "Inactive similarity was not below the gesture list"
            api.setValue("enableMouseGestures",box true)
            check (not similarity.Enabled) "Direction gestures alone enabled freehand similarity"
            MouseGestureRules.save {originalGestures with everywhereEnabled=true; everywhere=drawn::originalGestures.everywhere}
            check similarity.Enabled "Adding a freehand gesture did not enable similarity"
            match (Commands.find "setting-freehand-similarity").Value.run IntPtr.Zero with
            | Ask question -> check ((question.accept "82").IsNone && similarity.Value=82M) "Changing similarity in the palette missed the settings page"
            | _ -> failwith "Similarity could not be changed from the palette"
            similarity.Value <- 87M
            check (minimum()=87) "Editing similarity on the settings page did not change the setting"
            api.setValue("enableMouseGestures",box false)
            check (not similarity.Enabled && minimum()=87) "Disabling gestures lost or enabled similarity"
            MouseGestureRules.save originalGestures
            for id in ["mouse-gestures";"gesture-hint";"gesture-trail"] do
                check (form.Controls.Find(id,true).Length=1) ("Missing gesture switch: "+id)
            let delay = form.Controls.Find("hotCornerDelay",true).[0] :?> SettingsNumberInput
            check (not delay.Visible) "An edge binding showed the corner delay"
            check (editor.Height>Dpi.scale 300) (sprintf "The gesture editor is too short to show its table: %d" editor.Height)
            let screenRow id = editor.Controls.Find("gesture-row-"+id,false)
            let interact (button:Button) inspect =
                let mutable failure = None
                let mutable opened = false
                form.BeginInvoke(MethodInvoker(fun () ->
                    let dialog = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? MouseGestureDialog as d -> Some d | _ -> None)
                    opened <- true
                    try
                        try inspect dialog
                        with ex -> failure <- Some ex
                    finally
                        if dialog.DialogResult=DialogResult.None then dialog.DialogResult <- DialogResult.Cancel)) |> ignore
                button.PerformClick()
                failure |> Option.iter raise
                check opened "The gesture editor did not open"
            let field (d:MouseGestureDialog) key = d.Controls.Find(key,true).[0]
            let click (d:MouseGestureDialog) key = (field d key :?> Button).PerformClick()
            let radio (d:MouseGestureDialog) key = (field d key :?> RadioButton).PerformClick()
            let addScreen = editor.Controls.Find("add-screen-gesture",false).[0] :?> Button
            check (addScreen.Visible && addScreen.Enabled && addScreen.Right<editor.AddGestureButton.Left && addScreen.Top=editor.AddGestureButton.Top)
                  "The global screen shortcut did not appear to the left of Add gesture"
            check (editor.AddGestureButton.Enabled && not editor.AddAppButton.Enabled) "Screen gestures were inaccessible with pointer gestures off"
            check ((screenRow "edge-left-up").Length=1 && (screenRow "edge-left-down").Length=0) "The global list did not show just the configured screen triggers"
            let checkDirectEntry (d:MouseGestureDialog) screen =
                check (d.Controls.Find("gesture-family",true).Length=0) "The gesture dialog still showed a family selector"
                check ((field d "gesture-mode-directions").Visible<>screen && (field d "gesture-mode-freehand").Visible<>screen &&
                       (field d "screen-edge").Visible=screen && (field d "screen-hot-corner").Visible=screen)
                      "The gesture entry point showed the wrong picker"
            interact editor.AddGestureButton (fun d ->
                checkDirectEntry d false
                check (isNull d.CancelButton && d.ControlBox) "The pointer editor still had a Cancel button or lacked the title-bar close button"
                let key = typeof<GestureDialogForm>.GetMethod("ProcessDialogKey",Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
                check (d.Grid.Visible && unbox<bool>(key.Invoke(d,[|box Keys.Escape|])) && d.DialogResult=DialogResult.Cancel && d.Result.IsNone) "Escape did not discard the new gesture"
                check d.Grid.Visible "Add gesture did not open the pointer picker with pointer gestures off")
            interact addScreen (fun d ->
                checkDirectEntry d true
                let target x y = field d (sprintf "screen-target-%d-%d" x y) :?> SettingsActionButton
                let monitor = (target 1 0).Parent
                check ((target 1 0).Top=0 && (target 0 1).Left=0 && (target 2 1).Right=monitor.ClientSize.Width &&
                       (target 1 2).Bottom=monitor.ClientSize.Height && (target 1 0).Kind=SettingsButtonKind.Standard)
                      "Unselected targets did not sit on their screen edges as filled buttons"
                let captions = (d.Keys.Parent :?> TableLayoutPanel)
                for column in [0;1] do
                    let label = captions.GetControlFromPosition(column,0)
                    check (label.Enabled && label.ForeColor=(SettingsColors.current()).description) "An unselected screen position dimmed its field caption"
                check (not d.Kind.Visible && not d.Keys.Visible && not d.AddButton.Visible && not (field d "screen-middle-click").Visible)
                      "The screen editor offered a later step before choosing a position"
                render d ("mouse-gestures-screen-unselected-"+name)
                let prompt = field d "screen-position-prompt"
                check (prompt.Visible && prompt.PointToScreen(Point.Empty).Y >= monitor.RectangleToScreen(monitor.ClientRectangle).Bottom) "The position prompt was not below the screen"
                let choice = field d "screen-hot-corner" :?> RadioButton
                let background() =
                    use image = new Bitmap(choice.Width,choice.Height)
                    choice.DrawToBitmap(image,choice.ClientRectangle)
                    image.GetPixel(choice.Width/2,1)
                let simulate event =
                    typeof<Control>.GetMethod(event,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(choice,[|box EventArgs.Empty|]) |> ignore
                simulate "OnMouseLeave"
                let resting = background()
                simulate "OnMouseEnter"
                check (background()<>resting && not choice.Checked) "Hover did not highlight the unselected radio independently"
                simulate "OnMouseLeave"
                check (background()=resting) "Hover colouring remained after the pointer left"
                let height = d.Height
                check (isNull d.CancelButton) "The screen editor still had a redundant Cancel button"
                let footerSlot = d.AddButton.Parent
                let footer = footerSlot.PointToScreen(Point.Empty)
                let stable() = check (d.Height=height && footerSlot.PointToScreen(Point.Empty)=footer) (sprintf "Changing the screen gesture moved the dialog footer: height %d -> %d, position %A -> %A" height d.Height footer (footerSlot.PointToScreen(Point.Empty)))
                radio d "screen-hot-corner"
                click d "screen-target-2-2"
                check (not prompt.Visible) "A chosen corner still asked for a position"
                stable()
                radio d "screen-edge"
                stable()
                click d "screen-target-0-1"
                check ((target 0 1).Kind=SettingsButtonKind.Primary && d.Kind.Visible && d.AddButton.Visible && (field d "screen-middle-click").Visible) "Choosing an edge did not highlight its button and enable its editors"
                check (d.Kind.SelectedIndex=2 && d.Controls.Find("remove-screen-action",true).Length=0) "Picking a configured edge did not load its program"
                stable()
                radio d "screen-scroll-down"
                stable()
                check (d.Kind.SelectedIndex=0) "Changing direction kept the other direction's binding"
                d.Keys.Sequence <- [0x250]
                click d "screen-target-0-1"
                check (d.Keys.Sequence=[0x250]) "Clicking the selected edge discarded the edited action"
                render d ("mouse-gestures-screen-edge-"+name)
                d.AddButton.PerformClick())
            check (MouseTriggers.action (triggers()) leftUp=Some savedUp && MouseTriggers.action (triggers()) leftDown=Some(GestureKeys([0x250],"")))
                  "Saving one wheel direction changed the other"
            let upRow,downRow = (screenRow "edge-left-up").[0],(screenRow "edge-left-down").[0]
            check (upRow.Height=Dpi.scale 52 && downRow.Top=upRow.Bottom && upRow.Right=editor.ClientSize.Width)
                  "Screen bindings did not fill adjacent gesture-table rows"
            check (downRow.AccessibleName.Contains(SettingsShortcut.sequenceText [0x250])) "The screen row lost its shortcut description"
            use rowImage = new Bitmap(upRow.Width,upRow.Height)
            upRow.DrawToBitmap(rowImage,upRow.ClientRectangle)
            let cellTop = (upRow.Height-Dpi.scale 40)/2
            let inkAt x y = rowImage.GetPixel(Dpi.scale 8+Dpi.scale x,cellTop+y).ToArgb()
            let ground = inkAt 10 (Dpi.scale 13)
            let scanSide x = [for y in Dpi.scale 13..Dpi.scale 26 -> inkAt x y<>ground]
            check (scanSide 7 |> List.forall id) "The active left edge was interrupted"
            let guide = scanSide 32
            check (List.contains true guide && List.contains false guide) "The opposite edge lacked visible gaps in its guide"
            render editor ("mouse-gestures-screen-rows-"+name)
            interact addScreen (fun d ->
                click d "screen-target-0-1"
                radio d "screen-scroll-down"
                radio d "screen-middle-click"
                check (d.Keys.Sequence.IsEmpty) "Middle click inherited the scroll-down shortcut"
                d.Keys.Sequence <- [0x251]
                d.AddButton.PerformClick())
            let middleSlot = EdgeInput(EdgeLeft,MiddleClick)
            check (MouseTriggers.action (triggers()) middleSlot=Some(GestureKeys([0x251],"")) &&
                   MouseTriggers.action (triggers()) leftUp=Some savedUp && MouseTriggers.action (triggers()) leftDown=Some(GestureKeys([0x250],"")))
                  "Saving middle click changed a wheel binding"
            let deleteScreenRow id =
                let row = (screenRow id).[0]
                row.Focus() |> ignore
                let button = row.Controls.Find("delete-screen-binding",false).[0] :?> Button
                check (button.Visible && button.Right<=row.Width) "The row did not expose its delete button"
                button.PerformClick()
            interact ((screenRow "edge-left-middle").[0] :?> Button) (fun d ->
                check ((field d "screen-middle-click" :?> RadioButton).Checked && d.Keys.Sequence=[0x251]) "Middle click reopened as another trigger"
                ())
            deleteScreenRow "edge-left-middle"
            check ((screenRow "edge-left-middle").Length=0 && (screenRow "edge-left-down").Length=1 && (screenRow "edge-left-up").Length=1)
                  "Removing middle click removed a scroll binding"
            interact ((screenRow "edge-left-down").[0] :?> Button) (fun d ->
                check (d.Keys.Sequence=[0x250]) "The main list did not open the configured wheel direction"
                ())
            deleteScreenRow "edge-left-down"
            check ((screenRow "edge-left-down").Length=0 && MouseTriggers.action (triggers()) leftUp=Some savedUp)
                  "Removing a wheel direction did not update the list independently"
            render form ("mouse-gestures-off-"+name)
            api.setValue("enableMouseGestures",box true)
            pump 100
            check (editor.AddGestureButton.Enabled && editor.AddAppButton.Enabled) "Turning gestures on left the page greyed"
            interact addScreen (fun d ->
                checkDirectEntry d true
                check (d.Text=tr Strings.MouseGestures.addScreenGesture && (field d "screen-edge").Visible)
                      "The dedicated global shortcut opened the pointer picker"
                radio d "screen-hot-corner"
                click d "screen-target-2-2"
                check (d.Kind.Enabled) "The dedicated shortcut did not offer corners")
            check (not delay.Visible && (triggers()).corners.IsEmpty) "Cancelling a new corner activated it"
            let previousBindings = MouseGestureRules.table()
            editor.Scope <- Some previousBindings.apps.Head.path
            check (not addScreen.Visible && not (screenRow "edge-left-up").[0].Visible) "A global screen binding appeared as an app binding"
            interact editor.AddGestureButton (fun d ->
                checkDirectEntry d false
                radio d "gesture-mode-freehand"
                check ((field d "freehand-editor").Visible && not d.Grid.Visible) "Add gesture did not offer freehand drawing")
            editor.Scope <- None
            interact addScreen (fun d ->
                radio d "screen-hot-corner"
                click d "screen-target-0-0"
                check (not (field d "screen-scroll-down").Visible) "The wheel direction appeared for a corner"
                d.Kind.SelectedIndex <- 1
                d.Command.SelectedIndex <- 1
                render d ("mouse-gestures-screen-corner-"+name)
                d.AddButton.PerformClick())
            check (editor.Scope.IsNone && addScreen.Visible && MouseGestureRules.table()=previousBindings && (screenRow "corner-top-left").[0].Visible)
                  "Saving a screen gesture did not keep it in the global list"
            check delay.Visible "Saving the first corner did not show the delay"
            delay.Value <- 350M
            let cornerBefore = MouseTriggers.action (triggers()) upperLeft
            interact ((screenRow "corner-top-left").[0] :?> Button) (fun d ->
                check (d.Kind.SelectedIndex=1 && d.Command.SelectedIndex=1) "The corner did not reopen with its command"
                d.Kind.SelectedIndex <- 0
                let dialogKey = typeof<MouseGestureDialog>.GetMethod("ProcessDialogKey",Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
                check (unbox<bool>(dialogKey.Invoke(d,[|box Keys.Escape|])) && d.DialogResult=DialogResult.Cancel) "Escape did not cancel the screen editor")
            check (cornerBefore.IsSome && MouseTriggers.action (triggers()) upperLeft=cornerBefore) "Cancel changed a global screen binding"
            deleteScreenRow "corner-top-left"
            check (not delay.Visible && (triggers()).corners.IsEmpty && MouseTriggers.action (triggers()) leftUp=Some savedUp)
                  "Removing the last corner did not hide its delay independently of the edge binding"
            check ((api.getValue("hotCornerDelay") :?> int)=350) "Removing the last corner lost the chosen delay"
            api.setValue("hotCornerDelay",box 200)
            api.setValue("mouseTriggers",box MouseTriggers.empty)
            render form ("mouse-gestures-"+name)
            // After one stroke, the hint lists where a second would lead, a row each, under it.
            do
                use hint = new GestureHint()
                let pointer = Screen.PrimaryScreen.WorkingArea.Location
                hint.show(Some "U","Next tab",false,[],pointer)
                let alone = hint.Height
                // A stroke that does nothing by itself has no caption, only where it could go on to.
                hint.show(Some "U","",true,["UL","Previous tab";"UR","A much longer action name"],pointer)
                check (hint.Height>=alone+Dpi.scale 52) (sprintf "Two strokes to follow made the hint %d high, from %d" hint.Height alone)
                use font = new Font(UiFace.text "Segoe UI",10.0f)
                check (hint.Width>=TextRenderer.MeasureText("A much longer action name",font).Width+Dpi.scale 34) "A stroke to follow did not fit in the hint"
                // In the settings' face, Segoe UI Variable where Windows has it, as the page beside it.
                let hintFont = typeof<GestureHint>.GetField("font",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(hint) :?> Font
                check (hintFont.Name=font.Name) (sprintf "The hint is set in %s, not %s" hintFont.Name font.Name)
                // Ready to release, the action's row stands on a tint of the accent; a stroke still
                // on its way, with nothing to run yet, has none.
                let theme = name
                let shot name =
                    let image = new Bitmap(hint.Width,hint.Height)
                    hint.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                    image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "gesture-hint-%s-%s.png" name theme))
                    image
                let tinted (image:Bitmap) =
                    let surface = (SettingsColors.current()).surface
                    let y = Dpi.scale 18
                    [ for x in Dpi.scale 8..image.Width-Dpi.scale 8 -> image.GetPixel(x,y) ]
                    |> List.exists(fun pixel -> abs(int pixel.R-int surface.R)+abs(int pixel.G-int surface.G)+abs(int pixel.B-int surface.B)>12)
                hint.show(Some "U","Switch windows",false,["UL","Previous tab";"UR","Next tab"],pointer)
                use readyWithNext = shot "ready-next"
                hint.show(Some "UR","Switch to next tab",false,[],pointer)
                use ready = shot "ready"
                hint.show(Some "U","",true,["UL","Previous tab";"UR","Next tab"],pointer)
                use onItsWay = shot "on-its-way"
                check (SystemInformation.HighContrast || (tinted ready && tinted readyWithNext && not (tinted onItsWay)))
                      "The action that runs on release does not stand out from a stroke still on its way"
                render hint ("mouse-gestures-hint-"+name)
                hint.hide()
            let everywhereColumns = editor.Columns
            editor.Scope <- Some @"C:\Program Files\Mozilla Firefox\firefox.exe"
            check (editor.Columns=everywhereColumns) (sprintf "The columns moved from %A to %A when another app was picked" everywhereColumns editor.Columns)
            // Still and whole at once: nothing plays until the pointer is on a row.
            pump 100
            render form ("mouse-gestures-firefox-"+name)
            // Add gesture now sits right under the gesture rows, above the footer toggles.
            let hintToggle = form.Controls.Find("gesture-hint",true).[0]
            let trailToggle = form.Controls.Find("gesture-trail",true).[0]
            let addBottom = editor.AddGestureButton.Bottom
            check (addBottom+Dpi.scale 44<hintToggle.Top && hintToggle.Top=trailToggle.Top && hintToggle.Right<trailToggle.Left)
                  (sprintf "Add gesture (%d) did not sit above side-by-side footer toggles (%A, %A)" addBottom hintToggle.Bounds trailToggle.Bounds)
            // Hovering the override mark points its tip at the mark, from below it.
            let rows = (MouseGestures.appFor (MouseGestureRules.table()) "firefox.exe").Value.bindings
            let marked = rows |> List.findIndex(fun binding -> binding.gesture="DR")
            let mark = editor.OverrideMark marked
            check (not mark.IsEmpty) "Close web tab showed no override mark"
            // On screen, so the tip is not pushed onto the nearest monitor. The pointer is not
            // really there, so the tip hides again at once; where it was put is what counts.
            form.Location <- Screen.PrimaryScreen.WorkingArea.Location
            pump 50
            let before = Application.OpenForms |> Seq.cast<Form> |> List.ofSeq
            WinUserApi.SendMessage(editor.Handle,0x200,IntPtr.Zero,IntPtr((mark.Y+mark.Height/2)*65536+mark.X+mark.Width/2)) |> ignore
            pump 100
            let opened = Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> not (before |> List.exists(fun b -> obj.ReferenceEquals(b,f)))) |> List.ofSeq
            let markOnScreen = editor.RectangleToScreen(mark)
            form.Location <- Point(-20000,-20000)
            check (opened.Length=1) (sprintf "Hovering the override mark opened %d windows, not one tip" opened.Length)
            let tip = opened.Head.Bounds
            check (tip.Top>=markOnScreen.Bottom && tip.Top<=markOnScreen.Bottom+Dpi.scale 6 && tip.Left<=markOnScreen.Left && tip.Right>=markOnScreen.Right)
                  (sprintf "The override tip at %A is not under its mark at %A" tip markOnScreen)
            WinUserApi.SendMessage(editor.Handle,0x2A3,IntPtr.Zero,IntPtr.Zero) |> ignore
            pump 50
            // A gesture of the list opens in the same dialog, filled in: its gesture picked, what it
            // does set, saved rather than added, and not said to replace itself.
            do
                let table = MouseGestureRules.table()
                let command = Commands.forGestures() |> List.head
                let byCommand = { samples=[]; gesture="DR"; action=GestureCommand command.id }
                use changing = new MouseGestureDialog(None,{ table with everywhere=[byCommand] },byCommand)
                check (changing.Text=tr Strings.MouseGestures.editGesture && changing.AddButton.Text=tr Strings.Common.save) "Changing a gesture did not say so"
                check (changing.Grid.Selected=Some "DR" && changing.Kind.SelectedIndex=1 && changing.Command.Text=tr command.text.caption)
                      (sprintf "The gesture opened to change was not filled in: %A, %d, %s" changing.Grid.Selected changing.Kind.SelectedIndex changing.Command.Text)
                // The keys box is as wide from the start as three combinations need, so it and the
                // name beside it stay put as keys are added.
                use blank = new MouseGestureDialog(None,table)
                let empty = blank.Keys.Width
                blank.Keys.Sequence <- [0x241]
                let one = blank.Keys.Width
                blank.Keys.Sequence <- [0x241;0x242;0x243]
                check (empty=one && one=blank.Keys.Width) (sprintf "The keys box changed width as keys were added: %d, %d, %d" empty one blank.Keys.Width)
                // A gesture an app has of its own that every app has too shows both dots: the app's
                // in its colour, every app's grey beside it.
                do
                    let app = @"C:\Apps\both.exe"
                    let both = { table with everywhere=[{ samples=[]; gesture="U"; action=GestureCommand "next-tab" }]
                                            apps=[{ path=app; enabled=true; bindings=[{ samples=[]; gesture="U"; action=GestureCommand "close-tab" }] }] }
                    use grid = new GestureGrid(Some app,both)
                    use image = new Bitmap(grid.Width,grid.Height)
                    grid.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                    let index = MouseGestures.all |> List.findIndex ((=) "U")
                    let tileSize,gap,header = Dpi.scale 48,Dpi.scale 6,Dpi.scale 26
                    let tileRight = (index % 8)*(tileSize+gap)+tileSize
                    let tileTop = header+(index/8)*(tileSize+gap)
                    let dot = Dpi.scale 6
                    let y = tileTop+Dpi.scale 4+dot/2
                    let near (c:Color) (x:Color) = abs(int c.R-int x.R)+abs(int c.G-int x.G)+abs(int c.B-int x.B)<60
                    let own = image.GetPixel(tileRight-Dpi.scale 5-dot/2,y)
                    let every = image.GetPixel(tileRight-Dpi.scale 5-dot-Dpi.scale 3-dot/2,y)
                    check (near own (GestureUi.warning()) && near every (SettingsColors.current()).muted)
                          (sprintf "A gesture of the app and of every app does not show both dots: %A, %A" own every)
                let byKeys = { samples=[]; gesture="UL"; action=GestureKeys([0x254],"Find") }
                use keyed = new MouseGestureDialog(None,{ table with everywhere=[byKeys] },byKeys)
                check (keyed.Kind.SelectedIndex=0 && keyed.Keys.Sequence=[0x254] && keyed.NameBox.Text="Find")
                      (sprintf "The keys of the gesture opened to change were not filled in: %A %s" keyed.Keys.Sequence keyed.NameBox.Text)
            do
                let table = { MouseGestures.empty with everywhere=[] }
                use record = new MouseGestureDialog(None,table)
                record.Show()
                let get name = record.Controls.Find(name,true).[0]
                let directions = get "gesture-mode-directions" :?> RadioButton
                let freehand = get "gesture-mode-freehand" :?> RadioButton
                let hasAccent (radio:RadioButton) =
                    use image = new Bitmap(radio.Width,radio.Height)
                    radio.DrawToBitmap(image,radio.ClientRectangle)
                    let accent = (SettingsColors.current()).accent.ToArgb()
                    image.GetPixel(1+(Dpi.scale 15)/2,image.Height/2).ToArgb()=accent
                let pad = get "freehand-pad" :?> GesturePad
                check (hasAccent directions && not (hasAccent freehand)) "The selected direction mode did not use the gesture accent"
                check (directions.Checked && not freehand.Checked && record.Grid.Visible && not pad.Visible) "The dialog did not start in direction mode"
                check (record.Controls.Find("gesture-draw-toggle",true).Length=0) "A second gesture drawing entry point is still shown"
                record.Choose "UR"
                freehand.PerformClick()
                check (hasAccent freehand && not (hasAccent directions)) "The gesture accent did not move to freehand mode"
                check (freehand.Checked && not directions.Checked && pad.Visible && not record.Grid.Visible) "A new freehand gesture did not start ready to draw"
                let editor = get "freehand-editor" :?> FreehandEditor
                let gallery = get "freehand-samples"
                for action in [1;2;0] do
                    record.Kind.SelectedIndex <- action
                    check (pad.Height=Dpi.scale 200) "Selecting an action changed the recording canvas height"
                let status = get "freehand-record-status"
                let count = get "freehand-count"
                let plus = get "freehand-new-sample" :?> Button
                let practice = get "freehand-open-practice" :?> Button
                let emptyStrip() = plus.Visible && plus.Enabled && gallery.Controls.Count=0 && practice.Visible && not practice.Enabled && not pad.Visible
                check (not plus.Enabled && pad.Visible && gallery.Controls.Count=0) "First-sample recording was not active"
                let withPractice (button:Button) inspect =
                    let mutable completed = false
                    let mutable failure = None
                    button.BeginInvoke(MethodInvoker(fun () ->
                        let popup = Application.OpenForms.["freehand-practice"]
                        try
                            try
                                check (not (isNull popup) && popup.Visible && popup.Owner=button.FindForm()) "Practice did not open an owned dialog"
                                inspect popup
                                completed <- true
                            with ex -> failure <- Some ex
                        finally
                            if not (isNull popup) then popup.Close())) |> ignore
                    button.PerformClick()
                    failure |> Option.iter raise
                    check completed "Practice did not open from its button"
                let drawOn (pad:GesturePad) points =
                    let send msg (x:int,y:int) =
                        WinUserApi.SendMessage(pad.Handle,msg,IntPtr(if msg=0x202 then 0 else 1),IntPtr((y <<< 16) ||| x)) |> ignore
                    send 0x201 (List.head points)
                    for point in List.tail points do send 0x200 point
                    let x,y = List.last points
                    if points.Length>2 && pad.Cursor=Cursors.Cross then
                        use live = new Bitmap(pad.Width,pad.Height)
                        pad.DrawToBitmap(live,pad.ClientRectangle)
                        check (live.GetPixel(x,y)<>live.GetPixel(pad.Width-10,pad.Height-10)) "The drawing pad left a gap before release"
                        send 0x202 (x,y)
                        if pad.Visible then
                            use released = new Bitmap(pad.Width,pad.Height)
                            pad.DrawToBitmap(released,pad.ClientRectangle)
                            // The pad's border changes on release. The ink inside must stay in place.
                            let inset = Dpi.scale 10
                            for py in inset..pad.Height-inset-1 do
                                for px in inset..pad.Width-inset-1 do
                                    check (live.GetPixel(px,py)=released.GetPixel(px,py)) "Releasing the mouse moved or resized the practice stroke"
                    else send 0x202 (x,y)
                // A turn must leave the ink behind the temporary cursor tip untouched.
                use turning = new GesturePad(Size=pad.Size)
                let move msg (x:int) (y:int) =
                    WinUserApi.SendMessage(turning.Handle,msg,IntPtr(1),IntPtr((y <<< 16) ||| x)) |> ignore
                move 0x201 20 40
                move 0x200 120 40
                use beforeTurn = new Bitmap(turning.Width,turning.Height)
                turning.DrawToBitmap(beforeTurn,turning.ClientRectangle)
                move 0x200 120 100
                use afterTurn = new Bitmap(turning.Width,turning.Height)
                turning.DrawToBitmap(afterTurn,turning.ClientRectangle)
                let stableEnd = 120-Dpi.scale 14-2
                for x in 30..stableEnd do
                    for y in 35..45 do
                        check (beforeTurn.GetPixel(x,y)=afterTurn.GetPixel(x,y)) "Turning the pointer changed the committed stroke"
                move 0x202 120 100
                let draw = drawOn pad
                let z = [10,10;130,10;10,90;130,90]
                let alternate = [12,12;142,15;14,98;144,97]
                record.Keys.Sequence <- [0x250]
                record.AddButton.PerformClick()
                check (record.Result.IsNone && pad.Visible) "An empty recording was accepted or closed"
                check (practice.Visible && not practice.Enabled && practice.Parent=record.AddButton.Parent && practice.Left<record.AddButton.Left) "Practice did not start disabled at the left of the footer"
                let layoutBefore() = practice.PointToScreen(Point.Empty),gallery.PointToScreen(Point.Empty),record.Kind.PointToScreen(Point.Empty),record.Size
                let recordingLayout = layoutBefore()
                draw [12,12;13,12]
                check (pad.Visible && status.Visible && status.Text=tr Strings.MouseGestures.validSample) "An invalid recording ended the drawing"
                draw z
                check (layoutBefore()=recordingLayout) "Saving a sample shifted the gallery, action picker or dialog"
                check ((get "gesture-problem").Text="") "The empty-sample error remained after recording a valid gesture"
                check (editor.Samples.Length=1 && plus.Visible && practice.Enabled && not pad.Visible)
                      "The sample row did not collapse after recording"
                directions.PerformClick()
                check (record.Grid.Visible && record.Grid.Selected=Some "UR" && not pad.Visible) "Switching back lost the selected direction"
                freehand.PerformClick()
                check (editor.Samples.Length=1 && record.Keys.Sequence=[0x250]) "Switching modes lost the freehand draft or its action"
                check (count.Text=tr (Strings.MouseGestures.recordedSamples 1) && not (count.Text.Contains("1"))) "The first sample was displayed as a numbered item"
                check (plus.Visible && plus.Left>=gallery.Right && record.Controls.Find("freehand-test-pad",true).Length=0)
                      "The trailing add button or the opt-in practice entry point was missing"
                let reference = gallery.Controls.[0] :?> GesturePad
                let mouseEvent name (tile:Control) =
                    typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(tile,[|EventArgs.Empty|]) |> ignore
                let remove (tile:Control) = tile.Controls.Find("freehand-remove-sample",false).[0] :?> Button
                reference.Focus() |> ignore
                check (not (remove reference).Visible && plus.Visible) "Focusing a thumbnail exposed the hover-only remove button"
                mouseEvent "OnMouseEnter" reference
                check ((remove reference).Visible) "Hovering a thumbnail did not reveal its remove button"
                mouseEvent "OnMouseLeave" reference
                check (not (remove reference).Visible && plus.Visible) "Leaving a thumbnail did not hide just the remove button"
                let firstSample = editor.Samples
                let flatter = [10,10;130,10;10,45;130,45]
                drawOn reference flatter
                check (editor.Samples=firstSample && not status.Visible) "Drawing on a thumbnail changed the draft"
                withPractice practice (fun popup ->
                    let field name = popup.Controls.Find(name,true).[0]
                    let testPad = field "freehand-test-pad" :?> GesturePad
                    check (testPad.Height=pad.Height) "Practice and recording canvases had different heights"
                    let feedback = field "freehand-status"
                    let keep = field "freehand-add-sample" :?> Button
                    let row = field "freehand-practice-samples"
                    let caption = field "freehand-practice-count"
                    check (row.Controls.Count=1 && row.Visible && row.Bottom<=testPad.Top && caption.Text=count.Text)
                          "Practice did not show the saved sample above its canvas"
                    check (row.Controls.[0].Controls.Count=0 && keep.Text=tr Strings.MouseGestures.saveAsSample)
                          "Practice offered editing on a reference or mislabeled the save action"
                    drawOn testPad flatter
                    check (feedback.Text.Contains(tr Strings.MouseGestures.trialMiss) && not reference.Closest) "An unmatched trial was marked as matched"
                    similarity.Value <- 80M
                    drawOn testPad flatter
                    check (feedback.Text.Contains(tr Strings.MouseGestures.trialMatch) && reference.Closest) "Practice did not use the updated threshold"
                    similarity.Value <- 87M
                    drawOn testPad alternate
                    check (editor.Samples=firstSample && keep.Visible) "Practicing changed the saved samples"
                    check (row.Controls.Count=1 && (row.Controls.[0] :?> GesturePad).Closest) "Practice altered its references during a trial"
                    render popup ("mouse-gestures-practice-"+name)
                    keep.PerformClick()
                    check (row.Controls.Count=2 && caption.Text=tr (Strings.MouseGestures.recordedSamples 2))
                          "Saving a trial did not immediately update the practice sample list"
                    check (editor.Samples.Length=2 && not keep.Visible) "Explicitly keeping a trial did not add one sample"
                    drawOn testPad alternate
                    check (not reference.Closest && (gallery.Controls.[1] :?> GesturePad).Closest && (row.Controls.[1] :?> GesturePad).Closest) "Practice highlighted the wrong drawing"
                    drawOn testPad [12,12;13,12]
                    check (not (gallery.Controls.[1] :?> GesturePad).Closest) "A short stroke left the previous match highlighted")
                check (count.Text=tr (Strings.MouseGestures.recordedSamples 2) && plus.Visible && not pad.Visible) "Closing practice did not restore the sample row"
                withPractice practice (fun popup ->
                    check (not (popup.Controls.Find("freehand-status",true).[0].Visible || popup.Controls.Find("freehand-add-sample",true).[0].Visible))
                          "Reopening practice reused the previous trial")
                let savedSamples = editor.Samples
                render record ("mouse-gestures-freehand-"+name)
                mouseEvent "OnMouseEnter" reference
                check (not (remove gallery.Controls.[1]).Visible) "Hovering a sample revealed another sample's remove button"
                (remove reference).PerformClick()
                check (editor.Samples=[savedSamples.[1]] && not status.Visible) "Deleting the first thumbnail removed the wrong drawing"
                withPractice practice (fun popup ->
                    check (popup.Controls.Find("freehand-practice-samples",true).[0].Controls.Count=1)
                          "Practice retained a sample removed in the editor")
                let last = gallery.Controls.[0]
                typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(last,[|KeyEventArgs(Keys.Delete)|]) |> ignore
                check (emptyStrip() && editor.Samples.IsEmpty) "Deleting the last sample did not restore the idle plus button"
                for points in [z;alternate;z] do
                    plus.PerformClick()
                    draw points
                check (editor.Samples=savedSamples && not pad.Visible) "Explicit recording did not keep only distinct samples"
                record.AddButton.PerformClick()
                let saved = record.Result.Value
                use reopened = new MouseGestureDialog(None,{ table with everywhere=[saved] },saved)
                reopened.Show()
                check ((reopened.Controls.Find("gesture-mode-freehand",true).[0] :?> RadioButton).Checked && not reopened.Grid.Visible) "Editing a freehand gesture opened the direction grid"
                (reopened.Controls.Find("freehand-new-sample",true).[0] :?> Button).PerformClick()
                check (reopened.Controls.Find("freehand-pad",true).[0].Visible) "The optional sample canvas was not open"
                reopened.AddButton.PerformClick()
                check ((reopened.Controls.Find("freehand-samples",true).[0]).Controls.Count=2) "The saved references were missing on reopen"
                check (reopened.Result=Some saved) "Editing changed the gesture ID, samples or action"
                for total in [6;15] do
                    let examples = List.init total (fun i -> saved.samples.[i%2])
                    use many = new MouseGestureDialog(None,table,{ saved with samples=examples })
                    many.Show()
                    let openPractice = many.Controls.Find("freehand-open-practice",true).[0] :?> Button
                    let grid = many.Controls.Find("freehand-samples",true).[0] :?> Panel
                    check (grid.Controls.Count=total && (grid.Controls |> Seq.cast<Control> |> Seq.forall(fun tile -> tile.Top=0))) "Saved thumbnails did not stay on a single row"
                    check (grid.HorizontalScroll.Visible=(total=15) && not grid.VerticalScroll.Visible) "The sample grid overflowed in the wrong direction"
                    if total=15 then
                        grid.ScrollControlIntoView(grid.Controls.[total-1])
                        withPractice openPractice (fun popup ->
                            let row = popup.Controls.Find("freehand-practice-samples",true).[0] :?> Panel
                            row.ScrollControlIntoView(row.Controls.[total-1])
                            check (row.HorizontalScroll.Visible && row.ClientRectangle.Contains(row.Controls.[total-1].Bounds))
                                  "The last practice reference was unreachable"
                            drawOn (popup.Controls.Find("freehand-test-pad",true).[0] :?> GesturePad) z
                            check (row.ClientRectangle.Contains(row.Controls.[0].Bounds) && (row.Controls.[0] :?> GesturePad).Closest)
                                  "The closest sample was offscreen in the practice window"
                            check ((grid.Controls.[0] :?> GesturePad).Closest && grid.ClientRectangle.Contains(grid.Controls.[0].Bounds))
                                  "The closest saved drawing stayed offscreen")
                    grid.ScrollControlIntoView(grid.Controls.[total-1])
                    check (grid.ClientRectangle.Contains(grid.Controls.[total-1].Bounds)) "The last saved drawing could not be seen"
                use competing = new FreehandEditor(pad.Width,[saved],None)
                (competing.Controls.Find("freehand-new-sample",true).[0] :?> Button).PerformClick()
                let competingPad = competing.Controls.Find("freehand-pad",true).[0]
                for msg,(x,y) in [0x201,z.Head;0x200,z.[1];0x200,z.[2];0x202,z.[3]] do
                    WinUserApi.SendMessage(competingPad.Handle,msg,IntPtr(1),IntPtr((y <<< 16) ||| x)) |> ignore
                check (competing.Controls.Find("freehand-record-comparison-warning",true).[0].Text.Contains(tr Strings.MouseGestures.similarShape))
                    "Recording a duplicate shape omitted the conflict warning"
                check (competing.Controls.Find("freehand-record-comparison-warning",true).[0].Text.EndsWith("100%"))
                    "The identical competing sample did not show its similarity"
                let comparison = competing.Controls.Find("freehand-record-comparison",true).[0]
                let warning = competing.Controls.Find("freehand-record-comparison-warning",true).[0]
                check (warning.Parent=comparison.Parent && warning.Top=comparison.Top && warning.Right<=comparison.Left)
                    "The warning and reference samples did not share one row"
                check (comparison.Visible && comparison.Controls.Count=saved.samples.Length)
                    "The conflict warning did not show all saved samples of the similar gesture"
            use dialog = new MouseGestureDialog(editor.Scope,MouseGestureRules.table())
            dialog.StartPosition <- FormStartPosition.Manual
            dialog.Location <- Point(-20000,-20000)
            dialog.Show()
            dialog.Grid.Select(Some "DR")
            pump 1500
            render dialog ("mouse-gestures-dialog-"+name)
            // What the dialog says and which kind is picked leave its buttons where they are.
            let placed() = dialog.ClientSize,dialog.PointToClient(dialog.AddButton.PointToScreen(Point.Empty))
            dialog.Choose "DR"
            pump 50
            // A shortcut to send, the first choice, is picked as the dialog opens.
            check (dialog.Kind.SelectedIndex=0 && dialog.Kind.Text=tr Strings.MouseGestures.sendKeys) "The dialog did not open on sending a shortcut, the first choice"
            let first = placed()
            dialog.Kind.SelectedIndex <- 1
            pump 50
            check (placed()=first) (sprintf "Picking a command moved the dialog from %A to %A" first (placed()))
            dialog.Kind.SelectedIndex <- 2
            pump 50
            check (placed()=first) (sprintf "Picking Run program moved the dialog from %A to %A" first (placed()))
            let rec visibleChildren (parent:Control) = seq {
                for child in parent.Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c.Visible) do
                    yield child
                    yield! visibleChildren child }
            let fields = visibleChildren dialog |> Seq.toList
            let field caption = fields |> List.find(fun c -> c :? TextBox && c.AccessibleName=tr caption)
            let bounds (control:Control) = control.RectangleToScreen(control.ClientRectangle)
            let target = bounds (field Strings.MouseGestures.programTarget).Parent
            let programName = bounds (field Strings.MouseGestures.name).Parent
            let args = bounds (field Strings.MouseGestures.programArgs).Parent
            let browse = fields |> List.find(fun c -> c :? Button && c.Text=tr Strings.MouseGestures.browse) |> bounds
            let toggle = fields |> List.find(fun c -> c :? SettingsToggle && c.AccessibleName=tr Strings.MouseGestures.runHidden)
            let help = fields |> List.find(fun c -> c :? SettingsHelpButton && c.Parent=toggle.Parent)
            check (target.Right<=browse.Left && target.Bottom<=programName.Top && programName.Bottom<=args.Top &&
                   programName.Left=args.Left && programName.Right=args.Right && args.Right=browse.Right &&
                   args.Bottom<=(bounds toggle).Top && (bounds help).Right=args.Right)
                  "Program fields did not align in separate rows above the Run hidden switch"
            check (help.AccessibleDescription=tr Strings.MouseGestures.runHiddenHelp && toggle.AccessibleDescription=help.AccessibleDescription)
                  "Run hidden did not explain the startup window beside the switch"
            render dialog ("mouse-gestures-run-program-"+name)
            let label = toggle.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label)
            for control in [toggle;label;help] do
                typeof<Control>.GetMethod("OnMouseEnter",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(control,[|EventArgs.Empty|]) |> ignore
                let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun f -> f.GetType().Name="SettingsHelpPopup" && f.Visible)
                check (popup.IsSome=(control=help)) "Only the Run hidden info icon should show the hint"
                popup |> Option.iter(fun window -> window.Hide())
            dialog.Kind.SelectedIndex <- 1
            pump 50
            render dialog ("mouse-gestures-dialog-command-"+name)
            dialog.Choose "RL"
            dialog.Kind.SelectedIndex <- 0
            pump 50
            check (placed()=first) (sprintf "Another gesture moved the dialog from %A to %A" first (placed()))
            check (TextRenderer.MeasureText(tr Strings.MouseGestures.runCommand,dialog.Kind.Font).Width+Dpi.scale 60<=dialog.Kind.Width) "The kind list cuts its choices short"
            // Offer the same presses as the low-level hook, including Alt+Tab as the third key.
            // Its repeat and release stay with the recorder after the sequence has finished.
            do
                let raw = ShortcutRecording.rawKeys
                let tab = int Keys.Tab
                let press vk ctrl alt shift =
                    raw.take(vk,true,false,fun () -> ShortcutRecording.tryCaptureRaw(vk,ctrl,alt,shift,false))
                let release vk = raw.take(vk,false,true,fun () -> false)
                dialog.Keys.StartRecording()
                check (ShortcutRecording.routesToRecorder tab && not (press tab false false false)) "Unmodified Tab stopped navigating"
                check (press tab false true false && release tab) "Alt+Tab was not recorded"
                let mask = int (AltMenuMask.inputs()).[0].mkhi.ki.wVk
                check (not (press mask false true false)) "The recording hook swallowed the menu mask"
                check (pressKey dialog.Keys (Keys.Alt ||| enum<Keys> mask) && dialog.Keys.Sequence=[0x0409] && dialog.Keys.IsRecording)
                      "The menu mask following Alt+Tab added a second shortcut"
                check (press (int Keys.Down) false true false && release (int Keys.Down) && dialog.Keys.Sequence=[0x0409;0x0C28])
                      "A real Alt+Down after the menu mask was lost"
                dialog.Keys.StartRecording()
                check (press tab false true true && release tab) "Alt+Shift+Tab escaped the focused recorder"
                check (press (int Keys.Escape) true false false && release (int Keys.Escape)) "Ctrl+Esc escaped the focused recorder"
                check (press tab false true false) "Alt+Tab escaped the focused recorder"
                check (dialog.Keys.Sequence=[0x0509;0x021B;0x0409] && not dialog.Keys.IsRecording) "System shortcuts were encoded incorrectly"
                check (ShortcutRecording.routesToRecorder tab && press tab false true false && release tab) "A held Alt+Tab reached the switcher as recording ended"
                check (not (ShortcutRecording.routesToRecorder tab) && not (press tab false true false)) "Alt+Tab stayed captured after release"
            // Keys to send may be any key: Esc, Delete and Home alone are taken, not read as
            // cancel, clear or refused for lacking Ctrl or Alt, and Esc leaves the dialog open.
            for key in [Keys.Escape;Keys.Delete;Keys.Home;Keys.Enter;Keys.Back] do
                dialog.Keys.StartRecording()
                check (pressKey dialog.Keys key && dialog.Keys.Sequence=[SettingsShortcut.encode key] && dialog.Visible)
                      (sprintf "%A alone was not taken as a key to send: %A" key dialog.Keys.Sequence)
            // Keys pressed one after another make a sequence, up to three; a pause ends it, and
            // recording again starts it afresh.
            dialog.Keys.StartRecording()
            for key in [Keys.Control ||| Keys.K;Keys.Control ||| Keys.C] do pressKey dialog.Keys key |> ignore
            check (dialog.Keys.Sequence=[0x024B;0x0243] && dialog.Keys.IsRecording) (sprintf "Two keys in a row were taken as %A" dialog.Keys.Sequence)
            render dialog ("mouse-gestures-dialog-sequence-"+name)
            pump 1400
            check (not dialog.Keys.IsRecording) "A pause after the keys did not end the recording"
            dialog.Keys.StartRecording()
            for key in [Keys.A;Keys.B;Keys.C;Keys.D] do pressKey dialog.Keys key |> ignore
            check (dialog.Keys.Sequence=[0x41;0x42;0x43] && not dialog.Keys.IsRecording) (sprintf "Keys past three were taken, or kept it recording: %A" dialog.Keys.Sequence)
            check (placed()=first) (sprintf "Three keys moved the dialog from %A to %A" first (placed()))
            dialog.Keys.Clear()
            // A press on the name field's frame, round its text, puts the caret in the text there,
            // at its start on the left and its end on the right, as a native box's margin does.
            do
                let box = dialog.NameBox
                let frame = box.Parent
                box.Text <- "abc"
                let press (x:int) =
                    WinUserApi.SendMessage(frame.Handle,0x201,IntPtr(1),IntPtr((Dpi.scale 3 <<< 16) ||| x)) |> ignore
                    WinUserApi.SendMessage(box.Handle,0x202,IntPtr.Zero,IntPtr((2 <<< 16) ||| 2)) |> ignore
                    box.SelectionStart,box.SelectionLength
                check (press (frame.Width-Dpi.scale 3)=(3,0)) (sprintf "A press on the frame's right margin left the caret at %A" (box.SelectionStart,box.SelectionLength))
                check (press (Dpi.scale 3)=(0,0)) (sprintf "A press on the frame's left margin left the caret at %A" (box.SelectionStart,box.SelectionLength))
                box.Text <- ""
                // Typed into, the field's foot is the accent, as WinUI marks it; left, a plain line.
                let edge() =
                    use image = new Bitmap(frame.Width,frame.Height)
                    frame.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                    image.GetPixel(frame.Width/2,frame.Height-2)
                box.Focus() |> ignore
                pump 50
                if box.Focused then
                    let accent = (SettingsColors.current()).accent
                    let near (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)<90
                    check (near (edge()) accent) (sprintf "The name field's outline was %A while typed into" (edge()))
                    render frame ("mouse-gestures-name-focus-"+name)
                    dialog.Kind.Focus() |> ignore
                    pump 50
                    check (not (near (edge()) accent)) "The name field kept its accent outline after losing the keys"
            // The command list opens under a search box and shows ten rows at most.
            do
                use popup = dialog.Command.CreateDropDown().Value
                let input = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsSearchBox).Controls.[0] :?> TextBox
                let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
                let all = list.Items.Count
                check (all>10 && popup.Height<=10*list.ItemHeight+Dpi.scale 60) (sprintf "The command list is %d px tall for %d commands" popup.Height all)
                check (string list.Items.[0]<>tr Strings.MouseGestures.chooseCommand) "The command list offered its prompt as a choice"
                let names = [ for item in list.Items -> string item ]
                let expected = Commands.inPaletteOrder (Commands.forGestures()) |> List.map(fun command -> tr command.text.caption)
                check (names=expected) (sprintf "The commands are not in the palette's order: %A" (List.truncate 5 names))
                // A wheel notch moves the rows by pixels, eased, not a row at a time.
                WinUserApi.SendMessage(list.Handle,0x20A,IntPtr(-120 <<< 16),IntPtr.Zero) |> ignore
                pump 300
                check (list.Top<0 && list.TopIndex=0) (sprintf "A wheel notch left the rows at %d (top row %d)" list.Top list.TopIndex)
                let closeTab = tr (Commands.find "close-tab").Value.text.caption
                input.Text <- closeTab.ToUpperInvariant()
                check (list.Items.Count>=1 && list.Items.Count<all && string list.Items.[0]=closeTab) (sprintf "Searching for %s left %d rows" closeTab list.Items.Count)
                input.Text <- "tab"
                render list ("mouse-gestures-command-search-"+name)
                input.Text <- ""
                check (list.Items.Count=all) "Clearing the search did not bring every command back"
            dialog.Close()
            // An app is taken off the list from over its gestures, away from its switch: a press
            // beside the switch only picks the app.
            do
                let firefox = @"C:\Program Files\Mozilla Firefox\firefox.exe"
                let press (point:Point) = WinUserApi.SendMessage(editor.Handle,0x201,IntPtr(1),IntPtr((point.Y <<< 16) ||| point.X)) |> ignore
                let listed() = (MouseGestures.appFor (MouseGestureRules.table()) firefox).IsSome
                let entry = (MouseGestureRules.table()).apps |> List.findIndex(fun app -> AppIdentity.same app.path firefox)
                let item = Rectangle(0,Dpi.scale 26+(entry+1)*Dpi.scale 46,max (Dpi.scale 200) (min (Dpi.scale 300) (editor.Width*32/100)),Dpi.scale 44)
                press (Point(item.Right-Dpi.scale 52,item.Top+item.Height/2))
                check (listed() && editor.Scope=Some firefox) "A press beside an app's switch took the app off the list"
                let button = editor.RemoveAppBounds
                press (Point(button.X+button.Width/2,button.Y+button.Height/2))
                check (not (listed()) && editor.Scope=None) "The button over an app's gestures did not take the app off the list"
                MouseGestureRules.save (MouseGestures.addApp (MouseGestureRules.table()) firefox MouseGesturePresets.browser)
            form.Close()
            api.setValue("enableMouseGestures",box false)
        // Picking a gesture over one the app has and adding it replaces that one.
        let before = (MouseGestures.appFor (MouseGestureRules.table()) "firefox.exe").Value.bindings
        MouseGestureRules.save (MouseGestures.updateApp (MouseGestureRules.table()) "firefox.exe" (fun app -> { app with bindings=MouseGestures.bind app.bindings { samples=[]; gesture="L"; action=GestureCommand "previous-tab" } }))
        let after = (MouseGestures.appFor (MouseGestureRules.table()) "firefox.exe").Value.bindings
        check (after.Length=before.Length && after.Head.action=GestureCommand "previous-tab") "Adding a gesture the app had did not replace it"
    finally Environment.CurrentDirectory <- original
    printfn "PASS: strokes read, gesture table kept and resolved, presets, app switch, reset, page and dialog renders."

TestInit.run main
