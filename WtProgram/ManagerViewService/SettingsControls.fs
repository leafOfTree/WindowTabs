namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open System.Runtime.InteropServices

/// The native cue uses a fixed grey, nearly invisible on dark backgrounds.
type internal SettingsSearchInput(cue:string,keepCueOnFocus:bool) as this =
    inherit TextBox(BorderStyle=BorderStyle.None,AccessibleName=cue)
    do
        this.GotFocus.Add(fun _ -> this.Invalidate())
        this.LostFocus.Add(fun _ -> this.Invalidate())
    override _.WndProc(m:Message byref) =
        base.WndProc(&m)
        let print = (m.Msg=0x0318 || m.Msg=0x0317) && m.WParam<>IntPtr.Zero
        if (m.Msg=0x000F || print) && this.TextLength=0 && (keepCueOnFocus || not this.Focused) then
            use g = if print then Graphics.FromHdc(m.WParam) else this.CreateGraphics()
            let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis |||
                        TextFormatFlags.VerticalCenter ||| TextFormatFlags.PreserveGraphicsClipping
            TextRenderer.DrawText(g,cue,this.Font,this.ClientRectangle,(SettingsColors.current()).muted,flags)

type SettingsSearchBox(search:TextBox) as this =
    inherit Panel()
    let mutable underlined = false
    let mutable borderless = false
    do
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
        this.Tag <- "search-box"
        this.Controls.Add(search)
        this.Layout.Add(fun _ ->
            let right = if search.TextLength>0 then Dpi.scale 36 else Dpi.scale 12
            search.SetBounds(Dpi.scale 36,(this.Height-search.Height)/2,
                             max 20 (this.Width-Dpi.scale 36-right),search.Height))
        search.TextChanged.Add(fun _ -> this.PerformLayout(); this.Invalidate())
        search.Enter.Add(fun _ -> this.Invalidate())
        search.Leave.Add(fun _ -> this.Invalidate())
    /// The box's outline while it does not have the keys: plainer than the accent, and still seen
    /// on a surface the box's own colour, as the palette's is.
    static member Outline() =
        if SystemInformation.HighContrast then (SettingsColors.current()).border
        elif ThemeService.currentIsDark() then Color.FromRGB(0x4A4A4A)
        else Color.FromRGB(0xD6D6D6)
    /// No outline, only a line along its foot, as a search box over its own results draws it.
    member this.Underlined
        with get() = underlined
        and set value = underlined <- value; this.Invalidate()
    /// No outline or underline, for a search box inside its own rounded popup frame.
    member this.Borderless
        with get() = borderless
        and set value = borderless <- value; this.Invalidate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            if search.TextLength>0 && e.X>=this.Width-Dpi.scale 32 then search.Clear()
            search.Focus() |> ignore
    override this.OnPaintBackground(e) =
        let p = SettingsColors.current()
        if borderless then
            e.Graphics.Clear(search.BackColor)
        // Clearing a double buffer with a transparent header colour leaves a black box.
        elif underlined && not (isNull this.Parent) && this.Parent.BackColor.A=0uy then
            e.Graphics.Clear(search.BackColor)
        else e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        if not borderless then
            if underlined then
                use line = new Pen(if SystemInformation.HighContrast then p.border else SettingsSearchBox.Outline())
                e.Graphics.DrawLine(line,0,this.Height-1,this.Width,this.Height-1)
            elif this.Width>2 && this.Height>2 then
                e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                let bounds = RectangleF(1.0f,1.0f,float32(this.Width-3),float32(this.Height-3))
                use path = SettingsShapes.rounded bounds (SettingsShapes.controlRadius())
                use fill = new SolidBrush(p.surface)
                e.Graphics.FillPath(fill,path)
                SettingsShapes.drawControlEdge e.Graphics path bounds true search.Focused Color.Empty p
    override this.OnPaint(e) =
        base.OnPaint(e)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let glyph = if search.Focused && not (ThemeService.currentIsDark()) then (SettingsColors.current()).accent else (SettingsColors.current()).muted
        let x,y = Dpi.scale 11,this.Height/2-Dpi.scale 7
        // Where the drawn lens and handle were, so the text keeps its place.
        let em = float32(Dpi.scale 16)
        let lens = RectangleF(float32 x+float32(Dpi.scale 8)-em/2.0f,float32 y+float32(Dpi.scale 8)-em/2.0f,em,em)
        if not (UiFace.glyph e.Graphics 0xE721 lens glyph) then
            use pen = new Pen(glyph,float32(Dpi.scaleF 1.4))
            e.Graphics.DrawEllipse(pen,x,y,Dpi.scale 12,Dpi.scale 12)
            e.Graphics.DrawLine(pen,x+Dpi.scale 10,y+Dpi.scale 10,x+Dpi.scale 16,y+Dpi.scale 16)
        if search.TextLength>0 then
            let x = this.Width-Dpi.scale 24
            let y = this.Height/2
            let muted = (SettingsColors.current()).muted
            let em = float32(Dpi.scale 12)
            if not (UiFace.glyph e.Graphics 0xE711 (RectangleF(float32 x-em/2.0f,float32 y-em/2.0f,em,em)) muted) then
                use clearPen = new Pen(muted,float32(Dpi.scaleF 1.4))
                e.Graphics.DrawLine(clearPen,x-Dpi.scale 4,y-Dpi.scale 4,x+Dpi.scale 4,y+Dpi.scale 4)
                e.Graphics.DrawLine(clearPen,x+Dpi.scale 4,y-Dpi.scale 4,x-Dpi.scale 4,y+Dpi.scale 4)

type SettingsInfoButton() as this =
    inherit Button()
    do
        this.Size <- Size(Dpi.scale 24,Dpi.scale 24)
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let color = if this.Focused || this.ClientRectangle.Contains(this.PointToClient(Control.MousePosition)) then p.text else p.muted
        let side = float32(Dpi.scale 16)
        let box = RectangleF((float32 this.Width-side)/2.0f,(float32 this.Height-side)/2.0f,side,side)
        if not (UiFace.glyph e.Graphics 0xE946 box color) then
            // Keep the "i" on whole pixels so it stays sharp: pixel edges on whole coordinates, a whole-pixel
            // stroke, and a circle whose size differs from the stroke by an even amount so the stem is centred.
            e.Graphics.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
            let stroke = max 1 (int(Math.Round(Dpi.scaleF 1.2)))
            let size = let s = Dpi.scale 16 in if (s-stroke)%2=0 then s else s+1
            let left,top = (this.Width-size)/2,(this.Height-size)/2
            let half = float32 stroke/2.0f
            use pen = new Pen(color,float32 stroke)
            e.Graphics.DrawEllipse(pen,float32 left+half,float32 top+half,float32(size-stroke),float32(size-stroke))
            use brush = new SolidBrush(color)
            let x = left+(size-stroke)/2
            let at fraction = top+int(Math.Round(float size*fraction))
            let stemTop,stemBottom = at 0.44,at 0.75
            // The dot sits a clear gap above the stem, so at 100% the two never merge into a bar.
            let dot,gap = max 2 stroke,max 2 stroke
            e.Graphics.FillRectangle(brush,x,stemTop-gap-dot,stroke,dot)
            e.Graphics.FillRectangle(brush,x,stemTop,stroke,stemBottom-stemTop)
        if this.Focused && this.ShowFocusCues then SettingsShapes.drawFocusRing e.Graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (float32 this.Height/2.0f) (SettingsColors.current())
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); this.Invalidate()

type private SettingsHelpPopup(message:string,font:Font,?preview:Control) as this =
    inherit Form()
    /// Snug round the text, so a one-word tip looks as settled as a paragraph.
    let padX,padY = Dpi.scale 12,Dpi.scale 8
    // A break between sentences can make both lines much shorter than the limit.
    let maxWidth = Dpi.scale 470
    let wrapped = String.Join("\n",SettingsTextWrap.lines message font (maxWidth-2*padX))
    let textSize = TextRenderer.MeasureText(wrapped,font,Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.NoPrefix)
    let width = min maxWidth (textSize.Width+2*padX)
    let arrow() = Dpi.scale 7
    let radius() = float32(Dpi.scale 8)
    /// Where the arrow meets the target, across the popup, and whether the popup sits below the
    /// target (the arrow on its top edge) or above it.
    let mutable tip = 0
    let mutable below = true
    /// A soft shadow round the bubble, so it stands off the page as the drop-down lists do.
    let mutable halo : SettingsPopupShadow option = None
    /// The bubble and its arrow as one outline, so the border runs round both. As the window's
    /// shape, it covers the pixels up to a pixel short of its right and bottom; the pen that draws
    /// the border runs along the shape's outermost pixels, `trim` a pixel in on those two sides,
    /// so no strip of fill shows outside the line and no gap opens between it and the shadow.
    let outline (trim:float32) =
        let a = float32(arrow())
        let r = radius()
        let d = r*2.0f
        let top = if below then a else 0.0f
        let rect = RectangleF(0.0f,top,float32 this.Width-1.0f-trim,float32 this.Height-1.0f-a-trim)
        // The arrow stays on the straight part of its edge, clear of the rounded corners.
        let x = max (rect.Left+r+a) (min (rect.Right-r-a) (float32 tip))
        let path = new Drawing2D.GraphicsPath()
        path.AddArc(rect.Left,rect.Top,d,d,180.0f,90.0f)
        if below then path.AddLines([|PointF(x-a,rect.Top);PointF(x,rect.Top-a);PointF(x+a,rect.Top)|])
        path.AddArc(rect.Right-d,rect.Top,d,d,270.0f,90.0f)
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0.0f,90.0f)
        if not below then path.AddLines([|PointF(x+a,rect.Bottom);PointF(x,rect.Bottom+a);PointF(x-a,rect.Bottom)|])
        path.AddArc(rect.Left,rect.Bottom-d,d,d,90.0f,90.0f)
        path.CloseFigure()
        path
    do
        // Form's base constructor reads CreateParams before F# initialization finishes.
        this.HandleCreated.Add(fun _ ->
            let style = WinUserApi.GetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE)
            WinUserApi.SetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE,
                IntPtr(style.ToInt64() ||| 0x08000000L ||| 0x00000080L)) |> ignore)
        this.FormBorderStyle <- FormBorderStyle.None
        this.StartPosition <- FormStartPosition.Manual
        this.ShowInTaskbar <- false
        this.Font <- font
        this.DoubleBuffered <- true
        let extraWidth = preview |> Option.map(fun tile -> tile.Width+padX) |> Option.defaultValue 0
        let height = preview |> Option.map(fun tile -> max tile.Height textSize.Height) |> Option.defaultValue textSize.Height
        this.ClientSize <- Size(width+extraWidth,height+2*padY+arrow())
        preview |> Option.iter this.Controls.Add
        // Windows widens a window to its minimum width when it is created; a one-word tip then
        // sat in a wide, empty bubble.
        this.Disposed.Add(fun _ ->
            halo |> Option.iter(fun shadow -> (shadow :> IDisposable).Dispose())
            halo <- None)
    /// The bubble without its arrow, as far as its shape reaches: what the shadow goes round.
    member this.Body = Rectangle(0,(if below then arrow() else 0),this.Width-1,this.Height-arrow()-1)
    member private this.showHalo() =
        if this.Visible && not SystemInformation.HighContrast then
            if halo.IsNone then halo <- Some(new SettingsPopupShadow(this,corner=8,body=(fun () -> this.Body),shape=(fun () -> outline 0.0f)))
            halo |> Option.iter(fun shadow -> shadow.Show())
        else halo |> Option.iter(fun shadow -> shadow.Hide())
    override this.OnVisibleChanged(e) =
        base.OnVisibleChanged(e)
        this.showHalo()
    override _.ShowWithoutActivation = true
    override this.WndProc(m) =
        base.WndProc(&m)
        // WM_GETMINMAXINFO: no minimum size, so the bubble fits short text.
        if m.Msg=0x24 then
            let mutable info = Runtime.InteropServices.Marshal.PtrToStructure<MINMAXINFO>(m.LParam)
            info.ptMinTrackSize.cx <- 1
            info.ptMinTrackSize.cy <- 1
            Runtime.InteropServices.Marshal.StructureToPtr(info,m.LParam,false)
    /// Below the target where it fits on the screen, else above it. The arrow points at the
    /// target's middle, or for a wide one near its start, where its text begins.
    member this.place (target:Rectangle) (bounds:Rectangle) =
        let gap = Dpi.scale 2
        let aim = min (target.Left+target.Width/2) (target.Left+Dpi.scale 24)
        let x = max bounds.Left (min (aim-Dpi.scale 24) (bounds.Right-this.Width-Dpi.scale 8))
        below <- target.Bottom+gap+this.Height<=bounds.Bottom
        let y = if below then target.Bottom+gap else target.Top-gap-this.Height
        this.Location <- Point(x,max bounds.Top y)
        preview |> Option.iter(fun tile ->
            this.BackColor <- (SettingsColors.current()).hover
            tile.Location <- Point(width,(if below then arrow() else 0)+(this.Height-arrow()-tile.Height)/2))
        tip <- aim-x
        use shape = outline 0.0f
        let old = this.Region
        this.Region <- new Region(shape)
        if not (isNull old) then old.Dispose()
        this.Invalidate()
        this.showHalo()
    /// Filled as the drop-down lists are, a shade off the cards beneath: in the cards' own colour
    /// the bubble ran into them.
    override this.OnPaintBackground(e) = e.Graphics.Clear((SettingsColors.current()).hover)
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use shape = outline 1.0f
        use border = new Pen(SettingsSearchBox.Outline())
        e.Graphics.DrawPath(border,shape)
        let top = (this.Height-arrow()-textSize.Height)/2+(if below then arrow() else 0)
        TextRenderer.DrawText(e.Graphics,wrapped,this.Font,
            Rectangle(padX,top,width-2*padX,textSize.Height),p.text,TextFormatFlags.NoPrefix)

