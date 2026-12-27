namespace Bemo

open System
open System.Drawing
open System.IO
open System.Threading
open System.Windows.Forms

/// Show each asset on its intended surface. The automatic choice shows both.
type private WebsiteChoice(choice,caption,icons:unit -> (Icon * Icon) option) as this =
    inherit RadioButton(Text=caption,AccessibleName=caption,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,
                        Dock=DockStyle.Fill,Margin=Padding(Dpi.scale 3,0,Dpi.scale 3,0))
    do this.DoubleBuffered <- true
    member _.Choice = choice
    override this.OnPaint(e) =
        let px = Dpi.scale
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(this.BackColor)
        let tile = Rectangle(px 2,px 2,this.Width-px 4,px 45)
        let label = Rectangle(0,tile.Bottom+px 3,this.Width,this.Height-tile.Bottom-px 3)
        match icons() with
        | Some(light,dark) when tile.Width>0 ->
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            use shape = SettingsShapes.rounded (RectangleF.op_Implicit tile) (SettingsShapes.controlRadius())
            let draw (icon:Icon) color x width =
                use brush = new SolidBrush(color:Color)
                g.FillRectangle(brush,Rectangle(x,tile.Top,width,tile.Height))
                let side = px 28
                g.DrawIcon(icon,Rectangle(x+(width-side)/2,tile.Y+(tile.Height-side)/2,side,side))
            let state = g.Save()
            g.SetClip(shape)
            let half = tile.Width/2
            if choice<>WebsiteIcons.DarkBackground then
                draw light Theme.light.tabActiveBgColor tile.X (if choice=WebsiteIcons.Automatic then half else tile.Width)
            if choice<>WebsiteIcons.LightBackground then
                let inset = if choice=WebsiteIcons.Automatic then half else 0
                draw dark Theme.dark.tabActiveBgColor (tile.X+inset) (tile.Width-inset)
            g.Restore(state)
            use pen = new Pen((if this.Checked then p.accent else p.border),float32 (px (if this.Checked then 2 else 1)))
            g.DrawPath(pen,shape)
            let ink = if this.Checked then p.text else p.muted
            TextRenderer.DrawText(g,this.Text,this.Font,label,ink,TextFormatFlags.HorizontalCenter ||| TextFormatFlags.WordBreak ||| TextFormatFlags.NoPrefix)
            if this.Focused && this.ShowFocusCues then
                SettingsShapes.drawFocusRing g (RectangleF.op_Implicit tile) (SettingsShapes.controlRadius()) p
        | _ -> ()

type private WebsitePreview() as this =
    inherit Panel()
    do this.DoubleBuffered <- true

type internal ImageAddressBox(placeholder:string) =
    inherit TextBox(Multiline=true,WordWrap=true)
    member val PasteContent = (fun () -> false) with get,set
    override this.WndProc(m:Message byref) =
        if this.Multiline && m.Msg=0x020A then
            let delta = int16 (m.WParam.ToInt64() >>> 16)
            let lines = SystemInformation.MouseWheelScrollLines
            let step = -(sign delta) * (if lines<0 then 4 else lines)
            WinUserApi.SendMessage(this.Handle,EditControlMessages.EM_LINESCROLL,IntPtr.Zero,IntPtr(step)) |> ignore
            m.Result <- IntPtr.Zero
        elif m.Msg<>0x0302 || not(this.PasteContent()) then base.WndProc(&m)
        // Keep the cue visible in both single-line and multiline image inputs.
        let print = (m.Msg=0x0318 || m.Msg=0x0317) && m.WParam<>IntPtr.Zero
        if (m.Msg=WindowMessages.WM_PAINT || print) && this.TextLength=0 then
            use g = if print then Graphics.FromHdc(m.WParam) else this.CreateGraphics()
            TextRenderer.DrawText(g,placeholder,this.Font,this.ClientRectangle,(SettingsColors.current()).muted,
                                  TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)

