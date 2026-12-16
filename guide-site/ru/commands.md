---
description: Найдите команду WindowTabs, прочитайте её описание и скопируйте идентификатор.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ru.json"
const labels = ["Поиск команд", "Подходящих команд нет.", "Скопировать идентификатор команды", "Скопировано", "Вкладки", "Группы", "Разделённый вид", "Рабочие пространства", "Настройки", "Приложение"]
</script>

# Справочник команд

Ищите по названию, ключевому слову или идентификатору команды. Нажмите на идентификатор, чтобы скопировать его. Следующая команда PowerShell покажет, какие команды доступны в вашей версии.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