/// Hover help for any control, the way the (i) button shows it: a themed popup whose arrow
/// points at the control, in either theme. It closes once the pointer has left both it and the
/// control, or the window loses focus.
type SettingsHover(target:Control, text:string, ?enabled:bool, ?preview:(unit -> Control)) =
    /// The popup on screen, so a new one replaces it instead of stacking up beside it.
    static let mutable shown : Form option = None
    let watcher = new Timer(Interval=200)
    let mutable offered = defaultArg enabled true
    let mutable quiet = false
    let mutable popup : SettingsHelpPopup option = None
    /// Opened on purpose (the (i) button's click), so it stays while the target keeps focus.
    /// Opened by hovering, it goes with the pointer, even from a button that a click focused.
    let mutable pinned = false
    let hide() =
        watcher.Stop()
        pinned <- false
        popup |> Option.iter(fun window -> window.Hide())
    let showCore pin =
        pinned <- pin
        let window =
            match popup with
            | Some window -> window
            | None ->
                let window = new SettingsHelpPopup(text,target.Font,?preview=(preview |> Option.map(fun create -> create())))
                popup <- Some window
                window
        window.place (target.RectangleToScreen(target.ClientRectangle)) (Screen.FromControl(target).WorkingArea)
        shown |> Option.iter(fun other -> if not (obj.ReferenceEquals(other,window)) && not other.IsDisposed then other.Hide())
        shown <- Some(window :> Form)
        // The pointer can come back before the watcher has closed it: Show throws on a
        // form that is already visible, so an open popup is only moved.
        if not window.Visible then window.Show(target.FindForm())
        watcher.Start()
    let show pin = if offered && not quiet then showCore pin
    do
        watcher.Tick.Add(fun _ ->
            popup |> Option.iter(fun window ->
                let pointer = Cursor.Position
                let owner = target.FindForm()
                // The window actually under the pointer: the settings window covered by another
                // window does not count as pointing at the button.
                let shownAt =
                    if isNull owner then IntPtr.Zero
                    else WinUserApi.GetAncestor(WinUserApi.WindowFromPoint(POINT(pointer.X,pointer.Y)),GetAncestorConstants.GA_ROOT)
                let onTarget = shownAt=owner.Handle && target.RectangleToScreen(target.ClientRectangle).Contains(pointer)
                let onPopup = shownAt=window.Handle || window.Bounds.Contains(pointer)
                let pinnedHere = pinned && target.Focused && owner.ContainsFocus
                if not window.Visible || not target.Visible || isNull owner || not (SettingsHover.staysOpen(onTarget,onPopup,pinnedHere)) then
                    window.Hide()
                    watcher.Stop()))
        target.MouseEnter.Add(fun _ -> show false)
        target.KeyDown.Add(fun e -> if e.KeyCode=Keys.Escape then hide(); e.SuppressKeyPress <- true)
        target.VisibleChanged.Add(fun _ -> if not target.Visible then hide())
        ThemeBinding.watch target hide
        target.Disposed.Add(fun _ ->
            watcher.Dispose()
            popup |> Option.iter(fun window -> window.Dispose()))
    /// A popup opened by hovering stays while the pointer is on its button or on it, whether or not
    /// the settings window is active: requiring focus closed it at once over an inactive window.
    /// One opened by a click also stays while its button keeps focus.
    static member staysOpen(onTarget:bool,onPopup:bool,pinnedHere:bool) = onTarget || onPopup || pinnedHere
    member _.Enabled
        with get() = offered
        and set value =
            if offered<>value then
                offered <- value
                if not value then hide()
    member _.Show() = show true
    member _.Hide() = hide()
    /// Says nothing for a while, as a reset button does with nothing to reset.
    member _.Quiet
        with get() = quiet
        and set value =
            quiet <- value
            if value then popup |> Option.iter(fun window -> if window.Visible then window.Hide())

/// Hover help for parts of a control that draws its own buttons, such as a list's row buttons:
/// the same themed popup as SettingsHover, pointing at the part under the pointer.
type SettingsPartHover(target:Control) =
    let popups = Collections.Generic.Dictionary<string,SettingsHelpPopup>()
    let mutable current : SettingsHelpPopup option = None
    let hide() =
        current |> Option.iter(fun window -> if not window.IsDisposed then window.Hide())
        current <- None
    do
        target.MouseLeave.Add(fun _ -> hide())
        target.VisibleChanged.Add(fun _ -> if not target.Visible then hide())
        ThemeBinding.watch target (fun () -> hide(); (for window in popups.Values do window.Dispose()); popups.Clear())
        target.Disposed.Add(fun _ -> for window in popups.Values do window.Dispose())
    /// Shows the text below a part, given in the target's coordinates; empty text hides it.
    member _.Show(text:string, part:Rectangle) =
        if String.IsNullOrEmpty text || isNull (target.FindForm()) then hide()
        else
            let window =
                match popups.TryGetValue text with
                | true,window -> window
                | _ ->
                    let window = new SettingsHelpPopup(text,target.Font)
                    popups.[text] <- window
                    window
            if not (current |> Option.exists(fun shown -> obj.ReferenceEquals(shown,window))) then hide()
            window.place (target.RectangleToScreen(part)) (Screen.FromControl(target).WorkingArea)
            if not window.Visible then window.Show(target.FindForm())
            current <- Some window
    member _.Hide() = hide()

/// Where a link goes, shown by a mark after its text: an arrow for the web, a folder for a file
/// on this PC.
type SettingsLinkKind =
    | WebLink
    | FileLink

/// A link whose mark reads as part of it: text and mark sit close together on one baseline and
/// share the hover underline, which a LinkLabel with a drawn mark cannot do.
type SettingsLink(text:string, kind:SettingsLinkKind) as this =
    inherit Control()
    let mutable hovering = false
    let mutable linkColor = SystemColors.HotTrack
    let flags = TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine
    let mark() = Dpi.scale 9
    let gap() = Dpi.scale 4
    /// The text's baseline, from the top of the control.
    let baseline() =
        let font = this.Font
        let family = font.FontFamily
        int(Math.Round(float(font.GetHeight()) * float(family.GetCellAscent(font.Style)) / float(family.GetLineSpacing(font.Style))))
    do
        this.Text <- text
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint
                      ||| ControlStyles.ResizeRedraw ||| ControlStyles.Selectable,true)
        this.Cursor <- Cursors.Hand
        this.TabStop <- true
        this.AccessibleRole <- AccessibleRole.Link
        this.AccessibleName <- text
        this.AutoSize <- true
    member _.Kind = kind
    member _.LinkColor
        with get() = linkColor
        and set(value) = linkColor <- value; this.Invalidate()
    override this.GetPreferredSize(_) =
        let size = TextRenderer.MeasureText(this.Text,this.Font,Size.Empty,flags)
        Size(size.Width+gap()+mark()+Dpi.scale 1,max size.Height (baseline()+Dpi.scale 4))
    override this.OnFontChanged(e) = base.OnFontChanged(e); this.Size <- this.GetPreferredSize(Size.Empty)
    override this.OnTextChanged(e) = base.OnTextChanged(e); this.Size <- this.GetPreferredSize(Size.Empty)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; this.Invalidate()
    override this.OnGotFocus(e) = base.OnGotFocus(e); this.Invalidate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); this.Invalidate()
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        if e.KeyCode=Keys.Enter || e.KeyCode=Keys.Space then
            e.Handled <- true
            this.OnClick(EventArgs.Empty)
    override this.OnPaint(e) =
        let g = e.Graphics
        g.Clear(if isNull this.Parent then this.BackColor else this.Parent.BackColor)
        let textWidth = TextRenderer.MeasureText(g,this.Text,this.Font,Size.Empty,flags).Width
        TextRenderer.DrawText(g,this.Text,this.Font,Point.Empty,linkColor,flags)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use pen = new Pen(linkColor,float32(max 1 (int(Math.Round(Dpi.scaleF 1.2)))))
        pen.StartCap <- Drawing2D.LineCap.Round
        pen.EndCap <- Drawing2D.LineCap.Round
        pen.LineJoin <- Drawing2D.LineJoin.Round
        // The mark stands on the text's baseline, about as tall as its capitals.
        let s = float32(mark())
        let x = float32(textWidth+gap())
        let y = float32(baseline())-s
        let at (fx:float32) (fy:float32) = PointF(x+s*fx,y+s*fy)
        // A folder or a window opening out, from Windows' icon font, the glyph's em a little over
        // the capitals so its ink stands as tall as they do.
        let em = s*1.3f
        let box = RectangleF(x+s/2.0f-em/2.0f,y+s/2.0f-em/2.0f,em,em)
        if not (UiFace.glyph g (match kind with FileLink -> 0xE8B7 | WebLink -> 0xE8A7) box linkColor) then
            match kind with
            | FileLink ->
                g.DrawLines(pen,[|at 0.0f 0.95f;at 0.0f 0.1f;at 0.38f 0.1f;at 0.5f 0.25f;at 1.0f 0.25f;at 1.0f 0.95f;at 0.0f 0.95f|])
            | WebLink ->
                g.DrawLine(pen,at 0.1f 0.95f,at 0.9f 0.15f)
                g.DrawLines(pen,[|at 0.35f 0.15f;at 0.9f 0.15f;at 0.9f 0.7f|])
        if hovering || (this.Focused && this.ShowFocusCues) then
            // One underline under text and mark together.
            g.SmoothingMode <- Drawing2D.SmoothingMode.None
            let underline = baseline()+Dpi.scale 2
            use line = new Pen(linkColor,float32(max 1 (Dpi.scale 1)))
            g.DrawLine(line,0,underline,int(x+s),underline)

type SettingsIcon =
    | ReminderIcon
    | RefreshIcon
    | CopyIcon
    | WindowDetailsIcon
    | SwapIcon
    | UndoIcon
    | RedoIcon
    | CustomIcon of (Graphics -> Rectangle -> Color -> unit)

/// A small square icon button with hover help. As a toggle it stays highlighted while on.
type SettingsIconButton(icon:SettingsIcon, help:string, ?toggle:bool, ?showTip:bool) as this =
    inherit Button()
    let isToggle = defaultArg toggle false
    let mutable isChecked = false
    let mutable hovering = false
    let checkedChanged = Event<EventArgs>()
    do
        this.Size <- Size(Dpi.scale 30,Dpi.scale 30)
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.AccessibleName <- help
        if isToggle then this.AccessibleDescription <- tr Strings.TabSearch.off
        this.AccessibleRole <- if isToggle then AccessibleRole.CheckButton else AccessibleRole.PushButton
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        if defaultArg showTip true then SettingsHover(this,help) |> ignore
        this.Click.Add(fun _ -> if isToggle then this.Checked <- not isChecked)
    member val DashedOutline = false with get,set
    member _.Checked
        with get() = isChecked
        and set(value) =
            if value<>isChecked then
                isChecked <- value
                this.AccessibleDescription <- tr (if value then Strings.TabSearch.on else Strings.TabSearch.off)
                this.Invalidate()
                checkedChanged.Trigger(EventArgs.Empty)
    member _.CheckedChanged = checkedChanged.Publish
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(if isNull this.Parent then p.surface else this.Parent.BackColor)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        if (hovering && this.Enabled) || isChecked then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius())
            use fill = new SolidBrush(if isChecked then Color.FromArgb(56,p.accent) else p.hover)
            g.FillPath(fill,shape)
        elif this.DashedOutline then
            use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
            SettingsShapes.drawAddOutline g shape p
        let color =
            if not this.Enabled then
                if SystemInformation.HighContrast then SystemColors.GrayText else Color.FromArgb(105,p.muted)
            elif isChecked then p.accent elif hovering then p.text else p.muted
        use pen = new Pen(color,float32(max 1 (int(Math.Round(Dpi.scaleF 1.4)))))
        pen.StartCap <- Drawing2D.LineCap.Round
        pen.EndCap <- Drawing2D.LineCap.Round
        pen.LineJoin <- Drawing2D.LineJoin.Round
        let s = float32(Dpi.scale 16)
        let x0,y0 = (float32 this.Width-s)/2.0f,(float32 this.Height-s)/2.0f
        let at (fx:float32) (fy:float32) = PointF(x0+s*fx,y0+s*fy)
        // Windows' icon font where there is one, as WinUI's buttons; else drawn by hand.
        let glyph code = UiFace.glyph g code (RectangleF(x0,y0,s,s)) color
        let drawn =
            match icon with
            | RefreshIcon -> glyph 0xE72C
            | CopyIcon -> glyph 0xE8C8
            | SwapIcon -> glyph 0xE8AB
            | CustomIcon draw ->
                draw g (Rectangle(int x0,int y0,int s,int s)) color
                true
            | ReminderIcon | WindowDetailsIcon | UndoIcon | RedoIcon -> false
        if not drawn then
            match icon with
            | CustomIcon _ -> ()
            | ReminderIcon ->
                g.DrawLine(pen,at 0.5f 0.05f,at 0.5f 0.12f)
                g.DrawBezier(pen,at 0.39f 0.89f,at 0.43f 0.99f,at 0.57f 0.99f,at 0.61f 0.89f)
                if isChecked then
                    g.DrawBezier(pen,at 0.1f 0.74f,at 0.29f 0.55f,at 0.09f 0.12f,at 0.5f 0.12f)
                    g.DrawBezier(pen,at 0.5f 0.12f,at 0.91f 0.12f,at 0.71f 0.55f,at 0.9f 0.74f)
                    g.DrawLine(pen,at 0.1f 0.74f,at 0.9f 0.74f)
                else
                    // Leave a gap on either side of the slash at small sizes.
                    g.DrawBezier(pen,at 0.38f 0.14f,at 0.69f 0.03f,at 0.78f 0.28f,at 0.79f 0.53f)
                    g.DrawBezier(pen,at 0.2f 0.4f,at 0.2f 0.56f,at 0.18f 0.64f,at 0.1f 0.74f)
                    g.DrawLine(pen,at 0.1f 0.74f,at 0.54f 0.74f)
                    g.DrawLine(pen,at 0.06f 0.06f,at 0.94f 0.94f)
            | UndoIcon | RedoIcon ->
                let undo = match icon with UndoIcon -> true | _ -> false
                let point x y = at (if undo then x else 1.0f-x) y
                g.DrawLines(pen,[|point 0.36f 0.10f; point 0.10f 0.36f; point 0.36f 0.62f|])
                g.DrawBezier(pen,point 0.10f 0.36f,point 0.63f 0.36f,point 0.90f 0.33f,point 0.90f 0.86f)
            | RefreshIcon ->
                // A near-full clockwise circle, the arrowhead at its open end pointing along it.
                let cx,cy,r = x0+s*0.5f,y0+s*0.5f,s*0.36f
                let start,sweep = 20.0,300.0
                g.DrawArc(pen,cx-r,cy-r,r*2.0f,r*2.0f,float32 start,float32 sweep)
                let theta = (start+sweep)*Math.PI/180.0
                let ex,ey = cx+r*float32(cos theta),cy+r*float32(sin theta)
                let dx,dy = float32(-(sin theta)),float32(cos theta)
                let length = s*0.24f
                let tip = PointF(ex+dx*length*0.35f,ey+dy*length*0.35f)
                let wing side = PointF(tip.X-dx*length-dy*length*0.75f*side,tip.Y-dy*length+dx*length*0.75f*side)
                g.DrawLines(pen,[|wing 1.0f;tip;wing -1.0f|])
            | CopyIcon ->
                use back = SettingsShapes.rounded (RectangleF(x0+s*0.06f,y0+s*0.06f,s*0.56f,s*0.62f)) (s*0.1f)
                use front = SettingsShapes.rounded (RectangleF(x0+s*0.34f,y0+s*0.3f,s*0.58f,s*0.64f)) (s*0.1f)
                g.DrawPath(pen,back)
                use cover = new SolidBrush(if hovering || isChecked then (if isChecked then Color.FromArgb(56,p.accent) else p.hover) else (if isNull this.Parent then p.surface else this.Parent.BackColor))
                g.FillPath(cover,front)
                g.DrawPath(pen,front)
            | WindowDetailsIcon ->
                use frame = SettingsShapes.rounded (RectangleF(x0+s*0.04f,y0+s*0.08f,s*0.92f,s*0.84f)) (s*0.06f)
                g.DrawPath(pen,frame)
                g.DrawLine(pen,at 0.04f 0.28f,at 0.96f 0.28f)
                for y in [0.49f;0.73f] do
                    g.DrawLine(pen,at 0.20f y,at 0.36f y)
                    g.DrawLine(pen,at 0.55f y,at 0.81f y)
            | SwapIcon ->
                // Two arrows passing each other: one right along the top, one left along the bottom.
                // Small heads and a gap between the rows keep it as light as the arrow beside it.
                g.DrawLine(pen,at 0.16f 0.3f,at 0.84f 0.3f)
                g.DrawLines(pen,[|at 0.7f 0.18f;at 0.84f 0.3f;at 0.7f 0.42f|])
                g.DrawLine(pen,at 0.84f 0.7f,at 0.16f 0.7f)
                g.DrawLines(pen,[|at 0.3f 0.58f;at 0.16f 0.7f;at 0.3f 0.82f|])
        if this.Focused && this.ShowFocusCues then SettingsShapes.drawFocusRing g (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius()) (SettingsColors.current())

