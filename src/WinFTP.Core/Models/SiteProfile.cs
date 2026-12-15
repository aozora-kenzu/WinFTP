using System.Text.Json.Serialization;

namespace WinFTP.Models;

// Protokol transfer & terminal yang didukung oleh WinFTP
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FtpProtocol
{
    Ftp,
    FtpsExplicit,
    FtpsImplicit,
    Sftp,
    Ssh
}

// Profil koneksi server yang tersimpan secara portable
public sealed class SiteProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Site";
    public string Group { get; set; } = "General";
    public string Color { get; set; } = "#58a6ff";
    public FtpProtocol Protocol { get; set; } = FtpProtocol.Sftp;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 22;
    public string Username { get; set; } = string.Empty;

    // Kata sandi disimpan dalam bentuk terenkripsi (DPAPI / AES-GCM / Master Password)
    public string EncryptedPassword { get; set; } = string.Empty;

    // Opsional untuk autentikasi kunci privat SFTP/SSH
    public string PrivateKeyPath { get; set; } = string.Empty;
    public string EncryptedPassphrase { get; set; } = string.Empty;

    public string DefaultLocalPath { get; set; } = string.Empty;
    public string DefaultRemotePath { get; set; } = "/";
    public bool PassiveMode { get; set; } = true;
    public bool AcceptAnyCertificate { get; set; }
    public int TimeoutSec { get; set; } = 15;
    public DateTime LastConnectedUtc { get; set; } = DateTime.MinValue;

    // Properti bantu tampilan (tidak disimpan ke JSON)
    [JsonIgnore]
    public string ProtocolLabel => Protocol switch
    {
        FtpProtocol.Ftp => "FTP",
        FtpProtocol.FtpsExplicit => "FTPS",
        FtpProtocol.FtpsImplicit => "FTPS-I",
        FtpProtocol.Sftp => "SFTP",
        FtpProtocol.Ssh => "SSH",
        _ => "FTP"
    };

    [JsonIgnore]
    public string EndpointSummary => string.IsNullOrWhiteSpace(Host)
        ? "(no host)"
        : $"{Host}:{Port}";

    [JsonIgnore]
    public string SafeColor => string.IsNullOrWhiteSpace(Color) ? "#58a6ff" : Color;

    // Kembalikan port bawaan sesuai protokol
    public static int GetDefaultPort(FtpProtocol protocol) => protocol switch
    {
        FtpProtocol.Ftp => 21,
        FtpProtocol.FtpsExplicit => 21,
        FtpProtocol.FtpsImplicit => 990,
        FtpProtocol.Sftp => 22,
        FtpProtocol.Ssh => 22,
        _ => 21
    };

    public SiteProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Group = Group,
        Color = SafeColor,
        Protocol = Protocol,
        Host = Host,
        Port = Port,
        Username = Username,
        EncryptedPassword = EncryptedPassword,
        PrivateKeyPath = PrivateKeyPath,
        EncryptedPassphrase = EncryptedPassphrase,
        DefaultLocalPath = DefaultLocalPath,
        DefaultRemotePath = DefaultRemotePath,
        PassiveMode = PassiveMode,
        AcceptAnyCertificate = AcceptAnyCertificate,
        TimeoutSec = TimeoutSec <= 0 ? 15 : TimeoutSec,
        LastConnectedUtc = LastConnectedUtc
    };
}
