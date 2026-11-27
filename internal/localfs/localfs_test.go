package localfs

import (
	"path/filepath"
	"testing"
)

func TestLocalFSOperations(t *testing.T) {
	root := t.TempDir()
	sub := filepath.Join(root, "alpha", "beta")
	if err := Mkdir(sub); err != nil {
		t.Fatalf("Mkdir failed: %v", err)
	}

	fPath := filepath.Join(sub, "hello.txt")
	if err := CreateEmptyFile(fPath); err != nil {
		t.Fatalf("CreateEmptyFile failed: %v", err)
	}
	if err := WriteText(fPath, "winftp-test-content"); err != nil {
		t.Fatalf("WriteText failed: %v", err)
	}

	txt, err := ReadText(fPath, 1024*1024)
	if err != nil || txt != "winftp-test-content" {
		t.Fatalf("ReadText mismatch: %q, err=%v", txt, err)
	}

	renamed := filepath.Join(sub, "renamed.txt")
	if err := Rename(fPath, renamed); err != nil {
		t.Fatalf("Rename failed: %v", err)
	}

	entries, err := ListDir(sub, true)
	if err != nil || len(entries) != 1 || entries[0].Name != "renamed.txt" {
		t.Fatalf("ListDir unexpected: %+v, err=%v", entries, err)
	}

	if err := Delete([]string{filepath.Join(root, "alpha")}); err != nil {
		t.Fatalf("Delete failed: %v", err)
	}

	entriesAfter, err := ListDir(root, true)
	if err != nil || len(entriesAfter) != 0 {
		t.Fatalf("expected empty root after delete, got %+v", entriesAfter)
	}
}
