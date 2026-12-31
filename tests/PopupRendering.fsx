// First-show/theme checks; uses off-screen HWNDs and isolated settings.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.IO
open System.Windows.Forms
open Bemo

let check condition message = if not condition then failwith message
let pumpFor (milliseconds:int64) =
    let clock = Diagnostics.Stopwatch.StartNew()
    while clock.ElapsedMilliseconds<milliseconds do
        Application.DoEvents()
        Threading.Thread.Sleep(10)

let sameColor (expected:Color) (actual:Color) = expected.ToArgb()=actual.ToArgb()
let composited (control:Control) =
    (WinUserApi.GetWindowLong(control.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x02000000L)<>0L

type PaintProbe(validate:unit -> unit) =
    inherit NativeWindow()
    let mutable paints = 0
    member _.Paints = paints
    override this.WndProc(message:byref<Message>) =
        if message.Msg=0x000F then
            validate()
            paints <- paints+1
        base.WndProc(&message)
    interface IDisposable with
        member this.Dispose() = this.ReleaseHandle()

let referencePopupShadow dpi width height corner =
    let padding = Dpi.scaleAt dpi 6
    let w,h = width+padding*2,height+padding*2
    let radius = float (min (min width height/2) (Dpi.scaleAt dpi corner))
    let sigma = float (max 1 (Dpi.scaleAt dpi 2))
    let pixels = Array.zeroCreate<byte> (w*h*4)
    for y in 0..h-1 do
        for x in 0..w-1 do
            let dx = abs(float(x-padding)+0.5-float width/2.0)-(float width/2.0-radius)
            let dy = abs(float(y-padding)+0.5-float height/2.0)-(float height/2.0-radius)
            let distance = sqrt(max dx 0.0 ** 2.0+max dy 0.0 ** 2.0)+min (max dx dy) 0.0-radius
            if distance>=0.0 then
                pixels.[(y*w+x)*4+3] <- byte(Math.Round(22.0*exp(-distance*distance/(2.0*sigma*sigma))))
    pixels

let referenceSwitcherShadow dpi width height =
    let padding = Dpi.scaleAt dpi 28
    let radius = float (Dpi.scaleAt dpi 12)
    let offset = float (Dpi.scaleAt dpi 6)
    let sigma = float (Dpi.scaleAt dpi 10)
    let w,h = width+padding*2,height+padding*2
    let halfW,halfH = float width/2.0,float height/2.0
    let distance x y =
        let dx,dy = abs(x-halfW)-(halfW-radius),abs(y-halfH)-(halfH-radius)
        sqrt(max dx 0.0 ** 2.0 + max dy 0.0 ** 2.0) + min (max dx dy) 0.0 - radius
    let pixels = Array.zeroCreate<byte> (w*h*4)
    for y in 0..h-1 do
        for x in 0..w-1 do
            let px,py = float(x-padding)+0.5,float(y-padding)+0.5
            // The owned window sits above its owner, so leave the body transparent.
            if distance px py >= 0.0 then
                let d = max 0.0 (distance px (py-offset))
                let fade = min 1.0 (float (min (min x (w-1-x)) (min y (h-1-y))) / float (max 1 (Dpi.scaleAt dpi 4)))
                pixels.[(y*w+x)*4+3] <- byte (Math.Round(48.0 * exp(-d*d/(2.0*sigma*sigma)) * fade))
    pixels

let checkWheelLayout() =
    let area = Size(1920,1040)
    let monitor = Rectangle(-1920,0,1920,1080)
    let work = Rectangle(monitor.Location,area)
    check (SwitcherArea.choose monitor Rectangle.Empty=monitor && SwitcherArea.choose monitor work=work)
          "A missing work area should use the same monitor's bounds"
    let size n = (SwitchWheel.layout 96 area n 0 3).size
    check (size 2<size 6 && size 6<size 12 && size 12<size 20) "The wheel did not grow with the window count"
    let sample n = SwitchWheel.layout 96 area n 1 3
    let twelve,nineteen,thirty = sample 12,sample 19,sample 30
    let cards = SwitchWheel.withCards area 50 twelve
    for slot in cards.slots do
        let short,_ = SwitchWheel.fan cards slot.index 3 0
        let middle = short.[1].card.Value
        check (abs (float middle.Top+26.0+cos slot.angle*cards.radius)<1.0) "Short stack missed the app height"
        let overflow,pages = SwitchWheel.fan cards slot.index (cards.cardRows+1) 0
        check (pages=1 && overflow.Length=cards.cardRows+1) "Card overflow should use a second column before paging"
        let first,second = overflow.[0].card.Value,(Array.last overflow).card.Value
        check (first.Top=second.Top && abs second.X>abs first.X && (first.X<0.f)=(sin slot.angle < -0.001))
              "Card columns opened on the wrong side or lost their alignment"
        let local x y = Point(cards.width/2+int x,cards.size/2+int y)
        for offset in 1..7 do
            let rowGap = local (first.Left+40.f) (first.Bottom+float32 offset)
            let columnGap = local ((min first.Right second.Right)+float32 offset) (first.Top+26.f)
            for point in [rowGap;columnGap] do
                check (SwitchWheel.betweenTabs cards overflow point && (SwitchWheel.hit cards overflow point).IsNone)
                      "A card gutter lost hover or became clickable"
        let tiles,pages = SwitchWheel.fan cards slot.index 50 0
        check (pages>1 && cards.width<=area.Width && cards.size<=area.Height) "Card pages left the display"
        for i in 1..cards.cardRows-1 do
            let a,b = tiles.[i-1].card.Value,tiles.[i].card.Value
            check (a.X=b.X && a.Bottom<b.Top) "Card order is not top to bottom"
        for tile in tiles do
            let box = tile.card.Value
            let x = cards.width/2+int (float(box.Left+box.Width/2.f)*cards.scale)
            let y = cards.size/2+int (float(box.Top+box.Height/2.f)*cards.scale)
            let expected = if tile.memberIndex<0 then SwitchWheel.More else SwitchWheel.Member tile.memberIndex
            check (SwitchWheel.hit cards tiles (Point(x,y))=Some expected) "Card click selected the wrong tab"
            for other in tiles do
                if other.memberIndex<>tile.memberIndex then
                    check (not (box.IntersectsWith other.card.Value)) "Horizontal tab cards overlapped"
        check (SwitchWheel.memberPage cards 50 (tiles.Length-1)=1) "Card keyboard navigation lost the next page"
    check (twelve.size=676 && nineteen.size=872 && nineteen.slots.Length=19 && nineteen.slots.[1].angle=0.0 &&
           nineteen.radius*nineteen.scale>twelve.radius*twelve.scale && thirty.slots.Length=30 &&
           thirty.radius*thirty.scale>nineteen.radius*nineteen.scale)
          "A larger window list should grow the single ring and keep the opening selection at the top"
    for dpi,work in [96,area;144,Size(1366,720);192,Size(1200,1800);240,Size(3840,2070)] do
        for count in [0;1;2;3;7;12;13;19;20;24;29;30;31;34;54;60;130] do
            let first = SwitchWheel.layout dpi work count 0 3
            if count=19 then check (SwitchWheel.pages first=1) "Nineteen windows should fit on a single ring"
            let seen = ResizeArray<int>()
            for i in 0..first.pageSize..max 0 (count-1) do
                let layout = SwitchWheel.layout dpi work count i 3
                check (layout.size<=min work.Width work.Height && layout.size=first.size && layout.radius=first.radius)
                      (sprintf "Wheel left %A or jumped while paging at %d dpi (%d items, %d to %d)" work dpi count first.size layout.size)
                check (layout.radius=(layout.hub+layout.rim)/2.0 && layout.rim-layout.hub<=124.0 &&
                       (if count>=12 then layout.rim-layout.hub=124.0 else layout.rim-layout.hub<124.0))
                      "The application icons are not centred in the adaptive ring"
                let tiles,_ = SwitchWheel.fan layout i 3 0
                check (tiles |> Array.forall(fun tile -> tile.outer-layout.rim=100.0 && tile.inner-layout.rim=5.0))
                      "The tab ring should include its gap within 100px"
                let pick = SwitchWheel.hit layout [||]
                check (pick (Point(layout.size/2,layout.size/2))=None && pick Point.Empty=None) "The wheel hub or a transparent corner selected a window"
                for a,b in Array.pairwise layout.slots do
                    check (abs (b.angle-a.angle-Math.PI*2.0/float layout.slots.Length)<1e-8)
                          "Wheel icons should be evenly spaced clockwise around one circle"
                for slot in layout.slots do
                    let point = SwitchWheel.point layout slot.angle layout.radius
                    check (pick point=Some(SwitchWheel.Icon slot.index)) "A wheel icon selected another window"
                    seen.Add slot.index
                    for other in layout.slots do
                        if slot.index<>other.index then
                            let at = SwitchWheel.point layout other.angle layout.radius
                            check (float(max (abs(point.X-at.X)) (abs(point.Y-at.Y)))>=56.0*layout.scale-1.0)
                                  (sprintf "Expanded wheel icon overlaps a neighbour at %d dpi with %d items" dpi count)
            check (List.ofSeq seen=[0..count-1]) "Wheel pages lost or repeated a window"
    use pattern = new Bitmap(twelve.size,twelve.size)
    use patternG = Graphics.FromImage(pattern)
    patternG.Clear(Color.Black)
    for x in twelve.size/2..2..twelve.size-1 do
        patternG.FillRectangle(Brushes.White,x,0,1,twelve.size)
    use glass = SwitchWheel.frost false twelve pattern
    use frosted = new Bitmap(twelve.size,twelve.size)
    use frostedG = Graphics.FromImage(frosted)
    let mid = twelve.size/2
    frostedG.TranslateTransform(float32 mid,float32 mid)
    frostedG.FillRectangle(glass,-mid,-mid,twelve.size,twelve.size)
    let sample x = int (frosted.GetPixel(x,mid).R)
    check (sample 80>=180 && sample (mid+80)>sample 80+20 &&
           abs(sample (mid+80)-sample (mid+81))<5) "Light glass became grey on black or retained sharp stripes"
    patternG.Clear(Color.White)
    use darkGlass = SwitchWheel.frost true twelve pattern
    frostedG.FillRectangle(darkGlass,-mid,-mid,twelve.size,twelve.size)
    check (abs(sample 80-158)<5) "Dark glass lost its brightness limit on white"
    let compact = SwitchWheel.layout 144 (Size(1536,830)) 60 1 3
    let last = SwitchWheel.pageTarget compact 1 -1
    let searchPage = SwitchWheel.filtered compact compact.count last
    check (searchPage.size=compact.size && searchPage.radius=compact.radius &&
           searchPage.slots |> Array.exists(fun slot -> slot.index=last))
          "Paging through an empty query moved the wheel or left the target off screen"
    check (SwitchWheel.pages compact>1 && SwitchWheel.pageTarget compact 1 1=compact.pageSize+1 &&
           last>=compact.pageSize && SwitchWheel.pageTarget compact last 1=1)
          "Wheel pages did not preserve the selected position or wrap at the end"
    let x,y = SwitchWheel.pageArrow compact
    let pageArrow = Point(compact.size/2+int(x*compact.scale),compact.size/2+int(y*compact.scale))
    check (SwitchWheel.hit compact [||] pageArrow=Some(SwitchWheel.Page 1)) "The wheel's next page arrow missed its target"
    for work in [area;Size(1024,560)] do
        let layout = SwitchWheel.layout 96 work 12 0 50
        let _,pages = SwitchWheel.fan layout 0 50 0
        let members = ResizeArray<int>()
        for page in 0..pages-1 do
            let sectors,_ = SwitchWheel.fan layout 0 50 page
            let midway = SwitchWheel.revealTabs layout.rim 0.5 sectors
            check ((SwitchWheel.revealTabs layout.rim 0.0 sectors).Length=0 &&
                   SwitchWheel.revealTabs layout.rim 1.0 sectors=sectors &&
                   Array.forall2 (fun (a:SwitchWheel.Sector) (b:SwitchWheel.Sector) ->
                       a.angle=b.angle && b.inner>layout.rim && b.outer<a.outer && b.outer>b.inner) sectors midway)
                  "Unfolding tabs moved sideways, crossed the rim or lost their final position"
            let pick = SwitchWheel.hit layout sectors
            for tile in sectors do
                let center = SwitchWheel.point layout tile.angle ((tile.inner+tile.outer)/2.0)
                if tile.memberIndex<0 then check (pick center=Some SwitchWheel.More) "No way to reach the next fan page"
                else
                    check (pick center=Some(SwitchWheel.Member tile.memberIndex)) "A fan caption is not clickable"
                    check (SwitchWheel.memberPage layout 50 tile.memberIndex=page) "The selected member would open on the wrong fan page"
                    members.Add tile.memberIndex
        check (List.ofSeq members=[0..49]) "Some group members were unreachable"

let checkWheelZoom() =
    // An off-axis slot has a fractional centre. A symmetric icon exposes sampling drift.
    use icon = new Bitmap(64,64)
    use brush = Graphics.FromImage(icon)
    brush.Clear(Color.Black)
    brush.FillEllipse(Brushes.White,12,12,40,40)
    for dpi in [96;144] do
        let layout = SwitchWheel.layout dpi (Size(1920,1040)) 19 0 0
        let center = SwitchWheel.point layout layout.slots.[2].angle layout.radius
        let extent = int (21.0*layout.scale)
        use frame = new Bitmap(layout.size,layout.size)
        use g = Graphics.FromImage(frame)
        do
            use cache = new SwitchWheel.GlassCache()
            use texture = SwitchWheel.frost (ThemeService.currentIsDark()) layout icon
            use output = new Bitmap(layout.width,layout.size,Imaging.PixelFormat.Format32bppPArgb)
            use expected = new Bitmap(layout.width,layout.size,Imaging.PixelFormat.Format32bppPArgb)
            use target = Graphics.FromImage(output)
            use reference = Graphics.FromImage(expected)
            let tiles,_ = SwitchWheel.fan layout 2 3 0
            let render cached selected fan =
                let canvas = if cached then target else reference
                canvas.Clear(Color.Transparent)
                SwitchWheel.drawCached (if cached then Some cache else None) canvas layout fan
                    { selected=selected; hovered=None; activeMember=0; progress=0.6f; glass=Some texture
                      inFan=false; tabFocus=0.f; previousMember= -1; icon=(fun _ -> Some icon); hints=[||]
                      memberTitle=(fun _ -> "Tab"); memberIcon=(fun _ -> None); layerShortcut=false
                      name="Browser"; title=""; highlights=[]; nameHighlights=[] }
            for selection,fan in [2,tiles;3,[||]] do
                render false selection fan
                render true selection fan
                for y in 0..11..layout.size-1 do
                    for x in 0..13..layout.width-1 do
                        let a,b = expected.GetPixel(x,y),output.GetPixel(x,y)
                        let near a b = abs(int a-int b)<=2
                        check (near a.A b.A && (a.A<240uy || (near a.R b.R && near a.G b.G && near a.B b.B)))
                              (sprintf "Cached glass changed at %d,%d: %A vs %A" x y a b)
            let measure cached =
                let clock = Diagnostics.Stopwatch.StartNew()
                for i in 1..8 do render cached (i%4) tiles
                clock.Elapsed.TotalMilliseconds/8.
            printfn "Wheel glass %d DPI uncached %.2f cached %.2f ms/frame" dpi (measure false) (measure true)
        let centrePixels title marks top bottom =
            g.Clear(Color.Transparent)
            SwitchWheel.draw g layout [||]
                { selected=2; hovered=None; activeMember= -1; progress=1.f; glass=None
                  inFan=false; tabFocus=0.f; previousMember= -1; icon=(fun _ -> None); hints=[||]
                  memberTitle=(fun _ -> ""); memberIcon=(fun _ -> None); layerShortcut=false
                  name="Browser"; title=title; highlights=marks; nameHighlights=[] }
            let mid = layout.size/2
            [| for y in top..bottom do
                   for x in -100..100 do yield frame.GetPixel(mid+x,mid+y).ToArgb() |]
        let longTitle = String.replicate 20 "Issue " + "WindowTabs"
        check (centrePixels "Browser" [] -45 -16 = centrePixels longTitle [] -45 -16)
              "The app heading moved when the subtitle appeared"
        check (centrePixels longTitle [] 0 44 <> centrePixels longTitle [longTitle.Length-10,6] 0 44)
              "A search hit hidden at the end of a long title was not displayed"
        let sample progress =
            g.Clear(Color.Transparent)
            SwitchWheel.draw g layout [||]
                { selected=2; hovered=None; activeMember= -1; progress=progress; glass=None
                  inFan=false; tabFocus=0.f; previousMember= -1; icon=(fun _ -> Some icon); hints=[||]
                  memberTitle=(fun _ -> ""); memberIcon=(fun _ -> None); layerShortcut=false
                  name=""; title=""; highlights=[]; nameHighlights=[] }
            let mutable x,y,weight = 0.,0.,0.
            for dx in -extent..extent do
                for dy in -extent..extent do
                    let w = float (frame.GetPixel(center.X+dx,center.Y+dy).R)
                    x <- x+w*float dx
                    y <- y+w*float dy
                    weight <- weight+w
            x/weight,y/weight
        let frames = [for i in 0..9 -> sample (1.f-(1.f-float32 i/9.f)**3.f)]
        for axis in [fst;snd] do
            let values = List.map axis frames
            check (List.max values-List.min values<0.25) (sprintf "Wheel icon shifted during zoom at %d DPI: %A" dpi frames)

let checkWheelView() =
    let window text = new Form(Text=text,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000))
    use first = window "First"
    use front = window "Same title"
    use other = window "Same title"
    use third = window "Third tab"
    let file = @"C:\repo\WindowTabs\CLAUDE.md"
    let entry = TabSearch.create third.Handle file file "neovide" |> TabSearch.wheelEntry None
    check (not (TabSearch.matches "WINDOWTABS" entry) && TabSearch.matches "claude" entry &&
           TabSearch.matches "neovide" entry) "Wheel search matched a hidden folder or lost the tab or app name"
    use last = window "Last"
    let item (form:Form) = TaskWindowItem(form.Handle,None)
    let windows = List2([item first;TaskWindowItem(front.Handle,Some(GroupOfApps []));item last])
    let members hwnd =
        if hwnd=front.Handle || hwnd=other.Handle || hwnd=third.Handle then [item other;item front;item third] else []
    let reverse = TaskSwitchAction(windows,"Wheel",backward=true,activate=(fun _ -> failwith "Escape activated a window"),groupWindows=members)
    try
        let openWheel = Application.OpenForms |> Seq.cast<Form> |> Seq.exists(fun form -> form.AccessibleName=tr Strings.Appearance.switcherWheel)
        check (openWheel && reverse.selectedHwnd=last.Handle) "The Wheel setting did not open on the reverse Alt+Tab target"
    finally reverse.switchEnd(true)
    let leftMonitor = Rectangle(-2560,0,2560,1380)
    for cards,anchor in [false,None; false,Some(Point(-1120,620)); true,Some(Point(-2559,1379)); false,Some(Point(-1,1))] do
        let action = TaskSwitchAction(windows,"Wheel",workArea=leftMonitor,?mouseAnchor=anchor,wheelCards=cards,
                                      groupWindows=members,activate=ignore)
        try
            let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.AccessibleName=tr Strings.Appearance.switcherWheel)
            let bounds = popup.Bounds
            check (leftMonitor.Contains bounds) "Pointer placement clipped the wheel or its tabs"
            let center = Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2)
            match anchor with
            | None -> check (center=Point(-1280,690)) "Keyboard wheel moved away from screen center"
            | Some point when cards -> check (bounds.Left=leftMonitor.Left && bounds.Bottom=leftMonitor.Bottom) "Cards missed the nearest corner"
            | Some point when point.X= -1 -> check (bounds.Right=0 && bounds.Top=0) "Arc missed the nearest corner"
            | Some point -> check (center=point) "Mouse wheel did not open around the pointer"
            action.switchPrev()
            check (popup.Bounds=bounds) "Cycling moved the wheel away from its opening position"
        finally action.switchEnd(true)
    let cardWheel = TaskSwitchWheelView(windows,groupWindows=members,cards=true,workArea=leftMonitor,pointerPosition=(fun () -> Point(-20000,-20000)))
    let cardAction = TaskSwitchAction(windows,"Wheel",view=cardWheel,activate=ignore,groupWindows=members)
    try
        let host = (cardWheel :> ITaskSwitchView).inputControl
        let layout = cardWheel.Layout
        let bounds = cardWheel.Fan.[1].card.Value
        let at x y = Point(layout.width/2+int(round(float x*layout.scale)),layout.size/2+int(round(float y*layout.scale)))
        let move (point:Point) =
            let args = MouseEventArgs(MouseButtons.None,0,point.X,point.Y,0)
            typeof<Control>.GetMethod("OnMouseMove",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance).Invoke(host,[|box args|]) |> ignore
        let outside = at (bounds.Right+3.f) (bounds.Top+26.f)
        check (cardWheel.HitAt(outside).IsNone) "Unhovered card was already lifted"
        move (at (bounds.Left+40.f) (bounds.Top+26.f))
        let wait = Diagnostics.Stopwatch.StartNew()
        while wait.ElapsedMilliseconds<200L do
            Application.DoEvents()
            Threading.Thread.Sleep(8)
        check (cardWheel.HitAt(outside)=Some(SwitchWheel.Member 1)) "Hover did not lift a card from the inner layer"
        move (at (bounds.Left+40.f) (bounds.Bottom+1.f))
        check (cardAction.selectedHwnd=third.Handle) "Card selection flickered at the gap edge"
        move (at 0.f 0.f)
        check (cardAction.toggleGroup(target=true) && cardAction.selectedHwnd=front.Handle) "Cards lost the active tab"
        for expected in [third;other;front] do
            cardAction.switchPrev()
            check (cardAction.selectedHwnd=expected.Handle) "Card selection skipped a tab"
    finally cardAction.switchEnd(true)
    let resumedWheel = TaskSwitchWheelView(windows,groupWindows=members,workArea=leftMonitor)
    let scopeChanges = ResizeArray<bool>()
    let resumed = TaskSwitchAction(windows,"Wheel",view=resumedWheel,activate=ignore,groupWindows=members,
                                   origin=front.Handle,startInGroup=true,scopeChanged=scopeChanges.Add)
    try
        check (leftMonitor.Contains((resumedWheel :> ITaskSwitchView).inputControl.Bounds)) "The wheel left its captured monitor"
        check (not resumedWheel.InFan && resumedWheel.Layout.count=windows.length && resumedWheel.Fan.Length=3 &&
               resumed.selectedHwnd=front.Handle) "A remembered group took focus away from the application ring"
        check (resumed.toggleGroup(target=true) && resumedWheel.InFan && resumed.toggleGroup() &&
               resumed.toggleGroup(target=true)) "The wheel could not change layers within one session"
        check (scopeChanges.Count=0) "Wheel navigation changed the other switcher styles' remembered scope"
    finally resumed.switchEnd(true)
    // Release before the first MouseMove or timer tick, without moving the real pointer.
    let mutable cursor = Point(-20000,-20000)
    let fastWheel = TaskSwitchWheelView(windows,groupWindows=members,pointerPosition=(fun () -> cursor))
    let fastView = fastWheel :> ITaskSwitchView
    let mutable committed = false
    let fast = TaskSwitchAction(windows,"Wheel",view=fastWheel,activate=(fun _ -> committed <- true))
    try
        let slot = fastWheel.Layout.slots.[1]
        cursor <- fastView.inputControl.PointToScreen(SwitchWheel.point fastWheel.Layout slot.angle fastWheel.Layout.radius)
        fast.releaseAlt()
        check (not committed && fast.browsingWithoutAlt && fastView.inputControl.Visible)
              "Alt release before the first mouse event dismissed the wheel"
    finally fast.switchEnd(true)
    let runWheel shortcuts translucent checkAction =
        let wheel = TaskSwitchWheelView(windows,groupWindows=members,?translucent=translucent,pointerPosition=(fun () -> Point(-20000,-20000)))
        let view = wheel :> ITaskSwitchView
        let activated = ResizeArray<IntPtr>()
        let activate hwnd =
            check view.inputControl.IsDisposed "Wheel activated before closing"
            activated.Add hwnd
        let action = TaskSwitchAction(windows,"Wheel",view=view,activate=activate,groupWindows=members,shortcutsEnabled=shortcuts,
                                      groupMembers=set [front.Handle;other.Handle;third.Handle],
                                      search=(fun () ->
                                          let search = TabSearch.switcherResults [
                                              TabSearch.create third.Handle "Third tab" "Third tab" "Test"
                                              TabSearch.create other.Handle "Other" "Other" "Test"]
                                          let file = {window=item third; title="CLAUDE.md"; highlights=[]}
                                          let app = {window=item first; title="Claude"; highlights=[]}
                                          function
                                          | "claud" -> [file;app]
                                          | "claude" -> [app;file]
                                          | query -> search query))
        try
            check (action.selectedHwnd=front.Handle && wheel.Fan.Length=3) "First paint omitted the selected group's fan"
            let point index =
                let tile = wheel.Fan.[index]
                SwitchWheel.point wheel.Layout tile.angle ((tile.inner+tile.outer)/2.0)
            let host = view.inputControl
            let native (point:Point) =
                let screen = host.PointToScreen point
                WinUserApi.WindowFromPoint(Pt(screen.X,screen.Y).POINT)
            check (native (point 0)=host.Handle && native Point.Empty<>host.Handle)
                  "The layered wheel did not receive input over its fan or intercepted a transparent corner"
            let send event (p:Point) =
                let args = MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,(if event="OnMouseWheel" then -120 else 0))
                typeof<Control>.GetMethod(event,Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance).Invoke(view.inputControl,[|box args|]) |> ignore
            checkAction action wheel activated point send
        finally action.switchEnd(true)
    let run shortcuts = runWheel shortcuts None
    let settle() =
        let watch = Diagnostics.Stopwatch.StartNew()
        while watch.ElapsedMilliseconds<300L do
            Application.DoEvents()
            Threading.Thread.Sleep(8)
    run true (fun action wheel activated point _ ->
        let host = (wheel :> ITaskSwitchView).inputControl
        let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
        let menu() = typeof<TaskSwitchWheelView>.GetProperty("CloseMenu",flags).GetValue(wheel) :?> ThemedContextMenu option
        let right (p:Point) =
            let args = MouseEventArgs(MouseButtons.Right,1,p.X,p.Y,0)
            for event in ["OnMouseDown";"OnMouseClick"] do
                typeof<Control>.GetMethod(event,flags).Invoke(host,[|box args|]) |> ignore
        let icon i = SwitchWheel.point wheel.Layout wheel.Layout.slots.[i].angle wheel.Layout.radius
        right Point.Empty
        check (menu().IsNone) "A blank wheel area offered a close command"
        right (icon 1)
        action.releaseAlt()
        let groupMenu = (menu()).Value
        check (groupMenu.Visible && groupMenu.Items.[0].Text.Contains(tr Strings.TabMenu.closeAll) &&
               groupMenu.Items.[0].Text.Contains("(3)")) "The group menu lost its scope or closed on Alt release"
        groupMenu.Close()
        settle()
        right (icon 2)
        let single = (menu()).Value
        check (single.Items.[0].Text=tr Strings.Commands.closeWindow.caption) "A single window offered to close a group"
        single.Close()
        settle()
        let mutable requested = false
        let cancel = FormClosingEventHandler(fun _ e -> requested <- true; e.Cancel <- true)
        other.FormClosing.AddHandler cancel
        try
            right (point 0)
            let tab = (menu()).Value
            check (tab.Items.[0].Text=tr Strings.Settings.closeTab.caption) "Outer menu offered to close the group"
            tab.Items.[0].PerformClick()
            if tab.Visible then tab.Close()
            settle()
            check (requested && activated.Count=0 && host.Visible && wheel.Fan.Length=3)
                  "A cancelled close removed a tab or dismissed the wheel"
        finally other.FormClosing.RemoveHandler cancel)
    // Menu clicks finish on a later UI turn. A focus change during that handoff
    // must not tear down the wheel before it posts SC_CLOSE.
    do
        use single = window "Single window"
        single.Show()
        let items = List2([item first;item single;item last])
        let wheel = TaskSwitchWheelView(items,pointerPosition=(fun () -> Point(-20000,-20000)))
        let host = (wheel :> ITaskSwitchView).inputControl
        let action = TaskSwitchAction(items,"Wheel",view=wheel,activate=(fun _ -> failwith "Menu click activated an icon"))
        try
            let bounds = host.Bounds
            let flags = Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public
            let p = SwitchWheel.point wheel.Layout wheel.Layout.slots.[1].angle wheel.Layout.radius
            let args = MouseEventArgs(MouseButtons.Right,1,p.X,p.Y,0)
            typeof<Control>.GetMethod("OnMouseClick",flags).Invoke(host,[|box args|]) |> ignore
            let menu = (wheel.GetType().GetProperty("CloseMenu",flags).GetValue(wheel) :?> ThemedContextMenu option).Value
            action.releaseAlt()
            let r = menu.Items.[0].Bounds
            let pt = nativeint ((r.Left+r.Width/2) ||| ((r.Top+r.Height/2) <<< 16))
            let send message state = WinUserApi.SendMessage(menu.Handle,message,state,pt) |> ignore
            send WindowMessages.WM_MOUSEMOVE 0n
            send WindowMessages.WM_LBUTTONDOWN 1n
            send WindowMessages.WM_LBUTTONUP 0n
            check (not menu.Visible) "The native menu click did not dismiss the menu"
            typeof<Form>.GetMethod("OnDeactivate",flags).Invoke(host,[|box EventArgs.Empty|]) |> ignore
            settle()
            check single.IsDisposed "The inner ring close command was dropped during menu dismissal"
            check (host.Visible && host.Bounds=bounds && wheel.Layout.count=2 && action.selectedHwnd=last.Handle)
                  "Closing a standalone window dismissed the wheel or left a stale icon"
        finally action.switchEnd(true)
    let closeAt (wheel:TaskSwitchWheelView) (p:Point) =
        let host = (wheel :> ITaskSwitchView).inputControl
        let flags = Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public
        let args = MouseEventArgs(MouseButtons.Right,1,p.X,p.Y,0)
        typeof<Control>.GetMethod("OnMouseClick",flags).Invoke(host,[|box args|]) |> ignore
        let menu = (wheel.GetType().GetProperty("CloseMenu",flags).GetValue(wheel) :?> ThemedContextMenu option).Value
        menu.Items.[0].PerformClick()
        if menu.Visible then menu.Close()
        settle()
    for cards in [false;true] do
        use a = window "Alpha"
        use b = window "Beta"
        use c = window "Gamma"
        let children = [item a;item b;item c]
        let load _ = children
        let group = List2([item first;TaskWindowItem(a.Handle,Some(GroupOfApps []));item last])
        let wheel = TaskSwitchWheelView(group,groupWindows=load,cards=cards,pointerPosition=(fun () -> Point(-20000,-20000)))
        let host = (wheel :> ITaskSwitchView).inputControl
        let search() _ = children |> List.map(fun item -> {window=item;title="Test";highlights=[]})
        let action = TaskSwitchAction(group,"Wheel",view=wheel,activate=(fun _ -> failwith "Closing activated a window"),
                                      groupWindows=load,search=search)
        try
            let closeFirst() =
                let tile = wheel.Fan.[0]
                let p =
                    match tile.card with
                    | None -> SwitchWheel.point wheel.Layout tile.angle ((tile.inner+tile.outer)/2.0)
                    | Some box ->
                        Point(wheel.Layout.width/2+int(float(box.Left+box.Width/2.f)*wheel.Layout.scale),
                              wheel.Layout.size/2+int(float(box.Top+box.Height/2.f)*wheel.Layout.scale))
                closeAt wheel p
            let bounds = host.Bounds
            if cards then
                action.enterSearch()
                settle()
                let rec editor (control:Control) =
                    if control :? TextBox then Some control else control.Controls |> Seq.cast<Control> |> Seq.tryPick editor
                (editor host).Value.Text <- "Test"
            else check (action.toggleGroup(target=true)) "Could not enter group for repeated close"
            settle()
            closeFirst()
            check (a.IsDisposed && host.Visible && bounds=host.Bounds && wheel.Fan.Length=2 && action.selectedHwnd=b.Handle)
                  "Closing the group representative lost the wheel or its remaining tabs"
            closeFirst()
            check (b.IsDisposed && host.Visible && action.selectedHwnd=c.Handle && not c.IsDisposed)
                  "Second close did not leave the surviving window selected"
            if cards then action.toggleSearch(); settle()
            check (wheel.Fan.Length=0 && wheel.Layout.count=3 && action.selectedHwnd=c.Handle)
                  "Returning to apps revived a closed tab"
        finally action.switchEnd(true)
    for cards in [false;true] do
        use a = window "A"
        use b = window "B"
        use c = window "C"
        use d = window "D"
        use e = window "E"
        use pinned = window "Pinned"
        use refused = window "Refused"
        refused.FormClosing.Add(fun args -> args.Cancel <- true)
        PinnedTabs.set pinned.Handle true
        let sets = [[item a;item b];[item c;item d];[item e;item pinned;item refused]]
        let load h = sets |> List.find (List.contains (TaskWindowItem(h,None)))
        let grouped (f:Form) = TaskWindowItem(f.Handle,Some(GroupOfApps []))
        let items = List2([item first;grouped a;grouped c;grouped e])
        let wheel = TaskSwitchWheelView(items,groupWindows=load,cards=cards,pointerPosition=(fun () -> Point(-20000,-20000)))
        let host = (wheel :> ITaskSwitchView).inputControl
        let action = TaskSwitchAction(items,"Wheel",view=wheel,groupWindows=load,activate=(fun _ -> failwith "Closing activated a group"))
        try
            let bounds = host.Bounds
            let closeGroup() =
                let layout = wheel.Layout
                closeAt wheel (SwitchWheel.point layout layout.slots.[1].angle layout.radius)
                check (host.Visible && host.Bounds=bounds && action.browsingWithoutAlt) "Group close moved or dismissed the wheel"
            if cards then check (action.toggleGroup(target=true)) "Failed to enter group before closing"
            closeGroup()
            check (a.IsDisposed && b.IsDisposed && wheel.Layout.count=3 && action.selectedHwnd=c.Handle) "First close lost the next group"
            closeGroup()
            check (c.IsDisposed && d.IsDisposed && wheel.Layout.count=2 && action.selectedHwnd=e.Handle) "Could not close a second group"
            closeGroup()
            check (e.IsDisposed && not pinned.IsDisposed && not refused.IsDisposed && wheel.Fan.Length=2 &&
                   action.selectedHwnd=pinned.Handle) "Group close lost pinned or surviving tabs"
        finally
            action.switchEnd(true)
            if not pinned.IsDisposed then PinnedTabs.set pinned.Handle false
    run true (fun action wheel activated _ send ->
        let move i =
            let slot = wheel.Layout.slots.[i]
            send "OnMouseMove" (SwitchWheel.point wheel.Layout slot.angle wheel.Layout.radius)
        check (action.toggleGroup(target=true)) "Could not focus the tab layer"
        for index,hwnd in [2,last.Handle;0,first.Handle;1,front.Handle;0,first.Handle] do
            move index
            if index=1 && SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
                let tile = wheel.Fan.[1]
                let tip = SwitchWheel.point wheel.Layout tile.angle (tile.outer-12.0)
                check (wheel.HitAt tip=None) "Hover exposed the entire fan before it expanded"
            settle()
            check (not wheel.InFan && action.selectedHwnd=hwnd) "Hovering stopped following the application ring"
            if index=1 then
                let tile = wheel.Fan.[1]
                let tip = SwitchWheel.point wheel.Layout tile.angle (tile.outer-12.0)
                check (wheel.HitAt tip=Some(SwitchWheel.Member 1)) "Hover did not finish expanding the fan"
            use image = wheel.Render()
            for slot in wheel.Layout.slots do
                let p = SwitchWheel.point wheel.Layout slot.angle (wheel.Layout.radius+32.0)
                let palette = SettingsColors.current()
                let expected = if slot.index=index then palette.accent else palette.surface
                check (sameColor expected (image.GetPixel(p.X,p.Y))) "Hover did not move the application highlight"
        action.switchPrev()
        action.switchPrev()
        action.switchNext()
        settle()
        check (action.selectedHwnd=front.Handle && wheel.Fan.Length=3) "Rapid Tab left the wrong fan open"
        action.releaseAlt()
        check (action.browsingWithoutAlt && activated.Count=0) "Moving over an app did not hold the wheel open"
        action.switchEnd(false)
        check (List.ofSeq activated=[front.Handle]) "A retiring fan changed the activation target")
    let pixel (wheel:TaskSwitchWheelView) (frame:Bitmap) angle radius =
        let p = SwitchWheel.point wheel.Layout angle radius
        frame.GetPixel(p.X,p.Y)
    let crossToThird (wheel:TaskSwitchWheelView) (point:int -> Point) send =
        let slot = wheel.Layout.slots.[1]
        let start = SwitchWheel.point wheel.Layout slot.angle wheel.Layout.radius
        let finish = point 2
        let part a b = a+(b-a)*65/100
        let crossing = Point(part start.X finish.X,part start.Y finish.Y)
        check (wheel.HitAt crossing=None) "The path to a tab crossed a blank but clickable area"
        send "OnMouseMove" start
        send "OnMouseMove" crossing
        check (wheel.Fan.Length=3) "Moving diagonally toward a tab dismissed its fan"
    run true (fun action wheel activated point send ->
        use frame = wheel.Render()
        check (frame.GetPixel(0,0).A=0uy && frame.GetPixel(frame.Width/2,frame.Height/2).A>180uy) "Wheel did not have a transparent surround and a readable hub"
        let p = SettingsColors.current()
        let color = pixel wheel frame
        let active = wheel.Fan.[1]
        check (sameColor p.surface (color 0.0 (wheel.Layout.radius+44.0)) &&
               sameColor p.accent (color 0.0 (wheel.Layout.radius+33.0)))
              "The focused app lost its accent"
        if not SystemInformation.HighContrast then
            let preview = color active.angle (active.inner+12.0)
            check (not (sameColor preview p.surface) &&
                   TextContrast.ratio p.text preview >= TextContrast.minimum &&
                   TextContrast.ratio p.text preview > TextContrast.ratio p.text (SwitchWheel.previewColor p))
                  "The preview tab should be tinted but easier to read than the icon highlight"
        let middle = (active.inner+active.outer)/2.0
        let edge = active.angle-active.sweep/2.0
        for angle,radius in [edge,middle; active.angle,active.inner-2.5; edge+3.0/active.outer,active.outer-1.0] do
            check ((color angle radius).A<150uy && (wheel.HitAt (SwitchWheel.point wheel.Layout angle radius)).IsNone)
                  "The space between rounded tabs or the ring was filled or clickable"
        send "OnMouseMove" (point 0)
        check (action.selectedHwnd=other.Handle) "A same-title fan selection used the group front"
        use hovered = wheel.Render()
        let target = wheel.Fan.[0]
        check (sameColor p.accent (pixel wheel hovered target.angle (target.inner+12.0))) "Hover did not emphasize the pointed tab"
        let seam = SwitchWheel.point wheel.Layout edge middle
        send "OnMouseMove" seam
        check (action.selectedHwnd=other.Handle && (wheel.HitAt seam).IsNone) "Crossing a gap cleared hover or made it clickable"
        send "OnMouseMove" (point 1)
        check (action.selectedHwnd=front.Handle) "Hover did not resume on the adjacent tab"
        send "OnMouseMove" seam
        check (action.selectedHwnd=front.Handle) "Crossing the gap backwards lost hover"
        send "OnMouseMove" (point 0)
        send "OnMouseMove" (SwitchWheel.point wheel.Layout (target.angle-target.sweep/2.0) middle)
        check (action.selectedHwnd=front.Handle) "Hover stuck beyond the open end of the fan"
        action.switchPrev()
        check (action.selectedHwnd=last.Handle && wheel.Fan.Length=0) "Tab retained a stale selection from a fan"
        action.switchNext()
        check (action.toggleGroup(target=true) && wheel.InFan && wheel.Fan.Length=3) "Group scope lost the selected group's tabs"
        check (action.toggleGroup() && not wheel.InFan && wheel.Fan.Length=3) "Leaving group scope lost the fan"
        check (action.enterHints "123" && wheel.Fan.Length=0) "The fan covered shortcut hints"
        action.hintKey(int Keys.Escape) |> ignore
        crossToThird wheel point send
        send "OnMouseMove" (point 2)
        action.releaseAlt()
        check (action.browsingWithoutAlt && activated.Count=0) "Pointer movement did not hold the wheel open"
        send "OnMouseClick" (point 2)
        check (List.ofSeq activated=[third.Handle]) "Click did not activate the hovered member")
    run false (fun action wheel activated point send ->
        crossToThird wheel point send
        action.releaseAlt()
        check (List.ofSeq activated=[front.Handle]) "Crossing blank space selected a neighbouring icon on Alt release")
    run true (fun action wheel activated _ send ->
        let layout = wheel.Layout
        let slot = layout.slots.[2]
        let center = SwitchWheel.point layout slot.angle layout.radius
        let beside offset = Point(center.X+int(offset*layout.scale),center.Y)
        check (wheel.HitAt (beside 40.0)=None) "Blank space beside an icon was clickable"
        send "OnMouseClick" (beside 40.0)
        check (activated.Count=0) "Clicking blank space activated a window"
        send "OnMouseMove" (beside 40.0)
        settle()
        check (action.selectedHwnd=front.Handle && wheel.Fan.Length=3) "Icon padding triggered a hover switch"
        check (wheel.HitAt (beside 34.0)=Some(SwitchWheel.Icon 2)) "Unselected icon missed its highlight padding"
        let corner = Point((beside 35.0).X,center.Y+int(35.0*layout.scale))
        check (wheel.HitAt corner=None) "The empty corner outside the rounded highlight was clickable"
        send "OnMouseMove" (beside 34.0)
        settle()
        check (action.selectedHwnd=last.Handle && activated.Count=0) "Moving onto the icon did not select it"
        let edge = beside 34.0
        check (wheel.HitAt edge=Some(SwitchWheel.Icon 2)) "The highlighted padding was not clickable"
        send "OnMouseClick" edge
        check (List.ofSeq activated=[last.Handle]) "Clicking the highlight missed the selected app")
    run false (fun action _ activated point send ->
        send "OnMouseClick" (point 0)
        action.releaseAlt()
        check (List.ofSeq activated=[other.Handle]) "Clicking a member with switcher shortcuts off did not select it exactly once")
    runWheel false (Some true) (fun action wheel activated _ _ ->
        use frame = wheel.Render()
        let background = pixel wheel frame 0.0 (wheel.Layout.radius+44.0)
        check (background.A=255uy) "The glass wheel leaked sharp desktop pixels"
        if not SystemInformation.HighContrast then
            let selected = pixel wheel frame 0.0 (wheel.Layout.radius+33.0)
            // An accent can share the surface's red channel and still stand out.
            let over desktop (c:Color) =
                let luma = (213*int c.R+715*int c.G+72*int c.B)/1000
                (luma*int c.A+desktop*(255-int c.A))/255
            for desktop in [0;255] do
                check (abs (over desktop background-over desktop selected)>15)
                      (sprintf "The glass wheel lost its highlight over %d: %A on %A" desktop selected background)
        check (action.moveArrow Keys.Up && wheel.InFan && action.selectedHwnd=front.Handle) "Up did not enter the highlighted group with shortcuts off"
        check (action.moveArrow Keys.Up && wheel.InFan && action.selectedHwnd=front.Handle) "Repeated Up left the group"
        check (action.moveArrow Keys.Left && action.selectedHwnd=other.Handle) "Left did not select the previous tab"
        check (action.moveArrow Keys.Left && action.selectedHwnd=third.Handle) "Left did not wrap within the group"
        check (action.moveArrow Keys.Right && action.selectedHwnd=other.Handle) "Right did not wrap within the group"
        action.releaseAlt()
        check (List.ofSeq activated=[other.Handle]) "Alt release did not commit the tab selected by the arrows")
    run true (fun action wheel activated point send ->
        send "OnMouseMove" (point 1)
        send "OnMouseWheel" (point 1)
        check (action.selectedHwnd=third.Handle) "Scrolling over a tab left the selected group"
        let start = point 1
        for offset in [1;2;10] do
            send "OnMouseMove" (Point(start.X+offset,start.Y))
            check (action.selectedHwnd=third.Handle) "Pointer drift reclaimed the tab under the wheel"
        send "OnMouseMove" (point 0)
        check (action.selectedHwnd=other.Handle) "Moving to a different tab did not resume hover"
        send "OnMouseMove" start
        check (action.selectedHwnd=front.Handle) "Returning to the original tab left hover locked"
        check (action.moveArrow Keys.Right && action.selectedHwnd=last.Handle && wheel.Fan.Length=0) "Right did not leave a tab selection"
        check (action.moveArrow Keys.Right && action.selectedHwnd<>last.Handle) "Right stalled at the last app"
        check (action.moveArrow Keys.Left && action.selectedHwnd=last.Handle) "Left did not wrap to the last app"
        check (action.moveArrow Keys.Up && not wheel.InFan && action.selectedHwnd=last.Handle) "Up on a single window moved the selection"
        check (action.moveArrow Keys.Left && action.moveArrow Keys.Up && wheel.InFan) "Up did not enter the selected application's group"
        action.switchPrev()
        check (action.selectedHwnd=third.Handle) "Tab left the group entered with Up"
        check (action.moveArrow Keys.Down && not wheel.InFan && action.selectedHwnd=front.Handle) "Down did not restore the selected app"
        check (action.moveArrow Keys.Down && action.selectedHwnd=front.Handle) "Repeated Down moved the app selection"
        action.switchEnd(true)
        check (activated.Count=0) "Cancel after a tab choice activated a window")
    run true (fun action wheel activated point send ->
        check (action.toggleGroup(target=true)) "Could not focus the outer ring for scrolling"
        let start = point 1
        send "OnMouseMove" start
        send "OnMouseWheel" start
        send "OnMouseMove" (Point(start.X+1,start.Y))
        check (action.selectedHwnd=third.Handle) "A small movement undid scrolling in the focused outer ring"
        send "OnMouseWheel" start
        send "OnMouseMove" (Point(start.X+9,start.Y))
        check (action.selectedHwnd=other.Handle) "Repeated scrolling lost the wrapped tab"
        send "OnMouseClick" start
        check (List.ofSeq activated=[front.Handle]) "The scroll guard blocked an explicit click")
    run true (fun action wheel _ point _ ->
        let host = (wheel :> ITaskSwitchView).inputControl
        let p = host.PointToScreen(point 0)
        let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic
        let hook = wheel.GetType().GetField("mouseProc",flags).GetValue(wheel) :?> HOOKPROC
        let data = MSLLHOOKSTRUCT(pt=POINT(p.X,p.Y),mouseData=(-120 <<< 16))
        let mem = Runtime.InteropServices.Marshal.AllocHGlobal(Runtime.InteropServices.Marshal.SizeOf(data))
        try
            Runtime.InteropServices.Marshal.StructureToPtr(data,mem,false)
            check (hook.Invoke(0,nativeint WindowMessages.WM_MOUSEWHEEL,mem)=1) "Inactive wheel leaked a notch"
            Application.DoEvents()
            check (action.selectedHwnd=third.Handle) "A captured wheel notch was lost or applied twice"
        finally Runtime.InteropServices.Marshal.FreeHGlobal mem)
    use keyboard = OS().registerKeyboardLLHook(fun _ -> None)
    let tap (keys:SwitchShortcutKeys) (key:Keys) =
        KeyboardHooks.synchronize(fun () ->
            let press = keys.Handle(WindowMessages.WM_SYSKEYDOWN,int key,LlKeyboardHookFlags.LLKHF_ALTDOWN)
            let release = keys.Handle(WindowMessages.WM_SYSKEYUP,int key,LlKeyboardHookFlags.LLKHF_UP)
            check (press=release) (sprintf "The wheel split the press and release of %A" key)
            press.IsSome)
    run true (fun action wheel activated _ _ ->
        use queue = new SwitchInputQueue()
        let keys = SwitchShortcutKeys(action,(fun () -> "123"),queue)
        let bounds() = (wheel :> ITaskSwitchView).inputControl.Bounds
        let geometry() = wheel.Layout,wheel.Fan,bounds()
        let before = geometry()
        use original = wheel.Render()
        check (not (tap keys Keys.T || tap keys Keys.Oemtilde)) "The wheel still intercepted the old group shortcuts"
        check (tap keys Keys.A) "The wheel passed the selected group shortcut"
        Application.DoEvents()
        check (wheel.InFan && geometry()=before && action.selectedHwnd=front.Handle) "A replaced or moved the application ring"
        use nested = wheel.Render()
        let active = wheel.Fan.[1]
        let fill frame = pixel wheel frame active.angle (active.inner+12.0)
        let lifted = SwitchWheel.liftTabs wheel.Fan 1 -1 1.f 1.f
        check (lifted.[1].inner-active.inner=9.0 && lifted.[1].outer-active.outer=9.0 && lifted.[0]=wheel.Fan.[0])
              "Focusing the tab layer did not raise just the selected tab"
        if not SystemInformation.HighContrast then
            check (sameColor (SettingsColors.current()).accent (fill nested) && not (sameColor (fill original) (fill nested)))
                  "Focusing the outer layer did not strengthen the theme tint"
            check (sameColor (SwitchWheel.previewColor (SettingsColors.current())) (pixel wheel nested 0.0 (wheel.Layout.radius+30.0)))
                  "The app did not soften when the tab layer took focus"
        action.switchPrev()
        check (action.selectedHwnd=third.Handle && geometry()=before) "Tab moved the ring or left the group after A"
        action.switchPrev()
        check (action.selectedHwnd=other.Handle) "Tab did not wrap inside the group"
        action.switchNext()
        check (action.selectedHwnd=third.Handle) "Shift+Tab did not wrap inside the group"
        check (tap keys Keys.A) "The wheel passed A inside the selected group"
        Application.DoEvents()
        check (not wheel.InFan && geometry()=before && action.selectedHwnd=front.Handle) "A did not restore the application ring"
        action.switchPrev()
        check (not (tap keys Keys.A)) "A was intercepted for an ungrouped window"
        action.releaseAlt()
        check (List.ofSeq activated=[last.Handle]) "Returning from the group changed the order of Alt+Tab")
    run true (fun action wheel activated _ _ ->
        use queue = new SwitchInputQueue()
        let keys = SwitchShortcutKeys(action,(fun () -> "123"),queue)
        check (tap keys Keys.A && tap keys Keys.A && tap keys Keys.A) "Rapid A presses escaped the wheel"
        Application.DoEvents()
        check wheel.InFan "Rapid A presses left the wheel on the wrong layer"
        action.switchPrev()
        action.releaseAlt()
        check (List.ofSeq activated=[third.Handle]) "Alt release during the transition missed the tab")
    run true (fun action wheel activated _ _ ->
        let before = wheel.Layout,wheel.Fan
        check (action.toggleGroup(target=true)) "Could not enter the outer tabs"
        action.switchNext()
        check (action.enterHints "123" && wheel.InFan && (wheel.Layout,wheel.Fan)=before) "Tab hints hid the active ring"
        action.hintKey(int Keys.Escape) |> ignore
        action.toggleSearch()
        Application.DoEvents()
        check (wheel.InFan && (wheel.Layout,wheel.Fan)=before && action.selectedHwnd=other.Handle)
              "Opening search moved the ring or hid the active outer tabs"
        action.toggleSearch()
        Application.DoEvents()
        check (wheel.InFan && (wheel.Layout,wheel.Fan)=before && action.selectedHwnd=other.Handle) "Leaving search lost the active ring or tab"
        action.switchEnd(true)
        check (activated.Count=0) "Cancelling the outer tabs activated a window")
    run true (fun action wheel activated point send ->
        send "OnMouseMove" (point 0)
        check (action.toggleGroup(target=true) && action.selectedHwnd=other.Handle) "A discarded the tab already under the pointer"
        let slot = wheel.Layout.slots.[2]
        send "OnMouseMove" (SwitchWheel.point wheel.Layout slot.angle wheel.Layout.radius)
        check (wheel.InFan && action.selectedHwnd=other.Handle) "Crossing the application ring displaced the active outer tab"
        check (action.enterHints "123" && action.hintKey(int Keys.D3)) "Outer tab hints did not accept a choice"
        check (List.ofSeq activated=[third.Handle]) "A tab hint targeted the inner application ring")
    run true (fun action _ activated _ _ ->
        use queue = new SwitchInputQueue()
        let keys = SwitchShortcutKeys(action,(fun () -> "ABC"),queue)
        check (tap keys Keys.F && tap keys Keys.A) "A hint was lost before the wheel drew its labels"
        Application.DoEvents()
        check (List.ofSeq activated=[first.Handle]) "A entered a group instead of picking the window labelled A")
    run true (fun action _ activated _ send ->
        send "OnMouseMove" Point.Empty
        action.releaseAlt()
        check (List.ofSeq activated=[front.Handle]) "Movement outside the ring held the wheel open")
    for outside in [Point.Empty; Point(-40,-40)] do
        run true (fun action wheel activated point send ->
            let host = (wheel :> ITaskSwitchView).inputControl
            let post = wheel.GetType().GetMethod("PostPress",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public)
            let press p = post.Invoke(wheel,[|box (host.PointToScreen p)|]) |> ignore
            let center = Point(wheel.Layout.size/2,wheel.Layout.size/2)
            send "OnMouseClick" center
            action.releaseAlt()
            press center
            press (point 0)
            let icon = wheel.Layout.slots.[1]
            press (SwitchWheel.point wheel.Layout icon.angle wheel.Layout.radius)
            Application.DoEvents()
            check (host.Visible && activated.Count=0) "A press inside the wheel cancelled browsing"
            press outside
            check (host.Visible) "Outside press dismissed the popup inside the hook"
            Application.DoEvents()
            check (host.IsDisposed && activated.Count=0) "An outside press failed to cancel mouse mode")
    run true (fun action wheel activated point send ->
        use queue = new SwitchInputQueue()
        let keys = SwitchShortcutKeys(action,(fun () -> "ABC"),queue)
        check (tap keys Keys.Space) "Space passed through to the window menu"
        Application.DoEvents()
        action.releaseAlt()
        check (action.browsingWithoutAlt && activated.Count=0) "Space failed to keep the switcher open"
        send "OnMouseClick" (point 2)
        check (List.ofSeq activated=[third.Handle]) "Mouse mode did not commit the clicked tab")
    run true (fun action wheel activated _ send ->
        send "OnMouseClick" (Point(wheel.Layout.size/2,wheel.Layout.size/2))
        action.releaseAlt()
        check (action.browsingWithoutAlt && activated.Count=0) "Clicking the hub did not keep the wheel open"
        action.switchEnd(true))
    run true (fun action wheel activated _ send ->
        use queue = new SwitchInputQueue()
        let keys = SwitchShortcutKeys(action,(fun () -> "ABC"),queue)
        let before = wheel.Layout,wheel.Fan
        let bounds = (wheel :> ITaskSwitchView).inputControl.Bounds
        use beforeSearch = wheel.Render()
        let plainA() =
            KeyboardHooks.synchronize(fun () ->
                let down = keys.Handle(WindowMessages.WM_KEYDOWN,int Keys.A,0)
                let up = keys.Handle(WindowMessages.WM_KEYUP,int Keys.A,LlKeyboardHookFlags.LLKHF_UP)
                down.IsNone && up.IsNone)
        check (tap keys Keys.Q && plainA()) "The pending wheel search lost A to the group shortcut"
        Application.DoEvents()
        action.releaseAlt()
        settle()
        let host = (wheel :> ITaskSwitchView).inputControl
        check (host.Bounds=bounds && (wheel.Layout,wheel.Fan)=before) "Q moved the wheel or collapsed its tabs"
        use duringSearch = wheel.Render()
        // Compare the painted heading and title, not just the popup bounds.
        let cx,cy = host.Width/2,host.Height/2
        let half = int (wheel.Layout.hub*wheel.Layout.scale*0.65)
        let band = int (wheel.Layout.scale*19.0)
        for y in cy-band..cy+band do
            for x in cx-half..cx+half do
                check (sameColor (beforeSearch.GetPixel(x,y)) (duringSearch.GetPixel(x,y)))
                      "Opening search shifted the wheel heading or title"
        check (host.Visible && host.ContainsFocus && activated.Count=0) "Alt release dismissed wheel search or lost the editor"
        let noActivate() = WinUserApi.GetWindowLong(host.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt32() &&& WindowsExtendedStyles.WS_EX_NOACTIVATE<>0
        check (not(noActivate())) "The search editor was still hosted by a non-activating popup"
        check (plainA()) "The wheel intercepted A while searching"
        check (tap keys Keys.A) "Search passed Alt+A to the application"
        Application.DoEvents()
        check wheel.InFan "Alt+A failed to enter the outer ring during search"
        check (tap keys Keys.A) "Search passed the return shortcut"
        Application.DoEvents()
        check (not wheel.InFan) "Alt+A failed to leave the outer ring during search"
        let rec editor (c:Control) =
            if c :? TextBox then Some c else c.Controls |> Seq.cast<Control> |> Seq.tryPick editor
        let input = editor host |> Option.get
        if SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
            // Render() draws the settled state. Inspect the actual layered-window frames instead.
            let field = wheel.GetType().GetField("frame",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
            let tile = wheel.Fan.[1]
            let visible() =
                let frame = field.GetValue(wheel) :?> Bitmap
                let filled radius = (pixel wheel frame tile.angle radius).A>160uy
                filled (tile.inner+10.0),filled (tile.outer-15.0)
            let sample event =
                let slot = wheel.Layout.slots.[1]
                send event (SwitchWheel.point wheel.Layout slot.angle wheel.Layout.radius)
                let states = ResizeArray<_>()
                let clock = Diagnostics.Stopwatch.StartNew()
                while clock.ElapsedMilliseconds<310L do
                    states.Add(visible())
                    Application.DoEvents()
                    Threading.Thread.Sleep(5)
                states |> Seq.distinct |> Seq.toList
            let closing = sample "OnMouseWheel"
            let opening = sample "OnMouseMove"
            printfn "Search fan frames (near rim, tip): closing %A, opening %A" closing opening
            check (closing=[true,true;true,false;false,false] && opening=List.rev closing)
                  "Mouse navigation in search skipped the partial fan frames"
            check (input.Focused && action.selectedHwnd=front.Handle) "Mouse navigation lost the search editor or selection"
        check (host.Controls.[0].Bottom<=host.Height/2-SwitchWheel.searchInset wheel.Layout host.Controls.[0].Height)
              "The search box covered the centre heading"
        for c in "abz" do
            WinUserApi.SendMessage(input.Handle,WindowMessages.WM_CHAR,nativeint(int c),1n) |> ignore
            Application.DoEvents()
            check (host.Visible && input.Focused && activated.Count=0) "Typing into wheel search closed the switcher"
            check (host.Bounds=bounds && wheel.Layout.radius=(fst before).radius) "Filtering resized the wheel"
            if c<>'z' then check (action.selectedHwnd=third.Handle && wheel.Fan.Length=1) "Wheel search expanded non-matching tabs"
            else check (wheel.Fan.Length=0) "An empty search result kept unrelated tabs visible"
        check (input.Text="abz") "Wheel search lost typed characters"
        input.Text <- "ab"
        check (action.selectedHwnd=third.Handle) "Wheel search failed to recover from no results"
        input.Text <- ""
        check ((wheel.Layout,wheel.Fan)=before) "Clearing the query did not restore the original ring"
        let command keys =
            let methodInfo = host.GetType().GetMethod("ProcessCmdKey",Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
            let msg = Message.Create(host.Handle,WindowMessages.WM_KEYDOWN,IntPtr.Zero,IntPtr.Zero)
            check (methodInfo.Invoke(host,[|box msg; box keys|]) :?> bool) (sprintf "Popup ignored %A" keys)
            Application.DoEvents()
        // Keep the editor event independent of modifiers held on the interactive desktop.
        let arrow key =
            let handler = typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
            let args = KeyEventArgs(key)
            handler.Invoke(input,[|box args|]) |> ignore
            check args.SuppressKeyPress "The search editor did not handle an arrow key"
            Application.DoEvents()
        arrow Keys.Up
        arrow Keys.Up
        check (wheel.InFan && action.selectedHwnd=front.Handle)
              (sprintf "Repeated Up changed the search selection: outer=%b selected=%A expected=%A" wheel.InFan action.selectedHwnd front.Handle)
        arrow Keys.Left
        check (wheel.InFan && action.selectedHwnd=other.Handle) "Left did not navigate search tabs"
        arrow Keys.Right
        check (wheel.InFan && action.selectedHwnd=front.Handle) "Right left the search fan"
        arrow Keys.Down
        arrow Keys.Down
        check (not wheel.InFan && action.selectedHwnd=front.Handle) "Repeated Down moved to another search result"
        input.Text <- "ab"
        arrow Keys.Up
        check (wheel.InFan && wheel.Fan.Length=1 && action.selectedHwnd=third.Handle) "Up lost filtered tabs"
        arrow Keys.Down
        check (not wheel.InFan && input.Text="ab" && input.Focused) "Down lost the search query or editor"
        command (Keys.Alt ||| Keys.A)
        check (wheel.InFan && wheel.Fan.Length=1 && input.Text="ab" && input.Focused) "Alt+A lost filtered tabs or the editor"
        command Keys.Tab
        check (action.selectedHwnd=third.Handle) "Outer Tab escaped the filtered results"
        command (Keys.Alt ||| Keys.A)
        check (not wheel.InFan && input.Text="ab") "Returning to search cleared the query"
        input.Text <- ""
        let start = action.selectedHwnd
        command Keys.Tab
        check (action.selectedHwnd<>start && input.Focused) "Tab did not cycle search results in the editor"
        command (Keys.Shift ||| Keys.Tab)
        check (action.selectedHwnd=start) "Shift+Tab did not restore the previous search result"
        input.Text <- "ab"
        command (Keys.Alt ||| Keys.Q)
        Application.DoEvents()
        check (noActivate() && action.browsingWithoutAlt && input.IsDisposed) "Alt+Q did not leave a populated search"
        let restored = action.selectedHwnd
        command Keys.Tab
        check (action.selectedHwnd<>restored && activated.Count=0) "Tab failed in browse mode after search"
        action.enterSearch()
        settle()
        let next = editor host |> Option.get
        let original = action.selectedHwnd
        next.Text <- "ab"
        next.Text <- "claud"
        check (action.selectedHwnd=third.Handle && wheel.Fan.Length=1) "The file result lost its group"
        let angle = wheel.Fan.[0].angle
        next.Text <- "claude"
        check (wheel.Layout.count=2 && action.selectedHwnd=third.Handle && wheel.Fan.[0].angle<>angle)
              "The wheel ignored the new search ranking or lost the selected file"
        next.Text <- "Test"
        let result = action.selectedHwnd
        check (wheel.Layout.count=1 && wheel.Fan.Length=2) "Search duplicated a group or lost a matching tab"
        command (Keys.Alt ||| Keys.Tab)
        check (action.selectedHwnd=result) "Inner Alt+Tab cycled between members of one group"
        command (Keys.Alt ||| Keys.A)
        command (Keys.Alt ||| Keys.Tab)
        check (next.Text="Test" && action.selectedHwnd<>result && wheel.Fan.Length=2 && action.selectedHwnd<>front.Handle)
              "Outer Alt+Tab escaped filtered results"
        command (Keys.Alt ||| Keys.Shift ||| Keys.Tab)
        check (action.selectedHwnd=result && next.Text="Test") "Alt+Shift+Tab did not reverse within results"
        command (Keys.Alt ||| Keys.A)
        check (wheel.Layout.count=1 && wheel.Fan.Length=2) "Returning to the inner ring lost filtered tabs"
        next.Text <- "abz"
        command (Keys.Alt ||| Keys.Tab)
        action.releaseAlt()
        check (next.Text="abz" && wheel.Fan.Length=0 && host.Visible) "Alt+Tab left an empty search"
        command Keys.Escape
        check (next.IsDisposed && action.browsingWithoutAlt && action.selectedHwnd=original && host.Visible)
              "Esc did not restore the original selection"
        command Keys.Escape
        check (activated.Count=0 && host.IsDisposed) "Second Esc did not cancel browsing")
    run true (fun action wheel activated _ send ->
        let tile = wheel.Fan.[0]
        let radius = tile.outer-18.0
        let corner = SwitchWheel.point wheel.Layout (tile.angle-tile.sweep/2.0+19.0/radius) radius
        check (wheel.HitAt corner=Some(SwitchWheel.Member 0)) "The former close target did not select its tab"
        send "OnMouseDown" corner
        send "OnMouseClick" corner
        Application.DoEvents()
        action.releaseAlt()
        check (not other.IsDisposed && List.ofSeq activated=[other.Handle]) "A corner click closed a tab or selected the wrong one")

/// Drive the registered switcher callback, including the handoff after the first
/// paint. Calling switchPrev directly misses a second Tab escaping to Windows.
let checkSwitcherKeys (settings:Settings) =
    let window text =
        let form = new Form(Text=text,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000))
        form.Show()
        form
    use first = window "First window"
    use second = window "Second window"
    use third = window "Third window"
    let activated = ResizeArray<nativeint>()
    let desktop = { new ITaskSwitchDesktop with
                        member _.groups = List2()
                        member _.activate hwnd = activated.Add hwnd }
    let api = settings :> ISettings
    let previousReplacement = settings.settings.replaceAltTab
    api.setValue("replaceAltTab",box true)
    use switcher = new TaskSwitcher(settings,desktop,search=(fun _ -> fun _ -> []))
    // Production callbacks run without access to UI cells, even with shortcut hints disabled.
    let fromKeyboard action = KeyboardHooks.synchronize action
    let run style shortcuts injected cancel =
        api.setValue("switcherStyle",box style)
        api.setValue("switcherShortcuts",box shortcuts)
        Application.DoEvents()
        // A hidden desktop cannot always grant foreground activation to Form.Activate.
        WinUserApi.SetActiveWindow third.Handle
        let original = WinUserApi.GetActiveWindow()
        check (original=third.Handle) "The Alt+Tab fixture could not activate the original window"
        let items = switcher.windows.list |> List.map(fun (TaskWindowItem(hwnd,_)) -> hwnd)
        check (items.Length>=3) "The repeated Alt+Tab fixture needs three windows"
        let send msg (vk:Keys) flags =
            fromKeyboard(fun () -> switcher.Handle(msg,KBDLLHOOKSTRUCT(vkCode=int vk,flags=(flags ||| injected))))
        let alt,up = LlKeyboardHookFlags.LLKHF_ALTDOWN,LlKeyboardHookFlags.LLKHF_UP
        let tap vk =
            check (send WindowMessages.WM_SYSKEYDOWN vk alt=Some 1) (sprintf "Alt+%A press escaped to Windows" vk)
            check (send WindowMessages.WM_SYSKEYUP vk (alt ||| up)=Some 1) (sprintf "Alt+%A release escaped to Windows" vk)
            Application.DoEvents()
        let existing = Application.OpenForms |> Seq.cast<Form> |> List.ofSeq
        activated.Clear()
        tap Keys.Tab
        let popup =
            Application.OpenForms |> Seq.cast<Form>
            |> Seq.tryFind(fun f -> f.Visible && not (List.contains f existing))
            |> Option.defaultWith(fun () -> failwithf "First Tab did not open %s" style)
        let active = WinUserApi.GetActiveWindow()
        check (active=original) (sprintf "%s took focus on first Tab (%A -> %A, popup %A)" style original active popup.Handle)
        let styles = WinUserApi.GetWindowLong(popup.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt32()
        check (styles &&& WindowsExtendedStyles.WS_EX_TOPMOST<>0) (style+" lost its position above other windows")
        let mouse = WinUserApi.SendMessage(popup.Handle,WindowMessages.WM_MOUSEACTIVATE,IntPtr.Zero,IntPtr.Zero)
        check (mouse=nativeint MouseActivateReturnCodes.MA_NOACTIVATE) (style+" would take focus on click")
        let presses = 8
        for i in 2..presses do
            tap Keys.Tab
            check (popup.Visible && not popup.IsDisposed && activated.Count=0) (sprintf "%s exited on Tab %d" style i)
            check (WinUserApi.GetActiveWindow()=original) (sprintf "%s changed focus on Tab %d" style i)
        if cancel then tap Keys.Escape
        check (send WindowMessages.WM_SYSKEYUP Keys.LMenu up=None) "The switcher swallowed Alt-up"
        Application.DoEvents()
        check (popup.IsDisposed && List.ofSeq activated=(if cancel then [] else [items.[presses%items.Length]]))
              (style+" did not commit the selected window exactly once on Alt-up or Escape failed to cancel")
        check (send WindowMessages.WM_SYSKEYDOWN Keys.Escape alt=None && send WindowMessages.WM_SYSKEYUP Keys.Escape (alt ||| up)=None)
              "Alt+Esc outside the switcher was intercepted"
    for style in ["Icons";"List";"Magic";"Wheel"] do
        run style true 0 false
        run style true LlKeyboardHookFlags.LLKHF_INJECTED true
        run style false 0 false
        for enabled in [false;true] do
            api.setValue("switcherShortcuts",box enabled)
            activated.Clear()
            let mouse = switcher.OpenForMouse().Value
            try
                fromKeyboard(fun () -> switcher.Handle(WindowMessages.WM_SYSKEYUP,KBDLLHOOKSTRUCT(vkCode=int Keys.LMenu,flags=LlKeyboardHookFlags.LLKHF_UP))) |> ignore
                Application.DoEvents()
                check (mouse.browsingWithoutAlt && activated.Count=0) (style+" did not stay open for the mouse")
                check (obj.ReferenceEquals(mouse,switcher.OpenForMouse().Value)) (style+" reopened on repeated wheel ticks")
            finally mouse.switchEnd(true)
    // Exercise recovery without timing out a real keyboard hook.
    api.setValue("switcherShortcuts",box true)
    let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
    let current = typeof<TaskSwitcher>.GetField("switcherCell",flags).GetValue(switcher) :?> Cell<TaskSwitchAction option>
    let recover altHeld =
        fromKeyboard(fun () -> typeof<TaskSwitcher>.GetMethod("reset",flags).Invoke(switcher,[|box altHeld|])) |> ignore
    let reset() = recover false
    let key message vk flags =
        fromKeyboard(fun () -> switcher.Handle(message,KBDLLHOOKSTRUCT(vkCode=int vk,flags=flags))) |> ignore
        Application.DoEvents()
    let openSwitcher() =
        key WindowMessages.WM_SYSKEYDOWN Keys.Tab LlKeyboardHookFlags.LLKHF_ALTDOWN
        key WindowMessages.WM_SYSKEYUP Keys.Tab (LlKeyboardHookFlags.LLKHF_ALTDOWN ||| LlKeyboardHookFlags.LLKHF_UP)
        current.value.Value
    activated.Clear()
    // No message pumping between the first ordinary Alt-marked Tab and Q/F.
    let guarded vk =
        let send msg flags =
            fromKeyboard(fun () -> switcher.Handle(msg,KBDLLHOOKSTRUCT(vkCode=int vk,flags=flags)))
        let alt = LlKeyboardHookFlags.LLKHF_ALTDOWN
        check (send WindowMessages.WM_KEYDOWN alt=Some 1 &&
               send WindowMessages.WM_KEYUP (alt ||| LlKeyboardHookFlags.LLKHF_UP)=Some 1)
              (sprintf "Alt+%A leaked through the switcher" vk)
    guarded Keys.Tab
    fromKeyboard(fun () -> switcher.Handle(WindowMessages.WM_SYSKEYUP,KBDLLHOOKSTRUCT(vkCode=int Keys.LMenu,flags=LlKeyboardHookFlags.LLKHF_UP))) |> ignore
    check (current.value.IsNone && activated.Count=0) "A keyboard callback ran UI work before the UI queue drained"
    Application.DoEvents()
    check (current.value.IsNone && activated.Count=1) "Alt-up before first paint lost or duplicated the selection"
    activated.Clear()
    for vk in [Keys.Q;Keys.F] do
        guarded Keys.Tab
        guarded vk
        Application.DoEvents()
        let active = current.value.Value
        guarded Keys.Z
        check (not(active.enterHints("123")))
              "A shortcut arriving while the popup opened was lost"
        active.switchEnd(true)
        key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
    for style in ["Icons";"List";"Magic";"Wheel"] do
        api.setValue("switcherStyle",box style)
        guarded Keys.Tab
        recover true
        Application.DoEvents()
        let first = current.value.Value
        key WindowMessages.WM_KEYUP Keys.ShiftKey LlKeyboardHookFlags.LLKHF_UP
        key WindowMessages.WM_KEYDOWN Keys.None LlKeyboardHookFlags.LLKHF_INJECTED
        check (current.value=Some first && activated.Count=0) (style+" treated a missing Alt flag as an Alt release")
        recover true
        Application.DoEvents()
        check (current.value=Some first && activated.Count=0) (style+" closed during recovery with Alt held")
        key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
        check (current.value.IsNone && activated.Count=1) (style+" missed Alt release after recovery")
        activated.Clear()
    let stale = openSwitcher()
    reset()
    check (current.value=Some stale) "Keyboard recovery changed the popup before the UI drained"
    Application.DoEvents()
    check (current.value.IsNone && activated.Count=0) "Recovery retained a stale Alt chord"
    for down,up in [WindowMessages.WM_SYSKEYDOWN,WindowMessages.WM_SYSKEYUP; WindowMessages.WM_KEYDOWN,WindowMessages.WM_KEYUP] do
        activated.Clear()
        let active = openSwitcher()
        active.enterSearch()
        key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
        reset()
        Application.DoEvents()
        check (current.value=Some active && activated.Count=0) "Hook recovery closed the focused search editor"
        let before = active.selectedHwnd
        let tab msg flags =
            check (fromKeyboard(fun () -> switcher.Handle(msg,KBDLLHOOKSTRUCT(vkCode=int Keys.Tab,flags=flags)))=Some 1)
                  "Alt+Tab escaped to the native switcher from search"
        tab down LlKeyboardHookFlags.LLKHF_ALTDOWN
        tab up (LlKeyboardHookFlags.LLKHF_ALTDOWN ||| LlKeyboardHookFlags.LLKHF_UP)
        Application.DoEvents()
        check (current.value=Some active && active.selectedHwnd<>before && activated.Count=0)
              "Alt+Tab from search did not advance inside the same popup"
        let chosen = active.selectedHwnd
        key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
        check (current.value.IsNone && List.ofSeq activated=[chosen]) "Alt release did not activate the selected search result"
    let browsing = openSwitcher()
    browsing.enterSearch()
    key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
    let original = browsing.selectedHwnd
    key WindowMessages.WM_SYSKEYDOWN Keys.Escape LlKeyboardHookFlags.LLKHF_ALTDOWN
    key WindowMessages.WM_SYSKEYUP Keys.Escape LlKeyboardHookFlags.LLKHF_UP
    check (browsing.browsingWithoutAlt && browsing.selectedHwnd=original) "Esc did not return to browsing through the hook"
    browsing.switchEnd(true)
    check (SwitchModifiers.reserved true false && SwitchModifiers.reserved false true && not (SwitchModifiers.reserved false false))
          "AltGr, Ctrl or Windows chords were treated as ordinary switcher input"
    let editors() =
        let rec fields (c:Control) = seq {
            if c :? TextBox then yield c
            for child in c.Controls do yield! fields child }
        Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.Visible) |> Seq.collect fields |> List.ofSeq
    let pump() =
        for _ in 1..3 do Application.DoEvents()
    let sendTab() =
        guarded Keys.Tab
        pump()
    let upAlt() = key WindowMessages.WM_SYSKEYUP Keys.LMenu LlKeyboardHookFlags.LLKHF_UP
    let testSearch _ query =
        let row (f:Form) = {window=TaskWindowItem(f.Handle,None);title=f.Text;highlights=[]}
        match query with
        | "a" -> [row first]
        | "ab" -> [row second]
        | _ -> []
    let testItems = List2([for f in [first;second;third] -> TaskWindowItem(f.Handle,None)])
    let tag = WindowTags.create "Research" WindowTags.empty
    let tagged = List2(testItems.list |> List.take 2)
    let siblingSearch _ _ =
        [for f in [third;second] -> {window=TaskWindowItem(f.Handle,None);title=f.Text;highlights=[]}]
    for style in ["Icons";"List";"Magic";"Wheel"] do
        activated.Clear()
        let action = TaskSwitchAction(tagged,style,activate=activated.Add,origin=third.Handle,tag=tag,
                                      groupWindows=(fun _ -> testItems.list),startInGroup=true,search=siblingSearch)
        try
            pump()
            let view = typeof<TaskSwitchAction>.GetField("form",flags).GetValue(action) :?> ITaskSwitchView
            check (view.inputControl.AccessibleDescription=tag.tagName) (style+" missed the active tag")
            let render suffix =
                // Wait for the raised card and any outgoing search results to settle.
                if style="Magic" then pumpFor 300L
                use frame =
                    match view with
                    | :? TaskSwitchIconView as icons -> icons.Render()
                    | :? TaskSwitchWheelView as wheel -> wheel.Render()
                    | _ ->
                        let host = view.inputControl.FindForm()
                        let image = new Bitmap(host.Width,host.Height)
                        host.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                        image
                frame.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","switch-tag-"+style+suffix+".png"))
            render ""
            check (action.selectedHwnd=first.Handle && not(action.toggleGroup()) && not(action.toggleGroup(target=true)))
                (style+" skipped the first tagged window or entered a physical group")
            action.switchPrev()
            check (action.selectedHwnd=second.Handle) (style+" did not advance within its tag")
            action.switchPrev()
            check (action.selectedHwnd=first.Handle) (style+" navigated outside the tag")
            action.enterSearch()
            pump()
            check (view.inputControl.AccessibleDescription=tag.tagName) (style+" cleared the accessible tag during search")
            (editors() |> List.exactlyOne).Text <- "window"
            pump()
            action.switchPrev()
            check (action.selectedHwnd=second.Handle) (style+" search included a matching but untagged sibling")
            render "-search"
            action.switchPrev()
            check (action.selectedHwnd=second.Handle) (style+" search cycled outside the tag")
            action.switchEnd(false)
            check (List.ofSeq activated=[second.Handle]) (style+" committed the wrong tag member")
        finally action.switchEnd(true)
        pump()
    for origin,backward,expected in [third,true,second; first,false,second; second,false,first] do
        let action = TaskSwitchAction(tagged,"Icons",activate=ignore,origin=origin.Handle,tag=tag,backward=backward)
        try check (action.selectedHwnd=expected.Handle) "Alt+Tab did not start relative to the tagged foreground window"
        finally action.switchEnd(true)
    for style in ["List";"Wheel";"Magic"] do
        activated.Clear()
        let action = TaskSwitchAction(testItems,style,activate=activated.Add,search=testSearch)
        try
            action.enterSearch()
            pump()
            let input = editors() |> List.exactlyOne
            input.Text <- "a"
            if style="List" then
                action.toggleSearch()
                action.switchPrev()
                check (action.selectedHwnd=third.Handle) "Queued Tab navigated filtered vertical rows after Escape"
            elif style="Wheel" then
                action.toggleSearch()
                action.toggleSearch()
                pump()
                check (input.IsDisposed && (editors()).Length=1) "Rapid reentry duplicated the wheel editor"
                action.toggleSearch()
                pump()
                check ((editors()).IsEmpty) "A search editor survived the second exit"
            else
                check (SwitcherArea.ownsWindow (input.FindForm().Handle) input.Handle) "Magic editor counted as outside"
                action.switchPrev()
                check (action.selectedHwnd=first.Handle) "Magic navigation used stale results"
                input.Text <- "ab"
                action.GetType().GetMethod("resumeBrowse",flags).Invoke(action,[|box true|]) |> ignore
                action.releaseAlt()
                check (List.ofSeq activated=[second.Handle]) "Magic committed an excluded result"
        finally action.switchEnd(true)
        pump()
    activated.Clear()
    let retained = openSwitcher()
    retained.enterSearch()
    upAlt()
    sendTab()
    reset()
    upAlt()
    check (current.value=Some retained && activated.Count=0) "Hook recovery committed a stale search chord"
    retained.switchEnd(true)
    api.setValue("replaceAltTab",box false)
    use temporary = new TaskSwitcher(settings,desktop,search=testSearch)
    let mouse = temporary.OpenForMouse().Value
    let sendTemp msg vk flags = fromKeyboard(fun () -> temporary.Handle(msg,KBDLLHOOKSTRUCT(vkCode=int vk,flags=flags)))
    let alt = LlKeyboardHookFlags.LLKHF_ALTDOWN
    let up = LlKeyboardHookFlags.LLKHF_UP
    check (sendTemp WindowMessages.WM_SYSKEYDOWN Keys.Tab alt=None &&
           sendTemp WindowMessages.WM_SYSKEYUP Keys.Tab (alt ||| up)=None) "Mouse-only opener intercepted native Alt+Tab"
    mouse.enterSearch()
    pump()
    let editor = editors() |> List.exactlyOne
    let host = editor.FindForm()
    let pending = host.GetType().GetField("pendingFocus",flags)
    pending.SetValue(host,Some editor)
    sendTemp WindowMessages.WM_SYSKEYUP Keys.LMenu up |> ignore
    pump()
    check (isNull (pending.GetValue host)) "Mouse Alt+Q left the editor waiting for Alt release"
    mouse.toggleSearch()
    check (sendTemp WindowMessages.WM_SYSKEYDOWN Keys.Z alt=Some 1) "Mouse popup failed to own Alt+Z"
    mouse.switchEnd(true)
    temporary.Retire()
    pump()
    check (sendTemp WindowMessages.WM_SYSKEYDOWN Keys.Z alt=Some 1 &&
           sendTemp WindowMessages.WM_SYSKEYUP Keys.Z (alt ||| up)=Some 1) "Temporary hook leaked a repeat or release"
    pump()
    use enterController = new TaskSwitcher(settings,desktop)
    let popup = enterController.OpenForMouse().Value
    popup.ended.Add enterController.Retire
    let popupKey message state =
        let data = KBDLLHOOKSTRUCT(vkCode=int Keys.Enter,flags=state)
        let methodInfo = typeof<TaskSwitcher>.GetMethod("HandlePopup",flags)
        fromKeyboard(fun () -> methodInfo.Invoke(enterController,[|box message;box data|]) :?> int option)
    let disposed() = typeof<TaskSwitcher>.GetField("disposed",flags).GetValue(enterController) :?> bool
    check (popupKey WindowMessages.WM_KEYDOWN 0=Some 1) "Mouse popup missed Enter"
    pump()
    check (not (disposed()) && popupKey WindowMessages.WM_KEYDOWN 0=Some 1 &&
           popupKey WindowMessages.WM_KEYUP up=Some 1) "Enter repeated or released into the activated app"
    pump()
    check (disposed()) "A temporary controller survived the final release"
    let autoTag = {tag with rules=[TitleContains "First window"]}
    let taggedState = WindowTags.update autoTag WindowTags.empty
    let handles = [first.Handle;second.Handle;third.Handle]
    let draft = SwitchTagSelection(taggedState,Some autoTag,handles,Some second.Handle)
    check (draft.Count=2 && draft.Contains 0 && draft.Contains 1 &&
           draft.Action()=Some(ApplyAltTabTag(autoTag,false,[second.Handle,true])))
        "A tag draft lost a rule match or turned it into a manual assignment"
    draft.Toggle 0
    draft.Toggle 1
    check (draft.Count=0 && draft.Action().IsNone) "An empty draft would leave Alt+Tab without any targets"
    draft.Toggle 2
    check (draft.Action()=Some(ApplyAltTabTag(autoTag,false,[first.Handle,false;third.Handle,true])))
        "A draft did not record just the explicit rule exclusion and new member"
    let used = WindowTags.nextTag taggedState
    let renamed = SwitchTagSelection(WindowTags.update used taggedState,None,handles,Some first.Handle)
    check (used.tagName<>renamed.Tag.tagName && renamed.Action()=Some(ApplyAltTabTag(renamed.Tag,true,[first.Handle,true])))
        "A new Alt+Tab tag reused a name or selected an unrelated window"
    use transient = new Form()
    let stale = SwitchTagSelection(taggedState,None,[transient.Handle],Some transient.Handle)
    transient.Dispose()
    check (stale.Action().IsNone && stale.Count=0) "A closed window survived in an Alt+Tab tag draft"
    let uiThread = Environment.CurrentManagedThreadId
    let changed = Event<unit>()
    let tags =
        { new IWindowTags with
            member _.Snapshot =
                check (Environment.CurrentManagedThreadId=uiThread) "The Alt+Tab hook resolved window tags off the UI thread"
                taggedState
            member _.AltTabTag = Some autoTag.tagId
            member _.Dots = true
            member _.Focusing = false
            member _.Run _ = failwith "Switching changed tag state"
            member _.CreateAndAssign(_,_) = failwith "Switching created a tag"
            member _.FocusChanged = changed.Publish }
    api.setValue("switcherStyle",box "Icons")
    let mutable eligible = Set.empty
    use scoped = new TaskSwitcher(settings,desktop,tags=tags,tagCandidates=(fun () -> eligible))
    check scoped.windows.isEmpty "An automatic rule included a window unavailable in Manage tags"
    eligible <- Set.ofList handles
    let sendScoped msg vk flags = fromKeyboard(fun () -> scoped.Handle(msg,KBDLLHOOKSTRUCT(vkCode=int vk,flags=flags)))
    let switchPopup = typeof<TaskSwitcher>.GetField("switcherCell",flags).GetValue(scoped) :?> Cell<TaskSwitchAction option>
    let switchToFirst changeTitle =
        activated.Clear()
        check (sendScoped WindowMessages.WM_SYSKEYDOWN Keys.Tab alt=Some 1 &&
               sendScoped WindowMessages.WM_SYSKEYUP Keys.Tab (alt ||| up)=Some 1) "The tag did not enable temporary switching"
        pump()
        check (switchPopup.value.Value.selectedHwnd=first.Handle) "Title rules were ignored by Alt+Tab"
        if changeTitle then first.Text <- "No longer matching"
        sendScoped WindowMessages.WM_SYSKEYUP Keys.LMenu up |> ignore
        pump()
        check (switchPopup.value.IsNone && List.ofSeq activated=(if changeTitle then [] else [first.Handle]))
            "Alt release activated a window outside the current tag or missed a valid window"
    switchToFirst true
    check scoped.windows.isEmpty "Alt+Tab retained a window that lost its automatic tag"
    first.Text <- "First window"
    switchToFirst false
    let gestures = scoped.OpenForMouse().Value
    try
        let mutable seen = Set.empty
        for _ in 1..switcher.windows.length do
            seen <- seen.Add gestures.selectedHwnd
            gestures.switchPrev()
        check (seen.Contains second.Handle && seen.Contains third.Handle) "Alt+Tab scope limited the mouse gesture switcher"
    finally gestures.switchEnd(true)
    api.setValue("replaceAltTab",box previousReplacement)
    api.setValue("switcherStyle",box "Icons")
    api.setValue("switcherShortcuts",box true)

let main() =
    checkWheelLayout()
    // Mirroring the corners and skipping the interior must match every original pixel.
    for dpi,width,height,corner in [96,1,1,10;96,19,14,0;144,17,37,10;192,253,127,6;120,1132,644,10] do
        check (SettingsPopupShadowPixels.createRounded dpi width height corner=referencePopupShadow dpi width height corner)
              (sprintf "Popup shadow changed at %dx%d, %d dpi, corner %d" width height dpi corner)
    // The halo follows the owner as it moves between displays.
    let originalDpi = Dpi.value()
    try
        use owner = new Form(ClientSize=Size(180,100),FormBorderStyle=FormBorderStyle.None)
        owner.Location <- Point(-3000,-3000)
        Dpi.set 144
        use halo = new SettingsPopupShadow(owner)
        for dpi in [144;96;192;96] do
            Dpi.set dpi
            halo.Show()
            check (halo.Covers(Point(90,-1)) && not (halo.Covers(Point(90,1)))) "Popup shadow shifted after a DPI change"
    finally Dpi.set originalDpi
    check (SettingsPopupShadowPixels.create 96 180 340 |> Array.exists(fun value -> value>0uy)) "Dropdown halo is missing"
    // The halo's inside follows the popup's corners: around a 6px corner the pixel two in from the
    // popup's corner, outside a 10px one, is left clear, so none of the shadow falls on the popup itself.
    do
        let inside corner = (SettingsPopupShadowPixels.createRounded 96 180 340 corner).[((6+2)*(180+12)+6+2)*4+3]
        check (inside 10 > 0uy && inside 6 = 0uy) "The halo did not follow a smaller corner"
    for dpi,width,height in [96,320,180;144,960,420;96,15,10;144,37,37] do
        check (TaskSwitchShadowCache.get dpi width height = referenceSwitcherShadow dpi width height) "Optimized switcher shadow changed pixels"
    let cached = TaskSwitchShadowCache.get 96 320 180
    check (obj.ReferenceEquals(cached,TaskSwitchShadowCache.get 96 320 180)) "Repeated switcher layout regenerated its shadow"
    let scaled = TaskSwitchShadowCache.get 144 320 180
    check (scaled.Length<>cached.Length) "Shadow cache ignored DPI"
    check (not (obj.ReferenceEquals(cached,TaskSwitchShadowCache.get 96 321 180))) "Shadow cache ignored owner size"
    for width in 322..327 do TaskSwitchShadowCache.get 96 width 180 |> ignore
    let regenerated = TaskSwitchShadowCache.get 96 320 180
    check (not (obj.ReferenceEquals(cached,regenerated)) && cached=regenerated) "Shadow eviction changed pixels or failed to bound layout count"
    let original = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","popup-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true,saveDelay=0)
        let api = settings :> ISettings
        checkSwitcherKeys settings
        checkWheelZoom()
        for mode in ["dark";"light";"dark"] do
            // Other popup layouts can legitimately evict this entry from the bounded cache.
            let beforeTheme = TaskSwitchShadowCache.get 96 320 180
            api.setValue("tabThemeMode",box mode)
            let palette = SettingsColors.current()
            check (obj.ReferenceEquals(beforeTheme,TaskSwitchShadowCache.get 96 320 180))
                  "Theme changes invalidated theme-independent shadow pixels"
            checkWheelView()
            for w,h in [420,120;120,420] do
                use source = new Bitmap(w,h)
                use canvas = Graphics.FromImage(source)
                canvas.Clear(Color.Red)
                canvas.FillRectangle(Brushes.Blue,w/2,0,w-w/2,h)
                use glass = SwitchGlass.panel (mode="dark") source
                use output = new Bitmap(w,h)
                use g = Graphics.FromImage(output)
                g.FillRectangle(glass,0,0,w,h)
                let left,right = output.GetPixel(w/8,h/2),output.GetPixel(w*7/8,h/2)
                check (left.R>left.B && right.B>right.R) "Rectangular glass lost the desktop colours"
                canvas.Clear(Color.FromArgb(48,48,48))
                use flat = SwitchGlass.panel (mode="dark") source
                g.FillRectangle(flat,0,0,w,h)
                check (sameColor (output.GetPixel(w/4,h/4)) (output.GetPixel(w*3/4,h*3/4)))
                      "Glass introduced diagonal bands on a flat desktop"
            let list = TaskSwitchListControl(List2()) :> ITaskSwitchListControl
            check (sameColor palette.surface list.control.BackColor) "Switcher list starts in the wrong theme"
            let tree = list.control :?> SettingsTreeList
            for title in ["First window";"Second window";"Third window"] do tree.Roots.Add(TreeListItem(title))
            tree.Rebuild()
            list.select 0
            let switcher = TaskSwitchForm(list)
            use form = Control.FromHandle(switcher.hwnd) :?> Form
            form.Location <- Point(-20000,-20000)
            check (sameColor palette.surface form.BackColor) "Switcher HWND starts in the wrong theme"
            check (composited form) "Switcher children are not composited together"
            use formPaint = new PaintProbe(fun () ->
                check (sameColor palette.surface form.BackColor && sameColor palette.surface list.control.BackColor)
                      "Switcher received WM_PAINT before its theme was applied")
            formPaint.AssignHandle(form.Handle)
            let mutable shows = 0
            form.VisibleChanged.Add(fun _ ->
                if form.Visible then
                    shows <- shows+1
                    check (sameColor palette.surface form.BackColor && sameColor palette.surface list.control.BackColor)
                          "Switcher became visible before its theme was applied")
            // Exercise first show and reuse without activating the production Alt+Tab hook.
            for _ in 1..3 do
                let before = formPaint.Paints
                switcher.show()
                check (formPaint.Paints>before) "Switcher returned from Show without painting"
                use bitmap = new Bitmap(form.Width,form.Height)
                form.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
                check (sameColor palette.surface (bitmap.GetPixel(form.Width/2,form.Height-30))) "Switcher background mismatch"
                switcher.hide()
            check (shows=3) "Switcher show/hide cycle was skipped"

            use owner = new Form(Location=Point(-20000,-20000),StartPosition=FormStartPosition.Manual,ShowInTaskbar=false)
            let combo = new SettingsCombo([|"First";"Second";"Third"|])
            owner.Controls.Add(combo)
            owner.Show()
            for _ in 1..3 do
                use popup = combo.CreateDropDown().Value
                let frame = (popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame
                let assertTheme() =
                    for control in [popup :> Control;frame :> Control;frame.List :> Control] do
                        check (sameColor palette.hover control.BackColor) "Dropdown became visible with an unthemed layer"
                popup.Opening.Add(fun _ -> assertTheme())
                use popupPaint = new PaintProbe(assertTheme)
                popupPaint.AssignHandle(popup.Handle)
                popup.Show(owner,Point.Empty)
                check (popupPaint.Paints>0) "Dropdown returned from Show without painting"
                check (not popup.DropShadowEnabled) "Dropdown still uses the heavy directional system shadow"
                check (composited popup) "Dropdown children are not composited together"
                // The rows take the whole width, the same margin on both sides, whether they
                // scroll or not, so filtering them never moves them sideways; with all of them
                // in sight there is no bar over their edge.
                check (frame.List.ClientSize.Width=frame.ClientSize.Width)
                      (sprintf "The dropdown's rows did not take the whole width: %d of %d" frame.List.ClientSize.Width frame.ClientSize.Width)
                check (frame.Controls |> Seq.cast<Control> |> Seq.forall(fun control -> obj.ReferenceEquals(control,frame.List) || not control.Visible))
                      "A dropdown whose rows all fit showed a scroll bar"
                assertTheme()
                popup.Refresh()
                use bitmap = new Bitmap(popup.Width,popup.Height)
                popup.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
                check (sameColor palette.hover (bitmap.GetPixel(popup.Width/2,2))) "Dropdown background mismatch"
                popup.Close()
                Application.DoEvents()
            owner.Close()
        // The notice comes to rest at the bottom right of the work area, where Windows shows its
        // own notifications, whole once it has slid in; a failure takes it away at once.
        use notice = new NoticeWindow()
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 600L
        let area = Screen.PrimaryScreen.WorkingArea
        check (notice.Visible && notice.Opacity=1.0) (sprintf "The notice did not finish coming in: opacity %f" notice.Opacity)
        check (notice.Right<=area.Right && area.Right-notice.Right<=Dpi.scale 24 && notice.Bottom<=area.Bottom && area.Bottom-notice.Bottom<=Dpi.scale 24)
              (sprintf "The notice is not at the bottom right of the work area: %A in %A" notice.Bounds area)
        // Its size is fixed, whatever the text, so one notice replacing another does not jump.
        let fixedSize = Size(Dpi.scale NoticeWindow.size.Width,Dpi.scale NoticeWindow.size.Height)
        check (notice.Size=fixedSize) (sprintf "A short notice is not the fixed size: %A" notice.Size)
        // A new notice replaces the one on screen by sliding it out, then sliding in itself.
        notice.show(String.replicate 4 "A long title ",String.replicate 12 "A much longer notice that has to wrap ",Progress)
        Application.DoEvents()
        check (notice.Visible && (notice.staysFor=Some 3000 || not SystemInformation.UIEffectsEnabled)) "A new notice put the one on screen away at once"
        pumpFor 600L
        check (notice.Visible && notice.Opacity=1.0 && notice.staysFor=None) "A new notice did not come in in place of the old one"
        check (notice.Size=fixedSize) (sprintf "A long notice changed the notice's size: %A" notice.Size)
        let progressBounds = notice.Bounds
        notice.show(String.replicate 4 "A long title ","19 of 22 windows grouped.\r\nWaiting for 2 more windows…",Progress)
        pumpFor 70L
        check (notice.Visible && notice.Bounds=progressBounds && notice.Opacity=1.0)
              "Progress updates slid the existing notice away"
        notice.show(String.replicate 4 "A long title ","One item failed",Warning,[Entry("Editor","Window closed")])
        check (notice.Visible && notice.Opacity=1.0 && notice.staysFor=Some 30000 &&
               notice.Bottom=progressBounds.Bottom && notice.Height>progressBounds.Height)
              "The result did not replace progress in place with its failure details"
        let progress = "Opening 1 of 2"
        notice.show("Template",progress,Progress)
        notice.dismissProgress progress
        check (notice.Visible && notice.staysFor=Some 30000 && notice.waitingTitles.IsEmpty)
              "Completing a queued launch lost the warning or left stale progress"
        notice.hideNow()
        notice.show("Template",progress,Progress)
        notice.dismissProgress (String(progress.ToCharArray()))
        pumpFor 400L
        check notice.Visible "Another launch dismissed identical progress"
        notice.dismissProgress progress
        pumpFor 400L
        check (not notice.Visible) "Progress remained visible after a successful launch"
        // How long each kind stays: work in progress until replaced, an error for a minute unless closed sooner.
        // A confirmation is read at a glance, so it stays briefly; what lists windows stays to be read.
        for kind,stays in [Info,Some 3000;Reminder,Some 8000;Warning,Some 30000;Error,Some 60000;Progress,None] do
            notice.hideNow()
            notice.show("Workspace 1","Message",kind)
            pumpFor 600L
            check (notice.staysFor=stays && notice.isCountingDown=stays.IsSome)
                  (sprintf "A %A notice stays %A, counting down %b" kind notice.staysFor notice.isCountingDown)
        // Under the pointer it does not go; it counts again from the start once the pointer leaves.
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 600L
        let raise name (args:EventArgs) =
            typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(notice,[|box args|]) |> ignore
        raise "OnMouseEnter" EventArgs.Empty
        check (not notice.isCountingDown) "A notice under the pointer kept counting down"
        raise "OnMouseLeave" EventArgs.Empty
        check notice.isCountingDown "A notice did not count down again once the pointer left"
        // Its close button takes an error away before its timer finishes.
        notice.show("Workspace 1","Could not restore.",Error)
        pumpFor 600L
        raise "OnMouseEnter" EventArgs.Empty
        let close = notice.closeBounds
        let centre = Point(close.X+close.Width/2,close.Y+close.Height/2)
        raise "OnMouseUp" (new MouseEventArgs(MouseButtons.Left,1,centre.X,centre.Y,0))
        pumpFor 400L
        check (not notice.Visible) "The close button did not take the notice away"
        // A warning says what a restore did in its message's order: the apps restored as a
        // paragraph in the text colour, then each window left out, its title in the text colour
        // after a bullet and its app and why muted under it, set apart from the paragraph; a long
        // line wraps, so it is taller than one line each, and it stays half a minute to be read.
        let short = [Note "Restored: notepad.exe ×2";Entry("Report","Slow.exe · App is not running")]
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,short)
        pumpFor 600L
        let shortHeight = notice.Height
        check (notice.Visible && shortHeight>fixedSize.Height && notice.Width=fixedSize.Width && notice.staysFor=Some 30000)
              (sprintf "A warning listing windows is %A and stays %A" notice.Size notice.staysFor)
        let rows = notice.listed
        check ((rows |> List.map(fun row -> row.text,row.muted,row.bullet))=["Restored: notepad.exe ×2",false,false;"Report",false,true;"Slow.exe · App is not running",true,false])
              (sprintf "The listed lines are not the note, then an entry's title and its muted detail: %A" rows)
        let note,title,detail = rows.[0].bounds,rows.[1].bounds,rows.[2].bounds
        check (detail.Top=title.Bottom && title.Left=detail.Left && title.Left>note.Left && title.Top-note.Bottom>Dpi.scale 6)
              (sprintf "An entry's detail is not right under its title in its column, set apart from the note above: %A" rows)
        check (detail.Bottom<notice.Height && rows |> List.forall(fun row -> row.bounds.Top>Dpi.scale NoticeWindow.size.Height-Dpi.scale 8))
              (sprintf "The listed lines are not laid out under the message within the notice: %A in %A" rows notice.Size)
        notice.hideNow()
        let app = IO.Path.Combine(Environment.SystemDirectory,"cmd.exe")
        notice.show("Template","Items skipped",Warning,
                    [AppEntry("Command prompt","No new window",app,"");AppEntry("Unknown","Missing target","","")])
        pumpFor 600L
        let appRows = notice.listed
        check (appRows.Length=4 && appRows.[0].image.IsSome && not appRows.[0].bullet &&
               appRows.[2].image.IsNone && appRows.[2].bullet &&
               appRows |> List.forall(fun row -> row.bounds.Left=note.Left+Dpi.scale 24))
            "App warning failed to align the icon, fallback bullet and detail column"
        notice.hideNow()
        check notice.listed.IsEmpty "Hidden notification retained its icon rows"
        let long = String.replicate 6 @"C:\Users\someone\repository\dotFile\"+"tmp.txt"
        notice.hideNow()
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,List.head short::[Entry(long,"neovide.exe · App is not running")])
        pumpFor 600L
        check (notice.Height>shortHeight) (sprintf "A long listed line did not wrap: %d, one line each %d" notice.Height shortHeight)
        check (notice.Bottom<=area.Bottom && notice.Top>=area.Top) (sprintf "A taller notice left the work area: %A" notice.Bounds)
        // Past its limit the entries that do not fit are cut and counted after those that do,
        // and the note of the apps restored still opens the list, however long.
        let failures = [for i in 1..40 -> Entry(sprintf "Window %d" i,"app.exe · App would not start: Access is denied")]
        let restored = Note("Restored: "+String.concat ", " [for i in 1..12 -> sprintf "program%d.exe ×%d" i i])
        notice.hideNow()
        notice.show("Last session","Restored 78 windows, 40 not found",Warning,restored::failures)
        pumpFor 600L
        check (notice.Height<=Dpi.scale NoticeWindow.maxHeight && notice.Bottom<=area.Bottom && notice.Top>=area.Top)
              (sprintf "A very long list grew the notice past its limit: %A" notice.Bounds)
        let rows = notice.listed
        let shown = rows |> List.filter(fun row -> row.bullet) |> List.length
        let last = List.last rows
        check (shown>3 && shown<40 && rows.[0].text=restored.text && not rows.[0].muted && last.text=tr (Strings.Notices.more (40-shown)))
              (sprintf "The entries were not cut to the limit with a count of the rest after the note and those shown: %d shown, first %A, last %A" shown rows.[0] last)
        check (last.muted && not last.bullet && last.bounds.Left=rows.[1].bounds.Left && last.bounds.Top>rows.[1].bounds.Bottom)
              (sprintf "The count of entries cut is out of column or place: %A" last)
        check (last.bounds.Bottom<=notice.Height-Dpi.scale 4 && (rows |> List.pairwise |> List.forall(fun (above,below) -> below.bounds.Top>=above.bounds.Bottom)))
              (sprintf "The listed lines overlap or run past the notice: %A" rows)
        // It draws in either theme, its colours from the theme's palette.
        for mode in ["light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            notice.hideNow()
            notice.show("Last session","Restored 78 windows, 40 not found",Warning,restored::failures)
            pumpFor 600L
            let palette = SettingsColors.current()
            check (sameColor palette.surface notice.BackColor) (sprintf "A %s notice is not on the theme's surface" mode)
            use bitmap = new Bitmap(notice.Width,notice.Height)
            notice.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
            check (sameColor palette.surface (bitmap.GetPixel(notice.Width-Dpi.scale 4,notice.Height/2))) (sprintf "A %s notice's margin is not the theme's surface" mode)
        notice.hideNow()
        notice.show("Last session","Restored 2 windows",Warning,List.replicate 200 (Entry(long,"")))
        pumpFor 600L
        check (notice.Bottom<=area.Bottom && notice.Top>=area.Top && notice.Height<=Dpi.scale NoticeWindow.maxHeight)
              (sprintf "A very long list left the work area: %A" notice.Bounds)
        // A window kept on top that came up after the notice does not cover the next one.
        use onTop = new Form(TopMost=true,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                             Bounds=Rectangle(notice.Left-Dpi.scale 40,notice.Top,Dpi.scale 120,Dpi.scale 120))
        onTop.Show()
        Application.DoEvents()
        notice.hideNow()
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 600L
        let rec isAbove (hwnd:IntPtr) =
            hwnd<>IntPtr.Zero && (hwnd=onTop.Handle || isAbove (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)))
        check (not (isAbove (WinUserApi.GetWindow(notice.Handle,GetWindowConstants.GW_HWNDPREV)))) "A window kept on top covered the notice"
        onTop.Close()
        check (notice.Size=fixedSize) (sprintf "A notice after a list kept its height: %A" notice.Size)
        // While the session is locked a notice waits, the latest in place of the others, and comes
        // in at the unlock; one on screen when the session locks stops counting until the unlock.
        notice.hideNow()
        NoticeWindow.isLocked <- fun () -> true
        notice.show("Last session","Starting 2 apps…",Progress)
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,[Entry("Slow.exe","App is not running")])
        pumpFor 400L
        check (not notice.Visible) "A notice came in while the session was locked"
        NoticeWindow.isLocked <- SessionLock.IsLocked
        notice.sessionSwitched false
        pumpFor 600L
        check (notice.Visible && notice.staysFor=Some 30000 && notice.Height>fixedSize.Height && notice.isCountingDown)
              (sprintf "The notice held over the lock did not come in at the unlock: visible %b, stays %A" notice.Visible notice.staysFor)
        notice.sessionSwitched true
        check (notice.Visible && not notice.isCountingDown) "A notice kept counting down while the session was locked"
        notice.sessionSwitched false
        check notice.isCountingDown "A notice did not count down again after the unlock"
        // While a full-screen app is paused for, a notice waits, and comes in once the pause ends.
        notice.hideNow()
        FullScreenPause.set true
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 400L
        check (not notice.Visible && notice.waitingTitles=["Workspace 1"]) "A notice came in over a full-screen app"
        FullScreenPause.set false
        pumpFor 600L
        check (notice.Visible && notice.waitingTitles.IsEmpty) "The notice held over a full-screen app did not come in after it"
        // A video left in full screen on the main monitor while another is used: the shortcuts are
        // not paused, but the notice, which shows there, waits until it is gone.
        notice.hideNow()
        let covered = ref true
        NoticeWindow.monitorCovered <- (fun () -> covered.Value)
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 400L
        check (not notice.Visible && notice.waitingTitles=["Workspace 1"]) "A notice came in over a full-screen window on the main monitor"
        covered.Value <- false
        pumpFor 2600L
        check (notice.Visible && notice.waitingTitles.IsEmpty) "The notice held over a full-screen window on the main monitor did not come in after it"
        NoticeWindow.monitorCovered <- (fun () -> false)
        notice.hideNow()
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,[Entry("Slow.exe","App is not running")])
        pumpFor 600L
        // A later notice waits behind a warning or an error rather than putting it away unread:
        // warnings and errors in order, of the others only the latest, after them.
        notice.show("Workspace 1","Saved with 2 windows",Info)
        notice.show("Shortcut","In use",Error)
        notice.show("Workspace 2","Saved with 3 windows",Info)
        pumpFor 400L
        check (notice.Visible && notice.staysFor=Some 30000 && notice.waitingTitles=["Shortcut";"Workspace 2"])
              (sprintf "A later notice put a warning away, or the wrong ones wait: %A" notice.waitingTitles)
        let closeNotice() =
            raise "OnMouseEnter" EventArgs.Empty
            raise "OnMouseUp" (new MouseEventArgs(MouseButtons.Left,1,centre.X,centre.Y,0))
            pumpFor 600L
        closeNotice()
        check (notice.Visible && notice.staysFor=Some 60000 && notice.waitingTitles=["Workspace 2"])
              (sprintf "The error did not follow the closed warning: stays %A, waiting %A" notice.staysFor notice.waitingTitles)
        closeNotice()
        check (notice.Visible && notice.staysFor=Some 3000 && notice.waitingTitles.IsEmpty)
              (sprintf "The latest other notice did not follow the closed error: stays %A, waiting %A" notice.staysFor notice.waitingTitles)
        // An ordinary notice still takes the place of another at once.
        notice.show("Workspace 3","Saved with 4 windows",Info)
        check notice.waitingTitles.IsEmpty "An ordinary notice waited behind another ordinary one"
        notice.hideNow()
        check (not notice.Visible) "A notice taken away at once stayed visible"
        printfn "PASS: radial switcher layout, layer switching and member selection, dark/light popup themes, composited HWNDs, repeated show/hide rendering and the notice's place, kinds and close button."
    finally Environment.CurrentDirectory <- original
TestInit.run main
