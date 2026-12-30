# Tab themes

Open **Settings → Appearance → Manage themes…** to compare live previews,
customise a theme or manage files. You can also run **Manage themes…** from the
command palette or `WindowTabs.exe --command browse-tab-themes`.

To preview themes on your windows, open the command palette (**Ctrl + Alt + P**
by default), search for **Tab themes** and press Enter. The list opens on
the current theme with one sample per theme, grouped as in Settings.
Use ↑ and ↓ to preview, Enter to keep the theme or Esc to restore the previous
one. To give the list its own shortcut, press **Alt + Enter** on **Tab themes**.

For a quick switch, open the list next to **Manage themes…** on the **Tab
themes** row. Both controls apply the same theme, including its material,
gradient and other effects. Each sample shows the active tab on the left
and a resting tab on the right. **Tab colors** adjusts the selected theme.
Both lists use the same group order. The quick list starts with **My themes**
when you have saved or imported themes. It runs down each column and
adjusts to the available space. Point at a
theme to try it in the preview above the list. Move away or press Escape
to return to the applied theme. Your windows keep their current colours
until you click a theme or press Enter.

Search by name or ID. With the search box empty, use ← and → to move
between columns. Use ↑ and ↓ to preview the choices.

## Choose a theme

In **Manage themes**, each theme appears once. **My themes** lists only
your saved files in name order and disappears when there are none.
Picking a theme moves the check mark and leaves the rows in place.
Type in **Search themes** at the top to jump to a theme by name, ID or
author. Click the highlighted current theme name at the bottom to find
its row, even if the group is folded. The checked preview shows the exact
variant in use.

Scroll through all themes on one page. Each heading shows the number of
themes in its group. Click a heading to fold or expand it. The heading
stays in reach as you scroll. The two buttons at the top right point apart
to **Expand all** and together to **Collapse all**. Each works in one click,
even when only some groups are open.

Each new gallery starts with every group expanded. You can fold any group
while browsing. Choosing a different theme opens its group automatically.

| Group | Themes |
| --- | --- |
| My themes | Themes you have created, copied or imported |
| Materials · 8 | Frosted Glass, Carbon Fiber, Holographic Foil, Celadon Glaze, Brushed Gold, Brushed Metal, Wood Grain and Mountain Lake |
| Gradients · 8 | Sunrise, Sakura, Iris, Lagoon, Lime, Moonlight, Sunset and Aurora |
| Special styles · 16 | Blueprint, Filmstrip, Sketch, Pixel Art, Sticky Notes, Crystal, Retro LCD, Stitch, Ink Wash, Windows 95, Comic, Cassette, Neon, Magic cards, High Contrast Mono and Retro Terminal |
| Vivid · 4 | Bright active tabs in green, orange, sky blue and red |
| Colors · 12 | Default, Windows (all tabs), Windows (active tab), eight colour palettes and Manual colors |
| Editors · 8 | Palettes inspired by code editors |

**Click the name or preview to apply and save a theme immediately.** The
gallery stays open so you can try another theme. The filled check mark
identifies the applied theme. A focus outline shows where the keyboard or
Find has moved. The footer names the active variant. Closing the gallery keeps it.
The curved arrow beside **Close** restores the colours you started with,
keeping layout changes made while you browsed. Ctrl+Z does the same.

Each row shows the version a click will apply. The three tabs show active,
hovered and inactive states from left to right. Previews follow your
interface mode, even if it changes while the gallery is open. All 55
built-in themes have both versions. An imported theme with one version
uses it in either mode.

**Mountain Lake** shows one continuous sunrise or moonlit panorama across
the top or bottom row. Left and right docks show a separate landscape
on each tab. Both pictures travel with each variant when you copy or
export the theme. Replacing or recropping the panorama, or changing its
placement, switches that variant back to one picture for all docks.

**Magic cards** picks up the application icon colours from the Alt+Tab
switcher. The tab theme and switcher style can be selected independently.
The active tab keeps its cyan rim when pressed or dragged.