/// An (i) button that explains something on hover, focus or click.
type SettingsHelpButton(text:string) as this =
    inherit SettingsInfoButton()
    let hover = SettingsHover(this,text)
    do
        this.AccessibleDescription <- text
        this.Click.Add(fun _ -> hover.Show())

/// A chevron beside a heading that folds or opens the panel under it: pointing down while
/// open, right while folded, as the tree list draws its expanders.
type SettingsExpanderButton() as this =
    inherit Button()
    let mutable opened = false
    do
        this.Size <- Size(Dpi.scale 24,Dpi.scale 24)
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.Cursor <- Cursors.Hand
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    /// Whether the panel is open, which way the chevron points.
    member _.Open
        with get() = opened
        and set(value) =
            if opened<>value then
                opened <- value
                this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let color = if this.Focused || this.ClientRectangle.Contains(this.PointToClient(Control.MousePosition)) then p.text else p.muted
        let cx,cy = float32 this.Width/2.0f,float32 this.Height/2.0f
        let em = float32(Dpi.scale 12)
        if not (UiFace.glyph e.Graphics (if opened then 0xE70D else 0xE76C) (RectangleF(cx-em/2.0f,cy-em/2.0f,em,em)) color) then
            let s = float32(Dpi.scale 4)
            use pen = new Pen(color,1.5f)
            let points =
                if opened then [|PointF(cx-s,cy-s/2.0f);PointF(cx,cy+s/2.0f);PointF(cx+s,cy-s/2.0f)|]
                else [|PointF(cx-s/2.0f,cy-s);PointF(cx+s/2.0f,cy);PointF(cx-s/2.0f,cy+s)|]
            e.Graphics.DrawLines(pen,points)
        if this.Focused && this.ShowFocusCues then SettingsShapes.drawFocusRing e.Graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (float32 this.Height/2.0f) p
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); this.Invalidate()

/// A round arrow beside a section heading that resets the section; hovering says what it resets,
/// `help` in more words where its name alone does not. Dimmed while there is nothing to reset.
type SettingsResetButton(text:string, ?help:string) as this =
    inherit Button()
    let mutable offered = true
    let hover = SettingsHover(this,defaultArg help text)
    do
        this.Text <- text
        this.AccessibleName <- text
        help |> Option.iter(fun help -> this.AccessibleDescription <- help)
        this.Size <- Size(Dpi.scale 28,Dpi.scale 28)
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        // With nothing to reset it is not drawn at all: a faint arrow still read as a button that
        // did nothing. It keeps its place, so the heading beside it does not move.
        if offered then
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let hot = this.Focused || this.ClientRectangle.Contains(this.PointToClient(Control.MousePosition))
            let color =
                if not this.Enabled then Color.FromArgb(110,p.muted)
                elif hot then p.text
                else p.muted
            let side = float32(Dpi.scale 16)
            let box = RectangleF((float32 this.Width-side)/2.0f,(float32 this.Height-side)/2.0f,side,side)
            SettingsResetButton.DrawGlyph(e.Graphics,box,color)
            if this.Focused && this.ShowFocusCues then SettingsShapes.drawFocusRing e.Graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius()) (SettingsColors.current())
    static member internal DrawGlyph(g:Graphics,box:RectangleF,color:Color) =
        if not (UiFace.glyph g 0xE777 box color) then
            let radius = Dpi.scaleF 6.5
            let cx,cy = float (box.Left+box.Width/2.f),float (box.Top+box.Height/2.f)
            use pen = new Pen(color,float32(max 1.0 (Dpi.scaleF 1.5)))
            // Most of a circle, open at the top right, where the arrow points back the way it came.
            let start = 300.0
            g.DrawArc(pen,float32(cx-radius),float32(cy-radius),float32(radius*2.0),float32(radius*2.0),float32 start,290.0f)
            let angle = start*Math.PI/180.0
            let x,y = cx+radius*cos angle,cy+radius*sin angle
            let along,across = (sin angle,-(cos angle)),(cos angle,sin angle)
            let length,width = radius*0.75,radius*0.5
            use brush = new SolidBrush(color)
            g.FillPolygon(brush,[|PointF(float32(x+fst along*length),float32(y+snd along*length))
                                  PointF(float32(x+fst across*width),float32(y+snd across*width))
                                  PointF(float32(x-fst across*width),float32(y-snd across*width))|])
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); this.Invalidate()
    override this.OnEnabledChanged(e) = base.OnEnabledChanged(e); this.Invalidate()
    /// Whether there is anything to reset. Not Enabled or Visible: taking away the focused button
    /// just clicked would hand the focus to the next field, which then shows as selected. Not
    /// offered, it shows nothing, says nothing on hover and is left out of the Tab order.
    member this.Offered
        with get() = offered
        and set value =
            if offered<>value then
                offered <- value
                hover.Quiet <- not value
                this.TabStop <- value
                this.Invalidate()
    override this.OnClick(e) = if offered then base.OnClick(e)

type SettingsSearchResults() as this =
    inherit Panel()
    do
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
        this.Padding <- Padding(Dpi.scale 6)
        this.Tag <- "surface"
    override this.OnSizeChanged(e) =
        base.OnSizeChanged(e)
        if this.Width>2 && this.Height>2 then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.overlayRadius())
            let previous = this.Region
            this.Region <- new Region(shape)
            if not (isNull previous) then previous.Dispose()
    override this.OnPaintBackground(e) = e.Graphics.Clear((SettingsColors.current()).surface)
    override this.OnPaint(e) =
        base.OnPaint(e)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.overlayRadius())
        use pen = new Pen((SettingsColors.current()).border)
        e.Graphics.DrawPath(pen,shape)

type SettingsRow() =
    inherit TableLayoutPanel()
    let mutable collapsed = false
    /// Hidden because the setting it depends on makes it meaningless. Unlike Visible, this
    /// does not also read false while the page itself is not shown.
    member this.Collapsed
        with get() = collapsed
        and set(value) =
            collapsed <- value
            this.Visible <- not value
            // The row above may gain or lose its separator.
            if not (isNull this.Parent) then this.Parent.Invalidate(true)
    override this.WndProc(message:byref<Message>) =
        // Disabled HWNDs route cursor handling to their parent. Setting the
        // disabled editor's Cursor alone would therefore have no effect.
        let overDisabledEditor() =
            let point = this.PointToClient(Cursor.Position)
            this.Controls |> Seq.cast<Control>
            |> Seq.exists(fun child -> child.Visible && not child.Enabled && child.Bounds.Contains(point))
        if message.Msg=WindowMessages.WM_SETCURSOR && overDisabledEditor() then
            Cursor.Current <- Cursors.No
            message.Result <- IntPtr(1)
        else base.WndProc(&message)

type SettingsCard() as this =
    inherit TableLayoutPanel()
    do
        this.AutoSize <- true
        this.ColumnCount <- 1
        this.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        this.Padding <- Padding.Empty
        this.Margin <- Padding.Empty
        this.DoubleBuffered <- true

/// The sidebar's page icons, drawn on an 18 x 18 grid, so other places can show the same mark.
module SettingsPageIcons =
    /// Each page's glyph in Windows' icon font, as Windows 11's Settings marks its pages.
    /// None for Gestures: the font's mouse says less than the drawn stroke, which shows what a
    /// gesture is.
    let glyph key =
        match key with
        | GeneralSettings -> Some 0xE9E9 | AppearanceSettings -> Some 0xE790 | HotKeySettings -> Some 0xE765 | MouseGestureSettings -> None
        | ProgramSettings -> Some 0xE8A9 | LayoutSettings -> Some 0xE7C4 | DiagnosticsSettings -> Some 0xE946
    /// The page's icon drawn by hand, in a stroke as fine as the font's beside its glyphs.
    let private drawn (g:Graphics) (key:SettingsViewType) (x:int) (y:int) (foreground:Color) (background:Color) =
        use pen = new Pen(foreground, max 1.0f (float32(Dpi.scaleF (if UiFace.icons.Force().IsSome then 1.0 else 1.2))))
        let state = g.Save()
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.TranslateTransform(float32 x,float32 y)
        g.ScaleTransform(float32(Dpi.currentFactor()),float32(Dpi.currentFactor()))
        match key with
        | GeneralSettings ->
            use fill = new SolidBrush(background)
            for y,x in [4.0f,6.0f;9.0f,12.0f;14.0f,7.0f] do
                g.DrawLine(pen,1.0f,y,17.0f,y)
                g.FillEllipse(fill,x-2.0f,y-2.0f,4.0f,4.0f)
                g.DrawEllipse(pen,x-2.0f,y-2.0f,4.0f,4.0f)
        | AppearanceSettings ->
            g.DrawEllipse(pen,2.0f,2.0f,14.0f,14.0f)
            use fill = new SolidBrush(foreground)
            g.FillPie(fill,2,2,14,14,90,180)
        | HotKeySettings ->
            g.DrawRectangle(pen,1.0f,3.0f,16.0f,12.0f)
            for x in [4.0f;8.0f;12.0f] do g.DrawLine(pen,x,7.0f,x+1.0f,7.0f)
            g.DrawLine(pen,5.0f,11.0f,13.0f,11.0f)
        | ProgramSettings ->
            for x,y in [2,2;11,2;2,11;11,11] do g.DrawRectangle(pen,x,y,5,5)
        // A stroke up and to the right, from the circle where the button goes down.
        | MouseGestureSettings ->
            g.DrawEllipse(pen,2.5f,12.5f,4.0f,4.0f)
            use path = new Drawing2D.GraphicsPath()
            path.AddLine(4.5f,12.0f,4.5f,7.0f)
            path.AddArc(4.5f,3.0f,8.0f,8.0f,180.0f,90.0f)
            path.AddLine(8.5f,3.0f,14.0f,3.0f)
            g.DrawPath(pen,path)
            g.DrawLines(pen,[|PointF(11.5f,0.5f);PointF(14.5f,3.0f);PointF(11.5f,5.5f)|])
        | LayoutSettings ->
            g.DrawRectangle(pen,1,1,12,11)
            g.DrawRectangle(pen,5,6,12,11)
        | _ ->
            g.DrawEllipse(pen,2,2,14,14)
            g.DrawLine(pen,9,8,9,13)
            g.DrawLine(pen,9,5,9,6)
        g.Restore(state)
    /// Draws the icon for a page with its top-left corner at the given point: the glyph at 16px,
    /// the size WinUI's navigation gives its icons, in the middle of the 18px square.
    let draw (g:Graphics) (key:SettingsViewType) (x:int) (y:int) (foreground:Color) (background:Color) =
        let box = RectangleF(float32 x+float32(Dpi.scale 1),float32 y+float32(Dpi.scale 1),float32(Dpi.scale 16),float32(Dpi.scale 16))
        if not (glyph key |> Option.exists(fun code -> UiFace.glyph g code box foreground)) then drawn g key x y foreground background

/// A page's sidebar icon on its own, beside text that names the page.
type SettingsPageIcon(key:SettingsViewType) as this =
    inherit Control()
    do
        this.Size <- Size(Dpi.scale 20,Dpi.scale 20)
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let background = if isNull this.Parent then p.background else this.Parent.BackColor
        e.Graphics.Clear(background)
        SettingsPageIcons.draw e.Graphics key (Dpi.scale 1) (Dpi.scale 1) p.text background

type SettingsNavigationButton(key:SettingsViewType) as this =
    inherit Button()
    let mutable hovering = false
    do
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering<-true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering<-false; this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let sidebar = if isNull this.Parent then p.background else this.Parent.BackColor
        e.Graphics.Clear(sidebar)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let selected = string this.Tag="nav-active"
        let highContrast = SystemInformation.HighContrast
        // The open page has the selection fill; hovering shows the hover colour, a shade lighter,
        // so the two stay apart without an accent bar that could be taken for Windows' own.
        let fill = if selected then Some p.selection elif hovering then Some p.hover else None
        fill |> Option.iter(fun color ->
            use path = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32(this.Width-1),float32(this.Height-1))) (SettingsShapes.controlRadius())
            use brush = new SolidBrush(color)
            e.Graphics.FillPath(brush,path))
        let foreground = if not this.Enabled then p.disabledText elif selected && highContrast then SystemColors.HighlightText else p.text
        let background = fill |> Option.defaultValue sidebar
        SettingsPageIcons.draw e.Graphics key (Dpi.scale 12) ((this.Height-Dpi.scale 18)/2) foreground background
        TextRenderer.DrawText(e.Graphics,this.Text,this.Font,
            Rectangle(Dpi.scale 40,0,this.Width-Dpi.scale 48,this.Height),foreground,
            TextFormatFlags.NoPrefix ||| TextFormatFlags.Left ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)
        if this.Focused && this.ShowFocusCues then
            SettingsShapes.drawFocusRing e.Graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius()) p

