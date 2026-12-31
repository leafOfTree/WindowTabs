namespace Bemo

open System
open System.Drawing
open System.Globalization
open Bemo.Json

type ThemeCategory = ClassicTheme | EditorTheme | VividTheme | StyledTheme | UserTheme
type ThemeFillSpec =
    | SolidSpec
    | GradientSpec of endColor:ThemeColorToken * angle:float32
    | GlassSpec of GlassOptions
    | MaterialSpec of TabMaterial
    | ImageSpec of TabImage * TabImageLayout

[<RequireQualifiedAccess>]
type ThemeStrokeSpec = {
    activeWidth: int
    inactiveWidth: int
    activeColor: ThemeColorToken option
    inactiveColor: ThemeColorToken option }

[<RequireQualifiedAccess>]
type ThemePaletteSpec = {
    text: ThemeColorToken
    activeBg: ThemeColorToken
    hoverBg: ThemeColorToken
    inactiveBg: ThemeColorToken
    border: ThemeColorToken
    flashBg: ThemeColorToken }

type ThemePaletteSource =
    | PaletteSpec of ThemePaletteSpec
    | AccentTints
    | AccentOverrides of Map<string,ThemeColorToken>

[<RequireQualifiedAccess>]
type TabThemeVariant = {
    palette: ThemePaletteSource
    activeText: ThemeColorToken option
    inactiveText: ThemeColorToken option
    accent: ThemeColorToken option
    fill: ThemeFillSpec
    indicator: string option
    inactiveEdgeAccent: bool
    stroke: ThemeStrokeSpec option }

[<RequireQualifiedAccess>]
type TabThemeDefinition = {
    schemaVersion: int
    id: string
    name: LocalizedText
    category: ThemeCategory
    author: string option
    light: TabThemeVariant option
    dark: TabThemeVariant option }

