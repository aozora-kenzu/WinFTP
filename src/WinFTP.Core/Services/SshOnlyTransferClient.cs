using Renci.SshNet;
using WinFTP.Models;

namespace WinFTP.Services;

// Klien khusus mode SSH-only (Terminal Interaktif penuh tanpa penjelajah file)
public sealed class SshOnlyTransferClient : IRemoteTransferClient
{
    private readonly KnownHostsService? _knownHosts;
    private readonly HostKeyPromptCallback? _hostKeyPrompt;
    private SshClient? _client;

    public SshOnlyTransferClient(KnownHostsService? knownHosts = null, HostKeyPromptCallback? hostKeyPrompt = null)
    {
        _knownHosts = knownHosts;
        _hostKeyPrompt = hostKeyPrompt;
    }

    public bool IsConnected => _client?.IsConnected == true;
    public bool SupportsFileBrowsing => false;
    public bool SupportsRemoteArchive => false;
    public string ProtocolDisplay => "SSH (Terminal)";

    public async Task ConnectAsync(SiteProfile profile, string password, string passphrase, CancellationToken ct = default)
    {
        await DisconnectAsync(ct);

        var authMethods = SftpTransferClient.BuildSshAuthMethods(profile, password, passphrase);
        var timeoutSec = Math.Clamp(profile.TimeoutSec <= 0 ? 15 : profile.TimeoutSec, 5, 120);
        var info = new ConnectionInfo(profile.Host, profile.Port, profile.Username, authMethods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(timeoutSec)
        };

        var client = new SshClient(info)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        };
        SftpTransferClient.AttachHostKeyVerification(client, profile.Host, profile.Port, _knownHosts, _hostKeyPrompt);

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
        if (_client is not null)
        {
            try
            {
                if (_client.IsConnected)
                    _client.Disconnect();
            }
            catch
            {
                // Abaikan galat saat menutup koneksi
            }
            finally
            {
                _client.Dispose();
                _client = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task SendKeepAliveAsync(CancellationToken ct = default)
        => Task.CompletedTask;

    private static NotSupportedException NotSupported()
        => new("File browsing and transfers are not available in SSH-only terminal mode.");

    public Task<string> GetWorkingDirectoryAsync(CancellationToken ct = default) => Task.FromResult("/");
    public Task<List<FileEntry>> ListDirectoryAsync(string remotePath, bool showHidden, CancellationToken ct = default) => Task.FromException<List<FileEntry>>(NotSupported());
    public Task<FileEntry?> StatAsync(string remotePath, CancellationToken ct = default) => Task.FromException<FileEntry?>(NotSupported());
    public Task UploadFileAsync(string localPath, string remotePath, IProgress<TransferProgressReport>? progress = null, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task DownloadFileAsync(string remotePath, string localPath, long expectedSize, IProgress<TransferProgressReport>? progress = null, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task<byte[]> ReadSmallFileAsync(string remotePath, long maxBytes = 2097152, CancellationToken ct = default) => Task.FromException<byte[]>(NotSupported());
    public Task WriteSmallFileAsync(string remotePath, byte[] data, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task CreateDirectoryAsync(string remotePath, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task DeleteFileAsync(string remotePath, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task DeleteDirectoryAsync(string remotePath, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task RenameAsync(string oldRemotePath, string newRemotePath, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task ChangePermissionsAsync(string remotePath, int chmodDigits, bool recursive = false, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task CompressToZipAsync(string workingDir, IReadOnlyList<string> itemNames, string archiveName, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task ExtractZipAsync(string remoteZipPath, string destinationDir, CancellationToken ct = default) => Task.FromException(NotSupported());
    public Task<IRemoteTransferClient> CloneForTransferAsync(CancellationToken ct = default) => Task.FromException<IRemoteTransferClient>(NotSupported());

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
