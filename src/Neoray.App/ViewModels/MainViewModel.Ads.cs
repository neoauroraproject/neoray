using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// One small "Sponsored" card at the bottom of the Servers column, served by the NeoHub
/// license Worker (<c>/v1/ads?product=neoray&amp;placement=home</c>). Each GET counts as a
/// view, so the app only asks while its window is on screen, at most every 30 minutes.
/// Nothing animates and a failed fetch just leaves the card hidden.
/// </summary>
public partial class MainViewModel
{
    private const string AdProduct = "neoray";
    private const string AdPlacement = "home";
    // NEORAY_ADS_URL points the app at another NeoHub (a local container while testing).
    private static readonly string[] AdSources =
        Environment.GetEnvironmentVariable("NEORAY_ADS_URL") is { Length: > 0 } custom
            ? [custom.TrimEnd('/')]
            : ["https://api.neoproject.dev/v1/ads", "https://license.hossein-m466.workers.dev/v1/ads"];
    private static readonly TimeSpan AdInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan AdRetry = TimeSpan.FromMinutes(5);

    private bool _adWatchStarted;
    private DateTime _adNextFetch = DateTime.MinValue;
    private int _adFetching;
    private string _adId = "";
    private string _adLink = "";

    /// <summary>Set by the window: true while it is shown and not minimized (UI thread).</summary>
    public Func<bool>? IsWindowOnScreen { get; set; }

    [ObservableProperty] private bool _hasAd;
    [ObservableProperty] private string _adTitle = "";
    [ObservableProperty] private string _adBody = "";
    [ObservableProperty] private string _adBadge = "Sponsored";
    [ObservableProperty] private string _adButtonText = "Open";
    [ObservableProperty] private FlowDirection _adFlow = FlowDirection.LeftToRight;

    public bool HasAdBody => !string.IsNullOrWhiteSpace(AdBody);
    partial void OnAdBodyChanged(string value) => OnPropertyChanged(nameof(HasAdBody));

    private void StartAdWatch()
    {
        if (_adWatchStarted)
            return;
        _adWatchStarted = true;
        _adNextFetch = DateTime.UtcNow.AddSeconds(6);
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(20));
                if (DateTime.UtcNow < _adNextFetch)
                    continue;
                bool onScreen;
                try { onScreen = await Dispatcher.UIThread.InvokeAsync(() => IsWindowOnScreen?.Invoke() ?? true); }
                catch { onScreen = false; }
                if (onScreen)
                    await FetchAdAsync();
            }
        });
    }

    /// <summary>A fetch that failed while offline / filtered is retried soon after connecting.</summary>
    private void OnConnectionChangedForAds(bool connected)
    {
        if (connected && !HasAd)
            _adNextFetch = DateTime.UtcNow.AddSeconds(8);
    }

    private async Task FetchAdAsync()
    {
        if (Interlocked.Exchange(ref _adFetching, 1) == 1)
            return;
        try
        {
            IWebProxy? proxy = null;
            if (IsConnected)
            {
                var s = await _engine.GetSettingsAsync();
                proxy = new WebProxy($"http://127.0.0.1:{s.MixedPort}");
            }

            AdPayload? ad = null;
            var reached = false;
            foreach (var source in AdSources)
            {
                try
                {
                    using var http = CreateAdClient(proxy);
                    var res = await http.GetFromJsonAsync<AdResponse>($"{source}?product={AdProduct}&placement={AdPlacement}");
                    reached = true;
                    ad = res?.Ad;
                    break;
                }
                catch (Exception ex)
                {
                    FileLog.Write("ads", $"{new Uri(source).Host}: {ex.Message}");
                }
            }

            _adNextFetch = DateTime.UtcNow + (reached ? AdInterval : AdRetry);
            Dispatcher.UIThread.Post(() => ShowAd(reached ? ad : null, keepCurrent: !reached));
        }
        finally
        {
            Interlocked.Exchange(ref _adFetching, 0);
        }
    }

    private void ShowAd(AdPayload? ad, bool keepCurrent)
    {
        if (ad is null || string.IsNullOrWhiteSpace(ad.Title))
        {
            // Unreachable server: keep what is on screen. No campaign: hide the card.
            if (!keepCurrent)
                HasAd = false;
            return;
        }

        _adId = ad.Id ?? "";
        _adLink = IsSafeLink(ad.LinkUrl) ? ad.LinkUrl!.Trim() : "";
        AdTitle = Clip(ad.Title, 90);
        AdBody = Clip(ad.Body, 220);
        AdBadge = string.IsNullOrWhiteSpace(ad.Badge) ? "Sponsored" : Clip(ad.Badge, 24);
        AdButtonText = string.IsNullOrWhiteSpace(ad.ButtonText) ? (IsRtl(AdTitle) ? "مشاهده" : "Open") : Clip(ad.ButtonText, 28);
        AdFlow = IsRtl(AdTitle + AdBody) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        HasAd = true;
    }

    [RelayCommand]
    private void OpenAd()
    {
        if (string.IsNullOrEmpty(_adLink))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(_adLink) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            FileLog.Write("ads", "open failed: " + ex.Message);
            return;
        }

        var id = _adId;
        var connected = IsConnected;
        _ = Task.Run(async () =>
        {
            try
            {
                IWebProxy? proxy = connected ? new WebProxy($"http://127.0.0.1:{(await _engine.GetSettingsAsync()).MixedPort}") : null;
                foreach (var source in AdSources)
                {
                    try
                    {
                        using var http = CreateAdClient(proxy);
                        var res = await http.PostAsJsonAsync(source + "/click", new { adId = id, productSlug = AdProduct, placement = AdPlacement });
                        if (res.IsSuccessStatusCode)
                            return;
                    }
                    catch { /* try the next source */ }
                }
            }
            catch (Exception ex)
            {
                FileLog.Write("ads", "click report failed: " + ex.Message);
            }
        });
    }

    /// <summary>Hides the card until the next rotation.</summary>
    [RelayCommand]
    private void DismissAd()
    {
        HasAd = false;
        _adNextFetch = DateTime.UtcNow + AdInterval;
    }

    private static HttpClient CreateAdClient(IWebProxy? proxy)
    {
        var handler = new HttpClientHandler { Proxy = proxy, UseProxy = proxy is not null };
        var http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Neoray/{CurrentVersion.ToString(3)}");
        return http;
    }

    private static bool IsSafeLink(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

    private static bool IsRtl(string text)
    {
        foreach (var c in text)
        {
            if (c is >= '֐' and <= 'ࣿ' or >= 'יִ' and <= '﷿' or >= 'ﹰ' and <= '﻿')
                return true;
            if (char.IsLetter(c))
                return false;
        }
        return false;
    }

    private static string Clip(string? s, int max)
    {
        s = (s ?? "").Trim().ReplaceLineEndings(" ");
        return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
    }

    private sealed class AdResponse
    {
        [JsonPropertyName("ad")] public AdPayload? Ad { get; set; }
    }

    private sealed class AdPayload
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("buttonText")] public string? ButtonText { get; set; }
        [JsonPropertyName("linkUrl")] public string? LinkUrl { get; set; }
        [JsonPropertyName("badge")] public string? Badge { get; set; }
    }
}
