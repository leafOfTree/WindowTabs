namespace Bemo

open System
open System.Drawing
open System.Windows.Forms


/// Colour selection is separate from geometry and from the taskbar's theme.
module Theme =


    let light : TabAppearanceInfo = {
        tabEffects=TabEffects.plain
        tabStyle=JoinedTabs; tabHeight=25; tabMaxWidth=200; tabOverlap=0
        tabTextColor=Color.FromRGB(0x1F1F1F)
        tabNormalBgColor=Color.FromRGB(0xCCCCCC)
        tabHighlightBgColor=Color.FromRGB(0xE4E4E4)
        tabActiveBgColor=Color.White
        tabBorderColor=Color.FromRGB(0xA8A8A8)
        tabFlashBgColor=Color.FromRGB(0xFFBBBB)
        tabHeightOffset=1; tabIndentFlipped=3+TabGeometry.captionButtonsReserve; tabIndentNormal=3 }

    let dark = { light with
                    tabTextColor=Color.FromRGB(0xF3F3F3)
                    tabNormalBgColor=Color.FromRGB(0x454545)
                    tabHighlightBgColor=Color.FromRGB(0x343434)
                    tabActiveBgColor=Color.FromRGB(0x202020)
                    tabBorderColor=Color.FromRGB(0x747474)
                    tabFlashBgColor=Color.FromRGB(0x772222) }

    /// Stored indices keep their colour meanings when display or allocation order changes.
    let private palette =
        [|0x5B6167;0x046FEC;0xE9033B;0x836901;0x08884D;0xDE0593;0xA539F7;0x198095
          0xB35F04;0x6F4DDE;0x5A5503;0xA40044;0x426F00;0x0B16A2;0x035E5A;0xAC3802;0x000000;0xFFFFFF|] |> Array.map Color.FromRGB
    let tabPalette (_dark:bool) = Array.copy palette
    let tabPaletteSize = palette.Length
    /// The menu lists the automatic colours first, then those only picked by hand, each round the
    /// hue circle from blue, with neutrals last.
    let tabColorOrder = [1;7;4;3;8;2;5;6;13;14;12;10;15;11;9;0;16;17]
    /// How many of `tabColorOrder` are given automatically, so the menu can set the rest apart.
    let automaticColorCount = 8
    /// Alternate distant hues so neighbouring automatic colours remain easy to distinguish. Only the
    /// first eight colours and grey: the others sit too close to them, so they stay in the menu.
    /// Most groups hold two or three windows, so blue, pink and green come first: the three furthest
    /// apart, also for red-green colour blindness.
    let tabAllocationOrder = [1;5;4;2;7;8;6;3;0]
    /// Whether a bar takes the lighter tints. Decided by the bar rather than the theme: a
    /// custom palette can put a dark bar in the light theme. 0.179 is where black and white
    /// text are equally readable.
    let darkBar (bar:Color) = TextContrast.luminance bar < 0.179

    /// Missing means inherit. A theme can explicitly switch the indicator off.
    let activeIndicator setting preferred =
        if SystemInformation.HighContrast then setting else defaultArg preferred setting
    let stackAccent surface =
        if SystemInformation.HighContrast then SystemColors.Highlight
        elif darkBar surface then Color.FromArgb(181,164,241)
        else Color.FromArgb(101,77,169)
    /// Stored tab colours can refer to a palette entry, a specific RGB or a Windows accent.
    let parseTabColor (value:string) =
        let invariant = Globalization.CultureInfo.InvariantCulture
        let mutable number = 0
        if isNull value then None
        elif value.StartsWith("palette:",StringComparison.Ordinal) &&
             Int32.TryParse(value.Substring(8),Globalization.NumberStyles.None,invariant,&number) && number<tabPaletteSize then
            Some(PaletteColor number)
        elif value.Length=7 && value.[0]='#' && Int32.TryParse(value.Substring(1),Globalization.NumberStyles.AllowHexSpecifier,invariant,&number) then
            Some(CustomColor(Color.FromRGB number))
        else SystemAccent.parse value |> Option.map AccentColor
    let formatTabColor choice =
        match choice with
        | PaletteColor index -> sprintf "palette:%d" index
        | AccentColor source -> SystemAccent.format source
        | CustomColor color -> sprintf "#%02X%02X%02X" color.R color.G color.B
    let tabColor dark choice =
        match choice with
        | PaletteColor index -> (tabPalette dark).[index]
        | AccentColor source -> SystemAccent.resolve dark source
        | CustomColor color -> color
    let colorToken dark = function
        | AccentColor source -> AccentToken source
        | choice -> FixedColor(tabColor dark choice)
    let colorChoice = function
        | AccentToken source -> AccentColor source
        | FixedColor c -> CustomColor c
    let parseColorToken (text:string) =
        if String.IsNullOrWhiteSpace text then None
        else
            match SystemAccent.parse text with
            | Some source -> Some(AccentToken source)
            | None ->
                let value = if text.StartsWith("#") then text else "#"+text
                parseTabColor value |> Option.map (colorToken false)
    let formatColorToken = colorChoice >> formatTabColor
    /// FNV-1a over the executable name, independent of runtime hash randomisation.
    let appColorIndex (exe:string) =
        let hash = exe.ToUpperInvariant() |> Seq.fold(fun hash c -> (hash ^^^ uint32 c)*16777619u) 2166136261u
        // Keep existing app colours stable. Black and white are manual choices.
        int(hash % 16u)
    let leastUsedColor indices =
        let counts = Array.zeroCreate tabPaletteSize
        for index in indices do if index>=0 && index<tabPaletteSize then counts.[index] <- counts.[index]+1
        // Exhaust the coloured choices before grey, then repeat in the same order.
        tabAllocationOrder |> List.mapi(fun rank index -> rank,index) |> List.minBy(fun (rank,index) -> counts.[index],rank) |> snd
    let blend amount (tint:Color) (background:Color) =
        let channel a b = int(Math.Round(float b + (float a-float b)*amount))
        Color.FromArgb(255,channel tint.R background.R,channel tint.G background.G,channel tint.B background.B)
    let tabTint highContrast tint = if highContrast then None else tint
    /// OKLab, where equal steps look equal: shades taken in it keep their hue and stay apart.
    module OkLab =
        let private linear (c:byte) = let v = float c/255.0 in if v<=0.04045 then v/12.92 else ((v+0.055)/1.055)**2.4
        let private encoded (v:float) = let v = max 0.0 (min 1.0 v) in if v<=0.0031308 then 12.92*v else 1.055*(v**(1.0/2.4))-0.055
        let private cbrt (v:float) = if v<0.0 then -((-v)**(1.0/3.0)) else v**(1.0/3.0)
        let ofColor (c:Color) =
            let r,g,b = linear c.R,linear c.G,linear c.B
            let l = cbrt(0.4122214708*r+0.5363325363*g+0.0514459929*b)
            let m = cbrt(0.2119034982*r+0.6806995451*g+0.1073969566*b)
            let s = cbrt(0.0883024619*r+0.2817188376*g+0.6299787005*b)
            0.2104542553*l+0.7936177850*m-0.0040720468*s,1.9779984951*l-2.4285922050*m+0.4505937099*s,0.0259040371*l+0.7827717662*m-0.8086757660*s
        let private linearOf (L:float,a:float,b:float) =
            let l = (L+0.3963377774*a+0.2158037573*b)**3.0
            let m = (L-0.1055613458*a-0.0638541728*b)**3.0
            let s = (L-0.0894841775*a-1.2914855480*b)**3.0
            4.0767416621*l-3.3077115913*m+0.2309699292*s,-1.2684380046*l+2.6097574011*m-0.3413193965*s,-0.0041960863*l-0.7034186147*m+1.7076147010*s
        /// Lightness, chroma and hue; chroma is given up where sRGB cannot show it.
        let ofLch (L:float) (chroma:float) (hue:float) =
            let rec fit chroma =
                let r,g,b = linearOf(L,chroma*cos hue,chroma*sin hue)
                if (r<0.0 || g<0.0 || b<0.0 || r>1.0 || g>1.0 || b>1.0) && chroma>0.002 then fit (chroma-0.002) else r,g,b
            let r,g,b = fit chroma
            let channel v = int(Math.Round(encoded v*255.0))
            Color.FromArgb(255,channel r,channel g,channel b)
        let distance (x:Color) (y:Color) =
            let (l1,a1,b1),(l2,a2,b2) = ofColor x,ofColor y
            sqrt((l1-l2)*(l1-l2)+(a1-a2)*(a1-a2)+(b1-b2)*(b1-b2))
    /// The text of every filled tab behind the active one: a neutral grey that reads at 4.5:1 on
    /// all their shades.
    let inactiveFillText = Color.FromRGB(0xC8C8C8)
    /// A tab behind the active one in its colour: a little darker and with less colour, so the
    /// active tab is the brightest and the rest keep their hue and stay apart.
    let tabShade (darker:float) (colourKept:float) (tint:Color) =
        let L,a,b = OkLab.ofColor tint
        OkLab.ofLch (L-darker) (sqrt(a*a+b*b)*colourKept) (atan2 b a)
    /// Dark enough that the active tab stands out in any colour. Taking colour away instead would
    /// bring the inactive shades of neighbouring hues too close together.
    let inactiveTabShade (tint:Color) =
        // Yellow and orange darkened in place turn olive and mud brown; turned a little towards red,
        // as painters shade them, they become amber and brick.
        let L,a,b = OkLab.ofColor tint
        let hue = atan2 b a
        let degrees = hue*180.0/Math.PI
        let warmTurn = if degrees>25.0 && degrees<115.0 then -16.0*sin((degrees-25.0)/90.0*Math.PI) else 0.0
        OkLab.ofLch (L-0.17) (sqrt(a*a+b*b)*0.68) (hue+warmTurn*Math.PI/180.0)
    /// A colour as a mark on a dark surface, such as a stripe: the same hue, light and soft like
    /// browser tab groups. Each colour keeps part of its depth, so navy stays apart from blue.
    let lightTabShade (tint:Color) =
        let L,a,b = OkLab.ofColor tint
        OkLab.ofLch (min 0.92 (0.78+0.8*(L-0.53))) (min (sqrt(a*a+b*b)) 0.12) (atan2 b a)
    let hoveredTabShade tint = tabShade 0.06 0.75 tint
    /// How much of each colour an inactive group keeps; the rest comes from its background.
    let dimAmount = 0.4
    /// Soften inactive groups without letting the window underneath show through: towards white
    /// on a light bar, and on a dark one towards the bar itself, so dark tabs grey out instead of
    /// sinking to black, where their colours could no longer be told apart.
    let dimColor bar color =
        let background = if darkBar bar then bar else Color.White
        blend dimAmount color background
    /// The separator is not chosen on its own: it follows the text and inactive tab colours, a
    /// quarter of the way from the inactive tab towards the text, as the presets draw it. Back on
    /// its preset's text and inactive colours, a palette takes the preset's own separator again.
    let followSeparator (preset:TabPalette option) (before:TabPalette) (after:TabPalette) =
        let same (a:Color) (b:Color) = a.ToArgb()=b.ToArgb()
        if same after.tabTextColor before.tabTextColor && same after.tabNormalBgColor before.tabNormalBgColor then after
        else
            match preset with
            | Some p when same p.tabTextColor after.tabTextColor && same p.tabNormalBgColor after.tabNormalBgColor ->
                {after with tabBorderColor=p.tabBorderColor}
            | _ -> {after with tabBorderColor=blend 0.25 after.tabTextColor after.tabNormalBgColor}

    let sameColors (a:TabAppearanceInfo) (b:TabAppearanceInfo) =
        let values (c:TabAppearanceInfo) =
            [c.tabTextColor;c.tabNormalBgColor;c.tabHighlightBgColor;c.tabActiveBgColor;c.tabBorderColor;c.tabFlashBgColor]
            |> List.map (fun color -> color.ToArgb())
        values a = values b

    let usesDark mode systemDark =
        match mode with
        | DarkTheme -> true
        | LightTheme -> false
        | SystemTheme -> systemDark
    let defaultGeometry = TabGeometry.fromAppearance light
    /// The rows under Tab layout only: the style is chosen above them, with the colours.
    let resetLayout (settings:AppearancePreferences) = {settings with geometry={defaultGeometry with style=settings.geometry.style}}
    let isDefaultLayout (geometry:TabGeometry) = {geometry with style=defaultGeometry.style}=defaultGeometry
    let lightPalette = TabPalette.fromAppearance light
    let darkPalette = TabPalette.fromAppearance dark
    let bluePalette =
        { darkPalette with
            tabTextColor=Color.FromRGB(0xE0E0E0); tabNormalBgColor=Color.FromRGB(0x4B5970)
            tabHighlightBgColor=Color.FromRGB(0x273548); tabActiveBgColor=Color.FromRGB(0x111827)
            tabBorderColor=Color.FromRGB(0x374151); tabFlashBgColor=Color.FromRGB(0x7F434A) }

    /// Upgrade only exact copies of the former presets; keep user-edited colours.
    let upgradeDarkPalette palette =
        let oldDark = { darkPalette with tabNormalBgColor=Color.FromRGB(0x202020);tabActiveBgColor=Color.FromRGB(0x454545) }
        let previousBlue = { bluePalette with tabFlashBgColor=Color.FromRGB(0x991B1B) }
        let oldBlue = { previousBlue with tabNormalBgColor=Color.FromRGB(0x111827);tabHighlightBgColor=Color.FromRGB(0x4B5970);tabActiveBgColor=Color.FromRGB(0x273548) }
        let matches candidate = sameColors (TabPalette.compose defaultGeometry palette) (TabPalette.compose defaultGeometry candidate)
        if matches oldDark then darkPalette
        elif matches oldBlue || matches previousBlue then bluePalette
        else palette

    /// Resolve the whole ramp once per appearance, outside the tab painting loop.
    let readableEffects (palette:TabPalette) (effects:TabEffects) =
        match effects.fill with
        | SolidFill | GlassFill _ | MaterialFill _ | ImageFill _ -> effects
        | GradientFill(finish,_) ->
            let ink = defaultArg effects.activeTextColor palette.tabTextColor
            match TextContrast.gradient ink palette.tabActiveBgColor finish with
            | Some colour -> {effects with gradientTextColor=Some colour}
            | None -> {effects with fill=SolidFill; gradientTextColor=None}

    let resolveWith dark highContrast custom geometry (palette:TabPalette) effects =
        if highContrast then
            let system =
                { lightPalette with
                    tabTextColor=SystemColors.WindowText
                    tabNormalBgColor=SystemColors.Window
                    tabActiveBgColor=SystemColors.Window
                    tabHighlightBgColor=SystemColors.Control
                    tabBorderColor=SystemColors.WindowText
                    tabFlashBgColor=SystemColors.Control }
            TabPalette.compose geometry system
        elif custom then TabPalette.composeWith geometry palette (readableEffects palette effects)
        else TabPalette.compose geometry (if dark then darkPalette else lightPalette)

    let resolve mode systemDark highContrast custom geometry lightColors darkColors =
        let dark = usesDark mode systemDark
        resolveWith dark highContrast custom geometry (if dark then darkColors else lightColors) TabEffects.plain

