<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ar.json"
const labels = ["البحث في الأوامر", "لا توجد أوامر مطابقة.", "نسخ معرّف الأمر", "تم النسخ", "التبويبات", "المجموعات", "العرض المقسّم", "مساحات العمل", "الإعدادات", "التطبيق"]
</script>

# مرجع الأوامر

ابحث بالاسم أو بكلمة مفتاحية أو بمعرّف الأمر. انقر على المعرّف لنسخه. لعرض أوامر النسخة المثبّتة لديك شغّل الأمر التالي.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
