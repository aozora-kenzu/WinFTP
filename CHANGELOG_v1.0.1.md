# WinFTP v1.0.1 (2026-12-16)

Multi-tab sessions, detached SSH terminal, ZIP/Unzip, and security hardening

## Added
- Multi-tab connection sessions (`Ctrl+T`, `Ctrl+W`) with smart site switching and per-site color tags.
- Standalone `SSH (Terminal)` protocol mode and detached portable SSH terminal windows (`SshTerminalWindow`, `Ctrl+`` ` ``) supporting direct interactive typing, `Ctrl+V` paste, smart `Ctrl+C`, and right-click context menus.
- Hybrid `Dual-Pane (Local | Remote)` and `Remote-Only` layout toggle (`Ctrl+Shift+D`), live **Directory Compare** (`Ctrl+Shift+C`) with status badges (`LOCAL`, `REMOTE`, `NEWER`, `OLDER`, `DIFF`), and active-pane focus highlighting.
- Built-in **Quick Editor** (`QuickEditorDialog`) for local and remote text/code/config files (up to 2 MB) with line numbers, word wrap toggle, configurable tab width, unsaved-changes guard, and `Ctrl+S` auto-upload.
- Visual/octal **CHMOD** permissions dialog (`ChmodDialog`) with `Owner`/`Group`/`Public` `rwx` checkboxes and recursive directory support, plus **Properties** (`PropertiesDialog`), **New File**, **Copy Path**, column sorting, multi-select, and drag-and-drop (Local ↔ Remote and Windows Explorer drops).
- Parallel transfer queue (`1–8` concurrent workers) with live ETA, per-item cancel/retry, and interactive **Conflict Resolution** (`ConflictDialog`: *Overwrite*, *Overwrite if Newer*, *Rename*, *Skip*, *Apply to all*).
- SFTP/SSH **TOFU** host key verification (`HostKeyDialog` + `data/known_hosts.json`), optional portable **Master Password** vault protection (`VaultUnlockDialog`), JSON site profile export/import, and automatic keep-alive pings.
- **Command Palette** (`Ctrl+K`), 4-tab **Settings** modal (`SettingsDialog`), and automatic/manual GitHub Releases **Update & Restart** (`AppUpdateService` + `AboutDialog`).
- Local and SFTP server-side **ZIP / Unzip** actions (toolbar buttons and right-click context menus in both Local and Remote panes) with atomic archive creation, Zip Slip & reparse-point blocking, and POSIX-safe shell quoting with `python3` fallback on remote SFTP hosts.

## Changed
- Default FTPS connections enforce TLS 1.2+ and validate server certificates unless explicitly opted in per site.
- Credential key storage uses Windows DPAPI (or optional Master Password key wrapping) while retaining AES-256-GCM credential encryption.
- Local and remote create/rename operations reject traversal paths and invalid names; downloads write to temporary `.winftp.part` files before atomic replacement.
- Window bounds, monitor-validated position, and maximized state persist across restarts in `data/window-state.json`.
- Split solution into `WinFTP.Core`, `WinFTP.App`, and `WinFTP.Core.Tests`, and migrated all 51 embedded UI icons to Hugeicons Stroke Rounded rendered via `HugeIcon`.
- Streamlined Quick Connect action buttons (`Connect`, `Disconnect`, `Terminal`, `Save`) into compact icon + tooltip controls and disabled `Connect` while a session is active.

## Fixed
- Replaced the unavailable `Get-FileHash` dependency with .NET SHA256 APIs in the publisher script.
- Prevented transfer lock cancellation from leaving the transfer state permanently active.
- Preserved `data/sites.json` on I/O or JSON parse failures by surfacing an explicit load error with a retry action instead of silently resetting to an empty list and risking overwrite.
- Preserved volume root separators (e.g., `C:\`) during canonical/reparse-point validation so valid downloads to a drive root are not rejected as traversal.
- Serialized concurrent cross-batch and retried transfers targeting the same destination path via `TransferTargetCoordinator` (including conflict-rename target reservation) to prevent silent overwrites.
- Fixed Transfer Queue `ProgressBar` overflowing onto adjacent file name and size columns by overriding FluentTheme's default `MinWidth` and clipping bounds.
- Fixed hover icon contrast on `Disconnect` and `Open Portable SSH Terminal` buttons by letting `HugeIcon` inherit `Foreground` on dark-tinted hover states.

## Security
- Validated remote download entry names and canonical destination paths to prevent path traversal outside the target local directory in both transfer queuing and FTP/SFTP download clients.
- Blocked local symlink/junction (reparse point) escapes under download target directories, skipped remote symbolic links with cycle detection and max recursion depth (`64`), and rejected remote names that alter under normalization or collide case-insensitively on Windows.
- Enforced mandatory fail-closed SHA-256 checksum verification (64-character hex validation and automatic cleanup on failure) before staging portable self-updates.
