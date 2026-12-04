<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/uk.json"
const labels = ["Пошук команд", "Відповідних команд не знайдено.", "Скопіювати ідентифікатор команди", "Скопійовано", "Вкладки", "Групи", "Розділений вигляд", "Робочі простори", "Налаштування", "Програма"]
</script>

# Довідник команд

Шукайте за назвою, ключовим словом або ідентифікатором. Клацніть ідентифікатор, щоб скопіювати його. Щоб переглянути команди встановленої версії, виконайте:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
