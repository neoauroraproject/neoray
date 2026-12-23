using System.Collections.Generic;
using System.Linq;
using Neoray.App.Services;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>What the routing mode means right now, in words and flags: the Home card and the top of the Routing page.</summary>
public partial class MainViewModel
{
    /// <summary>Countries whose sites really go direct now (they only count in Smart mode).</summary>
    public IReadOnlyList<DirectCountryOption> ActiveDirectCountries =>
        IsRouteSmart ? DirectCountries.Where(c => c.IsOn).ToList() : [];

    public bool HasActiveDirectCountries => ActiveDirectCountries.Count > 0;
    public bool NoActiveDirectCountries => !HasActiveDirectCountries;

    public string RoutingTitle => Loc.T(RoutingMode switch
    {
        RoutingMode.Global => "Everything through the VPN",
        RoutingMode.Direct => "Everything direct",
        _ => "Smart",
    });

    public string RoutingIcon => RoutingMode switch
    {
        RoutingMode.Global => "IcGlobe",
        RoutingMode.Direct => "IcArrowRight",
        _ => "IcRoute",
    };

    private string DirectNames => string.Join(Loc.IsRtl ? "، " : ", ", ActiveDirectCountries.Select(c => Loc.T(c.Name)));

    public string RoutingDetail => RoutingMode switch
    {
        RoutingMode.Global when !(AppsInForce && IsAppsOnly) => Loc.T("No country goes direct"),
        RoutingMode.Direct => Loc.T("Nothing uses the VPN"),
        _ when AppsInForce && IsAppsOnly => Loc.F("Only {0} through the VPN", ProgramsText),
        _ => HasActiveDirectCountries ? Loc.F("{0}: direct · the rest: VPN", DirectNames) : Loc.T("All countries go through the VPN"),
    };

    private int RuleCount(RuleAction a) => RoutingMode == RoutingMode.Smart ? Rules.Count(r => r.Action == a) : 0;

    private static string WithRules(string text, int rules) =>
        rules == 0 ? text : text + " · " + (rules == 1 ? Loc.T("1 rule of yours") : Loc.F("{0} rules of yours", rules));

    /// <summary>The "direct" lane on the Routing page.</summary>
    public string DirectLaneText => AppsInForce && IsAppsOnly ? Loc.T("All other programs") : WithApps(WithRules(RoutingMode switch
    {
        RoutingMode.Global => Loc.T("Nothing"),
        RoutingMode.Direct => Loc.T("All traffic"),
        _ => HasActiveDirectCountries ? Loc.F("Sites of {0}", DirectNames) : Loc.T("Only your home network"),
    }, RuleCount(RuleAction.Direct)));

    /// <summary>The flags explain "sites of…"; beside "all other programs" they would only confuse.</summary>
    public bool ShowLaneFlags => !(AppsInForce && IsAppsOnly);

    private string WithApps(string text) => AppsInForce && IsAppsSkip ? text + " · " + ProgramsText : text;

    /// <summary>The "VPN" lane.</summary>
    public string VpnLaneText => AppsInForce && IsAppsOnly ? Loc.F("Only {0}", ProgramsText) : WithRules(RoutingMode switch
    {
        RoutingMode.Global => Loc.T("All traffic"),
        RoutingMode.Direct => Loc.T("Nothing"),
        _ => HasActiveDirectCountries ? Loc.T("Everything else") : Loc.T("All other traffic"),
    }, RuleCount(RuleAction.Proxy));

    private void NotifyRoutingCard()
    {
        NotifyApps();
        OnPropertyChanged(nameof(ActiveDirectCountries));
        OnPropertyChanged(nameof(HasActiveDirectCountries));
        OnPropertyChanged(nameof(NoActiveDirectCountries));
        OnPropertyChanged(nameof(RoutingTitle));
        OnPropertyChanged(nameof(RoutingIcon));
        OnPropertyChanged(nameof(RoutingDetail));
        OnPropertyChanged(nameof(DirectLaneText));
        OnPropertyChanged(nameof(ShowLaneFlags));
        OnPropertyChanged(nameof(VpnLaneText));
    }

    // ── Server choice card on Home ──

    public string ServerChoiceIcon => CurrentConnectProfile.IconKey;
    public string ServerChoiceTitle => Loc.T(CurrentConnectProfile.Title);

    /// <summary>Under the title: the country Smart and Gaming look in, or the server you picked.</summary>
    public string ServerChoicePlace => UsesAutoServer ? Loc.T(SmartLocationLabel) : SelectedServerDisplay;

    public string? ServerChoiceFlag => UsesAutoServer
        ? SmartLocations.FirstOrDefault(l => l.Code == SmartLocation)?.Flag
        : SelectedRow?.FlagCode;

    public bool HasServerChoiceFlag => !string.IsNullOrEmpty(ServerChoiceFlag);

    private void NotifyServerChoice()
    {
        OnPropertyChanged(nameof(ServerChoiceIcon));
        OnPropertyChanged(nameof(ServerChoiceTitle));
        OnPropertyChanged(nameof(ServerChoicePlace));
        OnPropertyChanged(nameof(ServerChoiceFlag));
        OnPropertyChanged(nameof(HasServerChoiceFlag));
    }
}
