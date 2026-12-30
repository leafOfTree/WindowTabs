namespace Bemo

open System
open System.Drawing
open System.Drawing.Drawing2D

/// The switcher and tab strip use the same icon palette and bevel on their cards.
module internal MagicCardStyle =
    let cyan = Color.FromArgb(64,236,255)
    let gold = Color.FromArgb(255,168,38)

    /// Keep the original dominant hue. Neighbouring shades can make up a
    /// second colour together, including reds on opposite sides of 0 degrees.
    let frameColors (image:Bitmap) =
        let buckets = Collections.Generic.Dictionary<int,int * int * int * int>()
        let mutable opaque,vivid = 0,0
        for y in 0..2..image.Height-1 do
            for x in 0..2..image.Width-1 do
                let c = image.GetPixel(x,y)
                if c.A>180uy then
                    opaque <- opaque+1
                    if c.GetSaturation()>0.28f && c.GetBrightness()>0.12f && c.GetBrightness()<0.9f then
                        vivid <- vivid+1
                        let key = int(c.GetHue()/30.0f)
                        let n,r,g,b = match buckets.TryGetValue key with true,v -> v | _ -> 0,0,0,0
                        buckets.[key] <- n+1,r+int c.R,g+int c.G,b+int c.B
        if vivid=0 then Color.SlateGray,Color.SlateGray else
        let ranked = buckets.Values |> Seq.sortByDescending(fun (n,_,_,_) -> n) |> Seq.toArray
        let color (n,r,g,b) = Color.FromArgb(r/n,g/n,b/n)
        let first = color ranked.[0]
        let distance (a:Color) (b:Color) =
            let delta = abs(a.GetHue()-b.GetHue())
            min delta (360.0f-delta)
        let other = ranked |> Array.filter(fun bucket -> distance first (color bucket)>=55.0f)
        if other.Length=0 then first,first else
        let nearby seed =
            let center = color seed
            other |> Array.filter(fun bucket -> distance center (color bucket)<=40.0f)
            |> Array.reduce(fun (n,r,g,b) (m,x,y,z) -> n+m,r+x,g+y,b+z)
        let n,r,g,b = other |> Array.map nearby |> Array.maxBy(fun (n,_,_,_) -> n)
        // Ignore small accents on both colourful and mostly neutral icons.
        if n>=3 && n*6>=vivid && n*8>=opaque then first,color(n,r,g,b) else first,first

    let mute (c:Color) =
        let gray = (int c.R*3+int c.G*6+int c.B)/10
        let channel value = (int value*55+gray*10)/100+7
        Color.FromArgb(channel c.R,channel c.G,channel c.B)

    let tint (inner:RectangleF) (baseColor:Color) (accent:Color) =
        let light c = min 255 (int c+22)
        let dark c = int c*3/4
        let brush = new LinearGradientBrush(inner,Color.FromArgb(light baseColor.R,light baseColor.G,light baseColor.B),Color.FromArgb(dark accent.R,dark accent.G,dark accent.B),45.0f)
        if baseColor<>accent then
            let blend = Blend(4)
            blend.Positions <- [|0.0f;0.28f;0.72f;1.0f|]
            blend.Factors <- [|0.0f;0.10f;0.90f;1.0f|]
            brush.Blend <- blend
        brush

    let bevel (inner:RectangleF) =
        new LinearGradientBrush(inner,Color.FromArgb(154,255,242,207),Color.FromArgb(155,20,14,13),65.0f)
