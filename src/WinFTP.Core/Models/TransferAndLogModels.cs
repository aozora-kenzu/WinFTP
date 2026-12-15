using CommunityToolkit.Mvvm.ComponentModel;

namespace WinFTP.Models;

public enum TransferDirection
{
    Upload,
    Download
}

public enum TransferStatus
{
    Queued,
    InProgress,
    Completed,
    Failed,
    Cancelled,
    Skipped
}

public enum ConflictResolutionAction
{
    Overwrite,
    OverwriteNewer,
    Rename,
    Skip
}

public enum FileSortField
{
    Name,
    Size,
    Modified,
    Permissions
}

// Permintaan resolusi konflik file saat upload/download
public sealed record TransferConflictRequest(
    string FileName,
    TransferDirection Direction,
    string LocalPath,
    string RemotePath,
    long SourceSize,
    DateTime SourceModified,
    long DestSize,
    DateTime DestModified);

public sealed record TransferConflictDecision(
    ConflictResolutionAction Action,
    bool ApplyToAll);

// Permintaan verifikasi host key SSH/SFTP (TOFU)
public sealed record HostKeyPromptRequest(
    string Host,
    int Port,
    string KeyType,
    string Fingerprint,
    string Status, // "unknown" atau "mismatch"
    string OldFingerprint);

public sealed record HostKeyPromptDecision(
    bool Trust,
    bool Remember);

// Entri known_hosts.json untuk verifikasi SHA-256 TOFU
public sealed class KnownHostEntry
{
    public string HostPort { get; set; } = string.Empty;
    public string KeyType { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string PublicKeyBase64 { get; set; } = string.Empty;
    public string AddedAt { get; set; } = string.Empty;
}

// Item antrean transfer file yang terikat ke UI secara reaktif
public partial class TransferItem : ObservableObject
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string BatchId { get; init; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; init; } = string.Empty;
    public TransferDirection Direction { get; init; }
    public string FileName { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public string DownloadRootPath { get; init; } = string.Empty;
    public string RemotePath { get; set; } = string.Empty;
    public long TotalBytes { get; set; }

    [ObservableProperty]
    private long _transferredBytes;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private double _speedBytesPerSec;

    [ObservableProperty]
    private int _etaSeconds;

    [ObservableProperty]
    private TransferStatus _status = TransferStatus.Queued;

    [ObservableProperty]
    private string _message = "Queued";

    public string DirectionLabel => Direction == TransferDirection.Upload ? "UP" : "DOWN";
    public string DirectionIcon => Direction == TransferDirection.Upload ? "upload" : "download";
    public string DirectionColor => Direction == TransferDirection.Upload ? "#58a6ff" : "#3fb950";

    public string StatusColor => Status switch
    {
        TransferStatus.Completed => "#3fb950",
        TransferStatus.InProgress => "#58a6ff",
        TransferStatus.Failed => "#f85149",
        TransferStatus.Cancelled => "#d29922",
        TransferStatus.Skipped => "#8b949e",
        _ => "#8b949e"
    };

    public string SizeSummary => TotalBytes > 0
        ? $"{FileEntry.FormatBytes(TransferredBytes)} / {FileEntry.FormatBytes(TotalBytes)}"
        : FileEntry.FormatBytes(TransferredBytes);

    public string SpeedDisplay => Status == TransferStatus.InProgress && SpeedBytesPerSec > 0
        ? $"{FileEntry.FormatBytes((long)SpeedBytesPerSec)}/s"
        : string.Empty;

    public string EtaDisplay => Status == TransferStatus.InProgress && EtaSeconds > 0
        ? FormatEta(EtaSeconds)
        : string.Empty;

    public bool CanCancel => Status is TransferStatus.Queued or TransferStatus.InProgress;
    public bool CanRetry => Status is TransferStatus.Failed or TransferStatus.Cancelled or TransferStatus.Skipped;

    public void RefreshPathDisplay()
    {
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(LocalPath));
        OnPropertyChanged(nameof(RemotePath));
    }

