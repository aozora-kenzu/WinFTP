using WinFTP.Models;

namespace WinFTP.Services;

// Membandingkan daftar file direktori Lokal dan Remote berdasarkan nama, ukuran, dan waktu modifikasi
public static class DirectoryCompareService
{
    public static void ApplyCompare(IList<FileEntry> localEntries, IList<FileEntry> remoteEntries, bool enabled)
    {
        if (!enabled)
        {
            foreach (var e in localEntries) e.CompareStatus = DirectoryCompareStatus.None;
            foreach (var e in remoteEntries) e.CompareStatus = DirectoryCompareStatus.None;
            return;
        }

        var localByName = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var e in localEntries)
        {
            if (e.IsParentEntry)
            {
                e.CompareStatus = DirectoryCompareStatus.None;
                continue;
            }
            localByName[e.Name] = e;
        }

        var remoteByName = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var e in remoteEntries)
        {
            if (e.IsParentEntry)
            {
                e.CompareStatus = DirectoryCompareStatus.None;
                continue;
            }
            remoteByName[e.Name] = e;
        }

        foreach (var le in localEntries)
        {
            if (le.IsParentEntry) continue;
            if (!remoteByName.TryGetValue(le.Name, out var re))
            {
                le.CompareStatus = DirectoryCompareStatus.OnlyLocal;
                continue;
            }

            if (le.IsDirectory && re.IsDirectory)
            {
                le.CompareStatus = DirectoryCompareStatus.Same;
                re.CompareStatus = DirectoryCompareStatus.Same;
                continue;
            }

            if (le.IsDirectory != re.IsDirectory || le.Size != re.Size)
            {
                le.CompareStatus = DirectoryCompareStatus.SizeDiff;
                re.CompareStatus = DirectoryCompareStatus.SizeDiff;
                continue;
            }

            // Toleransi 2 detik untuk pembulatan timestamp FTP / sistem file
            var diffSec = (le.Modified.ToUniversalTime() - re.Modified.ToUniversalTime()).TotalSeconds;
            if (Math.Abs(diffSec) <= 2.0)
            {
                le.CompareStatus = DirectoryCompareStatus.Same;
                re.CompareStatus = DirectoryCompareStatus.Same;
            }
            else if (diffSec > 0)
            {
                le.CompareStatus = DirectoryCompareStatus.Newer;
                re.CompareStatus = DirectoryCompareStatus.Older;
            }
            else
            {
                le.CompareStatus = DirectoryCompareStatus.Older;
                re.CompareStatus = DirectoryCompareStatus.Newer;
            }
        }

        foreach (var re in remoteEntries)
        {
            if (re.IsParentEntry) continue;
            if (!localByName.ContainsKey(re.Name))
            {
                re.CompareStatus = DirectoryCompareStatus.OnlyRemote;
            }
        }
    }
}
