//go:build windows

package localfs

import (
	"path/filepath"
	"strings"
	"syscall"
)

func isHiddenWindows(fullPath, name string) bool {
	if strings.HasPrefix(name, ".") {
		return true
	}
	p, err := syscall.UTF16PtrFromString(filepath.Clean(fullPath))
	if err != nil {
		return false
	}
	attrs, err := syscall.GetFileAttributes(p)
	if err != nil {
		return false
	}
	return attrs&syscall.FILE_ATTRIBUTE_HIDDEN != 0
}