Detail follows the row height in logical pixels, before display scaling.
Up to 22 px, the cards have a fine frame and a subtle paper texture.
At 23–31 px, the active card gains a soft oval highlight and a bevel.
Five gems sit to the left of the close button or pin. When neither is
visible, the gems move closer to the right edge of the card. Long titles
run over them without moving them or giving up space. At 32 px and above,
including side rows, the bronze frame gains an aged finish. Inactive and
icon-only cards omit the gems.

Two themes in **Colors** follow the accent you choose in Windows.

- **Windows (all tabs)** gives the whole row a soft tint. The active,
  inactive and hovered tabs use different amounts of the same colour.
- **Windows (active tab)** highlights just the current tab. It uses a deeper
  shade in light mode and a lighter shade in dark mode. The other tabs keep
  their neutral colours, even on hover. The title adjusts for contrast.

You can also find these themes by searching for **Windows accent** or
**Adaptive accent**, respectively. Duplicating or exporting a theme keeps
its link to Windows.

Choose **Colors → Manual colors** to keep your own light and dark palettes
in settings. Adjust them under **Tab colors**. **Reset colors** switches
back to Default and keeps the manual colours for next time. When you edit
a named theme under **Tab colors**, the changes stay with that theme and
an asterisk appears beside its name. The pencil edits a named theme in
place. **Manual colors** opens a copy so you can save a named theme.

Click a colour dot under **Tab colors**, in a border editor or in the
custom tab colour picker to choose a source. **Windows accent** tracks the
exact accent. **Adaptive accent** uses a darker shade on light tabs and
a lighter one on dark tabs. The source survives a restart. **Custom color**
keeps a fixed RGB value. Choose it to pin the current shade, even when
it matches the Windows accent. The command palette offers the same choices.

The eight **Editor** palettes use colour on the selected tab and its title.
Nord uses ice blue, Dracula purple, Solarized gold, Gruvbox orange,
Catppuccin pink, Tokyo Night indigo, One Dark coral and GitHub green.
These are WindowTabs adaptations. The other tabs keep quieter colours.
**High Contrast Mono** uses a blue selection on white or yellow on black.

**Retro Terminal** uses green monospace text on a pale mint background in
light mode and bright green on black in dark mode. The four **Vivid**
themes keep the same bright active tab in both modes. The other tabs
switch between pale and deep shades of that colour, without an accent line.

Under **Appearance → Active tab indicator**, directly below **Tab style**,
choose the default for themes that leave this setting to Appearance.
In the theme editor, **Effects → Active tab indicator** shows the effective
default in parentheses. For instance, **Use Appearance (Side bar)** follows
future changes to Appearance. Selecting **Side bar** there fixes that style
for the variant you are editing. **Off** disables it for that variant.

- **Long bar** underlines the active tab.
- **Outline** adds a frame to the active tab when it has none. It also works
  on side tabs.
- **Short bar** marks the centre of the edge next to the window.
- **Side bar** adds a short vertical mark on a horizontal tab.

The theme controls its own borders. Retro Terminal and High Contrast Mono
keep their borders with every indicator, including **Off**. **Outline**
uses the existing frame at its original width and colour. To change a
built-in theme's borders, choose **Edit → Effects** and adjust
**Active outline** or **Inactive outline**. Choosing **Off** hides its colour
picker. Turning it back on in the same draft restores the colour.

The gallery, editor and live tabs use the same priority. Changing the
default leaves the file untouched. Search for **Underline** or **Minimal
Outline** to find this setting. Both old presets remain available while
selected and their saved shortcuts still work.

- In System mode, choosing a paired theme also sets the other version if
  the other profile still has its untouched defaults. Subsequent choices
  keep a matched pair together. A separate choice or edit on the other
  side is preserved.
- For a specific variant, such as dark Aurora tabs in a light interface,
  search for **Dark** or **Light** in the command palette's **Tab themes**
  list. Opening the gallery preserves this
  choice. Select the theme in its group or the quick list to match the
  interface mode again.
- Windows High Contrast, automatic **Fill** colour coding and a full-width
  bar set to match the title bar can override colours.

