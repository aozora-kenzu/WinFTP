package session

import (
	"context"
	"errors"
	"fmt"
	"sync"
	"time"

	"github.com/google/uuid"

	"winftp/internal/localfs"
	"winftp/internal/protocol"
	"winftp/internal/storage"
)

type SessionInfo struct {
	ID        string `json:"id"`
	SiteID    string `json:"siteId"`
	Label     string `json:"label"`
	Protocol  string `json:"protocol"`
	Host      string `json:"host"`
	Port      int    `json:"port"`
	Username  string `json:"username"`
	Connected bool   `json:"connected"`
	RemoteCwd string `json:"remoteCwd"`
	LocalCwd  string `json:"localCwd"`
	Color     string `json:"color"`
	LastError string `json:"lastError"`
}

type Session struct {
	mu     sync.RWMutex
	info   SessionInfo
	cfg    protocol.ConnectConfig
	client protocol.RemoteClient
}

func (s *Session) Info() SessionInfo {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return s.info
}

func (s *Session) Client() (protocol.RemoteClient, error) {
	s.mu.RLock()
	defer s.mu.RUnlock()
	if !s.info.Connected || s.client == nil {
		return nil, errors.New("session is not connected")
	}
	return s.client, nil
}

func (s *Session) Config() protocol.ConnectConfig {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return s.cfg
}

func (s *Session) SetRemoteCwd(cwd string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.info.RemoteCwd = protocol.CleanPosixPath(cwd)
}

func (s *Session) SetLocalCwd(cwd string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.info.LocalCwd = cwd
}

type Manager struct {
	mu            sync.RWMutex
	sessions      map[string]*Session
	order         []string
	knownHosts    *storage.KnownHostsStore
	settings      *storage.SettingsStore
	hostKeyPrompt protocol.HostKeyPromptFunc
	logFn         func(sessionId, level, msg string)
	stopKeepAlive chan struct{}
}

func NewManager(
	knownHosts *storage.KnownHostsStore,
	settings *storage.SettingsStore,
	hostKeyPrompt protocol.HostKeyPromptFunc,
	logFn func(sessionId, level, msg string),
) *Manager {
	m := &Manager{
		sessions:      make(map[string]*Session),
		knownHosts:    knownHosts,
		settings:      settings,
		hostKeyPrompt: hostKeyPrompt,
		logFn:         logFn,
		stopKeepAlive: make(chan struct{}),
	}
	go m.keepAliveLoop()
	return m
}

func (m *Manager) CreateTab(localDir string) SessionInfo {
	if localDir == "" {
		localDir = localfs.HomeDir()
	}
	id := uuid.NewString()
	info := SessionInfo{
		ID:        id,
		Label:     "New Tab",
		RemoteCwd: "/",
		LocalCwd:  localDir,
		Color:     "#084CCF",
	}
	s := &Session{info: info}

	m.mu.Lock()
	m.sessions[id] = s
	m.order = append(m.order, id)
	m.mu.Unlock()
	return info
}

func (m *Manager) CloseTab(sessionId string) error {
	m.mu.Lock()
	s, ok := m.sessions[sessionId]
	if ok {
		delete(m.sessions, sessionId)
		next := make([]string, 0, len(m.order))
		for _, id := range m.order {
			if id != sessionId {
				next = append(next, id)
			}
		}
		m.order = next
	}
	m.mu.Unlock()

	if ok && s != nil {
		s.mu.Lock()
		c := s.client
		s.client = nil
		s.info.Connected = false
		s.mu.Unlock()
		if c != nil {
			_ = c.Close()
		}
	}
	return nil
}

func (m *Manager) ListSessions() []SessionInfo {
	m.mu.RLock()
	defer m.mu.RUnlock()
	out := make([]SessionInfo, 0, len(m.order))
	for _, id := range m.order {
		if s, ok := m.sessions[id]; ok {
			out = append(out, s.Info())
		}
	}
	return out
}

func (m *Manager) GetSession(sessionId string) (*Session, error) {
	m.mu.RLock()
	s, ok := m.sessions[sessionId]
	m.mu.RUnlock()
	if !ok {
		return nil, fmt.Errorf("tab %s not found", sessionId)
	}
	return s, nil
}

