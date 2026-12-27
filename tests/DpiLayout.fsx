#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.IO
open System.Windows.Forms
open System.Runtime.InteropServices
open Bemo
module Native =
    [<DllImport("user32.dll")>]
    extern bool GetGUIThreadInfo(int threadId, GUITHREADINFO& info)
    [<DllImport("kernel32.dll")>]
    extern int GetCurrentThreadId()
    [<DllImport("user32.dll")>]
    extern IntPtr SetThreadDpiAwarenessContext(IntPtr context)
    [<DllImport("user32.dll")>]
    extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam)
let check condition message = if not condition then failwith message
let main() =
    Application.EnableVisualStyles()
    // Settings rows read the theme palette, which comes from the settings service.
    // An isolated settings directory keeps real preferences untouched.
    let originalDirectory = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","dpi-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    use settings = new Settings(true, saveDelay=0)
    // The host has no .config file, like the shipped exe: TestInit supplied the option.
    let dpiHelper = typeof<Form>.Assembly.GetType("System.Windows.Forms.DpiHelper",true)
    check (dpiHelper.GetProperty("EnableDpiChangedMessageHandling",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Static).GetValue(null) :?> bool)
          "WinForms will not rescale forms without WindowTabs.exe.config"
    let previous = Native.SetThreadDpiAwarenessContext(IntPtr(-4))
    let originalDpi = Dpi.value()
    try
        for dpi in [96;144;192] do
            Dpi.set dpi
            let frame = Rect(Pt(100,100),Dpi.scaleSize(Sz(600,400)))
            let row = { windowBounds=frame; monitorBounds=List2([Rect(Pt(),Dpi.scaleSize(Sz(1920,1080)))])
                        decoratorHeight=Dpi.scale 25; decoratorHeightOffset=0
                        decoratorIndentNormal=Dpi.scale 3; decoratorIndentFlipped=Dpi.scale 80 }
            let smallScreen = Rect(Pt(),Sz(1024,768))
            let checkAt x y expected =
                let placement = {row with windowBounds=Rect(Pt(x,y),Sz(600,400));monitorBounds=List2([smallScreen])}
                check (placement.shouldShowInside=expected) "Wrong strip side on a small work area"
            checkAt 0 (Dpi.scale 5) true
            checkAt 0 (Dpi.scale 50) false
            checkAt 1024 0 false
            let corners = Dpi.scale 8
            let room = frame.width-2*corners
            let outside = row.topPlacement(room+1)
            check (not outside.showInside && outside.bounds.left=frame.left+corners && outside.bounds.right=frame.right-corners)
                  "A nearly full outside row overhangs the upper corners"
            check (row.topPlacement(room).bounds=row.bounds) "A row with room beside it gained extra margins"
            let indented = { row with decoratorIndentNormal=Dpi.scale 18 }
            check (indented.topPlacement(frame.width).bounds=indented.bounds) "Corner clearance added to a wider custom margin"
            let inside = { row with windowBounds=frame.move(0,-frame.y) }
            let dark = Color.FromArgb(33,31,32)
            let first,second = Tab(IntPtr 1),Tab(IntPtr 2)
            let order = List2([second;first])
            let cached = Map.ofList [first,dark]
            check (UnifiedBar.colorFor order cached=Some dark &&
                   UnifiedBar.colorFor order (Map.add second Color.White cached)=Some Color.White &&
                   UnifiedBar.colorFor (List2([first;second])) (Map.add second Color.White cached)=Some dark &&
                   UnifiedBar.colorFor (List2([second])) cached=None)
                  "Switching tabs must reuse a cached caption without borrowing from a removed tab"
            let samples = [dark;Color.White;dark;Color.FromArgb(34,32,33);Color.Black;dark]
            check (UnifiedBar.dominant samples=Some dark && UnifiedBar.dominant [Color.Red;Color.Black;Color.Blue;Color.White;Color.Green]=None)
                  "Unified caption sampling should ignore text and reject mixed backgrounds"
            for color in [dark;Color.White;Color.Gray] do
                let matched = UnifiedBar.matchCaption color Theme.light
                let levels = [color;matched.tabNormalBgColor;matched.tabHighlightBgColor;matched.tabActiveBgColor] |> List.map TextContrast.luminance
                check ((levels=List.sort levels || levels=List.sortDescending levels) && List.distinct levels=levels &&
                       matched.tabBorderColor<>matched.tabNormalBgColor &&
                       TextContrast.ratio matched.tabTextColor matched.tabNormalBgColor>=TextContrast.minimum)
                      "Caption matching lost contrast or active tab emphasis"
            let unified = row.topPlacement(room+1,unified=true)
            check (unified.bounds.left=frame.left && unified.bounds.right=frame.right && unified.bounds.bottom=frame.top+1)
                  "Unified tabs must overlap the translucent top edge by one physical pixel"
            check (inside.topPlacement(frame.width,unified=true)=inside.topPlacement(frame.width))
                  "Unified changed an inside row"
            let permanent = inside.maximizedTopPlacement(false)
            let expanded = inside.maximizedTopPlacement(true)
            let reserve = Dpi.scale TabGeometry.captionButtonsReserve
            check (permanent.showInside && permanent.bounds.location=inside.windowBounds.location &&
                   permanent.bounds.right=inside.windowBounds.right-reserve)
                  "A permanent full-width bar must leave the native caption controls uncovered"
            check (expanded.showInside && expanded.bounds.location=inside.windowBounds.location && expanded.bounds.width=frame.width)
                  "An auto-hidden full-width bar should expand across the work area"
            use flat = (UnifiedBar.maximized dark false (Img(expanded.bounds.size))).bitmap
            check ([0;flat.Width-1] |> List.forall(fun x -> flat.GetPixel(x,0).A=255uy && flat.GetPixel(x,flat.Height-1).A=255uy))
                  "Maximized bars must have four square corners"
            use edge = (UnifiedBar.maximized dark true (Img(Sz(frame.width,Dpi.scale 4)))).bitmap
            check (edge.GetPixel(0,0).A=255uy && edge.GetPixel(frame.width-reserve-1,0).A=255uy &&
                   edge.GetPixel(frame.width-reserve,0).A=0uy && edge.GetPixel(frame.width-1,0).A=0uy)
                  "The collapsed bar must reveal on empty space but pass through caption button clicks"
            let size = unified.bounds.size
            use bar = (UnifiedBar.compose Theme.light (Rectangle(Point.Empty,size.Size)) size.Size (Img(size))).bitmap
            check (bar.GetPixel(0,0).A=0uy && bar.GetPixel(0,size.height-1).A=255uy &&
                   bar.GetPixel(size.width-1,size.height-1).A=255uy)
                  "Unified tabs need rounded upper corners and a solid lower edge"
            let rowRect = Rectangle(Point.Empty,size.Size)
            let join = UnifiedBar.join Theme.light.tabNormalBgColor rowRect corners bar
            use joined = join.bitmap
            let seam = frame.top-unified.bounds.top
            check ([0..size.width-1] |> List.forall(fun x -> joined.GetPixel(x,seam).ToArgb()=Theme.light.tabNormalBgColor.ToArgb()))
                  "The native stroke must be covered by the bar itself without a contrasting divider"
            check ([corners..size.width-corners-1] |> List.forall(fun x -> joined.GetPixel(x,seam+1).A=0uy))
                  "The Unified strip covered the caption below the top stroke"
            check (joined.GetPixel(0,size.height).ToArgb()=Theme.light.tabNormalBgColor.ToArgb() && joined.GetPixel(size.width-1,size.height).A=255uy &&
                   joined.GetPixel(size.width/2,size.height+1).A=0uy && joined.GetPixel(corners-1,size.height+corners-1).A=0uy)
                  "Only the two missing native corners should be filled below the seam"
            use square = (UnifiedBar.join Theme.light.tabNormalBgColor rowRect 0 bar).bitmap
            check (square.Height=size.height) "Square frames need no extra fill below the overlap"
            let overlay = inside.topPlacement(frame.width)
            check (overlay.showInside && overlay.bounds=inside.insideBounds) "Corner clearance changed a title-bar overlay"
            // The bottom row mirrors the top one: under the window, clear of its lower corners, or over
            // its lower edge where the screen leaves no room beneath.
            let beneath = row.bottomPlacement(room)
            check (not beneath.showInside && beneath.bounds=Rect(Pt(frame.x+row.decoratorIndentNormal,frame.bottom-row.decoratorHeightOffset),
                                                                 Sz(frame.width-2*row.decoratorIndentNormal,row.decoratorHeight)))
                  "A bottom row did not stand under the window's lower edge"
            let fullRow = row.bottomPlacement(room+1)
            check (not fullRow.showInside && fullRow.bounds.left=frame.left+corners && fullRow.bounds.right=frame.right-corners)
                  "A nearly full bottom row overhangs the lower corners"
            let screen = Dpi.scaleSize(Sz(1920,1080))
            let lowest = { row with windowBounds=Rect(Pt(100,screen.height-frame.height),frame.size) }
            let lower = lowest.bottomPlacement(frame.width)
            check (lower.showInside && lower.bounds.bottom=screen.height && lower.bounds.width=frame.width-2*row.decoratorIndentNormal)
                  "A bottom row did not end on the last row of a window that ends where the screen does"
            let work = Rect(Pt(0,0),Sz(screen.width,screen.height-Dpi.scale 48))
            let fullscreen = { row with windowBounds=Rect(Pt(0,0),screen); monitorBounds=List2([work]) }
            let fullBottom = fullscreen.bottomPlacement(frame.width)
            check (fullBottom.showInside && fullBottom.bounds.bottom=work.bottom)
                  "Fullscreen bottom tabs fell below the work area"
            let behindTaskbar = { row with windowBounds=Rect(Pt(100,work.bottom-frame.height+Dpi.scale 20),frame.size); monitorBounds=List2([work]) }
            let clampedBottom = behindTaskbar.bottomPlacement(frame.width)
            check (clampedBottom.showInside && clampedBottom.bounds.bottom=work.bottom)
                  "Window extending behind taskbar left bottom tabs behind taskbar"
            let offscreen = { row with windowBounds=Rect(Pt(-20000,-20000),frame.size); monitorBounds=List2([work]) }
            let offscreenBottom = offscreen.bottomPlacement(room)
            check (not offscreenBottom.showInside && offscreenBottom.bounds.top=offscreen.windowBounds.bottom-offscreen.decoratorHeightOffset)
                  "Off-screen fixture window should remain unclamped"
            // A tab dropped on the desktop keeps its place under the pointer whichever side of the
            // window its row lies: the window starts below a row over it and ends above one under it.
            let overlapping = { row with decoratorHeightOffset=Dpi.scale 2 }
            let hold,grab = Pt(Dpi.scale 700,Dpi.scale 600),Pt(Dpi.scale 12,Dpi.scale 9)
            let appearance =
                { ThemeService.currentAppearance().scaled with
                    tabHeight=row.decoratorHeight; tabMaxWidth=Dpi.scale 100
                    tabHeightOffset=overlapping.decoratorHeightOffset; tabIndentNormal=row.decoratorIndentNormal }
            for below in [false;true] do
                let layout = {border=None; dock=(if below then TabDockBottom else TabDockTop); columnWidth=220
                              inheritWidth=false;inheritIcons=false;inheritDock=false;inheritAlignment=false;normalAlignment=TabLeft; insideAlignment=TabLeft; iconOnly=false; position=None
                              transparentMode=false; keepWindowSizes=false}
                let drag = { sourceInFront=true; tab=Tab IntPtr.Zero; tabOffset=grab; tabSize=Sz(Dpi.scale 100,row.decoratorHeight-1)
                             layout=layout }
                let landed = { overlapping with windowBounds=DragOutPlacement.landing false hold drag frame.size appearance "Never" work [work] }
                let placed = if below then landed.bottomPlacement(Dpi.scale 100) else landed.topPlacement(Dpi.scale 100)
                // The tab starts one pixel into a top row and on the first row of a bottom one.
                let tabTop = if below then 0 else 1
                check (not placed.showInside && placed.bounds.location.add(Pt(Dpi.scale 8,tabTop))=hold.sub(grab) && landed.windowBounds.size=frame.size)
                      (sprintf "A window dropped from a %s row did not keep its tab under the pointer: row at %A for the pointer at %A" (if below then "bottom" else "top") placed.bounds hold)
                let centre = {drag with layout={layout with normalAlignment=TabCenter}; tabOffset=Pt(drag.tabSize.width/2,grab.y)}
                let neighbour = work.move(-work.width,0)
                for x in [Dpi.scale 100; work.right-Dpi.scale 100; Dpi.scale 1] do
                    let edge = Pt(x,hold.y)
                    let result = DragOutPlacement.landing false edge centre frame.size appearance "Hover" work [work;neighbour]
                    check (abs(result.x+frame.width/2-x)<=1 && result.size=frame.size && not (work.completlyContains result))
                          (sprintf "A centred tab at %A was moved to fit its whole window: %A" edge result)
                let above = work.move(0,-work.height)
                let crossing = Rect(Pt(hold.x,-frame.height/2),frame.size)
                check (DragOutPlacement.reachable [work;above] crossing=crossing)
                      "A reachable caption on the adjacent monitor was pulled back"
                let recovered = DragOutPlacement.reachable [work] crossing
                check (recovered.top=work.top+Dpi.scale 12-Dpi.scale 32 && recovered.size=frame.size)
                      "An inaccessible title bar did not move just far enough to grab"
            for dock in [TabDockLeft;TabDockRight] do
                for inside in [false;true] do
                    let area = Rect(Pt(0,0),Sz(Dpi.scale 1920,Dpi.scale 1080))
                    let bounds = if inside then area else Rect(Pt(Dpi.scale 400,Dpi.scale 100),Sz(Dpi.scale 600,Dpi.scale 500))
                    let decorator = { windowBounds=bounds;monitorBounds=List2([area]);decoratorHeight=Dpi.scale 32
                                      decoratorHeightOffset=0;decoratorIndentNormal=0;decoratorIndentFlipped=0 }
                    let inset = if inside then Dpi.scale 32 else 0
                    for count in [1;3;100] do
                        let content = count*Dpi.scale 36+Dpi.scale 4
                        let height = min content (bounds.height-inset)
                        for alignment in [TabLeft;TabCenter;TabRight] do
                            let placed = decorator.sidePlacement(dock,Dpi.scale 220,contentHeight=content,alignment=alignment)
                            let spare = bounds.height-inset-height
                            let offset = match alignment with TabLeft -> 0 | TabCenter -> spare/2 | TabRight -> spare
                            check (placed.showInside=inside && placed.bounds.height=height) "Vertical column did not fit its tabs within the available height"
                            check (placed.bounds.y=bounds.y+inset+offset) "Vertical alignment ignored available height or the title-bar inset"
                        // A column dragged down the side takes that share of the room left beside
                        // it, whatever its alignment, and its room is reported for the drag.
                        for fraction in [0.0;0.25;1.0] do
                            let placed = decorator.sidePlacement(dock,Dpi.scale 220,contentHeight=content,alignment=TabRight,position=fraction)
                            let spare = bounds.height-inset-height
                            check (placed.bounds.y=bounds.y+inset+int(System.Math.Round(float spare*fraction))) "A dragged column was not placed at its share of the room"
                            check (decorator.sideSpan(dock,Dpi.scale 220,contentHeight=content,position=fraction)=(bounds.y+inset,spare)) "A column's room along the side was misreported"
                            if inside && dock=TabDockRight then
                                check (placed.bounds.right=area.right) "Right overlay left an unwanted edge gap"
                            if not inside then
                                check ((if dock=TabDockLeft then placed.bounds.right=bounds.left+Dpi.scale 1
                                        else placed.bounds.left=bounds.right-Dpi.scale 1))
                                      "Outside side column does not overlap the application's visible frame"
                    let small,tall = Dpi.scale 112,Dpi.scale 256
                    for fraction in [None;Some 0.25;Some 1.0] do
                        let anchor = decorator.sidePlacement(dock,Dpi.scale 220,contentHeight=small,alignment=TabCenter,?position=fraction,maximized=inside)
                        let opened,column = decorator.sideColumn(dock,Dpi.scale 220,tall,small,TabCenter,inside,fraction,false)
                        let middle = column.bounds ((small+tall)/2)
                        check (column.bounds small=anchor.bounds && opened.showInside=inside && opened.bounds.height=tall &&
                               opened.bounds.top=min anchor.bounds.y (bounds.bottom-tall) && opened.bounds.bottom<=bounds.bottom &&
                               middle.y<=anchor.bounds.y && middle.y>=opened.bounds.y)
                              "An accordion moved its anchor before it ran out of room below"
                        let overflow = column.bounds (area.height*2)
                        check (overflow.top=bounds.top+inset && overflow.bottom=bounds.bottom)
                              "A tall accordion grew beyond the available side of the window"
                    if not inside then
                        let clipped = {decorator with windowBounds=bounds.move(0,area.bottom-bounds.bottom+Dpi.scale 80)}
                        let opened,_ = clipped.sideColumn(dock,Dpi.scale 220,bounds.height,small,TabCenter,false,None,false)
                        check (not opened.showInside && opened.bounds.bottom=area.bottom)
                              "Growing the column on a clipped window crossed the monitor edge"
                    let maximized = {decorator with windowBounds=area.inflate(Dpi.scale 8,Dpi.scale 8)}
                    let overlay = maximized.sidePlacement(dock,Dpi.scale 220,contentHeight=Dpi.scale 120)
                    check (area.completlyContains overlay.bounds) "Maximized invisible frame placed the trigger beyond the screen"
                    if dock=TabDockRight then
                        check (overlay.bounds.right=area.right) "Maximized overlay did not attach to the visible screen edge"
                    let shifted = {decorator with windowBounds=area.move(-1,-1)}
                    let flush = shifted.sidePlacement(dock,Dpi.scale 220,contentHeight=Dpi.scale 120,maximized=true)
                    check (flush.showInside && (if dock=TabDockLeft then flush.bounds.left=area.left else flush.bounds.right=area.right))
                          "Top-strip offset left a gap next to a maximized side column"
                    check (flush.bounds.top>=area.top+Dpi.scale 32) "Maximized side column inherited the top-strip offset"
            let rightScreen = Rect(Pt(0,0),Dpi.scaleSize(Sz(1920,1080)))
            for dock in [TabDockLeft;TabDockRight] do
                let half =
                    if dock=TabDockRight then Rect(rightScreen.location,Sz(rightScreen.width/2,rightScreen.height))
                    else Rect(Pt(rightScreen.width/2,0),Sz(rightScreen.width/2,rightScreen.height))
                let decorator = {windowBounds=half;monitorBounds=List2([rightScreen]);decoratorHeight=Dpi.scale 32
                                 decoratorHeightOffset=0;decoratorIndentNormal=0;decoratorIndentFlipped=0}
                let placed = decorator.sidePlacement(dock,Dpi.scale 220,contentHeight=Dpi.scale 120)
                check (not placed.showInside && (if dock=TabDockLeft then placed.bounds.right=half.left+Dpi.scale 1
                                                 else placed.bounds.left=half.right-Dpi.scale 1))
                      "Half-screen side column left a seam at the adjoining window edge"
            let leftScreen = rightScreen.move(-rightScreen.width,0)
            for owner,dock in [rightScreen,TabDockLeft;leftScreen,TabDockRight] do
                let decorator = {windowBounds=owner;monitorBounds=List2([leftScreen;rightScreen]);decoratorHeight=Dpi.scale 32
                                 decoratorHeightOffset=0;decoratorIndentNormal=0;decoratorIndentFlipped=0}
                let side = decorator.sidePlacement(dock,Dpi.scale 220,contentHeight=Dpi.scale 120)
                check (side.showInside && owner.completlyContains side.bounds) "Side column crossed into the neighboring monitor"
        Dpi.set originalDpi
        use form = new Form(AutoScaleDimensions=SizeF(float32(Dpi.value()),float32(Dpi.value())),AutoScaleMode=AutoScaleMode.Dpi,
                            ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ClientSize=Size(980,760))
        form.DpiChanged.Add(fun e -> Dpi.set e.DeviceDpiNew)
        let sidebar = new Panel(Dock=DockStyle.Left,Width=Dpi.scale 208)
        let page = new SettingsPage()
        let field = new SettingsCombo([|"System";"Light";"Dark"|])
        SettingsUi.row page.contentTable "Theme" "" field |> ignore
        form.Controls.Add(page)
        form.Controls.Add(sidebar)
        form.Show()
        Application.DoEvents()
        let start = Dpi.forWindow form.Handle
        Dpi.set start
        let width = sidebar.Width
        let memory = Marshal.AllocHGlobal(16)
        try
            for _ in 1..5 do
                for dpi in [120;144;192;96;start] do
                    let bounds = form.Bounds
                    [bounds.Left;bounds.Top;bounds.Right;bounds.Bottom] |> List.iteri(fun i value -> Marshal.WriteInt32(memory,i*4,value))
                    Native.SendMessage(form.Handle,0x02E0,IntPtr(dpi ||| (dpi <<< 16)),memory) |> ignore
                    Application.DoEvents()
                    check (Dpi.value()=dpi) (sprintf "Form did not process DPI change: expected %d got %d" dpi (Dpi.value()))
                    check (abs(sidebar.Width-Dpi.scaleAt dpi 208)<=2) (sprintf "Sidebar at %d: expected %d, got %d (start %d, initial %d)" dpi (Dpi.scaleAt dpi 208) sidebar.Width start width)
                    check (field.Width>0 && field.Height>=Dpi.scale 30) "Editor clipped after DPI transition"
            check (abs(sidebar.Width-width)<=2) "Repeated DPI changes caused layout drift"
        finally Marshal.FreeHGlobal(memory)
        form.Close()
        let moveThemeWindow (window:Form) checkLayout =
            window.StartPosition <- FormStartPosition.Manual
            window.Location <- Point(-20000,-20000)
            window.ShowInTaskbar <- false
            window.Show()
            Application.DoEvents()
            let original = window.Size
            let memory = Marshal.AllocHGlobal(16)
            try
                for dpi in [144;192;96;start] do
                    let bounds = window.Bounds
                    [bounds.Left;bounds.Top;bounds.Left+original.Width*dpi/start;bounds.Top+original.Height*dpi/start]
                    |> List.iteri(fun i value -> Marshal.WriteInt32(memory,i*4,value))
                    Native.SendMessage(window.Handle,0x02E0,IntPtr(dpi ||| (dpi <<< 16)),memory) |> ignore
                    Application.DoEvents()
                    check (Dpi.value()=dpi) ("DPI did not follow "+window.Name)
                    let verify() = checkLayout (fun name -> window.Controls.Find(name,true).[0])
                    verify()
                    if dpi=192 then
                        // A small work area can cap even the normal minimum size.
                        let minimum = window.MinimumSize
                        window.MinimumSize <- Size.Empty
                        window.Size <- Size(1024,740)
                        Application.DoEvents()
                        verify()
                        window.MinimumSize <- minimum
            finally Marshal.FreeHGlobal(memory)
            window.Close()
        use gallery = new TabThemeGallery(settings)
        moveThemeWindow gallery (fun find ->
            let table = find "theme-table"
            let expand,collapse = find "theme-expand-all",find "theme-collapse-all"
            let library,create,more = find "theme-library-actions",find "theme-new",find "theme-more"
            check (expand.Bottom<Dpi.scale 37 && expand.Right<collapse.Left && collapse.Right<table.Width &&
                   collapse.Top=expand.Top && expand.Left>table.Width/2 && table.Bottom<(find "theme-close").Top &&
                   table.Left=Dpi.scale 18 && gallery.ClientSize.Width-table.Right=table.Left &&
                   library.Parent=table && library.Top=expand.Top &&
                   library.Bottom=expand.Bottom && library.Right<expand.Left &&
                   create.Right<more.Left && more.Right<=library.ClientSize.Width)
                  (sprintf "Theme table clipped at %d DPI. Client %A, table %A, actions %A, new %A, more %A"
                           (Dpi.value()) gallery.ClientSize table.Bounds library.Bounds create.Bounds more.Bounds))
        use editor = new TabThemeEditor(settings,None,(ThemeRegistry.tryFind "Ocean").Value,false)
        moveThemeWindow editor (fun find ->
            let sample,input = find "theme-preview",find "activeBg"
            let colors,effects = find "theme-colors",find "theme-effects"
            check (colors.Visible && effects.Visible && colors.Right<effects.Left && colors.Top=effects.Top &&
                   colors.Bottom=effects.Bottom && effects.Bottom<sample.Top && sample.Height<=Dpi.scale 56 &&
                   sample.Left=colors.Left && sample.Right=effects.Right && sample.Bottom<(find "theme-save").Top &&
                   input.Width>=Dpi.scale 110 && input.Right<=input.Parent.Width)
                  (sprintf "Theme editor clipped at %d DPI. Preview %A, input %A, row %A" (Dpi.value()) sample.Bounds input.Bounds input.Parent.Bounds)
            let picker = (input :?> SettingsColorInput).Picker
            picker.ApplyTheme()
            let source = picker.Controls.Find("activeBg-adaptive",true).[0]
            check (source.Height=Dpi.scale 28 && source.Right<=source.Parent.Width &&
                   source.Parent.Top=Dpi.scale 266 && source.Parent.Bottom=picker.Height &&
                   source.Bottom<=source.Parent.Height)
                  (sprintf "The colour sources clipped at %d DPI" (Dpi.value())))
        use jsonEditor = new TabThemeEditor(settings,None,(ThemeRegistry.tryFind "retro-terminal").Value,true,startInJson=true)
        moveThemeWindow jsonEditor (fun find ->
            let field,vertical = find "theme-json",find "theme-json-vertical"
            let cancel,save = find "theme-cancel",find "theme-save"
            check (field.ClientSize=field.Parent.ClientSize && vertical.Visible && vertical.Left>=field.Parent.Right &&
                   abs(vertical.Width-Dpi.scale 14)<=2 && not (find "theme-json-horizontal").Visible)
                  (sprintf "JSON tracks at %d DPI. Client %A, viewport %A, bar %A" (Dpi.value()) field.ClientSize field.Parent.Bounds vertical.Bounds)
            check (save.Left-cancel.Right=Dpi.scale 8 && save.Right=jsonEditor.ClientSize.Width-Dpi.scale 22 &&
                   cancel.Top=save.Top && cancel.Top>field.Parent.Bottom && save.Bottom<=jsonEditor.ClientSize.Height)
                  (sprintf "Theme editor actions overlapped at %d DPI" (Dpi.value())))
        use photo = new Bitmap(313,71)
        let tile = TabImage.Crop(photo,Rectangle(Point.Empty,photo.Size))
        let variant = (ThemeRegistry.tryFind "Ocean").Value.light.Value
        use picker = new TabImagePicker(false,{variant with fill=ImageSpec(tile,RepeatImage)},"Off")
        moveThemeWindow picker (fun find ->
            let control key = find ("theme-image-"+key)
            let crop,mode,preview = control "crop",control "layout",control "preview"
            let fit,cancel,accept = control "fit",control "cancel",control "ok"
            check (crop.Visible && crop.Top>(control "load").Bottom && crop.Height>Dpi.scale 80 &&
                   crop.Bottom<mode.Top && mode.Bottom<preview.Top && mode.Right=preview.Right &&
                   preview.Bottom<fit.Top && fit.Right<cancel.Left && cancel.Right<accept.Left &&
                   accept.Right=preview.Right && accept.Bottom<=picker.ClientSize.Height)
                  (sprintf "Theme image controls overlapped at %d DPI. Crop %A, preview %A, fit %A, cancel %A"
                           (Dpi.value()) crop.Bounds preview.Bounds fit.Bounds cancel.Bounds))
        // A settings page first created after the window moved to a monitor with another scale
        // takes fonts for that scale, like the pages WinForms rescaled.
        Dpi.set start
        Services.register<IFilterService>({
            new IFilterService with
                member _.isAppWindow _ = false
                member _.isAppWindowStyle _ = false
                member _.isTabbableWindow _ = false
                member _.isTabbingEnabledForAllProcessesByDefault with get()=true and set _=()
                member _.setIsTabbingEnabledForProcess _ _ = ()
                member _.setIsTabbingEnabledForProcesses _ _ = ()
                member _.getIsTabbingEnabledForProcess _ = false })
        let frame = DesktopManagerForm(viewFactories=[
            GeneralSettings,"General",(fun () -> GeneralView() :> ISettingsView)
            AppearanceSettings,"Appearance",(fun () -> AppearanceView() :> ISettingsView)])
        use settingsForm = frame.window
        settingsForm.ShowInTaskbar <- false
        settingsForm.StartPosition <- FormStartPosition.Manual
        settingsForm.Location <- Point(-20000,-20000)
        settingsForm.Show()
        let rec labels (control:Control) = seq { if control :? Label then yield control
                                                 for child in control.Controls do yield! labels child }
        Application.DoEvents()
        let checkVersionFooter (window:Form) =
            let version = window.Controls.Find("version-link",true).[0] :?> Button
            let language = window.Controls.Find("language",true).[0]
            check (version.Cursor=language.Cursor && version.AccessibleRole=AccessibleRole.PushButton)
                  "Version button does not share the language picker's cursor or button semantics"
            let brand = language.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c.Text="WindowTabs")
            check (brand.Top=language.Top && brand.Height=language.Height && brand.Right<=language.Left)
                  "The brand and language picker do not share a centered row"
            let brandSize = brand.GetPreferredSize(Size(0,0))
            check (brandSize.Width<=brand.Width && brandSize.Height<=brand.Height)
                  (sprintf "The brand cannot fit on one line: %A in %A" brandSize brand.Size)
            let previousText = version.Text
            try
                version.Text <- "v2026.10.10-beta.1"
                window.PerformLayout()
                let measured = TextRenderer.MeasureText(version.Text,version.Font)
                check (measured.Width<=version.ClientSize.Width && measured.Height<=version.ClientSize.Height)
                      (sprintf "Preview version clipped: text %A, available %A" measured version.ClientSize)
                check (not (version.RectangleToScreen(version.ClientRectangle).IntersectsWith(language.RectangleToScreen(language.ClientRectangle))))
                      "Language picker overlaps the version link"
            finally version.Text <- previousText
        checkVersionFooter settingsForm
        // Exercise the themed scrollbar with an isolated cached release, without a network request.
        let releaseBody = "**Full Changelog**: [v1](https://example.com/v1)\\n" + String.replicate 32 "Intro\\n" +
                          "<details open><summary>Changes</summary>Folded note\\n" + String.replicate 60 "**Change** [PR](https://example.com/pr)\\n" +
                          "</details>\\n" + String.replicate 60 "A release note.\\n"
        let cacheRelease tag =
            File.WriteAllText(Services.settings.path+".release-cache",
                sprintf """{"tag_name":"%s","draft":false,"prerelease":false,"body":"%s"}""" tag releaseBody)
        cacheRelease "v65535.1.1"
        use updateChecks = UpdateDialog.start ignore
        let mutable switchWorked = false
        let mutable barWorked = false
        let mutable styledNotes = false
        settingsForm.BeginInvoke(Action(fun () ->
            let dialog = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Text=tr Strings.Updates.title)
            try
                let toggle = dialog.Controls.Find("automatic-updates",true).[0] :?> SettingsToggle
                let preview = dialog.Controls.Find("prerelease-updates",true).[0] :?> SettingsToggle
                check (preview.Visible && not preview.Checked) "Prereleases were hidden or enabled by default"
                let previewLabel = preview.Parent.Controls.[0]
                let switchPixels() =
                    use bitmap = new Bitmap(preview.Width,preview.Height)
                    preview.DrawToBitmap(bitmap,preview.ClientRectangle)
                    [for y in 0..bitmap.Height-1 do
                        for x in 0..bitmap.Width-1 -> bitmap.GetPixel(x,y)]
                let beforeCheck = switchPixels()
                preview.Enabled <- false
                check (switchPixels() = beforeCheck) "Checking for updates changed the pre-release switch colours"
                check (previewLabel.Enabled && previewLabel.ForeColor=(SettingsColors.current()).text)
                      "Checking for updates lost the themed pre-release label"
                typeof<Control>.GetMethod("OnClick",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                    .Invoke(previewLabel,[|box EventArgs.Empty|]) |> ignore
                preview.Enabled <- true
                check (not preview.Checked && previewLabel.ForeColor=(SettingsColors.current()).text)
                      "Disabled label changed channels or failed to restore its colour"
                let enter (control:Control) =
                    typeof<Control>.GetMethod("OnMouseEnter",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                        .Invoke(control,[|box EventArgs.Empty|]) |> ignore
                let helpVisible() =
                    Application.OpenForms |> Seq.cast<Form> |> Seq.exists(fun f -> f.Visible && f.GetType().Name="SettingsHelpPopup")
                for switch in [toggle;preview] do
                    enter switch.Parent.Controls.[0]
                    check (helpVisible()) "Update setting label lost its hover help"
                    enter switch
                    check (not (helpVisible())) "Update switch displayed hover help"
                File.WriteAllText(Services.settings.path+".prerelease-cache",
                    """[{"tag_name":"v65535.1.2-beta.1","draft":false,"prerelease":true,"body":"Beta notes"}]""")
                preview.Checked <- true
                check (unbox<bool>(Services.settings.getValue("prereleaseUpdates")) &&
                       dialog.Controls.Find("release-version-link",true).[0].AccessibleName="v65535.1.2-beta.1")
                      "Enabling prereleases did not switch to the preview cache"
                Services.settings.setValue("prereleaseUpdates",box false)
                check (not preview.Checked && UpdateDialog.available()) "Disabling prereleases did not restore stable updates"
                let tools = toggle.Parent
                let header = tools.Parent :?> TableLayoutPanel
                let heading = header.GetControlFromPosition(0,0)
                let releasesLink = dialog.Controls.Find("all-releases-link",true).[0]
                let manual = tools.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c.Text=Strings.Updates.check.en)
                let checkTools() =
                    check (heading.Text=Strings.Updates.available.en && header.GetRow(tools)=0 &&
                           tools.Left>=heading.Right && tools.Right=header.ClientSize.Width &&
                           manual.Right<=tools.ClientSize.Width && toggle.Visible && manual.Visible)
                          "English update controls did not fit beside the heading at the top right"
                    check (header.GetRow(releasesLink)=1 && releasesLink.Top>=tools.Bottom && releasesLink.Right=tools.Right)
                          "Release link did not align beneath Check now"
                let checkFooter() =
                    let footer = preview.Parent.Parent :?> TableLayoutPanel
                    let caption = preview.Parent.Controls.[0]
                    check (caption.Right<=preview.Left && caption.Top<preview.Bottom && preview.Top<caption.Bottom &&
                           preview.Right<=preview.Parent.ClientSize.Width)
                          "Pre-release switch wrapped below its caption or was clipped"
                    check (preview.Visible && preview.Parent.Left=0 && footer.Bottom=footer.Parent.ClientSize.Height-footer.Parent.Padding.Bottom &&
                           preview.Parent.Right<=footer.GetControlFromPosition(3,0).Left)
                          "Pre-release switch did not fit at the bottom left beside the download button"
                checkFooter()
                let originalSize = dialog.ClientSize
                if originalSize.Width>=Dpi.scale 744 then
                    checkTools()
                    dialog.ClientSize <- Size(Dpi.scale 420,originalSize.Height)
                    check (header.GetRow(tools)=2 && not (tools.Bounds.IntersectsWith(releasesLink.Bounds)))
                          "Narrow update dialog overlapped the release link and update controls"
                    checkFooter()
                    dialog.ClientSize <- originalSize
                    checkTools()
                let initiallyOn = toggle.Checked && toggle.Visible
                toggle.Checked <- false
                switchWorked <- initiallyOn && not (unbox<bool>(Services.settings.getValue("automaticUpdates")))
                let rec descendants (c:Control) = seq {
                    yield c
                    for child in c.Controls do yield! descendants child }
                let controls = descendants dialog
                let notes = controls |> Seq.pick(function :? RichTextBox as box -> Some box | _ -> None)
                check (notes.Focus()) "Release notes lost keyboard focus"
                check (notes.Cursor=Cursors.Arrow) "Release notes started with an editing pointer"
                let mutable gui = GUITHREADINFO(cbSize=Marshal.SizeOf<GUITHREADINFO>())
                check (Native.GetGUIThreadInfo(Native.GetCurrentThreadId(),&gui) && gui.hwndFocus=notes.Handle && gui.flags &&& 1=0)
                      "Read-only release notes displayed an editing caret"
                let bar = controls |> Seq.pick(function :? SettingsScrollBar as bar -> Some bar | _ -> None)
                let overflow = bar.Visible && notes.ClientSize.Width=notes.Parent.ClientSize.Width
                notes.Select(0,4)
                let bold = notes.SelectionFont.Bold
                notes.Select(notes.Text.IndexOf("v1"),2)
                let plainLink = not notes.SelectionFont.Underline && notes.SelectionColor.ToArgb()=(SettingsColors.current()).accentText.ToArgb()
                let point = notes.GetPositionFromCharIndex(notes.SelectionStart)
                let address = dialog.Controls.Find("link-destination",true).[0]
                let mouseAt (x:int) (y:int) = typeof<Control>.GetMethod("OnMouseMove",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance).Invoke(notes,[|box (MouseEventArgs(MouseButtons.None,0,x,y,0))|]) |> ignore
                mouseAt (point.X+1) (point.Y+1)
                check (notes.Cursor=Cursors.Hand) "Release link lost its hand pointer"
                let waitForPreview() =
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while not address.Visible && clock.ElapsedMilliseconds<1500L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(10)
                check (not address.Visible) "Passing over a link immediately showed its URL"
                waitForPreview()
                let previewed = address.Visible && address.Text="https://example.com/v1"
                mouseAt 1 1
                check (notes.Cursor=Cursors.Arrow) "Leaving a link showed an editing pointer"
                let bodyPoint = IntPtr((3 <<< 16) ||| 3)
                Native.SendMessage(notes.Handle,0x0201,IntPtr(1),bodyPoint) |> ignore
                Native.SendMessage(notes.Handle,0x0202,IntPtr.Zero,bodyPoint) |> ignore
                check (Native.GetGUIThreadInfo(Native.GetCurrentThreadId(),&gui) && gui.flags &&& 1=0)
                      "Clicking release notes restored the editing caret"
                styledNotes <- bold && plainLink && previewed && not address.Visible && not notes.SelectionFont.Underline
                let versionLink = dialog.Controls.Find("release-version-link",true).[0] :?> SettingsLink
                check (versionLink.Visible && versionLink.TabStop && versionLink.Kind=WebLink && versionLink.AccessibleName="v65535.1.1")
                      "The offered release version must be a visible keyboard-accessible web link"
                let raiseHover name = typeof<Control>.GetMethod(name,Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance).Invoke(versionLink,[|box EventArgs.Empty|]) |> ignore
                raiseHover "OnMouseEnter"
                waitForPreview()
                check (address.Visible && address.Text.EndsWith("/releases/tag/v65535.1.1")) "Hovering the release version lost its destination"
                raiseHover "OnMouseLeave"
                check (not address.Visible) "Leaving the version link left its URL visible"
                let linkPosition = releasesLink.PointToScreen(Point.Empty)
                let versionControls = versionLink.Parent.Controls |> Seq.cast<Control> |> Seq.toArray
                for control in versionControls do control.Visible <- false
                check (releasesLink.PointToScreen(Point.Empty)=linkPosition) "Hiding version text moved the releases link"
                for control in versionControls do control.Visible <- true
                let summary = notes.Text.IndexOf("▼ Changes")
                check (summary>=0 && notes.Text.Contains("Folded note")) "Release details were not initially expanded"
                notes.Select(summary,0)
                notes.ScrollToCaret()
                let at = notes.GetPositionFromCharIndex(summary)
                let mutable trackChanges = 0
                use track = bar.VisibleChanged.Subscribe(fun _ -> trackChanges <- trackChanges+1)
                let xy = IntPtr(((at.Y+3) <<< 16) ||| (at.X+3))
                Native.SendMessage(notes.Handle,0x0201,IntPtr(1),xy) |> ignore
                Native.SendMessage(notes.Handle,0x0202,IntPtr.Zero,xy) |> ignore
                check (notes.Text.Contains("▶ Changes") && not(notes.Text.Contains("Folded note"))) "Clicking the disclosure did not collapse it"
                Native.SendMessage(notes.Handle,0x0100,IntPtr(int Keys.Enter),IntPtr.Zero) |> ignore
                check (notes.Text.Contains("▼ Changes") && notes.Text.Contains("Folded note")) "Enter did not expand the section again"
                check (notes.GetPositionFromCharIndex(summary).Y=at.Y && trackChanges=0)
                      "Expanding release notes moved the heading or flashed the scroll track"
                notes.Text <- "Fits"
                barWorked <- overflow && not bar.Visible
                let reminders = dialog.Controls.Find("version-reminders",true).[0] :?> SettingsIconButton
                check (reminders.Visible && reminders.Checked && reminders.Parent=versionLink.Parent &&
                       reminders.Left>=versionLink.Right && reminders.Right<=reminders.Parent.ClientSize.Width)
                      "Reminder bell was not beside the offered version"
                reminders.PerformClick()
                check (not reminders.Checked && not (UpdateDialog.available())) "Muting the bell left the release notice visible"
                reminders.PerformClick()
                check (reminders.Checked && UpdateDialog.available()) "Re-enabling reminders did not restore the release notice"
                reminders.PerformClick()
            finally dialog.Close())) |> ignore
        Localization.setPreference "en"
        try (settingsForm.Controls.Find("version-link",true).[0] :?> Button).PerformClick()
        finally Localization.setPreference (Services.settings.getValue("language") :?> string)
        check switchWorked "The version footer did not open the enabled update switch or save its new value"
        check barWorked "The release notes did not replace the native track or hide the thumb for short text"
        check styledNotes "Release notes lost their bold label or themed link styling in the dialog"
        check (not (UpdateDialog.available())) "Skipping the release left its notification visible"
        updateChecks.Dispose()
        settings.clearCaches()
        let notifiedAfterStartup() =
            use timer = UpdateDialog.start ignore
            UpdateDialog.available()
        check (not (notifiedAfterStartup())) "Reloading settings and the release cache brought back a skipped release"
        cacheRelease "v65535.1.2"
        check (notifiedAfterStartup()) "Ignoring one release suppressed a later version"
        let dummyHash = String.replicate 64 "a"
        File.WriteAllText(Services.settings.path+".release-cache",
            sprintf """{"tag_name":"v65535.1.3","draft":false,"prerelease":false,"body":"Update notes","assets":[{"name":"WindowTabs.exe","digest":"sha256:%s"}]}""" dummyHash)
        use cancelChecks = UpdateDialog.start ignore
        let mutable started = 0
        let mutable cancelled = 0
        let mutable cancelUiWorked = false
        let slowDownload (_:UpdateDialog.Release) (_:string) (cancel:Threading.CancellationToken) (report:int64 -> int64 -> unit) = async {
            let tcs = System.Threading.Tasks.TaskCompletionSource<unit>()
            use _reg = cancel.Register(fun () ->
                Threading.Interlocked.Increment(&cancelled) |> ignore
                tcs.TrySetCanceled(cancel) |> ignore)
            Threading.Interlocked.Increment(&started) |> ignore
            report 500000L 10000000L
            do! tcs.Task |> Async.AwaitTask
            return [||]
        }
        settingsForm.BeginInvoke(Action(fun () ->
            let dialog = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Text=tr Strings.Updates.title)
            try
                let pumpUntil predicate =
                    let clock = Diagnostics.Stopwatch.StartNew()
                    while not (predicate()) && clock.ElapsedMilliseconds < 3000L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(10)
                    predicate()
                let rec descendants (c:Control) = seq {
                    yield c
                    for child in c.Controls do yield! descendants child }
                let all = descendants dialog |> Seq.toArray
                let installBtn = all |> Array.find(fun c -> c.Text = tr Strings.Updates.install) :?> Button
                let saveOnlyBtn = all |> Array.find(fun c -> c.Text = tr Strings.Updates.saveOnly)
                let manualBtn = all |> Array.find(fun c -> c.Text = tr Strings.Updates.check)
                let cancelBtn = dialog.Controls.Find("cancel-download",true).[0] :?> Button
                let progress = dialog.Controls.Find("download-progress",true).[0]
                let preview = dialog.Controls.Find("prerelease-updates",true).[0]
                let transfer = cancelBtn.Parent.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? Label)
                let footer = cancelBtn.Parent.Parent
                let screenRect (c:Control) = c.RectangleToScreen(c.ClientRectangle)
                let hasAlert() = Application.OpenForms |> Seq.cast<Form> |> Seq.exists(fun f -> f :? SettingsAlertDialog)
                let checkDownloadingLayout label =
                    let progressRect = screenRect progress
                    let transferRect = screenRect transfer
                    let cancelRect = screenRect cancelBtn
                    let footerRect = screenRect footer
                    check (progress.Width > 0 && cancelBtn.Visible && cancelBtn.Enabled && transfer.Visible)
                          (label + ": downloading controls were hidden or collapsed")
                    check (not installBtn.Visible && not saveOnlyBtn.Visible && not preview.Parent.Visible && not manualBtn.Enabled)
                          (label + ": incompatible controls remained active during download")
                    check (progressRect.Right <= transferRect.Left && transferRect.Right <= cancelRect.Left && cancelRect.Right <= footerRect.Right)
                          (label + sprintf ": footer controls overlapped or clipped (progress=%A transfer=%A cancel=%A footer=%A)" progressRect transferRect cancelRect footerRect)
                let checkIdleControls label =
                    check (not cancelBtn.Visible && not progress.Visible && not transfer.Visible &&
                           installBtn.Visible && saveOnlyBtn.Visible && manualBtn.Enabled && preview.Parent.Visible)
                          (label + ": idle controls were not restored after cancel")
                    check (not (hasAlert())) (label + ": cancelling download opened an error alert")
                check (installBtn.Visible && saveOnlyBtn.Visible && not cancelBtn.Visible) "Cancel button should be hidden before downloading"
                installBtn.PerformClick()
                check (pumpUntil (fun () -> Threading.Volatile.Read(&started) = 1 && cancelBtn.Visible && progress.Visible && transfer.Text.Contains("5%")))
                      "Slow download did not enter downloading state"
                checkDownloadingLayout "Default width"
                let originalSize = dialog.ClientSize
                dialog.ClientSize <- Size(Dpi.scale 420, originalSize.Height)
                dialog.PerformLayout()
                Application.DoEvents()
                checkDownloadingLayout "Minimum width"
                dialog.ClientSize <- originalSize
                Application.DoEvents()
                cancelBtn.PerformClick()
                check (pumpUntil (fun () -> Threading.Volatile.Read(&cancelled) = 1 && not cancelBtn.Visible))
                      "Clicking Cancel did not abort the download"
                checkIdleControls "Cancel button"
                installBtn.PerformClick()
                check (pumpUntil (fun () -> Threading.Volatile.Read(&started) = 2 && cancelBtn.Visible && transfer.Visible))
                      "Second download did not start after cancellation"
                typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                    .Invoke(dialog,[|box (KeyEventArgs(Keys.Escape))|]) |> ignore
                check (pumpUntil (fun () -> Threading.Volatile.Read(&cancelled) = 2 && not cancelBtn.Visible))
                      (sprintf "Pressing Escape did not cancel the download (started=%d cancelled=%d cancelVisible=%b installVisible=%b disposed=%b visible=%b)"
                               (Threading.Volatile.Read(&started)) (Threading.Volatile.Read(&cancelled))
                               cancelBtn.Visible installBtn.Visible dialog.IsDisposed dialog.Visible)
                check (not dialog.IsDisposed && dialog.Visible) "Pressing Escape during download closed the update dialog"
                checkIdleControls "Escape key"
                installBtn.PerformClick()
                check (pumpUntil (fun () -> Threading.Volatile.Read(&started) = 3 && cancelBtn.Visible && transfer.Visible))
                      "Third download did not start after Escape cancel"
                dialog.Close()
                check (Threading.Volatile.Read(&cancelled) = 3 && not (hasAlert()))
                      "Closing the dialog did not cancel the active download cleanly"
                cancelUiWorked <- true
            finally
                if not dialog.IsDisposed then dialog.Close())) |> ignore
        Localization.setPreference "en"
        try UpdateDialog.showWith settingsForm slowDownload
        finally Localization.setPreference (Services.settings.getValue("language") :?> string)
        check (cancelUiWorked && started = 3 && cancelled = 3) "Update download cancellation UI flow failed"
        cancelChecks.Dispose()
        let target = start*2
        let bounds = settingsForm.Bounds
        let memory = Marshal.AllocHGlobal(16)
        try
            [bounds.Left;bounds.Top;bounds.Right;bounds.Bottom] |> List.iteri(fun i value -> Marshal.WriteInt32(memory,i*4,value))
            Native.SendMessage(settingsForm.Handle,0x02E0,IntPtr(target ||| (target <<< 16)),memory) |> ignore
        finally Marshal.FreeHGlobal(memory)
        Application.DoEvents()
        check (Dpi.value()=target) "Settings window did not process the DPI change"
        checkVersionFooter settingsForm
        frame.showView(AppearanceSettings)
        Application.DoEvents()
        let expected = 10.5f*float32 target/float32(Dpi.system())
        let shown = Seq.append (labels settingsForm) (settingsForm.Controls.Find("tabStyle",true) |> Seq.cast<Control>)
                    |> Seq.filter(fun c -> c.Visible && (c.Font.Style=FontStyle.Regular || c.Font.Bold)) |> List.ofSeq
        // Heading weight survives script fallback, while point sizes follow the monitor DPI.
        let isHeading (c:Control) = c.Font.Bold
        // Descriptions a step smaller than the body, as WinUI's captions.
        let described = 9.0f*float32 target/float32(Dpi.system())
        let sizes = shown |> List.filter(isHeading >> not) |> List.map(fun c -> c.Font.Size) |> List.distinct
        check (not sizes.IsEmpty && sizes |> List.exists(fun size -> abs(size-expected)<0.05f)
               && sizes |> List.forall(fun size -> abs(size-expected)<0.05f || abs(size-described)<0.05f))
              (sprintf "Page created after the DPI change has fonts %A, expected %.2f and %.2f" sizes expected described)
        let heading = 11.0f*float32 target/float32(Dpi.system())
        let headings = shown |> List.filter isHeading |> List.map(fun c -> c.Text,c.Font.Size)
        check (not headings.IsEmpty && headings |> List.forall(fun (_,size) -> abs(size-heading)<0.05f || abs(size-expected)<0.05f))
              (sprintf "Headings after the DPI change are %A, expected %.2f or %.2f" headings heading expected)
        settingsForm.Close()
        // A settings page lays each panel out a few times when first shown, instead of again for
        // every row added; not at all when shown again; and not while hidden as the window moves
        // to a monitor with another scale. Counted rather than timed, so it holds on any machine.
        Dpi.set start
        let general = GeneralView() :> ISettingsView
        let appearance = AppearanceView() :> ISettingsView
        let rec panels (control:Control) = seq {
            if control :? ScrollableControl && not (control :? ContainerControl) then yield control
            for child in control.Controls do yield! panels child }
        let layouts = Collections.Generic.Dictionary<Control,int>(HashIdentity.Reference)
        for page in [general;appearance] do
            for panel in panels page.control do
                layouts.[panel] <- 0
                panel.Layout.Add(fun _ -> layouts.[panel] <- layouts.[panel]+1)
        let reset() = for panel in List.ofSeq layouts.Keys do layouts.[panel] <- 0
        let expectLayouts name (page:ISettingsView) most =
            let counts = panels page.control |> Seq.map(fun panel -> layouts.[panel]) |> List.ofSeq
            check (List.max counts<=most && (most=0 || List.sum counts>0))
                  (sprintf "%s: (layouts, panels) %A; expected at most %d layouts per panel" name (counts |> List.countBy id |> List.sort) most)
        let pagesFrame = DesktopManagerForm(views=[general;appearance])
        use pagesForm = pagesFrame.window
        pagesForm.ShowInTaskbar <- false
        pagesForm.StartPosition <- FormStartPosition.Manual
        pagesForm.Location <- Point(-20000,-20000)
        pagesForm.Show()
        Application.DoEvents()
        let rec all (control:Control) = seq { yield control; for child in control.Controls do yield! all child }
        let show caption =
            let button = all pagesForm |> Seq.pick(function :? SettingsNavigationButton as b when b.Text=caption -> Some b | _ -> None)
            button.PerformClick()
            Application.DoEvents()
        let rescale (dpi:int) =
            let bounds = pagesForm.Bounds
            let memory = Marshal.AllocHGlobal(16)
            try
                [bounds.Left;bounds.Top;bounds.Right;bounds.Bottom] |> List.iteri(fun i value -> Marshal.WriteInt32(memory,i*4,value))
                Native.SendMessage(pagesForm.Handle,0x02E0,IntPtr(dpi ||| (dpi <<< 16)),memory) |> ignore
            finally Marshal.FreeHGlobal(memory)
            Application.DoEvents()
        expectLayouts "General as the window opens" general 6
        reset()
        show (tr Strings.Pages.appearance)
        expectLayouts "Appearance opened from the sidebar" appearance 6
        reset()
        show (tr Strings.Pages.general)
        expectLayouts "General shown again" general 0
        expectLayouts "Appearance hidden" appearance 0
        let beginMove() =
            Native.SendMessage(pagesForm.Handle,WindowMessages.WM_ENTERSIZEMOVE,IntPtr.Zero,IntPtr.Zero) |> ignore
            let mutable bounds = RECT.FromRectangle(pagesForm.Bounds)
            WinUserApi.SendMessage(pagesForm.Handle,WindowMessages.WM_MOVING,0,&bounds) |> ignore
        let endMove() =
            Native.SendMessage(pagesForm.Handle,WindowMessages.WM_EXITSIZEMOVE,IntPtr.Zero,IntPtr.Zero) |> ignore
        beginMove()
        endMove()
        expectLayouts "Moving on one monitor" general 0
        expectLayouts "Moving on one monitor with a hidden page" appearance 0
        let table = (general.control :?> SettingsPage).contentTable
        table.PerformLayout()
        check (layouts.[table]>0) "A move without a DPI change left layout suspended"
        // A snap can change the client size before Windows leaves the move loop.
        let normalWidth,contentWidth = pagesForm.Width,table.Width
        beginMove()
        pagesForm.Width <- normalWidth-Dpi.scale 80
        check (table.Width<contentWidth) "Snapping during a move left the page at its previous width"
        endMove()
        pagesForm.Width <- normalWidth
        check (table.Width=contentWidth) "Restoring after a snap left the settings page clipped"
        let tiles = appearance.control.Controls.Find("theme",true).[0] :?> TableLayoutPanel
        let initialRow = tiles.RowStyles.[0].Height
        let mutable changes = 0
        pagesForm.DpiChanged.Add(fun _ -> changes <- changes+1)
        let roots = [ for child in pagesForm.Controls do if child.IsHandleCreated then yield child ]
        let minimum = pagesForm.MinimumSize
        let attached() =
            roots |> List.forall(fun child ->
                child.IsHandleCreated && WinUserApi.GetParent(child.Handle)=pagesForm.Handle)
        let cross (target:int) =
            let mutable size = RECT(Left=pagesForm.Width,Top=pagesForm.Height)
            WinUserApi.SendMessage(pagesForm.Handle,0x02e4,target,&size) |> ignore
            check (roots |> List.forall(fun child ->
                       child.Parent=pagesForm && WinUserApi.GetParent(child.Handle)<>pagesForm.Handle))
                  "The native child windows still cross monitors with the settings preview"
            rescale target
        reset()
        beginMove()
        cross (start*3/2)
        cross start
        endMove()
        check (changes=0 && attached()) "Dragging back did not restore settings at their original DPI"
        check (pagesForm.MinimumSize=minimum) "Dragging back lost the settings minimum size"
        expectLayouts "Drag across and back without releasing" general 0
        expectLayouts "Hidden page during a round trip" appearance 0
        beginMove()
        cross (start*3/2)
        cross start
        pagesForm.Width <- normalWidth-Dpi.scale 80
        endMove()
        check (table.Width<contentWidth && attached()) "Dropping the preview ignored the snapped bounds"
        pagesForm.Width <- normalWidth
        reset()
        beginMove()
        cross (start*3/2)
        check (changes=0 && Dpi.value()=start) "Settings rescaled before the drag ended"
        let drop = Point(pagesForm.Left+87,pagesForm.Top+31)
        pagesForm.Location <- drop
        endMove()
        check (changes=1 && Dpi.value()=start*3/2 && attached()) "Settings did not apply the destination DPI once"
        // WinForms caps MinimumSize to the work area on smaller displays.
        let expectedMinimum =
            use reference = new Form(Location=drop,MinimumSize=Size(Dpi.scale 840,Dpi.scale 580))
            reference.MinimumSize
        check (pagesForm.MinimumSize=expectedMinimum)
              (sprintf "Settings minimum size on drop was %A, expected %A at %d DPI" pagesForm.MinimumSize expectedMinimum (Dpi.value()))
        check (pagesForm.Location=drop) "Settings jumped back to the monitor boundary on drop"
        let host = general.control.Parent.Handle
        let waiting = WinUserApi.GetParent(appearance.control.Handle)
        check (WinUserApi.GetParent(general.control.Handle)=host && waiting<>host && WinUserApi.IsWindow(waiting))
              "Dropping should only bring the active page to the new DPI"
        expectLayouts "General moved to another scale" general 6
        expectLayouts "Appearance moved to another scale while hidden" appearance 0
        check (tiles.RowStyles.[0].Height=initialRow) "WinForms rescaled the hidden theme tiles during the move"
        reset()
        show (tr Strings.Pages.appearance)
        check (WinUserApi.GetParent(appearance.control.Handle)=host && not (WinUserApi.IsWindow(waiting)))
              "Restoring the last hidden page did not release its temporary parent"
        expectLayouts "Appearance shown after moving to another scale" appearance 6
        check (abs(tiles.RowStyles.[0].Height-float32(Dpi.scale 92))<=1.0f && abs(tiles.Height-Dpi.scale 92)<=1)
              "The hidden theme tiles did not take the new scale when shown"
        rescale start
        // Moving back and forth while a page is hidden must not let its fixed sizes drift.
        show (tr Strings.Pages.general)
        reset()
        for _ in 1..3 do
            rescale (start*3/2)
            rescale start
        expectLayouts "Appearance hidden across repeated DPI changes" appearance 0
        show (tr Strings.Pages.appearance)
        check (abs(tiles.RowStyles.[0].Height-float32(Dpi.scaleAt start 92))<=1.0f && abs(tiles.Height-Dpi.scaleAt start 92)<=1)
              (sprintf "Theme tiles drifted to %.0f (row) and %d px after moves while hidden, expected %d" tiles.RowStyles.[0].Height tiles.Height (Dpi.scaleAt start 92))
        // Close while one page is waiting for its scale and another move is in progress.
        beginMove()
        cross (start*3/2)
        endMove()
        let waitingAtClose = WinUserApi.GetParent(general.control.Handle)
        beginMove()
        cross start
        let parked = WinUserApi.GetParent(roots.Head.Handle)
        pagesForm.Close()
        check (not (WinUserApi.IsWindow(parked)) && not (WinUserApi.IsWindow(waitingAtClose)) &&
               (roots |> List.forall(fun child -> child.IsDisposed)))
              "Closing during a drag left the temporary settings window or its children alive"
    finally
        Dpi.set originalDpi
        Native.SetThreadDpiAwarenessContext(previous) |> ignore
        Environment.CurrentDirectory <- originalDirectory
    printfn "PASS: repeated native WM_DPICHANGED transitions, sidebar sizing, editor layout, settings pages created at a new scale and settings page layout passes."
TestInit.run main
