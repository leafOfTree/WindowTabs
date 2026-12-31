namespace Bemo
open System
open System.Collections.Generic
open Bemo.Json

/// Tab colours kept by window title, in `tabTitleColors`: a window opened again under the same
/// name takes its colour, after its app or Windows restarted too. Exact and partial titles
/// have separate menu entries and share the app rules' matching conventions.
module TitleColors =
    let exact = 0
    let contains = 3
    /// Both menu actions work across apps, including rules saved before that change.
    /// Handwritten prefix, suffix and regex rules keep their original app scope.
    let allApps (rule:TabTitleColor) = rule.matchType=exact || rule.matchType=contains
    let private isValid (rule:TabTitleColor) =
        let filled = (allApps rule || not (String.IsNullOrWhiteSpace rule.processPath)) && not (String.IsNullOrWhiteSpace rule.title)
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
            let item = JObject(JProperty("title",rule.title),JProperty("color",rule.color))
            if not (String.IsNullOrEmpty rule.processPath) then item.Add("processPath",JValue(rule.processPath))
            if rule.matchType<>exact then item.Add("matchType",JValue(rule.matchType))
            item))

    type private Pattern = {
        scope: string
        part: string
        test: string -> bool
        color: TabColorChoice
    }

    type private Index = {
        titles: Dictionary<string,TabColorChoice>
        patterns: Pattern list
    }

    let private build (rules:TabTitleColor list) =
        let titles = Dictionary<string,TabColorChoice>(StringComparer.OrdinalIgnoreCase)
        let patterns = ResizeArray<_>()
        for rule in rules do
            match Theme.parseTabColor rule.color with
            | Some choice when rule.matchType=exact ->
                // If old rules disagree, the first one wins without discarding the others.
                if not (titles.ContainsKey rule.title) then titles.Add(rule.title,choice)
            | Some choice ->
                let app = if allApps rule then "" else AppIdentity.key rule.processPath
                if app<>"" || allApps rule then
                    try
                        let test = WindowTitleMatcher.compileIgnoringCase rule.matchType rule.title
                        let part = if rule.matchType=contains then rule.title else ""
                        patterns.Add { scope=app; part=part; test=test; color=choice }
                    with :? ArgumentException -> ()
            | None -> ()
        { titles=titles; patterns=List.ofSeq patterns }

    /// All groups share the compiled rules. Filter scoped patterns once per tab, before any title changes.
    let private indexes = Runtime.CompilerServices.ConditionalWeakTable<TabTitleColor list,Index>()

    let private indexOf rules = indexes.GetValue(rules,fun items -> build items)

    /// Keep the first match on ties. Only a longer Contains rule can displace a matching part.
    let private bestPattern (patterns:Pattern list) title =
        let rec find best length remaining =
            match remaining with
            | [] -> best
            | (rule:Pattern)::rest ->
                let matches =
                    rule.part.Length>length &&
                    (try rule.test title with :? Text.RegularExpressions.RegexMatchTimeoutException -> false)
                if not matches then find best length rest
                elif rule.part="" then Some rule // A handwritten pattern matched first.
                else find (Some rule) rule.part.Length rest
        find None -1 patterns

    let forApp (rules:TabTitleColor list) path =
        if rules.IsEmpty then None else
        let index = indexOf rules
        let app = AppIdentity.key path
        let patterns = index.patterns |> List.filter(fun rule -> rule.scope="" || rule.scope=app)
        if index.titles.Count=0 && patterns.IsEmpty then None else
        Some(fun title ->
            if String.IsNullOrWhiteSpace title then None else
            match index.titles.TryGetValue title with
            | true,choice -> Some choice
            | _ -> bestPattern patterns title |> Option.map(fun rule -> rule.color))

    let colorOf rules path title = forApp rules path |> Option.bind(fun lookup -> lookup title)

    let private isFor kind title (rule:TabTitleColor) =
        rule.matchType=kind && String.Equals(rule.title,title,StringComparison.OrdinalIgnoreCase)
    let kept rules title = rules |> List.tryFind(isFor exact title) |> Option.bind(fun rule -> Theme.parseTabColor rule.color)
    let remembers rules title = rules |> List.exists(isFor exact title)

    /// A rule can be saved before a matching window is open.
    let validPart (part:string) = not (String.IsNullOrWhiteSpace part) && part.Length<=4096
    let containsPart (title:string) (part:string) = title.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0

    /// The menu can forget a matching part even while an exact title takes precedence.
    let matchingPart (rules:TabTitleColor list) title =
        if rules.IsEmpty then None else
        let parts = (indexOf rules).patterns |> List.filter(fun rule -> validPart rule.part)
        bestPattern parts title |> Option.map(fun rule -> rule.part)

    let private update kind (rules:TabTitleColor list) title (color:TabColorChoice option) =
        match rules |> List.tryFindIndex(isFor kind title),color with
        | Some index,Some value -> rules |> List.updateAt index { rules.[index] with color=Theme.formatTabColor value }
        | Some index,None -> rules |> List.removeAt index
        | None,Some value -> rules @ [{ processPath=""; title=title; matchType=kind; color=Theme.formatTabColor value }]
        | None,None -> rules

    /// Editing in place preserves the order for ties. A legacy duplicate can still be recoloured.
    let edit (rules:TabTitleColor list) original (next:TabTitleColor) =
        let sameCondition (rule:TabTitleColor) =
            isFor next.matchType next.title rule && (allApps next || AppIdentity.same next.processPath rule.processPath)
        if not (isValid next) then Error Strings.Workspaces.titleInvalid
        elif not (Option.exists sameCondition original) && List.exists sameCondition rules then
            Error Strings.Settings.titleColorDuplicate
        else
            match original with
            | None -> Ok (rules @ [next])
            | Some previous ->
                match List.tryFindIndex ((=) previous) rules with
                | Some index -> Ok (List.updateAt index next rules)
                | None -> Error Strings.Settings.titleColorChanged

    let set = update exact
    let setPart = update contains
