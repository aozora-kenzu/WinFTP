using Avalonia;
using WinFTP.Services;

namespace WinFTP;

internal sealed class Program
{
    // Titik masuk utama aplikasi desktop Avalonia
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex);
            throw;
        }
    }

    // Konfigurasi builder Avalonia (juga dipakai oleh designer)
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    // Simpan log galat fatal ke ./data/crash.log agar mudah didiagnosis di mode portable
    private static void WriteCrashLog(Exception ex)
    {
        try
        {
            var paths = new PortablePaths();
            paths.EnsureDataDirectory();
            var logPath = Path.Combine(paths.DataDirectory, "crash.log");
            var content = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] FATAL UNHANDLED EXCEPTION{Environment.NewLine}{ex}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
            File.AppendAllText(logPath, content);
        }
        catch
        {
            // Abaikan jika gagal menulis crash log
        }
    }
}
