namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms
open Bemo.Win32
open Bemo.Json

type FocusChip = {
    target:FocusTarget
    label:string
    color:Color option
    window:IntPtr }

type FocusControlAction =
    | AddToFocus
    | RemoveFromFocus of FocusTarget
    | ShowFocused of FocusTarget
    | ManageFocus
    | LeaveFocus

/// Fractions of the available travel keep both sizes of the bar aligned to the
/// same corner across monitor, DPI and selection changes.
type FocusPlacement = { displayName:string; across:int; down:int }

module FocusPlacement =
    let private units = 10000
    let bottomRight = {displayName="";across=units;down=units}
    let read (root:JObject) =
        try
            match root.getObject "focusBarPosition" with
            | Some value ->
                match value.getString "monitor",value.getInt32 "x",value.getInt32 "y" with
                | Some name,Some x,Some y when x>=0 && x<=units && y>=0 && y<=units ->
                    {displayName=name;across=x;down=y}
                | _ -> bottomRight
            | None -> bottomRight
        with _ -> bottomRight
    let write (root:JObject) position =
        let value = JObject()
        value.setString("monitor",position.displayName)
        value.setInt32("x",position.across)
        value.setInt32("y",position.down)
        root.setObject("focusBarPosition",value)

    let private fraction length offset =
        if length<=0 then 0 else
        int (Math.Round(float (max 0 (min length offset))*float units/float length))
    let private offset length ratio = int (Math.Round(float (max 0 length)*float ratio/float units))
    let private travel (area:Rectangle) scale width = max 0 (area.Width-width-2*scale 12)

    let handleHeight scale = scale 10
    let handleSize scale = Size(scale 76,handleHeight scale)
    let progressWidth scale = (handleSize scale).Width - 2*scale 10

    /// The bar grows from the handle's edge. A handle near the top opens downwards.
    let locations (area:Rectangle) scale (bar:Size) (handle:Size) position =
        let x width = area.Left+scale 12+offset (travel area scale width) position.across
        let h = handleHeight scale
        let y = area.Top+offset (area.Height-h) position.down
        let above = y+h-bar.Height
        Point(x bar.Width,if above>=area.Top then above else y),Point(x handle.Width,y)

    /// Keep the same point of the handle under the pointer when the destination DPI changes.
    let drop displayName (area:Rectangle) scale (source:Size) (grab:Point) (pointer:Point) =
        let size = handleSize scale
        let adjust before after value = int(Math.Round(float value*float after/float before))
        let x = pointer.X-adjust source.Width size.Width grab.X
        let y = pointer.Y-adjust source.Height size.Height grab.Y
        { displayName=displayName
          across=fraction (travel area scale size.Width) (x-area.Left-scale 12)
          down=fraction (area.Height-size.Height) (y-area.Top) }

    /// Clip live controls in place so the bar can never slide over the taskbar.
    let reveal (full:Rectangle) (handle:Rectangle) amount =
        let between a b = a+int(Math.Round(float(b-a)*amount))
        Rectangle.FromLTRB(between handle.Left full.Left,between handle.Top full.Top,
                           between handle.Right full.Right,between handle.Bottom full.Bottom)

    /// Extend the rounding beyond a docked edge, leaving a straight join there.
    let outline (rect:RectangleF) radius docked =
        let bounds = if docked then RectangleF(rect.X,rect.Y,rect.Width,rect.Height+radius) else rect
        DrawingPaths.rounded bounds radius

    let menu (area:Rectangle) (bar:Rectangle) (button:Rectangle) (size:Size) gap =
        let x = button.Left+(button.Width-size.Width)/2
        let above = bar.Top-size.Height-gap
        let y = if above>=area.Top then above else bar.Bottom+gap
        Point(max area.Left (min (area.Right-size.Width) x),max area.Top (min (area.Bottom-size.Height) y))

    /// Stay clear of a second click at the same point, even at a monitor edge.
    let beside (area:Rectangle) (point:Point) (size:Size) gap =
        let fit low high at length =
            let after = at+gap
            if after+length<=high then after else max low (at-gap-length)
        Point(fit area.Left area.Right point.X size.Width,fit area.Top area.Bottom point.Y size.Height)

/// These tools are never application windows and must not steal the editor's keyboard focus.
type private FocusTool() =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                 AutoScaleMode=AutoScaleMode.None)
    override _.ShowWithoutActivation = true
    override this.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW
        cp
    override this.WndProc(msg:byref<Message>) =
        if msg.Msg=WindowMessages.WM_MOUSEACTIVATE then msg.Result <- IntPtr(MouseActivateReturnCodes.MA_NOACTIVATE)
        else base.WndProc(&msg)

/// Consume both halves of the click before opening a menu over the mask.
type private FocusShade(showExit:IntPtr -> Point -> unit) =
    inherit FocusTool()
    let mutable pressed = false
    let mutable transparent = false
    // WinForms reads CreateParams in the base constructor, before a recursive
    // F# self reference would be usable. Set the form properties at the call site.
    override this.CreateParams =
        let cp = base.CreateParams
        if transparent then cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TRANSPARENT
        cp
    member this.PassThrough(value) =
        if value<>transparent then
            transparent <- value
            pressed <- false
            if value && this.Capture then this.Capture <- false
            this.UpdateStyles()
    override this.OnMouseDown e =
        base.OnMouseDown e
        if not transparent && e.Button=MouseButtons.Left then pressed <- true
    override this.OnMouseUp e =
        let clicked = pressed && e.Button=MouseButtons.Left && this.ClientRectangle.Contains e.Location
        pressed <- false
        base.OnMouseUp e
        if clicked then showExit this.Handle (this.PointToScreen e.Location)
    override this.OnMouseCaptureChanged e =
        if not this.Capture then pressed <- false
        base.OnMouseCaptureChanged e

