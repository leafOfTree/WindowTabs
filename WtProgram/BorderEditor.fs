namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// Native radio selection, keyboard navigation and accessibility with a drawn
/// check mark so the selected color stays clear on both light and dark swatches.
type private BorderSwatch(ink:Color,name:string,theme:SettingsPalette) =
    inherit RadioButton(AccessibleName=name,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,
                        BackColor=theme.surface,UseVisualStyleBackColor=false)
    override this.OnPaint(e) =
        let g = e.Graphics
        let px n = float32 (Dpi.scale n)
        let side = float32 (min this.ClientSize.Width this.ClientSize.Height)
        let rect = RectangleF((float32 this.ClientSize.Width-side)/2.0f,(float32 this.ClientSize.Height-side)/2.0f,side,side)
        let inset n = RectangleF.Inflate(rect,-px n,-px n)
        g.Clear(theme.surface)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use brush = new SolidBrush(ink)
        g.FillEllipse(brush,inset 5)
        use edge = new Pen(Color.FromArgb(90,theme.text),1.0f)
        g.DrawEllipse(edge,inset 5)
        if this.Checked || this.Focused || this.ClientRectangle.Contains(this.PointToClient(Cursor.Position)) then
            use ring = new Pen((if this.Focused then theme.accent else theme.text),px (if this.Checked then 2 else 1))
            g.DrawEllipse(ring,inset 2)
        if this.Checked then
            let cx,cy = rect.X+side/2.0f,rect.Y+side/2.0f
            use mark = new Pen((if Theme.darkBar ink then Color.White else Color.Black),px 2)
            mark.LineJoin <- Drawing2D.LineJoin.Round
            g.DrawLines(mark,[|PointF(cx-px 5,cy);PointF(cx-px 1,cy+px 4);PointF(cx+px 5,cy-px 4)|])

