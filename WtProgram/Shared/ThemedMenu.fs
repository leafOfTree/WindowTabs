namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open System.Runtime.InteropServices

/// Windows 11 rounds a popup with smooth corners, outlines it and, with a drop shadow, gives it
/// the soft shadow of its own menus; a region's corners are jagged. Windows 10 has none of this,
/// so its popups keep their region.
module SystemCorners =
    let supported =
        lazy (try
                  use key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")
                  match Int32.TryParse(string (key.GetValue("CurrentBuild"))) with
                  | true,build -> build>=22000
                  | _ -> false
              with _ -> false)

    /// The popup outlined in `border`; false where Windows cannot, which keeps the region.
    let round (hwnd:IntPtr) (border:Color) =
        supported.Value &&
        (let mutable corner = 2 // DWMWCP_ROUND
         DwmApi.DwmSetWindowAttribute(hwnd,33,&corner,4)=0) &&
        (let mutable color = ColorTranslator.ToWin32(border)
         DwmApi.DwmSetWindowAttribute(hwnd,34,&color,4) |> ignore
         true)

    /// Rounded each time it has a window, as WinForms makes a new one for some property changes,
    /// and without making one early; true where Windows can, so the caller keeps no region.
    let keep (control:Control) (border:unit -> Color) =
        if supported.Value then
            control.HandleCreated.Add(fun _ -> round control.Handle (border()) |> ignore)
            if control.IsHandleCreated then round control.Handle (border()) |> ignore
        supported.Value

    /// The class style that gives a rounded popup its shadow on Windows 11; on Windows 10 it
    /// gave a hard one offset to the bottom right, so none there.
    let shadowClassStyle() = if supported.Value then 0x00020000 else 0

module MenuShape =
    let outline width height =
        let path = new Drawing2D.GraphicsPath()
        let diameter = float32(min (Dpi.scale 12) (min (width-1) (height-1)))
        let right,bottom = float32(width-1),float32(height-1)
        if diameter>0.0f then
            path.AddArc(0.0f,0.0f,diameter,diameter,180.0f,90.0f)
            path.AddArc(right-diameter,0.0f,diameter,diameter,270.0f,90.0f)
            path.AddArc(right-diameter,bottom-diameter,diameter,diameter,0.0f,90.0f)
            path.AddArc(0.0f,bottom-diameter,diameter,diameter,90.0f,90.0f)
            path.CloseFigure()
        path

module SettingsPopupShadowPixels =
    /// Around a popup whose corners are rounded by `corner` logical pixels: the halo's inside
    /// follows them, so none of it falls on the popup's own corners.
    let createRounded dpi width height corner =
        let padding = Dpi.scaleAt dpi 6
        let w,h = width+padding*2,height+padding*2
        let radius = min (min width height/2) (Dpi.scaleAt dpi corner)
        let sigma = float (max 1 (Dpi.scaleAt dpi 2))
        let pixels = Array.zeroCreate<byte> (w*h*4)
        // The whole interior is transparent. Only a corner needs distances in
        // two dimensions. Mirror it and reuse the straight edges on every side.
        let alpha distance =
            if distance<0.0 then 0uy
            else byte(Math.Round(22.0*exp(-distance*distance/(2.0*sigma*sigma))))
        let edge = Array.init padding (fun i -> alpha (float(padding-i)-0.5))
        let band = padding+radius
        for y in 0..band-1 do
            let dy = float(band-y)-0.5
            let row = y*w*4
            for x in 0..band-1 do
                let dx = float(band-x)-0.5
                let a = alpha (sqrt(dx*dx+dy*dy)-float radius)
                pixels.[row+x*4+3] <- a
                pixels.[row+(w-x)*4-1] <- a
            if y<padding then
                for x in band..w-band-1 do pixels.[row+x*4+3] <- edge.[y]
            Buffer.BlockCopy(pixels,row,pixels,(h-1-y)*w*4,w*4)
        for y in band..h-band-1 do
            let row = y*w*4
            for x in 0..padding-1 do
                pixels.[row+x*4+3] <- edge.[x]
                pixels.[row+(w-x)*4-1] <- edge.[x]
        pixels
    /// For the settings dropdowns, with their 10px corners.
    let create dpi width height = createRounded dpi width height 10

/// A click-through halo with no directional offset; owned by the popup's lifetime. The settings
/// popups use it, and the tab menu where Windows 10 has no soft shadow of its own for menus.
/// `corner` is the popup's corner radius in logical pixels, 10 as the settings dropdowns'.
/// `body` is the part of the owner it surrounds, where that is not all of it, such as a bubble's
/// body without its arrow. `shape` is the owner's own outline, in its coordinates, where it
/// reaches past the body: the halo sits over the owner, so none of it is painted there, or a
/// bubble's arrow came out shaded by it.
type SettingsPopupShadow(owner:Control, ?corner:int, ?body:unit -> Rectangle, ?shape:unit -> Drawing2D.GraphicsPath) =
    let os = OS()
    let corner = defaultArg corner 10
    let body() = match body with Some part -> part() | None -> Rectangle(Point.Empty,owner.Size)
    let shadowPadding dpi = Dpi.scaleAt dpi 6
    let helper = os.createWindow (fun message -> message.def()) WindowsStyles.WS_POPUP
                    (WindowsExtendedStyles.WS_EX_LAYERED ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
                     WindowsExtendedStyles.WS_EX_NOACTIVATE ||| WindowsExtendedStyles.WS_EX_TRANSPARENT)
    let window = os.windowFromHwnd(helper.hwnd)
    /// The halo of the last size, kept: a notice moves it on every frame of its slide. Not with
    /// a shape, which may move within the same size, as a bubble's arrow does.
    let mutable cached : (int * int * int * Bitmap) option = None
    let bitmapFor dpi width height =
        let padding = shadowPadding dpi
        match cached with
        | Some(w,h,d,bitmap) when w=width && h=height && d=dpi && shape.IsNone -> bitmap
        | _ ->
            cached |> Option.iter(fun (_,_,_,old) -> old.Dispose())
            let w,h = width+padding*2,height+padding*2
            let pixels = SettingsPopupShadowPixels.createRounded dpi width height corner
            shape |> Option.iter(fun shape ->
                use path = shape()
                use region = new Region(path)
                let part = body()
                use toHalo = new Drawing2D.Matrix()
                toHalo.Translate(float32(padding-part.X),float32(padding-part.Y))
                for scan in region.GetRegionScans(toHalo) do
                    for y in max 0 (int scan.Top)..min (h-1) (int scan.Bottom-1) do
                        for x in max 0 (int scan.Left)..min (w-1) (int scan.Right-1) do
                            pixels.[(y*w+x)*4+3] <- 0uy)
            let bitmap = new Bitmap(w,h,Imaging.PixelFormat.Format32bppArgb)
            let data = bitmap.LockBits(Rectangle(0,0,w,h),Imaging.ImageLockMode.WriteOnly,Imaging.PixelFormat.Format32bppArgb)
            try
                for y in 0..h-1 do Marshal.Copy(pixels,y*w*4,IntPtr.Add(data.Scan0,y*data.Stride),w*4)
            finally bitmap.UnlockBits(data)
            cached <- Some(width,height,dpi,bitmap)
            bitmap
    do window.setParent(os.windowFromHwnd(owner.Handle))
    /// Around the owner where it is now, as see-through as the owner while it fades.
    member _.Show(?opacity:float) =
        let alpha = byte(Math.Round(255.0*max 0.0 (min 1.0 (defaultArg opacity 1.0))))
        let part = body()
        let dpi = Dpi.value()
        let padding = shadowPadding dpi
        Win32Helper.UpdateLayeredWindow(helper.hwnd,Point(owner.Left+part.X-padding,owner.Top+part.Y-padding),bitmapFor dpi part.Width part.Height,alpha)
        window.showNoActivate()
    member _.Hide() = window.hide()
    /// Whether the halo last shown paints anything at a point in the owner's coordinates.
    member _.Covers(point:Point) =
        match cached with
        | Some(_,_,dpi,bitmap) ->
            let padding = shadowPadding dpi
            let part = body()
            let x,y = point.X-part.X+padding,point.Y-part.Y+padding
            x>=0 && y>=0 && x<bitmap.Width && y<bitmap.Height && bitmap.GetPixel(x,y).A>0uy
        | None -> false
    interface IDisposable with
        member _.Dispose() =
            cached |> Option.iter(fun (_,_,_,bitmap) -> bitmap.Dispose())
            cached <- None
            (helper :?> IDisposable).Dispose()

