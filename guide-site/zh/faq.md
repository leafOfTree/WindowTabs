# 常见问题

## 为什么窗口上没有标签？

先把鼠标移到标签栏原来的边缘，检查[自动隐藏](./appearance.md#troubleshooting)。如果仍然没有，打开[应用规则](./app-tabs.md)，检查这个应用是否启用了标签。用普通窗口测试，对话框不会显示标签。

## 为什么拖进去没有反应？

要把两个窗口归组，请拖动**窗口上方的 WindowTabs 标签**，在另一个窗口的标签栏上松开。要[分屏](./split.md#drag)，则拖到窗口边缘内侧，等预览展开后再松开。如果拖的是文件，检查目标应用是否以管理员身份运行：Windows 会阻止普通应用向它拖放文件。

## 窗口已经归组，为什么任务栏还是有多个按钮？ {#taskbar-buttons}

先检查当前组是否启用了[合并任务栏图标](./taskbar.md)。如果已经启用，检查 WindowTabs 和组内应用的运行权限。例如，若只有 WindowTabs 是以管理员身份启动的，退出它，再用普通方式启动后重试。 [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## 怎么只在资源管理器里使用手势，让其他应用保留右键拖动？ {#explorer-gestures}

打开[手势设置](./gestures.md)，关闭「全局」这一行的开关。给资源管理器（`explorer.exe`）添加手势并启用，只保留这一行开启。如果只是想让 Photoshop 保留右键拖动，也可以保留全局手势，单独关闭 Photoshop 这一行。 [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## 怎样把 Ctrl+数字 留给当前应用？ {#number-shortcuts}

切到需要使用这组按键的应用，打开[命令面板](./palette.md)，关闭**在此应用中按数字切换标签**。这样其他应用仍可用数字快捷键切换 WindowTabs 标签。 [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## 其他问题

[快捷键没有响应](./shortcuts.md#troubleshooting) · [恢复工作区后缺少窗口](./workspace.md)

## 问题仍未解决？

打开**设置 → 支持**，在**故障排查报告**中点击**复制 JSON 报告**。在[项目问题页](https://github.com/leafOfTree/WindowTabs/issues)附上报告，并说明做了哪些操作、原本希望看到什么、实际发生了什么。
