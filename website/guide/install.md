---
description: Download WindowTabs, run it for the first time and check for updates.
---

# Install and update

## Download and run {#install}

[Download WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe) from the latest stable release. Move it to the folder where you want to keep it, then double-click it. Look for the WindowTabs icon in the system tray. If it is hidden, expand the tray icons.

<GuideDiagram kind="tray" caption="Show hidden icons in the system tray and look for the two overlapping tabs." />

## Start with Windows {#startup}

Right-click the tray icon and choose **Settings… → General**. Turn on **Start with Windows** to launch the app when you sign in.

## Update WindowTabs {#update}

Click the version number at the bottom of **Settings** and select **Check now**. If **Download and update** is available, select it to install the update. WindowTabs will restart. You can also update manually.

Download the new executable. Right-click the tray icon and choose **Exit WindowTabs**. Replace the old `WindowTabs.exe` with the new file, then double-click it. Your settings stay the same.

## Remove WindowTabs {#remove}

Turn off **Start with Windows** if it’s enabled. Right-click the tray icon, choose **Exit WindowTabs**, then delete `WindowTabs.exe`.

To remove your preferences as well, check the file location under **Settings → Support** before you exit. The usual path is `%AppData%\WindowTabs\WindowTabsSettings.json`. In portable mode, the file is next to the executable. After you exit, remove the settings file and move `WindowTabsSettings.json.bak` and `WindowTabsSettings.txt` elsewhere if present. Otherwise, WindowTabs can load the old settings again.

## What’s next {#next}

<div class="guide-next">
<a href="./"><strong>Create your first tab group</strong><span>Group Notepad and File Explorer, then switch between their tabs.</span></a>
</div>
