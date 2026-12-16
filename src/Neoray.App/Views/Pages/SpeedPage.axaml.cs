using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neoray.App.Views.Pages;

public partial class SpeedPage : UserControl
{
    public SpeedPage() => InitializeComponent();

    /// <summary>Opens the https URL in a button's Tag (Ookla EULA, result pages).</summary>
    private void OnOpenLink(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string url } ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // No default browser: nothing useful to do.
        }
    }
}
