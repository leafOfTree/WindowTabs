namespace Bemo

open System
open System.IO
open System.Drawing
open System.Text

/// Edits belong to the draft until the user saves. A colour the user did not touch
/// retains its Windows token, including when an edited preset is shared.
module ThemeDraft =
    let variant dark (theme:TabThemeDefinition) = if dark then theme.dark else theme.light
    let setVariant dark value (theme:TabThemeDefinition) =
        if dark then {theme with dark=value} else {theme with light=value}

    let paletteSpec dark source =
        TabTheme.paletteSpec dark (SystemAccent.chosen()) source

    let private mergeEdits dark (s:AppearancePreferences) id (v:TabThemeVariant) =
        let sources = ThemePresets.sources dark id s
        if sources.IsEmpty && not (s.presetEdits.ContainsKey(ThemePresets.editKey dark id)) then v
        else
            let basis,_ = ThemeRegistry.resolve dark v
            let palette = PaletteEditing.presetPalette dark s id
            let tokens =
                [ for key,read,_ in PaletteEditing.colorFields do
                    match sources.TryFind key with
                    | Some token -> yield ThemePresets.fieldName key,token
                    | None when (read palette).ToArgb()<>(read basis).ToArgb() ->
                        yield ThemePresets.fieldName key,FixedColor(read palette)
                    | _ -> ()
                  if palette.tabBorderColor.ToArgb()<>basis.tabBorderColor.ToArgb() then
                      yield "border",FixedColor palette.tabBorderColor ] |> Map.ofList
            let next = {v with palette=TabTheme.withOverrides tokens v.palette}
            match tokens.TryFind "text" with
            | Some text when v.activeText.IsSome || v.inactiveText.IsSome ->
                {next with activeText=Some text;inactiveText=Some text}
            | _ -> next
    let fromTheme s (theme:TabThemeDefinition) =
        {theme with light=theme.light |> Option.map (mergeEdits false s theme.id)
                    dark=theme.dark |> Option.map (mergeEdits true s theme.id)}

    let custom (s:AppearancePreferences) : TabThemeDefinition =
        let side dark =
            let palette =
                if ThemePresets.variantForProfile dark s=dark && (PaletteEditing.selection dark s).IsNone then PaletteEditing.activePalette dark s
                else PaletteEditing.customForProfile dark s
            let tokens = ThemePresets.sources dark ThemePresets.customKey s |> Map.toList
                         |> List.map(fun (key,token) -> ThemePresets.fieldName key,token) |> Map.ofList
            Some(TabTheme.plain (TabTheme.withOverrides tokens (TabTheme.fixedPalette palette)))
        { id=ThemePresets.customKey; name=Strings.Appearance.custom; category=UserTheme; author=None
          light=side false; dark=side true; schemaVersion=1 }

    let current dark s =
        match PaletteEditing.selection dark s |> Option.bind ThemeRegistry.tryFind with
        | Some theme -> fromTheme s theme
        | None -> custom s

    let apply side id (s:AppearancePreferences) =
        let dark = ThemeService.isDarkFor s
        if id=ThemePresets.customKey then PaletteEditing.chooseCustomVariant dark side s
        else PaletteEditing.chooseVariant dark side id s

type ThemeFileError =
    | InvalidThemeField of string
    | InvalidThemeName
    | DuplicateThemeName
    | ThemeFileChanged
    | ThemeFileTooLarge
    | ThemeFileFailure of string

