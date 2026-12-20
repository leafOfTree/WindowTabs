---
description: WindowTabs komutlarını arayın, açıklamalarını okuyun ve kimliklerini kopyalayın.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/tr.json"
const labels = ["Komut ara", "Eşleşen komut bulunamadı.", "Komut kimliğini kopyala", "Kopyalandı", "Sekmeler", "Gruplar", "Bölünmüş görünüm", "Çalışma alanları", "Ayarlar", "Uygulama"]
</script>

# Komut listesi

Ada, anahtar sözcüğe veya komut kimliğine göre arayın. Kimliği kopyalamak için üzerine tıklayın. Kullandığınız sürümün desteklediği komutları görmek için aşağıdaki komutu PowerShell’de çalıştırın.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
