using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace WinFTP.Views;

public sealed class CommandPaletteItem
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Group { get; init; } = string.Empty;
    public string Shortcut { get; init; } = string.Empty;
    public string IconName { get; init; } = "terminal-2";
    public string IconColor { get; init; } = "#58a6ff";
    public Action Execute { get; init; } = static () => { };

    public bool HasShortcut => !string.IsNullOrWhiteSpace(Shortcut);
}

// Modal Command Palette (Ctrl+K) untuk akses cepat aksi aplikasi & koneksi server tersimpan
public partial class CommandPaletteDialog : Window
{
    private readonly List<CommandPaletteItem> _allItems = [];

    public CommandPaletteDialog()
    {
        InitializeComponent();
    }

    public CommandPaletteDialog(IEnumerable<CommandPaletteItem> items)
        : this()
    {
        _allItems.AddRange(items);
        ApplyFilter(string.Empty);
        Opened += (_, _) => SearchBox.Focus();
    }

    private void ApplyFilter(string query)
    {
        var q = (query ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _allItems
            : _allItems.Where(i =>
                i.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Group.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        CommandsListBox.ItemsSource = filtered;
        if (filtered.Count > 0)
            CommandsListBox.SelectedIndex = 0;
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        ApplyFilter(SearchBox.Text ?? string.Empty);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (e.Key == Key.Down)
        {
            e.Handled = true;
            var count = CommandsListBox.ItemCount;
            if (count > 0)
                CommandsListBox.SelectedIndex = Math.Min(count - 1, CommandsListBox.SelectedIndex + 1);
            return;
        }

        if (e.Key == Key.Up)
        {
            e.Handled = true;
            if (CommandsListBox.ItemCount > 0)
                CommandsListBox.SelectedIndex = Math.Max(0, CommandsListBox.SelectedIndex - 1);
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            RunSelected();
        }
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e) => RunSelected();

    private void RunSelected()
    {
        if (CommandsListBox.SelectedItem is CommandPaletteItem item)
        {
            Close();
            item.Execute();
        }
    }
}
