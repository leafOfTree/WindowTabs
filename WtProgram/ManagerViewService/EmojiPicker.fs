namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// Leave ordinary typing, selection and caret painting to EDIT. Only colour
/// emoji require a buffered paint pass.
type EmojiInput() =
    inherit TextBox()
    let images = Collections.Generic.Dictionary<string,Bitmap option>()
    let mutable spans = []
    let paintStyles = ControlStyles.UserPaint ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.OptimizedDoubleBuffer

    override this.OnTextChanged(e) =
        let wasBuffered = not spans.IsEmpty
        let text = this.Text
        spans <-
            EmojiChoice.matches text
            |> Seq.map(fun m -> m.Index,m.Value)
            |> List.ofSeq
        let buffered = not spans.IsEmpty
        if buffered<>wasBuffered then this.SetStyle(paintStyles,buffered)
        base.OnTextChanged(e)
        if buffered || wasBuffered then this.Invalidate()

    member private _.ClearImages() =
        for image in images.Values do image |> Option.iter(fun bitmap -> bitmap.Dispose())
        images.Clear()

    override this.OnPaint(e) =
        let g = e.Graphics
        g.Clear(this.BackColor)
        let text = this.Text
        let selection = this.SelectionStart
        let count = this.SelectionLength
        let flags = TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.PreserveGraphicsClipping
        let measure value = TextRenderer.MeasureText((value:string),this.Font,Size.Empty,flags).Width
        let x index = this.GetPositionFromCharIndex(index).X
        // Use EDIT's insertion positions, including the real caret at the end.
        // Painting must never move the caret or restart its blink.
        let rightEdge start finish =
            if finish<text.Length then x finish else
            match SettingsCaret.position this with
            | Some point when count=0 && selection=finish && point.X>x start -> point.X
            | _ -> x start + measure (text.Substring(start))
        let drawText start finish =
            if finish>start then
                let origin = this.GetPositionFromCharIndex(start)
                let value = text.Substring(start,finish-start)
                let draw color = TextRenderer.DrawText(g,value,this.Font,origin,color,flags)
                let state = g.Save()
                g.IntersectClip(Rectangle(origin.X,0,max 0 (rightEdge start finish-origin.X),this.ClientSize.Height))
                draw this.ForeColor
                if this.Focused && count>0 && selection<finish && selection+count>start then
                    let left = x (max start selection)
                    let right = rightEdge start (min finish (selection+count))
                    g.IntersectClip(Rectangle(left,0,max 0 (right-left),this.ClientSize.Height))
                    g.FillRectangle(SystemBrushes.Highlight,this.ClientRectangle)
                    draw SystemColors.HighlightText
                g.Restore(state)
        let mutable next = 0
        for start,value in spans do
            let finish = start+value.Length
            let left = x start
            let right = rightEdge start finish
            if left<this.ClientSize.Width && right>0 then
                if not (images.ContainsKey value) then
                    if images.Count>=128 then this.ClearImages()
                    images.[value] <- GroupIconFile.load (EmojiChoice.prefix+value) |> Option.bind(fun icon ->
                        use icon = icon
                        if GroupIconFile.isGlyph icon then None else Some(GroupIconFile.menuBitmap (Dpi.scale 26) icon))
                match images.[value] with
                | None -> ()
                | Some image ->
                    drawText next start
                    let width = right-left
                    let side = min (max 1 (width-Dpi.scale 2)) this.ClientSize.Height
                    if this.Focused && count>0 && selection<finish && selection+count>start then
                        g.FillRectangle(SystemBrushes.Highlight,left,0,width,this.ClientSize.Height)
                    g.DrawImage(image,Rectangle(left+(width-side)/2,(this.ClientSize.Height-side)/2,side,side))
                    next <- finish
        drawText next text.Length

    override this.Dispose(disposing) =
        if disposing then this.ClearImages()
        base.Dispose(disposing)

    override this.WndProc(m:Message byref) =
        base.WndProc(&m)
        if not spans.IsEmpty then
            match m.Msg with
            | WindowMessages.WM_LBUTTONDOWN | WindowMessages.WM_LBUTTONUP | EditControlMessages.EM_SETSEL
            | WindowMessages.WM_SETFOCUS | WindowMessages.WM_KILLFOCUS | WindowMessages.WM_KEYDOWN -> this.Invalidate()
            | WindowMessages.WM_MOUSEMOVE when this.Capture -> this.Invalidate()
            | _ -> ()

