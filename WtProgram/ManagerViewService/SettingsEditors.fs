namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Globalization
open System.Windows.Forms

[<RequireQualifiedAccess>]
type SettingsButtonKind =
    | Standard
    /// A compact secondary action, outlined against its parent rather than filled like an editor.
    | Subtle
    /// The dialog's main action: filled with the accent colour.
    | Primary
    /// A destructive action: red text, filled red while pointed at.
    | Danger

type SettingsActionButton() as this =
    inherit Button()
    let mutable hovering = false
    let mutable mousePressed = false
    let mutable keyPressed = false
    let mutable kind = SettingsButtonKind.Standard
    let mutable shortcutText = ""
    /// A − or + drawn as strokes on the button's middle: as text, the font's ascent and side
    /// bearings set them a pixel or two off it.
    let mutable sign : char option = None
    do
        this.FlatStyle <- FlatStyle.Flat
        this.FlatAppearance.BorderSize <- 0
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    member this.Kind with get() = kind and set value = kind <- value; this.Invalidate()
    /// An optional keyboard hint, separate from the action label.
    member this.ShortcutText with get() = shortcutText and set value = shortcutText <- value; this.Invalidate()
    /// '−' or '+', drawn in place of the text, which stays for screen readers.
    member this.Sign with get() = defaultArg sign ' ' and set (value:char) = sign <- (if value='−' || value='+' then Some value else None); this.Invalidate()
    /// Held down by the mouse while over the button, or by Space, as a click is about to happen.
    member this.IsPressed = this.Enabled && ((mousePressed && hovering) || keyPressed)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; this.Invalidate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then mousePressed <- true; this.Invalidate()
    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        if e.Button=MouseButtons.Left then mousePressed <- false; this.Invalidate()
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        if e.KeyCode=Keys.Space then keyPressed <- true; this.Invalidate()
    override this.OnKeyUp(e) =
        base.OnKeyUp(e)
        if e.KeyCode=Keys.Space then keyPressed <- false; this.Invalidate()
    override this.OnLostFocus(e) =
        base.OnLostFocus(e)
        mousePressed <- false
        keyPressed <- false
        this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
        let highContrast = SystemInformation.HighContrast
        let hot = hovering && this.Enabled
        let pressed = this.IsPressed
        let mix (a:Color) (b:Color) (t:float32) =
            Color.FromArgb(int(float32 a.R*(1.0f-t)+float32 b.R*t),int(float32 a.G*(1.0f-t)+float32 b.G*t),int(float32 a.B*(1.0f-t)+float32 b.B*t))
        let neutral() = SettingsShapes.neutralColors p hot pressed
        // Hover moves a filled colour towards the page, as Windows accent buttons do; pressing
        // moves it further.
        let hoverShade (color:Color) =
            if pressed then mix color p.background 0.2f
            elif hot then mix color p.background 0.1f
            else color
        let fillColor,borderColor,textColor =
            match kind with
            | _ when not this.Enabled -> let fill,border = neutral() in fill,border,p.disabledText
            | _ when pressed && highContrast -> SystemColors.Highlight,SystemColors.Highlight,SystemColors.HighlightText
            | SettingsButtonKind.Subtle ->
                let background = if isNull this.Parent then p.background else this.Parent.BackColor
                (if pressed then p.selection elif hot then p.hover else background),p.border,(if hot || this.Focused then p.text else p.muted)
            | SettingsButtonKind.Primary ->
                let accent = if highContrast then SystemColors.Highlight else hoverShade p.accent
                accent,accent,p.onAccent
            | SettingsButtonKind.Danger when not highContrast ->
                if hot || pressed then
                    let red = Color.FromRGB(if pressed then 0xA52314 else 0xC42B1C)
                    red,red,Color.White
                else
                    let fill,border = neutral()
                    fill,border,p.error
            // The label softens while held, the way a Windows button acknowledges the press.
            | _ -> let fill,border = neutral() in fill,border,(if pressed then p.muted else p.text)
        use fill = new SolidBrush(fillColor)
        e.Graphics.FillPath(fill,shape)
        if kind=SettingsButtonKind.Subtle || highContrast then
            use border = new Pen(borderColor)
            e.Graphics.DrawPath(border,shape)
        else
            // A filled button keeps its own colour round the edge; a plain one has WinUI's.
            let _,plain = neutral()
            SettingsShapes.drawControlEdge e.Graphics shape (SettingsShapes.outlineRect this.Width this.Height) false false
                (if borderColor=plain then Color.Empty else borderColor) p
        match sign with
        | Some symbol ->
            let w,h = this.Width,this.Height
            // Windows' icon font's − and +, as its other icons; 10px across on a 26px button.
            let em = float32(min w h)*12.0f/26.0f
            let box = RectangleF((float32 w-em)/2.0f,(float32 h-em)/2.0f,em,em)
            if not (UiFace.glyph e.Graphics (if symbol='+' then 0xE710 else 0xE738) box textColor) then
                // Whole pixels, so each stroke is as crisp as the text beside it; a length of the
                // button's own parity sits exactly in its middle.
                let arm = max 2 (min w h*5/26)
                let stroke = max 1 (Dpi.scale 1)
                use ink = new SolidBrush(textColor)
                e.Graphics.SmoothingMode <- SmoothingMode.None
                let across = 2*arm+w%2
                e.Graphics.FillRectangle(ink,(w-across)/2,(h-stroke)/2,across,stroke)
                if symbol='+' then
                    let down = 2*arm+h%2
                    e.Graphics.FillRectangle(ink,(w-stroke)/2,(h-down)/2,stroke,down)
        | None when shortcutText<>"" ->
            use hintFont = new Font(this.Font.FontFamily,this.Font.SizeInPoints*0.9f,FontStyle.Regular,GraphicsUnit.Point)
            let padding = Dpi.scale 8
            let gap = Dpi.scale 4
            let capHeight = min (Dpi.scale 20) (this.Height-Dpi.scale 8)
            let keys = shortcutText.Split([|'+'|],StringSplitOptions.RemoveEmptyEntries) |> Array.map(fun key -> key.Trim())
            let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine
            let widths = keys |> Array.map(fun key -> max capHeight (TextRenderer.MeasureText(key,hintFont,Size.Empty,flags).Width+Dpi.scale 10))
            let hintWidth = Array.sum widths + max 0 (keys.Length-1)*gap
            let mutable x = this.Width-padding-hintWidth
            let textBounds = Rectangle(Dpi.scale 10,0,max 0 (x-Dpi.scale 18),this.Height)
            TextRenderer.DrawText(e.Graphics,this.Text,this.Font,textBounds,textColor,
                TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)
            let capColor = if highContrast then fillColor else mix fillColor textColor (if this.Enabled then 0.16f else 0.07f)
            use capFill = new SolidBrush(capColor)
            for key,width in Array.zip keys widths do
                let bounds = Rectangle(x,(this.Height-capHeight)/2,width,capHeight)
                use cap = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (float32 (Dpi.scale 4))
                e.Graphics.FillPath(capFill,cap)
                if highContrast then
                    use border = new Pen(textColor)
                    e.Graphics.DrawPath(border,cap)
                TextRenderer.DrawText(e.Graphics,key,hintFont,bounds,textColor,
                    flags ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)
                x <- x+width+gap
        | None ->
            TextRenderer.DrawText(e.Graphics,this.Text,this.Font,this.ClientRectangle,textColor,
                TextFormatFlags.NoPrefix ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)
        if this.Focused && this.ShowFocusCues then
            SettingsShapes.drawFocusRing e.Graphics (RectangleF(0.0f,0.0f,float32 this.Width,float32 this.Height)) (SettingsShapes.controlRadius()) p

