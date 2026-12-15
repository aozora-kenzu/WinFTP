using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinFTP.Models;
using WinFTP.Services;
using WinFTP.Views;

namespace WinFTP.ViewModels;

internal sealed class WindowStateSnapshot
{
    public double Width { get; set; } = 1360;
    public double Height { get; set; } = 840;
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool IsMaximized { get; set; }
}

// ViewModel utama aplikasi WinFTP (multi-tab, dual-pane/remote-only, directory compare, quick editor, parallel transfers & SSH terminal)
public partial class MainWindowViewModel : ObservableObject
{
    private readonly PortablePaths _portablePaths;
    private readonly CredentialProtector _protector;
    private readonly SiteStorageService _storage;
    private readonly KnownHostsService _knownHosts;
    private readonly LocalFileService _localFiles;
    private readonly AppUpdateService _updater;

    private AppSettings _settings;
    private List<SiteProfile> _allSites = [];
    private bool _suppressDriveNavigation;
    private bool _syncingTabFields;
    private CancellationTokenSource? _keepAliveCts;

    // Antrean transfer paralel & manajemen konflik per-batch
    private readonly ConcurrentQueue<TransferItem> _pendingTransfers = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeJobTokens = new();
    private readonly ConcurrentDictionary<string, ConflictResolutionAction> _batchConflictDecisions = new();
    private readonly TransferTargetCoordinator _targetCoordinator = new();
    private readonly SemaphoreSlim _conflictPromptGate = new(1, 1);
    private int _activeWorkers;
    private int _maxConcurrentTransfers = 3;

    // Callback modal custom yang dipasang oleh MainWindow (zero OS MessageBox)
    public Func<string, string, string, Task<string?>>? PromptInputAsync { get; set; }
    public Func<string, string, Task<bool>>? ConfirmActionAsync { get; set; }
    public Func<SiteProfile, string, string, Task<(SiteProfile Profile, string Password, string Passphrase)?>>? OpenSiteEditorAsync { get; set; }
    public Func<string, AppUpdateService, UpdateCheckResult?, Func<UpdateCheckResult, Task>, Task>? OpenAboutDialogAsync { get; set; }
    public Func<FileEntry, Task<(int ChmodDigits, bool Recursive)?>>? OpenChmodDialogAsync { get; set; }
    public Func<FileEntry, bool, Task>? OpenPropertiesDialogAsync { get; set; }
    public Func<string, string, bool, bool, int, Func<string, Task>, Task>? OpenQuickEditorAsync { get; set; }
    public Func<TransferConflictRequest, Task<TransferConflictDecision>>? PromptConflictAsync { get; set; }
    public Func<HostKeyPromptRequest, Task<HostKeyPromptDecision>>? PromptHostKeyAsync { get; set; }
    public Func<Func<string, bool>, Task<bool>>? PromptVaultUnlockAsync { get; set; }
    public Func<AppSettings, CredentialProtector, KnownHostsService, Func<bool, string>, Func<string, int>, Task<AppSettings?>>? OpenSettingsDialogAsync { get; set; }
    public Func<Task>? OpenCommandPaletteAsync { get; set; }
    public Action<SiteProfile, string, string, string, KnownHostsService, HostKeyPromptCallback, Func<string>>? OpenDetachedTerminalWindow { get; set; }
    public Action? RequestAppShutdown { get; set; }

    public IReadOnlyList<FtpProtocol> Protocols { get; } =
    [
        FtpProtocol.Sftp,
        FtpProtocol.Ssh,
        FtpProtocol.Ftp,
        FtpProtocol.FtpsExplicit,
        FtpProtocol.FtpsImplicit
    ];

    // Multi-Tab Sessions
    public ObservableCollection<TabSession> Tabs { get; } = [];
    [ObservableProperty] private TabSession? _activeTab;

    // Kolom Quick Connect
    [ObservableProperty] private FtpProtocol _quickProtocol = FtpProtocol.Sftp;
    [ObservableProperty] private string _quickHost = string.Empty;
    [ObservableProperty] private string _quickPort = "22";
    [ObservableProperty] private string _quickUsername = string.Empty;
    [ObservableProperty] private string _quickPassword = string.Empty;
    [ObservableProperty] private string _quickPrivateKeyPath = string.Empty;
    [ObservableProperty] private string _quickPassphrase = string.Empty;

    // Status koneksi tab aktif
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isConnecting;
    [ObservableProperty] private bool _isTransferring;
    [ObservableProperty] private string _statusMessage = "Ready — Portable mode active";
    [ObservableProperty] private string _activeConnectionSummary = "Disconnected";

    // Tata letak, perbandingan direktori & fokus panel
    [ObservableProperty] private bool _showSiteManager = true;
    [ObservableProperty] private bool _showBottomPanel = true;
    [ObservableProperty] private bool _showHiddenFiles = true;
    [ObservableProperty] private bool _isRemoteOnlyLayout;
    [ObservableProperty] private bool _isCompareActive;
    [ObservableProperty] private string _activePane = "remote"; // "local" | "remote"
    [ObservableProperty] private int _bottomTabIndex;

    // Sorting kolom panel
    [ObservableProperty] private FileSortField _localSortField = FileSortField.Name;
    [ObservableProperty] private bool _localSortAscending = true;
    [ObservableProperty] private FileSortField _remoteSortField = FileSortField.Name;
    [ObservableProperty] private bool _remoteSortAscending = true;

    // Site Manager & Vault
    [ObservableProperty] private string _siteSearchQuery = string.Empty;
    [ObservableProperty] private SiteProfile? _selectedSite;
    [ObservableProperty] private bool _isVaultLocked;
    [ObservableProperty] private bool _isMasterPasswordEnabled;
    [ObservableProperty] private bool _hasSitesLoadError;
    [ObservableProperty] private string _sitesLoadErrorMessage = string.Empty;
    public ObservableCollection<SiteProfile> FilteredSites { get; } = [];

    // Panel Lokal
    public ObservableCollection<string> Drives { get; } = [];
    [ObservableProperty] private string? _selectedDrive;
    [ObservableProperty] private string _localPath = string.Empty;
    [ObservableProperty] private string _localSearchQuery = string.Empty;
    [ObservableProperty] private FileEntry? _selectedLocalEntry;
    public ObservableCollection<FileEntry> LocalEntries { get; } = [];
    public ObservableCollection<FileEntry> SelectedLocalEntries { get; } = [];

    // Panel Remote
    [ObservableProperty] private string _remotePath = "/";
    [ObservableProperty] private string _remoteSearchQuery = string.Empty;
    [ObservableProperty] private FileEntry? _selectedRemoteEntry;
    public ObservableCollection<FileEntry> RemoteEntries { get; } = [];
    public ObservableCollection<FileEntry> SelectedRemoteEntries { get; } = [];

    // Antrean transfer, Log aktivitas, Terminal SSH & Toast in-app
    public ObservableCollection<TransferItem> TransferQueue { get; } = [];
    public ObservableCollection<LogEntry> Logs { get; } = [];
    public ObservableCollection<ToastNotification> Toasts { get; } = [];
    [ObservableProperty] private bool _isModalOpen;

    // Terminal interaktif (SFTP drawer & Full-Tab SSH)
    [ObservableProperty] private bool _isSftpSession;
    [ObservableProperty] private bool _isSshOnlyMode;
    [ObservableProperty] private bool _isTerminalConnected;
    [ObservableProperty] private bool _isTerminalConnecting;
    [ObservableProperty] private string _terminalOutput = "SSH Terminal ready. Connect to an SFTP or SSH server to open an interactive shell.\n";
    [ObservableProperty] private string _terminalInput = string.Empty;
    [ObservableProperty] private string _terminalPromptLabel = "$";

    // Auto-Updater Banner
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isUpdateBannerVisible;
    [ObservableProperty] private string _updateBannerText = string.Empty;
    private UpdateCheckResult? _latestUpdateResult;

    public string PortableDataDirectory => _portablePaths.DataDirectory;
    public string AppVersionDisplay => _updater.CurrentVersion;
    public AppSettings CurrentSettings => _settings;

    public bool CanConnect => !IsConnected && !IsConnecting;
    public bool IsSitesListVisible => !IsVaultLocked && !HasSitesLoadError;
    public bool IsSshOrSftpConnected => IsConnected && (IsSftpSession || IsSshOnlyMode);
    public bool IsLocalPaneVisible => !IsRemoteOnlyLayout && !IsFullSshTabActive;
    public bool IsFileExplorerVisible => !IsFullSshTabActive;
    public bool IsFullSshTabActive => IsConnected && IsSshOnlyMode;
    public bool IsLocalPaneActive => string.Equals(ActivePane, "local", StringComparison.OrdinalIgnoreCase);
    public bool IsRemotePaneActive => !IsLocalPaneActive;
    public string LocalPaneBorderColor => IsLocalPaneActive ? "#58a6ff" : "#30363d";
    public string RemotePaneBorderColor => IsRemotePaneActive ? "#58a6ff" : "#30363d";
    public string LayoutModeLabel => IsRemoteOnlyLayout ? "Remote" : "Dual";
    public bool IsTransfersTabSelected => BottomTabIndex == 0;
    public bool IsLogsTabSelected => BottomTabIndex == 1;
    public bool IsTransferQueueEmpty => TransferQueue.Count == 0;

    public string LocalStatsText => $"{LocalEntries.Count(e => !e.IsParentEntry)} items";
    public string RemoteStatsText => IsConnected
        ? $"{RemoteEntries.Count(e => !e.IsParentEntry)} items"
        : "Not connected";
    public string ConnectionBadgeColor => IsConnected ? "#3fb950" : (IsConnecting ? "#d29922" : "#7d8590");
    public string ConnectionBadgeText => IsConnected ? "CONNECTED" : (IsConnecting ? "CONNECTING" : "OFFLINE");
    public string TerminalStatusText => IsTerminalConnected
        ? "SHELL CONNECTED"
        : (IsTerminalConnecting
            ? "OPENING SHELL..."
            : ((IsSftpSession || IsSshOnlyMode) ? "SHELL READY" : "SFTP / SSH ONLY"));
    public string TerminalStatusColor => IsTerminalConnected
        ? "#3fb950"
        : (IsTerminalConnecting
            ? "#d29922"
            : ((IsSftpSession || IsSshOnlyMode) ? "#58a6ff" : "#7d8590"));

