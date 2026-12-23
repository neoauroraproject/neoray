using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Neoray.App.ViewModels;

namespace Neoray.App.Views.Pages;

public partial class RoutesPage : UserControl
{
    public RoutesPage() => InitializeComponent();

    private async void OnPickProgram(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Services.Loc.T("Choose a program’s .exe file"),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType(Services.Loc.T("Program")) { Patterns = ["*.exe"] }],
            });
            await vm.AddRoutedAppsAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
        }
        catch (Exception ex)
        {
            vm.Toast("Couldn't open the file", ex.Message);
        }
    }

    // Enter in the rule box adds the rule.
    private void OnRuleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainViewModel vm) return;
        if (sender is TextBox tb) vm.NewRulePattern = tb.Text ?? "";
        vm.AddRuleCommand.Execute(null);
        e.Handled = true;
    }
}
