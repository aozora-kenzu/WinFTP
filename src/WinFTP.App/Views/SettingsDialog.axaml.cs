using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WinFTP.Models;
using WinFTP.Services;

namespace WinFTP.Views;

// Modal custom pengaturan aplikasi, keamanan Master Password vault, Known Hosts TOFU, dan Import/Export
public partial class SettingsDialog : Window
{
    private readonly AppSettings _settings;
    private readonly CredentialProtector? _protector;
    private readonly KnownHostsService? _knownHosts;
    private readonly Func<bool, string>? _exportFunc;
    private readonly Func<string, int>? _importFunc;

    public bool SettingsSaved { get; private set; }
    public bool VaultChanged { get; private set; }

    public SettingsDialog()
    {
        InitializeComponent();
        _settings = new AppSettings();
    }

    public SettingsDialog(
        AppSettings currentSettings,
        CredentialProtector protector,
        KnownHostsService knownHosts,
        Func<bool, string> exportFunc,
        Func<string, int> importFunc)
        : this()
    {
        _settings = currentSettings.Clone();
        _protector = protector;
        _knownHosts = knownHosts;
        _exportFunc = exportFunc;
        _importFunc = importFunc;

        LayoutBox.SelectedIndex = _settings.DefaultLayout == "remote" ? 1 : 0;
        MaxConcurrentBox.Text = _settings.MaxConcurrentTransfers.ToString();
        ConflictPolicyBox.SelectedIndex = _settings.DefaultConflictAction switch
        {
            "overwrite_newer" => 1,
            "overwrite" => 2,
            "skip" => 3,
            _ => 0
        };
        KeepAliveBox.Text = _settings.KeepAliveSeconds.ToString();
        EditorTabSizeBox.Text = _settings.EditorTabSize.ToString();
        DataDirReadOnlyBox.Text = protector.DataDirectory;

        ShowHiddenCheck.IsChecked = _settings.ShowHiddenFiles;
        ConfirmDeleteCheck.IsChecked = _settings.ConfirmDelete;
        EditorWrapCheck.IsChecked = _settings.EditorWordWrap;
        AutoUpdateCheck.IsChecked = _settings.AutoCheckUpdates;

        RefreshVaultPanel();
        RefreshKnownHostsList();
    }

    public AppSettings GetUpdatedSettings() => _settings;

    private void RefreshVaultPanel()
    {
        if (_protector is null) return;
        VaultPathText.Text = $"Location: {_protector.DataDirectory}";
        VaultModeText.Text = _protector.IsMasterPasswordEnabled
            ? (_protector.IsLocked ? "AES-256-GCM + Master Password (LOCKED)" : "AES-256-GCM + Master Password (Unlocked)")
            : "AES-256-GCM + Windows DPAPI (Automatic Portable Key)";

        VaultLockedNotice.IsVisible = _protector.IsLocked;
        EnableMasterPanel.IsVisible = !_protector.IsLocked && !_protector.IsMasterPasswordEnabled;
        ManageMasterPanel.IsVisible = !_protector.IsLocked && _protector.IsMasterPasswordEnabled;
    }

    private void RefreshKnownHostsList()
    {
        if (_knownHosts is null) return;
        var list = _knownHosts.List();
        KnownHostsListBox.ItemsSource = list;
        KnownHostsTab.Header = $"Known Hosts ({list.Count})";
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
            Close(false);
    }

