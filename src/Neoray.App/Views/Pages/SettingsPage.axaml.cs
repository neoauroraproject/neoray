using Avalonia;
using Avalonia.Controls;

namespace Neoray.App.Views.Pages;

public partial class SettingsPage : UserControl
{
    public SettingsPage() => InitializeComponent();

    /// <summary>Each category starts at the top instead of keeping the previous one's scroll offset.</summary>
    private void OnCategoryChanged(object? sender, SelectionChangedEventArgs e) =>
        Scroller?.ScrollToHome();
}
