# Publishing a release

## Prepare the candidate PR

Before merging the release candidate, finish translations for new or revised interface
text across `WtProgram/Resources/Locale/*.tsv` (static strings packed into `Locale.zip`
at build time) and `WtProgram/Shared/Strings.fs` (formatted/dynamic entries and
`releaseSummary`). From the repository root, run the same catalog check as the tag workflow:

```powershell
python tests/check_translations.py
```

For each entry, review the wording in its UI context across all supported languages.
Preserve placeholders, command options and file filter patterns. Remove each marker
once its translations are ready. Run the [regression suites](testing.md) on the
updated candidate and confirm the catalog check passes before tagging. The release build stops if the catalog contains an English fallback entry, a pending review marker, or an empty translation for nonempty English text. Identical translated labels such as OK are allowed.

Record the chosen version and release date in [CHANGELOG.md](../CHANGELOG.md),
keeping the user-facing changes. Check that [README.md](../README.md) describes
the version being released.

Update `Strings.releaseSummary` in `WtProgram/Shared/Strings.fs` for each tag,
including betas. The generator reads these translations verbatim. Compare the
candidate with the previous beta in this series, or with the previous stable
tag for the first beta or a stable release. Users who skipped betas should see
the full set of highlights when they update to stable.
Translate only changes users can notice, such as new features,
interaction improvements and fixes. Keep PR lists, tooling and internal changes
in the generated GitHub notes. Use short Markdown headings and bullets. Avoid
double hyphens inside summaries because they are embedded in HTML comments.

Run the catalog check again after editing. Preview the draft locally using the
changelog as sample input. Review the English introduction and the translated
blocks at the end of the file. Check that each language covers the same changes.

```powershell
dotnet fsi --define:RELEASE_NOTES packaging/ReleaseNotes.fsx CHANGELOG.md "$env:TEMP/notes.md"
```

The generator adds visible English highlights above the generated changes, then
appends one hidden `<!-- windowtabs:notes CODE` block per interface language.
It rejects empty summaries and bodies over 125,000 characters. Only the exe is
attached. Keep the comment blocks intact when editing a draft. The app selects
the current language, falls back to English and displays the original body for
older releases. The generated file is temporary and does not need committing.

## Reproduce the release resource compression

Ordinary builds use the .NET SDK to pack the translation tables. The Release
jobs in the build and tag workflows also recompress them with Zopfli.
To match those jobs locally, run these commands from the repository root.

```powershell
python -m pip install --only-binary=:all: -r packaging/requirements.txt
dotnet build WindowTabs.sln -c Release -p:UseZopfli=true
```

[The compressor](../packaging/compress_zip.py) checks every decompressed entry
before writing the archive. The emoji importer runs the same step when the
catalog changes. Both archives use standard ZIP compression and the app
continues to read them with .NET Framework.

## Merge and tag

Wait for **build**, **Desktop E2E Hosted** and every other PR check to pass on
the latest commit before merging. For a broad modernization PR, describe the
full scope in the PR, including infrastructure and testing. After release
approval, check that the commit you tag is the reviewed merge on main.

Tag the merged commit and push the tag, substituting the intended version below:

```powershell
git switch main
git pull --ff-only
git log -1 --oneline
$tag = 'v2026.10.07-beta.1'
git tag $tag
git push origin $tag
```

A `vMAJOR.MINOR.PATCH` tag, optionally with a suffix such as `-beta.1`, triggers
[the release workflow](../.github/workflows/release.yml). It:

1. Builds the standalone Release exe, embedding the tag version.
2. Runs the regression suites in three parallel groups on separate Windows
   runners, without coverage instrumentation. Suites stay serial within each group.
3. Runs the isolated Release smoke test, then starts Full desktop E2E against the
   built exe as soon as the build job succeeds, without waiting for regressions.
4. Creates a **draft** GitHub Release with `WindowTabs.exe` and generated notes
   only after all preceding checks pass. A suffixed tag creates a prerelease draft.

## Review and publish separately

