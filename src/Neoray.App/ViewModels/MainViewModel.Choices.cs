using System.Collections.Generic;
using System.Linq;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

/// <summary>A number picked from a short list instead of typed.</summary>
public sealed record IntChoice(int Value, string Label)
{
    public string Text => Loc.Message(Label);
}

/// <summary>Settings with a handful of sensible values are lists, not number boxes.</summary>
public partial class MainViewModel
{
    public static IReadOnlyList<IntChoice> MtuChoices { get; } =
    [
        new(9000, "9000 · fastest (default)"),
        new(1500, "1500 · standard"),
        new(1420, "1420 · WireGuard"),
        new(1400, "1400 · mobile hotspot"),
        new(1280, "1280 · most compatible"),
    ];

    public static IReadOnlyList<IntChoice> MonitorChoices { get; } =
    [
        new(0, "Off"),
        new(60, "Every minute"),
        new(180, "Every 3 minutes"),
        new(300, "Every 5 minutes"),
        new(600, "Every 10 minutes"),
        new(1800, "Every 30 minutes"),
    ];

    public static IReadOnlyList<IntChoice> ConcurrencyChoices { get; } =
    [
        new(4, "4 · gentle on slow networks"),
        new(8, "8"),
        new(16, "16 · default"),
        new(32, "32"),
        new(64, "64 · fastest"),
    ];

    private static IntChoice? Nearest(IReadOnlyList<IntChoice> list, int value) =>
        list.FirstOrDefault(c => c.Value == value) ?? list.OrderBy(c => System.Math.Abs(c.Value - value)).FirstOrDefault();

    public IntChoice? MtuChoice
    {
        get => Nearest(MtuChoices, TunMtu);
        set { if (value is not null && value.Value != TunMtu) TunMtu = value.Value; }
    }

    public IntChoice? MonitorChoice
    {
        get => Nearest(MonitorChoices, SafeguardMonitorSeconds);
        set { if (value is not null && value.Value != SafeguardMonitorSeconds) SafeguardMonitorSeconds = value.Value; }
    }

    public IntChoice? ConcurrencyChoice
    {
        get => Nearest(ConcurrencyChoices, (int)PingConcurrency);
        set { if (value is not null && value.Value != (int)PingConcurrency) PingConcurrency = value.Value; }
    }

    partial void OnTunMtuChanged(int value) => OnPropertyChanged(nameof(MtuChoice));
    partial void OnSafeguardMonitorSecondsChanged(int value) => OnPropertyChanged(nameof(MonitorChoice));
    partial void OnPingConcurrencyChanged(decimal value) => OnPropertyChanged(nameof(ConcurrencyChoice));
}
