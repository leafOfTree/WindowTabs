---
description: 尋找 WindowTabs 命令、查看用途並複製命令 ID。
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/zh-Hant.json"
const labels = ["搜尋命令", "沒有找到符合的命令。", "複製命令 ID", "已複製", "分頁", "群組", "分割檢視", "工作區", "設定", "應用程式"]
</script>

# 命令速查

依名稱、關鍵字或命令 ID 搜尋。按一下 ID 即可複製。在 PowerShell 執行下列命令，即可查看目前版本支援的命令。

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
