using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WinFTP.Models;
using WinFTP.ViewModels;

namespace WinFTP.Views;

// Code-behind jendela utama frameless untuk custom header, persistensi window state, drag-and-drop, shortcut & modal custom
public partial class MainWindow : Window
{
    private static readonly DataFormat<string> InternalDragFormat = DataFormat.CreateStringApplicationFormat("x-winftp-internal-drag");
    public double LastNormalWidth { get; private set; } = 1360;
    public double LastNormalHeight { get; private set; } = 840;
    public int? LastNormalX { get; private set; }
    public int? LastNormalY { get; private set; }

    private bool _restoreMaximizedPending;
    private Point? _localDragStart;
    private PointerPressedEventArgs? _localDragPressEvent;
    private Point? _remoteDragStart;
    private PointerPressedEventArgs? _remoteDragPressEvent;
    private string? _activeInternalDragSource;
    private readonly List<SshTerminalWindow> _detachedTerminals = [];

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Opened += OnWindowOpened;
        Closing += OnMainWindowClosing;
        PropertyChanged += OnWindowPropertyChanged;
        PositionChanged += OnWindowPositionChanged;

        AddHandler(KeyDownEvent, OnGlobalPreviewKeyDown, RoutingStrategies.Tunnel);

        LocalListBox.AddHandler(PointerPressedEvent, OnLocalListPointerPressed, RoutingStrategies.Tunnel);
        LocalListBox.AddHandler(PointerMovedEvent, OnLocalListPointerMoved, RoutingStrategies.Tunnel);
        LocalListBox.AddHandler(DragDrop.DragOverEvent, OnLocalDragOver);
        LocalListBox.AddHandler(DragDrop.DropEvent, OnLocalDrop);

        RemoteListBox.AddHandler(PointerPressedEvent, OnRemoteListPointerPressed, RoutingStrategies.Tunnel);
        RemoteListBox.AddHandler(PointerMovedEvent, OnRemoteListPointerMoved, RoutingStrategies.Tunnel);
        RemoteListBox.AddHandler(DragDrop.DragOverEvent, OnRemoteDragOver);
        RemoteListBox.AddHandler(DragDrop.DropEvent, OnRemoteDrop);

        FullTerminalOutputBox.AddHandler(TextInputEvent, OnFullTerminalTextInput, RoutingStrategies.Tunnel);
        FullTerminalOutputBox.AddHandler(KeyDownEvent, OnFullTerminalKeyDown, RoutingStrategies.Tunnel);
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
            return;

        var settings = vm.LoadSavedSettings();
        if (settings.WindowWidth >= 900 && settings.WindowHeight >= 600)
        {
            Width = settings.WindowWidth;
            Height = settings.WindowHeight;
            LastNormalWidth = settings.WindowWidth;
            LastNormalHeight = settings.WindowHeight;
        }

