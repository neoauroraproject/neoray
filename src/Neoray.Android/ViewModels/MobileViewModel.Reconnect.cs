using Android.Net;
using Neoray.Android.Host;
using Neoray.Android.Platform;
using Neoray.Engine.Models;

namespace Neoray.Android.ViewModels;

/// <summary>
/// Keeps the VPN up once the user connected: brings it back when the tunnel stops on its own or
/// stops carrying traffic (a network switch, a server that went quiet). Only the user's own
/// Disconnect ends this. Android itself restarting a killed service is NeoVpnService's part.
/// </summary>
public sealed partial class MobileViewModel
{
    // Set once a connection is verified; cleared by any Disconnect the app asks for.
    private volatile bool _stayConnected;
    private volatile bool _lastVerifyOk;
    private CancellationTokenSource? _healthCts;
    private CancellationTokenSource? _recoverCts;

    /// <summary>While true the bridge reports "connecting" with stage "reconnect" and the reason.</summary>
    private bool IsReconnecting => _recoverCts is not null;

    private static readonly int[] RetryDelays = [0, 3, 5, 10, 15, 30];

    /// <summary>A connection was verified (VerifyAsync).</summary>
    private void OnVerified(bool ok)
    {
        _lastVerifyOk = ok;
        if (!ok || _wantOff)
            return;
        _stayConnected = true;
        StartHealth();
    }

    /// <summary>Any Disconnect the app asks for: no automatic reconnect after it.</summary>
    private void StopStayingConnected()
    {
        _stayConnected = false;
        _healthCts?.Cancel();
        _healthCts = null;
        var recover = Interlocked.Exchange(ref _recoverCts, null);
        recover?.Cancel();
    }

    /// <summary>The tunnel reported Stopped; the app did not ask for it.</summary>
    private void OnTunnelStoppedForReconnect()
    {
        if (_stayConnected && !IsReconnecting)
            BeginRecover("The connection dropped", excludeLive: false);
    }

    // ── Health ────────────────────────────────────────────────────────────────

    private void StartHealth()
    {
        _healthCts?.Cancel();
        var cts = new CancellationTokenSource();
        _healthCts = cts;
        _ = Task.Run(() => HealthLoopAsync(cts.Token));
    }

    private async Task HealthLoopAsync(CancellationToken ct)
    {
        var failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(failures > 0 ? 6 : 20), ct);
                if (!_stayConnected || IsReconnecting || _tunnel.State != TunnelState.Started)
                    return;
                var (ok, _) = await ProbeAsync(ct);
                failures = ok ? 0 : failures + 1;
                if (failures >= 2)
                {
                    Ui.Post(() => BeginRecover("Server stopped responding", excludeLive: UsesAutoServer));
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    // ── Recovery ──────────────────────────────────────────────────────────────

    private void BeginRecover(string why, bool excludeLive)
    {
        if (!_stayConnected || IsReconnecting)
            return;
        _healthCts?.Cancel();
        _healthCts = null;
        var cts = new CancellationTokenSource();
        _recoverCts = cts;
        var failed = excludeLive ? _liveProfileId : null;
        var target = _liveProfileId ?? SelectedProfileId;
        _ = Task.Run(() => RecoverLoopAsync(why, target, failed, cts));
    }

    private async Task RecoverLoopAsync(string why, string? target, string? failedId, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            for (var attempt = 1; !ct.IsCancellationRequested; attempt++)
            {
                for (var left = RetryDelays[Math.Min(attempt - 1, RetryDelays.Length - 1)]; left > 0; left--)
                {
                    await ShowReconnect(why, left, 0);
                    await Task.Delay(1000, ct);
                }

                while (!HasNetwork())
                {
                    await ShowReconnect("Waiting for the network…", 0, 0);
                    await Task.Delay(2000, ct);
                }

                // Another VPN app took over, or the user turned Neoray off in Android settings.
                if (VpnService.Prepare(_context) is not null)
                    return;

                await ShowReconnect(why, 0, attempt);

                if (_tunnel.State != TunnelState.Stopped)
                {
                    _tunnel.Stop();
                    for (var i = 0; i < 50 && _tunnel.State != TunnelState.Stopped; i++)
                        await Task.Delay(100, ct);
                }

                string? id = UsesAutoServer ? await PickFastestAsync(failedId) : target;
                failedId = null; // only the first Smart try skips the server that just failed
                if (id is null)
                    return;

                _lastVerifyOk = false;
                await OnUi(() => ConnectAsync(id));

                // Up to 30 s: the tunnel starts and one request gets through (VerifyAsync).
                for (var i = 0; i < 60 && !ct.IsCancellationRequested; i++)
                {
                    await Task.Delay(500, ct);
                    if (ConnectionState == ConnectionState.Connected || _tunnel.State == TunnelState.Stopped && i > 4)
                        break;
                }
                if (ConnectionState == ConnectionState.Connected && _lastVerifyOk)
                {
                    Ui.Post(() => Notify("Reconnected", "Your connection is back."));
                    return;
                }
                if (UsesAutoServer)
                    failedId = id;
            }
        }
        catch (OperationCanceledException)
        {
            // the user disconnected
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _recoverCts, null, cts) == cts)
            {
                Ui.Post(() =>
                {
                    if (ConnectionState == ConnectionState.Connected && _lastVerifyOk)
                        return;
                    // Gave up (permission gone): show the plain stopped state.
                    _stayConnected = false;
                    if (_tunnel.State == TunnelState.Stopped)
                        ConnectionState = ConnectionState.Disconnected;
                    StateWriter.Schedule();
                });
            }
            cts.Dispose();
            Ui.Post(StateWriter.Schedule);
        }
    }

    // What the Home screen shows while reconnecting; the UI translates and formats it.
    private string _reconnectWhy = "";
    private int _reconnectIn;
    private int _reconnectTry;

    private Task ShowReconnect(string why, int retryIn, int attempt) => OnUi(() =>
    {
        _reconnectWhy = why;
        _reconnectIn = retryIn;
        _reconnectTry = attempt;
        StateWriter.Schedule();
        return Task.CompletedTask;
    });

    private bool HasNetwork()
    {
        try
        {
            var cm = (ConnectivityManager?)_context.GetSystemService(global::Android.Content.Context.ConnectivityService);
            return cm?.ActiveNetwork is not null;
        }
        catch
        {
            return true;
        }
    }

    private static Task OnUi(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui.Post(async () =>
        {
            try
            {
                await action();
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }
}
