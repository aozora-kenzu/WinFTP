package protocol

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"path"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/pkg/sftp"
	"golang.org/x/crypto/ssh"

	"winftp/internal/storage"
)

type SFTPClient struct {
	mu            sync.Mutex
	cfg           ConnectConfig
	knownHosts    *storage.KnownHostsStore
	hostKeyPrompt HostKeyPromptFunc
	log           LogFunc

	sshClient  *ssh.Client
	sftpClient *sftp.Client
	connected  bool
	isClone    bool
}

func NewSFTPClient(cfg ConnectConfig, knownHosts *storage.KnownHostsStore, prompt HostKeyPromptFunc, logFn LogFunc) *SFTPClient {
	if cfg.Port <= 0 {
		cfg.Port = 22
	}
	if cfg.TimeoutSec <= 0 {
		cfg.TimeoutSec = 15
	}
	return &SFTPClient{
		cfg:           cfg,
		knownHosts:    knownHosts,
		hostKeyPrompt: prompt,
		log:           logFn,
	}
}

func (c *SFTPClient) logMsg(level, msg string) {
	if c.log != nil {
		c.log(level, msg)
	}
}

func (c *SFTPClient) Connect(ctx context.Context) error {
	c.mu.Lock()
	defer c.mu.Unlock()

	if c.connected && c.sftpClient != nil {
		return nil
	}

	authMethods, err := buildSSHAuthMethods(c.cfg)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("SFTP auth setup failed: %v", err))
		return err
	}

	hostPort := net.JoinHostPort(c.cfg.Host, strconv.Itoa(c.cfg.Port))
	c.logMsg("INFO", fmt.Sprintf("Connecting to sftp://%s as %s", hostPort, c.cfg.Username))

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

	sshClient := ssh.NewClient(sshConn, chans, reqs)
	sftpClient, err := sftp.NewClient(sshClient)
	if err != nil {
		_ = sshClient.Close()
		c.logMsg("ERR", fmt.Sprintf("SFTP subsystem init failed: %v", err))
		return err
	}

	c.sshClient = sshClient
	c.sftpClient = sftpClient
	c.connected = true
	c.logMsg("RESP", fmt.Sprintf("Connected to SFTP %s", hostPort))
	return nil
}

func (c *SFTPClient) SSHClient() *ssh.Client {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected {
		return nil
	}
	return c.sshClient
}

func buildSSHAuthMethods(cfg ConnectConfig) ([]ssh.AuthMethod, error) {
	var methods []ssh.AuthMethod

	if cfg.AuthType == "key" && strings.TrimSpace(cfg.PrivateKeyPath) != "" {
		keyBytes, err := os.ReadFile(cfg.PrivateKeyPath)
		if err != nil {
			return nil, fmt.Errorf("read private key: %w", err)
		}
		var signer ssh.Signer
		if cfg.Passphrase != "" {
			signer, err = ssh.ParsePrivateKeyWithPassphrase(keyBytes, []byte(cfg.Passphrase))
		} else {
			signer, err = ssh.ParsePrivateKey(keyBytes)
		}
		if err != nil {
			return nil, fmt.Errorf("parse private key: %w", err)
		}
		methods = append(methods, ssh.PublicKeys(signer))
	}

	if cfg.Password != "" {
		pw := cfg.Password
		methods = append(methods, ssh.Password(pw))
		methods = append(methods, ssh.KeyboardInteractive(func(user, instruction string, questions []string, echos []bool) ([]string, error) {
			answers := make([]string, len(questions))
			for i := range questions {
				answers[i] = pw
			}
			return answers, nil
		}))
	}

	if len(methods) == 0 {
		return nil, errors.New("no authentication credentials provided (password or private key)")
	}
	return methods, nil
}

func makeSSHHostKeyCallback(
	ctx context.Context,
	cfg ConnectConfig,
	hostPort string,
	knownHosts *storage.KnownHostsStore,
	prompt HostKeyPromptFunc,
	logFn LogFunc,
) ssh.HostKeyCallback {
	return func(hostname string, remote net.Addr, key ssh.PublicKey) error {
		keyType := key.Type()
		pubBytes := key.Marshal()
		if knownHosts == nil {
			return nil
		}

		res := knownHosts.Check(hostPort, keyType, pubBytes)
		if res.Status == "known" {
			return nil
		}

		if prompt == nil {
			return fmt.Errorf("untrusted host key %s (%s)", res.Fingerprint, res.Status)
		}

		if logFn != nil {
			logFn("WARN", fmt.Sprintf("Host key %s for %s: %s", res.Status, hostPort, res.Fingerprint))
		}
		trust, remember, err := prompt(ctx, cfg.Host, cfg.Port, keyType, res.Fingerprint, res.Status, res.OldFingerprint)
		if err != nil {
			return err
		}
		if !trust {
			return errors.New("host key rejected by user")
		}
		if remember {
			if err := knownHosts.Trust(hostPort, keyType, pubBytes); err != nil {
				if logFn != nil {
					logFn("WARN", fmt.Sprintf("Failed to save known host: %v", err))
				}
			} else if logFn != nil {
				logFn("INFO", fmt.Sprintf("Trusted and saved host key for %s", hostPort))
			}
		}
		return nil
	}
}

