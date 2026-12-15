using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using WinFTP.Models;
using WinFTP.Services;
using Xunit;

namespace WinFTP.Tests;

// Pengujian unit untuk utilitas inti portable WinFTP
public sealed class WinFtpCoreTests : IDisposable
{
    private readonly string _tempRoot;

    public WinFtpCoreTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "WinFTP_Test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("var/www/html/", "/var/www/html")]
    [InlineData("\\home\\user\\\\docs\\", "/home/user/docs")]
    [InlineData("/", "/")]
    public void RemotePathHelper_Normalize_Works(string? input, string expected)
    {
        Assert.Equal(expected, RemotePathHelper.Normalize(input));
    }

    [Theory]
    [InlineData("/", "index.html", "/index.html")]
    [InlineData("/var/www", "app.js", "/var/www/app.js")]
    [InlineData("/var/www/", "/sub/file.txt", "/var/www/sub/file.txt")]
    public void RemotePathHelper_Combine_Works(string basePath, string name, string expected)
    {
        Assert.Equal(expected, RemotePathHelper.Combine(basePath, name));
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/var", "/")]
    [InlineData("/var/www/html", "/var/www")]
    public void RemotePathHelper_GetParent_Works(string path, string expected)
    {
        Assert.Equal(expected, RemotePathHelper.GetParent(path));
    }

    [Theory]
    [InlineData("755", true, 755)]
    [InlineData("0644", true, 644)]
    [InlineData("777", true, 777)]
    [InlineData("888", false, 0)]
    [InlineData("abc", false, 0)]
    [InlineData("75", false, 0)]
    public void RemotePathHelper_TryParseChmod_ValidatesOctal(string input, bool expectedOk, int expectedValue)
    {
        var ok = RemotePathHelper.TryParseChmod(input, out var value);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value);
    }

