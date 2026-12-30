# Unified theme framework

## 1. Goals and invariants

The registry includes eleven presets in Colors and 44 additional themes.
All 55 have light and dark variants. Either
interface mode can display any variant, including either Manual colors palette.
Choose a theme in Appearance or search its name in the command palette.
The JSON reader and writer support
version 1. The [gallery and live editor](tab-themes.md) add one file per user
theme, with optional light and dark variants in the same document.

The gallery previews each style using the actual tab renderer. See
[settings-architecture.md](settings-architecture.md) for the settings and
theme flow.

Core invariants:

- **Visuals stay separate from layout.** Themes never contain `TabGeometry`
  (`tabStyle`, height, max width, overlap, height offset, indent). Switching
  themes never repositions windows.
- **Declarative extensibility.** Adding a theme requires data/JSON only, never a
  theme-specific branch in rendering code.
- **Thread safety.** Theme loading and JSON parsing run on the main thread only.
  [ThemeService.fs](../WtProgram/Shared/ThemeService.fs) keeps publishing an
  immutable snapshot through `publishPreferences` so tab-group STA threads read
  preferences with zero disk IO and never wait on the main thread.
- **Legacy compatibility.** Existing `WindowTabsSettings.json` keys (`tabLightPreset`,
  `tabDarkPreset`, `tabPresetEdits`, `tabLightColors`, `tabDarkColors`,
  `tabUseCustomColors`, `activeTabIndicator`) continue to load without migration.
- **Precedence rules.**
  1. Windows High Contrast always wins: system colours are forced and all theme
     effects are turned off.
  2. Per-tab, per-group, and per-app **Fill** colour coding overrides theme
     background colours, gradients, glass and textures. **Stripe** colour coding coexists with
     themes.
  3. **Unified** tab bars in **Caption** mode sample the window caption and reset
     the fill to solid with default text colours; **Theme** mode keeps the full
     theme.
  4. A manual text edit overrides the state colours for that variant.
     Reverting the edit restores them. Fill and Caption keep their rules above.
  5. The final text must reach 4.5:1 against its entire background, including
     intermediate gradient colours. Section 5 defines the solid fallback.

## 2. Design boundaries

1. **Shape and geometry remain orthogonal.** `tabStyle` (`Joined`, `Folder`,
   `Floating`) and all `TabGeometry` numbers belong to the user and are never
   overridden by a theme.
2. **Surface and visual effects belong to the theme.** Each variant supplies the
   fill (solid, gradient, glass, a procedural texture or a cropped image), stroke, inactive edge accent,
   per-state text colours and accent colour. The built-in Retro Terminal
   has a fixed-width title font in both modes.
3. **The variant has priority over the Appearance default.** A concrete
   `indicator` (`Edge`, `Bar`, `Side`, `Outline` or `Off`) applies to that variant.
   An absent value uses `activeTabIndicator`, which defaults to `Off`. The
   editor names the inherited style in the first choice. Selecting it removes
   the local override. Tab strokes are independent of the active indicator.
4. **Paired and single-mode themes share one format.** A single JSON document may
   contain `light`, `dark`, or both variants. `tabLightPreset` and `tabDarkPreset`
   record the ID used by each interface mode. `tabLightPresetDark` and
   `tabDarkPresetDark` record whether that profile uses the dark variant.
   Missing flags default to false and true respectively, preserving old choices.
   Choosing a variant leaves `tabThemeMode` alone.
5. **Phased delivery.**
   - **Phase 1:** Core data model, JSON Schema v1 parser/serializer, key-based
     `ThemeRegistry`, five lightweight GDI+ rendering primitives, editor themes,
     vivid colours, styled themes and automated tests.
   - **Phase 2:** User `<settingsDir>/Themes/*.json` loading, Save As Theme,
     clipboard/file JSON import and export, grouped previews for the current mode,
     and full Command Palette parity.
   - **Phase 3** adds live backdrop blur, wallpaper tint and procedural materials.

## 3. Phase 1 data model and JSON Schema v1

### 3.1 Resolved runtime effects (`Shared/TabStripTypes.fs`)

All dimensions are stored in logical pixels and scaled at the point of use with
`Dpi.scale`.

```fsharp
type TabMotif = Pixel | Sticky | Crystal | LCD | Stitch | Ink | Win95 | Comic | Cassette | Neon | MagicCards
type TabMaterial = BrushedMetal | WoodGrain | CarbonFiber | HolographicFoil | Blueprint | Filmstrip | Sketch | Decorative of TabMotif
type TabImageLayout = RepeatImage | AcrossStrip | ActiveOnlyImage | EachTab

type TabFillStyle =
    | SolidFill
    | GradientFill of endColor:Color * angle:float32
    | GlassFill of GlassOptions
    | MaterialFill of TabMaterial * origin:Point
    | ImageFill of TabImage * TabImageLayout * frame:Rectangle

type TabFontStyle =
    | SystemFont
    | MonospaceFont

type TabStrokeStyle = {
    activeWidth: int          // logical px, clamped to [0, 4]
    inactiveWidth: int        // logical px, clamped to [0, 4]
    activeColor: Color option // None falls back to accentColor, then tabBorderColor
    inactiveColor: Color option
}

type TabEffects = {
    fill: TabFillStyle
    glassLayer: GlassLayer option // runtime wallpaper and physical origin only
    gradientTextColor: Color option // runtime correction for the active gradient only
    activeTextColor: Color option   // None uses tabTextColor
    inactiveTextColor: Color option // None keeps the existing fade 0.3 rule
    accentColor: Color option       // None falls back to ThemeService.accent
    indicator: string option        // "Edge"|"Bar"|"Side"|"Outline"|"Off"
    inactiveEdgeAccent: bool        // optional accent bar on inactive tabs
    stroke: TabStrokeStyle option
    font: TabFontStyle
}
```

- `TabEffects.plain` defines the zero-effect default (`SolidFill`, all options
  `None`, `inactiveEdgeAccent = false`, `SystemFont`).
- `TabAppearanceInfo` gains `tabEffects: TabEffects`.
- `DpiExtensions.scaled` in [Dpi.fs](../WtProgram/Shared/Dpi.fs) passes
  `tabEffects` through unchanged so stroke widths are never double-scaled.
- `TabPalette` keeps its existing six colour fields untouched so
  [AppearanceJson.fs](../WtProgram/AppearanceJson.fs) and `tabPresetEdits` stay
  compatible. `TabPalette.compose` defaults to `TabEffects.plain`, alongside a
  `TabPalette.composeWith` helper taking `TabEffects`.

### 3.2 Declarative theme model (`Shared/TabTheme.fs`)

```fsharp
type AccentSource = WindowsAccent | AdaptiveAccent
type ThemeColorToken =
    | FixedColor of Color
    | AccentToken of AccentSource

type ThemeCategory =
    | ClassicTheme
    | EditorTheme
    | VividTheme
    | StyledTheme
    | UserTheme // Phase 2

type ThemeFillSpec =
    | SolidSpec
    | GradientSpec of endColor:ThemeColorToken * angle:float32
    | GlassSpec of GlassOptions
    | MaterialSpec of TabMaterial
    | ImageSpec of TabImage * TabImageLayout

type ThemeStrokeSpec = {
    activeWidth: int
    inactiveWidth: int
    activeColor: ThemeColorToken option
    inactiveColor: ThemeColorToken option
}

type ThemePaletteSpec = {
    text: ThemeColorToken
    activeBg: ThemeColorToken
    hoverBg: ThemeColorToken
    inactiveBg: ThemeColorToken
    border: ThemeColorToken
    flashBg: ThemeColorToken
}

type ThemePaletteSource =
    | PaletteSpec of ThemePaletteSpec
    | AccentTints // Windows' existing multi-shade preset
    | AccentOverrides of Map<string,ThemeColorToken>

type TabThemeVariant = {
    palette: ThemePaletteSource
    activeText: ThemeColorToken option
    inactiveText: ThemeColorToken option
    accent: ThemeColorToken option
    fill: ThemeFillSpec
    indicator: string option
    inactiveEdgeAccent: bool
    stroke: ThemeStrokeSpec option
}

type TabThemeDefinition = {
    schemaVersion: int
    id: string           // stable key, e.g. "Default", "Ocean", "catppuccin"
    name: LocalizedText  // built-ins localized; user/brand names via Localization.literal
    category: ThemeCategory
    author: string option
    light: TabThemeVariant option
    dark: TabThemeVariant option
}
```