/// Definitions keep their tokens so a system colour change needs no file access.
module TabTheme =
    /// The editor and file format use the same list of material choices.
    let materials =
        [ BrushedMetal,"metal",Strings.Themes.metal
          WoodGrain,"wood",Strings.Themes.wood
          CarbonFiber,"carbon",Strings.Themes.carbon
          HolographicFoil,"foil",Strings.Themes.foil
          Blueprint,"blueprint",Strings.Themes.blueprint
          Filmstrip,"film",Strings.Themes.film
          Sketch,"sketch",Strings.Themes.sketch
          Decorative TabMotif.Pixel,"pixel",Strings.Themes.pixel
          Decorative TabMotif.Sticky,"sticky-notes",Strings.Themes.sticky
          Decorative TabMotif.Crystal,"crystal",Strings.Themes.crystal
          Decorative TabMotif.LCD,"retro-lcd",Strings.Themes.lcd
          Decorative TabMotif.Stitch,"stitch",Strings.Themes.stitch
          Decorative TabMotif.Ink,"ink-wash",Strings.Themes.ink
          Decorative TabMotif.Win95,"windows-95",Strings.Themes.win95
          Decorative TabMotif.Comic,"comic",Strings.Themes.comic
          Decorative TabMotif.Cassette,"cassette",Strings.Themes.cassette
          Decorative TabMotif.Neon,"neon",Strings.Themes.neon
          Decorative TabMotif.MagicCards,"magic-cards",Strings.Appearance.switcherMagic ]

    let plain palette : TabThemeVariant = {
        palette=palette; activeText=None; inactiveText=None; accent=None; fill=SolidSpec
        indicator=None; inactiveEdgeAccent=false; stroke=None }

    let fixedColors (p:TabPalette) : ThemePaletteSpec =
        {
            text=FixedColor p.tabTextColor; activeBg=FixedColor p.tabActiveBgColor
            hoverBg=FixedColor p.tabHighlightBgColor; inactiveBg=FixedColor p.tabNormalBgColor
            border=FixedColor p.tabBorderColor; flashBg=FixedColor p.tabFlashBgColor }

    let fixedPalette p = PaletteSpec(fixedColors p)

    let paletteKeys = ["text";"activeBg";"hoverBg";"inactiveBg";"border";"flashBg"]
    let private overlay (edits:Map<string,ThemeColorToken>) (p:ThemePaletteSpec) : ThemePaletteSpec =
        let get key original = defaultArg (edits.TryFind key) original
        { text=get "text" p.text; activeBg=get "activeBg" p.activeBg; hoverBg=get "hoverBg" p.hoverBg
          inactiveBg=get "inactiveBg" p.inactiveBg; border=get "border" p.border; flashBg=get "flashBg" p.flashBg }

    /// Editing a single tint must leave the rest linked to Windows.
    let withOverrides (edits:Map<string,ThemeColorToken>) source =
        if edits.IsEmpty then source
        else
            match source with
            | PaletteSpec p -> PaletteSpec(overlay edits p)
            | AccentTints -> AccentOverrides edits
            | AccentOverrides existing -> AccentOverrides(Map.fold (fun (m:Map<_,_>) key value -> m.Add(key,value)) existing edits)

    /// Windows may update the base colours independently of the selected preset.
    let followsAccent = function
        | AccentTints | AccentOverrides _ -> true
        | PaletteSpec p ->
            let dynamic = function FixedColor _ -> false | _ -> true
            dynamic p.text || dynamic p.activeBg || dynamic p.hoverBg || dynamic p.inactiveBg ||
            dynamic p.border || dynamic p.flashBg

    /// The Windows preset uses graduated tints, including the original profile's flash colour.
    let accentTints dark (accent:Color) =
        let mix (from:Color) (t:float) =
            let step (a:byte) (b:byte) = int(Math.Round(float a+(float b-float a)*t))
            Color.FromArgb(step from.R accent.R,step from.G accent.G,step from.B accent.B)
        if dark then
            let ground = Color.FromRGB(0x1E1E1E)
            { Theme.darkPalette with tabTextColor=mix Color.White 0.10;tabActiveBgColor=mix ground 0.10
                                     tabHighlightBgColor=mix ground 0.22;tabNormalBgColor=mix ground 0.36;tabBorderColor=mix ground 0.62 }
        else
            { Theme.lightPalette with tabTextColor=mix Color.Black 0.30;tabActiveBgColor=mix Color.White 0.04
                                      tabHighlightBgColor=mix Color.White 0.12;tabNormalBgColor=mix Color.White 0.28;tabBorderColor=mix Color.White 0.50 }

    let paletteSpec dark accent = function
        | PaletteSpec p -> p
        | AccentTints -> fixedColors (accentTints dark accent)
        | AccentOverrides edits -> overlay edits (fixedColors (accentTints dark accent))

    let resolve dark accent adaptiveAccent (variant:TabThemeVariant) =
        let colour = function
            | FixedColor c -> c
            | AccentToken WindowsAccent -> accent
            | AccentToken AdaptiveAccent -> adaptiveAccent
        let optional = Option.map colour
        let palette =
            match variant.palette with
            | AccentTints -> accentTints dark accent
            | source ->
                let p = paletteSpec dark accent source
                { tabTextColor=colour p.text; tabActiveBgColor=colour p.activeBg
                  tabHighlightBgColor=colour p.hoverBg; tabNormalBgColor=colour p.inactiveBg
                  tabBorderColor=colour p.border; tabFlashBgColor=colour p.flashBg }
        let fill =
            match variant.fill with
            | SolidSpec -> SolidFill
            | GradientSpec(last,angle) -> GradientFill(colour last,angle)
            | GlassSpec options -> GlassFill options
            | MaterialSpec material -> MaterialFill(material,Point.Empty)
            | ImageSpec(image,layout) -> ImageFill(image,layout,Rectangle.Empty)
        let stroke = variant.stroke |> Option.map(fun s ->
            { activeWidth=s.activeWidth; inactiveWidth=s.inactiveWidth
              activeColor=optional s.activeColor; inactiveColor=optional s.inactiveColor })
        palette,{ fill=fill; glassLayer=None; gradientTextColor=None; activeTextColor=optional variant.activeText; inactiveTextColor=optional variant.inactiveText
                  accentColor=optional variant.accent; indicator=variant.indicator; inactiveEdgeAccent=variant.inactiveEdgeAccent
                  stroke=stroke; font=SystemFont }

