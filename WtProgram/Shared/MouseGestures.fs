namespace Bemo
open System
open Bemo.Json

/// What a gesture does: a WindowTabs command by id, keys sent to the window it was drawn over,
/// one after another in the hotkey control's encoding, or an external program/command to run,
/// under a name of the user's (empty for the keys' or target's own name).
type GestureAction =
    | GestureCommand of string
    | GestureKeys of codes:int list * name:string
    | GestureRun of target:string * args:string * hidden:bool * name:string * autofill:ProgramAutofill option

/// A direction, key trigger or stable freehand ID, its normalized examples and the action to run.
type GestureBinding = { gesture:string; samples:GestureSample list; action:GestureAction }

/// An app's own gestures, by executable, over the ones every app has. Switched off, the app keeps
/// the right button to itself, the gestures every app has included.
type AppGestures = { path:string; enabled:bool; bindings:GestureBinding list }

type MouseGestureTable = {
    /// The gestures every app has, unless it has its own for the same gesture.
    everywhere: GestureBinding list
    /// Switched off, the gestures every app has are kept but used nowhere: an app off the list
    /// has none, one on it only its own.
    everywhereEnabled: bool
    apps: AppGestures list
    /// Executables whose preset was taken off the list, so seeing them again does not put it back.
    dismissed: string list }

/// What a stroke drawn so far reads as.
type GestureReading =
    /// Too short to be anything yet.
    | NoGesture
    | Gesture of string
    /// More than two strokes, or not along the four directions.
    | Unrecognized