/// The caret drawn at once, its blink begun again. Windows does that only when the caret moves,
/// so a click where it already was, as anywhere in an empty box, left it blinked off for a
/// moment; moved a pixel and back, it shows. Hiding and showing it again waits for a blink.
module SettingsCaret =
    [<System.Runtime.InteropServices.DllImport("user32.dll")>]
    extern bool private GetCaretPos(POINT& point)
    [<System.Runtime.InteropServices.DllImport("user32.dll")>]
    extern bool private SetCaretPos(int x, int y)
    let position (text:TextBoxBase) =
        let mutable point = POINT()
        if text.Focused && text.IsHandleCreated && GetCaretPos(&point) then Some point else None
    let restart text =
        match position text with
        | Some point ->
            SetCaretPos(point.X+1,point.Y) |> ignore
            SetCaretPos(point.X,point.Y) |> ignore
        | None -> ()

type SettingsInputFrame() as this =
    inherit Panel()
    let mutable pill = false
    /// Its text box has the keys: typed into, it is outlined in the accent, as a native box is.
    let typing() = this.Controls |> Seq.cast<Control> |> Seq.exists(fun child -> child :? TextBoxBase && child.Focused)
    do
        this.Size <- Size(Dpi.scale 180,Dpi.scale 34)
        this.Margin <- Padding.Empty
        this.DoubleBuffered <- true
        this.ResizeRedraw <- true
        this.ControlAdded.Add(fun e ->
            match e.Control with
            | :? TextBoxBase as text ->
                text.GotFocus.Add(fun _ -> this.Invalidate())
                text.LostFocus.Add(fun _ -> this.Invalidate())
                // After the box has placed its caret for the click.
                text.MouseDown.Add(fun _ -> SettingsCaret.restart text)
            | _ -> ())
    /// Fully rounded ends instead of the usual corners.
    member this.Pill with get() = pill and set value = pill <- value; this.Invalidate()
    /// What shows round the rounded corners, when the field sits on something other than its
    /// parent's colour, such as a selected list row.
    member val Surroundings = Color.Empty with get,set
    /// The outline, when the usual one would not show, as on a surface the field's own colour.
    member val Border = Color.Empty with get,set
    /// Fills the field and its text with the usual field colour, over the given surroundings.
    member this.PlaceOn(surroundings:Color) =
        let field = (SettingsColors.current()).surface
        if this.Surroundings<>surroundings || this.BackColor<>field then
            this.Surroundings <- surroundings
            this.BackColor <- field
            for child in this.Controls do child.BackColor <- field
            this.Invalidate()
    abstract member ApplyTheme : unit -> unit
    default this.ApplyTheme() =
        let p = SettingsColors.current()
        this.BackColor <- p.surface
        this.ForeColor <- p.text
        for child in this.Controls do
            child.BackColor <- this.BackColor
            child.ForeColor <- this.ForeColor
        this.Invalidate()
    override this.OnPaintBackground(e) =
        let p = SettingsColors.current()
        e.Graphics.Clear(if not this.Surroundings.IsEmpty then this.Surroundings
                         elif isNull this.Parent then p.background else this.Parent.BackColor)
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        if this.Width>2 && this.Height>2 then
            let radius = if pill then float32 this.Height/2.0f else SettingsShapes.controlRadius()
            use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) radius
            use fill = new SolidBrush(this.BackColor)
            e.Graphics.FillPath(fill,shape)
            if pill then
                use border =
                    if this.ContainsFocus then new Pen(p.accent,float32(Dpi.scaleF 1.5))
                    else new Pen(if this.Border.IsEmpty then p.border else this.Border)
                e.Graphics.DrawPath(border,shape)
            // A field as WinUI draws one: a line along its foot, the accent while typed in.
            else SettingsShapes.drawControlEdge e.Graphics shape (SettingsShapes.outlineRect this.Width this.Height) true (typing()) this.Border p

type SettingsTextInput(editor:Control) as this =
    inherit SettingsInputFrame()
    do
        match editor with
        | :? TextBoxBase as text -> text.BorderStyle <- BorderStyle.None
        | _ -> ()
        editor.Dock <- DockStyle.None
        this.Controls.Add(editor)
        // Native text boxes can change their height when their font or HWND is realized.
        editor.SizeChanged.Add(fun _ -> this.PerformLayout())
        editor.HandleCreated.Add(fun _ -> this.PerformLayout())
        this.Layout.Add(fun _ ->
            editor.SetBounds(Dpi.scale 12+this.LeadingSpace,max 0 ((this.Height-editor.Height)/2),
                             max 1 (this.Width-Dpi.scale 24-this.LeadingSpace-this.TrailingSpace),editor.Height))
    member val LeadingSpace = 0 with get,set
    member val TrailingSpace = 0 with get,set
    /// A press on the frame round the text lands in the text, as on a native box's own margin:
    /// it takes the focus, the caret goes to the nearest place and shows at once, and a drag
    /// selects from there. Missed, the press left the caret mid-blink, hidden for a moment.
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        match editor with
        | :? TextBoxBase as text when e.Button=MouseButtons.Left && text.Enabled && text.IsHandleCreated ->
            let inside = text.PointToClient(this.PointToScreen(e.Location))
            let x = max 0 (min (text.ClientSize.Width-1) inside.X)
            let y = max 0 (min (text.ClientSize.Height-1) inside.Y)
            // The box takes the pointer from here, so the release and any drag reach it.
            this.Capture <- false
            let message = if e.Clicks>=2 then 0x203 else 0x201 // WM_LBUTTONDBLCLK, WM_LBUTTONDOWN
            WinUserApi.SendMessage(text.Handle,message,IntPtr(1),IntPtr((y <<< 16) ||| (x &&& 0xFFFF))) |> ignore
        | _ -> ()

type SettingsNumberInput() as this =
    inherit SettingsInputFrame()
    let changed = Event<EventArgs>()
    let mutable minimum = 0M
    let mutable maximum = 100M
    let mutable value = 0M
    let text = new TextBox(BorderStyle=BorderStyle.None,Text="0",TextAlign=HorizontalAlignment.Left)
    let minus = new SettingsActionButton(Text="−",Sign='−',TabStop=false,AccessibleName=tr Strings.Appearance.decrease)
    let plus = new SettingsActionButton(Text="+",Sign='+',TabStop=false,AccessibleName=tr Strings.Appearance.increase)
    let sync() = text.Text <- value.ToString("0",CultureInfo.InvariantCulture)
    let setValue next =
        let next = max minimum (min maximum (Decimal.Truncate next))
        let different = next<>value
        value <- next
        sync()
        if different then changed.Trigger(EventArgs.Empty)
    let commit() =
        match Decimal.TryParse(text.Text,NumberStyles.Integer,CultureInfo.InvariantCulture) with
        | true,next -> setValue next
        | _ -> sync()
    do
        this.Width <- Dpi.scale SettingsShapes.editorWidth
        this.Controls.AddRange([|text :> Control;minus :> Control;plus :> Control|])
        this.Layout.Add(fun _ ->
            let size = Dpi.scale 26
            plus.SetBounds(this.Width-size-Dpi.scale 4,(this.Height-size)/2,size,size)
            minus.SetBounds(plus.Left-size-Dpi.scale 2,plus.Top,size,size)
            text.SetBounds(Dpi.scale 12,(this.Height-text.Height)/2,max 1 (minus.Left-Dpi.scale 18),text.Height))
        text.LostFocus.Add(fun _ -> commit())
        // A whole number in range is the value as soon as it is typed, left as typed: Esc, which
        // puts back the value, then kept it, where it had brought back the one before typing.
        text.TextChanged.Add(fun _ ->
            match Decimal.TryParse(text.Text,NumberStyles.Integer,CultureInfo.InvariantCulture) with
            | true,next when next>=minimum && next<=maximum && next<>value ->
                value <- next
                changed.Trigger(EventArgs.Empty)
            | _ -> ())
        text.KeyDown.Add(fun e ->
            match e.KeyCode with
            | Keys.Enter -> commit(); e.SuppressKeyPress <- true
            | Keys.Escape -> sync(); e.SuppressKeyPress <- true
            | Keys.Up -> commit(); setValue(value+1M); e.SuppressKeyPress <- true
            | Keys.Down -> commit(); setValue(value-1M); e.SuppressKeyPress <- true
            | _ -> ())
        // The keys stay in the box: on the button, Esc and Enter reached nothing.
        // Held down, a button steps again after a pause and then ever faster, as Windows' own
        // spin buttons do. The click that ends a press has already stepped.
        let step delta = commit(); setValue(value+delta); text.Focus() |> ignore
        let repeat = new Timer()
        let mutable held = 0M
        let mutable repeats = 0
        let mutable pressed = false
        repeat.Tick.Add(fun _ ->
            repeats <- repeats+1
            repeat.Interval <- max 30 (120-repeats*6)
            step held
            if value=minimum || value=maximum then repeat.Stop())
        let stopRepeat() = repeat.Stop()
        for button,delta in [minus,-1M;plus,1M] do
            button.MouseDown.Add(fun e ->
                if e.Button=MouseButtons.Left then
                    pressed <- true
                    held <- delta
                    repeats <- 0
                    step delta
                    repeat.Interval <- 400
                    repeat.Start())
            button.MouseUp.Add(fun _ -> stopRepeat())
            button.MouseCaptureChanged.Add(fun _ -> stopRepeat())
            button.Click.Add(fun _ -> if pressed then pressed <- false else step delta)
        this.Disposed.Add(fun _ -> repeat.Dispose())
    member _.Minimum with get() = minimum and set(v) = minimum <- v
    member _.Maximum with get() = maximum and set(v) = maximum <- v
    member _.Value with get() = value and set(v) = setValue v
    /// The box typed in, for a host that acts on its keys, as the palette does on Enter.
    member _.TextBox = text
    member _.ValueChanged = changed.Publish

