namespace Bemo
open System
open System.Drawing

/// A file's name need not match its ID. Keep the original content to detect external edits.
type TabThemeFile = { definition:TabThemeDefinition; path:string; source:string }

/// Group threads read one immutable catalogue. Only the settings owner replaces it.
module ThemeRegistry =
    type private Catalog = {
        themes: TabThemeDefinition list
        files: TabThemeFile list
        overrides: Map<string,TabThemeFile>
        byKey: Map<string,TabThemeDefinition>
        light: (TabThemeDefinition * TabThemeVariant) list
        dark: (TabThemeDefinition * TabThemeVariant) list }
    let private variant dark (theme:TabThemeDefinition) = if dark then theme.dark else theme.light
    let paired (theme:TabThemeDefinition) = theme.light.IsSome && theme.dark.IsSome
    let availableSide dark theme = if (variant dark theme).IsSome then dark else not dark
    /// Existing shortcut IDs keep choosing the profile's natural variant.
    /// '@' cannot occur in a theme file ID.
    let alternateKey id = id+"@other"
    let choiceKeys (theme:TabThemeDefinition) =
        [ yield theme.id
          if paired theme then yield alternateKey theme.id ]
    let private entry dark theme = variant dark theme |> Option.map(fun v -> theme,v)
    let private catalog files (overrides:Map<string,TabThemeFile>) =
        // Edited versions keep the built-in name, order, shortcuts and untouched variant.
        let apply (theme:TabThemeDefinition) =
            match overrides.TryFind theme.id with
            | None -> theme
            | Some file ->
                {theme with light=Option.orElse theme.light file.definition.light
                            dark=Option.orElse theme.dark file.definition.dark}
        let themes = List.map apply TabThemeBuiltins.all @ (files |> List.map(fun file -> file.definition))
        { themes=themes; files=files; overrides=overrides
          byKey=TabThemeBuiltins.retired @ themes |> List.map(fun theme -> theme.id.ToLowerInvariant(),theme) |> Map.ofList
          light=themes |> List.choose (entry false); dark=themes |> List.choose (entry true) }
    let mutable private current = catalog [] Map.empty
    let private snapshot() = Threading.Volatile.Read(&current)
    let private choicesChanged = Event<Set<string>*Set<string>>()
    let fileChoicesChanged = choicesChanged.Publish
    let internal publish files overrides =
        let choices entries = entries |> List.collect(fun f -> choiceKeys f.definition) |> Set.ofList
        let before,after = choices (snapshot()).files,choices files
        Threading.Volatile.Write(&current,catalog files overrides)
        if before<>after then choicesChanged.Trigger(before-after,after-before)
    let all () = (snapshot()).themes
    /// Theme names describe which tabs change. The colour sources remain searchable.
    let searchLabels (theme:TabThemeDefinition) =
        match theme.id with
        | "Accent" -> [theme.name; Strings.Appearance.windowsAccent]
        | "adaptive-accent" -> [theme.name; Strings.Themes.adaptiveAccent]
        | "mountain-lake" -> [theme.name; Strings.TabMenu.customImage]
        | _ -> [theme.name]
    let searchNames (theme:TabThemeDefinition) =
        theme.id :: (searchLabels theme |> List.collect Localization.all)

    /// A retired preset stays identifiable and editable while it is in use.
    let internal withCurrent selected =
        match TabThemeBuiltins.retired |> List.tryFind(fun theme -> selected=Some theme.id) with
        | Some theme -> all() @ [theme]
        | None -> all()
    let files () = (snapshot()).files
    let internal overrides () = (snapshot()).overrides
    let tryOverride id = (overrides()).TryFind id
    let edited dark id = tryOverride id |> Option.bind(fun file -> variant dark file.definition) |> Option.isSome
    let tryFind (id:string) =
        if String.IsNullOrEmpty id then None else (snapshot()).byKey.TryFind(id.ToLowerInvariant())
    let forProfile dark =
        let items = snapshot()
        if dark then items.dark else items.light
    let tryForProfile dark id = tryFind id |> Option.bind (entry dark)
    let resolve dark variant =
        let accent,fill = SystemAccent.tokens dark
        TabTheme.resolve dark accent fill variant
    /// Only the built-in terminal uses a fixed-width face. Shared files contain no font choice.
    let resolveTheme dark (theme:TabThemeDefinition,variant) =
        let palette,effects = resolve dark variant
        if theme.category=StyledTheme && theme.id="retro-terminal" then
            palette,{effects with font=MonospaceFont}
        else palette,effects
    let resolveVariant dark id = tryForProfile dark id |> Option.map (resolveTheme dark)