module MouseGestures =
    let sameAction first second =
        match first,second with
        | GestureRun(p,a,h,n,_),GestureRun(q,b,i,m,_) -> (p,a,h,n)=(q,b,i,m)
        | _ -> first=second

    /// Every gesture there is: one stroke or two, along the four directions.
    let all = ["U";"D";"L";"R";"UL";"UR";"DL";"DR";"LU";"LD";"RU";"RD";"UD";"DU";"LR";"RL"]
    let arrow direction = match direction with 'U' -> "↑" | 'D' -> "↓" | 'L' -> "←" | _ -> "→"
    let arrows (gesture:string) = String.Join("",gesture |> Seq.map arrow)
    let keyId (code:int) = sprintf "key:%04X" code
    let tryKey (id:string) =
        if isNull id || id.Length<>8 || not (id.StartsWith("key:",StringComparison.Ordinal)) then None else
        match Int32.TryParse(id.Substring(4),Globalization.NumberStyles.AllowHexSpecifier,Globalization.CultureInfo.InvariantCulture) with
        | true,code when code<0x2000 && (code &&& 255)>0 && not (AltMenuMask.isMaskKey code) && id=keyId code -> Some code
        | _ -> None
    let defaults = [
        { samples=[]; gesture="UL"; action=GestureCommand "previous-tab" }
        { samples=[]; gesture="UR"; action=GestureCommand "next-tab" }
        { samples=[]; gesture="DR"; action=GestureCommand "close-tab" }
        { samples=[]; gesture="U"; action=GestureCommand "search-tabs" } ]
    let empty = { everywhere=defaults; everywhereEnabled=true; apps=[]; dismissed=[] }

    /// Runs the same way next to each other as one, their lengths added.
    let private join (runs:(char * float) seq) =
        runs |> Seq.fold(fun (joined:(char * float) list) (direction,length) ->
            match joined with
            | (last,sum)::rest when last=direction -> (last,sum+length)::rest
            | _ -> (direction,length)::joined) [] |> List.rev

    /// The strokes of a path of points, in physical pixels at `scale` times 96 DPI. A step of about
    /// 8 logical pixels gives a direction, and steps the same way add up to a stroke. Strokes
    /// shorter than 24 pixels are dropped as the wobble of a hand, and what that leaves the same
    /// way joins up, so a curved line stays one stroke; then those under a fifth of the whole go
    /// too, as the small detour of a turn. A path mostly dropped that way is a scribble, not a
    /// gesture with some wobble, and nothing is read from it. A second stroke turned straight
    /// back by a longer third, past where it turned, was the wrong way: up, left, then further
    /// right reads as up, right. Back to the first stroke's way, it is a zigzag, and nothing is read.
    let read (scale:float) (points:(int * int) list) =
        let step,shortest,least = 8.0*scale,24.0*scale,30.0*scale
        let strokes = ResizeArray<char * float>()
        let mutable anchor = match points with first::_ -> first | [] -> (0,0)
        for x,y in points do
            let dx,dy = float(x-fst anchor),float(y-snd anchor)
            let length = Math.Sqrt(dx*dx+dy*dy)
            if length>=step then
                let direction = if abs dx>abs dy then (if dx>0.0 then 'R' else 'L') else (if dy>0.0 then 'D' else 'U')
                if strokes.Count>0 && fst strokes.[strokes.Count-1]=direction then
                    strokes.[strokes.Count-1] <- (direction,snd strokes.[strokes.Count-1]+length)
                else strokes.Add((direction,length))
                anchor <- (x,y)
        let total = strokes |> Seq.sumBy snd
        if total<least then NoGesture
        else
            let firm = strokes |> Seq.filter(fun (_,length) -> length>=shortest) |> join
            let kept = firm |> List.filter(fun (_,length) -> length>=total*0.18) |> join
            let covered = kept |> List.sumBy snd
            let back a b = List.contains (String([|a;b|])) ["UD";"DU";"LR";"RL"]
            match kept with
            | _ when covered<total*0.7 -> Unrecognized
            | strokes when strokes.Length<=2 -> Gesture(String(strokes |> List.map fst |> Array.ofList))
            | [(first,_);(wrong,slip);(last,length)] when back wrong last && first<>last && length>slip -> Gesture(String([|first;last|]))
            | _ -> Unrecognized

    let appFor (table:MouseGestureTable) path = table.apps |> List.tryFind(fun app -> AppIdentity.same app.path path)
    /// Whether gestures are on for an app: off only when its own switch is.
    let enabledFor table path = appFor table path |> Option.forall(fun app -> app.enabled)
    /// The gestures every app has, as they apply: none while their switch is off.
    let everywhereInUse (table:MouseGestureTable) = if table.everywhereEnabled then table.everywhere else []
    /// Whether a right press over an app is held back to see if it is a gesture: only where some
    /// gesture does something there. With gestures set for one app alone, every other app's
    /// right-drag, a brush in an image editor say, was taken for a stroke and never reached it.
    let takesPresses table path =
        let hasStroke = List.exists(fun binding -> (tryKey binding.gesture).IsNone)
        let everywhere = everywhereInUse table
        match appFor table path with
        | Some app -> app.enabled && (hasStroke app.bindings || hasStroke everywhere)
        | None -> hasStroke everywhere
    /// What a gesture does over an app's window: its own binding, else the one every app has.
    let resolve table path gesture =
        match appFor table path with
        | Some app when not app.enabled -> None
        | found ->
            found |> Option.bind(fun app -> app.bindings |> List.tryFind(fun binding -> binding.gesture=gesture))
            |> Option.orElse (everywhereInUse table |> List.tryFind(fun binding -> binding.gesture=gesture))
    let effective table path =
        match appFor table path with
        | Some app when not app.enabled -> []
        | Some app -> app.bindings @ everywhereInUse table |> List.distinctBy(fun binding -> binding.gesture)
        | None -> everywhereInUse table

    let comparisonSamples direction sample binding =
        if binding.samples.IsEmpty && direction=Gesture binding.gesture then
            FreehandGesture.directionSample binding.gesture sample |> Option.toList
        else binding.samples

    let ranked bindings direction sample =
        let distanceTo = FreehandGesture.matchDistance sample
        bindings |> List.choose(fun binding ->
            let examples = comparisonSamples direction sample binding
            match examples with
            | [] -> None
            | _ ->
                let distance,closest =
                    examples |> List.map(fun saved -> distanceTo saved,saved) |> List.minBy fst
                Some(distance,(binding,closest)))
        |> List.sortBy fst

    let meetsSimilarity minimum distance = distance<=float (100-minimum)/100.0
    let selectRanked minimum scores =
        match scores with
        | (best,_)::(second,_)::_ when best=second -> Unrecognized
        | (best,binding)::_ when meetsSimilarity minimum best -> Gesture binding.gesture
        | _ -> Unrecognized

    let private rankStroke minimum bindings scale points direction =
        if bindings |> List.forall(fun binding -> binding.samples.IsEmpty) then direction,[] else
        match FreehandGesture.sample scale points with
        | None -> NoGesture,[]
        | Some sample ->
            let scores = ranked bindings direction sample
            let bindingsByScore = scores |> List.map(fun (distance,(binding,_)) -> distance,binding)
            // The similarity threshold belongs to freehand samples. A configured direction
            // still works on its own when none of those samples qualifies.
            let result =
                if bindingsByScore |> List.exists(fun (distance,binding) -> not binding.samples.IsEmpty && meetsSimilarity minimum distance) then
                    selectRanked minimum bindingsByScore
                elif bindings |> List.exists(fun binding -> binding.samples.IsEmpty && direction=Gesture binding.gesture) then direction
                else Unrecognized
            result,scores

    let recognitionDetails minimum bindings scale points = rankStroke minimum bindings scale points (read scale points)

    let recognize minimum bindings scale points = recognitionDetails minimum bindings scale points |> fst

    /// Where a stroke drawn so far can still go over an app: the gestures of two strokes that start
    /// with it and do something there.
    let continuations table path (gesture:string) =
        if gesture.Length<>1 then []
        else all |> List.filter(fun other -> other.Length=2 && other.[0]=gesture.[0]) |> List.choose(resolve table path)
    /// A direction prefix can suggest a second leg even when the stroke has no winning action yet.
    let drawingHint minimum table path scale points =
        let direction = read scale points
        let result,scores = rankStroke minimum (effective table path) scale points direction
        let next = match direction with Gesture prefix -> continuations table path prefix | _ -> []
        let binding = match result with Gesture id -> resolve table path id | _ -> None
        match binding with
        | Some winnerBinding ->
            let sample =
                match scores with
                | (_,(winner,saved))::_ when winner.gesture=winnerBinding.gesture && not winner.samples.IsEmpty -> Some saved
                | _ -> None
            Some(winnerBinding.gesture,binding,sample,next)
        | _ ->
            match direction with
            | Gesture prefix when not next.IsEmpty -> Some(prefix,None,None,next)
            | _ -> None

    /// An app's binding that takes the place of the one every app has for its gesture.
    let overrides table (binding:GestureBinding) = table.everywhere |> List.tryFind(fun other -> other.gesture=binding.gesture)
    /// The bindings with this one in, replacing one for the same gesture where it was.
    let bind (bindings:GestureBinding list) (binding:GestureBinding) =
        if bindings |> List.exists(fun other -> other.gesture=binding.gesture) then
            bindings |> List.map(fun other -> if other.gesture=binding.gesture then binding else other)
        else bindings @ [binding]
    let unbind (bindings:GestureBinding list) gesture = bindings |> List.filter(fun binding -> binding.gesture<>gesture)
    /// The binding for `old` changed into this one, where it was in the list; another binding for
    /// the gesture it now has gives way to it, as adding does.
    let rebind (bindings:GestureBinding list) (old:string) (binding:GestureBinding) =
        let others = bindings |> List.filter(fun other -> other.gesture=old || other.gesture<>binding.gesture)
        if others |> List.exists(fun other -> other.gesture=old) then
            others |> List.map(fun other -> if other.gesture=old then binding else other)
        else bind others binding
    let updateApp (table:MouseGestureTable) path (update:AppGestures -> AppGestures) =
        { table with apps=table.apps |> List.map(fun app -> if AppIdentity.same app.path path then update app else app) }
    /// An app on the list, its preset in when it has one, the preset no longer kept off.
    let addApp (table:MouseGestureTable) path (preset:GestureBinding list) =
        if (appFor table path).IsSome then table
        else { table with apps=table.apps @ [{ path=path; enabled=true; bindings=preset }]
                          dismissed=table.dismissed |> List.filter(fun name -> not (AppIdentity.same name path)) }
    /// An app off the list; one with a preset is remembered, so its preset does not come back.
    let removeApp (table:MouseGestureTable) path hasPreset =
        { table with apps=table.apps |> List.filter(fun app -> not (AppIdentity.same app.path path))
                     dismissed=if hasPreset && not (table.dismissed |> List.exists(AppIdentity.same path)) then table.dismissed @ [IO.Path.GetFileName path] else table.dismissed }
    /// An app seen running: one with a preset joins the list, unless its preset was taken off.
    let seen (table:MouseGestureTable) path (preset:GestureBinding list option) =
        match preset with
        | Some bindings when (appFor table path).IsNone && not (table.dismissed |> List.exists(AppIdentity.same path)) -> Some(addApp table path bindings)
        | _ -> None

    let readAction (item:JToken) =
        try
            match item.Value<string>("command") with
            | command when not (String.IsNullOrEmpty command) -> Some(GestureCommand command)
            | _ ->
                match item.Value<string>("run") with
                | target when not (String.IsNullOrWhiteSpace target) ->
                    let args = match item.Value<string>("args") with null -> "" | value -> value
                    let hidden = match item.["hidden"] with null -> false | _ -> item.Value<bool>("hidden")
                    let name = match item.Value<string>("name") with null -> "" | value -> value
                    Some(GestureRun(target,args,hidden,name,ProgramAutofill.read item))
                | _ ->
                    let name = item.Value<string>("name")
                    // One key as a number, as before there could be more; several as a list.
                    let codes =
                        match item.["keys"] with
                        | :? JArray as codes -> codes |> Seq.map(fun code -> code.ToObject<int>()) |> List.ofSeq
                        | null -> []
                        | code -> [code.ToObject<int>()]
                    // Older recordings could append the menu mask after an Alt or Win chord.
                    let codes = codes |> List.filter (AltMenuMask.isMaskKey >> not)
                    if codes.IsEmpty || List.contains 0 codes then None
                    else Some(GestureKeys(codes,(if isNull name then "" else name)))
        with _ -> None
    let writeActionProps (action:GestureAction) =
        match action with
        | GestureCommand command -> [JProperty("command",command)]
        | GestureKeys(codes,name) ->
            let keys = match codes with [code] -> box code | _ -> box (JArray(codes |> List.map(fun code -> box (JValue(int64 code))) |> Array.ofList))
            [JProperty("keys",keys);JProperty("name",name)]
        | GestureRun(target,args,hidden,name,autofill) ->
            [JProperty("run",target);JProperty("args",args);JProperty("hidden",hidden);JProperty("name",name)] @ ProgramAutofill.properties autofill
    let writeAction (action:GestureAction) =
        let obj = JObject()
        for prop in writeActionProps action do obj.Add(prop)
        obj
    let private readBinding (item:JToken) =
        try
            let gesture = item.Value<string>("gesture")
            let samples =
                match item.["samples"] with
                | :? JArray as examples ->
                    let valid (v:JToken) = v.Type=JTokenType.Integer && abs (v.ToObject<float>())<=1000.0
                    examples |> Seq.choose(function
                        | :? JArray as coords when coords.Count=2*FreehandGesture.count && Seq.forall valid coords ->
                            let values = coords |> Seq.map(fun v -> v.ToObject<int>()) |> Array.ofSeq
                            let sample = Array.init FreehandGesture.count (fun i -> values.[2*i],values.[2*i+1])
                            if Array.distinct sample |> Array.length>1 then Some sample else None
                        | _ -> None) |> List.ofSeq
                | _ -> []
            if List.contains gesture all || (tryKey gesture).IsSome then readAction item |> Option.map(fun action -> { gesture=gesture; samples=[]; action=action })
            elif not (isNull gesture) && gesture.StartsWith("free:") && not samples.IsEmpty then
                readAction item |> Option.map(fun action -> { gesture=gesture; samples=samples; action=action })
            else None
        with _ -> None
    let private readBindings (token:JToken) =
        match token with
        | :? JArray as items -> items |> Seq.choose readBinding |> Seq.distinctBy(fun binding -> binding.gesture) |> List.ofSeq
        | _ -> []
    let private writeBinding (binding:GestureBinding) =
        let obj = JObject(JProperty("gesture",binding.gesture))
        if not binding.samples.IsEmpty then
            obj.["samples"] <- JArray(binding.samples |> List.map(fun sample ->
                JArray(sample |> Array.collect(fun (x,y) -> [|box x;box y|])) :> JToken))
        for prop in writeActionProps binding.action do obj.Add(prop)
        obj
    /// The table as kept in the settings file; missing, the gestures every app starts with.
    let readTable (token:JToken) =
        match token with
        | :? JObject as table ->
            let apps =
                match table.["apps"] with
                | :? JArray as items ->
                    items |> Seq.choose(fun item ->
                        try
                            match item with
                            | :? JObject as app ->
                                let path = app.Value<string>("path")
                                if String.IsNullOrWhiteSpace path then None
                                else Some { path=path; enabled=(match app.["enabled"] with null -> true | _ -> app.Value<bool>("enabled")); bindings=readBindings app.["gestures"] }
                            | _ -> None
                        with _ -> None)
                    |> Seq.distinctBy(fun app -> AppIdentity.key app.path) |> List.ofSeq
                | _ -> []
            let dismissed =
                match table.["dismissed"] with
                | :? JArray as names -> names |> Seq.choose(fun name -> try Some(name.ToObject<string>()) with _ -> None) |> Seq.filter(String.IsNullOrWhiteSpace >> not) |> List.ofSeq
                | _ -> []
            { everywhere=(match table.["global"] with null -> defaults | everywhere -> readBindings everywhere)
              everywhereEnabled=(try (match table.["globalEnabled"] with null -> true | _ -> table.Value<bool>("globalEnabled")) with _ -> true)
              apps=apps; dismissed=dismissed }
        | _ -> empty
    let writeTable (table:MouseGestureTable) =
        JObject(JProperty("global",JArray(table.everywhere |> List.map writeBinding)),
                JProperty("globalEnabled",table.everywhereEnabled),
                JProperty("apps",JArray(table.apps |> List.map(fun app ->
                    JObject(JProperty("path",app.path),JProperty("enabled",app.enabled),JProperty("gestures",JArray(app.bindings |> List.map writeBinding)))))),
                JProperty("dismissed",JArray(table.dismissed |> List.map(fun name -> JValue(name)))))
