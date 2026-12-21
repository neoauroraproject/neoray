using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Neoray.App.Converters;

/// <summary>ISO country code ("de") → embedded flag bitmap; null when unknown.</summary>
public sealed class FlagConverter : IValueConverter
{
    public static readonly FlagConverter Instance = new();

    // "Neoray" on Windows, "Neoray.Android" on Android: both apps embed the same flags.
    private static readonly string Assembly = typeof(FlagConverter).Assembly.GetName().Name!;

    private static readonly ConcurrentDictionary<string, Bitmap?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Bitmap? Load(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length != 2)
            return null;

        return Cache.GetOrAdd(code.ToLowerInvariant(), cc =>
        {
            try
            {
                var uri = new Uri($"avares://{Assembly}/Assets/Flags/{cc}.png");
                return AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
            }
            catch
            {
                return null;
            }
        });
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Load(value as string);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
