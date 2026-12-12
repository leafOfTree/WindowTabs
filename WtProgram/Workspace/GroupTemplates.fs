namespace Bemo
open System
open System.IO
open System.Diagnostics
open Bemo.Json

type GroupTemplateItem = { target:string; arguments:string; directory:string }
type GroupTemplate = { id:string; name:string; items:GroupTemplateItem list }

/// Launch recipes have their own settings key; workspace/session snapshots keep their meaning.
module GroupTemplates =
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
                            directory=WorkspaceData.text item "directory" "" }) |> List.ofSeq }) |> List.ofSeq
            | _ -> invalidOp (tr Strings.GroupTemplates.invalid)
        | _ -> invalidOp (tr Strings.Workspaces.unsupportedVersion)

    let write (root:JObject) (templates:GroupTemplate list) =
        let array = JArray()
        for template in templates do
            let items = JArray()
            for item in template.items do
                items.Add(JObject(JProperty("target",item.target),JProperty("arguments",item.arguments),JProperty("directory",item.directory)))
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
            (File.Exists item.target || Directory.Exists item.target) &&
            (String.IsNullOrWhiteSpace item.directory || Directory.Exists item.directory))

    let startInfo item =
        let info = ProcessStartInfo(UseShellExecute=true)
        if Directory.Exists item.target then
            info.FileName <- Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")
            info.Arguments <- "/n,\""+item.target+"\""
        else
            info.FileName <- item.target
            info.Arguments <- item.arguments
            if String.IsNullOrWhiteSpace item.arguments then
                match Path.GetFileName(item.target).ToLowerInvariant() with
                | "brave.exe" | "chrome.exe" | "msedge.exe" | "chromium.exe" -> info.Arguments <- "--new-window"
                | "firefox.exe" -> info.Arguments <- "-new-window about:blank"
                | "explorer.exe" -> info.Arguments <- "/n"
                | _ -> ()
        info.WorkingDirectory <-
            if not(String.IsNullOrWhiteSpace item.directory) then item.directory
            elif Directory.Exists item.target then item.target
            else Path.GetDirectoryName item.target
        info

    /// Only known launchers may hand off without document evidence.
    let handoffTarget (associated:string -> string) (target:string) =
        match Path.GetFileName(target).ToLowerInvariant() with
        | "brave.exe" | "chrome.exe" | "msedge.exe" | "chromium.exe" | "firefox.exe" | "explorer.exe" -> Some(target,None)
        | _ ->
            let extension = Path.GetExtension target
            if String.IsNullOrEmpty extension || extension.Equals(".exe",StringComparison.OrdinalIgnoreCase) then None
            else
                let app = associated extension
                if String.IsNullOrWhiteSpace app then None else Some(app,Some(Path.GetFileName target))

    let matchesHandoff wasOpen elapsed target (actualPath:string) (title:string) =
        not wasOpen && elapsed <= TimeSpan.FromSeconds 3.0 &&
        target |> Option.exists(fun (app,document:string option) ->
            String.Equals(app,actualPath,StringComparison.OrdinalIgnoreCase) &&
            document |> Option.forall(fun name ->
                title.Split([|" - ";" — ";" – ";" • ";" | "|],StringSplitOptions.None)
                |> Array.exists(fun part -> String.Equals(part.Trim().TrimStart('*'),name,StringComparison.OrdinalIgnoreCase))))

    /// Never accept an old HWND or a merely same-named application's unrelated child.
    let matches wasOpen expectedPid actualPid (expectedFolder:string option) (actualFolder:string option) =
        not wasOpen &&
        match expectedFolder with
        | Some folder -> actualFolder |> Option.exists(fun value -> String.Equals(folder.TrimEnd('\\'),value.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
        | None -> expectedPid |> Option.exists(fun pid -> pid=actualPid)
