namespace Bemo

open System
open System.Drawing
open System.Drawing.Imaging
open System.Runtime.InteropServices
open Bemo.Win32.Forms

/// An exterior alpha mask, independent of tab colour and text.
module TabShadow =
    let private maskFor opaque (bitmap:Bitmap) =
        // Bitmap.Width crosses into GDI+. Read it once, outside the pixel loop.
        let width,height = bitmap.Width,bitmap.Height
        let rect = Rectangle(0, 0, width, height)
        let data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb)
        try
            let row = Array.zeroCreate<byte> (width * 4)
            let mask = Array.zeroCreate<byte> (width * height)
            for y in 0 .. height - 1 do
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length)
                let start = y*width
                for x in 0 .. width - 1 do
                    // The strip uses alpha=1 for otherwise empty hit-test areas.
                    let a = row.[x * 4 + 3]
                    mask.[start+x] <- if a <= 1uy then 0uy elif a>=opaque then 255uy else a
            mask
        finally
            bitmap.UnlockBits(data)

    let silhouette bitmap = maskFor 255uy bitmap
    /// Glass transmits the backdrop. Its title and hover state must not cast
    /// extra shadows inside the strip or invalidate a cached outer shadow.
    let glassSilhouette bitmap = maskFor (byte TabGlass.minAlpha) bitmap

    /// A row of tabs over a window's lower edge stands on an edge that goes on beyond it, the
    /// taskbar or the desktop, so its shadow runs on to that edge instead of fading into a junction.
    let flushOn (dock:TabDock) (direction:TabDirection) = dock=TabDockBottom && direction=TabUp

    type private Scratch() =
        let mutable horizontal = Array.empty<float>
        let mutable prefix = Array.empty<int>
        let mutable pixels = Array.empty<byte>
        let mutable colMinY = Array.empty<int>
        let mutable colMaxY = Array.empty<int>
        /// `flush`: the strip's last row goes on beyond the shadow, so its sides run on to that row.
        member _.Render(width, height, mask:byte[], padding, direction, ?allSides:bool, ?flush:bool) =
            let w = width + padding * 2
            let allSides = defaultArg allSides false
            let flush = defaultArg flush false
            let h = height + padding * (if allSides then 2 else 1)
            if horizontal.Length < w*h then horizontal <- Array.zeroCreate (w*h)
            if prefix.Length < width+1 then prefix <- Array.zeroCreate (width+1)
            if pixels.Length < w*4 then pixels <- Array.zeroCreate (w*4)
            if colMinY.Length < w then colMinY <- Array.zeroCreate w
            if colMaxY.Length < w then colMaxY <- Array.zeroCreate w
            Array.Clear(horizontal,0,w*h)
            for x in 0 .. w - 1 do
                colMinY.[x] <- h
                colMaxY.[x] <- -1
            let sigma = float padding / 3.0
            let weights = Array.init (padding * 2 + 1) (fun i ->
                let d = float (i - padding)
                exp (-d * d / (2.0 * sigma * sigma)))
            let total = Array.sum weights
            let kernel = weights |> Array.map (fun v -> v / total)
            let mutable solid = 0.0
            for weight in kernel do solid <- solid + weight
            let fullSum = 255 * kernel.Length
            let mutable globalMinY = h
            let mutable globalMaxY = -1
            for y in padding .. padding + height - 1 do
                let sy = y - padding
                let rowBase = (if direction=TabDown then height-1-sy else sy) * width
                prefix.[0] <- 0
                for x in 0 .. width - 1 do prefix.[x+1] <- prefix.[x] + int mask.[rowBase + x]
                if prefix.[width] > 0 then
                    if y < globalMinY then globalMinY <- y
                    globalMaxY <- y
                    let rowOffset = y * w
                    for x in 0 .. w - 1 do
                        let left,right = max 0 (x-padding*2), min width (x+1)
                        let sum = prefix.[right] - prefix.[min width left]
                        if sum <> 0 then
                            let mutable v = if sum = fullSum then solid else 0.0
                            // Long opaque or empty runs need no convolution. At edges,
                            // preserve the original kernel and summation order exactly.
                            if sum <> fullSum then
                                let kStart = max -padding (padding - x)
                                let kEnd = min padding (padding + width - 1 - x)
                                for k in kStart .. kEnd do
                                    let m = mask.[rowBase + (x + k - padding)]
                                    if m <> 0uy then
                                        v <- v + (float m / 255.0) * kernel.[k + padding]
                            horizontal.[rowOffset + x] <- v
                            if y < colMinY.[x] then colMinY.[x] <- y
                            colMaxY.[x] <- y
            let bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb)
            let data = bitmap.LockBits(Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb)
            // Fade the side tails into the window junction, unless the strip stands flush on an
            // edge that goes on. No bottom shadow row.
            let fadeHeight = max 1 (padding / 3)
            try
              for y in 0 .. h - 1 do
                Array.Clear(pixels,0,w*4)
                let fade = if allSides || flush then 1.0 else min 1.0 (float (h - 1 - y) / float fadeHeight)
                if fade > 0.0 && globalMaxY >= 0 && y + padding >= globalMinY && y - padding <= globalMaxY then
                    let inMaskY = y >= padding && y < padding + height
                    let maskRowBase =
                        if inMaskY then (if direction=TabDown then height-1-(y-padding) else y-padding) * width
                        else 0
                    for x in 0 .. w - 1 do
                        let maxY = colMaxY.[x]
                        if maxY >= 0 && y + padding >= colMinY.[x] && y - padding <= maxY then
                            // The helper is owned by (and above) the strip; cut the tabs out.
                            let sx = x - padding
                            let maskAlpha =
                                if inMaskY && sx >= 0 && sx < width then mask.[maskRowBase + sx]
                                else 0uy
                            if maskAlpha < 255uy then
                                let exterior = if maskAlpha = 0uy then 1.0 else 1.0 - float maskAlpha / 255.0
                                let kStart = max -padding (colMinY.[x] - y)
                                let kEnd = min padding (maxY - y)
                                let mutable v = 0.0
                                for k in kStart .. kEnd do
                                    let hv = horizontal.[(y + k) * w + x]
                                    if hv <> 0.0 then
                                        v <- v + hv * kernel.[k + padding]
                                // The last row goes on below the bitmap: the sides run on to the edge.
                                if flush && maxY = h - 1 then
                                    for k in maxY - y + 1 .. padding do
                                        v <- v + horizontal.[maxY * w + x] * kernel.[k + padding]
                                pixels.[x * 4 + 3] <- byte (Math.Round(64.0 * v * exterior * fade))
                let targetY = if direction=TabDown then h-1-y else y
                Marshal.Copy(pixels, 0, IntPtr.Add(data.Scan0, targetY * data.Stride), w * 4)
            finally
                bitmap.UnlockBits(data)
            bitmap

    /// Keep one idle workspace across groups. Concurrent paints never wait for another STA.
    let mutable private spare : Scratch option = None
    type Renderer() =
        member _.Render(width, height, mask:byte[], padding, direction, ?allSides:bool, ?flush:bool) =
            let workspace =
                match Threading.Interlocked.Exchange(&spare,None) with
                | Some cached -> cached
                | None -> Scratch()
            try
                workspace.Render(width,height,mask,padding,direction,?allSides=allSides,?flush=flush)
            finally
                Threading.Interlocked.Exchange(&spare,Some workspace) |> ignore

    /// Padding exists above and beside the strip, never below it.
    let render width height mask padding = Renderer().Render(width,height,mask,padding,TabUp)

    /// Blur the combined preview so the junction inside it stays solid.
    let withDragShadow padding (preview:Img) =
        let bitmap = Renderer().Render(preview.width,preview.height,silhouette preview.bitmap,padding,TabUp,allSides=true)
        try
            use g = Graphics.FromImage(bitmap)
            g.DrawImageUnscaled(preview.bitmap,padding,padding)
            Img(bitmap)
        with _ ->
            bitmap.Dispose()
            reraise()