    [Fact]
    public async Task RemotePathHelper_NextUniqueRemotePath_FindsFreeSuffix()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/var/www/app.env",
            "/var/www/app (1).env"
        };

        var next = await RemotePathHelper.NextUniqueRemotePathAsync(
            "/var/www/app.env",
            p => Task.FromResult(existing.Contains(p)));

        Assert.Equal("/var/www/app (2).env", next);
    }

    [Fact]
    public void CredentialProtector_RoundTrip_EncryptsAndDecrypts()
    {
        var paths = new PortablePaths(_tempRoot);
        var protector = new CredentialProtector(paths);

        var secret = "S3cr3t!Pass@2026";
        var encrypted = protector.Protect(secret);

        Assert.NotEqual(secret, encrypted);
        Assert.StartsWith("enc:v1:", encrypted);
        Assert.True(File.Exists(paths.KeyFilePath));

        var protector2 = new CredentialProtector(paths);
        Assert.Equal(secret, protector2.Unprotect(encrypted));
    }

    [Fact]
    public void CredentialProtector_ProtectsKeyWithDpapi()
    {
        var paths = new PortablePaths(_tempRoot);
        var protector = new CredentialProtector(paths);

        protector.Protect("test");

        Assert.True(File.Exists(paths.KeyFilePath));
        Assert.StartsWith("dpapi:v1:", File.ReadAllText(paths.KeyFilePath));
    }

    [Fact]
    public void CredentialProtector_MasterPasswordLifecycle_Works()
    {
        var paths = new PortablePaths(_tempRoot);
        var protector = new CredentialProtector(paths);
        var cipher = protector.Protect("db-secret-pass");

        protector.SetMasterPassword("master-pass-1");
        Assert.True(protector.IsMasterPasswordEnabled);
        protector.Lock();
        Assert.True(protector.IsLocked);

        var reloaded = new CredentialProtector(paths);
        Assert.True(reloaded.IsMasterPasswordEnabled);
        Assert.True(reloaded.IsLocked);
        Assert.Equal(string.Empty, reloaded.Unprotect(cipher));

        Assert.False(reloaded.Unlock("wrong-password"));
        Assert.True(reloaded.Unlock("master-pass-1"));
        Assert.False(reloaded.IsLocked);
        Assert.Equal("db-secret-pass", reloaded.Unprotect(cipher));

        reloaded.ChangeMasterPassword("master-pass-1", "master-pass-2");
        reloaded.RemoveMasterPassword("master-pass-2");
        Assert.False(reloaded.IsMasterPasswordEnabled);
        Assert.Equal("db-secret-pass", reloaded.Unprotect(cipher));
    }

    [Fact]
    public void KnownHostsService_TofuLifecycle_Works()
    {
        var paths = new PortablePaths(_tempRoot);
        var kh = new KnownHostsService(paths);

        var key1 = Encoding.UTF8.GetBytes("ssh-ed25519-key-one");
        var key2 = Encoding.UTF8.GetBytes("ssh-ed25519-key-two");

        var initial = kh.Check("example.com:22", "ssh-ed25519", key1);
        Assert.Equal("unknown", initial.Status);
        Assert.StartsWith("SHA256:", initial.Fingerprint);

        kh.Trust("example.com:22", "ssh-ed25519", key1);

        var reloaded = new KnownHostsService(paths);
        Assert.Equal("known", reloaded.Check("example.com:22", "ssh-ed25519", key1).Status);
        Assert.Equal("mismatch", reloaded.Check("example.com:22", "ssh-ed25519", key2).Status);

        reloaded.Remove("example.com:22");
        Assert.Empty(reloaded.List());
    }

    [Fact]
    public void DirectoryCompareService_DetectsDifferencesAccurately()
    {
        var now = DateTime.UtcNow;
        var local = new List<FileEntry>
        {
            new() { Name = "only-local.txt", Size = 100, Modified = now },
            new() { Name = "same.txt", Size = 200, Modified = now },
            new() { Name = "newer.txt", Size = 300, Modified = now.AddMinutes(5) },
            new() { Name = "diff-size.txt", Size = 400, Modified = now }
        };
        var remote = new List<FileEntry>
        {
            new() { Name = "only-remote.txt", Size = 150, Modified = now },
            new() { Name = "same.txt", Size = 200, Modified = now.AddSeconds(1) },
            new() { Name = "newer.txt", Size = 300, Modified = now },
            new() { Name = "diff-size.txt", Size = 550, Modified = now }
        };

        DirectoryCompareService.ApplyCompare(local, remote, enabled: true);

        Assert.Equal(DirectoryCompareStatus.OnlyLocal, local[0].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.Same, local[1].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.Newer, local[2].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.SizeDiff, local[3].CompareStatus);

        Assert.Equal(DirectoryCompareStatus.OnlyRemote, remote[0].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.Same, remote[1].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.Older, remote[2].CompareStatus);
        Assert.Equal(DirectoryCompareStatus.SizeDiff, remote[3].CompareStatus);
    }

    [Theory]
    [InlineData("v1.0.0", "1.0.0", 0)]
    [InlineData("v1.1.0", "v1.0.0", 1)]
    [InlineData("v1.0.1", "v1.0.0", 1)]
    [InlineData("v2.0.0", "v1.9.9", 1)]
    [InlineData("v1.0.0", "v1.0.1", -1)]
    [InlineData("v1.2.0-beta.1", "v1.2.0", -1)]
    public void AppUpdateService_CompareSemver_Works(string a, string b, int expected)
    {
        Assert.Equal(expected, AppUpdateService.CompareSemver(a, b));
    }

    [Fact]
    public async Task AppUpdateService_CheckAndStageBinary_Works()
    {
        var fakePe = new byte[512];
        fakePe[0] = (byte)'M';
        fakePe[1] = (byte)'Z';

        var zipPath = Path.Combine(_tempRoot, "release.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("WinFTP.exe");
            using var s = entry.Open();
            s.Write(fakePe, 0, fakePe.Length);
        }
        var zipBytes = File.ReadAllBytes(zipPath);

        var exeSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fakePe)).ToLowerInvariant();
        var zipSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zipBytes)).ToLowerInvariant();
        var badBytes = Encoding.UTF8.GetBytes("<html>not-exe</html>");
        var badSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(badBytes)).ToLowerInvariant();

        var handler = new MockHttpHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (path.EndsWith("/releases/latest", StringComparison.Ordinal))
            {
                var payload = JsonSerializer.Serialize(new
                {
                    tag_name = "v1.2.0",
                    html_url = "https://example.test/releases/tag/v1.2.0",
                    body = "New features",
                    assets = new[]
                    {
                        new { name = "WinFTP-v1.2.0-win-x64.exe", browser_download_url = "https://example.test/WinFTP.exe", size = (long)fakePe.Length },
                        new { name = "WinFTP-v1.2.0-win-x64.exe.sha256", browser_download_url = "https://example.test/WinFTP.exe.sha256", size = 80L }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            }
            if (path.EndsWith("/WinFTP.exe", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(fakePe) };
            if (path.EndsWith("/WinFTP.exe.sha256", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{exeSha}  WinFTP.exe") };
            if (path.EndsWith("/WinFTP.zip", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            if (path.EndsWith("/WinFTP.zip.sha256", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{zipSha}  WinFTP.zip") };
            if (path.EndsWith("/bad.exe", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(badBytes) };
            if (path.EndsWith("/bad.exe.sha256", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{badSha}  bad.exe") };
            if (path.EndsWith("/wrong.sha256", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('a', 64) + "  WinFTP.exe") };
            if (path.EndsWith("/malformed.sha256", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not-a-valid-hex-hash") };

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var updater = new AppUpdateService(http, "https://example.test", "1.0.0", minExeBytes: 64);

        var check = await updater.CheckForUpdateAsync();
        Assert.True(check.UpdateAvailable);
        Assert.Equal("v1.2.0", check.LatestVersion);
        Assert.Equal("WinFTP-v1.2.0-win-x64.exe", check.AssetName);
        Assert.Equal("https://example.test/WinFTP.exe.sha256", check.ChecksumUrl);

        var targetExe = Path.Combine(_tempRoot, "WinFTP.exe");
        var stagedExe = await updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.exe", "WinFTP.exe", "https://example.test/WinFTP.exe.sha256", targetExe);
        Assert.True(File.Exists(stagedExe));

        var targetExe2 = Path.Combine(_tempRoot, "WinFTP2.exe");
        var stagedZip = await updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.zip", "WinFTP.zip", "https://example.test/WinFTP.zip.sha256", targetExe2);
        Assert.True(File.Exists(stagedZip));

        // Non-PE ditolak walau SHA-256 cocok
        var targetExe3 = Path.Combine(_tempRoot, "WinFTP3.exe");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndPrepareBinaryAsync("https://example.test/bad.exe", "bad.exe", "https://example.test/bad.exe.sha256", targetExe3));
        Assert.False(File.Exists(targetExe3 + ".new"));

        // Fail-closed: tanpa checksumUrl harus gagal
        var targetExe4 = Path.Combine(_tempRoot, "WinFTP4.exe");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.exe", "WinFTP.exe", null, targetExe4));

        // Fail-closed: HTTP 404 saat ambil checksum harus gagal
        var targetExe5 = Path.Combine(_tempRoot, "WinFTP5.exe");
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.exe", "WinFTP.exe", "https://example.test/missing.sha256", targetExe5));

        // Fail-closed: format checksum rusak harus gagal
        var targetExe6 = Path.Combine(_tempRoot, "WinFTP6.exe");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.exe", "WinFTP.exe", "https://example.test/malformed.sha256", targetExe6));

        // Fail-closed: SHA-256 tidak cocok harus gagal dan menghapus file .new
        var targetExe7 = Path.Combine(_tempRoot, "WinFTP7.exe");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndPrepareBinaryAsync("https://example.test/WinFTP.exe", "WinFTP.exe", "https://example.test/wrong.sha256", targetExe7));
        Assert.False(File.Exists(targetExe7 + ".new"));
    }

    [Theory]
    [InlineData("report.txt", true)]
    [InlineData("..", false)]
    [InlineData("../evil.exe", false)]
    [InlineData("..\\evil.exe", false)]
    [InlineData("sub/file.txt", false)]
    [InlineData("C:\\Windows\\System32\\evil.dll", false)]
    [InlineData("\\escaped.txt", false)]
    [InlineData(" leading.txt", false)]
    [InlineData("trailing.txt ", false)]
    [InlineData("trailing-dot.", false)]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    public void LocalFileService_TryResolveSafeChildPath_BlocksTraversalAndAbsoluteNames(string remoteName, bool expectedOk)
    {
        var baseDir = Path.Combine(_tempRoot, "downloads");
        Directory.CreateDirectory(baseDir);

        var ok = LocalFileService.TryResolveSafeChildPath(baseDir, remoteName, out var safePath, out _);
        Assert.Equal(expectedOk, ok);
        if (ok)
            Assert.True(LocalFileService.IsPathWithinDirectory(baseDir, safePath));
    }

    [Fact]
    public void LocalFileService_ValidateDownloadTargetPath_RejectsTraversalAndRelativePaths()
    {
        var safeTarget = Path.Combine(_tempRoot, "ok.txt");
        Assert.Equal(Path.GetFullPath(safeTarget), LocalFileService.ValidateDownloadTargetPath(safeTarget));

        Assert.Throws<ArgumentException>(() => LocalFileService.ValidateDownloadTargetPath("relative\\file.txt"));
        Assert.Throws<InvalidOperationException>(() => LocalFileService.ValidateDownloadTargetPath(Path.Combine(_tempRoot, "..", "escape.txt")));
        Assert.Throws<InvalidOperationException>(() => LocalFileService.ValidateDownloadTargetPath(Path.Combine(_tempRoot, "trailing.txt ")));
    }

    [Fact]
    public async Task LocalFileService_And_DownloadPlanner_BlockLocalJunctionEscape()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var downloadsDir = Path.Combine(_tempRoot, "downloads");
        var outsideDir = Path.Combine(_tempRoot, "outside");
        Directory.CreateDirectory(downloadsDir);
        Directory.CreateDirectory(outsideDir);

        // Buat NTFS junction (tidak butuh admin) di dalam folder downloads yang menunjuk ke folder luar
        var junctionPath = Path.Combine(downloadsDir, "linked-sub");
        using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{junctionPath}\" \"{outsideDir}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        }))
        {
            proc?.WaitForExit(5000);
        }

        try
        {
            Assert.True(Directory.Exists(junctionPath));
            Assert.True(LocalFileService.IsReparsePoint(junctionPath));

            // Direct path resolution melalui junction harus ditolak
            Assert.False(LocalFileService.TryResolveSafeChildPath(downloadsDir, "linked-sub", out _, out _));
            Assert.False(LocalFileService.TryEnsureNoReparsePointsWithinBase(downloadsDir, Path.Combine(junctionPath, "pwn.txt"), out _));
            Assert.Throws<InvalidOperationException>(() =>
                LocalFileService.ValidateDownloadTargetPath(Path.Combine(junctionPath, "pwn.txt"), downloadsDir));

            // DownloadPlanner wajib memblokir entri yang mengarah ke junction lokal
            var remoteDir = new FileEntry { Name = "linked-sub", FullPath = "/linked-sub", IsDirectory = true };
            var plan = await DownloadPlanner.BuildPlanAsync(
                [remoteDir],
                downloadsDir,
                _ => Task.FromResult(new List<FileEntry>
                {
                    new() { Name = "pwn.txt", FullPath = "/linked-sub/pwn.txt", IsDirectory = false, Size = 10 }
                }));

            Assert.Empty(plan.Files);
            Assert.Empty(plan.DirectoriesToCreate);
            Assert.Equal(1, plan.BlockedPathCount);
        }
        finally
        {
            if (Directory.Exists(junctionPath))
                Directory.Delete(junctionPath, recursive: false);
        }
    }

    [Fact]
    public async Task DownloadPlanner_SkipsRemoteSymlinksDetectsCyclesAndEnforcesMaxDepth()
    {
        var downloadsDir = Path.Combine(_tempRoot, "downloads-rec");
        Directory.CreateDirectory(downloadsDir);

        var roots = new List<FileEntry>
        {
            new() { Name = "loop-link", FullPath = "/loop-link", IsDirectory = true, IsSymbolicLink = true },
            new() { Name = "dirA", FullPath = "/dirA", IsDirectory = true, IsSymbolicLink = false }
        };

        var plan = await DownloadPlanner.BuildPlanAsync(
            roots,
            downloadsDir,
            remotePath =>
            {
                return Task.FromResult(remotePath switch
                {
                    "/dirA" => new List<FileEntry>
                    {
                        new() { Name = "ok.txt", FullPath = "/dirA/ok.txt", IsDirectory = false, Size = 42 },
                        // Simulasi entri siklik yang mengembalikan FullPath folder leluhur
                        new() { Name = "back", FullPath = "/dirA", IsDirectory = true, IsSymbolicLink = false },
                        new() { Name = "nested", FullPath = "/dirA/nested", IsDirectory = true, IsSymbolicLink = false }
                    },
                    "/dirA/nested" => new List<FileEntry>
                    {
                        new() { Name = "deep", FullPath = "/dirA/nested/deep", IsDirectory = true, IsSymbolicLink = false }
                    },
                    "/dirA/nested/deep" => new List<FileEntry>
                    {
                        new() { Name = "too-deep.txt", FullPath = "/dirA/nested/deep/too-deep.txt", IsDirectory = false, Size = 12 }
                    },
                    _ => new List<FileEntry>()
                });
            },
            maxDepth: 2);

        Assert.Single(plan.Files);
        Assert.Equal("ok.txt", plan.Files[0].FileName);
        Assert.Equal(1, plan.SkippedSymlinkCount);
        Assert.True(plan.DepthOrCycleSkippedCount >= 2);
    }

    [Fact]
    public async Task DownloadPlanner_BlocksCaseInsensitiveAndNormalizedCollisions()
    {
        var downloadsDir = Path.Combine(_tempRoot, "downloads-col");
        Directory.CreateDirectory(downloadsDir);

        var entries = new List<FileEntry>
        {
            new() { Name = "README.md", FullPath = "/README.md", IsDirectory = false, Size = 100 },
            new() { Name = "readme.md", FullPath = "/readme.md", IsDirectory = false, Size = 200 },
            new() { Name = "README.md ", FullPath = "/README.md ", IsDirectory = false, Size = 300 },
            new() { Name = "Docs", FullPath = "/Docs", IsDirectory = true },
            new() { Name = "docs", FullPath = "/docs", IsDirectory = true }
        };

        var plan = await DownloadPlanner.BuildPlanAsync(
            entries,
            downloadsDir,
            _ => Task.FromResult(new List<FileEntry>()),
            caseInsensitiveLocalFs: true);

        Assert.Single(plan.Files);
        Assert.Equal("README.md", plan.Files[0].FileName);
        Assert.Single(plan.DirectoriesToCreate);
        Assert.Equal(1, plan.BlockedPathCount); // "README.md " ditolak karena trailing space
        Assert.Equal(2, plan.CollisionCount);   // "readme.md" dan "docs" ditolak karena benturan case-insensitive
    }

    [Fact]
    public void LocalFileService_RootDrivePaths_AreAllowedWithoutFalseTraversal()
    {
        var root = Path.GetPathRoot(_tempRoot)!;
        var ok = LocalFileService.TryResolveSafeChildPath(root, "winftp-root-test-nonexistent.txt", out var safePath, out var err);
        Assert.True(ok, err);
        Assert.Equal(Path.Combine(root, "winftp-root-test-nonexistent.txt"), safePath);
        Assert.True(LocalFileService.IsPathWithinDirectory(root, safePath));
        Assert.False(LocalFileService.IsPathWithinDirectory(root, root));

        var nestedPath = Path.Combine(root, "winftp-nonexistent-dir", "child.txt");
        Assert.True(LocalFileService.TryEnsureNoReparsePointsWithinBase(root, nestedPath, out var nestedErr), nestedErr);
    }

    [Fact]
    public async Task TransferTargetCoordinator_SerializesConcurrentAccessToSamePathAndAvoidsReservedRename()
    {
        var coordinator = new TransferTargetCoordinator();
        var target = Path.Combine(_tempRoot, "shared.bin");
        var sameTargetDifferentCase = OperatingSystem.IsWindows()
            ? Path.Combine(_tempRoot, "SHARED.BIN")
            : target;

        var worker1Entered = new TaskCompletionSource();
        var allowWorker1Exit = new TaskCompletionSource();
        var activeOverlap = 0;
        var maxConcurrent = 0;

        var t1 = Task.Run(async () =>
        {
            using var lease = await coordinator.AcquireDownloadTargetAsync(target);
            var cur = Interlocked.Increment(ref activeOverlap);
            maxConcurrent = Math.Max(maxConcurrent, cur);
            Assert.True(coordinator.IsDownloadTargetReserved(sameTargetDifferentCase));
            worker1Entered.SetResult();
            await allowWorker1Exit.Task;
            Interlocked.Decrement(ref activeOverlap);
        });

        await worker1Entered.Task;

        // NextUniqueLocalPath harus melewati path yang sedang direservasi oleh worker lain
        var reserved1 = Path.Combine(_tempRoot, "shared (1).bin");
        using (var rLease = await coordinator.AcquireDownloadTargetAsync(reserved1))
        {
            var nextFree = LocalFileService.NextUniqueLocalPath(target, coordinator.IsDownloadTargetReserved);
            Assert.Equal("shared (2).bin", Path.GetFileName(nextFree));
        }

        var t2 = Task.Run(async () =>
        {
            using var lease = await coordinator.AcquireDownloadTargetAsync(sameTargetDifferentCase);
            var cur = Interlocked.Increment(ref activeOverlap);
            maxConcurrent = Math.Max(maxConcurrent, cur);
            await Task.Delay(20);
            Interlocked.Decrement(ref activeOverlap);
        });

        await Task.Delay(40);
        Assert.False(t2.IsCompleted);

        allowWorker1Exit.SetResult();
        await Task.WhenAll(t1, t2);

        Assert.Equal(1, maxConcurrent);
        Assert.False(coordinator.IsDownloadTargetReserved(target));
    }

    [Fact]
    public void SiteStorageService_CorruptSitesFile_ThrowsAndRefusesOverwrite()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDataDirectory();
        var corruptContent = "{ not-valid-json [[[";
        File.WriteAllText(paths.SitesFilePath, corruptContent);

        var storage = new SiteStorageService(paths);
        Assert.Throws<IOException>(() => storage.LoadSites());
        Assert.True(storage.HasLoadError);

        // SaveSites wajib menolak menimpa file yang gagal dibaca
        Assert.Throws<InvalidOperationException>(() => storage.SaveSites([]));
        Assert.Equal(corruptContent, File.ReadAllText(paths.SitesFilePath));

        // Setelah file diperbaiki, LoadSites kembali berhasil dan SaveSites diizinkan
        File.WriteAllText(paths.SitesFilePath, "[]");
        var recovered = storage.LoadSites();
        Assert.Empty(recovered);
        Assert.False(storage.HasLoadError);
    }

    [Theory]
    [InlineData("folder", true)]
    [InlineData("my file.txt", true)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("../secret", false)]
    [InlineData("folder\\child", false)]
    [InlineData("folder/child", false)]
    [InlineData("bad:name", false)]
    [InlineData("", false)]
    public void LocalFileService_TryValidateLocalName_ValidatesNames(string input, bool expected)
    {
        Assert.Equal(expected, LocalFileService.TryValidateLocalName(input, out _, out _));
    }

    [Theory]
    [InlineData("folder", true)]
    [InlineData("my file.txt", true)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("../secret", false)]
    [InlineData("folder\\child", false)]
    [InlineData("folder/child", false)]
    [InlineData("", false)]
    public void RemotePathHelper_TryValidateSingleName_ValidatesNames(string input, bool expected)
    {
        Assert.Equal(expected, RemotePathHelper.TryValidateSingleName(input, out _, out _));
    }

    [Fact]
    public void SiteProfile_DefaultAcceptAnyCertificate_IsFalse()
    {
        Assert.False(new SiteProfile().AcceptAnyCertificate);
    }

    [Fact]
    public void SiteStorageService_SavesLoadsExportsAndImportsPortably()
    {
        var paths = new PortablePaths(_tempRoot);
        var protector = new CredentialProtector(paths);
        var storage = new SiteStorageService(paths);

        var sites = new List<SiteProfile>
        {
            new()
            {
                Name = "Production SFTP",
                Group = "Servers",
                Color = "#3fb950",
                Protocol = FtpProtocol.Sftp,
                Host = "10.0.0.5",
                Port = 22,
                Username = "deploy",
                EncryptedPassword = protector.Protect("secret-123")
            }
        };

        storage.SaveSites(sites);
        Assert.True(File.Exists(paths.SitesFilePath));

        var loaded = storage.LoadSites();
        Assert.Single(loaded);
        Assert.Equal("Production SFTP", loaded[0].Name);
        Assert.Equal(FtpProtocol.Sftp, loaded[0].Protocol);
        Assert.Equal("10.0.0.5:22", loaded[0].EndpointSummary);

        var exportedWithSecrets = storage.ExportSitesJson(loaded, protector, includeSecrets: true);
        Assert.Contains("secret-123", exportedWithSecrets);

        var exportedRedacted = storage.ExportSitesJson(loaded, protector, includeSecrets: false);
        Assert.DoesNotContain("secret-123", exportedRedacted);

        var imported = storage.ParseImportSitesJson(exportedWithSecrets, protector, loaded.Select(s => s.Id));
        Assert.Single(imported);
        Assert.NotEqual(loaded[0].Id, imported[0].Id);
        Assert.Equal("secret-123", protector.Unprotect(imported[0].EncryptedPassword));
    }

    [Fact]
    public void LocalFileService_ListsCreatesFilesFoldersEditsRenamesAndDeletes()
    {
        var svc = new LocalFileService();
        svc.CreateDirectory(_tempRoot, "sub-a");
        svc.CreateEmptyFile(_tempRoot, "empty.conf");
        Assert.True(File.Exists(Path.Combine(_tempRoot, "empty.conf")));

        var filePath = Path.Combine(_tempRoot, "hello.txt");
        svc.WriteTextFile(filePath, "WinFTP test");
        Assert.Equal("WinFTP test", svc.ReadTextFile(filePath));

        var entries = svc.ListDirectory(_tempRoot, showHidden: true);
        Assert.Contains(entries, e => e.Name == "sub-a" && e.IsDirectory);
        Assert.Contains(entries, e => e.Name == "hello.txt" && !e.IsDirectory && e.Size > 0);

        var fileEntry = entries.First(e => e.Name == "hello.txt");
        svc.RenameEntry(fileEntry, "renamed.txt");
        Assert.True(File.Exists(Path.Combine(_tempRoot, "renamed.txt")));

        var renamedEntry = svc.ListDirectory(_tempRoot).First(e => e.Name == "renamed.txt");
        svc.DeleteEntry(renamedEntry);
        Assert.False(File.Exists(Path.Combine(_tempRoot, "renamed.txt")));

        var nextUnique = LocalFileService.NextUniqueLocalPath(Path.Combine(_tempRoot, "empty.conf"));
        Assert.Equal("empty (1).conf", Path.GetFileName(nextUnique));
    }

    [Theory]
    [InlineData("nginx.conf", 1024, true)]
    [InlineData(".env", 256, true)]
    [InlineData("Dockerfile", 512, true)]
    [InlineData("archive.zip", 1024, false)]
    [InlineData("huge.log", 5 * 1024 * 1024, false)]
    public void FileEntry_IsTextEditable_ValidatesTypeAndSize(string fileName, long size, bool expected)
    {
        Assert.Equal(expected, FileEntry.IsTextEditable(fileName, size));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    public void FileEntry_FormatBytes_FormatsHumanReadable(long bytes, string expected)
    {
        Assert.Equal(expected, FileEntry.FormatBytes(bytes));
    }

    [Theory]
    [InlineData("\x1B[32mhello\x1B[0m\r\n", "hello\n")]
    [InlineData("\x1B]0;user@host: ~\x07user@host:~$ ls\r\n", "user@host:~$ ls\n")]
    [InlineData("plain text", "plain text")]
    public void SshTerminalService_StripAnsiSequences_RemovesControlCodes(string raw, string expected)
    {
        Assert.Equal(expected, SshTerminalService.StripAnsiSequences(raw));
    }

    [Theory]
    [InlineData("/var/www/html", "'/var/www/html'")]
    [InlineData("/home/user/my dir", "'/home/user/my dir'")]
    [InlineData("/tmp/it's-here", "'/tmp/it'\"'\"'s-here'")]
    public void SshTerminalService_EscapePosixSingleQuoted_EscapesSafely(string path, string expected)
    {
        Assert.Equal(expected, SshTerminalService.EscapePosixSingleQuoted(path));
    }

    [Fact]
    public void SshOnlyTransferClient_ReportsTerminalOnlyCapabilities()
    {
        var client = new SshOnlyTransferClient();
        Assert.False(client.SupportsFileBrowsing);
        Assert.Equal("SSH (Terminal)", client.ProtocolDisplay);
    }

    [Fact]
    public void TerminalBuffer_HandlesDirectTypingBackspaceClearAndAnsi()
    {
        var buf = new TerminalBuffer();
        buf.Append("root@host:~# lss\b \b\r\n");
        buf.Append("\x1B[32mfile1.txt\x1B[0m  file2.txt\r\n");
        Assert.Equal("root@host:~# ls \nfile1.txt  file2.txt\n", buf.GetText());

        // Simulasi erase-to-end-of-line & clear screen (CSI 2J + CSI H)
        buf.Append("old line\rnew\x1B[K");
        Assert.EndsWith("new", buf.GetText());

        buf.Append("\x1B[2J\x1B[Hroot@host:~# ");
        Assert.Equal("root@host:~# ", buf.GetText());
        Assert.Equal("root@host:~# ".Length, buf.GetCaretIndex());
    }

    [Fact]
    public void LocalFileService_CompressToZip_And_ExtractZip_RoundTripWorks()
    {
        var svc = new LocalFileService();
        var srcDir = Path.Combine(_tempRoot, "zip-src");
        var subDir = Path.Combine(srcDir, "nested");
        var emptyDir = Path.Combine(subDir, "empty-sub");
        Directory.CreateDirectory(emptyDir);

        var fileA = Path.Combine(srcDir, "alpha.txt");
        var fileB = Path.Combine(subDir, "beta.json");
        File.WriteAllText(fileA, "hello zip");
        File.WriteAllText(fileB, "{\"ok\":true}");

        var entries = svc.ListDirectory(srcDir, showHidden: true)
            .Where(e => !e.IsParentEntry)
            .ToList();

        var zipPath = svc.CompressToZip(srcDir, entries, "bundle");
        Assert.Equal(Path.Combine(srcDir, "bundle.zip"), zipPath);
        Assert.True(File.Exists(zipPath));

        // Tanpa overwrite=true harus menolak menimpa arsip yang sudah ada
        Assert.Throws<IOException>(() => svc.CompressToZip(srcDir, entries, "bundle.zip", overwrite: false));

        // Dengan overwrite=true berhasil mengganti arsip
        svc.CompressToZip(srcDir, entries, "bundle.zip", overwrite: true);

        var extractDir = Path.Combine(_tempRoot, "zip-out");
        var extractedCount = svc.ExtractZip(zipPath, extractDir);
        Assert.Equal(2, extractedCount);
        Assert.Equal("hello zip", File.ReadAllText(Path.Combine(extractDir, "alpha.txt")));
        Assert.Equal("{\"ok\":true}", File.ReadAllText(Path.Combine(extractDir, "nested", "beta.json")));
        Assert.True(Directory.Exists(Path.Combine(extractDir, "nested", "empty-sub")));
    }

    [Fact]
    public void LocalFileService_ExtractZip_BlocksZipSlipAndRootedEntries()
    {
        var svc = new LocalFileService();

        // Kasus 1: entri traversal "../escape.txt" harus menggagalkan seluruh ekstraksi (fail-closed)
        var slipZip = Path.Combine(_tempRoot, "slip.zip");
        using (var archive = ZipFile.Open(slipZip, ZipArchiveMode.Create))
        {
            var good = archive.CreateEntry("safe.txt");
            using (var w = new StreamWriter(good.Open())) w.Write("safe");

            var bad = archive.CreateEntry("../escape.txt");
            using (var w = new StreamWriter(bad.Open())) w.Write("evil");
        }

        var outDir = Path.Combine(_tempRoot, "slip-out");
        Assert.Throws<InvalidOperationException>(() => svc.ExtractZip(slipZip, outDir));
        Assert.False(File.Exists(Path.Combine(_tempRoot, "escape.txt")));
        Assert.False(File.Exists(Path.Combine(outDir, "safe.txt")));

        // Kasus 2: entri berawalan "/" (rooted path) harus ditolak
        var rootedZip = Path.Combine(_tempRoot, "rooted.zip");
        using (var archive = ZipFile.Open(rootedZip, ZipArchiveMode.Create))
        {
            var bad = archive.CreateEntry("/etc/passwd");
            using (var w = new StreamWriter(bad.Open())) w.Write("root");
        }

        Assert.Throws<InvalidOperationException>(() => svc.ExtractZip(rootedZip, outDir));
    }

    [Fact]
    public void SftpTransferClient_BuildRemoteArchiveCommands_EscapeSafelyAndRejectTraversal()
    {
        var zipCmd = SftpTransferClient.BuildRemoteZipCommand(
            "/www/my site",
            ["app.js", "dir's name", "-leading-dash.txt"],
            "release");

        Assert.Contains("cd '/www/my site'", zipCmd);
        Assert.Contains("'./release.zip'", zipCmd);
        Assert.Contains("'./app.js'", zipCmd);
        Assert.Contains("'./dir'\"'\"'s name'", zipCmd);
        Assert.Contains("'./-leading-dash.txt'", zipCmd);

        var unzipCmd = SftpTransferClient.BuildRemoteUnzipCommand(
            "/www/test/akz-ip-intelligence.zip",
            "/www/test/akz-ip-intelligence");

        Assert.Contains("'/www/test/akz-ip-intelligence.zip'", unzipCmd);
        Assert.Contains("'/www/test/akz-ip-intelligence'", unzipCmd);

        Assert.Throws<ArgumentException>(() =>
            SftpTransferClient.BuildRemoteZipCommand("/www", ["../secret.txt"], "out.zip"));
        Assert.Throws<ArgumentException>(() =>
            SftpTransferClient.BuildRemoteZipCommand("/www", ["ok.txt"], "../out.zip"));
        Assert.Throws<ArgumentException>(() =>
            SftpTransferClient.BuildRemoteUnzipCommand("/", "/www/out"));
    }

    private sealed class MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
