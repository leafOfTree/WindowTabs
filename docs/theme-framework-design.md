# Unified theme framework

## 1. Goals and invariants

WindowTabs already has ten muted colour presets (light and dark), a dynamic Windows
accent preset, custom palettes, and five `activeTabIndicator` modes. This design
unifies those into a declarative, extensible theme framework that supports richer
visual styles in Phase 1 and user-authored, shareable JSON themes in Phase 2.

See [theme-styles-preview.html](theme-styles-preview.html) for an interactive
offline visual reference of every proposed style, and
[settings-architecture.md](settings-architecture.md) for the surrounding settings
and theme flow.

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
- **Legacy compatibility.** Existing `settings.json` keys (`tabLightPreset`,
  `tabDarkPreset`, `tabPresetEdits`, `tabLightColors`, `tabDarkColors`,
  `tabUseCustomColors`, `activeTabIndicator`) continue to load without migration.
- **Precedence rules.**
  1. Windows High Contrast always wins: system colours are forced and all theme
     effects are turned off.
  2. Per-tab, per-group, and per-app **Fill** colour coding overrides theme
     background colours and gradients; **Stripe** colour coding coexists with
     themes.
  3. **Unified** tab bars in **Caption** mode sample the window caption and reset
     the fill to solid with default text colours; **Theme** mode keeps the full
     theme.
  4. `TextContrast.readable` remains the final WCAG 4.5:1 safety net for every
     tab state.

## 2. Design boundaries

1. **Shape and geometry remain orthogonal.** `tabStyle` (`Joined`, `Folder`,
   `Floating`) and all `TabGeometry` numbers belong to the user and are never
   overridden by a theme.
2. **Surface and visual effects belong to the theme.** Fill (solid or gradient),
   stroke, inactive edge accent bar, per-state text colours, accent colour, and
   monospace font are driven by the active theme variant.
3. **`activeTabIndicator` gains `"Theme"` ("Follow theme") as its default.**
   The existing ten Classic presets set `indicator = None` (renders as `"Off"`),
   preserving current behaviour for users who never changed the setting. Themes
   such as `underline` declare an indicator (`"Edge"`), and any explicit user
   choice (`Edge`, `Bar`, `Side`, `Outline`, `Off`) overrides the theme.
4. **Paired and single-mode themes share one format.** A single JSON document may
   contain `light`, `dark`, or both variants. `lightPreset` and `darkPreset`
   remain independent in `settings.json`. Under `SystemTheme`, picking a paired
   theme also pairs the opposite profile **only** when that profile is still at
   its untouched default (`""` or `"Default"` with no entry in `presetEdits`).
5. **Phased delivery.**
   - **Phase 1:** Core data model, JSON Schema v1 parser/serializer, key-based
     `ThemeRegistry`, five lightweight GDI+ rendering primitives, 18 new built-in
     themes, and automated tests.
   - **Phase 2:** User `<settingsDir>/Themes/*.json` loading, Save As Theme,
     clipboard/file JSON import and export, categorized dual-tab preview picker,
     and full Command Palette parity.
   - **Phase 3 (optional):** `fill: "glass"` wallpaper-blur backend.

## 3. Phase 1 data model and JSON Schema v1

### 3.1 Resolved runtime effects (`Shared/TabStripTypes.fs`)

All dimensions are stored in logical pixels and scaled at the point of use with
`Dpi.scale`.