Verify the tag, target commit, prerelease flag and `WindowTabs.exe` attachment.
Check the rendered page for English highlights and the complete generated notes.
Check the raw Markdown for the localized blocks. If the English highlights need
editing, keep the visible text and all embedded summaries in sync. Publish the
reviewed draft only after approval. Drafts never appear in the updater.

## Verify the published update

1. Use an older build with the **Pre-release** switch, or a local dev build
   when testing the first release with this feature. Open Settings, click the version
   number and select **Check now**. With **Pre-release** off (the default on
   every build), a beta must not be offered.
2. Turn on **Pre-release** and check again. The app compares the 30 most recent
   releases by version. A stable build supersedes a beta of the same version.
   Turning the switch off restores the stable cache without downgrading the app.
3. Check the offered tag and link, change the interface language and reopen the
   dialog. Confirm that only the translated highlights appear. Mute the version
   with the bell, then restore reminders. Muting applies only to that tag.
4. Where GitHub supplies the executable's SHA-256 digest, test **Download only**
   and the update with restart on a disposable copy. Confirm the running version
   includes the expected beta suffix. Without a digest the button opens the
   GitHub release page for manual download.

## Package managers (WinGet and Scoop)

Stable releases are also distributed through Windows package managers:

- **WinGet (`leafOfTree.WindowTabs`):**
  1. For the initial submission, open a PR against `microsoft/winget-pkgs` with the
     manifests under [packaging/winget/](../packaging/winget/manifests/l/leafOfTree/WindowTabs/2026.11.20/).
     On Windows, validate them first with
     `winget validate --manifest packaging/winget/manifests/l/leafOfTree/WindowTabs/2026.11.20`.
  2. For automatic updates on every future stable release, fork `microsoft/winget-pkgs`
     into the token owner's account and add a classic Personal Access Token with the
     `public_repo` scope as the repository secret `WINGET_TOKEN`.
  3. Once `WINGET_TOKEN` is set, [the WinGet workflow](../.github/workflows/winget.yml)
     runs automatically when a non-prerelease GitHub Release is published (and can also
     be triggered manually via `workflow_dispatch`). Pre-releases are skipped.
- **Scoop (`extras/windowtabs`):**
  1. For the initial submission, open a PR against `ScoopInstaller/Extras` adding
     [packaging/scoop/windowtabs.json](../packaging/scoop/windowtabs.json) at
     `bucket/windowtabs.json`.
  2. Once merged, Scoop's Excavator bot uses `checkver` and `autoupdate` to pick up
     future stable GitHub Releases automatically; no GitHub Actions token is needed.

Once both upstream PRs are merged, add the `winget install leafOfTree.WindowTabs` and
`scoop bucket add extras && scoop install windowtabs` commands to [README.md](../README.md).

## Website and localized guide

Edit [the homepage](../website/index.html) and the Markdown under
[website/guide](../website/guide/). Use the same topic filenames and explicit
section anchors in every language. The [VitePress configuration](../website/guide/.vitepress/config.mjs)
defines the navigation. Keep steps usable without playing the recordings.
Check the English guide at `/guide/`, a translated article such as
`/guide/zh/`, and the right-to-left layout in Arabic.

After changing listed commands, regenerate the localized command data from
the Debug build with 32-bit Windows PowerShell on 64-bit Windows.

```powershell
dotnet build WindowTabs.sln
& "$env:WINDIR/SysWOW64/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -ExecutionPolicy Bypass -File website/guide/.vitepress/commands/export.ps1
```

Run `npm ci --prefix website/guide` and `npm run build:homepage --prefix website/guide`
to build the homepage and guide in `_site/`. The [Website workflow](../.github/workflows/website.yml)
assembles the Pages artifact with `website/assets/`, `docs/images/` and the public
files from `website/`. [check-site.py](../website/guide/check-site.py) checks language
coverage, links, media and search entries. Pull requests touching the workflow's
listed paths run the checks. Deployment runs from `main`. After deployment,
check the homepage, language switching and stable download on `windowtabs.app`.
