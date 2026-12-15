using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace WinFTP.Views;

// Modal custom frameless bergaya GitHub Dark untuk input teks maupun konfirmasi penting
public partial class InputDialog : Window
{
    private readonly bool _isConfirmOnly;

    public InputDialog()
    {
        InitializeComponent();
    }

    public InputDialog(string title, string prompt, string defaultValue = "", bool confirmOnly = false)
        : this()
    {
        _isConfirmOnly = confirmOnly;
        Title = title;
        TitleLabel.Text = title;
        PromptLabel.Text = prompt;
        InputBox.Text = defaultValue;
        InputBox.IsVisible = !confirmOnly;
        OkButton.Content = confirmOnly ? "Confirm" : "OK";

        if (confirmOnly)
        {
            TitleIcon.NameIcon = "alert-triangle";
            TitleIcon.StrokeHex = "#f85149";
            OkButton.Classes.Remove("primary");
            OkButton.Classes.Add("danger");
        }

        Opened += (_, _) =>
        {
            if (!_isConfirmOnly)
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
            else
            {
                OkButton.Focus();
            }
        };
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

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Close(_isConfirmOnly ? "OK" : (InputBox.Text ?? string.Empty));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
