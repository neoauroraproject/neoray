using System;
using Neoray.App.Services;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// Speed test page: Speedtest by Ookla, measured once on the raw line ("Without VPN") and once
/// through the tunnel ("With VPN"). The CLI is downloaded on demand; clicking the download button
/// is the user's acceptance of Ookla's EULA, which the page states next to the button.
/// </summary>
public partial class MainViewModel
{
    private CancellationTokenSource? _speedCts;

    public SpeedSummary DirectSpeed { get; } = new("Without VPN", "Your real connection", "direct");
    public SpeedSummary VpnSpeed { get; } = new("With VPN", "Through the tunnel", "vpn");

    [ObservableProperty] private bool _ooklaInstalled;
    [ObservableProperty] private bool _ooklaInstalling;
    [ObservableProperty] private double _ooklaInstallPercent;
    [ObservableProperty] private string _gaugeValueText = "0.0";
    [ObservableProperty] private string _gaugeUnitText = "MBPS";
    [ObservableProperty] private string _speedPhaseText = "";
    [ObservableProperty] private string _activeSpeedTitle = "";

    public string OoklaEulaUrl => OoklaSpeedTestService.EulaUrl;

    /// <summary>The Ookla CLI ignores proxies, so only TUN puts it inside the VPN.</summary>
    public bool CanTestVpn => IsConnected && !IsProxyMode;

    public string VpnUnavailableReason =>
        !IsConnected ? "Connect in TUN mode to measure through the VPN."
        : IsProxyMode ? "Proxy mode can't carry the Ookla test. Switch to TUN to measure the VPN."
        : "";

    /// <summary>
    /// Connected in TUN: only the VPN is measured. Otherwise (disconnected, or Proxy mode, which the
    /// Ookla CLI ignores) the raw line is measured, and that result stays as the "before VPN" baseline.
    /// </summary>
    public bool CanTestDirect => !CanTestVpn;

    public string StartSpeedText => SpeedRunning ? "Stop" : CanTestVpn ? "Test VPN speed" : "Test my line";

    public double GaugeMax => SpeedMbps switch
    {
        <= 100 => 100,
        <= 250 => 250,
        <= 500 => 500,
        _ => 1000,
    };

    public string GaugeMaxText => $"{GaugeMax:0}";

    public string SpeedComparisonText
    {
        get
        {
            if (!DirectSpeed.HasResult || !VpnSpeed.HasResult || DirectSpeed.Download <= 0)
                return "";
            var keep = VpnSpeed.Download / DirectSpeed.Download * 100;
            var ping = VpnSpeed.Ping - DirectSpeed.Ping;
            return Loc.F("The VPN keeps {0}% of your download speed and adds {1} ms of ping.", keep.ToString("0"), Math.Max(0, ping).ToString("0"));
        }
    }

    private void InitSpeed()
    {
        OoklaInstalled = _engine.Ookla.IsInstalled;
        DirectSpeed.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SpeedComparisonText));
        VpnSpeed.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SpeedComparisonText));
        NotifySpeedAvailability();
    }

    private void NotifySpeedAvailability()
    {
        OnPropertyChanged(nameof(CanTestVpn));
        OnPropertyChanged(nameof(CanTestDirect));
        DirectSpeed.CanRun = CanTestDirect;
        VpnSpeed.CanRun = CanTestVpn;
        DirectSpeed.Note = DirectSpeed.HasResult || !CanTestVpn ? "" : "Disconnect to measure your line without the VPN.";
        OnPropertyChanged(nameof(VpnUnavailableReason));
        OnPropertyChanged(nameof(StartSpeedText));
        OnPropertyChanged(nameof(CanRunSpeedTest));
        VpnSpeed.Note = SpeedRunning ? VpnSpeed.Note : VpnUnavailableReason;
    }

    partial void OnOoklaInstalledChanged(bool value) => OnPropertyChanged(nameof(CanRunSpeedTest));

    [RelayCommand]
    private async Task InstallOoklaAsync()
    {
        if (OoklaInstalling)
            return;
        OoklaInstalling = true;
        OoklaInstallPercent = 0;
        SpeedError = "";
        try
        {
            var progress = new Progress<double>(p => OoklaInstallPercent = p * 100);
            await Task.Run(() => _engine.Ookla.InstallAsync(progress));
            OoklaInstalled = _engine.Ookla.IsInstalled;
            Toast("Speedtest by Ookla is ready", "Run a test to compare your line with the VPN.");
        }
        catch (Exception ex)
        {
            SpeedError = "Couldn't download Speedtest: " + ConnectivityService.Unwrap(ex).Message;
        }
        finally
        {
            OoklaInstalling = false;
        }
    }

    /// <summary>kind: "both" (default), "direct" or "vpn". Pressing again while running stops it.</summary>
    // Concurrent so the same button can be pressed again to Stop a running test.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunSpeedKindAsync(string? kind)
    {
        if (SpeedRunning)
        {
            _speedCts?.Cancel();
            return;
        }
        if (!_engine.Ookla.IsInstalled)
        {
            OoklaInstalled = false;
            SpeedError = "Download Speedtest by Ookla first.";
            return;
        }

        // "auto" (the main button): VPN when connected in TUN, otherwise the raw line.
        kind = kind is null or "auto" or "both" ? (CanTestVpn ? "vpn" : "direct") : kind;
        if (kind == "vpn" && !CanTestVpn)
        {
            SpeedError = VpnUnavailableReason;
            return;
        }
        if (kind == "direct" && !CanTestDirect)
        {
            SpeedError = "Connected in TUN: disconnect to measure your line without the VPN.";
            return;
        }
        var runDirect = kind == "direct";
        var runVpn = kind == "vpn";

        using var cts = new CancellationTokenSource();
        _speedCts = cts;
        SpeedError = "";
        SpeedRunning = true;
        try
        {
            if (runDirect)
                await RunOneSpeedAsync(DirectSpeed, direct: true, cts.Token);
            if (runVpn)
                await RunOneSpeedAsync(VpnSpeed, direct: false, cts.Token);
            StatusMessage = "Speed test finished";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Speed test stopped";
        }
        catch (Exception ex)
        {
            SpeedError = ConnectivityService.Unwrap(ex).Message;
            StatusMessage = SpeedError;
        }
        finally
        {
            DirectSpeed.IsRunning = false;
            VpnSpeed.IsRunning = false;
            SpeedRunning = false;
            SpeedPhaseText = "";
            ActiveSpeedTitle = "";
            _speedCts = null;
            NotifySpeedAvailability();
        }
    }

    private async Task RunOneSpeedAsync(SpeedSummary card, bool direct, CancellationToken ct)
    {
        card.Reset();
        card.IsRunning = true;
        ActiveSpeedTitle = card.Title;
        SpeedMbps = 0;
        SetGaugeSweepTarget(0, instant: true);
        SetGauge(0, 0, instant: true);
        GaugeUnitText = "MS PING";
        SpeedPhaseText = "Finding the nearest server…";

        // Created on the UI thread, so callbacks are marshalled back here.
        var progress = new Progress<OoklaProgress>(p =>
        {
            card.Apply(p.Snapshot);
            switch (p.Phase)
            {
                case OoklaPhase.Ping:
                    SpeedPhaseText = "Measuring ping";
                    SetGauge(p.Value, 0);
                    GaugeUnitText = "MS PING";
                    break;
                case OoklaPhase.Download:
                    SpeedPhaseText = "Measuring download";
                    SpeedMbps = p.Value;
                    SetGauge(p.Value, 1);
                    GaugeUnitText = "MBPS DOWNLOAD";
                    break;
                case OoklaPhase.Upload:
                    SpeedPhaseText = "Measuring upload";
                    SpeedMbps = p.Value;
                    SetGauge(p.Value, 1);
                    GaugeUnitText = "MBPS UPLOAD";
                    break;
            }
        });

        var result = await Task.Run(() => _engine.Ookla.RunAsync(direct, progress, ct), ct);
        card.Apply(result);
        card.IsRunning = false;
        card.MeasuredAt = DateTime.Now;
        SpeedMbps = result.DownloadMbps;
        SetGauge(result.DownloadMbps, 1);
        GaugeUnitText = "MBPS DOWNLOAD";
    }
}

