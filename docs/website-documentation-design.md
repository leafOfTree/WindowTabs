# WindowTabs user guide

Design proposal for the public website.

## The first visit

The Docs link in the website header and footer opens **Create your first tab group**. A new user can download the executable, group two windows and learn how to separate them on one page. A returning user can choose a task from the sidebar. Introduce the homepage links when the first guides are ready to read.

## Navigation

| Section | First pages | Questions answered |
| --- | --- | --- |
| Get started | Create your first tab group | Where is the app after launch? How do I group two windows? |
| Everyday use | Group and separate windows · Switch and find tabs · Work in split view | How do I move a tab, find a window or compare two windows? |
| Automation | Auto-group an app · Group across apps · Save and restore a workspace | How do I repeat an arrangement? Which rule applies to a new window? |
| Reference | Keyboard shortcuts · Command palette · Appearance and settings | What is the default shortcut? Where do I change it? |
| Troubleshooting | Tab bar missing · A window joined the wrong group · Shortcut conflicts | What can I check, change and verify? |

Keep contributor material in the repository's existing `docs/` tree. Link to its architecture and testing guides from a single contributor link. Use the README as the starting source for user tasks and verify menu names and shortcut defaults against the stable release.

## Reading layout

Use the website's Segoe typography, neutral surfaces and blue links. On desktop, use a 224 px sidebar and an article column limited to 68 characters per line. On wide screens, show an “On this page” list for articles with at least three sections. On narrow screens, place a collapsible contents menu above the title. Keep visible keyboard focus, semantic headings, a skip link and a linkable anchor for each procedure.

Each article starts with a task and its outcome. Follow with prerequisites when needed, numbered steps, a visible success condition and a related task. Use the existing recordings for gestures. Supply all steps as text so readers can finish with the video paused. Expose settings paths and default shortcuts as selectable text.

### Example opening article

**Create your first tab group**

1. Download and run `WindowTabs.exe`. Look for the WindowTabs icon in the system tray.
2. Open Notepad and File Explorer. Drag the WindowTabs tab above Notepad onto the tab bar above File Explorer.
3. Click each tab. Both apps now share one tab bar, and the selected window comes forward.

**Separate a window:** drag its tab away from the group and release it. Embed the existing drag-group recording here. Link next to “Auto-group an app”. If a maximized window hides the tab bar, point at the tab edge.

## Language, theme and links

The homepage offers every language in the desktop app. It matches the browser's language preferences on first visit and remembers a manual language choice. Its Docs link opens the first guide in the selected language. English articles live at `/guide/`; other languages use paths such as `/guide/zh/`. The VitePress language menu keeps the current article when switching languages. Arabic pages use right-to-left layout.

## Authoring and publication

Edit the Markdown under `guide-site/`. Keep topic filenames and explicit section anchors consistent across languages. The sidebar uses the article headings and the section order in `guide-site/.vitepress/config.mjs`. After changing desktop commands, build the Debug app and run `guide-site/.vitepress/commands/export.ps1` with 32-bit Windows PowerShell to refresh the localized command reference.

The Website workflow installs dependencies from the lockfile, builds static HTML with VitePress, and checks the assembled Pages artifact for language coverage, links, media, and search entries. Pull requests run the build and checks. Deployments use the artifact built from `main`.

Before the first deployment, select **GitHub Actions** under **Settings → Pages → Build and deployment → Source**. Keep the custom domain configured as `windowtabs.app`. Run the Website workflow on `main` after merging if a deployment has not already started. Check the homepage, a localized guide, and the stable download on the custom domain.
