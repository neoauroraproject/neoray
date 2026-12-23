using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace Neoray.App.Converters;

/// <summary>bool → one of two texts given as "WhenTrue|WhenFalse" in ConverterParameter.</summary>
public sealed class BoolToText : IValueConverter
{
    public static readonly BoolToText Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "").Split('|');
        return Neoray.App.Services.Loc.T(value is true ? parts[0] : parts.Length > 1 ? parts[1] : "");
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