module private EmojiEditColors =
    [<Runtime.InteropServices.DllImport("gdi32.dll")>]
    extern int SetBkColor(IntPtr dc,int color)
    [<Runtime.InteropServices.DllImport("gdi32.dll")>]
    extern int SetTextColor(IntPtr dc,int color)
    [<Runtime.InteropServices.DllImport("gdi32.dll")>]
    extern int SetDCBrushColor(IntPtr dc,int color)

/// UserPaint bypasses WinForms' normal EDIT brush. Native input still asks
/// its parent for a background before the buffered frame is ready.
type private EmojiInputFrame(input:EmojiInput) =
    inherit SettingsTextInput(input)
    override this.WndProc(m:Message byref) =
        if m.Msg=WindowMessages.WM_CTLCOLOREDIT && input.IsHandleCreated && m.LParam=input.Handle then
            let background = ColorTranslator.ToWin32(input.BackColor)
            EmojiEditColors.SetBkColor(m.WParam,background) |> ignore
            EmojiEditColors.SetTextColor(m.WParam,ColorTranslator.ToWin32(input.ForeColor)) |> ignore
            EmojiEditColors.SetDCBrushColor(m.WParam,background) |> ignore
            m.Result <- WinGdiApi.GetStockObject(18) // DC_BRUSH
        else base.WndProc(&m)

