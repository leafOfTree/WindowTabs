---
description: Suche nach WindowTabs-Befehlen, lies ihre Beschreibungen und kopiere die Befehls-IDs.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/de.json"
const labels = ["Befehle suchen", "Keine passenden Befehle gefunden.", "Befehls-ID kopieren", "Kopiert", "Tabs", "Gruppen", "Geteilte Ansicht", "Arbeitsbereiche", "Einstellungen", "Anwendung"]
</script>

# Befehlsübersicht

Suche nach Name, Stichwort oder Befehls-ID. Klicke auf eine ID, um sie zu kopieren. Mit dem folgenden PowerShell-Befehl siehst du, welche Befehle deine Version unterstützt.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