/// <summary>One result card on the speed page.</summary>
public sealed partial class SpeedSummary : ObservableObject
{
    public SpeedSummary(string title, string subtitle, string kind)
    {
        Title = title;
        Kind = kind;
        _subtitle = subtitle;
    }

    public string Title { get; }
    public string Kind { get; }
    public bool IsVpn => Kind == "vpn";

    [ObservableProperty] private string _subtitle;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private DateTime? _measuredAt;
    [ObservableProperty] private bool _canRun = true;

    public double Download { get; private set; }
    public double Upload { get; private set; }
    public double Ping { get; private set; }
    public double Jitter { get; private set; }
    public string Isp { get; private set; } = "";
    public string Ip { get; private set; } = "";
    public string Server { get; private set; } = "";
    public string? ResultUrl { get; private set; }
    public bool HasResult { get; private set; }

    public bool HasAny => HasResult || IsRunning;
    public bool ShowNote => !HasAny && Note.Length > 0;
    public string DownloadText => HasAny ? $"{Download:0.0}" : "—";
    public string UploadText => HasAny ? $"{Upload:0.0}" : "—";
    public string PingText => HasAny ? $"{Ping:0}" : "—";
    public string JitterText => HasAny ? $"{Jitter:0}" : "—";
    public string ServerText => Server.Length > 0 ? Server : "—";
    public string IspText => Isp.Length > 0 ? (Ip.Length > 0 ? $"{Isp} · {Ip}" : Isp) : Subtitle;
    public string MeasuredText => MeasuredAt is { } t ? t.ToString("HH:mm") : "";

    public void Reset()
    {
        Download = Upload = Ping = Jitter = 0;
        Server = Isp = Ip = "";
        ResultUrl = null;
        HasResult = false;
        RaiseAll();
    }

    public void Apply(OoklaResult r)
    {
        Download = r.DownloadMbps;
        Upload = r.UploadMbps;
        Ping = r.PingMs;
        Jitter = r.JitterMs;
        Isp = r.Isp;
        Ip = r.ExternalIp;
        Server = string.Join(" · ", new[] { r.ServerName, r.ServerLocation }).Trim(' ', '·');
        ResultUrl = r.ResultUrl;
        HasResult = r.Completed;
        RaiseAll();
    }

    partial void OnIsRunningChanged(bool value) => RaiseAll();
    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(ShowNote));
    partial void OnMeasuredAtChanged(DateTime? value) => OnPropertyChanged(nameof(MeasuredText));

    private void RaiseAll()
    {
        foreach (var name in new[]
                 {
                     nameof(Download), nameof(Upload), nameof(Ping), nameof(Jitter), nameof(Isp), nameof(Ip),
                     nameof(Server), nameof(ResultUrl), nameof(HasResult), nameof(HasAny), nameof(ShowNote),
                     nameof(DownloadText), nameof(UploadText), nameof(PingText), nameof(JitterText),
                     nameof(ServerText), nameof(IspText),
                 })
            OnPropertyChanged(name);
    }
}
