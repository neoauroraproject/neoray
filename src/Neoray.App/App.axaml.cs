using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Neoray.App.Views;
using Neoray.Engine;

namespace Neoray.App;

public partial class App : Application
{
    public static AppEngine Engine { get; private set; } = null!;
    public static string[] StartupArgs { get; set; } = [];

    /// <summary>Set when Neoray was relaunched elevated to finish a TUN connect.</summary>
    public const string ResumeTunArg = "--resume-tun";

    /// <summary>Set when Neoray restarts itself (a new language): wait for the old copy to exit.</summary>
    public const string RestartArg = "--restart";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Engine = new AppEngine(Environment.GetEnvironmentVariable("NEORAY_HOME"));
        Services.FileLog.Init(Engine.Paths.Logs);
        Services.Loc.Init(Engine.Paths.Root);
        Resources["ContentControlThemeFontFamily"] = new Avalonia.Media.FontFamily(Services.Loc.FontFamily);
        // Persian letters join: any letter spacing (headings use a tight one) breaks the words apart.
        if (Services.Loc.IsRtl)
            Avalonia.Controls.TextBlock.LetterSpacingProperty.Changed.AddClassHandler<Avalonia.Controls.TextBlock>((tb, _) =>
            {
                if (tb.LetterSpacing != 0) tb.LetterSpacing = 0;
            });
        // Menus glide in once they are on screen (Motion.axaml), and start over the next time they open.
        Avalonia.Controls.Control.LoadedEvent.AddClassHandler<Avalonia.Controls.FlyoutPresenter>((menu, _) => menu.Classes.Set("in", true));
        Avalonia.Controls.Control.UnloadedEvent.AddClassHandler<Avalonia.Controls.FlyoutPresenter>((menu, _) => menu.Classes.Set("in", false));
        // The core's info lines name every site visited: only problems go to the file on disk
        // (the Logs page still shows everything while the app runs).
        Engine.Connection.CoreOutput += (_, line) =>
        {
            if (Services.FileLog.IsProblem(line))
                Services.FileLog.Write("core", line);
        };
        Engine.Connection.StateChanged += (_, state) => Services.FileLog.Write("state", state.ToString());
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Services.FileLog.Write("crash", e.ExceptionObject?.ToString() ?? "");
        TaskScheduler.UnobservedTaskException += (_, e) => Services.FileLog.Write("task", e.Exception.ToString());
        _ = Engine.InitializeAsync();
        ListenForShowRequests();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            StartTray(window);
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            desktop.MainWindow.Closing += (_, e) =>
            {
                // Minimize to tray instead of closing.
                if (!_quitting)
                {
                    e.Cancel = true;
                    desktop.MainWindow.Hide();
                }
            };

            desktop.ShutdownRequested += async (_, e) =>
            {
                try { await Engine.DisconnectAsync(); } catch { /* best-effort */ }
                await Engine.DisposeAsync();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static bool _quitting;

    /// <summary>A second launch signals this event (see Program); bring our window forward.</summary>
    private static void ListenForShowRequests()
    {
        EventWaitHandle show;
        try
        {
            show = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        }
        catch (Exception ex)
        {
            Services.FileLog.Write("app", "show event unavailable: " + ex.Message);
            return;
        }
        var thread = new Thread(() =>
        {
            while (show.WaitOne())
            {
                Dispatcher.UIThread.Post(() =>
                {
                    (Current as App)?.ShowWindow();
                    // A second launch may have left a .neoray file or a link to add.
                    if (MainWindow?.ViewModel is { } vm)
                        _ = vm.ProcessInboxAsync();
                });
            }
        })
        { IsBackground = true, Name = "neoray-show" };
        thread.Start();
    }

    private static MainWindow? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow;

    private static Services.TrayIconHost? _tray;
    private static TrayMenu? _trayMenu;

    /// <summary>The icon next to the clock: click opens the window, right click our own menu.</summary>
    private void StartTray(MainWindow window)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            var tray = new Services.TrayIconHost();
            _tray = tray;
            tray.Clicked += ShowWindow;
            tray.NotificationClicked += ShowWindow;
            tray.MenuRequested += at =>
            {
                _trayMenu?.Close();
                var menu = new TrayMenu(at, tab =>
                {
                    ShowWindow();
                    window.ViewModel.SelectedTab = tab;
                }) { DataContext = window.ViewModel };
                menu.Closed += (_, _) => { if (_trayMenu == menu) _trayMenu = null; };
                _trayMenu = menu;
                menu.Show();
            };
            var vm = window.ViewModel;
            vm.ShowWindowsNotification = (title, body, problem) =>
                tray.Notify(title, body, problem ? Services.NotifyKind.Warning : Services.NotifyKind.Info);
            void Tip() => tray.SetTip("Neoray · " + Services.Loc.Message(vm.HomeTitle)
                + (vm.IsConnected ? "\n" + Services.Loc.Message(vm.ConnectTargetText) : ""));
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(vm.HomeTitle) or nameof(vm.ConnectTargetText))
                    Tip();
            };
            Tip();
        }
        catch (Exception ex)
        {
            Services.FileLog.Write("tray", ex.Message);
        }
    }

    /// <summary>Disconnects, tears down the engine and exits (tray Quit, restart as Administrator).</summary>
    public static void Quit()
    {
        _quitting = true;
        _tray?.Dispose(); // or the icon lingers until the pointer passes over it
        _tray = null;
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try { Engine.DisconnectAsync().Wait(2000); } catch { /* ignore */ }
            try { Engine.DisposeAsync().AsTask().Wait(2000); } catch { /* ignore */ }
            desktop.Shutdown();
        }
        Environment.Exit(0);
    }

    private void ShowWindow()
    {
        var w = MainWindow;
        if (w is null) return;
        w.Show();
        w.WindowState = WindowState.Normal;
        w.Activate();
    }
}
