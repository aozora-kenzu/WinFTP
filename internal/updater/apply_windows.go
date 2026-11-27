//go:build windows

package updater

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
)

// ApplyAndRestart spawns a hidden PowerShell helper that waits for this process to exit,
// swaps targetExePath with stagedExePath (with .bak rollback safety), restarts WinFTP, and deletes itself.
func ApplyAndRestart(stagedExePath, targetExePath string) error {
	cleanTarget := filepath.Clean(targetExePath)
	cleanStaged := filepath.Clean(stagedExePath)

	if strings.Contains(strings.ToLower(cleanTarget), "go-build") {
		return fmt.Errorf("cannot self-update temporary go-run binary (%s)", cleanTarget)
	}

	pid := os.Getpid()
	scriptPath := filepath.Join(os.TempDir(), fmt.Sprintf("winftp-update-%d.ps1", pid))
	backupPath := cleanTarget + ".bak"
	workDir := filepath.Dir(cleanTarget)

	escapePS := func(s string) string {
		return strings.ReplaceAll(s, "'", "''")
	}

	script := fmt.Sprintf(`$ErrorActionPreference = 'Stop'
$targetPid = %d
$targetExe = '%s'
$stagedExe = '%s'
$backupExe = '%s'
$workDir = '%s'

for ($i = 0; $i -lt 60; $i++) {
    $proc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
    if (-not $proc) { break }
    Start-Sleep -Milliseconds 250
}

Start-Sleep -Milliseconds 300

$swapped = $false
for ($attempt = 0; $attempt -lt 12; $attempt++) {
    try {
        if (Test-Path -LiteralPath $backupExe) {
            Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path -LiteralPath $targetExe) {
            Move-Item -LiteralPath $targetExe -Destination $backupExe -Force
        }
        Move-Item -LiteralPath $stagedExe -Destination $targetExe -Force
        $swapped = $true
        break
    } catch {
        if ((-not (Test-Path -LiteralPath $targetExe)) -and (Test-Path -LiteralPath $backupExe)) {
            Move-Item -LiteralPath $backupExe -Destination $targetExe -Force -ErrorAction SilentlyContinue
        }
        Start-Sleep -Milliseconds 350
    }
}

if ($swapped) {
    Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue
    Start-Process -FilePath $targetExe -WorkingDirectory $workDir
}

Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
`, pid, escapePS(cleanTarget), escapePS(cleanStaged), escapePS(backupPath), escapePS(workDir))

	if err := os.WriteFile(scriptPath, []byte(script), 0o600); err != nil {
		return fmt.Errorf("write updater script: %w", err)
	}

	cmd := exec.Command(
		"powershell.exe",
		"-NoProfile",
		"-NonInteractive",
		"-WindowStyle", "Hidden",
		"-ExecutionPolicy", "Bypass",
		"-File", scriptPath,
	)
	cmd.SysProcAttr = &syscall.SysProcAttr{
		HideWindow: true,
	}
	if err := cmd.Start(); err != nil {
		_ = os.Remove(scriptPath)
		return fmt.Errorf("launch updater helper: %w", err)
	}
	return nil
}