/// JSON v1 is independent of the legacy settings format and the Windows colour cache.
module TabThemeJson =
    let private materials = TabTheme.materials |> List.map(fun (kind,key,_) -> key,kind)
    let private fills = ["solid";"gradient";"glass";"image"] @ List.map fst materials
    let private layouts = ["tile",RepeatImage; "strip",AcrossStrip; "active",ActiveOnlyImage; "tab",EachTab]
    let private categories =
        ["classic",ClassicTheme; "editor",EditorTheme; "vivid",VividTheme; "styled",StyledTheme; "user",UserTheme]

    let private child (o:JObject) key =
        match o.[key] with :? JObject as value -> Some value | _ -> None
    let private text (o:JObject) key =
        match o.[key] with
        | :? JValue as v when v.Type=JTokenType.String -> Some(string v.Value)
        | _ -> None
    let private number (o:JObject) key fallback =
        match o.[key] with
        | :? JValue as v when v.Type=JTokenType.Integer || v.Type=JTokenType.Float ->
            match Double.TryParse(v.ToString(Formatting.None),NumberStyles.Float,CultureInfo.InvariantCulture) with
            | true,n when not (Double.IsInfinity n || Double.IsNaN n) -> n
            | _ -> fallback
        | _ -> fallback

    let private token o key = text o key |> Option.bind Theme.parseColorToken

    let private readVariant dark (o:JObject) : TabThemeVariant =
        let colors = child o "colors" |> Option.defaultWith JObject
        let effects = child o "effects" |> Option.defaultWith JObject
        let basis = if dark then Theme.darkPalette else Theme.lightPalette
        let field key fallback = token colors key |> Option.defaultValue (FixedColor fallback)
        let palette =
            if text o "colors"=Some "accentTints" then AccentTints
            elif text colors "base"=Some "accentTints" then
                let overrides =
                    TabTheme.paletteKeys |> List.choose(fun key -> token colors key |> Option.map(fun t -> key,t))
                TabTheme.withOverrides (Map.ofList overrides) AccentTints
            else
                PaletteSpec {
                    text=field "text" basis.tabTextColor; activeBg=field "activeBg" basis.tabActiveBgColor
                    hoverBg=field "hoverBg" basis.tabHighlightBgColor; inactiveBg=field "inactiveBg" basis.tabNormalBgColor
                    border=field "border" basis.tabBorderColor; flashBg=field "flashBg" basis.tabFlashBgColor }
        let fill =
            match text effects "fill",token effects "gradientEnd" with
            | Some "gradient",Some last ->
                let degrees = number effects "gradientAngle" 0.0 % 360.0
                GradientSpec(last,float32 (if degrees<0.0 then degrees+360.0 else degrees) % 360.f)
            | Some "image",_ ->
                let layout = text effects "imageLayout" |> Option.bind(fun key -> List.tryFind (fst >> (=) key) layouts)
                match text effects "imagePng" |> Option.bind TabImage.TryRead with
                | Some image ->
                    let mode = layout |> Option.map snd |> Option.defaultValue RepeatImage
                    match text effects "imageSidePng" with
                    | None -> ImageSpec(image,mode)
                    | Some data ->
                        match TabImage.TryRead data |> Option.bind image.TryWithSide with
                        | Some pair when mode=AcrossStrip -> ImageSpec(pair,mode)
                        | _ -> raise (FormatException((if dark then "dark" else "light")+".effects.imageSidePng"))
                | None -> raise (FormatException((if dark then "dark" else "light")+".effects.imagePng"))
            | Some "glass",_ ->
                let setting key low high fallback =
                    number effects key (float fallback) |> max (float low) |> min (float high) |> int
                GlassSpec {
                    blurRadius=setting "blurRadius" GlassOptions.minBlur GlassOptions.maxBlur GlassOptions.defaults.blurRadius
                    tintOpacity=setting "tintOpacity" 0 100 GlassOptions.defaults.tintOpacity }
            | Some key,_ ->
                materials |> List.tryFind(fun (k,_) -> k=key)
                |> Option.map(snd >> MaterialSpec) |> Option.defaultValue SolidSpec
            | _ -> SolidSpec
        let stroke = child effects "stroke" |> Option.map(fun s ->
            let width key = number s key 0.0 |> max 0.0 |> min 4.0 |> int
            let spec : ThemeStrokeSpec =
                { activeWidth=width "activeWidth"; inactiveWidth=width "inactiveWidth"
                  activeColor=token s "activeColor"; inactiveColor=token s "inactiveColor" }
            spec)
        let edge =
            match effects.["inactiveEdgeAccent"] with
            | :? JValue as v when v.Type=JTokenType.Boolean -> unbox<bool> v.Value
            | _ -> false
        { palette=palette; activeText=token colors "activeText"; inactiveText=token colors "inactiveText"
          accent=token colors "accent"; fill=fill; stroke=stroke; inactiveEdgeAccent=edge
          indicator=text effects "indicator" |> Option.filter(fun s -> List.contains s ["Edge";"Bar";"Side";"Outline";"Off"]) }

    let private slug (value:string) =
        let result = Text.RegularExpressions.Regex.Replace(value,"[^A-Za-z0-9_-]+","-").Trim('-','_')
        if result="" then "theme" else result

    let private read (root:JObject) : TabThemeDefinition option =
        let variant key dark = child root key |> Option.map (readVariant dark)
        let light,dark = variant "light" false,variant "dark" true
        if light.IsNone && dark.IsNone then None
        else
            let nonempty key = text root key |> Option.filter (String.IsNullOrWhiteSpace >> not)
            let name = nonempty "name"
            let id = nonempty "id" |> Option.orElse name |> Option.defaultValue "theme" |> slug
            let category = text root "category" |> Option.bind(fun key -> List.tryFind (fst >> (=) key) categories)
            Some { schemaVersion=number root "schemaVersion" 1.0 |> max 1.0 |> min (float Int32.MaxValue) |> int
                   id=id; name=Localization.literal (defaultArg name id); category=category |> Option.map snd |> Option.defaultValue UserTheme
                   author=nonempty "author"; light=light; dark=dark }

    let private parseRoot (json:string) =
        try if String.IsNullOrWhiteSpace json then Error "JSON" else Ok(JObject.Parse(json))
        with
        | :? JsonReaderException as e -> Error(sprintf "JSON (%d, %d)" e.LineNumber (e.LinePosition+1))
        | :? ArgumentException | :? FormatException | :? OverflowException -> Error "JSON"

    let tryParse json =
        try match parseRoot json with Ok root -> read root | Error _ -> None
        with :? FormatException -> None

    /// Importing a typo should point to the field rather than silently replacing a colour.
    let validate json =
        let invalid path = raise (FormatException(path))
        let fields (o:JObject) prefix check =
            for property in o.Properties() do
                let path = prefix+property.Name
                if not (check path property.Name property.Value) then invalid path
        let finite o key = not (Double.IsNaN(number o key Double.NaN))
        let oneOf o key choices = text o key |> Option.exists(fun s -> List.contains s choices)
        let stroke prefix o =
            fields o prefix (fun _ key v ->
                match key with
                | "activeWidth" | "inactiveWidth" ->
                    let width = number o key -1.0
                    v.Type=JTokenType.Integer && width>=0.0 && width<=4.0
                | "activeColor" | "inactiveColor" -> (token o key).IsSome
                | _ -> false)
        let effects prefix o =
            fields o prefix (fun path key v ->
                match key with
                | "fill" -> oneOf o key fills
                | "imagePng" -> text o "fill"=Some "image" && v.Type=JTokenType.String
                | "imageSidePng" -> text o "fill"=Some "image" && text o "imageLayout"=Some "strip" && v.Type=JTokenType.String
                | "imageLayout" -> text o "fill"=Some "image" && oneOf o key (List.map fst layouts)
                | "blurRadius" | "tintOpacity" ->
                    let lo,hi = if key="blurRadius" then GlassOptions.minBlur,GlassOptions.maxBlur else 0,100
                    let value = number o key -1.0
                    v.Type=JTokenType.Integer && value>=float lo && value<=float hi
                | "gradientEnd" -> (token o key).IsSome
                | "gradientAngle" -> finite o key
                | "indicator" -> v.Type=JTokenType.Null || oneOf o key ["Edge";"Bar";"Side";"Outline";"Off"]
                | "inactiveEdgeAccent" -> v.Type=JTokenType.Boolean
                // Read old exports without applying their retired font setting.
                | "font" ->
                    match text o key with
                    | Some ("system" | "monospace") -> true
                    | Some value when value.StartsWith("family:",StringComparison.Ordinal) ->
                        let name = value.Substring(7)
                        name.Length>0 && name.Length<=128 && name.Trim()=name && not (Seq.exists Char.IsControl name)
                    | _ -> false
                | "stroke" when v.Type=JTokenType.Null -> true
                | "stroke" when v.Type=JTokenType.Object -> stroke (path+".") (v :?> JObject); true
                | _ -> false)
            if text o "fill"=Some "gradient" && not (o.ContainsKey "gradientEnd") then invalid (prefix+"gradientEnd")
        let variant prefix o =
            fields o prefix (fun path key v ->
                match key with
                | "colors" when v.Type=JTokenType.Object ->
                    let colors = v :?> JObject
                    fields colors (path+".") (fun _ name _ ->
                        if name="base" then text colors name=Some "accentTints"
                        else (List.contains name TabTheme.paletteKeys || List.contains name ["activeText";"inactiveText";"accent"]) &&
                             (token colors name).IsSome)
                    true
                | "colors" -> text o key=Some "accentTints"
                | "effects" when v.Type=JTokenType.Object -> effects (path+".") (v :?> JObject); true
                | _ -> false)
        match parseRoot json with
        | Error reason -> Error reason
        | Ok root ->
            try
                fields root "" (fun path key v ->
                    match key with
                    | "light" | "dark" when v.Type=JTokenType.Object -> variant (path+".") (v :?> JObject); true
                    | "schemaVersion" -> v.Type=JTokenType.Integer && number root key 0.0=1.0
                    | "id" -> text root key |> Option.exists(fun id -> id=slug id)
                    | "name" ->
                        text root key |> Option.exists(fun name ->
                            not (String.IsNullOrWhiteSpace name) && name.Length<=100 && not (Seq.exists Char.IsControl name))
                    | "$schema" | "author" -> v.Type=JTokenType.String
                    | "category" -> oneOf root key (List.map fst categories)
                    | _ -> false)
                match read root with Some theme -> Ok theme | None -> Error "light / dark"
            with :? FormatException as error -> Error error.Message

    let private writeVariant (v:TabThemeVariant) =
        let o,colors,effects = JObject(),JObject(),JObject()
        let put (target:JObject) key (value:string) = target.[key] <- JValue(value)
        let writeColor target key value = put target key (Theme.formatColorToken value)
        match v.palette with
        | AccentTints when v.activeText.IsNone && v.inactiveText.IsNone && v.accent.IsNone -> put o "colors" "accentTints"
        | AccentTints -> put colors "base" "accentTints"
        | AccentOverrides edits ->
            put colors "base" "accentTints"
            Map.iter (writeColor colors) edits
        | PaletteSpec p ->
            for key,value in ["text",p.text; "activeBg",p.activeBg; "hoverBg",p.hoverBg
                              "inactiveBg",p.inactiveBg; "border",p.border; "flashBg",p.flashBg] do
                writeColor colors key value
        if colors.HasValues then
            for key,value in ["activeText",v.activeText; "inactiveText",v.inactiveText; "accent",v.accent] do
                Option.iter (writeColor colors key) value
            o.["colors"] <- colors
        match v.fill with
        | SolidSpec -> ()
        | MaterialSpec kind -> put effects "fill" (materials |> List.find(fun (_,v) -> v=kind) |> fst)
        | ImageSpec(image,layout) ->
            put effects "fill" "image"
            put effects "imageLayout" (layouts |> List.find(fun (_,v) -> v=layout) |> fst)
            put effects "imagePng" image.Png
            image.Side |> Option.iter(fun side -> put effects "imageSidePng" side.Png)
        | GlassSpec options ->
            put effects "fill" "glass"
            effects.["blurRadius"] <- JValue(int64 options.blurRadius)
            effects.["tintOpacity"] <- JValue(int64 options.tintOpacity)
        | GradientSpec(last,angle) ->
            put effects "fill" "gradient"
            writeColor effects "gradientEnd" last
            effects.["gradientAngle"] <- JValue(float angle)
        v.indicator |> Option.iter (put effects "indicator")
        if v.inactiveEdgeAccent then effects.["inactiveEdgeAccent"] <- JValue(true)
        v.stroke |> Option.iter(fun s ->
            let stroke = JObject()
            stroke.["activeWidth"] <- JValue(int64 s.activeWidth)
            stroke.["inactiveWidth"] <- JValue(int64 s.inactiveWidth)
            s.activeColor |> Option.iter (writeColor stroke "activeColor")
            s.inactiveColor |> Option.iter (writeColor stroke "inactiveColor")
            effects.["stroke"] <- stroke)
        if effects.HasValues then o.["effects"] <- effects
        o

    let private encode local (theme:TabThemeDefinition) =
        let root = JObject()
        root.["schemaVersion"] <- JValue(int64 theme.schemaVersion)
        if local then root.["id"] <- JValue(theme.id)
        root.["name"] <- JValue(theme.name.en)
        if local then root.["category"] <- JValue(categories |> List.find (snd >> (=) theme.category) |> fst)
        theme.author |> Option.iter(fun name -> root.["author"] <- JValue(name))
        theme.light |> Option.iter(fun v -> root.["light"] <- writeVariant v)
        theme.dark |> Option.iter(fun v -> root.["dark"] <- writeVariant v)
        root.ToString(Formatting.Indented)

    let serialize theme = encode true theme
    /// Clipboard, export and the JSON editor describe only the portable theme.
    let share theme = encode false theme