```fsharp
type TabFillStyle =
    | SolidFill
    | GradientFill of endColor:Color * angle:float32
    // Phase 3 reservation; parsed safely as SolidFill in Phase 1.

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
    activeTextColor: Color option   // None uses tabTextColor
    inactiveTextColor: Color option // None keeps the existing fade 0.3 rule
    accentColor: Color option       // None falls back to ThemeService.accent
    indicator: string option        // "Edge"|"Bar"|"Side"|"Outline"|"Off"
    inactiveEdgeAccent: bool        // vivid style: thin accent bar on inactive tabs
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
type ThemeColorToken =
    | FixedColor of Color
    | SystemAccentToken     // "@systemAccent" -> SystemAccent.chosen()
    | SystemAccentFillToken // "@systemAccentFill" -> SystemAccent.fill dark

type ThemeCategory =
    | ClassicTheme
    | EditorTheme
    | VividTheme
    | StyledTheme
    | UserTheme // Phase 2

type ThemeFillSpec =
    | SolidSpec
    | GradientSpec of endColor:ThemeColorToken * angle:float32

type ThemeStrokeSpec = {
    activeWidth: int
    inactiveWidth: int
    activeColor: ThemeColorToken option
    inactiveColor: ThemeColorToken option
}

type TabThemeVariant = {
    palette: TabPalette
    paletteResolver: (bool -> Color -> TabPalette) option // dynamic built-ins only
    activeText: ThemeColorToken option
    inactiveText: ThemeColorToken option
    accent: ThemeColorToken option
    fill: ThemeFillSpec
    indicator: string option
    inactiveEdgeAccent: bool
    stroke: ThemeStrokeSpec option
    font: TabFontStyle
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

Single-mode theme with visual effects (`sunset-gradient`):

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
      "activeText": "#FFFFFF",
      "inactiveText": "#B3A6C0",
      "accent": "#FF7E5F"
    },
    "effects": {
      "fill": "gradient",
      "gradientEnd": "#B54BD8",
      "gradientAngle": 120,
      "indicator": null,
      "inactiveEdgeAccent": false,
      "stroke": null,
      "font": "system"
    }
  }
}
```

Validation and fallback rules (pure functions, no WinForms or IO):

- Missing `schemaVersion` defaults to `1`. Higher versions parse known fields
  without failing.
- Colour tokens accept `#RRGGBB`, `RRGGBB`, `@systemAccent`, and
  `@systemAccentFill`. An invalid colour field falls back to the corresponding
  profile default (`Theme.lightPalette` or `Theme.darkPalette`).
- Unknown `effects.fill` values (including future `"glass"`) downgrade safely
  to `SolidFill`.
- `gradientAngle` wraps into `[0, 360)`.
- `stroke.activeWidth` and `stroke.inactiveWidth` clamp to `[0, 4]` logical px.
- A theme must define at least one of `light` or `dark` to be valid.
- Missing or unsafe `id` characters normalize to a safe slug.

## 4. `ThemeRegistry` and `PaletteEditing`

[ThemePresets.fs](../WtProgram/Shared/ThemePresets.fs) currently keeps four
parallel arrays (`order`, `names`, `keys`, `palettes`) coupled by array index.
That breaks down for asymmetric light/dark theme lists (such as dark-only
`dracula`) and dynamically loaded user themes.

Phase 1 introduces a key-based `ThemeRegistry`:

- `ThemeRegistry.all () : TabThemeDefinition list` — built-ins in category order
  (Phase 2 appends valid user themes).
- `ThemeRegistry.forProfile (dark:bool) : (TabThemeDefinition * TabThemeVariant) list`
  — only themes providing a variant for the requested profile.
- `ThemeRegistry.tryFind (id:string) : TabThemeDefinition option` —
  case-insensitive lookup preserving legacy keys (`Default`, `Ocean`, `Forest`,
  `Slate`, `Teal`, `Sand`, `Amber`, `Rose`, `Plum`, `Accent`).
- `ThemeRegistry.resolveVariant (dark:bool) (id:string) : (TabPalette * TabEffects) option`
  — resolves `@systemAccent` / `@systemAccentFill` tokens and the dynamic
  `Accent` tint palette against the cached `SystemAccent` values.

Retain `ThemePresets.customKey = "custom"`, `ThemePresets.accentKey = "Accent"`,
and `ThemePresets.previewColor` for compatibility.

In [AppearanceEditing.fs](../WtProgram/Shared/AppearanceEditing.fs), migrate
`PaletteEditing` from index-based calls to key-based calls and add
`chooseTheme dark id (s:AppearancePreferences)`:

1. Update the requested profile (`darkPreset`/`darkPalette` or
   `lightPreset`/`lightPalette`) to `id`, keeping any saved `presetEdits` entry.
2. When `s.mode = SystemTheme`, the theme defines both `light` and `dark`, and
   the opposite profile is still untouched default (`""` or `"Default"` with no
   entry in `presetEdits`), also switch the opposite profile to `id`. Never
   overwrite a customized opposite profile.

## 5. Rendering primitives

Changes are concentrated in [TabStripSprite.fs](../WtProgram/TabStripSprite.fs),
[TabStrip.fs](../WtProgram/TabStrip.fs), and
[AppearanceView.fs](../WtProgram/ManagerViewService/Views/AppearanceView.fs):

1. **Per-state text colours (`textColor`).** When not `filled` and not High
   Contrast: active, hovered, and captured tabs prefer `tabEffects.activeTextColor`
   (falling back to `appearance.tabTextColor`); inactive tabs prefer
   `tabEffects.inactiveTextColor` (falling back to the existing `fade 0.3`).
   `TextContrast.readable` still runs last.
2. **Gradient fill (`drawSurface`).** When `this.isTop`, not `filled`,
   `this.displayInfo.bgColor.IsNone`, and `tabEffects.fill = GradientFill(endColor, angle)`,
   fill the active tab path with `use brush = new LinearGradientBrush(bounds, this.fillColor, endColor, angle)`.
   Guard against `bounds.Width <= 0 || bounds.Height <= 0` by falling back to
   `SolidBrush`.
3. **Tab stroke (`drawSurface`).** When `tabEffects.stroke = Some s` and not High
   Contrast, pick `w = Dpi.scale (if this.isTop then s.activeWidth else s.inactiveWidth)`.
   When `w > 0`, stroke the inset tab path using `activeColor` or `inactiveColor`
   (falling back to `accentColor`, then `tabBorderColor`). Merge with the
   existing `needsOutline` guard so tabs are never double-outlined.
4. **Active indicator and inactive edge accent (`drawIndicator`).**
   - Compute the effective indicator style:
     ```fsharp
     let style =
         if this.displayInfo.activeIndicator = "Theme" then
             defaultArg this.appearance.tabEffects.indicator "Off"
         else this.displayInfo.activeIndicator
     ```
   - Outside High Contrast, prefer `this.appearance.tabEffects.accentColor` over
     `ThemeService.accent (Theme.darkBar this.fillColor)` before applying
     `TextContrast.readable`.
   - When `tabEffects.inactiveEdgeAccent` is `true`, the tab is inactive, not
     `filled`, and High Contrast is off, draw a `Dpi.scale 2` thick accent bar
     along the window-facing edge, reusing the edge geometry for all four dock
     orientations (`TabDockTop`, `TabDockBottom`, `TabDockLeft`, `TabDockRight`).
5. **Monospace font (`TabMetrics.fontWith`).** Extend `TabMetrics.font` with
   `TabMetrics.fontWith fontStyle height style`. `SystemFont` keeps the existing
   `UiFace.text SystemFonts.MenuFont.Name` resolution; `MonospaceFont` tries
   `Cascadia Mono` -> `Consolas` -> `FontFamily.GenericMonospace`.
   [TabStrip.fs](../WtProgram/TabStrip.fs) rebuilds and deterministically
   disposes its four cached fonts (`normalFont`, `boldFont`, `renamedFont`,
   `renamedBoldFont`) whenever `appearance.tabEffects.font` changes.
   [AppearanceView.fs](../WtProgram/ManagerViewService/Views/AppearanceView.fs)
   passes `appearance.tabEffects.font` when painting its preview.
6. **Unified caption mode (`UnifiedBar.matchCaption`).** When overriding colours
   from a sampled caption bar, reset `tabEffects.fill` to `SolidFill` and clear
   `activeTextColor` / `inactiveTextColor` so custom gradients or text tints do
   not clash with the window caption.