    partial void OnTransferredBytesChanged(long value) => OnPropertyChanged(nameof(SizeSummary));
    partial void OnSpeedBytesPerSecChanged(double value) => OnPropertyChanged(nameof(SpeedDisplay));
    partial void OnEtaSecondsChanged(int value) => OnPropertyChanged(nameof(EtaDisplay));
    partial void OnStatusChanged(TransferStatus value)
    {
        OnPropertyChanged(nameof(StatusColor));
        OnPropertyChanged(nameof(SpeedDisplay));
        OnPropertyChanged(nameof(EtaDisplay));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanRetry));
    }

    public static string FormatEta(int seconds)
    {
        if (seconds <= 0) return string.Empty;
        if (seconds < 60) return $"{seconds}s";
        var mins = seconds / 60;
        var secs = seconds % 60;
        if (mins < 60) return $"{mins}m {secs}s";
        return $"{mins / 60}h {mins % 60}m";
    }
}

public enum LogLevel
{
    Info,
    Success,
    Warning,
    Error,
    Command
}

// Entri log aktivitas koneksi dan transfer
public sealed class LogEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Message { get; init; } = string.Empty;

    public string TimeText => Timestamp.ToString("HH:mm:ss");
    public string LevelTag => Level switch
    {
        LogLevel.Success => "OK",
        LogLevel.Warning => "WARN",
        LogLevel.Error => "ERR",
        LogLevel.Command => "CMD",
        _ => "INFO"
    };

    public string LevelColor => Level switch
    {
        LogLevel.Success => "#3fb950",
        LogLevel.Warning => "#d29922",
        LogLevel.Error => "#f85149",
        LogLevel.Command => "#bc8cff",
        _ => "#58a6ff"
    };
}

// Notifikasi toast in-app bergaya GitHub Dark (tanpa dialog bawaan OS)
public sealed class ToastNotification
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;

    public string AccentColor => Level switch
    {
        LogLevel.Success => "#3fb950",
        LogLevel.Warning => "#d29922",
        LogLevel.Error => "#f85149",
        _ => "#58a6ff"
    };

    public string IconName => Level switch
    {
        LogLevel.Success => "check",
        LogLevel.Warning => "alert-triangle",
        LogLevel.Error => "x",
        _ => "info-circle"
    };
}

// Pengaturan aplikasi portable (disimpan ke ./data/settings.json)
public sealed class AppSettings
{
    public string LastLocalPath { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public bool ShowHiddenFiles { get; set; } = true;
    public bool ShowSiteManager { get; set; } = true;
    public bool ShowBottomPanel { get; set; } = true;
    public string DefaultLayout { get; set; } = "dual"; // "dual" | "remote"
    public int MaxConcurrentTransfers { get; set; } = 3; // 1..8
    public string DefaultConflictAction { get; set; } = "ask"; // "ask" | "overwrite" | "overwrite_newer" | "skip"
    public int KeepAliveSeconds { get; set; } = 30; // 0..300
    public int EditorTabSize { get; set; } = 2; // 2..8
    public bool EditorWordWrap { get; set; } = true;
    public bool ConfirmDelete { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public double WindowWidth { get; set; } = 1360;
    public double WindowHeight { get; set; } = 840;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public bool IsMaximized { get; set; }

    public AppSettings Clone() => new()
    {
        LastLocalPath = LastLocalPath,
        ShowHiddenFiles = ShowHiddenFiles,
        ShowSiteManager = ShowSiteManager,
        ShowBottomPanel = ShowBottomPanel,
        DefaultLayout = DefaultLayout,
        MaxConcurrentTransfers = MaxConcurrentTransfers,
        DefaultConflictAction = DefaultConflictAction,
        KeepAliveSeconds = KeepAliveSeconds,
        EditorTabSize = EditorTabSize,
        EditorWordWrap = EditorWordWrap,
        ConfirmDelete = ConfirmDelete,
        AutoCheckUpdates = AutoCheckUpdates,
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        WindowX = WindowX,
        WindowY = WindowY,
        IsMaximized = IsMaximized
    };

    public void Sanitize()
    {
        if (DefaultLayout is not ("dual" or "remote"))
            DefaultLayout = "dual";
        MaxConcurrentTransfers = Math.Clamp(MaxConcurrentTransfers, 1, 8);
        if (DefaultConflictAction is not ("ask" or "overwrite" or "overwrite_newer" or "skip"))
            DefaultConflictAction = "ask";
        KeepAliveSeconds = Math.Clamp(KeepAliveSeconds, 0, 300);
        EditorTabSize = Math.Clamp(EditorTabSize, 2, 8);
        if (WindowWidth < 900) WindowWidth = 1360;
        if (WindowHeight < 600) WindowHeight = 840;
    }
}