/// Main-thread writes retain window identity across group transfers; reads use immutable maps.
type WindowTabColors() =
    let mutable indices : Map<IntPtr,int> = Map.empty
    let mutable overrides : Map<IntPtr,TabColorChoice> = Map.empty
    let mutable paths : Map<IntPtr,string> = Map.empty
    member _.getOverride hwnd = overrides.TryFind hwnd
    member _.setOverride hwnd color = overrides <- match color with Some color -> overrides.Add(hwnd,color) | None -> overrides.Remove hwnd
    /// Asked once per window: finding the path opens its process.
    member _.path hwnd (load:unit -> string) =
        match paths.TryFind hwnd with
        | Some path -> path
        | None ->
            let path = load()
            paths <- paths.Add(hwnd,path)
            path
    member _.remove hwnd =
        indices <- indices.Remove hwnd
        overrides <- overrides.Remove hwnd
        paths <- paths.Remove hwnd
    /// Allocate in group order once; singleton previews do not reserve a colour.
    member this.resolve hwnd (path:string) mode (remembered:Map<string,string>) (peers:IntPtr list) =
        this.resolveIn None hwnd path mode remembered peers
    /// As `resolve`, in a group with a colour of its own: a colour chosen for the tab comes
    /// first, then the group's, then the one remembered for its app, then the automatic ones.
    member _.resolveIn (group:TabColorChoice option) hwnd (path:string) mode (remembered:Map<string,string>) (peers:IntPtr list) =
        let app = remembered |> Map.tryPick(fun key value ->
            if AppIdentity.same key path then Theme.parseTabColor value else None)
        match overrides.TryFind hwnd,group,app with
        | Some color,_,_ | _,Some color,_ | _,_,Some color -> Some color
        | _ ->
            match mode with
            | "ByWindow" ->
                if peers.Length>1 then
                    for peer in peers do
                        if not(indices.ContainsKey peer) then
                            let used = peers |> List.choose(fun peer -> indices.TryFind peer)
                            indices <- indices.Add(peer,Theme.leastUsedColor used)
                let index = indices.TryFind hwnd |> Option.defaultValue Theme.tabAllocationOrder.Head
                Some(PaletteColor index)
            | "ByApp" -> Some(PaletteColor(Theme.appColorIndex (IO.Path.GetFileName path)))
            | _ -> None
