using Avalonia.Controls;
using Avalonia.Input;

namespace Neoray.App.Views.Pages;

public partial class UsagePage : UserControl
{
    public UsagePage()
    {
        InitializeComponent();
        // Small windows, and normal ones on a screen scaled to 150%: the list gives way first.
        SizeChanged += (_, e) => Columns.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width >= 960 ? 272 : 224);
    }

    // Right-click a subscription card: ping test, speed test, update, edit…
    private void OnCardContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnSubscriptionContext(sender, e);
}