/// A modeless editor on the group's thread. The small sample and the window
/// use the same drawing routine. Esc restores all three values in one update.
type BorderEditorWindow(initialWidth:int,initialRadius:int,initialColor:int option,ink:int option -> Color,
                        hint:string,apply:int*int*int option -> unit) =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                 TopMost=true,KeyPreview=true,AutoScaleMode=AutoScaleMode.None,Text=tr Strings.TabMenu.groupBorder)
    let palette = SettingsColors.current()
    let px = Dpi.scale
    let slider caption maximum current =
        new TrackBar(AccessibleName=tr caption,Minimum=0,Maximum=maximum,Value=current,SmallChange=1,
                     LargeChange=4,AutoSize=false,TickStyle=TickStyle.None,BackColor=palette.surface)
    let thickness = slider Strings.TabMenu.borderThickness GroupBorder.widthLimit initialWidth
    let rounding = slider Strings.TabMenu.borderRounding GroupBorder.radiusLimit initialRadius
    let mutable ended = false
    let original = initialWidth,initialRadius,initialColor
    let mutable last = original
    let mutable selected = initialColor
    let values() = thickness.Value,rounding.Value,selected
    let change shape =
        if shape<>last then
            last <- shape
            apply shape
    let finish keep =
        if not ended then
            ended <- true
            change (if keep then values() else original)

    member val Area = Rectangle.Empty with get,set
    member _.Thickness = thickness
    member _.Rounding = rounding

    member this.Finish keep =
        if not ended then
            finish keep
            this.Close()

    override this.ProcessCmdKey(msg:byref<Message>,keys:Keys) =
        match keys with
        | Keys.Enter -> this.Finish true; true
        | Keys.Escape -> this.Finish false; true
        | _ -> base.ProcessCmdKey(&msg,keys)

    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW
        cp.ClassStyle <- cp.ClassStyle ||| SystemCorners.shadowClassStyle()
        cp

    override this.OnLoad(e) =
        this.DoubleBuffered <- true
        this.BackColor <- palette.surface
        this.ForeColor <- palette.text
        this.Font <- SystemFonts.MessageBoxFont
        this.ClientSize <- Size(px 350,px 414)
        let place (c:Control) x y w h =
            c.SetBounds(px x,px y,px w,px h)
            this.Controls.Add(c)
        let row (bar:TrackBar) y zero =
            let name = new Label(Text=bar.AccessibleName,TextAlign=ContentAlignment.MiddleLeft)
            let value = new Label(ForeColor=palette.accentText,TextAlign=ContentAlignment.MiddleRight)
            let update() =
                value.Text <- tr (if bar.Value=0 then zero else Strings.TabMenu.borderPixels bar.Value)
                this.Invalidate()
            place name 18 y 204 22
            place value 228 y 104 22
            place bar 9 (y+24) 332 30
            bar.ValueChanged.Add(fun _ -> update())
            update()
        row thickness 124 Strings.TabMenu.borderOff
        row rounding 187 Strings.TabMenu.borderSquare
        let colorTitle = new Label(Text=tr Strings.TabMenu.borderPalette,TextAlign=ContentAlignment.MiddleLeft)
        place colorTitle 18 246 112 22
        let auto = new RadioButton(Text=tr Strings.TabMenu.borderAuto,AccessibleName=tr Strings.TabMenu.borderAuto,
                                   AutoSize=true,ForeColor=palette.text)
        let bind (button:RadioButton) index =
            button.Checked <- (selected=index)
            button.CheckedChanged.Add(fun _ ->
                if button.Checked then
                    selected <- index
                    this.Invalidate())
        this.Controls.Add(auto)
        auto.Location <- Point(px 332-auto.PreferredSize.Width,px 257-auto.PreferredSize.Height/2)
        bind auto None
        let tips = new ToolTip()
        this.Disposed.Add(fun _ -> tips.Dispose())
        GroupBorder.colors |> List.choose(fun (label,index) -> index |> Option.map(fun i -> tr label,i))
        |> List.iteri(fun pos (label,i) ->
            let swatch = new BorderSwatch(ink (Some i),label,palette)
            place swatch (14+(pos%9)*36) (272+(pos/9)*36) 34 34
            bind swatch (Some i)
            tips.SetToolTip(swatch,label))
        let button label x bg fg action =
            let button = new Button(Text=tr label,BackColor=bg,ForeColor=fg,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false)
            button.FlatAppearance.BorderSize <- 0
            button.Click.Add(fun _ -> action())
            place button x 364 148 32
        button Strings.TabMenu.borderReset 18 palette.selection palette.text (fun () ->
            thickness.Value <- GroupBorder.defaultWidth
            rounding.Value <- GroupBorder.defaultRadius
            auto.Checked <- true)
        button Strings.TabMenu.borderDone 184 palette.accent palette.onAccent (fun () -> this.Finish true)
        SystemCorners.keep this (fun () -> palette.border) |> ignore
        let area = if this.Area.IsEmpty then Screen.FromPoint(Cursor.Position).WorkingArea else this.Area
        let work = Screen.FromRectangle(area).WorkingArea
        this.Location <- Point(area.Left+(area.Width-this.Width)/2 |> min (work.Right-this.Width) |> max work.Left,
                               area.Top+(area.Height-this.Height)/2 |> min (work.Bottom-this.Height) |> max work.Top)
        this.Deactivate.Add(fun _ -> this.Finish true)
        base.OnLoad(e)

    override this.OnShown(e) =
        base.OnShown(e)
        this.Activate()
        thickness.Focus() |> ignore

    override this.OnFormClosed(e) =
        finish true
        base.OnFormClosed(e)

    override this.OnPaint(e) =
        base.OnPaint(e)
        // Windows coalesces paints during a drag. Only send the latest values
        // to the full-size overlay, and flush the last value even on close.
        if not ended then change (values())
        let g = e.Graphics
        if not SystemCorners.supported.Value then
            use pen = new Pen(palette.border)
            g.DrawRectangle(pen,0,0,this.ClientSize.Width-1,this.ClientSize.Height-1)
        let size = Size(px 314,px 92)
        let state = g.Save()
        g.TranslateTransform(float32 (px 18),float32 (px 18))
        GroupBorder.paint g size (if SystemInformation.HighContrast then SystemColors.Highlight else ink selected) thickness.Value rounding.Value
        g.Restore(state)
        let caption =
            match selected with
            | _ when thickness.Value=0 -> tr Strings.TabMenu.borderOff
            | Some i when hint=tr Strings.TabMenu.borderSample -> tr Strings.Settings.tabColorNames.[i]
            | _ -> hint
        TextRenderer.DrawText(g,caption,this.Font,Rectangle(px 54,px 44,px 242,px 40),palette.text,
                              TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.WordBreak)

module BorderEditor =
    let show (group:WindowGroup) (area:Rectangle) =
        let hint =
            if group.alwaysOnTop then Strings.TabMenu.borderPinned
            elif not group.groupBordersEnabled then Strings.TabMenu.borderDisabled
            elif group.windows.count<2 then Strings.TabMenu.borderSingle
            else Strings.TabMenu.borderSample
        let window = new BorderEditorWindow(group.groupBorderWidth,group.groupBorderRadius,group.groupBorderColor,group.borderInk,tr hint,
                                            (fun (width,radius,color) -> group.run(SetGroupBorder(width,radius,color))),Area=area)
        let subscription = group.exited.Subscribe(fun () -> window.Finish true)
        window.Disposed.Add(fun _ -> subscription.Dispose())
        window.Show()
