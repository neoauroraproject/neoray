using System.Globalization;
using Avalonia.Data.Converters;

namespace Neoray.App.Converters;

/// <summary>true → 1, false → 0, so a layer can cross-fade with a DoubleTransition.</summary>
public sealed class BoolToOpacity : IValueConverter
{
    public static readonly BoolToOpacity Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 1d : 0d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
