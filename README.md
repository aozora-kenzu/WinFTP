<div align="center">

<img src="build/appicon.png" alt="WinFTP Icon" width="88" height="88" />

# WinFTP

**A Modern, Portable Windows Client for FTP, FTPS, SFTP & Interactive SSH**

[![Release](https://img.shields.io/github/v/release/aozora-kenzu/WinFTP?style=for-the-badge&color=084CCF)](https://github.com/aozora-kenzu/WinFTP/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/aozora-kenzu/WinFTP/total?style=for-the-badge&color=16A34A)](https://github.com/aozora-kenzu/WinFTP/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=for-the-badge&logo=windows)](https://github.com/aozora-kenzu/WinFTP/releases/latest)
[![Go](https://img.shields.io/badge/Go-1.26+-00ADD8?style=for-the-badge&logo=go&logoColor=white)](https://go.dev/)
[![Wails](https://img.shields.io/badge/Wails-v2-DF0000?style=for-the-badge)](https://wails.io/)
[![React + TypeScript](https://img.shields.io/badge/React%20%2B%20TypeScript-19-3178C6?style=for-the-badge&logo=typescript&logoColor=white)](https://react.dev/)
[![License](https://img.shields.io/github/license/aozora-kenzu/WinFTP?style=for-the-badge&color=52525B)](LICENSE)

[**Download Latest Release (.exe / .zip)**](https://github.com/aozora-kenzu/WinFTP/releases/latest) · [**Report Bug**](https://github.com/aozora-kenzu/WinFTP/issues) · [**Contact Telegram**](https://t.me/AozoraKZ)

</div>

---

## Feature Highlights

- **Multi-Protocol Engine**: Full support for **FTP (Plain)**, **FTPS (Explicit & Implicit TLS)** with per-site self-signed certificate toggle, **SFTP (SSH)**, and standalone **SSH Interactive Terminal**.
- **Paper & Obsidian Dual Theme**: Crisp 1px hairline UI with **Paper Light** and **Obsidian Dark** palettes, custom frameless multi-tab titlebar, locally bundled **Inter** & **JetBrains Mono** fonts, and automatic Windows theme detection.
- **Hybrid Dual-Pane & Directory Compare**: Browse `Local | Remote` side by side or switch 1-click to `Remote-Only`, with toggleable **Directory Compare** (`LOCAL`, `REMOTE`, `NEWER`, `OLDER`, `DIFF`) and active-pane focus indicator.
- **Integrated SSH Terminal (`xterm.js`)**:
  - Open full-tab `SSH` shell sessions directly from Quick Connect or Site Manager.
  - Launch a shared SSH shell inside the Bottom Drawer (`Ctrl+\``) on any connected `SFTP` tab, with 1-click **`cd Remote Dir`** synchronization.
- **Smart Site Manager & Multi-Tab**:
  - Group servers with color tags, filter instantly, and import/export JSON backups.
  - Clicking a connected server switches directly to its active tab (or use the `+` hover button to open an extra tab).
- **Drag-and-Drop & Multi-Select**: Drag files/folders between Local and Remote panes or drop directly from Windows Explorer to upload, with `Ctrl` / `Shift` multi-selection and right-click context menus (including empty-space `Refresh`).
- **Built-in Quick Editor & Chmod**: Edit remote text/config/code files with syntax highlighting and `Ctrl+S` auto-upload, plus visual `rwx` / octal Chmod permissions editor.
- **Parallel Transfer Queue & Conflict Prompts**: Configurable concurrent transfers (1–8, default 3) with speed, ETA, live protocol log, and interactive conflict handling (*Overwrite*, *Overwrite if Newer*, *Rename*, *Skip*, *Apply to all*).
- **Portable Self-Updater**: Automatically checks GitHub releases on startup and supports **Update & Restart** directly inside the app.

---

## Portable Usage & Storage

WinFTP runs from a single standalone `.exe` without installation or Windows Registry pollution:

1. Download **`WinFTP-v1.0.0-windows-amd64.exe`** (standalone binary) or **`WinFTP-v1.0.0-windows-amd64.zip`** from [Releases](https://github.com/aozora-kenzu/WinFTP/releases/latest).
2. Place `WinFTP.exe` in any folder or USB flash drive and launch it.
3. All configuration, saved sites, trusted host keys, and settings are stored beside the executable inside:
   ```text
   WinFTP.data/
   ├── vault.enc          # AES-256-GCM encrypted server profiles & credentials
   ├── settings.json      # Theme, layout, transfer concurrency & editor preferences
   └── known_hosts.json   # SFTP/SSH SHA-256 TOFU host key fingerprints
   ```

> **Requirement**: Windows 10 / 11 (x64) with **Microsoft Edge WebView2 Runtime** (pre-installed on modern Windows 10/11).

---

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Ctrl+K` | Open Command Palette |
| `Ctrl+T` | New Connection Tab |
| `Ctrl+W` | Close Active Tab |
| `Ctrl+B` | Toggle Site Manager Sidebar |
| `Ctrl+J` | Toggle Transfers & Activity Log Drawer |
| ``Ctrl+` `` | Toggle SSH Terminal Drawer (active SFTP tab) |
| `Ctrl+Shift+D` | Toggle Dual-Pane / Remote-Only Layout |
| `Ctrl+Shift+C` | Toggle Directory Compare |
| `F5` | Refresh Active Directory |
| `F2` / `Delete` | Rename / Delete Selected Items |
| `Ctrl+S` | Save & Auto-Upload in Quick Editor |

---

## Architecture & Tech Stack

| Layer | Technology |
| :--- | :--- |
| **Desktop Shell** | [Wails v2](https://wails.io/) (Go + Edge WebView2) |
| **Backend Core** | Go 1.26 (`github.com/jlaffaye/ftp`, `github.com/pkg/sftp`, `golang.org/x/crypto`) |
| **Frontend UI** | React 19, TypeScript 5.7, Tailwind CSS v4, Lucide Icons |
| **Terminal** | `@xterm/xterm` (`xterm-256color`) + `@xterm/addon-fit` + `@xterm/addon-web-links` |
| **Typography** | Locally bundled `@fontsource/inter` & `@fontsource/jetbrains-mono` |

---

## Security Model

- **Encrypted Portable Vault**: Server credentials are encrypted at rest with **AES-256-GCM**. You can optionally enable a **Master Password** (key derived via **Argon2id**) in *Settings → Portable Vault* for USB drive portability.
- **SFTP / SSH Host Key Verification**: Implements **Trust-On-First-Use (TOFU)** with SHA-256 fingerprint inspection and mismatch warnings stored in `known_hosts.json`.
- **FTPS TLS Security**: Enforces TLS 1.2+ by default with an explicit per-site opt-in for self-signed certificates.
- **Safe Self-Update**: Verifies Windows PE (`MZ`) headers before swapping binaries and keeps rollback safety via `.bak`.

---

## Building from Source

### Prerequisites
- **Go** `1.26+`
- **Node.js** `20+` & **npm**
- **Wails CLI** `v2` (`go install github.com/wailsapp/wails/v2/cmd/wails@latest`)

### Commands
```powershell
# Run Go unit & integration tests (SFTP, SSH PTY, Vault, Updater, LocalFS)
go test -v ./...

# Type-check & build frontend
cd frontend
npm install
npx tsc --noEmit
npm run build
cd ..

# Build single portable WinFTP.exe
wails build -clean
```
The compiled executable is output to `build/bin/WinFTP.exe`.

---

## Developer & Contact

- **Developer**: AKZ Team
- **Email**: [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website**: [https://botsec.dev](https://botsec.dev)
- **Telegram**: [https://t.me/AozoraKZ](https://t.me/AozoraKZ)
- **GitHub**: [https://github.com/aozora-kenzu/WinFTP](https://github.com/aozora-kenzu/WinFTP)

---

## License

Licensed under the [MIT License](LICENSE) — Copyright © 2026 AKZ Team.
