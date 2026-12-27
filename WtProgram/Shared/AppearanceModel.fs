namespace Bemo
open System.Drawing

/// Logical or scaled geometry, matching the units of the source appearance.
/// This record deliberately contains no palette fields.
type TabGeometry = {
    style:TabStyle
    height:int; maxWidth:int; overlap:int; heightOffset:int
    indentNormal:int }

module TabGeometry =
    /// Tabs drawn inside the window sit over its title bar; this extra margin keeps
    /// them clear of three 46px caption buttons plus a small gap before minimize.
    let captionButtonsReserve = 144
    let fromAppearance (appearance:TabAppearanceInfo) = {
        style=appearance.tabStyle
        height=appearance.tabHeight; maxWidth=appearance.tabMaxWidth
        overlap=appearance.tabOverlap; heightOffset=appearance.tabHeightOffset
        indentNormal=appearance.tabIndentNormal }
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module TabStyle =
    /// Stored names, in the order the settings page lists them.
    let names = ["joined";"folder";"floating"]
    let parse = function "folder" -> FolderTabs | "floating" -> FloatingTabs | _ -> JoinedTabs
    let serialize = function FolderTabs -> "folder" | FloatingTabs -> "floating" | JoinedTabs -> "joined"
    /// The name floating tabs were saved under in earlier betas, read as theirs until the next
    /// release, which drops it.
    let renamed (stored:string) = if stored="pill" then "floating" else stored
type TabPalette = {
    tabTextColor:Color; tabNormalBgColor:Color; tabHighlightBgColor:Color
    tabActiveBgColor:Color; tabBorderColor:Color; tabFlashBgColor:Color }

module TabPalette =
    let fromAppearance (a:TabAppearanceInfo) : TabPalette = {
        tabTextColor=a.tabTextColor; tabNormalBgColor=a.tabNormalBgColor
        tabHighlightBgColor=a.tabHighlightBgColor; tabActiveBgColor=a.tabActiveBgColor
        tabBorderColor=a.tabBorderColor; tabFlashBgColor=a.tabFlashBgColor }
    let composeWith (g:TabGeometry) (p:TabPalette) effects : TabAppearanceInfo = {
        tabEffects=effects
        tabStyle=g.style; tabHeight=g.height; tabMaxWidth=g.maxWidth; tabOverlap=g.overlap
        tabHeightOffset=g.heightOffset; tabIndentNormal=g.indentNormal
        tabIndentFlipped=g.indentNormal+TabGeometry.captionButtonsReserve
        tabTextColor=p.tabTextColor; tabNormalBgColor=p.tabNormalBgColor
        tabHighlightBgColor=p.tabHighlightBgColor; tabActiveBgColor=p.tabActiveBgColor
        tabBorderColor=p.tabBorderColor; tabFlashBgColor=p.tabFlashBgColor }
    let compose geometry palette = composeWith geometry palette TabEffects.plain

/// Judge each state against its own background and preserve readable choices.
module TextContrast =
    /// WCAG 2 contrast for normal-sized text.
    let minimum = 4.5
    // A picture can require hundreds of samples per title but only 256 channel values.
    let private linear =
        Array.init 256 (fun value ->
            let c = float value/255.0
            if c <= 0.03928 then c/12.92 else ((c+0.055)/1.055) ** 2.4)
    /// WCAG relative luminance, 0 for black to 1 for white.
    let luminance (color:Color) =
        0.2126*linear.[int color.R]+0.7152*linear.[int color.G]+0.0722*linear.[int color.B]
    /// From 1 (the same) to 21 (black on white).
    let ratio (a:Color) (b:Color) =
        let la,lb = luminance a,luminance b
        (max la lb+0.05)/(min la lb+0.05)
    /// The text taken a twentieth of the way towards black or white per step.
    let private shades (text:Color) (target:Color) =
        let channel (a:byte) (b:byte) t = int(System.Math.Round(float a+(float b-float a)*t))
        [1..20] |> List.map(fun step ->
            let t = float step/20.0
            Color.FromArgb(255,channel text.R target.R t,channel text.G target.G t,channel text.B target.B t))
    /// The text colour itself where it reads well on the background; otherwise the same colour
    /// taken darker or lighter, whichever the background allows, just until it does.
    let readable (text:Color) (background:Color) =
        if ratio text background >= minimum then text
        else
            let target = if ratio Color.Black background >= ratio Color.White background then Color.Black else Color.White
            shades text target
            |> List.tryFind(fun candidate -> ratio candidate background >= minimum)
            |> Option.defaultValue target
    /// Bound every RGB value between adjacent stops, including channel rounding.
    /// Opposing channels can make the middle darker than either end.
    let gradient (text:Color) (start:Color) (finish:Color) =
        let steps = 32
        let channel (a:byte) (b:byte) i = (int a*(steps-i)+int b*i)
        let bound upper i =
            let componentValue a b =
                let left,right = channel a b i,channel a b (i+1)
                if upper then min 255 ((max left right+steps-1)/steps+1)
                else max 0 (min left right/steps-1)
            Color.FromArgb(componentValue start.R finish.R,componentValue start.G finish.G,componentValue start.B finish.B)
            |> luminance
        let mutable low,high = 1.0,0.0
        for i in 0..steps-1 do
            low <- min low (bound false i)
            high <- max high (bound true i)
        let readableEverywhere colour =
            let ink = luminance colour
            (low+0.05)/(ink+0.05)>=minimum || (ink+0.05)/(high+0.05)>=minimum
        if readableEverywhere text then Some text
        else
            List.zip (shades text Color.Black) (shades text Color.White)
            |> List.tryPick(fun (darker,lighter) ->
                if readableEverywhere darker then Some darker
                elif readableEverywhere lighter then Some lighter
                else None)
    /// The other way round: the background taken lighter or darker, just until the text reads
    /// on it, for a background that may change where the text must not.
    let readableBackground (text:Color) (background:Color) =
        if ratio text background >= minimum then background
        else
            let target = if ratio text Color.White >= ratio text Color.Black then Color.White else Color.Black
            shades background target
            |> List.tryFind(fun candidate -> ratio text candidate >= minimum)
            |> Option.defaultValue target

type ThemeMode = SystemTheme | LightTheme | DarkTheme
module ThemeMode =
    let parse = function "light" -> LightTheme | "dark" -> DarkTheme | _ -> SystemTheme
    let serialize = function LightTheme -> "light" | DarkTheme -> "dark" | SystemTheme -> "system"

type AppearancePreferences = {
    geometry:TabGeometry
    /// None follows the active theme, independently of palette and boldness.
    legacyPalette:TabPalette
    lightPalette:TabPalette
    darkPalette:TabPalette
    /// The user's own palettes, kept apart so picking a preset never overwrites them.
    lightCustomPalette:TabPalette
    darkCustomPalette:TabPalette
    mode:ThemeMode
    useCustomColors:bool
    /// Stable theme IDs. "custom" selects a personal palette. Older settings
    /// leave the ID empty and infer the classic preset from its colours.
    lightPreset:string
    darkPreset:string
    /// Each interface mode can display either variant of its tab theme.
    lightPresetDark:bool
    darkPresetDark:bool
    /// Colours changed in a preset, by "light:Name" or "dark:Name"; the preset keeps them.
    presetEdits:Map<string,TabPalette>
    /// Per-variant sources, including a fixed shade explicitly detached from a live colour.
    colorSources:Map<string,Map<string,ThemeColorToken>> }
