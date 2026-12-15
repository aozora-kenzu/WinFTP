using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WinFTP.Models;

namespace WinFTP.Views;

// Modal custom frameless editor profil situs (FTP / FTPS / SFTP / SSH) tanpa dialog bawaan OS
public partial class SiteEditorDialog : Window
{
    private readonly SiteProfile _profile;
    private bool _passwordVisible;

    public SiteEditorDialog()
    {
        InitializeComponent();
        _profile = new SiteProfile();
        ProtocolBox.ItemsSource = Enum.GetValues<FtpProtocol>();
        ColorBox.SelectedIndex = 0;
    }

    public SiteEditorDialog(SiteProfile profile, string password, string passphrase)
        : this()
    {
        _profile = profile.Clone();
        NameBox.Text = _profile.Name;
        GroupBox.Text = _profile.Group;
        SelectColorTag(_profile.SafeColor);
        ProtocolBox.SelectedItem = _profile.Protocol;
        HostBox.Text = _profile.Host;
        PortBox.Text = _profile.Port.ToString();
        UserBox.Text = _profile.Username;
        PasswordBox.Text = password;
        KeyPathBox.Text = _profile.PrivateKeyPath;
        PassphraseBox.Text = passphrase;
        LocalPathBox.Text = _profile.DefaultLocalPath;
        RemotePathBox.Text = string.IsNullOrWhiteSpace(_profile.DefaultRemotePath) ? "/" : _profile.DefaultRemotePath;
        PassiveCheck.IsChecked = _profile.PassiveMode;
        AcceptCertCheck.IsChecked = _profile.AcceptAnyCertificate;
        TimeoutBox.Text = (_profile.TimeoutSec <= 0 ? 15 : _profile.TimeoutSec).ToString();

        UpdateProtocolPanels(_profile.Protocol);
    }

    private void SelectColorTag(string hex)
    {
        for (var i = 0; i < ColorBox.Items.Count; i++)
        {
            if (ColorBox.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), hex, StringComparison.OrdinalIgnoreCase))
            {
                ColorBox.SelectedIndex = i;
                return;
            }
        }
        ColorBox.SelectedIndex = 0;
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
            Close(null);
    }

    private void OnProtocolChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ProtocolBox.SelectedItem is FtpProtocol protocol)
        {
            PortBox.Text = SiteProfile.GetDefaultPort(protocol).ToString();
            UpdateProtocolPanels(protocol);
        }
    }

    private void UpdateProtocolPanels(FtpProtocol protocol)
    {
        var isSshBased = protocol is FtpProtocol.Sftp or FtpProtocol.Ssh;
        SshKeyPanel.IsVisible = isSshBased;
        PassiveCheck.IsEnabled = !isSshBased;
        AcceptCertCheck.IsEnabled = protocol is FtpProtocol.FtpsExplicit or FtpProtocol.FtpsImplicit;
    }

    private void OnTogglePasswordClick(object? sender, RoutedEventArgs e)
    {
        _passwordVisible = !_passwordVisible;
        PasswordBox.PasswordChar = _passwordVisible ? '\0' : '•';
        PasswordEyeIcon.NameIcon = _passwordVisible ? "eye-off" : "eye";
    }

    // Pindai kunci privat di direktori ~/.ssh milik user secara in-app tanpa dialog file OS
    private void OnScanSshKeysClick(object? sender, RoutedEventArgs e)
    {
        var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        if (!Directory.Exists(sshDir))
        {
            ValidationLabel.Text = "No ~/.ssh folder found. Type the full key path manually.";
            ValidationLabel.IsVisible = true;
            return;
        }

        var keys = Directory.EnumerateFiles(sshDir)
            .Where(f =>
            {
                var name = Path.GetFileName(f);
                return !name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("known_hosts", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("known_hosts.old", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("config", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("authorized_keys", StringComparison.OrdinalIgnoreCase);
            })
            .Select(f => "~/.ssh/" + Path.GetFileName(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (keys.Count == 0)
        {
            ValidationLabel.Text = "No private keys detected in ~/.ssh.";
            ValidationLabel.IsVisible = true;
            return;
        }

        ValidationLabel.IsVisible = false;
        DetectedKeysBox.ItemsSource = keys;
        DetectedKeysBox.IsVisible = true;
        DetectedKeysBox.SelectedIndex = 0;
        KeyPathBox.Text = keys[0];
    }

    private void OnDetectedKeySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DetectedKeysBox.SelectedItem is string keyPath && !string.IsNullOrWhiteSpace(keyPath))
            KeyPathBox.Text = keyPath;
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var host = (HostBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            ValidationLabel.Text = "Host address is required.";
            ValidationLabel.IsVisible = true;
            return;
        }

        var protocol = ProtocolBox.SelectedItem is FtpProtocol p ? p : FtpProtocol.Sftp;
        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
            port = SiteProfile.GetDefaultPort(protocol);

        if (!int.TryParse(TimeoutBox.Text, out var timeoutSec) || timeoutSec is < 5 or > 120)
            timeoutSec = 15;

        _profile.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? host : NameBox.Text.Trim();
        _profile.Group = string.IsNullOrWhiteSpace(GroupBox.Text) ? "General" : GroupBox.Text.Trim();
        _profile.Color = (ColorBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "#58a6ff";
        _profile.Protocol = protocol;
        _profile.Host = host;
        _profile.Port = port;
        _profile.Username = (UserBox.Text ?? string.Empty).Trim();
        _profile.PrivateKeyPath = (KeyPathBox.Text ?? string.Empty).Trim();
        _profile.DefaultLocalPath = (LocalPathBox.Text ?? string.Empty).Trim();
        _profile.DefaultRemotePath = string.IsNullOrWhiteSpace(RemotePathBox.Text) ? "/" : RemotePathBox.Text.Trim();
        _profile.PassiveMode = PassiveCheck.IsChecked ?? true;
        _profile.AcceptAnyCertificate = AcceptCertCheck.IsChecked ?? false;
        _profile.TimeoutSec = timeoutSec;

        Close((_profile, PasswordBox.Text ?? string.Empty, PassphraseBox.Text ?? string.Empty));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
