namespace Bemo
open System
open System.Drawing

type ContextMenuItem =
    | CmiRegular of CmiRegular
    /// Re-read checks and availability in place when several rows can be selected.
    | CmiLive of (unit -> CmiRegular)
    | CmiSeparator
    | CmiSection of string
    /// A note about the item above it, inset under it so it does not read as one more command.
    | CmiNote of string
    /// A single-line editor in a themed menu. Win32 menus use the fallback command.
    | CmiInput of CmiInput
    /// An add command that turns into an inline editor when chosen.
    | CmiAdd of CmiInput
    | CmiPopUp of CmiPopUp
    | CmiDeferred of text:string * load:(ResizeArray<Img> -> ContextMenuItem list)
    /// A submenu with an on/off indicator in its existing image gutter.
    | CmiMarkedSubmenu of text:string * active:(unit -> bool) * load:(ResizeArray<Img> -> ContextMenuItem list)

and CmiInput = {
    prompt: string
    submit: string
    accept: string -> string option
    fallback: unit -> unit }

and CmiRegular = {
    text: string
    image: Option<Img>
    click: unit -> unit
    flags: List2<int>
    }

and CmiPopUp = {
    text: string
    image: Option<Img>
    items: List2<ContextMenuItem>
    }

module ContextMenuItem =
    let current = function
        | CmiLive read -> CmiRegular(read())
        | CmiMarkedSubmenu(text,_,load) -> CmiDeferred(text,load)
        | item -> item

