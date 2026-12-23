using System;
using Neoray.App.Services;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>One AI service on the Safeguard page.</summary>
public sealed partial class AiServiceRow(string id, string name) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(Hint), nameof(IsOk), nameof(IsGeo), nameof(IsChallenge), nameof(IsError), nameof(IsPending))]
    private AiAccessState? _state;

    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private int _ms;

    public bool IsPending => State is null;
    public bool IsOk => State == AiAccessState.Ok;
    public bool IsGeo => State == AiAccessState.Geo;
    public bool IsChallenge => State == AiAccessState.Challenge;
    public bool IsError => State == AiAccessState.Error;

    public string StatusText => IsChecking ? "Checking" : State switch
    {
        AiAccessState.Ok => "Works",
        AiAccessState.Geo => "Region blocked",
        AiAccessState.Challenge => "IP blocked",
        AiAccessState.Error => "Error",
        _ => "Not checked",
    };

    /// <summary>What to do about it: the cure differs per state (see AiAccessService).</summary>
    public string Hint => State switch
    {
        AiAccessState.Ok => Ms > 0 ? Loc.F("Opens from this exit · {0} ms", Ms) : "Opens from this exit",
        AiAccessState.Geo => "Not offered in this country: pick a server in another country.",
        AiAccessState.Challenge => "This IP gets a captcha or block: try another server.",
        AiAccessState.Error => string.IsNullOrEmpty(Detail) ? "The request failed." : Detail,
        _ => "",
    };

    partial void OnIsCheckingChanged(bool value) => OnPropertyChanged(nameof(StatusText));
    partial void OnMsChanged(int value) => OnPropertyChanged(nameof(Hint));
    partial void OnDetailChanged(string value) => OnPropertyChanged(nameof(Hint));
}

public partial class MainViewModel
{
    public ObservableCollection<AiServiceRow> AiServices { get; } =
        new(AiAccessService.Services.Select(s => new AiServiceRow(s.Id, s.Name)));

    [ObservableProperty] private bool _showAiTab;
    [ObservableProperty] private bool _aiChecking;
    [ObservableProperty] private string _aiSummary = "Checks whether ChatGPT, Claude, Gemini and others open from your exit.";

    [RelayCommand]
    private void SetShieldTab(string? tab) => ShowAiTab = tab == "ai";

    /// <summary>Through the VPN when connected, otherwise from the real connection.</summary>
    [RelayCommand]
    private async Task CheckAiServicesAsync()
    {
        if (AiChecking)
            return;
        AiChecking = true;
        var viaVpn = IsConnected;
        AiSummary = viaVpn ? "Checking through the VPN…" : "Checking from your real connection…";
        foreach (var row in AiServices)
            row.IsChecking = true;
        try
        {
            var settings = await _engine.GetSettingsAsync();
            var results = await Task.Run(() => _engine.AiAccess.CheckAllAsync(settings, throughCore: viaVpn));
            foreach (var r in results)
            {
                var row = AiServices.FirstOrDefault(x => x.Id == r.Id);
                if (row is null)
                    continue;
                row.Detail = r.Detail ?? "";
                row.Ms = r.Ms;
                row.State = r.State;
            }

            var ok = results.Count(r => r.State == AiAccessState.Ok);
            var blocked = results.Where(r => r.State is AiAccessState.Geo or AiAccessState.Challenge).Select(r => r.Name).ToList();
            var where = viaVpn ? (string.IsNullOrEmpty(ExitCountry) ? "this server" : ExitCountry) : "your real connection";
            AiSummary = blocked.Count == 0
                ? Loc.F("{0} of {1} open from {2}.", ok, results.Count, Loc.T(where))
                : Loc.F("{0} of {1} open from {2}. Blocked: {3}.", ok, results.Count, Loc.T(where), string.Join(", ", blocked));
        }
        catch (Exception ex)
        {
            AiSummary = Loc.F("Check failed: {0}", ConnectivityService.Unwrap(ex).Message);
        }
        finally
        {
            foreach (var row in AiServices)
                row.IsChecking = false;
            AiChecking = false;
        }
    }

    /// <summary>Runs after every connect (results belong to that exit) and resets on disconnect.</summary>
    private void OnConnectionChangedForAi(bool connected)
    {
        if (connected)
        {
            _ = CheckAiServicesAsync();
            return;
        }
        foreach (var row in AiServices)
        {
            row.State = null;
            row.Detail = "";
            row.Ms = 0;
        }
        AiSummary = "Checks whether ChatGPT, Claude, Gemini and others open from your exit.";
    }
}
