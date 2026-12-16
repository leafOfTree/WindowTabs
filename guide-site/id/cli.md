---
description: Lihat daftar perintah, jalankan perintah berdasarkan ID, atau pulihkan ruang kerja dari PowerShell.
---

# Menjalankan perintah dari PowerShell

Buka PowerShell di folder yang berisi `WindowTabs.exe`. Perintah berikut menampilkan daftar perintah yang tersedia beserta ID masing-masing.

```powershell
.\WindowTabs.exe --commands
```

Masukkan ID perintah setelah `--command` untuk menjalankannya. Contoh ini beralih ke tab berikutnya dalam grup yang aktif.

```powershell
.\WindowTabs.exe --command next-tab
```

Perintah untuk mengontrol jendela berlaku pada jendela paling depan. Jika Anda menjalankan contoh ini di terminal, perintah akan berlaku pada jendela terminal itu sendiri. Untuk berpindah tab di jendela lain, aktifkan jendela tersebut lalu jalankan perintah melalui pintasan atau aplikasi pengelola pintasan keyboard.

## Pulihkan ruang kerja atau jalankan beberapa aplikasi sekaligus

Gunakan `--workspaces` untuk melihat nama ruang kerja yang tersimpan. Pada contoh pertama, ganti `Project A` dengan nama ruang kerja yang ingin dipulihkan. Contoh kedua menjalankan Notepad dan File Explorer, lalu mengelompokkan jendela kedua aplikasi tersebut. Jalankan contoh yang Anda perlukan. Keduanya akan menjalankan WindowTabs jika belum aktif.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Daftar perintah](./commands.md)
