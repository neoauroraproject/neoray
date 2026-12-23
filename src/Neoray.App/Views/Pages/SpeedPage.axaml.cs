using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Neoray.App.Views.Pages;

public partial class SpeedPage : UserControl
{
    public SpeedPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            Columns.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width >= 900 ? 380 : 330);
            GaugeBox.Width = GaugeBox.Height = Math.Clamp(e.NewSize.Height - 260, 180, 260);
            GaugeStack.Spacing = e.NewSize.Height >= 560 ? 16 : 10;
        };
    }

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
