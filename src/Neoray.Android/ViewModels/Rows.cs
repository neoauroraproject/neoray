using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Neoray.Engine.Safeguard;
using Neoray.Engine.Services;

namespace Neoray.Android.ViewModels;

// The list items the pages bind to. Names and texts match Neoray.App/ViewModels (ProfileRow, GroupTab,
// AiServiceRow, ConnectProfileOption, LocationOption, SafeguardCheckRow) so a page's markup reads the
// same on both. When one changes there, change it here too.

/// <summary>One server in a list.</summary>
public sealed partial class ProfileRow(string id, string name, string type, string groupId, int? latency) : ObservableObject
{
    private static readonly System.Text.RegularExpressions.Regex FlagEmoji =
        new(@"(\uD83C[\uDDE6-\uDDFF]){2}", System.Text.RegularExpressions.RegexOptions.Compiled);

    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Type { get; } = type;
    public string GroupId { get; } = groupId;
    public string? FlagCode { get; init; }
    public string Meta { get; init; } = "";

    /// <summary>"host:port"; empty for a locked or service server, whose address is never shown.</summary>
    public string Endpoint { get; init; } = "";
    public bool IsProtected { get; init; }
    public bool CanShare => !IsProtected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LatencyText), nameof(SignalLevel))]
    private int? _latencyMs = latency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LatencyText))]
    private bool _isPingTesting;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isViewed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectTip))]
    private bool _isLive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectTip))]
    private bool _isDialing;

    public string ConnectTip => IsLive ? "Disconnect" : IsDialing ? "Connecting… (tap to cancel)" : "Connect to this server";

    public string DisplayName => StripFlags(Name);

    public string Initials => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName[..Math.Min(2, DisplayName.Length)].ToUpperInvariant();

    public static string StripFlags(string? name)
    {
        var cleaned = FlagEmoji.Replace(name ?? "", "").Trim(' ', '-', '|', '·', '_', '\t');
        return cleaned.Length == 0 ? (name ?? "").Trim() : cleaned;
    }

    public string LatencyText =>
        IsPingTesting ? "…"
        : LatencyMs is > 0 ? $"{LatencyMs}ms"
        : LatencyMs is null ? "—" : "timeout";

    public int SignalLevel => LatencyMs switch
    {
        null or <= 0 => 0,
        < 150 => 4,
        < 300 => 3,
        < 600 => 2,
        _ => 1,
    };
}

/// <summary>A source of servers: All, a subscription, or a hand-made list.</summary>
public sealed partial class GroupTab(string id, string name, int count, bool isAll) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public bool IsAll { get; } = isAll;
    public bool IsSubscription { get; init; }
    public bool IsProtected { get; init; }
    public string? SourceText { get; init; }
    public string? UpdatedText { get; init; }
    public ObservableCollection<ProfileRow> Profiles { get; init; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(Detail))]
    private int _count = count;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuota), nameof(Detail))]
    private string? _quotaText;

    [ObservableProperty] private double _quotaPercent;
    [ObservableProperty] private bool _quotaWarn;
    [ObservableProperty] private bool _quotaBad;
    [ObservableProperty] private bool _isExpanded = true;

    public bool HasQuota => !string.IsNullOrEmpty(QuotaText);
    public string CountText => Count == 1 ? "1 server" : $"{Count} servers";
    public string Detail => HasQuota ? $"{CountText} · {QuotaText}" : CountText;
    public bool IsLocal => !IsAll && !IsSubscription && !IsProtected;
    public bool IsLink => IsSubscription && !IsProtected;
    public bool CanShare => !IsProtected;
}

