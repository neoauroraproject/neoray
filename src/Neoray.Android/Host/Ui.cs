using Android.OS;

namespace Neoray.Android.Host;

/// <summary>The main thread: the core's state lives there, as it did on Avalonia's UI thread.</summary>
public static class Ui
{
    private static readonly Handler Main = new(Looper.MainLooper!);

    public static bool IsMain => Looper.MyLooper() == Looper.MainLooper;

    public static void Post(Action action) => Main.Post(action);

    public static void PostDelayed(Action action, long ms) => Main.PostDelayed(action, ms);
}

/// <summary>A repeating tick on the main thread (DispatcherTimer's replacement).</summary>
public sealed class UiTimer
{
    private bool _running;
    private int _generation;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);

    public event EventHandler? Tick;

    public void Start()
    {
        if (_running) return;
        _running = true;
        Schedule(++_generation);
    }

    public void Stop()
    {
        _running = false;
        _generation++;
    }

    private void Schedule(int generation) => Ui.PostDelayed(() =>
    {
        if (!_running || generation != _generation) return;
        Tick?.Invoke(this, EventArgs.Empty);
        Schedule(generation);
    }, (long)Interval.TotalMilliseconds);
}
