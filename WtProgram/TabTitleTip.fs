namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

/// The picture of a tab's window in its tip, at most this wide and tall in logical pixels.
module TabPreviewPicture =
    let width = 280
    let height = 200
    /// Shrunk to fit, the printed window let go; none for a print that failed.
    let fit (maxWidth:int) (maxHeight:int) (source:Img) : Bitmap option =
        use printed = source.bitmap
        if printed.Width<=1 || printed.Height<=1 then None
        else
            let scale = min 1.0 (min (float maxWidth/float printed.Width) (float maxHeight/float printed.Height))
            let size = Size(max 1 (int(float printed.Width*scale)),max 1 (int(float printed.Height*scale)))
            let fitted = new Bitmap(size.Width,size.Height)
            try
                use g = Graphics.FromImage(fitted)
                g.InterpolationMode <- InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode <- PixelOffsetMode.HighQuality
                g.DrawImage(printed,Rectangle(Point.Empty,size))
                Some fitted
            with _ ->
                fitted.Dispose()
                reraise()

/// A cut-short tab title in full, under the strip while the pointer rests on its tab, with a
/// picture of the tab's window under it for a tab behind. Themed like the settings window's
/// help, as the system tooltip stays light in a dark theme.
type TabTitleTip(owner:IntPtr) =
    inherit Form()
    let os = OS()
    let mutable wrapped = ""
    let mutable font : Font = null
    /// Owned: replaced, or let go with the tip.
    let mutable picture : Bitmap option = None
    let mutable textHeight = 0
    // A sweep often returns to the same titles. Keep only text metrics for the current hover.
    let textLayouts = Collections.Generic.Dictionary<struct(string * int),int * string * int>()
    /// Windows 10's stand-in for the shadow Windows 11 gives it.
    let mutable halo : SettingsPopupShadow option = None
    let rounded (rect:RectangleF) radius =
        let path = new GraphicsPath()
        let d = min (radius*2.0f) (min rect.Width rect.Height)
        path.AddArc(rect.Left,rect.Top,d,d,180.0f,90.0f)
        path.AddArc(rect.Right-d,rect.Top,d,d,270.0f,90.0f)
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0.0f,90.0f)
        path.AddArc(rect.Left,rect.Bottom-d,d,d,90.0f,90.0f)
        path.CloseFigure()
        path
    let format = TextFormatFlags.NoPrefix
    let measureTitle text inset pictureWidth =
        let measure (value:string) = TextRenderer.MeasureText(value,font,Size(Int32.MaxValue,Int32.MaxValue),format)
        let full = measure text
        let width = max pictureWidth (min (Dpi.scale 470) (full.Width+2*inset))
        let lines = String.Join("\n",SettingsTextWrap.lines text font (width-2*inset))
        width,lines,(if lines=text then full.Height else (measure lines).Height)

    let titleLayout text inset =
        match picture with
        | Some image -> measureTitle text inset (image.Width+2*inset)
        | None ->
            let key = struct(text,Dpi.value())
            match textLayouts.TryGetValue key with
            | true,layout -> layout
            | _ ->
                let layout = measureTitle text inset 0
                if textLayouts.Count>=8 then textLayouts.Clear()
                textLayouts.Add(key,layout)
                layout

    // No "as this": Form's constructor reads CreateParams before F# initialization finishes.
    let mutable styled = false

    /// Above the strip and every window, never taking focus or the pointer.
    new() = new TabTitleTip(IntPtr.Zero)

    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| 0x08000000 ||| 0x00000080 ||| 0x00000008 ||| 0x00000020
        cp.ClassStyle <- cp.ClassStyle ||| SystemCorners.shadowClassStyle()
        cp
    override _.ShowWithoutActivation = true

    override this.OnPaintBackground(e) = e.Graphics.Clear((SettingsColors.current()).surface)
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        // Windows 11 outlines it with its own rounded corners.
        if not SystemCorners.supported.Value then
            e.Graphics.SmoothingMode <- SmoothingMode.AntiAlias
            use outline = rounded (RectangleF(0.0f,0.0f,float32(this.Width-1),float32(this.Height-1))) (float32(Dpi.scale 6))
            use pen = new Pen(p.border)
            e.Graphics.DrawPath(pen,outline)
        let inset = Dpi.scale 8
        TextRenderer.DrawText(e.Graphics,wrapped,this.Font,Rectangle(inset,Dpi.scale 5,this.Width-2*inset,textHeight),p.text,format)
        picture |> Option.iter(fun image ->
            let x = (this.Width-image.Width)/2
            let y = Dpi.scale 5+textHeight+Dpi.scale 6
            e.Graphics.DrawImageUnscaled(image,x,y)
            e.Graphics.SmoothingMode <- SmoothingMode.None
            use frame = new Pen(p.border)
            e.Graphics.DrawRectangle(frame,x,y,image.Width-1,image.Height-1))

    /// Below the strip at the pointer, or above it where the screen ends; wrapped past 470px, or
    /// past the picture's width, which the tip takes.
    member this.show(text:string,tabFont:Font,strip:Rectangle,?pointerX:int,?side:TabDock,?pointerY:int,?image:Bitmap) =
        picture |> Option.iter(fun previous -> if not (image |> Option.exists(fun image -> obj.ReferenceEquals(image,previous))) then previous.Dispose())
        picture <- image
        if not styled then
            styled <- true
            this.FormBorderStyle <- FormBorderStyle.None
            this.StartPosition <- FormStartPosition.Manual
            this.ShowInTaskbar <- false
            this.DoubleBuffered <- true
        // The tab's own size, cut to fit its row, read small on its own; at least 10pt, near the
        // settings window's help.
        let size = max tabFont.Size (10.0f*float32(Dpi.value())/float32(Dpi.system()))
        if isNull font || font.Name<>tabFont.Name || font.Size<>size then
            textLayouts.Clear()
            let previous = font
            font <- new Font(tabFont.FontFamily,size,FontStyle.Regular)
            this.Font <- font
            if not (isNull previous) then previous.Dispose()
        let inset = Dpi.scale 8
        let width,lines,lineHeight = titleLayout text inset
        wrapped <- lines
        textHeight <- lineHeight
        let height = textHeight+Dpi.scale 10+(picture |> Option.map(fun image -> image.Height+Dpi.scale 6) |> Option.defaultValue 0)
        // Kept on the strip's screen; a strip off every screen keeps its tip with it.
        let area =
            let screen = Screen.FromRectangle(strip).WorkingArea
            if screen.IntersectsWith(strip) then screen else Rectangle(Int32.MinValue/2,Int32.MinValue/2,Int32.MaxValue,Int32.MaxValue)
        let gap = Dpi.scale 4
        let below = strip.Bottom+gap
        let x,y =
            match side with
            | Some(TabDockLeft) | Some(TabDockRight) ->
                let preferRight = side=Some TabDockLeft
                let preferred = if preferRight then strip.Right+gap else strip.Left-gap-width
                let alternate = if preferRight then strip.Left-gap-width else strip.Right+gap
                let x = if preferred>=area.Left && preferred+width<=area.Right then preferred else alternate
                max area.Left (min x (area.Right-width)),max area.Top (min (defaultArg pointerY strip.Top) (area.Bottom-height))
            | _ ->
                let left = match pointerX with Some x -> x-Dpi.scale 12 | None -> strip.Left+(strip.Width-width)/2
                max area.Left (min left (area.Right-width)),
                (if below+height<=area.Bottom then below else max area.Top (strip.Top-gap-height))
        this.Bounds <- Rectangle(x,y,width,height)
        if not (SystemCorners.round this.Handle (SettingsColors.current()).border) then
            use shape = rounded (RectangleF(0.0f,0.0f,float32 width,float32 height)) (float32(Dpi.scale 6))
            let previousRegion = this.Region
            this.Region <- new Region(shape)
            if not (isNull previousRegion) then previousRegion.Dispose()
        this.Invalidate()
        if not this.Visible then
            if owner=IntPtr.Zero then this.Show()
            else this.Show({new IWin32Window with member _.Handle = owner})
        os.windowFromHwnd(this.Handle).makeTopMost()

    member this.hide() = if this.Visible then this.Hide()

    member private this.syncHalo() =
        if not SystemCorners.supported.Value && not SystemInformation.HighContrast && this.IsHandleCreated then
            if this.Visible && this.Width>0 then
                if halo.IsNone then halo <- Some(new SettingsPopupShadow(this,corner=6))
                halo |> Option.iter(fun shadow -> shadow.Show())
            else halo |> Option.iter(fun shadow -> shadow.Hide())
    override this.OnMove(e) = base.OnMove(e); this.syncHalo()
    override this.OnSizeChanged(e) = base.OnSizeChanged(e); this.syncHalo()
    override this.OnVisibleChanged(e) =
        base.OnVisibleChanged(e)
        if not this.Visible then textLayouts.Clear()
        this.syncHalo()

    override this.Dispose(disposing) =
        if disposing && not (isNull font) then
            font.Dispose()
            font <- null
        if disposing then
            halo |> Option.iter(fun shadow -> (shadow :> IDisposable).Dispose())
            halo <- None
            picture |> Option.iter(fun image -> image.Dispose())
            picture <- None
        base.Dispose(disposing)
