using WinFTP.Models;

namespace WinFTP.Services;

// Laporan progres transfer file secara real-time
public readonly record struct TransferProgressReport(
    long TransferredBytes,
    long TotalBytes,
    double ProgressPercent,
    double SpeedBytesPerSec);

// Callback verifikasi host key SSH/SFTP (TOFU)
public delegate Task<HostKeyPromptDecision> HostKeyPromptCallback(HostKeyPromptRequest request);

// Kontrak klien transfer remote bersama untuk FTP, FTPS, SFTP, dan SSH-only
public interface IRemoteTransferClient : IAsyncDisposable
{
    bool IsConnected { get; }
    bool SupportsFileBrowsing { get; }
    bool SupportsRemoteArchive { get; }
    string ProtocolDisplay { get; }

    Task ConnectAsync(SiteProfile profile, string password, string passphrase, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<string> GetWorkingDirectoryAsync(CancellationToken ct = default);
    Task<List<FileEntry>> ListDirectoryAsync(string remotePath, bool showHidden, CancellationToken ct = default);
    Task<FileEntry?> StatAsync(string remotePath, CancellationToken ct = default);

    Task UploadFileAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgressReport>? progress = null,
        CancellationToken ct = default);

    Task DownloadFileAsync(
        string remotePath,
        string localPath,
        long expectedSize,
        IProgress<TransferProgressReport>? progress = null,
        CancellationToken ct = default);

    Task<byte[]> ReadSmallFileAsync(string remotePath, long maxBytes = 2L * 1024 * 1024, CancellationToken ct = default);
    Task WriteSmallFileAsync(string remotePath, byte[] data, CancellationToken ct = default);

    Task CreateDirectoryAsync(string remotePath, CancellationToken ct = default);
    Task DeleteFileAsync(string remotePath, CancellationToken ct = default);
    Task DeleteDirectoryAsync(string remotePath, CancellationToken ct = default);
    Task RenameAsync(string oldRemotePath, string newRemotePath, CancellationToken ct = default);
    Task ChangePermissionsAsync(string remotePath, int chmodDigits, bool recursive = false, CancellationToken ct = default);
    Task CompressToZipAsync(string workingDir, IReadOnlyList<string> itemNames, string archiveName, CancellationToken ct = default);
    Task ExtractZipAsync(string remoteZipPath, string destinationDir, CancellationToken ct = default);
    Task SendKeepAliveAsync(CancellationToken ct = default);
    Task<IRemoteTransferClient> CloneForTransferAsync(CancellationToken ct = default);
}

// Utilitas normalisasi dan manipulasi path UNIX untuk server remote
public static class RemotePathHelper
{
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "/";

        var normalized = path.Replace('\\', '/').Trim();
        while (normalized.Contains("//", StringComparison.Ordinal))
            normalized = normalized.Replace("//", "/", StringComparison.Ordinal);

        if (!normalized.StartsWith('/'))
            normalized = "/" + normalized;

        if (normalized.Length > 1 && normalized.EndsWith('/'))
            normalized = normalized.TrimEnd('/');

        return normalized;
    }

    public static string Combine(string basePath, string name)
    {
        var cleanBase = Normalize(basePath);
        var cleanName = name?.Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(cleanName))
            return cleanBase;

        return cleanBase == "/" ? "/" + cleanName : cleanBase + "/" + cleanName;
    }

    public static bool TryValidateSingleName(string? input, out string name, out string error)
    {
        name = input?.Trim() ?? string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            error = "Name is required.";
            return false;
        }

        if (name is "." or ".." ||
            name.Contains('/') ||
            name.Contains('\\') ||
            name.IndexOf('\0') >= 0 ||
            name.Any(char.IsControl))
        {
            error = "Name must be a single folder or file name without path separators or traversal segments.";
            return false;
        }

        return true;
    }

    public static string GetParent(string path)
    {
        var clean = Normalize(path);
        if (clean == "/")
            return "/";

        var lastSlash = clean.LastIndexOf('/');
        return lastSlash <= 0 ? "/" : clean[..lastSlash];
    }

    public static string GetFileName(string path)
    {
        var clean = Normalize(path);
        if (clean == "/")
            return string.Empty;

        var lastSlash = clean.LastIndexOf('/');
        return lastSlash >= 0 ? clean[(lastSlash + 1)..] : clean;
    }

    public static async Task<string> NextUniqueRemotePathAsync(string originalPath, Func<string, Task<bool>> existsAsync)
    {
        var clean = Normalize(originalPath);
        var parent = GetParent(clean);
        var fileName = GetFileName(clean);
        var ext = Path.GetExtension(fileName);
        var baseName = string.IsNullOrEmpty(ext) ? fileName : fileName[..^ext.Length];

        for (var i = 1; i < 1000; i++)
        {
            var candidate = Combine(parent, $"{baseName} ({i}){ext}");
            if (!await existsAsync(candidate))
                return candidate;
        }

        return clean;
    }

    // Validasi input CHMOD 3 digit oktal (misalnya 755 atau 644)
    public static bool TryParseChmod(string? input, out int chmodDigits)
    {
        chmodDigits = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var trimmed = input.Trim();
        if (trimmed.Length == 4 && trimmed[0] == '0')
            trimmed = trimmed[1..];

        if (trimmed.Length != 3)
            return false;

        foreach (var ch in trimmed)
        {
            if (ch < '0' || ch > '7')
                return false;
        }

        return int.TryParse(trimmed, out chmodDigits);
    }
}
