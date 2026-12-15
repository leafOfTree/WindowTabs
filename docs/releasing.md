# Publishing a release

Before merging the release candidate, finish translations for new or revised interface
text. From the repository root, run the same catalog check as the tag workflow:

```powershell
python tests/check_translations.py
```

For each entry, review the wording in its UI context across all supported languages.
Preserve placeholders, command options and file filter patterns. Remove each marker
once its translations are ready. Run the [regression suites](testing.md) on the
updated candidate and confirm the catalog check passes before tagging. The release build stops if the catalog contains an English fallback entry, a pending review marker, or an empty translation for nonempty English text. Identical translated labels such as OK are allowed.

Merge a PR whose **build** and **hosted desktop E2E** checks both passed on
its latest commit. For a broad modernization PR, describe the full scope: settings
and localization, tab rendering and DPI, input, workspaces, runtime ownership,
native resources, build tooling, tests and documentation.

Record the chosen version and release date in [CHANGELOG.md](../CHANGELOG.md),
keeping the user-facing changes. Check that [README.md](../README.md) describes
the version being released.

Update `Strings.releaseSummary` in `WtProgram/Shared/Strings.fs` for each tag,
including betas. Translate only changes users can notice, such as new features,
interaction improvements and fixes. Keep PR lists, tooling and internal changes
in the generated GitHub notes. Use short Markdown headings and bullets. Avoid
double hyphens inside summaries because they are embedded in HTML comments.

Preview the draft locally with a sample of the generated changes:

```powershell
dotnet fsi --define:RELEASE_NOTES packaging/ReleaseNotes.fsx CHANGELOG.md "$env:TEMP/notes.md"
```

The generator adds visible English highlights above the generated changes, then
appends one hidden `<!-- windowtabs:notes CODE` block per interface language.
It rejects empty summaries and bodies over 125,000 characters. Only the exe is
attached. Keep the comment blocks intact when editing a draft. The app selects
the current language, falls back to English and displays the original body for
older releases. All builds check stable releases by default. To test a published
beta, open the version link in Settings, turn on **Pre-release** and
select **Check now**. This compares the 30 most recent releases by version and
ignores drafts. A stable version supersedes its own beta. Turning the option off
restores the stable cache and never downgrades an installed build.

Tag the merged commit and push the tag, substituting the intended version below:

```powershell
git switch main
git pull --ff-only
git tag v2026.10.07
git push origin v2026.10.07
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

Review the draft and its translated highlights, then publish it on
GitHub. Pushing a tag prepares a draft; it does not publish the release or update
users' installed copies. Users download and replace the exe themselves.
