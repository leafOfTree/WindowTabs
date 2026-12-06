namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

/// What the Mouse gestures page and its dialog share: the colours they mark things with, the
/// names they give apps, and how a gesture's picture is played.
module GestureUi =
    let emptyMessage appScope enabled inherits =
        if not enabled then
            if appScope then Strings.MouseGestures.appGesturesOff else Strings.MouseGestures.everywhereOff
        elif appScope && inherits then Strings.MouseGestures.noOwnGestures
        else Strings.MouseGestures.noGesturesAdded
    /// "Overrides" and a gesture taken in this app: orange, which reads on light and dark alike.
    let warning() =
        if SystemInformation.HighContrast then SystemColors.Highlight
        elif ThemeService.currentIsDark() then Color.FromRGB(0xE8A33D) else Color.FromRGB(0xB06A00)
    let error() =
        if SystemInformation.HighContrast then SystemColors.WindowText
        elif ThemeService.currentIsDark() then Color.FromRGB(0xFF99A4) else Color.FromRGB(0xC42B1C)
    /// The gesture cells' ground, a step off the page's.
    let cellFill (p:SettingsPalette) =
        if SystemInformation.HighContrast then p.surface
        elif ThemeService.currentIsDark() then p.surface else Color.FromRGB(0xF7F7F6)
    let accent (p:SettingsPalette) = if SystemInformation.HighContrast then SystemColors.Highlight else p.accent
    let accentText (p:SettingsPalette) = if SystemInformation.HighContrast then SystemColors.Highlight else p.accentText
    /// Keep the translated labels, search aliases and saved command IDs in the same order.
    let commandChoice() =
        let commands = Commands.forGestures() |> Commands.inPaletteOrder
        let captions = Array.ofList (Strings.MouseGestures.chooseCommand :: (commands |> List.map(fun cmd -> cmd.text.caption)))
        let combo = SettingsUi.choice (captions |> Array.map tr)
        let aliases = captions |> Array.map Localization.all
        combo.SearchAliases <- Array.get aliases
        combo.SearchCue <- Some(tr Strings.MouseGestures.findCommand)
        combo.MaxRows <- Some 10
        combo.PromptFirst <- true
        combo.SelectedIndex <- 0
        commands,combo
    let programFields width (target:Control) (browse:Button) (nameInput:Control) (hiddenRow:Control) (args:Control) =
        let stretch = AnchorStyles.Left ||| AnchorStyles.Right
        let label caption =
            new Label(Text=tr caption,AutoSize=true,UseMnemonic=false,Tag="muted",Anchor=AnchorStyles.Left,Margin=Padding.Empty)
        let fields = new TableLayoutPanel(ColumnCount=2,RowCount=5,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                          MinimumSize=Size(width,0),MaximumSize=Size(width,0),Margin=Padding.Empty)
        fields.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        fields.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let title = label Strings.MouseGestures.programTarget
        title.Margin <- Padding(0,0,0,Dpi.scale 4)
        let path = new TableLayoutPanel(ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=stretch,Margin=Padding.Empty)
        path.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        path.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        target.Anchor <- stretch
        target.Margin <- Padding(0,0,Dpi.scale 6,0)
        browse.MinimumSize <- Size(Dpi.scale 72,target.Height)
        browse.Margin <- Padding.Empty
        path.Controls.Add(target,0,0)
        path.Controls.Add(browse,1,0)
        fields.Controls.Add(title,0,0)
        fields.Controls.Add(path,0,1)
        fields.SetColumnSpan(title,2)
        fields.SetColumnSpan(path,2)
        let gap = Dpi.scale 6
        for row,caption,input in [2,Strings.MouseGestures.name,nameInput;3,Strings.MouseGestures.programArgs,args] do
            let fieldLabel = label caption
            fieldLabel.Margin <- Padding(0,gap,Dpi.scale 8,0)
            input.Anchor <- stretch
            input.Margin <- Padding(0,gap,0,0)
            fields.Controls.Add(fieldLabel,0,row)
            fields.Controls.Add(input,1,row)
        hiddenRow.Anchor <- AnchorStyles.Right
        fields.Controls.Add(hiddenRow,1,4)
        fields
    /// With the system's animations off, the pictures stand still, whole.
    let animate() = SystemInformation.UIEffectsEnabled
    let private names = Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
    /// An app as people know it, from its file's description, else its file name.
    let appName (path:string) =
        match names.TryGetValue path with
        | true,name -> name
        | _ ->
            let name =
                try
                    let description = if IO.File.Exists path then Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription else null
                    if String.IsNullOrWhiteSpace description then IO.Path.GetFileNameWithoutExtension path else description.Trim()
                with _ -> IO.Path.GetFileNameWithoutExtension path
            names.[path] <- name
            name
    /// The table already shows sent keys in a keycap; only a distinct action name belongs beside it.
    let rowText action =
        let name = Commands.gestureActionText action
        match action with
        | GestureKeys(codes,_) ->
            let keys = SettingsShortcut.sequenceText codes
            Some keys,(if String.Equals(keys,name.Trim(),StringComparison.OrdinalIgnoreCase) then "" else name)
        | _ -> None,name
    let scopeName (scope:string option) = match scope with None -> tr Strings.MouseGestures.everywhere | Some path -> appName path
    /// Where an animation stands for a row: `start` in the clock's milliseconds, never started
    /// (infinity) when it is shown whole.
    let progress (now:float) (start:float) (loop:bool) =
        if not (animate()) || Double.IsInfinity start then 1.0,0.0
        else
            let elapsed = now-start
            if elapsed<0.0 then 0.0,0.0
            elif not loop && elapsed>=GestureGlyph.period then 1.0,0.0
            else GestureGlyph.frame elapsed
    let text (g:Graphics) (value:string) (font:Font) (bounds:Rectangle) (color:Color) =
        TextRenderer.DrawText(g,value,font,bounds,color,TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)
    let measure (value:string) (font:Font) = TextRenderer.MeasureText(value,font,Size.Empty,TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width
    let pill (g:Graphics) (bounds:Rectangle) (fill:Color) =
        use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (float32(Dpi.scale 4))
        use brush = new SolidBrush(fill)
        g.FillPath(brush,shape)
    let smallFont() = SettingsUi.font (SettingsUi.smallFamily()) 9.0f FontStyle.Regular
    let monoFont() = SettingsUi.font "Consolas" 9.5f FontStyle.Regular

/// Child editors handle captured keys before Escape reaches the dialog.
type GestureDialogForm() =
    inherit Form()
    override this.ProcessDialogKey(key) =
        if key=Keys.Escape then
            this.DialogResult <- DialogResult.Cancel
            true
        else base.ProcessDialogKey(key)

/// A native radio button for keyboard and accessibility, painted with the gesture palette.
type private GestureModeRadio() as this =
    inherit RadioButton()
    let mutable hot = false
    let textOffset() = Dpi.scale 22
    do this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.ResizeRedraw,true)
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); hot <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hot <- false; this.Invalidate()
    override this.GetPreferredSize(_) =
        let label = TextRenderer.MeasureText(this.Text,this.Font,Size.Empty,TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix)
        Size(textOffset()+label.Width,max (Dpi.scale 22) (label.Height+Dpi.scale 2))
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(this.BackColor)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let hovered = hot && this.Enabled
        let contrast = hovered && SystemInformation.HighContrast
        if hovered then
            use shape = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.controlRadius())
            use fill = new SolidBrush(if contrast then SystemColors.Highlight else p.hover)
            g.FillPath(fill,shape)
        let size = Dpi.scale 15
        let disk = RectangleF(1.0f,float32 (this.Height-size)/2.0f,float32 size,float32 size)
        if this.Checked then
            use fill = new SolidBrush(if contrast then SystemColors.HighlightText elif this.Enabled then p.accent else p.disabledText)
            g.FillEllipse(fill,disk)
        else
            use rim = new Pen((if contrast then SystemColors.HighlightText elif hovered then p.accent elif this.Enabled then p.muted else p.disabledText),float32(Dpi.scaleF 1.25))
            g.DrawEllipse(rim,disk)
        let label = Rectangle(textOffset(),0,max 0 (this.Width-textOffset()),this.Height)
        let ink = if contrast then SystemColors.HighlightText elif this.Enabled then p.text else p.disabledText
        GestureUi.text g this.Text this.Font label ink
        if this.Focused && this.ShowFocusCues then ControlPaint.DrawFocusRectangle(g,label,ink,this.BackColor)

module private ScreenGestureSettings =
    let table() = Services.settings.getValue("mouseTriggers") :?> MouseTriggerTable
    let save slot action =
        let next = MouseTriggers.setAction (table()) slot action
        Services.settings.setValue("mouseTriggers",box next)

/// Native focusable targets occupy their physical positions on the monitor outline.
type private ScreenGesturePicker(width:int, initial:ScreenGestureSlot option) as this =
    inherit TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let changed = Event<unit>()
    let group() = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding(0,0,0,Dpi.scale 4))
    let radio key caption =
        new GestureModeRadio(Name=key,Text=tr caption,AutoSize=true,UseMnemonic=false,Margin=Padding(0,0,Dpi.scale 12,0))
    let edge = radio "screen-edge" Strings.Settings.screenEdge.caption
    let corner = radio "screen-hot-corner" Strings.MouseGestures.cornerDwell
    let up = radio "screen-scroll-up" Strings.MouseGestures.scrollUp
    let down = radio "screen-scroll-down" Strings.MouseGestures.scrollDown
    let middle = radio "screen-middle-click" Strings.MouseGestures.middleClick
    let ways = group()
    let prompt = new Label(Text=tr Strings.MouseGestures.pickScreenPosition,Name="screen-position-prompt",Tag="muted",
                           AutoSize=true,MaximumSize=Size(width,0),UseMnemonic=false,Margin=Padding.Empty)
    let monitor = new TableLayoutPanel(ColumnCount=3,RowCount=3,Size=Size(width,Dpi.scale 116),Padding=Padding.Empty,
                                       Margin=Padding(0,Dpi.scale 2,0,Dpi.scale 6))
    let mutable selectedEdge = initial |> Option.bind(function EdgeInput(e,_) -> Some e | _ -> None)
    let mutable selectedCorner = initial |> Option.bind(function HotCorner c -> Some c | _ -> None)
    let locations = [
        EdgeInput(EdgeTop,ScrollUp),Strings.MouseGestures.edgeTop,1,0
        EdgeInput(EdgeBottom,ScrollUp),Strings.MouseGestures.edgeBottom,1,2
        EdgeInput(EdgeLeft,ScrollUp),Strings.MouseGestures.edgeLeft,0,1
        EdgeInput(EdgeRight,ScrollUp),Strings.MouseGestures.edgeRight,2,1
        HotCorner CornerTopLeft,Strings.MouseGestures.cornerTopLeft,0,0
        HotCorner CornerTopRight,Strings.MouseGestures.cornerTopRight,2,0
        HotCorner CornerBottomLeft,Strings.MouseGestures.cornerBottomLeft,0,2
        HotCorner CornerBottomRight,Strings.MouseGestures.cornerBottomRight,2,2 ]
    let slot() =
        if corner.Checked then selectedCorner |> Option.map HotCorner
        else selectedEdge |> Option.map(fun e -> EdgeInput(e,if middle.Checked then MiddleClick elif down.Checked then ScrollDown else ScrollUp))
    let targets = locations |> List.map(fun (position,label,x,y) ->
        let button = SettingsUi.button (tr label)
        button.Name <- sprintf "screen-target-%d-%d" x y
        button.AutoSize <- false
        button.MinimumSize <- Size.Empty
        button.Dock <- DockStyle.Fill
        let gap = Dpi.scale 3
        button.Margin <- Padding((if x=0 then 0 else gap),(if y=0 then 0 else gap),
                                 (if x=2 then 0 else gap),(if y=2 then 0 else gap))
        monitor.Controls.Add(button,x,y)
        position,button)
    let sync() =
        for position,button in targets do
            let visible,selected =
                match position with
                | EdgeInput(e,_) -> not corner.Checked,selectedEdge=Some e
                | HotCorner c -> corner.Checked,selectedCorner=Some c
            button.Visible <- visible
            button.Kind <- if selected then SettingsButtonKind.Primary else SettingsButtonKind.Standard
        ways.Visible <- not corner.Checked && selectedEdge.IsSome
        prompt.Visible <- (slot()).IsNone
        changed.Trigger()
    do
        for _ in 1..3 do
            monitor.ColumnStyles.Add(ColumnStyle(SizeType.Percent,1.0f)) |> ignore
            monitor.RowStyles.Add(RowStyle(SizeType.Percent,1.0f)) |> ignore
        monitor.Paint.Add(fun e ->
            let p = SettingsColors.current()
            use outline = SettingsShapes.rounded (SettingsShapes.outlineRect monitor.Width monitor.Height) (SettingsShapes.controlRadius())
            use pen = new Pen((if SystemInformation.HighContrast then SystemColors.WindowText else p.border),float32(Dpi.scaleF 1.0))
            e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
            e.Graphics.DrawPath(pen,outline))
        let types = group()
        types.Controls.AddRange [|edge;corner|]
        ways.Controls.AddRange [|up;down;middle|]
        let inputSlot = new Panel(Margin=ways.Margin)
        let fitInputs() = inputSlot.Size <- Size(width,max (prompt.GetPreferredSize(Size(width,0)).Height) (up.GetPreferredSize(Size.Empty).Height+up.Margin.Vertical))
        prompt.FontChanged.Add(fun _ -> fitInputs())
        up.FontChanged.Add(fun _ -> fitInputs())
        fitInputs()
        inputSlot.Controls.AddRange [|ways :> Control;prompt :> Control|]
        for control in [types :> Control;monitor :> Control;inputSlot :> Control] do this.Controls.Add(control)
        for position,button in targets do
            button.Click.Add(fun _ ->
                match position with
                | EdgeInput(e,_) when selectedEdge<>Some e -> selectedEdge <- Some e; sync()
                | HotCorner c when selectedCorner<>Some c -> selectedCorner <- Some c; sync()
                | _ -> ())
        match initial with Some(HotCorner _) -> corner.Checked <- true | _ -> edge.Checked <- true
        match initial with
        | Some(EdgeInput(_,ScrollDown)) -> down.Checked <- true
        | Some(EdgeInput(_,MiddleClick)) -> middle.Checked <- true
        | _ -> up.Checked <- true
        corner.CheckedChanged.Add(fun _ -> sync())
        for input in [up;down;middle] do input.CheckedChanged.Add(fun _ -> if input.Checked then sync())
        sync()
    member _.Slot = slot()
    member _.Changed = changed.Publish

