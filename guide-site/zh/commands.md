<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/zh.json"
const labels = ["搜索命令", "没有找到匹配的命令。", "复制命令 ID", "已复制", "标签", "分组", "分屏", "工作区", "设置", "应用"]
</script>

# 命令速查

按名称、关键词或命令 ID 搜索。点击 ID 即可复制。查询已安装版本的命令，请运行

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
