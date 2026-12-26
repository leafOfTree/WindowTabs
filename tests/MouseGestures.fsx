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

let shortcutBadges() =
    let font = GestureUi.monoFont()
    for chord in ["Alt+,";"Ctrl+Alt+Shift+PgDn";"Win+S"] do
        let width = GestureUi.shortcutWidth chord font
        let height = Dpi.scale 26
        use actual = new Bitmap(width,height)
        use reference = new Bitmap(width+80,height)
        for image in [actual;reference] do
            use g = Graphics.FromImage(image)
            g.Clear(Color.Black)
            let bounds = Rectangle(0,0,image.Width,height)
            if image=actual then GestureUi.drawShortcut g chord font bounds Color.White
            else
                TextRenderer.DrawText(g,chord,font,bounds,Color.White,
                    TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine |||
                    TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)
        for x in 0..width-1 do
            for y in 0..height-1 do
                check (actual.GetPixel(x,y)=reference.GetPixel(x+40,y)) ("Truncated shortcut badge: "+chord)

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
    check (segments 1.0f [0,0;0,-110]=segments 1.0f [for y in 0..110 -> 0,-y])
          "An upward stroke changed with mouse sampling frequency"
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

let gestureTranslations() =
    try
        for code,_,_ in Localization.languages do
            Localization.setPreference code
            let drag = tr Strings.MouseGestures.holdToDrag
            let shift = match code with "es" -> "Mayús" | "de" -> "Umschalt" | "it" -> "Maiusc" | "fr" -> "Maj" | _ -> "Shift"
            let ctrl = if code="de" then "Strg" else "Ctrl"
            check (drag.Contains shift && drag.Contains ctrl && drag.Contains "Alt") (code+" lost a right-drag modifier")
            check ((tr Strings.MouseGestures.everywhereOff).Contains (Localization.plain Strings.MouseGestures.everywhere))
                  (code+" did not name the switch that restores global gestures")
            for preset in [Strings.MouseGestures.browserPreset;Strings.MouseGestures.explorerPreset] do
                for width in [320;650] do
                    let area = Rectangle(Dpi.scale 216,Dpi.scale 24,Dpi.scale width,0)
                    let text,box,link = GestureUi.presetLayout area preset
                    check (not (box.IntersectsWith link) && max box.Right link.Right<=area.Right-Dpi.scale 28)
                          (code+" let the preset, link or dismiss button overlap")
                    check (GestureUi.messageHeight box.Width text<=box.Height &&
                           GestureUi.measure (tr Strings.MouseGestures.startEmpty) (GestureUi.smallFont())<=link.Width)
                          (code+" clipped the gesture preset or its link")
    finally Localization.setPreference "system"

let freehandRecognition() =
    check (GestureUi.emptyMessage true false true=Strings.MouseGestures.appGesturesOff) "A disabled app claimed to inherit global gestures"
    check (GestureUi.emptyMessage true true true=Strings.MouseGestures.noOwnGestures) "An enabled app omitted its inherited gestures"

    let z = [0,0;100,0;0,90;100,90]
    let sample points = (FreehandGesture.sample 1.0 points).Value
    let binding = { gesture="free:z"; samples=[sample z]; action=GestureKeys([0x250],"Test") }
    let display = Commands.gestureScoreRows id [0.125,"A";0.25,"B";0.5,"C"] |> List.map snd
    check (display=["1. A · 87.5%";"2. B · 75.0%"]) "Candidate ranks did not show one final score each"
    let result,scores = MouseGestures.recognitionDetails 70 [binding] 1.0 z
    check (result=Gesture binding.gesture && (scores |> List.head |> fst)<0.0001) "The final gesture feedback lost the matched sample score"
    let flat = [0,0;100,0;0,50;100,50]
    let matches minimum = MouseGestures.recognize minimum [binding] 1.0 flat=Gesture binding.gesture
    let dtw = FreehandGesture.constrainedDtw (sample flat) (sample z)
    let _,flatScores = MouseGestures.recognitionDetails 70 [binding] 1.0 flat
    check (flatScores=[dtw,(binding,sample z)] && dtw<FreehandGesture.distance (sample flat) (sample z)) "Recognition did not use the locally aligned DTW score"
    let cutoff = int (100.0*(1.0-dtw))
    check (matches cutoff && not (matches (cutoff+1))) "Changing the minimum did not change the same drawing's outcome"
    check (MouseGestures.meetsSimilarity 87 0.13 && not (MouseGestures.meetsSimilarity 87 0.1301)) "The exact cutoff used rounded similarity"
    let right = { gesture="R"; samples=[]; action=GestureCommand "next-tab" }
    let shortReplay,longReplay = GestureGlyph.replayDuration right,GestureGlyph.replayDuration binding
    check (longReplay>shortReplay && fst (GestureGlyph.replayFrame (GestureGlyph.press+shortReplay) longReplay)<1.0)
          "A long stroke finished as quickly as a short gesture"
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
    let outline = [180,0;270,0;300,20;320,70;310,105;235,130;90,140;35,134;12,110;8,70;12,20]
    let teeth count =
        outline @ [for i in 1..count do yield 12+25*i,74; yield 19+25*i,20] @ [(160,12)]
    let clean = sample (teeth 0)
    let savedLoop = { binding with samples=[clean] }
    let penalty drawn saved = FreehandGesture.matchDistance drawn saved-FreehandGesture.constrainedDtw drawn saved
    let wobble = sample (outline @ [for x in 14..3..160 -> x,(if x%2=0 then 18 else 22)])
    check (abs (penalty wobble clean)<1e-8) "Small hand tremors were counted as large reversals"
    for count in 1..4 do
        let jagged = sample (teeth count)
        check (abs (penalty jagged clean-0.08*float count)<1e-8) "Extra sawteeth did not accumulate a penalty"
        check (abs (penalty clean jagged)<1e-8) "A reversal present only in the saved drawing was charged as an extra one"
    let jagged = teeth 4
    let trainedLoop = { savedLoop with samples=[clean;sample jagged] }
    check (MouseGestures.recognize 80 [savedLoop] 1.0 jagged=Unrecognized &&
           MouseGestures.recognize 80 [trainedLoop] 1.0 jagged=Gesture trainedLoop.gesture)
          "A scribbled loop triggered, or its deliberately recorded variation did not"
    let ambiguous = { binding with gesture="free:other"; action=GestureCommand "previous-tab" }
    // A single displaced endpoint costs one horizontal DTW step on this flat reference.
    let origin = Array.create FreehandGesture.count (0,0)
    let tip = Array.copy origin
    tip.[tip.Length-1] <- 1000,0
    let endpointCost = sqrt (1.0/float (2*tip.Length))
    check (abs (FreehandGesture.constrainedDtw origin tip-endpointCost)<0.000001) "An endpoint received an extra penalty outside DTW"
    let triggers minimum distances =
        let ranked = distances |> List.mapi(fun i d -> d,(if i=0 then binding else ambiguous))
        MouseGestures.selectRanked minimum ranked = Gesture binding.gesture
    for minimum in [70;80;95] do
        let limit = float (100-minimum)/100.0
        check (triggers minimum [limit] && not (triggers minimum [limit+0.001]))
              "A lone candidate ignored the configured threshold"
        check (triggers minimum [limit;limit+0.001] && not (triggers minimum [limit+0.001;limit+0.30]))
              "The runner-up's score changed the threshold"
    check (not (triggers 80 []) && not (triggers 80 [0.15;0.15])) "An empty ranking or a tied first place triggered"
    let ambiguousResult,topTwo = MouseGestures.recognitionDetails 70 [binding;ambiguous] 1.0 z
    check (ambiguousResult=Unrecognized && topTwo.Length=2 && (topTwo |> List.map fst |> List.distinct).Length=1)
          "An ambiguous recognition lost its two tied candidates"
    check (MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault [binding;ambiguous] 1.0 z=Unrecognized) "Ambiguous freehand actions ran"
    check (MouseGestures.recognize cutoff [binding;ambiguous] 1.0 flat=Unrecognized) "Lowering similarity let two competing shapes trigger"
    let line = { binding with samples=[sample [0,0;100,0]] }
    check (MouseGestures.recognize SettingsCatalog.freehandSimilarityDefault [right;line] 1.0 [0,0;100,0]=Unrecognized) "An identical direction and freehand shape ran an action"
    let other = [0,0;5,80;55,30;100,85;110,0]
    let trained = { binding with samples=[sample z;sample transformed;sample other] }
    for points in [z;other] do
        let result,scores = MouseGestures.recognitionDetails SettingsCatalog.freehandSimilarityDefault [trained] 1.0 points
        check (result=Gesture binding.gesture && scores=[0.0,(trained,sample points)])
              "A multi-sample gesture did not report the drawing that actually matched"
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

/// A timed-out hook stops receiving events, including the release that invalidates
/// a snapshot taken just before SendInput. Replay the batch without real input.
let modifierRestoration() =
    let left,right = int Keys.LControlKey,int Keys.RControlKey
    let keys = [left;right;int Keys.RShiftKey;int Keys.LMenu;int Keys.RWin]
    let batch = GestureActionRunner.isolatedChordInputs (fun vk -> List.contains vk keys) false [int Keys.F5]
    let replay released hookEnd cut =
        let hook = MappedModifiers()
        let pressed = Collections.Generic.HashSet<int>()
        let deliver index vk flags marker up =
            let mutable data = KBDLLHOOKSTRUCT()
            data.vkCode <- vk
            data.flags <- flags
            data.dwExtraInfo <- marker
            let blocked = index<hookEnd && hook.suppressRestore(data,up)
            if not blocked then
                if up then pressed.Remove vk |> ignore else pressed.Add vk |> ignore
        for vk in keys do deliver -2 vk 0 0un false
        for vk in released do deliver -1 vk 0 0un true
        let mutable count = 0
        let mutable first = true
        let send (events:INPUT[]) =
            let accepted = if first then cut else events.Length
            first <- false
            for i in 0..accepted-1 do
                let key = events.[i].mkhi.ki
                let up = key.dwFlags &&& SendInputConstants.KEYEVENTF_KEYUP<>0
                let extended = key.dwFlags &&& SendInputConstants.KEYEVENTF_EXTENDEDKEY<>0
                let flags = LlKeyboardHookFlags.LLKHF_INJECTED ||| (if extended then LlKeyboardHookFlags.LLKHF_EXTENDED else 0)
                deliver count (int key.wVk) flags (unativeint (key.dwExtraInfo.ToInt64())) up
                count <- count+1
            accepted
        GestureActionRunner.sendChordInputs send batch
        Set.ofSeq pressed
    // Lose the hook before the physical release or anywhere in the injected sequence.
    for hookEnd in -1..batch.Length do
        for cut in 0..batch.Length do
            check ((replay keys hookEnd cut).IsEmpty)
                  (sprintf "A modifier stuck with the hook gone at %d and a send of %d events" hookEnd cut)
    for released in [[];[left];[right];[left;right];keys] do
        check (replay released batch.Length batch.Length = Set.difference (Set.ofList keys) (Set.ofList released))
              "A live hook lost a held modifier or restored one already released"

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
    let permitted = GestureTargets.allowsMiddle start (fun h -> if h=1n then chrome else editor)
    check (permitted 1n 1n && not (permitted 1n 2n) && not (permitted 2n 1n))
          "Middle click bypassed the foreground or pointer app exclusion"
    check (MouseGestures.resolve start @"C:\other.exe" "U"=Some { samples=[]; gesture="U"; action=GestureCommand "search-tabs" }) "An unlisted app lacked everything's gestures"
    check ((MouseGestures.overrides start close).IsSome && (MouseGestures.overrides start back).IsNone) "Overrides were not told apart"
    let source = MouseGestures.keyId (SettingsShortcut.encode Keys.F8)
    let globalKey = { back with gesture=source }
    let localKey = { close with gesture=source }
    let mapped = { start with everywhere=[globalKey]; apps=[{ path=chrome; enabled=true; bindings=[localKey] };start.apps.[1]] }
    check (MouseGestures.readTable(MouseGestures.writeTable mapped)=mapped &&
           MouseGestures.resolve mapped chrome source=Some localKey && MouseGestures.resolve mapped editor source=None &&
           MouseGestures.resolve mapped "other.exe" source=Some globalKey) "Key mappings lost their scope or persistence"
    check (not (MouseGestures.takesPresses mapped chrome) && not (MouseGestures.takesPresses mapped "other.exe"))
          "A keyboard-only binding took right clicks from the app"
    let capture = KeyGestureCapture()
    let mutable fired = 0
    let take down matched = capture.take(int Keys.F8,down,not down,fun () -> if matched then fired <- fired+1; true else false)
    check (take true true && take true false && take false false && fired=1) "A held mapped key repeated its action or leaked its release"
    check (not (take true false) && not (take true true) && not (take false true) && take true true && fired=2)
          "A key already held when the foreground changed was remapped"
    let sources = KeyGestureSources()
    let a = int Keys.A
    let injected = LlKeyboardHookFlags.LLKHF_INJECTED
    let event flags extra =
        let mutable key = KBDLLHOOKSTRUCT()
        key.vkCode <- a
        key.flags <- flags
        key.dwExtraInfo <- UIntPtr(uint32 extra)
        key
    check (KeyGestureRouting.accepts(event 0 0) && KeyGestureRouting.accepts(event injected 0) &&
           not (KeyGestureRouting.accepts(event injected AltMenuMask.marker)) &&
           not (KeyGestureRouting.accepts(event (injected ||| LlKeyboardHookFlags.LLKHF_LOWER_IL_INJECTED) 0)))
          "Key remaps must accept ordinary remapper output and skip our own or lower-integrity input"
    let hardware,script = sources.capture 0,sources.capture injected
    let mutable sends = 0
    let send() = sends <- sends+1; true
    check (not (hardware.take(a,true,false,fun () -> false)) && script.take(a,true,false,send) &&
           not (hardware.take(a,false,true,send)) && script.take(a,true,false,send) &&
           script.take(a,false,true,send) && sends=1)
          "A physical A used by a remapper interfered with its simulated Ctrl+A"
    let remap = GestureActionRunner.chordInputs false [int Keys.RControlKey,true] [int Keys.A]
    let keyEvents = remap |> Array.map(fun input -> int input.mkhi.ki.wVk,input.mkhi.ki.dwFlags)
    let restoreMarker = KeyGestureRouting.restoreModifierMarker
    check (keyEvents=[|int Keys.RControlKey,3;int Keys.A,0;int Keys.A,2;int Keys.RControlKey,1;int Keys.RControlKey,3|] &&
           (remap |> Array.map(fun input -> input.mkhi.ki.dwExtraInfo.ToInt32())) =
               [|AltMenuMask.marker;AltMenuMask.marker;AltMenuMask.marker;restoreMarker;restoreMarker|])
          "Ctrl leaked into the destination, was not restored, or a mapped key could trigger itself"
    let edgeTab = GestureActionRunner.isolatedChordInputs ((=) (int Keys.LControlKey)) false [int Keys.Tab]
    check ((edgeTab |> Array.map(fun input -> int input.mkhi.ki.wVk,input.mkhi.ki.dwFlags)) =
              [|int Keys.LControlKey,2;int Keys.Tab,0;int Keys.Tab,2;int Keys.LControlKey,0;int Keys.LControlKey,2|])
          "An edge shortcut sent Ctrl+Tab or left the held Ctrl released"
    let switchReleases fromRemapper chord =
        GestureActionRunner.isolatedChordInputs ((=) (int Keys.LMenu)) fromRemapper [SettingsShortcut.encode chord]
        |> Array.filter(fun input ->
            let key = input.mkhi.ki
            let up = key.dwFlags &&& SendInputConstants.KEYEVENTF_KEYUP<>0
            let message = if up then WindowMessages.WM_KEYUP else WindowMessages.WM_KEYDOWN
            let data = KBDLLHOOKSTRUCT(vkCode=int key.wVk,flags=injected,dwExtraInfo=unativeint(key.dwExtraInfo.ToInt64()))
            SwitchAlt.released message data)
        |> Array.map(fun input -> int input.mkhi.ki.wVk)
    for fromRemapper in [false;true] do
        for chord in [Keys.F8; Keys.Control ||| Keys.C; Keys.Alt ||| Keys.D] do
            check (Array.isEmpty (switchReleases fromRemapper chord))
                  "A temporary Alt release or the following shortcut committed the switcher"
        check (switchReleases fromRemapper (Keys.Alt ||| Keys.Tab)=[|int Keys.Menu|])
              "An intentional Alt+Tab did not finish exactly once"
    for flags,marker in [0,AltMenuMask.marker;injected,0;injected,int 0xFFC3D44Fu] do
        let mutable released = event flags marker
        released.vkCode <- int Keys.RMenu
        check (SwitchAlt.released WindowMessages.WM_SYSKEYUP released) "The switcher missed a real or remapped Alt release"
    // Interrupt Ctrl+Shift+Right, Ctrl+C at every boundary. Even cleanup can be a short write.
    let select = SettingsShortcut.encode (Keys.Control ||| Keys.Shift ||| Keys.Right)
    let copy = SettingsShortcut.encode (Keys.Control ||| Keys.C)
    let sequence = GestureActionRunner.chordInputs true [int Keys.RControlKey,true] [select;copy]
    let keyInfo (input:INPUT) = input.mkhi.ki
    let isUp (key:KEYBDINPUT) = key.dwFlags &&& SendInputConstants.KEYEVENTF_KEYUP<>0
    for cut in 0..sequence.Length do
        let mutable calls = 0
        let cleanup = ResizeArray<KEYBDINPUT>()
        let send (batch:INPUT[]) =
            calls <- calls+1
            if calls=1 then cut
            else
                check (Array.forall (keyInfo >> isUp) batch) "A partial send replayed part of the shortcut"
                cleanup.Add(keyInfo batch.[0])
                1
        GestureActionRunner.sendChordInputs send sequence
        let expected =
            match cut with
            | 2 -> [6]
            | 3 | 5 -> [5;6]
            | 4 -> [4;5;6]
            | 6 -> [6]
            | 8 | 10 -> [10]
            | 9 -> [9;10]
            | 12 -> [12]
            | _ -> []
        check (Seq.toList cleanup=List.map (fun i -> keyInfo sequence.[i]) expected)
              (sprintf "Wrong releases after sending %d gesture events" cut)
    // A transient refusal of cleanup gets one retry. Permanent refusal must not
    // spin on the input thread or replay the shortcut.
    let failures() = (RuntimeMetrics.inputSummary()).["failedShortcutReleases"].Value<int>()
    let before = failures()
    for blocked in [false;true] do
        let mutable calls = 0
        let send (events:INPUT[]) =
            calls <- calls+1
            if calls=1 then events.Length-1
            else
                check (events=[|Array.last remap|] && calls<=3) "A retry sent more than the missing release"
                if calls=2 || blocked then 0 else 1
        GestureActionRunner.sendChordInputs send remap
        check (calls=3 && failures()=before+(if blocked then 1 else 0)) "Release retry or failure count changed"
    let winS = SettingsShortcut.encodeVk (int Keys.S) false false false true
    let destination flags extra =
        let fromAutoHotkey = KeyGestureRouting.hasAutoHotkeySendMarker (event flags extra)
        GestureActionRunner.chordInputs fromAutoHotkey [] [winS]
    let levelZero = 0xFFC3D44Du
    let output = destination injected (int levelZero)
    let tag = KeyGestureRouting.remappedKeyMarker
    check (output |> Array.map(fun i -> i.mkhi.ki.dwExtraInfo) = [|IntPtr AltMenuMask.marker;tag;tag;IntPtr AltMenuMask.marker|])
          "Both edges of the destination S must bypass the active remapper while Win passes normally"
    check (uint32 (tag.ToInt64())=0xFFC3D44Fu && (IntPtr.Size=4 || tag.ToInt64()=int64 0xFFC3D44Fu) &&
           not (KeyGestureRouting.accepts(event injected (int 0xFFC3D44Fu))) &&
           KeyGestureRouting.accepts(event injected (int 0xFFC3D44Du)))
          "Remapped output must pass through without blocking AutoHotkey's ordinary Send input"
    for level in [1;50;100] do
        check ((destination injected (int (levelZero - uint32 level))).[1].mkhi.ki.dwExtraInfo=tag)
              "An AutoHotkey send level lost its compatible output"
    for flags,extra in [injected,0; injected,1234; 0,int levelZero; injected,int (levelZero+1u); injected,int (levelZero-101u)] do
        check ((destination flags extra).[1].mkhi.ki.dwExtraInfo=IntPtr AltMenuMask.marker)
              "A key without an AutoHotkey Send marker got AutoHotkey-specific output"
    if UIntPtr.Size=8 then
        let mutable other = event injected 0
        other.dwExtraInfo <- UIntPtr(0x100000000UL + uint64 levelZero)
        check (not (KeyGestureRouting.hasAutoHotkeySendMarker other)) "A partial 64-bit marker matched AutoHotkey"
    let modifiers = MappedModifiers()
    let modifier key flags marker up =
        let mutable data = event flags marker
        data.vkCode <- int key
        modifiers.suppressRestore(data,up)
    let press key = modifier key 0 0 false
    let restore key = modifier key injected KeyGestureRouting.restoreModifierMarker false
    let release key = modifier key injected KeyGestureRouting.restoreModifierMarker true
    let left,right = Keys.LControlKey,Keys.RControlKey
    press left |> ignore
    modifier right injected 0 false |> ignore
    modifiers.recover (fun _ -> true)
    check (not (restore left) && release left && restore right && restore Keys.LMenu)
          "Hook recovery forgot a held physical Ctrl or invented an unobserved or simulated press"
    modifiers.recover (fun _ -> false)
    check (restore left && not (release left)) "A release missed during hook recovery pressed Ctrl again"
    check (not (KeyGestureRouting.accepts(event injected KeyGestureRouting.restoreModifierMarker)))
          "Restoring a modifier could run another mapping"
    for flags,marker in [0,0;injected,0;injected,int 0xFFC3D44Fu;injected ||| LlKeyboardHookFlags.LLKHF_LOWER_IL_INJECTED,0] do
        check (not (press left || press right)) "A Ctrl press was swallowed"
        // The remapper's release can be ahead of our own Ctrl up / shortcut / restore.
        check (not (modifier left flags marker true)) "The original Ctrl release was swallowed"
        for key in [left;right] do
            check (not (modifier key injected AltMenuMask.marker true)) "The gesture could not isolate its shortcut"
        check (restore left && not (restore right)) "A released Ctrl was pressed again or the other held Ctrl was lost"
        check (not (release left) && release right && not (modifier right 0 restoreMarker true))
              "The restore took a genuine release or let go of the held Ctrl"
        check (restore right) "A physical release carrying the same extra info was ignored"
        press right |> ignore
        modifiers.reset()
        check (restore right) "A delayed restore crossed an input desktop switch"
    for key,other,flags in [left,right,0;right,left,LlKeyboardHookFlags.LLKHF_EXTENDED] do
        check (not (press key || press other || modifier Keys.ControlKey (injected ||| flags) 0 true))
              "A generic Ctrl release was swallowed"
        check (restore key && not (restore other)) "A generic Ctrl release cancelled the wrong side"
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
    let up = [0,100;0,60;0,0]
    let rightTurn = {gesture="UR"; samples=[]; action=GestureCommand "next-tab"}
    let example = (FreehandGesture.sample 1.0 [0,0;100,0;100,100]).Value
    let otherShape = {gesture="free:other"; samples=[example]; action=GestureCommand "previous-tab"}
    let mixed = { MouseGestures.empty with everywhere=[rightTurn;otherShape] }
    check (MouseGestures.drawingHint 80 mixed "" 1.0 up=Some("U",None,None,[rightTurn]) &&
           MouseGestures.recognize 80 mixed.everywhere 1.0 up=Unrecognized)
          "An unrelated freehand sample hid a direction continuation or made the prefix trigger an action"
    let exact = { otherShape with samples=[(FreehandGesture.sample 1.0 up).Value] }
    let right = { rightTurn with gesture="R" }
    let diagonal = [0,0;100,99]
    let withFreehand = { mixed with everywhere=[right;exact] }
    check (MouseGestures.recognize 80 [right] 1.0 diagonal=Gesture "R" &&
           MouseGestures.recognize 80 withFreehand.everywhere 1.0 diagonal=Gesture "R" &&
           MouseGestures.drawingHint 80 withFreehand "" 1.0 diagonal=Some("R",Some right,None,[]))
          "An unrelated freehand binding subjected a configured direction to the freehand threshold"
    let matching = { mixed with everywhere=[rightTurn;exact] }
    check (MouseGestures.drawingHint 80 matching "" 1.0 up=Some(exact.gesture,Some exact,Some exact.samples.Head,[rightTurn]))
          "A matching freehand preview lost its sample or hid the next direction"
    check (MouseGestures.recognize 80 mixed.everywhere 1.0 (up@[100,0])=Gesture "UR") "The completed direction stopped triggering"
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
    let program args name = GestureUi.rowText (GestureRun("shutdown.exe",args,true,name,None))
    check (program "/r /t 60" ""=(None,"shutdown.exe /r /t 60") && program "/l" "Sign out"=(None,"Sign out /l") &&
           program "" "Shutdown"=(None,"Shutdown")) "Program rows did not display their name and configured arguments"
    check (GestureUi.rowText (GestureRun(@"""C:\Tools\my.tool.exe""","",false,"",None))=(None,"my.tool.exe"))
          "An unnamed program lost its filename extension or included its directory"
    check (row [0x0409] ""=(Some "Alt+Tab","") && row [0x0409] "Alt+Tab"=(Some "Alt+Tab","")) "Alt+Tab appeared beside its own keycap"
    check (row [0x024B;0x0243] ""=(Some "Ctrl+K, Ctrl+C","")) "A sequence repeated its keycap"
    check (row [0x0409] "Switch windows"=(Some "Alt+Tab","Switch windows")) "The keycap lost its custom name"
    check (snd (row [MouseGesturePresets.altLeft] "")=tr Strings.MouseGestures.back) "The keycap lost its preset name"
    check (MouseGesturePresets.keysName [MouseGesturePresets.altLeft] "Mine"="Mine") "A name of the user's was not kept"
    check (MouseGesturePresets.keysName [0x0274] ""=SettingsShortcut.text 0x0274) "Keys without a name did not show as keys"
    check (tr (Strings.MouseGestures.drawn "UR")<>"" && Localization.all (Strings.MouseGestures.drawn "LD") |> List.forall(fun text -> text<>"")) "A gesture had no words"

