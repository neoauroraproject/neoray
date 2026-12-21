using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Neoray.App.ViewModels;

namespace Neoray.App.Views.Pages;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        // Shortcut boxes record the keys pressed instead of taking typed text.
        AddHandler(KeyDownEvent, OnHotkeyKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Each category starts at the top instead of keeping the previous one's scroll offset.</summary>
    private void OnCategoryChanged(object? sender, SelectionChangedEventArgs e) =>
        Scroller?.ScrollToHome();

    private static void OnHotkeyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox box || !box.Classes.Contains("hotkey"))
            return;
        e.Handled = true;
        if (e.Key is Key.Back or Key.Delete)
        {
            box.Text = "";
            return;
        }
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.Tab or Key.Escape or Key.System)
            return;
        var m = e.KeyModifiers;
        // A shortcut needs Ctrl or Alt, so plain typing in the app never triggers one.
        if (!m.HasFlag(KeyModifiers.Control) && !m.HasFlag(KeyModifiers.Alt))
            return;
        var parts = new System.Collections.Generic.List<string>();
        if (m.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (m.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (m.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        parts.Add(e.Key.ToString());
        box.Text = string.Join("+", parts);
    }

    /// <summary>"Choose…" next to a path: a file picker instead of typing the path.</summary>
    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string kind } || DataContext is not MainViewModel vm)
            return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var (title, patterns) = kind switch
        {
            "pac" => ("PAC file", new[] { "*.pac", "*.js" }),
            "core" => ("sing-box.exe or xray.exe", new[] { "*.exe" }),
            _ => ("Neoray backup", new[] { "*.zip", "*.json", "*.neoraybak" }),
        };
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Services.Loc.T(title),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Services.Loc.T(title)) { Patterns = patterns }, FilePickerFileTypes.All],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;
        switch (kind)
        {
            case "pac": vm.PacPath = path; break;
            case "core": vm.ExtraCorePath = path; break;
            default: vm.ImportBackupPath = path; break;
        }
    }
}