    private void OnSaveGeneralClick(object? sender, RoutedEventArgs e)
    {
        _settings.DefaultLayout = (LayoutBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dual";
        if (int.TryParse(MaxConcurrentBox.Text, out var maxConc))
            _settings.MaxConcurrentTransfers = maxConc;
        _settings.DefaultConflictAction = (ConflictPolicyBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ask";
        if (int.TryParse(KeepAliveBox.Text, out var keepAlive))
            _settings.KeepAliveSeconds = keepAlive;
        if (int.TryParse(EditorTabSizeBox.Text, out var tabSize))
            _settings.EditorTabSize = tabSize;

        _settings.ShowHiddenFiles = ShowHiddenCheck.IsChecked == true;
        _settings.ConfirmDelete = ConfirmDeleteCheck.IsChecked == true;
        _settings.EditorWordWrap = EditorWrapCheck.IsChecked == true;
        _settings.AutoCheckUpdates = AutoUpdateCheck.IsChecked == true;
        _settings.Sanitize();

        SettingsSaved = true;
        Close(true);
    }

    private void OnEnableMasterClick(object? sender, RoutedEventArgs e)
    {
        if (_protector is null) return;
        try
        {
            _protector.SetMasterPassword(SetMasterPasswordBox.Text ?? string.Empty);
            SetMasterPasswordBox.Text = string.Empty;
            VaultChanged = true;
            RefreshVaultPanel();
            ShowSecurityStatus("Master password enabled on portable vault.", isError: false);
        }
        catch (Exception ex)
        {
            ShowSecurityStatus(ex.Message, isError: true);
        }
    }

    private void OnChangeMasterClick(object? sender, RoutedEventArgs e)
    {
        if (_protector is null) return;
        try
        {
            _protector.ChangeMasterPassword(OldMasterPasswordBox.Text ?? string.Empty, NewMasterPasswordBox.Text ?? string.Empty);
            OldMasterPasswordBox.Text = string.Empty;
            NewMasterPasswordBox.Text = string.Empty;
            VaultChanged = true;
            RefreshVaultPanel();
            ShowSecurityStatus("Master password updated successfully.", isError: false);
        }
        catch (Exception ex)
        {
            ShowSecurityStatus(ex.Message, isError: true);
        }
    }

    private void OnRemoveMasterClick(object? sender, RoutedEventArgs e)
    {
        if (_protector is null) return;
        try
        {
            _protector.RemoveMasterPassword(OldMasterPasswordBox.Text ?? string.Empty);
            OldMasterPasswordBox.Text = string.Empty;
            NewMasterPasswordBox.Text = string.Empty;
            VaultChanged = true;
            RefreshVaultPanel();
            ShowSecurityStatus("Master password removed (reverted to DPAPI automatic key).", isError: false);
        }
        catch (Exception ex)
        {
            ShowSecurityStatus(ex.Message, isError: true);
        }
    }

    private void ShowSecurityStatus(string message, bool isError)
    {
        SecurityFeedbackText.Text = message;
        SecurityFeedbackText.Foreground = new SolidColorBrush(Color.Parse(isError ? "#f85149" : "#3fb950"));
        SecurityFeedbackText.IsVisible = true;
    }

    private void OnRemoveKnownHostClick(object? sender, RoutedEventArgs e)
    {
        if (_knownHosts is null) return;
        if (sender is Button { Tag: string hostPort } && !string.IsNullOrWhiteSpace(hostPort))
        {
            _knownHosts.Remove(hostPort);
            RefreshKnownHostsList();
        }
    }

    private void OnExportSitesClick(object? sender, RoutedEventArgs e)
    {
        if (_exportFunc is null) return;
        try
        {
            var outPath = _exportFunc(ExportSecretsCheck.IsChecked == true);
            BackupFeedbackText.Text = $"Exported server profiles to: {outPath}";
            BackupFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#3fb950"));
            BackupFeedbackText.IsVisible = true;
        }
        catch (Exception ex)
        {
            BackupFeedbackText.Text = $"Export failed: {ex.Message}";
            BackupFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#f85149"));
            BackupFeedbackText.IsVisible = true;
        }
    }

    private void OnImportSitesClick(object? sender, RoutedEventArgs e)
    {
        if (_importFunc is null) return;
        try
        {
            var count = _importFunc(ImportJsonBox.Text ?? string.Empty);
            VaultChanged = true;
            BackupFeedbackText.Text = $"Successfully imported {count} server profile(s) into portable vault.";
            BackupFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#3fb950"));
            BackupFeedbackText.IsVisible = true;
        }
        catch (Exception ex)
        {
            BackupFeedbackText.Text = $"Import failed: {ex.Message}";
            BackupFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#f85149"));
            BackupFeedbackText.IsVisible = true;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close(SettingsSaved || VaultChanged);
}