/// The 16 gestures to pick from, each played while the pointer or the keyboard is on it, with a
/// dot on those in use: orange for this app's own, grey for those of every app.
type GestureGrid(scope:string option, table:MouseGestureTable) as this =
    inherit Control()
    let changed = Event<string>()
    let clock = Diagnostics.Stopwatch.StartNew()
    let timer = new Timer(Interval=16)
    let mutable selected : string option = None
    let mutable hovered = -1
    let mutable focused = 0
    let mutable playing = -1
    let mutable playStart = 0.0
    let own = match scope with None -> table.everywhere | Some path -> MouseGestures.appFor table path |> Option.map(fun app -> app.bindings) |> Option.defaultValue []
    let used gesture =
        match own |> List.tryFind(fun binding -> binding.gesture=gesture) with
        | Some binding -> Some(true,binding)
        | None when scope.IsSome -> table.everywhere |> List.tryFind(fun binding -> binding.gesture=gesture) |> Option.map(fun binding -> false,binding)
        | None -> None
    /// An app's own gesture that every app has too: it takes that one's place in the app.
    let alsoEverywhere gesture = scope.IsSome && table.everywhere |> List.exists(fun binding -> binding.gesture=gesture)
    let tile = 48
    let gap = 6
    let header = 26
    let tileRect index =
        let column,row = index % 8,index / 8
        Rectangle(Dpi.scale(column*(tile+gap)),Dpi.scale(header+row*(tile+gap)),Dpi.scale tile,Dpi.scale tile)
    let play index =
        if index<>playing then
            playing <- index
            playStart <- clock.Elapsed.TotalMilliseconds
            if index>=0 && GestureUi.animate() then timer.Start()
            this.Invalidate()
    let describe gesture =
        let words = tr (Strings.MouseGestures.drawn gesture)
        match used gesture with
        | Some(true,binding) ->
            let everywhere =
                table.everywhere |> List.tryFind(fun other -> scope.IsSome && other.gesture=gesture)
                |> Option.map(fun other -> "; "+tr Strings.MouseGestures.usedEverywhere+": "+Commands.gestureAction other) |> Option.defaultValue ""
            words+"; "+GestureUi.scopeName scope+": "+Commands.gestureAction binding+everywhere
        | Some(false,binding) -> words+"; "+tr Strings.MouseGestures.usedEverywhere+": "+Commands.gestureAction binding
        | None -> words
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.Selectable ||| ControlStyles.ResizeRedraw,true)
        this.TabStop <- true
        this.Size <- Size(Dpi.scale(8*tile+7*gap+4),Dpi.scale(header+2*tile+gap+4))
        this.AccessibleRole <- AccessibleRole.List
        this.AccessibleName <- tr Strings.MouseGestures.pickOne
        timer.Tick.Add(fun _ -> if playing<0 then timer.Stop() else this.Invalidate())
        this.Disposed.Add(fun _ -> timer.Dispose())
    member _.Changed = changed.Publish
    member _.Selected = selected
    /// Marks a gesture as chosen, as one drawn in the box is; None clears the mark.
    member this.Select(gesture:string option) =
        selected <- gesture
        gesture |> Option.iter(fun g -> focused <- List.findIndex ((=) g) MouseGestures.all)
        this.AccessibleDescription <- (gesture |> Option.map describe |> Option.defaultValue "")
        this.Invalidate()
    override this.OnPaint(e) =
        let g = e.Graphics
        let p = SettingsColors.current()
        g.Clear(if isNull this.Parent then p.background else this.Parent.BackColor)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let small = GestureUi.smallFont()
        // The legend, right-aligned: what each dot means here.
        let legend =
            match scope with
            | None -> [GestureUi.warning(),tr Strings.MouseGestures.used]
            | Some _ -> [GestureUi.warning(),tr Strings.MouseGestures.thisApp; p.muted,tr Strings.MouseGestures.allApps]
        let mutable right = this.Width-Dpi.scale 4
        for color,label in List.rev legend do
            let width = GestureUi.measure label small
            GestureUi.text g label small (Rectangle(right-width,0,width+Dpi.scale 4,Dpi.scale 20)) p.muted
            use dot = new SolidBrush(color)
            let size = Dpi.scale 6
            g.FillEllipse(dot,right-width-Dpi.scale 10,Dpi.scale 10-size/2,size,size)
            right <- right-width-Dpi.scale 24
        let now = clock.Elapsed.TotalMilliseconds
        let accent = GestureUi.accent p
        MouseGestures.all |> List.iteri(fun index gesture ->
            let bounds = tileRect index
            let isSelected = selected=Some gesture
            let rect = RectangleF(float32 bounds.X,float32 bounds.Y,float32(bounds.Width-1),float32(bounds.Height-1))
            use shape = SettingsShapes.rounded rect (SettingsShapes.controlRadius())
            use fill = new SolidBrush(if isSelected then Color.FromArgb(48,accent) elif index=hovered then p.hover else GestureUi.cellFill p)
            g.FillPath(fill,shape)
            use border = new Pen((if isSelected then accent elif index=hovered || (this.keyed && index=focused) then p.muted else p.border),(if isSelected then float32(Dpi.scale 2) else 1.0f))
            g.DrawPath(border,shape)
            let route = GestureGlyph.route gesture (float32 bounds.Width*0.83f) (float32 bounds.X+float32 bounds.Width/2.0f) (float32 bounds.Y+float32 bounds.Height/2.0f)
            let drawn,press = if index=playing then GestureUi.progress now playStart true else 1.0,0.0
            GestureGlyph.draw g route GestureGlyph.cell (float32(Dpi.currentFactor())) drawn press accent (GestureUi.cellFill p)
            used gesture |> Option.iter(fun (mine,_) ->
                use dot = new SolidBrush(if mine then GestureUi.warning() else p.muted)
                let size = Dpi.scale 6
                let x = bounds.Right-Dpi.scale 5-size
                g.FillEllipse(dot,x,bounds.Top+Dpi.scale 4,size,size)
                // The app's own and every app's: both dots, the app's in front, as the legend
                // lists them, since the app's is the one that runs there.
                if mine && alsoEverywhere gesture then
                    use other = new SolidBrush(p.muted)
                    g.FillEllipse(other,x-size-Dpi.scale 3,bounds.Top+Dpi.scale 4,size,size))
            if isSelected then
                let size = Dpi.scale 16
                let mark = Rectangle(bounds.Right-size+Dpi.scale 4,bounds.Bottom-size+Dpi.scale 4,size,size)
                use badge = new SolidBrush(accent)
                g.FillEllipse(badge,mark)
                let em = float32 size*0.62f
                let box = RectangleF(float32 mark.X+(float32 size-em)/2.0f,float32 mark.Y+(float32 size-em)/2.0f,em,em)
                if not (UiFace.glyph g 0xE73E box p.onAccent) then
                    use tick = new Pen(p.onAccent,float32(Dpi.scale 2))
                    g.DrawLines(tick,[|PointF(float32 mark.X+float32 size*0.28f,float32 mark.Y+float32 size*0.52f)
                                       PointF(float32 mark.X+float32 size*0.44f,float32 mark.Y+float32 size*0.68f)
                                       PointF(float32 mark.X+float32 size*0.72f,float32 mark.Y+float32 size*0.36f)|]))
    member private this.indexAt(point:Point) = [0..15] |> List.tryFind(fun index -> (tileRect index).Contains(point))
    /// Focus shown only once the keys are in use: the grid takes it as the dialog opens, and a
    /// ring and a playing tile there would look like a choice already made.
    member private this.keyed = this.Focused && this.ShowFocusCues
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let index = this.indexAt e.Location |> Option.defaultValue -1
        if index<>hovered then
            hovered <- index
            this.Cursor <- if index>=0 then Cursors.Hand else Cursors.Default
            play (if index>=0 then index elif this.keyed then focused else -1)
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); hovered <- -1; play (if this.keyed then focused else -1)
    override this.OnChangeUICues(e) =
        base.OnChangeUICues(e)
        if hovered<0 then play (if this.keyed then focused else -1)
        this.Invalidate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        this.Focus() |> ignore
        this.indexAt e.Location |> Option.iter(fun index ->
            focused <- index
            let gesture = MouseGestures.all.[index]
            this.Select(Some gesture)
            changed.Trigger gesture)
    override this.OnGotFocus(e) = base.OnGotFocus(e); (if hovered<0 && this.keyed then play focused); this.Invalidate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); (if hovered<0 then play -1); this.Invalidate()
    override this.IsInputKey(key) =
        match key &&& Keys.KeyCode with
        | Keys.Left | Keys.Right | Keys.Up | Keys.Down -> true
        | _ -> base.IsInputKey(key)
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        let move =
            match e.KeyCode with
            | Keys.Left -> Some -1 | Keys.Right -> Some 1 | Keys.Up -> Some -8 | Keys.Down -> Some 8
            | _ -> None
        match move with
        | Some step ->
            // The grid keeps the arrows, so the window is not told the keys are in use; it is
            // told here (WM_CHANGEUISTATE, UIS_CLEAR focus), and the ring shows.
            if not this.ShowFocusCues && not (isNull (this.FindForm())) then
                WinUserApi.SendMessage(this.FindForm().Handle,0x127,IntPtr(0x10002),IntPtr.Zero) |> ignore
            focused <- (focused+step+16) % 16
            this.AccessibleDescription <- describe MouseGestures.all.[focused]
            play focused
            this.Invalidate()
            e.Handled <- true
        | None when e.KeyCode=Keys.Space || e.KeyCode=Keys.Enter ->
            let gesture = MouseGestures.all.[focused]
            this.Select(Some gesture)
            changed.Trigger gesture
            e.Handled <- true
            e.SuppressKeyPress <- true
        | None -> ()

/// A freehand sample can be drawn with either mouse button.
type GesturePad(?reference:GestureSample) as this =
    inherit Control()
    let started = Event<unit>()
    let mutable closest = false
    let released = Event<(int * int) list>()
    let points = ResizeArray<Point>()
    let mutable drawing = false
    let scale() = Dpi.currentFactor()
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.ResizeRedraw,true)
        this.Cursor <- if reference.IsSome then Cursors.Default else Cursors.Cross
        this.AccessibleRole <- AccessibleRole.Graphic
        this.AccessibleName <- tr Strings.MouseGestures.drawSample
    member val Hint = tr Strings.MouseGestures.drawSample with get,set
    member _.Closest
        with get() = closest
        and set value =
            if closest<>value then
                closest <- value
                this.Invalidate()
    member _.Started = started.Publish
    member _.Released = released.Publish
    member this.Clear() =
        points.Clear()
        this.Invalidate()
    override this.OnPaint(e) =
        let g = e.Graphics
        let p = SettingsColors.current()
        let ground = if reference.IsSome then GestureUi.cellFill p else p.background
        g.Clear(ground)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let accent = GestureUi.accent p
        let border = if closest || drawing then accent elif reference.IsSome then p.border else p.muted
        use frame = new Pen(border,(if closest then float32(Dpi.scale 2) else 1.0f),Alignment=PenAlignment.Inset)
        if reference.IsNone && not drawing then frame.DashStyle <- DashStyle.Dash
        use outline = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) (SettingsShapes.overlayRadius())
        g.DrawPath(frame,outline)
        if reference.IsSome || points.Count>0 then
            let scale = float32(scale())
            use pen = new Pen(Color.FromArgb(200,accent),2.0f*scale,StartCap=LineCap.Round,EndCap=LineCap.Round)
            let at (p:Point) = PointF(float32 p.X,float32 p.Y)
            let first =
                match reference with
                | Some sample ->
                    let route = GestureGlyph.sampleRoute sample (float32 (min this.Width this.Height)) (float32 this.Width/2.0f) (float32 this.Height/2.0f)
                    g.DrawLines(pen,route.points)
                    route.points.[0]
                | None ->
                    let origin = at points.[0]
                    let path = GestureStroke(origin,scale)
                    let vertices = ResizeArray<PointF>()
                    vertices.Add origin
                    let append _ tip = if tip<>vertices.[vertices.Count-1] then vertices.Add tip
                    for i in 1..points.Count-1 do path.add(at points.[i],append)
                    path.drawTip(at points.[points.Count-1],append)
                    if vertices.Count>=2 then
                        pen.LineJoin <- LineJoin.Round
                        g.DrawLines(pen,vertices.ToArray())
                    origin
            let r = float32(Dpi.scaleF (if reference.IsSome then 2.5 else 6.0))
            use fill = new SolidBrush(ground)
            g.FillEllipse(fill,float32 first.X-r,float32 first.Y-r,2.0f*r,2.0f*r)
            use ring = new Pen(accent,float32(Dpi.scaleF 1.8))
            g.DrawEllipse(ring,float32 first.X-r,float32 first.Y-r,2.0f*r,2.0f*r)
        else
            TextRenderer.DrawText(g,this.Hint,GestureUi.smallFont(),this.ClientRectangle,p.muted,
                                  TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix)
        if closest then
            let right = this.Width-Dpi.scale 7
            use tick = new Pen(GestureUi.accentText p,float32(Dpi.scale 2),StartCap=LineCap.Round,EndCap=LineCap.Round)
            g.DrawLines(tick,[|Point(right-Dpi.scale 9,Dpi.scale 10);Point(right-Dpi.scale 6,Dpi.scale 13);Point(right,Dpi.scale 6)|])
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if reference.IsNone && this.Enabled then
            started.Trigger()
            drawing <- true
            this.Capture <- true
            points.Clear()
            points.Add(e.Location)
            this.Invalidate()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        if drawing && points.Count<4096 then
            points.Add(e.Location)
            this.Invalidate()
    override this.OnMouseUp(e) =
        base.OnMouseUp(e)
        if drawing then
            drawing <- false
            this.Capture <- false
            if points.Count<4096 && points.[points.Count-1]<>e.Location then points.Add(e.Location)
            released.Trigger(points |> Seq.map(fun point -> point.X,point.Y) |> List.ofSeq)
            this.Invalidate()

