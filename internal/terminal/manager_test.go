package terminal

import (
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"encoding/base64"
	"encoding/binary"
	"fmt"
	"io"
	"net"
	"strings"
	"sync"
	"testing"
	"time"

	"golang.org/x/crypto/ssh"

	"winftp/internal/protocol"
	"winftp/internal/storage"
)

type sshMockResize struct {
	Cols uint32
	Rows uint32
}

func startTestSSHServer(t *testing.T) (string, int, chan sshMockResize, func()) {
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
			if c.User() == "admin" && string(pass) == "pass123" {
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

	resizeCh := make(chan sshMockResize, 16)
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
						_ = newChannel.Reject(ssh.UnknownChannelType, "unknown")
						continue
					}
					ch, requests, err := newChannel.Accept()
					if err != nil {
						continue
					}
					go func(channel ssh.Channel, in <-chan *ssh.Request) {
						defer channel.Close()
						for req := range in {
							switch req.Type {
							case "pty-req":
								_ = req.Reply(true, nil)
							case "window-change":
								if len(req.Payload) >= 8 {
									cols := binary.BigEndian.Uint32(req.Payload[0:4])
									rows := binary.BigEndian.Uint32(req.Payload[4:8])
									resizeCh <- sshMockResize{Cols: cols, Rows: rows}
								}
								_ = req.Reply(true, nil)
							case "shell":
								_ = req.Reply(true, nil)
								_, _ = channel.Write([]byte("READY$ "))
								go func() {
									_, _ = io.Copy(channel, channel)
									_ = channel.Close()
								}()
							default:
								_ = req.Reply(false, nil)
							}
						}
					}(ch, requests)
				}
			}(conn)
		}
	}()

	tcpAddr := ln.Addr().(*net.TCPAddr)
	return tcpAddr.IP.String(), tcpAddr.Port, resizeCh, func() {
		_ = ln.Close()
		<-done
	}
}

func TestSSHTerminalLifecycle(t *testing.T) {
	host, port, resizeCh, stop := startTestSSHServer(t)
	defer stop()

	kh := storage.NewKnownHostsStore(t.TempDir())
	_ = kh.Load()

	client := protocol.NewSSHOnlyClient(
		protocol.ConnectConfig{
			Protocol:   "ssh",
			Host:       host,
			Port:       port,
			Username:   "admin",
			Password:   "pass123",
			AuthType:   "password",
			TimeoutSec: 5,
		},
		kh,
		func(ctx context.Context, h string, p int, keyType, fp, status, oldFp string) (bool, bool, error) {
			return true, true, nil
		},
		nil,
	)

	if err := client.Connect(context.Background()); err != nil {
		t.Fatalf("SSHOnlyClient Connect failed: %v", err)
	}
	defer client.Close()

	var outMu sync.Mutex
	var collected strings.Builder
	closedCh := make(chan TerminalClosedEvent, 1)

	mgr := NewManager(
		func(ev TerminalDataEvent) {
			raw, err := base64.StdEncoding.DecodeString(ev.DataB64)
			if err == nil {
				outMu.Lock()
				collected.Write(raw)
				outMu.Unlock()
			}
		},
		func(ev TerminalClosedEvent) {
			select {
			case closedCh <- ev:
			default:
			}
		},
		nil,
	)
	defer mgr.CloseAll()

	if err := mgr.Open("tab-1", client.SSHClient(), 100, 32, "/var/www"); err != nil {
		t.Fatalf("Open failed: %v", err)
	}
	if !mgr.IsOpen("tab-1") {
		t.Fatal("expected terminal session to be open")
	}

	if err := mgr.Resize("tab-1", 120, 40); err != nil {
		t.Fatalf("Resize failed: %v", err)
	}
	select {
	case r := <-resizeCh:
		if r.Cols != 120 || r.Rows != 40 {
			t.Fatalf("unexpected resize payload: %+v", r)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("timed out waiting for window-change event")
	}

	if err := mgr.Write("tab-1", "echo winftp-ssh-ok\n"); err != nil {
		t.Fatalf("Write failed: %v", err)
	}

	deadline := time.Now().Add(2 * time.Second)
	for time.Now().Before(deadline) {
		outMu.Lock()
		got := collected.String()
		outMu.Unlock()
		if strings.Contains(got, "READY$") &&
			strings.Contains(got, "cd '/var/www'") &&
			strings.Contains(got, "echo winftp-ssh-ok") {
			break
		}
		time.Sleep(30 * time.Millisecond)
	}

	outMu.Lock()
	finalOut := collected.String()
	outMu.Unlock()
	if !strings.Contains(finalOut, "echo winftp-ssh-ok") {
		t.Fatalf("expected echoed command in terminal output, got %q", finalOut)
	}

	if err := mgr.Close("tab-1"); err != nil {
		t.Fatalf("Close failed: %v", err)
	}
	if mgr.IsOpen("tab-1") {
		t.Fatal("expected terminal session to be closed")
	}
}
