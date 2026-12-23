using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;

namespace Neoray.App.ViewModels;

/// <summary>
/// Settings → Servers &amp; tests (ping method and URL, speed test, subscription updates),
/// the language picker and "Reset settings".
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<string> PingMethodOptions { get; } = new() { "Real delay", "TCP" };

    public ObservableCollection<string> LanguageOptions { get; } = new(Loc.Languages.Select(l => l.Name));

    [ObservableProperty] private string _pingMethodDisplay = "Real delay";
    [ObservableProperty] private string _pingTestUrl = "https://www.gstatic.com/generate_204";
    [ObservableProperty] private string _speedTestUrl = "https://speed.cloudflare.com/__down?bytes=1000000000";
    [ObservableProperty] private decimal _speedTestSeconds = 20;
    [ObservableProperty] private decimal _pingConcurrency = 16;
    [ObservableProperty] private bool _updateSubscriptionsOnStart = true;
    [ObservableProperty] private bool _confirmingReset;

    /// <summary>Bound to the language ComboBox; stored as a code ("en", "fa", "ru", "zh").</summary>
    public string LanguageDisplay
    {
        get => Loc.Languages.FirstOrDefault(l => l.Code == Language, Loc.Languages[0]).Name;
        set
        {
            var code = Loc.Languages.FirstOrDefault(l => l.Name == value, Loc.Languages[0]).Code;
            if (code == Language)
                return;
            Language = code;
            OnPropertyChanged();
        }
    }

    public bool IsCategoryTests => SettingsCategory == "Servers";

    /// <summary>Real-delay test pages to pick from; "Custom" shows the address box.</summary>
    private static readonly (string Name, string Url)[] PingUrlPresets =
    {
        ("Google · gstatic.com/generate_204", "https://www.gstatic.com/generate_204"),
        ("Cloudflare · cp.cloudflare.com", "https://cp.cloudflare.com/generate_204"),
        ("Apple · captive.apple.com", "http://captive.apple.com/hotspot-detect.html"),
        ("Microsoft · msftconnecttest.com", "http://www.msftconnecttest.com/connecttest.txt"),
        ("Firefox · detectportal.firefox.com", "http://detectportal.firefox.com/success.txt"),
    };

    private const string PingUrlCustom = "Custom address";

    public ObservableCollection<string> PingUrlOptions { get; } =
        new(PingUrlPresets.Select(p => p.Name).Append(PingUrlCustom));

    private bool _pingUrlCustomPicked;

    public string PingUrlChoice
    {
        get => _pingUrlCustomPicked ? PingUrlCustom
            : PingUrlPresets.FirstOrDefault(p => string.Equals(p.Url, PingTestUrl?.Trim(), StringComparison.OrdinalIgnoreCase)).Name
              ?? PingUrlCustom;
        set
        {
            if (value == PingUrlCustom)
            {
                _pingUrlCustomPicked = true;
            }
            else if (PingUrlPresets.FirstOrDefault(p => p.Name == value) is { Url: { } url })
            {
                _pingUrlCustomPicked = false;
                PingTestUrl = url;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPingUrlCustom));
        }
    }

    public bool IsPingUrlCustom => PingUrlChoice == PingUrlCustom;

    partial void OnPingTestUrlChanged(string value)
    {
        OnPropertyChanged(nameof(PingUrlChoice));
        OnPropertyChanged(nameof(IsPingUrlCustom));
    }

    partial void OnLanguageChanged(string value) => OnPropertyChanged(nameof(LanguageDisplay));

    /// <summary>Tell panels which device asks, for subscriptions with a device limit (HWID).</summary>
    [ObservableProperty] private bool _sendDeviceId = true;

    public string DeviceIdText => _engine.Subscriptions.Device?.Id ?? "";

    [RelayCommand]
    private Task CopyDeviceIdAsync() => CopyAsync(DeviceIdText, "Copied", Loc.T("Device ID"));

    private static readonly string[] TestSettingNames =
    {
        nameof(PingMethodDisplay), nameof(PingTestUrl), nameof(SpeedTestUrl), nameof(SpeedTestSeconds),
        nameof(PingConcurrency), nameof(UpdateSubscriptionsOnStart), nameof(SendDeviceId),
    };

    private void LoadTestSettings(AppSettings s)
    {
        PingMethodDisplay = s.PingMethod.Equals("Tcp", StringComparison.OrdinalIgnoreCase) ? "TCP" : "Real delay";
        PingTestUrl = s.PingTestUrl;
        SpeedTestUrl = s.SpeedTestUrl;
        SpeedTestSeconds = s.SpeedTestSeconds;
        PingConcurrency = s.PingConcurrency;
        UpdateSubscriptionsOnStart = s.UpdateSubscriptionsOnStart;
        SendDeviceId = s.SendDeviceId;
    }

    private void WriteTestSettings(AppSettings s)
    {
        s.PingMethod = PingMethodDisplay == "TCP" ? "Tcp" : "RealDelay";
        s.PingTestUrl = string.IsNullOrWhiteSpace(PingTestUrl) ? new AppSettings().PingTestUrl : PingTestUrl.Trim();
        s.SpeedTestUrl = string.IsNullOrWhiteSpace(SpeedTestUrl) ? new AppSettings().SpeedTestUrl : SpeedTestUrl.Trim();
        s.SpeedTestSeconds = (int)Math.Clamp(SpeedTestSeconds, 5, 120);
        s.PingConcurrency = (int)Math.Clamp(PingConcurrency, 1, 64);
        s.UpdateSubscriptionsOnStart = UpdateSubscriptionsOnStart;
        s.SendDeviceId = SendDeviceId;
    }

    [RelayCommand]
    private void AskResetSettings() => ConfirmingReset = true;

    [RelayCommand]
    private void CancelResetSettings() => ConfirmingReset = false;

    /// <summary>
    /// Every setting back to its default. Servers, subscriptions, usage history and the selected
    /// server stay; a live connection is restarted so the defaults take effect.
    /// </summary>
    [RelayCommand]
    private async Task ResetSettingsAsync()
    {
        ConfirmingReset = false;
        var old = await _engine.GetSettingsAsync();
        var fresh = new AppSettings { SelectedProfileId = old.SelectedProfileId };
        await _engine.SaveSettingsAsync(fresh);
        Loc.Save(_engine.Paths.Root, fresh.Language);
        ApplySettingsToVm(fresh);
        ThemeService.Apply(fresh.Theme);
        Toast("Settings reset", "Every option is back to its default. Your servers are untouched.");
        if (IsConnected)
        {
            await _engine.DisconnectAsync();
            await _engine.ConnectAsync(SelectedProfileId);
        }
    }
}