func (m *Manager) Connect(
	ctx context.Context,
	sessionId string,
	cfg protocol.ConnectConfig,
	siteId, label, color, initialRemote string,
) (SessionInfo, error) {
	s, err := m.GetSession(sessionId)
	if err != nil {
		return SessionInfo{}, err
	}

	// Close any existing connection on this tab first
	_ = m.Disconnect(sessionId)

	if cfg.Port <= 0 {
		switch cfg.Protocol {
		case "sftp", "ssh":
			cfg.Port = 22
		case "ftps_implicit":
			cfg.Port = 990
		default:
			cfg.Port = 21
		}
	}
	if cfg.TimeoutSec <= 0 {
		cfg.TimeoutSec = 15
	}

	logWrapper := func(level, msg string) {
		if m.logFn != nil {
			m.logFn(sessionId, level, msg)
		}
	}

	var client protocol.RemoteClient
	switch cfg.Protocol {
	case "sftp":
		client = protocol.NewSFTPClient(cfg, m.knownHosts, m.hostKeyPrompt, logWrapper)
	case "ssh":
		client = protocol.NewSSHOnlyClient(cfg, m.knownHosts, m.hostKeyPrompt, logWrapper)
	case "ftp", "ftps_explicit", "ftps_implicit":
		client = protocol.NewFTPClient(cfg, logWrapper)
	default:
		return SessionInfo{}, fmt.Errorf("unsupported protocol: %s", cfg.Protocol)
	}

	if err := client.Connect(ctx); err != nil {
		s.mu.Lock()
		s.info.LastError = err.Error()
		info := s.info
		s.mu.Unlock()
		return info, err
	}

	cwd := "/"
	if cfg.Protocol == "ssh" {
		if initialRemote != "" {
			cwd = protocol.CleanPosixPath(initialRemote)
		}
	} else if initialRemote != "" {
		cwd = protocol.CleanPosixPath(initialRemote)
		if _, err := client.List(cwd); err != nil {
			if pwd, err2 := client.Pwd(); err2 == nil {
				cwd = pwd
			} else {
				cwd = "/"
			}
		}
	} else if pwd, err := client.Pwd(); err == nil && pwd != "" {
		cwd = pwd
	}

	if label == "" {
		label = cfg.Host
	}
	if color == "" {
		color = "#084CCF"
	}

	s.mu.Lock()
	s.cfg = cfg
	s.client = client
	s.info.SiteID = siteId
	s.info.Label = label
	s.info.Protocol = cfg.Protocol
	s.info.Host = cfg.Host
	s.info.Port = cfg.Port
	s.info.Username = cfg.Username
	s.info.Connected = true
	s.info.RemoteCwd = cwd
	s.info.Color = color
	s.info.LastError = ""
	info := s.info
	s.mu.Unlock()

	return info, nil
}

func (m *Manager) Disconnect(sessionId string) error {
	s, err := m.GetSession(sessionId)
	if err != nil {
		return err
	}
	s.mu.Lock()
	c := s.client
	s.client = nil
	s.info.Connected = false
	s.mu.Unlock()

	if c != nil {
		if m.logFn != nil {
			m.logFn(sessionId, "INFO", "Disconnected from server")
		}
		return c.Close()
	}
	return nil
}

func (m *Manager) keepAliveLoop() {
	ticker := time.NewTicker(10 * time.Second)
	defer ticker.Stop()

	lastPing := make(map[string]time.Time)
	for {
		select {
		case <-m.stopKeepAlive:
			return
		case <-ticker.C:
			interval := 30
			if m.settings != nil {
				interval = m.settings.Get().KeepAliveSeconds
			}
			if interval <= 0 {
				continue
			}

			m.mu.RLock()
			ids := make([]string, 0, len(m.sessions))
			for id := range m.sessions {
				ids = append(ids, id)
			}
			m.mu.RUnlock()

			now := time.Now()
			for _, id := range ids {
				if prev, ok := lastPing[id]; ok && now.Sub(prev) < time.Duration(interval)*time.Second {
					continue
				}
				s, err := m.GetSession(id)
				if err != nil {
					continue
				}
				c, err := s.Client()
				if err != nil {
					continue
				}
				lastPing[id] = now
				if err := c.KeepAlive(); err != nil && m.logFn != nil {
					m.logFn(id, "WARN", fmt.Sprintf("Keep-alive failed: %v", err))
				}
			}
		}
	}
}

func (m *Manager) CloseAll() {
	select {
	case <-m.stopKeepAlive:
	default:
		close(m.stopKeepAlive)
	}
	m.mu.Lock()
	defer m.mu.Unlock()
	for _, s := range m.sessions {
		s.mu.Lock()
		if s.client != nil {
			_ = s.client.Close()
			s.client = nil
		}
		s.info.Connected = false
		s.mu.Unlock()
	}
}
