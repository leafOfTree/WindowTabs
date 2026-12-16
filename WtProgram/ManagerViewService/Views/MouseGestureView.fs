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
    let drawCheck (g:Graphics) (color:Color) right top =
        let state = g.Save()
        g.SmoothingMode <- SmoothingMode.AntiAlias
        use pen = new Pen(color,float32(Dpi.scale 2),StartCap=LineCap.Round,EndCap=LineCap.Round)
        g.DrawLines(pen,[|Point(right-Dpi.scale 9,top+Dpi.scale 4);Point(right-Dpi.scale 6,top+Dpi.scale 7);Point(right,top)|])
        g.Restore(state)
    /// The gesture cells' ground, a step off the page's.
    let cellFill (p:SettingsPalette) =
        if SystemInformation.HighContrast then p.surface
        elif ThemeService.currentIsDark() then p.surface else Color.FromRGB(0xF7F7F6)
    let accent (p:SettingsPalette) = if SystemInformation.HighContrast then SystemColors.Highlight else p.accent
    let accentText (p:SettingsPalette) = if SystemInformation.HighContrast then SystemColors.Highlight else p.accentText
    [<Literal>]
    let CommandIndex = 0
    [<Literal>]
    let ShortcutIndex = 1
    [<Literal>]
    let ProgramIndex = 2
    let actionColors (p:SettingsPalette) index =
        if SystemInformation.HighContrast then SystemColors.Control,SystemColors.ControlText
        else
            match index with
            | CommandIndex -> Color.FromArgb(36,p.accent),p.accentText
            | ShortcutIndex -> Color.FromArgb(24,p.text),p.text
            | _ -> Color.FromArgb(36,p.programAction),p.programAction
    let drawActionGlyph index (g:Graphics) (bounds:Rectangle) (color:Color) =
        let state = g.Save()
        g.SmoothingMode <- SmoothingMode.AntiAlias
        g.TranslateTransform(float32 bounds.X,float32 bounds.Y)
        g.ScaleTransform(float32 bounds.Width/16.f,float32 bounds.Height/16.f)
        use pen = new Pen(color,1.25f,LineJoin=LineJoin.Round)
        match index with
        | ShortcutIndex ->
            g.DrawRectangle(pen,1,3,14,10)
            for x in [4;7;10] do g.DrawLine(pen,x,6,x+1,6)
            g.DrawLine(pen,4,10,12,10)
        | CommandIndex ->
            // The logo has two overlapping windows, with the rear tab on the left and the front tab on the right.
            use tab = new GraphicsPath()
            tab.AddArc(1,1,2,2,180.f,90.f)
            tab.AddArc(4,1,2,2,270.f,90.f)
            tab.AddLine(6,2,6,3)
            tab.AddArc(11,3,2,2,270.f,90.f)
            tab.AddArc(11,9,2,2,0.f,90.f)
            tab.AddArc(1,9,2,2,90.f,90.f)
            tab.CloseFigure()
            use rear = new SolidBrush(Color.FromArgb(148,color))
            use front = new SolidBrush(color)
            g.FillPath(rear,tab)
            use flip = new Matrix(-1.f,0.f,0.f,1.f,16.f,4.f)
            tab.Transform(flip)
            g.FillPath(front,tab)
        | _ ->
            use window = SettingsShapes.rounded (RectangleF(1.f,2.f,14.f,12.f)) 2.f
            g.DrawPath(pen,window)
            use ink = new SolidBrush(color)
            g.FillPolygon(ink,[|Point(6,4);Point(12,8);Point(6,12)|])
        g.Restore(state)
    let actionChoice() =
        let combo = SettingsUi.choice [|tr Strings.MouseGestures.runCommand;tr Strings.MouseGestures.sendKeys;tr Strings.MouseGestures.runProgram|]
        let prompt = tr Strings.MouseGestures.chooseAction
        combo.Text <- prompt
        combo.SelectedIndexChanged.Add(fun _ -> if combo.SelectedIndex < 0 then combo.Text <- prompt)
        combo.ItemGlyph <- Some(fun index g bounds foreground ->
            let color =
                if SystemInformation.HighContrast || not combo.Enabled then foreground
                else snd (actionColors (SettingsColors.current()) index)
            drawActionGlyph index g bounds color)
        combo.FitToItems()
        combo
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
    let shortcutColumns width (row:TableLayoutPanel) (input:SettingsShortcutInput) =
        row.MinimumSize <- Size(width,0)
        row.MaximumSize <- Size(width,0)
        for _ in 1..2 do row.ColumnStyles.Add(ColumnStyle(SizeType.Percent,50.f)) |> ignore
        input.Dock <- DockStyle.Fill
        input.Margin <- Padding(0,0,Dpi.scale 6,0)

    let private presetChoice controlName caption cue (row:Control) entries select =
        let title = tr caption
        let columns = entries |> Array.map(fun (command,name,_,_) -> command,tr name)
        let choices = columns |> Array.map(fun (command,name) -> command+" · "+name)
        let aliases = entries |> Array.map(fun (_,name,group,extra) ->
            List.distinct (Localization.all name @ Localization.all group @ extra))
        let combo = SettingsUi.choice (Array.append [|title|] choices)
        combo.DropDownColumns <- Some(fun index -> columns.[index-1])
        combo.SearchCue <- Some(tr cue)
        combo.SearchAliases <- fun index -> if index>0 then aliases.[index-1] else []
        combo.Name <- controlName
        combo.AccessibleName <- title
        combo.PromptFirst <- true
        combo.SelectedIndex <- 0
        combo.Borderless <- true
        combo.Cursor <- Cursors.Hand
        combo.Size <- Size(TextRenderer.MeasureText(title,combo.Font).Width+Dpi.scale 32,Dpi.scale 28)
        combo.Anchor <- AnchorStyles.Left
        combo.MatchDropDownWidth <- Some row
        combo.MaxRows <- Some 18
        combo.GroupForItem <- fun index ->
            let _,_,group,_ = entries.[index-1]
            Some(tr group)
        combo.SelectedIndexChanged.Add(fun _ ->
            if combo.SelectedIndex>0 then
                select (combo.SelectedIndex-1)
                combo.SelectedIndex <- 0)
        combo

    let shortcutFields width (row:TableLayoutPanel) (keys:SettingsShortcutInput) (nameBox:TextBox) (nameInput:Control) (keysLabel:Control) (nameLabel:Control) =
        let win chord = SettingsShortcut.encodeWithWin chord true
        let key = SettingsShortcut.encode
        let common =
            [| key (Keys.Alt ||| Keys.Tab), Strings.Settings.searchTabs.caption
               win (Keys.Shift ||| Keys.S), Strings.Commands.systemScreenshot.caption
               win (Keys.Shift ||| Keys.T), Strings.WindowsShortcuts.screenOcr
               win Keys.S, Strings.SettingsWindow.search
               win Keys.E, Strings.MagicCards.fileExplorer
               win Keys.D, Strings.MouseGestures.showDesktop
               win Keys.Tab, Strings.MouseGestures.taskView
               key (Keys.Control ||| Keys.Shift ||| Keys.Escape), Strings.MouseGestures.taskManager
               win Keys.V, Strings.MouseGestures.clipboardHistory
               win Keys.I, Strings.MouseGestures.windowsSettings
               win Keys.R, Strings.MouseGestures.runDialog
               win Keys.Left, Strings.MouseGestures.snapLeft
               win Keys.Right, Strings.MouseGestures.snapRight
               win Keys.Up, Strings.WindowsShortcuts.maximizeWindow
               win Keys.Down, Strings.WindowsShortcuts.restoreOrMinimize
               win (Keys.Shift ||| Keys.Left), Strings.WindowsShortcuts.moveMonitorLeft
               win (Keys.Shift ||| Keys.Right), Strings.WindowsShortcuts.moveMonitorRight
               key (Keys.Control ||| Keys.C), Strings.DropMenu.copy
               key (Keys.Control ||| Keys.V), Strings.MouseGestures.paste
               key (Keys.Control ||| Keys.Z), Strings.MouseGestures.undo |]
        let presets = [|
            for code,caption in common do
                yield code,caption,Strings.WindowsShortcuts.common
            for group,entries in Strings.WindowsShortcuts.groups do
                for win,chord,caption in entries do
                    yield SettingsShortcut.encodeWithWin chord win,caption,group |]
        let chordAliases code =
            let key = enum<Keys>(code &&& 0xff)
            let names = SettingsShortcut.parts code
            let mods = names |> List.take (names.Length-1)
            let searchOrders =
                match mods with
                | "Win"::(_::_ as rest) -> [mods;rest @ ["Win"]]
                | _ -> [mods]
            let keyNames = [SettingsShortcut.keyName key; key.ToString()]
            [ for name in keyNames do
                  for modifiers in searchOrders do
                      let chord = String.concat "+" (modifiers @ [name])
                      yield chord
                      yield chord.Replace("+"," + ")
                      yield chord.Replace("Win","Windows key") ]
        let entries = presets |> Array.map(fun (code,caption,group) -> SettingsShortcut.text code,caption,group,chordAliases code)
        let combo = presetChoice "gesture-shortcut-presets" Strings.MouseGestures.quickAddShortcut Strings.WindowsShortcuts.find row entries (fun index ->
            let code,caption,_ = presets.[index]
            keys.SelectPreset(code)
            nameBox.Text <- tr caption)
        shortcutColumns width row keys
        let gap = keys.Margin.Right
        keys.AccessibleName <- keysLabel.Text
        nameInput.Anchor <- AnchorStyles.Left ||| AnchorStyles.Right
        combo.Anchor <- AnchorStyles.Right
        combo.Margin <- Padding.Empty
        nameLabel.Margin <- Padding(gap,keysLabel.Margin.Top,0,keysLabel.Margin.Bottom)
        nameInput.Margin <- Padding(gap,0,0,0)
        row.Controls.Add(combo,0,0)
        row.SetColumnSpan(combo,2)
        row.Controls.Add(keysLabel,0,1)
        row.Controls.Add(nameLabel,1,1)
        row.Controls.Add(keys,0,2)
        row.Controls.Add(nameInput,1,2)

    let private programPresets row (editor:SettingsUi.ProgramEditor) =
        let presets = [| for group,commands in Strings.WindowsCommands.groups do
                             for exe,arguments,caption in commands do yield exe,arguments,caption,group |]
        let entries = presets |> Array.map(fun (exe,arguments,caption,group) ->
            (if arguments="" then exe else exe+" "+arguments),caption,group,[exe;arguments])
        presetChoice "gesture-program-presets" Strings.WindowsCommands.quickAdd Strings.WindowsCommands.find row entries (fun index ->
            let exe,arguments,caption,_ = presets.[index]
            editor.SelectPreset(exe,arguments,tr caption))

    let programFields width (targetBox:TextBox) (browse:Control) (nameBox:TextBox) (argsBox:TextBox) (hiddenRow:Control) editor =
        let target = SettingsUi.programTargetInput (Dpi.scale 180) targetBox
        let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 180)
        let args = new SettingsTextInput(argsBox,Width=Dpi.scale 140)
        let stretch = AnchorStyles.Left ||| AnchorStyles.Right
        let label caption =
            new Label(Text=tr caption,AutoSize=true,UseMnemonic=false,Tag="muted",Anchor=AnchorStyles.Left,Margin=Padding.Empty)
        let fields = new TableLayoutPanel(ColumnCount=2,RowCount=5,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                          MinimumSize=Size(width,0),MaximumSize=Size(width,0),Margin=Padding.Empty)
        fields.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        fields.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let title = label Strings.MouseGestures.programTarget
        let header = new TableLayoutPanel(ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=stretch,Margin=Padding(0,0,0,Dpi.scale 4))
        header.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.f)) |> ignore
        header.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        let presets = programPresets fields editor
        presets.Anchor <- AnchorStyles.Right
        presets.Margin <- Padding.Empty
        header.Controls.Add(title,0,0)
        header.Controls.Add(presets,1,0)
        let path = new TableLayoutPanel(ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=stretch,Margin=Padding.Empty)
        path.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        path.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        target.Anchor <- stretch
        target.Margin <- Padding(0,0,Dpi.scale 6,0)
        browse.MinimumSize <- Size(Dpi.scale 72,target.Height)
        browse.Margin <- Padding.Empty
        path.Controls.Add(target,0,0)
        path.Controls.Add(browse,1,0)
        fields.Controls.Add(header,0,0)
        fields.Controls.Add(path,0,1)
        fields.SetColumnSpan(header,2)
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
    let rowActionName action =
        match action with
        | GestureRun(target,args,_,name,_) ->
            let label =
                if String.IsNullOrWhiteSpace name then
                    let path = target.Trim().Trim('"')
                    try
                        let file = IO.Path.GetFileName(path)
                        if String.IsNullOrWhiteSpace file then path else file
                    with :? ArgumentException -> path
                else name.Trim()
            if String.IsNullOrWhiteSpace args then label else label+" "+args.Trim()
        | _ -> Commands.gestureActionText action
    /// The table already shows sent keys in a keycap; only a distinct action name belongs beside it.
    let rowText action =
        let name = rowActionName action
        match action with
        | GestureKeys(codes,_) ->
            let keys = SettingsShortcut.sequenceText codes
            Some keys,(if String.Equals(keys,name.Trim(),StringComparison.OrdinalIgnoreCase) then "" else name)
        | _ -> None,name
    let drawingCanvasSize() = Size(Dpi.scale 640,Dpi.scale 320)
    let centerDialog (dialog:Form) (anchor:Rectangle) (area:Rectangle) =
        let x = anchor.Left+(anchor.Width-dialog.Width)/2
        let y = anchor.Top+(anchor.Height-dialog.Height)/2
        dialog.Location <- Point(max area.Left (min x (area.Right-dialog.Width)),
                                 max area.Top (min y (area.Bottom-dialog.Height)))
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
    let private shortcutFlags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine
    let shortcutWidth text (font:Font) =
        TextRenderer.MeasureText(text,font,Size.Empty,shortcutFlags).Width + 2*Dpi.scale 6
    let drawShortcut (g:Graphics) text (font:Font) (badge:Rectangle) color =
        TextRenderer.DrawText(g,text,font,badge,color,shortcutFlags ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter)
    let pill (g:Graphics) (bounds:Rectangle) (fill:Color) =
        use shape = SettingsShapes.rounded (RectangleF(float32 bounds.X,float32 bounds.Y,float32 bounds.Width,float32 bounds.Height)) (float32(Dpi.scale 4))
        use brush = new SolidBrush(fill)
        g.FillPath(brush,shape)
    let smallFont() = SettingsUi.font (SettingsUi.smallFamily()) 9.0f FontStyle.Regular
    let monoFont() = SettingsUi.font "Consolas" 9.5f FontStyle.Regular

    let messageFlags = TextFormatFlags.WordBreak ||| TextFormatFlags.NoPrefix
    let messageHeight width (message:string) =
        TextRenderer.MeasureText(message,smallFont(),Size(max 1 width,Int32.MaxValue),messageFlags).Height

    /// Keep both the link and the dismiss button usable when the translation needs a second line.
    let presetLayout (bounds:Rectangle) (preset:LocalizedText) =
        let m = Dpi.scale
        let message = tr (Strings.MouseGestures.presetFilled preset)
        let linkWidth = measure (tr Strings.MouseGestures.startEmpty) (smallFont()) + m 4
        let left = bounds.Left+m 10
        let width = max 1 (bounds.Width-m 40)
        let inlineText = message+"  ·  "
        let inlineWidth = measure inlineText (smallFont())
        if inlineWidth+linkWidth<=width then
            let box = Rectangle(left,bounds.Top,inlineWidth,m 30)
            inlineText,box,Rectangle(box.Right,box.Top,linkWidth,box.Height)
        else
            let box = Rectangle(left,bounds.Top+m 5,width,messageHeight width message)
            message,box,Rectangle(left,box.Bottom,linkWidth,m 24)

