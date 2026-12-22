using Neoray.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>
/// Words and small switches the Neoray 2 screens need on top of the existing state: one calm
/// status line, the IP hidden until asked for, and which top-bar button is current.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Country flag of the server Connect will use (Home's server row).</summary>
    [ObservableProperty] private string? _selectedServerFlag;

    /// <summary>The IP stays masked on screen until the user asks to see it.</summary>
    [ObservableProperty] private bool _revealIp;

    /// <summary>Routing and Logs live under Settings now, so the Settings button stays lit there.</summary>
    public bool IsSettingsAreaVisible =>
        SelectedTab is AppTab.Settings or AppTab.Routes or AppTab.Tools;

    public bool IsConnecting => ConnectionState == ConnectionState.Connecting || IsReconnecting;

    public string HomeTitle => IsReconnecting ? "Reconnecting…" : ConnectionState switch
    {
        ConnectionState.Connected => "You're protected",
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Error => "Couldn't connect",
        _ => "Not connected",
    };

    public string HomeSubtitle => IsReconnecting ? ReconnectText : ConnectionState switch
    {
        ConnectionState.Connected => HasExitCountry
            ? Loc.F("Websites see you in {0}", ExitCountry)
            : "Finding where websites see you…",
        ConnectionState.Connecting => "Starting the tunnel",
        ConnectionState.Error => string.IsNullOrWhiteSpace(StatusMessage) ? "Try another server" : StatusMessage,
        _ => "Press the button to connect",
    };

    public string BadgeText => IsReconnecting ? "Reconnecting" : ConnectionState switch
    {
        ConnectionState.Connected => "Protected",
        ConnectionState.Connecting => "Connecting",
        ConnectionState.Error => "Not connected",
        _ => "Off",
    };

    private bool HasExitCountry => IsConnected && !string.IsNullOrWhiteSpace(ExitCountry);

    /// <summary>Where websites see you: the exit while connected, your own location otherwise.</summary>
    public string LocationTitle =>
        HasExitCountry ? ExitCountry
        : IsConnected ? "Locating…"
        : HomeCountry;

    private string RawIp => IsConnected ? ExitIp : HomeIp == "—" ? "" : HomeIp;

    public string LocationIpText =>
        string.IsNullOrWhiteSpace(RawIp) ? ""
        : RevealIp ? RawIp
        : "•••.•••.•••.•••";

    private string Mask(string ip) =>
        string.IsNullOrWhiteSpace(ip) || ip == "—" ? "—" : RevealIp ? ip : "•••.•••.•••.•••";

    /// <summary>Your own IP, hidden until you ask (screenshots get shared).</summary>
    public string HomeIpText => Mask(HomeIp);

    public string ExitIpText => Mask(ExitIp);

    public bool HasLocationIp => !string.IsNullOrWhiteSpace(RawIp);

    public string RevealIpLabel => RevealIp ? "Hide IP addresses" : "Show IP addresses";

    /// <summary>Protection is only scored once connected; before that the tile explains instead of alarming.</summary>
    public string ScoreNote =>
        HasSafeguardReport ? SafeguardGrade
        : IsConnected ? "Checking for leaks…"
        : "Scored after you connect";

    public bool HasScore => HasSafeguardReport;

    /// <summary>Last measured ping of the server Connect will use.</summary>
    public string PingValue => SelectedProfileLatencyMs is > 0 and var ms ? ms.ToString() : "—";

    /// <summary>The server Connect will use, for the details panel on Servers.</summary>
    public ProfileRow? SelectedRow => Profiles.FirstOrDefault(r => r.Id == SelectedProfileId);

    public bool HasSelectedRow => SelectedRow is not null;

    public bool HasPing => SelectedProfileLatencyMs is > 0;

    public string KillSwitchTileText => KillSwitchEnabled ? "On" : "Off";

    partial void OnRevealIpChanged(bool value) => NotifyRedesign();

    [RelayCommand]
    private void ToggleRevealIp() => RevealIp = !RevealIp;

    [RelayCommand]
    private void ToggleKillSwitch() => KillSwitchEnabled = !KillSwitchEnabled;

    /// <summary>Called whenever the stage changes (see NotifyStage).</summary>
    private void NotifyRedesign()
    {
        OnPropertyChanged(nameof(IsConnecting));
        OnPropertyChanged(nameof(HomeTitle));
        OnPropertyChanged(nameof(HomeSubtitle));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(LocationTitle));
        OnPropertyChanged(nameof(LocationIpText));
        OnPropertyChanged(nameof(HasLocationIp));
        OnPropertyChanged(nameof(RevealIpLabel));
        OnPropertyChanged(nameof(ScoreNote));
        OnPropertyChanged(nameof(HasScore));
        OnPropertyChanged(nameof(KillSwitchTileText));
        OnPropertyChanged(nameof(HasPing));
        OnPropertyChanged(nameof(HomeIpText));
        OnPropertyChanged(nameof(ExitIpText));
    }

    /// <summary>From a subscription's usage page to its servers, with that list already chosen.</summary>
    [RelayCommand]
    private void OpenGroupInServers(string? id)
    {
        var tab = GroupTabs.FirstOrDefault(t => t.Id == id);
        if (tab is not null) SelectedGroupTab = tab;
        GoTab("Servers");
    }
}
