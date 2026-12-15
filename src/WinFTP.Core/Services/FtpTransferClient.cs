using System.Net;
using System.Security.Authentication;
using FluentFTP;
using WinFTP.Models;

namespace WinFTP.Services;

// Implementasi klien FTP dan FTPS (Explicit / Implicit) menggunakan FluentFTP
public sealed class FtpTransferClient : IRemoteTransferClient
{
    private AsyncFtpClient? _client;
    private FtpProtocol _protocol = FtpProtocol.Ftp;
    private SiteProfile? _lastProfile;
    private string _lastPassword = string.Empty;
    private string _lastPassphrase = string.Empty;

    public bool IsConnected => _client?.IsConnected == true;
    public bool SupportsFileBrowsing => true;
    public bool SupportsRemoteArchive => false;
    public string ProtocolDisplay => _protocol switch
    {
        FtpProtocol.FtpsExplicit => "FTPS (Explicit TLS)",
        FtpProtocol.FtpsImplicit => "FTPS (Implicit TLS)",
        _ => "FTP"
    };

    public async Task ConnectAsync(SiteProfile profile, string password, string passphrase, CancellationToken ct = default)
    {
        await DisconnectAsync(ct);

        _protocol = profile.Protocol;
        _lastProfile = profile.Clone();
        _lastPassword = password;
        _lastPassphrase = passphrase;

        var credentials = string.IsNullOrWhiteSpace(profile.Username)
            ? new NetworkCredential("anonymous", "winftp@botsec.dev")
            : new NetworkCredential(profile.Username, password);

        var timeoutMs = Math.Clamp(profile.TimeoutSec <= 0 ? 15 : profile.TimeoutSec, 5, 120) * 1000;
        var config = new FtpConfig
        {
            EncryptionMode = profile.Protocol switch
            {
                FtpProtocol.FtpsExplicit => FtpEncryptionMode.Explicit,
                FtpProtocol.FtpsImplicit => FtpEncryptionMode.Implicit,
                _ => FtpEncryptionMode.None
            },
            SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            DataConnectionType = profile.PassiveMode
                ? FtpDataConnectionType.AutoPassive
                : FtpDataConnectionType.AutoActive,
            ValidateAnyCertificate = profile.AcceptAnyCertificate,
            ConnectTimeout = timeoutMs,
            ReadTimeout = Math.Max(30000, timeoutMs),
            DataConnectionConnectTimeout = timeoutMs,
            DataConnectionReadTimeout = Math.Max(30000, timeoutMs)
        };

        _client = new AsyncFtpClient(profile.Host, credentials, profile.Port, config);
        await _client.Connect(ct);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_client is not null)
        {
            try
            {
                if (_client.IsConnected)
                    await _client.Disconnect(ct);
            }
            catch
            {
                // Abaikan galat saat menutup sesi yang sudah terputus
            }
            finally
            {
                await _client.DisposeAsync();
                _client = null;
            }
        }
    }

    public async Task<string> GetWorkingDirectoryAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        var wd = await _client!.GetWorkingDirectory(ct);
        return RemotePathHelper.Normalize(wd);
    }

    public async Task<List<FileEntry>> ListDirectoryAsync(string remotePath, bool showHidden, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        var items = await _client!.GetListing(normalized, FtpListOption.AllFiles, ct);
        var result = new List<FileEntry>();

        if (normalized != "/")
        {
            result.Add(new FileEntry
            {
                Name = "..",
                FullPath = RemotePathHelper.GetParent(normalized),
                IsDirectory = true,
                IsParentEntry = true
            });
        }

        var filtered = items
            .Where(i => i.Name is not "." and not "..")
            .Where(i => showHidden || !i.Name.StartsWith('.'))
            .OrderByDescending(i => i.Type == FtpObjectType.Directory)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var item in filtered)
        {
            var isDir = item.Type == FtpObjectType.Directory;
            var fullPath = string.IsNullOrWhiteSpace(item.FullName)
                ? RemotePathHelper.Combine(normalized, item.Name)
                : RemotePathHelper.Normalize(item.FullName);

            var modeOctal = item.Chmod > 0
                ? $"0{item.Chmod:D3}"
                : (isDir ? "0755" : "0644");

            result.Add(new FileEntry
            {
                Name = item.Name,
                FullPath = fullPath,
                IsDirectory = isDir,
                IsSymbolicLink = item.Type == FtpObjectType.Link,
                Size = isDir ? 0 : Math.Max(0, item.Size),
                Modified = item.Modified,
                Permissions = !string.IsNullOrWhiteSpace(item.RawPermissions)
                    ? item.RawPermissions
                    : (item.Chmod > 0 ? item.Chmod.ToString("D3") : (isDir ? "drwxr-xr-x" : "-rw-r--r--")),
                ModeOctal = modeOctal,
                Extension = isDir ? string.Empty : Path.GetExtension(item.Name)
            });
        }

        return result;
    }

    public async Task<FileEntry?> StatAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        if (normalized == "/")
        {
            return new FileEntry
            {
                Name = "/",
                FullPath = "/",
                IsDirectory = true,
                Permissions = "drwxr-xr-x",
                ModeOctal = "0755"
            };
        }

        try
        {
            var item = await _client!.GetObjectInfo(normalized, dateModified: true, token: ct);
            if (item is not null)
            {
                var isDir = item.Type == FtpObjectType.Directory;
                return new FileEntry
                {
                    Name = RemotePathHelper.GetFileName(normalized),
                    FullPath = normalized,
                    IsDirectory = isDir,
                    IsSymbolicLink = item.Type == FtpObjectType.Link,
                    Size = isDir ? 0 : Math.Max(0, item.Size),
                    Modified = item.Modified,
                    Permissions = !string.IsNullOrWhiteSpace(item.RawPermissions)
                        ? item.RawPermissions
                        : (isDir ? "drwxr-xr-x" : "-rw-r--r--"),
                    ModeOctal = item.Chmod > 0 ? $"0{item.Chmod:D3}" : (isDir ? "0755" : "0644"),
                    Extension = isDir ? string.Empty : Path.GetExtension(normalized)
                };
            }
        }
        catch
        {
            // Fallback ke listing folder induk
        }

        var parent = RemotePathHelper.GetParent(normalized);
        var targetName = RemotePathHelper.GetFileName(normalized);
        var entries = await ListDirectoryAsync(parent, showHidden: true, ct);
        return entries.FirstOrDefault(e => !e.IsParentEntry && string.Equals(e.Name, targetName, StringComparison.Ordinal));
    }

    public async Task UploadFileAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        EnsureConnected();
        var totalSize = new FileInfo(localPath).Length;
        var ftpProgress = progress is null
            ? null
            : new Progress<FtpProgress>(p =>
            {
                var pct = p.Progress < 0
                    ? (totalSize > 0 ? Math.Min(100, p.TransferredBytes * 100.0 / totalSize) : 0)
                    : Math.Clamp(p.Progress, 0, 100);
                progress.Report(new TransferProgressReport(p.TransferredBytes, totalSize, pct, p.TransferSpeed));
            });

        var status = await _client!.UploadFile(
            localPath,
            RemotePathHelper.Normalize(remotePath),
            FtpRemoteExists.Overwrite,
            createRemoteDir: true,
            verifyOptions: FtpVerify.None,
            progress: ftpProgress,
            token: ct);

        if (status == FtpStatus.Failed)
            throw new IOException($"FTP upload failed for {Path.GetFileName(localPath)}.");

        progress?.Report(new TransferProgressReport(totalSize, totalSize, 100, 0));
    }

    public async Task DownloadFileAsync(
        string remotePath,
        string localPath,
        long expectedSize,
        IProgress<TransferProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        EnsureConnected();
        var safeLocalPath = LocalFileService.ValidateDownloadTargetPath(localPath);
        var parentDir = Path.GetDirectoryName(safeLocalPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
            Directory.CreateDirectory(parentDir);

        var tempPath = $"{safeLocalPath}.winftp.part-{Guid.NewGuid():N}";
        try
        {
            var ftpProgress = progress is null
                ? null
                : new Progress<FtpProgress>(p =>
                {
                    var pct = p.Progress < 0
                        ? (expectedSize > 0 ? Math.Min(100, p.TransferredBytes * 100.0 / expectedSize) : 0)
                        : Math.Clamp(p.Progress, 0, 100);
                    progress.Report(new TransferProgressReport(p.TransferredBytes, expectedSize, pct, p.TransferSpeed));
                });

            var status = await _client!.DownloadFile(
                tempPath,
                RemotePathHelper.Normalize(remotePath),
                FtpLocalExists.Overwrite,
                verifyOptions: FtpVerify.None,
                progress: ftpProgress,
                token: ct);

            if (status == FtpStatus.Failed)
                throw new IOException($"FTP download failed for {RemotePathHelper.GetFileName(remotePath)}.");

            var finalSize = File.Exists(tempPath) ? new FileInfo(tempPath).Length : expectedSize;
            File.Move(tempPath, safeLocalPath, overwrite: true);
            progress?.Report(new TransferProgressReport(finalSize, Math.Max(finalSize, expectedSize), 100, 0));
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public async Task<byte[]> ReadSmallFileAsync(string remotePath, long maxBytes = 2L * 1024 * 1024, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        var info = await StatAsync(normalized, ct);
        if (info is not null && info.Size > maxBytes)
            throw new InvalidOperationException($"File size ({FileEntry.FormatBytes(info.Size)}) exceeds editor limit ({FileEntry.FormatBytes(maxBytes)}).");

        using var ms = new MemoryStream();
        var ok = await _client!.DownloadStream(ms, normalized, token: ct);
        if (!ok)
            throw new IOException($"Failed to read remote file {normalized}.");
        if (ms.Length > maxBytes)
            throw new InvalidOperationException($"File size exceeds editor limit ({FileEntry.FormatBytes(maxBytes)}).");
        return ms.ToArray();
    }

    public async Task WriteSmallFileAsync(string remotePath, byte[] data, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        using var ms = new MemoryStream(data, writable: false);
        var status = await _client!.UploadStream(ms, normalized, FtpRemoteExists.Overwrite, createRemoteDir: true, token: ct);
        if (status == FtpStatus.Failed)
            throw new IOException($"Failed to write remote file {normalized}.");
    }

    public async Task CreateDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        await _client!.CreateDirectory(RemotePathHelper.Normalize(remotePath), force: true, token: ct);
    }

    public async Task DeleteFileAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        await _client!.DeleteFile(RemotePathHelper.Normalize(remotePath), ct);
    }

    public async Task DeleteDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        await _client!.DeleteDirectory(RemotePathHelper.Normalize(remotePath), ct);
    }

    public async Task RenameAsync(string oldRemotePath, string newRemotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        await _client!.Rename(RemotePathHelper.Normalize(oldRemotePath), RemotePathHelper.Normalize(newRemotePath), ct);
    }

    public async Task ChangePermissionsAsync(string remotePath, int chmodDigits, bool recursive = false, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        await _client!.Chmod(normalized, chmodDigits, ct);
        if (recursive)
        {
            var entries = await ListDirectoryAsync(normalized, showHidden: true, ct);
            foreach (var child in entries.Where(e => !e.IsParentEntry))
            {
                await ChangePermissionsAsync(child.FullPath, chmodDigits, child.IsDirectory, ct);
            }
        }
    }

    public Task CompressToZipAsync(string workingDir, IReadOnlyList<string> itemNames, string archiveName, CancellationToken ct = default)
        => Task.FromException(new NotSupportedException("Server-side ZIP compression requires an SFTP (SSH) session."));

    public Task ExtractZipAsync(string remoteZipPath, string destinationDir, CancellationToken ct = default)
        => Task.FromException(new NotSupportedException("Server-side ZIP extraction requires an SFTP (SSH) session."));

    public async Task SendKeepAliveAsync(CancellationToken ct = default)
    {
        if (!IsConnected)
            return;
        await _client!.Execute("NOOP", ct);
    }

    public async Task<IRemoteTransferClient> CloneForTransferAsync(CancellationToken ct = default)
    {
        if (_lastProfile is null)
            throw new InvalidOperationException("FTP connection profile unavailable for parallel worker.");

        var clone = new FtpTransferClient();
        await clone.ConnectAsync(_lastProfile, _lastPassword, _lastPassphrase, ct);
        return clone;
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());

    private void EnsureConnected()
    {
        if (_client is null || !_client.IsConnected)
            throw new InvalidOperationException("Not connected to FTP/FTPS server.");
    }
}