### 3.3 JSON Schema v1

Use [tab-theme.schema.json](tab-theme.schema.json) for editor validation. The
schema flags misspellings, missing gradient endpoints and unsupported values
when authoring a v1 file. The runtime reader tolerates unknown fields and
applies the per-field fallbacks below so a newer file can still be displayed.

Paired theme example (`catppuccin`):

```json
{
  "schemaVersion": 1,
  "id": "catppuccin",
  "name": "Catppuccin",
  "category": "editor",
  "light": {
    "colors": {
      "activeBg": "#EFF1F5",
      "hoverBg": "#E6E9EF",
      "inactiveBg": "#DCE0E8",
      "border": "#CCD0DA",
      "text": "#4C4F69",
      "activeText": "#4C4F69",
      "inactiveText": "#6C6F85",
      "accent": "#8839EF"
    }
  },
  "dark": {
    "colors": {
      "activeBg": "#313244",
      "hoverBg": "#252536",
      "inactiveBg": "#181825",
      "border": "#11111B",
      "text": "#CDD6F4",
      "activeText": "#CDD6F4",
      "inactiveText": "#A6ADC8",
      "accent": "#CBA6F7"
    }
  }
}
```

Example file containing only the dark variant of Sunset Gradient.

```json
{
  "schemaVersion": 1,
  "id": "sunset-gradient",
  "name": "Sunset Gradient",
  "category": "styled",
  "dark": {
    "colors": {
      "activeBg": "#FF7E5F",
      "hoverBg": "#2C2635",
      "inactiveBg": "#1E1A24",
      "border": "#151219",
      "text": "#E9DFF0",
      "activeText": "#000000",
      "inactiveText": "#B3A6C0",
      "accent": "#FF7E5F"
    },
    "effects": {
      "fill": "gradient",
      "gradientEnd": "#B54BD8",
      "gradientAngle": 120,
      "indicator": null,
      "inactiveEdgeAccent": false,
      "stroke": null
    }
  }
}
```

The pure functions `TabThemeJson.tryParse`, `TabThemeJson.validate` and
`TabThemeJson.serialize` use the project's JSON DOM. They work without a running
settings service or a window. The following recovery rules describe the tolerant
reader, `tryParse`. The file library and interactive editor use the stricter
v1 validation described in section 9 to avoid silently losing user input.

- Missing `schemaVersion` defaults to `1`. Higher versions parse known fields
  without failing.
- Colour tokens accept `#RRGGBB`, `RRGGBB`, `@systemAccent`, and
  `@adaptiveAccent`. An invalid colour field falls back to the corresponding
  profile default (`Theme.lightPalette` or `Theme.darkPalette`).
- Preserve tokens in all six palette fields and in optional effects when
  parsing and writing JSON. Resolve them together from cached Windows colours
  for the selected variant when creating the runtime palette and effects.
  The classic Windows accent preset uses `"colors": "accentTints"` to preserve
  its derived shades. A partial edit uses an object such as
  `"colors": {"base": "accentTints", "text": "#FDFDFD"}`. The remaining
  shades still follow Windows. No resolver reads the registry during paint.
- Unknown `effects.fill` values downgrade to `SolidFill` in the tolerant reader.
  Import and the editor flag unsupported fields before saving.
- `gradientAngle` wraps into `[0, 360)`. GDI+ measures clockwise from the right.
  The HTML preview adds 90 degrees for CSS, which measures from the top.
- `stroke.activeWidth` and `stroke.inactiveWidth` clamp to `[0, 4]` logical px.
- A theme must define at least one of `light` or `dark` to be valid.
- Missing or unsafe `id` characters normalize to a safe slug.

## 4. `ThemeRegistry` and `PaletteEditing`

Each [built-in definition](../WtProgram/Shared/TabThemeBuiltins.fs) owns its
key, name and variants. [ThemeRegistry](../WtProgram/Shared/ThemePresets.fs)
uses stable IDs so selections survive changes to the catalogue.

- `ThemeRegistry.all () : TabThemeDefinition list` — built-ins in category order
  followed by valid user themes sorted by name and ID.
- `ThemeRegistry.forProfile (dark:bool) : (TabThemeDefinition * TabThemeVariant) list`
  — only themes providing the requested variant. The gallery lists all themes.
- `ThemeRegistry.tryFind (id:string) : TabThemeDefinition option` —
  case-insensitive lookup preserving legacy keys (`Default`, `Ocean`, `Forest`,
  `Slate`, `Teal`, `Sand`, `Amber`, `Rose`, `Plum`, `Accent`).
- `ThemeRegistry.resolveVariant (dark:bool) (id:string) : (TabPalette * TabEffects) option`
  — resolves `@systemAccent` / `@adaptiveAccent` tokens and the dynamic
  `Accent` tint palette against the cached `SystemAccent` values.

`ThemePresets.customKey = "custom"`, `ThemePresets.accentKey = "Accent"` and
`ThemePresets.previewColor` remain available. Dynamic and file-backed palettes store an edit's
original tints under the existing `<variant>:<id>@base` convention. The next
accent change updates linked tints and preserves colours picked by hand.

[PaletteEditing.chooseTheme](../WtProgram/Shared/AppearanceEditing.fs) prefers
the variant matching the interface mode and falls back to the only available
variant. The gallery and the quick dropdown use this rule. The command
palette can call `chooseVariant` with an explicit choice. The destination
profile and the source variant are independent.

1. Save the theme ID, chosen variant and resolved fallback palette in the
   current profile. For example, choosing Nord with a light interface stores
   `tabLightPreset = "nord"` and `tabLightPresetDark = false`. Quick edits use
   `light:nord`. A previously saved dark override remains dark until the
   user chooses Nord again. Both profiles share edits to the same variant.
2. In `SystemTheme`, only a matching choice can pair the opposite profile.
   The opposite profile must use its untouched default or already be the
   matching, unedited half of the same theme. Check its variant, saved
   edits, source links and **all six stored colours** by ARGB.
   Old settings can store custom colours without a preset key. Compare the
   stored palette even when `tabUseCustomColors` is off. Preserve both custom
   palette slots and apply or undo the two profile changes together. Every
   preview starts from the original pair and leaves layout changes intact.
3. Compare the selected palette's text against the unedited variant by ARGB.
   A different text colour replaces both state overrides before contrast
   correction. Background-only edits keep the theme's text. Restoring the
   original text or resetting the preset restores its state colours. Presets
   in Colors retain their existing inactive fade. The settings editor, command
   palette and live tabs use the same resolution rules.

## 5. Rendering primitives

Changes are concentrated in [TabStripSprite.fs](../WtProgram/TabStripSprite.fs),
[TabStrip.fs](../WtProgram/TabStrip.fs), and
[AppearanceView.fs](../WtProgram/ManagerViewService/Views/AppearanceView.fs):

1. **Per-state text colours (`textColor`).** When not `filled` and not High
   Contrast: active, hovered, and captured tabs prefer `tabEffects.activeTextColor`
   (falling back to `appearance.tabTextColor`); inactive tabs prefer
   `tabEffects.inactiveTextColor` (falling back to the existing `fade 0.3`).
   Apply `TextContrast.readable` to solid backgrounds, including attention
   colours. Use the gradient rule below for active gradients.
