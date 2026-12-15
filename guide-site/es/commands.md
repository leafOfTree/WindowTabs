<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/es.json"
const labels = ["Buscar comandos", "No se encontraron comandos.", "Copiar ID del comando", "Copiado", "Pestañas", "Grupos", "Vista dividida", "Espacios de trabajo", "Configuración", "Aplicación"]
</script>

# Consulta de comandos

Busca por nombre, palabra clave o identificador. Haz clic en un identificador para copiarlo. Para ver qué comandos incluye tu versión, ejecuta lo siguiente.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
