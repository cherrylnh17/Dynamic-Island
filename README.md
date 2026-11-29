<p align="center"><img src="docs/icon.png" width="96" alt="Dynamic Island for Windows"></p>

<h1 align="center">Dynamic Island for Windows</h1>

<p align="center">
Pulau notifikasi bergaya <i>Dynamic Island</i> untuk Windows 10 &amp; 11.<br>
Musik, timer, baterai, jaringan, server MikroTik, situs/LMS, suhu, dan notifikasi, semuanya di satu pil kecil di atas layar.
</p>

---

## Fitur

| Kelompok | Fitur | Cara tampil |
|---|---|---|
| **Dasar** | Jam dan tanggal | Diam |
| | Baterai & charger (dicabut/dicolok, lemah, penuh) | Sesaat · kritis = **darurat** |
| | Volume, senyap, dan ganti perangkat audio | Sesaat |
| | Kecerahan layar (laptop) | Sesaat |
| | Bluetooth, Wi-Fi/LAN/internet, USB & flashdisk tersambung | Sesaat |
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

### Prioritas bertingkat

Pulau hanya satu, jadi setiap kejadian punya tingkat:

| Tingkat | Contoh | Perilaku |
|---|---|---|
| **Darurat** | Server down, baterai kritis, SSL hampir habis, suhu tinggi | Mengambil alih dengan cahaya berdenyut sampai ditutup. Setelah ditutup tetap ada titik merah kecil selama masalahnya belum selesai |
| **Sesaat** | Charger dicabut, volume, USB, notifikasi | Muncul beberapa detik lalu hilang |
| **Berlangsung** | Musik, timer, mikrofon aktif | Menetap selama masih aktif |
| **Diam** | Jam | Tampil kalau tidak ada apa-apa |

Kalau tingkatnya sama, yang **terbaru** tampil di depan. Peringatan darurat yang berulang digabung ("3 perangkat down").

## Cara pakai

- **Arahkan kursor** ke pulau untuk membuka panel. Bisa diganti jadi klik di Pengaturan.
- **Klik** pulau untuk aksi cepat, misalnya membuka flashdisk atau panel musik.
- **Klik kanan** pulau atau **klik dua kali** ikon tray untuk membuka **Pengaturan**.
- **Seret file** ke pulau untuk menyimpannya di *File Tray*. Seret ke tab Aplikasi untuk menambah peluncur.
- Ikon tray juga menyediakan **Jangan ganggu**, **Sembunyikan pulau**, dan **Keluar**.

## Pengaturan

Semua bisa diubah lewat jendela Pengaturan:

- Nyalakan atau matikan **setiap fitur**. Fitur yang mati tidak berjalan sama sekali.
- **Saat aplikasi layar penuh** (presentasi, video, game): sembunyikan, hanya darurat, atau tetap tampil.
- **Jangan ganggu**: mati, hanya darurat, atau sembunyikan semua.
- **Tampilan**: gaya pulau atau notch, monitor, ukuran, jarak dari atas, geser horizontal, warna latar, transparansi, dan warna aksen.
- **Jalankan otomatis** saat Windows menyala (tanpa hak admin).
- Daftar perangkat ping, situs/LMS, router MikroTik, pengingat, dan peluncur.

Pengaturan disimpan di `%APPDATA%\DynamicIsland\settings.json`, log ada di `%APPDATA%\DynamicIsland\logs\`. Keduanya terpisah dari folder program, jadi aman saat kode di-push ke GitHub.

## Instalasi

1. Unduh rilis terbaru, lalu ekstrak.
2. Jalankan `DynamicIsland.exe`. Tidak perlu memasang .NET.
3. Jika muncul **"Windows protected your PC"** (SmartScreen, karena exe belum ditandatangani), klik **More info → Run anyway**.

Butuh Windows 10 versi 1809 atau lebih baru, atau Windows 11, 64-bit.

## Menyiapkan MikroTik

Fitur MikroTik memakai **RouterOS API** (port 8728) atau **API-SSL** (port 8729). Sebaiknya buat user khusus yang hanya bisa membaca:

```routeros
/ip service enable api
/ip service set api address=192.168.88.0/24   # batasi ke jaringan admin
/user group add name=monitor policy=read,api
/user add name=island group=monitor password=GANTI_PASSWORD
```

Lalu isi IP, user, password, dan interface (misalnya `ether1` untuk WAN) di **Pengaturan → MikroTik**, kemudian klik **Tes koneksi**. Password disimpan terenkripsi dengan Windows DPAPI.

Login gaya lama (RouterOS < 6.43) juga didukung. Untuk API-SSL, router harus sudah punya sertifikat.

## Build dari source

### Windows

Butuh [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\build.ps1          # uji logika + buat satu file exe di artifacts\single\
.\build.ps1 -Run     # build lalu jalankan
```

