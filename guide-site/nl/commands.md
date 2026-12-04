<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/nl.json"
const labels = ["Opdrachten zoeken", "Geen opdrachten gevonden.", "Opdracht-ID kopiëren", "Gekopieerd", "Tabbladen", "Groepen", "Gesplitste weergave", "Werkruimten", "Instellingen", "Toepassing"]
</script>

# Opdrachtenoverzicht

Zoek op naam, trefwoord of opdracht-ID. Klik op een ID om die te kopiëren. Met deze opdracht zie je welke opdrachten in jouw versie beschikbaar zijn:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
