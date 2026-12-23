using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>A country whose sites and IPs can skip the VPN.</summary>
public sealed partial class DirectCountryOption(string code, string name) : ObservableObject
{
    public string Code { get; } = code;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isOn;
}

/// <summary>
/// "Direct countries" for Smart routing: geosite/geoip rule sets from GitHub
/// (Chocolate4U for Iran, SagerNet for the rest) send local traffic straight out.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<DirectCountryOption> DirectCountries { get; } =
        new(GeoRuleService.Regions.Select(r => new DirectCountryOption(r.Code, r.Name)));

    [ObservableProperty] private string _directCountriesNote = "";

    private void LoadDirectCountries(AppSettings s)
    {
        var on = new HashSet<string>(s.DirectCountries ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var c in DirectCountries)
            c.IsOn = on.Contains(c.Code);
        UpdateDirectCountriesNote(s);
    }

    private void UpdateDirectCountriesNote(AppSettings s)
    {
        if (s.RoutingMode != RoutingMode.Smart)
            DirectCountriesNote = "Only used in Smart mode.";
        else if (_engine.GeoRules.HasMissing(s.DirectCountries))
            DirectCountriesNote = "Rule lists download on first connect; until then only the country's own domains (.ir, .ru …) go direct.";
        else
            DirectCountriesNote = "";
        NotifyRoutingCard();
    }

    [RelayCommand]
    private async Task ToggleDirectCountryAsync(string code)
    {
        var option = DirectCountries.FirstOrDefault(c => c.Code == code);
        if (option is null)
            return;
        option.IsOn = !option.IsOn;

        AppSettings s = await _engine.GetSettingsAsync();
        s.DirectCountries = DirectCountries.Where(c => c.IsOn).Select(c => c.Code).ToList();
        await _engine.SaveSettingsAsync(s);
        UpdateDirectCountriesNote(s);

        if (option.IsOn)
            _ = RefreshGeoRulesAsync(s, refreshStale: false);

        Toast(option.IsOn ? Loc.F("{0} goes direct now", Loc.T(option.Name)) : Loc.F("{0} goes through the VPN now", Loc.T(option.Name)), "", ToastKind.Info);
        if (s.RoutingMode == RoutingMode.Smart)
            await ApplyRoutingChangeAsync();
    }

    /// <summary>Connected: fetch missing or week-old rule sets through the tunnel (GitHub may be filtered).</summary>
    private void OnConnectionChangedForGeo(bool connected)
    {
        if (!connected)
            return;
        _ = Task.Run(async () =>
        {
            AppSettings s = await _engine.GetSettingsAsync();
            if (s.RoutingMode == RoutingMode.Smart)
                await RefreshGeoRulesAsync(s, refreshStale: true);
        });
    }

    private async Task RefreshGeoRulesAsync(AppSettings s, bool refreshStale)
    {
        try
        {
            var missingBefore = _engine.GeoRules.HasMissing(s.DirectCountries);
            IWebProxy? proxy = IsConnected ? new WebProxy($"http://127.0.0.1:{s.MixedPort}") : null;
            var written = await _engine.GeoRules.EnsureAsync(s.DirectCountries, proxy, refreshStale);
            if (written > 0)
            {
                FileLog.Write("geo", $"updated {written} rule set(s) for {string.Join(",", s.DirectCountries)}");
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    UpdateDirectCountriesNote(s);
                    if (missingBefore && IsConnected)
                        Toast("Country rules ready", "Reconnect to send these countries' sites direct.");
                });
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("geo", "rule set refresh failed: " + ex.Message);
        }
    }
}
