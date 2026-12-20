---
description: 下载并首次运行 WindowTabs，了解如何检查更新。
---

# 安装与更新

## 下载并运行 {#install}

[下载最新正式版 WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe)，把文件放到常用文件夹，双击运行。任务栏右下角出现 WindowTabs 图标，就说明已经启动。如果没看到，可以展开隐藏图标。

<GuideDiagram kind="tray" caption="点击托盘的向上箭头，在展开的面板里找两个标签叠在一起的图标。" />

## 随 Windows 启动 {#startup}

右键点击托盘图标，打开**设置… → 常规**。开启**随 Windows 启动**后，WindowTabs 会在你登录时自动运行。

## 更新版本 {#update}

在**设置**窗口底部点击版本号，再点击**立即检查**。看到**下载并更新**按钮后，点击它即可安装更新。WindowTabs 会自动重启。

要手动更新，先下载新版可执行文件，再右键点击托盘图标，选择**退出 WindowTabs**。用新文件替换原文件夹里的 `WindowTabs.exe`，然后双击启动。已有设置会保留。

## 移除 WindowTabs {#remove}

如果启用了**随 Windows 启动**，先关闭此项。右键点击托盘图标，选择**退出 WindowTabs**，然后删除 `WindowTabs.exe`。

如果还要移除个人设置，请在退出前到**设置 → 支持**查看设置文件的位置。默认路径是 `%AppData%\WindowTabs\WindowTabsSettings.json`。便携模式下，设置文件与程序在同一文件夹。退出后删除设置文件。如果同一文件夹中还有 `WindowTabsSettings.json.bak` 或 `WindowTabsSettings.txt`，也请将它们移到别处，以免下次启动时重新载入旧设置。

## 下一步 {#next}

<div class="guide-next">
<a href="./"><strong>创建第一个标签组</strong><span>把记事本和文件资源管理器放进一组，试着在两个标签间切换。</span></a>
</div>