        if (settings.WindowX is { } wx && settings.WindowY is { } wy)
        {
            var targetPos = new PixelPoint(wx, wy);
            var targetScreen = Screens.ScreenFromPoint(targetPos);
            if (targetScreen is not null)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = targetPos;
                LastNormalX = wx;
                LastNormalY = wy;
            }
        }

        _restoreMaximizedPending = settings.IsMaximized;
        vm.RequestAppShutdown = () => Close();

        // Hubungkan seluruh callback modal custom (tanpa dialog bawaan OS)
        vm.PromptInputAsync = async (title, prompt, defaultValue) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new InputDialog(title, prompt, defaultValue, confirmOnly: false);
                return await dialog.ShowDialog<string?>(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.ConfirmActionAsync = async (title, prompt) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new InputDialog(title, prompt, confirmOnly: true);
                var result = await dialog.ShowDialog<string?>(this);
                return result is not null;
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenSiteEditorAsync = async (profile, password, passphrase) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new SiteEditorDialog(profile, password, passphrase);
                return await dialog.ShowDialog<(SiteProfile, string, string)?>(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenAboutDialogAsync = async (dataDir, updater, initialResult, applyHandler) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new AboutDialog(dataDir, updater, initialResult, applyHandler);
                await dialog.ShowDialog(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenChmodDialogAsync = async entry =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new ChmodDialog(entry);
                return await dialog.ShowDialog<(int, bool)?>(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenPropertiesDialogAsync = async (entry, isRemote) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new PropertiesDialog(entry, isRemote);
                await dialog.ShowDialog(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenQuickEditorAsync = async (path, content, isRemote, wordWrap, tabSize, saveCallback) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new QuickEditorDialog(path, content, isRemote, wordWrap, tabSize, saveCallback);
                await dialog.ShowDialog(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.PromptConflictAsync = async req =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new ConflictDialog(req);
                var res = await dialog.ShowDialog<TransferConflictDecision?>(this);
                return res ?? new TransferConflictDecision(ConflictResolutionAction.Skip, false);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.PromptHostKeyAsync = async req =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new HostKeyDialog(req);
                var res = await dialog.ShowDialog<HostKeyPromptDecision?>(this);
                return res ?? new HostKeyPromptDecision(false, false);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.PromptVaultUnlockAsync = async validator =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new VaultUnlockDialog(validator);
                return await dialog.ShowDialog<bool>(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenSettingsDialogAsync = async (cfg, protector, knownHosts, exportFn, importFn) =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new SettingsDialog(cfg, protector, knownHosts, exportFn, importFn);
                var saved = await dialog.ShowDialog<bool>(this);
                return saved && dialog.SettingsSaved ? dialog.GetUpdatedSettings() : null;
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenCommandPaletteAsync = async () =>
        {
            vm.IsModalOpen = true;
            try
            {
                var dialog = new CommandPaletteDialog(vm.BuildCommandPaletteItems());
                await dialog.ShowDialog(this);
            }
            finally
            {
                vm.IsModalOpen = false;
            }
        };

        vm.OpenDetachedTerminalWindow = (profile, password, passphrase, initialDir, knownHosts, hostKeyPrompt, getCurrentDir) =>
        {
            var termWindow = new SshTerminalWindow(
                profile,
                password,
                passphrase,
                initialDir,
                knownHosts,
                hostKeyPrompt,
                getCurrentDir);

            _detachedTerminals.Add(termWindow);
            termWindow.Closed += (_, _) => _detachedTerminals.Remove(termWindow);
            termWindow.Show();
        };

        vm.TerminalOutputUpdated += caretIdx =>
        {
            var len = FullTerminalOutputBox.Text?.Length ?? 0;
            FullTerminalOutputBox.CaretIndex = Math.Clamp(caretIdx, 0, len);
        };

        UpdateExplorerColumns(vm.IsLocalPaneVisible);
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.IsLocalPaneVisible))
                UpdateExplorerColumns(vm.IsLocalPaneVisible);
        };
    }

    private void UpdateExplorerColumns(bool showLocal)
    {
        if (ExplorerGrid.ColumnDefinitions.Count >= 2)
        {
            ExplorerGrid.ColumnDefinitions[0].Width = showLocal
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(0);
            ExplorerGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_restoreMaximizedPending)
        {
            _restoreMaximizedPending = false;
            WindowState = WindowState.Maximized;
        }
        UpdateWindowChromeState();

        if (ViewModel is not null)
            await ViewModel.InitializeStartupAsync();
    }

    private void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        foreach (var termWin in _detachedTerminals.ToList())
        {
            try
            {
                termWin.Close();
            }
            catch
            {
                // Abaikan jika jendela terminal sudah tertutup
            }
        }
        _detachedTerminals.Clear();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            UpdateWindowChromeState();
        }
        else if ((e.Property == BoundsProperty) && WindowState == WindowState.Normal)
        {
            if (Bounds.Width >= 900 && Bounds.Height >= 600)
            {
                LastNormalWidth = Bounds.Width;
                LastNormalHeight = Bounds.Height;
            }
        }
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            LastNormalX = e.Point.X;
            LastNormalY = e.Point.Y;
        }
    }

    // Sesuaikan margin & ikon maximize/restore saat jendela maximized agar tidak terpotong tepi layar Windows
    private void UpdateWindowChromeState()
    {
        var isMax = WindowState == WindowState.Maximized;
        RootBorder.Padding = isMax ? OffScreenMargin : new Thickness(0);
        RootBorder.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
        MaxRestoreIcon.NameIcon = isMax ? "copy" : "square";
    }

    // Global keyboard shortcuts (Ctrl+K, Ctrl+T, Ctrl+W, Ctrl+B, Ctrl+J, Ctrl+`, Ctrl+Shift+D, Ctrl+Shift+C)
    private void OnGlobalPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || vm.IsModalOpen || FullTerminalOutputBox.IsFocused)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && !shift && e.Key == Key.K)
        {
            e.Handled = true;
            vm.ShowCommandPaletteCommand.Execute(null);
        }
        else if (ctrl && !shift && e.Key == Key.T)
        {
            e.Handled = true;
            vm.NewTabCommand.Execute(null);
        }
        else if (ctrl && !shift && e.Key == Key.W)
        {
            e.Handled = true;
            vm.CloseTabCommand.Execute(vm.ActiveTab);
        }
        else if (ctrl && !shift && e.Key == Key.B)
        {
            e.Handled = true;
            vm.ToggleSiteManagerCommand.Execute(null);
        }
        else if (ctrl && !shift && e.Key == Key.J)
        {
            e.Handled = true;
            vm.ToggleBottomPanelCommand.Execute(null);
        }
        else if (ctrl && !shift && e.Key == Key.OemTilde)
        {
            e.Handled = true;
            vm.OpenNewTerminalWindowCommand.Execute(null);
        }
        else if (ctrl && shift && e.Key == Key.D)
        {
            e.Handled = true;
            vm.ToggleLayoutModeCommand.Execute(null);
        }
        else if (ctrl && shift && e.Key == Key.C)
        {
            e.Handled = true;
            vm.ToggleDirectoryCompareCommand.Execute(null);
        }
    }

    // Drag & double-click pada custom titlebar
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

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseWindowClick(object? sender, RoutedEventArgs e) => Close();

    // Multi-Tab strip handlers
    private void OnTabChipPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border { Tag: TabSession tab } && ViewModel is { } vm)
            vm.SelectTabCommand.Execute(tab);
    }

    private void OnCloseTabChipClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: TabSession tab } && ViewModel is { } vm)
            vm.CloseTabCommand.Execute(tab);
    }

    // Site Manager item button handlers
    private void OnOpenSiteNewTabClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: SiteProfile site } && ViewModel is { } vm)
            vm.ConnectSiteInNewTabCommand.Execute(site);
    }

    private void OnEditSiteItemClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: SiteProfile site } && ViewModel is { } vm)
            vm.EditSiteCommand.Execute(site);
    }

    private void OnDeleteSiteItemClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: SiteProfile site } && ViewModel is { } vm)
            vm.DeleteSiteCommand.Execute(site);
    }

    // Transfer queue item handlers
    private void OnCancelTransferJobClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TransferItem item } && ViewModel is { } vm)
            vm.CancelTransferItemCommand.Execute(item);
    }

    private void OnRetryTransferJobClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TransferItem item } && ViewModel is { } vm)
            vm.RetryTransferItemCommand.Execute(item);
    }

    private void OnDismissToastClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ToastNotification toast } && ViewModel is { } vm)
            vm.DismissToastCommand.Execute(toast);
    }

    // Active-Pane Focus Tracking
    private void OnLocalPanePointerPressed(object? sender, PointerPressedEventArgs e)
        => ViewModel?.FocusLocalPane();

    private void OnRemotePanePointerPressed(object? sender, PointerPressedEventArgs e)
        => ViewModel?.FocusRemotePane();

    // Drag-and-Drop antara Local <-> Remote & dari Windows Explorer
    private void OnLocalListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        ViewModel?.FocusLocalPane();
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _localDragStart = e.GetPosition(LocalListBox);
            _localDragPressEvent = e;
        }
    }

    private async void OnLocalListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_localDragStart is not { } start || _localDragPressEvent is not { } pressEvent || ViewModel is not { IsConnected: true, IsSshOnlyMode: false } vm)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _localDragStart = null;
            _localDragPressEvent = null;
            return;
        }

        var pos = e.GetPosition(LocalListBox);
        if (Math.Abs(pos.X - start.X) < 8 && Math.Abs(pos.Y - start.Y) < 8)
            return;

        _localDragStart = null;
        _localDragPressEvent = null;
        var hasSelection = vm.SelectedLocalEntries.Any(x => !x.IsParentEntry) || vm.SelectedLocalEntry is { IsParentEntry: false };
        if (!hasSelection)
            return;

        _activeInternalDragSource = "local";
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(InternalDragFormat, "local"));
        try
        {
            await DragDrop.DoDragDropAsync(pressEvent, data, DragDropEffects.Copy);
        }
        finally
        {
            _activeInternalDragSource = null;
        }
    }

    private void OnLocalDragOver(object? sender, DragEventArgs e)
    {
        if (_activeInternalDragSource == "remote" || e.DataTransfer.Contains(InternalDragFormat))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void OnLocalDrop(object? sender, DragEventArgs e)
    {
        if (_activeInternalDragSource == "remote" && ViewModel is { } vm)
        {
            e.Handled = true;
            await vm.DownloadSelectedCommand.ExecuteAsync(null);
        }
    }

    private void OnRemoteListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        ViewModel?.FocusRemotePane();
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _remoteDragStart = e.GetPosition(RemoteListBox);
            _remoteDragPressEvent = e;
        }
    }

    private async void OnRemoteListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_remoteDragStart is not { } start || _remoteDragPressEvent is not { } pressEvent || ViewModel is not { IsConnected: true, IsSshOnlyMode: false } vm)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _remoteDragStart = null;
            _remoteDragPressEvent = null;
            return;
        }

        var pos = e.GetPosition(RemoteListBox);
        if (Math.Abs(pos.X - start.X) < 8 && Math.Abs(pos.Y - start.Y) < 8)
            return;

        _remoteDragStart = null;
        _remoteDragPressEvent = null;
        var hasSelection = vm.SelectedRemoteEntries.Any(x => !x.IsParentEntry) || vm.SelectedRemoteEntry is { IsParentEntry: false };
        if (!hasSelection)
            return;

        _activeInternalDragSource = "remote";
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(InternalDragFormat, "remote"));
        try
        {
            await DragDrop.DoDragDropAsync(pressEvent, data, DragDropEffects.Copy);
        }
        finally
        {
            _activeInternalDragSource = null;
        }
    }

    private void OnRemoteDragOver(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { IsConnected: true, IsSshOnlyMode: false })
            return;

        if (_activeInternalDragSource == "local" || e.DataTransfer.Contains(InternalDragFormat) || e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void OnRemoteDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { IsConnected: true, IsSshOnlyMode: false } vm)
            return;

        if (_activeInternalDragSource == "local")
        {
            e.Handled = true;
            await vm.UploadSelectedCommand.ExecuteAsync(null);
            return;
        }

        var files = e.DataTransfer.TryGetFiles();
        if (files is not null)
        {
            var localPaths = files
                .Select(f => f.TryGetLocalPath())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Cast<string>()
                .ToList();

            if (localPaths.Count > 0)
            {
                e.Handled = true;
                await vm.HandleExternalDropAsync(localPaths);
            }
        }
    }

    // Copy Path context menu actions
    private async void OnCopyLocalPathClick(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not null && ViewModel is { } vm)
        {
            var path = vm.SelectedLocalEntry is { IsParentEntry: false } entry ? entry.FullPath : vm.LocalPath;
            await Clipboard.SetTextAsync(path);
            vm.ShowToast(LogLevel.Info, "Copied Path", path);
        }
    }

    private async void OnCopyRemotePathClick(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not null && ViewModel is { } vm)
        {
            var path = vm.SelectedRemoteEntry is { IsParentEntry: false } entry ? entry.FullPath : vm.RemotePath;
            await Clipboard.SetTextAsync(path);
            vm.ShowToast(LogLevel.Info, "Copied Path", path);
        }
    }

    // Pengetikan langsung, Ctrl+V paste, smart Ctrl+C copy/interrupt, dan tombol kontrol pada Full-Tab SSH Terminal
    private async void OnFullTerminalTextInput(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || ViewModel is not { IsTerminalConnected: true } vm)
            return;

        e.Handled = true;
        FullTerminalOutputBox.ClearSelection();
        await vm.SendTerminalRawAsync(e.Text);
    }

    private async void OnFullTerminalKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // Paste: Ctrl+V, Ctrl+Shift+V, atau Shift+Insert
        if ((ctrl && e.Key == Key.V) || (shift && !ctrl && e.Key == Key.Insert))
        {
            e.Handled = true;
            await PasteIntoFullTerminalAsync();
            return;
        }

        // Copy eksplisit: Ctrl+Shift+C atau Ctrl+Insert
        if ((ctrl && shift && e.Key == Key.C) || (ctrl && !shift && e.Key == Key.Insert))
        {
            e.Handled = true;
            await CopyFromFullTerminalAsync();
            return;
        }

        // Select All: Ctrl+Shift+A
        if (ctrl && shift && e.Key == Key.A)
        {
            e.Handled = true;
            FullTerminalOutputBox.SelectAll();
            return;
        }

        // Smart Ctrl+C: salin jika ada seleksi teks, atau kirim SIGINT jika tidak ada seleksi
        if (ctrl && !shift && !alt && e.Key == Key.C)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(FullTerminalOutputBox.SelectedText))
            {
                await CopyFromFullTerminalAsync();
                FullTerminalOutputBox.ClearSelection();
            }
            else if (vm.IsTerminalConnected)
            {
                await vm.SendTerminalInterruptCommand.ExecuteAsync(null);
            }
            return;
        }

        if (!vm.IsTerminalConnected)
            return;

        // Kode kontrol Ctrl+A .. Ctrl+Z
        if (ctrl && !alt && e.Key is >= Key.A and <= Key.Z)
        {
            e.Handled = true;
            if (e.Key == Key.L)
            {
                await vm.ClearTerminalCommand.ExecuteAsync(null);
                return;
            }
            var controlCode = (char)(e.Key - Key.A + 1);
            await vm.SendTerminalRawAsync(controlCode.ToString());
            return;
        }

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
            FullTerminalOutputBox.ClearSelection();
            await vm.SendTerminalRawAsync(sequence);
        }
    }

    private async Task CopyFromFullTerminalAsync()
    {
        if (Clipboard is null)
            return;

        var selected = FullTerminalOutputBox.SelectedText;
        var payload = !string.IsNullOrEmpty(selected) ? selected : (FullTerminalOutputBox.Text ?? string.Empty);
        if (!string.IsNullOrEmpty(payload))
            await Clipboard.SetTextAsync(payload);
    }

    private async Task PasteIntoFullTerminalAsync()
    {
        if (Clipboard is null || ViewModel is not { IsTerminalConnected: true } vm)
            return;

        var text = await Clipboard.TryGetTextAsync();
        if (string.IsNullOrEmpty(text))
            return;

        FullTerminalOutputBox.ClearSelection();
        var normalized = text.Replace("\r\n", "\r").Replace("\n", "\r");
        await vm.SendTerminalRawAsync(normalized);
        FullTerminalOutputBox.Focus();
    }

    private async void OnFullTerminalCopyClick(object? sender, RoutedEventArgs e)
    {
        await CopyFromFullTerminalAsync();
        FullTerminalOutputBox.Focus();
    }

    private async void OnFullTerminalPasteClick(object? sender, RoutedEventArgs e)
    {
        await PasteIntoFullTerminalAsync();
    }

    private void OnFullTerminalSelectAllClick(object? sender, RoutedEventArgs e)
    {
        FullTerminalOutputBox.SelectAll();
        FullTerminalOutputBox.Focus();
    }

    private void OnQuickConnectKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } vm)
            vm.QuickConnectCommand.Execute(null);
    }

    private void OnSiteDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { SelectedSite: { } site } vm)
            vm.ConnectSelectedSiteCommand.Execute(site);
    }

    private void OnLocalPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } vm)
            vm.NavigateLocal(LocalPathBox.Text ?? string.Empty);
    }

    private void OnRemotePathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } vm)
            vm.NavigateRemoteCommand.Execute(RemotePathBox.Text ?? "/");
    }

    private void OnLocalDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { SelectedLocalEntry: { } entry } vm)
            vm.OpenLocalEntryCommand.Execute(entry);
    }

    private void OnRemoteDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { SelectedRemoteEntry: { } entry } vm)
            vm.OpenRemoteEntryCommand.Execute(entry);
    }

    private void OnLocalListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm) return;

        switch (e.Key)
        {
            case Key.Enter:
                vm.OpenLocalEntryCommand.Execute(vm.SelectedLocalEntry);
                break;
            case Key.Back:
                vm.GoLocalUpCommand.Execute(null);
                break;
            case Key.F2:
                vm.RenameLocalEntryCommand.Execute(null);
                break;
            case Key.F5:
                vm.RefreshLocalCommand.Execute(null);
                break;
            case Key.Delete:
                vm.DeleteLocalEntryCommand.Execute(null);
                break;
        }
    }

    private void OnRemoteListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || !vm.IsConnected) return;

        switch (e.Key)
        {
            case Key.Enter:
                vm.OpenRemoteEntryCommand.Execute(vm.SelectedRemoteEntry);
                break;
            case Key.Back:
                vm.GoRemoteUpCommand.Execute(null);
                break;
            case Key.F2:
                vm.RenameRemoteEntryCommand.Execute(null);
                break;
            case Key.F5:
                vm.RefreshRemoteCommand.Execute(null);
                break;
            case Key.Delete:
                vm.DeleteRemoteEntryCommand.Execute(null);
                break;
        }
    }
}
