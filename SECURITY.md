# Security

## How updates are protected

- The app only talks to `api.github.com` and the GitHub release download URLs, over HTTPS.
- It downloads `DynamicIsland.exe` and `DynamicIsland.exe.sha256` from the release, and installs the exe only if its SHA-256 matches. Partial or corrupted downloads are rejected.
- Both files are produced by the GitHub Actions workflow in this repository, from the tagged source.
- The exe is not code-signed yet, so the checksum protects against broken downloads but not against someone who can publish releases in this repository. Maintainers should use two-factor authentication and restrict who can create `v*` tags.

## What the app stores

- Settings and logs: `%APPDATA%\DynamicIsland`. MikroTik passwords are encrypted with Windows DPAPI (current user).
- Clipboard history is kept in memory; text history is written to disk only if you enable it. Content that password managers mark as private is never kept.
- Windows notifications are read read-only from the local notification database and never leave the PC.
- No telemetry. The only network traffic is what you configure (ping, websites, routers) plus the update check.

## Reporting a vulnerability

Please don't open a public issue for security problems. Use GitHub's
[private vulnerability reporting](../../security/advisories/new) for this repository, or contact the maintainer through their GitHub profile.
