package main

import (
	"context"
	"errors"
	"fmt"
	"os"
	"strconv"
	"sync"
	"time"

	"github.com/google/uuid"
	"github.com/wailsapp/wails/v2/pkg/runtime"

	"winftp/internal/localfs"
	"winftp/internal/protocol"
	"winftp/internal/session"
	"winftp/internal/storage"
	"winftp/internal/terminal"
	"winftp/internal/transfer"
	"winftp/internal/updater"
)

type LogEntry struct {
	ID        string `json:"id"`
	Timestamp string `json:"timestamp"`
	SessionID string `json:"sessionId"`
	Level     string `json:"level"`
	Message   string `json:"message"`
}

type HostKeyVerifyRequest struct {
	RequestID      string `json:"requestId"`
	Host           string `json:"host"`
	Port           int    `json:"port"`
	KeyType        string `json:"keyType"`
	Fingerprint    string `json:"fingerprint"`
	Status         string `json:"status"` // "unknown" or "mismatch"
	OldFingerprint string `json:"oldFingerprint"`
}

type hostKeyDecision struct {
	Trust    bool
	Remember bool
}

type ConnectRequest struct {
	SiteID           string `json:"siteId"`
	Name             string `json:"name"`
	Color            string `json:"color"`
	Protocol         string `json:"protocol"`
	Host             string `json:"host"`
	Port             int    `json:"port"`
	Username         string `json:"username"`
	Password         string `json:"password"`
	AuthType         string `json:"authType"`
	PrivateKeyPath   string `json:"privateKeyPath"`
	Passphrase       string `json:"passphrase"`
	RemotePath       string `json:"remotePath"`
	AllowInsecureTLS bool   `json:"allowInsecureTls"`
	PassiveMode      bool   `json:"passiveMode"`
	TimeoutSec       int    `json:"timeoutSec"`
}

type DeleteRemoteItem struct {
	Path  string `json:"path"`
	IsDir bool   `json:"isDir"`
}

type App struct {
	ctx        context.Context
	vault      *storage.VaultStore
	settings   *storage.SettingsStore
	knownHosts *storage.KnownHostsStore
	sessions   *session.Manager
	transfers  *transfer.Manager
	terminals  *terminal.Manager
	updater    *updater.Updater

	hkMu      sync.Mutex
	hkPrompts map[string]chan hostKeyDecision
}

func NewApp() *App {
	dataDir, isPortable := storage.ResolveDataDir()
	vault := storage.NewVaultStore(dataDir, isPortable)
	_ = vault.Init()

	settings := storage.NewSettingsStore(dataDir)
	_ = settings.Load()

	knownHosts := storage.NewKnownHostsStore(dataDir)
	_ = knownHosts.Load()

	app := &App{
		vault:      vault,
		settings:   settings,
		knownHosts: knownHosts,
		hkPrompts:  make(map[string]chan hostKeyDecision),
	}

	app.sessions = session.NewManager(
		knownHosts,
		settings,
		app.promptHostKey,
		app.emitLog,
	)

	app.transfers = transfer.NewManager(
		app.sessions,
		settings,
		func(jobs []transfer.TransferJob) {
			if app.ctx != nil {
				runtime.EventsEmit(app.ctx, "transfer:update", jobs)
			}
		},
		func(req transfer.ConflictRequest) {
			if app.ctx != nil {
				runtime.EventsEmit(app.ctx, "transfer:conflict", req)
			}
		},
		func(sessionId string) {
			if app.ctx != nil {
				runtime.EventsEmit(app.ctx, "session:refresh", sessionId)
			}
		},
		app.emitLog,
	)

	app.terminals = terminal.NewManager(
		func(ev terminal.TerminalDataEvent) {
			if app.ctx != nil {
				runtime.EventsEmit(app.ctx, "terminal:data", ev)
			}
		},
		func(ev terminal.TerminalClosedEvent) {
			if app.ctx != nil {
				runtime.EventsEmit(app.ctx, "terminal:closed", ev)
			}
		},
		app.emitLog,
	)

	app.updater = updater.NewUpdater(dataDir, func(ev updater.UpdateProgressEvent) {
		if app.ctx != nil {
			runtime.EventsEmit(app.ctx, "updater:progress", ev)
		}
	})

	return app
}

