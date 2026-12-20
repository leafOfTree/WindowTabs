---
description: Знайдіть команду WindowTabs, прочитайте її опис і скопіюйте ідентифікатор.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/uk.json"
const labels = ["Пошук команд", "Відповідних команд не знайдено.", "Скопіювати ідентифікатор команди", "Скопійовано", "Вкладки", "Групи", "Розділений вигляд", "Робочі простори", "Налаштування", "Програма"]
</script>

# Довідник команд

Шукайте за назвою, ключовим словом або ідентифікатором команди. Клацніть ідентифікатор, щоб скопіювати його. Щоб переглянути доступні у вашій версії команди, виконайте наведену нижче команду в PowerShell.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
