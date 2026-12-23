using Avalonia.Controls;
using Avalonia.Input;
using Neoray.App.ViewModels;

namespace Neoray.App.Views;

public partial class ToastHost : UserControl
{
    public ToastHost() => InitializeComponent();

    // Reading it? Then it doesn't go away.
    private void OnEnter(object? sender, PointerEventArgs e) => Hold(sender, true);

    private void OnExit(object? sender, PointerEventArgs e) => Hold(sender, false);

    private static void Hold(object? sender, bool held)
    {
        if (sender is Control { DataContext: ToastItem item })
            item.IsHeld = held;
    }
}
