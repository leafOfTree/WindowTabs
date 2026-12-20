---
description: Pesquise comandos do WindowTabs, consulte as descrições e copie os IDs.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/pt-BR.json"
const labels = ["Buscar comandos", "Nenhum comando encontrado.", "Copiar ID do comando", "Copiado", "Abas", "Grupos", "Exibição dividida", "Espaços de trabalho", "Configurações", "Aplicativo"]
</script>

# Referência de comandos

Pesquise por nome, palavra-chave ou ID do comando. Clique no ID para copiá-lo. Para ver os comandos disponíveis na sua versão, execute a linha abaixo no PowerShell.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
