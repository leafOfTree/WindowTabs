# Agent guide

WindowTabs adds browser-style tabs to desktop windows. It is an F# WinForms app on
.NET Framework 4.8, with a small C# interop project (`Win32/`). Windows only.

## Build and test

- Build after code changes and run the tests relevant to the change. Leave the user's
  WindowTabs instance alone during development, testing, commits and pushes. Launch
  or restart the app only when the user asks to try a build or requests a desktop
  test that requires it. Starting a copy replaces the one running from any checkout.

```powershell
dotnet build WindowTabs.sln                 # Debug: WtProgram\bin\Debug\WindowTabs.exe
dotnet build WindowTabs.sln -c Release      # single static-linked exe, as CI ships it
powershell -NoProfile -ExecutionPolicy Bypass -File tests/Run-Tests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -Command "& ./tests/Run-Tests.ps1 -Suites Architecture,TabInteraction"
```

- `Run-Tests.ps1` builds a separate Debug copy into `tests/Debug`, compiles each
  `tests/<Suite>.fsx` into its own STA exe through `tests/TestHost.fsproj` and runs them
  serially on a hidden desktop (`-VisibleDesktop` to watch them). Different checkouts
  can build in parallel. Native UI runs wait automatically for the Windows session,
  and runs in the same checkout wait before building to protect `tests/Debug`.
  Let queued runs finish without starting a second copy or stopping another run.
- If a running Release `WindowTabs.exe` locks the output, build into a separate
  directory with `-p:OutDir=<absolute-path>/` to keep it running. A Debug build
  moves the running exe and `Win32.dll` aside (`*.running-*`, deleted by a later build).
- New suites must be added to the `$Suites` default and CI groups in `tests/Run-Tests.ps1`, start
  with `TestInit.run main`, and reference the app as `#r "Debug/WindowTabs.exe"`. A suite
  that moves the real pointer, such as `SplitViewDesktop`, goes in the `ValidateSet` only
  and runs on request with `-VisibleDesktop` (see [docs/testing.md](docs/testing.md)).
- Desktop E2E (`tests/Run-DesktopE2E.ps1`) drives real input and takes over the
  desktop; only run it when asked. See [docs/desktop-e2e.md](docs/desktop-e2e.md).
- CI (`.github/workflows/build.yml`) runs Release checks and four regression
  groups in parallel on separate runners; suites stay serial within each runner.
  Monthly coverage (`.github/workflows/coverage.yml`) enforces
  coverage floors (50% lines / 50% branches); release CI runs without coverage.

## Layout

- `WtProgram/WtProgram.fsproj` lists every source file in compile order. F# needs a
  file to come after everything it uses; add new files to the list at the right spot.
- `Program.fs`: entry point, window discovery, hotkey registration.
- `Commands.fs`: every named action, with its text, category and shortcut key; hotkeys,
  the palette and the command line all run commands from this one list.
- `Desktop.fs`, `WindowGroup.fs`, `TabStrip*.fs`: groups and the tab strip.
- `TaskSwitch.fs`: the Alt+Tab replacement (icon and list styles).
- `TabSearch.fs`, `CommandPalette.fs`: the palette: the window search and its page of
  commands and settings.
- `Shared/`: core types, Win32 wrappers, theme, DPI, `Strings`, `SettingsCatalog`.
- `ManagerViewService/`: the Settings window; one view per page under `Views/`.
- `GroupPlugins/`, `DesktopPlugins/`: per-group and app-wide behaviour.
- `docs/`: [architecture](docs/architecture.md), [testing](docs/testing.md),
  [settings](docs/settings-architecture.md), [performance](docs/performance.md).
  Read architecture.md before touching threading, settings persistence or popups.

## Rules that are easy to break

- **Background timers.** When adding, changing or removing recurring background work
  or a polling fallback, update [the timer inventory](docs/background-timers.md) in
  the same change. Include the reason, scope, interval and start and stop conditions.
- **Threads.** The main STA owns settings, discovery and the group registry; each
  group runs its own STA. Cross-thread calls go through the `Dispatched*` adapters in
  `Shared/Services.fs`. Group threads may `Send` to the main thread, never the other
  way round (except group creation). A new service method needs a line in its adapter.
