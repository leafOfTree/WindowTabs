namespace Bemo

open System
open System.Drawing
open System.IO
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Forms

module internal TabImageOptions =
    let layouts = [|RepeatImage,Strings.Themes.imageTile;AcrossStrip,Strings.Themes.imageStrip
                    ActiveOnlyImage,Strings.Themes.imageActive;EachTab,Strings.Themes.imageEach|]
    let caption layout = layouts |> Array.find (fst >> (=) layout) |> snd |> tr
    let aspect = function RepeatImage -> None | AcrossStrip -> Some 18.0 | ActiveOnlyImage | EachTab -> Some 6.0

/// The source file lives only for the lifetime of this dialog. Changing layout or
/// cancelling a replacement must not change the editor's draft.
type TabImagePicker(dark:bool,variant:TabThemeVariant,indicator:string,
                    ?fetch:Uri -> CancellationToken -> Async<byte[] option>, ?clipboard:unit -> IDataObject,
                    ?settings:ISettings) as this =
    inherit Form()
    let d = Dpi.scale
    let maxSize = 32*1024*1024
    let download = defaultArg fetch (WebsiteIcons.fetchImage maxSize)
    let clipboard = defaultArg clipboard Clipboard.GetDataObject
    let mutable pending : CancellationTokenSource = null
    let choose = ThemeUi.button "theme-image-choose" (tr Strings.TabMenu.chooseTabIconFile)
    let paste = ThemeUi.button "theme-image-paste" (tr Strings.Themes.imagePaste)
    let prompt = tr Strings.Themes.imageUrl
    let address = new ImageAddressBox(prompt,Name="theme-image-url",AccessibleName=prompt,
                                      MaxLength=8192,Multiline=false,WordWrap=false)
    let input = new SettingsTextInput(address)
    let load = ThemeUi.button "theme-image-load" (tr Strings.Themes.imageLoad)
    let caption = ThemeUi.label (tr Strings.Themes.imageLayout)
    let modes = TabImageOptions.layouts
    let placement = ThemeUi.choice "theme-image-layout" caption.Text (modes |> Array.map (snd >> tr))
    let crop = new ImageCropControl(false,Name="theme-image-crop",Visible=false)
    let drop = ThemeUi.label (tr Strings.Themes.imageDrop)
    let hint = ThemeUi.label ""
    let preview = new Panel(Name="theme-image-preview",AccessibleName=tr Strings.Themes.preview,Tag="surface")
    let zoomButton name sign label =
        new SettingsActionButton(Name=name,Sign=sign,Text=string sign,AccessibleName=tr label)
    let smaller = zoomButton "theme-image-minus" '−' Strings.Themes.imageZoomOut
    let larger = zoomButton "theme-image-plus" '+' Strings.Themes.imageZoomIn
    let scale = ThemeUi.label ""
    let fit = ThemeUi.button "theme-image-fit" (tr Strings.Themes.imageFit)
    let accept = ThemeUi.button "theme-image-ok" (tr Strings.Common.ok)
    let cancel = ThemeUi.button "theme-image-cancel" (tr Strings.Common.cancel)
    let mutable result = None
    let mutable initial : TabImage option = None
    let mutable selections = Map.empty
    let mutable mode = RepeatImage
    let layout() =
        let pad = d 18
        let w,h = this.ClientSize.Width,this.ClientSize.Height
        let width = w-2*pad
        let buttonH = d 34
        // On a short work area at high DPI even the minimum size can be clipped.
        // Reclaim padding for the crop area before shrinking any controls.
        let gap n = d (if h<d 360 then 6 else n)
        choose.SetBounds(pad,gap 14,choose.PreferredSize.Width,buttonH)
        paste.SetBounds(choose.Right+d 8,choose.Top,paste.PreferredSize.Width,buttonH)
        let start = w-pad-load.PreferredSize.Width
        let compact = start-paste.Right<d 208
        let left = if compact then pad else paste.Right+d 16
        let top = if compact then choose.Bottom+d 8 else choose.Top
        load.SetBounds(start,top,load.PreferredSize.Width,buttonH)
        input.SetBounds(left,top,max 1 (start-d 8-left),buttonH)
        let y = h-buttonH-gap 16
        ThemeUi.placeRight (w-pad) y buttonH [cancel;accept] |> ignore
        smaller.SetBounds(pad,y,buttonH,buttonH)
        scale.SetBounds(smaller.Right,y,d 62,buttonH)
        larger.SetBounds(scale.Right,y,buttonH,buttonH)
        fit.SetBounds(larger.Right+d 8,y,fit.PreferredSize.Width,buttonH)
        preview.SetBounds(pad,y-d 54-gap 15,width,d 54)
        let line = preview.Top-buttonH-gap 10
        let modeWidth = min (d 184) (width/3)
        placement.SetBounds(w-pad-modeWidth,line,modeWidth,buttonH)
        let labelWidth = min (width/4) (caption.PreferredWidth+d 4)
        caption.SetBounds(placement.Left-d 10-labelWidth,line,labelWidth,buttonH)
        hint.SetBounds(pad,line,max 1 (caption.Left-d 12-pad),buttonH)
        let cropTop = load.Bottom+gap 12
        let box = Rectangle(pad,cropTop,width,max 1 (line-gap 10-cropTop))
        crop.Bounds <- box
        drop.Bounds <- box
        preview.Invalidate()
    let feedback error text =
        let colors = SettingsColors.current()
        hint.Text <- text
        hint.ForeColor <- if error then colors.error else colors.muted
        hint.Visible <- text<>""
    let zoomHint() =
        if crop.Source.IsNone then ""
        elif crop.Zoom>1. then tr Strings.Themes.imagePan
        else tr Strings.Themes.imageCrop
    let updateZoom() =
        for control in [smaller :> Control;scale;larger;fit] do control.Visible <- crop.Source.IsSome
        scale.Text <- crop.Zoom.ToString("0.##")+"×"
        smaller.Enabled <- crop.Zoom>1.
        larger.Enabled <- crop.CanZoomIn
        fit.Enabled <- smaller.Enabled
        if isNull pending then feedback false (zoomHint())
    let ready() =
        accept.Enabled <- crop.Source.IsSome
        load.Enabled <- not (String.IsNullOrWhiteSpace address.Text)
        feedback false (zoomHint())
    let stop() =
        let request = pending
        pending <- null
        if not (isNull request) then
            request.Cancel()
            request.Dispose()
    let setSource bytes ratio =
        crop.LoadSource(Some bytes,ratio)
        initial <- None
        selections <- Map.empty
        drop.Visible <- false
        ready()
        crop.Focus() |> ignore
        preview.Invalidate()
    let showImage bytes =
        if Array.isEmpty bytes || bytes.Length>maxSize then invalidArg "bytes" "Image is empty or too large."
        setSource bytes (TabImageOptions.aspect mode)
    let report() = feedback true (tr Strings.Themes.imageError)
    let attempt action =
        try action() with
        | :? IOException | :? UnauthorizedAccessException | :? Security.SecurityException
        | :? ArgumentException | :? OutOfMemoryException | :? ExternalException -> report()
    let replace action =
        stop()
        address.Clear()
        address.ClearUndo()
        ready()
        attempt action
    let loadFile path =
        use stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)
        if stream.Length>int64 maxSize then report() else
        use reader = new BinaryReader(stream)
        showImage (reader.ReadBytes(int stream.Length))
    let loadAddress() =
        stop()
        ready()
        match WebsiteIcons.imageAddress address.Text with
        | None -> feedback true (tr Strings.TabMenu.invalidWebsite)
        | Some site ->
            let request = new CancellationTokenSource(TimeSpan.FromSeconds 12.)
            let token = request.Token
            pending <- request
            accept.Enabled <- false
            load.Enabled <- false
            feedback false (tr Strings.Themes.imageLoading)
            let complete message result =
                try
                    this.BeginInvoke(Action(fun () ->
                        // A newer paste, a file selection or closing the picker wins.
                        if obj.ReferenceEquals(pending,request) && not this.IsDisposed then
                            pending <- null
                            request.Dispose()
                            ready()
                            match result with
                            | Some bytes when not token.IsCancellationRequested -> attempt(fun () -> showImage bytes)
                            | _ -> feedback true (tr message))) |> ignore
                with :? InvalidOperationException -> ()
            let failed = function
                | WebsiteIcons.BlockedAddress -> complete Strings.TabMenu.invalidWebsite None
                | _ -> complete Strings.Themes.imageLinkError None
            Async.StartWithContinuations(async { do! Async.SwitchToThreadPool()
                                                 return! download site token },
                                         complete Strings.Themes.imageLinkError,failed,failed)
    let pasteText inAddress (text:string) =
        let value = text.Trim()
        if WebsiteIcons.isEncodedImage value then
            replace(fun () ->
                match WebsiteIcons.imageBytes maxSize value with
                | Some bytes -> showImage bytes
                | None -> report())
            true
        elif not inAddress then
            if value.Length<=address.MaxLength &&
               (value.Contains("://") || value.Contains(".") || value.StartsWith("//",StringComparison.Ordinal)) then
                address.Text <- value
                address.SelectionStart <- address.TextLength
                loadAddress()
            else feedback true (tr Strings.TabMenu.invalidWebsite)
            true
        elif (address.TextLength=0 || address.SelectionLength=address.TextLength) &&
             value.Length<=address.MaxLength &&
             (value.Contains("://") || value.Contains(".") || value.StartsWith("//",StringComparison.Ordinal)) &&
             (WebsiteIcons.imageAddress value).IsSome then
            address.Text <- value
            address.SelectionStart <- address.TextLength
            loadAddress()
            true
        else false
    let loadData inAddress (data:IDataObject) =
        try
            if isNull data then
                if inAddress then false else report(); true
            else
                // Browsers often publish PNG alongside an opaque fallback bitmap.
                let png =
                    ["PNG";"image/png"] |> List.tryPick(fun format ->
                        if not (data.GetDataPresent(format,false)) then None else
                        match data.GetData(format,false) with
                        | :? MemoryStream as stream when stream.Length<=int64 maxSize -> Some(stream.ToArray())
                        | :? (byte[]) as bytes when bytes.Length<=maxSize -> Some bytes
                        | _ -> None)
                match png with
                | Some bytes -> replace(fun () -> showImage bytes); true
                | None ->
                    match data.GetData(DataFormats.FileDrop) with
                    | :? (string[]) as files when files.Length>0 -> replace(fun () -> loadFile files.[0]); true
                    | _ ->
                        match data.GetData(DataFormats.Bitmap) with
                        | :? Image as source ->
                            use image = source
                            replace(fun () ->
                                use buffer = new MemoryStream()
                                image.Save(buffer,Imaging.ImageFormat.Png)
                                if buffer.Length>int64 maxSize then report() else showImage (buffer.ToArray()))
                            true
                        | _ ->
                            match data.GetData(DataFormats.UnicodeText) with
                            | :? string as text -> pasteText inAddress text
                            | _ -> if inAddress then false else report(); true
        with
        | :? IOException | :? UnauthorizedAccessException | :? Security.SecurityException
        | :? ArgumentException | :? OutOfMemoryException | :? ExternalException -> report(); true
    let pasteContent() = loadData false (clipboard()) |> ignore
    let selected preview (bitmap:Bitmap) =
        match initial with
        | Some image when crop.Selection=Rectangle(Point.Empty,bitmap.Size) ->
            if mode=AcrossStrip then image else image.WithoutSide()
        | _ -> TabImage.FromRegion(bitmap,crop.Selection,preview)
    do
        this.SuspendLayout()
        this.Name <- "theme-image-picker"
        ThemeUi.setup this (tr Strings.TabMenu.customImage) (Size(d 780,d 560)) 510 388
        this.AllowDrop <- true
        this.AcceptButton <- accept
        this.CancelButton <- cancel
        accept.Kind <- SettingsButtonKind.Primary
        accept.Enabled <- false
        load.Enabled <- false
        cancel.Kind <- SettingsButtonKind.Subtle
        cancel.DialogResult <- DialogResult.Cancel
        caption.TextAlign <- ContentAlignment.MiddleRight
        drop.Name <- "theme-image-drop"
        drop.Tag <- "surface"
        drop.Cursor <- Cursors.Hand
        drop.TextAlign <- ContentAlignment.MiddleCenter
        hint.Name <- "theme-image-status"
        crop.AccessibleName <- tr Strings.Themes.imageCrop
        hint.Tag <- "muted"
        hint.Visible <- false
        hint.Font <- ThemeUi.smallFont()
        scale.Name <- "theme-image-scale"
        scale.TextAlign <- ContentAlignment.MiddleCenter
        this.Controls.AddRange([|choose;paste;input;load;drop;crop;hint;caption;placement;preview
                                 smaller;scale;larger;fit;cancel;accept|])
        let zoom action =
            action()
            crop.Focus() |> ignore
        smaller.Click.Add(fun _ -> zoom (fun () -> crop.ZoomBy 0.8))
        larger.Click.Add(fun _ -> zoom (fun () -> crop.ZoomBy 1.25))
        fit.Click.Add(fun _ -> zoom crop.FitImage)
        crop.ZoomChanged.Add(updateZoom)
        updateZoom()
        preview.Paint.Add(fun e ->
            let draft =
                match crop.Source with
                | Some image -> {variant with fill=ImageSpec(selected true image,mode)}
                | None -> variant
            let render =
                match settings with
                | Some current -> TabThemePreview.renderCurrent current dark
                | None -> TabThemePreview.render dark JoinedTabs
            use bitmap = render indicator TabThemePreview.States (max 1 (preview.Width-d 20)) (ThemeRegistry.resolve dark draft)
            TabThemePreview.draw e.Graphics preview.ClientRectangle bitmap)
        crop.SelectionChanged.Add(fun () -> preview.Invalidate())
        placement.SelectedIndexChanged.Add(fun _ ->
            if placement.SelectedIndex>=0 then
                let next = fst modes.[placement.SelectedIndex]
                // Changing placement alone must not keep shrinking a previously saved crop.
                if initial.IsNone && crop.Source.IsSome && TabImageOptions.aspect mode<>TabImageOptions.aspect next then
                    selections <- Map.add (TabImageOptions.aspect mode) (crop.Aspect,crop.Selection) selections
                    match Map.tryFind (TabImageOptions.aspect next) selections with
                    | Some(ratio,box) -> crop.RestoreSelection(ratio,box)
                    | None ->
                        match TabImageOptions.aspect next with
                        | Some ratio -> crop.Aspect <- ratio
                        | None ->
                            let size = crop.Source.Value.Size
                            crop.RestoreSelection(float size.Width/float size.Height,Rectangle(Point.Empty,size))
                mode <- next
                preview.Invalidate())
        choose.Click.Add(fun _ ->
            let pattern = "*.png;*.jpg;*.jpeg;*.bmp;*.gif"
            let filter = Localization.plain Strings.TabMenu.imageAddress+" ("+pattern+")|"+pattern
            use dialog = new OpenFileDialog(Title=choose.Text.TrimEnd('…'),Filter=filter,RestoreDirectory=true)
            if dialog.ShowDialog(this)=DialogResult.OK then replace (fun () -> loadFile dialog.FileName))
        paste.Click.Add(fun _ -> pasteContent())
        address.PasteContent <- fun () -> loadData true (clipboard())
        address.TextChanged.Add(fun _ -> stop(); ready())
        load.Click.Add(fun _ -> loadAddress())
        drop.Click.Add(fun _ -> choose.PerformClick())
        this.DragEnter.Add(fun e ->
            if [DataFormats.FileDrop;DataFormats.Bitmap;DataFormats.UnicodeText;"PNG";"image/png"]
               |> List.exists(fun format -> e.Data.GetDataPresent(format)) then
                e.Effect <- DragDropEffects.Copy)
        this.DragDrop.Add(fun e -> loadData false e.Data |> ignore)
        this.FormClosed.Add(fun _ -> stop())
        this.Disposed.Add(fun _ -> stop())
        accept.Click.Add(fun _ ->
            crop.Source |> Option.iter(fun source ->
                attempt (fun () ->
                    result <- Some(ImageSpec(selected false source,mode))
                    this.DialogResult <- DialogResult.OK)))
        this.SizeChanged.Add(fun _ -> layout())
        ThemeUi.bind this layout
        this.ResumeLayout(false)
        layout()
        match variant.fill with
        | ImageSpec(image,placementMode) ->
            placement.SelectedIndex <- modes |> Array.findIndex (fst >> (=) placementMode)
            setSource (Convert.FromBase64String image.Png) None
            initial <- Some image
        | _ -> ()

    override _.ProcessCmdKey(msg:byref<Message>,keys:Keys) =
        if not address.Focused && (keys=(Keys.Control ||| Keys.V) || keys=(Keys.Shift ||| Keys.Insert)) then
            pasteContent()
            true
        elif keys=Keys.Enter && address.Focused then
            load.PerformClick()
            true
        else base.ProcessCmdKey(&msg,keys)

    member _.Selected = result
