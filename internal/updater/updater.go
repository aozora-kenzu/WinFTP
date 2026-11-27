package updater

import (
	"archive/zip"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"
)

var (
	CurrentVersion  = "1.0.0"
	GitHubOwnerRepo = "aozora-kenzu/WinFTP"
	GitHubRepoURL   = "https://github.com/aozora-kenzu/WinFTP"
)

type AppInfo struct {
	Version    string `json:"version"`
	Developer  string `json:"developer"`
	Email      string `json:"email"`
	Website    string `json:"website"`
	Telegram   string `json:"telegram"`
	GitHubRepo string `json:"githubRepo"`
	License    string `json:"license"`
	BuiltWith  string `json:"builtWith"`
	AppFolder  string `json:"appFolder"`
	DataFolder string `json:"dataFolder"`
}

type UpdateCheckResult struct {
	CurrentVersion  string `json:"currentVersion"`
	LatestVersion   string `json:"latestVersion"`
	UpdateAvailable bool   `json:"updateAvailable"`
	ReleaseURL      string `json:"releaseUrl"`
	ReleaseNotes    string `json:"releaseNotes"`
	AssetName       string `json:"assetName"`
	AssetURL        string `json:"assetUrl"`
	AssetSize       int64  `json:"assetSize"`
	PublishedAt     string `json:"publishedAt"`
	CheckedAt       string `json:"checkedAt"`
	Status          string `json:"status"` // "up_to_date", "update_available", "no_release", "error"
	Message         string `json:"message"`
}

type UpdateProgressEvent struct {
	Stage           string `json:"stage"` // "downloading", "extracting", "verifying", "applying", "restarting", "error"
	Percent         int    `json:"percent"`
	DownloadedBytes int64  `json:"downloadedBytes"`
	TotalBytes      int64  `json:"totalBytes"`
	Message         string `json:"message"`
}

type githubAsset struct {
	Name               string `json:"name"`
	BrowserDownloadURL string `json:"browser_download_url"`
	Size               int64  `json:"size"`
}

type githubRelease struct {
	TagName     string        `json:"tag_name"`
	Name        string        `json:"name"`
	HTMLURL     string        `json:"html_url"`
	Body        string        `json:"body"`
	PublishedAt string        `json:"published_at"`
	Prerelease  bool          `json:"prerelease"`
	Draft       bool          `json:"draft"`
	Assets      []githubAsset `json:"assets"`
}

type Updater struct {
	apiBaseURL   string
	httpClient   *http.Client
	dataDir      string
	emitProgress func(UpdateProgressEvent)
	minExeBytes  int64
}

func NewUpdater(dataDir string, emitProgress func(UpdateProgressEvent)) *Updater {
	return &Updater{
		apiBaseURL:   "https://api.github.com",
		httpClient:   &http.Client{Timeout: 20 * time.Second},
		dataDir:      dataDir,
		emitProgress: emitProgress,
		minExeBytes:  100 * 1024,
	}
}

func (u *Updater) GetAppInfo() AppInfo {
	appFolder := ""
	if exe, err := os.Executable(); err == nil && exe != "" {
		appFolder = filepath.Dir(exe)
	} else if wd, err := os.Getwd(); err == nil {
		appFolder = wd
	}
	return AppInfo{
		Version:    formatVersionTag(CurrentVersion),
		Developer:  "AKZ Team",
		Email:      "aozora@botsec.dev",
		Website:    "https://botsec.dev",
		Telegram:   "https://t.me/AozoraKZ",
		GitHubRepo: GitHubRepoURL,
		License:    "MIT License (Copyright © 2026 AKZ Team)",
		BuiltWith:  "Go + Wails v2 + React + TypeScript",
		AppFolder:  appFolder,
		DataFolder: u.dataDir,
	}
}

func (u *Updater) emit(ev UpdateProgressEvent) {
	if u.emitProgress != nil {
		u.emitProgress(ev)
	}
}

