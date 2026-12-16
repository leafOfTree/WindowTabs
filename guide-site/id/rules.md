---
description: Gunakan aturan untuk menyatukan jendela dari beberapa aplikasi.
---

# Mengelompokkan jendela dari beberapa aplikasi dengan aturan

1. Buka **Pengaturan → Aturan aplikasi → Grup lintas aplikasi** dan klik **Tambah grup**. Gunakan tombol **+** di baris grup untuk menambahkan aplikasi.
2. Saat aplikasi ditambahkan, **Semua jendela** dipilih secara otomatis. Klik nama aplikasi dalam grup untuk membatasi jendela yang disertakan. Perubahan langsung berlaku dan dapat memindahkan jendela yang sudah terbuka. Grup yang Anda buat sendiri tetap utuh.

<GuideScreenshot kind="cross" caption="Di antarmuka berbahasa Inggris, mengeklik notepad.exe membuka daftar syarat. Opsi yang dipilih saat ini adalah All windows (Semua jendela)." />

Misalnya, untuk mengelompokkan jendela satu proyek, pilih **Judul jendela…**, lalu **Mengandung** dan masukkan `Atlas`. Tetapkan syarat untuk tiap aplikasi yang ingin Anda filter. Masukkan satu nilai per baris. Pencocokan tidak membedakan huruf besar dan kecil. Cukup satu baris yang cocok.

<GuideDiagram kind="rule" caption="Kedua jendela yang judulnya mengandung Atlas masuk ke grup yang sama. Jendela Notes tetap di luar grup." />

**Judul tab…** menggunakan judul yang tampil pada tab, termasuk nama yang Anda berikan. **Kelas jendela…** berguna jika judul jendela sering berubah. **Baris perintah…** hanya memeriksa argumen saat aplikasi dijalankan, tanpa menyertakan jalur program.

WindowTabs menerapkan syarat pertama yang cocok untuk aplikasi itu. Jika tidak ada yang cocok, WindowTabs memeriksa aturan **Semua jendela**, lalu [pengelompokan otomatis](./auto-group.md).

## Jendela masuk ke grup yang salah {#troubleshooting}

- Jika jendela berasal dari aplikasi yang sama, periksa **Kelompokkan jendela secara otomatis** pada menu tab.
- Jika jendela berasal dari beberapa aplikasi, periksa aturan di **Grup lintas aplikasi** dan daftar **Grup yang dibuat secara manual** di bawahnya. Pilih **Pisahkan grup** untuk menghapus catatan grup manual dan memisahkan jendelanya tanpa menutupnya.
- Setelah mengubah aturan, buka jendela baru untuk mengujinya. Untuk memisahkan jendela yang sudah tergabung, seret tabnya keluar dari bilah.

## Langkah berikutnya {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Menyimpan dan memulihkan ruang kerja</strong><span>Pulihkan grup dan posisi jendela yang telah Anda simpan.</span></a>
<a href="./edit.html"><strong>Mengedit grup</strong><span>Pindahkan jendela antargrup dan simpan susunannya.</span></a>
</div>
