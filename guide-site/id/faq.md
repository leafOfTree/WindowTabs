# Pertanyaan umum

## Mengapa bilah tab tidak terlihat?

Arahkan penunjuk ke tepi tempat bilah biasanya muncul untuk memeriksa apakah bilah [tersembunyi secara otomatis](./appearance.md#troubleshooting). Jika tetap tidak muncul, pastikan [tab diaktifkan untuk aplikasi tersebut](./app-tabs.md). Coba pada jendela biasa. Kotak dialog tidak memiliki tab.

## Mengapa tidak terjadi apa-apa saat saya melepas tombol tetikus?

Untuk mengelompokkan jendela, seret **tab WindowTabs di atas jendela** ke bilah tab jendela lain. Untuk [membagi tampilan](./split.md#drag), tahan tab tepat di dalam tepi jendela sampai pratinjau mengembang, lalu lepaskan. Jika yang Anda seret adalah berkas, periksa izin aplikasi. Windows mencegah berkas diseret dari aplikasi dengan izin biasa ke aplikasi yang berjalan sebagai administrator.

## Mengapa satu grup masih memiliki beberapa tombol di bilah tugas? {#taskbar-buttons}

Periksa apakah opsi [menggabungkan ikon](./taskbar.md) aktif. Jika sudah, pastikan WindowTabs dan aplikasi dalam grup berjalan dengan izin yang sama. Misalnya, jika hanya WindowTabs yang dijalankan sebagai administrator, tutup dan jalankan kembali dengan izin biasa. [Laporan GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Bagaimana cara memakai gestur hanya di File Explorer? {#explorer-gestures}

Di [pengaturan gestur](./gestures.md), matikan **Di mana saja**. Tambahkan gestur ke File Explorer (`explorer.exe`) dan biarkan hanya aplikasi itu yang aktif. Jika Anda hanya perlu menyeret dengan tombol kanan di Photoshop, biarkan **Di mana saja** aktif dan nonaktifkan entri Photoshop saja. [Laporan GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Bagaimana agar Ctrl+angka tetap digunakan oleh aplikasi saya? {#number-shortcuts}

Aktifkan jendela aplikasi itu, buka [palet perintah](./palette.md), lalu nonaktifkan **Beralih tab berdasarkan nomor di aplikasi ini**. Pintasan angka tetap tersedia di aplikasi lain. [Laporan GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Pertanyaan lain

[Pintasan tidak merespons](./shortcuts.md#troubleshooting) · [Ada jendela yang hilang setelah ruang kerja dipulihkan](./workspace.md)

## Bagaimana cara melaporkan masalah?

Buka **Pengaturan → Dukungan**. Di bagian **Laporan pemecahan masalah**, pilih **Salin laporan dalam format JSON**. Lampirkan laporan itu pada [laporan masalah di GitHub](https://github.com/leafOfTree/WindowTabs/issues). Jelaskan langkah yang Anda lakukan, hasil yang diharapkan, dan yang sebenarnya terjadi.
