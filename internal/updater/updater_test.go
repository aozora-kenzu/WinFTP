package updater

import (
	"archive/zip"
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
)

func TestCompareSemver(t *testing.T) {
	cases := []struct {
		a, b string
		want int
	}{
		{"v1.0.0", "1.0.0", 0},
		{"v1.1.0", "v1.0.0", 1},
		{"v1.0.1", "v1.0.0", 1},
		{"v2.0.0", "v1.9.9", 1},
		{"v1.0.0", "v1.0.1", -1},
		{"v1.2.0-beta.1", "v1.2.0", -1},
		{"v1.2.0", "v1.2.0-beta.1", 1},
	}
	for _, tc := range cases {
		if got := CompareSemver(tc.a, tc.b); got != tc.want {
			t.Errorf("CompareSemver(%q, %q) = %d, want %d", tc.a, tc.b, got, tc.want)
		}
	}
}

func TestCheckForUpdateAndDownloads(t *testing.T) {
	var serverURL string
	fakePE := append([]byte("MZ"), make([]byte, 256)...)

	zipBufPath := filepath.Join(t.TempDir(), "release.zip")
	zf, err := os.Create(zipBufPath)
	if err != nil {
		t.Fatal(err)
	}
	zw := zip.NewWriter(zf)
	w, err := zw.Create("WinFTP.exe")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := w.Write(fakePE); err != nil {
		t.Fatal(err)
	}
	_ = zw.Close()
	_ = zf.Close()
	zipBytes, err := os.ReadFile(zipBufPath)
	if err != nil {
		t.Fatal(err)
	}

	mode := "update_exe"
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/repos/aozora-kenzu/WinFTP/releases/latest":
			switch mode {
			case "no_release":
				w.WriteHeader(http.StatusNotFound)
			case "up_to_date":
				_ = json.NewEncoder(w).Encode(githubRelease{
					TagName: "v1.0.0",
					HTMLURL: serverURL + "/rel",
				})
			case "update_exe":
				_ = json.NewEncoder(w).Encode(githubRelease{
					TagName: "v1.2.0",
					HTMLURL: serverURL + "/rel",
					Body:    "New features",
					Assets: []githubAsset{
						{Name: "WinFTP-windows-amd64.exe", BrowserDownloadURL: serverURL + "/dl/WinFTP.exe", Size: int64(len(fakePE))},
					},
				})
			}
		case "/dl/WinFTP.exe":
			_, _ = w.Write(fakePE)
		case "/dl/WinFTP.zip":
			_, _ = w.Write(zipBytes)
		case "/dl/bad.exe":
			_, _ = w.Write([]byte("<html>not an exe</html>"))
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	defer srv.Close()
	serverURL = srv.URL

	u := NewUpdater(t.TempDir(), nil)
	u.apiBaseURL = srv.URL
	u.minExeBytes = 10

	res := u.CheckForUpdate(context.Background())
	if !res.UpdateAvailable || res.Status != "update_available" || res.AssetName != "WinFTP-windows-amd64.exe" {
		t.Fatalf("unexpected update result: %+v", res)
	}

	mode = "up_to_date"
	res2 := u.CheckForUpdate(context.Background())
	if res2.UpdateAvailable || res2.Status != "up_to_date" {
		t.Fatalf("expected up_to_date, got %+v", res2)
	}

	mode = "no_release"
	res3 := u.CheckForUpdate(context.Background())
	if res3.UpdateAvailable || res3.Status != "no_release" {
		t.Fatalf("expected no_release, got %+v", res3)
	}

	// Test direct .exe download + PE check
	targetExe := filepath.Join(t.TempDir(), "WinFTP.exe")
	staged, err := u.DownloadAndPrepareBinary(context.Background(), srv.URL+"/dl/WinFTP.exe", "WinFTP.exe", targetExe)
	if err != nil {
		t.Fatalf("DownloadAndPrepareBinary exe failed: %v", err)
	}
	if _, err := os.Stat(staged); err != nil {
		t.Fatalf("expected staged exe to exist: %v", err)
	}

	// Test .zip extraction + PE check
	targetExe2 := filepath.Join(t.TempDir(), "WinFTP.exe")
	staged2, err := u.DownloadAndPrepareBinary(context.Background(), srv.URL+"/dl/WinFTP.zip", "WinFTP.zip", targetExe2)
	if err != nil {
		t.Fatalf("DownloadAndPrepareBinary zip failed: %v", err)
	}
	if _, err := os.Stat(staged2); err != nil {
		t.Fatalf("expected staged zip exe to exist: %v", err)
	}

	// Test invalid PE rejection
	targetExe3 := filepath.Join(t.TempDir(), "WinFTP.exe")
	if _, err := u.DownloadAndPrepareBinary(context.Background(), srv.URL+"/dl/bad.exe", "bad.exe", targetExe3); err == nil {
		t.Fatal("expected error for non-PE payload")
	}
}
