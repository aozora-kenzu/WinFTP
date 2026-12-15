using CommunityToolkit.Mvvm.ComponentModel;

namespace WinFTP.Models;

// Status perbandingan direktori antara panel Lokal dan Remote
public enum DirectoryCompareStatus
{
    None,
    Same,
    OnlyLocal,
    OnlyRemote,
    Newer,
    Older,
    SizeDiff
}

// Representasi item file atau folder pada panel Lokal maupun Remote
public sealed partial class FileEntry : ObservableObject
{
    private static readonly HashSet<string> EditableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "md", "markdown", "json", "jsonc", "yaml", "yml", "toml", "ini", "cfg", "conf", "env",
        "xml", "html", "htm", "css", "scss", "less", "js", "jsx", "mjs", "cjs", "ts", "tsx",
        "go", "rs", "py", "rb", "php", "java", "c", "h", "cpp", "hpp", "cs", "axaml", "xaml", "csproj",
        "sh", "bash", "zsh", "ps1", "bat", "cmd", "sql", "log", "csv", "tsv", "gitignore", "htaccess",
        "dockerfile", "makefile", "properties", "service", "nginx", "caddyfile"
    };

    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public bool IsParentEntry { get; init; }
    public bool IsSymbolicLink { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public string Permissions { get; init; } = string.Empty;
    public string ModeOctal { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;

    [ObservableProperty]
    private DirectoryCompareStatus _compareStatus = DirectoryCompareStatus.None;

    public bool HasCompareBadge => CompareStatus is not (DirectoryCompareStatus.None or DirectoryCompareStatus.Same);

    public string CompareBadgeText => CompareStatus switch
    {
        DirectoryCompareStatus.OnlyLocal => "LOCAL",
        DirectoryCompareStatus.OnlyRemote => "REMOTE",
        DirectoryCompareStatus.Newer => "NEWER",
        DirectoryCompareStatus.Older => "OLDER",
        DirectoryCompareStatus.SizeDiff => "DIFF",
        _ => string.Empty
    };

    public string CompareBadgeColor => CompareStatus switch
    {
        DirectoryCompareStatus.OnlyLocal => "#58a6ff",
        DirectoryCompareStatus.OnlyRemote => "#58a6ff",
        DirectoryCompareStatus.Newer => "#3fb950",
        DirectoryCompareStatus.Older => "#d29922",
        DirectoryCompareStatus.SizeDiff => "#f85149",
        _ => "#8b949e"
    };

    public string CompareBadgeBg => CompareStatus switch
    {
        DirectoryCompareStatus.OnlyLocal => "#2458a6ff",
        DirectoryCompareStatus.OnlyRemote => "#2458a6ff",
        DirectoryCompareStatus.Newer => "#243fb950",
        DirectoryCompareStatus.Older => "#24d29922",
        DirectoryCompareStatus.SizeDiff => "#24f85149",
        _ => "Transparent"
    };

    partial void OnCompareStatusChanged(DirectoryCompareStatus value)
    {
        OnPropertyChanged(nameof(HasCompareBadge));
        OnPropertyChanged(nameof(CompareBadgeText));
        OnPropertyChanged(nameof(CompareBadgeColor));
        OnPropertyChanged(nameof(CompareBadgeBg));
    }

    public string SizeDisplay => IsDirectory
        ? (IsParentEntry ? "" : "<DIR>")
        : FormatBytes(Size);

    public string ModifiedDisplay => IsParentEntry || Modified == DateTime.MinValue
        ? ""
        : Modified.ToString("yyyy-MM-dd HH:mm");

    public string IconName
    {
        get
        {
            if (IsParentEntry) return "arrow-up";
            if (IsDirectory) return "folder";
            var ext = Extension.ToLowerInvariant();
            return ext switch
            {
                ".zip" or ".tar" or ".gz" or ".7z" or ".rar" or ".bz2" => "file-zip",
                ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".ico" or ".bmp" => "photo",
                ".cs" or ".axaml" or ".xaml" or ".xml" or ".json" or ".js" or ".ts" or ".html" or ".css" or ".php" or ".py" or ".sh" or ".yml" or ".yaml" or ".sql" or ".md" or ".csproj" or ".go" or ".rs" or ".env" or ".conf" or ".ini" => "file-code",
                _ => "file"
            };
        }
    }

    public string IconColor => IsParentEntry
        ? "#8b949e"
        : IsDirectory
            ? "#58a6ff"
            : IconName switch
            {
                "file-zip" => "#d29922",
                "photo" => "#bc8cff",
                "file-code" => "#3fb950",
                _ => "#8b949e"
            };

    public bool CanQuickEdit => !IsDirectory && !IsParentEntry && IsTextEditable(Name, Size);

    public static bool IsTextEditable(string fileName, long size)
    {
        const long maxEditBytes = 2L * 1024 * 1024;
        if (string.IsNullOrWhiteSpace(fileName) || size > maxEditBytes || size < 0)
            return false;

        var lower = fileName.ToLowerInvariant();
        if (EditableExtensions.Contains(lower) ||
            lower.StartsWith(".env", StringComparison.Ordinal) ||
            lower.StartsWith(".ht", StringComparison.Ordinal) ||
            lower is ".gitignore" or ".editorconfig" or ".dockerignore")
        {
            return true;
        }

        var dot = lower.LastIndexOf('.');
        if (dot < 0)
            return size <= 256 * 1024;

        var ext = lower[(dot + 1)..];
        return EditableExtensions.Contains(ext);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{value:0.##} {units[idx]}";
    }
}
