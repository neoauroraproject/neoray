using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>One card under Settings → App → Updates: a core or the geo lists.</summary>
public sealed partial class ComponentCard(EngineComponent id, string title, string description, string iconKey) : ObservableObject
{
    public EngineComponent Id { get; } = id;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string IconKey { get; } = iconKey;

    /// <summary>The geo lists come out daily, there is no beta of them.</summary>
    public bool HasChannel => Id != EngineComponent.Geo;

    internal ComponentRelease? Release { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionText))]
    private string? _installed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStable), nameof(IsBeta))]
    private string _channel = "stable";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOffer))]
    private bool _isDownloading;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isProblem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOffer), nameof(ShowOffer), nameof(OfferTitle))]
    private string _offered = "";

    public ObservableCollection<string> Notes { get; } = new();

    public bool IsStable => !IsBeta;
    public bool IsBeta => ComponentUpdateService.IsBeta(Channel);
    public bool IsIdle => !IsBusy;
    public bool HasOffer => Offered.Length > 0;
    public bool ShowOffer => HasOffer && !IsDownloading;
    public string OfferTitle => Loc.F("New version available: {0}", Offered);
    public string VersionText => Installed is null ? Loc.T("Not installed") : Pretty(Id, Installed);

    /// <summary>"202612192203" is a date: 2026-12-19.</summary>
    internal static string Pretty(EngineComponent id, string tag) =>
        id == EngineComponent.Geo && tag.Length >= 8 && tag[..8].All(char.IsAsciiDigit)
            ? $"{tag[..4]}-{tag[4..6]}-{tag[6..8]}"
            : "v" + tag.TrimStart('v', 'V');
}

/// <summary>Updating sing-box, Xray and the geo lists separately: check first, then install what you want.</summary>
public partial class MainViewModel
{
    private ComponentUpdateService? _components;
    private ComponentUpdateService Components => _components ??= new ComponentUpdateService(_engine.Paths);

    public IReadOnlyList<ComponentCard> ComponentCards { get; } =
    [
        new(EngineComponent.SingBox, "sing-box core", "Runs the VPN tunnel and most servers", "IcLayers"),
        new(EngineComponent.Xray, "Xray core", "Used by servers that need Xray", "IcBolt"),
        new(EngineComponent.Geo, "GeoIP and GeoSite", "Lists that tell which site belongs to which country", "IcGlobe"),
    ];

    public bool IsAppStable => !IsAppBeta;
    public bool IsAppBeta => ComponentUpdateService.IsBeta(UpdateChannel);
    public bool HasAppOffer => _pendingUpdate is not null || IsUpdateReady;
    public bool ShowAppOffer => HasAppOffer && !IsUpdateDownloading;
    public string AppOfferTitle => Loc.F("New version available: {0}", IsUpdateReady ? UpdateReadyVersion : UpdateAvailableVersion);

    private void NotifyAppOffer()
    {
        OnPropertyChanged(nameof(HasAppOffer));
        OnPropertyChanged(nameof(ShowAppOffer));
        OnPropertyChanged(nameof(AppOfferTitle));
    }

    private void LoadComponentSettings(AppSettings s)
    {
        ComponentCards[0].Channel = s.SingBoxChannel;
        ComponentCards[1].Channel = s.XrayChannel;
        OnPropertyChanged(nameof(IsAppStable));
        OnPropertyChanged(nameof(IsAppBeta));
    }

