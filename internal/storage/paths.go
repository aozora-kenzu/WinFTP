package storage

import (
	"os"
	"path/filepath"
	"strings"
)

// ResolveDataDir determines the portable WinFTP.data directory alongside the executable.
// If running under go test or in a non-writable directory, it falls back to LocalAppData.
func ResolveDataDir() (string, bool) {
	exePath, err := os.Executable()
	if err == nil && exePath != "" {
		exeDir := filepath.Dir(exePath)
		baseName := strings.ToLower(filepath.Base(exePath))
		// Avoid creating WinFTP.data inside Go test temp binary folders unless intended
		if !strings.Contains(strings.ToLower(exeDir), "go-build") && !strings.HasSuffix(baseName, ".test.exe") {
			candidate := filepath.Join(exeDir, "WinFTP.data")
			if ensureWritableDir(candidate) {
				return candidate, true
			}
		}
	}

	localApp := os.Getenv("LOCALAPPDATA")
	if localApp == "" {
		if home, err := os.UserHomeDir(); err == nil {
			localApp = filepath.Join(home, "AppData", "Local")
		} else {
			localApp = os.TempDir()
		}
	}
	fallback := filepath.Join(localApp, "WinFTP", "WinFTP.data")
	_ = os.MkdirAll(fallback, 0o700)
	return fallback, false
}

func ensureWritableDir(dir string) bool {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return false
	}
	probe := filepath.Join(dir, ".write_probe")
	f, err := os.OpenFile(probe, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o600)
	if err != nil {
		return false
	}
	_ = f.Close()
	_ = os.Remove(probe)
	return true
}
