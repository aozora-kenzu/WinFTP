package storage

import (
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"os"
	"path/filepath"
	"sort"
	"sync"
	"time"
)

type KnownHostEntry struct {
	HostPort     string `json:"hostPort"`
	KeyType      string `json:"keyType"`
	Fingerprint  string `json:"fingerprint"`
	PublicKeyB64 string `json:"publicKeyB64"`
	AddedAt      string `json:"addedAt"`
}

type KnownHostCheckResult struct {
	Status         string `json:"status"` // "known", "unknown", "mismatch"
	Fingerprint    string `json:"fingerprint"`
	OldFingerprint string `json:"oldFingerprint"`
	KeyType        string `json:"keyType"`
}

type KnownHostsStore struct {
	mu       sync.RWMutex
	filePath string
	entries  map[string]KnownHostEntry
}

func NewKnownHostsStore(dataDir string) *KnownHostsStore {
	return &KnownHostsStore{
		filePath: filepath.Join(dataDir, "known_hosts.json"),
		entries:  make(map[string]KnownHostEntry),
	}
}

func (k *KnownHostsStore) Load() error {
	k.mu.Lock()
	defer k.mu.Unlock()

	raw, err := os.ReadFile(k.filePath)
	if err != nil {
		if os.IsNotExist(err) {
			k.entries = make(map[string]KnownHostEntry)
			return nil
		}
		return err
	}
	var list []KnownHostEntry
	if err := json.Unmarshal(raw, &list); err != nil {
		k.entries = make(map[string]KnownHostEntry)
		return nil
	}
	k.entries = make(map[string]KnownHostEntry, len(list))
	for _, e := range list {
		k.entries[e.HostPort] = e
	}
	return nil
}

func ComputeSHA256Fingerprint(pubKey []byte) string {
	sum := sha256.Sum256(pubKey)
	return "SHA256:" + base64.RawStdEncoding.EncodeToString(sum[:])
}

func (k *KnownHostsStore) Check(hostPort, keyType string, pubKey []byte) KnownHostCheckResult {
	fp := ComputeSHA256Fingerprint(pubKey)
	b64 := base64.StdEncoding.EncodeToString(pubKey)

	k.mu.RLock()
	defer k.mu.RUnlock()

	existing, ok := k.entries[hostPort]
	if !ok {
		return KnownHostCheckResult{
			Status:      "unknown",
			Fingerprint: fp,
			KeyType:     keyType,
		}
	}
	if existing.PublicKeyB64 == b64 && existing.KeyType == keyType {
		return KnownHostCheckResult{
			Status:      "known",
			Fingerprint: fp,
			KeyType:     keyType,
		}
	}
	return KnownHostCheckResult{
		Status:         "mismatch",
		Fingerprint:    fp,
		OldFingerprint: existing.Fingerprint,
		KeyType:        keyType,
	}
}

func (k *KnownHostsStore) Trust(hostPort, keyType string, pubKey []byte) error {
	k.mu.Lock()
	defer k.mu.Unlock()

	k.entries[hostPort] = KnownHostEntry{
		HostPort:     hostPort,
		KeyType:      keyType,
		Fingerprint:  ComputeSHA256Fingerprint(pubKey),
		PublicKeyB64: base64.StdEncoding.EncodeToString(pubKey),
		AddedAt:      time.Now().UTC().Format(time.RFC3339),
	}
	return k.saveLocked()
}

func (k *KnownHostsStore) List() []KnownHostEntry {
	k.mu.RLock()
	defer k.mu.RUnlock()
	out := make([]KnownHostEntry, 0, len(k.entries))
	for _, e := range k.entries {
		out = append(out, e)
	}
	sort.Slice(out, func(i, j int) bool {
		return out[i].HostPort < out[j].HostPort
	})
	return out
}

func (k *KnownHostsStore) Remove(hostPort string) error {
	k.mu.Lock()
	defer k.mu.Unlock()
	delete(k.entries, hostPort)
	return k.saveLocked()
}

func (k *KnownHostsStore) saveLocked() error {
	list := make([]KnownHostEntry, 0, len(k.entries))
	for _, e := range k.entries {
		list = append(list, e)
	}
	sort.Slice(list, func(i, j int) bool {
		return list[i].HostPort < list[j].HostPort
	})
	b, err := json.MarshalIndent(list, "", "  ")
	if err != nil {
		return err
	}
	tmp := k.filePath + ".tmp"
	if err := os.WriteFile(tmp, b, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, k.filePath)
}
