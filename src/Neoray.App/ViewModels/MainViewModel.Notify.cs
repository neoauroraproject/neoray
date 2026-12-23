using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Neoray.App.Services;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>
/// Connected / disconnected / dropped / kill switch, told both ways: a card inside the app and a Windows
/// notification, which is the one that reaches you when Neoray sits in the tray.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Set by the app: shows a Windows notification (title, text, is it a problem).</summary>
    public Action<string, string, bool>? ShowWindowsNotification { get; set; }

    [ObservableProperty] private bool _windowsNotifications = true;

    private enum Told { Nothing, Connected, Disconnected, Dropped }

    // Starts as "disconnected": opening the app isn't news.
    private Told _told = Told.Disconnected;
    private CancellationTokenSource? _tellCts;

    /// <summary>
    /// Changing a setting or a server disconnects and connects again within moments. Only where things
    /// settle is worth a message, so a disconnect waits a little before it is announced.
    /// </summary>
    private void QueueConnectionNews(ConnectionState state)
    {
        _tellCts?.Cancel();
        if (state is ConnectionState.Connecting)
            return;
        var cts = new CancellationTokenSource();
        _tellCts = cts;
        _ = TellAsync(state, cts.Token);
    }

    private async Task TellAsync(ConnectionState state, CancellationToken ct)
    {
        try { await Task.Delay(state == ConnectionState.Connected ? 400 : 1500, ct); }
        catch (OperationCanceledException) { return; }
        if (ConnectionState != state)
            return;

        if (state == ConnectionState.Connected)
        {
            if (_told == Told.Connected)
                return;
            var again = _told == Told.Dropped;
            _told = Told.Connected;
            Announce(again ? "Reconnected" : "Connected",
                Loc.F("Through {0}", SelectedServerDisplay) + " · " + Loc.T(IsProxyMode ? "Proxy" : "TUN · all apps"), ToastKind.Good);
        }
        else if (_stayConnected)
        {
            TellDropped();
        }
        else if (_told is Told.Connected or Told.Dropped)
        {
            _told = Told.Disconnected;
            Announce("Disconnected", "Traffic now uses your own internet connection.", ToastKind.Info);
        }
    }

    /// <summary>The connection fell over by itself: said at once, with what the kill switch is doing about it.</summary>
    private void TellDropped()
    {
        if (_told != Told.Connected)
            return;
        _told = Told.Dropped;
        _tellCts?.Cancel();
        if (_engine.Safeguard.KillSwitchActive)
            Announce("Kill switch is on: internet blocked", "The VPN dropped. Nothing leaves this PC until Neoray reconnects.", ToastKind.Bad);
        else
            Announce("The VPN dropped", "Neoray is reconnecting. Until then, traffic may use your own connection.", ToastKind.Warn);
    }

    private void Announce(string title, string body, ToastKind kind)
    {
        Toast(title, body, kind);
        if (!WindowsNotifications)
            return;
        try { ShowWindowsNotification?.Invoke(Loc.Message(title), Loc.Message(body), kind is ToastKind.Bad or ToastKind.Warn); }
        catch (Exception ex) { FileLog.Write("notify", ex.Message); }
    }

    partial void OnWindowsNotificationsChanged(bool value)
    {
        if (!_loadingSettings)
            _ = PersistWindowsNotificationsAsync(value);
    }

    private async Task PersistWindowsNotificationsAsync(bool on)
    {
        try
        {
            var s = await _engine.GetSettingsAsync();
            s.WindowsNotifications = on;
            await _engine.SaveSettingsAsync(s);
        }
        catch (Exception ex)
        {
            Toast("Couldn't save the settings", ex.Message);
        }
    }
}
