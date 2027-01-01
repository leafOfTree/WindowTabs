namespace Bemo
open System
open System.Drawing

/// Editing the tab colours of the light or dark look, as the Appearance page and the command
/// palette both do: a change to a preset's colours is kept as that preset's edit, and a change
/// to the user's own colours makes them the custom palette. Pure functions of the preferences.
module PaletteEditing =
    let paletteForProfile dark (s:AppearancePreferences) = if dark then s.darkPalette else s.lightPalette
    let customForProfile dark (s:AppearancePreferences) =
        (if dark then s.darkCustomPalette else s.lightCustomPalette)
        |> ThemePresets.withSources dark ThemePresets.customKey s
    let activePalette dark (s:AppearancePreferences) = ThemePresets.profile dark s |> fst
    let setActive dark palette (s:AppearancePreferences) =
        if dark then {s with darkPalette=palette;useCustomColors=true}
        else {s with lightPalette=palette;useCustomColors=true}
    let setCustom dark palette (s:AppearancePreferences) =
        if dark then {s with darkCustomPalette=palette} else {s with lightCustomPalette=palette}
    let values (p:TabPalette) =
        [p.tabTextColor;p.tabActiveBgColor;p.tabHighlightBgColor;p.tabNormalBgColor;p.tabBorderColor;p.tabFlashBgColor]
        |> List.map(fun c -> c.ToArgb())
    let original dark id =
        match ThemeRegistry.resolveVariant dark id with
        | Some(palette,_) -> palette
        | None -> if dark then Theme.darkPalette else Theme.lightPalette
    let editKey = ThemePresets.editKey
    let colorFields = ThemePresets.colorFields
    /// A preset as the user left it, including edits carried over to the current accent.
    let presetPalette dark (s:AppearancePreferences) id =
        ThemePresets.editedPalette dark id (original dark id) s.presetEdits
        |> ThemePresets.withSources dark id s
    let withoutEdit dark id (edits:Map<string,TabPalette>) =
        edits.Remove(editKey dark id).Remove(ThemePresets.baseKey dark id)
    let withEdit dark id palette (edits:Map<string,TabPalette>) =
        let edits = edits.Add(editKey dark id,palette)
        match ThemeRegistry.tryForProfile dark id with
        // Remember the base so an edit to one slot does not freeze the others.
        | Some(theme,variant) when ThemePresets.followsDefinition theme variant || ThemeRegistry.edited dark id ->
            edits.Add(ThemePresets.baseKey dark id,original dark id)
        | _ -> edits
    let private setPreset dark side key (s:AppearancePreferences) =
        if dark then {s with darkPreset=key; darkPresetDark=side}
        else {s with lightPreset=key; lightPresetDark=side}
    let private sideFor = ThemePresets.variantForProfile

    /// Old palettes predate stored keys and effects. Only match them to classic presets.
    let selection dark (s:AppearancePreferences) =
        let key = ThemePresets.keyForProfile dark s
        match ThemeRegistry.tryForProfile (sideFor dark s) key with
        | Some(theme,_) -> Some theme.id
        | None when key=ThemePresets.customKey -> None
        | None ->
            let current = values (activePalette dark s)
            ThemeRegistry.forProfile dark |> List.tryPick(fun (theme,_) ->
                if theme.category=ClassicTheme && values (original dark theme.id)=current then Some theme.id else None)

    /// A quick edit belongs to the variant. Refresh both stored palettes only
    /// when the two modes explicitly point to that very same variant.
    let private editActive dark side id next s =
        let changed = s |> setActive dark next |> setPreset dark side id
        if ThemePresets.keyForProfile (not dark) s=id && sideFor (not dark) s=side then
            setActive (not dark) next changed
        else changed

    let edit dark change (s:AppearancePreferences) =
        let current = activePalette dark s
        let selected = selection dark s
        let side = sideFor dark s
        let next = change current |> Theme.followSeparator (selected |> Option.map (original side)) current
        if values next=values current then s
        else
            match selected with
            | None -> s |> editActive dark side ThemePresets.customKey next |> setCustom side next
            | Some id ->
                let edits =
                    if values next=values (original side id) then withoutEdit side id s.presetEdits
                    else withEdit side id next s.presetEdits
                {editActive dark side id next s with presetEdits=edits}

    let private field name = colorFields |> List.find(fun (key,_,_) -> key=name)
    let private sourceOf side id key =
        ThemeRegistry.tryForProfile side id |> Option.bind(fun (_,v) ->
            match v.palette with
            | AccentTints -> None
            | AccentOverrides edits -> edits.TryFind (ThemePresets.fieldName key)
            | PaletteSpec p ->
                match key with
                | "tabTextColor" -> Some p.text
                | "tabActiveBgColor" -> Some p.activeBg
                | "tabHighlightBgColor" -> Some p.hoverBg
                | "tabNormalBgColor" -> Some p.inactiveBg
                | "tabFlashBgColor" -> Some p.flashBg
                | _ -> None)

    /// A source, unlike its resolved RGB, survives a Windows colour change.
    let colorToken dark key s =
        let side = sideFor dark s
        let id = defaultArg (selection dark s) ThemePresets.customKey
        let _,read,_ = field key
        let color = read (activePalette dark s)
        match (ThemePresets.sources side id s).TryFind key with
        | Some token when s.useCustomColors -> token
        | _ ->
            match sourceOf side id key with
            | Some(AccentToken _ as token) when s.useCustomColors && (SystemAccent.color side token).ToArgb()=color.ToArgb() -> token
            | _ -> FixedColor color

    let setColor dark key token s =
        let side = sideFor dark s
        let id = defaultArg (selection dark s) ThemePresets.customKey
        let _,_,write = field key
        let changed = edit dark (write (SystemAccent.color side token)) s
        let fields = ThemePresets.sources side id s
        let next =
            match token,sourceOf side id key with
            | AccentToken a,Some(AccentToken b) when a=b -> fields.Remove key
            | AccentToken _,_ -> fields.Add(key,token)
            | FixedColor c,Some(FixedColor original) when c.ToArgb()=original.ToArgb() -> fields.Remove key
            // A fixed RGB may coincide with a tint that moves when the Windows accent changes.
            | FixedColor _,_ when ThemeRegistry.tryForProfile side id |> Option.exists(fun (_,v) -> TabTheme.followsAccent v.palette) ->
                fields.Add(key,token)
            | FixedColor _,_ -> fields.Remove key
        if fields=next then changed
        else
            // Selecting the same visible RGB can attach or detach a source.
            let name = editKey side id
            let sources = if next.IsEmpty then changed.colorSources.Remove name else changed.colorSources.Add(name,next)
            let result = {changed with colorSources=sources}
            let palette = paletteForProfile dark changed |> write (SystemAccent.color side token)
            let result = editActive dark side id palette result
            if id=ThemePresets.customKey then setCustom side palette result else result

    /// A missing key can also mean a legacy, hand-edited palette, even when it is disabled.
    let private untouched dark (s:AppearancePreferences) =
        let key = ThemePresets.keyForProfile dark s
        (key="" || String.Equals(key,"Default",StringComparison.OrdinalIgnoreCase)) && sideFor dark s=dark &&
        not (s.presetEdits.ContainsKey(editKey dark "Default")) &&
        not (s.colorSources.ContainsKey(editKey dark "Default")) &&
        values (paletteForProfile dark s)=values (if dark then Theme.darkPalette else Theme.lightPalette)

    let chooseProfile dark side id (s:AppearancePreferences) =
        s |> setActive dark (presetPalette side s id) |> setPreset dark side id

    /// Keep a naturally matched pair together on subsequent quick choices.
    /// Leave a different or individually edited opposite profile untouched.
    let private pairedWith dark (s:AppearancePreferences) =
        let id = ThemePresets.keyForProfile dark s
        id=ThemePresets.keyForProfile (not dark) s && sideFor dark s=dark && sideFor (not dark) s<>dark &&
        not (s.presetEdits.ContainsKey(editKey (not dark) id) || s.colorSources.ContainsKey(editKey (not dark) id)) &&
        (ThemeRegistry.tryFind id |> Option.exists ThemeRegistry.paired) &&
        values (paletteForProfile (not dark) s)=values (original (not dark) id)

    /// The destination profile belongs to the interface. The variant belongs
    /// to the tab strip and is independent of that interface's lightness.
    let chooseVariant dark side id (s:AppearancePreferences) =
        match ThemeRegistry.tryForProfile side id with
        | None -> s
        | Some(theme,_) ->
            let selected = chooseProfile dark side theme.id s
            if dark=side && s.mode=SystemTheme && ThemeRegistry.paired theme && (untouched (not dark) s || pairedWith dark s) then
                chooseProfile (not dark) (not dark) theme.id selected
            else selected

    let chooseTheme dark id (s:AppearancePreferences) =
        match ThemeRegistry.tryFind id with
        | Some theme -> chooseVariant dark (ThemeRegistry.availableSide dark theme) theme.id s
        | None -> s

    /// Undo a theme choice without reverting layout, interface mode or edits made elsewhere.
    let restoreSelection (saved:AppearancePreferences) (current:AppearancePreferences) =
        { current with lightPreset=saved.lightPreset; darkPreset=saved.darkPreset; useCustomColors=saved.useCustomColors
                       lightPresetDark=saved.lightPresetDark; darkPresetDark=saved.darkPresetDark
                       lightPalette=saved.lightPalette; darkPalette=saved.darkPalette }

    let chooseCustomVariant dark side (s:AppearancePreferences) =
        s |> setActive dark (customForProfile side s) |> setPreset dark side ThemePresets.customKey
    let chooseCustom dark = chooseCustomVariant dark dark
    /// Reset just the profile being edited, including when leaving Custom for Default.
    let resetColors dark (s:AppearancePreferences) =
        let selected = selection dark s
        let side = if selected.IsSome then sideFor dark s else dark
        let id = defaultArg selected "Default"
        {editActive dark side id (original side id) s with
            presetEdits=withoutEdit side id s.presetEdits
            colorSources=s.colorSources.Remove(editKey side id)}
    let canReset dark (s:AppearancePreferences) =
        match selection dark s with
        | Some id ->
            let side = sideFor dark s
            s.colorSources.ContainsKey(editKey side id) || values (activePalette dark s)<>values (original side id)
        | None -> true
    let swapActiveInactive (palette:TabPalette) = {palette with tabActiveBgColor=palette.tabNormalBgColor; tabNormalBgColor=palette.tabActiveBgColor}
    let swapColors dark s =
        let active = colorToken dark "tabActiveBgColor" s
        let inactive = colorToken dark "tabNormalBgColor" s
        let fields = ThemePresets.sources (sideFor dark s) (defaultArg (selection dark s) ThemePresets.customKey) s
        match active,inactive with
        | FixedColor _,FixedColor _ when not (fields.ContainsKey "tabActiveBgColor" || fields.ContainsKey "tabNormalBgColor") ->
            edit dark swapActiveInactive s
        | _ -> s |> setColor dark "tabActiveBgColor" inactive |> setColor dark "tabNormalBgColor" active
    let isEdited dark (s:AppearancePreferences) id =
        s.presetEdits.ContainsKey(editKey dark id) || s.colorSources.ContainsKey(editKey dark id) || ThemeRegistry.edited dark id
    let presetLabel dark (s:AppearancePreferences) (theme:TabThemeDefinition) =
        let name = tr theme.name
        if isEdited dark s theme.id then tr (Strings.Appearance.editedPreset name) else name
    let variantLabel dark name = name+" · "+tr (if dark then Strings.Appearance.dark else Strings.Appearance.light)
    let currentLabel dark s =
        let side = sideFor dark s
        let name,paired =
            match selection dark s |> Option.bind ThemeRegistry.tryFind with
            | Some theme -> presetLabel side s theme,ThemeRegistry.paired theme
            | None -> tr Strings.Appearance.custom,true
        if dark<>side && paired then variantLabel side name else name

