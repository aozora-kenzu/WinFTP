using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WinFTP.Models;
using WinFTP.Services;

namespace WinFTP.Views;

// Modal custom editor izin file/folder remote (visual rwx + oktal + opsi rekursif)
public partial class ChmodDialog : Window
{
    private bool _syncing;

    public ChmodDialog()
    {
        InitializeComponent();
    }

    public ChmodDialog(FileEntry entry)
        : this()
    {
        PathLabel.Text = entry.FullPath;
        RecursiveCheck.IsVisible = entry.IsDirectory;

        var defaultOctal = !string.IsNullOrWhiteSpace(entry.ModeOctal)
            ? entry.ModeOctal
            : (entry.IsDirectory ? "0755" : "0644");

        var bits = ParseOctalBits(defaultOctal, entry.IsDirectory ? 0b111_101_101 : 0b110_100_100);
        ApplyBitsToChecks(bits);
        OctalBox.Text = FormatOctalFromBits(bits);
    }

    private static int ParseOctalBits(string raw, int fallback)
    {
        if (!RemotePathHelper.TryParseChmod(raw, out var digits))
            return fallback;

        var d1 = digits / 100;
        var d2 = (digits / 10) % 10;
        var d3 = digits % 10;
        return (d1 << 6) | (d2 << 3) | d3;
    }

    private static string FormatOctalFromBits(int bits)
    {
        var d1 = (bits >> 6) & 7;
        var d2 = (bits >> 3) & 7;
        var d3 = bits & 7;
        return $"0{d1}{d2}{d3}";
    }

    private void ApplyBitsToChecks(int bits)
    {
        _syncing = true;
        try
        {
            OwnerReadCheck.IsChecked = (bits & 0b100_000_000) != 0;
            OwnerWriteCheck.IsChecked = (bits & 0b010_000_000) != 0;
            OwnerExecCheck.IsChecked = (bits & 0b001_000_000) != 0;

            GroupReadCheck.IsChecked = (bits & 0b000_100_000) != 0;
            GroupWriteCheck.IsChecked = (bits & 0b000_010_000) != 0;
            GroupExecCheck.IsChecked = (bits & 0b000_001_000) != 0;

            OtherReadCheck.IsChecked = (bits & 0b000_000_100) != 0;
            OtherWriteCheck.IsChecked = (bits & 0b000_000_010) != 0;
            OtherExecCheck.IsChecked = (bits & 0b000_000_001) != 0;
        }
        finally
        {
            _syncing = false;
        }
    }

    private int ReadBitsFromChecks()
    {
        int bits = 0;
        if (OwnerReadCheck.IsChecked == true) bits |= 0b100_000_000;
        if (OwnerWriteCheck.IsChecked == true) bits |= 0b010_000_000;
        if (OwnerExecCheck.IsChecked == true) bits |= 0b001_000_000;

        if (GroupReadCheck.IsChecked == true) bits |= 0b000_100_000;
        if (GroupWriteCheck.IsChecked == true) bits |= 0b000_010_000;
        if (GroupExecCheck.IsChecked == true) bits |= 0b000_001_000;

        if (OtherReadCheck.IsChecked == true) bits |= 0b000_000_100;
        if (OtherWriteCheck.IsChecked == true) bits |= 0b000_000_010;
        if (OtherExecCheck.IsChecked == true) bits |= 0b000_000_001;
        return bits;
    }

    private void OnBitChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            var bits = ReadBitsFromChecks();
            OctalBox.Text = FormatOctalFromBits(bits);
            ErrorLabel.IsVisible = false;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnOctalTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (RemotePathHelper.TryParseChmod(OctalBox.Text, out var digits))
        {
            var bits = ((digits / 100) << 6) | (((digits / 10) % 10) << 3) | (digits % 10);
            ApplyBitsToChecks(bits);
            ErrorLabel.IsVisible = false;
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
        if (e.Key == Key.Escape)
            Close(null);
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (!RemotePathHelper.TryParseChmod(OctalBox.Text, out var digits))
        {
            ErrorLabel.Text = "Invalid octal mode. Enter 3 digits between 000 and 777.";
            ErrorLabel.IsVisible = true;
            return;
        }

        Close((digits, RecursiveCheck.IsChecked == true));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