module MenuImages =
    /// Keep the rounded stroke inside the central two thirds of the dot.
    let drawTick (g:Graphics) (box:RectangleF) (ink:Color) =
        let state = g.Save()
        try
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
            let side = min box.Width box.Height
            let at x y = PointF(box.X+box.Width/2.f+x*side,box.Y+box.Height/2.f+y*side)
            use pen = new Pen(ink,max 1.f (side*0.144f))
            pen.StartCap <- Drawing2D.LineCap.Round
            pen.EndCap <- Drawing2D.LineCap.Round
            pen.LineJoin <- Drawing2D.LineJoin.Round
            g.DrawLines(pen,[|at -0.26f 0.f;at -0.08f 0.177f;at 0.26f -0.177f|])
        finally g.Restore(state)

    let private composeStrip (owned:ResizeArray<Img>) (icons:Image list) =
        if icons.IsEmpty then None
        else
            let size,gap = Dpi.scale 16,Dpi.scale 3
            let image = Img(new Bitmap(icons.Length*(size+gap)-gap,size))
            owned.Add image
            use g = Graphics.FromImage(image.bitmap)
            icons |> List.iteri(fun index icon -> g.DrawImage(icon,Rectangle(index*(size+gap),0,size,size)))
            Some image

    /// Compare the rendered pixels, including custom badges. The sequence hands over owned copies.
    let private distinctUpTo limit size (icons:seq<Image>) =
        use tile = new Bitmap(size,size)
        let seen = Collections.Generic.HashSet<int[]>(HashIdentity.Structural)
        let unique = ResizeArray<Image>()
        try
            use it = icons.GetEnumerator()
            while unique.Count<limit && it.MoveNext() do
                use icon = it.Current
                do
                    use g = Graphics.FromImage tile
                    g.Clear(Color.Transparent)
                    g.DrawImage(icon,Rectangle(0,0,size,size))
                let pixels = Array.zeroCreate<int> (size*size)
                let data = tile.LockBits(Rectangle(0,0,size,size),Imaging.ImageLockMode.ReadOnly,Imaging.PixelFormat.Format32bppArgb)
                try Runtime.InteropServices.Marshal.Copy(data.Scan0,pixels,0,pixels.Length)
                finally tile.UnlockBits data
                if seen.Add pixels then unique.Add(tile.Clone() :?> Image)
            List.ofSeq unique
        with _ ->
            for image in unique do image.Dispose()
            reraise()

    let distinctIcons size icons = distinctUpTo 6 size icons

    let groupStripLimit limit owned icons =
        let unique = distinctUpTo limit (Dpi.scale 16) icons
        try composeStrip owned unique
        finally
            for image in unique do image.Dispose()

    let groupStrip owned icons = groupStripLimit 6 owned icons

    /// A small status dot centred in the same gutter as a tag.
    let statusDot (color:Color) =
        let side = Dpi.scale 16
        let bitmap = new Bitmap(side,side)
        use g = Graphics.FromImage bitmap
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
        let diameter = float32 (Dpi.scale 9)
        let inset = (float32 side-diameter)/2.f
        use brush = new SolidBrush(color)
        g.FillEllipse(brush,inset,inset,diameter,diameter)
        bitmap

    /// Leave transparent space around the colour so native menus show a clean round dot.
    let colorDot side (color:Color) =
        let bitmap = new Bitmap(side,side)
        use g = Graphics.FromImage(bitmap)
        g.Clear(Color.Transparent)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use brush = new SolidBrush(color)
        let inset = max 1.0f (float32 side/16.0f)
        g.FillEllipse(brush,inset,inset,float32 side-inset*2.0f,float32 side-inset*2.0f)
        bitmap

    /// A tab colour as a rounded swatch with white sample text, as a tab in that colour reads; a dot
    /// that small hid how deep the colours are and how close some of them sit.
    let colorTab (width:int) (height:int) (color:Color) (text:string) =
        let bitmap = new Bitmap(width,height)
        use g = Graphics.FromImage(bitmap)
        g.Clear(Color.Transparent)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
        let w,h = float32 width,float32 height
        let corner = max 2.0f (h/2.0f)
        use path = new Drawing2D.GraphicsPath()
        path.AddArc(0.0f,0.0f,corner,corner,180.0f,90.0f)
        path.AddArc(w-corner,0.0f,corner,corner,270.0f,90.0f)
        path.AddArc(w-corner,h-corner,corner,corner,0.0f,90.0f)
        path.AddArc(0.0f,h-corner,corner,corner,90.0f,90.0f)
        path.CloseFigure()
        use brush = new SolidBrush(color)
        g.FillPath(brush,path)
        if not (String.IsNullOrEmpty text) then
            // Grey-scale smoothing: ClearType fringes on a transparent bitmap.
            g.TextRenderingHint <- Text.TextRenderingHint.AntiAliasGridFit
            // Bold: at this size a regular stroke falls between pixels and smooths to a faint grey.
            use font = new Font(SystemFonts.MenuFont.FontFamily,h*0.62f,FontStyle.Bold,GraphicsUnit.Pixel)
            use format = new StringFormat(Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center)
            let ink = if color.GetBrightness()>0.9f then Brushes.Black else Brushes.White
            g.DrawString(text,font,ink,RectangleF(0.0f,h*0.06f,w,h),format)
        bitmap

    /// A chosen tab colour: the swatch with its sample, inside a contrasting ring, so the mark sits in
    /// the gutter with the other items' ticks.
    let colorTabChosen (width:int) (height:int) (color:Color) =
        let bitmap = new Bitmap(width,height)
        use g = Graphics.FromImage(bitmap)
        g.Clear(Color.Transparent)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
        let w,h = float32 width,float32 height
        let rounded (x:float32) (y:float32) (w:float32) (h:float32) =
            let corner = max 2.0f (h/2.0f)
            let path = new Drawing2D.GraphicsPath()
            path.AddArc(x,y,corner,corner,180.0f,90.0f)
            path.AddArc(x+w-corner,y,corner,corner,270.0f,90.0f)
            path.AddArc(x+w-corner,y+h-corner,corner,corner,0.0f,90.0f)
            path.AddArc(x,y+h-corner,corner,corner,90.0f,90.0f)
            path.CloseFigure()
            path
        // The colour inside a contrasting ring at the swatch's edge, so the chosen colour stands out
        // from its neighbours, with a contrasting tick in place of its sample; the swatch keeps its
        // size, and so the gutter.
        let ring = max 1.0f (h/12.0f)
        use inner = rounded ring ring (w-2.0f*ring) (h-2.0f*ring)
        use brush = new SolidBrush(color)
        g.FillPath(brush,inner)
        use outline = rounded (ring/2.0f) (ring/2.0f) (w-ring) (h-ring)
        let ink = if color.GetBrightness()>0.9f then Color.Black else Color.White
        use pen = new Pen(ink,ring)
        g.DrawPath(pen,outline)
        drawTick g (RectangleF(0.f,0.f,w,h)) ink
        bitmap

    /// A menu item's image takes the place of its check mark, so a checked item needs a mark
    /// of its own: drawn over a copy, in black or white, whichever stands out from the image.
    let checkedCopy (source:Bitmap) =
        let copy = new Bitmap(source)
        use g = Graphics.FromImage(copy)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        let w,h = float32 copy.Width,float32 copy.Height
        let centre = source.GetPixel(copy.Width/2,copy.Height/2)
        let dark = 0.299*float centre.R+0.587*float centre.G+0.114*float centre.B < 140.0
        let inset = min w h / 8.f
        drawTick g (RectangleF(inset,inset,w-2.f*inset,h-2.f*inset)) (if dark then Color.White else Color.Black)
        copy

/// Flags of the menus here, beside Windows' MF_ ones, outside the bits those use.
module MenuItemFlags =
    /// Chosen, the item runs at once and the themed menu stays open, its items built again, so
    /// a colour can be picked and then remembered without opening the menu twice.
    let staysOpen = 0x20000000
    /// A preview beside the label, leaving the usual check column free.
    let inlineImage = 0x10000000
    /// A live command can become available when another submenu changes the session.
    let hidden = 0x08000000
    let native (flags:List2<int>) = flags.where(fun flag -> flag<>staysOpen && flag<>inlineImage && flag<>hidden)

