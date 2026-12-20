---
description: 在 PowerShell 中列出命令、依 ID 執行命令或還原工作區。
---

# 在 PowerShell 中執行命令

在 `WindowTabs.exe` 所在的資料夾開啟 PowerShell。執行下列命令，列出可用的命令及其 ID。

```powershell
.\WindowTabs.exe --commands
```

在 `--command` 後面指定命令 ID，即可執行對應的操作。下例會切換到目前群組的下一個分頁。

```powershell
.\WindowTabs.exe --command next-tab
```

視窗操作會套用到前景視窗。直接在終端機執行這個範例，操作的就是終端機視窗。若要切換其他視窗的分頁，請先讓該視窗位於前景，再透過捷徑或快速鍵工具執行命令。

## 還原工作區或同時啟動多個應用程式

使用 `--workspaces` 可列出已儲存的工作區名稱。若要還原工作區，請將第一個範例中的 `Project A` 換成清單中的名稱。第二個範例會啟動記事本和檔案總管，並將開啟的視窗併入同一個群組。請依需要執行其中一個範例。若 WindowTabs 尚未執行，兩個範例都會自動啟動它。

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[命令速查](./commands.md)
