<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/it.json"
const labels = ["Cerca comandi", "Nessun comando trovato.", "Copia ID del comando", "Copiato", "Schede", "Gruppi", "Vista divisa", "Aree di lavoro", "Impostazioni", "Applicazione"]
</script>

# Elenco dei comandi

Cerca per nome, parola chiave o ID. Fai clic su un ID per copiarlo. Per vedere i comandi della versione installata, esegui:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