func (a *App) startup(ctx context.Context) {
	a.ctx = ctx
	// Ensure at least one initial tab exists
	if len(a.sessions.ListSessions()) == 0 {
		a.sessions.CreateTab(localfs.HomeDir())
	}
}

func (a *App) shutdown(ctx context.Context) {
	if a.terminals != nil {
		a.terminals.CloseAll()
	}
	if a.transfers != nil {
		a.transfers.Stop()
	}
	if a.sessions != nil {
		a.sessions.CloseAll()
	}
}

func (a *App) emitLog(sessionId, level, message string) {
	if a.ctx == nil {
		return
	}
	entry := LogEntry{
		ID:        uuid.NewString(),
		Timestamp: time.Now().Format("15:04:05"),
		SessionID: sessionId,
		Level:     level,
		Message:   message,
	}
	runtime.EventsEmit(a.ctx, "app:log", entry)
}

func (a *App) promptHostKey(ctx context.Context, host string, port int, keyType, fingerprint, status, oldFingerprint string) (bool, bool, error) {
	if a.ctx == nil {
		return false, false, errors.New("application context unavailable")
	}
	reqID := uuid.NewString()
	ch := make(chan hostKeyDecision, 1)

	a.hkMu.Lock()
	a.hkPrompts[reqID] = ch
	a.hkMu.Unlock()

	runtime.EventsEmit(a.ctx, "hostkey:verify", HostKeyVerifyRequest{
		RequestID:      reqID,
		Host:           host,
		Port:           port,
		KeyType:        keyType,
		Fingerprint:    fingerprint,
		Status:         status,
		OldFingerprint: oldFingerprint,
	})

	defer func() {
		a.hkMu.Lock()
		delete(a.hkPrompts, reqID)
		a.hkMu.Unlock()
	}()

	select {
	case <-ctx.Done():
		return false, false, ctx.Err()
	case dec := <-ch:
		return dec.Trust, dec.Remember, nil
	}
}

// --- Window controls ---

func (a *App) WindowMinimize() {
	runtime.WindowMinimise(a.ctx)
}

func (a *App) WindowToggleMaximize() {
	runtime.WindowToggleMaximise(a.ctx)
}

func (a *App) WindowClose() {
	runtime.Quit(a.ctx)
}

func (a *App) WindowIsMaximized() bool {
	return runtime.WindowIsMaximised(a.ctx)
}

// --- Vault & Sites ---

func (a *App) GetVaultStatus() storage.VaultStatus {
	return a.vault.Status()
}

func (a *App) UnlockVault(password string) error {
	return a.vault.Unlock(password)
}

func (a *App) LockVault() error {
	return a.vault.Lock()
}

func (a *App) SetMasterPassword(password string) error {
	return a.vault.SetMasterPassword(password)
}

func (a *App) ChangeMasterPassword(oldPassword, newPassword string) error {
	return a.vault.ChangeMasterPassword(oldPassword, newPassword)
}

func (a *App) RemoveMasterPassword(oldPassword string) error {
	return a.vault.RemoveMasterPassword(oldPassword)
}

func (a *App) ListSites() ([]storage.SiteProfile, error) {
	return a.vault.ListSites()
}

func (a *App) SaveSite(site storage.SiteProfile) (storage.SiteProfile, error) {
	return a.vault.SaveSite(site)
}

func (a *App) DeleteSite(id string) error {
	return a.vault.DeleteSite(id)
}

func (a *App) ExportSites(includeSecrets bool) (string, error) {
	jsonText, err := a.vault.ExportJSON(includeSecrets)
	if err != nil {
		return "", err
	}
	savePath, err := runtime.SaveFileDialog(a.ctx, runtime.SaveDialogOptions{
		Title:           "Export WinFTP Server Profiles",
		DefaultFilename: "winftp-sites.json",
		Filters: []runtime.FileFilter{
			{DisplayName: "JSON Files (*.json)", Pattern: "*.json"},
		},
	})
	if err != nil || savePath == "" {
		return "", err
	}
	if err := os.WriteFile(savePath, []byte(jsonText), 0o600); err != nil {
		return "", err
	}
	return savePath, nil
}