/// Child editors handle captured keys before Escape reaches the dialog.
type GestureDialogForm() =
    inherit Form()
    member this.AddConfirmationButtons(row:FlowLayoutPanel,confirm:SettingsActionButton) =
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        cancel.Margin <- Padding(0,0,Dpi.scale 8,0)
        cancel.DialogResult <- DialogResult.Cancel
        confirm.Kind <- SettingsButtonKind.Primary
        confirm.Margin <- Padding.Empty
        row.Controls.Add(confirm)
        row.Controls.Add(cancel)
        this.CancelButton <- cancel
        cancel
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
        let label = Rectangle(textOffset(),0,max 0 (this.Width-textOffset()),this.Height)
        let ink = if contrast then SystemColors.HighlightText elif this.Enabled then p.text else p.disabledText
        GestureUi.text g this.Text this.Font label ink
        if this.Focused && this.ShowFocusCues then ControlPaint.DrawFocusRectangle(g,label,ink,this.BackColor)

module private ScreenGestureSettings =
    let table() = Services.settings.getValue("mouseTriggers") :?> MouseTriggerTable
    let save slot action = Services.settings.setValue("mouseTriggers",box (MouseTriggers.setAction (table()) slot action))

/// Native focusable targets occupy their physical positions on the monitor outline.
type private ScreenGesturePicker(width:int, initial:ScreenGestureSlot option) as this =
    inherit TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding(0,Dpi.scale 16,0,Dpi.scale 38))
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
                                       Margin=Padding(0,Dpi.scale 16,0,Dpi.scale 20))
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

/// The 16 gestures to pick from, each played while the pointer or the keyboard is on it.
type GestureGrid(scope:string option, table:MouseGestureTable, ?elapsedMilliseconds:(unit -> float)) as this =
    inherit Control()
    let changed = Event<string>()
    let now =
        match elapsedMilliseconds with
        | Some read -> read
        | None ->
            let clock = Diagnostics.Stopwatch.StartNew()
            fun () -> clock.Elapsed.TotalMilliseconds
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
    let mutable tile = 48
    let mutable columns = 8
    let gap = 6
    let header = 26
    let tileRect index =
        let column,row = index % columns,index / columns
        Rectangle(Dpi.scale(column*(tile+gap)),Dpi.scale(header+row*(tile+gap)),Dpi.scale tile,Dpi.scale tile)
    let gridSize() =
        let rows = MouseGestures.all.Length / columns
        Size(Dpi.scale(columns*(tile+gap)-gap+4),Dpi.scale(header+rows*(tile+gap)-gap+4))
    let play index =
        if index<>playing then
            playing <- index
            playStart <- now()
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
        this.Size <- gridSize()
        this.AccessibleRole <- AccessibleRole.List
        this.AccessibleName <- tr Strings.MouseGestures.pickOne
        timer.Tick.Add(fun _ -> if playing<0 then timer.Stop() else this.Invalidate())
        this.Disposed.Add(fun _ -> timer.Dispose())
    member _.Changed = changed.Publish
    member _.Selected = selected
    member this.Fit(width,height) =
        let logical pixels = int (float pixels / Dpi.currentFactor())
        columns <- if logical height >= header+4*48+3*gap+4 then 4 else 8
        let rows = MouseGestures.all.Length / columns
        tile <- max 1 (min 76 (min ((logical width-(columns-1)*gap-4)/columns) ((logical height-header-(rows-1)*gap-4)/rows)))
        this.Size <- gridSize()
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
        let contrast = SystemInformation.HighContrast
        let tileFill own =
            if not own then GestureUi.cellFill p
            elif contrast then p.usedGesture
            else Theme.blend 0.16 p.usedGesture (GestureUi.cellFill p)
        let drawTile (rect:RectangleF) fillColor inherited ink =
            use shape = SettingsShapes.rounded rect (min (SettingsShapes.controlRadius()) (rect.Width/6.f))
            use fill = new SolidBrush(fillColor:Color)
            use border = new Pen((if inherited then ink else p.border),1.f)
            if inherited then border.DashStyle <- DashStyle.Dash
            g.FillPath(fill,shape)
            g.DrawPath(border,shape)
        let legend =
            match scope with
            | None -> [true,tr Strings.MouseGestures.used]
            | Some _ -> [true,tr Strings.MouseGestures.thisApp; false,tr Strings.MouseGestures.allApps]
        let mutable right = this.Width-Dpi.scale 4
        for mine,label in List.rev legend do
            let width = GestureUi.measure label small
            GestureUi.text g label small (Rectangle(right-width,0,width+Dpi.scale 4,Dpi.scale 20)) p.muted
            let side = float32(Dpi.scale 13)
            drawTile (RectangleF(float32(right-width-Dpi.scale 19),(float32(Dpi.scale 20)-side)/2.f,side,side))
                     (tileFill mine) (not mine) p.muted
            right <- right-width-Dpi.scale 32
        let frameTime = now()
        let accent = GestureUi.accent p
        MouseGestures.all |> List.iteri(fun index gesture ->
            let bounds = tileRect index
            let isSelected = selected=Some gesture
            let rect = RectangleF(float32 bounds.X,float32 bounds.Y,float32(bounds.Width-1),float32(bounds.Height-1))
            let mine = used gesture |> Option.exists fst
            let inherited = alsoEverywhere gesture
            let active = isSelected || index=hovered || (this.keyed && index=focused)
            let background = tileFill mine
            let ink =
                if contrast then (if mine then SystemColors.HighlightText else SystemColors.WindowText)
                elif not active && (mine || inherited) then Theme.blend 0.64 accent background
                else accent
            drawTile rect background inherited (if contrast && mine then ink else p.muted)
            if active then
                let inset = float32(Dpi.scale 2)
                use outline = SettingsShapes.rounded (RectangleF.Inflate(rect,-inset,-inset)) (SettingsShapes.controlRadius())
                use pen = new Pen((if isSelected || contrast then ink else p.muted),(if isSelected then inset else 1.f))
                g.DrawPath(pen,outline)
            let route = GestureGlyph.route gesture (float32 bounds.Width*0.83f) (float32 bounds.X+float32 bounds.Width/2.0f) (float32 bounds.Y+float32 bounds.Height/2.0f)
            let drawn,press = if index=playing then GestureUi.progress frameTime playStart true else 1.0,0.0
            GestureGlyph.draw g route GestureGlyph.cell (float32(Dpi.currentFactor())) drawn press ink background)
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
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        hovered <- -1
        this.Cursor <- Cursors.Default
        play (if this.keyed then focused else -1)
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
            | Keys.Left -> Some -1 | Keys.Right -> Some 1 | Keys.Up -> Some -columns | Keys.Down -> Some columns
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
        if reference.IsNone then
            this.AccessibleName <- tr Strings.MouseGestures.addSample
            this.AccessibleDescription <- tr Strings.MouseGestures.drawSample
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
        g.Clear(if reference.IsSome && not (isNull this.Parent) then this.Parent.BackColor else ground)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        let accent = GestureUi.accent p
        let border = if closest || drawing then accent elif reference.IsSome then p.border else p.muted
        use frame = new Pen(border,(if closest then float32(Dpi.scale 2) else 1.0f),Alignment=PenAlignment.Inset)
        if reference.IsNone && not drawing then frame.DashStyle <- DashStyle.Dash
        let radius = if reference.IsSome then SettingsShapes.controlRadius() else SettingsShapes.overlayRadius()
        use outline = SettingsShapes.rounded (SettingsShapes.outlineRect this.Width this.Height) radius
        if reference.IsSome then
            use fill = new SolidBrush(ground)
            g.FillPath(fill,outline)
        g.DrawPath(frame,outline)
        if reference.IsSome || points.Count>0 then
            let scale = float32(scale())
            let inkColor = Color.FromArgb(200,accent)
            let at (p:Point) = PointF(float32 p.X,float32 p.Y)
            match reference with
            | Some sample ->
                let route = GestureGlyph.sampleRoute sample (float32 (min this.Width this.Height)) (float32 this.Width/2.0f) (float32 this.Height/2.0f)
                let style = GestureGlyph.freehand
                // Centre the visible ink, including the ring at the start of the sample.
                let start = route.points.[0]
                let ringExtent = 2.7f*scale
                let centre axis =
                    let low = route.points |> Array.minBy axis |> axis
                    let high = route.points |> Array.maxBy axis |> axis
                    (min (low-(style.line*scale)/2.0f) (axis start-ringExtent) + max (high+(style.line*scale)/2.0f) (axis start+ringExtent))/2.0f
                let dx = float32 this.Width/2.0f-centre (fun p -> p.X)
                let dy = float32 this.Height/2.0f-centre (fun p -> p.Y)
                let ink = route.points |> Array.map(fun p -> PointF(p.X+dx,p.Y+dy))
                GestureGlyph.draw g { route with points=ink } style scale 1.0 0.0 inkColor ground
            | None ->
                let origin = at points.[0]
                let path = GestureStroke(origin,scale)
                let vertices = ResizeArray<PointF>()
                vertices.Add origin
                let append _ tip = if tip<>vertices.[vertices.Count-1] then vertices.Add tip
                for i in 1..points.Count-1 do path.add(at points.[i],append)
                path.drawTip(at points.[points.Count-1],append)
                if vertices.Count>=2 then
                    use pen = new Pen(inkColor,2.0f*scale,StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round)
                    g.DrawLines(pen,vertices.ToArray())
                let r = float32(Dpi.scaleF 6.0)
                use fill = new SolidBrush(ground)
                g.FillEllipse(fill,float32 origin.X-r,float32 origin.Y-r,2.0f*r,2.0f*r)
                use ring = new Pen(accent,float32(Dpi.scaleF 1.8))
                g.DrawEllipse(ring,float32 origin.X-r,float32 origin.Y-r,2.0f*r,2.0f*r)
        else
            let hintFont = GestureUi.smallFont()
            let gap = Dpi.scale 4
            let top = (this.Height-this.Font.Height-gap-hintFont.Height)/2
            let flags = TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix
            TextRenderer.DrawText(g,this.AccessibleName,this.Font,Rectangle(0,top,this.Width,this.Font.Height),p.text,flags)
            TextRenderer.DrawText(g,this.AccessibleDescription,hintFont,Rectangle(0,top+this.Font.Height+gap,this.Width,hintFont.Height),p.muted,flags)
        if closest then
            GestureUi.drawCheck g (GestureUi.accentText p) (this.Width-Dpi.scale 7) (Dpi.scale 6)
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