/// The tick a menu gives its chosen item. Drawn as a stroke rather than the icon font's check,
/// whose hairline at a menu's size read fainter than the text beside it.
module MenuTick =
    /// The tick's em, the box it is drawn in.
    let size() = Dpi.scale 12
    let draw = MenuImages.drawTick

/// Paint every surface explicitly so nested menus never inherit the light system renderer.
type ThemeMenuRenderer(p:SettingsPalette) =
    inherit ToolStripProfessionalRenderer()
    let mutable pointerMenu : ToolStrip = null
    let mutable pointer = Point.Empty
    let highlighted (item:ToolStripItem) =
        if not (isNull pointerMenu) && item.Owner=pointerMenu then item.Bounds.Contains pointer
        else item.Selected
    let fill (g:Graphics) color (rect:Rectangle) =
        use brush = new SolidBrush(color)
        g.FillRectangle(brush,rect)
    let textColor (item:ToolStripItem) =
        if not item.Enabled then p.disabledText
        elif SystemInformation.HighContrast && highlighted item then SystemColors.HighlightText
        else p.text
    /// A focused editor can suppress ToolStripItem.Selected. Keep the pointer
    /// position across row rebuilds without moving focus or the text caret.
    member internal _.TrackInputMenu(menu:ToolStrip) =
        let clear() =
            if pointerMenu=menu then
                pointerMenu <- null
                menu.Invalidate()
        // ToolStrip sends moves over an item to that item in its local coordinates.
        let track (row:ToolStripItem) =
            row.MouseMove.Add(fun e ->
                let bounds = row.Bounds
                let changed = pointerMenu<>menu || not (bounds.Contains pointer)
                pointerMenu <- menu
                pointer <- Point(bounds.Left+e.X,bounds.Top+e.Y)
                if changed then menu.Invalidate())
        for row in menu.Items |> Seq.cast<ToolStripItem> do track row
        menu.ItemAdded.Add(fun e -> track e.Item)
        menu.MouseMove.Add(fun _ -> clear())
        menu.MouseLeave.Add(fun _ -> clear())
        menu.KeyDown.Add(fun _ -> clear())
        menu.VisibleChanged.Add(fun _ -> if not menu.Visible then clear())
    override _.OnRenderToolStripBackground(e) = fill e.Graphics p.surface e.AffectedBounds
    override _.OnRenderImageMargin(e) = fill e.Graphics p.surface e.AffectedBounds
    /// Windows 11 draws the outline itself, with the menu's rounded corners and shadow.
    member val DrawsOutline = true with get,set
    /// Blank images that only hold a menu's gutter open: drawn as nothing, ticked as no image.
    member val Placeholders = Collections.Generic.HashSet<Image>(HashIdentity.Reference) with get
    member private this.isPlaceholder (image:Image) = not (isNull image) && this.Placeholders.Contains image
    override this.OnRenderToolStripBorder(e) =
        if this.DrawsOutline then
            use pen = new Pen(p.border)
            use path = MenuShape.outline e.ToolStrip.Width e.ToolStrip.Height
            let smoothing = e.Graphics.SmoothingMode
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            e.Graphics.DrawPath(pen,path)
            e.Graphics.SmoothingMode <- smoothing
    override _.OnRenderMenuItemBackground(e) =
        fill e.Graphics (if e.Item.Enabled && highlighted e.Item then p.selection else p.surface) (Rectangle(Point.Empty,e.Item.Size))
    /// Marks a note's item, drawn inset under the item it is about.
    static member noteTag = box "note"
    static member noteInset = Dpi.scale 14
    static member inlineWidth (image:Image) = image.Width + Dpi.scale 6
    /// The ink of a chosen item's tick: the accent, or the text's where the item cannot be taken.
    member private _.tickInk (item:ToolStripItem) =
        if not item.Enabled || SystemInformation.HighContrast then textColor item else p.accentText
    /// The gutter every themed menu keeps, wide enough for a tab colour swatch, so labels start
    /// at one place from menu to menu.
    static member gutterSize() = Size(Dpi.scale 24,Dpi.scale 16)
    static member menuFont() =
        new Font(SystemFonts.MenuFont.FontFamily, (SystemFonts.MenuFont.Size+1.0f) * float32(Dpi.value()) / float32(Dpi.system()))
    override _.OnRenderItemText(e) =
        let isNote = obj.ReferenceEquals(e.Item.Tag,ThemeMenuRenderer.noteTag)
        e.TextColor <- if isNote && not SystemInformation.HighContrast then p.muted else textColor e.Item
        // Keep the shortcut column fixed while bringing every label closer to its glyph.
        let label = e.TextFormat &&& TextFormatFlags.Right = enum<TextFormatFlags>(0)
        if not label && e.Item.Font.Bold then e.TextFont <- e.ToolStrip.Font
        if label then
            let r = e.TextRectangle
            let inset = Dpi.scale 10 - (if isNote then ThemeMenuRenderer.noteInset else 0)
            let offset =
                match e.Item.Tag with
                | :? Font as face ->
                    e.TextFont <- face
                    0
                | :? Image as image ->
                    // Match the leading padding of the text drawn by TextRenderer.
                    let x = r.X-inset+e.Item.Font.Height/6
                    e.Graphics.DrawImageUnscaled(image,x,(e.Item.Height-image.Height)/2)
                    ThemeMenuRenderer.inlineWidth image
                | _ -> 0
            // The item already reserves the preview width in its right padding.
            e.TextRectangle <- Rectangle(r.X-inset+offset,r.Y,r.Width+inset,r.Height)
        base.OnRenderItemText(e)
    /// A submenu's arrow as a chevron in the tick's stroke, as Windows 11 draws it, in place of
    /// the renderer's small filled triangle.
    override _.OnRenderArrow(e) =
        let state = e.Graphics.Save()
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        e.Graphics.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
        use pen = new Pen(textColor e.Item,float32(Dpi.scaleF 1.5))
        pen.StartCap <- Drawing2D.LineCap.Round
        pen.EndCap <- Drawing2D.LineCap.Round
        pen.LineJoin <- Drawing2D.LineJoin.Round
        let r = e.ArrowRectangle
        let cx,cy = float32 r.X+float32 r.Width/2.0f,float32 r.Y+float32 r.Height/2.0f
        let half = float32(Dpi.scaleF 3.5)
        e.Graphics.DrawLines(pen,[|PointF(cx-half/2.0f,cy-half);PointF(cx+half/2.0f,cy);PointF(cx-half/2.0f,cy+half)|])
        e.Graphics.Restore(state)
    override this.OnRenderItemImage(e) =
        if not(isNull e.Image) && not (this.isPlaceholder e.Image) then
            if e.Item.Enabled then e.Graphics.DrawImage(e.Image,e.ImageRectangle)
            else ControlPaint.DrawImageDisabled(e.Graphics,e.Image,e.ImageRectangle.X,e.ImageRectangle.Y,p.surface)
    override _.OnRenderSeparator(e) =
        let color =
            if SystemInformation.HighContrast then p.border
            else
                let blend border muted = (4*int border+int muted)/5
                Color.FromArgb(blend p.border.R p.muted.R,blend p.border.G p.muted.G,blend p.border.B p.muted.B)
        use pen = new Pen(color)
        let y = (e.Item.Height-1)/2
        let inset = Dpi.scale 8
        if String.IsNullOrEmpty(e.Item.Text) then
            e.Graphics.DrawLine(pen,inset,y,e.Item.Width-inset,y)
        else
            let flags = TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix
            let width = TextRenderer.MeasureText(e.Graphics,e.Item.Text,e.Item.Font,Size.Empty,flags).Width
            let left = (e.Item.Width-width)/2
            let right = left+width
            if left-inset>inset then e.Graphics.DrawLine(pen,inset,y,left-inset,y)
            if right+inset<e.Item.Width-inset then e.Graphics.DrawLine(pen,right+inset,y,e.Item.Width-inset,y)
            TextRenderer.DrawText(e.Graphics,e.Item.Text,e.Item.Font,Rectangle(Point.Empty,e.Item.Size),
                                  (if SystemInformation.HighContrast then p.text else p.muted),flags)
    /// The tick in the gutter of a chosen item without an image; one with an image carries its
    /// own mark on the image.
    override this.OnRenderItemCheck(e) =
        if isNull e.Item.Image || this.isPlaceholder e.Item.Image then
            let r = e.ImageRectangle
            let em = float32(MenuTick.size())
            let box = RectangleF(float32 r.X+(float32 r.Width-em)/2.0f,float32 r.Y+(float32 r.Height-em)/2.0f,em,em)
            MenuTick.draw e.Graphics box (this.tickInk e.Item)

