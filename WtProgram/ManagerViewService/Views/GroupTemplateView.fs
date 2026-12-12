namespace Bemo
open System
open System.IO
open System.Drawing
open System.Windows.Forms

/// Each launch target gets the same framed inputs and spacing as a settings page.
type private GroupTemplateItemEditor(item:GroupTemplateItem, remove:Control -> unit) as this =
    inherit SettingsCard()
    let included = new SettingsToggle(Checked=true,AccessibleName=tr Strings.GroupTemplates.includeItem)
    let heading = new Label(AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,
                            Font=SettingsUi.subsectionFont())
    let target = new TextBox(Text=item.target,AccessibleName=tr Strings.GroupTemplates.target)
    let arguments = new TextBox(Text=item.arguments,AccessibleName=tr Strings.GroupTemplates.arguments)
    let directory = new TextBox(Text=item.directory,AccessibleName=tr Strings.GroupTemplates.directory)
    let fields = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,Margin=Padding.Empty)
    let mutable number = 1
    let title() =
        let name = try Path.GetFileName(target.Text.Trim().TrimEnd('\\','/')) with _ -> ""
        heading.Text <- if String.IsNullOrWhiteSpace name then tr (Strings.GroupTemplates.item number) else sprintf "%d · %s" number name
    let field label (editor:TextBox) =
        let panel = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Margin=Padding.Empty)
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        panel.Controls.Add(new Label(Text=tr label,AutoSize=true,Dock=DockStyle.Fill,Tag="muted",UseMnemonic=false,
                                     Margin=Padding(0,0,0,Dpi.scale 6)),0,0)
        panel.Controls.Add(new SettingsTextInput(editor,Dock=DockStyle.Top,Margin=Padding.Empty),0,1)
        panel
    do
        this.Font <- SettingsUi.bodyFont()
        this.Margin <- Padding(0,0,0,Dpi.scale 16)
        this.Padding <- Padding(0,Dpi.scale 8,0,Dpi.scale 16)
        let header = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Top,ColumnCount=3,Margin=Padding(0,0,0,Dpi.scale 10))
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
        included.Anchor <- AnchorStyles.Right
        included.Margin <- Padding(Dpi.scale 12,0,Dpi.scale 12,0)
        let removeButton = SettingsUi.button (tr Strings.GroupTemplates.removeItem)
        removeButton.Kind <- SettingsButtonKind.Subtle
        removeButton.Margin <- Padding.Empty
        removeButton.Click.Add(fun _ -> remove this)
        header.Controls.Add(heading,0,0)
        header.Controls.Add(included,1,0)
        header.Controls.Add(removeButton,2,0)
        this.Controls.Add(header,0,0)
        let destination = field Strings.GroupTemplates.target target
        destination.Margin <- Padding(0,0,0,Dpi.scale 12)
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50.0f)) |> ignore
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50.0f)) |> ignore
        fields.Controls.Add(destination,0,0)
        fields.SetColumnSpan(destination,2)
        let args = field Strings.GroupTemplates.arguments arguments
        args.Margin <- Padding(0,0,Dpi.scale 8,0)
        let working = field Strings.GroupTemplates.directory directory
        working.Margin <- Padding(Dpi.scale 8,0,0,0)
        fields.Controls.Add(args,0,1)
        fields.Controls.Add(working,1,1)
        this.Controls.Add(fields,0,1)
        included.CheckedChanged.Add(fun _ -> fields.Enabled <- included.Checked)
        target.TextChanged.Add(fun _ -> title())
        this.Paint.Add(fun e ->
            use pen = new Pen((SettingsColors.current()).border)
            e.Graphics.DrawLine(pen,0,this.Height-1,this.Width,this.Height-1))
        title()
    member _.Number with set value = number <- value; title()
    member _.Included = included.Checked
    member _.Item = {target=target.Text.Trim();arguments=arguments.Text;directory=directory.Text.Trim()}
    member _.FocusTarget() = target.Focus() |> ignore

type GroupTemplateEditor(template:GroupTemplate) as this =
    inherit Form()
    let page = new SettingsPage(Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
    let name = new TextBox(Text=template.name,AccessibleName=tr Strings.Common.name)
    let entries = ResizeArray<GroupTemplateItemEditor>()
    let items = new TableLayoutPanel(AutoSize=true,Dock=DockStyle.Top,ColumnCount=1,Margin=Padding.Empty)
    let error = new Label(AutoSize=true,Dock=DockStyle.Fill,Visible=false,UseMnemonic=false,Tag="muted",Margin=Padding.Empty)
    let mutable result : GroupTemplate option = None
    let renumber() = entries |> Seq.iteri(fun index entry -> entry.Number <- index+1)
    let remove (control:Control) =
        let entry = control :?> GroupTemplateItemEditor
        let index = entries.IndexOf entry
        if index>=0 then
            page.HoldLayout()
            items.Controls.Remove entry
            entries.RemoveAt index
            items.RowStyles.Clear()
            items.RowCount <- entries.Count
            entries |> Seq.iteri(fun row item -> items.SetRow(item,row))
            renumber()
            page.ReleaseLayout()
            entry.Dispose()
    let add item =
        let entry = new GroupTemplateItemEditor(item,remove)
        entry.Number <- entries.Count+1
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
        let height = if template.items.Length<=1 then 520 else 700
        this.ClientSize <- Size(min (Dpi.scale 760) (area.Width-Dpi.scale 48),min (Dpi.scale height) (area.Height-Dpi.scale 72))
        this.MinimumSize <- Size(Dpi.scale 600,Dpi.scale 430)
        items.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let table = page.contentTable
        SettingsUi.section table (tr Strings.Common.name)
        let nameInput = new SettingsTextInput(name)
        nameInput.Margin <- Padding(0,Dpi.scale 6,0,Dpi.scale 12)
        SettingsUi.add table nameInput
        SettingsUi.note table (tr Strings.GroupTemplates.help)
        SettingsUi.section table (tr Strings.GroupTemplates.items)
        for item in template.items do add item |> ignore
        SettingsUi.add table items
        let addButton = SettingsUi.button (tr Strings.GroupTemplates.addItem)
        addButton.Kind <- SettingsButtonKind.Subtle
        let addRow = new FlowLayoutPanel(AutoSize=true,Dock=DockStyle.Top,Margin=Padding.Empty)
        addRow.Controls.Add addButton
        SettingsUi.add table addRow
        addButton.Click.Add(fun _ ->
            page.HoldLayout()
            let entry = add {target="";arguments="";directory=""}
            SettingsUi.apply entry
            page.ReleaseLayout()
            page.reveal entry
            entry.FocusTarget())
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
            let edited = {template with name=name.Text.Trim();items=entries |> Seq.filter(fun entry -> entry.Included) |> Seq.map(fun entry -> entry.Item) |> List.ofSeq}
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
    member _.Saved = result