/// The editor collects samples; drawings in the practice dialog are saved only on request.
type FreehandEditor(width:int, existing:GestureBinding list, editing:GestureBinding option) as this =
    inherit TableLayoutPanel(ColumnCount=1,RowCount=4,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let initial = editing |> Option.filter(fun binding -> not binding.samples.IsEmpty)
    let id = initial |> Option.map(fun b -> b.gesture) |> Option.defaultWith(fun () -> "free:"+Guid.NewGuid().ToString("N"))
    let mutable samples = initial |> Option.map(fun b -> b.samples) |> Option.defaultValue []
    let mutable trial : GestureSample option = None
    let similarityPercent distance = int (round (100.0 * max 0.0 (1.0-distance)))
    let tileSide,gap = Dpi.scale 52,Dpi.scale 5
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
    do gallery.Margin <- Padding(0,0,0,Dpi.scale 7)
    let practiceGallery = sampleRow "freehand-practice-samples"
    do practiceGallery.Margin <- Padding(0,0,0,Dpi.scale 8)
    let practiceCount = new Label(Name="freehand-practice-count",AutoSize=true,UseMnemonic=false,Margin=Padding(0,0,0,Dpi.scale 4))
    let canvasSize = Size(width,Dpi.scale 200)
    let pad = new GesturePad(Name="freehand-pad",Size=canvasSize,Margin=Padding(0,Dpi.scale 10,0,0))
    let testPad = new GesturePad(Name="freehand-test-pad",Size=canvasSize,Margin=Padding.Empty,
                                 AccessibleName=tr Strings.MouseGestures.testGestureHeading,AccessibleDescription=tr Strings.MouseGestures.testHint)
    let practiceButton = SettingsUi.button (tr Strings.MouseGestures.testGesture)
    let practice = new GestureDialogForm(Name="freehand-practice",Text=practiceButton.Text,FormBorderStyle=FormBorderStyle.FixedDialog,
                            StartPosition=FormStartPosition.Manual,MinimizeBox=false,MaximizeBox=false,ShowIcon=false,
                            ShowInTaskbar=false,AutoScroll=true,Font=SettingsUi.bodyFont())
    let signButton name sign caption size =
        let help = tr caption
        let button = new SettingsActionButton(Name=name,Text=help,AccessibleName=help,Sign=sign,Cursor=Cursors.Hand,
                                              Size=Size(size,size),Kind=SettingsButtonKind.Subtle)
        button
    let removeRequested = Event<GesturePad>()
    let inside (host:Control) = host.ClientRectangle.Contains(host.PointToClient(Cursor.Position))
    let thumbnail sample editable =
        new GesturePad(sample,Size=Size(tileSide,tileSide),TabStop=editable,AccessibleName=tr (Strings.MouseGestures.recordedSamples 1))
    let candidates = existing |> List.filter(fun b -> b.gesture<>id)
    let savedDirection sample = MouseGestures.read 1.0 (List.ofArray sample)
    let addPreview direction sample =
        let view = thumbnail sample true
        let remove = signButton "freehand-remove-sample" '−' Strings.MouseGestures.removeSample (Dpi.scale 18)
        let inset = Dpi.scale 2
        remove.Location <- Point(tileSide-remove.Width-inset,inset)
        use buttonOutline = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 remove.Width,float32 remove.Height)) (SettingsShapes.controlRadius())
        remove.Region <- new Region(buttonOutline)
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
        let minimum = Services.settings.getValue("freehandSimilarity") :?> int
        MouseGestures.ranked candidates direction sample |> List.tryHead
        |> Option.filter(fun (distance,_) -> MouseGestures.meetsSimilarity minimum distance)
        |> Option.iter(fun (distance,(binding,closest)) ->
            let action = Commands.gestureAction binding
            let help = sprintf "%s · %s · %d%%" (tr Strings.MouseGestures.similarShape) action (similarityPercent distance)
            let badge =
                { new Button() with
                    override button.OnPaint(e) =
                        let palette = SettingsColors.current()
                        e.Graphics.Clear(GestureUi.cellFill palette)
                        TextRenderer.DrawText(e.Graphics,"⚠",button.Font,button.ClientRectangle,palette.warning,
                                              TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPadding)
                        if button.Focused && button.ShowFocusCues then ControlPaint.DrawFocusRectangle(e.Graphics,button.ClientRectangle) }
            badge.Name <- "freehand-record-comparison-warning"
            badge.AccessibleName <- help
            badge.Cursor <- Cursors.Hand
            let side = Dpi.scale 19
            badge.Bounds <- Rectangle(tileSide-side-inset,tileSide-side-inset,side,side)
            let preview() =
                let tile = thumbnail closest false
                tile.Name <- "freehand-record-comparison"
                tile.AccessibleName <- action
                tile :> Control
            let hover = SettingsHover(badge,help,preview=preview)
            badge.Click.Add(fun _ -> hover.Show())
            view.Controls.Add badge)
        gallery.Controls.Add view
        practiceGallery.Controls.Add(thumbnail sample false)
    let arrangeRow (row:Panel) available =
        let total = row.Controls.Count
        let content = max 0 (total*(tileSide+gap)-gap)
        let height = tileSide+(if content>available then SystemInformation.HorizontalScrollBarHeight else 0)
        row.SuspendLayout()
        row.AutoScrollPosition <- Point.Empty
        row.Size <- Size(min available content,height)
        row.AutoScrollMinSize <- Size(content,tileSide)
        for i in 0..total-1 do
            row.Controls.[i].Location <- Point(i*(tileSide+gap),0)
        row.ResumeLayout(true)
    let arrangePreviews() =
        arrangeRow gallery pad.Width
        arrangeRow practiceGallery testPad.Width
    let showSaved direction sample =
        addPreview direction sample
        arrangePreviews()
        for row in [gallery;practiceGallery] do
            row.ScrollControlIntoView(row.Controls.[row.Controls.Count-1])
    let rankingHeading = new Label(Name="freehand-ranking-heading",Text=tr Strings.MouseGestures.candidateRanking,AutoSize=true,
                                   Visible=false,UseMnemonic=false,Tag="muted",Margin=Padding(0,Dpi.scale 12,0,Dpi.scale 4))
    let rankedSamples = new FlowLayoutPanel(Name="freehand-ranked-samples",FlowDirection=FlowDirection.TopDown,WrapContents=false,
                                            AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let status = new Label(Width=width,AutoEllipsis=true,UseMnemonic=false,Name="freehand-status",Margin=Padding(0,Dpi.scale 10,0,0))
    let count = new Label(Name="freehand-count",AutoSize=true,UseMnemonic=false,Anchor=AnchorStyles.Left,
                          Margin=Padding(0,Dpi.scale 6,0,Dpi.scale 4))
    let add = SettingsUi.button (tr Strings.MouseGestures.saveAsSample)
    let feedbackPane = new FlowLayoutPanel(FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,
                                           AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let markClosest closest =
        for row in [gallery;practiceGallery] do
            row.Controls |> Seq.cast<GesturePad> |> Seq.iteri(fun i tile -> tile.Closest <- (closest=Some i))
            closest |> Option.iter(fun i -> row.ScrollControlIntoView(row.Controls.[i]))
    let draft() = { gesture=id; samples=samples; action=GestureCommand "" }
    let recordStatus = new Label(Name="freehand-record-status",AutoSize=true,MaximumSize=Size(width,0),UseMnemonic=false,Margin=Padding.Empty)
    let recordingOverhead() =
        pad.Margin.Vertical+count.GetPreferredSize(Size.Empty).Height+count.Margin.Vertical+
        tileSide+gallery.Margin.Vertical+recordStatus.Font.Height
    let refresh() =
        let saved = not samples.IsEmpty
        count.Text <- tr (if saved then Strings.MouseGestures.recordedSamples samples.Length else Strings.MouseGestures.samplesLabel)
        practiceCount.Text <- count.Text
        count.Visible <- saved
        gallery.Visible <- saved
        practiceButton.Enabled <- saved
        add.Visible <- trial.IsSome
    let mutable practiceMatched = false
    let message testing text =
        if testing then
            while rankedSamples.Controls.Count>0 do rankedSamples.Controls.[0].Dispose()
            rankedSamples.Visible <- false
            rankingHeading.Visible <- false
        let label = if testing then status else recordStatus
        label.Text <- text
        label.Visible <- text<>""
        refresh()
    let recorded testing sample points =
        let minimum = Services.settings.getValue("freehandSimilarity") :?> int
        let direction = MouseGestures.read (Dpi.currentFactor()) points
        let saving = not testing
        if saving then
            if not (List.contains sample samples) then
                samples <- samples @ [sample]
                showSaved direction sample
            pad.Clear()
            testPad.Clear()
        trial <- if saving || List.contains sample samples then None else Some sample
        let bindings = draft()::candidates
        let result,scores = MouseGestures.recognitionDetails minimum bindings (Dpi.currentFactor()) points
        let matched = result=Gesture id
        match scores with
        | (_,(_,closest))::_ when matched && not saving -> markClosest (List.tryFindIndex ((=) closest) samples)
        | _ -> markClosest None
        let feedback =
            match result with
            | Gesture key when key=id -> if saving then "" else tr Strings.MouseGestures.trialMatch
            | Gesture key ->
                match candidates |> List.tryFind(fun b -> b.gesture=key) with
                | Some b -> tr Strings.MouseGestures.trialOther+" · "+Commands.gestureAction b
                | None -> tr Strings.MouseGestures.trialMiss
            | _ -> tr Strings.MouseGestures.trialMiss
        if saving then message false "" else
        let name binding = if binding.gesture=id then tr Strings.MouseGestures.currentGesture else Commands.gestureAction binding
        let winner = match result with Gesture key -> bindings |> List.tryFind(fun b -> b.gesture=key) | _ -> None
        let summary =
            if winner.IsSome then feedback
            else Commands.gestureSummary name minimum result winner scores
        practiceMatched <- matched
        message true summary
        status.Invalidate()
        for (_,closest),caption in Commands.gestureScoreRows (fst >> name) scores do
            let row = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty)
            let text = new Label(Text=caption,AutoSize=true,MaximumSize=Size(testPad.Width-tileSide-3*gap,0),
                                 UseMnemonic=false,Anchor=AnchorStyles.Left,ForeColor=(SettingsColors.current()).text)
            row.Controls.Add(thumbnail closest false)
            row.Controls.Add(text)
            rankedSamples.Controls.Add(row)
        rankedSamples.Visible <- rankedSamples.Controls.Count>0
        rankingHeading.Visible <- rankedSamples.Controls.Count>0
        feedbackPane.Controls.SetChildIndex(status,0)
        feedbackPane.Controls.SetChildIndex(rankingHeading,1)
        feedbackPane.Controls.SetChildIndex(rankedSamples,2)
    do
        this.Name <- "freehand-editor"
        practiceButton.Name <- "freehand-open-practice"
        practiceButton.Kind <- SettingsButtonKind.Subtle
        practiceButton.Margin <- Padding.Empty
        // Reserve the sample row so the first saved drawing leaves the canvas and action picker in place.
        let reserveSpace() =
            this.MinimumSize <- Size(pad.Width,pad.Height+recordingOverhead())
        pad.SizeChanged.Add(fun _ ->
            recordStatus.MaximumSize <- Size(pad.Width,0)
            arrangePreviews()
            reserveSpace())
        this.FontChanged.Add(fun _ -> reserveSpace())
        reserveSpace()
        this.Controls.Add(pad,0,0)
        this.Controls.Add(count,0,1)
        this.Controls.Add(gallery,0,2)
        this.Controls.Add(recordStatus,0,3)
        let body = new TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=Padding(Dpi.scale 12))
        body.Controls.Add(practiceCount,0,0)
        body.Controls.Add(practiceGallery,0,1)
        body.Controls.Add(testPad,0,2)
        body.Controls.Add(feedbackPane,0,3)
        practice.Controls.Add body
        let sizePractice() =
            let area = Screen.FromControl(this.FindForm()).WorkingArea
            let maxClient = area.Size - (practice.Size-practice.ClientSize)
            // Reserve the second thumbnail row before drawing so results do not crowd the canvas.
            let feedbackHeight = Dpi.scale 176 + 2*tileSide + (if candidates.IsEmpty then 0 else tileSide+Dpi.scale 6)
            let preferred = GestureUi.drawingCanvasSize()
            let boardWidth = max 1 (min preferred.Width (maxClient.Width-body.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth))
            let boardHeight = min preferred.Height (max (Dpi.scale 160) (maxClient.Height-feedbackHeight))
            testPad.Size <- Size(boardWidth,boardHeight)
            status.Width <- boardWidth
            arrangeRow practiceGallery boardWidth
            practice.ClientSize <- Size(boardWidth+body.Padding.Horizontal+(if boardHeight+feedbackHeight>maxClient.Height then SystemInformation.VerticalScrollBarWidth else 0),
                                        min maxClient.Height (boardHeight+feedbackHeight))
        let positionPractice() =
            let owner = this.FindForm()
            GestureUi.centerDialog practice owner.Bounds (Screen.FromControl(owner).WorkingArea)
        practice.Load.Add(fun _ -> positionPractice())
        let iconWidth = Dpi.scale 20
        status.Padding <- Padding(iconWidth,0,0,0)
        let fitStatus() = status.Height <- status.Font.Height+Dpi.scale 2
        status.FontChanged.Add(fun _ -> fitStatus())
        fitStatus()
        status.Paint.Add(fun e ->
            let p = SettingsColors.current()
            let color = if practiceMatched then p.success else p.warning
            if practiceMatched then
                GestureUi.drawCheck e.Graphics color (Dpi.scale 12) ((status.Font.Height-Dpi.scale 7)/2)
            else
                let bounds = Rectangle(0,0,iconWidth,status.Font.Height+Dpi.scale 2)
                TextRenderer.DrawText(e.Graphics,"⚠",status.Font,bounds,color,TextFormatFlags.NoPadding ||| TextFormatFlags.VerticalCenter))
        practice.HandleCreated.Add(fun _ -> SettingsUi.apply practice)
        ThemeBinding.watch practice (fun () -> SettingsUi.apply practice)
        feedbackPane.Controls.AddRange [|status :> Control;rankingHeading :> Control;rankedSamples :> Control;add :> Control|]
        add.Margin <- Padding(0,Dpi.scale 10,0,0)
        add.Name <- "freehand-add-sample"
        add.Kind <- SettingsButtonKind.Primary
        let finish testing points =
            match FreehandGesture.sample (Dpi.currentFactor()) points with
            | Some sample -> recorded testing sample points
            | None ->
                trial <- None
                let hint = tr Strings.MouseGestures.validSample
                practiceMatched <- false
                message testing hint
                status.Invalidate()
        let start testing =
            trial <- None
            markClosest None
            message testing ""
        pad.Started.Add(fun () -> start false)
        testPad.Started.Add(fun () -> start true)
        pad.Released.Add(finish false)
        testPad.Released.Add(finish true)
        practiceButton.Click.Add(fun _ ->
            testPad.Clear()
            start true
            sizePractice()
            positionPractice()
            practice.ShowDialog(this.FindForm()) |> ignore
            start true)
        removeRequested.Publish.Add(fun view ->
            let index = gallery.Controls.IndexOf view
            samples <- samples |> List.indexed |> List.choose(fun (i,sample) -> if i=index then None else Some sample)
            view.Dispose()
            practiceGallery.Controls.[index].Dispose()
            arrangePreviews()
            pad.Clear()
            start false)
        add.Click.Add(fun _ ->
            trial |> Option.iter(fun sample ->
                samples <- samples @ [sample]
                showSaved (savedDirection sample) sample
                trial <- None
                markClosest None
                testPad.Clear()
                message true ""))
        samples |> List.iter(fun sample -> addPreview (savedDirection sample) sample)
        arrangePreviews()
        message false ""
    override _.Dispose(disposing) =
        if disposing then
            practice.Dispose()
            practiceButton.Dispose()
        base.Dispose(disposing)
    member _.RecordingOverhead = recordingOverhead()
    member _.RecordingSize with get() = pad.Size and set value = pad.Size <- value
    member _.PracticeButton = practiceButton
    member _.StrokeEnded = pad.Released
    member _.Samples = samples
    member _.GestureId = id

