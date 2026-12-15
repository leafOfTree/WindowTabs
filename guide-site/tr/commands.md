<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/tr.json"
const labels = ["Komut ara", "Eşleşen komut bulunamadı.", "Komut kimliğini kopyala", "Kopyalandı", "Sekmeler", "Gruplar", "Bölünmüş görünüm", "Çalışma alanları", "Ayarlar", "Uygulama"]
</script>

# Komut listesi

Ada, anahtar sözcüğe veya komut kimliğine göre arayın. Bir kimliği kopyalamak için üzerine tıklayın. Kurulu sürümünüzdeki komutları listelemek için şunu çalıştırın:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