/// The number field owns the value and keyboard focus, including during a drag.
type internal SettingsNumberSlider(field:SettingsNumberInput,dragChanged:bool -> unit) as this =
    inherit Control(TabStop=false,Cursor=Cursors.Hand,AccessibleRole=AccessibleRole.Slider,
                    AccessibleName=field.AccessibleName)
    let inset() = Dpi.scale 9
    let span() = max 1 (this.Width-2*inset())
    let range = field.Maximum - field.Minimum
    let mutable dragOffset = None
    let setAt x =
        let offset = max 0 (min (span()) (x-inset()))
        if dragOffset <> Some offset then
            let first = dragOffset.IsNone
            dragOffset <- Some offset
            if first then dragChanged true
            let value = field.Minimum + Math.Round(decimal offset * range / decimal (span()),MidpointRounding.AwayFromZero)
            if first || field.Value<>value then field.Value <- value
            this.Invalidate()
    let finish() =
        if dragOffset.IsSome then
            dragOffset <- None
            this.Invalidate()
            dragChanged false
    do
        this.DoubleBuffered <- true
        field.ValueChanged.Add(fun _ -> this.Invalidate())
        field.EnabledChanged.Add(fun _ -> this.Enabled <- field.Enabled)
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            field.TextBox.Focus() |> ignore
            this.Capture <- true
            setAt e.X
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        if dragOffset.IsSome && e.Button=MouseButtons.Left then setAt e.X
    override this.OnMouseUp(e) =
        if dragOffset.IsSome && e.Button=MouseButtons.Left then
            setAt e.X
            finish()
        base.OnMouseUp(e)
    override this.OnMouseCaptureChanged(e) =
        base.OnMouseCaptureChanged(e)
        if not this.Capture then finish()
    override this.OnPaint(e) =
        let g = e.Graphics
        let theme = SettingsColors.current()
        let inset = inset()
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let offset =
            match dragOffset with
            | Some pixels -> pixels
            | None -> int (Math.Round(decimal (span()) * (field.Value-field.Minimum) / range))
        let x = inset + offset
        let y = this.Height/2
        let ink = if this.Enabled then theme.accent else theme.disabledText
        use rail = new Pen((if this.Enabled then theme.muted else theme.border),float32 (Dpi.scale 3))
        rail.StartCap <- Drawing2D.LineCap.Round
        rail.EndCap <- Drawing2D.LineCap.Round
        g.DrawLine(rail,inset,y,inset+span(),y)
        rail.Color <- ink
        g.DrawLine(rail,inset,y,x,y)
        let circle color radius =
            let r = Dpi.scale radius
            use brush = new SolidBrush(color:Color)
            g.FillEllipse(brush,x-r,y-r,2*r,2*r)
        circle theme.border 8
        circle theme.surface 7
        circle ink (if dragOffset.IsSome then 4 else 5)

/// Keys the palette names (Tab, Esc, Alt + Enter): a thin rounded outline round each key, with
/// nothing filled in, so a key reads apart from the buttons and segments around it. The
/// Shortcuts page's chips are values to edit, and keep their filled look.
module KeyCaps =
    /// The outline round one key.
    let outline (g:Graphics) (bounds:Rectangle) (p:SettingsPalette) =
        // Plainer than a field's border, which vanishes round a small key on a field.
        let edge = if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(140,p.muted)
        use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X+0.5f,float32 bounds.Y+0.5f,float32 bounds.Width-1.0f,float32 bounds.Height-1.0f)) (float32(Dpi.scale 4))
        use pen = new Pen(edge)
        let smoothing = g.SmoothingMode
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.DrawPath(pen,shape)
        g.SmoothingMode <- smoothing
    /// The keys of a shortcut written as "Alt+Enter", each in a cap of its own.
    let keys (shortcut:string) = shortcut.Split([|'+'|],StringSplitOptions.RemoveEmptyEntries) |> List.ofArray
    let private capWidth (font:Font) height (key:string) =
        max height (TextRenderer.MeasureText(key,font,Size.Empty,TextFormatFlags.NoPadding).Width+Dpi.scale 10)
    /// The room between two caps, where a + joins them.
    let private joinWidth padding (font:Font) = TextRenderer.MeasureText("+",font,Size.Empty,TextFormatFlags.NoPadding).Width+Dpi.scale padding
    /// How wide the caps of a shortcut are, side by side with a + between them.
    let widthWithJoinPadding padding (font:Font) height shortcut =
        let caps = keys shortcut
        (caps |> List.sumBy (capWidth font height))+joinWidth padding font*(max 0 (caps.Length-1))
    let width font height shortcut = widthWithJoinPadding 8 font height shortcut
    /// The caps of a shortcut, from a point, a + between them and their names in the muted
    /// colour; their width.
    let drawWithJoinPadding padding (g:Graphics) (font:Font) (x:int) (y:int) height (shortcut:string) (p:SettingsPalette) =
        let centred = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter
        let ink = if SystemInformation.HighContrast then SystemColors.WindowText else p.muted
        let join = joinWidth padding font
        let right =
            keys shortcut |> List.fold(fun (left,first) key ->
                let left =
                    if first then left
                    else
                        TextRenderer.DrawText(g,"+",font,Rectangle(left,y,join,height),ink,centred ||| TextFormatFlags.NoPadding)
                        left+join
                let bounds = Rectangle(left,y,capWidth font height key,height)
                outline g bounds p
                TextRenderer.DrawText(g,key,font,bounds,ink,centred)
                bounds.Right,false) (x,true) |> fst
        right-x
    let draw g font x y height shortcut palette = drawWithJoinPadding 8 g font x y height shortcut palette