/// A label that wraps at spaces and trims with an ellipsis only what cannot wrap, such as a long
/// path; it shows the full text on hover only when trimmed.
type SettingsEllipsisLabel() as this =
    inherit Label()
    // Owned by the label, so its window closes with the page instead of outliving it.
    let tip = new ToolTip(AutoPopDelay=30000,InitialDelay=400,ReshowDelay=100,ShowAlways=true)
    do
        this.UseMnemonic <- false
        this.SetStyle(ControlStyles.ResizeRedraw,true)
        this.Disposed.Add(fun _ -> tip.Dispose())
    member val SingleLine = false with get,set
    member private this.textFlags =
        TextFormatFlags.NoPrefix ||| (if this.SingleLine then TextFormatFlags.SingleLine else TextFormatFlags.WordBreak)
    member private this.isTrimmed =
        let size = TextRenderer.MeasureText(this.Text,this.Font,Size(this.ClientSize.Width,Int32.MaxValue),
                       this.textFlags)
        size.Width > this.ClientSize.Width || size.Height > this.ClientSize.Height
    override this.OnMouseEnter(e) =
        base.OnMouseEnter(e)
        tip.SetToolTip(this,(if this.isTrimmed then this.Text else ""))
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        tip.SetToolTip(this,"")
    override this.OnPaint(e) =
        let ink = if this.Enabled then this.ForeColor else (SettingsColors.current()).disabledText
        TextRenderer.DrawText(e.Graphics,this.Text,this.Font,this.ClientRectangle,ink,
            this.textFlags ||| TextFormatFlags.EndEllipsis)

type SettingsRadio() as this =
    inherit RadioButton()
    let mutable hot = false
    let textOffset() = Dpi.scale 22
    do this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.ResizeRedraw,true)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hot <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hot <- false; this.Invalidate()
    member val TrailingSpace = 0 with get,set
    member this.Highlighted = hot && this.Enabled && SystemInformation.HighContrast
    override this.GetPreferredSize(_) =
        let label = TextRenderer.MeasureText(this.Text,this.Font,Size.Empty,TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix)
        Size(textOffset()+label.Width+this.TrailingSpace,max (Dpi.scale 22) (label.Height+Dpi.scale 2))
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(this.BackColor)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let hovered = hot && this.Enabled
        let contrast = this.Highlighted
        if hovered then
            use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
            use fill = new SolidBrush(if contrast then SystemColors.Highlight else p.hover)
            g.FillPath(fill,shape)
        let size = Dpi.scale 15
        let disk = RectangleF(1.0f,float32 (this.Height-size)/2.0f,float32 size,float32 size)
        let color =
            if contrast then SystemColors.HighlightText
            elif not this.Enabled then p.disabledText
            elif this.Checked || hovered then p.accent
            else p.muted
        use rim = new Pen(color,float32(Dpi.scaleF 1.25))
        g.DrawEllipse(rim,disk)
        if this.Checked then
            let inset = disk.Width/4.0f
            use fill = new SolidBrush(color)
            g.FillEllipse(fill,RectangleF.Inflate(disk,-inset,-inset))
        let label = Rectangle(textOffset(),0,max 0 (this.Width-textOffset()-this.TrailingSpace),this.Height)
        let ink = if contrast then SystemColors.HighlightText elif this.Enabled then p.text else p.disabledText
        TextRenderer.DrawText(g,this.Text,this.Font,label,ink,TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)
        if this.Focused && this.ShowFocusCues then ControlPaint.DrawFocusRectangle(g,label,ink,this.BackColor)

type SettingsToggle() as this =
    inherit CheckBox()
    let mutable hovering = false
    /// Where the knob is, from 0 off to 1 on. A click slides it there over WinUI's 167 ms.
    let mutable position = 0.0f
    let mutable start = 0.0f
    let clock = Diagnostics.Stopwatch()
    let timer = new Timer(Interval=10)
    do
        this.AutoSize <- false
        this.Size <- Size(Dpi.scale 42,Dpi.scale 28)
        this.Text <- ""
        this.FlatStyle <- FlatStyle.Flat
        this.Appearance <- Appearance.Button
        this.FlatAppearance.BorderSize <- 0
        this.AccessibleRole <- AccessibleRole.CheckButton
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        timer.Tick.Add(fun _ ->
            let target = if this.Checked then 1.0f else 0.0f
            let t = min 1.0 (clock.Elapsed.TotalMilliseconds/167.0)
            position <- if t>=1.0 then target else start+(target-start)*float32(1.0-Math.Pow(1.0-t,3.0))
            if t>=1.0 then timer.Stop()
            this.Invalidate())
    /// Where the knob is drawn: 0 off, 1 on, between while it slides.
    member _.KnobPosition = position
    member val KeepColorsWhenDisabled = false with get,set
    override this.OnCheckedChanged(e) =
        base.OnCheckedChanged(e)
        // A switch not on screen yet, or with animations off in Windows, is drawn in place at once.
        if SystemInformation.UIEffectsEnabled && this.IsHandleCreated && this.Visible then
            start <- position
            clock.Restart()
            timer.Start()
        else
            timer.Stop()
            position <- if this.Checked then 1.0f else 0.0f
        this.Invalidate()
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; this.Invalidate()
    override this.OnPaint(e) =
        e.Graphics.Clear(this.BackColor)
        let track = RectangleF(float32(Dpi.scale 1),float32((this.Height-Dpi.scale 20)/2),float32(this.Width-Dpi.scale 2),float32(Dpi.scale 20))
        SettingsShapes.drawSwitch e.Graphics track position hovering (this.Enabled || this.KeepColorsWhenDisabled) (SettingsColors.current())
        if this.Focused && this.ShowFocusCues then
            let ring = RectangleF.Inflate(track,float32(Dpi.scale 1),float32(Dpi.scale 3))
            SettingsShapes.drawFocusRing e.Graphics ring (ring.Height/2.0f) (SettingsColors.current())
    override this.Dispose(disposing) =
        if disposing then timer.Dispose()
        base.Dispose(disposing)

type SettingsThemeTile(mode:string) as this =
    inherit RadioButton()
    do
        this.AutoSize <- false
        this.Appearance <- Appearance.Button
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.Dock <- DockStyle.Fill
        this.Height <- Dpi.scale 92
        this.Margin <- Padding(Dpi.scale 4,0,Dpi.scale 4,0)
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    override this.OnCheckedChanged(e) = base.OnCheckedChanged(e); this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(this.BackColor)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let bounds = RectangleF(2.0f,2.0f,float32(this.Width-5),float32(this.Height-Dpi.scale 34))
        if bounds.Width>0.0f && bounds.Height>0.0f then
            use shape = SettingsShapes.rounded bounds (SettingsShapes.overlayRadius())
            let drawMini dark =
                let mini value = float32(Dpi.scale value) * bounds.Height / float32(Dpi.scale 124)
                let colors = if dark then Theme.dark else Theme.light
                let background = if dark then Color.FromRGB(0x373737) else Color.FromRGB(0xE4E4E4)
                use bg = new SolidBrush(background)
                e.Graphics.FillRectangle(bg,bounds)
                let left = bounds.Left + bounds.Width*0.09f
                let top = bounds.Top + bounds.Height*0.34f
                let width = bounds.Width*0.82f
                let height = bounds.Height*0.8f
                use window = SettingsShapes.rounded (RectangleF(left,top,width,height)) (SettingsShapes.controlRadius())
                use body = new SolidBrush(if dark then Color.FromRGB(0x242424) else Color.White)
                e.Graphics.FillPath(body,window)
                let tabY = top + mini 8
                let tabWidth = (width-float32(Dpi.scale 14))/3.0f
                for i in 0..2 do
                    use brush = new SolidBrush(if i=0 then colors.tabActiveBgColor elif i=1 then colors.tabHighlightBgColor else colors.tabNormalBgColor)
                    let x = left + float32(Dpi.scale 7) + float32 i*tabWidth
                    use tab = SettingsShapes.rounded (RectangleF(x,tabY,tabWidth-1.0f,mini 16)) (mini 3)
                    e.Graphics.FillPath(brush,tab)
                    use text = new Pen(colors.tabTextColor,2.0f)
                    e.Graphics.DrawLine(text,x+5.0f,tabY+mini 8,x+tabWidth-6.0f,tabY+mini 8)
                use line = new Pen((if dark then Color.FromRGB(0x555555) else Color.FromRGB(0xD7D7D7)),mini 4)
                for i in 0..2 do
                    let y = top + mini (36+i*14)
                    e.Graphics.DrawLine(line,left+float32(Dpi.scale 12),y,left+width*(if i=1 then 0.64f else 0.82f),y)
            let state = e.Graphics.Save()
            e.Graphics.SetClip(shape)
            if mode="system" then
                let halves = e.Graphics.Save()
                e.Graphics.SetClip(RectangleF(bounds.Left,bounds.Top,bounds.Width/2.0f,bounds.Height),Drawing2D.CombineMode.Intersect)
                drawMini false
                e.Graphics.Restore(halves)
                e.Graphics.SetClip(RectangleF(bounds.Left+bounds.Width/2.0f,bounds.Top,bounds.Width/2.0f,bounds.Height),Drawing2D.CombineMode.Intersect)
                drawMini true
            else drawMini (mode="dark")
            e.Graphics.Restore(state)
            if this.Checked then
                let stroke = min 3.0f (max 2.5f (float32(Dpi.scaleF 2.2)))
                if not SystemInformation.HighContrast then
                    let innerInset = stroke/2.0f + 0.5f
                    let innerBounds = RectangleF.Inflate(bounds,-innerInset,-innerInset)
                    if innerBounds.Width>0.0f && innerBounds.Height>0.0f then
                        use innerShape = SettingsShapes.rounded innerBounds (max 1.0f (SettingsShapes.overlayRadius()-innerInset))
                        let rimColor = if ThemeService.currentIsDark() then Color.FromArgb(72,0,0,0) else Color.FromArgb(80,255,255,255)
                        use rim = new Pen(rimColor,1.0f)
                        e.Graphics.DrawPath(rim,innerShape)
                use border = new Pen(p.accent,stroke)
                e.Graphics.DrawPath(border,shape)
            else
                use border = new Pen(p.border,1.0f)
                e.Graphics.DrawPath(border,shape)
            let label = Rectangle(0,this.Height-Dpi.scale 28,this.Width,Dpi.scale 26)
            TextRenderer.DrawText(e.Graphics,this.Text,this.Font,label,(if this.Checked && this.Enabled then p.text else p.muted),
                TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)
            if this.Focused && this.ShowFocusCues then
                SettingsShapes.drawFocusRing e.Graphics (RectangleF(float32 label.X,float32 label.Y,float32 label.Width,float32 label.Height)) (SettingsShapes.controlRadius()) p
/// A themed overlay-style scrollbar like Windows 11: a thin rounded line that widens into
/// a pill on a faint track while pointed at, dragged or focused. The whole control width
/// stays clickable.
type SettingsScrollBar(orientation:Orientation) as this =
    inherit Control()
    let horizontal = orientation=Orientation.Horizontal
    let along (pt:Point) = if horizontal then pt.X else pt.Y
    let breadth() = if horizontal then this.Height else this.Width
    let positionChanged = Event<int>()
    let mutable position = 0
    let mutable maximum = 0
    let mutable viewport = 1
    let mutable dragOffset = None
    let mutable hovering = false
    /// 0 = thin line, 1 = fully widened.
    let mutable expansion = 0.0f
    /// Stays widened briefly after the pointer leaves, as the system scrollbar does.
    let mutable collapseAt = DateTime.MinValue
    let animation = new Timer(Interval=15)
    let margin() = Dpi.scale 3
    let trackLength() = max 1 ((if horizontal then this.Width else this.Height)-margin()*2)
    do
        if horizontal then this.Height <- Dpi.scale 14 else this.Width <- Dpi.scale 14
        this.TabStop <- true
        this.AccessibleRole <- AccessibleRole.ScrollBar
        this.AccessibleName <- tr Strings.SettingsWindow.pageScroll
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        animation.Tick.Add(fun _ ->
            let active = hovering || dragOffset.IsSome || this.keyboardFocused || DateTime.Now<collapseAt
            let target = if active then 1.0f else 0.0f
            let next = if target>expansion then min target (expansion+0.2f) else max target (expansion-0.12f)
            if next<>expansion then
                expansion <- next
                this.Invalidate()
            // Input events restart the timer; only a pending collapse needs it to keep running.
            elif DateTime.Now>=collapseAt then animation.Stop())
        this.Disposed.Add(fun _ -> animation.Dispose())
    new() = new SettingsScrollBar(Orientation.Vertical)
    /// Painting and hit testing share the same interval along the track.
    member private this.thumb =
        let track = trackLength()
        let length = max (Dpi.scale 32) (track * viewport / max 1 (viewport+maximum)) |> min track
        let start = margin() + (if maximum=0 then 0 else int (int64 position * int64 (track-length) / int64 maximum))
        start,length
    member private this.animate() = if not animation.Enabled then animation.Start()
    member private this.keyboardFocused = this.Focused && this.ShowFocusCues
    member this.configure(maxValue,viewSize,value) =
        maximum <- max 0 maxValue
        viewport <- max 1 viewSize
        position <- max 0 (min maximum value)
        this.Visible <- maximum > 0
        this.Invalidate()
    member this.changed = positionChanged.Publish
    override this.OnPaintBackground(e) =
        e.Graphics.Clear(if isNull this.Parent then (SettingsColors.current()).background else this.Parent.BackColor)
    member private this.setPosition value =
        let value = max 0 (min maximum value)
        if value<>position then position<-value; positionChanged.Trigger(value); this.Invalidate()
    override this.OnPaint(e) =
        let g = e.Graphics
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let p = SettingsColors.current()
        let highContrast = SystemInformation.HighContrast
        let t = if highContrast then 1.0f else expansion
        let thin,wide = float32(Dpi.scale 2),float32(Dpi.scale 6)
        let thickness = thin+(wide-thin)*t
        let edge = float32(breadth()-margin())-thickness
        let bounds start length =
            if horizontal then RectangleF(float32 start,edge,float32 length,thickness)
            else RectangleF(edge,float32 start,thickness,float32 length)
        if t>0.0f && not highContrast then
            let alpha = int(255.0f*t)
            use track = new SolidBrush(Color.FromArgb(alpha,p.hover))
            let trackRect = bounds (margin()) (trackLength())
            use path = SettingsShapes.rounded trackRect (thickness/2.0f)
            g.FillPath(track,path)
        let start,length = this.thumb
        let color =
            if highContrast then SystemColors.WindowText
            else
                // Blend from the muted line colour towards the text colour as it widens or is dragged.
                let amount = if dragOffset.IsSome then 0.6f else t*0.35f
                let mix (a:int) (b:int) = a+int(float32(b-a)*amount)
                Color.FromArgb(mix (int p.muted.R) (int p.text.R),mix (int p.muted.G) (int p.text.G),mix (int p.muted.B) (int p.text.B))
        use brush = new SolidBrush(color)
        use path = SettingsShapes.rounded (bounds start length) (thickness/2.0f)
        g.FillPath(brush,path)
    override this.OnMouseEnter(e) =
        base.OnMouseEnter(e)
        hovering <- true
        this.animate()
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        hovering <- false
        collapseAt <- DateTime.Now.AddMilliseconds(600.0)
        this.animate()
    override this.OnGotFocus(e) = base.OnGotFocus(e); this.animate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); this.animate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            this.Focus() |> ignore
            let start,length = this.thumb
            let point = along e.Location
            if point>=start && point<start+length then dragOffset<-Some(point-start)
            else this.setPosition(position+(if point<start then -viewport else viewport))
            this.Capture <- true
            this.Invalidate()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        match dragOffset with
        | Some offset -> this.setPosition(int (int64 (along e.Location-margin()-offset) * int64 maximum / int64 (max 1 (trackLength()-snd this.thumb))))
        | None -> ()
    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        dragOffset<-None
        this.Capture<-false
        collapseAt <- DateTime.Now.AddMilliseconds(600.0)
        this.animate()
    override this.IsInputKey(key) =
        match key &&& Keys.KeyCode with
        | Keys.Left | Keys.Right when horizontal -> true
        | Keys.Up | Keys.Down when not horizontal -> true
        | Keys.PageUp | Keys.PageDown | Keys.Home | Keys.End -> true
        | _ -> base.IsInputKey(key)
    member val LineStep = 0 with get,set
    override this.OnKeyDown(e) =
        let line = if this.LineStep>0 then this.LineStep else Dpi.scale 32
        match e.KeyCode with
        | Keys.Left when horizontal -> this.setPosition(position-line)
        | Keys.Right when horizontal -> this.setPosition(position+line)
        | Keys.Up when not horizontal -> this.setPosition(position-line)
        | Keys.Down when not horizontal -> this.setPosition(position+line)
        | Keys.PageUp -> this.setPosition(position-viewport)
        | Keys.PageDown -> this.setPosition(position+viewport)
        | Keys.Home -> this.setPosition(0)
        | Keys.End -> this.setPosition(maximum)
        | _ -> base.OnKeyDown(e)