2. **Gradient fill (`drawSurface`).** When `this.isTop`, not `filled`,
   `this.displayInfo.bgColor.IsNone`, and `tabEffects.fill = GradientFill(endColor, angle)`,
   fill the active tab path with `use brush = new LinearGradientBrush(bounds, this.fillColor, endColor, angle)`.
   Guard against `bounds.Width <= 0 || bounds.Height <= 0` by falling back to
   `SolidBrush`.
   Resolve gradient contrast once per appearance, before painting. Bound the
   luminance of the entire interpolated RGB ramp, including rounding, and
   choose the closest readable shade towards black or white. If no single
   shade can meet 4.5:1 everywhere, use the solid start colour and normal
   contrast correction. Keep the result in `gradientTextColor` so text on a
   solid hover background still uses the user's chosen ink. The built-in
   gradients use dark or light text according to the full colour range.
3. **Tab stroke (`drawSurface`).** Outside Windows High Contrast, each
   nonzero theme stroke takes precedence for its state. Scale the width
   once and use `activeColor` or `inactiveColor`, falling back to
   `accentColor` and then `tabBorderColor`. This also applies to hovered
   tabs and file-backed copies. If the active tab has no frame, `Outline`
   adds a two-logical-pixel frame on its shape, including floating and
   side tabs. Adjust this fallback for contrast against the actual fill.
   Textures and gradients can reuse the readable title colour. Windows High
   Contrast uses the title colour. The add button has no frame.
4. **Active indicator and inactive edge accent (`drawIndicator`).**
   - Only the active tab gets the chosen bar or outline. Outside High
     Contrast the theme's indicator takes precedence over Appearance.
     The surface already contains the outline. Inset the bars to leave the
     theme's frame visible.
   - Outside High Contrast, prefer `this.appearance.tabEffects.accentColor` over
     `ThemeService.accent (Theme.darkBar this.fillColor)` before applying
     `TextContrast.readable`. A built-in fixed indicator colour must already
     reach 4.5:1 against the active base fill. If a custom colour needs
     adjustment, show the resulting hex code beside the field and preserve
     the original colour or Windows token in the file.
   - The visual editor offers one indicator for the active tab and independent
     outline widths for both states. Only JSON can opt in to an extra inactive
     edge. When `tabEffects.inactiveEdgeAccent` is `true`, the tab is inactive, not
     `filled`, and High Contrast is off, draw a `Dpi.scale 2` thick accent bar
     along the window-facing edge, reusing the edge geometry for all four dock
     orientations (`TabDockTop`, `TabDockBottom`, `TabDockLeft`, `TabDockRight`).
5. **Tab font (`TabMetrics.fontWith`).** `ThemeRegistry.resolveTheme` selects
   `MonospaceFont` for the built-in `retro-terminal` only. It tries Cascadia
   Mono, Consolas and the generic monospace family in order. All other themes
   and user copies use `SystemFont`. Legacy `effects.font` values are accepted
   on import and omitted on export. [TabStrip.fs](../WtProgram/TabStrip.fs)
   rebuilds cached fonts when the face, tab height or DPI changes.
6. **Unified caption mode (`UnifiedBar.matchCaption`).** When overriding colours
   from a sampled caption bar, reset `tabEffects.fill` to `SolidFill` and clear
   `gradientTextColor`, `activeTextColor` and `inactiveTextColor` so custom
   gradients or text tints do not clash with the window caption.

## 6. Built-in themes

### 6.1 Colors (11 paired themes)

`Default`, `Accent`, `Ocean`, `Teal`, `Forest`, `Sand`, `Amber`, `Rose`, `Plum`,
and `Slate` remain unchanged in both light and dark profiles under
`ClassicTheme`. The quick picker, manager and command palette show `Accent`
as **Windows (all tabs)** and `adaptive-accent` as **Windows (active tab)**.
They also recognise the old names **Windows accent** and **Adaptive accent**
in search. The colour editor uses those names for the two colour sources.
Both versions of `adaptive-accent` use the Default palette with `activeBg` set to
`@adaptiveAccent`. The existing token resolver supplies Windows Dark1 in
light mode and Light2 in dark mode. A copy retains this link on export.
All eleven use `indicator = None` and `TabEffects.plain`.

### 6.2 Editor (8 paired themes)

These are WindowTabs adaptations. Each pair keeps a single ID. The selected
fill and title carry the palette's identifying hues even when the indicator
is off. Existing selections resolve from the latest definition with saved
edits applied, so the gallery and live tabs agree after a palette update.

| ID | Mode | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `nord` | light | `#CEF4FF` | `#D8E4EE` | `#E7F5FA` | `#B4C7D6` | `#34455B` | `#005B72` | `#4A5E72` | `#08768F` |
| `nord` | dark | `#275267` | `#2E3440` | `#3B4556` | `#202B39` | `#ECEFF4` | `#A4EBFF` | `#B8C2D3` | `#94C6D5` |
| `dracula` | light | `#F3E4FF` | `#DFD7ED` | `#F9EAF8` | `#C6B0DF` | `#443355` | `#7021AC` | `#674C80` | `#864DBF` |
| `dracula` | dark | `#502F70` | `#282A36` | `#3B324D` | `#211A2F` | `#F8F8F2` | `#E9C5FF` | `#BCB3CD` | `#C098F9` |
| `solarized` | light | `#FFF1B0` | `#EEE8D5` | `#FDF6E3` | `#DDD6C1` | `#586E75` | `#724E00` | `#5A5F4A` | `#886700` |
| `solarized` | dark | `#104C4D` | `#002B36` | `#073D47` | `#001F29` | `#E3EFE8` | `#FFDB75` | `#9FB8B8` | `#CFB259` |
| `gruvbox` | light | `#FFE7C1` | `#EADBB0` | `#F7E5B2` | `#C4B385` | `#504945` | `#954707` | `#695635` | `#AF490D` |
| `gruvbox` | dark | `#633D1D` | `#282828` | `#45382D` | `#1D2021` | `#EBDBB2` | `#FFC070` | `#BDAE93` | `#FEA052` |
| `catppuccin` (Latte) | light | `#FFE4F1` | `#E0DFED` | `#F6EDFA` | `#CBC4DC` | `#4C4F69` | `#A11E65` | `#605675` | `#B62B74` |
| `catppuccin` (Mocha) | dark | `#563551` | `#181825` | `#342A40` | `#11111B` | `#CDD6F4` | `#F5C2E7` | `#B9B4D0` | `#F5C2E7` |
| `tokyo-night` | light | `#E5ECFF` | `#D4DCF4` | `#EDE9FF` | `#A4B3DA` | `#33467C` | `#2D43B8` | `#47578A` | `#315CC7` |
| `tokyo-night` | dark | `#2D3C79` | `#16161E` | `#222947` | `#101014` | `#C0CAF5` | `#BCCEFF` | `#919CCB` | `#87ABF8` |
| `one-dark` | light | `#FFE4E5` | `#E0E2E6` | `#FBF2F0` | `#BFC3CC` | `#383A42` | `#B01B37` | `#535B68` | `#B73632` |
| `one-dark` | dark | `#5C3138` | `#21252B` | `#38303A` | `#181A1F` | `#E4E9F0` | `#FFB6AC` | `#ABB2BF` | `#E89198` |
| `github` | light | `#DAFBE1` | `#E4EAF1` | `#F6F8FA` | `#D0D7DE` | `#57606A` | `#116329` | `#515C68` | `#1A7F37` |
| `github` | dark | `#153F2B` | `#0D1117` | `#1A2925` | `#090D12` | `#E6EDF3` | `#7EE787` | `#9FAAB5` | `#3FB950` |

### 6.3 Vivid (4 paired themes)

Both versions use the same bright active fill and a contrasting indicator.
They leave the inactive edge clear. Custom themes can still opt in with
`inactiveEdgeAccent`.

