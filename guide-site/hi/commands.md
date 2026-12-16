---
description: WindowTabs की कमांड खोजें, उनका काम समझें और उनकी आईडी कॉपी करें।
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/hi.json"
const labels = ["कमांड खोजें", "कोई कमांड नहीं मिली।", "कमांड आईडी कॉपी करें", "कॉपी हो गया", "टैब", "समूह", "विभाजित दृश्य", "कार्यस्थान", "सेटिंग्स", "ऐप"]
</script>

# कमांड सूची

नाम, कीवर्ड या कमांड आईडी से खोजें। आईडी कॉपी करने के लिए उस पर क्लिक करें। आपके वर्शन में कौन-कौन सी कमांड उपलब्ध हैं, यह देखने के लिए PowerShell में नीचे दी गई कमांड चलाएँ।

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
