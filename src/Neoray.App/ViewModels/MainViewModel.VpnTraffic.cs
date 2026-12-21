using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Controls;
using Neoray.App.Services;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>One subscription's share of the traffic Neoray carried in the chosen period.</summary>
public sealed record VpnTrafficSource(string Name, string BytesText, string DownText, string UpText, string ServersText, double Share, string ShareText, bool IsLocal);

/// <summary>
/// Everything this PC sent and received through the VPN, from the per-day, per-server counts the
/// engine keeps (traffic_daily, 400 days): totals for today / 7 / 30 / 90 days / all, the daily bars,
/// and which subscription carried how much. Home shows the short version; Usage → Through Neoray the rest.
/// </summary>
public partial class MainViewModel
{
    public static IReadOnlyList<string> VpnPeriodKeys { get; } = ["Today", "7 days", "30 days", "90 days", "All time"];

    [ObservableProperty] private string _vpnPeriod = "30 days";
    [ObservableProperty] private bool _isUsageVpnTab;

    [ObservableProperty] private string _vpnTodayText = "0 B";
    [ObservableProperty] private string _vpnMonthText = "0 B";
    [ObservableProperty] private string _vpnAllText = "0 B";

    [ObservableProperty] private string _vpnPeriodTotalText = "0 B";
    [ObservableProperty] private string _vpnPeriodDownText = "0 B";
    [ObservableProperty] private string _vpnPeriodUpText = "0 B";
    [ObservableProperty] private string _vpnPeriodCaption = "";
    [ObservableProperty] private string _vpnDailyAverageText = "—";
    [ObservableProperty] private string _vpnBusiestDayText = "—";
    [ObservableProperty] private string _vpnBusiestDateText = "";
    [ObservableProperty] private IReadOnlyList<UsageBar> _vpnBars = [];
    [ObservableProperty] private bool _hasVpnTraffic;

    public ObservableCollection<VpnTrafficSource> VpnSources { get; } = new();

    private bool _vpnTrafficStarted;

    private void StartVpnTraffic()
    {
        if (_vpnTrafficStarted) return;
        _vpnTrafficStarted = true;
        _engine.Accounting.Flushed += (_, _) => Dispatcher.UIThread.Post(() => _ = LoadVpnTrafficAsync());
        // Live bytes not yet saved show too: refresh while connected.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => { if (IsConnected) _ = LoadVpnTrafficAsync(); };
        timer.Start();
        DispatcherTimer.RunOnce(() => _ = LoadVpnTrafficAsync(), TimeSpan.FromSeconds(1.5));
    }

    partial void OnVpnPeriodChanged(string value) => _ = LoadVpnTrafficAsync();

    [RelayCommand]
    private void SetVpnPeriod(string? key)
    {
        if (key is not null && VpnPeriodKeys.Contains(key)) VpnPeriod = key;
    }

    [RelayCommand]
    private void ShowUsageTab(string? which) => IsUsageVpnTab = which == "vpn";

    /// <summary>Home's traffic card → Usage, on the Through Neoray tab.</summary>
    [RelayCommand]
    private void OpenVpnTraffic()
    {
        IsUsageVpnTab = true;
        GoTabCommand.Execute("Usage");
    }

    public bool IsVpnPeriodToday => VpnPeriod == "Today";
    public bool IsVpnPeriod7 => VpnPeriod == "7 days";
    public bool IsVpnPeriod30 => VpnPeriod == "30 days";
    public bool IsVpnPeriod90 => VpnPeriod == "90 days";
    public bool IsVpnPeriodAll => VpnPeriod == "All time";

    private static int PeriodDays(string key) => key switch
    {
        "Today" => 1,
        "7 days" => 7,
        "30 days" => 30,
        "90 days" => 90,
        _ => 400,
    };

