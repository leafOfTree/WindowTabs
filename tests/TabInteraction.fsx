// Native mouse/placement regressions on off-screen HWNDs and isolated settings.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.IO
open System.Reflection
open System.Windows.Forms
open Bemo
open System.Runtime.InteropServices

[<Struct; StructLayout(LayoutKind.Sequential)>]
type NativeBitmap =
    val mutable kind:int
    val mutable width:int
    val mutable height:int
    val mutable stride:int
    val mutable planes:uint16
    val mutable depth:uint16
    val mutable bits:IntPtr

module NativeBitmapApi =
    [<DllImport("gdi32.dll",EntryPoint="GetObjectW")>]
    extern int GetObject(IntPtr bitmap,int size,NativeBitmap& info)

let check condition message = if not condition then failwith message

/// The stationary ends are separated by a moving block. Only its first two tabs move together.
let checkMergePixels vertical =
    let point x y = if vertical then Pt(y,x) else Pt(x,y)
    let size w h = if vertical then Sz(h,w) else Sz(w,h)
    let image = Img(size 20 4)
    use source = image.bitmap
    let slots = [for i in 0..4 -> Tab(IntPtr(i+1)),Rect(point (4*i) 0,size 4 4)]
    for x in 0..19 do
        let p = point x 1
        source.SetPixel(p.x,p.y,Color.FromArgb(255,x+1,0,0))
    let row = {image=image; origin=Pt.empty; slots=slots; vertical=vertical
               original=Map.ofList [slots.Head;List.last slots]}
    let points =
        List.map2 (fun (id,r) offset -> id,(TitleBarMotion.centre r).add(point offset 0))
                  slots [0;4;4;6;0] |> Map.ofList
    let frame,at = TitleBarMotion.frame row points
    use result = frame.bitmap
    check (at=Pt.empty) "A moving block shifted the row origin"
    let expected = [1..4] @ [0;0;0;0] @ [5..12] @ [17;18] @ [13..16]
    expected |> List.iteri(fun x red ->
        let p = point x 1
        check (int(result.GetPixel(p.x,p.y).R)=red) "Merge pixels crossed a gap or changed stacking order")