## 6. Built-in themes

### 6.1 Classic (10 existing presets, unchanged)

`Default`, `Accent`, `Ocean`, `Teal`, `Forest`, `Sand`, `Amber`, `Rose`, `Plum`,
and `Slate` remain unchanged in both light and dark profiles under
`ClassicTheme`. All ten use `indicator = None` and `TabEffects.plain`.

### 6.2 Editor (8 new themes)

| ID | Mode | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `nord` | dark | `#3B4252` | `#2E3440` | `#434C5E` | `#262B35` | `#ECEFF4` | `#ECEFF4` | `#B8C2D3` | `#88C0D0` |
| `dracula` | dark | `#44475A` | `#282A36` | `#363949` | `#1E1F29` | `#F8F8F2` | `#F8F8F2` | `#A9ABC0` | `#BD93F9` |
| `solarized` | light | `#FDF6E3` | `#EEE8D5` | `#F5EFDC` | `#DDD6C1` | `#586E75` | `#073642` | `#839496` | `#268BD2` |
| `solarized` | dark | `#073642` | `#002B36` | `#0A404E` | `#00212B` | `#93A1A1` | `#EEE8D5` | `#839496` | `#268BD2` |
| `gruvbox` | dark | `#3C3836` | `#282828` | `#504945` | `#1D2021` | `#EBDBB2` | `#FBF1C7` | `#BDAE93` | `#FE8019` |
| `catppuccin` (Latte) | light | `#EFF1F5` | `#DCE0E8` | `#E6E9EF` | `#CCD0DA` | `#4C4F69` | `#4C4F69` | `#6C6F85` | `#8839EF` |
| `catppuccin` (Mocha) | dark | `#313244` | `#181825` | `#252536` | `#11111B` | `#CDD6F4` | `#CDD6F4` | `#A6ADC8` | `#CBA6F7` |
| `tokyo-night` | dark | `#24283B` | `#16161E` | `#1F2335` | `#101014` | `#C0CAF5` | `#C0CAF5` | `#7F89B5` | `#7AA2F7` |
| `one-dark` | dark | `#282C34` | `#21252B` | `#2C313A` | `#181A1F` | `#ABB2BF` | `#D7DAE0` | `#8B92A0` | `#61AFEF` |
| `github` | light | `#FFFFFF` | `#F6F8FA` | `#EEF1F4` | `#D0D7DE` | `#57606A` | `#1F2328` | `#6E7781` | `#0969DA` |
| `github` | dark | `#0D1117` | `#161B22` | `#21262D` | `#30363D` | `#C9D1D9` | `#F0F6FC` | `#8B949E` | `#58A6FF` |

### 6.3 Vivid (4 new themes, dark, `inactiveEdgeAccent: true`)

| ID | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `vivid-green` | `#80C241` | `#1E2A18` | `#2B3B22` | `#121A0E` | `#E6F4D8` | `#0F1A08` | `#A9C98C` | `#80C241` |
| `vivid-orange` | `#F39700` | `#2B2016` | `#3C2D1E` | `#1C150E` | `#FCE7C8` | `#1E1300` | `#D6B38A` | `#F39700` |
| `vivid-sky` | `#00B2E5` | `#13232B` | `#1C323D` | `#0C171C` | `#D4F2FC` | `#001B24` | `#8DBCCC` | `#00B2E5` |
| `vivid-red` | `#E60012` | `#2B1416` | `#3D1D20` | `#1C0D0E` | `#FBD6D9` | `#FFFFFF` | `#CF9097` | `#E60012` |

### 6.4 Styled (6 new themes)

