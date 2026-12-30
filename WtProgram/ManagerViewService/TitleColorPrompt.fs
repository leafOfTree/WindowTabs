namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

module TitleColorPrompt =
    let show (area:Rectangle) (title:string) matches apply =
        let px = Dpi.scale
        let caption = tr Strings.Settings.titleContains
        let hint = tr Strings.Settings.titlePartHint
        let noMatch = tr Strings.Settings.titlePartNoMatch
        let form = new Form(Name="title-color-prompt",Text=tr Strings.Settings.tabColors,Font=SettingsUi.bodyFont(),
                            StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.FixedDialog,
                            MaximizeBox=false,MinimizeBox=false,ShowIcon=false,ShowInTaskbar=false,TopMost=true,
                            AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink)
        let layout = new TableLayoutPanel(ColumnCount=1,RowCount=4,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                         Padding=Padding(px 18,px 14,px 18,px 16))
        let width = px 390
        let label = new Label(Text=caption,AutoSize=true,UseMnemonic=false,Margin=Padding(0,0,0,px 6))
        let input = new TextBox(Name="title-part",AccessibleName=caption,AccessibleDescription=hint,Text=title,TabIndex=0)
        let frame = new SettingsTextInput(input,Width=width,TabIndex=0)
        let note = new Label(Text=hint,Tag="muted",AutoSize=true,UseMnemonic=false,MaximumSize=Size(width,0),Margin=Padding(0,px 6,0,0))
        let buttons = new FlowLayoutPanel(AutoSize=true,WrapContents=false,Anchor=AnchorStyles.Right,TabIndex=1,
                                          Margin=Padding(0,px 16,0,0))
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        let ok = SettingsUi.button (tr Strings.Common.ok)
        cancel.Margin <- Padding(0,0,px 8,0)
        ok.Margin <- Padding.Empty
        ok.Kind <- SettingsButtonKind.Primary
        buttons.Controls.AddRange [|cancel;ok|]
        layout.Controls.AddRange [|label;frame;note;buttons|]
        form.Controls.Add layout
        form.AcceptButton <- ok
        form.CancelButton <- cancel
        // Keep the buttons still when the two hints wrap to different heights.
        let height text =
            note.Text <- text
            note.GetPreferredSize(Size(width,0)).Height
        note.MinimumSize <- Size(0,max (height noMatch) (height hint))
        let validate() =
            let part = input.Text
            let valid = TitleColors.validPart part
            ok.Enabled <- valid
            let message =
                if valid then (if matches part then hint else noMatch)
                elif String.IsNullOrWhiteSpace part then hint
                else tr Strings.Workspaces.titleInvalid
            note.Text <- message
            input.AccessibleDescription <- message
        input.TextChanged.Add(fun _ -> validate())
        validate()
        cancel.Click.Add(fun _ -> form.Close())
        ok.Click.Add(fun _ ->
            let part = input.Text
            form.Close()
            apply part)
        ThemeBinding.watch form (fun () -> SettingsUi.apply form)
        form.Load.Add(fun _ ->
            let work = Screen.FromRectangle(area).WorkingArea
            let x = area.Left+(area.Width-form.Width)/2 |> min (work.Right-form.Width) |> max work.Left
            let y = area.Top+(area.Height-form.Height)/2 |> min (work.Bottom-form.Height) |> max work.Top
            form.Location <- Point(x,y))
        form.Shown.Add(fun _ ->
            form.Activate()
            input.Focus() |> ignore
            input.SelectAll())
        try form.Show()
        with _ -> form.Dispose(); reraise()
