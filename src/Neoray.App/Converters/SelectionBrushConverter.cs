using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Neoray.App.Converters;

/// <summary>true → accent border, false → hairline border.</summary>
public sealed class SelectionBrushConverter : IValueConverter
{
    public static readonly SelectionBrushConverter Instance = new();

    private static readonly IBrush Selected = new SolidColorBrush(Color.Parse("#3F7BFF"));
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#E6E9F2"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Selected : Normal;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