type WebsiteIconPicker(fetch:Uri -> CancellationToken -> Async<WebsiteIcons.Artwork option>,folder:string,
                       ?clipboard:unit -> System.Windows.Forms.IDataObject) =
    let clipboard = defaultArg clipboard Clipboard.GetDataObject
    new() = WebsiteIconPicker(WebsiteIcons.fetch,GroupIconFile.websiteFolder)

    interface IWebsiteIconPicker with
        member _.Choose apply =
            let px = Dpi.scale
            let title = (tr Strings.TabMenu.websiteIcons).TrimEnd('…')
            let form = new Form(Text=title,Font=SettingsUi.bodyFont(),ShowIcon=false,ShowInTaskbar=true,TopMost=true,
                                FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,
                                MinimizeBox=true,MaximizeBox=false,ClientSize=Size(px 462,px 224),Padding=Padding(px 18))
            let layout = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=2,RowCount=3)
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100.f)) |> ignore
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)) |> ignore
            for height in [36;104;48] do
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,float32(px height))) |> ignore
            form.Controls.Add layout
            let across (control:Control) row =
                layout.Controls.Add(control,0,row)
                layout.SetColumnSpan(control,2)
            let hint = tr Strings.TabMenu.imageHint
            let example = tr Strings.TabMenu.imageExample
            let input = new ImageAddressBox(example,MaxLength=8192,Name="website-address",AccessibleName=example,AccessibleDescription=hint)
            let frame = new SettingsTextInput(input,Dock=DockStyle.Fill)
            let get = SettingsUi.button (tr Strings.TabMenu.getWebsiteIcon)
            get.Name <- "get-website-icon"
            get.Margin <- Padding(px 8,0,0,0)
            get.Dock <- DockStyle.Fill
            get.MaximumSize <- Size(0,px 36)
            get.Enabled <- false
            layout.Controls.Add(frame,0,0)
            layout.Controls.Add(get,1,0)

            let result = new Panel(Dock=DockStyle.Fill,Margin=Padding(0,px 12,0,0))
            let detail = new Panel(Dock=DockStyle.Fill)
            let status = new Label(Text=hint,Dock=DockStyle.Fill,Padding=Padding(px 12,0,0,0),Name="website-status",
                                   TextAlign=ContentAlignment.MiddleLeft,Tag="muted",UseMnemonic=false,AutoEllipsis=true)
            let preview = new WebsitePreview(Name="website-preview",Dock=DockStyle.Left,Width=px 64,AccessibleName=tr Strings.TabMenu.borderSample)
            detail.Controls.Add status
            detail.Controls.Add preview
            result.Controls.Add detail
            across result 1
            let footer = new FlowLayoutPanel(Dock=DockStyle.Fill,Margin=Padding.Empty,FlowDirection=FlowDirection.RightToLeft,
                                             Padding=Padding(0,px 12,0,0),WrapContents=false)
            let ok = SettingsUi.button (tr Strings.Common.ok)
            let cancel = SettingsUi.button (tr Strings.Common.cancel)
            for button in [ok;cancel] do
                button.Margin <- Padding(px 8,0,0,0)
                button.MinimumSize <- Size(px 82,px 34)
            ok.Enabled <- false
            ok.Kind <- SettingsButtonKind.Primary
            cancel.DialogResult <- DialogResult.Cancel
            footer.Controls.AddRange [|cancel;ok|]
            across footer 2
            form.AcceptButton <- get
            form.CancelButton <- cancel

            let mutable picture:(WebsiteIcons.Artwork * Icon * Icon option) option = None
            let choices = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Visible=false)
            result.Controls.Add choices
            let crop = new WebsiteCrop(Name="website-crop",Dock=DockStyle.Fill,Visible=false)
            result.Controls.Add crop
            let variants() =
                match picture with
                | Some(art,light,Some dark) when art.dark.IsSome -> Some(light,dark)
                | _ -> None
            let buttons =
                [WebsiteIcons.Automatic,"website-auto",Strings.TabMenu.websiteAuto
                 WebsiteIcons.LightBackground,"website-light",Strings.TabMenu.websiteLight
                 WebsiteIcons.DarkBackground,"website-dark",Strings.TabMenu.websiteDark]
                |> List.mapi(fun index (mode,name,caption) ->
                    choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,1.f)) |> ignore
                    let button = new WebsiteChoice(mode,tr caption,variants,Name=name,TabIndex=index)
                    choices.Controls.Add(button,index,0)
                    button)
            let clearPreview() =
                picture |> Option.iter(fun (_,icon,dark) ->
                    icon.Dispose()
                    dark |> Option.iter(fun other -> other.Dispose()))
                picture <- None
            let mutable pending:CancellationTokenSource = null
            let stop() =
                if not(isNull pending) then
                    let request = pending
                    pending <- null
                    request.Cancel()
                    request.Dispose()
            let decode direct (bytes:byte[]) =
                use stream = new MemoryStream(bytes)
                use image = new Bitmap(stream)
                if direct then GroupIconFile.picture image else GroupIconFile.websitePicture image
            let mutable resultHeight = 104
            let resizePicker() =
                let lines = min 4 (1 + input.GetLineFromCharIndex(input.TextLength))
                // The native edit control rounds line spacing differently from Font.Height.
                let single = input.Font.Height
                let lineHeight =
                    if lines=1 then single
                    else
                        let second = input.GetFirstCharIndexFromLine(1)
                        let spacing = input.GetPositionFromCharIndex(second).Y - input.GetPositionFromCharIndex(0).Y
                        if spacing>0 then spacing else single
                let extra = lines*lineHeight-single
                input.Height <- lines*lineHeight
                layout.RowStyles.[0].Height <- float32(px 36 + extra)
                layout.RowStyles.[1].Height <- float32(px resultHeight)
                let size = Size(px 462,px (120+resultHeight) + extra)
                if form.ClientSize<>size then form.ClientSize <- size
            let display text (data:WebsiteIcons.Artwork option) =
                // Typing and status updates share the same globe until an image arrives.
                let changed = picture.IsSome || data.IsSome
                if changed then
                    clearPreview()
                    picture <- data |> Option.map(fun art ->
                        let light,dark = GroupIconFile.prepareVariants (decode art.direct art.light) (Option.map (decode art.direct) art.dark)
                        art,light,dark)
                    buttons.Head.Checked <- true
                    let both = (variants()).IsSome
                    let editing = data |> Option.exists(fun art -> art.direct)
                    resultHeight <- if editing then 262 else 104
                    resizePicker()
                    detail.Visible <- not both && not editing
                    crop.SetImage(data)
                    choices.Visible <- both
                    if both then choices.Invalidate(true) else preview.Invalidate()
                status.Text <- text
                status.Tag <- if data.IsSome then "" else "muted"
                status.ForeColor <- if data.IsSome then (SettingsColors.current()).text else (SettingsColors.current()).description
                ok.Enabled <- data.IsSome
                get.Enabled <- isNull pending && not (String.IsNullOrWhiteSpace input.Text)
                form.AcceptButton <- if data.IsSome then ok else get
            preview.Paint.Add(fun e ->
                let p = SettingsColors.current()
                let side = px 40
                let box = Rectangle((preview.Width-side)/2,(preview.Height-side)/2,side,side)
                match picture with
                | None -> UiFace.glyph e.Graphics 0xE909 (RectangleF.op_Implicit box) p.muted |> ignore
                | Some(_,light,dark) ->
                    let icon = if Theme.darkBar preview.BackColor then defaultArg dark light else light
                    let ink = GroupIconFile.glyphColor icon preview.BackColor p.text
                    GroupIconFile.drawIcon e.Graphics icon box ink)
            input.TextChanged.Add(fun _ ->
                stop()
                if picture.IsSome || status.Text<>hint then display hint None
                else get.Enabled <- not(String.IsNullOrWhiteSpace input.Text)
                resizePicker())
            let mutable sourceName = ""
            let pasteAddress (text:string) =
                // The manual parser accepts single host names. Do not send arbitrary pasted words.
                match WebsiteIcons.imageAddress text with
                | Some uri when text.Length<=input.MaxLength &&
                                (uri.Host.Contains(".") || text.Contains("://") || text.StartsWith("//",StringComparison.Ordinal)) ->
                    stop()
                    input.Text <- text
                    if input.GetLineFromCharIndex(input.TextLength)<4 then input.SelectionStart <- input.TextLength
                    get.Enabled <- true
                    get.PerformClick()
                    true
                | None when text.Length<=input.MaxLength && (text.Contains("://") || text.Contains(".") || text.StartsWith("[")) ->
                    stop()
                    input.Text <- text
                    display (tr Strings.TabMenu.invalidWebsite) None
                    true
                | _ -> false
            let pasteContent() =
                let show message art =
                    stop()
                    input.Clear()
                    input.ClearUndo()
                    display (tr message) art
                    true
                let preview source = function
                    | Some art ->
                        sourceName <- source
                        show Strings.TabMenu.imageAddress (Some art)
                    | None -> show Strings.TabMenu.imageUnavailable None
                try
                    let data = clipboard()
                    if isNull data then false else
                    // Browsers often include both a bitmap and a PNG with the original alpha.
                    let png =
                        match data.GetData("PNG",false) with
                        | :? MemoryStream as stream when stream.Length<=int64 WebsiteIcons.imageLimit ->
                            WebsiteIcons.fromBytes (stream.ToArray())
                        | :? (byte[]) as bytes -> WebsiteIcons.fromBytes bytes
                        | _ -> None
                    match png with
                    | Some _ -> preview "clipboard" png
                    | None ->
                        match data.GetData(DataFormats.Bitmap) with
                        | :? Image as bitmap ->
                            use image = bitmap
                            preview "clipboard" (WebsiteIcons.fromBitmap image)
                        | _ ->
                            match data.GetData(DataFormats.UnicodeText) with
                            | :? string as value ->
                                let text = value.Trim()
                                if text.StartsWith("data:image/svg+xml",StringComparison.OrdinalIgnoreCase) then
                                    match WebsiteIcons.fromBase64 text with
                                    | Some art -> preview "base64" (Some art)
                                    | None -> show Strings.TabMenu.svgUnsupported None
                                elif WebsiteIcons.isEncodedImage text then preview "base64" (WebsiteIcons.fromBase64 text)
                                else pasteAddress text
                            | _ -> false
                with _ -> show Strings.TabMenu.imageUnavailable None
            input.PasteContent <- pasteContent
            form.KeyPreview <- true
            form.KeyDown.Add(fun e ->
                if (e.KeyData=(Keys.Control ||| Keys.V) || e.KeyData=(Keys.Shift ||| Keys.Insert)) then
                    e.SuppressKeyPress <- true
                    input.Focus() |> ignore
                    input.Paste())
            get.Click.Add(fun _ ->
                match WebsiteIcons.imageAddress input.Text with
                | None -> display (tr Strings.TabMenu.invalidWebsite) None
                | Some site ->
                    stop()
                    input.ClearUndo()
                    let request = new CancellationTokenSource(TimeSpan.FromSeconds 12.)
                    let token = request.Token
                    pending <- request
                    display (tr Strings.TabMenu.fetchingIcon) None
                    let complete failure (result:WebsiteIcons.Artwork option) =
                        try
                            form.BeginInvoke(Action(fun () ->
                                // Editing the address or closing the dialog invalidates the old response.
                                if obj.ReferenceEquals(pending,request) && not form.IsDisposed then
                                    pending <- null
                                    request.Dispose()
                                    match result with
                                    | Some data when not token.IsCancellationRequested ->
                                        let name =
                                            if data.direct && Path.HasExtension site.AbsolutePath then Uri.UnescapeDataString(Path.GetFileName site.AbsolutePath)
                                            else site.Host
                                        sourceName <- "name:" + String.Concat(name |> Seq.filter (Char.IsControl >> not))
                                        display site.Authority (Some data)
                                        ok.Focus() |> ignore
                                    | _ -> display (tr failure) None)) |> ignore
                        with :? InvalidOperationException -> ()
                    let failed = function
                        | WebsiteIcons.BlockedAddress -> complete Strings.TabMenu.invalidWebsite None
                        | WebsiteIcons.ImageFailure WebsiteIcons.UnsupportedSvg -> complete Strings.TabMenu.svgUnsupported None
                        | WebsiteIcons.ImageFailure WebsiteIcons.UnsupportedWebP -> complete Strings.TabMenu.webpUnsupported None
                        | WebsiteIcons.ImageFailure WebsiteIcons.Invalid -> complete Strings.TabMenu.imageUnavailable None
                        | _ -> complete Strings.TabMenu.websiteUnavailable None
                    Async.StartWithContinuations(async { do! Async.SwitchToThreadPool()
                                                         return! fetch site token },
                                                 complete Strings.TabMenu.websiteUnavailable,failed,failed))
            ok.Click.Add(fun _ ->
                let save ((art:WebsiteIcons.Artwork),_,_) =
                    let choice =
                        if art.direct then WebsiteIcons.DirectImage
                        else (buttons |> List.find(fun button -> button.Checked)).Choice
                    crop.Selected(art) |> Option.bind (WebsiteIcons.save folder choice)
                match picture |> Option.bind save with
                | Some path ->
                    GroupIconFile.recordName path sourceName
                    form.Close()
                    apply path
                | None -> Alert.show AlertKind.Error title (tr Strings.TabMenu.iconSaveFailed))
            cancel.Click.Add(fun _ -> form.Close())
            ThemeBinding.watch form (fun () -> SettingsUi.apply form; crop.Invalidate())
            form.Shown.Add(fun _ -> resizePicker(); input.Focus() |> ignore)
            form.Disposed.Add(fun _ ->
                stop()
                clearPreview())
            // Keep the picker visible without disabling the browser.
            try form.Show()
            with _ -> form.Dispose(); reraise()
