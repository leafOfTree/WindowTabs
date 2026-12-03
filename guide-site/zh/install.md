# 安装与更新

## 下载并运行 {#install}

[下载最新正式版 WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe)，把文件放到常用文件夹，双击运行。任务栏右下角出现 WindowTabs 图标，就说明已经启动。如果没看到，可以展开隐藏图标。

<GuideDiagram kind="tray" caption="点击托盘的向上箭头，在展开的面板里找两个标签叠在一起的图标。" />

## 随 Windows 启动 {#startup}

右键点击托盘图标，打开**设置…**→**常规**。开启**随 Windows 启动**后，WindowTabs 会在你登录时自动运行。

## 更新版本 {#update}

先下载新版可执行文件，再右键点击托盘图标，选择**退出 WindowTabs**。用新文件替换原文件夹里的 `WindowTabs.exe`，然后双击启动。已有设置会保留。

## 移除 WindowTabs {#remove}

1. 如果开启了**随 Windows 启动**，先关闭这一项。
2. 右键点击托盘图标，选择**退出 WindowTabs**，然后删除 `WindowTabs.exe`。

如果还想清除个人设置，可以删除 `%AppData%\WindowTabs\WindowTabsSettings.json`。使用便携配置时，设置文件和程序在同一文件夹。

## 下一步 {#next}

<div class="guide-next">
<a href="./"><strong>创建第一个标签组</strong><span>把记事本和文件资源管理器放进一组，试着在两个标签间切换。</span></a>
</div>
