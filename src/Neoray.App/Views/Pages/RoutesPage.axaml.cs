using Avalonia.Controls;
using Avalonia.Input;
using Neoray.App.ViewModels;

namespace Neoray.App.Views.Pages;

public partial class RoutesPage : UserControl
{
    public RoutesPage() => InitializeComponent();

    // Enter in the rule box adds the rule.
    private void OnRuleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainViewModel vm) return;
        if (sender is TextBox tb) vm.NewRulePattern = tb.Text ?? "";
        vm.AddRuleCommand.Execute(null);
        e.Handled = true;
    }
}
