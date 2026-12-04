<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/pt-BR.json"
const labels = ["Buscar comandos", "Nenhum comando encontrado.", "Copiar ID do comando", "Copiado", "Abas", "Grupos", "Exibição dividida", "Espaços de trabalho", "Configurações", "Aplicativo"]
</script>

# Referência de comandos

Busque por nome, palavra-chave ou ID. Clique no ID de um comando para copiá-lo. Para listar os comandos da versão instalada, execute:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
