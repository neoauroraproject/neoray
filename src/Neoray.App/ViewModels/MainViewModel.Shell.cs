using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Engine;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// State for the Home "stage": session clock, live traffic, where you are vs. where the
/// tunnel exits, protection score and the kill-switch quick toggle.
/// </summary>
public partial class MainViewModel
{
    private DispatcherTimer? _clock;
    private CancellationTokenSource? _searchDebounce;

    [ObservableProperty] private string _elapsedText = "00:00:00";
    [ObservableProperty] private string _downRateText = "0 B/s";

    /// <summary>Last 30 minutes of speed for the Home chart; starts with the first connection.</summary>
    public Controls.SpeedHistory SpeedHistory { get; } = new();

    [ObservableProperty] private bool _hasSpeedHistory;

    /// <summary>Both totals of this session; a text block of its own, so Persian around them can't reorder the numbers.</summary>
    public string SessionTotals => $"↑ {UpTotalText}  ↓ {DownTotalText}";
    [ObservableProperty] private string _speedPeakText = "—";
    [ObservableProperty] private string _speedAvgText = "—";
    [ObservableProperty] private string _upRateText = "0 B/s";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SessionTotals))] private string _downTotalText = "0 B";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SessionTotals))] private string _upTotalText = "0 B";

    [ObservableProperty] private string? _homeFlag;
    [ObservableProperty] private string _homeCountry = "Detecting…";
    [ObservableProperty] private string _homeIp = "—";
    [ObservableProperty] private string _homeIsp = "";
    [ObservableProperty] private bool _homeDetecting;

    [ObservableProperty] private string? _exitFlag;
    [ObservableProperty] private string _exitCountry = "";
    [ObservableProperty] private string _exitIp = "";
    [ObservableProperty] private string _exitIsp = "";
    [ObservableProperty] private string _exitTimeZone = "";

    [ObservableProperty] private bool _killSwitchEnabled = true;
    [ObservableProperty] private bool _killSwitchActive;

    private bool HasExit => IsConnected && !string.IsNullOrEmpty(ExitIp);

    public string? CurrentFlag => HasExit ? ExitFlag : IsConnected ? null : HomeFlag;
    public string CurrentLocationText =>
        HasExit ? $"{ExitIp} - {ExitCountry}"
        : IsConnected ? "Locating exit…"
        : HomeIp == "—" ? HomeCountry : $"{HomeIp} - {HomeCountry}";
    public string CurrentIspText => HasExit ? ExitIsp : IsConnected ? "" : HomeIsp;
    public string CurrentLocationCaption => IsConnected ? "Protected location" : "Your real location";

    public string StatusText => IsReconnecting ? "Reconnecting…" : ConnectionState switch
    {
        ConnectionState.Connected => "Connected",
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Error => "Connection error",
        _ => "Not protected",
    };

    public bool IsErrorState => ConnectionState == ConnectionState.Error && !IsReconnecting;
    public bool IsIdle => ConnectionState is ConnectionState.Disconnected or ConnectionState.Error && !IsReconnecting;

    /// <summary>0..360 for the score ring.</summary>
    public double ScoreSweep => HasSafeguardReport ? SafeguardScore * 3.6 : IsConnected ? 0 : 0;
    public string ScoreText => HasSafeguardReport ? SafeguardScore.ToString(CultureInfo.InvariantCulture) : IsConnected ? "…" : "0";
    public string ProtectionCaption =>
        HasSafeguardReport ? SafeguardGrade
        : IsConnected ? "Running leak tests…"
        : "Exposed · real IP visible";

    public string KillSwitchStatus =>
        !KillSwitchEnabled ? "Off · traffic can fall back to your real IP"
        : KillSwitchActive ? "Active · leaks are blocked"
        : IsProxyMode ? "Works in TUN mode only"
        : IsConnected ? "Not active" : "Armed · engages on connect";

    public bool ShowRoute => HomeFlag is not null || IsConnected;

    // ── Stat strip under the orb ──
    public double ScoreValue => HasSafeguardReport ? SafeguardScore : 0;
    public bool ScoreIsGood => HasSafeguardReport && SafeguardScore >= 80;
    public bool ScoreIsWarn => HasSafeguardReport && SafeguardScore is >= 50 and < 80;
    public bool ScoreIsBad => !HasSafeguardReport || SafeguardScore < 50;

    public string KillSwitchStateText =>
        !KillSwitchEnabled ? "Off"
        : KillSwitchActive ? "Active"
        : IsProxyMode ? "TUN only"
        : "Armed";

    public string KillSwitchHint =>
        !KillSwitchEnabled ? "Traffic may fall back to your real IP"
        : KillSwitchActive ? "Blocks all traffic if the tunnel drops"
        : IsProxyMode ? "Switch to TUN mode to enable it"
        : IsConnected ? "Not engaged on this connection"
        : "Engages when you connect";

    public bool KillSwitchIsOn => KillSwitchEnabled && KillSwitchActive;

    partial void OnConnectionStateChanged(ConnectionState value)
    {
        if (value == ConnectionState.Connected)
        {
            OnConnectedForReconnect();
            StartClock();
            QueueHomePing();
        }
        else
            StopClock();

        if (value is ConnectionState.Disconnected)
        {
            ExitFlag = null;
            ExitIp = "";
            ExitCountry = "";
            ExitIsp = "";
            ExitTimeZone = "";
        }

        KillSwitchActive = _engine.Safeguard.KillSwitchActive;
        QueueConnectionNews(value);
        NotifyStage();
        if (value is ConnectionState.Connected or ConnectionState.Disconnected)
        {
            OnConnectionChangedForAi(value == ConnectionState.Connected);
            OnConnectionChangedForGeo(value == ConnectionState.Connected);
            OnConnectionChangedForUpdate(value == ConnectionState.Connected);
            OnConnectionChangedForAds(value == ConnectionState.Connected);
        }
    }

    partial void OnHomeFlagChanged(string? value) => NotifyStage();
    partial void OnHomeIpChanged(string value) => NotifyStage();
    partial void OnHomeCountryChanged(string value) => NotifyStage();
    partial void OnExitIpChanged(string value) => NotifyStage();
    partial void OnExitFlagChanged(string? value) => NotifyStage();
    partial void OnSafeguardScoreChanged(int value) => NotifyStage();
    partial void OnSafeguardGradeChanged(string value) => NotifyStage();
    partial void OnKillSwitchActiveChanged(bool value) => NotifyKillSwitch();

    private void NotifyKillSwitch()
    {
        OnPropertyChanged(nameof(KillSwitchStatus));
        OnPropertyChanged(nameof(KillSwitchStateText));
        OnPropertyChanged(nameof(KillSwitchHint));
        OnPropertyChanged(nameof(KillSwitchIsOn));
        OnPropertyChanged(nameof(KillSwitchTileText));
    }

    private void NotifyStage()
    {
        OnPropertyChanged(nameof(CurrentFlag));
        OnPropertyChanged(nameof(CurrentLocationText));
        OnPropertyChanged(nameof(CurrentIspText));
        OnPropertyChanged(nameof(CurrentLocationCaption));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsErrorState));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(ScoreSweep));
        OnPropertyChanged(nameof(ScoreText));
        OnPropertyChanged(nameof(ProtectionCaption));
        OnPropertyChanged(nameof(ScoreValue));
        OnPropertyChanged(nameof(ScoreIsGood));
        OnPropertyChanged(nameof(ScoreIsWarn));
        OnPropertyChanged(nameof(ScoreIsBad));
        NotifyKillSwitch();
        NotifySpeedAvailability();
        OnPropertyChanged(nameof(ShowRoute));
        NotifyRedesign();
    }

    private void InitShell()
    {
        InitImport();
        InitSpeed();
        InitProfiles();
        InitUsage();
        InitReconnect();
        _engine.Traffic.Sample += (up, down, totalUp, totalDown) => Dispatcher.UIThread.Post(() =>
        {
            UpRateText = FormatRate(up);
            DownRateText = FormatRate(down);
            UpTotalText = FormatBytes(totalUp);
            DownTotalText = FormatBytes(totalDown);
            if (IsConnected)
            {
                SpeedHistory.Add(up, down);
                var (avgUp, avgDown) = SpeedHistory.Average();
                SpeedPeakText = FormatRate((long)SpeedHistory.Peak());
                SpeedAvgText = $"↑ {FormatRate((long)avgUp)}  ↓ {FormatRate((long)avgDown)}";
                HasSpeedHistory = SpeedHistory.Count >= 2;
            }
        });

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HasSafeguardReport) or nameof(IsProxyMode))
                NotifyStage();
        };
    }

    private void StartClock()
    {
        _clock ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick -= OnClockTick;
        _clock.Tick += OnClockTick;
        _clock.Start();
        OnClockTick(null, EventArgs.Empty);
    }

    private void StopClock()
    {
        _clock?.Stop();
        ElapsedText = "00:00:00";
    }

    private void OnClockTick(object? sender, EventArgs e)
    {
        var since = _engine.Connection.ConnectedSince;
        var span = since is null ? TimeSpan.Zero : DateTimeOffset.Now - since.Value;
        ElapsedText = $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
    }

    /// <summary>Measures the real connection (no tunnel) so Home can show where you are right now.</summary>
    [RelayCommand]
    private async Task DetectHomeAsync()
    {
        if (IsConnected || IsBusy || HomeDetecting)
            return;

        HomeDetecting = true;
        HomeCountry = "Detecting…";
        try
        {
            var settings = await _engine.GetSettingsAsync();
            var home = await _engine.Safeguard.DetectHomeAsync(settings);
            if (home.Success)
            {
                HomeFlag = home.CountryCode?.ToLowerInvariant();
                HomeCountry = home.Country ?? CountryName(home.CountryCode) ?? home.CountryCode ?? "Unknown";
                HomeIp = home.Ip!;
                HomeIsp = home.Isp ?? "";
                if (!IsConnected)
                {
                    PublicIp = home.Ip!;
                    LocationLabel = home.Display;
                }
            }
            else
            {
                HomeCountry = "Location unavailable";
            }
        }
        catch
        {
            HomeCountry = "Location unavailable";
        }
        finally
        {
            HomeDetecting = false;
        }
    }

    private void ApplyExit(GeoVerdict? exit)
    {
        if (exit is not { Success: true })
            return;
        ExitFlag = exit.CountryCode?.ToLowerInvariant();
        ExitCountry = exit.Country ?? CountryName(exit.CountryCode) ?? exit.CountryCode ?? "";
        ExitIsp = exit.Isp ?? "";
        ExitTimeZone = exit.TimeZone ?? "";
        ExitIp = exit.Ip!;
    }

    /// <summary>
    /// A server with no flag in its name gets the flag of the country Safeguard saw it exit in.
    /// Only a confident answer is kept, and a flag the name already gives is never replaced.
    /// </summary>
    private async Task RememberExitCountryAsync(GeoVerdict? exit)
    {
        try
        {
            if (exit is not { Success: true } || exit.Confidence < 0.6 || string.IsNullOrEmpty(exit.CountryCode)
                || !IsConnected || string.IsNullOrEmpty(SelectedProfileId))
                return;
            var row = Profiles.FirstOrDefault(p => p.Id == SelectedProfileId);
            if (row is null || CountryHint.FromName(row.Name) is not null)
                return;
            if (await _engine.Database.SetProfileCountryAsync(SelectedProfileId, exit.CountryCode))
            {
                await RefreshListsAsync();
                await RefreshSelectedLabelAsync();
            }
        }
        catch (Exception ex)
        {
            Services.FileLog.Write("flag", ex.Message);
        }
    }

    partial void OnKillSwitchEnabledChanged(bool value)
    {
        NotifyKillSwitch();
        if (_loadingSettings)
            return;
        _ = PersistKillSwitchAsync(value);
    }

    private async Task PersistKillSwitchAsync(bool on)
    {
        try
        {
            var s = await _engine.GetSettingsAsync();
            s.SafeguardKillSwitch = on;
            await _engine.SaveSettingsAsync(s);

            _loadingSettings = true;
            SafeguardKillSwitch = on;
            _loadingSettings = false;

            var tunConnected = IsConnected && !IsProxyMode;
            var exe = _engine.CoreSelector.ResolveExecutable(CoreKind.SingBox, _engine.Paths, s);
            KillSwitchActive = _engine.Safeguard.SetKillSwitchLive(on, s, exe, tunConnected);
            StatusMessage = on
                ? (KillSwitchActive ? "Kill switch engaged" : "Kill switch armed for the next TUN connection")
                : "Kill switch off";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchDebounce?.Cancel();
        var cts = new CancellationTokenSource();
        _searchDebounce = cts;
        _ = Task.Delay(220, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                Dispatcher.UIThread.Post(() => _ = RefreshListsAsync());
        }, TaskScheduler.Default);
    }

    private static string? CountryName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        try { return new RegionInfo(code).EnglishName; }
        catch { return null; }
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        return u == 0 ? $"{bytes} B" : $"{v:0.0} {units[u]}";
    }

    /// <summary>Live rate, kept short for the Home card: one decimal only below 100 ("65.7 KB/s", "512 KB/s").</summary>
    public static string FormatRate(long bytesPerSecond)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double v = Math.Max(0, bytesPerSecond);
        var u = 0;
        while (v >= 1000 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        return u == 0 || v >= 100 ? $"{v:0} {units[u]}/s" : $"{v:0.0} {units[u]}/s";
    }
}