/// The first drawing is a sample. Subsequent drawings only test it until explicitly added.
type FreehandEditor(width:int, existing:GestureBinding list, editing:GestureBinding option) as this =
    inherit TableLayoutPanel(ColumnCount=1,RowCount=6,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let initial = editing |> Option.filter(fun binding -> not binding.samples.IsEmpty)
    let id = initial |> Option.map(fun b -> b.gesture) |> Option.defaultWith(fun () -> "free:"+Guid.NewGuid().ToString("N"))
    let mutable samples = initial |> Option.map(fun b -> b.samples) |> Option.defaultValue []
    let mutable trial : GestureSample option = None
    let mutable compared : (float * GestureBinding) option = None
    let similarityPercent distance = int (round (100.0 * max 0.0 (1.0-distance)))
    let conflictText() =
        compared |> Option.map(fun (distance,binding) ->
            sprintf "%s · %s · %d%%" (tr Strings.MouseGestures.similarShape) (Commands.gestureAction binding) (similarityPercent distance))
    let mutable recording = samples.IsEmpty
    let tileWidth,tileHeight,gap = Dpi.scale 54,Dpi.scale 40,Dpi.scale 5
    let strip = new Panel(Width=width,Margin=Padding(0,0,0,Dpi.scale 7))
    let sampleRow name =
        let row = new Panel(Name=name,AutoScroll=true)
        ThemeBinding.watch row (fun () ->
            let theme =
                if SystemInformation.HighContrast then null
                elif ThemeService.currentIsDark() then "DarkMode_Explorer"
                else "Explorer"
            UxThemeApi.SetWindowTheme(row.Handle,theme,null) |> ignore)
        row
    let gallery = sampleRow "freehand-samples"
    let practiceGallery = sampleRow "freehand-practice-samples"
    do practiceGallery.Margin <- Padding(0,0,0,Dpi.scale 8)
    let practiceCount = new Label(Name="freehand-practice-count",AutoSize=true,UseMnemonic=false,Margin=Padding(0,0,0,Dpi.scale 4))
    let canvasSize = Size(width,Dpi.scale 200)
    let pad = new GesturePad(Name="freehand-pad",Size=canvasSize,Margin=Padding.Empty)
    let testPad = new GesturePad(Name="freehand-test-pad",Size=canvasSize,Margin=Padding.Empty,
                                 Hint=tr Strings.MouseGestures.testHint,AccessibleName=tr Strings.MouseGestures.testGesture)
    let practiceButton = SettingsUi.button (tr Strings.MouseGestures.testGesture)
    let practice = new GestureDialogForm(Name="freehand-practice",Text=practiceButton.Text,FormBorderStyle=FormBorderStyle.FixedDialog,
                            StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,ShowIcon=false,
                            ShowInTaskbar=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Font=SettingsUi.bodyFont())
    let signButton name sign caption size =
        let help = tr caption
        let button = new SettingsActionButton(Name=name,Text=help,AccessibleName=help,Sign=sign,Cursor=Cursors.Hand,
                                              Size=Size(size,size),Kind=SettingsButtonKind.Subtle)
        button
    let plus = signButton "freehand-new-sample" '+' Strings.MouseGestures.newSample (Dpi.scale 26)
    let removeRequested = Event<GesturePad>()
    let inside (host:Control) = host.ClientRectangle.Contains(host.PointToClient(Cursor.Position))
    let thumbnail sample editable =
        new GesturePad(sample,Size=Size(tileWidth,tileHeight),TabStop=editable,AccessibleName=tr (Strings.MouseGestures.recordedSamples 1))
    let addPreview sample =
        let view = thumbnail sample true
        let remove = signButton "freehand-remove-sample" '−' Strings.MouseGestures.removeSample (Dpi.scale 18)
        remove.Location <- Point(tileWidth-remove.Width,0)
        remove.Kind <- SettingsButtonKind.Danger
        remove.Visible <- false
        view.Controls.Add remove
        view.MouseEnter.Add(fun _ -> remove.Visible <- true)
        view.MouseLeave.Add(fun _ -> remove.Visible <- inside view)
        remove.MouseLeave.Add(fun _ -> remove.Visible <- inside view)
        view.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Delete then
                e.SuppressKeyPress <- true
                removeRequested.Trigger view)
        remove.Click.Add(fun _ -> removeRequested.Trigger view)
        gallery.Controls.Add view
        practiceGallery.Controls.Add(thumbnail sample false)
    let arrangeRow (row:Panel) available =
        let total = row.Controls.Count
        let content = max 0 (total*(tileWidth+gap)-gap)
        let height = tileHeight+(if content>available then SystemInformation.HorizontalScrollBarHeight else 0)
        row.SuspendLayout()
        row.AutoScrollPosition <- Point.Empty
        row.Size <- Size(min available content,height)
        row.AutoScrollMinSize <- Size(content,tileHeight)
        for i in 0..total-1 do
            row.Controls.[i].Location <- Point(i*(tileWidth+gap),0)
        row.ResumeLayout(true)
    let arrangePreviews() =
        arrangeRow gallery (width-plus.Width-gap)
        arrangeRow practiceGallery width
        strip.Height <- gallery.Height
        plus.Location <- Point((if gallery.Controls.Count=0 then 0 else gallery.Width+gap),(tileHeight-plus.Height)/2)
    let showSaved sample =
        addPreview sample
        arrangePreviews()
        for row in [gallery;practiceGallery] do
            row.ScrollControlIntoView(row.Controls.[row.Controls.Count-1])
    let status = new Label(AutoSize=true,MaximumSize=Size(width,0),UseMnemonic=false,Name="freehand-status",Margin=Padding(0,Dpi.scale 4,0,0))
    let comparison name =
        let frame = new Panel(Visible=false,Margin=Padding(0,gap,0,gap))
        let label = new Label(Name=name+"-warning",TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true)
        let row = sampleRow name
        frame.Controls.AddRange [|label :> Control;row :> Control|]
        frame.Paint.Add(fun e ->
            use pen = new Pen(GestureUi.warning())
            e.Graphics.DrawRectangle(pen,0,0,frame.Width-1,frame.Height-1))
        frame,label,row
    let recordFrame,recordWarning,recordComparison = comparison "freehand-record-comparison"
    let practiceFrame,practiceWarning,practiceComparison = comparison "freehand-practice-comparison"
    let count = new Label(Name="freehand-count",AutoSize=true,UseMnemonic=false,Anchor=AnchorStyles.Left,
                          Margin=Padding(0,0,0,Dpi.scale 4))
    let add = SettingsUi.button (tr Strings.MouseGestures.saveAsSample)
    let feedbackPane = new FlowLayoutPanel(FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,
                                           AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let markClosest closest =
        for row in [gallery;practiceGallery] do
            row.Controls |> Seq.cast<GesturePad> |> Seq.iteri(fun i tile -> tile.Closest <- (closest=Some i))
            closest |> Option.iter(fun i -> row.ScrollControlIntoView(row.Controls.[i]))
    let candidates = existing |> List.filter(fun b -> b.gesture<>id)
    let draft() = { gesture=id; samples=samples; action=GestureCommand "" }
    let recordStatus = new Label(Name="freehand-record-status",AutoSize=true,MaximumSize=Size(width,0),UseMnemonic=false,Margin=Padding.Empty)
    let refresh() =
        let saved = not samples.IsEmpty
        count.Text <- tr (if saved then Strings.MouseGestures.recordedSamples samples.Length else Strings.MouseGestures.samplesLabel)
        practiceCount.Text <- count.Text
        plus.Enabled <- not recording
        practiceButton.Enabled <- saved
        pad.Visible <- recording
        add.Visible <- trial.IsSome
    let message testing text =
        let label = if testing then status else recordStatus
        let frame,warning,row =
            if testing then practiceFrame,practiceWarning,practiceComparison else recordFrame,recordWarning,recordComparison
        row.SuspendLayout()
        while row.Controls.Count>0 do row.Controls.[0].Dispose()
        compared |> Option.iter(fun (_,binding) ->
            let references =
                if binding.samples.IsEmpty then
                    trial |> Option.orElse (List.tryLast samples)
                          |> Option.bind (FreehandGesture.directionSample binding.gesture) |> Option.toList
                else binding.samples
            for sample in references do row.Controls.Add(thumbnail sample false))
        warning.Text <- conflictText() |> Option.defaultValue ""
        let labelWidth = min (width-tileWidth-4*gap) (warning.GetPreferredSize(Size.Empty).Width)
        arrangeRow row (width-labelWidth-3*gap)
        warning.Bounds <- Rectangle(gap,gap,labelWidth,row.Height)
        row.Location <- Point(labelWidth+2*gap,gap)
        frame.Size <- Size(row.Right+gap,row.Height+2*gap)
        frame.Visible <- compared.IsSome
        row.ResumeLayout(true)
        label.Text <- text
        label.Visible <- text<>""
        refresh()
    let recorded testing sample points =
        let minimum = Services.settings.getValue("freehandSimilarity") :?> int
        let direction = MouseGestures.read (Dpi.currentFactor()) points
        compared <- MouseGestures.ranked candidates direction sample |> List.tryHead
                    |> Option.filter(fun (distance,_) -> MouseGestures.meetsSimilarity minimum distance)
        let saving = not testing
        if saving then
            if not (List.contains sample samples) then
                samples <- samples @ [sample]
                showSaved sample
            recording <- false
            testPad.Clear()
        trial <- if saving || List.contains sample samples then None else Some sample
        let result = MouseGestures.recognize minimum (draft()::candidates) (Dpi.currentFactor()) points
        let nearest,distance = samples |> List.mapi(fun i saved -> i,FreehandGesture.distance sample saved) |> List.minBy snd
        let matched = result=Gesture id
        markClosest (if matched && not saving then Some nearest else None)
        let feedback =
            match result with
            | Gesture key when key=id -> if saving then "" else tr Strings.MouseGestures.trialMatch
            | Gesture key ->
                match candidates |> List.tryFind(fun b -> b.gesture=key) with
                | Some b -> tr Strings.MouseGestures.trialOther+" · "+Commands.gestureAction b
                | None -> tr Strings.MouseGestures.trialMiss
            | _ -> tr Strings.MouseGestures.trialMiss
        let feedback =
            if saving then feedback else
            let percent = similarityPercent distance
            let score = if matched then sprintf "%d%%" percent else tr (Strings.MouseGestures.sampleSimilarity percent)
            feedback+"  ·  "+score
        message testing feedback
    do
        this.Name <- "freehand-editor"
        plus.Kind <- SettingsButtonKind.Primary
        strip.Controls.AddRange [|gallery :> Control;plus :> Control|]
        practiceButton.Name <- "freehand-open-practice"
        practiceButton.Kind <- SettingsButtonKind.Subtle
        practiceButton.Margin <- Padding.Empty
        let heading = new TableLayoutPanel(ColumnCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                           MinimumSize=Size(width,0),Margin=Padding(0,0,0,Dpi.scale 4))
        // Keep the sample header and the action fields anchored when recording controls disappear.
        let reserveSpace() =
            heading.MinimumSize <- Size(width,count.GetPreferredSize(Size.Empty).Height+count.Margin.Vertical)
            let height = heading.MinimumSize.Height+heading.Margin.Vertical+tileHeight+
                         strip.Margin.Vertical+pad.Height+recordStatus.Font.Height
            this.MinimumSize <- Size(width,height)
        pad.SizeChanged.Add(fun _ -> reserveSpace())
        this.FontChanged.Add(fun _ -> reserveSpace())
        reserveSpace()
        heading.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        heading.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        heading.Controls.Add(count,0,0)
        this.Controls.Add(heading,0,0)
        this.Controls.Add(strip,0,1)
        this.Controls.Add(pad,0,2)
        this.Controls.Add(recordStatus,0,3)
        this.Controls.Add(recordFrame,0,4)
        let body = new TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=Padding(Dpi.scale 12))
        body.Controls.Add(practiceCount,0,0)
        body.Controls.Add(practiceGallery,0,1)
        body.Controls.Add(testPad,0,2)
        body.Controls.Add(feedbackPane,0,3)
        practice.Controls.Add body
        practice.HandleCreated.Add(fun _ -> SettingsUi.apply practice)
        ThemeBinding.watch practice (fun () -> SettingsUi.apply practice)
        feedbackPane.Controls.AddRange [|status :> Control;practiceFrame :> Control;add :> Control|]
        add.Margin <- Padding(0,Dpi.scale 4,0,0)
        add.Name <- "freehand-add-sample"
        let finish testing points =
            match FreehandGesture.sample (Dpi.currentFactor()) points with
            | Some sample -> recorded testing sample points
            | None ->
                trial <- None
                compared <- None
                message testing (tr Strings.MouseGestures.validSample)
        let start testing =
            trial <- None
            compared <- None
            markClosest None
            message testing ""
        pad.Started.Add(fun () -> start false)
        testPad.Started.Add(fun () -> start true)
        pad.Released.Add(finish false)
        testPad.Released.Add(finish true)
        let setRecording value =
            recording <- value
            pad.Clear()
            start false
        plus.Click.Add(fun _ ->
            setRecording true
            pad.Focus() |> ignore)
        practiceButton.Click.Add(fun _ ->
            testPad.Clear()
            start true
            practice.ShowDialog(this.FindForm()) |> ignore
            start true)
        removeRequested.Publish.Add(fun view ->
            let index = gallery.Controls.IndexOf view
            samples <- samples |> List.indexed |> List.choose(fun (i,sample) -> if i=index then None else Some sample)
            view.Dispose()
            practiceGallery.Controls.[index].Dispose()
            arrangePreviews()
            setRecording false)
        add.Click.Add(fun _ ->
            trial |> Option.iter(fun sample ->
                samples <- samples @ [sample]
                showSaved sample
                trial <- None
                markClosest None
                testPad.Clear()
                message true ""))
        samples |> List.iter addPreview
        arrangePreviews()
        message false ""
    override _.Dispose(disposing) =
        if disposing then
            practice.Dispose()
            practiceButton.Dispose()
        base.Dispose(disposing)
    member _.PracticeButton = practiceButton
    member _.StrokeEnded = pad.Released
    member _.Samples = samples
    member _.GestureId = id

