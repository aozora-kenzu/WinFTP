using System.Diagnostics;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using WinFTP.Models;

namespace WinFTP.Services;

// Implementasi klien SFTP (SSH File Transfer Protocol) menggunakan SSH.NET dengan verifikasi host key TOFU
public sealed class SftpTransferClient : IRemoteTransferClient
{
    private readonly KnownHostsService? _knownHosts;
    private readonly HostKeyPromptCallback? _hostKeyPrompt;
    private SftpClient? _client;
    private SiteProfile? _lastProfile;
    private string _lastPassword = string.Empty;
    private string _lastPassphrase = string.Empty;
    private bool _isClone;

    public SftpTransferClient(KnownHostsService? knownHosts = null, HostKeyPromptCallback? hostKeyPrompt = null)
    {
        _knownHosts = knownHosts;
        _hostKeyPrompt = hostKeyPrompt;
    }

    private SftpTransferClient(SftpClient sharedClient)
    {
        _client = sharedClient;
        _isClone = true;
    }

    public bool IsConnected => _client?.IsConnected == true;
    public bool SupportsFileBrowsing => true;
    public bool SupportsRemoteArchive => true;
    public string ProtocolDisplay => "SFTP (SSH)";

    public async Task ConnectAsync(SiteProfile profile, string password, string passphrase, CancellationToken ct = default)
    {
        await DisconnectAsync(ct);

        _lastProfile = profile.Clone();
        _lastPassword = password;
        _lastPassphrase = passphrase;

        var authMethods = BuildSshAuthMethods(profile, password, passphrase);
        var timeoutSec = Math.Clamp(profile.TimeoutSec <= 0 ? 15 : profile.TimeoutSec, 5, 120);

        var connectionInfo = new ConnectionInfo(profile.Host, profile.Port, profile.Username, authMethods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(timeoutSec)
        };

        var client = new SftpClient(connectionInfo)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        };
        AttachHostKeyVerification(client, profile.Host, profile.Port, _knownHosts, _hostKeyPrompt);

        try
        {
            await client.ConnectAsync(ct);
            _client = client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_isClone)
        {
            // Worker paralel berbagi sesi SFTP ter-multiplex; jangan tutup sesi utama
            _client = null;
            return Task.CompletedTask;
        }

