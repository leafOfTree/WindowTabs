// Run through tests/Run-Tests.ps1 -Suites SettingsTheme (STA + Application.Run).
// Uses an isolated settings directory and off-screen windows; no real preferences are changed.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.IO
open System.Drawing
open System.Drawing.Imaging
open System.Windows.Forms
open Bemo.Json
open Bemo
open Bemo.Win32.Forms

let check value message = if not value then failwith message

let rec controls (control:Control) = seq {
    yield control
    for child in control.Controls do yield! controls child }

let settleSwitcherResize() =
    let clock = Diagnostics.Stopwatch.StartNew()
    while clock.ElapsedMilliseconds<220L do
        Application.DoEvents()
        Threading.Thread.Sleep(10)

let pairedGradients =
    ["sunrise-gradient"; "sakura-gradient"; "iris-gradient"; "lagoon-gradient"
     "lime-gradient"; "moonlight-gradient"; "sunset-gradient"; "aurora-gradient"; "celadon-gradient"]

let verifyThemeDefinitions() =
    let all = ThemeRegistry.all()
    check (all.Length=55 && (all |> List.forall ThemeRegistry.paired) &&
           (ThemeRegistry.forProfile false).Length=all.Length && (ThemeRegistry.forProfile true).Length=all.Length)
          "Every selectable built-in must have both variants"
    let lake = (ThemeRegistry.tryFind "mountain-lake").Value
    match lake.light.Value.fill,lake.dark.Value.fill with
    | ImageSpec(day,AcrossStrip),ImageSpec(night,AcrossStrip) ->
        check (day.Png<>night.Png && day.Side<>night.Side) "Mountain Lake lost its day or night artwork"
        for image in [day;night] do
            check (image.Size.Width>image.Size.Height*20 && image.Side.IsSome &&
                   image.Side.Value.Size.Width<image.Side.Value.Size.Height*8)
                  "The row panorama or the per-tab landscape has the wrong aspect ratio"
    | _ -> failwith "The mountain lake must use editable image fills"
    for id in ["underline";"minimal-outline"] do
        check (all |> List.forall (fun theme -> theme.id<>id)) ("Retired theme is still in the picker: "+id)
        check (ThemeRegistry.paired (ThemeRegistry.tryFind id).Value) ("Lost a saved preset: "+id)
    for dark in [false;true] do
        let variant = snd (ThemeRegistry.tryForProfile dark "adaptive-accent").Value
        let neutral = if dark then Theme.darkPalette else Theme.lightPalette
        let current = PaletteEditing.original dark "adaptive-accent"
        check (current={neutral with tabActiveBgColor=SystemAccent.fill dark} && TabTheme.followsAccent variant.palette)
              "Adaptive accent must use the Windows shade on the active tab only"
        for shade in [Color.Gold;Color.MidnightBlue;Color.Crimson] do
            let palette,_ = TabTheme.resolve dark Color.ForestGreen shade variant
            check (palette={neutral with tabActiveBgColor=shade}) "Adaptive accent did not track a new Windows shade"
        let editors = all |> List.filter(fun t -> t.category=EditorTheme)
        for t in editors do
            let palette,effects = (ThemeRegistry.resolveVariant dark t.id).Value
            let ink = effects.activeTextColor.Value
            let _,a,b = Theme.OkLab.ofColor ink
            check (sqrt(a*a+b*b)>0.04 && TextContrast.ratio ink palette.tabActiveBgColor>=4.5 &&
                   TextContrast.ratio ink palette.tabHighlightBgColor>=4.5)
                  ("Editor emphasis must be visible on both selected and hovered tabs for "+t.id)
            for other in editors do
                if t.id<other.id then
                    let p,e = (ThemeRegistry.resolveVariant dark other.id).Value
                    check (Theme.OkLab.distance ink e.activeTextColor.Value>0.05 ||
                           Theme.OkLab.distance palette.tabActiveBgColor p.tabActiveBgColor>0.05)
                          (sprintf "Editor selections look alike for %s and %s, dark=%b" t.id other.id dark)
    for id in ["nord";"dracula";"gruvbox";"tokyo-night";"one-dark";"high-contrast-mono"] do
        let light,_ = (ThemeRegistry.resolveVariant false id).Value
        let dark,_ = (ThemeRegistry.resolveVariant true id).Value
        check (TextContrast.luminance light.tabActiveBgColor>0.8 && TextContrast.luminance light.tabNormalBgColor>0.65 &&
               Theme.darkBar dark.tabNormalBgColor) ("Missing distinct light and dark palettes for "+id)
    for id in ["vivid-green";"vivid-orange";"vivid-sky";"vivid-red";"retro-terminal"] do
        let light,fx = (ThemeRegistry.resolveVariant false id).Value
        let dark,night = (ThemeRegistry.resolveVariant true id).Value
        check (TextContrast.luminance light.tabNormalBgColor>0.8 && TextContrast.luminance light.tabHighlightBgColor>0.65 &&
               light.tabNormalBgColor<>light.tabHighlightBgColor && Theme.darkBar dark.tabNormalBgColor)
              ("Missing distinct pale inactive and hover fills for "+id)
        if id="retro-terminal" then
            let green (ink:Color) = ink.G>ink.R && ink.G>ink.B
            check (fx.font=MonospaceFont && fx.stroke.IsSome && green fx.activeTextColor.Value &&
                   green fx.inactiveTextColor.Value && TextContrast.luminance light.tabActiveBgColor>0.7)
                  "Light Retro Terminal lost its green text, outline, pale background or monospace font"
        else
            check (not fx.inactiveEdgeAccent && not night.inactiveEdgeAccent && fx.accentColor=night.accentColor &&
                   light.tabActiveBgColor=dark.tabActiveBgColor && light.tabActiveBgColor.GetSaturation()>0.45f &&
                   fx.accentColor.IsSome)
                  ("Vivid themes should share a bright active colour without an inactive line for "+id)
    for id in pairedGradients do
        let theme = (ThemeRegistry.tryFind id).Value
        check (ThemeRegistry.paired theme && theme.category=StyledTheme && theme.light<>theme.dark)
              ("Missing gradient pair or unexpected file category: "+id)
    check (ThemeRegistry.resolveVariant true "unknown"=None) "A missing theme resolved to a built-in"
    check ((ThemeRegistry.tryFind "oCEAN").Value.id="Ocean") "Lookup lost the canonical preset key"
    let parse value = TabThemeJson.tryParse value |> Option.defaultWith(fun () -> failwith ("Could not parse "+value))
    let roundTrip definition =
        let json = TabThemeJson.serialize definition
        let read = parse json
        check (TabThemeJson.serialize read=json) ("Theme JSON lost fields for "+definition.id)
        read
    for theme in all do
        let read = roundTrip theme
        for dark in [false;true] do
            let variant = if dark then read.dark else read.light
            match variant,ThemeRegistry.resolveVariant dark theme.id with
            | Some v,Some(palette,effects) ->
                let p,e = ThemeRegistry.resolveTheme dark (read,v)
                match v.accent with
                | Some(FixedColor accent) ->
                    check (TextContrast.ratio accent p.tabActiveBgColor>=TextContrast.minimum)
                          (sprintf "A built-in indicator needs a contrast adjustment: %s, dark=%b" theme.id dark)
                | _ -> ()
                let face = if theme.id="retro-terminal" then MonospaceFont else SystemFont
                check (effects.font=face) ("Unexpected built-in tab font: "+theme.id)
                check (PaletteEditing.values p=PaletteEditing.values palette && e=effects) ("Theme changed during export: "+theme.id)
                if theme.category=ClassicTheme then check (effects=TabEffects.plain) "A classic preset acquired visual effects"
                let high = Theme.resolveWith dark true true Theme.defaultGeometry palette effects
                check (high.tabEffects=TabEffects.plain && high.tabTextColor=SystemColors.WindowText && high.tabActiveBgColor=SystemColors.Window)
                      ("High contrast kept a theme effect: "+theme.id)
            | None,None -> ()
            | _ -> failwith ("Inconsistent profile for "+theme.id)
    for invalid in ["{";"[]";"{}";"""{"light":null,"dark":"dark"}"""] do
        check (TabThemeJson.tryParse invalid=None) ("Invalid theme accepted: "+invalid)
    let legacy = parse """{"name":"My ../ Theme!","light":{"colors":{"activeBg":"bad","hoverBg":"0088aa"},
                          "effects":{"fill":"unknown","indicator":"Unknown","font":"unknown"}}}"""
    let palette,effects = TabTheme.resolve false Color.Red Color.Green legacy.light.Value
    check (legacy.schemaVersion=1 && legacy.id="My-Theme" && legacy.dark.IsNone && effects=TabEffects.plain &&
           palette.tabActiveBgColor=Theme.lightPalette.tabActiveBgColor && palette.tabHighlightBgColor=Color.FromRGB 0x0088AA)
          "A bad field affected its neighbours, the profile default, slug or version"
    let glass =
        parse """{"id":"ice","light":{"effects":{"fill":"glass"}},
                  "dark":{"effects":{"fill":"glass","blurRadius":90,"tintOpacity":-1}}}"""
        |> roundTrip
    check (glass.light.Value.fill=GlassSpec GlassOptions.defaults &&
           glass.dark.Value.fill=GlassSpec {blurRadius=GlassOptions.maxBlur;tintOpacity=0})
          "Glass defaults or tolerant range handling changed"
    let dynamicTheme =
        parse """{"schemaVersion":2,"name":"Changing","id":"changing","author":"Test","future":true,
                  "dark":{"colors":{"text":"@systemAccent","activeBg":"@adaptiveAccent","inactiveBg":"@systemAccent",
                    "hoverBg":"@adaptiveAccent","border":"@systemAccent","flashBg":"@adaptiveAccent",
                    "activeText":"@systemAccent","inactiveText":"@adaptiveAccent","accent":"@systemAccent"},
                    "effects":{"fill":"gradient","gradientEnd":"@systemAccent","gradientAngle":-480.5,
                      "stroke":{"activeWidth":19,"inactiveWidth":-2,"activeColor":"@adaptiveAccent","inactiveColor":"@systemAccent"},
                      "font":"monospace","inactiveEdgeAccent":true,"indicator":"Edge"}}}"""
        |> roundTrip
    check (dynamicTheme.schemaVersion=2 && dynamicTheme.author=Some "Test" && dynamicTheme.light.IsNone) "Theme metadata changed"
    for accent,fill in [Color.Purple,Color.Blue; Color.Red,Color.Yellow] do
        let p,e = TabTheme.resolve true accent fill dynamicTheme.dark.Value
        check ([p.tabTextColor;p.tabNormalBgColor;p.tabBorderColor] |> List.forall ((=) accent)) "Accent token was frozen"
        check ([p.tabActiveBgColor;p.tabHighlightBgColor;p.tabFlashBgColor] |> List.forall ((=) fill)) "Fill token was frozen"
        check (e.activeTextColor=Some accent && e.inactiveTextColor=Some fill && e.accentColor=Some accent &&
               e.fill=GradientFill(accent,239.5f) && e.font=SystemFont && e.indicator=Some "Edge" && e.inactiveEdgeAccent)
              "Effect tokens or angle did not survive export"
        check (e.stroke=Some {activeWidth=4;inactiveWidth=0;activeColor=Some fill;inactiveColor=Some accent})
              "Stroke tokens or width clamps failed"

let verifyThemeEditing (s:AppearancePreferences) =
    let original =
        {s with mode=SystemTheme; lightPreset=""; darkPreset=""; lightPresetDark=false; darkPresetDark=true
                presetEdits=Map.empty; useCustomColors=false
                lightPalette=Theme.lightPalette; darkPalette=Theme.darkPalette
                geometry={s.geometry with style=FolderTabs; height=39; overlap= -4}}
    let pick = PaletteEditing.chooseTheme false "Catppuccin"
    let adaptive = PaletteEditing.chooseTheme false "adaptive-accent" original
    let before = PaletteEditing.activePalette false adaptive
    let pinned = PaletteEditing.setColor false "tabActiveBgColor" (FixedColor before.tabActiveBgColor) adaptive
    let swapped = PaletteEditing.swapColors false pinned
    let after = PaletteEditing.activePalette false swapped
    let shared = ThemeDraft.current false swapped |> TabThemeJson.share |> TabThemeJson.tryParse |> Option.get
    let moved,_ = TabTheme.resolve false Color.Red Color.Gold shared.light.Value
    check (after.tabActiveBgColor=before.tabNormalBgColor && after.tabNormalBgColor=before.tabActiveBgColor &&
           moved.tabActiveBgColor.ToArgb()=before.tabNormalBgColor.ToArgb() &&
           moved.tabNormalBgColor.ToArgb()=before.tabActiveBgColor.ToArgb())
          "Swapping a fixed copy of the system colour left it attached to the wrong tab"
    let back = PaletteEditing.swapColors false swapped
    check (PaletteEditing.activePalette false back=before &&
           PaletteEditing.colorToken false "tabActiveBgColor" back=FixedColor before.tabActiveBgColor &&
           not (PaletteEditing.setColor false "tabActiveBgColor" (AccentToken AdaptiveAccent) back |> PaletteEditing.canReset false))
          "Swapping twice lost a fixed colour or left a stale edit after restoring the source"
    let windows = PaletteEditing.chooseTheme false "Accent" original
    let tintColor = (PaletteEditing.activePalette false windows).tabNormalBgColor
    let frozen = windows |> PaletteEditing.setColor false "tabNormalBgColor" (FixedColor tintColor)
                         |> ThemeDraft.current false
    let newTint,_ = TabTheme.resolve false Color.Red Color.Blue frozen.light.Value
    check (newTint.tabNormalBgColor=tintColor && newTint.tabActiveBgColor=(TabTheme.accentTints false Color.Red).tabActiveBgColor)
          "Fixing a generated tint to its current RGB changed other Windows colour links"
    let tweaked = adaptive |> PaletteEditing.edit false (fun p -> {p with tabNormalBgColor=Color.Snow})
    let draft = ThemeDraft.current false tweaked
    let imported = TabThemeJson.serialize draft |> TabThemeJson.tryParse |> Option.get
    let daylight,_ = TabTheme.resolve false Color.Purple Color.MidnightBlue imported.light.Value
    let night,_ = TabTheme.resolve true Color.Purple Color.Gold imported.dark.Value
    check (draft.id="adaptive-accent" && adaptive.darkPreset=adaptive.lightPreset &&
           daylight.tabActiveBgColor=Color.MidnightBlue && daylight.tabNormalBgColor.ToArgb()=Color.Snow.ToArgb() &&
           night.tabActiveBgColor=Color.Gold && night.tabNormalBgColor=Theme.darkPalette.tabNormalBgColor)
          "Editing or exporting Adaptive accent froze a linked shade or lost an independent edit"
    let paired = pick original
    let second = paired |> PaletteEditing.chooseTheme false "github"
    check (second.lightPreset="github" && second.darkPreset="github") "A second quick choice split the automatic pair"
    let separate = paired |> PaletteEditing.setColor true "tabActiveBgColor" (AccentToken AdaptiveAccent)
    check ((PaletteEditing.chooseTheme false "github" separate).darkPreset=paired.darkPreset)
          "A second quick choice replaced an independently linked opposite profile"
    let tint = original |> PaletteEditing.chooseTheme false "Accent"
                        |> PaletteEditing.setColor false "tabTextColor" (FixedColor Color.Navy)
                        |> PaletteEditing.setColor false "tabActiveBgColor" (AccentToken AdaptiveAccent)
    let tinted = ThemeDraft.current false tint |> TabThemeJson.share |> TabThemeJson.tryParse |> Option.get
    for primary,adjusted in [Color.Red,Color.Pink; Color.Blue,Color.Navy] do
        let p,_ = TabTheme.resolve false primary adjusted tinted.light.Value
        let expected = TabTheme.accentTints false primary
        check (p.tabTextColor.ToArgb()=Color.Navy.ToArgb() && p.tabActiveBgColor=adjusted &&
               p.tabNormalBgColor=expected.tabNormalBgColor && p.tabHighlightBgColor=expected.tabHighlightBgColor)
              "Editing and sharing a Windows tint froze unrelated slots"
    let stale = {paired with darkPalette=Theme.darkPalette}
    check (ThemePresets.profile true stale=(ThemeRegistry.resolveVariant true "catppuccin").Value)
          "An existing editor choice kept its obsolete colours after an update"
    check (paired.lightPreset="catppuccin" && paired.darkPreset="catppuccin" && paired.geometry=original.geometry &&
           paired.lightCustomPalette=original.lightCustomPalette && paired.darkCustomPalette=original.darkCustomPalette)
          "A paired choice missed the opposite profile or changed custom colours or layout"
    let both = PaletteEditing.chooseTheme true "github" {original with lightPreset="Default";lightPalette={Theme.lightPalette with tabActiveBgColor=Color.FromArgb(Color.White.ToArgb())}}
    check (both.lightPreset="github" && both.darkPreset="github") "ARGB-equivalent default was skipped when pairing from dark"
    let changed = {Theme.darkPalette with tabFlashBgColor=Color.Coral}
    for saved in [ {original with darkPalette=changed}
                   {original with darkPreset="Default";darkPalette=changed;useCustomColors=true}
                   {original with darkPreset="custom"}
                   {original with darkPreset="Ocean"}
                   {original with presetEdits=Map.ofList ["dark:Default",changed]}
                   {original with mode=LightTheme} ] do
        let selected = pick saved
        check (selected.darkPreset=saved.darkPreset && selected.darkPalette=saved.darkPalette && selected.presetEdits=saved.presetEdits)
              "Pairing overwrote an independent profile"
    let nord = PaletteEditing.chooseTheme false "nord" original
    check (nord.lightPreset="nord" && not nord.lightPresetDark && nord.darkPreset="nord" && nord.darkPresetDark &&
           ThemePresets.profile false nord=(ThemeRegistry.resolveVariant false "nord").Value &&
           ThemePresets.profile true nord=(ThemeRegistry.resolveVariant true "nord").Value)
          "A paired Nord selection failed to follow the interface mode"
    let cross = PaletteEditing.chooseVariant false true "github" original
    check (cross.lightPresetDark && cross.darkPreset="" && cross.darkPalette=original.darkPalette &&
           PaletteEditing.chooseVariant false false "unknown" cross=cross) "An explicit cross-mode choice auto-paired or accepted a missing theme"
    let distinct = PaletteEditing.chooseVariant true false "github" cross
    let recolor = PaletteEditing.edit false (fun p -> {p with tabActiveBgColor=Color.Orchid})
    let editedDark = recolor distinct
    check (editedDark.presetEdits.ContainsKey("dark:github") && not (editedDark.presetEdits.ContainsKey("light:github")) &&
           editedDark.darkPalette=distinct.darkPalette && PaletteEditing.canReset false editedDark &&
           PaletteEditing.resetColors false editedDark=distinct) "A quick edit or reset used the interface mode instead of the selected variant"
    let shared = cross |> PaletteEditing.chooseTheme true "github" |> recolor
    check (shared.darkPalette=shared.lightPalette && shared.darkPalette.tabActiveBgColor=Color.Orchid &&
           ThemePresets.profile false shared=ThemePresets.profile true shared) "Two explicit selections of one variant disagreed about its edit"
    let custom = distinct |> PaletteEditing.chooseCustomVariant false true |> recolor
    check (custom.lightPreset=ThemePresets.customKey && custom.lightPresetDark &&
           custom.darkCustomPalette.tabActiveBgColor=Color.Orchid && custom.lightCustomPalette=original.lightCustomPalette &&
           custom.darkPalette=distinct.darkPalette) "A custom edit changed the other version or replaced a different theme"
    let effects s = ThemePresets.profile false s |> snd
    let editText text = PaletteEditing.edit false (fun p -> {p with tabTextColor=text})
    let hot = PaletteEditing.edit false (fun p -> {p with tabHighlightBgColor=Color.Pink}) paired
    check (effects hot=effects paired) "A background edit erased state text colours"
    let edited = editText Color.Navy hot
    let again = edited |> PaletteEditing.chooseTheme false "github" |> pick
    let ink = effects again
    check (ink.activeTextColor=Some Color.Navy && ink.inactiveTextColor=Some Color.Navy &&
           again.lightPalette.tabHighlightBgColor=Color.Pink && again.darkPalette=paired.darkPalette)
          "Reselecting a theme lost manual overrides"
    let reverted = editText paired.lightPalette.tabTextColor again
    let reset = PaletteEditing.resetColors false edited
    check (effects reverted=effects paired && effects reset=effects paired && reset.lightPalette=paired.lightPalette &&
           not (PaletteEditing.canReset false reset)) "Revert or reset failed to restore theme colours"
    let raw = {TabEffects.plain with fill=GradientFill(Color.White,90.f);activeTextColor=Some Color.White}
    let fallback = Theme.resolveWith true false true original.geometry {Theme.darkPalette with tabActiveBgColor=Color.Black} raw
    check (fallback.tabEffects.fill=SolidFill) "An unreadable black-to-white gradient was kept"
    check (TextContrast.gradient Color.White Color.Red (Color.FromRGB 0x009000)=None)
          "The darker middle of an opposing-channel gradient was ignored"

let verifyThemeRendering() =
    use font = TabMetrics.fontWith MonospaceFont 26 FontStyle.Regular
    use fallback = FontFamily.GenericMonospace
    check (List.contains font.Name ["Cascadia Mono";"Consolas";fallback.Name]) "A fixed-width tab font fell back to a proportional face"
    let appearance dark id =
        let palette,effects = ThemeRegistry.resolveVariant dark id |> Option.get
        Theme.resolveWith dark false true Theme.defaultGeometry palette effects
    let tab a : TabSprite<int> =
        { id=1; isTop=true; appearance=a; size=Sz(180,32); dock=TabDockTop; direction=TabUp; onlyIcon=true
          displayInfo={ tint=None; colorStyle="Stripe"; bgColor=None; numberBadge=None; activeIndicator="Off"; closeButton="Never"
                        selected=false; stack=None; pinnedStack=false
                        text=""; textFont=font; textBrush=SystemBrushes.MenuText; icon=SystemIcons.Application
                        tagDots=[]; splitOwner=IntPtr.Zero; splitTrail=None; isPinned=false }
          hover=None; captured=None; showLeftSeparator=false; omitLeftStroke=false; omitRightStroke=false
          roundLeft=false; roundRight=false }
    let render (t:TabSprite<int>) = (t :> ISprite).image.bitmap
    let same (a:Color) (b:Color) = a.ToArgb()=b.ToArgb()
    let withInfo (t:TabSprite<int>) change = {t with displayInfo=change t.displayInfo}
    let indicator t style = withInfo t (fun info -> {info with activeIndicator=style})
    let fill t = withInfo t (fun info -> {info with tint=Some Color.Navy; colorStyle="Fill"})
    let stripe t = withInfo t (fun info -> {info with tint=Some Color.Crimson; colorStyle="Stripe"})
    if not SystemInformation.HighContrast then
        for dark in [false;true] do
            for theme,_ in ThemeRegistry.forProfile dark do
                let a = appearance dark theme.id
                let active = tab a
                let back = {active with isTop=false}
                for state in [active;back;{back with hover=Some TabBackground}] do
                    use plain = render (indicator state "Off")
                    use outlined = render (indicator state "Outline")
                    let changed x y = not (same (plain.GetPixel(x,y)) (outlined.GetPixel(x,y)))
                    let added = state.isTop && a.tabEffects.indicator.IsNone && not (a.tabEffects.stroke |> Option.exists(fun s -> s.activeWidth>0))
                    check (not (changed 90 16) && changed 90 0=added && changed 90 31=added &&
                           changed 0 16=added && changed 179 16=added)
                          (sprintf "Outline changed the wrong surface for %s dark=%b active=%b hover=%A" theme.id dark state.isTop state.hover)
                    if state.isTop && a.tabEffects.indicator.IsNone then
                        check (TextContrast.ratio (outlined.GetPixel(90,0)) (outlined.GetPixel(90,10))>1.15)
                              ("Invisible active outline for "+theme.id)
                    if theme.id="retro-terminal" || theme.id="high-contrast-mono" then
                        let stroke = a.tabEffects.stroke.Value
                        let width,ink =
                            if state.isTop then Dpi.scale stroke.activeWidth,stroke.activeColor.Value
                            else Dpi.scale stroke.inactiveWidth,stroke.inactiveColor.Value
                        for style in ["Theme";"Side";"Edge";"Bar";"Outline";"Off"] do
                            use frame = render (indicator state style)
                            check (same (frame.GetPixel(90,width-1)) ink && same (frame.GetPixel(90,width)) state.fillColor &&
                                   same (frame.GetPixel(0,16)) ink && same (frame.GetPixel(179,16)) ink && same (frame.GetPixel(90,31)) ink)
                                  (sprintf "%s changed %s's frame, dark=%b active=%b hover=%A" style theme.id dark state.isTop state.hover)
                            if state.isTop && style="Side" then
                                check (not (same (frame.GetPixel(width+Dpi.scale 2,16)) state.fillColor))
                                      ("The theme frame hid the side bar for "+theme.id)
                let flash = withInfo back (fun info -> {info with bgColor=Some a.tabFlashBgColor})
                // An icon-only photo samples its centre. The palette underneath
                // is not the colour the user sees there.
                let background (state:TabSprite<int>) =
                    match a.tabEffects.fill with
                    | ImageFill _ ->
                        use image = render state
                        image.GetPixel(state.size.width/2,state.size.height/2)
                    | _ -> state.fillColor
                for state in [active;back;{back with hover=Some TabBackground};{back with captured=Some TabBackground};flash;fill active;fill back] do
                    check (TextContrast.ratio state.textColor (background state)>=TextContrast.minimum)
                          ("Unreadable tab state for "+theme.id)
                let title (state:TabSprite<int>) ink =
                    match a.tabEffects.fill with
                    | ImageFill _ ->
                        let named = {state with onlyIcon=false;displayInfo={state.displayInfo with text="Mountain Lake"}}
                        same named.textColor ink
                    | _ -> same state.textColor (TextContrast.readable ink state.fillColor)
                let expected = defaultArg a.tabEffects.activeTextColor a.tabTextColor
                check (title active expected) ("Active text ignored for "+theme.id)
                a.tabEffects.inactiveTextColor |> Option.iter(fun ink ->
                    check (title back ink) ("Inactive text ignored for "+theme.id))
                if theme.id="retro-terminal" then check (a.tabEffects.font=MonospaceFont) "Terminal font missing"
        for dark in [false;true] do
            let motifs =
                TabTheme.materials |> List.choose(function Decorative kind,key,_ -> Some(kind,key) | _ -> None)
            check (motifs.Length=11) "Missing decorative tab materials"
            for kind,key in motifs do
                let a = appearance dark key
                check (a.tabEffects.fill=MaterialFill(Decorative kind,Point.Empty)) ("Wrong motif for "+key)
                for dock,dir in [TabDockTop,TabUp; TabDockTop,TabDown; TabDockBottom,TabDown; TabDockLeft,TabUp; TabDockRight,TabUp] do
                    let side = dock=TabDockLeft || dock=TabDockRight
                    let styles = if side then [FloatingTabs] else [JoinedTabs;FolderTabs;FloatingTabs]
                    for shape,(w,h) in List.allPairs styles [180,32;32,22] do
                        let t = {tab a.scaled with dock=dock; direction=dir; size=Sz(Dpi.scale w,Dpi.scale h)}
                        let t = {t with appearance={t.appearance with tabStyle=shape;tabHeight=t.size.height}}
                        for state in [t;{t with isTop=false}] do
                            use image = render state
                            let centre = image.GetPixel(image.Width/2,image.Height/2)
                            check (centre.A=255uy && TextContrast.ratio state.textColor centre>=TextContrast.minimum)
                                  (sprintf "Unreadable %s at %A %A, dark=%b, active=%b: %A" key dock shape dark state.isTop centre)
                            let decorated =
                                [0..image.Height-1] |> List.exists(fun y ->
                                    let c = image.GetPixel(image.Width/2,y)
                                    c.A>200uy && not (same c state.fillColor))
                            check decorated (sprintf "Missing %s decoration at %A" key dock)
                            if kind=TabMotif.Cassette && not side then
                                let stripes =
                                    [for y in 0..image.Height-1 do
                                         let c = image.GetPixel(image.Width/2,y)
                                         if int c.R-int c.B>120 then yield y,int c.G]
                                check (stripes.Length>=3 && fst stripes.Head>image.Height/2 &&
                                       snd stripes.Head > snd (List.last stripes))
                                      (sprintf "Cassette bands were missing or inverted on %A %A %A" dock dir shape)
                            if side && w=180 && state.isTop then
                                // Sample the unlabelled surface just before the icon and close target.
                                let clearAt distance y =
                                    let x = Dpi.scale distance
                                    let middle = image.GetPixel(image.Width/2,y)
                                    same (image.GetPixel(x,y)) middle && same (image.GetPixel(image.Width-1-x,y)) middle
                                match kind with
                                | TabMotif.Pixel | TabMotif.Cassette ->
                                    check ([Dpi.scale 11..Dpi.scale 21] |> List.forall (clearAt 9))
                                          (sprintf "The %s side band crowded the controls at %A" key dock)
                                | TabMotif.Ink ->
                                    check ([Dpi.scale 6..Dpi.scale 10] |> List.forall (clearAt 11))
                                          (sprintf "The ink seal crowded the controls at %A" dock)
                                | _ -> ()
                        let custom = fill t
                        use plain = render custom
                        check (same (plain.GetPixel(plain.Width/2,plain.Height/2)) custom.fillColor)
                              ("A motif overrode a custom fill for "+key)
            let card = tab (appearance dark "magic-cards")
            use resting = render card
            let rim (image:Bitmap) = [for y in 0..image.Height-1 -> image.GetPixel(image.Width/2,y)]
            check (rim resting |> List.exists(fun c -> c.A>180uy && int c.B-int c.R>60 && c.G>160uy))
                  "Magic cards lost the cyan selection"
            for part in [TabBackground;TabIcon] do
                for active in [true;false] do
                    let target = {card with isTop=active;hover=Some part}
                    use hovered = render target
                    use pressed = render {target with captured=Some part}
                    check (rim hovered=rim pressed) "Pressing a Magic tab flashed a different frame"
            // Compare the paper before the caption is printed over the watermark.
            let surface height active dock onlyIcon text close pinned =
                let side = dock=TabDockLeft || dock=TabDockRight
                let style = if side then FloatingTabs else FolderTabs
                let a = {card.appearance.scaled with tabHeight=Dpi.scale height; tabStyle=style}
                let t = {card with onlyIcon=onlyIcon; size=Sz(Dpi.scale 180,a.tabHeight)
                                   appearance=a; dock=dock; isTop=active
                                   displayInfo={card.displayInfo with text=text;closeButton=close;isPinned=pinned}}
                let image = new Bitmap(t.size.width,t.size.height)
                use g = Graphics.FromImage(image)
                t.drawSurface g
                image
            let long = String.replicate 50 "W"
            let savedDpi = Dpi.value()
            try
                for dpi in [96;120;144] do
                    Dpi.set dpi
                    for dock,height in [TabDockTop,22;TabDockBottom,23;TabDockTop,25;TabDockLeft,32;TabDockRight,32] do
                        for active in [true;false] do
                            use short = surface height active dock false "A" "Active" false
                            use full = surface height active dock false long "Active" false
                            use plain = surface height active dock true "" "Active" false
                            use pinned = surface height active dock false long "Never" true
                            use free = surface height active dock false long "Never" false
                            let mutable shifted = false
                            let gems = ResizeArray<Color>()
                            for x in 0..short.Width-1 do
                                for y in 0..short.Height-1 do
                                    let c = full.GetPixel(x,y)
                                    check (same c (short.GetPixel(x,y))) "A changing title moved the Magic watermark"
                                    check (same c (pinned.GetPixel(x,y))) "Magic gems overlapped the pin"
                                    if not (same (free.GetPixel(x,y)) (plain.GetPixel(x,y))) then
                                        shifted <- true
                                        let distance = free.Width-x
                                        check (distance>=Dpi.scale 9 && distance<=Dpi.scale 31)
                                              "Magic gems did not use the free space when Close was hidden"
                                    if not (same c (plain.GetPixel(x,y))) then
                                        gems.Add(c)
                                        let distance = short.Width-x
                                        check (distance>=Dpi.scale 27 && distance<=Dpi.scale 49)
                                              "The Magic watermark moved away from the right or overlapped Close"
                                        check (TextContrast.ratio card.textColor c>=TextContrast.minimum)
                                              "A Magic gem made an overlapping title unreadable"
                            if gems.Count>0 then
                                let vivid channel = gems |> Seq.exists(fun c -> channel c>=85)
                                check (vivid (fun c -> int c.R-int c.G) && vivid (fun c -> int c.G-int c.R) &&
                                       vivid (fun c -> int c.B-int c.R))
                                      "The active Magic gems faded into the paper"
                            check ((gems.Count>0)=(active && height>22) && shifted=(gems.Count>0))
                                  (sprintf "Wrong Magic gems at %A, %d px, %d DPI, active=%b" dock height dpi active)
            finally Dpi.set savedDpi
            let compact color =
                use source = new Bitmap(32,32)
                do
                    use g = Graphics.FromImage(source)
                    g.Clear(color)
                use icon = GroupIconFile.fromBitmap source
                render {card with isTop=false; size=Sz(Dpi.scale 148,Dpi.scale 20)
                                  appearance={card.appearance.scaled with tabHeight=Dpi.scale 20}
                                  displayInfo={card.displayInfo with icon=icon}}
            use red = compact Color.Red
            use blue = compact Color.Blue
            let mid = red.Height/2
            check ([0..Dpi.scale 7] |> List.exists(fun x ->
                        let r,b = red.GetPixel(x,mid),blue.GetPixel(x,mid)
                        int r.R-int r.B>40 && int b.B-int b.R>40))
                  "A compact Magic card lost the application icon's frame colour"
        for dark in [false;true] do
            let a = appearance dark "sketch"
            check (a.tabEffects.fill=MaterialFill(Sketch,Point.Empty)) "Sketch lost its ink"
            let saved = Dpi.value()
            try
                for dpi in [96;144;192] do
                    Dpi.set dpi
                    for direction in [TabUp;TabDown] do
                        let t = {tab a.scaled with direction=direction; size=Sz(Dpi.scale 180,Dpi.scale 30)}
                        use active = render t
                        use idle = render {t with isTop=false}
                        use again = render {t with isTop=false}
                        let pixel (image:Bitmap) x y =
                            image.GetPixel(x,if direction=TabUp then image.Height-y-1 else y)
                        let xs = [Dpi.scale 15..Dpi.scale 165]
                        let blue (c:Color) = int c.B-int c.R>100
                        check (xs |> List.forall(fun x -> [0..Dpi.scale 6] |> List.exists(fun y -> blue (pixel active x y))))
                              "Sketch lost the blue pencil mark on the attached edge"
                        let row = xs |> List.map(fun x -> pixel idle x (Dpi.scale 1))
                        check (row |> List.exists(fun c -> TextContrast.ratio c a.tabNormalBgColor>1.5))
                              "Sketch lost the diagonal hatching"
                        check (xs |> List.forall(fun x ->
                            same (pixel idle x (Dpi.scale 1)) (pixel again x (Dpi.scale 1)) &&
                            same (pixel idle x (Dpi.scale 15)) a.tabNormalBgColor))
                              "Sketch moved on repaint or drew ink behind the title"
                        for dock in [TabDockLeft;TabDockRight] do
                            let column =
                                { t with dock=dock; size=Sz(Dpi.scale 180,Dpi.scale 32)
                                         appearance={t.appearance with tabStyle=FloatingTabs;tabHeight=Dpi.scale 32} }
                            use front = render column
                            use back = render {column with isTop=false}
                            let nearLeft = (dock=TabDockRight) = (direction=TabUp)
                            let side near x = if near=nearLeft then x else front.Width-1-x
                            let marked near y =
                                [Dpi.scale 6..Dpi.scale 10] |> List.exists(fun x -> blue (front.GetPixel(side near x,y)))
                            check (marked true (Dpi.scale 16) && not (marked false (Dpi.scale 16)) && not (marked true (Dpi.scale 5)))
                                  "Sketch's side pencil mark should face the window and stop before the corners"
                            let hatches near =
                                [for y in Dpi.scale 7..Dpi.scale 25 ->
                                    TextContrast.ratio (back.GetPixel(side near (Dpi.scale 8),y)) a.tabNormalBgColor]
                            let count near =
                                hatches near |> List.pairwise |> List.filter(fun (a,b) -> a<1.25 && b>=1.25) |> List.length
                            check (count true=4 && count false=0)
                                  (sprintf "Expected four Sketch hatches on the attached side at %d DPI, %A %A" dpi dock direction)
            finally Dpi.set saved
        for id in ["sunset-gradient";"aurora-gradient"] do
            let a = appearance true id
            let changed =
                Theme.resolveWith true false true Theme.defaultGeometry (TabPalette.fromAppearance a)
                    {a.tabEffects with activeTextColor=Some Color.White}
                |> tab
            let hover = {changed with isTop=false;hover=Some TabBackground}
            check (not (same changed.textColor Color.White) && same hover.textColor Color.White)
                  "A gradient correction changed the user's text on a solid hover background"
        for dark in [false;true] do
            for id,kind in ["brushed-metal",BrushedMetal; "wood-grain",WoodGrain; "black-gold",BrushedMetal
                            "carbon-fiber",CarbonFiber; "holographic-foil",HolographicFoil
                            "blueprint",Blueprint; "filmstrip",Filmstrip] do
                let a = appearance dark id
                check (a.tabEffects.fill=MaterialFill(kind,Point.Empty)) ("Wrong texture for "+id)
                for shape in [JoinedTabs;FolderTabs;FloatingTabs] do
                    let t = tab {a with tabStyle=shape}
                    let back = {t with isTop=false}
                    for state in [t;back;{back with hover=Some TabBackground}] do
                        use image = render state
                        use again = render state
                        use marked = render (stripe state)
                        let ink = state.textColor
                        let levels = Collections.Generic.HashSet<int>()
                        for x in 18..162 do
                            for y in 9..22 do
                                let pixel = image.GetPixel(x,y)
                                levels.Add(pixel.ToArgb()) |> ignore
                                check (pixel.A=255uy && TextContrast.ratio ink pixel>=TextContrast.minimum)
                                      ("Unreadable or translucent grain for "+id)
                                check (same pixel (again.GetPixel(x,y)) && same pixel (marked.GetPixel(x,y)))
                                      ("Repainting or applying a stripe moved the grain for "+id)
                        let minimum = match kind with Blueprint -> 3 | CarbonFiber -> 6 | _ -> 12
                        check (levels.Count>=minimum) (sprintf "Missing texture %s on %A, got %d colours" id shape levels.Count)
                    for state in [fill t;withInfo t (fun info -> {info with bgColor=Some Color.Orange})] do
                        use image = render state
                        check ([18..162] |> List.forall(fun x -> same (image.GetPixel(x,16)) state.fillColor))
                              "A material showed through an alert or a custom fill"
                let saved = Dpi.value()
                try
                    for dpi in [96;120;144;192] do
                        Dpi.set dpi
                        match kind with
                        | Sketch | Decorative _ -> failwith "A framed theme was included in the grain tests"
                        | HolographicFoil | Filmstrip ->
                            // Reflections and sprockets fit the individual tab.
                            for w,h in [32,22; 93,25; 210,36] do
                                use image = render {tab a with size=Sz(Dpi.scale w,Dpi.scale h)}
                                if kind=Filmstrip then
                                    let inset = min (Dpi.scale 2) (image.Height/16)
                                    let slots y = [for x in 4..image.Width-5 -> int (image.GetPixel(x,y)).G]
                                    let threshold = List.min (slots (image.Height/2))-12
                                    for y in [inset;image.Height-1-inset] do
                                        let row = slots y
                                        check (List.min row<threshold && List.max row>threshold)
                                              (sprintf "Missing film holes at %d DPI on row %d" dpi y)
                                else
                                    let row = [for x in 3..image.Width-4 -> image.GetPixel(x,image.Height/2)]
                                    check ((row |> List.exists(fun c -> c.B>c.R)) && (row |> List.exists(fun c -> c.R>c.B)))
                                          (sprintf "Foil lost its colour shift on a %d px tab" w)
                        | BrushedMetal | WoodGrain | CarbonFiber | Blueprint ->
                            use whole = render {tab a with size=Sz(Dpi.scale 220,Dpi.scale 32)}
                            let dx = Dpi.scale 56
                            use part = render {tab (TabMaterials.offset dx 0 a) with size=Sz(Dpi.scale 132,Dpi.scale 32)}
                            let y = Dpi.scale 16
                            // Stay clear of the blueprint arcs at the right edge.
                            for x in Dpi.scale 14..Dpi.scale 80 do
                                check (same (whole.GetPixel(dx+x,y)) (part.GetPixel(x,y)))
                                      "The texture restarted at a seam"
                            if kind=Blueprint then
                                // Check where the antialiased arcs cross the grid on hover.
                                let hover = {tab a with isTop=false;hover=Some TabBackground;size=Sz(Dpi.scale 180,Dpi.scale 32)}
                                use bitmap = render hover
                                let ink = hover.textColor
                                for x in Dpi.scale 134..Dpi.scale 174 do
                                    for y in Dpi.scale 6..Dpi.scale 26 do
                                        let pixel = bitmap.GetPixel(x,y)
                                        if pixel.A<>255uy || TextContrast.ratio ink pixel<TextContrast.minimum then
                                            failwithf "Unreadable blueprint at %d DPI (%d,%d), ink %A over %A" dpi x y ink pixel
                finally Dpi.set saved
        for dark,id in List.allPairs [false;true] pairedGradients do
            let a = appearance dark id
            let active = tab a
            match a.tabEffects.fill with
            | SolidFill | GlassFill _ | MaterialFill _ | ImageFill _ -> failwith ("Unexpected gradient fallback: "+id)
            | GradientFill(last,_) ->
                for i in 0..1000 do
                    let background = Theme.blend (float i/1000.0) last a.tabActiveBgColor
                    check (TextContrast.ratio active.textColor background>=TextContrast.minimum) ("Gradient text became unreadable: "+id)
            for style in [JoinedTabs;FolderTabs;FloatingTabs] do
                let t = {active with appearance={a with tabStyle=style}}
                use image = render t
                let point i = if id="celadon-gradient" then 90,8+i*16/132 else 24+i,16
                let sample (bitmap:Bitmap) i = let x,y = point i in bitmap.GetPixel(x,y)
                check (not (same (sample image 0) (sample image 132))) (sprintf "%s missing on %A" id style)
                for i in 0..132 do
                    check (TextContrast.ratio t.textColor (sample image i)>=TextContrast.minimum) (sprintf "%s gradient pixel %d fails contrast" id i)
                use marked = render (stripe t)
                check (not (same (sample marked 0) (sample marked 132))) "Stripe suppressed a gradient"
                for other in [fill t; {t with isTop=false}; withInfo t (fun info -> {info with bgColor=Some Color.Orange})] do
                    use flat = render other
                    check (same (flat.GetPixel(24,16)) other.fillColor && same (flat.GetPixel(156,16)) other.fillColor)
                          "A gradient leaked into a filled, inactive or attention tab"
            let caption = UnifiedBar.matchCaption Color.Teal a
            check (caption.tabEffects.fill=SolidFill && caption.tabEffects.gradientTextColor.IsNone &&
                   caption.tabEffects.activeTextColor.IsNone && caption.tabEffects.inactiveTextColor.IsNone)
                  "Caption sampling retained a colour effect"
        let saved = Dpi.value()
        try
            for dpi in [96;144;192] do
                Dpi.set dpi
                for dark in [false;true] do
                    let outline = (appearance dark "high-contrast-mono").scaled
                    check (outline.tabEffects.stroke.Value.activeWidth=2 && outline.tabEffects.stroke.Value.inactiveWidth=1)
                          "Scaling the layout scaled stroke widths twice"
                    for top in [false;true] do
                        let t = {tab outline with isTop=top}
                        use image = render t
                        let expected =
                            if top then Color.FromRGB(if dark then 0xFFD400 else 0x0057D8)
                            elif dark then Color.White else Color.Black
                        let width = Dpi.scale (if top then 2 else 1)
                        check (same (image.GetPixel(90,width-1)) expected && same (image.GetPixel(90,width)) t.fillColor)
                              (sprintf "Wrong theme stroke at %d DPI, active=%b, dark=%b" dpi top dark)
                        let sample = {tab (appearance dark "github").scaled with isTop=top}
                        use marked = render (indicator sample "Outline")
                        check ((not (same (marked.GetPixel(90,width-1)) sample.fillColor))=top &&
                               same (marked.GetPixel(90,width)) sample.fillColor)
                              (sprintf "Wrong global outline at %d DPI, active=%b, dark=%b" dpi top dark)
                        for style,dock in [FolderTabs,TabDockTop;FloatingTabs,TabDockBottom;JoinedTabs,TabDockLeft;JoinedTabs,TabDockRight] do
                            let t = {sample with appearance={sample.appearance with tabStyle=style};dock=dock}
                            use plain = render (indicator t "Off")
                            use framed = render (indicator t "Outline")
                            let changed = [0..15] |> List.exists(fun y -> not (same (plain.GetPixel(90,y)) (framed.GetPixel(90,y))))
                            check (changed=top) (sprintf "Wrong active outline for %A %A at %d DPI, active=%b" style dock dpi top)
                for dock,direction in [TabDockTop,TabUp;TabDockBottom,TabDown;TabDockLeft,TabUp;TabDockRight,TabUp] do
                    let facing (image:Bitmap) =
                        match dock with
                        | TabDockTop -> image.GetPixel(90,31)
                        | TabDockBottom -> image.GetPixel(90,0)
                        | TabDockLeft -> image.GetPixel(179,16)
                        | TabDockRight -> image.GetPixel(0,16)
                    let underline = {tab (appearance true "underline") with dock=dock;direction=direction}
                    let custom = {tab (appearance true "retro-terminal") with dock=dock;direction=direction}
                    let effects = custom.appearance.tabEffects
                    let frame = {effects.stroke.Value with activeColor=Some Color.Orange; inactiveWidth=0}
                    let custom = {custom with appearance={custom.appearance with tabEffects={effects with stroke=Some frame}}}
                    use edge = render (indicator custom "Edge")
                    check (same (facing edge) Color.Orange) (sprintf "A long bar covered a custom stroke at %A, %d DPI" dock dpi)
                    use inactive = render (indicator {custom with isTop=false} "Outline")
                    check (same (facing inactive) custom.appearance.tabNormalBgColor) "A disabled inactive frame reappeared"
                    let vivid = {tab (appearance true "vivid-green") with dock=dock;direction=direction;isTop=false}
                    let lightVivid = {vivid with appearance=appearance false "vivid-green"}
                    let accent = {vivid with appearance={vivid.appearance with tabEffects={vivid.appearance.tabEffects with inactiveEdgeAccent=true}}}
                    for t in [underline;indicator underline "Outline";indicator {vivid with isTop=true} "Edge";accent;indicator accent "Outline"] do
                        use image = render t
                        let expected = TextContrast.readable t.appearance.tabEffects.accentColor.Value t.fillColor
                        check (same (facing image) expected) (sprintf "Missing window-facing edge on %A at %d DPI" dock dpi)
                        use both = render (stripe t)
                        check (same (facing both) expected) "A colour stripe covered a theme indicator"
                    let disabled = {underline with appearance={underline.appearance with tabEffects={underline.appearance.tabEffects with indicator=Some "Off"}}}
                    for t in [indicator disabled "Edge"; vivid; lightVivid; fill accent; tab Theme.dark] do
                        use image = render t
                        check (same (facing image) t.fillColor) "A theme drew an unwanted indicator"
        finally Dpi.set saved