module private EmojiPickerUi =
    let private scale = Dpi.scale

    // Retain the home page and a bounded set of recently visited viewports.
    // Only managed bytes cross UI threads.
    let private sheets = Collections.Generic.Dictionary<int * int * string,Threading.Tasks.Task<byte[]>>()
    let private recent = Collections.Generic.Queue<int * int * string>()
    let private loadSheet side (ink:Color) (labels:string[]) =
        let home = labels=EmojiChoice.favorites
        let key = side,ink.ToArgb(),String.concat "|" labels
        lock sheets (fun () ->
            match sheets.TryGetValue key with
            | true,task when not task.IsFaulted -> task
            | _ ->
                let task = Threading.Tasks.Task.Run<byte[]>(fun () ->
                    use sheet = Bemo.Win32.Forms.EmojiBitmap.RenderGrid(labels,10,side,ink)
                    use stream = new IO.MemoryStream()
                    sheet.Save(stream,Imaging.ImageFormat.Png)
                    stream.ToArray())
                if not home then
                    recent.Enqueue key
                    if recent.Count>8 then sheets.Remove(recent.Dequeue()) |> ignore
                sheets.[key] <- task
                task)

    let private replaceImage (tile:Button) image =
        let old = tile.Image
        tile.Image <- image
        if not (isNull old) then old.Dispose()

    let private showSheet (grid:TableLayoutPanel) side (bytes:byte[]) =
        use stream = new IO.MemoryStream(bytes)
        use sheet = new Bitmap(stream)
        for tile in grid.Controls |> Seq.cast<Button> do
            if tile.AccessibleName<>"" then
                let pos = grid.GetCellPosition(tile)
                let bounds = Rectangle(pos.Column*side,pos.Row*side,side,side)
                tile.Text <- ""
                replaceImage tile (sheet.Clone(bounds,sheet.PixelFormat))

    let private onComplete (grid:Control) (task:Threading.Tasks.Task<'a>) action =
        let complete() =
            if not grid.IsDisposed then action task
        if task.IsCompleted then
            if task.IsFaulted then task.Exception |> ignore
            complete()
        else
            task.ContinueWith(fun (finished:Threading.Tasks.Task<'a>) ->
                if finished.IsFaulted then finished.Exception |> ignore
                if grid.IsHandleCreated then
                    try grid.BeginInvoke(Action complete) |> ignore
                    with :? InvalidOperationException -> ()) |> ignore

    let private onReady grid task action =
        onComplete grid task (fun finished ->
            if finished.Status=Threading.Tasks.TaskStatus.RanToCompletion then action finished.Result)

    let populateGrid (grid:TableLayoutPanel) cell (input:EmojiInput) apply =
        let mutable selected = ""
        let showSelected value =
            if selected<>value then
                selected <- value
                grid.Invalidate(true)
        let selectEmoji value =
            apply value
            showSelected value
        let side = min (cell-scale 6) (scale 30)
        let sheet = loadSheet side (SettingsColors.current()).text EmojiChoice.favorites
        let ready = sheet.Status=Threading.Tasks.TaskStatus.RanToCompletion
        grid.SuspendLayout()
        EmojiChoice.favorites |> Array.iteri(fun i emoji ->
            let tile = new Button(Tag="nav",AccessibleName=emoji,Dock=DockStyle.Fill,Margin=Padding(scale 1),FlatStyle=FlatStyle.Flat)
            tile.FlatAppearance.BorderSize <- 0
            tile.SizeChanged.Add(fun _ ->
                let previous = tile.Region
                use path = SettingsShapes.rounded (RectangleF(0.f,0.f,float32 tile.Width,float32 tile.Height)) (SettingsShapes.controlRadius())
                tile.Region <- new Region(path)
                if not (isNull previous) then previous.Dispose())
            tile.Disposed.Add(fun _ ->
                let region = tile.Region
                tile.Region <- null
                if not (isNull region) then region.Dispose())
            tile.Paint.Add(fun e ->
                let chosen = selected=tile.AccessibleName
                if chosen then
                    let accent = (SettingsColors.current()).accent
                    use pen = new Pen(accent,float32 (scale 2))
                    pen.Alignment <- Drawing2D.PenAlignment.Inset
                    use path = SettingsShapes.rounded (SettingsShapes.outlineRect tile.Width tile.Height) (SettingsShapes.controlRadius())
                    e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    e.Graphics.DrawPath(pen,path))
            let column,row = i%grid.ColumnCount,i/grid.ColumnCount
            grid.Controls.Add(tile,column,row)
            if not ready then tile.Text <- emoji
            tile.Disposed.Add(fun _ -> if not (isNull tile.Image) then tile.Image.Dispose())
            tile.Click.Add(fun _ ->
                if tile.AccessibleName<>"" then
                    input.Clear()
                    selectEmoji tile.AccessibleName))
        grid.ResumeLayout()
        let mutable generation = 0
        let display token bytes =
            if generation=token then showSheet grid side bytes
        if ready then display 0 sheet.Result
        else grid.HandleCreated.Add(fun _ -> onReady grid sheet (display 0))
        let tiles = grid.Controls |> Seq.cast<Button> |> Seq.toArray
        let delay = new Timer(Interval=90)
        grid.Disposed.Add(fun _ -> delay.Dispose())
        let mutable page = EmojiChoice.favorites
        let load() = onReady grid (loadSheet side (SettingsColors.current()).text page) (display generation)
        delay.Tick.Add(fun _ -> delay.Stop(); load())
        let update (labels:string[]) =
            if labels<>page then
                generation <- generation+1
                page <- labels
                delay.Stop()
                grid.SuspendLayout()
                tiles |> Array.iteri(fun i tile ->
                    let value = if i<labels.Length then labels.[i] else ""
                    tile.AccessibleName <- value
                    tile.Visible <- value<>""
                    tile.Text <- value
                    replaceImage tile null)
                grid.ResumeLayout()
                if labels=EmojiChoice.favorites then load()
                elif labels.Length>0 then delay.Start()
        selectEmoji,showSelected,update,load

    let browse (form:Form) (layout:TableLayoutPanel) (grid:TableLayoutPanel) update reload =
        let search = new TextBox(BorderStyle=BorderStyle.None,AccessibleName=tr Strings.TabMenu.searchEmoji)
        search.HandleCreated.Add(fun _ -> WinUserApi.SendMessage(search.Handle,0x1501,IntPtr(1),search.AccessibleName) |> ignore)
        let field = new SettingsSearchBox(search,Dock=DockStyle.Fill,Margin=Padding(0,0,0,scale 4))
        layout.Controls.Add(field,0,0)
        let categories = new TableLayoutPanel(Dock=DockStyle.Fill,Margin=Padding.Empty,RowCount=1,ColumnCount=Strings.TabMenu.emojiCategories.Length)
        layout.Controls.Add(categories,0,1)
        let viewport = new Panel(Dock=DockStyle.Fill,Margin=Padding.Empty)
        layout.Controls.Add(viewport,0,3)
        let scroll = new SettingsScrollBar(Dock=DockStyle.Right,Visible=false)
        let status = new Label(Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Visible=false)
        viewport.Controls.Add(grid)
        viewport.Controls.Add(scroll)
        viewport.Controls.Add(status)
        let header = new Panel(Dock=DockStyle.Fill,Margin=Padding.Empty)
        let title = new Label(UseMnemonic=false,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=SettingsUi.subsectionFont(),Text=tr Strings.TabMenu.emojiCategories.[0])
        let tones = new FlowLayoutPanel(Dock=DockStyle.Right,Width=scale 32*6,Visible=false,WrapContents=false)
        header.Controls.Add(title)
        header.Controls.Add(tones)
        layout.Controls.Add(header,0,2)
        let mutable tone = 0
        let mutable category = 0
        let mutable entries = EmojiChoice.favorites
        let annotations = EmojiCatalog.current()
        let tips = new ToolTip()
        form.Disposed.Add(fun _ -> tips.Dispose())
        let updateTips index =
            for tile in grid.Controls |> Seq.cast<Button> do
                let name = EmojiCatalog.displayName index tile.AccessibleName
                if tile.AccessibleDescription<>name then
                    tile.AccessibleDescription <- name
                    tips.SetToolTip(tile,name)
        grid.HandleCreated.Add(fun _ -> onReady grid annotations.names.Value updateTips)
        // The shared scrollbar uses 32 logical pixels per arrow-key step.
        let step = scale 32
        let mutable firstRow = 0
        let lastRow() = max 0 ((entries.Length+9)/10-10)
        let drawPage row =
            firstRow <- row
            let start = row*10
            update entries.[start..min (start+99) (entries.Length-1)]
            if annotations.names.Value.Status=Threading.Tasks.TaskStatus.RanToCompletion then
                updateTips annotations.names.Value.Result
        let scrollTo row =
            let last = lastRow()
            let row = max 0 (min last row)
            scroll.configure(last*step,10*step,row*step)
            drawPage row
        scroll.changed.Add(fun value ->
            let row = (value+step/2)/step
            if firstRow<>row then drawPage row)
        form.MouseWheel.Add(fun e ->
            if scroll.Visible && viewport.ClientRectangle.Contains(viewport.PointToClient(Cursor.Position)) then
                scrollTo (firstRow-3*Math.Sign(e.Delta)))
        let show (values:string[]) message =
            entries <- values
            scrollTo 0
            status.Text <- message
            status.Visible <- entries.Length=0
            if entries.Length=0 then status.BringToFront()
        let mutable waiting = false
        let refresh() =
            let browsing = search.Text.Trim()=""
            title.Text <- tr (if browsing then Strings.TabMenu.emojiCategories.[category] else Strings.TabMenu.emojiResults)
            tones.Visible <- browsing && category=2
            tones.Invalidate(true)
            categories.Invalidate(true)
            if category=0 && browsing then show EmojiChoice.favorites ""
            elif waiting then show [||] (tr Strings.TabMenu.emojiLoading)
            else
                let catalog = annotations.available.Value
                waiting <- true
                if not catalog.IsCompleted then show [||] (tr Strings.TabMenu.emojiLoading)
                // A single callback reads the latest query, even after rapid typing or switching tabs.
                onComplete grid catalog (fun finished ->
                    waiting <- false
                    if category=0 && String.IsNullOrWhiteSpace search.Text then show EmojiChoice.favorites ""
                    elif finished.Status=Threading.Tasks.TaskStatus.RanToCompletion then
                        show (EmojiCatalog.find finished.Result category search.Text tone) (tr Strings.TabMenu.emojiEmpty)
                    else show [||] (tr Strings.TabMenu.emojiUnavailable))
        let swatches = [|0xFFCC4D;0xFADAC1;0xE4B48E;0xBB8156;0x8C573B;0x59382D|]
        swatches |> Array.iteri(fun i rgb ->
            let name = tr Strings.TabMenu.emojiTones.[i]
            let button = new Button(Tag="nav",AccessibleName=name,FlatStyle=FlatStyle.Flat,Size=Size(scale 32,scale 32),Margin=Padding.Empty)
            button.FlatAppearance.BorderSize <- 0
            tips.SetToolTip(button,name)
            button.Paint.Add(fun e ->
                e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                use brush = new SolidBrush(Color.FromArgb(255,Color.FromArgb(rgb)))
                e.Graphics.FillEllipse(brush,scale 8,scale 8,scale 16,scale 16)
                if tone=i then
                    use pen = new Pen((SettingsColors.current()).accent,float32 (scale 2))
                    e.Graphics.DrawEllipse(pen,scale 5,scale 5,scale 22,scale 22))
            button.Click.Add(fun _ -> tone <- i; refresh())
            tones.Controls.Add(button))
        let icons = [|"⭐";"😀";"👋";"🐻";"🍕";"🚗";"💡";"❤️"|]
        let side = scale 24
        let sheet = loadSheet side (SettingsColors.current()).text icons
        icons |> Array.iteri(fun i icon ->
            categories.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,1.f)) |> ignore
            let name = tr Strings.TabMenu.emojiCategories.[i]
            let button = new Button(Tag="nav",Text=icon,AccessibleName=name,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,Margin=Padding(scale 1,scale 2,scale 1,scale 5))
            button.FlatAppearance.BorderSize <- 0
            tips.SetToolTip(button,name)
            button.Padding <- Padding(0,0,0,scale 4)
            button.Disposed.Add(fun _ -> if not (isNull button.Image) then button.Image.Dispose())
            button.Paint.Add(fun e ->
                if category=i && search.Text.Trim()="" then
                    let width = float32 (scale 3)
                    let y = float32 button.Height - width/2.f - 0.5f
                    let center = float32 button.Width/2.f
                    let half = (float32 (scale 18)-width)/2.f
                    use pen = new Pen((SettingsColors.current()).accent,width)
                    pen.StartCap <- Drawing2D.LineCap.Round
                    pen.EndCap <- Drawing2D.LineCap.Round
                    e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    e.Graphics.DrawLine(pen,center-half,y,center+half,y))
            button.Click.Add(fun _ ->
                category <- i
                if search.TextLength=0 then refresh() else search.Clear())
            categories.Controls.Add(button,i,0))
        categories.HandleCreated.Add(fun _ -> onReady categories sheet (showSheet categories side))
        search.TextChanged.Add(fun _ -> refresh())
        fun () ->
            if categories.IsHandleCreated && not categories.IsDisposed then
                onReady categories (loadSheet side (SettingsColors.current()).text icons) (showSheet categories side)
            if grid.IsHandleCreated && not grid.IsDisposed then reload()

    let addHeading (layout:TableLayoutPanel) label hint =
        let heading = new TableLayoutPanel(ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty)
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.f)) |> ignore
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
        heading.Controls.Add(new Label(Text=label,Font=SettingsUi.subsectionFont(),Anchor=AnchorStyles.Left,AutoSize=true),0,0)
        layout.Controls.Add(heading,0,5)
        let key = scale 19
        let gap = scale 4
        let shortcut = new Panel(Size=Size(2*key+gap,key),Anchor=AnchorStyles.Right,
                                 AccessibleRole=AccessibleRole.StaticText,AccessibleName=hint)
        shortcut.Paint.Add(fun e ->
            let colors = SettingsColors.current()
            use border = new Pen(colors.border)
            use ink = new SolidBrush(colors.text)
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            for x in [0;key+gap] do
                use outline = SettingsShapes.rounded (RectangleF(float32 x+0.5f,0.5f,float32 key-1.f,float32 key-1.f)) (float32 (scale 3))
                e.Graphics.DrawPath(border,outline)
            let pane = scale 4
            let seam = scale 1
            let inset = (key-2*pane-seam)/2
            for x in [inset;inset+pane+seam] do
                for y in [inset;inset+pane+seam] do
                    e.Graphics.FillRectangle(ink,x,y,pane,pane)
            let dot = scale 3
            e.Graphics.FillEllipse(ink,key+gap+(key-dot)/2,key*2/3,dot,dot))
        let shortcutTip = new ToolTip()
        shortcut.Disposed.Add(fun _ -> shortcutTip.Dispose())
        shortcutTip.SetToolTip(shortcut,hint)
        heading.Controls.Add(shortcut,1,0)

    let bindPreview (input:EmojiInput) selectEmoji =
        let side = scale 16
        let previewFrame = new SettingsInputFrame(Dock=DockStyle.Fill,Margin=Padding(scale 8,0,0,0),Padding=Padding(scale 3))
        let preview = new PictureBox(Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.CenterImage,Tag="surface")
        previewFrame.Controls.Add preview
        preview.Click.Add(fun _ -> input.Focus() |> ignore)
        let mutable current = None
        let mutable glyph : Icon option = None
        preview.Paint.Add(fun e ->
            glyph |> Option.iter(fun icon ->
                let size = min side (min preview.ClientSize.Width preview.ClientSize.Height)
                let bounds = Rectangle((preview.Width-size)/2,(preview.Height-size)/2,size,size)
                TabIconImage.drawWithColor e.Graphics icon bounds (SettingsColors.current()).text))
        let clearPreview() =
            glyph |> Option.iter(fun icon -> icon.Dispose())
            glyph <- None
            let old = preview.Image
            preview.Image <- null
            if not (isNull old) then old.Dispose()
        input.TextChanged.Add(fun _ ->
            let first = EmojiChoice.first input.Text
            if current<>first then
                current <- first
                clearPreview()
                first |> Option.iter(fun value ->
                    GroupIconFile.load (EmojiChoice.prefix+value) |> Option.iter(fun icon ->
                        if GroupIconFile.isGlyph icon then glyph <- Some icon
                        else
                            use icon = icon
                            preview.Image <- GroupIconFile.menuBitmap side icon
                        selectEmoji value))
                preview.Invalidate())
        preview.Disposed.Add(fun _ -> clearPreview())
        previewFrame

    let followTabs (form:Form) (input:EmojiInput) showSelected (tabs:ICellOutput<List2<IntPtr>> option) =
        tabs |> Option.iter(fun order ->
            let mutable previous = IntPtr.Zero
            let sync() =
                let active = order.value.list |> List.tryHead |> Option.defaultValue IntPtr.Zero
                if active<>previous && not form.IsDisposed then
                    previous <- active
                    input.Clear()
                    let value =
                        match Services.program.getTabIcon active with
                        | Some path when path.StartsWith(EmojiChoice.prefix,StringComparison.Ordinal) -> path.Substring(EmojiChoice.prefix.Length)
                        | _ -> ""
                    showSelected value
            form.Load.Add(fun _ ->
                let subscription = order.changed.Subscribe(fun () ->
                    if form.IsHandleCreated && not form.IsDisposed then
                        try form.BeginInvoke(Action sync) |> ignore
                        with :? InvalidOperationException -> ())
                form.Disposed.Add(fun _ -> subscription.Dispose())
                sync()))

