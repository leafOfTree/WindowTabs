---
description: 查找 WindowTabs 命令，查看用途并复制命令 ID。
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/zh.json"
const labels = ["搜索命令", "没有找到匹配的命令。", "复制命令 ID", "已复制", "标签", "分组", "组内分屏", "工作区", "设置", "应用"]
</script>

# 命令速查

按名称、关键词或命令 ID 搜索。点击 ID 即可复制。在 PowerShell 中运行以下命令，可查看当前版本支持的命令。

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
