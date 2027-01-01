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

    /// The short handle has a fixed slot even when the clock starts or stops.
    /// Open below the handle if the user dragged it up to the top of a screen.
    let locations (area:Rectangle) scale (bar:Size) (handle:Size) position =
        let x width = area.Left+scale 12+offset (travel area scale width) position.across
        let slot = scale 28
        let top = area.Top+offset (area.Height-slot) position.down
        let y = if top-bar.Height<area.Top then top+slot+scale 4 else top-bar.Height
        Point(x bar.Width,y),Point(x handle.Width,top+slot-handle.Height)

    let drop displayName (area:Rectangle) scale (size:Size) handle (at:Point) =
        let slot = scale 28
        let top = at.Y-area.Top+size.Height
        let y = if handle then top-slot else max size.Height top
        { displayName=displayName
          across=fraction (travel area scale size.Width) (at.X-area.Left-scale 12)
          down=fraction (area.Height-slot) y }

    let menu (area:Rectangle) (bar:Rectangle) (button:Rectangle) (size:Size) gap =
        let x = button.Left+(button.Width-size.Width)/2
        let above = bar.Top-size.Height-gap
        let y = if above>=area.Top then above else bar.Bottom+gap
        Point(max area.Left (min (area.Right-size.Width) x),max area.Top (min (area.Bottom-size.Height) y))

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

/// Consume both halves of a click. The mask only reveals the controls.
type private FocusShade(reveal:unit -> unit) =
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
        if clicked then reveal()
    override this.OnMouseCaptureChanged e =
        if not this.Capture then pressed <- false
        base.OnMouseCaptureChanged e

