package localfs

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"

	"winftp/internal/protocol"
)

type DriveInfo struct {
	Path string `json:"path"`
	Name string `json:"name"`
}

func ListDrives() []DriveInfo {
	var drives []DriveInfo
	for letter := 'A'; letter <= 'Z'; letter++ {
		p := fmt.Sprintf("%c:\\", letter)
		if _, err := os.Stat(p); err == nil {
			drives = append(drives, DriveInfo{
				Path: p,
				Name: fmt.Sprintf("%c:", letter),
			})
		}
	}
	return drives
}

func HomeDir() string {
	if h, err := os.UserHomeDir(); err == nil && h != "" {
		return filepath.Clean(h)
	}
	if wd, err := os.Getwd(); err == nil {
		return filepath.Clean(wd)
	}
	return `C:\`
}

func ListDir(dirPath string, showHidden bool) ([]protocol.FileEntry, error) {
	if dirPath == "" {
		dirPath = HomeDir()
	}
	cleanDir := filepath.Clean(dirPath)
	dirEntries, err := os.ReadDir(cleanDir)
	if err != nil {
		return nil, err
	}

	entries := make([]protocol.FileEntry, 0, len(dirEntries))
	for _, de := range dirEntries {
		name := de.Name()
		fullPath := filepath.Join(cleanDir, name)
		if !showHidden && isHiddenWindows(fullPath, name) {
			continue
		}
		info, err := de.Info()
		if err != nil {
			continue
		}
		isSymlink := de.Type()&os.ModeSymlink != 0
		isDir := de.IsDir()
		if isSymlink {
			if targetInfo, err := os.Stat(fullPath); err == nil {
				isDir = targetInfo.IsDir()
				if !isDir {
					info = targetInfo
				}
			}
		}

		mode := info.Mode()
		ext := ""
		if !isDir {
			ext = strings.TrimPrefix(strings.ToLower(filepath.Ext(name)), ".")
		}

		entries = append(entries, protocol.FileEntry{
			Name:        name,
			Path:        fullPath,
			Size:        info.Size(),
			IsDir:       isDir,
			IsSymlink:   isSymlink,
			ModTime:     info.ModTime().UTC().Format(time.RFC3339),
			ModTimeMs:   info.ModTime().UnixMilli(),
			Permissions: mode.String(),
			ModeOctal:   fmt.Sprintf("%04o", mode.Perm()),
			Extension:   ext,
		})
	}
	protocol.SortEntries(entries)
	return entries, nil
}

func Stat(targetPath string) (*protocol.FileEntry, error) {
	cleanPath := filepath.Clean(targetPath)
	info, err := os.Stat(cleanPath)
	if err != nil {
		return nil, err
	}
	isDir := info.IsDir()
	name := filepath.Base(cleanPath)
	ext := ""
	if !isDir {
		ext = strings.TrimPrefix(strings.ToLower(filepath.Ext(name)), ".")
	}
	return &protocol.FileEntry{
		Name:        name,
		Path:        cleanPath,
		Size:        info.Size(),
		IsDir:       isDir,
		ModTime:     info.ModTime().UTC().Format(time.RFC3339),
		ModTimeMs:   info.ModTime().UnixMilli(),
		Permissions: info.Mode().String(),
		ModeOctal:   fmt.Sprintf("%04o", info.Mode().Perm()),
		Extension:   ext,
	}, nil
}

func Mkdir(dirPath string) error {
	return os.MkdirAll(filepath.Clean(dirPath), 0o755)
}

func CreateEmptyFile(filePath string) error {
	clean := filepath.Clean(filePath)
	if err := os.MkdirAll(filepath.Dir(clean), 0o755); err != nil {
		return err
	}
	f, err := os.OpenFile(clean, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o644)
	if err != nil {
		return err
	}
	return f.Close()
}

func Rename(oldPath, newPath string) error {
	return os.Rename(filepath.Clean(oldPath), filepath.Clean(newPath))
}

func Delete(paths []string) error {
	for _, p := range paths {
		if p == "" {
			continue
		}
		if err := os.RemoveAll(filepath.Clean(p)); err != nil {
			return err
		}
	}
	return nil
}

func ReadText(filePath string, maxBytes int64) (string, error) {
	clean := filepath.Clean(filePath)
	info, err := os.Stat(clean)
	if err != nil {
		return "", err
	}
	if info.Size() > maxBytes {
		return "", fmt.Errorf("file size (%d bytes) exceeds editor limit (%d bytes)", info.Size(), maxBytes)
	}
	b, err := os.ReadFile(clean)
	if err != nil {
		return "", err
	}
	return string(b), nil
}

func WriteText(filePath string, content string) error {
	return os.WriteFile(filepath.Clean(filePath), []byte(content), 0o644)
}

func RevealInExplorer(targetPath string) error {
	clean := filepath.Clean(targetPath)
	return exec.Command("explorer.exe", "/select,"+clean).Start()
}
