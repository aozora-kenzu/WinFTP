<div align="center">

<img src="src/WinFTP.App/Assets/logo.png" alt="WinFTP Logo" width="96" height="96" />

<h1>WinFTP v1 (v1.0.1)</h1>

<p><strong>Native Portable Windows Dual-Pane FTP, FTPS, SFTP &amp; Interactive SSH Client</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; Zero Edge / WebView2 Overhead &middot; Styled with Zed-Inspired GitHub Dark UI &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/WinFTP/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/WinFTP?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/WinFTP/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/WinFTP?logo=github&amp;logoColor=white" alt="Last commit" /></a>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/WinFTP?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/WinFTP/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/WinFTP/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
</p>

<p>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/main-window.png" alt="WinFTP v1 Main Workspace" width="900" />

</div>

---

## Overview

**WinFTP v1** is a fast, self-contained portable Windows desktop client for managing **FTP, FTPS, SFTP**, and **interactive SSH** sessions from one clean, high-craft workspace without installers, WebView2 runtimes, Windows Registry writes, or scattered `%AppData%` files.

Compiled natively on **.NET 10** and **Avalonia UI 12**, WinFTP pairs a Zed-inspired frameless **GitHub Dark** workspace and bundled **`Ioskeley Mono`** typography with multi-tab connections, detached portable SSH terminal windows, directory comparison, a built-in Quick Editor, parallel transfers with conflict resolution, SHA-256 TOFU host key verification, and fail-closed portable self-updates.

---

## Screenshots

| Site Profile Editor | Command Palette (`Ctrl+K`) |
| :---: | :---: |
| <img src="docs/screenshots/site-editor.png" alt="Site Profile Editor" /> | <img src="docs/screenshots/command-palette.png" alt="Command Palette" /> |
| **Settings & Portable Vault** | **About & Portable Self-Updater** |
| <img src="docs/screenshots/settings-vault.png" alt="Settings & Portable Vault" /> | <img src="docs/screenshots/about-update.png" alt="About & Portable Self-Updater" /> |

---

## Highlights

- **100% Portable Single-File Executable (`win-x64`)**
  Zero Registry writes and zero `%AppData%` dependency. All saved site profiles, encrypted credentials, trusted SSH host keys (`known_hosts.json`), settings, window geometry (`window-state.json`), and crash diagnostics live inside `./data/` next to `WinFTP.exe`.
- **Zed-Inspired GitHub Dark UI & `Ioskeley Mono` Typography**
  Frameless custom window header (drag, double-click maximize/restore, minimize, close) with strict `#0d1117` / `#161b22` / `#010409` colors, bundled `Ioskeley Mono` font, custom dark modals (zero OS `MessageBox`), in-app toast notifications, and monitor-validated window state restoration.
- **Multi-Tab Sessions, Smart Site Switching & Command Palette (`Ctrl+K`)**
  Run multiple independent server tabs (`Ctrl+T` / `Ctrl+W`), color-tag saved profiles, switch directly to an already-connected server tab on click, or open a new tab with `+`.
- **Hybrid Dual-Pane Explorer & Directory Compare**
  Toggle between **Dual-Pane (`Local | Remote`)** and **Remote-Only (`Ctrl+Shift+D`)**, compare local vs. remote folders (`Ctrl+Shift+C`: `LOCAL`, `REMOTE`, `NEWER`, `OLDER`, `DIFF`), sort by column, multi-select, and drag-and-drop between panes or directly from Windows Explorer.
- **Detached Portable SSH Terminal Windows & Standalone SSH Mode**
  Launch independent interactive SSH terminal windows (`SshTerminalWindow`, `Ctrl+`` ` ``) directly from active SFTP/SSH sessions (Bitvise-style) or connect in standalone full-tab `SSH` mode — supporting direct PTY typing, VT100/ANSI buffer handling, `Ctrl+V` paste, smart `Ctrl+C` (copy/interrupt), right-click context menu, and 1-click `Sync CWD`.
- **Built-In Quick Editor & Visual/Octal CHMOD**
  Edit local and remote text/code/config files (up to 2 MB) with line numbers, word wrap toggle, configurable tab width, unsaved-changes guard, and `Ctrl+S` auto-upload; configure `Owner` / `Group` / `Public` `rwx` permissions recursively.
- **Parallel Transfer Queue, Conflict Resolution & Hardened Security**
  Configure `1–8` concurrent workers with speed, ETA, per-item cancel/retry, global cross-batch target serialization (`TransferTargetCoordinator`), interactive conflict resolution (*Overwrite*, *Overwrite if Newer*, *Rename*, *Skip*, *Apply to all*), local reparse-point & path-traversal protection, remote symlink/cycle guards, AES-256-GCM + DPAPI/Master Password vault, SHA-256 TOFU host key verification, and mandatory SHA-256 fail-closed self-updates.

---

## Supported Capabilities