module private TimerFace =
    let text (time:FocusTime option) =
        match time with Some t -> t.Text | None -> tr Strings.FocusTimer.timer
    let name (time:FocusTime option) =
        match time with
        | None -> tr Strings.FocusTimer.command.caption
        | Some t -> t.Label+" "+t.Text+(if t.paused then " · "+tr Strings.FocusTimer.resume else "")

    let draw (g:Graphics) (font:Font) (scale:int -> int) (ink:Color) (area:Rectangle) time =
        let label = text time
        let flags = TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
        let size,gap = scale 14,scale 5
        let room = max 1 (area.Width-size-gap-scale 8)
        let width = min room (TextRenderer.MeasureText(label,font,Size.Empty,flags).Width+scale 1)
        let left = area.Left+(area.Width-size-gap-width)/2
        let x,y = left+size/2,area.Top+area.Height/2
        let r = scale 6
        use pen = new Pen(ink,max 1.f (float32 size/10.f),StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
        match time with
        | Some t when t.paused ->
            pen.Width <- float32 (scale 2)
            for dx in [-scale 2;scale 2] do g.DrawLine(pen,x+dx,y-scale 4,x+dx,y+scale 4)
        | Some t when t.phase=FocusPhase.Break ->
            // A coffee cup distinguishes the rest interval even on the collapsed bar.
            let a,b = x-r,x+scale 3
            g.DrawLines(pen,[|Point(a,y-scale 2);Point(b,y-scale 2);Point(b,y+scale 3)
                              Point(b-scale 2,y+scale 5);Point(a+scale 2,y+scale 5);Point(a,y+scale 3);Point(a,y-scale 2)|])
            g.DrawArc(pen,b-scale 3,y-scale 2,scale 6,scale 5,-90,180)
            for dx in [-scale 3;scale 1] do g.DrawLine(pen,x+dx,y-scale 6,x+dx,y-scale 5)
        | _ ->
            g.DrawEllipse(pen,x-r,y-r,r*2,r*2)
            g.DrawLines(pen,[|Point(x,y-scale 3);Point(x,y);Point(x+scale 3,y+scale 1)|])
        TextRenderer.DrawText(g,label,font,Rectangle(left+size+gap,area.Y,width,area.Height),ink,
                              flags ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)

/// The handle remains under the pointer while hovering reveals the controls.
type private FocusHandle(scale:int -> int,p:SettingsPalette,font:Font) as this =
    inherit FocusTool()
    let mutable time : FocusTime option = None
    let mutable bounds = Rectangle.Empty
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
        this.Cursor <- Cursors.SizeAll
        this.BackColor <- p.surface
    member _.TargetSize = Size(scale 104,scale (if time.IsSome then 22 else 12))
    member this.Place(point:Point) =
        let size = this.TargetSize
        if bounds.Size<>size then
            use outline = DrawingPaths.rounded (RectangleF(0.f,0.f,float32 size.Width,float32 size.Height)) (float32 size.Height/2.f)
            this.Region <- new Region(outline)
        bounds <- Rectangle(point,size)
        if this.Visible then place() else this.Bounds <- bounds
    member this.SetTime value =
        time <- value
        this.AccessibleName <- if time.IsSome then TimerFace.name time else tr Strings.Tags.focus
        this.Invalidate()
    member this.Present() =
        this.Show()
        place()
    override this.OnPaint e =
        base.OnPaint e
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        let ink = if SystemInformation.HighContrast then SystemColors.WindowText else p.accentText
        if time.IsSome then TimerFace.draw e.Graphics font scale ink this.ClientRectangle time
        else
            use line = new Pen(ink,float32 (scale 3),StartCap=LineCap.Round,EndCap=LineCap.Round)
            let x,y = bounds.Width/2,bounds.Height/2
            e.Graphics.DrawLine(line,x-scale 26,y,x+scale 26,y)

type private ButtonFace = Chip of Color option | Remove | Add | Clock | More | Exit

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
    member this.SetTime value =
        time <- value
        this.Text <- TimerFace.text time
        this.AccessibleName <- TimerFace.name time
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
        let background,ink =
            if SystemInformation.HighContrast then
                if hover || face=Exit then SystemColors.Highlight,SystemColors.HighlightText
                else SystemColors.Window,SystemColors.WindowText
            elif face=Exit then
                (if hover then Theme.blend 0.12 p.onAccent p.accent else p.accent),p.onAccent
            elif hover then p.selection,p.text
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
        | Clock -> TimerFace.draw g this.Font scale ink this.ClientRectangle time
        | More | Exit -> text this.ClientRectangle TextFormatFlags.HorizontalCenter

/// A long list fits behind a count button so adding sources never pushes Exit off screen.
type private FocusBar(screen:Screen,initial:FocusPlacement,items:FocusChip list,run:FocusControlAction -> unit,
                      clock:FocusTimer,remember:FocusPlacement -> unit) as this =
    inherit FocusTool()
    let mutable area = screen.WorkingArea
    let mutable position = initial
    let palette = SettingsColors.current()
    let dpi = Dpi.forPoint (area.Left+area.Width/2) (area.Top+area.Height/2)
    let scale = Dpi.scaleAt dpi
    let font = new Font(SystemFonts.MessageBoxFont.FontFamily,float32(scale 13),FontStyle.Regular,GraphicsUnit.Pixel)
    let grip = new FocusHandle(scale,palette,font)
    let timerButton = new FocusButton(Clock,palette,scale,Name="FocusTimer",Font=font)
    let mutable timerMenu : ThemedContextMenu option = None
    let hide = new Timer()
    let mutable compact = false
    let mutable dragging = false
    let place() =
        let barPoint,handlePoint = FocusPlacement.locations area scale this.Size grip.TargetSize position
        if this.Location<>barPoint then this.Location <- barPoint
        grip.Place(handlePoint)
    let hideAfter delay =
        hide.Stop()
        if timerMenu.IsNone && this.Visible && not dragging then
            hide.Interval <- delay
            hide.Start()
    let closeMenu() =
        timerMenu |> Option.iter(fun menu -> if not menu.IsDisposed then menu.Close())
    let draggable (source:Form) isHandle =
        let mutable press = None
        let mutable moved = false
        source.MouseDown.Add(fun e ->
            if e.Button=MouseButtons.Left && not dragging && timerMenu.IsNone then
                hide.Stop()
                press <- Some(source.PointToScreen e.Location,source.Location,area,position)
                moved <- false
                dragging <- true
                source.Capture <- true)
        source.MouseMove.Add(fun e ->
            match press with
            | Some(start,origin,_,_) ->
                let point = source.PointToScreen e.Location
                let dx,dy = point.X-start.X,point.Y-start.Y
                let threshold = SystemInformation.DragSize
                if moved || abs dx>threshold.Width/2 || abs dy>threshold.Height/2 then
                    if isHandle && not moved then
                        compact <- true
                        this.Hide()
                    moved <- true
                    let monitor = Screen.FromPoint point
                    area <- monitor.WorkingArea
                    let at = Point(origin.X+dx,origin.Y+dy)
                    position <- FocusPlacement.drop monitor.DeviceName area scale source.Size isHandle at
                    place()
            | None -> ())
        source.MouseUp.Add(fun e ->
            if e.Button=MouseButtons.Left && press.IsSome then
                press <- None
                dragging <- false
                source.Capture <- false
                if moved then remember position
                elif isHandle && clock.Reading.IsSome then this.ShowTimer()
                hideAfter 2200)
        source.MouseCaptureChanged.Add(fun _ ->
            match press with
            | Some(_,_,oldArea,oldPosition) when not source.Capture ->
                press <- None
                dragging <- false
                area <- oldArea
                position <- oldPosition
                if not source.Disposing then
                    place()
                    hideAfter 850
            | _ -> ())
    let timerItems() =
        let item text run =
            CmiRegular {text=text;image=None;flags=List2();click=fun () -> if not this.IsDisposed then run()}
        match clock.Reading with
        | Some t ->
            [ if t.paused then item (tr Strings.FocusTimer.resume) clock.Resume
              else item (tr Strings.FocusTimer.pause) clock.Pause
              item (tr Strings.FocusTimer.stop) clock.Stop ]
        | None ->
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
    let pad,gap,height = scale 7,scale 5,scale 30
    let measure (label:string) =
        TextRenderer.MeasureText(label,font,Size(Int32.MaxValue,Int32.MaxValue),
            TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width
    let moveWidth = scale 20
    let mutable left = pad+moveWidth
    let button face name label description width action =
        let b = new FocusButton(face,palette,scale,Name=name,Font=font,Text=label,AccessibleName=description,
                                Bounds=Rectangle(left,pad,width,height))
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
        this.Cursor <- Cursors.SizeAll
        let limit = min (area.Width-2*scale 12) (scale 920)
        let add,finish = tr Strings.Tags.add,tr Strings.Tags.exit
        let buttonLimit = max (scale 34) (min (scale 140) (limit/4))
        let addWidth = min buttonLimit (measure add+scale 36)
        let exitWidth = min buttonLimit (measure finish+scale 26)
        let timeWidth = max (measure "00:00:00") (min (scale 98) (measure (tr Strings.FocusTimer.timer)))+scale 33
        let available = limit-2*pad-moveWidth-addWidth-exitWidth-timeWidth-3*gap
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
        timerButton.Bounds <- Rectangle(left,pad,timeWidth,height)
        timerButton.Click.Add(fun _ -> this.ShowTimer())
        this.Controls.Add timerButton
        left <- left+timeWidth+gap
        button Exit "FocusExit" finish (tr Strings.Tags.stop.caption) exitWidth LeaveFocus
        let w,h = left+pad,height+2*pad
        this.Size <- Size(w,h)
        use outer = DrawingPaths.rounded (RectangleF(0.f,0.f,float32 w,float32 h)) (float32(scale 12))
        this.Region <- new Region(outer)
        this.ResumeLayout(false)
        this.SetTime clock.Reading
        place()
        draggable this false
        draggable grip true
        let watch (control:Control) =
            control.MouseEnter.Add(fun _ -> hide.Stop())
            control.MouseLeave.Add(fun _ -> if this.Visible then hideAfter 850)
        watch this
        for control in this.Controls |> Seq.cast<Control> do watch control
        hide.Tick.Add(fun _ ->
            hide.Stop()
            if not dragging && timerMenu.IsNone && this.Visible && not (this.Bounds.Contains Cursor.Position) then
                compact <- true
                this.Hide()
                grip.Present())
        // Keep the handle under the pointer until it leaves. The click that reveals
        // the bar must never land on the mask or a window underneath it.
        grip.MouseEnter.Add(fun _ ->
            hide.Stop()
            if not dragging then
                compact <- false
                if not this.Visible then this.Show())
        grip.MouseLeave.Add(fun _ ->
            if this.Visible && not dragging then
                grip.Hide()
                hideAfter 850)
    member this.SetTime (value:FocusTime option) =
        if value.IsNone && timerMenu.IsSome then closeMenu()
        let size = grip.TargetSize
        timerButton.SetTime value
        grip.SetTime value
        if size<>grip.TargetSize then place()
    member this.ShowTimer() =
        if timerMenu.IsSome then closeMenu() else
        compact <- false
        grip.Hide()
        if not this.Visible then this.Show()
        hide.Stop()
        let closed() =
            timerMenu <- None
            hideAfter 2200
        let menu = new ThemedContextMenu(List2(timerItems()),closed)
        timerMenu <- Some menu
        try
            menu.Name <- "FocusTimerMenu"
            menu.ToggleOn(timerButton.Handle,fun point -> timerButton.ClientRectangle.Contains(point.Point))
            let anchor = timerButton.RectangleToScreen(timerButton.ClientRectangle)
            let position size = FocusPlacement.menu area this.Bounds anchor size (scale 6)
            let at = position menu.PreferredSize
            menu.Show(this.Handle,at.X,at.Y)
            // Keep the editor off the bar when a validation message appears.
            menu.SizeChanged.Add(fun _ -> if menu.Visible then menu.Location <- position menu.Size)
            if menu.Visible then menu.FocusInput()
        with _ ->
            timerMenu <- None
            menu.Dispose()
            hideAfter 2200
            reraise()
    member this.Reveal() =
        compact <- false
        grip.Hide()
        if not this.Visible then this.Show()
        hideAfter 2200
    member this.Present() =
        if compact then grip.Present() else this.Reveal()
    member this.Conceal() =
        closeMenu()
        hide.Stop()
        this.Hide()
        grip.Hide()
    override this.OnPaint e =
        base.OnPaint e
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        use shape = DrawingPaths.rounded (SettingsShapes.outlineRect this.Width this.Height) (float32(scale 12))
        use pen = new Pen(palette.border)
        e.Graphics.DrawPath(pen,shape)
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
            closeMenu()
            hide.Dispose()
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
    let closeBar() =
        generation <- generation+1
        bar |> Option.iter(fun form -> form.Dispose())
        bar <- None
    let stopPeek() =
        preview.Stop()
        holding <- None
    let clear() =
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
            preview.Stop()
            holding <- held
            preview.Interval <- if held.IsSome then 25 else 1500
            preview.Start()
            bar |> Option.iter(fun view -> view.Conceal())
            transition 0.0 100.0
    member this.SetMask(order:FocusMaskOrder option,percent:int) =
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
                        let reveal() =
                            if masking && not preview.Enabled then bar |> Option.iter(fun view -> view.Reveal())
                        let layer = new FocusShade(reveal,Name="FocusShade",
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
    member this.ShowBar(primary:IntPtr,items:FocusChip list) =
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
                            if generation=expected then this.ShowBar(primary,items))
            let view = new FocusBar(screen,position,items,post,clock,remember)
            bar <- Some view
            if not preview.Enabled then view.Present()
            pending |> Option.iter(align >> ignore)
    member _.ShowTimer() =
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