/// One UTF-8 file per user theme, relative to the settings file actually opened.
module TabThemeLibrary =
    let folder (settingsPath:string) = Path.Combine(Path.GetDirectoryName settingsPath,"Themes")
    let private overridesFolder settingsPath = Path.Combine(folder settingsPath,"Overrides")
    let private overridePath settingsPath id = Path.Combine(overridesFolder settingsPath,id+".json")
    let private encoding = UTF8Encoding(false,true)
    let private maxBytes = 256 * 1024
    let private same (a:string) b = String.Equals(a,b,StringComparison.OrdinalIgnoreCase)
    let private key (id:string) = id.ToLowerInvariant()
    let private reserved = ThemePresets.customKey :: (TabThemeBuiltins.withLegacy |> List.map(fun t -> t.id)) |> List.map key |> Set.ofList
    let private ordered files =
        files |> List.sortBy(fun (f:TabThemeFile) -> key f.definition.name.en,f.definition.id)
    let tryFile id = ThemeRegistry.files() |> List.tryFind(fun f -> same f.definition.id id)

    let validate (source:string) =
        if isNull source then Error(InvalidThemeField "JSON")
        elif source.Length>maxBytes || Encoding.UTF8.GetByteCount(source)>maxBytes then Error ThemeFileTooLarge
        else
            TabThemeJson.validate source
            |> Result.map(fun theme -> {theme with category=UserTheme})
            |> Result.mapError InvalidThemeField

    let private safely run =
        try run() with
        | :? IOException | :? UnauthorizedAccessException | :? ArgumentException
        | :? NotSupportedException | :? Security.SecurityException as error -> Error(ThemeFileFailure error.Message)

    let read path =
        safely (fun () ->
            use file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)
            if file.Length>int64 maxBytes then Error ThemeFileTooLarge
            else
                use reader = new StreamReader(file,encoding,true)
                Ok(reader.ReadToEnd()))

    /// A broken file must not prevent the other themes or the settings window from loading.
    let load settingsPath =
        let dir = folder settingsPath
        let mutable ids = reserved
        let mutable skipped = 0
        let skip path reason =
            skipped <- skipped+1
            if DebugLog.enabled then DebugLog.writef "Theme skipped %s: %A" path reason
        let paths dir =
            safely (fun () ->
                if not (Directory.Exists dir) then Ok [||] else
                Directory.GetFiles(dir,"*.json") |> Array.filter(fun path -> same (Path.GetExtension path) ".json")
                |> Array.sort |> Ok)
        let entries dir =
            let sources =
                match paths dir with
                | Error error -> skip dir error; [||]
                | Ok files -> files
            [ for path in sources do
                match read path with
                | Error error -> skip path error
                | Ok source ->
                    match validate source with
                    | Ok theme -> yield {definition=theme;path=path;source=source}
                    | Error error -> skip path error ]
        let files =
            [ for file in entries dir do
                let id = file.definition.id
                if ids.Contains(key id) then skip file.path (InvalidThemeField id)
                else
                    ids <- ids.Add(key id)
                    yield file ]
        // An import or a file dropped in My themes cannot replace a built-in.
        let overrides =
            [ for file in entries (overridesFolder settingsPath) do
                let id = file.definition.id
                if (TabThemeBuiltins.tryFind id).IsSome && same file.path (overridePath settingsPath id) then
                    yield id,file
                else skip file.path (InvalidThemeField id) ]
        ThemeRegistry.publish (ordered files) (Map.ofList overrides)
        skipped

    let reload (settings:ISettings) =
        let skipped = load settings.path
        ThemeService.notifyChanged()
        skipped

    let validName exceptId (name:string) =
        if String.IsNullOrWhiteSpace name || name.Trim().Length>100 || Seq.exists Char.IsControl name then Error InvalidThemeName
        else
            let duplicate (theme:TabThemeDefinition) =
                Some theme.id<>exceptId && (same theme.name.en (name.Trim()) || same (Localization.plain theme.name) (name.Trim()))
            if List.exists duplicate (ThemeRegistry.all()) || same (Localization.plain Strings.Appearance.custom) (name.Trim()) then
                Error DuplicateThemeName
            else Ok(name.Trim())

    let private nextName start (name:string) =
        let basis = if String.IsNullOrWhiteSpace name || Seq.exists Char.IsControl name then "Theme" else name.Trim()
        let shorten length =
            let n = min length basis.Length
            let n = if Char.IsHighSurrogate basis.[n-1] then n-1 else n
            basis.Substring(0,n).TrimEnd()
        Seq.initInfinite(fun i ->
            let suffix = if i+start=1 then "" else sprintf " (%d)" (i+start)
            shorten (100-suffix.Length)+suffix)
        |> Seq.find(fun candidate -> Result.isOk (validName None candidate))

    let availableName name = nextName 1 name

    /// Never derive a path from an imported ID. Rename changes only the displayed name.
    let private fileStem name =
        let slug = Text.RegularExpressions.Regex.Replace(name,@"[^\p{L}\p{N}]+","-").Trim('-')
        if slug="" then "theme"
        else
            let n = min slug.Length 48
            let n = if n>0 && Char.IsHighSurrogate slug.[n-1] then n-1 else n
            if n=0 then "theme" else "theme-"+slug.Substring(0,n)

    let exportName (theme:TabThemeDefinition) = fileStem (Localization.plain theme.name)+".json"

    let private newFile dir name =
        let stem = fileStem name
        let rec choose index =
            let file = (if index=1 then stem else sprintf "%s-%d" stem index)+".json"
            let path = Path.Combine(dir,file)
            if File.Exists path then choose (index+1) else path
        choose 1

    /// Indexers can briefly allow reads while denying replacement. Only retry
    /// sharing failures, checking for an intervening edit on every attempt.
    let private changeFile current perform =
        let transient (error:exn) =
            match error.HResult &&& 0xFFFF with
            | 5 | 32 | 33 | 1175 -> true
            | _ -> false
        let rec attempt delays =
            if not (current()) then Error ThemeFileChanged
            else
                try
                    perform()
                    Ok()
                with
                | (:? IOException | :? UnauthorizedAccessException) as error when transient error && not (List.isEmpty delays) ->
                    Threading.Thread.Sleep(List.head delays : int)
                    attempt (List.tail delays)
        attempt [25;60;120]

    let private atomicWrite path source replace current =
        let dir = Path.GetDirectoryName(Path.GetFullPath path)
        Directory.CreateDirectory(dir) |> ignore
        let temp = Path.Combine(dir,".theme-"+Guid.NewGuid().ToString("N")+".tmp")
        try
            use stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)
            let bytes = encoding.GetBytes(source:string)
            stream.Write(bytes,0,bytes.Length)
            stream.Flush(true)
            stream.Close()
            changeFile current (fun () ->
                if replace then File.Replace(temp,path,null) else File.Move(temp,path))
        finally
            if File.Exists temp then File.Delete temp

    let export path (theme:TabThemeDefinition) =
        safely (fun () ->
            let path = Path.GetFullPath path
            if (ThemeRegistry.files() |> List.exists(fun file -> same file.path path)) ||
               (ThemeRegistry.overrides() |> Map.exists(fun _ file -> same file.path path)) then Error ThemeFileChanged
            else
                atomicWrite path (TabThemeJson.share theme) (File.Exists path) (fun () -> true))

    let private unchanged settingsPath (file:TabThemeFile) =
        same (Path.GetDirectoryName file.path) (folder settingsPath) &&
        (tryFile file.definition.id |> Option.exists(fun current -> current.path=file.path && current.source=file.source)) &&
        read file.path=Ok file.source

    /// A saved revision absorbs both profile edits. Only the slots using it need new colours.
    let private reconcile (settings:ISettings) id =
        settings.updateAppearance(fun prefs ->
            let edits = prefs.presetEdits |> PaletteEditing.withoutEdit false id |> PaletteEditing.withoutEdit true id
            let update s dark =
                if not (same (ThemePresets.keyForProfile dark s) id) then s
                else
                    let side = ThemePresets.variantForProfile dark s
                    let side,key = if (ThemeRegistry.tryForProfile side id).IsSome then side,id else dark,"Default"
                    {PaletteEditing.chooseProfile dark side key s with useCustomColors=s.useCustomColors}
            let sources = prefs.colorSources.Remove(ThemePresets.editKey false id).Remove(ThemePresets.editKey true id)
            List.fold update {prefs with presetEdits=edits; colorSources=sources} [false;true])
        ThemeService.notifyChanged()

    let save (settings:ISettings) (original:TabThemeFile option) (draft:TabThemeDefinition) =
        match validName (original |> Option.map(fun f -> f.definition.id)) draft.name.en with
        | Error e -> Error e
        | Ok name ->
            safely (fun () ->
                let id,path =
                    match original with
                    | Some file -> file.definition.id,file.path
                    | None ->
                        let id =
                            if String.IsNullOrEmpty draft.id || same draft.id ThemePresets.customKey || (ThemeRegistry.tryFind draft.id).IsSome then
                                "user-"+Guid.NewGuid().ToString("N")
                            else draft.id
                        id,newFile (folder settings.path) name
                let theme = {draft with id=id; category=UserTheme; name=Localization.literal name; schemaVersion=1}
                let source = TabThemeJson.serialize theme
                match validate source with
                | Error e -> Error e
                | Ok _ ->
                    let current() = original |> Option.forall (unchanged settings.path)
                    atomicWrite path source original.IsSome current
                    |> Result.map(fun () ->
                        let file = {definition=theme;path=path;source=source}
                        let others = ThemeRegistry.files() |> List.filter(fun f -> not (same f.definition.id id))
                        ThemeRegistry.publish (ordered (file::others)) (ThemeRegistry.overrides())
                        reconcile settings id
                        file))

    /// A duplicate gets its own file and keeps both variants, including quick edits.
    let duplicate settings (theme:TabThemeDefinition) =
        let name = Localization.plain theme.name
        let stem = Text.RegularExpressions.Regex.Replace(name,@" \([0-9]+\)$","")
        let basis = if stem<>name && validName None stem=Error DuplicateThemeName then stem else name
        let copy = {theme with id=""; name=Localization.literal (nextName 2 basis)}
        save settings None copy

    let delete (settings:ISettings) file =
        safely (fun () ->
            changeFile (fun () -> unchanged settings.path file) (fun () -> File.Delete file.path)
            |> Result.map(fun () ->
                let id = file.definition.id
                let others = ThemeRegistry.files() |> List.filter(fun f -> not (same id f.definition.id))
                ThemeRegistry.publish others (ThemeRegistry.overrides())
                reconcile settings id))

    /// The two versions can change independently. Unedited versions inherit future updates.
    let saveBuiltin (settings:ISettings) (previous:TabThemeFile option) (draft:TabThemeDefinition) =
        match TabThemeBuiltins.tryFind draft.id with
        | None -> Error(InvalidThemeField "id")
        | Some _ when draft.light.IsNone || draft.dark.IsNone -> Error(InvalidThemeField "light / dark")
        | Some basis ->
            safely (fun () ->
                let id = basis.id
                let path = overridePath settings.path id
                let current() =
                    match previous,ThemeRegistry.tryOverride id with
                    | None,None -> not (File.Exists path)
                    | Some old,Some file -> same old.path path && old.source=file.source && read path=Ok old.source
                    | _ -> false
                let changed dark =
                    let only variant = ThemeDraft.setVariant dark variant basis
                    let value = ThemeDraft.variant dark draft
                    // Named colours and their identical RGB values compare differently in GDI+.
                    if TabThemeJson.share (only value)=TabThemeJson.share basis then None else value
                let delta = {basis with light=changed false; dark=changed true}
                let write() =
                    if delta.light.IsNone && delta.dark.IsNone then
                        changeFile current (fun () -> if previous.IsSome then File.Delete path)
                        |> Result.map(fun () -> None)
                    else
                        let source = TabThemeJson.serialize delta
                        validate source |> Result.bind(fun _ ->
                            atomicWrite path source previous.IsSome current
                            |> Result.map(fun () -> Some {definition=delta;path=path;source=source}))
                write() |> Result.map(fun file ->
                    let overrides = (ThemeRegistry.overrides()).Remove id
                    let next = match file with Some f -> overrides.Add(id,f) | None -> overrides
                    ThemeRegistry.publish (ThemeRegistry.files()) next
                    reconcile settings id))
