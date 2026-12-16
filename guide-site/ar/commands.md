---
description: ابحث عن أوامر WindowTabs وتعرّف على وظيفة كل أمر وانسخ معرّفه.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ar.json"
const labels = ["البحث في الأوامر", "لا توجد أوامر مطابقة.", "نسخ معرّف الأمر", "تم النسخ", "علامات التبويب", "المجموعات", "العرض المقسّم", "مساحات العمل", "الإعدادات", "التطبيق"]
</script>

# مرجع الأوامر

ابحث بالاسم أو بالكلمة المفتاحية أو بمعرّف الأمر. انقر على المعرّف لنسخه. لمعرفة الأوامر المتاحة في إصدارك، نفّذ الأمر الآتي في PowerShell.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
