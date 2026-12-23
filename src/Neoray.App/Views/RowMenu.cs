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
            new("IcPower", row.IsLive ? "Disconnect" : vm.IsConnected ? "Switch to this server" : "Connect to this server",
                () => vm.ConnectProfileCommand.ExecuteAsync(row.Id)),
            null,
            new("IcEdit", "Edit server", () => vm.EditProfileCommand.ExecuteAsync(row.Id)),
            new("IcQr", "Share (QR code)", () => vm.ShareProfileCommand.ExecuteAsync(row.Id)),
            new("IcCopy", "Copy share link", () => vm.CopyProfileLinkCommand.ExecuteAsync(row.Id)),
            new("IcFile", "Copy JSON config", () => vm.CopyProfileJsonCommand.ExecuteAsync(row.Id)),
            new("IcDuplicate", "Duplicate", () => vm.DuplicateProfileCommand.ExecuteAsync(row.Id)),
            null,
            new("IcActivity", "Ping · real delay", () => vm.TestProfilePingRealCommand.ExecuteAsync(row.Id)),
            new("IcActivity", "Ping · TCP", () => vm.TestProfilePingTcpCommand.ExecuteAsync(row.Id)),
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
        ShowGroupMenu(host, e, vm, tab.Id, tab.Name, tab.IsAll);
    }

    /// <summary>
    /// Right-click on a subscription anywhere it appears: a section header in the Connect list
    /// (its DataContext is the group's tab) or a card on the Subscriptions page.
    /// </summary>
    public static void OnSubscriptionContext(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || sender is not Control host || FindVm(host) is not { } vm)
            return;
        var source = e.Source as Visual ?? host;
        var owner = source.FindAncestorOfType<ListBoxItem>(includeSelf: true) as Control ?? host;
        switch (owner.DataContext ?? host.DataContext)
        {
            case GroupTab { IsAll: false } tab:
                e.Handled = true;
                ShowGroupMenu(host, e, vm, tab.Id, tab.Name, isAll: false);
                break;
            case UsageCard card:
                e.Handled = true;
                ShowGroupMenu(host, e, vm, card.Id, card.View.Name, isAll: false);
                break;
        }
    }

    private static void ShowGroupMenu(Control host, ContextRequestedEventArgs? e, MainViewModel vm, string id, string name, bool isAll)
    {
        var isSub = !isAll && vm.IsSubscriptionGroup(id);
        var items = new List<Item?>
        {
            new("IcActivity", (isAll ? "Ping all servers" : isSub ? "Ping this subscription" : "Ping this group") + " · real delay",
                () => vm.PingGroupRealCommand.ExecuteAsync(id)),
            new("IcActivity", (isAll ? "Ping all servers" : isSub ? "Ping this subscription" : "Ping this group") + " · TCP",
                () => vm.PingGroupTcpCommand.ExecuteAsync(id)),
            null,
        };
        if (isSub)
        {
            items.Add(new("IcChart", "Usage details", () => vm.OpenUsageCommand.ExecuteAsync(id)));
            items.Add(new("IcClock", "Check data and days left", () => vm.RefreshQuotaCommand.ExecuteAsync(id)));
            items.Add(null);
        }

        if (!isAll)
            items.Add(new("IcEdit", "Edit subscription / group", () => vm.EditGroupCommand.ExecuteAsync(id)));
        items.Add(new("IcShare", "Share", () => vm.ShareGroupCommand.ExecuteAsync(id)));
        items.Add(new("IcCopy", "Copy all share links", () => vm.CopyGroupLinksCommand.ExecuteAsync(id)));
        if (isAll || isSub)
        {
            items.Add(null);
            items.Add(new("IcRefresh", "Update servers", () => vm.RefreshGroupCommand.ExecuteAsync(id)));
            items.Add(new("IcShield", "Update servers via VPN", () => vm.RefreshGroupViaVpnCommand.ExecuteAsync(id), Enabled: vm.IsConnected));
        }

        if (!isAll)
        {
            items.Add(null);
            items.Add(new("IcTrash", isSub ? "Remove subscription" : "Remove group",
                () => vm.RemoveGroupCommand.ExecuteAsync(id), Danger: true));
        }

        Show(host, e, items, name);
    }

    /// <summary>The "…" button on a subscription card: the same menu as a right-click.</summary>
    public static void ShowGroupMenuFor(Control host, GroupTab tab)
    {
        if (FindVm(host) is not { } vm)
            return;
        ShowGroupMenu(host, null, vm, tab.Id, tab.Name, tab.IsAll);
    }

    private static MainViewModel? FindVm(Control host) =>
        host.FindAncestorOfType<UserControl>()?.DataContext as MainViewModel
        ?? TopLevel.GetTopLevel(host)?.DataContext as MainViewModel;

    private static void Show(Control host, ContextRequestedEventArgs? e, List<Item?> items, string title)
    {
        var flyout = new Flyout { Placement = PlacementMode.Pointer, ShowMode = FlyoutShowMode.Standard };
        flyout.FlyoutPresenterClasses.Add("menu");

        // As wide as its longest line: a fixed width cut the text in most languages.
        var panel = new StackPanel { MinWidth = 220, Spacing = 2 };
        // No title row: it rendered as an empty band above the first item.
        _ = title;

        foreach (var item in items)
        {
            if (item is null)
            {
                panel.Children.Add(new Border { Classes = { "divider" }, Margin = new Thickness(8, 4) });
                continue;
            }

            var icon = new Avalonia.Controls.Shapes.Path { Classes = { "ic", "sm" }, Data = host.FindResource(item.Icon) as Geometry };
            var text = new TextBlock { Text = Services.Loc.T(item.Text), FontSize = 13, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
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
