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
        (rule.matchType=exact || (try WindowTitleMatcher.compileIgnoringCase rule.matchType rule.title |> ignore; true with _ -> false))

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

    /// Only the owning app's patterns are tried, and only when no exact title wins.
    type private AppRules = {
        titles: Dictionary<string,TabColorChoice>
        patterns: ResizeArray<(string -> bool) * TabColorChoice>
    }
    let private build (rules:TabTitleColor list) =
        let apps = Dictionary<string,AppRules>()
        for rule in rules do
            let app = AppIdentity.key rule.processPath
            match Theme.parseTabColor rule.color with
            | Some choice when app<>"" ->
                let entries =
                    match apps.TryGetValue app with
                    | true,known -> known
                    | _ ->
                        let created = { titles=Dictionary(StringComparer.OrdinalIgnoreCase); patterns=ResizeArray() }
                        apps.Add(app,created)
                        created
                if rule.matchType=exact then
                    if not (entries.titles.ContainsKey rule.title) then entries.titles.Add(rule.title,choice)
                else
                    try entries.patterns.Add(WindowTitleMatcher.compileIgnoringCase rule.matchType rule.title,choice)
                    with :? ArgumentException -> ()
            | _ -> ()
        apps

    /// Each group reads the same immutable settings list. Keep its compiled index across lookups.
    let private indexes = Runtime.CompilerServices.ConditionalWeakTable<TabTitleColor list,Dictionary<string,AppRules>>()
    let private indexOf rules = indexes.GetValue(rules,fun items -> build items)

    let forApp (rules:TabTitleColor list) path =
        if rules.IsEmpty then None else
        match (indexOf rules).TryGetValue(AppIdentity.key path) with
        | false,_ -> None
        | true,entries ->
            Some(fun title ->
                if String.IsNullOrWhiteSpace title then None else
                match entries.titles.TryGetValue title with
                | true,choice -> Some choice
                | _ ->
                    entries.patterns |> Seq.tryPick(fun (test,choice) ->
                        try if test title then Some choice else None
                        with :? Text.RegularExpressions.RegexMatchTimeoutException -> None))

    let colorOf rules path title = forApp rules path |> Option.bind(fun lookup -> lookup title)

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
