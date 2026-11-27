package transfer

import (
	"os"
	"path/filepath"
	"testing"
)

func TestNextUniqueLocalPath(t *testing.T) {
	dir := t.TempDir()
	orig := filepath.Join(dir, "report.txt")

	if err := os.WriteFile(orig, []byte("1"), 0o644); err != nil {
		t.Fatal(err)
	}
	cand1 := NextUniqueLocalPath(orig)
	if filepath.Base(cand1) != "report (1).txt" {
		t.Fatalf("expected report (1).txt, got %s", filepath.Base(cand1))
	}

	if err := os.WriteFile(cand1, []byte("2"), 0o644); err != nil {
		t.Fatal(err)
	}
	cand2 := NextUniqueLocalPath(orig)
	if filepath.Base(cand2) != "report (2).txt" {
		t.Fatalf("expected report (2).txt, got %s", filepath.Base(cand2))
	}
}

func TestNextUniqueRemotePath(t *testing.T) {
	existing := map[string]bool{
		"/var/www/app.env":     true,
		"/var/www/app (1).env": true,
	}
	got := NextUniqueRemotePath("/var/www/app.env", func(p string) bool {
		return existing[p]
	})
	if got != "/var/www/app (2).env" {
		t.Fatalf("expected /var/www/app (2).env, got %s", got)
	}
}