/// Adds a gesture, or, given one of the list, opens filled in with it to change it.
type MouseGestureDialog(scope:string option, table:MouseGestureTable, ?editing:GestureBinding, ?screenSlot:ScreenGestureSlot, ?screenOnly:bool) as this =
    inherit GestureDialogForm()
    let mutable result : GestureBinding option = None
    let mutable screenResult : (ScreenGestureSlot * GestureAction option) option = None
    /// The gestures a choice would replace: the one being changed is not among them.
    let own =
        (match scope with None -> table.everywhere | Some path -> MouseGestures.appFor table path |> Option.map(fun app -> app.bindings) |> Option.defaultValue [])
        |> List.filter(fun binding -> editing |> Option.forall(fun edited -> binding.gesture<>edited.gesture))
    let layout = new TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=Padding(Dpi.scale 20,Dpi.scale 14,Dpi.scale 20,Dpi.scale 16))
    let label text muted = new Label(Text=text,AutoSize=true,UseMnemonic=false,Tag=(if muted then "muted" else null),Margin=Padding(0,Dpi.scale 10,0,Dpi.scale 4))
    let grid = new GestureGrid(scope,table,Name="gesture-grid",Margin=Padding(0,Dpi.scale 4,0,0))
    let modes = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                    Margin=Padding(0,Dpi.scale 6,0,Dpi.scale 4),AccessibleRole=AccessibleRole.Grouping,AccessibleName=tr Strings.MouseGestures.pickOne)
    let directionMode = new GestureModeRadio(Text=tr Strings.MouseGestures.directions,Name="gesture-mode-directions",AutoSize=true,UseMnemonic=false,
                                        Margin=Padding(0,0,Dpi.scale 18,0))
    let freehandMode = new GestureModeRadio(Text=tr Strings.MouseGestures.freehand,Name="gesture-mode-freehand",AutoSize=true,UseMnemonic=false,Margin=Padding.Empty)
    let isScreen = screenSlot.IsSome || defaultArg screenOnly false
    let screen = new ScreenGesturePicker(grid.Width,screenSlot)
    let available =
        match scope with
        | None -> table.everywhere
        | Some path ->
            let app = MouseGestures.appFor table path |> Option.map(fun a -> a.bindings) |> Option.defaultValue []
            app @ MouseGestures.everywhereInUse table |> List.distinctBy(fun b -> b.gesture)
    let freehand = new FreehandEditor(grid.Width,available,editing)
    let caption = new Label(AutoSize=false,TextAlign=ContentAlignment.MiddleCenter,UseMnemonic=false,Tag="muted",Margin=Padding(0,Dpi.scale 4,0,0))
    /// Sending a shortcut first, as it is what is picked unless changed.
    let kind = SettingsUi.choice [|tr Strings.MouseGestures.sendKeys;tr Strings.MouseGestures.runCommand;tr Strings.MouseGestures.runProgram|]
    /// As the palette lists them, the ones used last first, so they are where the palette taught
    /// them to be, related ones side by side.
    let commands,command = GestureUi.commandChoice()
    /// Any key may be sent, Esc or Delete alone among them, as it is not caught desktop-wide, and
    /// several one after another, as Ctrl+K, Ctrl+C.
    let keys = new SettingsShortcutInput(Font=SettingsUi.bodyFont(),Name="gesture-keys",AnyKey=true,Sequential=true)
    let nameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 200)
    let keysRow = new TableLayoutPanel(ColumnCount=2,RowCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    // Run an external program, script or URI.
    let targetBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programTarget)
    let targetInput = new SettingsTextInput(targetBox,Width=Dpi.scale 180)
    let browseBtn = SettingsUi.button (tr Strings.MouseGestures.browse)
    let argsBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programArgs)
    let argsInput = new SettingsTextInput(argsBox,Width=Dpi.scale 140)
    let runNameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let runNameInput = new SettingsTextInput(runNameBox,Width=Dpi.scale 180)
    let hiddenRow,hiddenToggle = SettingsUi.runHiddenRow()
    let runRow = GestureUi.programFields grid.Width targetInput browseBtn runNameInput hiddenRow argsInput
    /// The command list, keys row, or run row, in one place as tall as the tallest, so the buttons
    /// stay put as the kind changes.
    let actionArea = new Panel(Margin=Padding(0,Dpi.scale 8,0,0))
    let problem = new Label(AutoSize=false,UseMnemonic=false,Margin=Padding(0,Dpi.scale 8,0,0))
    let add = SettingsUi.button (tr (if editing.IsSome then Strings.Common.save else Strings.MouseGestures.add))
    let loadAction action =
        keys.Sequence <- []
        nameBox.Text <- ""
        command.SelectedIndex <- 0
        targetBox.Text <- ""
        argsBox.Text <- ""
        hiddenToggle.Checked <- false
        runNameBox.Text <- ""
        kind.SelectedIndex <- 0
        match action with
        | Some(GestureCommand id) ->
            kind.SelectedIndex <- 1
            commands |> List.tryFindIndex(fun each -> each.id=id) |> Option.iter(fun index -> command.SelectedIndex <- index+1)
        | Some(GestureKeys(codes,name)) -> keys.Sequence <- codes; nameBox.Text <- name
        | Some(GestureRun(target,args,hidden,name)) ->
            kind.SelectedIndex <- 2
            targetBox.Text <- target
            argsBox.Text <- args
            hiddenToggle.Checked <- hidden
            runNameBox.Text <- name
        | None -> ()
    let chosen gesture =
        grid.Select(Some gesture)
        // The tiles' dots say a gesture is taken; only what adding would replace is said here,
        // after the gesture's words.
        let words = tr (Strings.MouseGestures.drawn gesture)
        match own |> List.tryFind(fun binding -> binding.gesture=gesture) with
        | Some binding ->
            caption.ForeColor <- GestureUi.warning()
            caption.Text <- words+"  ·  "+tr (Strings.MouseGestures.replaces (Commands.gestureAction binding))
        | None ->
            caption.ForeColor <- (SettingsColors.current()).text
            caption.Text <- words
        problem.Text <- ""
    let showKind() =
        let idx = kind.SelectedIndex
        keysRow.Visible <- (idx=0)
        command.Visible <- (idx=1)
        runRow.Visible <- (idx=2)
    /// The table lays the area out by what it shows, so its size is set by all three: the tallest,
    /// measured again whenever the fonts are.
    let fitAction() =
        let row = keysRow.GetPreferredSize(Size.Empty)
        let run = runRow.GetPreferredSize(Size.Empty)
        let tallest = max command.Height (max row.Height run.Height)
        actionArea.Size <- Size(max command.Width (max row.Width run.Width),tallest)
    do
        this.Text <- tr (if editing.IsSome || screenSlot.IsSome then Strings.MouseGestures.editGesture
                         elif isScreen then Strings.MouseGestures.addScreenGesture
                         else Strings.MouseGestures.addGesture)
        this.Font <- SettingsUi.bodyFont()
        this.FormBorderStyle <- FormBorderStyle.FixedDialog
        this.MaximizeBox <- false
        this.MinimizeBox <- false
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        this.StartPosition <- FormStartPosition.CenterParent
        this.AutoSize <- true
        this.AutoSizeMode <- AutoSizeMode.GrowAndShrink
        this.KeyPreview <- true
        let width = grid.Width
        caption.Size <- Size(width,Dpi.scale 22)
        caption.AutoEllipsis <- true
        let lines count = Size(width,TextRenderer.MeasureText("X",this.Font).Height*count+Dpi.scale 4)
        problem.Size <- lines 1
        problem.AutoEllipsis <- true
        let heading = label (tr (Strings.MouseGestures.appliesTo (GestureUi.scopeName (if isScreen then None else scope)))) true
        heading.Margin <- Padding.Empty
        modes.Visible <- not isScreen
        screen.Visible <- isScreen
        modes.Controls.AddRange [|directionMode;freehandMode|]
        let actionLabel = label (tr Strings.MouseGestures.action) true
        let fields = [actionLabel :> Control;kind :> Control;actionArea :> Control;problem :> Control]
        let slots =
            if isScreen then fields |> List.map(fun control ->
                let panel = new Panel(Margin=control.Margin)
                panel.Controls.Add(control)
                control.Location <- Point.Empty
                control,panel)
            else []
        let editors = if isScreen then slots |> List.map(fun (_,panel) -> panel :> Control) else fields |> List.filter(fun control -> control <> (problem :> Control))
        for control in [heading :> Control;modes :> Control;screen :> Control;freehand :> Control;grid :> Control;caption :> Control] @ editors do
            layout.Controls.Add(control)
        let syncMode() =
            let free = freehandMode.Checked
            freehand.Visible <- not isScreen && free
            grid.Visible <- not isScreen && not free
            caption.Visible <- not isScreen && not free
            problem.Text <- ""
        problem.Name <- "gesture-problem"
        freehand.StrokeEnded.Add(fun _ -> problem.Text <- "")
        freehandMode.CheckedChanged.Add(fun _ -> syncMode())
        if editing |> Option.exists(fun b -> not b.samples.IsEmpty) then freehandMode.Checked <- true
        else directionMode.Checked <- true
        syncMode()
        kind.SelectedIndex <- 0
        kind.Margin <- Padding.Empty
        // As wide as the dialog, so the choices and the commands' names show in full.
        kind.Width <- width
        command.Width <- width
        keysRow.Controls.Add(label (tr Strings.MouseGestures.keysKind) true,0,0)
        keysRow.Controls.Add(label (tr Strings.MouseGestures.name) true,1,0)
        keysRow.Controls.Add(keys,0,1)
        keysRow.Controls.Add(nameInput,1,1)
        keys.Margin <- Padding(0,0,Dpi.scale 12,0)
        nameInput.Margin <- Padding.Empty
        // As wide as the lists above, the name taking what the keys leave, so both rows end
        // at the same right edge.
        keysRow.MinimumSize <- Size(width,0)
        // Keys added one after another widen their box; the name gives up the room.
        keysRow.MaximumSize <- Size(width,0)
        keysRow.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        keysRow.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        nameInput.Anchor <- AnchorStyles.Left ||| AnchorStyles.Right
        nameBox.Text <- ""
        command.Location <- Point.Empty
        keysRow.Location <- Point.Empty
        runRow.Location <- Point.Empty
        actionArea.Controls.Add(command)
        actionArea.Controls.Add(keysRow)
        actionArea.Controls.Add(runRow)
        browseBtn.Click.Add(fun _ ->
            use picker = new OpenFileDialog(Title=tr Strings.MouseGestures.chooseProgram,Filter=Localization.plain Strings.MouseGestures.executableFiles,CheckFileExists=true)
            if picker.ShowDialog(this)=DialogResult.OK then
                targetBox.Text <- picker.FileName
                if String.IsNullOrWhiteSpace runNameBox.Text then
                    runNameBox.Text <- IO.Path.GetFileNameWithoutExtension picker.FileName)
        targetBox.TextChanged.Add(fun _ -> problem.Text <- "")
        let buttons = new FlowLayoutPanel(FlowDirection=FlowDirection.RightToLeft,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding(0,Dpi.scale 14,0,0))
        add.Name <- "add-gesture-confirm"
        add.Margin <- Padding.Empty
        if isScreen then
            let slot = new Panel(Size=add.Size,Margin=Padding.Empty)
            slot.Controls.Add(add)
            buttons.Controls.Add(slot)
            add.SizeChanged.Add(fun _ -> slot.Size <- add.Size)
        else
            buttons.Controls.Add(add)
            problem.Anchor <- AnchorStyles.Left
            problem.Margin <- Padding(0,0,Dpi.scale 8,0)
            buttons.Controls.Add(problem)
            let practice = freehand.PracticeButton
            buttons.Controls.Add(practice)
            let fitFooter() =
                practice.Visible <- freehandMode.Checked
                problem.Width <- max 0 (width-add.Width-problem.Margin.Horizontal-(if freehandMode.Checked then practice.Width else 0))
            freehandMode.CheckedChanged.Add(fun _ -> fitFooter())
            practice.SizeChanged.Add(fun _ -> fitFooter())
            fitFooter()
        layout.Controls.Add(buttons)
        this.Controls.Add(layout)
        showKind()
        kind.SelectedIndexChanged.Add(fun _ -> showKind(); problem.Text <- "")
        command.SelectedIndexChanged.Add(fun _ -> problem.Text <- "")
        keys.Changed.Add(fun _ -> problem.Text <- "")
        grid.Changed.Add chosen
        add.Click.Add(fun _ ->
            let fail (text:LocalizedText) = problem.ForeColor <- GestureUi.error(); problem.Text <- tr text
            let free = freehandMode.Checked
            let samples = if free then freehand.Samples else []
            let selected = if free then (if samples.IsEmpty then None else Some freehand.GestureId) else grid.Selected
            let commit action =
                if isScreen then screenResult <- screen.Slot |> Option.map(fun slot -> slot,Some action)
                else result <- Some { samples=samples; gesture=selected.Value; action=action }
                this.DialogResult <- DialogResult.OK
            if isScreen && screen.Slot.IsNone then fail Strings.MouseGestures.pickScreenPosition
            elif not isScreen && selected.IsNone then fail (if free then Strings.MouseGestures.validSample else Strings.MouseGestures.needGesture)
            elif kind.SelectedIndex=1 then
                if command.SelectedIndex<=0 then fail Strings.MouseGestures.needCommand
                else commit (GestureCommand commands.[command.SelectedIndex-1].id)
            elif kind.SelectedIndex=2 then
                let target = targetBox.Text.Trim()
                if String.IsNullOrWhiteSpace target then fail Strings.MouseGestures.needTarget
                else commit (GestureRun(target,argsBox.Text.Trim(),hiddenToggle.Checked,runNameBox.Text.Trim()))
            elif keys.Shortcut=0 then fail Strings.MouseGestures.needKeys
            else commit (GestureKeys(keys.Sequence,nameBox.Text.Trim())))
        let loadScreen() =
            let selected = screen.Slot.IsSome
            for control in [actionLabel :> Control;kind :> Control;actionArea :> Control;problem :> Control;add :> Control] do
                control.Visible <- selected
            let action = screen.Slot |> Option.bind(MouseTriggers.action (ScreenGestureSettings.table()))
            loadAction action
            add.Text <- tr (if action.IsSome then Strings.Common.save else Strings.MouseGestures.add)
            problem.Text <- ""
        if isScreen then
            screen.Changed.Add loadScreen
            loadScreen()
        editing |> Option.iter(fun binding ->
            if binding.samples.IsEmpty then chosen binding.gesture
            loadAction (Some binding.action))
        fitAction()
        let fitDialog() =
            SettingsUi.apply this
            if isScreen then
                // Measure both detail forms with their children participating in WinForms layout.
                actionArea.Visible <- true
                keysRow.Visible <- true
                runRow.Visible <- true
            fitAction()
            for control,panel in slots do panel.Size <- control.Size
            if isScreen then
                showKind()
                actionArea.Visible <- screen.Slot.IsSome
                this.AutoSize <- false
                this.ClientSize <- layout.GetPreferredSize(Size.Empty)
        fitDialog()
        this.Load.Add(fun _ -> fitDialog())
        ThemeBinding.watch this fitDialog
    /// The gesture added, once Add is chosen.
    member _.Result = result
    member _.ScreenResult = screenResult
    member _.Grid = grid
    member _.Kind = kind
    member _.Command = command
    member _.Keys = keys
    member _.NameBox = nameBox
    member _.AddButton = add
    /// Picks a gesture as a click on its tile does.
    member _.Choose(gesture:string) = chosen gesture