/// Click (or Enter/Space) to record, press the combination, Esc to cancel.
/// The × button, or Backspace/Delete while recording, removes the shortcut (0); see AnyKey for
/// keys to send, where those are keys like any other.
type SettingsShortcutInput() as this =
    inherit SettingsInputFrame()
    let changed = Event<EventArgs>()
    let mutable shortcut = 0
    /// In a sequence, the keys pressed after the first.
    let mutable following : int list = []
    let mutable recording = false
    /// In a sequence, whether a key was taken in this recording, so the next adds to it.
    let mutable takenThisTime = false
    /// In a sequence, a pause after a key ends the recording.
    let pauseTimer = new Timer(Interval=3000)
    let mutable sequential = false
    let mutable reservedShortcuts : int list = []
    let prompt() = if sequential then Strings.Shortcuts.pressKeys else Strings.Shortcuts.pressShortcut
    let mutable hovering = false
    let mutable hoveringClear = false
    /// Off once a recording ends, so a focused but idle box does not look like it is listening.
    let mutable focusCue = false
    /// Text and whether it reports an error (red) rather than a notice (muted).
    let mutable message : (string * bool) option = None
    let messageChanged = Event<string option>()
    let unchanged = Event<EventArgs>()
    /// Modifiers already down as recording starts, such as the Alt of Alt+Enter: not shown as
    /// pressed until let go and pressed again.
    let mutable heldAtStart = Keys.None
    /// The last combination pressed while recording, taken or not, to name beside a refusal.
    let mutable lastPressed = 0
    let mutable conflictCapture : ShortcutConflictCapture option = None
    let messageTimer = new Timer(Interval=2500)
    let clearMessage() =
        messageTimer.Stop()
        if message.IsSome then message <- None; messageChanged.Trigger None
    let showMessage error text = message <- Some(text,error); messageTimer.Stop(); messageTimer.Start(); messageChanged.Trigger(Some text); this.Invalidate()
    /// Recording or not, with the app's own global shortcuts standing aside meanwhile, so the keys
    /// pressed reach the box rather than run what they are bound to.
    let mutable rawToken = 0
    let isWinPressed() = Win32Helper.IsKeyPressed(int Keys.LWin) || Win32Helper.IsKeyPressed(int Keys.RWin)
    let mutable recordRawCode : (int -> unit) = ignore
    let beginRawCapture() =
        let target = ShortcutRecording.Target this
        let captureTab = this.CaptureTab
        let mutable token = 0
        let deliver action = target.Deliver(fun () -> if recording && rawToken=token then action())
        token <- ShortcutRecording.registerRawCapture (fun (vk,ctrl,alt,shift,win) ->
            let key = enum<Keys>(vk &&& 0xFF)
            if AltMenuMask.isMaskKey vk || not target.Focused then false
            elif SettingsShortcut.isModifier key then deliver (fun () -> this.Invalidate()); false
            // Tab alone moves focus; its chords must be taken before the shell handles them.
            elif key=Keys.Tab && not captureTab && not (ctrl || alt || shift || win) then false
            else
                let code = SettingsShortcut.encodeVk vk ctrl alt shift win
                // Ordinary keys reach ProcessCmdKey after keyboard remappers have run.
                // Shell chords and registered hotkeys can bypass the focused control.
                if win || alt || (ctrl && key=Keys.Escape) || key=Keys.PrintScreen ||
                   (key>=Keys.BrowserBack && key<=Keys.LaunchApplication2) ||
                   SettingsShortcut.registeredElsewhere IntPtr.Zero code then
                    deliver (fun () -> recordRawCode code)
                    true
                else false)
        rawToken <- token
    let setRecording value =
        if value<>recording then
            recording <- value
            takenThisTime <- false
            pauseTimer.Stop()
            if value then
                ShortcutRecording.start()
                if this.AnyKey then
                    beginRawCapture()
                else
                    conflictCapture <- Some(new ShortcutConflictCapture(this,fun keys ->
                        lastPressed <- SettingsShortcut.encode keys
                        showMessage true (tr Strings.Shortcuts.inUseByAnotherApp)))
            else
                if rawToken<>0 then
                    ShortcutRecording.releaseRawCapture rawToken
                    rawToken <- 0
                conflictCapture |> Option.iter(fun capture -> (capture :> IDisposable).Dispose())
                conflictCapture <- None
                ShortcutRecording.stop()
    let stopRecording() = if recording then setRecording false; focusCue <- false; this.Invalidate()
    let codes() = if shortcut=0 then [] else shortcut::following
    let keysHeld() =
        ShortcutRecording.rawKeys.HasHeldKeys || Control.ModifierKeys<>Keys.None || isWinPressed() ||
        (codes() |> List.exists(fun code -> Win32Helper.IsKeyPressed(code &&& 0xFF)))
    let waitForNext() =
        if recording && takenThisTime then
            pauseTimer.Stop()
            if following.Length>=2 && not (keysHeld()) then stopRecording() else pauseTimer.Start()
    /// The × shows while the pointer is on the box, or it has the keyboard focus, so it takes no
    /// room the rest of the time.
    let canClear() = shortcut<>0 && not recording && message.IsNone && (hovering || this.Focused)
    let commit next =
        // The keys come back before the new one is taken, so a key held elsewhere is still refused.
        clearMessage()
        setRecording false
        focusCue <- false
        if next<>shortcut then
            this.Shortcut <- next
            changed.Trigger(EventArgs.Empty)
        else
            if next<>0 then showMessage false (tr Strings.Shortcuts.alreadySet)
            unchanged.Trigger(EventArgs.Empty)
        this.Invalidate()
    let takeAnyCode code =
        lastPressed <- code
        if not sequential then commit code
        elif not takenThisTime || following.Length<2 then
            // The first keys of a recording start the sequence again; the next are added.
            let current = if shortcut=0 then [] else shortcut::following
            let keys = if takenThisTime then current @ [lastPressed] else [lastPressed]
            takenThisTime <- true
            this.Sequence <- keys
            changed.Trigger(EventArgs.Empty)
            waitForNext()
    do recordRawCode <- takeAnyCode
    /// Key caps padded tightly, so three keys and the clear button fit the editors' width.
    let capHeight() = this.Height-Dpi.scale 14
    let capWidth (label:string) = max (capHeight()) (TextRenderer.MeasureText(label,this.Font,Size.Empty,TextFormatFlags.NoPadding).Width+Dpi.scale 8)
    /// The room for the comma between the keys of a sequence.
    let commaWidth() = TextRenderer.MeasureText(",",this.Font,Size.Empty,TextFormatFlags.NoPadding).Width+Dpi.scale 6
    let capsFor (combos:int list) =
        let caps = combos |> List.sumBy(fun code -> SettingsShortcut.parts code |> List.sumBy(fun label -> capWidth label+Dpi.scale 2))
        Dpi.scale 8+caps+commaWidth()*(max 0 (combos.Length-1))
    let capsEnd() = capsFor (codes())
    let clearWidth() = Dpi.scale 18+Dpi.scale 3
    /// At the right edge, shown only while the pointer is on the box or it has the focus.
    let clearBounds() =
        let size = Dpi.scale 18
        Rectangle(this.Width-size-Dpi.scale 3,(this.Height-size)/2,size,size)
    /// As wide as its key caps and clear button, or its prompt, need, and no narrower than the
    /// other editors, so the rows line up.
    let fitWidth() =
        let measure (text:string) = TextRenderer.MeasureText(text,this.Font,Size.Empty,TextFormatFlags.NoPadding).Width
        let clear = if shortcut<>0 then clearWidth() else Dpi.scale 8
        let prompts = [prompt();Strings.Shortcuts.notSet] |> List.map(fun text -> Dpi.scale 12+measure (tr text)+Dpi.scale 12)
        // Keys one after another: as wide from the start as three of them, Ctrl+A, Ctrl+B, Ctrl+C,
        // with the clear button, so the box and the one beside it stay put as keys are added.
        let room =
            if sequential then [capsFor [0x241;0x242;0x243]+clearWidth()]
            else reservedShortcuts |> List.map(fun code -> capsFor [code]+clearWidth())
        let wanted = List.max ((capsEnd()+clear)::prompts@room)
        let width = max (Dpi.scale SettingsShapes.editorWidth) wanted
        if this.Dock<>DockStyle.Fill && this.Width<>width then this.Width <- width
    do
        this.Width <- Dpi.scale SettingsShapes.editorWidth
        this.TabStop <- true
        this.Cursor <- Cursors.Hand
        this.SetStyle(ControlStyles.Selectable ||| ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer,true)
        this.AccessibleRole <- AccessibleRole.HotkeyField
        messageTimer.Tick.Add(fun _ -> clearMessage(); this.Invalidate())
        let release = ShortcutRecording.rawKeys.Released.Subscribe(fun () -> waitForNext())
        pauseTimer.Tick.Add(fun _ -> if not (keysHeld()) then stopRecording())
        // Closed while recording, as the palette's box can be: the keys come back all the same.
        this.Disposed.Add(fun _ -> release.Dispose(); setRecording false; messageTimer.Dispose(); pauseTimer.Dispose())
    /// The keys, the first of a sequence; set, the only ones.
    member this.Shortcut
        with get() = shortcut
        and set(value) = this.Sequence <- (if value=0 then [] else [value])
    /// The keys pressed one after another, empty for none.
    member _.Sequence
        with get() = codes()
        and set(value:int list) =
            match value with
            | first::rest -> shortcut <- first; following <- rest
            | [] -> shortcut <- 0; following <- []
            this.AccessibleDescription <- String.Join(", ",codes() |> List.map(fun code -> String.Join(" + ",SettingsShortcut.parts code)))
            fitWidth()
            this.Invalidate()
    /// For keys sent to a window one after another: while recording, each one pressed is added,
    /// up to three, and a pause ends it. Only with AnyKey.
    member _.Sequential with get() = sequential and set(value) = sequential <- value; fitWidth()
    /// Keep sibling fields aligned when a default chord needs more room than a standard editor.
    member internal _.ReserveShortcuts defaults =
        reservedShortcuts <- defaults
        fitWidth()
    override this.OnFontChanged(e) = base.OnFontChanged(e); fitWidth()
    member _.Changed = changed.Publish
    member _.IsRecording = recording
    /// A recording that ended on the shortcut the box already had.
    member _.Unchanged = unchanged.Publish
    /// The last combination pressed while recording, taken or not.
    member _.LastPressed = lastPressed
    /// Whether the message shown is a refusal rather than a notice such as "already set".
    member _.MessageIsError = message |> Option.exists snd
    /// The box's notice or error as it comes and goes, for a host that shows it elsewhere.
    member _.MessageChanged = messageChanged.Publish
    /// Draws its notice or error in place of the shortcut; off where the host shows it beside.
    member val ShowsMessage = true with get,set
    /// For a key of the lists, used only in the palette and the window search: Tab may be one.
    member val InList = false with get,set
    /// For keys sent to a window, as a gesture's, rather than caught across the desktop: any key
    /// is taken, with or without Ctrl or Alt, Esc, Enter, Backspace and Delete among them. Tab
    /// alone still moves on, a click elsewhere stops the recording, and the × removes the keys.
    member val AnyKey = false with get,set
    /// An explicitly armed trigger recorder accepts Tab as the source of a remapping.
    member val CaptureTab = false with get,set
    /// Whether the accent outline is drawn: while recording, or on fresh keyboard focus.
    member this.IsHighlighted = recording || (this.Focused && focusCue)
    /// The notice or error currently shown in place of the shortcut, if any.
    member _.Message = message |> Option.map fst
    /// Restores a previous shortcut and says why the new one was not kept.
    member this.Reject(previous,reason) = this.Shortcut <- previous; showMessage true reason
    /// Says something of the shortcut just kept, in the muted colour, as "already set" is.
    member this.Notice(text) = showMessage false text
    member this.StartRecording() =
        clearMessage()
        heldAtStart <- Control.ModifierKeys
        // A restarted sequence must reject keys already queued for the previous sequence.
        if recording && this.AnyKey then beginRawCapture() else setRecording true
        takenThisTime <- false
        pauseTimer.Stop()
        if not this.Focused then this.Focus() |> ignore
        this.Invalidate()
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hovering <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovering <- false; hoveringClear <- false; this.Invalidate()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let over = canClear() && (clearBounds()).Contains(e.Location)
        if over<>hoveringClear then hoveringClear <- over; this.Invalidate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            if canClear() && (clearBounds()).Contains(e.Location) then hoveringClear <- false; commit 0
            elif recording then stopRecording()
            else this.StartRecording()
    /// Removes the shortcut, as the × button does.
    member this.Clear() = commit 0
    member this.SelectPreset(code) =
        stopRecording()
        clearMessage()
        this.Sequence <- [code]
        changed.Trigger(EventArgs.Empty)
    override this.OnGotFocus(e) = base.OnGotFocus(e); focusCue <- true; this.Invalidate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); stopRecording(); this.Invalidate()
    override this.IsInputKey(key) = recording || base.IsInputKey(key)
    override this.ProcessCmdKey(msg:byref<Message>,keyData:Keys) =
        let key = keyData &&& Keys.KeyCode
        if not recording then
            if (key=Keys.Enter || key=Keys.Space) && keyData=key then this.StartRecording(); true
            else base.ProcessCmdKey(&msg,keyData)
        // The low-level hook lets the menu mask reach Windows; WinForms delivers it here too.
        elif AltMenuMask.isMaskKey (int key) then true
        elif this.AnyKey && not this.CaptureTab && key=Keys.Tab && keyData=key then stopRecording(); base.ProcessCmdKey(&msg,keyData)
        elif this.AnyKey && not (SettingsShortcut.isModifier key) then
            // Bit 30 is set for auto-repeat, even if Ctrl was released while the key stayed down.
            if not sequential || msg.LParam.ToInt64() &&& (1L <<< 30)=0L then
                takeAnyCode (SettingsShortcut.encodeWithWin keyData (isWinPressed()))
            true
        elif key=Keys.Escape && keyData=key then stopRecording(); true
        elif (key=Keys.Back || key=Keys.Delete) && keyData=key then commit 0; true
        // Enter alone while nothing is held: no shortcut, as Backspace.
        elif key=Keys.Enter && keyData=key then commit 0; true
        elif SettingsShortcut.isModifier key then this.Invalidate(); true
        else
            lastPressed <- SettingsShortcut.encode keyData
            match SettingsShortcut.reservedFor keyData with
            | Some why -> showMessage true (tr why)
            | None when this.InList && SettingsShortcut.isAcceptableInList keyData -> commit lastPressed
            | None when not this.InList && SettingsShortcut.isAcceptable keyData -> commit lastPressed
            | None when this.InList -> showMessage true (tr Strings.Shortcuts.includeCtrlAltOrTab)
            | None -> showMessage true (tr Strings.Shortcuts.includeCtrlOrAlt)
            true
    override this.OnKeyUp(e) =
        base.OnKeyUp(e)
        waitForNext()
        heldAtStart <- heldAtStart &&& Control.ModifierKeys
        if recording then this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let active = this.IsHighlighted
        if active || hovering then
            // A 2px pen needs its centre half a pixel in to cover the two edge rows; a 1px pen none.
            let inset = if recording then 0.5f else 0.0f
            use shape = SettingsShapes.rounded (RectangleF(inset,inset,float32(this.Width-1)-2.0f*inset,float32(this.Height-1)-2.0f*inset)) (SettingsShapes.controlRadius())
            use pen = new Pen((if active then p.accent else p.muted),(if recording then 2.0f else 1.0f))
            g.DrawPath(pen,shape)
        let left = Dpi.scale 8
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis
        let textArea x = Rectangle(x,0,max 1 (this.Width-x-Dpi.scale 8),this.Height)
        let chipsFrom start (labels:string list) =
            let height = capHeight()
            let top = (this.Height-height)/2
            labels |> List.fold(fun x label ->
                let bounds = Rectangle(x,top,capWidth label,height)
                use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X+0.5f,float32 bounds.Y+0.5f,float32 bounds.Width-1.0f,float32 bounds.Height-1.0f)) (float32(Dpi.scale 4))
                use fill = new SolidBrush(p.selection)
                use border = new Pen(p.border)
                g.FillPath(fill,shape)
                g.DrawPath(border,shape)
                // Centred by its ink, not its advance: a symbol such as ] sits to one side of
                // the space the font gives it, and looked off centre in its cap.
                // A tall symbol (a bracket or a slash) is centred by its ink up and down too: it
                // reaches below the baseline and sat low. Short marks (. , ') keep the text line.
                let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding
                let line = TextRenderer.MeasureText(g,label,this.Font,Size.Empty,flags)
                let ink =
                    use outline = new GraphicsPath()
                    outline.AddString(label,this.Font.FontFamily,int this.Font.Style,this.Font.SizeInPoints*g.DpiY/72.0f,PointF.Empty,StringFormat.GenericTypographic)
                    outline.GetBounds()
                let textX =
                    if ink.Width>0.0f then bounds.X+int(Math.Round(float bounds.Width/2.0-float(ink.X+ink.Width/2.0f)))
                    else bounds.X+(bounds.Width-line.Width)/2
                let tall = label.Length=1 && not (Char.IsLetterOrDigit label.[0]) && ink.Height>=0.6f*float32 line.Height
                let textY =
                    if tall then bounds.Y+int(Math.Round(float bounds.Height/2.0-float(ink.Y+ink.Height/2.0f)))
                    else bounds.Y+(bounds.Height-line.Height)/2
                TextRenderer.DrawText(g,label,this.Font,Rectangle(textX,textY,line.Width+Dpi.scale 2,line.Height),p.text,flags)
                x+bounds.Width+Dpi.scale 2) start
        let chips labels = chipsFrom left labels
        let comma x =
            TextRenderer.DrawText(g,",",this.Font,Rectangle(x,0,commaWidth(),this.Height),p.muted,TextFormatFlags.NoPrefix ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)
            x+commaWidth()
        // The keys of a sequence, a comma between them; where they end.
        let sequence () =
            let right = if canClear() then (clearBounds()).Left else this.Width-left
            if capsEnd()<=right then
                codes() |> List.fold(fun (x,first) code -> chipsFrom (if first then x else comma x) (SettingsShortcut.parts code),false) (left,true) |> ignore
            else
                let bounds = Rectangle(left,0,max 0 (right-left),this.Height)
                TextRenderer.DrawText(g,SettingsShortcut.sequenceText (codes()),this.Font,bounds,p.text,flags)
        match (if this.ShowsMessage then message else None) with
        | Some(text,isError) -> TextRenderer.DrawText(g,text,this.Font,textArea (Dpi.scale 12),(if isError then p.error else p.muted),flags)
        | None when recording && sequential && takenThisTime -> sequence()
        | None when recording ->
            let held = SettingsShortcut.heldPartsWithWin (Control.ModifierKeys &&& ~~~heldAtStart) (this.AnyKey && isWinPressed())
            if held.IsEmpty then TextRenderer.DrawText(g,tr (prompt()),this.Font,textArea (Dpi.scale 12),p.muted,flags)
            else
                let x = chips held
                TextRenderer.DrawText(g,"+ …",this.Font,textArea x,p.muted,flags)
        | None ->
            if shortcut=0 then TextRenderer.DrawText(g,tr Strings.Shortcuts.notSet,this.Font,textArea (Dpi.scale 12),p.muted,flags)
            else sequence()
        if canClear() then
            let bounds = clearBounds()
            if hoveringClear then
                use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (SettingsShapes.controlRadius())
                use fill = new SolidBrush(p.hover)
                g.FillPath(fill,shape)
            let color = if hoveringClear then p.text else p.muted
            let em = float32(Dpi.scale 10)
            let mark = RectangleF(float32 bounds.X+(float32 bounds.Width-em)/2.0f,float32 bounds.Y+(float32 bounds.Height-em)/2.0f,em,em)
            if not (UiFace.glyph g 0xE711 mark color) then
                TextRenderer.DrawText(g,"✕",this.Font,bounds,color,
                    TextFormatFlags.NoPrefix ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)