/// A window list has one icon per row and a separate tick flush with the right edge.
type private StackMenuRenderer(p:SettingsPalette) =
    inherit ThemeMenuRenderer(p)

    static member private textLeft = Dpi.scale 36
    static member private textInsets = StackMenuRenderer.textLeft+Dpi.scale 34

    /// Keep a short list aligned with its tab. A long name can widen the list up to
    /// the room beside the strip, with a limit for titles such as full document paths.
    static member fit (menu:ContextMenuStrip) tabWidth room =
        let flags = TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding
        let rows =
            menu.Items |> Seq.cast<ToolStripItem> |> Seq.map(fun item ->
                let title = item.Text.Replace("&&","&")
                let text = TextRenderer.MeasureText(title,item.Font,Size.Empty,flags)
                item,title,text.Width+StackMenuRenderer.textInsets) |> Seq.toList
        let longest = rows |> List.fold(fun width (_,_,needed) -> max width needed) 0
        let baseline = max (Dpi.scale 190) tabWidth
        let width = min room (max baseline (min (Dpi.scale 420) (longest+Dpi.scale 2)))
        menu.ShowItemToolTips <- true
        menu.SuspendLayout()
        try
            menu.MinimumSize <- Size(width,0)
            menu.MaximumSize <- Size(width,0)
            // Fixing just the menu width leaves WinForms clipping each row and its hit
            // area to the longest title. Keep its measured height and fill the menu.
            for item,title,needed in rows do
                item.AutoSize <- false
                item.Width <- width
                if needed>width then item.ToolTipText <- title
        finally menu.ResumeLayout(true)

    override _.OnRenderMenuItemBackground(e) =
        let current = (e.Item :?> ToolStripMenuItem).Checked
        if SystemInformation.HighContrast || not (e.Item.Selected || current) then
            base.OnRenderMenuItemBackground(e)
        else
            // Leave space between the current and hovered rows without a dead click area.
            let x,y = Dpi.scale 3,Dpi.scale 2
            let bounds = RectangleF(float32 x-0.5f,float32 y-0.5f,float32(e.Item.Width-2*x),float32(e.Item.Height-2*y))
            use path = DrawingPaths.rounded bounds (float32(Dpi.scale 5))
            use brush = new SolidBrush(if e.Item.Selected then p.selection else Theme.blend 0.09 p.text p.surface)
            let state = e.Graphics.Save()
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            e.Graphics.FillPath(brush,path)
            e.Graphics.Restore(state)

    override _.OnRenderItemImage(e) =
        if not (isNull e.Image) then
            let side = Dpi.scale 16
            e.Graphics.DrawImage(e.Image,Rectangle(Dpi.scale 12,(e.Item.Height-side)/2,side,side))

    override _.OnRenderItemCheck(_) = ()

    override _.OnRenderItemText(e) =
        let width = e.Item.Width
        let bounds = Rectangle(StackMenuRenderer.textLeft,0,max 1 (width-StackMenuRenderer.textInsets),e.Item.Height)
        let ink = if e.Item.Selected && SystemInformation.HighContrast then SystemColors.HighlightText else p.text
        let flags = TextFormatFlags.EndEllipsis ||| TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPadding ||| TextFormatFlags.HidePrefix
        TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,bounds,ink,flags)
        if (e.Item :?> ToolStripMenuItem).Checked then
            let em = float32(MenuTick.size())
            let box = RectangleF(float32(width-Dpi.scale 12)-em,(float32 e.Item.Height-em)/2.f,em,em)
            MenuTick.draw e.Graphics box ink

/// Whether any themed menu is open, on any thread, so a tab's title tip does not cover it.
module OpenMenus =
    let private count = ref 0
    let private menus = ResizeArray<ToolStripDropDown>()
    let internal opened menu = lock menus (fun () -> menus.Add(menu))
    let internal closed menu = lock menus (fun () -> menus.Remove(menu) |> ignore)
    /// The tab's app can still have keyboard focus. Post to the newest menu's own STA.
    let dismissLatest () =
        match lock menus (fun () -> Seq.tryLast menus) with
        | None -> false
        | Some menu ->
            try
                menu.BeginInvoke(Action(fun () ->
                    if not menu.IsDisposed && menu.Visible then menu.Close(ToolStripDropDownCloseReason.Keyboard))) |> ignore
                true
            with :? InvalidOperationException -> false
    let change delta = lock count (fun () -> count.Value <- count.Value+delta)
    let any () = lock count (fun () -> count.Value>0)

/// Windows of this app opened over the window in front for a moment, as the command palette is:
/// in front, they leave a group as it was, not gone to the back. Taken as a change of foreground,
/// a group's tabs dimmed as the palette opened, and on closing it, with a command that chose
/// another tab, came back step by step: still dim, then the tab, then lit.
module ForegroundOverlays =
    let private windows = Collections.Generic.HashSet<IntPtr>()
    let add (hwnd:IntPtr) = lock windows (fun () -> windows.Add hwnd |> ignore)
    let remove (hwnd:IntPtr) = lock windows (fun () -> windows.Remove hwnd |> ignore)
    let contains (hwnd:IntPtr) = lock windows (fun () -> windows.Contains hwnd)

/// WinForms can dismiss the list before its button sees MouseDown. Consume that press
/// on the popup's own thread so its release cannot reopen the list, even after a hold.
module internal PopupToggle =
    let bind (popup:ToolStripDropDown) hit =
        let filter =
            { new IMessageFilter with
                member _.PreFilterMessage(message:byref<Message>) =
                    if (message.Msg=WindowMessages.WM_LBUTTONDOWN || message.Msg=WindowMessages.WM_LBUTTONDBLCLK) &&
                       hit message.HWnd message.LParam.location then
                        if popup.Visible then popup.Close(ToolStripDropDownCloseReason.AppClicked)
                        true
                    else false }
        popup.Opened.Add(fun _ -> Application.AddMessageFilter filter)
        popup.Closed.Add(fun _ -> Application.RemoveMessageFilter filter)
        popup.Disposed.Add(fun _ -> Application.RemoveMessageFilter filter)

module private MenuInputLayout =
    let edge() = Dpi.scale 3
    let measure (model:CmiInput) (font:Font) compact =
        let inset = Dpi.scale (if compact then 4 else 8)
        let textWidth text = TextRenderer.MeasureText(text,font).Width
        let buttonWidth = max (Dpi.scale (if compact then 34 else 42)) (textWidth model.submit+inset)
        let content = textWidth model.prompt+buttonWidth
        let width =
            if compact then content+2*inset+edge()
            else max (Dpi.scale 196) (content+4*inset)
        inset,buttonWidth,width

