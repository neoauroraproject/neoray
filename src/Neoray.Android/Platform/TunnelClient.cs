using Android.Content;
using Android.OS;

namespace Neoray.Android.Platform;

public enum TunnelState
{
    Stopped = 0,
    Starting = 1,
    Started = 2,
    Stopping = 3,
}

/// <summary>
/// The C# side of the tunnel: starts and stops <c>dev.neoproject.neoray.tunnel.NeoVpnService</c>
/// (Java/…/NeoVpnService.java) with intents and hears its state back as a broadcast, so no Java
/// binding is needed. The constants here must match TunnelContract.java.
/// </summary>
public sealed class TunnelClient : IDisposable
{
    private const string ServiceClass = "dev.neoproject.neoray.tunnel.NeoVpnService";
    private const string ActionStart = "dev.neoproject.neoray.tunnel.START";
    private const string ActionStop = "dev.neoproject.neoray.tunnel.STOP";
    private const string ActionHold = "dev.neoproject.neoray.tunnel.HOLD";
    private const string ActionStatus = "dev.neoproject.neoray.tunnel.STATUS";
    private const string ExtraConfigPath = "config_path";
    private const string ExtraXrayPath = "xray_path";
    private const string ExtraTitle = "title";
    private const string ExtraState = "state";
    private const string ExtraError = "error";

    private readonly Context _context;
    private readonly StatusReceiver _receiver;

    public TunnelClient(Context context)
    {
        _context = context.ApplicationContext ?? context;
        _receiver = new StatusReceiver(this);
        var filter = new IntentFilter(ActionStatus);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
            _context.RegisterReceiver(_receiver, filter, ReceiverFlags.NotExported);
        else
            _context.RegisterReceiver(_receiver, filter);
        State = ReadServiceState();
    }

    public TunnelState State { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Raised on the main thread with the new state and, for a failed start, the reason.</summary>
    public event Action<TunnelState, string?>? StateChanged;

    /// <summary>
    /// Starts the VPN with a sing-box config and, for a server only Xray can speak to, the config of the
    /// Xray behind it. The VPN permission must already be granted.
    /// </summary>
    public void Start(string configJson, string? xrayJson, string title)
    {
        var path = Path.Combine(_context.FilesDir!.AbsolutePath, "tunnel-config.json");
        File.WriteAllText(path, configJson);
        var intent = new Intent(ActionStart)
            .SetClassName(_context, ServiceClass)
            .PutExtra(ExtraConfigPath, path)
            .PutExtra(ExtraTitle, title);
        if (xrayJson is not null)
        {
            var xrayPath = Path.Combine(_context.FilesDir!.AbsolutePath, "tunnel-xray.json");
            File.WriteAllText(xrayPath, xrayJson);
            intent.PutExtra(ExtraXrayPath, xrayPath);
        }
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            _context.StartForegroundService(intent);
        else
            _context.StartService(intent);
    }

    /// <summary>
    /// Shows the service's notification before there is a config to run: a widget's tap leaves only
    /// moments in which Android lets the app start it. <see cref="Start"/> or <see cref="Stop"/> follows.
    /// </summary>
    public void Hold()
    {
        var intent = new Intent(ActionHold).SetClassName(_context, ServiceClass);
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O) _context.StartForegroundService(intent);
            else _context.StartService(intent);
        }
        catch (Java.Lang.IllegalStateException) { /* not allowed now: connecting may still work */ }
    }

    public void Stop()
    {
        var intent = new Intent(ActionStop).SetClassName(_context, ServiceClass);
        // A plain startService is enough to deliver STOP to a running foreground service.
        try { _context.StartService(intent); } catch (Java.Lang.IllegalStateException) { /* not running */ }
    }

    /// <summary>The service's new state: from the bridge, or from the broadcast when the core was not up yet.</summary>
    public void Report(TunnelState state, string? error)
    {
        State = state;
        LastError = error;
        StateChanged?.Invoke(state, error);
    }

    /// <summary>The service's own state, read once at start-up (the app may open while the VPN runs).</summary>
    private static TunnelState ReadServiceState()
    {
        try
        {
            var cls = Java.Lang.Class.ForName(ServiceClass);
            var method = cls.GetMethod("currentState");
            var value = method.Invoke(null) as Java.Lang.Integer;
            return value is null ? TunnelState.Stopped : (TunnelState)value.IntValue();
        }
        catch (Java.Lang.Exception)
        {
            return TunnelState.Stopped;
        }
    }

    public void Dispose()
    {
        try { _context.UnregisterReceiver(_receiver); } catch (Java.Lang.IllegalArgumentException) { }
        _receiver.Dispose();
    }

    private sealed class StatusReceiver(TunnelClient owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent?.Action != ActionStatus) return;
            var state = (TunnelState)intent.GetIntExtra(ExtraState, 0);
            var error = intent.GetStringExtra(ExtraError);
            owner.Report(state, error);
        }
    }
}
