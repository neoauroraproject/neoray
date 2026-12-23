using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Neoray.App.ViewModels;

namespace Neoray.App.Views.Pages;

public partial class ServersPage : UserControl
{
    private FlyoutBase? _openFlyout;

    public ServersPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
    }

    /// <summary>The search box needs room to type in: first the details panel, then the list picker and button labels give way.</summary>
    private void ApplyLayout(double width)
    {
        if (width <= 0)
            return;
        double details = width >= 1040 ? 360 : 300;
        Columns.ColumnDefinitions[2].Width = new GridLength(details);
        ShareIcon.IsVisible = EditIcon.IsVisible = details > 300; // "Поделиться" and "Изменить" need the whole button
        double list = width - details - 20;
        SourcePick.Width = list >= 760 ? 250 : list >= 600 ? 200 : 132;
        TestLabel.IsVisible = UpdateLabel.IsVisible = list >= 700;
    }

    private void OnFlyoutOpened(object? sender, EventArgs e) => _openFlyout = sender as FlyoutBase;

    // Hide after the command has run: hiding inside Click detaches the item before its Command fires.
    private void OnMenuItemClick(object? sender, RoutedEventArgs e)
    {
        var flyout = _openFlyout;
        Dispatcher.UIThread.Post(() => flyout?.Hide());
    }

    private void OnRowContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnServerContext(sender, e);

    private void OnGroupContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnGroupContext(sender, e);

    private void OnSectionMoreClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c && c.DataContext is ViewModels.GroupTab tab)
            RowMenu.ShowGroupMenuFor(c, tab);
    }

    private void OnSectionContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnSubscriptionContext(sender, e);

    // Double-click a server to edit it, like v2rayN.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        // A double click on the row's power button is two connect clicks, not an edit.
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { } b && b.Classes.Contains("connect"))
            return;
        if (sender is Control { DataContext: ProfileRow row } && DataContext is MainViewModel vm)
            vm.EditProfileCommand.Execute(row.Id);
    }
}
