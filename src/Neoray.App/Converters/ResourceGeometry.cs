using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Neoray.App.Converters;

/// <summary>Icon key ("IcSparkle") → the StreamGeometry with that key in Styles/Tokens.axaml.</summary>
public sealed class ResourceGeometry : IValueConverter
{
    public static readonly ResourceGeometry Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && Avalonia.Application.Current?.TryGetResource(key, null, out var res) == true && res is Geometry g
            ? g
            : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