func (u *Updater) CheckForUpdate(ctx context.Context) UpdateCheckResult {
	nowStr := time.Now().Format("15:04:05")
	curTag := formatVersionTag(CurrentVersion)
	res := UpdateCheckResult{
		CurrentVersion: curTag,
		ReleaseURL:     GitHubRepoURL + "/releases",
		CheckedAt:      nowStr,
	}

	url := strings.TrimRight(u.apiBaseURL, "/") + "/repos/" + GitHubOwnerRepo + "/releases/latest"
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
	if err != nil {
		res.Status = "error"
		res.Message = fmt.Sprintf("Failed to create request: %v", err)
		return res
	}
	req.Header.Set("User-Agent", "WinFTP/"+strings.TrimPrefix(CurrentVersion, "v"))
	req.Header.Set("Accept", "application/vnd.github+json")

	resp, err := u.httpClient.Do(req)
	if err != nil {
		res.Status = "error"
		res.Message = fmt.Sprintf("Unable to reach GitHub: %v", err)
		return res
	}
	defer resp.Body.Close()

	if resp.StatusCode == http.StatusNotFound {
		res.Status = "no_release"
		res.LatestVersion = curTag
		res.UpdateAvailable = false
		res.Message = fmt.Sprintf("WinFTP %s is up to date (no GitHub releases published yet)", curTag)
		return res
	}

	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		res.Status = "error"
		res.Message = fmt.Sprintf("GitHub API returned HTTP %d", resp.StatusCode)
		return res
	}

	var rel githubRelease
	if err := json.NewDecoder(io.LimitReader(resp.Body, 2*1024*1024)).Decode(&rel); err != nil {
		res.Status = "error"
		res.Message = fmt.Sprintf("Invalid GitHub release payload: %v", err)
		return res
	}

	latestTag := formatVersionTag(rel.TagName)
	if rel.HTMLURL != "" {
		res.ReleaseURL = rel.HTMLURL
	}
	res.LatestVersion = latestTag
	res.ReleaseNotes = rel.Body
	res.PublishedAt = rel.PublishedAt

	if CompareSemver(latestTag, curTag) > 0 {
		res.UpdateAvailable = true
		res.Status = "update_available"
		if asset, ok := selectWindowsAsset(rel.Assets); ok {
			res.AssetName = asset.Name
			res.AssetURL = asset.BrowserDownloadURL
			res.AssetSize = asset.Size
		}
		res.Message = fmt.Sprintf("New version %s is available!", latestTag)
	} else {
		res.UpdateAvailable = false
		res.Status = "up_to_date"
		res.Message = fmt.Sprintf("WinFTP %s is up to date", curTag)
	}
	return res
}

func (u *Updater) DownloadAndPrepareBinary(ctx context.Context, assetURL, assetName, targetExePath string) (string, error) {
	if strings.TrimSpace(assetURL) == "" {
		return "", errors.New("release download URL is empty")
	}
	if strings.TrimSpace(targetExePath) == "" {
		return "", errors.New("target executable path is empty")
	}

	dlClient := &http.Client{Timeout: 5 * time.Minute}
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, assetURL, nil)
	if err != nil {
		return "", err
	}
	req.Header.Set("User-Agent", "WinFTP/"+strings.TrimPrefix(CurrentVersion, "v"))

	u.emit(UpdateProgressEvent{Stage: "downloading", Percent: 0, Message: "Downloading update..."})
	resp, err := dlClient.Do(req)
	if err != nil {
		u.emit(UpdateProgressEvent{Stage: "error", Message: err.Error()})
		return "", err
	}
	defer resp.Body.Close()

	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		err := fmt.Errorf("download failed with HTTP %d", resp.StatusCode)
		u.emit(UpdateProgressEvent{Stage: "error", Message: err.Error()})
		return "", err
	}

	stagedPath := targetExePath + ".new"
	isZip := strings.HasSuffix(strings.ToLower(assetName), ".zip") || strings.HasSuffix(strings.ToLower(assetURL), ".zip")
	downloadPath := stagedPath
	if isZip {
		downloadPath = targetExePath + ".download.zip"
	}

	outFile, err := os.OpenFile(downloadPath, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o755)
	if err != nil {
		return "", err
	}

	total := resp.ContentLength
	var downloaded int64
	buf := make([]byte, 64*1024)
	lastEmit := time.Now()

	for {
		if ctx.Err() != nil {
			_ = outFile.Close()
			_ = os.Remove(downloadPath)
			return "", ctx.Err()
		}
		n, readErr := resp.Body.Read(buf)
		if n > 0 {
			if _, wErr := outFile.Write(buf[:n]); wErr != nil {
				_ = outFile.Close()
				_ = os.Remove(downloadPath)
				return "", wErr
			}
			downloaded += int64(n)
			if time.Since(lastEmit) >= 100*time.Millisecond {
				lastEmit = time.Now()
				pct := 0
				if total > 0 {
					pct = int((downloaded * 100) / total)
					if pct > 100 {
						pct = 100
					}
				}
				u.emit(UpdateProgressEvent{
					Stage:           "downloading",
					Percent:         pct,
					DownloadedBytes: downloaded,
					TotalBytes:      total,
					Message:         "Downloading update...",
				})
			}
		}
		if readErr == io.EOF {
			break
		}
		if readErr != nil {
			_ = outFile.Close()
			_ = os.Remove(downloadPath)
			return "", readErr
		}
	}
	if err := outFile.Close(); err != nil {
		_ = os.Remove(downloadPath)
		return "", err
	}

	if isZip {
		u.emit(UpdateProgressEvent{Stage: "extracting", Percent: 100, DownloadedBytes: downloaded, TotalBytes: total, Message: "Extracting WinFTP binary..."})
		if err := extractExeFromZip(downloadPath, stagedPath); err != nil {
			_ = os.Remove(downloadPath)
			_ = os.Remove(stagedPath)
			return "", err
		}
		_ = os.Remove(downloadPath)
	}

	u.emit(UpdateProgressEvent{Stage: "verifying", Percent: 100, DownloadedBytes: downloaded, TotalBytes: total, Message: "Verifying Windows executable..."})
	if err := verifyPEExecutable(stagedPath, u.minExeBytes); err != nil {
		_ = os.Remove(stagedPath)
		return "", err
	}

	return stagedPath, nil
}