/// <summary>A connection profile: Manual, Smart, Gaming or Privacy.</summary>
public sealed partial class ConnectProfileOption(string id, string title, string description, string iconKey) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string IconKey { get; } = iconKey;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A country Smart and Gaming may be limited to ("" = anywhere).</summary>
public sealed partial class LocationOption(string code, string label, string? flag) : ObservableObject
{
    public string Code { get; } = code;
    public string Label { get; } = label;
    public string? Flag { get; } = flag;
    public bool HasFlag => Flag is not null;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>One AI service on the Safeguard page.</summary>
public sealed partial class AiServiceRow(string id, string name) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(Hint), nameof(IsOk), nameof(IsGeo), nameof(IsChallenge))]
    private AiAccessState? _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    private string _detail = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    private int _ms;

    public bool IsOk => State == AiAccessState.Ok;
    public bool IsGeo => State == AiAccessState.Geo;
    public bool IsChallenge => State == AiAccessState.Challenge;

    public string StatusText => IsChecking ? "Checking" : State switch
    {
        AiAccessState.Ok => "Works",
        AiAccessState.Geo => "Region blocked",
        AiAccessState.Challenge => "IP blocked",
        AiAccessState.Error => "Error",
        _ => "Not checked",
    };

    public string Hint => State switch
    {
        AiAccessState.Ok => Ms > 0 ? $"Opens from this exit · {Ms} ms" : "Opens from this exit",
        AiAccessState.Geo => "Not offered in this country: pick a server in another country.",
        AiAccessState.Challenge => "This IP gets a captcha or block: try another server.",
        AiAccessState.Error => string.IsNullOrEmpty(Detail) ? "The request failed." : Detail,
        _ => "",
    };
}

/// <summary>One leak test result.</summary>
public sealed partial class SafeguardCheckRow(string title, string rawDetail, string statusText, string status) : ObservableObject
{
    // IPv4 and IPv6 addresses inside a check's text (unlike Windows, hidden with the page's eye
    // toggle: phone screenshots get shared).
    private static readonly System.Text.RegularExpressions.Regex Ip = new(
        @"\b(?:\d{1,3}\.){3}\d{1,3}\b|\b(?:[0-9a-fA-F]{1,4}:){2,7}[0-9a-fA-F]{0,4}\b",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public string Title { get; } = title;
    public string StatusText { get; } = statusText;
    /// <summary>pass | info | warn | leak.</summary>
    public string Status { get; } = status;
    public string RawDetail => rawDetail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Detail))]
    private bool _reveal;

    public string Detail => Reveal ? rawDetail : Ip.Replace(rawDetail, "•••.•••.•••.•••");

    public static SafeguardCheckRow From(SafeguardCheck c, bool reveal) => new(c.Title, c.Detail,
        c.Status switch { CheckStatus.Pass => "OK", CheckStatus.Info => "INFO", CheckStatus.Warn => "WARN", _ => "LEAK" },
        c.Status switch { CheckStatus.Pass => "pass", CheckStatus.Info => "info", CheckStatus.Warn => "warn", _ => "leak" }) { Reveal = reveal };
}

/// <summary>One subscription on the Usage page: what the provider reports.</summary>
public sealed class UsageCard
{
    public required string GroupId { get; init; }
    public required string Name { get; init; }
    public string? Host { get; init; }
    public bool HasQuota { get; init; }
    public string RemainingValue { get; init; } = "—";
    public string RemainingUnit { get; init; } = "";
    public string UsedText { get; init; } = "—";
    public string TotalText { get; init; } = "";
    public double UsedPercent { get; init; }
    public bool HasExpiry { get; init; }
    public string DaysValue { get; init; } = "—";
    public string ExpiryText { get; init; } = "No end date";
    public bool Warn { get; init; }
    public bool Bad { get; init; }
    public string UpdatedText { get; init; } = "";
    public string ServersText { get; init; } = "";
    public string DownloadText { get; init; } = "—";
    public string UploadText { get; init; } = "—";
    public int? DaysLeft { get; init; }

    // Rings, as on the Windows Usage page: data left of the plan, and days left of a 30-day month.
    public double DataSweep => HasQuota ? (100 - UsedPercent) * 3.6 : 0;
    public string RemainingPercentText => HasQuota ? $"{100 - UsedPercent:0}%" : "∞";
    public double TimeSweep => DaysLeft is { } d ? Math.Clamp(d / 30.0, 0, 1) * 360 : 0;
    public bool NoQuota => !HasQuota;
}
