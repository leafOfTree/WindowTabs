namespace Bemo
open System
open System.IO
open System.Diagnostics
open Bemo.Json

type GroupTemplateItem = { target:string; arguments:string; directory:string; appId:string }
type GroupTemplate = { id:string; name:string; items:GroupTemplateItem list }

/// Launch recipes have their own settings key; workspace/session snapshots keep their meaning.
module GroupTemplates =
    let capture path hwnd =
        let id =
            if hwnd=IntPtr.Zero then null
            elif WindowsAppsIcon.matches path then AppIcons.GetHostedAppId hwnd
            else AppIcons.AppIdOfWindowProcess hwnd
        let appId =
            if not (String.IsNullOrEmpty id) && id.Contains("!") then id
            else
                match PackagedApp.Resolve(path,"") with
                | null -> ""
                | app -> app.Id
        { target=path; arguments=""; directory=""; appId=appId }

    let displayName (item:GroupTemplateItem) =
        if WindowsAppsIcon.matches item.target then tr Strings.AppRules.windowsApps else
        try
            let name = IO.Path.GetFileName(item.target.TrimEnd('\\','/'))
            if String.IsNullOrEmpty name then item.target
            elif name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) then IO.Path.GetFileNameWithoutExtension name
            else name
        with _ -> item.target

    let private changedEvent = Event<string option>()
    let changed = changedEvent.Publish
    let read (root:JObject) =
        match root.["groupTemplates"] with
        | null -> []
        | :? JObject as data when WorkspaceData.number data "version" 0=1 ->
            match data.["items"] with
            | :? JArray as templates ->
                templates |> Seq.map(fun token ->
                    let obj = token :?> JObject
                    let items = obj.["items"] :?> JArray
                    { id=WorkspaceData.text obj "id" ""; name=WorkspaceData.text obj "name" ""
                      items=items |> Seq.map(fun item ->
                          let item = item :?> JObject
                          { target=WorkspaceData.text item "target" ""; arguments=WorkspaceData.text item "arguments" ""
                            directory=WorkspaceData.text item "directory" ""; appId=WorkspaceData.text item "appId" "" }) |> List.ofSeq }) |> List.ofSeq
            | _ -> invalidOp (tr Strings.GroupTemplates.invalid)
        | _ -> invalidOp (tr Strings.Workspaces.unsupportedVersion)

    let write (root:JObject) (templates:GroupTemplate list) =
        let array = JArray()
        for template in templates do
            let items = JArray()
            for item in template.items do
                let entry = JObject(JProperty("target",item.target),JProperty("arguments",item.arguments),JProperty("directory",item.directory))
                if item.appId<>"" then entry.["appId"] <- JValue(item.appId)
                items.Add entry
            array.Add(JObject(JProperty("id",template.id),JProperty("name",template.name),JProperty("items",items)))
        root.["groupTemplates"] <- JObject(JProperty("version",1),JProperty("items",array))

    let list() =
        try read Services.settings.root
        with ex -> Notice.error (tr Strings.GroupTemplates.title) ex.Message; []
    let update template =
        let root = Services.settings.root
        let saved = read root
        write root (if saved |> List.exists(fun entry -> entry.id=template.id) then saved |> List.map(fun entry -> if entry.id=template.id then template else entry) else saved@[template])
        Services.settings.root <- root
        changedEvent.Trigger(Some template.id)
    let delete id =
        let root = Services.settings.root
        write root (read root |> List.filter(fun entry -> entry.id<>id))
        Services.settings.root <- root
        changedEvent.Trigger None

    let valid (saved:GroupTemplate list) (template:GroupTemplate) =
        not(String.IsNullOrWhiteSpace template.name) &&
        not(saved |> List.exists(fun other -> other.id<>template.id && String.Equals(other.name,template.name,StringComparison.CurrentCultureIgnoreCase))) &&
        not template.items.IsEmpty && template.items |> List.forall(fun item ->
            (File.Exists item.target || Directory.Exists item.target || not (isNull (PackagedApp.Resolve(item.target,item.appId)))) &&
            (String.IsNullOrWhiteSpace item.directory || Directory.Exists item.directory))

    /// Live groups and saved workspace groups share quick save and duplicate handling.
    let saveNew preferredName items =
        try
            let existing = read Services.settings.root
            let rec unique number =
                let name =
                    match preferredName with
                    | Some title when number=1 -> title
                    | Some title -> sprintf "%s (%d)" title number
                    | None -> tr (Strings.GroupTemplates.defaultName (existing.Length+number))
                if existing |> List.exists(fun entry -> String.Equals(entry.name,name,StringComparison.CurrentCultureIgnoreCase)) then
                    unique (number+1)
                else name
            let name = unique 1
            let template = {id=Guid.NewGuid().ToString("N");name=name;items=items}
            if valid existing template then
                update template
                Notice.show name (tr (Strings.Notices.saved items.Length))
            else Notice.error name (tr Strings.GroupTemplates.captureFailed)
        with ex -> Notice.error (tr Strings.GroupTemplates.title) (tr (Strings.Notices.saveFailed ex.Message))
