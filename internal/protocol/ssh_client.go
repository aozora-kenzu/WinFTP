package protocol

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"strconv"
	"sync"
	"time"

	"golang.org/x/crypto/ssh"

	"winftp/internal/storage"
)

type SSHOnlyClient struct {
	mu            sync.Mutex
	cfg           ConnectConfig
	knownHosts    *storage.KnownHostsStore
	hostKeyPrompt HostKeyPromptFunc
	log           LogFunc

	sshClient *ssh.Client
	connected bool
}

func NewSSHOnlyClient(cfg ConnectConfig, knownHosts *storage.KnownHostsStore, prompt HostKeyPromptFunc, logFn LogFunc) *SSHOnlyClient {
	if cfg.Port <= 0 {
		cfg.Port = 22
	}
	if cfg.TimeoutSec <= 0 {
		cfg.TimeoutSec = 15
	}
	return &SSHOnlyClient{
		cfg:           cfg,
		knownHosts:    knownHosts,
		hostKeyPrompt: prompt,
		log:           logFn,
	}
}

func (c *SSHOnlyClient) logMsg(level, msg string) {
	if c.log != nil {
		c.log(level, msg)
	}
}

func (c *SSHOnlyClient) Connect(ctx context.Context) error {
	c.mu.Lock()
	defer c.mu.Unlock()

	if c.connected && c.sshClient != nil {
		return nil
	}

	authMethods, err := buildSSHAuthMethods(c.cfg)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("SSH auth setup failed: %v", err))
		return err
	}

	hostPort := net.JoinHostPort(c.cfg.Host, strconv.Itoa(c.cfg.Port))
	c.logMsg("INFO", fmt.Sprintf("Connecting to ssh://%s as %s", hostPort, c.cfg.Username))

	sshCfg := &ssh.ClientConfig{
		User:            c.cfg.Username,
		Auth:            authMethods,
		Timeout:         time.Duration(c.cfg.TimeoutSec) * time.Second,
		HostKeyCallback: makeSSHHostKeyCallback(ctx, c.cfg, hostPort, c.knownHosts, c.hostKeyPrompt, c.log),
	}

	dialer := net.Dialer{Timeout: time.Duration(c.cfg.TimeoutSec) * time.Second}
	rawConn, err := dialer.DialContext(ctx, "tcp", hostPort)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("TCP dial failed (%s): %v", hostPort, err))
		return err
	}

	sshConn, chans, reqs, err := ssh.NewClientConn(rawConn, hostPort, sshCfg)
	if err != nil {
		_ = rawConn.Close()
		c.logMsg("ERR", fmt.Sprintf("SSH handshake/auth failed: %v", err))
		return err
	}

	c.sshClient = ssh.NewClient(sshConn, chans, reqs)
	c.connected = true
	c.logMsg("RESP", fmt.Sprintf("Connected to SSH %s", hostPort))
	return nil
}

func (c *SSHOnlyClient) Close() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	c.connected = false
	if c.sshClient != nil {
		err := c.sshClient.Close()
		c.sshClient = nil
		return err
	}
	return nil
}

func (c *SSHOnlyClient) IsConnected() bool {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.connected && c.sshClient != nil
}

func (c *SSHOnlyClient) SSHClient() *ssh.Client {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected {
		return nil
	}
	return c.sshClient
}

func (c *SSHOnlyClient) KeepAlive() error {
	c.mu.Lock()
	sc := c.sshClient
	connected := c.connected
	c.mu.Unlock()
	if !connected || sc == nil {
		return errors.New("not connected")
	}
	_, _, err := sc.SendRequest("keepalive@openssh.com", true, nil)
	return err
}

var errSSHOnly = errors.New("file browsing is not available in SSH-only mode")

func (c *SSHOnlyClient) Pwd() (string, error)                   { return "/", nil }
func (c *SSHOnlyClient) List(string) ([]FileEntry, error)       { return nil, errSSHOnly }
func (c *SSHOnlyClient) Stat(string) (*FileEntry, error)        { return nil, errSSHOnly }
func (c *SSHOnlyClient) Mkdir(string) error                     { return errSSHOnly }
func (c *SSHOnlyClient) Rename(string, string) error            { return errSSHOnly }
func (c *SSHOnlyClient) Delete(string, bool) error              { return errSSHOnly }
func (c *SSHOnlyClient) Chmod(string, uint32, bool) error       { return errSSHOnly }
func (c *SSHOnlyClient) Download(context.Context, string, io.Writer, func(int64)) error {
	return errSSHOnly
}
func (c *SSHOnlyClient) Upload(context.Context, io.Reader, string, int64, func(int64)) error {
	return errSSHOnly
}
func (c *SSHOnlyClient) ReadSmallFile(context.Context, string, int64) ([]byte, error) {
	return nil, errSSHOnly
}
func (c *SSHOnlyClient) WriteSmallFile(context.Context, string, []byte) error {
	return errSSHOnly
}
func (c *SSHOnlyClient) Clone(context.Context) (RemoteClient, error) {
	return nil, errSSHOnly
}