func extractExeFromZip(zipPath, outExePath string) error {
	zr, err := zip.OpenReader(zipPath)
	if err != nil {
		return fmt.Errorf("open update archive: %w", err)
	}
	defer zr.Close()

	var chosen *zip.File
	for _, f := range zr.File {
		if f.FileInfo().IsDir() {
			continue
		}
		lower := strings.ToLower(filepath.Base(f.Name))
		if strings.HasSuffix(lower, ".exe") {
			if strings.Contains(lower, "winftp") {
				chosen = f
				break
			}
			if chosen == nil {
				chosen = f
			}
		}
	}
	if chosen == nil {
		return errors.New("no .exe binary found inside release archive")
	}

	rc, err := chosen.Open()
	if err != nil {
		return err
	}
	defer rc.Close()

	out, err := os.OpenFile(outExePath, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o755)
	if err != nil {
		return err
	}
	if _, err := io.Copy(out, rc); err != nil {
		_ = out.Close()
		return err
	}
	return out.Close()
}

func verifyPEExecutable(exePath string, minBytes int64) error {
	info, err := os.Stat(exePath)
	if err != nil {
		return err
	}
	if info.Size() < minBytes {
		return fmt.Errorf("downloaded file too small (%d bytes)", info.Size())
	}
	f, err := os.Open(exePath)
	if err != nil {
		return err
	}
	defer f.Close()
	hdr := make([]byte, 2)
	if _, err := io.ReadFull(f, hdr); err != nil {
		return err
	}
	if hdr[0] != 'M' || hdr[1] != 'Z' {
		return errors.New("downloaded file is not a valid Windows PE executable")
	}
	return nil
}

func selectWindowsAsset(assets []githubAsset) (githubAsset, bool) {
	var bestExe *githubAsset
	var bestZip *githubAsset
	for i := range assets {
		a := &assets[i]
		lower := strings.ToLower(a.Name)
		if strings.HasSuffix(lower, ".exe") && !strings.Contains(lower, "installer") && !strings.Contains(lower, "setup") {
			if bestExe == nil || strings.Contains(lower, "winftp") || strings.Contains(lower, "amd64") {
				bestExe = a
			}
		} else if strings.HasSuffix(lower, ".exe") && bestExe == nil {
			bestExe = a
		} else if strings.HasSuffix(lower, ".zip") {
			if bestZip == nil || strings.Contains(lower, "win") || strings.Contains(lower, "amd64") {
				bestZip = a
			}
		}
	}
	if bestExe != nil {
		return *bestExe, true
	}
	if bestZip != nil {
		return *bestZip, true
	}
	return githubAsset{}, false
}

func formatVersionTag(v string) string {
	trimmed := strings.TrimSpace(v)
	if trimmed == "" {
		return "v1.0.0"
	}
	if strings.HasPrefix(trimmed, "v") || strings.HasPrefix(trimmed, "V") {
		return "v" + trimmed[1:]
	}
	return "v" + trimmed
}

// CompareSemver returns 1 if a > b, -1 if a < b, 0 if equal.
func CompareSemver(a, b string) int {
	pa, preA := parseSemver(a)
	pb, preB := parseSemver(b)
	for i := 0; i < 3; i++ {
		if pa[i] > pb[i] {
			return 1
		}
		if pa[i] < pb[i] {
			return -1
		}
	}
	if preA == "" && preB != "" {
		return 1
	}
	if preA != "" && preB == "" {
		return -1
	}
	if preA > preB {
		return 1
	}
	if preA < preB {
		return -1
	}
	return 0
}

func parseSemver(v string) ([3]int, string) {
	var parts [3]int
	clean := strings.TrimSpace(v)
	clean = strings.TrimPrefix(clean, "v")
	clean = strings.TrimPrefix(clean, "V")
	if idx := strings.IndexByte(clean, '+'); idx >= 0 {
		clean = clean[:idx]
	}
	pre := ""
	if idx := strings.IndexByte(clean, '-'); idx >= 0 {
		pre = clean[idx+1:]
		clean = clean[:idx]
	}
	segs := strings.Split(clean, ".")
	for i := 0; i < 3 && i < len(segs); i++ {
		n, _ := strconv.Atoi(segs[i])
		parts[i] = n
	}
	return parts, pre
}
