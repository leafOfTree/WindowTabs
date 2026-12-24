namespace Bemo
open System
open System.Drawing
open Bemo.Json

type ScreenEdge =
    | EdgeTop
    | EdgeBottom
    | EdgeLeft
    | EdgeRight

type ScreenCorner =
    | CornerTopLeft
    | CornerTopRight
    | CornerBottomLeft
    | CornerBottomRight

type ScreenEdgeInput = ScrollUp | ScrollDown | MiddleClick

type ScreenGestureSlot =
    | GlobalMiddleClick
    | EdgeInput of ScreenEdge * ScreenEdgeInput
    | HotCorner of ScreenCorner

type ScreenEdgeBinding = {
    up: GestureAction option
    down: GestureAction option
    middle: GestureAction option }

type MouseTriggerTable = {
    globalMiddle: GestureAction option
    edges: Map<ScreenEdge, ScreenEdgeBinding>
    corners: Map<ScreenCorner, GestureAction> }

/// Pure geometry, persistence, and dwell state machine for screen edge scrolling and hot corners.
/// Shared internal borders and corners between adjacent monitors are ignored so moving between
/// displays never misfires an action.
module MouseTriggers =
    let allEdges = [EdgeTop;EdgeBottom;EdgeLeft;EdgeRight]
    let allCorners = [CornerTopLeft;CornerTopRight;CornerBottomLeft;CornerBottomRight]
    let emptyEdge = { up=None; down=None; middle=None }
    let empty = { globalMiddle=None; edges=Map.empty; corners=Map.empty }

    let edgeKey = function EdgeTop -> "top" | EdgeBottom -> "bottom" | EdgeLeft -> "left" | EdgeRight -> "right"
    let parseEdge = function "top" -> Some EdgeTop | "bottom" -> Some EdgeBottom | "left" -> Some EdgeLeft | "right" -> Some EdgeRight | _ -> None
    let cornerKey = function CornerTopLeft -> "topLeft" | CornerTopRight -> "topRight" | CornerBottomLeft -> "bottomLeft" | CornerBottomRight -> "bottomRight"
    let parseCorner = function "topLeft" -> Some CornerTopLeft | "topRight" -> Some CornerTopRight | "bottomLeft" -> Some CornerBottomLeft | "bottomRight" -> Some CornerBottomRight | _ -> None

    let edgeBinding (table:MouseTriggerTable) edge = table.edges |> Map.tryFind edge |> Option.defaultValue emptyEdge
    let cornerAction (table:MouseTriggerTable) corner = table.corners |> Map.tryFind corner

    let setEdge (table:MouseTriggerTable) edge (binding:ScreenEdgeBinding) =
        let edges =
            if binding=emptyEdge then table.edges |> Map.remove edge
            else table.edges |> Map.add edge binding
        { table with edges=edges }

    let setCorner (table:MouseTriggerTable) corner (action:GestureAction option) =
        let corners =
            match action with
            | Some a -> table.corners |> Map.add corner a
            | None -> table.corners |> Map.remove corner
        { table with corners=corners }

    let action table = function
        | GlobalMiddleClick -> table.globalMiddle
        | EdgeInput(edge,input) ->
            let binding = edgeBinding table edge
            match input with ScrollUp -> binding.up | ScrollDown -> binding.down | MiddleClick -> binding.middle
        | HotCorner corner -> cornerAction table corner

    let slotId = function
        | GlobalMiddleClick -> "global-middle-click"
        | EdgeInput(edge,input) ->
            let key = match input with ScrollUp -> "up" | ScrollDown -> "down" | MiddleClick -> "middle"
            "edge-"+edgeKey edge+"-"+key
        | HotCorner corner ->
            let key = match corner with CornerTopLeft -> "top-left" | CornerTopRight -> "top-right" | CornerBottomLeft -> "bottom-left" | CornerBottomRight -> "bottom-right"
            "corner-"+key

    /// Old settings showed ordinary bindings first, then edges and corners in monitor order.
    let globalOrder (gestures:MouseGestureTable) triggers saved =
        let available =
            [ for binding in gestures.everywhere do yield binding.gesture
              if triggers.globalMiddle.IsSome then yield slotId GlobalMiddleClick
              for edge in allEdges do
                  for input in [ScrollUp;ScrollDown;MiddleClick] do
                      let slot = EdgeInput(edge,input)
                      if (action triggers slot).IsSome then yield slotId slot
              for corner in allCorners do
                  if triggers.corners.ContainsKey corner then yield slotId (HotCorner corner) ]
        let live = Set.ofList available
        (List.filter live.Contains saved @ available) |> List.distinct

    let setAction table slot next =
        match slot with
        | GlobalMiddleClick -> { table with globalMiddle=next }
        | EdgeInput(edge,input) ->
            let binding = edgeBinding table edge
            let updated =
                match input with
                | ScrollUp -> { binding with up=next }
                | ScrollDown -> { binding with down=next }
                | MiddleClick -> { binding with middle=next }
            setEdge table edge updated
        | HotCorner corner -> setCorner table corner next

    let read (token:JToken) =
        match token with
        | :? JObject as root ->
            let edges =
                match root.["edges"] with
                | :? JObject as obj ->
                    obj.Properties() |> Seq.choose(fun prop ->
                        parseEdge prop.Name |> Option.bind(fun edge ->
                            match prop.Value with
                            | :? JObject as item ->
                                let read name = match item.[name:string] with null -> None | value -> MouseGestures.readAction value
                                let binding = { up=read "up"; down=read "down"; middle=read "middle" }
                                if binding=emptyEdge then None else Some(edge,binding)
                            | _ -> None))
                    |> Map.ofSeq
                | _ -> Map.empty
            let corners =
                match root.["corners"] with
                | :? JObject as obj ->
                    obj.Properties() |> Seq.choose(fun prop ->
                        parseCorner prop.Name |> Option.bind(fun corner ->
                            MouseGestures.readAction prop.Value |> Option.map(fun action -> corner,action)))
                    |> Map.ofSeq
                | _ -> Map.empty
            let globalMiddle = match root.["globalMiddle"] with null -> None | action -> MouseGestures.readAction action
            { globalMiddle=globalMiddle; edges=edges; corners=corners }
        | _ -> empty

    let write (table:MouseTriggerTable) =
        let edges = JObject()
        for edge in allEdges do
            let b = edgeBinding table edge
            if b<>emptyEdge then
                let item = JObject()
                b.up |> Option.iter(fun a -> item.["up"] <- MouseGestures.writeAction a)
                b.down |> Option.iter(fun a -> item.["down"] <- MouseGestures.writeAction a)
                b.middle |> Option.iter(fun a -> item.["middle"] <- MouseGestures.writeAction a)
                edges.[edgeKey edge] <- item
        let corners = JObject()
        for corner in allCorners do
            cornerAction table corner |> Option.iter(fun a -> corners.[cornerKey corner] <- MouseGestures.writeAction a)
        let root = JObject(JProperty("edges",edges),JProperty("corners",corners))
        table.globalMiddle |> Option.iter(fun a -> root.["globalMiddle"] <- MouseGestures.writeAction a)
        root

    /// True when `other` sits immediately outside `screen` along `edge` at coordinate `x`/`y`.
    let private hasNeighborAlong (screens:Rectangle list) (screen:Rectangle) edge x y =
        let probe =
            match edge with
            | EdgeTop -> Point(x,screen.Top-1)
            | EdgeBottom -> Point(x,screen.Bottom)
            | EdgeLeft -> Point(screen.Left-1,y)
            | EdgeRight -> Point(screen.Right,y)
        screens |> List.exists(fun other -> other<>screen && other.Contains(probe))

    /// Which outer screen edge `(x, y)` lies on, within `band` physical pixels, excluding shared
    /// borders between adjacent displays.
    let edgeAt (screens:Rectangle list) (band:int) (x:int) (y:int) =
        let band = max 1 band
        screens |> List.tryFind(fun s -> s.Contains(x,y)) |> Option.bind(fun screen ->
            let candidates = [
                if y-screen.Top<band then yield EdgeTop,y-screen.Top
                if screen.Bottom-1-y<band then yield EdgeBottom,screen.Bottom-1-y
                if x-screen.Left<band then yield EdgeLeft,x-screen.Left
                if screen.Right-1-x<band then yield EdgeRight,screen.Right-1-x ]
            candidates
            |> List.filter(fun (edge,_) -> not (hasNeighborAlong screens screen edge x y))
            |> List.sortBy snd
            |> List.tryHead
            |> Option.map fst)

    /// Which outer screen corner `(x, y)` lies in, within `size` physical pixels of both edges,
    /// excluding corners touching an adjacent display.
    let cornerTargetAt (screens:Rectangle list) (size:int) (x:int) (y:int) =
        let size = max 1 size
        screens |> List.tryFind(fun s -> s.Contains(x,y)) |> Option.bind(fun screen ->
            let nearTop = y-screen.Top<size
            let nearBottom = screen.Bottom-1-y<size
            let nearLeft = x-screen.Left<size
            let nearRight = screen.Right-1-x<size
            let outer e1 e2 =
                not (hasNeighborAlong screens screen e1 x y) &&
                not (hasNeighborAlong screens screen e2 x y)
            if nearTop && nearLeft && outer EdgeTop EdgeLeft then Some CornerTopLeft
            elif nearTop && nearRight && outer EdgeTop EdgeRight then Some CornerTopRight
            elif nearBottom && nearLeft && outer EdgeBottom EdgeLeft then Some CornerBottomLeft
            elif nearBottom && nearRight && outer EdgeBottom EdgeRight then Some CornerBottomRight
            else None
            |> Option.map(fun corner -> corner,screen))

    let cornerAt screens size x y = cornerTargetAt screens size x y |> Option.map fst

    /// Distance from `(x, y)` to the given corner of `screen`, for leave-hysteresis.
    let cornerDistance (screen:Rectangle) corner x y =
        let cx,cy =
            match corner with
            | CornerTopLeft -> screen.Left,screen.Top
            | CornerTopRight -> screen.Right-1,screen.Top
            | CornerBottomLeft -> screen.Left,screen.Bottom-1
            | CornerBottomRight -> screen.Right-1,screen.Bottom-1
        max (abs(x-cx)) (abs(y-cy))