module SettingsHsv =
    let color hue saturation value =
        let h = ((hue % 360.0)+360.0)%360.0 / 60.0
        let c = value*saturation
        let x = c*(1.0-abs(h%2.0-1.0))
        let r,g,b =
            if h<1.0 then c,x,0.0 elif h<2.0 then x,c,0.0
            elif h<3.0 then 0.0,c,x elif h<4.0 then 0.0,x,c
            elif h<5.0 then x,0.0,c else c,0.0,x
        let channel v = int(Math.Round((v+value-c)*255.0)) |> max 0 |> min 255
        Color.FromArgb(channel r,channel g,channel b)

module SettingsHex =
    let format (color:Color) = sprintf "#%06X" (color.ToArgb() &&& 0xFFFFFF)
    /// Six digits, with or without #; the short form doubles each digit, as in CSS: #3A7 is #33AA77.
    let parse (text:string) =
        let hex = text.Trim().TrimStart('#')
        let hex = if hex.Length=3 then String(hex.ToCharArray() |> Array.collect(fun c -> [|c;c|])) else hex
        match Int32.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture) with
        | true,value when hex.Length=6 -> Some(Color.FromArgb((value >>> 16) &&& 255,(value >>> 8) &&& 255,value &&& 255))
        | _ -> None