module private GestureTableRow =
    let private m (n:int) = Dpi.scale n
    /// An action button as the settings' lists draw theirs: the shared glyph, shaded under the pointer.
    let drawRowButton (g:Graphics) (p:SettingsPalette) glyph (button:Rectangle) pointed =
        let highContrast = SystemInformation.HighContrast
        if pointed then
            use shape = SettingsShapes.rounded (RectangleF(float32 button.X,float32 button.Y,float32 button.Width,float32 button.Height)) (float32(m 4))
            use fill = new SolidBrush(if highContrast then SystemColors.Highlight else Color.FromArgb(36,p.text))
            g.FillPath(fill,shape)
        let color = if pointed && highContrast then SystemColors.HighlightText elif pointed || highContrast then p.text else p.muted
        let side = m 16
        SettingsTreeList.drawGlyph(g,glyph,Rectangle(button.X+(button.Width-side)/2,button.Y+(button.Height-side)/2,side,side),color)
    let deleteRect (row:Rectangle) = Rectangle(row.Right-m 30,row.Top+(row.Height-m 24)/2,m 24,m 24)
    let drawCell (g:Graphics) (p:SettingsPalette) (row:Rectangle) =
        use rule = new Pen(p.border)
        let cell = Rectangle(row.X+m 8,row.Y+(row.Height-m 40)/2,m 40,m 40)
        use cellShape = SettingsShapes.rounded (RectangleF(float32 cell.X,float32 cell.Y,float32(cell.Width-1),float32(cell.Height-1))) (SettingsShapes.controlRadius())
        use cellFill = new SolidBrush(GestureUi.cellFill p)
        g.FillPath(cellFill,cellShape)
        g.DrawPath(rule,cellShape)
        cell

    let drawAction (g:Graphics) (p:SettingsPalette) (row:Rectangle) (actionLeft,doesLeft) execRight action =
        let body = SettingsUi.bodyFont()
        let small = GestureUi.smallFont()
        let accent = GestureUi.accent p
        let kind = match action with GestureCommand _ -> Strings.MouseGestures.commandKind | GestureKeys _ -> Strings.MouseGestures.keysKind | GestureRun _ -> Strings.MouseGestures.runKind
        let kindText = tr kind
        let tag = Rectangle(row.X+actionLeft,row.Y+(row.Height-m 20)/2,GestureUi.measure kindText small+m 12,m 20)
        // In full colour, as a label rather than a greyed control: a command in the accent,
        // WindowTabs' own; a shortcut in the text colour, as the app's; a program in warning tint.
        let tagFill,tagText =
            if SystemInformation.HighContrast then SystemColors.Control,SystemColors.ControlText
            else
                match action with
                | GestureCommand _ -> Color.FromArgb(36,accent),p.accentText
                | GestureKeys _ -> Color.FromArgb(24,p.text),p.text
                | GestureRun _ -> Color.FromArgb(36,GestureUi.warning()),GestureUi.warning()
        GestureUi.pill g tag tagFill
        GestureUi.text g kindText small (Rectangle(tag.X+m 6,tag.Y,tag.Width-m 6,tag.Height)) tagText
        let mutable x = row.X+doesLeft
        let keys,name = GestureUi.rowText action
        match keys with
        | None -> ()
        | Some keyText ->
            let mono = GestureUi.monoFont()
            let key = Rectangle(x,row.Y+(row.Height-m 22)/2,GestureUi.measure keyText mono+m 12,m 22)
            use keyShape = SettingsShapes.rounded (RectangleF(float32 key.X,float32 key.Y,float32(key.Width-1),float32(key.Height-1))) (float32(m 4))
            use keyPen = new Pen(p.muted)
            g.DrawPath(keyPen,keyShape)
            GestureUi.text g keyText mono (Rectangle(key.X+m 6,key.Y,key.Width-m 6,key.Height)) p.text
            x <- key.Right+(if name="" then 0 else m 8)
        let nameWidth = min (GestureUi.measure name body) (max 0 (execRight-x))
        GestureUi.text g name body (Rectangle(x,row.Y,max 0 (execRight-x),row.Height)) p.text
        x+nameWidth

    let drawScreenGlyph (g:Graphics) (p:SettingsPalette) (cell:Rectangle) slot =
        let point x y = Point(cell.Left+m x,cell.Top+m y)
        let tl,tr,bl,br = point 7 10,point 32 10,point 7 29,point 32 29
        let guide = if SystemInformation.HighContrast then SystemColors.WindowText else Color.FromArgb(100,p.muted)
        use outline = new Pen(guide,float32(Dpi.scaleF 1.0),DashPattern=[|2.0f;3.0f|])
        g.DrawPolygon(outline,[|tl;tr;br;bl|])
        let accent = GestureUi.accent p
        use pen = new Pen(accent,float32(Dpi.scaleF 2.2),StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
        match slot with
        | EdgeInput(edge,input) ->
            let start,finish = match edge with EdgeTop -> tl,tr | EdgeBottom -> bl,br | EdgeLeft -> tl,bl | EdgeRight -> tr,br
            g.DrawLine(pen,start,finish)
            match input with
            | MiddleClick ->
                let center = point 20 20
                let radius = m 3
                use fill = new SolidBrush(accent)
                g.FillEllipse(fill,center.X-radius,center.Y-radius,radius*2,radius*2)
            | ScrollUp | ScrollDown ->
                let tip,tail,wing = if input=ScrollUp then 15,24,19 else 24,15,20
                g.DrawLine(pen,point 20 tail,point 20 tip)
                g.DrawLines(pen,[|point 16 wing;point 20 tip;point 24 wing|])
        | HotCorner corner ->
            let pt = match corner with CornerTopLeft -> tl | CornerTopRight -> tr | CornerBottomLeft -> bl | CornerBottomRight -> br
            let radius = m 3
            use fill = new SolidBrush(accent)
            g.FillEllipse(fill,pt.X-radius,pt.Y-radius,radius*2,radius*2)

/// A screen binding stays keyboard-accessible even while drawn gestures are disabled.
type private ScreenGestureRow(slot,caption,action,columns) as this =
    inherit Button()
    let hover = SettingsPartHover(this)
    let mutable pointed = false
    let remove =
        { new Button(Name="delete-screen-binding",AccessibleName=tr Strings.MouseGestures.deleteBinding,Visible=false) with
            override button.OnPaint(e) =
                let p = SettingsColors.current()
                e.Graphics.Clear(p.hover)
                let hot = button.Focused || button.ClientRectangle.Contains(button.PointToClient(Cursor.Position))
                GestureTableRow.drawRowButton e.Graphics p DeleteGlyph button.ClientRectangle hot }
    let syncRemove() =
        let inside = this.ClientRectangle.Contains(this.PointToClient(Cursor.Position))
        remove.Visible <- inside || this.ContainsFocus
        this.Invalidate()
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.ResizeRedraw,true)
        this.Controls.Add(remove)
        this.SizeChanged.Add(fun _ -> remove.Bounds <- GestureTableRow.deleteRect this.ClientRectangle)
        this.GotFocus.Add(fun _ -> remove.Visible <- true)
        this.Leave.Add(fun _ -> if not (this.ClientRectangle.Contains(this.PointToClient(Cursor.Position))) then remove.Visible <- false)
        remove.MouseLeave.Add(fun _ -> syncRemove())
        remove.Click.Add(fun _ -> ScreenGestureSettings.save slot None)
        this.AccessibleName <- caption+"  →  "+Commands.gestureActionText action
        this.Cursor <- Cursors.Hand
    member _.Action = action
    override this.OnMouseEnter(e) =
        base.OnMouseEnter(e)
        remove.Visible <- true
        pointed <- true
        this.Invalidate()
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        pointed <- false
        syncRemove()
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let cell = Rectangle(Dpi.scale 8,(this.Height-Dpi.scale 40)/2,Dpi.scale 40,Dpi.scale 40)
        if cell.Contains(e.Location) then hover.Show(caption,cell) else hover.Hide()
    override this.OnPaint(e) =
        let g = e.Graphics
        let p = SettingsColors.current()
        let row = this.ClientRectangle
        let background = if pointed || remove.Visible then p.hover elif isNull this.Parent then p.background else this.Parent.BackColor
        g.Clear(background)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        GestureTableRow.drawScreenGlyph g p (GestureTableRow.drawCell g p row) slot
        GestureTableRow.drawAction g p row (columns()) ((GestureTableRow.deleteRect row).Left-Dpi.scale 6) action |> ignore
        use rule = new Pen(p.border)
        g.DrawLine(rule,row.Left,row.Bottom-1,row.Right,row.Bottom-1)
        if this.Focused && this.ShowFocusCues then ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(row,-1,-1),p.text,background)