/// A claimed outer edge tolerates small inward movements on the same monitor.
type EdgeTriggerBuffer() =
    let mutable held : (Rectangle * ScreenEdge) option = None
    member _.reset() = held <- None
    member _.claim screens x y edge =
        held <- screens |> List.tryFind(fun (r:Rectangle) -> r.Contains(x,y)) |> Option.map(fun r -> r,edge)
    member _.band screens scale x y =
        let narrow = max 2 (int(Math.Round(3.0*scale)))
        let wide = max narrow (int(Math.Round(12.0*scale)))
        match held with
        | Some(r,edge) when r.Contains(x,y) && List.contains r screens &&
                            MouseTriggers.edgeAt screens wide x y=Some edge -> wide
        | _ -> held <- None; narrow

/// Keep both halves of a claimed click, even if the pointer leaves the edge or its binding changes.
type EdgeMiddleClick() =
    let mutable pressed : (ScreenEdge * GestureAction) option = None
    member _.pending = pressed.IsSome
    member _.down(target) =
        pressed <- target
        pressed.IsSome
    member _.up(target) =
        let start = pressed
        pressed <- None
        if start=target then start |> Option.map snd else None

/// Keeps fractional wheel movement on the edge where it began.
type EdgeWheelDelta() =
    let mutable previous = None
    let mutable remainder = 0
    member _.reset() =
        previous <- None
        remainder <- 0
    member _.steps(edge:ScreenEdge, delta:int) =
        if previous<>Some edge then remainder <- 0
        previous <- Some edge
        let total = remainder+delta
        remainder <- total % 120
        abs (total / 120)

