using System.Diagnostics;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// App updates from GitHub Releases: a check shortly after start and every few hours. A newer
/// release opens a popup (notes + download progress) while the installer downloads in the
/// background (checksum-verified); then "Install now" (or the header button) runs it. GitHub may be filtered, so once connected the check goes through the tunnel.
/// </summary>
public partial class MainViewModel
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(6);
    private const string WebsiteDownloadUrl = "https://neoauroraproject.github.io/neoray/#download";
    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private bool _updateWatchStarted;
    private bool _lastUpdateCheckFailed;
    private string _updatePopupShownFor = "";

    [ObservableProperty] private bool _isUpdateReady;
    [ObservableProperty] private string _updateReadyVersion = "";
    private string? _updateInstallerPath;
    private AppUpdateInfo? _pendingUpdate;

    // The "new version" popup: opens on its own when a newer release is found.
    [ObservableProperty] private bool _isUpdateSheetOpen;
    [ObservableProperty] private string _updateAvailableVersion = "";
    [ObservableProperty] private bool _isUpdateDownloading;
    [ObservableProperty] private double _updateProgress;
    [ObservableProperty] private string _updateProgressText = "";
    [ObservableProperty] private string _updateError = "";
    public System.Collections.ObjectModel.ObservableCollection<string> UpdateNotes { get; } = new();

    public static Version CurrentVersion { get; } =
        typeof(MainViewModel).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    public string AppVersionText => $"v{CurrentVersion.ToString(3)}";

    public string UpdateReadyText => $"Update to {UpdateReadyVersion}";
    public string UpdateSheetTitle => Loc.F("Neoray {0} is available", UpdateAvailableVersion);
    public string UpdateSheetSub => Loc.F("You have {0}. The new version installs over it and keeps your servers and settings.", AppVersionText);
    public bool HasUpdateNotes => UpdateNotes.Count > 0;
    public bool HasUpdateError => !string.IsNullOrEmpty(UpdateError);
    public bool CanRetryUpdate => HasUpdateError && !IsUpdateDownloading && !IsUpdateReady;

    partial void OnUpdateReadyVersionChanged(string value) => OnPropertyChanged(nameof(UpdateReadyText));
    partial void OnUpdateAvailableVersionChanged(string value)
    {
        OnPropertyChanged(nameof(UpdateSheetTitle));
        NotifyUpdateIcon();
    }
    partial void OnUpdateErrorChanged(string value)
    {
        OnPropertyChanged(nameof(HasUpdateError));
        OnPropertyChanged(nameof(CanRetryUpdate));
        NotifyUpdateIcon();
    }
    partial void OnIsUpdateDownloadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRetryUpdate));
        OnPropertyChanged(nameof(ShowUpdateProgress));
        OnPropertyChanged(nameof(CanUpdateNow));
        NotifyUpdateIcon();
    }
    partial void OnIsUpdateReadyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRetryUpdate));
        OnPropertyChanged(nameof(ShowUpdateProgress));
        OnPropertyChanged(nameof(CanUpdateNow));
        NotifyUpdateIcon();
    }
    partial void OnUpdateProgressChanged(double value)
    {
        OnPropertyChanged(nameof(UpdateSweep));
        OnPropertyChanged(nameof(UpdateIconTip));
    }

    // ── Header icon: shows up as soon as a new version exists, follows the download ──
    public bool HasUpdateIcon => IsUpdateReady || IsUpdateDownloading || !string.IsNullOrEmpty(UpdateAvailableVersion);

    /// <summary>Ring around the icon while downloading (0..360°).</summary>
    public double UpdateSweep => Math.Clamp(UpdateProgress, 0, 100) * 3.6;

    public string UpdateIconTip =>
        IsUpdateReady ? Loc.F("Neoray {0} is ready: click to install", UpdateReadyVersion)
        : HasUpdateError ? Loc.F("Neoray {0}: the download stopped. Click to retry", UpdateAvailableVersion)
        : IsUpdateDownloading ? Loc.F("Downloading Neoray {0}… {1}%", UpdateAvailableVersion, UpdateProgress.ToString("0"))
        : Loc.F("Neoray {0} is available: click to update", UpdateAvailableVersion);

    private void NotifyUpdateIcon()
    {
        OnPropertyChanged(nameof(HasUpdateIcon));
        OnPropertyChanged(nameof(UpdateIconTip));
        OnPropertyChanged(nameof(UpdateSweep));
    }

    private void StartUpdateWatch()
    {
        if (_updateWatchStarted)
            return;
        _updateWatchStarted = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            while (true)
            {
                try
                {
                    var s = await _engine.GetSettingsAsync();
                    if (s.AutoCheckUpdate && !IsUpdateReady)
                        await CheckAndDownloadUpdateAsync(s, manual: false);
                }
                catch (Exception ex)
                {
                    FileLog.Write("update", "background check failed: " + ex.Message);
                }
                await Task.Delay(UpdateInterval);
            }
        });
    }

    /// <summary>A failed check while offline / filtered is retried through the tunnel after connecting.</summary>
    private void OnConnectionChangedForUpdate(bool connected)
    {
        if (!connected || !_lastUpdateCheckFailed || IsUpdateReady)
            return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            var s = await _engine.GetSettingsAsync();
            if (s.AutoCheckUpdate)
                await CheckAndDownloadUpdateAsync(s, manual: false);
        });
    }

    /// <returns>Status text for the Settings page.</returns>
    private async Task<string> CheckAndDownloadUpdateAsync(AppSettings s, bool manual)
    {
        if (!await _updateGate.WaitAsync(0))
        {
            // A check or download is already running: show its progress instead of a dead end.
            if (manual && !string.IsNullOrEmpty(UpdateAvailableVersion))
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => IsUpdateSheetOpen = true);
                return $"Downloading {UpdateAvailableVersion}…";
            }
            return "Checking…";
        }
        try
        {
            IWebProxy? proxy = IsConnected ? new WebProxy($"http://127.0.0.1:{s.MixedPort}") : null;
            AppUpdateInfo? info;
            try
            {
                info = await _engine.Updates.CheckAsync(s.UpdateRepo, s.UpdateChannel, proxy: proxy);
                _lastUpdateCheckFailed = false;
            }
            catch (Exception ex)
            {
                _lastUpdateCheckFailed = true;
                FileLog.Write("update", "check failed: " + ex.Message);
                return IsConnected ? "Couldn't reach GitHub." : "Couldn't reach GitHub. Neoray will try again through the VPN.";
            }

            if (info is null || string.IsNullOrEmpty(info.AssetUrl) || !AppUpdateService.IsNewer(info.Version, CurrentVersion))
            {
                FileLog.Write("update", $"up to date ({AppVersionText}, latest {info?.Version ?? "none"})");
                return Loc.F("Up to date ({0})", AppVersionText);
            }
            if (!AppUpdateService.IsInstaller(info.AssetName))
                return $"{info.Version} is out; download it from GitHub.";

            FileLog.Write("update", $"{info.Version} available");
            var notes = ParseReleaseNotes(info.Notes);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _pendingUpdate = info;
                OnPropertyChanged(nameof(CanUpdateNow));
                UpdateAvailableVersion = info.Version;
                UpdateNotes.Clear();
                foreach (var n in notes)
                    UpdateNotes.Add(n);
                OnPropertyChanged(nameof(HasUpdateNotes));
                UpdateError = "";
                UpdateProgress = 0;
                UpdateProgressText = "";
                // Nothing downloads until the user says so. Ask once per version per run, and always when asked from Settings.
                if (manual || _updatePopupShownFor != info.Version)
                {
                    _updatePopupShownFor = info.Version;
                    IsUpdateSheetOpen = true;
                }
                NotifyUpdateIcon();
            });
            return Loc.F("{0} is available", info.Version);
        }
        finally
        {
            _updateGate.Release();
        }
    }

    /// <summary>Downloads the offered version (after the user agreed), then installs it.</summary>
    private async Task DownloadAndInstallUpdateAsync()
    {
        var info = _pendingUpdate;
        if (info is null || IsUpdateDownloading)
            return;
        var s = await _engine.GetSettingsAsync();
        IWebProxy? proxy = IsConnected ? new WebProxy($"http://127.0.0.1:{s.MixedPort}") : null;
        UpdateError = "";
        UpdateProgress = 0;
        UpdateProgressText = Loc.T("Starting download…");
        IsUpdateDownloading = true;
        try
        {
            var progress = new Progress<AssetDownloadProgress>(p =>
            {
                UpdateProgress = p.TotalBytes is > 0 ? p.BytesReceived * 100.0 / p.TotalBytes.Value : 0;
                UpdateProgressText = p.TotalBytes is > 0
                    ? Loc.F("Downloading… {0}%  ·  {1} of {2} MB", UpdateProgress.ToString("0"),
                        (p.BytesReceived / 1048576.0).ToString("0.0"), (p.TotalBytes.Value / 1048576.0).ToString("0.0"))
                    : Loc.F("Downloading… {0} MB", (p.BytesReceived / 1048576.0).ToString("0.0"));
            });
            var path = await _engine.Updates.DownloadInstallerAsync(info.AssetUrl!, progress, default, info.ChecksumUrl, proxy);
            FileLog.Write("update", $"{info.Version} downloaded");
            _updateInstallerPath = path;
            UpdateReadyVersion = info.Version;
            IsUpdateDownloading = false;
            UpdateProgress = 100;
            UpdateProgressText = Loc.T("Downloaded and verified. Installing…");
            IsUpdateReady = true;
            await InstallUpdateAsync();
        }
        catch (Exception ex)
        {
            FileLog.Write("update", "download failed: " + ex.Message);
            IsUpdateDownloading = false;
            UpdateProgressText = "";
            UpdateError = IsConnected
                ? "The download didn't finish. Try again, or get the installer from the website."
                : "The download didn't finish. GitHub may be blocked on your network: connect and try again, or get the installer from the website.";
        }
    }

    /// <summary>The sheet's main button: install what is downloaded, or download and install the offered version.</summary>
    [RelayCommand]
    private async Task UpdateNowAsync()
    {
        if (IsUpdateReady)
            await InstallUpdateAsync();
        else
            await DownloadAndInstallUpdateAsync();
    }

    public bool ShowUpdateProgress => IsUpdateDownloading || IsUpdateReady;
    public bool CanUpdateNow => !IsUpdateDownloading && (_pendingUpdate is not null || IsUpdateReady);

    [RelayCommand]
    private void CloseUpdateSheet() => IsUpdateSheetOpen = false;

    [RelayCommand]
    private void OpenUpdateSheet() => IsUpdateSheetOpen = true;

    [RelayCommand]
    private async Task RetryUpdateAsync()
    {
        UpdateError = "";
        if (_pendingUpdate is not null)
        {
            await DownloadAndInstallUpdateAsync();
            return;
        }
        var s = await _engine.GetSettingsAsync();
        UpdateStatus = await CheckAndDownloadUpdateAsync(s, manual: true);
    }

    [RelayCommand]
    private void OpenUpdateWebsite() => OpenLink(WebsiteDownloadUrl);

    /// <summary>
    /// The release notes' bullet points for the popup: the Persian list inside the
    /// <c>&lt;div dir="rtl"&gt;</c> block (falls back to any list), with markdown stripped.
    /// </summary>
    internal static List<string> ParseReleaseNotes(string? body)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(body))
            return result;
        var text = body.ReplaceLineEndings("\n");
        var rtlStart = text.IndexOf("dir=\"rtl\"", StringComparison.OrdinalIgnoreCase);
        if (rtlStart >= 0)
        {
            var end = text.IndexOf("</div>", rtlStart, StringComparison.OrdinalIgnoreCase);
            text = end > rtlStart ? text[rtlStart..end] : text[rtlStart..];
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!(line.StartsWith("- ") || line.StartsWith("* ")))
                continue;
            line = line[2..].Replace("**", "").Replace("`", "").Trim();
            if (line.Length > 0)
                result.Add(line.Length > 160 ? line[..159] + "…" : line);
            if (result.Count == 6)
                break;
        }
        return result;
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        var path = _updateInstallerPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            IsUpdateReady = false;
            return;
        }

        try
        {
            if (IsConnected)
                await _engine.DisconnectAsync();
            // The installer asks for admin rights itself and replaces our files, so we leave first.
            // Silent update: only the UAC prompt shows; the installer starts the new version when done.
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Arguments = "/S /UPDATE" });
            FileLog.Write("update", "installer started: " + path);
            App.Quit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // UAC prompt cancelled: keep the button so the user can try again.
            Toast("Update not installed", "Windows needs your permission to install it.");
        }
    }

    /// <summary>Opens an https link (site, channel, donate) in the default browser.</summary>
    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Toast("Couldn't open the browser", uri.AbsoluteUri);
            FileLog.Write("link", ex.Message);
        }
    }
}
