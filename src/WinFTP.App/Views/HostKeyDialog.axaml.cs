using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WinFTP.Models;

namespace WinFTP.Views;

// Modal custom verifikasi host key SSH/SFTP TOFU (unknown & key mismatch warning)
public partial class HostKeyDialog : Window
{
    public HostKeyDialog()
    {
        InitializeComponent();
    }

    public HostKeyDialog(HostKeyPromptRequest req)
        : this()
    {
        var isMismatch = string.Equals(req.Status, "mismatch", StringComparison.OrdinalIgnoreCase);
        AlgorithmText.Text = req.KeyType;
        FingerprintText.Text = req.Fingerprint;

        if (isMismatch)
        {
            OuterBorder.BorderBrush = new SolidColorBrush(Color.Parse("#f85149"));
            HeaderIcon.NameIcon = "alert-triangle";
            HeaderIcon.StrokeHex = "#f85149";
            HeaderTitle.Text = "WARNING: SSH / SFTP Host Key Changed!";
            DescriptionText.Text =
                $"The host key presented by {req.Host}:{req.Port} differs from the previously trusted key. " +
                "Only proceed if you know the server was reinstalled or rotated its key.";

            OldFingerprintRow.IsVisible = true;
            OldFingerprintText.Text = req.OldFingerprint;

            TrustButton.Classes.Remove("primary");
            TrustButton.Classes.Add("danger");
        }
        else
        {
            DescriptionText.Text =
                $"First time connecting to {req.Host}:{req.Port}. Verify the SHA-256 fingerprint before trusting this server.";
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
            Close(new HostKeyPromptDecision(false, false));
    }

    private void OnRejectClick(object? sender, RoutedEventArgs e)
        => Close(new HostKeyPromptDecision(false, false));

    private void OnTrustClick(object? sender, RoutedEventArgs e)
        => Close(new HostKeyPromptDecision(true, RememberCheck.IsChecked == true));
}