/// Owns native menus and their copied bitmaps; source images remain the caller's.
type NativeContextMenu(items:List2<ContextMenuItem>) =
    let handlers = Collections.Generic.Dictionary<int,unit -> unit>()
    let roots = Collections.Generic.HashSet<IntPtr>()
    let bitmaps = ResizeArray<IntPtr>()
    let mutable disposed = false
    let mutable nextId = 0
    let cleanup() =
        if not disposed then
            disposed <- true
            for menu in roots do WinUserApi.DestroyMenu(menu) |> ignore
            for bitmap in bitmaps do WinGdiApi.DeleteObject(bitmap) |> ignore
    let rec create items =
        let menu = WinUserApi.CreatePopupMenu()
        roots.Add(menu) |> ignore
        let imageAt position isChecked image =
            image |> Option.iter(fun (image:Img) ->
                let side = max 1 (int(Math.Round(float(WinUserApi.GetSystemMetrics(SystemMetrics.SM_CXMENUCHECK))*float(Dpi.value())/float(Dpi.system()))))
                let handleOf (bitmap:Bitmap) =
                    // GetHbitmap composites RGB against this colour but retains alpha.
                    // Transparent is transparent white; black gives native menus premultiplied RGB.
                    let handle = bitmap.GetHbitmap(Color.FromArgb(0))
                    bitmaps.Add(handle)
                    handle
                use bitmap = image.resize(Sz(side,side)).bitmap
                let plain = handleOf bitmap
                let marked =
                    if isChecked then
                        use copy = MenuImages.checkedCopy bitmap
                        handleOf copy
                    else plain
                WinUserApi.SetMenuItemBitmaps(menu,position,MenuFlags.MF_BYPOSITION,plain,marked) |> ignore)
        items |> List.choose(fun item ->
            match ContextMenuItem.current item with
            | CmiRegular row when List.contains MenuItemFlags.hidden row.flags.list -> None
            | resolved -> Some(item,resolved))
        |> List.iteri(fun position (item,resolved) ->
            match resolved with
            | CmiLive _ | CmiMarkedSubmenu _ -> invalidArg "item" "Unresolved menu item"
            | CmiRegular item ->
                nextId <- nextId+1
                WinUserApi.AppendMenu(menu,(MenuItemFlags.native item.flags).append(MenuFlags.MF_STRING).reduce((|||)),nextId,item.text) |> ignore
                handlers.Add(nextId,item.click)
                imageAt position (item.flags.list |> List.exists(fun flag -> flag &&& MenuFlags.MF_CHECKED <> 0)) item.image
            | CmiSeparator -> WinUserApi.AppendMenu(menu,MenuFlags.MF_SEPARATOR,0,"") |> ignore
            | CmiSection text -> WinUserApi.AppendMenu(menu,MenuFlags.MF_STRING ||| MenuFlags.MF_GRAYED,0,text) |> ignore
            // A native menu draws no inset of its own.
            | CmiNote text -> WinUserApi.AppendMenu(menu,MenuFlags.MF_STRING ||| MenuFlags.MF_GRAYED,0," "+text) |> ignore
            | CmiInput input | CmiAdd input ->
                nextId <- nextId+1
                WinUserApi.AppendMenu(menu,MenuFlags.MF_STRING,nextId,input.prompt) |> ignore
                handlers.Add(nextId,input.fallback)
            | CmiDeferred(text,load) ->
                let sources = ResizeArray<Img>()
                try
                    let child = create (load sources)
                    if WinUserApi.AppendMenu(menu,MenuFlags.MF_POPUP,int child,text) then roots.Remove(child) |> ignore
                    match item with
                    | CmiMarkedSubmenu(_,active,_) when active() ->
                        use mark = MenuImages.statusDot SystemColors.MenuText
                        imageAt position false (Some(Img mark))
                    | _ -> ()
                finally
                    for image in sources do image.bitmap.Dispose()
            | CmiPopUp item ->
                let child = create item.items.list
                if WinUserApi.AppendMenu(menu,MenuFlags.MF_POPUP,int child,item.text) then roots.Remove(child) |> ignore
                imageAt position false item.image)
        menu
    let root = try create items.list with _ -> cleanup(); reraise()
    member _.handle = root
    member _.track hwnd (pt:Pt) =
        let id = WinUserApi.TrackPopupMenuEx(root,TrackPopupMenuFlags.TPM_RETURNCMD,pt.x,pt.y,hwnd,IntPtr.Zero)
        match handlers.TryGetValue(id) with true,action -> Some action | _ -> None
    interface IDisposable with member _.Dispose() = cleanup()

module Win32Menu =
    let show hwnd pt items =
        let action =
            use menu = new NativeContextMenu(items)
            menu.track hwnd pt
        action |> Option.iter(fun click -> click())