/// The gestures, for everything or for one app picked on the left, with its own switch: each
/// gesture played as a picture, what it does, and a mark where it takes the place of the one
/// every app has. Drawn on its own, as the list and the table share rows of their own height.
type MouseGestureEditor() as this =
    inherit Panel()
    let mutable scope : string option = None
    /// Said once under an app's gestures, after it joined the list with its preset.
    let notices = Collections.Generic.Dictionary<string,LocalizedText>(StringComparer.OrdinalIgnoreCase)
    let clock = Diagnostics.Stopwatch.StartNew()
    let timer = new Timer(Interval=16)
    let mutable plays : (float * bool) array = [||]
    let mutable hoverItem = -1
    let mutable hoverRow = -1
    let mutable hoverPart = ""
    let hover = SettingsPartHover(this)
    let icons = Collections.Generic.Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase)
    let addApp = SettingsUi.button ("+ "+tr Strings.MouseGestures.addApp)
    let addScreen = SettingsUi.button ("+ "+tr Strings.MouseGestures.addScreenGesture)
    let addGesture = SettingsUi.button ("+ "+tr Strings.MouseGestures.addGesture)
    let hintToggle = SettingsBindings.settingToggle "showGestureHint"
    let trailToggle = SettingsBindings.settingToggle "showGestureTrail"
    let resetEverywhere = new SettingsResetButton(tr Strings.MouseGestures.resetEverywhere,Name="reset-gestures")
    let resetApp = new SettingsResetButton(tr Strings.MouseGestures.resetApp,Name="reset-app-gestures")
    let menu = new GroupingApplicationMenu()
    /// Screen bindings remain available while drawn gestures are off.
    let mutable active = Services.settings.getValue("enableMouseGestures") :?> bool
    let table() = MouseGestureRules.table()
    let apps() = (table()).apps
    let entries() = None :: (apps() |> List.map(fun app -> Some app.path))
    let app() = scope |> Option.bind(MouseGestures.appFor (table()))
    let bindings() =
        match scope with
        | None -> (table()).everywhere
        | Some _ -> app() |> Option.map(fun app -> app.bindings) |> Option.defaultValue []
    let defaults() =
        match scope with
        | None -> MouseGestures.defaults
        | Some path -> MouseGesturePresets.bindings path |> Option.defaultValue []
    let save next = MouseGestureRules.save next
    /// Whether a place's switch is on: everywhere's own, or an app's.
    let isOn (entry:string option) =
        match entry with
        | None -> (table()).everywhereEnabled
        | Some path -> MouseGestureRules.enabled path
    let toggle (entry:string option) =
        match entry with
        | None -> let current = table() in save { current with everywhereEnabled=not current.everywhereEnabled }
        | Some path -> MouseGestureRules.setEnabled path (not (MouseGestureRules.enabled path))
    let saveBindings update =
        let current = table()
        match scope with
        | None -> save { current with everywhere=update current.everywhere }
        | Some path -> save (MouseGestures.updateApp current path (fun app -> { app with bindings=update app.bindings }))
    let m (value:int) = Dpi.scale value
    /// A third of the width, so app names fit beside their switches; the table keeps the rest,
    /// more than its text needs.
    let listWidth() = max (m 200) (min (m 300) (this.Width*32/100))
    let tableLeft() = listWidth()+m 16
    let itemHeight() = m 46
    let rowHeight() = m 52
    let rowsTop() = m 34
    let itemRect index = Rectangle(0,m 26+index*itemHeight(),listWidth(),itemHeight()-m 2)
    let rowRect index = Rectangle(tableLeft(),rowsTop()+index*rowHeight(),this.Width-tableLeft(),rowHeight())
    let toggleRect (item:Rectangle) = Rectangle(item.Right-m 48,item.Top+(item.Height-m 20)/2,m 40,m 20)
    /// Taking an app off the list, over its gestures beside their reset: away from the app's
    /// switch, where a press meant for the switch took the app away.
    let removeAppRect() = Rectangle(resetApp.Left-m 28,resetApp.Top+(resetApp.Height-m 24)/2,m 24,m 24)
    /// Where each row's mark of a gesture that takes the place of everything's was last drawn,
    /// after the row's name.
    let mutable overrideMarks : Rectangle array = [||]
    let screenRows = ResizeArray<ScreenGestureRow>()
    let rowsShown() = max 1 ((bindings()).Length + (if scope.IsNone then screenRows.Count else 0))
    let tableActionTop() = rowsTop()+rowsShown()*rowHeight()+m 8
    let stackAddButtons() = scope.IsNone && addScreen.Width+m 8+addGesture.Width>this.Width-tableLeft()
    let buttonsTop() = tableActionTop()+(if scope.IsNone && not (isOn None) then m 24 else 0)
    let addGestureTop() = buttonsTop()+(if stackAddButtons() then addScreen.Height+m 4 else 0)
    let noticeRect() = Rectangle(tableLeft(),addGestureTop()+addGesture.Height+m 8,this.Width-tableLeft(),m 30)
    let blankRect = ref Rectangle.Empty
    /// Where the Action and Does columns start in a row: close together while the widest row needs
    /// the room, spread out by the width it leaves over, so the rows do not crowd to the left.
    /// Measured over every app's rows, so the columns stay put when another app is picked, and
    /// once between layouts: a row's picture plays at many frames a second.
    let mutable widestRow = -1
    let columns() =
        if widestRow<0 then
            let body = SettingsUi.bodyFont()
            let mono = GestureUi.monoFont()
            let current = table()
            let rows = (current.everywhere |> List.map(fun binding -> binding,false)) @ (current.apps |> List.collect(fun app -> app.bindings |> List.map(fun binding -> binding,true)))
            let actionWidth action =
                let keys,name = GestureUi.rowText action
                let key = keys |> Option.map(fun text -> GestureUi.measure text mono+m 12+(if name="" then 0 else m 8)) |> Option.defaultValue 0
                key+GestureUi.measure name body
            let screenWidth = screenRows |> Seq.fold (fun widest row -> max widest (actionWidth row.Action)) 0
            widestRow <-
                rows |> List.fold (fun widest (binding,inApp) ->
                    let mark = if inApp && (MouseGestures.overrides current binding).IsSome then m 24 else 0
                    max widest (actionWidth binding.action+mark)) screenWidth
        let widest = widestRow
        let spare = max 0 (this.Width-tableLeft()-m 140-widest-m 36-m 24)
        m 62+min (m 50) (spare/3),m 140+min (m 120) (spare*2/3)
    let contentBottom() =
        let list = (itemRect (List.length (entries()))).Top+m 8+addApp.Height
        let rows = addGestureTop()+addGesture.Height+(match scope with Some path when notices.ContainsKey path -> m 40 | _ -> 0)
        max list rows
    /// The height the page has room for, so the footer sits at the bottom of a page taller than the
    /// table; on a shorter one it follows the table and the page scrolls.
    let mutable fill = 0
    let footerBlock() = m 12+hintToggle.Height+m 10+m 44+m 6
    let footerTop() = max (contentBottom()+m 16) (fill-footerBlock())
    let icon (path:string option) =
        match path with
        | None -> None
        | Some path ->
            match icons.TryGetValue path with
            | true,image -> Some image
            | _ ->
                let image = try ApplicationNames.icon path None with _ -> ApplicationNames.glyphIcon WindowGlyph
                icons.[path] <- image
                Some image
    /// Every row still and whole, as the page or another app is shown; a row plays only while the
    /// pointer is on it, as the pictures are read at a glance and need no show of their own.
    let settle() =
        plays <- Array.create (List.length (bindings())) (Double.PositiveInfinity,false)
        timer.Stop()
    let relayout() =
        widestRow <- -1
        if scope.IsSome && (app()).IsNone then scope <- None
        let offset = (bindings()).Length
        screenRows |> Seq.iteri(fun i button ->
            button.Visible <- scope.IsNone
            let row = rowRect (offset+i)
            button.Bounds <- row
            button.Invalidate())
        let count = List.length (entries())
        addApp.Location <- Point(0,(itemRect count).Top+m 8)
        addApp.Width <- listWidth()
        let reset = if scope.IsNone then resetEverywhere else resetApp
        resetEverywhere.Visible <- scope.IsNone
        resetApp.Visible <- scope.IsSome
        reset.Location <- Point(this.Width-reset.Width-m 2,(rowsTop()-reset.Height)/2)
        reset.Offered <- bindings()<>defaults()
        addGesture.Location <- Point(this.Width-addGesture.Width,addGestureTop())
        addScreen.Visible <- scope.IsNone
        let right = if stackAddButtons() then this.Width else addGesture.Left-m 8
        addScreen.Location <- Point(right-addScreen.Width,buttonsTop())
        let footer = footerTop()
        let body = SettingsUi.bodyFont()
        let hintCaptionWidth = GestureUi.measure (tr Strings.Settings.gestureHint.caption) body
        hintToggle.Location <- Point(0,footer+m 12+m 44+m 10)
        trailToggle.Location <- Point(hintToggle.Right+m 6+hintCaptionWidth+m 24,hintToggle.Top)
        let height = footer+footerBlock()
        if this.Height<>height then this.Height <- height
        this.Invalidate()
    let refresh() =
        if plays.Length<>List.length (bindings()) then settle()
        relayout()
    let select (next:string option) =
        if next<>scope then
            scope <- next
            hoverRow <- -1
            settle()
            relayout()
    let openGesture screenOnly slot =
        use dialog = new MouseGestureDialog(scope,table(),?screenSlot=slot,screenOnly=screenOnly)
        if dialog.ShowDialog(this.FindForm())=DialogResult.OK then
            match dialog.ScreenResult,dialog.Result with
            | Some(position,action),_ ->
                ScreenGestureSettings.save position action
                select None
            | _,Some binding ->
                scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                saveBindings (fun bindings -> MouseGestures.bind bindings binding)
            | _ -> ()
    let syncScreenRows() =
        let current = ScreenGestureSettings.table()
        this.SuspendLayout()
        let previous = screenRows.ToArray()
        screenRows.Clear()
        for button in previous do button.Dispose()
        for id,text,slot in Commands.screenTriggerSettings do
            match MouseTriggers.action current slot with
            | Some action ->
                let button = new ScreenGestureRow(slot,tr text.caption,action,columns,Name="gesture-row-"+id)
                button.Click.Add(fun _ -> openGesture true (Some slot))
                screenRows.Add button
                this.Controls.Add button
            | None -> ()
        this.ResumeLayout(false)
        relayout()
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.Selectable ||| ControlStyles.ResizeRedraw,true)
        this.TabStop <- true
        this.Name <- "mouse-gesture-editor"
        this.AccessibleRole <- AccessibleRole.List
        this.AccessibleName <- tr Strings.MouseGestures.scopes
        this.Margin <- Padding(0,m 8,0,m 8)
        hintToggle.Name <- "gesture-hint"
        hintToggle.AccessibleName <- tr Strings.Settings.gestureHint.caption
        trailToggle.Name <- "gesture-trail"
        trailToggle.AccessibleName <- tr Strings.Settings.gestureTrail.caption
        addApp.Name <- "add-gesture-app"
        addScreen.Name <- "add-screen-gesture"
        addGesture.Name <- "add-gesture"
        for control in [addApp :> Control; addScreen :> Control; addGesture :> Control; hintToggle :> Control; trailToggle :> Control; resetEverywhere :> Control; resetApp :> Control] do
            this.Controls.Add(control)
        menu.Owner <- this
        this.HandleCreated.Add(fun _ -> menu.Scan())
        timer.Tick.Add(fun _ ->
            let now = clock.Elapsed.TotalMilliseconds
            let running = plays |> Array.exists(fun (start,loop) -> not (Double.IsInfinity start) && (loop || now-start<GestureGlyph.period))
            if not running then timer.Stop()
            this.Invalidate(Rectangle(tableLeft(),rowsTop(),m 56,rowsShown()*rowHeight())))
        resetEverywhere.Click.Add(fun _ -> save { table() with everywhere=MouseGestures.defaults })
        resetApp.Click.Add(fun _ ->
            scope |> Option.iter(fun path -> notices.Remove path |> ignore)
            saveBindings (fun _ -> defaults()))
        addScreen.Click.Add(fun _ -> openGesture true None)
        addGesture.Click.Add(fun _ -> openGesture false None)
        addApp.Click.Add(fun _ ->
            menu.OpenFresh(addApp.RectangleToScreen(addApp.ClientRectangle),apps() |> List.map(fun app -> app.path)))
        menu.Picked.Add(fun path ->
            if (MouseGestures.appFor (table()) path).IsNone then
                let preset = MouseGesturePresets.forApp path
                preset |> Option.iter(fun (name,_) -> notices.[path] <- name)
                save (MouseGestures.addApp (table()) path (preset |> Option.map snd |> Option.defaultValue []))
            let listed = MouseGestures.appFor (table()) path |> Option.map(fun app -> app.path)
            select listed)
        SettingsBindings.follow this "mouseGestures" (fun _ -> refresh())
        syncScreenRows()
        SettingsBindings.follow this "mouseTriggers" (fun _ -> syncScreenRows())
        let applyActive() =
            if not active then select None
            for control in [addApp :> Control; hintToggle :> Control; trailToggle :> Control; resetEverywhere :> Control; resetApp :> Control] do
                control.Enabled <- active
            this.TabStop <- active
            hoverItem <- -1
            hoverRow <- -1
            hoverPart <- ""
            hover.Hide()
            this.Cursor <- Cursors.Default
            if active then settle() else timer.Stop()
            this.Invalidate()
        SettingsBindings.follow this "enableMouseGestures" (fun value -> active <- unbox value; applyActive())
        applyActive()
        ThemeBinding.watch this (fun () ->
            for image in icons.Values do image.Dispose()
            icons.Clear()
            this.Invalidate())
        this.Disposed.Add(fun _ ->
            timer.Dispose()
            (menu :> IDisposable).Dispose()
            for image in icons.Values do image.Dispose())
        settle()

    override this.OnLayout(e) = base.OnLayout(e); relayout()
    override this.OnPaint(e) =
        let g = e.Graphics
        let p = SettingsColors.current()
        let background = if isNull this.Parent then p.background else this.Parent.BackColor
        g.Clear(background)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let body = SettingsUi.bodyFont()
        let small = GestureUi.smallFont()
        let accent = GestureUi.accent p
        let focusCue = this.Focused && this.ShowFocusCues
        GestureUi.text g (tr Strings.MouseGestures.scopes) small (Rectangle(0,0,listWidth(),m 22)) p.muted
        // The places gestures apply: everywhere, then each app with its own switch.
        entries() |> List.iteri(fun index entry ->
            let bounds = itemRect index
            let on = isOn entry
            let off = not on
            let isSelected = entry=scope
            if isSelected || index=hoverItem then
                use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (SettingsShapes.controlRadius())
                use fill = new SolidBrush(if isSelected then p.selection else p.hover)
                g.FillPath(fill,shape)
            if isSelected && focusCue then
                SettingsShapes.drawFocusRing g (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (SettingsShapes.controlRadius()) p
            let iconSize = m 16
            let iconBounds = Rectangle(bounds.X+m 10,bounds.Y+(bounds.Height-iconSize)/2,iconSize,iconSize)
            match icon entry with
            | Some image -> g.DrawImage(image,iconBounds)
            | None ->
                // A globe for everywhere.
                let color = if off then p.muted else p.text
                if not (UiFace.glyph g 0xE774 (RectangleF.op_Implicit iconBounds) color) then
                    use pen = new Pen(color,float32(Dpi.scaleF 1.2))
                    g.DrawEllipse(pen,iconBounds)
                    g.DrawEllipse(pen,RectangleF(float32 iconBounds.X+float32 iconSize*0.28f,float32 iconBounds.Y,float32 iconSize*0.44f,float32 iconSize))
                    g.DrawLine(pen,iconBounds.X,iconBounds.Y+iconSize/2,iconBounds.Right,iconBounds.Y+iconSize/2)
            let textRight = (toggleRect bounds).Left-m 4
            let name = match entry with None -> tr Strings.MouseGestures.everywhere | Some path -> GestureUi.appName path
            let sub = match entry with None -> tr Strings.MouseGestures.allApps | Some path -> IO.Path.GetFileName path
            let nameFont = if isSelected then SettingsUi.subsectionFont() else body
            GestureUi.text g name nameFont (Rectangle(bounds.X+m 34,bounds.Y+m 3,textRight-bounds.X-m 34,m 22)) (if off then p.muted else p.text)
            GestureUi.text g sub (match entry with None -> small | Some _ -> GestureUi.monoFont()) (Rectangle(bounds.X+m 34,bounds.Y+m 23,textRight-bounds.X-m 34,m 18)) p.muted
            // Each place's own switch, everywhere's too, as the settings' switches look.
            let switch = toggleRect bounds
            SettingsShapes.drawSwitch g (RectangleF.op_Implicit switch) (if on then 1.0f else 0.0f) (index=hoverItem && hoverPart="toggle") true p)
        // The table: its heading, then a row for each gesture.
        let left = tableLeft()
        GestureUi.text g (tr Strings.MouseGestures.gesture) small (Rectangle(left+m 8,0,m 60,rowsTop())) p.muted
        let actionLeft,doesLeft = columns()
        GestureUi.text g (tr Strings.MouseGestures.action) small (Rectangle(left+actionLeft+m 4,0,doesLeft-actionLeft-m 4,rowsTop())) p.muted
        GestureUi.text g (tr Strings.MouseGestures.does) small (Rectangle(left+doesLeft,0,m 120,rowsTop())) p.muted
        use rule = new Pen(p.border)
        g.DrawLine(rule,left,rowsTop()-1,this.Width,rowsTop()-1)
        let current = bindings()
        overrideMarks <- Array.create current.Length Rectangle.Empty
        let off = not (isOn scope)
        let now = clock.Elapsed.TotalMilliseconds
        let empty = current.IsEmpty && (scope.IsSome || screenRows.Count=0)
        if empty then
            let row = rowRect 0
            let message = GestureUi.emptyMessage scope.IsSome (not off) (not (MouseGestures.everywhereInUse (table())).IsEmpty)
            TextRenderer.DrawText(g,tr message,small,Rectangle(row.X+m 8,row.Y,row.Width-m 16,row.Height),p.muted,
                                  TextFormatFlags.WordBreak ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPrefix)
            g.DrawLine(rule,row.X,row.Bottom-1,row.Right,row.Bottom-1)
        current |> List.iteri(fun index binding ->
            let row = rowRect index
            if index=hoverRow then
                use fill = new SolidBrush(p.hover)
                g.FillRectangle(fill,row)
            let cell = GestureTableRow.drawCell g p row
            let route = GestureGlyph.bindingRoute binding (float32 cell.Width) (float32 cell.X+float32 cell.Width/2.0f) (float32 cell.Y+float32 cell.Height/2.0f)
            let start,loop = if index<plays.Length then plays.[index] else Double.PositiveInfinity,false
            let drawn,press = GestureUi.progress now start loop
            GestureGlyph.draw g route GestureGlyph.cell (float32(Dpi.currentFactor())) drawn press accent (GestureUi.cellFill p)
            let overridden = if scope.IsSome then MouseGestures.overrides (table()) binding else None
            let execRight = (GestureTableRow.deleteRect row).Left-m 6-(if overridden.IsSome then m 24 else 0)
            let nameEnd = GestureTableRow.drawAction g p row (actionLeft,doesLeft) execRight binding.action
            let overrideRect = overridden |> Option.map(fun _ -> Rectangle(nameEnd+m 8,row.Y+(row.Height-m 16)/2,m 16,m 16))
            if index<overrideMarks.Length then overrideMarks.[index] <- defaultArg overrideRect Rectangle.Empty
            // Two cards, the front one filled: this app's gesture laid over everything's.
            overrideRect |> Option.iter(fun r ->
                let color = GestureUi.warning()
                let card = float32 r.Width*0.62f
                use pen = new Pen(color,float32(Dpi.scaleF 1.3))
                use back = SettingsShapes.rounded (RectangleF(float32 r.Right-card-1.0f,float32 r.Y+1.0f,card,card)) (float32(Dpi.scaleF 2.0))
                g.DrawPath(pen,back)
                use front = SettingsShapes.rounded (RectangleF(float32 r.X+1.0f,float32 r.Bottom-card-1.0f,card,card)) (float32(Dpi.scaleF 2.0))
                use fill = new SolidBrush(color)
                g.FillPath(fill,front))
            if index=hoverRow then GestureTableRow.drawRowButton g p DeleteGlyph (GestureTableRow.deleteRect row) (hoverPart="delete")
            g.DrawLine(rule,row.X,row.Bottom-1,row.Right,row.Bottom-1))
        // An app picked: taking it off the list, beside its gestures' reset.
        if scope.IsSome then GestureTableRow.drawRowButton g p DeleteGlyph (removeAppRect()) (hoverPart="remove")
        if off && not empty then
            // Switched off: the rows show through, dimmed, and the reason is said under them.
            use veil = new SolidBrush(Color.FromArgb(150,background))
            g.FillRectangle(veil,Rectangle(left,rowsTop(),this.Width-left,rowsShown()*rowHeight()))
        let actionTop = tableActionTop()
        if off && not empty then
            let bounds = if scope.IsNone then Rectangle(left+m 8,actionTop,max 0 (this.Width-left-m 16),buttonsTop()-actionTop)
                         else Rectangle(left+m 8,actionTop,max 0 (addGesture.Left-left-m 16),addGesture.Height)
            GestureUi.text g (tr (match scope with None -> Strings.MouseGestures.everywhereOff | Some _ -> Strings.MouseGestures.offIn (GestureUi.scopeName scope))) small bounds p.muted
        blankRect.Value <- Rectangle.Empty
        match scope with
        | Some path when notices.ContainsKey path ->
            let bounds = noticeRect()
            GestureUi.pill g bounds (Color.FromArgb(36,accent))
            let said = tr (Strings.MouseGestures.presetFilled notices.[path])+"  ·  "
            let saidWidth = GestureUi.measure said small
            GestureUi.text g said small (Rectangle(bounds.X+m 10,bounds.Y,saidWidth+m 4,bounds.Height)) (GestureUi.accentText p)
            let link = tr Strings.MouseGestures.startEmpty
            let linkFont = SettingsUi.font (SettingsUi.smallFamily()) 9.0f (if hoverPart="blank" then FontStyle.Underline else FontStyle.Regular)
            let linkBounds = Rectangle(bounds.X+m 10+saidWidth,bounds.Y,GestureUi.measure link linkFont+m 4,bounds.Height)
            GestureUi.text g link linkFont linkBounds (GestureUi.accentText p)
            blankRect.Value <- linkBounds
        | _ -> ()
        let footer = footerTop()
        g.DrawLine(rule,0,footer,this.Width,footer)
        // The hint and trail switches side by side on the last footer row.
        let hintLeft = hintToggle.Right+m 6
        GestureUi.text g (tr Strings.Settings.gestureHint.caption) body (Rectangle(hintLeft,hintToggle.Top,max 0 (trailToggle.Left-hintLeft-m 8),hintToggle.Height)) p.muted
        let trailLeft = trailToggle.Right+m 6
        GestureUi.text g (tr Strings.Settings.gestureTrail.caption) body (Rectangle(trailLeft,trailToggle.Top,max 0 (this.Width-trailLeft),trailToggle.Height)) p.muted
        // The right-click drawing legend spans the full width above the switches.
        let legend = footer+m 8
        g.DrawLine(rule,0,hintToggle.Top-m 8,this.Width,hintToggle.Top-m 8)
        let r = float32(Dpi.scaleF 3.4)
        let cx,cy = float32(m 6),float32(legend+m 10)
        use ringPen = new Pen(accent,float32(Dpi.scaleF 1.4))
        g.DrawEllipse(ringPen,cx-r,cy-r,2.0f*r,2.0f*r)
        let tip = float32(m 32)
        let wing = float32(m 4)
        use shaft = GestureGlyph.strokePen accent (float32(Dpi.currentFactor())*GestureGlyph.cell.line)
        g.DrawLine(shaft,cx+r,cy,tip,cy)
        g.DrawLines(ringPen,[|PointF(tip-wing,cy-wing);PointF(tip,cy);PointF(tip-wing,cy+wing)|])
        GestureUi.text g (tr Strings.MouseGestures.legend) small (Rectangle(m 40,legend,max 0 (this.Width-m 40),m 20)) p.muted
        GestureUi.text g (tr Strings.MouseGestures.holdToDrag) small (Rectangle(m 40,legend+m 22,max 0 (this.Width-m 40),m 20)) p.muted
        if not active then
            use veil = new SolidBrush(Color.FromArgb(160,background))
            g.FillRectangle(veil,this.ClientRectangle)
        g.DrawLine(rule,0,this.Height-1,this.Width,this.Height-1)

    member private this.hit(point:Point) =
        let items = entries()
        let item = [0..items.Length-1] |> List.tryFind(fun index -> (itemRect index).Contains(point))
        match item with
        | Some index ->
            let bounds = itemRect index
            let part =
                if (toggleRect bounds).Contains(point) then "toggle" else "item"
            index,-1,part
        | None when scope.IsSome && (removeAppRect()).Contains(point) -> -1,-1,"remove"
        | None ->
            let rows = List.length (bindings())
            match [0..rows-1] |> List.tryFind(fun index -> (rowRect index).Contains(point)) with
            | Some index ->
                let row = rowRect index
                let part =
                    if (GestureTableRow.deleteRect row).Contains(point) then "delete"
                    elif Rectangle(row.X+m 8,row.Y+(row.Height-m 40)/2,m 40,m 40).Contains(point) then "cell"
                    elif scope.IsSome && index<overrideMarks.Length && not overrideMarks.[index].IsEmpty && Rectangle.Inflate(overrideMarks.[index],m 4,m 4).Contains(point) && (MouseGestures.overrides (table()) (bindings()).[index]).IsSome then "override"
                    else "row"
                -1,index,part
            | None -> -1,-1,(if blankRect.Value.Contains(point) then "blank" else "")
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let item,row,part = if active then this.hit e.Location else -1,-1,""
        if item<>hoverItem || row<>hoverRow || part<>hoverPart then
            // A gesture plays while the pointer is on its picture, not anywhere on its row.
            let was = if hoverPart="cell" then hoverRow else -1
            let playing = if part="cell" then row else -1
            if playing<>was then
                let now = clock.Elapsed.TotalMilliseconds
                if was>=0 && was<plays.Length then plays.[was] <- Double.PositiveInfinity,false
                if playing>=0 && playing<plays.Length then
                    plays.[playing] <- now,true
                    if GestureUi.animate() then timer.Start()
            hoverItem <- item
            hoverRow <- row
            hoverPart <- part
            this.Cursor <- if part="toggle" || part="remove" || part="delete" || part="blank" || part="item" || part="row" || part="cell" then Cursors.Hand else Cursors.Default
            this.Invalidate()
            // Only parts whose meaning is not plain from their look: a row's bin and the drawn
            // gestures say what they are already; the bin over the table names the app it takes off.
            let tip =
                match part with
                | "toggle" ->
                    let tip = match (entries()).[item] with
                              | None -> Strings.MouseGestures.useEverywhere
                              | entry -> Strings.MouseGestures.useIn (GestureUi.scopeName entry)
                    Some(tr tip,toggleRect (itemRect item))
                | "remove" -> Some(tr (Strings.MouseGestures.removeApp (GestureUi.scopeName scope)),removeAppRect())
                | "override" ->
                    let binding = (bindings()).[row]
                    MouseGestures.overrides (table()) binding |> Option.map(fun other ->
                        tr (Strings.MouseGestures.overridesEverywhere (if binding.samples.IsEmpty then MouseGestures.arrows binding.gesture else tr Strings.MouseGestures.freehand) (Commands.gestureAction other)),overrideMarks.[row])
                | _ -> None
            match tip with
            | Some(text,bounds) -> hover.Show(text,bounds)
            | None -> hover.Hide()
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        if hoverRow>=0 && hoverRow<plays.Length then plays.[hoverRow] <- Double.PositiveInfinity,false
        hoverItem <- -1
        hoverRow <- -1
        hoverPart <- ""
        hover.Hide()
        this.Invalidate()
    override this.OnMouseDown(e) =
        base.OnMouseDown(e)
        if e.Button=MouseButtons.Left && active then
            this.Focus() |> ignore
            let item,row,part = this.hit e.Location
            let items = entries()
            match part with
            | "toggle" -> toggle items.[item]
            | "remove" ->
                scope |> Option.iter(fun path ->
                    notices.Remove path |> ignore
                    scope <- None
                    save (MouseGestures.removeApp (table()) path (MouseGesturePresets.forApp path).IsSome))
            | "item" -> select items.[item]
            | "delete" ->
                let gesture = (bindings()).[row].gesture
                scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                saveBindings (fun bindings -> MouseGestures.unbind bindings gesture)
            | "blank" ->
                scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                saveBindings (fun _ -> [])
            // Anywhere else on a row opens it, filled in, to change it.
            | "row" | "cell" | "override" -> this.Edit row
            | _ -> ()
    /// The row's gesture in the dialog that adds one, filled in; saved where it was in the list.
    member this.Edit(row:int) =
        match bindings() |> List.tryItem row with
        | Some binding ->
            use dialog = new MouseGestureDialog(scope,table(),binding)
            if dialog.ShowDialog(this.FindForm())=DialogResult.OK then
                dialog.Result |> Option.iter(fun next ->
                    scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                    saveBindings (fun bindings -> MouseGestures.rebind bindings binding.gesture next))
        | None -> ()
    override this.IsInputKey(key) =
        match key &&& Keys.KeyCode with
        | Keys.Up | Keys.Down -> true
        | _ -> base.IsInputKey(key)
    override this.OnKeyDown(e) =
        base.OnKeyDown(e)
        let items = entries()
        let index = items |> List.tryFindIndex ((=) scope) |> Option.defaultValue 0
        match e.KeyCode with
        | _ when not active -> ()
        | Keys.Up when index>0 -> select items.[index-1]; e.Handled <- true
        | Keys.Down when index<items.Length-1 -> select items.[index+1]; e.Handled <- true
        | Keys.Space ->
            toggle scope
            e.Handled <- true
        | _ -> ()
    override this.OnGotFocus(e) = base.OnGotFocus(e); this.Invalidate()
    override this.OnLostFocus(e) = base.OnLostFocus(e); this.Invalidate()
    /// The place shown: None for everywhere, else an app's path.
    member _.Scope with get() = scope and set(value) = select value
    member _.AddGestureButton = addGesture
    member _.AddAppButton = addApp
    member _.Menu = menu
    /// Where the Action and Does columns start.
    member _.Columns = columns()
    /// Where the button that takes the app picked off the list is.
    member _.RemoveAppBounds = removeAppRect()
    /// The height to stretch to, so the footer meets the bottom of the page.
    member _.Fill
        with get() = fill
        and set value =
            if fill<>value then
                fill <- value
                relayout()
    /// Where the row's override mark was last painted; empty where it overrides nothing.
    member _.OverrideMark(row:int) = if row<overrideMarks.Length then overrideMarks.[row] else Rectangle.Empty

/// Picks an action (SendKeys, WindowTabs command, or Run program/command) or clears it, used by
/// screen edge scroll and screen corner triggers.
type GestureActionDialog(title:string, ?initial:GestureAction) as this =
    inherit GestureDialogForm()
    let mutable result : GestureAction option = None
    let layout = new TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=Padding(Dpi.scale 20,Dpi.scale 14,Dpi.scale 20,Dpi.scale 16))
    let label text = new Label(Text=text,AutoSize=true,UseMnemonic=false,Tag="muted",Margin=Padding(0,Dpi.scale 8,0,Dpi.scale 4))
    let width = Dpi.scale 420
    let kind = SettingsUi.choice [|tr Strings.MouseGestures.sendKeys;tr Strings.MouseGestures.runCommand;tr Strings.MouseGestures.runProgram|]
    let commands,command = GestureUi.commandChoice()
    let keys = new SettingsShortcutInput(Font=SettingsUi.bodyFont(),AnyKey=true,Sequential=true)
    let nameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 180)
    let keysRow = new TableLayoutPanel(ColumnCount=2,RowCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let targetBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programTarget)
    let targetInput = new SettingsTextInput(targetBox,Width=Dpi.scale 180)
    let browseBtn = SettingsUi.button (tr Strings.MouseGestures.browse)
    let argsBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programArgs)
    let argsInput = new SettingsTextInput(argsBox,Width=Dpi.scale 140)
    let runNameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let runNameInput = new SettingsTextInput(runNameBox,Width=Dpi.scale 180)
    let hiddenRow,hiddenToggle = SettingsUi.runHiddenRow()
    let runRow = GestureUi.programFields width targetInput browseBtn runNameInput hiddenRow argsInput
    let actionArea = new Panel(Margin=Padding(0,Dpi.scale 8,0,0))
    let problem = new Label(AutoSize=false,UseMnemonic=false,Margin=Padding(0,Dpi.scale 8,0,0))
    let save = SettingsUi.button (tr Strings.Common.save)
    let clear = SettingsUi.button (tr Strings.MouseGestures.removeAction)
    let showKind() =
        let idx = kind.SelectedIndex
        keysRow.Visible <- (idx=0)
        command.Visible <- (idx=1)
        runRow.Visible <- (idx=2)
    let fitAction() =
        let row = keysRow.GetPreferredSize(Size.Empty)
        let run = runRow.GetPreferredSize(Size.Empty)
        actionArea.Size <- Size(max command.Width (max row.Width run.Width),max command.Height (max row.Height run.Height))
    do
        this.Text <- title
        this.Font <- SettingsUi.bodyFont()
        this.FormBorderStyle <- FormBorderStyle.FixedDialog
        this.MaximizeBox <- false
        this.MinimizeBox <- false
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        this.StartPosition <- FormStartPosition.CenterParent
        this.AutoSize <- true
        this.AutoSizeMode <- AutoSizeMode.GrowAndShrink
        kind.SelectedIndex <- 0
        kind.Margin <- Padding.Empty
        kind.Width <- width
        command.Width <- width
        keysRow.Controls.Add(label (tr Strings.MouseGestures.keysKind),0,0)
        keysRow.Controls.Add(label (tr Strings.MouseGestures.name),1,0)
        keysRow.Controls.Add(keys,0,1)
        keysRow.Controls.Add(nameInput,1,1)
        keys.Margin <- Padding(0,0,Dpi.scale 12,0)
        nameInput.Margin <- Padding.Empty
        keysRow.MinimumSize <- Size(width,0)
        keysRow.MaximumSize <- Size(width,0)
        keysRow.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        keysRow.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        nameInput.Anchor <- AnchorStyles.Left ||| AnchorStyles.Right
        command.Location <- Point.Empty
        keysRow.Location <- Point.Empty
        runRow.Location <- Point.Empty
        actionArea.Controls.Add(command)
        actionArea.Controls.Add(keysRow)
        actionArea.Controls.Add(runRow)
        problem.Size <- Size(width,TextRenderer.MeasureText("X",this.Font).Height+Dpi.scale 4)
        problem.AutoEllipsis <- true
        let actionLbl = label (tr Strings.MouseGestures.action)
        actionLbl.Margin <- Padding(0,0,0,Dpi.scale 4)
        for control in [actionLbl :> Control; kind :> Control; actionArea :> Control; problem :> Control] do
            layout.Controls.Add(control)
        let buttons = new FlowLayoutPanel(FlowDirection=FlowDirection.RightToLeft,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding(0,Dpi.scale 12,0,0))
        save.Kind <- SettingsButtonKind.Primary
        save.Margin <- Padding.Empty
        clear.Margin <- Padding(0,0,Dpi.scale 8,0)
        clear.Kind <- SettingsButtonKind.Subtle
        buttons.Controls.Add(save)
        if initial.IsSome then buttons.Controls.Add(clear)
        layout.Controls.Add(buttons)
        this.Controls.Add(layout)
        browseBtn.Click.Add(fun _ ->
            use picker = new OpenFileDialog(Title=tr Strings.MouseGestures.chooseProgram,Filter=Localization.plain Strings.MouseGestures.executableFiles,CheckFileExists=true)
            if picker.ShowDialog(this)=DialogResult.OK then
                targetBox.Text <- picker.FileName
                if String.IsNullOrWhiteSpace runNameBox.Text then
                    runNameBox.Text <- IO.Path.GetFileNameWithoutExtension picker.FileName)
        kind.SelectedIndexChanged.Add(fun _ -> showKind(); problem.Text <- "")
        command.SelectedIndexChanged.Add(fun _ -> problem.Text <- "")
        keys.Changed.Add(fun _ -> problem.Text <- "")
        targetBox.TextChanged.Add(fun _ -> problem.Text <- "")
        clear.Click.Add(fun _ -> result <- None; this.DialogResult <- DialogResult.OK)
        save.Click.Add(fun _ ->
            let fail (text:LocalizedText) = problem.ForeColor <- GestureUi.error(); problem.Text <- tr text
            if kind.SelectedIndex=1 then
                if command.SelectedIndex<=0 then fail Strings.MouseGestures.needCommand
                else result <- Some(GestureCommand commands.[command.SelectedIndex-1].id); this.DialogResult <- DialogResult.OK
            elif kind.SelectedIndex=2 then
                let target = targetBox.Text.Trim()
                if String.IsNullOrWhiteSpace target then fail Strings.MouseGestures.needTarget
                else result <- Some(GestureRun(target,argsBox.Text.Trim(),hiddenToggle.Checked,runNameBox.Text.Trim())); this.DialogResult <- DialogResult.OK
            elif keys.Shortcut=0 then fail Strings.MouseGestures.needKeys
            else result <- Some(GestureKeys(keys.Sequence,nameBox.Text.Trim())); this.DialogResult <- DialogResult.OK)
        initial |> Option.iter(fun action ->
            match action with
            | GestureCommand id ->
                kind.SelectedIndex <- 1
                commands |> List.tryFindIndex(fun each -> each.id=id) |> Option.iter(fun index -> command.SelectedIndex <- index+1)
            | GestureKeys(codes,name) ->
                kind.SelectedIndex <- 0
                keys.Sequence <- codes
                nameBox.Text <- name
            | GestureRun(target,args,hidden,name) ->
                kind.SelectedIndex <- 2
                targetBox.Text <- target
                argsBox.Text <- args
                hiddenToggle.Checked <- hidden
                runNameBox.Text <- name)
        showKind()
        fitAction()
        this.HandleCreated.Add(fun _ -> SettingsUi.apply this; fitAction())
        ThemeBinding.watch this (fun () -> SettingsUi.apply this; fitAction())
    member _.Result = result
    static member pick (owner:IWin32Window) title current apply =
        use dialog = new GestureActionDialog(title,?initial=current)
        if dialog.ShowDialog(owner)=DialogResult.OK then apply dialog.Result

