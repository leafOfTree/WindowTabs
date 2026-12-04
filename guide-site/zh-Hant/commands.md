<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/zh-Hant.json"
const labels = ["搜尋命令", "沒有找到符合的命令。", "複製命令 ID", "已複製", "分頁", "分組", "分割畫面", "工作區", "設定", "應用程式"]
</script>

# 命令速查

按名稱、關鍵字或命令 ID 搜尋。按一下 ID 即可複製。查詢已安裝版本的命令，請執行

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