func (c *SFTPClient) Close() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if c.isClone {
		// Clones share the multiplexed SSH/SFTP session
		c.connected = false
		return nil
	}
	var firstErr error
	if c.sftpClient != nil {
		if err := c.sftpClient.Close(); err != nil && firstErr == nil {
			firstErr = err
		}
		c.sftpClient = nil
	}
	if c.sshClient != nil {
		if err := c.sshClient.Close(); err != nil && firstErr == nil {
			firstErr = err
		}
		c.sshClient = nil
	}
	c.connected = false
	return firstErr
}

func (c *SFTPClient) IsConnected() bool {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.connected && c.sftpClient != nil
}

func (c *SFTPClient) client() (*sftp.Client, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.sftpClient == nil {
		return nil, errors.New("not connected")
	}
	return c.sftpClient, nil
}

func (c *SFTPClient) Pwd() (string, error) {
	sc, err := c.client()
	if err != nil {
		return "", err
	}
	wd, err := sc.Getwd()
	if err != nil {
		return "/", err
	}
	return CleanPosixPath(wd), nil
}

func (c *SFTPClient) List(remotePath string) ([]FileEntry, error) {
	sc, err := c.client()
	if err != nil {
		return nil, err
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "LIST "+target)
	infos, err := sc.ReadDir(target)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("LIST %s failed: %v", target, err))
		return nil, err
	}

	entries := make([]FileEntry, 0, len(infos))
	for _, info := range infos {
		name := info.Name()
		if name == "." || name == ".." {
			continue
		}
		fullPath := path.Join(target, name)
		isSymlink := info.Mode()&os.ModeSymlink != 0
		isDir := info.IsDir()
		size := info.Size()
		mode := info.Mode()

		if isSymlink {
			if targetInfo, err := sc.Stat(fullPath); err == nil {
				isDir = targetInfo.IsDir()
				if !isDir {
					size = targetInfo.Size()
				}
				mode = targetInfo.Mode()
			}
		}

		entries = append(entries, FileEntry{
			Name:        name,
			Path:        fullPath,
			Size:        size,
			IsDir:       isDir,
			IsSymlink:   isSymlink,
			ModTime:     info.ModTime().UTC().Format(time.RFC3339),
			ModTimeMs:   info.ModTime().UnixMilli(),
			Permissions: mode.String(),
			ModeOctal:   fmt.Sprintf("%04o", mode.Perm()),
			Extension:   ExtractExt(name, isDir),
		})
	}
	SortEntries(entries)
	return entries, nil
}

func (c *SFTPClient) Stat(remotePath string) (*FileEntry, error) {
	sc, err := c.client()
	if err != nil {
		return nil, err
	}
	target := CleanPosixPath(remotePath)
	info, err := sc.Stat(target)
	if err != nil {
		return nil, err
	}
	name := path.Base(target)
	isDir := info.IsDir()
	mode := info.Mode()
	return &FileEntry{
		Name:        name,
		Path:        target,
		Size:        info.Size(),
		IsDir:       isDir,
		ModTime:     info.ModTime().UTC().Format(time.RFC3339),
		ModTimeMs:   info.ModTime().UnixMilli(),
		Permissions: mode.String(),
		ModeOctal:   fmt.Sprintf("%04o", mode.Perm()),
		Extension:   ExtractExt(name, isDir),
	}, nil
}

func (c *SFTPClient) Mkdir(remotePath string) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "MKDIR "+target)
	if err := sc.MkdirAll(target); err != nil {
		c.logMsg("ERR", fmt.Sprintf("MKDIR %s failed: %v", target, err))
		return err
	}
	return nil
}

func (c *SFTPClient) Rename(oldPath, newPath string) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	oldClean := CleanPosixPath(oldPath)
	newClean := CleanPosixPath(newPath)
	c.logMsg("CMD", fmt.Sprintf("RENAME %s -> %s", oldClean, newClean))
	if err := sc.PosixRename(oldClean, newClean); err != nil {
		if err2 := sc.Rename(oldClean, newClean); err2 != nil {
			c.logMsg("ERR", fmt.Sprintf("RENAME failed: %v", err2))
			return err2
		}
	}
	return nil
}

func (c *SFTPClient) Delete(remotePath string, isDir bool) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "DELETE "+target)
	if !isDir {
		if err := sc.Remove(target); err != nil {
			c.logMsg("ERR", fmt.Sprintf("DELETE %s failed: %v", target, err))
			return err
		}
		return nil
	}
	if err := c.removeDirRecursive(sc, target); err != nil {
		c.logMsg("ERR", fmt.Sprintf("RMDIR %s failed: %v", target, err))
		return err
	}
	return nil
}

