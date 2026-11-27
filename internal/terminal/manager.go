package terminal

import (
	"encoding/base64"
	"errors"
	"fmt"
	"io"
	"strings"
	"sync"
	"time"

	"golang.org/x/crypto/ssh"
)

type TerminalDataEvent struct {
	SessionID string `json:"sessionId"`
	DataB64   string `json:"dataB64"`
}

type TerminalClosedEvent struct {
	SessionID string `json:"sessionId"`
	Reason    string `json:"reason"`
}

type termSession struct {
	mu      sync.Mutex
	sshSess *ssh.Session
	stdin   io.WriteCloser
	closed  bool
}

type Manager struct {
	mu         sync.Mutex
	sessions   map[string]*termSession
	emitData   func(TerminalDataEvent)
	emitClosed func(TerminalClosedEvent)
	logFn      func(sessionId, level, msg string)
}

func NewManager(
	emitData func(TerminalDataEvent),
	emitClosed func(TerminalClosedEvent),
	logFn func(sessionId, level, msg string),
) *Manager {
	return &Manager{
		sessions:   make(map[string]*termSession),
		emitData:   emitData,
		emitClosed: emitClosed,
		logFn:      logFn,
	}
}

func clampDimensions(cols, rows int) (int, int) {
	if cols <= 0 {
		cols = 80
	} else if cols < 20 {
		cols = 20
	}
	if rows <= 0 {
		rows = 24
	} else if rows < 5 {
		rows = 5
	}
	return cols, rows
}

func (m *Manager) Open(sessionId string, sshClient *ssh.Client, cols, rows int, initialDir string) error {
	if sshClient == nil {
		return errors.New("SSH connection is not active")
	}
	cols, rows = clampDimensions(cols, rows)

	m.mu.Lock()
	if existing, ok := m.sessions[sessionId]; ok {
		m.mu.Unlock()
		existing.mu.Lock()
		if !existing.closed && existing.sshSess != nil {
			_ = existing.sshSess.WindowChange(rows, cols)
		}
		existing.mu.Unlock()
		return nil
	}
	m.mu.Unlock()

	sshSess, err := sshClient.NewSession()
	if err != nil {
		return fmt.Errorf("create SSH session: %w", err)
	}

	modes := ssh.TerminalModes{
		ssh.ECHO:          1,
		ssh.TTY_OP_ISPEED: 14400,
		ssh.TTY_OP_OSPEED: 14400,
	}
	if err := sshSess.RequestPty("xterm-256color", rows, cols, modes); err != nil {
		_ = sshSess.Close()
		return fmt.Errorf("request PTY: %w", err)
	}

	stdin, err := sshSess.StdinPipe()
	if err != nil {
		_ = sshSess.Close()
		return fmt.Errorf("stdin pipe: %w", err)
	}
	stdout, err := sshSess.StdoutPipe()
	if err != nil {
		_ = sshSess.Close()
		return fmt.Errorf("stdout pipe: %w", err)
	}
	stderr, err := sshSess.StderrPipe()
	if err != nil {
		_ = sshSess.Close()
		return fmt.Errorf("stderr pipe: %w", err)
	}

	if err := sshSess.Shell(); err != nil {
		_ = sshSess.Close()
		return fmt.Errorf("start shell: %w", err)
	}

	ts := &termSession{
		sshSess: sshSess,
		stdin:   stdin,
	}

	m.mu.Lock()
	m.sessions[sessionId] = ts
	m.mu.Unlock()

	if m.logFn != nil {
		m.logFn(sessionId, "INFO", fmt.Sprintf("Opened SSH PTY shell (%dx%d)", cols, rows))
	}

	var pipeWG sync.WaitGroup
	pipeWG.Add(2)
	go func() {
		defer pipeWG.Done()
		m.streamOutput(sessionId, stdout)
	}()
	go func() {
		defer pipeWG.Done()
		m.streamOutput(sessionId, stderr)
	}()

	go func() {
		err := sshSess.Wait()
		pipeWG.Wait()

		ts.mu.Lock()
		alreadyClosed := ts.closed
		ts.closed = true
		ts.mu.Unlock()

		m.mu.Lock()
		if cur, ok := m.sessions[sessionId]; ok && cur == ts {
			delete(m.sessions, sessionId)
		}
		m.mu.Unlock()

		if !alreadyClosed && m.emitClosed != nil {
			reason := "Shell session closed"
			if err != nil {
				reason = err.Error()
			}
			m.emitClosed(TerminalClosedEvent{
				SessionID: sessionId,
				Reason:    reason,
			})
		}
	}()

	if trimmed := strings.TrimSpace(initialDir); trimmed != "" && trimmed != "/" {
		go func() {
			time.Sleep(120 * time.Millisecond)
			escaped := strings.ReplaceAll(trimmed, "'", "'\\''")
			_ = m.Write(sessionId, fmt.Sprintf("cd '%s'\n", escaped))
		}()
	}

	return nil
}

func (m *Manager) streamOutput(sessionId string, r io.Reader) {
	buf := make([]byte, 8192)
	for {
		n, err := r.Read(buf)
		if n > 0 && m.emitData != nil {
			m.emitData(TerminalDataEvent{
				SessionID: sessionId,
				DataB64:   base64.StdEncoding.EncodeToString(buf[:n]),
			})
		}
		if err != nil {
			return
		}
	}
}

func (m *Manager) Write(sessionId, data string) error {
	m.mu.Lock()
	ts, ok := m.sessions[sessionId]
	m.mu.Unlock()
	if !ok {
		return errors.New("terminal session is not open")
	}

	ts.mu.Lock()
	defer ts.mu.Unlock()
	if ts.closed || ts.stdin == nil {
		return errors.New("terminal session is closed")
	}
	_, err := ts.stdin.Write([]byte(data))
	return err
}

func (m *Manager) Resize(sessionId string, cols, rows int) error {
	m.mu.Lock()
	ts, ok := m.sessions[sessionId]
	m.mu.Unlock()
	if !ok {
		return nil
	}
	cols, rows = clampDimensions(cols, rows)

	ts.mu.Lock()
	defer ts.mu.Unlock()
	if ts.closed || ts.sshSess == nil {
		return nil
	}
	return ts.sshSess.WindowChange(rows, cols)
}

func (m *Manager) Close(sessionId string) error {
	m.mu.Lock()
	ts, ok := m.sessions[sessionId]
	if ok {
		delete(m.sessions, sessionId)
	}
	m.mu.Unlock()
	if !ok || ts == nil {
		return nil
	}

	ts.mu.Lock()
	ts.closed = true
	if ts.stdin != nil {
		_ = ts.stdin.Close()
	}
	var err error
	if ts.sshSess != nil {
		err = ts.sshSess.Close()
	}
	ts.mu.Unlock()
	return err
}

func (m *Manager) IsOpen(sessionId string) bool {
	m.mu.Lock()
	ts, ok := m.sessions[sessionId]
	m.mu.Unlock()
	if !ok || ts == nil {
		return false
	}
	ts.mu.Lock()
	defer ts.mu.Unlock()
	return !ts.closed
}

func (m *Manager) CloseAll() {
	m.mu.Lock()
	ids := make([]string, 0, len(m.sessions))
	for id := range m.sessions {
		ids = append(ids, id)
	}
	m.mu.Unlock()
	for _, id := range ids {
		_ = m.Close(id)
	}
}