/// Paint the entire list in one buffered pass. Native owner-draw selection messages
/// otherwise paint rows directly to the screen between background erases.
type SettingsChoiceList(?columns:int) =
    inherit ListBox()
    let columns = max 1 (defaultArg columns 1)
    let scrolled = Event<EventArgs>()
    let mutable adding = false
    let wheel = Event<int>()
    do
        base.MultiColumn <- columns>1
        base.SetStyle(ControlStyles.UserPaint ||| ControlStyles.AllPaintingInWmPaint |||
                      ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.ResizeRedraw,true)
    override _.OnSelectedIndexChanged(e) =
        base.OnSelectedIndexChanged(e)
        scrolled.Trigger(EventArgs.Empty)
    /// BeginUpdate defers painting, but the frame would still resize on every LB_ADDSTRING.
    member internal this.AddResults(items:obj[]) =
        adding <- true
        try this.Items.AddRange(items)
        finally
            adding <- false
            scrolled.Trigger(EventArgs.Empty)
    /// Use spare width on a short display before making the list scroll.
    static member FitColumns(preferred,count,room:Size,cell:Size) =
        let rows = max 1 (room.Height/cell.Height)
        let needed = (count+rows-1)/rows
        let fit = max 1 (room.Width/cell.Width)
        min (min fit count) (max preferred needed)
    member _.Columns = columns
    member this.Rows = (this.Items.Count+columns-1)/columns
    /// The first shown row or the rows themselves may have changed.
    member _.Scrolled = scrolled.Publish
    /// A wheel turned over the rows, its signed delta, for the frame that scrolls them.
    member _.Wheel = wheel.Publish
    member val IsHeading : int -> bool = (fun _ -> false) with get,set
    override _.CreateParams =
        let cp = base.CreateParams
        // WinForms adds a horizontal bar to every multi-column list. Even
        // before it scrolls, it takes a row away and pushes items off-screen.
        if base.MultiColumn then cp.Style <- cp.Style &&& ~~~WindowsStyles.WS_HSCROLL
        cp
    override this.OnPaint(e) =
        e.Graphics.Clear(this.BackColor)
        if this.Items.Count>0 then
            let first = max 0 this.TopIndex
            let last =
                if this.MultiColumn then this.Items.Count-1
                else min (this.Items.Count-1) (first+this.ClientSize.Height/max 1 this.ItemHeight)
            for index in first..last do
                let bounds = this.GetItemRectangle(index)
                if e.ClipRectangle.IntersectsWith(bounds) then
                    let state = if index=this.SelectedIndex then DrawItemState.Selected else DrawItemState.None
                    this.OnDrawItem(new DrawItemEventArgs(e.Graphics,this.Font,bounds,index,state,this.ForeColor,this.BackColor))
    override this.WndProc(message:byref<Message>) =
        if message.Msg=0x202B then // OCM_DRAWITEM: defer native row paints to WM_PAINT.
            this.Invalidate()
            message.Result <- IntPtr(1)
        elif (message.Msg=0x201 || message.Msg=0x203) &&
             this.IsHeading(this.IndexFromPoint(Point(message.LParam.ToInt32()))) then
            message.Result <- IntPtr.Zero
        elif message.Msg=0x20A then // WM_MOUSEWHEEL: the frame scrolls, by pixels.
            wheel.Trigger(int (int16 ((message.WParam.ToInt64() >>> 16) &&& 0xFFFFL)))
        else
            base.WndProc(&message)
            match message.Msg with
            | 0x115 | 0x20A -> // WM_VSCROLL, WM_MOUSEWHEEL
                this.Invalidate()
                scrolled.Trigger(EventArgs.Empty)
            | 0x180 | 0x181 -> // LB_ADDSTRING, LB_INSERTSTRING
                if not adding then scrolled.Trigger(EventArgs.Empty)
            | 0x182 | 0x184 | 0x197 -> // LB_DELETESTRING, LB_RESETCONTENT, LB_SETTOPINDEX
                scrolled.Trigger(EventArgs.Empty)
            | _ -> ()

/// Shows a list with the settings scrollbar instead of the system one, scrolling smoothly as
/// settings pages do: the list is as tall as all its rows, so it never scrolls itself, and moves
/// inside the frame by pixels, eased for the wheel. The settings bar sits in a thin room kept at
/// the right whether the rows overflow or not, so filtering the rows never moves them sideways.
type SettingsListFrame(list:SettingsChoiceList) as this =
    inherit Panel()
    let bar = new SettingsScrollBar(TabStop=false)
    let mutable offset = 0
    let rowsHeight() = list.Rows*list.ItemHeight
    // Native list boxes fill each column from the top. Fit all columns side by
    // side, even after filtering, and let the frame handle vertical overflow.
    let listHeight() = max (if list.MultiColumn then list.ItemHeight else this.ClientSize.Height) (rowsHeight())
    let maximum() = max 0 (rowsHeight()-this.ClientSize.Height)
    let clamp value = max 0 (min (maximum()) value)
    let apply value =
        offset <- clamp value
        if list.Top<> -offset then list.Top <- -offset
        bar.configure(maximum(),this.ClientSize.Height,offset)
        bar.Visible <- maximum()>0
    let smooth = new SmoothScroller((fun () -> offset),clamp,apply)
    /// The rows take the whole width, so their highlight keeps the same margin on both sides, and
    /// the thin bar lies over their right edge only while they scroll, as Windows 11's does: the
    /// width never changes, so narrowing a search never moves the rows sideways.
    let content() = max 1 this.ClientSize.Width
    let arrange() =
        let size = this.ClientSize
        let content = content()
        if list.MultiColumn then list.ColumnWidth <- max 1 (content/list.Columns)
        list.Bounds <- Rectangle(0,-(clamp offset),content,listHeight())
        // Whatever the list's own scrollbar takes is added back, outside the frame.
        let native = list.Width-list.ClientSize.Width
        if native>0 then list.Width <- content+native
        bar.Bounds <- Rectangle(size.Width-bar.Width,0,bar.Width,size.Height)
        apply offset
    /// Brings the selected row into view, as a list that scrolls itself would for the keys.
    let reveal() =
        let index = list.SelectedIndex
        if index>=0 then
            let top = (if list.MultiColumn then index % max 1 list.Rows else index)*list.ItemHeight
            if top<offset then smooth.jump top
            elif top+list.ItemHeight>offset+this.ClientSize.Height then smooth.jump(top+list.ItemHeight-this.ClientSize.Height)
    let sync() = if list.Height<>listHeight() then arrange() else apply offset
    do
        // Resizing the list briefly exposes its native scrollbar before the custom
        // bar repaints. Present both child HWNDs together, including during filtering.
        this.HandleCreated.Add(fun _ ->
            let style = WinUserApi.GetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE)
            WinUserApi.SetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE,
                IntPtr(style.ToInt64() ||| int64 WindowsExtendedStyles.WS_EX_COMPOSITED)) |> ignore)
        this.BackColor <- list.BackColor
        list.Dock <- DockStyle.None
        bar.Width <- Dpi.scale 10
        this.Controls.Add(list)
        this.Controls.Add(bar)
        bar.BringToFront()
        list.BackColorChanged.Add(fun _ -> this.BackColor <- list.BackColor; bar.Invalidate())
        list.Scrolled.Add(fun _ ->
            if not this.IsDisposed then
                // A change in the number of rows changes the list's height; the list's own
                // scrollbar, should it come, goes outside the frame again.
                if list.ClientSize.Width<>content() then arrange() else sync()
                reveal())
        list.Wheel.Add(fun delta -> smooth.by(SmoothScroller.wheelStep delta this.ClientSize.Height))
        bar.changed.Add(fun value -> smooth.jump value)
        this.Resize.Add(fun _ -> arrange())
        this.Disposed.Add(fun _ -> (smooth :> IDisposable).Dispose())
    member _.List = list
    /// The width of the scrollbar over the rows' right edge: lists leave that much past their
    /// longest label, so the bar never covers text.
    member _.BarWidth = bar.Width
    override this.OnGotFocus(e) = base.OnGotFocus(e); list.Focus() |> ignore
    override this.OnMouseWheel(e) =
        base.OnMouseWheel(e)
        smooth.by(SmoothScroller.wheelStep e.Delta this.ClientSize.Height)

/// A menu-style popup keeps the settings window active when dismissed outside.
type SettingsChoicePopup() as this =
    inherit ToolStripDropDown()
    let mutable shadow : SettingsPopupShadow option = None
    /// The band it unfolds from, the chosen row's, while it opens over its box as WinUI's lists do.
    let mutable unfold : (int * int) option = None
    let clock = Diagnostics.Stopwatch()
    let timer = new Timer(Interval=15)
    let showShadow (popup:ToolStripDropDown) =
        if not SystemInformation.HighContrast then
            if shadow.IsNone then shadow <- Some(new SettingsPopupShadow(popup))
            shadow |> Option.iter(fun halo -> halo.Show())
    do
        // DoubleBuffered covers this ToolStrip only; the hosted frame/list have
        // their own HWNDs. Composite the entire subtree before it becomes visible.
        // Use HandleCreated because the base constructor reads CreateParams
        // before F#'s instance initialization has completed.
        this.HandleCreated.Add(fun _ ->
            let style = WinUserApi.GetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE)
            WinUserApi.SetWindowLong(this.Handle,WindowLongFieldOffset.GWL_EXSTYLE,
                IntPtr(style.ToInt64() ||| int64 WindowsExtendedStyles.WS_EX_COMPOSITED)) |> ignore)
        this.DoubleBuffered <- true
        this.BackColor <- (SettingsColors.current()).hover
        this.AutoClose <- true
        this.AutoSize <- false
        this.Padding <- Padding(Dpi.scale 6)
        this.DropShadowEnabled <- false
        // Unfolding, it grows from the chosen row to its whole height, eased out; the shadow comes
        // once it is open, as a shadow the full size around a list still opening stood apart from it.
        this.Opened.Add(fun _ ->
            if unfold.IsSome then
                clock.Restart()
                timer.Start()
            else showShadow this)
        timer.Tick.Add(fun _ ->
            match unfold with
            | Some(top,bottom) when not this.IsDisposed ->
                let t = min 1.0 (float clock.ElapsedMilliseconds/170.0)
                let eased = 1.0-(1.0-t)*(1.0-t)*(1.0-t)
                let along (a:int) (b:int) = a+int(Math.Round(float(b-a)*eased))
                if t<1.0 then this.ClipTo(along top 0,along bottom this.Height)
                else
                    timer.Stop()
                    unfold <- None
                    this.ClipTo(0,this.Height)
                    showShadow this
            | _ -> timer.Stop())
        this.Closed.Add(fun _ ->
            timer.Stop()
            shadow |> Option.iter(fun halo -> halo.Hide()))
        this.Disposed.Add(fun _ ->
            timer.Dispose()
            shadow |> Option.iter(fun halo -> (halo :> IDisposable).Dispose())
            shadow <- None)
    /// Shows only the band from top to bottom, with the popup's rounded corners; the whole of it
    /// takes Windows' own corners again where it draws them.
    member this.ClipTo(top:int,bottom:int) =
        let old = this.Region
        if top<=0 && bottom>=this.Height && SystemCorners.supported.Value then
            this.Region <- null
            SystemCorners.round this.Handle this.outlineColor |> ignore
        else
            use shape = SettingsShapes.rounded (RectangleF(0.0f,float32 top,float32 this.Width,float32(max 1 (bottom-top)))) (SettingsShapes.overlayRadius())
            this.Region <- new Region(shape)
        if not(isNull old) then old.Dispose()
    /// Opens unfolding from the band of the chosen row, in its own coordinates, when Windows
    /// animates its controls; at once otherwise.
    member this.UnfoldFrom(top:int,bottom:int) =
        if SystemInformation.UIEffectsEnabled && not SystemInformation.HighContrast then
            unfold <- Some(top,bottom)
            this.ClipTo(top,bottom)
    member _.Unfolding = unfold
    /// Its outline when it opens from a field outlined in a colour of its own, as on the palette.
    member val Outline = Color.Empty with get,set
    member private this.outlineColor = if (this.Outline:Color).IsEmpty then (SettingsColors.current()).border else this.Outline
    override this.OnOpened(e) =
        // Its outline may have changed since it was last shown.
        SystemCorners.round this.Handle this.outlineColor |> ignore
        // Finish the first themed paint before returning to other UI work.
        this.Refresh()
        base.OnOpened(e)
    override this.OnSizeChanged(e) =
        base.OnSizeChanged(e)
        if this.Width>0 && this.Height>0 && not (SystemCorners.round this.Handle this.outlineColor) then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.overlayRadius())
            let old = this.Region
            this.Region <- new Region(shape)
            if not(isNull old) then old.Dispose()
    override this.OnPaintBackground(e) =
        e.Graphics.Clear(this.BackColor)
    override this.OnPaint(e) =
        // ToolStripDropDown's renderer draws a light system border by default.
        e.Graphics.Clear(this.BackColor)
        // Windows 11 outlines it with its own rounded corners.
        if not SystemCorners.supported.Value then
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.overlayRadius())
            use pen = new Pen(this.outlineColor)
            e.Graphics.DrawPath(pen,shape)