func (c *SFTPClient) removeDirRecursive(sc *sftp.Client, dirPath string) error {
	infos, err := sc.ReadDir(dirPath)
	if err != nil {
		return err
	}
	for _, info := range infos {
		name := info.Name()
		if name == "." || name == ".." {
			continue
		}
		child := path.Join(dirPath, name)
		if info.IsDir() {
			if err := c.removeDirRecursive(sc, child); err != nil {
				return err
			}
		} else {
			if err := sc.Remove(child); err != nil {
				return err
			}
		}
	}
	return sc.RemoveDirectory(dirPath)
}

func (c *SFTPClient) Chmod(remotePath string, mode uint32, recursive bool) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", fmt.Sprintf("CHMOD %04o %s", mode, target))
	perm := os.FileMode(mode)
	if err := sc.Chmod(target, perm); err != nil {
		c.logMsg("ERR", fmt.Sprintf("CHMOD %s failed: %v", target, err))
		return err
	}
	if !recursive {
		return nil
	}
	info, err := sc.Stat(target)
	if err != nil || !info.IsDir() {
		return nil
	}
	return c.chmodRecursive(sc, target, perm)
}

func (c *SFTPClient) chmodRecursive(sc *sftp.Client, dirPath string, perm os.FileMode) error {
	infos, err := sc.ReadDir(dirPath)
	if err != nil {
		return err
	}
	for _, info := range infos {
		name := info.Name()
		if name == "." || name == ".." {
			continue
		}
		child := path.Join(dirPath, name)
		if err := sc.Chmod(child, perm); err != nil {
			return err
		}
		if info.IsDir() {
			if err := c.chmodRecursive(sc, child, perm); err != nil {
				return err
			}
		}
	}
	return nil
}

func (c *SFTPClient) Download(ctx context.Context, remotePath string, w io.Writer, onProgress func(int64)) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	target := CleanPosixPath(remotePath)
	f, err := sc.Open(target)
	if err != nil {
		return err
	}
	defer f.Close()

	pw := &progressWriter{ctx: ctx, w: w, onProgress: onProgress}
	_, err = io.CopyBuffer(pw, f, make([]byte, 64*1024))
	return err
}

func (c *SFTPClient) Upload(ctx context.Context, r io.Reader, remotePath string, totalSize int64, onProgress func(int64)) error {
	sc, err := c.client()
	if err != nil {
		return err
	}
	target := CleanPosixPath(remotePath)
	parent := path.Dir(target)
	if parent != "" && parent != "/" {
		_ = sc.MkdirAll(parent)
	}
	f, err := sc.OpenFile(target, os.O_WRONLY|os.O_CREATE|os.O_TRUNC)
	if err != nil {
		return err
	}
	defer f.Close()

	pr := &progressReader{ctx: ctx, r: r, onProgress: onProgress}
	_, err = io.CopyBuffer(f, pr, make([]byte, 64*1024))
	return err
}

func (c *SFTPClient) ReadSmallFile(ctx context.Context, remotePath string, maxBytes int64) ([]byte, error) {
	sc, err := c.client()
	if err != nil {
		return nil, err
	}
	target := CleanPosixPath(remotePath)
	info, err := sc.Stat(target)
	if err != nil {
		return nil, err
	}
	if info.Size() > maxBytes {
		return nil, fmt.Errorf("file size (%d bytes) exceeds editor limit (%d bytes)", info.Size(), maxBytes)
	}
	var buf bytes.Buffer
	if err := c.Download(ctx, target, &buf, nil); err != nil {
		return nil, err
	}
	return buf.Bytes(), nil
}

func (c *SFTPClient) WriteSmallFile(ctx context.Context, remotePath string, data []byte) error {
	return c.Upload(ctx, bytes.NewReader(data), remotePath, int64(len(data)), nil)
}

func (c *SFTPClient) KeepAlive() error {
	c.mu.Lock()
	sshC := c.sshClient
	connected := c.connected
	c.mu.Unlock()
	if !connected || sshC == nil {
		return errors.New("not connected")
	}
	_, _, err := sshC.SendRequest("keepalive@openssh.com", true, nil)
	return err
}

func (c *SFTPClient) Clone(ctx context.Context) (RemoteClient, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.sftpClient == nil {
		return nil, errors.New("not connected")
	}
	// pkg/sftp supports concurrent reads/writes over a single SSH session
	return &SFTPClient{
		cfg:           c.cfg,
		knownHosts:    c.knownHosts,
		hostKeyPrompt: c.hostKeyPrompt,
		log:           c.log,
		sshClient:     c.sshClient,
		sftpClient:    c.sftpClient,
		connected:     true,
		isClone:       true,
	}, nil
}
