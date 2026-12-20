---
description: Busca comandos de WindowTabs, consulta su función y copia sus identificadores.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/es.json"
const labels = ["Buscar comandos", "No se encontraron comandos.", "Copiar ID del comando", "Copiado", "Pestañas", "Grupos", "Vista dividida", "Espacios de trabajo", "Configuración", "Aplicación"]
</script>

# Consulta de comandos

Busca por nombre, palabra clave o ID de comando. Haz clic en un ID para copiarlo. Ejecuta el siguiente comando en PowerShell para ver qué comandos admite tu versión.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
