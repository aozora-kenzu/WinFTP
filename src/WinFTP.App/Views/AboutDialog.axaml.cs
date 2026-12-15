using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WinFTP.Services;

namespace WinFTP.Views;

// Modal custom frameless untuk informasi aplikasi, cek pembaruan GitHub Releases, dan Update & Restart portable
public partial class AboutDialog : Window
{
    private readonly AppUpdateService? _updater;
    private UpdateCheckResult? _latestResult;
    private Func<UpdateCheckResult, Task>? _applyUpdateHandler;
    private bool _checking;
    private bool _applying;

    public AboutDialog()
    {
        InitializeComponent();
    }

    public AboutDialog(
        string portableDataPath,
        AppUpdateService updater,
        UpdateCheckResult? initialResult,
        Func<UpdateCheckResult, Task> applyUpdateHandler)
        : this()
    {
        _updater = updater;
        _latestResult = initialResult;
        _applyUpdateHandler = applyUpdateHandler;

        VersionBadgeText.Text = $"{updater.CurrentVersion} Portable";
        VersionRowText.Text = updater.CurrentVersion;
        AppFolderText.Text = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        DataPathText.Text = portableDataPath;

        if (_latestResult is not null)
            RenderUpdateState(_latestResult);
        else
            UpdateStatusText.Text = $"WinFTP {updater.CurrentVersion} • Ready to check GitHub Releases";
    }

    private void RenderUpdateState(UpdateCheckResult res)
    {
        var suffix = string.IsNullOrWhiteSpace(res.CheckedAt) ? "" : $" • Checked {res.CheckedAt}";
        UpdateStatusText.Text = $"{res.Message}{suffix}";

        if (res.Status == "error")
        {
            UpdateStatusText.Foreground = new SolidColorBrush(Color.Parse("#f85149"));
            UpdateCard.BorderBrush = new SolidColorBrush(Color.Parse("#30363d"));
        }
        else if (res.UpdateAvailable)
        {
            UpdateStatusText.Foreground = new SolidColorBrush(Color.Parse("#3fb950"));
            UpdateCard.BorderBrush = new SolidColorBrush(Color.Parse("#58a6ff"));
        }
        else
        {
            UpdateStatusText.Foreground = new SolidColorBrush(Color.Parse("#8b949e"));
            UpdateCard.BorderBrush = new SolidColorBrush(Color.Parse("#30363d"));
        }

        var canAutoUpdate = res.UpdateAvailable &&
                            !string.IsNullOrWhiteSpace(res.AssetUrl) &&
                            !string.IsNullOrWhiteSpace(res.ChecksumUrl);
        ApplyUpdateButton.IsVisible = canAutoUpdate;
        OpenReleaseButton.IsVisible = res.UpdateAvailable && !canAutoUpdate;
    }

    private async void OnCheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_updater is null || _checking || _applying)
            return;

        _checking = true;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "Checking...";
        UpdateStatusText.Text = "Checking GitHub Releases...";
        try
        {
            _latestResult = await _updater.CheckForUpdateAsync();
            RenderUpdateState(_latestResult);
        }
        finally
        {
            _checking = false;
            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = "Check Update";
        }
    }

    private async void OnApplyUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_latestResult is null || _applyUpdateHandler is null || _applying)
            return;

        _applying = true;
        CheckUpdateButton.IsEnabled = false;
        ApplyUpdateButton.IsEnabled = false;
        ApplyUpdateButton.Content = "Updating...";
        UpdateProgressBar.IsVisible = true;
        UpdateProgressBar.IsIndeterminate = true;
        UpdateStatusText.Text = "Downloading update package...";

        try
        {
            await _applyUpdateHandler(_latestResult);
        }
        catch (Exception ex)
        {
            _applying = false;
            CheckUpdateButton.IsEnabled = true;
            ApplyUpdateButton.IsEnabled = true;
            ApplyUpdateButton.Content = "Update & Restart";
            UpdateProgressBar.IsVisible = false;
            UpdateStatusText.Text = $"Update failed: {ex.Message}";
            UpdateStatusText.Foreground = new SolidColorBrush(Color.Parse("#f85149"));
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !_applying)
            Close();
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Abaikan jika browser default tidak tersedia
        }
    }

    private void OnOpenReleaseClick(object? sender, RoutedEventArgs e)
        => OpenUrl(_latestResult?.ReleaseUrl ?? AppUpdateService.RepoUrl + "/releases");

    private void OnOpenGitHubClick(object? sender, RoutedEventArgs e)
        => OpenUrl("https://github.com/aozora-kenzu");

    private void OnOpenTelegramClick(object? sender, RoutedEventArgs e)
        => OpenUrl("https://t.me/AozoraKZ");

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        if (!_applying)
            Close();
    }
}
