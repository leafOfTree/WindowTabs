namespace Bemo
open System
open System.Drawing
open Bemo.Json

/// Windows removes properties on destruction even if it recycles the HWND on the same thread.
module WindowIdentity =
    let marker = "WindowTabs.Customization.v1"
    let stamp hwnd = WinUserApi.GetProp(hwnd,marker).ToInt64()

/// Match the actual window title, not a temporary tab rename.
type TagRule = TagApplication of string | PathContains of string | TitleContains of string | TagDocument of string * string

type WindowTag = {
    tagId:string
    tagName:string
    tintColor:Color
    cycleKey:int
    rules:TagRule list }

type TagBinding = {
    identity:int * int64 * int64
    included:Set<string>
    excluded:Set<string> }

type WindowTagState = {
    tags:WindowTag list
    bindings:Map<IntPtr,TagBinding> }

type FocusTarget =
    /// A window identifies its whole tab group, or itself when it has no tabs.
    | FocusGroup of IntPtr
    | FocusTag of string

type TagOperation = NextTagged | ShowTagged | MinimizeTagged | MergeTagged

type TagAction =
    | EditTags of IntPtr list
    | CreateTag of IntPtr list
    | ManageTags of IntPtr
    | ChooseAltTabTag
    | SetAltTabTag of string option
    /// Only explicit changes on this desktop. A cancelled selection never creates a tag.
    | ApplyAltTabTag of tag:WindowTag * creating:bool * changes:(IntPtr * bool) list
    | ApplyTagOperation of string * TagOperation
    | BrowseTags of string option
    | ToggleTag of string * IntPtr list
    | StartFocus of FocusTarget
    | ExtendFocus of FocusTarget
    /// A registered shortcut supplies the chord to watch. Other entry points preview briefly.
    | PeekFocus of int option
    | ShowFocusTimer
    | ChooseFocusTag of bool
    | ChooseFocusAddition of IntPtr
    | EndFocus

type IWindowTags =
    abstract Snapshot: WindowTagState
    abstract Dots: bool
    abstract Focusing: bool
    abstract AltTabTag: string option
    abstract CreateAndAssign: string * IntPtr list -> string option
    abstract Run: TagAction -> unit
    abstract FocusChanged: IEvent<unit>

