package storage

import (
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"sort"
	"sync"
	"time"

	"github.com/google/uuid"
)

type SiteProfile struct {
	ID               string `json:"id"`
	Name             string `json:"name"`
	Group            string `json:"group"`
	Color            string `json:"color"`
	Protocol         string `json:"protocol"` // ftp, ftps_explicit, ftps_implicit, sftp
	Host             string `json:"host"`
	Port             int    `json:"port"`
	Username         string `json:"username"`
	Password         string `json:"password"`
	AuthType         string `json:"authType"` // password, key
	PrivateKeyPath   string `json:"privateKeyPath"`
	Passphrase       string `json:"passphrase"`
	RemotePath       string `json:"remotePath"`
	LocalPath        string `json:"localPath"`
	AllowInsecureTLS bool   `json:"allowInsecureTls"`
	PassiveMode      bool   `json:"passiveMode"`
	TimeoutSec       int    `json:"timeoutSec"`
	CreatedAt        string `json:"createdAt"`
	UpdatedAt        string `json:"updatedAt"`
	LastConnectedAt  string `json:"lastConnectedAt"`
}

type VaultStatus struct {
	Locked                bool   `json:"locked"`
	MasterPasswordEnabled bool   `json:"masterPasswordEnabled"`
	DataDir               string `json:"dataDir"`
	IsPortable            bool   `json:"isPortable"`
	SiteCount             int    `json:"siteCount"`
}

type vaultPayload struct {
	Sites []SiteProfile `json:"sites"`
}

type exportPayload struct {
	Version    int           `json:"version"`
	ExportedAt string        `json:"exportedAt"`
	App        string        `json:"app"`
	Sites      []SiteProfile `json:"sites"`
}

type VaultStore struct {
	mu             sync.RWMutex
	filePath       string
	dataDir        string
	isPortable     bool
	locked         bool
	masterEnabled  bool
	masterPassword string
	sites          []SiteProfile
}

func NewVaultStore(dataDir string, isPortable bool) *VaultStore {
	return &VaultStore{
		filePath:   filepath.Join(dataDir, "vault.enc"),
		dataDir:    dataDir,
		isPortable: isPortable,
		sites:      []SiteProfile{},
	}
}

func (v *VaultStore) Init() error {
	v.mu.Lock()
	defer v.mu.Unlock()

	raw, err := os.ReadFile(v.filePath)
	if err != nil {
		if os.IsNotExist(err) {
			v.locked = false
			v.masterEnabled = false
			v.sites = []SiteProfile{}
			return v.persistLocked()
		}
		return err
	}

	mode, err := PeekVaultMode(raw)
	if err != nil {
		return err
	}
	if mode == VaultModeMaster {
		v.locked = true
		v.masterEnabled = true
		v.sites = nil
		return nil
	}

	plain, _, err := DecryptVault(raw, "")
	if err != nil {
		return err
	}
	var payload vaultPayload
	if err := json.Unmarshal(plain, &payload); err != nil {
		return err
	}
	v.locked = false
	v.masterEnabled = false
	v.sites = payload.Sites
	if v.sites == nil {
		v.sites = []SiteProfile{}
	}
	return nil
}

func (v *VaultStore) Status() VaultStatus {
	v.mu.RLock()
	defer v.mu.RUnlock()
	return VaultStatus{
		Locked:                v.locked,
		MasterPasswordEnabled: v.masterEnabled,
		DataDir:               v.dataDir,
		IsPortable:            v.isPortable,
		SiteCount:             len(v.sites),
	}
}

func (v *VaultStore) Unlock(password string) error {
	v.mu.Lock()
	defer v.mu.Unlock()

	if !v.locked {
		return nil
	}
	raw, err := os.ReadFile(v.filePath)
	if err != nil {
		return err
	}
	plain, mode, err := DecryptVault(raw, password)
	if err != nil {
		return err
	}
	var payload vaultPayload
	if err := json.Unmarshal(plain, &payload); err != nil {
		return err
	}
	v.locked = false
	v.masterEnabled = mode == VaultModeMaster
	v.masterPassword = password
	v.sites = payload.Sites
	if v.sites == nil {
		v.sites = []SiteProfile{}
	}
	return nil
}

func (v *VaultStore) Lock() error {
	v.mu.Lock()
	defer v.mu.Unlock()
	if !v.masterEnabled {
		return errors.New("master password is not enabled")
	}
	v.locked = true
	v.masterPassword = ""
	v.sites = nil
	return nil
}

func (v *VaultStore) SetMasterPassword(newPassword string) error {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return errors.New("vault is locked")
	}
	if newPassword == "" {
		return errors.New("master password cannot be empty")
	}
	v.masterEnabled = true
	v.masterPassword = newPassword
	return v.persistLocked()
}

func (v *VaultStore) ChangeMasterPassword(oldPassword, newPassword string) error {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return errors.New("vault is locked")
	}
	if v.masterEnabled && oldPassword != v.masterPassword {
		return ErrWrongMasterPass
	}
	if newPassword == "" {
		return errors.New("new password cannot be empty")
	}
	v.masterEnabled = true
	v.masterPassword = newPassword
	return v.persistLocked()
}

func (v *VaultStore) RemoveMasterPassword(oldPassword string) error {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return errors.New("vault is locked")
	}
	if v.masterEnabled && oldPassword != v.masterPassword {
		return ErrWrongMasterPass
	}
	v.masterEnabled = false
	v.masterPassword = ""
	return v.persistLocked()
}

