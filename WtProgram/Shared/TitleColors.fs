namespace Bemo
open System
open System.Collections.Generic
open Bemo.Json

/// Tab colours kept by window title, in `tabTitleColors`: a window opened again under the same
/// name takes its colour, after its app or Windows restarted too. The tab menu and the palette
/// keep exact titles; the settings file can also match part of a title, as app rules do.
module TitleColors =
    let exact = 0
    /// Why a rule cannot be kept: it would match nothing, or everything.
    let private isValid (rule:TabTitleColor) =
        let filled = not (String.IsNullOrWhiteSpace rule.processPath) && not (String.IsNullOrWhiteSpace rule.title)
        filled && (Theme.parseTabColor rule.color).IsSome &&
        (try WindowTitleMatcher.compileIgnoringCase rule.matchType rule.title |> ignore; true with _ -> false)

    /// An entry that cannot be used is left out, and the others still apply.
    let read (root:JObject) : TabTitleColor list =
        match root.["tabTitleColors"] with
        | :? JArray as items ->
            items |> Seq.choose(fun item ->
                try
                    let text key =
                        match item.[key] with
                        | value when not (isNull value) && value.Type=JTokenType.String -> value.Value<string>()
                        | _ -> ""
                    let matchType =
                        match item.["matchType"] with
                        | value when not (isNull value) && value.Type=JTokenType.Integer -> value.Value<int>()
                        | _ -> exact
                    let rule : TabTitleColor = { processPath=text "processPath"; title=text "title"; matchType=matchType; color=text "color" }
                    if isValid rule then Some rule else None
                with _ -> None)
            |> Seq.toList
        | _ -> []

    let write (rules:TabTitleColor list) =
        JArray(rules |> List.filter isValid |> List.map(fun rule ->
            let item = JObject(JProperty("processPath",rule.processPath),JProperty("title",rule.title),JProperty("color",rule.color))
            if rule.matchType<>exact then item.Add("matchType",JValue(rule.matchType))
            item))

    type private Entry = { app:string; test:string -> bool; choice:TabColorChoice }
    /// Exact titles are found by name, so a long list costs a title no more than a short one.
    type private Index = { titles:Dictionary<string,Entry list>; patterns:Entry list }
    let private build (rules:TabTitleColor list) =
        let titles = Dictionary<string,Entry list>(StringComparer.OrdinalIgnoreCase)
        let patterns = ResizeArray<Entry>()
        for rule in rules do
            match Theme.parseTabColor rule.color with
            | None -> ()
            | Some choice when rule.matchType=exact ->
                let entry = { app=AppIdentity.key rule.processPath; test=(fun _ -> true); choice=choice }
                match titles.TryGetValue rule.title with
                | true,known -> titles.[rule.title] <- known @ [entry]
                | _ -> titles.[rule.title] <- [entry]
            | Some choice ->
                match (try Some(WindowTitleMatcher.compileIgnoringCase rule.matchType rule.title) with _ -> None) with
                | Some test -> patterns.Add { app=AppIdentity.key rule.processPath; test=test; choice=choice }
                | None -> ()
        { titles=titles; patterns=List.ofSeq patterns }
    /// The rules last asked about, compiled. Every group's thread asks, so it is replaced whole.
    let mutable private last : (TabTitleColor list * Index) option = None
    let private indexOf rules =
        match last with
        | Some(known,index) when obj.ReferenceEquals(known,rules) -> index
        | _ ->
            let index = build rules
            last <- Some(rules,index)
            index

    /// The colours a title is given, each with the app it is for: exact titles first, then the
    /// patterns in their order. It reads no process, so a changed title can be checked cheaply.
    let matching (rules:TabTitleColor list) (title:string) : (string * TabColorChoice) list =
        if rules.IsEmpty || String.IsNullOrWhiteSpace title then [] else
        let index = indexOf rules
        let named = match index.titles.TryGetValue title with | true,entries -> entries | _ -> []
        let patterned = index.patterns |> List.filter(fun entry -> try entry.test title with _ -> false)
        named @ patterned |> List.map(fun entry -> entry.app,entry.choice)

    let colorOf rules path title =
        match matching rules title with
        | [] -> None
        | found ->
            let app = AppIdentity.key path
            found |> List.tryPick(fun (owner,choice) -> if owner=app then Some choice else None)

    /// The rule the menu and the palette keep and forget: this app's, for this very title.
    let private isFor path (title:string) (rule:TabTitleColor) =
        rule.matchType=exact && AppIdentity.same rule.processPath path && String.Equals(rule.title,title,StringComparison.OrdinalIgnoreCase)
    let kept rules path title = rules |> List.tryFind(isFor path title) |> Option.bind(fun rule -> Theme.parseTabColor rule.color)
    let remembers rules path title = rules |> List.exists(isFor path title)
    /// Keeps a colour for the title, or with None forgets it.
    let set (rules:TabTitleColor list) path title (color:TabColorChoice option) : TabTitleColor list =
        let others = rules |> List.filter(isFor path title >> not)
        match color with
        | Some value -> others @ [{ processPath=path; title=title; matchType=exact; color=Theme.formatTabColor value }]
        | None -> others