let checkMagicColors() =
    let colors (bands:(int*Color) list) =
        use image = new Bitmap(100,20)
        do
            use g = Graphics.FromImage(image)
            let mutable x = 0
            for width,color in bands do
                use brush = new SolidBrush(color)
                g.FillRectangle(brush,x,0,width,image.Height)
                x <- x+width
        MagicCardLayout.frameColors image
    let blue,orange = colors [60,Color.DodgerBlue;40,Color.OrangeRed]
    check (blue.B>blue.R && orange.R>orange.B) "A prominent secondary icon colour was discarded"
    let pink,red = Color.FromArgb(229,26,48),Color.FromArgb(229,48,26)
    let first,second = colors [68,Color.RoyalBlue;10,pink;10,red;12,Color.LimeGreen]
    check (first.B>first.R && second.R>second.B) "A warm accent split across 0 degrees was lost"
    for bands in [[92,Color.Blue;8,Color.Orange];[52,pink;48,red];[60,Color.White;32,Color.Red;8,Color.Navy];[100,Color.Gray]] do
        let primary,accent = colors bands
        check (primary=accent) "A minor accent or a nearby hue triggered a two-colour Magic frame"

let checkMagicSampling() =
    // Full and partial paints must sample the same pixels even with a fractional
    // translation, a tilted edge and a translucent card over an opaque neighbour.
    let format = PixelFormat.Format32bppPArgb
    use face = new Bitmap(80,104,format)
    do
        use g = Graphics.FromImage(face)
        use shade = new SolidBrush(Color.FromArgb(140,250,160,45))
        g.FillRectangle(shade,2,2,76,100)
        for i in 14..4..65 do g.DrawLine(Pens.White,i,8,i,92)
    use full = new Bitmap(140,142,format)
    use partial = new Bitmap(full.Width,full.Height,format)
    use reference = new Bitmap(full.Width,full.Height,format)
    let strip = Rectangle(46,20,49,84)
    let paint (image:Bitmap) (clip:Rectangle) original =
        use g = Graphics.FromImage(image)
        g.Clear(Color.White)
        g.SetClip(clip)
        g.TranslateTransform(36.25f,28.75f)
        g.RotateTransform(-5.5f)
        g.InterpolationMode <- Drawing2D.InterpolationMode.Bilinear
        let size = Size(65,84)
        if original then g.DrawImage(face,Rectangle(Point.Empty,size))
        else CardRaster.Draw(image,g,face,size,clip)
    let bounds = Rectangle(Point.Empty,full.Size)
    paint full bounds false
    paint partial strip false
    paint reference bounds true
    for y in 0..2..full.Height-1 do
        for x in 0..2..full.Width-1 do
            let actual,expected = full.GetPixel(x,y),reference.GetPixel(x,y)
            let clipped = if strip.Contains(x,y) then actual else Color.White
            check (partial.GetPixel(x,y).ToArgb()=clipped.ToArgb()) "A clipped Magic repaint changed its sampling or leaked outside the strip"
            let close a b = abs(int a-int b)<=4
            check (actual.A=255uy && close actual.R expected.R && close actual.G expected.G && close actual.B expected.B)
                  "The bilinear Magic card changed opacity or blurred fine lines"
    use window = new Form(BackColor=Color.FromArgb(19,21,23))
    let cards = TaskSwitchIconView(List2([TaskWindowItem(window.Handle,None)]),magic=true)
    let view = cards :> ITaskSwitchView
    try
        use pattern = new Bitmap(Dpi.scale 320,Dpi.scale 380,format)
        do
            use g = Graphics.FromImage(pattern)
            g.Clear(window.BackColor)
        MagicPreviewCache.save window.Handle (MagicPreviewCache.identity window.Handle) pattern
        view.show()
        Threading.Thread.Sleep(100)
        Application.DoEvents()
        use frame = cards.Render()
        for offset in -60..5..60 do
            let pixel = frame.GetPixel(frame.Width/2+Dpi.scale offset,frame.Height/2)
            check (pixel.ToArgb()=window.BackColor.ToArgb()) "A moving highlight swept across the Magic preview"
    finally
        view.hide()
        MagicPreviewCache.forget window.Handle

let checkMagicPointer (windows:Form list) (items:List2<TaskWindowItem>) =
    let delta x y = Point(Dpi.scale x,Dpi.scale y)
    check (not(MagicCardLayout.isDrag (delta 2 -1)) && MagicCardLayout.isDrag (delta 10 0))
          "Magic click tolerance no longer distinguishes a drag"
    check (not(MagicCardLayout.playReady false (delta 200 0)) &&
           not(MagicCardLayout.playReady false (delta 0 -55)) &&
           MagicCardLayout.playReady false (delta 0 -70) &&
           MagicCardLayout.playReady true (delta 0 -55) &&
           not(MagicCardLayout.playReady true (delta 0 -40)))
          "The Magic drag should arm only upwards and allow a steady grip near the boundary"
    let sendAt (host:Control) (point:Point) message x y =
        let at = IntPtr(((point.Y+Dpi.scale y) <<< 16) ||| ((point.X+Dpi.scale x) &&& 0xffff))
        let button = if message=WindowMessages.WM_LBUTTONUP then IntPtr.Zero else IntPtr(1)
        WinUserApi.SendMessage(host.Handle,message,button,at) |> ignore
    let run altFirst play gesture =
        let cards = TaskSwitchIconView(items,magic=true)
        let view = cards :> ITaskSwitchView
        let targets = ResizeArray<IntPtr>()
        let action = TaskSwitchAction(items,"Magic",view=view,activate=targets.Add)
        let mutable ended = 0
        action.ended.Add(fun () -> ended <- ended+1)
        try
            let send = sendAt view.inputControl (cards.CardIconCenter 1)
            send WindowMessages.WM_LBUTTONDOWN 0 0
            if altFirst then
                action.releaseAlt()
                check (ended=0 && targets.Count=0) "Alt-up played a card before the mouse was released"
                action.switchPrev()
                check (view.inputControl.Capture && action.selectedHwnd=windows.[1].Handle)
                      "Tab took over a held Magic card after Alt-up"
                use queue = new SwitchInputQueue()
                let keys = SwitchShortcutKeys(action,(fun () -> "123"),queue)
                keys.Replay(int Keys.Enter)
                check (ended=0 && targets.Count=0) "Enter played a Magic card while the mouse was still held"
            gesture (send WindowMessages.WM_MOUSEMOVE) (send WindowMessages.WM_LBUTTONUP) view.inputControl
            if not altFirst && not play then action.releaseAlt()
            check (ended=1 && List.ofSeq targets=(if play then [windows.[1].Handle] else []))
                  "The Magic drag activated the wrong window or committed a cancelled drop"
        finally action.switchEnd(true)
    run false true (fun _ up _ -> up 1 0)
    run true true (fun move up _ -> move 160 -20; move 120 -90; up 120 -160)
    run false false (fun move up _ -> move 0 -90; move 0 -20; up 0 -2)
    run true false (fun move up _ -> move 130 0; up 130 0)
    run true false (fun move _ (host:Control) -> move 0 -80; host.Capture <- false)

    // Search owns the keyboard after Alt-up. Pump the queued deactivation check
    // while the card is still held, before mouse-up can hide the problem.
    let cards = TaskSwitchIconView(items,magic=true,search=ignore)
    let view = cards :> ITaskSwitchView
    let targets = ResizeArray<IntPtr>()
    let action = TaskSwitchAction(items,"Magic",view=view,activate=targets.Add,search=(fun () _ -> []))
    try
        action.enterSearch()
        action.releaseAlt()
        Application.DoEvents()
        let host = view.inputControl
        let editor = controls host |> Seq.pick(function :? TextBox as input -> Some input | _ -> None)
        check editor.Focused "Magic search did not take focus after Alt-up"
        let pickUp() =
            let send = sendAt host (cards.CardIconCenter 1)
            send WindowMessages.WM_LBUTTONDOWN 0 0
            send WindowMessages.WM_MOUSEMOVE 0 -80
            Application.DoEvents()
            check (host.Visible && host.Capture && editor.Focused && targets.Count=0)
                  "Picking up a Magic card dismissed search or stole its focus"
            send
        let flags = Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public
        let altTab() = action.GetType().GetMethod("resumeBrowse",flags).Invoke(action,[|box true|]) |> ignore
        let first = pickUp()
        // Model the editor waiting for the original window to finish its Alt chord.
        let pending = host.GetType().BaseType.GetField("pendingFocus",flags)
        pending.SetValue(host,Some(editor :> Control))
        action.releaseAlt()
        first WindowMessages.WM_MOUSEMOVE 0 -20
        first WindowMessages.WM_LBUTTONUP 0 0
        settleSwitcherResize()
        check (isNull(pending.GetValue host) && editor.Focused && not host.Capture && targets.Count=0)
              "Returning a Magic card after Alt-up left search waiting for focus"
        altTab()
        let cancelled = pickUp()
        cancelled WindowMessages.WM_MOUSEMOVE 0 -15
        cancelled WindowMessages.WM_LBUTTONUP 0 0
        action.releaseAlt()
        Application.DoEvents()
        check (editor.Focused && targets.Count=0) "Alt-up committed a search choice after a cancelled drag"
        let second = pickUp()
        action.moveArrow Keys.Right |> ignore
        altTab()
        action.releaseAlt()
        Application.DoEvents()
        check (host.Capture && editor.Focused && action.selectedHwnd=windows.[1].Handle && targets.Count=0)
              "Arrow or Alt+Tab replaced the dragged search result before mouse-up"
        second WindowMessages.WM_LBUTTONUP 0 -80
        check (List.ofSeq targets=[windows.[1].Handle]) "A second drag from search did not play exactly once"
    finally action.switchEnd(true)