| ID | Mode | Active | Normal | Hover | Border | Text | Active text | Inactive text | Accent | Effects |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `underline` | light | `#F3F3F3` | `#F3F3F3` | `#E8E8E8` | `#DDDDDD` | `#444444` | `#111111` | `#666666` | `@systemAccentFill` | `indicator: "Edge"` |
| `underline` | dark | `#181818` | `#181818` | `#262626` | `#111111` | `#CCCCCC` | `#FFFFFF` | `#9A9A9A` | `@systemAccentFill` | `indicator: "Edge"` |
| `minimal-outline` | light | `#FFFFFF` | `#FAFAFA` | `#F0F0F0` | `#CFCFD6` | `#555555` | `#7C3AED` | `#777777` | `#7C3AED` | `stroke: { activeWidth: 2, inactiveWidth: 1 }` |
| `minimal-outline` | dark | `#1E1E24` | `#18181D` | `#25252E` | `#383846` | `#C8C8D4` | `#A78BFA` | `#8E8E9E` | `#A78BFA` | `stroke: { activeWidth: 2, inactiveWidth: 1 }` |
| `sunset-gradient` | dark | `#FF7E5F` | `#1E1A24` | `#2C2635` | `#151219` | `#E9DFF0` | `#FFFFFF` | `#B3A6C0` | `#FF7E5F` | `Gradient(#FF7E5F -> #B54BD8, 120°)` |
| `aurora-gradient` | dark | `#16B89A` | `#141B24` | `#1F2A38` | `#0D1218` | `#D9EAF5` | `#FFFFFF` | `#93A9BB` | `#2BD2A6` | `Gradient(#16B89A -> #5B6CF0, 120°)` |
| `high-contrast-mono` | dark | `#000000` | `#000000` | `#1A1A1A` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` | `#FFD400` | `stroke: { activeWidth: 2, inactiveWidth: 1, activeColor: #FFD400, inactiveColor: #FFFFFF }` |
| `retro-terminal` | dark | `#04140A` | `#000000` | `#062010` | `#1F6B33` | `#33FF66` | `#6DFF94` | `#1FBF4C` | `#33FF66` | `stroke: { activeWidth: 1, inactiveWidth: 1, activeColor: #33FF66, inactiveColor: #1F6B33 }`, `font: MonospaceFont` |

All built-ins omit `flashBg` unless specified, inheriting `Theme.lightPalette.tabFlashBgColor`
or `Theme.darkPalette.tabFlashBgColor`.

## 7. Files to add or modify (`WtProgram.fsproj` compile order)

| Action | File | Summary |
| --- | --- | --- |
| Modify | `WtProgram/Shared/TabStripTypes.fs` | Add `TabFillStyle`, `TabFontStyle`, `TabStrokeStyle`, `TabEffects`, and `TabAppearanceInfo.tabEffects` |
| Modify | `WtProgram/Shared/AppearanceModel.fs` | Pass `TabEffects.plain` in `TabPalette.compose`; add `composeWith` |
| Modify | `WtProgram/Shared/Strings.fs` | Prepend `Localization.literal "Follow theme"` (with `// TODO(l10n)`) to `Settings.indicatorStyles` |
| Modify | `WtProgram/Shared/SettingsCatalog.fs` | Set `active-tab-indicator` choices to `["Theme";"Edge";"Bar";"Side";"Outline";"Off"]` with default `"Theme"` |
| Modify | `WtProgram/Shared/Theme.fs` | Accept `TabEffects` in `Theme.resolve`; force `TabEffects.plain` in High Contrast |
| **Add** | `WtProgram/Shared/TabTheme.fs` (after `Theme.fs`) | Declarative types, colour token resolution, JSON v1 read/write and validation |
| **Add** | `WtProgram/Shared/TabThemeBuiltins.fs` (after `TabTheme.fs`) | Unified definitions for the 10 existing Classic themes and 18 new themes |
| Modify | `WtProgram/Shared/ThemePresets.fs` | Introduce key-based `ThemeRegistry`, keeping compatibility members and `SystemAccent` logic |
| Modify | `WtProgram/Shared/ThemeService.fs` | Resolve both `TabPalette` and `TabEffects` via `ThemeRegistry` |
| Modify | `WtProgram/Shared/AppearanceEditing.fs` | Migrate `PaletteEditing` to key-based lookup and paired-theme synergy |
| Modify | `WtProgram/TabStripSprite.fs` | Implement the five rendering primitives, `TabMetrics.fontWith`, and `UnifiedBar.matchCaption` reset |
| Modify | `WtProgram/TabStrip.fs` | Rebuild and dispose cached fonts when `appearance.tabEffects.font` changes |
| Modify | `WtProgram/Commands.fs` | Update `SettingRows.presetChoices` and preset shortcuts to read from `ThemeRegistry` |
| Modify | `WtProgram/CommandPalette.fs` | List, search, and apply themes from `ThemeRegistry` (including `Follow theme` indicator) |
| Modify | `WtProgram/ManagerViewService/Views/AppearanceView.fs` | Bind preset list by key for the active profile; pass `tabEffects.font` and effects into preview |
| Modify | `WtProgram/WtProgram.fsproj` | Register `Shared\TabTheme.fs` and `Shared\TabThemeBuiltins.fs` in order (`TreatWarningsAsErrors=true`) |

