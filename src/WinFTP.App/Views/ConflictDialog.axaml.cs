using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WinFTP.Models;

namespace WinFTP.Views;

// Modal custom penyelesaian konflik file tujuan (Overwrite / Overwrite if Newer / Rename / Skip + Apply to all)
public partial class ConflictDialog : Window
{
    public ConflictDialog()
    {
        InitializeComponent();
    }

    public ConflictDialog(TransferConflictRequest req)
        : this()
    {
        FileNameText.Text = req.FileName;
        SourceHeader.Text = req.Direction == TransferDirection.Upload ? "SOURCE (LOCAL)" : "SOURCE (REMOTE)";
        DestHeader.Text = req.Direction == TransferDirection.Upload ? "DESTINATION (REMOTE)" : "DESTINATION (LOCAL)";

        SourceSizeText.Text = FileEntry.FormatBytes(req.SourceSize);
        SourceDateText.Text = req.SourceModified == DateTime.MinValue ? "Unknown date" : req.SourceModified.ToString("yyyy-MM-dd HH:mm:ss");

        DestSizeText.Text = FileEntry.FormatBytes(req.DestSize);
        DestDateText.Text = req.DestModified == DateTime.MinValue ? "Unknown date" : req.DestModified.ToString("yyyy-MM-dd HH:mm:ss");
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
            Finish(ConflictResolutionAction.Skip);
    }

    private void Finish(ConflictResolutionAction action)
        => Close(new TransferConflictDecision(action, ApplyAllCheck.IsChecked == true));

    private void OnSkipClick(object? sender, RoutedEventArgs e) => Finish(ConflictResolutionAction.Skip);
    private void OnRenameClick(object? sender, RoutedEventArgs e) => Finish(ConflictResolutionAction.Rename);
    private void OnOverwriteNewerClick(object? sender, RoutedEventArgs e) => Finish(ConflictResolutionAction.OverwriteNewer);
    private void OnOverwriteClick(object? sender, RoutedEventArgs e) => Finish(ConflictResolutionAction.Overwrite);
}
