<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/de.json"
const labels = ["Befehle suchen", "Keine passenden Befehle gefunden.", "Befehls-ID kopieren", "Kopiert", "Tabs", "Gruppen", "Geteilte Ansicht", "Arbeitsbereiche", "Einstellungen", "Anwendung"]
</script>

# Befehlsübersicht

Suche nach Name, Stichwort oder Befehls-ID. Klicke auf eine ID, um sie zu kopieren. Dieser Aufruf zeigt die Befehle deiner installierten Version:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
