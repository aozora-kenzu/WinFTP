package transfer

import (
	"context"
	"errors"
	"fmt"
	"os"
	"path"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"github.com/google/uuid"

	"winftp/internal/protocol"
	"winftp/internal/session"
	"winftp/internal/storage"
)

type TransferJob struct {
	ID               string  `json:"id"`
	BatchID          string  `json:"batchId"`
	SessionID        string  `json:"sessionId"`
	Direction        string  `json:"direction"` // "upload", "download"
	FileName         string  `json:"fileName"`
	LocalPath        string  `json:"localPath"`
	RemotePath       string  `json:"remotePath"`
	TotalBytes       int64   `json:"totalBytes"`
	TransferredBytes int64   `json:"transferredBytes"`
	SpeedBps         float64 `json:"speedBps"`
	EtaSeconds       int     `json:"etaSeconds"`
	Status           string  `json:"status"` // "queued", "active", "completed", "failed", "cancelled", "skipped"
	Error            string  `json:"error"`
	CreatedAt        string  `json:"createdAt"`
	UpdatedAt        string  `json:"updatedAt"`
}

type ConflictRequest struct {
	ConflictID    string `json:"conflictId"`
	JobID         string `json:"jobId"`
	Direction     string `json:"direction"`
	FileName      string `json:"fileName"`
	LocalPath     string `json:"localPath"`
	RemotePath    string `json:"remotePath"`
	SourceSize    int64  `json:"sourceSize"`
	SourceModTime string `json:"sourceModTime"`
	DestSize      int64  `json:"destSize"`
	DestModTime   string `json:"destModTime"`
}

type conflictResolution struct {
	Action     string
	ApplyToAll bool
}

type Manager struct {
	mu           sync.Mutex
	sessions     *session.Manager
	settings     *storage.SettingsStore
	jobs         []*TransferJob
	jobCancel    map[string]context.CancelFunc
	batchActions map[string]string // batchID -> action ("overwrite", "skip", "overwrite_newer", "rename")
	conflicts    map[string]chan conflictResolution

	emitUpdate   func([]TransferJob)
	emitConflict func(ConflictRequest)
	emitRefresh  func(sessionId string)
	logFn        func(sessionId, level, msg string)

	activeCount int
	notifyCh    chan struct{}
	stopCh      chan struct{}
}

func NewManager(
	sessions *session.Manager,
	settings *storage.SettingsStore,
	emitUpdate func([]TransferJob),
	emitConflict func(ConflictRequest),
	emitRefresh func(sessionId string),
	logFn func(sessionId, level, msg string),
) *Manager {
	m := &Manager{
		sessions:     sessions,
		settings:     settings,
		jobCancel:    make(map[string]context.CancelFunc),
		batchActions: make(map[string]string),
		conflicts:    make(map[string]chan conflictResolution),
		emitUpdate:   emitUpdate,
		emitConflict: emitConflict,
		emitRefresh:  emitRefresh,
		logFn:        logFn,
		notifyCh:     make(chan struct{}, 64),
		stopCh:       make(chan struct{}),
	}
	go m.dispatchLoop()
	return m
}

func (m *Manager) Stop() {
	select {
	case <-m.stopCh:
	default:
		close(m.stopCh)
	}
	m.CancelAll()
}

func (m *Manager) ListJobs() []TransferJob {
	m.mu.Lock()
	defer m.mu.Unlock()
	return m.snapshotLocked()
}

func (m *Manager) snapshotLocked() []TransferJob {
	out := make([]TransferJob, len(m.jobs))
	for i, j := range m.jobs {
		out[i] = *j
	}
	return out
}

func (m *Manager) triggerEmit() {
	if m.emitUpdate == nil {
		return
	}
	m.mu.Lock()
	snap := m.snapshotLocked()
	m.mu.Unlock()
	m.emitUpdate(snap)
}

func (m *Manager) poke() {
	select {
	case m.notifyCh <- struct{}{}:
	default:
	}
}

