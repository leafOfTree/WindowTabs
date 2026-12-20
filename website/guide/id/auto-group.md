---
description: Kelompokkan jendela baru File Explorer secara otomatis dan kenali aturan yang lebih diutamakan.
---

# Mengelompokkan jendela satu aplikasi secara otomatis

1. Buka File Explorer. Di **Pengaturan → Aturan aplikasi**, centang **Pengelompokan otomatis** pada baris `explorer.exe`. Opsi **Tab** ikut dicentang. Jika hanya **Tab** yang aktif, jendela tetap terpisah kecuali ada aturan yang mengelompokkannya.
2. Buka jendela File Explorer kedua di desktop virtual yang sama. Menambah tab di dalam File Explorer tidak memicu pengelompokan. Anda juga bisa mengaktifkan atau menonaktifkan fitur ini dengan mengeklik kanan tab WindowTabs lalu memilih **Kelompokkan jendela secara otomatis**.

<GuideScreenshot kind="auto" caption="Pada tampilan berbahasa Inggris, Tabs (Tab) dan Auto-group (Pengelompokan otomatis) dicentang untuk File Explorer. Untuk Notepad, hanya Tabs yang dicentang." />

<ProductDemo kind="auto-group" label="Jendela File Explorer bergabung dalam satu grup. Animasi penggabungan ditambahkan saat penyuntingan agar perpindahannya mudah diikuti." />

## Ke grup mana jendela akan masuk? {#priority}

1. Saat dimulai ulang, WindowTabs terlebih dahulu mencoba mengembalikan jendela yang masih terbuka ke grup sebelumnya. Untuk jendela baru, [aturan lintas aplikasi](./rules.md) yang cocok lebih diutamakan daripada pengelompokan otomatis.
2. Jika **Pengelompokan otomatis** aktif, jendela baru lainnya masuk ke grup otomatis untuk aplikasi tersebut di desktop virtual yang sama. Jika belum ada grup seperti itu, jendela pertama memulai grup baru. Grup yang Anda buat sendiri tetap terpisah.
3. Jika aturan **Semua jendela** aktif, baris aplikasi tidak dapat diubah. Pilihan Anda tetap tersimpan. Untuk mengubahnya, batasi aturan dengan syarat seperti judul jendela atau nonaktifkan aturan tersebut.

## Langkah berikutnya {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Mengelompokkan jendela dari beberapa aplikasi dengan aturan</strong><span>Gunakan aturan untuk menyatukan jendela dari beberapa aplikasi.</span></a>
<a href="./edit.html"><strong>Mengedit grup</strong><span>Pindahkan jendela antargrup dan simpan susunannya.</span></a>
</div>