/// An owned, nonactivating, click-through window. Ownership keeps its stacking
/// with the tab strip, without making it globally topmost or changing tab bounds.
type TabShadowWindow(os:OS, owner:IntPtr) =
    let renderer = TabShadow.Renderer()
    let mutable padding = max 3 (Dpi.scale 15)
    let helper =
        os.createWindow (fun msg -> msg.def()) WindowsStyles.WS_POPUP
            (WindowsExtendedStyles.WS_EX_LAYERED |||
             WindowsExtendedStyles.WS_EX_TOOLWINDOW |||
             WindowsExtendedStyles.WS_EX_NOACTIVATE |||
             WindowsExtendedStyles.WS_EX_TRANSPARENT)
    let window = os.windowFromHwnd(helper.hwnd)
    let mutable enabled = false
    let mutable direction = TabUp
    let mutable opacity = 255uy
    let mutable cached : (int * int * byte[] * TabDirection * bool * Bitmap) option = None
    do window.setParent(os.windowFromHwnd(owner))

    member private this.location =
        let pt = (os.windowFromHwnd(owner)).bounds.location
        Pt(pt.x - padding, pt.y - (if direction = TabUp then padding else 0))

    member this.sync() =
        let parent = os.windowFromHwnd(owner)
        if parent.isVisible && enabled then
            // Activation and owner changes may hide/reorder owned popups after
            // the strip was painted. Restore pixels and adjacency explicitly.
            cached |> Option.iter (fun (_, _, _, _, _, bitmap) ->
                Win32Helper.UpdateLayeredWindow(helper.hwnd, this.location.Point, bitmap, opacity))
            let previous = parent.prevZorder
            if previous.hwnd <> helper.hwnd then window.insertAfter(previous)
            if not window.isVisible then window.showNoActivate()
        else window.hide()

    member this.hide() =
        enabled <- false
        window.hide()

    member _.moveTarget(pt:Pt) =
        if enabled && window.isVisible then
            Some(helper.hwnd,Pt(pt.x-padding,pt.y-(if direction=TabUp then padding else 0)))
        else None

    member this.move() =
        let parent = os.windowFromHwnd(owner)
        if parent.isVisible && enabled then
            window.updateLocation(this.location)
            if not window.isVisible then window.showNoActivate()
        else window.hide()

    /// `flush`: the row stands on an edge that goes on beyond it (`TabShadow.flushOn`).
    member this.update(image:Img, alpha:byte, newDirection:TabDirection, ?flush:bool, ?glass:bool, ?silhouette:byte[]) =
        let flush = defaultArg flush false
        let nextPadding = max 3 (Dpi.scale 15)
        if nextPadding <> padding then
            cached |> Option.iter(fun (_,_,_,_,_,bitmap) -> bitmap.Dispose())
            cached <- None
            padding <- nextPadding
        let mask =
            match silhouette with
            | Some cachedMask -> cachedMask
            | None when defaultArg glass false -> TabShadow.glassSilhouette image.bitmap
            | None -> TabShadow.silhouette image.bitmap
        let bitmap,reused =
            match cached with
            | Some(w, h, previous, previousDirection, previousFlush, bitmap) when w = image.width && h = image.height && previousDirection = newDirection && previousFlush = flush && previous = mask -> bitmap,true
            | previous ->
                let bitmap = renderer.Render(image.width,image.height,mask,padding,newDirection,flush=flush)
                previous |> Option.iter (fun (_, _, _, _, _, old) -> old.Dispose())
                cached <- Some(image.width, image.height, mask, newDirection, flush, bitmap)
                bitmap,false
        let retained = reused && enabled && opacity=alpha && window.isVisible
        direction <- newDirection
        opacity <- alpha
        enabled <- true
        // The compositor already has an unchanged shadow. Activation and
        // visibility recovery still force an upload through sync().
        let target = this.location
        if retained then
            if window.bounds.location<>target then window.updateLocation(target)
        else
            Win32Helper.UpdateLayeredWindow(helper.hwnd,target.Point,bitmap,alpha)
            if not window.isVisible then window.showNoActivate()

    interface IDisposable with
        member this.Dispose() =
            (helper :?> IDisposable).Dispose()
            cached |> Option.iter (fun (_, _, _, _, _, bitmap) -> bitmap.Dispose())
            cached <- None
