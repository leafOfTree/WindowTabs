# 從命令列執行操作

在存放 `WindowTabs.exe` 的資料夾開啟 PowerShell。用下面的命令檢視可用操作及其 ID。

```powershell
.\WindowTabs.exe --commands
```

WindowTabs 執行時，可以用 ID 執行命令。下例切換到下一個分頁。命令作用於前臺視窗；從終端執行時，前臺視窗就是終端。要操作其他視窗，可以把命令放進快捷方式或熱鍵工具。

```powershell
.\WindowTabs.exe --command next-tab
```

## 恢復工作區或啟動一組程式

把 `Project A` 換成已儲存的工作區名稱。第二行會啟動指定程式，並把它們開啟的視窗歸到一組。這兩種用法都可以在 WindowTabs 尚未執行時使用。

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[命令速查](./commands.md)
