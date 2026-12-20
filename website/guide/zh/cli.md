---
description: 在 PowerShell 中列出命令、按 ID 执行命令或恢复工作区。
---

# 在 PowerShell 中运行命令

在 `WindowTabs.exe` 所在的文件夹打开 PowerShell。运行以下命令，列出可用命令及其 ID。

```powershell
.\WindowTabs.exe --commands
```

把命令 ID 放在 `--command` 后面即可执行相应操作。下面的命令会切换到当前分组中的下一个标签。

```powershell
.\WindowTabs.exe --command next-tab
```

操作窗口的命令会针对当前的前台窗口执行。直接在终端里运行这个例子，操作的就是终端窗口。要切换其他窗口的标签，请先让那个窗口位于前台，再通过快捷方式或热键工具运行这条命令。

## 恢复工作区或同时启动多个应用

用 `--workspaces` 可以列出已保存的工作区名称。要恢复工作区，把第一个例子中的 `Project A` 换成列表中的名称。第二个例子会启动记事本和文件资源管理器，并把它们打开的窗口归为一组。按需运行其中一条即可。如果 WindowTabs 尚未运行，这两条命令都能启动它。

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[命令速查](./commands.md)
