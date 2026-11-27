package protocol

import (
	"bytes"
	"context"
	"crypto/tls"
	"errors"
	"fmt"
	"io"
	"net"
	"path"
	"strconv"
	"sync"
	"time"

	"github.com/jlaffaye/ftp"
)

type FTPClient struct {
	mu        sync.Mutex
	cfg       ConnectConfig
	log       LogFunc
	conn      *ftp.ServerConn
	connected bool
}

func NewFTPClient(cfg ConnectConfig, logFn LogFunc) *FTPClient {
	if cfg.Port <= 0 {
		if cfg.Protocol == "ftps_implicit" {
			cfg.Port = 990
		} else {
			cfg.Port = 21
		}
	}
	if cfg.TimeoutSec <= 0 {
		cfg.TimeoutSec = 15
	}
	return &FTPClient{
		cfg: cfg,
		log: logFn,
	}
}

func (c *FTPClient) logMsg(level, msg string) {
	if c.log != nil {
		c.log(level, msg)
	}
}

func (c *FTPClient) Connect(ctx context.Context) error {
	c.mu.Lock()
	defer c.mu.Unlock()

	if c.connected && c.conn != nil {
		return nil
	}

	addr := net.JoinHostPort(c.cfg.Host, strconv.Itoa(c.cfg.Port))
	timeout := time.Duration(c.cfg.TimeoutSec) * time.Second

	opts := []ftp.DialOption{
		ftp.DialWithContext(ctx),
		ftp.DialWithTimeout(timeout),
		ftp.DialWithForceListHidden(true),
		ftp.DialWithTrustPasvIP(true),
	}

	if !c.cfg.PassiveMode {
		opts = append(opts, ftp.DialWithDisabledEPSV(true))
	}

	tlsCfg := &tls.Config{
		ServerName:         c.cfg.Host,
		InsecureSkipVerify: c.cfg.AllowInsecureTLS,
		MinVersion:         tls.VersionTLS12,
	}

	switch c.cfg.Protocol {
	case "ftps_explicit":
		c.logMsg("INFO", fmt.Sprintf("Connecting to ftps://%s (Explicit TLS)", addr))
		opts = append(opts, ftp.DialWithExplicitTLS(tlsCfg))
	case "ftps_implicit":
		c.logMsg("INFO", fmt.Sprintf("Connecting to ftps://%s (Implicit TLS)", addr))
		opts = append(opts, ftp.DialWithTLS(tlsCfg))
	default:
		c.logMsg("INFO", fmt.Sprintf("Connecting to ftp://%s", addr))
	}

	conn, err := ftp.Dial(addr, opts...)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("FTP dial failed (%s): %v", addr, err))
		return err
	}

	user := c.cfg.Username
	if user == "" {
		user = "anonymous"
	}
	c.logMsg("CMD", fmt.Sprintf("USER %s", user))
	if err := conn.Login(user, c.cfg.Password); err != nil {
		_ = conn.Quit()
		c.logMsg("ERR", fmt.Sprintf("FTP login failed: %v", err))
		return err
	}

	c.conn = conn
	c.connected = true
	c.logMsg("RESP", fmt.Sprintf("Connected to %s", addr))
	return nil
}

func (c *FTPClient) Close() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	c.connected = false
	if c.conn != nil {
		err := c.conn.Quit()
		c.conn = nil
		return err
	}
	return nil
}

func (c *FTPClient) IsConnected() bool {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.connected && c.conn != nil
}

func (c *FTPClient) Pwd() (string, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return "", errors.New("not connected")
	}
	wd, err := c.conn.CurrentDir()
	if err != nil {
		return "/", err
	}
	return CleanPosixPath(wd), nil
}

func (c *FTPClient) List(remotePath string) ([]FileEntry, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return nil, errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "LIST "+target)
	raw, err := c.conn.List(target)
	if err != nil {
		c.logMsg("ERR", fmt.Sprintf("LIST %s failed: %v", target, err))
		return nil, err
	}

	entries := make([]FileEntry, 0, len(raw))
	for _, e := range raw {
		if e.Name == "." || e.Name == ".." {
			continue
		}
		isDir := e.Type == ftp.EntryTypeFolder
		isLink := e.Type == ftp.EntryTypeLink
		perms := "-rw-r--r--"
		modeOctal := "0644"
		if isDir {
			perms = "drwxr-xr-x"
			modeOctal = "0755"
		} else if isLink {
			perms = "lrwxrwxrwx"
			modeOctal = "0777"
		}
		entries = append(entries, FileEntry{
			Name:        e.Name,
			Path:        path.Join(target, e.Name),
			Size:        int64(e.Size),
			IsDir:       isDir,
			IsSymlink:   isLink,
			ModTime:     e.Time.UTC().Format(time.RFC3339),
			ModTimeMs:   e.Time.UnixMilli(),
			Permissions: perms,
			ModeOctal:   modeOctal,
			Extension:   ExtractExt(e.Name, isDir),
		})
	}
	SortEntries(entries)
	return entries, nil
}

