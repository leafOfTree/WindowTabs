<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/id.json"
const labels = ["Cari perintah", "Tidak ada perintah yang cocok.", "Salin ID perintah", "Disalin", "Tab", "Grup", "Tampilan terbagi", "Ruang kerja", "Pengaturan", "Aplikasi"]
</script>

# Daftar perintah

Cari berdasarkan nama, kata kunci, atau ID perintah. Klik ID untuk menyalinnya. Untuk melihat perintah yang tersedia pada versi Anda, jalankan:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
