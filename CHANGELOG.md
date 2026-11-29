# Changelog

## 1.1.0

**English**

- **Automatic updates.** The app checks GitHub Releases once a day (or on demand from the tray / Settings → About & updates), shows new versions on the island, downloads the new `DynamicIsland.exe`, verifies its SHA-256 and restarts. Options: turn off automatic checks, include beta versions, skip a version.
- **Languages.** Full English translation next to Bahasa Indonesia. "Follow Windows" picks the language automatically. Extra languages can be added as JSON files without rebuilding.
- **Themes and colors.** Dark (classic), light, or follow Windows. Text and cards adapt to the background for contrast. Accent color from presets, a custom hex value, or the Windows accent color. The accent color is used for general information on the island (Wi-Fi, updates, disk usage…) and for the selected tab; warning colors (green, orange, red) keep their meaning.
- Correct singular/plural in English ("1 minute", "5 minutes").
- Settings window: language picker, theme section, new "About & updates" tab with release notes and a "Report a problem" button.
- Release workflow: version taken from the tag, release files `DynamicIsland.exe`, `DynamicIsland.exe.sha256`, `DynamicIsland-win-x64.zip`, translation check in CI.

**Bahasa Indonesia**

- **Pembaruan otomatis.** Aplikasi mengecek GitHub Releases sekali sehari (atau manual dari tray / Pengaturan → Tentang & pembaruan), menampilkan versi baru di pulau, mengunduh `DynamicIsland.exe` baru, mengecek SHA-256-nya, lalu memulai ulang. Pilihan: matikan cek otomatis, ikut versi beta, lewati versi tertentu.
- **Bahasa.** Terjemahan Inggris lengkap di samping Bahasa Indonesia. "Ikuti Windows" memilih bahasa otomatis. Bahasa lain bisa ditambahkan lewat file JSON tanpa build ulang.
- **Tema dan warna.** Gelap (klasik), terang, atau ikuti Windows. Warna teks dan kartu menyesuaikan latar agar tetap terbaca. Warna aksen dari preset, kode hex, atau warna aksen Windows. Warna aksen dipakai untuk info umum di pulau (Wi-Fi, pembaruan, pemakaian disk, dll.) dan tab aktif; warna peringatan (hijau, oranye, merah) tetap.
- Bentuk tunggal/jamak yang benar di bahasa Inggris ("1 minute", "5 minutes").
- Jendela Pengaturan: pilihan bahasa, bagian tema, tab baru "Tentang & pembaruan" berisi catatan rilis dan tombol "Laporkan masalah".
- Workflow rilis: versi diambil dari tag, file rilis `DynamicIsland.exe`, `DynamicIsland.exe.sha256`, `DynamicIsland-win-x64.zip`, dan cek terjemahan di CI.

## 1.0.0

First release / rilis pertama.
