# WinFTP v1.0.0 (2026-12-11)

Initial portable release of WinFTP desktop client built with Avalonia UI 12.2

## Added
- Frameless Zed.dev-inspired desktop UI in strict **GitHub Dark** with custom window header (drag, double-click maximize/restore, minimize, close) and window state persistence (`IsMaximized`, normal bounds).
- Single-font bundled typography using **`Ioskeley Mono`** across all UI and monospace panels, paired with offline Tabler SVG vector icons (`TablerIcon`).
- Custom-generated WinFTP application icon (`favicon.ico` multi-size & `logo.png` 256x256 via `scripts/generate-icon.ps1`).
- Multi-protocol transfer engine supporting **FTP**, **FTPS (Explicit & Implicit TLS)** via FluentFTP, and **SFTP (SSH)** via SSH.NET with password and SSH private key (`~/.ssh` in-app scanner + passphrase) authentication.
- Integrated **SFTP SSH Terminal** tab (`SshTerminalService` via `ShellStream`) exclusively for SFTP sessions, featuring ANSI sequence filtering, command history (`Up`/`Down`), `Ctrl+C` interrupt, manual Open/Close shell controls, and `Sync CWD` to match the Remote Explorer directory.
- Quick Connect bar and collapsible **Site Manager** sidebar with live search and portable **AES-GCM** credential encryption inside `./data/`.
- Dual-pane Local & Remote explorer with drive switcher, path navigation, live filters, dotfile toggle, context menus, keyboard shortcuts, and remote **CHMOD** permission editor.
- Recursive file and folder Upload/Download with real-time **Transfer Queue** progress, speed indicator, cancellation, live **Activity Log**, and non-blocking **in-app toast notifications**.
- Custom frameless modals (`SiteEditorDialog`, `InputDialog`, `AboutDialog`) with dimmed backdrop — zero OS or browser dialogs.
- Portable build & publish automation (`build.bat`, `scripts/publish.ps1`) outputting single-file `dist/win-x64/WinFTP.exe` and `WinFTP.exe.sha256`.
- Startup fatal crash logging to `./data/crash.log` for portable troubleshooting.
- xUnit test suite (`WinFTP.Tests`, 31 tests) and GitHub Actions CI (`ci.yml`) & changelog-synced release (`release.yml`) workflows.
