---
description: Recherchez les commandes de WindowTabs, consultez leur description et copiez leur identifiant.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/fr.json"
const labels = ["Rechercher une commande", "Aucune commande trouvée.", "Copier l’identifiant de la commande", "Copié", "Onglets", "Groupes", "Vue fractionnée", "Espaces de travail", "Paramètres", "Application"]
</script>

# Répertoire des commandes

Recherchez une commande par nom, mot-clé ou identifiant. Cliquez sur son identifiant pour le copier. Pour voir les commandes disponibles dans votre version, exécutez la ligne suivante dans PowerShell.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