func (m *Manager) EnqueueUploads(sessionId string, localPaths []string, remoteDir string) (int, error) {
	sess, err := m.sessions.GetSession(sessionId)
	if err != nil {
		return 0, err
	}
	client, err := sess.Client()
	if err != nil {
		return 0, err
	}

	remoteBase := protocol.CleanPosixPath(remoteDir)
	batchID := uuid.NewString()
	var newJobs []*TransferJob
	now := time.Now().UTC().Format(time.RFC3339)

	for _, lp := range localPaths {
		cleanLocal := filepath.Clean(lp)
		info, err := os.Stat(cleanLocal)
		if err != nil {
			return 0, err
		}
		if !info.IsDir() {
			targetRemote := path.Join(remoteBase, filepath.Base(cleanLocal))
			newJobs = append(newJobs, &TransferJob{
				ID:         uuid.NewString(),
				BatchID:    batchID,
				SessionID:  sessionId,
				Direction:  "upload",
				FileName:   filepath.Base(cleanLocal),
				LocalPath:  cleanLocal,
				RemotePath: targetRemote,
				TotalBytes: info.Size(),
				Status:     "queued",
				CreatedAt:  now,
				UpdatedAt:  now,
			})
			continue
		}

		rootParent := filepath.Dir(cleanLocal)
		err = filepath.WalkDir(cleanLocal, func(curPath string, d os.DirEntry, walkErr error) error {
			if walkErr != nil {
				return walkErr
			}
			rel, err := filepath.Rel(rootParent, curPath)
			if err != nil {
				return err
			}
			relPosix := filepath.ToSlash(rel)
			targetRemote := path.Join(remoteBase, relPosix)
			if d.IsDir() {
				_ = client.Mkdir(targetRemote)
				return nil
			}
			fi, err := d.Info()
			if err != nil {
				return err
			}
			newJobs = append(newJobs, &TransferJob{
				ID:         uuid.NewString(),
				BatchID:    batchID,
				SessionID:  sessionId,
				Direction:  "upload",
				FileName:   d.Name(),
				LocalPath:  curPath,
				RemotePath: targetRemote,
				TotalBytes: fi.Size(),
				Status:     "queued",
				CreatedAt:  now,
				UpdatedAt:  now,
			})
			return nil
		})
		if err != nil {
			return 0, err
		}
	}

	if len(newJobs) == 0 {
		return 0, nil
	}

	m.mu.Lock()
	m.jobs = append(m.jobs, newJobs...)
	snap := m.snapshotLocked()
	m.mu.Unlock()

	if m.emitUpdate != nil {
		m.emitUpdate(snap)
	}
	m.poke()
	return len(newJobs), nil
}

func (m *Manager) EnqueueDownloads(sessionId string, remotePaths []string, localDir string) (int, error) {
	sess, err := m.sessions.GetSession(sessionId)
	if err != nil {
		return 0, err
	}
	client, err := sess.Client()
	if err != nil {
		return 0, err
	}

	cleanLocalBase := filepath.Clean(localDir)
	batchID := uuid.NewString()
	var newJobs []*TransferJob
	now := time.Now().UTC().Format(time.RFC3339)

	var walkRemote func(rPath string, lPath string) error
	walkRemote = func(rPath string, lPath string) error {
		st, err := client.Stat(rPath)
		if err != nil {
			return err
		}
		if !st.IsDir {
			newJobs = append(newJobs, &TransferJob{
				ID:         uuid.NewString(),
				BatchID:    batchID,
				SessionID:  sessionId,
				Direction:  "download",
				FileName:   st.Name,
				LocalPath:  lPath,
				RemotePath: st.Path,
				TotalBytes: st.Size,
				Status:     "queued",
				CreatedAt:  now,
				UpdatedAt:  now,
			})
			return nil
		}
		if err := os.MkdirAll(lPath, 0o755); err != nil {
			return err
		}
		entries, err := client.List(st.Path)
		if err != nil {
			return err
		}
		for _, e := range entries {
			childLocal := filepath.Join(lPath, e.Name)
			if e.IsDir {
				if err := walkRemote(e.Path, childLocal); err != nil {
					return err
				}
			} else {
				newJobs = append(newJobs, &TransferJob{
					ID:         uuid.NewString(),
					BatchID:    batchID,
					SessionID:  sessionId,
					Direction:  "download",
					FileName:   e.Name,
					LocalPath:  childLocal,
					RemotePath: e.Path,
					TotalBytes: e.Size,
					Status:     "queued",
					CreatedAt:  now,
					UpdatedAt:  now,
				})
			}
		}
		return nil
	}

	for _, rp := range remotePaths {
		cleanRemote := protocol.CleanPosixPath(rp)
		targetLocal := filepath.Join(cleanLocalBase, path.Base(cleanRemote))
		if err := walkRemote(cleanRemote, targetLocal); err != nil {
			return 0, err
		}
	}

	if len(newJobs) == 0 {
		return 0, nil
	}

	m.mu.Lock()
	m.jobs = append(m.jobs, newJobs...)
	snap := m.snapshotLocked()
	m.mu.Unlock()

	if m.emitUpdate != nil {
		m.emitUpdate(snap)
	}
	m.poke()
	return len(newJobs), nil
}

