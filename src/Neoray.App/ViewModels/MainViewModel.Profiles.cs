using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>A connection profile: what kind of connection the user wants.</summary>
public sealed partial class ConnectProfileOption(string id, string title, string description, string iconKey) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string IconKey { get; } = iconKey;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A location the Smart profile can be limited to ("" = anywhere).</summary>
public sealed partial class LocationOption(string code, string label, string? flag) : ObservableObject
{
    public string Code { get; } = code;
    public string Label { get; } = label;
    public string? Flag { get; } = flag;
    public bool HasFlag => Flag is not null;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Connection profiles:
///   Manual  – the server the user picked, settings as they are.
///   Smart   – fastest working server (optionally within one country); switches when it fails.
///   Gaming  – Smart's server choice plus TUN (every game), no mux, no TLS fragmenting.
///   Privacy – TUN, kill switch, Safeguard with leak tests, everything through the VPN.
/// Picking a profile applies its preset to the settings right away, so the rest of the UI shows it.
/// </summary>
public partial class MainViewModel
{
    public IReadOnlyList<ConnectProfileOption> ConnectProfiles { get; } =
    [
        new("Manual", "Manual", "The server you pick, your own settings.", "IcPin"),
        new("Smart", "Smart", "Finds the fastest working server and switches if it stops.", "IcSparkle"),
        new("Gaming", "Gaming", "Lowest ping, every game through TUN, no extra latency.", "IcGamepad"),
        new("Privacy", "Privacy", "TUN, kill switch, all traffic tunneled, leak tests on.", "IcLock"),
    ];

    public ObservableCollection<LocationOption> SmartLocations { get; } = new();

    [ObservableProperty] private string _connectProfileId = "Manual";
    [ObservableProperty] private string _smartLocation = "";

    private CancellationTokenSource? _watchdogCts;

    public ConnectProfileOption CurrentConnectProfile =>
        ConnectProfiles.FirstOrDefault(p => p.Id == ConnectProfileId) ?? ConnectProfiles[0];

    /// <summary>Smart and Gaming choose the server themselves.</summary>
    public bool UsesAutoServer => ConnectProfileId is "Smart" or "Gaming";

    public string SmartLocationLabel =>
        SmartLocations.FirstOrDefault(l => l.Code == SmartLocation)?.Label ?? "Any location";

    /// <summary>The line under the orb: what pressing connect will do.</summary>
    public string ConnectTargetText => HasAutoPick
        ? SelectedServerDisplay
        : UsesAutoServer
            ? (string.IsNullOrEmpty(SmartLocation) ? Loc.T("Fastest server") : Loc.F("Fastest in {0}", Loc.T(SmartLocationLabel)))
            : SelectedServerDisplay;

    partial void OnConnectProfileIdChanged(string value)
    {
        foreach (var p in ConnectProfiles)
            p.IsSelected = p.Id == value;
        OnPropertyChanged(nameof(CurrentConnectProfile));
        OnPropertyChanged(nameof(UsesAutoServer));
        OnPropertyChanged(nameof(ConnectTargetText));
        if (!UsesAutoServer)
            StopWatchdog();
        _autoPickedId = null;
        SyncRowStates();
    }

    partial void OnSmartLocationChanged(string value)
    {
        foreach (var l in SmartLocations)
            l.IsSelected = l.Code == value;
        OnPropertyChanged(nameof(SmartLocationLabel));
        _autoPickedId = null;
        SyncRowStates();
    }

    private void InitProfiles()
    {
        Profiles.CollectionChanged += (_, _) => RebuildLocations();
        RebuildLocations();
        OnConnectProfileIdChanged(ConnectProfileId);
    }

    /// <summary>Called from ApplySettingsToVm so the profile survives restarts.</summary>
    private void LoadProfileSettings(AppSettings s)
    {
        ConnectProfileId = ConnectProfiles.Any(p => p.Id == s.ConnectionProfile) ? s.ConnectionProfile : "Manual";
        SmartLocation = s.SmartLocation ?? "";
    }

    private void RebuildLocations()
    {
        var codes = Profiles.Select(p => p.FlagCode).Where(c => !string.IsNullOrEmpty(c))
            .Select(c => c!.ToUpperInvariant()).Distinct().OrderBy(LocationName).ToList();
        SmartLocations.Clear();
        SmartLocations.Add(new LocationOption("", "Any location", null));
        foreach (var code in codes)
            SmartLocations.Add(new LocationOption(code, LocationName(code), code.ToLowerInvariant()));
        foreach (var l in SmartLocations)
            l.IsSelected = l.Code == SmartLocation;
        OnPropertyChanged(nameof(SmartLocationLabel));
    }