        if (_client is not null)
        {
            try
            {
                if (_client.IsConnected)
                    _client.Disconnect();
            }
            catch
            {
                // Abaikan galat saat memutus koneksi
            }
            finally
            {
                _client.Dispose();
                _client = null;
                _lastProfile = null;
                _lastPassword = string.Empty;
                _lastPassphrase = string.Empty;
            }
        }
        return Task.CompletedTask;
    }

    public Task<string> GetWorkingDirectoryAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() => RemotePathHelper.Normalize(_client!.WorkingDirectory), ct);
    }

    public Task<List<FileEntry>> ListDirectoryAsync(string remotePath, bool showHidden, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);

        return Task.Run(() =>
        {
            var items = _client!.ListDirectory(normalized);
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
                .OrderByDescending(i => i.IsDirectory)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var item in filtered)
            {
                result.Add(new FileEntry
                {
                    Name = item.Name,
                    FullPath = RemotePathHelper.Normalize(item.FullName),
                    IsDirectory = item.IsDirectory,
                    IsSymbolicLink = item.IsSymbolicLink,
                    Size = item.IsDirectory ? 0 : Math.Max(0, item.Length),
                    Modified = item.LastWriteTime,
                    Permissions = FormatSftpPermissions(item),
                    ModeOctal = FormatSftpOctal(item.Attributes),
                    Extension = item.IsDirectory ? string.Empty : Path.GetExtension(item.Name)
                });
            }

            return result;
        }, ct);
    }

    public Task<FileEntry?> StatAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        var normalized = RemotePathHelper.Normalize(remotePath);
        return Task.Run<FileEntry?>(() =>
        {
            try
            {
                if (!_client!.Exists(normalized))
                    return null;

                var attr = _client.GetAttributes(normalized);
                var name = normalized == "/" ? "/" : RemotePathHelper.GetFileName(normalized);
                return new FileEntry
                {
                    Name = name,
                    FullPath = normalized,
                    IsDirectory = attr.IsDirectory,
                    IsSymbolicLink = attr.IsSymbolicLink,
                    Size = attr.IsDirectory ? 0 : Math.Max(0, attr.Size),
                    Modified = attr.LastWriteTime,
                    Permissions = FormatAttributesPermissions(attr),
                    ModeOctal = FormatSftpOctal(attr),
                    Extension = attr.IsDirectory ? string.Empty : Path.GetExtension(name)
                };
            }
            catch
            {
                return null;
            }
        }, ct);
    }

    public async Task UploadFileAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        var totalSize = new FileInfo(localPath).Length;

        await Task.Run(() =>
        {
            EnsureParentDirectoryExists(_client!, target);
            using var fileStream = File.OpenRead(localPath);
            var sw = Stopwatch.StartNew();
            var lastReportMs = 0L;

            _client!.UploadFile(fileStream, target, canOverride: true, uploaded =>
            {
                ct.ThrowIfCancellationRequested();
                var elapsedMs = sw.ElapsedMilliseconds;
                if (elapsedMs - lastReportMs < 80 && (long)uploaded < totalSize)
                    return;

                lastReportMs = elapsedMs;
                var speed = elapsedMs > 0 ? uploaded / (elapsedMs / 1000.0) : 0;
                var pct = totalSize > 0 ? Math.Min(100, uploaded * 100.0 / totalSize) : 100;
                progress?.Report(new TransferProgressReport((long)uploaded, totalSize, pct, speed));
            });

            progress?.Report(new TransferProgressReport(totalSize, totalSize, 100, 0));
        }, ct);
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
        var source = RemotePathHelper.Normalize(remotePath);
        var parentDir = Path.GetDirectoryName(safeLocalPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
            Directory.CreateDirectory(parentDir);

        var tempPath = $"{safeLocalPath}.winftp.part-{Guid.NewGuid():N}";
        try
        {
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var actualExpected = expectedSize > 0 ? expectedSize : _client!.GetAttributes(source).Size;
                using var fileStream = File.Create(tempPath);
                var sw = Stopwatch.StartNew();
                var lastReportMs = 0L;

                _client!.DownloadFile(source, fileStream, downloaded =>
                {
                    ct.ThrowIfCancellationRequested();
                    var elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs < 80 && (long)downloaded < actualExpected)
                        return;

                    lastReportMs = elapsedMs;
                    var speed = elapsedMs > 0 ? downloaded / (elapsedMs / 1000.0) : 0;
                    var pct = actualExpected > 0 ? Math.Min(100, downloaded * 100.0 / actualExpected) : 100;
                    progress?.Report(new TransferProgressReport((long)downloaded, actualExpected, pct, speed));
                });

                var finalSize = fileStream.Length;
                progress?.Report(new TransferProgressReport(finalSize, Math.Max(finalSize, actualExpected), 100, 0));
            }, ct);

            File.Move(tempPath, safeLocalPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public Task<byte[]> ReadSmallFileAsync(string remotePath, long maxBytes = 2L * 1024 * 1024, CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        return Task.Run(() =>
        {
            var attr = _client!.GetAttributes(target);
            if (attr.Size > maxBytes)
                throw new InvalidOperationException($"File size ({FileEntry.FormatBytes(attr.Size)}) exceeds editor limit ({FileEntry.FormatBytes(maxBytes)}).");

            using var ms = new MemoryStream();
            _client.DownloadFile(target, ms);
            return ms.ToArray();
        }, ct);
    }

    public Task WriteSmallFileAsync(string remotePath, byte[] data, CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        return Task.Run(() =>
        {
            EnsureParentDirectoryExists(_client!, target);
            using var ms = new MemoryStream(data, writable: false);
            _client!.UploadFile(ms, target, canOverride: true);
        }, ct);
    }

    public Task CreateDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        return Task.Run(() => EnsureDirectoryExists(_client!, target), ct);
    }

    public Task DeleteFileAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() => _client!.DeleteFile(RemotePathHelper.Normalize(remotePath)), ct);
    }

    public Task DeleteDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        return Task.Run(() => DeleteDirectoryRecursive(_client!, target, ct), ct);
    }

    public Task RenameAsync(string oldRemotePath, string newRemotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() => _client!.RenameFile(
            RemotePathHelper.Normalize(oldRemotePath),
            RemotePathHelper.Normalize(newRemotePath)), ct);
    }

    public Task ChangePermissionsAsync(string remotePath, int chmodDigits, bool recursive = false, CancellationToken ct = default)
    {
        EnsureConnected();
        var target = RemotePathHelper.Normalize(remotePath);
        return Task.Run(() =>
        {
            _client!.ChangePermissions(target, (short)chmodDigits);
            if (!recursive)
                return;

            var attr = _client.GetAttributes(target);
            if (attr.IsDirectory)
                ChmodRecursive(_client, target, (short)chmodDigits, ct);
        }, ct);
    }

    public Task CompressToZipAsync(string workingDir, IReadOnlyList<string> itemNames, string archiveName, CancellationToken ct = default)
    {
        EnsureConnected();
        var commandText = BuildRemoteZipCommand(workingDir, itemNames, archiveName);
        return ExecuteRemoteArchiveCommandAsync(commandText, ct);
    }

    public Task ExtractZipAsync(string remoteZipPath, string destinationDir, CancellationToken ct = default)
    {
        EnsureConnected();
        var commandText = BuildRemoteUnzipCommand(remoteZipPath, destinationDir);
        return ExecuteRemoteArchiveCommandAsync(commandText, ct);
    }

    // Bangun perintah shell POSIX yang aman untuk mengompres item remote ke .zip (zip CLI dengan fallback python3)
    public static string BuildRemoteZipCommand(string workingDir, IReadOnlyList<string> itemNames, string archiveName)
    {
        if (itemNames is null || itemNames.Count == 0)
            throw new ArgumentException("At least one remote item is required to compress.", nameof(itemNames));

        var cleanArchive = (archiveName ?? string.Empty).Trim();
        if (!cleanArchive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            cleanArchive += ".zip";

        if (!RemotePathHelper.TryValidateSingleName(cleanArchive, out var validArchive, out var archiveErr))
            throw new ArgumentException(archiveErr, nameof(archiveName));

        var validatedArgs = new List<string>(itemNames.Count);
        foreach (var rawName in itemNames)
        {
            if (!RemotePathHelper.TryValidateSingleName(rawName, out var validItem, out var itemErr))
                throw new ArgumentException($"Invalid remote item \"{rawName}\": {itemErr}", nameof(itemNames));

            validatedArgs.Add(SshTerminalService.EscapePosixSingleQuoted("./" + validItem));
        }

        var normDir = RemotePathHelper.Normalize(workingDir);
        var escapedDir = SshTerminalService.EscapePosixSingleQuoted(normDir);
        var escapedArchive = SshTerminalService.EscapePosixSingleQuoted("./" + validArchive);
        var escapedItems = string.Join(' ', validatedArgs);

        const string pyZipScript =
            "import os,sys,zipfile;" +
            "out=sys.argv[1];out_real=os.path.realpath(out);" +
            "zf=zipfile.ZipFile(out,\"w\",zipfile.ZIP_DEFLATED)\n" +
            "try:\n" +
            " for t in sys.argv[2:]:\n" +
            "  rel=t[2:] if t.startswith(\"./\") else t\n" +
            "  if os.path.islink(t): continue\n" +
            "  if os.path.isdir(t):\n" +
            "   for r,ds,fs in os.walk(t,followlinks=False):\n" +
            "    ds[:]=[d for d in ds if not os.path.islink(os.path.join(r,d))]\n" +
            "    rr=r[2:] if r.startswith(\"./\") else r\n" +
            "    if not ds and not fs: zf.writestr(rr.rstrip(\"/\")+\"/\",\"\")\n" +
            "    for f in fs:\n" +
            "     fp=os.path.join(r,f)\n" +
            "     if not os.path.islink(fp) and os.path.realpath(fp)!=out_real: zf.write(fp,os.path.join(rr,f))\n" +
            "  elif os.path.isfile(t) and os.path.realpath(t)!=out_real:\n" +
            "   zf.write(t,rel)\n" +
            "finally:\n" +
            " zf.close()\n";

        return $"cd {escapedDir} && if command -v zip >/dev/null 2>&1; then zip -r -y {escapedArchive} {escapedItems}; elif command -v python3 >/dev/null 2>&1; then python3 -c '{pyZipScript}' {escapedArchive} {escapedItems}; else echo \"Neither 'zip' nor 'python3' is installed on the remote server.\" >&2; exit 127; fi";
    }

    // Bangun perintah shell POSIX yang aman untuk mengekstrak .zip remote (unzip CLI dengan fallback python3 + proteksi Zip Slip)
    public static string BuildRemoteUnzipCommand(string remoteZipPath, string destinationDir)
    {
        var normZip = RemotePathHelper.Normalize(remoteZipPath);
        if (normZip == "/")
            throw new ArgumentException("Remote ZIP path cannot be root.", nameof(remoteZipPath));

        var zipFileName = RemotePathHelper.GetFileName(normZip);
        if (!RemotePathHelper.TryValidateSingleName(zipFileName, out _, out var err))
            throw new ArgumentException($"Invalid remote ZIP file name: {err}", nameof(remoteZipPath));

        var normDest = RemotePathHelper.Normalize(destinationDir);
        var escapedZip = SshTerminalService.EscapePosixSingleQuoted(normZip);
        var escapedDest = SshTerminalService.EscapePosixSingleQuoted(normDest);

        const string pyUnzipScript =
            "import os,sys,zipfile;" +
            "zp,dest=sys.argv[1],sys.argv[2];" +
            "os.makedirs(dest,exist_ok=True);base=os.path.realpath(dest)\n" +
            "with zipfile.ZipFile(zp,\"r\") as zf:\n" +
            " for m in zf.infolist():\n" +
            "  if m.filename.startswith(\"/\") or m.filename.startswith(\"\\\\\"): raise RuntimeError(\"Unsafe rooted path: \"+m.filename)\n" +
            "  tgt=os.path.realpath(os.path.join(base,m.filename))\n" +
            "  if tgt!=base and not tgt.startswith(base+os.sep): raise RuntimeError(\"Zip slip blocked: \"+m.filename)\n" +
            " zf.extractall(base)\n";

        return $"mkdir -p -- {escapedDest} && if command -v unzip >/dev/null 2>&1; then unzip -o -d {escapedDest} {escapedZip}; elif command -v python3 >/dev/null 2>&1; then python3 -c '{pyUnzipScript}' {escapedZip} {escapedDest}; else echo \"Neither 'unzip' nor 'python3' is installed on the remote server.\" >&2; exit 127; fi";
    }

    private async Task ExecuteRemoteArchiveCommandAsync(string commandText, CancellationToken ct)
    {
        if (_lastProfile is null)
            throw new InvalidOperationException("SSH session credentials unavailable for remote archive command.");

        var profile = _lastProfile;
        var password = _lastPassword;
        var passphrase = _lastPassphrase;

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var authMethods = BuildSshAuthMethods(profile, password, passphrase);
            var timeoutSec = Math.Clamp(profile.TimeoutSec <= 0 ? 15 : profile.TimeoutSec, 5, 120);
            var info = new ConnectionInfo(profile.Host, profile.Port, profile.Username, authMethods.ToArray())
            {
                Timeout = TimeSpan.FromSeconds(timeoutSec)
            };

            using var ssh = new SshClient(info)
            {
                KeepAliveInterval = TimeSpan.FromSeconds(15)
            };
            AttachHostKeyVerification(ssh, profile.Host, profile.Port, _knownHosts, _hostKeyPrompt);
            ssh.Connect();

            using var cmd = ssh.CreateCommand(commandText);
            cmd.CommandTimeout = TimeSpan.FromMinutes(10);
            using var reg = ct.Register(() =>
            {
                try { cmd.CancelAsync(); } catch { }
            });

            var stdout = cmd.Execute();
            var stderr = cmd.Error;
            if (cmd.ExitStatus != 0)
            {
                var detail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
                if (string.IsNullOrWhiteSpace(detail))
                    detail = $"Remote archive command exited with code {cmd.ExitStatus}.";
                throw new IOException(detail);
            }
        }, ct);
    }

    public Task SendKeepAliveAsync(CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<IRemoteTransferClient> CloneForTransferAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        // SSH.NET SftpClient mendukung stream paralel pada satu koneksi ter-multiplex
        return Task.FromResult<IRemoteTransferClient>(new SftpTransferClient(_client!));
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());

    internal static List<AuthenticationMethod> BuildSshAuthMethods(SiteProfile profile, string password, string passphrase)
    {
        var authMethods = new List<AuthenticationMethod>();
        var resolvedKeyPath = ResolvePrivateKeyPath(profile.PrivateKeyPath);

        if (!string.IsNullOrWhiteSpace(resolvedKeyPath) && File.Exists(resolvedKeyPath))
        {
            var keyFile = string.IsNullOrEmpty(passphrase)
                ? new PrivateKeyFile(resolvedKeyPath)
                : new PrivateKeyFile(resolvedKeyPath, passphrase);
            authMethods.Add(new PrivateKeyAuthenticationMethod(profile.Username, keyFile));
        }

        if (!string.IsNullOrEmpty(password) || authMethods.Count == 0)
        {
            authMethods.Add(new PasswordAuthenticationMethod(profile.Username, password));
            var kbAuth = new KeyboardInteractiveAuthenticationMethod(profile.Username);
            kbAuth.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                    prompt.Response = password;
            };
            authMethods.Add(kbAuth);
        }

        return authMethods;
    }

    internal static void AttachHostKeyVerification(
        BaseClient client,
        string host,
        int port,
        KnownHostsService? knownHosts,
        HostKeyPromptCallback? hostKeyPrompt)
    {
        if (knownHosts is null)
            return;

        client.HostKeyReceived += (_, e) =>
        {
            var hostPort = $"{host}:{port}";
            var check = knownHosts.Check(hostPort, e.HostKeyName, e.HostKey);
            if (check.Status == "known")
            {
                e.CanTrust = true;
                return;
            }

            if (hostKeyPrompt is null)
            {
                e.CanTrust = false;
                return;
            }

            var req = new HostKeyPromptRequest(host, port, e.HostKeyName, check.Fingerprint, check.Status, check.OldFingerprint);
            var decision = hostKeyPrompt(req).GetAwaiter().GetResult();
            e.CanTrust = decision.Trust;
            if (decision.Trust && decision.Remember)
                knownHosts.Trust(hostPort, e.HostKeyName, e.HostKey);
        };
    }

    private static void EnsureParentDirectoryExists(SftpClient client, string remoteFilePath)
    {
        var parent = RemotePathHelper.GetParent(remoteFilePath);
        if (parent != "/")
            EnsureDirectoryExists(client, parent);
    }

    private static void EnsureDirectoryExists(SftpClient client, string remoteDir)
    {
        var normalized = RemotePathHelper.Normalize(remoteDir);
        if (normalized == "/" || client.Exists(normalized))
            return;

        var parent = RemotePathHelper.GetParent(normalized);
        if (parent != "/" && !client.Exists(parent))
            EnsureDirectoryExists(client, parent);

        if (!client.Exists(normalized))
            client.CreateDirectory(normalized);
    }

    private static void ChmodRecursive(SftpClient client, string dirPath, short chmodDigits, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var item in client.ListDirectory(dirPath))
        {
            if (item.Name is "." or "..")
                continue;

            client.ChangePermissions(item.FullName, chmodDigits);
            if (item.IsDirectory && !item.IsSymbolicLink)
                ChmodRecursive(client, item.FullName, chmodDigits, ct);
        }
    }

    private static void DeleteDirectoryRecursive(SftpClient client, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var item in client.ListDirectory(path))
        {
            if (item.Name is "." or "..")
                continue;

            if (item.IsDirectory && !item.IsSymbolicLink)
                DeleteDirectoryRecursive(client, item.FullName, ct);
            else
                client.DeleteFile(item.FullName);
        }
        client.DeleteDirectory(path);
    }

    private static string FormatSftpPermissions(ISftpFile file)
        => file.Attributes is null ? string.Empty : FormatAttributesPermissions(file.Attributes);

    private static string FormatAttributesPermissions(SftpFileAttributes a)
    {
        char typeChar = a.IsDirectory ? 'd' : (a.IsSymbolicLink ? 'l' : '-');
        return string.Create(10, (typeChar, a), static (span, state) =>
        {
            var (t, attr) = state;
            span[0] = t;
            span[1] = attr.OwnerCanRead ? 'r' : '-';
            span[2] = attr.OwnerCanWrite ? 'w' : '-';
            span[3] = attr.OwnerCanExecute ? 'x' : '-';
            span[4] = attr.GroupCanRead ? 'r' : '-';
            span[5] = attr.GroupCanWrite ? 'w' : '-';
            span[6] = attr.GroupCanExecute ? 'x' : '-';
            span[7] = attr.OthersCanRead ? 'r' : '-';
            span[8] = attr.OthersCanWrite ? 'w' : '-';
            span[9] = attr.OthersCanExecute ? 'x' : '-';
        });
    }

    private static string FormatSftpOctal(SftpFileAttributes? a)
    {
        if (a is null) return "0644";
        int owner = (a.OwnerCanRead ? 4 : 0) + (a.OwnerCanWrite ? 2 : 0) + (a.OwnerCanExecute ? 1 : 0);
        int group = (a.GroupCanRead ? 4 : 0) + (a.GroupCanWrite ? 2 : 0) + (a.GroupCanExecute ? 1 : 0);
        int other = (a.OthersCanRead ? 4 : 0) + (a.OthersCanWrite ? 2 : 0) + (a.OthersCanExecute ? 1 : 0);
        return $"0{owner}{group}{other}";
    }

    internal static string ResolvePrivateKeyPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return string.Empty;

        var trimmed = rawPath.Trim();
        if (trimmed.StartsWith("~/", StringComparison.Ordinal) || trimmed.StartsWith("~\\", StringComparison.Ordinal))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, trimmed[2..].Replace('/', Path.DirectorySeparatorChar));
        }

        if (!Path.IsPathRooted(trimmed))
            return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, trimmed));

        return trimmed;
    }

    private void EnsureConnected()
    {
        if (_client is null || !_client.IsConnected)
            throw new InvalidOperationException("Not connected to SFTP server.");
    }
}