module ThemePresets =
    /// Stored as the preset choice when the user's own palette is chosen.
    let customKey = "custom"
    /// The preset made from Windows' accent colour.
    let accentKey = "Accent"
    let accentTints = TabTheme.accentTints
    /// A preset's dot in the list: its hue, at a lightness that shows on the list, with about three
    /// times the colour of the muted tab it stands for. Only brightened, the dots of dark presets
    /// came out grey-white and hard to tell apart. A grey preset stays grey.
    let previewColor dark (color:Color) =
        if System.Windows.Forms.SystemInformation.HighContrast then color
        else
            let _,a,b = Theme.OkLab.ofColor color
            let chroma = sqrt(a*a+b*b)
            let shown = if chroma<0.01 then 0.0 else min 0.13 (max 0.07 (chroma*3.0))
            Theme.OkLab.ofLch (if dark then 0.76 else 0.70) shown (atan2 b a)
    let keyForProfile dark (s:AppearancePreferences) = if dark then s.darkPreset else s.lightPreset
    let variantForProfile dark (s:AppearancePreferences) =
        if keyForProfile dark s="" then dark
        elif dark then s.darkPresetDark else s.lightPresetDark
    let editKey dark id = (if dark then "dark:" else "light:")+id
    let baseKey dark id = editKey dark id+"@base"
    /// Beside an edit of the accent preset, the tints it was made on.
    let accentBaseKey dark = baseKey dark accentKey
    /// The colours a setting names, read and written on a palette. The separator follows the text
    /// and inactive tab colours, so it has no setting of its own.
    let colorFields : (string * (TabPalette -> Color) * (Color -> TabPalette -> TabPalette)) list = [
        "tabTextColor",(fun p -> p.tabTextColor),(fun v p -> {p with tabTextColor=v})
        "tabActiveBgColor",(fun p -> p.tabActiveBgColor),(fun v p -> {p with tabActiveBgColor=v})
        "tabHighlightBgColor",(fun p -> p.tabHighlightBgColor),(fun v p -> {p with tabHighlightBgColor=v})
        "tabNormalBgColor",(fun p -> p.tabNormalBgColor),(fun v p -> {p with tabNormalBgColor=v})
        // A tab whose window flashes for attention, as its taskbar button does.
        "tabFlashBgColor",(fun p -> p.tabFlashBgColor),(fun v p -> {p with tabFlashBgColor=v}) ]
    let fieldName = function
        | "tabTextColor" -> "text"
        | "tabActiveBgColor" -> "activeBg"
        | "tabHighlightBgColor" -> "hoverBg"
        | "tabNormalBgColor" -> "inactiveBg"
        | "tabFlashBgColor" -> "flashBg"
        | key -> invalidArg "key" key
    let sources dark id (s:AppearancePreferences) =
        defaultArg (s.colorSources.TryFind (editKey dark id)) Map.empty

    // Keep the stored palette as a fallback for older builds. Resolve links at paint time.
    let withSources dark id (s:AppearancePreferences) palette =
        let fields = sources dark id s
        if fields.IsEmpty then palette
        else
            colorFields |> List.fold(fun p (key,_,write) ->
                match fields.TryFind key with
                | Some token -> write (SystemAccent.color dark token) p
                | None -> p) palette
            |> Theme.followSeparator None palette
    /// Carry over swaps and derived separators to the current accent. An older edit saved
    /// without a base keeps its own RGB values.
    let editedPalette dark id (now:TabPalette) (edits:Map<string,TabPalette>) =
        match edits.TryFind(editKey dark id),edits.TryFind(baseKey dark id) with
        | None,_ -> now
        | Some edit,None -> edit
        | Some edit,Some basis ->
            let slots (p:TabPalette) =
                [p.tabTextColor;p.tabActiveBgColor;p.tabHighlightBgColor;p.tabNormalBgColor;p.tabBorderColor;p.tabFlashBgColor]
            let tints = List.zip (slots basis) (slots now)
            let same (a:Color) (b:Color) = a.ToArgb()=b.ToArgb()
            let carry get =
                let c = get edit
                if same c (get basis) then get now
                else tints |> List.tryPick(fun (old,current) -> if same c old then Some current else None) |> Option.defaultValue c
            let text,normal = carry (fun p -> p.tabTextColor),carry (fun p -> p.tabNormalBgColor)
            let border =
                if same edit.tabBorderColor (Theme.blend 0.25 edit.tabTextColor edit.tabNormalBgColor) then Theme.blend 0.25 text normal
                else carry (fun p -> p.tabBorderColor)
            { tabTextColor=text; tabNormalBgColor=normal; tabBorderColor=border
              tabHighlightBgColor=carry (fun p -> p.tabHighlightBgColor)
              tabActiveBgColor=carry (fun p -> p.tabActiveBgColor); tabFlashBgColor=carry (fun p -> p.tabFlashBgColor) }

    /// Files, accent colours and the editor palettes can change after selection.
    let followsDefinition (theme:TabThemeDefinition) (variant:TabThemeVariant) =
        theme.category=EditorTheme || theme.category=UserTheme || TabTheme.followsAccent variant.palette

    /// A text edit wins over state colours until it is reverted. Other edits leave them intact.
    let profile dark (s:AppearancePreferences) =
        if not s.useCustomColors then (if dark then Theme.darkPalette else Theme.lightPalette),TabEffects.plain
        else
            let stored = if dark then s.darkPalette else s.lightPalette
            let side = variantForProfile dark s
            let key = keyForProfile dark s
            match ThemeRegistry.tryForProfile side key with
            | None -> withSources side key s stored,TabEffects.plain
            | Some(theme,variant) ->
                let original,effects = ThemeRegistry.resolveTheme side (theme,variant)
                let palette =
                    if followsDefinition theme variant || ThemeRegistry.edited side theme.id then
                        editedPalette side theme.id original s.presetEdits
                    else stored
                let palette = withSources side theme.id s palette
                if (effects.activeTextColor.IsSome || effects.inactiveTextColor.IsSome) &&
                   (palette.tabTextColor.ToArgb()<>original.tabTextColor.ToArgb() || (sources side theme.id s).ContainsKey "tabTextColor") then
                    let ink = Some palette.tabTextColor
                    palette,{effects with activeTextColor=ink;inactiveTextColor=ink}
                else palette,effects
