package protocol

import (
	"context"
	"io"
	"path"
	"sort"
	"strings"

	"golang.org/x/crypto/ssh"
)

type SSHCapable interface {
	SSHClient() *ssh.Client
}

type ConnectConfig struct {
	Protocol         string `json:"protocol"` // ftp, ftps_explicit, ftps_implicit, sftp, ssh
	Host             string `json:"host"`
	Port             int    `json:"port"`
	Username         string `json:"username"`
	Password         string `json:"password"`
	AuthType         string `json:"authType"` // password, key
	PrivateKeyPath   string `json:"privateKeyPath"`
	Passphrase       string `json:"passphrase"`
	AllowInsecureTLS bool   `json:"allowInsecureTls"`
	PassiveMode      bool   `json:"passiveMode"`
	TimeoutSec       int    `json:"timeoutSec"`
}

type FileEntry struct {
	Name        string `json:"name"`
	Path        string `json:"path"`
	Size        int64  `json:"size"`
	IsDir       bool   `json:"isDir"`
	IsSymlink   bool   `json:"isSymlink"`
	ModTime     string `json:"modTime"`
	ModTimeMs   int64  `json:"modTimeMs"`
	Permissions string `json:"permissions"`
	ModeOctal   string `json:"modeOctal"`
	Owner       string `json:"owner"`
	Group       string `json:"group"`
	Extension   string `json:"extension"`
}

type LogFunc func(level, message string)

type HostKeyPromptFunc func(ctx context.Context, host string, port int, keyType, fingerprint, status, oldFingerprint string) (trust bool, remember bool, err error)

type RemoteClient interface {
	Connect(ctx context.Context) error
	Close() error
	IsConnected() bool
	Pwd() (string, error)
	List(remotePath string) ([]FileEntry, error)
	Stat(remotePath string) (*FileEntry, error)
	Mkdir(remotePath string) error
	Rename(oldPath, newPath string) error
	Delete(remotePath string, isDir bool) error
	Chmod(remotePath string, mode uint32, recursive bool) error
	Download(ctx context.Context, remotePath string, w io.Writer, onProgress func(int64)) error
	Upload(ctx context.Context, r io.Reader, remotePath string, totalSize int64, onProgress func(int64)) error
	ReadSmallFile(ctx context.Context, remotePath string, maxBytes int64) ([]byte, error)
	WriteSmallFile(ctx context.Context, remotePath string, data []byte) error
	KeepAlive() error
	Clone(ctx context.Context) (RemoteClient, error)
}

func SortEntries(entries []FileEntry) {
	sort.Slice(entries, func(i, j int) bool {
		if entries[i].IsDir != entries[j].IsDir {
			return entries[i].IsDir
		}
		return strings.ToLower(entries[i].Name) < strings.ToLower(entries[j].Name)
	})
}

func CleanPosixPath(p string) string {
	if p == "" {
		return "/"
	}
	cleaned := path.Clean(p)
	if !strings.HasPrefix(cleaned, "/") {
		cleaned = "/" + cleaned
	}
	return cleaned
}

func ExtractExt(name string, isDir bool) string {
	if isDir {
		return ""
	}
	ext := strings.TrimPrefix(strings.ToLower(path.Ext(name)), ".")
	return ext
}

type progressReader struct {
	ctx        context.Context
	r          io.Reader
	total      int64
	onProgress func(int64)
}

func (p *progressReader) Read(buf []byte) (int, error) {
	if p.ctx != nil {
		select {
		case <-p.ctx.Done():
			return 0, p.ctx.Err()
		default:
		}
	}
	n, err := p.r.Read(buf)
	if n > 0 {
		p.total += int64(n)
		if p.onProgress != nil {
			p.onProgress(p.total)
		}
	}
	return n, err
}

type progressWriter struct {
	ctx        context.Context
	w          io.Writer
	total      int64
	onProgress func(int64)
}

func (p *progressWriter) Write(buf []byte) (int, error) {
	if p.ctx != nil {
		select {
		case <-p.ctx.Done():
			return 0, p.ctx.Err()
		default:
		}
	}
	n, err := p.w.Write(buf)
	if n > 0 {
		p.total += int64(n)
		if p.onProgress != nil {
			p.onProgress(p.total)
		}
	}
	return n, err
}
