# Contributing

Thanks for helping! Bug reports, translations and pull requests are welcome.
*Kontribusi dalam Bahasa Indonesia juga sangat diterima.*

## Reporting a bug

Open an [issue](../../issues/new/choose) and include:

- Windows version (Settings → System → About) and the app version (Settings → About & updates).
- What you did, what you expected, what happened.
- The newest log file from `%APPDATA%\DynamicIsland\logs` (remove anything private first).

## Adding or improving a translation

No programming or build tools are needed.

1. Copy `src/DynamicIsland/Languages/en.json` to `<code>.json`, for example `fr.json`.
2. Edit the header:
   ```json
   "language": { "code": "fr", "name": "Français", "culture": "fr-FR" }
   ```
   `culture` controls number and date formats.
3. Translate only the **values** (right side). The keys (left side) are the original Indonesian texts and must stay as they are.
4. Keep placeholders exactly: `{0}`, `{1}`, `{0:0}` and so on. They may move inside the sentence.
   Texts with a count can have a singular and a plural form separated by `|`:
   `"{0} menit": "{0} minute|{0} minutes"`. The first form is used for exactly 1.
   Only do this where English does it (`i18n_check.py` reports a `|` on a text that is not counted).
5. A few keys are lists or patterns:
   - `Min,Sen,Sel,…`, `Minggu,Senin,…`, `Jan,Feb,…`: comma-separated day/month names, same count.
   - `{0}h {1}j`, `{0}j {1:00}m`, `{0}m`, `{0}d`: short durations (days/hours/minutes/seconds).
   - `{0}, {1} {2}` and `{0} {1} {2}`: date order (weekday, day, month / day, month, time).
6. Test it: copy the file to `%APPDATA%\DynamicIsland\languages\`, restart the app, choose the language in Settings → General.
7. Check it: `python tools/i18n_check.py` reports missing keys and wrong placeholders.
8. Open a pull request.

Missing keys fall back to English, so a partial translation still works.

## Code

- Requires the .NET 10 SDK. `.\build.ps1` runs the tests and builds the exe.
- No NuGet packages: Windows APIs are called directly (see `src/DynamicIsland/Interop`).
- User-visible text is written in Indonesian and wrapped for translation:
  - C#: `L.T("Teks")`, `L.F("Versi {0} tersedia", v)` for formatting, `L.P("{0} menit", n)` for counted text.
  - XAML: `Text="{v:T 'Teks'}"`. Inside the quotes, write `\\` for a backslash.
  - Then add the English text to `Languages/en.json` (`python tools/i18n_check.py` lists what's missing).
- Pure logic goes in `Core/` and gets a test in `tests/LogicTests`.
- Run before opening a PR:
  ```bash
  dotnet run --project tests/LogicTests -c Release
  python tools/i18n_check.py
  python tools/lint_xaml.py src/DynamicIsland
  ```

## Releasing (maintainers)

1. Update `CHANGELOG.md`.
2. `git tag v1.2.0 && git push origin v1.2.0` (use `v1.2.0-beta.1` for a pre-release).
3. Wait for the **Build** workflow to finish. It publishes the release with `DynamicIsland.exe`, `DynamicIsland.exe.sha256` and `DynamicIsland-win-x64.zip`.
4. Edit the release text (paste the changelog section). The app shows it in Settings when an update is available.

Do not rename the release files: the in-app updater looks for `DynamicIsland.exe` and `DynamicIsland.exe.sha256`.