/// A colour remembered for an app, in `appTabColors` by its program's path: the tab menu and the
/// palette both read and change it here.
module AppTabColors =
    let private colors() = Services.settings.getValue("appTabColors") :?> Map<string,string>
    let remembered path = colors() |> Map.exists(fun saved _ -> AppIdentity.same saved path)
    /// The colour the app remembers, if any.
    let colorOf path = colors() |> Map.tryPick(fun saved value -> if AppIdentity.same saved path then Theme.parseTabColor value else None)
    /// Remembers a colour for the app, or with None forgets it.
    let save path (color:TabColorChoice option) =
        let others = colors() |> Map.filter(fun saved _ -> not (AppIdentity.same saved path))
        let next = match color with Some value -> others.Add(path,Theme.formatTabColor value) | None -> others
        Services.settings.setValue("appTabColors",box next)
    /// A colour chosen for one of the app's tabs: the app's own too, while it remembers one.
    let chosen path color = if remembered path then save path (Some color)

/// A colour remembered for a window title, as `AppTabColors` does for an app.
module TabTitleColors =
    let rules() = Services.settings.getValue("tabTitleColors") :?> TabTitleColor list
    let mutable manage : IntPtr -> unit = ignore
    let remove rule =
        let current = rules()
        current |> List.tryFindIndex ((=) rule) |> Option.iter(fun index ->
            Services.settings.setValue("tabTitleColors",box (List.removeAt index current)))
    /// The short caption used for display would make titles with a long common prefix collide.
    let titleOf (hwnd:IntPtr) =
        let rec read (capacity:int) =
            let text = System.Text.StringBuilder(capacity)
            let count = WinUserApi.GetWindowText(hwnd,text,capacity)
            if count<capacity-1 then text.ToString()
            elif capacity>=32769 then ""
            else read (min 32769 (capacity*2))
        read 256
    let private customName hwnd =
        Services.program.getWindowNameOverride hwnd |> Option.filter (String.IsNullOrWhiteSpace >> not)
    /// Editing a renamed tab leaves rules for its underlying window title intact.
    let editableTitle hwnd = customName hwnd |> Option.defaultWith(fun () -> titleOf hwnd)
    /// Even a partial match on the custom name takes priority over the window title.
    let tryMatch hwnd lookup =
        customName hwnd |> Option.bind lookup |> Option.orElseWith(fun () -> lookup (titleOf hwnd))
    let matching rules path hwnd =
        TitleColors.forApp rules path |> Option.bind (tryMatch hwnd)
    let remembered title = TitleColors.remembers (rules()) title
    /// The colour kept for exactly this title, whatever a pattern gives it.
    let colorOf title = TitleColors.kept (rules()) title
    let save title color =
        // Nothing to forget: leave the settings file alone.
        if Option.isSome color || remembered title then
            Services.settings.setValue("tabTitleColors",box (TitleColors.set (rules()) title color))
    /// Like the colour picker, the themed prompt is installed at startup.
    let mutable promptPart : Rectangle -> string -> (string -> bool) -> (string -> unit) -> unit = fun _ _ _ _ -> ()
    /// Both menu and palette target the title and colour visible when the choice was opened.
    let partChoice hwnd title color =
        let savePart part value =
            Services.settings.setValue("tabTitleColors",box (TitleColors.setPart (rules()) part value))
        match TitleColors.matchingPart (rules()) title,color with
        | Some part,_ -> Some(Some part,fun () -> savePart part None)
        | None,Some _ ->
            Some(None,fun () ->
                // Read the fallback once, without querying another window on every keystroke.
                let original = customName hwnd |> Option.map(fun _ -> titleOf hwnd)
                let matches part =
                    TitleColors.containsPart title part || (original |> Option.exists(fun name -> TitleColors.containsPart name part))
                promptPart (Win32Helper.GetVisibleWindowRectangle hwnd) title matches (fun part ->
                    if TitleColors.validPart part then savePart part color))
        | _ -> None

    /// A colour chosen for a tab: its title's own too, while the title remembers one.
    let chosen title color = if remembered title then save title (Some color)

module TabColorActions =
    /// A substring rule or an automatic palette alone survives Clear color.
    let canClear tabs remembersApp remembersTitle remembersGroup =
        remembersApp || remembersTitle || remembersGroup ||
        (tabs |> List.exists(Services.program.getTabColorOverride >> Option.isSome))

/// Where an app's tabs were dragged to along their row, in `appTabPositions` by its program's
/// path as a share of the width left beside them: a new group of the app starts there.
module AppTabPositions =
    let private positions() = Services.settings.getValue("appTabPositions") :?> Map<string,float>
    let tryFind path = positions() |> Map.tryPick(fun saved fraction -> if AppIdentity.same saved path then Some fraction else None)
    let private without path = positions() |> Map.filter(fun saved _ -> not (AppIdentity.same saved path))
    let remember path (fraction:float) = Services.settings.setValue("appTabPositions",box ((without path).Add(path,fraction)))
    /// An alignment chosen for the app's tabs puts its next groups back on the setting.
    let forget path = if (tryFind path).IsSome then Services.settings.setValue("appTabPositions",box (without path))
