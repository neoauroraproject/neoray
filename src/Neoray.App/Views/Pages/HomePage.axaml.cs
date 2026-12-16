using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Neoray.App.ViewModels;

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

    private void OnRowContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnServerContext(sender, e);

    private void OnSectionContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnSubscriptionContext(sender, e);

    // Double-click a server to edit it (same as the Servers page).
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ProfileRow row } && DataContext is MainViewModel vm)
            vm.EditProfileCommand.Execute(row.Id);
    }
}