| ID | Mode | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `vivid-green` | light | `#80C241` | `#EDF7E5` | `#D5EDBF` | `#B5D4A2` | `#284619` | `#0F1A08` | `#466937` | `#2D4417` |
| `vivid-green` | dark | `#80C241` | `#1E2A18` | `#2B3B22` | `#121A0E` | `#E6F4D8` | `#0F1A08` | `#A9C98C` | `#2D4417` |
| `vivid-orange` | light | `#F39700` | `#FFF3E0` | `#FFE1B2` | `#E5C69A` | `#613704` | `#1E1300` | `#86561D` | `#553500` |
| `vivid-orange` | dark | `#F39700` | `#2B2016` | `#3C2D1E` | `#1C150E` | `#FCE7C8` | `#1E1300` | `#D6B38A` | `#553500` |
| `vivid-sky` | light | `#00B2E5` | `#E5F7FE` | `#C2ECFB` | `#9BCFDF` | `#063F55` | `#001B24` | `#26627A` | `#003E50` |
| `vivid-sky` | dark | `#00B2E5` | `#13232B` | `#1C323D` | `#0C171C` | `#D4F2FC` | `#001B24` | `#8DBCCC` | `#003E50` |
| `vivid-red` | light | `#E60012` | `#FFECEE` | `#FFD3D8` | `#E8B1B6` | `#740F1A` | `#FFFFFF` | `#963847` | `#FFFFFF` |
| `vivid-red` | dark | `#E60012` | `#2B1416` | `#3D1D20` | `#1C0D0E` | `#FBD6D9` | `#FFFFFF` | `#CF9097` | `#FFFFFF` |

### 6.4 Styled (19 paired themes)

The first group contains eight material themes and nine gradients, each with a
light and a dark variant. The other two styles follow in a second group.
All nineteen keep the v1 `styled` file category. Imported and saved
copies stay in **My themes**, including gradients with just one variant.

