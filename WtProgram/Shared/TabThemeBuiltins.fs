namespace Bemo

open System.Drawing

/// One entry owns its stable key, display name and available profiles.
module TabThemeBuiltins =
    let private theme category id name light dark : TabThemeDefinition =
        { schemaVersion=1; id=id; name=name; category=category; author=None; light=light; dark=dark }

    let private classic id name light dark =
        theme ClassicTheme id name (Some(TabTheme.plain light)) (Some(TabTheme.plain dark))

    /// Only the selected tab follows the Windows shade. Copies retain the live token.
    let private adaptive palette =
        PaletteSpec {TabTheme.fixedColors palette with activeBg=(AccentToken AdaptiveAccent)}

    let private tints (basis:TabPalette) text active hover inactive border =
        TabTheme.fixedPalette
            { basis with tabTextColor=Color.FromRGB text; tabActiveBgColor=Color.FromRGB active
                         tabHighlightBgColor=Color.FromRGB hover; tabNormalBgColor=Color.FromRGB inactive
                         tabBorderColor=Color.FromRGB border }

    let private colour rgb = FixedColor(Color.FromRGB rgb)
    let private variant (basis:TabPalette) active inactive hover border text activeText inactiveText accent =
        let palette =
            PaletteSpec {
                text=colour text; activeBg=colour active; hoverBg=colour hover; inactiveBg=colour inactive
                border=colour border; flashBg=FixedColor basis.tabFlashBgColor }
        { TabTheme.plain palette with
            activeText=Some(colour activeText); inactiveText=Some(colour inactiveText); accent=Some accent }

    let private light = variant Theme.lightPalette
    let private dark = variant Theme.darkPalette
    let private edge (v:TabThemeVariant) = {v with indicator=Some "Edge"}
    let private gradient last angle (v:TabThemeVariant) = {v with fill=GradientSpec(colour last,angle)}
    let private glass (v:TabThemeVariant) = {v with fill=GlassSpec GlassOptions.defaults; indicator=Some "Edge"}
    let private material kind (v:TabThemeVariant) = {v with fill=MaterialSpec kind}
    let private picture resource =
        use stream = typeof<TabImage>.Assembly.GetManifestResourceStream(resource:string)
        use buffer = new System.IO.MemoryStream()
        stream.CopyTo(buffer)
        TabImage.TryRead(System.Convert.ToBase64String(buffer.ToArray())) |> Option.get

    let private landscape variant (v:TabThemeVariant) =
        let panorama = picture ("MountainLakePanorama"+variant+".png")
        let side = picture ("MountainLake"+variant+".png")
        let image = panorama.TryWithSide(side) |> Option.get
        {v with fill=ImageSpec(image,AcrossStrip); indicator=Some "Edge"}
    let private decorated motif light dark =
        let kind = Decorative motif
        let _,id,name = TabTheme.materials |> List.find(fun (m,_,_) -> m=kind)
        let profile v = Some {material kind v with indicator=Some "Off"}
        theme StyledTheme id name (profile light) (profile dark)
    let private stroke width active inactive (v:TabThemeVariant) =
        {v with stroke=Some {activeWidth=width; inactiveWidth=1; activeColor=Option.map colour active; inactiveColor=Option.map colour inactive}}

    /// Keep the original palettes and effects for existing settings and shortcuts.
    let internal retired = [
        theme StyledTheme "underline" Strings.Appearance.underline
            (Some(light 0xF3F3F3 0xF3F3F3 0xE8E8E8 0xDDDDDD 0x444444 0x111111 0x666666 (AccentToken AdaptiveAccent) |> edge))
            (Some(dark 0x181818 0x181818 0x262626 0x111111 0xCCCCCC 0xFFFFFF 0x9A9A9A (AccentToken AdaptiveAccent) |> edge))
        theme StyledTheme "minimal-outline" Strings.Appearance.minimalOutline
            (Some(light 0xFFFFFF 0xFAFAFA 0xF0F0F0 0xCFCFD6 0x555555 0x7C3AED 0x777777 (colour 0x7C3AED) |> stroke 2 None None))
            (Some(dark 0x1E1E24 0x18181D 0x25252E 0x383846 0xC8C8D4 0xA78BFA 0x8E8E9E (colour 0xA78BFA) |> stroke 2 None None))
    ]

    let all = [
        classic "Default" Strings.Appearance.defaultPreset (TabTheme.fixedPalette Theme.lightPalette) (TabTheme.fixedPalette Theme.darkPalette)
        classic "Accent" Strings.Themes.windowsAllTabs AccentTints AccentTints
        classic "adaptive-accent" Strings.Themes.windowsActiveTab (adaptive Theme.lightPalette) (adaptive Theme.darkPalette)
        classic "Ocean" Strings.Settings.tabColorNames.[1]
            (tints Theme.lightPalette 0x17324D 0xF5FAFF 0xE0ECF7 0xBCD0E3 0x8BA8C2)
            (TabTheme.fixedPalette Theme.bluePalette)
        classic "Teal" Strings.Settings.tabColorNames.[14]
            (tints Theme.lightPalette 0x163E38 0xF2FCF9 0xDCEFE9 0xB5D8CE 0x7DA99D)
            (tints Theme.darkPalette 0xDFF5F0 0x122B29 0x22413E 0x365B56 0x6F9991)
        classic "Forest" Strings.Settings.tabColorNames.[4]
            (tints Theme.lightPalette 0x213C2B 0xF6FBF5 0xE1EEDF 0xC0D5BE 0x8CA889)
            (tints Theme.darkPalette 0xE4EEE6 0x19251D 0x2C3E31 0x455C4B 0x718778)
        classic "Sand" Strings.Appearance.sand
            (tints Theme.lightPalette 0x44382B 0xFFFCF5 0xF0E9D9 0xDCD0B6 0xAA9876)
            (tints Theme.darkPalette 0xF3EDE2 0x2A251F 0x40382D 0x5B5041 0x99866D)
        classic "Amber" Strings.Appearance.amber
            (tints Theme.lightPalette 0x50351C 0xFFFAF1 0xFBEACF 0xEED2A9 0xBC9765)
            (tints Theme.darkPalette 0xFFF0DC 0x302217 0x493321 0x66492E 0xAB8254)
        classic "Rose" Strings.Settings.tabColorNames.[11]
            (tints Theme.lightPalette 0x522A30 0xFEF8F8 0xF7E1E4 0xE8C3C9 0xB78C94)
            (tints Theme.darkPalette 0xFCE7E8 0x311D21 0x482D32 0x634248 0xA4767E)
        classic "Plum" Strings.Settings.tabColorNames.[6]
            (tints Theme.lightPalette 0x402B52 0xFCF8FF 0xEEE2F6 0xD8C4E6 0xA28BB4)
            (tints Theme.darkPalette 0xF1E8FA 0x281E33 0x3D2F4C 0x554267 0x927BA6)
        classic "Slate" Strings.Appearance.slate
            (tints Theme.lightPalette 0x293440 0xF7F9FC 0xE3E9F0 0xC4CEDA 0x919FAF)
            (tints Theme.darkPalette 0xEDF1F5 0x20262E 0x323C48 0x485564 0x7B8B9E)

        theme EditorTheme "nord" Strings.Appearance.nord
            (Some(light 0xCEF4FF 0xD8E4EE 0xE7F5FA 0xB4C7D6 0x34455B 0x005B72 0x4A5E72 (colour 0x08768F)))
            (Some(dark 0x275267 0x2E3440 0x3B4556 0x202B39 0xECEFF4 0xA4EBFF 0xB8C2D3 (colour 0x94C6D5)))
        theme EditorTheme "dracula" Strings.Appearance.dracula
            (Some(light 0xF3E4FF 0xDFD7ED 0xF9EAF8 0xC6B0DF 0x443355 0x7021AC 0x674C80 (colour 0x864DBF)))
            (Some(dark 0x502F70 0x282A36 0x3B324D 0x211A2F 0xF8F8F2 0xE9C5FF 0xBCB3CD (colour 0xC098F9)))
        theme EditorTheme "solarized" Strings.Appearance.solarized
            (Some(light 0xFFF1B0 0xEEE8D5 0xFDF6E3 0xDDD6C1 0x586E75 0x724E00 0x5A5F4A (colour 0x886700)))
            (Some(dark 0x104C4D 0x002B36 0x073D47 0x001F29 0xE3EFE8 0xFFDB75 0x9FB8B8 (colour 0xCFB259)))
        theme EditorTheme "gruvbox" Strings.Appearance.gruvbox
            (Some(light 0xFFE7C1 0xEADBB0 0xF7E5B2 0xC4B385 0x504945 0x954707 0x695635 (colour 0xAF490D)))
            (Some(dark 0x633D1D 0x282828 0x45382D 0x1D2021 0xEBDBB2 0xFFC070 0xBDAE93 (colour 0xFEA052)))
        theme EditorTheme "catppuccin" Strings.Appearance.catppuccin
            (Some(light 0xFFE4F1 0xE0DFED 0xF6EDFA 0xCBC4DC 0x4C4F69 0xA11E65 0x605675 (colour 0xB62B74)))
            (Some(dark 0x563551 0x181825 0x342A40 0x11111B 0xCDD6F4 0xF5C2E7 0xB9B4D0 (colour 0xF5C2E7)))
        theme EditorTheme "tokyo-night" Strings.Appearance.tokyoNight
            (Some(light 0xE5ECFF 0xD4DCF4 0xEDE9FF 0xA4B3DA 0x33467C 0x2D43B8 0x47578A (colour 0x315CC7)))
            (Some(dark 0x2D3C79 0x16161E 0x222947 0x101014 0xC0CAF5 0xBCCEFF 0x919CCB (colour 0x87ABF8)))
        theme EditorTheme "one-dark" Strings.Appearance.oneDark
            (Some(light 0xFFE4E5 0xE0E2E6 0xFBF2F0 0xBFC3CC 0x383A42 0xB01B37 0x535B68 (colour 0xB73632)))
            (Some(dark 0x5C3138 0x21252B 0x38303A 0x181A1F 0xE4E9F0 0xFFB6AC 0xABB2BF (colour 0xE89198)))
        theme EditorTheme "github" Strings.Appearance.github
            (Some(light 0xDAFBE1 0xE4EAF1 0xF6F8FA 0xD0D7DE 0x57606A 0x116329 0x515C68 (colour 0x1A7F37)))
            (Some(dark 0x153F2B 0x0D1117 0x1A2925 0x090D12 0xE6EDF3 0x7EE787 0x9FAAB5 (colour 0x3FB950)))

        theme VividTheme "vivid-green" Strings.Appearance.vividGreen
            (Some(light 0x80C241 0xEDF7E5 0xD5EDBF 0xB5D4A2 0x284619 0x0F1A08 0x466937 (colour 0x2D4417)))
            (Some(dark 0x80C241 0x1E2A18 0x2B3B22 0x121A0E 0xE6F4D8 0x0F1A08 0xA9C98C (colour 0x2D4417)))
        theme VividTheme "vivid-orange" Strings.Appearance.vividOrange
            (Some(light 0xF39700 0xFFF3E0 0xFFE1B2 0xE5C69A 0x613704 0x1E1300 0x86561D (colour 0x553500)))
            (Some(dark 0xF39700 0x2B2016 0x3C2D1E 0x1C150E 0xFCE7C8 0x1E1300 0xD6B38A (colour 0x553500)))
        theme VividTheme "vivid-sky" Strings.Appearance.vividSky
            (Some(light 0x00B2E5 0xE5F7FE 0xC2ECFB 0x9BCFDF 0x063F55 0x001B24 0x26627A (colour 0x003E50)))
            (Some(dark 0x00B2E5 0x13232B 0x1C323D 0x0C171C 0xD4F2FC 0x001B24 0x8DBCCC (colour 0x003E50)))
        theme VividTheme "vivid-red" Strings.Appearance.vividRed
            (Some(light 0xE60012 0xFFECEE 0xFFD3D8 0xE8B1B6 0x740F1A 0xFFFFFF 0x963847 (colour 0xFFFFFF)))
            (Some(dark 0xE60012 0x2B1416 0x3D1D20 0x1C0D0E 0xFBD6D9 0xFFFFFF 0xCF9097 (colour 0xFFFFFF)))

        theme StyledTheme "frosted-glass" Strings.Themes.glass
            (Some(light 0xFAFCFF 0xD4E1F2 0xEBF3FF 0xA4BAD2 0x182639 0x0C1E34 0x24354B (AccentToken AdaptiveAccent) |> glass))
            (Some(dark 0x2E4058 0x101926 0x23354C 0x576881 0xF1F6FF 0xFFFFFF 0xF5F9FF (AccentToken AdaptiveAccent) |> glass))
        theme StyledTheme "carbon-fiber" Strings.Themes.carbon
            (Some(light 0xBC172E 0xDEE1E6 0x464B53 0xA2A8AF 0x202531 0xFFFFFF 0x1C2027 (colour 0xF5DCE0) |> material CarbonFiber))
            (Some(dark 0xC21D31 0x2C3037 0x464B53 0x55585C 0xF9F9FB 0xFFFFFF 0xF1F2F5 (colour 0xFFDDE1) |> material CarbonFiber))
        theme StyledTheme "holographic-foil" Strings.Themes.foil
            (Some(light 0xB7DDFF 0xF0EEF6 0xE2D8FF 0xD5CFDD 0x2E254C 0x1A1A39 0x454460 (colour 0x6042AF) |> material HolographicFoil))
            (Some(dark 0xB7DDFF 0x232537 0xC9D4FF 0x524E6A 0xF7F4FF 0x1A1A39 0xF3EFFF (colour 0x645591) |> material HolographicFoil))
        theme StyledTheme "blueprint" Strings.Themes.blueprint
            (Some(light 0x124FAA 0xE0F1FF 0x2B5FA0 0x84B5DD 0x0F315C 0xFFFFFF 0x0D3966 (colour 0xB7CCE8) |> material Blueprint))
            (Some(dark 0x1255B0 0x102947 0x17467B 0x42739C 0xE5F8FF 0xF5FCFF 0xC9EFFF (colour 0x82DAFF) |> material Blueprint))
        theme StyledTheme "filmstrip" Strings.Themes.film
            (Some(light 0xFFBE70 0xF4E7D8 0xECD2B1 0xCEAF89 0x452A19 0x371906 0x593825 (colour 0x8A3B0E) |> material Filmstrip))
            (Some(dark 0xFFBE70 0x302622 0x533526 0x8E6953 0xFFEACB 0x371906 0xFFE4C7 (colour 0x73441B) |> material Filmstrip))
        theme StyledTheme "sketch" Strings.Themes.sketch
            (Some(light 0xFFFEFA 0xEEEFF1 0xDFEAF6 0x212228 0x222329 0x16171A 0x292A2F (colour 0x0074E0) |> material Sketch |> edge))
            (Some(dark 0x242529 0x393A3F 0x414D5D 0xF4F3F0 0xEFEFF1 0xFFFFFF 0xF3F3F5 (colour 0x399FFF) |> material Sketch |> edge))
        decorated TabMotif.Pixel
            (light 0x235BEB 0xE4E7FF 0xD3E1FF 0x171B4D 0x101538 0xFFFFFF 0x101538 (colour 0xBEF6FF))
            (dark 0x362181 0x201944 0x493B80 0x937CFF 0xEAE9FF 0xFFFFFF 0xEAE9FF (colour 0x3FEFFF))
        decorated TabMotif.Sticky
            (light 0xC3F1D1 0xFFE7A2 0xCEEFFF 0xFFBFAE 0x352816 0x123A24 0x32220C (colour 0x783E1A))
            (dark 0x195D48 0xE8AB53 0x3D526D 0xD68568 0x211607 0xFFFFFF 0x211607 (colour 0xFFF1AF))
        decorated TabMotif.Crystal
            (light 0xBFE6FF 0xE5F0FF 0xD7DEFF 0x87A4D6 0x162949 0x071D40 0x243759 (colour 0x1456BD))
            (dark 0x11388A 0x172952 0x284578 0x829DDD 0xE2ECFF 0xFFFFFF 0xE2ECFF (colour 0x45DFFF))
        decorated TabMotif.LCD
            (light 0x293B14 0xC9D78C 0x52642A 0x667344 0x1D2D0B 0xECFF91 0x1D2D0B (colour 0xDCFC78))
            (dark 0x203A0C 0x09291D 0x355725 0x45644B 0xC9FC75 0xE4FF49 0xC9FC75 (colour 0xD9FD37))
        decorated TabMotif.Stitch
            (light 0x955129 0xEFC78E 0xAC6739 0x633917 0x371F13 0xFFFFFF 0x371F13 (colour 0xFFF0C7))
            (dark 0x633923 0x182E4A 0x694531 0x130F0F 0xFFF3DC 0xFFFFFF 0xFFF3DC (colour 0xFFE3BC))
        decorated TabMotif.Ink
            (light 0xFFF9EC 0xF3F0E8 0xFDEAD9 0x30302F 0x333436 0x171815 0x353433 (colour 0xCC2D21))
            (dark 0x262728 0x18191C 0x414041 0xE9E5DB 0xEBE9E4 0xFFFAF0 0xEBE9E4 (colour 0xFF5444))
        decorated TabMotif.Win95
            (light 0xDADADA 0xC0C0C0 0xE4E4E4 0x393939 0x111111 0x000000 0x111111 (colour 0x000080))
            (dark 0x555866 0x393E49 0x666D7E 0x101010 0xF4F4F4 0xFFFFFF 0xF4F4F4 (colour 0xD5E6FF))
        decorated TabMotif.Comic
            (light 0xFFDD21 0x87DAFF 0xFFAE45 0xFF707D 0x110B1B 0x110B1B 0x110B1B (colour 0x14111B))
            (dark 0xFF469F 0x287BFF 0xFFB847 0x43E6FF 0x090B17 0x100914 0x080910 (colour 0x090916))
        decorated TabMotif.Cassette
            (light 0xFFFBEB 0xECE4D3 0xFFE7B6 0xC4B397 0x322820 0x171514 0x322820 (colour 0xCB230E))
            (dark 0xFFF9E9 0xEDE4D1 0xFFE3A6 0x242426 0x282426 0x111114 0x282426 (colour 0xCE2412))
        decorated TabMotif.Neon
            (light 0xFFF1FB 0xF9FBFF 0xE1F4FF 0x0080F4 0x142545 0x39082F 0x142545 (colour 0xCB009E))
            (dark 0x290C2A 0x071128 0x143059 0x18DCFF 0xDCF8FF 0xFFFFFF 0xDCF8FF (colour 0xFF20CE))
        decorated TabMotif.MagicCards
            (light 0xF1CFA3 0xDCB893 0xFFE3BB 0x161519 0x2A231C 0x211C18 0x393029 (colour 0x00586B))
            (dark 0x503A30 0x302421 0x614536 0x101116 0xF4EAD2 0xFFF6DF 0xE4D9C1 (FixedColor MagicCardStyle.cyan))
        theme StyledTheme "celadon-gradient" Strings.Themes.celadon
            (Some(variant {Theme.lightPalette with tabFlashBgColor=Color.FromRGB 0xFBD096}
                      0x147964 0xE3F1EB 0x397B6D 0xB1CEC2 0x183E34 0xFAFFFB 0x2C5347 (colour 0xE6EFED) |> gradient 0x08463F 90.f))
            (Some(variant {Theme.darkPalette with tabFlashBgColor=Color.FromRGB 0x77452B}
                      0xD0F7E4 0x162E2C 0x80B6A7 0x395550 0xE0F5EC 0x0A2D25 0xBCD9CF (colour 0x377062) |> gradient 0x58C4A6 90.f))
        theme StyledTheme "black-gold" Strings.Themes.gold
            (Some(variant {Theme.lightPalette with tabFlashBgColor=Color.FromRGB 0xF5AA85}
                      0xE3B158 0xF0ECE4 0xEED19B 0xC9BFA9 0x332A1A 0x2B1D08 0x544B38 (colour 0x63440F) |> material BrushedMetal))
            (Some(variant {Theme.darkPalette with tabFlashBgColor=Color.FromRGB 0x833D2D}
                      0xE5C37F 0x24221F 0xBEA064 0x534D41 0xFBF2DD 0x241902 0xDED4BE (colour 0x5F4F2F) |> material BrushedMetal))
        theme StyledTheme "brushed-metal" Strings.Themes.metal
            (Some(light 0xDFE7F0 0xA2B0BF 0xC1CEDD 0x718193 0x122439 0x0A192C 0x14263A (colour 0x2663A3) |> material BrushedMetal))
            (Some(dark 0xAEC3D9 0x262F3A 0x8297AF 0x60758B 0xE8F1FE 0x061629 0xE2ECFA (colour 0x2C5076) |> material BrushedMetal))
        theme StyledTheme "wood-grain" Strings.Themes.wood
            (Some(light 0xFFE1AC 0xD49F67 0xF0BE85 0xA46F44 0x381C0E 0x381805 0x391C0B (colour 0x884019) |> material WoodGrain))
            (Some(dark 0x7A4222 0x321C14 0x58311F 0x875234 0xFFEFD7 0xFFF5E1 0xF5D7B4 (colour 0xFFBB70) |> material WoodGrain))
        theme StyledTheme "mountain-lake" Strings.Themes.mountainLake
            (Some(light 0xFBE4C9 0xB7E2DD 0xFFEFD9 0x427583 0x143746 0xFFFFFF 0xF3FCFF (colour 0x12394D) |> landscape "Light"))
            (Some(dark 0x314470 0x152441 0x394F73 0x778CB3 0xE5F2FF 0xFFFFFF 0xE5F2FF (colour 0x8FE9FF) |> landscape "Dark"))
        theme StyledTheme "sunrise-gradient" Strings.Appearance.sunriseGradient
            (Some(light 0xFF976E 0xF9EBE0 0xFFDCB9 0xE1C3AE 0x542F1E 0x431F0D 0x7D513D (colour 0x6A3018) |> gradient 0xFFE36F 16.f))
            (Some(dark 0xFF7946 0x281C19 0x463027 0x160F0F 0xFFEAD4 0x341604 0xE0B69B (colour 0x402D14) |> gradient 0xFFD343 16.f))
        theme StyledTheme "sakura-gradient" Strings.Appearance.sakuraGradient
            (Some(light 0xFFC6AC 0xF9E9F1 0xFFDBE8 0xE9C2D6 0x622742 0x50162D 0x89506D (colour 0x9C2F59) |> gradient 0xF994CF 340.f))
            (Some(dark 0xBD2857 0x291924 0x452536 0x190F17 0xFCE5F1 0xFFF8FB 0xD9A6BF (colour 0xFFDEEB) |> gradient 0x842675 340.f))
        theme StyledTheme "iris-gradient" Strings.Appearance.irisGradient
            (Some(light 0xCC93FF 0xEBE9F8 0xDAD6FB 0xC7BEE6 0x35275D 0x201447 0x635487 (colour 0x462A85) |> gradient 0x8EB8FF 22.f))
            (Some(dark 0x8938BD 0x1C192F 0x302B4E 0x110E22 0xEFEAFF 0xFFFAFF 0xBDB5E1 (colour 0xE3D7FF) |> gradient 0x3549C7 22.f))
        theme StyledTheme "lagoon-gradient" Strings.Appearance.lagoonGradient
            (Some(light 0x63B9FF 0xE3F2F8 0xC8E9F7 0xABCFDC 0x103C55 0x092943 0x42657B (colour 0x02496B) |> gradient 0x63F0D0 345.f))
            (Some(dark 0x164DAE 0x121F30 0x1D374B 0x0B1420 0xDDF6FA 0xF2FFFF 0x9ABCCF (colour 0x43DCD0) |> gradient 0x00767D 345.f))
        theme StyledTheme "lime-gradient" Strings.Appearance.limeGradient
            (Some(light 0xD3F467 0xEDF4E3 0xDBEFCB 0xBCD4AD 0x254226 0x15351F 0x4E7143 (colour 0x396F26) |> gradient 0x68D99F 8.f))
            (Some(dark 0x17C98C 0x14251E 0x243F30 0x0C1913 0xEBFFCE 0x11270E 0xB3CEA6 (colour 0x33461A) |> gradient 0xC9E642 8.f))
        theme StyledTheme "moonlight-gradient" Strings.Appearance.moonlightGradient
            (Some(light 0xE5EFFF 0xF0F3F8 0xDAE2F1 0xC0CBDC 0x2C3B56 0x142541 0x526381 (colour 0x4E6893) |> gradient 0x97ADD5 155.f))
            (Some(dark 0x5F6F8D 0x181D27 0x283243 0x0D111B 0xE7EDF8 0xFFFFFF 0xB2BED3 (colour 0xEEF2FA) |> gradient 0x303C58 155.f))
        theme StyledTheme "sunset-gradient" Strings.Appearance.sunsetGradient
            (Some(light 0xFFAC70 0xFAEBE8 0xFFDAD5 0xE4B9B5 0x5A2948 0x35102C 0x815067 (colour 0x832A4C) |> gradient 0xDB86DE 120.f))
            (Some(dark 0xFF7E5F 0x1E1A24 0x2C2635 0x151219 0xE9DFF0 0x000000 0xB3A6C0 (colour 0x592C21) |> gradient 0xB54BD8 120.f))
        theme StyledTheme "aurora-gradient" Strings.Appearance.auroraGradient
            (Some(light 0x54E0BA 0xE6EFF9 0xCFDDF6 0xADBDD9 0x283863 0x111C44 0x4F6482 (colour 0x324C97) |> gradient 0x8B9DFF 120.f))
            (Some(dark 0x16B89A 0x141B24 0x1F2A38 0x0D1218 0xD9EAF5 0x000000 0x93A9BB (colour 0x0D3F32) |> gradient 0x5B6CF0 120.f))
        theme StyledTheme "high-contrast-mono" Strings.Appearance.highContrastMono
            (Some(light 0xFFFFFF 0xFFFFFF 0xE5E5E5 0x000000 0x000000 0x000000 0x000000 (colour 0x0057D8) |> stroke 2 (Some 0x0057D8) (Some 0x000000)))
            (Some(dark 0x000000 0x000000 0x1A1A1A 0xFFFFFF 0xFFFFFF 0xFFFFFF 0xFFFFFF (colour 0xFFD400) |> stroke 2 (Some 0xFFD400) (Some 0xFFFFFF)))
        theme StyledTheme "retro-terminal" Strings.Appearance.retroTerminal
            (Some(light 0xC3F5D3 0xF4FFF7 0xDDF8E7 0x71AB84 0x086A34 0x00522A 0x276F43 (colour 0x007737) |> stroke 1 (Some 0x00843D) (Some 0x71AB84)))
            (Some(dark 0x04140A 0x000000 0x062010 0x1F6B33 0x33FF66 0x6DFF94 0x1FBF4C (colour 0x33FF66) |> stroke 1 (Some 0x33FF66) (Some 0x1F6B33)))
    ]

    let internal withLegacy = retired @ all

    let private byId = all |> List.map(fun theme -> theme.id,theme) |> Map.ofList
    let tryFind id = byId.TryFind id
