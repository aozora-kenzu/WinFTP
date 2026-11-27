package storage

import (
	"testing"
)

func TestVaultPortableAndMasterLifecycle(t *testing.T) {
	dir := t.TempDir()
	v := NewVaultStore(dir, true)
	if err := v.Init(); err != nil {
		t.Fatalf("Init failed: %v", err)
	}

	saved, err := v.SaveSite(SiteProfile{
		Name:     "Prod SFTP",
		Group:    "Production",
		Protocol: "sftp",
		Host:     "10.0.0.5",
		Port:     22,
		Username: "deploy",
		Password: "super-secret-password",
	})
	if err != nil {
		t.Fatalf("SaveSite failed: %v", err)
	}
	if saved.ID == "" {
		t.Fatal("expected generated site ID")
	}

	// Reload in portable mode without password
	v2 := NewVaultStore(dir, true)
	if err := v2.Init(); err != nil {
		t.Fatalf("Reload Init failed: %v", err)
	}
	sites, err := v2.ListSites()
	if err != nil || len(sites) != 1 || sites[0].Password != "super-secret-password" {
		t.Fatalf("unexpected reloaded sites: %+v, err=%v", sites, err)
	}

	// Enable Master Password
	if err := v2.SetMasterPassword("master-123"); err != nil {
		t.Fatalf("SetMasterPassword failed: %v", err)
	}
	if err := v2.Lock(); err != nil {
		t.Fatalf("Lock failed: %v", err)
	}

	// Re-open locked vault
	v3 := NewVaultStore(dir, true)
	if err := v3.Init(); err != nil {
		t.Fatalf("Init locked vault failed: %v", err)
	}
	if !v3.Status().Locked {
		t.Fatal("expected vault to be locked")
	}
	if err := v3.Unlock("wrong-pw"); err == nil {
		t.Fatal("expected error for wrong master password")
	}
	if err := v3.Unlock("master-123"); err != nil {
		t.Fatalf("Unlock failed: %v", err)
	}

	// Change and remove Master Password
	if err := v3.ChangeMasterPassword("master-123", "master-456"); err != nil {
		t.Fatalf("ChangeMasterPassword failed: %v", err)
	}
	if err := v3.RemoveMasterPassword("master-456"); err != nil {
		t.Fatalf("RemoveMasterPassword failed: %v", err)
	}

	// Export without secrets and import back
	exported, err := v3.ExportJSON(false)
	if err != nil {
		t.Fatalf("ExportJSON failed: %v", err)
	}
	imported, err := v3.ImportJSON(exported)
	if err != nil || imported != 1 {
		t.Fatalf("ImportJSON failed: imported=%d err=%v", imported, err)
	}
	all, _ := v3.ListSites()
	if len(all) != 2 {
		t.Fatalf("expected 2 sites after import, got %d", len(all))
	}
}

func TestKnownHostsTOFU(t *testing.T) {
	dir := t.TempDir()
	kh := NewKnownHostsStore(dir)
	if err := kh.Load(); err != nil {
		t.Fatalf("Load failed: %v", err)
	}

	key1 := []byte("ssh-ed25519-key-one")
	key2 := []byte("ssh-ed25519-key-two")

	res := kh.Check("example.com:22", "ssh-ed25519", key1)
	if res.Status != "unknown" {
		t.Fatalf("expected unknown, got %s", res.Status)
	}

	if err := kh.Trust("example.com:22", "ssh-ed25519", key1); err != nil {
		t.Fatalf("Trust failed: %v", err)
	}

	// Reload from disk
	kh2 := NewKnownHostsStore(dir)
	if err := kh2.Load(); err != nil {
		t.Fatalf("Reload failed: %v", err)
	}
	if res := kh2.Check("example.com:22", "ssh-ed25519", key1); res.Status != "known" {
		t.Fatalf("expected known, got %s", res.Status)
	}
	if res := kh2.Check("example.com:22", "ssh-ed25519", key2); res.Status != "mismatch" {
		t.Fatalf("expected mismatch, got %s", res.Status)
	}
	if err := kh2.Remove("example.com:22"); err != nil {
		t.Fatalf("Remove failed: %v", err)
	}
	if len(kh2.List()) != 0 {
		t.Fatal("expected 0 entries after remove")
	}
}