| ID | Mode | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent | Effects |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `frosted-glass` | light | `#FAFCFF` | `#D4E1F2` | `#EBF3FF` | `#A4BAD2` | `#182639` | `#0C1E34` | `#24354B` | `@adaptiveAccent` | Glass, Edge |
| `frosted-glass` | dark | `#2E4058` | `#101926` | `#23354C` | `#576881` | `#F1F6FF` | `#FFFFFF` | `#F5F9FF` | `@adaptiveAccent` | Glass, Edge |
| `carbon-fiber` | light | `#BC172E` | `#DEE1E6` | `#464B53` | `#A2A8AF` | `#202531` | `#FFFFFF` | `#1C2027` | `#F5DCE0` | Carbon Fiber |
| `carbon-fiber` | dark | `#C21D31` | `#2C3037` | `#464B53` | `#55585C` | `#F9F9FB` | `#FFFFFF` | `#F1F2F5` | `#FFDDE1` | Carbon Fiber |
| `holographic-foil` | light | `#B7DDFF` | `#F0EEF6` | `#E2D8FF` | `#D5CFDD` | `#2E254C` | `#1A1A39` | `#454460` | `#6042AF` | Holographic Foil |
| `holographic-foil` | dark | `#B7DDFF` | `#232537` | `#C9D4FF` | `#524E6A` | `#F7F4FF` | `#1A1A39` | `#F3EFFF` | `#645591` | Holographic Foil |
| `blueprint` | light | `#124FAA` | `#E0F1FF` | `#2B5FA0` | `#84B5DD` | `#0F315C` | `#FFFFFF` | `#0D3966` | `#B7CCE8` | Blueprint |
| `blueprint` | dark | `#1255B0` | `#102947` | `#17467B` | `#42739C` | `#E5F8FF` | `#F5FCFF` | `#C9EFFF` | `#82DAFF` | Blueprint |
| `filmstrip` | light | `#FFBE70` | `#F4E7D8` | `#ECD2B1` | `#CEAF89` | `#452A19` | `#371906` | `#593825` | `#8A3B0E` | Filmstrip |
| `filmstrip` | dark | `#FFBE70` | `#302622` | `#533526` | `#8E6953` | `#FFEACB` | `#371906` | `#FFE4C7` | `#73441B` | Filmstrip |
| `sketch` | light | `#FFFEFA` | `#EEEFF1` | `#DFEAF6` | `#212228` | `#222329` | `#16171A` | `#292A2F` | `#0074E0` | Sketch, Edge |
| `sketch` | dark | `#242529` | `#393A3F` | `#414D5D` | `#F4F3F0` | `#EFEFF1` | `#FFFFFF` | `#F3F3F5` | `#399FFF` | Sketch, Edge |
| `pixel` | light | `#235BEB` | `#E4E7FF` | `#D3E1FF` | `#171B4D` | `#101538` | `#FFFFFF` | `#101538` | `#BEF6FF` | Pixel Art, Off |
| `pixel` | dark | `#362181` | `#201944` | `#493B80` | `#937CFF` | `#EAE9FF` | `#FFFFFF` | `#EAE9FF` | `#3FEFFF` | Pixel Art, Off |
| `sticky-notes` | light | `#C3F1D1` | `#FFE7A2` | `#CEEFFF` | `#FFBFAE` | `#352816` | `#123A24` | `#32220C` | `#783E1A` | Sticky Notes, Off |
| `sticky-notes` | dark | `#195D48` | `#E8AB53` | `#3D526D` | `#D68568` | `#211607` | `#FFFFFF` | `#211607` | `#FFF1AF` | Sticky Notes, Off |
| `crystal` | light | `#BFE6FF` | `#E5F0FF` | `#D7DEFF` | `#87A4D6` | `#162949` | `#071D40` | `#243759` | `#1456BD` | Crystal, Off |
| `crystal` | dark | `#11388A` | `#172952` | `#284578` | `#829DDD` | `#E2ECFF` | `#FFFFFF` | `#E2ECFF` | `#45DFFF` | Crystal, Off |
| `retro-lcd` | light | `#293B14` | `#C9D78C` | `#52642A` | `#667344` | `#1D2D0B` | `#ECFF91` | `#1D2D0B` | `#DCFC78` | Retro LCD, Off |
| `retro-lcd` | dark | `#BCF654` | `#1D3313` | `#71943B` | `#83BB48` | `#C9FC75` | `#15250F` | `#C9FC75` | `#304800` | Retro LCD, Off |
| `stitch` | light | `#955129` | `#EFC78E` | `#AC6739` | `#633917` | `#371F13` | `#FFFFFF` | `#371F13` | `#FFF0C7` | Stitch, Off |
| `stitch` | dark | `#633923` | `#182E4A` | `#694531` | `#130F0F` | `#FFF3DC` | `#FFFFFF` | `#FFF3DC` | `#FFE3BC` | Stitch, Off |
| `ink-wash` | light | `#FFF9EC` | `#F3F0E8` | `#FDEAD9` | `#30302F` | `#333436` | `#171815` | `#353433` | `#CC2D21` | Ink Wash, Off |
| `ink-wash` | dark | `#262728` | `#18191C` | `#414041` | `#E9E5DB` | `#EBE9E4` | `#FFFAF0` | `#EBE9E4` | `#FF5444` | Ink Wash, Off |
| `windows-95` | light | `#DADADA` | `#C0C0C0` | `#E4E4E4` | `#393939` | `#111111` | `#000000` | `#111111` | `#000080` | Windows 95, Off |
| `windows-95` | dark | `#555866` | `#393E49` | `#666D7E` | `#101010` | `#F4F4F4` | `#FFFFFF` | `#F4F4F4` | `#D5E6FF` | Windows 95, Off |
| `comic` | light | `#FFDD21` | `#87DAFF` | `#FFAE45` | `#FF707D` | `#110B1B` | `#110B1B` | `#110B1B` | `#14111B` | Comic, Off |
| `comic` | dark | `#FF469F` | `#287BFF` | `#FFB847` | `#43E6FF` | `#090B17` | `#100914` | `#080910` | `#090916` | Comic, Off |
| `cassette` | light | `#FFFBEB` | `#ECE4D3` | `#FFE7B6` | `#978570` | `#322820` | `#171514` | `#322820` | `#D63213` | Cassette, Off |
| `cassette` | dark | `#FFF7E4` | `#D8CFBA` | `#FFF0B8` | `#242426` | `#282426` | `#111114` | `#282426` | `#CE3112` | Cassette, Off |
| `neon` | light | `#FFF1FB` | `#F9FBFF` | `#E1F4FF` | `#0080F4` | `#142545` | `#39082F` | `#142545` | `#CB009E` | Neon, Off |
| `neon` | dark | `#290C2A` | `#071128` | `#143059` | `#18DCFF` | `#DCF8FF` | `#FFFFFF` | `#DCF8FF` | `#FF20CE` | Neon, Off |
| `magic-cards` | light | `#F4EAD2` | `#E3D5B9` | `#FFF3D7` | `#282628` | `#2A231C` | `#211C18` | `#393029` | `#00586B` | Magic cards, Off |
| `magic-cards` | dark | `#303442` | `#1C202B` | `#403C3B` | `#101116` | `#F4EAD2` | `#FFF6DF` | `#E4D9C1` | `#40ECFF` | Magic cards, Off |
| `celadon-gradient` | light | `#147964` | `#E3F1EB` | `#397B6D` | `#B1CEC2` | `#183E34` | `#FAFFFB` | `#2C5347` | `#E6EFED` | Gradient `#08463F` at 90° |
| `celadon-gradient` | dark | `#D0F7E4` | `#162E2C` | `#80B6A7` | `#395550` | `#E0F5EC` | `#0A2D25` | `#BCD9CF` | `#377062` | Gradient `#58C4A6` at 90° |
| `black-gold` | light | `#E3B158` | `#F0ECE4` | `#EED19B` | `#C9BFA9` | `#332A1A` | `#2B1D08` | `#544B38` | `#63440F` | Brushed Metal |
| `black-gold` | dark | `#E5C37F` | `#24221F` | `#BEA064` | `#534D41` | `#FBF2DD` | `#241902` | `#DED4BE` | `#5F4F2F` | Brushed Metal |
| `brushed-metal` | light | `#DFE7F0` | `#A2B0BF` | `#C1CEDD` | `#718193` | `#122439` | `#0A192C` | `#14263A` | `#2663A3` | Brushed Metal |
| `brushed-metal` | dark | `#AEC3D9` | `#262F3A` | `#8297AF` | `#60758B` | `#E8F1FE` | `#061629` | `#E2ECFA` | `#2C5076` | Brushed Metal |
| `wood-grain` | light | `#FFE1AC` | `#D49F67` | `#F0BE85` | `#A46F44` | `#381C0E` | `#381805` | `#391C0B` | `#884019` | Wood Grain |
| `wood-grain` | dark | `#7A4222` | `#321C14` | `#58311F` | `#875234` | `#FFEFD7` | `#FFF5E1` | `#F5D7B4` | `#FFBB70` | Wood Grain |
| `mountain-lake` | light | `#FBE4C9` | `#B7E2DD` | `#FFEFD9` | `#427583` | `#143746` | `#FFFFFF` | `#F3FCFF` | `#12394D` | Panorama with side image, Edge |
| `mountain-lake` | dark | `#314470` | `#152441` | `#394F73` | `#778CB3` | `#E5F2FF` | `#FFFFFF` | `#E5F2FF` | `#8FE9FF` | Panorama with side image, Edge |
| `sunrise-gradient` | light | `#FF976E` | `#F9EBE0` | `#FFDCB9` | `#E1C3AE` | `#542F1E` | `#431F0D` | `#7D513D` | `#6A3018` | `Gradient(#FF976E -> #FFE36F, 16°)` |
| `sunrise-gradient` | dark | `#FF7946` | `#281C19` | `#463027` | `#160F0F` | `#FFEAD4` | `#341604` | `#E0B69B` | `#402D14` | `Gradient(#FF7946 -> #FFD343, 16°)` |
| `sakura-gradient` | light | `#FFC6AC` | `#F9E9F1` | `#FFDBE8` | `#E9C2D6` | `#622742` | `#50162D` | `#89506D` | `#9C2F59` | `Gradient(#FFC6AC -> #F994CF, 340°)` |
| `sakura-gradient` | dark | `#BD2857` | `#291924` | `#452536` | `#190F17` | `#FCE5F1` | `#FFF8FB` | `#D9A6BF` | `#FFDEEB` | `Gradient(#BD2857 -> #842675, 340°)` |
| `iris-gradient` | light | `#CC93FF` | `#EBE9F8` | `#DAD6FB` | `#C7BEE6` | `#35275D` | `#201447` | `#635487` | `#462A85` | `Gradient(#CC93FF -> #8EB8FF, 22°)` |
| `iris-gradient` | dark | `#8938BD` | `#1C192F` | `#302B4E` | `#110E22` | `#EFEAFF` | `#FFFAFF` | `#BDB5E1` | `#E3D7FF` | `Gradient(#8938BD -> #3549C7, 22°)` |
| `lagoon-gradient` | light | `#63B9FF` | `#E3F2F8` | `#C8E9F7` | `#ABCFDC` | `#103C55` | `#092943` | `#42657B` | `#02496B` | `Gradient(#63B9FF -> #63F0D0, 345°)` |
| `lagoon-gradient` | dark | `#164DAE` | `#121F30` | `#1D374B` | `#0B1420` | `#DDF6FA` | `#F2FFFF` | `#9ABCCF` | `#43DCD0` | `Gradient(#164DAE -> #00767D, 345°)` |
| `lime-gradient` | light | `#D3F467` | `#EDF4E3` | `#DBEFCB` | `#BCD4AD` | `#254226` | `#15351F` | `#4E7143` | `#396F26` | `Gradient(#D3F467 -> #68D99F, 8°)` |
| `lime-gradient` | dark | `#17C98C` | `#14251E` | `#243F30` | `#0C1913` | `#EBFFCE` | `#11270E` | `#B3CEA6` | `#33461A` | `Gradient(#17C98C -> #C9E642, 8°)` |
| `moonlight-gradient` | light | `#E5EFFF` | `#F0F3F8` | `#DAE2F1` | `#C0CBDC` | `#2C3B56` | `#142541` | `#526381` | `#4E6893` | `Gradient(#E5EFFF -> #97ADD5, 155°)` |
| `moonlight-gradient` | dark | `#5F6F8D` | `#181D27` | `#283243` | `#0D111B` | `#E7EDF8` | `#FFFFFF` | `#B2BED3` | `#EEF2FA` | `Gradient(#5F6F8D -> #303C58, 155°)` |
| `sunset-gradient` | light | `#FFAC70` | `#FAEBE8` | `#FFDAD5` | `#E4B9B5` | `#5A2948` | `#35102C` | `#815067` | `#832A4C` | `Gradient(#FFAC70 -> #DB86DE, 120°)` |
| `sunset-gradient` | dark | `#FF7E5F` | `#1E1A24` | `#2C2635` | `#151219` | `#E9DFF0` | `#000000` | `#B3A6C0` | `#592C21` | `Gradient(#FF7E5F -> #B54BD8, 120°)` |
| `aurora-gradient` | light | `#54E0BA` | `#E6EFF9` | `#CFDDF6` | `#ADBDD9` | `#283863` | `#111C44` | `#4F6482` | `#324C97` | `Gradient(#54E0BA -> #8B9DFF, 120°)` |
| `aurora-gradient` | dark | `#16B89A` | `#141B24` | `#1F2A38` | `#0D1218` | `#D9EAF5` | `#000000` | `#93A9BB` | `#0D3F32` | `Gradient(#16B89A -> #5B6CF0, 120°)` |
| `high-contrast-mono` | light | `#FFFFFF` | `#FFFFFF` | `#E5E5E5` | `#000000` | `#000000` | `#000000` | `#000000` | `#0057D8` | `stroke: { activeWidth: 2, inactiveWidth: 1, activeColor: #0057D8, inactiveColor: #000000 }` |
| `high-contrast-mono` | dark | `#000000` | `#000000` | `#1A1A1A` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` | `#FFD400` | `stroke: { activeWidth: 2, inactiveWidth: 1, activeColor: #FFD400, inactiveColor: #FFFFFF }` |
| `retro-terminal` | light | `#C3F5D3` | `#F4FFF7` | `#DDF8E7` | `#71AB84` | `#086A34` | `#00522A` | `#276F43` | `#007737` | `stroke: { activeWidth: 1, inactiveWidth: 1, activeColor: #00843D, inactiveColor: #71AB84 }`, built-in fixed-width font |
| `retro-terminal` | dark | `#04140A` | `#000000` | `#062010` | `#1F6B33` | `#33FF66` | `#6DFF94` | `#1FBF4C` | `#33FF66` | `stroke: { activeWidth: 1, inactiveWidth: 1, activeColor: #33FF66, inactiveColor: #1F6B33 }`, built-in fixed-width font |