Phase 1 keeps the existing preset dropdown control in `AppearanceView.fs` to
keep the UI regression surface small. The categorized dual-tab preview picker
lands in Phase 2 together with user theme management.

## 8. Verification plan

1. **`tests/SettingsTheme.fsx`**
   - JSON v1 round-trip for paired, single-mode, and effects themes.
   - Fault tolerance: invalid hex colour, unknown `fill: "glass"`, out-of-range
     stroke widths, out-of-range gradient angle, missing `schemaVersion`.
   - `@systemAccent` and `@systemAccentFill` token resolution, and High Contrast
     stripping all effects in `Theme.resolve`.
   - Legacy `settings.json` compatibility (`tabLightPreset = "Ocean"`,
     `tabDarkPreset = "Accent"`, `tabPresetEdits`, missing or `"Off"`
     `activeTabIndicator`).
   - Paired-theme synergy under `SystemTheme`: selecting `catppuccin` pairs an
     untouched default opposite profile, and leaves an edited or custom opposite
     profile alone.
   - Bitmap pixel assertions: `GradientFill` differs across the active tab
     width without throwing; `inactiveEdgeAccent` draws the accent bar along the
     window edge; `underline` shows its edge line under `"Theme"` and hides it
     under `"Off"`; `retro-terminal` resolves a monospace font; every built-in
     theme achieves WCAG contrast >= 4.5 after `TextContrast.readable`.
2. **`tests/CommandPalette.fsx`**
   - Searching `Catppuccin`, `Nord`, and `Sunset Gradient` finds, previews, and
     switches the theme.
   - Switching `active-tab-indicator` to `Follow theme` updates the setting.
3. **Build and CI (Windows)**
   - `dotnet build WindowTabs.sln`
   - `dotnet build WindowTabs.sln -c Release`
   - `powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/Run-Tests.ps1 -Suites SettingsTheme,CommandPalette,SettingsEditors,Architecture"`
   - Confirm PR checks (`build` and `Desktop E2E Hosted`) pass.

## 9. Phase 2 and Phase 3 roadmap

- **Phase 2 — User themes, sharing, and picker UI**
  - Load user `*.json` files from `<settingsDir>/Themes/` (portable-aware),
    skipping invalid files gracefully and logging diagnostics.
  - Save current edits as a new named theme; rename and delete user themes.
  - Copy theme JSON to clipboard, import from clipboard with live validation and
    preview, import/export `.json` files, and open the Themes folder.
  - Upgrade the Appearance preset picker to a categorized list with mini
    active/inactive dual-tab previews (showing gradients, strokes, and edge
    indicators), and mirror all actions in the Command Palette.
- **Phase 3 (optional) — Frosted glass (`fill: "glass"`)**
  - Wallpaper sampling and blur backend plugged into `TabFillStyle` without
    changing the theme JSON schema.