func (a *App) ImportSites() (int, error) {
	openPath, err := runtime.OpenFileDialog(a.ctx, runtime.OpenDialogOptions{
		Title: "Import WinFTP Server Profiles",
		Filters: []runtime.FileFilter{
			{DisplayName: "JSON Files (*.json)", Pattern: "*.json"},
		},
	})
	if err != nil || openPath == "" {
		return 0, err
	}
	raw, err := os.ReadFile(openPath)
	if err != nil {
		return 0, err
	}
	return a.vault.ImportJSON(string(raw))
}

// --- Settings & Known Hosts ---

func (a *App) GetSettings() storage.AppSettings {
	return a.settings.Get()
}

func (a *App) SaveSettings(cfg storage.AppSettings) (storage.AppSettings, error) {
	return a.settings.Save(cfg)
}

func (a *App) ListKnownHosts() []storage.KnownHostEntry {
	return a.knownHosts.List()
}

func (a *App) RemoveKnownHost(hostPort string) error {
	return a.knownHosts.Remove(hostPort)
}

func (a *App) ResolveHostKey(requestId string, trust, remember bool) error {
	a.hkMu.Lock()
	ch, ok := a.hkPrompts[requestId]
	a.hkMu.Unlock()
	if !ok {
		return errors.New("host key verification request not found")
	}
	select {
	case ch <- hostKeyDecision{Trust: trust, Remember: remember}:
	default:
	}
	return nil
}

// --- Sessions / Tabs ---

func (a *App) CreateTab(localDir string) session.SessionInfo {
	return a.sessions.CreateTab(localDir)
}

func (a *App) CloseTab(sessionId string) error {
	if a.terminals != nil {
		_ = a.terminals.Close(sessionId)
	}
	return a.sessions.CloseTab(sessionId)
}

func (a *App) ListTabs() []session.SessionInfo {
	return a.sessions.ListSessions()
}

func (a *App) ConnectTab(sessionId string, req ConnectRequest) (session.SessionInfo, error) {
	cfg := protocol.ConnectConfig{
		Protocol:         req.Protocol,
		Host:             req.Host,
		Port:             req.Port,
		Username:         req.Username,
		Password:         req.Password,
		AuthType:         req.AuthType,
		PrivateKeyPath:   req.PrivateKeyPath,
		Passphrase:       req.Passphrase,
		AllowInsecureTLS: req.AllowInsecureTLS,
		PassiveMode:      req.PassiveMode,
		TimeoutSec:       req.TimeoutSec,
	}

	// If connecting from a saved site and credentials were omitted in the request, hydrate from vault
	if req.SiteID != "" {
		if site, ok := a.vault.GetSite(req.SiteID); ok {
			if cfg.Password == "" {
				cfg.Password = site.Password
			}
			if cfg.Passphrase == "" {
				cfg.Passphrase = site.Passphrase
			}
			if cfg.PrivateKeyPath == "" {
				cfg.PrivateKeyPath = site.PrivateKeyPath
			}
		}
	}

	info, err := a.sessions.Connect(a.ctx, sessionId, cfg, req.SiteID, req.Name, req.Color, req.RemotePath)
	if err == nil && req.SiteID != "" {
		_ = a.vault.TouchLastConnected(req.SiteID)
	}
	return info, err
}

func (a *App) DisconnectTab(sessionId string) error {
	if a.terminals != nil {
		_ = a.terminals.Close(sessionId)
	}
	return a.sessions.Disconnect(sessionId)
}

// --- Remote File Operations ---

