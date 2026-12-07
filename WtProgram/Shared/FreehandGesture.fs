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
    let private alignedDistance (a:GestureSample) (b:GestureSample) =
        let mutable dot,cross,energy = 0.0,0.0,0.0
        for i in 0..count-1 do
            let x,y = a.[i]
            let u,v = b.[i]
            dot <- dot+float(x*u+y*v)
            cross <- cross+float(x*v-y*u)
            energy <- energy+float(x*x+y*y+u*u+v*v)
        let limit = Math.PI/15.0
        let angle = max -limit (min limit (atan2 cross dot))
        sqrt(max 0.0 ((energy-2.0*(dot*cos angle+cross*sin angle))/float count))/1000.0,angle

    let distance a b = alignedDistance a b |> fst

    let private rotate angle points =
        let c,s = cos angle,sin angle
        points |> Array.map(fun (x,y) -> x*c-y*s,x*s+y*c)

    let private coordinates (sample:GestureSample) =
        sample |> Array.map(fun (x,y) -> float x/1000.0,float y/1000.0)

    /// Symmetric DTW steps; each alignment traverses a total weight of 2 * count.
    let constrainedDtw a b =
        let _,angle = alignedDistance a b
        let left,right = coordinates a |> rotate angle,coordinates b
        let mutable previous = Array.create (count+1) infinity
        let mutable current = Array.create (count+1) infinity
        previous.[0] <- 0.0
        for i in 1..count do
            let x,y = left.[i-1]
            Array.fill current 0 current.Length infinity
            for j in max 1 (i-6)..min count (i+6) do
                let u,v = right.[j-1]
                let cost = (x-u)*(x-u)+(y-v)*(y-v)
                current.[j] <- min (previous.[j-1]+2.0*cost) ((min current.[j-1] previous.[j])+cost)
            let completed = current
            current <- previous
            previous <- completed
        sqrt(previous.[count]/float(2*count))

    /// Simplify only for counting turns; DTW still compares all 48 points. Excursions
    /// within 2.5% of the longest side are absorbed into the same straight segment.
    let private reversals (points:GestureSample) =
        let vertices = ResizeArray<int * int>()
        vertices.Add(points.[0])
        let rec simplify first last =
            let x,y = points.[first]
            let u,v = points.[last]
            let dx,dy = u-x,v-y
            let span = float (max 1 (dx*dx+dy*dy))
            let mutable maxError = 25.0*25.0
            let mutable split = first
            for i in first+1..last-1 do
                let px,py = points.[i]
                let ax,ay = px-x,py-y
                let t = max 0.0 (min 1.0 (float (ax*dx+ay*dy)/span))
                let ex,ey = float ax-t*float dx,float ay-t*float dy
                let error = ex*ex+ey*ey
                if error>maxError then
                    maxError <- error
                    split <- i
            if split=first then vertices.Add(points.[last])
            else
                simplify first split
                simplify split last
        simplify 0 (points.Length-1)
        let mutable turns = 0
        for i in 1..vertices.Count-2 do
            let x,y = vertices.[i]
            let px,py = vertices.[i-1]
            let nx,ny = vertices.[i+1]
            let ax,ay = px-x,py-y
            let bx,by = nx-x,ny-y
            let a2,b2 = ax*ax+ay*ay,bx*bx+by*by
            let dot = float (ax*bx+ay*by)
            // Both arms must span 8% of the stroke and reverse direction by at least 120 degrees.
            if min a2 b2>=80*80 && dot>0.0 && 4.0*dot*dot>=float a2*float b2 then
                turns <- turns+1
        turns

    let matchDistance drawn =
        let drawnTurns = reversals drawn
        fun saved ->
            let extra = max 0 (drawnTurns-reversals saved)
            constrainedDtw drawn saved + 0.04*float extra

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
