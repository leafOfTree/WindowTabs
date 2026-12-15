# 从命令行运行操作

在存放 `WindowTabs.exe` 的文件夹打开 PowerShell。用下面的命令查看可用操作及其 ID。

```powershell
.\WindowTabs.exe --commands
```

WindowTabs 运行时，可以用 ID 执行命令。下例切换到下一个标签。命令作用于前台窗口；从终端执行时，前台窗口就是终端。要操作其他窗口，可以把命令放进快捷方式或热键工具。

```powershell
.\WindowTabs.exe --command next-tab
```

## 恢复工作区或启动一组程序

把 `Project A` 换成已保存的工作区名称。第二行会启动指定程序，并把它们打开的窗口归到一组。这两种用法都可以在 WindowTabs 尚未运行时使用。

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[命令速查](./commands.md)