module SettingsPopupLifetime =
    /// A hidden combo can open from a drawn button, such as the + on a particular rule.
    let toggleOn (owner:Control) (anchor:Rectangle option) popup =
        PopupToggle.bind popup (fun hwnd point ->
            if owner.IsDisposed then false else
            match anchor with
            | None -> owner.IsHandleCreated && hwnd=owner.Handle && owner.ClientRectangle.Contains(point.Point)
            | Some box ->
                let target = Control.FromHandle(hwnd)
                not (isNull target) && target.FindForm()=owner.FindForm() && box.Contains(target.PointToScreen(point.Point)))

    /// Transient menus retire on the next UI turn, after ToolStrip completes closing.
    /// Persistent pickers remain owned by their editor and are reused.
    let own (owner:Control) (popup:ToolStripDropDown) transient =
        let ownerDisposed = EventHandler(fun _ _ -> popup.Dispose())
        owner.Disposed.AddHandler(ownerDisposed)
        popup.Disposed.Add(fun _ -> owner.Disposed.RemoveHandler(ownerDisposed))
        if transient then
            popup.Closed.Add(fun _ ->
                let timer = new Timer(Interval=1)
                timer.Tick.Add(fun _ ->
                    timer.Stop()
                    timer.Dispose()
                    if not popup.IsDisposed then popup.Dispose())
                timer.Start())

/// A search result's highlight: two blinks, then a fade, so the eye is drawn to the row rather
/// than left with a steady tint. Shared by setting rows and by the controls that draw their own.
module SettingsFlash =
    let hold,fade = 900.0,600.0
    /// Highlight strength, 1 or 0 through the blinks and then from 1 down to 0, after the given
    /// milliseconds.
    let strength (elapsed:float) =
        if elapsed <= hold then (if elapsed>350.0 && elapsed<550.0 then 0.0 else 1.0)
        else max 0.0 (1.0-(elapsed-hold)/fade)

[<RequireQualifiedAccess>]
type private ChoiceRow =
    | GroupHeading of string
    | Choice of int
    | Spacer

/// Native multi-column lists use one height for every column. Start each
/// group under its heading and leave unused cells at the foot of a column.
module private ChoiceGrid =
    let pack columns (groups:(string * int list) list) =
        let count = groups |> List.sumBy(fun (_,items) -> items.Length+1)
        let target = max 2 ((count+columns-1)/columns)
        // Only large libraries need continuation headings.
        let blocks =
            [ for title,items in groups do
                  for part in List.chunkBySize (target-1) items do
                      yield [|yield ChoiceRow.GroupHeading title
                              for item in part do yield ChoiceRow.Choice item|] ]
        let rec arrange height =
            let cells = ResizeArray<ChoiceRow>()
            let pad n = for _ in 1..n do cells.Add ChoiceRow.Spacer
            for block in blocks do
                let left = height-cells.Count%height
                if block.Length>left then pad left
                cells.AddRange block
            if cells.Count>columns*height then arrange (height+1)
            else
                let used = (cells.Count+height-1)/height
                pad (height*used-cells.Count)
                used,height,cells.ToArray()
        arrange target

    /// Prefer the usual column count and keep the preview above the trigger visible.
    let fit preferred maxColumns available rowHeight minimum groups =
        let layouts =
            seq { for n in min preferred maxColumns..maxColumns -> pack n groups }
            |> Seq.cache
        let columns,rows,cells =
            layouts |> Seq.tryFind(fun (_,rows,_) -> rows*rowHeight<=available)
            |> Option.defaultWith(fun () -> layouts |> Seq.minBy(fun (_,rows,_) -> rows))
        columns,max minimum (min rowHeight (available/rows)),cells

type SettingsMultiPick = {
    count: int
    hint: string
    confirm: unit -> Button
    pick: int list -> unit }

