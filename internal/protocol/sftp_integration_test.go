package protocol

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"fmt"
	"io"
	"net"
	"os"
	"path/filepath"
	"testing"

	"github.com/pkg/sftp"
	"golang.org/x/crypto/ssh"

	"winftp/internal/storage"
)

func startTestSFTPServer(t *testing.T, rootDir string) (string, int, func()) {
	t.Helper()

	_, priv, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatalf("generate host key: %v", err)
	}
	signer, err := ssh.NewSignerFromKey(priv)
	if err != nil {
		t.Fatalf("signer: %v", err)
	}

	srvCfg := &ssh.ServerConfig{
		PasswordCallback: func(c ssh.ConnMetadata, pass []byte) (*ssh.Permissions, error) {
			if c.User() == "tester" && string(pass) == "secret" {
				return nil, nil
			}
			return nil, fmt.Errorf("unauthorized")
		},
	}
	srvCfg.AddHostKey(signer)

	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("listen: %v", err)
	}

	done := make(chan struct{})
	go func() {
		defer close(done)
		for {
			conn, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				_, chans, reqs, err := ssh.NewServerConn(c, srvCfg)
				if err != nil {
					return
				}
				go ssh.DiscardRequests(reqs)
				for newChannel := range chans {
					if newChannel.ChannelType() != "session" {
						_ = newChannel.Reject(ssh.UnknownChannelType, "unknown channel type")
						continue
					}
					ch, requests, err := newChannel.Accept()
					if err != nil {
						continue
					}
					go func(in <-chan *ssh.Request) {
						for req := range in {
							ok := req.Type == "subsystem" && len(req.Payload) >= 4 && string(req.Payload[4:]) == "sftp"
							_ = req.Reply(ok, nil)
						}
					}(requests)

					server, err := sftp.NewServer(ch, sftp.WithServerWorkingDirectory(rootDir))
					if err != nil {
						_ = ch.Close()
						continue
					}
					_ = server.Serve()
					_ = server.Close()
				}
			}(conn)
		}
	}()

	tcpAddr := ln.Addr().(*net.TCPAddr)
	return tcpAddr.IP.String(), tcpAddr.Port, func() {
		_ = ln.Close()
		<-done
	}
}

func TestSFTPClientIntegration(t *testing.T) {
	remoteRoot := t.TempDir()
	dataDir := t.TempDir()
	host, port, stop := startTestSFTPServer(t, remoteRoot)
	defer stop()

	kh := storage.NewKnownHostsStore(dataDir)
	_ = kh.Load()

	promptCalls := 0
	cfg := ConnectConfig{
		Protocol:   "sftp",
		Host:       host,
		Port:       port,
		Username:   "tester",
		Password:   "secret",
		AuthType:   "password",
		TimeoutSec: 5,
	}

	c1 := NewSFTPClient(cfg, kh, func(ctx context.Context, h string, p int, keyType, fp, status, oldFp string) (bool, bool, error) {
		promptCalls++
		if status != "unknown" {
			t.Fatalf("expected unknown host key status, got %s", status)
		}
		return true, true, nil
	}, nil)

	ctx := context.Background()
	if err := c1.Connect(ctx); err != nil {
		t.Fatalf("first Connect failed: %v", err)
	}
	if promptCalls != 1 {
		t.Fatalf("expected 1 TOFU prompt call, got %d", promptCalls)
	}

	// Second connection should trust from known_hosts without prompting
	c2 := NewSFTPClient(cfg, kh, func(ctx context.Context, h string, p int, keyType, fp, status, oldFp string) (bool, bool, error) {
		t.Fatal("host key prompt should not be called once trusted")
		return false, false, nil
	}, nil)
	if err := c2.Connect(ctx); err != nil {
		t.Fatalf("second Connect failed: %v", err)
	}
	defer c2.Close()

	// Exercise file operations relative to working directory / remoteRoot
	workDir := filepath.ToSlash(remoteRoot)
	subDir := workDir + "/project"
	if err := c1.Mkdir(subDir); err != nil {
		t.Fatalf("Mkdir failed: %v", err)
	}

	payload := []byte("hello from winftp sftp integration test")
	filePath := subDir + "/config.json"
	if err := c1.Upload(ctx, bytes.NewReader(payload), filePath, int64(len(payload)), nil); err != nil {
		t.Fatalf("Upload failed: %v", err)
	}

	entries, err := c1.List(subDir)
	if err != nil || len(entries) != 1 || entries[0].Name != "config.json" {
		t.Fatalf("List unexpected: %+v, err=%v", entries, err)
	}

	st, err := c1.Stat(filePath)
	if err != nil || st.Size != int64(len(payload)) {
		t.Fatalf("Stat unexpected: %+v, err=%v", st, err)
	}

	readBytes, err := c1.ReadSmallFile(ctx, filePath, 1024*1024)
	if err != nil || !bytes.Equal(readBytes, payload) {
		t.Fatalf("ReadSmallFile mismatch: %q, err=%v", string(readBytes), err)
	}

	updated := []byte(`{"ok":true}`)
	if err := c1.WriteSmallFile(ctx, filePath, updated); err != nil {
		t.Fatalf("WriteSmallFile failed: %v", err)
	}

	var dl bytes.Buffer
	if err := c1.Download(ctx, filePath, &dl, nil); err != nil || !bytes.Equal(dl.Bytes(), updated) {
		t.Fatalf("Download mismatch: %q, err=%v", dl.String(), err)
	}

	// Chmod & Rename
	if err := c1.Chmod(filePath, 0o600, false); err != nil {
		t.Fatalf("Chmod failed: %v", err)
	}
	renamedPath := subDir + "/settings.json"
	if err := c1.Rename(filePath, renamedPath); err != nil {
		t.Fatalf("Rename failed: %v", err)
	}

	// Verify on real disk
	if _, err := os.Stat(filepath.Join(remoteRoot, "project", "settings.json")); err != nil {
		t.Fatalf("expected renamed file on disk: %v", err)
	}

	// Delete recursive directory
	if err := c1.Delete(subDir, true); err != nil {
		t.Fatalf("Delete dir failed: %v", err)
	}
	if _, err := os.Stat(filepath.Join(remoteRoot, "project")); !os.IsNotExist(err) {
		t.Fatalf("expected project directory to be deleted")
	}

	// KeepAlive & Clone
	clone, err := c1.Clone(ctx)
	if err != nil {
		t.Fatalf("Clone failed: %v", err)
	}
	if _, err := clone.Pwd(); err != nil {
		t.Fatalf("Clone Pwd failed: %v", err)
	}
	_ = clone.Close()
	if err := c1.KeepAlive(); err != nil && err != io.EOF {
		t.Fatalf("KeepAlive failed: %v", err)
	}
	_ = c1.Close()
}