type MouseGestureView() =
    let panel,table = SettingsUi.page()
    let editor = new MouseGestureEditor()
    do
        let card = new SettingsCard(Name="mouse-gestures-card")
        SettingsUi.add table card
        SettingsBindings.toggleRow card "mouse-gestures"
        SettingsUi.add card editor
        let similarity = SettingsBindings.numberRow card "freehandSimilarity"
        let syncSimilarity _ = similarity.Enabled <- MouseGestureRules.freehandActive()
        for key in ["enableMouseGestures";"mouseGestures"] do SettingsBindings.follow similarity key syncSimilarity
        syncSimilarity ()
        let delay = SettingsBindings.number "hotCornerDelay"
        let delayRow = SettingsUi.settingRowControl card "hotCornerDelay" delay
        let syncDelay (bindings:MouseTriggerTable) = delayRow.Collapsed <- bindings.corners.IsEmpty
        SettingsBindings.follow delay "mouseTriggers" (fun value -> syncDelay (unbox value))
        syncDelay (ScreenGestureSettings.table())
        // The editor fills remaining room when extra sections are collapsed; never shrinks below its own content.
        let fit _ =
            let page = panel :?> SettingsPage
            editor.Fill <- max 0 (page.room-(table.Height-editor.Height))
        panel.SizeChanged.Add(fit)
        table.SizeChanged.Add(fit)
    member _.Editor = editor
    interface ISettingsView with
        member _.key = MouseGestureSettings
        member _.title = tr Strings.Pages.mouseGestures
        member _.control = panel :> Control
