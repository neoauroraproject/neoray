using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Neoray.App.ViewModels;

namespace Neoray.App.Views;

/// <summary>Right-click menu of the tray icon. Closes as soon as something else is clicked.</summary>
public partial class TrayMenu : Window
{
    private readonly PixelPoint _at;
    private readonly Action<AppTab> _open;

    public TrayMenu() : this(default, _ => { }) { }

    public TrayMenu(PixelPoint at, Action<AppTab> open)
    {
        InitializeComponent();
        _at = at;
        _open = open;
        Classes.Set("motion", Motion.MotionSystem.IsEnabled);
        if (Services.Loc.IsRtl)
        {
            Classes.Add("rtl");
            Card.FlowDirection = FlowDirection.RightToLeft;
        }
        Opened += (_, _) =>
        {
            PlaceNear(_at);
            Activate();
            Card.Classes.Add("in"); // glides in (Motion.axaml)
        };
        SizeChanged += (_, _) => PlaceNear(_at); // the speed row comes and goes
        Deactivated += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Beside the pointer, but always whole on the screen and clear of the taskbar, wherever that is.</summary>
    private void PlaceNear(PixelPoint at)
    {
        var screen = Screens.ScreenFromPoint(at) ?? Screens.Primary;
        if (screen is null)
            return;
        var w = (int)Math.Ceiling(Bounds.Width * screen.Scaling);
        var h = (int)Math.Ceiling(Bounds.Height * screen.Scaling);
        var area = screen.WorkingArea;
        var x = Math.Clamp(at.X - w / 2, area.X, Math.Max(area.X, area.Right - w));
        var y = at.Y - h >= area.Y ? at.Y - h : at.Y;
        y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - h));
        Position = new PixelPoint(x, y);
    }

    private void OnOpen(object? sender, RoutedEventArgs e)
    {
        var tab = sender is Control { Tag: string name } && Enum.TryParse<AppTab>(name, out var t) ? t : AppTab.Home;
        Close();
        _open(tab);
    }

    private void OnQuit(object? sender, RoutedEventArgs e)
    {
        Close();
        App.Quit();
    }
}
