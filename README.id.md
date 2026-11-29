<p align="center"><img src="docs/icon.png" width="96" alt="Dynamic Island for Windows"></p>

<h1 align="center">Dynamic Island for Windows</h1>

<p align="center">
Pulau notifikasi bergaya <i>Dynamic Island</i> untuk Windows 10 &amp; 11.<br>
Musik, timer, baterai, jaringan, server, situs, suhu, dan notifikasi, semuanya di satu pil kecil di atas layar.
</p>

<p align="center">
<a href="https://github.com/cherrylnh17/Dynamic-Island/releases/latest"><b>⬇ Unduh versi terbaru</b></a>
&nbsp;·&nbsp; <a href="README.md">English</a>
&nbsp;·&nbsp; <a href="CHANGELOG.md">Yang baru</a>
</p>

---

## Pemasangan

1. Unduh **`DynamicIsland.exe`** dari [rilis terbaru](https://github.com/cherrylnh17/Dynamic-Island/releases/latest).
2. Simpan di folder mana saja (misalnya `Documents\DynamicIsland`), lalu klik 2x. **Tidak perlu install apa pun**, .NET sudah ada di dalam exe.
3. Jika muncul **"Windows protected your PC"**, klik **More info → Run anyway**. Ini karena exe belum ditandatangani sertifikat. Tips: klik kanan file yang diunduh → *Properties* → centang **Unblock**, supaya peringatan tidak muncul.

Butuh Windows 10 versi 1809 ke atas atau Windows 11, 64-bit. Pulau muncul di tengah atas layar, ikonnya ada di system tray.

**Pembaruan otomatis.** Sekali sehari aplikasi mengecek GitHub Releases. Jika ada versi baru, pulau memberi tahu; sekali klik, file diunduh, dicek SHA-256-nya, lalu aplikasi dimulai ulang. Bisa dimatikan atau diganti ke versi beta di *Pengaturan → Tentang & pembaruan*.

Masih memakai 1.0.0? Versi itu belum punya fitur pembaruan, jadi unduh 1.1.0 sekali secara manual; versi berikutnya datang otomatis. Jika setelah pembaruan aplikasi tidak mau jalan, versi sebelumnya masih ada di sebelahnya sebagai `DynamicIsland.exe.old`: hapus `DynamicIsland.exe`, lalu ubah nama file `.old` itu kembali menjadi `DynamicIsland.exe`.

## Fitur

| Kelompok | Fitur | Cara tampil |
|---|---|---|
| **Dasar** | Jam dan tanggal | Diam |
| | Baterai & charger (dicabut/dicolok, lemah, penuh) | Sesaat · kritis = **darurat** |
| | Volume, senyap, dan ganti perangkat audio | Sesaat |
| | Kecerahan layar (laptop) | Sesaat |
| | Bluetooth, Wi-Fi/LAN/internet, USB & flashdisk | Sesaat |
| | Caps Lock / Num Lock | Sesaat |
| **Media** | Judul, sampul album, play/pause/next (Spotify, YouTube di browser, Media Player, dll.) | Berlangsung |
| | Visualizer audio (FFT dari output speaker) | Berlangsung |
| **Produktivitas** | Timer, stopwatch, Pomodoro | Berlangsung |
| | Pengingat & agenda 7 hari (sekali, harian, hari kerja, mingguan) | Sesaat |
| | Riwayat clipboard (teks, gambar, file, bisa disematkan) | Panel |
| | File tray: seret file ke pulau, seret keluar lagi | Panel |
| | Peluncur aplikasi, folder, dan URL | Panel |
| **Jaringan & server** | Ping perangkat up/down | **Darurat** |
| | Kecepatan unggah/unduh | Panel |
| | MikroTik: CPU, RAM, uptime, trafik interface, interface down | Panel / **darurat** |
| | Cek situs, LMS, dan masa berlaku SSL | **Darurat** |
| **Sistem** | CPU, RAM, disk, suhu (zona termal) & GPU NVIDIA | Panel · suhu = **darurat** |
| | Indikator mikrofon/kamera sedang dipakai | Berlangsung |
| **Lanjutan** | Notifikasi aplikasi lain (WhatsApp, Teams, Outlook, browser, dll.) | Sesaat |
| **Baru di 1.1** | Pembaruan otomatis dari GitHub | Sesaat |
| | Bahasa Indonesia & Inggris, plus bahasa dari komunitas | — |
| | Tema gelap, terang, atau ikuti Windows; warna aksen | — |

### Prioritas bertingkat

| Tingkat | Contoh | Perilaku |
|---|---|---|
| **Darurat** | Server down, baterai kritis, SSL hampir habis, suhu tinggi | Mengambil alih dengan cahaya berdenyut sampai ditutup. Setelah ditutup tetap ada titik merah kecil selama masalahnya belum selesai |
| **Sesaat** | Charger dicabut, volume, USB, notifikasi | Muncul beberapa detik lalu hilang |
| **Berlangsung** | Musik, timer, mikrofon aktif | Menetap selama masih aktif |
| **Diam** | Jam | Tampil kalau tidak ada apa-apa |

Kalau tingkatnya sama, yang **terbaru** tampil di depan. Peringatan darurat yang berulang digabung ("3 perangkat down").

## Cara pakai

- **Arahkan kursor** ke pulau untuk membuka panel (bisa diganti jadi klik di Pengaturan).
- **Klik** pulau untuk aksi cepat, misalnya membuka flashdisk atau panel musik.
- **Klik kanan** pulau atau **klik dua kali** ikon tray untuk membuka **Pengaturan**.
- **Seret file** ke pulau untuk menyimpannya di *File Tray*. Seret ke tab Aplikasi untuk menambah peluncur.
- Ikon tray juga menyediakan **Jangan ganggu**, **Sembunyikan pulau**, **Periksa pembaruan**, dan **Keluar**.

## Pengaturan

- **Bahasa**: ikuti Windows, Indonesia, atau Inggris (bahasa lain bisa ditambahkan).
- **Tema**: gelap (pulau hitam klasik), terang, atau ikuti Windows; warna latar sendiri, transparansi, dan warna aksen (preset, kode hex, atau warna aksen Windows).
- Nyalakan atau matikan **setiap fitur**. Fitur yang mati tidak berjalan sama sekali.
- **Saat aplikasi layar penuh**: sembunyikan, hanya darurat, atau tetap tampil.
- **Jangan ganggu**: mati, hanya darurat, atau sembunyikan semua.
- Posisi: gaya pulau atau notch, monitor, ukuran, jarak dari atas, geser horizontal.
- **Jalankan otomatis** saat Windows menyala (tanpa hak admin).

Pengaturan disimpan di `%APPDATA%\DynamicIsland\settings.json`, log di `%APPDATA%\DynamicIsland\logs\`, terpisah dari program, jadi tetap aman saat exe diperbarui atau dipindah.

## Menyiapkan MikroTik

Fitur MikroTik memakai **RouterOS API** (port 8728) atau **API-SSL** (port 8729). Sebaiknya buat user khusus yang hanya bisa membaca:

```routeros
/ip service enable api
/ip service set api address=192.168.88.0/24   # batasi ke jaringan admin
/user group add name=monitor policy=read,api
/user add name=island group=monitor password=GANTI_PASSWORD
```

Isi IP, user, password, dan interface (misalnya `ether1` untuk WAN) di **Pengaturan → MikroTik**, lalu klik **Tes koneksi**. Password disimpan terenkripsi dengan Windows DPAPI.

## Menambah bahasa

1. Salin [`src/DynamicIsland/Languages/en.json`](src/DynamicIsland/Languages/en.json) menjadi `xx.json` (kode bahasa, misalnya `jv.json`).
2. Ubah bagian `language` (code, name, culture) dan terjemahkan **nilai** di sebelah kanan. Jangan ubah `{0}`, `{1}`.
3. Uji tanpa build: letakkan file di `%APPDATA%\DynamicIsland\languages\`, lalu pilih di Pengaturan → Umum.
4. Kirim pull request. Lihat [CONTRIBUTING.md](CONTRIBUTING.md).

## Build dari source

Butuh [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\build.ps1          # uji logika + satu file exe di artifacts\single\
.\build.ps1 -Run     # build lalu jalankan
```

### Merilis versi baru (pengelola)

```bash
git tag v1.2.0
git push origin v1.2.0
```

GitHub Actions mengambil versi dari tag, menjalankan pengujian, membuat `DynamicIsland.exe`, `DynamicIsland.exe.sha256`, dan zip, lalu menerbitkan Release (tag dengan tanda minus seperti `v1.2.0-beta.1` menjadi pre-release). Pembaruan otomatis bergantung pada **nama file** tersebut, jadi jangan diubah. Teks rilis boleh diedit setelahnya; aplikasi menampilkannya sebagai catatan perubahan.

## Lisensi

MIT © 2026 DevLohYa
