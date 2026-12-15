using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using WinFTP.Models;

namespace WinFTP.Services;

// Layanan penjelajahan dan manajemen file lokal (Windows/cross-platform)
public sealed class LocalFileService
{
    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };
    public IReadOnlyList<string> GetAvailableDrives()
    {
        try
        {
            return DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => d.RootDirectory.FullName)
                .ToList();
        }
        catch
        {
            return [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)];
        }
    }

    public string NormalizeOrFallback(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            return Path.GetFullPath(path);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Directory.Exists(home))
            return home;

        return AppContext.BaseDirectory;
    }

    public List<FileEntry> ListDirectory(string path, bool showHidden = true)
    {
        var fullPath = NormalizeOrFallback(path);
        var entries = new List<FileEntry>();

        var parent = Directory.GetParent(fullPath);
        if (parent is not null)
        {
            entries.Add(new FileEntry
            {
                Name = "..",
                FullPath = parent.FullName,
                IsDirectory = true,
                IsParentEntry = true
            });
        }

        var dirInfo = new DirectoryInfo(fullPath);

        foreach (var dir in dirInfo.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!showHidden && (dir.Attributes.HasFlag(FileAttributes.Hidden) || dir.Name.StartsWith('.')))
                continue;

            entries.Add(new FileEntry
            {
                Name = dir.Name,
                FullPath = dir.FullName,
                IsDirectory = true,
                Modified = dir.LastWriteTime,
                Permissions = FormatAttributes(dir.Attributes, isDirectory: true),
                ModeOctal = "0755"
            });
        }

        foreach (var file in dirInfo.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!showHidden && (file.Attributes.HasFlag(FileAttributes.Hidden) || file.Name.StartsWith('.')))
                continue;

            entries.Add(new FileEntry
            {
                Name = file.Name,
                FullPath = file.FullName,
                IsDirectory = false,
                Size = file.Length,
                Modified = file.LastWriteTime,
                Extension = file.Extension,
                Permissions = FormatAttributes(file.Attributes, isDirectory: false),
                ModeOctal = file.Attributes.HasFlag(FileAttributes.ReadOnly) ? "0444" : "0644"
            });
        }

        return entries;
    }

    public void CreateDirectory(string parentPath, string folderName)
    {
        if (!TryValidateLocalName(folderName, out var name, out var error))
            throw new ArgumentException(error, nameof(folderName));

        var target = Path.Combine(parentPath, name);
        Directory.CreateDirectory(target);
    }

    public void CreateEmptyFile(string parentPath, string fileName)
    {
        if (!TryValidateLocalName(fileName, out var name, out var error))
            throw new ArgumentException(error, nameof(fileName));

        Directory.CreateDirectory(parentPath);
        var target = Path.Combine(parentPath, name);
        using var fs = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public string ReadTextFile(string filePath, long maxBytes = 2L * 1024 * 1024)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists)
            throw new FileNotFoundException("Local file not found.", filePath);
        if (fi.Length > maxBytes)
            throw new InvalidOperationException($"File size ({FileEntry.FormatBytes(fi.Length)}) exceeds editor limit ({FileEntry.FormatBytes(maxBytes)}).");

        return File.ReadAllText(filePath, Encoding.UTF8);
    }

    public void WriteTextFile(string filePath, string content)
    {
        File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public void RenameEntry(FileEntry entry, string newName)
    {
        if (!TryValidateLocalName(newName, out var name, out var error))
            throw new ArgumentException(error, nameof(newName));

        var parent = Path.GetDirectoryName(entry.FullPath)
            ?? throw new InvalidOperationException("Cannot determine parent folder.");
        var destination = Path.Combine(parent, name);

        if (entry.IsDirectory)
            Directory.Move(entry.FullPath, destination);
        else
            File.Move(entry.FullPath, destination);
    }

    public void DeleteEntry(FileEntry entry)
    {
        if (entry.IsDirectory)
            Directory.Delete(entry.FullPath, recursive: true);
        else
            File.Delete(entry.FullPath);
    }

    // Kompres satu atau beberapa file/folder lokal menjadi arsip .zip secara aman (menghindari symlink/reparse point & penimpaan tak disengaja)
    public string CompressToZip(string baseDirectory, IEnumerable<FileEntry> entries, string archiveName, bool overwrite = false)
    {
        var baseFull = Path.GetFullPath(baseDirectory);
        var cleanArchiveName = (archiveName ?? string.Empty).Trim();
        if (!cleanArchiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            cleanArchiveName += ".zip";

        if (!TryResolveSafeChildPath(baseFull, cleanArchiveName, out var targetZipPath, out var nameError))
            throw new ArgumentException(nameError, nameof(archiveName));

        if (Directory.Exists(targetZipPath))
            throw new InvalidOperationException($"A directory named \"{cleanArchiveName}\" already exists.");

        if (IsReparsePoint(targetZipPath))
            throw new InvalidOperationException("Target archive path is a symbolic link or reparse point.");

        if (File.Exists(targetZipPath) && !overwrite)
            throw new IOException($"Archive \"{cleanArchiveName}\" already exists.");

        var sourceEntries = entries
            .Where(e => !e.IsParentEntry && !string.IsNullOrWhiteSpace(e.FullPath))
            .ToList();

        if (sourceEntries.Count == 0)
            throw new InvalidOperationException("Select at least one local file or folder to compress.");

        var pathComparer = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var tempZip = $"{targetZipPath}.winftp.part-{Guid.NewGuid():N}";
        try
        {
            using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                var addedEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                void AddDirectoryRecursive(string dirFullPath, string relativePrefix)
                {
                    if (IsReparsePoint(dirFullPath))
                        return;

                    var hasChildren = false;
                    foreach (var subDir in Directory.EnumerateDirectories(dirFullPath).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        if (IsReparsePoint(subDir))
                            continue;

                        hasChildren = true;
                        var childName = Path.GetFileName(subDir);
                        AddDirectoryRecursive(subDir, $"{relativePrefix}/{childName}");
                    }

                    foreach (var file in Directory.EnumerateFiles(dirFullPath).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        var fileFull = Path.GetFullPath(file);
                        if (string.Equals(fileFull, targetZipPath, pathComparer) ||
                            string.Equals(fileFull, tempZip, pathComparer) ||
                            IsReparsePoint(fileFull))
                        {
                            continue;
                        }

                        hasChildren = true;
                        var entryName = $"{relativePrefix}/{Path.GetFileName(fileFull)}";
                        if (addedEntries.Add(entryName))
                            archive.CreateEntryFromFile(fileFull, entryName, CompressionLevel.Optimal);
                    }

                    if (!hasChildren)
                    {
                        var dirEntryName = relativePrefix.EndsWith('/') ? relativePrefix : relativePrefix + "/";
                        if (addedEntries.Add(dirEntryName))
                            archive.CreateEntry(dirEntryName);
                    }
                }

                foreach (var item in sourceEntries)
                {
                    var itemFull = Path.GetFullPath(item.FullPath);
                    if (string.Equals(itemFull, targetZipPath, pathComparer) ||
                        string.Equals(itemFull, tempZip, pathComparer) ||
                        IsReparsePoint(itemFull))
                    {
                        continue;
                    }

                    if (item.IsDirectory)
                    {
                        if (Directory.Exists(itemFull))
                            AddDirectoryRecursive(itemFull, item.Name);
                    }
                    else if (File.Exists(itemFull))
                    {
                        if (addedEntries.Add(item.Name))
                            archive.CreateEntryFromFile(itemFull, item.Name, CompressionLevel.Optimal);
                    }
                }

                if (addedEntries.Count == 0)
                    throw new InvalidOperationException("No eligible files or folders were available to compress.");
            }

            File.Move(tempZip, targetZipPath, overwrite: true);
            return targetZipPath;
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }

    // Ekstrak arsip .zip lokal dengan pre-validasi Zip Slip, nama perangkat Windows, dan pencegahan symlink/reparse point
    public int ExtractZip(string zipFilePath, string destinationDirectory)
    {
        if (string.IsNullOrWhiteSpace(zipFilePath) || !File.Exists(zipFilePath))
            throw new FileNotFoundException("ZIP archive not found.", zipFilePath);

        if (string.IsNullOrWhiteSpace(destinationDirectory))
            throw new ArgumentException("Destination directory is empty.", nameof(destinationDirectory));

        var destRoot = Path.GetFullPath(destinationDirectory);
        if (IsReparsePoint(destRoot))
            throw new InvalidOperationException("Extraction destination directory is a symbolic link or junction.");

        using var archive = ZipFile.OpenRead(zipFilePath);
        var plannedEntries = new List<(ZipArchiveEntry Entry, string TargetPath, bool IsDirectory)>(archive.Entries.Count);

        // Tahap 1: Validasi seluruh entri arsip (fail-closed) sebelum menulis satu byte pun ke disk
        foreach (var entry in archive.Entries)
        {
            var rawName = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(rawName))
                continue;

            if (rawName.StartsWith('/') || Path.IsPathRooted(rawName))
                throw new InvalidOperationException($"Blocked unsafe ZIP entry with rooted path: \"{entry.FullName}\".");

            var isDir = rawName.EndsWith('/') && string.IsNullOrEmpty(entry.Name);
            var trimmed = rawName.TrimEnd('/');
            if (string.IsNullOrEmpty(trimmed))
                continue;

            var segments = trimmed.Split('/', StringSplitOptions.None);
            var currentPath = destRoot;
            foreach (var seg in segments)
            {
                if (!TryValidateRemoteDownloadName(seg, out var segErr))
                    throw new InvalidOperationException($"Blocked unsafe ZIP entry \"{entry.FullName}\": {segErr}");

                currentPath = Path.GetFullPath(Path.Combine(currentPath, seg));
                if (!IsPathWithinDirectory(destRoot, currentPath))
                    throw new InvalidOperationException($"Blocked Zip Slip entry escaping destination: \"{entry.FullName}\".");

                if (!TryEnsureNoReparsePointsWithinBase(destRoot, currentPath, out var repErr))
                    throw new InvalidOperationException($"Blocked ZIP extraction across local link: {repErr}");
            }

            plannedEntries.Add((entry, currentPath, isDir));
        }

        // Tahap 2: Ekstrak seluruh entri yang telah tervalidasi
        Directory.CreateDirectory(destRoot);
        var extractedFiles = 0;

        foreach (var (entry, targetPath, isDir) in plannedEntries)
        {
            if (!TryEnsureNoReparsePointsWithinBase(destRoot, targetPath, out var repErr))
                throw new InvalidOperationException($"Blocked ZIP extraction across local link: {repErr}");

            if (isDir)
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
                Directory.CreateDirectory(parentDir);

            entry.ExtractToFile(targetPath, overwrite: true);
            extractedFiles++;
        }

        return extractedFiles;
    }

    public void RevealInExplorer(string targetPath)
    {
        var clean = Path.GetFullPath(targetPath);
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{clean}\"",
                UseShellExecute = true
            });
        }
        else
        {
            var dir = Directory.Exists(clean) ? clean : (Path.GetDirectoryName(clean) ?? clean);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
    }

    public static string NextUniqueLocalPath(string originalPath, Func<string, bool>? isReserved = null)
    {
        var dir = Path.GetDirectoryName(originalPath) ?? string.Empty;
        var ext = Path.GetExtension(originalPath);
        var baseName = Path.GetFileNameWithoutExtension(originalPath);

        for (var i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{baseName} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && isReserved?.Invoke(candidate) != true)
                return candidate;
        }

        return originalPath;
    }

    public static bool TryValidateLocalName(string? input, out string name, out string error)
    {
        name = input?.Trim() ?? string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            error = "Name is required.";
            return false;
        }

        if (name is "." or ".." ||
            name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '<', '>', ':', '"', '|', '?', '*']) >= 0 ||
            name.IndexOf('\0') >= 0 ||
            name.Any(char.IsControl))
        {
            error = "Name is invalid or contains a path separator, traversal segment, or reserved character.";
            return false;
        }

        return true;
    }

    // Validasi ketat nama item dari server remote untuk unduhan (tolak nama yang berubah saat normalisasi, titik akhir, atau nama perangkat Windows)
    public static bool TryValidateRemoteDownloadName(string? input, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(input))
        {
            error = "Name is required.";
            return false;
        }

        if (!string.Equals(input, input.Trim(), StringComparison.Ordinal))
        {
            error = "Name has leading or trailing whitespace that changes under path normalization.";
            return false;
        }

        if (input.EndsWith('.'))
        {
            error = "Name ends with a trailing dot, which is stripped by Windows and can cause path collisions.";
            return false;
        }

        if (input is "." or ".." ||
            input.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '<', '>', ':', '"', '|', '?', '*']) >= 0 ||
            input.IndexOf('\0') >= 0 ||
            input.Any(char.IsControl))
        {
            error = "Name contains a path separator, traversal segment, or reserved character.";
            return false;
        }

        var dotIndex = input.IndexOf('.');
        var stem = dotIndex >= 0 ? input[..dotIndex] : input;
        if (WindowsReservedNames.Contains(stem))
        {
            error = $"Name \"{input}\" uses a reserved Windows device name.";
            return false;
        }

        return true;
    }

    // Normalisasi path direktori sambil mempertahankan separator akhir untuk root volume (mis. "C:\")
    private static string NormalizeDirectoryPreserveRoot(string directoryPath)
    {
        var full = Path.GetFullPath(directoryPath);
        var root = Path.GetPathRoot(full);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!string.IsNullOrEmpty(root) &&
            string.Equals(
                full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                comparison))
        {
            return root;
        }

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    // Pastikan candidatePath secara kanonis tetap berada di dalam baseDirectory
    public static bool IsPathWithinDirectory(string baseDirectory, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        try
        {
            var baseFull = NormalizeDirectoryPreserveRoot(baseDirectory);
            var candidateFull = NormalizeDirectoryPreserveRoot(candidatePath);

            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (string.Equals(candidateFull, baseFull, comparison))
                return false;

            var baseWithSep = baseFull.EndsWith(Path.DirectorySeparatorChar)
                ? baseFull
                : baseFull + Path.DirectorySeparatorChar;
            return candidateFull.StartsWith(baseWithSep, comparison);
        }
        catch
        {
            return false;
        }
    }

    // Periksa apakah path yang ada merupakan symlink/junction (ReparsePoint)
    public static bool IsReparsePoint(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                return false;

            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true; // Fail-closed jika atribut tidak bisa dibaca
        }
    }

    // Periksa setiap komponen relatif di bawah baseDirectory agar tidak ada symlink/junction yang keluar dari batas folder
    public static bool TryEnsureNoReparsePointsWithinBase(string baseDirectory, string candidatePath, out string error)
    {
        error = string.Empty;
        if (!IsPathWithinDirectory(baseDirectory, candidatePath))
        {
            error = "Target path escapes the allowed base directory.";
            return false;
        }

        try
        {
            var baseFull = NormalizeDirectoryPreserveRoot(baseDirectory);
            var candidateFull = NormalizeDirectoryPreserveRoot(candidatePath);

            var relative = Path.GetRelativePath(baseFull, candidateFull);
            var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

            var current = baseFull;
            foreach (var segment in segments)
            {
                if (segment is "." or "..")
                {
                    error = "Target path contains traversal segments.";
                    return false;
                }

                current = Path.Combine(current, segment);
                if (IsReparsePoint(current))
                {
                    error = $"Local path component \"{current}\" is a symbolic link or junction.";
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to inspect local path components: {ex.Message}";
            return false;
        }
    }

    // Validasi nama item remote dan pastikan path lokal hasil gabungan tetap di bawah folder tujuan tanpa melewati symlink/junction
    public static bool TryResolveSafeChildPath(string baseDirectory, string? childName, out string safeFullPath, out string error)
    {
        safeFullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            error = "Target base directory is empty.";
            return false;
        }

        if (!TryValidateRemoteDownloadName(childName, out error))
            return false;

        try
        {
            var baseFull = Path.GetFullPath(baseDirectory);
            var combined = Path.GetFullPath(Path.Combine(baseFull, childName!));
            if (!IsPathWithinDirectory(baseFull, combined))
            {
                error = $"Path traversal detected for entry \"{childName}\".";
                return false;
            }

            if (!TryEnsureNoReparsePointsWithinBase(baseFull, combined, out error))
                return false;

            safeFullPath = combined;
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Invalid target path: {ex.Message}";
            return false;
        }
    }

    // Guard pertahanan berlapis untuk path tujuan unduhan pada klien FTP/SFTP
    public static string ValidateDownloadTargetPath(string localPath, string? allowedBaseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(localPath))
            throw new ArgumentException("Download target path is empty.", nameof(localPath));

        if (localPath.IndexOf('\0') >= 0 || localPath.Any(char.IsControl))
            throw new ArgumentException("Download target path contains invalid control characters.", nameof(localPath));

        if (!Path.IsPathRooted(localPath))
            throw new ArgumentException("Download target path must be rooted.", nameof(localPath));

        var segments = localPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s is "." or ".."))
            throw new InvalidOperationException("Download target path contains path traversal segments.");

        var fileName = Path.GetFileName(localPath);
        if (!TryValidateRemoteDownloadName(fileName, out var nameError))
            throw new InvalidOperationException($"Unsafe download target file name: {nameError}");

        var full = Path.GetFullPath(localPath);

        if (IsReparsePoint(full))
            throw new InvalidOperationException("Download target file is a symbolic link or reparse point.");

        if (!string.IsNullOrWhiteSpace(allowedBaseDirectory))
        {
            if (!TryEnsureNoReparsePointsWithinBase(allowedBaseDirectory, full, out var baseError))
                throw new InvalidOperationException(baseError);
        }
        else
        {
            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrWhiteSpace(parent) && IsReparsePoint(parent))
                throw new InvalidOperationException("Download target parent directory is a symbolic link or junction.");
        }

        return full;
    }

    private static string FormatAttributes(FileAttributes attr, bool isDirectory)
    {
        var d = isDirectory ? 'd' : '-';
        var r = attr.HasFlag(FileAttributes.ReadOnly) ? 'R' : '-';
        var h = attr.HasFlag(FileAttributes.Hidden) ? 'H' : '-';
        var s = attr.HasFlag(FileAttributes.System) ? 'S' : '-';
        var a = attr.HasFlag(FileAttributes.Archive) ? 'A' : '-';
        return $"{d}{r}{h}{s}{a}";
    }
}
