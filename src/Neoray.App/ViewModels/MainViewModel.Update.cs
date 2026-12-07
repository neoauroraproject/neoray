using System.Diagnostics;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// App updates from GitHub Releases: a quiet check shortly after start and every few hours,
/// download of the new installer in the background (checksum-verified), then a header button
/// that runs it. GitHub may be filtered, so once connected the check goes through the tunnel.
/// </summary>
public partial class MainViewModel
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private bool _updateWatchStarted;
    private bool _lastUpdateCheckFailed;

    [ObservableProperty] private bool _isUpdateReady;
    [ObservableProperty] private string _updateReadyVersion = "";
    private string? _updateInstallerPath;

    public static Version CurrentVersion { get; } =
        typeof(MainViewModel).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    public string AppVersionText => $"v{CurrentVersion.ToString(3)}";

    public string UpdateReadyText => $"Update to {UpdateReadyVersion}";

    partial void OnUpdateReadyVersionChanged(string value) => OnPropertyChanged(nameof(UpdateReadyText));

    private void StartUpdateWatch()
    {
        if (_updateWatchStarted)
            return;
        _updateWatchStarted = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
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
            return "Already checking…";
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
                return $"Up to date ({AppVersionText})";
            if (!AppUpdateService.IsInstaller(info.AssetName))
                return $"{info.Version} is out; download it from GitHub.";

            Progress<AssetDownloadProgress>? progress = manual
                ? new Progress<AssetDownloadProgress>(p => UpdateStatus = $"Downloading {info.Version}… {p.Percent:0}%")
                : null;
            var path = await _engine.Updates.DownloadInstallerAsync(info.AssetUrl, progress, default, info.ChecksumUrl, proxy);
            FileLog.Write("update", $"{info.Version} downloaded to {path}");

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _updateInstallerPath = path;
                UpdateReadyVersion = info.Version;
                IsUpdateReady = true;
                if (!manual)
                    Toast($"Neoray {info.Version} is ready", "Click “Update” at the top to install it.");
            });
            return $"{info.Version} downloaded. Click Update at the top to install.";
        }
        catch (Exception ex)
        {
            _lastUpdateCheckFailed = true;
            FileLog.Write("update", "download failed: " + ex.Message);
            return "Update download failed: " + ex.Message;
        }
        finally
        {
            _updateGate.Release();
        }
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
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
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