    private static string LocationName(string code) => CountryName(code) ?? code;

    [RelayCommand]
    private async Task SelectConnectProfileAsync(string? id)
    {
        if (id is null || ConnectProfiles.All(p => p.Id != id))
            return;

        var s = await _engine.GetSettingsAsync();
        // Privacy forces everything through the VPN; leaving it goes back to Smart routing (the default).
        if (s.ConnectionProfile == "Privacy" && id != "Privacy" && s.RoutingMode == RoutingMode.Global)
            s.RoutingMode = RoutingMode.Smart;
        s.ConnectionProfile = id;
        switch (id)
        {
            case "Gaming":
                s.ConnectionMode = ConnectionMode.Tun;
                s.MuxEnabled = false;       // mux adds head-of-line blocking
                s.FragmentEnabled = false;  // fragmenting the TLS hello costs a round trip
                s.SniffingEnabled = true;
                break;
            case "Privacy":
                s.ConnectionMode = ConnectionMode.Tun;
                s.RoutingMode = RoutingMode.Global;
                s.SafeguardEnabled = true;
                s.SafeguardKillSwitch = true;
                s.SafeguardDnsLeakTest = true;
                break;
        }
        await _engine.SaveSettingsAsync(s);
        ApplySettingsToVm(s);

        var preset = CurrentConnectProfile;
        Toast($"{preset.Title} profile", IsConnected ? preset.Description + " Reconnect to apply it." : preset.Description);
    }

    [RelayCommand]
    private async Task SelectSmartLocationAsync(string? code)
    {
        SmartLocation = code ?? "";
        var s = await _engine.GetSettingsAsync();
        s.SmartLocation = SmartLocation;
        await _engine.SaveSettingsAsync(s);
    }

    /// <summary>Connects for the current profile. Returns false if there was nothing to connect to.</summary>
    private async Task<bool> ConnectForProfileAsync()
    {
        if (!UsesAutoServer)
        {
            if (string.IsNullOrEmpty(SelectedProfileId))
                return false;
            await _engine.ConnectAsync(SelectedProfileId);
            return true;
        }

        await ConnectBestAsync(exclude: null);
        StartWatchdog();
        return true;
    }

    private async Task ConnectBestAsync(ISet<string>? exclude)
    {
        var all = await _engine.Database.ListProfilesAsync();
        var candidates = string.IsNullOrEmpty(SmartLocation)
            ? all.ToList()
            : all.Where(e => Profiles.FirstOrDefault(r => r.Id == e.Id)?.FlagCode?
                .Equals(SmartLocation, StringComparison.OrdinalIgnoreCase) == true).ToList();

        var progress = new Progress<string>(m => StatusMessage = m);
        var best = await _engine.Smart.ConnectBestAsync(candidates, exclude, progress);

        // Reflect the choice in the server list and the stage.
        _autoPickedId = best.Profile.Id;
        SelectedProfileId = best.Profile.Id;
        await RefreshSelectedLabelAsync();
        var row = Profiles.FirstOrDefault(r => r.Id == best.Profile.Id);
        if (row is not null)
            row.LatencyMs = best.LatencyMs;
    }

    // ── Watchdog: Smart/Gaming switch servers when the active one stops carrying traffic ──

    private void StartWatchdog()
    {
        StopWatchdog();
        var cts = new CancellationTokenSource();
        _watchdogCts = cts;
        _ = WatchdogLoopAsync(cts.Token);
    }

    private void StopWatchdog()
    {
        _watchdogCts?.Cancel();
        _watchdogCts = null;
    }

    private async Task WatchdogLoopAsync(CancellationToken ct)
    {
        var failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                if (!IsConnected || !UsesAutoServer)
                    return;

                var settings = await _engine.GetSettingsAsync(ct);
                var probe = await _engine.Connectivity.ProbeEgressAsync(settings, ct);
                failures = probe.Success ? 0 : failures + 1;
                if (failures < 2)
                    continue;

                // Two misses in a row (a minute): move to the next fastest server.
                var failed = SelectedProfileId;
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    Toast("Server stopped responding", "Switching to the next fastest server…");
                    ClearSafeguardReport();
                    await _engine.DisconnectAsync();
                    try
                    {
                        await ConnectBestAsync(failed is null ? null : new HashSet<string> { failed });
                        StatusMessage = "Switched to " + SelectedServerDisplay;
                    }
                    catch (Exception ex)
                    {
                        ShowNotice("Couldn't switch servers", ConnectivityService.Unwrap(ex).Message, canDownload: false);
                    }
                    SyncConnectButtonClasses();
                });
                failures = 0;
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }
}