module private TimerFace =
    let text (time:FocusTime option) =
        match time with
        | Some t -> t.Text
        | None -> tr Strings.FocusTimer.timer
    let private hourSample = "88:88:88"
    let private minuteSample = "88:88"
    let private flags = TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
    let private digits (font:Font) (sample:string) =
        TextRenderer.MeasureText(sample,font,Size.Empty,flags).Width
    let width (scale:int -> int) font =
        // A break cup and a long countdown never occupy the same row.
        let label = max (digits font hourSample) (scale 14+scale 5+digits font minuteSample)
        FocusPlacement.progressWidth scale+scale 5+label+scale 9
    let name (time:FocusTime option) =
        match time with
        | None -> tr Strings.FocusTimer.command.caption
        | Some t -> t.Label+" "+t.Text+(if t.paused then " · "+tr Strings.FocusTimer.resume else "")

    let progress (g:Graphics) (scale:int -> int) (ink:Color) surface (area:Rectangle) (time:FocusTime) =
        let h = max 3 (scale 4)
        let track = RectangleF(float32 area.Left,float32 (area.Top+(area.Height-h)/2),float32 area.Width,float32 h)
        let radius = track.Height/2.f
        use rail = DrawingPaths.rounded track radius
        if SystemInformation.HighContrast then
            use pen = new Pen(ink)
            g.DrawPath(pen,rail)
        else
            use tint = new SolidBrush(Theme.blend 0.24 ink surface)
            g.FillPath(tint,rail)
        let width = max track.Height (float32 (Math.Round(float area.Width * time.Progress)))
        use fill = DrawingPaths.rounded (RectangleF(track.X,track.Y,width,track.Height)) radius
        use brush = new SolidBrush(ink)
        g.FillPath(brush,fill)

    let draw (g:Graphics) (font:Font) (scale:int -> int) (ink:Color) surface (area:Rectangle) time =
        let label = text time
        let size,gap = scale 14,scale 5
        let icon = if time |> Option.exists(fun t -> t.phase<>FocusPhase.Break) then 0 else size+gap
        let width =
            match time with
            | Some value ->
                let sample = if value.duration>=3600 then hourSample else minuteSample
                FocusPlacement.progressWidth scale+gap+digits font sample+scale 1
            | None -> min (area.Width-icon-scale 8) (digits font label+scale 1)
        let left = area.Left+(area.Width-icon-width)/2
        let x,y = left+size/2,area.Top+area.Height/2
        let r = scale 6
        use pen = new Pen(ink,max 1.f (float32 size/10.f),StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
        match time with
        | Some t when t.phase=FocusPhase.Break ->
            let a,b = x-r,x+scale 3
            g.DrawLines(pen,[|Point(a,y-scale 2);Point(b,y-scale 2);Point(b,y+scale 3)
                              Point(b-scale 2,y+scale 5);Point(a+scale 2,y+scale 5);Point(a,y+scale 3);Point(a,y-scale 2)|])
            g.DrawArc(pen,b-scale 3,y-scale 2,scale 6,scale 5,-90,180)
            for dx in [-scale 3;scale 1] do g.DrawLine(pen,x+dx,y-scale 6,x+dx,y-scale 5)
        | None ->
            g.DrawEllipse(pen,x-r,y-r,r*2,r*2)
            g.DrawLines(pen,[|Point(x,y-scale 3);Point(x,y);Point(x+scale 3,y+scale 1)|])
        | _ -> ()
        let content = Rectangle(left+icon,area.Y,width,area.Height)
        let labelFlags = flags ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis
        match time with
        | Some value ->
            let track = Rectangle(content.Left,content.Top,FocusPlacement.progressWidth scale,content.Height)
            progress g scale ink surface track value
            let remaining = Rectangle.FromLTRB(track.Right+gap,content.Top,content.Right,content.Bottom)
            TextRenderer.DrawText(g,label,font,remaining,ink,labelFlags ||| TextFormatFlags.Right)
        | None -> TextRenderer.DrawText(g,label,font,content,ink,labelFlags)

/// The handle remains under the pointer while hovering reveals the controls.
type private FocusHandle(scale:int -> int,p:SettingsPalette) as this =
    inherit FocusTool()
    let mutable time : FocusTime option = None
    let mutable bounds = Rectangle.Empty
    let mutable docked = false
    let mutable attached = false
    let place() =
        // Some systems enlarge very short top-level forms as they are created.
        if this.Visible && this.Bounds<>bounds then
            WinUserApi.SetWindowPos(this.Handle,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,
                SetWindowPosFlags.SWP_NOACTIVATE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOSENDCHANGING) |> ignore
    do
        this.Name <- "FocusHandle"
        this.AccessibleName <- tr Strings.Tags.focus
        this.TopMost <- true
        this.DoubleBuffered <- true
        this.BackColor <- p.surface
    member _.TargetSize = FocusPlacement.handleSize scale
    member this.Place(point:Point,atBottom) =
        let size = this.TargetSize
        if bounds.Size<>size || atBottom<>docked then
            docked <- atBottom
            use outline = FocusPlacement.outline (RectangleF(0.f,0.f,float32 size.Width,float32 size.Height)) (float32 size.Height/2.f) docked
            this.Region <- new Region(outline)
        bounds <- Rectangle(point,size)
        if this.Visible then place() else this.Bounds <- bounds
    member this.SetTime value =
        time <- value
        this.AccessibleName <- if time.IsSome then TimerFace.name time else tr Strings.Tags.focus
        this.Invalidate()
    // Keep the original hit target during a press without drawing a second progress bar.
    member this.Attach() =
        attached <- true
        this.Invalidate()
        WinUserApi.SetWindowPos(this.Handle,WindowHandleTypes.HWND_TOPMOST,0,0,0,0,
            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
    member this.Present() =
        attached <- false
        this.Show()
        place()
        this.Invalidate()
    override this.OnPaint e =
        base.OnPaint e
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        let ink = if SystemInformation.HighContrast then SystemColors.WindowText else p.accentText
        match time with
        | _ when attached -> ()
        | Some value ->
            let left = scale 10
            if value.paused then
                use mark = new Pen(ink,float32 (scale 2))
                for x in [3;6] do e.Graphics.DrawLine(mark,scale x,scale 3,scale x,bounds.Height-scale 3)
            let tint = if value.phase=FocusPhase.Break && not SystemInformation.HighContrast then p.success else ink
            TimerFace.progress e.Graphics scale tint p.surface (Rectangle(left,0,FocusPlacement.progressWidth scale,bounds.Height)) value
        | None ->
            use line = new Pen(ink,float32 (scale 3),StartCap=LineCap.Round,EndCap=LineCap.Round)
            let x,y = bounds.Width/2,bounds.Height/2
            let half = bounds.Width/4
            e.Graphics.DrawLine(line,x-half,y,x+half,y)

type private ButtonFace = Chip of Color option | Remove | Add | Clock | PauseResume | StopClock | More | Exit

/// The chip label and its close target are separate accessible buttons.
type private FocusButton(face:ButtonFace,p:SettingsPalette,scale:int -> int) as this =
    inherit Button()
    let mutable hover = false
    let mutable time : FocusTime option = None
    do
        this.Cursor <- Cursors.Hand
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.TabStop <- false
        this.UseMnemonic <- false
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        this.SetStyle(ControlStyles.Selectable,false)
    member this.SetTime (value:FocusTime option) =
        if face=Clock then
            this.Text <- TimerFace.text value
            this.AccessibleName <- TimerFace.name value
            if value.IsSome<>time.IsSome then
                this.Cursor <- if value.IsSome then Cursors.Default else Cursors.Hand
                this.AccessibleRole <- if value.IsSome then AccessibleRole.StaticText else AccessibleRole.PushButton
        elif face=PauseResume then
            this.AccessibleName <- tr (if value |> Option.exists(fun t -> t.paused) then Strings.FocusTimer.resume else Strings.FocusTimer.pause)
        time <- value
        this.Invalidate()
    override this.OnMouseEnter e =
        hover <- true
        this.Invalidate()
        base.OnMouseEnter e
    override this.OnMouseLeave e =
        hover <- false
        this.Invalidate()
        base.OnMouseLeave e
    override this.OnPaint e =
        let g = e.Graphics
        g.Clear p.surface
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let w,h,r = this.Width,this.Height,scale 7
        let x,extra = match face with Chip _ -> 0,r | Remove -> -r,r | _ -> 0,0
        let bounds = RectangleF(float32 x,0.f,float32(w+extra-1),float32(h-1))
        use shape = DrawingPaths.rounded bounds (float32 r)
        let hover = hover && not (face=Clock && time.IsSome)
        let background,ink =
            if SystemInformation.HighContrast then
                if hover || face=Exit then SystemColors.Highlight,SystemColors.HighlightText
                else SystemColors.Window,SystemColors.WindowText
            elif face=Exit then
                (if hover then Theme.blend 0.12 p.onAccent p.accent else p.accent),p.onAccent
            elif hover && face=StopClock then Theme.blend 0.12 p.error p.surface,p.error
            elif hover then p.selection,p.text
            elif face=PauseResume || face=StopClock then p.surface,p.text
            elif face=Clock && (time |> Option.exists(fun t -> t.phase=FocusPhase.Break)) then p.surface,p.success
            elif face=Add || face=Clock then p.surface,p.accentText
            else Theme.blend 0.065 p.text p.surface,p.text
        use surface = new SolidBrush(background)
        g.FillPath(surface,shape)
        if SystemInformation.HighContrast then
            use pen = new Pen(ink)
            g.DrawPath(pen,shape)
        let text (area:Rectangle) format =
            TextRenderer.DrawText(g,this.Text,this.Font,area,ink,
                format ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding |||
                TextFormatFlags.EndEllipsis ||| TextFormatFlags.SingleLine)
        let stroke = max 1.f (float32(scale 14)/9.f)
        match face with
        | Remove ->
            use pen = new Pen((if hover then ink else p.muted),stroke,StartCap=LineCap.Round,EndCap=LineCap.Round)
            let x,y,d = w/2,h/2,scale 3
            g.DrawLine(pen,x-d,y-d,x+d,y+d)
            g.DrawLine(pen,x-d,y+d,x+d,y-d)
        | Chip color ->
            let mutable left = scale 10
            color |> Option.iter(fun tint ->
                let side = scale 9
                use dot = new SolidBrush(if SystemInformation.HighContrast then ink else tint)
                g.FillEllipse(dot,left,(h-side)/2,side,side)
                left <- left+side+scale 6)
            text (Rectangle(left,0,max 1 (w-left),h)) TextFormatFlags.Left
        | Add ->
            use pen = new Pen(ink,stroke,StartCap=LineCap.Round,EndCap=LineCap.Round)
            let x,y,d = scale 14,h/2,scale 5
            g.DrawLine(pen,x-d,y,x+d,y)
            g.DrawLine(pen,x,y-d,x,y+d)
            text (Rectangle(scale 26,0,max 1 (w-scale 30),h)) TextFormatFlags.Left
        | Clock -> TimerFace.draw g this.Font scale ink background this.ClientRectangle time
        | PauseResume | StopClock ->
            let x,y = float32 w/2.f,float32 h/2.f
            let d = float32(scale 5)
            use fill = new SolidBrush(ink)
            if face=StopClock then
                use square = DrawingPaths.rounded (RectangleF(x-d,y-d,d*2.f,d*2.f)) (float32(scale 2))
                g.FillPath(fill,square)
            elif time |> Option.exists(fun t -> t.paused) then
                let triangle = [|PointF(x-0.7f*d,y-d); PointF(x+d,y); PointF(x-0.7f*d,y+d)|]
                use outline = new Pen(ink,max 1.f (float32(scale 1)),LineJoin=LineJoin.Round)
                g.FillPolygon(fill,triangle)
                g.DrawPolygon(outline,triangle)
            else
                let width = float32(scale 3)
                for dx in [-width;width] do
                    use bar = DrawingPaths.rounded (RectangleF(x+dx-width/2.f,y-d,width,d*2.f)) (width/3.f)
                    g.FillPath(fill,bar)
        | More | Exit -> text this.ClientRectangle TextFormatFlags.HorizontalCenter

/// Form reads CreateParams before FocusBar's recursive self reference is initialized.
type private FocusBarSurface() =
    inherit FocusTool()
    let mutable nativePaint = false
    override _.CreateParams =
        let cp = base.CreateParams
        if not nativePaint then cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_LAYERED
        cp
    member _.NativePaint = nativePaint
    // Supply the entire bar before uncovering it. A normal HWND can briefly show
    // unpainted strips while the background and each child catch up with a new region.
    member this.PaintBar() =
        if this.Visible && not this.Disposing && not nativePaint then
            use pixels = new Bitmap(this.Width,this.Height,Imaging.PixelFormat.Format24bppRgb)
            this.DrawToBitmap(pixels,this.ClientRectangle)
            // TextRenderer writes RGB. Give every pixel opaque alpha before the transfer.
            use frame = new Bitmap(this.Width,this.Height,Imaging.PixelFormat.Format32bppPArgb)
            use g = Graphics.FromImage(frame)
            g.DrawImageUnscaled(pixels,0,0)
            use surface = new LayeredSurface()
            surface.Render frame
            if not (surface.TryUpdate(this.Handle,this.Location,255uy)) then
                nativePaint <- true
                this.UpdateStyles()
                this.Refresh()
    member this.ShowBar() =
        if not this.Visible then
            this.Show()
            this.PaintBar()

type private FocusPress =
    { start:Point
      offset:Point
      oldArea:Rectangle
      oldPosition:FocusPlacement
      wasCompact:bool
      fromHandle:bool
      mutable moved:bool
      mutable last:Point }

/// A long list fits behind a count button so adding sources never pushes Exit off screen.
type private FocusBar(screen:Screen,initial:FocusPlacement,items:FocusChip list,run:FocusControlAction -> unit,
                      clock:FocusTimer,remember:FocusPlacement -> unit,afterDrop:bool) as this =
    inherit FocusBarSurface()
    let mutable area = screen.WorkingArea
    let mutable position = initial
    let palette = SettingsColors.current()
    let dpi = Dpi.forPoint (area.Left+area.Width/2) (area.Top+area.Height/2)
    let scale = Dpi.scaleAt dpi
    let font = new Font(SystemFonts.MessageBoxFont.FontFamily,float32(scale 13),FontStyle.Regular,GraphicsUnit.Pixel)
    let grip = new FocusHandle(scale,palette)
    let timerButton = new FocusButton(Clock,palette,scale,Name="FocusTimer",Font=font)
    let pauseButton = new FocusButton(PauseResume,palette,scale,Name="FocusTimerToggle",Visible=false)
    let stopButton = new FocusButton(StopClock,palette,scale,Name="FocusTimerStop",Visible=false,AccessibleName=tr Strings.FocusTimer.stop)
    let exitButton = new FocusButton(Exit,palette,scale,Name="FocusExit",Font=font,Text=tr Strings.Tags.exit,
                                     AccessibleName=tr Strings.Tags.stop.caption)
    let mutable timerMenu : ThemedContextMenu option = None
    let dwell = new Timer()
    let dragWatch = new Timer(Interval=15)
    let mutable compact = afterDrop
    let mutable waitForLeave = afterDrop
    let mutable press : FocusPress option = None
    let slide = new Timer(Interval=15)
    let elapsed = Diagnostics.Stopwatch()
    let mutable start = 0.0
    let mutable amount = 0.0
    let mutable handleBox = Rectangle.Empty
    let mutable docked = false
    let pad,gap,height = scale 7,scale 5,scale 30
    let inset = FocusPlacement.handleHeight scale
    let moveWidth = scale 20
    let dragArea = Rectangle(0,inset,pad+moveWidth,height)
    let shape value =
        amount <- value
        let visibleBox = FocusPlacement.reveal this.ClientRectangle handleBox value
        let rect = RectangleF(float32 visibleBox.X,float32 visibleBox.Y,float32 visibleBox.Width,float32 visibleBox.Height)
        use outer = FocusPlacement.outline rect (float32(scale 12)) docked
        this.Region <- new Region(outer)
    let place() =
        let barPoint,handlePoint = FocusPlacement.locations area scale this.Size grip.TargetSize position
        if this.Location<>barPoint then this.Location <- barPoint
        let edgeChanged = docked<>(this.Bottom=area.Bottom)
        docked <- this.Bottom=area.Bottom
        handleBox <- Rectangle(handlePoint.X-barPoint.X,handlePoint.Y-barPoint.Y,grip.TargetSize.Width,grip.TargetSize.Height)
        grip.Place(handlePoint,docked)
        shape amount
        if edgeChanged then this.PaintBar()
    let finishSlide() =
        slide.Stop()
        if compact then
            amount <- 0.0
            this.Hide()
            grip.Present()
        else
            shape 1.0
            this.ShowBar()
    let target() = if compact then 0.0 else 1.0
    let animate expand smooth =
        compact <- not expand
        if expand then waitForLeave <- false
        slide.Stop()
        start <- amount
        if start=target() || not smooth || this.NativePaint || SystemInformation.HighContrast || not (TabReveal.enabled()) then finishSlide()
        else
            if not this.Visible then
                shape start
                this.ShowBar()
            if this.NativePaint then finishSlide()
            else
                elapsed.Restart()
                slide.Start()
        if expand && grip.Visible then grip.Attach()
    let schedule delay =
        dwell.Stop()
        dwell.Interval <- delay
        dwell.Start()
    let hideAfter delay =
        if timerMenu.IsNone && this.Visible && press.IsNone then schedule delay
    let hideAfterLeave() = hideAfter 200
    let closeMenu() =
        timerMenu |> Option.iter(fun menu -> if not menu.IsDisposed then menu.Close())
    let holdCompact() =
        // Moving the handle under a stationary pointer must not immediately reopen it.
        waitForLeave <- true
        OS().windowFromHwnd(grip.Handle).trackMouseLeave()
    let owner (p:FocusPress) =
        if p.fromHandle || p.moved then grip :> Form else this :> Form
    let release (p:FocusPress) =
        press <- None
        dragWatch.Stop()
        let control = owner p
        if control.Capture then control.Capture <- false
        control.Cursor <- Cursors.Default
    let cancelDrag restore =
        press |> Option.iter(fun p ->
            release p
            area <- p.oldArea
            position <- p.oldPosition
            compact <- p.wasCompact
            if not this.Disposing then
                place()
                if restore then
                    grip.Hide()
                    animate (not compact) false
                    hideAfterLeave())
    let moveDrag (point:Point) =
        match press with
        | Some p when p.last<>point ->
            p.last <- point
            let threshold = SystemInformation.DragSize
            if p.moved || abs(point.X-p.start.X)>threshold.Width/2 || abs(point.Y-p.start.Y)>threshold.Height/2 then
                let monitor = Screen.FromPoint point
                area <- monitor.WorkingArea
                position <- FocusPlacement.drop monitor.DeviceName area scale grip.TargetSize p.offset point
                let _,handlePoint = FocusPlacement.locations area scale this.Size grip.TargetSize position
                grip.Place(handlePoint,handlePoint.Y+grip.TargetSize.Height=area.Bottom)
                if not p.moved then
                    // Transfer capture before hiding the full bar. CaptureChanged on the
                    // old window must not cancel a drag that now belongs to the handle.
                    p.moved <- true
                    compact <- true
                    slide.Stop()
                    amount <- 0.0
                    grip.Present()
                    if not grip.Capture then grip.Capture <- true
                    this.Cursor <- Cursors.Default
                    if grip.Capture then this.Hide() else cancelDrag true
        | _ -> ()
    let endDrag point =
        moveDrag point
        press |> Option.iter(fun p ->
            release p
            if p.moved then
                place()
                holdCompact()
                if position.displayName=screen.DeviceName then remember position
                else
                    let targetScale = Dpi.scaleAt (Dpi.forPoint point.X point.Y)
                    remember (FocusPlacement.drop position.displayName area targetScale grip.TargetSize p.offset point)
            else
                if p.fromHandle || amount<1.0 then animate true true
                hideAfter 2200)
    let leftDown() = Win32Helper.IsKeyPressed VirtualKeyCodes.VK_LBUTTON
    let draggable (source:Form) isHandle =
        let pointer (e:MouseEventArgs) = if dragWatch.Enabled then Cursor.Position else source.PointToScreen e.Location
        source.MouseLeave.Add(fun _ -> if press.IsNone then source.Cursor <- Cursors.Default)
        source.MouseDown.Add(fun e ->
            if e.Button=MouseButtons.Left && press.IsNone && timerMenu.IsNone && (isHandle || dragArea.Contains e.Location) then
                dwell.Stop()
                slide.Stop()
                let start = source.PointToScreen e.Location
                let size = grip.TargetSize
                let offset = if isHandle then e.Location else Point(size.Width/2,size.Height/2)
                press <- Some {start=start;offset=offset;last=start;oldArea=area;oldPosition=position
                               wasCompact=compact;fromHandle=isHandle;moved=false}
                source.Capture <- true
                if leftDown() then dragWatch.Start())
        source.MouseMove.Add(fun e ->
            match press with
            | Some p when source=owner p -> moveDrag (pointer e)
            | None when not isHandle ->
                source.Cursor <- if dragArea.Contains e.Location then Cursors.SizeAll else Cursors.Default
            | _ -> ())
        source.MouseUp.Add(fun e ->
            if e.Button=MouseButtons.Left && press.IsSome then endDrag (pointer e))
        source.MouseCaptureChanged.Add(fun _ ->
            match press with
            | Some p when source=owner p && not source.Capture -> cancelDrag true
            | _ -> ())
    let timerItems() =
        let item text run =
            CmiRegular {text=text;image=None;flags=List2();click=fun () -> if not this.IsDisposed then run()}
        let submit text =
            match FocusTimer.Minutes text with
            | None -> Some(tr Strings.FocusTimer.range)
            | Some minutes ->
                // Let the hosted text box finish its Enter/click before closing its menu.
                InvokerService.invoker.asyncInvoke(fun () ->
                    if not this.IsDisposed then
                        closeMenu()
                        clock.Start minutes)
                None
        [ CmiInput {prompt=tr Strings.FocusTimer.minutes;submit=tr Strings.FocusTimer.start;accept=submit;fallback=ignore}
          item (tr Strings.FocusTimer.pomodoro+"\t"+tr Strings.FocusTimer.cycle) clock.Pomodoro ]
    let measure (label:string) =
        TextRenderer.MeasureText(label,font,Size(Int32.MaxValue,Int32.MaxValue),
            TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width
    let idleWidth = max (scale 76) (min (scale 98) (measure (tr Strings.FocusTimer.timer))+scale 33)
    let readoutWidth = TimerFace.width scale font
    let mutable left = pad+moveWidth
    let button face name label description width action =
        let b = new FocusButton(face,palette,scale,Name=name,Font=font,Text=label,AccessibleName=description,
                                Bounds=Rectangle(left,inset,width,height))
        b.Click.Add(fun _ -> run action)
        this.Controls.Add b
        left <- left+width
    do
        this.SuspendLayout()
        this.Name <- "FocusBar"
        this.AccessibleName <- tr Strings.Tags.focus
        this.TopMost <- true
        this.DoubleBuffered <- true
        this.BackColor <- palette.surface
        let limit = min (area.Width-2*scale 12) (scale 920)
        let add = tr Strings.Tags.add
        let buttonLimit = max (scale 34) (min (scale 140) (limit/4))
        let addWidth = min buttonLimit (measure add+scale 36)
        let exitWidth = min buttonLimit (measure exitButton.Text+scale 26)
        let actionWidth = scale 26
        // Keep the same selections visible when the two timer actions appear.
        let available = limit-2*pad-moveWidth-addWidth-exitWidth-max idleWidth (readoutWidth+2*actionWidth)-3*gap
        let closeWidth = scale 26
        let width item = min (scale 183) (measure item.label+scale 12+(if item.color.IsSome then scale 15 else 0))
        let counter n = "+"+string n
        let moreWidth n = max (scale 40) (measure(counter n)+scale 16)
        let rec placeItems (rest:FocusChip list) remaining =
            match rest with
            | [] -> ()
            | item::tail ->
                let reserve = if tail.IsEmpty then 0 else gap+moreWidth tail.Length
                let room = remaining-reserve-closeWidth
                if room<scale 54 then
                    button More "FocusMore" (counter rest.Length) (tr Strings.Tags.removeFocus) (moreWidth rest.Length) ManageFocus
                    left <- left+gap
                else
                    let size = min (width item) room
                    button (Chip item.color) "FocusItem" item.label item.label size (ShowFocused item.target)
                    button Remove "FocusRemove" "×" (tr Strings.Tags.removeFocus+" "+item.label) closeWidth (RemoveFromFocus item.target)
                    left <- left+gap
                    placeItems tail (remaining-size-closeWidth-gap)
        placeItems items available
        button Add "FocusAdd" add (tr Strings.Tags.addFocus) addWidth AddToFocus
        left <- left+gap
        timerButton.Bounds <- Rectangle(left,inset,idleWidth,height)
        timerButton.Click.Add(fun _ -> if clock.Reading.IsNone then this.ShowTimer())
        pauseButton.Bounds <- Rectangle(left+readoutWidth,inset,actionWidth,height)
        stopButton.Bounds <- Rectangle(pauseButton.Right,inset,actionWidth,height)
        pauseButton.Click.Add(fun _ ->
            match clock.Reading with
            | Some t when t.paused -> clock.Resume()
            | Some _ -> clock.Pause()
            | None -> ())
        stopButton.Click.Add(fun _ -> clock.Stop())
        exitButton.Bounds <- Rectangle(timerButton.Right+gap,inset,exitWidth,height)
        exitButton.Click.Add(fun _ -> run LeaveFocus)
        this.Controls.AddRange [|timerButton;pauseButton;stopButton;exitButton|]
        this.Size <- Size(exitButton.Right+pad,height+2*inset)
        this.ResumeLayout(false)
        this.SetTime clock.Reading
        place()
        draggable this false
        draggable grip true
        // A nonactivating tool can miss a move or release over another application.
        dragWatch.Tick.Add(fun _ ->
            if leftDown() then moveDrag Cursor.Position else endDrag Cursor.Position)
        slide.Tick.Add(fun _ ->
            let change = target()-start
            let duration = TabReveal.duration*abs change
            let ms = elapsed.Elapsed.TotalMilliseconds
            if ms>=duration then finishSlide()
            else shape (start+change*TabReveal.ease(ms/duration)))
        let watch (control:Control) =
            control.MouseEnter.Add(fun _ ->
                dwell.Stop()
                if compact && slide.Enabled then animate true true
                if control<>this then this.PaintBar())
            control.MouseLeave.Add(fun _ ->
                if this.Visible then
                    if control<>this then this.PaintBar()
                    hideAfterLeave())
        watch this
        for control in this.Controls |> Seq.cast<Control> do watch control
        dwell.Tick.Add(fun _ ->
            dwell.Stop()
            if press.IsNone && timerMenu.IsNone then
                if compact && grip.Visible && not waitForLeave then animate true true
                elif this.Visible && not (this.Bounds.Contains Cursor.Position) then animate false true)
        // Leave a short opportunity to pick up the handle before revealing the bar.
        grip.MouseEnter.Add(fun _ ->
            dwell.Stop()
            if press.IsNone && compact && not waitForLeave then schedule 180)
        grip.MouseLeave.Add(fun _ ->
            waitForLeave <- false
            if press.IsNone then
                dwell.Stop()
                if this.Visible then
                    grip.Hide()
                    hideAfterLeave())
    member this.SetTime (value:FocusTime option) =
        timerButton.SetTime value
        pauseButton.SetTime value
        grip.SetTime value
        timerButton.Width <- if value.IsSome then readoutWidth else idleWidth
        let next = (if value.IsSome then stopButton.Right else timerButton.Right)+gap
        if exitButton.Left<>next then
            exitButton.Left <- next
            pauseButton.Visible <- value.IsSome
            stopButton.Visible <- value.IsSome
            this.Width <- exitButton.Right+pad
            place()
        this.PaintBar()
    member this.ShowTimer() =
        if timerMenu.IsSome then closeMenu() else
        grip.Hide()
        animate true false
        if clock.Reading.IsSome then hideAfter 2200 else
        dwell.Stop()
        let closed() =
            timerMenu <- None
            hideAfter 2200
        // The bar never activates. WinForms can report a focus change just
        // after opening the menu even when the foreground window is unchanged.
        let owner,foreground = this.Handle,WinUserApi.GetForegroundWindow()
        let owns hwnd = hwnd=foreground || hwnd=owner
        let menu = new ThemedContextMenu(List2(timerItems()),closed,ownsForeground=owns)
        timerMenu <- Some menu
        try
            menu.Name <- "FocusTimerMenu"
            menu.ToggleOn(timerButton.Handle,fun point -> timerButton.ClientRectangle.Contains(point.Point))
            let anchor = timerButton.RectangleToScreen(timerButton.ClientRectangle)
            let position size = FocusPlacement.menu area this.Bounds anchor size (scale 6)
            let at = position menu.PreferredSize
            menu.Show(owner,at.X,at.Y)
            // Keep the editor off the bar when a validation message appears.
            menu.SizeChanged.Add(fun _ -> if menu.Visible then menu.Location <- position menu.Size)
            if menu.Visible then menu.FocusInput()
        with _ ->
            timerMenu <- None
            menu.Dispose()
            hideAfter 2200
            reraise()
    member this.Present(?smooth:bool) =
        if compact then
            grip.Present()
            if waitForLeave then holdCompact()
        else
            grip.Hide()
            animate true (defaultArg smooth true)
            hideAfter 2200
    member this.Conceal() =
        cancelDrag false
        closeMenu()
        dwell.Stop()
        slide.Stop()
        amount <- 0.0
        this.Hide()
        grip.Hide()
    override this.OnPaint e =
        base.OnPaint e
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        let rect = RectangleF(0.f,0.f,float32(this.Width-1),float32(this.Height-1))
        use border = FocusPlacement.outline rect (float32(scale 12)) docked
        use pen = new Pen(palette.border)
        e.Graphics.DrawPath(pen,border)
        use dot = new SolidBrush(if SystemInformation.HighContrast then SystemColors.WindowText else palette.muted)
        let r = max 1.f (float32 (scale 3)/2.f)
        for x in [10;15] do
            for y in [-5;0;5] do
                e.Graphics.FillEllipse(dot,float32 (scale x)-r,float32 (this.Height/2+scale y)-r,r*2.f,r*2.f)
    interface INoticeObstacle with
        member _.NoticeBounds =
            if not (this.Visible || grip.Visible) then Rectangle.Empty else
            let _,at = FocusPlacement.locations area scale this.Size grip.TargetSize position
            let reserved = Rectangle.Union(this.Bounds,Rectangle(at,grip.TargetSize))
            match timerMenu with
            | Some menu when menu.Visible -> Rectangle.Union(reserved,menu.Bounds)
            | _ -> reserved
    override this.Dispose disposing =
        if disposing then
            cancelDrag false
            closeMenu()
            dragWatch.Dispose()
            dwell.Dispose()
            slide.Dispose()
            grip.Dispose()
            font.Dispose()
        base.Dispose disposing

module FocusPeek =
    /// Capture the actual binding once. Releasing any required key restores the mask.
    let held (down:int -> bool) code =
        let key = HotKeyShortcut(HotKeyControlCode=int16 code)
        fun () ->
            key.RegisterHotKeyVirtualKeyCode<>0 && down key.RegisterHotKeyVirtualKeyCode &&
            (not key.IsCtrlModifier || down (int Keys.ControlKey)) &&
            (not key.IsAltModifier || down (int Keys.Menu)) &&
            (not key.IsShiftModifier || down (int Keys.ShiftKey)) &&
            (not key.IsWinModifier || down (int Keys.LWin) || down (int Keys.RWin))

/// The main STA owns every overlay. No glass is attached to external HWNDs,
/// and no focus tool has a taskbar button.
type FocusOverlay(?keyDown:int -> bool, ?timerNow:unit -> int64, ?placement:FocusPlacement,
                  ?savePlacement:FocusPlacement -> unit) =
    let action = Event<FocusControlAction>()
    let clock = new FocusTimer(?now=timerNow)
    let mutable position = defaultArg placement FocusPlacement.bottomRight
    let mutable bar : FocusBar option = None
    let mutable layers : FocusShade list = []
    let mutable exitMenu : ThemedContextMenu option = None
    let mutable generation = 0
    let settle = new Timer(Interval=40)
    let fade = new Timer(Interval=15)
    let elapsed = Diagnostics.Stopwatch()
    let preview = new Timer()
    let down = defaultArg keyDown (fun vk -> WinUserApi.GetAsyncKeyState(vk)<0s)
    let mutable holding : (unit -> bool) option = None
    let mutable masking = false
    let mutable opacity = 0.0
    let mutable level = 0.0
    let mutable startLevel = 0.0
    let mutable endLevel = 0.0
    let mutable duration = 0.0
    let mutable pending : FocusMaskOrder option = None
    let mutable attempts = 0
    let cancel() =
        settle.Stop()
        pending <- None
    // A foreign HWND raised without activation can land behind the entire foreground
    // thread. Place our own layers below the selected band, never behind a bystander.
    let align order =
        let os = OS()
        let top =
            Win32Helper.GetWindowsInZOrder()
            |> Seq.filter(fun h -> (order.selected.Contains h || order.others.Contains h) &&
                                    WinUserApi.IsWindowVisible h && not(WinUserApi.IsIconic h))
            |> Seq.filter(fun h -> not(os.windowFromHwnd(h).isTopMost))
            |> Seq.takeWhile order.selected.Contains
            |> Seq.toList
        match List.tryLast top with
        | Some anchor ->
            for layer in layers do os.windowFromHwnd(layer.Handle).insertAfter(anchor)
        | None -> ()
        let ready = Set.ofList top
        order.requested |> Set.forall(fun h -> ready.Contains h || os.windowFromHwnd(h).isTopMost)
    let post event =
        let expected = generation
        InvokerService.invoker.asyncInvoke(fun () ->
            if generation=expected then action.Trigger event)
    let closeExitMenu() =
        exitMenu |> Option.iter(fun menu -> if not menu.IsDisposed then menu.Close())
    let showExit (owner:IntPtr) (point:Point) =
        if exitMenu.IsSome then closeExitMenu()
        elif masking && not preview.Enabled then
            // Menu actions run after close. A previous session must not stop a new one.
            let expected = generation
            let leave() =
                if expected=generation && masking && not preview.Enabled then action.Trigger LeaveFocus
            let row = CmiRegular {text=tr Strings.Tags.stop.caption;image=None;flags=List2();click=leave}
            let previous = Dpi.value()
            Dpi.set (Dpi.forPoint point.X point.Y)
            try
                let menu = new ThemedContextMenu(List2([row]),fun () -> exitMenu <- None)
                exitMenu <- Some menu
                try
                    menu.Name <- "FocusExitMenu"
                    let owns hwnd = layers |> List.exists(fun layer -> layer.IsHandleCreated && layer.Handle=hwnd)
                    menu.ToggleOnSurfaces(owns,fun _ -> true)
                    let area = (Screen.FromPoint point).WorkingArea
                    let at = FocusPlacement.beside area point menu.PreferredSize (Dpi.scale 6)
                    menu.Show(owner,at.X,at.Y)
                with _ ->
                    exitMenu <- None
                    menu.Dispose()
                    reraise()
            finally Dpi.set previous
    let closeBar() =
        closeExitMenu()
        generation <- generation+1
        bar |> Option.iter(fun form -> form.Dispose())
        bar <- None
    let stopPeek() =
        preview.Stop()
        holding <- None
    let clear() =
        closeExitMenu()
        cancel()
        stopPeek()
        fade.Stop()
        masking <- false
        level <- 0.0
        for layer in layers do layer.Dispose()
        layers <- []
    let paint value =
        level <- value
        for layer in layers do layer.Opacity <- value
    let finish() =
        fade.Stop()
        if masking then paint endLevel else clear()
    // Reuse the native layers when a transition reverses. A peek leaves them at
    // zero alpha in their original z-order, so release never activates a window.
    let transition target milliseconds =
        let transparent = target=0.0
        for layer in layers do layer.PassThrough transparent
        if not fade.Enabled || target<>endLevel then
            startLevel <- level
            endLevel <- target
            if level=target || SystemInformation.HighContrast || not (TabReveal.enabled()) then finish()
            else
                duration <- milliseconds
                elapsed.Restart()
                fade.Start()
    let areas() = Screen.AllScreens |> Array.map(fun s -> s.WorkingArea) |> Array.toList
    do
        clock.Changed.Add(fun value -> bar |> Option.iter(fun view -> view.SetTime value))
        fade.Tick.Add(fun _ ->
            let t = elapsed.Elapsed.TotalMilliseconds/duration
            if t>=1.0 then finish()
            else paint (startLevel+(endLevel-startLevel)*TabReveal.ease t))
        preview.Tick.Add(fun _ ->
            if masking && not (holding |> Option.exists(fun held -> held())) then
                stopPeek()
                transition opacity 130.0
                bar |> Option.iter(fun view -> view.Present()))
        settle.Tick.Add(fun _ ->
            attempts <- attempts+1
            if Option.forall align pending || attempts>=12 then cancel())
    member _.Actions = action.Publish
    member _.ScreensChanged = (layers |> List.map(fun form -> form.Bounds)) <> areas()
    member _.SetOpacity(percent:int) =
        opacity <- float percent/100.0
        if masking && not preview.Enabled then
            fade.Stop()
            paint opacity
    member _.ClearMask() = clear()
    member _.Peek(code:int option) =
        let held = code |> Option.map (FocusPeek.held down)
        if masking && Option.forall (fun pressed -> pressed()) held then
            closeExitMenu()
            preview.Stop()
            holding <- held
            preview.Interval <- if held.IsSome then 25 else 1500
            preview.Start()
            bar |> Option.iter(fun view -> view.Conceal())
            transition 0.0 100.0
    member this.SetMask(order:FocusMaskOrder option,percent:int) =
        closeExitMenu()
        cancel()
        if order.IsNone then
            stopPeek()
            masking <- false
            transition 0.0 150.0
        else
            opacity <- float percent/100.0
            if this.ScreensChanged then
                clear()
                try
                    for area in areas() |> List.rev do
                        let layer = new FocusShade(showExit,Name="FocusShade",
                                                   AccessibleName=tr Strings.Tags.exitHint,
                                                   BackColor=Color.Black,Opacity=level,Bounds=area)
                        layers <- layer::layers
                        layer.Show()
                with _ ->
                    clear()
                    reraise()
            masking <- true
            for layer in layers do
                WinUserApi.SetWindowPos(layer.Handle,WindowHandleTypes.HWND_TOP,0,0,0,0,
                    SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
            if not preview.Enabled then transition opacity 170.0
            // Group and cross-thread presentation runs asynchronously. Stop as soon as
            // the native order settles, and never chase a later user-initiated switch.
            attempts <- 0
            pending <- order
            settle.Start()
    member private this.BuildBar(primary:IntPtr,items:FocusChip list,afterDrop) =
        let opening = bar.IsNone
        closeBar()
        if not items.IsEmpty then
            let screen =
                Screen.AllScreens |> Array.tryFind(fun monitor -> monitor.DeviceName=position.displayName)
                |> Option.defaultWith(fun () -> Screen.FromHandle primary)
            let remember next =
                if next<>position then
                    position <- next
                    savePlacement |> Option.iter(fun save -> save next)
                    // Rebuild at the destination DPI only after mouse capture has ended.
                    if screen.DeviceName<>position.displayName then
                        let expected = generation
                        InvokerService.invoker.asyncInvoke(fun () ->
                            if generation=expected then this.BuildBar(primary,items,true))
            let view = new FocusBar(screen,position,items,post,clock,remember,afterDrop)
            bar <- Some view
            if not preview.Enabled then view.Present(smooth=opening)
            pending |> Option.iter(align >> ignore)
    member this.ShowBar(primary:IntPtr,items:FocusChip list) = this.BuildBar(primary,items,false)
    member _.ShowTimer() =
        closeExitMenu()
        if preview.Enabled then
            stopPeek()
            transition opacity 130.0
        bar |> Option.iter(fun view -> view.ShowTimer())
    member _.HideBar() =
        closeBar()
        clock.Stop()
    interface IDisposable with
        member _.Dispose() =
            closeBar()
            (clock :> IDisposable).Dispose()
            clear()
            settle.Dispose()
            fade.Dispose()
            preview.Dispose()
