using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using WinFTP.ViewModels;
using WinFTP.Views;

namespace WinFTP;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainVm = new MainWindowViewModel();
            var mainWindow = new MainWindow
            {
                DataContext = mainVm
            };

            desktop.MainWindow = mainWindow;
            desktop.ShutdownRequested += (_, _) => mainVm.SaveStateOnClose(
                mainWindow.LastNormalWidth,
                mainWindow.LastNormalHeight,
                mainWindow.LastNormalX,
                mainWindow.LastNormalY,
                mainWindow.WindowState == Avalonia.Controls.WindowState.Maximized);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