func (c *FTPClient) Stat(remotePath string) (*FileEntry, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return nil, errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	if target == "/" {
		return &FileEntry{
			Name:        "/",
			Path:        "/",
			IsDir:       true,
			Permissions: "drwxr-xr-x",
			ModeOctal:   "0755",
		}, nil
	}

	if e, err := c.conn.GetEntry(target); err == nil && e != nil {
		isDir := e.Type == ftp.EntryTypeFolder
		isLink := e.Type == ftp.EntryTypeLink
		return &FileEntry{
			Name:        path.Base(target),
			Path:        target,
			Size:        int64(e.Size),
			IsDir:       isDir,
			IsSymlink:   isLink,
			ModTime:     e.Time.UTC().Format(time.RFC3339),
			ModTimeMs:   e.Time.UnixMilli(),
			Permissions: map[bool]string{true: "drwxr-xr-x", false: "-rw-r--r--"}[isDir],
			ModeOctal:   map[bool]string{true: "0755", false: "0644"}[isDir],
			Extension:   ExtractExt(path.Base(target), isDir),
		}, nil
	}

	parent := path.Dir(target)
	base := path.Base(target)
	raw, err := c.conn.List(parent)
	if err != nil {
		return nil, err
	}
	for _, e := range raw {
		if e.Name == base {
			isDir := e.Type == ftp.EntryTypeFolder
			isLink := e.Type == ftp.EntryTypeLink
			return &FileEntry{
				Name:        base,
				Path:        target,
				Size:        int64(e.Size),
				IsDir:       isDir,
				IsSymlink:   isLink,
				ModTime:     e.Time.UTC().Format(time.RFC3339),
				ModTimeMs:   e.Time.UnixMilli(),
				Permissions: map[bool]string{true: "drwxr-xr-x", false: "-rw-r--r--"}[isDir],
				ModeOctal:   map[bool]string{true: "0755", false: "0644"}[isDir],
				Extension:   ExtractExt(base, isDir),
			}, nil
		}
	}
	return nil, fmt.Errorf("path not found: %s", target)
}

func (c *FTPClient) Mkdir(remotePath string) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "MKD "+target)
	if err := c.mkdirAllLocked(target); err != nil {
		c.logMsg("ERR", fmt.Sprintf("MKD %s failed: %v", target, err))
		return err
	}
	return nil
}

func (c *FTPClient) mkdirAllLocked(target string) error {
	if target == "/" || target == "" {
		return nil
	}
	if err := c.conn.MakeDir(target); err == nil {
		return nil
	}
	parent := path.Dir(target)
	if parent != "/" && parent != "." {
		_ = c.mkdirAllLocked(parent)
	}
	// Check if already exists via List/ChangeDir fallback
	if entries, err := c.conn.List(parent); err == nil {
		base := path.Base(target)
		for _, e := range entries {
			if e.Name == base && e.Type == ftp.EntryTypeFolder {
				return nil
			}
		}
	}
	return c.conn.MakeDir(target)
}

func (c *FTPClient) Rename(oldPath, newPath string) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	oldClean := CleanPosixPath(oldPath)
	newClean := CleanPosixPath(newPath)
	c.logMsg("CMD", fmt.Sprintf("RNFR/RNTO %s -> %s", oldClean, newClean))
	if err := c.conn.Rename(oldClean, newClean); err != nil {
		c.logMsg("ERR", fmt.Sprintf("Rename failed: %v", err))
		return err
	}
	return nil
}

func (c *FTPClient) Delete(remotePath string, isDir bool) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	c.logMsg("CMD", "DELE "+target)
	if !isDir {
		if err := c.conn.Delete(target); err != nil {
			c.logMsg("ERR", fmt.Sprintf("DELE %s failed: %v", target, err))
			return err
		}
		return nil
	}
	if err := c.conn.RemoveDirRecur(target); err != nil {
		c.logMsg("ERR", fmt.Sprintf("RMD %s failed: %v", target, err))
		return err
	}
	return nil
}

func (c *FTPClient) Chmod(remotePath string, mode uint32, recursive bool) error {
	return errors.New("CHMOD is only supported on SFTP servers in this client")
}

func (c *FTPClient) Download(ctx context.Context, remotePath string, w io.Writer, onProgress func(int64)) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	resp, err := c.conn.Retr(target)
	if err != nil {
		return err
	}
	defer resp.Close()

	pw := &progressWriter{ctx: ctx, w: w, onProgress: onProgress}
	_, err = io.CopyBuffer(pw, resp, make([]byte, 64*1024))
	return err
}

func (c *FTPClient) Upload(ctx context.Context, r io.Reader, remotePath string, totalSize int64, onProgress func(int64)) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	target := CleanPosixPath(remotePath)
	parent := path.Dir(target)
	if parent != "" && parent != "/" {
		_ = c.mkdirAllLocked(parent)
	}
	pr := &progressReader{ctx: ctx, r: r, onProgress: onProgress}
	return c.conn.Stor(target, pr)
}

func (c *FTPClient) ReadSmallFile(ctx context.Context, remotePath string, maxBytes int64) ([]byte, error) {
	info, err := c.Stat(remotePath)
	if err == nil && info.Size > maxBytes {
		return nil, fmt.Errorf("file size (%d bytes) exceeds editor limit (%d bytes)", info.Size, maxBytes)
	}
	var buf bytes.Buffer
	if err := c.Download(ctx, remotePath, &buf, nil); err != nil {
		return nil, err
	}
	if int64(buf.Len()) > maxBytes {
		return nil, fmt.Errorf("file size exceeds editor limit (%d bytes)", maxBytes)
	}
	return buf.Bytes(), nil
}

func (c *FTPClient) WriteSmallFile(ctx context.Context, remotePath string, data []byte) error {
	return c.Upload(ctx, bytes.NewReader(data), remotePath, int64(len(data)), nil)
}

func (c *FTPClient) KeepAlive() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if !c.connected || c.conn == nil {
		return errors.New("not connected")
	}
	return c.conn.NoOp()
}

func (c *FTPClient) Clone(ctx context.Context) (RemoteClient, error) {
	clone := NewFTPClient(c.cfg, c.log)
	if err := clone.Connect(ctx); err != nil {
		return nil, err
	}
	return clone, nil
}
