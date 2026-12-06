using Avalonia;
using Avalonia.Styling;

namespace Neoray.App.Services;

/// <summary>
/// Applies the persisted theme preference to the live Avalonia application.
/// </summary>
public static class ThemeService
{
    public static void Apply(string? theme)
    {
        var app = Application.Current;
        if (app is null)
            return;

        app.RequestedThemeVariant = (theme ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