type SettingsCombo(items:string[]) as this =
    inherit Button()
    /// A copy, so SetItemText changes this control's labels only.
    let mutable items = Array.copy items
    let changed = Event<EventArgs>()
    /// A choice taken from the list, the one already chosen included.
    let chosen = Event<int>()
    let preview = Event<int option>()
    /// A search result's accent highlight, 1 to 0; see Flash.
    let mutable flash = 0.0
    let flashClock = Diagnostics.Stopwatch()
    let flashTimer = new Timer(Interval=16)
    let mutable selected = -1
    let mutable hovering = false
    let mutable popup : SettingsChoicePopup option = None
    let mutable pickedWithMouse = false
    let mutable itemColors : Color array = [||]
    let mutable itemImages : Image array = [||]
    /// When set, the closed control shows a globe and this short label instead of the full choice.
    let mutable compactLabel : (unit -> string) option = None
    let iconSpace withDots =
        if this.ItemGlyph.IsSome then Dpi.scale this.ItemGlyphWidth+Dpi.scale 8
        elif itemImages.Length>0 then Dpi.scale 24
        elif itemColors.Length>0 || withDots then Dpi.scale 22
        else 0
    let drawDot (graphics:Graphics) (bounds:Rectangle) index foreground =
        if index>=0 && this.ItemGlyph.IsSome then
            let size : Size = this.ItemGlyphSize
            this.ItemGlyph.Value index graphics (Rectangle(Point(bounds.Left+Dpi.scale 12,bounds.Top+(bounds.Height-size.Height)/2),size)) foreground
            iconSpace false
        elif index>=0 && index<itemImages.Length && not(isNull itemImages.[index]) then
            let size = Dpi.scale 16
            graphics.DrawImage(itemImages.[index],Rectangle(bounds.Left+Dpi.scale 12,bounds.Top+(bounds.Height-size)/2,size,size))
            Dpi.scale 24
        elif index>=0 && index<itemColors.Length then
            let size = Dpi.scale 12
            let circle = Rectangle(bounds.Left+Dpi.scale 12,bounds.Top+(bounds.Height-size)/2,size,size)
            graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            use brush = new SolidBrush(itemColors.[index])
            graphics.FillEllipse(brush,circle)
            use outline = new Pen(Color.FromArgb(65,(SettingsColors.current()).text))
            graphics.DrawEllipse(outline,circle)
            Dpi.scale 22
        else 0
    do
        this.Size <- Size(Dpi.scale 180,Dpi.scale 34)
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.AccessibleRole <- AccessibleRole.ButtonDropDown
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        flashTimer.Tick.Add(fun _ ->
            flash <- SettingsFlash.strength flashClock.Elapsed.TotalMilliseconds
            if flash <= 0.0 then flashTimer.Stop()
            this.Invalidate())
        this.Disposed.Add(fun _ -> flashTimer.Dispose())
    /// Tints the control with the accent colour for a moment, as search does to a setting's row.
    member this.Flash() =
        flash <- 1.0
        flashClock.Restart()
        flashTimer.Start()
        this.Invalidate()
    /// The highlight's current strength, 0 when none is showing.
    member _.FlashStrength = flash
    member _.SelectedIndex
        with get() = selected
        and set(value) =
            if value < -1 || value >= items.Length then invalidArg "value" "Invalid choice index"
            if selected<>value then
                selected <- value
                this.Text <- if value<0 then "" else items.[value]
                this.Invalidate()
                changed.Trigger(EventArgs.Empty)
    member _.SelectedIndexChanged = changed.Publish
    /// A choice was taken from the open list, whether or not it was the chosen one already: for
    /// a menu, whose current item does something again when chosen again.
    member _.Chosen = chosen.Publish
    /// A transient highlight never changes the selected item.
    member _.PreviewItemChanged = preview.Publish
    member val ItemGlyph : (int -> Graphics -> Rectangle -> Color -> unit) option = None with get,set
    member val ItemGlyphWidth = 16 with get,set
    member this.ItemGlyphSize = Size(Dpi.scale this.ItemGlyphWidth,Dpi.scale 16)
    /// Takes a choice as the open list would: closes it, chooses, and says so.
    member this.Choose(index:int) =
        popup |> Option.iter(fun window -> window.Close())
        this.SelectedIndex <- index
        chosen.Trigger index
    /// Images remain owned by the caller, as tree-list item icons do.
    member _.ItemImages
        with get() = Array.copy itemImages
        and set(value:Image array) =
            if isNull value || (value.Length<>0 && value.Length<>items.Length) then
                invalidArg "value" "Provide one image per option, or an empty array."
            itemImages <- Array.copy value
            this.Invalidate()
            popup |> Option.iter(fun window -> window.Invalidate(true))
    /// Relabels a choice, such as to mark it changed, without selecting anything.
    member this.SetItemText(index,text:string) =
        if items.[index]<>text then
            items.[index] <- text
            if index=selected then this.Text <- text
            this.Invalidate()
    member _.ItemText(index) = items.[index]
    /// Match the insets used by paintLabel, including a custom swatch.
    member this.PreferredLabelWidth =
        let text = TextRenderer.MeasureText(this.Text,this.Font,Size.Empty,TextFormatFlags.NoPrefix).Width
        text + iconSpace false + Dpi.scale 12 + Dpi.scale 28
    /// A profile switch can replace the available choices while the page stays open.
    member this.ReplaceItems(labels:string[]) =
        if items<>labels then
            popup |> Option.iter(fun window -> window.Close())
            items <- Array.copy labels
            itemColors <- [||]
            itemImages <- [||]
            selected <- -1
            this.Text <- ""
            this.Invalidate()
    /// Narrowest width that shows every choice untrimmed, matching the insets used by paintFull:
    /// with a colour dot before each, where the colours come later, and with what the choices
    /// may yet have added to their names, such as the * of an edited preset.
    member this.FitToItems(?withDots:bool, ?suffix:string) =
        let suffix = defaultArg suffix ""
        let textWidth = items |> Array.map(fun text -> TextRenderer.MeasureText(text+suffix,this.Font).Width) |> Array.fold max 0
        let dot = iconSpace (defaultArg withDots false)
        // One width for lists of short words, so stacked rows line up their left edges too.
        this.Width <- max (Dpi.scale SettingsShapes.editorWidth) (textWidth+dot+Dpi.scale 60)
    member _.CompactLabel with set(label:unit -> string) = compactLabel <- Some label; this.Invalidate()
    /// Where on screen the choices open from, left-aligned below it, when the control itself is
    /// not shown: a button drawn by a list, say.
    member val DropDownAnchor : Rectangle option = None with get,set
    /// Set, the choices open under a search box with this cue, which narrows them as one types.
    member val SearchCue : string option = None with get,set
    /// Additional searchable names for an item, indexed like the displayed labels.
    member val SearchAliases : int -> string list = (fun _ -> []) with get,set
    /// Consecutive choices with a shared title appear under one non-selectable heading.
    member val GroupForItem : int -> string option = (fun _ -> None) with get,set
    /// Paired labels share a column boundary across groups and search results.
    member val DropDownColumns : (int -> string * string) option = None with get,set
    /// A compact trigger can open a list aligned with the full width of its field row.
    member val MatchDropDownWidth : Control option = None with get,set
    /// The most rows shown at once; more scroll.
    member val MaxRows : int option = None with get,set
    /// A list can use extra columns to keep the choices on screen.
    member val PreferredColumns = 1 with get,set
    /// Menu order and headings, independent of the control's choice indices.
    member val GridGroups : (string * int list) list = [] with get,set
    /// Each row's height in logical pixels, where a long list should show whole: tighter than the
    /// settings' own rows, never tighter than its text.
    member val RowHeight : int option = None with get,set
    /// Choices a line is drawn above in the list, as a menu parts its items.
    member val SeparatorsBefore : int list = [] with get,set
    /// A line over the list saying what the choices are, in small muted type, for a menu.
    member val Heading : string option = None with get,set
    /// The first choice is a prompt, as "Choose a command…": shown closed, muted, while nothing
    /// is chosen, and left out of the list.
    member val PromptFirst = false with get,set
    member val Borderless = false with get,set
    /// An icon can stand in for the closed menu's label and chevron. The list still
    /// measures and draws the full item labels.
    member val TriggerGlyph : (Graphics -> Rectangle -> Color -> unit) option = None with get,set
    member _.ItemColors
        with get() = Array.copy itemColors
        and set(value:Color array) =
            if isNull value || (value.Length<>0 && value.Length<>items.Length) then
                invalidArg "value" "Provide one colour per option, or an empty array."
            let argb (colors:Color array) = colors |> Array.map(fun color -> color.ToArgb())
            if argb value<>argb itemColors then
                itemColors <- Array.copy value
                this.Invalidate()
                popup |> Option.iter(fun window -> window.Invalidate(true))
    /// Ctrl toggles choices before the trailing actions (such as Browse) in a multi-select menu.
    member val MultiPick : SettingsMultiPick option = None with get,set
    member this.CreateDropDown() =
        if this.Enabled && items.Length>0 && popup.IsNone then
            let p = SettingsColors.current()
            let window = new SettingsChoicePopup(BackColor=p.hover,ForeColor=p.text,Font=this.Font,
                                                AccessibleName=this.AccessibleName)
            SettingsPopupLifetime.own this window true
            SettingsPopupLifetime.toggleOn this this.DropDownAnchor window
            let anchorBox = match this.DropDownAnchor with Some box -> box | None -> this.RectangleToScreen(this.ClientRectangle)
            let anchorBox =
                match this.MatchDropDownWidth with
                | Some row ->
                    let bounds = row.RectangleToScreen(row.ClientRectangle)
                    Rectangle(bounds.Left,anchorBox.Top,bounds.Width,anchorBox.Height)
                | None -> anchorBox
            let area = Screen.FromRectangle(anchorBox).WorkingArea
            let labelWidth = items |> Array.map(fun text -> TextRenderer.MeasureText(text,this.Font).Width) |> Array.max
            let itemWidth = labelWidth+Dpi.scale 42+iconSpace false
            // One long imported name should not turn a grid back into a full-height list.
            let cellWidth = max (Dpi.scale 156) (min (Dpi.scale 244) itemWidth)
            let room = max (anchorBox.Top-area.Top) (area.Bottom-anchorBox.Bottom) - Dpi.scale 4
            let rowHeight =
                match this.RowHeight with
                | Some height -> max (Dpi.scale height) (this.Font.Height+Dpi.scale 6)
                | None -> max (Dpi.scale 34) (this.Font.Height+Dpi.scale 12)
            let grid = this.PreferredColumns>1 && this.MatchDropDownWidth.IsNone
            let groups = if grid then this.GridGroups else []
            let columns,rowHeight,grouped =
                if not grid then 1,rowHeight,[||] else
                let search = if this.SearchCue.IsSome then Dpi.scale 40 else 0
                let chrome = window.Padding.Vertical+search+2
                let space = Size(area.Width-Dpi.scale 48,min room (area.Height-Dpi.scale 12)-chrome)
                if groups.IsEmpty then
                    SettingsChoiceList.FitColumns(this.PreferredColumns,items.Length,space,Size(cellWidth,rowHeight)),rowHeight,[||]
                else
                    let below = area.Bottom-anchorBox.Bottom-Dpi.scale 4-chrome
                    let available = min space.Height (max below (room/2-chrome))
                    let minimum = max (Dpi.scale 22) (this.Font.Height+Dpi.scale 4)
                    ChoiceGrid.fit this.PreferredColumns (max 1 (space.Width/cellWidth)) available rowHeight minimum groups
            let list = new SettingsChoiceList(columns=columns,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,IntegralHeight=false,
                                   DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Dpi.scale 34,
                                   BackColor=p.hover,ForeColor=p.text,Font=this.Font,
                                   AccessibleName=this.AccessibleName)
            /// The first choice listed: past a prompt, which is said only while nothing is chosen.
            let first = if this.PromptFirst && items.Length>1 then 1 else 0
            /// The choice each row shows: all of them, or those a search leaves.
            let shown = ResizeArray<ChoiceRow>()
            // Keep item indices, since filtering changes row indices.
            let marked = ResizeArray<int>()
            let marksChanged = Event<int>()
            let canMark item = this.MultiPick |> Option.exists(fun mode -> item<mode.count)
            let commitMarked() =
                if marked.Count>0 && not this.IsDisposed then
                    let batch = List.ofSeq marked
                    marked.Clear()
                    this.MultiPick |> Option.iter(fun mode -> mode.pick batch)
            let rowText = function
                | ChoiceRow.GroupHeading title -> title
                | ChoiceRow.Choice index -> items.[index]
                | ChoiceRow.Spacer -> ""
            let itemAt row =
                if row<0 || row>=shown.Count then None
                else match shown.[row] with ChoiceRow.Choice index -> Some index | _ -> None
            let isHeading row =
                row>=0 && row<shown.Count && (itemAt row).IsNone
            list.IsHeading <- isHeading
            let order = if groups.IsEmpty then [first..items.Length-1] else groups |> List.collect snd
            let populate (query:string) =
                let mutable previousGroup = None
                list.BeginUpdate()
                try
                    list.Items.Clear()
                    shown.Clear()
                    if query="" && grouped.Length>0 then shown.AddRange grouped
                    else
                        for index in order do
                            if query="" || (SearchText.fold items.[index]).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                               (this.SearchAliases index |> List.exists(fun alias -> (SearchText.fold alias).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)) then
                                let group = this.GroupForItem index
                                if group<>previousGroup then group |> Option.iter(ChoiceRow.GroupHeading >> shown.Add)
                                previousGroup <- group
                                shown.Add(ChoiceRow.Choice index)
                    list.Items.AddRange(shown |> Seq.map(rowText >> box) |> Array.ofSeq)
                finally list.EndUpdate()
            populate ""
            let rec selectable row step =
                if row<0 || row>=shown.Count then None
                elif isHeading row then selectable (row+step) step
                else Some row
            let mutable lastSelection = -1
            list.SelectedIndexChanged.Add(fun _ ->
                let row = list.SelectedIndex
                if isHeading row then
                    let step = if row<lastSelection then -1 else 1
                    match selectable row step |> Option.orElseWith(fun () -> selectable row (-step)) with
                    | Some next -> list.SelectedIndex <- next
                    | None -> ()
                else lastSelection <- row)
            let mutable words = ""
            let mutable hovered = -1
            let mutable keyboardNavigation = false
            let mutable previewing = None
            let highlight row =
                let item = itemAt row
                if item<>previewing then
                    previewing <- item
                    preview.Trigger item
            window.Disposed.Add(fun _ -> highlight -1)
            let invalidateRow index =
                if index>=0 && index<list.Items.Count then
                    list.Invalidate(list.GetItemRectangle(index))
            let columnWidth =
                match this.DropDownColumns with
                | None -> 0
                | Some columns ->
                    seq { for i in first..items.Length-1 -> fst (columns i) }
                    |> Seq.distinct
                    |> Seq.map(fun text -> TextRenderer.MeasureText(text,this.Font).Width)
                    |> Seq.fold max 0
            let drawText (graphics:Graphics) (rect:Rectangle) (foreground:Color) (text:string) =
                if rect.Width>0 then
                    let folded = if words="" then text else SearchText.fold text
                    let found = if words="" then -1 else folded.IndexOf(words,StringComparison.CurrentCultureIgnoreCase)
                    if found<0 then
                        TextRenderer.DrawText(graphics,text,this.Font,rect,foreground,TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)
                    else
                        // The words searched for, in the accent, between the rest of the text: each
                        // part drawn where the one before it ends.
                        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine
                        let lead = TextRenderer.MeasureText(graphics,"x",this.Font,Size.Empty,TextFormatFlags.NoPrefix).Width-TextRenderer.MeasureText(graphics,"x",this.Font,Size.Empty,flags).Width
                        let mutable x = rect.X+lead/2
                        let mark = if SystemInformation.HighContrast then foreground else p.accentText
                        let length = min words.Length (folded.Length-found)
                        let found,length = if folded.Length=text.Length then found,length else SearchText.originalRange text (found,length)
                        for part,color in [text.Substring(0,found),foreground; text.Substring(found,length),mark; text.Substring(found+length),foreground] do
                            if part<>"" && x<rect.Right then
                                TextRenderer.DrawText(graphics,part,this.Font,Rectangle(x,rect.Y,rect.Right-x,rect.Height),color,flags ||| TextFormatFlags.EndEllipsis)
                                x <- x+TextRenderer.MeasureText(graphics,part,this.Font,Size.Empty,flags).Width
            let drawChoice (e:DrawItemEventArgs) item =
                use background = new SolidBrush(p.hover)
                e.Graphics.FillRectangle(background,e.Bounds)
                let active = e.Index=hovered ||
                             (keyboardNavigation && hovered<0 && (e.State &&& DrawItemState.Selected)<>enum 0)
                // A line across the top of a row that starts a part of its own, the row's
                // highlight starting under it.
                let parted = List.contains item this.SeparatorsBefore
                if parted then
                    // As the tree list draws a row's divider: the border alone sank into the list's fill.
                    use line = new Pen(if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(110,p.muted))
                    e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.None
                    e.Graphics.DrawLine(line,e.Bounds.X+Dpi.scale 6,e.Bounds.Y+Dpi.scale 1,e.Bounds.Right-Dpi.scale 6,e.Bounds.Y+Dpi.scale 1)
                // The chosen one keeps the fill too, as WinUI's list does, its bar beside it.
                let isMarked = item=selected || marked.Contains item
                if active || isMarked then
                    e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    let inset = if parted then Dpi.scale 3 else 0
                    use shape = SettingsShapes.rounded (RectangleF(float32 e.Bounds.X,float32 (e.Bounds.Y+inset),float32 e.Bounds.Width,float32 (e.Bounds.Height-inset))) (SettingsShapes.controlRadius())
                    use brush = new SolidBrush(if active || SystemInformation.HighContrast then p.selection else Color.FromArgb(170,p.selection))
                    e.Graphics.FillPath(brush,shape)
                let foreground = if (active || isMarked) && SystemInformation.HighContrast then SystemColors.HighlightText else p.text
                let offset = drawDot e.Graphics e.Bounds item foreground
                let rect = Rectangle(e.Bounds.X+Dpi.scale 12+offset,e.Bounds.Y,e.Bounds.Width-Dpi.scale 42-offset,e.Bounds.Height)
                match this.DropDownColumns with
                | Some columns ->
                    let left,right = columns item
                    let width = min columnWidth (rect.Width*2/5)
                    let rightX = rect.Left+width+Dpi.scale 12
                    drawText e.Graphics (Rectangle(rect.Left,rect.Top,width,rect.Height)) foreground left
                    drawText e.Graphics (Rectangle(rightX,rect.Top,rect.Right-rightX,rect.Height)) foreground right
                | None -> drawText e.Graphics rect foreground items.[item]
                if isMarked then
                    // The chosen one marked as WinUI's list marks it: a short bar in the accent at
                    // its left edge, a pill as tall as the text; the system's colours in high contrast.
                    let barHeight = Dpi.scale 16
                    let bar = RectangleF(float32(e.Bounds.X+Dpi.scale 3),float32(e.Bounds.Y+(e.Bounds.Height-barHeight)/2),float32(Dpi.scale 3),float32 barHeight)
                    e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    use pill = SettingsShapes.rounded bar (bar.Width/2.0f)
                    use ink = new SolidBrush(if SystemInformation.HighContrast then SystemColors.HighlightText else p.accent)
                    e.Graphics.FillPath(ink,pill)
            let groupFont = lazy (new Font(this.Font,FontStyle.Bold))
            window.Disposed.Add(fun _ -> if groupFont.IsValueCreated then groupFont.Value.Dispose())
            list.DrawItem.Add(fun e ->
                if e.Index>=0 && e.Index<shown.Count then
                    match shown.[e.Index] with
                    | ChoiceRow.Choice item -> drawChoice e item
                    | ChoiceRow.Spacer -> ()
                    | ChoiceRow.GroupHeading title ->
                        use background = new SolidBrush(p.hover)
                        e.Graphics.FillRectangle(background,e.Bounds)
                        let bounds = Rectangle.Inflate(e.Bounds,-Dpi.scale 10,0)
                        if e.Index % max 1 list.Rows<>0 then
                            let color = if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(110,p.muted)
                            use divider = new SolidBrush(color)
                            e.Graphics.FillRectangle(divider,bounds.Left,bounds.Top,bounds.Width,Dpi.scale 1)
                        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis
                        let ink = if SystemInformation.HighContrast then p.text else p.accentText
                        TextRenderer.DrawText(e.Graphics,title,groupFont.Value,bounds,ink,flags))
            let currentItem() = itemAt list.SelectedIndex
            let finish commit =
                let value = if marked.Count>0 then None else currentItem()
                window.Close()
                if commit then
                    commitMarked()
                    value |> Option.iter(fun item ->
                        this.SelectedIndex <- item
                        chosen.Trigger item)
                if commit && not this.IsDisposed then this.Focus() |> ignore
            let chooseItem ctrl =
                match currentItem() with
                | Some item when canMark item && ctrl ->
                    if not (marked.Remove item) then marked.Add item
                    marksChanged.Trigger marked.Count
                    invalidateRow list.SelectedIndex
                | Some item when marked.Count>0 && canMark item ->
                    if not (marked.Contains item) then marked.Add item
                    finish true
                | Some item when marked.Count>0 ->
                    // Commit the batch before opening Browse.
                    window.Close()
                    commitMarked()
                    this.Choose item
                | _ -> finish true
            let pointIndex (point:Point) =
                let index = list.IndexFromPoint point
                if list.MultiColumn && index>=0 && not (list.GetItemRectangle(index).Contains point) then -1
                else index
            list.MouseMove.Add(fun e ->
                let index = pointIndex e.Location
                if index<>hovered || keyboardNavigation then
                    let previous = hovered
                    let wasKeyboard = keyboardNavigation && previous<0
                    hovered <- index
                    keyboardNavigation <- false
                    highlight index
                    invalidateRow previous
                    invalidateRow index
                    // Invalidating a distant selection on every move repaints
                    // the entire rectangle between it and the hovered cell.
                    if wasKeyboard then invalidateRow list.SelectedIndex)
            list.MouseLeave.Add(fun _ ->
                let previous = hovered
                hovered <- -1
                highlight -1
                invalidateRow previous)
            list.MouseClick.Add(fun e ->
                let index = pointIndex e.Location
                if e.Button=MouseButtons.Left && index>=0 && not (isHeading index) then
                    list.SelectedIndex <- index
                    chooseItem (Control.ModifierKeys.HasFlag Keys.Control)
                    // Restoring focus from the popup's search box can leave keyboard cues enabled.
                    if not this.IsDisposed && this.Focused && popup.IsNone then
                        pickedWithMouse <- true
                        this.Invalidate())
            list.KeyDown.Add(fun e ->
                keyboardNavigation <- true
                hovered <- -1
                invalidateRow list.SelectedIndex
                if e.KeyCode=Keys.Space then chooseItem e.Control; e.SuppressKeyPress <- true
                elif e.KeyCode=Keys.Enter then finish true; e.SuppressKeyPress <- true
                elif e.KeyCode=Keys.Escape then finish false; e.SuppressKeyPress <- true
                elif e.KeyCode=Keys.Tab then
                    finish false
                    this.Parent.SelectNextControl(this,not e.Shift,true,true,true) |> ignore
                    e.SuppressKeyPress <- true)
            // A menu's heading, first, over the rows: what the choices are, not one of them.
            let heading =
                this.Heading |> Option.map(fun text ->
                    let small = new Font(UiFace.small this.Font.FontFamily.Name,this.Font.Size*0.86f,FontStyle.Regular,this.Font.Unit)
                    let label = new Label(Text=text,AutoSize=false,UseMnemonic=false,Font=small,BackColor=p.hover,ForeColor=p.muted,
                                          TextAlign=ContentAlignment.MiddleLeft,Height=small.Height+Dpi.scale 10,Padding=Padding(Dpi.scale 12,Dpi.scale 2,Dpi.scale 12,0))
                    label.Disposed.Add(fun _ -> small.Dispose())
                    let host = new ToolStripControlHost(label,AutoSize=false,Margin=Padding.Empty,Padding=Padding.Empty,BackColor=p.hover)
                    window.Items.Add(host) |> ignore
                    host)
            // A long list opens under a box that narrows it as one types; the keys that move
            // through the rows work from the box too.
            let search =
                this.SearchCue |> Option.map(fun cue ->
                    let input = new SettingsSearchInput(cue,true,Font=this.Font,BackColor=p.hover,ForeColor=p.text)
                    let field = new SettingsSearchBox(input,Height=Dpi.scale 36,Underlined=true,BackColor=p.hover)
                    input.TextChanged.Add(fun _ ->
                        highlight -1
                        words <- SearchText.fold (input.Text.Trim())
                        populate words
                        hovered <- -1
                        list.SelectedIndex <- selectable 0 1 |> Option.defaultValue -1
                        list.Invalidate())
                    input.KeyDown.Add(fun e ->
                        let move step =
                            keyboardNavigation <- true
                            hovered <- -1
                            let target = list.SelectedIndex+step
                            let next =
                                if abs step<=1 || groups.IsEmpty then selectable target step
                                elif target<0 || target>=shown.Count then None
                                else
                                    // A neighbouring column can have a heading or end earlier.
                                    let inColumn row = row/list.Rows=target/list.Rows
                                    selectable target 1 |> Option.filter inColumn
                                    |> Option.orElseWith(fun () -> selectable target -1 |> Option.filter inColumn)
                            next |> Option.iter(fun row -> list.SelectedIndex <- row)
                            highlight list.SelectedIndex
                            list.Invalidate()
                            e.SuppressKeyPress <- true
                        match e.KeyCode with
                        | Keys.Left when list.MultiColumn && input.TextLength=0 -> move -list.Rows
                        | Keys.Right when list.MultiColumn && input.TextLength=0 -> move list.Rows
                        | Keys.Down -> move 1
                        | Keys.Up -> move -1
                        | Keys.Enter -> finish true; e.SuppressKeyPress <- true
                        | Keys.Escape -> finish false; e.SuppressKeyPress <- true
                        | _ -> ())
                    let host = new ToolStripControlHost(field,AutoSize=false,Margin=Padding(0,0,0,Dpi.scale 4),Padding=Padding.Empty,BackColor=p.hover)
                    window.Items.Add(host) |> ignore
                    host)
            // A screen too short for every choice scrolls them with the settings scrollbar.
            let frame = new SettingsListFrame(list)
            let listHost = new ToolStripControlHost(frame,AutoSize=false,Margin=Padding.Empty,Padding=Padding.Empty,BackColor=p.hover)
            window.Items.Add(listHost) |> ignore
            // Keep the footer outside the scrolling list and the same height in both states.
            let footer =
                this.MultiPick |> Option.filter(fun mode -> mode.count>1) |> Option.map(fun mode ->
                    let panel = new Panel(BackColor=p.hover,Height=max (Dpi.scale 44) (this.Font.Height+Dpi.scale 24),
                                          Padding=Padding(Dpi.scale 6,Dpi.scale 8,Dpi.scale 6,Dpi.scale 4))
                    let hint = new Label(Text=mode.hint,UseMnemonic=false,Font=this.Font,ForeColor=p.muted,
                                         Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter)
                    let button = mode.confirm()
                    let caption = button.Text
                    button.AutoSize <- false
                    button.Dock <- DockStyle.Fill
                    button.Visible <- false
                    button.Click.Add(fun _ -> finish true)
                    panel.Controls.AddRange [|hint :> Control;button|]
                    panel.Paint.Add(fun e ->
                        use pen = new Pen(if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(110,p.muted))
                        e.Graphics.DrawLine(pen,Dpi.scale 6,Dpi.scale 2,panel.Width-Dpi.scale 6,Dpi.scale 2))
                    marksChanged.Publish.Add(fun count ->
                        hint.Visible <- (count=0)
                        button.Text <- sprintf "%s (%d)" caption count
                        button.Visible <- count>0)
                    let host = new ToolStripControlHost(panel,AutoSize=false,Margin=Padding.Empty,Padding=Padding.Empty,BackColor=p.hover)
                    window.Items.Add(host) |> ignore
                    host)
            // Native handle creation can change item metrics at non-100% DPI.
            // Realize the list first, then size the client area using its final row height.
            list.Handle |> ignore
            list.ItemHeight <- rowHeight
            // As tall as all the choices, or as MaxRows of them, whatever a search leaves.
            let rows = match this.MaxRows with Some most -> min most list.Rows | None -> list.Rows
            let searchHeight = match search with Some host -> host.Control.Height+Dpi.scale 4 | None -> 0
            let headingHeight = match heading with Some host -> host.Control.Height | None -> 0
            let footerHeight = footer |> Option.map(fun host -> host.Control.Height) |> Option.defaultValue 0
            let footerWidth =
                match this.MultiPick with
                | Some mode when footer.IsSome -> TextRenderer.MeasureText(mode.hint,this.Font).Width+Dpi.scale 28+window.Padding.Horizontal
                | _ -> 0
            let boxHeight = searchHeight+headingHeight+footerHeight
            // What a row keeps beside its label, as the rows are drawn: the inset before it, the dot or
            // image, the room for the tick, and the scrollbar the frame keeps whether rows overflow or not.
            let chrome = frame.BarWidth+window.Padding.Horizontal
            let chosenRow = shown.IndexOf(ChoiceRow.Choice selected)
            // As WinUI opens a ComboBox: over the box, the chosen row where the box was and its text
            // where the box's text was, so the eye stays on the choice; then the list reaches past
            // the box by its own padding on each side. Lists that scroll or search open below,
            // where the rows and the box stay apart.
            let fits = rows*list.ItemHeight+window.Padding.Vertical+2<=area.Height-Dpi.scale 12
            let overBox = columns=1 && this.DropDownAnchor.IsNone && search.IsNone && heading.IsNone && rows=shown.Count && fits && chosenRow>=0
            let boxWidth = anchorBox.Width+(if overBox then window.Padding.Horizontal else 0)
            let width,available =
                if this.MatchDropDownWidth.IsSome then
                    boxWidth, max (boxHeight+list.ItemHeight+window.Padding.Vertical+2) room
                elif grid then
                    let overhead = boxHeight+window.Padding.Vertical+2
                    // When neither side is tall enough, overlap the trigger before resorting to scrolling.
                    let wholeRows = max 1 ((area.Height-Dpi.scale 12-overhead)/list.ItemHeight)
                    max boxWidth (columns*cellWidth+chrome), wholeRows*list.ItemHeight+overhead
                else max boxWidth (itemWidth+chrome), area.Height-Dpi.scale 12
            window.Size <- Size(min area.Width (max width footerWidth),
                                min available (rows*list.ItemHeight+boxHeight+window.Padding.Vertical+2))
            for host in Option.toList heading @ Option.toList search @ Option.toList footer do host.Size <- Size(window.Width-window.Padding.Horizontal,host.Control.Height)
            listHost.Size <- Size(window.Width-window.Padding.Horizontal,window.Height-window.Padding.Vertical-boxHeight)
            frame.Size <- listHost.Size
            list.SelectedIndex <- if chosenRow>=0 then chosenRow else selectable 0 1 |> Option.defaultValue -1
            list.TopIndex <- 0
            let x,y =
                if overBox then
                    window.PerformLayout()
                    let host = listHost.Bounds
                    let y = anchorBox.Y+(anchorBox.Height-list.ItemHeight)/2-host.Y-chosenRow*list.ItemHeight
                    // It unfolds from the chosen row, where the box was, up and down to its ends.
                    window.UnfoldFrom(host.Y+chosenRow*list.ItemHeight,host.Y+(chosenRow+1)*list.ItemHeight)
                    anchorBox.X-host.X,max area.Top (min (area.Bottom-window.Height) y)
                else
                    let anchor = Point(anchorBox.X,anchorBox.Bottom+Dpi.scale 4)
                    let y =
                        if groups.IsEmpty then
                            if anchor.Y+window.Height<=area.Bottom then anchor.Y else anchorBox.Y-window.Height-Dpi.scale 4
                        else min anchor.Y (area.Bottom-window.Height)
                    (if this.DropDownAnchor.IsSome || this.Borderless then anchor.X else anchor.X+anchorBox.Width-window.Width),max area.Top y
            window.Location <- Point(max area.Left (min (area.Right-window.Width) x),y)
            popup <- Some window
            this.Invalidate()
            window.Closed.Add(fun e ->
                popup <- None
                highlight -1
                if not this.IsDisposed then this.Invalidate()
                if e.CloseReason=ToolStripDropDownCloseReason.AppClicked || e.CloseReason=ToolStripDropDownCloseReason.AppFocusChange then
                    commitMarked())
            Some window
        else None
    member this.OpenDropDown() =
        match popup with
        | Some window when window.Visible -> window.Close()
        | _ ->
            this.CreateDropDown() |> Option.iter(fun window ->
                window.Show(window.Location)
                // The search box has the keys where there is one, else the list; a heading has none.
                let hosted = window.Items |> Seq.cast<ToolStripItem> |> Seq.choose(function :? ToolStripControlHost as host -> Some host.Control | _ -> None) |> List.ofSeq
                match hosted |> List.tryPick(function :? SettingsSearchBox as field -> Some(field.Controls.[0]) | _ -> None) with
                | Some input -> input.Focus() |> ignore
                | None -> hosted |> List.tryPick(function :? SettingsListFrame as frame -> Some frame.List | _ -> None) |> Option.iter(fun list -> list.Focus() |> ignore))
    override this.OnClick(e) =
        base.OnClick(e)
        this.OpenDropDown()
    override this.OnLostFocus(e) =
        pickedWithMouse <- false
        base.OnLostFocus(e)
    override this.OnKeyDown(e) =
        if pickedWithMouse then
            pickedWithMouse <- false
            this.Invalidate()
        if e.KeyCode=Keys.F4 || (e.Alt && e.KeyCode=Keys.Down) then
            this.OpenDropDown()
            e.SuppressKeyPress <- true
        else base.OnKeyDown(e)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        match compactLabel with
        | Some label -> this.paintCompact(e.Graphics,p,label())
        | None -> this.paintFull(e.Graphics,p)
    member private this.paintFull(graphics:Graphics,p:SettingsPalette) =
        use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
        // Coloured as a button: the old hover fill was the colour of a selected row, so a
        // drop-down in an edited row vanished into it under the pointer.
        let fillColor,borderColor = SettingsShapes.neutralColors p (hovering && this.Enabled) (popup.IsSome && this.Enabled)
        use fill = new SolidBrush(fillColor)
        use border = new Pen(borderColor)
        if not this.Borderless || hovering || popup.IsSome then graphics.FillPath(fill,shape)
        if flash > 0.0 then
            use tint = new SolidBrush(Color.FromArgb(int(90.0*flash),p.accent))
            graphics.FillPath(tint,shape)
        if not this.Borderless then
            if SystemInformation.HighContrast then graphics.DrawPath(border,shape)
            else SettingsShapes.drawControlEdge graphics shape (SettingsShapes.outlineRect this.Width this.Height) false false Color.Empty p
        if this.Focused && this.ShowFocusCues && (not pickedWithMouse || SystemInformation.HighContrast) then
            SettingsShapes.drawFocusRing graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius()) p
        match this.TriggerGlyph with
        | Some draw ->
            let size = Dpi.scale 16
            let box = Rectangle((this.Width-size)/2,(this.Height-size)/2,size,size)
            let color = if not this.Enabled then p.disabledText elif hovering || popup.IsSome then p.text else p.muted
            draw graphics box color
        | None -> this.paintLabel(graphics,p)
    member private this.paintLabel(graphics:Graphics,p:SettingsPalette) =
        // Disabled in the disabled grey, as buttons are: the secondary grey is nearly as light as the
        // text, so a disabled list looked as if it would open.
        let foreground =
            if not this.Enabled then p.disabledText
            elif this.Borderless then p.accentText
            else p.text
        // The borderless picker names an action even while it shows its prompt.
        let label = if this.Enabled && not this.Borderless && (selected<0 || (this.PromptFirst && selected=0)) then p.muted else foreground
        let offset = drawDot graphics this.ClientRectangle selected label
        let left = (if this.Borderless then Dpi.scale 2 else Dpi.scale 12)+offset
        TextRenderer.DrawText(graphics,this.Text,this.Font,Rectangle(left,0,this.Width-left-Dpi.scale 28,this.Height),label,
            TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)
        SettingsShapes.dropArrow graphics foreground (this.Width-Dpi.scale 17) (this.Height/2)
    /// Borderless: a globe and a short label; a subtle fill on hover or while the list is open.
    member private this.paintCompact(graphics:Graphics,p:SettingsPalette,label:string) =
        use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
        if (hovering || popup.IsSome || this.Focused) && this.Enabled then
            use fill = new SolidBrush(p.selection)
            graphics.FillPath(fill,shape)
        if flash > 0.0 then
            use tint = new SolidBrush(Color.FromArgb(int(90.0*flash),p.accent))
            graphics.FillPath(tint,shape)
        let foreground = if hovering || popup.IsSome || flash > 0.0 then p.text else p.muted
        let size = float32(Dpi.scale 14)
        let globe = RectangleF(float32(Dpi.scale 8),float32(this.Height)/2.0f-size/2.0f,size,size)
        if not (UiFace.glyph graphics 0xE774 (RectangleF.Inflate(globe,float32(Dpi.scale 1),float32(Dpi.scale 1))) foreground) then
            use pen = new Pen(foreground,1.2f)
            graphics.DrawEllipse(pen,globe)
            graphics.DrawEllipse(pen,RectangleF(globe.X+globe.Width*0.28f,globe.Y,globe.Width*0.44f,globe.Height))
            graphics.DrawLine(pen,globe.Left,globe.Y+globe.Height/2.0f,globe.Right,globe.Y+globe.Height/2.0f)
        let textLeft = int globe.Right+Dpi.scale 5
        TextRenderer.DrawText(graphics,label,this.Font,Rectangle(textLeft,0,this.Width-textLeft,this.Height),foreground,
            TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter)