let frameProperty = typeof<TabStrip>.GetProperty("renderCount",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public)
let frames strip = frameProperty.GetValue(strip) :?> int64
let main() =
    checkMergePixels false
    checkMergePixels true
    do
        let tab = Img(Sz(100,24))
        use source = new Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,
                              StartPosition=FormStartPosition.Manual,Location=Point(40,40),
                              ClientSize=Size(800,600),BackColor=Color.Blue)
        source.Show()
        source.Update()
        let mutable captured = false
        use capture = Win32Helper.PrintWindow(source.Handle,&captured)
        check captured "The dragged thumbnail fixture could not be captured"
        use stream = new MemoryStream()
        capture.Save(stream,System.Drawing.Imaging.ImageFormat.Png)
        stream.Position <- 0L
        use decoded = new Bitmap(stream)
        let preview = Img(decoded)
        try
            use g = tab.graphics
            g.Clear(Color.Red)
            // A row under its window shows the thumbnail above the tab, as its window lands above it.
            for below in [false;true] do
                let dock = if below then TabDockBottom else TabDockTop
                let image,at = DragTabs.withPreview dock 6.0f (Sz(240,180)) tab preview
                try
                    check (image.height>tab.height && image.width>=tab.width) "A single dragged tab has no preview area"
                    let left,tabTop = (image.width-tab.width)/2,(if below then image.height-tab.height else 0)
                    check (at=Pt(left,tabTop)) "The dragged tab is not where its row puts it in the picture"
                    check (image.bitmap.GetPixel(left+5,tabTop+5)=Color.FromArgb(255,255,0,0) && image.bitmap.GetPixel(left-1,tabTop+5).A=0uy && image.bitmap.GetPixel(left+tab.width,tabTop+5).A=0uy) "The dragged tab is not centred over its preview"
                    // The preview's edge beside the tab, then its far edge.
                    let near,far = (if below then tabTop-1 else tab.height),(if below then 0 else image.height-1)
                    let right = image.width-1
                    for x,y in [0,near; right,near; 0,far; right,far] do
                        check (image.bitmap.GetPixel(x,y).A=0uy) "A dragged thumbnail corner is opaque"
                    let seam = if below then [tabTop-1; tabTop] else [tab.height-1; tab.height]
                    check (seam |> List.forall(fun y -> image.bitmap.GetPixel(image.width/2,y).A=255uy)) "A transparent seam separates the tab from its preview"
                    let padding = 9
                    let shaded = TabShadow.withDragShadow padding image
                    use shadedBitmap = shaded.bitmap
                    let centre = image.width/2
                    check (shadedBitmap.GetPixel(centre+padding,(if below then padding-1 else far+padding+1)).A>0uy) "The drag preview has no shadow beyond its far edge"
                    for y in seam do
                        check (shadedBitmap.GetPixel(centre+padding,y+padding)=image.bitmap.GetPixel(centre,y)) "The shadow changed the tab and thumbnail junction"
                finally image.bitmap.Dispose()
            // PrintWindow can include a native border. Use a known colour right up to the seam.
            use blue = new Bitmap(800,600)
            do
                use fill = Graphics.FromImage blue
                fill.Clear(Color.Blue)
            for dock in [TabDockLeft;TabDockRight] do
                let image,at = DragTabs.withPreview dock 6.0f (Sz(240,180)) tab (Img blue)
                use pixels = image.bitmap
                let left = dock=TabDockLeft
                let edge = if left then tab.width else 240
                check (image.size=Sz(340,180) && at=Pt((if left then 0 else 240),78))
                      "The side tab did not keep its grip beside the thumbnail"
                check (pixels.GetPixel((if left then edge-1 else edge),90).ToArgb()=Color.Red.ToArgb() &&
                       pixels.GetPixel(at.x+5,at.y-1).A=0uy &&
                       pixels.GetPixel((if left then edge else edge-1),90).ToArgb()=Color.Blue.ToArgb())
                      "The side tab and thumbnail were drawn on the wrong sides of the seam"
        finally
            tab.bitmap.Dispose()
    // Frame counts below assume a change paints once; the auto-hide animation is tested on its own.
    TabReveal.forced <- Some false
    let original = Environment.CurrentDirectory
    let originalDpi = Dpi.value()
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","interaction-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true,saveDelay=0)
        let api = settings :> ISettings
        // Exercise tall surfaces without changing the real monitor or sending desktop input.
        let dragMonitor = { new ITabStripMonitor with
                                member _.tabClick _ = ()
                                member _.tabActivate _ = ()
                                member _.tabClose _ = ()
                                member _.tabMoved(_,_) = ()
                                member _.windowMsg _ = () }
        let dragLayout = { border=None; dock=TabDockTop; columnWidth=220; inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabLeft; insideAlignment=TabLeft
                           iconOnly=false; position=None; transparentMode=false; keepWindowSizes=false }
        let dragOs = OS()
        Dpi.set 120
        let edge =
            { windowBounds=Rect(Pt(0,30),Sz(800,400)); monitorBounds=List2([Rect(Pt.empty,Sz(800,460))])
              decoratorHeight=30; decoratorHeightOffset=0; decoratorIndentFlipped=100; decoratorIndentNormal=2 }
        check (not (edge.topPlacement(200)).showInside && (edge.topPlacement(200,true)).showInside)
              "The top row flipped back outside before release"
        check (not (edge.bottomPlacement(200)).showInside && (edge.bottomPlacement(200,true)).showInside)
              "The bottom row flipped back outside before release"
        let clear = { edge with windowBounds=edge.windowBounds.move(0,Dpi.scale 8) }
        check (not (clear.topPlacement(200,true)).showInside) "The row stayed inside beyond the drag margin"

        let area = Screen.PrimaryScreen.WorkingArea
        let a = ThemeService.currentAppearance().scaled
        let w = min (Dpi.scale 840) (area.Width-8)
        // A posted caption message can succeed without moving the target.
        let commands = ResizeArray<int>()
        let nativeDrags = ResizeArray<int>()
        use target =
            { new Form() with
                override this.WndProc(m:byref<Message>) =
                    match m.Msg with
                    | WindowMessages.WM_NCLBUTTONDOWN -> nativeDrags.Add(int m.WParam)
                    | WindowMessages.WM_SYSCOMMAND -> commands.Add(int m.WParam)
                    | _ -> base.WndProc(&m) }
        let captionStrip = new TabStrip(dragMonitor)
        try
            let moves = ResizeArray<_>()
            captionStrip.captionMove.Add(moves.Add)
            captionStrip.setTabAppearance(a)
            captionStrip.matchCaption <- false
            captionStrip.setDefaultAlignment "Left"
            target.StartPosition <- FormStartPosition.Manual
            target.Bounds <- Rectangle(100,100,500,300)
            target.Show()
            use captionChild = new Panel()
            target.Controls.Add(captionChild)
            check (UnifiedBar.belongsTo target.Handle captionChild.Handle &&
                   not (UnifiedBar.belongsTo target.Handle captionStrip.hwnd) &&
                   not (UnifiedBar.belongsTo target.Handle IntPtr.Zero))
                  "Caption samples must accept child windows but exclude the strip and missing windows"
            let before = target.Bounds
            captionStrip.addTab(Tab target.Handle)
            let row = {bounds=Rect(Pt(-15000,-15000),Sz(1400,a.tabHeight));showInside=false}
            captionStrip.setPlacement(row,unifiedRadius=0)
            captionStrip.visible <- true
            if not SystemInformation.HighContrast then
                use scene = new Bitmap(1800,140)
                use graphics = Graphics.FromImage(scene)
                graphics.Clear(Color.DarkBlue)
                graphics.FillRectangle(Brushes.Coral,400,0,1400,140)
                let bounds = Rectangle(-15000,-15040,scene.Width,scene.Height)
                let picture = GlassWallpaper.FromImage(bounds,bounds,WallpaperPosition.Fill,Color.Black,scene)
                let glass =
                    {TabEffects.plain with
                        fill=GlassFill GlassOptions.defaults
                        glassLayer=Some {wallpaper=picture;origin=picture.PreviewCenter}}
                captionStrip.setTabAppearance({a with tabEffects=glass})
                let glassChild() = WinUserApi.FindWindowEx(captionStrip.hwnd,IntPtr.Zero,"STATIC",null)
                let foreground = glassChild()
                if foreground<>IntPtr.Zero then
                    let flags = int (WinUserApi.GetWindowLong(foreground,WindowLongFieldOffset.GWL_EXSTYLE))
                    let required = WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TRANSPARENT
                    check (flags &&& required=required && WinUserApi.IsWindowVisible(foreground))
                          "The glass foreground can intercept clicks or take focus"
                let sample() =
                    let image,_ = captionStrip.rowImage()
                    use bitmap = image.bitmap
                    bitmap.GetPixel(80,a.tabHeight/2)
                let first,count = sample(),frames captionStrip
                check (first.A>1uy && first.A<255uy) "Glass did not expose the backdrop to the compositor"
                let moved = {row with bounds=Rect(Pt(-14500,-15000),row.bounds.size)}
                captionStrip.setPlacement(moved,moving=true,unifiedRadius=0)
                check (frames captionStrip=count && sample()=first) "A live move resampled the glass strip"
                captionStrip.setPlacement(moved,moving=false,unifiedRadius=0)
                check (frames captionStrip=count && sample()=first) "Glass repainted on release"
                for i in 1..48 do
                    captionStrip.setPlacement({moved with bounds=moved.bounds.move(i,0)},unifiedRadius=0)
                check (frames captionStrip=count && sample()=first) "Position-only notifications repainted the glass strip"
                check (glassChild()=foreground) "A move replaced the glass foreground"
                captionStrip.setTabAppearance(a)
                check (foreground=IntPtr.Zero || not (WinUserApi.IsWindowVisible(foreground))) "The previous glass layer covered the new theme"
                if foreground<>IntPtr.Zero then
                    captionStrip.setTabAppearance({a with tabEffects=glass})
                    check (WinUserApi.IsWindowVisible(glassChild())) "Switching back to glass did not restore its title layer"
                    captionStrip.setTabAppearance(a)
                captionStrip.setPlacement(row,unifiedRadius=0)
            // Theme fonts can change without changing either the height or the monitor.
            let shownFont() = (captionStrip.tabSprites.list.Head |> snd).displayInfo.textFont
            let initial = shownFont()
            let systemName = initial.Name
            let _,terminalEffects = (ThemeRegistry.resolveVariant true "retro-terminal").Value
            let mono = {a with tabEffects=terminalEffects}
            captionStrip.setTabAppearance(mono)
            let terminal = shownFont()
            use expected = TabMetrics.fontWith MonospaceFont a.tabHeight terminal.Style
            check (terminal.Name=expected.Name && not (obj.ReferenceEquals(initial,terminal))) "A theme kept the previous font cache"
            captionStrip.setTabAppearance({mono with tabTextColor=Color.Lime})
            check (obj.ReferenceEquals(terminal,shownFont())) "Recolouring rebuilt the font cache"
            captionStrip.setTabAppearance(a)
            check ((shownFont()).Name=systemName && not (obj.ReferenceEquals(terminal,shownFont()))) "Leaving a theme kept the monospace cache"
            let send msg flags x =
                WinUserApi.SendMessage(captionStrip.hwnd,msg,IntPtr(int flags),IntPtr(((a.tabHeight/2) <<< 16) ||| x)) |> ignore
            send WindowMessages.WM_LBUTTONDOWN 1 1100
            send WindowMessages.WM_MOUSEMOVE 1 1101
            send WindowMessages.WM_LBUTTONUP 0 1101
            send WindowMessages.WM_LBUTTONDBLCLK 1 1101
            Application.DoEvents()
            check (target.Bounds=before && List.ofSeq commands=[SystemMenuCommandValues.SC_MAXIMIZE])
                  "A double click in the Unified background should maximize without starting a move"
            let menus = ResizeArray<_>()
            captionStrip.captionMenu.Add(menus.Add)
            send WindowMessages.WM_RBUTTONDOWN 2 1100
            send WindowMessages.WM_RBUTTONUP 0 1100
            send WindowMessages.WM_RBUTTONDOWN 2 1100
            send WindowMessages.WM_RBUTTONUP 0 50
            check (menus.Count=1 && fst menus.[0]=Tab target.Handle && WinUserApi.GetCapture()<>captionStrip.hwnd)
                  "Only a right click starting and ending on empty space should open the group menu"
            let stripLeft = captionStrip.bounds.x
            send WindowMessages.WM_LBUTTONDOWN 1 1100
            send WindowMessages.WM_MOUSEMOVE 1 1150
            check (moves.Count=1 && (moves.[0] |> Option.exists(fun (tab,frame) ->
                       tab=Tab target.Handle && frame.location=(dragOs.windowFromHwnd target.Handle).visibleBounds.location)))
                  "Unified should publish the new visible frame in the same mouse move"
            check (target.Left=before.Left+50) "The window did not move during a Unified drag"
            check (captionStrip.bounds.x=stripLeft+50)
                  (sprintf "Unified should move 50 pixels with the app, moved %d" (captionStrip.bounds.x-stripLeft))
            // The strip moved 50 pixels under the pointer. Only 25 remain.
            send WindowMessages.WM_LBUTTONUP 0 1125
            Application.DoEvents()
            check (target.Bounds=Rectangle(before.X+75,before.Y,before.Width,before.Height) && WinUserApi.GetCapture()<>captionStrip.hwnd)
                  "The window did not follow the last pointer position or release capture"
            check (moves.Count=3 && moves.[2].IsNone) "Unified should finish the move once on release"
            send WindowMessages.WM_LBUTTONDOWN 1 1100
            send WindowMessages.WM_MOUSEMOVE 1 1160
            WinUserApi.ReleaseCapture() |> ignore
            check (moves.Count=5 && moves.[4].IsNone) "Losing capture should end a Unified move"
            target.WindowState <- FormWindowState.Maximized
            check (WinUserApi.IsZoomed target.Handle) "Expected a maximized caption drag target"
            captionStrip.setPlacement({row with showInside=true},unifiedRadius=0)
            send WindowMessages.WM_LBUTTONDOWN 1 1100
            send WindowMessages.WM_MOUSEMOVE 1 1101
            send WindowMessages.WM_LBUTTONUP 0 1101
            Application.DoEvents()
            check (nativeDrags.Count=0) "Clicking a maximized strip should not start a native drag"
            send WindowMessages.WM_LBUTTONDOWN 1 1100
            send WindowMessages.WM_MOUSEMOVE 1 1150
            Application.DoEvents()
            check (List.ofSeq nativeDrags=[HitTestMousePositionCodes.HTCAPTION] && moves.Count=5 &&
                   WinUserApi.GetCapture()<>captionStrip.hwnd)
                  "Dragging a maximized strip should hand capture to the native caption once"
            target.Hide()
            captionStrip.setPlacement(row)
            send WindowMessages.WM_LBUTTONDBLCLK 1 1101
            Application.DoEvents()
            check (commands.Count=1) "Classic strips must ignore background double clicks"
        finally captionStrip.destroy()
        let foregroundBeforeDrag = dragOs.foreground.hwnd
        let centred = new TabStrip(dragMonitor)
        try
            centred.setTabAppearance(a)
            centred.setDefaultAlignment "Center"
            centred.addButtonMode <- "Hover"
            let tab = Tab(IntPtr 601)
            centred.addTab tab
            let place x moving =
                let bounds = Rect(Pt(x,area.Top+60),Sz(w,a.tabHeight))
                let frame = Rect(Pt(x,bounds.bottom),Sz(w,400))
                centred.setPlacement({bounds=bounds;showInside=false},frame=frame,moving=moving)
                centred.visible <- true
            let start = area.Right-w
            for x in [start+w/4;area.Left-w/4] do
                let dropped = Rect(Pt(x,area.Top+60+a.tabHeight),Sz(w,400))
                centred.anchorDrop dropped
                place x false
                let tabArea = centred.rowTab tab
                check (abs(tabArea.left+tabArea.right-2*x-w)<=1) "A desktop drop recentered on the exposed part of the window"
                place (x+1) false
                check (not (centred.isDropFrame dropped)) "Moving the window kept the previous drop anchor"
                centred.anchorDrop dropped
                place x false
                centred.dock <- if x>start then TabDockRight else TabDockLeft
                check (not (centred.isDropFrame dropped)) "Changing to an off-screen edge kept the previous drop anchor"
                centred.dock <- TabDockTop
            place start false
            let before = frames centred
            for x in start..start+40 do place x true
            check (frames centred=before) "Dragging across the right edge repainted the row"
            for x in [start+w/4;area.Left-w/4;start] do
                let previous = frames centred
                place x true
                check (frames centred=previous) "The moving row repainted before release"
                place x false
                let row = centred.rowTab tab
                let error = row.left+row.right - max area.Left x - min area.Right (x+w)
                check (abs error<=1) "The row was not centred on the exposed frame after release"
            TabReveal.forced <- Some true
            let step ms =
                typeof<TabStrip>.GetMethod("stepCentre",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(centred,[|box ms|]) |> ignore
            let clipped = start+w/4
            place clipped true
            let held = centred.rowTab tab
            place clipped false
            check (centred.rowTab tab=held) "Releasing at the right edge jumped to the new centre"
            step 45.0
            let moving = centred.rowTab tab
            place clipped false
            check (moving.left<held.left && centred.rowTab tab=moving) "A repeated placement interrupted the slide"
            step 200.0
            let settled = centred.rowTab tab
            check (settled.left<moving.left && abs(settled.left+settled.right-clipped-area.Right)<=1)
                  "The row did not slide to the centre of the visible part of the window"
            place start true
            place start false
            step 50.0
            let interrupted = centred.rowTab tab
            place (start-5) true
            check ((centred.rowTab tab).left=interrupted.left-5) "Grabbing the window again lost the current centre"
            place start false
            step 200.0
            TabReveal.forced <- Some false
            let carried = [Tab 602n;Tab 603n;Tab 604n]
            let extra = carried |> List.map(fun id -> id,centred.tabInfo tab)
            let front = carried.[1]
            let preview = centred.rowImageWith(extra,1,front)
            use pixels = preview.image.bitmap
            let grip = TitleBarMotion.centre (centred.rowTab tab) |> fun p -> p.add(Pt(24,15))
            let positions = TitleBarMotion.positions preview front grip Map.empty
            let initial,partway,final = positions 0.0,positions 0.25,positions 1.0
            check (initial.[front]=grip && initial.[tab]=TitleBarMotion.centre (centred.rowTab tab))
                  "The merge did not start at the carried and target tabs"
            check (final.[tab].x<partway.[tab].x && partway.[tab].x<initial.[tab].x &&
                   partway.[front].y<grip.y && partway.[front].y>final.[front].y)
                  "A whole group snapped into the target instead of sliding into the gap"
            for id in carried do
                check (partway.[id].sub(partway.[front])=final.[id].sub(final.[front])) "The carried group came apart"
            let reversed = centred.rowImageWith(extra,0,front)
            use other = reversed.image.bitmap
            let reversedStart = TitleBarMotion.positions reversed front grip partway 0.0
            check (reversedStart.[tab]=partway.[tab] && reversedStart.[front]=partway.[front])
                  "Changing gaps restarted the merge from the original positions"
            let image,at = TitleBarMotion.frame preview final
            use rendered = image.bitmap
            check (at=preview.origin && rendered.Size=pixels.Size) "The last animation frame shifted the preview"
            for x in 0..pixels.Width-1 do
                let y = pixels.Height/2
                check (rendered.GetPixel(x,y)=pixels.GetPixel(x,y)) "A seam in the merge cut through the final row"
            // Release before the first preview arrives, then delay the destination paint.
            let mutable deliver = ignore
            let mutable displayed : Bitmap = null
            let mutable restored = None
            let mutable hidden,covered,closed = false,false,false
            let target =
                { new ITitleBarDropTarget with
                    member _.titleBarDrag(starting,report) =
                        if starting then
                            report {strip=centred.hwnd; tabs=centred.rowTabs; dock=centred.dock; pinned=0
                                    frame=centred.bounds; shown=centred.hwnd; windows=[centred.hwnd]}
                    member _.rowImage(tabs,index,window,report) =
                        deliver <- fun () ->
                            let row = centred.rowImageWith(tabs,index,Tab window)
                            displayed <- row.image.bitmap
                            report row
                    member _.tabInfos(whole,_,report) = report((if whole then extra else [extra.[1]]),None)
                    member _.shownElsewhere value = hidden <- value
                    member _.coverRow(value,ready) =
                        covered <- value
                        if value then ready() else restored <- Some ready }
            let drag = TitleBarDrag(603n,[target],0n,Some target,true,"Always",None,fun f -> f())
            drag.closed.Add(fun () -> closed <- true)
            try
                drag.start()
                let drop = drag.finish(TitleBarMotion.centre (centred.rowTab tab))
                check drop.IsSome "A fast release missed the visible target"
                let landed = drag.holdForJoin(centred.hwnd,fst drop.Value)
                drag.release()
                deliver()
                check (hidden && covered && not closed) "The incoming tabs appeared twice during transfer"
                // Replies for gaps passed earlier can arrive after the final row.
                let alive (bitmap:Bitmap) =
                    try bitmap.Width>0 with :? ArgumentException -> false
                let late =
                    [for index in 2..11 do
                        let row = {preview with image=Img(Sz(8,8))}
                        drag.picture(centred.hwnd,index,row)
                        yield row.image.bitmap]
                check (alive displayed && List.map alive late = List.replicate 7 false @ List.replicate 3 true)
                      "Late previews evicted the active frame or retained too many old bitmaps"
                landed()
                typeof<TitleBarDrag>.GetMethod("tick",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(drag,[||]) |> ignore
                check (not covered && restored.IsSome && not closed) "The overlay vanished before the merged row painted"
                restored.Value()
                check (closed && not hidden) "A completed merge left its preview active"
                check (not (alive displayed) && not (List.exists alive late)) "Closing the drag retained preview pixels"
            finally drag.cancel()
            // The target may fail to render after release. Its placeholder must never cover either row.
            let failedDrag = TitleBarDrag(603n,[target],0n,Some target,true,"Always",None,fun f -> f())
            closed <- false
            failedDrag.closed.Add(fun () -> closed <- true)
            try
                failedDrag.start()
                let index,_ = failedDrag.finish(TitleBarMotion.centre (centred.rowTab tab)).Value
                let _landed = failedDrag.holdForJoin(centred.hwnd,index)
                failedDrag.release()
                check (not closed) "The drop did not wait for the pending preview"
                failedDrag.picture(centred.hwnd,index,{preview with image=Img(Sz(1,1))})
                check (closed && not covered && not hidden) "A failed preview hid the real tabs"
            finally failedDrag.cancel()
            // A lone window also keeps its animated preview until the destination paints.
            TabReveal.forced <- Some true
            restored <- None
            let single = TitleBarDrag(603n,[target],0n,Some target,false,"Always",None,fun f -> f())
            try
                single.start()
                let index,_ = single.finish(TitleBarMotion.centre (centred.rowTab tab)).Value
                let landed = single.holdForJoin(centred.hwnd,index)
                single.release()
                deliver()
                landed()
                typeof<TitleBarDrag>.GetMethod("tick",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(single,[||]) |> ignore
                check (hidden && covered && restored.IsNone) "A single title bar drop skipped its slide"
                let clock = Diagnostics.Stopwatch.StartNew()
                while restored.IsNone && clock.ElapsedMilliseconds<1000L do
                    Application.DoEvents()
                    Threading.Thread.Sleep 2
                check (restored.IsSome && not covered) "A single title bar drop never revealed the destination"
                restored.Value()
            finally
                single.cancel()
                TabReveal.forced <- Some false
            let previous = frames centred
            let native = dragOs.windowFromHwnd centred.hwnd
            centred.setMergePreview true
            place (start-4) true
            check (not native.isVisible) "Placement revealed the carried tabs over the merge preview"
            centred.setMergePreview false
            check (native.isVisible && frames centred=previous && native.location=centred.bounds.location)
                  "Leaving a merge preview did not reuse the row at its latest location"
            centred.setMergePreview true
            centred.setTabInfo(tab,{centred.tabInfo tab with text="Changed during preview"})
            centred.setMergePreview false
            check (frames centred>previous) "The merge preview retained stale title pixels"
            TabReveal.forced <- Some true
            centred.trackOutline true
            centred.beginSlide(front,fun () -> centred.addTab front; Some(front,0))
            let beforeRelease = centred.rowTab front
            let moved,index = centred.movedTab.Value
            centred.moveTab(moved,index)
            centred.slide <- None
            let settled = centred.rowTab front
            let releasing = centred.outlineAt Rectangle.Empty
            let count = frames centred
            let clock = Diagnostics.Stopwatch.StartNew()
            while clock.ElapsedMilliseconds<260L do
                Application.DoEvents()
                Threading.Thread.Sleep 2
            check (beforeRelease<>settled && frames centred>count && centred.rowTab front=settled)
                  "The released tab did not animate independently of its final slot"
            check (releasing.Left<(centred.outlineAt Rectangle.Empty).Left)
                  "The outline jumped to the final slot while the released tab was still sliding"
            TabReveal.forced <- Some false
        finally centred.destroy()
        for dock in [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight] do
            let strip = new TabStrip(dragMonitor)
            let vertical = dock=TabDockLeft || dock=TabDockRight
            let flags = BindingFlags.NonPublic ||| BindingFlags.Instance
            let frame() = typeof<TabStrip>.GetProperty("paintedStrip",flags).GetValue(strip) :?> TabStripSprite<Tab>
            let step ms = typeof<TabStrip>.GetMethod("stepReorder",flags).Invoke(strip,[|box ms|]) |> ignore
            let timer = typeof<TabStrip>.GetField("reorderTimer",flags).GetValue(strip) :?> Timer
            try
                strip.setTabAppearance a
                strip.dock <- dock
                strip.addButtonMode <- "Always"
                let first,second,third,last = Tab 701n,Tab 702n,Tab 703n,Tab 704n
                for id in [first;second;third;last] do strip.addTab id
                let size = if vertical then Sz(Dpi.scale 210,strip.columnContentHeight) else Sz(Dpi.scale 600,a.tabHeight)
                strip.setPlacement({bounds=Rect(Pt(-20000,-20000),size);showInside=false})
                strip.visible <- true
                let start = (frame()).tabBounds third
                TabReveal.forced <- Some true
                strip.removeTab second
                check (timer.Enabled && (frame()).tabBounds third=start && not (strip.tabs.contains second))
                      (sprintf "Closing a tab on %A skipped the first animation frame" dock)
                step (TabReveal.duration/3.0)
                let middle = (frame()).tabBounds third
                let point = Pt(middle.Left+middle.Width/2,middle.Top+middle.Height/2)
                check (strip.tryHit point |> Option.exists(fun (id,_) -> id=third))
                      (sprintf "A moving tab on %A lost its hit target" dock)
                step TabReveal.duration
                let finish = (frame()).tabBounds third
                let axis (rect:Rectangle) = if vertical then rect.Top else rect.Left
                check (not timer.Enabled && axis start>axis middle && axis middle>axis finish)
                      (sprintf "Closing a tab on %A did not slide its neighbour smoothly into place" dock)
                TabReveal.forced <- Some false
                strip.removeTab first
                check (not timer.Enabled) "Tab close ignored the system animation setting"
            finally
                TabReveal.forced <- Some false
                strip.destroy()
        // The group can hear about a move before the strip. Neither callback
        // should upload the full bitmap again.
        for dpi,w,h in [96,1600,900;192,3840,2160] do
            Dpi.set dpi
            let strip = new TabStrip(dragMonitor)
            try
                strip.setTabAppearance(ThemeService.currentAppearance().scaled)
                strip.setDefaultAlignment "Center"
                for id in 1..4 do strip.addTab(Tab(IntPtr(400+id)))
                let height = Dpi.scale 28
                let body i = Rect(Pt(-20000+i*3,-20000+i*2),Sz(w,h))
                let place (frame:Rect) =
                    strip.setPlacement({bounds=Rect(Pt(frame.x,frame.y-height),Sz(w,height));showInside=false},frame=frame)
                place (body 0)
                strip.visible <- true
                strip.trackOutline true
                use frame = new GroupFrame()
                let update (rect:Rect) =
                    frame.place(strip.hwnd,rect.Rectangle,false,border=(Color.Blue,2,8,255uy),tabs=strip.outlineAt rect.Rectangle)
                update (body 0)
                let initial = strip.outlineAt (body 0).Rectangle
                check (not (GroupBorder.extension (body 0).Rectangle initial).IsEmpty) "Drag test needs an external tab row"
                let mutable changes = 0
                strip.outlineChanged.Add(fun () -> changes <- changes+1)
                let timings = Array.init 120 (fun i ->
                    let next = body (i+1)
                    let start = Diagnostics.Stopwatch.GetTimestamp()
                    update next
                    place next
                    float(Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/float Diagnostics.Stopwatch.Frequency)
                Array.sortInPlace timings
                let final = (body 120).Rectangle
                let expected = Rectangle.Union(final,GroupBorder.extension final (strip.outlineAt final))
                check ((dragOs.windowFromHwnd frame.Handle).bounds.Rectangle=expected) "Border lagged behind the last drag step"
                check (changes=0 && frame.bitmapUploads=1) "Moving a group re-rendered its joined outline"
                let middle = w/2 - (strip.rowTab strip.lorder.head).width/2
                let checkOutline() =
                    let tabs = strip.rowTabs |> List.map(fun r -> r.Rectangle)
                    let row = tabs |> List.reduce(fun a b -> Rectangle.Union(a,b))
                    check (strip.outlineAt final=row) "The group border cut through the tabs beyond the dragged tab"
                for tab in [strip.lorder.head;List.last strip.lorder.list] do
                    strip.slide <- Some(tab,middle)
                    checkOutline()
                    strip.slide <- None
                let incoming = Tab 405n
                strip.beginSlide(incoming,fun () -> strip.addTab incoming; Some(incoming,middle))
                checkOutline()
                strip.slide <- None
                strip.removeTab incoming
                // Maximized tabs sit inside the border, including the collapsed hover target.
                let inside = Rect(Pt(final.X,final.Y-1),Sz(w,height))
                strip.setPlacement({bounds=inside;showInside=true},frame=body 120)
                for collapsed in [false;true] do
                    strip.isShrunk <- collapsed
                    let row = strip.outlineAt Rectangle.Empty
                    let x = row.Left+row.Width/2
                    check (row.Contains(x,0)) "Inside tabs lost their overlap with the top edge"
                    use image = GroupBorder.renderBehindTabs final.Size Color.Blue 11 0 row
                    check (image.GetPixel(x,0).A=0uy && image.GetPixel(x,h-1).A=255uy)
                          "The border covered the header or lost its opposite edge"
                    if collapsed then
                        check (image.GetPixel(x,Dpi.scale 6).A=255uy) "Collapsed tabs cut out the whole border"
                printfn "PERF joined drag %dx%d dpi=%d median=%.3fms p95=%.3fms max=%.3fms redraws=%d" w h dpi timings.[60] timings.[114] timings.[119] (frame.bitmapUploads-1)
            finally strip.destroy()
        // AltCover instruments TabShadow's per-pixel loop (~12x slower); keep a representative
        // matrix under coverage so every branch executes without exceeding the suite budget.
        let dragCases =
            if TestInit.isCoverage then
                [ 96, ["landscape",1600,900; "tall",1080,2400], [TabDockTop;TabDockLeft], [2;10]
                  144, ["landscape",1600,900], [TabDockTop;TabDockLeft], [2] ]
            else
                [ for dpi in [96;144;192] ->
                    dpi, ["landscape",1600,900; "portrait",900,1600; "tall",1080,2400], [TabDockTop;TabDockLeft], [2;10;20] ]
        for dpi,shapes,docks,tabCounts in dragCases do
            Dpi.set dpi
            for label,width,height in shapes do
                for dock in docks do
                    for tabs in tabCounts do
                        let strip = new TabStrip(dragMonitor)
                        try
                            strip.setTabAppearance(ThemeService.currentAppearance().scaled)
                            strip.setDefaultAlignment "Left"
                            strip.dock <- dock
                            for id in 1..tabs do strip.addTab(Tab(IntPtr(300+id)))
                            let size = Dpi.scaleSize(if dock=TabDockTop then Sz(width,28) else Sz(220,height))
                            if dock=TabDockLeft then strip.columnSpan <- (0,size.height)
                            let place i = { bounds=Rect(Pt(-20000+i%31*3,-20000+i%47*2),size); showInside=false }
                            strip.setPlacement(place 0)
                            strip.visible <- true
                            let shadow = dragOs.windowsInZorder.list |> List.find(fun w -> w.parent.hwnd=strip.hwnd && w.hasStyleEx WindowsExtendedStyles.WS_EX_LAYERED)
                            let initialOffset = shadow.location.sub(strip.bounds.location)
                            let order = strip.lorder.list
                            for visible in [true;false] do
                                strip.visible <- visible
                                // Warm native paths before measuring; timings are observations, not machine-specific assertions.
                                for i in 0..9 do strip.setPlacement(place i)
                                let before = frames strip
                                let timings = Array.init 120 (fun i ->
                                    let started = Diagnostics.Stopwatch.GetTimestamp()
                                    strip.setPlacement(place (i+10))
                                    float(Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/float Diagnostics.Stopwatch.Frequency)
                                Array.sortInPlace timings
                                check (frames strip=before) "Simulated title-bar drag regenerated strip pixels"
                                check (strip.lorder.list=order) "Simulated title-bar drag reordered tabs"
                                if visible then
                                    check (strip.bounds.location=(place 129).bounds.location) "Tall strip failed to follow the final drag position"
                                    check (shadow.isVisible && shadow.location.sub(strip.bounds.location)=initialOffset) "Tall strip lost its shadow offset during dragging"
                                else check (not shadow.isVisible) "Hidden drag mode left the shadow visible"
                                printfn "PERF simulated-drag %s dpi=%d dock=%A tabs=%d visible=%b median=%.3fms p95=%.3fms max=%.3fms redraws=%d"
                                    label dpi dock tabs visible timings.[60] timings.[114] timings.[119] (frames strip-before)
                            strip.visible <- true
                            check (dragOs.windowFromHwnd(strip.hwnd).isVisible && shadow.isVisible) "Drag comparison failed to restore strip and shadow"
                        finally strip.destroy()
        check (dragOs.foreground.hwnd=foregroundBeforeDrag) "Simulated title-bar dragging changed foreground"
        Dpi.set originalDpi
        // Moving the tabs to another edge draws nothing at the old place and size, where the
        // other edge's strip stood: it showed as a flash of the new direction there.
        do
            let strip = new TabStrip(dragMonitor)
            try
                strip.setTabAppearance(ThemeService.currentAppearance().scaled)
                for id in 1..3 do strip.addTab(Tab(IntPtr(400+id)))
                let row = Dpi.scaleSize(Sz(600,28))
                let column = Dpi.scaleSize(Sz(220,300))
                let at = Pt(-19000,-19000)
                strip.setPlacement({ bounds=Rect(at,row); showInside=false })
                strip.visible <- true
                for edge in [TabDockLeft;TabDockBottom;TabDockTop] do
                    let drawnBeforePlaced = ref -1L
                    let before = frames strip
                    use _placed = strip.dockChanged.Subscribe(fun () -> drawnBeforePlaced.Value <- frames strip)
                    strip.dock <- edge
                    check (drawnBeforePlaced.Value=before) (sprintf "A strip drew itself for %A before it was placed there" edge)
                    strip.setPlacement({ bounds=Rect(at,(if edge=TabDockLeft then column else row)); showInside=false })
                    // The painting still hears every change after the edge changed: it listens only
                    // to what it last read, so a pause that skipped reading left drags unpainted.
                    let drawn = frames strip
                    strip.opacity <- 60
                    check (frames strip>drawn) (sprintf "A strip at %A stopped repainting after its edge changed" edge)
                    strip.opacity <- 100
            finally strip.destroy()
        // The topmost cover leaves live tabs visible and follows their native geometry.
        do
            let frame = Rect(Pt(-1200,100),Sz(600,400))
            use strip = new Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,
                                 StartPosition=FormStartPosition.Manual)
            strip.Bounds <- Rectangle(-1100,100,300,30)
            strip.Show()
            use cover = new SplitTransition(frame,[],durationMs=5000,strip=strip.Handle)
            check (cover.start()) "Transition fixture did not start"
            try
                let clearAt (x:int) (y:int) = not(cover.Bounds.Contains(Point(frame.x+x,frame.y+y)))
                check (clearAt 150 15 && not(clearAt 150 100)) "Transition covered the top tabs or cut away the app"
                for bounds,x,y in [Rectangle(-1200,130,90,300),40,100; Rectangle(-690,130,90,300),550,100] do
                    strip.Bounds <- bounds
                    let watch = Diagnostics.Stopwatch.StartNew()
                    while not(clearAt x y) && watch.ElapsedMilliseconds<1500L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                    check (clearAt x y && not(clearAt 150 15)) "Transition did not follow the strip to its side dock"
                strip.Hide()
                let watch = Diagnostics.Stopwatch.StartNew()
                while clearAt 550 100 && watch.ElapsedMilliseconds<1500L do
                    Application.DoEvents()
                    Threading.Thread.Sleep(5)
                check (not(clearAt 550 100)) "A hidden strip left a hole in the transition"
            finally
                cover.close()
                Application.DoEvents()
        use sideFull = new Bitmap(220,120)
        use sideBar = new Bitmap(4,120)
        for y in 0..119 do
            for x in 0..219 do sideFull.SetPixel(x,y,Color.FromArgb(255,x,y,50))
            for x in 0..3 do sideBar.SetPixel(x,y,Color.Blue)
        for anchoredRight in [false;true] do
            let mutable previousWidth = 0
            for reveal in [0.0;0.25;0.5;0.75;1.0] do
                let image,offset = TabReveal.sideFrame sideFull sideBar reveal anchoredRight
                use pixels = image.bitmap
                check (pixels.Width>=previousWidth && pixels.Height=sideFull.Height) "Side reveal changed row height or reversed direction"
                check (offset=(if anchoredRight then sideFull.Width-pixels.Width else 0)) "Side reveal left its attached window edge"
                if reveal>=0.5 then check (pixels.GetPixel(0,50)=sideFull.GetPixel(offset,50)) "Side reveal scaled tab contents instead of cropping them"
                if reveal=0.0 then check (pixels.Width=4 && pixels.GetPixel(0,50).ToArgb()=Color.Blue.ToArgb()) "Side reveal did not start at the collapsed edge"
                previousWidth <- pixels.Width
        for bar in [Theme.light.tabNormalBgColor;Theme.dark.tabNormalBgColor] do
            use source = new Bitmap(4,1)
            for x,color in [0,Color.Red;1,Color.White;2,Color.FromArgb(128,20,40,60);3,Color.Transparent] do source.SetPixel(x,0,color)
            use softened = TabDimming.render bar None source
            for x in 0..3 do
                check (softened.GetPixel(x,0).A=source.GetPixel(x,0).A) "Whole-strip dimming changed opacity or rounded-edge transparency"
            // The group's front tab is softened only part way, so it still tells itself apart.
            use kept = TabDimming.render bar (Some(Rectangle(0,0,1,1))) source
            let distance (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)
            let red = source.GetPixel(0,0)
            check (distance (kept.GetPixel(0,0)) red>0 && distance (kept.GetPixel(0,0)) red<distance (softened.GetPixel(0,0)) red)
                  "Dimming an inactive group did not soften its front tab part way"
            check (kept.GetPixel(1,0)=softened.GetPixel(1,0)) "Dimming an inactive group left its other tabs bright"        // A frame part way keeps each row where it sits in the full strip, from the window edge out.
        do
            use full = new Bitmap(8,10)
            use bar = new Bitmap(8,2)
            using (Graphics.FromImage(full)) (fun g -> g.Clear(Color.Red))
            using (Graphics.FromImage(bar)) (fun g -> g.Clear(Color.Blue))
            for direction in [TabUp;TabDown] do
                for reveal,height in [0.0,2;0.5,6;1.0,10] do
                    let image,offset = TabReveal.frame full bar reveal direction
                    try
                        check (image.height=height && offset=(if direction=TabUp then 10-height else 0))
                              (sprintf "Auto-hide frame at %.1f is %d tall at %d" reveal image.height offset)
                    finally image.bitmap.Dispose()
        let savedAppearance = api.appearance
        use explorerIcon =
            let fallback() = SystemIcons.Application.Clone() :?> Icon
            try
                Icon.ExtractAssociatedIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
                |> Option.ofObj |> Option.defaultWith fallback
            with _ -> fallback()
        use appIcon = Services.openIcon(ThemeService.appIconName)
        for mode,name in [LightTheme,"light";DarkTheme,"dark"] do
            api.updateAppearance(fun value -> {value with mode=mode})
            let mutable selected = 0
            let mutable closed = false
            use dot = MenuImages.colorDot 16 Color.CornflowerBlue
            let gutterSize = ThemeMenuRenderer.gutterSize()
            use swatch = MenuImages.colorTab gutterSize.Width gutterSize.Height (Theme.tabPalette true).[1] "Aa"
            check (swatch.GetPixel(swatch.Width/8,swatch.Height/2).ToArgb()=(Theme.tabPalette true).[1].ToArgb() &&
                   swatch.GetPixel(0,0).A=0uy && swatch.GetPixel(0,swatch.Height-1).A=0uy)
                  "A tab colour swatch is not a rounded swatch in that colour"
            let command flags image text = CmiRegular({text=text;image=image;flags=List2(flags);click=fun () -> selected <- selected+1})
            do
                let side = Dpi.scale 19
                use preview = new Bitmap(side,side)
                using (Graphics.FromImage preview) (fun g -> g.Clear Color.Magenta)
                let layout = command [MenuItemFlags.inlineImage; MenuFlags.MF_CHECKED] (Some(Img preview)) "Custom icon as main"
                use icons = new ThemedContextMenu(List2([command [] None "Windows icons"; layout]),ignore)
                icons.Show(Point(40,40))
                Application.DoEvents()
                use rendered = new Bitmap(icons.Width,icons.Height)
                icons.DrawToBitmap(rendered,Rectangle(Point.Empty,icons.Size))
                rendered.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "menu-icon-%s.png" name),Imaging.ImageFormat.Png)
                let row = icons.Items.[1] :?> ToolStripMenuItem
                let firstInk (item:ToolStripItem) =
                    let y = item.Bounds.Top+item.Height/2
                    let surface = rendered.GetPixel(icons.Width-6,y)
                    [3..icons.Width-4] |> List.find(fun x ->
                        [y-side/2..y+side/2-1] |> List.exists(fun y -> rendered.GetPixel(x,y)<>surface))
                let left = firstInk icons.Items.[0]
                let ink = firstInk row
                let middle = row.Bounds.Top+row.Height/2
                let imageLeft = [0..icons.Width-1] |> List.find(fun x -> rendered.GetPixel(x,middle).ToArgb()=Color.Magenta.ToArgb())
                check (row.Checked && ink<imageLeft && abs(left-imageLeft)<=Dpi.scale 3)
                      (sprintf "Layout image at %d should align with text at %d and leave the check at %d" imageLeft left ink)
                icons.Close()
            let mutable loads = 0
            use deferred = new ThemedContextMenu(List2([CmiDeferred("Move",fun _ ->
                loads <- loads+1
                [command [] None "Target"; CmiDeferred("Icons",fun _ -> [command [] None "Icon"])])]),ignore)
            let move = deferred.Items.[0] :?> ToolStripMenuItem
            check (loads=0) "Building the parent menu queried move targets"
            move.ShowDropDown()
            move.HideDropDown()
            move.ShowDropDown()
            check (loads=1 && move.DropDownItems.[0].Text="Target") "Opening the move submenu did not load its targets exactly once"
            let timer = typeof<ThemedContextMenu>.GetField("hoverOpen",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(deferred) :?> Timer
            let mouseEnter = typeof<ToolStripItem>.GetMethod("HandleMouseEnter",BindingFlags.Instance ||| BindingFlags.NonPublic)
            mouseEnter.Invoke(move.DropDownItems.[1],[|box EventArgs.Empty|]) |> ignore
            check (timer.Interval>=300) "Crossing an icon submenu starts preview loading too soon"
            mouseEnter.Invoke(move.DropDownItems.[0],[|box EventArgs.Empty|]) |> ignore
            check (timer.Interval=120) "An ordinary item inherited the icon preview delay"
            move.HideDropDown()
            let entries = List2([command [] None "Open new tab\tCtrl+Alt+N";
                                 command [MenuFlags.MF_CHECKED] None "Checked";
                                 CmiSection("Section");
                                 CmiPopUp({text="Tab color";image=None;items=List2([command [MenuFlags.MF_CHECKED] (Some(Img(dot))) "Blue";command [MenuFlags.MF_DISABLED] None "Disabled"
                                                                                    command [MenuFlags.MF_CHECKED] (Some(Img(swatch))) "Mustard"])})])
            use menu = new ThemedContextMenu(entries,fun () -> closed <- true)
            let first = menu.Items.[0] :?> ToolStripMenuItem
            let nested = menu.Items.[3] :?> ToolStripMenuItem
            let colour = nested.DropDownItems.[0] :?> ToolStripMenuItem
            let section = menu.Items.[2] :?> ToolStripSeparator
            check (section.Text="Section" && not section.CanSelect) "Menu scope heading is missing or selectable"
            check (first.ShortcutKeyDisplayString="Ctrl+Alt+N" && first.Text="Open new tab") "Themed menu lost its shortcut column"
            check (colour.Checked && not nested.DropDownItems.[1].Enabled) "Themed submenu lost checked or disabled state"
            check (not(Object.ReferenceEquals(colour.Image,dot))) "Themed menu retained a caller-owned image"
            nested.DropDown.PerformLayout()
            let gutter = typeof<ToolStripDropDownMenu>.GetField("imageRectangle",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
            check ((gutter.GetValue(nested.DropDown) :?> Rectangle).Width=swatch.Width) "The tab colour menu squeezed its swatches square"
            // Every menu keeps the same gutter, so labels line up from the menu to its submenus.
            menu.PerformLayout()
            check ((gutter.GetValue(menu) :?> Rectangle).Width=(gutter.GetValue(nested.DropDown) :?> Rectangle).Width)
                  (sprintf "The menu and its submenu have gutters of different widths: %A and %A, scaling %A" (gutter.GetValue(menu)) (gutter.GetValue(nested.DropDown)) menu.ImageScalingSize)
            // The chosen colour's swatch is the caller's, left as it is: its tick is in the swatch,
            // in the gutter with the other ticks, and no room is kept after the name.
            let mustard = nested.DropDownItems.[2] :?> ToolStripMenuItem
            // Inside the swatch's edge, whose blended pixels a copy may round.
            let same = seq { for x in 0..swatch.Width-1 do for y in 0..swatch.Height-1 -> swatch.GetPixel(x,y).A<255uy || (mustard.Image :?> Bitmap).GetPixel(x,y)=swatch.GetPixel(x,y) } |> Seq.forall id
            check (mustard.Checked && same) "The chosen colour's swatch was drawn over"
            check (mustard.Padding.Right=colour.Padding.Right) "The chosen colour's item keeps room after the name for a tick"
            check (mustard.Font.Bold && not (nested.DropDownItems.[1] :?> ToolStripMenuItem).Font.Bold) "The chosen colour's name is not bold, or every name is"
            use chosen = MenuImages.colorTabChosen gutterSize.Width gutterSize.Height (Theme.tabPalette true).[1]
            // White at the ring on its edge and at the tick, the colour between, still clear at the corner.
            let white (pixel:Color) = pixel.R>200uy && pixel.G>200uy && pixel.B>200uy && pixel.A>150uy
            let edge = chosen.GetPixel(chosen.Width/2,0)
            let vertex = chosen.GetPixel(int(float32 chosen.Width*0.45f),int(float32 chosen.Height*0.70f))
            let within = chosen.GetPixel(chosen.Width/5,chosen.Height/2)
            check (white edge && white vertex && within.ToArgb()=(Theme.tabPalette true).[1].ToArgb() && chosen.GetPixel(0,0).A=0uy)
                  "A chosen colour's swatch is not its colour with a white tick inside a white ring"
            check (colour.Image.Width=colour.Image.Height && (colour.Image :?> Bitmap).GetPixel(colour.Image.Width/2,colour.Image.Height/2)<>dot.GetPixel(dot.Width/2,dot.Height/2))
                  "A chosen item's square image lost its mark"
            // A menu's tick is a stroke heavier than the icon font's hairline.
            do
                let em = MenuTick.size()
                use tick = new Bitmap(em+4,em+4)
                using (Graphics.FromImage(tick)) (fun g -> g.Clear(Color.White); MenuTick.draw g (RectangleF(2.0f,2.0f,float32 em,float32 em)) Color.Black)
                let rows = [for y in 0..tick.Height-1 -> [for x in 0..tick.Width-1 do if tick.GetPixel(x,y).R<128uy then yield x]]
                let thickest = rows |> List.map List.length |> List.max
                check (thickest>=Dpi.scale 2) "The menu tick is a hairline"
            for side in [16;20;24;32] do
                use source = new Bitmap(side,side)
                using (Graphics.FromImage(source)) (fun g -> g.Clear(Color.Black))
                use marked = MenuImages.checkedCopy source
                let ink = [for x in 0..side-1 do for y in 0..side-1 do if marked.GetPixel(x,y).R>128uy then yield x,y]
                let centered axis =
                    let coords = ink |> List.map axis
                    abs (List.min coords + List.max coords - (side-1))<=1
                check (marked.Size=source.Size && not ink.IsEmpty && centered fst && centered snd &&
                       ink |> List.forall(fun (x,y) -> x>=side/5 && x<side-side/5 && y>=side/5 && y<side-side/5))
                    "A checked menu dot lost its centered tick or padding"
            dot.Dispose()
            menu.Show(Point(40,40))
            Application.DoEvents()
            check (OpenMenus.any()) "An open menu was not counted, so a title tip could cover it"
            check (section.Height>=section.Font.Height+Dpi.scale 8) "Menu scope heading clips its text"
            use screenshot = new Bitmap(menu.Width,menu.Height)
            menu.DrawToBitmap(screenshot,Rectangle(Point.Empty,menu.Size))
            screenshot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "menu-scope-%s.png" name),Imaging.ImageFormat.Png)
            // A checked item's tick is the settings' drop-down tick: in the accent, not the text.
            if not SystemInformation.HighContrast then
                let p = SettingsColors.current()
                let ticked = (menu.Items.[1] :?> ToolStripMenuItem).Bounds
                let distance (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)
                // Within the gutter alone: the item's text starts right after it.
                let mark = gutter.GetValue(menu) :?> Rectangle
                let ink = [for y in ticked.Top+2..ticked.Bottom-3 do for x in mark.Left..mark.Right-1 -> screenshot.GetPixel(x,y)] |> List.maxBy (distance p.surface)
                // Its fullest pixel, blended with the menu at small sizes where the glyph is thin:
                // nearer the accent than the text, and well off the menu's own colour.
                check (distance ink p.accentText<distance ink p.text && distance ink p.surface>60)
                      (sprintf "A checked menu item's tick is %A in the %s theme, not the accent %A" ink name p.accentText)
            // Pointing at an item with a submenu opens it after a short pause of our own, not the
            // Windows menu delay through WinForms' timer, which a menu of an app behind could lose.
            // The pointer entering an item, as WinForms reports it: HandleMouseEnter raises MouseEnter.
            let enter = typeof<ToolStripItem>.GetMethod("HandleMouseEnter",BindingFlags.Instance ||| BindingFlags.NonPublic)
            let centre (item:ToolStripItem) = item.Owner.RectangleToScreen(item.Bounds) |> fun r -> Point(r.X+r.Width/2,r.Y+r.Height/2)
            // UI Automation can read DropDown inside HandleMouseEnter to navigate focus. Check
            // our own hover handler does not create any, independently of that WinForms query.
            let dropDownField = typeof<ToolStripDropDownItem>.GetField("dropDown",BindingFlags.Instance ||| BindingFlags.NonPublic)
            let hover point =
                let plain =
                    menu.Items |> Seq.cast<ToolStripItem> |> Seq.choose(function
                        | :? ToolStripMenuItem as item when not item.HasDropDownItems -> Some(item,dropDownField.GetValue item)
                        | _ -> None) |> List.ofSeq
                menu.openHovered(point)
                for item,before in plain do
                    check (obj.ReferenceEquals(before,dropDownField.GetValue item) && not item.HasDropDownItems)
                          (sprintf "Hover created an empty submenu for %s" item.Text)
            enter.Invoke(nested,[|box EventArgs.Empty|]) |> ignore
            hover (Point(-30000,-30000))
            check (not nested.DropDown.Visible) "A submenu opened with the pointer no longer on its item"
            hover (centre nested)
            Application.DoEvents()
            check nested.DropDown.Visible "Pointing at an item with a submenu did not open it"
            enter.Invoke(first,[|box EventArgs.Empty|]) |> ignore
            hover (centre first)
            Application.DoEvents()
            check (not nested.DropDown.Visible) "Pointing at another item left a neighbour's submenu open"
            match dropDownField.GetValue first with
            | :? ToolStripDropDown as drop -> check (not drop.Visible) "Hover opened an empty submenu over a command"
            | _ -> ()
            nested.ShowDropDown()
            Application.DoEvents()
            menu.dismissOutside(nested.DropDown.PointToScreen(Point(10,10)))
            check (menu.Visible && nested.DropDown.Visible && not closed) "Clicking inside a submenu dismissed the menu"
            nested.HideDropDown()
            first.PerformClick()
            menu.Close()
            check (closed && selected=0 && not menu.IsDisposed) "Menu command or disposal ran inside the close event"
            check (not (OpenMenus.any())) "A closed menu still kept title tips away"
            let deadline = DateTime.UtcNow.AddSeconds(2.0)
            while not menu.IsDisposed && DateTime.UtcNow<deadline do
                Application.DoEvents()
                Threading.Thread.Sleep(5)
            check (menu.IsDisposed && selected=1) "Themed menu did not retire and dispatch its command once"
            // A tab menu with no room at the pointer turns left at it: below a row at the screen's
            // right edge rather than over its tabs, its top right corner at the pointer in a column.
            let area,size = Rectangle(0,0,1000,800),Size(250,600)
            check (ThemedContextMenu.placement area size (Point(100,20)) (Rectangle(0,0,1000,30))=Point(100,20)
                   && ThemedContextMenu.placement area size (Point(950,20)) (Rectangle(0,0,1000,30))=Point(700,30)
                   && ThemedContextMenu.placement area size (Point(950,100)) (Rectangle(900,0,100,800))=Point(700,100)
                   && ThemedContextMenu.placement area size (Point(950,700)) (Rectangle(900,0,100,800))=Point(700,100))
                  "A tab menu with no room at the pointer covered the strip's tabs or lost the pointer"
            let at = ThemedContextMenu.stackPlacement area (Size(230,112))
            let nearRight = Rectangle(830,40,120,30)
            let bar = Rectangle(0,40,1000,30)
            check (at TabDockTop bar nearRight=Point(770,70) && at TabDockBottom bar nearRight=Point(770,70)
                   && at TabDockTop (Rectangle(0,750,1000,30)) nearRight=Point(770,638)
                   && at TabDockBottom (Rectangle(0,500,1000,30)) nearRight=Point(770,388))
                  "Stack menu jumped away from a tab near the edge of a horizontal strip"
            let low = Rectangle(0,760,190,30)
            check (at TabDockLeft (Rectangle(0,0,200,800)) low=Point(200,688)
                   && at TabDockRight (Rectangle(700,0,200,800)) low=Point(470,688)
                   && at TabDockLeft (Rectangle(800,0,200,800)) low=Point(570,688))
                  "Stack menu covered the column or extended off screen"
            let monitor = Rectangle(0,0,Dpi.scale 1000,Dpi.scale 800)
            let column = Rectangle(Dpi.scale 410,0,Dpi.scale 190,monitor.Height)
            check (ThemedContextMenu.stackRoom area TabDockTop bar=area.Width &&
                   ThemedContextMenu.stackRoom monitor TabDockRight column=column.Left &&
                   ThemedContextMenu.stackRoom monitor TabDockLeft column=column.Left)
                  "A wide stack list did not use the available side of its monitor"
            let wideRow = Rectangle(300,375,650,30)
            check (ThemedContextMenu.placement area size (Point(700,390)) wideRow=Point(700,200)
                   && ThemedContextMenu.placement area size (Point(900,390)) wideRow=Point(650,200))
                  "A tall menu jumped to the far side of the tab row instead of staying by the click"
            use dismissed = new ThemedContextMenu(List2([command [] None "Cancel test"]),ignore)
            dismissed.Show(Point(40,40))
            Application.DoEvents()
            dismissed.dismissOutside(dismissed.PointToScreen(Point(10,10)))
            check dismissed.Visible "Clicking inside the main menu dismissed it"
            dismissed.dismissOutside(Point(dismissed.Right+100,dismissed.Bottom+100))
            check (not dismissed.Visible && selected=1) "Outside click failed to dismiss the menu or ran a command"
            let deadline = DateTime.UtcNow.AddSeconds(2.0)
            while not dismissed.IsDisposed && DateTime.UtcNow<deadline do
                Application.DoEvents()
                Threading.Thread.Sleep(5)
            check dismissed.IsDisposed "Outside-click dismissal leaked the menu"
            do
                use menu = new ThemedContextMenu(List2([command [] None "Escape test"]),ignore,fun _ -> true)
                menu.Show(Point(40,40))
                Application.DoEvents()
                let escape = EmptyPaneEscape()
                let press msg modified = escape.handle(msg,int Keys.Escape,modified,OpenMenus.dismissLatest)
                check (not (press WindowMessages.WM_KEYDOWN true)) "The menu took a modified Escape"
                check (not (press WindowMessages.WM_KEYDOWN false) && not (press WindowMessages.WM_KEYUP false) && menu.Visible)
                      "Releasing a modifier let the menu steal a held Escape"
                check (press WindowMessages.WM_KEYDOWN false) "The foreground app received the menu's Escape"
                Application.DoEvents()
                check (not menu.Visible && selected=1 && not (OpenMenus.any())) "Escape left the menu open or ran its command"
                check (press WindowMessages.WM_KEYDOWN false && press WindowMessages.WM_KEYUP false) "A held Escape reached the app"
                check (not (press WindowMessages.WM_KEYDOWN false)) "A closed menu took the next Escape"
            // The click that opens a tab's menu also brings its window forward, and that can land
            // after the menu opened: the menu stays for its own windows, and goes for any other.
            for owned in [true;false] do
                use menu = new ThemedContextMenu(List2([command [] None "Focus test"]),ignore,fun _ -> owned)
                menu.Show(Point(40,40))
                Application.DoEvents()
                menu.Close(ToolStripDropDownCloseReason.AppFocusChange)
                Application.DoEvents()
                check (menu.Visible=owned) (if owned then "The tab's own window coming forward closed its menu" else "Another app taking the focus left the menu open")
                menu.Close(ToolStripDropDownCloseReason.AppClicked)
                Application.DoEvents()
                check (not menu.Visible) "A click outside no longer closes a menu kept through its window's activation"
            // A click on a submenu item closes the whole menu and runs its command at once, though
            // WinForms closes the menu as a focus change before the item's Click records the command.
            do
                let mutable ran = false
                let item = CmiRegular({text="Blue";image=None;flags=List2();click=fun () -> ran <- true})
                use menu = new ThemedContextMenu(List2([CmiPopUp({text="Tab color";image=None;items=List2([item])})]),ignore,fun _ -> true)
                menu.Show(Point(40,40))
                Application.DoEvents()
                let parent = menu.Items.[0] :?> ToolStripMenuItem
                parent.ShowDropDown()
                Application.DoEvents()
                let clicked = typeof<ToolStrip>.GetMethod("OnItemClicked",BindingFlags.Instance ||| BindingFlags.NonPublic)
                clicked.Invoke(parent.DropDown,[|box (ToolStripItemClickedEventArgs(parent.DropDownItems.[0]))|]) |> ignore
                if menu.Visible then menu.Close(ToolStripDropDownCloseReason.AppFocusChange)
                parent.DropDownItems.[0].PerformClick()
                let deadline = DateTime.UtcNow.AddSeconds(1.0)
                while not ran && DateTime.UtcNow<deadline do
                    Application.DoEvents()
                    Threading.Thread.Sleep(5)
                check (not menu.Visible && ran) "A click on a submenu item left the menu open and its command waiting"
            // An item that stays, such as a tab colour: chosen, it runs at once, the menu and its
            // submenu stay up, and the submenu shows its items built again, the colour now ticked.
            do
                let mutable picks = 0
                let build (_:ResizeArray<Img>) =
                    let flags = List2(MenuItemFlags.staysOpen :: (if picks>0 then [MenuFlags.MF_CHECKED] else []))
                    List2([CmiDeferred("Tab color",fun _ -> [CmiRegular({text=(if picks>0 then "Blue, chosen" else "Blue");image=None;flags=flags;click=fun () -> picks <- picks+1})])])
                use menu = new ThemedContextMenu(build (ResizeArray()),ignore,(fun _ -> true),rebuild=build)
                menu.Show(Point(40,40))
                Application.DoEvents()
                let parent = menu.Items.[0] :?> ToolStripMenuItem
                parent.ShowDropDown()
                Application.DoEvents()
                let clicked = typeof<ToolStrip>.GetMethod("OnItemClicked",BindingFlags.Instance ||| BindingFlags.NonPublic)
                clicked.Invoke(parent.DropDown,[|box (ToolStripItemClickedEventArgs(parent.DropDownItems.[0]))|]) |> ignore
                // The closes WinForms brings for a chosen item, which a staying one lets go.
                parent.DropDown.Close(ToolStripDropDownCloseReason.ItemClicked)
                menu.Close(ToolStripDropDownCloseReason.ItemClicked)
                parent.DropDownItems.[0].PerformClick()
                Application.DoEvents()
                let item = parent.DropDownItems.[0] :?> ToolStripMenuItem
                check (menu.Visible && parent.DropDown.Visible && picks=1 && item.Text="Blue, chosen" && item.Checked)
                      (sprintf "A staying item closed the menu (%b, submenu %b), ran %d times or was not built again (%s)" menu.Visible parent.DropDown.Visible picks item.Text)
                // Chosen again, as the item built again: still up, still counted.
                parent.DropDownItems.[0].PerformClick()
                Application.DoEvents()
                check (menu.Visible && picks=2) "A staying item built again no longer stays or runs"
                menu.Close(ToolStripDropDownCloseReason.CloseCalled)
                Application.DoEvents()
                check (not menu.Visible) "A menu kept up by a staying item could not be closed"
            // WinForms may own a menu by a window behind the current one; showing the menu must
            // not raise that window over the current one and its tabs.
            do
                let form() = new Form(ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                                      Location=Point(-20000,-20000),Size=Size(120,120))
                use lower = form()
                use upper = form()
                // Shown without activation, like the windows a tab strip's thread sees: none of them
                // is its own active window, which is what left WinForms with a stale owner.
                for window in [lower;upper] do WinUserApi.ShowWindow(window.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                let flags = SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE
                WinUserApi.SetWindowPos(lower.Handle,upper.Handle,0,0,0,0,flags) |> ignore
                let above (a:IntPtr) (b:IntPtr) =
                    let rec walk (h:IntPtr) = h<>IntPtr.Zero && (h=b || walk (WinUserApi.GetWindow(h,GetWindowConstants.GW_HWNDNEXT)))
                    walk (WinUserApi.GetWindow(a,GetWindowConstants.GW_HWNDNEXT))
                check (above upper.Handle lower.Handle) "Owner test windows are not stacked as set up"
                // The first menu on a thread records the window active then; later ones reused it.
                use first = new ThemedContextMenu(List2([command [] None "First"]),ignore)
                first.Show(lower.Handle,40,40)
                Application.DoEvents()
                first.Close()
                Application.DoEvents()
                WinUserApi.SetWindowPos(lower.Handle,upper.Handle,0,0,0,0,flags) |> ignore
                use menu = new ThemedContextMenu(List2([command [] None "Owner test"]),ignore)
                menu.Show(upper.Handle,40,40)
                Application.DoEvents()
                check (WinUserApi.GetWindow(menu.Handle,GetWindowConstants.GW_OWNER)=upper.Handle) "A tab menu is not owned by the strip it opened from"
                check (above upper.Handle lower.Handle) "Showing a tab menu raised another tab's window over the current window and its tabs"
                menu.Close()
                Application.DoEvents()
            do
                let side = Dpi.scale 16
                use folder = ThemedContextMenu.stackIcon explorerIcon
                use original = new Bitmap(side,side)
                using (Graphics.FromImage(original)) (fun g -> g.DrawIcon(explorerIcon,Rectangle(0,0,side,side)))
                check (folder.Size=original.Size &&
                       seq { for y in 0..side-1 do
                               for x in 0..side-1 -> folder.GetPixel(x,y)=original.GetPixel(x,y) }
                       |> Seq.forall id) "The menu replaced app icon colours with the text colour"
                let checkRows (stack:ThemedContextMenu) (shot:Bitmap) (current:int) =
                    let width = stack.ClientSize.Width
                    for item in stack.Items |> Seq.cast<ToolStripItem> do
                        let row = item.Bounds
                        let y = row.Top+row.Height/2
                        let right = width-Dpi.scale 7
                        check (row.Width=width && stack.GetItemAt(Point(right,y))=item &&
                               stack.GetItemAt(Point(right,row.Bottom-1))=item)
                              (sprintf "The right edge or gap of stack row %A is not clickable at width %d" row width)
                        if not SystemInformation.HighContrast && (item.Selected || item=stack.Items.[current]) then
                            let fill = shot.GetPixel(right,y)
                            check (fill=shot.GetPixel(Dpi.scale 7,y) && fill.ToArgb()<>stack.BackColor.ToArgb())
                                  "A short title cut off the stack highlight"
                            check (shot.GetPixel(width/2,row.Bottom-1).ToArgb()=stack.BackColor.ToArgb() &&
                                   shot.GetPixel(width/2,row.Top).ToArgb()=stack.BackColor.ToArgb())
                                  "The hovered and current stack rows run into one another"
                    if not SystemInformation.HighContrast then
                        let row = stack.Items.[current].Bounds
                        let surface = shot.GetPixel(width-Dpi.scale 32,row.Top+row.Height/2)
                        let hasTick =
                            seq { for x in width-Dpi.scale 28..width-Dpi.scale 8 do
                                    for y in row.Top+Dpi.scale 5..row.Bottom-Dpi.scale 5 -> shot.GetPixel(x,y) }
                            |> Seq.exists(fun c -> abs(int c.G-int surface.G)>70)
                        check hasTick "The window title pushed the stack checkmark outside the row"
                let width = Dpi.scale 230
                let longTitle = String.replicate 3 "Home - File Explorer with a very long window title "
                let windows = List2([command [MenuFlags.MF_CHECKED] (Some(Img(folder))) "cl - File Explorer"
                                     command [] (Some(Img(folder))) longTitle])
                use stack = new ThemedContextMenu(windows,ignore,stackWidth=width,animateStack=true)
                let preferred = stack.PreferredSize
                stack.Show(Point(40,40))
                if not SystemInformation.HighContrast then
                    check (stack.Opacity>0.0 && stack.Opacity<1.0) "Dropdown did not start fading in"
                    let deadline = DateTime.UtcNow.AddSeconds 2.
                    while stack.Opacity<1.0 && DateTime.UtcNow<deadline do
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                    check (stack.Opacity=1.0) "Dropdown did not finish fading in"
                Application.DoEvents()
                use shot = new Bitmap(stack.Width,stack.Height)
                stack.DrawToBitmap(shot,Rectangle(Point.Empty,stack.Size))
                shot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "stack-menu-%s.png" name),Imaging.ImageFormat.Png)
                let height = stack.Items.[0].Height
                check (stack.Width=Dpi.scale 420 && height>=Dpi.scale 26 && height<=max side stack.Font.Height+Dpi.scale 18)
                      (sprintf "Stack menu exceeded its width or row height at %A, row %d" stack.Size height)
                check (preferred=stack.Size) (sprintf "Stack placement used %A before showing at %A" preferred stack.Size)
                check (stack.ShowItemToolTips && stack.Items.[1].ToolTipText=stack.Items.[1].Text)
                      "The full name of a clipped window was unavailable"
                checkRows stack shot 0
                stack.Close()
                let deadline = DateTime.UtcNow.AddSeconds(2.0)
                while not stack.IsDisposed && DateTime.UtcNow<deadline do
                    Application.DoEvents()
                    Threading.Thread.Sleep(5)
                check stack.IsDisposed "The stack menu did not retire"
                // WinForms used to stop painting and hit testing at the longest short title.
                for kind,tab,room,title in ["short",230,600,"New Tab - Brave";"file",190,600,"A11-Audio-Seconds.csv";"side",200,224,longTitle] do
                    let windows = List2([command [] (Some(Img(folder))) title
                                         command [MenuFlags.MF_CHECKED] (Some(Img(folder))) "WindowTabs$"])
                    use list = new ThemedContextMenu(windows,ignore,stackWidth=Dpi.scale tab,stackRoom=Dpi.scale room)
                    let preferred = list.PreferredSize
                    list.Show(Point(40,40))
                    list.Items.[0].Select()
                    use view = new Bitmap(list.Width,list.Height)
                    list.DrawToBitmap(view,Rectangle(Point.Empty,list.Size))
                    view.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "stack-menu-%s-%s.png" kind name),Imaging.ImageFormat.Png)
                    check (preferred=list.Size && list.Items.[0].Selected) "The dropdown changed size on opening or lost hover"
                    checkRows list view 1
                    let hint = list.Items.[0].ToolTipText
                    match kind with
                    | "short" -> check (list.Width=Dpi.scale tab && String.IsNullOrEmpty hint) "Short titles widened the dropdown"
                    | "file" -> check (list.Width>Dpi.scale tab && list.Width<Dpi.scale 420 && String.IsNullOrEmpty hint)
                                      "A filename that fits on screen was truncated or still had a tooltip"
                    | _ -> check (list.Width=Dpi.scale room && hint=title) "A wide title escaped the side of the screen"
                    list.Close()
                    let deadline = DateTime.UtcNow.AddSeconds 2.
                    while not list.IsDisposed && DateTime.UtcNow<deadline do
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                    check list.IsDisposed "A stack dropdown did not retire"
        api.updateAppearance(fun _ -> savedAppearance)
        check (SettingsCatalog.shortcutDefault "numberLeader"=0x0446) "Tab selection must default to Alt+F"
        check (Theme.leastUsedColor [0;1;2;0;3]=5) "By-window allocation did not balance colours"
        check (Theme.tabColorOrder.Head=1 && (Theme.tabColorOrder |> List.skip 15)=[0;16;17] && (Theme.tabColorOrder |> List.sort)=[0..17]) "Colour menu must start with blue, end with grey, black and white and retain every stored index"
        check ((Theme.tabAllocationOrder |> List.sort)=[0..8] && List.last Theme.tabAllocationOrder=0) "Automatic allocation must use the eight most distinct colours, then grey"
        check (Theme.tabAllocationOrder |> List.take 3=[1;5;4]) "The first automatic colours are not blue, pink and green"
        // The menu's first group was ten colours, two of them never given automatically.
        check ((Theme.tabColorOrder |> List.take Theme.automaticColorCount |> List.sort)=(Theme.tabAllocationOrder |> List.filter((<>) 0) |> List.sort))
              "The colour menu's first group is not the automatic colours"
        for dark in [false;true] do
            let palette = Theme.tabPalette dark
            for a,b in Theme.tabAllocationOrder |> List.filter((<>) 0) |> List.pairwise do
                let distance = abs(palette.[a].GetHue()-palette.[b].GetHue())
                check (min distance (360.0f-distance)>50.0f) "Adjacent automatic colours have similar hues"
        check (Theme.leastUsedColor []=1) "The first window must use blue rather than grey"
        check (Theme.leastUsedColor [1..8]=0) "Grey must only be used after every coloured choice"
        check (Theme.leastUsedColor [0..8]=1) "The tenth window did not start the colours again"
        check (Theme.leastUsedColor ([0..8] @ [9..15])=1) "Colour allocation moved on to colours too close to the first eight"
        check ([for c in 'a'..'z' -> Theme.appColorIndex (string c + ".exe")] |> List.forall(fun index -> index>=0 && index<Theme.tabPaletteSize)) "App colour fell outside the palette"
        check (([for c in 'a'..'z' -> Theme.appColorIndex (string c + ".exe")] |> List.distinct).Length>8) "App colours did not use the second eight"
        check (Theme.appColorIndex "Editor.exe"=Theme.appColorIndex "EDITOR.EXE") "App colour hash changed with case"
        // The chromatic colours are deep enough for white text, so none may be named after a light colour.
        let names = Strings.Settings.tabColorNames |> Array.map(fun name -> name.en)
        check (["Yellow";"Cyan";"Lime";"Coral";"Lavender"] |> List.forall(fun light -> not(Array.contains light names)))
              "A deep tab colour is named after a light one"
        let colors = WindowTabColors()
        let a,b,c = IntPtr(1),IntPtr(2),IntPtr(3)
        let mutable peers = [a;b;c]
        let resolve hwnd remembered = colors.resolve hwnd "editor.exe" "ByWindow" remembered peers
        for hwnd in peers do
            check (colors.resolve hwnd "editor.exe" "Off" Map.empty peers=None) "Disabled automatic colours tint an existing window"
            check (colors.resolve hwnd "editor.exe" "ByApp" Map.empty peers=Some(PaletteColor(Theme.appColorIndex "editor.exe"))) "By-app mode stopped sharing an app's colour"
            check (colors.resolve hwnd "editor.exe" "ByWindow" Map.empty [hwnd]=Some(PaletteColor Theme.tabAllocationOrder.Head)) "Single-window previews did not start with blue"
        let first = resolve a Map.empty
        let existing = [first;resolve b Map.empty;resolve c Map.empty]
        check (existing=(Theme.tabAllocationOrder |> List.take 3 |> List.map(PaletteColor >> Some))) "A group did not start in alternating colour order"
        let other = [IntPtr(50);IntPtr(51);IntPtr(52)]
        let otherColors = other |> List.map(fun hwnd -> colors.resolve hwnd "editor.exe" "ByWindow" Map.empty other)
        check (otherColors=existing) "Another group did not restart the alternating colour order"
        peers <- [c;a;b]
        check ([resolve a Map.empty;resolve b Map.empty;resolve c Map.empty]=existing) "Dragging tabs changed their colours"
        peers <- [a;c]
        colors.remove b
        check (resolve a Map.empty=first && resolve c Map.empty=existing.[2]) "Closing a tab recoloured remaining tabs"
        peers <- [a;c;IntPtr(4)]
        check (resolve (IntPtr(4)) Map.empty=existing.[1]) "A new tab did not use the first available automatic colour"
        let red = CustomColor Color.Red
        colors.setOverride a (Some red)
        check (resolve a Map.empty=Some red) "Window colour was lost across groups"
        colors.setOverride a None
        check (resolve a Map.empty=first) "Clearing custom colour changed its automatic assignment"
        let transferred = colors.resolve c "editor.exe" "ByWindow" Map.empty (other @ [c])
        check (transferred=existing.[2]) "A transferred tab did not keep its colour"
        let palette = WindowTabColors()
        let all = [for id in 1..Theme.tabAllocationOrder.Length -> IntPtr(id)]
        let allocated = all |> List.map(fun hwnd -> palette.resolve hwnd "editor.exe" "ByWindow" Map.empty all)
        check ((allocated |> List.distinct).Length=Theme.tabAllocationOrder.Length) "Automatic colours repeat before every allocated colour is used"
        palette.remove (IntPtr(2))
        let replacement = all |> List.filter((<>) (IntPtr(2))) |> fun remaining -> remaining @ [IntPtr(100)]
        check (palette.resolve (IntPtr(100)) "editor.exe" "ByWindow" Map.empty replacement=allocated.[1]) "Closed windows do not release their automatic colour"
        let remembered = Map.ofList [@"C:\Apps\EDITOR.EXE","#00FF00"]
        let resolveAt path hwnd = colors.resolve hwnd path "ByWindow" remembered peers
        check (resolveAt @"D:\Updated\editor.exe" (IntPtr(999))=Some(CustomColor(Color.FromArgb(0,255,0)))) "Remembered application colours did not follow the exe to another directory"
        check (resolveAt @"c:\apps\editor.exe" a=Some(CustomColor(Color.FromArgb(0,255,0)))) "Remembered colour did not override automatic colour or depended on path case"
        check (resolveAt @"C:\Other\EDITOR.EXE" a=Some(CustomColor(Color.FromArgb(0,255,0)))) "Remembered colour did not apply to another installation of the same app"
        colors.setOverride a (Some red)
        check (resolveAt @"C:\Apps\EDITOR.EXE" a=Some red) "Remembered colour overrode window colour"
        // A group across apps with a colour of its own: it comes before the app's remembered
        // colour and the automatic ones, after a colour chosen for the tab itself.
        let group = Some(PaletteColor 3)
        colors.setOverride a None
        check (colors.resolveIn group a @"C:\Apps\EDITOR.EXE" "ByWindow" remembered peers=group) "A group's colour did not come before the app's remembered colour"
        check (colors.resolveIn group c "editor.exe" "Off" Map.empty peers=group) "A group's colour did not apply with automatic colours off"
        check (colors.resolveIn None c "editor.exe" "ByWindow" Map.empty peers=existing.[2]) "A group without a colour changed the automatic colours"
        colors.setOverride a (Some red)
        check (colors.resolveIn group a @"C:\Apps\EDITOR.EXE" "ByWindow" remembered peers=Some red) "A group's colour overrode the colour chosen for the tab"
        // Older settings include the originating executable. Both menu rules now span apps.
        let titled title color : TabTitleColor = { processPath = @"C:\Apps\Editor.exe"; title=title; matchType=TitleColors.exact; color=color }
        let titles = [titled "Budget" "#112233";titled "Notes" "palette:3"]
        let budget = Some(CustomColor(Color.FromArgb(17,34,51)))
        check (TitleColors.colorOf titles @"D:\Moved\EDITOR.EXE" "budget"=budget) "A title's colour depended on case or on the app's directory"
        check (TitleColors.colorOf titles "editor.exe" "Notes"=Some(PaletteColor 3)) "A title did not keep a palette colour"
        check (TitleColors.colorOf titles "other.exe" "Budget"=budget) "A legacy exact title stayed tied to one app"
        let contains = [{ (titled "Budget" "palette:3") with matchType=TitleColors.contains }]
        check (TitleColors.colorOf contains "other.exe" "Monthly budget"=Some(PaletteColor 3) &&
               TitleColors.matchingPart contains "Monthly budget"=Some "Budget" &&
               TitleColors.setPart contains "budget" None=[]) "A legacy Contains rule did not follow its title across apps"
        let overlap = TitleColors.setPart contains "Monthly" (Some(PaletteColor 4))
        let tied = TitleColors.setPart overlap "Reports" (Some(PaletteColor 5))
        let title = "Reports - monthly budget"
        let checkPart rules part color =
            check (TitleColors.colorOf rules "other.exe" title=Some(PaletteColor color) &&
                   TitleColors.matchingPart rules title=Some part)
                  ("Tab and menu should both use the longest matching part, then list order: "+part)
        checkPart overlap "Monthly" 4
        checkPart tied "Monthly" 4
        checkPart (List.rev tied) "Reports" 5
        checkPart (TitleColors.setPart tied "Monthly" None) "Reports" 5
        let withExact = TitleColors.set tied title (Some(PaletteColor 6))
        check (TitleColors.colorOf withExact "other.exe" title=Some(PaletteColor 6) &&
               TitleColors.matchingPart withExact title=Some "Monthly")
              "An exact title should override the colour but leave the longest part available to forget"
        check (TitleColors.colorOf titles "editor.exe" "Budget 2027"=None && TitleColors.colorOf titles "editor.exe" ""=None) "An exact title matched part of one, or none"
        let patterns = [{ titled "Budget" "palette:1" with matchType=1 };{ titled "(" "palette:2" with matchType=4 };titled "Budget 2027" "palette:4"]
        check (TitleColors.colorOf patterns "editor.exe" "Budget 2026"=Some(PaletteColor 1)) "The start of a title did not match, or an unusable pattern stopped the others"
        check (TitleColors.colorOf patterns "editor.exe" "Budget 2027"=Some(PaletteColor 4)) "An exact title did not come before a pattern"
        let another = { titled "Budget" "palette:5" with processPath="other.exe" }
        let conflicts = another::titles
        check (TitleColors.colorOf conflicts "editor.exe" "Budget"=Some(PaletteColor 5) &&
               TitleColors.colorOf conflicts "other.exe" "Budget"=Some(PaletteColor 5) &&
               TitleColors.set conflicts "Budget" None=titles) "Conflicting old rules did not keep their order"
        // Kept, changed and forgotten one title at a time.
        let changed = TitleColors.set titles "BUDGET" (Some(PaletteColor 6))
        check (changed.Length=2 && TitleColors.colorOf changed "editor.exe" "Budget"=Some(PaletteColor 6)) "Remembering a title again added a second colour for it"
        check (TitleColors.set titles "Budget" None=[titles.[1]]) "Forgetting a title's colour took another's"
        check (not (TitleColors.remembers patterns "Budget")) "A pattern counted as the colour remembered for its text"
        check (TitleColors.kept titles "budget"=budget && TitleColors.kept patterns "Budget 2026"=None) "The colour kept for a title was not that title's own"
        // The settings file: what cannot be used is left out and the rest stays.
        let root = Bemo.Json.JObject()
        root.["tabTitleColors"] <- TitleColors.write (titles @ patterns)
        check (TitleColors.read root=titles @ [patterns.[0];patterns.[2]]) "Title colours did not survive being saved"
        root.["tabTitleColors"] <- TitleColors.write conflicts
        check (TitleColors.read root=conflicts) "Loading old settings discarded a conflicting title rule"
        let shared = TitleColors.setPart [] "Project" (Some(PaletteColor 2))
        root.["tabTitleColors"] <- TitleColors.write shared
        check (TitleColors.read root=shared && shared.Head.processPath="") "New global rules require an executable path"
        let mixed = Bemo.Json.JObject.Parse "{\"tabTitleColors\":[5,{\"title\":\"A\"},{\"processPath\":\"a.exe\",\"title\":\"A\",\"color\":\"#nothex\"},{\"processPath\":\"a.exe\",\"title\":\"A\",\"color\":\"#010203\"}]}"
        check ((TitleColors.read mixed).Length=1) "One unusable title colour took the others with it"
        check ((TitleColors.read (Bemo.Json.JObject())).IsEmpty) "Settings from before title colours could not be read"
        // The display caption is shortened. Two native titles may differ only past that point.
        do
            let prefix = String('x',4096)
            use a = new Form(Text=prefix+"A")
            use b = new Form(Text=prefix+"B")
            let key = TabTitleColors.titleOf a.Handle
            root.["tabTitleColors"] <- TitleColors.write [titled key "palette:4"]
            let saved = TitleColors.read root
            check (key=a.Text && TitleColors.colorOf saved "editor.exe" a.Text=Some(PaletteColor 4) &&
                   TitleColors.colorOf saved "editor.exe" (TabTitleColors.titleOf b.Handle)=None)
                  "Distinct long titles collided or the full saved title was lost"
        let unrelated = [{titled "^(a+)+$" "palette:1" with matchType=4}]
        check ((TitleColors.forApp unrelated "other.exe").IsNone) "An unrelated app would run another app's regex"
        // A long list costs each title no more than a short one.
        let many = [for n in 1..5000 -> titled (sprintf "Window %d" n) "palette:1"]
        let lookup = (TitleColors.forApp many "editor.exe").Value
        lookup "Window 1" |> ignore
        let watch = Diagnostics.Stopwatch.StartNew()
        for n in 1..20000 do lookup (sprintf "Window %d" n) |> ignore
        check (watch.ElapsedMilliseconds<2000L) (sprintf "20000 title lookups among 5000 took %dms" watch.ElapsedMilliseconds)
        // Close tabs to the right: the tabs after one along the strip; none after the last, or for a tab not on it.
        check (TabOrder.after [1;2;3;4] 2=[3;4] && TabOrder.after [1;2;3] 3=[] && TabOrder.after [1;2;3] 9=[]) "The tabs after one are not the rest of the strip"
        // A Store app's frame never owns the strip, which took no clicks while it did; any other
        // window does, where the strip may share its input.
        check (not (StripOwner.mayOwn "ApplicationFrameWindow" true) && StripOwner.mayOwn "Chrome_WidgetWin_1" true && not (StripOwner.mayOwn "Notepad" false))
              "A Store app's frame may own the tab strip, or another window may not"
        let loads = ref 0
        let load() = loads.Value <- loads.Value+1; @"C:\Apps\Editor.exe"
        for _ in 1..3 do colors.path a load |> ignore
        check (loads.Value=1) "Process path was looked up again for the same window"
        colors.remove a
        check (colors.getOverride a=None) "Destroyed HWND retained custom colour"
        colors.path a load |> ignore
        check (loads.Value=2) "Destroyed HWND kept its process path"
        use swatch = new Bitmap(16,16)
        use ink = Graphics.FromImage(swatch)
        ink.Clear(Color.Red)
        let item = CmiRegular({text="Colour";image=Some(Img(swatch));flags=List2();click=ignore})
        let menus = List2([CmiPopUp({text="Colours";image=None;items=List2([item])})])
        let before,_,_,_ = RuntimeDiagnostics.resourceCounts()
        for _ in 1..100 do
            use menu = new NativeContextMenu(menus)
            check (menu.handle<>IntPtr.Zero) "Native colour menu was not created"
        let after,_,_,_ = RuntimeDiagnostics.resourceCounts()
        check (after-before<5) "Native colour menus leaked GDI bitmaps"
        let checkedItem = CmiRegular({text="Colour";image=Some(Img(swatch));flags=List2([MenuFlags.MF_CHECKED]);click=ignore})
        let before,_,_,_ = RuntimeDiagnostics.resourceCounts()
        for _ in 1..100 do
            use menu = new NativeContextMenu(List2([checkedItem]))
            check (menu.handle<>IntPtr.Zero) "Native checked colour menu was not created"
        let after,_,_,_ = RuntimeDiagnostics.resourceCounts()
        check (after-before<5) "Checked colour menus leaked GDI bitmaps"
        let leader = NumberLeaderState()
        let now = DateTime.UtcNow
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x32 3 "123456789" = (true,Some 1) && not leader.active) "Leader digit did not select and disarm"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x1B 3 "123456789" = (true,None) && not leader.active) "Escape did not cancel and consume"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x41 3 "123456789" = (false,None) && not leader.active) "Other key must cancel and pass through"
        leader.arm (IntPtr(1)) now
        check (leader.validate (IntPtr(1)) (now.AddSeconds(9.99))) "Leader expired before the ten-second selection window"
        check (not (leader.validate (IntPtr(1)) (now.AddSeconds(10.0)))) "Leader did not time out"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) (now.AddSeconds(9.0)) 0x32 3 "123456789"=(true,Some 1)) "A selection late in the ten-second window did not activate"
        leader.arm (IntPtr(1)) now
        check (not (leader.validate (IntPtr(2)) now)) "Leader survived foreground change"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x39 3 "123456789" = (true,None)) "Missing leader digit must be consumed without activation"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x62 3 "123456789" = (true,Some 1) && not leader.active) "Leader ignored a number-pad digit"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x4C 13 "ASDFGHJKL"=(true,None) && leader.active && leader.hintPrefix="L") "Overflow prefix ended tab selection"
        check (leader.key (IntPtr(1)) now 0x47 13 "ASDFGHJKL"=(true,Some 12)) "Last overflow tab was unreachable"
        let homeKeys = "ASDFGHJKL;"
        for count in [19;20;33;100;101] do
            let _,labels = NumberLeaderKeys.hints homeKeys count
            let expectedLength = if count<=100 then 2 else 3
            check (labels.Length=count && (labels |> Array.map String.length |> Array.max)=expectedLength)
                  "Home-row hints required an unnecessary key or lost a tab"
            check (labels |> Array.forall(fun label -> (labels |> Array.filter(fun other -> other.StartsWith(label,StringComparison.Ordinal))).Length=1))
                  "A completed hint was also the start of another hint"
        // Switching focus disarms the leader, but the captured key stays owned through release.
        for vk in [0x41;0xBA;0x1B] do
            let held = NumericShortcutCapture()
            leader.arm (IntPtr(1)) now
            let consumed,_ = leader.key (IntPtr(1)) now vk 10 "ASDFGHJKL;"
            check (consumed && held.handle(WindowMessages.WM_KEYDOWN,vk,Some 0)=(true,Some 0)) "Leader selection press leaked"
            for _ in 1..5 do
                let repeat,_ = leader.key (IntPtr(2)) now vk 10 "ASDFGHJKL;"
                check (not repeat && held.handle(WindowMessages.WM_KEYDOWN,vk,None)=(true,None)) "Held leader key leaked or activated twice after switching focus"
            check (held.handle(WindowMessages.WM_KEYUP,vk,None)=(true,None)) "Leader selection release leaked"
            check (held.handle(WindowMessages.WM_KEYDOWN,vk,None)=(false,None)) "A fresh press remained captured after release"
        // Esc beside an empty pane closes it and goes no further, its release and its repeats
        // with it; with a modifier held, or with no empty pane, it passes through.
        do
            let escape = EmptyPaneEscape()
            let closed = ref 0
            let pane present () = (if present then closed.Value <- closed.Value+1); present
            let down,up = WindowMessages.WM_KEYDOWN,WindowMessages.WM_KEYUP
            check (escape.handle(down,0x1B,false,pane true) && closed.Value=1) "Esc beside an empty pane did not close it"
            check (escape.handle(down,0x1B,false,pane true) && closed.Value=1) "A held Esc closed again or reached the app"
            check (escape.handle(up,0x1B,false,pane true)) "The release of the Esc that closed an empty pane reached the app"
            check (not(escape.handle(down,0x1B,false,pane false)) && not(escape.handle(up,0x1B,false,pane false))) "Esc with no empty pane was taken"
            check (not(escape.handle(down,0x1B,true,pane true)) && closed.Value=1) "Esc with a modifier closed an empty pane"
            check (not(escape.handle(up,0x1B,true,pane true))) "The release of an Esc let through was taken"
            check (not(escape.handle(down,0x41,false,pane true)) && closed.Value=1) "Another key closed an empty pane"
        check (NumberLeaderKeys.tryNormalize "asdfghjkl;"=Some "ASDFGHJKL;") "Home-row keys did not normalize"
        for value in ["";"AA";"aA";"A A";"ä¸­æ–‡";"!"] do
            check ((NumberLeaderKeys.tryNormalize value).IsNone) "Invalid or duplicate selection keys were accepted"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0xBA 10 "ASDFGHJKL;"=(true,Some 9)) "Home-row semicolon did not select the tenth tab"
        leader.arm (IntPtr(1)) now
        check (leader.key (IntPtr(1)) now 0x5A 26 "ABCDEFGHIJKLMNOPQRSTUVWXYZ"=(true,Some 25)) "Letter keys did not support tabs beyond nine"
        api.setValue("numberLeaderKeys",box "asdfghjkl;")
        check (api.getValue("numberLeaderKeys")=box "ASDFGHJKL;" && string api.root.["numberLeaderKeys"]="ASDFGHJKL;") "Selection keys failed to normalize and persist"
        let savedKeys = api.root.DeepClone() :?> Bemo.Json.JObject
        api.root <- savedKeys
        check (api.getValue("numberLeaderKeys")=box "ASDFGHJKL;") "Custom selection keys failed to round trip"
        api.root <- SettingsCatalog.resetRoot savedKeys false false
        check (api.getValue("numberLeaderKeys")=box "123456789") "Settings reset did not restore numeric selection keys"
        api.setValue("numberLeaderKeys",box "AA")
        check (api.getValue("numberLeaderKeys")=box "123456789") "Invalid persisted selection keys did not use the default"
        for dpi in [96;144] do
            Dpi.set dpi
            api.setValue("enableHoverActivate",box false)
            let clicks = ResizeArray<MouseButton * Tab * TabPart * MouseAction * Pt * Keys>()
            let closes,activations = ResizeArray<Tab>(),ResizeArray<Tab>()
            let monitor = { new ITabStripMonitor with
                                member _.tabClick args = clicks.Add(args)
                                member _.tabActivate tab = activations.Add(tab)
                                member _.tabClose tab = closes.Add(tab)
                                member _.tabMoved(_,_) = ()
                                member _.windowMsg _ = () }
            let a,b,c = Tab(IntPtr 101),Tab(IntPtr 102),Tab(IntPtr 103)
            let d,e,f = Tab(IntPtr 104),Tab(IntPtr 105),Tab(IntPtr 106)
            let appKey tab = if tab=a || tab=c then "A" elif tab=b || tab=d then "B" else ""
            let stacked = new TabStrip(monitor,appKey=appKey)
            try
                let appearance = {Theme.dark with tabStyle=FloatingTabs;tabHeight=28;tabNormalBgColor=Color.FromArgb(65,65,94)}.scaled
                stacked.setTabAppearance appearance
                stacked.activeIndicator <- "Side"
                for tab,text in [a,"cl - File Explorer";b,"WindowTabs$";c,"Home - File Explorer"] do
                    stacked.addTab tab
                    let icon = if tab=b then appIcon else explorerIcon
                    stacked.setTabInfo(tab,{stacked.tabInfo tab with text=text;iconSmall=icon})
                let saveStack name =
                    use image = (stacked.renderTs None).bitmap
                    image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","stack-"+name+".png"),Imaging.ImageFormat.Png)
                stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Dpi.scaleSize(Sz(640,28)));showInside=false})
                stacked.visible <- true
                let count() = stacked.tabSprites.count
                check (count()=3) "Stacking changed the default strip"
                stacked.stackMode <- "Dropdown"
                check (count()=2 && stacked.stackMembers a=[a;c] && stacked.rowTab a=stacked.rowTab c) "Dropdown lost a nonadjacent member"
                check (stacked.visibleTabs=[a;b] && stacked.lorder.list=[a;b;c])
                    "A folded stack exposed a hidden member or changed the original order"
                let compactHeight,compactWidth = stacked.columnContentHeight,stacked.rowContentWidth
                stacked.numberBadges <- true
                check (count()=3 && stacked.columnContentHeight>compactHeight && stacked.rowContentWidth>compactWidth)
                      "Number shortcuts kept folded tabs hidden or left the strip at its folded size"
                stacked.numberBadges <- false
                check (count()=2) "Ending number hints did not fold the stack"
                stacked.markTabs [a;b]
                check (stacked.visibleTabs=[a;b] && stacked.rowTab c=stacked.rowTab a) "Selecting visible tabs unfolded hidden members"
                stacked.markTabs []
                check (count()=2) "Clearing selection did not restore the stack"
                let menu = ResizeArray<Tab>()
                stacked.stackMenu.Add(fun (tab,_) -> menu.Add tab)
                let point = [0..Dpi.scale 640] |> List.map(fun x -> Pt(x,Dpi.scale 14)) |> List.find(fun pt -> stacked.tryHit pt=Some(a,TabStack))
                let checkHand() =
                    let handled = WinUserApi.SendMessage(stacked.hwnd,WindowMessages.WM_SETCURSOR,stacked.hwnd,IntPtr(1))
                    check (handled=IntPtr(1) && Cursor.Current.Handle=Cursors.Hand.Handle)
                          "Clicking the stack button restored the arrow until the next mouse move"
                for message in [WindowMessages.WM_MOUSEMOVE;WindowMessages.WM_LBUTTONDOWN;WindowMessages.WM_LBUTTONUP] do
                    WinUserApi.SendMessage(stacked.hwnd,message,IntPtr.Zero,IntPtr((point.y <<< 16) ||| point.x)) |> ignore
                    checkHand()
                check (List.ofSeq menu=[a] && clicks.Count=0 && closes.Count=0) "Stack badge did not open just the window menu"
                use hiddenPreview = (stacked.renderTs (Some c)).bitmap
                check ((snd stacked.tabSprites.head).id=a) "Generating a preview changed the visible stack member"
                let memberDrag tab =
                    let _,draw = stacked.dragTabs([tab],tab,separate=true)
                    (draw()).bitmap
                use hiddenMember = memberDrag c
                use shownMember = memberDrag a
                check (hiddenMember.Size=shownMember.Size &&
                       seq { for y in 0..hiddenMember.Height-1 do
                                for x in 0..hiddenMember.Width-1 -> hiddenMember.GetPixel(x,y)<>shownMember.GetPixel(x,y) }
                       |> Seq.exists id) "The dragged dropdown row borrowed the representative's title"
                stacked.zorder <- List2([c;b;a])
                use afterSelection = (stacked.renderTs None).bitmap
                check (hiddenPreview.Size=afterSelection.Size &&
                       seq { for y in 0..hiddenPreview.Height-1 do
                                for x in 0..hiddenPreview.Width-1 -> hiddenPreview.GetPixel(x,y)=afterSelection.GetPixel(x,y) }
                       |> Seq.forall id) "The taskbar preview showed the wrong stack member"
                check (stacked.stackMembers c=[a;c] && (snd stacked.tabSprites.head).id=c) "Stack did not follow activation"
                let carried,stacks = stacked.dragMembers [c]
                check (carried=[a;c] && stacks.Head.representative=c && stacks.Head.automatic)
                      "Dragging the second member left the first behind or reversed the stack"
                let grip,draw = stacked.dragTabs(carried,c)
                use floating = (draw()).bitmap
                check (grip=Pt.empty && floating.Width=(stacked.rowTab c).width)
                      "The floating image of a folded stack spread into individual windows"
                let infos = carried |> List.map(fun tab -> tab,stacked.tabInfo tab)
                let scene = stacked.carriedRowSprite(infos,[b;a;c],c,true,stacks=stacks)
                check (scene.lorder.list=[b;c] && (scene.tabs.find c).stack=Some(DropdownHead(2,false)) &&
                       stacked.lorder.list=[a;b;c]) "A folded preview changed its count, visible tab or real order"
                stacked.stackMode <- "Accordion"
                check (count()=2 && stacked.lorder.list=[a;b;c]) "Accordion opened the active app automatically"
                check ((stacked.stackReorder(c,Pt.empty)).IsNone) "A folded stack offered a member drag"
                let handles tabs = tabs |> List.map(fun (Tab hwnd) -> hwnd)
                let move tab places = stacked.stackMoveOrder(tab,places) |> Option.map (List.map Tab)
                check (move c 1=Some [b;a;c] && move a -1=None && move b -1=Some [b;a;c])
                      "A folded app stack moved by hidden windows instead of visible neighbours"
                stacked.toggleStack c
                check (stacked.visibleTabs=[a;c;b] && activations.Count=0) "Expanding did not preserve focus or arrange the members together"
                check (move c -1=Some [c;b;a] && move a 1=Some [c;b;a] && move c 1=None && move a -1=None)
                      "An open app stack let a step move another block or extract a member"
                let reorder = (stacked.stackReorder(c,Pt.empty)).Value
                let swap = (stacked.rowTab a).left+(stacked.rowTab a).width/2-(stacked.rowTab c).left
                check (reorder.orderAt(Pt(swap+1,0))=handles [a;b;c] && reorder.orderAt(Pt(swap,0))=handles [c;b;a] &&
                       reorder.orderAt(Pt(-4000,500))=handles [c;b;a] && reorder.orderAt(Pt.empty)=handles [a;b;c])
                      "Reordering an app stack crossed the wrong midpoint or moved an unrelated window"
                let inside = stacked.carriedRowSprite([c,stacked.tabInfo c],[c;b;a],c,true)
                check (inside.lorder.list=[c;a;b] && (inside.tabs.find c).stack=Some(AccordionHead(2,true)) &&
                       (inside.tabs.find a).stack=Some ExpandedMember && stacked.lorder.list=[a;b;c])
                      "Moving an app member lost the arrow or changed the live order during preview"
                let opened = stacked.rowTabs
                stacked.zorder <- List2([b;c;a])
                check (stacked.rowTabs=opened) "Leaving an open stack changed the layout"
                stacked.toggleStack a
                check (count()=2 && stacked.zorder.head=b) "Folding a background stack activated it"
                let folded = stacked.rowTabs
                api.setValue("enableHoverActivate",box true)
                let target = stacked.rowTab c
                let hover = target.location.sub(stacked.bounds.location).add(Pt(target.width/2,target.height/2))
                WinUserApi.SendMessage(stacked.hwnd,WindowMessages.WM_MOUSEMOVE,IntPtr.Zero,IntPtr((hover.y <<< 16) ||| hover.x)) |> ignore
                check (List.ofSeq activations=[c] && stacked.rowTabs=folded) "Hover activation moved the folded tabs"
                activations.Clear()
                api.setValue("enableHoverActivate",box false)
                stacked.zorder <- List2([a;b;c])
                check (stacked.rowTabs=folded && stacked.visibleTabs=[a;b]) "Switching to a hidden member expanded its stack"
                stacked.stackMode <- "Dropdown"
                stacked.beginSlide(c,fun () ->
                    check (count()=3) "A dragged member collapsed before locating its slide"
                    Some(c,0))
                check (count()=3) "An incoming tab had no independent slot"
                stacked.slide <- None
                check (count()=2) "Stack did not return after dropping"
                stacked.setTabInfo(c,{stacked.tabInfo c with isPinned=true})
                check (count()=3) "Pinned tab hidden in a stack"
                stacked.setTabInfo(c,{stacked.tabInfo c with isPinned=false; splitTrail=Some []})
                check (count()=3) "Split pane hidden in a stack"
                stacked.setTabInfo(c,{stacked.tabInfo c with splitTrail=None})
                WinUserApi.SendMessage(stacked.hwnd,WindowMessages.WM_MOUSELEAVE,IntPtr.Zero,IntPtr.Zero) |> ignore
                stacked.addTab e
                stacked.setTabInfo(e,{stacked.tabInfo e with text="Discord";iconSmall=SystemIcons.Information})
                stacked.moveTab(e,0)
                let firstPane,secondPane = stacked.tabInfo e,stacked.tabInfo b
                let (Tab owner) = e
                stacked.setTabInfo(e,{firstPane with splitOwner=owner;splitTrail=Some [Stacked,First]})
                stacked.setTabInfo(b,{secondPane with splitOwner=owner;splitTrail=Some [Stacked,Second]})
                stacked.moveTab(b,1)
                check (move c -1=Some [a;c;e;b]) "A folded stack stopped between the panes of a split on its left"
                stacked.moveTab(e,3)
                stacked.moveTab(b,3)
                check (move c 1=Some [e;b;a;c]) "A folded stack stopped between the panes of a split on its right"
                stacked.setTabInfo(e,firstPane)
                stacked.setTabInfo(b,secondPane)
                stacked.moveTab(e,0)
                stacked.moveTab(b,2)
                let placeStack inside =
                    let reserve = if inside then Theme.dark.tabIndentFlipped-Theme.dark.tabIndentNormal else 0
                    stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Dpi.scaleSize(Sz(816+reserve,28)));showInside=inside})
                placeStack false
                let targetPoint part =
                    let r = stacked.rowTab a
                    let p = r.location.sub(stacked.bounds.location)
                    [0..r.width-1] |> List.map (fun x -> p.add(Pt(x,r.height/2)))
                    |> List.find (fun pt -> stacked.tryHit pt=Some(a,part))
                let checkTargets () =
                    let action,icon,close = targetPoint TabStack,targetPoint TabIcon,targetPoint TabClose
                    check (action.x<icon.x && icon.x+Dpi.scale 24<close.x) "Stack action is next to Close"
                    action,close
                checkTargets() |> ignore
                saveStack "dropdown"
                stacked.stackMode <- "Accordion"
                let beforeOpen = stacked.rowTabs
                let leftTab,anchor = stacked.rowTab e,(stacked.rowTab a).left
                saveStack "accordion-folded"
                stacked.toggleStack a
                check (stacked.rowTab e=leftTab && (stacked.rowTab a).left=anchor)
                      "Expanding a centred stack moved the stack or the tab to its left"
                check (count()=4 && (stacked.rowTab c).right<=(stacked.rowTab b).left) "Nonadjacent members did not expand side by side"
                saveStack "accordion"
                let original = stacked.colorStyle
                stacked.setTabTint(e,Some(Color.FromArgb(15,103,126)))
                stacked.setTabTint(c,Some(Color.FromArgb(160,62,94)))
                for style in ["Fill";"Stripe"] do
                    stacked.colorStyle <- style
                    let colors() =
                        stacked.tabSprites.list |> List.choose(fun (_,tab) ->
                            if tab.id=e || tab.id=c then Some(tab.fillColor,tab.barColor,tab.stripeColor) else None)
                    let before = colors()
                    stacked.markTabs [e;c;b]
                    let selectedColors = colors()
                    check (selectedColors.Length=2 && selectedColors |> List.forall(fun (fill,_,stripe) ->
                               fill=(SettingsColors.current()).accent && stripe.IsNone))
                          "Selecting coloured tabs did not cover their fill or stripe with the selection highlight"
                    let tabs,stacks = stacked.dragMembers [e;c]
                    let preview = stacked.carriedRowSprite(tabs |> List.map(fun t -> t,stacked.tabInfo t),[b;e;a;c],c,true,stacks=stacks)
                    for t in [e;c] do
                        let info = preview.tabs.find t
                        check (info.tint.IsSome && info.bgColor=Some(SettingsColors.current().accent))
                              "The drag preview lost the selection highlight or the original colour"
                    check (stacked.tabSprites.list |> List.filter(fun (_,tab) -> tab.displayInfo.selected) |> List.length = 3)
                          "Coloured and plain tabs did not share their selection marks"
                    saveStack ("selected-"+style)
                    stacked.markTabs []
                    check (colors()=before) "Clearing selection changed a tab's colour"
                stacked.setTabAppearance({appearance with tabStyle=JoinedTabs})
                stacked.setTabTint(a,Some(Color.FromArgb(210,91,49)))
                stacked.setTabTint(b,Some(Color.FromArgb(64,128,90)))
                for inside in [false;true] do
                    placeStack inside
                    saveStack (if inside then "stripe-maximized" else "stripe-restored")
                    stacked.toggleStack a
                    saveStack (if inside then "stripe-folded-maximized" else "stripe-folded-restored")
                    stacked.toggleStack a
                stacked.setTabTint(a,None)
                stacked.setTabTint(b,None)
                stacked.setTabAppearance appearance
                stacked.colorStyle <- original
                stacked.setTabTint(e,None)
                stacked.setTabTint(c,None)
                placeStack true
                check (stacked.direction=TabDown) "Maximized stack kept its outside orientation"
                saveStack "accordion-maximized"
                let insideAnchor = (stacked.rowTab a).left
                stacked.toggleStack a
                check ((stacked.rowTab a).left=insideAnchor) "A maximized stack moved sideways on collapse"
                stacked.toggleStack a
                placeStack false
                let action,close = checkTargets()
                let send message (p:Pt) =
                    WinUserApi.SendMessage(stacked.hwnd,message,IntPtr.Zero,IntPtr((p.y <<< 16) ||| p.x)) |> ignore
                send WindowMessages.WM_LBUTTONDOWN action
                send WindowMessages.WM_LBUTTONUP close
                send WindowMessages.WM_LBUTTONDOWN close
                send WindowMessages.WM_LBUTTONUP action
                check (closes.Count=0 && count()=4) "Crossing between stack and Close triggered one of them"
                send WindowMessages.WM_LBUTTONDOWN action
                send WindowMessages.WM_LBUTTONUP action
                check (count()=3 && closes.Count=0 && stacked.rowTabs=beforeOpen) "Collapse did not restore the folded tab positions"
                let foldedAction,_ = checkTargets()
                let arrow = foldedAction.add(Pt(Dpi.scale 11,0))
                let badge = foldedAction.add(Pt(Dpi.scale 23,0))
                let foldedIcon = targetPoint TabIcon
                send WindowMessages.WM_MOUSEMOVE badge
                send WindowMessages.WM_LBUTTONDOWN badge
                send WindowMessages.WM_LBUTTONUP badge
                checkHand()
                check (count()=4 && stacked.tryHit badge=Some(a,TabStack) && targetPoint TabIcon=foldedIcon &&
                       (stacked.tabSprites.list |> List.exists(fun (_,tab) -> tab.id=a && tab.displayInfo.stack=Some(AccordionHead(2,true)))))
                      "Opening hid the count, moved the app icon or lost the pointer"
                send WindowMessages.WM_LBUTTONDBLCLK badge
                send WindowMessages.WM_LBUTTONUP badge
                checkHand()
                check (count()=3) "Clicking the count twice activated the icon under it"
                send WindowMessages.WM_MOUSEMOVE (targetPoint TabIcon)
                check (Cursor.Current.Handle=Cursors.Default.Handle) "The hand cursor followed the pointer out of the button"
                send WindowMessages.WM_LBUTTONDOWN arrow
                send WindowMessages.WM_LBUTTONUP arrow
                check (count()=4 && activations.Count=0 && stacked.tryHit arrow=Some(a,TabStack) && action=foldedAction)
                      "Expanding moved the arrow out from under the pointer or activated a member"
                send WindowMessages.WM_LBUTTONDBLCLK arrow
                send WindowMessages.WM_LBUTTONUP arrow
                check (stacked.rowTabs=beforeOpen && closes.Count=0) "Clicking the same point again failed to close the stack"
                let flags = BindingFlags.NonPublic ||| BindingFlags.Instance
                let painted() = typeof<TabStrip>.GetProperty("paintedStrip",flags).GetValue(stacked) :?> TabStripSprite<Tab>
                let step ms = typeof<TabStrip>.GetMethod("stepReorder",flags).Invoke(stacked,[|box ms|]) |> ignore
                let moving = typeof<TabStrip>.GetField("reorderTimer",flags).GetValue(stacked) :?> Timer
                TabReveal.forced <- Some true
                try
                    let start = (painted()).tabBounds a
                    let previous = (painted()).tabBounds e
                    stacked.toggleStack a
                    let last = (stacked.rowTab c).width
                    check (moving.Enabled && ((painted()).tabBounds c).Width<last) "An accordion jumped to its final width"
                    use preview = (stacked.renderTs (Some c)).bitmap
                    step 30.
                    let frame = painted()
                    let part = frame.tabBounds c
                    check (part.Width>1 && part.Width<last && (frame.tabBounds a).Left=start.Left &&
                           frame.tabBounds e=previous && stacked.tryHit arrow=Some(a,TabStack))
                          "Opening a stack moved its left edge or lost its arrow during the transition"
                    let center = part.Y+part.Height/2
                    let lead = frame.tabBounds a
                    let movingClose = [lead.Left..lead.Right-1] |> List.find(fun x -> frame.tryHit(Pt(x,center))=Some(a,TabClose))
                    let at = Pt(movingClose,center)
                    check (stacked.tryHit at<>Some(a,TabClose)) "A close button crossing the pointer accepted a click"
                    send WindowMessages.WM_LBUTTONDOWN at
                    send WindowMessages.WM_LBUTTONUP at
                    check (closes.Count=0) "A moving close button closed a member"
                    use shot = frame.render.bitmap
                    shot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","stack-opening.png"),Imaging.ImageFormat.Png)
                    stacked.toggleStack a
                    check ((painted()).tabBounds c=part) "Reversing the transition jumped to an endpoint"
                    step 20.
                    check (((painted()).tabBounds c).Width<part.Width) "A collapsing member did not shrink"
                    step 160.
                    check (not moving.Enabled && (painted()).tabBounds a=start && stacked.rowTabs=beforeOpen)
                          "Collapse did not stop or restore the original layout"
                    stacked.toggleStack a
                    let deadline = DateTime.UtcNow.AddSeconds(2.0)
                    while moving.Enabled && DateTime.UtcNow<deadline do
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                    check (not moving.Enabled && ((painted()).tabBounds c).Width=last) "The animation timer never settled"
                    stacked.toggleStack a
                    step 160.
                    let buttonMode = stacked.addButtonMode
                    for dock in [TabDockLeft;TabDockRight] do
                        stacked.dock <- dock
                        stacked.addButtonMode <- if dock=TabDockRight then "Always" else "Never"
                        let initial = Rect(Pt(-20000,-20000),Sz(Dpi.scale 210,stacked.columnContentHeight))
                        let mutable column = {folded=initial;top=initial.top-Dpi.scale 100;spare=Dpi.scale 200}
                        let place() =
                            stacked.setPlacement({bounds=column.bounds stacked.columnContentHeight;showInside=false},column=column)
                        use positioning = stacked.dockChanged.Subscribe(fun () -> place())
                        place()
                        let shot name =
                            use image = (painted()).render.bitmap
                            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "stack-%A-%s.png" dock name),Imaging.ImageFormat.Png)
                        let folded = painted()
                        let head,tail = folded.tabBounds a,folded.tabBounds b
                        let over = targetPoint TabStack
                        let press() =
                            send WindowMessages.WM_LBUTTONDOWN over
                            send WindowMessages.WM_LBUTTONUP over
                        shot "folded"
                        press()
                        check (moving.Enabled && (painted()).tabBounds b=tail && ((painted()).tabBounds c).Height=0)
                            "A vertical stack jumped straight to its expanded height"
                        step 30.
                        let opening = painted()
                        let revealed,following = opening.tabBounds c,opening.tabBounds b
                        let at = Pt(following.Left+following.Width/2,following.Top+following.Height/2)
                        let delta = following.Top-tail.Top
                        check (stacked.bounds.y=initial.y && stacked.bounds.height=initial.height+delta &&
                               opening.size=stacked.bounds.size && opening.scrollThumb.IsNone)
                            "The column surface or scrollbar jumped ahead of its moving rows"
                        if dock=TabDockRight then
                            let button (frame:TabStripSprite<Tab>) = frame.buttonPlacement.Value |> snd
                            let plus = button opening
                            let centre = Pt(plus.Left+plus.Width/2,plus.Top+plus.Height/2)
                            check (plus.Top=(button folded).Top+delta && stacked.tryHit centre=Some(a,TabNew))
                                "The add button lost its row while a stack was opening"
                        check (opening.tabBounds e=folded.tabBounds e && opening.tabBounds a=head &&
                               revealed.Top>head.Bottom && revealed.Height>0 && revealed.Height<head.Height &&
                               following.Top>tail.Top && following.Top<tail.Top+folded.rowStep &&
                               stacked.tryHit over=Some(a,TabStack) && stacked.tryHit at=Some(b,TabBackground))
                            "The column did not reveal members below the fixed head or lost the moving target"
                        shot "opening"
                        press()
                        check ((painted()).tabBounds b=following) "Reversing a side stack jumped to the full height"
                        step 20.
                        check (((painted()).tabBounds b).Top<following.Top) "A side stack did not slide back up"
                        step 160.
                        check (not moving.Enabled && (painted()).tabBounds b=tail && stacked.bounds=initial)
                            "A side stack never returned to its folded bounds"
                        press()
                        step 160.
                        check ((painted()).tabBounds a=head && ((painted()).tabBounds b).Top=tail.Top+folded.rowStep)
                            "The finished column moved its header or overlapped a following row"
                        shot "open"
                        press()
                        step 160.
                        column <- {column with spare=Dpi.scale 100}
                        place()
                        press()
                        step 30.
                        let image,origin = stacked.rowImage()
                        use surface = image.bitmap
                        check (stacked.bounds.bottom=initial.bottom && stacked.bounds.y<initial.y &&
                               stacked.bounds.location=origin && stacked.bounds.size.Size=surface.Size &&
                               stacked.tryHit over=Some(a,TabStack))
                            "At the lower edge the moving column, drag image and button did not agree"
                        press()
                        step 160.
                        TabReveal.forced <- Some false
                        press()
                        check (not moving.Enabled && stacked.bounds.height=initial.height+folded.rowStep)
                            "The side stack ignored reduced motion"
                        press()
                        TabReveal.forced <- Some true
                    stacked.addButtonMode <- buttonMode
                    stacked.dock <- TabDockTop
                    placeStack false
                finally TabReveal.forced <- Some false
                stacked.toggleStack a
                let _,close = checkTargets()
                send WindowMessages.WM_LBUTTONDOWN close
                send WindowMessages.WM_LBUTTONUP close
                check (List.ofSeq closes=[a]) "A deliberate close missed its expanded member"
                clicks.Clear()
                closes.Clear()
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                stacked.addTab d
                stacked.addTab f
                check (count()=5 && stacked.stackMembers b=[b;d]) "An inactive stack expanded or unknown applications folded together"
                let beforeSwitch = stacked.rowTabs
                stacked.zorder <- List2([d;e;c;b;a;f])
                check (stacked.rowTabs=beforeSwitch && stacked.stackMembers c=[a;c] && stacked.rowTab b=stacked.rowTab d)
                      "Switching stacks changed their expansion or positions"
                let leftGroup = [e;a;c] |> List.map stacked.rowTab
                let secondAnchor = (stacked.rowTab d).left
                stacked.toggleStack d
                check (stacked.visibleTabs=[e;a;c;b;d;f]) "Two stacks could not stay open together"
                check (([e;a;c] |> List.map stacked.rowTab)=leftGroup && (stacked.rowTab b).left=secondAnchor)
                      "Opening another stack shifted the first stack or the clicked slot"
                for dock in [TabDockTop;TabDockLeft] do
                    stacked.dock <- dock
                    let vertical = stacked.isVertical
                    let size = if vertical then Sz(210,320) else Sz(816,28)
                    stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Dpi.scaleSize size);showInside=false})
                    let join = stacked.stackJoinAt a
                    let at t quarter =
                        let r = stacked.rowTab t
                        if vertical then Pt(r.left+r.width/2,r.top+quarter*r.height/4)
                        else Pt(r.left+quarter*r.width/4,r.top+r.height/2)
                    for target,quarter,order in [b,1,[e;c;a;b;d;f];b,3,[e;c;b;a;d;f];d,1,[e;c;b;a;d;f];d,3,[e;c;b;d;a;f]] do
                        let pt = at target quarter
                        check (join pt=Some(b,handles order)) (sprintf "Wrong insertion in an open %A stack at %A: %A" dock pt (join pt))
                        let sprite = stacked.carriedRowSprite([a,stacked.tabInfo a],order,a,true,change=AddToStack([a],b))
                        let head = order.[2]
                        check (sprite.lorder.list=order && (sprite.tabs.find head).stack=Some(AccordionHead(3,true)) &&
                               (sprite.tabs.find c).stack.IsNone && (sprite.tabs.find order.[4]).stack=Some ExpandedMember)
                              "The cross-stack preview lost the old survivor or drew the destination folded"
                        check (join pt=Some(b,handles order) && stacked.stackGroups=[[a;c];[b;d]] &&
                               stacked.visibleTabs=[e;a;c;b;d;f]) "Previewing a join moved the hit target or changed the strip"
                    check ((join (at d 4)).IsNone && (join (at c 2)).IsNone && (join (at e 2)).IsNone)
                          "Joining a stack consumed an outer gap, same-stack reorder or ordinary tab"
                stacked.dock <- TabDockTop
                placeStack false
                stacked.toggleStack a
                check (stacked.visibleTabs=[e;c;b;d;f]) "Closing one stack folded its neighbour"
                let foldedTarget = stacked.rowTab c
                let centre = Pt(foldedTarget.left+foldedTarget.width/2,foldedTarget.top+foldedTarget.height/2)
                check ((stacked.stackJoinAt d centre).IsNone) "Dragging over a folded stack silently joined it"
                stacked.setStackStyle(a,StackDropdown)
                stacked.setStackStyle(b,StackAccordion)
                stacked.toggleStack c
                check (stacked.stackStyle c=Some StackDropdown && stacked.stackStyle d=Some StackAccordion &&
                       stacked.stackStyle e=None && stacked.visibleTabs=[e;c;b;d;f]) "A style leaked into a different stack"
                check (move c 1=Some [e;b;d;a;c;f] && move e 1=Some [a;e;b;c;d;f] &&
                       move d -1=Some [e;a;d;c;b;f] && move b -1=None && move d 1=None)
                      "Stepping among interleaved stacks changed a neighbour or the wrong member"
                let dragged,both = stacked.dragMembers [d;c;b]
                check (dragged=[a;c;b;d] && both.Length=2 && both.[1].isExpanded)
                      "Dragging two stacks duplicated a selected member or interleaved their windows"
                let moved,openStack = stacked.dragMembers [d]
                let scene = stacked.carriedRowSprite(moved |> List.map(fun t -> t,stacked.tabInfo t),[e;b;d;a;c;f],d,true,stacks=openStack)
                check (scene.lorder.list=[e;b;d;c;f] && (scene.tabs.find b).stack=Some(AccordionHead(2,true)) &&
                       (scene.tabs.find d).stack=Some ExpandedMember && (scene.tabs.find c).stack=Some(DropdownHead(2,false)))
                      "Dragging the second tab of an accordion unfolded or split its neighbour"
                for dock in [TabDockTop;TabDockLeft] do
                    stacked.dock <- dock
                    let vertical = stacked.isVertical
                    let size = if vertical then Sz(210,320) else Sz(816,28)
                    stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Dpi.scaleSize size);showInside=false})
                    let start (r:Rect) = if vertical then r.top else r.left
                    let finish (r:Rect) = if vertical then r.bottom else r.right
                    let origin = stacked.toScreen Pt.empty
                    let along = if vertical then origin.y else origin.x
                    let mid = (start (stacked.rowTab b)+finish (stacked.rowTab d)-2*along)/2
                    let held = stacked.rowTab e
                    let cross = mid-(finish held-start held)
                    stacked.beginSlide(e,fun () -> Some(e,cross-1))
                    check (stacked.movedTab=Some(e,1) && stacked.visibleTabs=[e;c;b;d;f])
                          (sprintf "The ordinary tab entered a stack before crossing its midpoint at %A: %A (mid=%d held=%A rows=%A)" dock stacked.movedTab mid held stacked.rowTabs)
                    stacked.slide <- Some(e,cross)
                    check (stacked.movedTab=Some(e,4) && finish (stacked.rowTab b)<=start (stacked.rowTab d))
                          (sprintf "The visual insertion slot did not map to the full order at %A: %A" dock stacked.movedTab)
                    let rest = [a;b;c;d;f] |> List.map stacked.rowTab
                    stacked.moveTab(stacked.movedTab.Value)
                    stacked.slide <- None
                    check (stacked.visibleTabs=[c;b;d;e;f] && rest=([a;b;c;d;f] |> List.map stacked.rowTab))
                          "The stack or a neighbour shifted away from the preview on release"
                    stacked.moveTab(e,0)
                stacked.dock <- TabDockTop
                placeStack false
                stacked.stackMode <- "Dropdown"
                check (stacked.visibleTabs=[e;c;b;d;f]) "Changing the default overrode an explicit accordion"
                stacked.setStackStyle(d,FollowStackSetting)
                check (stacked.visibleTabs=[e;c;d;f]) "Following the dropdown default left the stack open"
                stacked.setStackStyle(c,FollowStackSetting)
                stacked.stackMode <- "Off"
                let order = [e;a;b;c;d;f]
                check (count()=6 && stacked.lorder.list=order) "Two stacks changed the underlying order"
                let edit op = check (stacked.canEditStack op && stacked.editStack op) (sprintf "Stack edit failed: %A" op)
                let reject op = check (not (stacked.canEditStack op || stacked.editStack op)) (sprintf "Invalid stack edit: %A" op)
                reject (StackSelected [a])
                reject (StackSelected [b;b])
                reject (AddToStack([a],d))
                TabReveal.forced <- Some true
                try
                    for dock in [TabDockTop;TabDockLeft;TabDockRight] do
                        stacked.dock <- dock
                        let side = stacked.isVertical
                        if side then
                            stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Sz(Dpi.scale 210,stacked.columnContentHeight));showInside=false})
                        else placeStack false
                        let size (box:Rectangle) = if side then box.Height else box.Width
                        let original = painted()
                        stacked.toggleStackByApp()
                        let hidden = order |> List.filter(fun tab -> not (List.contains tab stacked.visibleTabs))
                        check (moving.Enabled && hidden.Length=2 && order |> List.forall(fun tab -> (painted()).tabBounds tab=original.tabBounds tab))
                            "Stack by app jumped to the folded slots"
                        step 36.
                        let frame = painted()
                        check (hidden |> List.forall(fun tab ->
                            let part = size (frame.tabBounds tab)
                            part>0 && part<size (original.tabBounds tab))) "Interleaved app stacks did not fold together"
                        if not side then
                            let slots = order |> List.map frame.tabBounds |> List.sortBy(fun box -> box.Left)
                            check (slots |> List.pairwise |> List.forall(fun (a,b) -> b.Left<=a.Right+1))
                                "Interleaved app stacks left a hole between tabs"
                        use image = frame.render.bitmap
                        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "stack-by-app-%A.png" dock),Imaging.ImageFormat.Png)
                        stacked.toggleStackByApp()
                        check (moving.Enabled && order |> List.forall(fun tab -> (painted()).tabBounds tab=frame.tabBounds tab))
                            "Reversing Stack by app jumped to an endpoint"
                        step 160.
                        check (not moving.Enabled && stacked.visibleTabs=order) "Unstacking did not stop on the full order"
                        edit (StackApp a)
                        step 40.
                        check (moving.Enabled && stacked.stackGroups=[[a;c]]) "The current-app switch missed its own animation"
                        step 160.
                        edit (UnstackApp c)
                        step 35.
                        check (moving.Enabled && stacked.visibleTabs=order) "Unstacking the current app jumped open"
                        step 160.
                finally
                    TabReveal.forced <- Some false
                    stacked.dock <- TabDockTop
                    placeStack false
                edit (StackApp a)
                check (not moving.Enabled) "The app switch ignored reduced motion"
                check (stacked.stackGroups=[[a;c]] && not stacked.stackByApp) "Local stacking affected another app"
                edit (UnstackApp c)
                check (stacked.stackGroups=[]) "Local stack survived its toggle"
                edit (StackApp a)
                edit (StackSelected [b;e])
                reject (UnstackApp b)
                stacked.toggleStackByApp()
                check (stacked.stackByApp && stacked.rowTab a=stacked.rowTab c) "Group did not adopt the local app stack"
                stacked.toggleStackByApp()
                check (stacked.stackGroups=[[e;b]]) "Group off kept a local app stack or lost a manual stack"
                edit (Unstack b)
                reject (StackApp e)
                check (not stacked.stackByApp && stacked.stackByAppChoice.IsNone) "A fresh group ignored global Off"
                stacked.toggleStackByApp()
                check (stacked.stackByApp && stacked.stackMode="Off" && stacked.stackGroups=[[a;c];[b;d]] &&
                       count()=4 && stacked.lorder.list=order)
                      "The group switch missed another app, changed the global mode or reordered windows"
                edit (UnstackApp a)
                check (stacked.stackGroups=[[b;d]]) "Local dissolve affected another app"
                edit (UnstackApp b)
                edit (StackApp c)
                check (stacked.stackGroups=[[a;c]] && not stacked.stackByApp) "Restoring one app restored another"
                edit (StackApp d)
                check (stacked.stackByApp && stacked.stackGroups=[[a;c];[b;d]]) "Local restore lost automatic grouping"
                stacked.setStackStyle(a,StackDropdown)
                stacked.toggleStack b
                stacked.toggleStackByApp()
                check (stacked.stackByAppChoice.IsNone && stacked.visibleTabs=order)
                      "Turning off the override left a stack hiding a tab"
                stacked.toggleStackByApp()
                check (count()=4 && stacked.stackStyle c=Some StackDropdown && stacked.rowTab b=stacked.rowTab d)
                      "Re-enabling the group lost its local style or reopened a stack"
                stacked.setStackStyle(a,FollowStackSetting)
                // Removing e dissolves a two-window manual stack. Its other member
                // b is once again eligible to fold with d during the preview itself.
                edit (StackSelected [e;b])
                stacked.toggleStack e
                let detach = RemoveFromStack [e]
                let preview = stacked.carriedRowSprite([e,stacked.tabInfo e],order,e,true,change=detach)
                check (stacked.stackMembers e=[e;b] && stacked.stackMembers d=[d])
                    "Previewing a detached member changed the live stacks"
                edit detach
                check (stacked.stackMembers b=[b;d] && stacked.stackMembers e=[e] && preview.lorder.list=stacked.visibleTabs)
                    "A manual stack's last member rejoined its app only after release"
                stacked.toggleStackByApp()
                edit (StackSelected [a;c])
                edit (StackSelected [e;b])
                check (stacked.stackGroups=[[e;b];[a;c]] && count()=4) "A mixed stack could not coexist with an app stack"
                reject (AddToStack([e],b))
                stacked.setStackStyle(e,StackDropdown)
                edit (AddToStack([f;d],b))
                check (stacked.stackStyle d=Some StackDropdown) "Added members did not inherit the stack's display choice"
                stacked.setStackStyle(f,StackAccordion)
                check (stacked.stackMembers e=[e;b;d;f] && count()=2) "Adding the selection lost windows or changed their order"
                // The active member is third in a column with room for two rows. Opening
                // should keep the head still, even while the viewport acquires a scrollbar.
                let oldButtonMode = stacked.addButtonMode
                stacked.addButtonMode <- "Never"
                stacked.dock <- TabDockLeft
                stacked.setPlacement({bounds=Rect(Pt(-20000,-20000),Sz(Dpi.scale 210,stacked.columnContentHeight));showInside=false})
                TabReveal.forced <- Some true
                try
                    let before = painted()
                    let top = (before.tabBounds d).Top
                    stacked.toggleStack d
                    step 18.
                    let early = painted()
                    check (early.scrollThumb.IsSome && early.scrollOffset=0 && (early.tabBounds e).Top=top &&
                           (early.tabBounds b).Height>0 && (early.tabBounds d).Height=0 && (early.tabBounds f).Height=0)
                        "A crowded stack skipped the first new member or scrolled away from the head"
                    step 160.
                    let full = painted()
                    check (full.scrollOffset=0 && (full.tabBounds e).Top=top && full.scrollMaximum=3*full.rowStep)
                        "Opening scrolled the active member into view and lost the stack button"
                    stacked.scrollColumnTo (full.rowStep*2)
                    stacked.toggleStack e
                    step 16.
                    let closing = painted()
                    check (closing.scrollOffset>0 && closing.scrollOffset<=closing.scrollMaximum)
                        "A collapsing stack snapped to the top of the scroll range"
                    stacked.toggleStack e
                    check ((painted()).tabBounds d=closing.tabBounds d) "A quick reversal dropped the scroll position"
                    step 160.
                    check ((painted()).scrollOffset=2*full.rowStep) "Reopening did not restore the visible member"
                finally
                    TabReveal.forced <- Some false
                    stacked.dock <- TabDockTop
                    stacked.addButtonMode <- oldButtonMode
                    placeStack false
                check (count()=5 && stacked.rowTab a=stacked.rowTab c) "A manual stack needs global auto-stacking"
                edit (RemoveFromStack [d;f])
                check (stacked.stackMembers e=[e;b] && count()=5) "Removing members changed another stack"
                edit (Unstack b)
                edit (Unstack c)
                check (stacked.visibleTabs=order && not stacked.hasStacks && stacked.stackStyles.IsEmpty) "Unstack did not restore the original strip"
                stacked.stackMode <- "Accordion"
                stacked.toggleStackByApp()
                stacked.stackMode <- "Dropdown"
                check (stacked.stackByAppChoice=Some false && stacked.visibleTabs=order)
                      "Changing the global style overrode a group that opted out"
                stacked.toggleStackByApp()
                check (stacked.stackByAppChoice.IsNone && stacked.stackGroups=[[a;c];[b;d]] && count()=4)
                      "The group switch failed to resume automatic stacking"
                stacked.stackMode <- "Accordion"
                stacked.setStackStyle(a,StackAccordion)
                stacked.toggleStack a
                edit (AddToStack([f],a))
                check (stacked.stackMembers a=[a;c;f] && stacked.rowTab a<>stacked.rowTab f && stacked.stackStyle f=Some StackAccordion)
                      "Adding to an open automatic stack hid its members or lost the override"
                stacked.setStackStyle(c,FollowStackSetting)
                stacked.stackMode <- "Dropdown"
                check (stacked.stackMembers f=[a;c;f] && count()=3) "A display-mode change lost a manual stack"
                stacked.setTabInfo(e,{stacked.tabInfo e with isPinned=true})
                edit (AddToStack([e],a))
                check (stacked.stackMembers e=[e;a;c;f] && (stacked.tabInfo e).isPinned)
                      "Explicitly including a pinned tab lost its pin"
                stacked.zorder <- List2([c;e;d;b;a;f])
                stacked.setStackStyle(c,StackAccordion)
                stacked.setTabInfo(d,{stacked.tabInfo d with isPinned=true})
                stacked.moveTab(d,1)
                for expanded in [false;true] do
                    if expanded then stacked.toggleStack c
                    stacked.beginSlide(b,fun () -> Some(b,0))
                    check (stacked.movedTab=Some(b,3) && (stacked.rowTab d).left>=(stacked.rowTab f).right)
                          "An ordinary tab crossed pinned slots when the stack showed an unpinned window"
                    stacked.slide <- None
                    stacked.beginSlide(d,fun () -> Some(d,Dpi.scale 1000))
                    check (stacked.movedTab=Some(d,1) && not (stacked.tabInfo c).isPinned)
                          "Sliding past a mixed stack moved a pinned window out of the pinned section"
                    stacked.slide <- None
                let within = (stacked.stackReorder(f,Pt.empty)).Value
                check (within.slots=set [a;c;f] && within.orderAt(Pt(-4000,0))=handles [e;d;f;b;a;c] &&
                       within.orderAt(Pt(4000,0))=handles stacked.lorder.list)
                      "Sorting a manual stack displaced a pinned member or a neighbouring stack"
                check (move a -1=None && move e 1=None && move f -1=Some [e;d;a;b;f;c])
                      "Stepping inside a mixed stack crossed the pin boundary"
                stacked.toggleStack c
                check (move c 1=Some [d;e;a;c;f;b] && move b -1=None)
                      "A mixed folded stack ignored its pinned leader"
                stacked.setStackStyle(c,FollowStackSetting)
                stacked.moveTab(d,4)
                stacked.setTabInfo(d,{stacked.tabInfo d with isPinned=false})
                stacked.zorder <- List2([d;e;c;b;a;f])
                edit (RemoveFromStack [e])
                stacked.setTabInfo(e,{stacked.tabInfo e with isPinned=false; splitTrail=Some []})
                reject (AddToStack([e],a))
                stacked.removeTab f
                reject (StackSelected [c;f])
                stacked.removeTab a
                check (stacked.stackMembers c=[c] && stacked.stackGroups=[[b;d]]) "Removing the penultimate member left a ghost stack"
                edit (Unstack b)
                check (not stacked.stackByApp && not stacked.hasStacks) "Dissolve left the group switch checked"
                stacked.toggleStackByApp()
                check (stacked.stackByApp && stacked.stackGroups=[[b;d]] && stacked.rowTab b=stacked.rowTab d)
                      "Rechecking Stack by app did not regroup dissolved members"
            finally stacked.destroy()
            let strip = new TabStrip(monitor)
            try
                strip.setTabAppearance(ThemeService.currentAppearance().scaled)
                strip.setDefaultAlignment "Left"
                for id in 1..5 do strip.addTab(Tab(IntPtr(100+id)))
                let size = Dpi.scaleSize(Sz(1000,28))
                let placement point size inside = {bounds=Rect(point,size);showInside=inside}
                let start = Pt(-20000,-20000)
                strip.setPlacement(placement start size false)
                strip.visible <- true
                let originalFill = (snd strip.tabSprites.head).fillColor
                let renderProperty = typeof<TabStrip>.GetProperty("render",BindingFlags.Instance ||| BindingFlags.NonPublic)
                let pixels() =
                    let image = renderProperty.GetValue(strip) :?> Img
                    try [| for y in 0..image.height-1 do for x in 0..image.width-1 do yield image.bitmap.GetPixel(x,y) |]
                    finally image.bitmap.Dispose()
                let bright = pixels()
                let brightFrames = frames strip
                strip.dimmed <- true
                let dimmedSprite = snd strip.tabSprites.head
                check (frames strip>brightFrames) "Dimming an inactive group did not repaint it"
                let dimmedFrames = frames strip
                for _ in 1..10 do strip.dimmed <- true
                check (frames strip=dimmedFrames) "Repeated inactive notifications repainted the whole strip"
                if not SystemInformation.HighContrast then
                    let dim = pixels()
                    check (dim.Length=bright.Length && Array.forall2(fun (a:Color) (b:Color) -> a.A=b.A) dim bright) "Inactive group became transparent"
                    check (Array.exists2(fun (a:Color) (b:Color) -> a.ToArgb()<>b.ToArgb()) dim bright) "Inactive group was not dimmed"
                    let revealed = typeof<TabStrip>.GetProperty("pointerRevealed",BindingFlags.Instance ||| BindingFlags.NonPublic)
                    revealed.SetValue(strip,box true)
                    check (pixels()=bright) "The pointer-revealed row washed out before finishing auto-hide"
                    revealed.SetValue(strip,box false)
                    check (pixels()=dim) "Leaving auto-hide lost normal inactive-group dimming"
                check (dimmedSprite.fillColor.A=255uy) "Inactive group became transparent"
                check (dimmedSprite.fillColor=originalFill) "Group dimming was applied twice instead of to the finished surface"
                strip.dimmed <- false
                check ((snd strip.tabSprites.head).fillColor=originalFill) "Reactivating a group did not restore its colours"
                let selectionFrames = frames strip
                for _ in 1..10 do strip.dimmed <- false
                check (frames strip=selectionFrames) "Switching within an active group repainted unchanged dimming"
                let order = strip.zorder
                strip.setTabBgColor(order.head,None)
                strip.zorder <- List2(order.list)
                check (frames strip=selectionFrames) "Repeated selection or clearing absent attention repainted"
                let attention = ThemeService.currentAppearance().scaled.tabFlashBgColor
                strip.setTabBgColor(order.head,Some attention)
                check (frames strip=selectionFrames+1L) "Attention did not render"
                strip.setTabBgColor(order.head,Some attention)
                check (frames strip=selectionFrames+1L) "Repeated attention repainted"
                strip.setTabBgColor(order.head,None)
                check (frames strip=selectionFrames+2L) "Clearing existing attention did not render"
                let initialFrames = frames strip
                for _ in 1..20 do strip.isShrunk <- false
                check (frames strip=initialFrames) "Repeated expanded state repainted"
                let send message (point:Pt) =
                    WinUserApi.SendMessage(strip.hwnd,message,IntPtr.Zero,IntPtr((point.y <<< 16) ||| point.x)) |> ignore
                let hover x = send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale x,Dpi.scale 14))
                let count = frames strip
                hover 60
                check (frames strip=count+1L && strip.isMouseOver.value) "Entering a tab did not render exactly once"
                let count = frames strip
                for x in 61..90 do hover x
                if not TestInit.isCoverage then
                    use self = Diagnostics.Process.GetCurrentProcess()
                    let before = self.TotalProcessorTime
                    let elapsed = Diagnostics.Stopwatch.StartNew()
                    for i in 1..1000 do hover (61+i%30)
                    printfn "PERF 1000 caption moves: %.1f ms elapsed, %.1f ms CPU" elapsed.Elapsed.TotalMilliseconds (self.TotalProcessorTime-before).TotalMilliseconds
                check (frames strip=count) "Moving inside one tab repainted unchanged pixels"
                let icon =
                    [0..Dpi.scale 60] |> List.map(fun x -> Pt(x,Dpi.scale 14))
                    |> List.find(fun pt -> strip.tryHit pt=Some(strip.lorder.head,TabIcon))
                send WindowMessages.WM_MOUSEMOVE icon
                hover 60
                check (frames strip=count) "Crossing the icon repainted the same tab highlight"
                // Below full opacity the tabs are see-through, solid again under the pointer, without
                // painting more as it moves over them.
                let alphaProperty = typeof<TabStrip>.GetProperty("shownAlpha",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public)
                let alpha() = alphaProperty.GetValue(strip) :?> byte
                check (alpha()=255uy) "Tabs under the pointer are not solid"
                // Repainted as it is set: no message pump, which would also take the leave Windows
                // posts for the real pointer, elsewhere.
                strip.opacity <- 50
                check (alpha()=255uy) "Tabs under the pointer took the opacity setting"
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (alpha()=127uy) (sprintf "Tabs left by the pointer show %d, not half their opacity" (alpha()))
                let count = frames strip
                hover 60
                check (alpha()=255uy && frames strip=count+1L) "Tabs did not come back solid under the pointer, painted once"
                strip.opacity <- 100
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (alpha()=255uy) "Tabs at full opacity are see-through"
                hover 60
                let count = frames strip
                hover 260
                check (frames strip=count+1L) "Crossing a tab did not render exactly once"
                api.setValue("enableHoverActivate",box true)
                let count = frames strip
                for _ in 1..5 do hover 260
                check (activations.Count=5 && frames strip=count) "Unchanged hover suppressed activation or repainted"
                api.setValue("enableHoverActivate",box false)

                // Click/drag-start callbacks retain button, part, action and pointer.
                let background = Pt(Dpi.scale 60,Dpi.scale 14)
                send WindowMessages.WM_LBUTTONDOWN background
                send WindowMessages.WM_LBUTTONUP background
                check (clicks.Count=2) "Background click callbacks were lost"
                let button,_,part,action,point,_ = clicks.[0]
                check (button=MouseLeft && part=TabBackground && action=MouseDown && point=background) "Drag-start callback changed"
                send WindowMessages.WM_LBUTTONDOWN icon
                send WindowMessages.WM_LBUTTONUP icon
                let iconClick = clicks |> Seq.skip 2 |> Seq.map(fun (_,_,part,action,_,_) -> part,action) |> Seq.toList
                check (iconClick=[TabIcon,MouseDown;TabIcon,MouseUp]) "Icon click callbacks changed"
                let count = frames strip
                hover 60
                check (frames strip=count) "Leaving a clicked icon repainted the same tab highlight"
                let active = strip.zorder.head
                let rect = strip.rowTab active
                let point = Pt(rect.left+rect.width/2,rect.top+rect.height/2).sub(strip.toScreen Pt.empty)
                let ctrl message =
                    WinUserApi.SendMessage(strip.hwnd,message,IntPtr(MouseMessageKeyStateMask.MK_CONTROL),
                                           IntPtr((point.y <<< 16) ||| point.x)) |> ignore
                let firstClick = clicks.Count
                ctrl WindowMessages.WM_LBUTTONDOWN
                ctrl WindowMessages.WM_LBUTTONUP
                ctrl WindowMessages.WM_LBUTTONDBLCLK
                ctrl WindowMessages.WM_LBUTTONUP
                let actions = clicks |> Seq.skip firstClick |> Seq.map(fun (_,tab,_,action,_,keys) -> tab,action,keys) |> Seq.toList
                check (actions=[for action in [MouseDown;MouseUp;MouseDown;MouseUp] -> active,action,Keys.Control])
                      (sprintf "Two Ctrl-clicks on the active tab did not deliver two selection presses: %A" actions)
                send WindowMessages.WM_LBUTTONDBLCLK point
                let _,_,_,plainDouble,_,_ = clicks.[clicks.Count-1]
                check (plainDouble=MouseDblClick) "An ordinary double-click lost its rename action"

                let buttons() =
                    strip.sprite.children.list |> List.choose(fun (pt,sprite) ->
                        match sprite with
                        | :? AddButtonSprite as button -> Some(TabNew,pt.add(Pt(button.size.width/2,button.size.height/2)))
                        | _ -> None)
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                let restingTabs = strip.rowTabs
                let drawnBounds = strip.tabSprites.list |> List.map(fun (pt,tab) -> Rect(strip.toScreen pt,tab.size))
                check (restingTabs.Length=drawnBounds.Length && restingTabs |> List.forall(fun r -> List.contains r drawnBounds))
                      "Drag hit testing disagreed with the rendered tab bounds"
                strip.addButtonMode <- "Always"
                let carriedTabs = strip.lorder.list |> List.take 2
                let _,drawCarried = strip.dragTabs(carriedTabs,carriedTabs.Head)
                use carriedPicture = (drawCarried()).bitmap
                let outerY = if strip.direction=TabUp then 0 else carriedPicture.Height-1
                check (carriedPicture.GetPixel(0,outerY).A<32uy && carriedPicture.GetPixel(carriedPicture.Width-1,outerY).A<32uy)
                      "The floating selection kept a square end from the source row"
                check (buttons().Length=1 && (strip.tryHit(snd (buttons().Head)) |> Option.exists(fun (_,part) -> part=TabNew)))
                      "The permanent button was not clickable with the pointer away"
                strip.addButtonMode <- "Never"
                hover 60
                check (buttons().IsEmpty && strip.rowTabs=restingTabs) "Never show displayed the button on hover"
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                strip.addButtonMode <- "Hover"
                check (buttons().IsEmpty) "The add button was visible after the pointer left"
                hover 60
                let parts = buttons()
                check (parts |> List.map fst = [TabNew]) "Hovering a tab did not reveal exactly one add button"
                check (strip.rowTabs=restingTabs) "Revealing the add button moved a tab"
                for part,pt in parts do
                    send WindowMessages.WM_MOUSEMOVE pt
                    check (buttons()=parts) "Moving onto the add button hid or moved it"
                    let flags = BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public
                    let showTip() = typeof<TabStrip>.GetMethod("showTitle",flags).Invoke(strip,[||]) |> ignore
                    let foreground,focus = WinUserApi.GetForegroundWindow(),WinUserApi.GetFocus()
                    showTip()
                    let tip = (typeof<TabStrip>.GetField("titleTip",flags).GetValue(strip) :?> TabTitleTip option).Value
                    check (tip.Visible) "Resting on the add button did not show its mouse instructions"
                    let wrapped = typeof<TabTitleTip>.GetField("wrapped",flags).GetValue(tip) :?> string
                    check (wrapped=tr (Strings.TabMenu.addTabHint true) && wrapped.Split('\n').Length=2)
                          "The add button tip did not put each mouse action on its own line"
                    let inset = Dpi.scale 6
                    check (isNull tip.Region || tip.Region.IsVisible(Point(inset,2)))
                          "The add button tip kept an arrow strip above its two lines"
                    check (WinUserApi.GetWindow(tip.Handle,GetWindowConstants.GW_OWNER)=strip.hwnd)
                          "The hover tip did not belong to the strip whose app could cover it"
                    let aboveTip hwnd =
                        let rec walk h = h<>IntPtr.Zero && (h=hwnd || walk (WinUserApi.GetWindow(h,GetWindowConstants.GW_HWNDPREV)))
                        walk (WinUserApi.GetWindow(tip.Handle,GetWindowConstants.GW_HWNDPREV))
                    use cover = new Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                                         Bounds=tip.Bounds)
                    WinUserApi.ShowWindow(cover.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                    let os = OS()
                    os.windowFromHwnd(cover.Handle).makeTopMost()
                    check (aboveTip cover.Handle) "The fixture failed to put a topmost window over the tip"
                    showTip()
                    check (not (aboveTip cover.Handle) && not (aboveTip strip.hwnd)) "The reused tip stayed behind an overlapping window"
                    check (WinUserApi.GetForegroundWindow()=foreground && WinUserApi.GetFocus()=focus) "A hover tip took focus or raised its app"
                    cover.Hide()
                    for down,up,button in [WindowMessages.WM_LBUTTONDOWN,WindowMessages.WM_LBUTTONUP,MouseLeft
                                           WindowMessages.WM_RBUTTONDOWN,WindowMessages.WM_RBUTTONUP,MouseRight] do
                        send down pt
                        send up pt
                        let actual,_,hit,action,_,_ = clicks.[clicks.Count-1]
                        check (actual=button && hit=part && action=MouseUp) "An add button click reached the wrong action"
                // The screenshot case: the native strip is full before hover. Its layered
                // window must grow beyond that viewport for the button to actually receive input.
                let packed = Dpi.scaleSize(Sz(300,28))
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                strip.setPlacement(placement start packed false)
                let originalRow = strip.rowTabs
                hover 60
                let _,outside = buttons() |> List.exactlyOne
                check (outside.x>=packed.width && outside.x<strip.bounds.width && strip.rowTabs=originalRow)
                      "A full native strip placed the add button on a tab or outside its window"
                send WindowMessages.WM_MOUSEMOVE outside
                send WindowMessages.WM_RBUTTONDOWN outside
                send WindowMessages.WM_RBUTTONUP outside
                let mouse,_,hit,released,_,_ = clicks.[clicks.Count-1]
                check (mouse=MouseRight && hit=TabNew && released=MouseUp) "The extended surface lost the add button click"
                let pointer = typeof<TabStrip>.GetProperty("pointer",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public)
                let mutable cursor = (strip.toScreen outside).Point
                pointer.SetValue(strip,box(fun () -> cursor))
                let oldOrder = strip.zorder
                let incoming = Tab 706n
                let first = clicks.Count
                send WindowMessages.WM_LBUTTONDOWN outside
                send WindowMessages.WM_LBUTTONUP outside
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (buttons()=[TabNew,outside] && strip.isMouseOver.value)
                      "A stale leave removed the extended plus immediately after a click"
                strip.addTab incoming
                strip.zorder <- List2(incoming::oldOrder.list)
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (buttons()=[TabNew,outside] && strip.tryHit outside=Some(incoming,TabNew))
                      "Opening a new tab lost the extended plus under the stationary pointer"
                send WindowMessages.WM_LBUTTONDBLCLK outside
                send WindowMessages.WM_LBUTTONUP outside
                let additions = clicks |> Seq.skip first |> Seq.choose(function MouseLeft,tab,TabNew,MouseUp,_,_ -> Some tab | _ -> None)
                check (List.ofSeq additions=[oldOrder.head;incoming]) "A second click on the plus did not open another tab"
                cursor <- Point(-30000,-30000)
                let clock = Diagnostics.Stopwatch.StartNew()
                while not (buttons()).IsEmpty && clock.ElapsedMilliseconds<300L do
                    Application.DoEvents()
                    Threading.Thread.Sleep 5
                check (buttons().IsEmpty && not strip.isMouseOver.value) "The extended plus stayed after the pointer moved away"
                pointer.SetValue(strip,box(fun () -> Cursor.Position))
                strip.removeTab incoming
                strip.zorder <- oldOrder
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (strip.bounds.size=packed) "The floating surface stayed after hover ended"
                // Inside a title bar the strip ends where the caption-button margin begins.
                let work = Screen.PrimaryScreen.WorkingArea
                let titleBar = Pt(work.Left+Dpi.scale 20,work.Top+Dpi.scale 20)
                strip.setPlacement(placement titleBar packed true)
                let insideRow = strip.rowTabs
                hover 60
                let _,inlineButton = buttons() |> List.exactlyOne
                check (inlineButton.y>=0 && inlineButton.y<packed.height && inlineButton.x<packed.width &&
                       inlineButton.x+titleBar.x >= (List.last insideRow).right && strip.bounds.size=packed && strip.rowTabs=insideRow)
                      "The title bar add button dropped below the row, covered a caption button or moved a tab"
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                strip.setPlacement(placement start size false)
                hover 60
                let tabPosition,tabSprite = strip.sprite.children.list |> List.find(fun (_,sprite) -> sprite :? TabSprite<Tab>)
                let closePosition,closeSprite = tabSprite.children.list |> List.find(fun (_,sprite) -> sprite :? CloseButtonSprite)
                let close = closeSprite :?> CloseButtonSprite
                let closePoint = tabPosition.add(closePosition).add(Pt(close.size.width/2,close.size.height/2))
                send WindowMessages.WM_MOUSEMOVE closePoint
                let count = frames strip
                send WindowMessages.WM_LBUTTONDOWN closePoint
                check (frames strip=count+1L) "Close press rendered more than once"
                send WindowMessages.WM_LBUTTONUP closePoint
                check (closes.Count=1 && frames strip=count+2L) "Close release did not close once and render once"
                send WindowMessages.WM_LBUTTONDOWN closePoint
                send WindowMessages.WM_LBUTTONUP background
                check (closes.Count=1) "Releasing outside the close button closed a tab"
                // A middle-click on a tab closes it, and the strip holds its layout for that, only
                // while Middle-click closes a tab is on.
                let heldCell = typeof<TabStrip>.GetField("heldLayoutCell",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(strip)
                let held() = heldCell.GetType().GetProperty("value").GetValue(heldCell) |> isNull |> not
                let release() = heldCell.GetType().GetMethod("set").Invoke(heldCell,[|box (None:(float*float) option)|]) |> ignore
                api.setValue("enableMiddleClickClose",box false)
                release()
                send WindowMessages.WM_MBUTTONDOWN background
                send WindowMessages.WM_MBUTTONUP background
                let heldWhenOff = held()
                api.setValue("enableMiddleClickClose",box true)
                release()
                send WindowMessages.WM_MBUTTONDOWN background
                send WindowMessages.WM_MBUTTONUP background
                check (not heldWhenOff && held()) "Middle-click did not follow its setting"
                // The right button held on a tab drags the row along the strip. Let go, the row
                // stays as a share of the width beside it, so it keeps its place as the strip
                // widens, and the release opens no menu; let go in place, the press reaches the
                // menu as before. The row stays exactly where it is let go, and an alignment
                // chosen puts a dragged row back.
                do
                    strip.isIconOnly <- true
                    let at x = Pt(Dpi.scale x,Dpi.scale 14)
                    let rowX() = (fst strip.tabSprites.head).x
                    let rowLength() =
                        let first,(last,lastSprite) = strip.tabSprites.head,strip.tabSprites.list |> List.last
                        last.x+lastSprite.size.width-(fst first).x
                    let menuClicks() = clicks |> Seq.filter(fun (button,_,_,action,_,_) -> button=MouseRight && action=MouseUp) |> Seq.length
                    let span() = size.width-rowLength()
                    let opened = menuClicks()
                    send WindowMessages.WM_RBUTTONDOWN (at 20)
                    send WindowMessages.WM_RBUTTONUP (at 20)
                    check (menuClicks()=opened+1 && strip.position.IsNone) "A right click let go in place did not reach the menu, or moved the row"
                    // The layout held from the close above, with the tabs at full length, is let go.
                    send WindowMessages.WM_RBUTTONDOWN (at 20)
                    check (not (held())) "A press to drag the row kept the layout held from a close"
                    let draggedX = rowX() + (at 320).x - (at 20).x
                    send WindowMessages.WM_MOUSEMOVE (at 320)
                    check (abs(rowX()-draggedX)<=1) (sprintf "The row did not follow the right button: at %d" (rowX()))
                    send WindowMessages.WM_RBUTTONUP (at 320)
                    let placed = strip.position
                    check (menuClicks()=opened+1) "Letting go of a dragged row opened the menu"
                    check (placed |> Option.exists(fun fraction -> abs(fraction*float(span())-float draggedX)<=1.0) && abs(rowX()-draggedX)<=1)
                          (sprintf "The row let go at %d was placed at %A of %d" (rowX()) placed (span()))
                    let wider = Dpi.scaleSize(Sz(1600,28))
                    strip.setPlacement(placement start wider false)
                    let expected = placed.Value*float(wider.width-rowLength())
                    check (abs(float(rowX())-expected)<=1.0) (sprintf "A dragged row did not keep its share of a wider strip: at %d, not %.0f" (rowX()) expected)
                    strip.setPlacement(placement start size false)
                    // Let go a few pixels from the middle, the row stays there: nothing pulls it onto an alignment.
                    let nearMiddle = span()/2+Dpi.scale 5
                    let grab = rowX()+Dpi.scale 10
                    send WindowMessages.WM_RBUTTONDOWN (Pt(grab,Dpi.scale 14))
                    let releasePoint = Pt(grab+(nearMiddle-rowX()),Dpi.scale 14)
                    send WindowMessages.WM_MOUSEMOVE releasePoint
                    send WindowMessages.WM_RBUTTONUP releasePoint
                    check (abs(rowX()-nearMiddle)<=1) (sprintf "A row let go near the middle was moved: at %d, not %d" (rowX()) nearMiddle)
                    strip.setAlignment(TabUp,TabLeft)
                    check (strip.position.IsNone && rowX()=Dpi.scale 8) "An alignment chosen did not put the dragged row back"
                    // One continuous right-drag can visit all three edges of the owner.
                    let frameSize = Dpi.scaleSize(Sz(800,600))
                    strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                    let dragTo x y = send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale x,Dpi.scale y))
                    send WindowMessages.WM_RBUTTONDOWN (at 20)
                    dragTo 2 250
                    check (strip.dock=TabDockLeft) "Dragging to the left edge did not dock the bar"
                    dragTo 798 250
                    check (strip.dock=TabDockRight) "Dragging across the window did not change sides"
                    dragTo 400 598
                    check (strip.dock=TabDockBottom) "Dragging to the bottom did not put the tabs below the window"
                    dragTo 400 2
                    check (strip.dock=TabDockTop) "Dragging to the top did not restore horizontal tabs"
                    send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 400,Dpi.scale 2))
                    check (menuClicks()=opened+1) "Releasing after changing edges opened a menu"
                    strip.setAlignment(TabUp,TabLeft)
                    // A tab dropped into a row is placed by the alignment that row is drawn with: a bottom
                    // row outside its window is drawn the other way up from a top one.
                    do
                        let tab = strip.lorder.list.Head
                        let drag = { sourceInFront=true; tab=tab; tabOffset=Pt(5,5); tabSize=Dpi.scaleSize(Sz(100,28)); layout=dragLayout }
                        let outside = placement start size false
                        strip.setPlacement(outside,frame=Rect(start,frameSize))
                        strip.setAlignment(TabDown,TabRight)
                        let above = strip.dropOffset(drag,outside)
                        check (strip.getAlignment strip.direction=TabLeft) "A tab dropped from a top row was not placed by the alignment of the row over the window"
                        strip.dock <- TabDockBottom
                        let beneath = strip.dropOffset(drag,outside)
                        check (strip.getAlignment strip.direction=TabRight) "A tab dragged from a bottom row carried the alignment of the row over the window"
                        check (beneath.x>above.x)
                              (sprintf "A tab dropped into a bottom row was placed by the alignment of a top row: %A against %A" above beneath)
                        // A centered bottom-inside row has no caption buttons, so its tabs stay centered
                        // within the strip rather than shifting right by the top title-bar margin.
                        let inside = placement start size true
                        strip.setPlacement(inside,frame=Rect(start,frameSize))
                        strip.setAlignment(TabUp,TabCenter)
                        let bottomLeft = (fst strip.tabSprites.head).x
                        let lastLoc,lastSprite = strip.tabSprites.list |> List.last
                        let bottomRightGap = size.width-(lastLoc.x+lastSprite.size.width)
                        check (abs(bottomLeft-bottomRightGap)<=1)
                              (sprintf "A centered bottom-inside row was shifted off centre: left %d, right %d" bottomLeft bottomRightGap)
                        let drag0 = { drag with tabOffset=Pt.empty; layout={dragLayout with dock=TabDockBottom} }
                        let dropCenter = strip.dropOffset(drag0,inside)
                        check (dropCenter.x=bottomLeft)
                              (sprintf "dropOffset for a centered bottom-inside row did not match its tabs: %d vs %d" dropCenter.x bottomLeft)
                        strip.dock <- TabDockTop
                        strip.setPlacement(inside,frame=Rect(start,frameSize))
                        strip.setAlignment(TabDown,TabCenter)
                        let topLeft = (fst strip.tabSprites.head).x
                        check (topLeft>bottomLeft+Dpi.scale 20)
                              (sprintf "A centered top-inside row lost its caption-button centerShift: top %d vs bottom %d" topLeft bottomLeft)
                        strip.setAlignment(TabUp,TabLeft)
                        strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                        strip.setAlignment(TabDown,TabLeft)
                    // Moving to another edge places the tabs twice, where the edge puts them and then
                    // under the pointer. Only the second may show: a stop between was a flash.
                    do
                        let column = Dpi.scaleSize(Sz(220,300))
                        let room = frameSize.height-column.height
                        let rowBounds = strip.bounds
                        let shown = ResizeArray<Rect>()
                        use _owner = strip.dockChanged.Subscribe(fun () ->
                            if strip.isVertical then
                                strip.columnSpan <- (start.y,room)
                                let y = match strip.columnSlide with Some share -> int(share*float room) | None -> room/2
                                strip.setPlacement(placement (start.add(Pt(0,y))) column false,frame=Rect(start,frameSize))
                            shown.Add(strip.bounds))
                        send WindowMessages.WM_RBUTTONDOWN (at 20)
                        dragTo 2 250
                        check (strip.dock=TabDockLeft && shown.Count>=2) (sprintf "Dragging to the left edge placed the tabs %d times" shown.Count)
                        check (shown |> Seq.forall(fun bounds -> bounds.location=rowBounds.location && bounds.size=rowBounds.size))
                              "The tabs showed at their new edge's own place before going under the pointer"
                        check (strip.bounds.size=column && strip.bounds.y>start.y)
                              (sprintf "The tabs did not end under the pointer on the new edge: at %A" strip.bounds)
                        send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 2,Dpi.scale 20))
                    strip.dock <- TabDockTop
                    strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                    strip.setAlignment(TabUp,TabLeft)
                    // The four corners of the owner feel alike. From whichever edge the tabs come, the pointer
                    // within 30 logical pixels of both edges of a corner leaves them be, and along an edge,
                    // past that, takes them to it. Asked straight, once each: the press is across the edge from
                    // the pointer, level with it along the edge.
                    do
                        let flags = BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public
                        let dragDock = typeof<TabStrip>.GetMethod("dragDock",flags)
                        let docks = [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight]
                        let decide dock x y =
                            strip.dock <- dock
                            let point = start.add(Pt(Dpi.scale x,Dpi.scale y))
                            let pressed = if dock=TabDockTop || dock=TabDockBottom then point.add(Pt(0,Dpi.scale 300)) else point.add(Pt(Dpi.scale 300,0))
                            dragDock.Invoke(strip,[|box pressed; box 0.0; box point|]) :?> TabDock
                        for dock in docks do
                            for x,y in [15,15; 785,15; 15,585; 785,585] do
                                let went = decide dock x y
                                check (went=dock) (sprintf "Deep in the corner at %d,%d the tabs went from %A to %A" x y dock went)
                        // A point this far from an end of an edge, along it: 25 is still the corner, 40 the edge.
                        let along edge distance fromFarEnd =
                            match edge with
                            | TabDockTop -> (if fromFarEnd then 800-distance else distance),2
                            | TabDockBottom -> (if fromFarEnd then 800-distance else distance),598
                            | TabDockLeft -> 2,(if fromFarEnd then 600-distance else distance)
                            | TabDockRight -> 798,(if fromFarEnd then 600-distance else distance)
                        for edge in docks do
                            for dock in docks |> List.filter((<>) edge) do
                                for fromFarEnd in [false;true] do
                                    let x,y = along edge 25 fromFarEnd
                                    let corner = decide dock x y
                                    check (corner=dock) (sprintf "At %d,%d, 25 from an end of the %A edge, the tabs went from %A to %A" x y edge dock corner)
                                    let x,y = along edge 40 fromFarEnd
                                    let reached = decide dock x y
                                    check (reached=edge) (sprintf "At %d,%d, 40 from an end of the %A edge, the tabs went from %A to %A" x y edge dock reached)
                        // A column slid up to the top of its side by a pointer going straight up stays a column,
                        // though the pointer is then at the top edge: only a move across turns it onto the edge.
                        strip.dock <- TabDockLeft
                        strip.columnSpan <- (0,Dpi.scale 100)
                        let gripped = start.add(Pt(Dpi.scale 100,Dpi.scale 70))
                        let slidUp = dragDock.Invoke(strip,[|box gripped; box (float(Dpi.scale 100)); box (gripped.add(Pt(0,Dpi.scale (-100))))|]) :?> TabDock
                        check (slidUp=TabDockLeft) (sprintf "A column slid straight up to the top of its side went from Left to %A" slidUp)
                    strip.dock <- TabDockTop
                    strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                    strip.setAlignment(TabUp,TabLeft)
                    // Held by a tab far along the row, the tabs can be at the end of their edge while the pointer is
                    // nowhere near the next one. Drawn away from the edge into the window there, they turn onto
                    // the edge at that end. Sliding them into an end is no turn by itself: how far counts from
                    // arriving.
                    do
                        let reset() =
                            strip.dock <- TabDockTop
                            strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                            strip.setAlignment(TabUp,TabLeft)
                        let last,lastSprite = strip.tabSprites.list |> List.last
                        let grab = Pt(last.x+lastSprite.size.width/2,last.y+lastSprite.size.height/2)
                        check (grab.x>=Dpi.scale 120 && grab.x<=Dpi.scale 500) (sprintf "The last tab is not far along the row, within the window: at %d" grab.x)
                        let far = span()+Dpi.scale 20
                        let moveBy x y = send WindowMessages.WM_MOUSEMOVE (grab.add(Pt(x,y)))
                        // A row at the start of its edge is at that end already: drawn away from the edge it turns
                        // onto the left edge, but not by a short pull.
                        send WindowMessages.WM_RBUTTONDOWN grab
                        moveBy 0 (Dpi.scale 2)
                        moveBy 0 (Dpi.scale 40)
                        check (strip.dock=TabDockTop) "Tabs at the start of their edge turned after a short pull away from it"
                        moveBy 0 (Dpi.scale 70)
                        check (strip.dock=TabDockLeft) "Tabs at the start of their edge drawn away from it did not turn onto the left edge"
                        // The pointer is then in the window, at no edge: it may go on to one without moving across first.
                        send WindowMessages.WM_MOUSEMOVE (Pt(grab.x,Dpi.scale 598))
                        check (strip.dock=TabDockBottom) "Tabs turned at the end of their edge did not go on to the bottom edge, with the pointer drawn straight to it"
                        send WindowMessages.WM_RBUTTONUP (Pt(grab.x,Dpi.scale 598))
                        reset()
                        // Dragging outward past the edge must not accumulate negative anchor credit.
                        send WindowMessages.WM_RBUTTONDOWN grab
                        moveBy (Dpi.scale 5) (-Dpi.scale 80)
                        moveBy (Dpi.scale 5) (Dpi.scale 10)
                        check (strip.dock=TabDockTop) "Outward overshoot turned the row immediately on re-entering the window"
                        moveBy (Dpi.scale 5) (Dpi.scale 50)
                        check (strip.dock=TabDockTop) "Outward overshoot lowered the inward turn threshold below 60"
                        send WindowMessages.WM_RBUTTONUP (grab.add(Pt(Dpi.scale 5,Dpi.scale 50)))
                        reset()
                        // Away from an end nothing turns however far they are pulled. Slid back into the end with the
                        // pointer already far from the edge, they do not turn on arriving either: it takes 60 more.
                        send WindowMessages.WM_RBUTTONDOWN grab
                        moveBy (Dpi.scale 200) (Dpi.scale 300)
                        check (strip.dock=TabDockTop) "Tabs in the middle of their edge turned when pulled into the window"
                        moveBy 0 (Dpi.scale 100)
                        check (strip.dock=TabDockTop) "Tabs slid into the start of their edge turned on arriving, with the pointer already far from it"
                        moveBy 0 (Dpi.scale 150)
                        check (strip.dock=TabDockTop) "Tabs turned before the pointer was drawn 60 away from the edge since they arrived at its end"
                        moveBy 0 (Dpi.scale 170)
                        check (strip.dock=TabDockLeft) "Tabs did not turn once the pointer was drawn 60 away from the edge since they arrived at its end"
                        send WindowMessages.WM_RBUTTONUP (grab.add(Pt(0,Dpi.scale 170)))
                        reset()
                        // Slid to the far end, drawn away from the edge they turn onto the edge there.
                        send WindowMessages.WM_RBUTTONDOWN grab
                        moveBy far 0
                        check (strip.dock=TabDockTop && rowX()>=span()-1) (sprintf "Tabs slid to the far end turned, or stopped short: at %d of %d" (rowX()) (span()))
                        moveBy far (Dpi.scale 40)
                        check (strip.dock=TabDockTop) "Tabs at the far end of their edge turned after a short pull away from it"
                        moveBy far (Dpi.scale 70)
                        check (strip.dock=TabDockRight) "Tabs at the far end of their edge drawn away from it did not turn onto the right edge"
                        send WindowMessages.WM_RBUTTONUP (grab.add(Pt(far,Dpi.scale 70)))
                        reset()
                        // The edge the pointer goes to wins over the turn at an end.
                        send WindowMessages.WM_RBUTTONDOWN grab
                        moveBy 0 (Dpi.scale 2)
                        send WindowMessages.WM_MOUSEMOVE (Pt(grab.x-Dpi.scale 40,Dpi.scale 598))
                        check (strip.dock=TabDockBottom) "Tabs drawn from the end of their edge to the bottom edge went to the side instead"
                        send WindowMessages.WM_RBUTTONUP (Pt(grab.x-Dpi.scale 40,Dpi.scale 598))
                        reset()
                        // A column turns the same way at the top or the foot of its side.
                        let column = Dpi.scaleSize(Sz(220,400))
                        let pressColumn() =
                            strip.dock <- TabDockLeft
                            strip.setPlacement(placement start column false,frame=Rect(start,frameSize))
                            strip.columnSpan <- (0,Dpi.scale 100)
                            strip.setAlignment(TabUp,TabLeft)
                            let third,thirdSprite = strip.tabSprites.list |> List.item 2
                            let held = third.y+thirdSprite.size.height/2
                            check (held>Dpi.scale 40) (sprintf "The third tab is too near the top to keep the pointer out of the top edge: at %d" held)
                            send WindowMessages.WM_RBUTTONDOWN (Pt(Dpi.scale 6,held))
                            held
                        let dragColumn held x y = send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale x,held+Dpi.scale y))
                        let top = pressColumn()
                        dragColumn top 8 0
                        dragColumn top 46 0
                        check (strip.dock=TabDockLeft) "A column at the top of its side turned after a short pull away from the edge"
                        dragColumn top 86 0
                        check (strip.dock=TabDockTop) "A column at the top of its side drawn away from the edge did not turn onto the top edge"
                        send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 86,top))
                        let foot = pressColumn()
                        dragColumn foot 6 100
                        dragColumn foot 46 100
                        check (strip.dock=TabDockLeft) "A column at the foot of its side turned after a short pull away from the edge"
                        dragColumn foot 86 100
                        check (strip.dock=TabDockBottom) "A column at the foot of its side drawn away from the edge did not turn onto the bottom edge"
                        send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 86,foot+Dpi.scale 100))
                        let middle = pressColumn()
                        dragColumn middle 6 50
                        dragColumn middle 86 50
                        check (strip.dock=TabDockLeft) "A column in the middle of its side turned when drawn away from the edge"
                        send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 86,middle+Dpi.scale 50))
                        check (menuClicks()=opened+1) "Releasing after the tabs were drawn round to another edge opened a menu"
                    strip.dock <- TabDockTop
                    strip.setPlacement(placement start size false,frame=Rect(start,frameSize))
                    strip.setAlignment(TabUp,TabLeft)
                    // A column is dragged down the side of its window: it asks its owner to place
                    // it at the pointer's share of the room it has, and keeps that share once let
                    // go, exactly where it was.
                    strip.dock <- TabDockLeft
                    strip.setPlacement(placement start (Dpi.scaleSize(Sz(220,400))) false)
                    strip.columnSpan <- (0,Dpi.scale 400)
                    let placements = ref 0
                    use _moves = strip.dockChanged.Subscribe(fun () -> incr placements)
                    let down = Pt(Dpi.scale 20,Dpi.scale 20)
                    send WindowMessages.WM_RBUTTONDOWN down
                    send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale 20,Dpi.scale 120))
                    check (strip.columnSlide=Some 0.25 && placements.Value=1) (sprintf "A column did not follow the right button down its side: held at %A, placed %d times" strip.columnSlide placements.Value)
                    send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 20,Dpi.scale 120))
                    check (strip.position=Some 0.25 && strip.columnSlide.IsNone) (sprintf "A column let go did not keep its share of the side: %A" strip.position)
                    send WindowMessages.WM_RBUTTONDOWN down
                    send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale 20,Dpi.scale 20+(Dpi.scale 200-Dpi.scale 100)+Dpi.scale 4))
                    send WindowMessages.WM_RBUTTONUP (Pt(Dpi.scale 20,Dpi.scale 20+(Dpi.scale 200-Dpi.scale 100)+Dpi.scale 4))
                    check (strip.position=Some 0.51) (sprintf "A column let go near the middle was moved: %A" strip.position)
                    strip.setAlignment(TabUp,TabLeft)
                    check (strip.position.IsNone) "An alignment chosen did not put the dragged column back"
                    // Hover must leave both the icon and its click target in place.
                    do
                        let flags = BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public
                        let pointAt (point:Point) = typeof<TabStrip>.GetProperty("pointer",flags).SetValue(strip,box(fun () -> point))
                        let savedWidth = strip.columnWidth
                        let active = strip.zorder.head
                        let info = strip.tabInfo active
                        strip.setTabInfo(active,{info with text="Window title"})
                        strip.isIconOnly <- true
                        for dock in [TabDockRight;TabDockLeft] do
                            strip.dock <- dock
                            strip.setPlacement(placement start (Dpi.scaleSize(Sz(48,400))) true)
                            let icon = strip.rowTab active
                            let over = Pt(icon.x+icon.width/2,icon.y+icon.height/2)
                            pointAt over.Point
                            let before = placements.Value
                            send WindowMessages.WM_MOUSEMOVE (over.sub start)
                            Threading.Thread.Sleep(30)
                            Application.DoEvents()
                            let _,sprite = strip.tabSprites.head
                            check (sprite.hover.IsSome && sprite.onlyIcon && not sprite.showCloseButton)
                                  "Hovering the icon rail exposed a close button or a label"
                            check (placements.Value=before && strip.rowTab active=icon && strip.bounds.width=Dpi.scale 48)
                                  "Hovering an icon moved or widened the column"
                            typeof<TabStrip>.GetMethod("showTitle",flags).Invoke(strip,[||]) |> ignore
                            check (typeof<TabStrip>.GetProperty("titleTipShown",flags).GetValue(strip) :?> bool)
                                  "The icon rail lost its title tip"
                            pointAt (Point(-30000,-30000))
                            send WindowMessages.WM_MOUSELEAVE Pt.empty
                        strip.setTabInfo(active,info)
                        let edge = Dpi.scale 48-1
                        let layouts = ref 0
                        use _layouts = strip.layoutChanged.Subscribe(fun _ -> incr layouts)
                        send WindowMessages.WM_LBUTTONDOWN (Pt(edge,Dpi.scale 20))
                        send WindowMessages.WM_LBUTTONUP (Pt(edge,Dpi.scale 20))
                        check (strip.isIconOnly && strip.columnWidth=savedWidth && layouts.Value=0)
                              "A press without a drag on the icon rail changed its layout"
                        send WindowMessages.WM_LBUTTONDOWN (Pt(edge,Dpi.scale 20))
                        send WindowMessages.WM_MOUSEMOVE (Pt(edge+Dpi.scale 32,Dpi.scale 20))
                        send WindowMessages.WM_LBUTTONUP (Pt(edge+Dpi.scale 32,Dpi.scale 20))
                        check (not strip.isIconOnly && strip.columnWidth=80) "Dragging the icon rail did not resize from its visible width"
                        strip.columnWidth <- savedWidth
                    strip.dock <- TabDockTop
                    strip.setPlacement(placement start size false)
                    strip.isIconOnly <- false
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (not strip.isMouseOver.value) "Mouse leave retained hover"
                // A menu over the strip ends hover without a move. When it goes with the pointer still
                // over the strip, hover returns without waiting for a move, so auto-hide keeps it open.
                // A pointer given to the strip, so moving the real mouse cannot disturb the checks.
                let pointerProperty = typeof<TabStrip>.GetProperty("pointer",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public)
                let pointAt (point:Point) = pointerProperty.SetValue(strip,box(fun () -> point))
                pointAt (Point(-30000,-30000))
                strip.refreshHover()
                check (not strip.isMouseOver.value) "Hover returned with the pointer elsewhere"
                let underPointer = Pt(-19000,-19000)
                strip.setPlacement(placement underPointer size false)
                pointAt (Point(underPointer.x+Dpi.scale 60,underPointer.y+Dpi.scale 14))
                Application.DoEvents()
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                strip.refreshHover()
                let restored = strip.isMouseOver.value
                // Pressing a tab hands the capture to the drag check, which Windows reports as a
                // leave: hover holds while the button is down, then follows the pointer.
                use grab = new Form(ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                                    Location=Point(-20000,-20000),Size=Size(1,1))
                WinUserApi.ShowWindow(grab.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                let settle () =
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while clock.ElapsedMilliseconds<150L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                Application.DoEvents()
                send WindowMessages.WM_MOUSEMOVE (Pt(Dpi.scale 60,Dpi.scale 14))
                WinUserApi.SetCapture(grab.Handle) |> ignore
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                let heldDuringPress = strip.isMouseOver.value
                strip.setPlacement(placement start size false)
                pointAt (Point(-30000,-30000))
                WinUserApi.ReleaseCapture() |> ignore
                settle()
                let droppedAway = not strip.isMouseOver.value
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                Application.DoEvents()
                check restored "The pointer still over the strip after its menu closed did not hover it again"
                check heldDuringPress "Pressing a tab dropped hover while the pointer stayed on it, so auto-hide began to collapse"
                check droppedAway "Hover stayed after a press ended with the pointer away from the strip"
                pointerProperty.SetValue(strip,box(fun () -> Cursor.Position))
                let count = frames strip
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                check (frames strip=count) "Repeated mouse leave repainted"
                // A title cut short shows in full once the pointer rests on its tab; a whole title
                // does not, and a click puts the tip away until the pointer moves to another tab.
                do
                    let titled (id:int) text = strip.setTabInfo(Tab(IntPtr(id)),{ strip.tabInfo(Tab(IntPtr(id))) with text=text })
                    titled 101 (String.replicate 8 "Quarterly report draft ")
                    titled 102 "Notes"
                    titled 103 (String.replicate 8 "Meeting notes and actions ")
                    // Off screen the real pointer is elsewhere, so pumping messages would deliver the
                    // leave TrackMouseEvent reports; the rest is stepped by hand instead.
                    let flags = BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public
                    let shown () = typeof<TabStrip>.GetProperty("titleTipShown",flags).GetValue(strip) :?> bool
                    let waiting () = (typeof<TabStrip>.GetField("titleTimer",flags).GetValue(strip) :?> Timer).Enabled
                    let rest () = typeof<TabStrip>.GetMethod("showTitle",flags).Invoke(strip,[||]) |> ignore
                    // The title alone first; the window's picture is checked after.
                    api.setValue("tabHoverPreview",box false)
                    hover 60
                    check (waiting() && not (shown())) "A cut-short title did not wait for the pointer to rest"
                    rest()
                    check (shown()) "A cut-short title did not show in full after a rest"
                    // Read on its own, the title is at least 10pt, near the settings window's help: in
                    // the tab's font, cut to fit its row, it read small.
                    do
                        let tip = (typeof<TabStrip>.GetField("titleTip",flags).GetValue(strip) :?> TabTitleTip option).Value
                        let least = 10.0f*float32(Dpi.value())/float32(Dpi.system())
                        check (tip.Font.SizeInPoints>=least-0.01f) (sprintf "A title tip read at %.1fpt, under %.1fpt" tip.Font.SizeInPoints least)
                        let _,add = buttons() |> List.exactlyOne
                        send WindowMessages.WM_MOUSEMOVE add
                        hover 100
                        let entered = tip.Location
                        for x in 99.. -1 ..60 do hover x
                        let centeredOn tab =
                            let r = strip.rowTab tab
                            abs(tip.Left+tip.Width/2-r.x-r.width/2)<=1 && tip.Top=r.bottom+Dpi.scale 4
                        check (tip.Visible && tip.Location=entered && centeredOn (Tab(IntPtr 101)))
                              "The title tip followed the pointer instead of staying centered under its tab"
                        hover 460
                        check (tip.Visible && centeredOn (Tab(IntPtr 103))) "The title tip did not move under the next tab"
                        let wrapped = typeof<TabTitleTip>.GetField("wrapped",flags)
                        let text() = wrapped.GetValue(tip) :?> string
                        let meeting = text()
                        for x,id,prefix in [60,101,"Quarterly";460,103,"Meeting"] do
                            hover x
                            check (tip.Visible && not (waiting()) && centeredOn (Tab(IntPtr id)) && (text()).StartsWith(prefix))
                                  "A text-only tip lagged behind the pointer when crossing tabs"
                        check (obj.ReferenceEquals(meeting,text())) "Revisiting a tab rewrapped its unchanged title"
                        let oldHeight = tip.Height
                        use large = new Font(tip.Font.FontFamily,tip.Font.Size*2.0f)
                        tip.show((strip.tabInfo (Tab(IntPtr 103))).text,large,(strip.rowTab (Tab(IntPtr 103))).Rectangle)
                        check (tip.Height>oldHeight) "A font change reused the previous title measurements"
                        hover 260
                        check (not tip.Visible && not (waiting())) "A short title kept the previous tab's tip"
                        hover 460
                        rest()
                        // In a column the tip stands beside its tab, level with it, clear of the tabs below.
                        strip.dock <- TabDockLeft
                        strip.setPlacement(placement start (Dpi.scaleSize(Sz(220,400))) false)
                        let first = Tab(IntPtr 101)
                        typeof<TabStrip>.GetMethod("showTip",flags).Invoke(strip,[|box first;box (None:Bitmap option)|]) |> ignore
                        let at = strip.tabLocation first
                        check (tip.Visible && tip.Left>=start.x+Dpi.scale 150 && tip.Top=start.y+at.y)
                              (sprintf "A column's title tip did not stand beside its tab: at %A, tab at %A" tip.Location at)
                        strip.dock <- TabDockTop
                        strip.setPlacement(placement start size false)
                        rest()
                    hover 460
                    check (shown()) "Moving between cut-short titles did not show the next one at once"
                    hover 260
                    rest()
                    check (not (shown())) "A title that fits showed a tip"
                    let renamed = Tab(IntPtr 102)
                    strip.setTabInfo(renamed,{ strip.tabInfo renamed with isRenamed=true })
                    rest()
                    check (shown()) "A renamed title that fits did not offer its original title on hover"
                    let _,renamedSprite = strip.tabSprites.list |> List.find(fun (_,sprite) -> sprite.id=renamed)
                    check (renamedSprite.displayInfo.text="Notes" && not renamedSprite.displayInfo.textFont.Italic)
                          "A custom title still has an extra marker or italic text"
                    strip.setTabInfo(renamed,{ strip.tabInfo renamed with isRenamed=false })
                    // A menu open over the strip, such as a right-drag's, is not covered by a tip.
                    hover 60
                    OpenMenus.change 1
                    rest()
                    let underMenu = shown()
                    OpenMenus.change -1
                    check (not underMenu) "A title tip covered an open menu"
                    hover 260
                    hover 60
                    check (waiting()) "Returning to a cut-short title did not wait to show it again"
                    rest()
                    send WindowMessages.WM_LBUTTONDOWN (Pt(Dpi.scale 60,Dpi.scale 14))
                    send WindowMessages.WM_LBUTTONUP (Pt(Dpi.scale 60,Dpi.scale 14))
                    hover 61
                    check (not (shown()) && not (waiting())) "The tip came back after a click on its tab"
                    hover 460
                    rest()
                    send WindowMessages.WM_MOUSELEAVE Pt.empty
                    check (not (shown()) && not (waiting())) "The tip stayed after the pointer left the strip"
                    // Between a column's tabs lies a gap over no tab: the tip put away there comes
                    // back at once on the next tab, as it does from tab to tab.
                    hover 60
                    rest()
                    typeof<TabStrip>.GetMethod("pointTitle",flags).Invoke(strip,[|box (None:Tab option)|]) |> ignore
                    check (not (shown())) "A tip stayed up over no tab"
                    hover 460
                    check (shown() && not (waiting())) "A tip put away over the gap between tabs waited for the pointer to rest on the next one"
                    send WindowMessages.WM_MOUSELEAVE Pt.empty
                    // A tab behind, with the preview on, waits for its window's picture, printed off
                    // the strip's thread; the tip then shows it under the whole title.
                    api.setValue("tabHoverPreview",box true)
                    let back = [101;103] |> List.map(fun id -> Tab(IntPtr(id))) |> List.find((<>) strip.zorder.head)
                    hover (if back=Tab(IntPtr(101)) then 60 else 460)
                    rest()
                    check (not (shown())) "A tab behind showed its tip before its window's picture"
                    let picture = new Bitmap(Dpi.scale 120,Dpi.scale 80)
                    typeof<TabStrip>.GetMethod("showTip",flags).Invoke(strip,[|box back;box (Some picture)|]) |> ignore
                    let tip = (typeof<TabStrip>.GetField("titleTip",flags).GetValue(strip) :?> TabTitleTip option).Value
                    check (shown() && tip.Width>=Dpi.scale 120 && tip.Height>Dpi.scale 80) "A tab behind did not show its window's picture under its title"
                    send WindowMessages.WM_MOUSELEAVE Pt.empty
                    // The print shrunk to fit, and a failed one shows no picture.
                    let fitted = TabPreviewPicture.fit 280 200 (Img(Sz(800,600)))
                    check (fitted |> Option.exists(fun image -> image.Width=266 && image.Height=200)) "A window's picture did not shrink to fit the tip"
                    fitted |> Option.iter(fun image -> image.Dispose())
                    check (TabPreviewPicture.fit 280 200 (Img(Sz(1,1)))).IsNone "A failed print showed as a picture"
                    for id in [101;102;103] do titled id ""

                let os = OS()
                let shadow = os.windowsInZorder.list |> List.find(fun window -> window.parent.hwnd=strip.hwnd && window.hasStyleEx WindowsExtendedStyles.WS_EX_LAYERED)
                let count = frames strip
                for x in 1..20 do
                    strip.setPlacement(placement (start.add(Pt(x*3,x*2))) size false)
                    strip.visible <- true
                check (frames strip=count) "Pure moves or repeated visibility regenerated pixels"
                let moved = start.add(Pt(60,40))
                check (strip.bounds.location=moved && strip.bounds.size=size) "Tab strip did not follow the move"
                check (shadow.location=moved.sub(Pt(Dpi.scale 15,Dpi.scale 15)) && shadow.isVisible) "Shadow did not follow the move"
                check (os.windowFromHwnd(strip.hwnd).prevZorder.hwnd=shadow.hwnd) "Moving changed shadow stacking"
                TabReveal.forced <- Some true
                let active = strip.zorder.head
                let below = moved.add(Pt(0,Dpi.scale 120))
                strip.prepareShortcutMove(active)
                strip.setPlacement(placement below size false,owner=active)
                check (strip.bounds.location=below.sub(Pt(0,Dpi.scale 8))) "Shortcut slide did not start beside the destination"
                strip.prepareShortcutMove(active)
                strip.setPlacement(placement moved size false,owner=active)
                check (strip.bounds.location=moved.add(Pt(0,Dpi.scale 8))) "A second shortcut queued the previous slide"
                let settle = Diagnostics.Stopwatch.StartNew()
                while strip.bounds.location<>moved && settle.ElapsedMilliseconds<1000L do
                    Application.DoEvents()
                    Threading.Thread.Sleep(5)
                check (strip.bounds.location=moved && frames strip=count) "Shortcut slide did not settle using the existing strip pixels"
                TabReveal.forced <- Some false
                let larger = Sz(size.width+Dpi.scale 40,size.height)
                strip.setPlacement(placement moved larger false)
                check (frames strip=count+1L && strip.bounds.size=larger) "Resize did not repaint once"
                strip.setPlacement(placement moved larger true)
                check (frames strip=count+2L && shadow.location.y=moved.y) "Direction change did not repaint or reposition shadow"
                strip.setPlacement(placement moved larger false)
                strip.isShrunk <- true
                let count = frames strip
                let next = moved.add(Pt(30,30))
                strip.setPlacement(placement next larger false)
                check (frames strip=count && strip.bounds.location.y=next.y+larger.height-Dpi.scale 4) "Collapsed strip lost its movement offset"
                check (not shadow.isVisible) "Collapsed strip showed a shadow"
                strip.hideCollapsedBar <- true
                check (alpha()=1uy && strip.bounds.height=Dpi.scale 4) "The hidden edge must still accept hover without showing a bar"
                strip.hideCollapsedBar <- false
                check (alpha()=255uy) "Ordinary auto-hide lost its visible bar"
                // Transferring a popup during minimization can leave it cloaked by DWM
                // even when user32 shows it again. Keep that HWND out of later hit tests.
                let ownedStrip = new TabStrip(monitor)
                try
                    ownedStrip.setTabAppearance(ThemeService.currentAppearance().scaled)
                    for tab in strip.lorder.list do ownedStrip.addTab tab
                    ownedStrip.setPlacement(placement next larger false)
                    ownedStrip.visible <- true
                    ownedStrip.isShrunk <- true
                    use old = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000))
                    let owner = os.windowFromHwnd old.Handle
                    let native = os.windowFromHwnd ownedStrip.hwnd
                    owner.showNoActivate()
                    native.setOwner owner
                    Application.DoEvents()
                    owner.showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE)
                    check (owner.isMinimized && not native.isVisible && ownedStrip.visible) "Minimizing the owner did not hide its popup"
                    // Transfer it before the queued window notifications are dispatched.
                    native.setOwner (os.windowFromHwnd grab.Handle)
                    let focus = WinUserApi.GetForegroundWindow()
                    let before = frames ownedStrip
                    Application.DoEvents()
                    let shownAlpha = alphaProperty.GetValue(ownedStrip) :?> byte
                    check (native.isVisible && ownedStrip.isShrunk && shownAlpha=255uy) "A late hide from the previous owner lost the thin strip"
                    check (frames ownedStrip=before && WinUserApi.GetForegroundWindow()=focus) "Recovering the thin strip repainted or activated it"
                    native.hide()
                    Application.DoEvents()
                    check (not native.isVisible) "An explicit hide was mistaken for the previous owner minimizing"
                    ownedStrip.visible <- true
                    ownedStrip.setMergePreview true
                    Application.DoEvents()
                    check (not native.isVisible) "A deferred refresh exposed the strip during a merge preview"
                    ownedStrip.setMergePreview false
                    native.setOwner os.nullWindow
                finally ownedStrip.destroy()
                // Expanding and collapsing run over a few frames that only move outwards or inwards,
                // and turning back part way starts from where the strip is, not from either end.
                TabReveal.forced <- Some true
                let watch (until:unit -> bool) =
                    let heights = ResizeArray([strip.bounds.size.height])
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while not (until()) && clock.ElapsedMilliseconds<1000L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(2)
                        heights.Add(strip.bounds.size.height)
                    List.ofSeq heights
                let collapsedHeight = strip.bounds.size.height
                let beforeExpand = frames strip
                strip.isShrunk <- false
                let growing = watch (fun () -> strip.bounds.size.height=larger.height && shadow.isVisible)
                check (strip.bounds.size.height=larger.height && shadow.isVisible) "Expanded tabs did not end at full height with their shadow"
                check (frames strip-beforeExpand>=3L && growing |> List.exists(fun h -> h>collapsedHeight && h<larger.height))
                      "Expanding auto-hidden tabs jumped instead of animating"
                check (growing |> List.pairwise |> List.forall(fun (a,b) -> b>=a)) "Expanding tabs shrank on the way"
                check (strip.bounds.location.y=next.y) "Expanded tabs are not back at the strip's own position"
                strip.isShrunk <- true
                let shrinking = watch (fun () -> strip.bounds.size.height<larger.height)
                let partWay = List.last shrinking
                check (partWay>collapsedHeight && strip.bounds.location.y=next.y+larger.height-partWay)
                      "Collapsing jumped to the bar, or moved away from the window edge"
                strip.isShrunk <- false
                let back = watch (fun () -> strip.bounds.size.height=larger.height)
                check (List.min back>=partWay && strip.bounds.size.height=larger.height) "Turning back part way restarted from the bar"
                strip.isShrunk <- true
                watch (fun () -> strip.bounds.size.height=collapsedHeight) |> ignore
                check (strip.bounds.size.height=collapsedHeight && not shadow.isVisible) "Collapsing did not end at the bar without a shadow"
                TabReveal.forced <- Some false
                strip.isShrunk <- false
                strip.visible <- false
                let count = frames strip
                strip.setPlacement(placement start larger false)
                check (frames strip=count && not shadow.isVisible) "Hidden movement painted or showed a shadow"
                strip.visible <- true
                check (strip.bounds.location=start && shadow.isVisible) "Show did not use the latest hidden placement"
                os.windowFromHwnd(strip.hwnd).hide()
                strip.visible <- true
                check (os.windowFromHwnd(strip.hwnd).isVisible && shadow.isVisible) "Equal visibility did not recover an externally hidden strip"
                // External activation still recovers a hidden owned shadow.
                shadow.hide()
                strip.refreshShadow()
                Application.DoEvents()
                check shadow.isVisible "Deferred activation refresh stopped restoring the shadow"
                for dock in [TabDockLeft;TabDockRight] do
                    strip.dock <- dock
                    let columnSize = Dpi.scaleSize(Sz(220,100))
                    for inside in [false;true] do
                        strip.setPlacement(placement start columnSize inside)
                        strip.isShrunk <- false
                        if not inside then
                            do
                                let tabs = strip.lorder.list |> List.take 2
                                let dragged = List.last tabs
                                let landing = Sz(400,300)
                                let at,draw = strip.dragTabs(tabs,dragged)
                                use picture = (draw()).bitmap
                                let first,last = strip.rowTab tabs.Head,strip.rowTab dragged
                                check (at=Pt(0,first.height) && picture.Width=last.width && picture.Height=first.height+last.height)
                                      "The drag image did not carry both tabs at their actual sizes with the grabbed tab under the pointer"
                                let layout = {dragLayout with dock=dock; position=Some 0.75; iconOnly=true}
                                let drag = { sourceInFront=true; tab=dragged; tabOffset=Pt(12,9); tabSize=last.size; layout=layout }
                                let pointer = Pt(900,400)
                                let appearance = ThemeService.currentAppearance().scaled
                                let width = Dpi.scale (fst SettingsCatalog.columnWidthRange)
                                let height = TabMetrics.columnHeight 2 appearance.tabHeight
                                let work = Rect(Pt(0,0),Sz(1800,1000))
                                let column (frame:Rect) =
                                    let decorator = {edge with windowBounds=frame; monitorBounds=List2([work])}
                                    decorator.sidePlacement(dock,width,contentHeight=height,position=0.75)
                                let frame = DragOutPlacement.landing false pointer drag landing appearance "Always" work [work]
                                let tabSize = Sz(width-Dpi.scale 8,max (Dpi.scale 32) appearance.tabHeight)
                                let grip = (column frame).bounds.location.add(Pt(Dpi.scale 4,Dpi.scale 4)).add(drag.offsetIn tabSize)
                                check (grip=pointer && frame.size=landing)
                                      (sprintf "A window dropped from a %A column did not keep its tab under the pointer: %A" dock frame)
                                let x = if dock=TabDockLeft then work.right-Dpi.scale 120 else work.left+Dpi.scale 120
                                let near = Pt(x,400)
                                let fitted = DragOutPlacement.landing false near drag landing appearance "Always" work [work]
                                let actual = (column fitted).bounds.location.add(Pt(Dpi.scale 4,Dpi.scale 4)).add(drag.offsetIn tabSize)
                                check (not (work.completlyContains fitted) && fitted.size=landing && actual=near)
                                      (sprintf "An overhanging %A drop moved the tab from %A to %A" dock near actual)
                                let edgePoint = Pt((if dock=TabDockLeft then work.right-1 else work.left+1),400)
                                let limited = DragOutPlacement.landing false edgePoint drag landing appearance "Always" work [work]
                                check ((limited.intersection work).width=Dpi.scale 48 && limited.size=landing)
                                      "A side drop beyond the last reachable caption did not stop at the minimum"
                                let next = work.move((if dock=TabDockLeft then work.width else -work.width),0)
                                let across = DragOutPlacement.landing false edgePoint drag landing appearance "Always" work [work;next]
                                check (across.location=fitted.location.add(edgePoint.sub near))
                                      "An adjoining monitor did not allow the window to follow its tab across the seam"
                        check (strip.bounds.size=columnSize && shadow.isVisible=not SystemInformation.HighContrast)
                              (sprintf "Expanded vertical column lost its shadow or viewport bounds: dock=%A inside=%b actual=%A expected=%A shadow=%b highContrast=%b" dock inside strip.bounds.size columnSize shadow.isVisible SystemInformation.HighContrast)
                        let last = strip.lorder.list |> List.last
                        strip.zorder <- List2(strip.lorder.list)
                        strip.zorder <- List2(last::(strip.lorder.list |> List.filter((<>)last)))
                        let row,sprite = strip.tabSprites.list |> List.find(fun (_,tab) -> tab.id=last)
                        check (row.y>=0 && row.y+sprite.size.height<=columnSize.height) "Switching to an overflow tab did not reveal its row"
                        strip.isShrunk <- true
                        let edgeWidth = Dpi.scale 4
                        let anchorRight = (dock=TabDockLeft) <> inside
                        check (strip.bounds.width=edgeWidth && strip.bounds.height=columnSize.height && not shadow.isVisible) "Collapsed vertical column retained its shadow or wrong bounds"
                        check (strip.bounds.x=(if anchorRight then start.x+columnSize.width-edgeWidth else start.x)) "Vertical auto-hide detached from the window edge"
                        check ((strip.tryHit(Pt(1,1))).IsSome) "Collapsed vertical edge cannot reveal the column"
                        strip.hideCollapsedBar <- true
                        check (alpha()=1uy && (strip.tryHit(Pt(1,1))).IsSome) "A hidden side tab lost its hover target"
                        strip.isShrunk <- false
                        check (alpha()=255uy) "A revealed side tab remained transparent"
                        strip.hideCollapsedBar <- false
                        check (strip.bounds.location=start && strip.bounds.size=columnSize) "Vertical expansion failed to restore the column"
                        let pointerProperty = typeof<TabStrip>.GetProperty("pointer",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public)
                        let edgePoint = Point(strip.bounds.right-1,strip.bounds.y+columnSize.height/2)
                        pointerProperty.SetValue(strip,box(fun () -> edgePoint))
                        send WindowMessages.WM_MOUSEMOVE (Pt(columnSize.width-1,columnSize.height/2))
                        send WindowMessages.WM_MOUSELEAVE Pt.empty
                        check strip.isMouseOver.value "A stale leave at the expanded side column edge cleared hover"
                        if dock=TabDockRight then
                            pointerProperty.SetValue(strip,box(fun () -> Point(strip.bounds.right+Dpi.scale 12,strip.bounds.y+columnSize.height/2)))
                            send WindowMessages.WM_MOUSELEAVE Pt.empty
                            check strip.isMouseOver.value "Moving just beyond the right screen edge hid the column"
                        if dock=TabDockLeft then
                            pointerProperty.SetValue(strip,box(fun () -> Point(strip.bounds.left-Dpi.scale 12,strip.bounds.y+columnSize.height/2)))
                            send WindowMessages.WM_MOUSELEAVE Pt.empty
                            check strip.isMouseOver.value "Moving just beyond the left screen edge hid the column"
                        pointerProperty.SetValue(strip,box(fun () -> Point(strip.bounds.right+Dpi.scale 40,strip.bounds.y+columnSize.height/2)))
                        send WindowMessages.WM_MOUSELEAVE Pt.empty
                        check (not strip.isMouseOver.value) "Leaving the side column kept hover indefinitely"
                        pointerProperty.SetValue(strip,box(fun () -> Cursor.Position))
                        let fullContentHeight = strip.columnContentHeight
                        let mutable placementChanges = 0
                        use placementWatch = strip.dockChanged.Subscribe(fun () -> placementChanges <- placementChanges+1)
                        strip.addButtonMode <- "Always"
                        let rowStep = (strip.tabLocation (strip.lorder.at 1)).y - (strip.tabLocation strip.lorder.head).y
                        check (strip.columnContentHeight=fullContentHeight+rowStep && placementChanges=1)
                              "Always did not request one extra row in the side column"
                        strip.addButtonMode <- "Hover"
                        check (strip.columnContentHeight=fullContentHeight && placementChanges=2)
                              "Switching to hover did not release the reserved row"
                        placementChanges <- 0
                        strip.removeTab last
                        check (strip.columnContentHeight<fullContentHeight && placementChanges>0) "Removing a vertical tab did not request a shorter column"
                        strip.addTab last
                        check (strip.columnContentHeight=fullContentHeight && placementChanges>1) "Adding a vertical tab did not request a taller column"
                        strip.scrollColumnTo 0
                        let beforeScroll = strip.tabLocation last
                        let beforeCloses = closes.Count
                        let trackX = columnSize.width-Dpi.scale 9
                        send WindowMessages.WM_LBUTTONDOWN (Pt(trackX,Dpi.scale 8))
                        send WindowMessages.WM_MOUSEMOVE (Pt(trackX,columnSize.height-Dpi.scale 8))
                        send WindowMessages.WM_LBUTTONUP (Pt(trackX,columnSize.height-Dpi.scale 8))
                        check ((strip.tabLocation last).y<beforeScroll.y) "Dragging the vertical thumb did not scroll the list"
                        check (closes.Count=beforeCloses) "Scrolling should not close a tab"
                        strip.scrollColumnTo -10000
                        check ((strip.tabLocation strip.lorder.head).y=Dpi.scale 4) "Column scrolling escaped its first row"
                        let firstBeforeMove = strip.tabLocation strip.lorder.head
                        strip.setPlacement(placement (start.add(Pt(10,10))) columnSize inside)
                        check (strip.tabLocation strip.lorder.head=firstBeforeMove) "Moving a window discarded manual column scrolling"
                        strip.setPlacement(placement start columnSize inside)
                        strip.columnWidth <- 220
                        let growsRight = (dock=TabDockRight) <> inside
                        let edgeX = if growsRight then columnSize.width-1 else 1
                        let drag = Dpi.scale 32
                        let beforeClicks = clicks.Count
                        send WindowMessages.WM_LBUTTONDOWN (Pt(edgeX,Dpi.scale 20))
                        strip.isShrunk <- true
                        check (not strip.isShrunk) "Auto-hide interrupted column resizing"
                        send WindowMessages.WM_MOUSEMOVE (Pt(edgeX+drag,Dpi.scale 20))
                        send WindowMessages.WM_LBUTTONUP (Pt(edgeX+drag,Dpi.scale 20))
                        check (strip.columnWidth=(if growsRight then 252 else 188)) "Column resize moved the wrong edge or stored scaled pixels"
                        check (clicks.Count=beforeClicks) "Column resizing activated or dragged a tab"
                        strip.columnWidth <- 9999
                        check (strip.columnWidth=snd SettingsCatalog.columnWidthRange) "Column width exceeded its maximum"
                        strip.columnWidth <- 1
                        check (strip.columnWidth=fst SettingsCatalog.columnWidthRange) "Column width fell below its minimum"
                        check strip.isIconOnly "Minimum column width did not show an icon rail"
                        strip.setPlacement(placement start (Sz(Dpi.scale 48,columnSize.height)) inside)
                        let iconEdge = if growsRight then Dpi.scale 48-1 else 1
                        let outward = if growsRight then Dpi.scale 32 else -Dpi.scale 32
                        send WindowMessages.WM_LBUTTONDOWN (Pt(iconEdge,Dpi.scale 20))
                        send WindowMessages.WM_MOUSEMOVE (Pt(iconEdge+outward,Dpi.scale 20))
                        send WindowMessages.WM_LBUTTONUP (Pt(iconEdge+outward,Dpi.scale 20))
                        check (strip.columnWidth=80 && not strip.isIconOnly) "Icon rail could not be expanded by dragging its edge"
                        strip.columnWidth <- 220
                        strip.setPlacement(placement start columnSize inside)
                        strip.scrollColumnTo 0
                        let dragged = strip.lorder.head
                        strip.slide <- Some(dragged,0)
                        strip.dragScrollPoint <- Some(Pt(Dpi.scale 50,columnSize.height-1))
                        let pumpDrag duration =
                            let clock = Diagnostics.Stopwatch.StartNew()
                            while clock.ElapsedMilliseconds<int64 duration do
                                Application.DoEvents()
                                Threading.Thread.Sleep(2)
                        pumpDrag 260
                        let scrolledRow = strip.tabLocation last
                        check (scrolledRow.y<columnSize.height) "Holding a dragged tab at the bottom did not scroll"
                        strip.dragScrollPoint <- Some(Pt(Dpi.scale 50,columnSize.height/2))
                        let centeredRow = strip.tabLocation last
                        pumpDrag 180
                        check (strip.tabLocation last=centeredRow) "Drag scrolling continued in the middle of the column"
                        strip.dragScrollPoint <- Some(Pt(Dpi.scale 50,1))
                        pumpDrag 260
                        check ((strip.tabLocation last).y>scrolledRow.y) "Holding a dragged tab at the top did not scroll back"
                        strip.dragScrollPoint <- None
                        strip.slide <- None
                        let stoppedRow = strip.tabLocation last
                        pumpDrag 180
                        check (strip.tabLocation last=stoppedRow) "Drag scrolling survived a completed drag"
                        TabReveal.forced <- Some true
                        let watchWidth until =
                            let widths = ResizeArray([strip.bounds.width])
                            let clock = Diagnostics.Stopwatch.StartNew()
                            while not (until()) && clock.ElapsedMilliseconds<1000L do
                                Application.DoEvents()
                                Threading.Thread.Sleep(2)
                                widths.Add(strip.bounds.width)
                                let bounds = strip.bounds
                                let buttonBottom =
                                    strip.sprite.children.list |> List.tryPick(fun (pt,child) ->
                                        match child with :? AddButtonSprite as button -> Some(pt.y+button.size.height) | _ -> None)
                                let expectedHeight = max columnSize.height (defaultArg buttonBottom 0)
                                check (bounds.y=start.y && bounds.height=expectedHeight) "Side animation moved or resized its rows vertically"
                                check ((if anchorRight then bounds.right=start.x+columnSize.width else bounds.left=start.x)) "Side animation drifted away from the attached edge"
                            List.ofSeq widths
                        let beforeSideCollapse = frames strip
                        strip.isShrunk <- true
                        watchWidth (fun () -> strip.bounds.width=edgeWidth) |> ignore
                        check (strip.bounds.width=edgeWidth && (TestInit.isCoverage || frames strip-beforeSideCollapse>=3L))
                              "Animated side collapse jumped or did not finish at the edge"
                        let beforeSideExpand = frames strip
                        strip.isShrunk <- false
                        let revealPoint = Point(start.x+columnSize.width/2,start.y+columnSize.height/2)
                        pointerProperty.SetValue(strip,box(fun () -> revealPoint))
                        send WindowMessages.WM_MOUSELEAVE Pt.empty
                        check strip.isMouseOver.value "Moving into the revealing column cleared hover before it reached the pointer"
                        let expanding = watchWidth (fun () -> strip.bounds.width=columnSize.width && (SystemInformation.HighContrast || shadow.isVisible))
                        check (strip.bounds.width=columnSize.width && (TestInit.isCoverage || frames strip-beforeSideExpand>=3L)) "Side expansion jumped or failed to finish"
                        check (expanding |> List.pairwise |> List.forall(fun (a,b) -> b>=a)) "Side expansion ran backwards"
                        // A single DoEvents can drain several timer ticks. Reverse at a known instant
                        // after checking both complete animations using the real timer above.
                        strip.isShrunk <- true
                        let step = typeof<TabStrip>.GetMethod("stepReveal",BindingFlags.Instance ||| BindingFlags.NonPublic)
                        step.Invoke(strip,[|box (TabReveal.duration/3.0)|]) |> ignore
                        let partialWidth = strip.bounds.width
                        check (partialWidth>edgeWidth && partialWidth<columnSize.width) "Side collapse skipped intermediate frames"
                        strip.isShrunk <- false
                        let reversed = watchWidth (fun () -> strip.bounds.width=columnSize.width && (SystemInformation.HighContrast || shadow.isVisible))
                        check (List.min reversed>=partialWidth && strip.bounds.width=columnSize.width) "Reversing side reveal restarted at the edge"
                        pointerProperty.SetValue(strip,box(fun () -> Cursor.Position))
                        send WindowMessages.WM_MOUSELEAVE Pt.empty
                        TabReveal.forced <- Some false
                strip.dock <- TabDockTop
                // Real popup HWNDs cover the strip; coordinate polling must respect their hit test.
                TabReveal.forced <- Some false
                strip.dock <- TabDockLeft
                strip.isShrunk <- false
                strip.setPlacement(placement (Pt(40,40)) (Dpi.scaleSize(Sz(220,300))) true)
                // In a column the gap between two rows, and the column's margins, are their tabs'
                // own: over them the pointer was over no tab, and a tab's preview went away on the
                // way to the next one.
                do
                    let rows = strip.tabSprites.list |> List.sortBy(fun (location:Pt,_) -> location.y)
                    match rows with
                    | (first,firstSprite)::(second,secondSprite)::_ ->
                        let gapY = (first.y+firstSprite.size.height+second.y)/2
                        check (second.y>first.y+firstSprite.size.height) (sprintf "The column fixture has no gap between rows: %A %A" first second)
                        let hitIn pt = strip.tryHit(pt) |> Option.map fst
                        check ((hitIn (Pt(first.x+firstSprite.size.width/2,gapY))).IsSome) "The gap between two rows of a column was over no tab"
                        check (hitIn (Pt(1,first.y+firstSprite.size.height/2))=Some firstSprite.id) "The column's margin beside a tab was over no tab"
                    | _ -> failwith "The column fixture has fewer than two tabs"
                let item = CmiRegular({text="Command";image=None;flags=List2();click=ignore})
                let popup = CmiPopUp({text="Options";image=None;items=List2([item])})
                use overlay = new ThemedContextMenu(List2([item;popup]),ignore)
                check (not (WindowCloaking.IsCloaked strip.hwnd)) "The column was cloaked before its menu opened"
                overlay.Show(strip.hwnd,60,60)
                Application.DoEvents()
                // The centre of a submenu item can be outside the column altogether.
                let column = strip.bounds.Rectangle
                let windowAt (point:Point) = WinUserApi.WindowFromPoint(Pt(point.X,point.Y).POINT)
                let pointOn (entry:ToolStripItem) =
                    let rect = Rectangle.Intersect(column,entry.Owner.RectangleToScreen(entry.Bounds))
                    check (rect.Width>0 && rect.Height>0) "The menu item did not overlap the column"
                    let point = Point(rect.X+rect.Width/2,rect.Y+rect.Height/2)
                    check (strip.tryHit(Pt(point.X-column.X,point.Y-column.Y))).IsSome "The menu item did not cover a tab"
                    check (windowAt point=entry.Owner.Handle) "Popup test pointer did not hit the real menu"
                    point
                let setPointer point = pointerProperty.SetValue(strip,box(fun () -> point))
                let point = pointOn overlay.Items.[0]
                setPointer point
                api.setValue("enableHoverActivate",box true)
                let beforePopup = activations.Count
                send WindowMessages.WM_MOUSELEAVE Pt.empty
                strip.refreshHover()
                check (not strip.isMouseOver.value && activations.Count=beforePopup) "Polling through a menu highlighted or activated underlying tabs"
                let parent = overlay.Items.[1] :?> ToolStripMenuItem
                parent.ShowDropDown()
                Application.DoEvents()
                let submenuPoint = pointOn parent.DropDownItems.[0]
                setPointer submenuPoint
                strip.refreshHover()
                check (not strip.isMouseOver.value && activations.Count=beforePopup) "A submenu allowed underlying tab hover"
                parent.HideDropDown()
                overlay.Close()
                Application.DoEvents()
                api.setValue("enableHoverActivate",box false)
                for uncovered in [point;submenuPoint] do
                    check (windowAt uncovered=strip.hwnd) "Closing the menu did not uncover the column"
                    setPointer uncovered
                    strip.refreshHover()
                    check strip.isMouseOver.value "Closing a covering menu did not restore tab hover"
                use cover = new Form(ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,
                                     StartPosition=FormStartPosition.Manual,Location=Point(80,80),Size=Size(120,100),TopMost=true)
                WinUserApi.ShowWindow(cover.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                Application.DoEvents()
                setPointer (Point(100,100))
                strip.refreshHover()
                check (not strip.isMouseOver.value) "A covering application window allowed tab hover"
                cover.Hide()
                strip.refreshHover()
                check strip.isMouseOver.value "Removing a covering application window did not restore tab hover"
                pointerProperty.SetValue(strip,box(fun () -> Cursor.Position))
            finally strip.destroy()
        do
            let os = OS()
            let aw = new AnimationWindow(os)
            try
                aw.setLocation(Pt(-9500,-9500))
                aw.setImage(Img(Sz(24,24)))
                aw.setIsVisible true
                aw.setImageAt(Img(Sz(48,48)),Pt(-9400,-9350))
                check (os.windowFromHwnd(aw.hwnd).bounds=Rect(Pt(-9400,-9350),Sz(48,48)))
                      "AnimationWindow.setImageAt did not move and resize atomically"
            finally aw.Dispose()
        printfn "PASS: unchanged hover/moves skip rendering; cross-tab hover, clicks, capture, close, resize, direction, collapse and shadow recovery."
    finally
        Dpi.set originalDpi
        Environment.CurrentDirectory <- original
TestInit.run main
