# تشغيل الأوامر من PowerShell

افتح PowerShell في المجلد الذي يحتوي على `WindowTabs.exe`. استخدم الأمر التالي لعرض قائمة الأوامر ومعرّفاتها.

```powershell
.\WindowTabs.exe --commands
```

أثناء تشغيل WindowTabs يمكنك تنفيذ أمر بمعرّفه. ينقلك المثال التالي إلى التبويب التالي. يؤثر الأمر في النافذة الأمامية، وهي نافذة الطرفية إذا نفّذته منها. استخدم اختصارًا أو أداة مفاتيح تشغيل سريع لتنفيذه عندما تكون النافذة المطلوبة في المقدمة.

```powershell
.\WindowTabs.exe --command next-tab
```

## استعادة مساحة عمل أو تشغيل تطبيقات معًا

استبدل `Project A` باسم مساحة عمل محفوظة. يشغّل السطر الثاني البرنامجين ويجمع النوافذ التي يفتحانها. يعمل الخياران حتى إن لم يكن WindowTabs قيد التشغيل.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[مرجع الأوامر](./commands.md)
