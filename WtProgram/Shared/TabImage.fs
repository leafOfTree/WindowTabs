namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Drawing.Imaging
open System.IO
open System.Runtime.InteropServices

type TabImageLayout = RepeatImage | AcrossStrip | ActiveOnlyImage | EachTab

/// Keep only the cropped pixels. The main STA reads the PNG once, group threads
/// sample immutable, premultiplied pixels without sharing a GDI handle or a file.
[<Sealed>]
type TabImage private (png:string, size:Size, pixels:int[], side:TabImage option) =
    // Leave enough room for both variants, colours and metadata in a 256 KiB theme.
    static let maxBytes = 88*1024
    static let maxWidth,maxHeight = 2304,192

    static let snapshot png (bitmap:Bitmap) =
        let rect = Rectangle(Point.Empty,bitmap.Size)
        let pixels = Array.zeroCreate<int> (rect.Width*rect.Height)
        let data = bitmap.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb)
        try
            for y in 0..rect.Height-1 do
                Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,y*rect.Width,rect.Width)
        finally bitmap.UnlockBits data
        TabImage(png,rect.Size,pixels,None)

    member _.Png = png
    member _.Size = size
    member _.Side = side
    member internal _.Pixels = pixels

    /// A panorama and its per-tab column image share one variant's export budget.
    member internal _.TryWithSide(other:TabImage) =
        let bytes (s:string) = s.Length/4*3 - (if s.EndsWith("==") then 2 elif s.EndsWith("=") then 1 else 0)
        if other.Side.IsSome || bytes png+bytes other.Png>maxBytes then None
        else Some(TabImage(png,size,pixels,Some other))

    member internal this.WithoutSide() =
        if side.IsNone then this else TabImage(png,size,pixels,None)

    override this.Equals value =
        match value with
        | :? TabImage as other -> obj.ReferenceEquals(this,other) || (png.Length>0 && png=other.Png && side=other.Side)
        | _ -> false
    override _.GetHashCode() = png.GetHashCode()

    static member TryRead(data:string) =
        if String.IsNullOrEmpty data || data.Length>4*((maxBytes+2)/3) then None else
        try
            let bytes = Convert.FromBase64String data
            // Check the PNG signature and IHDR before asking GDI+ to decode an imported theme.
            let dimension i = (int bytes.[i+2] <<< 8) ||| int bytes.[i+3]
            let fits i limit = bytes.[i]=0uy && bytes.[i+1]=0uy && dimension i>0 && dimension i<=limit
            if bytes.Length<33 || bytes.Length>maxBytes || Convert.ToBase64String(bytes)<>data ||
               bytes.[0..15]<>[|137uy;80uy;78uy;71uy;13uy;10uy;26uy;10uy;0uy;0uy;0uy;13uy;73uy;72uy;68uy;82uy|] ||
               not (fits 16 maxWidth && fits 20 maxHeight) then None else
            use stream = new MemoryStream(bytes,false)
            use bitmap = new Bitmap(stream)
            if bitmap.Size<>Size(dimension 16,dimension 20) then None else
            Some(snapshot data bitmap)
        with
        | :? FormatException | :? ArgumentException | :? ExternalException | :? OutOfMemoryException -> None

    /// Preview uses a small raster without encoding a PNG on every pointer move.
    static member internal FromRegion(source:Bitmap,region:Rectangle,preview:bool) =
        if region.Width<1 || region.Height<1 || not (Rectangle(Point.Empty,source.Size).Contains region) then
            invalidArg "region" "The crop must be inside the source image."
        let bound = if preview then 900 else maxWidth
        let factor = min 1.0 (min (float bound/float region.Width) (float maxHeight/float region.Height))
        // GDI+ bicubic filters read beyond a source rectangle. Isolate the saved
        // crop first so pixels just outside it cannot bleed into the PNG.
        use clipped =
            if preview || region.Size=source.Size then null
            else source.Clone(region,PixelFormat.Format32bppArgb)
        let bitmap,origin = if isNull clipped then source,region.Location else clipped,Point.Empty
        let render scale =
            let px n = max 1 (int (round (float n*scale)))
            let size = Size(px region.Width,px region.Height)
            use image = new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb)
            do
                use g = Graphics.FromImage image
                g.CompositingMode <- CompositingMode.SourceCopy
                g.InterpolationMode <- if preview then InterpolationMode.Bilinear else InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode <- PixelOffsetMode.Half
                use attributes = new ImageAttributes()
                attributes.SetWrapMode(WrapMode.TileFlipXY)
                g.DrawImage(bitmap,Rectangle(Point.Empty,size),origin.X,origin.Y,region.Width,region.Height,GraphicsUnit.Pixel,attributes)
            if preview then Ok(snapshot "" image) else
            use encoded = new MemoryStream()
            image.Save(encoded,ImageFormat.Png)
            if encoded.Length<=int64 maxBytes then Ok(snapshot (Convert.ToBase64String(encoded.ToArray())) image)
            else Error encoded.Length
        let rec resize scale =
            match render scale with
            | Ok image -> image
            | Error length -> resize (scale * max 0.45 (min 0.9 (sqrt (float maxBytes/float length)*0.96)))
        resize factor

    static member Crop(source:Bitmap,region:Rectangle) = TabImage.FromRegion(source,region,false)