Atau buka `DynamicIsland.sln` di Visual Studio versi terbaru (yang mendukung .NET 10) atau Rider.

### GitHub Actions

Setiap push menjalankan `.github/workflows/build.yml`: uji logika, publish satu file exe, lalu unggah artifact. Push tag `v1.0.0` akan membuat **Release** otomatis.

### Linux / macOS (cross-build)

Proyek bisa di-build di Linux (`EnableWindowsTargeting`). `tools/package-portable.sh` menghasilkan satu file `DynamicIsland.exe` self-contained (tidak perlu install .NET), sama seperti `build.ps1` di Windows.

### Uji

```bash
dotnet run --project tests/LogicTests -c Release
```

Uji ini mencakup prioritas bertingkat, jadwal pengingat, protokol MikroTik (dengan router tiruan), cek situs dan SSL (dengan server HTTPS lokal), FFT visualizer, parser notifikasi, dan penyimpanan pengaturan. Semuanya berjalan di Windows maupun Linux.

## Catatan teknis

- **Tanpa paket NuGet.** Semua akses Windows ditulis langsung: Core Audio/WASAPI (volume & visualizer), WinRT `GlobalSystemMediaTransportControls` (media), WMI (kecerahan), Network List Manager (Wi-Fi/LAN/internet), PDH (CPU & suhu), NVML (GPU NVIDIA), Bluetooth API, Config Manager (nama perangkat USB), DPAPI, dan `winsqlite3` bawaan Windows.
- **Notifikasi aplikasi lain** dibaca dari database notifikasi Windows (`%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`) secara **read-only**. Jika file sedang dikunci, aplikasi membaca salinannya.
- **Suhu** diambil dari zona termal ACPI (tanpa driver tambahan). Banyak PC desktop tidak menyediakannya. GPU NVIDIA dibaca lewat NVML.
- **Bluetooth** mendeteksi perangkat klasik (headset, speaker, kebanyakan mouse/keyboard). Perangkat Bluetooth LE murni belum terdeteksi.
- **Kecerahan** hanya untuk layar laptop atau tablet (monitor eksternal tidak melapor lewat WMI).
- Pulau adalah jendela transparan *always-on-top* yang tidak mencuri fokus. Area kosong di sekitarnya tembus klik.

## Struktur proyek

```
src/DynamicIsland/
  Core/        logika murni: prioritas aktivitas, pengaturan, jadwal, protokol RouterOS, FFT
  Interop/     deklarasi Win32, COM, WinRT, PDH, Bluetooth, SQLite, NVML
  Services/    satu kelas per fitur (baterai, media, ping, MikroTik, ...)
  Views/       jendela pulau, pengaturan, dialog pengingat
  Themes/      gaya visual pulau
tests/LogicTests/  uji lintas platform
tools/             skrip ikon, lint XAML, pemeriksa dependensi, paket portable
```

## Lisensi

MIT © 2026 DevLohYa

---

### English summary

A Dynamic Island-style notification pill for Windows 10/11 (WPF, .NET 10). It shows now playing with album art and an audio visualizer, timers, Pomodoro, reminders, clipboard history, a drag-and-drop file tray, an app launcher, battery, volume, brightness, Bluetooth, Wi-Fi and USB events, Caps/Num Lock, ping monitoring, network speed, MikroTik RouterOS stats, website and SSL checks, CPU/RAM/disk/temperature, mic/camera indicators, and other apps' notifications. Events use tiered priority (emergency > transient > ongoing > idle). Everything is configurable, including fullscreen behaviour, Do Not Disturb, style, monitor, size, colours and autostart. No NuGet dependencies. Run `build.ps1` on Windows or use the included GitHub Actions workflow to get a single self-contained exe.
