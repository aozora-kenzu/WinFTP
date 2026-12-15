using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;
using WinFTP.Models;

namespace WinFTP.Services;

// Layanan terminal interaktif SSH untuk sesi SFTP dan SSH-only menggunakan SSH.NET ShellStream
public sealed partial class SshTerminalService : IAsyncDisposable
{
    private readonly KnownHostsService? _knownHosts;
    private readonly HostKeyPromptCallback? _hostKeyPrompt;
    private SshClient? _sshClient;
    private ShellStream? _shellStream;
    private CancellationTokenSource? _readCts;
    private Task? _readLoopTask;

    public SshTerminalService(KnownHostsService? knownHosts = null, HostKeyPromptCallback? hostKeyPrompt = null)
    {
        _knownHosts = knownHosts;
        _hostKeyPrompt = hostKeyPrompt;
    }

    public bool IsConnected => _sshClient?.IsConnected == true && _shellStream is not null;

    public event Action<string>? OutputReceived;
    public event Action<string>? RawOutputReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(SiteProfile profile, string password, string passphrase, string? initialDir = null, CancellationToken ct = default)
    {
        await DisconnectAsync();

        var authMethods = SftpTransferClient.BuildSshAuthMethods(profile, password, passphrase);
        var timeoutSec = Math.Clamp(profile.TimeoutSec <= 0 ? 15 : profile.TimeoutSec, 5, 120);

        var connectionInfo = new ConnectionInfo(profile.Host, profile.Port, profile.Username, authMethods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(timeoutSec)
        };

        var sshClient = new SshClient(connectionInfo)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        };
        SftpTransferClient.AttachHostKeyVerification(sshClient, profile.Host, profile.Port, _knownHosts, _hostKeyPrompt);

        try
        {
            await sshClient.ConnectAsync(ct);
            _sshClient = sshClient;
        }
        catch
        {
            sshClient.Dispose();
            throw;
        }

        _shellStream = _sshClient.CreateShellStream("xterm", 120, 36, 800, 600, 8192);
        _readCts = new CancellationTokenSource();
        _readLoopTask = Task.Run(() => ReadLoopAsync(_shellStream, _readCts.Token));

        if (!string.IsNullOrWhiteSpace(initialDir) && initialDir != "/")
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(150);
                if (IsConnected)
                {
                    try { await SyncDirectoryAsync(initialDir); } catch { }
                }
            });
        }
    }

    public async Task SendCommandAsync(string command, CancellationToken ct = default)
    {
        if (!IsConnected || _shellStream is null)
            throw new InvalidOperationException("SSH terminal is not connected.");

        await Task.Run(() =>
        {
            _shellStream.WriteLine(command);
            _shellStream.Flush();
        }, ct);
    }

    // Kirim karakter/escape sequence mentah langsung ke PTY shell (untuk pengetikan langsung & paste)
    public async Task SendRawAsync(string rawText, CancellationToken ct = default)
    {
        if (!IsConnected || _shellStream is null || string.IsNullOrEmpty(rawText))
            return;

        await Task.Run(() =>
        {
            var bytes = Encoding.UTF8.GetBytes(rawText);
            _shellStream.Write(bytes, 0, bytes.Length);
            _shellStream.Flush();
        }, ct);
    }

    public async Task SendInterruptAsync(CancellationToken ct = default)
    {
        if (!IsConnected || _shellStream is null)
            return;

        await Task.Run(() =>
        {
            _shellStream.Write("\x03");
            _shellStream.Flush();
        }, ct);
    }

    public Task SyncDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        var normalized = RemotePathHelper.Normalize(remotePath);
        var cmd = $"cd {EscapePosixSingleQuoted(normalized)}";
        return SendCommandAsync(cmd, ct);
    }

    public async Task DisconnectAsync()
    {
        try
        {
            _readCts?.Cancel();
            if (_readLoopTask is not null)
            {
                await Task.WhenAny(_readLoopTask, Task.Delay(500));
            }
        }
        catch
        {
            // Abaikan galat saat menghentikan loop pembacaan
        }
        finally
        {
            _readCts?.Dispose();
            _readCts = null;
            _readLoopTask = null;
        }

        if (_shellStream is not null)
        {
            try { _shellStream.Dispose(); } catch { }
            _shellStream = null;
        }

        if (_sshClient is not null)
        {
            try
            {
                if (_sshClient.IsConnected)
                    _sshClient.Disconnect();
            }
            catch { }
            finally
            {
                _sshClient.Dispose();
                _sshClient = null;
            }
        }
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());

    private async Task ReadLoopAsync(ShellStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested && _sshClient?.IsConnected == true)
            {
                if (stream.DataAvailable)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                    if (read > 0)
                    {
                        var text = Encoding.UTF8.GetString(buffer, 0, read);
                        RawOutputReceived?.Invoke(text);
                        var cleaned = StripAnsiSequences(text);
                        if (!string.IsNullOrEmpty(cleaned))
                            OutputReceived?.Invoke(cleaned);
                    }
                }
                else
                {
                    await Task.Delay(15, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal saat disconnect
        }
        catch (Exception ex)
        {
            Disconnected?.Invoke(ex.Message);
        }
    }

    // Hapus kode warna/kontrol ANSI & OSC agar teks terminal bersih dibaca di kontrol Avalonia
    public static string StripAnsiSequences(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var withoutOsc = OscRegex().Replace(input, string.Empty);
        var withoutCsi = AnsiRegex().Replace(withoutOsc, string.Empty);
        return withoutCsi.Replace("\r\n", "\n").Replace("\r", string.Empty);
    }

    // Bungkus path remote dengan single-quote POSIX yang aman dari injeksi karakter khusus
    public static string EscapePosixSingleQuoted(string path)
    {
        var escaped = (path ?? "/").Replace("'", "'\"'\"'");
        return $"'{escaped}'";
    }

    [GeneratedRegex(@"\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)", RegexOptions.Compiled)]
    private static partial Regex OscRegex();

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]|\x1B[@-Z\\-_]", RegexOptions.Compiled)]
    private static partial Regex AnsiRegex();
}