/// A key as the box gets it before the window does, while it records.
let pressKeyMessage (control:Control) (msg:Message) (keys:Keys) =
    let processKey = control.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
    unbox<bool>(processKey.Invoke(control,[|box msg;box keys|]))

let pressKey control keys = pressKeyMessage control (Message()) keys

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

    Services.register<IDesktop>({ new IDesktop with
        member _.isDragging = false
        member _.isEmpty = true
        member _.createGroup _ = failwith "Gesture hit testing does not create groups"
        member _.restartGroup(_,_) = ()
        member _.groups = List2()
        member _.groupExited = Event<IGroup>().Publish
        member _.groupRemoved = Event<IGroup>().Publish
        member _.groupChanged = Event<IGroup>().Publish
        member _.foregroundGroup = None
        member _.adoptIntoPane(_,_,_) = ()
        member _.addExistingWindow(_,_) = ()
        member _.adoptBeside(_,_,_,_) = () })
    // Exercise native hit testing without moving the user's pointer.
    use underlying = new Form(StartPosition=FormStartPosition.Manual,Bounds=Rectangle(100,100,200,160),ShowInTaskbar=false)
    underlying.Show()
    use other = new Form(StartPosition=FormStartPosition.Manual,Bounds=Rectangle(400,100,200,160),ShowInTaskbar=false)
    other.Show()
    let pathFor hwnd = if hwnd=other.Handle then "active.exe" else "under-pointer.exe"
    let table = MouseGestures.addApp { MouseGestures.empty with everywhereEnabled=false } "under-pointer.exe" MouseGestures.defaults
    use child = new Panel(Size=Size(20,20))
    underlying.Controls.Add(child)
    check (GestureTargets.atPress child.Handle pathFor table=Some(underlying.Handle,"under-pointer.exe"))
          "A press over a child did not lock its top-level window and app bindings"
    check ((GestureTargets.atPress other.Handle pathFor table).IsNone)
          "An app with no applicable bindings lost its right button"
    // Hidden-desktop runners have no Explorer shell. Exercise its top-level classes with native HWNDs.
    let globalTable = { table with everywhereEnabled=true }
    let instance = WinBaseApi.GetModuleHandle(IntPtr.Zero)
    let proc = WNDPROC(fun hwnd msg wp lp -> WinUserApi.DefWindowProc(hwnd,msg,wp,lp))
    for name in ["Progman";"WorkerW";"Shell_TrayWnd";"Shell_SecondaryTrayWnd"] do
        let mutable wc = WNDCLASS()
        wc.lpfnWndProc <- proc
        wc.hInstance <- instance
        wc.lpszClassName <- name
        check (WinUserApi.RegisterClass(ref wc)) ("Could not register "+name)
        try
            let shell = WinUserApi.CreateWindowEx(0,name,"",WindowsStyles.WS_POPUP,0,0,200,160,
                                                  IntPtr.Zero,IntPtr.Zero,instance,IntPtr.Zero)
            check (shell<>IntPtr.Zero) ("Could not create "+name)
            try
                let press rules = GestureTargets.atPress shell pathFor rules
                if name="Progman" || name="WorkerW" then
                    check (press globalTable=Some(shell,"")) "The desktop did not use Everywhere gestures"
                    check ((press table).IsNone) "The desktop took a click with Everywhere turned off"
                else
                    check ((press globalTable).IsNone)
                          "The taskbar lost its native right button"
            finally WinUserApi.DestroyWindow(shell) |> ignore
        finally WinUserApi.UnregisterClass(name,instance) |> ignore
    GC.KeepAlive(proc)
    let original = MouseGestureRules.table()
    let code = SettingsShortcut.encode Keys.F8
    let globalKey = { gesture=MouseGestures.keyId code; samples=[]; action=GestureKeys([0x0243],"") }
    let localKey = { globalKey with action=GestureCommand "minimize-window" }
    use mapping = new MouseGestureInput(pathFor)
    try
        let globalTable = { MouseGestures.empty with everywhere=[globalKey] }
        MouseGestureRules.save (MouseGestures.addApp globalTable "active.exe" [localKey])
        check (mapping.HasKeyTriggers && mapping.keyBinding code other.Handle=Some localKey &&
               mapping.keyBinding code underlying.Handle=Some globalKey) "Live key dispatch did not use the foreground app"
        let active,background = mapping.keyBindings other.Handle,mapping.keyBindings underlying.Handle
        use hook = OS().registerKeyboardLLHook(fun _ -> None)
        KeyboardHooks.synchronize(fun () ->
            check (Map.tryFind code active=Some localKey.action && Map.tryFind code background=Some globalKey.action)
                  "The keyboard received another app's gesture binding")
        Services.settings.setValue("enableMouseGestures",box false)
        check (not mapping.HasKeyTriggers && (mapping.keyBinding code other.Handle).IsNone && (mapping.keyBindings other.Handle).IsEmpty) "Disabled key mappings were dispatched"
        Services.settings.setValue("enableMouseGestures",box true)
        MouseGestureRules.save { globalTable with everywhere=[] }
        check (not mapping.HasKeyTriggers && (mapping.keyBinding code underlying.Handle).IsNone && (mapping.keyBindings underlying.Handle).IsEmpty) "Deleted key mappings were dispatched"
    finally
        Services.settings.setValue("enableMouseGestures",box true)
        MouseGestureRules.save original
    let command = GestureCommand "toggle-gesture-trail"
    let setting() = Services.settings.getValue("showGestureTrail") :?> bool
    let before = setting()
    let front = GestureTargets.foreground()
    let background = if front=other.Handle then underlying.Handle else other.Handle
    GestureActionRunner.runMapped false command background
    check (GestureTargets.foreground()=front && setting()=before)
          "A stale keyboard mapping ran against a different foreground window"
    let pid = Win32Helper.GetWindowProcessId(background)
    let complete origin owner window = CustomCommands.finishShortcutLaunch WinUserApi.GetForegroundWindow origin owner (fun () -> window)
    use loading = new Form(ShowInTaskbar=false)
    let waiting origin = CustomCommands.finishShortcutLaunch (fun () -> other.Handle) origin pid (fun () -> loading.Handle)
    check (not (waiting other.Handle) && waiting underlying.Handle)
          "Shortcut launch should wait through an invisible startup window unless foreground ownership changes"
    if front<>IntPtr.Zero then
        check (not (complete front pid IntPtr.Zero)) "Shortcut activation stopped before the program had a window"
        check (complete front -1 background && GestureTargets.foreground()=front) "A shortcut activated another process's window"
        check (complete background pid background && GestureTargets.foreground()=front) "A delayed shortcut launch took focus after a window switch"
        check (complete front pid background && GestureTargets.foreground()=background) "The launched window did not receive foreground activation"
        OS().windowFromHwnd(front).setForeground(true)
    GestureActionRunner.runScreen command background
    check (setting()=before) "An edge action followed focus to a different window while queued"
    GestureActionRunner.runScreen command front
    check (setting()<>before) "A screen action lost its foreground dispatch"
    Services.settings.setValue("showGestureTrail",box before)
    let start = underlying.PointToScreen(Point(75,65))
    let finish = other.PointToScreen(Point(75,65))
    let mouse msg (point:Point) = mapping.handle(msg,point.X,point.Y,IntPtr.Zero)
    try
        MouseGestureRules.save (MouseGestures.addApp { MouseGestures.empty with everywhereEnabled=false }
                                    "under-pointer.exe" [{ gesture="R"; samples=[]; action=command }])
        check (mouse WindowMessages.WM_RBUTTONDOWN start && GestureTargets.foreground()=front)
              "Starting over the inactive app took focus or missed its right press"
        mouse WindowMessages.WM_MOUSEMOVE finish |> ignore
        check (unbox<GesturePress>(field.GetValue(mapping))=Drawing(underlying.Handle,"under-pointer.exe"))
              "Crossing into the other window changed the stroke owner"
        check (mouse WindowMessages.WM_RBUTTONUP finish) "The cross-window stroke was not claimed"
        pump 50
        check (setting()<>before && GestureTargets.foreground()=front)
              "The original app's matched command was lost or activated its window unnecessarily"
        Services.settings.setValue("showGestureTrail",box before)
        let miss = Point(start.X,start.Y+80)
        mouse WindowMessages.WM_RBUTTONDOWN start |> ignore
        mouse WindowMessages.WM_MOUSEMOVE miss |> ignore
        mouse WindowMessages.WM_RBUTTONUP miss |> ignore
        pump 50
        check (setting()=before && GestureTargets.foreground()=front) "An unmatched stroke changed focus or ran a command"
        for drawing in [false;true] do
            check (mouse WindowMessages.WM_RBUTTONDOWN start) "Could not start the cancellation gesture"
            if drawing then mouse WindowMessages.WM_MOUSEMOVE finish |> ignore
            mapping.foregroundChanged(front)
            check (unbox<GesturePress>(field.GetValue(mapping))<>Cancelled) "A redundant foreground event cancelled the stroke"
            mapping.foregroundChanged(background)
            mapping.foregroundChanged(front)
            check (unbox<GesturePress>(field.GetValue(mapping))=Cancelled && mouse WindowMessages.WM_RBUTTONUP finish && not mapping.busy)
                  "An explicit focus change while drawing left the gesture armed"
    finally
        Services.settings.setValue("showGestureTrail",box before)
        MouseGestureRules.save original
    other.Hide()
    let pt = underlying.PointToScreen(Point(70,50))
    let hit() = WinUserApi.WindowFromPoint(POINT(pt.X,pt.Y))
    let foreground = WinUserApi.GetForegroundWindow()
    for cancel in [false;true] do
        field.SetValue(input,box (Pressed(pt,IntPtr.Zero,"app.exe")))
        input.handle(WindowMessages.WM_MOUSEMOVE,pt.X+2,pt.Y,IntPtr.Zero) |> ignore
        Application.DoEvents()
        check (hit()=underlying.Handle) "A pending right click blocked normal hover"
        input.handle(WindowMessages.WM_MOUSEMOVE,pt.X+80,pt.Y,IntPtr.Zero) |> ignore
        Application.DoEvents()
        check (hit()<>underlying.Handle && hit()<>IntPtr.Zero && WinUserApi.GetForegroundWindow()=foreground)
              "Drawing left the underlying hover target exposed or took focus"
        let shield = hit()
        let shieldBounds() = Win32Helper.GetWindowRectangle(shield)
        let screen = Screen.FromPoint(pt).Bounds
        let edge = Point(screen.Right-1,screen.Bottom-1)
        check (not (shieldBounds().Contains edge)) "The hover shield covered a remote corner and its taskbar"
        for display in Screen.AllScreens do
            let corner = Point(display.Bounds.Left,display.Bounds.Bottom-1)
            input.handle(WindowMessages.WM_MOUSEMOVE,corner.X,corner.Y,IntPtr.Zero) |> ignore
            Application.DoEvents()
            let bounds = shieldBounds()
            check (bounds.Contains corner && display.Bounds.Contains bounds && not (bounds.Contains pt))
                  "The hover shield did not follow the pointer within its monitor"
        input.handle(WindowMessages.WM_MOUSEMOVE,pt.X,pt.Y,IntPtr.Zero) |> ignore
        Application.DoEvents()
        check (hit()=shield) "Returning to the gesture's starting window did not block its hover"
        if cancel then
            input.handle(WindowMessages.WM_LBUTTONDOWN,pt.X,pt.Y,IntPtr.Zero) |> ignore
            check (hit()=underlying.Handle) "Cancelling a gesture did not restore normal hover"
            input.handle(WindowMessages.WM_LBUTTONUP,pt.X,pt.Y,IntPtr.Zero) |> ignore
        input.handle(WindowMessages.WM_RBUTTONUP,pt.X,pt.Y,IntPtr.Zero) |> ignore
        Application.DoEvents()
        check (hit()=underlying.Handle && not input.busy) "A released gesture kept its hover window"

    // Complete a stroke with live hints enabled and let the posted recognition run.
    field.SetValue(input,box (Drawing(IntPtr.Zero,"app.exe")))
    input.handle(WindowMessages.WM_MOUSEMOVE,20,100,IntPtr.Zero) |> ignore
    check (input.handle(WindowMessages.WM_RBUTTONUP,20,20,IntPtr.Zero) && not input.busy) "Releasing a gesture left it active"
    Application.DoEvents()
    check (Application.OpenForms |> Seq.cast<Form> |> Seq.exists(fun form -> form :? GestureHint && form.Visible) |> not)
          "Releasing a gesture showed a desktop result popup"

