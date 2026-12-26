namespace Neoray.Engine.Models;

/// <summary>
/// Application-wide settings persisted as JSON in the settings table.
/// </summary>
public sealed class AppSettings
{
    public int MixedPort { get; set; } = 2080;

    /// <summary>Manual | Smart | Gaming | Privacy (see MainViewModel.Profiles).</summary>
    public string ConnectionProfile { get; set; } = "Manual";

    /// <summary>Smart/Gaming: two-letter country to pick servers from; empty = any.</summary>
    public string SmartLocation { get; set; } = "";

    public int HttpPort { get; set; } = 2081;

    public int SocksPort { get; set; } = 2082;

    public string RemoteDns { get; set; } = "https://1.1.1.1/dns-query";

    public string DirectDns { get; set; } = "local";

    public bool FakeDns { get; set; }

    /// <summary>prefer_ipv4 | prefer_ipv6 | ipv4_only | ipv6_only</summary>
    public string DnsStrategy { get; set; } = "prefer_ipv4";

    public string? CustomDnsJson { get; set; }

    public bool SniffingEnabled { get; set; } = true;

    public bool AllowLan { get; set; }

    public string InboundUser { get; set; } = "";

    public string InboundPass { get; set; } = "";

    /// <summary>Off | Global | Pac</summary>
    public string SystemProxyMode { get; set; } = "Global";

    public string? PacPath { get; set; }

    /// <summary>sing-box tun stack: system, gvisor, mixed.</summary>
    public string TunStack { get; set; } = "mixed";

    public string TunInterfaceName { get; set; } = "neoray-tun";

    public int TunMtu { get; set; } = 9000;

    public bool TunStrictRoute { get; set; } = true;

    public bool TunIpv6 { get; set; }

    public string TunAddress { get; set; } = "172.19.0.1/30";

    /// <summary>When true, LAN/private ranges also go through the tunnel.</summary>
    public bool TunDisablePrivateBypass { get; set; }

    public bool AutoStart { get; set; }

    public bool AutoConnectOnStart { get; set; }

    public bool HideOnStart { get; set; }

    public bool StartMinimal { get; set; }

    /// <summary>GeoIP / Geosite download source identifier.</summary>
    public string GeoSource { get; set; } = "Loyalsoldier";

    public CoreKind CorePreference { get; set; } = CoreKind.SingBox;

    public string ExtraCorePath { get; set; } = "";

    public bool MuxEnabled { get; set; }

    public bool FragmentEnabled { get; set; }

    public ConnectionMode ConnectionMode { get; set; } = ConnectionMode.Tun;

    public RoutingMode RoutingMode { get; set; } = RoutingMode.Smart;

    /// <summary>Countries (geoip/geosite codes such as "ir") that bypass the tunnel in Smart routing.</summary>
    public List<string> DirectCountries { get; set; } = ["ir"];

    /// <summary>stable | beta</summary>
    public string UpdateChannel { get; set; } = "stable";

    /// <summary>stable | beta, for the sing-box and Xray cores.</summary>
    public string SingBoxChannel { get; set; } = "stable";
    public string XrayChannel { get; set; } = "stable";

    /// <summary>Persian was just chosen and routing set for Iran: say so once after the restart.</summary>
    public bool AnnounceIranRouting { get; set; }

    public bool AutoCheckUpdate { get; set; } = true;

    public bool MotionEnabled { get; set; } = true;

    /// <summary>light | dark | system</summary>
    public string Theme { get; set; } = "system";

    public string Language { get; set; } = "en";

    /// <summary>GitHub owner/repo for app updates.</summary>
    public string UpdateRepo { get; set; } = "neoauroraproject/neoray";

    public string? SelectedProfileId { get; set; }

    public string ProxyBypass { get; set; } =
        "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";

    /// <summary>Windows notifications when the VPN connects, disconnects or drops.</summary>
    public bool WindowsNotifications { get; set; } = true;

    public string HotkeyShow { get; set; } = "Ctrl+Shift+N";

    public string HotkeyToggleProxy { get; set; } = "Ctrl+Shift+P";

    public string HotkeyToggleTun { get; set; } = "Ctrl+Shift+T";

    public string WebDavUrl { get; set; } = "";

    public string WebDavUser { get; set; } = "";

    public string WebDavPass { get; set; } = "";

    /// <summary>RealDelay (HTTP request through the server) | Tcp (connect to the server's port).</summary>
    public string PingMethod { get; set; } = "RealDelay";

    /// <summary>URL fetched through each server for a real-delay ping.</summary>
    public string PingTestUrl { get; set; } = "https://www.gstatic.com/generate_204";

    /// <summary>Large file streamed through a server for its speed test (never saved to disk).</summary>
    public string SpeedTestUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes=1000000000";

    /// <summary>How long a speed test downloads for.</summary>
    public int SpeedTestSeconds { get; set; } = 20;

    /// <summary>Servers pinged at the same time.</summary>
    public int PingConcurrency { get; set; } = 16;

    /// <summary>Refresh every subscription each time Neoray starts.</summary>
    public bool UpdateSubscriptionsOnStart { get; set; } = true;

    /// <summary>Send a hashed device id with subscription requests, for panels that limit devices (HWID).</summary>
    public bool SendDeviceId { get; set; } = true;

    /// <summary>Which programs use the VPN (TUN mode).</summary>
    public AppRoutingMode AppRouting { get; set; } = AppRoutingMode.Off;

    /// <summary>Programs <see cref="AppRouting"/> is about: a path or a file name. Matched by file name, so an update that moves the program changes nothing.</summary>
    public List<string> RoutedApps { get; set; } = [];

    /// <summary>The same choice on Android, as package names. Empty on Windows.</summary>
    public List<string> RoutedPackages { get; set; } = [];

    /// <summary>Loopback port for sing-box's Clash API (live traffic stats). 0 disables it.</summary>
    public int ClashApiPort { get; set; } = 9097;

    // ── Safeguard ────────────────────────────────────────────────────────────

    /// <summary>Master switch: verify exit location and harden the system after connecting.</summary>
    public bool SafeguardEnabled { get; set; } = true;

    /// <summary>Switch the Windows time zone to the exit location's zone (restored on disconnect).</summary>
    public bool SafeguardSyncTimezone { get; set; } = true;

    /// <summary>Switch the Windows home region (GeoName) to the exit country (restored on disconnect).</summary>
    public bool SafeguardSyncRegion { get; set; } = true;

    /// <summary>Deny Windows Location Services to apps while connected (restored on disconnect).</summary>
    public bool SafeguardBlockLocation { get; set; } = true;

    /// <summary>
    /// TUN only: block all traffic outside the tunnel, including after a core crash. Off by default:
    /// while the app reconnects it would leave the user with no internet at all.
    /// </summary>
    public bool SafeguardKillSwitch { get; set; }

    /// <summary>
    /// Which one-time default changes were applied to settings saved by older versions.
    /// 1: the kill switch became off by default (0.3.4).
    /// </summary>
    public int DefaultsRevision { get; set; }

    /// <summary>Run the DNS leak test (uses the public bash.ws leak-test service through the tunnel).</summary>
    public bool SafeguardDnsLeakTest { get; set; } = true;

    /// <summary>Seconds between exit-IP checks while connected; 0 disables monitoring.</summary>
    public int SafeguardMonitorSeconds { get; set; } = 180;
}