/// A real edit control keeps text selection, paste and the Windows IME inside the menu.
type private MenuInputHost(model:CmiInput, font:Font, p:SettingsPalette, compact:bool) as this =
    inherit ToolStripControlHost(new Panel(BackColor=p.surface))
    let field = this.Control
    let mutable spec = model
    let mutable composing = false
    let input =
        { new TextBox(BorderStyle=BorderStyle.None,Font=font,BackColor=p.surface,ForeColor=p.text,
                      AccessibleName=model.prompt) with
            override box.WndProc(m:byref<Message>) =
                match m.Msg with
                | WindowMessages.WM_IME_STARTCOMPOSITION -> composing <- true
                | WindowMessages.WM_IME_ENDCOMPOSITION -> composing <- false
                | _ -> ()
                base.WndProc(&m)
                let print = (m.Msg=WindowMessages.WM_PRINTCLIENT || m.Msg=WindowMessages.WM_PRINT) && m.WParam<>IntPtr.Zero
                if (m.Msg=WindowMessages.WM_PAINT || print) && box.TextLength=0 && not composing then
                    use g = if print then Graphics.FromHdc(m.WParam) else box.CreateGraphics()
                    TextRenderer.DrawText(g,model.prompt,font,box.ClientRectangle,p.muted,
                                          TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis) }
    let button =
        { new Button(Text=model.submit,Font=font,FlatStyle=FlatStyle.Flat,TabStop=false,UseMnemonic=false,
                     BackColor=p.surface,ForeColor=p.accentText,Cursor=Cursors.Hand,Enabled=false) with
            override button.OnPaint(e) =
                if button.Enabled then base.OnPaint(e) else
                e.Graphics.Clear(p.surface)
                TextRenderer.DrawText(e.Graphics,button.Text,font,button.ClientRectangle,p.description,
                                      TextFormatFlags.NoPrefix ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter) }
    let submit = Event<unit>()
    let inset,buttonWidth,width = MenuInputLayout.measure model font compact
    let height = max (Dpi.scale 30) (input.PreferredHeight+Dpi.scale 12)
    let mutable error = ""
    let errorFlags = TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak
    let setError reason =
        if reason<>error then
            error <- reason
            input.AccessibleDescription <- error
            let extra =
                if error="" then 0 else
                TextRenderer.MeasureText(error,font,Size(field.Width-2*inset,Int32.MaxValue),errorFlags).Height+Dpi.scale 6
            this.Height <- height+extra
            field.Invalidate()
    do
        this.AutoSize <- false
        this.Padding <- Padding.Empty
        // Align the edit text with menu labels. The drop-down already reserves its icon gutter.
        this.Margin <- Padding(-(Dpi.scale 14),Dpi.scale 4,Dpi.scale 6,Dpi.scale 4)
        this.Size <- Size(width,height)
        this.AccessibleName <- model.prompt
        button.FlatAppearance.BorderSize <- 0
        button.FlatAppearance.MouseOverBackColor <- p.selection
        button.FlatAppearance.MouseDownBackColor <- p.hover
        let edge = MenuInputLayout.edge()
        let buttonHeight = height-Dpi.scale 6
        field.Layout.Add(fun _ ->
            button.Bounds <- Rectangle(field.Width-buttonWidth-edge,edge,buttonWidth,buttonHeight)
            input.Bounds <- Rectangle(inset,(height-input.PreferredHeight)/2,max 1 (button.Left-2*inset),input.PreferredHeight))
        field.Paint.Add(fun e ->
            let g = e.Graphics
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let ink = if error<>"" then p.error elif field.ContainsFocus then p.accent else p.border
            use outline = MenuShape.outline field.Width height
            use pen = new Pen(ink)
            g.DrawPath(pen,outline)
            use divider = new Pen(p.border)
            g.DrawLine(divider,button.Left-1,inset,button.Left-1,height-inset)
            if error<>"" then
                TextRenderer.DrawText(g,error,font,Rectangle(inset,height+Dpi.scale 3,field.Width-2*inset,field.Height-height),p.error,errorFlags))
        field.Controls.AddRange [|input;button|]
        field.MouseDown.Add(fun _ -> input.Focus() |> ignore)
        input.GotFocus.Add(fun _ -> field.Invalidate())
        input.LostFocus.Add(fun _ -> field.Invalidate())
        input.TextChanged.Add(fun _ ->
            setError ""
            button.Enabled <- not (String.IsNullOrWhiteSpace input.Text))
        input.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Enter && not composing then
                e.SuppressKeyPress <- true
                if button.Enabled then submit.Trigger())
        button.Click.Add(fun _ -> if not composing then submit.Trigger())
    member _.Submitted = submit.Publish
    member _.Input = input
    member _.FocusInput() = input.Focus() |> ignore
    member _.UpdateSpec next = spec <- next
    member _.Accept() =
        let result = spec.accept input.Text
        match result with
        | None -> input.Clear()
        | Some message ->
            setError message
            input.SelectAll()
        input.Focus() |> ignore
        result.IsNone