All built-ins omit `flashBg` unless specified, inheriting `Theme.lightPalette.tabFlashBgColor`
or `Theme.darkPalette.tabFlashBgColor`.

## 7. Files to add or modify (`WtProgram.fsproj` compile order)

| Action | File | Summary |
| --- | --- | --- |
| Modify | `WtProgram/Shared/TabStripTypes.fs` | Add `TabFillStyle`, `TabFontStyle`, `TabStrokeStyle`, `TabEffects`, and `TabAppearanceInfo.tabEffects` |
| Modify | `WtProgram/Shared/AppearanceModel.fs` | Pass `TabEffects.plain` in `TabPalette.compose`; add `composeWith` |
| Modify | `WtProgram/Shared/Strings.fs` | Supply translated indicator choices and aliases for retired theme names |
| Modify | `WtProgram/Shared/SettingsCatalog.fs` | Offer Edge, Bar, Side, Outline and Off as defaults for themes without a local indicator |
| Modify | `WtProgram/Shared/Theme.fs` | Resolve effects in `Theme.resolveWith`, force `TabEffects.plain` in High Contrast and keep the solid `Theme.resolve` entry point |
| **Add** | `WtProgram/Shared/TabTheme.fs` (after `Theme.fs`) | Declarative types, colour token resolution, JSON v1 read/write and validation |
| **Add** | `WtProgram/Shared/TabThemeBuiltins.fs` (after `TabTheme.fs`) | Definitions for 55 paired themes and the retired Underline and Minimal Outline presets |
| Modify | `WtProgram/Shared/ThemePresets.fs` | Introduce key-based `ThemeRegistry`, keeping compatibility members and `SystemAccent` logic |
| Modify | `WtProgram/Shared/ThemeService.fs` | Resolve both `TabPalette` and `TabEffects` via `ThemeRegistry` |
| Modify | `WtProgram/Shared/AppearanceEditing.fs` | Select themes by ID and pair untouched profiles |
| Modify | `WtProgram/TabStripSprite.fs` | Implement the five rendering primitives, `TabMetrics.fontWith`, and `UnifiedBar.matchCaption` reset |
| Modify | `WtProgram/TabStrip.fs` | Rebuild and dispose cached fonts when `appearance.tabEffects.font` changes |
| Modify | `WtProgram/Commands.fs` | Update `SettingRows.presetChoices` and preset shortcuts to read from `ThemeRegistry` |
| Modify | `WtProgram/CommandPalette.fs` | List, search and apply themes from `ThemeRegistry` |
| Modify | `WtProgram/ManagerViewService/SettingsControls.fs` | Refresh a dropdown's available choices on a profile change |
| Modify | `WtProgram/ManagerViewService/Views/AppearanceView.fs` | Bind the preset list by key and use the resolved effects and font in the preview |
| Modify | `WtProgram/WtProgram.fsproj` | Register `Shared\TabTheme.fs` and `Shared\TabThemeBuiltins.fs` in order (`TreatWarningsAsErrors=true`) |

The quick dropdown and **Manage themes…** share one **Tab themes** row on
Appearance. Both use the same catalogue, saved edits and selection logic.
**Tab colors** contains the individual colour editors, swap and reset.
The dropdown draws miniature active and resting tab surfaces using the tab
renderer. It strokes the rounded sample after painting the fills, using
each side's own width and colour so the corners stay intact. The Appearance
page prepares immutable material patterns in the background. During idle
time the UI thread draws and caches swatches for the closed field, dropdown
and search results. An immediate click draws any missing samples. Refreshing
the palette or disposing the picker releases the images.

Search keeps the original item indices. The grid packs groups in gallery
order from top to bottom, normally in three columns, using more on short
displays and fewer where width is limited. Headings and empty cells cannot
be selected.
Hover and arrow keys update only the Appearance sample. Leaving the list,
filtering or cancelling clears the preview. Clicking or pressing Enter
applies the highlighted choice. The settings scrollbar handles vertical overflow.
The gallery marks the applied row and names its variant in the footer.
Direct edit and export commands open on the applied theme.

**Long bar** (`Edge`) and **Outline** (`Outline`) work with any palette.
The gallery clears cached row images when the default indicator changes.
Both previews use the live strip's indicator resolution. The retired `underline`
and `minimal-outline` IDs remain reserved so a file cannot take over saved
choices, edits or shortcuts. Their original colours and effects resolve by
key. Pickers show a retired row only while it is the current selection.

## 8. Verification plan

1. **`tests/SettingsTheme.fsx`**
   - JSON v1 round-trip for paired, single-mode, and effects themes.
   - Fault tolerance: invalid hex colour, unknown fill, out-of-range
     stroke widths, out-of-range gradient angle, missing `schemaVersion`.
   - Round-trip both accent tokens in base colours and effects. Resolve the
     same definition against two accent snapshots. High Contrast strips all
     effects in `Theme.resolveWith`.
   - Legacy `WindowTabsSettings.json` compatibility (`tabLightPreset = "Ocean"`,
     `tabDarkPreset = "Accent"`, `tabPresetEdits`, missing or `"Off"`
     `activeTabIndicator`).
   - Selecting `catppuccin` under `SystemTheme` pairs an
     untouched default opposite profile, and leaves edited, custom and
     keyless legacy palettes alone, even with custom colours disabled.
   - Text edits override both states, survive reselecting the theme, and clear
     on revert or reset. Background edits alone retain state colours.
   - Bitmap tests verify that `GradientFill` changes across the active tab.
     Vivid themes leave inactive edges clear in both modes. Custom themes can
     enable the bar with `inactiveEdgeAccent`. An explicit `"Edge"` draws the
     active indicator. The retired `underline` preset keeps its own edge even
     with the default set to `Off`. A local `Off` suppresses a default bar.
   - Verify that `retro-terminal` resolves a monospace font and every built-in
     theme achieves contrast >= 4.5 across all states. Sample entire gradient
     ramps and verify that a black-to-white ramp falls back to a solid fill.
2. **`tests/CommandPalette.fsx`**
   - Searching `Catppuccin`, `Nord`, and `Sunset Gradient` finds, previews, and
     switches the theme.
   - Switching `active-tab-indicator` updates the default without editing a file.
   - Moving between paired previews and cancelling restores both profiles
     without undoing a concurrent layout change.
   - Choose Sunset, Aurora, Retro Terminal and Vivid Red in each interface
     mode. Verify the matching variant is saved immediately, two open groups
     update on their own threads and Restore brings back both groups' earlier
     appearance.
3. **`tests/SettingsEditors.fsx` and `tests/TabInteraction.fsx`**
   - Switch profiles with Appearance open. Check every listed key, the Manual colors
     entry and the dropdown width in both profiles.
   - Switch to and from monospace without changing height or DPI. A colour
     change alone reuses the font cache.
