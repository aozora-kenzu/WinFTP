using System.Security.Cryptography;
using System.Text.Json;
using WinFTP.Models;

namespace WinFTP.Services;

public sealed record KnownHostCheckResult(
    string Status, // "known", "unknown", "mismatch"
    string Fingerprint,
    string OldFingerprint,
    string KeyType);

// Layanan penyimpanan dan verifikasi SSH/SFTP host key berbasis TOFU (SHA-256)
public sealed class KnownHostsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly PortablePaths _paths;
    private readonly object _sync = new();
    private readonly Dictionary<string, KnownHostEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public KnownHostsService(PortablePaths paths)
    {
        _paths = paths;
        Load();
    }

    public static string ComputeSha256Fingerprint(byte[] hostKeyBytes)
    {
        var hash = SHA256.HashData(hostKeyBytes);
        var b64 = Convert.ToBase64String(hash).TrimEnd('=');
        return "SHA256:" + b64;
    }

    public void Load()
    {
        lock (_sync)
        {
            _entries.Clear();
            try
            {
                if (!File.Exists(_paths.KnownHostsFilePath))
                    return;

                var json = File.ReadAllText(_paths.KnownHostsFilePath);
                var list = JsonSerializer.Deserialize<List<KnownHostEntry>>(json, JsonOptions);
                if (list is null)
                    return;

                foreach (var entry in list)
                {
                    if (!string.IsNullOrWhiteSpace(entry.HostPort))
                        _entries[entry.HostPort] = entry;
                }
            }
            catch
            {
                // Abaikan jika file known_hosts rusak
            }
        }
    }

    public KnownHostCheckResult Check(string hostPort, string keyType, byte[] hostKeyBytes)
    {
        var fp = ComputeSha256Fingerprint(hostKeyBytes);
        var b64 = Convert.ToBase64String(hostKeyBytes);

        lock (_sync)
        {
            if (!_entries.TryGetValue(hostPort, out var existing))
                return new KnownHostCheckResult("unknown", fp, string.Empty, keyType);

            if (string.Equals(existing.PublicKeyBase64, b64, StringComparison.Ordinal) &&
                string.Equals(existing.KeyType, keyType, StringComparison.Ordinal))
            {
                return new KnownHostCheckResult("known", fp, string.Empty, keyType);
            }

            return new KnownHostCheckResult("mismatch", fp, existing.Fingerprint, keyType);
        }
    }

    public void Trust(string hostPort, string keyType, byte[] hostKeyBytes)
    {
        lock (_sync)
        {
            _entries[hostPort] = new KnownHostEntry
            {
                HostPort = hostPort,
                KeyType = keyType,
                Fingerprint = ComputeSha256Fingerprint(hostKeyBytes),
                PublicKeyBase64 = Convert.ToBase64String(hostKeyBytes),
                AddedAt = DateTime.UtcNow.ToString("O")
            };
            SaveLocked();
        }
    }

    public List<KnownHostEntry> List()
    {
        lock (_sync)
        {
            return _entries.Values
                .OrderBy(e => e.HostPort, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public void Remove(string hostPort)
    {
        lock (_sync)
        {
            if (_entries.Remove(hostPort))
                SaveLocked();
        }
    }

    private void SaveLocked()
    {
        _paths.EnsureDataDirectory();
        var list = _entries.Values
            .OrderBy(e => e.HostPort, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var json = JsonSerializer.Serialize(list, JsonOptions);
        var tmp = _paths.KnownHostsFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _paths.KnownHostsFilePath, overwrite: true);
    }
}