func (m *Manager) Cancel(jobId string) {
	m.mu.Lock()
	cancel, hasCancel := m.jobCancel[jobId]
	for _, j := range m.jobs {
		if j.ID == jobId {
			if j.Status == "queued" {
				j.Status = "cancelled"
				j.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
			}
			break
		}
	}
	m.mu.Unlock()
	if hasCancel && cancel != nil {
		cancel()
	}
	m.triggerEmit()
}

func (m *Manager) Retry(jobId string) {
	m.mu.Lock()
	for _, j := range m.jobs {
		if j.ID == jobId && (j.Status == "failed" || j.Status == "cancelled" || j.Status == "skipped") {
			j.Status = "queued"
			j.Error = ""
			j.TransferredBytes = 0
			j.SpeedBps = 0
			j.EtaSeconds = 0
			j.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
			break
		}
	}
	m.mu.Unlock()
	m.triggerEmit()
	m.poke()
}

func (m *Manager) CancelAll() {
	m.mu.Lock()
	var cancels []context.CancelFunc
	for _, j := range m.jobs {
		if j.Status == "queued" {
			j.Status = "cancelled"
			j.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
		}
		if c, ok := m.jobCancel[j.ID]; ok && c != nil {
			cancels = append(cancels, c)
		}
	}
	m.mu.Unlock()
	for _, c := range cancels {
		c()
	}
	m.triggerEmit()
}

func (m *Manager) ClearCompleted() {
	m.mu.Lock()
	kept := make([]*TransferJob, 0, len(m.jobs))
	for _, j := range m.jobs {
		if j.Status == "queued" || j.Status == "active" {
			kept = append(kept, j)
		}
	}
	m.jobs = kept
	m.mu.Unlock()
	m.triggerEmit()
}

func (m *Manager) ResolveConflict(conflictId, action string, applyToAll bool) error {
	m.mu.Lock()
	ch, ok := m.conflicts[conflictId]
	m.mu.Unlock()
	if !ok {
		return errors.New("conflict prompt expired or not found")
	}
	select {
	case ch <- conflictResolution{Action: action, ApplyToAll: applyToAll}:
	default:
	}
	return nil
}

func (m *Manager) dispatchLoop() {
	for {
		select {
		case <-m.stopCh:
			return
		case <-m.notifyCh:
			m.scheduleAvailable()
		}
	}
}

func (m *Manager) scheduleAvailable() {
	maxConc := 3
	if m.settings != nil {
		maxConc = m.settings.Get().MaxConcurrentTransfers
	}
	if maxConc < 1 {
		maxConc = 1
	}

	m.mu.Lock()
	var toStart []*TransferJob
	for _, j := range m.jobs {
		if m.activeCount+len(toStart) >= maxConc {
			break
		}
		if j.Status == "queued" {
			j.Status = "active"
			j.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
			toStart = append(toStart, j)
		}
	}
	m.activeCount += len(toStart)
	m.mu.Unlock()

	if len(toStart) > 0 {
		m.triggerEmit()
		for _, job := range toStart {
			go m.runJob(job)
		}
	}
}

