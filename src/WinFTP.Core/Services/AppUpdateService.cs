using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFTP.Services;

public sealed class UpdateCheckResult
{
    public string CurrentVersion { get; set; } = "v1.0.0";
    public string LatestVersion { get; set; } = "v1.0.0";
    public bool UpdateAvailable { get; set; }
    public string ReleaseUrl { get; set; } = "https://github.com/aozora-kenzu/WinFTP/releases";
    public string ReleaseNotes { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string AssetUrl { get; set; } = string.Empty;
    public long AssetSize { get; set; }
    public string ChecksumUrl { get; set; } = string.Empty;
    public string PublishedAt { get; set; } = string.Empty;
    public string CheckedAt { get; set; } = string.Empty;
    public string Status { get; set; } = "idle"; // "up_to_date", "update_available", "no_release", "error"
    public string Message { get; set; } = string.Empty;
}

public sealed record UpdateProgressReport(
    string Stage, // "downloading", "extracting", "verifying", "restarting", "error"
    int Percent,
    long DownloadedBytes,
    long TotalBytes,
    string Message);

internal sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")] public string TagName { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("html_url")] public string HtmlUrl { get; set; } = string.Empty;
    [JsonPropertyName("body")] public string Body { get; set; } = string.Empty;
    [JsonPropertyName("published_at")] public string PublishedAt { get; set; } = string.Empty;
    [JsonPropertyName("assets")] public List<GitHubAssetDto> Assets { get; set; } = [];
}

internal sealed class GitHubAssetDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
}

// Layanan cek pembaruan otomatis & in-place portable self-update via GitHub Releases
public sealed class AppUpdateService
{
    public const string OwnerRepo = "aozora-kenzu/WinFTP";
    public const string RepoUrl = "https://github.com/aozora-kenzu/WinFTP";

    private readonly HttpClient _http;
    private readonly string _apiBaseUrl;
    private readonly long _minExeBytes;

    public string CurrentVersion { get; }