/// Own image copies until the menu loop has finished closing, then dispatch the command.
/// ownsForeground: windows whose activation must not close the menu, such as the tab's own
/// window that the click which opened it is still bringing forward.
/// rebuild: the items again, as they are now, for a menu kept open by an item that stays
/// (`MenuItemFlags.staysOpen`); the images it makes are disposed once copied.
type ThemedContextMenu(items:List2<ContextMenuItem>,closed:unit -> unit,?ownsForeground:IntPtr -> bool,?rebuild:ResizeArray<Img> -> List2<ContextMenuItem>, ?stackWidth:int, ?animateStack:bool, ?stackRoom:int) as this =
    inherit ContextMenuStrip()
    let palette =
        let p = SettingsColors.current()
        if stackWidth.IsNone || SystemInformation.HighContrast then p
        else
            let tint = Theme.stackAccent p.surface
            let surface =
                if Theme.darkBar p.surface then Theme.blend 0.09 tint (Theme.blend 0.25 Color.Black p.background)
                else Theme.blend 0.02 tint p.surface
            {p with surface=surface; selection=Theme.blend 0.14 p.text surface}
    let renderer =
        if stackWidth.IsSome then new StackMenuRenderer(palette) :> ThemeMenuRenderer
        else new ThemeMenuRenderer(palette)
    let images = ResizeArray<Bitmap>()
    let addIcon = lazy (
        let side = Dpi.scale 16
        let icon = new Bitmap(side,side)
        images.Add icon
        use g = Graphics.FromImage icon
        let inset = float32 (Dpi.scale 2)
        let size = float32 side-2.f*inset
        if not (UiFace.glyph g 0xE710 (RectangleF(inset,inset,size,size)) palette.text) then
            use pen = new Pen(palette.text,float32 (Dpi.scaleF 1.25))
            let mid = float32 side/2.f
            g.DrawLine(pen,inset,mid,inset+size,mid)
            g.DrawLine(pen,mid,inset,mid,inset+size)
        icon)
    let inputMenus = Collections.Generic.HashSet<IntPtr>()
    /// What a staying item does, run while the menu is up.
    let staying = Collections.Generic.Dictionary<ToolStripItem,unit -> bool>(HashIdentity.Reference)
    let liveRows = Collections.Generic.Dictionary<ToolStripItem,unit -> unit>(HashIdentity.Reference)
    let track (entry:ToolStripMenuItem) update =
        update()
        liveRows.[entry] <- update
        entry.Disposed.Add(fun _ -> liveRows.Remove entry |> ignore; staying.Remove entry |> ignore)
    /// A staying item was chosen: the menus do not close for it.
    let mutable editing = false
    let mutable keepOpen = false
    let mutable runningChoice = false
    let font = ThemeMenuRenderer.menuFont()
    let sectionFont = new Font(font.FontFamily,max 8.0f (font.Size-1.0f),font.Style)
    /// The name of a chosen item whose image carries its tick, so it is found at a glance.
    let boldFont = new Font(font,FontStyle.Bold)
    let mutable action = None
    /// An item was clicked in this menu or a submenu. WinForms says so before closing the menu,
    /// and only afterwards raises the item's Click that records its command.
    let mutable chosen = false
    let mutable restoreOwner : obj option = None
    let mutable counted = false
    let timer = new Timer(Interval=1)
    // Submenus open on hover after the Windows menu delay (400 ms here) through a timer that
    // only fires while WinForms still counts the item selected, which a menu of an app not in
    // front could lose: a submenu came late or not at all. Opened here, after a short pause so
    // passing over an item does not flash its submenu.
    let hoverOpen = new Timer(Interval=120)
    // Opacity leaves placement, keyboard access and hit testing ready from the first frame.
    let fade =
        if stackWidth.IsSome && defaultArg animateStack false && not SystemInformation.HighContrast then
            Some(new Timer(Interval=15))
        else None
    let mutable hovered : ToolStripMenuItem option = None
    let mutable toggleAt : Point -> bool = fun _ -> false
    let mutable dragRow : (int -> Pt -> Sz -> Pt -> unit) option = None
    let mutable pressedRow : (int * Rectangle * Pt) option = None
    let releaseRow() =
        if pressedRow.IsSome then
            pressedRow <- None
            if this.Capture then this.Capture <- false
    let mutable mouseHook = IntPtr.Zero
    let stopMouseHook() =
        if mouseHook<>IntPtr.Zero then
            WinUserApi.UnhookWindowsHookEx(mouseHook) |> ignore
            mouseHook <- IntPtr.Zero
    // The tab's application belongs to another process, outside WinForms' message filter.
    let mouseProc = HOOKPROC(fun code message data ->
        if code>=0 && not runningChoice && List.contains (message.ToInt32()) [WindowMessages.WM_LBUTTONDOWN;WindowMessages.WM_RBUTTONDOWN;WindowMessages.WM_MBUTTONDOWN;WindowMessages.WM_XBUTTONDOWN] then
            let info = Marshal.PtrToStructure(data,typeof<MSLLHOOKSTRUCT>) :?> MSLLHOOKSTRUCT
            let point = Point(info.pt.X,info.pt.Y)
            if this.IsHandleCreated && not this.IsDisposed then
                let left = message.ToInt32()=WindowMessages.WM_LBUTTONDOWN
                this.BeginInvoke(Action(fun () ->
                    // A press on our own button goes through the local filter. The hook's
                    // posted dismissal can get there first and remove that filter too soon.
                    if not this.IsDisposed && this.Visible && not (left && toggleAt point) then
                        this.dismissOutside(point))) |> ignore
        WinUserApi.CallNextHookEx(IntPtr.Zero,code,message,data))
    let configure (menu:ToolStripDropDown) =
        menu.ItemClicked.Add(fun e ->
            match e.ClickedItem with
            | :? ToolStripMenuItem as item when item.HasDropDownItems -> ()
            | item when staying.ContainsKey item -> keepOpen <- true
            | _ -> keepOpen <- false; chosen <- true)
        // The closes a chosen item brings, this menu's and its owners', are let go for a staying one.
        menu.Closing.Add(fun e ->
            let pickerHasFocus = runningChoice && (e.CloseReason=ToolStripDropDownCloseReason.AppFocusChange ||
                                                   e.CloseReason=ToolStripDropDownCloseReason.AppClicked)
            if pickerHasFocus || (keepOpen && e.CloseReason=ToolStripDropDownCloseReason.ItemClicked) then e.Cancel <- true)
        menu.Renderer <- renderer
        menu.BackColor <- palette.surface
        menu.ForeColor <- palette.text
        menu.Font <- font
        // One gutter for every menu, so labels line up from menu to submenu.
        menu.ImageScalingSize <- ThemeMenuRenderer.gutterSize()
        let dropdown = menu :?> ToolStripDropDownMenu
        // Checks and colour dots share one gutter instead of reserving two columns.
        dropdown.ShowCheckMargin <- false
        dropdown.ShowImageMargin <- true
        menu.Padding <- Padding(1,Dpi.scale 4,1,Dpi.scale 4)
        // Windows 11 rounds the menu, outlines it and gives it the soft shadow of its own menus;
        // a region cut the corners jagged and left the old shadow offset to the bottom right.
        let systemRounded = SystemCorners.keep menu (fun () -> palette.border)
        if systemRounded then renderer.DrawsOutline <- false
        let round() =
            if not systemRounded && menu.Width>1 && menu.Height>1 then
                use path = MenuShape.outline menu.Width menu.Height
                let previous = menu.Region
                menu.Region <- new Region(path)
                if not(isNull previous) then previous.Dispose()
        menu.SizeChanged.Add(fun _ -> round())
        round()
        // Windows 10: the same soft, even shadow as Windows 11, not the old one offset to the bottom right.
        if not systemRounded && not SystemInformation.HighContrast then
            menu.DropShadowEnabled <- false
            let halo : SettingsPopupShadow option ref = ref None
            menu.Opened.Add(fun _ ->
                if halo.Value.IsNone then halo.Value <- Some(new SettingsPopupShadow(menu,corner=6))
                halo.Value |> Option.iter(fun shadow -> shadow.Show()))
            menu.Closed.Add(fun _ -> halo.Value |> Option.iter(fun shadow -> shadow.Hide()))
            menu.Disposed.Add(fun _ ->
                halo.Value |> Option.iter(fun shadow -> (shadow :> IDisposable).Dispose())
                halo.Value <- None)
    let rec add (target:ToolStripItemCollection) items =
        // A rebuild leaves only the live editors in the collection. Insert the
        // other rows around them without taking focus away from the text box.
        let insert index (row:ToolStripItem) =
            if index<target.Count then target.Insert(index,row)
            else target.Add(row) |> ignore
        let insertEditor index model compact =
            let host = new MenuInputHost(model,font,palette,compact)
            host.Input.GotFocus.Add(fun _ -> Threading.Volatile.Write(&editing,true))
            host.Input.LostFocus.Add(fun _ -> Threading.Volatile.Write(&editing,false))
            insert index host
            let menu = host.Owner
            renderer.TrackInputMenu(menu)
            // Taking keyboard focus for an edit must leave the owning tab lit.
            let mutable handle = IntPtr.Zero
            let register() =
                handle <- menu.Handle
                if inputMenus.Add handle then ForegroundOverlays.add handle
            menu.HandleCreated.Add(fun _ -> register())
            menu.HandleDestroyed.Add(fun _ ->
                if inputMenus.Remove handle then ForegroundOverlays.remove handle)
            if menu.IsHandleCreated then register()
            staying.[host] <- host.Accept
            host.Submitted.Add(fun () -> this.runStaying(host,target))
            host
        for index,model in List.indexed items do
            let item = ContextMenuItem.current model
            match item with
            | CmiSeparator ->
                insert index (new ToolStripSeparator(AutoSize=false,Height=2*Dpi.scale 4+1,Margin=Padding.Empty))
            | CmiSection text ->
                insert index (new ToolStripSeparator(Text=text,AccessibleName=text,Font=sectionFont,AutoSize=false,
                                                     Height=sectionFont.Height+Dpi.scale 8,Margin=Padding.Empty))
            | CmiInput model | CmiAdd model when index<target.Count ->
                (target.[index] :?> MenuInputHost).UpdateSpec model
            | CmiInput model -> insertEditor index model false |> ignore
            | CmiAdd model ->
                let entry = new ToolStripMenuItem(model.prompt,Image=addIcon.Value,ImageScaling=ToolStripItemImageScaling.None)
                insert index entry
                // Fit both localized labels before WinForms positions the unopened submenu.
                let menu = entry.Owner
                let inset = Dpi.scale 6
                let _,_,fieldWidth = MenuInputLayout.measure model font true
                menu.MinimumSize <- Size(max menu.MinimumSize.Width (fieldWidth+2*inset),menu.MinimumSize.Height)
                staying.[entry] <- fun () ->
                    let width = menu.Width
                    menu.MinimumSize <- Size(width,menu.MinimumSize.Height)
                    menu.SuspendLayout()
                    let host =
                        try
                            staying.Remove entry |> ignore
                            entry.Dispose()
                            let editor = insertEditor index model true
                            // The menu adds icon and arrow gutters to the host's
                            // measured width. Only the panel spans those gutters.
                            editor.Control.MinimumSize <- Size(max 1 (width-2*inset),0)
                            editor.Width <- TextRenderer.MeasureText(model.prompt,font,Size.Empty,TextFormatFlags.NoPadding).Width
                            editor.ControlAlign <- ContentAlignment.MiddleLeft
                            editor
                        finally menu.ResumeLayout(true)
                    // Only after layout does WinForms know the actual icon gutter.
                    let margin = host.Margin
                    host.Margin <- Padding(margin.Left+inset-host.Bounds.Left,margin.Top,inset,margin.Bottom)
                    host.FocusInput()
                    false
                entry.Click.Add(fun _ -> this.runStaying(entry,target))
            | CmiNote text ->
                // Smaller and inset, under the item it is about; the right padding keeps room for the inset.
                let note = new ToolStripMenuItem(text,Font=sectionFont,Enabled=false,Tag=ThemeMenuRenderer.noteTag,
                                                 Padding=Padding(0,0,ThemeMenuRenderer.noteInset,0))
                insert index note
            | _ ->
                let text,image,flags,children,click =
                    match item with
                    | CmiRegular value -> value.text,value.image,value.flags.list,[],Some value.click
                    | CmiDeferred(text,_) -> text,None,[],[],None
                    | CmiPopUp value -> value.text,value.image,[],value.items.list,None
                    | CmiLive _ | CmiMarkedSubmenu _ | CmiSeparator | CmiSection _ | CmiNote _ | CmiInput _ | CmiAdd _ -> failwith "Unexpected menu item"
                let parts = text.Split([|'\t'|],2)
                let entry = new ToolStripMenuItem(parts.[0])
                insert index entry
                if stackWidth.IsSome then
                    entry.Padding <- Padding(0,Dpi.scale 6,0,Dpi.scale 6)
                entry.ForeColor <- palette.text
                entry.Enabled <- flags |> List.forall(fun flag -> flag &&& (MenuFlags.MF_GRAYED ||| MenuFlags.MF_DISABLED)=0)
                entry.Checked <- flags |> List.exists(fun flag -> flag &&& MenuFlags.MF_CHECKED<>0)
                if flags |> List.contains MenuFlags.MF_DEFAULT then entry.Font <- boldFont
                if parts.Length=2 then entry.ShortcutKeyDisplayString <- parts.[1]
                image |> Option.iter(fun source ->
                    // Drawn at its own size in the gutter, not scaled to it: a tab colour swatch
                    // fills the gutter's width and carries its own mark; a square image is marked here.
                    let wide = source.bitmap.Width>source.bitmap.Height
                    let beside = List.contains MenuItemFlags.inlineImage flags
                    let copy = if stackWidth.IsNone && entry.Checked && not wide && not beside then MenuImages.checkedCopy source.bitmap else new Bitmap(source.bitmap)
                    images.Add(copy)
                    if beside then
                        entry.Tag <- copy
                        entry.Padding <- Padding(0,0,ThemeMenuRenderer.inlineWidth copy,0)
                    else
                        entry.ImageScaling <- ToolStripItemImageScaling.None
                        entry.Image <- copy
                    // A tick in a swatch is small: the chosen colour's name is bold as well.
                    if entry.Checked && (wide || beside) then entry.Font <- boldFont)
                let stays = flags |> List.contains MenuItemFlags.staysOpen
                // Refresh the open chain in place. Replacing a parent would dismiss
                // its submenu and lose keyboard selection on every toggle.
                match model with
                | CmiLive read ->
                    // WinForms places its own check to the right of our round icons.
                    // Give uncoloured choices an equally sized icon in the same gutter.
                    let plain,tick =
                        match image with
                        | Some source when source.bitmap.Width=source.bitmap.Height ->
                            let other = if entry.Checked then new Bitmap(source.bitmap) else MenuImages.checkedCopy source.bitmap
                            images.Add other
                            if entry.Checked then (other :> Image),entry.Image else entry.Image,(other :> Image)
                        | _ ->
                            let side = Dpi.scale 16
                            let blank =
                                if not (isNull entry.Image) then entry.Image else
                                let image = new Bitmap(side,side)
                                images.Add image
                                image :> Image
                            let mark = new Bitmap(blank)
                            images.Add mark
                            use g = Graphics.FromImage(mark)
                            let em = float32(MenuTick.size())
                            let inset = (float32 side-em)/2.f
                            MenuTick.draw g (RectangleF(inset,inset,em,em)) (if SystemInformation.HighContrast then palette.text else palette.accentText)
                            blank,(mark :> Image)
                    entry.ImageScaling <- ToolStripItemImageScaling.None
                    // WinForms sizes each row and its shortcut column from the item font.
                    // Keep that measurement stable and change only the painted weight.
                    if stays then entry.Font <- boldFont
                    let update() =
                        let flags = (read()).flags.list
                        entry.Available <- not (List.contains MenuItemFlags.hidden flags)
                        entry.Enabled <- not (List.contains MenuFlags.MF_GRAYED flags || List.contains MenuFlags.MF_DISABLED flags)
                        entry.Checked <- List.contains MenuFlags.MF_CHECKED flags
                        let face = if List.contains MenuFlags.MF_DEFAULT flags then boldFont else font
                        if stays then entry.Tag <- face else entry.Font <- face
                        entry.Image <- if entry.Checked then tick else plain
                    track entry update
                | CmiMarkedSubmenu(_,active,_) ->
                    let dot = MenuImages.statusDot (if SystemInformation.HighContrast then palette.text else palette.accent)
                    images.Add dot
                    let blank = new Bitmap(dot.Width,dot.Height)
                    images.Add blank
                    entry.ImageScaling <- ToolStripItemImageScaling.None
                    track entry (fun () ->
                        entry.Checked <- active()
                        entry.Image <- if entry.Checked then dot else blank)
                | _ -> ()
                click |> Option.iter(fun run ->
                    if stays then
                        staying.[entry] <- fun () ->
                            run()
                            if not (liveRows.ContainsKey entry) then true else
                            for update in liveRows.Values |> Seq.toArray do update()
                            false
                        entry.Click.Add(fun _ -> this.runStaying(entry,target))
                    else entry.Click.Add(fun _ -> action <- Some run))
                // Nested deferred menus decode icon previews. Give the pointer time to cross them.
                let delay =
                    match item with
                    | CmiDeferred _ when not (obj.ReferenceEquals(target,this.Items)) -> 320
                    | _ -> 120
                entry.MouseEnter.Add(fun _ ->
                    hovered <- Some entry
                    hoverOpen.Stop()
                    hoverOpen.Interval <- delay
                    hoverOpen.Start())
                match item with
                | CmiDeferred(_,load) ->
                    configure entry.DropDown
                    let placeholder = new ToolStripMenuItem()
                    entry.DropDownItems.Add(placeholder) |> ignore
                    entry.DropDownOpening.Add(fun _ ->
                        if not placeholder.IsDisposed then
                            let sources = ResizeArray<Img>()
                            try
                                let children = load sources
                                placeholder.Dispose()
                                add entry.DropDownItems children
                            finally
                                for image in sources do image.bitmap.Dispose())
                | _ when not children.IsEmpty ->
                    configure entry.DropDown
                    add entry.DropDownItems children
                | _ -> ()
        holdGutter target
    /// WinForms sizes a menu's gutter by its images, so a menu without one would set its labels
    /// nearer its edge than a menu with: a blank image on the first item keeps every gutter the same.
    and holdGutter (target:ToolStripItemCollection) =
        let entries = target |> Seq.cast<ToolStripItem> |> Seq.choose(function :? ToolStripMenuItem as entry -> Some entry | _ -> None) |> List.ofSeq
        if not entries.IsEmpty && entries |> List.forall(fun entry -> isNull entry.Image) then
            let size = ThemeMenuRenderer.gutterSize()
            let blank = new Bitmap(size.Width,size.Height)
            images.Add(blank)
            renderer.Placeholders.Add(blank) |> ignore
            entries.Head.ImageScaling <- ToolStripItemImageScaling.None
            entries.Head.Image <- blank
    do
        fade |> Option.iter(fun timer ->
            let clock = Diagnostics.Stopwatch()
            this.Opening.Add(fun _ -> this.Opacity <- 0.20)
            this.Opened.Add(fun _ ->
                clock.Restart()
                timer.Start())
            timer.Tick.Add(fun _ ->
                let left = max 0.0 (1.0-clock.Elapsed.TotalMilliseconds/120.0)
                if left=0.0 || not this.Visible then timer.Stop()
                this.Opacity <- 1.0 - 0.80*left*left)
            this.Closed.Add(fun _ -> timer.Stop()))
        hoverOpen.Tick.Add(fun _ ->
            hoverOpen.Stop()
            this.openHovered(Control.MousePosition))
        configure this
        timer.Tick.Add(fun _ ->
            let run = action
            action <- None
            this.Dispose()
            run |> Option.iter(fun invoke -> invoke()))
        this.Opened.Add(fun _ ->
            if not counted then
                counted <- true
                OpenMenus.opened this
                OpenMenus.change 1
            mouseHook <- WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_MOUSE_LL,mouseProc,IntPtr.Zero,0)
            if mouseHook=IntPtr.Zero then
                this.Close()
                raise (ComponentModel.Win32Exception()))
        // A click on a tab activates its window, which can finish just after the menu opened and
        // closed it at once as another app taking the focus. Clicks elsewhere still close it
        // through the mouse hook, and any other window taking the focus does too.
        // Not once an item is chosen: a click in a submenu closes the menu as a focus change before
        // the item's Click runs, and kept open, the menu held back the command until the next click.
        this.Closing.Add(fun e ->
            if e.CloseReason=ToolStripDropDownCloseReason.AppFocusChange && not chosen then
                let foreground = WinUserApi.GetForegroundWindow()
                if inputMenus.Contains foreground || (ownsForeground |> Option.exists(fun owns -> owns foreground)) then
                    e.Cancel <- true)
        // Put back what WinForms had, so no later menu inherits a strip that may be gone.
        this.Closed.Add(fun _ ->
            releaseRow()
            if counted then
                counted <- false
                OpenMenus.closed this
                OpenMenus.change -1
            hoverOpen.Stop()
            stopMouseHook()
            restoreOwner |> Option.iter(fun previous ->
                ThemedContextMenu.menuFilter() |> Option.iter(fun (instance,property:Reflection.PropertyInfo) -> property.SetValue(instance,previous)))
            restoreOwner <- None
            closed()
            timer.Start())
        try
            add this.Items items.list
            stackWidth |> Option.iter(fun width -> StackMenuRenderer.fit this width (defaultArg stackRoom Int32.MaxValue))
        with _ -> this.Dispose(); reraise()
    /// A staying item chosen: runs it with the menu up, then shows the items of its menu as
    /// they are now, so its tick and what it made possible show at once.
    member private this.runStaying(entry:ToolStripItem, target:ToolStripItemCollection) =
        try
            let changed =
                match staying.TryGetValue entry with
                | true,run ->
                    runningChoice <- true
                    try (try run() with _ -> false)
                    finally runningChoice <- false
                | _ -> false
            if changed then rebuild |> Option.iter(fun rebuild ->
                let sources = ResizeArray<Img>()
                try
                    let fresh = rebuild sources
                    // The menu the item is in: the top level, or the submenu of the item named as its owner.
                    let rec find (path:string list) (items:ContextMenuItem list) =
                        match path with
                        | [] -> Some items
                        | name::rest ->
                            items |> List.tryPick(function
                                | CmiPopUp popup when popup.text=name -> find rest popup.items.list
                                | CmiDeferred(text,load)
                                | CmiMarkedSubmenu(text,_,load) when text=name -> find rest (load sources)
                                | _ -> None)
                    let rec pathTo (strip:ToolStrip) =
                        match strip with
                        | :? ToolStripDropDown as dropDown when not (isNull dropDown.OwnerItem) ->
                            pathTo dropDown.OwnerItem.Owner @ [dropDown.OwnerItem.Text]
                        | _ -> []
                    let owner = entry.Owner
                    find (pathTo owner) fresh.list |> Option.iter(fun items ->
                        owner.SuspendLayout()
                        try
                            let old = target |> Seq.cast<ToolStripItem> |> List.ofSeq
                            let mutable editors = items |> List.sumBy(function CmiInput _ | CmiAdd _ -> 1 | _ -> 0)
                            for item in old do
                                if item :? MenuInputHost && editors>0 then editors <- editors-1
                                else
                                    staying.Remove item |> ignore
                                    item.Dispose()
                            hovered <- None
                            add target items
                        finally owner.ResumeLayout(true)
                        owner.PerformLayout())
                finally for source in sources do source.bitmap.Dispose())
        finally keepOpen <- false
    member internal _.Editing = Threading.Volatile.Read(&editing)
    member internal _.StaysOpen item = staying.ContainsKey item

    /// Only menus opened explicitly for text entry should take keyboard focus.
    member internal this.FocusInput() =
        this.Items |> Seq.cast<ToolStripItem>
        |> Seq.tryPick(function :? MenuInputHost as host -> Some host | _ -> None)
        |> Option.iter(fun host -> host.FocusInput())

    /// A mask spans several monitors. A press on any of its layers dismisses the same menu.
    member internal this.ToggleOnSurfaces(owns:IntPtr -> bool,hit:Pt -> bool) =
        PopupToggle.bind this (fun hwnd point -> owns hwnd && hit point)
        toggleAt <- fun point ->
            let screen = point.Pt.POINT
            let hwnd = WinUserApi.WindowFromPoint(screen)
            owns hwnd && hit (Win32Helper.ScreenToClient(hwnd,screen).ToPoint().Pt)

    member internal this.ToggleOn(owner:IntPtr,hit:Pt -> bool) =
        this.ToggleOnSurfaces(((=) owner),hit)

    member internal _.DragStackRow(start) = dragRow <- Some start

    /// ToolStrip handles button presses on the item itself. Take capture after it has
    /// processed the press so a quick move outside the popup still reaches this row.
    override this.WndProc(message:byref<Message>) =
        match dragRow,message.Msg with
        | Some _,WindowMessages.WM_LBUTTONDOWN ->
            let point = message.LParam.location
            base.WndProc(&message)
            if this.Visible then
                match this.GetItemAt(point.Point) with
                | :? ToolStripMenuItem as item when item.Enabled ->
                    pressedRow <- Some(this.Items.IndexOf item,item.Bounds,point)
                    this.Capture <- true
                | _ -> ()
        | Some start,WindowMessages.WM_MOUSEMOVE when pressedRow.IsSome ->
            let index,row,origin = pressedRow.Value
            let point = message.LParam.location
            if this.Capture && not (this.ClientRectangle.Contains point.Point) && point.distance(origin)>float(Dpi.scale 5) then
                let screen = this.PointToScreen(point.Point).Pt
                releaseRow()
                this.Close()
                start index (origin.sub row.Location.Pt) row.Size.Sz screen
            else base.WndProc(&message)
        | Some _,WindowMessages.WM_LBUTTONUP ->
            base.WndProc(&message)
            releaseRow()
        | Some _,WindowMessages.WM_CAPTURECHANGED
        | Some _,WindowMessages.WM_CANCELMODE ->
            pressedRow <- None
            base.WndProc(&message)
        | _ -> base.WndProc(&message)

    /// WinForms owns a menu by the window it last saw active on this thread, and a tab strip's
    /// thread never has one: the owner stayed whatever was active when the first menu opened,
    /// often another tab's window behind the current one. Showing the menu raised that window
    /// over the current one and covered its tabs. Owned by the strip, the menu raises nothing
    /// but the strip and the window it belongs to.
    member this.Show(owner:IntPtr, x:int, y:int) = this.Show(owner,x,y,Rectangle.Empty)
    /// As Show, kept off `avoid`, the strip it was opened from, when it has no room at the point:
    /// pushed back onto the screen it covered the tab clicked at the screen's edge.
    member this.Show(owner:IntPtr, x:int, y:int, avoid:Rectangle) =
        let filter = ThemedContextMenu.menuFilter()
        filter |> Option.iter(fun (instance,property:Reflection.PropertyInfo) ->
            restoreOwner <- Some(property.GetValue(instance))
            property.SetValue(instance,HandleRef(null,owner)))
        let at : Point = ThemedContextMenu.placement (Screen.FromPoint(Point(x,y)).WorkingArea) this.PreferredSize (Point(x,y)) avoid
        this.Show(at.X,at.Y)
    /// Only monochrome glyphs take the menu text colour. Leave room for a custom icon's app badge.
    static member stackIcon (icon:Icon) =
        let side = Dpi.scale 16
        let image = new Bitmap(side,side)
        try
            use g = Graphics.FromImage image
            let size = side-TabIconImage.overhang icon side
            let ink = if GroupIconFile.isGlyph icon then (SettingsColors.current()).text else Color.Empty
            TabIconImage.drawWithColor g icon (Rectangle(0,0,size,size)) ink
            image
        with _ ->
            image.Dispose()
            reraise()
    /// Render the tab override with its original badge before comparing destination icons.
    static member destinationIcon hwnd (fallback:unit -> Image option) =
        match Services.tryGet<IProgram>() |> Option.bind(fun program -> program.getTabIcon hwnd) with
        | None -> fallback()
        | Some path ->
            try
                use original = OS().windowFromHwnd(hwnd).copyIcon IconTypeCodes.ICON_SMALL
                use cache = new TabIconCache()
                Some(ThemedContextMenu.stackIcon (cache.get(hwnd,Some path,original)) :> Image)
            with _ -> fallback()
    /// A sidebar can open its list on either side. Keep the wider list off the tabs.
    static member stackRoom (area:Rectangle) dock (strip:Rectangle) =
        match dock with
        | TabDockLeft | TabDockRight ->
            let beside = max (strip.Left-area.Left) (area.Right-strip.Right)
            min area.Width (max (Dpi.scale 190) beside)
        | TabDockTop | TabDockBottom -> area.Width
    /// A stack opens flush with its tab, flipping across the strip at a screen edge.
    static member stackPlacement (area:Rectangle) (size:Size) dock (strip:Rectangle) (tab:Rectangle) =
        let clamp low high value = max low (min high value)
        let fit low high near far length preferAfter =
            let before,after = near-low,high-far
            let afterFits = after>=length && (preferAfter || before<length)
            let useAfter = afterFits || (before<length && after>before)
            clamp low (high-length) (if useAfter then far else near-length)
        match dock with
        | TabDockLeft | TabDockRight ->
            Point(fit area.Left area.Right strip.Left strip.Right size.Width (dock=TabDockLeft),
                  clamp area.Top (area.Bottom-size.Height) tab.Top)
        | TabDockTop | TabDockBottom ->
            Point(clamp area.Left (area.Right-size.Width) tab.Left,
                  fit area.Top area.Bottom strip.Top strip.Bottom size.Height (dock=TabDockTop))

    /// Where a menu of the size opens for the point: there when it fits the area. Else it keeps a
    /// corner at the pointer, turned left or up as a Windows menu does, so it reads as the menu of
    /// the tab clicked: a row's menu below or above the row rather than over its tabs, a column's
    /// beside the pointer; failing that, beside `avoid`.
    static member placement (area:Rectangle) (size:Size) (point:Point) (avoid:Rectangle) : Point =
        let fits (at:Point) = area.Contains(Rectangle(at,size))
        if avoid.IsEmpty || fits point then point
        else
            let turned start length low high = if start+length<=high then start else max low (start-length)
            let alongX = turned point.X size.Width area.Left area.Right
            let alongY = turned point.Y size.Height area.Top area.Bottom
            let below,above = Point(alongX,avoid.Bottom),Point(alongX,avoid.Top-size.Height)
            let left,right = Point(avoid.Left-size.Width,alongY),Point(avoid.Right,alongY)
            // A tall menu may have to overlap the row. Keep its edge at the
            // pointer instead of jumping to the far end of a wide strip.
            let beside = Point(alongX,max area.Top (min point.Y (area.Bottom-size.Height)))
            let order = if avoid.Width>=avoid.Height then [below;above;beside] else [Point(alongX,alongY);left;right]
            order |> List.tryFind fits |> Option.defaultValue point
    /// WinForms' per-thread menu state and the window it owns menus by; None if it ever changes.
    static member private menuFilter() =
        try
            let filter = typeof<ToolStripManager>.GetNestedType("ModalMenuFilter",Reflection.BindingFlags.NonPublic)
            let instance = filter.GetProperty("Instance",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Static).GetValue(null)
            let property = filter.GetProperty("ActiveHwndInternal",Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Instance)
            if isNull instance || isNull property then None else Some(instance,property)
        with _ -> None
    /// The item last pointed at opens its submenu, closing any a neighbour has open, if the pointer
    /// is still on it; native hosts pass the pointer rather than moving the real one.
    member _.openHovered(pointer:Point) =
        hovered |> Option.iter(fun item ->
            let owner = item.Owner
            if not (isNull owner) && owner.Visible && owner.RectangleToScreen(item.Bounds).Contains(pointer) then
                for other in owner.Items |> Seq.cast<ToolStripItem> do
                    match other with
                    // HasDropDownItems first: reading DropDown gives a plain item an empty submenu,
                    // and a click on it then opened that instead of running its command.
                    | :? ToolStripMenuItem as sibling when not (obj.ReferenceEquals(sibling,item)) && sibling.HasDropDownItems && sibling.DropDown.Visible -> sibling.HideDropDown()
                    | _ -> ()
                if item.HasDropDownItems && not item.DropDown.Visible then item.ShowDropDown())
    /// Include every visible submenu; an outside click still reaches its original target.
    member _.dismissOutside(point:Point) =
        let rec contains (menu:ToolStripDropDown) =
            menu.Visible &&
                ((menu.Bounds.Contains(point) && (isNull menu.Region || menu.Region.IsVisible(menu.PointToClient(point)))) ||
                 (menu.Items |> Seq.cast<ToolStripItem> |> Seq.exists(fun item ->
                     match item with
                     | :? ToolStripMenuItem as entry when entry.HasDropDownItems -> contains entry.DropDown
                     | _ -> false)))
        if not runningChoice && not this.IsDisposed && this.Visible && not(contains this) then
            this.Close(ToolStripDropDownCloseReason.AppClicked)
    override _.Dispose(disposing) =
        stopMouseHook()
        if disposing then
            timer.Stop()
            hoverOpen.Dispose()
            fade |> Option.iter(fun timer -> timer.Dispose())
        base.Dispose(disposing)
        // A menu gone without its Closed must not keep every title tip away.
        if counted then
            counted <- false
            OpenMenus.closed this
            OpenMenus.change -1
        if disposing then
            timer.Dispose()
            for image in images do image.Dispose()
            images.Clear()
            sectionFont.Dispose()
            boldFont.Dispose()
            font.Dispose()
