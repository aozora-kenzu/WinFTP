using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WinFTP.Services;

// Mengelola lokasi folder data portable relatif terhadap executable WinFTP
public sealed class PortablePaths
{
    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string SitesFilePath { get; }
    public string SettingsFilePath { get; }
    public string KeyFilePath { get; }
    public string KnownHostsFilePath { get; }
    public string WindowStateFilePath { get; }

    public PortablePaths(string? customBaseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(customBaseDirectory)
            ? AppContext.BaseDirectory
            : customBaseDirectory;

        DataDirectory = Path.Combine(BaseDirectory, "data");
        SitesFilePath = Path.Combine(DataDirectory, "sites.json");
        SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
        KeyFilePath = Path.Combine(DataDirectory, ".winftp.key");
        KnownHostsFilePath = Path.Combine(DataDirectory, "known_hosts.json");
        WindowStateFilePath = Path.Combine(DataDirectory, "window-state.json");
    }

    // Pastikan direktori data portable tersedia
    public void EnsureDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
    }
}

internal sealed class MasterKeyEnvelope
{
    public int Version { get; set; } = 1;
    public int Iterations { get; set; } = 210_000;
    public string Salt { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string WrappedKey { get; set; } = string.Empty;
}

// Enkripsi kredensial portable dengan AES-256-GCM (default DPAPI CurrentUser + opsional Master Password)
public sealed class CredentialProtector
{
    private const string Prefix = "enc:v1:";
    private const string ProtectedKeyPrefix = "dpapi:v1:";
    private const string MasterKeyPrefix = "master:v1:";
    private readonly PortablePaths _paths;
    private byte[]? _cachedKey;
    private bool _masterPasswordEnabled;
    private bool _isLocked;

    public CredentialProtector(PortablePaths paths)
    {
        _paths = paths;
        DetectKeyMode();
    }

    public bool IsMasterPasswordEnabled => _masterPasswordEnabled;
    public bool IsLocked => _isLocked;
    public string DataDirectory => _paths.DataDirectory;

    private void DetectKeyMode()
    {
        if (!File.Exists(_paths.KeyFilePath))
        {
            _masterPasswordEnabled = false;
            _isLocked = false;
            return;
        }

        try
        {
            var raw = File.ReadAllText(_paths.KeyFilePath);
            if (raw.StartsWith(MasterKeyPrefix, StringComparison.Ordinal))
            {
                _masterPasswordEnabled = true;
                _isLocked = _cachedKey is null;
                return;
            }
        }
        catch
        {
            // Fallback ke pemeriksaan biner standar
        }

        _masterPasswordEnabled = false;
        _isLocked = false;
    }

    public bool Unlock(string masterPassword)
    {
        if (!_masterPasswordEnabled)
        {
            _isLocked = false;
            return true;
        }

        if (string.IsNullOrEmpty(masterPassword) || !File.Exists(_paths.KeyFilePath))
            return false;

        try
        {
            var raw = File.ReadAllText(_paths.KeyFilePath);
            if (!raw.StartsWith(MasterKeyPrefix, StringComparison.Ordinal))
                return false;

            var env = JsonSerializer.Deserialize<MasterKeyEnvelope>(raw[MasterKeyPrefix.Length..]);
            if (env is null)
                return false;

            var salt = Convert.FromBase64String(env.Salt);
            var nonce = Convert.FromBase64String(env.Nonce);
            var tag = Convert.FromBase64String(env.Tag);
            var wrapped = Convert.FromBase64String(env.WrappedKey);
            var kek = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(masterPassword),
                salt,
                Math.Max(100_000, env.Iterations),
                HashAlgorithmName.SHA256,
                32);

            var dataKey = new byte[wrapped.Length];
            using var aes = new AesGcm(kek, tag.Length);
            aes.Decrypt(nonce, wrapped, tag, dataKey);

            if (dataKey.Length != 32)
                return false;

            _cachedKey = dataKey;
            _isLocked = false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Lock()
    {
        if (!_masterPasswordEnabled)
            return;

        if (_cachedKey is not null)
        {
            CryptographicOperations.ZeroMemory(_cachedKey);
            _cachedKey = null;
        }
        _isLocked = true;
    }

    public void SetMasterPassword(string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword))
            throw new ArgumentException("Master password cannot be empty.", nameof(newPassword));
        if (_isLocked)
            throw new InvalidOperationException("Unlock the vault before setting a master password.");

        var dataKey = GetOrCreateKey();
        WriteMasterProtectedKey(dataKey, newPassword);
        _masterPasswordEnabled = true;
        _isLocked = false;
    }

