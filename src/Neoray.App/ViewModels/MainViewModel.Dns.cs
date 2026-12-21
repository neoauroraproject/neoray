using System;
using System.Collections.Generic;
using System.Linq;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

/// <summary>A DNS server to pick from a list instead of typing its address.</summary>
public sealed record DnsPreset(string Name, string Address, string Note)
{
    public bool IsCustom => Address.Length == 0;
    public string NameText => Loc.T(Name);
    public string Detail => IsCustom ? Loc.T("Type any address") : Address == "local" ? Loc.T(Note) : $"{Address}  ·  {Loc.T(Note)}";
}

/// <summary>
/// DNS is picked from lists. Remote DNS answers for sites that go through the VPN (asked through the
/// tunnel, so encrypted resolvers abroad are the point); direct DNS answers for sites that skip it
/// (your own network's or a nearby resolver). "Custom…" shows a box for any other address.
/// </summary>
public partial class MainViewModel
{
    private const string EncryptedDoH = "Encrypted (DoH)";
    private const string EncryptedDoT = "Encrypted (DoT)";

    public static IReadOnlyList<DnsPreset> RemoteDnsPresets { get; } =
    [
        new("Cloudflare", "https://1.1.1.1/dns-query", EncryptedDoH),
        new("Cloudflare · blocks malware", "https://1.1.1.2/dns-query", EncryptedDoH),
        new("Cloudflare · family", "https://1.1.1.3/dns-query", EncryptedDoH),
        new("Google", "https://8.8.8.8/dns-query", EncryptedDoH),
        new("Quad9 · blocks malware", "https://9.9.9.9/dns-query", EncryptedDoH),
        new("AdGuard · blocks ads", "https://94.140.14.14/dns-query", EncryptedDoH),
        new("AdGuard · family", "https://94.140.14.15/dns-query", EncryptedDoH),
        new("AdGuard · no filtering", "https://94.140.14.140/dns-query", EncryptedDoH),
        new("Mullvad", "https://dns.mullvad.net/dns-query", EncryptedDoH),
        new("Mullvad · blocks ads", "https://adblock.dns.mullvad.net/dns-query", EncryptedDoH),
        new("Control D · no filtering", "https://freedns.controld.com/p0", EncryptedDoH),
        new("Control D · blocks malware", "https://freedns.controld.com/p1", EncryptedDoH),
        new("Control D · blocks ads", "https://freedns.controld.com/p2", EncryptedDoH),
        new("OpenDNS", "https://doh.opendns.com/dns-query", EncryptedDoH),
        new("OpenDNS · family", "https://doh.familyshield.opendns.com/dns-query", EncryptedDoH),
        new("CleanBrowsing · security", "https://doh.cleanbrowsing.org/doh/security-filter/", EncryptedDoH),
        new("CleanBrowsing · family", "https://doh.cleanbrowsing.org/doh/family-filter/", EncryptedDoH),
        new("DNS.SB", "https://doh.dns.sb/dns-query", EncryptedDoH),
        new("NextDNS · no filtering", "https://dns.nextdns.io/dns-query", EncryptedDoH),
        new("Cloudflare", "tls://1.1.1.1", EncryptedDoT),
        new("Google", "tls://8.8.8.8", EncryptedDoT),
        new("Quad9", "tls://9.9.9.9", EncryptedDoT),
        new("AdGuard", "tls://94.140.14.14", EncryptedDoT),
        new("Cloudflare", "1.1.1.1", "Plain"),
        new("Google", "8.8.8.8", "Plain"),
        new("Quad9", "9.9.9.9", "Plain"),
        new("Custom…", "", ""),
    ];

    public static IReadOnlyList<DnsPreset> DirectDnsPresets { get; } =
    [
        new("Your network's DNS", "local", "Recommended: what Windows already uses"),
        new("Shecan", "178.22.122.100", "Iran"),
        new("Electro", "78.157.42.100", "Iran"),
        new("403.online", "10.202.10.202", "Iran"),
        new("Begzar", "185.55.226.26", "Iran"),
        new("Radar Game", "10.202.10.10", "Iran · games"),
        new("Shatel", "85.15.1.14", "Iran"),
        new("Pishgaman", "5.202.100.100", "Iran"),
        new("Yandex", "77.88.8.8", "Russia"),
        new("Yandex · safe", "77.88.8.88", "Russia"),
        new("AliDNS", "223.5.5.5", "China"),
        new("DNSPod", "119.29.29.29", "China"),
        new("114DNS", "114.114.114.114", "China"),
        new("Cloudflare", "1.1.1.1", "Plain"),
        new("Google", "8.8.8.8", "Plain"),
        new("Quad9", "9.9.9.9", "Plain"),
        new("AdGuard · blocks ads", "94.140.14.14", "Plain"),
        new("Cloudflare", "https://1.1.1.1/dns-query", EncryptedDoH),
        new("Google", "https://8.8.8.8/dns-query", EncryptedDoH),
        new("AliDNS", "https://223.5.5.5/dns-query", EncryptedDoH),
        new("Custom…", "", ""),
    ];

    private bool _remoteDnsCustomPicked;
    private bool _directDnsCustomPicked;

    private static DnsPreset? Match(IReadOnlyList<DnsPreset> list, string? address) =>
        list.FirstOrDefault(p => !p.IsCustom && string.Equals(p.Address, address?.Trim(), StringComparison.OrdinalIgnoreCase));

    public DnsPreset RemoteDnsChoice
    {
        get => (_remoteDnsCustomPicked ? null : Match(RemoteDnsPresets, SettingsDnsRemote)) ?? RemoteDnsPresets[^1];
        set
        {
            if (value is null) return;
            _remoteDnsCustomPicked = value.IsCustom;
            if (!value.IsCustom) SettingsDnsRemote = value.Address;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRemoteDnsCustom));
        }
    }

    public DnsPreset DirectDnsChoice
    {
        get => (_directDnsCustomPicked ? null : Match(DirectDnsPresets, SettingsDnsDirect)) ?? DirectDnsPresets[^1];
        set
        {
            if (value is null) return;
            _directDnsCustomPicked = value.IsCustom;
            if (!value.IsCustom) SettingsDnsDirect = value.Address;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDirectDnsCustom));
        }
    }

    public bool IsRemoteDnsCustom => RemoteDnsChoice.IsCustom;
    public bool IsDirectDnsCustom => DirectDnsChoice.IsCustom;

    partial void OnSettingsDnsRemoteChanged(string value)
    {
        OnPropertyChanged(nameof(RemoteDnsChoice));
        OnPropertyChanged(nameof(IsRemoteDnsCustom));
    }

    partial void OnSettingsDnsDirectChanged(string value)
    {
        OnPropertyChanged(nameof(DirectDnsChoice));
        OnPropertyChanged(nameof(IsDirectDnsCustom));
    }
}