### Keyboard shortcuts

- Move focus with ↑, ↓, Home, End, Page Up and Page Down. Press Enter or
  Space to choose a theme or toggle a heading. Use ← to fold and → to expand.
- Ctrl+F focuses **Search themes**. Typing jumps to the match and
  expands its group while keeping the rest of the list available. Use ↑
  and ↓ to visit other matches. Escape clears the search and returns focus
  to the list. Press Escape again to close the gallery.
- Ctrl+N starts a theme, Ctrl+O imports a file and F5 reloads the folder.
- With the table focused, F2 edits a theme, Ctrl+D duplicates it, and
  Shift+F10 opens its menu. Ctrl+C and Ctrl+V copy and paste theme JSON.
  Delete asks to remove the focused theme file.

## Compare gradients

In addition to the eight themes in **Gradients**, **Celadon Glaze** under
**Materials** uses a vertical gradient to imitate a ceramic glaze. Its light
version uses deep jade and its dark version uses pale mint.

The active tab shows the gradient. The inactive and hovered tabs use solid
colours. **Active tab · Gradient start** changes the first colour, both on
the Appearance page and in the editor. Set the end colour and angle under
**Effects**. If no text colour stays legible across the gradient, the tab
uses the start colour as a solid fill and the preview explains why.

## Make a theme

Choose **+** in the top right for a new theme. The **+** and **More**
buttons stay in the header as you scroll. To edit a theme, hover over
its row and click the pencil at the right. The editor opens without
applying that theme. Built-ins keep their name, position and two variants.
Saving records local changes. The restore icon at the far right of a
modified built-in asks before clearing edits to **both** variants. The
curved arrow beside **Close** only undoes your theme selection.

Choose **Copy to My themes** (two overlapping sheets). The new file
appears in **My themes** with an available name and includes quick edits.
The current theme stays applied. Use the new row's pencil to rename or
edit the copy. Hover over any icon to see its action.

1. For your own theme, enter a name and choose light, dark or both. When adding a missing variant,
   the editor starts with a copy of the existing one. **Editing** selects
   the variant for both columns and the live preview.
2. Click a colour dot or a source name to open the picker. With the
   field focused, press Alt+↓ or F4. The choices below the swatches show
   the colour each source provides. **Windows accent** follows your
   exact Windows colour. **Adaptive accent** uses a darker shade in the
   light variant and a lighter shade in the dark variant. State text can
   inherit the main text colour. **Indicator accent** colours the active
   mark and can supply an outline colour. When a mark needs more contrast,
   the editor shows the adjusted hex code next to **Indicator accent**.
   The picker and exported theme keep your original choice.
   The picker names the inherited
   source for each optional field. Choose **Custom color** to
   keep the current shade, or pick any colour directly to set a fixed
   value. You can also type a hex code in a fixed colour field.
