<script setup>
import CommandReference from "./.vitepress/theme/CommandReference.vue"
import rows from "./.vitepress/commands/en.json"
const labels = ["Search commands", "No matching commands.", "Copy command ID", "Copied", "Tabs", "Groups", "Split view", "Workspaces", "Settings", "Application"]
</script>

# Command reference

Search by name, keyword or command ID. Select an ID to copy it. To list commands in your installed version, run

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