func (a *App) RemoteList(sessionId, remotePath string) ([]protocol.FileEntry, error) {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return nil, err
	}
	c, err := sess.Client()
	if err != nil {
		return nil, err
	}
	clean := protocol.CleanPosixPath(remotePath)
	entries, err := c.List(clean)
	if err != nil {
		return nil, err
	}
	sess.SetRemoteCwd(clean)
	if !a.settings.Get().ShowHiddenFiles {
		filtered := make([]protocol.FileEntry, 0, len(entries))
		for _, e := range entries {
			if len(e.Name) > 0 && e.Name[0] == '.' {
				continue
			}
			filtered = append(filtered, e)
		}
		return filtered, nil
	}
	return entries, nil
}

func (a *App) RemoteStat(sessionId, remotePath string) (*protocol.FileEntry, error) {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return nil, err
	}
	c, err := sess.Client()
	if err != nil {
		return nil, err
	}
	return c.Stat(remotePath)
}

func (a *App) RemoteMkdir(sessionId, remotePath string) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	return c.Mkdir(remotePath)
}

func (a *App) RemoteCreateFile(sessionId, remotePath string) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	return c.WriteSmallFile(a.ctx, remotePath, []byte{})
}

func (a *App) RemoteRename(sessionId, oldPath, newPath string) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	return c.Rename(oldPath, newPath)
}

func (a *App) RemoteDelete(sessionId string, items []DeleteRemoteItem) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	for _, item := range items {
		if err := c.Delete(item.Path, item.IsDir); err != nil {
			return err
		}
	}
	return nil
}

func (a *App) RemoteChmod(sessionId, remotePath, modeOctal string, recursive bool) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	parsed, err := strconv.ParseUint(modeOctal, 8, 32)
	if err != nil {
		return fmt.Errorf("invalid octal permissions %q: %w", modeOctal, err)
	}
	return c.Chmod(remotePath, uint32(parsed), recursive)
}

func (a *App) RemoteReadText(sessionId, remotePath string) (string, error) {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return "", err
	}
	c, err := sess.Client()
	if err != nil {
		return "", err
	}
	b, err := c.ReadSmallFile(a.ctx, remotePath, 2*1024*1024)
	if err != nil {
		return "", err
	}
	return string(b), nil
}

func (a *App) RemoteWriteText(sessionId, remotePath, content string) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	c, err := sess.Client()
	if err != nil {
		return err
	}
	err = c.WriteSmallFile(a.ctx, remotePath, []byte(content))
	if err == nil {
		a.emitLog(sessionId, "INFO", fmt.Sprintf("Saved remote file %s", remotePath))
	}
	return err
}

// --- Local File Operations ---

func (a *App) LocalDrives() []localfs.DriveInfo {
	return localfs.ListDrives()
}

func (a *App) LocalHomeDir() string {
	return localfs.HomeDir()
}

func (a *App) LocalList(dirPath string) ([]protocol.FileEntry, error) {
	return localfs.ListDir(dirPath, a.settings.Get().ShowHiddenFiles)
}

func (a *App) LocalMkdir(dirPath string) error {
	return localfs.Mkdir(dirPath)
}

func (a *App) LocalCreateFile(filePath string) error {
	return localfs.CreateEmptyFile(filePath)
}

func (a *App) LocalRename(oldPath, newPath string) error {
	return localfs.Rename(oldPath, newPath)
}

func (a *App) LocalDelete(paths []string) error {
	return localfs.Delete(paths)
}

func (a *App) LocalReveal(targetPath string) error {
	return localfs.RevealInExplorer(targetPath)
}

func (a *App) LocalReadText(filePath string) (string, error) {
	return localfs.ReadText(filePath, 2*1024*1024)
}

func (a *App) LocalWriteText(filePath, content string) error {
	return localfs.WriteText(filePath, content)
}

// --- Transfers ---

func (a *App) EnqueueUploads(sessionId string, localPaths []string, remoteDir string) (int, error) {
	return a.transfers.EnqueueUploads(sessionId, localPaths, remoteDir)
}

func (a *App) EnqueueDownloads(sessionId string, remotePaths []string, localDir string) (int, error) {
	return a.transfers.EnqueueDownloads(sessionId, remotePaths, localDir)
}

func (a *App) ListTransfers() []transfer.TransferJob {
	return a.transfers.ListJobs()
}