/// Adds a gesture, or, given one of the list, opens filled in with it to change it.
type MouseGestureDialog(scope:string option, table:MouseGestureTable, ?editing:GestureBinding, ?screenSlot:ScreenGestureSlot) as this =
    inherit GestureDialogForm()
    let isEditing = editing.IsSome || screenSlot.IsSome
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
    let keyMode = new GestureModeRadio(Text=tr Strings.MouseGestures.keyPress,Name="gesture-mode-key",AutoSize=true,UseMnemonic=false,Margin=Padding(Dpi.scale 18,0,0,0))
    let triggerLabel = label (tr Strings.MouseGestures.triggerKey) true
    let trigger = new SettingsShortcutInput(Font=SettingsUi.bodyFont(),Name="gesture-trigger-key",AnyKey=true,CaptureTab=true,AccessibleName=triggerLabel.Text,Margin=Padding.Empty)
    let triggerFields = new TableLayoutPanel(ColumnCount=2,RowCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let editingKey = editing |> Option.bind(fun b -> MouseGestures.tryKey b.gesture)
    let screenMode = new GestureModeRadio(Text=tr Strings.MouseGestures.edgeOrCorner,Name="gesture-mode-screen",AutoSize=true,
                                          UseMnemonic=false,Margin=keyMode.Margin,Enabled=scope.IsNone)
    let isScreen() = screenMode.Checked
    let screen = new ScreenGesturePicker(grid.Width,screenSlot)
    let available =
        match scope with
        | None -> own
        | Some _ -> own @ MouseGestures.everywhereInUse table |> List.distinctBy(fun b -> b.gesture)
    let freehand = new FreehandEditor(grid.Width,available,editing)
    let caption = new Label(AutoSize=false,TextAlign=ContentAlignment.MiddleCenter,UseMnemonic=false,Tag="muted",Margin=Padding(0,Dpi.scale 4,0,0))
    /// Sending a shortcut first, as it is what is picked unless changed.
    let kind = GestureUi.actionChoice()
    /// As the palette lists them, the ones used last first, so they are where the palette taught
    /// them to be, related ones side by side.
    let commands,command = GestureUi.commandChoice()
    /// Any key may be sent, Esc or Delete alone among them, as it is not caught desktop-wide, and
    /// several one after another, as Ctrl+K, Ctrl+C.
    let keys = new SettingsShortcutInput(Font=SettingsUi.bodyFont(),Name="gesture-keys",AnyKey=true,Sequential=true)
    let nameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 200)
    let keysRow = new TableLayoutPanel(ColumnCount=2,RowCount=3,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    // Run an external program, script or URI.
    let targetBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programTarget)
    let argsBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programArgs)
    let runNameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let hiddenRow,hiddenToggle = SettingsUi.runHiddenRow()
    let program = SettingsUi.ProgramEditor(targetBox,argsBox,runNameBox)
    let browseBtn = SettingsUi.programPicker isEditing targetBox program
    let runRow = GestureUi.programFields grid.Width targetBox browseBtn runNameBox argsBox hiddenRow program
    let actionArea = new Panel(Margin=Padding(0,Dpi.scale 8,0,0))
    let problem = new Label(AutoSize=false,UseMnemonic=false,Margin=Padding(0,Dpi.scale 8,0,0))
    let add = SettingsUi.button (tr (if isEditing then Strings.Common.save else Strings.MouseGestures.add))
    let loadAction action =
        keys.Sequence <- []
        nameBox.Text <- ""
        command.SelectedIndex <- 0
        program.Load("","","",None)
        hiddenToggle.Checked <- false
        match action with
        | Some(GestureCommand id) ->
            kind.SelectedIndex <- GestureUi.CommandIndex
            commands |> List.tryFindIndex(fun each -> each.id=id) |> Option.iter(fun index -> command.SelectedIndex <- index+1)
        | Some(GestureKeys(codes,name)) ->
            kind.SelectedIndex <- GestureUi.ShortcutIndex
            keys.Sequence <- codes
            nameBox.Text <- name
        | Some(GestureRun(target,args,hidden,name,sources)) ->
            kind.SelectedIndex <- GestureUi.ProgramIndex
            program.Load(target,args,name,sources)
            hiddenToggle.Checked <- hidden
        | None -> kind.SelectedIndex <- -1
    let chosen gesture =
        grid.Select(Some gesture)
        // The tile marks the binding; name the action it would replace beside the direction.
        let words = tr (Strings.MouseGestures.drawn gesture)
        match own |> List.tryFind(fun binding -> binding.gesture=gesture) with
        | Some binding ->
            caption.ForeColor <- (SettingsColors.current()).warning
            caption.Text <- words+"  ·  "+tr (Strings.MouseGestures.replaces (Commands.gestureAction binding))
        | None ->
            caption.ForeColor <- (SettingsColors.current()).text
            caption.Text <- words
        problem.Text <- ""
    let showKind() =
        let idx = kind.SelectedIndex
        keysRow.Visible <- (idx=GestureUi.ShortcutIndex)
        command.Visible <- (idx=GestureUi.CommandIndex)
        runRow.Visible <- (idx=GestureUi.ProgramIndex)
    /// Reserve the tallest form so selecting another action leaves the footer in place.
    let fitAction() =
        let row = keysRow.GetPreferredSize(Size.Empty)
        let run = runRow.GetPreferredSize(Size.Empty)
        actionArea.Size <- Size(max command.Width (max row.Width run.Width),max command.Height (max row.Height run.Height))
    do
        this.Text <- tr (if isEditing then Strings.MouseGestures.editAction else Strings.MouseGestures.addAction)
        this.Font <- SettingsUi.bodyFont()
        this.FormBorderStyle <- FormBorderStyle.FixedDialog
        this.MaximizeBox <- false
        this.MinimizeBox <- false
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        this.StartPosition <- FormStartPosition.CenterParent
        this.AutoSize <- false
        this.AutoSizeMode <- AutoSizeMode.GrowAndShrink
        this.KeyPreview <- true
        let width = grid.Width
        caption.Size <- Size(width,Dpi.scale 22)
        caption.AutoEllipsis <- true
        let lines count = Size(width,TextRenderer.MeasureText("X",this.Font).Height*count+Dpi.scale 4)
        problem.Size <- lines 1
        problem.AutoEllipsis <- true
        let heading = label (tr (Strings.MouseGestures.appliesTo (GestureUi.scopeName scope))) true
        heading.Margin <- Padding.Empty
        modes.Controls.AddRange [|directionMode;freehandMode;keyMode;screenMode|]
        GestureUi.shortcutColumns width triggerFields trigger
        triggerFields.Controls.Add(triggerLabel,0,0)
        triggerFields.Controls.Add(trigger,0,1)
        let actionLabel = label (tr Strings.MouseGestures.action) true
        layout.Paint.Add(fun e ->
            let y = actionLabel.Top-actionLabel.Margin.Top
            use pen = new Pen((SettingsColors.current()).border)
            e.Graphics.DrawLine(pen,kind.Left,y,kind.Right-1,y))
        let triggerArea = new TableLayoutPanel(ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
        for control in [screen :> Control;freehand;grid;triggerFields;caption] do
            triggerArea.Controls.Add(control)
        for control in [heading :> Control;modes;triggerArea;actionLabel;kind;actionArea] do
            layout.Controls.Add(control)
        let keyCaption() =
            own |> List.tryFind(fun binding -> binding.gesture=MouseGestures.keyId trigger.Shortcut)
                |> Option.map(fun binding -> tr (Strings.MouseGestures.replaces (Commands.gestureAction binding)))
                |> Option.defaultValue ""
        let syncMode() =
            let free = freehandMode.Checked
            // Measure the replacement picker only after the previous one is hidden.
            layout.SuspendLayout()
            triggerArea.SuspendLayout()
            let onScreen = isScreen()
            screen.Visible <- onScreen
            freehand.Visible <- not onScreen && free
            grid.Visible <- not onScreen && directionMode.Checked
            triggerFields.Visible <- not onScreen && keyMode.Checked
            caption.Visible <- not onScreen && not free
            if keyMode.Checked then
                caption.Text <- keyCaption()
                caption.ForeColor <- (SettingsColors.current()).warning
            elif directionMode.Checked then
                match grid.Selected with Some id -> chosen id | None -> caption.Text <- ""
            problem.Text <- ""
            triggerArea.ResumeLayout(true)
            layout.ResumeLayout(true)
        problem.Name <- "gesture-problem"
        freehand.StrokeEnded.Add(fun _ -> problem.Text <- "")
        screenMode.CheckedChanged.Add(fun _ -> syncMode())
        freehandMode.CheckedChanged.Add(fun _ -> syncMode())
        keyMode.CheckedChanged.Add(fun _ -> syncMode())
        directionMode.CheckedChanged.Add(fun _ -> syncMode())
        trigger.Changed.Add(fun _ -> caption.Text <- keyCaption(); problem.Text <- "")
        if screenSlot.IsSome then screenMode.Checked <- true
        elif editingKey.IsSome then
            trigger.Shortcut <- editingKey.Value
            keyMode.Checked <- true
        elif editing |> Option.exists(fun b -> not b.samples.IsEmpty) then freehandMode.Checked <- true
        else directionMode.Checked <- true
        syncMode()
        kind.Margin <- Padding.Empty
        // As wide as the dialog, so the choices and the commands' names show in full.
        kind.Width <- width
        command.Width <- width
        GestureUi.shortcutFields width keysRow keys nameBox nameInput
            (label (tr Strings.MouseGestures.shortcutSequence) true) (label (tr Strings.MouseGestures.name) true)
        nameBox.Text <- ""
        command.Location <- Point.Empty
        keysRow.Location <- Point.Empty
        runRow.Location <- Point.Empty
        actionArea.Controls.Add(command)
        actionArea.Controls.Add(keysRow)
        actionArea.Controls.Add(runRow)
        targetBox.TextChanged.Add(fun _ -> problem.Text <- "")
        let buttons = new FlowLayoutPanel(FlowDirection=FlowDirection.RightToLeft,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding(0,Dpi.scale 14,0,0))
        add.Name <- "add-gesture-confirm"
        let cancel = this.AddConfirmationButtons(buttons,add)
        problem.Anchor <- AnchorStyles.Left
        problem.Margin <- Padding(0,0,Dpi.scale 8,0)
        buttons.Controls.Add(problem)
        let practice = freehand.PracticeButton
        buttons.Controls.Add(practice)
        let fitFooter() =
            practice.Visible <- freehandMode.Checked
            problem.Width <- max 0 (kind.Width-add.Width-cancel.Width-cancel.Margin.Horizontal-problem.Margin.Horizontal-(if freehandMode.Checked then practice.Width else 0))
        freehandMode.CheckedChanged.Add(fun _ -> fitFooter())
        kind.SizeChanged.Add(fun _ -> fitFooter())
        practice.SizeChanged.Add(fun _ -> fitFooter())
        cancel.SizeChanged.Add(fun _ -> fitFooter())
        add.SizeChanged.Add(fun _ -> fitFooter())
        fitFooter()
        let pagePadding = layout.Padding
        let body = new Panel(Dock=DockStyle.Fill)
        // Leave the right margin on the viewport so a vertical scrollbar can use it.
        layout.Padding <- Padding(pagePadding.Left,pagePadding.Top,0,pagePadding.Bottom)
        layout.Dock <- DockStyle.Top
        body.Controls.Add(layout)
        let fitScroll() =
            let overflow = layout.Height>body.Height
            if body.AutoScroll<>overflow then body.AutoScroll <- overflow
        layout.SizeChanged.Add(fun _ -> fitScroll())
        body.SizeChanged.Add(fun _ -> fitScroll())
        let footer = new Panel(Dock=DockStyle.Bottom,Padding=Padding(pagePadding.Left,Dpi.scale 8,pagePadding.Right,pagePadding.Bottom))
        footer.Controls.Add(buttons)
        grid.Anchor <- AnchorStyles.Top
        caption.Anchor <- AnchorStyles.Top
        this.Controls.Add(body)
        this.Controls.Add(footer)
        showKind()
        kind.SelectedIndexChanged.Add(fun _ -> showKind(); problem.Text <- "")
        command.SelectedIndexChanged.Add(fun _ -> problem.Text <- "")
        keys.Changed.Add(fun _ -> problem.Text <- "")
        grid.Changed.Add chosen
        add.Click.Add(fun _ ->
            let fail (text:LocalizedText) = problem.ForeColor <- (SettingsColors.current()).error; problem.Text <- tr text
            let free = freehandMode.Checked
            let samples = if free then freehand.Samples else []
            let selected =
                if keyMode.Checked then (if trigger.Shortcut=0 then None else Some(MouseGestures.keyId trigger.Shortcut))
                elif free then (if samples.IsEmpty then None else Some freehand.GestureId)
                else grid.Selected
            let commit action =
                if isScreen() then
                    let slot = screen.Slot.Value
                    let existing = MouseTriggers.action (ScreenGestureSettings.table()) slot
                    let confirmed =
                        match existing with
                        | Some old when not (MouseGestures.sameAction old action) && Some slot<>screenSlot ->
                            let message = tr (Strings.MouseGestures.confirmReplacement (Commands.gestureActionText old) (Commands.gestureActionText action))
                            use dialog = new SettingsAlertDialog(AlertKind.Warning,tr Strings.MouseGestures.replaceAction,message,true,tr Strings.MouseGestures.replaceAction)
                            dialog.ShowDialog(this)=DialogResult.OK
                        | _ -> true
                    if confirmed then
                        screenResult <- Some(slot,Some action)
                        this.DialogResult <- DialogResult.OK
                else
                    result <- Some { samples=samples; gesture=selected.Value; action=action }
                    this.DialogResult <- DialogResult.OK
            if isScreen() && screen.Slot.IsNone then fail Strings.MouseGestures.pickScreenPosition
            elif not (isScreen()) && selected.IsNone then fail (if keyMode.Checked then Strings.MouseGestures.needTriggerKey elif free then Strings.MouseGestures.validSample else Strings.MouseGestures.needGesture)
            elif kind.SelectedIndex=GestureUi.CommandIndex then
                if command.SelectedIndex<=0 then fail Strings.MouseGestures.needCommand
                else commit (GestureCommand commands.[command.SelectedIndex-1].id)
            elif kind.SelectedIndex=GestureUi.ProgramIndex then
                let target = targetBox.Text.Trim()
                if String.IsNullOrWhiteSpace target then fail Strings.MouseGestures.needTarget
                else commit (GestureRun(target,argsBox.Text.Trim(),hiddenToggle.Checked,runNameBox.Text.Trim(),Some program.Sources))
            elif kind.SelectedIndex < 0 then fail Strings.MouseGestures.chooseAction
            elif keys.Shortcut=0 then fail Strings.MouseGestures.needKeys
            else commit (GestureKeys(keys.Sequence,nameBox.Text.Trim())))
        let actionFields() =
            kind.SelectedIndex,command.SelectedIndex,keys.Sequence,nameBox.Text,targetBox.Text,argsBox.Text,hiddenToggle.Checked,runNameBox.Text
        let mutable loadedFields = actionFields()
        let loadScreen enteringMode =
            let action = screen.Slot |> Option.bind(MouseTriggers.action (ScreenGestureSettings.table()))
            let keepDraft = isEditing || (not enteringMode && actionFields()<>loadedFields)
            if not keepDraft then
                loadAction action
                loadedFields <- actionFields()
            add.Text <- tr (if isEditing || action.IsSome then Strings.Common.save else Strings.MouseGestures.add)
            match action with
            | Some existing when keepDraft && screen.Slot<>screenSlot ->
                problem.ForeColor <- (SettingsColors.current()).warning
                problem.Text <- tr (Strings.MouseGestures.replaces (Commands.gestureActionText existing))
            | _ -> problem.Text <- ""
        // Each picker keeps its unfinished action when the user switches trigger types.
        let rememberAction() =
            let actionKind,cmd,shortcut,name,target,args,hidden,runName = actionFields()
            let sources = program.Sources
            fun () ->
                kind.SelectedIndex <- actionKind
                command.SelectedIndex <- cmd
                keys.Sequence <- shortcut
                nameBox.Text <- name
                program.Load(target,args,runName,Some sources)
                hiddenToggle.Checked <- hidden
        let mutable restoreGesture = ignore
        let mutable restoreScreen : (unit -> unit) option = None
        screenMode.CheckedChanged.Add(fun _ ->
            if screenMode.Checked then
                if not isEditing then restoreGesture <- rememberAction()
                match restoreScreen with
                | Some restore -> restore(); loadScreen false
                | None -> loadScreen true
            else
                if not isEditing then restoreScreen <- Some(rememberAction())
                add.Text <- tr (if isEditing then Strings.Common.save else Strings.MouseGestures.add)
                if not isEditing then restoreGesture()
                fitFooter())
        screen.Changed.Add(fun () -> if isScreen() then loadScreen false)
        screenSlot |> Option.iter(fun slot ->
            loadAction (MouseTriggers.action (ScreenGestureSettings.table()) slot)
            loadScreen true)
        editing |> Option.iter(fun binding ->
            if binding.samples.IsEmpty && editingKey.IsNone then chosen binding.gesture
            loadAction (Some binding.action))
        fitAction()
        let fitDialog() =
            SettingsUi.apply this
            fitAction()
        let sizeGestureDialog() =
            if this.Visible then
                let owner = this.Owner
                let area = Screen.FromControl(if isNull owner then this :> Form else owner).WorkingArea
                let anchor = if isNull owner then area else owner.Bounds
                let chrome = this.Size-this.ClientSize
                let preferred = GestureUi.drawingCanvasSize()
                let maxClient = area.Size-chrome
                let fieldWidth = min preferred.Width (max 1 (maxClient.Width-pagePadding.Horizontal))
                this.SuspendLayout()
                layout.MaximumSize <- Size(pagePadding.Left+fieldWidth,0)
                kind.Width <- fieldWidth
                command.Width <- fieldWidth
                for fields in [keysRow;runRow;triggerFields] do
                    fields.MaximumSize <- Size(fieldWidth,0)
                    fields.MinimumSize <- Size(fieldWidth,0)
                fitAction()
                let footer = buttons.Parent
                footer.Height <- footer.Padding.Vertical+buttons.GetPreferredSize(Size.Empty).Height
                // Measure the same recording layout for Add and Edit, including when the direction grid is shown.
                let rowHeight (c:Control) = c.Height+c.Margin.Vertical
                let otherHeight = layout.Padding.Vertical + rowHeight heading + rowHeight modes +
                                  freehand.RecordingOverhead + freehand.Margin.Vertical +
                                  rowHeight actionLabel + rowHeight kind + rowHeight actionArea + footer.Height + SystemInformation.HorizontalScrollBarHeight
                let boardHeight = min preferred.Height (max (Dpi.scale 120) (maxClient.Height-otherHeight))
                freehand.RecordingSize <- Size(fieldWidth,boardHeight)
                // Reserve the tallest picker even when only the single trigger-key field is visible.
                let screenHeight = screen.GetPreferredSize(Size(fieldWidth,0)).Height + screen.Margin.Vertical
                let triggerHeight = max freehand.MinimumSize.Height screenHeight
                triggerArea.MinimumSize <- Size(fieldWidth,triggerHeight)
                let sectionHeight = triggerHeight-caption.Height-caption.Margin.Vertical
                grid.Fit(fieldWidth,sectionHeight-Dpi.scale 4)
                let above = max 0 ((sectionHeight-grid.Height)/2)
                grid.Margin <- Padding(0,above,0,0)
                this.ClientSize <- Size(fieldWidth+pagePadding.Horizontal,min maxClient.Height (boardHeight+otherHeight+triggerHeight-freehand.MinimumSize.Height))
                this.ResumeLayout(true)
                GestureUi.centerDialog this anchor area
        fitDialog()
        this.Load.Add(fun _ -> fitDialog())
        this.VisibleChanged.Add(fun _ -> sizeGestureDialog())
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
    let programIconWidth = function GestureRun _ -> m 16+m 6 | _ -> 0
    let hiddenWidth = function GestureRun(_,_,true,_,_) -> m 22 | _ -> 0
    let kind = function
        | GestureKeys _ -> GestureUi.ShortcutIndex,Strings.MouseGestures.keysKind
        | GestureCommand _ -> GestureUi.CommandIndex,Strings.MouseGestures.commandKind
        | GestureRun _ -> GestureUi.ProgramIndex,Strings.MouseGestures.runKind
    let kindName action = tr (snd (kind action))
    let kindRect (row:Rectangle) left = Rectangle(row.Left+left,row.Top+(row.Height-m 24)/2,m 28,m 24)
    let hiddenMark (row:Rectangle) action =
        if hiddenWidth action=0 then Rectangle.Empty
        else Rectangle((deleteRect row).Left-m 6-m 16,row.Y+(row.Height-m 16)/2,m 16,m 16)
    let drawCell (g:Graphics) (p:SettingsPalette) (row:Rectangle) enlarged =
        use rule = new Pen(p.border)
        let side = m (if enlarged then 48 else 40)
        let cell = Rectangle(row.X+m 28-side/2,row.Y+(row.Height-side)/2,side,side)
        use cellShape = SettingsShapes.rounded (RectangleF(float32 cell.X,float32 cell.Y,float32(cell.Width-1),float32(cell.Height-1))) (SettingsShapes.controlRadius())
        use cellFill = new SolidBrush(GestureUi.cellFill p)
        g.FillPath(cellFill,cellShape)
        g.DrawPath(rule,cellShape)
        cell

    let drawAction drawProgramIcon (g:Graphics) (p:SettingsPalette) (row:Rectangle) (actionLeft,doesLeft) execRight action =
        let body = SettingsUi.bodyFont()
        let tag = kindRect row actionLeft
        let index = fst (kind action)
        let tagFill,tagText = GestureUi.actionColors p index
        GestureUi.pill g tag tagFill
        let side = m 18
        GestureUi.drawActionGlyph index g (Rectangle(tag.X+(tag.Width-side)/2,tag.Y+(tag.Height-side)/2,side,side)) tagText
        let mutable x = row.X+doesLeft
        let mark = hiddenMark row action
        if not mark.IsEmpty then
            let point x y = PointF(float32 mark.X+float32 mark.Width*x,float32 mark.Y+float32 mark.Height*y)
            use pen = new Pen(p.muted,float32(Dpi.scaleF 1.4),StartCap=LineCap.Round,EndCap=LineCap.Round)
            let left,right = point 0.05f 0.5f,point 0.95f 0.5f
            g.DrawBezier(pen,left,point 0.33f 0.08f,point 0.67f 0.08f,right)
            g.DrawBezier(pen,right,point 0.67f 0.92f,point 0.33f 0.92f,left)
            g.DrawLine(pen,point 0.10f 0.10f,point 0.90f 0.90f)
        let keys,name = GestureUi.rowText action
        match keys with
        | None -> ()
        | Some keyText ->
            let mono = GestureUi.monoFont()
            let key = Rectangle(x,row.Y+(row.Height-m 22)/2,GestureUi.shortcutWidth keyText mono,m 22)
            use keyShape = SettingsShapes.rounded (RectangleF(float32 key.X,float32 key.Y,float32(key.Width-1),float32(key.Height-1))) (float32(m 4))
            use keyPen = new Pen(p.muted)
            g.DrawPath(keyPen,keyShape)
            GestureUi.drawShortcut g keyText mono key p.text
            x <- key.Right+(if name="" then 0 else m 8)
        let iconWidth = programIconWidth action
        match action with
        | GestureRun(target,_,_,_,_) when execRight-hiddenWidth action-x>=iconWidth ->
            let side = m 16
            drawProgramIcon g (Rectangle(x,row.Y+(row.Height-side)/2,side,side)) target
            x <- x+iconWidth
        | _ -> ()
        let available = max 0 (execRight-hiddenWidth action-x)
        let nameWidth = min (GestureUi.measure name body) available
        GestureUi.text g name body (Rectangle(x,row.Y,available,row.Height)) p.text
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
    let drawProgramIcon = SettingsUi.programIconRenderer this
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
        this.AccessibleName <- caption+"  →  "+GestureTableRow.kindName action+" · "+GestureUi.rowActionName action
        if GestureTableRow.hiddenWidth action>0 then this.AccessibleDescription <- tr Strings.MouseGestures.runHidden
        this.Cursor <- Cursors.Hand
    member _.Slot = slot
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
        let mark = GestureTableRow.hiddenMark this.ClientRectangle action
        let kind = GestureTableRow.kindRect this.ClientRectangle (fst (columns()))
        if cell.Contains(e.Location) then hover.Show(caption,cell)
        elif kind.Contains(e.Location) then hover.Show(GestureTableRow.kindName action,kind)
        elif mark.Contains(e.Location) then hover.Show(tr Strings.MouseGestures.runHidden,mark)
        else hover.Hide()
    override this.OnPaint(e) =
        let g = e.Graphics
        let p = SettingsColors.current()
        let row = this.ClientRectangle
        let background = if pointed || remove.Visible then p.hover elif isNull this.Parent then p.background else this.Parent.BackColor
        g.Clear(background)
        g.SmoothingMode <- SmoothingMode.AntiAlias
        GestureTableRow.drawScreenGlyph g p (GestureTableRow.drawCell g p row false) slot
        GestureTableRow.drawAction drawProgramIcon g p row (columns()) ((GestureTableRow.deleteRect row).Left-Dpi.scale 6) action |> ignore
        use rule = new Pen(p.border)
        g.DrawLine(rule,row.Left,row.Bottom-1,row.Right,row.Bottom-1)
        if this.Focused && this.ShowFocusCues then ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(row,-1,-1),p.text,background)

