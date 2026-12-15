using System.Text.Json;
using WinFTP.Models;

namespace WinFTP.Services;

internal sealed class SiteExportEnvelope
{
    public int Version { get; set; } = 1;
    public string ExportedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public string App { get; set; } = "WinFTP";
    public List<SiteExportItem> Sites { get; set; } = [];
}

internal sealed class SiteExportItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = "General";
    public string Color { get; set; } = "#58a6ff";
    public FtpProtocol Protocol { get; set; } = FtpProtocol.Sftp;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 22;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string PrivateKeyPath { get; set; } = string.Empty;
    public string Passphrase { get; set; } = string.Empty;
    public string DefaultLocalPath { get; set; } = string.Empty;
    public string DefaultRemotePath { get; set; } = "/";
    public bool PassiveMode { get; set; } = true;
    public bool AcceptAnyCertificate { get; set; }
    public int TimeoutSec { get; set; } = 15;
}

// Layanan simpan & muat daftar situs, pengaturan, dan backup JSON ke folder ./data secara portable
public sealed class SiteStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly PortablePaths _paths;

    public SiteStorageService(PortablePaths paths)
    {
        _paths = paths;
    }

    public bool HasLoadError { get; private set; }
    public string LastLoadError { get; private set; } = string.Empty;

    public List<SiteProfile> LoadSites()
    {
        try
        {
            if (!File.Exists(_paths.SitesFilePath))
            {
                HasLoadError = false;
                LastLoadError = string.Empty;
                return [];
            }

            var json = File.ReadAllText(_paths.SitesFilePath);
            var loaded = JsonSerializer.Deserialize<List<SiteProfile>>(json, JsonOptions);
            if (loaded is null)
                throw new InvalidDataException("sites.json does not contain a valid JSON array of site profiles.");

            HasLoadError = false;
            LastLoadError = string.Empty;
            return loaded;
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            LastLoadError = ex.Message;
            throw new IOException($"Failed to load site profiles from '{_paths.SitesFilePath}': {ex.Message}", ex);
        }
    }

    public void SaveSites(IEnumerable<SiteProfile> sites)
    {
        if (HasLoadError)
        {
            throw new InvalidOperationException(
                $"Refusing to overwrite '{_paths.SitesFilePath}' while previous profile load failed ({LastLoadError}). Repair or recover the file first.");
        }

        _paths.EnsureDataDirectory();
        var json = JsonSerializer.Serialize(sites.ToList(), JsonOptions);
        var tmp = _paths.SitesFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _paths.SitesFilePath, overwrite: true);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(_paths.SettingsFilePath))
                return new AppSettings();

            var json = File.ReadAllText(_paths.SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Sanitize();
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        settings.Sanitize();
        _paths.EnsureDataDirectory();
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tmp = _paths.SettingsFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _paths.SettingsFilePath, overwrite: true);
    }

    public string ExportSitesJson(IEnumerable<SiteProfile> sites, CredentialProtector protector, bool includeSecrets)
    {
        var env = new SiteExportEnvelope
        {
            Version = 1,
            ExportedAt = DateTime.UtcNow.ToString("O"),
            App = "WinFTP",
            Sites = sites.Select(s => new SiteExportItem
            {
                Id = s.Id,
                Name = s.Name,
                Group = s.Group,
                Color = s.SafeColor,
                Protocol = s.Protocol,
                Host = s.Host,
                Port = s.Port,
                Username = s.Username,
                Password = includeSecrets ? protector.Unprotect(s.EncryptedPassword) : string.Empty,
                PrivateKeyPath = s.PrivateKeyPath,
                Passphrase = includeSecrets ? protector.Unprotect(s.EncryptedPassphrase) : string.Empty,
                DefaultLocalPath = s.DefaultLocalPath,
                DefaultRemotePath = s.DefaultRemotePath,
                PassiveMode = s.PassiveMode,
                AcceptAnyCertificate = s.AcceptAnyCertificate,
                TimeoutSec = s.TimeoutSec <= 0 ? 15 : s.TimeoutSec
            }).ToList()
        };

        return JsonSerializer.Serialize(env, JsonOptions);
    }

    public List<SiteProfile> ParseImportSitesJson(string json, CredentialProtector protector, IEnumerable<string> existingIds)
    {
        List<SiteExportItem>? incoming = null;
        try
        {
            var env = JsonSerializer.Deserialize<SiteExportEnvelope>(json, JsonOptions);
            if (env?.Sites is not null && env.Sites.Count > 0)
                incoming = env.Sites;
        }
        catch
        {
            // Coba format array langsung
        }

        incoming ??= JsonSerializer.Deserialize<List<SiteExportItem>>(json, JsonOptions)
            ?? throw new InvalidOperationException("Invalid WinFTP sites JSON format.");

        var usedIds = new HashSet<string>(existingIds, StringComparer.OrdinalIgnoreCase);
        var result = new List<SiteProfile>();

        foreach (var item in incoming)
        {
            if (string.IsNullOrWhiteSpace(item.Host))
                continue;

            var id = string.IsNullOrWhiteSpace(item.Id) || usedIds.Contains(item.Id)
                ? Guid.NewGuid().ToString("N")
                : item.Id;
            usedIds.Add(id);

            result.Add(new SiteProfile
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(item.Name) ? item.Host.Trim() : item.Name.Trim(),
                Group = string.IsNullOrWhiteSpace(item.Group) ? "General" : item.Group.Trim(),
                Color = string.IsNullOrWhiteSpace(item.Color) ? "#58a6ff" : item.Color,
                Protocol = item.Protocol,
                Host = item.Host.Trim(),
                Port = item.Port is > 0 and <= 65535 ? item.Port : SiteProfile.GetDefaultPort(item.Protocol),
                Username = item.Username?.Trim() ?? string.Empty,
                EncryptedPassword = protector.Protect(item.Password),
                PrivateKeyPath = item.PrivateKeyPath?.Trim() ?? string.Empty,
                EncryptedPassphrase = protector.Protect(item.Passphrase),
                DefaultLocalPath = item.DefaultLocalPath?.Trim() ?? string.Empty,
                DefaultRemotePath = string.IsNullOrWhiteSpace(item.DefaultRemotePath) ? "/" : item.DefaultRemotePath.Trim(),
                PassiveMode = item.PassiveMode,
                AcceptAnyCertificate = item.AcceptAnyCertificate,
                TimeoutSec = item.TimeoutSec is >= 5 and <= 120 ? item.TimeoutSec : 15
            });
        }

        return result;
    }
}
