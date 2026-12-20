---
description: Unduh WindowTabs, jalankan untuk pertama kali, dan periksa pembaruan.
---

# Memasang dan memperbarui WindowTabs

## Unduh dan jalankan {#install}

[Unduh versi stabil terbaru WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe), pindahkan ke folder tempat Anda ingin menyimpannya, lalu klik dua kali. Ikon WindowTabs akan muncul di area notifikasi pada bilah tugas. Jika belum terlihat, buka daftar ikon tersembunyi.

<GuideDiagram kind="tray" caption="Cari ikon bergambar dua tab yang bertumpuk di antara ikon tersembunyi." />

## Jalankan saat masuk ke Windows {#startup}

Klik kanan ikon WindowTabs dan buka **Pengaturan… → Umum**. Aktifkan **Mulai bersama Windows** agar aplikasi berjalan saat Anda masuk.

## Perbarui versi {#update}

Klik nomor versi di bagian bawah jendela pengaturan, lalu pilih **Periksa sekarang**. Jika tombol **Unduh dan perbarui** muncul, klik tombol itu untuk memasang pembaruan. WindowTabs akan dimulai ulang. Anda juga bisa memperbaruinya secara manual.

Unduh berkas program yang baru. Dari menu ikon, pilih **Keluar dari WindowTabs**. Ganti `WindowTabs.exe` lama dengan berkas baru, lalu klik dua kali untuk menjalankannya. Pengaturan Anda tetap tersimpan.

## Hapus WindowTabs {#remove}

Nonaktifkan **Mulai bersama Windows** jika masih aktif. Klik kanan ikon di area notifikasi, pilih **Keluar dari WindowTabs**, lalu hapus `WindowTabs.exe`.

Untuk menghapus pengaturan juga, periksa lokasi berkas di **Pengaturan → Dukungan** sebelum keluar. Lokasi biasanya adalah `%AppData%\WindowTabs\WindowTabsSettings.json`. Dalam mode portabel, berkas pengaturan berada di folder yang sama dengan berkas program. Setelah keluar, hapus berkas pengaturan. Jika ada `WindowTabsSettings.json.bak` atau `WindowTabsSettings.txt` di folder tersebut, pindahkan ke folder lain agar WindowTabs tidak memuat kembali pengaturan lama saat dijalankan lagi.

## Langkah berikutnya {#next}

<div class="guide-next">
<a href="./"><strong>Buat grup tab pertama Anda</strong><span>Gabungkan Notepad dan File Explorer dalam satu bilah tab.</span></a>
</div>
