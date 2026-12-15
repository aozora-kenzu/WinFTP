using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace WinFTP.Views;

// Modal custom untuk membuka kunci vault yang dilindungi Master Password
public partial class VaultUnlockDialog : Window
{
    private readonly Func<string, bool>? _unlockValidator;

    public VaultUnlockDialog()
    {
        InitializeComponent();
        Opened += (_, _) => PasswordBox.Focus();
    }

    public VaultUnlockDialog(Func<string, bool> unlockValidator)
        : this()
    {
        _unlockValidator = unlockValidator;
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

    private void OnPasswordKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            TryUnlock();
    }

    private void OnUnlockClick(object? sender, RoutedEventArgs e) => TryUnlock();

    private void TryUnlock()
    {
        var pw = PasswordBox.Text ?? string.Empty;
        if (string.IsNullOrEmpty(pw))
        {
            ErrorLabel.Text = "Please enter your Master Password.";
            ErrorLabel.IsVisible = true;
            return;
        }

        if (_unlockValidator is not null && !_unlockValidator(pw))
        {
            ErrorLabel.Text = "Incorrect Master Password.";
            ErrorLabel.IsVisible = true;
            PasswordBox.SelectAll();
            PasswordBox.Focus();
            return;
        }

        Close(true);
    }

    private void OnLaterClick(object? sender, RoutedEventArgs e) => Close(false);
}
