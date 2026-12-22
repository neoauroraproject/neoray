using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Neoray.App.Services;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// Keeps the VPN up once the user connected: brings it back when the core exits, when the
/// server stops carrying traffic, or when the network changes under it. Only the user's own
/// Disconnect ends this.
/// </summary>
public partial class MainViewModel
{
    // The user wants to be online through the VPN: set on every Connected, cleared only by
    // the user's own Disconnect.
    private bool _stayConnected;
    private CancellationTokenSource? _healthCts;
    private CancellationTokenSource? _recoverCts;
    private CancellationTokenSource? _netCheckCts;

    [ObservableProperty]
    private bool _isReconnecting;

    [ObservableProperty]
    private string _reconnectText = "";

    // Seconds before each try: the first goes at once, later ones back off.
    private static readonly int[] RetryDelays = [0, 3, 5, 10, 15, 30];

    private void InitReconnect()
    {
        _engine.Connection.Dropped += (_, reason) =>
        {
            FileLog.Write("drop", reason);
            Dispatcher.UIThread.Post(() => BeginRecover("The connection dropped", excludeCurrent: false));
        };
        NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.UIThread.Post(OnNetworkChanged);
        NetworkChange.NetworkAvailabilityChanged += (_, _) => Dispatcher.UIThread.Post(OnNetworkChanged);
    }

    partial void OnIsReconnectingChanged(bool value)
    {
        OnPropertyChanged(nameof(ConnectButtonText));
        SyncConnectButtonClasses();
        NotifyStage();
    }

    partial void OnReconnectTextChanged(string value) => OnPropertyChanged(nameof(HomeSubtitle));

    /// <summary>Called on every Connected.</summary>
    private void OnConnectedForReconnect()
    {
        _stayConnected = true;
        StartHealth();
    }

    /// <summary>The user pressed Disconnect (or quit): stop every automatic reconnect.</summary>
    private void StopStayingConnected()
    {
        _stayConnected = false;
        _healthCts?.Cancel();
        _healthCts = null;
        _netCheckCts?.Cancel();
        _netCheckCts = null;
        _recoverCts?.Cancel();
        _recoverCts = null;
        IsReconnecting = false;
        ReconnectText = "";
    }

    // ── Health: is traffic still getting through? ────────────────────────────

    private void StartHealth()
    {
        _healthCts?.Cancel();
        var cts = new CancellationTokenSource();
        _healthCts = cts;
        _ = HealthLoopAsync(cts.Token);
    }

    private async Task HealthLoopAsync(CancellationToken ct)
    {
        var failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // After a miss, look again soon instead of waiting a full round.
                await Task.Delay(TimeSpan.FromSeconds(failures > 0 ? 8 : 25), ct);
                if (!IsConnected || _recoverCts is not null)
                    return;

                if (await EgressOkAsync(ct))
                {
                    failures = 0;
                    continue;
                }

                failures++;
                FileLog.Write("health", $"no traffic through the tunnel ({failures})");
                if (failures < 2)
                    continue;

                // Smart/Gaming move to another server; Manual keeps the one the user picked.
                BeginRecover("Server stopped responding", excludeCurrent: UsesAutoServer);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    private async Task<bool> EgressOkAsync(CancellationToken ct)
    {
        try
        {
            var settings = await _engine.GetSettingsAsync(ct);
            return (await _engine.Connectivity.ProbeEgressAsync(settings, ct)).Success;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    // ── Network changes (Wi-Fi ↔ cable, new Wi-Fi, sleep/resume) ─────────────

    private void OnNetworkChanged()
    {
        if (!_stayConnected || _recoverCts is not null)
            return;
        _netCheckCts?.Cancel();
        var cts = new CancellationTokenSource();
        _netCheckCts = cts;
        _ = CheckAfterNetworkChangeAsync(cts.Token);
    }

    private async Task CheckAfterNetworkChangeAsync(CancellationToken ct)
    {
        try
        {
            // Adapters settle for a moment; our own tunnel coming up also raises this event.
            for (var i = 0; i < 2; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), ct);
                if (!IsConnected || _recoverCts is not null)
                    return;
                if (await EgressOkAsync(ct))
                    return;
            }
            FileLog.Write("net", "network changed and the tunnel stopped carrying traffic");
            BeginRecover("Network changed", excludeCurrent: false);
        }
        catch (OperationCanceledException)
        {
            // a newer change took over
        }
    }

    // ── Recovery ──────────────────────────────────────────────────────────────

    private void BeginRecover(string why, bool excludeCurrent)
    {
        if (!_stayConnected || _recoverCts is not null)
            return;
        _healthCts?.Cancel();
        _healthCts = null;
        var cts = new CancellationTokenSource();
        _recoverCts = cts;
        _ = RecoverLoopAsync(why, excludeCurrent ? SelectedProfileId : null, cts);
    }

    private async Task RecoverLoopAsync(string why, string? failedId, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        IsReconnecting = true;
        FileLog.Write("reconnect", why);
        try
        {
            for (var attempt = 1; !ct.IsCancellationRequested; attempt++)
            {
                for (var left = RetryDelays[Math.Min(attempt - 1, RetryDelays.Length - 1)]; left > 0; left--)
                {
                    ReconnectText = Loc.F("{0}. Trying again in {1} s…", Loc.T(why), left);
                    await Task.Delay(1000, ct);
                }

                // No network at all: wait for it rather than burning tries.
                while (!NetworkInterface.GetIsNetworkAvailable())
                {
                    ReconnectText = Loc.T("Waiting for the network…");
                    await Task.Delay(2000, ct);
                }

                ReconnectText = Loc.F("Reconnecting… (try {0})", attempt);
                try
                {
                    // With the kill switch on, keep it in place: ConnectAsync replaces the core itself.
                    if (!_engine.Safeguard.KillSwitchActive && ConnectionState != Neoray.Engine.Models.ConnectionState.Disconnected)
                        await _engine.DisconnectAsync(ct);
                    ct.ThrowIfCancellationRequested();

                    if (UsesAutoServer)
                        await ConnectBestAsync(failedId is null ? null : new HashSet<string> { failedId });
                    else if (!string.IsNullOrEmpty(SelectedProfileId))
                        await _engine.ConnectAsync(SelectedProfileId, ct);
                    else
                        return;

                    if (ct.IsCancellationRequested)
                        return;
                    FileLog.Write("reconnect", $"back online after {attempt} tr{(attempt == 1 ? "y" : "ies")}");
                    StatusMessage = "Reconnected";
                    Toast("Reconnected", UsesAutoServer ? SelectedServerDisplay : "Your connection is back.");
                    KillSwitchActive = _engine.Safeguard.KillSwitchActive;
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    FileLog.Write("reconnect", $"try {attempt} failed: {ConnectivityService.Unwrap(ex).Message}");
                    // Only the first Smart try skips the server that just failed; after that any may do.
                    failedId = null;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the user disconnected
        }
        finally
        {
            if (_recoverCts == cts)
            {
                _recoverCts = null;
                IsReconnecting = false;
                ReconnectText = "";
            }
            cts.Dispose();
            SyncConnectButtonClasses();
        }
    }
}
