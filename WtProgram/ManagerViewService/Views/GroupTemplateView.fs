namespace Bemo
open System
open System.IO
open System.Drawing
open System.Windows.Forms

module private TemplateRow =
    // WinForms labels inset the first glyph slightly from the cell edge.
    let inset() = Dpi.scale 4
    let cellMargin() = Padding(inset(),0,Dpi.scale 4,0)

    let icon glyph label =
        let draw g bounds color = SettingsTreeList.drawGlyph(g,glyph,bounds,color)
        new SettingsIconButton(CustomIcon draw,tr label,showTip=(glyph<>DeleteGlyph),Margin=Padding.Empty,Anchor=AnchorStyles.Left)

    let columns (row:TableLayoutPanel) =
        row.ColumnCount <- 4
        for width in [30.0f;35.0f;35.0f] do
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width)) |> ignore
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,float32 (Dpi.scale 30))) |> ignore

    let header() =
        let row = new TableLayoutPanel(AutoSize=true,Margin=Padding(0,Dpi.scale 12,0,Dpi.scale 2))
        columns row
        [Strings.GroupTemplates.items;Strings.GroupTemplates.arguments;Strings.GroupTemplates.directory]
        |> List.iteri(fun i label ->
            row.Controls.Add(new Label(Text=tr label,AutoSize=true,Font=SettingsUi.subsectionFont(),
                                       Anchor=AnchorStyles.Left,Margin=Padding.Empty),i,0))
        row

    let pathTip (control:Control) fullPath =
        let tip = SettingsPartHover(control)
        control.MouseHover.Add(fun _ -> tip.Show(fullPath(),control.ClientRectangle))
        control.MouseDown.Add(fun _ -> tip.Hide())
        tip

    let directoryPicker initial =
        let path = new TextBox(Text=initial,AccessibleName=tr Strings.GroupTemplates.directory)
        let frame = new SettingsTextInput(path,Dock=DockStyle.Top,Margin=cellMargin())
        let side = Dpi.scale 26
        let draw (g:Graphics) (bounds:Rectangle) color =
            // Centre the dots themselves, independent of the font's baseline.
            use brush = new SolidBrush(color)
            let unit = float32 bounds.Width / 16.f
            let x,y = float32 bounds.X + 8.f*unit,float32 bounds.Y + 8.f*unit
            for offset in [-4.f;0.f;4.f] do
                g.FillEllipse(brush,x+(offset-1.f)*unit,y-unit,2.f*unit,2.f*unit)
        let choose = new SettingsIconButton(CustomIcon draw,tr Strings.GroupTemplates.chooseDirectory,showTip=false,Size=Size(side,side),Text="…")
        frame.Controls.Add choose
        frame.TrailingSpace <- side-Dpi.scale 6
        let arrange() =
            let x = frame.Width-Dpi.scale 4-side
            let y = (frame.Height-side)/2
            choose.Location <- Point(x,y)
        frame.SizeChanged.Add(fun _ -> arrange())
        arrange()
        // Only shorten the preview. The editable value always contains the entire path.
        let preview = new Label(UseMnemonic=false,Cursor=Cursors.IBeam,Visible=false,TextAlign=ContentAlignment.MiddleLeft)
        frame.Controls.Add(preview)
        preview.BringToFront()
        let refreshCaption() =
            let directory = path.Text
            let width = path.Width
            let fits (text:string) =
                TextRenderer.MeasureText(text,path.Font,Size(Int32.MaxValue,Int32.MaxValue),
                                         TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width <= width
            if path.Focused || directory="" || fits directory then preview.Visible <- false
            else
                preview.Bounds <- path.Bounds
                preview.BackColor <- path.BackColor
                preview.Font <- path.Font
                preview.Text <-
                    // Keep the longest suffix that fits, without splitting a Unicode character.
                    let starts = Globalization.StringInfo.ParseCombiningCharacters directory
                    let mutable lo,hi = 0,starts.Length
                    while lo<hi do
                        let mid = (lo+hi)/2
                        if fits ("…"+directory.Substring(starts.[mid])) then hi <- mid else lo <- mid+1
                    if lo=starts.Length then "…" else "…"+directory.Substring(starts.[lo])
                preview.Visible <- true
        preview.MouseDown.Add(fun _ ->
            path.Focus() |> ignore
            path.Select(path.TextLength,0)
            path.ScrollToCaret())
        frame.Layout.Add(fun _ -> if preview.Bounds<>path.Bounds then refreshCaption())
        path.FontChanged.Add(fun _ -> refreshCaption())
        path.BackColorChanged.Add(fun _ -> refreshCaption())
        path.GotFocus.Add(fun _ -> refreshCaption())
        path.LostFocus.Add(fun _ -> refreshCaption())
        let directory() = path.Text.Trim().Trim('"')
        let pathHover = pathTip path directory
        let previewHover = pathTip preview directory
        path.TextChanged.Add(fun _ ->
            pathHover.Hide()
            previewHover.Hide()
            refreshCaption())
        refreshCaption()
        choose.Click.Add(fun _ ->
            SettingsUi.chooseFolder (choose.FindForm()) (tr Strings.GroupTemplates.directory) (directory())
            |> Option.iter(fun selected -> path.Text <- selected))
        frame,directory

type private GroupTemplateItemEditor(item:GroupTemplateItem, remove:Control -> unit) as this =
    inherit TableLayoutPanel()
    let arguments = new TextBox(Text=item.arguments,AccessibleName=tr Strings.GroupTemplates.arguments)
    let working,directory = TemplateRow.directoryPicker item.directory
    let removeButton = TemplateRow.icon DeleteGlyph Strings.GroupTemplates.removeItem
    let input (editor:TextBox) =
        new SettingsTextInput(editor,Dock=DockStyle.Top,Margin=TemplateRow.cellMargin())
    do
        this.AutoSize <- true
        this.Font <- SettingsUi.bodyFont()
        this.Margin <- Padding.Empty
        this.Padding <- Padding(0,Dpi.scale 3,0,Dpi.scale 3)
        TemplateRow.columns this
        let name = GroupTemplates.displayName item
        let side = Dpi.scale 18
        let icon = ApplicationNames.templateIcon item side |> Option.defaultWith(fun () -> ApplicationNames.glyphIcon WindowGlyph)
        let picture = new PictureBox(Image=icon,SizeMode=PictureBoxSizeMode.Zoom,Size=Size(side,side),
                                     Anchor=AnchorStyles.Left,Margin=Padding(0,0,Dpi.scale 5,0))
        picture.Disposed.Add(fun _ -> icon.Dispose())
        // Label.AutoEllipsis would also show a native tooltip for truncated names.
        let heading =
            { new Label(Text=name,Dock=DockStyle.Fill,UseMnemonic=false,AccessibleDescription=item.target,Margin=Padding.Empty) with
                override label.OnPaint(e) =
                    TextRenderer.DrawText(e.Graphics,label.Text,label.Font,label.ClientRectangle,label.ForeColor,
                                          TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis) }
        for control in [picture :> Control;heading :> Control] do
            TemplateRow.pathTip control (fun () -> item.target) |> ignore
        let app = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Fill,ColumnCount=2,Margin=TemplateRow.cellMargin())
        app.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
        app.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        app.Controls.Add(picture,0,0)
        app.Controls.Add(heading,1,0)
        this.Controls.Add(app,0,0)
        let args = input arguments
        this.Controls.Add(args,1,0)
        this.Controls.Add(working,2,0)
        // Folder launches supply their own Explorer arguments.
        if Directory.Exists item.target then
            args.Visible <- false
            working.Visible <- item.directory<>""
        removeButton.Click.Add(fun _ -> remove this)
        this.Controls.Add(removeButton,3,0)
    member _.Item = {item with arguments=arguments.Text;directory=directory()}
    member _.FocusArguments() = if arguments.Visible then arguments.Focus() |> ignore
    member _.RemoveButton = removeButton

