---
description: 排查标签栏消失、拖放无效、任务栏按钮重复以及手势和快捷键冲突等问题。
---

# 常见问题

## 为什么窗口上没有标签？

先把鼠标移到标签栏通常所在的窗口边缘，看看标签栏是否[自动隐藏](./appearance.md#troubleshooting)了。如果标签栏仍未出现，请打开[应用规则](./app-tabs.md)，检查这个应用是否启用了标签。请用普通窗口测试。对话框不会显示标签。

## 为什么拖放后没有反应？

要合并窗口，把一个 **WindowTabs 标签**拖到另一个窗口的标签栏上再松开。要[分屏](./split.md#drag)，请拖到另一个窗口边缘的内侧，保持不动，等预览展开再松开。如果拖放的是文件，请检查两个应用的运行权限。Windows 可能会阻止从普通权限的应用向以管理员身份运行的应用拖放文件。

## 窗口已经归组，为什么任务栏还是有多个按钮？ {#taskbar-buttons}

先检查当前分组是否启用了[合并任务栏图标](./taskbar.md)。如果已经启用，请检查 WindowTabs 和组内应用的运行权限。例如，如果只有 WindowTabs 以管理员身份运行，请退出 WindowTabs，改用普通权限启动后重试。 [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## 怎么只在文件资源管理器里使用手势，让其他应用保留右键拖动？ {#explorer-gestures}

打开[手势设置](./gestures.md)，保持“**使用手势**”开启，关闭“**全局**”。为文件资源管理器（`explorer.exe`）添加手势，并且只开启这一行的开关。如果只是想让 Photoshop 保留右键拖动，也可以保留全局手势，单独关闭 Photoshop 这一行。 [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## 怎样让当前应用继续使用 Ctrl + 数字键？ {#number-shortcuts}

切到需要使用这组按键的应用，打开[命令面板](./palette.md)，关闭“**在此应用中按数字切换标签**”。这样其他应用仍可用数字快捷键切换 WindowTabs 标签。 [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## 其他问题

[快捷键没有响应](./shortcuts.md#troubleshooting) · [恢复工作区后缺少窗口](./workspace.md#missing)

## 问题仍未解决？

打开“**设置 → 支持**”，展开“**故障排查报告**”，点击“**复制 JSON 报告**”。把报告粘贴到文本编辑器里，分享前先检查内容。在 [GitHub 上反馈问题](https://github.com/leafOfTree/WindowTabs/issues)时，请附上相关的报告内容，并写清楚操作步骤、预期结果和实际结果。
