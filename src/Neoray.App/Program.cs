using Avalonia;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Neoray.App;

internal static class Program
{
    private const string InstanceMutex = @"Local\Neoray.SingleInstance";
    public const string ShowEventName = @"Local\Neoray.Show";

    private static Mutex? _instance;

    [STAThread]
    public static int Main(string[] args)
    {
        // One Neoray per user session: a second copy would fight over ports, the TUN adapter and
        // the database. It asks the running one to show its window and exits.
        bool first;
        try
        {
            _instance = new Mutex(initiallyOwned: true, InstanceMutex, out first);
        }
        catch (UnauthorizedAccessException)
        {
            first = false; // created by an elevated copy we may not open
        }
        if (!first && _instance is not null && args.Contains(App.RestartArg))
        {
            // Restarting itself: the old copy is shutting down; take over once it has.
            try { first = _instance.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first && Environment.GetEnvironmentVariable("NEORAY_HOME") is null)
        {
            // Opened with a .neoray file or a neoray:// link while Neoray runs: hand it over.
            try
            {
                Services.LaunchInbox.Post(Services.LaunchInbox.DefaultRoot, Services.LaunchInbox.Normalize(args));
            }
            catch
            {
                // Nothing to hand over, or the data folder isn't writable: just show the window.
            }
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
            }
            catch
            {
                // The other copy is still starting; nothing to signal yet.
            }
            return 0;
        }

        App.StartupArgs = args;
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        catch (Exception ex)
        {
            ReportFatal(ex);
            return 1;
        }
        finally
        {
            try { _instance?.ReleaseMutex(); } catch { /* not owned */ }
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                // GPU through ANGLE (Direct3D) when it works; software rendering on VMs, remote desktop
                // and old or broken drivers, so the window never comes up blank.
                RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
                CompositionMode =
                [
                    Win32CompositionMode.WinUIComposition,
                    Win32CompositionMode.DirectComposition,
                    Win32CompositionMode.RedirectionSurface,
                ],
            })
            .WithInterFont()
            .LogToTrace();

    /// <summary>Startup failed before any window: log it and tell the user instead of vanishing.</summary>
    private static void ReportFatal(Exception ex)
    {
        string log = "";
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Neoray", "logs");
            Directory.CreateDirectory(dir);
            log = Path.Combine(dir, "startup-error.log");
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch
        {
            // Nothing else we can do.
        }

        try
        {
            MessageBoxW(IntPtr.Zero,
                $"Neoray could not start.\r\n\r\n{ex.Message}\r\n\r\nDetails were saved to:\r\n{log}",
                "Neoray", 0x10 /* MB_ICONERROR */);
        }
        catch
        {
            // No user32 (should not happen on Windows).
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