/// Tracks hot-corner dwell time and leave-hysteresis so a corner fires once per visit.
type HotCornerTracker() =
    let mutable entered : ((ScreenCorner * Rectangle) * DateTime) option = None
    let mutable fired : (ScreenCorner * Rectangle) option = None

    let observeLeave leaveRadius (x:int) (y:int) =
        match fired with
        | Some(corner,screen) when not (screen.Contains(x,y)) || MouseTriggers.cornerDistance screen corner x y>=leaveRadius ->
            fired <- None
        | _ -> ()

    /// A held button cancels an unfinished dwell. A corner already fired still needs a real exit.
    member _.pause leaveRadius x y =
        entered <- None
        observeLeave leaveRadius x y

    member _.hasFired = fired.IsSome

    member _.progress(delayMs:int,now:DateTime) =
        match entered with
        | Some(_,since) when delayMs>0 -> max 0.0 (min 1.0 ((now-since).TotalMilliseconds/float delayMs))
        | _ -> 0.0

    member _.reset() =
        entered <- None
        fired <- None

    /// Advances the tracker with the current pointer position and returns a corner the moment it
    /// should fire.
    member _.update (screens:Rectangle list) (cornerSize:int) (leaveRadius:int) (delayMs:int) (x:int) (y:int) (now:DateTime) =
        match fired with
        | Some _ ->
            observeLeave leaveRadius x y
            None
        | None ->
            match MouseTriggers.cornerTargetAt screens cornerSize x y with
            | None ->
                entered <- None
                None
            | Some target ->
                let since =
                    match entered with
                    | Some(previous,since) when previous=target -> since
                    | _ -> now
                if (now-since).TotalMilliseconds>=float (max 0 delayMs) then
                    entered <- None
                    fired <- Some target
                    Some(fst target)
                else
                    entered <- Some(target,since)
                    None