let render (control:Control) name =
    use image = new Bitmap(max 1 control.Width,max 1 control.Height)
    control.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
    image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",name+".png"),ImageFormat.Png)

let triggersAndKeys() =
    // Win modifier & media key encoding round-trip (backwards-compatible with HOTKEYF_*).
    let winShiftS = SettingsShortcut.encodeVk (int Keys.S) false false true true
    check (SettingsShortcut.hasWin winShiftS && SettingsShortcut.text winShiftS="Win+Shift+S")
          (sprintf "Win+Shift+S encoded as %x (%s)" winShiftS (SettingsShortcut.text winShiftS))
    let held = Keys.Control ||| Keys.Alt ||| Keys.Shift
    check (SettingsShortcut.heldPartsWithWin held true=["Win";"Ctrl";"Alt";"Shift"] &&
           SettingsShortcut.parts (SettingsShortcut.encodeWithWin (held ||| Keys.T) true)=["Win";"Ctrl";"Alt";"Shift";"T"])
          "The recorder and saved shortcut used different modifier orders"
    let hk = Bemo.Win32.HotKeyShortcut(HotKeyControlCode=int16 winShiftS)
    check (hk.IsWinModifier && hk.IsShiftModifier && (hk.RegisterHotKeyModifierFlags &&& HotKeyConstants.MOD_WIN)<>0)
          "HotKeyShortcut lost Win modifier flag"
    let volUp = SettingsShortcut.encodeVk (int Keys.VolumeUp) false false false false
    check (SettingsShortcut.text volUp="Vol+") (sprintf "VolumeUp was named %s" (SettingsShortcut.text volUp))
    // CustomCommands CRUD & JSON round-trip.
    let cmd1 = { id="c1"; name="OCR"; target="Umi-OCR.exe"; args="--screenshot"; hidden=true; code=0x064F; autofill=Some {nameFromTarget=false;argsFromPreset=false} }
    let cmd2 = { id="c2"; name=""; target = @"C:\Tools\calc.exe"; args=""; hidden=false; code=0x064F; autofill=None }
    let list1 = CustomCommands.upsert [] cmd1
    let list2 = CustomCommands.upsert list1 cmd2
    check (list2.Length=2 && list2.[0].code=0 && list2.[1].code=0x064F) "Conflicting custom command shortcut was not cleared"
    check (CustomCommands.displayName "" @"C:\Tools\calc.exe"="calc" && CustomCommands.displayName "OCR" "Umi-OCR.exe"="OCR") "CustomCommand display name mismatch"
    check (CustomCommands.read (CustomCommands.write list2)=list2) "CustomCommands did not survive JSON round-trip"
    do
        use target = new TextBox()
        use arguments = new TextBox()
        use caption = new TextBox()
        let program = SettingsUi.ProgramEditor(target,arguments,caption)
        let camera = @"shell:AppsFolder\Microsoft.WindowsCamera_8wekyb3d8bbwe!App"
        program.SelectApp(camera,"Camera")
        let saveAndReopen() =
            let action = GestureRun(target.Text,arguments.Text,false,caption.Text,Some program.Sources)
            match MouseGestures.readAction(MouseGestures.writeAction action) with
            | Some(GestureRun(path,args,_,name,sources)) ->
                program.Load("","","",None)
                program.Load(path,args,name,sources)
            | _ -> failwith "Could not reload the saved program"
        saveAndReopen()
        program.SelectFile @"C:\Tools\Demo.exe"
        check (caption.Text="Demo") "Browsing a file kept the installed app's generated name"
        program.SelectPreset("shutdown.exe","/r /t 60","Restart in 60 seconds")
        caption.Text <- "My restart"
        saveAndReopen()
        program.SelectApp(camera,"Camera")
        check (arguments.Text="" && caption.Text="My restart") "A renamed preset lost the origin of its fields after reopening"
        program.SelectPreset("shutdown.exe","/r /t 60","Restart in 60 seconds")
        arguments.Text <- "/r /t 90"
        arguments.Text <- "/r /t 60"
        saveAndReopen()
        program.SelectFile @"C:\Tools\Demo.exe"
        check (arguments.Text="/r /t 60" && caption.Text="Demo") "An explicitly edited value was mistaken for preset arguments after reopening"
    // GestureRun JSON round-trip.
    let runBinding = { samples=[]; gesture="DL"; action=GestureRun("Umi-OCR.exe","--screenshot",true,"OCR",None) }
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
    // Two adjacent monitors above the origin with different sizes and 150% cue scaling.
    let upper = [Rectangle(-2560,-1440,2560,1440); Rectangle(0,-1080,1920,1080)]
    let bothCorners =
        MouseTriggers.setCorner trig CornerBottomLeft (Some runBinding.action)
        |> fun t -> MouseTriggers.setCorner t CornerBottomRight (Some runBinding.action)
    for x,left,corner in [-2560,-2560,CornerBottomLeft;1919,1898,CornerBottomRight] do
        check (ScreenGestureCue.at bothCorners upper 1.5 4 8 (Point(x,-1))=Some(Rectangle(left,-22,22,22),Some corner))
              "A scaled bottom corner moved off the last physical row"
    for x in [-1;0] do
        check (MouseTriggers.cornerAt upper 8 x -1=None) "A touching bottom corner lit up as an outer corner"
    for size in [Size(48,4);Size(4,48)] do
        use bitmap = new Bitmap(size.Width,size.Height)
        use g = Graphics.FromImage bitmap
        ScreenGestureCue.draw g size None Color.White
        let alpha x y = bitmap.GetPixel(x,y).A
        let flush =
            if size.Width>size.Height then alpha (size.Width/2) 0=255uy && alpha (size.Width/2) (size.Height-1)=255uy
            else alpha 0 (size.Height/2)=255uy && alpha (size.Width-1) (size.Height/2)=255uy
        check (flush && alpha 0 0 < 255uy && alpha (size.Width-1) (size.Height-1) < 255uy)
              "The rounded edge cue was square-ended or inset from the outermost pixel"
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
    let visit ms = tracker.update dual 6 32 200 -1920 0 (t0.AddMilliseconds ms)
    tracker.pause 32 -1918 2
    check ((visit 1200.0).IsNone && (visit 1450.0).IsNone) "Releasing a button in a fired corner started a second action"
    tracker.pause 32 -1800 100
    check ((visit 1500.0).IsNone) "Returning to a corner during a pause skipped its delay"
    tracker.pause 32 -1920 0
    check ((visit 1700.0).IsNone && (visit 1850.0).IsNone && visit 1900.0=Some CornerTopLeft)
          "An interrupted dwell counted held-button time or a real exit failed to rearm the corner"
    tracker.reset()
    let staggered = [Rectangle(0,200,1000,800);Rectangle(1000,0,1000,1000)]
    let at x y ms = tracker.update staggered 6 32 200 x y (t0.AddMilliseconds ms)
    check ((at 0 200 0.0).IsNone && (at 0 200 150.0).IsNone && (at 1000 0 200.0).IsNone &&
           tracker.progress(200,t0.AddMilliseconds 200.0)=0.0 && (at 1000 0 399.0).IsNone &&
           at 1000 0 400.0=Some CornerTopLeft)
          "A second monitor inherited the first monitor's corner dwell"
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
    // A remapper can synthesize the same main key while its physical source stays down.
    check (not (keys.take(s,true,false,(fun () -> false))) &&
           keys.take(s,true,false,counting,injected=true) &&
           not (keys.take(s,false,true,counting)) && keys.HasHeldKeys &&
           keys.take(s,false,true,counting,injected=true) && not keys.HasHeldKeys)
          "Physical release stole ownership of a remapped key while recording"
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
    // A shell link may start a process, reuse one, or need a shell fallback when hidden.
    use child = Diagnostics.Process.GetCurrentProcess()
    let grants = ResizeArray<int>()
    let launch start hidden = CustomCommands.tryExecuteWith start (fun pid -> grants.Add(pid); false) "app.lnk" "" hidden
    let visible (info:Diagnostics.ProcessStartInfo) =
        check (info.UseShellExecute && info.WindowStyle=Diagnostics.ProcessWindowStyle.Normal) "A visible shortcut lost its shell launch"
        Diagnostics.Process.GetProcessById(child.Id)
    check (launch visible false=Result.Ok() && Seq.toList grants=[child.Id]) "A visible launch did not offer foreground permission to its process"
    grants.Clear()
    check (launch (fun _ -> null) false=Result.Ok() && grants.Count=0) "A reused shell handler needed a new process"
    let hidden (info:Diagnostics.ProcessStartInfo) =
        check (info.WindowStyle=Diagnostics.ProcessWindowStyle.Hidden) "A hidden launch requested a visible window"
        if not info.UseShellExecute then raise (ComponentModel.Win32Exception(193))
        Diagnostics.Process.GetProcessById(child.Id)
    check (launch hidden true=Result.Ok() && grants.Count=0) "A hidden shell fallback requested foreground permission"

