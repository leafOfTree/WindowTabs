<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ru.json"
const labels = ["Поиск команд", "Подходящих команд нет.", "Скопировать идентификатор команды", "Скопировано", "Вкладки", "Группы", "Разделённый вид", "Рабочие пространства", "Настройки", "Приложение"]
</script>

# Справочник команд

Ищите по названию, ключевому слову или идентификатору. Щёлкните идентификатор, чтобы скопировать его. Чтобы вывести команды установленной версии, выполните:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