func (m *Manager) runJob(job *TransferJob) {
	ctx, cancel := context.WithCancel(context.Background())
	m.mu.Lock()
	m.jobCancel[job.ID] = cancel
	m.mu.Unlock()

	defer func() {
		cancel()
		m.mu.Lock()
		delete(m.jobCancel, job.ID)
		m.activeCount--
		m.mu.Unlock()
		m.triggerEmit()
		m.poke()
	}()

	sess, err := m.sessions.GetSession(job.SessionID)
	if err != nil {
		m.failJob(job, err)
		return
	}
	mainClient, err := sess.Client()
	if err != nil {
		m.failJob(job, err)
		return
	}

	workerClient, err := mainClient.Clone(ctx)
	if err != nil {
		m.failJob(job, err)
		return
	}
	defer workerClient.Close()

	// Check destination conflicts
	skip, err := m.handleConflict(ctx, workerClient, job)
	if err != nil {
		if errors.Is(err, context.Canceled) {
			m.cancelJob(job)
		} else {
			m.failJob(job, err)
		}
		return
	}
	if skip {
		m.mu.Lock()
		job.Status = "skipped"
		job.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
		m.mu.Unlock()
		if m.logFn != nil {
			m.logFn(job.SessionID, "INFO", fmt.Sprintf("Skipped existing file: %s", job.FileName))
		}
		return
	}

	startTime := time.Now()
	var lastEmit time.Time

	onProgress := func(transferred int64) {
		now := time.Now()
		elapsed := now.Sub(startTime).Seconds()
		var speed float64
		var eta int
		if elapsed > 0.1 {
			speed = float64(transferred) / elapsed
			if speed > 0 && job.TotalBytes > transferred {
				eta = int(float64(job.TotalBytes-transferred) / speed)
			}
		}

		m.mu.Lock()
		job.TransferredBytes = transferred
		job.SpeedBps = speed
		job.EtaSeconds = eta
		job.UpdatedAt = now.UTC().Format(time.RFC3339)
		shouldEmit := now.Sub(lastEmit) >= 120*time.Millisecond
		if shouldEmit {
			lastEmit = now
		}
		m.mu.Unlock()

		if shouldEmit {
			m.triggerEmit()
		}
	}

	var transferErr error
	if job.Direction == "upload" {
		transferErr = m.doUpload(ctx, workerClient, job, onProgress)
	} else {
		transferErr = m.doDownload(ctx, workerClient, job, onProgress)
	}

	if transferErr != nil {
		if errors.Is(transferErr, context.Canceled) || ctx.Err() != nil {
			m.cancelJob(job)
			return
		}
		m.failJob(job, transferErr)
		return
	}

	m.mu.Lock()
	job.TransferredBytes = job.TotalBytes
	job.EtaSeconds = 0
	job.Status = "completed"
	job.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	m.mu.Unlock()

	if m.logFn != nil {
		dirLabel := "Uploaded"
		if job.Direction == "download" {
			dirLabel = "Downloaded"
		}
		m.logFn(job.SessionID, "INFO", fmt.Sprintf("%s %s (%d bytes)", dirLabel, job.FileName, job.TotalBytes))
	}
	if m.emitRefresh != nil {
		m.emitRefresh(job.SessionID)
	}
}

func (m *Manager) doUpload(ctx context.Context, client protocol.RemoteClient, job *TransferJob, onProgress func(int64)) error {
	f, err := os.Open(job.LocalPath)
	if err != nil {
		return err
	}
	defer f.Close()
	if info, err := f.Stat(); err == nil {
		m.mu.Lock()
		job.TotalBytes = info.Size()
		m.mu.Unlock()
	}
	return client.Upload(ctx, f, job.RemotePath, job.TotalBytes, onProgress)
}

func (m *Manager) doDownload(ctx context.Context, client protocol.RemoteClient, job *TransferJob, onProgress func(int64)) error {
	if err := os.MkdirAll(filepath.Dir(job.LocalPath), 0o755); err != nil {
		return err
	}
	tmpPath := job.LocalPath + ".winftp.part"
	f, err := os.OpenFile(tmpPath, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o644)
	if err != nil {
		return err
	}
	err = client.Download(ctx, job.RemotePath, f, onProgress)
	closeErr := f.Close()
	if err != nil {
		_ = os.Remove(tmpPath)
		return err
	}
	if closeErr != nil {
		_ = os.Remove(tmpPath)
		return closeErr
	}
	return os.Rename(tmpPath, job.LocalPath)
}

