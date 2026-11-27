package storage

import (
	"crypto/aes"
	"crypto/cipher"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"

	"golang.org/x/crypto/argon2"
	"golang.org/x/crypto/pbkdf2"
)

const (
	VaultModePortable = "portable"
	VaultModeMaster   = "master"
)

var (
	ErrInvalidVault       = errors.New("invalid vault format")
	ErrMasterPasswordReq  = errors.New("master password required")
	ErrWrongMasterPass    = errors.New("incorrect master password")
	portableVaultPassSeed = []byte("winftp-portable-vault-v1")
)

type vaultEnvelope struct {
	Version    int    `json:"version"`
	Mode       string `json:"mode"`
	Salt       string `json:"salt"`
	Nonce      string `json:"nonce"`
	Ciphertext string `json:"ciphertext"`
}

func deriveKey(mode, masterPassword string, salt []byte) ([]byte, error) {
	switch mode {
	case VaultModePortable:
		return pbkdf2.Key(portableVaultPassSeed, salt, 100000, 32, sha256.New), nil
	case VaultModeMaster:
		if masterPassword == "" {
			return nil, ErrMasterPasswordReq
		}
		return argon2.IDKey([]byte(masterPassword), salt, 2, 64*1024, 4, 32), nil
	default:
		return nil, ErrInvalidVault
	}
}

// EncryptVault encrypts plaintext JSON using AES-256-GCM in portable or master-password mode.
func EncryptVault(plaintext []byte, masterPassword string) ([]byte, error) {
	mode := VaultModePortable
	if masterPassword != "" {
		mode = VaultModeMaster
	}

	salt := make([]byte, 16)
	if _, err := io.ReadFull(rand.Reader, salt); err != nil {
		return nil, fmt.Errorf("generate salt: %w", err)
	}

	key, err := deriveKey(mode, masterPassword, salt)
	if err != nil {
		return nil, err
	}

	block, err := aes.NewCipher(key)
	if err != nil {
		return nil, err
	}
	gcm, err := cipher.NewGCM(block)
	if err != nil {
		return nil, err
	}

	nonce := make([]byte, gcm.NonceSize())
	if _, err := io.ReadFull(rand.Reader, nonce); err != nil {
		return nil, fmt.Errorf("generate nonce: %w", err)
	}

	ct := gcm.Seal(nil, nonce, plaintext, []byte(mode))
	env := vaultEnvelope{
		Version:    1,
		Mode:       mode,
		Salt:       base64.StdEncoding.EncodeToString(salt),
		Nonce:      base64.StdEncoding.EncodeToString(nonce),
		Ciphertext: base64.StdEncoding.EncodeToString(ct),
	}
	return json.MarshalIndent(env, "", "  ")
}

// PeekVaultMode reads the vault encryption mode without decrypting.
func PeekVaultMode(data []byte) (string, error) {
	var env vaultEnvelope
	if err := json.Unmarshal(data, &env); err != nil || env.Version != 1 {
		return "", ErrInvalidVault
	}
	if env.Mode != VaultModePortable && env.Mode != VaultModeMaster {
		return "", ErrInvalidVault
	}
	return env.Mode, nil
}

// DecryptVault decrypts an encrypted vault envelope and returns plaintext, mode, and error.
func DecryptVault(data []byte, masterPassword string) ([]byte, string, error) {
	var env vaultEnvelope
	if err := json.Unmarshal(data, &env); err != nil || env.Version != 1 {
		return nil, "", ErrInvalidVault
	}

	salt, err := base64.StdEncoding.DecodeString(env.Salt)
	if err != nil {
		return nil, "", ErrInvalidVault
	}
	nonce, err := base64.StdEncoding.DecodeString(env.Nonce)
	if err != nil {
		return nil, "", ErrInvalidVault
	}
	ct, err := base64.StdEncoding.DecodeString(env.Ciphertext)
	if err != nil {
		return nil, "", ErrInvalidVault
	}

	key, err := deriveKey(env.Mode, masterPassword, salt)
	if err != nil {
		return nil, env.Mode, err
	}

	block, err := aes.NewCipher(key)
	if err != nil {
		return nil, env.Mode, err
	}
	gcm, err := cipher.NewGCM(block)
	if err != nil {
		return nil, env.Mode, err
	}
	if len(nonce) != gcm.NonceSize() {
		return nil, env.Mode, ErrInvalidVault
	}

	plaintext, err := gcm.Open(nil, nonce, ct, []byte(env.Mode))
	if err != nil {
		if env.Mode == VaultModeMaster {
			return nil, env.Mode, ErrWrongMasterPass
		}
		return nil, env.Mode, ErrInvalidVault
	}
	return plaintext, env.Mode, nil
}