func (v *VaultStore) ListSites() ([]SiteProfile, error) {
	v.mu.RLock()
	defer v.mu.RUnlock()
	if v.locked {
		return nil, errors.New("vault is locked")
	}
	out := make([]SiteProfile, len(v.sites))
	copy(out, v.sites)
	sort.Slice(out, func(i, j int) bool {
		if out[i].Group != out[j].Group {
			return out[i].Group < out[j].Group
		}
		return out[i].Name < out[j].Name
	})
	return out, nil
}

func (v *VaultStore) GetSite(id string) (SiteProfile, bool) {
	v.mu.RLock()
	defer v.mu.RUnlock()
	for _, s := range v.sites {
		if s.ID == id {
			return s, true
		}
	}
	return SiteProfile{}, false
}

func (v *VaultStore) SaveSite(site SiteProfile) (SiteProfile, error) {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return SiteProfile{}, errors.New("vault is locked")
	}
	now := time.Now().UTC().Format(time.RFC3339)
	if site.Port <= 0 {
		site.Port = defaultPort(site.Protocol)
	}
	if site.TimeoutSec <= 0 {
		site.TimeoutSec = 15
	}
	if site.AuthType == "" {
		site.AuthType = "password"
	}
	if site.Color == "" {
		site.Color = "#084CCF"
	}

	if site.ID == "" {
		site.ID = uuid.NewString()
		site.CreatedAt = now
		site.UpdatedAt = now
		v.sites = append(v.sites, site)
	} else {
		found := false
		for i := range v.sites {
			if v.sites[i].ID == site.ID {
				site.CreatedAt = v.sites[i].CreatedAt
				if site.CreatedAt == "" {
					site.CreatedAt = now
				}
				if site.LastConnectedAt == "" {
					site.LastConnectedAt = v.sites[i].LastConnectedAt
				}
				site.UpdatedAt = now
				v.sites[i] = site
				found = true
				break
			}
		}
		if !found {
			site.CreatedAt = now
			site.UpdatedAt = now
			v.sites = append(v.sites, site)
		}
	}

	if err := v.persistLocked(); err != nil {
		return SiteProfile{}, err
	}
	return site, nil
}

func (v *VaultStore) DeleteSite(id string) error {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return errors.New("vault is locked")
	}
	next := make([]SiteProfile, 0, len(v.sites))
	for _, s := range v.sites {
		if s.ID != id {
			next = append(next, s)
		}
	}
	v.sites = next
	return v.persistLocked()
}

func (v *VaultStore) TouchLastConnected(id string) error {
	if id == "" {
		return nil
	}
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return nil
	}
	now := time.Now().UTC().Format(time.RFC3339)
	for i := range v.sites {
		if v.sites[i].ID == id {
			v.sites[i].LastConnectedAt = now
			return v.persistLocked()
		}
	}
	return nil
}

func (v *VaultStore) ExportJSON(includeSecrets bool) (string, error) {
	v.mu.RLock()
	defer v.mu.RUnlock()
	if v.locked {
		return "", errors.New("vault is locked")
	}
	sites := make([]SiteProfile, len(v.sites))
	copy(sites, v.sites)
	if !includeSecrets {
		for i := range sites {
			sites[i].Password = ""
			sites[i].Passphrase = ""
		}
	}
	payload := exportPayload{
		Version:    1,
		ExportedAt: time.Now().UTC().Format(time.RFC3339),
		App:        "WinFTP",
		Sites:      sites,
	}
	b, err := json.MarshalIndent(payload, "", "  ")
	if err != nil {
		return "", err
	}
	return string(b), nil
}

func (v *VaultStore) ImportJSON(raw string) (int, error) {
	v.mu.Lock()
	defer v.mu.Unlock()
	if v.locked {
		return 0, errors.New("vault is locked")
	}

	var incoming []SiteProfile
	var wrapped exportPayload
	if err := json.Unmarshal([]byte(raw), &wrapped); err == nil && wrapped.Sites != nil {
		incoming = wrapped.Sites
	} else {
		if err := json.Unmarshal([]byte(raw), &incoming); err != nil {
			return 0, errors.New("invalid sites JSON format")
		}
	}

	existingIDs := make(map[string]bool, len(v.sites))
	for _, s := range v.sites {
		existingIDs[s.ID] = true
	}

	now := time.Now().UTC().Format(time.RFC3339)
	imported := 0
	for _, s := range incoming {
		if s.Host == "" {
			continue
		}
		if s.Name == "" {
			s.Name = s.Host
		}
		if s.ID == "" || existingIDs[s.ID] {
			s.ID = uuid.NewString()
		}
		existingIDs[s.ID] = true
		if s.Port <= 0 {
			s.Port = defaultPort(s.Protocol)
		}
		if s.AuthType == "" {
			s.AuthType = "password"
		}
		if s.Color == "" {
			s.Color = "#084CCF"
		}
		if s.TimeoutSec <= 0 {
			s.TimeoutSec = 15
		}
		if s.CreatedAt == "" {
			s.CreatedAt = now
		}
		s.UpdatedAt = now
		v.sites = append(v.sites, s)
		imported++
	}

	if err := v.persistLocked(); err != nil {
		return 0, err
	}
	return imported, nil
}

func (v *VaultStore) persistLocked() error {
	payload := vaultPayload{Sites: v.sites}
	plain, err := json.Marshal(payload)
	if err != nil {
		return err
	}
	pw := ""
	if v.masterEnabled {
		pw = v.masterPassword
	}
	enc, err := EncryptVault(plain, pw)
	if err != nil {
		return err
	}
	tmp := v.filePath + ".tmp"
	if err := os.WriteFile(tmp, enc, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, v.filePath)
}

func defaultPort(protocol string) int {
	switch protocol {
	case "sftp", "ssh":
		return 22
	case "ftps_implicit":
		return 990
	default:
		return 21
	}
}
