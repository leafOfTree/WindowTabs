# Jalankan perintah dari PowerShell

Buka PowerShell di folder yang berisi `WindowTabs.exe`. Untuk melihat daftar perintah dan ID-nya, jalankan:

```powershell
.\WindowTabs.exe --commands
```

Saat WindowTabs berjalan, gunakan ID perintah untuk menjalankan tindakan. Contoh ini beralih ke tab berikutnya:

```powershell
.\WindowTabs.exe --command next-tab
```

Perintah berlaku pada jendela paling depan. Jika dijalankan dari terminal, jendela tersebut adalah terminal itu sendiri. Gunakan pintasan atau alat pengelola tombol pintasan agar perintah berjalan saat jendela lain aktif.

## Pulihkan ruang kerja atau jalankan aplikasi bersama

Ganti `Project A` dengan nama ruang kerja yang sudah disimpan. Contoh kedua menjalankan kedua program dan mengelompokkan jendela yang mereka buka. Kedua opsi ini juga menjalankan WindowTabs jika belum aktif.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Daftar perintah](./commands.md)
