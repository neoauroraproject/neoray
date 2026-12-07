using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Neoray.App.ViewModels;

namespace Neoray.App.Views;

/// <summary>
/// Right-click menus for server rows and group tabs (like v2rayN). Built in code so the
/// Servers page, the Connect page list and the group tabs share one menu and one look:
/// the same "menu" flyout and menu-item buttons as the "…" button.
/// </summary>
public static class RowMenu
{
    private sealed record Item(string Icon, string Text, Func<Task> Run, bool Enabled = true, bool Danger = false);

    /// <summary>Opens the server menu if the right-click landed on a server row.</summary>
    public static void OnServerContext(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || sender is not Control host || host.DataContext is not ProfileRow row)
            return;
        if (FindVm(host) is not { } vm)
            return;
        e.Handled = true;

        var items = new List<Item?>
        {
            new("IcPower", vm.IsConnected && vm.SelectedProfileId == row.Id ? "Connected to this server" : "Connect to this server",
                async () =>
                {
                    await vm.SelectProfileCommand.ExecuteAsync(row.Id);
                    if (!vm.IsConnected && !vm.IsBusy)
                        vm.ConnectToggleCommand.Execute(null);
                },
                Enabled: !(vm.IsConnected && vm.SelectedProfileId == row.Id)),
            null,
            new("IcEdit", "Edit server", () => vm.EditProfileCommand.ExecuteAsync(row.Id)),
            new("IcQr", "Share (QR code)", () => vm.ShareProfileCommand.ExecuteAsync(row.Id)),
            new("IcCopy", "Copy share link", () => vm.CopyProfileLinkCommand.ExecuteAsync(row.Id)),
            new("IcDuplicate", "Duplicate", () => vm.DuplicateProfileCommand.ExecuteAsync(row.Id)),
            null,
            new("IcActivity", "Test ping", () => vm.TestProfilePingCommand.ExecuteAsync(row.Id)),
            new("IcBolt", "Speed test", () => vm.TestProfileSpeedCommand.ExecuteAsync(row.Id)),
            null,
            new("IcTrash", "Remove", () => vm.DeleteProfileCommand.ExecuteAsync(row.Id), Danger: true),
        };
        Show(host, e, items, row.DisplayName);
    }

    /// <summary>Opens the group menu for the tab under the pointer (subscription / group).</summary>
    public static void OnGroupContext(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || sender is not Control host)
            return;
        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item?.DataContext is not GroupTab tab || FindVm(host) is not { } vm)
            return;
        e.Handled = true;

        var items = new List<Item?>();
        if (!tab.IsAll)
            items.Add(new("IcEdit", "Edit subscription / group", () => vm.EditGroupCommand.ExecuteAsync(tab.Id)));
        items.Add(new("IcShare", "Share", () => vm.ShareGroupCommand.ExecuteAsync(tab.Id)));
        items.Add(new("IcCopy", "Copy all share links", () => vm.CopyGroupLinksCommand.ExecuteAsync(tab.Id)));
        items.Add(null);
        items.Add(new("IcActivity", "Ping all", () => vm.PingGroupCommand.ExecuteAsync(tab.Id)));
        items.Add(new("IcBolt", "Speed test all", () => vm.SpeedGroupCommand.ExecuteAsync(tab.Id)));
        items.Add(null);
        items.Add(new("IcRefresh", "Update subscription", () => vm.RefreshGroupCommand.ExecuteAsync(tab.Id)));
        items.Add(new("IcShield", "Update via VPN", () => vm.RefreshGroupViaVpnCommand.ExecuteAsync(tab.Id), Enabled: vm.IsConnected));
        if (!tab.IsAll)
        {
            items.Add(null);
            items.Add(new("IcTrash", vm.IsSubscriptionGroup(tab.Id) ? "Remove subscription" : "Remove group",
                () => vm.RemoveGroupCommand.ExecuteAsync(tab.Id), Danger: true));
        }
        Show(host, e, items, tab.Name);
    }

    private static MainViewModel? FindVm(Control host) =>
        host.FindAncestorOfType<UserControl>()?.DataContext as MainViewModel
        ?? TopLevel.GetTopLevel(host)?.DataContext as MainViewModel;

    private static void Show(Control host, ContextRequestedEventArgs e, List<Item?> items, string title)
    {
        var flyout = new Flyout { Placement = PlacementMode.Pointer, ShowMode = FlyoutShowMode.Standard };
        flyout.FlyoutPresenterClasses.Add("menu");

        var panel = new StackPanel { Width = 220, Spacing = 2 };
        if (!string.IsNullOrWhiteSpace(title))
        {
            panel.Children.Add(new TextBlock
            {
                Text = title,
                Classes = { "eyebrow" },
                Margin = new Thickness(10, 6, 10, 4),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        foreach (var item in items)
        {
            if (item is null)
            {
                panel.Children.Add(new Border { Classes = { "divider" }, Margin = new Thickness(8, 4) });
                continue;
            }

            var icon = new Avalonia.Controls.Shapes.Path { Classes = { "ic", "sm" }, Data = host.FindResource(item.Icon) as Geometry };
            var text = new TextBlock { Text = item.Text, FontSize = 13, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            if (item.Danger)
            {
                if (host.FindResource("BadBrush") is IBrush bad)
                {
                    icon.Stroke = bad;
                    text.Foreground = bad;
                }
            }

            var button = new Button
            {
                Classes = { "menu-item" },
                IsEnabled = item.Enabled,
                Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { icon, text } },
            };
            var run = item.Run;
            button.Click += (_, _) =>
            {
                flyout.Hide();
                Dispatcher.UIThread.Post(async () =>
                {
                    try { await run(); }
                    catch (Exception ex) { Services.FileLog.Write("menu", ex.Message); }
                });
            };
            panel.Children.Add(button);
        }

        // Trim a separator left at the end (e.g. when a section is empty).
        while (panel.Children.Count > 0 && panel.Children[^1] is Border)
            panel.Children.RemoveAt(panel.Children.Count - 1);

        flyout.Content = panel;
        flyout.ShowAt(host, showAtPointer: true);
    }
}