func (a *App) CancelTransfer(jobId string) {
	a.transfers.Cancel(jobId)
}

func (a *App) RetryTransfer(jobId string) {
	a.transfers.Retry(jobId)
}

func (a *App) CancelAllTransfers() {
	a.transfers.CancelAll()
}

func (a *App) ClearCompletedTransfers() {
	a.transfers.ClearCompleted()
}

func (a *App) ResolveConflict(conflictId, action string, applyToAll bool) error {
	return a.transfers.ResolveConflict(conflictId, action, applyToAll)
}

// --- Native File Pickers ---

func (a *App) PickPrivateKeyFile() (string, error) {
	return runtime.OpenFileDialog(a.ctx, runtime.OpenDialogOptions{
		Title: "Select SSH Private Key",
		Filters: []runtime.FileFilter{
			{DisplayName: "All Files (*.*)", Pattern: "*.*"},
			{DisplayName: "Key Files (*.pem;*.key;*.ppk)", Pattern: "*.pem;*.key;*.ppk"},
		},
	})
}

func (a *App) PickLocalFolder(defaultDir string) (string, error) {
	return runtime.OpenDirectoryDialog(a.ctx, runtime.OpenDialogOptions{
		Title:            "Select Local Folder",
		DefaultDirectory: defaultDir,
	})
}

func (a *App) PickFilesToUpload() ([]string, error) {
	return runtime.OpenMultipleFilesDialog(a.ctx, runtime.OpenDialogOptions{
		Title: "Select Files to Upload",
	})
}

// --- SSH Terminal ---

func (a *App) TerminalOpen(sessionId string, cols, rows int, initialDir string) error {
	sess, err := a.sessions.GetSession(sessionId)
	if err != nil {
		return err
	}
	client, err := sess.Client()
	if err != nil {
		return err
	}
	sshCap, ok := client.(protocol.SSHCapable)
	if !ok {
		return errors.New("active connection does not support SSH terminal")
	}
	sshClient := sshCap.SSHClient()
	if sshClient == nil {
		return errors.New("SSH connection is not ready")
	}
	return a.terminals.Open(sessionId, sshClient, cols, rows, initialDir)
}

func (a *App) TerminalWrite(sessionId, data string) error {
	return a.terminals.Write(sessionId, data)
}

func (a *App) TerminalResize(sessionId string, cols, rows int) error {
	return a.terminals.Resize(sessionId, cols, rows)
}

func (a *App) TerminalClose(sessionId string) error {
	return a.terminals.Close(sessionId)
}

func (a *App) TerminalIsOpen(sessionId string) bool {
	return a.terminals.IsOpen(sessionId)
}

// --- App Info & Portable Self-Updater ---

func (a *App) GetAppInfo() updater.AppInfo {
	return a.updater.GetAppInfo()
}

func (a *App) CheckForUpdate() updater.UpdateCheckResult {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()
	return a.updater.CheckForUpdate(ctx)
}

func (a *App) DownloadAndApplyUpdate(assetURL, assetName string) error {
	exePath, err := os.Executable()
	if err != nil {
		return fmt.Errorf("resolve executable path: %w", err)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Minute)
	defer cancel()

	stagedPath, err := a.updater.DownloadAndPrepareBinary(ctx, assetURL, assetName, exePath)
	if err != nil {
		return err
	}

	if a.ctx != nil {
		runtime.EventsEmit(a.ctx, "updater:progress", updater.UpdateProgressEvent{
			Stage:   "restarting",
			Percent: 100,
			Message: "Applying update and restarting WinFTP...",
		})
	}

	if err := updater.ApplyAndRestart(stagedPath, exePath); err != nil {
		_ = os.Remove(stagedPath)
		return err
	}

	go func() {
		time.Sleep(150 * time.Millisecond)
		if a.ctx != nil {
			runtime.Quit(a.ctx)
		}
	}()
	return nil
}

func (a *App) OpenExternalURL(url string) {
	if a.ctx != nil && url != "" {
		runtime.BrowserOpenURL(a.ctx, url)
	}
}