4. **Build and CI (Windows)**
   - `dotnet build WindowTabs.sln`
   - `dotnet build WindowTabs.sln -c Release`
   - `powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/Run-Tests.ps1 -Suites SettingsTheme,TabThemes,CommandPalette,SettingsEditors,TabInteraction,Architecture,Reliability"`
   - Confirm PR checks (`build` and `Desktop E2E Hosted`) pass.

## 9. Phase 2 implementation

### Files and identity

[TabThemeLibrary](../WtProgram/Shared/TabThemeLibrary.fs) resolves `Themes`
relative to the open settings file, including portable and standalone copies.
The settings owner reads the directory at startup and on explicit reload.
There is no folder watcher or periodic scan. Opening the gallery reads the
in-memory catalogue. The folder is created on demand.

- User files are UTF-8 JSON, at most 256 KiB each. Each may define either or
  both variants. Strict validation identifies invalid fields by path and
  syntax errors by line and column. Unknown fields, unsupported versions,
  bad colour tokens, out-of-range widths and incomplete gradients are
  rejected before saving. A missing optional colour uses its profile default.
- Direct loading processes files in sorted path order. A bad file, a reserved
  ID or a subsequent duplicate ID is skipped and logged when diagnostics are
  enabled. The library publishes one immutable snapshot including the valid
  files. Group threads never parse JSON or access the directory.
- The editor, clipboard and exports use `TabThemeJson.share`, which omits
  `id` and `category`. Import and duplication generate a fresh local ID.
  Local files use `TabThemeJson.serialize`. A rename retains the existing ID and
  file path. Display names are limited to 100 characters. Saving a file uses
  a temporary neighbour and a move or replacement. Saving or deleting a
  revision checks its recorded source against the current file before each
  attempt. A transient sharing failure gets up to three further attempts
  after 25, 60 and 120 ms. The draft stays open on a persistent failure.
- The normal settings file keeps selected IDs, variant choices, both
  Manual colors palettes, fallback colours and per-variant edits. The
  `tabColorSources` map keeps explicit links and pinned colours by variant
  and field, independently of RGB equality. Saving a file folds
  in its quick edits and clears those overrides for that ID. Removing a
  variant or deleting a theme in the gallery resets only affected profiles
  to Default. A temporarily missing external file leaves the stored fallback
  available until the file returns.

### Gallery and live editing

[TabThemeGallery](../WtProgram/ManagerViewService/TabThemeGallery.fs) is shared
by Appearance and the command palette. A new gallery centres over Settings
or, if opened independently, in the working area under the pointer. The
window matches the size of a restored Settings window within the available
work area. Otherwise it uses the shared 980 × 760 logical pixel default.
Reopening an existing gallery preserves its position. The editor opens at
940 × 680 logical pixels, limited by the display's work area.

The manager and the quick picker use one catalogue. Each theme appears
once. My themes contains only saved files in name order and disappears
when empty. The checked row previews the applied variant. The current
theme link in the footer opens its group and focuses that row without
applying it again. Search, New, More, Expand all and Collapse all stay in the
fixed table header as the list scrolls. A mode change refreshes the
samples without jumping to a different row. Built-in groups follow in the order
Materials, Gradients, Special styles, Vivid, Colors and Editors. Manual colors
keeps the reserved ID `custom` and appears last in Colors. These headings
describe the visual result. Celadon Glaze belongs to Materials even though it uses a
gradient. Blueprint, Filmstrip, Sketch and decorative fills appear in Special styles. The file
categories stay unchanged and saved copies always appear in My themes.
All sections start expanded. The gallery opens the active section
when the applied theme ID changes, including a switch
to a different theme in the other profile. A refresh with the same ID
keeps manual folds. Closing the gallery discards the fold state.
Each heading stays in view until the next one replaces it. The pinned
heading and its hit target share the same bounds. A second rapid press
toggles the same heading again. It cannot select a theme that moved under
the pointer. Expand all and Collapse all have separate buttons, so a mixed
list takes one click in either direction. Hovering a heading highlights its
chevron. The applied theme keeps a filled check mark while keyboard focus
and Find use an outline. Ctrl+F focuses the search field. Typing jumps to
a matching row and can open its group. An exact theme ID takes priority
over partial names, aliases and authors.
Folding, scrolling, finding a theme and moving keyboard focus leave the
applied theme unchanged.

Clicking a name or preview or pressing Enter or Space on the row immediately
applies the matching or sole variant through `ISettings.updateAppearance`.
Hovering a row reveals actions at the right without moving the preview.
The pencil edits a named theme directly. Manual colors opens a copy.
Copy to My themes writes an independent file with all available variants and
quick edits, focuses its row and leaves the applied theme unchanged.
The last column deletes a saved theme or restores a modified built-in
after confirmation. The hover hint tracks the individual glyph. The press
and release must land on the same action in the same row.
Right-click targets the row under the pointer without applying it. Its
menu includes export and Copy theme JSON. F2, Ctrl+D, Shift+F10 and Delete
use the focused row. More holds only library operations.
The gallery stays open and closing it preserves the choice. Restore uses
`PaletteEditing.restoreSelection` to bring back the initial profile pair
without reverting the interface mode or geometry. A choice or colour edit
made elsewhere invalidates the pending restore.

The command palette offers one choice per variant. Existing shortcuts
select the matching or sole variant. Paired themes
also have an `@other` shortcut for the opposite variant. Shortcut registration
follows changes to available variants on import, save, reload and deletion.

[TabThemeEditor](../WtProgram/ManagerViewService/TabThemeEditor.fs) keeps an
immutable draft shared by the colour and effect columns and the full-width
JSON editor. Each column scrolls independently above the fixed preview.
The variant selector applies to both columns and the preview. A built-in
keeps its catalogue ID, name and category. Only modified variants go into
`Themes/Overrides/<id>.json`. Restoring a built-in clears its changes for
both variants, including quick edits. A new theme uses the default
colours. When the user adds a missing variant, it starts from the other side
or the last draft of that variant. After a successful write, Save applies
the previewed variant to the current profile and closes only the editor.
Ctrl+S and Ctrl+Enter use that same action. The gallery clears Find, reveals
the applied row and restores keyboard focus to the table.

The nine colour fields, the gradient end and both outline colours share
one picker layout. A fixed colour shows its editable hex value. A linked
colour shows the source name and a live colour dot. The picker lists the
resolved shades for each source below its swatches. Only optional fields
offer an inherited value and name its source. Picking a colour directly writes a fixed value, even
when it matches a linked shade. The other variant keeps its own sources.
The settings, border, tab and command palette pickers use the same three
explicit choices. The saved source can be a fixed RGB, a Windows accent or
an adaptive accent. The system event handler refreshes the shared cache.

[TabThemePreview](../WtProgram/ManagerViewService/TabThemePreview.fs) uses
`TabStripSprite` for active, hovered and inactive tabs. The editor and crop
dialog use a single row with the current shape, text weight and top or
bottom orientation. Side tabs use the floating shape. The gallery uses
joined tabs for comparisons. All previews use the same token resolution, high
contrast rules, gradient fallback and fonts as real tabs. The gallery uses
the shared smooth scroller and retains the most recently used previews
up to the larger of 64 entries and three visible pages. A cache miss at
capacity evicts one image. Reloading, resizing and closing release the cache.

[TabThemes.fsx](../tests/TabThemes.fsx) runs on the isolated test desktop.
It exercises file round trips, external edits, theme shortcuts, the Appearance
entry, whole-row choices, folding, scrolling, restoring profiles, saving
and cancelling drafts, both variants and the rendered preview.

## 10. Phase 3 implementation

**Frosted Glass** (`frosted-glass`) has a light and a dark variant. A theme
can also select glass from **Effects → Tab fill** or use this v1 fragment.

```json
{ "effects": { "fill": "glass", "blurRadius": 18, "tintOpacity": 30 } }
```

