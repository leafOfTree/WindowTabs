namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

type EmojiPicker() =
    static member Center(size:Size,area:Rectangle) =
        Point(area.Left + max 0 ((area.Width-size.Width)/2),area.Top + max 0 ((area.Height-size.Height)/2))

    interface IEmojiPicker with
        member _.Choose owner =
            let area = Screen.FromPoint(Cursor.Position).WorkingArea
            use form = new Form(Text=tr Strings.TabMenu.chooseEmoji,FormBorderStyle=FormBorderStyle.FixedDialog,
                                StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,ShowIcon=false,
                                MaximizeBox=false,MinimizeBox=false,Font=SettingsUi.bodyFont(),KeyPreview=true)
            let scale = Dpi.scale
            let cell = min (scale 42) (max (scale 20) ((area.Height-scale 212)/10))
            let layout = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=1,Padding=Padding(scale 16,scale 12,scale 16,scale 18))
            let row height = layout.RowStyles.Add(new RowStyle(SizeType.Absolute,float32 height)) |> ignore
            let heights = [scale 30;cell*10;scale 19;scale 38;scale 34]
            heights |> List.iter row
            let width = min (area.Width-scale 32) (scale 496)
            form.ClientSize <- Size(width,List.sum heights+layout.Padding.Vertical)
            form.Controls.Add layout
            let grid = new TableLayoutPanel(ColumnCount=10,RowCount=10,Dock=DockStyle.Fill,Margin=Padding.Empty)
            for _ in 1..10 do
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,10.f)) |> ignore
                grid.RowStyles.Add(new RowStyle(SizeType.Percent,10.f)) |> ignore
            let title = new Label(Text=tr Strings.TabMenu.commonEmoji,Font=SettingsUi.sectionFont(),AutoSize=true,Anchor=AnchorStyles.Left)
            layout.Controls.Add(title,0,0)
            layout.Controls.Add(grid,0,1)
            let divider = new Panel(Dock=DockStyle.Fill,Margin=Padding(0,scale 10,0,0))
            divider.Paint.Add(fun e ->
                use pen = new Pen((SettingsColors.current()).border)
                e.Graphics.DrawLine(pen,0,0,divider.ClientSize.Width,0))
            layout.Controls.Add(divider,0,2)
            let mutable selected = None
            let accept emoji =
                selected <- Some emoji
                form.DialogResult <- DialogResult.OK
            grid.SuspendLayout()
            EmojiChoice.favorites |> Array.iteri(fun i emoji ->
                let tile = new Button(AccessibleName=emoji,Dock=DockStyle.Fill,Margin=Padding(scale 1),FlatStyle=FlatStyle.Flat)
                tile.FlatAppearance.BorderSize <- 0
                tile.Paint.Add(fun e ->
                    if tile.Focused || tile.ClientRectangle.Contains(tile.PointToClient(Cursor.Position)) then
                        use pen = new Pen((SettingsColors.current()).accent,float32 (scale 2))
                        pen.Alignment <- Drawing2D.PenAlignment.Inset
                        e.Graphics.DrawRectangle(pen,0,0,tile.Width-1,tile.Height-1))
                tile.MouseEnter.Add(fun _ -> tile.Invalidate())
                tile.MouseLeave.Add(fun _ -> tile.Invalidate())
                grid.Controls.Add(tile,i%10,i/10)
                let picture = Bemo.Win32.Forms.EmojiBitmap.Render(emoji,min (cell-scale 6) (scale 30))
                tile.Image <- picture
                tile.Disposed.Add(fun _ -> picture.Dispose())
                tile.Click.Add(fun _ -> accept emoji))
            grid.ResumeLayout()
            let label = tr Strings.TabMenu.customIconInput
            layout.Controls.Add(new Label(Text=label,Font=SettingsUi.subsectionFont(),Anchor=AnchorStyles.Left,AutoSize=true),0,3)
            let footer = new TableLayoutPanel(ColumnCount=3,Dock=DockStyle.Fill,Margin=Padding.Empty)
            // Keep the controls inside the footer even when their preferred heights differ.
            footer.RowStyles.Add(new RowStyle(SizeType.Percent,100.f)) |> ignore
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.f)) |> ignore
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,float32 (scale 42))) |> ignore
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
            let input = new TextBox(AccessibleName=label)
            let ok = SettingsUi.button (tr Strings.Common.ok)
            ok.Kind <- SettingsButtonKind.Primary
            ok.AutoSize <- false
            ok.Dock <- DockStyle.Fill
            ok.Margin <- Padding(scale 8,0,0,0)
            ok.Width <- scale 76
            ok.Enabled <- false
            let frame = new SettingsTextInput(input,Dock=DockStyle.Fill,Margin=Padding.Empty)
            let side = scale 26
            let previewFrame = new SettingsInputFrame(Dock=DockStyle.Fill,Margin=Padding(scale 8,0,0,0),Padding=Padding(scale 3))
            let preview = new PictureBox(Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Tag="surface")
            previewFrame.Controls.Add preview
            preview.Click.Add(fun _ -> input.Focus() |> ignore)
            let mutable current = None
            input.TextChanged.Add(fun _ ->
                let first = EmojiChoice.first input.Text
                if current<>first then
                    current <- first
                    let old = preview.Image
                    preview.Image <- (first |> Option.bind(fun value -> GroupIconFile.load (EmojiChoice.prefix+value))
                                      |> Option.map(fun icon ->
                                          use icon = icon
                                          GroupIconFile.menuBitmap side icon :> Image) |> Option.toObj)
                    if not (isNull old) then old.Dispose()
                    ok.Enabled <- not (isNull preview.Image))
            preview.Disposed.Add(fun _ -> if not (isNull preview.Image) then preview.Image.Dispose())
            ok.Click.Add(fun _ -> current |> Option.iter accept)
            footer.Controls.Add(frame,0,0)
            footer.Controls.Add(previewFrame,1,0)
            footer.Controls.Add(ok,2,0)
            layout.Controls.Add(footer,0,4)
            form.AcceptButton <- ok
            form.KeyDown.Add(fun e -> if e.KeyCode=Keys.Escape then form.DialogResult <- DialogResult.Cancel)
            ThemeBinding.watch form (fun () -> SettingsUi.apply form)
            form.Load.Add(fun _ -> form.Location <- EmojiPicker.Center(form.Size,area))
            form.Shown.Add(fun _ -> input.Focus() |> ignore)
            form.ShowDialog(owner) |> ignore
            selected