    public void ChangeMasterPassword(string oldPassword, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword))
            throw new ArgumentException("New master password cannot be empty.", nameof(newPassword));
        if (!_masterPasswordEnabled)
            throw new InvalidOperationException("Master password is not enabled.");

        if (!VerifyMasterPassword(oldPassword))
            throw new InvalidOperationException("Incorrect current master password.");

        var dataKey = GetOrCreateKey();
        WriteMasterProtectedKey(dataKey, newPassword);
    }

    public void RemoveMasterPassword(string currentPassword)
    {
        if (!_masterPasswordEnabled)
            return;

        if (!VerifyMasterPassword(currentPassword))
            throw new InvalidOperationException("Incorrect current master password.");

        var dataKey = GetOrCreateKey();
        ProtectKeyFile(dataKey);
        _masterPasswordEnabled = false;
        _isLocked = false;
    }

    private bool VerifyMasterPassword(string password)
    {
        if (string.IsNullOrEmpty(password) || !File.Exists(_paths.KeyFilePath))
            return false;

        try
        {
            var raw = File.ReadAllText(_paths.KeyFilePath);
            if (!raw.StartsWith(MasterKeyPrefix, StringComparison.Ordinal))
                return false;

            var env = JsonSerializer.Deserialize<MasterKeyEnvelope>(raw[MasterKeyPrefix.Length..]);
            if (env is null)
                return false;

            var salt = Convert.FromBase64String(env.Salt);
            var nonce = Convert.FromBase64String(env.Nonce);
            var tag = Convert.FromBase64String(env.Tag);
            var wrapped = Convert.FromBase64String(env.WrappedKey);
            var kek = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                Math.Max(100_000, env.Iterations),
                HashAlgorithmName.SHA256,
                32);

            var dataKey = new byte[wrapped.Length];
            using var aes = new AesGcm(kek, tag.Length);
            aes.Decrypt(nonce, wrapped, tag, dataKey);
            _cachedKey = dataKey;
            _isLocked = false;
            return dataKey.Length == 32;
        }
        catch
        {
            return false;
        }
    }

    public string Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return string.Empty;
        if (_isLocked)
            throw new InvalidOperationException("Vault is locked. Unlock with Master Password first.");

        var key = GetOrCreateKey();
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize); // 12 byte
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize]; // 16 byte

        using var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        var payload = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, payload, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipherBytes, 0, payload, nonce.Length + tag.Length, cipherBytes.Length);

        return Prefix + Convert.ToBase64String(payload);
    }

    public string Unprotect(string? protectedText)
    {
        if (string.IsNullOrEmpty(protectedText))
            return string.Empty;

        if (!protectedText.StartsWith(Prefix, StringComparison.Ordinal))
            return protectedText;

        if (_isLocked)
            return string.Empty;

        try
        {
            var raw = Convert.FromBase64String(protectedText[Prefix.Length..]);
            const int nonceLen = 12;
            const int tagLen = 16;
            if (raw.Length < nonceLen + tagLen)
                return string.Empty;

            var nonce = raw[..nonceLen];
            var tag = raw[nonceLen..(nonceLen + tagLen)];
            var cipher = raw[(nonceLen + tagLen)..];
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(GetOrCreateKey(), tagLen);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    private byte[] GetOrCreateKey()
    {
        if (_cachedKey is not null)
            return _cachedKey;

        if (_masterPasswordEnabled && _isLocked)
            throw new InvalidOperationException("Vault is locked.");

        _paths.EnsureDataDirectory();
        if (File.Exists(_paths.KeyFilePath))
        {
            var raw = File.ReadAllBytes(_paths.KeyFilePath);
            if (raw.Length > ProtectedKeyPrefix.Length &&
                Encoding.UTF8.GetString(raw, 0, ProtectedKeyPrefix.Length) == ProtectedKeyPrefix)
            {
                try
                {
                    var payload = Convert.FromBase64String(Encoding.UTF8.GetString(raw, ProtectedKeyPrefix.Length, raw.Length - ProtectedKeyPrefix.Length));
                    _cachedKey = ProtectedData.Unprotect(payload, null, DataProtectionScope.CurrentUser);
                    if (_cachedKey.Length == 32)
                        return _cachedKey;
                }
                catch
                {
                    _cachedKey = null;
                }
            }

            if (raw.Length == 32)
            {
                _cachedKey = raw;
                ProtectKeyFile(raw);
                return _cachedKey;
            }
        }

        _cachedKey = RandomNumberGenerator.GetBytes(32);
        ProtectKeyFile(_cachedKey);
        return _cachedKey;
    }

    private void WriteMasterProtectedKey(byte[] dataKey, string masterPassword)
    {
        _paths.EnsureDataDirectory();
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var wrapped = new byte[dataKey.Length];
        const int iterations = 210_000;

        var kek = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(masterPassword),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);

        using var aes = new AesGcm(kek, tag.Length);
        aes.Encrypt(nonce, dataKey, wrapped, tag);

        var env = new MasterKeyEnvelope
        {
            Version = 1,
            Iterations = iterations,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag),
            WrappedKey = Convert.ToBase64String(wrapped)
        };

        var json = JsonSerializer.Serialize(env);
        var tmp = _paths.KeyFilePath + ".tmp";
        File.WriteAllText(tmp, MasterKeyPrefix + json);
        File.Move(tmp, _paths.KeyFilePath, overwrite: true);
    }

    private void ProtectKeyFile(byte[] key)
    {
        _paths.EnsureDataDirectory();
        if (!OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(_paths.KeyFilePath, key);
            return;
        }

        var protectedKey = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
        var encoded = ProtectedKeyPrefix + Convert.ToBase64String(protectedKey);
        var tmp = _paths.KeyFilePath + ".tmp";
        File.WriteAllText(tmp, encoded);
        File.Move(tmp, _paths.KeyFilePath, overwrite: true);
    }
}
