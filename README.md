<p align="center"><img src="docs/icon.png" width="96" alt="Dynamic Island for Windows"></p>

<h1 align="center">Dynamic Island for Windows</h1>

<p align="center">
A <i>Dynamic Island</i>-style notification pill for Windows 10 &amp; 11.<br>
Music, timers, battery, network, servers, websites, temperatures and notifications in one small pill at the top of your screen.
</p>

<p align="center">
<a href="https://github.com/cherrylnh17/Dynamic-Island/releases/latest"><b>⬇ Download the latest version</b></a>
&nbsp;·&nbsp; <a href="README.id.md">Bahasa Indonesia</a>
&nbsp;·&nbsp; <a href="CHANGELOG.md">What's new</a>
</p>

---

## Install

1. Download **`DynamicIsland.exe`** from the [latest release](https://github.com/cherrylnh17/Dynamic-Island/releases/latest).
2. Put it in any folder you like (for example `Documents\DynamicIsland`) and double-click it. **Nothing to install**, .NET is included in the exe.
3. If Windows shows **"Windows protected your PC"**, click **More info → Run anyway**. This happens because the exe is not code-signed yet. Tip: right-click the downloaded file → *Properties* → tick **Unblock** to skip the warning.

Requires Windows 10 version 1809 or newer, or Windows 11, 64-bit. The island appears at the top centre of the screen and its icon sits in the system tray.

**Updates are automatic.** Once a day the app checks GitHub Releases. When a new version is out the island tells you; one click downloads it, verifies its SHA-256 checksum and restarts the app. You can turn this off or opt into beta versions in *Settings → About & updates*.

Coming from 1.0.0? That version has no updater yet, so download 1.1.0 once by hand; later versions arrive automatically. If an update ever fails to start, the previous version is still next to it as `DynamicIsland.exe.old`: delete `DynamicIsland.exe` and rename the `.old` file back.

## Features

| Group | Feature | Shown as |
|---|---|---|
| **Basics** | Clock and date | Idle |
| | Battery & charger (plugged/unplugged, low, full) | Brief · critical = **emergency** |
| | Volume, mute and audio device changes | Brief |
| | Screen brightness (laptops) | Brief |
| | Bluetooth, Wi-Fi/LAN/internet, USB devices & drives | Brief |
| | Caps Lock / Num Lock | Brief |
| **Media** | Title, album art, play/pause/next (Spotify, YouTube in the browser, Media Player…) | Ongoing |
| | Audio visualizer (FFT of the speaker output) | Ongoing |
| **Productivity** | Timer, stopwatch, Pomodoro | Ongoing |
| | Reminders & 7-day agenda (once, daily, weekdays, weekly) | Brief |
| | Clipboard history (text, images, files, pinning) | Panel |
| | File tray: drop files on the island, drag them out again | Panel |
| | Launcher for apps, folders and URLs | Panel |
| **Network & servers** | Ping devices up/down | **Emergency** |
| | Upload/download speed | Panel |
| | MikroTik: CPU, RAM, uptime, interface traffic, interface down | Panel / **emergency** |
| | Website/LMS availability and SSL expiry | **Emergency** |
| **System** | CPU, RAM, disks, temperature (thermal zones) & NVIDIA GPU | Panel · heat = **emergency** |
| | Microphone/camera in use | Ongoing |
| **Advanced** | Notifications from other apps (WhatsApp, Teams, Outlook, browsers…) | Brief |
| **New in 1.1** | Automatic updates from GitHub | Brief |
| | English & Indonesian, plus community languages | — |
| | Dark, light or follow-Windows theme, accent colors | — |

### Tiered priority

There is only one island, so every event has a level:

| Level | Examples | Behaviour |
|---|---|---|
| **Emergency** | Server down, battery critical, SSL about to expire, overheating | Takes over with a pulsing glow until dismissed. After dismissing, a small red dot stays while the problem lasts |
| **Brief** | Charger unplugged, volume, USB, notifications | Shows for a few seconds |
| **Ongoing** | Music, timer, microphone in use | Stays while active |
| **Idle** | Clock | Shown when nothing else is going on |

Within the same level the **newest** wins. Repeated emergencies are grouped ("3 devices down").

## Using it

- **Hover** the island to open the panel (can be switched to click in Settings).
- **Click** the island for the quick action (open the USB drive, the music panel…).
- **Right-click** the island or **double-click** the tray icon to open **Settings**.
- **Drop files** on the island to keep them in the *File tray*. Drop them on the Apps tab to add launcher entries.
- The tray icon also has **Do not disturb**, **Hide island**, **Check for updates** and **Exit**.

## Settings

- **Language**: follow Windows, English or Bahasa Indonesia (more can be added, see below).
- **Theme**: dark (classic black island), light, or follow Windows; optional custom background color, opacity, and an accent color (presets, custom hex, or the Windows accent color).
- Turn **every feature** on or off. Features that are off don't run at all.
- **When an app is full screen** (slideshows, videos, games): hide, emergencies only, or keep showing.
- **Do not disturb**: off, emergencies only, or hide everything.
- Position: floating or notch style, monitor, size, distance from the top, horizontal offset.
- **Start with Windows** (no admin rights needed).
- Lists of ping targets, websites/LMS, MikroTik routers, reminders and launcher items.

Settings live in `%APPDATA%\DynamicIsland\settings.json` and logs in `%APPDATA%\DynamicIsland\logs\`, separate from the program, so updating or moving the exe keeps them.

## MikroTik setup

The MikroTik feature uses the **RouterOS API** (port 8728) or **API-SSL** (port 8729). A dedicated read-only user is recommended:

```routeros
/ip service enable api
/ip service set api address=192.168.88.0/24   # restrict to your admin network
/user group add name=monitor policy=read,api
/user add name=island group=monitor password=CHANGE_ME
```

Then enter the IP, user, password and interface (e.g. `ether1` for WAN) in **Settings → MikroTik** and click **Test connection**. The password is stored encrypted with Windows DPAPI. Pre-6.43 login is supported too; API-SSL needs a certificate on the router.

## Translations

The app ships with **English** and **Bahasa Indonesia**. Adding a language needs no programming:

1. Copy [`src/DynamicIsland/Languages/en.json`](src/DynamicIsland/Languages/en.json) to `xx.json` (your language code, e.g. `fr.json`).
2. Change the `language` block (code, name, culture such as `fr-FR`) and translate the **values** on the right. Keep `{0}`, `{1}` placeholders.
3. Test it without building: put the file in `%APPDATA%\DynamicIsland\languages\` and choose it in Settings → General.
4. Send a pull request. See [CONTRIBUTING.md](CONTRIBUTING.md).

The keys (left side) are the original Indonesian texts. That's on purpose: the source code is written in Indonesian and each text is its own key.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\build.ps1          # logic tests + single-file exe in artifacts\single\
.\build.ps1 -Run     # build, then run
```

Or open `DynamicIsland.sln` in a recent Visual Studio (with .NET 10) or Rider.

```bash
dotnet run --project tests/LogicTests -c Release   # cross-platform tests
python tools/i18n_check.py                          # every text has an English translation
```

The project also builds on Linux/macOS (`EnableWindowsTargeting`); `tools/package-portable.sh` produces the same single exe.

### Releases (maintainers)

Push a tag and GitHub Actions does the rest:

```bash
git tag v1.2.0
git push origin v1.2.0
```

The workflow takes the version from the tag, runs the checks, builds `DynamicIsland.exe`, writes `DynamicIsland.exe.sha256` and a zip, and publishes the release (tags with a dash, like `v1.2.0-beta.1`, become pre-releases). The in-app updater relies on those **file names**, so keep them. Edit the release text afterwards if you like; the app shows it as the release notes.

Forks update from their own repository automatically, because the workflow builds with `-p:UpdateRepository=<owner>/<repo>`.

## Technical notes

- **No NuGet packages.** All Windows access is written directly: Core Audio/WASAPI (volume & visualizer), WinRT `GlobalSystemMediaTransportControls` (media), WMI (brightness), Network List Manager, PDH (CPU & temperature), NVML (NVIDIA GPU), Bluetooth API, Config Manager (USB names), DPAPI and Windows' built-in `winsqlite3`.
- **Other apps' notifications** are read **read-only** from the Windows notification database (`%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`).
- **Temperatures** come from ACPI thermal zones (no extra driver). Many desktop PCs don't expose them. NVIDIA GPUs are read via NVML.
- **Bluetooth** detects classic devices (headsets, speakers, most mice/keyboards); pure Bluetooth LE devices aren't detected yet.
- **Brightness** works for laptop/tablet screens only (external monitors don't report via WMI).
- **Updates** are downloaded over HTTPS from GitHub Releases and installed only when the SHA-256 matches the published checksum. The running exe is renamed to `DynamicIsland.exe.old`, the new one takes its place and the old copy is deleted on the next start.
- The island is a transparent always-on-top window that never steals focus; the empty area around it is click-through.

## Project layout

```
src/DynamicIsland/
  Core/        pure logic: activity priority, settings, schedules, RouterOS protocol, FFT, translations, versions
  Interop/     Win32, COM, WinRT, PDH, Bluetooth, SQLite, NVML declarations
  Services/    one class per feature (battery, media, ping, MikroTik, updates…)
  Views/       island window, settings, reminder dialog, theme
  Languages/   en.json, id.json (translations)
  Themes/      island styles
tests/LogicTests/  cross-platform tests
tools/             icon script, XAML lint, translation check, dependency check, portable build
```

## License

MIT © 2026 DevLohYa