- **Text.** Keep static user-visible translations in `WtProgram/Resources/Locale/<code>.tsv`
  (packed into `Locale.zip` at build time) and reference them from `Shared/Strings.fs`,
  where formatted/dynamic entries and `releaseSummary` remain inline. During feature
  development, English is sufficient: use `Localization.literal "English text"` with a
  `// TODO(l10n)` comment in `Shared/Strings.fs` so all interface languages display the
  English text. When changing existing English copy, mark the entry if its translations
  need updating. Follow the [release checklist](docs/releasing.md) to finish translations
  before tagging. Use `tr` for display, including accessible names and descriptions.
  Use `Localization.plain` for parsed strings such as file-dialog filters, and
  `Localization.all` for multilingual search. Keep option names in command examples
  and wildcard patterns in filters valid in every translation.
  When adding a language, update `LocalizedRecord`, `LocaleStore.allCodes`,
  `Localization.languages`, `LocalizedText.forLanguage`, `Strings.fs` inline entries,
  and add `Resources/Locale/<code>.tsv`; test both its explicit selection and Follow Windows.
- **Settings.** Captions, defaults, ranges, choices with their labels (`choiceLabels`) and
  shortcut defaults live in `Shared/SettingsCatalog.fs`; search, editors, the command palette
  and reset all read from there.
  Shortcuts use the hotkey-control encoding: virtual key in the low byte, `HOTKEYF_*`
  flags (Shift 1, Ctrl 2, Alt 4, Ext 8) in the high byte.
- **Command palette.** Users must be able to find and change every user-facing setting
  directly in the command palette, including per-app and per-group options from context
  menus. Match searches against the setting name and all choice labels. Use the same
  state and update logic as the original control so the value, scope and availability agree.
- **DPI.** Write sizes in logical pixels and scale at the point of use with
  `Dpi.scale`. Never persist a scaled value or rescale an already-scaled appearance.
- **Theme.** Settings-style UI takes colours from `SettingsColors.current()` and
  must look right in light, dark and high contrast.
- **Native resources.** Dispose GDI objects, icons, bitmaps and helper windows
  deterministically. Lists do not own item icons (`ImgHelper.disposeItems`).
  Dispose transient menus/popups on the next UI turn, not inside their own close event.

## Pull requests and releases

- Use short, descriptive branch names such as `faster-ci` or `readme-update-banner`.
  Do not add `codex/`, `claude/` or other tool-name prefixes. Use the user's exact
  branch name when one is provided.
- Opening or updating a PR triggers `build` and `Desktop E2E Hosted` automatically.
  When a merge is requested, wait for both workflows and every other PR check to
  succeed for the latest head commit before merging. Pending, skipped, cancelled
  or failed checks do not satisfy this requirement. New commits require new checks;
  local results alone are insufficient.
- Before merging a release candidate, including a beta, refresh all languages of
  `Strings.releaseSummary` with user-visible changes and preview the generated
  notes as described in [the release checklist](docs/releasing.md). The draft
  generator embeds the supplied translations and does not translate them.
- After an approved release, push a `vMAJOR.MINOR.PATCH` tag on the merged commit.
  `release.yml` uses the tag as the app version, builds, checks the exe carries that
  version, runs the suites, the smoke test and a Full desktop E2E on that exe, then
  creates a Release draft with it. Publishing the draft remains a separate
  action; a suffix such as `-beta.1` marks it as a prerelease.

## Style

- Documents committed to the repository (`docs/`, `README.md`, this file) are written in
  English; user-visible text in other languages lives only in `Shared/Strings.fs`.
- Match the surrounding F#: short `///` comments that say why, not what; no banner
  comments; existing helpers (`List2`, `Set2`, `Map2`, `Cell`) where the file uses them.
- Commit subjects are imperative, sentence case, describe the user-visible effect and
  have no prefix, e.g. `Keep tab text readable on every tab colour`.
- Add a regression assertion to the most relevant suite for each fixed defect.
- Do not commit `bin/`, `obj/`, `tests/Debug/` or `tests/coverage/`.
- **Line endings.** `.gitattributes` stores every text file with LF and Git converts on
  commit, so writing a file with CRLF or LF makes no difference to the diff. If a diff
  shows every line of a file changed, the file was committed with CRs: run
  `git add --renormalize <file>`, commit that on its own and add its hash to
  `.git-blame-ignore-revs`. `git ls-files --eol | grep -E 'i/(crlf|mixed)'` must stay empty.