type GroupTemplateEditor(template:GroupTemplate) as this =
    inherit Form()
    let page = new SettingsPage(Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
    let name = new TextBox(Text=template.name,AccessibleName=tr Strings.Common.name)
    let entries = ResizeArray<GroupTemplateItemEditor>()
    let addMenu = new GroupingApplicationMenu(allowFilesAndFolders=true)
    let addButton = TemplateRow.icon AddGlyph Strings.GroupTemplates.addItem
    let items = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Top,ColumnCount=1,Margin=Padding.Empty)
    let error = new Label(AutoSize=true,Dock=DockStyle.Fill,Visible=false,UseMnemonic=false,Tag="muted",Margin=Padding.Empty)
    let mutable result : GroupTemplate option = None
    let remove (control:Control) =
        let entry = control :?> GroupTemplateItemEditor
        let index = entries.IndexOf entry
        if index>=0 then
            // Removing a focused control lets WinForms cycle back to the name field.
            this.ActiveControl <-
                if index+1<entries.Count then entries.[index+1].RemoveButton
                elif index>0 then entries.[index-1].RemoveButton
                else addButton
            page.HoldLayout()
            items.Controls.Remove entry
            entries.RemoveAt index
            items.RowStyles.Clear()
            items.RowCount <- entries.Count
            entries |> Seq.iteri(fun row item -> items.SetRow(item,row))
            page.ReleaseLayout()
            entry.Dispose()
    let add item =
        let entry = new GroupTemplateItemEditor(item,remove)
        entries.Add entry
        items.Controls.Add(entry,0,entries.Count-1)
        entry.Dock <- DockStyle.Top
        entry
    do
        this.Text <- tr Strings.GroupTemplates.title
        this.Font <- SettingsUi.bodyFont()
        this.AutoScaleMode <- AutoScaleMode.None
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        // A tab's application may be topmost; keep its editor reachable above it.
        this.TopMost <- true
        this.MinimizeBox <- false
        this.MaximizeBox <- false
        this.StartPosition <- FormStartPosition.CenterScreen
        let area = Screen.FromPoint(Cursor.Position).WorkingArea
        let height = min 560 (240 + 40 * template.items.Length)
        this.ClientSize <- Size(min (Dpi.scale 680) (area.Width-Dpi.scale 48),min (Dpi.scale height) (area.Height-Dpi.scale 72))
        this.MinimumSize <- Size(Dpi.scale 600,Dpi.scale 290)
        items.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let table = page.contentTable
        SettingsUi.section table (tr Strings.Common.name)
        let nameInput = new SettingsTextInput(name)
        nameInput.Margin <- Padding(TemplateRow.inset(),Dpi.scale 2,0,0)
        SettingsUi.add table nameInput
        SettingsUi.add table (TemplateRow.header())
        for item in template.items do add item |> ignore
        SettingsUi.add table items
        addButton.DashedOutline <- true
        addButton.Size <- Size(Dpi.scale 36,Dpi.scale 36)
        addButton.Margin <- Padding(TemplateRow.inset(),Dpi.scale 4,0,0)
        let addRow = new FlowLayoutPanel(AutoSize=true,Dock=DockStyle.Top,Margin=Padding.Empty)
        addRow.Controls.Add addButton
        SettingsUi.add table addRow
        addMenu.Owner <- this
        this.Disposed.Add(fun _ -> (addMenu :> IDisposable).Dispose())
        addButton.Click.Add(fun _ ->
            addMenu.OpenFresh(addButton.RectangleToScreen(addButton.ClientRectangle),[]))
        addMenu.Picked.Add(fun path ->
            page.HoldLayout()
            let hwnd = addMenu.Running(path) |> snd |> Option.map(fun window -> window.hwnd) |> Option.defaultValue IntPtr.Zero
            let entry = add (GroupTemplates.capture path hwnd)
            SettingsUi.apply entry
            page.ReleaseLayout()
            page.reveal entry
            entry.FocusArguments())
        let footer = new TableLayoutPanel(Dock=DockStyle.Bottom,AutoSize=true,ColumnCount=1,Padding=Padding(Dpi.scale 32,Dpi.scale 12,Dpi.scale 32,Dpi.scale 16))
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        SettingsUi.notice error
        footer.Controls.Add(error,0,0)
        let buttons = new FlowLayoutPanel(Dock=DockStyle.Fill,AutoSize=true,WrapContents=false,FlowDirection=FlowDirection.RightToLeft,
                                         Margin=Padding.Empty)
        let save = SettingsUi.button (tr Strings.Common.save)
        save.Kind <- SettingsButtonKind.Primary
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        cancel.DialogResult <- DialogResult.Cancel
        save.Margin <- Padding(Dpi.scale 8,Dpi.scale 8,0,0)
        cancel.Margin <- Padding(0,Dpi.scale 8,0,0)
        buttons.Controls.Add save
        buttons.Controls.Add cancel
        footer.Controls.Add(buttons,0,1)
        save.Click.Add(fun _ ->
            let edited = {template with name=name.Text.Trim();items=entries |> Seq.map(fun entry -> entry.Item) |> List.ofSeq}
            try
                if GroupTemplates.valid (GroupTemplates.list()) edited then
                    GroupTemplates.update edited
                    result <- Some edited
                    this.DialogResult <- DialogResult.OK
                    this.Close()
                else error.Text <- tr Strings.GroupTemplates.invalid; error.Visible <- true
            with ex -> error.Text <- ex.Message; error.Visible <- true)
        this.Controls.Add page
        this.Controls.Add footer
        this.ClientSizeChanged.Add(fun _ -> error.MaximumSize <- Size(max 1 (this.ClientSize.Width-Dpi.scale 64),0))
        error.MaximumSize <- Size(this.ClientSize.Width-Dpi.scale 64,0)
        this.AcceptButton <- save
        this.CancelButton <- cancel
        ThemeBinding.watch this (fun () -> SettingsUi.apply this)
        SettingsUi.apply this
        this.Shown.Add(fun _ -> this.Activate(); name.Focus() |> ignore)
    member _.AddMenu = addMenu
    member _.Saved = result