3. Try a material, a gradient, a [picture](#use-a-picture) or an outline under
   **Effects** on the right. For a gradient, change the start colour on the
   left and its end colour and angle on the right. The preview stays below
   both columns and shows **Active**, **Hover** and **Inactive** from left
   to right in your current tab style. Side tabs use the floating shape. Editing
   the alert colour temporarily shows an alert on the third tab. A gradient
   that cannot keep the text readable falls back to a solid colour.
4. **JSON** opens the same draft in a text editor. Choose **← Edit** to
   return to the two columns. The JSON omits local IDs and categories.
   Long lines keep their formatting. A
   horizontal scrollbar appears when a line exceeds the editor width.
   Invalid input blocks saving. Fix the indicated field or syntax error
   to continue.
5. **Save** (Ctrl+S or Ctrl+Enter) writes the theme and immediately applies
   the variant you are previewing. The editor closes and **Manage themes**
   stays open with your selection in view. **Cancel** discards the draft.
   To rename a saved theme, edit its name and save it.

## Use a picture

Choose **Effects → Tab fill → Custom image**. Choose a file, drop a picture,
click **Paste image** or press Ctrl+V. You can paste a direct HTTPS image
link or type it into the address field and press Enter. PNG, JPEG, BMP and
GIF images can be up to 32 MiB, 48 megapixels and 16,384 pixels per side.

Drag the selection to move it. Drag a corner to keep its proportions or
an edge to change its width or height. Scroll over a detail to zoom in.
When zoomed in, drag outside the selection to pan, or use the middle
button anywhere. Click **Fit** to see the whole picture again. Changing
the view leaves the selection intact.

| Placement | Result |
| --- | --- |
| Tile | The complete selection repeats continuously from the start of the row |
| Across the strip | One continuous image across the occupied tabs, starting with an 18∶1 selection |
| Active tab only | The selected tab shows the picture and the others use their colours |
| Each tab | Each tab starts a fresh copy of the picture |

**Tile** starts with the whole image and accepts any crop ratio. The first
copy fits inside the strip without stretching. It normally matches the tab
height. An unusually wide image scales down to fit the row width. Copies
continue across tab boundaries and the last one may be partial.

The other three placements scale the picture to cover their destination.
The last two start with a 6∶1 selection. Extra pixels are cropped
equally on both sides or at the top and bottom. When the number or width of
tabs changes, the visible part can change too. Keep important details near
the centre.

WindowTabs brightens the active tab, with a stronger highlight when only
icons are visible. Inactive tabs are slightly darker, with hover between
the two. The tab colour shows through transparent pixels. Where the
picture varies behind a title, WindowTabs adds a dark
translucent background just behind the text. It keeps your text colour if
it stays legible on that background and otherwise uses white. Flat areas
use contrasting text directly. The picture stays visible around the icon,
close button and unused space. The **+** button has its own small background
when it sits over a picture.

**OK** puts the crop into the current light or dark draft. **Replace or crop…**
opens it again. To include parts outside a confirmed crop, load the original
picture again. **Save** embeds only the cropped PNG in the theme. You can
share it without sending a file path or link, and the theme works offline.

## Tab text

Tab titles use the system font. The built-in **Retro Terminal** theme uses a
fixed-width font in both light and dark mode. Choose **Settings → Appearance →
Bold tab text** to control which tabs use bold titles.

Imported themes and edited copies use the system font. Older theme files still
open with their colours and effects intact. WindowTabs ignores their font
setting and leaves it out of new exports.

## Materials

The editor offers 18 textures and decorative fills, including the patterns
under **Special styles**. Choose **Edit →
Effects → Tab fill** to try any of them with your own colours.
WindowTabs draws these patterns from the selected colours. To make a gold
finish, for example, choose **Brushed Metal** and set a warm gold active
tab colour. For a pattern of your own, choose **Custom image**.

- **Carbon Fiber** pairs a woven pattern with a red active tab.
- **Holographic Foil** gives the active tab a rainbow reflection and the
  other tabs a faint sheen.
- **Blueprint** combines a drafting grid with arcs along the right edge.
- **Filmstrip** frames the title with two rows of sprocket holes.
- **Sketch** outlines each tab in dark ink or white chalk. A blue pencil
  line marks the active tab and diagonal hatching marks the others.
- **Brushed Metal** adds fine horizontal highlights. **Brushed Gold** uses
  the same texture with a gold active tab.
- **Wood Grain** adds curved grain and knots in the colours of your theme.

These additional fills change the tab outline and surface together.
On a bottom or side strip the selection marks and stripes follow the window
edge while the titles and icons stay upright.

| Fill | Appearance |
| --- | --- |
| Pixel Art | Stepped corners, a pixelated close button and a checkerboard edge |
| Sticky Notes | Folded paper corners with a raised mint or green active note |
| Crystal | Bevelled glass with coloured reflections |
| Retro LCD | A green grid with a reverse-video active tab |
| Stitch | Leather grain and a dashed thread around the edge |
| Ink Wash | Misty ridges, a vermilion brush stroke and a small seal |
| Windows 95 | Raised grey buttons and a recessed active tab with a dotted outline |
| Comic | Slanted ink borders, halftone dots and bright contrasting fills |
| Cassette | A light paper label, corner screws and three coloured stripes |
| Neon | Blue and pink luminous outlines |
| Magic cards | Paper and bronze with details that adapt to the row height |

Sticky Notes and Comic use **Border** for the paper colour of every third
resting tab and **Accent** for the outline. The dark Cassette theme keeps
the paper label light and uses a dark casing. All these fills work offline
with Windows transparency turned off.

### Frosted Glass

Click **Frosted Glass** under **Materials**. To customise it, choose
**Edit → Effects**.
You can also set **Tab fill** to **Frosted Glass** in any theme.

- **Wallpaper blur** softens the wallpaper tint. Try 4 for more detail
  or 64 for softer colours. The default is 18 logical pixels.
- **Tint opacity** controls how much the tab colour covers the background.
  The default is 30%. At 100% the tint is solid. WindowTabs limits
  transparency to keep text readable on very bright or very dark backgrounds.

The preview blends with the settings page. On supported Windows 11 desktops,
Windows blurs the actual windows behind the strip, including during a drag.
Titles and icons stay sharp. Windows controls the blur strength. On a
uniform background the effect is subtle. Move the strip across a boundary
between two windows to see their colours blend. To add a border, select an
outline under **Active tab indicator**.
The centre of your primary wallpaper adds a soft tint to both the preview
and the strip. WindowTabs never captures the contents of other windows.

If glass looks solid, check **Transparency effects** in Windows. The tabs
use a solid colour while loading or when transparency or live blur is
unavailable. A plain desktop still supports live blur. Windows High Contrast takes precedence.
If automatic colour coding fills your tabs, switch it to **Stripe** to keep
the glass visible.

## Share and back up

Try [Harbour](harbour.json) for a complete example with two colour variants
and a gradient. Import it to preview both variants before saving.

Right-click a theme and choose **Export theme…** to save it as a UTF-8
JSON file or **Copy theme JSON** to share it through the clipboard.
Use **More** at the top to import a file or paste JSON as a draft.
Shared JSON contains the theme name, version,
optional author and available variants. Each import gets a new local ID.
If a name is taken, the editor suggests a suffix.

Each saved theme has one file in `Themes` next to `WindowTabsSettings.json`.
The normal location is `%APPDATA%\WindowTabs\Themes`. A portable installation
uses the `Themes` directory next to the executable. Both variants fit in one
file. Built-ins ship with the app. Local changes to built-ins live in
`Themes/Overrides`. Export includes the complete theme with quick edits.

Use **More → Open themes folder** to find the right directory. After editing
files outside the app, choose **Reload themes**. A saved theme keeps its ID
and file path when renamed. If its file changes while you edit, reload before
saving over it.

To remove a file without applying it, hover over its row in **My themes**
and click the trash icon at the far right. You can also press Delete or
right-click the row and choose **Delete theme…**. After
confirmation, any profile using that file returns to Default. Built-in
themes and Manual colors have no delete action.

For a hand-written file, use the [v1 schema](tab-theme.schema.json). This
minimal example defines just a dark variant. Missing colours use the dark
defaults.

```json
{
  "schemaVersion": 1,
  "name": "Harbour",
  "dark": {
    "colors": {
      "activeBg": "#133448",
      "inactiveBg": "#16212B",
      "activeText": "#FFFFFF",
      "accent": "@adaptiveAccent"
    },
    "effects": {
      "fill": "gradient",
      "gradientEnd": "#284A67",
      "gradientAngle": 20,
      "indicator": "Edge"
    }
  }
}
```

Files are limited to 256 KiB. For a picture, use `effects.fill` set to
`image`, `imageLayout` set to `tile` (default), `strip`, `active` or `tab`, and `imagePng`
containing a Base64 PNG. The editor scales each crop down to fit within
2304 × 192 pixels and 88 KiB per variant. With `strip` placement, an
optional `imageSidePng` supplies a separate picture for each tab in a
vertical dock. The two PNGs share that 88 KiB limit. A malformed file
or a duplicate ID is skipped independently of the other files. Details of
resolution, overrides and compatibility are in the
[theme framework design](theme-framework-design.md).
