using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace WinFTP.Controls;

// Konverter string warna hex (misalnya "#3fb950") ke SolidColorBrush Avalonia
public sealed class HexToBrushConverter : IValueConverter
{
    public static readonly HexToBrushConverter Instance = new();
    private static readonly ConcurrentDictionary<string, IBrush> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            return Cache.GetOrAdd(hex, static h =>
            {
                try
                {
                    return new SolidColorBrush(Color.Parse(h));
                }
                catch
                {
                    return new SolidColorBrush(Color.Parse("#e6edf3"));
                }
            });
        }
        return Cache.GetOrAdd("#e6edf3", static h => new SolidColorBrush(Color.Parse(h)));
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