let main() =
    let desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
    let userPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs)
    use newProgram = SettingsUi.programFileDialog None
    check (newProgram.InitialDirectory=desktop && not newProgram.DereferenceLinks &&
           (newProgram.CustomPlaces |> Seq.exists(fun place -> place.Path=userPrograms)))
          "Browsing for a new program lost the desktop or personal Programs shortcut, or followed the selected shortcut"
    for target,expected in [Path.Combine(__SOURCE_DIRECTORY__,"Anki.lnk"),__SOURCE_DIRECTORY__
                            "shutdown.exe",desktop
                            Path.Combine(Environment.SystemDirectory,"shutdown.exe"),Environment.SystemDirectory
                            "ms-settings:display",desktop] do
        use edited = SettingsUi.programFileDialog (Some target)
        check (String.Equals(edited.InitialDirectory,expected,StringComparison.OrdinalIgnoreCase))
              (sprintf "Browsing for %s started in %s instead of %s" target edited.InitialDirectory expected)
    smoothTrail()
    shortcutBadges()
    gestureTranslations()
    freehandRecognition()
    recognizer()
    modifierRestoration()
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
        check (minimum()=80) "The default freehand similarity changed"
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
            let ink,area = surface().Value
            let startX,startY = cornerStroke.[0]
            let ax,ay = startX-area.X,startY-area.Y
            check (ink.GetPixel(ax,ay).A=0uy) "The trail anchor obscured the desktop behind it"
            let accent = if SystemInformation.HighContrast then SystemColors.Highlight else (SettingsColors.current()).accent
            for ground in [Color.WhiteSmoke;Color.FromArgb(28,28,28)] do
                use sample = new Bitmap(48,16)
                use g = Graphics.FromImage(sample)
                g.Clear(ground)
                g.DrawImageUnscaled(ink,-ax-24,8-ay)
                let between a b value = value >= min a b-3 && value <= max a b+3
                for x in 0..sample.Width-1 do
                    let center = sample.GetPixel(x,8)
                    check (abs(int center.R-int accent.R)<=2 && abs(int center.G-int accent.G)<=2 &&
                           abs(int center.B-int accent.B)<=2) "The stroke had visible seams along a straight run"
                    for y in 0..sample.Height-1 do
                        let c = sample.GetPixel(x,y)
                        check (between (int ground.R) (int accent.R) (int c.R) &&
                               between (int ground.G) (int accent.G) (int c.G) &&
                               between (int ground.B) (int accent.B) (int c.B)) "The trail had a separate outline"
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
        check ([for edge in ["top";"bottom";"left";"right"] do for way in ["up";"down";"middle"] -> "edge-"+edge+"-"+way] @ ["corner-top-left";"corner-top-right";"corner-bottom-left";"corner-bottom-right";"global-middle-click"]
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
        let cornerTimer (input:MouseTriggerInput) =
            let field = typeof<MouseTriggerInput>.GetField("cornerTimer",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            field.GetValue(input) :?> Timer
        // Start from saved bindings, then change each kind while the input listener is running.
        do
            let action = Some(GestureCommand "next-tab")
            let edge = EdgeInput(EdgeLeft,ScrollDown)
            let corner = HotCorner CornerTopLeft
            let bind slot value = api.setValue("mouseTriggers",box (MouseTriggers.setAction (triggers()) slot value))
            bind corner action
            use input = new MouseTriggerInput()
            let timer = cornerTimer input
            // Read back the actual layered window position, including after an external move.
            let privateFields = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
            let cue = typeof<MouseTriggerInput>.GetField("cue",privateFields).GetValue(input)
            let show = cue.GetType().GetMethod("show",privateFields ||| Reflection.BindingFlags.Public)
            let window = cue.GetType().GetField("window",privateFields).GetValue(cue) :?> Lazy<IWindow>
            for monitor in Win32Helper.GetMonitorHandles() do
                let r = (Win32Helper.GetMonitorInfo monitor).rcMonitor.ToRectangle()
                for x in [r.Left;r.Right-15] do
                    let bounds = Rectangle(x,r.Bottom-15,15,15)
                    let display() = show.Invoke(cue,[|box bounds;box (Some (if x=r.Left then CornerBottomLeft else CornerBottomRight));box 175uy;box false|]) |> ignore
                    display()
                    let hwnd = window.Value.hwnd
                    check (WinUserApi.IsWindowVisible(hwnd) && Win32Helper.GetWindowRectangle(hwnd)=bounds) "The bottom corner window missed its monitor boundary"
                    WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,x,r.Top,0,0,SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOSIZE) |> ignore
                    display()
                    check (Win32Helper.GetWindowRectangle(hwnd)=bounds) "An unchanged cue stayed at a displaced native position"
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
            input.pointerChanged()
            check (not timer.Enabled) "A pointer event restarted tracking without bindings"
        // A reset keeps the gestures, as the user's own records, unless app rules are cleared.
        check (not (isNull (SettingsCatalog.resetRoot api.root false false).["mouseGestures"])) "A reset lost the mouse gestures"
        check (isNull (SettingsCatalog.resetRoot api.root true false).["mouseGestures"]) "Clearing app rules kept the mouse gestures"
        MouseGestureRules.setEnabled "firefox.exe" true
        MouseGestureRules.save (MouseGestures.addApp (MouseGestureRules.table()) @"C:\Windows\explorer.exe" MouseGesturePresets.explorer)
        api.setValue("enableMouseGestures",box true)
        try cancelling() finally api.setValue("enableMouseGestures",box false)
        do
            let screen = Screen.AllScreens |> Array.minBy(fun s -> s.Bounds.Left,s.Bounds.Top)
            let x,y = screen.Bounds.Left+100,screen.Bounds.Top+100
            let mutable allow = true
            let mutable fired = []
            let fire action _ = fired <- action::fired
            use input = new MouseTriggerInput(runScreen=fire,allowMiddle=(fun _ -> allow))
            let bind slot value = api.setValue("mouseTriggers",box (MouseTriggers.setAction (triggers()) slot value))
            check (not input.handlesMiddle && not(input.middleDown(x,y))) "Unbound middle click was swallowed"
            let action = GestureCommand "open-window-switcher"
            bind GlobalMiddleClick (Some action)
            check (MouseTriggers.read (MouseTriggers.write (triggers()))=triggers()) "Global middle binding did not persist"
            check (input.handlesMiddle && input.middleDown(x,y) && input.middlePending && fired.IsEmpty) "Global middle press failed"
            input.middleUp(x,y)
            pump 30
            check (fired=[action] && not input.middlePending && not (cornerTimer input).Enabled) "Global middle click failed"
            allow <- false
            check (not(input.middleDown(x,y))) "Excluded app lost its middle click"
            allow <- true
            check (input.middleDown(x,y)) "Middle press after exclusion failed"
            input.middleUp(x+80,y)
            let edge = EdgeInput(EdgeLeft,MiddleClick)
            let specific = GestureCommand "next-tab"
            bind edge (Some specific)
            check (input.middleDown(screen.Bounds.Left,y)) "Missed middle edge"
            input.middleUp(screen.Bounds.Left,y)
            pump 30
            check (fired=[specific;action]) "Drag fired or edge lost priority"
            bind edge None
            check (input.middleDown(x,y)) "Middle click failed before removal"
            bind GlobalMiddleClick None
            check input.middlePending "Removing a binding leaked its release"
            input.middleUp(x,y)
            pump 30
            check (not input.handlesMiddle && fired=[specific;action]) "Removed global binding stayed active"
        // Simulate one move, then leave the pointer stationary throughout the dwell and flash.
        do
            let screen = Screen.AllScreens |> Array.minBy(fun s -> s.Bounds.Left,s.Bounds.Top)
            let center = Point(screen.Bounds.Left+100,screen.Bounds.Top+100)
            let mutable pt = center
            let mutable samples,fired = 0,0
            let read() = samples <- samples+1; pt
            let fire _ _ = fired <- fired+1
            let bound = MouseTriggers.setAction MouseTriggers.empty (HotCorner CornerTopLeft) (Some(GestureCommand "next-tab"))
            api.setValue("mouseTriggers",box bound)
            use input = new MouseTriggerInput(pointerSource=read,runScreen=fire)
            let timer = cornerTimer input
            let waitForIdle() =
                check (timer.Enabled && timer.Interval=50) "Corner tracking did not wake on pointer movement"
                let watch = Diagnostics.Stopwatch.StartNew()
                while timer.Interval=50 && watch.ElapsedMilliseconds<5000L do pump 5
                check (timer.Enabled && timer.Interval=2000) "Corner tracking did not return to the slow fallback"
            waitForIdle()
            check (samples=1) "An idle pointer was still sampled at the animation rate"
            pt <- screen.Bounds.Location
            for _ in 1..100 do input.pointerChanged()
            waitForIdle()
            check (fired=1) "A stationary hot corner did not finish its dwell before the fallback"
            let afterFlash = samples
            pt <- center
            input.pointerChanged()
            waitForIdle()
            check (samples=afterFlash+1 && fired=1) "Leaving a fired corner did not wake exactly one check"
            pt <- screen.Bounds.Location
            // No pointer notification this time. Let the real fallback tick start the dwell.
            let watch = Diagnostics.Stopwatch.StartNew()
            while fired<2 && watch.ElapsedMilliseconds<5000L do pump 5
            check (fired=2) "A missed move was not recovered by the slow fallback"
            api.setValue("mouseTriggers",box MouseTriggers.empty)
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
            dialog.Kind.SelectedIndex <- GestureUi.CommandIndex
            use popup = dialog.Command.CreateDropDown().Value
            let input = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsSearchBox).Controls.[0] :?> TextBox
            let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
            let caption = (Commands.find "close-tab").Value.text.caption
            let labels() = list.Items |> Seq.cast<string> |> List.ofSeq
            let all = labels()
            check (all |> List.contains caption.zh) "The Chinese command picker did not show the translated label"
            for query in [caption.zh;"  "+caption.en.ToUpperInvariant()+"  ";caption.tr.ToUpper(Globalization.CultureInfo.GetCultureInfo("tr-TR"))] do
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
            let savedUp = GestureRun("tool.exe","--test",true,"Tool",None)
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
            let similarityRow = similarity.Parent :?> SettingsRow
            let similarityCommand = (Commands.find "setting-freehand-similarity").Value
            let checkThreshold shown enabled =
                check (similarityRow.Collapsed=not shown && similarityRow.Visible=shown && similarity.Visible=shown)
                      "The similarity row did not follow the presence of saved freehand samples"
                check (similarityRow.Enabled=enabled && similarity.Enabled=enabled && similarityCommand.enabled IntPtr.Zero=enabled)
                      "The similarity row and palette disagreed about active freehand gestures"
            checkThreshold false false
            api.setValue("enableMouseGestures",box true)
            checkThreshold false false
            MouseGestureRules.save {originalGestures with everywhereEnabled=true; everywhere=drawn::originalGestures.everywhere}
            checkThreshold true true
            check (similarityRow.Top>=editor.Bottom) "Similarity was not below the gesture list"
            match (Commands.find "setting-freehand-similarity").Value.run IntPtr.Zero with
            | Ask question -> check ((question.accept "82").IsNone && similarity.Value=82M) "Changing similarity in the palette missed the settings page"
            | _ -> failwith "Similarity could not be changed from the palette"
            similarity.Value <- 87M
            check (minimum()=87) "Editing similarity on the settings page did not change the setting"
            api.setValue("enableMouseGestures",box false)
            checkThreshold true false
            api.setValue("enableMouseGestures",box true)
            checkThreshold true true
            let appOnly = MouseGestures.addApp originalGestures "sample-only.exe" [drawn]
            MouseGestureRules.save appOnly
            checkThreshold true true
            editor.Scope <- Some "sample-only.exe"
            let enabledTop = editor.AddGestureButton.Top
            MouseGestureRules.setEnabled "sample-only.exe" false
            checkThreshold true false
            let message = tr (Strings.MouseGestures.offIn (GestureUi.scopeName editor.Scope))
            check (editor.AddGestureButton.Top-enabledTop>=GestureUi.messageHeight editor.Width message)
                  "The disabled-app explanation had no room above Add action"
            editor.Scope <- None
            MouseGestureRules.save originalGestures
            checkThreshold false false
            check (minimum()=87) "Changing sample availability lost the similarity threshold"
            api.setValue("enableMouseGestures",box false)
            for id in ["mouse-gestures";"gesture-hint";"gesture-trail"] do
                check (form.Controls.Find(id,true).Length=1) ("Missing gesture switch: "+id)
            let delay = form.Controls.Find("hotCornerDelay",true).[0] :?> SettingsNumberInput
            check (not delay.Visible) "An edge binding showed the corner delay"
            check (editor.Height>Dpi.scale 300) (sprintf "The gesture editor is too short to show its table: %d" editor.Height)
            let screenRow id = editor.Controls.Find("gesture-row-"+id,false)
            let interactWith openDialog inspect =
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
                openDialog()
                failure |> Option.iter raise
                check opened "The gesture editor did not open"
            let interact (button:Button) inspect = interactWith button.PerformClick inspect
            let field (d:MouseGestureDialog) key = d.Controls.Find(key,true).[0]
            let click (d:MouseGestureDialog) key = (field d key :?> Button).PerformClick()
            let radio (d:MouseGestureDialog) key = (field d key :?> RadioButton).PerformClick()
            let interactScreen inspect =
                interact editor.AddGestureButton (fun d ->
                    let screen = field d "gesture-mode-screen"
                    check (screen.Visible && screen.Enabled && screen.Parent=(field d "gesture-mode-key").Parent)
                          "The global screen option was missing from the trigger choices"
                    radio d "gesture-mode-screen"
                    inspect d)
            check (editor.Controls.Find("add-screen-gesture",true).Length=0 && editor.AddGestureButton.Text="+ "+tr Strings.MouseGestures.addAction)
                  "The action list did not use a single Add action entry"
            check (editor.AddGestureButton.Enabled && not editor.AddAppButton.Enabled) "Screen gestures were inaccessible with pointer gestures off"
            check ((screenRow "edge-left-up").Length=1 && (screenRow "edge-left-down").Length=0) "The global list did not show just the configured screen triggers"
            let checkDirectEntry (d:MouseGestureDialog) screen =
                check (d.Controls.Find("gesture-family",true).Length=0) "The gesture dialog still showed a family selector"
                check ((field d "gesture-mode-directions").Visible && (field d "gesture-mode-freehand").Visible &&
                       (field d "screen-edge").Visible=screen && (field d "screen-hot-corner").Visible=screen)
                      "The gesture entry point showed the wrong picker"
            interact editor.AddGestureButton (fun d ->
                checkDirectEntry d false
                let cancel = d.CancelButton :?> SettingsActionButton
                check (cancel.Visible && cancel.Text=tr Strings.Common.cancel && cancel.Kind=SettingsButtonKind.Standard &&
                       cancel.Right<d.AddButton.Left && cancel.Top=d.AddButton.Top && d.ControlBox &&
                       d.AddButton.Kind=SettingsButtonKind.Primary) "The gesture editor did not pair Cancel with a primary Add button"
                let key = typeof<GestureDialogForm>.GetMethod("ProcessDialogKey",Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
                check (d.Grid.Visible && unbox<bool>(key.Invoke(d,[|box Keys.Escape|])) && d.DialogResult=DialogResult.Cancel && d.Result.IsNone) "Escape did not discard the new gesture"
                check d.Grid.Visible "Add gesture did not open the pointer picker with pointer gestures off")
            interactScreen (fun d ->
                checkDirectEntry d true
                let target x y = field d (sprintf "screen-target-%d-%d" x y) :?> SettingsActionButton
                let monitor = (target 1 0).Parent
                let gap (upper:Control) (lower:Control) =
                    lower.PointToScreen(Point.Empty).Y - upper.RectangleToScreen(upper.ClientRectangle).Bottom
                let edgeType = field d "screen-edge"
                radio d "screen-global-middle"
                check (not monitor.Visible) "Global middle click still asked for a screen position"
                radio d "screen-edge"
                check (gap (field d "gesture-mode-screen") edgeType >= Dpi.scale 18 && gap edgeType monitor >= Dpi.scale 18)
                      "The edge and corner choices crowded the trigger types or monitor outline"
                check ((target 1 0).Top=0 && (target 0 1).Left=0 && (target 2 1).Right=monitor.ClientSize.Width &&
                       (target 1 2).Bottom=monitor.ClientSize.Height && (target 1 0).Kind=SettingsButtonKind.Standard)
                      "Unselected targets did not sit on their screen edges as filled buttons"
                check (d.Kind.SelectedIndex = -1 && not d.Keys.Visible) "A new screen action preselected a shortcut"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                let captions = (d.Keys.Parent :?> TableLayoutPanel)
                for column in [0;1] do
                    let label = captions.GetControlFromPosition(column,1)
                    check label.Visible "A shortcut field caption disappeared before selecting a screen position"
                check (d.Kind.Visible && d.Keys.Visible && d.AddButton.Visible && d.Kind.Enabled && d.Keys.Enabled && d.AddButton.Enabled && not (field d "screen-middle-click").Visible)
                      "The screen editor must allow editing the action before choosing a position"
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
                check ((d.CancelButton :?> Button).Visible) "The screen editor must offer Cancel before an edge or corner is selected"
                let monitorTop = monitor.PointToScreen(Point.Empty).Y-d.Top
                let footerPosition() = d.Bounds,d.Kind.PointToScreen(Point.Empty),d.AddButton.PointToScreen(Point.Empty)
                let startPosition = footerPosition()
                let stable() = check (monitor.PointToScreen(Point.Empty).Y-d.Top=monitorTop && footerPosition()=startPosition) "Changing the screen trigger moved the picker, dialog or footer"
                d.Keys.Sequence <- [0x251]
                d.NameBox.Text <- "Draft shortcut"
                d.AddButton.PerformClick()
                check (d.DialogResult=DialogResult.None && d.ScreenResult.IsNone && (field d "gesture-problem").Text=tr Strings.MouseGestures.pickScreenPosition)
                      "Submitting without a screen position did not prompt for the missing trigger"
                radio d "screen-hot-corner"
                click d "screen-target-2-2"
                check (d.Keys.Sequence=[0x251] && d.NameBox.Text="Draft shortcut")
                      "Choosing the first empty position discarded the action entered beforehand"
                check (not prompt.Visible && d.Kind.Enabled && d.AddButton.Enabled) "Choosing a corner did not enable its action"
                stable()
                d.Keys.Sequence <- []
                d.NameBox.Text <- ""
                d.Kind.SelectedIndex <- -1
                radio d "screen-edge"
                stable()
                click d "screen-target-0-1"
                check ((target 0 1).Kind=SettingsButtonKind.Primary && d.Kind.Enabled && d.AddButton.Enabled && (field d "screen-middle-click").Visible) "Choosing an edge did not highlight its button and enable its editors"
                check (gap monitor (field d "screen-scroll-up") >= Dpi.scale 18)
                      "The edge input choices crowded the monitor outline"
                let actionTitle = d.Kind.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label && c.Text=tr Strings.MouseGestures.action)
                check (gap (field d "screen-middle-click") actionTitle >= Dpi.scale 50)
                      "The screen input choices crowded the Action heading"
                check (d.Kind.SelectedIndex=GestureUi.ProgramIndex && d.Controls.Find("remove-screen-action",true).Length=0) "Picking a configured edge did not load its program"
                stable()
                radio d "screen-scroll-down"
                stable()
                check (d.Kind.SelectedIndex = -1 && d.Kind.Text=tr Strings.MouseGestures.chooseAction) "An unbound direction did not return to the action prompt"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                d.Keys.Sequence <- [0x250]
                click d "screen-target-0-1"
                check (d.Keys.Sequence=[0x250]) "Clicking the selected edge discarded the edited action"
                render d ("mouse-gestures-screen-edge-"+name)
                d.AddButton.PerformClick())
            check (MouseTriggers.action (triggers()) leftUp=Some savedUp && MouseTriggers.action (triggers()) leftDown=Some(GestureKeys([0x250],"")))
                  "Saving one wheel direction changed the other"
            let upRow,downRow = (screenRow "edge-left-up").[0],(screenRow "edge-left-down").[0]
            check (upRow.AccessibleName.Contains(tr Strings.MouseGestures.runKind) && downRow.AccessibleName.Contains(tr Strings.MouseGestures.keysKind))
                  "Icon-only action types were not named for assistive technology"
            check (upRow.AccessibleName.EndsWith("Tool --test")) "The screen action description omitted the program arguments"
            check (upRow.AccessibleDescription=tr Strings.MouseGestures.runHidden && downRow.AccessibleDescription<>upRow.AccessibleDescription)
                  "The hidden program indicator was missing or also applied to a shortcut"
            check (upRow.Height=Dpi.scale 52 && downRow.Top=upRow.Bottom && upRow.Right=editor.ClientSize.Width)
                  "Screen bindings did not fill adjacent gesture-table rows"
            check (downRow.AccessibleName.Contains(SettingsShortcut.sequenceText [0x250])) "The screen row lost its shortcut description"
            use rowImage = new Bitmap(upRow.Width,upRow.Height)
            upRow.DrawToBitmap(rowImage,upRow.ClientRectangle)
            let iconLeft = snd editor.Columns
            let iconSide = Dpi.scale 16
            let iconTop = (upRow.Height-iconSide)/2
            let iconGround = rowImage.GetPixel(iconLeft-1,iconTop).ToArgb()
            let iconInk x y = rowImage.GetPixel(iconLeft+x,iconTop+y).ToArgb()<>iconGround
            check (seq { for x in 0..iconSide-1 do for y in 0..iconSide-1 -> iconInk x y } |> Seq.exists id)
                  "The saved program row did not draw its target icon before the name"
            let inkRows = [for y in 0..iconSide-1 do if [0..iconSide-1] |> List.exists(fun x -> iconInk x y) then yield y]
            check (abs(List.head inkRows - (iconSide-1-List.last inkRows)) <= 1)
                  "The generic program icon was not vertically centered beside the action name"
            check ([0..iconSide-1] |> List.forall(fun y -> not (iconInk (iconSide+Dpi.scale 2) y)))
                  "The program name was painted over its target icon"
            let cellTop = (upRow.Height-Dpi.scale 40)/2
            let inkAt x y = rowImage.GetPixel(Dpi.scale 8+Dpi.scale x,cellTop+y).ToArgb()
            let ground = inkAt 10 (Dpi.scale 13)
            let scanSide x = [for y in Dpi.scale 13..Dpi.scale 26 -> inkAt x y<>ground]
            check (scanSide 7 |> List.forall id) "The active left edge was interrupted"
            let guide = scanSide 32
            check (List.contains true guide && List.contains false guide) "The opposite edge lacked visible gaps in its guide"
            render editor ("mouse-gestures-screen-rows-"+name)
            interactScreen (fun d ->
                click d "screen-target-0-1"
                radio d "screen-scroll-down"
                radio d "screen-middle-click"
                check (d.Keys.Sequence.IsEmpty) "Middle click inherited the scroll-down shortcut"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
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
            interactScreen (fun d ->
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                d.Keys.Sequence <- [0x252]
                d.NameBox.Text <- "New shortcut"
                click d "screen-target-0-1"
                radio d "screen-scroll-down"
                check (d.Keys.Sequence=[0x252] && d.NameBox.Text="New shortcut" && d.AddButton.Text=tr Strings.Common.save)
                      "Selecting an occupied input replaced the draft"
                let original = MouseTriggers.action (triggers()) leftDown
                let save replace =
                    let mutable message = None
                    d.BeginInvoke(MethodInvoker(fun () ->
                        let alert = Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? SettingsAlertDialog as a -> Some a | _ -> None)
                        alert |> Option.iter(fun a ->
                            message <- a.Controls.[0].Controls |> Seq.cast<Control> |> Seq.tryPick(function :? Label as l -> Some l.Text | _ -> None)
                            (if replace then a.AcceptButton else a.CancelButton).PerformClick()))) |> ignore
                    d.AddButton.PerformClick()
                    check (message=Some(tr (Strings.MouseGestures.confirmReplacement (Commands.gestureActionText original.Value) "New shortcut")))
                          "Save did not identify the existing and proposed actions"
                save false
                check (d.DialogResult=DialogResult.None && d.ScreenResult.IsNone && d.NameBox.Text="New shortcut" && MouseTriggers.action (triggers()) leftDown=original)
                      "Cancelling replacement changed the binding or discarded the draft"
                save true)
            check (MouseTriggers.action (triggers()) leftDown=Some(GestureKeys([0x252],"New shortcut")) && MouseTriggers.action (triggers()) leftUp=Some savedUp)
                  "Confirming replacement did not update just the selected input"
            deleteScreenRow "edge-left-down"
            check ((screenRow "edge-left-down").Length=0 && MouseTriggers.action (triggers()) leftUp=Some savedUp)
                  "Removing a wheel direction did not update the list independently"
            render form ("mouse-gestures-off-"+name)
            api.setValue("enableMouseGestures",box true)
            pump 100
            check (editor.AddGestureButton.Enabled && editor.AddAppButton.Enabled) "Turning gestures on left the page greyed"
            let beforePreset = MouseGestureRules.table()
            let opera = @"C:\Apps\opera.exe"
            editor.Menu.UpdateApplications [opera]
            editor.Menu.Open(editor.AddAppButton.RectangleToScreen(editor.AddAppButton.ClientRectangle),[])
            editor.Menu.Choice.Value.Choose(0)
            editor.Menu.DropDown.Value.Close()
            let dismiss = editor.Controls.Find("dismiss-gesture-preset",true).[0] :?> Button
            let filled = MouseGestureRules.table()
            check (dismiss.Visible && (MouseGestures.appFor filled opera).Value.bindings=MouseGesturePresets.browser) "Adding a preset app did not offer dismissal"
            dismiss.PerformClick()
            editor.Scope <- None
            editor.Scope <- Some opera
            check (not dismiss.Visible && MouseGestureRules.table()=filled) "Dismissing the preset message lost bindings or it came back"
            editor.Scope <- None
            MouseGestureRules.save beforePreset
            interactScreen (fun d ->
                checkDirectEntry d true
                check (d.Text=tr Strings.MouseGestures.addAction && (field d "screen-edge").Visible)
                      "The dedicated global shortcut opened the pointer picker"
                radio d "screen-hot-corner"
                click d "screen-target-2-2"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                d.Keys.Sequence <- [0x251]
                let actionBounds() =
                    [d.Kind :> Control;d.Keys;d.NameBox] |> List.map(fun c -> c.RectangleToScreen(c.ClientRectangle))
                let screenBounds = actionBounds()
                radio d "gesture-mode-key"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                check (actionBounds()=screenBounds) "Switching from a screen trigger to a key moved the action fields"
                check (d.Kind.Visible && d.AddButton.Visible && d.Keys.Sequence.IsEmpty) "Screen settings leaked into the key action"
                d.Keys.Sequence <- [0x252]
                radio d "gesture-mode-screen"
                check (actionBounds()=screenBounds && d.Keys.Sequence=[0x251]) "Returning to the corner moved or reset the action fields"
                radio d "gesture-mode-key"
                check (d.Keys.Sequence=[0x252]) "Returning to the key lost its unfinished action"
                check (d.Kind.Enabled) "The dedicated shortcut did not offer corners")
            check (not delay.Visible && (triggers()).corners.IsEmpty) "Cancelling a new corner activated it"
            let previousBindings = MouseGestureRules.table()
            editor.Scope <- Some previousBindings.apps.Head.path
            check (not (screenRow "edge-left-up").[0].Visible) "A global screen binding appeared as an app binding"
            interact editor.AddGestureButton (fun d ->
                checkDirectEntry d false
                let screen = field d "gesture-mode-screen" :?> RadioButton
                check (screen.Visible && not screen.Enabled && not screen.Checked) "App-specific actions offered an enabled screen trigger"
                radio d "gesture-mode-freehand"
                check ((field d "freehand-editor").Visible && not d.Grid.Visible) "Add gesture did not offer freehand drawing")
            editor.Scope <- None
            interactScreen (fun d ->
                radio d "screen-hot-corner"
                click d "screen-target-0-0"
                check (not (field d "screen-scroll-down").Visible) "The wheel direction appeared for a corner"
                d.Kind.SelectedIndex <- GestureUi.CommandIndex
                d.Command.SelectedIndex <- 1
                render d ("mouse-gestures-screen-corner-"+name)
                d.AddButton.PerformClick())
            check (editor.Scope.IsNone && MouseGestureRules.table()=previousBindings && (screenRow "corner-top-left").[0].Visible)
                  "Saving a screen gesture did not keep it in the global list"
            check delay.Visible "Saving the first corner did not show the delay"
            delay.Value <- 350M
            let order() = api.getValue("globalGestureOrder") :?> string list
            let beforeConversion = order()
            let cornerBefore = MouseTriggers.action (triggers()) upperLeft
            interact ((screenRow "corner-top-left").[0] :?> Button) (fun d ->
                check ((field d "gesture-mode-screen" :?> RadioButton).Checked && (field d "gesture-mode-key").Visible &&
                       d.Kind.SelectedIndex=GestureUi.CommandIndex && d.Command.SelectedIndex=1) "The corner did not reopen with its trigger and command"
                radio d "gesture-mode-key"
                d.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                (d.CancelButton :?> Button).PerformClick()
                check (d.DialogResult=DialogResult.Cancel && d.ScreenResult.IsNone) "Cancel committed the edited corner")
            check (cornerBefore.IsSome && MouseTriggers.action (triggers()) upperLeft=cornerBefore) "Cancel changed a global screen binding"
            let code = SettingsShortcut.encode (Keys.Control ||| Keys.F10)
            let keyId = MouseGestures.keyId code
            interact ((screenRow "corner-top-left").[0] :?> Button) (fun d ->
                radio d "gesture-mode-key"
                (field d "gesture-trigger-key" :?> SettingsShortcutInput).Shortcut <- code
                check (d.Kind.SelectedIndex=GestureUi.CommandIndex && d.Command.SelectedIndex=1 && d.AddButton.Text=tr Strings.Common.save)
                      "Changing a corner to a key lost its action or changed Save to Add"
                d.AddButton.PerformClick())
            check (order()=(beforeConversion |> List.map(fun id -> if id=MouseTriggers.slotId upperLeft then keyId else id)))
                  "Converting a hot corner to a key moved its row"
            let globals = (MouseGestureRules.table()).everywhere
            let index = globals |> List.findIndex(fun binding -> binding.gesture=keyId)
            check (Some globals.[index].action=cornerBefore && MouseTriggers.action (triggers()) upperLeft=None)
                  "Saving a corner as a key kept the old corner or lost its action"
            interactWith (fun () -> editor.Edit index) (fun d ->
                let actionPosition() = d.Kind.PointToScreen(Point.Empty)
                let keyPosition = actionPosition()
                for mode in ["gesture-mode-directions";"gesture-mode-freehand"] do
                    radio d mode
                    check (actionPosition()=keyPosition) "Changing the edited trigger type moved the Action selector"
                radio d "gesture-mode-screen"
                click d "screen-target-0-1"
                check (actionPosition()=keyPosition) "Selecting an edge moved the edited Action selector"
                check (d.Kind.SelectedIndex=GestureUi.CommandIndex && d.Command.SelectedIndex=1) "An occupied edge replaced the edited command"
                radio d "screen-middle-click"
                d.AddButton.PerformClick())
            check (MouseTriggers.action (triggers()) middleSlot=cornerBefore && MouseGestureRules.table()=previousBindings)
                  "Saving the key as an edge duplicated the original binding"
            interact ((screenRow "edge-left-middle").[0] :?> Button) (fun d ->
                radio d "screen-hot-corner"
                click d "screen-target-0-0"
                d.AddButton.PerformClick())
            check (MouseTriggers.action (triggers()) middleSlot=None && MouseTriggers.action (triggers()) upperLeft=cornerBefore)
                  "Moving a screen binding to another slot left the old binding active"
            deleteScreenRow "corner-top-left"
            check (not delay.Visible && (triggers()).corners.IsEmpty && MouseTriggers.action (triggers()) leftUp=Some savedUp)
                  "Removing the last corner did not hide its delay independently of the edge binding"
            check ((api.getValue("hotCornerDelay") :?> int)=350) "Removing the last corner lost the chosen delay"
            api.setValue("hotCornerDelay",box 200)
            api.setValue("mouseTriggers",box MouseTriggers.empty)
            // Mix input types and reverse the old screen-slot ordering. Exercise the same
            // settings write used by the palette, then reload from disk as on startup.
            do
                let original = MouseGestureRules.table()
                let initial = order()
                let key = { gesture=MouseGestures.keyId (SettingsShortcut.encode Keys.F11); samples=[]; action=savedUp }
                let upId,cornerId = MouseTriggers.slotId leftUp,MouseTriggers.slotId upperLeft
                let setScreen slot action = api.setValue("mouseTriggers",box (MouseTriggers.setAction (triggers()) slot action))
                setScreen upperLeft (Some savedUp)
                MouseGestureRules.save { original with everywhere=MouseGestures.bind original.everywhere key }
                setScreen leftUp (Some savedUp)
                let expected = initial @ [cornerId;key.gesture;upId]
                check (order()=expected) "A new binding was grouped by trigger type instead of appended"
                let corner,edge = (screenRow cornerId).[0],(screenRow upId).[0]
                check (edge.Top=corner.Top+2*corner.Height) "The key was not displayed between the two screen triggers"
                let list = editor.Controls.Find("gesture-bindings",false).[0]
                check (corner.Focus() && pressKey corner Keys.Down && list.Focused && list.AccessibleDescription.Contains("F11") &&
                       pressKey list Keys.Down && edge.Focused) "The keyboard skipped an interleaved binding"
                setScreen upperLeft (Some(GestureCommand "next-tab"))
                settings.clearCaches()
                check (order()=expected) "Editing an action or reloading settings moved a binding"
                setScreen upperLeft None
                setScreen upperLeft (Some savedUp)
                check (order()=initial@[key.gesture;upId;cornerId]) "Re-adding a deleted corner reused its former position"
                let legacy = api.root
                legacy.Remove("globalGestureOrder") |> ignore
                api.root <- legacy
                check (order()=(MouseGestureRules.table().everywhere |> List.map(fun b -> b.gesture))@[upId;cornerId])
                      "Settings without a saved order lost their displayed ordering"
                setScreen upperLeft None
                setScreen leftUp None
                MouseGestureRules.save original
                api.setValue("globalGestureOrder",box initial)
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
            let list = editor.Controls.Find("gesture-bindings",false).[0]
            let beforeKeys = MouseGestureRules.table()
            let rows = order() |> List.choose(fun id -> beforeKeys.everywhere |> List.tryFind(fun b -> b.gesture=id))
            check (rows.Length>=2 && editor.Focus() && form.SelectNextControl(editor,true,true,true,true) && list.Focused)
                  "Tab from the scope selector did not reach the binding list"
            check (pressKey list Keys.Home && pressKey list Keys.Down) "Arrow keys did not navigate the bindings"
            interactWith (fun () -> pressKey list Keys.Enter |> ignore) (fun d ->
                check (d.Result.IsNone && d.Grid.Selected=Some rows.[1].gesture) "Enter opened the wrong binding")
            list.Focus() |> ignore
            check (pressKey list Keys.Delete && (MouseGestureRules.table()).everywhere=MouseGestures.unbind beforeKeys.everywhere rows.[1].gesture)
                  "Delete did not remove just the selected binding"
            MouseGestureRules.save beforeKeys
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
            check (editor.AccessibleDescription.Contains(tr Strings.MouseGestures.targetWindow)) "The drawing instructions omitted the target window rule"
            check (addBottom+3*Dpi.scale 22<hintToggle.Top && hintToggle.Top=trailToggle.Top && hintToggle.Right<trailToggle.Left)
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
            let moveEditor (x:int) (y:int) =
                WinUserApi.SendMessage(editor.Handle,0x200,IntPtr.Zero,IntPtr((y <<< 16) ||| x)) |> ignore
            moveEditor (Dpi.scale 20) (Dpi.scale 45)
            check (editor.Cursor=Cursors.Hand) "A clickable scope did not show the hand cursor"
            WinUserApi.SendMessage(editor.Handle,0x2A3,IntPtr.Zero,IntPtr.Zero) |> ignore
            check (editor.Cursor=Cursors.Default) "Leaving a clickable item kept the hand cursor"
            moveEditor 1 1
            check (editor.Cursor=Cursors.Default) "Re-entering the empty header restored a stale cursor"
            // A gesture of the list opens in the same dialog, filled in: its gesture picked, what it
            // does set, saved rather than added, and not said to replace itself.
            do
                let table = MouseGestureRules.table()
                let command = Commands.forGestures() |> List.head
                let byCommand = { samples=[]; gesture="DR"; action=GestureCommand command.id }
                use changing = new MouseGestureDialog(None,{ table with everywhere=[byCommand] },byCommand)
                check (changing.Text=tr Strings.MouseGestures.editAction && changing.AddButton.Text=tr Strings.Common.save) "Changing a gesture did not say so"
                check (changing.Grid.Selected=Some "DR" && changing.Kind.SelectedIndex=GestureUi.CommandIndex && changing.Command.Text=tr command.text.caption)
                      (sprintf "The gesture opened to change was not filled in: %A, %d, %s" changing.Grid.Selected changing.Kind.SelectedIndex changing.Command.Text)
                let triggerCode = SettingsShortcut.encode Keys.F8
                let mapped = { byCommand with gesture=MouseGestures.keyId triggerCode }
                use mapping = new MouseGestureDialog(None,table)
                mapping.Show()
                let keyRadio = mapping.Controls.Find("gesture-mode-key",true).[0] :?> RadioButton
                keyRadio.Checked <- true
                let trigger = mapping.Controls.Find("gesture-trigger-key",true).[0] :?> SettingsShortcutInput
                let triggerTitle = (trigger.Parent :?> TableLayoutPanel).GetControlFromPosition(0,0)
                let screenBounds (c:Control) = c.RectangleToScreen(c.ClientRectangle)
                let inputBounds,titleBounds = screenBounds trigger,screenBounds triggerTitle
                mapping.Kind.SelectedIndex <- GestureUi.ShortcutIndex
                let destination = screenBounds mapping.Keys
                check (titleBounds.Top >= (screenBounds keyRadio).Bottom+Dpi.scale 6 &&
                       titleBounds.Bottom <= inputBounds.Top-Dpi.scale 3 && titleBounds.Left=inputBounds.Left)
                      "The source key label must sit between the mode selector and recorder"
                check (inputBounds.Left=destination.Left && abs(inputBounds.Width-destination.Width)<=1 &&
                       abs(2*(inputBounds.Width+trigger.Margin.Right)-mapping.Kind.Width)<=2)
                      "The trigger key must align with the half-width destination shortcut"
                check ((mapping.Keys.Parent :?> TableLayoutPanel).GetControlFromPosition(0,1).Text=tr Strings.MouseGestures.shortcutSequence)
                      "The send-shortcut field did not explain the sequence limit"
                mapping.Kind.SelectedIndex <- GestureUi.CommandIndex
                mapping.Command.SelectedIndex <- changing.Command.SelectedIndex
                mapping.AddButton.PerformClick()
                check (mapping.Result.IsNone && trigger.Visible && not mapping.Grid.Visible) "A key gesture without a source was saved"
                trigger.StartRecording()
                check (not (ShortcutRecording.tryCaptureRaw(int Keys.CapsLock,false,false,false,false)) &&
                       not (ShortcutRecording.tryCaptureRaw(int Keys.A,false,false,false,false)) && trigger.IsRecording)
                      "The gesture recorder swallowed a remapper's source before it could send Ctrl+A"
                pressKey trigger (Keys.Control ||| Keys.A) |> ignore
                check (trigger.Shortcut=SettingsShortcut.encode (Keys.Control ||| Keys.A) && not trigger.IsRecording)
                      "The gesture trigger did not record the same logical Ctrl+A as Shortcuts"
                trigger.StartRecording()
                pressKey trigger Keys.Tab |> ignore
                check (trigger.Shortcut=int Keys.Tab) "The key mapping recorder lost Tab to focus navigation"
                trigger.StartRecording()
                pressKey trigger Keys.F8 |> ignore
                mapping.AddButton.PerformClick()
                check (mapping.Result=Some mapped) "The recorded source and selected action were not saved together"
                mapping.Close()
                use editKey = new MouseGestureDialog(Some "app.exe",table,mapped)
                let source = editKey.Controls.Find("gesture-trigger-key",true).[0] :?> SettingsShortcutInput
                check (source.Shortcut=triggerCode && editKey.Kind.SelectedIndex=GestureUi.CommandIndex &&
                       (editKey.Controls.Find("gesture-mode-key",true).[0] :?> RadioButton).Checked)
                      "Editing a key binding did not restore its source and action"
                // The keys box is as wide from the start as three combinations need, so it and the
                // name beside it stay put as keys are added.
                use blank = new MouseGestureDialog(None,table)
                let empty = blank.Keys.Width
                blank.Keys.Sequence <- [0x241]
                let one = blank.Keys.Width
                blank.Keys.Sequence <- [0x241;0x242;0x243]
                check (empty=one && one=blank.Keys.Width) (sprintf "The keys box changed width as keys were added: %d, %d, %d" empty one blank.Keys.Width)
                // The fill marks an app binding and the dashed edge independently marks a global one.
                do
                    let app = @"C:\Apps\both.exe"
                    let bound gesture = { samples=[]; gesture=gesture; action=GestureCommand "next-tab" }
                    let both = { table with everywhere=[bound "U";bound "L"]
                                            apps=[{ path=app; enabled=true; bindings=[bound "U";bound "D"] }] }
                    let mutable frameTime = 0.0
                    use grid = new GestureGrid(Some app,both,elapsedMilliseconds=(fun () -> frameTime))
                    use image = new Bitmap(grid.Width,grid.Height)
                    grid.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                    let pixel gesture x y =
                        let i = List.findIndex ((=) gesture) MouseGestures.all
                        image.GetPixel(Dpi.scale(54*(i%8))+x,Dpi.scale(26+54*(i/8))+y).ToArgb()
                    let fill gesture = pixel gesture (Dpi.scale 8) (Dpi.scale 8)
                    let borderColors gesture = [for x in Dpi.scale 8..Dpi.scale 39 -> pixel gesture x 0] |> List.distinct
                    check (fill "U"=fill "D" && fill "L"=fill "R" && fill "U"<>fill "R")
                          "The fill did not distinguish app bindings from inherited or unused gestures"
                    check ((borderColors "U").Length>1 && (borderColors "L").Length>1 && (borderColors "D").Length=1)
                          "The dashed outline did not identify global bindings, including an app override"
                    if not SystemInformation.HighContrast then
                        let resting = fill "U"
                        let accent = (GestureUi.accent (SettingsColors.current())).ToArgb()
                        let fullInk() =
                            seq { for x in Dpi.scale 12..Dpi.scale 36 do
                                      for y in Dpi.scale 6..Dpi.scale 24 -> pixel "U" x y }
                            |> Seq.contains accent
                        check (not (fullInk())) "A used gesture was already at full strength before hover"
                        let outline() = [for y in 1..Dpi.scale 4 -> pixel "U" (Dpi.scale 24) y]
                        let idleOutline = outline()
                        let repaint() = grid.DrawToBitmap(image,grid.ClientRectangle)
                        let invoke event args =
                            typeof<Control>.GetMethod(event,Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance).Invoke(grid,[|args|]) |> ignore
                        invoke "OnMouseMove" (new MouseEventArgs(MouseButtons.None,0,Dpi.scale 24,Dpi.scale 50,0))
                        repaint()
                        check (fill "U"=resting) "Hover changed the used tile fill"
                        check (outline()<>idleOutline) "Hover did not highlight the tile outline"
                        // The initial press shows only the start circle. Inspect the arrow once the stroke is complete.
                        if GestureUi.animate() then
                            check (not (fullInk())) "The hover replay drew the stroke before the press ended"
                        frameTime <- GestureGlyph.press+GestureGlyph.stroke+GestureGlyph.hold/2.0
                        repaint()
                        check (fullInk()) "The completed hover stroke did not use the full accent colour"
                        invoke "OnMouseLeave" EventArgs.Empty
                        repaint()
                        check (fill "U"=resting && not (fullInk()) && outline()=idleOutline)
                              "A used gesture stayed highlighted after the pointer left"
                        grid.Select(Some "U")
                        repaint()
                        check (fill "U"=resting && fullInk() && pixel "U" (Dpi.scale 40) (Dpi.scale 40)=resting)
                              "Selecting a gesture changed its fill, dimmed its stroke or drew a corner badge"
                let byKeys = { samples=[]; gesture="UL"; action=GestureKeys([0x254],"Find") }
                use keyed = new MouseGestureDialog(None,{ table with everywhere=[byKeys] },byKeys)
                check (keyed.Kind.SelectedIndex=GestureUi.ShortcutIndex && keyed.Keys.Sequence=[0x254] && keyed.NameBox.Text="Find")
                      (sprintf "The keys of the gesture opened to change were not filled in: %A %s" keyed.Keys.Sequence keyed.NameBox.Text)
            do
                let table = { MouseGestures.empty with everywhere=[] }
                use record = new MouseGestureDialog(None,table)
                record.Show()
                let addBounds = record.Bounds
                let get name = record.Controls.Find(name,true).[0]
                let directions = get "gesture-mode-directions" :?> RadioButton
                let freehand = get "gesture-mode-freehand" :?> RadioButton
                let hasAccent (radio:RadioButton) =
                    use image = new Bitmap(radio.Width,radio.Height)
                    radio.DrawToBitmap(image,radio.ClientRectangle)
                    let accent = (SettingsColors.current()).accent.ToArgb()
                    let center = 1+(Dpi.scale 15)/2
                    let pixel x = image.GetPixel(x,image.Height/2).ToArgb()
                    let background = pixel (Dpi.scale 19)
                    if radio.Checked then
                        check (pixel (center+Dpi.scale 5)=background && pixel (1+Dpi.scale 15)<>background)
                              "The selected radio needs a visible gap between its center dot and outer ring"
                    pixel center=accent
                let pad = get "freehand-pad" :?> GesturePad
                check (hasAccent directions && not (hasAccent freehand)) "The selected direction mode did not use the gesture accent"
                check (directions.Checked && not freehand.Checked && record.Grid.Visible && not pad.Visible) "The dialog did not start in direction mode"
                check (record.Controls.Find("gesture-draw-toggle",true).Length=0) "A second gesture drawing entry point is still shown"
                record.Choose "UR"
                let description = record.Grid.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label && c.Visible)
                check (description.Top-record.Grid.Bottom=Dpi.scale 4) "The direction description was separated from the gesture tiles"
                let directionActionTop = record.Kind.Top
                let grid = record.Grid
                let available = grid.Parent.MinimumSize - Size(0,description.Height+description.Margin.Vertical+Dpi.scale 4)
                // Four rows need the legend, four 48px tiles, three gaps and the outer inset.
                let fitsFourRows = float available.Height / Dpi.currentFactor() >= 240.0
                let checkGrid (picker:GestureGrid) (area:Size) fourRows =
                    check (picker.Width<=area.Width && picker.Height<=area.Height)
                          (sprintf "Direction grid %A overflowed its available area %A" picker.Size area)
                    check ((picker.Height>picker.Width)=fourRows)
                          (sprintf "Unexpected direction grid layout: grid=%A available=%A dialog=%A dpi=%d expectedFourRows=%b"
                                   picker.Size area record.Size (Dpi.value()) fourRows)
                checkGrid grid available fitsFourRows
                printfn "Direction grid: dialog=%A available=%A grid=%A dpi=%d" record.Size available grid.Size (Dpi.value())
                use picker = new GestureGrid(None,table)
                for height,fourRows in [160,false;320,true;160,false] do
                    let area = Size(Dpi.scale 640,Dpi.scale height)
                    picker.Fit(area.Width,area.Height)
                    checkGrid picker area fourRows
                freehand.PerformClick()
                check (record.Bounds=addBounds) "Switching to freehand moved or resized Add gesture"
                check (hasAccent freehand && not (hasAccent directions)) "The gesture accent did not move to freehand mode"
                check (freehand.Checked && not directions.Checked && pad.Visible && not record.Grid.Visible) "A new freehand gesture did not start ready to draw"
                let checkSampleSpacing (dialog:MouseGestureDialog) =
                    let bounds name =
                        let control = dialog.Controls.Find(name,true).[0]
                        control.RectangleToScreen(control.ClientRectangle)
                    let gap = (bounds "freehand-pad").Top-(bounds "gesture-mode-freehand").Bottom
                    check (gap>=Dpi.scale 10) (sprintf "The sample canvas was only %d pixels below the mode selector" gap)
                checkSampleSpacing record
                let editor = get "freehand-editor" :?> FreehandEditor
                check (abs(record.Kind.Top-directionActionTop)<=1) "Switching gesture mode moved the Action field"
                let gallery = get "freehand-samples"
                let boardSize = pad.Size
                let work = Screen.FromControl(record).WorkingArea
                let viewport = record.Kind.Parent.Parent :?> Panel
                // A scrollbar can be created and removed before PerformClick returns.
                let mutable flashed = false
                let watchLayout = EventHandler(fun _ _ ->
                    if viewport.AutoScroll then flashed <- true)
                if not viewport.AutoScroll then
                    viewport.ClientSizeChanged.AddHandler(watchLayout)
                    record.Kind.Parent.SizeChanged.AddHandler(watchLayout)
                    let testButton = get "freehand-open-practice"
                    testButton.Hide()
                    testButton.Show()
                    check (not flashed) "The practice button alone made the editor scroll"
                    directions.PerformClick()
                    freehand.PerformClick()
                    record.Kind.Parent.SizeChanged.RemoveHandler(watchLayout)
                    viewport.ClientSizeChanged.RemoveHandler(watchLayout)
                    check (not flashed) "A mode switch temporarily enabled scrolling in a viewport that fits both modes"
                let checkScrollbars() =
                    let bars = WinUserApi.GetWindowLong(viewport.Handle,WindowLongFieldOffset.GWL_STYLE).ToInt32()
                    check (bars &&& WindowsStyles.WS_HSCROLL=0 &&
                           ((bars &&& WindowsStyles.WS_VSCROLL<>0)=(record.Kind.Parent.Height>viewport.Height)))
                          "The gesture editor showed native scrollbars that did not match its content"
                checkScrollbars()
                let originalHeight = record.Height
                record.Height <- originalHeight-Dpi.scale 140
                check (record.Kind.Parent.Height>viewport.Height) "The short viewport did not exercise vertical overflow"
                checkScrollbars()
                record.Height <- originalHeight
                checkScrollbars()
                check (boardSize.Width<=Dpi.scale 640 && boardSize.Height<=Dpi.scale 320 &&
                       (work.Width<Dpi.scale 740 || boardSize.Width=Dpi.scale 640) &&
                       (work.Height<Dpi.scale 900 || boardSize.Height=Dpi.scale 320) && work.Contains(record.Bounds))
                      "The freehand editor did not fit its large recording canvas to the monitor"
                for action in [GestureUi.CommandIndex;GestureUi.ProgramIndex;GestureUi.ShortcutIndex] do
                    record.Kind.SelectedIndex <- action
                    checkScrollbars()
                    check (pad.Size=boardSize && record.Kind.Width=pad.Width) "Selecting an action changed the recording canvas or misaligned its fields"
                let status = get "freehand-record-status"
                let count = get "freehand-count"
                check (record.Controls.Find("freehand-new-sample",true).Length=0) "The editor still requires an add-sample button"
                let practice = get "freehand-open-practice" :?> Button
                let emptyStrip() = not gallery.Visible && not count.Visible && gallery.Controls.Count=0 && practice.Visible && not practice.Enabled && pad.Visible
                check (emptyStrip()) "First-sample recording was not active"
                let checkCanvasPrompt (canvas:GesturePad) title hint =
                    check (canvas.AccessibleName=tr title && canvas.AccessibleDescription=tr hint) "Incorrect canvas prompt"
                    use image = new Bitmap(canvas.Width,canvas.Height)
                    canvas.DrawToBitmap(image,canvas.ClientRectangle)
                    let inset = Dpi.scale 12
                    let background = image.GetPixel(inset,inset)
                    let ink = [|for y in inset..canvas.Height-inset-1 do
                                    for x in inset..canvas.Width-inset-1 do
                                        if image.GetPixel(x,y)<>background then yield x,y|]
                    let upper,lower = ink |> Array.partition(fun (_,y) -> y<canvas.Height/2)
                    for line in [upper;lower] do
                        check (line.Length>0) "The empty canvas did not display both prompt lines"
                        let xs = Array.map fst line
                        check (abs(Array.min xs+Array.max xs-canvas.Width)<=Dpi.scale 6) "A prompt line was not centered horizontally"
                    let ys = Array.map snd ink
                    check (abs(Array.min ys+Array.max ys-canvas.Height)<=Dpi.scale 8 &&
                           (upper |> Array.map snd |> Array.max)+2<(lower |> Array.map snd |> Array.min))
                          "The two prompt lines were not spaced and centered vertically"
                checkCanvasPrompt pad Strings.MouseGestures.addSample Strings.MouseGestures.drawSample
                let withPractice (button:Button) inspect =
                    let mutable completed = false
                    let mutable failure = None
                    button.BeginInvoke(MethodInvoker(fun () ->
                        let popup = Application.OpenForms.["freehand-practice"]
                        try
                            try
                                check (not (isNull popup) && popup.Visible && popup.Owner=button.FindForm()) "Practice did not open an owned dialog"
                                let owner = popup.Owner.Bounds
                                let area = Screen.FromControl(popup.Owner).WorkingArea
                                let centeredX = owner.Left+(owner.Width-popup.Width)/2
                                let centeredY = owner.Top+(owner.Height-popup.Height)/2
                                let expected = Point(max area.Left (min centeredX (area.Right-popup.Width)),
                                                     max area.Top (min centeredY (area.Bottom-popup.Height)))
                                check (popup.Location=expected && area.Contains(popup.Bounds))
                                      "Practice was not centered on its owner within the monitor work area"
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
                        if pad.Name="freehand-pad" then
                            checkCanvasPrompt pad Strings.MouseGestures.addSample Strings.MouseGestures.drawSample
                        elif pad.Visible then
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
                let layoutBefore() = practice.PointToScreen(Point.Empty),pad.PointToScreen(Point.Empty),record.Kind.PointToScreen(Point.Empty),record.Size
                let recordingLayout = layoutBefore()
                check (not viewport.HorizontalScroll.Visible &&
                       record.Kind.PointToScreen(Point(record.Kind.Width,0)).X=record.AddButton.PointToScreen(Point(record.AddButton.Width,0)).X)
                      "The large gesture editor overflowed horizontally or misaligned its footer"
                draw [12,12;13,12]
                check (pad.Visible && status.Visible && status.Text=tr Strings.MouseGestures.validSample) "An invalid recording ended the drawing"
                draw z
                check (layoutBefore()=recordingLayout) "Saving a sample shifted the canvas, action picker or dialog"
                check ((get "gesture-problem").Text="") "The empty-sample error remained after recording a valid gesture"
                check (editor.Samples.Length=1 && gallery.Visible && practice.Enabled && pad.Visible)
                      "The first recording did not reveal its thumbnail and leave the canvas ready"
                directions.PerformClick()
                check (record.Grid.Visible && record.Grid.Selected=Some "UR" && not pad.Visible) "Switching back lost the selected direction"
                freehand.PerformClick()
                check (editor.Samples.Length=1 && record.Keys.Sequence=[0x250]) "Switching modes lost the freehand draft or its action"
                check (count.Text=tr (Strings.MouseGestures.recordedSamples 1) && not (count.Text.Contains("1"))) "The first sample was displayed as a numbered item"
                check (count.Top>=pad.Bottom && gallery.Top>=count.Bottom && record.Controls.Find("freehand-test-pad",true).Length=0)
                      "The gallery should follow the canvas, with practice in its own dialog"
                let reference = gallery.Controls.[0] :?> GesturePad
                check (reference.Size=Size(Dpi.scale 52,Dpi.scale 52))
                      "The saved sample was not a square preview tile"
                use tileImage = new Bitmap(reference.Width,reference.Height)
                reference.DrawToBitmap(tileImage,reference.ClientRectangle)
                check (tileImage.GetPixel(0,0).ToArgb()=gallery.BackColor.ToArgb()) "The sample fill extended outside its rounded corner"
                let mouseEvent name (tile:Control) =
                    typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(tile,[|EventArgs.Empty|]) |> ignore
                let remove (tile:Control) = tile.Controls.Find("freehand-remove-sample",false).[0] :?> Button
                reference.Focus() |> ignore
                check (not (remove reference).Visible) "Focusing a thumbnail exposed the hover-only remove button"
                mouseEvent "OnMouseEnter" reference
                check ((remove reference).Visible) "Hovering a thumbnail did not reveal its remove button"
                mouseEvent "OnMouseLeave" reference
                check (not (remove reference).Visible) "Leaving a thumbnail did not hide just the remove button"
                let firstSample = editor.Samples
                let flatter = [10,10;130,10;10,45;130,45]
                drawOn reference flatter
                check (editor.Samples=firstSample && not status.Visible) "Drawing on a thumbnail changed the draft"
                let workArea = Screen.FromControl(record).WorkingArea
                record.Location <- Point(workArea.Left+(workArea.Width-record.Width)/2,workArea.Top+(workArea.Height-record.Height)/2)
                withPractice practice (fun popup ->
                    let field name = popup.Controls.Find(name,true).[0]
                    let testPad = field "freehand-test-pad" :?> GesturePad
                    let area = Screen.FromControl(popup.Owner).WorkingArea
                    check (area.Contains(popup.Bounds) && (area.Width<Dpi.scale 740 || testPad.Width=pad.Width) &&
                           (area.Height<Dpi.scale 900 || testPad.Height=pad.Height)) "Practice did not use the available screen space for its canvas"
                    let canvasBefore = testPad.Bounds
                    let feedback = field "freehand-status"
                    let keep = field "freehand-add-sample" :?> SettingsActionButton
                    check (keep.Kind=SettingsButtonKind.Primary) "Save as sample lost its primary styling"
                    let row = field "freehand-practice-samples"
                    let caption = field "freehand-practice-count"
                    checkCanvasPrompt testPad Strings.MouseGestures.testGestureHeading Strings.MouseGestures.testHint
                    check (row.Controls.Count=1 && row.Controls.[0].Size=reference.Size && row.Visible && row.Bottom<=testPad.Top && caption.Text=count.Text)
                          "Practice did not show the saved sample above its canvas"
                    check (row.Controls.[0].Controls.Count=0 && keep.Text=tr Strings.MouseGestures.saveAsSample)
                          "Practice offered editing on a reference or mislabeled the save action"
                    similarity.Value <- 100M
                    drawOn testPad flatter
                    check (testPad.Bounds=canvasBefore) "Showing trial results moved or resized the drawing"
                    let ranked = field "freehand-ranked-samples"
                    let heading = field "freehand-ranking-heading"
                    check (heading.Visible && heading.Top>feedback.Bottom && heading.Bottom<=ranked.Top) (sprintf "Ranking layout: status %A heading %A visible %b margin %A ranked %A" feedback.Bounds heading.Bounds heading.Visible heading.Margin ranked.Bounds)
                    let current = { gesture="free:test"; samples=firstSample; action=GestureCommand "" }
                    let _,scores = MouseGestures.recognitionDetails (int similarity.Value) [current] (Dpi.currentFactor()) flatter
                    let expected = Commands.gestureScoreRows (fun _ -> tr Strings.MouseGestures.currentGesture) scores |> List.map snd
                    let displayed = [for row in ranked.Controls |> Seq.cast<Control> do
                                        check (row.Controls.Count=2 && row.Controls.[0] :? GesturePad) "A candidate row lacked its thumbnail or had an extra heading"
                                        yield row.Controls.[1].Text]
                    check (ranked.Visible && (ranked :?> FlowLayoutPanel).FlowDirection=FlowDirection.TopDown &&
                           not expected.IsEmpty && displayed=expected) "Practice did not show the desktop ranking as one list"
                    check (feedback.Text=tr (Strings.MouseGestures.lowMatch 100) && feedback.Height<2*feedback.Font.Height && not reference.Closest) "An unmatched trial was marked as matched"
                    check (popup.Controls.Find("freehand-show-scores",true).Length=0 &&
                           popup.Controls.Find("freehand-score-details",true).Length=0) "Practice exposed internal scoring controls"
                    similarity.Value <- 80M
                    drawOn testPad flatter
                    check (feedback.Text=tr Strings.MouseGestures.trialMatch && reference.Closest && ranked.Visible && heading.Visible) "Practice did not use the updated threshold"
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
                check (count.Text=tr (Strings.MouseGestures.recordedSamples 2) && gallery.Visible && pad.Visible) "Closing practice did not restore the sample row"
                let centerLocation = record.Location
                record.Location <- Point(workArea.Right-record.Width/2,workArea.Bottom-record.Height/2)
                withPractice practice (fun popup ->
                    check (not (popup.Controls.Find("freehand-status",true).[0].Visible || popup.Controls.Find("freehand-add-sample",true).[0].Visible))
                          "Reopening practice reused the previous trial")
                record.Location <- centerLocation
                let savedSamples = editor.Samples
                check (not viewport.HorizontalScroll.Visible) "Returning from practice made the editor scroll horizontally"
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
                check (emptyStrip() && editor.Samples.IsEmpty) "Deleting the last sample did not leave an empty gallery ready to record"
                for points in [z;alternate;z] do
                    draw points
                check (editor.Samples=savedSamples && gallery.Controls.Count=2 && pad.Visible && layoutBefore()=recordingLayout) "Consecutive drawings did not append distinct samples in order with a stationary canvas"
                record.AddButton.PerformClick()
                let saved = record.Result.Value
                let outward = { samples=[]; gesture="R"; action=GestureCommand "next-tab" }
                let inherited = { outward with action=GestureCommand "previous-tab" }
                for scope in [None;Some "drawing.exe"] do
                    let rules =
                        match scope with
                        | None -> { table with everywhere=[outward] }
                        | Some path -> MouseGestures.addApp { MouseGestures.empty with everywhere=[inherited] } path [outward]
                    use converting = new MouseGestureDialog(scope,rules,outward)
                    converting.Show()
                    (converting.Controls.Find("gesture-mode-freehand",true).[0] :?> RadioButton).Checked <- true
                    let field name = converting.Controls.Find(name,true).[0]
                    let line = [20,30;180,30]
                    drawOn (field "freehand-pad" :?> GesturePad) line
                    let warnings = converting.Controls.Find("freehand-record-comparison-warning",true)
                    check (warnings.Length=(if scope.IsSome then 1 else 0))
                          "A converted direction counted itself or hid a newly inherited direction"
                    withPractice (field "freehand-open-practice" :?> Button) (fun popup ->
                        drawOn (popup.Controls.Find("freehand-test-pad",true).[0] :?> GesturePad) line
                        let status = popup.Controls.Find("freehand-status",true).[0]
                        check ((status.Text=tr Strings.MouseGestures.trialMatch)=scope.IsNone)
                              "Practice disagreed with the bindings left after converting a direction")
                use reopened = new MouseGestureDialog(None,{ table with everywhere=[saved] },saved)
                reopened.Show()
                checkSampleSpacing reopened
                check ((reopened.Controls.Find("gesture-mode-freehand",true).[0] :?> RadioButton).Checked && not reopened.Grid.Visible) "Editing a freehand gesture opened the direction grid"
                check (reopened.Controls.Find("freehand-pad",true).[0].Visible) "The optional sample canvas was not open"
                reopened.AddButton.PerformClick()
                check ((reopened.Controls.Find("freehand-samples",true).[0]).Controls.Count=2) "The saved references were missing on reopen"
                check (reopened.Result=Some saved) "Editing changed the gesture ID, samples or action"
                use settingsOwner = new Form(StartPosition=FormStartPosition.Manual)
                settingsOwner.Bounds <- Rectangle(work.Left+work.Width/4,work.Top+work.Height/4,work.Width/2,work.Height/2)
                settingsOwner.Show()
                for total in [6;15] do
                    let examples = List.init total (fun i -> saved.samples.[i%2])
                    let action = if total=6 then GestureCommand "previous-tab" else GestureRun("notepad.exe","",false,"",None)
                    use many = new MouseGestureDialog(None,table,{ saved with samples=examples; action=action })
                    many.Show(settingsOwner)
                    let editPad = many.Controls.Find("freehand-pad",true).[0]
                    let editBounds = many.Bounds
                    check (many.Size=addBounds.Size) "Editing a gesture changed the dialog size"
                    let editArea = Screen.FromControl(many).WorkingArea
                    let expectedX = settingsOwner.Left+(settingsOwner.Width-many.Width)/2
                    let expectedY = settingsOwner.Top+(settingsOwner.Height-many.Height)/2
                    check (many.Left=max work.Left (min expectedX (work.Right-many.Width)) &&
                           many.Top=max work.Top (min expectedY (work.Bottom-many.Height)))
                          "The gesture editor was not centered on its owner on both axes"
                    check (editPad.Visible && many.Bounds=editBounds &&
                           editArea.Contains(many.Bounds) && (editArea.Width<Dpi.scale 740 || editPad.Width=Dpi.scale 640) &&
                           (editArea.Height<Dpi.scale 900 || editPad.Height=Dpi.scale 320)) "Editing saved samples opened with a small or off-screen canvas"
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
                let otherGesture = { saved with samples=[saved.samples.[1];saved.samples.[1];saved.samples.[0]] }
                use competing = new FreehandEditor(pad.Width,[otherGesture],None)
                let competingPad = competing.Controls.Find("freehand-pad",true).[0]
                let beforeConflict = competing.GetPreferredSize(Size.Empty).Height
                for msg,(x,y) in [0x201,z.Head;0x200,z.[1];0x200,z.[2];0x202,z.[3]] do
                    WinUserApi.SendMessage(competingPad.Handle,msg,IntPtr(1),IntPtr((y <<< 16) ||| x)) |> ignore
                let warning = competing.Controls.Find("freehand-record-comparison-warning",true).[0]
                let tile = competing.Controls.Find("freehand-samples",true).[0].Controls.[0]
                check (warning.AccessibleName.Contains(Commands.gestureAction otherGesture) && warning.AccessibleName.EndsWith("100%"))
                      "The sample warning lost its competing action or similarity"
                check (warning.Parent=tile && warning.Left>=tile.Width/2 && warning.Top>=tile.Height/2 &&
                       tile.ClientRectangle.Contains warning.Bounds && competing.GetPreferredSize(Size.Empty).Height=beforeConflict)
                      "The duplicate sample warning expanded the editor or missed its thumbnail corner"
                let enter = typeof<Control>.GetMethod("OnMouseEnter",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
                enter.Invoke(warning,[|box EventArgs.Empty|]) |> ignore
                let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun form -> form.Controls.Find("freehand-record-comparison",true).Length>0)
                check (popup.Visible && popup.Controls.Find("freehand-record-comparison",true).[0].AccessibleName=Commands.gestureAction otherGesture)
                      "Hovering the warning did not show the competing gesture"
            use dialog = new MouseGestureDialog(editor.Scope,MouseGestureRules.table())
            dialog.StartPosition <- FormStartPosition.Manual
            dialog.Location <- Point(-20000,-20000)
            dialog.Show()
            dialog.Grid.Select(Some "DR")
            pump 1500
            render dialog ("mouse-gestures-dialog-"+name)
            // The action heading and footer stay in place for all three action types.
            let placed() = dialog.ClientSize,dialog.PointToClient(dialog.AddButton.PointToScreen(Point.Empty))
            dialog.Choose "DR"
            pump 50
            check (dialog.Kind.SelectedIndex = -1 && dialog.Kind.Text=tr Strings.MouseGestures.chooseAction &&
                   not dialog.Keys.Visible && not dialog.Command.Visible)
                  "A new action should show the action prompt without an editor"
            dialog.AddButton.PerformClick()
            check (dialog.Result.IsNone && dialog.DialogResult=DialogResult.None &&
                   dialog.Controls.Find("gesture-problem",true).[0].Text=tr Strings.MouseGestures.chooseAction)
                  "An unset action was treated as a shortcut on submission"
            let first = placed()
            for index,caption in [0,Strings.MouseGestures.runCommand;1,Strings.MouseGestures.sendKeys;2,Strings.MouseGestures.runProgram] do
                dialog.Kind.SelectedIndex <- index
                check (dialog.Kind.Text=tr caption) "Unexpected action menu order"
            let glyphs = dialog.Kind.ItemGlyph.Value
            let pixels index =
                use bitmap = new Bitmap(24,24)
                use g = Graphics.FromImage(bitmap)
                glyphs index g (Rectangle(0,0,24,24)) Color.White
                let colors = [for x in 0..23 do for y in 0..23 do yield bitmap.GetPixel(x,y)]
                let expected = if SystemInformation.HighContrast then Color.White else snd (GestureUi.actionColors (SettingsColors.current()) index)
                check (colors |> List.exists(fun pixel -> pixel.ToArgb()=expected.ToArgb())) "Menu glyph did not use its action row colour"
                colors |> List.map(fun pixel -> pixel.A)
            let marks = [for index in 0..2 -> pixels index]
            let alpha x y = marks.[GestureUi.CommandIndex].[x*24+y]
            check (alpha 5 3>0uy && alpha 5 3<alpha 20 10 && alpha 20 3=0uy)
                  "The WindowTabs command icon lost its overlapping rear and front tabs"
            check (marks |> List.forall(List.exists ((<) 0uy)) && (List.distinct marks).Length=3)
                  "Action choices must have three distinct, visible icons"
            let formBody = dialog.Kind.Parent
            let heading = formBody.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label && c.Text=tr Strings.MouseGestures.action)
            use bodyImage = new Bitmap(formBody.Width,formBody.Height)
            formBody.DrawToBitmap(bodyImage,formBody.ClientRectangle)
            let lineY = heading.Top-heading.Margin.Top
            for x in [dialog.Kind.Left;dialog.Kind.Left+dialog.Kind.Width/2;dialog.Kind.Right-1] do
                check (bodyImage.GetPixel(x,lineY).ToArgb()=(SettingsColors.current()).border.ToArgb())
                      "The divider above Action did not span the action field in the theme border colour"
            let actionTop = dialog.Kind.Top
            dialog.Kind.SelectedIndex <- GestureUi.CommandIndex
            pump 50
            check (placed()=first && dialog.Kind.Top=actionTop) "Switching to a command moved the dialog controls"
            dialog.Kind.SelectedIndex <- GestureUi.ProgramIndex
            pump 50
            check (placed()=first && dialog.Kind.Top=actionTop) "Switching to a program moved the dialog controls"
            let rec visibleChildren (parent:Control) = seq {
                for child in parent.Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c.Visible) do
                    yield child
                    yield! visibleChildren child }
            let fields = visibleChildren dialog |> Seq.toList
            let field caption = fields |> List.find(fun c -> c :? TextBox && c.AccessibleName=tr caption)
            let bounds (control:Control) = control.RectangleToScreen(control.ClientRectangle)
            let target = bounds (field Strings.MouseGestures.programTarget).Parent
            let programName = bounds (field Strings.MouseGestures.programDisplayName).Parent
            let args = bounds (field Strings.MouseGestures.programArgs).Parent
            let picker = fields |> List.find(fun c -> c.Name="program-picker")
            let browse = bounds picker
            let choose = picker.Controls.[0] :?> Button
            let more = picker.Controls.[1] :?> SettingsCombo
            check (choose.Text=tr Strings.MouseGestures.chooseApp && more.ItemText(0)=tr Strings.MouseGestures.browseFile &&
                   more.Left-choose.Right=Dpi.scale 6) "The program picker lost its app or file entry point"
            let installed = Shell.installedApplications()
            if installed.Length>0 then
                choose.PerformClick()
                let wait = Diagnostics.Stopwatch.StartNew()
                while choose.Controls.Count=0 && wait.ElapsedMilliseconds<5000L do pump 10
                check (choose.Controls.Count=1) "The app picker did not finish loading"
                let menu = choose.Controls.[0] :?> SettingsCombo
                check (menu.SearchCue=Some(tr Strings.AppRules.findApplication)) "The installed app menu did not offer search"
                let caption = menu.ItemText(0)
                menu.Choose(0)
                let launchTarget = (field Strings.MouseGestures.programTarget).Text
                check ((field Strings.MouseGestures.programDisplayName).Text=caption && Array.contains (caption,launchTarget) installed)
                      "Selecting an installed app did not fill its target and display name"
                let targetField = field Strings.MouseGestures.programTarget
                let friendly = targetField.Parent.Controls.["program-app-name"]
                for packaged in [false;true] do
                    installed |> Array.tryFindIndex(fun (_,path) -> path.StartsWith(@"shell:AppsFolder\")=packaged)
                    |> Option.iter(fun index ->
                        let title,path = installed.[index]
                        use image = new Bitmap(16,16)
                        use graphics = Graphics.FromImage(image)
                        menu.ItemGlyph.Value index graphics (Rectangle(0,0,16,16)) Color.White
                        check (seq { for x in 0..15 do for y in 0..15 -> image.GetPixel(x,y).A } |> Seq.exists ((<) 0uy))
                              "The installed app icon was blank"
                        menu.Choose(index)
                        choose.Focus() |> ignore
                        check (targetField.Text=path && friendly.Visible=packaged &&
                               (not packaged || friendly.Text=title))
                              "The app target did not retain its launch path and display its Shell name"
                        let frame = targetField.Parent
                        let side = Dpi.scale 16
                        check (targetField.Left>=Dpi.scale 12+side && friendly.Bounds=targetField.Bounds)
                              "The selected program text overlapped its icon"
                        use preview = new Bitmap(frame.Width,frame.Height)
                        frame.DrawToBitmap(preview,frame.ClientRectangle)
                        let background = preview.GetPixel(Dpi.scale 12-1,frame.Height/2)
                        let pixel x y = preview.GetPixel(Dpi.scale 12+x,(frame.Height-side)/2+y)
                        check (seq { for x in 0..side-1 do for y in 0..side-1 -> pixel x y } |> Seq.exists ((<>) background))
                              "The selected app icon was blank"
                        targetField.Focus() |> ignore
                        check (not friendly.Visible && targetField.Text=path) "The raw target was unavailable for editing")
            let toggle = fields |> List.find(fun c -> c :? SettingsToggle && c.AccessibleName=tr Strings.MouseGestures.runHidden)
            let help = fields |> List.find(fun c -> c :? SettingsHelpButton && c.Parent=toggle.Parent)
            check (target.Right<=browse.Left && target.Bottom<=args.Top && args.Bottom<=programName.Top &&
                   programName.Left=args.Left && programName.Right=args.Right && args.Right=browse.Right &&
                   programName.Bottom<=(bounds toggle).Top && (bounds help).Right=args.Right)
                  "Program fields did not align in separate rows above the Run hidden switch"
            check (help.AccessibleDescription=tr Strings.MouseGestures.runHiddenHelp && toggle.AccessibleDescription=help.AccessibleDescription)
                  "Run hidden did not explain the startup window beside the switch"
            let programPicker = dialog.Controls.Find("gesture-program-presets",true).[0] :?> SettingsCombo
            let presetBounds = bounds programPicker
            let title = fields |> List.find(fun c -> c :? Label && c.Text=tr Strings.MouseGestures.programTarget) |> bounds
            check (presetBounds.Right=browse.Right && presetBounds.Bottom<=target.Top &&
                   title.Right<=presetBounds.Left && title.Top<presetBounds.Bottom && title.Bottom>presetBounds.Top)
                  "The Windows command picker did not line up with the program heading above Browse"
            do
                use popup = programPicker.CreateDropDown().Value
                let search = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsSearchBox).Controls.[0] :?> TextBox
                let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
                let filter words =
                    search.Text <- words
                    [for item in list.Items -> string item]
                check (filter "shutdown.exe" |> List.length = 8 && list.IsHeading 0) "Power commands lost their group or executable search"
                let delayed = filter "/t 60"
                check (delayed.Length=3 && filter "60 秒后"=delayed && filter "60 seconds"=delayed)
                      "The one-minute restart and shutdown presets could not be found by delay"
                let downloads = filter "shell:Downloads"
                check (downloads.Length=2 && filter "下载文件夹"=downloads && filter "Downloads"=downloads)
                      "Command presets did not find a folder by argument and localized names"
            let selectProgram target args =
                let entries = Strings.WindowsCommands.groups |> Array.collect snd
                let i = entries |> Array.findIndex(fun (exe,arguments,_) -> exe=target && arguments=args)
                programPicker.SelectedIndex <- i+1
                let _,_,caption = entries.[i]
                check ((field Strings.MouseGestures.programTarget).Text=target && (field Strings.MouseGestures.programArgs).Text=args &&
                       (field Strings.MouseGestures.programDisplayName).Text=tr caption && programPicker.SelectedIndex=0)
                      "Choosing another command did not replace its program, arguments and name"
            selectProgram "shutdown.exe" "/r /t 0"
            selectProgram "shutdown.exe" "/r /t 60"
            let arguments = field Strings.MouseGestures.programArgs
            let programTarget = field Strings.MouseGestures.programTarget
            (field Strings.MouseGestures.programDisplayName).Text <- "My action"
            programTarget.Text <- @"C:\Apps\AutoHotkey Dash.lnk"
            check (arguments.Text="") "Changing apps kept the restart preset's arguments"
            selectProgram "shutdown.exe" "/r /t 60"
            arguments.Text <- "/r /t 120"
            programTarget.Text <- @"C:\Tools\wrapper.exe"
            check (arguments.Text="/r /t 120") "Changing programs cleared manually edited arguments"
            selectProgram "shutdown.exe" "/s /t 60"
            selectProgram "shutdown.exe" "/l"
            selectProgram "notepad.exe" ""
            selectProgram "mstsc.exe" ""
            selectProgram "ms-settings:startupapps" ""
            let displayName = field Strings.MouseGestures.programDisplayName
            programTarget.Text <- @"C:\Apps\Vivaldi.lnk"
            check (displayName.Text="Vivaldi") "Changing the target kept a preset's generated name"
            programTarget.Text <- @"C:\Apps\GitHub Copilot.lnk"
            check (displayName.Text="GitHub Copilot") "Changing the target kept the previous shortcut's generated name"
            displayName.Text <- "My assistant"
            programTarget.Text <- @"C:\Apps\Assistant.exe"
            check (displayName.Text="My assistant") "Changing the target overwrote a custom name"
            render dialog ("mouse-gestures-run-program-"+name)
            let label = toggle.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label)
            for control in [toggle;label;help] do
                typeof<Control>.GetMethod("OnMouseEnter",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(control,[|EventArgs.Empty|]) |> ignore
                let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun f -> f.GetType().Name="SettingsHelpPopup" && f.Visible)
                check (popup.IsSome=(control=help)) "Only the Run hidden info icon should show the hint"
                popup |> Option.iter(fun window -> window.Hide())
            dialog.Kind.SelectedIndex <- GestureUi.CommandIndex
            pump 50
            render dialog ("mouse-gestures-dialog-command-"+name)
            dialog.Choose "RL"
            dialog.Kind.SelectedIndex <- GestureUi.ShortcutIndex
            pump 50
            check (placed()=first) (sprintf "Another gesture moved the dialog from %A to %A" first (placed()))
            check (TextRenderer.MeasureText(tr Strings.MouseGestures.runCommand,dialog.Kind.Font).Width+Dpi.scale 60<=dialog.Kind.Width) "The kind list cuts its choices short"
            // Drive the recorder's actual timer handler at each key boundary, without waiting for
            // several three-second pauses or depending on when the UI thread gets a turn.
            let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
            let pause = typeof<SettingsShortcutInput>.GetField("pauseTimer",flags).GetValue(dialog.Keys) :?> Timer
            let expirePause() =
                check (pause.Enabled && pause.Interval=3000) "Recording did not arm the three-second pause"
                typeof<Timer>.GetMethod("OnTick",flags).Invoke(pause,[|box EventArgs.Empty|]) |> ignore
            // Offer the same presses as the low-level hook, including Alt+Tab as the third key.
            // Its repeat and release stay with the recorder after the sequence has finished.
            do
                let raw = ShortcutRecording.rawKeys
                let tab = int Keys.Tab
                let press vk ctrl alt shift =
                    raw.take(vk,true,false,fun () -> ShortcutRecording.tryCaptureRaw(vk,ctrl,alt,shift,false))
                let release vk = raw.take(vk,false,true,fun () -> false)
                dialog.Keys.StartRecording()
                let ctrl = int Keys.LControlKey
                let pressCtrlChord key =
                    let claimed = press (int key) true false false
                    if not claimed then
                        check (pressKey dialog.Keys (Keys.Control ||| key)) "The focused recorder missed the chord"
                    claimed
                check (not (press ctrl false false false)) "The recorder swallowed Ctrl by itself"
                let claimedA = pressCtrlChord Keys.A
                check (release (int Keys.A)=claimedA && dialog.Keys.Sequence=[0x0241])
                      "Ctrl+A was not captured once while leaving Ctrl held"
                expirePause()
                check dialog.Keys.IsRecording "Holding Ctrl across the pause ended the sequence"
                let claimedF1 = pressCtrlChord Keys.F1
                check (not (release ctrl)) "Releasing the modifier was swallowed"
                expirePause()
                check (dialog.Keys.IsRecording && dialog.Keys.Sequence=[0x0241;0x0270])
                      "Releasing Ctrl while F1 was still down ended the sequence"
                // Disarm the old pause so only a fresh one started by the release can pass.
                pause.Stop()
                check (release (int Keys.F1)=claimedF1 && dialog.Keys.IsRecording && pause.Enabled)
                      "Releasing the last key did not start a fresh pause"
                expirePause()
                check (not dialog.Keys.IsRecording && not pause.Enabled) "Recording did not end after the release pause"
                dialog.Keys.StartRecording()
                check (ShortcutRecording.routesToRecorder tab 0 && not (press tab false false false) && not (release tab)) "Unmodified Tab stopped navigating"
                do
                    use hook = OS().registerKeyboardLLHook(fun _ -> None)
                    let ui = InvokerService.invoker :> IDispatcher
                    KeyboardHooks.synchronize(fun () ->
                        check (press tab false true false && raw.take(tab,false,true,(fun () -> false),postRelease=ui.Post))
                              "Alt+Tab was not recorded on the keyboard thread")
                    check (dialog.Keys.Sequence=[0x0241;0x0270]) "A keyboard callback wrote directly into the recorder"
                    Application.DoEvents()
                    check (dialog.Keys.Sequence=[0x0409]) "The UI missed a queued Alt+Tab"
                    KeyboardHooks.synchronize(fun () ->
                        check (press tab false true true && raw.take(tab,false,true,(fun () -> false),postRelease=ui.Post))
                              "The next chord escaped the recorder")
                    dialog.Keys.StartRecording()
                    Application.DoEvents()
                    check (dialog.Keys.Sequence=[0x0409]) "A queued shortcut leaked into a restarted recording"
                    check (press tab false true false && release tab) "The new recording lost Alt+Tab"
                let mask = int (AltMenuMask.inputs()).[0].mkhi.ki.wVk
                check (not (press mask false true false)) "The recording hook swallowed the menu mask"
                release mask |> ignore
                check (pressKey dialog.Keys (Keys.Alt ||| enum<Keys> mask) && dialog.Keys.Sequence=[0x0409] && dialog.Keys.IsRecording)
                      "The menu mask following Alt+Tab added a second shortcut"
                check (press (int Keys.Down) false true false && release (int Keys.Down) && dialog.Keys.Sequence=[0x0409;0x0C28])
                      "A real Alt+Down after the menu mask was lost"
                dialog.Keys.StartRecording()
                check (press tab false true true && release tab) "Alt+Shift+Tab escaped the focused recorder"
                check (press (int Keys.Escape) true false false && release (int Keys.Escape)) "Ctrl+Esc escaped the focused recorder"
                check (press tab false true false) "Alt+Tab escaped the focused recorder"
                check (dialog.Keys.Sequence=[0x0509;0x021B;0x0409] && dialog.Keys.IsRecording) "Holding the third chord ended recording early"
                check (ShortcutRecording.routesToRecorder tab 0 && press tab false true false && release tab) "A held Alt+Tab reached the switcher as recording ended"
                check (not (ShortcutRecording.routesToRecorder tab 0) && not (press tab false true false)) "Alt+Tab stayed captured after release"
            // Keys to send may be any key: Esc, Delete and Home alone are taken, not read as
            // cancel, clear or refused for lacking Ctrl or Alt, and Esc leaves the dialog open.
            for key in [Keys.Escape;Keys.Delete;Keys.Home;Keys.Enter;Keys.Back] do
                dialog.Keys.StartRecording()
                check (pressKey dialog.Keys key && dialog.Keys.Sequence=[SettingsShortcut.encode key] && dialog.Visible)
                      (sprintf "%A alone was not taken as a key to send: %A" key dialog.Keys.Sequence)
            // Keys pressed one after another make a sequence, up to three; a pause ends it, and
            // recording again starts it afresh.
            let sequenceInk() =
                let box = dialog.Keys
                use bitmap = new Bitmap(box.Width,box.Height)
                box.DrawToBitmap(bitmap,box.ClientRectangle)
                [|for y in Dpi.scale 5..box.Height-Dpi.scale 5 do
                      for x in Dpi.scale 6..box.Width-Dpi.scale 28 do yield bitmap.GetPixel(x,y)|]
            dialog.Keys.Sequence <- [0x0241]
            let onlyCtrlA = sequenceInk()
            dialog.Keys.StartRecording()
            pressKey dialog.Keys (Keys.Control ||| Keys.A) |> ignore
            pressKey dialog.Keys (Keys.Control ||| Keys.ControlKey) |> ignore
            check (dialog.Keys.IsRecording && sequenceInk()=onlyCtrlA) "Recording Ctrl+A drew a partial second chord"
            pressKey dialog.Keys (Keys.Control ||| Keys.F1) |> ignore
            let repeatF1 = Message.Create(dialog.Keys.Handle,WindowMessages.WM_KEYDOWN,IntPtr(int Keys.F1),IntPtr(0x40000001))
            check (pressKeyMessage dialog.Keys repeatF1 Keys.F1 && dialog.Keys.Sequence=[0x0241;0x0270] && dialog.Keys.IsRecording)
                  "A held F1 became a third chord after releasing Ctrl"
            pressKey dialog.Keys Keys.F1 |> ignore
            check (dialog.Keys.Sequence=[0x0241;0x0270;0x0070]) "A separate F1 press was lost"
            dialog.Keys.StartRecording()
            for key in [Keys.Control ||| Keys.K;Keys.Control ||| Keys.C] do pressKey dialog.Keys key |> ignore
            check (dialog.Keys.Sequence=[0x024B;0x0243] && dialog.Keys.IsRecording) (sprintf "Two keys in a row were taken as %A" dialog.Keys.Sequence)
            render dialog ("mouse-gestures-dialog-sequence-"+name)
            expirePause()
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
            let checkShortcutLayout (picker:SettingsCombo) (popup:ToolStripDropDown) =
                let row = picker.Parent :?> TableLayoutPanel
                let keys,nameField = row.GetControlFromPosition(0,2),row.GetControlFromPosition(1,2)
                let keysLabel,nameLabel = row.GetControlFromPosition(0,1),row.GetControlFromPosition(1,1)
                check (row.GetColumnSpan(picker)=2 && picker.Right=nameField.Right &&
                       picker.Bottom<=min keysLabel.Top nameLabel.Top)
                      "Quick add did not occupy its own right-aligned row above the labels"
                check (keysLabel.Left=keys.Left && nameLabel.Left=nameField.Left && keysLabel.Top=nameLabel.Top &&
                       keys.Top=nameField.Top && keys.Right<nameField.Left && abs(keys.Width-nameField.Width)<=1)
                      "The shortcut recorder and name did not share equal columns under their labels"
                let area = Screen.FromControl(row).WorkingArea
                let anchor = picker.RectangleToScreen(picker.ClientRectangle)
                let room = max (anchor.Top-area.Top) (area.Bottom-anchor.Bottom)-Dpi.scale 4
                let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
                check (popup.Width=min area.Width row.ClientSize.Width && area.Contains(popup.Bounds))
                      (sprintf "The shortcut popup %A did not fit its %d px row on %A" popup.Bounds row.Width area)
                check (picker.MaxRows=Some 18 && popup.Height>=min room (18*list.ItemHeight))
                      (sprintf "Only %d px of the available %d px were used for shortcuts" popup.Height room)
            do
                use action = new GestureActionDialog("Shortcut",GestureKeys([0x0241],""))
                action.Show()
                Application.DoEvents()
                let picker = action.Controls.Find("gesture-shortcut-presets",true).[0] :?> SettingsCombo
                use popup = picker.CreateDropDown().Value
                checkShortcutLayout picker popup
                let cancel = action.CancelButton :?> SettingsActionButton
                let save = cancel.Parent.Controls.[0] :?> SettingsActionButton
                check (cancel.Right<save.Left && save.Kind=SettingsButtonKind.Primary && save.Text=tr Strings.Common.save)
                      "The palette action editor did not pair Cancel with a primary Save button"
                cancel.PerformClick()
                check (action.DialogResult=DialogResult.Cancel && action.Result.IsNone) "Cancelling applied an action change"
                action.Close()
            let presets = dialog.Controls.Find("gesture-shortcut-presets",true).[0] :?> SettingsCombo
            check (presets.Text=tr Strings.MouseGestures.quickAddShortcut && presets.AccessibleName=presets.Text) "The shortcut picker lost its quick-add label"
            check (presets.Borderless && presets.Width<dialog.Kind.Width) "The shortcut menu still looks like a full-width input"
            do
                use popup = presets.CreateDropDown().Value
                checkShortcutLayout presets popup
                let field = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsSearchBox).Controls.[0] :?> TextBox
                let list = ((popup.Items.[1] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
                let count = list.Items.Count
                let columns = presets.DropDownColumns.Value
                check (columns 1=("Alt+Tab",tr Strings.Settings.searchTabs.caption) &&
                       columns 3=("Win+Shift+T",tr Strings.WindowsShortcuts.screenOcr) &&
                       columns 18=("Ctrl+C",tr Strings.DropMenu.copy) &&
                       dialog.Command.DropDownColumns.IsNone)
                      "The shortcut picker must put keys on the left and actions on the right"
                let title en =
                    Strings.WindowsShortcuts.groups |> Array.find(fun (label,_) -> label.en=en) |> fst |> tr
                let common = tr Strings.WindowsShortcuts.common
                let groups = ["Windows";"Text editing";"File Explorer";"Virtual desktops";"Taskbar";"Command Prompt";"Menu navigation";"Dialog boxes";"Settings";"Windows 10 legacy features"]
                let key (control:Control) code =
                    typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                        .Invoke(control,[|box (KeyEventArgs(code))|]) |> ignore
                let search words =
                    field.Text <- words
                    [for item in list.Items -> string item]
                let headings() = [for row in 0..list.Items.Count-1 do if list.IsHeading row then yield string list.Items.[row]]
                check (count=358+1+groups.Length && headings()=common::List.map title groups && list.SelectedIndex=1)
                      "The picker did not show all 358 presets under the expected usage headings"
                let nextGroup = list.Items.IndexOf(title "Windows")
                list.SelectedIndex <- nextGroup-1
                key field Keys.Down
                check (list.SelectedIndex=nextGroup+1) "Down landed on the next section heading"
                key field Keys.Up
                check (list.SelectedIndex=nextGroup-1) "Up landed on a section heading"
                let menu = search "菜单导航"
                check (menu.Length=3 && menu.Head=title "Menu navigation" && menu=search "submenu" &&
                       menu.[1].StartsWith("← · ") && menu.[2].StartsWith("→ · "))
                      "Submenu keys must appear under Menu navigation in both languages"
                let legacy = search "Windows 10 旧版功能"
                check (legacy.Head=title "Windows 10 legacy features" && legacy=search "Windows 10 legacy features" &&
                       legacy.Tail |> List.exists(fun row -> row.StartsWith("Win+Z · ")))
                      "The legacy group must keep the Windows 10 action for Win+Z"
                let explorer = search "New folder"
                check (explorer.Length=2 && explorer.Head=title "File Explorer" && list.SelectedIndex=1 &&
                       search "新建文件夹"=explorer)
                      "Searching in English or Chinese did not find the shortcut under File Explorer"
                let screenshot = search "Win+Shift+S"
                let ocr = search "OCR"
                check (ocr.Head=common && ocr.[1]="Win+Shift+T · "+tr Strings.WindowsShortcuts.screenOcr && search "取词"=ocr)
                      "Searching OCR or 取词 did not find screen text extraction under frequently used shortcuts"
                check (screenshot.Head=common && screenshot.[1].StartsWith("Win+Shift+S · ") && search "Shift+Win+S"=screenshot)
                      "Screen capture did not display Win first or lost its previous search spelling"
                for caption in [Strings.WindowsShortcuts.moveMonitorLeft;Strings.WindowsShortcuts.moveMonitorRight] do
                    check ((search caption.en).Head=common && search caption.zh=search caption.en)
                          "Moving a window between monitors was missing from the common shortcuts"
                check ((search Strings.Commands.toggleMaximizeWindow.caption.en).IsEmpty) "The shortcut picker offered a WindowTabs command"
                let console = search "Command Prompt"
                check (console.Length>10 && headings()=[title "Command Prompt"]) "The console search included other groups"
                check ((search "Win+Ctrl+D").Head=title "Virtual desktops" && (search "Win+Alt+0").Length=2) "Desktop or numbered taskbar shortcuts were missing"
                for query,group,chord in [ "中断请求","Command Prompt","Ctrl+C"
                                           "Focus file search box","File Explorer","Ctrl+F"
                                           "聚焦文件搜索框","File Explorer","Ctrl+E"
                                           "打开任务栏设置","Taskbar","Win+Alt+Enter" ] do
                    let matches = search query
                    check (matches.Head=title group && matches.Tail |> List.exists(fun row -> row.StartsWith(chord+" · ")))
                          (sprintf "Searching %s did not find %s under %s" query chord group)
                for position,digit in [1,1;10,0] do
                    let matches = search $"打开或切换到任务栏第 {position} 个应用"
                    check (matches.Length=2 && matches.Head=title "Taskbar" && matches.[1].StartsWith($"Win+{digit} · "))
                          "The taskbar position label did not match its Windows number key"
                let home = search "Ctrl+Home"
                check (home.Length>=4 && headings()=[title "Text editing";title "Command Prompt"]) "Ctrl+Home lost its different app actions"
                search "Win+OemMinus" |> ignore
                check (headings()=[title "Windows";title "Command Prompt"]) "The same chord lost its separate Magnifier and Command Prompt actions"
                let secondHeading = list.GetItemRectangle(list.Items.IndexOf(title "Command Prompt"))
                use painted = new Bitmap(list.Width,list.Height)
                list.DrawToBitmap(painted,list.ClientRectangle)
                for x in [secondHeading.Left+Dpi.scale 14;secondHeading.Right-Dpi.scale 18] do
                    let line = painted.GetPixel(x,secondHeading.Top)
                    let ground = painted.GetPixel(x,secondHeading.Top+Dpi.scale 3)
                    check (abs(int line.R-int ground.R)>20) ("The group divider was missing or too faint in "+name)
                render list ("mouse-gestures-shortcut-groups-"+name)
                search "命令提示符" |> ignore
                check (headings()=[title "Command Prompt"]) "Searching a translated heading included other groups"
                check ((search "Ctrl+Alt+Del").IsEmpty && list.SelectedIndex = -1) "An empty search left a heading or selected row"
                check ((search "").Length=count) "Clearing the shortcut search did not restore every group"
                search "New folder" |> ignore
                key field Keys.Enter
                check (dialog.Keys.Sequence=[SettingsShortcut.encode (Keys.Control ||| Keys.Shift ||| Keys.N)] &&
                       [ "New folder"; "新建文件夹" ] |> List.contains dialog.NameBox.Text)
                      "The catalogue selected the wrong shortcut or name"
            for index,code,caption in [3,0x1154,Strings.WindowsShortcuts.screenOcr;14,0x1826,Strings.WindowsShortcuts.maximizeWindow;15,0x1828,Strings.WindowsShortcuts.restoreOrMinimize] do
                presets.Choose(index)
                check (dialog.Kind.SelectedIndex=GestureUi.ShortcutIndex && dialog.Keys.Sequence=[code] && dialog.NameBox.Text=tr caption)
                      "Choosing a Windows shortcut did not fill its expected chord and name"
            dialog.NameBox.Clear()
            presets.Choose(2)
            check (dialog.NameBox.Text=tr Strings.Commands.systemScreenshot.caption) "Choosing a shortcut did not supply its name"
            presets.Choose(9)
            check (dialog.NameBox.Text=tr Strings.MouseGestures.clipboardHistory) "Changing presets kept the old shortcut name"
            dialog.NameBox.Text <- "Previous custom name"
            presets.Choose(1)
            check (dialog.Keys.Sequence=[0x0409] && dialog.NameBox.Text=tr Strings.Settings.searchTabs.caption)
                  "Quick-adding Alt+Tab did not replace the previous custom name"
            dialog.Keys.StartRecording()
            for index,code in [1,0x0409;2,0x1153;3,0x1154;4,0x1053;5,0x1045;6,0x1044;7,0x1009;8,0x031B;9,0x1056;10,0x1049;11,0x1052
                               12,0x1825;13,0x1827;16,0x1925;17,0x1927;18,0x0243;19,0x0256;20,0x025A;2,0x1153] do
                presets.Choose(index)
                check (dialog.Keys.Sequence=[code] && not dialog.Keys.IsRecording && presets.SelectedIndex=0)
                      "The Windows shortcut picker did not replace recording with the chosen chord"
            dialog.AddButton.PerformClick()
            check (dialog.Result.Value.action=GestureKeys([0x1153],tr Strings.Commands.systemScreenshot.caption)) "The selected screenshot shortcut was not saved with its name"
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
