using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Neoray.App.ViewModels;

/// <summary>
/// Home's ping is the real delay, measured like the server list does (an HTTP request through the
/// server to the ping test address, warm-up then best of two), never a TCP connect to the address.
/// Connected: through the running core, every 30 s. Not connected: a background test of the
/// selected server, at most once every 5 minutes per server.
/// </summary>
public partial class MainViewModel
{
    private DispatcherTimer? _homePingTimer;
    private bool _homePingRunning;
    private readonly Dictionary<string, DateTime> _homePingAt = new();

    private void QueueHomePing()
    {
        if (_homePingTimer is null)
        {
            _homePingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _homePingTimer.Tick += (_, _) => { if (IsConnected && IsHomeVisible) _ = MeasureHomePingAsync(force: true); };
            _homePingTimer.Start();
        }
        DispatcherTimer.RunOnce(() => _ = MeasureHomePingAsync(force: IsConnected), TimeSpan.FromSeconds(IsConnected ? 1.5 : 0.8));
    }

    private async Task MeasureHomePingAsync(bool force)
    {
        var id = SelectedProfileId;
        if (_homePingRunning || string.IsNullOrEmpty(id))
            return;
        if (!IsConnected)
        {
            // Not while something else is connecting or testing every server.
            if (ConnectionState != Neoray.Engine.Models.ConnectionState.Disconnected || IsBusy || Profiles.Any(r => r.IsPingTesting))
                return;
            if (!force && _homePingAt.TryGetValue(id, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(5))
                return;
        }
        _homePingRunning = true;
        _homePingAt[id] = DateTime.UtcNow;
        try
        {
            var settings = await _engine.GetSettingsAsync();
            int? ms;
            if (IsConnected)
            {
                ms = await Task.Run(() => _engine.SpeedTest.MeasureRealDelayViaProxyAsync(settings.MixedPort, settings.PingTestUrl));
                if (ms is not null)
                    await _engine.Database.UpdateLatencyAsync(id, ms);
            }
            else
            {
                var entity = await _engine.Database.GetProfileAsync(id);
                if (entity is null) return;
                ms = await Task.Run(() => _engine.SpeedTest.MeasureAndStoreAsync(entity, _engine.Database, settings, "RealDelay"));
            }
            if (id != SelectedProfileId) return;
            if (ms is null && IsConnected) return; // one lost request while connected: keep the last number
            SelectedProfileLatencyMs = ms;
            if (Profiles.FirstOrDefault(r => r.Id == id) is { } row)
                row.LatencyMs = ms;
            OnPropertyChanged(nameof(PingValue));
            OnPropertyChanged(nameof(HasPing));
            OnPropertyChanged("SignalLabel");
        }
        catch (Exception ex)
        {
            Services.FileLog.Write("ping", ex.Message);
        }
        finally
        {
            _homePingRunning = false;
        }
    }
}