type SettingsColorPicker() as this =
    inherit Control()
    let changed = Event<Color>()
    let mutable hue,saturation,brightness = 0.0,0.0,1.0
    let mutable drag = 0
    let mutable pending = false
    let timer = new Timer(Interval=50)
    let swatchTips = new ToolTip()
    /// Quick colours for tabs: greys from black to white in even steps, far enough apart to tell
    /// at a glance as text colours, named by their codes; then the tab menu's own colours, by name.
    let greys =
        [0x000000;0x242424;0x494949;0x6D6D6D;0x929292;0xB6B6B6;0xDBDBDB;0xFFFFFF]
        |> List.map(fun rgb -> Color.FromRGB rgb,sprintf "#%06X" rgb)
    let tabColors =
        Theme.tabColorOrder |> List.truncate Theme.automaticColorCount |> List.map(fun index ->
            (Theme.tabPalette false).[index],tr Strings.Settings.tabColorNames.[index])
    let colors = Array.ofList (greys @ tabColors)
    let swatches = colors |> Array.mapi(fun index (color,name) ->
        let button = new Button(BackColor=color,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,TabIndex=index,AccessibleName=name)
        button.FlatAppearance.MouseOverBackColor <- color
        button.FlatAppearance.MouseDownBackColor <- color
        swatchTips.SetToolTip(button,name)
        button.Click.Add(fun _ ->
            timer.Stop()
            this.Color <- color
            changed.Trigger(color)
            // Hand the keys back, so arrows keep adjusting and Enter or Esc still close.
            this.Focus() |> ignore)
        this.Controls.Add(button)
        button)
    let applySwatchTheme() = for button in swatches do button.FlatAppearance.BorderColor <- (SettingsColors.current()).muted
    /// The colour's code under the swatches, when the picker stands alone rather than dropping
    /// from a field that shows the code itself.
    let mutable code : (SettingsTextInput * TextBox) option = None
    let mutable optionsHeight = 0
    let mutable fitOptions : unit -> unit = ignore
    let pickerSize() = Size(Dpi.scale 238,Dpi.scale 266)
    let footer() = (if code.IsSome then Dpi.scale 42 else 0) + optionsHeight
    let bottom() = this.Height-footer()
    /// Two rows of quick colours under the hue bar, eight to a row.
    let perRow = 8
    let svRect() = Rectangle(Dpi.scale 6,Dpi.scale 6,this.Width-Dpi.scale 12,bottom()-Dpi.scale 102)
    let hueRect() = Rectangle(Dpi.scale 6,bottom()-Dpi.scale 88,this.Width-Dpi.scale 12,Dpi.scale 20)
    /// The left of a column of swatches, and the right of the one before plus the gap: gaps sit
    /// only between swatches, so each row spans the hue bar exactly.
    let edge index =
        let hue = hueRect()
        hue.Left+index*(hue.Width+Dpi.scale 5)/perRow
    let layoutSwatches() =
        let gap = Dpi.scale 5
        swatches |> Array.iteri(fun index button ->
            let column,row = index%perRow,index/perRow
            button.SetBounds(edge column,bottom()-Dpi.scale 56+row*Dpi.scale 28,edge(column+1)-gap-edge column,Dpi.scale 22))
        // 12px under the swatches, as wide as their rows.
        code |> Option.iter(fun (field,_) ->
            field.SetBounds(edge 0,bottom()+Dpi.scale 6,edge perRow-gap-edge 0,Dpi.scale 30))
    /// While the code shows a colour picked another way, so it is not taken as typed.
    let mutable showingCode = false
    let showCode (color:Color) =
        code |> Option.iter(fun (_,hex) ->
            showingCode <- true
            hex.Text <- SettingsHex.format color
            showingCode <- false)
    let flush() =
        if pending then pending <- false; changed.Trigger(SettingsHsv.color hue saturation brightness)
    let changeAt (point:Point) =
        let clamp v = max 0.0 (min 1.0 v)
        if drag=1 then
            let rect = svRect()
            saturation <- clamp(float(point.X-rect.X)/float(max 1 (rect.Width-1)))
            brightness <- 1.0-clamp(float(point.Y-rect.Y)/float(max 1 (rect.Height-1)))
        elif drag=2 then
            let rect = hueRect()
            hue <- 359.99*clamp(float(point.X-rect.X)/float(max 1 (rect.Width-1)))
        if drag<>0 then pending <- true; this.Invalidate()
    do
        this.Size <- pickerSize()
        this.TabStop <- true
        this.AccessibleName <- tr Strings.Appearance.pickerHelp
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
        timer.Tick.Add(fun _ -> flush())
        this.Disposed.Add(fun _ -> timer.Dispose(); swatchTips.Dispose())
        this.SizeChanged.Add(fun _ -> layoutSwatches())
        changed.Publish.Add(showCode)
        layoutSwatches()
        applySwatchTheme()
    member _.Changed = changed.Publish
    member internal _.HasOptions = optionsHeight>0
    /// A hidden drop-down does not scale with the form when it moves to another monitor.
    member internal this.AddOptions(panel:Control,measure:unit -> Size) =
        this.Controls.Add(panel)
        fitOptions <- fun () ->
            let inset = Dpi.scale 6
            let picker,options = pickerSize(),measure()
            optionsHeight <- options.Height
            this.Size <- Size(max picker.Width (options.Width+2*inset),picker.Height+footer())
            panel.SetBounds(inset,this.Height-optionsHeight,this.Width-2*inset,options.Height)
        fitOptions()
    /// Adds the colour's code under the swatches, to read or type. No buttons, as no other colour
    /// box has them: the host closes it as it does those.
    member this.ShowCode() =
        if code.IsNone then
            let hex = new TextBox(MaxLength=7,CharacterCasing=CharacterCasing.Upper,Text=SettingsHex.format this.Color)
            let field = new SettingsTextInput(hex,AccessibleName=tr Strings.Appearance.chooseColor)
            code <- Some(field,hex)
            this.Controls.Add(field)
            // A whole code previews as it is typed; anything else waits and is put right on leaving.
            hex.TextChanged.Add(fun _ ->
                if not showingCode && hex.Text.TrimStart('#').Length=6 then
                    SettingsHex.parse hex.Text |> Option.iter(fun color -> this.Color <- color; changed.Trigger color))
            hex.LostFocus.Add(fun _ -> this.CommitCode())
            field.ApplyTheme()
            this.Height <- this.Height+Dpi.scale 42
            fitOptions()
            layoutSwatches()
    /// Takes the code as typed, the short form too, which is not previewed: #EEE is a step on the
    /// way to #EEEEEE. A code that is not a colour gives way to the colour picked.
    member this.CommitCode() =
        code |> Option.iter(fun (_,hex) ->
            match SettingsHex.parse hex.Text with
            | Some color when color.ToArgb()<>this.Color.ToArgb() -> this.Color <- color; changed.Trigger color
            | _ -> showCode this.Color)
    member _.CodeBox = code |> Option.map snd
    /// The picker outlives theme switches; refresh the swatch rims before each showing.
    member _.ApplyTheme() =
        fitOptions()
        applySwatchTheme()
        code |> Option.iter(fun (field,_) -> field.ApplyTheme())
    member _.Flush() = timer.Stop(); flush()
    member _.Color
        with get() = SettingsHsv.color hue saturation brightness
        and set(color:Color) =
            hue <- float(color.GetHue())
            let high = float(max color.R (max color.G color.B))/255.0
            let low = float(min color.R (min color.G color.B))/255.0
            brightness <- high
            saturation <- if high=0.0 then 0.0 else (high-low)/high
            pending <- false
            // A source button also changes the code. CommitCode must not
            // restore the previous fixed colour when this picker closes.
            showCode color
            this.Invalidate()
    override this.OnPaint(e) =
        e.Graphics.Clear(this.BackColor)
        let rect = svRect()
        // Gradients wrap round at their own edges, which drew the first row black and the first
        // column in the hue; spanning a pixel more each side keeps the wrap outside the square.
        let span = Rectangle.Inflate(rect,1,1)
        use spectrum = new LinearGradientBrush(span,Color.White,SettingsHsv.color hue 1.0 1.0,LinearGradientMode.Horizontal)
        e.Graphics.FillRectangle(spectrum,rect)
        use shade = new LinearGradientBrush(span,Color.FromArgb(0,0,0,0),Color.Black,LinearGradientMode.Vertical)
        e.Graphics.FillRectangle(shade,rect)
        let hueBounds = hueRect()
        use rainbow = new LinearGradientBrush(hueBounds,Color.Red,Color.Red,LinearGradientMode.Horizontal)
        let blend = new ColorBlend(7)
        blend.Colors <- [|Color.Red;Color.Yellow;Color.Lime;Color.Cyan;Color.Blue;Color.Magenta;Color.Red|]
        blend.Positions <- [|0.0f;1.0f/6.0f;2.0f/6.0f;0.5f;4.0f/6.0f;5.0f/6.0f;1.0f|]
        rainbow.InterpolationColors <- blend
        e.Graphics.FillRectangle(rainbow,hueBounds)
        e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
        let ring x y =
            let radius = float32(Dpi.scale 6)
            use outline = new Pen(Color.FromArgb(130,0,0,0),3.0f)
            use white = new Pen(Color.White,1.5f)
            let bounds = RectangleF(x-radius,y-radius,radius*2.0f,radius*2.0f)
            e.Graphics.DrawEllipse(outline,bounds)
            e.Graphics.DrawEllipse(white,bounds)
        ring (float32 rect.X+float32 saturation*float32(rect.Width-1)) (float32 rect.Y+float32(1.0-brightness)*float32(rect.Height-1))
        ring (float32 hueBounds.X+float32(hue/360.0)*float32(hueBounds.Width-1)) (float32(hueBounds.Y+hueBounds.Height/2))
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left then
            this.Focus() |> ignore
            drag <- if (svRect()).Contains(e.Location) then 1 elif (hueRect()).Contains(e.Location) then 2 else 0
            if drag<>0 then this.Capture <- true; timer.Start(); changeAt e.Location
    override this.OnMouseMove(e) = base.OnMouseMove(e); if drag<>0 then changeAt e.Location
    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        if e.Button=MouseButtons.Left then
            changeAt e.Location
            drag <- 0
            this.Capture <- false
            this.Flush()
    override this.IsInputKey(key) =
        match key &&& Keys.KeyCode with
        | Keys.Up | Keys.Down | Keys.Left | Keys.Right -> true
        | _ -> base.IsInputKey(key)
    override this.OnKeyDown(e) =
        let delta = if e.KeyCode=Keys.Left || e.KeyCode=Keys.Down then -1.0 else 1.0
        match e.KeyCode with
        | Keys.Up | Keys.Down | Keys.Left | Keys.Right ->
            if e.Shift then hue <- (hue+delta*3.0+360.0)%360.0
            elif e.KeyCode=Keys.Left || e.KeyCode=Keys.Right then saturation <- max 0.0 (min 1.0 (saturation+delta*0.01))
            else brightness <- max 0.0 (min 1.0 (brightness+delta*0.01))
            pending <- true
            flush()
            this.Invalidate()
            e.SuppressKeyPress <- true
        | _ -> base.OnKeyDown(e)

