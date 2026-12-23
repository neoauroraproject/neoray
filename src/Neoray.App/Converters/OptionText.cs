using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Neoray.App.Services;

namespace Neoray.App.Converters;

/// <summary>A setting's stored value ("prefer_ipv4", "Pac", "system") as words in the current language, for dropdowns.</summary>
public sealed class OptionText : IValueConverter
{
    public static readonly OptionText Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s ? Loc.Message(English(s)) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static string English(string stored) => stored switch
    {
        "Global" => "Whole system",
        "Pac" => "PAC script",
        "system" => "System",
        "light" => "Light",
        "dark" => "Dark",
        "mixed" => "Mixed",
        "gvisor" => "gVisor",
        "stable" => "Stable",
        "beta" => "Beta",
        "nightly" => "Nightly",
        "SingBox" => "sing-box",
        "prefer_ipv4" => "IPv4 first",
        "prefer_ipv6" => "IPv6 first",
        "ipv4_only" => "IPv4 only",
        "ipv6_only" => "IPv6 only",
        _ => stored,
    };
}