/// Hands mouse-wheel turns to its container instead of scrolling itself.
type private WheelForwardingTextBox() =
    inherit TextBox()
    let wheel = Event<int>()
    member _.Wheel = wheel.Publish
    override this.WndProc(message:byref<Message>) =
        // WM_MOUSEWHEEL: the signed delta is the high word of wParam.
        if message.Msg=0x020A then wheel.Trigger(int (int16 ((message.WParam.ToInt64() >>> 16) &&& 0xFFFFL)))
        else base.WndProc(&message)

/// A read-only, multi-line text view that scrolls smoothly, like settings pages. The text box is
/// as tall as its text and moves inside a clipping frame; the settings scrollbar and eased wheel
/// scrolling drive it, and its text stays selectable.
type SettingsTextView() as this =
    inherit Panel()
    let box = new WheelForwardingTextBox(ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.None,
                                         WordWrap=false,BorderStyle=BorderStyle.None)
    let bar = new SettingsScrollBar(TabStop=false)
    let mutable offset = 0
    let maximum() = max 0 (box.Height-this.ClientSize.Height)
    let apply value =
        offset <- max 0 (min (maximum()) value)
        box.Top <- -offset
        bar.configure(maximum(),this.ClientSize.Height,offset)
    let smooth = new SmoothScroller((fun () -> offset),(fun value -> max 0 (min (maximum()) value)),apply)
    /// The edit control's own line spacing, taken from where it puts the second line.
    let textHeight() =
        let lines = max 1 box.Lines.Length
        let lineHeight =
            if lines>1 && box.IsHandleCreated then
                let spacing = box.GetPositionFromCharIndex(box.GetFirstCharIndexFromLine(1)).Y-box.GetPositionFromCharIndex(0).Y
                if spacing>0 then spacing else box.Font.Height
            else box.Font.Height
        lines*lineHeight+Dpi.scale 8
    let arrange() =
        let size = this.ClientSize
        box.Bounds <- Rectangle(0,-offset,max 1 (size.Width-bar.Width),max size.Height (textHeight()))
        bar.Bounds <- Rectangle(size.Width-bar.Width,0,bar.Width,size.Height)
        apply offset
    do
        this.Controls.Add(box)
        this.Controls.Add(bar)
        bar.BringToFront()
        box.Wheel.Add(fun delta -> smooth.by(SmoothScroller.wheelStep delta this.ClientSize.Height))
        box.TextChanged.Add(fun _ -> arrange())
        box.FontChanged.Add(fun _ -> arrange())
        box.HandleCreated.Add(fun _ -> arrange())
        bar.changed.Add(fun value -> smooth.jump value)
        this.Resize.Add(fun _ -> arrange())
        this.Disposed.Add(fun _ -> (smooth :> IDisposable).Dispose())
    member _.TextBox = box :> TextBox
