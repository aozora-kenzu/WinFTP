using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using WinFTP.Models;

namespace WinFTP.Views;

// Modal custom properti detail file/folder lokal maupun remote
public partial class PropertiesDialog : Window
{
    private readonly string _fullPath = string.Empty;

    public PropertiesDialog()
    {
        InitializeComponent();
    }

    public PropertiesDialog(FileEntry entry, bool isRemote)
        : this()
    {
        _fullPath = entry.FullPath;
        LocationText.Text = isRemote ? "Remote Server" : "Local Windows Filesystem";
        NameText.Text = entry.Name;
        PathText.Text = entry.FullPath;
        TypeText.Text = entry.IsDirectory
            ? "Directory"
            : (entry.IsSymbolicLink ? "Symbolic Link" : "File");
        SizeText.Text = entry.IsDirectory
            ? "—"
            : $"{FileEntry.FormatBytes(entry.Size)} ({entry.Size:N0} bytes)";
        ModifiedText.Text = entry.Modified == DateTime.MinValue
            ? "—"
            : entry.Modified.ToString("yyyy-MM-dd HH:mm:ss");
        var octalPart = string.IsNullOrWhiteSpace(entry.ModeOctal) ? "" : $" ({entry.ModeOctal})";
        PermissionsText.Text = $"{entry.Permissions}{octalPart}";
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
            Close();
    }

    private async void OnCopyPathClick(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not null && !string.IsNullOrEmpty(_fullPath))
            await Clipboard.SetTextAsync(_fullPath);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