func (m *Manager) handleConflict(ctx context.Context, client protocol.RemoteClient, job *TransferJob) (bool, error) {
	var destExists bool
	var destSize int64
	var destModMs int64
	var destModStr string
	var srcSize int64
	var srcModMs int64
	var srcModStr string

	if job.Direction == "upload" {
		if li, err := os.Stat(job.LocalPath); err == nil {
			srcSize = li.Size()
			srcModMs = li.ModTime().UnixMilli()
			srcModStr = li.ModTime().UTC().Format(time.RFC3339)
		}
		if ri, err := client.Stat(job.RemotePath); err == nil && ri != nil {
			destExists = true
			destSize = ri.Size
			destModMs = ri.ModTimeMs
			destModStr = ri.ModTime
		}
	} else {
		if ri, err := client.Stat(job.RemotePath); err == nil && ri != nil {
			srcSize = ri.Size
			srcModMs = ri.ModTimeMs
			srcModStr = ri.ModTime
			m.mu.Lock()
			job.TotalBytes = ri.Size
			m.mu.Unlock()
		}
		if li, err := os.Stat(job.LocalPath); err == nil {
			destExists = true
			destSize = li.Size()
			destModMs = li.ModTime().UnixMilli()
			destModStr = li.ModTime().UTC().Format(time.RFC3339)
		}
	}

	if !destExists {
		return false, nil
	}

	action := "ask"
	if m.settings != nil {
		action = m.settings.Get().DefaultConflictAction
	}

	m.mu.Lock()
	if batchAct, ok := m.batchActions[job.BatchID]; ok && batchAct != "" {
		action = batchAct
	}
	m.mu.Unlock()

	if action == "ask" {
		if m.emitConflict == nil {
			action = "overwrite"
		} else {
			conflictID := uuid.NewString()
			ch := make(chan conflictResolution, 1)
			m.mu.Lock()
			m.conflicts[conflictID] = ch
			m.mu.Unlock()

			m.emitConflict(ConflictRequest{
				ConflictID:    conflictID,
				JobID:         job.ID,
				Direction:     job.Direction,
				FileName:      job.FileName,
				LocalPath:     job.LocalPath,
				RemotePath:    job.RemotePath,
				SourceSize:    srcSize,
				SourceModTime: srcModStr,
				DestSize:      destSize,
				DestModTime:   destModStr,
			})

			select {
			case <-ctx.Done():
				m.mu.Lock()
				delete(m.conflicts, conflictID)
				m.mu.Unlock()
				return false, ctx.Err()
			case res := <-ch:
				m.mu.Lock()
				delete(m.conflicts, conflictID)
				if res.ApplyToAll && res.Action != "" {
					m.batchActions[job.BatchID] = res.Action
				}
				m.mu.Unlock()
				action = res.Action
			}
		}
	}

	switch action {
	case "skip":
		return true, nil
	case "overwrite_newer":
		if srcModMs <= destModMs {
			return true, nil
		}
		return false, nil
	case "rename":
		if job.Direction == "upload" {
			newPath := NextUniqueRemotePath(job.RemotePath, func(p string) bool {
				_, err := client.Stat(p)
				return err == nil
			})
			m.mu.Lock()
			job.RemotePath = newPath
			job.FileName = path.Base(newPath)
			m.mu.Unlock()
		} else {
			newPath := NextUniqueLocalPath(job.LocalPath)
			m.mu.Lock()
			job.LocalPath = newPath
			job.FileName = filepath.Base(newPath)
			m.mu.Unlock()
		}
		return false, nil
	default: // "overwrite"
		return false, nil
	}
}

func (m *Manager) failJob(job *TransferJob, err error) {
	m.mu.Lock()
	job.Status = "failed"
	job.Error = err.Error()
	job.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	m.mu.Unlock()
	if m.logFn != nil {
		m.logFn(job.SessionID, "ERR", fmt.Sprintf("Transfer failed (%s): %v", job.FileName, err))
	}
}

func (m *Manager) cancelJob(job *TransferJob) {
	m.mu.Lock()
	job.Status = "cancelled"
	job.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	m.mu.Unlock()
	if m.logFn != nil {
		m.logFn(job.SessionID, "WARN", fmt.Sprintf("Transfer cancelled: %s", job.FileName))
	}
}

func NextUniqueLocalPath(orig string) string {
	dir := filepath.Dir(orig)
	ext := filepath.Ext(orig)
	base := strings.TrimSuffix(filepath.Base(orig), ext)
	for i := 1; i < 1000; i++ {
		cand := filepath.Join(dir, fmt.Sprintf("%s (%d)%s", base, i, ext))
		if _, err := os.Stat(cand); os.IsNotExist(err) {
			return cand
		}
	}
	return orig
}

func NextUniqueRemotePath(orig string, existsFn func(string) bool) string {
	dir := path.Dir(orig)
	ext := path.Ext(orig)
	base := strings.TrimSuffix(path.Base(orig), ext)
	for i := 1; i < 1000; i++ {
		cand := path.Join(dir, fmt.Sprintf("%s (%d)%s", base, i, ext))
		if !existsFn(cand) {
			return cand
		}
	}
	return orig
}
