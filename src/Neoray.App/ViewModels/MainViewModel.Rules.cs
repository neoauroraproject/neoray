using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using MatchType = Neoray.Engine.Models.MatchType;

namespace Neoray.App.ViewModels;

/// <summary>Routing page: your own rules for a site, an IP range or a program.</summary>
public partial class MainViewModel
{
    /// <summary>What a new rule does: "Proxy" (through the VPN), "Direct" or "Block".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewRuleProxy), nameof(IsNewRuleDirect), nameof(IsNewRuleBlock))]
    private string _newRuleAction = nameof(RuleAction.Proxy);

    public bool IsNewRuleProxy => NewRuleAction == nameof(RuleAction.Proxy);
    public bool IsNewRuleDirect => NewRuleAction == nameof(RuleAction.Direct);
    public bool IsNewRuleBlock => NewRuleAction == nameof(RuleAction.Block);

    public bool HasRules => Rules.Count > 0;

    [RelayCommand]
    private void SetNewRuleAction(string action) => NewRuleAction = action;

    [RelayCommand]
    private async Task AddRuleAsync()
    {
        var (pattern, kind) = ParseRulePattern(NewRulePattern);
        if (pattern is null)
        {
            Toast("Nothing to add", "Type a website like instagram.com, an IP range like 10.0.0.0/8, or a program like telegram.exe.");
            return;
        }
        var action = Enum.TryParse<RuleAction>(NewRuleAction, out var a) ? a : RuleAction.Proxy;
        if (Rules.Any(r => r.Pattern.Equals(pattern, StringComparison.OrdinalIgnoreCase) && r.Action == action))
        {
            NewRulePattern = "";
            return;
        }
        await _engine.Database.UpsertRouteRuleAsync(new RouteRule
        {
            Id = Guid.NewGuid().ToString("N"),
            MatchType = kind,
            Pattern = pattern,
            Action = action,
            SortOrder = Rules.Count,
        });
        NewRulePattern = "";
        await RefreshListsAsync();
        OnPropertyChanged(nameof(HasRules));
        NotifyRoutingCard();
        await ApplyRoutingChangeAsync();
    }

    [RelayCommand]
    private async Task RemoveRuleAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        await _engine.Database.DeleteRouteRuleAsync(id);
        await RefreshListsAsync();
        OnPropertyChanged(nameof(HasRules));
        NotifyRoutingCard();
        await ApplyRoutingChangeAsync();
    }

    /// <summary>Rules are part of the core's config: while connected, reconnect so the change is live.</summary>
    private async Task ApplyRoutingChangeAsync()
    {
        if (!IsConnected || SelectedProfileId is null) return;
        try
        {
            await _engine.DisconnectAsync();
            await _engine.ConnectAsync(SelectedProfileId);
        }
        catch (Exception ex)
        {
            Toast("Couldn't apply the new routing", ex.Message);
        }
    }

    /// <summary>
    /// What was typed → what the rule matches. "https://www.site.com/page" → site.com (and its subdomains),
    /// "10.0.0.0/8" or "1.2.3.4" → an IP range, "app.exe" → a program.
    /// </summary>
    internal static (string? Pattern, MatchType Kind) ParseRulePattern(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return (null, MatchType.Suffix);

        if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !t.Contains('/'))
            return (Path.GetFileName(t), MatchType.ProcessName);

        var slash = t.IndexOf('/');
        var ipPart = slash > 0 ? t[..slash] : t;
        if (IPAddress.TryParse(ipPart, out var ip))
        {
            if (slash > 0 && int.TryParse(t[(slash + 1)..], out var bits))
                return ($"{ip}/{bits}", MatchType.IpCidr);
            return ($"{ip}/{(ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 128 : 32)}", MatchType.IpCidr);
        }

        if (!t.Contains("://")) t = "http://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) || !uri.Host.Contains('.'))
            return (null, MatchType.Suffix);
        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        return (host, MatchType.Suffix);
    }

    internal static string RuleActionText(RuleAction action) => action switch
    {
        RuleAction.Direct => Loc.T("Direct"),
        RuleAction.Block => Loc.T("Block"),
        _ => Loc.T("VPN"),
    };

    internal static string RuleKindText(MatchType kind) => kind switch
    {
        MatchType.IpCidr => Loc.T("IP range"),
        MatchType.ProcessName => Loc.T("Program"),
        MatchType.Keyword => Loc.T("Contains"),
        MatchType.Domain => Loc.T("Exact site"),
        _ => Loc.T("Site and subdomains"),
    };
}