type SettingsColorInput() as this =
    inherit SettingsInputFrame()
    let changed = Event<unit>()
    let mutable color = Color.White
    let mutable sourceLabel = ""
    let text = new TextBox(BorderStyle=BorderStyle.None,MaxLength=7,CharacterCasing=CharacterCasing.Upper)
    let swatch = new Button(FlatStyle=FlatStyle.Flat,Text="",AccessibleName=tr Strings.Appearance.chooseColor,Cursor=Cursors.Hand)
    let picker = new SettingsColorPicker()
    let popup = new SettingsChoicePopup(AutoSize=true)
    let pickerKey = Event<Keys>()
    let sync() =
        text.Text <- SettingsHex.format color
        if sourceLabel<>"" then swatch.AccessibleName <- this.AccessibleName+" · "+sourceLabel+" · "+text.Text
        swatch.Invalidate()
    let commit (next:Color) =
        // Picking the current shade explicitly also detaches a linked colour.
        let different = sourceLabel<>"" || next.ToArgb()<>color.ToArgb()
        color <- next
        sync()
        if different then changed.Trigger()
    let commitText() =
        if sourceLabel="" then
            match SettingsHex.parse text.Text with
            | Some next -> commit next
            | None -> sync()
    let pickerKeys (e:KeyEventArgs) =
        if e.KeyCode=Keys.Escape || e.KeyCode=Keys.Enter then
            popup.Close()
            (if sourceLabel="" then text :> Control else swatch :> Control).Focus() |> ignore
            e.SuppressKeyPress <- true
            pickerKey.Trigger e.KeyCode
    let togglePicker() =
        if popup.Visible then popup.Close()
        else this.OpenPicker()
    do
        // A pill with a colour dot and its hex code, the colour itself kept to the dot.
        this.Width <- Dpi.scale 120
        this.Pill <- true
        swatch.FlatAppearance.BorderSize <- 0
        this.Controls.AddRange([|swatch :> Control;text :> Control|])
        this.Layout.Add(fun _ ->
            let size = Dpi.scale 24
            let inset = Dpi.scale 7
            let left = inset+size+Dpi.scale 6
            let right = Dpi.scale 12
            let width = if sourceLabel="" then size else max size (this.Width-inset-right)
            swatch.SetBounds(inset,(this.Height-size)/2,width,size)
            text.SetBounds(left,(this.Height-text.Height)/2,max 1 (this.Width-left-right),text.Height))
        swatch.GotFocus.Add(fun _ -> this.Invalidate())
        swatch.LostFocus.Add(fun _ -> this.Invalidate())
        // Keep the dot in step with a live preview without committing a partially
        // typed value or changing what Escape restores.
        text.TextChanged.Add(fun _ -> swatch.Invalidate())
        swatch.Paint.Add(fun e ->
            let p = SettingsColors.current()
            e.Graphics.Clear(this.BackColor)
            e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
            let size = Dpi.scale 16
            let dot = Rectangle((Dpi.scale 24-size)/2,(swatch.Height-size)/2,size,size)
            let shown = SettingsHex.parse text.Text |> Option.defaultValue color
            use fill = new SolidBrush(if swatch.Enabled then shown else p.disabledText)
            e.Graphics.FillEllipse(fill,dot)
            // A faint rim keeps a dot the colour of the field visible.
            use rim = new Pen(Color.FromArgb(65,p.text))
            e.Graphics.DrawEllipse(rim,dot)
            if sourceLabel<>"" then
                let left = Dpi.scale 30
                let label = Rectangle(left,0,max 1 (swatch.Width-left),swatch.Height)
                let flags = TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.EndEllipsis
                TextRenderer.DrawText(e.Graphics,sourceLabel,this.Font,label,p.text,flags))
        let host = new ToolStripControlHost(picker,Margin=Padding.Empty,Padding=Padding.Empty)
        popup.Items.Add(host) |> ignore
        popup.Closed.Add(fun e ->
            picker.Flush()
            // The drop-down takes Esc itself, before the picker sees the key, and closes for it.
            if e.CloseReason=ToolStripDropDownCloseReason.Keyboard then pickerKey.Trigger Keys.Escape)
        swatch.Click.Add(fun _ -> togglePicker())
        picker.Changed.Add(commit)
        picker.KeyDown.Add(pickerKeys)
        text.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Enter then commitText(); e.SuppressKeyPress <- true
            elif e.KeyCode=Keys.Escape then sync(); e.SuppressKeyPress <- true)
        text.LostFocus.Add(fun _ -> commitText())
        SettingsPopupLifetime.own this popup false
        SettingsPopupLifetime.toggleOn swatch None popup
        text.Text <- "#FFFFFF"
    /// The colour picker under the dot, as a click on the dot opens it.
    member this.OpenPicker() =
        if picker.HasOptions && not this.ContainsFocus then swatch.Focus() |> ignore
        commitText()
        picker.Color <- color
        picker.ApplyTheme()
        // Outlined in a colour of its own, the field sits on a surface it shares with the picker,
        // as on the palette; otherwise the picker is a settings page's popup.
        let framed = not this.Border.IsEmpty && not this.Surroundings.IsEmpty
        popup.BackColor <- if framed then this.Surroundings else (SettingsColors.current()).surface
        popup.Outline <- if framed then this.Border else Color.Empty
        picker.BackColor <- popup.BackColor
        // Under the field, its left edge with the field's.
        popup.Show(this,Point(0,this.Height+Dpi.scale 6))
        picker.Focus() |> ignore
    member _.PickerOpen = popup.Visible
    member _.Picker = picker
    member this.AddPickerOptions(panel:Control,measure:unit -> Size) =
        picker.AddOptions(panel,measure)
        for option:Control in panel.Controls do option.KeyDown.Add(pickerKeys)
        // The colour dot and linked source label open the same picker.
        this.Cursor <- Cursors.Hand
        text.Cursor <- Cursors.IBeam
        this.MouseClick.Add(fun e -> if e.Button=MouseButtons.Left then togglePicker())
        SettingsPopupLifetime.toggleOn this None popup
        let openKey (e:KeyEventArgs) =
            if e.KeyCode=Keys.F4 || (e.Alt && e.KeyCode=Keys.Down) then
                togglePicker()
                e.SuppressKeyPress <- true
        text.KeyDown.Add(openKey)
        swatch.KeyDown.Add(openKey)
        this.PerformLayout()
    /// A linked value shows its source in place of an editable hex code.
    member this.SourceLabel
        with get() = sourceLabel
        and set value =
            if value<>sourceLabel then
                sourceLabel <- value
                text.Visible <- (value="")
                if value="" then swatch.AccessibleName <- tr Strings.Appearance.chooseColor
                this.PerformLayout()
                sync()
    member _.PickerClosed = popup.Closed
    /// Esc or Enter in the picker, which closes it: a host may take either as its own.
    member _.PickerKey = pickerKey.Publish
    /// The hex code's box, for a host that acts on what is typed, as the palette does.
    member _.TextBox = text
    /// A live editor has saved this code. Keep it for Esc without moving the caret.
    member internal _.RememberAcceptedCode() =
        SettingsHex.parse text.Text |> Option.iter(fun next -> color <- next)
    override this.ApplyTheme() =
        base.ApplyTheme()
        swatch.Invalidate()
        picker.ApplyTheme()
    interface IPropEditor with
        member _.value
            with get() = box color
            and set(value) =
                color <- unbox<Color> value
                if popup.Visible && picker.Color.ToArgb()<>color.ToArgb() then picker.Color <- color
                sync()
        member _.control = this :> Control
        member _.changed = changed.Publish