Both numbers are optional integers. The snippet shows their defaults.
`blurRadius` controls wallpaper blur only, in 4–64 logical pixels scaled on the drawing thread.
`tintOpacity` is 0–100 percent. Higher values let less background through.
The palette supplies the tint, including per-state and quick colour edits.
The renderer scales the remaining transparency by 0.90 on active tabs
and 0.96 on hover before applying contrast limits. A soft vertical shift
in the tint adds depth without drawing a rim or reducing live transparency.
Explicit strokes and user-selected outlines still apply.

### Wallpaper lifetime

[DesktopWallpaper.cs](../Win32/DesktopWallpaper.cs) reads the image path and
bounds for each monitor through the Windows
[IDesktopWallpaper interface](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-idesktopwallpaper).
[GlassWallpaper.fs](../WtProgram/Shared/GlassWallpaper.fs) positions each
picture using the shell's centre, tile, stretch, fit, fill or span setting.
No open window or desktop icon is captured. JSON stores only the theme data.

The first glass appearance queues one background read. The worker releases
the file, COM object and GDI images after making an immutable summed-area
table per display. Each dimension has at most 768 cells. Only the main
dispatcher publishes a completed result. Display and relevant Windows
preference notifications invalidate the cache. Obsolete requests cannot
publish and a failed read stays cached until invalidation. There is no polling.

### Drawing and fallbacks

[TabGlass.fs](../WtProgram/Shared/TabGlass.fs) centres a diffuse texture on
the primary wallpaper. Each box average takes four lookups per channel
regardless of radius. Fixed-point bilinear interpolation keeps neighbouring
tabs on the same grid. The texture moves with the strip. Each shape owns a
temporary GDI+ brush and releases it after painting.

On supported Windows 11 desktops, [HostBackdrop.cs](../Win32/HostBackdrop.cs)
uses a Windows Composition [host backdrop brush](https://learn.microsoft.com/en-us/uwp/api/windows.ui.composition.compositor.createhostbackdropbrush)
to blur the live windows behind the strip. Windows controls this blur.
[GlassBackdrop.cs](../Win32/GlassBackdrop.cs) uploads the tint, titles and
icons to a layered, click-through child. The parent owns the original hit
mask. Rectangles derived from the silhouette clip the composition visuals
and are reused until the shape changes. Position changes reuse the uploaded
foreground while Windows updates the background. No screen reads or timers
are needed. Previews composite the tint over their own backgrounds.

The renderer bounds the dark and light endpoints of each tint against its
actual text colour. With light text on a dark tint, it removes some of the
neutral component and keeps the differences between the colour channels.
It finds the largest equal RGB contribution from a white backdrop that
still gives 4.5:1 text contrast. Every darker backdrop stays within that
limit. A vertical reflection shades each dark channel in proportion to its
tint to keep the gradient visible even when one component is near black.
The renderer reserves part of the interval for live blending, with alpha
at least 128 out of 255. Premultiplied channels leave room for
the full range of backdrop colours. Text and icons stay sharp above the blur.
Unified bars and columns leave gaps for the individual tab surfaces to
avoid stacking translucent layers. The shadow uses the outer silhouette,
independent of title and tint changes. Colour
coding in Fill mode, alerts and sampled captions keep their solid surfaces.
Stripes, strokes and indicators remain available. High Contrast takes
precedence before any wallpaper request. Disabled Windows transparency, an
unsupported shell or a pending read use the solid palette. A desktop without a
local image can still use live blur with a neutral tint. If the compositor is
unavailable, the renderer seals the foreground surface to keep underlying text
from showing through. Outer antialiasing and hit targets remain intact.

### Image backgrounds

[TabImagePicker.fs](../WtProgram/ManagerViewService/TabImagePicker.fs) uses
the same source-pixel selection control as the icon picker. File drop, the
clipboard and a direct HTTPS request all feed this control. A pasted PNG
takes precedence over the bitmap fallback to preserve transparency. The
HTTPS request uses the icon downloader's host and redirect checks, skips
favicon discovery and has a 12-second timeout. Replacing the source,
editing the address or closing the dialog cancels the pending request.
Only the latest request can publish its result on the UI thread.

The photo viewport supports pointer-centred zoom and panning independently
of the selection. The default Tile placement starts with the full image.
The other placements start at 18∶1 across the strip or 6∶1 for a single
tab. Corner drags keep the current ratio and edge drags change it.
Switching placement on an existing crop leaves its pixels intact.

[TabImage.fs](../WtProgram/Shared/TabImage.fs) isolates the selected pixels
before downsampling so filters cannot pull in pixels from outside the crop.
The result fits within 2304 × 192 pixels and 88 KiB of PNG bytes per variant,
leaving room for Base64, both palettes and metadata within the file limit.
The v1 `image` fill stores `imagePng` and an `imageLayout` of `tile` (default), `strip`,
`active` or `tab`. A theme contains no path or link and requires no network
access at load time. Group threads share immutable premultiplied pixels.

For `strip`, an optional `imageSidePng` pairs a panorama with a per-tab
image for vertical docks. Both images share the variant's 88 KiB budget.
The panorama fits the row height. Short rows crop the outer edges and
wide rows extend the flanks while preserving the centre's aspect ratio.
The same coordinate mapping samples title contrast and paints the strip.

Tile scales the image uniformly to fit one complete copy inside the row.
Sampling wraps in both directions from the row's top left. Vertical strips
use one row height for the tile. Other placements scale the image to cover
the destination and centre the visible region. Tile and Across the strip
share the occupied row bounds and adjust the frame for each tab's origin.
Single-tab placements use the tab bounds. The renderer composites transparent
pixels over the palette background. It lightens selected slots, especially
in icon-only mode, and shades inactive slots. Hover stays between them even
on solid black and white images. The highlight scales with image opacity.
The renderer measures the visible title with the same GDI+ format used to
draw it. It samples up to 31 by 7 points using the same crop, interpolation,
offsets and lighting as the fill. Once brightness varies, it paints one
rounded black background at 176/255 opacity behind the visible run. It checks
the requested text colour against that background over white, the brightest
possible result, and falls back to white text if needed. The backing includes
the ellipsis and emoji without changing layout or hit targets. Flat areas
retain direct contrast adjustment. Close glyphs still use a fine contrasting
edge on mixed backgrounds. Solid alerts, explicit colour fills and system
high contrast bypass picture sampling.

### Procedural textures

The v1 `fill` values `metal`, `wood`, `carbon`, `foil`, `blueprint`, `film`
`sketch` and the decorative fills share a registry with the editor. The file stores the fill key
and palette. [TabMaterials.fs](../WtProgram/Shared/TabMaterials.fs)
bounds the colour ramp against each tab's actual title colour and
disposes brushes and bitmaps after painting.

Metal scratches, wood grain and the carbon weave use deterministic
512 × 64 intensity maps. They share the strip origin at every DPI.
Blueprint uses a repeating grid with a major line every five cells.
Its arcs follow the tab edge. Foil uses a diagonal blend with stronger
reflections on the active tab. Film uses a warm blend and two rows of
perforations scaled to the tab height. Sketch traces the tab path twice
with fixed offsets, keeping the ink stable between paints. None of these textures require
a background timer, a screen capture or an external image.

### Verification

`TabThemes` uses a synthetic wallpaper to check all six placement modes,
negative coordinates, text contrast, fill overrides, preview refresh and
seam alignment at 100%, 125%, 150% and 200% scaling. It also exercises a
failed read, a superseded request and a successful retry, then edits and
round-trips both variants. `TabInteraction` covers moving a live strip,
changing theme and replacing the font cache. `SettingsTheme` checks grain,
contrast, material outlines, legacy font handling and JSON round trips.
`GroupLifecycle` completes the wallpaper read between group construction
and strip setup to verify that the first frame sees the latest theme.
The [rendering benchmark](performance.md) accepts `-Glass` to compare
wallpaper rendering with the equivalent plain strips.