| Category | Engine / Implementation | Included Capabilities |
| :--- | :--- | :--- |
| **SFTP (SSH)** | `SSH.NET 2026.0.1` | Password/Keyboard-Interactive & SSH Private Key (`~/.ssh` scan & `~/` expansion), SHA-256 TOFU host key verification, recursive upload/download, server-side **ZIP / Unzip**, recursive visual/octal `CHMOD`, detached **Portable SSH Terminal** window |
| **SSH (Terminal)** | `SSH.NET 2026.0.1` | Standalone full-tab interactive SSH shell and detached terminal windows with direct PTY input, `Ctrl+V` paste, smart `Ctrl+C`, and right-click menu |
| **FTP** | `FluentFTP 55.1.0` | Plaintext FTP, Passive/Active data mode, anonymous or credential login, periodic `NOOP` keep-alive |
| **FTPS (Explicit / Implicit TLS)** | `FluentFTP 55.1.0` | TLS 1.2+ enforced by default (`AUTH TLS` on port `21` or Implicit TLS on port `990`), strict certificate validation with per-site self-signed opt-in |
| **Local & Remote Explorers** | `System.IO` & `IRemoteTransferClient` | Drive switcher, path bar, column sorting, multi-select, drag-and-drop (Local ↔ Remote & Explorer drop), Directory Compare, Quick Editor (`Ctrl+S`), **Compress to ZIP / Extract ZIP**, New File/Folder, Rename (`F2`), Properties, Copy Path |
| **Security & Portability** | `PortableStorageCore`, `KnownHostsService`, `AppUpdateService` | AES-256-GCM credentials with Windows DPAPI or optional Master Password, `data/sites.json` corruption protection, JSON import/export, fail-closed SHA-256 verified GitHub Releases auto-update & restart |

### Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Ctrl+K` | Open Command Palette (search commands & saved servers) |
| `Ctrl+T` / `Ctrl+W` | Open New Tab / Close Active Tab |
| `Ctrl+B` | Toggle Site Manager Sidebar |
| `Ctrl+J` | Toggle Transfer Queue & Activity Log Drawer |
| ``Ctrl+` `` | Open Portable SSH Terminal Window (active SFTP/SSH session) |
| `Ctrl+Shift+D` | Toggle Dual-Pane / Remote-Only Layout |
| `Ctrl+Shift+C` | Toggle Directory Compare |
| `Enter` | Connect (Quick Connect), Navigate (Path Bar), or Open/Quick Edit (File List) |
| `Backspace` / `F5` | Parent Directory / Refresh Active Pane |
| `F2` / `Delete` | Rename / Delete Selected Item(s) |
| `Ctrl+S` (Quick Editor) | Save & Auto-Upload Remote File |

---

## Portable Setup & Directory Layout

Download either the standalone `WinFTP.exe` or the portable `WinFTP-v1.0.1-win-x64-portable.zip` archive from the [Releases](https://github.com/aozora-kenzu/WinFTP/releases) page (verified via the matching `.sha256` checksum) and place `WinFTP.exe` in any writable folder.

All configuration, encrypted credentials, trusted host keys, settings, and window geometry are stored strictly inside the portable `data/` directory beside `WinFTP.exe`:

```text
WinFTP/
├── WinFTP.exe                 # Self-contained single-file portable executable
└── data/                      # Auto-created portable storage (zero Registry / %AppData%)
    ├── sites.json             # Saved server profiles (AES-256-GCM encrypted credentials)
    ├── settings.json          # Layout, concurrency, conflict policy, editor & keep-alive preferences
    ├── window-state.json      # Monitor-validated window bounds, position & maximized state
    ├── known_hosts.json       # SFTP/SSH SHA-256 TOFU trusted host key fingerprints
    ├── .winftp.key            # DPAPI or Master-Password-wrapped 256-bit AES-GCM key
    ├── exports/               # Optional exported JSON site profile backups
    └── crash.log              # Written only if a fatal startup exception occurs
```

---

## Build, Test & Publish from Source

### Prerequisites

- [Windows 10 / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- PowerShell 5.1+ (built into Windows)

### Quick Build & Test (`build.bat`)

Runs Release unit tests and publishes a self-contained single-file executable to `dist\win-x64\WinFTP.exe` (with `.sha256` checksum):

```bat
build.bat
```

Optional flags:
- `build.bat --no-pause` — skip the final `pause` prompt for CI or automated terminal runs

### Manual Commands

```powershell
# Restore & build Release
dotnet restore WinFTP.sln
dotnet build WinFTP.sln -c Release

# Run unit tests
dotnet test WinFTP.sln -c Release

# Run in development mode
dotnet run --project src\WinFTP.App\WinFTP.App.csproj

# Regenerate custom WinFTP app icons (.ico + .png)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\generate-icon.ps1

# Publish portable single-file win-x64 executable + SHA-256
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1
```

---

## Solution Architecture

```text
WinFTP/
├── .github/workflows/         # Automated CI (ci.yml) & tag-triggered GitHub Releases (release.yml)
├── build.bat                  # One-click Release test + portable single-file build wrapper
├── WinFTP.sln                 # .NET 10 solution (Core, App, Core.Tests)
├── CHANGELOG.md               # Cumulative changelog (Keep a Changelog + SemVer)
├── CHANGELOG_v1.0.1.md        # Per-version release notes snapshots (v1.0.0, v1.0.1)
├── LICENSE                    # MIT License
├── README.md
├── docs/
│   └── screenshots/           # Application screenshots for README
├── scripts/
│   ├── generate-icon.ps1      # Programmatic multi-size favicon.ico & logo.png generator
│   └── publish.ps1            # Single-file win-x64 release publisher + SHA-256 generator
├── src/
│   ├── WinFTP.Core/           # Pure .NET 10 library: Models, FTP/FTPS/SFTP/SSH clients, DPAPI/Master Password vault, TOFU KnownHosts, DownloadPlanner, TransferTargetCoordinator, DirectoryCompare, TerminalBuffer & fail-closed AppUpdateService
│   └── WinFTP.App/            # Avalonia UI 12 MVVM desktop app: GitHub Dark theme, bundled Ioskeley Mono, HugeIcon + 51 embedded Hugeicons SVGs, MainWindow, SshTerminalWindow & custom dark modals
└── tests/
    └── WinFTP.Core.Tests/     # Offline xUnit verification suite (90 tests)
```

---

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [aozora-kenzu/WinFTP](https://github.com/aozora-kenzu/WinFTP)

---

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for full details.
