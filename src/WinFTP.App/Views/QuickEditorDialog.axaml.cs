using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WinFTP.Models;

namespace WinFTP.Views;

// Modal custom editor teks/kode cepat untuk file lokal dan remote (Ctrl+S auto-upload)
public partial class QuickEditorDialog : Window
{
    private readonly bool _isRemote;
    private readonly int _tabSize;
    private readonly Func<string, Task>? _saveCallback;
    private string _savedContent = string.Empty;
    private bool _wordWrap;
    private bool _isSaving;

    public QuickEditorDialog()
    {
        InitializeComponent();
    }

    public QuickEditorDialog(
        string path,
        string initialContent,
        bool isRemote,
        bool wordWrapDefault,
        int tabSize,
        Func<string, Task> saveCallback)
        : this()
    {
        _isRemote = isRemote;
        _tabSize = Math.Clamp(tabSize, 2, 8);
        _saveCallback = saveCallback;
        _savedContent = initialContent ?? string.Empty;
        _wordWrap = wordWrapDefault;

        PathLabel.Text = path;
        ModeLabel.Text = isRemote ? "REMOTE" : "LOCAL";
        SaveButtonLabel.Text = isRemote ? "Save & Upload" : "Save";
        ShortcutHintLabel.Text = isRemote
            ? "Ctrl+S: Save & Auto-Upload • Esc: Close"
            : "Ctrl+S: Save Local File • Esc: Close";

        EditorBox.Text = _savedContent;
        ApplyWrapState();
        UpdateMetrics();

        Opened += (_, _) =>
        {
            EditorBox.Focus();
            EditorBox.CaretIndex = 0;
        };
    }

    private bool IsDirty => !string.Equals(EditorBox.Text ?? string.Empty, _savedContent, StringComparison.Ordinal);

    private void ApplyWrapState()
    {
        EditorBox.TextWrapping = _wordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        WrapButton.Content = _wordWrap ? "Wrap: ON" : "Wrap: OFF";
    }

    private void UpdateMetrics()
    {
        var text = EditorBox.Text ?? string.Empty;
        var lineCount = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                lineCount++;
        }

        LineNumbersText.Text = string.Join('\n', Enumerable.Range(1, lineCount));
        StatsLabel.Text = $"{lineCount} lines • {FileEntry.FormatBytes(text.Length)} • UTF-8 • Tab: {_tabSize} spaces";
        DirtyBadge.IsVisible = IsDirty;
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            _ = SaveAsync();
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            RequestClose();
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            var text = EditorBox.Text ?? string.Empty;
            var caret = Math.Clamp(EditorBox.CaretIndex, 0, text.Length);
            var spaces = new string(' ', _tabSize);
            EditorBox.Text = text.Insert(caret, spaces);
            EditorBox.CaretIndex = caret + spaces.Length;
        }
    }

    private void OnEditorTextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateMetrics();
    }

    private void OnToggleWrapClick(object? sender, RoutedEventArgs e)
    {
        _wordWrap = !_wordWrap;
        ApplyWrapState();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _saveCallback is null)
            return;

        _isSaving = true;
        SaveButton.IsEnabled = false;
        SaveButtonLabel.Text = _isRemote ? "Uploading..." : "Saving...";
        try
        {
            var current = EditorBox.Text ?? string.Empty;
            await _saveCallback(current);
            _savedContent = current;
            DirtyBadge.IsVisible = false;
            DiscardBanner.IsVisible = false;
            SaveButtonLabel.Text = "Saved";
            await Task.Delay(1200);
        }
        catch
        {
            // Error ditangani & ditampilkan oleh caller via toast + log
        }
        finally
        {
            _isSaving = false;
            SaveButton.IsEnabled = true;
            SaveButtonLabel.Text = _isRemote ? "Save & Upload" : "Save";
        }
    }

    private void RequestClose()
    {
        if (IsDirty)
            DiscardBanner.IsVisible = true;
        else
            Close();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => RequestClose();
    private void OnKeepEditingClick(object? sender, RoutedEventArgs e) => DiscardBanner.IsVisible = false;
    private void OnConfirmDiscardClick(object? sender, RoutedEventArgs e) => Close();
}
