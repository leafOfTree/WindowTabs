---
description: Atasi masalah bilah tab yang hilang, seret dan lepas, tombol bilah tugas, gestur, dan pintasan.
---

# Pertanyaan umum

## Mengapa bilah tab tidak terlihat?

Arahkan penunjuk ke tepi tempat bilah biasanya muncul untuk memeriksa apakah bilah [tersembunyi secara otomatis](./appearance.md#troubleshooting). Jika tetap tidak muncul, pastikan [tab diaktifkan untuk aplikasi tersebut](./app-tabs.md). Coba pada jendela biasa. Kotak dialog tidak memiliki tab.

## Mengapa tidak terjadi apa-apa saat saya melepas tombol mouse?

Untuk mengelompokkan jendela, seret **tab WindowTabs** ke bilah tab jendela lain. Untuk [membagi tampilan](./split.md#drag), seret tab ke sisi dalam tepi jendela lain. Tahan di sana sampai pratinjau membesar, lalu lepaskan. Jika berkas tidak bisa dilepas, periksa izin kedua aplikasi. Windows dapat memblokir seret dan lepas dari aplikasi dengan izin biasa ke aplikasi yang dijalankan sebagai administrator.

## Mengapa satu grup masih memiliki beberapa tombol di bilah tugas? {#taskbar-buttons}

Periksa apakah opsi [penggabungan ikon bilah tugas](./taskbar.md) aktif. Jika sudah, pastikan WindowTabs dan aplikasi dalam grup berjalan dengan izin yang sama. Misalnya, jika hanya WindowTabs yang dijalankan sebagai administrator, tutup dan jalankan kembali dengan izin biasa. [Laporan GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Bagaimana cara memakai gestur hanya di File Explorer? {#explorer-gestures}

Biarkan **Gunakan gestur** aktif. Di [pengaturan gestur](./gestures.md), matikan **Di mana saja**. Tambahkan gestur ke File Explorer (`explorer.exe`) dan biarkan hanya aplikasi itu yang aktif. Jika Anda hanya perlu menyeret dengan tombol kanan di Photoshop, biarkan **Di mana saja** aktif dan nonaktifkan entri Photoshop saja. [Laporan GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Bagaimana agar Ctrl+angka tetap digunakan oleh aplikasi saya? {#number-shortcuts}

Aktifkan jendela aplikasi itu, buka [palet perintah](./palette.md), lalu nonaktifkan **Beralih tab berdasarkan nomor di aplikasi ini**. Pintasan angka tetap tersedia di aplikasi lain. [Laporan GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Pertanyaan lain

[Pintasan tidak merespons](./shortcuts.md#troubleshooting) · [Ada jendela yang hilang setelah ruang kerja dipulihkan](./workspace.md#missing)

## Bagaimana cara melaporkan masalah?

Buka **Pengaturan → Dukungan**, perluas **Laporan diagnostik**, lalu pilih **Salin laporan dalam format JSON**. Tempel laporan di editor teks dan periksa isinya sebelum dibagikan. Saat [melaporkan masalah di GitHub](https://github.com/leafOfTree/WindowTabs/issues), sertakan bagian laporan yang relevan, langkah untuk memunculkan kembali masalah, hasil yang diharapkan, dan hasil yang sebenarnya.
