using WinFTP.Models;

namespace WinFTP.Services;

public sealed record PlannedDownloadFile(
    string FileName,
    string LocalPath,
    string RemotePath,
    long Size);

public sealed record DownloadPlanNotice(
    LogLevel Level,
    string Message);

public sealed class DownloadPlanResult
{
    public List<string> DirectoriesToCreate { get; } = [];
    public List<PlannedDownloadFile> Files { get; } = [];
    public List<DownloadPlanNotice> Notices { get; } = [];
    public int BlockedPathCount { get; set; }
    public int SkippedSymlinkCount { get; set; }
    public int CollisionCount { get; set; }
    public int DepthOrCycleSkippedCount { get; set; }

    public int TotalBlockedOrSkipped =>
        BlockedPathCount + SkippedSymlinkCount + CollisionCount + DepthOrCycleSkippedCount;
}

// Perencana unduhan rekursif yang memvalidasi batas direktori, symlink lokal/remote, siklus, kedalaman, dan benturan nama
public static class DownloadPlanner
{
    public const int MaxRecursionDepth = 64;

    public static async Task<DownloadPlanResult> BuildPlanAsync(
        IEnumerable<FileEntry> rootEntries,
        string localBaseDirectory,
        Func<string, Task<List<FileEntry>>> listRemoteDirectoryAsync,
        int maxDepth = MaxRecursionDepth,
        bool? caseInsensitiveLocalFs = null)
    {
        var result = new DownloadPlanResult();
        var localBase = Path.GetFullPath(localBaseDirectory);
        var pathComparer = (caseInsensitiveLocalFs ?? OperatingSystem.IsWindows())
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var plannedLocalPaths = new HashSet<string>(pathComparer);
        var visitedRemoteDirs = new HashSet<string>(StringComparer.Ordinal);

        async Task CollectAsync(FileEntry entry, string targetLocalDir, int depth)
        {
            if (entry.IsParentEntry)
                return;

            // Tolak symlink remote (terutama symlink direktori) agar tidak memicu rekursi tak terbatas atau traversal tak terduga
            if (entry.IsSymbolicLink)
            {
                result.SkippedSymlinkCount++;
                result.Notices.Add(new DownloadPlanNotice(
                    LogLevel.Warning,
                    $"Skipped remote symbolic link \"{entry.FullPath}\" during download."));
                return;
            }

            if (depth > maxDepth)
            {
                result.DepthOrCycleSkippedCount++;
                result.Notices.Add(new DownloadPlanNotice(
                    LogLevel.Error,
                    $"Blocked remote entry \"{entry.FullPath}\": maximum directory recursion depth ({maxDepth}) exceeded."));
                return;
            }

            // Validasi nama ketat + batas folder lokal + bebas symlink/junction lokal
            if (!LocalFileService.TryResolveSafeChildPath(targetLocalDir, entry.Name, out var safeLocalPath, out var pathError) ||
                !LocalFileService.TryEnsureNoReparsePointsWithinBase(localBase, safeLocalPath, out pathError))
            {
                result.BlockedPathCount++;
                result.Notices.Add(new DownloadPlanNotice(
                    LogLevel.Error,
                    $"Blocked unsafe remote download entry \"{entry.Name}\": {pathError}"));
                return;
            }

            // Deteksi benturan tujuan lokal dalam batch yang sama (mis. README.md vs readme.md di Windows)
            if (!plannedLocalPaths.Add(safeLocalPath))
            {
                result.CollisionCount++;
                result.Notices.Add(new DownloadPlanNotice(
                    LogLevel.Error,
                    $"Blocked colliding remote download \"{entry.FullPath}\" -> \"{safeLocalPath}\" (conflicts with another entry in this batch)."));
                return;
            }

            if (!entry.IsDirectory)
            {
                result.Files.Add(new PlannedDownloadFile(
                    Path.GetFileName(safeLocalPath),
                    safeLocalPath,
                    entry.FullPath,
                    entry.Size));
                return;
            }

            // Deteksi siklus direktori remote sebelum melakukan listing rekursif
            var normalizedRemote = RemotePathHelper.Normalize(entry.FullPath);
            if (!visitedRemoteDirs.Add(normalizedRemote))
            {
                result.DepthOrCycleSkippedCount++;
                result.Notices.Add(new DownloadPlanNotice(
                    LogLevel.Warning,
                    $"Skipped cyclic remote directory \"{normalizedRemote}\"."));
                return;
            }

            result.DirectoriesToCreate.Add(safeLocalPath);
            var children = await listRemoteDirectoryAsync(entry.FullPath);
            foreach (var child in children.Where(c => !c.IsParentEntry))
            {
                await CollectAsync(child, safeLocalPath, depth + 1);
            }
        }

        foreach (var entry in rootEntries.Where(e => !e.IsParentEntry))
        {
            await CollectAsync(entry, localBase, depth: 0);
        }

        return result;
    }
}