    public AppUpdateService(HttpClient? httpClient = null, string? apiBaseUrl = null, string? overrideVersion = null, long minExeBytes = 100 * 1024)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _apiBaseUrl = (apiBaseUrl ?? "https://api.github.com").TrimEnd('/');
        _minExeBytes = minExeBytes;
        CurrentVersion = FormatVersionTag(overrideVersion ?? ResolveAssemblyVersion());
    }

    private static string ResolveAssemblyVersion()
    {
        var ver = (Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()).GetName().Version;
        return ver is null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static string FormatVersionTag(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "v1.0.0";
        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? "v" + trimmed[1..]
            : "v" + trimmed;
    }

    // Bandingkan SemVer: 1 jika a > b, -1 jika a < b, 0 jika sama
    public static int CompareSemver(string a, string b)
    {
        var (pa, preA) = ParseSemver(a);
        var (pb, preB) = ParseSemver(b);
        for (var i = 0; i < 3; i++)
        {
            if (pa[i] > pb[i]) return 1;
            if (pa[i] < pb[i]) return -1;
        }
        if (string.IsNullOrEmpty(preA) && !string.IsNullOrEmpty(preB)) return 1;
        if (!string.IsNullOrEmpty(preA) && string.IsNullOrEmpty(preB)) return -1;
        return string.Compare(preA, preB, StringComparison.Ordinal);
    }

    private static (int[] Parts, string Pre) ParseSemver(string raw)
    {
        var clean = (raw ?? string.Empty).Trim().TrimStart('v', 'V');
        var plus = clean.IndexOf('+');
        if (plus >= 0) clean = clean[..plus];

        var pre = string.Empty;
        var dash = clean.IndexOf('-');
        if (dash >= 0)
        {
            pre = clean[(dash + 1)..];
            clean = clean[..dash];
        }

        var parts = new int[3];
        var segs = clean.Split('.');
        for (var i = 0; i < 3 && i < segs.Length; i++)
            _ = int.TryParse(segs[i], out parts[i]);
        return (parts, pre);
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var result = new UpdateCheckResult
        {
            CurrentVersion = CurrentVersion,
            LatestVersion = CurrentVersion,
            ReleaseUrl = RepoUrl + "/releases",
            CheckedAt = DateTime.Now.ToString("HH:mm:ss")
        };

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
            var linkedCt = timeoutCts.Token;

            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_apiBaseUrl}/repos/{OwnerRepo}/releases/latest");
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("WinFTP", CurrentVersion.TrimStart('v')));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await _http.SendAsync(req, linkedCt);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                result.Status = "no_release";
                result.Message = $"WinFTP {CurrentVersion} is up to date (no GitHub releases published yet)";
                return result;
            }

            if (!resp.IsSuccessStatusCode)
            {
                result.Status = "error";
                result.Message = $"GitHub API returned HTTP {(int)resp.StatusCode}";
                return result;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(linkedCt);
            var release = await JsonSerializer.DeserializeAsync<GitHubReleaseDto>(stream, cancellationToken: linkedCt);
            if (release is null)
            {
                result.Status = "error";
                result.Message = "Invalid GitHub release payload.";
                return result;
            }

            var latestTag = FormatVersionTag(release.TagName);
            result.LatestVersion = latestTag;
            result.ReleaseUrl = string.IsNullOrWhiteSpace(release.HtmlUrl) ? result.ReleaseUrl : release.HtmlUrl;
            result.ReleaseNotes = release.Body ?? string.Empty;
            result.PublishedAt = release.PublishedAt ?? string.Empty;

            if (CompareSemver(latestTag, CurrentVersion) > 0)
            {
                result.UpdateAvailable = true;
                result.Status = "update_available";
                var (asset, checksumUrl) = SelectWindowsAsset(release.Assets);
                if (asset is not null)
                {
                    result.AssetName = asset.Name;
                    result.AssetUrl = asset.BrowserDownloadUrl;
                    result.AssetSize = asset.Size;
                    result.ChecksumUrl = checksumUrl ?? string.Empty;
                }
                result.Message = $"New version {latestTag} is available!";
            }
            else
            {
                result.UpdateAvailable = false;
                result.Status = "up_to_date";
                result.Message = $"WinFTP {CurrentVersion} is up to date";
            }

            return result;
        }
        catch (Exception ex)
        {
            result.Status = "error";
            result.Message = $"Unable to check updates: {ex.Message}";
            return result;
        }
    }

    internal static (GitHubAssetDto? Asset, string? ChecksumUrl) SelectWindowsAsset(List<GitHubAssetDto>? assets)
    {
        if (assets is null || assets.Count == 0)
            return (null, null);

        GitHubAssetDto? bestExe = null;
        GitHubAssetDto? bestZip = null;

        foreach (var a in assets)
        {
            var lower = (a.Name ?? string.Empty).ToLowerInvariant();
            if (lower.EndsWith(".exe", StringComparison.Ordinal) &&
                !lower.Contains("installer", StringComparison.Ordinal) &&
                !lower.Contains("setup", StringComparison.Ordinal))
            {
                if (bestExe is null || lower.Contains("winftp", StringComparison.Ordinal) || lower.Contains("x64", StringComparison.Ordinal) || lower.Contains("amd64", StringComparison.Ordinal))
                    bestExe = a;
            }
            else if (lower.EndsWith(".exe", StringComparison.Ordinal) && bestExe is null)
            {
                bestExe = a;
            }
            else if (lower.EndsWith(".zip", StringComparison.Ordinal))
            {
                if (bestZip is null || lower.Contains("win", StringComparison.Ordinal) || lower.Contains("x64", StringComparison.Ordinal) || lower.Contains("amd64", StringComparison.Ordinal))
                    bestZip = a;
            }
        }

        var chosen = bestExe ?? bestZip;
        if (chosen is null)
            return (null, null);

        var shaAsset = assets.FirstOrDefault(a =>
            string.Equals(a.Name, chosen.Name + ".sha256", StringComparison.OrdinalIgnoreCase));

        return (chosen, shaAsset?.BrowserDownloadUrl);
    }

    public async Task<string> DownloadAndPrepareBinaryAsync(
        string assetUrl,
        string assetName,
        string? checksumUrl,
        string targetExePath,
        IProgress<UpdateProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(assetUrl))
            throw new ArgumentException("Release download URL is empty.", nameof(assetUrl));

        // Wajibkan checksum SHA-256 (fail-closed) sebelum menerapkan update
        if (string.IsNullOrWhiteSpace(checksumUrl))
            throw new InvalidOperationException("Release is missing a required SHA-256 checksum (.sha256). Automatic update aborted.");

        var stagedPath = targetExePath + ".new";
        var isZip = assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                    assetUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var downloadPath = isZip ? targetExePath + ".download.zip" : stagedPath;

        try
        {
            progress?.Report(new UpdateProgressReport("verifying", 0, 0, 0, "Fetching SHA-256 checksum..."));
            var expectedHash = await FetchExpectedSha256Async(_http, checksumUrl, ct);

            progress?.Report(new UpdateProgressReport("downloading", 0, 0, 0, "Downloading update..."));

            using var req = new HttpRequestMessage(HttpMethod.Get, assetUrl);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("WinFTP", CurrentVersion.TrimStart('v')));

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? 0;
            long downloaded = 0;

            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = File.Create(downloadPath))
            {
                var buf = new byte[64 * 1024];
                var lastReport = DateTime.UtcNow;
                int read;
                while ((read = await remoteStream.ReadAsync(buf, ct)) > 0)
                {
                    await fileStream.WriteAsync(buf.AsMemory(0, read), ct);
                    downloaded += read;

                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 100)
                    {
                        lastReport = DateTime.UtcNow;
                        var pct = total > 0 ? Math.Clamp((int)(downloaded * 100 / total), 0, 100) : 0;
                        progress?.Report(new UpdateProgressReport("downloading", pct, downloaded, total, "Downloading update..."));
                    }
                }
            }

            // Verifikasi SHA-256 wajib cocok terhadap file unduhan
            progress?.Report(new UpdateProgressReport("verifying", 100, downloaded, total, "Verifying SHA-256 checksum..."));
            var actualHash = ComputeFileSha256(downloadPath);
            if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"SHA-256 mismatch (expected {expectedHash[..12]}..., got {actualHash[..12]}...).");
            }

            if (isZip)
            {
                progress?.Report(new UpdateProgressReport("extracting", 100, downloaded, total, "Extracting WinFTP executable..."));
                try
                {
                    ExtractExeFromZip(downloadPath, stagedPath);
                }
                finally
                {
                    SafeDelete(downloadPath);
                }
            }

            progress?.Report(new UpdateProgressReport("verifying", 100, downloaded, total, "Verifying Windows PE executable..."));
            VerifyPeExecutable(stagedPath, _minExeBytes);

            return stagedPath;
        }
        catch
        {
            SafeDelete(downloadPath);
            SafeDelete(stagedPath);
            throw;
        }
    }

    public static void VerifyPeExecutable(string exePath, long minBytes)
    {
        var fi = new FileInfo(exePath);
        if (!fi.Exists || fi.Length < minBytes)
            throw new InvalidOperationException($"Downloaded executable is invalid or too small ({fi.Length} bytes).");

        Span<byte> header = stackalloc byte[2];
        using var fs = File.OpenRead(exePath);
        if (fs.Read(header) != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
            throw new InvalidOperationException("Downloaded file is not a valid Windows PE executable.");
    }

    private static void ExtractExeFromZip(string zipPath, string outExePath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        ZipArchiveEntry? chosen = null;
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            if (entry.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (entry.Name.Contains("winftp", StringComparison.OrdinalIgnoreCase))
                {
                    chosen = entry;
                    break;
                }
                chosen ??= entry;
            }
        }

        if (chosen is null)
            throw new InvalidOperationException("No .exe binary found inside the release archive.");

        chosen.ExtractToFile(outExePath, overwrite: true);
    }

    private async Task<string> FetchExpectedSha256Async(HttpClient client, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("WinFTP", CurrentVersion.TrimStart('v')));

        using var resp = await client.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        var text = await resp.Content.ReadAsStringAsync(ct);
        var token = text.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!IsValidSha256Hex(token))
            throw new InvalidOperationException("Release SHA-256 checksum file has an invalid format.");

        return token!.ToLowerInvariant();
    }

    public static bool IsValidSha256Hex(string? token)
    {
        if (token is not { Length: 64 })
            return false;

        foreach (var ch in token)
        {
            var isHex = (ch >= '0' && ch <= '9') ||
                        (ch >= 'a' && ch <= 'f') ||
                        (ch >= 'A' && ch <= 'F');
            if (!isHex)
                return false;
        }
        return true;
    }

    public static string ComputeFileSha256(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        var hash = sha.ComputeHash(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // Jalankan skrip PowerShell tersembunyi untuk menunggu proses keluar, mengganti .exe secara aman (.bak rollback), lalu restart
    public static void ApplyAndRestart(string stagedExePath, string targetExePath)
    {
        var cleanTarget = Path.GetFullPath(targetExePath);
        var cleanStaged = Path.GetFullPath(stagedExePath);
        var backupPath = cleanTarget + ".bak";
        var workDir = Path.GetDirectoryName(cleanTarget) ?? AppContext.BaseDirectory;
        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), $"winftp-update-{pid}.ps1");

        static string EscapePs(string s) => s.Replace("'", "''");

        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $targetPid = {{pid}}
            $targetExe = '{{EscapePs(cleanTarget)}}'
            $stagedExe = '{{EscapePs(cleanStaged)}}'
            $backupExe = '{{EscapePs(backupPath)}}'
            $workDir = '{{EscapePs(workDir)}}'

            for ($i = 0; $i -lt 60; $i++) {
                $proc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
                if (-not $proc) { break }
                Start-Sleep -Milliseconds 250
            }

            Start-Sleep -Milliseconds 300

            $swapped = $false
            for ($attempt = 0; $attempt -lt 12; $attempt++) {
                try {
                    if (Test-Path -LiteralPath $backupExe) {
                        Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue
                    }
                    if (Test-Path -LiteralPath $targetExe) {
                        Move-Item -LiteralPath $targetExe -Destination $backupExe -Force
                    }
                    Move-Item -LiteralPath $stagedExe -Destination $targetExe -Force
                    $swapped = $true
                    break
                } catch {
                    if ((-not (Test-Path -LiteralPath $targetExe)) -and (Test-Path -LiteralPath $backupExe)) {
                        Move-Item -LiteralPath $backupExe -Destination $targetExe -Force -ErrorAction SilentlyContinue
                    }
                    Start-Sleep -Milliseconds 350
                }
            }

            if ($swapped) {
                Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue
                Start-Process -FilePath $targetExe -WorkingDirectory $workDir
            }

            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """;

        File.WriteAllText(scriptPath, script);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        };

        if (Process.Start(psi) is null)
        {
            SafeDelete(scriptPath);
            throw new InvalidOperationException("Failed to launch updater helper process.");
        }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Abaikan
        }
    }
}