/// The gestures, for everything or for one app picked on the left, with its own switch: each
/// gesture played as a picture, what it does, and a mark where it takes the place of the one
/// every app has. Drawn on its own, as the list and the table share rows of their own height.
type MouseGestureEditor() as this =
    inherit Panel()
    let drawProgramIcon = SettingsUi.programIconRenderer this
    let mutable scope : string option = None
    /// Said once under an app's gestures, after it joined the list with its preset.
    let notices = Collections.Generic.Dictionary<string,LocalizedText>(StringComparer.OrdinalIgnoreCase)
    let clock = Diagnostics.Stopwatch.StartNew()
    let timer = new Timer(Interval=16)
    let mutable plays : (float * float) array = [||]
    let mutable hoverItem = -1
    let mutable selectedRow = 0
    // One tab stop for the owner-drawn list. Arrow keys move within it.
    let bindingList =
        { new Control(Name="gesture-bindings",TabStop=true,AccessibleRole=AccessibleRole.List,
                      AccessibleName=tr Strings.MouseGestures.gesture) with
            override heading.OnPaint(e) =
                let p = SettingsColors.current()
                GestureUi.text e.Graphics (tr Strings.MouseGestures.gesture) (GestureUi.smallFont()) heading.ClientRectangle p.muted }
    let mutable hoverRow = -1
    let mutable hoverPart = ""
    let hover = SettingsPartHover(this)
    let icons = Collections.Generic.Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase)
    let addApp = SettingsUi.button ("+ "+tr Strings.MouseGestures.addApp)
    let addGesture = SettingsUi.button ("+ "+tr Strings.MouseGestures.addAction)
    let hintToggle = SettingsBindings.settingToggle "showGestureHint"
    let trailToggle = SettingsBindings.settingToggle "showGestureTrail"
    let resetEverywhere = new SettingsResetButton(tr Strings.MouseGestures.resetEverywhere,Name="reset-gestures")
    let resetApp = new SettingsResetButton(tr Strings.MouseGestures.resetApp,Name="reset-app-gestures")
    let dismissNotice = new SettingsActionButton(Name="dismiss-gesture-preset",Text="×",AccessibleName=tr Strings.TabMenu.close,
                                                Kind=SettingsButtonKind.Subtle,Cursor=Cursors.Hand)
    let menu = new GroupingApplicationMenu()
    /// Screen bindings remain available while drawn gestures are off.
    let mutable active = Services.settings.getValue("enableMouseGestures") :?> bool
    let table() = MouseGestureRules.table()
    let apps() = (table()).apps
    let entries() = None :: (apps() |> List.map(fun app -> Some app.path))
    let app() = scope |> Option.bind(MouseGestures.appFor (table()))
    let readOrder() = Services.settings.getValue("globalGestureOrder") :?> string list
    let mutable globalBindings = (table()).everywhere
    let mutable bindingPositions : int array = [||]
    let bindings() =
        match scope with
        | None -> globalBindings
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
    let updateBindings current update =
        match scope with
        | None -> { current with everywhere=update current.everywhere }
        | Some path -> MouseGestures.updateApp current path (fun app -> { app with bindings=update app.bindings })
    let saveBindings update = save (updateBindings (table()) update)
    let removeBinding (binding:GestureBinding) =
        scope |> Option.iter(fun path -> notices.Remove path |> ignore)
        saveBindings (fun rows -> MouseGestures.unbind rows binding.gesture)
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
    let bindingRect index = rowRect bindingPositions.[index]
    let toggleRect (item:Rectangle) = Rectangle(item.Right-m 48,item.Top+(item.Height-m 20)/2,m 40,m 20)
    /// Taking an app off the list, over its gestures beside their reset: away from the app's
    /// switch, where a press meant for the switch took the app away.
    let removeAppRect() = Rectangle(resetApp.Left-m 28,resetApp.Top+(resetApp.Height-m 24)/2,m 24,m 24)
    /// Where each row's mark of a gesture that takes the place of everything's was last drawn,
    /// after the row's name.
    let mutable overrideMarks : Rectangle array = [||]
    let screenRows = ResizeArray<ScreenGestureRow>()
    let rowsShown() = max 1 ((bindings()).Length + (if scope.IsNone then screenRows.Count else 0))
    let mutable tableMessage : (string * Rectangle) option = None
    let mutable presetNotice : (Rectangle * string * Rectangle * Rectangle) option = None
    /// Measure once per layout, not on every frame of a gesture replay.
    let layoutActions empty =
        let left = tableLeft()
        let width = max 1 (this.Width-left-m 16)
        let enabled = isOn scope
        let top = if empty then rowsTop() else rowsTop()+rowsShown()*rowHeight()+m 8
        tableMessage <-
            if enabled && not empty then None else
            let text =
                if empty then GestureUi.emptyMessage scope.IsSome enabled (not (MouseGestures.everywhereInUse (table())).IsEmpty)
                elif scope.IsNone then Strings.MouseGestures.everywhereOff
                else Strings.MouseGestures.offIn (GestureUi.scopeName scope)
                |> tr
            let height = max (if empty then rowHeight() else m 24) (GestureUi.messageHeight width text+m 6)
            Some(text,Rectangle(left+m 8,top,width,height))
        let buttonTop = match tableMessage with Some(_,bounds) -> bounds.Bottom+m 8 | None -> top
        addGesture.Location <- Point(this.Width-addGesture.Width,buttonTop)
        presetNotice <-
            match scope with
            | Some path when notices.ContainsKey path ->
                let area = Rectangle(left,addGesture.Bottom+m 8,this.Width-left,0)
                let text,box,link = GestureUi.presetLayout area notices.[path]
                Some(Rectangle(area.X,area.Y,area.Width,link.Bottom-area.Y),text,box,link)
            | _ -> None
        dismissNotice.Visible <- presetNotice.IsSome
        presetNotice |> Option.iter(fun (notice,_,_,_) ->
            let side = m 22
            dismissNotice.Bounds <- Rectangle(notice.Right-side-m 4,notice.Top+(notice.Height-side)/2,side,side))
    /// Where the Action and Does columns start in a row: close together while the widest row needs
    /// the room, spread out by the width it leaves over, so the rows do not crowd to the left.
    /// Measured over every app's rows, so the columns stay put when another app is picked, and
    /// once between layouts: a row's picture plays at many frames a second.
    let mutable widestRow = -1
    let mutable sampleCountWidth = 0
    let mutable keyWidth = 0
    let countText count = "×"+string count
    let columns() =
        if widestRow<0 then
            let body = SettingsUi.bodyFont()
            let mono = GestureUi.monoFont()
            let current = table()
            let rows = (current.everywhere |> List.map(fun binding -> binding,false)) @ (current.apps |> List.collect(fun app -> app.bindings |> List.map(fun binding -> binding,true)))
            let actionWidth action =
                let keys,name = GestureUi.rowText action
                let key = keys |> Option.map(fun text -> GestureUi.shortcutWidth text mono+(if name="" then 0 else m 8)) |> Option.defaultValue 0
                key+GestureUi.measure name body+GestureTableRow.programIconWidth action+GestureTableRow.hiddenWidth action
            keyWidth <- rows |> List.choose(fun (binding,_) -> MouseGestures.tryKey binding.gesture)
                             |> List.fold(fun widest code -> max widest (GestureUi.shortcutWidth (SettingsShortcut.text code) mono+m 4)) 0
            let maxSamples = rows |> List.fold (fun count (binding,_) -> max count binding.samples.Length) 0
            sampleCountWidth <- if maxSamples>1 then GestureUi.measure (countText maxSamples) (GestureUi.smallFont()) else 0
            let screenWidth = screenRows |> Seq.fold (fun widest row -> max widest (actionWidth row.Action)) 0
            widestRow <-
                rows |> List.fold (fun widest (binding,inApp) ->
                    let mark = if inApp && (MouseGestures.overrides current binding).IsSome then m 24 else 0
                    max widest (actionWidth binding.action+mark)) screenWidth
        let widest = widestRow
        let extra = max sampleCountWidth (keyWidth-m 54)
        let details = m 62+max (m 40) (GestureUi.measure (tr Strings.MouseGestures.action) (GestureUi.smallFont())+m 12)+extra
        let spare = max 0 (this.Width-tableLeft()-details-widest-m 36-m 24)
        m 62+extra+min (m 50) (spare/3),details+min (m 120) (spare*2/3)
    let contentBottom() =
        let list = (itemRect (List.length (entries()))).Top+m 8+addApp.Height
        let rows = match presetNotice with Some(bounds,_,_,_) -> bounds.Bottom | None -> addGesture.Bottom
        max list rows
    /// The height the page has room for, so the footer sits at the bottom of a page taller than the
    /// table; on a shorter one it follows the table and the page scrolls.
    let mutable fill = 0
    let instructions = [Strings.MouseGestures.legend;Strings.MouseGestures.targetWindow;Strings.MouseGestures.holdToDrag]
    let toggleOffset() = m 12+instructions.Length*m 22+m 10
    let footerBlock() = toggleOffset()+hintToggle.Height+m 6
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
        plays <- Array.create (List.length (bindings())) (Double.PositiveInfinity,0.0)
        timer.Stop()
    let describeSelection (current:GestureBinding list) =
        bindingList.AccessibleDescription <-
            current |> List.tryItem selectedRow |> Option.map(fun binding ->
                let trigger =
                    match MouseGestures.tryKey binding.gesture with
                    | Some key -> SettingsShortcut.text key
                    | None when binding.samples.IsEmpty -> tr (Strings.MouseGestures.drawn binding.gesture)
                    | _ -> tr Strings.MouseGestures.freehand
                trigger+"  →  "+GestureTableRow.kindName binding.action+" · "+GestureUi.rowActionName binding.action) |> Option.defaultValue ""
    let relayout() =
        widestRow <- -1
        if scope.IsSome && (app()).IsNone then scope <- None
        let positions = readOrder() |> List.indexed |> List.map(fun (i,id) -> id,i) |> Map.ofList
        let position id = positions |> Map.tryFind id |> Option.defaultValue Int32.MaxValue
        globalBindings <- (table()).everywhere |> List.sortBy(fun b -> position b.gesture)
        let current = bindings()
        bindingPositions <- current |> List.mapi(fun i b -> if scope.IsSome then i else position b.gesture) |> Array.ofList
        if plays.Length<>current.Length then settle()
        let offset = current.Length
        selectedRow <- max 0 (min selectedRow (offset-1))
        bindingList.Bounds <- Rectangle(tableLeft()+m 8,0,m 60,rowsTop()-1)
        bindingList.Enabled <- active && offset>0
        describeSelection current
        screenRows |> Seq.iter(fun button ->
            let index = position (MouseTriggers.slotId button.Slot)
            button.Visible <- scope.IsNone && index<Int32.MaxValue
            if scope.IsNone && index<Int32.MaxValue then button.Bounds <- rowRect index
            button.Invalidate())
        let count = List.length (entries())
        addApp.Location <- Point(0,(itemRect count).Top+m 8)
        addApp.Width <- listWidth()
        let reset = if scope.IsNone then resetEverywhere else resetApp
        resetEverywhere.Visible <- scope.IsNone
        resetApp.Visible <- scope.IsSome
        reset.Location <- Point(this.Width-reset.Width-m 2,(rowsTop()-reset.Height)/2)
        reset.Offered <- (current |> List.sortBy(fun b -> b.gesture))<>(defaults() |> List.sortBy(fun b -> b.gesture))
        layoutActions (current.IsEmpty && (scope.IsSome || screenRows.Count=0))
        let footer = footerTop()
        let body = SettingsUi.bodyFont()
        let hintCaptionWidth = GestureUi.measure (tr Strings.Settings.gestureHint.caption) body
        hintToggle.Location <- Point(0,footer+toggleOffset())
        trailToggle.Location <- Point(hintToggle.Right+m 6+hintCaptionWidth+m 24,hintToggle.Top)
        let height = footer+footerBlock()
        if this.Height<>height then this.Height <- height
        this.Invalidate()
    let select (next:string option) =
        if next<>scope then
            scope <- next
            selectedRow <- 0
            hoverRow <- -1
            settle()
            relayout()
    let openGesture editing slot =
        use dialog = new MouseGestureDialog(scope,table(),?editing=editing,?screenSlot=slot)
        if dialog.ShowDialog(this.FindForm())=DialogResult.OK then
            let current,screens,order = table(),ScreenGestureSettings.table(),readOrder()
            let oldId = match editing with Some old -> Some old.gesture | None -> Option.map MouseTriggers.slotId slot
            let commit id gestures triggers =
                let nextOrder =
                    match oldId with
                    | Some old when scope.IsNone && old<>id ->
                        order |> List.filter ((<>) id) |> List.map(fun key -> if key=old then id else key)
                    | _ -> order
                Services.settings.saveGestureActions(gestures,triggers,nextOrder)
            let removeSlot() = match slot with Some old -> MouseTriggers.setAction screens old None | None -> screens
            match dialog.ScreenResult,dialog.Result with
            | Some(position,action),_ ->
                let gestures = match editing with Some old -> updateBindings current (fun rows -> MouseGestures.unbind rows old.gesture) | None -> current
                commit (MouseTriggers.slotId position) gestures (MouseTriggers.setAction (removeSlot()) position action)
                select None
            | _,Some binding ->
                scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                let gestures = updateBindings current (fun rows ->
                    match editing with
                    | Some old -> MouseGestures.rebind rows old.gesture binding
                    | None -> MouseGestures.bind rows binding)
                commit binding.gesture gestures (removeSlot())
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
                button.Click.Add(fun _ -> openGesture None (Some slot))
                screenRows.Add button
                this.Controls.Add button
            | None -> ()
        this.ResumeLayout(false)
        relayout()
    do
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.Selectable ||| ControlStyles.ResizeRedraw,true)
        this.TabStop <- true
        this.Name <- "mouse-gesture-editor"
        this.Controls.Add(bindingList)
        bindingList.GotFocus.Add(fun _ -> this.RevealSelectedBinding(); this.Invalidate())
        bindingList.LostFocus.Add(fun _ -> this.Invalidate())
        this.AccessibleRole <- AccessibleRole.List
        this.AccessibleName <- tr Strings.MouseGestures.scopes
        this.AccessibleDescription <- instructions |> List.map tr |> String.concat Environment.NewLine
        this.Margin <- Padding(0,m 8,0,m 8)
        hintToggle.Name <- "gesture-hint"
        hintToggle.AccessibleName <- tr Strings.Settings.gestureHint.caption
        trailToggle.Name <- "gesture-trail"
        trailToggle.AccessibleName <- tr Strings.Settings.gestureTrail.caption
        addApp.Name <- "add-gesture-app"
        addGesture.Name <- "add-gesture"
        for control in [addApp :> Control; addGesture :> Control; hintToggle :> Control; trailToggle :> Control; resetEverywhere :> Control; resetApp :> Control] do
            this.Controls.Add(control)
        this.Controls.Add dismissNotice
        dismissNotice.Click.Add(fun _ ->
            scope |> Option.iter(fun path -> notices.Remove path |> ignore)
            relayout())
        menu.Owner <- this
        this.HandleCreated.Add(fun _ -> menu.Scan())
        timer.Tick.Add(fun _ ->
            let now = clock.Elapsed.TotalMilliseconds
            let running = plays |> Array.exists(fun (start,duration) -> now>=start && now-start<GestureGlyph.press+duration)
            if not running then timer.Stop()
            this.Invalidate(Rectangle(tableLeft(),rowsTop(),m 56,rowsShown()*rowHeight())))
        resetEverywhere.Click.Add(fun _ -> save { table() with everywhere=MouseGestures.defaults })
        resetApp.Click.Add(fun _ ->
            scope |> Option.iter(fun path -> notices.Remove path |> ignore)
            saveBindings (fun _ -> defaults()))
        addGesture.Click.Add(fun _ -> openGesture None None)
        addApp.Click.Add(fun _ ->
            menu.OpenFresh(addApp.RectangleToScreen(addApp.ClientRectangle),apps() |> List.map(fun app -> app.path)))
        menu.Picked.Add(fun path ->
            if (MouseGestures.appFor (table()) path).IsNone then
                let preset = MouseGesturePresets.forApp path
                preset |> Option.iter(fun (name,_) -> notices.[path] <- name)
                save (MouseGestures.addApp (table()) path (preset |> Option.map snd |> Option.defaultValue []))
            let listed = MouseGestures.appFor (table()) path |> Option.map(fun app -> app.path)
            select listed)
        SettingsBindings.follow this "mouseGestures" (fun _ -> relayout())
        SettingsBindings.follow this "globalGestureOrder" (fun _ -> relayout())
        syncScreenRows()
        SettingsBindings.follow this "mouseTriggers" (fun _ -> syncScreenRows())
        let applyActive() =
            if not active then select None
            for control in [addApp :> Control; hintToggle :> Control; trailToggle :> Control; resetEverywhere :> Control; resetApp :> Control] do
                control.Enabled <- active
            this.TabStop <- active
            bindingList.Enabled <- active && not (bindings()).IsEmpty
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
        current |> List.iteri(fun index binding ->
            let row = bindingRect index
            let focused = bindingList.Focused && index=selectedRow
            if index=hoverRow || focused then
                use fill = new SolidBrush(if focused then p.selection else p.hover)
                g.FillRectangle(fill,row)
            match MouseGestures.tryKey binding.gesture with
            | Some code ->
                let text = SettingsShortcut.text code
                let mono = GestureUi.monoFont()
                let badge = Rectangle(row.X+m 8,row.Y+(row.Height-m 22)/2,GestureUi.shortcutWidth text mono,m 22)
                GestureUi.pill g badge p.surface
                GestureUi.drawShortcut g text mono badge p.text
            | None ->
                let cell = GestureTableRow.drawCell g p row (index=hoverRow && hoverPart="cell")
                let route = GestureGlyph.bindingRoute binding (float32 cell.Width) (float32 cell.X+float32 cell.Width/2.0f) (float32 cell.Y+float32 cell.Height/2.0f)
                let start,duration = if index<plays.Length then plays.[index] else Double.PositiveInfinity,0.0
                let drawn,press = if duration>0.0 && GestureUi.animate() then GestureGlyph.replayFrame (now-start) duration else 1.0,0.0
                let style = if binding.samples.IsEmpty then GestureGlyph.cell else GestureGlyph.freehand
                GestureGlyph.draw g route style (float32(Dpi.currentFactor())) drawn press accent (GestureUi.cellFill p)
            if binding.samples.Length>1 then
                GestureUi.text g (countText binding.samples.Length) small (Rectangle(row.X+m 54,row.Y,sampleCountWidth,row.Height)) p.muted
            let overridden = if scope.IsSome then MouseGestures.overrides (table()) binding else None
            let execRight = (GestureTableRow.deleteRect row).Left-m 6-(if overridden.IsSome then m 24 else 0)
            let nameEnd = GestureTableRow.drawAction drawProgramIcon g p row (actionLeft,doesLeft) execRight binding.action
            let overrideRect = overridden |> Option.map(fun _ -> Rectangle(nameEnd+m 8,row.Y+(row.Height-m 16)/2,m 16,m 16))
            if index<overrideMarks.Length then overrideMarks.[index] <- defaultArg overrideRect Rectangle.Empty
            // Two cards, the front one filled: this app's gesture laid over everything's.
            overrideRect |> Option.iter(fun r ->
                let color = p.usedGesture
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
        if bindingList.Focused && not current.IsEmpty then
            let bounds = Rectangle.Inflate(bindingRect selectedRow,-1,-1)
            ControlPaint.DrawFocusRectangle(g,bounds,p.text,background)
        tableMessage |> Option.iter(fun (message,bounds) ->
            TextRenderer.DrawText(g,message,small,bounds,p.muted,GestureUi.messageFlags ||| TextFormatFlags.VerticalCenter)
            if empty then g.DrawLine(rule,left,bounds.Bottom-1,this.Width,bounds.Bottom-1))
        match presetNotice with
        | Some(bounds,said,box,linkBounds) ->
            GestureUi.pill g bounds (Color.FromArgb(36,accent))
            TextRenderer.DrawText(g,said,small,box,GestureUi.accentText p,GestureUi.messageFlags ||| TextFormatFlags.VerticalCenter)
            let link = tr Strings.MouseGestures.startEmpty
            let linkFont = SettingsUi.font (SettingsUi.smallFamily()) 9.0f (if hoverPart="blank" then FontStyle.Underline else FontStyle.Regular)
            GestureUi.text g link linkFont linkBounds (GestureUi.accentText p)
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
        instructions |> List.iteri(fun index instruction ->
            let bounds = Rectangle(m 40,legend+index*m 22,max 0 (this.Width-m 40),m 20)
            GestureUi.text g (tr instruction) small bounds p.muted)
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
            match [0..rows-1] |> List.tryFind(fun index -> (bindingRect index).Contains(point)) with
            | Some index ->
                let row = bindingRect index
                let part =
                    if (GestureTableRow.deleteRect row).Contains(point) then "delete"
                    elif (GestureTableRow.kindRect row (fst (columns()))).Contains(point) then "kind"
                    elif (GestureTableRow.hiddenMark row (bindings()).[index].action).Contains(point) then "hidden"
                    elif Rectangle(row.X+m 8,row.Y+(row.Height-m 40)/2,m 40,m 40).Contains(point) && (MouseGestures.tryKey (bindings()).[index].gesture).IsNone then "cell"
                    elif scope.IsSome && index<overrideMarks.Length && not overrideMarks.[index].IsEmpty && Rectangle.Inflate(overrideMarks.[index],m 4,m 4).Contains(point) && (MouseGestures.overrides (table()) (bindings()).[index]).IsSome then "override"
                    else "row"
                -1,index,part
            | None -> -1,-1,(if presetNotice |> Option.exists(fun (_,_,_,link) -> link.Contains(point)) then "blank" else "")
    override this.OnMouseMove(e) =
        base.OnMouseMove(e)
        let item,row,part = if active then this.hit e.Location else -1,-1,""
        if item<>hoverItem || row<>hoverRow || part<>hoverPart then
            // A gesture plays while the pointer is on its picture, not anywhere on its row.
            let was = if hoverPart="cell" then hoverRow else -1
            let playing = if part="cell" then row else -1
            if playing<>was then
                let now = clock.Elapsed.TotalMilliseconds
                if was>=0 && was<plays.Length then plays.[was] <- Double.PositiveInfinity,0.0
                if playing>=0 && playing<plays.Length then
                    plays.[playing] <- now,GestureGlyph.replayDuration (bindings()).[playing]
                    if GestureUi.animate() then timer.Start()
            hoverItem <- item
            hoverRow <- row
            hoverPart <- part
            this.Cursor <- if part="toggle" || part="remove" || part="delete" || part="blank" || part="item" || part="row" || part="cell" || part="kind" || part="hidden" then Cursors.Hand else Cursors.Default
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
                | "kind" -> Some(GestureTableRow.kindName (bindings()).[row].action,GestureTableRow.kindRect (bindingRect row) (fst (columns())))
                | "hidden" -> Some(tr Strings.MouseGestures.runHidden,GestureTableRow.hiddenMark (bindingRect row) (bindings()).[row].action)
                | "override" ->
                    let binding = (bindings()).[row]
                    MouseGestures.overrides (table()) binding |> Option.map(fun other ->
                        tr (Strings.MouseGestures.overridesEverywhere (match MouseGestures.tryKey binding.gesture with Some code -> SettingsShortcut.text code | None when binding.samples.IsEmpty -> MouseGestures.arrows binding.gesture | _ -> tr Strings.MouseGestures.freehand) (Commands.gestureAction other)),overrideMarks.[row])
                | _ -> None
            match tip with
            | Some(text,bounds) -> hover.Show(text,bounds)
            | None -> hover.Hide()
    override this.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        if hoverRow>=0 && hoverRow<plays.Length then plays.[hoverRow] <- Double.PositiveInfinity,0.0
        hoverItem <- -1
        hoverRow <- -1
        hoverPart <- ""
        this.Cursor <- Cursors.Default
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
                removeBinding (bindings()).[row]
            | "blank" ->
                scope |> Option.iter(fun path -> notices.Remove path |> ignore)
                saveBindings (fun _ -> [])
            // Anywhere else on a row opens it, filled in, to change it.
            | "row" | "cell" | "kind" | "override" | "hidden" -> this.Edit row
            | _ -> ()
    /// The row's gesture in the dialog that adds one, filled in; saved where it was in the list.
    member this.Edit(row:int) =
        bindings() |> List.tryItem row |> Option.iter(fun binding -> openGesture (Some binding) None)
    member private this.RevealSelectedBinding() =
        let rec reveal (control:Control) =
            match control with
            | null -> ()
            | :? SettingsPage as page -> page.reveal(this,bindingRect selectedRow)
            | parent -> reveal parent.Parent
        if selectedRow<bindingPositions.Length then reveal this.Parent
    override this.ProcessCmdKey(msg,key) =
        let screen = screenRows |> Seq.tryFind(fun row -> row.Focused)
        if not bindingList.Focused && screen.IsNone then base.ProcessCmdKey(&msg,key) else
        let current = bindings()
        match key with
        | Keys.Up | Keys.Down | Keys.Home | Keys.End ->
            let rows =
                [ if bindingList.Enabled then
                      for i,pos in Array.indexed bindingPositions do yield pos,Choice1Of2 i
                  for row in screenRows do
                      if row.Visible then yield (row.Top-rowsTop())/rowHeight(),Choice2Of2 row ]
                |> List.sortBy fst |> List.map snd
            let here = match screen with Some row -> Choice2Of2 row | None -> Choice1Of2 selectedRow
            match rows |> List.tryFindIndex ((=) here) with
            | None -> base.ProcessCmdKey(&msg,key)
            | Some index ->
                let last = rows.Length-1
                let next = match key with Keys.Home -> 0 | Keys.End -> last | Keys.Up -> max 0 (index-1) | _ -> min last (index+1)
                match rows.[next] with
                | Choice2Of2 row -> row.Focus() |> ignore
                | Choice1Of2 i ->
                    selectedRow <- i
                    describeSelection current
                    bindingList.Focus() |> ignore
                    this.Invalidate()
                    this.RevealSelectedBinding()
                true
        | Keys.Enter when bindingList.Focused -> this.Edit selectedRow; true
        | Keys.Delete when screen.IsSome -> ScreenGestureSettings.save screen.Value.Slot None; true
        | Keys.Delete ->
            current |> List.tryItem selectedRow |> Option.iter removeBinding
            if (bindings()).IsEmpty then addGesture.Focus() |> ignore
            else this.RevealSelectedBinding()
            true
        | _ -> base.ProcessCmdKey(&msg,key)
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
    let kind = GestureUi.actionChoice()
    let commands,command = GestureUi.commandChoice()
    let keys = new SettingsShortcutInput(Font=SettingsUi.bodyFont(),AnyKey=true,Sequential=true)
    let nameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let nameInput = new SettingsTextInput(nameBox,Width=Dpi.scale 180)
    let keysRow = new TableLayoutPanel(ColumnCount=2,RowCount=3,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty)
    let targetBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programTarget)
    let argsBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.programArgs)
    let runNameBox = new TextBox(Font=SettingsUi.bodyFont(),AccessibleName=tr Strings.MouseGestures.name)
    let hiddenRow,hiddenToggle = SettingsUi.runHiddenRow()
    let program = SettingsUi.ProgramEditor(targetBox,argsBox,runNameBox)
    let browseBtn = SettingsUi.programPicker initial.IsSome targetBox program
    let runRow = GestureUi.programFields width targetBox browseBtn runNameBox argsBox hiddenRow program
    let actionArea = new Panel(Margin=Padding(0,Dpi.scale 8,0,0))
    let problem = new Label(AutoSize=false,UseMnemonic=false,Margin=Padding(0,Dpi.scale 8,0,0))
    let save = SettingsUi.button (tr Strings.Common.save)
    let clear = SettingsUi.button (tr Strings.MouseGestures.removeAction)
    let showKind() =
        let idx = kind.SelectedIndex
        keysRow.Visible <- (idx=GestureUi.ShortcutIndex)
        command.Visible <- (idx=GestureUi.CommandIndex)
        runRow.Visible <- (idx=GestureUi.ProgramIndex)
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
        kind.Margin <- Padding.Empty
        kind.Width <- width
        command.Width <- width
        GestureUi.shortcutFields width keysRow keys nameBox nameInput
            (label (tr Strings.MouseGestures.shortcutSequence)) (label (tr Strings.MouseGestures.name))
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
        this.AddConfirmationButtons(buttons,save) |> ignore
        clear.Margin <- Padding(0,0,Dpi.scale 8,0)
        clear.Kind <- SettingsButtonKind.Subtle
        if initial.IsSome then buttons.Controls.Add(clear)
        layout.Controls.Add(buttons)
        this.Controls.Add(layout)
        kind.SelectedIndexChanged.Add(fun _ -> showKind(); problem.Text <- "")
        command.SelectedIndexChanged.Add(fun _ -> problem.Text <- "")
        keys.Changed.Add(fun _ -> problem.Text <- "")
        targetBox.TextChanged.Add(fun _ -> problem.Text <- "")
        clear.Click.Add(fun _ -> result <- None; this.DialogResult <- DialogResult.OK)
        save.Click.Add(fun _ ->
            let fail (text:LocalizedText) = problem.ForeColor <- (SettingsColors.current()).error; problem.Text <- tr text
            if kind.SelectedIndex=GestureUi.CommandIndex then
                if command.SelectedIndex<=0 then fail Strings.MouseGestures.needCommand
                else result <- Some(GestureCommand commands.[command.SelectedIndex-1].id); this.DialogResult <- DialogResult.OK
            elif kind.SelectedIndex=GestureUi.ProgramIndex then
                let target = targetBox.Text.Trim()
                if String.IsNullOrWhiteSpace target then fail Strings.MouseGestures.needTarget
                else result <- Some(GestureRun(target,argsBox.Text.Trim(),hiddenToggle.Checked,runNameBox.Text.Trim(),Some program.Sources)); this.DialogResult <- DialogResult.OK
            elif kind.SelectedIndex < 0 then fail Strings.MouseGestures.chooseAction
            elif keys.Shortcut=0 then fail Strings.MouseGestures.needKeys
            else result <- Some(GestureKeys(keys.Sequence,nameBox.Text.Trim())); this.DialogResult <- DialogResult.OK)
        initial |> Option.iter(fun action ->
            match action with
            | GestureCommand id ->
                kind.SelectedIndex <- GestureUi.CommandIndex
                commands |> List.tryFindIndex(fun each -> each.id=id) |> Option.iter(fun index -> command.SelectedIndex <- index+1)
            | GestureKeys(codes,name) ->
                kind.SelectedIndex <- GestureUi.ShortcutIndex
                keys.Sequence <- codes
                nameBox.Text <- name
            | GestureRun(target,args,hidden,name,sources) ->
                kind.SelectedIndex <- GestureUi.ProgramIndex
                program.Load(target,args,name,sources)
                hiddenToggle.Checked <- hidden)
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
        let similarity = SettingsBindings.number "freehandSimilarity"
        let similarityRow = SettingsUi.settingRowControl card "freehandSimilarity" similarity
        let syncSimilarity _ =
            similarityRow.Collapsed <- not (MouseGestureRules.hasSavedFreehand())
            similarityRow.Enabled <- MouseGestureRules.freehandActive()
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