    private async Task RefreshComponentVersionsAsync()
    {
        try
        {
            var found = await Task.WhenAll(ComponentCards.Select(c => Task.Run(() => Components.InstalledVersionAsync(c.Id, GeoSource))));
            for (var i = 0; i < found.Length; i++)
                ComponentCards[i].Installed = found[i];
        }
        catch (Exception ex)
        {
            FileLog.Write("components", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SetAppChannelAsync(string channel)
    {
        var s = await _engine.GetSettingsAsync();
        s.UpdateChannel = channel;
        await _engine.SaveSettingsAsync(s);
        UpdateChannel = channel;
        OnPropertyChanged(nameof(IsAppStable));
        OnPropertyChanged(nameof(IsAppBeta));
        UpdateStatus = "";
    }

    [RelayCommand]
    private Task UseStableAsync(ComponentCard? card) => SetChannelAsync(card, "stable");

    [RelayCommand]
    private Task UseBetaAsync(ComponentCard? card) => SetChannelAsync(card, "beta");

    private async Task SetChannelAsync(ComponentCard? card, string channel)
    {
        if (card is null || card.IsBusy || card.Channel == channel)
            return;
        card.Channel = channel;
        ClearOffer(card);
        card.Status = "";
        var s = await _engine.GetSettingsAsync();
        if (card.Id == EngineComponent.SingBox) s.SingBoxChannel = channel;
        else s.XrayChannel = channel;
        await _engine.SaveSettingsAsync(s);
    }

    private static void ClearOffer(ComponentCard card)
    {
        card.Release = null;
        card.Offered = "";
        card.Notes.Clear();
        card.IsProblem = false;
    }

    private async Task<IWebProxy?> UpdateProxyAsync()
    {
        var s = await _engine.GetSettingsAsync();
        return IsConnected ? new WebProxy($"http://127.0.0.1:{s.MixedPort}") : null;
    }

    [RelayCommand]
    private Task CheckAllUpdatesAsync() =>
        Task.WhenAll(ComponentCards.Select(CheckComponentAsync).Append(CheckUpdateAsync()));

    [RelayCommand]
    private async Task CheckComponentAsync(ComponentCard? card)
    {
        if (card is null || card.IsBusy)
            return;
        card.IsBusy = true;
        ClearOffer(card);
        card.Status = Loc.T("Checking…");
        try
        {
            var proxy = await UpdateProxyAsync();
            var release = await Task.Run(() => Components.CheckAsync(card.Id, card.Channel, GeoSource, proxy));
            if (release is null)
            {
                card.Status = Loc.T("You have the newest version");
                return;
            }
            card.Release = release;
            if (card.Id != EngineComponent.Geo)
                foreach (var n in ParseReleaseNotes(WithoutDonations(release.Notes)).Take(4))
                    card.Notes.Add(n);
            card.Status = "";
            card.Offered = ComponentCard.Pretty(card.Id, release.Tag);
        }
        catch (Exception ex)
        {
            FileLog.Write("components", $"{card.Id} check: {ex.Message}");
            card.IsProblem = true;
            card.Status = Loc.T(ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
                ? "GitHub is busy for your address. Try again in an hour."
                : IsConnected ? "Couldn't reach GitHub. Try again." : "Couldn't reach GitHub. Connect first, then try again.");
        }
        finally
        {
            card.IsBusy = false;
        }
    }

    /// <summary>Some projects open their notes with wallet addresses and shop links: not a change, and not ours to show.</summary>
    internal static string WithoutDonations(string? notes) =>
        string.Join('\n', (notes ?? "").ReplaceLineEndings("\n").Split('\n')
            .Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l, "[A-Za-z0-9_-]{30,}|https?://")));

    [RelayCommand]
    private async Task InstallComponentAsync(ComponentCard? card)
    {
        if (card?.Release is not { } release || card.IsBusy)
            return;
        card.IsBusy = true;
        card.IsDownloading = true;
        card.IsProblem = false;
        card.Progress = 0;
        card.Status = Loc.T("Starting download…");
        try
        {
            var proxy = await UpdateProxyAsync();
            var progress = new Progress<AssetDownloadProgress>(p =>
            {
                if (!card.IsDownloading)
                    return;
                card.Progress = p.Percent ?? 0;
                card.Status = Loc.F("Downloading… {0}%", card.Progress.ToString("0"));
            });
            var geo = GeoSource;
            await Task.Run(() => Components.InstallAsync(card.Id, release, geo, progress, proxy));
            card.IsDownloading = false;
            card.Status = Loc.T("Installing…");
            var kept = !IsConnected || await ReconnectOnNewCoreAsync(card);
            ClearOffer(card);
            await RefreshComponentVersionsAsync();
            RefreshCoreStatus();
            if (kept)
            {
                card.Status = Loc.T("You have the newest version");
                Toast(Loc.F("{0} updated", Loc.T(card.Title)), card.VersionText, ToastKind.Good);
            }
            else
            {
                card.IsProblem = true;
                card.Status = Loc.T("The new version couldn't connect, so the old one is back.");
                Toast(Loc.F("{0} was not updated", Loc.T(card.Title)), card.Status, ToastKind.Warn);
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("components", $"{card.Id} install: {ex.Message}");
            card.IsProblem = true;
            card.Status = ex is InvalidDataException ? Loc.T(ex.Message)
                : ex is IOException or UnauthorizedAccessException ? Loc.T("Windows didn't let the files be replaced. Restart Neoray and try again.")
                : Loc.T("The download didn't finish. Try again.");
        }
        finally
        {
            card.IsDownloading = false;
            card.IsBusy = false;
        }
    }

    /// <summary>Connected: move to the new files now. If they can't connect, go back to the old ones. False = went back.</summary>
    private async Task<bool> ReconnectOnNewCoreAsync(ComponentCard card)
    {
        if (await TryReconnectAsync())
            return true;
        if (!Components.Restore(card.Id))
            return true; // geo lists: nothing to go back to, and the normal reconnect takes over
        await TryReconnectAsync();
        return false;
    }

    private async Task<bool> TryReconnectAsync()
    {
        try
        {
            await _engine.DisconnectAsync();
            await _engine.ConnectAsync(SelectedProfileId);
            return _engine.State == ConnectionState.Connected;
        }
        catch (Exception ex)
        {
            FileLog.Write("components", "reconnect: " + ex.Message);
            return false;
        }
    }

    // ── Persian: Iran's sites go direct ──

    /// <summary>Choosing Persian turns on Smart routing with Iran direct; the new copy of the app then says so.</summary>
    private async Task UseIranRoutingAsync()
    {
        var s = await _engine.GetSettingsAsync();
        s.RoutingMode = RoutingMode.Smart;
        s.DirectCountries ??= [];
        if (!s.DirectCountries.Contains("ir", StringComparer.OrdinalIgnoreCase))
            s.DirectCountries.Add("ir");
        s.AnnounceIranRouting = true;
        await _engine.SaveSettingsAsync(s);
    }

    private async Task AnnounceIranRoutingAsync(AppSettings s)
    {
        if (!s.AnnounceIranRouting)
            return;
        s.AnnounceIranRouting = false;
        await _engine.SaveSettingsAsync(s);
        var item = PushToast("Routing is set for Iran", "Iranian sites open directly, everything else goes through the VPN.", ToastKind.Info, notice: false,
            life: TimeSpan.FromSeconds(14));
        item.ActionText = Loc.T("Change routing");
        item.Action = () => SelectedTab = AppTab.Routes;
    }
}
