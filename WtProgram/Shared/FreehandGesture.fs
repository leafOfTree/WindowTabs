namespace Bemo
open System

/// Equally spaced points centred on the stroke, in thousandths of its longest side.
type GestureSample = (int * int) array

module FreehandGesture =
    let count = 48
    let private length x y = sqrt (x*x+y*y)
    /// Arc-length sampling keeps drawing speed out of the comparison. Uniform scaling preserves aspect ratio.
    let sample scale (points:(int * int) list) : GestureSample option =
        let path = ResizeArray<float * float>()
        let mutable total = 0.0
        for x,y in points do
            let px,py = float x,float y
            if path.Count=0 then path.Add(px,py)
            else
                let ax,ay = path.[path.Count-1]
                let step = length (px-ax) (py-ay)
                if step>=max 0.001 (2.0*scale) then
                    total <- total+step
                    path.Add(px,py)
        if path.Count<2 || total<30.0*scale then None else
        let mutable segment = 1
        let mutable offset = 0.0
        let segmentLength i =
            let x,y = path.[i]
            let a,b = path.[i-1]
            length (x-a) (y-b)
        let mutable span = segmentLength segment
        let samples = Array.init count (fun i ->
            let pos = total*float i/float(count-1)
            while segment<path.Count-1 && offset+span<pos do
                offset <- offset+span
                segment <- segment+1
                span <- segmentLength segment
            let a,b = path.[segment-1]
            let x,y = path.[segment]
            let t = min 1.0 ((pos-offset)/span)
            a+(x-a)*t,b+(y-b)*t)
        let extent f = (samples |> Array.maxBy f |> f) - (samples |> Array.minBy f |> f)
        let side = max (extent fst) (extent snd)
        if side<max 0.001 (14.0*scale) then None else
        let cx,cy = Array.averageBy fst samples,Array.averageBy snd samples
        Some(samples |> Array.map(fun (x,y) -> int(round ((x-cx)*1000.0/side)),int(round ((y-cy)*1000.0/side))))

    /// RMS distance at the best rotation within twelve degrees; ordered points retain drawing direction.
    let distance (a:GestureSample) (b:GestureSample) =
        let mutable dot,cross,energy = 0.0,0.0,0.0
        for i in 0..count-1 do
            let x,y = a.[i]
            let u,v = b.[i]
            dot <- dot+float(x*u+y*v)
            cross <- cross+float(x*v-y*u)
            energy <- energy+float(x*x+y*y+u*u+v*v)
        let limit = Math.PI/15.0
        let angle = max -limit (min limit (atan2 cross dot))
        sqrt(max 0.0 ((energy-2.0*(dot*cos angle+cross*sin angle))/float count))/1000.0

    /// Compare a direction gesture using the actual lengths of its legs, including a reversal.
    let directionSample (gesture:string) (points:GestureSample) =
        let start = points.[0]
        let last = points.[points.Length-1]
        let axis = function 'L' | 'R' -> fst | _ -> snd
        let leg d a b =
            let amount = max 1 (abs (axis d b-axis d a))
            match d with 'L' -> -amount,0 | 'R' -> amount,0 | 'U' -> 0,-amount | _ -> 0,amount
        let first = gesture.[0]
        let extreme = if first='L' || first='U' then Array.minBy else Array.maxBy
        let turn = extreme (axis first) points
        let x,y = leg first start (if gesture.Length=1 then last else turn)
        let corners =
            if gesture.Length=1 then [0,0;x,y]
            else
                let dx,dy = leg gesture.[1] turn last
                [0,0;x,y;x+dx,y+dy]
        sample 0.0 corners