    private async Task LoadVpnTrafficAsync()
    {
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            var saved = await _engine.Database.ListDailyTrafficAsync(null, today.AddDays(-400));
            var rows = saved.Concat(_engine.Accounting.PendingSnapshot()).ToList();
            var groups = (await _engine.Database.ListGroupsAsync()).ToDictionary(g => g.Id);

            long Total(int days) => rows.Where(r => r.Day > today.AddDays(-days)).Sum(r => r.Up + r.Down);
            VpnTodayText = FormatBytes(Total(1));
            VpnMonthText = FormatBytes(Total(30));
            VpnAllText = FormatBytes(Total(400));

            var days = PeriodDays(VpnPeriod);
            var inPeriod = rows.Where(r => r.Day > today.AddDays(-days)).ToList();
            long down = inPeriod.Sum(r => r.Down), up = inPeriod.Sum(r => r.Up), total = down + up;
            VpnPeriodTotalText = FormatBytes(total);
            VpnPeriodDownText = FormatBytes(down);
            VpnPeriodUpText = FormatBytes(up);
            HasVpnTraffic = rows.Count > 0;

            // Bars: one per day (up to 90), or per month for "All time".
            var byDay = inPeriod.GroupBy(r => r.Day).ToDictionary(g => g.Key, g => (Down: g.Sum(x => x.Down), Up: g.Sum(x => x.Up)));
            List<UsageBar> bars;
            if (VpnPeriod == "All time")
            {
                var first = rows.Count > 0 ? rows.Min(r => r.Day) : today;
                var start = new DateOnly(first.Year, first.Month, 1);
                var months = Math.Clamp((today.Year - start.Year) * 12 + today.Month - start.Month + 1, 1, 14);
                start = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - Math.Max(months, 6));
                bars = Enumerable.Range(0, Math.Max(months, 6)).Select(i => start.AddMonths(i)).Select(m =>
                {
                    var sel = inPeriod.Where(r => r.Day.Year == m.Year && r.Day.Month == m.Month).ToList();
                    return new UsageBar(m, sel.Sum(x => x.Down), sel.Sum(x => x.Up), m.ToString("MMM yy", CultureInfo.InvariantCulture));
                }).ToList();
            }
            else
            {
                var n = Math.Max(days, 7);
                bars = Enumerable.Range(0, n).Select(i => today.AddDays(i - n + 1)).Select(d =>
                {
                    var v = byDay.TryGetValue(d, out var x) ? x : (0, 0);
                    return new UsageBar(d, v.Item1, v.Item2, d == today ? Loc.T("Today") : d.ToString("d MMM", CultureInfo.InvariantCulture));
                }).ToList();
            }
            VpnBars = bars;

            var activeDays = byDay.Count(kv => kv.Value.Down + kv.Value.Up > 0);
            VpnDailyAverageText = activeDays > 0 ? FormatBytes(total / Math.Max(1, Math.Min(days, (today.DayNumber - inPeriod.Min(r => r.Day).DayNumber) + 1))) : "—";
            var busiest = byDay.OrderByDescending(kv => kv.Value.Down + kv.Value.Up).FirstOrDefault();
            var hasBusiest = busiest.Value.Down + busiest.Value.Up > 0;
            VpnBusiestDayText = hasBusiest ? FormatBytes(busiest.Value.Down + busiest.Value.Up) : "—";
            VpnBusiestDateText = hasBusiest ? busiest.Key.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
            VpnPeriodCaption = VpnPeriod switch
            {
                "Today" => Loc.T("Today, through Neoray on this PC"),
                "All time" => Loc.T("Everything Neoray carried on this PC (up to 400 days)"),
                _ => Loc.F("Last {0} days, through Neoray on this PC", days),
            };

            // Which subscription carried it.
            VpnSources.Clear();
            foreach (var g in inPeriod.GroupBy(r => r.GroupId)
                         .Select(g => (Id: g.Key, Down: g.Sum(x => x.Down), Up: g.Sum(x => x.Up), Servers: g.Select(x => x.ProfileKey).Distinct().Count()))
                         .OrderByDescending(g => g.Down + g.Up))
            {
                var sum = g.Down + g.Up;
                if (sum <= 0) continue;
                groups.TryGetValue(g.Id, out var entity);
                var name = entity is null ? Loc.T("Removed subscription") : Loc.T(entity.Name);
                var share = total > 0 ? sum * 100.0 / total : 0;
                VpnSources.Add(new VpnTrafficSource(
                    name,
                    FormatBytes(sum),
                    "↓ " + FormatBytes(g.Down),
                    "↑ " + FormatBytes(g.Up),
                    g.Servers == 1 ? Loc.T("1 server") : Loc.F("{0} servers", g.Servers),
                    share,
                    share >= 10 ? $"{share:0}%" : $"{share:0.#}%",
                    entity?.Type != GroupType.Subscription));
            }
            OnPropertyChanged(nameof(HasVpnSources));
            OnPropertyChanged(nameof(IsVpnPeriodToday));
            OnPropertyChanged(nameof(IsVpnPeriod7));
            OnPropertyChanged(nameof(IsVpnPeriod30));
            OnPropertyChanged(nameof(IsVpnPeriod90));
            OnPropertyChanged(nameof(IsVpnPeriodAll));
        }
        catch (Exception ex)
        {
            FileLog.Write("usage", ex.Message);
        }
    }

    public bool HasVpnSources => VpnSources.Count > 0;
}
