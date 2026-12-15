using CommunityToolkit.Mvvm.ComponentModel;
using WinFTP.Services;

namespace WinFTP.Models;

// Representasi state independen untuk setiap tab koneksi di WinFTP
public sealed partial class TabSession : ObservableObject
{
    public string Id { get; } = Guid.NewGuid().ToString("N");

    [ObservableProperty] private string _siteId = string.Empty;
    [ObservableProperty] private string _label = "New Tab";
    [ObservableProperty] private string _color = "#58a6ff";
    [ObservableProperty] private FtpProtocol _protocol = FtpProtocol.Sftp;
    [ObservableProperty] private string _host = string.Empty;
    [ObservableProperty] private int _port = 22;
    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _passphrase = string.Empty;
    [ObservableProperty] private string _privateKeyPath = string.Empty;
    [ObservableProperty] private bool _passiveMode = true;
    [ObservableProperty] private bool _acceptAnyCertificate;
    [ObservableProperty] private int _timeoutSec = 15;

    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isConnecting;
    [ObservableProperty] private bool _isActiveTab;

    [ObservableProperty] private string _localPath = string.Empty;
    [ObservableProperty] private string _remotePath = "/";

    [ObservableProperty] private bool _isSftpSession;
    [ObservableProperty] private bool _isSshOnlyMode;
    [ObservableProperty] private bool _isTerminalConnected;
    [ObservableProperty] private bool _isTerminalConnecting;
    [ObservableProperty] private string _terminalOutput = "SSH Terminal ready. Connect to an SFTP or SSH server to open an interactive shell.\n";
    [ObservableProperty] private string _terminalInput = string.Empty;
    [ObservableProperty] private string _terminalPromptLabel = "$";

    public List<FileEntry> AllLocalEntries { get; set; } = [];
    public List<FileEntry> AllRemoteEntries { get; set; } = [];
    public TerminalBuffer TerminalBuffer { get; } = new();
    public int TerminalCaretIndex { get; set; }

    public IRemoteTransferClient? RemoteClient { get; set; }
    public SshTerminalService? SshTerminal { get; set; }

    public string ProtocolShortLabel => string.IsNullOrWhiteSpace(Host) && !IsConnected
        ? "NEW"
        : Protocol switch
        {
            FtpProtocol.Ftp => "FTP",
            FtpProtocol.FtpsExplicit => "FTPS",
            FtpProtocol.FtpsImplicit => "FTPS-I",
            FtpProtocol.Sftp => "SFTP",
            FtpProtocol.Ssh => "SSH",
            _ => "FTP"
        };

    public string StatusDotColor => IsConnected ? "#3fb950" : (IsConnecting ? "#d29922" : "#7d8590");
    public string TabBgColor => IsActiveTab ? "#0d1117" : "#161b22";
    public string TabBorderColor => IsActiveTab ? "#58a6ff" : "#30363d";

    partial void OnHostChanged(string value) => OnPropertyChanged(nameof(ProtocolShortLabel));
    partial void OnProtocolChanged(FtpProtocol value) => OnPropertyChanged(nameof(ProtocolShortLabel));

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(ProtocolShortLabel));
        OnPropertyChanged(nameof(StatusDotColor));
    }

    partial void OnIsConnectingChanged(bool value) => OnPropertyChanged(nameof(StatusDotColor));

    partial void OnIsActiveTabChanged(bool value)
    {
        OnPropertyChanged(nameof(TabBgColor));
        OnPropertyChanged(nameof(TabBorderColor));
    }

    public SiteProfile ToSiteProfile() => new()
    {
        Id = string.IsNullOrWhiteSpace(SiteId) ? Guid.NewGuid().ToString("N") : SiteId,
        Name = string.IsNullOrWhiteSpace(Label) ? Host : Label,
        Color = string.IsNullOrWhiteSpace(Color) ? "#58a6ff" : Color,
        Protocol = Protocol,
        Host = Host,
        Port = Port > 0 ? Port : SiteProfile.GetDefaultPort(Protocol),
        Username = Username,
        PrivateKeyPath = PrivateKeyPath,
        DefaultLocalPath = LocalPath,
        DefaultRemotePath = RemotePath,
        PassiveMode = PassiveMode,
        AcceptAnyCertificate = AcceptAnyCertificate,
        TimeoutSec = TimeoutSec <= 0 ? 15 : TimeoutSec
    };
}
