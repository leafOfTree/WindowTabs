---
description: Search WindowTabs commands by name or description and copy their IDs for use in PowerShell.
---

<script setup>
import CommandReference from "./.vitepress/theme/CommandReference.vue"
import rows from "./.vitepress/commands/en.json"
const labels = ["Search commands", "No matching commands.", "Copy command ID", "Copied", "Tabs", "Groups", "Split view", "Workspaces", "Settings", "Application"]
</script>

# Command reference

Search by name, keyword, or command ID. Click an ID to copy it. Run the following command to see which commands your version of WindowTabs supports.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
