<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/hi.json"
const labels = ["कमांड खोजें", "कोई मिलती-जुलती कमांड नहीं मिली।", "कमांड आईडी कॉपी करें", "कॉपी हो गया", "टैब", "समूह", "विभाजित दृश्य", "कार्यस्थान", "सेटिंग्स", "ऐप"]
</script>

# कमांड सूची

नाम, खोज शब्द या कमांड आईडी से खोजें। आईडी कॉपी करने के लिए उस पर क्लिक करें। अपनी इंस्टॉल की हुई रिलीज़ में उपलब्ध कमांड देखने के लिए चलाएँ:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