    public MainWindowViewModel(PortablePaths? portablePaths = null, AppUpdateService? updateService = null)
    {
        _portablePaths = portablePaths ?? new PortablePaths();
        _protector = new CredentialProtector(_portablePaths);
        _storage = new SiteStorageService(_portablePaths);
        _knownHosts = new KnownHostsService(_portablePaths);
        _localFiles = new LocalFileService();
        _updater = updateService ?? new AppUpdateService();

        _settings = _storage.LoadSettings();
        ApplySettingsToState(_settings);
        TransferQueue.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsTransferQueueEmpty));

        foreach (var drive in _localFiles.GetAvailableDrives())
            Drives.Add(drive);

        RefreshVaultState();

        var initialLocal = _localFiles.NormalizeOrFallback(_settings.LastLocalPath);
        var firstTab = CreateTabSession(initialLocal);
        Tabs.Add(firstTab);
        SwitchToTab(firstTab);

        StartKeepAliveLoop();
        AddLog(LogLevel.Info, $"WinFTP {_updater.CurrentVersion} initialized (Portable data: {_portablePaths.DataDirectory})");
    }

    private void ApplySettingsToState(AppSettings cfg)
    {
        ShowSiteManager = cfg.ShowSiteManager;
        ShowBottomPanel = cfg.ShowBottomPanel;
        ShowHiddenFiles = cfg.ShowHiddenFiles;
        IsRemoteOnlyLayout = cfg.DefaultLayout == "remote";
        _maxConcurrentTransfers = Math.Clamp(cfg.MaxConcurrentTransfers, 1, 8);
    }

    private void RefreshVaultState()
    {
        IsMasterPasswordEnabled = _protector.IsMasterPasswordEnabled;
        IsVaultLocked = _protector.IsLocked;
        if (IsVaultLocked)
        {
            HasSitesLoadError = false;
            SitesLoadErrorMessage = string.Empty;
            _allSites = [];
            FilteredSites.Clear();
        }
        else
        {
            try
            {
                _allSites = _storage.LoadSites();
                HasSitesLoadError = false;
                SitesLoadErrorMessage = string.Empty;
                RefreshFilteredSites();
            }
            catch (Exception ex)
            {
                HasSitesLoadError = true;
                SitesLoadErrorMessage = ex.Message;
                _allSites = [];
                FilteredSites.Clear();
                StatusMessage = "Failed to load saved site profiles — saving disabled to protect data/sites.json.";
                AddLog(LogLevel.Error, $"Failed to load site profiles: {ex.Message}");
                ShowToast(LogLevel.Error, "Sites Load Failed", "Could not read data/sites.json. File was kept intact; repair it and click Retry Load.", 6000);
            }
        }
    }

    partial void OnIsVaultLockedChanged(bool value) => OnPropertyChanged(nameof(IsSitesListVisible));
    partial void OnHasSitesLoadErrorChanged(bool value) => OnPropertyChanged(nameof(IsSitesListVisible));

    [RelayCommand]
    private void ReloadSites()
    {
        RefreshVaultState();
        if (!HasSitesLoadError && !IsVaultLocked)
            ShowToast(LogLevel.Success, "Sites Loaded", $"Loaded {_allSites.Count} saved site profile(s).");
    }

    public async Task InitializeStartupAsync()
    {
        if (IsVaultLocked && PromptVaultUnlockAsync is not null)
        {
            var unlocked = await PromptVaultUnlockAsync(pw => _protector.Unlock(pw));
            if (unlocked)
            {
                RefreshVaultState();
                ShowToast(LogLevel.Success, "Vault Unlocked", "Saved server profiles decrypted.");
            }
        }

        if (_settings.AutoCheckUpdates)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(1800);
                await CheckUpdatesInternalAsync(notifyIfUpToDate: false);
            });
        }
    }

    partial void OnQuickProtocolChanged(FtpProtocol value)
    {
        if (_syncingTabFields) return;
        QuickPort = SiteProfile.GetDefaultPort(value).ToString();
    }

    partial void OnSiteSearchQueryChanged(string value) => RefreshFilteredSites();
    partial void OnLocalSearchQueryChanged(string value) => ApplyLocalFilter();
    partial void OnRemoteSearchQueryChanged(string value) => ApplyRemoteFilter();

    partial void OnShowHiddenFilesChanged(bool value)
    {
        RefreshLocal();
        if (IsConnected && !IsSshOnlyMode)
            _ = RefreshRemoteAsync();
    }

    partial void OnSelectedDriveChanged(string? value)
    {
        if (_suppressDriveNavigation || string.IsNullOrWhiteSpace(value))
            return;
        NavigateLocal(value);
    }

    partial void OnIsRemoteOnlyLayoutChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLocalPaneVisible));
        OnPropertyChanged(nameof(LayoutModeLabel));
    }

    partial void OnBottomTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsTransfersTabSelected));
        OnPropertyChanged(nameof(IsLogsTabSelected));
    }

    partial void OnIsCompareActiveChanged(bool value)
    {
        DirectoryCompareService.ApplyCompare(LocalEntries, RemoteEntries, value);
    }

    partial void OnActivePaneChanged(string value)
    {
        OnPropertyChanged(nameof(IsLocalPaneActive));
        OnPropertyChanged(nameof(IsRemotePaneActive));
        OnPropertyChanged(nameof(LocalPaneBorderColor));
        OnPropertyChanged(nameof(RemotePaneBorderColor));
    }

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(IsSshOrSftpConnected));
        OnPropertyChanged(nameof(ConnectionBadgeColor));
        OnPropertyChanged(nameof(ConnectionBadgeText));
        OnPropertyChanged(nameof(RemoteStatsText));
        OnPropertyChanged(nameof(IsFullSshTabActive));
        OnPropertyChanged(nameof(IsLocalPaneVisible));
        OnPropertyChanged(nameof(IsFileExplorerVisible));
    }

    partial void OnIsConnectingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(ConnectionBadgeColor));
        OnPropertyChanged(nameof(ConnectionBadgeText));
    }

    partial void OnIsSftpSessionChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSshOrSftpConnected));
        OnPropertyChanged(nameof(TerminalStatusText));
        OnPropertyChanged(nameof(TerminalStatusColor));
    }

    partial void OnIsSshOnlyModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSshOrSftpConnected));
        OnPropertyChanged(nameof(IsFullSshTabActive));
        OnPropertyChanged(nameof(IsLocalPaneVisible));
        OnPropertyChanged(nameof(IsFileExplorerVisible));
        OnPropertyChanged(nameof(TerminalStatusText));
        OnPropertyChanged(nameof(TerminalStatusColor));
    }

    partial void OnIsTerminalConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(TerminalStatusText));
        OnPropertyChanged(nameof(TerminalStatusColor));
    }

    partial void OnIsTerminalConnectingChanged(bool value)
    {
        OnPropertyChanged(nameof(TerminalStatusText));
        OnPropertyChanged(nameof(TerminalStatusColor));
    }

    public AppSettings LoadSavedSettings()
    {
        var cfg = _storage.LoadSettings();
        try
        {
            if (File.Exists(_portablePaths.WindowStateFilePath))
            {
                var json = File.ReadAllText(_portablePaths.WindowStateFilePath);
                var ws = JsonSerializer.Deserialize<WindowStateSnapshot>(json);
                if (ws is not null)
                {
                    if (ws.Width >= 900) cfg.WindowWidth = ws.Width;
                    if (ws.Height >= 600) cfg.WindowHeight = ws.Height;
                    cfg.WindowX = ws.X;
                    cfg.WindowY = ws.Y;
                    cfg.IsMaximized = ws.IsMaximized;
                }
            }
        }
        catch
        {
            // Fallback ke settings.json
        }
        return cfg;
    }

    public void SaveStateOnClose(double windowWidth, double windowHeight, int? windowX, int? windowY, bool isMaximized = false)
    {
        try
        {
            _keepAliveCts?.Cancel();

            _settings.LastLocalPath = string.IsNullOrWhiteSpace(LocalPath) ? _settings.LastLocalPath : LocalPath;
            _settings.ShowHiddenFiles = ShowHiddenFiles;
            _settings.ShowSiteManager = ShowSiteManager;
            _settings.ShowBottomPanel = ShowBottomPanel;
            _settings.DefaultLayout = IsRemoteOnlyLayout ? "remote" : "dual";
            _settings.WindowWidth = windowWidth >= 900 ? windowWidth : 1360;
            _settings.WindowHeight = windowHeight >= 600 ? windowHeight : 840;
            _settings.WindowX = windowX;
            _settings.WindowY = windowY;
            _settings.IsMaximized = isMaximized;
            _storage.SaveSettings(_settings);

            _portablePaths.EnsureDataDirectory();
            var snapshot = new WindowStateSnapshot
            {
                Width = _settings.WindowWidth,
                Height = _settings.WindowHeight,
                X = windowX,
                Y = windowY,
                IsMaximized = isMaximized
            };
            var tmp = _portablePaths.WindowStateFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _portablePaths.WindowStateFilePath, overwrite: true);
        }
        catch
        {
            // Abaikan galat penulisan saat aplikasi ditutup
        }
    }

    // --- MULTI-TAB MANAGEMENT ---

    private TabSession CreateTabSession(string localDir)
    {
        var tab = new TabSession
        {
            LocalPath = _localFiles.NormalizeOrFallback(localDir),
            RemotePath = "/"
        };

        var terminal = new SshTerminalService(_knownHosts, PromptHostKeyOnUiAsync);
        terminal.RawOutputReceived += chunk => AppendTerminalOutputToTab(tab, chunk);
        terminal.Disconnected += reason =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                tab.IsTerminalConnected = false;
                AppendTerminalOutputToTab(tab, $"\r\n[SSH Shell disconnected: {reason}]\r\n");
                if (ActiveTab == tab)
                    IsTerminalConnected = false;
                AddLog(LogLevel.Warning, $"SSH terminal disconnected ({tab.Host}): {reason}");
            });
        };
        tab.SshTerminal = terminal;
        return tab;
    }

    private void SwitchToTab(TabSession target)
    {
        if (ActiveTab == target && target.IsActiveTab)
            return;

        // Simpan draft Quick Connect ke tab lama sebelum berpindah
        if (ActiveTab is { } prev)
        {
            prev.IsActiveTab = false;
            prev.LocalPath = LocalPath;
            prev.RemotePath = RemotePath;
            if (!prev.IsConnected)
            {
                prev.Protocol = QuickProtocol;
                prev.Host = QuickHost;
                prev.Port = int.TryParse(QuickPort, out var p) ? p : SiteProfile.GetDefaultPort(QuickProtocol);
                prev.Username = QuickUsername;
                prev.Password = QuickPassword;
                prev.PrivateKeyPath = QuickPrivateKeyPath;
                prev.Passphrase = QuickPassphrase;
            }
        }

        target.IsActiveTab = true;
        ActiveTab = target;

        _syncingTabFields = true;
        try
        {
            QuickProtocol = target.Protocol;
            QuickHost = target.Host;
            QuickPort = (target.Port > 0 ? target.Port : SiteProfile.GetDefaultPort(target.Protocol)).ToString();
            QuickUsername = target.Username;
            QuickPassword = target.Password;
            QuickPrivateKeyPath = target.PrivateKeyPath;
            QuickPassphrase = target.Passphrase;
        }
        finally
        {
            _syncingTabFields = false;
        }

        IsConnected = target.IsConnected;
        IsConnecting = target.IsConnecting;
        IsSftpSession = target.IsSftpSession;
        IsSshOnlyMode = target.IsSshOnlyMode;
        IsTerminalConnected = target.IsTerminalConnected;
        IsTerminalConnecting = target.IsTerminalConnecting;
        TerminalOutput = target.TerminalOutput;
        TerminalInput = target.TerminalInput;
        TerminalPromptLabel = target.TerminalPromptLabel;
        TerminalOutputUpdated?.Invoke(target.TerminalCaretIndex);

        ActiveConnectionSummary = target.IsConnected && target.RemoteClient is not null
            ? $"{target.RemoteClient.ProtocolDisplay} • {target.Username}@{target.Host}:{target.Port}"
            : "Disconnected";

        LocalPath = target.LocalPath;
        if (target.AllLocalEntries.Count == 0)
            NavigateLocal(target.LocalPath);
        else
            ApplyLocalFilter();

        RemotePath = target.RemotePath;
        ApplyRemoteFilter();
    }

    [RelayCommand]
    private void NewTab()
    {
        var baseDir = string.IsNullOrWhiteSpace(LocalPath) ? _settings.LastLocalPath : LocalPath;
        var tab = CreateTabSession(baseDir);
        Tabs.Add(tab);
        SwitchToTab(tab);
    }

    [RelayCommand]
    private void SelectTab(TabSession? tab)
    {
        if (tab is not null && Tabs.Contains(tab))
            SwitchToTab(tab);
    }

    [RelayCommand]
    private async Task CloseTabAsync(TabSession? tab)
    {
        var target = tab ?? ActiveTab;
        if (target is null || Tabs.Count <= 1)
            return;

        var idx = Tabs.IndexOf(target);
        await DisconnectTabInternalAsync(target);
        Tabs.Remove(target);

        if (ActiveTab == target && Tabs.Count > 0)
        {
            var nextIdx = Math.Clamp(idx - 1, 0, Tabs.Count - 1);
            SwitchToTab(Tabs[nextIdx]);
        }
    }

    // --- KONEKSI ---

    [RelayCommand]
    private async Task QuickConnectAsync()
    {
        if (IsConnected || IsConnecting)
            return;

        if (string.IsNullOrWhiteSpace(QuickHost))
        {
            StatusMessage = "Enter a host address to connect.";
            AddLog(LogLevel.Warning, "Quick Connect aborted: host is empty.");
            ShowToast(LogLevel.Warning, "Host Required", "Enter a host address before connecting.");
            return;
        }

        var port = int.TryParse(QuickPort, out var parsed) && parsed is > 0 and <= 65535
            ? parsed
            : SiteProfile.GetDefaultPort(QuickProtocol);

        var profile = new SiteProfile
        {
            Id = string.Empty,
            Name = QuickHost.Trim(),
            Protocol = QuickProtocol,
            Host = QuickHost.Trim(),
            Port = port,
            Username = QuickUsername.Trim(),
            PrivateKeyPath = QuickPrivateKeyPath.Trim(),
            DefaultRemotePath = "/",
            PassiveMode = true,
            AcceptAnyCertificate = false,
            TimeoutSec = 15
        };

        var tab = ActiveTab ?? Tabs.First();
        await ConnectTabWithProfileAsync(tab, profile, QuickPassword, QuickPassphrase);
    }

    [RelayCommand]
    private Task ConnectSelectedSiteAsync(SiteProfile? site)
        => ConnectSiteCoreAsync(site ?? SelectedSite, forceNewTab: false);

    [RelayCommand]
    private Task ConnectSiteInNewTabAsync(SiteProfile? site)
        => ConnectSiteCoreAsync(site ?? SelectedSite, forceNewTab: true);

    private async Task ConnectSiteCoreAsync(SiteProfile? target, bool forceNewTab)
    {
        if (target is null)
            return;

        if (IsVaultLocked)
        {
            await UnlockVaultAsync();
            if (IsVaultLocked) return;
        }

        // Smart Site Switching: jika sudah terhubung ke situs yang sama, langsung aktifkan tab-nya
        if (!forceNewTab)
        {
            var existing = Tabs.FirstOrDefault(t =>
                t.IsConnected &&
                (string.Equals(t.SiteId, target.Id, StringComparison.Ordinal) ||
                 (t.Protocol == target.Protocol &&
                  string.Equals(t.Host, target.Host, StringComparison.OrdinalIgnoreCase) &&
                  t.Port == target.Port &&
                  string.Equals(t.Username, target.Username, StringComparison.Ordinal))));

            if (existing is not null)
            {
                SwitchToTab(existing);
                return;
            }
        }

        var tab = ActiveTab ?? Tabs.First();
        if (forceNewTab || tab.IsConnected)
        {
            var initialLocal = !string.IsNullOrWhiteSpace(target.DefaultLocalPath) && Directory.Exists(target.DefaultLocalPath)
                ? target.DefaultLocalPath
                : LocalPath;
            tab = CreateTabSession(initialLocal);
            Tabs.Add(tab);
            SwitchToTab(tab);
        }

        var plainPassword = _protector.Unprotect(target.EncryptedPassword);
        var plainPassphrase = _protector.Unprotect(target.EncryptedPassphrase);

        _syncingTabFields = true;
        try
        {
            QuickProtocol = target.Protocol;
            QuickHost = target.Host;
            QuickPort = target.Port.ToString();
            QuickUsername = target.Username;
            QuickPrivateKeyPath = target.PrivateKeyPath;
            QuickPassword = plainPassword;
            QuickPassphrase = plainPassphrase;
        }
        finally
        {
            _syncingTabFields = false;
        }

        if (!string.IsNullOrWhiteSpace(target.DefaultLocalPath) && Directory.Exists(target.DefaultLocalPath))
            NavigateLocal(target.DefaultLocalPath);

        await ConnectTabWithProfileAsync(tab, target, plainPassword, plainPassphrase);

        if (tab.IsConnected && !HasSitesLoadError)
        {
            target.LastConnectedUtc = DateTime.UtcNow;
            try { _storage.SaveSites(_allSites); } catch { }
        }
    }

    private async Task ConnectTabWithProfileAsync(TabSession tab, SiteProfile profile, string password, string passphrase)
    {
        if (tab.IsConnecting)
            return;

        tab.IsConnecting = true;
        if (ActiveTab == tab) IsConnecting = true;

        StatusMessage = $"Connecting to {profile.Host}:{profile.Port} ({profile.ProtocolLabel})...";
        AddLog(LogLevel.Command, $"CONNECT {profile.ProtocolLabel}://{profile.Username}@{profile.Host}:{profile.Port}");

        try
        {
            await DisconnectTabInternalAsync(tab);

            IRemoteTransferClient client = profile.Protocol switch
            {
                FtpProtocol.Sftp => new SftpTransferClient(_knownHosts, PromptHostKeyOnUiAsync),
                FtpProtocol.Ssh => new SshOnlyTransferClient(_knownHosts, PromptHostKeyOnUiAsync),
                _ => new FtpTransferClient()
            };

            await client.ConnectAsync(profile, password, passphrase);

            tab.RemoteClient = client;
            tab.SiteId = profile.Id;
            tab.Label = string.IsNullOrWhiteSpace(profile.Name) ? profile.Host : profile.Name;
            tab.Color = profile.SafeColor;
            tab.Protocol = profile.Protocol;
            tab.Host = profile.Host;
            tab.Port = profile.Port;
            tab.Username = profile.Username;
            tab.Password = password;
            tab.Passphrase = passphrase;
            tab.PrivateKeyPath = profile.PrivateKeyPath;
            tab.PassiveMode = profile.PassiveMode;
            tab.AcceptAnyCertificate = profile.AcceptAnyCertificate;
            tab.TimeoutSec = profile.TimeoutSec;
            tab.IsConnected = true;
            tab.IsSftpSession = profile.Protocol == FtpProtocol.Sftp;
            tab.IsSshOnlyMode = profile.Protocol == FtpProtocol.Ssh;

            var userLabel = string.IsNullOrWhiteSpace(profile.Username) ? "ssh" : profile.Username;
            tab.TerminalPromptLabel = (tab.IsSftpSession || tab.IsSshOnlyMode)
                ? $"{userLabel}@{profile.Host}$"
                : "$";

            if (ActiveTab == tab)
            {
                IsConnected = true;
                IsSftpSession = tab.IsSftpSession;
                IsSshOnlyMode = tab.IsSshOnlyMode;
                TerminalPromptLabel = tab.TerminalPromptLabel;
                ActiveConnectionSummary = $"{client.ProtocolDisplay} • {profile.Username}@{profile.Host}:{profile.Port}";
            }

            StatusMessage = $"Connected to {profile.Host}:{profile.Port}";
            AddLog(LogLevel.Success, $"Connected via {client.ProtocolDisplay} to {profile.Host}:{profile.Port}");
            ShowToast(LogLevel.Success, "Connected", $"{client.ProtocolDisplay} -> {profile.Host}:{profile.Port}");

            if (profile.Protocol == FtpProtocol.Ssh)
            {
                tab.RemotePath = string.IsNullOrWhiteSpace(profile.DefaultRemotePath)
                    ? "/"
                    : RemotePathHelper.Normalize(profile.DefaultRemotePath);
                if (ActiveTab == tab)
                    RemotePath = tab.RemotePath;

                await ConnectTerminalForTabAsync(tab, silentOnFailure: false);
            }
            else
            {
                var initialRemote = string.IsNullOrWhiteSpace(profile.DefaultRemotePath)
                    ? await client.GetWorkingDirectoryAsync()
                    : RemotePathHelper.Normalize(profile.DefaultRemotePath);

                await NavigateRemoteOnTabAsync(tab, initialRemote);
            }
        }
        catch (Exception ex)
        {
            await DisconnectTabInternalAsync(tab);
            StatusMessage = $"Connection failed: {ex.Message}";
            AddLog(LogLevel.Error, $"Connection failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Connection Failed", ex.Message);
        }
        finally
        {
            tab.IsConnecting = false;
            if (ActiveTab == tab) IsConnecting = false;
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        if (ActiveTab is not { } tab || (!tab.IsConnected && tab.RemoteClient is null))
            return;

        await DisconnectTabInternalAsync(tab);
        StatusMessage = "Disconnected from remote server.";
        AddLog(LogLevel.Info, "Disconnected from remote server.");
        ShowToast(LogLevel.Info, "Disconnected", "Remote session closed.");
    }

    private async Task DisconnectTabInternalAsync(TabSession tab)
    {
        if (tab.SshTerminal is not null)
            await tab.SshTerminal.DisconnectAsync();

        tab.IsTerminalConnected = false;
        tab.IsTerminalConnecting = false;
        tab.IsSftpSession = false;
        tab.IsSshOnlyMode = false;
        tab.TerminalPromptLabel = "$";

        if (tab.RemoteClient is not null)
        {
            await tab.RemoteClient.DisposeAsync();
            tab.RemoteClient = null;
        }

        tab.IsConnected = false;
        tab.AllRemoteEntries.Clear();
        tab.RemotePath = "/";

        if (ActiveTab == tab)
        {
            IsTerminalConnected = false;
            IsTerminalConnecting = false;
            IsSftpSession = false;
            IsSshOnlyMode = false;
            TerminalPromptLabel = "$";
            IsConnected = false;
            ActiveConnectionSummary = "Disconnected";
            RemoteEntries.Clear();
            SelectedRemoteEntries.Clear();
            RemotePath = "/";
            OnPropertyChanged(nameof(RemoteStatsText));
        }
    }

    private Task<HostKeyPromptDecision> PromptHostKeyOnUiAsync(HostKeyPromptRequest req)
    {
        if (PromptHostKeyAsync is null)
            return Task.FromResult(new HostKeyPromptDecision(false, false));

        if (Dispatcher.UIThread.CheckAccess())
            return PromptHostKeyAsync(req);

        var tcs = new TaskCompletionSource<HostKeyPromptDecision>();
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var decision = await PromptHostKeyAsync(req);
                tcs.TrySetResult(decision);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    // --- SITE MANAGER & VAULT ---

    [RelayCommand]
    private async Task AddSiteAsync()
    {
        if (OpenSiteEditorAsync is null)
            return;

        if (HasSitesLoadError)
        {
            ShowToast(LogLevel.Error, "Sites File Protected", "Repair data/sites.json and click Retry Load before saving new profiles.");
            return;
        }

        if (IsVaultLocked)
        {
            await UnlockVaultAsync();
            if (IsVaultLocked || HasSitesLoadError) return;
        }

        var draft = new SiteProfile
        {
            Name = string.IsNullOrWhiteSpace(QuickHost) ? "New Server" : QuickHost.Trim(),
            Protocol = QuickProtocol,
            Host = QuickHost.Trim(),
            Port = int.TryParse(QuickPort, out var p) ? p : SiteProfile.GetDefaultPort(QuickProtocol),
            Username = QuickUsername.Trim(),
            PrivateKeyPath = QuickPrivateKeyPath.Trim(),
            DefaultLocalPath = LocalPath,
            DefaultRemotePath = RemotePath
        };

        var result = await OpenSiteEditorAsync(draft, QuickPassword, QuickPassphrase);
        if (result is null)
            return;

        var saved = result.Value.Profile;
        saved.EncryptedPassword = _protector.Protect(result.Value.Password);
        saved.EncryptedPassphrase = _protector.Protect(result.Value.Passphrase);

        _allSites.Add(saved);
        _storage.SaveSites(_allSites);
        RefreshFilteredSites();
        SelectedSite = saved;
        AddLog(LogLevel.Success, $"Saved site profile: {saved.Name} ({saved.Host}:{saved.Port})");
        ShowToast(LogLevel.Success, "Site Saved", $"{saved.Name} ({saved.EndpointSummary})");
    }

    [RelayCommand]
    private async Task EditSiteAsync(SiteProfile? site)
    {
        var target = site ?? SelectedSite;
        if (target is null || OpenSiteEditorAsync is null || IsVaultLocked || HasSitesLoadError)
            return;

        var clone = target.Clone();
        var plainPass = _protector.Unprotect(target.EncryptedPassword);
        var plainPhrase = _protector.Unprotect(target.EncryptedPassphrase);

        var result = await OpenSiteEditorAsync(clone, plainPass, plainPhrase);
        if (result is null)
            return;

        var updated = result.Value.Profile;
        updated.EncryptedPassword = _protector.Protect(result.Value.Password);
        updated.EncryptedPassphrase = _protector.Protect(result.Value.Passphrase);

        var index = _allSites.FindIndex(s => s.Id == target.Id);
        if (index >= 0)
            _allSites[index] = updated;

        _storage.SaveSites(_allSites);
        RefreshFilteredSites();
        SelectedSite = updated;
        AddLog(LogLevel.Info, $"Updated site profile: {updated.Name}");
        ShowToast(LogLevel.Success, "Site Updated", $"{updated.Name} saved.");
    }

    [RelayCommand]
    private async Task DeleteSiteAsync(SiteProfile? site)
    {
        var target = site ?? SelectedSite;
        if (target is null || IsVaultLocked || HasSitesLoadError)
            return;

        if (ConfirmActionAsync is not null)
        {
            var ok = await ConfirmActionAsync("Delete Site", $"Remove saved profile \"{target.Name}\" ({target.EndpointSummary})?");
            if (!ok) return;
        }

        _allSites.RemoveAll(s => s.Id == target.Id);
        _storage.SaveSites(_allSites);
        RefreshFilteredSites();
        AddLog(LogLevel.Warning, $"Deleted site profile: {target.Name}");
        ShowToast(LogLevel.Warning, "Site Removed", $"Deleted profile \"{target.Name}\".");
    }

    [RelayCommand]
    private void LockVault()
    {
        if (!_protector.IsMasterPasswordEnabled)
            return;
        _protector.Lock();
        RefreshVaultState();
        ShowToast(LogLevel.Info, "Vault Locked", "Saved credentials are locked.");
    }

    [RelayCommand]
    private async Task UnlockVaultAsync()
    {
        if (!_protector.IsLocked || PromptVaultUnlockAsync is null)
            return;

        var ok = await PromptVaultUnlockAsync(pw => _protector.Unlock(pw));
        if (ok)
        {
            RefreshVaultState();
            ShowToast(LogLevel.Success, "Vault Unlocked", "Saved server profiles loaded.");
        }
    }

    public string ExportSitesToPortableFile(bool includeSecrets)
    {
        if (IsVaultLocked)
            throw new InvalidOperationException("Unlock the vault before exporting profiles.");
        if (HasSitesLoadError)
            throw new InvalidOperationException("Cannot export profiles while data/sites.json failed to load.");

        _portablePaths.EnsureDataDirectory();
        var exportDir = Path.Combine(_portablePaths.DataDirectory, "exports");
        Directory.CreateDirectory(exportDir);
        var outPath = Path.Combine(exportDir, "winftp-sites.json");
        var json = _storage.ExportSitesJson(_allSites, _protector, includeSecrets);
        File.WriteAllText(outPath, json, new UTF8Encoding(false));
        AddLog(LogLevel.Success, $"Exported {_allSites.Count} site(s) to {outPath}");
        return outPath;
    }

    public int ImportSitesFromJsonOrDefaultFile(string rawJsonOrEmpty)
    {
        if (IsVaultLocked)
            throw new InvalidOperationException("Unlock the vault before importing profiles.");
        if (HasSitesLoadError)
            throw new InvalidOperationException("Repair data/sites.json and reload before importing profiles.");

        var json = rawJsonOrEmpty.Trim();
        if (string.IsNullOrEmpty(json))
        {
            var defaultPath = Path.Combine(_portablePaths.DataDirectory, "exports", "winftp-sites.json");
            if (!File.Exists(defaultPath))
                throw new FileNotFoundException($"Paste JSON content or place a backup file at {defaultPath}.");
            json = File.ReadAllText(defaultPath);
        }

        var imported = _storage.ParseImportSitesJson(json, _protector, _allSites.Select(s => s.Id));
        if (imported.Count == 0)
            return 0;

        _allSites.AddRange(imported);
        _storage.SaveSites(_allSites);
        RefreshFilteredSites();
        AddLog(LogLevel.Success, $"Imported {imported.Count} site profile(s) into portable vault.");
        return imported.Count;
    }

    private void RefreshFilteredSites()
    {
        FilteredSites.Clear();
        var q = SiteSearchQuery.Trim();
        var matches = string.IsNullOrEmpty(q)
            ? _allSites
            : _allSites.Where(s =>
                s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Host.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Group.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var item in matches.OrderBy(s => s.Group, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            FilteredSites.Add(item);
    }

    // --- PANEL LOKAL ---

    public void FocusLocalPane() => ActivePane = "local";
    public void FocusRemotePane() => ActivePane = "remote";

    public void NavigateLocal(string path)
    {
        try
        {
            var resolved = _localFiles.NormalizeOrFallback(path);
            var list = _localFiles.ListDirectory(resolved, ShowHiddenFiles);
            LocalPath = resolved;
            if (ActiveTab is not null)
            {
                ActiveTab.LocalPath = resolved;
                ActiveTab.AllLocalEntries = list;
            }

            var root = Path.GetPathRoot(resolved);
            if (!string.IsNullOrEmpty(root) && Drives.Contains(root))
            {
                _suppressDriveNavigation = true;
                SelectedDrive = root;
                _suppressDriveNavigation = false;
            }

            ApplyLocalFilter();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Local folder error: {ex.Message}";
            AddLog(LogLevel.Error, $"Local navigation failed ({path}): {ex.Message}");
        }
    }

    private void ApplyLocalFilter()
    {
        LocalEntries.Clear();
        var source = ActiveTab?.AllLocalEntries ?? [];
        var q = LocalSearchQuery.Trim();

        var parent = source.FirstOrDefault(e => e.IsParentEntry);
        if (parent is not null)
            LocalEntries.Add(parent);

        var filtered = source
            .Where(e => !e.IsParentEntry)
            .Where(e => string.IsNullOrEmpty(q) || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var entry in SortFileEntries(filtered, LocalSortField, LocalSortAscending))
            LocalEntries.Add(entry);

        DirectoryCompareService.ApplyCompare(LocalEntries, RemoteEntries, IsCompareActive && IsConnected);
        OnPropertyChanged(nameof(LocalStatsText));
    }

    [RelayCommand]
    private void SortLocalBy(string? fieldName)
    {
        if (!Enum.TryParse<FileSortField>(fieldName, ignoreCase: true, out var field))
            return;

        if (LocalSortField == field)
            LocalSortAscending = !LocalSortAscending;
        else
        {
            LocalSortField = field;
            LocalSortAscending = true;
        }
        ApplyLocalFilter();
    }

    [RelayCommand]
    private void SortRemoteBy(string? fieldName)
    {
        if (!Enum.TryParse<FileSortField>(fieldName, ignoreCase: true, out var field))
            return;

        if (RemoteSortField == field)
            RemoteSortAscending = !RemoteSortAscending;
        else
        {
            RemoteSortField = field;
            RemoteSortAscending = true;
        }
        ApplyRemoteFilter();
    }

    private static IEnumerable<FileEntry> SortFileEntries(IEnumerable<FileEntry> items, FileSortField field, bool ascending)
    {
        var orderedDirs = items.OrderByDescending(e => e.IsDirectory);
        IOrderedEnumerable<FileEntry> sorted = field switch
        {
            FileSortField.Size => ascending
                ? orderedDirs.ThenBy(e => e.Size)
                : orderedDirs.ThenByDescending(e => e.Size),
            FileSortField.Modified => ascending
                ? orderedDirs.ThenBy(e => e.Modified)
                : orderedDirs.ThenByDescending(e => e.Modified),
            FileSortField.Permissions => ascending
                ? orderedDirs.ThenBy(e => e.Permissions, StringComparer.Ordinal)
                : orderedDirs.ThenByDescending(e => e.Permissions, StringComparer.Ordinal),
            _ => ascending
                ? orderedDirs.ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                : orderedDirs.ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase)
        };
        return sorted;
    }

    [RelayCommand]
    private void RefreshLocal() => NavigateLocal(LocalPath);

    [RelayCommand]
    private void GoLocalUp()
    {
        var parent = Directory.GetParent(LocalPath);
        if (parent is not null)
            NavigateLocal(parent.FullName);
    }

    [RelayCommand]
    private void GoLocalHome() => NavigateLocal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    [RelayCommand]
    private async Task OpenLocalEntryAsync(FileEntry? entry)
    {
        var target = entry ?? SelectedLocalEntry;
        if (target is null)
            return;

        if (target.IsDirectory)
        {
            NavigateLocal(target.FullPath);
        }
        else if (target.CanQuickEdit)
        {
            await EditLocalFileAsync(target);
        }
        else if (IsConnected && !IsSshOnlyMode)
        {
            await UploadSelectedAsync();
        }
    }

    [RelayCommand]
    private async Task CreateLocalFolderAsync()
    {
        if (PromptInputAsync is null) return;
        var name = await PromptInputAsync("New Local Folder", "Enter new folder name:", "");
        if (!LocalFileService.TryValidateLocalName(name, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(name))
                ShowToast(LogLevel.Warning, "Invalid Folder Name", error);
            return;
        }

        try
        {
            _localFiles.CreateDirectory(LocalPath, validName);
            RefreshLocal();
            AddLog(LogLevel.Success, $"Created local folder: {validName}");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Create local folder failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Create Folder Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CreateLocalFileAsync()
    {
        if (PromptInputAsync is null) return;
        var name = await PromptInputAsync("New Local File", "Enter new file name:", "");
        if (!LocalFileService.TryValidateLocalName(name, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(name))
                ShowToast(LogLevel.Warning, "Invalid File Name", error);
            return;
        }

        try
        {
            _localFiles.CreateEmptyFile(LocalPath, validName);
            RefreshLocal();
            AddLog(LogLevel.Success, $"Created local file: {validName}");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Create local file failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Create File Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task RenameLocalEntryAsync()
    {
        if (SelectedLocalEntry is null || SelectedLocalEntry.IsParentEntry || PromptInputAsync is null)
            return;

        var newName = await PromptInputAsync("Rename Local Item", "Enter new name:", SelectedLocalEntry.Name);
        if (!LocalFileService.TryValidateLocalName(newName, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(newName))
                ShowToast(LogLevel.Warning, "Invalid Item Name", error);
            return;
        }
        if (validName == SelectedLocalEntry.Name)
            return;

        try
        {
            _localFiles.RenameEntry(SelectedLocalEntry, validName);
            RefreshLocal();
            AddLog(LogLevel.Success, $"Renamed local item to: {validName}");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Local rename failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Rename Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteLocalEntryAsync()
    {
        var targets = SelectedLocalEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedLocalEntry is { IsParentEntry: false })
            targets.Add(SelectedLocalEntry);

        if (targets.Count == 0)
            return;

        if (_settings.ConfirmDelete && ConfirmActionAsync is not null)
        {
            var label = targets.Count == 1 ? $"\"{targets[0].Name}\"" : $"{targets.Count} selected items";
            var ok = await ConfirmActionAsync("Delete Local Item", $"Permanently delete {label}?");
            if (!ok) return;
        }

        try
        {
            foreach (var item in targets)
                _localFiles.DeleteEntry(item);
            RefreshLocal();
            AddLog(LogLevel.Warning, $"Deleted {targets.Count} local item(s)");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Local delete failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Delete Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task EditLocalFileAsync(FileEntry? entry)
    {
        var target = entry ?? SelectedLocalEntry;
        if (target is null || target.IsDirectory || target.IsParentEntry || OpenQuickEditorAsync is null)
            return;

        try
        {
            var content = _localFiles.ReadTextFile(target.FullPath);
            await OpenQuickEditorAsync(
                target.FullPath,
                content,
                false,
                _settings.EditorWordWrap,
                _settings.EditorTabSize,
                updatedContent =>
                {
                    _localFiles.WriteTextFile(target.FullPath, updatedContent);
                    RefreshLocal();
                    AddLog(LogLevel.Success, $"Saved local file: {target.Name}");
                    ShowToast(LogLevel.Success, "File Saved", target.Name);
                    return Task.CompletedTask;
                });
        }
        catch (Exception ex)
        {
            ShowToast(LogLevel.Error, "Cannot Open Editor", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ZipLocalEntriesAsync()
    {
        var targets = SelectedLocalEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedLocalEntry is { IsParentEntry: false })
            targets.Add(SelectedLocalEntry);

        if (targets.Count == 0)
        {
            ShowToast(LogLevel.Warning, "No Selection", "Select one or more local files or folders to compress.");
            return;
        }

        if (PromptInputAsync is null)
            return;

        var defaultName = targets.Count == 1
            ? (targets[0].IsDirectory
                ? $"{targets[0].Name}.zip"
                : $"{(string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(targets[0].Name)) ? targets[0].Name : Path.GetFileNameWithoutExtension(targets[0].Name))}.zip")
            : "archive.zip";

        var input = await PromptInputAsync("Compress Local Items to ZIP", "Enter archive file name (.zip):", defaultName);
        if (string.IsNullOrWhiteSpace(input))
            return;

        var archiveName = input.Trim();
        if (!archiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            archiveName += ".zip";

        if (!LocalFileService.TryResolveSafeChildPath(LocalPath, archiveName, out var targetZipPath, out var nameError))
        {
            ShowToast(LogLevel.Warning, "Invalid Archive Name", nameError);
            return;
        }

        var overwrite = false;
        if (File.Exists(targetZipPath))
        {
            if (ConfirmActionAsync is not null)
            {
                overwrite = await ConfirmActionAsync("Overwrite Archive", $"\"{archiveName}\" already exists. Overwrite it?");
                if (!overwrite)
                    return;
            }
            else
            {
                overwrite = true;
            }
        }

        try
        {
            StatusMessage = $"Compressing {targets.Count} local item(s) to {archiveName}...";
            AddLog(LogLevel.Command, $"LOCAL ZIP {archiveName} ({targets.Count} item(s))");
            var createdPath = await Task.Run(() => _localFiles.CompressToZip(LocalPath, targets, archiveName, overwrite));
            RefreshLocal();
            StatusMessage = $"Created archive {Path.GetFileName(createdPath)}";
            AddLog(LogLevel.Success, $"Created local archive: {createdPath}");
            ShowToast(LogLevel.Success, "ZIP Created", Path.GetFileName(createdPath));
        }
        catch (Exception ex)
        {
            StatusMessage = $"Local ZIP failed: {ex.Message}";
            AddLog(LogLevel.Error, $"Local ZIP failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Compress Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task UnzipLocalEntryAsync()
    {
        var target = SelectedLocalEntry;
        if (target is null || target.IsParentEntry || target.IsDirectory ||
            !target.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ShowToast(LogLevel.Warning, "Select a ZIP File", "Select a local .zip archive to extract.");
            return;
        }

        if (PromptInputAsync is null)
            return;

        var defaultFolder = Path.GetFileNameWithoutExtension(target.Name);
        if (string.IsNullOrWhiteSpace(defaultFolder))
            defaultFolder = "extracted";

        var input = await PromptInputAsync("Extract Local ZIP", "Destination folder name (or '.' to extract into current folder):", defaultFolder);
        if (input is null)
            return;

        var trimmed = input.Trim();
        string destDir;
        if (string.IsNullOrEmpty(trimmed) || trimmed == ".")
        {
            destDir = Path.GetFullPath(LocalPath);
        }
        else if (!LocalFileService.TryResolveSafeChildPath(LocalPath, trimmed, out destDir, out var pathErr))
        {
            ShowToast(LogLevel.Warning, "Invalid Destination Folder", pathErr);
            return;
        }

        try
        {
            StatusMessage = $"Extracting {target.Name}...";
            AddLog(LogLevel.Command, $"LOCAL UNZIP {target.Name} -> {destDir}");
            var count = await Task.Run(() => _localFiles.ExtractZip(target.FullPath, destDir));
            RefreshLocal();
            StatusMessage = $"Extracted {count} file(s) from {target.Name}";
            AddLog(LogLevel.Success, $"Extracted {count} file(s) to {destDir}");
            ShowToast(LogLevel.Success, "ZIP Extracted", $"Extracted {count} file(s) from {target.Name}.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Local Unzip failed: {ex.Message}";
            AddLog(LogLevel.Error, $"Local Unzip failed ({target.Name}): {ex.Message}");
            ShowToast(LogLevel.Error, "Extract Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ShowLocalPropertiesAsync(FileEntry? entry)
    {
        var target = entry ?? SelectedLocalEntry;
        if (target is null || target.IsParentEntry || OpenPropertiesDialogAsync is null)
            return;
        await OpenPropertiesDialogAsync(target, false);
    }

    [RelayCommand]
    private void OpenLocalInExplorer()
    {
        try
        {
            if (SelectedLocalEntry is { IsParentEntry: false } entry)
                _localFiles.RevealInExplorer(entry.FullPath);
            else
                _localFiles.RevealInExplorer(LocalPath);
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Could not open folder in OS file manager: {ex.Message}");
        }
    }

    // --- PANEL REMOTE ---

    [RelayCommand]
    private Task NavigateRemoteAsync(string? path)
    {
        if (ActiveTab is null) return Task.CompletedTask;
        return NavigateRemoteOnTabAsync(ActiveTab, path ?? RemotePath);
    }

    private async Task NavigateRemoteOnTabAsync(TabSession tab, string path)
    {
        if (!tab.IsConnected || tab.RemoteClient is null || !tab.RemoteClient.SupportsFileBrowsing)
            return;

        var target = RemotePathHelper.Normalize(path);
        try
        {
            StatusMessage = $"Listing {target}...";
            var items = await tab.RemoteClient.ListDirectoryAsync(target, ShowHiddenFiles);
            tab.AllRemoteEntries = items;
            tab.RemotePath = target;

            if (ActiveTab == tab)
            {
                RemotePath = target;
                ApplyRemoteFilter();
                StatusMessage = $"Loaded {target} ({items.Count(i => !i.IsParentEntry)} items)";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Remote list failed: {ex.Message}";
            AddLog(LogLevel.Error, $"LIST {target} failed: {ex.Message}");
        }
    }

    private void ApplyRemoteFilter()
    {
        RemoteEntries.Clear();
        var source = ActiveTab?.AllRemoteEntries ?? [];
        var q = RemoteSearchQuery.Trim();

        var parent = source.FirstOrDefault(e => e.IsParentEntry);
        if (parent is not null)
            RemoteEntries.Add(parent);

        var filtered = source
            .Where(e => !e.IsParentEntry)
            .Where(e => string.IsNullOrEmpty(q) || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var entry in SortFileEntries(filtered, RemoteSortField, RemoteSortAscending))
            RemoteEntries.Add(entry);

        DirectoryCompareService.ApplyCompare(LocalEntries, RemoteEntries, IsCompareActive && IsConnected);
        OnPropertyChanged(nameof(RemoteStatsText));
    }

    [RelayCommand]
    private Task RefreshRemoteAsync() => NavigateRemoteAsync(RemotePath);

    [RelayCommand]
    private Task GoRemoteUpAsync() => NavigateRemoteAsync(RemotePathHelper.GetParent(RemotePath));

    [RelayCommand]
    private Task GoRemoteRootAsync() => NavigateRemoteAsync("/");

    [RelayCommand]
    private async Task OpenRemoteEntryAsync(FileEntry? entry)
    {
        var target = entry ?? SelectedRemoteEntry;
        if (target is null || !IsConnected || IsSshOnlyMode)
            return;

        if (target.IsDirectory)
            await NavigateRemoteAsync(target.FullPath);
        else if (target.CanQuickEdit)
            await EditRemoteFileAsync(target);
        else
            await DownloadSelectedAsync();
    }

    [RelayCommand]
    private async Task CreateRemoteFolderAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client } || PromptInputAsync is null)
            return;

        var name = await PromptInputAsync("New Remote Folder", "Enter new remote folder name:", "");
        if (!RemotePathHelper.TryValidateSingleName(name, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(name))
                ShowToast(LogLevel.Warning, "Invalid Folder Name", error);
            return;
        }

        var targetPath = RemotePathHelper.Combine(RemotePath, validName);
        try
        {
            AddLog(LogLevel.Command, $"MKD {targetPath}");
            await client.CreateDirectoryAsync(targetPath);
            AddLog(LogLevel.Success, $"Created remote folder: {targetPath}");
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Create remote folder failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Create Folder Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CreateRemoteFileAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client } || PromptInputAsync is null)
            return;

        var name = await PromptInputAsync("New Remote File", "Enter new remote file name:", "");
        if (!RemotePathHelper.TryValidateSingleName(name, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(name))
                ShowToast(LogLevel.Warning, "Invalid File Name", error);
            return;
        }

        var targetPath = RemotePathHelper.Combine(RemotePath, validName);
        try
        {
            AddLog(LogLevel.Command, $"CREATE {targetPath}");
            await client.WriteSmallFileAsync(targetPath, []);
            AddLog(LogLevel.Success, $"Created remote file: {targetPath}");
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Create remote file failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Create File Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task RenameRemoteEntryAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client } ||
            SelectedRemoteEntry is null || SelectedRemoteEntry.IsParentEntry || PromptInputAsync is null)
            return;

        var newName = await PromptInputAsync("Rename Remote Item", "Enter new name:", SelectedRemoteEntry.Name);
        if (!RemotePathHelper.TryValidateSingleName(newName, out var validName, out var error))
        {
            if (!string.IsNullOrEmpty(newName))
                ShowToast(LogLevel.Warning, "Invalid Item Name", error);
            return;
        }
        if (validName == SelectedRemoteEntry.Name)
            return;

        var parent = RemotePathHelper.GetParent(SelectedRemoteEntry.FullPath);
        var newPath = RemotePathHelper.Combine(parent, validName);

        try
        {
            AddLog(LogLevel.Command, $"RNFR {SelectedRemoteEntry.FullPath} -> RNTO {newPath}");
            await client.RenameAsync(SelectedRemoteEntry.FullPath, newPath);
            AddLog(LogLevel.Success, $"Renamed remote item to: {newName}");
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Remote rename failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Rename Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteRemoteEntryAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client })
            return;

        var targets = SelectedRemoteEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedRemoteEntry is { IsParentEntry: false })
            targets.Add(SelectedRemoteEntry);

        if (targets.Count == 0)
            return;

        if (_settings.ConfirmDelete && ConfirmActionAsync is not null)
        {
            var label = targets.Count == 1 ? $"\"{targets[0].Name}\"" : $"{targets.Count} selected items";
            var ok = await ConfirmActionAsync("Delete Remote Item", $"Permanently delete {label} from server?");
            if (!ok) return;
        }

        try
        {
            foreach (var target in targets)
            {
                AddLog(LogLevel.Command, $"DELE {target.FullPath}");
                if (target.IsDirectory)
                    await client.DeleteDirectoryAsync(target.FullPath);
                else
                    await client.DeleteFileAsync(target.FullPath);
            }

            AddLog(LogLevel.Warning, $"Deleted {targets.Count} remote item(s)");
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Remote delete failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Delete Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ChmodRemoteEntryAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client } ||
            SelectedRemoteEntry is null || SelectedRemoteEntry.IsParentEntry)
            return;

        var target = SelectedRemoteEntry;
        int chmodDigits;
        bool recursive = false;

        if (OpenChmodDialogAsync is not null)
        {
            var modalResult = await OpenChmodDialogAsync(target);
            if (modalResult is null) return;
            chmodDigits = modalResult.Value.ChmodDigits;
            recursive = modalResult.Value.Recursive;
        }
        else if (PromptInputAsync is not null)
        {
            var defaultMode = target.IsDirectory ? "755" : "644";
            var input = await PromptInputAsync("Change Permissions (CHMOD)", $"Octal mode for \"{target.Name}\" (e.g. 755 or 644):", defaultMode);
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!RemotePathHelper.TryParseChmod(input, out chmodDigits))
            {
                ShowToast(LogLevel.Warning, "Invalid CHMOD", "Enter 3 octal digits (e.g. 755 or 644).");
                return;
            }
        }
        else
        {
            return;
        }

        try
        {
            AddLog(LogLevel.Command, $"CHMOD {chmodDigits:D3} {target.FullPath}{(recursive ? " (recursive)" : "")}");
            await client.ChangePermissionsAsync(target.FullPath, chmodDigits, recursive);
            AddLog(LogLevel.Success, $"Permissions updated to {chmodDigits:D3} on {target.Name}");
            ShowToast(LogLevel.Success, "Permissions Updated", $"{target.Name} set to {chmodDigits:D3}.");
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"CHMOD failed: {ex.Message}");
            ShowToast(LogLevel.Error, "CHMOD Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task EditRemoteFileAsync(FileEntry? entry)
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client } || OpenQuickEditorAsync is null)
            return;

        var target = entry ?? SelectedRemoteEntry;
        if (target is null || target.IsDirectory || target.IsParentEntry)
            return;

        try
        {
            StatusMessage = $"Reading {target.Name}...";
            var bytes = await client.ReadSmallFileAsync(target.FullPath);
            var text = Encoding.UTF8.GetString(bytes);

            await OpenQuickEditorAsync(
                target.FullPath,
                text,
                true,
                _settings.EditorWordWrap,
                _settings.EditorTabSize,
                async updatedContent =>
                {
                    var outBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(updatedContent);
                    await client.WriteSmallFileAsync(target.FullPath, outBytes);
                    AddLog(LogLevel.Success, $"Saved & uploaded remote file: {target.FullPath}");
                    ShowToast(LogLevel.Success, "Uploaded", target.Name);
                    await RefreshRemoteAsync();
                });
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Quick Editor failed ({target.FullPath}): {ex.Message}");
            ShowToast(LogLevel.Error, "Cannot Edit Remote File", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ZipRemoteEntriesAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client })
            return;

        if (!client.SupportsRemoteArchive)
        {
            ShowToast(LogLevel.Warning, "SFTP Required", "Server-side ZIP compression requires an SFTP (SSH) session.");
            return;
        }

        var targets = SelectedRemoteEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedRemoteEntry is { IsParentEntry: false })
            targets.Add(SelectedRemoteEntry);

        if (targets.Count == 0)
        {
            ShowToast(LogLevel.Warning, "No Selection", "Select one or more remote files or folders to compress.");
            return;
        }

        if (PromptInputAsync is null)
            return;

        var defaultName = targets.Count == 1
            ? (targets[0].IsDirectory
                ? $"{targets[0].Name}.zip"
                : $"{(string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(targets[0].Name)) ? targets[0].Name : Path.GetFileNameWithoutExtension(targets[0].Name))}.zip")
            : "archive.zip";

        var input = await PromptInputAsync("Compress Remote Items to ZIP", "Enter archive file name (.zip):", defaultName);
        if (string.IsNullOrWhiteSpace(input))
            return;

        var archiveName = input.Trim();
        if (!archiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            archiveName += ".zip";

        if (!RemotePathHelper.TryValidateSingleName(archiveName, out var validArchive, out var nameError))
        {
            ShowToast(LogLevel.Warning, "Invalid Archive Name", nameError);
            return;
        }

        var itemNames = targets.Select(t => t.Name).ToList();
        var workingDir = RemotePathHelper.Normalize(RemotePath);

        try
        {
            StatusMessage = $"Compressing {itemNames.Count} remote item(s) into {validArchive}...";
            AddLog(LogLevel.Command, $"ZIP {RemotePathHelper.Combine(workingDir, validArchive)} ({string.Join(", ", itemNames)})");
            await client.CompressToZipAsync(workingDir, itemNames, validArchive);
            await RefreshRemoteAsync();
            StatusMessage = $"Created remote archive {validArchive}";
            AddLog(LogLevel.Success, $"Created remote archive: {RemotePathHelper.Combine(workingDir, validArchive)}");
            ShowToast(LogLevel.Success, "Remote ZIP Created", validArchive);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Remote ZIP failed: {ex.Message}";
            AddLog(LogLevel.Error, $"Remote ZIP failed: {ex.Message}");
            ShowToast(LogLevel.Error, "Remote Compress Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task UnzipRemoteEntryAsync()
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client })
            return;

        if (!client.SupportsRemoteArchive)
        {
            ShowToast(LogLevel.Warning, "SFTP Required", "Server-side ZIP extraction requires an SFTP (SSH) session.");
            return;
        }

        var target = SelectedRemoteEntry;
        if (target is null || target.IsParentEntry || target.IsDirectory ||
            !target.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ShowToast(LogLevel.Warning, "Select a ZIP File", "Select a remote .zip archive to extract.");
            return;
        }

        if (PromptInputAsync is null)
            return;

        var defaultFolder = Path.GetFileNameWithoutExtension(target.Name);
        if (string.IsNullOrWhiteSpace(defaultFolder))
            defaultFolder = "extracted";

        var input = await PromptInputAsync("Extract Remote ZIP", "Destination folder name (or '.' to extract into current folder):", defaultFolder);
        if (input is null)
            return;

        var trimmed = input.Trim();
        var workingDir = RemotePathHelper.Normalize(RemotePath);
        string destRemoteDir;
        if (string.IsNullOrEmpty(trimmed) || trimmed == ".")
        {
            destRemoteDir = workingDir;
        }
        else if (RemotePathHelper.TryValidateSingleName(trimmed, out var validFolder, out var folderErr))
        {
            destRemoteDir = RemotePathHelper.Combine(workingDir, validFolder);
        }
        else
        {
            ShowToast(LogLevel.Warning, "Invalid Destination Folder", folderErr);
            return;
        }

        try
        {
            StatusMessage = $"Extracting {target.Name} on server...";
            AddLog(LogLevel.Command, $"UNZIP {target.FullPath} -> {destRemoteDir}");
            await client.ExtractZipAsync(target.FullPath, destRemoteDir);
            await RefreshRemoteAsync();
            StatusMessage = $"Extracted {target.Name} -> {destRemoteDir}";
            AddLog(LogLevel.Success, $"Extracted remote archive {target.Name} -> {destRemoteDir}");
            ShowToast(LogLevel.Success, "Remote ZIP Extracted", $"{target.Name} extracted to {destRemoteDir}.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Remote Unzip failed: {ex.Message}";
            AddLog(LogLevel.Error, $"Remote Unzip failed ({target.FullPath}): {ex.Message}");
            ShowToast(LogLevel.Error, "Remote Extract Failed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ShowRemotePropertiesAsync(FileEntry? entry)
    {
        var target = entry ?? SelectedRemoteEntry;
        if (target is null || target.IsParentEntry || OpenPropertiesDialogAsync is null)
            return;
        await OpenPropertiesDialogAsync(target, true);
    }

    // --- PARALLEL TRANSFER QUEUE & CONFLICT RESOLUTION ---

    [RelayCommand]
    private async Task UploadSelectedAsync()
    {
        var targets = SelectedLocalEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedLocalEntry is { IsParentEntry: false })
            targets.Add(SelectedLocalEntry);

        if (targets.Count == 0)
        {
            StatusMessage = "Select a local file or folder to upload.";
            return;
        }

        await EnqueueUploadPathsAsync(targets.Select(t => t.FullPath));
    }

    public async Task HandleExternalDropAsync(IEnumerable<string> droppedPaths)
    {
        if (!IsConnected || IsSshOnlyMode)
        {
            ShowToast(LogLevel.Warning, "Not Connected", "Connect to a remote server first before dropping files.");
            return;
        }
        await EnqueueUploadPathsAsync(droppedPaths);
    }

    public async Task EnqueueUploadPathsAsync(IEnumerable<string> localPaths)
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client })
        {
            StatusMessage = "Connect to a server before uploading.";
            return;
        }

        var batchId = Guid.NewGuid().ToString("N");
        var remoteBase = RemotePathHelper.Normalize(ActiveTab.RemotePath);
        var queuedItems = new List<TransferItem>();

        foreach (var rawPath in localPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            var cleanLocal = Path.GetFullPath(rawPath);

            if (File.Exists(cleanLocal))
            {
                var fi = new FileInfo(cleanLocal);
                queuedItems.Add(new TransferItem
                {
                    BatchId = batchId,
                    SessionId = ActiveTab.Id,
                    Direction = TransferDirection.Upload,
                    FileName = fi.Name,
                    LocalPath = cleanLocal,
                    RemotePath = RemotePathHelper.Combine(remoteBase, fi.Name),
                    TotalBytes = fi.Length,
                    Status = TransferStatus.Queued,
                    Message = "Queued"
                });
            }
            else if (Directory.Exists(cleanLocal))
            {
                var rootName = Path.GetFileName(cleanLocal.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var targetRemoteRoot = RemotePathHelper.Combine(remoteBase, rootName);
                await client.CreateDirectoryAsync(targetRemoteRoot);

                foreach (var dir in Directory.EnumerateDirectories(cleanLocal, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(cleanLocal, dir).Replace('\\', '/');
                    await client.CreateDirectoryAsync(RemotePathHelper.Combine(targetRemoteRoot, rel));
                }

                foreach (var file in Directory.EnumerateFiles(cleanLocal, "*", SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(file);
                    var rel = Path.GetRelativePath(cleanLocal, file).Replace('\\', '/');
                    queuedItems.Add(new TransferItem
                    {
                        BatchId = batchId,
                        SessionId = ActiveTab.Id,
                        Direction = TransferDirection.Upload,
                        FileName = fi.Name,
                        LocalPath = file,
                        RemotePath = RemotePathHelper.Combine(targetRemoteRoot, rel),
                        TotalBytes = fi.Length,
                        Status = TransferStatus.Queued,
                        Message = "Queued"
                    });
                }
            }
        }

        if (queuedItems.Count == 0)
            return;

        ShowBottomPanel = true;
        BottomTabIndex = 0;

        foreach (var item in queuedItems)
        {
            TransferQueue.Insert(0, item);
            _pendingTransfers.Enqueue(item);
        }

        AddLog(LogLevel.Info, $"Queued {queuedItems.Count} upload item(s) -> {remoteBase}");
        ShowToast(LogLevel.Info, "Uploads Queued", $"Queued {queuedItems.Count} file(s) for upload.");
        PumpTransferWorkers();
    }

    [RelayCommand]
    private async Task DownloadSelectedAsync()
    {
        var targets = SelectedRemoteEntries.Where(e => !e.IsParentEntry).ToList();
        if (targets.Count == 0 && SelectedRemoteEntry is { IsParentEntry: false })
            targets.Add(SelectedRemoteEntry);

        if (targets.Count == 0)
        {
            StatusMessage = "Select a remote file or folder to download.";
            return;
        }

        await EnqueueDownloadEntriesAsync(targets);
    }

    public async Task EnqueueDownloadEntriesAsync(IEnumerable<FileEntry> remoteEntries)
    {
        if (ActiveTab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } client })
        {
            StatusMessage = "Connect to a server before downloading.";
            return;
        }

        var batchId = Guid.NewGuid().ToString("N");
        var localBase = Path.GetFullPath(LocalPath);

        var plan = await DownloadPlanner.BuildPlanAsync(
            remoteEntries,
            localBase,
            remoteDir => client.ListDirectoryAsync(remoteDir, ShowHiddenFiles));

        foreach (var notice in plan.Notices)
            AddLog(notice.Level, notice.Message);

        if (plan.TotalBlockedOrSkipped > 0)
        {
            var reasons = new List<string>();
            if (plan.BlockedPathCount > 0) reasons.Add($"{plan.BlockedPathCount} unsafe path(s)");
            if (plan.SkippedSymlinkCount > 0) reasons.Add($"{plan.SkippedSymlinkCount} symlink(s)");
            if (plan.CollisionCount > 0) reasons.Add($"{plan.CollisionCount} name collision(s)");
            if (plan.DepthOrCycleSkippedCount > 0) reasons.Add($"{plan.DepthOrCycleSkippedCount} cycle/depth limit");
            ShowToast(LogLevel.Warning, "Download Entries Filtered", $"Skipped/blocked: {string.Join(", ", reasons)}.", 5500);
        }

        // Buat folder lokal yang telah lolos validasi (dengan pemeriksaan ulang terhadap reparse point)
        foreach (var dirPath in plan.DirectoriesToCreate)
        {
            if (!LocalFileService.TryEnsureNoReparsePointsWithinBase(localBase, dirPath, out var dirErr))
            {
                AddLog(LogLevel.Error, $"Blocked local folder creation \"{dirPath}\": {dirErr}");
                continue;
            }
            Directory.CreateDirectory(dirPath);
        }

        var queuedItems = new List<TransferItem>(plan.Files.Count);
        foreach (var file in plan.Files)
        {
            if (!LocalFileService.TryEnsureNoReparsePointsWithinBase(localBase, file.LocalPath, out var fileErr))
            {
                AddLog(LogLevel.Error, $"Blocked local download target \"{file.LocalPath}\": {fileErr}");
                continue;
            }

            queuedItems.Add(new TransferItem
            {
                BatchId = batchId,
                SessionId = ActiveTab.Id,
                Direction = TransferDirection.Download,
                FileName = file.FileName,
                LocalPath = file.LocalPath,
                DownloadRootPath = localBase,
                RemotePath = file.RemotePath,
                TotalBytes = file.Size,
                Status = TransferStatus.Queued,
                Message = "Queued"
            });
        }

        if (queuedItems.Count == 0)
            return;

        ShowBottomPanel = true;
        BottomTabIndex = 0;

        foreach (var item in queuedItems)
        {
            TransferQueue.Insert(0, item);
            _pendingTransfers.Enqueue(item);
        }

        AddLog(LogLevel.Info, $"Queued {queuedItems.Count} download item(s) -> {localBase}");
        ShowToast(LogLevel.Info, "Downloads Queued", $"Queued {queuedItems.Count} file(s) for download.");
        PumpTransferWorkers();
    }

    private void PumpTransferWorkers()
    {
        var limit = Math.Clamp(_maxConcurrentTransfers, 1, 8);
        while (_activeWorkers < limit && !_pendingTransfers.IsEmpty)
        {
            if (!_pendingTransfers.TryDequeue(out var next))
                break;

            if (next.Status != TransferStatus.Queued)
                continue;

            Interlocked.Increment(ref _activeWorkers);
            Dispatcher.UIThread.Post(() => IsTransferring = true);
            _ = Task.Run(() => ExecuteTransferJobAsync(next));
        }
    }

    private async Task ExecuteTransferJobAsync(TransferItem item)
    {
        var cts = new CancellationTokenSource();
        _activeJobTokens[item.Id] = cts;
        var ct = cts.Token;

        IRemoteTransferClient? workerClient = null;
        IDisposable? targetLease = null;
        try
        {
            var tab = Tabs.FirstOrDefault(t => t.Id == item.SessionId);
            if (tab is not { IsConnected: true, RemoteClient: { SupportsFileBrowsing: true } mainClient })
                throw new InvalidOperationException("Target session is no longer connected.");

            // Serialisasikan transfer antar-batch / retry yang mengarah ke path tujuan yang sama
            targetLease = await AcquireTransferTargetLeaseAsync(item, ct);

            workerClient = await mainClient.CloneForTransferAsync(ct);

            Dispatcher.UIThread.Post(() =>
            {
                item.Status = TransferStatus.InProgress;
                item.Message = item.Direction == TransferDirection.Upload ? "Uploading..." : "Downloading...";
            });

            // Cek konflik file tujuan (dapat menukar lease jika user/policy memilih Rename)
            var (skip, updatedLease) = await HandleTransferConflictAsync(workerClient, item, targetLease, ct);
            targetLease = updatedLease;
            if (skip)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    item.Status = TransferStatus.Skipped;
                    item.Message = "Skipped";
                });
                AddLog(LogLevel.Info, $"Skipped existing file: {item.FileName}");
                return;
            }

            var progress = new Progress<TransferProgressReport>(r =>
            {
                var remaining = Math.Max(0, r.TotalBytes - r.TransferredBytes);
                var eta = r.SpeedBytesPerSec > 10 ? (int)(remaining / r.SpeedBytesPerSec) : 0;

                Dispatcher.UIThread.Post(() =>
                {
                    item.TransferredBytes = r.TransferredBytes;
                    if (r.TotalBytes > item.TotalBytes) item.TotalBytes = r.TotalBytes;
                    item.ProgressPercent = r.ProgressPercent;
                    item.SpeedBytesPerSec = r.SpeedBytesPerSec;
                    item.EtaSeconds = eta;
                    StatusMessage = $"{(item.Direction == TransferDirection.Upload ? "Uploading" : "Downloading")} {item.FileName} ({r.ProgressPercent:0.#}%)";
                });
            });

            if (item.Direction == TransferDirection.Upload)
            {
                AddLog(LogLevel.Command, $"STOR {item.FileName} -> {item.RemotePath}");
                await workerClient.UploadFileAsync(item.LocalPath, item.RemotePath, progress, ct);
                Dispatcher.UIThread.Post(() =>
                {
                    item.TransferredBytes = item.TotalBytes;
                    item.ProgressPercent = 100;
                    item.EtaSeconds = 0;
                    item.Status = TransferStatus.Completed;
                    item.Message = "Completed";
                    StatusMessage = $"Uploaded {item.FileName}";
                });
                AddLog(LogLevel.Success, $"Uploaded {item.FileName} ({FileEntry.FormatBytes(item.TotalBytes)})");
            }
            else
            {
                // Validasi ulang batas folder & reparse point tepat sebelum menulis file unduhan
                var safeTarget = LocalFileService.ValidateDownloadTargetPath(
                    item.LocalPath,
                    string.IsNullOrWhiteSpace(item.DownloadRootPath) ? null : item.DownloadRootPath);

                AddLog(LogLevel.Command, $"RETR {item.RemotePath} -> {safeTarget}");
                await workerClient.DownloadFileAsync(item.RemotePath, safeTarget, item.TotalBytes, progress, ct);
                Dispatcher.UIThread.Post(() =>
                {
                    item.TransferredBytes = item.TotalBytes;
                    item.ProgressPercent = 100;
                    item.EtaSeconds = 0;
                    item.Status = TransferStatus.Completed;
                    item.Message = "Completed";
                    StatusMessage = $"Downloaded {item.FileName}";
                });
                AddLog(LogLevel.Success, $"Downloaded {item.FileName} ({FileEntry.FormatBytes(item.TotalBytes)})");
            }

            // Refresh direktori setelah transfer selesai
            if (ActiveTab?.Id == item.SessionId)
            {
                if (item.Direction == TransferDirection.Upload)
                    await Dispatcher.UIThread.InvokeAsync(() => RefreshRemoteAsync());
                else
                    Dispatcher.UIThread.Post(RefreshLocal);
            }
        }
        catch (OperationCanceledException)
        {
            Dispatcher.UIThread.Post(() =>
            {
                item.Status = TransferStatus.Cancelled;
                item.EtaSeconds = 0;
                item.Message = "Cancelled";
            });
            AddLog(LogLevel.Warning, $"Transfer cancelled: {item.FileName}");
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                item.Status = TransferStatus.Failed;
                item.EtaSeconds = 0;
                item.Message = ex.Message;
            });
            AddLog(LogLevel.Error, $"Transfer failed ({item.FileName}): {ex.Message}");
        }
        finally
        {
            targetLease?.Dispose();
            _activeJobTokens.TryRemove(item.Id, out _);
            cts.Dispose();
            if (workerClient is not null)
                await workerClient.DisposeAsync();

            var remainingWorkers = Interlocked.Decrement(ref _activeWorkers);
            if (remainingWorkers <= 0 && _pendingTransfers.IsEmpty)
                Dispatcher.UIThread.Post(() => IsTransferring = false);

            PumpTransferWorkers();
        }
    }

    private Task<IDisposable> AcquireTransferTargetLeaseAsync(TransferItem item, CancellationToken ct)
        => item.Direction == TransferDirection.Upload
            ? _targetCoordinator.AcquireUploadTargetAsync(item.SessionId, item.RemotePath, ct)
            : _targetCoordinator.AcquireDownloadTargetAsync(item.LocalPath, ct);

    private async Task<(bool Skip, IDisposable Lease)> HandleTransferConflictAsync(
        IRemoteTransferClient client,
        TransferItem item,
        IDisposable currentLease,
        CancellationToken ct)
    {
        bool destExists = false;
        long srcSize = item.TotalBytes;
        DateTime srcMod = DateTime.MinValue;
        long destSize = 0;
        DateTime destMod = DateTime.MinValue;

        if (item.Direction == TransferDirection.Upload)
        {
            if (File.Exists(item.LocalPath))
            {
                var li = new FileInfo(item.LocalPath);
                srcSize = li.Length;
                srcMod = li.LastWriteTime;
            }
            var remoteStat = await client.StatAsync(item.RemotePath, ct);
            if (remoteStat is not null && !remoteStat.IsDirectory)
            {
                destExists = true;
                destSize = remoteStat.Size;
                destMod = remoteStat.Modified;
            }
        }
        else
        {
            var remoteStat = await client.StatAsync(item.RemotePath, ct);
            if (remoteStat is not null)
            {
                srcSize = remoteStat.Size;
                srcMod = remoteStat.Modified;
                if (srcSize > 0)
                    Dispatcher.UIThread.Post(() => item.TotalBytes = srcSize);
            }
            if (File.Exists(item.LocalPath))
            {
                var li = new FileInfo(item.LocalPath);
                destExists = true;
                destSize = li.Length;
                destMod = li.LastWriteTime;
            }
        }

        if (!destExists)
            return (false, currentLease);

        ConflictResolutionAction action;
        if (_batchConflictDecisions.TryGetValue(item.BatchId, out var batchAction))
        {
            action = batchAction;
        }
        else if (_settings.DefaultConflictAction != "ask")
        {
            action = _settings.DefaultConflictAction switch
            {
                "overwrite_newer" => ConflictResolutionAction.OverwriteNewer,
                "skip" => ConflictResolutionAction.Skip,
                _ => ConflictResolutionAction.Overwrite
            };
        }
        else if (PromptConflictAsync is null)
        {
            action = ConflictResolutionAction.Overwrite;
        }
        else
        {
            await _conflictPromptGate.WaitAsync(ct);
            try
            {
                if (_batchConflictDecisions.TryGetValue(item.BatchId, out var decidedWhileWaiting))
                {
                    action = decidedWhileWaiting;
                }
                else
                {
                    var req = new TransferConflictRequest(
                        item.FileName,
                        item.Direction,
                        item.LocalPath,
                        item.RemotePath,
                        srcSize,
                        srcMod,
                        destSize,
                        destMod);

                    var decision = await Dispatcher.UIThread.InvokeAsync(() => PromptConflictAsync(req));
                    action = decision.Action;
                    if (decision.ApplyToAll)
                        _batchConflictDecisions[item.BatchId] = action;
                }
            }
            finally
            {
                _conflictPromptGate.Release();
            }
        }

        switch (action)
        {
            case ConflictResolutionAction.Skip:
                return (true, currentLease);

            case ConflictResolutionAction.OverwriteNewer:
                if (srcMod != DateTime.MinValue && destMod != DateTime.MinValue &&
                    srcMod.ToUniversalTime() <= destMod.ToUniversalTime())
                {
                    return (true, currentLease);
                }
                return (false, currentLease);

            case ConflictResolutionAction.Rename:
                if (item.Direction == TransferDirection.Upload)
                {
                    var origRemote = item.RemotePath;
                    currentLease.Dispose();
                    while (true)
                    {
                        var nextRemote = await RemotePathHelper.NextUniqueRemotePathAsync(
                            origRemote,
                            async p => _targetCoordinator.IsUploadTargetReserved(item.SessionId, p) ||
                                       await client.StatAsync(p, ct) is not null);
                        var newLease = await _targetCoordinator.AcquireUploadTargetAsync(item.SessionId, nextRemote, ct);
                        if (await client.StatAsync(nextRemote, ct) is null)
                        {
                            item.RemotePath = nextRemote;
                            item.FileName = RemotePathHelper.GetFileName(nextRemote);
                            Dispatcher.UIThread.Post(item.RefreshPathDisplay);
                            return (false, newLease);
                        }
                        newLease.Dispose();
                    }
                }
                else
                {
                    var origLocal = item.LocalPath;
                    currentLease.Dispose();
                    while (true)
                    {
                        var nextLocal = LocalFileService.NextUniqueLocalPath(
                            origLocal,
                            p => _targetCoordinator.IsDownloadTargetReserved(p));
                        var newLease = await _targetCoordinator.AcquireDownloadTargetAsync(nextLocal, ct);
                        if (!File.Exists(nextLocal) && !Directory.Exists(nextLocal))
                        {
                            item.LocalPath = nextLocal;
                            item.FileName = Path.GetFileName(nextLocal);
                            Dispatcher.UIThread.Post(item.RefreshPathDisplay);
                            return (false, newLease);
                        }
                        newLease.Dispose();
                    }
                }

            default:
                return (false, currentLease);
        }
    }

    [RelayCommand]
    private void CancelTransferItem(TransferItem? item)
    {
        if (item is null) return;
        if (item.Status == TransferStatus.Queued)
        {
            item.Status = TransferStatus.Cancelled;
            item.Message = "Cancelled";
        }
        else if (_activeJobTokens.TryGetValue(item.Id, out var cts))
        {
            cts.Cancel();
        }
    }

    [RelayCommand]
    private void RetryTransferItem(TransferItem? item)
    {
        if (item is null || !item.CanRetry)
            return;

        item.Status = TransferStatus.Queued;
        item.TransferredBytes = 0;
        item.ProgressPercent = 0;
        item.SpeedBytesPerSec = 0;
        item.EtaSeconds = 0;
        item.Message = "Queued";
        _pendingTransfers.Enqueue(item);
        PumpTransferWorkers();
    }

    [RelayCommand]
    private void CancelTransfer() => CancelAllTransfers();

    [RelayCommand]
    private void CancelAllTransfers()
    {
        foreach (var item in TransferQueue)
        {
            if (item.Status == TransferStatus.Queued)
            {
                item.Status = TransferStatus.Cancelled;
                item.Message = "Cancelled";
            }
        }
        foreach (var kv in _activeJobTokens)
            kv.Value.Cancel();
    }

    [RelayCommand]
    private void ClearCompletedTransfers()
    {
        for (int i = TransferQueue.Count - 1; i >= 0; i--)
        {
            if (TransferQueue[i].Status is not (TransferStatus.Queued or TransferStatus.InProgress))
                TransferQueue.RemoveAt(i);
        }
    }

    // --- WORKSPACE, LAYOUT, COMPARE & KEYBOARD ACTIONS ---

    [RelayCommand]
    private void ClearLogs() => Logs.Clear();

    [RelayCommand]
    private void ToggleSiteManager() => ShowSiteManager = !ShowSiteManager;

    [RelayCommand]
    private void ToggleBottomPanel() => ShowBottomPanel = !ShowBottomPanel;

    [RelayCommand]
    private void ToggleHiddenFiles() => ShowHiddenFiles = !ShowHiddenFiles;

    [RelayCommand]
    private void ToggleLayoutMode() => IsRemoteOnlyLayout = !IsRemoteOnlyLayout;

    [RelayCommand]
    private void ToggleDirectoryCompare()
    {
        IsCompareActive = !IsCompareActive;
        ShowToast(LogLevel.Info, "Directory Compare", IsCompareActive ? "Directory comparison enabled." : "Directory comparison disabled.");
    }

    [RelayCommand]
    private void RefreshActivePane()
    {
        if (IsLocalPaneActive)
            RefreshLocal();
        else if (IsConnected && !IsSshOnlyMode)
            _ = RefreshRemoteAsync();
    }

    [RelayCommand]
    private void GoUpActivePane()
    {
        if (IsLocalPaneActive)
            GoLocalUp();
        else if (IsConnected && !IsSshOnlyMode)
            _ = GoRemoteUpAsync();
    }

    [RelayCommand]
    private async Task RenameActiveSelectionAsync()
    {
        if (IsLocalPaneActive)
            await RenameLocalEntryAsync();
        else if (IsConnected && !IsSshOnlyMode)
            await RenameRemoteEntryAsync();
    }

    [RelayCommand]
    private async Task DeleteActiveSelectionAsync()
    {
        if (IsLocalPaneActive)
            await DeleteLocalEntryAsync();
        else if (IsConnected && !IsSshOnlyMode)
            await DeleteRemoteEntryAsync();
    }

    [RelayCommand]
    private async Task ShowSettingsAsync()
    {
        if (OpenSettingsDialogAsync is null)
            return;

        var updated = await OpenSettingsDialogAsync(
            _settings,
            _protector,
            _knownHosts,
            ExportSitesToPortableFile,
            ImportSitesFromJsonOrDefaultFile);

        RefreshVaultState();
        if (updated is not null)
        {
            _settings = updated;
            _storage.SaveSettings(_settings);
            ApplySettingsToState(_settings);
            ShowToast(LogLevel.Success, "Settings Saved", "Preferences updated.");
            PumpTransferWorkers();
        }
    }

    [RelayCommand]
    private async Task ShowCommandPaletteAsync()
    {
        if (OpenCommandPaletteAsync is not null)
            await OpenCommandPaletteAsync();
    }

    public IReadOnlyList<CommandPaletteItem> BuildCommandPaletteItems()
    {
        var list = new List<CommandPaletteItem>
        {
            new() { Id = "new-tab", Label = "New Connection Tab", Group = "Workspace", Shortcut = "Ctrl+T", IconName = "plus", Execute = NewTab },
            new() { Id = "new-site", Label = "Create New Site Profile", Group = "Sites", IconName = "server", Execute = () => _ = AddSiteAsync() },
            new() { Id = "new-terminal-window", Label = "Open Portable SSH Terminal (New Window)", Group = "Terminal", Shortcut = "Ctrl+`", IconName = "terminal-2", IconColor = "#3fb950", Execute = OpenNewTerminalWindow },
            new() { Id = "toggle-layout", Label = "Toggle Dual-Pane / Remote-Only Layout", Group = "View", Shortcut = "Ctrl+Shift+D", IconName = "arrows-left-right", Execute = ToggleLayoutMode },
            new() { Id = "toggle-compare", Label = "Toggle Directory Compare", Group = "View", Shortcut = "Ctrl+Shift+C", IconName = "arrows-exchange", Execute = ToggleDirectoryCompare },
            new() { Id = "toggle-sidebar", Label = "Toggle Site Manager Sidebar", Group = "View", Shortcut = "Ctrl+B", IconName = "layout-sidebar-left-collapse", Execute = ToggleSiteManager },
            new() { Id = "toggle-drawer", Label = "Toggle Transfers & Activity Log Drawer", Group = "View", Shortcut = "Ctrl+J", IconName = "terminal-2", Execute = ToggleBottomPanel },
            new() { Id = "toggle-hidden", Label = "Toggle Hidden Files (Dotfiles)", Group = "View", IconName = "eye", Execute = ToggleHiddenFiles },
            new() { Id = "refresh", Label = "Refresh Active Directory", Group = "Actions", Shortcut = "F5", IconName = "refresh", Execute = RefreshActivePane },
            new() { Id = "settings", Label = "Open WinFTP Settings & Vault Security", Group = "Application", IconName = "lock", Execute = () => _ = ShowSettingsAsync() },
            new() { Id = "check-update", Label = "Check for App Updates", Group = "Application", IconName = "cloud-download", Execute = () => _ = CheckForUpdatesCommand.ExecuteAsync(null) },
            new() { Id = "about", Label = "About WinFTP", Group = "Application", IconName = "info-circle", Execute = () => _ = ShowAboutAsync() }
        };

        foreach (var site in _allSites)
        {
            var captured = site;
            list.Add(new CommandPaletteItem
            {
                Id = $"site-{site.Id}",
                Label = $"Connect: {site.Name} ({site.ProtocolLabel} • {site.Host})",
                Group = site.Group,
                IconName = site.Protocol == FtpProtocol.Ssh ? "terminal-2" : "server",
                IconColor = site.SafeColor,
                Execute = () => _ = ConnectSelectedSiteAsync(captured)
            });
        }

        return list;
    }

    // --- AUTO-UPDATER & ABOUT ---

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        await CheckUpdatesInternalAsync(notifyIfUpToDate: true);
    }

    private async Task CheckUpdatesInternalAsync(bool notifyIfUpToDate)
    {
        var res = await _updater.CheckForUpdateAsync();
        _latestUpdateResult = res;

        Dispatcher.UIThread.Post(() =>
        {
            if (res.UpdateAvailable)
            {
                IsUpdateAvailable = true;
                IsUpdateBannerVisible = true;
                UpdateBannerText = $"WinFTP {res.LatestVersion} is available (current: {res.CurrentVersion})";
                ShowToast(LogLevel.Info, "Update Available", $"WinFTP {res.LatestVersion} is ready to install.");
            }
            else if (notifyIfUpToDate)
            {
                var level = res.Status == "error" ? LogLevel.Error : LogLevel.Success;
                ShowToast(level, "Application Update", res.Message);
            }
        });
    }

    [RelayCommand]
    private void DismissUpdateBanner() => IsUpdateBannerVisible = false;

    [RelayCommand]
    private async Task ApplyBannerUpdateAsync()
    {
        if (_latestUpdateResult is null)
            return;

        try
        {
            await ApplyUpdateAndRestartAsync(_latestUpdateResult);
        }
        catch (Exception ex)
        {
            ShowToast(LogLevel.Error, "Update Failed", ex.Message);
        }
    }

    public async Task ApplyUpdateAndRestartAsync(UpdateCheckResult res)
    {
        if (string.IsNullOrWhiteSpace(res.AssetUrl))
            throw new InvalidOperationException("No downloadable Windows asset found in release.");

        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
            throw new InvalidOperationException("Cannot resolve current executable path for portable self-update.");

        var progress = new Progress<UpdateProgressReport>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                StatusMessage = $"{p.Message} ({p.Percent}%)";
                UpdateBannerText = $"{p.Message} ({p.Percent}%)";
            });
        });

        var staged = await _updater.DownloadAndPrepareBinaryAsync(
            res.AssetUrl,
            res.AssetName,
            res.ChecksumUrl,
            currentExe,
            progress);

        AppUpdateService.ApplyAndRestart(staged, currentExe);
        await Task.Delay(150);
        Dispatcher.UIThread.Post(() => RequestAppShutdown?.Invoke());
    }

    [RelayCommand]
    private async Task ShowAboutAsync()
    {
        if (OpenAboutDialogAsync is not null)
            await OpenAboutDialogAsync(_portablePaths.DataDirectory, _updater, _latestUpdateResult, ApplyUpdateAndRestartAsync);
    }

    // --- KEEP-ALIVE LOOP ---

    private void StartKeepAliveLoop()
    {
        _keepAliveCts = new CancellationTokenSource();
        var ct = _keepAliveCts.Token;
        _ = Task.Run(async () =>
        {
            var lastPing = new Dictionary<string, DateTime>();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                var interval = _settings.KeepAliveSeconds;
                if (interval <= 0)
                    continue;

                var now = DateTime.UtcNow;
                foreach (var tab in Tabs.ToList())
                {
                    if (!tab.IsConnected || tab.RemoteClient is null)
                        continue;

                    if (lastPing.TryGetValue(tab.Id, out var prev) && (now - prev).TotalSeconds < interval)
                        continue;

                    lastPing[tab.Id] = now;
                    try
                    {
                        await tab.RemoteClient.SendKeepAliveAsync(ct);
                    }
                    catch (Exception ex)
                    {
                        AddLog(LogLevel.Warning, $"Keep-alive failed ({tab.Host}): {ex.Message}");
                    }
                }
            }
        }, ct);
    }

    // --- TOAST NOTIFICATIONS ---

    [RelayCommand]
    private void DismissToast(ToastNotification? toast)
    {
        if (toast is not null)
            Toasts.Remove(toast);
    }

    public void ShowToast(LogLevel level, string title, string message, int durationMs = 4000)
    {
        var toast = new ToastNotification
        {
            Level = level,
            Title = title,
            Message = message
        };

        void Enqueue()
        {
            Toasts.Insert(0, toast);
            while (Toasts.Count > 4)
                Toasts.RemoveAt(Toasts.Count - 1);

            _ = AutoDismissToastAsync(toast, durationMs);
        }

        if (Dispatcher.UIThread.CheckAccess())
            Enqueue();
        else
            Dispatcher.UIThread.Post(Enqueue);
    }

    private async Task AutoDismissToastAsync(ToastNotification toast, int durationMs)
    {
        await Task.Delay(durationMs);
        if (Dispatcher.UIThread.CheckAccess())
            Toasts.Remove(toast);
        else
            Dispatcher.UIThread.Post(() => Toasts.Remove(toast));
    }

    // --- TERMINAL SSH (PORTABLE WINDOW & FULL-TAB SSH) ---

    public event Action<int>? TerminalOutputUpdated;

    [RelayCommand]
    private void OpenNewTerminalWindow()
    {
        if (ActiveTab is not { IsConnected: true } tab || (!tab.IsSftpSession && !tab.IsSshOnlyMode))
        {
            ShowToast(LogLevel.Warning, "SSH / SFTP Required", "Connect to an SSH or SFTP server to open a portable terminal window.");
            return;
        }

        var profile = tab.ToSiteProfile();
        OpenDetachedTerminalWindow?.Invoke(
            profile,
            tab.Password,
            tab.Passphrase,
            tab.RemotePath,
            _knownHosts,
            PromptHostKeyOnUiAsync,
            () => tab.RemotePath);

        AddLog(LogLevel.Info, $"Opened portable SSH terminal window for {profile.Username}@{profile.Host}:{profile.Port}");
    }

    [RelayCommand]
    private Task ConnectTerminalAsync()
        => ActiveTab is null ? Task.CompletedTask : ConnectTerminalForTabAsync(ActiveTab, silentOnFailure: false);

    private async Task ConnectTerminalForTabAsync(TabSession tab, bool silentOnFailure)
    {
        if ((!tab.IsSftpSession && !tab.IsSshOnlyMode) || tab.SshTerminal is null)
        {
            if (!silentOnFailure)
                ShowToast(LogLevel.Warning, "SFTP / SSH Required", "SSH Terminal is only available for SFTP or SSH sessions.");
            return;
        }

        if (tab.IsTerminalConnecting)
            return;

        tab.IsTerminalConnecting = true;
        if (ActiveTab == tab) IsTerminalConnecting = true;

        var profile = tab.ToSiteProfile();
        tab.TerminalBuffer.Clear();
        AppendTerminalOutputToTab(tab, $"[Opening SSH shell on {profile.Username}@{profile.Host}:{profile.Port}...]\r\n");

        try
        {
            await tab.SshTerminal.ConnectAsync(profile, tab.Password, tab.Passphrase, tab.RemotePath);
            tab.IsTerminalConnected = true;
            if (ActiveTab == tab) IsTerminalConnected = true;

            AddLog(LogLevel.Success, $"SSH terminal connected to {profile.Host}:{profile.Port}");
            if (!silentOnFailure)
                ShowToast(LogLevel.Success, "SSH Terminal Ready", $"Interactive shell opened on {profile.Host}.");
        }
        catch (Exception ex)
        {
            tab.IsTerminalConnected = false;
            if (ActiveTab == tab) IsTerminalConnected = false;

            AppendTerminalOutputToTab(tab, $"[SSH shell unavailable: {ex.Message}]\r\n");
            AddLog(LogLevel.Warning, $"SSH terminal unavailable: {ex.Message}");
            if (!silentOnFailure)
                ShowToast(LogLevel.Error, "SSH Terminal Failed", ex.Message);
        }
        finally
        {
            tab.IsTerminalConnecting = false;
            if (ActiveTab == tab) IsTerminalConnecting = false;
        }
    }

    [RelayCommand]
    private async Task DisconnectTerminalAsync()
    {
        if (ActiveTab?.SshTerminal is not { } term)
            return;

        if (!ActiveTab.IsTerminalConnected && !term.IsConnected)
            return;

        await term.DisconnectAsync();
        ActiveTab.IsTerminalConnected = false;
        IsTerminalConnected = false;
        AppendTerminalOutputToTab(ActiveTab, "\r\n[SSH shell closed by user]\r\n");
        AddLog(LogLevel.Info, "SSH terminal session closed.");
    }

    public async Task SendTerminalRawAsync(string rawText)
    {
        if (ActiveTab is not { IsTerminalConnected: true, SshTerminal: { } term } tab || string.IsNullOrEmpty(rawText))
            return;

        try
        {
            await term.SendRawAsync(rawText);
        }
        catch (Exception ex)
        {
            AppendTerminalOutputToTab(tab, $"\r\n[Send error: {ex.Message}]\r\n");
            AddLog(LogLevel.Error, $"Terminal send failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SendTerminalInterruptAsync()
    {
        if (ActiveTab is not { IsTerminalConnected: true, SshTerminal: { } term })
            return;

        try
        {
            await term.SendInterruptAsync();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Failed to send Ctrl+C: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ClearTerminalAsync()
    {
        if (ActiveTab is not null)
        {
            ActiveTab.TerminalBuffer.Clear();
            ActiveTab.TerminalOutput = string.Empty;
            ActiveTab.TerminalCaretIndex = 0;
        }
        TerminalOutput = string.Empty;
        TerminalOutputUpdated?.Invoke(0);

        if (ActiveTab is { IsTerminalConnected: true, SshTerminal: { } term })
            await term.SendRawAsync("\x0C");
    }

    private void AppendTerminalOutputToTab(TabSession tab, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        void Apply()
        {
            tab.TerminalBuffer.Append(text);
            var rendered = tab.TerminalBuffer.GetText();
            var caret = Math.Clamp(tab.TerminalBuffer.GetCaretIndex(), 0, rendered.Length);
            tab.TerminalOutput = rendered;
            tab.TerminalCaretIndex = caret;

            if (ActiveTab == tab)
            {
                TerminalOutput = rendered;
                TerminalOutputUpdated?.Invoke(caret);
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    public void AddLog(LogLevel level, string message)
    {
        var entry = new LogEntry
        {
            Timestamp = DateTime.Now,
            Level = level,
            Message = message
        };

        if (Dispatcher.UIThread.CheckAccess())
            InsertLog(entry);
        else
            Dispatcher.UIThread.Post(() => InsertLog(entry));
    }

    private void InsertLog(LogEntry entry)
    {
        Logs.Insert(0, entry);
        if (Logs.Count > 500)
            Logs.RemoveAt(Logs.Count - 1);
    }
}
