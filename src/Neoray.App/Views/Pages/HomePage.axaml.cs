using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Neoray.App.Views.Pages;

public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    /// <summary>
    /// A profile or location was picked: close the menu (Flyouts don't on their own). Deferred: Click
    /// fires before the button's Command runs, and closing detaches the button, which empties its
    /// $parent-based Command binding.
    /// </summary>
    private void OnMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ProfileButton.Flyout?.Hide());
}