let main() =
    Application.EnableVisualStyles()
    let originalDirectory = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","theme-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true, saveDelay=0)
        let api = settings :> ISettings
        verifyThemeDefinitions()
        verifyThemeEditing api.appearance
        verifyThemeRendering()
        check (not (api.getValue("showIconsOnly") :?> bool)) "Missing icon-only setting did not preserve title visibility"
        api.setValue("showIconsOnly", box true)
        settings.Flush() |> ignore
        settings.clearCaches()
        check (api.getValue("showIconsOnly") :?> bool) "Icon-only default did not survive settings reload"
        api.setValue("showIconsOnly", box false)
        settings.Flush() |> ignore
        settings.clearCaches()
        check (not (api.getValue("showIconsOnly") :?> bool)) "Disabling icon-only default did not persist"
        let rule = {id="roundtrip";enabled=true;processPath = @"C:\Editor.exe";title="";alternatives=[];matchType= -1;field=AppOnly;groupId="project";groupName="Project"}
        api.setValue("autoGroupingPaths",box(Set2(List2([rule.processPath;@"C:\Other.exe"]))))
        api.setValue("appGroupingRules",box [rule])
        settings.Flush() |> ignore
        settings.clearCaches()
        check (api.getValue("appGroupingRules") :?> AppGroupingRule list=[rule]) "Grouping rules did not survive settings reload"
        let automatic = api.getValue("autoGroupingPaths") :?> Set2<string>
        check (automatic.contains rule.processPath && automatic.contains @"C:\Other.exe") "An all-windows rule erased the saved auto-group preference"
        let titled = {rule with field=WindowTitle;title="Atlas";matchType=3}
        api.setValue("appGroupingRules",box [titled])
        settings.Flush() |> ignore
        settings.clearCaches()
        let fallback = api.getValue("autoGroupingPaths") :?> Set2<string>
        check (fallback.contains rule.processPath && not (AppGroupingRules.hasEnabled settings.settings.appGroupingRules rule.processPath))
              "Narrowing an all-windows rule did not restore the app's auto-group preference"
        api.setValue("hideInactiveTabs",box true)
        settings.clearCaches()
        check (api.getValue("appGroupingRules") :?> AppGroupingRule list=[titled]) "Updating a preference erased grouping rules"
        do
            use first = new Form()
            use second = new Form()
            use third = new Form()
            let entries = [first;second;third] |> List.map(fun window -> TabSearch.create window.Handle "Scope probe" "Scope probe" "app")
            let group = [first.Handle;second.Handle]
            check (api.getValue("tabSearchScope") :?> string="Group") "Missing search scope changed the existing group default"
            let choose = TabSearchForm(entries,group,settings=api)
            choose.SwitchScope()
            choose.Close()
            settings.Flush() |> ignore
            settings.clearCaches()
            let globalSearch = TabSearchForm(entries,group,settings=api)
            check (globalSearch.Scope=AllTabs && globalSearch.Results=entries) "Global search scope did not survive settings reload"
            globalSearch.SwitchScope()
            globalSearch.Close()
            let fallback = TabSearchForm(entries,[],settings=api)
            check (fallback.Scope=AllTabs) "A remembered group scope hid all windows when there was no group"
            fallback.Close()
            check (api.getValue("tabSearchScope") :?> string="Group") "Automatic fallback overwrote the chosen search scope"
            let groupSearch = TabSearchForm(entries,group,settings=api)
            check (groupSearch.Scope=GroupTabs) "Group search scope was not remembered"
            groupSearch.Close()
            api.setValue("tabSearchScope",box "invalid")
            check (api.getValue("tabSearchScope") :?> string="Group") "Invalid search scope was not normalized"
        check (api.getValue("tabPosition") :?> string="Horizontal" && api.getValue("tabColumnWidth") :?> int=220)
              "Legacy settings no longer default to horizontal tabs and logical width"
        check (api.getValue("tabBarMode")=box "Standard") "Missing tab bar mode should preserve the standard bar"
        check (api.getValue("tabStacking")=box "Off") "Stacking should be opt-in"
        api.setValue("tabStacking",box "Accordion")
        api.setValue("tabBarMode",box "Unified")
        api.setValue("tabPosition",box "Right")
        api.setValue("tabColumnWidth",box 280)
        settings.Flush() |> ignore
        settings.clearCaches()
        check (api.getValue("tabPosition") :?> string="Right" && api.getValue("tabColumnWidth") :?> int=280)
              "Tab position and width did not survive settings reload"
        check (api.getValue("tabBarMode")=box "Unified") "Tab bar mode did not survive reload"
        check (api.getValue("tabStacking")=box "Accordion") "Stacking did not survive reload"
        api.setValue("tabStacking",box "Unknown")
        check (api.getValue("tabStacking")=box "Off") "Invalid stacking did not reset"
        api.setValue("tabBarMode",box "Unknown")
        check (api.getValue("tabBarMode")=box "Standard") "Invalid bar mode was not normalized"
        api.setValue("tabPosition",box "Unknown")
        api.setValue("tabColumnWidth",box 9999)
        check (api.getValue("tabPosition") :?> string="Horizontal" && api.getValue("tabColumnWidth") :?> int=420)
              "Invalid tab defaults were not normalized"
        api.setValue("tabColumnWidth",box -1)
        check (api.getValue("tabColumnWidth") :?> int=fst SettingsCatalog.columnWidthRange) "Tab default width fell below its minimum"
        api.setValue("tabColumnWidth",box 220)
        for appearance in [Theme.light;Theme.dark] do
            let bar = appearance.tabNormalBgColor
            let dark = Theme.darkBar bar
            let softened = Theme.dimColor bar bar
            check (if dark then softened.ToArgb()=bar.ToArgb() else TextContrast.luminance softened>TextContrast.luminance bar)
                  "Inactive group bars faded towards the wrong colour for their theme"
            check (softened.A=255uy) "Inactive group background became transparent"
            for color in Theme.tabPalette dark do
                let faded = Theme.dimColor bar color
                if not dark then
                    check (TextContrast.luminance faded>=TextContrast.luminance color) "Light-theme tab colours became darker when dimmed"
                else
                    // Measured as seen: a blend in sRGB can step a deep colour's luminance a hair past the bar's.
                    check (Theme.OkLab.distance faded bar<=Theme.OkLab.distance color bar) "Dark-theme tab colours moved away from the bar when dimmed"
            // Filled tabs behind the active one, in an active and in a dimmed group: on a dark bar
            // these sank towards black, until neighbouring colours read as the same near-black.
            use font = new Font("Segoe UI",9.0f)
            let palette = Theme.tabPalette dark
            let count = 6
            let info index : TabDisplayInfo =
                { tint=Some palette.[Theme.tabAllocationOrder.[index]]; colorStyle="Fill"; selected=false; stack=None; pinnedStack=false; numberBadge=None; bgColor=None
                  text="Tab"; icon=SystemIcons.Application; textFont=font; textBrush=SystemBrushes.MenuText; tagDots=[]; splitOwner=System.IntPtr.Zero; splitTrail=None; isPinned=false; activeIndicator="Off"; closeButton="ActiveAndHover" }
            let ids = [0..count-1]
            let strip : TabStripSprite<int> = {
                tabs=Map2(List2(ids |> List.map(fun i -> i,info i))); lorder=List2(ids); zorder=List2(ids); size=Sz(900,27)
                slide=None; direction=TabUp; alignment=TabLeft; onlyIcons=false; transparent=true; held=None; expandedRow=None; columnReveal=None; position=None; rowSlide=None; showAddButton=false; reserveAddButton=false; buttonScreen=None; windowRight=None; visibleSpan=None; centerShift=0.0; blocked=[]; dock=TabDockTop; scrollOffset=0; scrollExpansion=0.0f
                appearance=appearance; hover=None; captured=None }
            let fills = strip.tabSprites.list |> List.filter(fun (_,sprite) -> not sprite.isTop) |> List.map(fun (_,sprite) -> sprite.fillColor)
            let spread (colors:Color list) =
                colors |> List.pairwise |> List.map(fun (a:Color,b:Color) ->
                    sqrt(float((int a.R-int b.R)*(int a.R-int b.R)+(int a.G-int b.G)*(int a.G-int b.G)+(int a.B-int b.B)*(int a.B-int b.B)))) |> List.min
            let normal,dimmed = spread fills,spread (fills |> List.map(Theme.dimColor bar))
            check (normal>=30.0 && dimmed>=12.0)
                  (sprintf "Filled tabs in a %s theme are hard to tell apart: neighbours differ by %.0f, or %.0f in a dimmed group" (if dark then "dark" else "light") normal dimmed)
            let sample = strip.tabSprites.list |> List.map snd |> List.find(fun t -> t.isTop)
            for tint in palette do
                let tab = {sample with displayInfo={sample.displayInfo with tint=Some tint}}
                for state in [tab; {tab with isTop=false}; {tab with isTop=false;hover=Some TabBackground}] do
                    check (TextContrast.ratio state.textColor state.fillColor>=TextContrast.minimum)
                          (sprintf "Unreadable text on %A" tint)
        // Automatically assigned colours take white text in either theme,
        // and any two stay apart, the quieter shades behind the active tab too.
        let palette = Theme.tabPalette false
        check (Theme.tabPalette true=palette) "The themes use different tab palettes"
        let automatic = Theme.tabAllocationOrder |> List.map(fun i -> palette.[i]) |> List.toArray
        for color in automatic do
            for shade in [color;Theme.hoveredTabShade color;Theme.inactiveTabShade color] do
                check (TextContrast.ratio Color.White shade>=TextContrast.minimum)
                      (sprintf "White text is hard to read on tab colour %A" shade)
        let closest (colors:Color[]) =
            [for i in 0..colors.Length-1 do for j in i+1..colors.Length-1 -> Theme.OkLab.distance colors.[i] colors.[j]] |> List.min
        check (closest palette>=0.08) (sprintf "Two tab colours are hard to tell apart (%.3f)" (closest palette))
        let inactive = palette |> Array.map Theme.inactiveTabShade
        // Shaded in place yellow turned olive; behind the active tab it leans towards amber.
        let hue (c:Color) = let _,a,b = Theme.OkLab.ofColor c in atan2 b a
        check (hue inactive.[3]<hue palette.[3]-0.15 && abs(hue inactive.[1]-hue palette.[1])<0.01) "Inactive yellow did not turn towards amber, or a cool colour changed hue"
        // One grey for the text of every tab behind, readable on all their shades.
        check (automatic |> Array.map Theme.inactiveTabShade |> Array.forall(fun shade -> TextContrast.ratio Theme.inactiveFillText shade>=TextContrast.minimum)) "The inactive tab text grey is hard to read on a tab colour"
        check (closest inactive>=0.05) (sprintf "Two inactive tab colours are hard to tell apart (%.3f)" (closest inactive))
        // Nor may one sink into the dark bar behind it.
        check (inactive |> Array.forall(fun shade -> Theme.OkLab.distance shade Theme.dark.tabNormalBgColor>=0.02)) "An inactive tab colour disappears into the dark bar"
        let classics = ThemeRegistry.all() |> List.filter(fun theme -> theme.category=ClassicTheme) |> List.toArray
        let presetNames = classics |> Array.map(fun theme -> theme.name.en)
        check (presetNames=[|"Default";"Windows (all tabs)";"Windows (active tab)";"Blue";"Teal";"Green";"Sand";"Amber";"Rose";"Purple";"Slate"|])
              "Theme presets do not use colour names in the shared colour order"
        // A preset named after a tab colour is a quiet version of the same hue: Rose sat 14° off.
        let hueDegrees (c:Color) = let _,a,b = Theme.OkLab.ofColor c in atan2 b a*180.0/Math.PI
        let tabNames = Strings.Settings.tabColorNames |> Array.map(fun name -> name.en)
        for index,name in Array.indexed presetNames do
            match Array.tryFindIndex ((=) name) tabNames with
            | Some colour ->
                let gap = abs(hueDegrees (PaletteEditing.original true classics.[index].id).tabNormalBgColor-hueDegrees (Theme.tabPalette true).[colour])
                check (min gap (360.0-gap)<10.0) (sprintf "The %s theme is %.0f° from the %s tab colour" name (min gap (360.0-gap)) name)
            | None -> ()
        for key,name in ["Ocean","Blue";"Forest","Green";"Slate","Slate";"Plum","Purple"] do
            check ((ThemeRegistry.tryFind key).Value.name.en=name) "Renaming a preset changed its stored identity"
        if not SystemInformation.HighContrast then
            // A preset's dot keeps its hue with more colour than the muted tab, where only
            // brightened the dark ones came out grey-white; a grey preset stays grey.
            for dark in [true;false] do
                for theme in classics do
                    let palette = PaletteEditing.original dark theme.id
                    let color = palette.tabNormalBgColor
                    let preview = ThemePresets.previewColor dark color
                    if dark then check (max preview.R (max preview.G preview.B)>=174uy) "Dark preset preview is too dim to distinguish"
                    let _,a,b = Theme.OkLab.ofColor color
                    let _,pa,pb = Theme.OkLab.ofColor preview
                    let chroma,shown = sqrt(a*a+b*b),sqrt(pa*pa+pb*pb)
                    if chroma<0.01 then check (shown<0.01) (sprintf "A grey preset's dot took on a colour: %A" preview)
                    else
                        let gap = abs(hueDegrees color-hueDegrees preview)
                        check (min gap (360.0-gap)<6.0 && shown>=min 0.06 (chroma*2.0))
                              (sprintf "The dot of %A is %A: %.0f° off its hue, chroma %.3f from %.3f" color preview (min gap (360.0-gap)) shown chroma)
        let optionalKeys = ["combineIconsInTaskbar";"replaceAltTab";"groupWindowsInSwitcher";"translucentWheel";"enableNumberLeader";"enableHoverActivate";"tabHoverPreview";"pauseInFullScreen";"recordResources"]
        let checkMinimalDefaults() =
            for key in optionalKeys do check (api.getValue(key)=box false) (sprintf "%s must be opt-in" key)
            check (api.getValue("autoHideMode")=box "Maximized") "Auto-hide lost its existing maximized-window default"
            check (api.getValue("autoHideStyle")=box "Strip" && api.getValue("singleTabMode")=box "Follow") "Hidden tab defaults changed"
            check (api.hotKey("newTab").def(SettingsCatalog.shortcutDefault "newTab")=0x064E) "New tab must retain Ctrl+Alt+N by default"
            check (api.getValue("showTabsOnSwitch")=box true) "Switching must show auto-hidden tabs by default"
            check (api.hotKey("searchTabs").def(SettingsCatalog.shortcutDefault "searchTabs")=0x0654) "Search must use Ctrl+Alt+T rather than common launcher shortcuts"
            for key in ["enableCtrlNumberHotKey";"enableShiftScroll";"enableCtrlScroll";"enableMiddleClickClose"] do
                check (api.getValue(key)=box true) (sprintf "%s lost its existing default" key)
        checkMinimalDefaults()
        check (api.getValue("runAtStartup")=box true) "Fresh installs lost their existing startup default"
        check (api.getValue("hideInactiveTabs")=box true) "Fresh installs lost their existing inactive-group default"
        check (api.getValue("keepInactiveOffScreen")=box false) "Off-screen placement should be opt-in"
        check (api.getValue("enableTabbingByDefault")=box true) "Fresh installs lost the core tabbing feature"
        let defaults = api.root.DeepClone() :?> JObject
        api.setValue("showTabsOnSwitch",box false)
        settings.clearCaches()
        check (api.getValue("showTabsOnSwitch")=box false) "Explicitly disabling switch expansion did not persist"
        for key in optionalKeys do api.setValue(key,box true)
        settings.clearCaches()
        for key in optionalKeys do check (api.getValue(key)=box true) (sprintf "%s lost its explicit enabled value" key)
        api.root <- SettingsCatalog.resetRoot api.root false false
        settings.clearCaches()
        checkMinimalDefaults()
        api.root <- JObject(JProperty("version","test"))
        settings.clearCaches()
        checkMinimalDefaults()
        api.root <- JObject(JProperty("hideSingleTab",true))
        settings.clearCaches()
        check (api.getValue("singleTabMode")=box "Full") "The old single-tab switch lost its fully hidden mode"
        api.setValue("singleTabMode",box "Strip")
        api.setValue("autoHideStyle",box "Full")
        settings.clearCaches()
        check (api.getValue("singleTabMode")=box "Strip" && api.getValue("autoHideStyle")=box "Full" && api.root.getBool("hideSingleTab").IsNone) "Hide styles did not persist independently"
        api.root <- defaults
        settings.clearCaches()
        api.setValue("autoHideMode",box "Always")
        settings.clearCaches()
        check (api.getValue("autoHideMode")=box "Always" && settings.settings.autoHideMode="Always") "Auto-hide mode was not persisted"
        api.setValue("autoHideMode",box "Sometimes")
        check (api.getValue("autoHideMode")=box "Maximized") "Unknown auto-hide mode was not normalized"
        // The two toggles it replaced are migrated, with minimal mode winning.
        for autoHide,minimal,expected in [true,true,"Always";false,true,"Always";true,false,"Maximized";false,false,"Never"] do
            let json = api.root
            json.Remove("autoHideMode") |> ignore
            json.Remove("showTabsOnSwitch") |> ignore
            json.setBool("autoHide",autoHide)
            json.setBool("minimalMode",minimal)
            api.root <- json
            settings.clearCaches()
            check (settings.settings.autoHideMode=expected) (sprintf "Legacy autoHide=%b minimalMode=%b did not migrate to %s" autoHide minimal expected)
            check (settings.settings.showTabsOnSwitch=not minimal) "Legacy minimal mode changed whether switching shows tabs"
        api.setValue("autoHideMode",box "Maximized")
        check (api.root.getBool("minimalMode").IsNone && api.root.getBool("autoHide").IsNone) "Legacy auto-hide keys were kept after saving"
        // The chosen preset and its edited colours are saved and read back.
        do
            let key = "light:"+ThemePresets.accentKey
            let edited = {PaletteEditing.original false ThemePresets.accentKey with tabTextColor=Color.FromArgb(0x12,0x34,0x56)}
            api.updateAppearance(fun s -> {s with lightPreset=ThemePresets.accentKey;presetEdits=s.presetEdits.Add(key,edited)})
            settings.clearCaches()
            let reloaded = settings.settings.appearance
            check (reloaded.lightPreset=ThemePresets.accentKey && reloaded.darkPreset=""
                   && reloaded.presetEdits.[key].tabTextColor.ToArgb()=edited.tabTextColor.ToArgb()) "Preset choice or edits were not saved"
            api.updateAppearance(fun s -> {s with lightPreset="";presetEdits=Map.empty})
        // The Windows accent preset is worked out afresh each time the tabs read it, so they follow
        // Windows when its accent changes; once edited it keeps its colours, as any preset does.
        do
            let key = ThemePresets.accentKey
            check (classics.[1].id=key) "The Windows accent preset is not listed after Default"
            let live = PaletteEditing.original false key
            let stale = {live with tabNormalBgColor=Color.FromArgb(1,2,3)}
            let chosen = {settings.settings.appearance with useCustomColors=true;lightPreset=ThemePresets.accentKey;lightPalette=stale;presetEdits=Map.empty}
            check ((fst (ThemePresets.profile false chosen)).tabNormalBgColor=live.tabNormalBgColor && (PaletteEditing.activePalette false chosen).tabNormalBgColor=live.tabNormalBgColor)
                  "The Windows accent preset kept colours from before the accent changed"
            let edited = {chosen with presetEdits=Map.ofList ["light:"+ThemePresets.accentKey,stale]}
            check (fst (ThemePresets.profile false edited)=stale) "An edited Windows accent preset saved without its tints did not keep its colours"
            // Swapped, it still follows the accent: the swap made on an older accent's tints comes
            // out as the swap of the current accent's, its picked colours kept.
            let swap (p:TabPalette) = {p with tabActiveBgColor=p.tabNormalBgColor;tabNormalBgColor=p.tabActiveBgColor}
            let swapped = PaletteEditing.edit false swap chosen
            check (swapped.presetEdits.ContainsKey(ThemePresets.accentBaseKey false)) "A swap of the Windows accent preset was saved without the tints it was made on"
            let old = ThemePresets.accentTints false (Color.FromArgb(0x88,0x44,0xCC))
            let picked = Color.FromArgb(0x12,0x34,0x56)
            let madeOnOld = {(Theme.followSeparator (Some old) old (swap old)) with tabHighlightBgColor=picked}
            let earlier = {chosen with presetEdits=Map.ofList ["light:"+ThemePresets.accentKey,madeOnOld; ThemePresets.accentBaseKey false,old]}
            let expected = {(Theme.followSeparator (Some live) live (swap live)) with tabHighlightBgColor=picked}
            let shown = PaletteEditing.activePalette false earlier
            check (PaletteEditing.values shown=PaletteEditing.values expected) (sprintf "A swapped Windows accent preset did not follow the accent: %A, not %A" shown expected)
            check (PaletteEditing.values (PaletteEditing.presetPalette false earlier key)=PaletteEditing.values expected) "The Windows accent preset's dot kept the colours of an earlier accent"
            check ((PaletteEditing.withoutEdit false key earlier.presetEdits).IsEmpty) "Resetting the Windows accent preset left its tints behind"
            // Tints of the accent: the tabs behind in its hue, the front one paler.
            let _,a,b = Theme.OkLab.ofColor (SystemAccent.chosen())
            if sqrt(a*a+b*b)>0.03 then
                let gap = abs(hueDegrees live.tabNormalBgColor-hueDegrees (SystemAccent.chosen()))
                check (min gap (360.0-gap)<15.0) (sprintf "The Windows accent preset is %.0f° from the accent" (min gap (360.0-gap)))
            let lightness (c:Color) = let l,_,_ = Theme.OkLab.ofColor c in l
            check (lightness live.tabActiveBgColor>lightness live.tabNormalBgColor) "The Windows accent preset's front tab is not paler than the rest"
        // The old paid version's license key and activation ticket go on the next save.
        do
            let json = api.root
            json.setString("licenseKey","OLD-KEY")
            json.setString("ticket","OLD-TICKET")
            api.root <- json
            settings.clearCaches()
            api.setValue("autoHideMode",box "Always")
            api.setValue("autoHideMode",box "Maximized")
            check (api.root.getString("licenseKey").IsNone && api.root.getString("ticket").IsNone) "Old license key or ticket kept after saving"
        check (settings.settings.appearance.mode=SystemTheme) "New installs must follow system"
        check (not settings.settings.appearance.useCustomColors) "Default colours misclassified as custom"
        check (Theme.sameColors settings.defaultTabAppearance Theme.light) "KnownColor/ARGB comparison failed"
        for palette in [Theme.darkPalette;Theme.bluePalette] do
            check (palette.tabActiveBgColor.GetBrightness()<palette.tabHighlightBgColor.GetBrightness() &&
                   palette.tabHighlightBgColor.GetBrightness()<palette.tabNormalBgColor.GetBrightness()) "Dark states should become lighter from active to hovered to inactive"
        let oldDark = {Theme.darkPalette with tabNormalBgColor=Color.FromArgb(0x20,0x20,0x20);tabActiveBgColor=Color.FromArgb(0x45,0x45,0x45)}
        let previousBlue = {Theme.bluePalette with tabFlashBgColor=Color.FromArgb(0x99,0x1B,0x1B)}
        let oldBlue = {previousBlue with tabNormalBgColor=Color.FromArgb(0x11,0x18,0x27);tabHighlightBgColor=Color.FromArgb(0x4B,0x59,0x70);tabActiveBgColor=Color.FromArgb(0x27,0x35,0x48)}
        check ((Theme.upgradeDarkPalette previousBlue).tabFlashBgColor=Color.FromArgb(0x7F,0x43,0x4A)) "Ocean kept its old alert red"
        let customFlash = {previousBlue with tabFlashBgColor=Color.Coral}
        check (Theme.upgradeDarkPalette customFlash=customFlash) "Ocean replaced a custom attention colour"
        check (Theme.upgradeDarkPalette oldDark=Theme.darkPalette && Theme.upgradeDarkPalette oldBlue=Theme.bluePalette) "Old preset migration failed"
        let userPalette = {oldDark with tabTextColor=Color.Coral}
        check (Theme.upgradeDarkPalette userPalette=userPalette) "Preset migration replaced user colours"
        let geometry = {Theme.light with tabHeight=37;tabMaxWidth=281;tabOverlap= -7;tabIndentNormal=11}
        let custom = {Theme.light with tabActiveBgColor=Color.Purple}
        for mode,systemDark,expected in ["system",true,Theme.dark;"system",false,Theme.light;"light",true,Theme.light;"dark",false,Theme.dark] do
            let appearance = Theme.resolve (ThemeMode.parse mode) systemDark false false (TabGeometry.fromAppearance geometry) (TabPalette.fromAppearance custom) (TabPalette.fromAppearance custom)
            check (Theme.sameColors appearance expected) "Wrong standard palette"
            check (appearance.tabHeight=37 && appearance.tabMaxWidth=281 && appearance.tabOverlap= -7 && appearance.tabIndentNormal=11) "Theme changed tab geometry"
        let beforeReset = {api.appearance with geometry=TabGeometry.fromAppearance geometry; lightPalette={api.appearance.lightPalette with tabActiveBgColor=Color.Purple}}
        let reset = Theme.resetLayout beforeReset
        check (reset.geometry=Theme.defaultGeometry) "Reset did not restore all geometry fields"
        // Reset tab layout restores the rows under it; the style, chosen above with the colours, stays.
        let floating = {beforeReset with geometry={beforeReset.geometry with style=FloatingTabs}}
        check ((Theme.resetLayout floating).geometry={Theme.defaultGeometry with style=FloatingTabs}) "Reset tab layout also reset the tab style"
        check (Theme.isDefaultLayout {Theme.defaultGeometry with style=FloatingTabs}) "A tab style alone offered a layout reset"
        check (reset.lightPalette=beforeReset.lightPalette && reset.darkPalette=beforeReset.darkPalette && reset.legacyPalette=beforeReset.legacyPalette) "Reset changed palette fields"
        check (TabGeometry.fromAppearance custom = TabGeometry.fromAppearance Theme.light) "Palette-only changes affect geometry notifications"
        let placement appearance y =
            let geometry = TabGeometry.fromAppearance appearance
            { windowBounds=Rect(Pt(100,y),Sz(900,600)); monitorBounds=List2([Rect(Pt(0,0),Sz(1920,1080))])
              decoratorHeight=geometry.height; decoratorHeightOffset=geometry.heightOffset
              decoratorIndentNormal=appearance.tabIndentNormal; decoratorIndentFlipped=appearance.tabIndentFlipped } : WindowDecorator
        let normal = placement geometry 200
        check (normal.bounds.y=200-37+geometry.tabHeightOffset && normal.bounds.x=111 && normal.bounds.height=37) "Normal placement ignores geometry"
        let maximized = placement (TabPalette.compose (TabGeometry.fromAppearance geometry) (TabPalette.fromAppearance geometry)) 0
        check (maximized.shouldShowInside && maximized.bounds.x=100+11 && maximized.bounds.height=37) "Inside placement ignores the shared side margin"
        check (maximized.bounds.right=100+900-11-TabGeometry.captionButtonsReserve) "Inside placement does not clear the caption buttons"
        for dock in [TabDockLeft;TabDockRight] do
            let side = normal.sidePlacement(dock,80)
            check (not side.showInside && side.bounds.width=80 && side.bounds.height=600) "Vertical tabs failed to use available outside space"
            check ((if dock=TabDockLeft then side.bounds.right=normal.windowBounds.left+Dpi.scale 1
                    else side.bounds.left=normal.windowBounds.right-Dpi.scale 1)) "Vertical tabs do not cover the selected window edge"
            let edge = { normal with windowBounds=Rect(Pt(0,0),Sz(1920,1080)) }
            let overlay = edge.sidePlacement(dock,220)
            check (overlay.showInside && edge.windowBounds.completlyContains overlay.bounds) "Maximized vertical tabs escaped the window"
            check (overlay.bounds.top>=Dpi.scale 32) "Vertical overlay covers title-bar controls"
        let originalDpi = Dpi.value()
        try
            for dpi in [96;120;144;192] do
                Dpi.set dpi
                let appearance = (TabPalette.compose (TabGeometry.fromAppearance geometry) (TabPalette.fromAppearance geometry)).scaled
                let inside = placement appearance 0
                check (inside.bounds.right <= inside.windowBounds.right-Dpi.scale (3*46)) "Tabs cover the minimize button at this DPI"
                let outside = placement appearance 200
                check (outside.bounds.right=outside.windowBounds.right-appearance.tabIndentNormal) "Caption button reserve reduced tabs above the window"
        finally Dpi.set originalDpi
        let legacyJson = JObject.Parse("""{"tabAppearance":{"tabActiveBgColor":"123456","tabHeight":31},"unrelated":"keep"}""")
        api.root <- legacyJson
        check settings.settings.appearance.useCustomColors "Legacy custom colours lost"
        check (settings.settings.appearance.lightPalette.tabActiveBgColor.ToArgb()=Color.FromArgb(0x12,0x34,0x56).ToArgb()) "Legacy light palette overwritten"
        check (settings.settings.appearance.darkPalette=Theme.darkPalette) "Legacy light colours leaked into the dark theme"
        let samePalette a b = Theme.sameColors (TabPalette.compose Theme.defaultGeometry a) (TabPalette.compose Theme.defaultGeometry b)
        let oldLight = {Theme.lightPalette with
                           tabTextColor=Color.FromRGB(0x000000);tabNormalBgColor=Color.FromRGB(0x9FC4F0)
                           tabHighlightBgColor=Color.FromRGB(0xBDD5F4);tabActiveBgColor=Color.FromRGB(0xFAFCFE)
                           tabBorderColor=Color.FromRGB(0x3A70B1)}
        for palette,isDark in [oldLight,false;Theme.bluePalette,true] do
            api.root <- JObject(JProperty("tabAppearance",AppearanceJson.writeLegacy Theme.defaultGeometry palette))
            let migrated = api.appearance
            check (migrated.lightPalette=(if isDark then Theme.lightPalette else palette)) "Legacy upgrade changed the light theme incorrectly"
            check (migrated.darkPalette=(if isDark then palette else Theme.darkPalette)) "Legacy upgrade changed the dark theme incorrectly"
            let resolved = Theme.resolve DarkTheme false false migrated.useCustomColors migrated.geometry migrated.lightPalette migrated.darkPalette
            check (resolved.tabNormalBgColor.ToArgb()=migrated.darkPalette.tabNormalBgColor.ToArgb()) "Dark selection resolves the old light palette"
            api.setValue("tabThemeMode",box "dark")
            settings.clearCaches()
            check (samePalette api.appearance.lightPalette migrated.lightPalette && samePalette api.appearance.darkPalette migrated.darkPalette)
                  "Saving the migrated appearance changed theme colours"
        let distinct = JObject(JProperty("tabAppearance",AppearanceJson.writeLegacy Theme.defaultGeometry oldLight),
                               JProperty("tabUseCustomColors",true),
                               JProperty("tabLightColors",AppearanceJson.writePalette Theme.lightPalette),
                               JProperty("tabDarkColors",AppearanceJson.writePalette Theme.bluePalette))
        api.root <- distinct
        check (samePalette api.appearance.lightPalette Theme.lightPalette && samePalette api.appearance.darkPalette Theme.bluePalette) "Upgrade replaced explicit per-theme colours"
        api.updateAppearance(PaletteEditing.chooseTheme false "github")
        settings.clearCaches()
        check (api.appearance.darkPreset="" && samePalette api.appearance.darkPalette Theme.bluePalette)
              "Choosing a light theme replaced keyless dark colours from disk"
        let ocean = PaletteEditing.original false "Ocean"
        let editedOcean = {ocean with tabTextColor=Color.Navy}
        let saved = JObject(JProperty("tabUseCustomColors",true),JProperty("tabThemeMode","system"),
                            JProperty("tabFont","family:Consolas"),
                            JProperty("tabLightPreset","Ocean"),JProperty("tabDarkPreset","Accent"),
                            JProperty("tabLightColors",AppearanceJson.writePalette editedOcean),
                            JProperty("tabPresetEdits",JObject(JProperty("light:Ocean",AppearanceJson.writePalette editedOcean))),
                            JProperty("activeTabIndicator","Off"))
        api.root <- saved
        check (not api.appearance.lightPresetDark && api.appearance.darkPresetDark &&
               samePalette (PaletteEditing.activePalette false api.appearance) editedOcean &&
               samePalette (PaletteEditing.activePalette true api.appearance) (PaletteEditing.original true "Accent"))
              "A legacy edited preset or dynamic accent was lost"
        api.updateAppearance(fun s ->
            {s with mode=DarkTheme} |> PaletteEditing.chooseTheme true "retro-terminal"
            |> PaletteEditing.edit true (fun p -> {p with tabTextColor=Color.Gold}))
        settings.clearCaches()
        let restored = ThemeService.currentAppearance()
        check (api.appearance.darkPreset="retro-terminal" && api.appearance.lightPreset="Ocean" &&
               api.appearance.presetEdits.ContainsKey("light:Ocean") && api.getValue "activeTabIndicator"=box "Off" &&
               api.root.["tabDarkColors"].["tabEffects"]=null) "Theme persistence changed the legacy settings schema"
        check (api.root.["tabFont"]=null) "A settings save kept the obsolete font override"
        if not SystemInformation.HighContrast then
            check (restored.tabEffects.font=MonospaceFont &&
                   restored.tabEffects.activeTextColor.Value.ToArgb()=Color.Gold.ToArgb() &&
                   restored.tabEffects.inactiveTextColor.Value.ToArgb()=Color.Gold.ToArgb())
                  "Reloading lost a theme's font or text edit"
        api.updateAppearance(fun s ->
            {s with mode=LightTheme} |> ThemeDraft.apply true "frosted-glass" |> PaletteEditing.chooseVariant true false "Accent")
        settings.clearCaches()
        let mixed = api.appearance
        check (mixed.mode=LightTheme && mixed.lightPresetDark && not mixed.darkPresetDark &&
               mixed.lightPreset="frosted-glass" && mixed.darkPreset="Accent" &&
               ThemePresets.profile false mixed=(ThemeRegistry.resolveVariant true "frosted-glass").Value &&
               ThemePresets.profile true mixed=(ThemeRegistry.resolveVariant false "Accent").Value)
              "Reloading cross-mode variants lost the glass effect or used the wrong Windows accent tints"
        api.root <- legacyJson
        check (api.hotKey "nextTab" = None) "Unchanged shortcut reported as customised"
        // Read from one parse of the file, the palette's rows each asking for their key: parsed for
        // each, a large file held the palette up a third of a second. A write is read at once.
        let parsed = settings.readJson
        check (obj.ReferenceEquals(parsed,settings.readJson)) "Every key looked up parsed the whole settings file again"
        api.setHotKey "nextTab" 0x2DD
        check (not (obj.ReferenceEquals(parsed,settings.readJson))) "A shortcut set was read from the settings as they were before"
        check (api.hotKey "nextTab" = Some 0x2DD && int api.root.["hotKeys"].["nextTab"] = 0x2DD) "Shortcut not saved"
        api.setValue("language",box "zh")
        check (string api.root.["language"]="zh" && api.getValue("language")=box "zh") "Language setting not saved"
        for code,_,_ in Localization.languages do
            api.setValue("language",box code)
            settings.clearCaches()
            check (string api.root.["language"]=code && api.getValue("language")=box code) ("Language setting not saved: "+code)
        api.setValue("language",box "xx")
        check (api.getValue("language")=box "system") "Invalid language not normalized"
        api.setValue("tabThemeMode",box "dark")
        api.setValue("tabDarkColors",box custom)
        check (ThemeService.currentAppearance().tabActiveBgColor.ToArgb()=Color.Purple.ToArgb()) "Custom dark not applied"
        api.setValue("tabThemeMode",box "light")
        check (ThemeService.currentAppearance().tabActiveBgColor.ToArgb()<>Color.Purple.ToArgb()) "Light/dark custom palettes not independent"
        check (string api.root.["unrelated"]="keep") "Unrelated setting removed"
        check (api.root.["tabDarkColors"].["tabHeight"] = null) "Geometry duplicated into colour palette"
        settings.clearCaches()
        check (settings.settings.appearance.mode=LightTheme && settings.settings.appearance.geometry.height=31) "Settings round-trip failed"
        check (api.getValue "tabAddButton"=box "Hover") "Existing settings must keep hover-only + buttons"
        for mode in ["Always";"Never";"Hover"] do
            api.setValue("tabAddButton",box mode)
            settings.clearCaches()
            check (api.getValue "tabAddButton"=box mode && string api.root.["tabAddButton"]=mode)
                  "The add button visibility did not survive reloading settings"
        api.setValue("tabAddButton",box "invalid")
        check (api.getValue "tabAddButton"=box "Hover") "Unknown add button visibility did not fall back to hover"
        // Bold tab text and the tabs' opacity are written and read back, the opacity within its range.
        check (api.getValue "activeTabIndicator"=box "Off" && SettingsCatalog.normalizeChoice "activeTabIndicator" "Theme"="Off")
              "The default should add no indicator to a theme that does not define one"
        check (SettingsCatalog.normalizeChoice "activeTabIndicator" "Dot"="Side") "Existing dot settings should switch to the side bar"
        api.setValue("activeTabIndicator",box "Outline")
        settings.Flush() |> ignore
        settings.clearCaches()
        check (api.getValue "activeTabIndicator"=box "Outline") "The active outline did not survive reloading"
        api.setValue("activeTabIndicator",box "Side")
        check (string api.root.["activeTabIndicator"]="Side") "Active indicator was not persisted"
        api.setValue("activeTabIndicator",box "Off")
        settings.clearCaches()
        check (api.getValue "activeTabIndicator"=box "Off") "An explicit Off must survive reloading"
        check (api.getValue "tabTextWeight"=box "Active") "Tab text is not bold on the active tab by default"
        api.setValue("tabTextWeight",box "All")
        api.setValue("tabOpacity",box 10)
        settings.clearCaches()
        check ((api.getValue "tabTextWeight"=box "All") && (api.getValue "tabOpacity" :?> int)=fst SettingsCatalog.opacityRange)
              (sprintf "Bold tab text and tab opacity read back as %A and %A" (api.getValue "tabTextWeight") (api.getValue "tabOpacity"))
        check (string api.root.["tabOpacity"]=string (fst SettingsCatalog.opacityRange) && string api.root.["tabTextWeight"]="All") "Bold tab text and tab opacity were not written"
        // The old switch that made every tab bold reads as All tabs.
        api.root.Remove("tabTextWeight") |> ignore
        api.root.["tabTextBold"] <- JValue(true)
        settings.clearCaches()
        check (api.getValue "tabTextWeight"=box "All") (sprintf "Old bold tab text read back as %A" (api.getValue "tabTextWeight"))
        api.root.Remove("tabTextBold") |> ignore
        api.setValue("tabTextWeight",box "Active")
        api.setValue("tabOpacity",box SettingsCatalog.opacityDefault)
        // A switch on a settings page follows a change made elsewhere, as in the command palette.
        do
            use boldSwitch = SettingsBindings.settingToggle "hideInactiveTabs"
            let before = boldSwitch.Checked
            api.setValue("hideInactiveTabs",box (not before))
            check (boldSwitch.Checked<>before) "A settings page switch did not follow a change made in the palette"
            api.setValue("hideInactiveTabs",box before)
            check (boldSwitch.Checked=before) "A settings page switch did not follow a change made in the palette"
        api.setValue("tabUseCustomColors",box false)
        api.setValue("tabAppearance",box Theme.light)

        // Typed updates preserve palette/layout isolation, batch writes and release subscriptions.
        let preserved = api.appearance
        let mutable appearanceEvents = 0
        let subscription = api.notifyValue "appearance" (fun _ -> appearanceEvents <- appearanceEvents+1)
        let beforeNoOp = File.ReadAllText(settings.path)
        api.updateAppearance id
        check (appearanceEvents=0 && File.ReadAllText(settings.path)=beforeNoOp) "No-op appearance update writes or notifies"
        api.updateAppearance(fun s -> {s with geometry={s.geometry with height=41};mode=DarkTheme})
        check (appearanceEvents=1 && api.appearance.lightPalette=preserved.lightPalette && api.appearance.darkPalette=preserved.darkPalette) "Geometry update changed palettes or notified more than once"
        settings.clearCaches()
        check (api.appearance.geometry.height=41 && api.appearance.mode=DarkTheme) "Typed appearance failed round-trip"
        subscription.Dispose()
        api.updateAppearance(fun _ -> preserved)
        check (appearanceEvents=1) "Disposed settings subscription still runs"
        let mutable legacyNotices = 0
        let legacySubscription = api.notifyValue "tabThemeMode" (fun value ->
            check (value :? string) "Legacy mode notification payload changed"
            legacyNotices <- legacyNotices+1)
        let nextMode = if api.appearance.mode=DarkTheme then LightTheme else DarkTheme
        api.updateAppearance(fun s -> {s with mode=nextMode})
        check (legacyNotices=1) "Typed update did not notify legacy mode listeners"
        api.setValue("tabThemeMode",box(ThemeMode.serialize preserved.mode))
        check (legacyNotices=2) "Legacy adapter did not notify listeners"
        legacySubscription.Dispose()
        check (typeof<TabPalette>.GetProperties() |> Array.forall(fun field -> field.PropertyType=typeof<Color>)) "Palette still contains geometry"
        let corrupt = JObject.Parse("""{"tabHeight":"bad","tabMaxWidth":333,"tabTextColor":"nothex","tabActiveBgColor":"112233","future":5}""")
        let loadedGeometry = AppearanceJson.readGeometry corrupt preserved.geometry
        let loadedPalette = AppearanceJson.readPalette corrupt preserved.lightPalette
        check (loadedGeometry.height=preserved.geometry.height && loadedGeometry.maxWidth=333) "Invalid geometry damaged valid fields"
        check (loadedPalette.tabTextColor=preserved.lightPalette.tabTextColor && loadedPalette.tabActiveBgColor.ToRGB()=0x112233) "Invalid colour damaged valid fields"
        use bindingOwner = new Control()
        bindingOwner.CreateControl()
        let mutable callbacks = 0
        ThemeBinding.watch bindingOwner (fun () -> callbacks <- callbacks+1)
        ThemeService.notifyChanged()
        ThemeService.notifyChanged()
        Application.DoEvents()
        check (callbacks=1) "Theme binding does not coalesce queued notifications"
        bindingOwner.Dispose()
        ThemeService.notifyChanged()
        Application.DoEvents()
        check (callbacks=1) "Disposed theme binding still runs"
        // Group creation must complete while the settings/UI thread waits without pumping messages.
        // A settings proxy call in WindowGroup's constructor deadlocks this exact startup sequence.
        let initialAppearance = ThemeService.currentAppearance()
        let mutable constructionError : exn option = None
        let mutable constructed = false
        let constructorThread = new Threading.Thread(Threading.ThreadStart(fun () ->
            try
                let group = WindowGroup(false,List2<IPlugin>(),initialAppearance)
                constructed <- group.tabAppearance=initialAppearance.scaled
                (InvokerService.invoker :> IDisposable).Dispose()
            with ex -> constructionError <- Some ex))
        constructorThread.IsBackground <- true
        constructorThread.SetApartmentState(Threading.ApartmentState.STA)
        constructorThread.Start()
        check (constructorThread.Join(3000)) "WindowGroup constructor calls back into the blocked settings thread"
        constructionError |> Option.iter raise
        check constructed "WindowGroup did not retain the supplied appearance snapshot"
        let mutable failureReturned = false
        try ThreadHelper.startOnThreadAndWait(fun () -> failwith "startup-test") |> ignore
        with ex -> failureReturned <- ex.Message="startup-test"
        check failureReturned "Worker initialization failure did not return to the caller"
        let mutable filterDefault = false
        Services.register<IFilterService>({
            new IFilterService with
                member _.isAppWindow _ = false
                member _.isAppWindowStyle _ = false
                member _.isTabbableWindow _ = false
                member _.isTabbingEnabledForAllProcessesByDefault with get()=filterDefault and set v=filterDefault<-v
                member _.setIsTabbingEnabledForProcess _ _ = ()
                member _.setIsTabbingEnabledForProcesses _ _ = ()
                member _.getIsTabbingEnabledForProcess _ = false })
        let general = GeneralView() :> ISettingsView
        do
            let row id = general.control.Controls.Find(id,true).[0].Parent :?> SettingsRow
            let offScreen = row "keep-inactive-off-screen"
            let behaviour = (row "title-bar-drop").Parent :?> TableLayoutPanel
            check (offScreen.Parent=behaviour && behaviour.GetRow(offScreen)=behaviour.GetRow(row "title-bar-drop")+1)
                "Keep inactive windows off-screen should follow title-bar grouping"
            check (controls offScreen |> Seq.exists(fun c -> c :? SettingsHelpButton && c.AccessibleDescription=tr Strings.General.tabMenuHint))
                "Keep inactive windows off-screen is missing the per-group tab menu hint"
            let saved = api.getValue("autoHideMode")
            for mode in ["Never";"Always";"Maximized"] do
                api.setValue("autoHideMode",box mode)
                for id in ["auto-hide-style";"show-tabs-on-switch"] do
                    check ((row id).Collapsed=(mode="Never") && (row id).Padding.Left=Dpi.scale 20 &&
                           SettingsCatalog.parent id=Some "auto-hide-tabs") "Auto-hide options lost their shared indentation, visibility or search parent"
                check (not (row "hide-single-tab").Collapsed && (row "hide-single-tab").Padding.Left=0) "Single-window tabs depend on auto-hide"
            api.setValue("autoHideMode",saved)
        let position = controls general.control |> Seq.pick(function :? SettingsCombo as c when c.Name="tab-position" -> Some c | _ -> None)
        let appearance = AppearanceView() :> ISettingsView
        check (controls general.control |> Seq.forall(fun c -> c.Name<>"tabColumnWidth")) "Column width remains on General"
        check ((SettingsCatalog.find "tabColumnWidth").page=AppearanceSettings) "Column width search opens the wrong page"
        check ((SettingsCatalog.find "icons-only").page=AppearanceSettings) "Icons-only search should open Appearance"
        let width = controls appearance.control |> Seq.pick(function :? SettingsNumberInput as c when c.Name="tabColumnWidth" -> Some c | _ -> None)
        // The translated tab positions can be too long for the default editor width.
        do
            use shortChoice = SettingsUi.choice [|"A";"B"|]
            check (width.Width=Dpi.scale 144 && shortChoice.Width=width.Width) "Number and short-choice editors do not share their default width"
            let longest =
                SettingsBindings.labels "tab-position"
                |> Array.map(fun text -> TextRenderer.MeasureText(text,position.Font).Width)
                |> Array.max
            let expected = max width.Width (longest+Dpi.scale 60)
            check (position.Width=expected) (sprintf "Tab position is %dpx wide, expected %dpx" position.Width expected)
        check (position.ItemText(0)=tr Strings.TabMenu.top) "Tab position still labels the top strip as horizontal"
        check (position.ItemText(0)=tr Strings.TabMenu.top && position.ItemText(1)=tr Strings.TabMenu.bottom) "Tab position does not list top and bottom first"
        let alignment = controls general.control |> Seq.pick(function :? SettingsCombo as c when c.Name="tab-alignment" -> Some c | _ -> None)
        let savedAlignment = api.getValue("alignment")
        let alignmentIndex = alignment.SelectedIndex
        // Top and bottom keep a row, which aligns left to right; left and right stand a column.
        for index in [2;3;1;0] do
            position.SelectedIndex <- index
            let first,last = if index<2 then Strings.Common.left,Strings.Common.right else Strings.Common.top,Strings.Common.bottom
            check (alignment.ItemText(0)=tr first && alignment.ItemText(1)=tr Strings.Common.center && alignment.ItemText(2)=tr last)
                  "Alignment labels did not follow the live tab position"
            check (alignment.SelectedIndex=alignmentIndex && api.getValue("alignment")=savedAlignment)
                  "Relabeling alignment changed the saved alignment or selection"
        position.SelectedIndex <- 2
        let reopened = GeneralView() :> ISettingsView
        let reopenedAlignment = controls reopened.control |> Seq.pick(function :? SettingsCombo as c when c.Name="tab-alignment" -> Some c | _ -> None)
        check (reopenedAlignment.ItemText(0)=tr Strings.Common.top && reopenedAlignment.ItemText(2)=tr Strings.Common.bottom)
              "Opening settings with vertical tabs used horizontal alignment labels"
        reopened.control.Dispose()
        width.Value <- 280M
        check (api.getValue("tabPosition") :?> string="Left" && api.getValue("tabColumnWidth") :?> int=280)
              "Default tab layout controls did not update saved preferences"
        position.SelectedIndex <- 0
        width.Value <- 220M
        let placeholder key caption =
            let panel = new Panel()
            { new ISettingsView with
                member _.key=key
                member _.title=caption
                member _.control=panel :> Control }
        // The Support page's report reads the desktop's groups; an empty one will do.
        Services.register<IDesktop>({ new IDesktop with
            member _.isDragging = false
            member _.isEmpty = true
            member _.createGroup _ = failwith "The Support page does not create groups"
            member _.restartGroup(_,_) = ()
            member _.groups = List2()
            member _.groupExited = Event<IGroup>().Publish
            member _.groupRemoved = Event<IGroup>().Publish
            member _.groupChanged = Event<IGroup>().Publish
            member _.foregroundGroup = None
            member _.adoptIntoPane(_,_,_) = ()
            member _.addExistingWindow(_,_) = ()
            member _.adoptBeside(_,_,_,_) = () })
        // Closing a diagnostics page must not dispose the process-wide cached font.
        for _ in 1..3 do
            let disposableSupport = DiagnosticsView() :> ISettingsView
            disposableSupport.control.Dispose()
            let sharedFont = SettingsUi.font "Consolas" 10.5f FontStyle.Regular
            check (sharedFont.GetHeight()>0.0f) "Closing diagnostics disposed its shared font"
        // Rounding each third independently would lose a tenth of a MB and a percentage point.
        do
            let thirds = ResourceFormat.slices 1.0f [1.0f/3.0f;1.0f/3.0f;1.0f/3.0f;0.0f]
            check (thirds |> List.map(fun slice -> slice.amount) |> List.sort = ["0.0 MB";"0.3 MB";"0.3 MB";"0.4 MB"])
                  "Rounded memory amounts do not add up to the total"
            check (thirds |> List.map(fun slice -> slice.percent) |> List.sort = ["0%";"33%";"33%";"34%"])
                  "Rounded memory shares do not add up to 100%"
            check (ResourceFormat.slices 0.0f [0.0f;0.0f] |> List.forall(fun slice -> slice.percent="0%" && slice.amount="0.0 MB"))
                  "An empty memory reading has nonzero shares"
        // An hour of readings for the resource charts, memory climbing slowly.
        do
            let now = DateTime.UtcNow
            for i in 0..359 do
                let f = float32 i
                ResourceMonitor.history.add
                    { time=now.AddSeconds(float(i-359)*10.0); cpu=(if i%40=0 then 3.0f else 0.2f)
                      privateMB=70.0f+f*0.05f; physicalMB=110.0f+f*0.05f; managedMB=18.0f+float32(i%30)*0.3f; picturesKB=600.0f+f
                      threads=27.0f; handles=800.0f; gdi=120.0f; user=340.0f; hooks=160.0f; desktopHooks=8.0f; groups=6.0f; tabs=14.0f }
        let support = DiagnosticsView() :> ISettingsView
        let beforeOpen = File.ReadAllText(settings.path)
        let views = [
            general;appearance;placeholder HotKeySettings "Shortcuts";placeholder ProgramSettings "App rules"
            placeholder LayoutSettings "Workspaces";support]
        let frame = DesktopManagerForm(views=views)
        use form = frame.window
        form.ShowInTaskbar <- false
        form.StartPosition <- FormStartPosition.Manual
        form.Location <- Point(-12000,-12000)
        WinUserApi.ShowWindow(form.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
        Application.DoEvents()
        check (File.ReadAllText(settings.path)=beforeOpen) "Opening settings rewrote values"
        api.setValue("tabThemeMode",box "dark")
        Application.DoEvents()
        check (form.BackColor=SettingsUi.palette().background) "Live theme update missed form"
        // Check the real column, since a longer choice on the right can wrap the note on the left.
        let checkCompactNotes ids =
            for id in ids do
                let text = (SettingsCatalog.find id).text.description.en
                let note = controls form |> Seq.find(fun c -> c.Visible && c :? SettingsEllipsisLabel && c.Text=text)
                let size = TextRenderer.MeasureText(text,note.Font,Size.Empty,TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine)
                check (size.Width<=note.ClientSize.Width && note.Height<size.Height*3/2)
                      (sprintf "English description for %s needs %A on one line, got %A" id size note.ClientSize)
        // Every page paints in either theme; how it looks is left to the eye.
        for mode in ["light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            for page in [Strings.Pages.general;Strings.Pages.appearance;Strings.Pages.diagnostics] do
                (controls form |> Seq.find(fun c -> c :? Button && c.Text=tr page) :?> Button).PerformClick()
                Application.DoEvents()
                if Localization.current()="en" then
                    if page=Strings.Pages.general then
                        let previous = api.getValue("replaceAltTab")
                        let previousStyle = api.getValue("switcherStyle")
                        let wheelOption = controls form |> Seq.find(fun c -> c.Name="translucent-wheel")
                        let wheelRow = wheelOption.Parent :?> SettingsRow
                        let tabRow = controls form |> Seq.find(fun c -> c.Name="wheel-tab-layout") |> fun c -> c.Parent :?> SettingsRow
                        api.setValue("replaceAltTab",box true)
                        api.setValue("switcherStyle",box "Icons")
                        Application.DoEvents()
                        check (not wheelRow.Collapsed) "Glass was hidden for icons"
                        api.setValue("switcherStyle",box "List")
                        Application.DoEvents()
                        check (not wheelRow.Collapsed) "Glass was hidden for lists"
                        api.setValue("switcherStyle",box "Magic")
                        Application.DoEvents()
                        check wheelRow.Collapsed "Magic cards offered a glass background"
                        check tabRow.Collapsed "Magic cards offered a wheel tab layout"
                        api.setValue("switcherStyle",box "Wheel")
                        Application.DoEvents()
                        check (not wheelRow.Collapsed) "The wheel transparency option was hidden for the wheel"
                        check (not tabRow.Collapsed) "Wheel tab layout is missing"
                        let segments = controls tabRow |> Seq.choose(function :? RadioButton as b -> Some b | _ -> None) |> Seq.toArray
                        check (segments.Length=2) "Wheel layout must expose both options"
                        check (segments.[0].Size=segments.[1].Size) "Wheel layout segments have unequal sizes"
                        let previousLayout = api.getValue("wheelTabLayout")
                        api.setValue("wheelTabLayout",box "Arc")
                        Application.DoEvents()
                        check segments.[0].Checked "Arc segment ignored a settings change"
                        segments.[1].Checked <- true
                        check (api.getValue("wheelTabLayout")=box "Cards") "Card segment did not update the saved layout"
                        let track = segments.[0].Parent
                        use rendered = new Bitmap(track.Width,track.Height)
                        for selected in [1;0;1] do
                            segments.[selected].Checked <- true
                            Application.DoEvents()
                            track.DrawToBitmap(rendered,track.ClientRectangle)
                            rendered.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "wheel-layout-%s-%d.png" mode selected),ImageFormat.Png)
                            for i in 0..1 do
                                let segment = segments.[i]
                                let color = rendered.GetPixel(segment.Left+segment.Width/2,segment.Top+segment.Height/6)
                                check ((color.ToArgb()=(SettingsUi.palette()).accent.ToArgb()) = (i=selected))
                                      "Wheel layout painted a stale selection"
                        api.setValue("wheelTabLayout",previousLayout)
                        checkCompactNotes ["translucent-wheel"]
                        api.setValue("replaceAltTab",box false)
                        Application.DoEvents()
                        check wheelRow.Collapsed "Wheel transparency remained visible after disabling Alt+Tab"
                        api.setValue("switcherStyle",previousStyle)
                        api.setValue("replaceAltTab",box true)
                        Application.DoEvents()
                        checkCompactNotes ["tab-alignment";"auto-hide-style";"title-bar-drop";"keep-inactive-off-screen";"switcher-style";"switcher-shortcuts"]
                        let originalWidth = form.Width
                        form.Width <- form.MinimumSize.Width
                        Application.DoEvents()
                        checkCompactNotes ["switcher-style"]
                        form.Width <- originalWidth
                        api.setValue("replaceAltTab",previous)
                    elif page=Strings.Pages.appearance then checkCompactNotes ["tabStyle";"tab-close-button"]
                    else checkCompactNotes ["settings-backup";"settings-reset"]
                use image = new Bitmap(form.Width,form.Height)
                let painted = try form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size)); true with _ -> false
                check painted (sprintf "The %s page failed to paint in the %s theme" (tr page) mode)
                if page=Strings.Pages.diagnostics then
                    image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","settings-support-"+mode+".png"),ImageFormat.Png)
                    // The resources at a glance first, with the values now; the charts off under it.
                    let overview = controls form |> Seq.tryPick(function :? ResourceOverview as overview -> Some overview | _ -> None)
                    let latestPrivate = tr Strings.Diagnostics.privateMemory + sprintf " %.1f MB" (70.0f+359.0f*0.05f)
                    // It reads for itself once shown, with nothing recorded in the background: its
                    // groups and tabs are this desktop's none, not the history's 6 and 14.
                    let showsLive (overview:ResourceOverview) =
                        let text = overview.AccessibleDescription
                        overview.Visible && overview.Monitoring && overview.Height>=Dpi.scale 200 &&
                        text.StartsWith(tr Strings.Diagnostics.physicalMemory) && not (text.Contains(tr Strings.Diagnostics.handles)) &&
                        not (text.Contains(tr Strings.Diagnostics.privateMemory)) &&
                        text.Contains(tr Strings.Diagnostics.dotNetObjects) && text.Contains(tr Strings.Diagnostics.otherMemory) &&
                        text.Contains(sprintf "%s 0; %s 0" (tr Strings.Diagnostics.groups) (tr Strings.Diagnostics.tabs))
                    let waited = Diagnostics.Stopwatch.StartNew()
                    while not (overview |> Option.exists showsLive) && waited.ElapsedMilliseconds<5000L do
                        Application.DoEvents()
                        Threading.Thread.Sleep(10)
                    check (overview |> Option.exists showsLive)
                          (sprintf "The Support page's overview does not show a reading of its own: %A" (overview |> Option.map(fun overview -> overview.AccessibleDescription)))
                    check (not (ResourceMonitor.isRecording())) "Resources were recorded in the background before the charts were switched on"
                    let chartFor metric = controls form |> Seq.pick(function :? ResourceCharts as charts when List.contains metric charts.Order -> Some charts | _ -> None)
                    let charts,details = chartFor Cpu,chartFor Handles
                    let report = controls form |> Seq.pick(function :? SettingsTextView as view -> Some view | _ -> None)
                    let page = controls form |> Seq.pick(function :? SettingsListPage as page when page.Visible -> Some page | _ -> None)
                    // The charts stay off, and the report folded, until asked for.
                    check (not charts.Visible && not report.Visible && not page.ListShown) "The charts or the report were open before they were asked for"
                    let folder caption = controls form |> Seq.pick(function :? SettingsExpanderButton as button when button.AccessibleName=tr caption -> Some button | _ -> None)
                    let advanced = folder Strings.Diagnostics.advanced
                    check (not advanced.Open && not details.Visible) "Advanced diagnostics should start folded"
                    advanced.PerformClick()
                    Application.DoEvents()
                    check (details.Visible && details.AccessibleDescription.Contains(tr Strings.Diagnostics.handles) && not (ResourceMonitor.isRecording())) "Advanced readings require recording"
                    check (details.AccessibleDescription.Contains(tr Strings.Diagnostics.privateMemory)) "Allocated memory missing from live advanced diagnostics"
                    advanced.PerformClick()
                    // Their switch is the setting, so the palette turns them on too.
                    let recording = controls form |> Seq.pick(function :? SettingsToggle as toggle when toggle.Name="record-resources" -> Some toggle | _ -> None)
                    // It stands in the charts' heading, there while they are folded too.
                    let expander = folder Strings.Diagnostics.charts
                    check (recording.Visible && not recording.Checked && obj.ReferenceEquals(recording.Parent.Parent,expander.Parent.Parent))
                          "The charts' switch is not in their heading, or on before it was asked for"
                    // The report is written when it is opened, not with the page.
                    if mode="light" then check (report.TextBox.Text="") "The folded report was written as the page opened"
                    // The charts fold as the other sections do: opened and still off, no chart shows.
                    expander.PerformClick()
                    Application.DoEvents()
                    check (expander.Open && not charts.Visible) "Opening the charts showed them while switched off"
                    expander.PerformClick()
                    Application.DoEvents()
                    // Switched on while folded, they open.
                    api.setValue("recordResources",box true)
                    (folder Strings.Diagnostics.reportTitle).PerformClick()
                    Application.DoEvents()
                    check recording.Checked "The charts' switch did not follow its setting"
                    check (report.TextBox.Text.Contains("\"version\"")) "Opening the report did not write it"
                    // Inset under the resources, as a part of them.
                    let leftIn (control:Control) = page.PointToClient(control.PointToScreen(Point.Empty)).X
                    check (leftIn charts>=leftIn overview.Value+Dpi.scale 12 && leftIn expander.Parent>=leftIn (folder Strings.Diagnostics.resourcesTitle).Parent+Dpi.scale 12)
                          (sprintf "The charts are not inset under the resources: charts at %d, overview at %d" (leftIn charts) (leftIn overview.Value))
                    check (charts.Visible && charts.Height>=Dpi.scale 96 && charts.Width>Dpi.scale 180 && charts.AccessibleDescription.Contains(tr Strings.Diagnostics.physicalMemory) && not (charts.AccessibleDescription.Contains(latestPrivate)))
                          "Switching the charts on did not show a chart for each, with the values now"
                    // Each chart's range is short, its unit given once, and none where it did not move.
                    for metric,low,high,expected in [PrivateMemory,70.0f,88.0f,"70.0–88.0 MB";Cpu,0.2f,3.0f,"0.2–3.0%"
                                                     TabPictures,600.0f,959.0f,"600–959 KB";Handles,800.0f,812.0f,"800–812";Handles,800.0f,800.0f,""] do
                        check (ResourceFormat.range metric low high=expected) (sprintf "The %A range read %s" metric (ResourceFormat.range metric low high))
                    check (charts.ChartBounds.Length=4 && charts.Order=[Cpu;PhysicalMemory;TabPictures;Groups;Tabs]) "Expected four trends with groups and tabs together"
                    // A nearly equal group and tab count used to draw the lower line outside the tile.
                    for low,high in [12.0f,13.0f;0.0f,0.0f;4.0f,4.0f;0.0f,35.0f] do
                        let bottom,top = ResourceFormat.chartScale Groups low high
                        check (bottom>=0.0f && bottom<=low && high<=top && bottom<top)
                              (sprintf "Chart bounds %.2f–%.2f miss groups or tabs at %.0f–%.0f" bottom top low high)
                    advanced.PerformClick()
                    Application.DoEvents()
                    check (details.Visible && details.ChartBounds.Length=8 && details.AccessibleDescription.Contains(latestPrivate)) "Missing advanced history"
                    check (List.sort (charts.Order @ details.Order)=List.sort ResourceSample.metrics) "Missing or duplicate metrics"
                    advanced.PerformClick()
                    // They cover all that was recorded, here an hour less a reading, with no range to
                    // choose: the first reading at the left end of each line, the latest at its right.
                    let recorded = ResourceMonitor.history.recent
                    // Under the switch, since when: they always run to now, so no end is given.
                    let since = tr (Strings.Diagnostics.chartsSince (recorded.[0].time.ToLocalTime().ToString("HH:mm")))
                    check (controls form |> Seq.exists(fun c -> c :? Label && c.Visible && c.Text=since)) (sprintf "The charts do not say %s" since)
                    check (abs((charts.Span-TimeSpan.FromSeconds(3590.0)).TotalSeconds)<1.0) (sprintf "An hour of readings is charted over %A" charts.Span)
                    // Drawn to a bitmap: off screen, as this window is, Windows paints nothing.
                    let pointAtChart (x:int) (y:int) =
                        WinUserApi.SendMessage(charts.Handle,0x0200,0,(y <<< 16) ||| x) |> ignore
                        use drawn = new Bitmap(charts.Width,charts.Height)
                        charts.DrawToBitmap(drawn,Rectangle(Point.Empty,drawn.Size))
                    let line = charts.ChartBounds.Head
                    let middle = line.Top+line.Height/2
                    pointAtChart line.Left middle
                    check (charts.Picked=Some recorded.[0].time) (sprintf "At the left end, the chart picked %A, not the first reading" charts.Picked)
                    pointAtChart (line.Right-1) middle
                    // Readings can be closer than a pixel there, by how wide the chart is at this
                    // scale: any within two pixels' time of the latest is it, to the eye.
                    let latest = recorded.[recorded.Length-1].time
                    let twoPixels = TimeSpan.FromSeconds(charts.Span.TotalSeconds/float line.Width*2.0)
                    check (charts.Picked |> Option.exists(fun time -> time>=latest-twoPixels))
                          (sprintf "At the right end, the chart picked %A, not near the latest reading %A (two pixels are %A)" charts.Picked latest twoPixels)
                    WinUserApi.SendMessage(charts.Handle,0x02A3,0,0) |> ignore
                    let raw = folder Strings.Diagnostics.rawReport
                    check (raw.Visible && not report.Visible && not page.ListShown) "The report did not offer raw JSON separately"
                    let environment = controls form |> Seq.find(fun c -> c.Visible && c.Text.StartsWith(tr Strings.Diagnostics.environmentTitle) && c.Text.Contains(".NET"))
                    let summary = environment.Parent.Parent
                    let crashRow = (folder Strings.Diagnostics.recentCrashes).Parent
                    let hasCrashes = (JObject.Parse(report.TextBox.Text)).getObject("crashes").IsSome
                    check (crashRow.Visible=hasCrashes) "The recent crashes row did not match the report"
                    use summaryImage = new Bitmap(summary.Width,summary.Height)
                    summary.DrawToBitmap(summaryImage,Rectangle(Point.Empty,summary.Size))
                    summaryImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "settings-report-summary-%s.png" mode),ImageFormat.Png)
                    let displays = folder Strings.Diagnostics.displays
                    displays.PerformClick()
                    check (controls summary |> Seq.exists(fun c -> c.Visible && c.Text.Contains(" @ "))) "Display details did not show monitor coordinates"
                    displays.PerformClick()
                    raw.PerformClick()
                    Application.DoEvents()
                    check (report.Visible && page.ListShown) "Opening raw JSON did not show the report"
                    // Taller than the window, the page scrolls, and at its end the report shows whole.
                    // Its scroll bar is the settings pages' own, over the margin, not Windows' grey one.
                    let reportCard = report.Parent
                    let bar = page.Controls |> Seq.cast<Control> |> Seq.tryPick(function :? SettingsScrollBar as bar -> Some bar | _ -> None)
                    check (page.ScrollMaximum>0 && not page.AutoScroll && bar |> Option.exists(fun bar -> bar.Visible && bar.Right=page.ClientSize.Width))
                          "The Support page, taller than its window, shows no themed scroll bar"
                    let widthBefore = reportCard.Width
                    page.ScrollTo(Int32.MaxValue/2)
                    Application.DoEvents()
                    let shown = Rectangle(page.PointToClient(reportCard.PointToScreen(Point.Empty)),reportCard.Size)
                    check (page.ScrollOffset=page.ScrollMaximum && shown.Top>=0 && shown.Bottom<=page.ClientSize.Height && shown.Height>=Dpi.scale 300 && shown.Width=widthBefore)
                          (sprintf "Scrolled to its end, the Support page's report is at %A in %A" shown page.ClientSize)
                    // Scrolling moves the page's content as one, leaving each part where it is in it:
                    // moved part by part, they landed a moment apart and the page shook.
                    let inContent = reportCard.Location
                    page.ScrollTo(page.ScrollMaximum/2)
                    Application.DoEvents()
                    check (reportCard.Location=inContent && obj.ReferenceEquals(reportCard.Parent.Parent,page) && reportCard.Parent.Top = -page.ScrollOffset)
                          "Scrolling moved the page's parts one by one"
                    page.ScrollTo(0)
                    // The pointer over the memory bar shades it with room on every side.
                    let pointAt (x:int) (y:int) = WinUserApi.SendMessage(overview.Value.Handle,0x0200,0,(y <<< 16) ||| x) |> ignore
                    pointAt (overview.Value.Width-Dpi.scale 30) (Dpi.scale 20)
                    for name,part in ["overview",(overview.Value :> Control);"charts",(charts :> Control);"charts-section",charts.Parent.Parent] do
                        use picture = new Bitmap(part.Width,part.Height)
                        part.DrawToBitmap(picture,Rectangle(Point.Empty,picture.Size))
                        picture.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "settings-support-%s-%s.png" name mode),ImageFormat.Png)
                    // Folding the resources takes their charts with them; opened again, both return.
                    let resources = folder Strings.Diagnostics.resourcesTitle
                    resources.PerformClick()
                    Application.DoEvents()
                    check (not overview.Value.Visible && not overview.Value.Monitoring && not charts.Visible && recording.Checked)
                          (sprintf "Folded resources: visible %b, timer %b, charts %b, recording %b"
                               overview.Value.Visible overview.Value.Monitoring charts.Visible recording.Checked)
                    resources.PerformClick()
                    Application.DoEvents()
                    check (overview.Value.Visible && overview.Value.Monitoring && charts.Visible) "Opening the resources again did not resume monitoring"
                    // Folded, the charts go and keep recording; switched off, they stay away when opened.
                    expander.PerformClick()
                    Application.DoEvents()
                    check (not charts.Visible && recording.Visible && recording.Checked) "Folding the charts left them shown, hid their switch or switched them off"
                    api.setValue("recordResources",box false)
                    expander.PerformClick()
                    Application.DoEvents()
                    check (expander.Open && not charts.Visible) "Switching the charts off left them shown"
                    expander.PerformClick()
                    (folder Strings.Diagnostics.reportTitle).PerformClick()
                    Application.DoEvents()
                    check (not expander.Open && not report.Visible && page.ScrollOffset<=page.ScrollMaximum) "Folding the charts or the report left them shown"
                    WinUserApi.ShowWindow(form.Handle,ShowWindowCommands.SW_SHOWMINNOACTIVE) |> ignore
                    Application.DoEvents()
                    check (not overview.Value.Monitoring) "Minimizing settings left the live memory scan running"
                    WinUserApi.ShowWindow(form.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                    Application.DoEvents()
                    check overview.Value.Monitoring "Restoring settings did not resume live readings"
                    (controls form |> Seq.find(fun c -> c :? Button && c.Text=tr Strings.Pages.general) :?> Button).PerformClick()
                    Application.DoEvents()
                    check (not overview.Value.Monitoring) "Leaving Support kept the live memory scan running"
                    (controls form |> Seq.find(fun c -> c :? Button && c.Text=tr Strings.Pages.diagnostics) :?> Button).PerformClick()
                    Application.DoEvents()
                    check overview.Value.Monitoring "Returning to Support did not resume live readings"
        let variable = FontFamily.Families |> Array.exists(fun family -> family.Name="Segoe UI Variable Text")
        // A language change rebuilds the page and must pick the face for its new text.
        let preference = api.getValue("language") :?> string
        let thread = System.Threading.Thread.CurrentThread
        let originalCulture = thread.CurrentUICulture
        let installed = FontFamily.Families |> Array.map(fun f -> f.GetName(1033)) |> Set.ofArray
        let verifyFace code =
            let face =
                match code with
                | "zh" -> "Microsoft YaHei UI" | "zh-Hant" -> "Microsoft JhengHei UI" | "ja" -> "Yu Gothic UI"
                | "ko" -> "Malgun Gothic" | "th" -> "Leelawadee UI" | "hi" -> "Nirmala UI" | "ar" -> "Segoe UI"
                | _ -> SettingsUi.defaultFamily()
            let expected = if installed.Contains face then face else SettingsUi.defaultFamily()
            let heading,body = SettingsUi.sectionFont(),SettingsUi.bodyFont()
            check (heading.FontFamily.GetName(1033)=expected && heading.Bold && body.FontFamily.GetName(1033)=expected && not body.Bold)
                  (sprintf "Unexpected settings fonts for %s: %A / %A" code heading body)
            let small = if expected=SettingsUi.defaultFamily() && variable then "Segoe UI Variable Small" else expected
            check (SettingsUi.smallFamily()=small) (sprintf "Unexpected small text face for %s" code)
        let meanings =
            typeof<LocalizedText>.Assembly.GetType("Bemo.Strings+Diagnostics").GetProperties()
            |> Array.filter(fun property -> property.Name.EndsWith("Meaning") && property.PropertyType=typeof<LocalizedText>)
        check (meanings.Length>=18) (sprintf "Found only %d meanings" meanings.Length)
        let verifyResourceText code =
            use overview = new ResourceOverview()
            let width = overview.OneLineFootWidth
            let caption = SettingsUi.font (SettingsUi.uiFamily()) 9.5f FontStyle.Regular
            // At the first two-column width the description has one line, and the memory
            // label shares half the space with a colour swatch, a reading and a percentage.
            let available = (width-Dpi.scale 48)/2-Dpi.scale 22-Dpi.scale 90-Dpi.scale 52
            for name in [Strings.Diagnostics.dotNetObjects;Strings.Diagnostics.heapFree;Strings.Diagnostics.tabPictures
                         Strings.Diagnostics.compiledCode;Strings.Diagnostics.libraryData;Strings.Diagnostics.threadStacks;Strings.Diagnostics.otherMemory] do
                let size = TextRenderer.MeasureText(tr name,SettingsUi.rowFont(),Size(Int32.MaxValue,Int32.MaxValue),
                                                    TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine)
                check (size.Width<=available) (sprintf "Resource label clipped in %s: %s (%d > %d)" code (tr name) size.Width available)
            for property in meanings do
                let text = tr (property.GetValue(null) :?> LocalizedText)
                // GDI can draw one line taller than Font.Height, especially at 96 DPI.
                let line = TextRenderer.MeasureText(text,caption,Size.Empty,TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine)
                let size = TextRenderer.MeasureText(text,caption,Size(width,Int32.MaxValue),TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak)
                let foot = Size(width,Dpi.scale 26)
                check (line.Width<=foot.Width && size.Height<=line.Height && size.Height<=foot.Height)
                      (sprintf "%s in %s at %d DPI: single line %A, laid out %A, foot %A" property.Name code (Dpi.value()) line size foot)
        let pageDpi = Dpi.value()
        try
            for code,_,_ in Localization.languages do
                Localization.setPreference code
                verifyFace code
                try
                    for dpi in List.distinct [96;120;pageDpi] do
                        Dpi.set dpi
                        verifyResourceText code
                finally Dpi.set pageDpi
            Localization.setPreference "system"
            for culture,code in ["zh-TW","zh-Hant"; "ar-SA","ar"; "en-US","en"] do
                thread.CurrentUICulture <- System.Globalization.CultureInfo.GetCultureInfo(culture)
                verifyFace code
        finally
            thread.CurrentUICulture <- originalCulture
            Localization.setPreference preference
        check (SettingsUi.sectionFont().Bold && SettingsUi.subsectionFont().Bold && not (SettingsUi.bodyFont().Bold)) (sprintf "Section headings are set in %A" (SettingsUi.sectionFont()))
        check (form.Font.Name=SettingsUi.bodyFont().Name) (sprintf "The settings window's text is set in %s" form.Font.Name)
        // Tabs too, while the menu font is Windows' own; a menu font the user chose stays.
        do
            use tabFont = TabMetrics.font 0 FontStyle.Regular
            let expected = if variable && SystemFonts.MenuFont.Name="Segoe UI" then "Segoe UI Variable Text" else SystemFonts.MenuFont.Name
            check (tabFont.Name=expected) (sprintf "Tabs are set in %s, not %s" tabFont.Name expected)
        // Page icons from Windows' icon font where there is one: the sidebar draws the very glyph.
        UiFace.icons.Force() |> Option.iter(fun _ ->
            let render (draw:Graphics -> unit) =
                use image = new Bitmap(Dpi.scale 20,Dpi.scale 20)
                use g = Graphics.FromImage(image)
                g.Clear(Color.White)
                draw g
                [for y in 0..image.Height-1 do for x in 0..image.Width-1 -> image.GetPixel(x,y).ToArgb()]
            for key in [GeneralSettings;AppearanceSettings;HotKeySettings;MouseGestureSettings;ProgramSettings;LayoutSettings;DiagnosticsSettings] do
                let page = render (fun g -> SettingsPageIcons.draw g key 0 0 Color.Black Color.White)
                check (page |> List.exists((<>) (Color.White.ToArgb()))) (sprintf "The %A icon is blank" key)
                match SettingsPageIcons.glyph key with
                | Some code ->
                    let glyph = render (fun g -> UiFace.glyph g code (RectangleF(float32(Dpi.scale 1),float32(Dpi.scale 1),float32(Dpi.scale 16),float32(Dpi.scale 16))) Color.Black |> ignore)
                    check (page=glyph) (sprintf "The %A icon is not Windows' glyph" key)
                // Gestures keeps its drawn stroke, which says more than the font's mouse.
                | None -> check (key=MouseGestureSettings) (sprintf "The %A icon has no glyph" key)
            let box = Rectangle(Dpi.scale 2,Dpi.scale 2,Dpi.scale 16,Dpi.scale 16)
            let mark glyph = render (fun g -> SettingsTreeList.drawGlyph(g,glyph,box,Color.Black))
            for glyph,code in [AddGlyph,0xE710;EditGlyph,0xE70F;DeleteGlyph,0xE74D;WindowGlyph,0xE737;FolderGlyph,0xE8B7;WorkspaceGlyph,0xE7C4] do
                let drawn = mark glyph
                let font = render (fun g -> UiFace.glyph g code (RectangleF.op_Implicit box) Color.Black |> ignore)
                check (drawn=font && drawn |> List.exists((<>) (Color.White.ToArgb()))) (sprintf "The list's %A is not Windows' glyph" glyph)
            let group = mark GroupGlyph
            check (group=mark FolderGlyph && group<>mark WindowGlyph && group<>mark WorkspaceGlyph)
                  "Groups must use the folder mark and stay distinct from windows and workspaces"
            // At every size: in a box one em tall the font's line is a hair taller, and a format
            // that drops lines that do not fit drew nothing at all but the one size tried here.
            let blank =
                [for quarter in 40..120 ->
                    let side = float32 quarter/4.0f
                    side, render (fun g -> UiFace.glyph g 0xE946 (RectangleF(1.0f,1.0f,side,side)) Color.Black |> ignore)]
                |> List.filter(fun (_,pixels) -> pixels |> List.forall((=) (Color.White.ToArgb())))
                |> List.map fst
            check blank.IsEmpty (sprintf "An icon glyph drew nothing at %d sizes, such as %A" blank.Length (List.truncate 5 blank))
            // Its ink in the middle of the box, level with the text beside it: laid out as a line of
            // text the round (i) sat a tenth of an em high and a pixel left.
            for side in [16;20;25;30;40] do
                use image = new Bitmap(side+20,side+20)
                use g = Graphics.FromImage(image)
                g.Clear(Color.White)
                UiFace.glyph g 0xE946 (RectangleF(10.0f,10.0f,float32 side,float32 side)) Color.Black |> ignore
                let inked = [for y in 0..image.Height-1 do for x in 0..image.Width-1 do if image.GetPixel(x,y).R<200uy then yield x,y]
                let middle values = float(List.min values+List.max values+1)/2.0
                let dx,dy = middle (List.map fst inked)-(10.0+float side/2.0),middle (List.map snd inked)-(10.0+float side/2.0)
                check (abs dx<=1.0 && abs dy<=1.0) (sprintf "An icon glyph at %dpx sits %.1f,%.1f off the middle of its box" side dx dy))
        // A drop-down list is wide enough for its longest choice beside a colour dot, the tick and
        // the scrollbar it keeps: "Default" and "Custom" were cut short.
        do
            let names = [|"Default";"Windows accent";"Blue";"Custom"|]
            use combo = new SettingsCombo(names,Font=SettingsUi.bodyFont(),Size=Size(Dpi.scale 120,Dpi.scale 32))
            combo.ItemColors <- [|Color.Gray;Color.Blue;Color.Navy;Color.Silver|]
            form.Controls.Add combo
            combo.SelectedIndex <- 1
            match combo.CreateDropDown() with
            | Some window ->
                let frame = (window.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame
                let room = frame.List.ClientSize.Width-Dpi.scale 42-Dpi.scale 22
                let longest = names |> Array.map(fun name -> TextRenderer.MeasureText(name,combo.Font).Width) |> Array.max
                check (room>=longest) (sprintf "The longest choice has %dpx of the %dpx it needs" room longest)
                // The chosen one marked as WinUI's list marks it: a bar in the accent at its left
                // edge, no tick at its right; the rows not chosen have neither.
                if not SystemInformation.HighContrast then
                    let list = frame.List :> ListBox
                    let p = SettingsColors.current()
                    let distance (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)
                    let drawn index =
                        let row = list.GetItemRectangle(index)
                        let image = new Bitmap(row.Right,row.Bottom)
                        use g = Graphics.FromImage(image)
                        let draw = typeof<ListBox>.GetMethod("OnDrawItem",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                        draw.Invoke(list,[|box (DrawItemEventArgs(g,combo.Font,row,index,DrawItemState.None))|]) |> ignore
                        row,image
                    let nearest (image:Bitmap) (row:Rectangle) fromX toX (color:Color) =
                        [for y in row.Top..row.Bottom-1 do for x in fromX..toX -> image.GetPixel(x,y)] |> List.minBy (distance color)
                    let row,chosen = drawn 1
                    use chosen = chosen
                    let bar = nearest chosen row row.Left (row.Left+Dpi.scale 8) p.accent
                    check (distance bar p.accent<40) (sprintf "The chosen choice has no bar in the accent at its left: %A, not %A" bar p.accent)
                    let tick = nearest chosen row (row.Right-Dpi.scale 28) (row.Right-1) p.accentText
                    check (distance tick p.accentText>=60) (sprintf "The chosen choice still has a tick at its right: %A" tick)
                    let other,plain = drawn 2
                    use plain = plain
                    let none = nearest plain other other.Left (other.Left+Dpi.scale 8) p.accent
                    check (distance none p.accent>=60) (sprintf "A choice not chosen has the accent bar: %A" none)
                window.Dispose()
            | None -> failwith "The drop-down did not open its list"
            form.Controls.Remove combo
        // The accent and switches as WinUI draws them: Windows' own shade of the accent for the
        // page, an off switch as an outline the page shows through, a click sliding the knob over.
        for mode in ["light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            Application.DoEvents()
            let dark = mode="dark"
            let p = SettingsColors.current()
            check (p.accent=ThemeService.accent dark && p.accentText=ThemeService.accentText dark) (sprintf "The %s accent does not follow Windows" mode)
            ThemeService.systemAccentShades() |> Option.iter(fun shades ->
                check (p.accent.ToArgb()=shades.[if dark then 1 else 4].ToArgb() && p.accentText.ToArgb()=shades.[if dark then 0 else 5].ToArgb())
                      (sprintf "The %s accent is not Windows' shade for the page: %A" mode p.accent))
            check (p.onAccent.ToArgb()=(if dark then Color.Black else Color.White).ToArgb()) (sprintf "What sits on the %s accent is not in a colour that reads on it" mode)
            // Secondary text reads clearly: at least 4.5:1 on the page, where the old grey stood at
            // 3.5:1 on white; and at least 2.2:1 from the main text, which WinUI's lighter grey
            // brought to 1.5:1 on dark pages, too close to tell descriptions from names.
            let luminance (c:Color) =
                let channel (v:byte) = let x = float v/255.0 in if x<=0.03928 then x/12.92 else Math.Pow((x+0.055)/1.055,2.4)
                0.2126*channel c.R+0.7152*channel c.G+0.0722*channel c.B
            let contrast (a:Color) (b:Color) = let la,lb = luminance a,luminance b in (max la lb+0.05)/(min la lb+0.05)
            check (contrast p.muted p.background>=4.5 && contrast p.muted p.surface>=4.5)
                  (sprintf "Secondary text is too faint in the %s theme: %.2f:1" mode (contrast p.muted p.background))
            // Descriptions the names' size, well apart from them in their own grey: the secondary
            // grey reads as nearly the names' own on dark pages.
            check (contrast p.description p.background>=4.5 && contrast p.description p.surface>=4.5)
                  (sprintf "Descriptions are too faint in the %s theme: %.2f:1" mode (contrast p.description p.background))
            check (SettingsUi.descriptionFont().Size=SettingsUi.rowFont().Size && contrast p.description p.text>=2.2)
                  (sprintf "Descriptions are not the names' size, or too close to them in colour, in the %s theme: %.2f:1" mode (contrast p.description p.text))
            let described = controls form |> Seq.filter(fun c -> c :? SettingsEllipsisLabel && string c.Tag="muted" && c.Text<>"") |> List.ofSeq
            check (not described.IsEmpty && described |> List.forall(fun c -> c.Font.Size=SettingsUi.descriptionFont().Size && c.ForeColor.ToArgb()=p.description.ToArgb()))
                  (sprintf "Setting descriptions are not in the description font and colour: %A" (described |> List.map(fun c -> c.Text,c.Font.Size,c.ForeColor) |> List.truncate 3))
            // Windows Settings' neutral greys, not warm ones that read as yellowed beside it, and its
            // navigation in the page's own colour, with a rule between them.
            for name,c in ["background",p.background;"surface",p.surface;"text",p.text;"muted",p.muted;"description",p.description;"border",p.border;"hover",p.hover;"selection",p.selection] do
                check (c.R=c.G && c.G=c.B) (sprintf "The %s theme's %s grey is tinted: %A" mode name c)
            let sidebar = controls form |> Seq.find(fun c -> string c.Tag="sidebar")
            check (sidebar.BackColor.ToArgb()=p.background.ToArgb()) (sprintf "The sidebar is %A in the %s theme, not the page's %A" sidebar.BackColor mode p.background)
            // The page's content has the same margin each side: the scroll bar stands in the right
            // one, where room kept for it beside the content made that margin the wider.
            controls form |> Seq.tryPick(function :? SettingsPage as page when page.Visible -> Some page | _ -> None) |> Option.iter(fun page ->
                let content = page.Controls |> Seq.cast<Control> |> Seq.find(fun c -> c :? TableLayoutPanel)
                let left,right = content.Left,page.ClientSize.Width-content.Right
                check (abs(left-right)<=1) (sprintf "The page's margins differ: %d on the left, %d on the right" left right))
            do
                use image = new Bitmap(sidebar.Width,sidebar.Height)
                sidebar.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                let rule = image.GetPixel(sidebar.Width-1,sidebar.Height/2)
                check (SystemInformation.HighContrast || rule.ToArgb()=p.border.ToArgb()) (sprintf "No rule stands between the sidebar and the page in the %s theme: %A" mode rule)
            // The open page in the selection fill alone, edge to edge: no accent bar beside it.
            let openPage = controls form |> Seq.find(fun c -> c :? Button && string c.Tag="nav-active")
            do
                use image = new Bitmap(openPage.Width,openPage.Height)
                openPage.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                let edge,shade = image.GetPixel(Dpi.scale 1,openPage.Height/2),image.GetPixel(openPage.Width-Dpi.scale 6,openPage.Height/2)
                check (edge.ToArgb()=p.selection.ToArgb() && shade.ToArgb()=p.selection.ToArgb())
                      (sprintf "The open page is %A at its edge and %A inside in the %s theme, not the selection fill" edge shade mode)
            use host = new Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                                Location=Point(-12000,-12000),Size=Size(Dpi.scale 260,Dpi.scale 100),BackColor=p.background)
            let toggle = new SettingsToggle(Location=Point(Dpi.scale 10,Dpi.scale 10),BackColor=p.background)
            host.Controls.Add toggle
            WinUserApi.ShowWindow(host.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
            Application.DoEvents()
            let shot () =
                let image = new Bitmap(toggle.Width,toggle.Height)
                toggle.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image
            let distance (a:Color) (b:Color) = max (abs(int a.R-int b.R)) (max (abs(int a.G-int b.G)) (abs(int a.B-int b.B)))
            do
                use off = shot()
                let inside = off.GetPixel(toggle.Width*3/4,toggle.Height/2)
                // The outline's top edge, drawn across a pixel row or two.
                let edge = [0..2] |> List.map(fun dy -> off.GetPixel(toggle.Width/2,(toggle.Height-Dpi.scale 20)/2+dy)) |> List.maxBy(fun c -> distance c p.background)
                check (distance inside p.background<16 && distance edge p.background>40)
                      (sprintf "The off switch is not an outline in the %s theme: inside %A, edge %A" mode inside edge)
            toggle.Checked <- true
            if SystemInformation.UIEffectsEnabled then
                check (toggle.KnobPosition<1.0f) (sprintf "The %s switch's knob jumped across instead of sliding" mode)
            let clock = Diagnostics.Stopwatch.StartNew()
            while toggle.KnobPosition<1.0f && clock.ElapsedMilliseconds<2000L do
                Threading.Thread.Sleep(10)
                Application.DoEvents()
            check (toggle.KnobPosition=1.0f) (sprintf "The %s switch's knob did not come to rest on" mode)
            do
                use on = shot()
                let fill = on.GetPixel(toggle.Width/4,toggle.Height/2)
                check (distance fill p.accent<24) (sprintf "The on switch is not filled in the %s accent: %A" mode fill)
            // Fields and buttons edged as WinUI's: a field's foot a strong line, the accent two
            // pixels deep while typed in; keyboard focus a ring in the text colour.
            let box = new TextBox(Text="Notepad")
            let field = new SettingsTextInput(box,Location=Point(Dpi.scale 10,Dpi.scale 50),Size=Size(Dpi.scale 120,Dpi.scale 32))
            let button = new SettingsActionButton(Text="OK",Location=Point(Dpi.scale 150,Dpi.scale 50),Size=Size(Dpi.scale 80,Dpi.scale 32))
            host.Controls.Add field
            host.Controls.Add button
            field.ApplyTheme()
            Application.DoEvents()
            let snap (c:Control) =
                let image = new Bitmap(c.Width,c.Height)
                c.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image
            do
                use rest = snap field
                // At rest no edge is stronger than another: a darker foot read as a stray rule.
                let foot,top = rest.GetPixel(field.Width/2,field.Height-1),rest.GetPixel(field.Width/2,0)
                check (distance foot top<12)
                      (sprintf "A field at rest has a line along one edge in the %s theme: foot %A, top %A" mode foot top)
                use resting = snap button
                let bottom,upper = resting.GetPixel(button.Width/2,button.Height-1),resting.GetPixel(button.Width/2,0)
                check (distance bottom upper<12)
                      (sprintf "A button at rest has a line along one edge in the %s theme: foot %A, top %A" mode bottom upper)
            host.Show()
            host.Activate()
            // Keyboard cues on, as after a Tab press: WM_UPDATEUISTATE, UIS_CLEAR of UISF_HIDEFOCUS.
            WinUserApi.SendMessage(host.Handle,0x0128,IntPtr((1 <<< 16) ||| 2),IntPtr.Zero) |> ignore
            box.Focus() |> ignore
            Application.DoEvents()
            check box.Focused (sprintf "The field did not take the keys in the %s theme" mode)
            do
                use typing = snap field
                let foot = typing.GetPixel(field.Width/2,field.Height-2)
                check (distance foot p.accent<40) (sprintf "A field typed in has no accent along its foot in the %s theme: %A" mode foot)
            button.Focus() |> ignore
            Application.DoEvents()
            do
                use focused = snap button
                let ring = focused.GetPixel(Dpi.scale 1,button.Height/2)
                check (distance ring p.text<60) (sprintf "A button with keyboard focus has no ring in the %s theme: %A" mode ring)
        (controls form |> Seq.find(fun c -> c :? Button && c.Text=tr Strings.Pages.general) :?> Button).PerformClick()
        api.setValue("tabThemeMode",box "dark")
        Application.DoEvents()
        // Opened from the sidebar, as a user would: the page is built hidden, then shown.
        do
            let navigate = controls form |> Seq.find(fun c -> c :? Button && c.Text=tr Strings.Pages.diagnostics) :?> Button
            navigate.PerformClick()
            Application.DoEvents()
            let all = controls support.control |> Seq.toList
            let links = all |> List.choose(function :? SettingsLink as link -> Some link | _ -> None)
            check (links.Length >= 3 && links |> List.forall(fun link -> link.Visible && link.Height > 0)) "Support links are missing"
            // Sliding the pointer across the tools and back onto one whose popup is still open
            // must neither throw nor leave several popups on screen.
            let tools = all |> List.choose(function :? SettingsIconButton as b -> Some b | _ -> None)
            let enter (c:Control) =
                typeof<Control>.GetMethod("OnMouseEnter",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(c,[|box EventArgs.Empty|]) |> ignore
            for tool in tools @ [List.last tools] do enter tool
            let popups = Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.GetType().Name="SettingsHelpPopup" && f.Visible) |> Seq.length
            check (popups=1) (sprintf "Hover popups stacked up: %d visible" popups)
            // The light theme shows the same popup, not the system tooltip, which has no arrow.
            api.setValue("tabThemeMode",box "light")
            Application.DoEvents()
            enter (List.head tools)
            let popup = Application.OpenForms |> Seq.cast<Form> |> Seq.tryFind(fun f -> f.GetType().Name="SettingsHelpPopup" && f.Visible)
            check popup.IsSome "The light theme shows no hover popup"
            // Below a target, or above one near the screen's bottom, the arrow reaches out at its middle.
            let area = Rectangle(0,0,1600,900)
            for target in [Rectangle(400,100,24,24);Rectangle(400,870,24,24)] do
                popup.Value.GetType().GetMethod("place",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).Invoke(popup.Value,[|box target;box area|]) |> ignore
                let below = popup.Value.Top>=target.Bottom
                check (below = (target.Top<450)) (sprintf "The hover popup for %A is on the wrong side" target)
                let middle = target.Left+target.Width/2-popup.Value.Left
                let edge = if below then 1 else popup.Value.Height-2
                check (popup.Value.Region.IsVisible(Point(middle,edge))) (sprintf "The hover popup for %A has no arrow at it" target)
                check (not (popup.Value.Region.IsVisible(Point(middle+Dpi.scale 20,edge)))) (sprintf "The hover popup's arrow misses %A" target)
                // The shadow sits over the popup and goes round its body: none of it over the
                // arrow, which it shaded, while it shows beside the arrow and outside the body.
                let halo = popup.Value.GetType().GetField("halo",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).GetValue(popup.Value) :?> SettingsPopupShadow option
                check halo.IsSome "The hover popup has no shadow"
                let body = popup.Value.GetType().GetProperty("Body",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).GetValue(popup.Value) :?> Rectangle
                let arrowRow = if below then body.Top-2 else body.Bottom+1
                check (not (halo.Value.Covers(Point(middle,arrowRow))) && halo.Value.Covers(Point(middle+Dpi.scale 20,arrowRow)) && halo.Value.Covers(Point(-1,body.Top+body.Height/2)))
                      (sprintf "The hover popup's shadow is over its arrow, or missing beside it, for %A" target)
            // Filled as the drop-down lists are, a shade off the cards beneath it, which in their
            // own colour it ran into; in either theme.
            for mode in ["light";"dark"] do
                api.setValue("tabThemeMode",box mode)
                Application.DoEvents()
                popup.Value.Invalidate()
                use image = new Bitmap(popup.Value.Width,popup.Value.Height)
                popup.Value.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                let body = popup.Value.GetType().GetProperty("Body",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic).GetValue(popup.Value) :?> Rectangle
                let fill = image.GetPixel(body.Left+Dpi.scale 4,body.Top+body.Height/2)
                let p = SettingsColors.current()
                check (fill.ToArgb()=p.hover.ToArgb() && p.hover.ToArgb()<>p.surface.ToArgb())
                      (sprintf "The hover popup is filled %A in the %s theme, not the drop-downs' %A" fill mode p.hover)
                // One line round it: the border on the shape's outermost pixels, the fill right
                // inside it, and the shadow starting where the shape ends, so the edge is not doubled.
                let y = body.Top+body.Height/2
                let edge,inside = image.GetPixel(0,y),image.GetPixel(1,y)
                check (edge.ToArgb()=SettingsSearchBox.Outline().ToArgb() && inside.ToArgb()=p.hover.ToArgb())
                      (sprintf "The hover popup's left edge is %A then %A in the %s theme, not its outline then its fill" edge inside mode)
                let right = image.GetPixel(body.Right-1,y)
                check (right.ToArgb()=SettingsSearchBox.Outline().ToArgb() && popup.Value.Region.IsVisible(Point(body.Right-1,y)) && not (popup.Value.Region.IsVisible(Point(body.Right,y))))
                      (sprintf "The hover popup's right edge is %A at %d in the %s theme, not its outline where its shape ends" right (body.Right-1) mode)
            api.setValue("tabThemeMode",box "dark")
            Application.DoEvents()
            for f in Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f.GetType().Name="SettingsHelpPopup") |> Seq.toList do f.Hide()
            (controls form |> Seq.find(fun c -> c :? Button && c.Text=tr Strings.Pages.general) :?> Button).PerformClick()
            Application.DoEvents()
        // A confirmation offers its action, Cancel, and switches for what else to clear.
        do
            use confirm = new SettingsAlertDialog(AlertKind.Warning,tr Strings.General.resetTitle,tr Strings.General.resetMessage,false,
                                                  tr Strings.General.resetConfirm,tr Strings.General.resetAlsoClear,
                                                  [Some SettingsViewType.ProgramSettings,tr Strings.Pages.appRules
                                                   Some SettingsViewType.LayoutSettings,tr Strings.Pages.workspaces + " + " + tr Strings.GroupTemplates.title],
                                                  StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),TopMost=false,ShowInTaskbar=false)
            confirm.Show()
            Application.DoEvents()
            let buttons = controls confirm |> Seq.filter(fun c -> c :? SettingsActionButton) |> Seq.toList
            check (buttons.Length=2 && controls confirm |> Seq.filter(fun c -> c :? SettingsToggle) |> Seq.length = 2
                   && confirm.Choices=[false;false] && confirm.CancelButton<>confirm.AcceptButton)
                  "Confirmation lacks its action, Cancel or switches"
        // The Alt+Tab switcher: the pointer finds the window under it, a choice is selected in its
        // own column alone, and ending a switch twice is harmless.
        do
            // Capture the selection at Show, not after startup has already repainted it.
            for style in ["Icons";"List";"Magic";"Wheel"] do
                for count in [0;1;2;3] do
                    for backward in [false;true] do
                        use input = new Control()
                        let deactivated,hovered,clicked = Event<unit>(),Event<int>(),Event<int>()
                        let selections = ResizeArray<int>()
                        let firstFrames = ResizeArray<int option>()
                        let mutable selected = None
                        let view = {new ITaskSwitchView with
                            member _.showGroupScope _ = ()
                            member _.showHints _ = ()
                            member _.beginSearch(_,_) = ()
                            member _.endSearch() = ()
                            member _.navigationSteps = 1,1
                            member _.replaceRows _ = ()
                            member _.show() = firstFrames.Add(selected)
                            member _.hide() = ()
                            member _.select index = selected <- Some index; selections.Add(index)
                            member _.inputControl = input
                            member _.deactivated = deactivated.Publish
                            member _.hovered = hovered.Publish
                            member _.clicked = clicked.Publish}
                        let handles = [for index in 1..count -> IntPtr(index)]
                        let action = TaskSwitchAction(List2(handles |> List.map(fun hwnd -> TaskWindowItem(hwnd,None))),
                                                      style,backward=backward,view=view)
                        try
                            let expected = if count=0 then None elif backward then Some(count-1) else Some(1%count)
                            check (Seq.toList firstFrames=[expected] && Seq.toList selections=Option.toList expected)
                                  "Switcher painted the current window before the opening chord's target"
                            if count>0 then
                                check (action.selectedHwnd=handles.[expected.Value]) "Opening chord advanced the choice twice"
                                action.switchPrev()
                                check (action.selectedHwnd=handles.[(expected.Value+1)%count]) "Repeated Alt+Tab skipped a window"
                                action.switchNext()
                                check (action.selectedHwnd=handles.[expected.Value]) "Reverse switching did not return to the initial choice"
                        finally action.switchEnd(true)
            // The window chosen is brought up by the desktop, so a split's tab comes up as its
            // click brings it, its other pane with it, rather than being set in front on its own.
            do
                use input = new Control()
                let mutable replacedSearchRows = 0
                let mutable filterRows = ignore
                let mutable displayedHints : string array = [||]
                let mutable shownGroupScope = false
                let mutable switcherHidden = false
                let view = {new ITaskSwitchView with
                    member _.showGroupScope enabled = shownGroupScope <- enabled
                    member _.showHints labels = displayedHints <- labels
                    member _.beginSearch(changed,_) = filterRows <- changed
                    member _.endSearch() = filterRows <- ignore
                    member _.navigationSteps = 1,1
                    member _.replaceRows _ = replacedSearchRows <- replacedSearchRows+1
                    member _.show() = ()
                    member _.hide() = switcherHidden <- true
                    member _.select _ = ()
                    member _.inputControl = input
                    member _.deactivated = Event<unit>().Publish
                    member _.hovered = Event<int>().Publish
                    member _.clicked = Event<int>().Publish}
                let activated = ResizeArray<IntPtr>()
                let activateAfterClose hwnd =
                    check switcherHidden "Switcher activated its target before dismissing the popup"
                    activated.Add hwnd
                let action = TaskSwitchAction(List2([TaskWindowItem(IntPtr 1,None);TaskWindowItem(IntPtr 2,None)]),"List",view=view,activate=activateAfterClose)
                action.switchEnd(false)
                check (Seq.toList activated=[IntPtr 2]) (sprintf "The switcher did not hand the window chosen to the desktop: %A" (Seq.toList activated))
                let grouped = TaskSwitchAction(List2([TaskWindowItem(1n,None);TaskWindowItem(2n,None)]),"List",view=view,activate=activated.Add,origin=1n,
                    groupWindows=(fun hwnd -> if hwnd=1n then [TaskWindowItem(1n,None);TaskWindowItem(3n,None)] else []))
                check (grouped.selectedHwnd=2n) "Opening Alt+Tab did not advance away from the active window"
                check (grouped.toggleGroup() && shownGroupScope && grouped.selectedHwnd=1n) "G did not expand the original active window group"
                grouped.switchPrev()
                check (grouped.selectedHwnd=3n) "Expanded group did not navigate its members"
                check (grouped.toggleGroup() && not shownGroupScope && grouped.selectedHwnd=2n) "G did not restore the parent selection"
                grouped.toggleGroup() |> ignore
                grouped.switchPrev()
                grouped.releaseAlt()
                check (activated.[activated.Count-1]=3n) "Alt release did not activate the selected group member"
                activated.RemoveAt(activated.Count-1)
                for style in ["List";"Icons";"Magic";"Wheel"] do
                    let targetGroup = TaskSwitchAction(List2([TaskWindowItem(1n,None);TaskWindowItem(2n,None)]),style,view=view,activate=ignore,origin=1n,
                        groupWindows=(fun hwnd -> if hwnd=2n then [TaskWindowItem(2n,None);TaskWindowItem(4n,None)] else []))
                    check (targetGroup.toggleGroup(target=true) && targetGroup.selectedHwnd=2n) "A did not enter the selected target's group"
                    targetGroup.switchPrev()
                    check (targetGroup.selectedHwnd=4n) "Target group did not expose its other windows"
                    check (targetGroup.toggleGroup(target=true) && targetGroup.selectedHwnd=2n) "A did not return to the parent selection"
                    check (not(targetGroup.toggleGroup())) "G incorrectly used the selected target instead of the original window"
                    targetGroup.switchEnd(true)
                let mutable remembered = true
                let resume origin backward =
                    TaskSwitchAction(List2([TaskWindowItem(9n,None);TaskWindowItem(origin,None)]),"List",view=view,activate=activated.Add,
                        origin=origin,backward=backward,startInGroup=remembered,scopeChanged=(fun value -> remembered <- value),
                        groupWindows=(fun hwnd -> if hwnd=9n then [] else [TaskWindowItem(1n,None);TaskWindowItem(3n,None);TaskWindowItem(2n,None)]))
                let resumed = resume 3n false
                check (shownGroupScope && resumed.selectedHwnd=2n) "Remembered group did not advance in tab order from the active window"
                resumed.switchEnd(true)
                let reverse = resume 1n true
                check (reverse.selectedHwnd=2n) "Remembered group did not wrap backwards"
                reverse.switchEnd(true)
                let fallback = resume 9n false
                check (remembered && not (fallback.toggleGroup())) "Ungrouped fallback erased the remembered scope"
                fallback.switchEnd(true)
                let leave = resume 2n false
                check (leave.toggleGroup() && not remembered) "Returning to all windows did not remember the scope"
                leave.switchEnd(true)
                // Turning off the shortcuts must not leave Alt+Tab confined to the last group.
                let mutable chosen = 0n
                let openSwitcher enabled =
                    TaskSwitchAction(List2([TaskWindowItem(1n,None);TaskWindowItem(2n,None)]),"List",view=view,
                        origin=1n,shortcutsEnabled=enabled,startInGroup=remembered,scopeChanged=(fun value -> remembered <- value),
                        groupWindows=(fun hwnd -> [TaskWindowItem(hwnd,None);TaskWindowItem(3n,None)]),
                        search=(fun () -> fun _ -> []),activate=(fun hwnd -> chosen <- hwnd))
                let before = openSwitcher true
                check (before.toggleGroup() && remembered) "G did not remember the group before disabling shortcuts"
                before.switchEnd(true)
                let disabled = openSwitcher false
                check (not shownGroupScope && not remembered && disabled.selectedHwnd=2n) "Disabled shortcuts kept the previous group"
                check (not (disabled.toggleGroup()) && not (disabled.toggleGroup(target=true))) "G or A entered a group with shortcuts disabled"
                check (not (disabled.enterHints("123"))) "F entered hint mode with shortcuts disabled"
                disabled.enterSearch()
                disabled.releaseAlt()
                check (chosen=2n) "Q trapped Alt+Tab in search with shortcuts disabled"
                let restored = openSwitcher true
                check (not shownGroupScope && restored.toggleGroup(target=true)) "Re-enabling shortcuts restored a stale group or lost A"
                restored.switchEnd(true)
                let follow = TaskSwitchAction(List2([for i in 1..5 -> TaskWindowItem(nativeint i,None)]),"List",view=view,activate=activated.Add)
                check (follow.enterHints("AS")) "F did not enter hint mode"
                check (displayedHints = [|"AA";"AS";"SA";"SSA";"SSS"|]) "Switcher did not keep the earliest hints short at the two-key capacity boundary"
                follow.releaseAlt()
                check (follow.hintKey(int Keys.S) && follow.hintKey(int Keys.S) && follow.hintKey(int Keys.S)) "Multi-key hint was not handled"
                check (activated.[activated.Count-1]=5n) "Hint did not activate its window after Alt was released"
                activated.RemoveAt(activated.Count-1)
                let cancelHints = TaskSwitchAction(List2([TaskWindowItem(1n,None)]),"Icons",view=view,activate=activated.Add)
                let down,up = Bemo.WindowMessages.WM_KEYDOWN,Bemo.WindowMessages.WM_KEYUP
                let alt,injected = LlKeyboardHookFlags.LLKHF_ALTDOWN,LlKeyboardHookFlags.LLKHF_INJECTED
                use shortcutQueue = new SwitchInputQueue()
                let mutable hintReads = 0
                let hints = SwitchShortcutKeys(cancelHints,(fun () -> hintReads <- hintReads+1; "123"),shortcutQueue)
                let ctrl = int Keys.LControlKey
                let wasDown = KeyGestureRouting.wasDown
                try
                    KeyGestureRouting.wasDown <- fun vk _ -> vk=int Keys.F
                    check (hints.Handle(down,int Keys.F,alt)=None && hints.Handle(up,int Keys.F,0)=None)
                          "The popup took over an F pressed before its hook was installed"
                finally KeyGestureRouting.wasDown <- wasDown
                check (hints.Handle(down,ctrl,0)=None && hints.Handle(WindowMessages.WM_SYSKEYDOWN,int Keys.F,alt)=Some 1)
                      "The switcher took Ctrl or did not show hints"
                check (hintReads=0) "The keyboard callback loaded or drew hints"
                Application.DoEvents()
                check (hintReads=1) "The queued hint action was lost"
                // Windows may already have seen the first press. Taking a repeat would also
                // take the release, even if the switcher closed before it arrived.
                for modifier in [Keys.LControlKey;Keys.RControlKey;Keys.ControlKey;Keys.LShiftKey;Keys.RShiftKey;Keys.ShiftKey
                                 Keys.LMenu;Keys.RMenu;Keys.Menu;Keys.LWin;Keys.RWin] do
                    check (not (cancelHints.hintKey(int modifier)) && hints.Handle(down,int modifier,alt)=None &&
                           hints.Handle(down,int modifier,injected)=None && hints.Handle(up,int modifier,injected)=None)
                          (sprintf "Hints took %A and its eventual release" modifier)
                cancelHints.releaseAlt()
                check (not (cancelHints.hintKey(int Keys.CapsLock)) && not cancelHints.browsingWithoutAlt)
                    "CapsLock must reach the remapper before its Escape cancels hints"
                check (cancelHints.hintKey(int Keys.Escape) && cancelHints.browsingWithoutAlt && cancelHints.enterHints("123") && Seq.toList activated=[2n])
                      "Esc in hint mode should leave the current window active"
                cancelHints.switchEnd(true)
                check (not hints.Finished && hints.Handle(up,ctrl,0)=None && hints.Handle(up,int Keys.F,injected)=None &&
                       hints.Handle(WindowMessages.WM_SYSKEYUP,int Keys.F,0)=Some 1 && hints.Finished)
                      "After closing, the switcher must pass Ctrl up and wait only for the original F release"
                let pair = List2([TaskWindowItem(1n,None);TaskWindowItem(2n,None)])
                let pick = TaskSwitchAction(pair,"List",view=view,activate=activated.Add)
                let rapid = SwitchShortcutKeys(pick,(fun () -> "123"),shortcutQueue)
                shortcutQueue.PostSwitch ignore
                check (rapid.Handle(down,int Keys.F,alt)=Some 1 && rapid.Handle(up,int Keys.F,alt)=Some 1)
                      "F leaked before the queued hints were drawn"
                shortcutQueue.ReleaseAlt pick.releaseAlt
                check (rapid.Handle(down,int Keys.D1,0)=Some 1 && rapid.Handle(up,int Keys.D1,0)=Some 1 &&
                       Seq.toList activated=[2n]) "A rapid hint leaked or activated a window inside the hook"
                Application.DoEvents()
                check (rapid.Finished && Seq.toList activated=[2n;1n]) "Releasing Alt between F and the hint broke input order"
                activated.RemoveAt(activated.Count-1)
                let lookups = ResizeArray<nativeint>()
                let groups = TaskSwitchAction(pair,"List",view=view,activate=activated.Add,origin=1n,groupMembers=set [1n;2n],
                                  groupWindows=(fun hwnd -> lookups.Add hwnd; pair.list))
                let scopeKeys = SwitchShortcutKeys(groups,(fun () -> "123"),shortcutQueue)
                check (scopeKeys.Handle(down,int Keys.T,alt)=None && scopeKeys.Handle(up,int Keys.T,0)=None)
                      "The switcher still took over T after moving the group shortcut to A"
                for vk in [Keys.G;Keys.G;Keys.A;Keys.A] do
                    check (scopeKeys.Handle(down,int vk,alt)=Some 1 && scopeKeys.Handle(up,int vk,0)=Some 1)
                          "The switcher passed a group shortcut"
                check (lookups.Count=0) "A group was queried inside the hook"
                Application.DoEvents()
                check (Seq.toList lookups=[1n;2n] && not shownGroupScope) "Queued G and A used the wrong group or order"
                scopeKeys.Handle(down,int Keys.G,alt) |> ignore
                groups.switchEnd(true)
                Application.DoEvents()
                check (lookups.Count=2 && scopeKeys.Handle(up,int Keys.G,0)=Some 1 && scopeKeys.Finished)
                      "A closed popup ran queued work or leaked its final release"
                // Only one of the two anchors belongs to a group. Either key must
                // still leave that group before the queued entry has been drawn.
                for origin,target,enter,leave in [1n,2n,Keys.G,Keys.A;2n,1n,Keys.A,Keys.G] do
                    let items = List2([TaskWindowItem(origin,None);TaskWindowItem(target,None)])
                    let mixed = TaskSwitchAction(items,"List",view=view,activate=ignore,origin=origin,groupMembers=set [1n;3n],
                                  groupWindows=(fun hwnd -> if hwnd=1n then [TaskWindowItem(1n,None);TaskWindowItem(3n,None)] else []))
                    let bindings = SwitchShortcutKeys(mixed,(fun () -> "123"),shortcutQueue)
                    let tap key =
                        let press = bindings.Handle(down,int key,alt)
                        let release = bindings.Handle(up,int key,0)
                        check (press=release) "Mixed group navigation split a press and its release"
                        press.IsSome
                    check (not (tap leave) && tap enter && tap leave) "A quick G/A pair used stale group membership"
                    Application.DoEvents()
                    check (not shownGroupScope && mixed.selectedHwnd=target) "A quick G/A pair stayed in group scope"
                    mixed.switchEnd(true)
                let browse = TaskSwitchAction(pair,"List",view=view,activate=activated.Add,search=(fun () -> fun _ -> [{window=TaskWindowItem(3n,None);title="Matched";highlights=[]}]))
                let rowsBeforeSearch = replacedSearchRows
                let chord = SwitchShortcutKeys(browse,(fun () -> "123"),shortcutQueue)
                let key message vk altDown = chord.Handle(message,int vk,if altDown then alt else 0)
                check ((key down Keys.Q false).IsNone && (key down Keys.Space true).IsNone) "Search intercepted an unrelated key"
                check ((key down Keys.Q true).IsNone && (key up Keys.Q false).IsNone)
                      "Holding Q then adding Alt stole the repeat or release"
                check (key down Keys.Q true=Some 1 && key down Keys.Q true=Some 1 && key up Keys.Q false=Some 1)
                      "A competing hotkey could receive the mapped Q press, repeat or release"
                check ((key down Keys.Q false).IsNone && (key up Keys.Q false).IsNone) "Typing Q after the shortcut remained intercepted"
                Application.DoEvents()
                check (replacedSearchRows=rowsBeforeSearch && browse.selectedHwnd=2n) "Entering search rebuilt the stack or reset its selection"
                filterRows ""
                check (browse.selectedHwnd=2n) "Empty search moved the selection to the first card"
                browse.releaseAlt()
                check (Seq.toList activated=[2n]) "Releasing Alt after entering search activated the browsing selection"
                filterRows "match"
                check (browse.selectedHwnd=3n) "Inline search did not select the matching group member"
                check (key down Keys.Q true=Some 1 && key down Keys.Q true=Some 1 && key up Keys.Q false=Some 1)
                    "Returning from search leaked the Q chord"
                Application.DoEvents()
                browse.releaseAlt()
                check (browse.browsingWithoutAlt && browse.selectedHwnd=2n && Seq.toList activated=[2n])
                    "The second Alt+Q did not return to the original selection"
                key down Keys.Q true |> ignore
                key up Keys.Q false |> ignore
                Application.DoEvents()
                filterRows "match"
                browse.switchEnd(false)
                check (Seq.toList activated=[2n;3n]) "Enter activated a stale browsing selection"
            do
                let area = Rectangle(-2560,0,2560,1380)
                let control = TaskSwitchListControl(List2(),workArea=area)
                let tree = (control :> ITaskSwitchListControl).control :?> SettingsTreeList
                for index in 1..3 do tree.Roots.Add(TreeListItem(sprintf "Window %d" index))
                tree.Rebuild()
                let switcher = TaskSwitchForm(control,workArea=area)
                use switcherForm = Control.FromHandle(switcher.hwnd) :?> Form
                check (area.Contains switcherForm.Bounds) "Alt+Tab ignored the captured monitor while building its list"
                let bounds = (tree.RowBounds tree.Roots.[0]).Value
                check (tree.Left+bounds.Left=switcherForm.ClientSize.Width-tree.Left-bounds.Right)
                      "The vertical switcher's rows have uneven side padding"
                let layout = typeof<SettingsTreeList>.GetMethod("nameLayout",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                let measure() = layout.Invoke(tree,[|box tree.Roots.[0];box 0;box 0|]) :?> (Rectangle * Rectangle)
                let adjustedIcon,adjustedText = measure()
                tree.IconOffsetY <- 0
                let centeredIcon,centeredText = measure()
                tree.IconOffsetY <- 1
                check (adjustedIcon.Y=centeredIcon.Y+Dpi.scale 1 && adjustedText=centeredText)
                      "Switcher icon adjustment moved the text or ignored DPI"
                tree.SelectedItem <- tree.Roots.[0]
                use selectedImage = new Bitmap(tree.Width,tree.Height)
                tree.DrawToBitmap(selectedImage,Rectangle(Point.Empty,selectedImage.Size))
                let palette = SettingsColors.current()
                let selectedColor = palette.selection
                check (selectedImage.GetPixel(tree.Width/2,Dpi.scale 5).ToArgb()=selectedColor.ToArgb())
                      "Alt+Tab selection differs from the shared list theme"
                let row = Dpi.scale tree.RowHeight
                check (control.IndexAt(Point(Dpi.scale 40,row*2+row/2))=Some 2 && control.IndexAt(Point(Dpi.scale 40,row/2))=Some 0)
                      "List rows are not where the pointer finds them"
                check (control.IndexAt(Point(Dpi.scale 40,row*3+row/2)).IsNone) "Space below the list picks a window"
            let windows = [ for title in ["Inbox - Mail";"Project plan.docx - Word";"WindowTabs - Visual Studio"] ->
                              new Form(Text=title,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false) ]
            try
                let originalTitles = windows |> List.map(fun window -> window.Text)
                windows.[0].Text <- "Home - File Explorer"
                windows.[1].Text <- "Home - File Explorer"
                let duplicateTargets = ResizeArray<IntPtr>()
                let duplicateView = TaskSwitchIconView(List2([TaskWindowItem(windows.[0].Handle,None);TaskWindowItem(windows.[1].Handle,None)])) :> ITaskSwitchView
                let duplicateAction = TaskSwitchAction(List2([TaskWindowItem(windows.[0].Handle,None);TaskWindowItem(windows.[1].Handle,None)]),"Icons",view=duplicateView,activate=duplicateTargets.Add)
                duplicateAction.releaseAlt()
                check (Seq.toList duplicateTargets=[windows.[1].Handle]) "Same-title windows were not selected by their distinct handles"
                List.iter2(fun (window:Form) title -> window.Text <- title) windows originalTitles
                let items count = List2([ for index in 0..count-1 -> TaskWindowItem(windows.[index%windows.Length].Handle,(if index=1 then Some(GroupOfApps []) else None)) ])
                for style in ["Icons";"List";"Magic";"Wheel"] do
                    let browsing = items 2
                    let members hwnd =
                        if hwnd=windows.[1].Handle then [TaskWindowItem(hwnd,None);TaskWindowItem(windows.[2].Handle,None)]
                        else []
                    let grouped = TaskSwitchAction(browsing,style,groupWindows=members,activate=ignore)
                    try
                        use queue = new SwitchInputQueue()
                        let keys = SwitchShortcutKeys(grouped,(fun () -> "ABC"),queue)
                        let pressA() =
                            check (keys.Handle(Bemo.WindowMessages.WM_SYSKEYDOWN,int Keys.A,LlKeyboardHookFlags.LLKHF_ALTDOWN)=Some 1 &&
                                   keys.Handle(Bemo.WindowMessages.WM_SYSKEYUP,int Keys.A,LlKeyboardHookFlags.LLKHF_UP)=Some 1)
                                  (style+" did not handle both edges of A")
                            Application.DoEvents()
                        pressA()
                        grouped.switchPrev()
                        check (grouped.selectedHwnd=windows.[2].Handle) (style+" did not cycle inside the selected group after A")
                        pressA()
                        grouped.switchPrev()
                        check (grouped.selectedHwnd=windows.[0].Handle) (style+" did not return to all windows after A")
                    finally grouped.switchEnd(true)
                    let view =
                        if style="List" then TaskSwitchForm(TaskSwitchListControl(browsing),search=ignore) :> ITaskSwitchView
                        elif style="Wheel" then TaskSwitchWheelView(browsing) :> ITaskSwitchView
                        else TaskSwitchIconView(browsing,search=ignore,magic=(style="Magic")) :> ITaskSwitchView
                    let entries = windows |> List.map(fun w -> { TabSearch.create w.Handle w.Text w.Text "" with group=1 })
                    let search() = TabSearch.switcherResults entries
                    check ((search() "Studio" |> List.map(fun row -> row.title))=[windows.[2].Text]) "Alt+Tab appended a group label to a window title"
                    check ((search() "Studio").Head.highlights=[windows.[2].Text.IndexOf("Studio"),6]) "Switcher results lost the title match"
                    let accepted = ResizeArray<IntPtr>()
                    let action = TaskSwitchAction(browsing,style,view=view,activate=accepted.Add,search=search)
                    try
                        use host = view.inputControl.FindForm()
                        let before = host.Handle,host.Bounds
                        let contentTop = view.inputControl.PointToScreen(Point.Empty).Y
                        check (action.moveArrow Keys.Left && action.selectedHwnd=windows.[0].Handle) "Left did not select the preceding window while browsing"
                        action.enterSearch()
                        action.releaseAlt()
                        Application.DoEvents()
                        settleSwitcherResize()
                        let searchBounds = host.Bounds
                        let findSearchInput() =
                            let inHost = controls host |> Seq.tryPick(function :? TextBox as t -> Some t | _ -> None)
                            match inHost with
                            | Some t -> t
                            | None ->
                                Application.OpenForms
                                |> Seq.cast<Form>
                                |> Seq.pick(fun f -> controls f |> Seq.tryPick(function :? TextBox as t -> Some t | _ -> None))
                        let input = findSearchInput()
                        let searchHost = input.FindForm()
                        if style="List" || style="Icons" then
                            check (host.Bounds=snd before) (style+" moved or resized the main switcher when opening Alt+Q")
                            check (searchHost<>host && searchHost.Bottom=host.Top-Dpi.scale 8)
                                  (style+" search popup did not float cleanly above the switcher")
                        check input.Focused (style+" did not give its search field keyboard focus")
                        check (searchHost.PointToClient(input.PointToScreen(Point.Empty)).Y < searchHost.ClientSize.Height) "The search field was not visible inside its host"
                        let field = input.Parent
                        if style="Icons" || style="List" then
                            use pixels = new Bitmap(field.Width,field.Height)
                            field.DrawToBitmap(pixels,field.ClientRectangle)
                            check (pixels.GetPixel(2,2).ToArgb()=input.BackColor.ToArgb())
                                  (style+" search header does not match its editor")
                        let left = searchHost.PointToClient(field.PointToScreen(Point.Empty)).X
                        check (left>0 && left=searchHost.ClientSize.Width-left-field.Width) "The search divider must have equal insets"
                        // Wheel Up/Down switch rings. This view has no group members.
                        let downIndex = if style="Wheel" then 0 else 1
                        for key,index in [Keys.Down,downIndex;Keys.Up,0;Keys.Right,1;Keys.Left,0] do
                            let args = KeyEventArgs(key)
                            typeof<Control>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(input,[|box args|]) |> ignore
                            check (args.SuppressKeyPress && action.selectedHwnd=windows.[index].Handle) (sprintf "%s search selection was wrong after %A" style key)
                        check (action.selectedHwnd=windows.[0].Handle) "An empty search should keep the browsing selection"
                        input.Text <- "absent"
                        input.Text <- "Studio"
                        if style="Magic" then settleSwitcherResize()
                        check (host.Visible && host.Handle=fst before && host.Bounds=searchBounds && action.selectedHwnd=windows.[2].Handle)
                              "Search did not filter in the original Alt+Tab window"
                        action.toggleSearch()
                        action.releaseAlt()
                        Application.DoEvents()
                        settleSwitcherResize()
                        check (input.IsDisposed && (searchHost=host || searchHost.IsDisposed) && host.Visible && host.Bounds=snd before && action.selectedHwnd=windows.[0].Handle && accepted.Count=0)
                            (sprintf "%s did not restore browsing after Alt+Q" style)
                        action.toggleSearch()
                        Application.DoEvents()
                        let reopened = findSearchInput()
                        check (reopened.Text="") "Reopening search retained the previous query"
                        reopened.Text <- "Studio"
                        if style="Magic" then settleSwitcherResize()
                        action.switchEnd(false)
                        check (Seq.toList accepted=[windows.[2].Handle]) "Inline search activated a different window"
                    finally action.switchEnd(true)
                let plain = TaskSwitchIconView(List2([TaskWindowItem(windows.Head.Handle,None)]))
                let grouped = TaskSwitchIconView(List2([TaskWindowItem(windows.Head.Handle,Some(GroupOfApps []))]))
                try
                    use before = plain.Render()
                    use after = grouped.Render()
                    let changedRows =
                        [for y in 0..after.Height-1 do
                            if seq {0..after.Width-1} |> Seq.exists(fun x -> before.GetPixel(x,y).ToArgb()<>after.GetPixel(x,y).ToArgb()) then yield y]
                    let iconBottom = Dpi.scale 20+(Dpi.scale 96-Dpi.scale 64)/2+Dpi.scale 64
                    check (not changedRows.IsEmpty) "Horizontal switcher has no group badge"
                    check (List.max changedRows<iconBottom) "Horizontal switcher's group badge hangs below its app icon"
                finally
                    (plain :> ITaskSwitchView).hide()
                    (grouped :> ITaskSwitchView).hide()
                // A group with another app's tab shows that app's icon after the front one, as its
                // taskbar button does, not the WindowTabs badge.
                let mixed = TaskSwitchIconView(List2([TaskWindowItem(windows.Head.Handle,Some(GroupOfApps [windows.[1].Handle]))]))
                let badged = TaskSwitchIconView(List2([TaskWindowItem(windows.Head.Handle,Some(GroupOfApps []))]))
                try
                    use corner = mixed.Render()
                    use badge = badged.Render()
                    let differs = seq { for y in 0..corner.Height-1 do for x in 0..corner.Width-1 -> corner.GetPixel(x,y)<>badge.GetPixel(x,y) }
                    check (Seq.exists id differs) "A group of two apps shows the WindowTabs badge in Alt+Tab instead of the other app's icon"
                finally
                    (mixed :> ITaskSwitchView).hide()
                    (badged :> ITaskSwitchView).hide()
                for i,window in List.indexed windows do
                    window.Location <- Point(100+i*30,100+i*30)
                    window.Size <- Size(900,600)
                    window.BackColor <- [|Color.SlateBlue;Color.Teal;Color.DarkSlateGray|].[i]
                    window.Controls.Add(new Label(Text=window.Text,Dock=DockStyle.Fill,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleCenter))
                    window.Show()
                settleSwitcherResize()
                do
                    use sample = new Bitmap(24,24)
                    use paint = Graphics.FromImage(sample)
                    paint.Clear(Color.Coral)
                    let hwnd = windows.Head.Handle
                    MagicPreviewCache.save hwnd (MagicPreviewCache.identity hwnd) sample
                    use cached = MagicPreviewCache.load hwnd |> Option.get
                    check (cached.GetPixel(5,5).ToArgb()=Color.Coral.ToArgb()) "Magic preview was not retained for reopening"
                    cached.SetPixel(5,5,Color.Blue)
                    use independent = MagicPreviewCache.load hwnd |> Option.get
                    check (independent.GetPixel(5,5).ToArgb()=Color.Coral.ToArgb()) "Magic popup mutates the shared cached bitmap"
                    use temporary = new Form()
                    let expired = temporary.Handle
                    MagicPreviewCache.save expired (MagicPreviewCache.identity expired) sample
                    temporary.Dispose()
                    check ((MagicPreviewCache.load expired).IsNone) "Magic retains a destroyed window preview"
                do
                    // Single-pixel strokes reveal a second resize, even on a stationary card.
                    use pattern = new Bitmap(Dpi.scale 320,Dpi.scale 360)
                    do
                        use g = Graphics.FromImage(pattern)
                        g.Clear(Color.White)
                        for x in 0..2..pattern.Width-1 do g.DrawLine(Pens.Navy,x,0,x,pattern.Height-1)
                    let nativePreview count selected =
                        let hwnd = windows.[selected%windows.Length].Handle
                        MagicPreviewCache.save hwnd (MagicPreviewCache.identity hwnd) pattern
                        let hand = TaskSwitchIconView(items count,magic=true,workArea=Rectangle(0,0,Dpi.scale 2048,Dpi.scale 1104))
                        let view = hand :> ITaskSwitchView
                        try
                            view.select selected
                            use image = hand.Render()
                            let heading = hand.CardIconCenter selected
                            let x,y = heading.X+Dpi.scale 100,heading.Y+Dpi.scale 120
                            let pixel x y = image.GetPixel(x,y).ToArgb()
                            let first,second = pixel x y,pixel (x+1) y
                            check (Set.ofList [first;second]=Set.ofList [Color.White.ToArgb();Color.Navy.ToArgb()] &&
                                   [0..31] |> List.forall(fun i -> pixel (x+i) y=(if i%2=0 then first else second)))
                                  "A raised Magic preview blurred the window's single-pixel strokes"
                            let rows = [0..image.Height-1] |> List.filter(fun row -> pixel x row=first && pixel (x+1) row=second)
                            let columns = [0..image.Width-2] |> List.filter(fun col ->
                                let a,b = pixel col y,pixel (col+1) y
                                (a=first && b=second) || (a=second && b=first))
                            Size(columns.Length+1,rows.Length)
                        finally
                            view.hide()
                            MagicPreviewCache.forget hwnd
                    let single = nativePreview 1 0
                    let previewHeight = Dpi.scale 370-Dpi.scale 72-Dpi.scale 18-Dpi.scale 44
                    check (single.Height>=int(float32 previewHeight*MagicCardLayout.focusScale)-Dpi.scale 5)
                          "The Magic preview has recessed shadows along the paper seams"
                    // Check upright middle cards in a dense row and the second of two rows.
                    check (nativePreview 19 9=single && nativePreview 42 31=single)
                          "Magic changed the native preview area when more windows joined the hand"
                do
                    let many = [for _ in 1..20 -> new Form()]
                    try
                        let crop = MagicCardLayout.previewSource (Size(3840,2160)) (Size(268,308))
                        use sample = new Bitmap(int(Math.Ceiling(float crop.Width)),int(Math.Ceiling(float crop.Height)))
                        for window in many do MagicPreviewCache.save window.Handle (MagicPreviewCache.identity window.Handle) sample
                        for window in many do
                            match MagicPreviewCache.load window.Handle with
                            | Some image -> image.Dispose()
                            | None -> failwith "Ordinary Magic preview sets evict one another before reopening"
                    finally for window in many do window.Dispose()
                do
                    let watch = Diagnostics.Stopwatch.StartNew()
                    let crowded = TaskSwitchIconView(items 60,magic=true)
                    let view = crowded :> ITaskSwitchView
                    try
                        view.select 1
                        use frame = crowded.Render()
                        printfn "Magic 60-card first render: %.2f ms" watch.Elapsed.TotalMilliseconds
                        if crowded.HasDeferredCards then
                            use before = frame.Clone() :?> Bitmap
                            crowded.Render(target=frame,omitSelection=true) |> ignore
                            for i in 3..59 do
                                let p = crowded.CardIconCenter i
                                check (frame.GetPixel(p.X,p.Y)=before.GetPixel(p.X,p.Y))
                                      "A deferred Magic preview appeared just as the hand started fading"
                        watch.Restart()
                        for i in 2..13 do
                            view.select i
                            crowded.Render(target=frame) |> ignore
                        printfn "Magic 60-card selection: %.2f ms/frame" (watch.Elapsed.TotalMilliseconds/12.0)
                        view.select 59
                        crowded.Render(target=frame) |> ignore
                        let mutable attempts = 0
                        while crowded.HasDeferredCards && attempts<60 do
                            crowded.Render(target=frame) |> ignore
                            attempts <- attempts+1
                        check (not crowded.HasDeferredCards) "A crowded Magic hand stopped filling its cards"
                        // Also exercise a narrow repaint once every face has been cached.
                        view.select 58
                        crowded.Render(target=frame) |> ignore
                        use reference = crowded.Render()
                        reference.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","magic-tiers.png"))
                        let _,stride = view.navigationSteps
                        if stride>1 then
                            check (stride<60) "Magic navigation skipped the whole fan"
                            for selected in [58;0;30;59] do
                                view.select selected
                                for i in 0..59 do
                                    let corner = crowded.CardIconCenter i
                                    check (Rectangle(Point.Empty,frame.Size).Contains corner && crowded.IndexAt(corner)=Some i)
                                          (sprintf "Magic card %d lost its clickable icon at %A (stride %d, selected %d)" i corner stride selected)
                        for y in 0..17..frame.Height-1 do
                            for x in 0..17..frame.Width-1 do
                                check (frame.GetPixel(x,y)=reference.GetPixel(x,y)) "A crowded Magic hand left stale pixels after selection"
                        let small = TaskSwitchIconView(items 2,magic=true)
                        let smallView = small :> ITaskSwitchView
                        try
                            let initialWidth = small.Size.Width
                            let all = (items 60).list |> List.map(fun window -> {window=window;title="Window";highlights=[]})
                            small.ReplaceSelected(all,35)
                            check (small.Size.Width>=initialWidth && small.IndexAt(small.CardIconCenter 35)=Some 35)
                                  "Expanding a small Magic group lost the chosen window"
                        finally smallView.hide()
                    finally view.hide()
                    check (MagicCardLayout.handoffOrder 6 3 1 1.0f=[0;2;1;3;4;5] &&
                           MagicCardLayout.handoffOrder 6 3 4 1.0f=[0;1;2;3;5;4] &&
                           MagicCardLayout.handoffOrder 5 3 3 1.0f=[0;1;2;4;3])
                          "The active Magic card must lead its own row without covering later rows"
                    let tiered,tieredCount =
                        let candidate = TaskSwitchIconView(items 24,magic=true)
                        if ((candidate :> ITaskSwitchView).navigationSteps |> snd)>1 then candidate,24
                        else
                            (candidate :> ITaskSwitchView).hide()
                            TaskSwitchIconView(items 60,magic=true),60
                    let tieredView = tiered :> ITaskSwitchView
                    let _,tieredStride = tieredView.navigationSteps
                    let waitMotion (ms:int64) =
                        let sw = Diagnostics.Stopwatch.StartNew()
                        while sw.ElapsedMilliseconds<ms do
                            Application.DoEvents()
                            Threading.Thread.Sleep(5)
                    try
                        tieredView.show()
                        if tieredStride>2 && SystemInformation.IsMenuAnimationEnabled then
                            use beforeSameRow = tiered.Render()
                            let beforeCenter = tiered.CardIconCenter 0
                            let beforeNeighbour = tiered.CardIconCenter 1
                            let beforeTarget = tiered.CardIconCenter 2
                            tieredView.select 2
                            let immediateCenter = tiered.CardIconCenter 0
                            use immediateSameRow = tiered.Render()
                            check (immediateCenter=beforeCenter) "Multi-row horizontal shift snapped immediately on select"
                            check (tiered.CardIconCenter 1=beforeNeighbour && tiered.CardIconCenter 2=beforeTarget)
                                  "Selecting the next Magic card moved its heading to the other edge"
                            check (seq {for y in 0..4..immediateSameRow.Height-1 do for x in 0..4..immediateSameRow.Width-1 do yield immediateSameRow.GetPixel(x,y)<>beforeSameRow.GetPixel(x,y)} |> Seq.exists id)
                                  "Multi-row selection delayed immediate highlight feedback"
                            waitMotion 50L
                            use midSameRow = tiered.Render()
                            check (seq {for y in 0..4..midSameRow.Height-1 do for x in 0..4..midSameRow.Width-1 do yield midSameRow.GetPixel(x,y)<>immediateSameRow.GetPixel(x,y)} |> Seq.exists id)
                                  "Multi-row card animation stalled during early frames"
                            waitMotion 280L
                            check (tiered.CardIconCenter 0<>immediateCenter) "Multi-row same-row card never slid into its resting slot"
                            let crossIndex = min (tieredCount-1) tieredStride
                            let beforeBelow = tiered.CardIconCenter crossIndex
                            tieredView.select crossIndex
                            let immediateBelow = tiered.CardIconCenter crossIndex
                            use immediateCross = tiered.Render()
                            check (immediateBelow=beforeBelow) "Multi-row tier expansion snapped vertically on select"
                            waitMotion 50L
                            use midCross = tiered.Render()
                            check (seq {for y in 0..4..midCross.Height-1 do for x in 0..4..midCross.Width-1 do yield midCross.GetPixel(x,y)<>immediateCross.GetPixel(x,y)} |> Seq.exists id)
                                  "Multi-row tier expansion did not animate smoothly"
                            waitMotion 280L
                            let settledBelow = tiered.CardIconCenter crossIndex
                            check (settledBelow<>immediateBelow) "Multi-row tier expansion never settled into its active pose"
                            use settledFrame = tiered.Render()
                            use cleanCross = new Bitmap(settledFrame.Width,settledFrame.Height,settledFrame.PixelFormat)
                            ignore (tiered.Render(target=cleanCross))
                            for y in 0..17..settledFrame.Height-1 do
                                for x in 0..17..settledFrame.Width-1 do
                                    check (settledFrame.GetPixel(x,y)=cleanCross.GetPixel(x,y)) "Multi-row animated selection left stale pixels after settling"
                    finally tieredView.hide()
                for w,h,count in [800,600,12;800,600,60;1024,768,12;1024,768,24;1280,720,12;1920,1080,12;2048,1104,13;2048,1104,22;2048,1104,23;2048,1104,44] do
                    let area = Rectangle(0,0,Dpi.scale w,Dpi.scale h)
                    let hand = TaskSwitchIconView(items count,magic=true,workArea=area)
                    let view = hand :> ITaskSwitchView
                    try
                        check (hand.Size.Width<=area.Width && hand.Size.Height<=area.Height) "Magic hand grew outside the work area"
                        if w=2048 && count<=22 then
                            check (snd view.navigationSteps=1) "The Magic hand wrapped before using the exposed icon strips"
                        if count=22 then
                            view.select 1
                            let middle = hand.CardIconCenter (count/2)
                            for index in [0;count-1] do
                                let edge = hand.CardIconCenter index
                                check (edge.Y>middle.Y && edge.Y-middle.Y<=Dpi.scale 26)
                                      "The outer Magic headings should follow a shallow arc"
                            for index in [0;count/2;count-1] do
                                view.select ((index+1)%count)
                                let rest = hand.CardIconCenter index
                                view.select index
                                let travel = rest.Y-(hand.CardIconCenter index).Y
                                check (travel>=Dpi.scale 42 && travel<=Dpi.scale 55)
                                      "The Magic heading should lift a short distance from its own slot across the fan"
                        if count=44 then
                            check (snd view.navigationSteps=22) "A dense Magic hand should fill two rows before opening a third"
                        if count=23 then
                            check (snd view.navigationSteps=12) "The second Magic row did not balance with the first"
                            view.select 4
                            let resting = hand.CardIconCenter 5
                            view.select 5
                            let raised = hand.CardIconCenter 5
                            let draw = resting.X-raised.X
                            let clearance = (hand.CardIconCenter 6).X-raised.X
                            check (draw>=Dpi.scale 24 && draw<=(MagicCardLayout.cardSize area.Size).Width*2/3 &&
                                   clearance>=Dpi.scale 265 && clearance<=Dpi.scale 285 &&
                                   resting.Y-raised.Y>=Dpi.scale 30 && resting.Y-raised.Y<=Dpi.scale 38)
                                  "A tiered Magic card must draw out from under its neighbour and rise"
                            check (raised.Y>Dpi.scale 60) "The selected Magic heading overlaps search"
                            view.select 4
                            check (hand.CardIconCenter 5=resting) "Reversing a Magic handoff did not restore the same heading"
                        for active in [0;1;5;count-2;count-1] do
                            view.select active
                            for i in 0..count-1 do
                                let icon = hand.CardIconCenter i
                                check (hand.IndexAt(icon)=Some i) (sprintf "Magic icon %d occluded at %A with %d selected on %dx%d" i icon active w h)
                                if w=1024 && count=24 then
                                    check (hand.IndexAt(Point(icon.X,icon.Y+Dpi.scale 12))=Some i)
                                          "A tightly stacked Magic row clipped the bottom of an icon"
                    finally view.hide()
                checkMagicColors()
                if not SystemInformation.HighContrast then
                    checkMagicSampling()
                    checkMagicPointer windows (items 3)
                let magicCards = TaskSwitchIconView(items 12,magic=true,search=ignore,highlight=TabSearch.highlights,workArea=Rectangle(0,0,Dpi.scale 2048,Dpi.scale 1000))
                let magicView = magicCards :> ITaskSwitchView
                try
                    let early = MagicCardLayout.transitionValue true 0.0f (float32(60.0/MagicCardLayout.riseMs))
                    let tucked = MagicCardLayout.transitionValue true 0.0f 0.20f
                    check (tucked>0.0f && tucked<0.10f && MagicCardLayout.extraction 0.20f>0.30f &&
                           MagicCardLayout.handoffOrder 5 5 1 tucked=[0..4] &&
                           early>=0.18f && early<=0.25f && MagicCardLayout.handoffOrder 5 5 1 early=[0;2;3;4;1])
                          "The Magic card must start under its neighbour, slide out and then rise in front"
                    for index in 0..11 do
                        let order = MagicCardLayout.handoffOrder 12 12 index 1.0f
                        check (List.last order=index && List.sort order=[0..11]) "A Magic handoff lost or covered the selected card"
                    let at ms = ms/float32 MagicCardPlay.durationMs
                    let cyan = MagicCardPlay.rimColor 0.0f
                    let gold = MagicCardPlay.rimColor (at 60.0f)
                    for ms in 0..60 do
                        let edge = MagicCardPlay.rimColor (at (float32 ms))
                        check (edge.G<=cyan.G && edge.G>=gold.G) "A white flash interrupted the Magic rim changing from cyan to gold"
                    check (cyan.B>cyan.G && cyan.G>cyan.R && gold.R>gold.G && gold.G>150uy && gold.B<65uy &&
                           gold=MagicCardPlay.rimColor (at 160.0f)) "The played Magic card lost its cyan-to-gold confirmation"
                    let startZoom,startRise,startAlpha = MagicCardPlay.progressValues 0.0f
                    let midZoom,midRise,midAlpha = MagicCardPlay.progressValues (at 60.0f)
                    let peakZoom,peakRise,peakAlpha = MagicCardPlay.progressValues (at 160.0f)
                    let exitZoom,exitRise,exitAlpha = MagicCardPlay.progressValues (at 210.0f)
                    let endZoom,endRise,endAlpha = MagicCardPlay.progressValues 1.0f
                    check (startZoom=1.0f && startRise=0.0f && startAlpha=255uy && endZoom>1.0f && endRise>0.0f && endAlpha=0uy) "Magic played card does not advance and disappear"
                    check (midZoom>1.0f && midRise>25.0f && midRise<peakRise && midAlpha=255uy &&
                           peakZoom>=1.15f && peakRise>=110.0f && peakAlpha=255uy)
                          "The played Magic card must leave the hand at full opacity"
                    check (endZoom<exitZoom && exitZoom<peakZoom && endRise<exitRise && exitRise<peakRise &&
                           exitAlpha>110uy && exitAlpha<145uy && endRise>=90.0f)
                          "The played Magic card should settle back during the final fade"
                    let startFold,startDrop,startOpacity = MagicCardPlay.foldValues 0.0f
                    let endFold,endDrop,endOpacity = MagicCardPlay.foldValues 1.0f
                    check (startFold=1.0f && startDrop=0.0f && startOpacity=255uy && endFold<1.0f && endDrop<0.0f && endOpacity=0uy)
                          "The dismissed hand must shrink, drop and disappear"
                    let openBeforePlay = Application.OpenForms.Count
                    let foregroundBeforePlay = Bemo.WinUserApi.GetForegroundWindow()
                    let first = new Bitmap(640,217)
                    let remaining = new Bitmap(first.Width,first.Height)
                    let edges = [Point(3,100);Point(636,100)]
                    for point in edges do
                        first.SetPixel(point.X,point.Y,Color.Teal)
                        remaining.SetPixel(point.X,point.Y,Color.Teal)
                    first.SetPixel(300,100,Color.Gold)
                    use combined = new Bitmap(first.Width,first.Height)
                    use graphics = Graphics.FromImage(combined)
                    let mutable previousAlpha = 255uy
                    for ms in [0;16;32;64;100;140;160] do
                        graphics.Clear(Color.Transparent)
                        MagicCardPlay.drawHand graphics first remaining Point.Empty (at (float32 ms))
                        if ms=0 then
                            check (combined.GetPixel(300,100).ToArgb()=Color.Gold.ToArgb()) "The first release frame lost the selected Magic card"
                        for point in edges do
                            let opacity = combined.GetPixel(point.X,point.Y).A
                            check (opacity<=previousAlpha && (if ms>=140 then opacity=0uy elif ms=0 then opacity=255uy else opacity>0uy))
                                  "The sides of the Magic hand flashed or moved during the fade"
                            previousAlpha <- opacity
                    MagicCardPlay.show (new Bitmap(80,120)) (PointF(372.0f,279.0f)) 1.0f -6.0f (Point(72,179)) first remaining
                    check (Application.OpenForms.Count=openBeforePlay+1) "The played card and the remaining hand must share one overlay"
                    check (Bemo.WinUserApi.GetForegroundWindow()=foregroundBeforePlay) "Magic play effect steals focus from the target window"
                    let playing = Application.OpenForms.[openBeforePlay]
                    let playBounds = playing.Bounds
                    let playClock = Diagnostics.Stopwatch.StartNew()
                    while Application.OpenForms.Count>openBeforePlay && playClock.ElapsedMilliseconds<750L do
                        check (playing.Bounds=playBounds) "The Magic play surface shifted the resting cards"
                        Application.DoEvents()
                        Threading.Thread.Sleep(5)
                    check (Application.OpenForms.Count=openBeforePlay) "Magic play effect leaves its overlay open"
                    MagicCardPlay.fold (new Bitmap(240,150)) (Point(80,125))
                    check (Application.OpenForms.Count=openBeforePlay+1 && Bemo.WinUserApi.GetForegroundWindow()=foregroundBeforePlay)
                          "Folding a hand must leave the active window alone"
                    settleSwitcherResize()
                    check (Application.OpenForms.Count=openBeforePlay) "Folded Magic hand left an overlay open"
                    let motionValues = [|1.0f;0.0f;0.0f;0.0f|]
                    let ends = Array.zeroCreate<float> 4
                    let fast = MagicCardLayout.riseDuration 45.0
                    let normal = MagicCardLayout.riseDuration 180.0
                    let medium = MagicCardLayout.riseDuration 135.0
                    check (fast=140.0 && fast<medium && medium<normal && normal=200.0 && MagicCardLayout.openingMs>normal)
                          "Magic draws should shorten gradually for rapid switching and stay visible on opening"
                    MagicCardLayout.retarget motionValues ends -1 0 1 10.0 normal
                    check (ends.[0]=190.0 && ends.[1]=210.0) "The previous card should settle just before a full draw"
                    motionValues.[0] <- 0.5f
                    motionValues.[1] <- 0.4f
                    MagicCardLayout.retarget motionValues ends 0 1 2 50.0 fast
                    check (ends.[0]=140.0 && ends.[1]>160.0 && ends.[1]<170.0 && ends.[2]=190.0)
                          "Rapid selection did not retain a short second return and a softer partial descent"
                    motionValues.[2] <- 0.6f
                    MagicCardLayout.retarget motionValues ends 1 2 1 60.0 fast
                    check (ends.[0]=60.0 && ends.[1]>165.0 && ends.[1]<170.0 && ends.[2]>190.0)
                          "Reversing restarted an older descent or a full lift"
                    let heightAt (elapsed:float) incoming ms =
                        MagicCardLayout.transitionValue incoming (if incoming then 0.0f else 1.0f) (float32(elapsed/ms))
                    for ms in [fast;normal;MagicCardLayout.openingMs] do
                        let heights = [for t in 0..10 -> heightAt (float t*ms/10.0) true ms]
                        check (heights.[5]>0.45f && heights.[5]<0.58f && heights.[8]<0.96f &&
                               heights |> List.pairwise |> List.forall(fun (a,b) -> b>a && b-a<0.20f))
                              "The Magic draw skipped intermediate poses or settled too early"
                    check (heightAt 75.0 true fast>heightAt 75.0 false MagicCardLayout.fallMs &&
                           heightAt 95.0 true normal>heightAt 95.0 false MagicCardLayout.fallMs)
                          "The incoming Magic card must lead by the middle of a handoff"
                    let lead = MagicCardLayout.presentationLead 26.0
                    check (heightAt (16.0+lead) true fast<0.12f && heightAt (16.0+lead) true normal<0.06f &&
                           MagicCardLayout.presentationLead 8.0=4.0 && MagicCardLayout.presentationLead 120.0<=12.0)
                          "A slow frame should show the new Magic focus without skipping the next lift"
                    let halfLowered = MagicCardLayout.transitionValue false 1.0f 0.5f |> MagicCardLayout.elevation
                    check (halfLowered>0.32f && halfLowered<0.40f) "The old Magic card must drop promptly and ease into place"
                    for start in [0.2f;0.6f;0.85f;1.0f] do
                        check (MagicCardLayout.transitionValue false start 0.0f=start && MagicCardLayout.transitionValue true start 0.0f=start) "Retargeting Magic motion jumps from the current pose"
                        check (MagicCardLayout.transitionValue false start 1.0f=0.0f && MagicCardLayout.transitionValue true start 1.0f=1.0f) "Interrupted Magic transition does not reach its endpoint"
                    check (MagicCardLayout.glowAmount 0.0f=0.0f && MagicCardLayout.glowAmount 1.0f=1.0f) "Magic border appears before its card moves"
                    check (MagicCardLayout.fanAngle 1=0.0f && MagicCardLayout.fanAngle 3<3.0f) "Small Magic hands tilt too steeply"
                    check (MagicCardLayout.fanAngle 5<MagicCardLayout.fanAngle 9 && MagicCardLayout.fanAngle 9<6.0f &&
                           MagicCardLayout.fanAngle 12=6.0f && MagicCardLayout.fanAngle 30=6.0f)
                          "The Magic fan should open gradually and keep the outer titles within six degrees"
                    for count in [1;2;5;12;18] do
                        for span in [380.0f;900.0f;1500.0f] do
                            let fan = MagicCardLayout.fan count span 240.0f
                            for active in 0..count-1 do
                                let offsets = Array.init count (MagicCardLayout.fanPosition count fan active)
                                check (offsets |> Array.forall(fun x -> abs x<=span/2.0f+0.01f)) "Magic fan extends past its reserved edges"
                                check (offsets |> Array.pairwise |> Array.forall(fun (a,b) -> a<b)) "Magic neighbours crossed during focus changes"
                    for logicalWidth in [176;240] do
                        let width = float32(Dpi.scale logicalWidth)
                        let fan = MagicCardLayout.fan 12 (width*8.2f) width
                        let slot = MagicCardLayout.fanPosition 12 fan
                        for i in 0..10 do
                            let forward = slot i (i+1)-slot (i+1) (i+1)
                            let backward = slot i i-slot (i+1) i
                            check (forward>backward && backward>0.0f && forward<width*0.5f &&
                                   slot i (i+1)-slot i i>=width*0.98f)
                                  "The Magic draw should open just enough room for the next left-aligned icon"
                            for other in 0..11 do
                                if other<>i && other<>i+1 then
                                    check (slot i other=slot (i+1) other) "A Magic handoff moved an unrelated card"
                    check (MagicCardLayout.cycleOffset -100.0f 0.0f= -100.0f && MagicCardLayout.cycleOffset -100.0f 0.5f= -50.0f && MagicCardLayout.cycleOffset -100.0f 1.0f=0.0f) "Magic group transition retains its starting offset"
                    let outer = Rectangle(-1280,0,1280,720)
                    let visible = Rectangle(-1272,0,1264,712)
                    let capture = MagicCardLayout.captureBounds outer.Size outer
                    let target = Size(240,300)
                    check (capture visible target=Rectangle(8,0,240,300) &&
                           capture (Rectangle(-1272,8,1264,704)) outer.Size=Rectangle(8,8,1264,704))
                          "A Magic preview included invisible resize borders or cropped the visible title bar"
                    check (capture outer target=Rectangle(Point.Empty,target) &&
                           capture Rectangle.Empty target=Rectangle(Point.Empty,target) &&
                           MagicCardLayout.captureBounds (Size(180,200)) outer visible target=Rectangle(0,0,180,200))
                          "A borderless or resized Magic preview lost its top-left pixels"
                    // A native caption and an extended frame can report the very same title bar.
                    let caption = Rectangle(-1243,9,1234,29)
                    let client = Rectangle(-1271,38,1262,673)
                    let content style (body:Rectangle) height =
                        let info = WINDOWINFO(rcWindow=RECT.FromRectangle outer,rcClient=RECT.FromRectangle body,
                                              cyWindowBorders=9u,dwStyle=uint32 style)
                        MagicCardLayout.previewContent visible target info caption height
                    let native = content WindowsStyles.WS_CAPTION
                    check (capture (native client 29) target=Rectangle(9,38,240,300))
                          "A native Magic preview retained the window caption or resized its client pixels"
                    for top in [0;1;37;39;64] do
                        let body = Rectangle.FromLTRB(client.Left,top,client.Right,client.Bottom)
                        check (native body 29=visible) "A Magic preview cropped custom tabs, a menu or an uncertain frame"
                    check (content 0 client 29=visible && native client 23=visible &&
                           native (Rectangle(client.Location,Size(400,299))) 29=visible)
                          "Magic removed an unconfirmed caption or left too few native pixels for the preview"
                    let crop = MagicCardLayout.previewSource (Size(3840,2160)) (Size(240,300))
                    check (crop=RectangleF(0.0f,0.0f,240.0f,300.0f)) "A large Magic preview must use native pixels from the top left"
                    let smallCrop = MagicCardLayout.previewSource (Size(100,80)) (Size(240,300))
                    check (smallCrop.Width<=100.0f && smallCrop.Height<=80.0f && abs(smallCrop.Width/smallCrop.Height-0.8f)<0.001f) "Magic preview distorts small windows or reads outside their bounds"
                    check (SettingsCatalog.normalizeChoice "switcherStyle" "Magic"="Magic") "Magic style is not persisted"
                    check (SettingsCatalog.normalizeChoice "switcherStyle" "Wheel"="Wheel" &&
                           (SettingsCatalog.choiceLabels "switcher-style").[2]=Strings.Appearance.switcherWheel &&
                           (SettingsCatalog.choiceLabels "switcher-style").[3]=Strings.Appearance.switcherMagic)
                          "Radial wheel is missing from the saved switcher choices"
                    magicView.select 11
                    use image = magicCards.Render()
                    let picks = [for y in 0..10..image.Height-1 do for x in 0..10..image.Width-1 do match magicCards.IndexAt(Point(x,y)) with Some i -> yield i | _ -> ()]
                    check (List.contains 11 picks) "Magic selection on later pages is not visible or clickable"
                    check (image.GetPixel(0,0).A=0uy) "Magic background is not per-pixel transparent"
                    check ((picks |> List.distinct).Length=12) "Magic stack does not expose every card"
                    let rim =
                        [for x in 0..image.Width-1 do
                            let top = [0..image.Height/2] |> List.tryFind(fun y -> let c=image.GetPixel(x,y) in c.A>180uy && c.G>220uy && c.B>230uy && c.R<150uy)
                            match top with Some y -> yield x,y | None -> ()] |> List.toArray
                    check (rim.Length>Dpi.scale 100) "Magic selected rim is not bright and continuous"
                    let leftX,leftY = rim.[rim.Length/4]
                    let rightX,rightY = rim.[rim.Length*3/4]
                    let angle = atan2 (float(rightY-leftY)) (float(rightX-leftX))
                    check (abs(angle*180.0/Math.PI-float(MagicCardLayout.fanAngle 12))<1.0 && leftY>=Dpi.scale 60 && leftY<Dpi.scale 90)
                          "The raised Magic card should retain its tilt and stay near the hand"
                    let cardSize = MagicCardLayout.cardSize (Size(Dpi.scale 2048,Dpi.scale 1000))
                    check (rim.Length>cardSize.Width*12/10) "Raised Magic card did not enlarge"
                    let heading = magicCards.CardIconCenter 11
                    let inset = float(heading.Y-leftY)*cos angle-float(heading.X-leftX)*sin angle
                    let leftEdge = fst rim.[rim.Length-1]-int(float cardSize.Width*float MagicCardLayout.focusScale*cos angle)
                    check (heading.X-leftEdge>=Dpi.scale 28 && heading.X-leftEdge<=Dpi.scale 50 &&
                           int inset>=Dpi.scale 42 && int inset<=Dpi.scale 55)
                          "The Magic icon must stay on the left of the application name"
                    image.Save(System.IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","magic-stack.png"))
                    magicView.show()
                    check ((magicView.inputControl :?> Form).TransparencyKey=Color.Empty) "Magic host is not transparent"
                    if SystemInformation.IsMenuAnimationEnabled then
                        let openingTravel = (magicCards.CardIconCenter 11).Y-heading.Y
                        check (openingTravel>=Dpi.scale 50 && openingTravel<=Dpi.scale 68)
                              "The opening Magic draw should rise from its slot without overshooting the hand"
                    use beforeSelection = magicCards.Render()
                    magicView.select 5
                    let corner = magicCards.CardIconCenter 5
                    check (magicCards.IndexAt(corner)=Some 5) "A neighbour intercepted the exposed Magic icon before its first lift"
                    use moving = magicCards.Render()
                    if SystemInformation.IsMenuAnimationEnabled then
                        check (seq {for y in 0..3..moving.Height-1 do for x in 0..3..moving.Width-1 do yield moving.GetPixel(x,y)<>beforeSelection.GetPixel(x,y)} |> Seq.exists id)
                              "Magic selection feedback waits for the extraction animation"
                    for lift in [0.0f;0.1f;0.5f;1.0f] do
                        check (MagicCardLayout.selectionGlow true lift>=0.75f && MagicCardLayout.selectionGlow false lift<=0.2f)
                              "Rapid Magic switching leaves the new target dimmer than the outgoing card"
                    check (MagicCardLayout.selectionGlow true 0.0f<MagicCardLayout.selectionGlow true 0.5f &&
                           MagicCardLayout.selectionGlow true 1.0f=1.0f && MagicCardLayout.selectionGlow false 0.5f>0.0f &&
                           MagicCardLayout.selectionGlow false 0.0f=0.0f)
                          "Magic glow no longer follows the cards as they rise and settle"
                    let renderClock = Diagnostics.Stopwatch.StartNew()
                    for _ in 1..12 do
                        let reused = magicCards.Render(target=moving)
                        check (Object.ReferenceEquals(moving,reused)) "Magic animation reallocates its frame buffer"
                    printfn "Magic 12-card unchanged render: %.2f ms/frame (12 samples, excludes compositor)" (renderClock.Elapsed.TotalMilliseconds/12.0)

                    settleSwitcherResize()
                    use settled = magicCards.Render()
                    settled.Save(System.IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","magic-stack-settled.png"))
                    if SystemInformation.IsMenuAnimationEnabled then
                        let changed = seq {for y in 0..5..moving.Height-1 do for x in 0..5..moving.Width-1 do yield moving.GetPixel(x,y)<>settled.GetPixel(x,y)} |> Seq.exists id
                        check changed "Magic selection does not animate into its raised pose"
                    check (seq {for y in 0..5..settled.Height-1 do for x in 0..5..settled.Width-1 do let a=settled.GetPixel(x,y).A in yield a>0uy && a<255uy} |> Seq.exists id) "Magic shadows do not contain translucent pixels"
                    let focusIcon = magicCards.CardIconCenter 5
                    if SystemInformation.IsMenuAnimationEnabled then
                        magicView.select 6
                        use handoff = magicCards.Render(omitSelection=true)
                        for y in focusIcon.Y-Dpi.scale 7..focusIcon.Y+Dpi.scale 7 do
                            for x in focusIcon.X..focusIcon.X+Dpi.scale 75 do
                                check (handoff.GetPixel(x,y)=settled.GetPixel(x,y))
                                      "The outgoing Magic heading changed sharpness before its first motion frame"
                        magicView.select 5
                    let folded = magicCards.Render(target=settled,omitSelection=true)
                    check (Object.ReferenceEquals(folded,settled) && folded.GetPixel(focusIcon.X,focusIcon.Y).A=0uy)
                        "Reusing the final frame leaves a copy of the played card behind"
                    use rest = magicCards.Render(omitSelection=true)
                    check (rest.GetPixel(focusIcon.X,focusIcon.Y).A=0uy) "The closing hand duplicates the played card"
                    magicView.beginSearch(ignore,ignore)
                    use idleSearch = magicCards.Render()
                    check (idleSearch.GetPixel(idleSearch.Width/2,Dpi.scale 5).A>0uy) "Magic search hides its empty input"
                    let searchInput = controls magicView.inputControl |> Seq.pick(function :? TextBox as input -> Some input | _ -> None)
                    searchInput.Focus() |> ignore
                    let mutable caretPoint = Bemo.POINT()
                    if searchInput.Focused && MagicSearchCaret.GetCaretPos(&caretPoint) then
                        let caretLocation = magicView.inputControl.PointToClient(searchInput.PointToScreen(Point(caretPoint.X,caretPoint.Y)))
                        use caretFrame = magicCards.Render()
                        check (caretFrame.GetPixel(caretLocation.X,caretLocation.Y+searchInput.Font.Height/2).ToArgb()=(SettingsColors.current()).text.ToArgb()) "Magic search omits the native insertion caret"
                    let displayName = TaskWindowDisplay.name windows.Head.Handle
                    let searchRows = TabSearch.switcherResults [TabSearch.create windows.Head.Handle "Unrelated title" "Unrelated title" "unrelated"] displayName
                    check (searchRows.Length=1) "Switcher search does not match the displayed application name"
                    searchInput.Text <- displayName
                    use markedName = magicCards.Render()
                    let differs = seq {for y in 0..4..markedName.Height-1 do for x in 0..4..markedName.Width-1 do yield markedName.GetPixel(x,y)<>idleSearch.GetPixel(x,y)} |> Seq.exists id
                    check differs "Magic application name search does not repaint its highlights"
                    searchInput.Text <- "Project"
                    use activeSearch = magicCards.Render()
                    check (activeSearch.GetPixel(activeSearch.Width/2,Dpi.scale 5).A>0uy && activeSearch.GetPixel(Dpi.scale 5,Dpi.scale 5).A=0uy) "Magic search is missing or extends across the popup"
                    let floating = searchInput.Parent.Parent
                    check (activeSearch.GetPixel(floating.Left,floating.Top).A<100uy) "Magic search still has opaque square corners"
                    check (not ((searchInput.Parent :?> SettingsSearchBox).Underlined)) "Magic search retains its bottom divider"
                    activeSearch.Save(System.IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","magic-search.png"))
                    searchInput.Text <- ""
                    magicView.replaceRows []
                    use empty = magicCards.Render()
                    check (empty.Width>0) "Empty Magic search failed to render"
                    settleSwitcherResize()
                    use disappeared = magicCards.Render()
                    let cardPixels (picture:Bitmap) = seq {for y in picture.Height/2..12..picture.Height-1 do for x in 0..12..picture.Width-1 do if picture.GetPixel(x,y).A>0uy then yield 1} |> Seq.length
                    check (cardPixels disappeared=0) "Removed Magic search cards remain visible after their fade"
                    if SystemInformation.IsMenuAnimationEnabled then check (cardPixels empty>0) "Magic search cards disappear without a fade"
                    magicView.replaceRows [{window=TaskWindowItem(windows.Head.Handle,None);title=windows.Head.Text;highlights=[]}]
                    magicView.select 0
                    use restored = magicCards.Render()
                    check (restored.Height=image.Height) "Magic filtering changes the popup height"
                    settleSwitcherResize()
                    use stableSearch = magicCards.Render()
                    magicView.replaceRows [{window=TaskWindowItem(windows.Head.Handle,None);title=windows.Head.Text;highlights=[]}]
                    System.Threading.Thread.Sleep 90
                    use repeatedSearch = magicCards.Render()
                    let opaqueSamples = [for y in stableSearch.Height/3..8..stableSearch.Height-1 do for x in 0..8..stableSearch.Width-1 do if stableSearch.GetPixel(x,y).A=255uy then yield x,y]
                    check (opaqueSamples.Length>0 && opaqueSamples |> List.forall(fun (x,y) -> repeatedSearch.GetPixel(x,y).A=255uy)) "Unchanged Magic search results flash transparent during repaint"
                    let mutable fadeCompletions = 0
                    magicCards.FadeOut(fun () -> fadeCompletions <- fadeCompletions+1)
                    if SystemInformation.IsMenuAnimationEnabled then check (fadeCompletions=0) "Magic confirmation skips its fade transition"
                    settleSwitcherResize()
                    check (fadeCompletions=1) "Magic fade does not finish exactly once"
                    if SystemInformation.IsMenuAnimationEnabled then
                        magicCards.FadeOut(fun () -> fadeCompletions <- fadeCompletions+1)
                        magicView.hide()
                        settleSwitcherResize()
                        check (fadeCompletions=1) "A closed Magic popup still completes a delayed switch"

                finally
                    magicView.hide()
                    for window in windows do
                        window.Hide()
                        window.Location <- Point(-20000,-20000)
                let quickCards = TaskSwitchIconView(items 2,magic=true)
                let quickView = quickCards :> ITaskSwitchView
                try
                    quickView.show()
                    let mutable finishedQuickly = false
                    quickCards.FadeOut(fun () -> finishedQuickly <- true)
                    check finishedQuickly "A quick Alt+Tab still waits for the confirmation fade"
                finally quickView.hide()
                for glass in [false;true] do
                    let p = SettingsColors.current()
                    let expected = if glass && not SystemInformation.HighContrast then p.accent else p.selection
                    let icons = TaskSwitchIconView(items 1,frosted=glass)
                    try
                        use frame = icons.Render()
                        let fill = frame.GetPixel(frame.Width/2,Dpi.scale 28)
                        let iconColor = if SystemInformation.HighContrast then SystemColors.Highlight else expected
                        check (fill.ToArgb()=iconColor.ToArgb()) "Switcher icon selection lost its background-specific colour"
                    finally (icons :> ITaskSwitchView).hide()
                    let rows = TaskSwitchListControl(items 1) :> ITaskSwitchListControl
                    let list = TaskSwitchForm(rows,frosted=glass)
                    use host = Control.FromHandle(list.hwnd) :?> Form
                    rows.onShow host
                    list.select 0
                    if glass && not SystemInformation.HighContrast then
                        let selected = (rows.control :?> SettingsTreeList).SelectedColors.Value
                        check (selected.text=p.onAccent && selected.accent=p.onAccent)
                              "Selected glass rows lost contrast for titles or search matches"
                    host.PerformLayout()
                    use frame = new Bitmap(rows.control.Width,rows.control.Height)
                    rows.control.DrawToBitmap(frame,rows.control.ClientRectangle)
                    check (frame.GetPixel(Dpi.scale 8,Dpi.scale 26).ToArgb()=expected.ToArgb())
                          "Switcher list selection lost its background-specific colour"
                let three = TaskSwitchIconView(items 3)
                let crowd = TaskSwitchIconView(items 60)
                let wideIcons = TaskSwitchIconView(items 12,search=ignore)
                let wide = wideIcons :> ITaskSwitchView
                try
                    wide.show()
                    let host = wide.inputControl.FindForm()
                    let before = host.Bounds
                    let iconRows() =
                        [ for y in 0..host.ClientSize.Height-1 do
                            if wideIcons.IndexAt(Point(Dpi.scale 24,y)).IsSome then yield host.Top+y ]
                    let originalRows = iconRows()
                    let mutable paintCount = 0
                    use _ = host.Paint.Subscribe(fun _ -> paintCount <- paintCount+1)
                    wide.beginSearch(ignore,ignore)
                    host.PerformLayout()
                    let searchHost =
                        Application.OpenForms
                        |> Seq.cast<Form>
                        |> Seq.find(fun f -> f<>host && (controls f |> Seq.exists(function :? SettingsSearchBox -> true | _ -> false)))
                    let expectedWidth = min (Dpi.scale 360) before.Width
                    check (paintCount=0 && host.Bounds=before)
                          (sprintf "Alt+Q repainted or moved the horizontal switcher (paints=%d, before=%A, after=%A)" paintCount before host.Bounds)
                    check (searchHost.Visible && searchHost.Bottom=before.Top-Dpi.scale 8 &&
                           searchHost.Width=expectedWidth &&
                           searchHost.Left=before.Left+(before.Width-expectedWidth)/2)
                          (sprintf "Floating search popup bounds were unexpected: %A for host %A" searchHost.Bounds before)
                    check (not originalRows.IsEmpty && iconRows()=originalRows) "Alt+Q moved or shrank the horizontal icon targets"
                    wide.endSearch()
                    check (paintCount=0 && searchHost.IsDisposed && host.Bounds=before && iconRows()=originalRows)
                          "Closing Alt+Q repainted or moved the horizontal switcher or leaked the search popup"
                    let area = Screen.FromHandle(host.Handle).WorkingArea
                    if area.Width*9/10>=Dpi.scale 1050 then
                        check (host.Width>Dpi.scale 768) "The search field width limited the icon grid"
                finally wide.hide()
                do
                    let area = Rectangle(0,0,Dpi.scale 1200,Dpi.scale 700)
                    let columns = TaskSwitchListControl(items 16,workArea=area)
                    let switcher = TaskSwitchForm(columns,search=ignore,workArea=area)
                    use host = Control.FromHandle(switcher.hwnd) :?> Form
                    host.Location <- Point(-20000,-20000)
                    host.Show()
                    let bars = controls host |> Seq.choose(function :? SettingsScrollBar as bar -> Some bar | _ -> None) |> List.ofSeq
                    check (bars.Length=2 && bars |> List.forall(fun bar -> not bar.Visible)) "Expected two columns without overflow"
                    let mutable flashed = false
                    for bar in bars do bar.VisibleChanged.Add(fun _ -> if bar.Visible then flashed <- true)
                    let view = switcher :> ITaskSwitchView
                    view.beginSearch(ignore,ignore)
                    settleSwitcherResize()
                    view.endSearch()
                    view.replaceRows ((items 16).list |> List.map(fun item -> {window=item;title="Window";highlights=[]}))
                    settleSwitcherResize()
                    check (not flashed) "Alt+Q briefly exposed a scrollbar between switcher columns"
                    view.replaceRows ((items 40).list |> List.map(fun item -> {window=item;title="Window";highlights=[]}))
                    settleSwitcherResize()
                    check (bars |> List.forall(fun bar -> bar.Visible)) "Real overflow lost its scrollbars after Alt+Q"
                do
                    let columns = TaskSwitchListControl(items 60)
                    let listControl = columns :> ITaskSwitchListControl
                    check (columns.Columns > 1) "Many windows do not fill more columns"
                    let switcher = TaskSwitchForm(columns)
                    use listForm = Control.FromHandle(switcher.hwnd) :?> Form
                    // As in a switch: the first window is chosen, the switcher shows, then the choice moves.
                    listControl.select 0
                    listForm.Location <- Point(-20000,-20000)
                    listForm.Show()
                    Application.DoEvents()
                    listControl.select 59
                    Application.DoEvents()
                    check (not listForm.ContainsFocus) "Moving between list columns took keyboard focus before Alt-up"
                    // Both styles paint; how they look is left to the eye.
                    let painted =
                        try
                            use image = new Bitmap(listForm.Width,listForm.Height)
                            listForm.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                            for view in [three;crowd] do (view.Render()).Dispose()
                            true
                        with _ -> false
                    check painted "The Alt+Tab switcher failed to paint"
                    let trees = listControl.control.Controls |> Seq.cast<Control> |> Seq.choose(function :? SettingsTreeList as t -> Some t | _ -> None) |> Seq.toList
                    check (trees.Length=columns.Columns && not (isNull (List.last trees).SelectedItem)
                           && trees |> List.take (trees.Length-1) |> List.forall(fun t -> isNull t.SelectedItem))
                          "Choosing the last window does not select it in the last column alone"
                    // A focused column with nothing chosen would outline its first row.
                    check (trees |> List.forall(fun t -> not t.Focused || not (isNull t.SelectedItem))) "Focus stays on a column without the choice"
                    let mutable shortHeight = 0
                    for count in [2;75;60] do
                        let rows = (items count).list |> List.map(fun item -> {window=item;title="Group member";highlights=[]})
                        (switcher :> ITaskSwitchView).replaceRows rows
                        settleSwitcherResize()
                        if count=2 then shortHeight <- listForm.Height
                        else check (listForm.Height>shortHeight && listForm.Height<=Screen.FromHandle(listForm.Handle).WorkingArea.Height*85/100) "Switcher height did not grow with its rows"
                        let labels = Array.create count "A"
                        listControl.showHints labels
                        listControl.select (count-1)
                        let shown = trees |> List.collect(fun tree -> tree.Roots |> Seq.cast<TreeListItem> |> Seq.toList)
                        check (shown.Length=count && (shown |> List.map(fun item -> item.HintKey))=List.ofArray labels)
                              "Replacing switcher rows left stale hints or omitted group members"
                    switcher.hide()
                use queuedInput = new SwitchInputQueue()
                let tab = int Keys.Tab
                let alt,simulated = LlKeyboardHookFlags.LLKHF_ALTDOWN,LlKeyboardHookFlags.LLKHF_INJECTED
                let take message flags eligible =
                    queuedInput.TakeNavigation(message,KBDLLHOOKSTRUCT(vkCode=tab,flags=flags),eligible)
                let wasDown,claims = KeyGestureRouting.wasDown,KeyGestureRouting.claims
                try
                    for inputFirst in [false;true] do
                        // At startup the input manager can have already passed this very press.
                        KeyGestureRouting.wasDown <- fun _ _ -> inputFirst
                        KeyGestureRouting.claims <- fun _ -> false
                        check (take WindowMessages.WM_SYSKEYDOWN alt true && take WindowMessages.WM_SYSKEYDOWN alt true &&
                               not (take WindowMessages.WM_KEYUP simulated false) && take WindowMessages.WM_KEYUP 0 false)
                              "Alt+Tab or its repeat and release depended on hook installation order"
                        check (not (take WindowMessages.WM_KEYDOWN 0 false || take WindowMessages.WM_SYSKEYDOWN alt true ||
                                    take WindowMessages.WM_SYSKEYUP 0 false))
                              "Tab held before Alt was taken over by the permanent switcher hook"
                        KeyGestureRouting.claims <- fun _ -> true
                        check (not (take WindowMessages.WM_SYSKEYDOWN alt true || take WindowMessages.WM_SYSKEYUP 0 false))
                              "The switcher intercepted a mapped Alt+Tab"
                finally
                    KeyGestureRouting.wasDown <- wasDown
                    KeyGestureRouting.claims <- claims
                let orderedInput = ResizeArray<int>()
                let release() = orderedInput.Add 0
                for _ in 1..100 do queuedInput.ReleaseAlt release
                queuedInput.PostSwitch(fun () -> orderedInput.Add 1)
                queuedInput.PostSwitch(fun () -> orderedInput.Add 2)
                queuedInput.Post(fun () -> orderedInput.Add 3)
                for _ in 1..100 do queuedInput.ReleaseAlt release
                queuedInput.PostSwitch(fun () -> orderedInput.Add 4)
                queuedInput.ReleaseAlt release
                check (orderedInput.Count=0) "Switcher input ran inside the keyboard callback"
                Application.DoEvents()
                check (Seq.toList orderedInput=[1;2;3;0;4;0]) "Alt releases piled up or rapid switches lost their order"
                orderedInput.Clear()
                queuedInput.PostSwitch(fun () -> orderedInput.Add 5)
                queuedInput.Reset()
                queuedInput.ReleaseAlt release
                queuedInput.PostSwitch(fun () -> orderedInput.Add 6)
                queuedInput.ReleaseAlt release
                Application.DoEvents()
                check (Seq.toList orderedInput=[6;0]) "Hook recovery replayed a stale Alt+Tab or lost the next one"
                let atomicCards = TaskSwitchIconView(items 2,magic=true)
                let atomicView = atomicCards :> ITaskSwitchView
                try
                    let rows = (items 2).list |> List.map(fun item -> {window=item;title="Group target";highlights=[]})
                    atomicCards.ReplaceSelected(rows,1)
                    use initialGroup = atomicCards.Render()
                    atomicView.select 1
                    use selectedGroup = atomicCards.Render()
                    check (seq {for y in 0..4..initialGroup.Height-1 do for x in 0..4..initialGroup.Width-1 do yield initialGroup.GetPixel(x,y)=selectedGroup.GetPixel(x,y)} |> Seq.forall id)
                          "Group replacement paints a different card before applying the requested selection"
                finally atomicView.hide()
                let freshSix = TaskSwitchIconView(items 6)
                let expectedSix =
                    try freshSix.Size
                    finally (freshSix :> ITaskSwitchView).hide()
                let resizing = TaskSwitchIconView(items 2)
                let resizingView = resizing :> ITaskSwitchView
                try
                    let small = resizing.Size
                    let replace count = resizingView.replaceRows ((items count).list |> List.map(fun item -> {window=item;title="Window";highlights=[]}))
                    replace 6
                    check (resizing.Size=expectedSix && resizing.Size.Width>small.Width)
                          (sprintf "Icon switcher did not expand horizontally when returning to more windows: got %A, expected %A" resizing.Size expectedSix)
                    replace 60
                    check (resizing.Size.Height>small.Height) "Icon switcher did not grow vertically for many windows"
                    replace 2
                    check (resizing.Size=small) "Icon switcher did not shrink back to its group"
                finally resizingView.hide()
                let animated = TaskSwitchIconView(items 2)
                let animatedView = animated :> ITaskSwitchView
                let accepted = ResizeArray<IntPtr>()
                let group = [for i in 0..5 -> TaskWindowItem(windows.[(i+1)%windows.Length].Handle,None)]
                let action = TaskSwitchAction(items 2,"Icons",view=animatedView,groupWindows=(fun _ -> group),activate=accepted.Add)
                try
                    let panel = animatedView.inputControl
                    let original = panel.Bounds
                    let toggle() = check (action.toggleGroup(target=true)) "Could not toggle the animated icon group"
                    toggle()
                    check (animated.Size=expectedSix && animated.Size.Width>original.Width)
                          (sprintf "Group did not expand to match a fresh switcher: got %A, expected %A" animated.Size expectedSix)
                    if SystemInformation.IsMenuAnimationEnabled && not SystemInformation.HighContrast then
                        check (panel.Bounds=original) "The icon panel jumped to its new bounds before the first animation frame"
                    action.switchPrev()
                    check (action.selectedHwnd=windows.[2].Handle) "A pending resize delayed the first Tab"
                    settleSwitcherResize()
                    check (panel.Size=animated.Size) "The icon transition stopped short of the new rows"
                    toggle()
                    toggle()
                    toggle()
                    settleSwitcherResize()
                    check (panel.Bounds=original) "Reversing A mid-transition left the popup at an intermediate size"
                    toggle()
                    action.switchPrev()
                    action.releaseAlt()
                    check (panel.IsDisposed && Seq.toList accepted=[windows.[2].Handle]) "Releasing Alt during the resize did not commit exactly once"
                finally action.switchEnd(true)
                // The pointer finds each icon, left to right, and nothing in the title area.
                let middle = Dpi.scale 20+Dpi.scale 48
                let found = [ for x in 0..three.Size.Width-1 -> three.IndexAt(Point(x,middle)) ] |> List.choose id |> List.distinct
                check (found=[0;1;2]) (sprintf "Icons are not where the pointer finds them: %A" found)
                check (three.IndexAt(Point(three.Size.Width/2,three.Size.Height-Dpi.scale 12)).IsNone) "The title area picks a window"
                // Ending a switch hides the panel twice (the choice, then the lost focus).
                for _ in 1..2 do
                    (three :> ITaskSwitchView).hide()
                    (crowd :> ITaskSwitchView).hide()
            finally for window in windows do window.Dispose()
            api.setValue("tabThemeMode",box "dark")
        // Construct the real popup without showing/activating a window on the user's desktop.
        let choice = controls general.control |> Seq.choose(function :? SettingsCombo as c when c.Name="tab-alignment" -> Some c | _ -> None) |> Seq.head
        choice.SelectedIndex <- 0
        let mutable choicesChanged = 0
        choice.SelectedIndexChanged.Add(fun _ -> choicesChanged <- choicesChanged+1)
        let popup = choice.CreateDropDown() |> Option.get
        let showPopup (popup:SettingsChoicePopup) =
            popup.Show(form,Point.Empty)
            popup.Location <- Point(-12000,-12000)
            Application.DoEvents()
        showPopup popup
        let menu = ((popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame).List :> ListBox
        let selectedBeforeHover = menu.SelectedIndex
        typeof<ListBox>.GetMethod("OnMouseMove",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(menu,[|box(new MouseEventArgs(MouseButtons.None,0,12,menu.ItemHeight*2+5,0))|]) |> ignore
        check (menu.SelectedIndex=selectedBeforeHover && menu.TopIndex=0) "Hover changes selection or scrolls the menu"
        check (menu.Items.Count=3 && menu.SelectedIndex=choice.SelectedIndex) "Choice menu lost its selection"
        menu.SelectedIndex <- 1
        let keyDown = typeof<ListBox>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
        keyDown.Invoke(menu,[|box(new KeyEventArgs(Keys.Enter))|]) |> ignore
        check (choice.SelectedIndex=1 && choicesChanged=1 && not popup.Visible) "Choice did not commit once and close"
        popup.Dispose()
        let cancelPopup = choice.CreateDropDown() |> Option.get
        showPopup cancelPopup
        let cancelMenu = ((cancelPopup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame).List :> ListBox
        cancelMenu.SelectedIndex <- 2
        keyDown.Invoke(cancelMenu,[|box(new KeyEventArgs(Keys.Escape))|]) |> ignore
        check (choice.SelectedIndex=1 && choicesChanged=1 && not cancelPopup.Visible) "Esc committed a choice"
        cancelPopup.Dispose()
        let dismissPopup = choice.CreateDropDown() |> Option.get
        showPopup dismissPopup
        dismissPopup.Close(ToolStripDropDownCloseReason.AppClicked)
        check (not dismissPopup.Visible && form.Visible) "Outside dismissal hid the settings window"
        dismissPopup.Dispose()
        choice.Enabled <- false
        check (choice.CreateDropDown().IsNone) "Disabled choice opens a menu"
        // A short list opens over its box, as WinUI's do: the chosen row where the box was, its
        // text where the box's text was, unfolding from that row to the list's ends.
        do
            let area = Screen.PrimaryScreen.WorkingArea
            use owner = new Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                                 Location=Point(area.Left+Dpi.scale 200,area.Top+Dpi.scale 300),Size=Size(Dpi.scale 300,Dpi.scale 80))
            WinUserApi.ShowWindow(owner.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
            for chosen in [0;2] do
                // One combo each: a combo opens no second list while it holds its first.
                use combo = new SettingsCombo([|"Left";"Center";"Right"|],Location=Point(Dpi.scale 20,Dpi.scale 20),Size=Size(Dpi.scale 160,Dpi.scale 32))
                owner.Controls.Add combo
                Application.DoEvents()
                combo.SelectedIndex <- chosen
                use list = combo.CreateDropDown().Value
                let host = (list.Items.[0] :?> ToolStripControlHost).Bounds
                let rows = ((list.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame).List
                let box = combo.RectangleToScreen(combo.ClientRectangle)
                let rowMiddle = list.Top+host.Y+chosen*rows.ItemHeight+rows.ItemHeight/2
                check (list.Left+host.X=box.X && abs(rowMiddle-(box.Y+box.Height/2))<=1)
                      (sprintf "The list for choice %d opens at %A, its row %d's middle at %d, not over the box %A" chosen list.Location chosen rowMiddle box)
                // All of the box under it: the box's right edge showed past a list as wide as the box.
                check (list.Left<=box.Left && list.Right>=box.Right) (sprintf "The list %A leaves part of its box %A showing" list.Bounds box)
                // It unfolds from the chosen row: shown at first as that row's band alone.
                if SystemInformation.UIEffectsEnabled && not SystemInformation.HighContrast then
                    let band = host.Y+chosen*rows.ItemHeight,host.Y+(chosen+1)*rows.ItemHeight
                    check (list.Unfolding=Some band) (sprintf "The list for choice %d does not unfold from its row %A: %A" chosen band list.Unfolding)
                    use g = list.CreateGraphics()
                    let shown = list.Region.GetBounds(g)
                    check (int(Math.Round(float shown.Top))=fst band && int(Math.Round(float shown.Bottom))=snd band) (sprintf "The list for choice %d shows %A before it unfolds, not its row %A" chosen shown band)
                owner.Controls.Remove combo
            owner.Close()
        // Its text in the disabled grey, as a disabled button's: the secondary grey is nearly as
        // light as the text, so a disabled list looked as if it would open.
        do
            let p = SettingsColors.current()
            use image = new Bitmap(choice.Width,choice.Height)
            choice.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            let brightness (c:Color) = (int c.R+int c.G+int c.B)/3
            let ink = [for y in 0..image.Height-1 do for x in Dpi.scale 12..image.Width-Dpi.scale 40 -> image.GetPixel(x,y)]
            let strongest = if ThemeService.currentIsDark() then ink |> List.maxBy brightness else ink |> List.minBy brightness
            check (abs(brightness strongest-brightness p.disabledText)<24)
                  (sprintf "A disabled list's text is %A, not the disabled grey %A" strongest p.disabledText)
        choice.Enabled <- true
        api.setValue("tabThemeMode",box "dark")
        Application.DoEvents()
        let searchInput root =
            controls root |> Seq.pick(function :? TextBox as input when input.AccessibleName=tr Strings.SettingsWindow.searchSettings -> Some input | _ -> None)
        let searchResults root =
            controls root |> Seq.pick(function :? ListBox as list when list.AccessibleName=tr Strings.SettingsWindow.searchResults -> Some list | _ -> None)
        let search = searchInput form
        form.ActiveControl <- search
        Application.DoEvents()
        search.Text <- "Theme"
        Application.DoEvents()
        let result = searchResults form
        let themeIndex = result.Items.IndexOf(tr Strings.Settings.theme.caption)
        check (themeIndex>=0) "Searching for Theme did not find the localized theme setting"
        result.SelectedIndex <- themeIndex
        // The list sits in a frame that swaps its system scrollbar for the settings one.
        let suggestions = result.Parent.Parent
        check (general.control.Visible) "Searching hid the current page"
        let filter = SettingsSearchFocusFilter(form,search,suggestions) :> IMessageFilter
        let mutable outsideClick = Message.Create(form.Handle,0x201,IntPtr.Zero,IntPtr.Zero)
        filter.PreFilterMessage(&outsideClick) |> ignore
        check (not suggestions.Visible && form.Visible) "Dismissing search hid the owner"
        typeof<TextBox>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(search,[|box(new KeyEventArgs(Keys.Down))|]) |> ignore
        check suggestions.Visible "Down did not reopen suggestions"
        typeof<ListBox>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(result,[|box(new KeyEventArgs(Keys.Enter))|]) |> ignore
        Application.DoEvents()
        check (search.Text="" && appearance.control.Visible) "Search result did not navigate to the setting"
        // A match in the displayed caption comes before a match in another language.
        let captions =
            SettingsCatalog.all
            |> List.filter(fun item -> SettingsCatalog.inSettingsWindow item && views |> List.exists(fun view -> view.key=item.page))
            |> List.map(fun item -> item.text.caption)
        let firstCaption (query:string) =
            let matches (text:string) = text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0
            captions
            |> List.tryFind(tr >> matches)
            |> Option.defaultWith(fun () -> captions |> List.find(Localization.all >> List.exists matches))
            |> tr
        let themeFirst,tabFirst = firstCaption "Theme",firstCaption "Tab"
        // AltCover instruments the character comparisons in all 20 languages.
        // Exercise both queries twice under coverage and time the full burst on the normal build.
        let updates = if TestInit.isCoverage then 4 else 50
        let searchTime = Diagnostics.Stopwatch.StartNew()
        for i in 1..updates do
            let query,expected = if i%2=0 then "Theme",themeFirst else "Tab",tabFirst
            search.Text <- query
            let first = if result.Items.Count=0 then "" else string result.Items.[0]
            check (first=expected)
                  (sprintf "Search for %s left %A first, expected %A" query first expected)
        searchTime.Stop()
        printfn "%d search updates: %d ms" updates searchTime.ElapsedMilliseconds
        check (searchTime.ElapsedMilliseconds < 2000L)
              (sprintf "%d search updates took %d ms, expected less than 2000 ms" updates searchTime.ElapsedMilliseconds)
        search.Text <- "nonexistent-setting-xyz"
        Application.DoEvents()
        check (controls form |> Seq.exists(fun c -> c.Text=tr Strings.SettingsWindow.noMatches)) "Missing empty search state"
        search.Clear()
        Application.DoEvents()
        let nav = controls form |> Seq.pick(function :? Button as b when b.Text=tr Strings.Pages.appearance -> Some b | _ -> None)
        nav.PerformClick()
        Application.DoEvents()
        do
            let preview = controls appearance.control |> Seq.pick(function :? TabPreview as p -> Some p | _ -> None)
            let beforePosition,beforeWidth = api.getValue("tabPosition"),api.getValue("tabColumnWidth")
            let snapshot() =
                let image = new Bitmap(preview.Width,preview.Height)
                preview.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image
            let stacking = appearance.control.Controls.Find("tab-stacking",true).[0] :?> SettingsCombo
            use original = snapshot()
            for index,value in [1,"Dropdown";2,"Accordion";0,"Off"] do
                stacking.SelectedIndex <- index
                check (api.getValue("tabStacking")=box value) "Stacking choice did not reach the global setting"
                use image = snapshot()
                let changed =
                    seq { for y in 0..image.Height-1 do
                            for x in 0..image.Width-1 -> image.GetPixel(x,y)<>original.GetPixel(x,y) }
                    |> Seq.exists id
                check (changed=(index<>0)) ("Appearance preview did not reflect "+value)
            let mode = appearance.control.Controls.Find("tab-bar-mode",true).[0] :?> SettingsCombo
            check (mode.SelectedIndex=0 && mode.ItemText(1)=tr Strings.Settings.unifiedBar)
                  "Tab bar mode should default to Standard and offer Full width"
            let background = appearance.control.Controls.Find("unified-background",true).[0] :?> SettingsCombo
            let backgroundRow = background.Parent :?> SettingsRow
            check (backgroundRow.Collapsed && background.SelectedIndex=1) "The caption choice should start hidden with Unified off"
            mode.SelectedIndex <- 1
            Application.DoEvents()
            check (api.getValue("tabBarMode")=box "Unified" && not backgroundRow.Collapsed) "Enabling Unified did not reveal its color choices"
            background.SelectedIndex <- 0
            check (api.getValue("unifiedBackground")=box "Theme") "Theme color was not applied"
            api.setValue("unifiedBackground",box "Caption")
            Application.DoEvents()
            check (background.SelectedIndex=1) "The Unified editor missed a color change"
            api.setValue("tabBarMode",box "Standard")
            Application.DoEvents()
            let edit = appearance.control.Controls.Find("group-border-style",true).[0] :?> Button
            let styleRow = edit.Parent :?> SettingsRow
            check styleRow.Collapsed "The global style must be hidden while borders are off"
            check (styleRow.Padding.Left>0 && appearance.control.Controls.Find("active-group-border-only",true).Length=0)
                  "Only the indented border editor should follow the master toggle"
            api.setValue("showGroupBorders",box true)
            Application.DoEvents()
            check (not styleRow.Collapsed) "Enabling borders did not reveal the style editor"
            let showCard = styleRow.Parent :?> TableLayoutPanel
            let master = appearance.control.Controls.Find("group-borders",true).[0].Parent
            check (showCard.GetRow(master)+1=showCard.GetRow(styleRow) && showCard.GetRow(styleRow)=showCard.Controls.Count-1)
                  "The border editor should end the Show card"
            let barCard = mode.Parent.Parent :?> TableLayoutPanel
            let table = barCard.Parent :?> TableLayoutPanel
            let heading = table.GetControlFromPosition(0,table.GetRow(barCard)-1)
            check (barCard<>showCard && table.GetRow(showCard)+2=table.GetRow(barCard) &&
                   (controls heading |> Seq.exists(fun c -> c.Text=tr Strings.Appearance.tabBar)) &&
                   backgroundRow.Parent=barCard && stacking.Parent.Parent=barCard &&
                   barCard.GetRow(mode.Parent)=0 && barCard.GetRow(backgroundRow)=1 &&
                   barCard.GetRow(stacking.Parent)=2 && barCard.Controls.Count=3)
                  "Tab bar mode and stacking should share a section, with Background tucked under Full width"
            use barImage = new Bitmap(barCard.Width,barCard.Height)
            barCard.DrawToBitmap(barImage,Rectangle(Point.Empty,barImage.Size))
            barImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","tab-bar-card.png"),ImageFormat.Png)
            check (controls master |> Seq.exists(fun c -> c :? SettingsHelpButton && c.AccessibleDescription=tr Strings.General.tabMenuHint))
                  "The border toggle is missing the per-group help icon"
            use showImage = new Bitmap(showCard.Width,showCard.Height)
            showCard.DrawToBitmap(showImage,Rectangle(Point.Empty,showImage.Size))
            showImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","border-show-card.png"),ImageFormat.Png)
            edit.PerformClick()
            Application.DoEvents()
            let editor = Application.OpenForms |> Seq.cast<Form> |> Seq.pick(function :? BorderEditorWindow as w -> Some w | _ -> None)
            edit.PerformClick()
            Application.DoEvents()
            check (editor.Visible && (Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun f -> f :? BorderEditorWindow) |> Seq.length)=1)
                  "Editing global borders twice opened competing editors"
            check (editor.GroupColorToggle.Checked && not editor.ColorInput.Visible) "Group color must start with manual input hidden"
            let collapsedHeight = editor.Height
            let includeTabs = editor.Controls.["border-include-tabs"] :?> SettingsToggle
            let activeOnly = editor.Controls.["active-group-border-only"] :?> SettingsToggle
            check (not editor.Thickness.ContainsFocus && editor.Thickness.TextBox.SelectionLength=0)
                  "Opening the border editor selected the thickness value"
            check (editor.Controls |> Seq.cast<Control> |> Seq.exists(fun c -> c :? Label && c.Text=tr Strings.TabMenu.borderActiveOnly))
                  "The inactive border behavior should be visible on the switch row"
            activeOnly.Checked <- true
            check (api.getValue "activeGroupBorderOnly" :?> bool) "The behavior section did not save the focus policy"
            (editor.Controls.["border-reset"] :?> Button).PerformClick()
            check (not activeOnly.Checked && not (api.getValue "activeGroupBorderOnly" :?> bool)) "Reset left the focus policy enabled"
            includeTabs.Checked <- true
            check ((api.getValue "groupBorderStyle" :?> GroupBorderStyle).includeTabs) "Global tab outline did not save in the style"
            editor.GroupColorToggle.Checked <- false
            check (editor.ColorInput.Visible && editor.Height>collapsedHeight) "Manual color did not expand the editor"
            let divider = editor.Controls.["border-divider"]
            check (editor.ColorInput.Bottom<divider.Top && divider.Bottom<includeTabs.Top && includeTabs.Bottom<activeOnly.Top)
                  "The behavior section overlapped the expanded appearance controls"
            editor.Thickness.Value <- 5M
            editor.HexInput.Text <- "#209C82"
            editor.Refresh()
            Application.DoEvents()
            let style = api.getValue "groupBorderStyle" :?> GroupBorderStyle
            let dot = (editor.ColorInput :> IPropEditor).value :?> Color
            check (SettingsHex.format dot="#209C82") "The settings color dot did not follow the typed HEX value"
            check (style.width=5 && style.color=Theme.parseTabColor "#209C82") "Global changes did not preview"
            let expectedSummary =
                String.concat " · " [sprintf "%s 5" (tr Strings.TabMenu.borderThickness);tr (Strings.TabMenu.borderPercent 100)
                                     tr Strings.TabMenu.borderAutoRadius;"#209C82"]
            check (edit.AccessibleDescription=expectedSummary) "Border summary should follow the editor's field order"
            use summary = new Bitmap(styleRow.Width,styleRow.Height)
            styleRow.DrawToBitmap(summary,Rectangle(Point.Empty,summary.Size))
            summary.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","border-summary.png"),ImageFormat.Png)
            use dialog = new Bitmap(editor.Width,editor.Height)
            editor.DrawToBitmap(dialog,Rectangle(Point.Empty,dialog.Size))
            dialog.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","border-editor.png"),ImageFormat.Png)
            editor.GroupColorToggle.Checked <- true
            check (not editor.ColorInput.Visible && editor.Height=collapsedHeight) "Automatic color did not collapse the picker"
            let slide = Diagnostics.Stopwatch.StartNew()
            while editor.GroupColorToggle.KnobPosition<1.0f && slide.ElapsedMilliseconds<1000L do
                Application.DoEvents()
                System.Threading.Thread.Sleep(10)
            use compact = new Bitmap(editor.Width,editor.Height)
            editor.DrawToBitmap(compact,Rectangle(Point.Empty,compact.Size))
            compact.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","border-editor-auto.png"),ImageFormat.Png)
            editor.GroupColorToggle.Checked <- false
            check (editor.ColorInput.Visible && editor.HexInput.Text="#209C82") "The group color switch lost the previous manual color"
            editor.ColorInput.OpenPicker()
            Application.DoEvents()
            check (editor.Visible && editor.ColorInput.PickerOpen) "The color picker dismissed the border editor"
            let pick source = editor.ColorInput.Picker.Controls.Find("border-color-"+source,true).[0] :?> SettingsRadio
            for name,link in ["windows",WindowsAccent;"adaptive",AdaptiveAccent] do
                (pick name).PerformClick()
                Application.DoEvents()
                let saved = api.getValue "groupBorderStyle" :?> GroupBorderStyle
                check (saved.color=Some(AccentColor link) && editor.ColorInput.SourceLabel=tr (SystemAccent.label link) &&
                       edit.AccessibleDescription.Contains(tr (SystemAccent.label link)))
                      "The border did not keep its system colour or report the link in Appearance"
            (pick "fixed").PerformClick()
            let pinned = api.getValue "groupBorderStyle" :?> GroupBorderStyle
            check (pinned.color=Theme.parseTabColor editor.HexInput.Text && editor.ColorInput.SourceLabel="")
                  "Pinning a border colour to its current value retained the dynamic source"
            (pick "windows").PerformClick()
            Application.DoEvents()
            let dismiss = editor.Controls.["border-footer-close"] :?> Button
            check (dismiss.Text=tr Strings.TabMenu.close && dismiss.Top>editor.ColorInput.Bottom &&
                   dismiss.Right=editor.ClientSize.Width-Dpi.scale 16 && dismiss.Bottom=editor.ClientSize.Height-Dpi.scale 16)
                  "The close button should stay at the lower right after expanding the color controls"
            dismiss.PerformClick()
            check editor.IsDisposed "The footer close button left the border editor open"
            Application.DoEvents()
            settings.clearCaches()
            check (api.getValue "groupBorderStyle" :?> GroupBorderStyle = {style with color=Some(AccentColor WindowsAccent)})
                  "Closing or reloading discarded the saved global style or its Windows source"
            try
                for code,_,_ in Localization.languages do
                    Localization.setPreference code
                    let sample = {GroupBorderStyle.Default with radius=8;includeTabs=true;color=Some(PaletteColor 1)}
                    use localized = new BorderEditorWindow(sample,GroupBorder.color true Color.Blue None,tr Strings.TabMenu.borderPreview,ignore,isGlobal=true)
                    localized.Show()
                    check (localized.Text=tr Strings.TabMenu.globalBorder && (tr (Strings.TabMenu.borderPercent 37)).Contains("37"))
                          ("Missing localized border text for "+code)
                    let help = localized.Controls.["border-corner-help"] :?> SettingsHelpButton
                    let corners =
                        localized.Controls |> Seq.cast<Control>
                        |> Seq.find(fun c -> c :? Label && c.Text=tr Strings.TabMenu.borderMatch)
                    check (corners.Right<=help.Left && (corners.GetPreferredSize(Size.Empty).Width>Dpi.scale 280 ||
                           corners.Width>=corners.GetPreferredSize(Size.Empty).Width))
                          (code+" corner label wraps unnecessarily or overlaps its help icon")
                    check (help.Visible && help.Right<localized.MatchWindow.Left && help.AccessibleDescription=tr Strings.TabMenu.borderCornerHint)
                          (code+" missing or misplaced corner help")
                    for c in localized.Controls |> Seq.cast<Control> do
                        if c :? Label && c.Visible then
                            let needed = c.GetPreferredSize(Size(c.Width,0))
                            check (needed.Height<=c.Height) (sprintf "%s border label clipped: %s (%A in %A)" code c.Text needed c.Size)
                    if code="zh" || code="fr" then
                        use shot = new Bitmap(localized.Width,localized.Height)
                        localized.DrawToBitmap(shot,Rectangle(Point.Empty,shot.Size))
                        shot.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","border-editor-"+code+".png"),ImageFormat.Png)
            finally Localization.setPreference preference
            api.setValue("groupBorderStyle",box GroupBorderStyle.Default)
            api.setValue("showGroupBorders",box false)
            Application.DoEvents()
            let render name =
                use image = snapshot()
                image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","appearance-preview-"+name+".png"),ImageFormat.Png)
            for value,dock in ["Horizontal",TabDockTop;"Bottom",TabDockBottom;"Left",TabDockLeft;"Right",TabDockRight] do
                api.setValue("tabPosition",box value)
                Application.DoEvents()
                check (preview.Position=dock) "Appearance preview did not follow the live tab position"
                let row key = (controls appearance.control |> Seq.find(fun c -> c.Name=key)).Parent :?> SettingsRow
                for key in ["tabColumnWidth";"tabStyle";"tabHeight";"tabMaxWidth";"tabOverlap";"tabIndentNormal"] do
                    check (not (row key).Collapsed) "Global tab position hid settings needed by a group's own layout"
                let bounds = preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)
                check (bounds.Left>=0 && bounds.Right<=preview.Width && bounds.Bottom<=preview.Height) "Preview tabs overflow their panel"
                if preview.IsRow then
                    check (preview.Height=max (Dpi.scale 100) (ThemeService.currentAppearance().scaled.tabHeight+Dpi.scale 56+2))
                          (sprintf "Horizontal preview did not use the compact 100px height for %s: %d" value preview.Height)
                else
                    check (preview.Height>=Dpi.scale 145)
                          (sprintf "Vertical preview shrank below 145px for %s: %d" value preview.Height)
                if dock=TabDockLeft || dock=TabDockRight then
                    check (bounds.Width=Dpi.scale (beforeWidth :?> int)) "Vertical preview ignored the column width"
                    check ((dock=TabDockLeft && bounds.Left=Dpi.scale 16) ||
                           (dock=TabDockRight && bounds.Right=preview.Width-Dpi.scale 16)) "Vertical preview is on the wrong edge"
                if dock=TabDockBottom then
                    check (bounds.Width=preview.Width-Dpi.scale 32 && bounds.Bottom=preview.Height-Dpi.scale 14)
                          "A bottom preview did not put its row at the foot of the panel"
                    use image = snapshot()
                    let frameFill = image.GetPixel(Dpi.scale 8,preview.Height/2)
                    check (image.GetPixel(preview.Width/2,Dpi.scale 14)<>frameFill) "A bottom preview left no window above its row"
                    let mid = bounds.Top+bounds.Height/2
                    check (seq {bounds.Left..bounds.Right-1} |> Seq.exists(fun x -> image.GetPixel(x,mid)<>frameFill))
                          "A bottom preview drew no tabs in its row"
                if dock<>TabDockTop then
                    use standard = snapshot()
                    api.setValue("tabBarMode",box "Unified")
                    Application.DoEvents()
                    use unified = snapshot()
                    check (standard.Size=unified.Size &&
                           (seq { for y in 0..standard.Height-1 do
                                      for x in 0..standard.Width-1 do
                                          yield standard.GetPixel(x,y)=unified.GetPixel(x,y) } |> Seq.forall id))
                          (sprintf "Unified changed the %s preview" value)
                    api.setValue("tabBarMode",box "Standard")
                    Application.DoEvents()
                render value
                let edge = if dock=TabDockBottom then Dpi.scale 14 else preview.Height-Dpi.scale 14
                let edgeColor() =
                    use image = snapshot()
                    image.GetPixel(preview.Width/2,edge).ToArgb()
                let original = edgeColor()
                api.setValue("showGroupBorders",box true)
                Application.DoEvents()
                let ink = if SystemInformation.HighContrast then SystemColors.Highlight else (SettingsColors.current()).accent
                check (edgeColor()=ink.ToArgb()) ("Missing preview border for "+value)
                render (value+"-border")
                api.setValue("borderIncludesTabs",box true)
                Application.DoEvents()
                render (value+"-joined")
                if preview.IsRow then
                    use image = snapshot()
                    let y = if dock=TabDockTop then bounds.Top+1 else bounds.Bottom-2
                    check (seq {bounds.Left..bounds.Right-1} |> Seq.exists(fun x -> image.GetPixel(x,y).ToArgb()=ink.ToArgb()))
                          ("Missing tab outline in "+value)
                api.setValue("borderIncludesTabs",box false)
                api.setValue("showGroupBorders",box false)
                Application.DoEvents()
                check (edgeColor()=original) ("Preview retained a disabled border for "+value)
            width.Value <- decimal(fst SettingsCatalog.columnWidthRange)
            Application.DoEvents()
            check (preview.ColumnWidth=48 && (preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)).Width=Dpi.scale 48)
                  "Vertical preview did not shrink to an icon rail"
            width.Value <- 220M
            Application.DoEvents()
            let initialBounds = preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)
            width.Value <- 280M
            Application.DoEvents()
            check (preview.ColumnWidth=280 && (preview.TabBounds(ThemeService.currentAppearance().scaled.tabHeight)).Width>initialBounds.Width)
                  "Column width editor did not resize the vertical preview"
            let reset = controls appearance.control |> Seq.pick(function :? SettingsResetButton as b when b.Name="reset-tab-layout" -> Some b | _ -> None)
            check reset.Offered "A changed column width did not offer layout reset"
            reset.PerformClick()
            Application.DoEvents()
            check (api.getValue("tabColumnWidth")=box SettingsCatalog.columnWidthDefault && width.Value=decimal SettingsCatalog.columnWidthDefault)
                  "Layout reset did not restore the column width"
            api.setValue("tabPosition",beforePosition)
            api.setValue("tabColumnWidth",beforeWidth)
            Application.DoEvents()
        let tiles = controls appearance.control |> Seq.choose (function :? SettingsThemeTile as tile -> Some tile | _ -> None) |> Seq.toList
        check (tiles.Length=3) "Missing theme preview choices"
        let themePanel = appearance.control.Controls.Find("theme",true).[0]
        let themeLabel = controls appearance.control |> Seq.find (fun c -> c :? Label && c.Text = tr Strings.Settings.theme.caption)
        check (obj.ReferenceEquals(themeLabel.Parent,themePanel.Parent) &&
               themeLabel.Right <= themePanel.Left &&
               themeLabel.Top < themePanel.Bottom && themePanel.Top < themeLabel.Bottom)
              "Theme heading did not sit beside the theme tiles on the same row"
        let lightTile = tiles |> List.find (fun tile -> tile.Text=tr Strings.Appearance.light)
        lightTile.Checked <- true
        Application.DoEvents()
        check (api.getValue("tabThemeMode") :?> string = "light") "Theme tile does not apply its mode"
        check (tiles |> List.filter(fun tile -> tile.Checked) |> List.length = 1) "Theme tiles are not mutually exclusive"
        use tileImage = new Bitmap(lightTile.Width,lightTile.Height)
        lightTile.DrawToBitmap(tileImage,Rectangle(Point.Empty,tileImage.Size))
        check (tileImage.GetPixel(tileImage.Width/2,2).ToArgb()=(SettingsColors.current()).accent.ToArgb())
              "The selected theme tile should have an accent border"
        api.setValue("tabThemeMode",box "dark")
        Application.DoEvents()
        // Text that would be hard to read on a tab colour is adjusted there, and the page says where.
        do
            let before = settings.settings.appearance
            let pink,green = Color.FromArgb(0xA9,0x79,0x79),Color.FromArgb(0x71,0xD5,0x1A)
            api.updateAppearance(fun s -> {s with darkPalette={s.darkPalette with tabTextColor=pink;tabActiveBgColor=green};useCustomColors=true;darkPreset=ThemePresets.customKey})
            Application.DoEvents()
            let noteShown () = controls appearance.control |> Seq.exists(fun c -> c :? Label && c.Visible && c.Text = tr Strings.Appearance.textAdjusted)
            check (noteShown()) "The page does not say the text colour is adjusted"
            api.updateAppearance(fun _ -> before)
            Application.DoEvents()
            check (not (noteShown())) "The contrast note stays after the colours read well again"
        api.setValue("tabThemeMode",box "light")
        Application.DoEvents()
        // Filled by automatic color coding, every tab has its own color: the background rows change
        // nothing then, so their editors are disabled; no note shifts the page. Tabs colored only from their menu leave them working.
        do
            let combo name = controls appearance.control |> Seq.pick(function :? SettingsCombo as c when c.Name=name -> Some c | _ -> None)
            let mode,style = combo "tab-color-mode",combo "tab-color-style"
            let editor key = controls appearance.control |> Seq.find(fun c -> c.Name=key)
            // Rows a fill replaces are hidden rather than greyed out, so they do not look like they apply.
            let shown key = (editor key).Enabled && not ((editor key).Parent :?> SettingsRow).Collapsed
            let off key = not (shown key)
            let on key = shown key
            let backgrounds = ["tabActiveBgColor";"tabHighlightBgColor";"tabNormalBgColor"]
            let modeBefore,styleBefore = mode.SelectedIndex,style.SelectedIndex
            check (api.getValue("tabColorStyle")=box "Fill" || styleBefore>=0) "Tab color style has no value"
            mode.SelectedIndex <- 1
            style.SelectedIndex <- 0
            Application.DoEvents()
            check (api.getValue("tabColorMode")=box "ByWindow" && api.getValue("tabColorStyle")=box "Fill") "Color coding choices are not bound to their settings"
            // The text is chosen for each colour too, so its row goes with the backgrounds.
            check (backgrounds |> List.forall off && off "tabTextColor")
                  "Tab colours a fill decides are still shown"
            style.SelectedIndex <- 1
            Application.DoEvents()
            check (backgrounds |> List.forall on && on "tabTextColor") "A stripe left the tab colours turned off"
            style.SelectedIndex <- 0
            mode.SelectedIndex <- 0
            Application.DoEvents()
            check (backgrounds |> List.forall on) "Color coding off left the tab backgrounds turned off"
            mode.SelectedIndex <- modeBefore
            style.SelectedIndex <- styleBefore
            Application.DoEvents()
        // A reset with nothing to undo is not offered; an edit offers it again.
        do
            let before = settings.settings.appearance
            let button name = controls appearance.control |> Seq.pick(function :? SettingsResetButton as b when b.Name=name -> Some b | _ -> None)
            let colors,layout = button "reset-colors",button "reset-tab-layout"
            api.updateAppearance(fun s -> {s with lightPalette=Theme.lightPalette;lightPreset="Default";presetEdits=Map.empty
                                                  useCustomColors=true;geometry=Theme.defaultGeometry})
            Application.DoEvents()
            check (not colors.Offered && not layout.Offered) "Reset buttons are offered with nothing to reset"
            // Nothing to reset: its place kept beside the heading, but out of the Tab order.
            check ([colors;layout] |> List.forall(fun button -> button.Visible && not button.TabStop))
                  "A reset button with nothing to reset left its place or stayed in the Tab order"
            api.updateAppearance(fun s -> {s with lightPalette={s.lightPalette with tabActiveBgColor=Color.Red};geometry={s.geometry with height=30}})
            Application.DoEvents()
            check (colors.Offered && layout.Offered) "Reset buttons are not offered after an edit"
            check (colors.TabStop && layout.TabStop) "Reset buttons are left out of the Tab order after an edit"
            colors.PerformClick()
            layout.PerformClick()
            Application.DoEvents()
            check (not colors.Offered && not layout.Offered) "Reset buttons are still offered after resetting"
            // A disabled button hands its focus on, and the tab height field it reached showed as selected.
            check (colors.Enabled && layout.Enabled) "A reset button was disabled, so its focus moved to the next field"
            api.updateAppearance(fun s -> {s with geometry={s.geometry with height=30}})
            Application.DoEvents()
            layout.Offered <- false
            layout.PerformClick()
            Application.DoEvents()
            check (settings.settings.appearance.geometry.height=30) "A reset button that is not offered still reset"
            api.updateAppearance(fun _ -> before)
            Application.DoEvents()
        let ap = appearance.control :?> SettingsPage
        check (ap.contentTable.Height>500) "Appearance page failed to lay out on first visit"
        let scroll = controls ap |> Seq.choose (function :? SettingsScrollBar as s -> Some s | _ -> None) |> Seq.head
        let callKey key =
            typeof<SettingsScrollBar>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.Public).Invoke(scroll,[|box(new KeyEventArgs(key))|]) |> ignore
        let originalTop = ap.contentTable.Top
        callKey Keys.End
        check (ap.contentTable.Top < originalTop) "Keyboard scrolling did not move content"
        check (ap.contentTable.Bottom <= ap.Height) "Last setting is unreachable"
        callKey Keys.Home
        check (ap.contentTable.Top=originalTop) "Home did not restore scroll position"
        // An invalid future mode falls back safely, and high contrast overrides custom colours.
        check (ThemeMode.parse "unknown"=SystemTheme) "Unknown mode was not normalized"
        let accessible = Theme.resolve DarkTheme true true true (TabGeometry.fromAppearance geometry) (TabPalette.fromAppearance custom) (TabPalette.fromAppearance custom)
        check (accessible.tabTextColor.ToArgb()=SystemColors.WindowText.ToArgb()) "High contrast ignored"
        form.Close()
        // Search metadata must remain available without realizing any unopened pages.
        let mutable generalLoads = 0
        let mutable appearanceLoads = 0
        let mutable unusedLoads = 0
        let lazyFrame = DesktopManagerForm(viewFactories=[
            GeneralSettings,"General",(fun () -> generalLoads <- generalLoads+1; GeneralView() :> ISettingsView)
            AppearanceSettings,"Appearance",(fun () -> appearanceLoads <- appearanceLoads+1; AppearanceView() :> ISettingsView)
            ProgramSettings,"App rules",(fun () -> unusedLoads <- unusedLoads+1; placeholder ProgramSettings "App rules") ])
        use lazyForm = lazyFrame.window
        lazyForm.ShowInTaskbar <- false
        lazyForm.StartPosition <- FormStartPosition.Manual
        lazyForm.Location <- Point(-12000,-12000)
        WinUserApi.ShowWindow(lazyForm.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
        Application.DoEvents()
        check (generalLoads=1 && appearanceLoads=0 && unusedLoads=0) "Opening the frame eagerly loads pages"
        // The English description fits on one line. Longer translations must fit without clipping.
        let sessionNote = controls lazyForm |> Seq.find(fun control -> control :? Label && control.Text=tr Strings.Settings.restoreSession.description)
        let room = sessionNote.ClientSize
        let needed = TextRenderer.MeasureText(sessionNote.Text,sessionNote.Font,Size(room.Width,Int32.MaxValue),
                                              TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak)
        check (needed.Width<=room.Width && needed.Height<=room.Height)
              (sprintf "The session restore description needs %A, got %A" needed room)
        if Localization.current()="en" then
            let oneLine = TextRenderer.MeasureText("Xg",sessionNote.Font).Height
            check (room.Height<oneLine*3/2) (sprintf "The session restore description wraps: %d px for a %d px line" room.Height oneLine)
        let lazySearch = searchInput lazyForm
        lazySearch.Text <- "标签高度"
        Application.DoEvents()
        let lazyResults = searchResults lazyForm
        check (lazyResults.Items.Count=1 && appearanceLoads=0) "Search loads pages or fails bilingual matching"
        api.setValue("tabThemeMode",box "dark")
        Application.DoEvents()
        check (appearanceLoads=0 && unusedLoads=0) "Theme refresh loads hidden pages"
        lazyResults.SelectedIndex <- 0
        typeof<ListBox>.GetMethod("OnKeyDown",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(lazyResults,[|box(new KeyEventArgs(Keys.Enter))|]) |> ignore
        Application.DoEvents()
        check (appearanceLoads=1) "Search navigation did not realize its page"
        let heightEditor = lazyForm.Controls.Find("tabHeight",true) |> Array.head
        // The off-screen form is intentionally not activated: inspect its selected control, not OS focus.
        check (obj.ReferenceEquals(lazyForm.ActiveControl,heightEditor) || heightEditor.Contains(lazyForm.ActiveControl)) "Search did not select the exact setting"
        let targetPage = heightEditor.Parent
        let location = lazyForm.PointToClient(heightEditor.PointToScreen(Point.Empty))
        check (location.Y>=0 && location.Y+heightEditor.Height<=lazyForm.ClientSize.Height) "Search target remains below the viewport"
        lazySearch.Text <- "xyz"
        lazySearch.Clear()
        Application.DoEvents()
        check (lazyForm.Controls.Find("tabHeight",true).Length=1 && generalLoads=1 && appearanceLoads=1) "Clearing search loses the current page or recreates it"
        lazyForm.Close()
        check (unusedLoads=0) "Closing the frame constructs unused pages"
        // A failed page must leave the cache retryable and the host layout usable.
        let retryScope = CellScope()
        let mutable attempts = 0
        let retryValue = retryScope.cache(fun () ->
            attempts <- attempts+1
            if attempts=1 then failwith "transient initialization failure"
            42)
        try retryValue() |> ignore with _ -> ()
        check (not retryScope.inComputation && retryValue()=42) "Failed computation poisoned the cache"
        try
            for code,_,_ in Localization.languages do
                Localization.setPreference code
                let sample = WorkspaceView()
                use page = sample.panel
                page.Font <- SettingsUi.bodyFont()
                let methodName = tr Strings.Workspaces.matchMethod
                let labelWidth = WorkspaceView.editLabelWidth [ChoiceField(methodName,[||],ref 0)]
                check (labelWidth>=TextRenderer.MeasureText(methodName,page.Font).Width+Dpi.scale 8)
                      (code+" wraps the workspace match method in the middle of a word")
                let caption = controls page |> Seq.find(fun c -> c :? Label && c.Text=tr Strings.Workspaces.launchMissing)
                let toggle = controls page |> Seq.find(fun c -> c :? SettingsToggle && c.AccessibleName=tr Strings.Workspaces.launchMissing)
                let bounds (control:Control) = sample.parts.RectangleToClient(control.RectangleToScreen(control.ClientRectangle))
                page.CreateControl()
                for width in [616;840;616] do
                    page.Size <- Size(Dpi.scale width,Dpi.scale 690)
                    page.PerformLayout()
                    let save,restore = bounds sample.newButton,bounds sample.restoreButton
                    let label,switch = bounds caption,bounds toggle
                    check (save.Right<=restore.Left && restore.Right<=sample.parts.Width &&
                           (restore.Right<=label.Left || restore.Bottom<=label.Top) && label.Right<=switch.Left &&
                           switch.Right=sample.parts.Width && switch.Bottom<=sample.parts.Height)
                          (sprintf "%s workspace toolbar overflows at %d: %A %A %A %A in %A" code width save restore label switch sample.parts.Size)
        finally Localization.setPreference preference
        let workspace = WorkspaceView() :> ISettingsView
        let mutable failPage = true
        let failingPage =
            { new ISettingsView with
                member _.key = LayoutSettings
                member _.title = "Workspaces"
                member _.control =
                    if failPage then failPage <- false; failwith "page initialization failure"
                    workspace.control }
        let recovery = DesktopManagerForm(views=[GeneralView() :> ISettingsView; AppearanceView() :> ISettingsView; failingPage])
        use recoveryForm = recovery.window
        recoveryForm.ShowInTaskbar <- false
        recoveryForm.StartPosition <- FormStartPosition.Manual
        recoveryForm.Location <- Point(-12000,-12000)
        try recovery.showView(LayoutSettings) with _ -> ()
        recovery.showView(AppearanceSettings)
        Application.DoEvents()
        let tile = controls recoveryForm |> Seq.choose(function :? SettingsThemeTile as tile -> Some tile | _ -> None) |> Seq.head
        check (tile.Width>Dpi.scale 80) "Failed navigation left host layout suspended"
        recovery.showView(LayoutSettings)
        Application.DoEvents()
        check (workspace.control.Width>Dpi.scale 300) "Workspace page failed to initialize or lay out"
        let workspaces = workspace :?> WorkspaceView
        let auto = controls workspace.control |> Seq.pick(function
            | :? SettingsToggle as toggle when toggle.AccessibleName=tr Strings.Workspaces.launchMissing -> Some toggle
            | _ -> None)
        check (auto.Checked && workspaces.wm.autoLaunchMissing) "Manual workspace restores should launch missing apps by default"
        auto.Checked <- false
        check (not workspaces.wm.autoLaunchMissing) "Workspace page did not disable automatic launch"
        api.setValue(SettingsCatalog.toggleKey "workspace-launch-missing",box true)
        Application.DoEvents()
        check auto.Checked "Workspace page did not follow the command palette setting"
        let exe = Application.ExecutablePath
        let missing = WorkspaceWindow(processPath=exe,title="Another window")
        let pending = [WorkspaceGroup() :> Dynamic,missing]
        let original = { WorkspaceRestoreResult.Of("Test",0,[],[]) with openApps=[exe];pending=pending@pending }
        check ((workspaces.wm.manualResult original).launchable=[exe] && original.launchable.IsEmpty)
              "A manual restore should request one initial launch for a running app without changing startup restore"
        let templates = workspaces.templateList
        check (not workspaces.openTemplateButton.Enabled && not templates.ExpandOnDoubleClick && not workspaces.list.ExpandOnDoubleClick)
              "Templates must require selection to open and both lists must activate for editing"
        let recipe = { id="test-template"; name="Development"; items=[WindowLaunch.item @"C:\Apps\Editor.exe"] }
        GroupTemplates.update recipe
        Application.DoEvents()
        check (workspaces.openTemplateButton.Enabled && templates.SelectedItem.Text=recipe.name &&
               templates.SelectedItem.Values.[1]="Editor" && not workspaces.restoreButton.Enabled)
              "Saving a template did not select it independently of the workspace tree"
        let label text = controls workspace.control |> Seq.find(fun control -> control :? Label && control.Text=text)
        let toPage (control:Control) = workspace.control.PointToClient(control.Parent.PointToScreen(control.Location))
        let nowAt = toPage (label (tr Strings.Workspaces.groupsNow))
        let editAt = toPage workspaces.editGroupsButton
        let savedAt = toPage (label (tr Strings.Workspaces.savedWorkspaces))
        let restoreAt = toPage workspaces.restoreButton
        let templateAt = toPage templates
        check (editAt.Y<(toPage (label (tr Strings.GroupTemplates.title))).Y &&
               (toPage workspaces.openTemplateButton).Y<templateAt.Y && templateAt.Y+templates.Height<=savedAt.Y &&
               templates.Width>Dpi.scale 300) "The template list did not fit between groups and saved workspaces"
        check (nowAt.Y<editAt.Y && editAt.Y+workspaces.editGroupsButton.Height<=savedAt.Y && savedAt.Y<restoreAt.Y)
              (sprintf "The Workspaces page did not stand its groups now over its saved workspaces: %A %A %A %A" nowAt editAt savedAt restoreAt)
        check (workspaces.editGroupsButton.Width<workspace.control.Width/2) (sprintf "The editor's button stretched across the page: %d" workspaces.editGroupsButton.Width)
        // The sidebar names the page; it starts with its first part, not its name again.
        check (controls workspace.control |> Seq.forall(fun control -> not (control :? Label && control.Visible && control.Text=tr Strings.Pages.workspaces)))
              "The Workspaces page repeated its name over its parts"
        let beside (note:Control) (button:Control) =
            let n,b = toPage note,toPage button
            n.X>=b.X+button.Width && n.Y<b.Y+button.Height && n.Y+note.Height>b.Y
        for note,title in [workspaces.nowNote,Strings.Workspaces.groupsNow;workspaces.savedNote,Strings.Workspaces.savedWorkspaces] do
            check (beside note (label (tr title)) && note.Right=note.Parent.ClientSize.Width && note.TextAlign=ContentAlignment.MiddleRight)
                  "A workspace description is not right aligned beside its heading"
        check (api.getValue "workspaceIncludeIndependent" :?> bool) "Workspace saves should include ungrouped windows by default"
        check (controls workspace.control |> Seq.forall(fun control -> control.AccessibleName<>tr Strings.Workspaces.includeIndependent && control.Text<>tr Strings.Workspaces.includeIndependent))
              "The ungrouped windows option should only appear in the command palette"
        let caption = label (tr Strings.Workspaces.launchMissing)
        // Keep the label and switch together below the buttons only when they cannot fit beside them.
        let occupied (c:Control) = c.Width+c.Margin.Horizontal
        let rowWidth = occupied workspaces.newButton + occupied workspaces.restoreButton + occupied caption + occupied auto
        let aligned =
            if rowWidth<=workspaces.parts.ClientSize.Width then beside caption workspaces.restoreButton
            else (toPage caption).Y>=restoreAt.Y+workspaces.restoreButton.Height
        check (aligned && beside auto caption && auto.Right=auto.Parent.ClientSize.Width)
              (sprintf "The automatic launch switch is misplaced: row %d, available %d" rowWidth workspaces.parts.ClientSize.Width)
        // Every match method but the regular expression stays in full view under a row's overlaid
        // edit and delete.
        let _,methodWidth = workspaces.list.ColumnSpans.[2]
        for kind in [WorkspaceWindowTitleMatchType.ExactMatch;WorkspaceWindowTitleMatchType.StartsWith;WorkspaceWindowTitleMatchType.EndsWith;WorkspaceWindowTitleMatchType.Contains] do
            let text = MatchTypeText.label kind
            let width = TextRenderer.MeasureText(text,workspaces.list.Font,Size.Empty,TextFormatFlags.NoPadding).Width
            check (Dpi.scale 4+width<=methodWidth-Dpi.scale (SettingsTreeList.OverlayReach 2)) (sprintf "%s would hide under a row's edit and delete: %d of %d" text width methodWidth)
        let helpAt = toPage workspaces.helpButton
        check (helpAt.X>savedAt.X && abs(helpAt.Y-savedAt.Y)<Dpi.scale 12) (sprintf "The help is not beside the saved part's heading: %A %A" helpAt savedAt)
        let saveAt = toPage workspaces.newButton
        check (editAt.X=saveAt.X) (sprintf "The two parts' buttons do not line up: %A %A" editAt saveAt)
        recoveryForm.ClientSize <- Size(Dpi.scale 1000,Dpi.scale 720)
        Application.DoEvents()
        use shot = new Bitmap(recoveryForm.ClientSize.Width,recoveryForm.ClientSize.Height)
        recoveryForm.DrawToBitmap(shot,Rectangle(Point.Empty,recoveryForm.ClientSize))
        shot.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","settings-workspaces.png"))
        GroupTemplates.update { recipe with name="Revised" }
        check (templates.SelectedItem.Text="Revised") "Editing a template left stale data on the page"
        GroupTemplates.delete recipe.id
        check (templates.Roots.Count=0 && not templates.ShowHeader && templates.EmptyText="") "The empty template list should stay blank"
        check (isNull templates.SelectedItem && not workspaces.openTemplateButton.Enabled) "Deleted template still available to open"
        // This layout fixture supplies its own ungrouped row and has no running program to enumerate.
        api.setValue(SettingsCatalog.toggleKey "workspace-include-independent",box false)
        // A newly saved workspace goes below the earlier ones, selected.
        try
            Localization.setPreference "en"
            workspaces.wm.create()
            Localization.setPreference "ar"
            workspaces.wm.create()
            let names = workspaces.wm.workspaces.list |> List.map(fun ws -> ws.name)
            check (names=["Workspace 1";Strings.Workspaces.workspace.ar+" 2"])
                  (sprintf "Changing language restarted the numbering or changed an existing name: %A" names)
        finally Localization.setPreference preference
        let tree = workspaces.list
        check ((tree.Roots |> Seq.map(fun row -> row.Tag) |> Seq.toList)=(workspaces.wm.workspaces.list |> List.map box))
              "Workspace rows are not in the order saved"
        check (not(isNull tree.SelectedItem) && obj.ReferenceEquals(tree.SelectedItem,Seq.last tree.Roots)) "A newly saved workspace was not the last row, selected"
        let latest = List.last workspaces.wm.workspaces.list
        let ungrouped = WorkspaceGroup(independent=true)
        ungrouped.addWindow(WorkspaceWindow(name="Editor",title="Document",processPath="",matchType=WorkspaceWindowTitleMatchType.ExactMatch,zorder=0))
        let savedGroup = WorkspaceGroup(name="Development")
        let paths = [Application.ExecutablePath;typeof<Settings>.Assembly.Location;Application.ExecutablePath]
        for path in paths do
            savedGroup.addWindow(WorkspaceWindow(name=Path.GetFileName path,title="Not an argument",processPath=path,
                                                matchType=WorkspaceWindowTitleMatchType.ExactMatch,zorder=0))
        latest.addGroup(savedGroup)
        latest.addGroup(ungrouped)
        workspaces.onWorkspaceAdded(latest)
        let folder = tree.SelectedItem.Children |> Seq.find(fun row -> row.Text=tr Strings.Workspaces.independentWindows)
        check (folder.Expanded && folder.Children.Count=1) "Ungrouped windows did not expand with the new workspace"
        let groupRow = tree.SelectedItem.Children |> Seq.find(fun row -> row.Tag=box savedGroup)
        check (groupRow.Actions=Some [SaveTemplateGlyph;LaunchGroupGlyph;EditGlyph;DeleteGlyph] &&
               not groupRow.AlwaysShowActions && folder.Actions=Some [] && tree.SelectedItem.Actions=None &&
               groupRow.Children.[0].Actions=None && tree.RowActions=[EditGlyph;DeleteGlyph])
              "Launch actions should appear only on hovered saved groups"
        let clickGroupAction index =
            let bounds = tree.RowBounds(groupRow).Value
            let x = bounds.Right-Dpi.scale 8-(3-index)*(Dpi.scale 24+Dpi.scale 2)-Dpi.scale 24/2
            let y = bounds.Top+bounds.Height/2
            let send methodName button =
                typeof<Control>.GetMethod(methodName,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                    .Invoke(tree,[|box(MouseEventArgs(button,1,x,y,0))|]) |> ignore
            send "OnMouseMove" MouseButtons.None
            send "OnMouseDown" MouseButtons.Left
        Notice.install(fun _ _ _ -> ())
        let launches = ResizeArray<GroupTemplateItem>()
        do
            use tracker = new WindowLaunchTracker(start=(fun item -> launches.Add item; null))
            Services.registerLocal tracker
            clickGroupAction 1
            check (List.ofSeq launches=List.map WindowLaunch.item paths && (GroupTemplates.list()).IsEmpty)
                  "Launch group changed the template list or lost the original tab order"
        clickGroupAction 0
        clickGroupAction 0
        let savedTemplates = GroupTemplates.list()
        check (savedTemplates.Length=2 && savedTemplates.[0].name<>savedTemplates.[1].name &&
               savedTemplates |> List.forall(fun entry -> entry.items=List.ofSeq launches))
              "Saving the workspace group overwrote a template or lost repeated applications"
        for entry in savedTemplates do GroupTemplates.delete entry.id
        latest.removeGroup(savedGroup)
        latest.removeGroup(ungrouped)
        // #82: a workspace saved by shortcut, through a model of its own, shows on the open page,
        // so the page's next save keeps it.
        let byShortcut = WorkspaceModel()
        byShortcut.loadSettings()
        let mutable shortcutSaved = None
        byShortcut.create(fun ws -> shortcutSaved <- Some ws.name)
        check (shortcutSaved.IsSome && tree.Roots.Count=byShortcut.workspaces.length &&
               (tree.Roots |> Seq.last).Text=shortcutSaved.Value && shortcutSaved.Value=Localization.plain Strings.Workspaces.workspace+" 3")
              "A workspace saved by shortcut did not show on the open Workspaces page"
        // Opened again, the saved workspaces start collapsed with none selected.
        let reopened = WorkspaceView()
        use reopenedHost = new Panel(Size=Size(900,600))
        reopenedHost.Controls.Add((reopened :> ISettingsView).control)
        check (reopened.list.Roots.Count>=2 && reopened.list.Roots |> Seq.forall(fun row -> not row.Expanded) && isNull reopened.list.SelectedItem)
              "A loaded workspace started expanded or selected"
        let kind (button:Button) = (button :?> SettingsActionButton).Kind
        check (kind reopened.restoreButton=SettingsButtonKind.Primary && kind reopened.newButton<>SettingsButtonKind.Primary)
              "Save and Restore look alike"
        workspaces.wm.selected <- WorkspaceGroup(name="Selected group")
        Application.DoEvents()
        check workspaces.restoreButton.Enabled "Restore stayed disabled for a selected group"
        workspaces.wm.selected <- WorkspaceWindow()
        Application.DoEvents()
        check (not workspaces.restoreButton.Enabled) "Restore was enabled for an individual saved window"
        workspaces.wm.selected <- null
        Application.DoEvents()
        check (not workspaces.restoreButton.Enabled) "Restore stayed enabled after clearing selection"
        // Deleting rows one after another selects each, then nothing: Restore takes the last
        // state alone rather than lighting up at each delete.
        Application.DoEvents()
        let mutable flips = 0
        workspaces.restoreButton.EnabledChanged.Add(fun _ -> flips <- flips+1)
        for _ in 1..3 do
            workspaces.wm.selected <- box (workspaces.wm.workspaces.list |> List.last)
            workspaces.wm.remove()
            Application.DoEvents()
        check (flips<=1 && workspaces.restoreButton.Enabled=workspaces.wm.canRestore) (sprintf "Restore flickered while rows were deleted: %d changes" flips)
        recoveryForm.Close()
        use tinyTile = new SettingsThemeTile("system",Size=Size(16,80))
        use tinyImage = new Bitmap(16,80)
        tinyTile.DrawToBitmap(tinyImage,Rectangle(0,0,16,80))
        use emptyShape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,-1.0f,8.0f)) 4.0f
        check (emptyShape.PointCount=0) "Invalid layout geometry created an invalid rounded path"
        check (SettingsCatalog.all |> List.map(fun item -> item.id) |> List.distinct |> List.length = SettingsCatalog.all.Length) "Duplicate setting identifiers"
        let oldCulture = Globalization.CultureInfo.CurrentUICulture
        try
            for code,_,_ in Localization.languages do
                Globalization.CultureInfo.CurrentUICulture <- Globalization.CultureInfo.GetCultureInfo(code)
                let localizedGeneral = GeneralView() :> ISettingsView
                let localizedAppearance = AppearanceView() :> ISettingsView
                let manager = DesktopManagerForm(views=[localizedGeneral;localizedAppearance])
                use localizedForm = manager.window
                localizedForm.ShowInTaskbar <- false
                localizedForm.StartPosition <- FormStartPosition.Manual
                localizedForm.Location <- Point(-12000,-12000)
                WinUserApi.ShowWindow(localizedForm.Handle,ShowWindowCommands.SW_SHOWNOACTIVATE) |> ignore
                Application.DoEvents()
                check (Localization.current()=code && localizedForm.AccessibleName=tr Strings.SettingsWindow.title)
                      ("Settings did not open in "+code)
                check ((localizedGeneral.control :?> SettingsPage).contentTable.Height>500) ("Page did not lay out in "+code)
        finally Globalization.CultureInfo.CurrentUICulture <- oldCulture
        printfn "Theme resolution, custom migration, round-trip, UI notification and settings window checks passed."
    finally
        Environment.CurrentDirectory <- originalDirectory
TestInit.run main
