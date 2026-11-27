package storage

import (
	"encoding/json"
	"os"
	"path/filepath"
	"sync"
)

type AppSettings struct {
	Theme                  string `json:"theme"`                  // "system", "light", "dark"
	MaxConcurrentTransfers int    `json:"maxConcurrentTransfers"` // 1..8
	DefaultConflictAction  string `json:"defaultConflictAction"`  // "ask", "overwrite", "skip", "overwrite_newer"
	ShowHiddenFiles        bool   `json:"showHiddenFiles"`
	DefaultLayout          string `json:"defaultLayout"` // "dual", "remote"
	EditorTabSize          int    `json:"editorTabSize"`
	EditorWordWrap         bool   `json:"editorWordWrap"`
	ConfirmDelete          bool   `json:"confirmDelete"`
	KeepAliveSeconds       int    `json:"keepAliveSeconds"`
	AutoCheckUpdates       bool   `json:"autoCheckUpdates"`
}

func DefaultSettings() AppSettings {
	return AppSettings{
		Theme:                  "system",
		MaxConcurrentTransfers: 3,
		DefaultConflictAction:  "ask",
		ShowHiddenFiles:        true,
		DefaultLayout:          "dual",
		EditorTabSize:          2,
		EditorWordWrap:         true,
		ConfirmDelete:          true,
		KeepAliveSeconds:       30,
		AutoCheckUpdates:       true,
	}
}

type SettingsStore struct {
	mu       sync.RWMutex
	filePath string
	current  AppSettings
}

func NewSettingsStore(dataDir string) *SettingsStore {
	return &SettingsStore{
		filePath: filepath.Join(dataDir, "settings.json"),
		current:  DefaultSettings(),
	}
}

func (s *SettingsStore) Load() error {
	s.mu.Lock()
	defer s.mu.Unlock()

	raw, err := os.ReadFile(s.filePath)
	if err != nil {
		if os.IsNotExist(err) {
			s.current = DefaultSettings()
			return s.saveLocked()
		}
		return err
	}
	cfg := DefaultSettings()
	if err := json.Unmarshal(raw, &cfg); err != nil {
		s.current = DefaultSettings()
		return s.saveLocked()
	}
	s.current = sanitizeSettings(cfg)
	return nil
}

func (s *SettingsStore) Get() AppSettings {
	s.mu.RLock()
	defer s.mu.RUnlock()
	return s.current
}

func (s *SettingsStore) Save(cfg AppSettings) (AppSettings, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.current = sanitizeSettings(cfg)
	if err := s.saveLocked(); err != nil {
		return s.current, err
	}
	return s.current, nil
}

func (s *SettingsStore) saveLocked() error {
	b, err := json.MarshalIndent(s.current, "", "  ")
	if err != nil {
		return err
	}
	tmp := s.filePath + ".tmp"
	if err := os.WriteFile(tmp, b, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, s.filePath)
}

func sanitizeSettings(cfg AppSettings) AppSettings {
	switch cfg.Theme {
	case "system", "light", "dark":
	default:
		cfg.Theme = "system"
	}
	if cfg.MaxConcurrentTransfers < 1 {
		cfg.MaxConcurrentTransfers = 1
	} else if cfg.MaxConcurrentTransfers > 8 {
		cfg.MaxConcurrentTransfers = 8
	}
	switch cfg.DefaultConflictAction {
	case "ask", "overwrite", "skip", "overwrite_newer":
	default:
		cfg.DefaultConflictAction = "ask"
	}
	if cfg.DefaultLayout != "dual" && cfg.DefaultLayout != "remote" {
		cfg.DefaultLayout = "dual"
	}
	if cfg.EditorTabSize < 2 {
		cfg.EditorTabSize = 2
	} else if cfg.EditorTabSize > 8 {
		cfg.EditorTabSize = 8
	}
	if cfg.KeepAliveSeconds < 0 {
		cfg.KeepAliveSeconds = 0
	} else if cfg.KeepAliveSeconds > 300 {
		cfg.KeepAliveSeconds = 300
	}
	return cfg
}
