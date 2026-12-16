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
        if String.IsNullOrWhiteSpace item.target then tr Strings.GroupTemplates.unknownApp else
        if Shell.isLocation item.target then Shell.locationName item.target else
        if WindowsAppsIcon.matches item.target then
            let name = AppIcons.GetAppDisplayName item.appId
            if String.IsNullOrWhiteSpace name || name=item.appId then tr Strings.AppRules.windowsApps else name
        else
        try
            let name = IO.Path.GetFileName(item.target.TrimEnd('\\','/'))
            if String.IsNullOrEmpty name then item.target
            elif name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) then IO.Path.GetFileNameWithoutExtension name
            else name
        with _ -> item.target

    let summary (template:GroupTemplate) =
        let groups =
            template.items |> List.groupBy(fun item ->
                (if item.appId="" then item.target else item.appId).ToUpperInvariant()) |> List.map snd
        let names =
            groups |> List.map(fun items ->
                let name = displayName items.Head
                if items.Length=1 then name else sprintf "%s ×%d" name items.Length)
            |> String.concat " · "
        names, List.map List.head groups

    let private changedEvent = Event<string option>()
    let changed = changedEvent.Publish
    let read (root:JObject) =
        match root.["groupTemplates"] with
        | null -> []
        | token when token.Type=JTokenType.Null -> []
        | :? JObject as data ->
            if WorkspaceData.number data "version" 0<>1 then invalidOp (tr Strings.Workspaces.unsupportedVersion)
            match data.["items"] with
            | :? JArray as templates ->
                templates |> Seq.map(function
                    | :? JObject as obj ->
                        match obj.["items"] with
                        | :? JArray as items ->
                            { id=WorkspaceData.text obj "id" ""; name=WorkspaceData.text obj "name" ""
                              items=items |> Seq.map(function
                                  | :? JObject as item ->
                                      { target=WorkspaceData.text item "target" ""; arguments=WorkspaceData.text item "arguments" ""
                                        directory=WorkspaceData.text item "directory" ""; appId=WorkspaceData.text item "appId" "" }
                                  | _ -> invalidOp (tr Strings.GroupTemplates.invalid)) |> List.ofSeq }
                        | _ -> invalidOp (tr Strings.GroupTemplates.invalid)
                    | _ -> invalidOp (tr Strings.GroupTemplates.invalid)) |> List.ofSeq
            | _ -> invalidOp (tr Strings.GroupTemplates.invalid)
        | _ -> invalidOp (tr Strings.GroupTemplates.invalid)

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

    let mutable private lastReadError : string option = None

    let tryList() =
        try
            let templates = read Services.settings.root
            lastReadError <- None
            templates
        with _ -> []

    let list() =
        try
            let templates = read Services.settings.root
            lastReadError <- None
            templates
        with ex ->
            if lastReadError<>Some ex.Message then
                lastReadError <- Some ex.Message
                Notice.error (tr Strings.GroupTemplates.title) ex.Message
            []
    let update template =
        let root = Services.settings.root
        let saved = read root
        write root (if saved |> List.exists(fun entry -> entry.id=template.id) then saved |> List.map(fun entry -> if entry.id=template.id then template else entry) else saved@[template])
        Services.settings.root <- root
        changedEvent.Trigger(Some template.id)
    let delete id =
        try
            let root = Services.settings.root
            write root (read root |> List.filter(fun entry -> entry.id<>id))
            Services.settings.root <- root
            lastReadError <- None
            changedEvent.Trigger None
        with ex ->
            Notice.error (tr Strings.GroupTemplates.title) (tr (Strings.Notices.saveFailed ex.Message))

    // A disconnected share, removable drive or access error does not prove a target is gone.
    let private missingLocalTarget (path:string) =
        if path.StartsWith(@"\\") || path.StartsWith("//") ||
           (path.StartsWith(@"shell:AppsFolder\",StringComparison.OrdinalIgnoreCase) && path.Length > @"shell:AppsFolder\".Length) then false else
        try
            let root = Path.GetPathRoot(Path.GetFullPath path)
            if DriveInfo(root).DriveType<>DriveType.Fixed then false else
            try File.GetAttributes path |> ignore; false
            with
            | :? FileNotFoundException | :? DirectoryNotFoundException -> true
        with
        | :? IOException | :? UnauthorizedAccessException | :? Security.SecurityException -> false
        | :? ArgumentException | :? NotSupportedException -> true

    let private skipReason (item:GroupTemplateItem) =
        if Shell.isLocation item.target then None else
        let host = WindowsAppsIcon.matches item.target
        if not host && not (String.IsNullOrWhiteSpace item.target) && not (missingLocalTarget item.target) then None
        else
            let app = PackagedApp.Resolve(item.target,item.appId)
            if not (isNull app) && (String.IsNullOrEmpty app.Executable || not (WindowsAppsIcon.matches app.Executable)) then None
            elif host || String.IsNullOrWhiteSpace item.target then Some(tr Strings.GroupTemplates.hostOnly)
            else Some(tr Strings.GroupTemplates.missingTarget)

    let private skippedName (item:GroupTemplateItem) title index =
        let app = AppIcons.GetAppDisplayName item.appId
        if not (String.IsNullOrWhiteSpace app) && app<>item.appId then app
        elif not (String.IsNullOrWhiteSpace item.target || WindowsAppsIcon.matches item.target) then displayName item
        elif not (String.IsNullOrWhiteSpace title) then title.Trim()
        else tr (Strings.GroupTemplates.sourceTab (index+1))

    let private validFields (saved:GroupTemplate list) (template:GroupTemplate) =
        not(String.IsNullOrWhiteSpace template.name) &&
        not(saved |> List.exists(fun other -> other.id<>template.id && String.Equals(other.name,template.name,StringComparison.CurrentCultureIgnoreCase))) &&
        not template.items.IsEmpty && template.items |> List.forall(fun item ->
            (String.IsNullOrWhiteSpace item.directory || Directory.Exists item.directory))

    let valid saved template =
        validFields saved template && template.items |> List.forall (skipReason >> Option.isNone)

    // The source titles identify skipped tabs without persisting document titles in recipes.
    let private saveWithTitles (titles:string array option) unreadable (template:GroupTemplate) =
        let checkedItems = template.items |> List.mapi(fun index item ->
            if Set.contains index unreadable then item,Some(tr Strings.GroupTemplates.locationUnavailable)
            else item,skipReason item)
        let skipped = checkedItems |> List.indexed |> List.choose(fun (index,(item,reason)) ->
            reason |> Option.map(fun message ->
                let title = titles |> Option.bind (Array.tryItem index) |> Option.defaultValue ""
                AppEntry(skippedName item title index,message,item.target,item.appId)))
        let kept = checkedItems |> List.choose(function item,None -> Some item | _ -> None)
        let result = {template with items=kept}
        if titles.IsNone && not skipped.IsEmpty then
            Notice.warn template.name (tr Strings.GroupTemplates.editNotSaved) skipped
            None
        elif kept.IsEmpty && not skipped.IsEmpty then
            Notice.warn template.name (tr Strings.GroupTemplates.noneSaved) skipped
            None
        elif not (validFields (read Services.settings.root) result) then
            invalidOp (tr Strings.GroupTemplates.invalid)
        else
            update result
            if not skipped.IsEmpty then
                Notice.warn template.name (tr (Strings.GroupTemplates.partiallySaved kept.Length template.items.Length)) skipped
            Some result

    let trySave template = saveWithTitles None Set.empty template

    /// Live groups and saved workspace groups share quick save and duplicate handling.
    let private saveCaptured preferredName unreadable sources =
        try
            let items,titles = List.unzip sources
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
            match saveWithTitles (Some (Array.ofList titles)) unreadable template with
            | Some saved when saved.items.Length=items.Length -> Notice.show name (tr (Strings.Notices.saved items.Length))
            | _ -> ()
        with ex -> Notice.error (tr Strings.GroupTemplates.title) (tr (Strings.Notices.saveFailed ex.Message))

    let saveNew preferredName sources = saveCaptured preferredName Set.empty sources

    let saveLive sources =
        let unreadable = sources |> List.indexed |> List.choose(function i,(None,_) -> Some i | _ -> None) |> Set.ofList
        let empty = {target="";arguments="";directory="";appId=""}
        sources |> List.map(fun (item,title) -> Option.defaultValue empty item,title)
        |> saveCaptured None unreadable