module WindowTags =
    let empty = {tags=[]; bindings=Map.empty}
    let private eq (a:string) b = String.Equals(a,b,StringComparison.OrdinalIgnoreCase)
    let private contains (part:string) (value:string) =
        not(String.IsNullOrEmpty value) && value.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0

    let name (text:string) =
        let proposed = if isNull text then "" else text.Trim().TrimStart('#').Trim()
        if proposed.Length=0 || proposed.Length>48 || proposed |> Seq.exists(fun c -> Char.IsControl c || c='#' || c='"') then None
        else Some proposed

    /// Standalone always-on-top apps are intentionally excluded from automatic
    /// tabbing. They can still be tagged and focused without joining a strip.
    let selectable (filter:IFilterService) hwnd =
        if filter.isAppWindow hwnd then true else
        let window = OS().windowFromHwnd hwnd
        window.isTopMost && filter.isAppWindowStyle hwnd && window.isAltTabWindow &&
        not window.pid.isCurrentProcess && window.pid.canQueryProcess &&
        window.className<>"#32770" && window.className<>"Windows.UI.Core.CoreWindow" &&
        (match window.text with "" | "Microsoft Text Input Application" -> false | _ -> true)

    let label tag = tag.tagName
    let key id = "tag:"+id
    let find id state = state.tags |> List.tryFind(fun tag -> tag.tagId=id)
    let byName value state = state.tags |> List.tryFind(fun tag -> eq tag.tagName value)

    let altTabName (service:IWindowTags) =
        service.AltTabTag |> Option.bind(fun id -> find id service.Snapshot) |> Option.map label

    let altTabMenu service =
        let title = tr Strings.Tags.altTab.caption
        match altTabName service with
        | None -> title
        | Some name -> title.TrimEnd('…')+" · "+name.Replace("&","&&")+"…"

    let create value state =
        let colors = [|0x4378DC;0xAC53CC;0x168567;0xCE6735;0xD64971;0x108BA3;0x997419;0x7061CA|]
        { tagId=Guid.NewGuid().ToString("N"); tagName=value; cycleKey=0; rules=[]
          tintColor=Color.FromArgb(colors.[state.tags.Length % colors.Length] ||| (255 <<< 24)) }

    let nextTag state =
        let rec available index =
            let name = Localization.plain (Strings.Tags.defaultName index)
            if (byName name state).IsSome then available (index+1)
            else create name state
        available 1

    let update tag state =
        if (find tag.tagId state).IsSome then
            {state with tags=state.tags |> List.map(fun other -> if other.tagId=tag.tagId then tag else other)}
        else {state with tags=state.tags @ [tag]}

    let remove id state =
        { tags=state.tags |> List.filter(fun tag -> tag.tagId<>id)
          bindings=state.bindings |> Map.map(fun _ binding ->
              {binding with included=binding.included.Remove id; excluded=binding.excluded.Remove id})
              |> Map.filter(fun _ binding -> not(binding.included.IsEmpty && binding.excluded.IsEmpty)) }

    let matches path title = function
        | TagApplication app -> AppIdentity.same path app
        | TitleContains text -> contains text title
        | PathContains text -> contains text path
        | TagDocument(app,text) -> AppIdentity.same path app && eq text title

    /// Manual exceptions last for the life of this window, even when its title changes.
    let assigned binding path title tag =
        match binding with
        | Some b when b.excluded.Contains tag.tagId -> false
        | Some b when b.included.Contains tag.tagId -> true
        | _ -> tag.rules |> List.exists(matches path title)

    let forWindow state hwnd (details:unit -> string * string) =
        if state.tags.IsEmpty then [] else
        let binding = state.bindings.TryFind hwnd
        let path,title = if state.tags |> List.exists(fun t -> not t.rules.IsEmpty) then details() else "",""
        state.tags |> List.filter(assigned binding path title)

    let details hwnd =
        let window = OS().windowFromHwnd hwnd
        (try window.pid.processPath with _ -> ""),(try window.text with _ -> "")

    let onWindow state hwnd =
        let current =
            match state.bindings.TryFind hwnd with
            | Some binding ->
                let _,_,expected = binding.identity
                if WindowIdentity.stamp hwnd=expected then state else {state with bindings=state.bindings.Remove hwnd}
            | None -> state
        forWindow current hwnd (fun () -> details hwnd)

    let set id includeTag hwnd identity state =
        match find id state with
        | None -> state
        | Some tag ->
            let old =
                state.bindings.TryFind hwnd |> Option.filter(fun b -> b.identity=identity)
                |> Option.defaultValue {identity=identity; included=Set.empty; excluded=Set.empty}
            let next =
                if includeTag then {old with included=old.included.Add id; excluded=old.excluded.Remove id}
                else {old with included=old.included.Remove id
                               excluded=if tag.rules.IsEmpty then old.excluded.Remove id else old.excluded.Add id}
            let bindings =
                if next.included.IsEmpty && next.excluded.IsEmpty then state.bindings.Remove hwnd
                else state.bindings.Add(hwnd,next)
            {state with bindings=bindings}

    /// Stable order over successive activations. Sorting by recency alone alternates between two windows.
    let cycle previous current members =
        let live = Set.ofList members
        let kept = previous |> List.filter live.Contains
        let known = Set.ofList kept
        let order = kept @ (members |> List.filter(known.Contains >> not)) |> List.distinct
        let next =
            match List.tryFindIndex ((=) current) order with
            | None -> List.tryHead order
            | Some at -> Some order.[(at+1)%order.Length]
        order,next

    let private rows (token:JToken) =
        match token with
        | :? JArray as items -> Seq.toList items
        | _ -> []
    let private readText (item:JToken) field =
        match item.[field] with
        | null -> ""
        | t when t.Type=JTokenType.String -> t.Value<string>().Trim()
        | _ -> ""
    let private readRule (item:JToken) =
        try
            let value = readText item "value"
            if String.IsNullOrWhiteSpace value || value.Length>1024 then None else
            match readText item "kind" with
            | "app" -> Some(TagApplication value)
            | "path" -> Some(PathContains value)
            | "title" -> Some(TitleContains value)
            | "document" ->
                let app = readText item "app"
                if app="" then None else Some(TagDocument(app,value))
            | _ -> None
        with _ -> None

    let validKey code =
        let vk = code &&& 255
        let flags = code >>> 8
        code>0 && code<=0x1fff && vk>0 &&
        not(SettingsShortcut.isModifier(enum<Windows.Forms.Keys> vk)) &&
        ((flags &&& 0x16)<>0 || SettingsShortcut.isFunctionKey(enum<Windows.Forms.Keys> vk)) &&
        code<>SettingsShortcut.encode (Windows.Forms.Keys.Alt ||| Windows.Forms.Keys.Enter)

    let read identify (root:JObject) =
        let mutable state = empty
        let usedKeys = Collections.Generic.HashSet<int>()
        for row in rows root.["windowTags"] do
            try
                let id = readText row "id"
                match name (readText row "name"),Guid.TryParseExact(id,"N") with
                | Some value,(true,_) when (find id state).IsNone && (byName value state).IsNone ->
                    let tag = create value state
                    let color = try Color.FromArgb(row.Value<int>("rgb") ||| (255 <<< 24)) with _ -> tag.tintColor
                    let code = try row.Value<int>("shortcut") with _ -> 0
                    let code = if validKey code && usedKeys.Add code then code else 0
                    let rules = rows row.["rules"] |> List.choose readRule |> List.distinct
                    state <- update {tag with tagId=id; tintColor=color; cycleKey=code; rules=rules} state
                | _ -> ()
            with _ -> ()
        let known = state.tags |> List.map(fun tag -> tag.tagId) |> Set.ofList
        for row in rows root.["windowTagBindings"] do
            try
                let hwnd = IntPtr(row.Value<int64>("hwnd"))
                let expected = row.Value<int>("pid"),row.Value<int64>("started"),row.Value<int64>("stamp")
                let ids field = rows row.[field] |> List.map string |> Set.ofList |> Set.intersect known
                let binding = {identity=expected; included=ids "include"; excluded=ids "exclude"}
                if not(binding.included.IsEmpty && binding.excluded.IsEmpty) && identify hwnd=Some expected then
                    state <- {state with bindings=state.bindings.Add(hwnd,binding)}
            with _ -> ()
        state

    let private writeRule rule =
        let kind,value,app =
            match rule with
            | TagApplication app -> "app",app,None
            | PathContains text -> "path",text,None
            | TitleContains text -> "title",text,None
            | TagDocument(app,text) -> "document",text,Some app
        let row = JObject(JProperty("kind",kind),JProperty("value",value))
        app |> Option.iter(fun name -> row.Add("app",JValue(name)))
        row
    let write state (root:JObject) =
        root.["windowTags"] <- JArray(state.tags |> List.map(fun tag ->
            JObject(JProperty("id",tag.tagId),JProperty("name",tag.tagName),
                    JProperty("rgb",tag.tintColor.ToArgb() &&& 0xffffff),JProperty("shortcut",tag.cycleKey),
                    JProperty("rules",JArray(tag.rules |> List.map writeRule)))))
        let ids (values:Set<string>) = JArray(values |> Set.toList |> List.map(fun id -> JValue(id) :> JToken))
        root.["windowTagBindings"] <- JArray(state.bindings |> Map.toList |> List.map(fun (hwnd,b) ->
            let pid,started,stamp = b.identity
            JObject(JProperty("hwnd",hwnd.ToInt64()),JProperty("pid",pid),JProperty("started",started),JProperty("stamp",stamp),
                    JProperty("include",ids b.included),JProperty("exclude",ids b.excluded))))
