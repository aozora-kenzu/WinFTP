using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using WinFTP.Models;
using WinFTP.Services;

namespace WinFTP.Views;

// Jendela terminal SSH portabel interaktif langsung (tanpa kotak input terpisah, mirip Bitvise / Windows Terminal)
public partial class SshTerminalWindow : Window
{
    private readonly SiteProfile _profile;
    private readonly string _password;
    private readonly string _passphrase;
    private readonly string _initialDir;
    private readonly Func<string>? _getCurrentRemoteDir;
    private readonly SshTerminalService _terminal;
    private readonly TerminalBuffer _buffer = new();
    private bool _isConnecting;
    private bool _isClosing;

    public SshTerminalWindow()
    {
        InitializeComponent();
        _profile = new SiteProfile();
        _password = string.Empty;
        _passphrase = string.Empty;
        _initialDir = "/";
        _terminal = new SshTerminalService();
    }

    public SshTerminalWindow(
        SiteProfile profile,
        string password,
        string passphrase,
        string initialDir,
        KnownHostsService knownHosts,
        HostKeyPromptCallback hostKeyPrompt,
        Func<string>? getCurrentRemoteDir = null)
    {
        InitializeComponent();
        _profile = profile.Clone();
        _password = password;
        _passphrase = passphrase;
        _initialDir = string.IsNullOrWhiteSpace(initialDir) ? "/" : initialDir;
        _getCurrentRemoteDir = getCurrentRemoteDir;
        _terminal = new SshTerminalService(knownHosts, hostKeyPrompt);

        var userLabel = string.IsNullOrWhiteSpace(_profile.Username) ? "ssh" : _profile.Username;
        var endpoint = $"{userLabel}@{_profile.Host}:{_profile.Port}";
        Title = $"{endpoint} — WinFTP Terminal";
        EndpointText.Text = endpoint;
        SubtitleText.Text = $"Interactive SSH console • {_profile.Name} ({endpoint})";

        var canSync = _getCurrentRemoteDir is not null && _profile.Protocol == FtpProtocol.Sftp;
        SyncCwdButton.IsVisible = canSync;
        SyncCwdMenuItem.IsVisible = canSync;

        _terminal.RawOutputReceived += AppendRawOutput;
        _terminal.Disconnected += reason =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_isClosing) return;
                AppendRawOutput($"\r\n[SSH session closed: {reason}]\r\n");
                UpdateConnectionUi(connected: false, connecting: false);
            });
        };

        OutputBox.AddHandler(TextInputEvent, OnTerminalTextInput, RoutingStrategies.Tunnel);
        OutputBox.AddHandler(KeyDownEvent, OnTerminalKeyDown, RoutingStrategies.Tunnel);

        PropertyChanged += OnWindowPropertyChanged;
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        UpdateWindowChromeState();
        OutputBox.Focus();
        await ConnectAsync();
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        _isClosing = true;
        await _terminal.DisposeAsync();
    }

    private async Task ConnectAsync()
    {
        if (_isConnecting || _isClosing)
            return;

        _isConnecting = true;
        UpdateConnectionUi(connected: false, connecting: true);
        AppendRawOutput($"[Connecting to {_profile.Username}@{_profile.Host}:{_profile.Port}...]\r\n");

        try
        {
            await _terminal.ConnectAsync(_profile, _password, _passphrase, _initialDir);
            UpdateConnectionUi(connected: true, connecting: false);
            OutputBox.Focus();
        }
        catch (Exception ex)
        {
            AppendRawOutput($"[Connection failed: {ex.Message}]\r\n");
            UpdateConnectionUi(connected: false, connecting: false);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    private void UpdateConnectionUi(bool connected, bool connecting)
    {
        if (connecting)
        {
            StatusLabel.Text = "CONNECTING...";
            StatusLabel.Foreground = new SolidColorBrush(Color.Parse("#d29922"));
            StatusDot.Background = new SolidColorBrush(Color.Parse("#d29922"));
        }
        else if (connected)
        {
            StatusLabel.Text = "CONNECTED";
            StatusLabel.Foreground = new SolidColorBrush(Color.Parse("#3fb950"));
            StatusDot.Background = new SolidColorBrush(Color.Parse("#3fb950"));
        }
        else
        {
            StatusLabel.Text = "DISCONNECTED";
            StatusLabel.Foreground = new SolidColorBrush(Color.Parse("#f85149"));
            StatusDot.Background = new SolidColorBrush(Color.Parse("#f85149"));
        }

        ReconnectButton.IsVisible = !connected && !connecting;
        InterruptButton.IsEnabled = connected;
        SyncCwdButton.IsEnabled = connected;
    }

    private void AppendRawOutput(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
            return;

        void Apply()
        {
            _buffer.Append(chunk);
            var text = _buffer.GetText();
            OutputBox.Text = text;
            OutputBox.CaretIndex = Math.Clamp(_buffer.GetCaretIndex(), 0, text.Length);
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    private async void OnTerminalTextInput(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
            return;

        e.Handled = true;
        if (!_terminal.IsConnected)
            return;

        // Hapus seleksi teks sebelum mengetik langsung ke PTY
        OutputBox.ClearSelection();
        await _terminal.SendRawAsync(e.Text);
    }

    private async void OnTerminalKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // Paste: Ctrl+V, Ctrl+Shift+V, atau Shift+Insert
        if ((ctrl && e.Key == Key.V) || (shift && !ctrl && e.Key == Key.Insert))
        {
            e.Handled = true;
            await PasteFromClipboardAsync();
            return;
        }

        // Copy eksplisit: Ctrl+Shift+C atau Ctrl+Insert
        if ((ctrl && shift && e.Key == Key.C) || (ctrl && !shift && e.Key == Key.Insert))
        {
            e.Handled = true;
            await CopySelectionAsync();
            return;
        }

        // Select All: Ctrl+Shift+A
        if (ctrl && shift && e.Key == Key.A)
        {
            e.Handled = true;
            OutputBox.SelectAll();
            return;
        }

        // Smart Ctrl+C: salin jika ada teks terseleksi, jika tidak kirim SIGINT (\x03)
        if (ctrl && !shift && !alt && e.Key == Key.C)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(OutputBox.SelectedText))
            {
                await CopySelectionAsync();
                OutputBox.ClearSelection();
            }
            else if (_terminal.IsConnected)
            {
                await _terminal.SendInterruptAsync();
            }
            return;
        }

        if (!_terminal.IsConnected)
            return;

        // Kode kontrol Ctrl+A .. Ctrl+Z (mis. Ctrl+D EOF, Ctrl+L clear, Ctrl+A/E readline, Ctrl+Z suspend)
        if (ctrl && !alt && e.Key is >= Key.A and <= Key.Z)
        {
            e.Handled = true;
            var controlCode = (char)(e.Key - Key.A + 1);
            if (e.Key == Key.L)
                ClearBufferUi();
            await _terminal.SendRawAsync(controlCode.ToString());
            return;
        }

        // Pemetaan tombol khusus terminal VT100/xterm
        var sequence = e.Key switch
        {
            Key.Enter => "\r",
            Key.Back => "\x7F",
            Key.Tab => "\t",
            Key.Escape => "\x1B",
            Key.Up => "\x1B[A",
            Key.Down => "\x1B[B",
            Key.Right => "\x1B[C",
            Key.Left => "\x1B[D",
            Key.Home => "\x1B[H",
            Key.End => "\x1B[F",
            Key.Delete => "\x1B[3~",
            Key.PageUp => "\x1B[5~",
            Key.PageDown => "\x1B[6~",
            _ => null
        };

        if (sequence is not null)
        {
            e.Handled = true;
            OutputBox.ClearSelection();
            await _terminal.SendRawAsync(sequence);
        }
    }

    private async Task CopySelectionAsync()
    {
        if (Clipboard is null)
            return;

        var selected = OutputBox.SelectedText;
        var payload = !string.IsNullOrEmpty(selected) ? selected : (OutputBox.Text ?? string.Empty);
        if (!string.IsNullOrEmpty(payload))
            await Clipboard.SetTextAsync(payload);
    }

    private async Task PasteFromClipboardAsync()
    {
        if (Clipboard is null || !_terminal.IsConnected)
            return;

        var text = await Clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text))
            return;

        OutputBox.ClearSelection();
        var normalized = text.Replace("\r\n", "\r").Replace("\n", "\r");
        await _terminal.SendRawAsync(normalized);
        OutputBox.Focus();
    }

    private void ClearBufferUi()
    {
        _buffer.Clear();
        OutputBox.Text = string.Empty;
        OutputBox.CaretIndex = 0;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
            UpdateWindowChromeState();
    }

    private void UpdateWindowChromeState()
    {
        var isMax = WindowState == WindowState.Maximized;
        RootBorder.Padding = isMax ? OffScreenMargin : new Thickness(0);
        RootBorder.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
        MaxRestoreIcon.NameIcon = isMax ? "copy" : "square";
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.Source is Control c && IsInsideButton(c))
            return;

        BeginMoveDrag(e);
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control c && IsInsideButton(c))
            return;

        ToggleMaximizeRestore();
    }

    private static bool IsInsideButton(Control control)
    {
        Control? current = control;
        while (current is not null)
        {
            if (current is Button)
                return true;
            current = current.Parent as Control;
        }
        return false;
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximizeRestore();
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnReconnectClick(object? sender, RoutedEventArgs e) => await ConnectAsync();

    private async void OnSyncCwdClick(object? sender, RoutedEventArgs e)
    {
        if (!_terminal.IsConnected || _getCurrentRemoteDir is null)
            return;

        try
        {
            var dir = _getCurrentRemoteDir();
            await _terminal.SyncDirectoryAsync(dir);
            OutputBox.Focus();
        }
        catch (Exception ex)
        {
            AppendRawOutput($"\r\n[Sync CWD error: {ex.Message}]\r\n");
        }
    }

    private async void OnInterruptClick(object? sender, RoutedEventArgs e)
    {
        if (!_terminal.IsConnected) return;
        await _terminal.SendInterruptAsync();
        OutputBox.Focus();
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        await CopySelectionAsync();
        OutputBox.Focus();
    }

    private async void OnPasteClick(object? sender, RoutedEventArgs e)
    {
        await PasteFromClipboardAsync();
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        OutputBox.SelectAll();
        OutputBox.Focus();
    }

    private async void OnClearClick(object? sender, RoutedEventArgs e)
    {
        ClearBufferUi();
        if (_terminal.IsConnected)
            await _terminal.SendRawAsync("\x0C");
        OutputBox.Focus();
    }
}