type EmojiPicker() =
    static member Center(size:Size,area:Rectangle) =
        Point(area.Left + max 0 ((area.Width-size.Width)/2),area.Top + max 0 ((area.Height-size.Height)/2))

    interface IEmojiPicker with
        member _.Choose(owner,apply,tabs) =
            let area = Screen.FromPoint(Cursor.Position).WorkingArea
            let title = if tabs.IsSome then Strings.TabMenu.setTabIcon else Strings.TabMenu.setTaskbarIcon
            let form = new Form(Text=tr title,FormBorderStyle=FormBorderStyle.FixedDialog,
                                StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,ShowIcon=false,
                                MaximizeBox=false,MinimizeBox=false,Font=SettingsUi.bodyFont(),KeyPreview=true)
            let scale = Dpi.scale
            let cell = min (scale 42) (max (scale 20) ((area.Height-scale 354)/10))
            let layout = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=1,Padding=Padding(scale 16,scale 12,scale 16,scale 18))
            let row height = layout.RowStyles.Add(new RowStyle(SizeType.Absolute,float32 height)) |> ignore
            let heights = [scale 42;scale 44;scale 36;cell*10;scale 19;scale 40;scale 34;scale 48]
            heights |> List.iter row
            let width = min (area.Width-scale 32) (scale 496)
            form.ClientSize <- Size(width,List.sum heights+layout.Padding.Vertical)
            form.Controls.Add layout
            let grid = new TableLayoutPanel(ColumnCount=10,RowCount=10,Dock=DockStyle.Fill,Margin=Padding.Empty)
            for _ in 1..10 do
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,10.f)) |> ignore
                grid.RowStyles.Add(new RowStyle(SizeType.Percent,10.f)) |> ignore
            let divider = new Panel(Dock=DockStyle.Fill,Margin=Padding(0,scale 10,0,0))
            divider.Paint.Add(fun e ->
                use pen = new Pen((SettingsColors.current()).border)
                e.Graphics.DrawLine(pen,0,0,divider.ClientSize.Width,0))
            layout.Controls.Add(divider,0,4)
            let label = tr Strings.TabMenu.customIconInput
            let hint = tr Strings.TabMenu.systemEmojiHint
            let input = new EmojiInput(AccessibleName=label,AccessibleDescription=hint)
            let selectEmoji,showSelected,update,reload = EmojiPickerUi.populateGrid grid cell input apply
            let reloadTheme = EmojiPickerUi.browse form layout grid update reload
            EmojiPickerUi.addHeading layout label hint
            let footer = new TableLayoutPanel(ColumnCount=2,Dock=DockStyle.Fill,Margin=Padding.Empty)
            // Keep the controls inside the footer even when their preferred heights differ.
            footer.RowStyles.Add(new RowStyle(SizeType.Percent,100.f)) |> ignore
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.f)) |> ignore
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,float32 (scale 42))) |> ignore
            let closeButton = SettingsUi.button (tr Strings.TabMenu.close)
            closeButton.Kind <- SettingsButtonKind.Primary
            closeButton.AutoSize <- false
            closeButton.Anchor <- AnchorStyles.Right ||| AnchorStyles.Bottom
            closeButton.Margin <- Padding(scale 8,0,0,0)
            closeButton.Size <- Size(scale 84,scale 32)
            let frame = new EmojiInputFrame(input,Dock=DockStyle.Fill,Margin=Padding.Empty)
            let previewFrame = EmojiPickerUi.bindPreview input selectEmoji
            closeButton.Click.Add(fun _ -> form.Close())
            footer.Controls.Add(frame,0,0)
            footer.Controls.Add(previewFrame,1,0)
            layout.Controls.Add(closeButton,0,7)
            layout.Controls.Add(footer,0,6)
            form.AcceptButton <- closeButton
            form.KeyDown.Add(fun e -> if e.KeyCode=Keys.Escape then form.Close())
            let mutable inkArgb = (SettingsColors.current()).text.ToArgb()
            ThemeBinding.watch form (fun () ->
                SettingsUi.apply form
                let currentInk = (SettingsColors.current()).text.ToArgb()
                if currentInk<>inkArgb then
                    inkArgb <- currentInk
                    reloadTheme())
            form.Load.Add(fun _ -> form.Location <- EmojiPicker.Center(form.Size,area))
            form.Shown.Add(fun _ -> input.Focus() |> ignore)
            EmojiPickerUi.followTabs form input showSelected tabs
            try
                if not(isNull owner) && owner.Handle<>IntPtr.Zero && Win32Helper.IsUiThread(owner.Handle) then
                    form.Show(owner)
                else
                    form.Show()
                    form.Activate()
            with _ -> form.Dispose(); reraise()
